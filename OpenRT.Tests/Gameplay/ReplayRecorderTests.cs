using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Accounts;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;

namespace OpenRT.Tests.Gameplay
{
    [TestFixture]
    public class ReplayRecorderTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-replay-recorder-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        [Test]
        public void AChartReadFromAnRtmHasTheIdentityItHasAfterItsConversion()
        {
            string rtmPath = WriteRichRtmArchive(Path.Combine(root, "rich.rtm"), includeTimingPoints: true);
            string ortmPath = Path.Combine(root, "rich.ortm");

            var converted = OrtmConverter.ConvertRtmToOrtm(rtmPath, ortmPath);
            Assert.That(converted.Succeeded, Is.True, string.Join("; ", converted.Errors.Select(e => e.Message)));
            var ortmRead = OrtmPackage.Read(ortmPath);
            string expectedHash = ortmRead.Map.Charts[0].ChartHash!;
            Assert.That(NotesIdentity.IsValidHex(expectedHash), Is.True);

            var rtmSet = RtmParser.ReadArchive(rtmPath);
            Assert.That(rtmSet, Is.Not.Null);
            var rtmDiff = rtmSet!.Difficulties[0];
            Assert.That(rtmDiff.IsLoaded, Is.False);
            Assert.That(rtmDiff.ChartHash, Is.EqualTo(expectedHash), "a chart that is only listed has it too");

            Assert.That(RtmParser.LoadDifficulty(rtmDiff), Is.True);
            string? resolved = NotesIdentity.Resolve(rtmDiff);
            Assert.That(resolved, Is.EqualTo(expectedHash));
            Assert.That(rtmDiff.ChartHash, Is.EqualTo(expectedHash));

            // Subsequent calls return the cached hash without recomputing from notes.
            rtmDiff.Notes.Clear();
            rtmDiff.IsLoaded = false;
            Assert.That(NotesIdentity.Resolve(rtmDiff), Is.EqualTo(expectedHash));

            // Fallback timing point (meta.bpm + meta.offset without timingPoints array) also matches bit-for-bit.
            string fallbackRtm = WriteRichRtmArchive(Path.Combine(root, "fallback-tp.rtm"), includeTimingPoints: false);
            string fallbackOrtm = Path.Combine(root, "fallback-tp.ortm");
            var fallbackConverted = OrtmConverter.ConvertRtmToOrtm(fallbackRtm, fallbackOrtm);
            Assert.That(fallbackConverted.Succeeded, Is.True);
            string expectedFallbackHash = OrtmPackage.Read(fallbackOrtm).Map.Charts[0].ChartHash!;

            var fallbackSet = RtmParser.ReadArchive(fallbackRtm)!;
            var fallbackDiff = fallbackSet.Difficulties[0];
            Assert.That(RtmParser.LoadDifficulty(fallbackDiff), Is.True);
            Assert.That(NotesIdentity.Resolve(fallbackDiff), Is.EqualTo(expectedFallbackHash));
        }

        [Test]
        public void OffLayoutKeysAndUnloadedChartsHaveNoIdentity()
        {
            Assert.That(NotesIdentity.IsValidHex(null), Is.False);
            Assert.That(NotesIdentity.IsValidHex(""), Is.False);
            Assert.That(NotesIdentity.IsValidHex(new string('A', 64)), Is.False);
            Assert.That(NotesIdentity.IsValidHex(new string('g', 64)), Is.False);
            Assert.That(NotesIdentity.IsValidHex(new string('a', 63)), Is.False);
            Assert.That(NotesIdentity.IsValidHex(new string('a', 64)), Is.True);

            var unloaded = new BeatmapDifficulty { Name = "Unloaded", IsLoaded = false };
            Assert.That(NotesIdentity.Resolve(unloaded), Is.Null);

            var offLayout = new BeatmapDifficulty
            {
                Name = "OffLayout",
                IsLoaded = true,
                Notes = new List<HitNote>
                {
                    new() { Key = "A", StartTime = ChartTime.FromMilliseconds(1000), TypeString = "tap" },
                    new() { Key = "F1", StartTime = ChartTime.FromMilliseconds(2000), TypeString = "tap" }
                }
            };
            Assert.That(() => NotesIdentity.Resolve(offLayout), Throws.Nothing);
            Assert.That(NotesIdentity.Resolve(offLayout), Is.Null);
            Assert.That(offLayout.ChartHash, Is.EqualTo(""));

            var recorder = new ReplayRecorder();
            var scores = new ScoreProcessor();
            Assert.That(recorder.Start(null, offLayout, scores.TickWindows, 1.0, 0, 0, 0), Is.False);
            Assert.That(recorder.IsRecording, Is.False);
        }

