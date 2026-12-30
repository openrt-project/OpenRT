using System.Diagnostics;
using System.IO.Compression;
using System.Numerics;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Input;
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// "Try again" in the game itself: what the drawn frames show while the screen goes black and gets light again, what the
    /// input does meanwhile, and that the play that comes is the same as a freshly started one. The update thread's own tick
    /// takes the input, the clock of the hold meters and of the screen change is held by the test, and frames are drawn without
    /// a window.
    /// </summary>
    [TestFixture]
    public class RetryTests
    {
        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        private string root = "";
        private AudioManager audio = null!;
        private readonly List<Rig> rigs = new();

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate(fullPicture: true);
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            canvas?.Dispose();
            canvas = null;
        }

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-retry-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS audio device not available in this test environment");
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var rig in rigs) rig.Dispose();
            rigs.Clear();
            audio.Dispose();
            HangGuard.Until(() =>
            {
                try
                {
                    if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
                    return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return false;
                }
            }, "the game to let go of its files");
        }

        // A game with what a play, its pause menu and its results need, without a window.
        internal sealed class Rig : IDisposable
        {
            private readonly Stage3UiAuditTests.HeadlessCanvas canvas;
            public readonly Game Game;
            public readonly SkinManager Skins;
            public readonly ModManager Mods = new();
            public readonly InputStack Input;
            public readonly IGameInputHost Host;
            public long Clock = 100_000;

            public Rig(string dir, AudioManager audio, Stage3UiAuditTests.HeadlessCanvas canvas)
            {
                this.canvas = canvas;
                Directory.CreateDirectory(dir);
                Skins = new SkinManager(Path.Combine(dir, "Skins"));
                Skins.BackgroundColour.Value = "#FFFFFF";
                Skins.ShowFps.Value = false;
                var database = OpenRtDatabase.Open(dir);
                var writes = new DatabaseWriteQueue(database);
                var library = new LibraryStore(database, writes);
                var plays = new PlayStore(database, writes);
                var scores = new ScoreProcessor();
                var playfield = new PlayfieldDrawable(Skins, audio, scores) { RelativeSizeAxes = Axes.Both, Size = Vector2.One };
                var autoplay = new AutoplayEngine(playfield, audio, scores) { IsEnabled = false };
                var ratings = new RatingCache(Path.Combine(dir, "ratings.json"), persist: false);
                var od = new OdOverrideRatings();
                var toasts = new NotificationOverlay(_ => UiSkin.CreateDefault());
                var focus = new FocusVisibility();
                var settings = new SettingsEnvironment(Skins, audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { });
                var settingsScreen = new SettingsScreen(settings, () => { }, (_, _) => { });
                var sidebar = new SettingsSidebar(settings, () => { }, (_, _) => { });
                var modSelect = new ModSelectScreen(Mods, Skins.RhythmJudgeLevel);
                var rulesets = new RulesetLibrary(dir);

                Game = new Game(new StorageLocation(dir, StorageKind.Temporary));
                Set("skinManager", Skins);
                Set("audioManager", audio);
                Set("modManager", Mods);
                Set("modSelect", modSelect);
                Set("songSelectScreen", new SongSelectScreen(dir));
                Set("settingsScreen", settingsScreen);
                Set("settingsSidebar", sidebar);
                Set("currentSkinEditor", new SkinEditorScreen(new SkinEditorEnvironment(Skins, Path.Combine(dir, "Exports"), () => false, (_, _) => { }, toasts), () => { }));
                Set("rulesetLibrary", rulesets);
                Set("rulesetEditor", new RulesetEditorScreen(new RulesetEditorEnvironment(rulesets, Skins.ColourPickerMode), () => { }));
                Set("chartList", new ChartList());
                Set("scoreProcessor", scores);
                Set("playfield", playfield);
                Set("autoplay", autoplay);
                Set("typingGameMode", new TypingGameMode(playfield, autoplay, scores, Get<ReplayRecorder>("replayRecorder")));
                Set("notificationOverlay", toasts);
                Set("volumeControl", new VolumeControlState(new AudioVolumeLevels(audio)));
                Set("database", database);
                Set("dbWriteQueue", writes);
                Set("libraryStore", library);
                Set("playStore", plays);
                Set("ratingStore", new RatingStore(database, writes));
                Set("ratingCache", ratings);
                Set("odRatings", od);
                Set("shownRatings", new ShownRatings(ratings, od));
                Set("ortmConversionWorker", new OrtmConversionWorker(dir, library, persist: false));
                var resolve = typeof(Game).GetMethod("ResolveReplayChart", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var scannerType = typeof(ReplayRepairScanner);
                var chartResolver = scannerType.GetConstructors()[0].GetParameters()[2].ParameterType;
                Set("replayRepairScanner", new ReplayRepairScanner(dir, plays, (dynamic)Delegate.CreateDelegate(chartResolver, Game, resolve), persist: false));
                var uiSkins = new UiSkinLibrary(UiSkinLibrary.FindDirectory(dir), watch: false);
                Set("uiSkins", uiSkins);
                Set("skinGallery", new SkinGallery(uiSkins, _ => PreviewData.Samples(), Skins, () => (null, null)));
                Set("renderer", canvas.Renderer);
                Set("libraryApplied", true);
                Set("frozenHoldClockMs", Clock);
                Call("CreateMusic");
                Call("CreateProfile");
                // Pointer positions map onto the menus' canvases as in a window of this size.
                Set("canvasWindowSize", (Func<(int Width, int Height)>)(() => (1920, 1080)));

                var hostType = typeof(Game).GetNestedType("InputHost", BindingFlags.NonPublic)!;
                Host = (IGameInputHost)Activator.CreateInstance(hostType, Game)!;
                Input = GameInputLayout.Create(Host, settingsScreen, sidebar, modSelect, focus, toasts, () => new Vector2(1920f, 1080f));
                Set("inputStack", Input);
            }

            private static FieldInfo Field(string name) => typeof(Game).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)
                ?? throw new MissingFieldException(name);
            public void Set(string name, object? value) => Field(name).SetValue(Game, value);
            public T Get<T>(string name) => (T)Field(name).GetValue(Game)!;
            public object? Call(string method, params object?[] arguments) =>
                typeof(Game).GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(Game, arguments);

            public ScreenState Screen => Get<ScreenState>("currentScreen");
            public AudioTrack? Track => Get<AudioTrack?>("currentTrack");
            public LeadInClock LeadIn => Get<LeadInClock>("leadIn");
            public bool Waiting => Get<bool>("awaitingSounds");
            public VsrgGameMode Lanes => Get<VsrgGameMode>("vsrgGameMode");
            public PlayfieldDrawable Typing => Get<PlayfieldDrawable>("playfield");
            public ReplayRecorder Recorder => Get<ReplayRecorder>("replayRecorder");
            public ScoreProcessor Scores => Get<ScoreProcessor>("scoreProcessor");

            public void Start(BeatmapSet set) => Call("StartGameplay", set, set.Difficulties[0], PlayStart.First);

            public void Tick()
            {
                Set("ratingsPausedForPlay", Screen == ScreenState.Gameplay);
                Call("UpdateStep", 1.0);
            }

            public void Advance(long ms)
            {
                Clock += ms;
                Set("frozenHoldClockMs", Clock);
                Tick();
            }

            public void Key(Veldrid.Key key, bool down)
            {
                Get<InputEventQueue>("inputQueue").EnqueueKey(key, down, ModifierKeys.None, (double)Clock, false);
                Tick();
            }

            public void Tap(Veldrid.Key key)
            {
                Key(key, true);
                Key(key, false);
            }

            /// <summary>Asks for a retry with a hold time of 0 and runs until the new play is there.</summary>
            public void RetryNow()
            {
                int hold = Skins.RetryHoldMs.Value;
                Skins.RetryHoldMs.Value = 0;
                var before = LeadIn;
                Tap(Veldrid.Key.Tilde);
                for (int i = 0; i < 40 && ReferenceEquals(LeadIn, before); i++) Advance(10);
                Assert.That(LeadIn, Is.Not.SameAs(before), "the play was started again");
                // The tick that hands on what was held back while the screen fell.
                Tick();
                Skins.RetryHoldMs.Value = hold;
            }

            /// <summary>
            /// The frame as the draw thread would draw it now: the brightness of a patch of background at the left edge, which
            /// no playfield, card or note reaches, and that of the brightest pixel anywhere.
            /// </summary>
            public (double Background, int Brightest) Frame()
            {
                Call("DrawFrame", canvas.Target.Framebuffer);
                var pixels = canvas.Target.ReadPixels();
                int width = (int)canvas.Target.Width, height = (int)canvas.Target.Height;
                long sum = 0;
                int count = 0, brightest = 0;
                for (int i = 0; i < pixels.Length; i++)
                {
                    var pixel = pixels[i];
                    int value = pixel.R + pixel.G + pixel.B;
                    brightest = Math.Max(brightest, value);
                    int x = i % width, y = i / width;
                    if (x >= width / 16 || y < height / 3 || y >= height * 2 / 3) continue;
                    sum += value;
                    count++;
                }
                return (sum / (3.0 * count), brightest / 3);
            }

            public void Dispose()
            {
                if (Screen != ScreenState.SongSelect) Call("ReturnToSongSelect");
                Call("WaitForPendingReplaySaves");
                // The canvas and the audio device belong to the fixture, which the game must not free.
                Set("renderer", null);
                Set("audioManager", null);
                Game.Dispose();
            }
        }

        // The update tick lays the play out for the window's size, so every rig has a renderer.
        private Rig NewRig()
        {
            if (canvas == null) Assert.Ignore("no Vulkan device to draw with");
            var rig = new Rig(Path.Combine(root, "data" + rigs.Count), audio, canvas);
            rigs.Add(rig);
            return rig;
        }

        // ---------------------------------------------------------------- charts

        private static byte[] Tone(int seconds) =>
            KeySoundTestKit.Wave(Enumerable.Range(0, KeySoundTestKit.Rate * seconds).Select(i => (short)(i % 200 - 100)).ToArray());

        private BeatmapSet Osu(string name, int keys)
        {
            string songs = Path.Combine(root, name + Guid.NewGuid().ToString("N"));
            string folder = Path.Combine(songs, name);
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "song.wav"), Tone(8));
            var chart = new StringBuilder("osu file format v14\n\n[General]\nAudioFilename: song.wav\nMode: 3\n\n"
                + $"[Metadata]\nTitle:{name}\nArtist:Test\nCreator:Test\nVersion:{keys}K\n\n"
                + $"[Difficulty]\nCircleSize:{keys}\nOverallDifficulty:8\n\n[TimingPoints]\n0,500,4,1,0,100,1,0\n\n[HitObjects]\n");
            for (int i = 0; i < 16; i++)
            {
                int x = (int)((i % keys + 0.5) * 512 / keys);
                // Every fourth note is a hold.
                chart.Append(i % 4 == 3 ? $"{x},192,{1000 + i * 250},128,0,{1200 + i * 250}:0:0:0:0:\n" : $"{x},192,{1000 + i * 250},1,0,0:0:0:0:\n");
            }
            File.WriteAllText(Path.Combine(folder, "a.osu"), chart.ToString());
            return Loaded(new ExternalFolderChartSource(songs).ScanSets().Single());
        }

        private BeatmapSet KeySounded() => BmsTestSong.Write(Path.Combine(root, "keys" + Guid.NewGuid().ToString("N")));

        private BeatmapSet Typed()
        {
            var map = new OrtmMap
            {
                Title = "Typed",
                Artist = "Test",
                Mapper = "Test",
                Audio = "audio.wav",
                TimingPoints = new List<OrtmTimingPoint> { new() { TimeTicks = 0, Bpm = 120.0, MeterNumerator = 4, MeterDenominator = 4 } },
                Charts = new List<OrtmChart>
                {
                    new()
                    {
                        Name = "Normal",
                        OverallDifficulty = 5.0,
                        Notes = Enumerable.Range(0, 8).Select(i => new OrtmNote(10_000_000 + i * 2_500_000, (byte)(i % 4), OrtmNoteKind.Tap)).ToList(),
                        TypingSections = new List<OrtmTypingSection> { new(35_000_000, 20_000_000, "abc") }
                    }
                }
            };
            string path = Path.Combine(root, Guid.NewGuid().ToString("N") + ".ortm");
            using (var package = PackageArchive.Create())
            {
                package.SetEntry("audio.wav", Tone(8), CompressionLevel.NoCompression);
                OrtmPackage.Write(path, map, package);
            }
            return Loaded(RtmParser.ReadArchive(path)!);
        }

        private static BeatmapSet Loaded(BeatmapSet set)
        {
            foreach (var difficulty in set.Difficulties)
                Assert.That(RtmParser.LoadDifficulty(difficulty), Is.True);
            return set;
        }

        // ---------------------------------------------------------------- what is drawn

        private readonly record struct Drawn(double Mean, int Brightest, bool NewPlay);

        // Draws until the new play is fully light, ten milliseconds apart.
        private static List<Drawn> Record(Rig rig, LeadInClock old, int frames)
        {
            var drawn = new List<Drawn>();
            for (int i = 0; i < frames; i++)
            {
                rig.Advance(10);
                bool newPlay = !ReferenceEquals(rig.LeadIn, old);
                // The new play's own clock follows the wall; held, its picture does not depend on how long a frame takes.
                if (newPlay) rig.LeadIn.Pause();
                var (mean, brightest) = rig.Frame();
                drawn.Add(new Drawn(mean, brightest, newPlay));
            }
            return drawn;
        }

        // Watches a replay of the chart in which nothing was pressed.
        internal static void Watch(Rig rig, BeatmapSet set)
        {
            var recorder = new ReplayRecorder();
            var live = new VsrgGameMode(rig.Skins, new RecordingSamplePlayer(), new ScoreProcessor());
            live.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = set.Difficulties[0],
                ReplayRecorder = recorder,
                RecordReplay = true,
                VsrgRulesetId = OrtrReplay.RulesetVsrgContinuous
            });
            rig.Call("BeginReplayGameplay", new ReplayPlayer(live.Finish(8000, 8000)!), null, set, set.Difficulties[0], PlayStart.First);
        }

        private static void AssertThroughBlack(IReadOnlyList<Drawn> drawn, double before)
        {
            int change = drawn.ToList().FindIndex(frame => frame.NewPlay);
            Assert.That(change, Is.GreaterThan(0), "the screen falls before the play changes");
            string levels = string.Join(' ', drawn.Select(frame => $"{frame.Mean:F0}{(frame.NewPlay ? "n" : "")}"));
            double previous = before;
            for (int i = 0; i < change; i++)
            {
                Assert.That(drawn[i].Mean, Is.LessThanOrEqualTo(previous + 0.5), $"frame {i} of the old play: {levels}");
                previous = drawn[i].Mean;
            }
            Assert.That(drawn[change].Brightest, Is.Zero, "black at the change: " + levels);
            Assert.That(drawn.Skip(change).TakeWhile(frame => frame.Brightest == 0).Count(), Is.GreaterThanOrEqualTo(5), "black for 50 ms: " + levels);
            previous = 0;
            foreach (var frame in drawn.Skip(change))
            {
                Assert.That(frame.Mean, Is.GreaterThanOrEqualTo(previous - 0.5), "rising: " + levels);
                previous = frame.Mean;
            }
            Assert.That(previous, Is.GreaterThan(100), "light again: " + levels);
        }

        [TestCase("typing")]
        [TestCase("lanes")]
        public void AHeldRetryGoesThroughBlack(string mode)
        {
            var rig = NewRig();
            rig.Skins.RetryDelayMs.Value = 3000;
            rig.Skins.RetryHoldMs.Value = 200;
            rig.Start(mode == "typing" ? Typed() : Osu("held", 4));
            rig.Tick();
            var old = rig.LeadIn;
            double plain = rig.Frame().Background;

            rig.Key(Veldrid.Key.Tilde, true);
            var held = new List<Drawn>();
            // Just short of the hold time, where the meter has darkened the screen almost all it can.
            for (int i = 0; i < 9; i++)
            {
                rig.Advance(21);
                var (mean, brightest) = rig.Frame();
                held.Add(new Drawn(mean, brightest, false));
            }
            Assert.That(held[^1].Mean, Is.LessThan(plain * 0.55));
            rig.Advance(11);
            double still = old.CurrentTime;
            var rest = Record(rig, old, 60);

            Assert.That(old.CurrentTime, Is.EqualTo(still), "the old play stands still");
            // The meter's own disc goes away when it has filled, so the fall is measured from the last frame that had it.
            AssertThroughBlack(rest, held[^1].Mean);
            Assert.That(rest.FindIndex(frame => frame.NewPlay), Is.InRange(9, 12), "black takes 110 ms from a filled meter");
        }

        [Test]
        public void ARetryFromThePauseMenuGoesThroughBlack([Values] bool watchingReplay)
        {
            var rig = NewRig();
            rig.Skins.RetryDelayMs.Value = 3000;
            rig.Skins.InstantPause.Value = true;
            var set = Osu("paused", 4);
            if (watchingReplay) Watch(rig, set);
            else rig.Start(set);
            rig.Tick();
            var old = rig.LeadIn;
            rig.Tap(Veldrid.Key.Escape);
            double paused = rig.Frame().Background;
            rig.Tap(Veldrid.Key.Down);
            rig.Tap(Veldrid.Key.Enter);

            var drawn = Record(rig, old, 60);

            AssertThroughBlack(drawn, paused);
            Assert.That(drawn.FindIndex(frame => frame.NewPlay), Is.InRange(15, 18), "black takes 170 ms where nothing was dark");
            Assert.That(rig.Get<bool>("paused"), Is.False);
        }

        [Test]
        public void ARetryFromTheResultsGoesThroughBlack()
        {
            var rig = NewRig();
            rig.Skins.RetryDelayMs.Value = 3000;
            rig.Start(Osu("results", 4));
            rig.Tick();
            rig.Call("ShowResults");
            // The results screen has faded in by wall-clock time, which is not the test's.
            rig.Set("resultsShownMs", -100_000.0);
            var old = rig.LeadIn;
            double results = rig.Frame().Background;
            rig.Tap(Veldrid.Key.R);

            var drawn = Record(rig, old, 60);

            AssertThroughBlack(drawn, results);
            Assert.That(rig.Screen, Is.EqualTo(ScreenState.Gameplay));
        }

        [Test]
        public void GettingLightTakesTheRetryDelayWhenThatIsShorter([Values(0, 200, 1500)] int delay)
        {
            var rig = NewRig();
            rig.Skins.RetryDelayMs.Value = delay;
            rig.Start(Osu("short", 4));
            rig.Tick();
            var old = rig.LeadIn;
            rig.Skins.RetryHoldMs.Value = 0;
            rig.Tap(Veldrid.Key.Tilde);

            var drawn = Record(rig, old, 60);

            int change = drawn.FindIndex(frame => frame.NewPlay);
            int light = drawn.FindIndex(frame => frame.Mean >= drawn[^1].Mean - 0.5 && frame.NewPlay);
            Assert.That((light - change) * 10, Is.EqualTo(50 + Math.Clamp(delay, 100, 300)).Within(20));
        }

        [Test]
        public void ASlowFirstFrameStillShowsTheBlackMoment()
        {
            var rig = NewRig();
            rig.Start(Osu("slow", 4));
            rig.Tick();
            var old = rig.LeadIn;
            rig.Skins.RetryHoldMs.Value = 0;
            rig.Tap(Veldrid.Key.Tilde);
            rig.Advance(200);
            rig.Advance(2000);
            Assert.That(rig.LeadIn, Is.Not.SameAs(old));

            Assert.That(rig.Frame().Brightest, Is.Zero);
        }

        [Test]
        public void ASlowDrawOfTheFirstNewFrameDoesNotCutTheBlackShort()
        {
            var rig = NewRig();
            rig.Start(Osu("slowdraw", 4));
            rig.Tick();
            rig.Skins.RetryHoldMs.Value = 0;
            rig.Tap(Veldrid.Key.Tilde);
            rig.Advance(200);

            // The draw of the first frame of the new play takes longer than the black and the getting light together.
            int brightest = BrightestOfAFrameBegunBeforeTheChange(rig, () => rig.Advance(2000));

            Assert.That(brightest, Is.Zero);
            Assert.That(rig.Frame().Brightest, Is.Zero, "the black moment starts with the slow frame, so the next one is black too");
        }

        // Keeps a chart's sounds loading until the returned signal is set, so that a play that waits for them goes on
        // waiting. Ask before the retry that loads them.
        private static ManualResetEventSlim HoldTheSounds(Rig rig)
        {
            var load = new ManualResetEventSlim();
            rig.Get<ChartSoundLoader>("chartSoundLoader").BankLoaded = _ => HangGuard.Wait(load, "the test to let the sounds load");
            return load;
        }

        [Test]
        public void ASongWhoseSoundsMustLoadAgainStaysBlackUntilTheyAreThere()
        {
            var rig = NewRig();
            var set = KeySounded();
            rig.Start(set);
            HangGuard.Until(() => { rig.Tick(); return !rig.Waiting; }, "the sounds to load");
            using var load = HoldTheSounds(rig);
            try
            {
                rig.Game.SetPlaybackRatePermille(1500);
                var old = rig.LeadIn;
                rig.Skins.RetryHoldMs.Value = 0;
                rig.Tap(Veldrid.Key.Tilde);
                rig.Advance(200);
                Assert.That(rig.LeadIn, Is.Not.SameAs(old));
                Assert.That(rig.Waiting, Is.True, "the sounds are made again for the speed");
                // Only the card that says so is drawn over the black.
                Assert.That(rig.Frame().Background, Is.LessThan(5));
                rig.Advance(1000);
                Assert.That(rig.Frame().Background, Is.LessThan(5));

                load.Set();
                HangGuard.Until(() => { rig.Tick(); return !rig.Waiting; }, "the sounds at 1.5x");

                Assert.That(rig.Frame().Brightest, Is.Zero, "the black moment starts when the sounds are there");
                rig.Advance(500);
                Assert.That(rig.Frame().Background, Is.GreaterThan(100));
            }
            finally
            {
                load.Set();
            }
        }

        // ---------------------------------------------------------------- frames that straddle a change

        // Black over a frame that shows the old screen, drawn in the two steps the draw thread takes.
        private static int BrightestOfAFrameBegunBeforeTheChange(Rig rig, Action change)
        {
            rig.Call("BeginRetryFrame");
            change();
            var renderer = canvas!.Renderer;
            renderer.Begin(canvas.Target.Framebuffer);
            renderer.DrawQuad(Quad.FromRectangle(0, 0, renderer.ViewportWidth, renderer.ViewportHeight), Colour4.White);
            rig.Call("DrawRetryOverAll");
            renderer.End(present: false);
            return canvas.Target.ReadPixels().Max(pixel => (pixel.R + pixel.G + pixel.B) / 3);
        }

        [Test]
        public void AFrameBegunBeforeAPlayThatWaitsIsBlack([Values] bool midFall)
        {
            var rig = NewRig();
            rig.Start(KeySounded());
            HangGuard.Until(() => { rig.Tick(); return !rig.Waiting; }, "the sounds to load");
            using var load = HoldTheSounds(rig);
            try
            {
                rig.Game.SetPlaybackRatePermille(1500);
                rig.Skins.RetryHoldMs.Value = 0;
                if (midFall)
                {
                    rig.Tap(Veldrid.Key.Tilde);
                    rig.Advance(80);
                }

                int brightest = BrightestOfAFrameBegunBeforeTheChange(rig, () =>
                {
                    if (!midFall) rig.Tap(Veldrid.Key.Tilde);
                    rig.Advance(200);
                    Assert.That(rig.Waiting, Is.True, "the change landed while the frame was drawn");
                });

                Assert.That(brightest, Is.Zero);
            }
            finally
            {
                load.Set();
            }
        }

        [Test]
        public void AFrameBegunBeforeAWaitingPlayIsLeftStaysBlack()
        {
            var rig = NewRig();
            rig.Start(KeySounded());
            HangGuard.Until(() => { rig.Tick(); return !rig.Waiting; }, "the sounds to load");
            using var load = HoldTheSounds(rig);
            try
            {
                rig.Game.SetPlaybackRatePermille(1500);
                rig.Skins.RetryHoldMs.Value = 0;
                rig.Tap(Veldrid.Key.Tilde);
                rig.Advance(200);
                Assert.That(rig.Waiting, Is.True);

                int brightest = BrightestOfAFrameBegunBeforeTheChange(rig, () => rig.Host.ReturnToSongSelect());

                Assert.That(brightest, Is.Zero);
            }
            finally
            {
                load.Set();
            }
        }

        [Test]
        public void TheBlackIsTakenOffOnlyAfterTheScreenHasChanged([Values] bool fileGone)
        {
            var rig = NewRig();
            var set = fileGone ? Osu("gone", 4) : KeySounded();
            rig.Start(set);
            HangGuard.Until(() => { rig.Tick(); return !rig.Waiting; }, "the sounds to load");
            var screens = new List<ScreenState>();
            rig.Get<RetryTransition>("retry").Cleared = () => screens.Add(rig.Screen);
            using var load = HoldTheSounds(rig);

            if (fileGone)
            {
                Delete(set);
                rig.Skins.RetryHoldMs.Value = 0;
                rig.Tap(Veldrid.Key.Tilde);
                rig.Advance(200);
            }
            else
            {
                rig.Game.SetPlaybackRatePermille(1500);
                rig.Skins.RetryHoldMs.Value = 0;
                rig.Tap(Veldrid.Key.Tilde);
                rig.Advance(200);
                try
                {
                    Assert.That(rig.Waiting, Is.True);
                    rig.Host.ReturnToSongSelect();
                }
                finally
                {
                    load.Set();
                }
            }

            Assert.That(screens, Is.Not.Empty.And.All.EqualTo(ScreenState.SongSelect));
        }

        // The chart's file is gone and its notes are no longer held, as after a library that dropped them.
        private static void Delete(BeatmapSet set)
        {
            foreach (string file in Directory.GetFiles(set.FolderPath, "*.osu")) File.Delete(file);
            set.Difficulties[0].IsLoaded = false;
        }

        [Test]
        public void TheLightWaitsForAnOpenPauseMenu()
        {
            var rig = NewRig();
            rig.Skins.InstantPause.Value = true;
            rig.Start(KeySounded());
            HangGuard.Until(() => { rig.Tick(); return !rig.Waiting; }, "the sounds to load");
            using var load = HoldTheSounds(rig);
            try
            {
                rig.Game.SetPlaybackRatePermille(1500);
                rig.Skins.RetryHoldMs.Value = 0;
                rig.Tap(Veldrid.Key.Tilde);
                rig.Advance(200);
                Assert.That(rig.Waiting, Is.True);
                rig.Tap(Veldrid.Key.Escape);
                Assert.That(rig.Get<bool>("paused"), Is.True);

                load.Set();
                HangGuard.Until(() => { rig.Tick(); return !rig.Waiting; }, "the sounds at 1.5x");

                foreach (int ms in new[] { 0, 30, 60, 500 })
                {
                    rig.Advance(ms);
                    Assert.That(rig.Frame().Brightest, Is.GreaterThan(100), $"the menu is seen {ms} ms on");
                }

                rig.Tap(Veldrid.Key.Enter);
                Assert.That(rig.Frame().Brightest, Is.Zero, "the black moment comes when the menu closes");
                rig.Advance(500);
                Assert.That(rig.Frame().Background, Is.GreaterThan(100));
            }
            finally
            {
                load.Set();
            }
        }

        [Test]
        public void TheResultsFadeStandsStillUnderARetry()
        {
            var rig = NewRig();
            rig.Start(Osu("fading", 4));
            rig.Tick();
            rig.Call("ShowResults");
            static double Now() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
            // The results have just begun to get light.
            double pressed = Now();
            rig.Set("resultsShownMs", pressed - 350);
            rig.Tap(Veldrid.Key.R);
            double first = rig.Frame().Background;

            // Longer than the whole of the results' fade, by the clock that fade follows.
            HangGuard.Until(() => Now() - pressed > 1000, "the time of the fade to pass");

            Assert.That(rig.Frame().Background, Is.EqualTo(first).Within(0.5));
        }

        // ---------------------------------------------------------------- input

        [TestCase(0)]
        [TestCase(200)]
        public void ASecondPressWhileTheScreenFallsDoesNotStartTheMapTwice(int holdMs)
        {
            var rig = NewRig();
            rig.Skins.RetryHoldMs.Value = holdMs;
            rig.Start(Osu("twice", 4));
            rig.Tick();
            var plays = new HashSet<LeadInClock> { rig.LeadIn };

            rig.Key(Veldrid.Key.Tilde, true);
            rig.Advance(holdMs + 1);
            rig.Key(Veldrid.Key.Tilde, false);
            rig.Advance(20);
            rig.Tap(Veldrid.Key.Tilde);
            for (int i = 0; i < 200; i++)
            {
                rig.Advance(10);
                plays.Add(rig.LeadIn);
            }

            Assert.That(plays, Has.Count.EqualTo(2));
        }

        [Test]
        public void AKeyPressedWhileTheScreenFallsReachesTheNewPlay()
        {
            var rig = NewRig();
            rig.Skins.RetryHoldMs.Value = 0;
            rig.Start(Osu("kept", 4));
            rig.Tick();
            var old = rig.LeadIn;
            rig.Tap(Veldrid.Key.Tilde);
            var lane = rig.Lanes.KeybindMap!.GetBinding(0).PrimaryKey;
            rig.Key(lane, true);
            Assert.That(rig.LeadIn, Is.SameAs(old));

            rig.Advance(200);
            rig.Tick();

            var replay = rig.Lanes.Finish(100, 100)!;
            Assert.That(replay.Events, Has.Count.EqualTo(1), "pressed once, in the new play");
            // The press was made before the new play began, and counts at its start: the retry delay before chart time 0.
            Assert.That(replay.Events[0].TimeTicks, Is.GreaterThanOrEqualTo(-(rig.Skins.RetryDelayMs.Value + 50) * TimeSpan.TicksPerMillisecond));
        }

        [Test]
        public void KeysBehindTheRetryInOneTickGoToTheNewPlay()
        {
            var rig = NewRig();
            rig.Skins.InstantPause.Value = true;
            rig.Start(Osu("behind", 4));
            rig.Tick();
            var old = rig.LeadIn;
            rig.Tap(Veldrid.Key.Escape);
            rig.Tap(Veldrid.Key.Down);

            var queue = rig.Get<InputEventQueue>("inputQueue");
            queue.EnqueueKey(Veldrid.Key.Enter, true, ModifierKeys.None, rig.Clock);
            queue.EnqueueKey(Veldrid.Key.Escape, true, ModifierKeys.None, rig.Clock);
            rig.Tick();

            Assert.That(old.Paused, Is.True, "Esc did not resume the play being given up");
            rig.Advance(200);
            rig.Tick();
            Assert.That(rig.LeadIn, Is.Not.SameAs(old));
            Assert.That(rig.Get<bool>("paused"), Is.True, "Esc paused the new play");
        }

        [Test]
        public void ClicksBehindTheRetryInOneTickDoNotReachTheOldScreen()
        {
            var rig = NewRig();
            rig.Skins.InstantPause.Value = true;
            rig.Start(Osu("clicked", 4));
            rig.Tick();
            var old = rig.LeadIn;
            rig.Tap(Veldrid.Key.Escape);
            Vector2 At(PauseAction action) => Enumerable.Range(0, 1080).Select(y => new Vector2(960, y))
                .First(point => PauseMenu.ActionAt(point) == action);

            var queue = rig.Get<InputEventQueue>("inputQueue");
            foreach (var action in new[] { PauseAction.Retry, PauseAction.BackToSongSelect })
            {
                queue.EnqueueMouse(MouseButton.Left, true, At(action), rig.Clock);
                queue.EnqueueMouse(MouseButton.Left, false, At(action), rig.Clock);
            }
            rig.Tick();
            rig.Advance(200);
            rig.Tick();

            Assert.That(rig.Screen, Is.EqualTo(ScreenState.Gameplay));
            Assert.That(rig.LeadIn, Is.Not.SameAs(old));
        }

        [Test]
        public void AKeyThatWaitedWhileTheWindowLostFocusIsNotLeftDown()
        {
            var rig = NewRig();
            rig.Skins.RetryHoldMs.Value = 0;
            rig.Start(Osu("focus", 4));
            rig.Tick();
            rig.Tap(Veldrid.Key.Tilde);
            var lane = rig.Lanes.KeybindMap!.GetBinding(0).PrimaryKey;
            rig.Key(lane, true);
            // The window loses focus, so this key's release never comes.
            rig.Set("focusLostPending", 1);
            rig.Tick();
            rig.Advance(200);
            rig.Tick();

            rig.Key(lane, true);

            var events = rig.Lanes.Finish(100, 100)!.Events;
            Assert.That(events.Count(e => e.Kind == OrtrEventKind.Press), Is.EqualTo(2), "the next press of the key counts");
        }

        [Test]
        public void InputThatWaitedForAChartThatIsGoneDoesNotReachSongSelect()
        {
            var rig = NewRig();
            rig.Skins.RetryHoldMs.Value = 0;
            var set = Osu("unread", 4);
            rig.Start(set);
            rig.Tick();
            Delete(set);
            rig.Tap(Veldrid.Key.Tilde);
            rig.Get<InputEventQueue>("inputQueue").EnqueueText('a', rig.Clock);
            rig.Tick();

            rig.Advance(200);
            rig.Tick();

            Assert.That(rig.Screen, Is.EqualTo(ScreenState.SongSelect));
            Assert.That(rig.Get<string>("searchQuery"), Is.Empty);
        }

        [Test]
        public void KeysPressedWhileTheScreenGetsLightCount()
        {
            var rig = NewRig();
            rig.Start(Osu("light", 4));
            rig.RetryNow();

            rig.Key(rig.Lanes.KeybindMap!.GetBinding(0).PrimaryKey, true);

            Assert.That(rig.Lanes.Finish(100, 100)!.Events, Has.Count.EqualTo(1));
        }

        // ---------------------------------------------------------------- the same play as a fresh one

        private sealed class HeldClock : IClock
        {
            public double CurrentTime { get; set; }
            public double Rate => 1.0;
            public bool IsRunning => false;
        }

        // Presses every note of the chart and types its sections, each at a set chart time, through the game's input queue,
        // input layers and play tick.
        private static void Press(Rig rig, int lateMs)
        {
            HangGuard.Until(() => { rig.Tick(); return !rig.Waiting; }, "the sounds to load");
            var clock = new HeldClock();
            var master = rig.Get<InterpolatingFramedClock>("masterClock");
            master.ChangeSource(clock);
            bool lanes = rig.Get<object>("activeGameMode") is VsrgGameMode;
            var chart = rig.Get<BeatmapDifficulty>("currentDifficulty");
            var steps = new List<(double Time, Veldrid.Key? Key, bool Down, char Typed)>();
            for (int i = 0; i < chart.Notes.Count; i++)
            {
                var note = chart.Notes[i];
                var key = lanes ? rig.Lanes.KeybindMap!.GetBinding(note.Column).PrimaryKey : Enum.Parse<Veldrid.Key>(note.Key, ignoreCase: true);
                double time = note.StartTime.TotalMilliseconds + lateMs + i % 3 * 9;
                steps.Add((time, key, true, default));
                steps.Add((note.Type == NoteType.Hold ? note.EffectiveEndTime.TotalMilliseconds : time + 60, key, false, default));
            }
            foreach (var section in chart.TypingSections)
            {
                for (int i = 0; i < section.Text.Length; i++)
                    steps.Add((section.StartTime.TotalMilliseconds + lateMs + 100 * (i + 1), null, true, section.Text[i]));
            }

            var queue = rig.Get<InputEventQueue>("inputQueue");
            foreach (var (time, key, down, typed) in steps.OrderBy(step => step.Time))
            {
                clock.CurrentTime = time;
                master.ProcessFrame();
                // The window stamps an input when it arrives; this one is handled at once, long after anything held back for a new play.
                if (key is { } pressed) queue.EnqueueKey(pressed, down, ModifierKeys.None, 1e12);
                else queue.EnqueueText(typed, 1e12);
                rig.Call("ProcessQueuedInput", 1e12);
                rig.Call("UpdatePlay", clock.CurrentTime, 16.0, new Vector2(1920, 1080));
            }
        }

        // The play's saved replay, without the moment it was made, and what it scored.
        private static (byte[] Replay, (long, double, int) Score) Finished(Rig rig)
        {
            OrtrReplay replay = rig.Get<object>("activeGameMode") is VsrgGameMode lanes
                ? lanes.Finish(9000, 0)!
                : rig.Recorder.Finish(rig.Scores)!;
            replay.PlayedAtUnixSeconds = 0;
            // The replay's own bytes: a package also holds when its entries were written.
            return (OrtrPackage.EncodeReplayCbor(replay), (rig.Scores.Score, rig.Scores.Accuracy, rig.Scores.MaxCombo));
        }

        [TestCase("typing")]
        [TestCase("4k")]
        [TestCase("keysounds")]
        public void APlayStartedAgainIsTheSameAsAFreshOne(string play)
        {
            BeatmapSet Chart() => play switch { "typing" => Typed(), "4k" => Osu("same", 4), _ => KeySounded() };
            var fresh = NewRig();
            fresh.Start(Chart());
            Press(fresh, 0);
            Assert.That(fresh.Recorder.TypingCount, play == "typing" ? Is.EqualTo(3) : Is.Zero, "the typed section");
            var expected = Finished(fresh);

            var again = NewRig();
            again.Skins.PlayerProfileId.Value = fresh.Skins.PlayerProfileId.Value;
            again.Skins.InstantPause.Value = true;
            again.Start(Chart());
            // A play before with later presses, a pause in it and keys still down when it is given up.
            Press(again, 37);
            again.Tap(Veldrid.Key.Escape);
            again.Call("ResumePlay");
            again.Key(Veldrid.Key.A, true);
            again.Key(Veldrid.Key.D, true);
            again.RetryNow();
            Press(again, 0);
            var actual = Finished(again);

            Assert.That(expected.Score.Item1, Is.GreaterThan(0), "the presses hit something");
            Assert.That(actual.Score, Is.EqualTo(expected.Score));
            Assert.That(actual.Replay, Is.EqualTo(expected.Replay));
        }

        [Test]
        public void TheRandomModDrawsANewOrderForEveryTry()
        {
            var rig = NewRig();
            rig.Mods.ActiveMode = GameMode.Vsrg;
            Assert.That(rig.Mods.ToggleMod("random"), Is.True);
            rig.Start(Osu("random", 7));
            string Order() => string.Concat(rig.Lanes.ActiveDifficulty!.Notes.Select(note => note.Column));
            var orders = new HashSet<string> { Order() };
            for (int i = 0; i < 5; i++)
            {
                rig.RetryNow();
                orders.Add(Order());
            }

            Assert.That(orders, Has.Count.GreaterThanOrEqualTo(5));
        }
    }
}
