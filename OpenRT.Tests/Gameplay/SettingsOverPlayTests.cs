using OpenRT.Localization;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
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
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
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
using RectangleF = OpenRT.Graphics.RectangleF;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// The settings opened over a play: the game itself with its input layers, fed through the input queue the window
    /// fills, its own update tick and its own frame.
    /// </summary>
    [TestFixture]
    public partial class SettingsOverPlayTests
    {
        private const float Gap = 26f;

        private static Stage3UiAuditTests.HeadlessCanvas? canvas;
        // One renderer and target for each window size, shared by the tests.
        private static readonly Dictionary<(int Width, int Height), (VeldridRenderer Renderer, OffscreenTarget Target)> Windows = new();

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            foreach (var (renderer, target) in Windows.Values)
            {
                renderer.Dispose();
                target.Dispose();
            }
            Windows.Clear();
            canvas?.Dispose();
            canvas = null;
        }

        // A play's time, moved by the test alone.
        private sealed class Clock : IClock
        {
            public double CurrentTime { get; set; }
            public double Rate => 1.0;
            public bool IsRunning => false;
        }

        private string root = "";
        private AudioManager audio = null!;
        private SkinManager skins = null!;
        private ModManager mods = null!;
        private Game game = null!;
        private IGameInputHost host = null!;
        private OpenRtDatabase database = null!;
        private DatabaseWriteQueue writes = null!;
        private SettingsScreen page = null!;
        private SettingsSidebar sidebar = null!;
        private int windowWidth;
        private int windowHeight;
        private readonly Clock clock = new();
        private Action? whileRowsBuild;

        [SetUp]
        public void SetUp()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            root = Path.Combine(Path.GetTempPath(), "openrt-settings-over-play-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            audio = new AudioManager();
            game = new Game(new StorageLocation(root, StorageKind.Temporary));
            skins = new SkinManager(Path.Combine(root, "Skins"));
            mods = new ModManager();
            var scores = new ScoreProcessor();
            // Sized to the window, as the game makes it.
            var playfield = new PlayfieldDrawable(skins, audio, scores) { RelativeSizeAxes = Axes.Both, Size = Vector2.One };
            database = OpenRtDatabase.Open(root);
            writes = new DatabaseWriteQueue(database);
            Set("audioManager", audio);
            Set("volumeControl", new VolumeControlState(new AudioVolumeLevels(audio)));
            Set("skinManager", skins);
            Set("scoreProcessor", scores);
            Set("modManager", mods);
            Set("playfield", playfield);
            Set("autoplay", new AutoplayEngine(playfield, audio, scores) { IsEnabled = false });
            Set("rulesetLibrary", new RulesetLibrary(root));
            Set("shownRatings", new ShownRatings(new RatingCache(Path.Combine(root, "ratings.json"), persist: false)));
            // The background work a play pauses does not exist without a window.
            Set("ratingsPausedForPlay", true);
            Set("database", database);
            Set("dbWriteQueue", writes);
            Set("playStore", new PlayStore(database, writes));
            Set("songSelectScreen", new SongSelectScreen(root));
            Set("modSelect", new ModSelectScreen(mods, skins.RhythmJudgeLevel));
            Set("notificationOverlay", new NotificationOverlay(_ => UiSkin.CreateDefault()));
            Set("currentSkinEditor", new SkinEditorScreen(new SkinEditorEnvironment(skins, Path.Combine(root, "Exports"), () => true, (_, _) => { }), () => { }));
            Set("skinGallery", new SkinGallery(new UiSkinLibrary(UiSkinLoader.DefaultDirectory, watch: false), _ => PreviewData.Samples(), skins));
            // The game's own wiring of the saved settings, the ruleset choices and the header that names them.
            Call("BindSettings");

            var environment = new SettingsEnvironment(skins, audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { },
                Vsrg: Settings,
                ActiveMode: () =>
                {
                    // The page and the panel ask this while they build their rows. Taken away first, so it runs once.
                    var during = whileRowsBuild;
                    whileRowsBuild = null;
                    during?.Invoke();
                    return (GameMode)Call("ActiveSettingsMode")!;
                },
                ActiveKeymode: () => (KeymodeKey)Call("ActiveSettingsKeymode")!,
                VsrgSkinNames: () => skins.AvailableVsrgSkinNames,
                VsrgSkin: () => Settings.ActiveSkin.Value,
                SelectVsrgSkin: name => skins.SelectVsrgSkin(name),
                LibraryLayouts: () => (IReadOnlyList<KeymodeKey>)Call("LibraryLayouts")!);
            var visibility = Get<FocusVisibility>("focusVisibility");
            page = new SettingsScreen(environment, () => Call("CloseSettings"),
                (query, bySpace) => Call("OpenSettingsPanelFromPage", query, bySpace))
            {
                Visibility = visibility
            };
            sidebar = new SettingsSidebar(environment, () => Call("CloseSettingsSidebar"),
                (query, bySpace) => Call("OpenSettingsPageFromSidebar", query, bySpace))
            {
                Visibility = visibility
            };
            Set("settingsScreen", page);
            Set("settingsSidebar", sidebar);
            var hostType = typeof(Game).GetNestedType("InputHost", BindingFlags.NonPublic)!;
            host = (IGameInputHost)Activator.CreateInstance(hostType, game)!;
            Set("inputStack", GameInputLayout.Create(host, page, sidebar, Get<ModSelectScreen>("modSelect"), visibility));
            Window(1920, 1080);
        }

        [TearDown]
        public void TearDown()
        {
            if (canvas == null) return;
            // The renderer outlives the test, so the game must not dispose it with itself.
            Set("renderer", null);
            game.Dispose();
            writes.Dispose();
            database.Dispose();
            audio.Dispose();
            // After a play the game reads the player's rating in the background, and Windows does not delete an open database.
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

        // ---- The game ----

        private static FieldInfo Field(string name) => typeof(Game).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;

        private void Set(string name, object? value) => Field(name).SetValue(game, value);

        private T Get<T>(string name) => (T)Field(name).GetValue(game)!;

        private object? Call(string method, params object?[] arguments) =>
            typeof(Game).GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, arguments);

        private VsrgSettings Settings => Get<VsrgSettings>("vsrgSettings");
        private ScoreProcessor Scores => Get<ScoreProcessor>("scoreProcessor");
        private PlayfieldDrawable Playfield => Get<PlayfieldDrawable>("playfield");
        private VsrgGameMode Lanes => Get<VsrgGameMode>("vsrgGameMode");
        private bool Paused => Get<bool>("paused");
        private bool Panel => Get<bool>("settingsSidebarOpen");
        private bool Page => Get<bool>("settingsOpen");
        private ScreenState Screen => Get<ScreenState>("currentScreen");
        private LeadInClock LeadIn => Get<LeadInClock>("leadIn");

        /// <summary>Paused, whether the panel is open, whether the page is.</summary>
        private (bool, bool, bool) State => (Paused, Panel, Page);

        // A window of this size, with a target of its size for the game's frame.
        private void Window(int width, int height)
        {
            (windowWidth, windowHeight) = (width, height);
            if (!Windows.TryGetValue((width, height), out var window))
            {
                var target = new OffscreenTarget(canvas!.Device, (uint)width, (uint)height);
                window = (new VeldridRenderer(canvas.Device, width, height, target.Framebuffer.OutputDescription), target);
                Windows.Add((width, height), window);
            }
            Set("renderer", window.Renderer);
            Set("canvasWindowSize", (Func<(int Width, int Height)>)(() => (windowWidth, windowHeight)));
        }

        // ---- Charts ----

        private static BeatmapDifficulty WithSet(BeatmapDifficulty difficulty)
        {
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Short Song" } };
            difficulty.ParentSet = set;
            set.Difficulties.Add(difficulty);
            return difficulty;
        }

        private static HitNote Hold(string key, byte column, int start, int end) => new()
        {
            Key = key, Column = column, TypeString = "hold",
            StartTime = ChartTime.FromMilliseconds(start), EndTime = ChartTime.FromMilliseconds(end)
        };

        private static HitNote Tap(string key, byte column, int start) =>
            new() { Key = key, Column = column, TypeString = "tap", StartTime = ChartTime.FromMilliseconds(start) };

        // Three keys or lanes with the same notes in both modes.
        private static List<HitNote> Notes() => new()
        {
            Hold("A", 0, 1000, 2000), Tap("S", 1, 1500), Hold("D", 2, 2500, 3000), Tap("A", 0, 5000),
            Hold("F", 3, 5100, 5300), Hold("S", 1, 5500, 6500)
        };

        private static BeatmapDifficulty ChartOf(GameMode mode, int keys = 4) => mode == GameMode.Vsrg
            ? WithSet(new BeatmapDifficulty
            {
                Name = "Lanes", Mode = GameMode.Vsrg, KeyCount = keys, IsLoaded = true, ChartHash = new string('7', 64),
                Notes = keys == 4 ? Notes() : new List<HitNote> { Tap("A", 0, 1200), Tap("S", (byte)(keys - 1), 1400), Tap("D", (byte)(keys / 2), 9000) }
            })
            : WithSet(new BeatmapDifficulty { Name = "Words", IsLoaded = true, ChartHash = new string('8', 64), Notes = Notes() });

        // ---- Playing ----

        private void Start(BeatmapDifficulty chart)
        {
            mods.ActiveMode = chart.Mode;
            game.StartGameplay(chart.ParentSet!, chart);
            OnTestClock();
        }

        private void OnTestClock()
        {
            clock.CurrentTime = -1000;
            Get<InterpolatingFramedClock>("masterClock").ChangeSource(clock);
            Call("ApplyPlayOffsets");
        }

        // The wall clock of a held song clock, moved by the test alone.
        private double songWall;

        // The song time of a play without music runs on a wall clock. Held, it moves only where the game or the test
        // moves it, however long the steps of a test take.
        private void HoldSongClock() =>
            typeof(SongClock).GetField("wallMs", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(Get<SongClock>("songClock"), (Func<double>)(() => songWall));

        private void Tick() => Call("Update");

        // The update ticks of the game up to a moment of the test's clock.
        private void RunTo(double to)
        {
            while (clock.CurrentTime < to)
            {
                clock.CurrentTime = Math.Min(to, clock.CurrentTime + 10);
                Get<InterpolatingFramedClock>("masterClock").ProcessFrame();
                Tick();
            }
        }

        // ---- Input, as the window hands it over ----

        private InputEventQueue Queue => Get<InputEventQueue>("inputQueue");

        private void Handle()
        {
            Call("ProcessQueuedInput", 0.0);
            // Outside a play the tick would wake background work this game does not have.
            if (Screen == ScreenState.Gameplay) Tick();
        }

        private void Down(Key key, ModifierKeys modifiers = ModifierKeys.None, bool repeat = false)
        {
            Queue.EnqueueKey(key, true, modifiers, 0.0, repeat);
            Handle();
        }

        private void Up(Key key)
        {
            Queue.EnqueueKey(key, false, ModifierKeys.None, 0.0);
            Handle();
        }

        private void Press(Key key, ModifierKeys modifiers = ModifierKeys.None)
        {
            Down(key, modifiers);
            Up(key);
        }

        // Ctrl, then O, and both up again, as a player presses the shortcut.
        private void CtrlO()
        {
            Down(Key.ControlLeft, ModifierKeys.Control);
            Down(Key.O, ModifierKeys.Control);
            Up(Key.O);
            Up(Key.ControlLeft);
        }

        private void Mouse(Vector2 point, bool down)
        {
            Queue.EnqueueMouse(MouseButton.Left, down, point, 0.0);
            Handle();
        }

        private void Move(Vector2 point)
        {
            Queue.EnqueueMove(point, 0.0);
            Handle();
        }

        private void Click(Vector2 point)
        {
            Mouse(point, true);
            Mouse(point, false);
        }

        // Where a point of the 1920 by 1080 canvas lies in the window.
        private Vector2 InWindow(float x, float y)
        {
            var (scale, offsetX, offsetY) = VeldridRenderer.Letterbox(windowWidth, windowHeight, 1920f, 1080f);
            return new Vector2((x + offsetX) * scale, (y + offsetY) * scale);
        }

        private Vector2 CentreOf(RectangleF rect) => InWindow(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);

        // ---- The frame ----

        private RgbaPixel[] Draw()
        {
            var target = Windows[(windowWidth, windowHeight)].Target;
            Call("DrawFrameContent", target.Framebuffer);
            return target.ReadPixels();
        }

        private static object DrawnFrame(object screen) =>
            screen.GetType().GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(screen)!;

        private static T Part<T>(object screen, string name)
        {
            object frame = DrawnFrame(screen);
            return (T)frame.GetType().GetProperty(name)!.GetValue(frame)!;
        }

        // The control of a kind the last frame of the panel drew for a row: a slider's track, or a switch.
        private RectangleF RowControl(string label, string kind)
        {
            object frame = DrawnFrame(sidebar);
            var rows = (IList)frame.GetType().GetProperty("Rows")!.GetValue(frame)!;
            foreach (var hit in (IEnumerable)frame.GetType().GetProperty("Hits")!.GetValue(frame)!)
            {
                var type = hit.GetType();
                int index = (int)type.GetProperty("Index")!.GetValue(hit)!;
                if (index < 0 || index >= rows.Count || rows[index] == null) continue;
                if ((string)rows[index]!.GetType().GetProperty("Label")!.GetValue(rows[index])! != label) continue;
                if (type.GetProperty("Part")!.GetValue(hit)!.ToString() != kind) continue;
                return (RectangleF)type.GetProperty(kind == "Slider" ? "Track" : "Rect")!.GetValue(hit)!;
            }
            Assert.Fail($"the panel drew no control for {label}");
            return default;
        }

        // ---- The settings pause the play ----

        [TestCase(GameMode.Typing, false)]
        [TestCase(GameMode.Typing, true)]
        [TestCase(GameMode.Vsrg, false)]
        [TestCase(GameMode.Vsrg, true)]
        public void CtrlOOverARunningPlayPausesItAndOpensThePanel(GameMode mode, bool autoplay)
        {
            if (autoplay)
            {
                mods.ActiveMode = mode;
                mods.ToggleMod("autoplay");
            }
            Start(ChartOf(mode));
            RunTo(800);

            CtrlO();

            Assert.That(State, Is.EqualTo((true, true, false)));
            int judged = Scores.Judgments.Count;
            // The clock of a paused play stands; the ticks that pass must judge nothing and end nothing.
            clock.CurrentTime = 30_000;
            for (int i = 0; i < 5; i++) Tick();
            Assert.That((Screen, Scores.Judgments.Count, Scores.CountMiss), Is.EqualTo((ScreenState.Gameplay, judged, 0)));

            clock.CurrentTime = 800;
            CtrlO();

            Assert.That(State, Is.EqualTo((true, false, false)), "closing leads to the pause menu");
            Press(Key.Escape);
            Assert.That(Paused, Is.False);
        }

        [TestCase(GameMode.Typing)]
        [TestCase(GameMode.Vsrg)]
        public void CtrlOOnThePauseMenuOpensThePanelAndEscGoesBackToIt(GameMode mode)
        {
            skins.InstantPause.Value = true;
            Start(ChartOf(mode));
            RunTo(800);
            Press(Key.Escape);
            Assert.That(State, Is.EqualTo((true, false, false)));

            CtrlO();
            Assert.That(State, Is.EqualTo((true, true, false)));
            Press(Key.Escape);

            Assert.That(State, Is.EqualTo((true, false, false)));
        }

        [TestCase(GameMode.Typing)]
        [TestCase(GameMode.Vsrg)]
        public void ADroppedSettingsFilePausesThePlayAndShowsItsReportOnThePage(GameMode mode)
        {
            Start(ChartOf(mode));
            RunTo(800);
            string file = Path.Combine(root, "other.json");
            File.WriteAllText(file, "{}");

            Get<System.Collections.Concurrent.ConcurrentQueue<string>>("droppedPaths").Enqueue(file);
            HangGuard.Until(() =>
            {
                Call("UpdateDroppedFiles");
                return Page;
            }, "the dropped file to open the page");

            Assert.That((State, Screen), Is.EqualTo(((true, false, true), ScreenState.Gameplay)));
            Press(Key.Escape);
            Assert.That(State, Is.EqualTo((true, false, false)));
        }

        [TestCase(GameMode.Typing)]
        [TestCase(GameMode.Vsrg)]
        public void TheSettingsPauseTheWaitBeforeTheFirstNote(GameMode mode)
        {
            var chart = ChartOf(mode);
            mods.ActiveMode = mode;
            game.StartGameplay(chart.ParentSet!, chart);
            Assert.That(LeadIn.Started, Is.False);

            CtrlO();
            double stands = LeadIn.CurrentTime;
            System.Threading.Thread.Sleep(30);
            LeadIn.Update();

            Assert.That((State, LeadIn.CurrentTime), Is.EqualTo(((true, true, false), stands)));
        }

        [TestCase(GameMode.Typing)]
        [TestCase(GameMode.Vsrg)]
        public void TheSettingsHoldBackTheResultsOfAPlayThatHasEnded(GameMode mode)
        {
            Start(ChartOf(mode));
            while (double.IsNaN(Get<double>("resultsDueMs"))) RunTo(clock.CurrentTime + 100);
            // The second before the results is wall-clock time; it has run out, and the next tick would show them.
            Set("resultsDueMs", 0.0);
            Queue.EnqueueKey(Key.ControlLeft, true, ModifierKeys.Control, 0.0);
            Queue.EnqueueKey(Key.O, true, ModifierKeys.Control, 0.0);
            Call("ProcessQueuedInput", 0.0);

            Tick();

            Assert.That((State, Screen), Is.EqualTo(((true, true, false), ScreenState.Gameplay)));
        }

        [Test]
        public void TheSettingsPauseAWatchedReplay()
        {
            Start(ChartOf(GameMode.Typing));
            RunTo(1000);
            Down(Key.A);
            RunTo(2000);
            Up(Key.A);
            clock.CurrentTime = 20_000;
            Call("ShowResults");
            HangGuard.Until(() => Get<PlayResult>("playResult") is { ReplayPath: not null }, "the replay to be saved");
            Call("StartReplayPlayback", Get<PlayResult>("playResult").ReplayPath);
            OnTestClock();
            RunTo(800);

            CtrlO();

            Assert.That(State, Is.EqualTo((true, true, false)));
            int judged = Scores.Judgments.Count;
            clock.CurrentTime = 30_000;
            Tick();
            Assert.That((Screen, Scores.Judgments.Count), Is.EqualTo((ScreenState.Gameplay, judged)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NoFrameShowsThePauseMenuWhileTheSettingsAreBeingBuilt(bool full)
        {
            skins.BackgroundColour.Value = "#808080";
            Start(ChartOf(GameMode.Vsrg));
            RunTo(800);
            // Right of the lanes, where only the background shows and the pause menu dims it.
            RgbaPixel Beside() => Draw()[windowHeight / 2 * windowWidth + windowWidth - 40];
            var running = Beside();
            RgbaPixel? meanwhile = null;
            bool paused = false;
            whileRowsBuild = () =>
            {
                paused = Paused;
                meanwhile = Beside();
            };

            // The page as a dropped settings file opens it, the panel as Ctrl+O does.
            if (full) Call("OpenSettings");
            else CtrlO();

            Assert.That((paused, meanwhile), Is.EqualTo((true, (RgbaPixel?)running)));
            if (full) Call("CloseSettings");
            else CtrlO();
            Assert.That(Beside(), Is.Not.EqualTo(running), "the pause menu shows once they are closed");
        }

        [Test]
        public void AHeldEscDoesNotLeaveThePageOverAPlay()
        {
            Start(ChartOf(GameMode.Vsrg));
            RunTo(800);
            Down(Key.Escape);
            Call("OpenSettings");

            Down(Key.Escape, repeat: true);

            Assert.That(State, Is.EqualTo((true, false, true)));
            Up(Key.Escape);
            Press(Key.Escape);
            Assert.That(State, Is.EqualTo((true, false, false)));
        }

        [Test]
        public void ThePageOpensWithoutThePanelsSearch()
        {
            Start(ChartOf(GameMode.Vsrg));
            RunTo(800);
            CtrlO();
            sidebar.SetQuery("scroll");

            Call("OpenSettings");

            Assert.That(page.Place.Query, Is.Empty);
        }

        // Asks for the play again and leaves the screen falling black; FallToBlack lets the new play start.
        private LeadInClock RetryAndStillFalling()
        {
            Set("frozenHoldClockMs", 1_000L);
            var old = LeadIn;
            Call("RequestRetry", false);
            return old;
        }

        private void FallToBlack()
        {
            Set("frozenHoldClockMs", 100_000L);
            Tick();
        }

        // Settings can be opened while the screen falls only by dropping a settings file, since input waits for the new play.
        private void DropSettingsFile()
        {
            string file = Path.Combine(root, "other.json");
            File.WriteAllText(file, "{}");
            Get<System.Collections.Concurrent.ConcurrentQueue<string>>("droppedPaths").Enqueue(file);
            HangGuard.Until(() =>
            {
                Call("UpdateDroppedFiles");
                return Page;
            }, "the dropped file to open the page");
        }

        [TestCase(GameMode.Typing)]
        [TestCase(GameMode.Vsrg)]
        public void APlayStartedAgainUnderTheSettingsStartsPaused(GameMode mode)
        {
            Start(ChartOf(mode));
            RunTo(800);
            var old = RetryAndStillFalling();
            DropSettingsFile();

            FallToBlack();

            Assert.That((ReferenceEquals(LeadIn, old), State), Is.EqualTo((false, (true, false, true))));
            double stands = LeadIn.CurrentTime;
            System.Threading.Thread.Sleep(30);
            LeadIn.Update();
            Assert.That(LeadIn.CurrentTime, Is.EqualTo(stands));
            Press(Key.Escape);
            Assert.That(State, Is.EqualTo((true, false, false)), "closing leads to the pause menu");
        }

        [TestCase(GameMode.Typing)]
        [TestCase(GameMode.Vsrg)]
        public void SettingsClosedBeforeThePlayHasStartedAgainLeaveItRunning(GameMode mode)
        {
            Start(ChartOf(mode));
            RunTo(800);
            var old = RetryAndStillFalling();
            DropSettingsFile();
            Call("CloseSettings");

            FallToBlack();

            Assert.That((ReferenceEquals(LeadIn, old), State), Is.EqualTo((false, (false, false, false))));
            Assert.That(Get<bool>("settingsOverPlay"), Is.False, "nothing holds the pause menu back");
        }

        [Test]
        public void APlayWaitingForItsSoundsIsBlackBehindTheSettings()
        {
            skins.BackgroundColour.Value = "#808080";
            Start(ChartOf(GameMode.Vsrg));
            RunTo(800);
            CtrlO();
            // Right of the lanes, and on the panel.
            int beside = windowHeight / 2 * windowWidth + windowWidth - 40, panel = windowHeight / 2 * windowWidth + 4;
            var before = Draw();

            Set("awaitingSounds", true);
            Get<RetryTransition>("retry").Changed(RetryTransition.LongestRiseMs, waiting: true);
            var waiting = Draw();

            Assert.That((waiting[beside].R, waiting[beside].G, waiting[beside].B), Is.EqualTo(((byte)0, (byte)0, (byte)0)));
            Assert.That(before[beside], Is.Not.EqualTo(waiting[beside]));
            Assert.That(waiting[panel], Is.EqualTo(before[panel]), "the panel stays in front");
            Set("awaitingSounds", false);
            Assert.That(Draw()[beside], Is.EqualTo(before[beside]), "the play shows once its sounds are there");
        }

        [TestCase(Key.Tilde)]
        [TestCase(Key.Escape)]
        public void OpeningTheSettingsEndsAHeldRetryOrPauseKey(Key held)
        {
            Start(ChartOf(GameMode.Vsrg));
            RunTo(800);
            var playing = LeadIn;
            Set("frozenHoldClockMs", 1_000L);
            Down(held);

            CtrlO();
            // Long past any hold time, with the key still down and repeating.
            Set("frozenHoldClockMs", 100_000L);
            Down(held, repeat: true);
            Tick();

            Assert.That((State, ReferenceEquals(LeadIn, playing)), Is.EqualTo(((true, true, false), true)));
            Up(held);
            Assert.That((Screen, ReferenceEquals(LeadIn, playing)), Is.EqualTo((ScreenState.Gameplay, true)));
        }

        // ---- A held shortcut acts once ----

        [Test]
        public void AHeldCtrlOLeavesThePanelAndThePageOpen()
        {
            Start(ChartOf(GameMode.Vsrg));
            RunTo(800);

            Down(Key.O, ModifierKeys.Control);
            Down(Key.O, ModifierKeys.Control, repeat: true);
            Down(Key.O, ModifierKeys.Control, repeat: true);
            Assert.That(State, Is.EqualTo((true, true, false)));

            Draw();
            Click(CentreOf(Part<RectangleF>(sidebar, "OpenPage")));
            Down(Key.O, ModifierKeys.Control, repeat: true);
            Assert.That(State, Is.EqualTo((true, false, true)));
        }

        // ---- The mouse ----

        [TestCase(1920, 1080)]
        [TestCase(2560, 1080)]
        [TestCase(1440, 1080)]
        public void ThePanelAndThePageOverAPlayCloseByMouseToThePauseMenu(int width, int height)
        {
            Window(width, height);
            Start(ChartOf(GameMode.Vsrg));
            RunTo(800);
            CtrlO();
            Draw();
            var panel = Part<RectangleF>(sidebar, "Panel");
            Assert.That(InWindow(panel.X, 0f).X, Is.EqualTo(0f).Within(0.5f), "the panel starts at the window's left edge");

            // On the panel, and above and below it in a window taller than the canvas, a press keeps it.
            Click(new Vector2(InWindow(panel.X + 5f, 0f).X, 3f));
            Click(new Vector2(InWindow(panel.X + 5f, 0f).X, height - 3f));
            Assert.That(State, Is.EqualTo((true, true, false)));
            Click(new Vector2(width - 40f, height / 2f));
            Assert.That(State, Is.EqualTo((true, false, false)), "a press on the play closes the panel");

            CtrlO();
            Draw();
            Click(CentreOf(Part<RectangleF>(sidebar, "Close")));
            Assert.That(State, Is.EqualTo((true, false, false)));

            CtrlO();
            Draw();
            Click(CentreOf(Part<RectangleF>(sidebar, "OpenPage")));
            Assert.That(State, Is.EqualTo((true, false, true)));
            Draw();
            Click(CentreOf(Part<RectangleF>(page, "Back")));
            Assert.That(State, Is.EqualTo((true, false, false)));
        }

        // ---- The playfield beside the settings ----

        // A pure green, which no judgment colour, accent or surface of the game comes near.
        private const string Marking = "#00ff00";

        private static bool IsMarked(RgbaPixel p) => p.G > 110 && p.R < 40 && p.B < 40;

        // The sides and the height of what is drawn in the marking colour right of the settings.
        private (int Left, int Right, int Top, int Bottom) Marked(RgbaPixel[] pixels, float from)
        {
            int left = int.MaxValue, right = -1, top = int.MaxValue, bottom = -1;
            for (int y = 0; y < windowHeight; y++)
            {
                for (int x = (int)from; x < windowWidth; x++)
                {
                    if (!IsMarked(pixels[y * windowWidth + x])) continue;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                }
            }
            Assert.That(right, Is.GreaterThanOrEqualTo(0), "nothing of the playfield shows");
            return (left, right + 1, top, bottom + 1);
        }

        // The width the settings cover, and the room they leave for a play.
        private (float Covered, float From, float To) Room(bool full)
        {
            float scale = Math.Min(windowWidth / 1920f, windowHeight / 1080f);
            float covered = (full ? SettingsScreen.PageWidth : SettingsSidebar.PanelWidth) * scale;
            return (covered, covered + Gap * scale, windowWidth - Gap * scale);
        }

        private void OpenOverThePlay(bool full)
        {
            CtrlO();
            if (!full) return;
            Draw();
            Click(CentreOf(Part<RectangleF>(sidebar, "OpenPage")));
            Assert.That(Page, Is.True);
        }

        [Test]
        public void TheLanesStandFreeBesideTheSettings(
            [Values(1, 4, 7, 18)] int keys,
            [Values(20f, 86f, 300f)] float laneWidth,
            [Values("1920x1080", "2560x1080", "1440x1080")] string window,
            [Values(false, true)] bool full)
        {
            var size = window.Split('x').Select(int.Parse).ToArray();
            Window(size[0], size[1]);
            skins.BackgroundColour.Value = "#000000";
            var lanes = skins.CurrentVsrgSkin.Value.Vsrg!;
            string background = lanes.LaneBackground;
            float? width = lanes.ColumnWidth;
            try
            {
                lanes.LaneBackground = Marking;
                lanes.ColumnWidth = laneWidth;
                Start(ChartOf(GameMode.Vsrg, keys));
                RunTo(800);
                OpenOverThePlay(full);
                Tick();

                var pixels = Draw();

                var (covered, from, to) = Room(full);
                var layout = Lanes.VsrgPlayfield.Layout;
                Assert.That(layout.KeyCount, Is.EqualTo(keys));
                // The stage reaches 8 units past its lanes; what stands in their middle is at least 200 wide.
                float wide = Math.Max(layout.PlayfieldWidth + 16f, 200f);
                float scale = Math.Min(1f, (to - from) / wide);
                var (left, right, top, bottom) = Marked(pixels, covered);
                Assert.Multiple(() =>
                {
                    Assert.That(left, Is.GreaterThanOrEqualTo(from - 2f));
                    Assert.That(right, Is.LessThanOrEqualTo(to + 2f));
                    // Its 3 unit rails at both sides are drawn in the accent.
                    Assert.That(right - left, Is.EqualTo((layout.PlayfieldWidth + 16f - 6f) * scale).Within(3f), "its size");
                    Assert.That((left + right) / 2f, Is.EqualTo((from + to) / 2f).Within(2f), "in the middle of the room");
                    Assert.That(bottom - top, Is.EqualTo(windowHeight * scale).Within(3f), "made smaller only as a whole");
                });
            }
            finally
            {
                lanes.LaneBackground = background;
                lanes.ColumnWidth = width;
            }
        }

        [Test]
        public void TheKeyboardStandsFreeBesideTheSettings(
            [Values("1920x1080", "2560x1080", "1440x1080")] string window,
            [Values(false, true)] bool full,
            [Values(0f, 400f, -400f)] float offsetX)
        {
            var size = window.Split('x').Select(int.Parse).ToArray();
            Window(size[0], size[1]);
            skins.BackgroundColour.Value = "#000000";
            skins.CurrentSkin.Value = new SkinData
            {
                Name = "Marked keys",
                Colors = new SkinColors
                {
                    KeyColor = Marking, KeyBorderColor = Marking, KeyBorderThickness = 4f, KeyLabelEnabled = false,
                    KeyPressedColor = Marking
                },
                Visual = new SkinVisual { ShapeType = "square", ParticlesEnabled = false }
            };
            skins.NoteOpacity.Value = 100f;
            skins.OffsetX.Value = offsetX;
            var chart = ChartOf(GameMode.Typing);
            chart.Notes = new List<HitNote> { Tap("A", 0, 20_000) };
            Start(chart);
            RunTo(800);
            OpenOverThePlay(full);
            Tick();

            var pixels = Draw();

            var (covered, from, to) = Room(full);
            Assert.That(Playfield.Keyboard.TryGetSides(out float keyboardLeft, out float keyboardRight), Is.True);
            float scale = Math.Min(1f, (to - from) / (keyboardRight - keyboardLeft));
            var (left, right, _, _) = Marked(pixels, covered);
            Assert.Multiple(() =>
            {
                Assert.That(left, Is.GreaterThanOrEqualTo(from - 2f));
                Assert.That(right, Is.LessThanOrEqualTo(to + 2f));
                // The reach counts the glow of a pressed key, which no key here shows.
                float keys = (keyboardRight - keyboardLeft) * scale;
                Assert.That(right - left, Is.InRange(keys - 45f, keys + 2f), "its size");
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TheHudThePauseCardAndTheHoldMeterStayAwayFromTheSettings(bool full)
        {
            skins.BackgroundColour.Value = "#000000";
            // Lanes narrow enough that they leave the corner the score would stand in free.
            var skin = skins.CurrentVsrgSkin.Value.Vsrg!;
            float? width = skin.ColumnWidth;
            skin.ColumnWidth = 96f;
            Start(ChartOf(GameMode.Vsrg));
            RunTo(800);
            OpenOverThePlay(full);
            Tick();

            var pixels = Draw();
            skin.ColumnWidth = width;

            var lanes = Lanes.VsrgPlayfield;
            Assert.That(lanes.ScoreHUD.Hidden, Is.False, "the HUD is hidden for this frame alone");
            // Nothing is drawn in the corners right of the settings: no score, no card, no dimming beyond the light one.
            var (_, from, _) = Room(full);
            var corner = pixels[20 * windowWidth + windowWidth - 40];
            for (int y = 40; y < 140; y++)
            {
                for (int x = windowWidth - 110; x < windowWidth - 20; x++)
                    Assert.That(pixels[y * windowWidth + x], Is.EqualTo(corner), $"{x},{y}");
            }
            Assert.That(from, Is.LessThan(windowWidth - 300f), "the score would show right of the settings");
        }

        // A plain typing keyboard in a colour of its own on black, narrow enough that other things reach past it.
        private void SmallKeyboard(string keys, string judgments = "#ffffff")
        {
            skins.BackgroundColour.Value = "#000000";
            skins.CurrentSkin.Value = new SkinData
            {
                Name = "Small keys",
                Colors = new SkinColors
                {
                    KeyColor = keys, KeyBorderColor = keys, KeyBorderThickness = 4f, KeyLabelEnabled = false, KeyPressedColor = keys,
                    JudgmentMarvelousHex = judgments, Judgment300Hex = judgments, Judgment200Hex = judgments, Judgment100Hex = judgments
                },
                Visual = new SkinVisual { ShapeType = "square", ParticlesEnabled = false }
            };
            skins.NoteOpacity.Value = 100f;
            skins.KeySize.Value = 0.5f;
            skins.KeySpacing.Value = 0.5f;
        }

        // The columns, right of the settings, in which two frames differ.
        private (int Left, int Right) Differing(RgbaPixel[] one, RgbaPixel[] other, float from)
        {
            int left = int.MaxValue, right = -1;
            for (int y = 0; y < windowHeight; y++)
            {
                for (int x = (int)MathF.Ceiling(from); x < windowWidth; x++)
                {
                    if (one[y * windowWidth + x].Equals(other[y * windowWidth + x])) continue;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                }
            }
            Assert.That(right, Is.GreaterThanOrEqualTo(0), "the frames are alike");
            return (left, right + 1);
        }

        [Test]
        public void TheTypingBoxesStandFreeBesideTheSettings(
            [Values("1920x1080", "2560x1080", "1440x1080")] string window,
            [Values(false, true)] bool full)
        {
            var size = window.Split('x').Select(int.Parse).ToArray();
            Window(size[0], size[1]);
            SmallKeyboard("#0000ff");
            const string words = "the quick brown fox jumps over the lazy dog and runs on until the line is very long";

            RgbaPixel[] Frame(bool boxes)
            {
                var chart = ChartOf(GameMode.Typing);
                chart.Notes = new List<HitNote> { Tap("A", 0, 20_000) };
                if (boxes)
                    chart.TypingSections.Add(new TypingSection { Text = words, StartTime = TimeSpan.FromMilliseconds(500), EndTime = TimeSpan.FromMilliseconds(9000) });
                Start(chart);
                RunTo(800);
                // The running play draws its boxes, as it has before any player can open the settings.
                Draw();
                OpenOverThePlay(full);
                Tick();
                var pixels = Draw();
                Call("ReturnToSongSelect");
                Call("CloseSettings");
                Call("CloseSettingsSidebar");
                return pixels;
            }

            var without = Frame(boxes: false);
            var with = Frame(boxes: true);

            var (covered, from, to) = Room(full);
            var (left, right) = Differing(without, with, covered + 1f);
            Assert.Multiple(() =>
            {
                Assert.That(left, Is.GreaterThanOrEqualTo(from - 2f));
                Assert.That(right, Is.LessThanOrEqualTo(to + 2f));
            });
        }

        [Test]
        public void AJudgmentMovedToTheSideStandsFreeBesideTheSettings(
            [Values("1920x1080", "1440x1080")] string window,
            [Values(false, true)] bool full,
            [Values(-500f, 500f)] float moved)
        {
            var size = window.Split('x').Select(int.Parse).ToArray();
            Window(size[0], size[1]);
            SmallKeyboard("#0000ff", judgments: Marking);
            skins.ShowMarvelousJudgments.Value = true;
            skins.JudgmentOffsetX.Value = moved;
            var chart = ChartOf(GameMode.Typing);
            chart.Notes = new List<HitNote> { Tap("A", 0, 1000), Tap("S", 1, 20_000) };
            Start(chart);
            RunTo(1000);
            Press(Key.A);
            RunTo(1050);
            // The running play shows the word, where the keyboard and the word's own offset put it.
            var running = Draw();
            Assert.That(running.Count(IsMarked), Is.GreaterThan(100), "the judgment shows");
            OpenOverThePlay(full);
            Tick();

            var pixels = Draw();

            var (covered, from, to) = Room(full);
            var (left, right, _, _) = Marked(pixels, covered);
            Assert.Multiple(() =>
            {
                Assert.That(left, Is.GreaterThanOrEqualTo(from - 2f));
                Assert.That(right, Is.LessThanOrEqualTo(to + 2f));
                Assert.That(right - left, Is.GreaterThan(30), "the whole word shows");
            });
        }

        // A storyboard with a square on every layer, the one behind the playfield blue and the others yellow, which also
        // moves the playfield far off the window.
        private static void WriteStoryboard(string folder)
        {
            const long end = TimeSpan.TicksPerMinute;
            var board = new OrtbStoryboard();
            var places = new (OrtbLayer Layer, OrtbAnchor Anchor, uint Colour)[]
            {
                (OrtbLayer.Background, OrtbAnchor.TopRight, 0x0000ffff),
                (OrtbLayer.Field, OrtbAnchor.Right, 0xffff00ff),
                (OrtbLayer.Foreground, OrtbAnchor.BottomRight, 0xffff00ff),
                (OrtbLayer.Overlay, OrtbAnchor.Top, 0xffff00ff)
            };
            foreach (var (layer, anchor, colour) in places)
            {
                board.Tracks.Add(new OrtbTrack
                {
                    Target = new OrtbTargetRef(OrtbTargetKind.Object, board.Objects.Count),
                    Channel = OrtbChannel.Color,
                    Keyframes = new List<OrtbKeyframe> { new(0, 0, colour) }
                });
                board.Objects.Add(new OrtbObject
                {
                    Kind = OrtbObjectKind.Shape, Layer = layer, Anchor = anchor, Origin = anchor,
                    Width = 160, Height = 160, StartTicks = 0, EndTicks = end
                });
            }
            board.Tracks.Insert(0, new OrtbTrack
            {
                Target = new OrtbTargetRef(OrtbTargetKind.Playfield),
                Channel = OrtbChannel.X,
                Keyframes = new List<OrtbKeyframe> { new(0, 0, 4_000_000) }
            });
            OrtbPackage.WriteToDirectory(Path.Combine(folder, "storyboard"), board);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OfAStoryboardOnlyTheBackgroundShowsBesideTheSettings(bool full)
        {
            SmallKeyboard(Marking);
            var chart = ChartOf(GameMode.Typing);
            chart.Notes = new List<HitNote> { Tap("A", 0, 20_000) };
            chart.ParentSet!.FolderPath = Path.Combine(root, "with-storyboard");
            WriteStoryboard(chart.ParentSet.FolderPath);
            Start(chart);
            RunTo(800);
            int Count(RgbaPixel[] pixels, Func<RgbaPixel, bool> colour) => pixels.Count(colour);
            bool Yellow(RgbaPixel p) => p.R > 150 && p.G > 150 && p.B < 40;
            bool Blue(RgbaPixel p) => p.B > 150 && p.R < 40 && p.G < 40;
            var running = Draw();
            Assert.That(Count(running, Yellow), Is.GreaterThan(1000), "the storyboard runs");
            Assert.That(Count(running, IsMarked), Is.Zero, "and has moved the keyboard off the window");

            OpenOverThePlay(full);
            Tick();
            var pixels = Draw();

            var (covered, from, to) = Room(full);
            var (left, right, _, _) = Marked(pixels, covered);
            Assert.Multiple(() =>
            {
                Assert.That(Count(pixels, Yellow), Is.Zero, "nothing over the background");
                Assert.That(Count(pixels, Blue), Is.GreaterThan(1000), "its background");
                Assert.That(left, Is.GreaterThanOrEqualTo(from - 2f));
                Assert.That(right, Is.LessThanOrEqualTo(to + 2f));
            });
        }

        [TestCase(GameMode.Typing)]
        [TestCase(GameMode.Vsrg)]
        public void StandingAPlayAtAMomentShowsItAndJudgesNothing(GameMode mode)
        {
            // As a visual snapshot stands it: started, and stopped before its first tick.
            var chart = ChartOf(mode);
            mods.ActiveMode = mode;
            game.StartGameplay(chart.ParentSet!, chart);
            HoldSongClock();
            var recorder = Get<object>("replayRecorder");
            int Recorded(string name) =>
                ((ICollection)recorder.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(recorder)!).Count;

            // The hold and the tap before this moment are long past their windows, so a tick at it would miss them.
            Call("StandPlayAt", 2200.0);
            Call("OpenSettingsSidebar");
            // A song that ran on under the pause would be a second further.
            songWall += 1000.0;
            Tick();
            Draw();

            Assert.Multiple(() =>
            {
                Assert.That(Playfield.IsClockPending && mode == GameMode.Typing, Is.False, "the typing notes are drawn");
                Assert.That((Playfield.CurrentTrackTime, Get<double>("gameplayTimeMs")), Is.EqualTo((2200.0, 2200.0)), "the moment that is drawn");
                Assert.That((Scores.Judgments.Count, Scores.CountMiss, Scores.Score), Is.EqualTo((0, 0, 0L)));
                Assert.That((Recorded("events"), Recorded("typing")), Is.EqualTo((0, 0)));
                Assert.That(LeadIn.CurrentTime, Is.EqualTo(2200.0).Within(1.0), "the play goes on from there");
            });
        }

        // ---- The settings show on the paused play ----

        [Test]
        public void TheLaneSettingsShowOnThePausedPlayByKeyAndByMouse()
        {
            Start(ChartOf(GameMode.Vsrg));
            RunTo(800);
            CtrlO();
            sidebar.SelectSection("VSRG");
            var lanes = Lanes.VsrgPlayfield;
            Draw();

            var track = RowControl("Scroll speed", "Slider");
            Click(InWindow(track.Right - 1f, track.Y + track.Height / 2f));
            double byMouse = lanes.ScrollPixelsPerSecond;
            Assert.That(byMouse, Is.GreaterThan(2900.0), "by mouse");
            // The pressed slider has the focus, so the arrow key steps it back.
            Press(Key.Left);
            Assert.That(lanes.ScrollPixelsPerSecond, Is.EqualTo(byMouse - VsrgSettings.ScrollSpeedStep), "by key");

            Draw();
            Click(CentreOf(RowControl("Upscroll", "Toggle")));
            Assert.That(lanes.Upscroll, Is.True);
            Press(Key.Space);
            Assert.That(lanes.Upscroll, Is.False);

            Settings.ScratchSide.Value = ScratchSide.Right;
            double renderOffset = lanes.RenderOffsetMs, judgementOffset = lanes.JudgementOffsetMs;
            skins.VisualOffset.Value += 30;
            Tick();
            Assert.Multiple(() =>
            {
                Assert.That(lanes.ScratchSide, Is.EqualTo(ScratchSide.Right));
                Assert.That(lanes.RenderOffsetMs - renderOffset, Is.EqualTo(30.0).Within(1e-9));
                Assert.That(lanes.JudgementOffsetMs, Is.EqualTo(judgementOffset), "judging keeps the offsets of the play's start");
            });
        }

        [Test]
        public void TheDefaultScratchKeyOfAPausedPlayFollowsTheSide()
        {
            Start(WithSet(new BeatmapDifficulty
            {
                Name = "Turntable", Mode = GameMode.Vsrg, KeyCount = 8, ScratchMask = 1UL, IsLoaded = true,
                ChartHash = new string('9', 64), Notes = new List<HitNote> { Tap("A", 0, 1200), Tap("S", 1, 9000) }
            }));
            RunTo(800);
            CtrlO();
            Assert.That(Lanes.KeybindMap!.GetBinding(0).PrimaryKey, Is.EqualTo(Key.A));

            Settings.ScratchSide.Value = ScratchSide.Right;
            Tick();

            Assert.That(Lanes.KeybindMap!.GetBinding(0).PrimaryKey, Is.EqualTo(Key.Semicolon));
        }

        [Test]
        public void TheNoteColouringShowsOnThePausedLanes()
        {
            bool ByBeat() => ((ManiaNoteColours)typeof(VsrgPlayfieldDrawable)
                .GetField("noteColouring", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(Lanes.VsrgPlayfield)!).ByBeat;
            Start(ChartOf(GameMode.Vsrg));
            RunTo(800);
            CtrlO();
            Draw();
            Assert.That(ByBeat(), Is.False);

            skins.ManiaNoteColours.Value = ManiaNoteColouring.ByBeat;
            Draw();

            Assert.That(ByBeat(), Is.True);
        }

        [Test]
        public void AWatchedLaneReplayKeepsItsOwnVisualOffset()
        {
            var chart = ChartOf(GameMode.Vsrg);
            var keys = Settings.GetKeybindMap(chart.Keymode);
            Key first = Enum.GetValues<Key>().First(k => keys.TryResolveColumn(k, out byte column) && column == 0);
            Start(chart);
            RunTo(1000);
            Down(first);
            RunTo(2000);
            Up(first);
            clock.CurrentTime = 20_000;
            Call("ShowResults");
            HangGuard.Until(() => Get<PlayResult>("playResult") is { ReplayPath: not null }, "the replay to be saved");
            // The player has since moved the offset, which the replay was not played with.
            skins.VisualOffset.Value += 30;
            Call("StartReplayPlayback", Get<PlayResult>("playResult").ReplayPath);
            OnTestClock();
            RunTo(800);
            var lanes = Lanes.VsrgPlayfield;
            double replayed = lanes.RenderOffsetMs;

            CtrlO();
            skins.VisualOffset.Value += 30;
            Tick();

            Assert.That((State, lanes.RenderOffsetMs), Is.EqualTo(((true, true, false), replayed)));
        }

        [Test]
        public void TheKeyboardSettingsShowOnThePausedPlay()
        {
            Start(ChartOf(GameMode.Typing));
            RunTo(800);
            CtrlO();
            Assert.That(Playfield.Keyboard.TryGetSides(out float left, out float right), Is.True);

            skins.KeySize.Value = 1.4f;
            Tick();

            Assert.That(Playfield.Keyboard.TryGetSides(out float newLeft, out float newRight), Is.True);
            Assert.That(newRight - newLeft, Is.GreaterThan(right - left));
        }

        [TestCase(1440, 1080)]
        [TestCase(2560, 1080)]
        public void APausedPlayIsLaidOutInTheWindowWhileACanvasIsBeingDrawnOn(int width, int height)
        {
            Window(width, height);
            Start(ChartOf(GameMode.Vsrg));
            RunTo(800);
            CtrlO();
            // As the draw thread leaves the renderer in the middle of a frame.
            var (renderer, target) = Windows[(width, height)];
            renderer.Begin(target.Framebuffer);
            renderer.SetVirtualViewport(1920f, 1080f);

            Tick();

            Assert.That((Lanes.VsrgPlayfield.Layout.ViewportWidth, Lanes.VsrgPlayfield.Layout.ViewportHeight), Is.EqualTo((width, height)));
            renderer.End(present: false);
        }

        // ---- The paused play keeps its rules ----

        [TestCase(GameMode.Typing)]
        [TestCase(GameMode.Vsrg)]
        public void AChangeOfRulesOrRhythmJudgeLevelLeavesTheTimingBarOfThePausedPlay(GameMode mode)
        {
            skins.RhythmJudgeLevel.Value = 7;
            Settings.ActiveRulesetId.Value = VsrgRulesetChoice.IdOfJudge(4);
            Start(ChartOf(mode));
            RunTo(800);
            var bar = mode == GameMode.Vsrg ? Lanes.VsrgPlayfield.URBar : Playfield.URBar;
            var bands = bar.GetActiveBands().ToList();
            string? rules = bar.ActiveRuleset?.Name;
            CtrlO();

            skins.RhythmJudgeLevel.Value = 12;
            Settings.ActiveRulesetId.Value = VsrgRulesetChoice.IdOfJudge(9);
            Tick();

            Assert.That(bar.ActiveRuleset?.Name, Is.EqualTo(rules));
            Assert.That(bar.GetActiveBands(), Is.EqualTo(bands));
        }

        [Test]
        public void DraggingALaneSliderReadsNoRulesetFolderAndChoosingRulesStillDoes()
        {
            int Installed()
            {
                object snapshot = Field("songSelectRulesetSnapshot").GetValue(game)!;
                object popover = snapshot.GetType().GetProperty("Popover")!.GetValue(snapshot)!;
                return (int)popover.GetType().GetProperty("TotalInstalledCount")!.GetValue(popover)!;
            }
            Start(ChartOf(GameMode.Vsrg));
            RunTo(800);
            CtrlO();
            sidebar.SelectSection("VSRG");
            Draw();
            Call("RefreshSongSelectRulesetSnapshot");
            int before = Installed();
            // A ruleset that appears in the folder is counted the next time the folder is read.
            new RulesetLibrary(root).Clone(RulesetLibrary.IdVsrgContinuousJ4, "Added meanwhile");
            double speed = Settings.ScrollSpeed.Value;

            var track = RowControl("Scroll speed", "Slider");
            float y = track.Y + track.Height / 2f;
            Mouse(InWindow(track.X + 2f, y), true);
            for (int step = 1; step <= 10; step++) Move(InWindow(track.X + track.Width * step / 10f, y));
            Mouse(InWindow(track.Right, y), false);
            Press(Key.Left);

            Assert.That(Settings.ScrollSpeed.Value, Is.Not.EqualTo(speed));
            Assert.That(Installed(), Is.EqualTo(before));

            Settings.ActiveRulesetId.Value = VsrgRulesetChoice.IdOfJudge(9);
            Assert.That(Installed(), Is.EqualTo(before + 1));
        }

        // ---- Which charts each keymode lists ----

        private static readonly KeymodeKey SixKeys = KeymodeKey.Vsrg(6);
        private static readonly KeymodeKey FiveAndScratch = KeymodeKey.Vsrg(6, 1UL);

        private SongSelectKeymodeTabs Tabs => Get<SongSelectKeymodeTabs>("keymodeTabs");

        // A library of this one chart, shown in the tab of the keymode named.
        private void Library(BeatmapDifficulty chart, KeymodeKey tab)
        {
            var sets = new List<BeatmapSet> { chart.ParentSet! };
            Set("loadedBeatmaps", sets);
            Tabs.Lists = Settings.Lists;
            Tabs.Rebuild(sets, tab);
        }

        private static string SwitchOf(KeymodeKey mode, KeymodeKey own) => Texts.Settings.ModeLists(TextNames.Mode(mode), TextNames.Mode(own));

        // Flips the switch named, in the panel open over the play, by a click or by moving to it with the arrows.
        private void Flip(string label, bool byKey)
        {
            sidebar.SetQuery(label);
            Draw();
            if (!byKey)
            {
                Click(CentreOf(RowControl(label, "Toggle")));
                return;
            }
            for (int i = 0; i < 20 && sidebar.FocusedRow != label; i++) Press(Key.Down);
            Assert.That(sidebar.FocusedRow, Is.EqualTo(label));
            // Enter on a search result goes to its row and ends the search; Enter on the row flips the switch.
            Press(Key.Enter);
            Assert.That(sidebar.FocusedRow, Is.EqualTo(label));
            Press(Key.Enter);
        }

        // Where the switch named is drawn while it takes clicks; a locked switch takes none.
        private RectangleF SwitchPlace(string label)
        {
            sidebar.SetQuery(label);
            Draw();
            return RowControl(label, "Toggle");
        }

        [TestCase(false, TestName = "ListsChangedOverAPlayByMouseLeaveItItsChartAndKeymode")]
        [TestCase(true, TestName = "ListsChangedOverAPlayByKeyLeaveItItsChartAndKeymode")]
        public void ListsChangedOverAPlayLeaveItItsChartAndKeymode(bool byKey)
        {
            var chart = ChartOf(GameMode.Vsrg, keys: 6);
            chart.ScratchMask = 1UL;
            Library(chart, SixKeys);
            var shown = Tabs.Lists;
            Start(chart);
            RunTo(800);
            Assert.That(Lanes.Keymode, Is.EqualTo(SixKeys));
            CtrlO();

            // 6K is the one list with this layout, so its switch is locked. By mouse it is pressed where it stood while another
            // mode listed the layout too.
            if (byKey)
            {
                Flip(SwitchOf(SixKeys, FiveAndScratch), byKey);
            }
            else
            {
                Settings.SetListed(FiveAndScratch, FiveAndScratch, true);
                var place = SwitchPlace(SwitchOf(SixKeys, FiveAndScratch));
                Settings.SetListed(FiveAndScratch, FiveAndScratch, false);
                Draw();
                Click(CentreOf(place));
            }
            Assert.That(Settings.Lists.Lists(SixKeys, FiveAndScratch), Is.True, "locked");

            Flip(SwitchOf(FiveAndScratch, FiveAndScratch), byKey);
            Assert.That(Settings.Lists.Lists(FiveAndScratch, FiveAndScratch), Is.True);
            Flip(SwitchOf(SixKeys, FiveAndScratch), byKey);
            Assert.That(Settings.Lists.Lists(SixKeys, FiveAndScratch), Is.False);
            Call("TakeModeLists");
            Assert.That((Tabs.Lists, Get<BeatmapDifficulty?>("currentDifficulty"), Lanes.Keymode), Is.EqualTo((shown, chart, SixKeys)));

            CtrlO();
            Press(Key.Escape);
            Set("currentScreen", ScreenState.Results);
            Call("TakeModeLists");
            Assert.That((Tabs.Lists, Tabs.ActiveKeymode, Get<BeatmapDifficulty?>("currentDifficulty")),
                Is.EqualTo((shown, (KeymodeKey?)SixKeys, chart)), "the results keep the tab and the chart");

            Call("RetryPlay");
            Assert.That((Screen, Get<BeatmapDifficulty?>("currentDifficulty"), Lanes.Keymode),
                Is.EqualTo((ScreenState.Gameplay, chart, SixKeys)), "Try again plays as before");
        }

        [Test]
        public void AMirroredPlayInAnotherKeymodeIsJudgedAgainOnItsOwnLanes()
        {
            var eight = KeymodeKey.Vsrg(8);
            var sevenAndScratch = KeymodeKey.Vsrg(8, 1UL);
            var chart = ChartOf(GameMode.Vsrg, keys: 8);
            Assert.That(chart.Keymode, Is.EqualTo(sevenAndScratch));
            Settings.SetListed(eight, sevenAndScratch, true);
            Library(chart, eight);
            mods.ActiveMode = GameMode.Vsrg;
            mods.ToggleMod("mirror");

            Start(chart);
            Assert.That(Lanes.Keymode, Is.EqualTo(eight));
            var map = Settings.GetKeybindMap(eight);
            foreach (var note in Lanes.ActiveDifficulty!.Notes.OrderBy(n => n.StartTime).ToList())
            {
                Key key = Enum.GetValues<Key>().First(k => map.TryResolveColumn(k, out byte column) && column == note.Column);
                RunTo(note.StartTime.TotalMilliseconds);
                Down(key);
                Up(key);
            }
            clock.CurrentTime = 20_000;
            Get<InterpolatingFramedClock>("masterClock").ProcessFrame();
            Call("ShowResults");
            HangGuard.Until(() => Get<PlayResult>("playResult") is { ReplayPath: not null } result && result.RatingText != ShownRating.PendingText
                && result.AvailableRulesetNames is { Count: > 1 }, "the replay to be saved");

            Call("CycleResultsRuleset", 1);

            var again = Get<PlayResult>("playResult").TemporaryRescore!;
            Assert.That(again.MaxCombo, Is.EqualTo(chart.Notes.Count));
        }

        [Test]
        public void TryAgainAfterSongSelectTakesNoKeymodeFromAnEarlierPlay()
        {
            var fourDouble = ChartOf(GameMode.Vsrg, keys: 8);
            fourDouble.TwoHalves = true;
            Start(fourDouble);
            Call("ReturnToSongSelect");
            // The results of a saved play of another chart, and R there.
            var sevenAndScratch = ChartOf(GameMode.Vsrg, keys: 8);
            Set("currentBeatmapSet", sevenAndScratch.ParentSet);
            Set("currentDifficulty", sevenAndScratch);
            Set("currentScreen", ScreenState.Results);

            Call("RetryPlay");

            Assert.That(Lanes.Keymode, Is.EqualTo(KeymodeKey.Vsrg(8, 1UL)));
        }

        // ---- A pause by the settings is a pause like any other ----

        private (string Replay, long Score, int MaxCombo, string Grade) PlayPausing(GameMode mode, bool bySettings)
        {
            var chart = ChartOf(mode);
            string[] keys = { "A", "S", "D", "F" };
            Key KeyFor(string name)
            {
                if (mode != GameMode.Vsrg) return Enum.Parse<Key>(name);
                var map = Settings.GetKeybindMap(chart.Keymode);
                return Enum.GetValues<Key>().First(k => map.TryResolveColumn(k, out byte column) && column == Array.IndexOf(keys, name));
            }
            void At(double moment, string name, bool down)
            {
                RunTo(moment);
                if (down) Down(KeyFor(name));
                else Up(KeyFor(name));
            }

            skins.InstantPause.Value = true;
            Start(chart);
            At(1010, "A", true);
            At(1505, "S", true);
            At(1580, "S", false);
            At(1990, "A", false);
            At(2510, "D", true);
            RunTo(2600);
            if (bySettings)
            {
                CtrlO();
                At(2600, "D", false);
                // In the panel: a search for the lanes' own keys, the arrows, and settings that change the look.
                foreach (Key key in new[] { Key.D, Key.F, Key.J, Key.K })
                {
                    Press(key);
                    Queue.EnqueueText(char.ToLowerInvariant(key.ToString()[0]), 0.0);
                    Handle();
                }
                Press(Key.Escape);
                Press(Key.Down);
                Press(Key.Right);
                Settings.ScrollSpeed.Value = 1500;
                Settings.Upscroll.Value = true;
                skins.VisualOffset.Value += 20;
                Tick();
                CtrlO();
            }
            else
            {
                Press(Key.Escape);
                At(2600, "D", false);
            }
            Assert.That(State, Is.EqualTo((true, false, false)));
            Press(Key.Escape);
            At(2650, "D", true);
            At(3010, "D", false);
            At(5020, "A", true);
            At(5060, "A", false);
            At(5110, "F", true);
            At(5300, "F", false);
            At(5520, "S", true);
            At(6500, "S", false);
            clock.CurrentTime = 20_000;
            Get<InterpolatingFramedClock>("masterClock").ProcessFrame();
            Call("ShowResults");
            HangGuard.Until(() => Get<PlayResult>("playResult") is { ReplayPath: not null } shown && shown.RatingText != ShownRating.PendingText,
                "the replay to be saved");
            var result = Get<PlayResult>("playResult");

            OrtrReplay replay = OrtrPackage.Read(Path.Combine(root, result.ReplayPath!)).Replay;
            Assert.That(replay.Pauses, Has.Count.EqualTo(1));
            replay.PlayedAtUnixSeconds = 0;
            replay.GameVersion = "any";
            // How long a pause lasted is wall-clock time, which two runs of a test do not share.
            replay.Pauses = replay.Pauses.Select(pause => pause with { DurationMs = 0 }).ToList();
            Call("ReturnToSongSelect");
            return (Convert.ToHexString(OrtrPackage.EncodeReplayCbor(replay)), result.Score, result.MaxCombo, result.Grade);
        }

        [TestCase(GameMode.Typing)]
        [TestCase(GameMode.Vsrg)]
        public void APlayPausedByTheSettingsIsScoredAndRecordedAsOnePausedByEsc(GameMode mode)
        {
            var byEsc = PlayPausing(mode, bySettings: false);
            var bySettings = PlayPausing(mode, bySettings: true);

            Assert.That(bySettings, Is.EqualTo(byEsc));
        }
    }

    /// <summary>Where a paused play goes beside the settings.</summary>
    [TestFixture]
    public class PlayPlacementTests
    {
        private static readonly Vector2 Window = new(1920f, 1080f);

        [Test]
        public void APlayThatFitsKeepsItsSizeInTheMiddleOfTheRoom()
        {
            var placement = PlayPlacement.Beside(Window, 900f, 20f, new PlayExtent(760f, 1160f, 960f));

            Assert.That(placement, Is.EqualTo(new PlayPlacement(1f, new Vector2(450f, 0f))));
        }

        [Test]
        public void AWiderPlayIsMadeJustSmallEnoughAroundTheMiddleOfTheWindow()
        {
            var placement = PlayPlacement.Beside(Window, 900f, 10f, new PlayExtent(0f, 2000f, 1000f));

            Assert.That(placement.Scale, Is.EqualTo(0.5f));
            Assert.That(placement.Offset, Is.EqualTo(new Vector2(910f, 270f)));
        }

        [TestCase(1200f, 210f)]
        [TestCase(700f, 310f)]
        public void AMiddleOffToOneSideStillLeavesAllOfThePlayInTheRoom(float middle, float moved)
        {
            // The room reaches from 510 to 1910, and the play, 1300 wide, from 300 to 1600: it may move by 210 to 310.
            var placement = PlayPlacement.Beside(Window, 500f, 10f, new PlayExtent(300f, 1600f, middle));

            Assert.That(placement, Is.EqualTo(new PlayPlacement(1f, new Vector2(moved, 0f))));
        }
    }
}