        [TestCase(null, null, 1.25, 17, 11, -9, TestName = "LiveParity_OfficialOd_Rate125_NonZeroOffsets")]
        [TestCase(6, null, 1.25, 17, 11, -9, TestName = "LiveParity_J6_Rate125_NonZeroOffsets")]
        [TestCase(null, 8.5, 1.25, 17, 11, -9, TestName = "LiveParity_OdOverride85_Rate125_NonZeroOffsets")]
        [TestCase(null, 8.5, 0.75, -12, 5, 14, TestName = "LiveParity_OdOverride85_Rate075_NegativeAudioOffset")]
        public void SimulatedHumanPlayMatchesOrtrRejudgeBitForBit(
            int? judgeLevel,
            double? odOverride,
            double playbackRate,
            int audioOffsetMs,
            int visualOffsetMs,
            int releaseOffsetMs)
        {
            var (set, diff) = CreateMultiFeatureChart();
            var scores = new ScoreProcessor
            {
                OverallDifficulty = odOverride ?? diff.OverallDifficulty,
                MaxOverallDifficulty = odOverride.HasValue ? OdOverrideMod.Max : ScoreProcessor.ChartMaxOverallDifficulty,
                SpeedMultiplier = playbackRate,
                JudgeLevel = judgeLevel
            };

            int ratePermille = InputTiming.RateToPermille(playbackRate);
            long pressOffset = InputTiming.PressOffsetTicks(audioOffsetMs, ratePermille);
            long releaseOffsetTotal = InputTiming.ReleaseOffsetTotalTicks(audioOffsetMs, releaseOffsetMs, ratePermille);

            using var playfield = new PlayfieldDrawable(new SkinManager("TestSkins"), new RecordingSamplePlayer(), scores)
            {
                PlaybackRate = playbackRate,
                JudgementOffsetMs = InputTiming.TicksToMilliseconds(pressOffset),
                RenderOffsetMs = InputTiming.TicksToMilliseconds(InputTiming.PressOffsetTicks(audioOffsetMs + visualOffsetMs, ratePermille))
            };
            playfield.LoadDifficulty(diff);

            var activeMods = new List<string>();
            if (odOverride.HasValue)
                activeMods.Add(OdOverrideMod.Id);

            var recorder = new ReplayRecorder();
            DateTimeOffset playedAt = new DateTimeOffset(2026, 6, 15, 14, 30, 0, TimeSpan.Zero);
            bool started = recorder.Start(
                set,
                diff,
                scores.TickWindows,
                playbackRate,
                audioOffsetMs,
                visualOffsetMs,
                releaseOffsetMs,
                activeModIds: activeMods,
                odOverride: odOverride,
                profileId: "0123456789abcdef0123456789abcdef",
                storyboardVisualsEnabled: true,
                isAutoplay: false,
                playedAtUtc: playedAt,
                gameVersion: "0.9.0-test");
            Assert.That(started, Is.True);
            Assert.That(recorder.IsRecording, Is.True);
            Assert.That(recorder.ActiveChartHash, Is.EqualTo(diff.ChartHash));

            void Press(string key, long rawTicks)
            {
                double judgedMs = InputTiming.TicksToMilliseconds(InputTiming.JudgedPressTicks(rawTicks, pressOffset));
                playfield.HandleKeyDown(key, judgedMs);
                recorder.RecordKeyDown(key, rawTicks);
            }

            void Release(string key, long rawTicks)
            {
                double judgedMs = InputTiming.TicksToMilliseconds(InputTiming.JudgedPressTicks(rawTicks, pressOffset));
                double releaseMs = InputTiming.TicksToMilliseconds(InputTiming.JudgedReleaseTicks(rawTicks, releaseOffsetTotal));
                playfield.HandleKeyUp(key, judgedMs, releaseMs);
                recorder.RecordKeyUp(key, rawTicks);
            }

            void TypeChar(char ch, long rawTicks)
            {
                double judgedMs = InputTiming.TicksToMilliseconds(InputTiming.JudgedPressTicks(rawTicks, pressOffset));
                playfield.HandleText(ch, judgedMs);
                recorder.RecordTypingChar(rawTicks, ch);
            }

            void Backspace(long rawTicks)
            {
                double judgedMs = InputTiming.TicksToMilliseconds(InputTiming.JudgedPressTicks(rawTicks, pressOffset));
                playfield.HandleBackspace(judgedMs);
                recorder.RecordTypingBackspace(rawTicks);
            }

            void ToggleFree(long rawTicks)
            {
                double judgedMs = InputTiming.TicksToMilliseconds(InputTiming.JudgedPressTicks(rawTicks, pressOffset));
                Assert.That(playfield.ToggleFreeTyping(judgedMs), Is.True);
                recorder.RecordFreeTypingToggle(rawTicks);
            }

            // Pick raw ticks spaced so judged times hit near note times even with +/- audio/release offsets.
            long BaseRaw(long targetJudgedMs) => targetJudgedMs * InputTiming.TicksPerMillisecond + pressOffset;

            Press("A", BaseRaw(1008));
            Release("A", BaseRaw(1060));

            // Hold D (1500..3000) and Hold F (1600..3200): pause mid-hold at 2000, release D during pause, resume,
            // re-press D, early-release F at 2250 (hold miss), then hold D cleanly to tail.
            Press("D", BaseRaw(1504));
            Press("F", BaseRaw(1612));
            long pauseRaw = BaseRaw(2000);
            recorder.BeginPause(pauseRaw, wallClockMs: 5000.0);
            playfield.PauseHolds(InputTiming.TicksToMilliseconds(InputTiming.JudgedPressTicks(pauseRaw, pressOffset)));
            Release("D", pauseRaw);
            recorder.EndPause(wallClockMs: 6350.0);
            playfield.ResumeHolds();
            Press("D", BaseRaw(2040));
            Release("F", BaseRaw(2250));
            Release("D", BaseRaw(2980) + (releaseOffsetTotal - pressOffset));

            // Typing section "ok" (3500..5500): type 'o', mistake 'x', backspace, 'k'.
            TypeChar('o', BaseRaw(3700));
            TypeChar('x', BaseRaw(3800));
            Backspace(BaseRaw(3900));
            TypeChar('k', BaseRaw(4050));

            // Free-typing toggle after quiet window (500ms * rate): suppresses tap K at 5200.
            long quietRaw = BaseRaw(4050) + InputTiming.FreeTypingQuietTicks(ratePermille) + 100_000;
            ToggleFree(quietRaw);
            Press("K", BaseRaw(5200));
            Release("K", BaseRaw(5260));
            ToggleFree(BaseRaw(5350));

            // Tap L (6000) hit slightly late; tap ; (7800) left unhit to expire on drain.
            Press("L", BaseRaw(6045));
            Release("L", BaseRaw(6110));

            playfield.MissUnjudged(InputTiming.TicksToMilliseconds(InputTiming.JudgedPressTicks(BaseRaw(8500), pressOffset)));

            var replay = recorder.Finish(scores);
            Assert.That(replay, Is.Not.Null);
            Assert.That(recorder.IsRecording, Is.False);
            Assert.That(replay!.Pauses, Has.Count.EqualTo(1));
            Assert.That(replay.Pauses[0].DurationMs, Is.EqualTo(1350UL));
            Assert.That(replay.AudioOffsetMs, Is.EqualTo(audioOffsetMs));
            Assert.That(replay.VisualOffsetMs, Is.EqualTo(visualOffsetMs));
            Assert.That(replay.ReleaseOffsetMs, Is.EqualTo(releaseOffsetMs));
            Assert.That(replay.RatePermille, Is.EqualTo((ulong)ratePermille));
            Assert.That(ReplayRecorder.ExtractOdOverride(replay.Mods), Is.EqualTo(odOverride));
            if (odOverride.HasValue)
                Assert.That(replay.Mods, Does.Contain(ReplayRecorder.FormatOdOverrideMod(odOverride.Value)));

            string ortrPath = Path.Combine(root, $"parity-{judgeLevel?.ToString() ?? "od"}-{odOverride?.ToString(CultureInfo.InvariantCulture) ?? "none"}-{ratePermille}.ortr");
            OrtrPackage.Write(ortrPath, replay);
            var read = OrtrPackage.Read(ortrPath);
            Assert.That(read.Warnings, Is.Empty);

            var rejudged = OrtrPackage.Rejudge(read.Replay, diff);
            Assert.That(rejudged.MatchesStoredResults, Is.True, rejudged.MismatchDetail);
            Assert.That(rejudged.MismatchDetail, Is.Null);
            Assert.That(rejudged.Summary.Score, Is.EqualTo(scores.Score));
            Assert.That(rejudged.Summary.AccuracyE5, Is.EqualTo(scores.AccuracyE5));
            Assert.That(rejudged.Summary.MaxCombo, Is.EqualTo(scores.MaxCombo));
            Assert.That(rejudged.Summary.Marvelous, Is.EqualTo(scores.CountMarvelous));
            Assert.That(rejudged.Summary.Perfect, Is.EqualTo(scores.CountPerfect));
            Assert.That(rejudged.Summary.Great, Is.EqualTo(scores.CountGreat));
            Assert.That(rejudged.Summary.Good, Is.EqualTo(scores.CountGood));
            Assert.That(rejudged.Summary.Bad, Is.EqualTo(scores.CountBad));
            Assert.That(rejudged.Summary.Miss, Is.EqualTo(scores.CountMiss));
            Assert.That(rejudged.Summary.Score, Is.GreaterThan(0));
            Assert.That(rejudged.Summary.Miss, Is.GreaterThanOrEqualTo(3));

            var eval = PlayEvaluator.EvaluateDetailed(read.Replay, "Replays/2026-06/test.ortr", read.ReplaySha256, 100, 100, set, diff);
            Assert.That(eval.Rejudged, Is.True);
            Assert.That(eval.MatchesStoredResults, Is.True, eval.MismatchDetail);
            Assert.That(eval.Record.JudgeLevel, Is.EqualTo(judgeLevel));
            Assert.That(eval.Record.OdOverride, Is.EqualTo(odOverride));
        }

