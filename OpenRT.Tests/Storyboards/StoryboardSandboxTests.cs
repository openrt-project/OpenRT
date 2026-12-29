using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.IO;
using System.IO.Compression;
using System.Text;
using NUnit.Framework;
using OpenRT.Formats;
using OpenRT.Storyboards;

namespace OpenRT.Tests.Storyboards
{
    [TestFixture]
    public class StoryboardSandboxTests
    {
        private const string SampleChartHash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-ortb-sb-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static StoryboardChartData CreateWorkedExampleChart() => new(
            SampleChartHash,
            new[] { new OrtmNote(5_000_000, 12, OrtmNoteKind.Tap) },
            new[] { new StoryboardTimingPoint(5_000_000, 120.0, 4, 4) },
            new[] { new OrtmTypingSection(60_000_000, 10_000_000, "hello world") });

        private static PackageArchive CreatePackageWithScripts(
            OrtbStoryboard sb,
            params (string Path, byte[] Content)[] files)
        {
            var pkg = PackageArchive.Create();
            pkg.SetEntry(OrtbPackage.EntryName, OrtbPackage.EncodeStoryboardCbor(sb), CompressionLevel.Optimal);
            foreach (var (path, data) in files)
                pkg.SetEntry(path, data, CompressionLevel.NoCompression);
            return pkg;
        }

        [Test]
        public void WorkedExampleProducesExactSpecGeneratedTimelineCbor()
        {
            const string script = """
                const first = sb.chart.timing[0];

                // Tilt 4 degrees over the first beat, then level again from beat 4.
                sb.playfield.ease("rotation", 4, { startBeat: 0, beats: 1, ease: "cubicOut" });
                sb.playfield.ease("rotation", 0, { startBeat: 4, beats: 1, ease: "cubicInOut" });

                // Key 12 grows by 15% on each of its notes and settles back in 150 ms.
                sb.on("note", { keys: [12] }, [
                  { target: sb.key(12), channel: "scale", amount: 0.15, release: sb.ms(150), ease: "cubicOut" },
                ]);

                // Style the first typing section and fade it in over 300 ms.
                const section = sb.chart.typing[0];
                if (section) {
                  const text = sb.typing(0);
                  text.style({ font: sb.font("fonts/Display.ttf"), size: 56, bold: true, align: "center" });
                  text.set("colorTyped", sb.rgba(127, 219, 202));
                  text.set("alpha", 0);
                  text.ease("alpha", 1, { start: section.start, duration: sb.ms(300) });
                }
                """;

            var inputSb = new OrtbStoryboard { Scripts = new List<string> { "scripts/main.js" } };
            using var pkg = CreatePackageWithScripts(
                inputSb,
                ("scripts/main.js", Encoding.UTF8.GetBytes(script)),
                ("fonts/Display.ttf", Encoding.UTF8.GetBytes("synthetic-ttf")));

            var result = StoryboardSandbox.LoadFromOrtb(pkg, CreateWorkedExampleChart(), useCache: false);
            Assert.That(result.Succeeded, Is.True, result.Error?.Message);
            Assert.That(result.Storyboard!.Scripts, Is.Empty);

            byte[] generatedCbor = StoryboardCache.EncodeTimeline(result.Storyboard);
            byte[] expectedCbor = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(5);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(5); w.WriteStartArray(1);
                w.WriteStartMap(2); w.WriteUInt64(0); w.WriteUInt64(1); w.WriteUInt64(1); w.WriteTextString("fonts/Display.ttf"); w.WriteEndMap();
                w.WriteEndArray();
                w.WriteUInt64(8); w.WriteStartArray(3);
                w.WriteStartMap(3); w.WriteUInt64(0); w.WriteStartArray(1); w.WriteUInt64(0); w.WriteEndArray(); w.WriteUInt64(1); w.WriteUInt64(2);
                w.WriteUInt64(3); w.WriteStartArray(2);
                w.WriteStartArray(4); w.WriteInt64(5_000_000); w.WriteUInt64(5_000_000); w.WriteInt64(4000); w.WriteUInt64(2); w.WriteEndArray();
                w.WriteStartArray(4); w.WriteUInt64(20_000_000); w.WriteUInt64(5_000_000); w.WriteInt64(0); w.WriteUInt64(3); w.WriteEndArray();
                w.WriteEndArray(); w.WriteEndMap();
                w.WriteStartMap(3); w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(7); w.WriteUInt64(0); w.WriteEndArray(); w.WriteUInt64(1); w.WriteUInt64(6);
                w.WriteUInt64(3); w.WriteStartArray(2);
                w.WriteStartArray(3); w.WriteInt64(0); w.WriteUInt64(0); w.WriteInt64(0); w.WriteEndArray();
                w.WriteStartArray(3); w.WriteUInt64(60_000_000); w.WriteUInt64(3_000_000); w.WriteInt64(1000); w.WriteEndArray();
                w.WriteEndArray(); w.WriteEndMap();
                w.WriteStartMap(3); w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(7); w.WriteUInt64(0); w.WriteEndArray(); w.WriteUInt64(1); w.WriteUInt64(18);
                w.WriteUInt64(3); w.WriteStartArray(1); w.WriteStartArray(3); w.WriteInt64(0); w.WriteUInt64(0); w.WriteUInt64(2145110783); w.WriteEndArray(); w.WriteEndArray(); w.WriteEndMap();
                w.WriteEndArray();
                w.WriteUInt64(9); w.WriteStartArray(1);
                w.WriteStartMap(3); w.WriteUInt64(0); w.WriteUInt64(0); w.WriteUInt64(1); w.WriteStartArray(1); w.WriteUInt64(12); w.WriteEndArray();
                w.WriteUInt64(4); w.WriteStartArray(1);
                w.WriteStartMap(5); w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(4); w.WriteUInt64(12); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteUInt64(3); w.WriteUInt64(2); w.WriteInt64(150); w.WriteUInt64(5); w.WriteUInt64(1_500_000); w.WriteUInt64(6); w.WriteUInt64(2); w.WriteEndMap();
                w.WriteEndArray(); w.WriteEndMap();
                w.WriteEndArray();
                w.WriteUInt64(10); w.WriteStartArray(1);
                w.WriteStartMap(5); w.WriteUInt64(0); w.WriteUInt64(0); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteUInt64(2); w.WriteUInt64(56); w.WriteUInt64(3); w.WriteBoolean(true); w.WriteUInt64(4); w.WriteUInt64(1); w.WriteEndMap();
                w.WriteEndArray();
                w.WriteEndMap();
            });

