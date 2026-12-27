using System.Numerics;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Skinning;
using OpenRT.Timing;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    /// <summary>
    /// The fade from a play to its results starts from the picture the play ended with, whichever mode was played. The frames
    /// are the game's own, drawn without a window.
    /// </summary>
    [TestFixture]
    public class ResultsFadeTests
    {
        // The last note is at 1600 ms; by this time every note is judged and the timing bar still shows the last hits.
        private const double EndMs = 2100;

        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        private string root = "";
        private AudioManager audio = null!;
        private RetryTests.Rig rig = null!;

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
            root = Path.Combine(Path.GetTempPath(), "openrt-results-fade-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS audio device not available in this test environment");
            if (canvas == null) Assert.Ignore("no Vulkan device to draw with");
            rig = new RetryTests.Rig(Path.Combine(root, "data"), audio, canvas);
        }

        [TearDown]
        public void TearDown()
        {
            rig?.Dispose();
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

        private static readonly string[] Keys = { "D", "F", "J", "K" };

        // Four taps, one in each lane or on each key.
        private static BeatmapSet Song(GameMode mode)
        {
            var chart = new BeatmapDifficulty
            {
                Name = mode == GameMode.Vsrg ? "Lanes" : "Keys",
                Mode = mode,
                KeyCount = mode == GameMode.Vsrg ? 4 : 0,
                OverallDifficulty = 5.0,
                IsLoaded = true,
                ChartHash = new string(mode == GameMode.Vsrg ? '7' : '8', 64),
                Notes = Enumerable.Range(0, 4).Select(i => new HitNote
                {
                    Column = (byte)i,
                    Key = mode == GameMode.Vsrg ? "" : Keys[i],
                    StartTime = ChartTime.FromMilliseconds(1000 + 200 * i),
                    TypeString = "tap"
                }).ToList()
            };
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = chart.Name + " Song", ArtistName = "Test" } };
            chart.ParentSet = set;
            set.Difficulties.Add(chart);
            return set;
        }

        // Hits all notes but the last, each a little later than the one before.
        private void PlayToTheEnd(GameMode mode)
        {
            for (int i = 0; i < 3; i++)
            {
                double at = 1000 + 205 * i;
                Update(at);
                if (mode == GameMode.Vsrg)
                {
                    rig.Lanes.HandleColumnPress((byte)i, InputTiming.MillisecondsToTicks(at));
                    rig.Lanes.HandleColumnRelease((byte)i, InputTiming.MillisecondsToTicks(at + 20));
                }
                else
                {
                    rig.Typing.HandleKeyDown(Keys[i], at);
                    rig.Typing.HandleKeyUp(Keys[i], at + 20);
                }
            }
            Update(EndMs);
        }

        private void Update(double timeMs) =>
            rig.Call("UpdatePlay", timeMs, 10.0, new Vector2(canvas!.Target.Width, canvas.Target.Height));

        private RgbaPixel[] Picture()
        {
            rig.Call("DrawFrame", canvas!.Target.Framebuffer);
            return canvas.Target.ReadPixels();
        }

        // The fade at its first moment, before it has darkened anything: it begins far ahead of the clock it follows.
        private RgbaPixel[] FadeBegins()
        {
            rig.Call("ShowResults");
            rig.Set("resultsShownMs", 1e15);
            rig.Tick();
            Assert.That(rig.Screen, Is.EqualTo(ScreenState.Results));
            return Picture();
        }

        private static int Differing(RgbaPixel[] a, RgbaPixel[] b)
        {
            Assert.That(a, Has.Length.EqualTo(b.Length));
            int count = 0;
            for (int i = 0; i < a.Length; i++)
                if (!a[i].Equals(b[i])) count++;
            return count;
        }

        // Plays a song of the mode and returns the picture its fade begins with, which is the one the play ended with.
        private RgbaPixel[] FadeOf(GameMode mode)
        {
            rig.Start(Song(mode));
            PlayToTheEnd(mode);
            RgbaPixel[] last = Picture();
            RgbaPixel[] fade = FadeBegins();
            Assert.That(Differing(fade, last), Is.Zero, $"pixels of the fade after {mode} that the play did not show");
            return fade;
        }

        [Test]
        public void TheFadeShowsTheModeThatWasPlayed()
        {
            RgbaPixel[] mania = FadeOf(GameMode.Vsrg);
            rig.Call("ReturnToSongSelect");
            RgbaPixel[] rhythmTyper = FadeOf(GameMode.Typing);
            rig.Call("ReturnToSongSelect");
            RgbaPixel[] maniaAgain = FadeOf(GameMode.Vsrg);

            Assert.That(Differing(mania, rhythmTyper), Is.GreaterThan(10_000), "the two modes look different");
            Assert.That(Differing(mania, maniaAgain), Is.Zero, "a play of the other mode in between leaves no trace");
        }

        [Test]
        public void TheFadeAfterAWatchedManiaReplayShowsItsLanes()
        {
            BeatmapSet set = Song(GameMode.Vsrg);
            var recorded = new VsrgGameMode(rig.Skins, new RecordingSamplePlayer(), new ScoreProcessor());
            recorded.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = set.Difficulties[0],
                ReplayRecorder = new ReplayRecorder(),
                RecordReplay = true,
                VsrgRulesetId = OrtrReplay.RulesetRhythmJudgeLanes
            });
            recorded.HandleColumnPress(0, InputTiming.MillisecondsToTicks(1010));
            recorded.HandleColumnRelease(0, InputTiming.MillisecondsToTicks(1030));
            var player = new ReplayPlayer(recorded.Finish(EndMs, EndMs)!);
            rig.Call("BeginReplayGameplay", player, null, set, set.Difficulties[0], PlayStart.First);
            for (double t = 1000; t <= EndMs; t += 100) Update(t);
            Assert.That(rig.Lanes.GetCurrentSummary()!.TotalJudged, Is.EqualTo(4));
            RgbaPixel[] last = Picture();

            Assert.That(Differing(FadeBegins(), last), Is.Zero);
        }

        // Watches a replay with one hit to the end of the play.
        private void WatchRhythmTyper(BeatmapSet set)
        {
            var scores = new ScoreProcessor();
            using var keyboard = new PlayfieldDrawable(rig.Skins, new RecordingSamplePlayer(), scores);
            var recorded = new TypingGameMode(keyboard, new AutoplayEngine(keyboard, null!, scores), scores, new ReplayRecorder());
            // A level other than the player's own, whose windows the timing bar would show without the replay's.
            Assert.That(rig.Skins.RhythmJudgeLevel.Value, Is.Not.EqualTo(2));
            recorded.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = set.Difficulties[0],
                RecordReplay = true,
                TypingRulesetId = OrtrReplay.RulesetRhythmJudgeTyping,
                RhythmJudgeLevel = 2
            });
            recorded.HandleKeyDown(Veldrid.Key.D, repeat: false, InputTiming.MillisecondsToTicks(1010), 1010);
            recorded.HandleKeyUp(Veldrid.Key.D, InputTiming.MillisecondsToTicks(1030), 1030, 1030);
            recorded.Update(EndMs, 10);
            var player = new ReplayPlayer(recorded.Finish(EndMs, EndMs)!);
            rig.Call("BeginReplayGameplay", player, null, set, set.Difficulties[0], PlayStart.First);
            for (double t = 1000; t <= EndMs; t += 100) Update(t);
        }

        [Test]
        public void TheFadeAfterAWatchedRhythmTyperReplayShowsItsKeyboard()
        {
            WatchRhythmTyper(Song(GameMode.Typing));
            RgbaPixel[] last = Picture();
            Assert.That(rig.Typing.ScoreHUD.ReplayBadgeText, Is.Not.Empty);

            Assert.That(Differing(FadeBegins(), last), Is.Zero);
        }

        // The two ways out of the results of a watched replay that do not start another replay.
        [Test]
        public void NothingOfAWatchedReplayStaysOnceItsResultsAreLeft([Values] bool playing)
        {
            BeatmapSet set = Song(GameMode.Typing);
            WatchRhythmTyper(set);
            rig.Call("ShowResults");
            Assert.That((rig.Scores.HasReplayOverride, rig.Typing.ReplayHiddenOverride), Is.EqualTo((true, (bool?)false)));

            if (playing) rig.Call("PerformResultsAction", PlayResult.PlayAction);
            else rig.Call("ReturnToSongSelect");

            Assert.That(rig.Screen, Is.EqualTo(playing ? ScreenState.Gameplay : ScreenState.SongSelect));
            Assert.That(rig.Scores.HasReplayOverride, Is.False, "a live play is judged by the player's own windows");
            Assert.That(rig.Typing.ReplayHiddenOverride, Is.Null);
            Assert.That(rig.Typing.ScoreHUD.ReplayBadgeText, Is.Null);
        }

        [Test]
        public void TheFadeKeepsTheLanesWhereTheSkinPutsThem()
        {
            RgbaPixel[] plain = FadeOf(GameMode.Vsrg);
            rig.Call("ReturnToSongSelect");
            var elsewhere = VsrgSkinData.CreateDefault();
            elsewhere.ReceptorPosition = 0.4f;
            elsewhere.ColumnWidth = 50f;
            rig.Skins.CurrentVsrgSkin.Value = new SkinData { Name = rig.Skins.CurrentVsrgSkin.Value.Name, Vsrg = elsewhere };

            Assert.That(Differing(FadeOf(GameMode.Vsrg), plain), Is.GreaterThan(1_000), "the lanes sit elsewhere");
        }

        [Test]
        public void TheFadeAfterARetryFromTheResultsShowsTheLanes()
        {
            rig.Skins.RetryDelayMs.Value = 0;
            FadeOf(GameMode.Vsrg);
            LeadInClock before = rig.LeadIn;
            rig.Tap(Veldrid.Key.R);
            // The screen gets light only as frames of the new play are drawn.
            for (int i = 0; i < 60; i++)
            {
                rig.Advance(10);
                Picture();
            }
            Assert.That(rig.LeadIn, Is.Not.SameAs(before), "the play was started again");
            Assert.That(rig.Screen, Is.EqualTo(ScreenState.Gameplay));

            PlayToTheEnd(GameMode.Vsrg);
            RgbaPixel[] last = Picture();

            Assert.That(last.Any(p => p.R + p.G + p.B > 300), "the screen is light again");
            Assert.That(Differing(FadeBegins(), last), Is.Zero);
        }
    }
}