        [Test]
        public void RecorderDeduplicatesKeysIgnoresStrayKeyUpReleasesAscendingAndClampsOutOfOrderTicks()
        {
            var (set, diff) = CreateMultiFeatureChart();
            var scores = new ScoreProcessor();
            var recorder = new ReplayRecorder();
            Assert.That(recorder.Start(set, diff, scores.TickWindows, 1.0, 0, 0, 0), Is.True);

            // Stray key-up and off-layout keys are ignored.
            recorder.RecordKeyUp("A", 500_000);
            recorder.RecordKeyDown("F1", 600_000);
            recorder.RecordKeyUp("F1", 700_000);
            Assert.That(recorder.EventCount, Is.EqualTo(0));

            // Press keys out of positional order (Space=40, Z=20, 1=30, A=10) with duplicate press and out-of-order raw ticks.
            recorder.RecordKeyDown("Space", 1_000_000);
            recorder.RecordKeyDown("Space", 1_100_000); // duplicate press ignored
            recorder.RecordKeyDown("Z", 900_000);       // out-of-order raw tick clamped to 1_000_000
            recorder.RecordKeyDown("1", 1_200_000);
            recorder.RecordKeyDown("A", 1_150_000);     // clamped to 1_200_000

            // ReleaseAll emits releases in strictly ascending positional key order (0..40) and clamps timestamp.
            recorder.RecordReleaseAll(1_100_000);       // clamped to 1_200_000
            recorder.RecordReleaseAll(1_500_000);       // no keys down -> no events

            // Typing out-of-order ticks clamp non-decreasing; lone surrogate ignored.
            recorder.RecordTypingChar(2_000_000, 'a');
            recorder.RecordTypingChar(2_100_000, '\uD800'); // lone surrogate ignored
            recorder.RecordTypingBackspace(1_800_000);      // clamped to 2_000_000
            recorder.RecordFreeTypingToggle(1_900_000);     // clamped to 2_000_000

            // Pause out-of-order ticks clamp non-decreasing; open pause closes on Finish.
            recorder.BeginPause(3_000_000, wallClockMs: 100.0);
            recorder.BeginPause(3_100_000, wallClockMs: 150.0); // nested pause ignored
            recorder.EndPause(wallClockMs: 350.0);
            recorder.BeginPause(2_500_000, wallClockMs: 400.0); // clamped to 3_000_000

            var replay = recorder.Finish(scores, endWallClockMs: 650.0)!;
            Assert.That(replay.Events, Has.Count.EqualTo(8));
            Assert.That(replay.Events.Take(4).Select(e => (e.TimeTicks, e.Key, e.Kind)).ToArray(), Is.EqualTo(new[]
            {
                (1_000_000L, FormatKeys.FromPlayfield("Space"), OrtrEventKind.Press),
                (1_000_000L, FormatKeys.FromPlayfield("Z"), OrtrEventKind.Press),
                (1_200_000L, FormatKeys.FromPlayfield("1"), OrtrEventKind.Press),
                (1_200_000L, FormatKeys.FromPlayfield("A"), OrtrEventKind.Press)
            }));

            var expectedReleaseKeys = new[]
            {
                FormatKeys.FromPlayfield("A"),
                FormatKeys.FromPlayfield("Z"),
                FormatKeys.FromPlayfield("1"),
                FormatKeys.FromPlayfield("Space")
            };
            Assert.That(expectedReleaseKeys, Is.Ordered.Ascending);
            Assert.That(replay.Events.Skip(4).Select(e => (e.TimeTicks, e.Key, e.Kind)).ToArray(), Is.EqualTo(
                expectedReleaseKeys.Select(k => (1_200_000L, k, OrtrEventKind.Release)).ToArray()));

            Assert.That(replay.Typing.Select(t => (t.TimeTicks, t.Kind, t.CharScalar)).ToArray(), Is.EqualTo(new[]
            {
                (2_000_000L, OrtrTypingKind.Char, (uint)'a'),
                (2_000_000L, OrtrTypingKind.Backspace, 0U),
                (2_000_000L, OrtrTypingKind.FreeToggle, 0U)
            }));

            Assert.That(replay.Pauses, Has.Count.EqualTo(2));
            Assert.That(replay.Pauses[0], Is.EqualTo(new OrtrPause(3_000_000, 250, 8, 8)));
            Assert.That(replay.Pauses[1], Is.EqualTo(new OrtrPause(3_000_000, 250, 8, 8)));
        }

