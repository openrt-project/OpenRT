using System;
using System.Numerics;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.MapDownloads;
using OpenRT.UI.Kit;
using OpenRT.Updates;
using Veldrid;

namespace OpenRT.UI.Screens
{
    public sealed partial class GetMapsScreen
    {
        // A notch of the wheel moves the grid by about half a map, and the list by three rows.
        private const float GridNotch = 0.5f, ListNotch = 3f;
        private const int PageRows = 3;

        private Vector2? hover;
        // The slider handle a press holds: -1 the lower, 1 the upper, 0 none.
        private int dragged;

        // ---------------------------------------------------------------- keys

        /// <summary>A pressed key; false leaves it to the layers below, and Esc then closes the page.</summary>
        public bool HandleKey(Key key, ModifierKeys modifiers)
        {
            if (!IsOpen) return false;
            if (SignInShows) return CardKey(key, modifiers);
            if (!IsLineGone) return PageKey(key, modifiers);
            // Enter and Space were meant for the line, or for the list that lies open.
            if (panel == GetMapsPanel.None && modifiers == ModifierKeys.None && key is Key.Enter or Key.KeypadEnter or Key.Space) return true;
            focus = DefaultFocus();
            changes++;
            if (PageKey(key, modifiers)) return true;
            // A key the page has no use for, such as Shift alone, moves nothing.
            focus = GetMapsFocus.Banner;
            return false;
        }

        // Whether the focus waits where the line above the list was, so that it is there again once the line is.
        private bool IsLineGone => !SignInShows && focus == GetMapsFocus.Banner && !Offers(GetMapsFocus.Banner);

        // Where the focus falls when its control is gone. While maps are on their way that is the list, which comes with them.
        private GetMapsFocus DefaultFocus() => page == GetMapsPage.Loading || Offers(GetMapsFocus.List) ? GetMapsFocus.List
            : Offers(GetMapsFocus.State) ? GetMapsFocus.State
            : GetMapsFocus.Search;

