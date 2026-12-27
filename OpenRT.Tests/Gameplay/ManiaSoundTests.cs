using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Timing;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// The sounds a Mania play starts while the keyboard of RhythmTyper shares its score processor and its sample player, as
    /// both modes do in the game, and that each mode's playfield shows the hits of its own plays only.
    /// </summary>
    [TestFixture]
    public class ManiaSoundTests
    {
        public enum Driver
        {
            Live,
            Autoplay,
            WatchedReplay
        }

        private readonly record struct Input(byte Column, double DownMs, double UpMs);

        private string root = "";
        private SkinManager skins = null!;
        private RecordingSamplePlayer samples = null!;
        private ScoreProcessor scores = null!;
        private PlayfieldDrawable keyboard = null!;
        private TypingGameMode typing = null!;
        private VsrgGameMode mania = null!;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-mania-sounds-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            skins = new SkinManager(Path.Combine(root, "Skins"));
            skins.ParticlesEnabled.Value = true;
            skins.ShowMarvelousJudgments.Value = true;
            samples = new RecordingSamplePlayer();
            scores = new ScoreProcessor();
            keyboard = new PlayfieldDrawable(skins, samples, scores);
            typing = new TypingGameMode(keyboard, new AutoplayEngine(keyboard, null!, scores), scores);
            mania = new VsrgGameMode(skins, samples, scores);
        }

        [TearDown]
        public void TearDown()
        {
            keyboard.Dispose();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private static long Ticks(double ms) => InputTiming.MillisecondsToTicks(ms);

        private static HitNote Tap(byte column, double ms) => new()
        {
            Column = column,
            StartTime = ChartTime.FromMilliseconds(ms),
            EndTime = ChartTime.FromMilliseconds(ms),
            TypeString = "tap"
        };

        private static HitNote Hold(byte column, double ms, double endMs) => new()
        {
            Column = column,
            StartTime = ChartTime.FromMilliseconds(ms),
            EndTime = ChartTime.FromMilliseconds(endMs),
            Duration = ChartTime.FromMilliseconds(endMs - ms),
            TypeString = "hold"
        };

        private static BeatmapDifficulty Chart(params HitNote[] notes)
        {
            var chart = new BeatmapDifficulty
            {
                DiffId = "mania-sounds",
                Name = "4K",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 8.0,
                IsLoaded = true,
                ChartHash = new string('d', 64),
                TimingPoints = new List<TimingPoint> { new() { Time = TimeSpan.Zero, Bpm = 150.0 } },
                Notes = notes.ToList()
            };
            chart.ParentSet = new BeatmapSet
            {
                Meta = new BeatmapMeta { MapsetId = "mania-sounds", SongName = "Test Song", ArtistName = "OpenRT" },
                Difficulties = new List<BeatmapDifficulty> { chart }
            };
            chart.Summarize();
            return chart;
        }

        // One tap, a chord of two and another tap.
        private static BeatmapDifficulty FourTaps() => Chart(Tap(0, 1000), Tap(1, 1200), Tap(2, 1200), Tap(3, 1400));

        private static Input[] Exactly(BeatmapDifficulty chart) => chart.Notes
            .Select(n => new Input(n.Column, n.StartTime.TotalMilliseconds,
                n.Type == NoteType.Hold ? n.EffectiveEndTime.TotalMilliseconds : n.StartTime.TotalMilliseconds + 30))
            .ToArray();

        private static void Begin(
            VsrgGameMode mode,
            BeatmapDifficulty chart,
            bool autoplay = false,
            ReplayPlayer? replay = null,
            ReplayRecorder? recorder = null) =>
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = chart.ParentSet,
                Difficulty = chart,
                VsrgRulesetId = OrtrReplay.RulesetRhythmJudgeLanes,
                IsAutoplay = autoplay,
                ReplayPlayer = replay,
                ReplayRecorder = recorder,
                RecordReplay = recorder != null,
                PlayedAtUtc = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)
            });

        // Steps the play as the game does: the inputs since the last step, then the update.
        private static OrtrReplay? Run(VsrgGameMode mode, BeatmapDifficulty chart, IEnumerable<Input> inputs)
        {
            var events = inputs
                .SelectMany(i => new[] { (Ms: i.DownMs, Down: true, i.Column), (Ms: i.UpMs, Down: false, i.Column) })
                .OrderBy(e => e.Ms)
                .ToList();
            double end = chart.Notes.Max(n => n.EffectiveEndTime.TotalMilliseconds) + 1000;
            int next = 0;
            for (double t = 0; t <= end; t += 10)
            {
                for (; next < events.Count && events[next].Ms <= t; next++)
                {
                    if (events[next].Down) mode.HandleColumnPress(events[next].Column, Ticks(events[next].Ms));
                    else mode.HandleColumnRelease(events[next].Column, Ticks(events[next].Ms));
                }
                mode.Update(t, 10);
            }
            return mode.Finish(end, end);
        }

        private void Play(Driver driver, BeatmapDifficulty chart, IReadOnlyList<Input> inputs)
        {
            switch (driver)
            {
                case Driver.Live:
                    Begin(mania, chart);
                    Run(mania, chart, inputs);
                    break;
                case Driver.Autoplay:
                    Begin(mania, chart, autoplay: true);
                    Run(mania, chart, Array.Empty<Input>());
                    break;
                case Driver.WatchedReplay:
                    // Recorded by a mode with a score processor and a sample player of its own.
                    var recorded = new VsrgGameMode(skins, new RecordingSamplePlayer(), new ScoreProcessor());
                    Begin(recorded, chart, recorder: new ReplayRecorder());
                    OrtrReplay replay = Run(recorded, chart, inputs)!;
                    Begin(mania, chart, replay: new ReplayPlayer(replay));
                    Run(mania, chart, Array.Empty<Input>());
                    break;
            }
        }

        private (int Hits, int Breaks) Sounds => (samples.Count("hitsound"), samples.Count("combobreak"));

        [Test]
        public void APressOnANoteStartsOneHitSoundAtOnce()
        {
            Begin(mania, FourTaps());

            mania.HandleColumnPress(0, Ticks(1000));

            Assert.That(samples.Played, Is.EqualTo(new[] { ("hitsound", 1f) }));
        }

        [Test]
        public void EveryHitStartsOneHitSound([Values] Driver driver)
        {
            BeatmapDifficulty chart = FourTaps();

            Play(driver, chart, Exactly(chart));

            Assert.That(scores.CountMarvelous, Is.EqualTo(4));
            Assert.That(Sounds, Is.EqualTo((4, 0)), "one for each note, two for the chord");
        }

        [Test]
        public void AChartWithItsOwnSoundsStartsNoHitSound([Values] Driver driver)
        {
            BeatmapDifficulty chart = FourTaps();
            chart.PlaysNoMusic = true;
            chart.Sounds = new[] { new ChartSound(1, "1.wav") };
            foreach (HitNote note in chart.Notes) note.Sound = new NoteSound(1, 1f);

            Play(driver, chart, Exactly(chart));

            Assert.That(scores.CountMarvelous, Is.EqualTo(4));
            Assert.That(Sounds, Is.EqualTo((0, 0)));
        }

        [Test]
        public void AHoldUnderRhythmJudgeStartsOneSoundForItsPressAndOneForItsRelease([Values] Driver driver)
        {
            BeatmapDifficulty chart = Chart(Hold(0, 1000, 2000));

            Play(driver, chart, Exactly(chart));

            Assert.That(scores.Judgments.Select(j => j.IsRelease), Is.EqualTo(new[] { false, true }));
            Assert.That(Sounds, Is.EqualTo((2, 0)));
        }

        // Autoplay misses nothing, so it breaks no combo.
        [Test]
        public void ARunOfMissesStartsOneComboBreakSound([Values(Driver.Live, Driver.WatchedReplay)] Driver driver)
        {
            const int hits = 30;
            BeatmapDifficulty chart = Chart(Enumerable.Range(0, hits + 3).Select(i => Tap((byte)(i % 4), 1000 + 200 * i)).ToArray());

            Play(driver, chart, Exactly(chart).Take(hits).ToArray());

            Assert.That(scores.CountMiss, Is.EqualTo(3));
            Assert.That(Sounds, Is.EqualTo((hits, 1)));
        }

        [Test]
        public void AManiaPlayLeavesTheKeyboardOfRhythmTyperAlone([Values] Driver driver)
        {
            BeatmapDifficulty chart = FourTaps();

            Play(driver, chart, Exactly(chart));

            Assert.That(mania.VsrgPlayfield.URBar.TickCount, Is.EqualTo(4));
            Assert.That(
                (keyboard.ParticleCount, keyboard.TopJudgmentResult, keyboard.PopupCount, keyboard.URBar.TickCount),
                Is.EqualTo((0, (HitResult?)null, 0, 0)));
        }

        [Test]
        public void ARhythmTyperPlayAfterAManiaPlaySoundsAndShowsItsHits()
        {
            BeatmapDifficulty lanes = FourTaps();
            Play(Driver.Live, lanes, Exactly(lanes));
            mania.Flush();
            samples.Played.Clear();
            var chart = new BeatmapDifficulty
            {
                Name = "Keys",
                Mode = GameMode.Typing,
                OverallDifficulty = 6.0,
                IsLoaded = true,
                ChartHash = new string('a', 64),
                Notes = new List<HitNote>
                {
                    new() { Key = "F", StartTime = ChartTime.FromMilliseconds(500), TypeString = "tap" },
                    new() { Key = "J", StartTime = ChartTime.FromMilliseconds(500), TypeString = "tap" },
                    new() { Key = "F", StartTime = ChartTime.FromMilliseconds(1500), TypeString = "tap" }
                }
            };
            chart.Summarize();

            typing.BeginSession(new GameModeSessionConfig { Difficulty = chart, JudgeLevel = JudgeLevels.Standard });
            typing.Update(490, 10);
            typing.HandleKeyDown(Key.F, repeat: false, Ticks(520), 520);
            typing.HandleKeyDown(Key.J, repeat: false, Ticks(520), 520);

            Assert.That(samples.Played, Is.EqualTo(new[] { ("hitsound", 1f), ("hitsound", 1f) }));
            Assert.That(keyboard.TopJudgmentResult, Is.EqualTo(HitResult.Marvelous));
            Assert.That(keyboard.ParticleCount, Is.GreaterThan(0));
            Assert.That(keyboard.URBar.TickCount, Is.EqualTo(2));

            typing.Update(2500, 10);

            Assert.That(scores.CountMiss, Is.EqualTo(1));
            Assert.That(Sounds, Is.EqualTo((2, 1)));
            Assert.That(mania.VsrgPlayfield.URBar.TickCount, Is.Zero, "the lanes show no hit of the keyboard");
        }
    }
}