        [Test]
        public void RecorderNormalizesProfileIdTracksStoryboardFlagAndDiscardsOnRetryQuitOrAutoplay()
        {
            var (set, diff) = CreateMultiFeatureChart();
            var scores = new ScoreProcessor();
            var recorder = new ReplayRecorder();

            // Blank or invalid profileId -> null; !set.HasStoryboard -> StoryboardVisuals omitted (null).
            set.HasStoryboard = false;
            Assert.That(recorder.Start(set, diff, scores.TickWindows, 1.0, 0, 0, 0, profileId: "   ", storyboardVisualsEnabled: true), Is.True);
            var noSbReplay = recorder.Finish(scores)!;
            Assert.That(noSbReplay.ProfileId, Is.Null);
            Assert.That(noSbReplay.StoryboardVisuals, Is.Null);

            // set.HasStoryboard == true -> records StoryboardVisuals (true and false), normalized ProfileId, and keeps trimmed player name out of .ortr.
            set.HasStoryboard = true;
            Assert.That(recorder.Start(set, diff, scores.TickWindows, 1.0, 0, 0, 0, profileId: "  0123456789ABCDEF0123456789ABCDEF  ", storyboardVisualsEnabled: false, playerName: "  Kira  "), Is.True);
            Assert.That(recorder.ActivePlayerName, Is.EqualTo("Kira"));
            var sbFalseReplay = recorder.Finish(scores)!;
            Assert.That(sbFalseReplay.ProfileId, Is.EqualTo("0123456789abcdef0123456789abcdef"));
            Assert.That(recorder.LastFinishedPlayerName, Is.EqualTo("Kira"));
            Assert.That(sbFalseReplay.StoryboardVisuals, Is.False);

            Assert.That(recorder.Start(set, diff, scores.TickWindows, 1.0, 0, 0, 0, profileId: "fedcba9876543210fedcba9876543210", storyboardVisualsEnabled: true), Is.True);
            var sbTrueReplay = recorder.Finish(scores)!;
            Assert.That(sbTrueReplay.StoryboardVisuals, Is.True);

            // Discard on retry / quit yields no replay.
            Assert.That(recorder.Start(set, diff, scores.TickWindows, 1.0, 0, 0, 0), Is.True);
            recorder.RecordKeyDown("A", 1_000_000);
            recorder.Discard();
            Assert.That(recorder.IsRecording, Is.False);
            Assert.That(recorder.EventCount, Is.EqualTo(0));
            Assert.That(recorder.Finish(scores), Is.Null);

            // Autoplay flag or "autoplay" mod id prevents recording and yields no replay.
            Assert.That(recorder.Start(set, diff, scores.TickWindows, 1.0, 0, 0, 0, isAutoplay: true), Is.False);
            Assert.That(recorder.IsRecording, Is.False);
            Assert.That(recorder.Finish(scores), Is.Null);

            Assert.That(recorder.Start(set, diff, scores.TickWindows, 1.0, 0, 0, 0, activeModIds: new[] { "autoplay" }), Is.False);
            Assert.That(recorder.IsRecording, Is.False);
            Assert.That(recorder.Finish(scores), Is.Null);
        }

