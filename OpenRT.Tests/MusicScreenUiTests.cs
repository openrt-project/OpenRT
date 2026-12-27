using System.Numerics;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Localization;
using OpenRT.Tests.Localization;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The music screen drawn by the real renderer: every state readable and whole, in both themes.</summary>
    [TestFixture]
    public class MusicScreenUiTests
    {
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
            UiPainter.Audit = null;
            canvas?.Dispose();
            canvas = null;
        }

        private static PreviewChart Chart => UiCapture.BuildVsrgSampleCharts()[0];

        private static readonly string[] States = MusicScenes.All().Select(s => s.Name).ToArray();

        private static IEnumerable<TestCaseData> Cases() =>
            from state in States
            from mode in new[] { ThemeMode.Light, ThemeMode.Dark }
            select new TestCaseData(state, mode);

        // Songs without music art are cut to their column by design; the long sample title and artist stand for them.
        private static bool IsLongSample(string text) =>
            text.Contains("Extraordinarily", StringComparison.Ordinal) || text.Contains("Lantern Club and", StringComparison.Ordinal);

        private static void AssertReadable(UiShotAudit audit)
        {
            var cut = audit.Findings.Where(f => f.AuditId == "cut-text" && f.Severity == UiSeverity.Warn && !IsLongSample(f.Text)).ToList();
            var other = audit.Findings.Where(f => f.Severity == UiSeverity.Fail && f.AuditId != "cut-text").ToList();
            var codes = audit.Findings.Where(f => f.Text.Contains("ERR_", StringComparison.Ordinal)).ToList();
            string Format(IEnumerable<UiFinding> items) =>
                string.Join("\n", items.Select(f => $"  [{f.AuditId}] \"{f.Text}\" ({f.Detail}; {f.Measured:0.##} of {f.Threshold:0.##})"));

            Assert.Multiple(() =>
            {
                Assert.That(audit.TextCount, Is.GreaterThan(0), audit.Shot);
                Assert.That(audit.Unattributed, Is.Zero, audit.Shot);
                Assert.That(other, Is.Empty, $"{audit.Shot}:\n{Format(other)}");
                Assert.That(cut, Is.Empty, $"{audit.Shot}: cut text:\n{Format(cut)}");
                Assert.That(codes, Is.Empty, audit.Shot);
            });
        }

        [TestCaseSource(nameof(Cases))]
        public void EveryStateIsReadableInEveryAccent(string state, ThemeMode mode)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var model = MusicScenes.All().Single(s => s.Name == state).Model;
            var view = new MusicView();

            foreach (var (accent, theme) in canvas.ThemesFor(mode))
            {
                var audit = canvas.DrawAndAudit($"music-{state}-{mode}-{accent}", r =>
                {
                    r.SetVirtualViewport(MusicView.Width, MusicView.Height);
                    var p = new UiPainter(r, theme(Chart), canvas.Images);
                    view.Draw(p, model, MusicScenes.PositionMs, null, null);
                });
                AssertReadable(audit);
            }
        }

        [TestCase(ThemeMode.Light)]
        [TestCase(ThemeMode.Dark)]
        public void ASmallWindowDrawsTheSameReadableScreen(ThemeMode mode)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var target = Stage3UiAuditTests.HeadlessCanvas.ReducedTarget(canvas.Device, 1280, 720);
            using var renderer = new VeldridRenderer(canvas.Device, 1280, 720, target.Framebuffer.OutputDescription);
            using var images = new UiImageCache(renderer.TextureManager);
            var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = mode });
            var view = new MusicView();

            foreach (var (state, model) in MusicScenes.All())
            {
                var recorder = new UiTextRecorder();
                recorder.Begin();
                UiPainter.Audit = recorder;
                try
                {
                    renderer.Begin(target.Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
                    renderer.SetVirtualViewport(MusicView.Width, MusicView.Height);
                    view.Draw(new UiPainter(renderer, theme(Chart), images), model, MusicScenes.PositionMs, null, null);
                    renderer.End(present: false);
                }
                finally
                {
                    UiPainter.Audit = null;
                }
                var texts = recorder.End();
                AssertReadable(UiAudits.Run($"music-{state}-{mode}-720p", texts, UiAuditRules.Default, recorder.Unattributed));
            }
        }

        [Test]
        public void TheControlsStayOnTheCanvasAndApartFromOneAnother()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            var view = new MusicView();

            foreach (var (state, model) in MusicScenes.All())
            {
                List<MusicHit> hits = new();
                canvas.DrawAndRecord($"music-hits-{state}", r =>
                {
                    r.SetVirtualViewport(MusicView.Width, MusicView.Height);
                    hits = view.Draw(new UiPainter(r, theme(Chart), canvas.Images), model, MusicScenes.PositionMs, null, null);
                });

                // The areas hold other controls, and a row holds its own two buttons.
                var controls = hits.Where(h => h.Kind is not (MusicHitKind.ListArea or MusicHitKind.QueueArea)).ToList();
                Assert.Multiple(() =>
                {
                    for (int i = 0; i < controls.Count; i++)
                    {
                        var a = controls[i];
                        Assert.That(a.Rect.X >= 0f && a.Rect.Right <= MusicView.Width && a.Rect.Y >= 0f && a.Rect.Bottom <= MusicView.Height,
                            $"{state}: {a.Kind} leaves the canvas");
                        for (int j = i + 1; j < controls.Count; j++)
                        {
                            var b = controls[j];
                            if (Holds(a.Kind, b.Kind) && a.Index == b.Index) continue;
                            bool apart = a.Rect.Right <= b.Rect.X || b.Rect.Right <= a.Rect.X || a.Rect.Bottom <= b.Rect.Y || b.Rect.Bottom <= a.Rect.Y;
                            Assert.That(apart, $"{state}: {a.Kind} {a.Index} overlaps {b.Kind} {b.Index}");
                        }
                    }
                });
            }
        }

        private static bool Holds(MusicHitKind outer, MusicHitKind inner) =>
            outer == MusicHitKind.Row && inner is MusicHitKind.RowLike or MusicHitKind.RowQueue
            || outer == MusicHitKind.QueueRow && inner == MusicHitKind.QueueRemove;

        /// <summary>The screen over a player and a library, drawn by the real renderer, with a pointer to use on it.</summary>
        private sealed class Drawn : IDisposable
        {
            private readonly Func<PreviewChart, UiSkin> theme;

            public Drawn(params string[] titles)
            {
                Library = new MusicTestLibrary();
                Sets = Library.Songs(titles);
                Player = Library.Loaded(Sets);
                Screen = new MusicScreen(new MusicScreenEnvironment { Player = Player, Background = work => work() });
                Screen.Open();
                theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Light });
                Draw();
            }

            public MusicTestLibrary Library { get; }
            public List<BeatmapSet> Sets { get; }
            public MusicPlayer Player { get; }
            public MusicScreen Screen { get; }

            public IReadOnlyList<string> Draw()
            {
                Player.Update(0);
                Screen.Publish();
                var (_, texts) = canvas!.DrawAndRecord("music-pointer", r => Screen.Draw(r, theme, canvas.Images, Chart, null));
                return texts.Select(t => t.Text).ToList();
            }

            public Vector2 Centre(MusicHitKind kind, int index = -1)
            {
                var rect = Screen.Hits.First(h => h.Kind == kind && (index < 0 || h.Index == index)).Rect;
                return new Vector2(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);
            }

            /// <summary>A press and release on what the last frame drew, without drawing first.</summary>
            public void Click(MusicHitKind kind, int index = -1)
            {
                var at = Centre(kind, index);
                Screen.PointerDown(at);
                Screen.PointerUp(at);
            }

            public void Dispose()
            {
                Player.Dispose();
                Library.Dispose();
            }
        }

        private static Drawn Drawing(params string[] titles)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            return new Drawn(titles);
        }

        private static Drawn Queued(params string[] titles)
        {
            var drawn = Drawing(titles);
            foreach (string title in titles) drawn.Player.Add(title);
            drawn.Draw();
            return drawn;
        }

        [Test]
        public void ADraggedSongIsStillTheOneMovedWhenTheSongAboveItStarts()
        {
            using var drawn = Queued("Alpha", "Bravo", "Charlie", "Delta");
            var from = drawn.Centre(MusicHitKind.QueueRow, 2);
            var to = drawn.Centre(MusicHitKind.QueueRow, 3);
            drawn.Screen.PointerDown(from);
            drawn.Screen.PointerMoved(to);

            drawn.Player.Next();
            drawn.Draw();
            drawn.Screen.PointerUp(to);

            Assert.That(drawn.Player.Queue.UpNext, Is.EqualTo(new[] { "Bravo", "Delta", "Charlie" }));
        }

        [Test]
        public void ADraggedSongThatStartsIsLetGoAndNothingElseMoves()
        {
            using var drawn = Queued("Alpha", "Bravo", "Charlie");
            var from = drawn.Centre(MusicHitKind.QueueRow, 0);
            var to = drawn.Centre(MusicHitKind.QueueRow, 1);
            drawn.Screen.PointerDown(from);
            drawn.Screen.PointerMoved(to);

            drawn.Player.Next();
            drawn.Draw();
            drawn.Screen.PointerUp(to);

            Assert.That(drawn.Player.Queue.UpNext, Is.EqualTo(new[] { "Bravo", "Charlie" }));
        }

        [Test]
        public void ASeekBarHeldPastTheSongsEndDoesNotSeekTheNextSong()
        {
            using var drawn = Drawing("Alpha", "Bravo");
            drawn.Click(MusicHitKind.Row, 0);
            drawn.Draw();
            var bar = drawn.Centre(MusicHitKind.Seek);
            drawn.Screen.PointerDown(bar);

            drawn.Player.Next();
            drawn.Draw();
            drawn.Screen.PointerUp(bar);
            drawn.Player.Update(0);

            Assert.That(drawn.Player.CurrentKey, Is.EqualTo("Bravo"));
            Assert.That(drawn.Player.PositionMs, Is.LessThan(20_000), "the middle of the bar is 30 s");
        }

        [Test]
        public void ASongHeldAtTheEdgeOfUpNextScrollsTheListUnderIt()
        {
            using var drawn = Queued(Enumerable.Range(0, 14).Select(i => $"Song {i:00}").ToArray());
            var from = drawn.Centre(MusicHitKind.QueueRow, 0);
            var edge = new Vector2(from.X, MusicView.QueueArea.Bottom - 5f);
            drawn.Screen.PointerDown(from);
            drawn.Screen.PointerMoved(edge);

            // The pointer now holds still: only time scrolls the list.
            HangGuard.Until(() =>
            {
                if (drawn.Screen.Hits.Any(h => h.Kind == MusicHitKind.QueueRow && h.Index == 13 && h.Rect.Height >= MusicView.QueuePitch - 1f)) return true;
                drawn.Draw();
                return false;
            }, "the list to scroll to its end");
            drawn.Screen.PointerUp(edge);

            Assert.That(drawn.Player.Queue.UpNext[13], Is.EqualTo("Song 00"));
        }

        [Test]
        public void TheWheelDuringADragMovesWhereTheSongLands()
        {
            using var drawn = Queued(Enumerable.Range(0, 14).Select(i => $"Song {i:00}").ToArray());
            var from = drawn.Centre(MusicHitKind.QueueRow, 0);
            var to = drawn.Centre(MusicHitKind.QueueRow, 3);
            drawn.Screen.PointerDown(from);
            drawn.Screen.PointerMoved(to);

            drawn.Screen.Wheel(-2f, to);
            drawn.Draw();
            drawn.Screen.PointerUp(to);

            Assert.That(drawn.Player.Queue.UpNext[5], Is.EqualTo("Song 00"));
        }

        [Test]
        public void AClickActsOnTheSongThatWasDrawnThere()
        {
            using var drawn = Drawing("Bravo", "Charlie");

            drawn.Player.LibraryLoaded(drawn.Sets.Append(drawn.Library.Song("Alpha")).ToList(), everyFolderPresent: true);
            drawn.Player.Update(0);
            drawn.Screen.Publish();
            drawn.Click(MusicHitKind.Row, 0);

            Assert.That(drawn.Player.CurrentKey, Is.EqualTo("Bravo"));
        }

        [Test]
        public void RemovingByClickRemovesTheQueuedSongThatWasDrawnThere()
        {
            using var drawn = Queued("Alpha", "Bravo", "Charlie");

            drawn.Player.Next();
            drawn.Click(MusicHitKind.QueueRemove, 1);

            Assert.That(drawn.Player.Queue.UpNext, Is.EqualTo(new[] { "Charlie" }));
        }

        [Test]
        public void AClickOnAQueuedSongPlaysItAndASmallSlipDoesNotDrag()
        {
            using var drawn = Queued("Alpha", "Bravo", "Charlie");
            var at = drawn.Centre(MusicHitKind.QueueRow, 1);

            drawn.Screen.PointerDown(at);
            drawn.Screen.PointerMoved(at + new Vector2(3f, 3f));
            drawn.Screen.PointerUp(at + new Vector2(3f, 3f));
            drawn.Player.Update(0);

            Assert.That((drawn.Player.CurrentKey, drawn.Player.IsListening), Is.EqualTo(("Bravo", true)));
            Assert.That(drawn.Player.Queue.UpNext, Is.EqualTo(new[] { "Alpha", "Charlie" }));
        }

        [Test]
        public void AClickedButtonTakesTheFocusFromTheSearchBox()
        {
            using var drawn = Drawing("Alpha", "Bravo");
            drawn.Click(MusicHitKind.Row, 0);
            drawn.Draw();
            drawn.Click(MusicHitKind.Search);

            drawn.Click(MusicHitKind.Next);
            drawn.Draw();
            drawn.Screen.HandleKey(Key.Space, ModifierKeys.None);
            drawn.Screen.HandleText(' ');

            Assert.That((drawn.Screen.Focus, drawn.Screen.Query, drawn.Player.IsPlaying), Is.EqualTo((MusicFocus.Next, "", false)));
        }

        [Test]
        public void EscLetsGoOfADraggedSongBeforeAnythingElse()
        {
            using var drawn = Queued("Alpha", "Bravo", "Charlie");
            drawn.Screen.HandleText('a');
            drawn.Draw();
            var from = drawn.Centre(MusicHitKind.QueueRow, 0);
            var to = drawn.Centre(MusicHitKind.QueueRow, 2);
            drawn.Screen.PointerDown(from);
            drawn.Screen.PointerMoved(to);

            Assert.That(drawn.Screen.HandleKey(Key.Escape, ModifierKeys.None), Is.True);
            drawn.Screen.PointerUp(to);

            Assert.That(drawn.Screen.Query, Is.EqualTo("a"));
            Assert.That(drawn.Player.Queue.UpNext, Is.EqualTo(new[] { "Alpha", "Bravo", "Charlie" }));
            Assert.That(drawn.Player.IsListening, Is.False);
        }

        [Test]
        public void TheWheelScrollsWhatItIsOver()
        {
            using var drawn = Queued(Enumerable.Range(0, 30).Select(i => $"Song {i:00}").ToArray());
            int First(MusicHitKind kind) => drawn.Screen.Hits.First(h => h.Kind == kind).Index;
            var list = drawn.Centre(MusicHitKind.ListArea);
            var queue = drawn.Centre(MusicHitKind.QueueArea);

            drawn.Screen.Wheel(-1f, list);
            drawn.Draw();
            Assert.That((First(MusicHitKind.Row), First(MusicHitKind.QueueRow)), Is.EqualTo((2, 0)));

            drawn.Screen.Wheel(-3f, queue);
            drawn.Draw();
            Assert.That((First(MusicHitKind.Row), First(MusicHitKind.QueueRow)), Is.EqualTo((2, 3)));

            drawn.Screen.Wheel(100f, list);
            drawn.Screen.Wheel(100f, queue);
            drawn.Draw();
            Assert.That((First(MusicHitKind.Row), First(MusicHitKind.QueueRow)), Is.EqualTo((0, 0)));
        }

        [Test]
        public void ALibraryOfKeySoundedSongsSaysWhichSongsShowUp()
        {
            using var drawn = Drawing("Alpha");
            var keySounded = drawn.Library.Song("Bravo");
            keySounded.AudioIsKeySound = true;

            drawn.Player.LibraryLoaded(new[] { keySounded }, everyFolderPresent: true);

            Assert.That(drawn.Draw(), Has.Member(Texts.Music.LibraryNoAudio()));
        }

        [Test]
        public void ModeNamesAreChosenAsTheyAreDrawn()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var model = MusicScenes.Playing();
            var view = new MusicView();
            var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            List<string> Draw() => canvas.DrawAndRecord("music-modes", r =>
            {
                r.SetVirtualViewport(MusicView.Width, MusicView.Height);
                view.Draw(new UiPainter(r, theme(Chart), canvas.Images), model, MusicScenes.PositionMs, null, null);
            }).Texts.Select(t => t.Text).ToList();
            // A name longer than its column is counted instead of drawn, so only the names that always show are asked for here.
            Assert.That(Draw(), Has.Member(Texts.Common.ModeKeys(4)).And.Member(Texts.Common.TypingMode()));

            using var folder = new TextFolder();
            folder.Write("en", "common",
                "common-typing-mode = Letters\ncommon-mode-keys = { $keys } lanes\ncommon-mode-keys-scratch = { $keys } and { $scratch }\n");
            using var used = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }));

            // The same view, which has drawn these rows before.
            Assert.That(Draw(), Has.Member("4 lanes").And.Member("7 and 1").And.Member("Letters"));
        }

        [Test]
        public void TheLineUnderAnEmptyUpNextSaysWhatFollows()
        {
            using var drawn = Drawing("Alpha", "Bravo");
            string following = Texts.Music.QueueEmptyListOrder();
            Assert.That(drawn.Draw(), Has.None.EqualTo(following), "nothing plays yet");

            drawn.Click(MusicHitKind.Row, 0);
            Assert.That(drawn.Draw(), Has.Member(following));

            drawn.Player.Queue.Repeat = RepeatMode.Off;
            drawn.Player.Next();
            Assert.That(drawn.Draw(), Has.Member(Texts.Music.QueueEmptyListEnds()));

            drawn.Player.CycleRepeat();
            drawn.Player.CycleRepeat();
            Assert.That(drawn.Draw(), Has.Member(Texts.Music.QueueEmptyRepeatOne()));

            drawn.Player.Queue.Shuffle = true;
            drawn.Player.CycleRepeat();
            Assert.That(drawn.Draw(), Has.Member(Texts.Music.QueueEmptyShuffle()), "one song is left to hear");
            drawn.Player.Next();
            Assert.That(drawn.Draw(), Has.Member(Texts.Music.QueueEmptyListEnds()), "every song has been heard");
        }

        [Test]
        public void ClicksAndDragsOnTheDrawnScreenActOnWhatTheyHit()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var library = new MusicTestLibrary();
            var sets = library.Songs("Alpha", "Bravo", "Charlie");
            var player = library.Loaded(sets);
            player.Add("Alpha");
            player.Add("Bravo");
            player.Add("Charlie");
            var screen = new MusicScreen(new MusicScreenEnvironment { Player = player, Background = work => work() });
            screen.Open();
            var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Light });

            void Draw()
            {
                player.Update(0);
                screen.Publish();
                canvas!.DrawAndRecord("music-clicks", r => screen.Draw(r, theme, canvas.Images, Chart, null));
            }

            Vector2 Centre(MusicHitKind kind, int index = -1)
            {
                var rect = screen.Hits.First(h => h.Kind == kind && (index < 0 || h.Index == index)).Rect;
                return new Vector2(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);
            }

            void Click(MusicHitKind kind, int index = -1)
            {
                var at = Centre(kind, index);
                screen.PointerDown(at);
                screen.PointerUp(at);
                Draw();
            }

            Draw();
            screen.PointerDown(Centre(MusicHitKind.QueueRow, 0));
            screen.PointerMoved(Centre(MusicHitKind.QueueRow, 2));
            screen.PointerUp(Centre(MusicHitKind.QueueRow, 2));
            Assert.That(player.Queue.UpNext, Is.EqualTo(new[] { "Bravo", "Charlie", "Alpha" }), "dragged to the end");
            Draw();

            Click(MusicHitKind.QueueRemove, 1);
            Assert.That(player.Queue.UpNext, Is.EqualTo(new[] { "Bravo", "Alpha" }));
            Click(MusicHitKind.RowLike, 1);
            Assert.That(player.IsLiked("Bravo"), Is.True);
            Click(MusicHitKind.Set, (int)OpenRT.Beatmaps.MusicSet.Liked);
            Assert.That(screen.Rows.Select(r => r.Key), Is.EqualTo(new[] { "Bravo" }));
            Click(MusicHitKind.Row, 0);
            Assert.That(player.CurrentKey, Is.EqualTo("Bravo"));
        }
    }
}
