using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Timing;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>Which of a chart's own sounds a lane play makes, and that judging does not notice them.</summary>
    [TestFixture]
    public class NoteSoundTests
    {
        private sealed class RecordingOutput : INoteSoundOutput
        {
            public List<(int Id, float Volume)> Played { get; } = new();

            public IEnumerable<int> Ids => Played.Select(p => p.Id);

            public void Play(int soundId, float volume) => Played.Add((soundId, volume));
        }

        private string root = "";
        private SkinManager skins = null!;
        private RecordingSamplePlayer samples = null!;
        private RecordingOutput output = null!;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-note-sounds-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            skins = new SkinManager(Path.Combine(root, "Skins"));
            samples = new RecordingSamplePlayer();
            output = new RecordingOutput();
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private static long Ticks(double ms) => InputTiming.MillisecondsToTicks(ms);

        private static HitNote Tap(byte column, double ms, int sound, float volume = 1f) =>
            Note(column, ms, ms, "tap", sound == 0 ? null : new NoteSound(sound, volume));

        private static HitNote Hold(byte column, double ms, double endMs, int sound, int endSound) =>
            Note(column, ms, endMs, "hold", new NoteSound(sound, 1f, endSound, 0.5f));

        private static HitNote Note(byte column, double ms, double endMs, string type, NoteSound? sound) => new()
        {
            Column = column,
            StartTime = ChartTime.FromMilliseconds(ms),
            EndTime = ChartTime.FromMilliseconds(endMs),
            Duration = ChartTime.FromMilliseconds(endMs - ms),
            TypeString = type,
            Sound = sound
        };

        private static (BeatmapSet Set, BeatmapDifficulty Chart) Charted(List<HitNote> notes, params BackgroundSound[] background)
        {
            var chart = new BeatmapDifficulty
            {
                DiffId = "sounds",
                Name = "4K",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 8.0,
                IsLoaded = true,
                ChartHash = new string('e', 64),
                TimingPoints = new List<TimingPoint> { new() { Time = TimeSpan.Zero, Bpm = 150.0 } },
                Notes = notes,
                PlaysNoMusic = true,
                Sounds = Enumerable.Range(1, 9).Select(id => new ChartSound(id, id + ".wav")).ToArray(),
                BackgroundSounds = background
            };
            var set = new BeatmapSet
            {
                Meta = new BeatmapMeta { MapsetId = "sounds", SongName = "Test Song", ArtistName = "OpenRT" },
                Difficulties = new List<BeatmapDifficulty> { chart }
            };
            chart.ParentSet = set;
            chart.Summarize();
            return (set, chart);
        }

        // Taps of one and two sounds, a chord of one sound, a hold with an end of its own and one without, a note
        // without a sound, and a note whose sound the background plays at the same moment.
        private static (BeatmapSet Set, BeatmapDifficulty Chart) Song() => Charted(
            new List<HitNote>
            {
                Tap(0, 1000, 1, 0.25f),
                Tap(1, 1000, 1, 0.25f),
                Tap(0, 2000, 2),
                Hold(1, 3000, 4000, 4, 5),
                Tap(0, 5000, 3),
                Hold(1, 6000, 7000, 6, 6),
                Tap(2, 8000, 0),
                Tap(3, 9000, 7)
            },
            new BackgroundSound(ChartTime.FromMilliseconds(9000).Ticks, 7, 1f));

        private VsrgGameMode Begin(
            (BeatmapSet Set, BeatmapDifficulty Chart) song,
            ulong ruleset = OrtrReplay.RulesetVsrgContinuous,
            bool autoplay = false,
            ReplayPlayer? replay = null,
            ReplayRecorder? recorder = null,
            int audioOffsetMs = 0)
        {
            var mode = new VsrgGameMode(skins, samples, new ScoreProcessor()) { NoteSoundOutput = output };
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = song.Set,
                Difficulty = song.Chart,
                VsrgRulesetId = ruleset,
                IsAutoplay = autoplay,
                ReplayPlayer = replay,
                ReplayRecorder = recorder,
                RecordReplay = recorder != null,
                AudioOffsetMs = audioOffsetMs,
                PlayedAtUtc = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)
            });
            return mode;
        }

        private static void Press(VsrgGameMode mode, byte column, double ms) => mode.HandleColumnPress(column, Ticks(ms));

        private static void Tap(VsrgGameMode mode, byte column, double ms)
        {
            mode.HandleColumnPress(column, Ticks(ms));
            mode.HandleColumnRelease(column, Ticks(ms + 20));
        }

        [Test]
        public void APressThatHitsPlaysThatNotesSoundInTheSameCall()
        {
            VsrgGameMode mode = Begin(Song());

            Press(mode, 0, 1010);
            Assert.That(output.Played, Is.EqualTo(new[] { (1, 0.25f) }), "heard before the key is let go or a frame passes");
            mode.HandleColumnRelease(0, Ticks(1030));
            Press(mode, 0, 1990);

            Assert.That(output.Ids, Is.EqualTo(new[] { 1, 2 }));
        }

        [Test]
        public void APressIsHeardAsTheNoteItsOffsetJudges()
        {
            // With 100 ms of offset a press at 1100 is judged at 1000, and one at 1000 is early by the offset.
            VsrgGameMode mode = Begin(Song(), audioOffsetMs: 100);

            Press(mode, 0, 1100);

            Assert.That(output.Ids, Is.EqualTo(new[] { 1 }));
            Assert.That(mode.GetCurrentSummary()!.Marvelous, Is.EqualTo(1));
        }

        [Test]
        public void ASoundThatStandsTwiceAtOneMomentPlaysOnce()
        {
            VsrgGameMode mode = Begin(Song());

            Press(mode, 0, 1000);
            Press(mode, 1, 1012);

            Assert.That(output.Ids, Is.EqualTo(new[] { 1 }));
            Assert.That(mode.GetCurrentSummary()!.Marvelous, Is.EqualTo(2));
        }

        // The miss window is 180 ms, so twice of it is 360 ms.
        [TestCase(500.0, new int[0], TestName = "AnEmptyPressBeforeAnyNoteIsNearIsSilent")]
        [TestCase(1640.0, new[] { 2 }, TestName = "AnEmptyPressPlaysTheNextNoteWithinTwiceTheMissWindow")]
        [TestCase(1600.0, new[] { 1 }, TestName = "AnEmptyPressFurtherAheadPlaysTheNoteThatPassed")]
        [TestCase(20_000.0, new[] { 3 }, TestName = "AnEmptyPressAfterTheLastNotePlaysIt")]
        public void AnEmptyPress(double at, int[] expected)
        {
            VsrgGameMode mode = Begin(Song());

            Tap(mode, 0, at);

            Assert.That(output.Ids, Is.EqualTo(expected));
        }

        [Test]
        public void AnEmptyPressAfterAnEarlyHitPlaysTheHitNoteAgainNotTheOneAfterIt()
        {
            VsrgGameMode mode = Begin(Song());

            Tap(mode, 0, 1900);
            Tap(mode, 0, 1960);

            Assert.That(output.Ids, Is.EqualTo(new[] { 2, 2 }), "the next note of the lane is far off");
        }

        [Test]
        public void TwoEmptyPressesAtOneMomentPlayItsSoundOnce()
        {
            VsrgGameMode mode = Begin(Song());

            Press(mode, 0, 700);
            Press(mode, 1, 702);

            Assert.That(output.Ids, Is.EqualTo(new[] { 1 }));
        }

        [Test]
        public void ANoteWithoutASoundIsSilent()
        {
            VsrgGameMode mode = Begin(Song());

            Tap(mode, 2, 7700);
            Tap(mode, 2, 8000);

            Assert.That(output.Played, Is.Empty);
        }

        [Test]
        public void ASoundTheMusicAlreadyPlaysAtThatMomentIsNotAddedByTheHit()
        {
            VsrgGameMode mode = Begin(Song());

            Tap(mode, 3, 8700);
            Tap(mode, 3, 9000);

            Assert.That(output.Ids, Is.EqualTo(new[] { 7 }), "the empty press before the moment is heard, the hit is not");
        }

        [Test]
        public void MissesReleasesAndPassingTimeAreSilent()
        {
            VsrgGameMode mode = Begin(Song());

            for (double t = 0; t < 2500; t += 10) mode.Update(t, 10);
            Assert.That(output.Played, Is.Empty, "both notes were missed");

            mode.HandleColumnRelease(0, Ticks(2500));
            mode.HandleColumnRelease(1, Ticks(2500));
            Assert.That(output.Played, Is.Empty);
        }

        [Test]
        public void AHoldEndWithItsOwnSoundIsHeardWhenTheHoldIsKept(
            [Values(OrtrReplay.RulesetVsrgContinuous, OrtrReplay.RulesetVsrgTimedOd, OrtrReplay.RulesetRhythmJudgeLanes)] ulong ruleset)
        {
            VsrgGameMode mode = Begin(Song(), ruleset);

            Press(mode, 1, 3000);
            mode.Update(3500, 16);
            Assert.That(output.Ids, Is.EqualTo(new[] { 4 }), "holding makes no sound");

            // Without release judgments the hold is kept once its end passes, with them once it is let go there.
            if (ruleset == OrtrReplay.RulesetVsrgContinuous) mode.Update(4001, 16);
            else mode.HandleColumnRelease(1, Ticks(4000));

            Assert.That(output.Played, Is.EqualTo(new[] { (4, 1f), (5, 0.5f) }));
            mode.HandleColumnRelease(1, Ticks(4010));
            mode.Update(4500, 16);
            Assert.That(output.Ids, Is.EqualTo(new[] { 4, 5 }), "once");
        }

        [Test]
        public void AHoldLetGoNearItsEndSoundsItsEndAtTheRelease()
        {
            VsrgGameMode mode = Begin(Song());

            Press(mode, 1, 3000);
            mode.HandleColumnRelease(1, Ticks(3900));

            Assert.That(output.Ids, Is.EqualTo(new[] { 4, 5 }));
        }

        [Test]
        public void ADroppedHoldHasNoEndSoundAndTakingItUpAgainIsSilent(
            [Values(OrtrReplay.RulesetVsrgContinuous, OrtrReplay.RulesetVsrgTimedOd, OrtrReplay.RulesetRhythmJudgeLanes)] ulong ruleset)
        {
            VsrgGameMode mode = Begin(Song(), ruleset);

            Press(mode, 1, 3000);
            mode.HandleColumnRelease(1, Ticks(3300));
            Press(mode, 1, 3400);
            mode.HandleColumnRelease(1, Ticks(4000));
            mode.Update(4500, 16);

            Assert.That(output.Ids, Is.EqualTo(new[] { 4 }));
        }

        [Test]
        public void AHoldTakenUpAfterAPauseIsSilent()
        {
            VsrgGameMode mode = Begin(Song());

            Press(mode, 1, 3000);
            mode.Pause(Ticks(3300), 3300, 1000);
            mode.HandleColumnRelease(1, Ticks(3300));
            mode.Resume(2000);
            Press(mode, 1, 3350);

            Assert.That(output.Ids, Is.EqualTo(new[] { 4 }));
        }

        [Test]
        public void AHoldEndingInItsStartSoundHasNoEndSound()
        {
            VsrgGameMode mode = Begin(Song());

            Press(mode, 1, 6000);
            mode.Update(7001, 16);
            mode.HandleColumnRelease(1, Ticks(7005));

            Assert.That(output.Ids, Is.EqualTo(new[] { 6 }));
        }

        [Test]
        public void KeysReleasedForThePlayerEndNoHoldWithASound()
        {
            VsrgGameMode mode = Begin(Song());

            mode.HandleKeyDown(mode.KeybindMap!.GetBinding(1).PrimaryKey, false, Ticks(3000), 3000);
            mode.HandleReleaseAll(Ticks(3950), 3950, 3950);
            mode.Update(4100, 16);

            Assert.That(output.Ids, Is.EqualTo(new[] { 4 }));
        }

        [Test]
        public void AutoplayAndAWatchedReplayTakeNoSoundFromTheirPresses()
        {
            var song = Song();
            var recorder = new ReplayRecorder();
            VsrgGameMode live = Begin(song, recorder: recorder);
            Tap(live, 0, 1000);
            Press(live, 1, 3000);
            live.HandleColumnRelease(1, Ticks(4000));
            OrtrReplay replay = live.Finish(12_000, 12_000)!;
            output.Played.Clear();

            VsrgGameMode autoplay = Begin(song, autoplay: true);
            for (double t = 0; t < 10_000; t += 8) autoplay.Update(t, 8);
            autoplay.Finish(10_000, 10_000);
            VsrgGameMode watched = Begin(song, replay: new ReplayPlayer(replay));
            for (double t = 0; t < 10_000; t += 8) watched.Update(t, 8);
            Press(watched, 0, 500);
            watched.Finish(10_000, 10_000);

            Assert.That(output.Played, Is.Empty);
            Assert.That(samples.Count("hitsound"), Is.Zero, "and no hit sound of the skin either");
        }

        [Test]
        public void TheSkinsHitSoundStaysSilentOnlyForAChartThatPlaysItsOwnSounds()
        {
            var song = Song();
            VsrgGameMode mode = Begin(song);
            Tap(mode, 0, 1000);
            Press(mode, 1, 3000);
            mode.HandleColumnRelease(1, Ticks(4000));
            Assert.That(samples.Count("hitsound"), Is.Zero, "neither for the presses nor for the release");

            song.Chart.PlaysNoMusic = false;
            output.Played.Clear();
            VsrgGameMode withMusic = Begin(song);
            Tap(withMusic, 0, 1000);

            Assert.That(samples.Count("hitsound"), Is.EqualTo(1));
            Assert.That(output.Played, Is.Empty, "a chart with a music file plays no note sounds yet");
        }

        private static (BeatmapSet Set, BeatmapDifficulty Chart) Random(int seed, List<(double Ms, bool Press, byte Column)> inputs)
        {
            var random = new Random(seed);
            var notes = new List<HitNote>();
            var free = new double[4];
            double time = 500;
            for (int i = 0; i < 200; i++)
            {
                time += random.Next(20, 250);
                byte column = (byte)random.Next(4);
                double start = Math.Max(time, free[column] + 40);
                int kind = random.Next(10);
                double end = kind is >= 5 and < 8 ? start + random.Next(100, 900) : start;
                free[column] = end;
                var sound = new NoteSound(1 + random.Next(9), 1f, random.Next(10), 1f);
                notes.Add(Note(column, start, end, kind < 5 ? "tap" : kind < 8 ? "hold" : "mine", kind == 9 ? null : sound));

                if (random.Next(6) == 0) continue;
                double press = start + random.Next(-200, 200);
                double release = end > start ? end + random.Next(-300, 200) : press + random.Next(10, 80);
                inputs.Add((press, true, column));
                inputs.Add((Math.Max(release, press + 5), false, column));
            }
            for (int i = 0; i < 40; i++)
            {
                double at = random.Next((int)time);
                byte column = (byte)random.Next(4);
                inputs.Add((at, true, column));
                inputs.Add((at + 30, false, column));
            }
            return Charted(notes);
        }

        [Test]
        public void JudgmentsAndTheReplayAreTheSameWithAndWithoutSounds(
            [Values(OrtrReplay.RulesetVsrgContinuous, OrtrReplay.RulesetVsrgTimedOd, OrtrReplay.RulesetRhythmJudgeLanes)] ulong ruleset,
            [Range(1, 5)] int seed)
        {
            var inputs = new List<(double Ms, bool Press, byte Column)>();
            var song = Random(seed, inputs);
            var ordered = inputs.OrderBy(i => i.Ms).ToList();

            (VsrgJudgeSummary Summary, OrtrReplay Replay) Play(bool sounds)
            {
                song.Chart.PlaysNoMusic = sounds;
                var recorder = new ReplayRecorder();
                VsrgGameMode mode = Begin(song, ruleset, recorder: recorder);
                double frame = 0;
                foreach (var (ms, press, column) in ordered)
                {
                    for (; frame < ms; frame += 16) mode.Update(frame, 16);
                    if (press) mode.HandleColumnPress(column, Ticks(ms));
                    else mode.HandleColumnRelease(column, Ticks(ms));
                }
                OrtrReplay replay = mode.Finish(100_000, 100_000)!;
                return (mode.GetCurrentSummary()!, replay);
            }

            var with = Play(sounds: true);
            int played = output.Played.Count;
            var without = Play(sounds: false);

            Assert.That(played, Is.GreaterThan(50), "the sounds were played");
            Assert.That(output.Played, Has.Count.EqualTo(played), "and none without them");
            Assert.That(with.Summary.Events, Is.EqualTo(without.Summary.Events));
            Assert.That(
                (with.Summary.Score, with.Summary.AccuracyE5, with.Summary.MaxCombo, with.Summary.Miss, with.Summary.HoldDrops),
                Is.EqualTo((without.Summary.Score, without.Summary.AccuracyE5, without.Summary.MaxCombo, without.Summary.Miss, without.Summary.HoldDrops)));
            Assert.That(with.Replay.Events, Is.EqualTo(without.Replay.Events));
        }

        // A session that answers without allocating, so that what is measured is the choice of the sound alone.
        private sealed class IdleSession : IVsrgJudgeSession
        {
            public VsrgPress Press(byte column, long chartTicks) => VsrgPress.Nothing;
            public void Release(byte column, long chartTicks) { }
            public void AdvanceTo(long chartTicks) { }
            public void Pause(long chartTicks) { }
            public void Resume(long chartTicks) { }
            public VsrgJudgeSummary Finish() => throw new NotSupportedException();
            public VsrgJudgeSummary GetCurrentSummary() => throw new NotSupportedException();
            public VsrgHoldVisualState GetHoldState(int noteIndex) => VsrgHoldVisualState.Completed;
            public bool EverythingJudged(long chartTicks) => false;
            public bool IsNoteJudged(int noteIndex) => false;
        }

        private sealed class CountingOutput : INoteSoundOutput
        {
            public int Count;

            public void Play(int soundId, float volume) => Count++;
        }

        [Test]
        public void ChoosingAndStartingASoundAllocatesNothing()
        {
            var inputs = new List<(double Ms, bool Press, byte Column)>();
            var song = Random(3, inputs);
            var session = new IdleSession();
            var counter = new CountingOutput();

            void Play(NoteSounds sounds)
            {
                for (int i = 0; i < song.Chart.Notes.Count; i++)
                {
                    HitNote note = song.Chart.Notes[i];
                    long ticks = note.StartTime.Ticks;
                    sounds.Press(note.Column, VsrgPress.Note(i), ticks, Ticks(180), session, counter);
                    sounds.Press(note.Column, VsrgPress.Nothing, ticks + 1, Ticks(180), session, counter);
                    sounds.Press(note.Column, VsrgPress.Other, ticks + 2, Ticks(180), session, counter);
                }
            }

            Play(new NoteSounds(song.Chart, 4, 1000));
            var measured = new NoteSounds(song.Chart, 4, 1000);
            counter.Count = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            Play(measured);
            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.That(after - before, Is.Zero);
            Assert.That(counter.Count, Is.GreaterThan(200));
        }
    }
}