        [Test]
        public void RecorderBoundedPropertyInvariantsProduceCanonicalWarningFreeReplays()
        {
            var (set, diff) = CreateMultiFeatureChart();
            var scores = new ScoreProcessor();
            string[] keys = { "1", "Q", "A", "Z", "D", "F", "J", "K", "Space", ";" };
            var rng = new Random(0x5EED4242);

            for (int run = 0; run < 50; run++)
            {
                var recorder = new ReplayRecorder();
                Assert.That(recorder.Start(set, diff, scores.TickWindows, 1.0, 0, 0, 0), Is.True);
                long rawCursor = 500_000;
                int ops = rng.Next(5, 35);
                for (int i = 0; i < ops; i++)
                {
                    rawCursor += rng.Next(-200_000, 600_000);
                    string k = keys[rng.Next(keys.Length)];
                    int action = rng.Next(6);
                    switch (action)
                    {
                        case 0: recorder.RecordKeyDown(k, rawCursor); break;
                        case 1: recorder.RecordKeyUp(k, rawCursor); break;
                        case 2: recorder.RecordReleaseAll(rawCursor); break;
                        case 3: recorder.RecordTypingChar(rawCursor, (char)('a' + rng.Next(26))); break;
                        case 4: recorder.RecordTypingBackspace(rawCursor); break;
                        case 5: recorder.RecordFreeTypingToggle(rawCursor); break;
                    }
                }

                var replay = recorder.Finish(scores)!;
                for (int i = 1; i < replay.Events.Count; i++)
                    Assert.That(replay.Events[i].TimeTicks, Is.GreaterThanOrEqualTo(replay.Events[i - 1].TimeTicks));
                for (int i = 1; i < replay.Typing.Count; i++)
                    Assert.That(replay.Typing[i].TimeTicks, Is.GreaterThanOrEqualTo(replay.Typing[i - 1].TimeTicks));

                using var ms = new MemoryStream();
                OrtrPackage.Write(ms, replay);
                ms.Position = 0;
                var read = OrtrPackage.Read(ms);
                Assert.That(read.Warnings, Is.Empty);
                Assert.That(read.Replay.Events, Is.EqualTo(replay.Events));
                Assert.That(read.Replay.Typing, Is.EqualTo(replay.Typing));
            }
        }

