using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ProfileScreenTests
    {
        private static readonly KeymodeKey Four = KeymodeKey.Vsrg(4);
        private static readonly KeymodeKey Seven = KeymodeKey.Vsrg(7);

        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            canvas?.Dispose();
            canvas = null;
        }

        private static ProfileModeSummary Summary(KeymodeKey keymode, int plays = 30) =>
            ProfileScenes.Overview(keymode).Summary! with
            {
                Keymode = keymode,
                TopPlays = ProfileScenes.Overview(keymode).Summary!.TopPlays.Take(plays).ToList(),
                TotalPlays = plays
            };

        /// <summary>The page over fake loaders, with what it asked of the game written down.</summary>
        private sealed class Page : IDisposable
        {
            public readonly List<string> Calls = new();
            public Func<KeymodeKey, CancellationToken, Task<ProfileModeSummary>> Load = (k, _) => Task.FromResult(Summary(k, 20));
            public readonly ProfileScreen Screen;
            public readonly ProfileInputLayer Layer;

            public Page(NowPlaying? player = null)
            {
                Screen = new ProfileScreen(new ProfileScreenEnvironment
                {
                    LoadSummary = (k, t) => Load(k, t),
                    LoadHistory = (_, _) => Task.FromResult(ProfileScenes.History()),
                    Background = work => work(),
                    Zone = TimeZoneInfo.Utc,
                    UtcNow = () => ProfileScenes.Today.ToDateTime(new TimeOnly(23, 0), DateTimeKind.Utc),
                    LoadModeTabs = _ => Task.FromResult<IReadOnlyList<ProfileModeTab>>(new[] { new ProfileModeTab(Four, 20), new ProfileModeTab(Seven, 3) }),
                    Identity = () => new ProfilePlayerIdentity("Mira"),
                    Player = () => player,
                    PlayerAction = (action, at) => Calls.Add(action == MusicPlayerAction.Seek ? $"Seek {at:0.00}" : action.ToString()),
                    OpenRail = entry => Calls.Add($"rail {MenuRail.Entries[entry].Label}"),
                    ChangePicture = () => Calls.Add("picture"),
                    FindChart = keymode => Calls.Add($"find {SongSelectKeymodeTabs.DisplayLabel(keymode)}"),
                    OpenPlay = (replay, _, watch) => Calls.Add($"{(watch ? "watch" : "open")} {replay}"),
                    PlayChart = hash => Calls.Add($"chart {hash}"),
                    Closed = () => Calls.Add("closed")
                });
                Layer = new ProfileInputLayer(QuietHost.Create(), Screen);
            }

            public bool Key(Key key, ModifierKeys modifiers = ModifierKeys.None) => Screen.HandleKey(key, modifiers);

            public void TabTo(ProfileFocus stop)
            {
                // As the input stack does for a key, so that the focus and what it reads out are shown.
                Screen.Visibility.NoteKey(Veldrid.Key.Tab, ModifierKeys.None);
                for (int i = 0; i < 60 && Screen.Focus != stop; i++) Key(Veldrid.Key.Tab);
                Assert.That(Screen.Focus, Is.EqualTo(stop));
            }

            public IReadOnlyList<string> Draw()
            {
                if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
                var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Light });
                var (_, texts) = canvas.DrawAndRecord("profile-pointer",
                    r => Screen.Draw(r, theme, canvas.Images, UiCapture.BuildVsrgSampleCharts()[0]));
                return texts.Select(t => t.Text).ToList();
            }

            public Vector2 Centre(ProfileHitKind kind, int? index = null)
            {
                var rect = Screen.Hits.First(h => h.Kind == kind && (index == null || h.Index == index)).Rect;
                return new Vector2(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);
            }

            public void Click(ProfileHitKind kind, int? index = null)
            {
                var at = Centre(kind, index);
                Layer.HandlePointerDown(at, 0);
                Layer.HandlePointerUp(at, 0);
            }

            public void Dispose() => Screen.Dispose();
        }

        [Test]
        public async Task ThePageGoesThroughLoadingErrorAndSuccess()
        {
            using var page = new Page();
            var gate = new TaskCompletionSource<ProfileModeSummary>(TaskCreationOptions.RunContinuationsAsynchronously);
            page.Load = (_, t) => gate.Task.WaitAsync(t);
            Assert.That(page.Screen.LoadState, Is.EqualTo(ProfileLoadState.Idle));

            page.Screen.Open(Four);
            Assert.That((page.Screen.IsOpen, page.Screen.LoadState), Is.EqualTo((true, ProfileLoadState.Loading)));
            gate.SetException(new InvalidOperationException("ERR_SIMULATED: locked"));
            await page.Screen.ActiveLoadTask;
            Assert.That((page.Screen.LoadState, page.Screen.Focus), Is.EqualTo((ProfileLoadState.Error, ProfileFocus.Retry)));

            page.Load = (k, _) => Task.FromResult(Summary(k, 4));
            page.Key(Key.Enter);
            await page.Screen.ActiveLoadTask;
            Assert.That((page.Screen.LoadState, page.Screen.Summary!.TotalPlays), Is.EqualTo((ProfileLoadState.Success, 4L)));
        }

        [Test]
        public async Task ASwitchOfModeCancelsTheLoadBeforeAndDropsItsAnswer()
        {
            using var page = new Page();
            var answers = new Dictionary<KeymodeKey, TaskCompletionSource<ProfileModeSummary>>();
            var tokens = new Dictionary<KeymodeKey, CancellationToken>();
            page.Load = (k, t) =>
            {
                tokens[k] = t;
                return (answers[k] = new TaskCompletionSource<ProfileModeSummary>()).Task;
            };
            page.Screen.Open(Four);
            page.Screen.SelectKeymode(Seven);

            Assert.That(tokens[Four].IsCancellationRequested, Is.True);
            answers[Four].SetResult(Summary(Four, 9));
            Assert.That(page.Screen.LoadState, Is.EqualTo(ProfileLoadState.Loading), "the mode left answers late");
            answers[Seven].SetResult(Summary(Seven, 3));
            await page.Screen.ActiveLoadTask;
            Assert.That((page.Screen.ActiveKeymode, page.Screen.Summary!.TotalPlays), Is.EqualTo((Seven, 3L)));
        }

        [Test]
        public void TheKeyboardReachesTheModesThePictureThePlaysAndTheRail()
        {
            using var page = new Page();
            page.Screen.Open(Four);
            Assert.That(page.Screen.FocusOrder(), Is.EqualTo(new[] { ProfileFocus.Rail, ProfileFocus.Modes, ProfileFocus.Picture, ProfileFocus.View,
                ProfileFocus.Period, ProfileFocus.Grade, ProfileFocus.Speed, ProfileFocus.Mods,
                ProfileFocus.Measure, ProfileFocus.MainChart, ProfileFocus.Dots, ProfileFocus.Calendar, ProfileFocus.Plays, ProfileFocus.SeeAll }));

            page.Key(Key.Right);
            Assert.That(page.Screen.ActiveKeymode, Is.EqualTo(Seven));
            page.Key(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift);
            Assert.That(page.Screen.ActiveKeymode, Is.EqualTo(Four));

            page.TabTo(ProfileFocus.Picture);
            page.Key(Key.Enter);
            page.Key(Key.Down);
            page.Key(Key.PageDown);
            Assert.That((page.Screen.Focus, page.Screen.SelectedPlayIndex), Is.EqualTo((ProfileFocus.Plays, 11)));
            page.Key(Key.End);
            Assert.That((page.Screen.SelectedPlayIndex, page.Screen.ScrollOffset > 0f), Is.EqualTo((19, true)));

            page.TabTo(ProfileFocus.Rail);
            page.Key(Key.Down);
            page.Key(Key.Enter);
            Assert.That(page.Calls, Is.EqualTo(new[] { "picture", "rail Music" }));
            Assert.That(page.Key(Key.Escape), Is.False, "Esc is left to the layer, which closes the page");
        }

        [Test]
        public void AModeWithoutPlaysOffersToFindAChart()
        {
            using var page = new Page();
            page.Load = (k, _) => Task.FromResult(ProfileScenes.Empty().Summary! with { Keymode = k });
            page.Screen.Open(Seven);

            page.TabTo(ProfileFocus.FindChart);
            page.Key(Key.Enter);
            var texts = page.Draw();
            page.Click(ProfileHitKind.FindChart);

            Assert.That(texts, Does.Contain("No plays in 7K yet"));
            Assert.That(page.Calls, Is.EqualTo(new[] { "find 7K", "find 7K" }));
        }

        [Test]
        public void EveryControlAnswersTheMouse()
        {
            var player = new NowPlaying("Midnight Pulse", "Sora Takahashi", 10_000, 100_000, MusicPlayerState.Playing, true, true)
            {
                Liked = false,
                CanOpen = true,
                Cover = new PlayerCover(null, false, 1)
            };
            using var page = new Page(player);
            page.Screen.Open(Four);
            page.Draw();

            int seven = page.Screen.Tabs.ToList().FindIndex(t => t.Keymode == Seven);
            page.Click(ProfileHitKind.Mode, seven);
            Assert.That(page.Screen.ActiveKeymode, Is.EqualTo(Seven));
            page.Draw();
            page.Click(ProfileHitKind.PlayRow, 2);
            Assert.That((page.Screen.SelectedPlayIndex, page.Screen.Focus), Is.EqualTo((2, ProfileFocus.Plays)));
            page.Layer.HandleWheel(-1f, default);
            Assert.That(page.Screen.ScrollOffset, Is.GreaterThan(0f));
            foreach (var hit in page.Screen.Hits.Where(h => h.Kind == ProfileHitKind.Picture).ToList())
            {
                page.Layer.HandlePointerDown(new Vector2(hit.Rect.X + 4f, hit.Rect.Y + 4f), 0);
            }
            foreach (var action in Enum.GetValues<MusicPlayerAction>())
                page.Click(ProfileHitKind.Player, (int)action);
            for (int i = 0; i < MenuRail.Entries.Count; i++)
                page.Click(ProfileHitKind.Rail, i);

            Assert.That(page.Calls, Is.EqualTo(new[]
            {
                "open Replays/sample-2.ortr", "picture", "picture",
                "Previous", "PlayPause", "Next", "Seek 0.50", "Like", "Open",
                "rail Play", "rail Music", "rail Profile", "rail Import", "rail Rulesets", "rail Skins", "rail Settings"
            }));
        }

        [Test]
        public void TheGraphsAreReadWithTheKeyboard()
        {
            using var page = new Page();
            page.Screen.Open(Four);
            Assert.That(page.Screen.FocusOrder(), Does.Contain(ProfileFocus.MainChart).And.Contain(ProfileFocus.Dots));

            page.TabTo(ProfileFocus.Period);
            page.Key(Key.Right);
            Assert.That(page.Screen.Filter.Period, Is.EqualTo(ProfilePeriod.Year));
            page.Key(Key.Enter);
            page.Key(Key.Enter);
            Assert.That((page.Screen.Filter.Period, page.Screen.ActiveKeymode), Is.EqualTo((ProfilePeriod.Month, Four)), "Enter goes round");
            Assert.That(page.Screen.Shown!.Over, Has.Count.EqualTo(30));

            page.TabTo(ProfileFocus.MainChart);
            page.Key(Key.Left);
            var texts = page.Draw();
            var day = page.Screen.Shown!.Over[28].Day;
            Assert.That(texts, Does.Contain(day.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture)));

            page.TabTo(ProfileFocus.Dots);
            page.Key(Key.Right);
            texts = page.Draw();
            var first = page.Screen.Shown!.Dots[0];
            Assert.That(texts.Any(t => t.EndsWith($"difficulty {first.Difficulty:0.0}", StringComparison.Ordinal)), Is.True);
            Assert.That(page.Screen.ActiveKeymode, Is.EqualTo(Four), "the arrows stayed with the graph");
        }

        [Test]
        public void TheMeasuresAndTheCalendarAnswerKeyboardAndMouse()
        {
            using var page = new Page();
            page.Screen.Open(Four);

            page.TabTo(ProfileFocus.Measure);
            page.Key(Key.Right);
            page.Key(Key.Enter);
            Assert.That((page.Screen.Measure, page.Screen.Shown!.Measure), Is.EqualTo((ProfileMeasure.Timing, ProfileMeasure.Timing)));
            page.TabTo(ProfileFocus.Calendar);
            page.Key(Key.Left);
            page.Key(Key.Up);
            var day = ProfileScenes.Today.AddDays(-8);
            Assert.That(page.Draw(), Does.Contain(day.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture)));

            page.Click(ProfileHitKind.Measure, (int)ProfileMeasure.Plays);
            Assert.That(page.Screen.Measure, Is.EqualTo(ProfileMeasure.Plays));
            page.Draw();
            var grid = page.Screen.Hits.Single(h => h.Kind == ProfileHitKind.Calendar).Rect;
            page.Layer.HandlePointerMove(new Vector2(grid.X + 3f, grid.Y + 3f), 0);
            var first = ProfileView.FirstDay(ProfileScenes.Today);
            Assert.That(page.Draw(), Does.Contain(first.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture)));
        }

        [Test]
        public void TheGraphsAnswerTheMouse()
        {
            using var page = new Page();
            page.Screen.Open(Four);
            page.Draw();

            page.Click(ProfileHitKind.Period, (int)ProfilePeriod.All);
            Assert.That(page.Screen.Filter.Period, Is.EqualTo(ProfilePeriod.All));
            page.Draw();
            var graph = page.Screen.Hits.Single(h => h.Kind == ProfileHitKind.MainChart).Rect;
            page.Layer.HandlePointerMove(new Vector2(graph.X + 9f, graph.Y + 9f), 0);
            var texts = page.Draw();

            var first = page.Screen.Shown!.Over[0].Day;
            Assert.That(texts, Does.Contain(first.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture)));
            page.Layer.HandlePointerMove(new Vector2(4f, 1070f), 0);
            Assert.That(page.Draw(), Does.Not.Contain(first.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture)));
        }

        private static Page OnThePlays()
        {
            var page = new Page();
            page.Screen.Open(Four);
            page.TabTo(ProfileFocus.View);
            page.Key(Key.Right);
            Assert.That(page.Screen.Tab, Is.EqualTo(ProfileTab.Plays));
            return page;
        }

        [Test]
        public void TheListIsSearchedSortedAndOpenedWithTheKeyboard()
        {
            using var page = OnThePlays();
            foreach (char character in "lantern par") page.Layer.HandleText(character);
            Assert.That(page.Screen.Shown!.Listed.Select(p => p.Title), Is.Not.Empty.And.All.Contains("Lantern Parade"));
            page.Key(Key.BackSpace);
            Assert.That(page.Screen.Listing.Query, Is.EqualTo("lantern pa"));
            Assert.That((page.Key(Key.Escape), page.Screen.Listing.Query), Is.EqualTo((true, "")));
            Assert.That(page.Key(Key.Escape), Is.False, "nothing left to clear, so the layer closes the page");

            page.TabTo(ProfileFocus.Columns);
            page.Key(Key.Right);
            page.Key(Key.Enter);
            Assert.That((page.Screen.Listing.Sort, page.Screen.Listing.Ascending), Is.EqualTo((ProfileSort.Date, false)));
            var played = page.Screen.Shown!.Listed.Select(p => p.PlayedUtc).ToList();
            Assert.That(played, Is.Ordered.Descending);
            page.Key(Key.Enter);
            Assert.That(page.Screen.Shown!.Listed.Select(p => p.PlayedUtc), Is.Ordered.Ascending);

            page.TabTo(ProfileFocus.List);
            page.Key(Key.Down);
            var play = page.Screen.Shown!.Listed[1];
            page.Key(Key.Enter);
            page.Key(Key.Right);
            page.Key(Key.Enter);
            page.Key(Key.Right);
            page.Key(Key.Enter);
            Assert.That(page.Calls, Is.EqualTo(new[] { $"open {play.ReplayPath}", $"watch {play.ReplayPath}", $"chart {play.ChartHash}" }));
            page.Key(Key.End);
            Assert.That((page.Screen.SelectedRow, page.Screen.ListScroll > 0f),
                Is.EqualTo((page.Screen.Shown!.Listed.Count - 1, true)));
        }

        [Test]
        public void TheFiltersGoThroughWhatThePlaysHaveAndAreCleared()
        {
            using var page = OnThePlays();
            int all = page.Screen.Shown!.Listed.Count;
            page.TabTo(ProfileFocus.Grade);
            page.Key(Key.Enter);
            Assert.That(page.Screen.Filter.Grade, Is.EqualTo("S"));
            Assert.That(page.Screen.Shown!.Listed.Select(p => p.Grade), Is.All.EqualTo("S"));
            page.TabTo(ProfileFocus.Speed);
            page.Key(Key.Left);
            Assert.That(page.Screen.Filter.RatePermille, Is.EqualTo(1100));
            page.TabTo(ProfileFocus.Mods);
            page.Key(Key.Right);
            Assert.That(page.Screen.Filter.Mods, Is.EqualTo(""));
            page.TabTo(ProfileFocus.Clear);
            page.Key(Key.Enter);
            Assert.That((page.Screen.Filter, page.Screen.Shown!.Listed.Count),
                Is.EqualTo((new ProfileFilter(ProfilePeriod.Quarter), all)));
            page.TabTo(ProfileFocus.BestOnly);
            page.Key(Key.Enter);
            Assert.That(page.Screen.Shown!.Listed.Count, Is.GreaterThan(all));
        }

        [Test]
        public void EveryControlOfTheListAnswersTheMouse()
        {
            using var page = new Page();
            page.Screen.Open(Four);
            page.Draw();
            page.Click(ProfileHitKind.SeeAll);
            Assert.That(page.Screen.Tab, Is.EqualTo(ProfileTab.Plays));
            page.Draw();
            page.Click(ProfileHitKind.View, (int)ProfileTab.Overview);
            Assert.That(page.Screen.Tab, Is.EqualTo(ProfileTab.Overview));
            page.Draw();
            page.Click(ProfileHitKind.View, (int)ProfileTab.Plays);
            page.Draw();

            int best = page.Screen.Shown!.Listed.Count;
            page.Click(ProfileHitKind.BestOnly);
            Assert.That(page.Screen.Shown!.Listed.Count, Is.GreaterThan(best));
            foreach (var sort in Enum.GetValues<ProfileSort>())
            {
                page.Draw();
                page.Click(ProfileHitKind.Sort, (int)sort);
                Assert.That(page.Screen.Listing.Sort, Is.EqualTo(sort));
            }
            page.Draw();
            page.Click(ProfileHitKind.Search);
            Assert.That(page.Screen.Focus, Is.EqualTo(ProfileFocus.Search));
            foreach (var kind in new[] { ProfileHitKind.Grade, ProfileHitKind.Speed, ProfileHitKind.Mods })
            {
                page.Draw();
                page.Click(kind);
            }
            Assert.That((page.Screen.Filter.Grade, page.Screen.Filter.RatePermille, page.Screen.Filter.Mods),
                Is.EqualTo(("S", (int?)1000, "")));
            page.Draw();
            page.Click(ProfileHitKind.Clear);
            Assert.That(page.Screen.Filter.Narrows, Is.False);
            page.Draw();
            page.Layer.HandleWheel(-2f, default);
            Assert.That(page.Screen.ListScroll, Is.GreaterThan(0f));
            page.Layer.HandleWheel(20f, default);
            var texts = page.Draw();
            Assert.That(texts, Does.Contain("Best play per chart only"));
            Assert.That(page.Screen.Hits.Count(h => h.Kind == ProfileHitKind.Row), Is.LessThanOrEqualTo(14), "only rows in view are drawn");
            var play = page.Screen.Shown!.Listed[2];
            page.Click(ProfileHitKind.Row, 2);
            page.Click(ProfileHitKind.RowWatch, 2);
            page.Click(ProfileHitKind.RowChart, 2);
            Assert.That(page.Calls, Is.EqualTo(new[] { $"open {play.ReplayPath}", $"watch {play.ReplayPath}", $"chart {play.ChartHash}" }));

            foreach (char character in "zzz") page.Layer.HandleText(character);
            var nothing = page.Draw();
            Assert.That(nothing, Does.Contain("Nothing found"));
            var button = page.Screen.Hits.Last(h => h.Kind == ProfileHitKind.Clear).Rect;
            page.Layer.HandlePointerDown(new Vector2(button.X + button.Width / 2f, button.Y + button.Height / 2f), 0);
            Assert.That(page.Screen.Listing.Query, Is.Empty);
        }

        [Test]
        public void ADotOpensTheListOnItsPlayAndReopeningKeepsThePlace()
        {
            using var page = new Page();
            page.Screen.Open(Four);
            page.TabTo(ProfileFocus.Dots);
            page.Key(Key.Right);
            var play = page.Screen.Shown!.Dots[0].Play;
            page.Key(Key.Enter);
            Assert.That((page.Screen.Tab, page.Screen.Listing.BestOnly), Is.EqualTo((ProfileTab.Plays, false)));
            Assert.That(page.Screen.Shown!.Listed[page.Screen.SelectedRow].Id, Is.EqualTo(play.Id));

            float scroll = page.Screen.ListScroll;
            page.Screen.Close();
            page.Screen.Reopen();
            Assert.That((page.Screen.IsOpen, page.Screen.Tab, page.Screen.Focus), Is.EqualTo((true, ProfileTab.Plays, ProfileFocus.List)));
            Assert.That((page.Screen.Shown!.Listed[page.Screen.SelectedRow].Id, page.Screen.ListScroll), Is.EqualTo((play.Id, scroll)));

            page.Screen.Close();
            page.Screen.Open(Four);
            Assert.That((page.Screen.Tab, page.Screen.SelectedRow), Is.EqualTo((ProfileTab.Overview, 0)), "opened anew");
        }

        [Test]
        public async Task TheRetryButtonAnswersTheMouse()
        {
            using var page = new Page();
            page.Load = (_, _) => Task.FromException<ProfileModeSummary>(new InvalidOperationException("ERR_SIMULATED: locked"));
            page.Screen.Open(Four);
            await page.Screen.ActiveLoadTask;
            page.Draw();
            page.Load = (k, _) => Task.FromResult(Summary(k, 2));

            page.Click(ProfileHitKind.Retry);
            await page.Screen.ActiveLoadTask;

            Assert.That(page.Screen.LoadState, Is.EqualTo(ProfileLoadState.Success));
        }

        [Test]
        public void ModeTabsThatDoNotFitAreSteppedThroughWithTheArrows()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var tabs = Enumerable.Range(1, 18).Select(k => new ProfileModeTab(KeymodeKey.Vsrg(k), 1))
                .Concat(Enumerable.Range(2, 12).Select(k => new ProfileModeTab(KeymodeKey.Vsrg(k, 1UL), 1))).ToList();
            var scene = ProfileScenes.Overview() with { Tabs = tabs, ActiveTab = 9 };
            var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            List<ProfileHit> hits = new();
            canvas.DrawAndRecord("profile-many-tabs", r =>
            {
                r.SetVirtualViewport(ProfileView.Width, ProfileView.Height);
                hits = new ProfileView().Draw(new UiPainter(r, theme(UiCapture.BuildVsrgSampleCharts()[0]), canvas.Images), scene);
            });

            var shown = hits.Where(h => h.Kind == ProfileHitKind.Mode).Select(h => h.Index).ToList();
            Assert.That(shown, Does.Contain(9));
            Assert.That(shown.Count, Is.LessThan(tabs.Count));
            Assert.That(hits.Where(h => h.Kind == ProfileHitKind.ModeStep).Select(h => h.Index), Is.EqualTo(new[] { -1, 1 }));
            var player = hits.First(h => h.Kind == ProfileHitKind.Player).Rect;
            Assert.That(hits.Where(h => h.Kind is ProfileHitKind.Mode or ProfileHitKind.ModeStep).Max(h => h.Rect.Right),
                Is.LessThanOrEqualTo(player.X));
        }

        [Test]
        public void TheLayerTakesEveryEventAndClosesOnEscAndCtrlP()
        {
            using var page = new Page();
            var host = QuietHost.Create();
            var stack = new InputStack(new RootShortcutsLayer(host));
            stack.Push(new ProfileInputLayer(host, page.Screen));
            TimestampedKeyEvent Press(Key key, ModifierKeys modifiers = ModifierKeys.None) => new(key, true, modifiers, 0);

            foreach (var close in new[] { Press(Key.Escape), Press(Key.P, ModifierKeys.Control) })
            {
                page.Screen.Open(Four);
                Assert.That(stack.Text('a'), Is.True);
                stack.KeyDown(close);
                Assert.That(page.Screen.IsOpen, Is.False);
            }
            Assert.That(page.Calls, Is.EqualTo(new[] { "closed", "closed" }));
        }

        /// <summary>A game that does nothing and whose window is the canvas, so window and canvas points are the same.</summary>
        public class QuietHost : DispatchProxy
        {
            public static IGameInputHost Create() => Create<IGameInputHost, QuietHost>();

            protected override object? Invoke(MethodInfo? method, object?[]? args)
            {
                if (method!.Name == nameof(IGameInputHost.ToCanvas)) return args![0];
                var type = method.ReturnType;
                return type == typeof(void) || !type.IsValueType ? null : Activator.CreateInstance(type);
            }
        }
    }
}