            Assert.That(generatedCbor, Is.EqualTo(expectedCbor));
        }

        [Test]
        public void BeatClockComputesExactIeee754BeatsDownbeatsAndRejectsZeroOrEmptyTiming()
        {
            var clock = new StoryboardBeatClock(new[]
            {
                new StoryboardTimingPoint(5_000_000, 120.0, 4, 4),   // L0 = 5,000,000; P0 = 0
                new StoryboardTimingPoint(25_000_000, 150.0, 3, 4),  // L1 = 4,000,000; P1 = 4
                new StoryboardTimingPoint(37_000_000, 120.0, 6, 8)   // L2 = 2,500,000; P2 = 7
            });

            Assert.That(clock.Beat(0), Is.EqualTo(5_000_000));
            Assert.That(clock.Beat(-1), Is.EqualTo(0));
            Assert.That(clock.Beat(4), Is.EqualTo(25_000_000));
            Assert.That(clock.Beat(5.5), Is.EqualTo(31_000_000));
            Assert.That(clock.Beat(8), Is.EqualTo(39_500_000));

            Assert.That(clock.BeatAt(0), Is.EqualTo(-1.0));
            Assert.That(clock.BeatAt(31_000_000), Is.EqualTo(5.5));
            Assert.That(clock.BeatLength(0), Is.EqualTo(5_000_000));
            Assert.That(clock.BeatLength(25_000_000), Is.EqualTo(4_000_000));
            Assert.That(clock.BeatLength(37_000_000), Is.EqualTo(2_500_000));

            // Downbeats: seg0 -> P0=0 (5M); seg1 -> P1=4 (25M), P1+3=7 == P2 excluded; seg2 -> P2=7 (37M), P2+6=13 (52M)
            Assert.That(clock.Downbeats(52_000_000), Is.EqualTo(new[] { 5_000_000L, 25_000_000L, 37_000_000L, 52_000_000L }));

            // Half-tick rounding away from zero: BPM 320, U=4 -> L = 2_400_000_000 / 1280 = 1_875_000;
            // BPM 1600, U=1000000 -> L = 1.5 ticks -> Beat(1) rounds 1.5 -> 2, Beat(-1) rounds -1.5 -> -2.
            var halfTickClock = new StoryboardBeatClock(new[] { new StoryboardTimingPoint(0, 1600.0, 4, 1_000_000) });
            Assert.That(halfTickClock.Beat(1), Is.EqualTo(2));
            Assert.That(halfTickClock.Beat(-1), Is.EqualTo(-2));
            Assert.That(halfTickClock.BeatLength(0), Is.EqualTo(2));

            var emptyClock = new StoryboardBeatClock(Array.Empty<StoryboardTimingPoint>());
            var emptyEx = Assert.Throws<OrtbScriptException>(() => emptyClock.Beat(0));
            Assert.That(emptyEx!.ErrorCode, Is.EqualTo("script.api"));

            var zeroBpmClock = new StoryboardBeatClock(new[] { new StoryboardTimingPoint(0, 0.0, 4, 4) });
            var zeroEx = Assert.Throws<OrtbScriptException>(() => zeroBpmClock.BeatLength(0));
            Assert.That(zeroEx!.ErrorCode, Is.EqualTo("script.api"));
            Assert.Throws<OrtbScriptException>(() => zeroBpmClock.BeatAt(0));
            Assert.Throws<OrtbScriptException>(() => zeroBpmClock.Downbeats(10_000_000));
        }

        [Test]
        public void Xoshiro256StarStarIsDeterministicAndBoundToBothSbRandomAndMathRandom()
        {
            const ulong seed = 9876543210UL;
            var reference = new Xoshiro256StarStar(seed);
            double[] expected = new double[6];
            for (int i = 0; i < expected.Length; i++) expected[i] = reference.NextDouble();

            const string script = """
                if (Math.random !== sb.random) throw new Error("Math.random must equal sb.random");
                for (let i = 0; i < 6; i++) {
                  const v = (i % 2 === 0) ? sb.random() : Math.random();
                  sb.playfield.set("x", v * 1000, i * 1000);
                }
                """;

            var sb = new OrtbStoryboard { Seed = seed, Scripts = new List<string> { "scripts/rng.js" } };
            using var pkg1 = CreatePackageWithScripts(sb, ("scripts/rng.js", Encoding.UTF8.GetBytes(script)));
            var r1 = StoryboardSandbox.LoadFromOrtb(pkg1, CreateWorkedExampleChart(), useCache: false);
            Assert.That(r1.Succeeded, Is.True, r1.Error?.Message);

            var kfs = r1.Storyboard!.Tracks[0].Keyframes;
            Assert.That(kfs, Has.Count.EqualTo(6));
            for (int i = 0; i < 6; i++)
            {
                long expectedStored = (long)Math.Round(expected[i] * 1000.0 * 1000.0, MidpointRounding.AwayFromZero);
                Assert.That(kfs[i].Value, Is.EqualTo(expectedStored));
            }

            // Same seed produces identical timeline; different seed produces different values.
            using var pkg2 = CreatePackageWithScripts(sb, ("scripts/rng.js", Encoding.UTF8.GetBytes(script)));
            var r2 = StoryboardSandbox.LoadFromOrtb(pkg2, CreateWorkedExampleChart(), useCache: false);
            Assert.That(StoryboardCache.EncodeTimeline(r2.Storyboard!), Is.EqualTo(StoryboardCache.EncodeTimeline(r1.Storyboard!)));

            var diffSeedSb = new OrtbStoryboard { Seed = seed + 1, Scripts = new List<string> { "scripts/rng.js" } };
            using var pkg3 = CreatePackageWithScripts(diffSeedSb, ("scripts/rng.js", Encoding.UTF8.GetBytes(script)));
            var r3 = StoryboardSandbox.LoadFromOrtb(pkg3, CreateWorkedExampleChart(), useCache: false);
            Assert.That(r3.Storyboard!.Tracks[0].Keyframes[0].Value, Is.Not.EqualTo(kfs[0].Value));
        }

        [Test]
        public void CacheHitMissTamperFallbackAndExternalCacheWork()
        {
            var chart = CreateWorkedExampleChart();
            var sb = new OrtbStoryboard { Scripts = new List<string> { "scripts/main.js" } };
            byte[] scriptBytes = Encoding.UTF8.GetBytes("sb.playfield.set('x', 42, 0);");
            byte[] rawCbor = OrtbPackage.EncodeStoryboardCbor(sb);
            string key = StoryboardCache.ComputeKey(1, 1, 0, chart.ChartHashBytes, chart.TimelineInput(), rawCbor, new[] { scriptBytes });

            // Changing any cache key input changes the key.
            Assert.That(StoryboardCache.ComputeKey(2, 1, 0, chart.ChartHashBytes, chart.TimelineInput(), rawCbor, new[] { scriptBytes }), Is.Not.EqualTo(key));
            Assert.That(StoryboardCache.ComputeKey(1, 1, 1, chart.ChartHashBytes, chart.TimelineInput(), rawCbor, new[] { scriptBytes }), Is.Not.EqualTo(key));
            Assert.That(StoryboardCache.ComputeKey(1, 1, 0, new byte[32], chart.TimelineInput(), rawCbor, new[] { scriptBytes }), Is.Not.EqualTo(key));
            Assert.That(StoryboardCache.ComputeKey(1, 1, 0, chart.ChartHashBytes, chart.TimelineInput(), rawCbor, new[] { Encoding.UTF8.GetBytes("// other") }), Is.Not.EqualTo(key));

            // 1. External cache miss -> executes script and writes external cache -> second load hits cache.
            string extCacheDir = Path.Combine(root, "ext-cache");
            using var pkg = CreatePackageWithScripts(sb, ("scripts/main.js", scriptBytes));
            var r1 = StoryboardSandbox.LoadFromOrtb(pkg, chart, externalCacheDirectory: extCacheDir, useCache: true, writeExternalCache: true);
            Assert.That(r1.Succeeded, Is.True);
            Assert.That(r1.FromCache, Is.False);
            Assert.That(r1.CacheKey, Is.EqualTo(key));
            Assert.That(File.Exists(StoryboardCache.GetExternalCachePath(extCacheDir, key)), Is.True);

            var r2 = StoryboardSandbox.LoadFromOrtb(pkg, chart, externalCacheDirectory: extCacheDir, useCache: true);
            Assert.That(r2.Succeeded, Is.True);
            Assert.That(r2.FromCache, Is.True);
            Assert.That(r2.Storyboard!.Tracks[0].Keyframes[0].Value, Is.EqualTo(42_000));

            // 2. Package cache hit skips script execution even if script would throw.
            byte[] throwingScript = Encoding.UTF8.GetBytes("throw new Error('must not run on cache hit');");
            string throwKey = StoryboardCache.ComputeKey(1, 1, 0, chart.ChartHashBytes, chart.TimelineInput(), rawCbor, new[] { throwingScript });
            using var cachedPkg = CreatePackageWithScripts(sb, ("scripts/main.js", throwingScript));
            StoryboardCache.WriteToArchive(cachedPkg, throwKey, r1.Storyboard!);
            var hitRes = StoryboardSandbox.LoadFromOrtb(cachedPkg, chart, useCache: true);
            Assert.That(hitRes.Succeeded, Is.True, hitRes.Error?.Message);
            Assert.That(hitRes.FromCache, Is.True);

            // 3. Tampered cache falls back to running script and logs a cache.invalid warning.
            using var tamperPkg = CreatePackageWithScripts(sb, ("scripts/main.js", scriptBytes));
            tamperPkg.SetEntry(StoryboardCache.GetPackageEntryName(key), new byte[] { 0xFF, 0x00, 0x01 }, CompressionLevel.NoCompression);
            var fbRes = StoryboardSandbox.LoadFromOrtb(tamperPkg, chart, useCache: true);
            Assert.That(fbRes.Succeeded, Is.True, fbRes.Error?.Message);
            Assert.That(fbRes.FromCache, Is.False);
            Assert.That(fbRes.Warnings, Has.Some.Matches<OrtbDiagnostic>(d => d.Code == "cache.invalid"));
        }

        [Test]
        public void SandboxRemovesForbiddenGlobalsPrototypesDeepFreezesAndCapsLogs()
        {
            const string script1 = """
                const forbidden = [
                  typeof Date,
                  typeof Intl,
                  typeof Promise,
                  typeof eval,
                  typeof Function,
                  typeof ({}).toLocaleString,
                  typeof (1).toLocaleString,
                  typeof [].toLocaleString,
                  typeof "".localeCompare,
                  typeof (function() {}).constructor,
                ];
                for (let i = 0; i < forbidden.length; i++) {
                  if (forbidden[i] !== "undefined") throw new Error("Not removed at index " + i + ": " + forbidden[i]);
                }
                if (!Object.isFrozen(sb)) throw new Error("sb not frozen");
                if (!Object.isFrozen(sb.chart)) throw new Error("sb.chart not frozen");
                if (!Object.isFrozen(sb.chart.notes)) throw new Error("sb.chart.notes not frozen");
                if (!Object.isFrozen(sb.chart.notes[0])) throw new Error("sb.chart.notes[0] not frozen");
                var sharedVal = 25;
                """;
            const string script2 = """
                sb.playfield.set("x", sharedVal, 0);
                sb.playfield.pulse("y", 10, { start: 1000, attack: 100, release: 200, ease: "quadOut" });
                sb.on("hit", { types: ["tap"], judgments: ["marvelous"] }, [
                  { target: sb.event.key, channel: "glow", amount: sb.rgba(255, 0, 128), release: 5000 }
                ]);
                for (let i = 0; i < 250; i++) sb.log("L" + i + ":" + "x".repeat(600));
                """;

            var sb = new OrtbStoryboard
            {
                Scripts = new List<string> { "scripts/a.js", "scripts/b.js" },
                Tracks = new List<OrtbTrack>
                {
                    new() { Target = new OrtbTargetRef(OrtbTargetKind.Playfield), Channel = OrtbChannel.X, Keyframes = new List<OrtbKeyframe> { new(0, 0, 10_000) } }
                }
            };
            using var pkg = CreatePackageWithScripts(
                sb,
                ("scripts/a.js", Encoding.UTF8.GetBytes(script1)),
                ("scripts/b.js", Encoding.UTF8.GetBytes(script2)));

            var res = StoryboardSandbox.LoadFromOrtb(pkg, CreateWorkedExampleChart(), useCache: false);
            Assert.That(res.Succeeded, Is.True, res.Error?.Message);
            // Static keyframe (10_000) precedes script keyframe (25_000) at tick 0.
            Assert.That(res.Storyboard!.Tracks[0].Keyframes[0].Value, Is.EqualTo(10_000));
            Assert.That(res.Storyboard.Tracks[0].Keyframes[1].Value, Is.EqualTo(25_000));
            // Pulse produces +10_000 then -10_000 in Add mode.
            Assert.That(res.Storyboard.Tracks[1].Mode, Is.EqualTo(OrtbTrackMode.Add));
            Assert.That(res.Storyboard.Tracks[1].Keyframes[0].Value, Is.EqualTo(10_000));
            Assert.That(res.Storyboard.Tracks[1].Keyframes[1].Value, Is.EqualTo(-10_000));
            // Event target key index -1 preserved.
            Assert.That(res.Storyboard.Reactions[0].Effects[0].Target, Is.EqualTo(new OrtbTargetRef(OrtbTargetKind.Key, -1)));
            // Logs capped at 200 lines of 500 chars.
            Assert.That(res.ScriptLogs, Has.Count.EqualTo(200));
            Assert.That(res.ScriptLogs![0].Length, Is.EqualTo(500));
        }

        [Test]
        public void EnforcesSandboxLimitsAndMapsAllErrorCodes()
        {
            var chart = CreateWorkedExampleChart();

            OrtbLoadResult RunOne(string code, OrtbLimits? limits = null, OrtbStoryboard? customSb = null)
            {
                var sb = customSb ?? new OrtbStoryboard { Scripts = new List<string> { "scripts/test.js" } };
                using var pkg = CreatePackageWithScripts(sb, ("scripts/test.js", Encoding.UTF8.GetBytes(code)));
                return StoryboardSandbox.LoadFromOrtb(pkg, chart, limits, useCache: false);
            }

            // script.syntax with script/line/column
            var syn = RunOne("const x = ;\n");
            Assert.That(syn.Succeeded, Is.False);
            Assert.That(syn.Error!.Code, Is.EqualTo("script.syntax"));
            Assert.That(syn.Error.Script, Is.EqualTo("scripts/test.js"));
            Assert.That(syn.Error.Line, Is.EqualTo(1));

            // script.exception with script/line/column
            var exc = RunOne("\nthrow new Error('boom');");
            Assert.That(exc.Error!.Code, Is.EqualTo("script.exception"));
            Assert.That(exc.Error.Script, Is.EqualTo("scripts/test.js"));
            Assert.That(exc.Error.Line, Is.EqualTo(2));

            // script.api (unknown channel, invalid key, NaN, time > 2^53, negative duration, add on color, non-catchable)
            Assert.That(RunOne("sb.playfield.set('nope', 1);").Error!.Code, Is.EqualTo("script.api"));
            Assert.That(RunOne("sb.key(41);").Error!.Code, Is.EqualTo("script.api"));
            Assert.That(RunOne("sb.playfield.set('x', NaN);").Error!.Code, Is.EqualTo("script.api"));
            // 2^53 + 2 is the smallest IEEE 754 double strictly above 2^53 (2^53 + 1 rounds to 2^53).
            Assert.That(RunOne("sb.playfield.set('x', 1, 9007199254740994);").Error!.Code, Is.EqualTo("script.api"));
            Assert.That(RunOne("sb.playfield.set('x', 1, -9007199254740994);").Error!.Code, Is.EqualTo("script.api"));
            Assert.That(RunOne("sb.playfield.ease('x', 1, { start: 0, duration: -5 });").Error!.Code, Is.EqualTo("script.api"));
            Assert.That(RunOne("sb.key(0).add('fill', 0xff0000ff, { start: 0, duration: 10 });").Error!.Code, Is.EqualTo("script.api"));
            Assert.That(RunOne("try { sb.key(99); } catch (e) {}").Error!.Code, Is.EqualTo("script.api"));

            // asset.missing
            Assert.That(RunOne("sb.image('images/missing.png');").Error!.Code, Is.EqualTo("asset.missing"));

            // limit.statements
            var stmts = RunOne("let x = 0; while (true) { x++; }", new OrtbLimits { MaxStatements = 10_000 });
            Assert.That(stmts.Error!.Code, Is.EqualTo("limit.statements"));

            // limit.recursion
            var rec = RunOne("function f(n) { return f(n + 1); } f(0);");
            Assert.That(rec.Error!.Code, Is.EqualTo("limit.recursion"));

            // limit.memory
            var mem = RunOne("let s = 'abcdefgh'; for (let i = 0; i < 30; i++) s = s + s;", new OrtbLimits { MaxMemoryBytes = 256 * 1024 });
            Assert.That(mem.Error!.Code, Is.EqualTo("limit.memory"));

            // limit.size (single file > 512 KiB)
            var bigSingle = RunOne("//" + new string('a', OrtbLimits.DefaultMaxScriptFileBytes + 1));
            Assert.That(bigSingle.Error!.Code, Is.EqualTo("limit.size"));

            // limit.size (total across multiple scripts > 2 MiB)
            var multiSb = new OrtbStoryboard { Scripts = new List<string> { "s1.js", "s2.js", "s3.js", "s4.js", "s5.js" } };
            byte[] halfMeg = Encoding.UTF8.GetBytes("//" + new string('b', 450 * 1024));
            using (var multiPkg = CreatePackageWithScripts(multiSb, ("s1.js", halfMeg), ("s2.js", halfMeg), ("s3.js", halfMeg), ("s4.js", halfMeg), ("s5.js", halfMeg)))
            {
                var totRes = StoryboardSandbox.LoadFromOrtb(multiPkg, chart, useCache: false);
                Assert.That(totRes.Error!.Code, Is.EqualTo("limit.size"));
            }

            // limit.timeline drops entire storyboard including static storyboard.cbor data
            var staticPlusScript = new OrtbStoryboard
            {
                Scripts = new List<string> { "scripts/test.js" },
                Tracks = new List<OrtbTrack>
                {
                    new() { Target = new OrtbTargetRef(OrtbTargetKind.Playfield), Channel = OrtbChannel.X, Keyframes = new List<OrtbKeyframe> { new(0, 0, 1000) } }
                }
            };
            var tl = RunOne("for (let i = 0; i < 10; i++) sb.playfield.set('y', i, i * 10);", new OrtbLimits { MaxTotalKeyframes = 5 }, staticPlusScript);
            Assert.That(tl.Succeeded, Is.False);
            Assert.That(tl.Storyboard, Is.Null);
            Assert.That(tl.Error!.Code, Is.EqualTo("limit.timeline"));

            // format.api_version names both found and supported
            var newerApi = RunOne("", customSb: new OrtbStoryboard { ApiVersion = 2, Scripts = new List<string> { "scripts/test.js" } });
            Assert.That(newerApi.Error!.Code, Is.EqualTo("format.api_version"));
            Assert.That(newerApi.Error.Message, Does.Contain("2").And.Contain("1"));
        }
    }
}