        [Test]
        public void SpeedModNamesAreNeverRecordedInOrtrMods()
        {
            var (set, diff) = CreateMultiFeatureChart();
            var scores = new ScoreProcessor { SpeedMultiplier = 1.15 };
            var recorder = new ReplayRecorder();

            bool started = recorder.Start(
                set,
                diff,
                scores.TickWindows,
                playbackRate: 1.15,
                audioOffsetMs: 0,
                visualOffsetMs: 0,
                releaseOffsetMs: 0,
                activeModIds: new[] { "double-time", "DT", "nightcore", "NC", "half-time", "HT", "daycore", "DC", "hidden" },
                odOverride: 8.5);

            Assert.That(started, Is.True);
            OrtrReplay replay = recorder.Finish(scores)!;
            Assert.That(replay.RatePermille, Is.EqualTo(1150UL));
            Assert.That(replay.Mods, Is.EqualTo(new[] { "hidden", "od-override=8.5" }));
        }

        private static (BeatmapSet Set, BeatmapDifficulty Diff) CreateMultiFeatureChart()
        {
            var set = new BeatmapSet
            {
                SetKey = "ms-recorder-parity",
                Meta = new BeatmapMeta
                {
                    MapsetId = "ms-recorder-parity",
                    SongName = "Parity Signal",
                    ArtistName = "Synthetic Ensemble",
                    Mapper = "Test Charter",
                    Bpm = 150.0,
                    AudioFile = "audio.mp3"
                },
                TimingPoints = new List<TimingPoint>
                {
                    new() { TimeSeconds = 0.0, Time = TimeSpan.Zero, Bpm = 150.0, TimeSignature = new[] { 4, 4 } }
                }
            };

            var diff = new BeatmapDifficulty
            {
                ParentSet = set,
                DiffId = "diff-parity-01",
                Name = "Expert",
                OverallDifficulty = 6.5,
                IsLoaded = true,
                TimingPoints = new List<TimingPoint>(set.TimingPoints),
                Notes = new List<HitNote>
                {
                    new() { Key = "A", StartTime = ChartTime.FromMilliseconds(1000), TypeString = "tap" },
                    new() { Key = "D", StartTime = ChartTime.FromMilliseconds(1500), EndTime = ChartTime.FromMilliseconds(3000), TypeString = "hold" },
                    new() { Key = "F", StartTime = ChartTime.FromMilliseconds(1600), EndTime = ChartTime.FromMilliseconds(3200), TypeString = "hold" },
                    new() { Key = "K", StartTime = ChartTime.FromMilliseconds(5200), TypeString = "tap" },
                    new() { Key = "L", StartTime = ChartTime.FromMilliseconds(6000), TypeString = "tap" },
                    new() { Key = ";", StartTime = ChartTime.FromMilliseconds(7800), TypeString = "tap" }
                },
                TypingSections = new List<TypingSection>
                {
                    new() { StartTime = ChartTime.FromMilliseconds(3500), EndTime = ChartTime.FromMilliseconds(5500), Text = "ok" }
                }
            };
            diff.Summarize();
            set.Difficulties.Add(diff);
            return (set, diff);
        }

