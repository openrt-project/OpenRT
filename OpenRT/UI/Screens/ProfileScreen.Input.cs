using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.UI.Screens
{
    // Keyboard, pointer and drawing.
    public sealed partial class ProfileScreen
    {
        // The point of each graph the keyboard reads, or -1 before it has moved.
        private int mainCursor = -1, dotCursor = -1;
        // The day the calendar reads out, or null before it has moved off today.
        private DateOnly? dayCursor;
        private Vector2? pointed;

        private void ForgetCursorsUnlocked()
        {
            mainCursor = dotCursor = -1;
            dayCursor = null;
        }

        /// <summary>The stops Tab walks through, for what the page shows now.</summary>
        public List<ProfileFocus> FocusOrder()
        {
            lock (sync) return FocusOrderUnlocked();
        }

        private List<ProfileFocus> FocusOrderUnlocked() => Stops.Where(OffersUnlocked).ToList();

        private bool HasPlaysUnlocked() => loadState == ProfileLoadState.Success && summary is { HasPlays: true };

        private bool OffersUnlocked(ProfileFocus stop) => stop switch
        {
            ProfileFocus.Rail or ProfileFocus.Modes or ProfileFocus.Picture => true,
            ProfileFocus.Retry => loadState == ProfileLoadState.Error,
            ProfileFocus.FindChart => loadState == ProfileLoadState.Success && summary is { HasPlays: false },
            _ when !HasPlaysUnlocked() => false,
            ProfileFocus.View or ProfileFocus.Period or ProfileFocus.Grade or ProfileFocus.Speed or ProfileFocus.Mods => true,
            ProfileFocus.Clear => filter.Narrows || tab == ProfileTab.Plays && listing.Query.Length > 0,
            ProfileFocus.Search or ProfileFocus.BestOnly or ProfileFocus.Columns => tab == ProfileTab.Plays,
            ProfileFocus.List => tab == ProfileTab.Plays && Listed.Count > 0,
            ProfileFocus.Plays => tab == ProfileTab.Overview && insights is { Top.Count: > 0 },
            _ => tab == ProfileTab.Overview
        };

        /// <summary>A key press; false for a key the page has no use for, so that Esc can close it.</summary>
        public bool HandleKey(Key key, ModifierKeys modifiers)
        {
            LoadStart? load = null;
            Action? after = null;
            bool used = true;
            lock (sync)
            {
                if (disposed || !isOpen) return false;
                if (key == Key.Escape)
                {
                    if (tab != ProfileTab.Plays || listing.Query.Length == 0) return false;
                    after = SetListingUnlocked(listing with { Query = "" });
                    MenuClick.Ask();
                }
                // In the search box a space is text, which arrives on its own.
                else if (key == Key.Space && focus == ProfileFocus.Search) return true;
                else if (key == Key.BackSpace && tab == ProfileTab.Plays)
                {
                    if (listing.Query.Length > 0)
                        after = SetListingUnlocked(listing with { Query = modifiers.HasFlag(ModifierKeys.Control) ? "" : listing.Query[..^1] });
                }
                else
                {
                    var before = ChosenUnlocked;
                    var command = FocusNavigator.Classify(key, modifiers);
                    switch (command)
                    {
                        case FocusCommand.NextSection:
                            load = CycleTabUnlocked(1);
                            break;
                        case FocusCommand.PreviousSection:
                            load = CycleTabUnlocked(-1);
                            break;
                        case FocusCommand.NextStop:
                            focus = FocusNavigator.Next(FocusOrderUnlocked(), focus, 1);
                            break;
                        case FocusCommand.PreviousStop:
                            focus = FocusNavigator.Next(FocusOrderUnlocked(), focus, -1);
                            break;
                        case FocusCommand.Activate:
                            after = ActivateUnlocked(out load);
                            break;
                        default:
                            used = NavigateUnlocked(key, modifiers, out load, out after);
                            break;
                    }
                    // The arrows step a choice without a click.
                    MenuClick.AskIf(command != FocusCommand.None && ChosenUnlocked != before);
                }
            }
            if (load is { } start) StartLoad(start);
            after?.Invoke();
            return used;
        }

        /// <summary>A typed character: on the list of plays it goes to the search box, from wherever the focus is.</summary>
        public void HandleText(char character)
        {
            Action? after;
            lock (sync)
            {
                if (disposed || !isOpen || tab != ProfileTab.Plays || !HasPlaysUnlocked() || char.IsControl(character)) return;
                // A space elsewhere presses the focused control.
                if (character == ' ' && focus != ProfileFocus.Search) return;
                focus = ProfileFocus.Search;
                after = SetListingUnlocked(listing with { Query = listing.Query + character });
            }
            after?.Invoke();
        }

        // Everything a press on the page can choose: the press clicks when it made this another one. What opens something else
        // asks where it opens, since a play or a chart can be gone.
        private (int Mode, ProfileTab View, ProfileFilter Filter, ProfileListing Listing, ProfileMeasure Measure) ChosenUnlocked =>
            (activeTab, tab, filter, listing, measure);

        private Action? ActivateUnlocked(out LoadStart? load)
        {
            load = null;
            if (!OffersUnlocked(focus)) return null;
            switch (focus)
            {
                case ProfileFocus.Rail:
                    int entry = railEntry;
                    return () => environment.OpenRail(entry);
                case ProfileFocus.Picture:
                    return environment.ChangePicture;
                case ProfileFocus.View:
                    ShowTabUnlocked(tab == ProfileTab.Overview ? ProfileTab.Plays : ProfileTab.Overview);
                    return null;
                case ProfileFocus.Period:
                    return StepPeriodUnlocked(1, wrap: true);
                case ProfileFocus.Grade:
                case ProfileFocus.Speed:
                case ProfileFocus.Mods:
                    return StepFilterUnlocked(focus, 1);
                case ProfileFocus.Clear:
                    return ClearUnlocked();
                case ProfileFocus.BestOnly:
                    return SetListingUnlocked(listing with { BestOnly = !listing.BestOnly });
                case ProfileFocus.Columns:
                    return SortUnlocked(sortCursor);
                case ProfileFocus.List:
                    return OpenRowUnlocked(selectedRow, selectedColumn);
                case ProfileFocus.Measure:
                    return StepMeasureUnlocked(1, wrap: true);
                case ProfileFocus.Dots when insights != null && dotCursor >= 0 && dotCursor < insights.Dots.Count:
                    return ShowPlayUnlocked(insights.Dots[dotCursor].Play);
                case ProfileFocus.Plays:
                    return OpenTopPlayUnlocked(selectedPlay);
                case ProfileFocus.SeeAll:
                    ShowTabUnlocked(ProfileTab.Plays);
                    return null;
                case ProfileFocus.FindChart:
                    var keymode = ActiveKeymodeUnlocked();
                    return () => environment.FindChart(keymode);
                case ProfileFocus.Retry:
                    load = RetryUnlocked();
                    return null;
                default:
                    return null;
            }
        }

        // The arrows belong to the control that has the focus; where it has no use for Left and Right they switch the mode.
        private bool NavigateUnlocked(Key key, ModifierKeys modifiers, out LoadStart? load, out Action? after)
        {
            load = null;
            after = null;
            int across = key == Key.Left ? -1 : key == Key.Right ? 1 : 0;
            int along = key switch
            {
                Key.Up => -1,
                Key.Down => 1,
                Key.PageUp => -10,
                Key.PageDown => 10,
                Key.Home => int.MinValue / 2,
                Key.End => int.MaxValue / 2,
                _ => 0
            };
            if (key == Key.R && !modifiers.HasFlag(ModifierKeys.Control) && loadState == ProfileLoadState.Error)
            {
                load = RetryUnlocked();
                return true;
            }
            if (across == 0 && along == 0) return false;

            if (focus == ProfileFocus.Calendar && insights != null)
            {
                // A column of the calendar is a week.
                var first = ProfileView.FirstDay(insights.Today);
                var at = (dayCursor ?? insights.Today).AddDays(across != 0 ? across * 7 : Math.Sign(along));
                dayCursor = at < first ? first : at > insights.Today ? insights.Today : at;
                return true;
            }

            if (across != 0)
            {
                switch (focus)
                {
                    case ProfileFocus.View:
                        ShowTabUnlocked(across < 0 ? ProfileTab.Overview : ProfileTab.Plays);
                        break;
                    case ProfileFocus.Period:
                        after = StepPeriodUnlocked(across, wrap: false);
                        break;
                    case ProfileFocus.Grade:
                    case ProfileFocus.Speed:
                    case ProfileFocus.Mods:
                        after = StepFilterUnlocked(focus, across);
                        break;
                    case ProfileFocus.Columns:
                        sortCursor = (ProfileSort)Step(Enum.GetValues<ProfileSort>().Length, (int)sortCursor, across, wrap: false);
                        break;
                    case ProfileFocus.List:
                        selectedColumn = Math.Clamp(selectedColumn + across, 0, 2);
                        // A row without a Watch button is stepped over.
                        if (selectedColumn == 1 && selectedRow < Listed.Count && !Listed[selectedRow].CanWatch) selectedColumn += across;
                        break;
                    case ProfileFocus.Measure:
                        after = StepMeasureUnlocked(across, wrap: false);
                        break;
                    case ProfileFocus.MainChart when insights is { Over.Count: > 0 }:
                        mainCursor = Step(insights.Over.Count, mainCursor < 0 ? insights.Over.Count - 1 : mainCursor, across, wrap: false);
                        break;
                    case ProfileFocus.Dots when insights is { Dots.Count: > 0 }:
                        dotCursor = dotCursor < 0 ? (across > 0 ? 0 : insights.Dots.Count - 1) : Step(insights.Dots.Count, dotCursor, across, wrap: false);
                        break;
                    default:
                        load = CycleTabUnlocked(across);
                        break;
                }
                return true;
            }

            if (focus == ProfileFocus.Rail)
            {
                railEntry = (int)Math.Clamp((long)railEntry + along, 0, MenuRail.Entries.Count - 1);
            }
            else if (tab == ProfileTab.Plays)
            {
                if (Listed.Count == 0) return true;
                focus = ProfileFocus.List;
                SelectRowUnlocked((int)Math.Clamp((long)selectedRow + along, 0, Listed.Count - 1));
            }
            else if (insights is { Top.Count: > 0 })
            {
                focus = ProfileFocus.Plays;
                selectedPlay = (int)Math.Clamp((long)selectedPlay + along, 0, insights.Top.Count - 1);
                float top = selectedPlay * ProfileView.PlayRowPitch, height = ProfileView.TopPlaysArea.Height;
                if (top < scroll) scroll = top;
                else if (top + ProfileView.PlayRowPitch > scroll + height) scroll = top + ProfileView.PlayRowPitch - height;
            }
            return true;
        }

        // ---------------------------------------------------------------- pointer

        private static ProfileHit? HitAt(IReadOnlyList<ProfileHit> hits, Vector2 canvasPoint)
        {
            // Later hits lie over earlier ones.
            for (int i = hits.Count - 1; i >= 0; i--)
            {
                if (hits[i].Rect.Contains(canvasPoint)) return hits[i];
            }
            return null;
        }

        // Where a click moves the keyboard focus, so that Enter then presses what was clicked.
        private static ProfileFocus? FocusAt(ProfileHitKind kind) => kind switch
        {
            ProfileHitKind.Rail => ProfileFocus.Rail,
            ProfileHitKind.Mode or ProfileHitKind.ModeStep => ProfileFocus.Modes,
            ProfileHitKind.Picture => ProfileFocus.Picture,
            ProfileHitKind.PlayRow => ProfileFocus.Plays,
            ProfileHitKind.View => ProfileFocus.View,
            ProfileHitKind.Period => ProfileFocus.Period,
            ProfileHitKind.Grade => ProfileFocus.Grade,
            ProfileHitKind.Speed => ProfileFocus.Speed,
            ProfileHitKind.Mods => ProfileFocus.Mods,
            ProfileHitKind.Clear => ProfileFocus.Clear,
            ProfileHitKind.Search => ProfileFocus.Search,
            ProfileHitKind.BestOnly => ProfileFocus.BestOnly,
            ProfileHitKind.Sort => ProfileFocus.Columns,
            ProfileHitKind.Row or ProfileHitKind.RowWatch or ProfileHitKind.RowChart => ProfileFocus.List,
            ProfileHitKind.Measure => ProfileFocus.Measure,
            ProfileHitKind.MainChart => ProfileFocus.MainChart,
            ProfileHitKind.Dots => ProfileFocus.Dots,
            ProfileHitKind.Calendar => ProfileFocus.Calendar,
            ProfileHitKind.SeeAll => ProfileFocus.SeeAll,
            ProfileHitKind.FindChart => ProfileFocus.FindChart,
            ProfileHitKind.Retry => ProfileFocus.Retry,
            _ => null
        };

        public void PointerDown(Vector2 canvasPoint)
        {
            var frame = drawn;
            LoadStart? load = null;
            Action? after = null;
            lock (sync)
            {
                if (disposed || !isOpen) return;
                hover = canvasPoint;
                dragSeek = null;
                PointAtGraphsUnlocked(canvasPoint, frame);
                if (HitAt(frame.Hits, canvasPoint) is not { } hit) return;
                if (FocusAt(hit.Kind) is { } taken) focus = taken;
                var before = ChosenUnlocked;
                switch (hit.Kind)
                {
                    case ProfileHitKind.Rail:
                        railEntry = hit.Index;
                        after = () => environment.OpenRail(hit.Index);
                        break;
                    case ProfileHitKind.Mode:
                        load = SelectTabUnlocked(hit.Index);
                        break;
                    case ProfileHitKind.ModeStep:
                        load = CycleTabUnlocked(hit.Index);
                        break;
                    case ProfileHitKind.Player:
                        var action = (MusicPlayerAction)hit.Index;
                        if (action == MusicPlayerAction.Seek) dragSeek = MusicPlayerBar.SeekFraction(hit.Rect, canvasPoint.X);
                        else after = () => environment.PlayerAction(action, 0.0);
                        break;
                    case ProfileHitKind.Picture:
                        after = environment.ChangePicture;
                        break;
                    case ProfileHitKind.PlayRow:
                        after = OpenTopPlayUnlocked(hit.Index);
                        break;
                    case ProfileHitKind.View:
                        ShowTabUnlocked((ProfileTab)hit.Index);
                        break;
                    case ProfileHitKind.Period:
                        after = SetFilterUnlocked(filter with { Period = (ProfilePeriod)hit.Index });
                        break;
                    case ProfileHitKind.Grade:
                        after = StepFilterUnlocked(ProfileFocus.Grade, 1);
                        break;
                    case ProfileHitKind.Speed:
                        after = StepFilterUnlocked(ProfileFocus.Speed, 1);
                        break;
                    case ProfileHitKind.Mods:
                        after = StepFilterUnlocked(ProfileFocus.Mods, 1);
                        break;
                    case ProfileHitKind.Clear:
                        after = ClearUnlocked();
                        break;
                    case ProfileHitKind.BestOnly:
                        after = SetListingUnlocked(listing with { BestOnly = !listing.BestOnly });
                        break;
                    case ProfileHitKind.Sort:
                        after = SortUnlocked((ProfileSort)hit.Index);
                        break;
                    case ProfileHitKind.Row:
                        after = OpenRowUnlocked(hit.Index, 0);
                        break;
                    case ProfileHitKind.RowWatch:
                        after = OpenRowUnlocked(hit.Index, 1);
                        break;
                    case ProfileHitKind.RowChart:
                        after = OpenRowUnlocked(hit.Index, 2);
                        break;
                    case ProfileHitKind.Measure:
                        after = SetMeasureUnlocked((ProfileMeasure)hit.Index);
                        break;
                    case ProfileHitKind.Dots when insights != null && dotCursor >= 0 && dotCursor < insights.Dots.Count:
                        after = ShowPlayUnlocked(insights.Dots[dotCursor].Play);
                        break;
                    case ProfileHitKind.SeeAll:
                        ShowTabUnlocked(ProfileTab.Plays);
                        break;
                    case ProfileHitKind.FindChart:
                        var keymode = ActiveKeymodeUnlocked();
                        after = () => environment.FindChart(keymode);
                        break;
                    case ProfileHitKind.Retry:
                        load = RetryUnlocked();
                        break;
                }
                MenuClick.AskIf(ChosenUnlocked != before);
            }
            if (load is { } start) StartLoad(start);
            after?.Invoke();
        }

        public void PointerMoved(Vector2 canvasPoint)
        {
            var frame = drawn;
            lock (sync)
            {
                hover = canvasPoint;
                PointAtGraphsUnlocked(canvasPoint, frame);
                if (dragSeek == null) return;
                foreach (var hit in frame.Hits)
                {
                    if (hit.Kind == ProfileHitKind.Player && hit.Index == (int)MusicPlayerAction.Seek)
                        dragSeek = MusicPlayerBar.SeekFraction(hit.Rect, canvasPoint.X);
                }
            }
        }

        // The pointer reads the point of a graph nearest to it, and the keyboard goes on from there.
        private void PointAtGraphsUnlocked(Vector2 at, DrawnFrame frame)
        {
            pointed = null;
            foreach (var hit in frame.Hits)
            {
                if (hit.Kind is not (ProfileHitKind.MainChart or ProfileHitKind.Dots or ProfileHitKind.Calendar) || !hit.Rect.Contains(at)) continue;
                pointed = at;
                if (hit.Kind == ProfileHitKind.Calendar)
                {
                    if (insights != null && ProfileView.DayAt(at, insights.Today) is { } day) dayCursor = day;
                    continue;
                }
                bool main = hit.Kind == ProfileHitKind.MainChart;
                var points = main ? frame.MainPoints : frame.DotPoints;
                int nearest = -1;
                float closest = float.MaxValue;
                for (int i = 0; i < points.Count; i++)
                {
                    // The graph over time is read by the point above or below the pointer, the dots by how near they are.
                    float away = main ? MathF.Abs(points[i].X - at.X) : Vector2.DistanceSquared(points[i], at);
                    if (away >= closest) continue;
                    closest = away;
                    nearest = i;
                }
                if (main) mainCursor = nearest;
                else dotCursor = nearest;
            }
        }

        public void PointerUp(Vector2 canvasPoint)
        {
            double? seek;
            lock (sync) seek = dragSeek;
            if (seek != null) PointerMoved(canvasPoint);
            lock (sync)
            {
                seek = dragSeek;
                dragSeek = null;
            }
            if (seek is double fraction) environment.PlayerAction(MusicPlayerAction.Seek, fraction);
        }

        /// <summary>Forgets the pointer's position, as when it has left the window.</summary>
        public void ClearHover()
        {
            lock (sync) hover = null;
        }

        /// <summary>Forgets a held press, as when the window loses focus.</summary>
        public void CancelPointer()
        {
            lock (sync) dragSeek = null;
        }

        public void Wheel(float notches)
        {
            if (!float.IsFinite(notches) || notches == 0f) return;
            lock (sync)
            {
                if (disposed || !isOpen || insights == null) return;
                if (tab == ProfileTab.Plays)
                    listScroll = Math.Clamp(listScroll - notches * ProfileView.RowPitch * 2f, 0f, ProfileView.MaxListScroll(Listed.Count));
                else
                    scroll = Math.Clamp(scroll - notches * WheelStep, 0f, ProfileView.MaxTopScroll(insights.Top.Count));
            }
        }

        // ---------------------------------------------------------------- drawing

        /// <summary>Draws the page over the whole window (draw thread).</summary>
        public void Draw(VeldridRenderer renderer, Func<PreviewChart, UiSkin> theme, UiImageCache images, PreviewChart backdrop)
        {
            if (!IsOpen) return;
            UiPainter.ResetTextSizeTracking();
            renderer.SetVirtualViewport(ProfileView.Width, ProfileView.Height);
            images.BeginFrame();
            Draw(new UiPainter(renderer, theme(backdrop), images), backdrop.BackgroundPath);
        }

        /// <summary>Draws the page onto <paramref name="p"/>, whose canvas is <see cref="ProfileView.Width"/> wide.</summary>
        public void Draw(UiPainter p, string? backdrop = null)
        {
            var identity = environment.Identity() ?? ProfilePlayerIdentity.Default;
            var player = environment.Player();
            var rail = environment.RailStyle();
            ProfileScene scene;
            ProfileFocus focused;
            int entry;
            lock (sync)
            {
                if (disposed || !isOpen) return;
                scene = new ProfileScene
                {
                    Player = identity,
                    Tabs = tabs.ToList(),
                    ActiveTab = activeTab,
                    LoadState = loadState,
                    Summary = summary,
                    Scroll = scroll,
                    SelectedPlay = selectedPlay,
                    NowPlaying = player,
                    PlayerPointer = new MusicPlayerPointer(hover, dragSeek),
                    RailStyle = rail,
                    RailTooltip = NamedRailEntry(rail),
                    View = tab,
                    Filter = filter,
                    Measure = measure,
                    Listing = listing,
                    ListScroll = listScroll,
                    ActionFocus = focus == ProfileFocus.List && Visibility.Visible
                        ? selectedColumn switch { 1 => ProfileHitKind.RowWatch, 2 => ProfileHitKind.RowChart, _ => null } : null,
                    SelectedRow = selectedRow,
                    Insights = insights,
                    Zone = environment.Zone,
                    MainTip = TipUnlocked(ProfileFocus.MainChart, ProfileHitKind.MainChart)
                        ? (mainCursor < 0 && insights != null ? insights.Over.Count - 1 : mainCursor) : -1,
                    DotTip = TipUnlocked(ProfileFocus.Dots, ProfileHitKind.Dots) ? dotCursor : -1,
                    DayTip = insights != null && TipUnlocked(ProfileFocus.Calendar, ProfileHitKind.Calendar) ? dayCursor ?? insights.Today : null
                };
                focused = focus;
                entry = railEntry;
            }

            var hits = view.Draw(p, scene, backdrop);
            PaintLook(p, hits, scene, focused, entry);
            SmallestTextSize = UiPainter.SmallestTextSize;
            drawn = new DrawnFrame(hits, view.MainPoints, view.DotPoints);
        }

        // A point is read out while the pointer is over its graph, or while the graph has the keyboard focus.
        private bool TipUnlocked(ProfileFocus stop, ProfileHitKind kind)
        {
            if (pointed is { } at)
            {
                foreach (var hit in drawn.Hits)
                {
                    if (hit.Kind == kind && hit.Rect.Contains(at)) return true;
                }
            }
            return focus == stop && Visibility.Visible;
        }

        // The entry an icons-only rail names: the one under the pointer, or else the one the keyboard is on.
        private int NamedRailEntry(MenuRailStyle style)
        {
            int under = hover is { } at ? MenuRail.IndexAt(at, style, ProfileView.Height) : -1;
            return under < 0 && focus == ProfileFocus.Rail && Visibility.Visible ? railEntry : under;
        }

        // The hover wash and the focus ring, on the one part each.
        private void PaintLook(UiPainter p, IReadOnlyList<ProfileHit> hits, ProfileScene scene, ProfileFocus focused, int entry)
        {
            int column, sortAt;
            lock (sync)
            {
                column = selectedColumn;
                sortAt = (int)sortCursor;
            }
            (ProfileHitKind Kind, int Index) part = focused switch
            {
                ProfileFocus.Rail => (ProfileHitKind.Rail, entry),
                ProfileFocus.Modes => (ProfileHitKind.Mode, scene.ActiveTab),
                ProfileFocus.Picture => (ProfileHitKind.Picture, -1),
                ProfileFocus.View => (ProfileHitKind.View, (int)scene.View),
                ProfileFocus.Period => (ProfileHitKind.Period, (int)scene.Filter.Period),
                ProfileFocus.Grade => (ProfileHitKind.Grade, -1),
                ProfileFocus.Speed => (ProfileHitKind.Speed, -1),
                ProfileFocus.Mods => (ProfileHitKind.Mods, -1),
                ProfileFocus.Clear => (ProfileHitKind.Clear, -1),
                ProfileFocus.Search => (ProfileHitKind.Search, -1),
                ProfileFocus.BestOnly => (ProfileHitKind.BestOnly, -1),
                ProfileFocus.Columns => (ProfileHitKind.Sort, sortAt),
                ProfileFocus.List => (column switch { 1 => ProfileHitKind.RowWatch, 2 => ProfileHitKind.RowChart, _ => ProfileHitKind.Row }, scene.SelectedRow),
                ProfileFocus.Measure => (ProfileHitKind.Measure, (int)scene.Measure),
                ProfileFocus.MainChart => (ProfileHitKind.MainChart, -1),
                ProfileFocus.Dots => (ProfileHitKind.Dots, -1),
                ProfileFocus.Calendar => (ProfileHitKind.Calendar, -1),
                ProfileFocus.Plays => (ProfileHitKind.PlayRow, scene.SelectedPlay),
                ProfileFocus.SeeAll => (ProfileHitKind.SeeAll, -1),
                ProfileFocus.FindChart => (ProfileHitKind.FindChart, -1),
                _ => (ProfileHitKind.Retry, -1)
            };
            ProfileHit? under = null, marked = null;
            foreach (var hit in hits)
            {
                // The player draws its own hover, and a graph reads out a point instead.
                if (hit.Kind == ProfileHitKind.Player) continue;
                if (scene.PlayerPointer.Position is { } at && hit.Rect.Contains(at)
                    && hit.Kind is not (ProfileHitKind.MainChart or ProfileHitKind.Dots or ProfileHitKind.Calendar)) under = hit;
                if (marked == null && hit.Kind == part.Kind && hit.Index == part.Index) marked = hit;
            }
            if (under is { } hovered) FocusLook.Hover(p, TargetOf(p, hovered));
            if (Visibility.Visible && marked is { } ringed) FocusLook.Ring(p, TargetOf(p, ringed));
        }

        private static FocusTarget TargetOf(UiPainter p, ProfileHit hit)
        {
            RectangleF? clip = hit.Kind switch
            {
                ProfileHitKind.PlayRow => ProfileView.TopPlaysArea,
                ProfileHitKind.Row or ProfileHitKind.RowWatch or ProfileHitKind.RowChart => ProfileView.ListArea,
                _ => null
            };
            return new FocusTarget(hit.Rect, Math.Min(10f, p.Skin.Shape.Radius), 0f, clip);
        }
    }
}