        private bool PageKey(Key key, ModifierKeys modifiers)
        {
            bool control = modifiers.HasFlag(ModifierKeys.Control), shift = modifiers.HasFlag(ModifierKeys.Shift);
            if (key == Key.Escape) return Back();
            // AltGr, which types letters on some keyboards, is Control and Alt together.
            if (key == Key.J && control && !modifiers.HasFlag(ModifierKeys.Alt) && panel != GetMapsPanel.CancelAll)
            {
                // From the tabs over the facts about a map it goes to the downloads like from anywhere else.
                if (IsInDownloads && side == GetMapsSide.Downloads)
                {
                    if (panel != GetMapsPanel.None) ClosePanel();
                    LeaveDownloads();
                }
                else if (!IsUnavailable) EnterDownloads();
                return true;
            }
            if (panel != GetMapsPanel.None && PanelKey(key, modifiers)) return true;

            if (control && key is Key.Enter or Key.KeypadEnter)
            {
                DownloadChosen();
                return true;
            }
            if (key == Key.BackSpace)
            {
                if (text.Length > 0 && !IsUnavailable)
                {
                    text = control ? "" : text[..(text.Length - (text.Length > 1 && char.IsSurrogatePair(text, text.Length - 2) ? 2 : 1))];
                    focus = GetMapsFocus.Search;
                    Requery(typing: true);
                }
                return true;
            }
            if (focus == GetMapsFocus.List && Current is { } card)
            {
                switch (key)
                {
                    // With Alt it is the window's.
                    case Key.Space when !modifiers.HasFlag(ModifierKeys.Alt):
                        TogglePreview(card);
                        return true;
                    case Key.Enter or Key.KeypadEnter when shift:
                        ToggleChoice(card);
                        return true;
                }
            }
            if (focus == GetMapsFocus.Queue && !modifiers.HasFlag(ModifierKeys.Alt) && DownloadKey(key, control)) return true;
            // In the search box a space is text, which arrives on its own.
            if (key == Key.Space && focus == GetMapsFocus.Search) return true;

            switch (FocusNavigator.Classify(key, modifiers))
            {
                case FocusCommand.NextStop:
                    Step(1);
                    return true;
                case FocusCommand.PreviousStop:
                    Step(-1);
                    return true;
                case FocusCommand.Activate:
                    Activate();
                    return true;
            }

            switch (key)
            {
                case Key.Left:
                    Across(-1);
                    return true;
                case Key.Right:
                    Across(1);
                    return true;
                case Key.Up:
                    Along(-1);
                    return true;
                case Key.Down:
                    Along(1);
                    return true;
                case Key.PageUp:
                    MoveMark(-PageRows * GetMapsView.Columns(grid));
                    return true;
                case Key.PageDown:
                    MoveMark(PageRows * GetMapsView.Columns(grid));
                    return true;
                case Key.Home when focus == GetMapsFocus.List:
                    MoveMark(-cards.Count);
                    return true;
                case Key.End when focus == GetMapsFocus.List:
                    MoveMark(cards.Count);
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// A typed character: it goes to the search box, from wherever the focus is, and on the sign-in card to the field that
        /// has it.
        /// </summary>
        public void HandleText(char character)
        {
            if (!IsOpen) return;
            if (SignInShows)
            {
                CardText(character);
                return;
            }
            if (char.IsControl(character) || IsUnavailable || panel == GetMapsPanel.CancelAll || text.Length >= MapQuery.MaxTextRunes) return;
            // A space elsewhere plays a preview or presses the focused control.
            if (character == ' ' && focus != GetMapsFocus.Search) return;
            focus = GetMapsFocus.Search;
            panel = GetMapsPanel.None;
            text += character;
            Requery(typing: true);
        }

        // Esc lets go of one thing at a time, the innermost first; with nothing left the page closes.
        private bool Back()
        {
            if (dragged != 0) CancelPointer();
            else if (panel == GetMapsPanel.Account && askingSignOut) TakeBackQuestion();
            else if (panel != GetMapsPanel.None) ClosePanel();
            else if (IsInDownloads) LeaveDownloads();
            else if (MenuClick.AskIf(preview.Number != null)) preview.Stop();
            else if (MenuClick.AskIf(chosen.Count > 0))
            {
                chosen.Clear();
                ChoiceChanged();
            }
            else if (FiltersOn && !IsUnavailable) ClearFilters();
            else return false;
            changes++;
            return true;
        }

        private bool IsUnavailable => !SignInShows && GetMapsView.IsUnavailable(page);

        private bool HasList => !SignInShows && page is GetMapsPage.Results or GetMapsPage.CloseMatches && cards.Count > 0;

        private bool Offers(GetMapsFocus stop)
        {
            if (SignInShows) return CardOffers(stop);
            bool shop = !IsUnavailable;
            return stop switch
            {
                GetMapsFocus.Rail => true,
                GetMapsFocus.Player => environment.Player() != null,
                GetMapsFocus.Account => HasAccount,
                GetMapsFocus.State => IsUnavailable || page is GetMapsPage.NothingFound or GetMapsPage.AllOwned or GetMapsPage.OwnedSoFar,
                GetMapsFocus.Search or GetMapsFocus.Layout or GetMapsFocus.Sort or GetMapsFocus.Lowest or GetMapsFocus.Highest
                    or GetMapsFocus.Filters => shop,
                GetMapsFocus.Mode => shop && modes.Count > 0,
                GetMapsFocus.Unowned => shop && modes.Count == 0,
                GetMapsFocus.Clear => shop && FiltersOn,
                // A wait the server asked for has nothing to press.
                GetMapsFocus.Banner => shop && BannerOf(service.Search.State) is not (GetMapsBanner.None or GetMapsBanner.ServerBusy),
                GetMapsFocus.List => HasList,
                GetMapsFocus.Preview or GetMapsFocus.Action => HasList && side == GetMapsSide.Map,
                GetMapsFocus.ChooseAll or GetMapsFocus.ClearChosen or GetMapsFocus.DownloadChosen => shop && chosen.Count > 0,
                GetMapsFocus.SideTabs => shop,
                GetMapsFocus.QueueHeader => shop && HasQueueHeader,
                GetMapsFocus.Queue => shop && HasQueueLines,
                GetMapsFocus.QueueDone => shop && HasFinishedLine,
                GetMapsFocus.DownloadLimit => shop && LimitShown(BannerOf(service.Search.State)) != null,
                _ => false
            };
        }

        private void Step(int direction)
        {
            focus = FocusNavigator.Next(Array.FindAll(Stops, Offers), focus, direction);
            focusIndex = focus switch
            {
                GetMapsFocus.Sort => (int)sort,
                GetMapsFocus.SideTabs => (int)side,
                GetMapsFocus.QueueDone when !list.FoldsFinished => 1,
                GetMapsFocus.Player => (int)MusicPlayerAction.PlayPause,
                _ => 0
            };
            if (focus == GetMapsFocus.Queue) FocusLine(focusedMap != 0 && IsLine(focusedMap) ? focusedMap : list.LinesWithButtons(FinishedShown)[0]);
            if (focus == GetMapsFocus.Rail) railEntry = Math.Max(0, MenuRail.IndexOf(RailDestination.GetMaps));
            changes++;
        }

        private void Across(int direction)
        {
            switch (focus)
            {
                case GetMapsFocus.List:
                    MoveMark(direction);
                    return;
                case GetMapsFocus.Layout:
                    grid = direction < 0;
                    scroller.Reset();
                    Reveal();
                    break;
                case GetMapsFocus.Sort:
                    focusIndex = Math.Clamp(focusIndex + direction, 0, 2);
                    break;
                case GetMapsFocus.Lowest:
                    SetRange(lowest + direction * 2, highest);
                    return;
                case GetMapsFocus.Highest:
                    SetRange(lowest, highest + direction * 2);
                    return;
                case GetMapsFocus.State when IsUnavailable:
                case GetMapsFocus.SideTabs:
                case GetMapsFocus.QueueHeader:
                    focusIndex = Math.Clamp(focusIndex + direction, 0, 1);
                    break;
                case GetMapsFocus.Banner when GetMapsView.OffersFolder(BannerOf(service.Search.State)):
                    focusIndex = Math.Clamp(focusIndex + direction, 0, 1);
                    break;
                case GetMapsFocus.QueueDone:
                    focusIndex = list.FoldsFinished ? Math.Clamp(focusIndex + direction, 0, 1) : 1;
                    break;
                case GetMapsFocus.Queue:
                    AcrossDownload(direction);
                    return;
                case GetMapsFocus.Player:
                    focusIndex = Math.Clamp(focusIndex + direction, (int)MusicPlayerAction.Previous, (int)MusicPlayerAction.Next);
                    break;
                default:
                    return;
            }
            changes++;
        }

        private void Along(int direction)
        {
            switch (focus)
            {
                case GetMapsFocus.Rail:
                    railEntry = Math.Clamp(railEntry + direction, 0, MenuRail.Entries.Count - 1);
                    break;
                case GetMapsFocus.List:
                    if (direction < 0 && IndexOfCurrent() < GetMapsView.Columns(grid)) focus = GetMapsFocus.Search;
                    else
                    {
                        MoveMark(direction * GetMapsView.Columns(grid));
                        return;
                    }
                    break;
                case GetMapsFocus.Search when direction > 0 && HasList:
                    focus = GetMapsFocus.List;
                    break;
                case GetMapsFocus.SideTabs or GetMapsFocus.QueueHeader or GetMapsFocus.Queue or GetMapsFocus.QueueDone:
                    AlongDownloads(direction);
                    return;
                default:
                    return;
            }
            changes++;
        }

        // Moves the mark by this many maps and brings it into view.
        private void MoveMark(int by)
        {
            if (!HasList) return;
            int at = Math.Max(0, IndexOfCurrent());
            focus = GetMapsFocus.List;
            autoPages = 0;
            current = cards[(int)Math.Clamp((long)at + by, 0, cards.Count - 1)].Number;
            Reveal();
            changes++;
        }

        private void Reveal()
        {
            int at = IndexOfCurrent();
            if (at < 0) return;
            var area = GetMapsView.ResultsArea(grid, BannerOf(service.Search.State) != GetMapsBanner.None, page == GetMapsPage.CloseMatches, chosen.Count > 0);
            float pitch = GetMapsView.Pitch(grid), height = area.Height - GetMapsView.ListPad;
            float top = at / GetMapsView.Columns(grid) * pitch;
            float wanted = scroller.Target;
            if (top < wanted) wanted = top;
            else if (top + pitch > wanted + height) wanted = top + pitch - height;
            scroller.ScrollBy((wanted - scroller.Target) / pitch, GetMapsView.RowsOf(cards.Count, grid), pitch, height);
        }

        private void Activate()
        {
            switch (focus)
            {
                case GetMapsFocus.Rail:
                    environment.OpenRail(railEntry);
                    break;
                case GetMapsFocus.Search:
                    Ask();
                    if (HasList) focus = GetMapsFocus.List;
                    break;
                case GetMapsFocus.Layout:
                    MenuClick.Ask();
                    grid = !grid;
                    scroller.Reset();
                    Reveal();
                    break;
                case GetMapsFocus.Mode:
                    OpenPanel(GetMapsPanel.Modes);
                    break;
                case GetMapsFocus.Sort:
                    SortBy((MapSort)focusIndex);
                    break;
                case GetMapsFocus.Unowned:
                    MenuClick.Ask();
                    unownedOnly = !unownedOnly;
                    autoPages = 0;
                    break;
                case GetMapsFocus.Filters:
                    OpenPanel(GetMapsPanel.Filters);
                    break;
                case GetMapsFocus.Account:
                    OpenPanel(GetMapsPanel.Account);
                    break;
                case GetMapsFocus.Clear:
                    ClearFilters();
                    break;
                case GetMapsFocus.Banner:
                    Press(GetMapsView.LineButton(BannerOf(service.Search.State), focusIndex));
                    break;
                case GetMapsFocus.State:
                    Press(GetMapsView.StateButton(page, focusIndex));
                    break;
                case GetMapsFocus.ChooseAll:
                    Press(GetMapsButton.ChooseAll);
                    break;
                case GetMapsFocus.ClearChosen:
                    Press(GetMapsButton.ClearChosen);
                    break;
                case GetMapsFocus.DownloadChosen:
                    DownloadChosen();
                    break;
                case GetMapsFocus.List or GetMapsFocus.Action when Current is { } card:
                    Main(card);
                    break;
                case GetMapsFocus.Preview when Current is { } card:
                    TogglePreview(card);
                    break;
                case GetMapsFocus.SideTabs:
                    ShowSide((GetMapsSide)focusIndex);
                    break;
                case GetMapsFocus.QueueHeader:
                    Press(GetMapsView.HeaderButton(summary, focusIndex));
                    break;
                case GetMapsFocus.Queue:
                    PressDownload();
                    break;
                case GetMapsFocus.QueueDone:
                    Press(focusIndex == 0 ? GetMapsButton.ShowFinished : GetMapsButton.ClearFinished);
                    break;
                case GetMapsFocus.Player:
                    environment.PlayerAction((MusicPlayerAction)focusIndex, 0.0);
                    break;
            }
            changes++;
        }

        // ---------------------------------------------------------------- the lists that lie open

        private void OpenPanel(GetMapsPanel which)
        {
            MenuClick.Ask();
            panel = panel == which ? GetMapsPanel.None : which;
            panelCursor = 0;
            askingSignOut = false;
            if (panel == GetMapsPanel.Modes)
            {
                for (int i = 0; i < modes.Count; i++)
                {
                    if (modes[i].Mode == mode) panelCursor = i;
                }
            }
            changes++;
        }

        private void ClosePanel()
        {
            if (panel == GetMapsPanel.CancelAll)
            {
                KeepDownloads();
                return;
            }
            MenuClick.Ask();
            focus = panel switch
            {
                GetMapsPanel.Modes => GetMapsFocus.Mode,
                GetMapsPanel.Account => GetMapsFocus.Account,
                _ => GetMapsFocus.Filters
            };
            panel = GetMapsPanel.None;
            askingSignOut = false;
            changes++;
        }

        private bool PanelKey(Key key, ModifierKeys modifiers)
        {
            var command = FocusNavigator.Classify(key, modifiers);
            if (panel == GetMapsPanel.CancelAll)
            {
                QuestionKey(key, command);
                return true;
            }
            if (command is FocusCommand.NextStop or FocusCommand.PreviousStop)
            {
                ClosePanel();
                return false;
            }
            if (panel == GetMapsPanel.Account)
            {
                if (PanelOfAccount() is not { } account) return false;
                if (command == FocusCommand.Activate) PressAccount(account.Rows[Math.Clamp(panelCursor, 0, account.Rows.Count - 1)]);
                else if (key == Key.Up) panelCursor = Math.Max(0, panelCursor - 1);
                else if (key == Key.Down) panelCursor = Math.Min(account.Rows.Count - 1, panelCursor + 1);
                else return false;
            }
            else if (panel == GetMapsPanel.Modes)
            {
                if (command == FocusCommand.Activate) ChooseMode(panelCursor);
                else if (key is Key.Up or Key.Left) panelCursor = Math.Max(0, panelCursor - 1);
                else if (key is Key.Down or Key.Right) panelCursor = Math.Min(modes.Count - 1, panelCursor + 1);
                else return false;
            }
            else
            {
                var rows = GetMapsView.FilterRows(modes.Count > 0, games.Count > 1);
                if (MenuClick.AskIf(command == FocusCommand.Activate)) StepFilter(rows[Math.Clamp(panelCursor, 0, rows.Count - 1)], 1);
                else if (key == Key.Left) StepFilter(rows[Math.Clamp(panelCursor, 0, rows.Count - 1)], -1);
                else if (key == Key.Right) StepFilter(rows[Math.Clamp(panelCursor, 0, rows.Count - 1)], 1);
                else if (key == Key.Up) panelCursor = Math.Max(0, panelCursor - 1);
                else if (key == Key.Down) panelCursor = Math.Min(rows.Count - 1, panelCursor + 1);
                else return false;
            }
            changes++;
            return true;
        }

        private void ChooseMode(int index)
        {
            if (index < 0 || index >= modes.Count) return;
            mode = modes[index].Mode;
            ClosePanel();
            Requery();
        }

        // A filter with several values goes through them, a switch turns over.
        private void StepFilter(GetMapsFilter filter, int direction)
        {
            static int Wrap(int value, int count) => ((value % count) + count) % count;
            switch (filter)
            {
                case GetMapsFilter.Unowned:
                    unownedOnly = !unownedOnly;
                    autoPages = 0;
                    changes++;
                    return;
                case GetMapsFilter.Length:
                    length = Wrap(length + direction, 4);
                    break;
                case GetMapsFilter.Language:
                    language = Wrap(language + direction, Languages.Length + 1);
                    break;
                case GetMapsFilter.Game:
                    int at = 0;
                    for (int i = 0; i < games.Count; i++)
                    {
                        if (games[i] == game) at = i + 1;
                    }
                    at = Wrap(at + direction, games.Count + 1);
                    game = at == 0 ? null : games[at - 1];
                    break;
                case GetMapsFilter.Explicit:
                    environment.ShowExplicit.Value = !environment.ShowExplicit.Value;
                    // A map that is hidden is neither downloaded with the chosen ones nor left playing.
                    if (!environment.ShowExplicit.Value)
                    {
                        if (chosen.RemoveAll(card => card.Explicit) > 0) ChoiceChanged();
                        if (preview.Number is long playing && known.TryGetValue(playing, out var heard) && heard.Explicit) preview.Stop();
                    }
                    break;
            }
            Requery();
        }

        // A second press on an order turns it round; the newest always come first.
        private void SortBy(MapSort next)
        {
            MenuClick.AskIf(sort != next || next != MapSort.Newest);
            if (sort != next)
            {
                sort = next;
                ascending = next != MapSort.Newest;
            }
            else if (next != MapSort.Newest)
            {
                ascending = !ascending;
            }
            Requery();
        }

        // The two ends stay a step apart, so that the range is never empty.
        private void SetRange(int low, int high, bool ask = true)
        {
            int nextLow = Math.Clamp(low, 0, Math.Min(high, highest) - 2);
            int nextHigh = Math.Clamp(high, nextLow + 2, GetMapsView.HighestRating);
            if (nextLow == lowest && nextHigh == highest) return;
            lowest = nextLow;
            highest = nextHigh;
            changes++;
            if (ask) Requery(typing: true);
        }

        // ---------------------------------------------------------------- what the buttons do

        // Download, pause, resume, try again or play: what one press does with a map.
        private void Main(MapCard card)
        {
            if (owned.Contains(card.Number))
            {
                MenuClick.Ask();
                environment.PlayMap(card.Map);
            }
            else if (JobOf(card.Number) is { Finished: false } job) Main(job);
            else
            {
                MenuClick.Ask();
                downloads.Add(card.Map);
                if (chosen.RemoveAll(one => one.Number == card.Number) > 0) ChoiceChanged();
            }
            changes++;
        }

        private void Main(MapJob job)
        {
            long number = job.Item.Number;
            if (job.Finished)
            {
                MenuClick.Ask();
                environment.PlayMap(MapOf(job));
            }
            else if (job.Failed)
            {
                MenuClick.Ask();
                downloads.Retry(number);
            }
            else if (job.Paused)
            {
                MenuClick.Ask();
                downloads.Resume(number);
            }
            else
            {
                MenuClick.AskIf(job.Item.State is not DownloadState.Installing);
                downloads.Pause(number);
            }
        }

        // The listed map of a download. One taken up from an earlier run has only its number, by which the file is found.
        private ListedMap MapOf(MapJob job) => known.TryGetValue(job.Item.Number, out var card)
            ? card.Map
            : new ListedMap(job.Item.Number, job.Item.Version, "", Array.Empty<string>(), job.Item.Title, job.Item.Artist, "",
                Array.Empty<MapCredit>(), "", "", false, null, null, null, 0, null, job.Item.TotalBytes, Array.Empty<ListedDifficulty>());

        private void CancelDownload(long number)
        {
            MenuClick.Ask();
            downloads.Cancel(number);
        }

        private void TogglePreview(MapCard card)
        {
            MenuClick.Ask();
            preview.Toggle(card.Map);
            changes++;
        }

        private void ToggleChoice(MapCard card)
        {
            int at = chosen.FindIndex(one => one.Number == card.Number);
            if (at >= 0) chosen.RemoveAt(at);
            else if (Choosable(card)) chosen.Add(card);
            else return;
            MenuClick.Ask();
            ChoiceChanged();
        }

        private void DownloadChosen()
        {
            if (chosen.Count == 0) return;
            if (free is long room && chosenBytes > room) return;
            MenuClick.Ask();
            foreach (var card in chosen)
            {
                var map = card.Map;
                pending.Enqueue(() => downloads.Add(map));
            }
            chosen.Clear();
            ChoiceChanged();
            DoPending();
        }

        private void Press(GetMapsButton button)
        {
            // The other buttons can find nothing to do, and ask where they do it.
            MenuClick.AskIf(button is GetMapsButton.Retry or GetMapsButton.OpenFolder or GetMapsButton.ShowOwned
                or GetMapsButton.PlayOwn or GetMapsButton.LookFurther or GetMapsButton.OpenReleases
                or GetMapsButton.KeepDownloads or GetMapsButton.ShowFinished);
            switch (button)
            {
                case GetMapsButton.Retry:
                    Retry();
                    break;
                case GetMapsButton.OpenFolder:
                    environment.OpenMapsFolder();
                    break;
                case GetMapsButton.ClearEverything:
                    ClearFilters();
                    break;
                case GetMapsButton.ShowOwned:
                    unownedOnly = false;
                    break;
                case GetMapsButton.LookFurther:
                    autoPages = 0;
                    break;
                case GetMapsButton.PlayOwn:
                    environment.PlayOwnMaps();
                    break;
                case GetMapsButton.PauseAll:
                    PauseOrResumeAll();
                    break;
                case GetMapsButton.RetryAll:
                    RetryAllFailed();
                    break;
                case GetMapsButton.CancelAll:
                    AskCancelAll();
                    break;
                case GetMapsButton.KeepDownloads:
                    panel = GetMapsPanel.None;
                    break;
                case GetMapsButton.ConfirmCancelAll:
                    CancelAll();
                    break;
                case GetMapsButton.ShowFinished:
                    showFinished = !showFinished;
                    if (focus == GetMapsFocus.Queue && !IsLine(focusedMap)) FocusFinishedLine();
                    break;
                case GetMapsButton.ClearFinished:
                    if (MenuClick.AskIf(finished > 0)) DismissFinished();
                    break;
                case GetMapsButton.ChooseAll:
                    int before = chosen.Count;
                    foreach (var card in cards)
                    {
                        if (Choosable(card) && !chosenShown.Contains(card.Number)) chosen.Add(card);
                    }
                    MenuClick.AskIf(chosen.Count > before);
                    ChoiceChanged();
                    break;
                case GetMapsButton.ClearChosen:
                    MenuClick.AskIf(chosen.Count > 0);
                    chosen.Clear();
                    ChoiceChanged();
                    break;
                case GetMapsButton.DownloadChosen:
                    DownloadChosen();
                    break;
                case GetMapsButton.OpenReleases:
                    environment.OpenPage(UpdateRules.AllReleasesPage);
                    break;
            }
            changes++;
        }

        // ---------------------------------------------------------------- pointer

        private static GetMapsHit? HitAt(DrawnFrame frame, Vector2 at)
        {
            for (int i = frame.Hits.Count - 1; i >= 0; i--)
            {
                if (frame.Hits[i].Rect.Contains(at)) return frame.Hits[i];
            }
            return null;
        }

        private static RectangleF? RectOf(DrawnFrame frame, GetMapsHitKind kind)
        {
            foreach (var hit in frame.Hits)
            {
                if (hit.Kind == kind) return hit.Rect;
            }
            return null;
        }

        public void PointerDown(Vector2 at)
        {
            if (!IsOpen) return;
            hover = at;
            var frame = drawn;
            var found = HitAt(frame, at);
            // A press beside an open list closes it, and still does what it is aimed at.
            if (panel != GetMapsPanel.None && found?.Kind is not (GetMapsHitKind.ModeChoice or GetMapsHitKind.FilterRow or GetMapsHitKind.PanelArea
                or GetMapsHitKind.ModeButton or GetMapsHitKind.FiltersButton or GetMapsHitKind.AccountRow)
                && !(panel == GetMapsPanel.Account && found?.Kind == GetMapsHitKind.UserPill))
            {
                MenuClick.Ask();
                panel = GetMapsPanel.None;
                askingSignOut = false;
            }
            changes++;
            if (found is not { } hit || frame.Shot is not { } shot) return;
            if (IsLineGone) focus = DefaultFocus();
            var model = shot.Model;
            MapCard? card = hit.Index >= 0 && hit.Index < model.Cards.Count ? model.Cards[hit.Index] : null;
            MapJob? job = hit.Index >= 0 && hit.Index < model.Queue.Count ? model.Queue[hit.Index] : null;

            switch (hit.Kind)
            {
                case GetMapsHitKind.Rail:
                    focus = GetMapsFocus.Rail;
                    railEntry = hit.Index;
                    environment.OpenRail(hit.Index);
                    break;
                case GetMapsHitKind.UserPill:
                    MenuClick.Ask();
                    if (HasAccount) OpenPanel(GetMapsPanel.Account);
                    else environment.OpenProfile();
                    break;
                case GetMapsHitKind.AccountRow:
                    PressAccount((GetMapsAccountRow)hit.Index);
                    break;
                case GetMapsHitKind.SignIn:
                    PressCard((GetMapsSignInPart)hit.Index);
                    break;
                case GetMapsHitKind.Player:
                    var action = (MusicPlayerAction)hit.Index;
                    double seek = action == MusicPlayerAction.Seek ? MusicPlayerBar.SeekFraction(hit.Rect, at.X) : 0.0;
                    environment.PlayerAction(action, seek);
                    break;
                case GetMapsHitKind.Search:
                    focus = GetMapsFocus.Search;
                    break;
                case GetMapsHitKind.Layout:
                    MenuClick.AskIf(grid != (hit.Index == 0));
                    grid = hit.Index == 0;
                    scroller.Reset();
                    Reveal();
                    break;
                case GetMapsHitKind.ModeButton:
                    OpenPanel(GetMapsPanel.Modes);
                    break;
                case GetMapsHitKind.ModeChoice:
                    ChooseMode(hit.Index);
                    break;
                case GetMapsHitKind.Sort:
                    SortBy((MapSort)hit.Index);
                    break;
                case GetMapsHitKind.Lowest or GetMapsHitKind.Highest or GetMapsHitKind.Range:
                    if (RectOf(frame, GetMapsHitKind.Range) is not { } track) break;
                    var line = TrackOf(track);
                    int value = GetMapsView.RatingAt(line, at.X);
                    dragged = hit.Kind == GetMapsHitKind.Lowest ? -1
                        : hit.Kind == GetMapsHitKind.Highest ? 1
                        : value - lowest < highest - value ? -1 : 1;
                    focus = dragged < 0 ? GetMapsFocus.Lowest : GetMapsFocus.Highest;
                    Drag(line, at.X);
                    break;
                case GetMapsHitKind.Unowned:
                    MenuClick.Ask();
                    unownedOnly = !unownedOnly;
                    autoPages = 0;
                    break;
                case GetMapsHitKind.FiltersButton:
                    OpenPanel(GetMapsPanel.Filters);
                    break;
                case GetMapsHitKind.FilterRow:
                    MenuClick.Ask();
                    StepFilter((GetMapsFilter)hit.Index, 1);
                    break;
                case GetMapsHitKind.Clear:
                    ClearFilters();
                    break;
                case GetMapsHitKind.Button:
                    Press((GetMapsButton)hit.Index);
                    break;
                case GetMapsHitKind.Card when card != null:
                    MenuClick.AskIf(current != card.Number);
                    Mark(card);
                    ShowSide(GetMapsSide.Map);
                    break;
                case GetMapsHitKind.Pick when card != null:
                    Mark(card);
                    ToggleChoice(card);
                    break;
                case GetMapsHitKind.CardPreview when card != null:
                    Mark(card);
                    TogglePreview(card);
                    break;
                case GetMapsHitKind.CardAction when card != null:
                    Mark(card);
                    Main(card);
                    break;
                case GetMapsHitKind.CardCancel when card != null:
                    Mark(card);
                    CancelDownload(card.Number);
                    break;
                case GetMapsHitKind.DetailPreview when model.Current is { } shown:
                    TogglePreview(shown);
                    break;
                case GetMapsHitKind.DetailAction when model.Current is { } shown:
                    Main(shown);
                    break;
                case GetMapsHitKind.DetailCancel when model.Current is { } shown:
                    CancelDownload(shown.Number);
                    break;
                case GetMapsHitKind.SideTab:
                    ShowSide((GetMapsSide)hit.Index);
                    break;
                case GetMapsHitKind.QueueFirst when job != null:
                    Move(job.Item.Number, -int.MaxValue);
                    break;
                case GetMapsHitKind.QueuePause or GetMapsHitKind.QueuePlay or GetMapsHitKind.QueueRetry when job != null:
                    Main(job);
                    break;
                case GetMapsHitKind.QueueCancel when job != null:
                    CancelDownload(job.Item.Number);
                    break;
            }
        }

        private void Mark(MapCard card)
        {
            focus = GetMapsFocus.List;
            current = card.Number;
        }

        // The slider's line inside what is pressed for it, which reaches a handle's width further at both ends.
        private static RectangleF TrackOf(RectangleF pressed) => new(pressed.X + 10f, pressed.Y, pressed.Width - 20f, pressed.Height);

        // The list is asked for when the handle is let go.
        private void Drag(RectangleF track, float x)
        {
            int value = GetMapsView.RatingAt(track, x);
            if (dragged < 0) SetRange(Math.Min(value, highest - 2), highest, ask: false);
            else SetRange(lowest, Math.Max(value, lowest + 2), ask: false);
        }

        public void PointerMoved(Vector2 at)
        {
            if (!IsOpen) return;
            hover = at;
            changes++;
            if (dragged != 0 && RectOf(drawn, GetMapsHitKind.Range) is { } track) Drag(TrackOf(track), at.X);
        }

        public void PointerUp(Vector2 at)
        {
            if (dragged == 0) return;
            dragged = 0;
            Requery();
        }

        public void CancelPointer()
        {
            if (dragged == 0) return;
            dragged = 0;
            Requery();
        }

        public void ClearHover()
        {
            hover = null;
            changes++;
        }

        public void Wheel(float notches, Vector2 at)
        {
            if (!IsOpen || panel != GetMapsPanel.None || SignInShows) return;
            if (WheelDownloads(notches, at)) return;
            var area = GetMapsView.ResultsArea(grid, BannerOf(service.Search.State) != GetMapsBanner.None, page == GetMapsPage.CloseMatches,
                chosen.Count > 0);
            autoPages = 0;
            scroller.ScrollBy(-notches * (grid ? GridNotch : ListNotch), GetMapsView.RowsOf(cards.Count, grid), GetMapsView.Pitch(grid),
                area.Height - GetMapsView.ListPad);
            // Scrolling towards the end asks for more, which the publishing of the next step sees.
            changes++;
        }

        // The rail entry whose name shows beside its button: the one under the pointer, or the one the keyboard is on.
        private int NamedRailEntry()
        {
            var style = environment.RailStyle();
            if (style != MenuRailStyle.IconsOnly) return -1;
            int under = hover is { } at ? MenuRail.IndexAt(at, style, GetMapsView.Height) : -1;
            return under < 0 && focus == GetMapsFocus.Rail && Visibility.Visible ? railEntry : under;
        }
    }
}