        [Test]
        public async Task RecordedPlayStampsActiveDisplayNameOnSavedPlayWhileOmittingPlayerFromOrtr()
        {
            var (set, diff) = CreateMultiFeatureChart();
            var scores = new ScoreProcessor();

            string dbDir = Path.Combine(root, "play-names-db");
            Directory.CreateDirectory(dbDir);
            using var db = OpenRtDatabase.Open(dbDir);
            var playStore = new PlayStore(db);

            async Task<PlayRecord> RecordAndSaveAsync(AccountState? accountState, string localName, DateTimeOffset playedAt)
            {
                string recordedName = PlayerDisplayIdentity.ResolveRecordedName(accountState, localName);
                var recorder = new ReplayRecorder();
                Assert.That(recorder.Start(set, diff, scores.TickWindows, 1.0, 0, 0, 0,
                    playerName: recordedName, playedAtUtc: playedAt), Is.True);
                Assert.That(recorder.ActivePlayerName, Is.EqualTo(string.IsNullOrEmpty(recordedName) ? null : recordedName));

                OrtrReplay replay = recorder.Finish(scores)!;
                Assert.That(recorder.ActivePlayerName, Is.Null);
                Assert.That(recorder.LastFinishedPlayerName, Is.EqualTo(string.IsNullOrEmpty(recordedName) ? null : recordedName));

                byte[] cbor = OrtrPackage.EncodeReplayCbor(replay);
                if (!string.IsNullOrEmpty(recordedName))
                    Assert.That(Encoding.UTF8.GetString(cbor), Does.Not.Contain(recordedName), "replay CBOR never embeds player name");

                var saved = await PlaySaver.SaveAsync(
                    dbDir,
                    playStore,
                    new FinishedPlay(replay, set, diff, null, Task.FromResult<R7Judgement?>(null), PlayerName: recorder.LastFinishedPlayerName),
                    _ => { });
                Assert.That(saved.Outcome, Is.EqualTo(PlaySaveOutcome.Saved));
                return playStore.GetByReplayPath(saved.ScorePath!)!;
            }

            var signedInPlay = await RecordAndSaveAsync(new AccountState.SignedIn("Nova"), "Practice", new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
            var signedOutNamedPlay = await RecordAndSaveAsync(new AccountState.SignedOut(SignOutCause.ByPlayer), "Practice", new DateTimeOffset(2026, 12, 20, 10, 1, 0, TimeSpan.Zero));
            var signedOutBlankPlay = await RecordAndSaveAsync(null, "   ", new DateTimeOffset(2026, 12, 20, 10, 2, 0, TimeSpan.Zero));

            Assert.Multiple(() =>
            {
                Assert.That(signedInPlay.Player, Is.EqualTo("Nova"));
                Assert.That(signedOutNamedPlay.Player, Is.EqualTo("Practice"));
                Assert.That(signedOutBlankPlay.Player, Is.Null);
            });
        }

        private static string WriteRichRtmArchive(string path, bool includeTimingPoints)
        {
            string exactThird = (1.0 / 3.0).ToString("R", CultureInfo.InvariantCulture);
            string timingBlock = includeTimingPoints
                ? $$"""
                    "timingPoints": [
                      { "offset": 250.5, "time": 0.2505, "bpm": 142.5, "timeSignature": [4, 4] },
                      { "time": {{exactThird}}, "bpm": 180.0, "timeSignature": [3, 4] },
                      { "offset": 2500, "bpm": 128.0, "timeSignature": [5, 4] }
                    ],
                  """
                : "";

            string metaJson = $$"""
                {
                  "mapsetId": "ms-hash-test",
                  "songName": "Hash Parity Track",
                  "artistName": "Synthetic Artist",
                  "mapper": "Synthetic Mapper",
                  "bpm": 136.5,
                  "offset": 125.0,
                  "audioFile": "audio.mp3",
                  {{timingBlock}}
                  "difficulties": [
                    { "diffId": "diff-hash-01", "name": "Hard", "filename": "hard.rtm.json" }
                  ]
                }
                """;

            string diffJson = """
                {
                  "diffId": "diff-hash-01",
                  "name": "Hard",
                  "overallDifficulty": 7.25,
                  "notes": [
                    { "key": "a", "time": 1000, "type": "tap" },
                    { "key": "d", "startTime": 1500, "endTime": 2600, "type": "hold", "catchStart": true, "catchEnd": false },
                    { "key": "k", "time": 2800, "type": "catch" },
                    { "key": "space", "startTime": 3200, "duration": 450, "type": "hold", "catchEnd": true }
                  ],
                  "typingSections": [
                    { "text": "hello world", "startTime": 4000, "endTime": 5600 }
                  ]
                }
                """;

            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
            WriteZipEntry(zip, "meta.json", metaJson);
            WriteZipEntry(zip, "hard.rtm.json", diffJson);
            WriteZipEntry(zip, "audio.mp3", "synthetic-audio");
            return path;
        }

        private static void WriteZipEntry(ZipArchive zip, string name, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(content);
        }
    }
}
