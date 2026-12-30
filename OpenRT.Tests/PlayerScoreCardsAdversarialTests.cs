using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public sealed class PlayerScoreCardsAdversarialTests
    {
        private static readonly byte[] ValidPngBytes =
        {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
            0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52
        };

        private static readonly byte[] ValidJpegBytes =
        {
            0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01
        };

        private static readonly byte[] ValidWebpBytes =
        {
            (byte)'R', (byte)'I', (byte)'F', (byte)'F',
            0x18, 0x00, 0x00, 0x00,
            (byte)'W', (byte)'E', (byte)'B', (byte)'P',
            (byte)'V', (byte)'P', (byte)'8', (byte)' '
        };

        private string root = "";
        private HeadlessCanvas? sharedCanvas;

        static PlayerScoreCardsAdversarialTests()
        {
            if (!OperatingSystem.IsLinux()) return;
            try
            {
                var vkAsm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Vk")
                    ?? Assembly.Load("Vk");
                NativeLibrary.SetDllImportResolver(vkAsm, (name, _, _) =>
                    name == "libdl" && NativeLibrary.TryLoad("libdl.so.2", out var handle) ? handle : IntPtr.Zero);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or BadImageFormatException)
            {
            }
        }

        [OneTimeSetUp]
        public void OneTimeSetUp() => sharedCanvas = HeadlessCanvas.TryCreate();

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            sharedCanvas?.Dispose();
            sharedCanvas = null;
        }

        [SetUp]
        public void SetUp()
        {
            UiPainter.Audit = null;
            root = Path.Combine(Path.GetTempPath(), "openrt-psc-adv-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            UiPainter.Audit = null;
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private sealed class HeadlessCanvas : IDisposable
        {
            public GraphicsDevice Device { get; }
            public OffscreenTarget Target { get; }
            public VeldridRenderer Renderer { get; }
            public UiImageCache Images { get; }
            public UiSkin Skin { get; } = UiSkin.CreateDefault();
            public Func<PreviewChart, UiSkin> Theme { get; }

            private HeadlessCanvas(GraphicsDevice device)
            {
                Device = device;
                Target = Stage3UiAuditTests.HeadlessCanvas.ReducedTarget(device, 1920, 1080);
                Renderer = new VeldridRenderer(device, 1920, 1080, Target.Framebuffer.OutputDescription);
                Images = new UiImageCache(Renderer.TextureManager);
                Theme = _ => Skin;
            }

            public static HeadlessCanvas? TryCreate()
            {
                if (!HeadlessVulkanGuard.CanCreateDevice())
                    return null;
                try
                {
                    var device = GraphicsDevice.CreateVulkan(new GraphicsDeviceOptions
                    {
                        PreferStandardClipSpaceYDirection = true,
                        PreferDepthRangeZeroToOne = true
                    });
                    return new HeadlessCanvas(device);
                }
                catch (Exception ex) when (ex is VeldridException or DllNotFoundException or TypeInitializationException)
                {
                    return null;
                }
            }

            public void DrawFrame(Action<VeldridRenderer> draw)
            {
                Renderer.Begin(Target.Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
                draw(Renderer);
                Renderer.End(present: false);
            }

            public void Dispose()
            {
                Images.Dispose();
                Renderer.Dispose();
                Target.Dispose();
                Device.Dispose();
            }
        }

        private static string D(double v) =>
            double.IsNaN(v) ? "double.NaN"
            : double.IsPositiveInfinity(v) ? "double.PositiveInfinity"
            : double.IsNegativeInfinity(v) ? "double.NegativeInfinity"
            : v.ToString("R", CultureInfo.InvariantCulture);

        // ================================================================== Vector 1: TimingAccuracy & J4 Differential Parity

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void TimingAccuracy_ExtremeFloatTickAndRateBoundaries_ClampWithoutNaNOrOverflow()
        {
            double[] extremeErrors =
            {
                double.NaN, double.NegativeInfinity, double.PositiveInfinity,
                double.MinValue, -1e100, -1e-300, -0.0, 0.0, double.Epsilon,
                5.0, 65.0, 180.0, 5e306, 4e307, 5e307, double.MaxValue
            };
            double[] extremeScales =
            {
                double.NaN, double.NegativeInfinity, double.PositiveInfinity,
                double.MinValue, -1.0, 0.0, 1e-12, TimingAccuracy.MinTimingScale,
                0.20, 1.0, 30_000.0, 5e305, 1e306, 1e307, double.MaxValue
            };

            foreach (double err in extremeErrors)
            {
                foreach (double ts in extremeScales)
                {
                    double pts = TimingAccuracy.HitPoints(err, ts);
                    Assert.That(double.IsFinite(pts), Is.True, $"non-finite HitPoints({D(err)}, {D(ts)}) = {D(pts)}");
                    Assert.That(pts, Is.InRange(TimingAccuracy.MissPoints, TimingAccuracy.MaxPointsPerJudgment),
                        $"out-of-range HitPoints({D(err)}, {D(ts)}) = {D(pts)}");
                }
            }

            Assert.Multiple(() =>
            {
                Assert.That(double.IsNaN(TimingAccuracy.Erf(double.NaN)), Is.True);
                Assert.That(TimingAccuracy.Erf(double.PositiveInfinity), Is.EqualTo(1.0));
                Assert.That(TimingAccuracy.Erf(double.NegativeInfinity), Is.EqualTo(-1.0));
                Assert.That(TimingAccuracy.Erf(0.0), Is.EqualTo(0.0));
                Assert.That(TimingAccuracy.Erf(-0.0), Is.EqualTo(0.0));
                Assert.That(TimingAccuracy.HitPointsFromTicks(long.MinValue, 1, 1.0), Is.EqualTo(TimingAccuracy.MissPoints));
                Assert.That(TimingAccuracy.HitPointsFromTicks(long.MaxValue, 1, 1.0), Is.EqualTo(TimingAccuracy.MissPoints));
                Assert.That(TimingAccuracy.HitPointsFromTicks(0L, int.MaxValue, 1.0), Is.EqualTo(TimingAccuracy.MaxPointsPerJudgment));
                Assert.That(TimingAccuracy.HitPointsFromTicks(long.MaxValue, int.MaxValue, 1.0), Is.EqualTo(TimingAccuracy.MissPoints));
                Assert.That(TimingAccuracy.PercentFromPoints(0.0, 0L), Is.EqualTo(100.0));
                Assert.That(TimingAccuracy.PercentFromPoints(-55.0, -5L), Is.EqualTo(100.0));
                Assert.That(TimingAccuracy.AccuracyE5FromPoints(0.0, 0L), Is.EqualTo(TimingAccuracy.MaxAccuracyE5));
                Assert.That(TimingAccuracy.AccuracyE5FromPoints(-5.5 * 500, 500L), Is.EqualTo(0L));
                Assert.That(TimingAccuracy.AccuracyE5FromPoints(double.NaN, 10L), Is.EqualTo(0L));
                Assert.That(TimingAccuracy.AccuracyE5FromPoints(double.NegativeInfinity, 10L), Is.EqualTo(0L));
                Assert.That(TimingAccuracy.AccuracyE5FromPoints(double.PositiveInfinity, 10L), Is.EqualTo(0L));
                Assert.That(TimingAccuracy.AccuracyE5FromPoints(double.MaxValue, 1L), Is.EqualTo(TimingAccuracy.MaxAccuracyE5));
            });

            var zeroWindows = new TickJudgeWindows(0, 0, 0, 0, 0, 0);
            var maxWindows = new TickJudgeWindows(long.MaxValue, long.MaxValue, long.MaxValue, long.MaxValue, long.MaxValue, long.MaxValue);
            Assert.That(TimingAccuracy.ScaleOf(zeroWindows, 1), Is.EqualTo(TimingAccuracy.MinTimingScale));
            Assert.That(TimingAccuracy.ScaleOf(zeroWindows, int.MaxValue), Is.EqualTo(TimingAccuracy.MinTimingScale));
            Assert.That(double.IsFinite(TimingAccuracy.ScaleOf(maxWindows, 1)), Is.True);
            Assert.That(TimingAccuracy.ScaleOf(maxWindows, int.MaxValue), Is.GreaterThanOrEqualTo(TimingAccuracy.MinTimingScale));

            foreach (int badRate in new[] { 0, -1, int.MinValue })
            {
                var scaleEx = Assert.Throws<ArgumentOutOfRangeException>(() => TimingAccuracy.ScaleOf(zeroWindows, badRate));
                Assert.That(scaleEx!.Message, Does.Contain("ERR_TIMING_ACCURACY_INVALID_RATE"));
                var tickEx = Assert.Throws<ArgumentOutOfRangeException>(() => TimingAccuracy.HitPointsFromTicks(0L, badRate, 1.0));
                Assert.That(tickEx!.Message, Does.Contain("ERR_TIMING_ACCURACY_INVALID_RATE"));
            }
        }

        private sealed record MonotonicityCase(double TimingScale, double ErrorAMs, double ErrorBMs)
        {
            public override string ToString() =>
                $"MonotonicityCase(TimingScale: {D(TimingScale)}, ErrorAMs: {D(ErrorAMs)}, ErrorBMs: {D(ErrorBMs)})";
        }

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void TimingAccuracy_HitPointsStrictMonotonicityAcrossScales_Property350Runs()
        {
            ColourPickerPropertyKit.ForAll(
                "TimingAccuracy.HitPoints is finite, bounded in [-5.5, 2.0], and non-increasing in error across all positive finite timingScales",
                91_1001,
                GenerateMonotonicityCase,
                tc =>
                {
                    double pa = TimingAccuracy.HitPoints(tc.ErrorAMs, tc.TimingScale);
                    double pb = TimingAccuracy.HitPoints(tc.ErrorBMs, tc.TimingScale);
                    if (!double.IsFinite(pa) || pa < TimingAccuracy.MissPoints || pa > TimingAccuracy.MaxPointsPerJudgment)
                        return new PropertyFailure("out-of-bounds HitPoints(a)", $"HitPoints({D(tc.ErrorAMs)}, {D(tc.TimingScale)}) = {D(pa)}");
                    if (!double.IsFinite(pb) || pb < TimingAccuracy.MissPoints || pb > TimingAccuracy.MaxPointsPerJudgment)
                        return new PropertyFailure("out-of-bounds HitPoints(b)", $"HitPoints({D(tc.ErrorBMs)}, {D(tc.TimingScale)}) = {D(pb)}");
                    if (pb > pa)
                        return new PropertyFailure("non-monotonic HitPoints", $"pa={D(pa)} < pb={D(pb)} for {tc}");
                    return null;
                },
                SimplerMonotonicityCases,
                cases: 350);
        }

        private static MonotonicityCase GenerateMonotonicityCase(Random rng)
        {
            double ts = rng.Next(6) switch
            {
                0 => TimingAccuracy.MinTimingScale,
                1 => JudgeLevels.ScaleOf(rng.Next(JudgeLevels.Min, JudgeLevels.Max + 1)),
                2 => 0.05 + rng.NextDouble() * 4.0,
                3 => 1.0 + rng.NextDouble() * 40_000.0,
                4 => Math.Pow(10.0, rng.NextDouble() * 307.5),
                _ => Math.Pow(10.0, -4.0 + rng.NextDouble() * 8.0)
            };

            double effectiveTs = Math.Max(TimingAccuracy.MinTimingScale, ts);
            double ridic = TimingAccuracy.RidicMs * effectiveTs;
            double zero = TimingAccuracy.ZeroMs * Math.Pow(effectiveTs, TimingAccuracy.JudgePow);
            double bad = Math.Min(double.MaxValue * 0.5, Math.Max(zero + 1.0, TimingAccuracy.J4BadMs * effectiveTs));

            double a = rng.Next(5) switch
            {
                0 => Math.Max(0.0, ridic * (0.98 + rng.NextDouble() * 0.04)),
                1 => Math.Max(0.0, zero * (0.98 + rng.NextDouble() * 0.04)),
                2 => Math.Max(0.0, bad * (0.50 + rng.NextDouble() * 0.55)),
                3 => rng.NextDouble() * 250.0,
                _ => Math.Min(double.MaxValue * 0.5, effectiveTs * rng.NextDouble() * 220.0)
            };
            double b = rng.Next(4) == 0
                ? Math.BitIncrement(a)
                : Math.Min(double.MaxValue, a + Math.Max(1e-9, a * rng.NextDouble() * 0.5 + rng.NextDouble() * 20.0));
            return new MonotonicityCase(ts, a, b);
        }

        private static IEnumerable<MonotonicityCase> SimplerMonotonicityCases(MonotonicityCase tc)
        {
            if (tc.TimingScale > 1.0)
            {
                yield return tc with { TimingScale = 1.0 };
                double halfTs = Math.Sqrt(tc.TimingScale);
                if (halfTs < tc.TimingScale) yield return tc with { TimingScale = halfTs };
            }
            if (tc.ErrorAMs > 0.0)
            {
                yield return new MonotonicityCase(tc.TimingScale, 0.0, tc.ErrorBMs);
                yield return new MonotonicityCase(tc.TimingScale, tc.ErrorAMs * 0.5, Math.Max(tc.ErrorAMs * 0.5, tc.ErrorBMs * 0.5));
            }
            if (tc.ErrorBMs > tc.ErrorAMs)
            {
                double mid = tc.ErrorAMs + (tc.ErrorBMs - tc.ErrorAMs) * 0.5;
                if (mid > tc.ErrorAMs && mid < tc.ErrorBMs)
                    yield return tc with { ErrorBMs = mid };
            }
        }

        private sealed record DifferentialNoteSpec(
            byte KeyIndex,
            bool IsHold,
            long HoldLengthTicks,
            bool Pressed,
            long PressOffsetTicks,
            long ReleaseDeltaTicks);

        private sealed record DifferentialCase(
            int RatePermille,
            int? JudgeLevel,
            double OverallDifficulty,
            int AudioOffsetMs,
            int ReleaseOffsetMs,
            DifferentialNoteSpec[] Notes,
            string TypingText,
            int TypedPrefixChars,
            bool InjectWrongAndBackspace)
        {
            public override string ToString() =>
                $"DifferentialCase(Rate:{RatePermille}, Judge:{JudgeLevel?.ToString() ?? "null"}, OD:{D(OverallDifficulty)}, " +
                $"AudioOff:{AudioOffsetMs}, RelOff:{ReleaseOffsetMs}, Notes:{Notes.Length}, Typing:\"{TypingText}\", Typed:{TypedPrefixChars}, Bs:{InjectWrongAndBackspace})";
        }

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void DifferentialParity_ScoreProcessorTickJudgeOrtrRejudgeAndPlayEvaluator_ZeroUlpProperty250Runs()
        {
            ColourPickerPropertyKit.ForAll(
                "ScoreProcessor, TickJudge, OrtrPackage.Rejudge, and PlayEvaluator match with 0-ULP parity across notes, holds, typing, rates, and offsets",
                91_1002,
                GenerateDifferentialCase,
                CheckDifferentialCase,
                SimplerDifferentialCases,
                cases: 250);
        }

        private static readonly string[] DiffKeyNames = { "Q", "W", "E", "R", "A", "S", "D", "F", "J", "K" };

        private static PropertyFailure? CheckDifferentialCase(DifferentialCase tc)
        {
            var sp = new ScoreProcessor
            {
                OverallDifficulty = tc.OverallDifficulty,
                SpeedMultiplier = tc.RatePermille / 1000.0,
                JudgeLevel = tc.JudgeLevel
            };
            var windows = sp.TickWindows;
            long pressOffset = InputTiming.PressOffsetTicks(tc.AudioOffsetMs, tc.RatePermille);
            long releaseOffsetTotal = InputTiming.ReleaseOffsetTotalTicks(tc.AudioOffsetMs, tc.ReleaseOffsetMs, tc.RatePermille);

            var diff = new BeatmapDifficulty
            {
                DiffId = "diff-parity",
                Name = "Parity",
                OverallDifficulty = tc.OverallDifficulty,
                IsLoaded = true
            };
            var ortmChart = new OrtmChart { Name = "Parity", OverallDifficulty = tc.OverallDifficulty, ChartHash = new string('d', 64) };
            var tickNotes = new TickJudgeNote[tc.Notes.Length];
            var rawKeyEvents = new List<(long RawTicks, int Seq, byte Key, bool IsRelease)>(tc.Notes.Length * 2);
            int seq = 0;

            for (int i = 0; i < tc.Notes.Length; i++)
            {
                var spec = tc.Notes[i];
                string keyName = DiffKeyNames[spec.KeyIndex % DiffKeyNames.Length];
                byte keyByte = FormatKeys.FromPlayfield(keyName);
                long startTicks = (1_000L + i * 2_500L) * InputTiming.TicksPerMillisecond;
                long holdLen = spec.IsHold ? spec.HoldLengthTicks : 0L;
                long endTicks = startTicks + holdLen;

                diff.Notes.Add(new HitNote
                {
                    Key = keyName,
                    StartTime = TimeSpan.FromTicks(startTicks),
                    EndTime = TimeSpan.FromTicks(endTicks),
                    TypeString = spec.IsHold ? "hold" : "tap"
                });
                ortmChart.Notes.Add(new OrtmNote(
                    startTicks,
                    keyByte,
                    spec.IsHold ? OrtmNoteKind.Hold : OrtmNoteKind.Tap,
                    holdLen));
                tickNotes[i] = new TickJudgeNote(startTicks, endTicks, keyByte, spec.IsHold);

                if (spec.Pressed)
                {
                    long pressJudged = startTicks + spec.PressOffsetTicks;
                    long pressRaw = pressJudged + pressOffset;
                    long releaseJudged = spec.IsHold
                        ? Math.Max(pressJudged + 10_000L, endTicks + spec.ReleaseDeltaTicks)
                        : pressJudged + 200_000L;
                    long releaseRaw = Math.Max(pressRaw + 1_000L, releaseJudged + releaseOffsetTotal);
                    rawKeyEvents.Add((pressRaw, seq++, keyByte, false));
                    rawKeyEvents.Add((releaseRaw, seq++, keyByte, true));
                }
            }

            long typingStartTicks = (1_000L + tc.Notes.Length * 2_500L + 1_000L) * InputTiming.TicksPerMillisecond;
            long typingLenTicks = 1_500L * InputTiming.TicksPerMillisecond;
            long typingEndTicks = typingStartTicks + typingLenTicks;
            var typingMarker = new TypingSection
            {
                StartTime = TimeSpan.FromTicks(typingStartTicks),
                EndTime = TimeSpan.FromTicks(typingEndTicks),
                Text = tc.TypingText
            };

            TickJudgeTypingSection[] tickSections;
            if (tc.TypingText.Length > 0)
            {
                diff.TypingSections.Add(typingMarker);
                ortmChart.TypingSections.Add(new OrtmTypingSection(typingStartTicks, typingLenTicks, tc.TypingText));
                tickSections = new[] { new TickJudgeTypingSection(typingStartTicks, typingEndTicks, tc.TypingText) };
            }
            else
            {
                tickSections = Array.Empty<TickJudgeTypingSection>();
            }
            diff.Summarize();

            rawKeyEvents.Sort((a, b) =>
            {
                int cmp = a.RawTicks.CompareTo(b.RawTicks);
                return cmp != 0 ? cmp : a.Seq.CompareTo(b.Seq);
            });
            var keyEvents = new TickJudgeKeyEvent[rawKeyEvents.Count];
            var ortrEvents = new List<OrtrEvent>(rawKeyEvents.Count);
            for (int i = 0; i < rawKeyEvents.Count; i++)
            {
                var ev = rawKeyEvents[i];
                keyEvents[i] = new TickJudgeKeyEvent(ev.RawTicks, ev.Key, ev.IsRelease);
                ortrEvents.Add(new OrtrEvent(ev.RawTicks, ev.Key, ev.IsRelease ? OrtrEventKind.Release : OrtrEventKind.Press));
            }

            var typingEventsList = new List<TickJudgeTypingEvent>();
            var ortrTypingList = new List<OrtrTypingInput>();
            string prepared = OpenRT.Gameplay.Typing.TypingText.Prepare(tc.TypingText);
            int toType = Math.Clamp(tc.TypedPrefixChars, 0, prepared.Length);
            long typeCursorJudged = typingStartTicks + 50_000L;
            for (int c = 0; c < toType; c++)
            {
                long raw = typeCursorJudged + pressOffset;
                typingEventsList.Add(new TickJudgeTypingEvent(raw, TickJudge.TypingKindChar, prepared[c]));
                ortrTypingList.Add(new OrtrTypingInput(raw, OrtrTypingKind.Char, prepared[c]));
                typeCursorJudged += 40_000L;
                if (c == 0 && tc.InjectWrongAndBackspace && toType > 1)
                {
                    int wrongScalar = prepared[1] == '~' ? '!' : '~';
                    long wrongRaw = typeCursorJudged + pressOffset;
                    typingEventsList.Add(new TickJudgeTypingEvent(wrongRaw, TickJudge.TypingKindChar, wrongScalar));
                    ortrTypingList.Add(new OrtrTypingInput(wrongRaw, OrtrTypingKind.Char, wrongScalar));
                    typeCursorJudged += 20_000L;
                    long bsRaw = typeCursorJudged + pressOffset;
                    typingEventsList.Add(new TickJudgeTypingEvent(bsRaw, TickJudge.TypingKindBackspace, 0));
                    ortrTypingList.Add(new OrtrTypingInput(bsRaw, OrtrTypingKind.Backspace, 0));
                    typeCursorJudged += 20_000L;
                }
            }

            var typingEvents = typingEventsList.ToArray();
            var liveJudge = new TickJudge(
                tickNotes,
                tickSections,
                windows,
                tc.RatePermille,
                onJudgment: j =>
                {
                    bool isTyping = j.Kind is TickJudgeJudgmentKind.TypingComplete or TickJudgeJudgmentKind.TypingTimeout;
                    sp.ApplyJudgment(
                        j.Result,
                        InputTiming.TicksToMilliseconds(j.ErrorTicks),
                        InputTiming.TicksToMilliseconds(j.JudgedAtTicks),
                        "Q",
                        note: isTyping ? typingMarker : null,
                        exactErrorTicks: isTyping ? null : j.ErrorTicks);
                });

            int ti = 0, ki = 0;
            while (ti < typingEvents.Length || ki < keyEvents.Length)
            {
                bool takeTyping = ti < typingEvents.Length && (ki >= keyEvents.Length || typingEvents[ti].RawTicks <= keyEvents[ki].RawTicks);
                if (takeTyping)
                {
                    var te = typingEvents[ti++];
                    long s = InputTiming.JudgedPressTicks(te.RawTicks, pressOffset);
                    if (te.Kind == TickJudge.TypingKindChar) liveJudge.ProcessTypingChar(s, te.Codepoint);
                    else liveJudge.ProcessTypingBackspace(s);
                }
                else
                {
                    var ke = keyEvents[ki++];
                    long s = InputTiming.JudgedPressTicks(ke.RawTicks, pressOffset);
                    if (ke.IsRelease) liveJudge.ProcessRelease(s, InputTiming.JudgedReleaseTicks(ke.RawTicks, releaseOffsetTotal), ke.Key);
                    else liveJudge.ProcessPress(s, ke.Key);
                }
            }
            liveJudge.DrainRemaining();
            var liveSummary = liveJudge.GetSummary();

            var rejudgeSummary = TickJudge.Rejudge(
                tickNotes, tickSections, windows, tc.RatePermille, tc.AudioOffsetMs, tc.ReleaseOffsetMs, keyEvents, typingEvents);

            var replay = new OrtrReplay
            {
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Enumerable.Repeat((byte)0xDD, NotesIdentity.DigestByteLength).ToArray(),
                ChartName = "Parity",
                ProfileId = "0123456789abcdef0123456789abcdef",
                PlayedAtUnixSeconds = 1_784_116_800UL,
                GameVersion = "0.1.0",
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                RatePermille = (ulong)tc.RatePermille,
                AudioOffsetMs = tc.AudioOffsetMs,
                ReleaseOffsetMs = tc.ReleaseOffsetMs,
                WindowsTicks = new[] { windows.Marvelous, windows.Perfect, windows.Great, windows.Good, windows.Bad, windows.Miss },
                ReleaseWindowsTicks = new[] { windows.Marvelous, windows.Perfect, windows.Great, windows.Good, windows.Bad, windows.Miss },
                Events = ortrEvents,
                Typing = ortrTypingList,
                Results = new OrtrResults
                {
                    Counts = new[]
                    {
                        (ulong)liveSummary.Marvelous, (ulong)liveSummary.Perfect, (ulong)liveSummary.Great,
                        (ulong)liveSummary.Good, (ulong)liveSummary.Bad, (ulong)liveSummary.Miss
                    },
                    Score = (ulong)liveSummary.Score,
                    Accuracy = (ulong)liveSummary.AccuracyE5,
                    MaxCombo = (ulong)liveSummary.MaxCombo
                }
            };

            var ortrDiff = OrtrPackage.Rejudge(replay, diff);
            var ortrChartRes = OrtrPackage.Rejudge(replay, ortmChart);
            var eval = PlayEvaluator.EvaluateDetailed(replay, "Replays/2026-08/parity.ortr", new string('c', 64), 512L, 1000L, set: null, difficulty: diff);
            var expectedR7 = TickJudge.Rejudge(
                tickNotes, tickSections, RhythmJudgeRules.PressWindows(R7Evaluator.Level, tc.RatePermille), tc.RatePermille,
                tc.AudioOffsetMs, tc.ReleaseOffsetMs, keyEvents, typingEvents,
                new RhythmJudgeTickRules(R7Evaluator.Level, RhythmJudgeRules.ReleaseWindows(R7Evaluator.Level, tc.RatePermille)));

            if (liveSummary != rejudgeSummary || liveSummary != ortrDiff.Summary || liveSummary != ortrChartRes.Summary)
                return new PropertyFailure("TickJudge/OrtrPackage summary mismatch", $"live={liveSummary}, rejudge={rejudgeSummary}, ortrDiff={ortrDiff.Summary}, ortrChart={ortrChartRes.Summary}");
            if (!ortrDiff.MatchesStoredResults || !ortrChartRes.MatchesStoredResults || !eval.MatchesStoredResults)
                return new PropertyFailure("MatchesStoredResults false", $"ortr={ortrDiff.MismatchDetail}, eval={eval.MismatchDetail}");
            if (sp.Score != liveSummary.Score || sp.AccuracyE5 != liveSummary.AccuracyE5 || sp.MaxCombo != liveSummary.MaxCombo)
                return new PropertyFailure("ScoreProcessor/TickJudge mismatch", $"sp=(Score:{sp.Score}, E5:{sp.AccuracyE5}, Combo:{sp.MaxCombo}) vs live={liveSummary}");
            if (BitConverter.DoubleToInt64Bits(sp.Accuracy) != BitConverter.DoubleToInt64Bits(liveJudge.Accuracy))
                return new PropertyFailure("ScoreProcessor/TickJudge Accuracy ULP drift", $"sp={D(sp.Accuracy)} vs judge={D(liveJudge.Accuracy)}");
            if (eval.Record.Score != liveSummary.Score || eval.Record.AccuracyE5 != liveSummary.AccuracyE5)
                return new PropertyFailure("PlayEvaluator played parity mismatch", $"eval=(Score:{eval.Record.Score}, E5:{eval.Record.AccuracyE5}) vs live={liveSummary}");
            if (BitConverter.DoubleToInt64Bits(eval.Record.Accuracy) != BitConverter.DoubleToInt64Bits(liveSummary.AccuracyE5 / 100_000.0))
                return new PropertyFailure("PlayEvaluator Accuracy ULP drift", $"eval={D(eval.Record.Accuracy)} vs expected={D(liveSummary.AccuracyE5 / 100_000.0)}");
            if (eval.Record.R7Score != expectedR7.Score || eval.Record.R7AccuracyE5 != expectedR7.AccuracyE5 || eval.Record.R7Miss != expectedR7.Miss)
                return new PropertyFailure("PlayEvaluator R7 parity mismatch", $"eval=(Score:{eval.Record.R7Score}, E5:{eval.Record.R7AccuracyE5}, Miss:{eval.Record.R7Miss}) vs expectedR7={expectedR7}");
            return null;
        }

        private static DifferentialCase GenerateDifferentialCase(Random rng)
        {
            int[] rates = { 500, 750, 1000, 1250, 1500, 2000 };
            int ratePermille = rng.Next(3) == 0 ? rates[rng.Next(rates.Length)] : rng.Next(500, 2001);
            int? judgeLevel = rng.Next(3) == 0 ? null : rng.Next(JudgeLevels.Min, JudgeLevels.Max + 1);
            double od = Math.Round(rng.NextDouble() * 10.0, 1);
            int audioOffset = rng.Next(-60, 61);
            int releaseOffset = rng.Next(-40, 41);

            int noteCount = rng.Next(0, 6);
            var notes = new DifferentialNoteSpec[noteCount];
            for (int i = 0; i < noteCount; i++)
            {
                bool isHold = rng.Next(3) == 0;
                long holdLen = isHold ? rng.Next(300, 751) * InputTiming.TicksPerMillisecond : 0L;
                bool pressed = rng.Next(5) != 0;
                long pressOff = rng.Next(6) switch
                {
                    0 => 0L,
                    1 => 225_000L,
                    2 => -450_000L,
                    3 => 1_800_000L,
                    _ => rng.Next(-1_900_000, 1_900_001)
                };
                long relDelta = rng.Next(3) == 0 ? -2_200_000L : rng.Next(-300_000, 200_001);
                notes[i] = new DifferentialNoteSpec((byte)rng.Next(DiffKeyNames.Length), isHold, holdLen, pressed, pressOff, relDelta);
            }

            string[] typingSamples = { "", "abcd", "pulse!", "é\0ok?", "123" };
            string typingText = typingSamples[rng.Next(typingSamples.Length)];
            int typedPrefix = typingText.Length == 0 ? 0 : rng.Next(0, typingText.Length + 1);
            return new DifferentialCase(ratePermille, judgeLevel, od, audioOffset, releaseOffset, notes, typingText, typedPrefix, rng.Next(2) == 1);
        }

        private static IEnumerable<DifferentialCase> SimplerDifferentialCases(DifferentialCase tc)
        {
            if (tc.TypingText.Length > 0)
                yield return tc with { TypingText = "", TypedPrefixChars = 0, InjectWrongAndBackspace = false };
            if (tc.InjectWrongAndBackspace)
                yield return tc with { InjectWrongAndBackspace = false };
            if (tc.AudioOffsetMs != 0 || tc.ReleaseOffsetMs != 0)
                yield return tc with { AudioOffsetMs = 0, ReleaseOffsetMs = 0 };
            if (tc.RatePermille != 1000)
                yield return tc with { RatePermille = 1000 };
            if (tc.Notes.Length > 1)
            {
                for (int i = 0; i < tc.Notes.Length; i++)
                    yield return tc with { Notes = tc.Notes.Where((_, idx) => idx != i).ToArray() };
            }
        }

        private sealed record PlaySortRowSpec(
            string Id,
            bool HasJ4,
            long PlayedAccE5,
            long J4AccE5,
            int PlayedMiss,
            int R7Miss,
            long PlayedScore,
            long R7Score,
            int SecondOffset);

        private sealed record PlaySortCohort(PlaySortRowSpec[] Rows, int Limit)
        {
            public override string ToString() => $"PlaySortCohort(Count:{Rows.Length}, Limit:{Limit})";
        }

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void PlayStore_GetTopPlaysForChart_UnconditionalJ4AccuracyOrdering_Property150Runs()
        {
            string dbDir = Path.Combine(root, "j4-sort-prop");
            using var db = OpenRtDatabase.Open(dbDir);
            var store = new PlayStore(db);
            int runId = 0;

            ColourPickerPropertyKit.ForAll(
                "PlayStore.GetTopPlaysForChart unconditionally orders by standardized J4 accuracy regardless of orderByR7 or combo Score disparities",
                91_1003,
                GeneratePlaySortCohort,
                cohort =>
                {
                    string chartHash = (++runId).ToString("x64", CultureInfo.InvariantCulture);
                    var baseTime = new DateTime(2026, 8, 1, 12, 0, 0, DateTimeKind.Utc);
                    var records = cohort.Rows.Select(s => new PlayRecord
                    {
                        ReplayPath = $"Replays/2026-08/{chartHash[..8]}-{s.Id}.ortr",
                        ReplaySha256 = chartHash,
                        ChartHash = chartHash,
                        PlayedAtUtc = baseTime.AddSeconds(s.SecondOffset).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                        Score = s.PlayedScore,
                        Accuracy = s.PlayedAccE5 / 100_000.0,
                        AccuracyE5 = s.PlayedAccE5,
                        Grade = PlayResult.GradeOf(s.PlayedAccE5 / 100_000.0, s.PlayedMiss),
                        Miss = s.PlayedMiss,
                        R7Score = s.HasJ4 ? s.R7Score : 0L,
                        R7Accuracy = s.HasJ4 ? s.J4AccE5 / 100_000.0 : 0.0,
                        R7AccuracyE5 = s.HasJ4 ? s.J4AccE5 : 0L,
                        R7Grade = s.HasJ4 ? PlayResult.GradeOf(s.J4AccE5 / 100_000.0, s.R7Miss) : "",
                        R7Miss = s.HasJ4 ? s.R7Miss : 0
                    }).ToArray();

                    store.UpsertBatchAsync(records).GetAwaiter().GetResult();
                    var topFalse = store.GetTopPlaysForChart(chartHash, cohort.Limit, orderByR7: false);
                    var topTrue = store.GetTopPlaysForChart(chartHash, cohort.Limit, orderByR7: true);
                    var expectedPaths = records
                        .OrderBy(r => r.R7Grade.Length == 0)
                        .ThenByDescending(r => r.R7Grade.Length > 0 ? r.R7AccuracyE5 : r.AccuracyE5)
                        .ThenBy(r => r.R7Grade.Length > 0 ? r.R7Miss : r.Miss)
                        .ThenByDescending(r => r.R7Grade.Length > 0 ? r.R7Score : r.Score)
                        .ThenByDescending(r => r.Score)
                        .ThenByDescending(r => r.PlayedAtUtc, StringComparer.Ordinal)
                        .Take(cohort.Limit)
                        .Select(r => r.ReplayPath)
                        .ToArray();

                    var actualFalse = topFalse.Select(r => r.ReplayPath).ToArray();
                    var actualTrue = topTrue.Select(r => r.ReplayPath).ToArray();
                    if (!actualFalse.SequenceEqual(actualTrue, StringComparer.Ordinal))
                        return new PropertyFailure("orderByR7 flag altered ordering", $"false=[{string.Join(", ", actualFalse)}] vs true=[{string.Join(", ", actualTrue)}]");
                    if (!actualFalse.SequenceEqual(expectedPaths, StringComparer.Ordinal))
                        return new PropertyFailure("standardized J4 ordering mismatch", $"actual=[{string.Join(", ", actualFalse)}] vs expected=[{string.Join(", ", expectedPaths)}]");
                    return null;
                },
                SimplerPlaySortCohorts,
                cases: 150);
        }

        private static PlaySortCohort GeneratePlaySortCohort(Random rng)
        {
            long[] bucketAcc = { 0L, 6_000_000L, 9_200_000L, 9_500_000L, 9_950_000L, 10_000_000L };
            int count = rng.Next(4, 12);
            var rows = new PlaySortRowSpec[count];
            for (int i = 0; i < count; i++)
            {
                bool hasJ4 = rng.Next(4) != 0;
                long playedAcc = rng.Next(2) == 0 ? bucketAcc[rng.Next(bucketAcc.Length)] : rng.Next(0, 10_000_001);
                long j4Acc = rng.Next(2) == 0 ? bucketAcc[rng.Next(bucketAcc.Length)] : rng.Next(0, 10_000_001);
                int playedMiss = rng.Next(0, 15);
                int j4Miss = rng.Next(0, 15);
                long playedScore = rng.Next(2) == 0 ? 90_000_000L - i * 1_000L : rng.Next(1_000, 15_000_000);
                long j4Score = rng.Next(1_000, 15_000_000);
                rows[i] = new PlaySortRowSpec($"r{i}", hasJ4, playedAcc, j4Acc, playedMiss, j4Miss, playedScore, j4Score, rng.Next(0, 8));
            }
            return new PlaySortCohort(rows, rng.Next(1, count + 2));
        }

        private static IEnumerable<PlaySortCohort> SimplerPlaySortCohorts(PlaySortCohort cohort)
        {
            if (cohort.Rows.Length > 2)
            {
                for (int i = 0; i < cohort.Rows.Length; i++)
                {
                    var trimmed = cohort.Rows.Where((_, idx) => idx != i).ToArray();
                    yield return new PlaySortCohort(trimmed, Math.Min(cohort.Limit, trimmed.Length));
                }
            }
        }

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void PlayStore_LegacyImportAndEmptyChartEvaluatedPlays_PopulateAccuracyE5AndRankCorrectly()
        {
            const string chartHash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
            byte[] hashBytes = Convert.FromHexString(chartHash);

            var fallbackPerfect = new OrtrReplay
            {
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = hashBytes,
                GameVersion = "0.1.0",
                Ruleset = 99,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                RatePermille = 1000,
                Results = new OrtrResults { Counts = new ulong[] { 80, 0, 0, 0, 0, 0 }, Score = 50_000, Accuracy = 0, MaxCombo = 80 }
            };
            var legacyRec = PlayEvaluator.Evaluate(fallbackPerfect, "Replays/2026-08/legacy-ss.ortr", new string('a', 64), 128L, 100L);
            Assert.That(legacyRec.Accuracy, Is.EqualTo(100.0).Within(1e-12));
            Assert.That(legacyRec.AccuracyE5, Is.EqualTo(TimingAccuracy.MaxAccuracyE5));

            string dbDir = Path.Combine(root, "legacy-rank-db");
            using var db = OpenRtDatabase.Open(dbDir);
            var store = new PlayStore(db);
            var terriblePlay = new PlayRecord
            {
                ReplayPath = "Replays/2026-08/terrible-f.ortr",
                ReplaySha256 = new string('b', 64),
                ChartHash = chartHash,
                PlayedAtUtc = "2026-08-01T12:00:00Z",
                Score = 99_000_000L,
                Accuracy = 1.0,
                AccuracyE5 = 100_000L,
                Grade = "F",
                Miss = 200,
                R7Score = 99_000_000L,
                R7Accuracy = 1.0,
                R7AccuracyE5 = 100_000L,
                R7Grade = "F",
                R7Miss = 200
            };
            store.UpsertBatchAsync(new[] { terriblePlay, legacyRec }).GetAwaiter().GetResult();
            var ranked = store.GetTopPlaysForChart(chartHash, 10, orderByR7: false);
            Assert.That(ranked.Select(r => r.ReplayPath), Is.EqualTo(new[] { terriblePlay.ReplayPath, legacyRec.ReplayPath }),
                "a play not judged at R7 follows every judged one");
        }

        // ================================================================== Vector 2: AvatarStore Security & Concurrency

        private sealed record BadAvatarInput(string? Input, string Category)
        {
            public override string ToString() => Input == null ? "null" : $"\"{Input.Replace("\0", "\\0")}\" ({Category})";
        }

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void AvatarStore_PathTraversalControlBytesSymlinksAndBounds_Property350Runs()
        {
            string dataRoot = Path.Combine(root, "avatar-sec", "data");
            string outsideDir = Path.Combine(root, "avatar-sec", "outside");
            Directory.CreateDirectory(dataRoot);
            Directory.CreateDirectory(outsideDir);

            var store = new AvatarStore(dataRoot);
            store.EnsureDirectory();
            File.WriteAllBytes(Path.Combine(store.AvatarsDirectory, "legit.png"), ValidPngBytes);
            File.WriteAllBytes(Path.Combine(store.AvatarsDirectory, ".hidden.png"), ValidPngBytes);
            File.WriteAllBytes(Path.Combine(store.AvatarsDirectory, "zero.png"), Array.Empty<byte>());
            File.WriteAllBytes(Path.Combine(store.AvatarsDirectory, "payload.exe"), ValidPngBytes);

            string hugeInDir = Path.Combine(store.AvatarsDirectory, "oversized.png");
            using (var fs = new FileStream(hugeInDir, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(ValidPngBytes, 0, ValidPngBytes.Length);
                fs.SetLength(AvatarStore.MaxAvatarBytes + 1);
            }

            string outsidePng = Path.Combine(outsideDir, "secret.png");
            File.WriteAllBytes(outsidePng, ValidPngBytes);
            bool symlinksAvailable = true;
            try
            {
                File.CreateSymbolicLink(Path.Combine(store.AvatarsDirectory, "abs-escape.png"), outsidePng);
                File.CreateSymbolicLink(Path.Combine(store.AvatarsDirectory, "rel-escape.png"), Path.Combine("..", "..", "outside", "secret.png"));
                File.CreateSymbolicLink(Path.Combine(store.AvatarsDirectory, "dangling.png"), Path.Combine(outsideDir, "missing.png"));
                File.CreateSymbolicLink(Path.Combine(store.AvatarsDirectory, "loop-a.png"), Path.Combine(store.AvatarsDirectory, "loop-b.png"));
                File.CreateSymbolicLink(Path.Combine(store.AvatarsDirectory, "loop-b.png"), Path.Combine(store.AvatarsDirectory, "loop-a.png"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                symlinksAvailable = false;
            }

            var seeds = new List<BadAvatarInput>
            {
                new(null, "null"),
                new("", "empty"),
                new("   \t\r\n ", "whitespace"),
                new("\0", "nul"),
                new("legit\0.png", "embedded-nul"),
                new("../secret.png", "dotdot"),
                new("..\\secret.png", "backslash-dotdot"),
                new("sub/legit.png", "nested-slash"),
                new("sub\\legit.png", "nested-backslash"),
                new(outsidePng, "rooted-path"),
                new("C:\\Avatars\\legit.png", "drive-colon"),
                new(".hidden.png", "dotfile"),
                new("..png", "double-dot"),
                new("payload.exe", "bad-ext"),
                new("legit.png.exe", "double-ext"),
                new("zero.png", "zero-byte"),
                new("oversized.png", "over-16mb"),
                new(new string('x', 256) + ".png", "over-255-chars")
            };
            if (symlinksAvailable)
            {
                seeds.Add(new("abs-escape.png", "symlink-abs-outside"));
                seeds.Add(new("rel-escape.png", "symlink-rel-outside"));
                seeds.Add(new("dangling.png", "symlink-dangling"));
                seeds.Add(new("loop-a.png", "symlink-loop"));
            }

            var rng = new Random(91_2001);
            var candidates = new List<BadAvatarInput>(350);
            candidates.AddRange(seeds);
            while (candidates.Count < 350)
                candidates.Add(GenerateBadAvatarInput(rng, outsidePng, symlinksAvailable));

            ColourPickerPropertyKit.CheckAll(
                "AvatarStore rejects path traversals, rooted names, control bytes, symlinks outside Avatars/, 0B, and >16MB files",
                "seed 91_2001",
                candidates,
                item =>
                {
                    string norm = AvatarStore.NormalizeSelectionFileName(item.Input);
                    if (AvatarStore.NormalizeSelectionFileName(norm) != norm)
                        return new PropertyFailure("non-idempotent NormalizeSelectionFileName", $"input={item}, norm='{norm}'");
                    if (norm.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || norm.Any(char.IsControl))
                        return new PropertyFailure("unsafe char survived NormalizeSelectionFileName", $"norm='{norm}' for {item}");

                    var resolved = store.ResolveAvatar(item.Input);
                    if (resolved != null)
                        return new PropertyFailure("escaped or invalid avatar resolved", $"resolved '{resolved.FullPath}' for {item}");
                    return null;
                },
                SimplerBadAvatarInputs);

            Assert.That(store.ListAvatars().Select(e => e.FileName), Is.EqualTo(new[] { "legit.png" }));

            if (symlinksAvailable)
            {
                string escapedRoot = Path.Combine(root, "avatar-sec", "dir-symlink-root");
                Directory.CreateDirectory(escapedRoot);
                try
                {
                    Directory.CreateSymbolicLink(Path.Combine(escapedRoot, AvatarStore.AvatarsFolderName), outsideDir);
                    var escapedStore = new AvatarStore(escapedRoot);
                    Assert.That(escapedStore.ListAvatars(), Is.Empty);
                    Assert.That(escapedStore.ResolveAvatar("secret.png"), Is.Null);
                    var ex = Assert.Throws<IOException>(() => escapedStore.ImportAvatar(outsidePng));
                    Assert.That(ex!.Message, Does.Contain("ERR_AVATAR_SYMLINK_REJECTED"));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
                {
                }
            }
        }

        private static BadAvatarInput GenerateBadAvatarInput(Random rng, string outsidePng, bool symlinks) =>
            rng.Next(8) switch
            {
                0 => new(string.Join("/", Enumerable.Repeat("..", rng.Next(1, 5))) + "/secret.png", "fuzz-dotdot"),
                1 => new("bad" + (char)rng.Next(0, 32) + rng.Next(100) + ".png", "fuzz-ascii-ctrl"),
                2 => new("c1" + (char)rng.Next(0x7F, 0xA0) + ".webp", "fuzz-c1-ctrl"),
                3 => new("." + new string('a', rng.Next(1, 20)) + ".jpg", "fuzz-dotfile"),
                4 => new("file" + rng.Next(500) + (rng.Next(2) == 0 ? ".bmp" : ".tiff"), "fuzz-bad-ext"),
                5 => new(outsidePng, "fuzz-rooted"),
                6 when symlinks => new(rng.Next(2) == 0 ? "abs-escape.png" : "rel-escape.png", "fuzz-symlink"),
                _ => new(new string('z', rng.Next(256, 310)) + ".png", "fuzz-overlong")
            };

        private static IEnumerable<BadAvatarInput> SimplerBadAvatarInputs(BadAvatarInput item)
        {
            if (item.Input is not { Length: > 1 } s) yield break;
            for (int len = s.Length / 2; len >= 1; len /= 2)
            {
                yield return item with { Input = s[..len] };
                yield return item with { Input = s[^len..] };
            }
        }

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void AvatarStore_SpoofedMagicHeadersAndSizeBoundaries_RejectedAcrossImportAndResolve()
        {
            string dataRoot = Path.Combine(root, "avatar-headers", "data");
            string incoming = Path.Combine(root, "avatar-headers", "incoming");
            Directory.CreateDirectory(dataRoot);
            Directory.CreateDirectory(incoming);
            var store = new AvatarStore(dataRoot);

            var spoofCases = new (string Name, byte[] Bytes)[]
            {
                ("plain-text.png", Encoding.UTF8.GetBytes("<!DOCTYPE html><html>not an image</html>")),
                ("pe-exe.png", new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00 }),
                ("elf-bin.jpg", new byte[] { 0x7F, (byte)'E', (byte)'L', (byte)'F', 0x02, 0x01, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00 }),
                ("bmp-spoof.png", new byte[] { (byte)'B', (byte)'M', 0x36, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x36, 0x00 }),
                ("tiff-le.png", new byte[] { (byte)'I', (byte)'I', 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00 }),
                ("tiff-be.webp", new byte[] { (byte)'M', (byte)'M', 0x00, 0x2A, 0x00, 0x00, 0x00, 0x08, 0x00, 0x01, 0x00, 0x00 }),
                ("gif89a.png", Encoding.ASCII.GetBytes("GIF89a\x01\x00\x01\x00\x80\x00")),
                ("riff-wave.webp", Encoding.ASCII.GetBytes("RIFF\x24\x00\x00\x00WAVEfmt ")),
                ("trunc-png.png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A }),
                ("trunc-jpg.jpg", new byte[] { 0xFF, 0xD8 }),
                ("trunc-webp.webp", Encoding.ASCII.GetBytes("RIFF\x10\x00\x00\x00WEB"))
            };

            store.EnsureDirectory();
            foreach (var (name, bytes) in spoofCases)
            {
                Assert.That(AvatarStore.TryDetectImageFormat(bytes, out _), Is.False, $"TryDetectImageFormat accepted {name}");
                string srcPath = Path.Combine(incoming, name);
                File.WriteAllBytes(srcPath, bytes);
                var ex = Assert.Throws<InvalidDataException>(() => store.ImportAvatar(srcPath), $"ImportAvatar accepted {name}");
                Assert.That(ex!.Message, Does.Contain("ERR_AVATAR_FORMAT_INVALID"), name);

                string directPath = Path.Combine(store.AvatarsDirectory, name);
                File.WriteAllBytes(directPath, bytes);
                Assert.That(store.ResolveAvatar(name), Is.Null, $"ResolveAvatar accepted spoofed {name} inside Avatars/");
            }
            Assert.That(store.ListAvatars(), Is.Empty);

            string exactMaxPng = Path.Combine(incoming, "exact-16mb.png");
            using (var fs = new FileStream(exactMaxPng, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(ValidPngBytes, 0, ValidPngBytes.Length);
                fs.SetLength(AvatarStore.MaxAvatarBytes);
            }
            var exactImported = store.ImportAvatar(exactMaxPng);
            Assert.That(exactImported.FileName, Is.EqualTo("exact-16mb.png"));
            Assert.That(new FileInfo(exactImported.FullPath).Length, Is.EqualTo(AvatarStore.MaxAvatarBytes));

            string overMaxPng = Path.Combine(incoming, "over-16mb.png");
            using (var fs = new FileStream(overMaxPng, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(ValidPngBytes, 0, ValidPngBytes.Length);
                fs.SetLength(AvatarStore.MaxAvatarBytes + 1);
            }
            var sizeEx = Assert.Throws<InvalidDataException>(() => store.ImportAvatar(overMaxPng));
            Assert.That(sizeEx!.Message, Does.Contain("ERR_AVATAR_SIZE_INVALID"));
            Assert.That(Directory.GetFiles(store.AvatarsDirectory, "*.part"), Is.Empty);
        }

        private sealed record StemImportCase(string Stem, string Extension)
        {
            public override string ToString() => $"StemImportCase(\"{Stem}\", \"{Extension}\")";
        }

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void AvatarStore_SanitizeStemUnicodeAndAstralBoundary_RoundTripsWithResolveAndList_Property250Runs()
        {
            var seeds = new List<StemImportCase>
            {
                new(new string('a', AvatarStore.MaxFileNameStemLength - 1) + "\U0001F600", ".png"),
                new(new string('b', AvatarStore.MaxFileNameStemLength - 1) + "\U00010437extra", ".webp"),
                new("...", ".png"),
                new("___   ...", ".jpeg"),
                new("ليلى_🎮_星野", ".jpg"),
                new("e\u0301clair  mira", ".png")
            };
            var rng = new Random(91_2002);
            string[] tokens = { "a", "Z", "9", " ", "_", ".", "é", "א", "ع", "星", "\U0001F525", "\U0001F3AE" };
            string[] exts = { ".png", ".jpg", ".jpeg", ".webp" };
            while (seeds.Count < 250)
            {
                var sb = new StringBuilder();
                int parts = rng.Next(1, 72);
                for (int i = 0; i < parts; i++) sb.Append(tokens[rng.Next(tokens.Length)]);
                seeds.Add(new StemImportCase(sb.ToString(), exts[rng.Next(exts.Length)]));
            }

            int idx = 0;
            ColourPickerPropertyKit.CheckAll(
                "AvatarStore.ImportAvatar produces well-formed UTF-16 stems that round-trip through ResolveAvatar and ListAvatars",
                "seed 91_2002",
                seeds,
                tc =>
                {
                    string caseDir = Path.Combine(root, "stem-rt", (++idx).ToString(CultureInfo.InvariantCulture));
                    string srcDir = Path.Combine(caseDir, "src");
                    string dataDir = Path.Combine(caseDir, "data");
                    Directory.CreateDirectory(srcDir);
                    Directory.CreateDirectory(dataDir);

                    string srcPath = Path.Combine(srcDir, tc.Stem + tc.Extension);
                    byte[] payload = tc.Extension switch
                    {
                        ".jpg" or ".jpeg" => ValidJpegBytes,
                        ".webp" => ValidWebpBytes,
                        _ => ValidPngBytes
                    };
                    File.WriteAllBytes(srcPath, payload);

                    var store = new AvatarStore(dataDir);
                    var imported = store.ImportAvatar(srcPath);
                    for (int c = 0; c < imported.FileName.Length; c++)
                    {
                        if (char.IsSurrogate(imported.FileName[c])
                            && !(c + 1 < imported.FileName.Length && char.IsSurrogatePair(imported.FileName[c], imported.FileName[c + 1]))
                            && !(c > 0 && char.IsSurrogatePair(imported.FileName[c - 1], imported.FileName[c])))
                        {
                            return new PropertyFailure("unpaired UTF-16 surrogate in FileName", $"FileName code units=[{string.Join(",", imported.FileName.Select(ch => $"0x{(int)ch:X4}"))}]");
                        }
                    }

                    var resolved = store.ResolveAvatar(imported.FileName);
                    if (resolved == null || !string.Equals(resolved.FileName, imported.FileName, StringComparison.Ordinal))
                        return new PropertyFailure("ResolveAvatar roundtrip failed", $"imported='{imported.FileName}', resolved='{resolved?.FileName ?? "null"}'");
                    var listed = store.ListAvatars();
                    if (listed.Count != 1 || !string.Equals(listed[0].FileName, imported.FileName, StringComparison.Ordinal))
                        return new PropertyFailure("ListAvatars roundtrip failed", $"imported='{imported.FileName}', listed=[{string.Join(",", listed.Select(x => x.FileName))}]");
                    return null;
                },
                SimplerStemImportCases);
        }

        private static IEnumerable<StemImportCase> SimplerStemImportCases(StemImportCase tc)
        {
            if (tc.Stem.Length > 2)
            {
                int mid = tc.Stem.Length / 2;
                if (char.IsHighSurrogate(tc.Stem[mid - 1])) mid++;
                if (mid < tc.Stem.Length)
                    yield return tc with { Stem = tc.Stem[..mid] };
            }
        }

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void AvatarStore_ConcurrentImportResolveAndList_ZeroPartResidueAndMonotonicWriteTicks()
        {
            string dataRoot = Path.Combine(root, "avatar-concurrent", "data");
            string srcDir = Path.Combine(root, "avatar-concurrent", "src");
            Directory.CreateDirectory(dataRoot);
            Directory.CreateDirectory(srcDir);
            var store = new AvatarStore(dataRoot);

            const int writers = 8;
            const int readers = 4;
            const int waves = 8;
            var sharedSources = new string[writers];
            for (int w = 0; w < writers; w++)
            {
                string sub = Path.Combine(srcDir, $"w{w}");
                Directory.CreateDirectory(sub);
                sharedSources[w] = Path.Combine(sub, "shared.png");
                byte[] bytes = ValidPngBytes.Concat(Enumerable.Repeat((byte)(w + 1), 32 + w * 7)).ToArray();
                File.WriteAllBytes(sharedSources[w], bytes);
            }

            long lastWaveMaxTicks = 0L;
            for (int wave = 0; wave < waves; wave++)
            {
                using var barrier = new Barrier(writers + readers);
                var writerEntries = new AvatarEntry[writers];
                var tasks = new Task[writers + readers];

                for (int w = 0; w < writers; w++)
                {
                    int slot = w;
                    tasks[slot] = Task.Run(() =>
                    {
                        barrier.SignalAndWait(HangGuard.Limit);
                        writerEntries[slot] = store.ImportAvatar(sharedSources[slot]);
                    });
                }

                for (int r = 0; r < readers; r++)
                {
                    int slot = writers + r;
                    tasks[slot] = Task.Run(() =>
                    {
                        barrier.SignalAndWait(HangGuard.Limit);
                        for (int iter = 0; iter < 6; iter++)
                        {
                            var resolved = store.ResolveAvatar("shared.png");
                            if (resolved != null)
                            {
                                Assert.That(resolved.WriteTicks, Is.GreaterThan(0L));
                                Assert.That(resolved.FileName, Does.Not.EndWith(".part"));
                            }
                            foreach (var listed in store.ListAvatars())
                            {
                                Assert.That(listed.FileName, Does.Not.StartWith("."));
                                Assert.That(listed.FileName, Does.Not.EndWith(".part"));
                                Assert.That(listed.WriteTicks, Is.GreaterThan(0L));
                            }
                        }
                    });
                }
                Task.WaitAll(tasks);

                var orderedTicks = writerEntries.Select(e => e.WriteTicks).OrderBy(t => t).ToArray();
                Assert.That(orderedTicks, Is.Unique, $"wave={wave} collided WriteTicks on overwrite");
                Assert.That(orderedTicks[0], Is.GreaterThan(lastWaveMaxTicks), $"wave={wave} stale WriteTicks across waves");
                lastWaveMaxTicks = orderedTicks[^1];
                Assert.That(Directory.GetFiles(store.AvatarsDirectory, "*.part", SearchOption.AllDirectories), Is.Empty);
            }
        }

        // ================================================================== Vector 3: Player Identity, UI Cards & Headless Guard

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void PlayIdentity_IsolationPrefixCollisionInvisibleNamesAndDeletedAvatar_EnforcesBoundaries()
        {
            string dataRoot = Path.Combine(root, "identity-data");
            string srcDir = Path.Combine(root, "identity-src");
            Directory.CreateDirectory(dataRoot);
            Directory.CreateDirectory(srcDir);
            string pngPath = Path.Combine(srcDir, "lyra.png");
            File.WriteAllBytes(pngPath, ValidPngBytes);

            var store = new AvatarStore(dataRoot);
            var avatar = store.ImportAvatar(pngPath);
            var fixedNow = new DateTimeOffset(2026, 8, 10, 12, 0, 0, TimeSpan.Zero);

            const string localId = "0123456789abcdef0123456789abcdef";
            const string foreignId = "fedcba9876543210fedcba9876543210";

            var ownCaseMatch = Game.ResolvePlayIdentity("  0123456789ABCDEF0123456789ABCDEF\t", localId, "Lyra", store, avatar.FileName);
            Assert.That((ownCaseMatch.PlayerName, ownCaseMatch.IsOwnPlay, ownCaseMatch.AvatarPath, ownCaseMatch.AvatarWriteTicks),
                Is.EqualTo(("Lyra", true, avatar.FullPath, avatar.WriteTicks)));

            var missingStored = Game.ResolvePlayIdentity(" \r\n\0 ", localId, "Lyra", store, avatar.FileName);
            Assert.That((missingStored.PlayerName, missingStored.IsOwnPlay, missingStored.AvatarPath),
                Is.EqualTo((Texts.Common.OtherPlayer(), false, (string?)null)));

            var defaultLocal = Game.ResolvePlayIdentity(localId, localId, "   ", store, avatar.FileName);
            Assert.That((defaultLocal.PlayerName, defaultLocal.IsOwnPlay, defaultLocal.AvatarPath),
                Is.EqualTo((Texts.Common.PlayerUnnamed(), true, avatar.FullPath)));

            var foreign = Game.ResolvePlayIdentity(foreignId, localId, "Lyra", store, avatar.FileName);
            Assert.That((foreign.PlayerName, foreign.IsOwnPlay, foreign.AvatarPath, foreign.AvatarWriteTicks),
                Is.EqualTo((Texts.Common.OtherPlayer(), false, (string?)null, 0L)));

            // Deleting the selected avatar file on disk must degrade cleanly to initials with zero exceptions.
            File.Delete(avatar.FullPath);
            var afterDelete = Game.ResolvePlayIdentity(localId, localId, "Lyra", store, avatar.FileName);
            Assert.That((afterDelete.PlayerName, afterDelete.IsOwnPlay, afterDelete.AvatarPath, afterDelete.AvatarWriteTicks),
                Is.EqualTo(("Lyra", true, (string?)null, 0L)));

            var deletedRow = Game.ProjectScoreRow(new PlayRecord { ProfileId = localId, Score = 500_000, Accuracy = 99.1, Grade = "S" }, false, fixedNow, localId, "Lyra", store, avatar.FileName);
            Assert.That((deletedRow.IsOwnPlay, deletedRow.AvatarPath, deletedRow.AvatarWriteTicks), Is.EqualTo((true, (string?)null, 0L)));

            // Control, zero-width format, and bare combining-mark names must never yield invisible/control avatar initials.
            foreach (string tricky in new[] { "\0", "\u0007", "\u200B", "\u200E***", "\u202E!!!", "\u0301" })
            {
                string initial = UiPainter.AvatarInitial(tricky);
                Assert.That(initial, Is.Not.Empty, $"empty initial for U+{(int)tricky[0]:X4}");
                foreach (var rune in initial.EnumerateRunes())
                {
                    var cat = Rune.GetUnicodeCategory(rune);
                    Assert.That(cat, Is.Not.EqualTo(UnicodeCategory.Control).And.Not.EqualTo(UnicodeCategory.Format).And.Not.EqualTo(UnicodeCategory.NonSpacingMark),
                        $"non-printable initial U+{rune.Value:X4} ({cat}) for input starting U+{(int)tricky[0]:X4}");
                }
            }
        }

        private static bool ContainsNonFiniteToken(string? text) =>
            text != null && (text.Contains("NaN", StringComparison.OrdinalIgnoreCase)
                             || text.Contains("Infinity", StringComparison.OrdinalIgnoreCase)
                             || text.Contains('∞'));

        private sealed record IdentityUiFuzzCase(
            string? StoredPlayer,
            string? CurrentPlayer,
            int AvatarMode,
            bool IsJ4,
            double Accuracy,
            double R7Accuracy,
            double PlaybackRate,
            double OverallDifficulty,
            double? OdOverride,
            int? JudgeLevel,
            double? MeanErrorMs,
            double? UnstableRate,
            float ScrollOffset)
        {
            public override string ToString() =>
                $"IdentityUiFuzzCase(Stored:\"{StoredPlayer}\", Current:\"{CurrentPlayer}\", AvatarMode:{AvatarMode}, " +
                $"IsJ4:{IsJ4}, Acc:{D(Accuracy)}, J4Acc:{D(R7Accuracy)}, Rate:{D(PlaybackRate)}, OD:{D(OverallDifficulty)}, Scroll:{ScrollOffset})";
        }

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void ProjectScoreRowAndUiCards_UnicodeNonFiniteFuzzAndHeadlessGuard_Property350Runs()
        {
            string dataRoot = Path.Combine(root, "ui-fuzz-data");
            string srcDir = Path.Combine(root, "ui-fuzz-src");
            Directory.CreateDirectory(dataRoot);
            Directory.CreateDirectory(srcDir);
            string validAvatarSrc = Path.Combine(srcDir, "profile.png");
            var avatarImage = new RgbaImage(4, 4, new RgbaPixel(64, 148, 228, 255));
            PngFile.Write(validAvatarSrc, avatarImage.Pixels, avatarImage.Width, avatarImage.Height);

            var store = new AvatarStore(dataRoot);
            var activeAvatar = store.ImportAvatar(validAvatarSrc);
            var fixedNow = new DateTimeOffset(2026, 8, 15, 12, 0, 0, TimeSpan.Zero);
            var recorder = new UiTextRecorder();
            var chart = new PreviewChart(
                "Solstice", "Artist", "Mapper", "Expert", ShownRating.Rated(RatingKind.Rhythm, 6.8),
                180, 120, 640, 8.2, "EN", 1, null, Colour4.FromHex("#242038"), Colour4.FromHex("#E05A7A"));
            int drawnFrames = 0;

            ColourPickerPropertyKit.ForAll(
                "ResolvePlayIdentity, ProjectScoreRow, BuildPastPlayResult, and PreviewScreens handle Unicode/RTL/emoji names, non-finite numbers, and missing avatars cleanly",
                91_3001,
                GenerateIdentityUiFuzzCase,
                tc =>
                {
                    string? selectedFile = tc.AvatarMode switch
                    {
                        0 => activeAvatar.FileName,
                        1 => "deleted-missing.png",
                        2 => "../escape.png",
                        _ => null
                    };

                    string storedProfileId = tc.StoredPlayer == tc.CurrentPlayer
                        ? "0123456789abcdef0123456789abcdef"
                        : string.IsNullOrWhiteSpace(tc.StoredPlayer) ? "" : "fedcba9876543210fedcba9876543210";
                    const string currentProfileId = "0123456789abcdef0123456789abcdef";

                    var id = Game.ResolvePlayIdentity(storedProfileId, currentProfileId, tc.CurrentPlayer, store, selectedFile);
                    if (string.IsNullOrWhiteSpace(id.PlayerName))
                        return new PropertyFailure("blank PlayerName", $"got '{id.PlayerName}' for {tc}");
                    if (!id.IsOwnPlay && (id.AvatarPath != null || id.AvatarWriteTicks != 0L))
                        return new PropertyFailure("foreign play leaked local avatar", $"id={id} for {tc}");
                    if (tc.AvatarMode != 0 && (id.AvatarPath != null || id.AvatarWriteTicks != 0L))
                        return new PropertyFailure("missing/unsafe avatar resolved non-null", $"id={id} for {tc}");

                    var rec = new PlayRecord
                    {
                        ReplayPath = "Replays/2026-08/fuzz.ortr",
                        PlayedAtUtc = "2026-08-15T11:45:00Z",
                        ProfileId = storedProfileId,
                        Ruleset = (int)OrtrReplay.RulesetOpenRt,
                        Score = 8_500_000L,
                        Accuracy = tc.Accuracy,
                        MaxCombo = 380,
                        Marvelous = 300, Perfect = 40, Great = 8, Good = 2, Bad = 1, Miss = 1,
                        JudgeLevel = tc.JudgeLevel,
                        OverallDifficulty = tc.OverallDifficulty,
                        OdOverride = tc.OdOverride,
                        RatePermille = double.IsFinite(tc.PlaybackRate) && tc.PlaybackRate > 0.0 && tc.PlaybackRate <= 1_000_000.0
                            ? OpenRT.Timing.InputTiming.RateToPermille(tc.PlaybackRate)
                            : tc.PlaybackRate < 0.0 ? -1000 : int.MaxValue,
                        Mods = tc.OdOverride != null ? "od-override=8.5" : "hd",
                        RhythmScore = tc.MeanErrorMs,
                        Pp = tc.UnstableRate,
                        MeanErrorMs = tc.MeanErrorMs,
                        UnstableRate = tc.UnstableRate,
                        R7Grade = "S",
                        R7Score = 8_900_000L,
                        R7Accuracy = tc.R7Accuracy,
                        R7Marvelous = 320, R7Perfect = 28, R7Great = 3, R7Good = 0, R7Bad = 0, R7Miss = 1
                    };

                    var row = Game.ProjectScoreRow(rec, tc.IsJ4, fixedNow, currentProfileId, tc.CurrentPlayer, store, selectedFile);
                    var past = Game.BuildPastPlayResult(rec, tc.IsJ4, canExport: true, fixedNow, currentProfileId, tc.CurrentPlayer, store, selectedFile);
                    _ = Game.BuildAlternateR7(rec);

                    if (!double.IsFinite(row.Accuracy) || row.Accuracy < 0.0 || row.Accuracy > 100.0)
                        return new PropertyFailure("invalid ScoreRow.Accuracy", $"Accuracy={D(row.Accuracy)} for {tc}");
                    if (ContainsNonFiniteToken(row.Grade) || ContainsNonFiniteToken(row.Mods) || ContainsNonFiniteToken(row.When))
                        return new PropertyFailure("non-finite ScoreRow text", $"row={row}");
                    if (!double.IsFinite(past.Accuracy) || !double.IsFinite(past.MeanError) || !double.IsFinite(past.UnstableRate) || !double.IsFinite(past.TimingRangeMs))
                        return new PropertyFailure("non-finite PlayResult number", $"Acc={D(past.Accuracy)}, Mean={D(past.MeanError)}, UR={D(past.UnstableRate)}, Range={D(past.TimingRangeMs)}");
                    if (ContainsNonFiniteToken(past.ModsLabel) || ContainsNonFiniteToken(past.RatingText) || ContainsNonFiniteToken(past.PlayedText))
                        return new PropertyFailure("non-finite PlayResult text", $"Mods={past.ModsLabel}, Rating={past.RatingText}");

                    uint seed = UiPainter.AvatarSeed(row.PlayerName);
                    string initial = UiPainter.AvatarInitial(row.PlayerName);
                    if (string.IsNullOrEmpty(initial))
                        return new PropertyFailure("empty AvatarInitial", $"PlayerName='{row.PlayerName}'");
                    var tint = ArtPlaceholder.TintOf(seed, 0.0, light: false);
                    if (UiColourMath.ContrastRatio(Colour4.White, tint.TopLeft) < 4.5f
                        || UiColourMath.ContrastRatio(Colour4.White, tint.BottomRight) < 4.5f)
                    {
                        return new PropertyFailure("avatar WCAG AA contrast < 4.5", $"seed={seed} for '{row.PlayerName}'");
                    }

                    if (sharedCanvas != null && drawnFrames++ < 20)
                    {
                        UiPainter.Audit = recorder;
                        try
                        {
                            recorder.Begin();
                            var view = new SongSelectView(
                                LibraryState.Loaded, chart, chart, new[] { chart }, new[] { chart },
                                0, 0f, 0, 1, Array.Empty<string>(), Array.Empty<string>(),
                                "", "Search", "Title", new[] { row }, null, "Empty",
                                Array.Empty<string>(), null, Array.Empty<(string, string)>(), "1 difficulty",
                                ScoreState: ScoreListState.Ready, IsR7Scores: tc.IsJ4, ScoreScrollOffset: tc.ScrollOffset);
                            sharedCanvas.DrawFrame(r => PreviewScreens.SongSelect(r, sharedCanvas.Theme, view, sharedCanvas.Images, 1920f, 1080f));
                            foreach (var t in recorder.End())
                            {
                                if (ContainsNonFiniteToken(t.Text) && !string.Equals(t.Text, row.PlayerName, StringComparison.Ordinal))
                                    return new PropertyFailure("non-finite SongSelect UI text", $"drew '{t.Text}'");
                            }

                            recorder.Begin();
                            sharedCanvas.DrawFrame(r => PreviewScreens.Results(r, sharedCanvas.Theme, chart, past, sharedCanvas.Images, 1920f, 1080f));
                            foreach (var t in recorder.End())
                            {
                                if (ContainsNonFiniteToken(t.Text) && !string.Equals(t.Text, past.PlayerName, StringComparison.Ordinal))
                                    return new PropertyFailure("non-finite Results UI text", $"drew '{t.Text}'");
                            }
                        }
                        finally { UiPainter.Audit = null; }
                    }
                    return null;
                },
                SimplerIdentityUiFuzzCases,
                cases: 350);
        }

        private static readonly double[] UiFuzzDoubles =
        {
            0.0, -0.0, -50.0, 1.0, 1.5, 95.0, 99.95, 100.0, 250.0,
            double.NaN, double.PositiveInfinity, double.NegativeInfinity
        };

        private static readonly string?[] UiFuzzNames =
        {
            null, "", "   \t\r\n ", "Lyra", "lYrA", "Sora",
            "ليلى", "עברית", "e\u0301clair\u0327", "🎮🔥Sora", "星野アイ",
            "\u200ELyra\u200F", new string('M', 96), "[TAG] Mira_01"
        };

        private static double PickUiDouble(Random rng) => UiFuzzDoubles[rng.Next(UiFuzzDoubles.Length)];

        private static IdentityUiFuzzCase GenerateIdentityUiFuzzCase(Random rng)
        {
            float[] scrolls = { 0f, -20f, 120f, float.NaN, float.PositiveInfinity, float.NegativeInfinity };
            return new IdentityUiFuzzCase(
                StoredPlayer: UiFuzzNames[rng.Next(UiFuzzNames.Length)],
                CurrentPlayer: UiFuzzNames[rng.Next(UiFuzzNames.Length)],
                AvatarMode: rng.Next(4),
                IsJ4: rng.Next(2) == 1,
                Accuracy: rng.Next(4) == 0 ? PickUiDouble(rng) : 98.4,
                R7Accuracy: rng.Next(4) == 0 ? PickUiDouble(rng) : 99.1,
                PlaybackRate: rng.Next(4) == 0 ? PickUiDouble(rng) : 1.25,
                OverallDifficulty: rng.Next(4) == 0 ? PickUiDouble(rng) : 7.5,
                OdOverride: rng.Next(3) == 0 ? null : PickUiDouble(rng),
                JudgeLevel: rng.Next(3) == 0 ? null : rng.Next(4, 10),
                MeanErrorMs: rng.Next(3) == 0 ? null : PickUiDouble(rng),
                UnstableRate: rng.Next(3) == 0 ? null : PickUiDouble(rng),
                ScrollOffset: scrolls[rng.Next(scrolls.Length)]);
        }

        private static IEnumerable<IdentityUiFuzzCase> SimplerIdentityUiFuzzCases(IdentityUiFuzzCase tc)
        {
            if (tc.StoredPlayer is { Length: > 1 } sp)
                yield return tc with { StoredPlayer = sp[..(sp.Length / 2)] };
            if (tc.CurrentPlayer != "Lyra")
                yield return tc with { CurrentPlayer = "Lyra" };
            if (tc.AvatarMode != 0)
                yield return tc with { AvatarMode = 0 };
            if (tc.Accuracy != 98.4)
                yield return tc with { Accuracy = 98.4 };
            if (tc.R7Accuracy != 99.1)
                yield return tc with { R7Accuracy = 99.1 };
            if (tc.PlaybackRate != 1.0)
                yield return tc with { PlaybackRate = 1.0 };
            if (tc.OverallDifficulty != 7.5)
                yield return tc with { OverallDifficulty = 7.5 };
            if (tc.OdOverride != null)
                yield return tc with { OdOverride = null };
            if (tc.JudgeLevel != null)
                yield return tc with { JudgeLevel = null };
            if (tc.MeanErrorMs != null)
                yield return tc with { MeanErrorMs = null };
            if (tc.UnstableRate != null)
                yield return tc with { UnstableRate = null };
            if (tc.ScrollOffset != 0f)
                yield return tc with { ScrollOffset = 0f };
        }
    }
}
