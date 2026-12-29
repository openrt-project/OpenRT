using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Storyboards;

namespace OpenRT.Tests.Storyboards
{
    [TestFixture]
    public class OrtbAdversarialPropertyTests
    {
        private const string ChartHashA = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        private const long Sec = TimeSpan.TicksPerSecond;
        private const long Ms = TimeSpan.TicksPerMillisecond;
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-ortb-adv-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static StoryboardChartData CreateChart(
            IReadOnlyList<StoryboardTimingPoint>? timing = null,
            IReadOnlyList<OrtmNote>? notes = null,
            IReadOnlyList<OrtmTypingSection>? typing = null) =>
            new(
                ChartHashA,
                notes ?? new[]
                {
                    new OrtmNote(5 * Sec, 0, OrtmNoteKind.Tap),
                    new OrtmNote(10 * Sec, 12, OrtmNoteKind.Hold, 2 * Sec),
                    new OrtmNote(15 * Sec, 40, OrtmNoteKind.Catch)
                },
                timing ?? new[] { new StoryboardTimingPoint(0, 120.0, 4, 4) },
                typing ?? new[] { new OrtmTypingSection(20 * Sec, 5 * Sec, "hello world") });

        private static OrtbLoadResult RunScript(
            string js,
            OrtbLimits? limits = null,
            StoryboardChartData? chart = null,
            ulong seed = 42,
            params (string Path, byte[] Content)[] extraFiles)
        {
            var sb = new OrtbStoryboard { Seed = seed, Scripts = new List<string> { "scripts/main.js" } };
            using var pkg = PackageArchive.Create();
            pkg.SetEntry(OrtbPackage.EntryName, OrtbPackage.EncodeStoryboardCbor(sb), CompressionLevel.NoCompression);
            pkg.SetEntry("scripts/main.js", Encoding.UTF8.GetBytes(js), CompressionLevel.NoCompression);
            foreach (var (path, content) in extraFiles)
                pkg.SetEntry(path, content, CompressionLevel.NoCompression);
            return StoryboardSandbox.LoadFromOrtb(pkg, chart ?? CreateChart(), limits, useCache: false);
        }

        private static byte[] BuildCraftedPng(int width, int height, bool includeIend = true)
        {
            using var ms = new MemoryStream();
            ms.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
            byte[] ihdrData = new byte[13];
            BinaryPrimitives.WriteInt32BigEndian(ihdrData.AsSpan(0, 4), width);
            BinaryPrimitives.WriteInt32BigEndian(ihdrData.AsSpan(4, 4), height);
            ihdrData[8] = 8; // bit depth
            ihdrData[9] = 6; // RGBA
            WritePngChunk(ms, "IHDR"u8, ihdrData);
            if (includeIend)
                WritePngChunk(ms, "IEND"u8, Array.Empty<byte>());
            return ms.ToArray();
        }

        private static void WritePngChunk(MemoryStream ms, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
        {
            Span<byte> buf4 = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(buf4, data.Length);
            ms.Write(buf4);
            ms.Write(type);
            ms.Write(data);
            uint crc = 0xFFFFFFFFu;
            crc = UpdateCrc32(crc, type);
            crc = UpdateCrc32(crc, data);
            BinaryPrimitives.WriteUInt32BigEndian(buf4, crc ^ 0xFFFFFFFFu);
            ms.Write(buf4);
        }

        private static uint UpdateCrc32(uint crc, ReadOnlySpan<byte> bytes)
        {
            foreach (byte b in bytes)
            {
                crc ^= b;
                for (int i = 0; i < 8; i++)
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : (crc >> 1);
            }
            return crc;
        }

        // ==================== VECTOR 1: Jint Sandbox Escape & Intrinsics Hardening ====================

        [Test]
        public void Vector1_IntrinsicsRemovalAndFunctionConstructorEscapeSurface()
        {
            const string js = """
                function check(name, cond) {
                    if (!cond) sb.log("FAIL:" + name);
                }
                check("eval_undef", typeof eval === "undefined");
                check("Function_undef", typeof Function === "undefined");
                check("Date_undef", typeof Date === "undefined");
                check("Intl_undef", typeof Intl === "undefined");
                check("Promise_undef", typeof Promise === "undefined");
                check("Temporal_undef", typeof Temporal === "undefined");
                check("Number_toLocaleString", typeof Number.prototype.toLocaleString === "undefined");
                check("Array_toLocaleString", typeof Array.prototype.toLocaleString === "undefined");
                check("Object_toLocaleString", typeof Object.prototype.toLocaleString === "undefined");
                check("String_localeCompare", typeof String.prototype.localeCompare === "undefined");
                check("String_toLocaleLowerCase", typeof String.prototype.toLocaleLowerCase === "undefined");
                check("String_toLocaleUpperCase", typeof String.prototype.toLocaleUpperCase === "undefined");
                check("BigInt_toLocaleString", typeof BigInt.prototype.toLocaleString === "undefined");
                check("TypedArray_toLocaleString", typeof Int8Array.prototype.toLocaleString === "undefined");

                check("fn_ctor", typeof (function(){}).constructor === "undefined");
                check("arrow_ctor", typeof (() => {}).constructor === "undefined");
                check("arr_ctor_ctor", typeof [].constructor.constructor === "undefined");
                check("async_fn_ctor", typeof (async function(){}).constructor === "undefined");
                check("gen_fn_ctor", typeof (function*(){}).constructor === "undefined");
                check("async_gen_fn_ctor", typeof (async function*(){}).constructor === "undefined");
                check("async_promise_escape", typeof (async function(){})() === "undefined" || typeof (async function(){})().constructor === "undefined");

                // Attempt dynamic code compilation via every constructor path and Reflect.construct
                const ctors = [
                    ["fn", (function(){}).constructor],
                    ["asyncFn", (async function(){}).constructor],
                    ["genFn", (function*(){}).constructor],
                    ["asyncGenFn", (async function*(){}).constructor],
                    ["arrow", (() => {}).constructor],
                    ["arrCtor", [].constructor.constructor]
                ];
                for (let i = 0; i < ctors.length; i++) {
                    const [label, c] = ctors[i];
                    if (typeof c === "function") {
                        try {
                            const compiled = c("return 1337");
                            sb.log("ESCAPE_COMPILED:" + label + ":" + typeof compiled);
                        } catch (e) { /* blocked by DisableStringCompilation */ }
                        if (typeof Reflect !== "undefined") {
                            try {
                                const rc = Reflect.construct(c, ["return 1337"]);
                                sb.log("ESCAPE_REFLECT:" + label + ":" + typeof rc);
                            } catch (e) { /* blocked */ }
                        }
                    }
                }
                // CLR interop / host object probes
                check("no_System", typeof System === "undefined");
                check("no_clr", typeof clr === "undefined");
                check("no_importNamespace", typeof importNamespace === "undefined");
                check("no_sb_GetType", typeof sb.GetType === "undefined");
                check("no_playfield_GetType", typeof sb.playfield.GetType === "undefined");
                check("no_fn_GetType", typeof sb.playfield.set.GetType === "undefined");
                """;

            var res = RunScript(js);
            Assert.That(res.Succeeded, Is.True, res.Error?.Message);
            Assert.That(res.ScriptLogs, Is.Empty, () => "Sandbox hardening violations: " + string.Join("; ", res.ScriptLogs ?? Array.Empty<string>()));
        }

        [Test]
        public void Vector1_FrozenSbMutationReflectProxyAndPrototypePollution()
        {
            const string js = """
                "use strict";
                function mustThrow(name, fn) {
                    try { fn(); sb.log("MUTATED:" + name); } catch (e) { /* expected TypeError */ }
                }
                mustThrow("sb_prop", () => { sb.apiVersion = 999; });
                mustThrow("sb_add", () => { sb.pwn = 1; });
                mustThrow("sb_delete", () => { delete sb.playfield; });
                mustThrow("chart_prop", () => { sb.chart.id = "deadbeef"; });
                mustThrow("chart_notes_push", () => { sb.chart.notes.push({ key: 0, type: "tap", start: 0, end: 0 }); });
                mustThrow("chart_notes_replace", () => { sb.chart.notes[0] = { key: 99 }; });
                mustThrow("chart_notes0_key", () => { sb.chart.notes[0].key = 99; });
                mustThrow("chart_timing0_bpm", () => { sb.chart.timing[0].bpm = 999; });
                mustThrow("chart_typing0_text", () => { sb.chart.typing[0].text = "pwn"; });
                mustThrow("playfield_set", () => { sb.playfield.set = function(){}; });
                mustThrow("playfield_add", () => { sb.playfield.evil = 1; });
                mustThrow("event_key_add", () => { sb.event.key.evil = 1; });

                if (typeof Reflect !== "undefined") {
                    if (Reflect.set(sb, "apiVersion", 2)) sb.log("REFLECT_SET_SB");
                    if (Reflect.set(sb.chart.notes[0], "key", 40)) sb.log("REFLECT_SET_NOTE0");
                    if (Reflect.defineProperty(sb.playfield, "evil", { value: 1 })) sb.log("REFLECT_DEF_PF");
                    if (Reflect.setPrototypeOf(sb, {})) sb.log("REFLECT_PROTO_SB");
                }
                if (sb.chart.notes[0].key !== 0) sb.log("NOTE0_CORRUPTED");
                """;

            var res = RunScript(js);
            Assert.That(res.Succeeded, Is.True, () => $"Script failed: {res.Error?.Code}: {res.Error?.Message}");
            Assert.That(res.ScriptLogs, Is.Empty, () => "Mutation/escape detected: " + string.Join("; ", res.ScriptLogs ?? Array.Empty<string>()));

            // Proxy wrapping a valid handle must NOT bypass handle table lookup (fails cleanly with script.api)
            var proxyRes = RunScript("""
                const p = new Proxy(sb.playfield, { get(t, k) { return t[k]; } });
                sb.on("note", {}, [{ target: p, channel: "x", amount: 10, release: 1000 }]);
                """);
            Assert.That(proxyRes.Succeeded, Is.False);
            Assert.That(proxyRes.Error?.Code, Is.EqualTo("script.api"));

            // Prototype pollution on Object.prototype: options lookup via Get() vs own-property check, plus cross-run isolation
            var pollRes = RunScript("""
                Object.prototype.evilProp = "polluted";
                Object.prototype.startBeat = 777;
                sb.playfield.ease("x", 10, { start: 0, duration: 1000 });
                """);
            Assert.That(pollRes.Succeeded, Is.True, () => $"Object.prototype pollution broke sb API options lookup: {pollRes.Error?.Code}: {pollRes.Error?.Message}");

            // Cross-run isolation: a fresh engine MUST NOT see Object.prototype.evilProp
            var res2 = RunScript("""if (({}).evilProp !== undefined) sb.log("CROSS_RUN_POLLUTION");""");
            Assert.That(res2.Succeeded, Is.True, res2.Error?.Message);
            Assert.That(res2.ScriptLogs, Is.Empty, "Cross-run prototype pollution leaked!");
        }

        [Test]
        public void Vector1_DeterministicSeededRandomMatchesMathRandomAndXoshiro()
        {
            var rngSeedGen = new Random(20260901);
            for (int iter = 0; iter < 50; iter++)
            {
                ulong seed = ((ulong)(uint)rngSeedGen.Next() << 32) | (uint)rngSeedGen.Next();
                const string js = """
                    if (sb.random !== Math.random) sb.log("IDENTITY_MISMATCH");
                    for (let i = 0; i < 8; i++) {
                        const r = (i % 2 === 0) ? sb.random() : Math.random();
                        sb.playfield.set("x", r * 1000, i * 1000);
                    }
                    """;
                var res = RunScript(js, seed: seed);
                Assert.That(res.Succeeded, Is.True, $"seed={seed}: {res.Error?.Message}");
                Assert.That(res.ScriptLogs, Is.Empty, $"seed={seed}: sb.random !== Math.random");

                var expectedRng = new Xoshiro256StarStar(seed);
                var kfs = res.Storyboard!.Tracks[0].Keyframes;
                Assert.That(kfs.Count, Is.EqualTo(8));
                for (int i = 0; i < 8; i++)
                {
                    long expected = (long)Math.Round(expectedRng.NextDouble() * 1000.0 * 1000.0, MidpointRounding.AwayFromZero);
                    Assert.That(kfs[i].Value, Is.EqualTo(expected), $"seed={seed}, step={i}");
                }
            }
        }

        // ==================== VECTOR 2: Sandbox & Timeline Limits ====================

        [Test]
        public void Vector2_SandboxExecutionSizeSyntaxExceptionMissingAssetAndLogCap()
        {
            // limit.statements
            var rStmt = RunScript("while (true) {}", new OrtbLimits { MaxStatements = 5_000 });
            Assert.That(rStmt.Succeeded, Is.False);
            Assert.That(rStmt.Error?.Code, Is.EqualTo("limit.statements"));

            // limit.recursion
            var rRec = RunScript("function f(n){ return f(n+1); } f(0);");
            Assert.That(rRec.Succeeded, Is.False);
            Assert.That(rRec.Error?.Code, Is.EqualTo("limit.recursion"));

            // limit.memory
            var rMem = RunScript("let s = 'A'; for (let i = 0; i < 30; i++) s += s;", new OrtbLimits { MaxMemoryBytes = 2 * 1024 * 1024 });
            Assert.That(rMem.Succeeded, Is.False);
            Assert.That(rMem.Error?.Code, Is.EqualTo("limit.memory"));

            // limit.size: > 512 KiB single file
            string bigSingle = "//" + new string('x', OrtbLimits.DefaultMaxScriptFileBytes);
            var rBigSingle = RunScript(bigSingle);
            Assert.That(rBigSingle.Succeeded, Is.False);
            Assert.That(rBigSingle.Error?.Code, Is.EqualTo("limit.size"));

            // limit.size: > 2 MiB total across 5 valid-sized files (5 * 450 KiB = 2.25 MiB)
            var multiSb = new OrtbStoryboard { Scripts = Enumerable.Range(0, 5).Select(i => $"scripts/s{i}.js").ToList() };
            using (var pkg = PackageArchive.Create())
            {
                pkg.SetEntry(OrtbPackage.EntryName, OrtbPackage.EncodeStoryboardCbor(multiSb), CompressionLevel.NoCompression);
                byte[] chunk = Encoding.UTF8.GetBytes("//" + new string('a', 450 * 1024));
                for (int i = 0; i < 5; i++)
                    pkg.SetEntry($"scripts/s{i}.js", chunk, CompressionLevel.NoCompression);
                var rBigTotal = StoryboardSandbox.LoadFromOrtb(pkg, CreateChart(), useCache: false);
                Assert.That(rBigTotal.Succeeded, Is.False);
                Assert.That(rBigTotal.Error?.Code, Is.EqualTo("limit.size"));
            }

            // script.syntax
            var rSyn = RunScript("function ( {");
            Assert.That(rSyn.Succeeded, Is.False);
            Assert.That(rSyn.Error?.Code, Is.EqualTo("script.syntax"));
            Assert.That(rSyn.Error?.Script, Is.EqualTo("scripts/main.js"));

            // script.exception
            var rExc = RunScript("throw new Error('intentional');");
            Assert.That(rExc.Succeeded, Is.False);
            Assert.That(rExc.Error?.Code, Is.EqualTo("script.exception"));
            Assert.That(rExc.Error?.Script, Is.EqualTo("scripts/main.js"));

            // asset.missing
            Assert.That(RunScript("sb.image('images/nope.png');").Error?.Code, Is.EqualTo("asset.missing"));
            Assert.That(RunScript("sb.font('fonts/nope.ttf');").Error?.Code, Is.EqualTo("asset.missing"));

            // Log cap: 200 lines x 500 chars
            var rLog = RunScript("const s = 'Z'.repeat(650); for (let i = 0; i < 250; i++) sb.log(s);");
            Assert.That(rLog.Succeeded, Is.True, rLog.Error?.Message);
            Assert.That(rLog.ScriptLogs, Is.Not.Null);
            Assert.That(rLog.ScriptLogs!.Count, Is.EqualTo(200));
            Assert.That(rLog.ScriptLogs.All(l => l.Length == 500), Is.True);
        }

        [Test]
        public void Vector2_TimelineLimitsReturnLimitTimeline()
        {
            // objects > 512
            var rObj = RunScript("for (let i = 0; i < 513; i++) sb.shape({ width: 10, height: 10, start: 0, end: 1000 });");
            Assert.That(rObj.Error?.Code, Is.EqualTo("limit.timeline"), "objects > 512");

            // text > 1024
            var rText = RunScript("sb.text({ text: 'a'.repeat(1025), start: 0, end: 1000 });");
            Assert.That(rText.Error?.Code, Is.EqualTo("limit.timeline"), "text > 1024");

            // reactions > 256
            var rReact = RunScript("for (let i = 0; i < 257; i++) sb.on('note', {}, [{ target: sb.playfield, channel: 'x', amount: 1, release: 1000 }]);");
            Assert.That(rReact.Error?.Code, Is.EqualTo("limit.timeline"), "reactions > 256");

            // effects > 16
            var rEff = RunScript("""
                const effs = [];
                for (let i = 0; i < 17; i++) effs.push({ target: sb.playfield, channel: 'x', amount: 1, release: 1000 });
                sb.on('note', {}, effs);
                """);
            Assert.That(rEff.Error?.Code, Is.EqualTo("limit.timeline"), "effects > 16");

            // tracks > 20,000 (typing section index i=0..2500 x 8 channels = 20,008 distinct tracks)
            var rTracks = RunScript("""
                const chs = ['x', 'y', 'rotation', 'scale', 'alpha', 'colorTyped', 'colorPending', 'colorCurrent'];
                for (let i = 0; i < 2501; i++) {
                    const t = sb.typing(i);
                    for (let c = 0; c < chs.length; c++) {
                        t.set(chs[c], c < 5 ? 1 : sb.rgba(255, 255, 255), 0);
                    }
                }
                """);
            Assert.That(rTracks.Error?.Code, Is.EqualTo("limit.timeline"), "tracks > 20,000");

            // keyframes > 200,000 (11 keys x 18,200 keyframes = 200,200; under 20k per track, over 200k total)
            var rKfs = RunScript("""
                for (let k = 0; k < 11; k++) {
                    const kh = sb.key(k);
                    for (let i = 0; i < 18200; i++) kh.set('x', i, i * 10);
                }
                """);
            Assert.That(rKfs.Error?.Code, Is.EqualTo("limit.timeline"), "keyframes > 200,000");
        }

        [Test]
        public void Vector2_ScriptApiValidationAndNumericBoundaryAttacks()
        {
            string[] badApiScripts =
            {
                "sb.playfield.set('x', NaN, 0);",
                "sb.playfield.set('x', Infinity, 0);",
                "sb.playfield.set('x', -Infinity, 0);",
                "sb.playfield.set('x', 1, Math.pow(2, 53) + 2);",
                "sb.playfield.pulse('x', 1, { start: Math.pow(2, 53), attack: 1, release: 1 });", // releaseStart = 2^53 + 1
                "sb.ms(900719925475);", // > 2^53 ticks
                "sb.playfield.ease('x', 1, { start: 0, duration: -1 });",
                "sb.playfield.ease('x', 1, { start: 0, beats: -0.5 });",
                "sb.key(-1);",
                "sb.key(41);",
                "sb.note(-1);",
                "sb.ring(41);",
                "sb.key(0).add('fill', sb.rgba(255, 0, 0), { start: 0, duration: 1000 });",
                "sb.key(0).pulse('fill', sb.rgba(255, 0, 0), { start: 0, release: 1000 });",
                "sb.playfield.ease('x', 1, { start: 0, startBeat: 0, duration: 1000 });",
                "sb.playfield.ease('x', 1, { start: 0, duration: 1000, beats: 1 });"
            };
            foreach (string js in badApiScripts)
            {
                var r = RunScript(js);
                Assert.That(r.Succeeded, Is.False, $"Expected script.api failure for: {js}");
                Assert.That(r.Error?.Code, Is.EqualTo("script.api"), $"Wrong code for: {js} -> {r.Error?.Message}");
            }

            // 0 BPM and empty timing points -> script.api
            var zeroBpmChart = CreateChart(timing: new[] { new StoryboardTimingPoint(0, 0.0, 4, 4) });
            var emptyTimingChart = CreateChart(timing: Array.Empty<StoryboardTimingPoint>());
            foreach (string call in new[] { "sb.beat(0);", "sb.beatAt(0);", "sb.beatLength(0);", "sb.downbeats();" })
            {
                Assert.That(RunScript(call, chart: zeroBpmChart).Error?.Code, Is.EqualTo("script.api"), $"0 BPM: {call}");
                Assert.That(RunScript(call, chart: emptyTimingChart).Error?.Code, Is.EqualTo("script.api"), $"empty timing: {call}");
            }

            // Probe ConvertChannelValue overflow at (double)long.MaxValue == 2^63:
            // 9223372036854776 * 1000.0 rounds to 2^63 == (double)long.MaxValue; (long)scaled wraps to long.MinValue!
            var rOverflow = RunScript("sb.playfield.set('rotation', 9223372036854776, 0);");
            Assert.That(rOverflow.Succeeded, Is.False,
                () => $"OVERFLOW_WRAP: positive rotation 9223372036854776 silently stored as {rOverflow.Storyboard!.Tracks[0].Keyframes[0].Value}");
            Assert.That(rOverflow.Error?.Code, Is.EqualTo("script.api"));
        }

        // ==================== VECTOR 3: CBOR & Archive All-or-Nothing Fuzz ====================

        [Test]
        public void Vector3_InvalidCborPairsVersionPngBoundsAndForwardCompat()
        {
            // 1. Path traversal in asset/script paths inside storyboard.cbor
            foreach (string badPath in new[] { "../evil.png", "a/../b.png", "/abs.png", "a\\b.png", "./x.png", "dir/" })
            {
                byte[] cbor = DeterministicCbor.Encode(w =>
                {
                    w.WriteStartMap(2);
                    w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
                    w.WriteUInt64(5); w.WriteStartArray(1);
                    w.WriteStartMap(2); w.WriteUInt64(0); w.WriteUInt64(0); w.WriteUInt64(1); w.WriteTextString(badPath); w.WriteEndMap();
                    w.WriteEndArray(); w.WriteEndMap();
                });
                var r = OrtbPackage.ReadCbor(cbor);
                Assert.That(r.Succeeded, Is.False, $"Path traversal accepted: {badPath}");
                Assert.That(r.Error!.Message, Does.StartWith("ERR_ORTB_"), $"Path={badPath}");
            }

            // 2. Negative delta after first keyframe
            byte[] negDeltaCbor = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(2);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(8); w.WriteStartArray(1);
                w.WriteStartMap(3);
                w.WriteUInt64(0); w.WriteStartArray(1); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteUInt64(0);
                w.WriteUInt64(3); w.WriteStartArray(2);
                w.WriteStartArray(3); w.WriteInt64(1000); w.WriteUInt64(0); w.WriteInt64(1000); w.WriteEndArray();
                w.WriteStartArray(3); w.WriteInt64(-1); w.WriteUInt64(0); w.WriteInt64(2000); w.WriteEndArray();
                w.WriteEndArray(); w.WriteEndMap(); w.WriteEndArray(); w.WriteEndMap();
            });
            var rNegDelta = OrtbPackage.ReadCbor(negDeltaCbor);
            Assert.That(rNegDelta.Succeeded, Is.False);
            Assert.That(rNegDelta.Error!.Message, Does.StartWith("ERR_ORTB_"));

            // 3. null color with duration > 0
            byte[] nullColorDurCbor = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(2);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(8); w.WriteStartArray(1);
                w.WriteStartMap(3);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(4); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteUInt64((ulong)OrtbChannel.Fill);
                w.WriteUInt64(3); w.WriteStartArray(1);
                w.WriteStartArray(3); w.WriteInt64(0); w.WriteUInt64(100); w.WriteNull(); w.WriteEndArray();
                w.WriteEndArray(); w.WriteEndMap(); w.WriteEndArray(); w.WriteEndMap();
            });
            var rNullCol = OrtbPackage.ReadCbor(nullColorDurCbor);
            Assert.That(rNullCol.Succeeded, Is.False);
            Assert.That(rNullCol.Error!.Message, Does.StartWith("ERR_ORTB_COLOR_NULL_INVALID"));

            // 4. Exhaustive invalid (targetKind, channel) pairs
            for (int tk = 0; tk <= 8; tk++)
            {
                var kind = (OrtbTargetKind)tk;
                for (int cid = 0; cid <= 20; cid++)
                {
                    var chInfo = OrtbChannelInfo.Get((OrtbChannel)cid);
                    if (chInfo.AcceptsTarget(kind)) continue;
                    byte[] pairCbor = DeterministicCbor.Encode(w =>
                    {
                        w.WriteStartMap(3);
                        w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
                        w.WriteUInt64(7); w.WriteStartArray(1);
                        w.WriteStartMap(5); w.WriteUInt64(0); w.WriteUInt64(2); w.WriteUInt64(5); w.WriteInt64(0);
                        w.WriteUInt64(6); w.WriteInt64(100); w.WriteUInt64(12); w.WriteUInt64(10); w.WriteUInt64(13); w.WriteUInt64(10); w.WriteEndMap();
                        w.WriteEndArray();
                        w.WriteUInt64(8); w.WriteStartArray(1);
                        w.WriteStartMap(3);
                        w.WriteUInt64(0);
                        if (tk == 8) { w.WriteStartArray(2); w.WriteUInt64(8); w.WriteUInt64(0); w.WriteEndArray(); }
                        else { w.WriteStartArray(1); w.WriteUInt64((ulong)tk); w.WriteEndArray(); }
                        w.WriteUInt64(1); w.WriteUInt64((ulong)cid);
                        w.WriteUInt64(3); w.WriteStartArray(1);
                        w.WriteStartArray(3); w.WriteInt64(0); w.WriteUInt64(0); w.WriteUInt64(0); w.WriteEndArray();
                        w.WriteEndArray(); w.WriteEndMap(); w.WriteEndArray(); w.WriteEndMap();
                    });
                    var rp = OrtbPackage.ReadCbor(pairCbor);
                    Assert.That(rp.Succeeded, Is.False, $"Accepted invalid pair ({kind}, {chInfo.Name})");
                    Assert.That(rp.Error!.Message, Does.StartWith("ERR_ORTB_CHANNEL_INVALID"));
                }
            }
        }

        [Test]
        public void Vector3_ForwardCompatReservedWarningsMajorVersionAndOversizedPng()
        {
            // Unknown minor keys + unknown object kind at index 0 + known shape at index 1 + reserved channel 21 & target 9
            byte[] forwardCbor = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(4);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(3); w.WriteEndArray();
                w.WriteUInt64(7); w.WriteStartArray(2);
                w.WriteStartMap(2); w.WriteUInt64(0); w.WriteUInt64(7); w.WriteUInt64(50); w.WriteTextString("future"); w.WriteEndMap();
                w.WriteStartMap(6); w.WriteUInt64(0); w.WriteUInt64(2); w.WriteUInt64(5); w.WriteInt64(0); w.WriteUInt64(6); w.WriteInt64(1000);
                w.WriteUInt64(12); w.WriteUInt64(64); w.WriteUInt64(13); w.WriteUInt64(64); w.WriteUInt64(99); w.WriteUInt64(123); w.WriteEndMap();
                w.WriteEndArray();
                w.WriteUInt64(8); w.WriteStartArray(3);
                // Track targeting known object index 1 (must stay valid despite index 0 being unknown)
                w.WriteStartMap(3); w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(8); w.WriteUInt64(1); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteUInt64(0); w.WriteUInt64(3); w.WriteStartArray(1);
                w.WriteStartArray(3); w.WriteInt64(0); w.WriteUInt64(0); w.WriteInt64(5000); w.WriteEndArray(); w.WriteEndArray(); w.WriteEndMap();
                // Reserved channel 21 (blur) on background
                w.WriteStartMap(3); w.WriteUInt64(0); w.WriteStartArray(1); w.WriteUInt64(2); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteUInt64(21); w.WriteUInt64(3); w.WriteStartArray(1);
                w.WriteStartArray(3); w.WriteInt64(0); w.WriteUInt64(0); w.WriteInt64(4000); w.WriteEndArray(); w.WriteEndArray(); w.WriteEndMap();
                // Reserved target 9 (shader)
                w.WriteStartMap(3); w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(9); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteUInt64(0); w.WriteUInt64(3); w.WriteStartArray(1);
                w.WriteStartArray(3); w.WriteInt64(0); w.WriteUInt64(0); w.WriteInt64(1000); w.WriteEndArray(); w.WriteEndArray(); w.WriteEndMap();
                w.WriteEndArray();
                w.WriteUInt64(77); w.WriteTextString("unknown-top-level");
                w.WriteEndMap();
            });
            var rf = OrtbPackage.ReadCbor(forwardCbor);
            Assert.That(rf.Succeeded, Is.True, rf.Error?.Message);
            Assert.That(rf.Storyboard!.Objects.Count, Is.EqualTo(2));
            Assert.That(rf.Storyboard.Objects[0].IsUnknown, Is.True);
            Assert.That(rf.Storyboard.Objects[1].Kind, Is.EqualTo(OrtbObjectKind.Shape));
            Assert.That(rf.Storyboard.Tracks.Count, Is.EqualTo(1));
            Assert.That(rf.Storyboard.Tracks[0].Target, Is.EqualTo(new OrtbTargetRef(OrtbTargetKind.Object, 1)));
            Assert.That(rf.Storyboard.UnknownKeys.ContainsKey(77), Is.True);
            Assert.That(rf.Warnings.Any(w => w.Code == "format.unknown_object"), Is.True);
            Assert.That(rf.Warnings.Any(w => w.Code == "format.reserved_channel"), Is.True);
            Assert.That(rf.Warnings.Any(w => w.Code == "format.reserved_target"), Is.True);

            // Newer major version [2, 0]
            byte[] v2Cbor = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(1);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(2); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteEndMap();
            });
            var rv2 = OrtbPackage.ReadCbor(v2Cbor);
            Assert.That(rv2.Succeeded, Is.False);
            Assert.That(rv2.Error!.Code, Is.EqualTo("format.version"));
            Assert.That(rv2.Error.Message, Does.StartWith("ERR_ORTB_VERSION_UNSUPPORTED"));

            // Crafted PNG with 4097x4097 dimensions (full IHDR+IEND)
            var imgSb = new OrtbStoryboard { Assets = new List<OrtbAsset> { new() { Kind = OrtbAssetKind.Image, Path = "images/big.png" } } };
            using (var pkg = PackageArchive.Create())
            {
                pkg.SetEntry(OrtbPackage.EntryName, OrtbPackage.EncodeStoryboardCbor(imgSb), CompressionLevel.NoCompression);
                pkg.SetEntry("images/big.png", BuildCraftedPng(4097, 4097, includeIend: true), CompressionLevel.NoCompression);
                var rPng = OrtbPackage.Read(pkg);
                Assert.That(rPng.Succeeded, Is.False, "4097x4097 PNG (IHDR+IEND) must be rejected");
                Assert.That(rPng.Error!.Code, Is.EqualTo("limit.timeline"));
                Assert.That(rPng.Error.Message, Does.StartWith("ERR_ORTB_LIMIT_EXCEEDED"));
            }

            // Crafted PNG header-only (IHDR 4097x4097 without IEND)
            using (var pkg = PackageArchive.Create())
            {
                pkg.SetEntry(OrtbPackage.EntryName, OrtbPackage.EncodeStoryboardCbor(imgSb), CompressionLevel.NoCompression);
                pkg.SetEntry("images/big.png", BuildCraftedPng(4097, 4097, includeIend: false), CompressionLevel.NoCompression);
                var rPngTrunc = OrtbPackage.Read(pkg);
                Assert.That(rPngTrunc.Succeeded, Is.False, "4097x4097 header-only PNG must be rejected");
                Assert.That(rPngTrunc.Error!.Code, Is.EqualTo("limit.timeline"));
            }
        }

        [Test]
        public void Vector3_Seeded250MutatedCborAndZipArchiveFuzzHasZeroUnhandledExceptions()
        {
            var baseSb = new OrtbStoryboard
            {
                Name = "fuzz-base",
                Seed = 123,
                Assets = new List<OrtbAsset> { new() { Kind = OrtbAssetKind.Image, Path = "images/a.png" } },
                Objects = new List<OrtbObject>
                {
                    new() { Kind = OrtbObjectKind.Shape, StartTicks = 0, EndTicks = 10 * Sec, Width = 64, Height = 64 }
                },
                Tracks = new List<OrtbTrack>
                {
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Playfield),
                        Channel = OrtbChannel.X,
                        Keyframes = new List<OrtbKeyframe> { new(0, 1000, 5000, OrtbEase.CubicOut), new(2000, 500, -1000, OrtbEase.Linear) }
                    }
                },
                Reactions = new List<OrtbReaction>
                {
                    new()
                    {
                        Trigger = OrtbTrigger.Hit,
                        Keys = new List<byte> { 0, 12 },
                        Effects = new List<OrtbEffect> { new() { Target = new OrtbTargetRef(OrtbTargetKind.Key, -1), Channel = OrtbChannel.Scale, Amount = 150, ReleaseTicks = 1000 } }
                    }
                }
            };
            byte[] validCbor = OrtbPackage.EncodeStoryboardCbor(baseSb);
            byte[] validZip;
            using (var ms = new MemoryStream())
            {
                using (var z = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
                {
                    var e1 = z.CreateEntry(OrtbPackage.EntryName, CompressionLevel.NoCompression);
                    using (var s = e1.Open()) s.Write(validCbor);
                    var e2 = z.CreateEntry("images/a.png", CompressionLevel.NoCompression);
                    using (var s = e2.Open()) s.Write(BuildCraftedPng(16, 16));
                }
                validZip = ms.ToArray();
            }

            var rng = new Random(20260903);
            var unhandled = new List<string>();
            for (int i = 0; i < 250; i++)
            {
                byte[] mutatedCbor = MutateBytes(validCbor, rng, i);
                try
                {
                    var res = OrtbPackage.ReadCbor(mutatedCbor);
                    if (!res.Succeeded)
                    {
                        Assert.That(res.Storyboard, Is.Null, $"All-or-nothing violated on CBOR fuzz #{i}");
                        Assert.That(res.Error, Is.Not.Null, $"Missing error on CBOR fuzz #{i}");
                    }
                }
                catch (Exception ex)
                {
                    unhandled.Add($"CBOR#{i}: {ex.GetType().Name}: {ex.Message}");
                }

                byte[] mutatedZip = MutateBytes(validZip, rng, i + 1000);
                try
                {
                    using var zs = new MemoryStream(mutatedZip, writable: false);
                    var zres = OrtbPackage.Read(zs);
                    if (!zres.Succeeded)
                    {
                        Assert.That(zres.Storyboard, Is.Null, $"All-or-nothing violated on ZIP fuzz #{i}");
                        Assert.That(zres.Error, Is.Not.Null, $"Missing error on ZIP fuzz #{i}");
                    }
                }
                catch (InvalidDataException ex) when (ex.Message.StartsWith("ERR_ORTB_", StringComparison.Ordinal))
                {
                    // Allowed per contract
                }
                catch (Exception ex)
                {
                    unhandled.Add($"ZIP#{i}: {ex.GetType().Name}: {ex.Message}");
                }
            }

            // Explicit ZIP entry path traversal attack through OrtbPackage.Read(Stream)
            using (var ms = new MemoryStream())
            {
                using (var z = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
                {
                    var e = z.CreateEntry("../escape.txt", CompressionLevel.NoCompression);
                    using var s = e.Open();
                    s.Write("evil"u8);
                }
                ms.Position = 0;
                try
                {
                    var r = OrtbPackage.Read(ms);
                    Assert.That(r.Succeeded, Is.False);
                }
                catch (InvalidDataException ex) when (ex.Message.StartsWith("ERR_ORTB_", StringComparison.Ordinal)) { }
                catch (Exception ex)
                {
                    unhandled.Add($"ZIP_TRAVERSAL: {ex.GetType().Name}: {ex.Message}");
                }
            }

            Assert.That(unhandled, Is.Empty, () => $"Unhandled exceptions ({unhandled.Count}): first 5 -> {string.Join(" | ", unhandled.Take(5))}");
        }

        private static byte[] MutateBytes(byte[] src, Random rng, int modeSeed)
        {
            byte[] copy = (byte[])src.Clone();
            int op = modeSeed % 6;
            if (op == 0 && copy.Length > 1)
            {
                // Single or multi bit flip
                int flips = 1 + rng.Next(4);
                for (int f = 0; f < flips; f++)
                    copy[rng.Next(copy.Length)] ^= (byte)(1 << rng.Next(8));
            }
            else if (op == 1 && copy.Length > 2)
            {
                // Truncation
                Array.Resize(ref copy, rng.Next(1, copy.Length));
            }
            else if (op == 2)
            {
                // Inject indefinite-length markers / special CBOR bytes (0x9F, 0xBF, 0xFF, 0xF9, 0xFA, 0xFB)
                byte[] specials = { 0x9F, 0xBF, 0x7F, 0x5F, 0xFF, 0xF9, 0xFB, 0x1B, 0x3B, 0xD8 };
                int pos = rng.Next(copy.Length);
                copy[pos] = specials[rng.Next(specials.Length)];
            }
            else if (op == 3)
            {
                // Deeply nested CBOR arrays (depth > MaxCborDepth)
                byte[] deep = new byte[20];
                Array.Fill(deep, (byte)0x81);
                deep[^1] = 0x00;
                return deep;
            }
            else if (op == 4)
            {
                // Random garbage buffer
                byte[] junk = new byte[rng.Next(0, 64)];
                rng.NextBytes(junk);
                return junk;
            }
            else
            {
                // Append trailing garbage
                Array.Resize(ref copy, copy.Length + 1 + rng.Next(8));
                copy[^1] = (byte)rng.Next(256);
            }
            return copy;
        }

        // ==================== VECTOR 4: Cache Key & Tamper Fallback ====================

        [Test]
        public void Vector4_CacheKeyChangesOnEverySingleBitFlipAndScriptOrdering()
        {
            byte[] chartHash = Convert.FromHexString(ChartHashA);
            byte[] input = CreateChart().TimelineInput();
            byte[] cbor = OrtbPackage.EncodeStoryboardCbor(new OrtbStoryboard { Scripts = new List<string> { "a.js", "b.js" } });
            byte[] s1 = Encoding.UTF8.GetBytes("sb.playfield.set('x', 1, 0);");
            byte[] s2 = Encoding.UTF8.GetBytes("sb.playfield.set('y', 2, 0);");

            string baseline = StoryboardCache.ComputeKey(1, 1, 0, chartHash, input, cbor, new[] { s1, s2 });
            Assert.That(StoryboardCache.IsValidKey(baseline), Is.True);

            // Flip 1 bit in apiVersion
            for (int b = 0; b < 32; b++)
                Assert.That(StoryboardCache.ComputeKey(1u ^ (1u << b), 1, 0, chartHash, input, cbor, new[] { s1, s2 }), Is.Not.EqualTo(baseline), $"apiVersion bit {b}");

            // Flip 1 bit in major / minor version
            for (int b = 0; b < 16; b++)
            {
                Assert.That(StoryboardCache.ComputeKey(1, (ushort)(1 ^ (1 << b)), 0, chartHash, input, cbor, new[] { s1, s2 }), Is.Not.EqualTo(baseline), $"major bit {b}");
                Assert.That(StoryboardCache.ComputeKey(1, 1, (ushort)(0 ^ (1 << b)), chartHash, input, cbor, new[] { s1, s2 }), Is.Not.EqualTo(baseline), $"minor bit {b}");
            }

            // Flip 1 bit in chartHash (sample every byte)
            for (int i = 0; i < chartHash.Length; i++)
            {
                byte[] h = (byte[])chartHash.Clone();
                h[i] ^= (byte)(1 << (i % 8));
                Assert.That(StoryboardCache.ComputeKey(1, 1, 0, h, input, cbor, new[] { s1, s2 }), Is.Not.EqualTo(baseline), $"chartHash byte {i}");
            }

            // Flip 1 bit in what is read of the chart (every byte)
            for (int i = 0; i < input.Length; i++)
            {
                byte[] flipped = (byte[])input.Clone();
                flipped[i] ^= 1;
                Assert.That(StoryboardCache.ComputeKey(1, 1, 0, chartHash, flipped, cbor, new[] { s1, s2 }), Is.Not.EqualTo(baseline), $"chart byte {i}");
            }

            // Flip 1 bit in storyboard.cbor (every byte)
            for (int i = 0; i < cbor.Length; i++)
            {
                byte[] c = (byte[])cbor.Clone();
                c[i] ^= 1;
                Assert.That(StoryboardCache.ComputeKey(1, 1, 0, chartHash, input, c, new[] { s1, s2 }), Is.Not.EqualTo(baseline), $"cbor byte {i}");
            }

            // Flip 1 bit in script bytes, swap order, and length-prefix boundary split
            byte[] s1Flip = (byte[])s1.Clone();
            s1Flip[0] ^= 1;
            Assert.That(StoryboardCache.ComputeKey(1, 1, 0, chartHash, input, cbor, new[] { s1Flip, s2 }), Is.Not.EqualTo(baseline), "script bit flip");
            Assert.That(StoryboardCache.ComputeKey(1, 1, 0, chartHash, input, cbor, new[] { s2, s1 }), Is.Not.EqualTo(baseline), "script order swap");
            Assert.That(
                StoryboardCache.ComputeKey(1, 1, 0, chartHash, input, cbor, new[] { "ab"u8.ToArray(), "c"u8.ToArray() }),
                Is.Not.EqualTo(StoryboardCache.ComputeKey(1, 1, 0, chartHash, input, cbor, new[] { "a"u8.ToArray(), "bc"u8.ToArray() })),
                "length-prefix framing");
        }

        [Test]
        public void Vector4_TamperedOrCorruptCacheFallsBackCleanlyToScriptExecution()
        {
            var chart = CreateChart();
            byte[] scriptBytes = Encoding.UTF8.GetBytes("sb.playfield.set('x', 42, 0);");
            var inputSb = new OrtbStoryboard { Scripts = new List<string> { "scripts/main.js" } };
            byte[] rawCbor = OrtbPackage.EncodeStoryboardCbor(inputSb);
            string key = StoryboardCache.ComputeKey(1, 1, 0, chart.ChartHashBytes, chart.TimelineInput(), rawCbor, new[] { scriptBytes });
            string cacheEntry = StoryboardCache.GetPackageEntryName(key);

            // Cache with scripts key (6) illegally present
            byte[] illegalScriptsCache = OrtbPackage.EncodeStoryboardCbor(
                new OrtbStoryboard { Scripts = new List<string> { "scripts/main.js" } }, omitScripts: false);
            // Cache with invalid version [2, 0]
            byte[] badVersionCache = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(1); w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(2); w.WriteUInt64(0); w.WriteEndArray(); w.WriteEndMap();
            });
            // Cache with missing asset
            byte[] missingAssetCache = OrtbPackage.EncodeStoryboardCbor(
                new OrtbStoryboard { Assets = new List<OrtbAsset> { new() { Kind = OrtbAssetKind.Image, Path = "images/ghost.png" } } }, omitScripts: true);

            byte[][] tamperedPayloads =
            {
                Array.Empty<byte>(),
                new byte[] { 0xFF, 0x01, 0x02, 0x03 },
                DeterministicCbor.Encode(w => { w.WriteStartArray(1); w.WriteUInt64(1); w.WriteEndArray(); }),
                illegalScriptsCache,
                badVersionCache,
                missingAssetCache
            };

            for (int i = 0; i < tamperedPayloads.Length; i++)
            {
                using var pkg = PackageArchive.Create();
                pkg.SetEntry(OrtbPackage.EntryName, rawCbor, CompressionLevel.NoCompression);
                pkg.SetEntry("scripts/main.js", scriptBytes, CompressionLevel.NoCompression);
                pkg.SetEntry(cacheEntry, tamperedPayloads[i], CompressionLevel.NoCompression);

                var res = StoryboardSandbox.LoadFromOrtb(pkg, chart, useCache: true);
                Assert.That(res.Succeeded, Is.True, $"Tamper case {i} failed instead of falling back: {res.Error?.Message}");
                Assert.That(res.FromCache, Is.False, $"Tamper case {i} used tampered cache!");
                Assert.That(res.Warnings.Any(w => w.Code == "cache.invalid"), Is.True, $"Tamper case {i} missing cache.invalid warning");
                Assert.That(res.Storyboard!.Tracks.Count, Is.EqualTo(1));
                Assert.That(res.Storyboard.Tracks[0].Keyframes[0].Value, Is.EqualTo(42_000));
            }

            // Also verify tampered external cache falls back cleanly
            string extCacheDir = Path.Combine(root, "extcache");
            Directory.CreateDirectory(extCacheDir);
            File.WriteAllBytes(StoryboardCache.GetExternalCachePath(extCacheDir, key), new byte[] { 0xBF, 0xFF });
            using (var pkg = PackageArchive.Create())
            {
                pkg.SetEntry(OrtbPackage.EntryName, rawCbor, CompressionLevel.NoCompression);
                pkg.SetEntry("scripts/main.js", scriptBytes, CompressionLevel.NoCompression);
                var res = StoryboardSandbox.LoadFromOrtb(pkg, chart, externalCacheDirectory: extCacheDir, useCache: true);
                Assert.That(res.Succeeded, Is.True, res.Error?.Message);
                Assert.That(res.FromCache, Is.False);
                Assert.That(res.Warnings.Any(w => w.Code == "cache.invalid"), Is.True);
            }
        }

        // ==================== VECTOR 5: Evaluator Determinism, Oracle, Alloc & Concurrency ====================

        [Test]
        public void Vector5_200SeededRandomTimelinesMatchOracleAndSeekBitExact()
        {
            for (int seed = 0; seed < 200; seed++)
            {
                var rng = new Random(20260905 + seed);
                var sb = BuildRandomTimeline(rng, out var chartEvents, out var liveEvents);
                var evaluator = new StoryboardEvaluator(sb, typingSectionCount: 2);

                // Build sorted log AND randomly shuffled (out-of-order) log
                var sortedLog = new StoryboardInputLog(chartEvents, initialLiveCapacity: Math.Max(8, liveEvents.Count));
                var shuffledLog = new StoryboardInputLog(chartEvents, initialLiveCapacity: 4); // force resize during out-of-order insert
                foreach (var ev in liveEvents.OrderBy(e => e.TimeTicks))
                    sortedLog.Append(ev);
                var perm = liveEvents.OrderBy(_ => rng.Next()).ToList();
                foreach (var ev in perm)
                    shuffledLog.Append(ev);

                // Sample 10 timestamps across [-1s, 12s]
                long[] times = new long[10];
                for (int i = 0; i < times.Length; i++)
                    times[i] = rng.Next(-1000, 12000) * Ms;

                var stateFwd = evaluator.CreateFrameState();
                var stateBwd = evaluator.CreateFrameState();
                var stateOob = evaluator.CreateFrameState();
                var fwdPfX = new int[times.Length];
                var fwdKeyScale = new int[times.Length];
                var fwdKeyFill = new OrtbColorState[times.Length];

                for (int i = 0; i < times.Length; i++)
                {
                    evaluator.Evaluate(times[i], sortedLog, stateFwd);
                    fwdPfX[i] = BitConverter.SingleToInt32Bits(stateFwd.Playfield.X);
                    fwdKeyScale[i] = BitConverter.SingleToInt32Bits(stateFwd.Keys[5].Scale);
                    fwdKeyFill[i] = stateFwd.Keys[5].Fill;

                    // Compare against independent brute-force oracle
                    float oraclePfX = OracleEvalNumeric(sb, OrtbTargetKind.Playfield, 0, OrtbChannel.X, times[i], chartEvents, sortedLog.LiveEvents.ToArray());
                    float oracleK5Scale = OracleEvalNumeric(sb, OrtbTargetKind.Key, 5, OrtbChannel.Scale, times[i], chartEvents, sortedLog.LiveEvents.ToArray());
                    OrtbColorState oracleK5Fill = OracleEvalColor(sb, OrtbTargetKind.Key, 5, OrtbChannel.Fill, times[i], chartEvents, sortedLog.LiveEvents.ToArray());

                    Assert.That(stateFwd.Playfield.X, Is.EqualTo(oraclePfX).Within(1e-3f), $"seed={seed} t={times[i]} Playfield.X");
                    Assert.That(stateFwd.Keys[5].Scale, Is.EqualTo(oracleK5Scale).Within(1e-3f), $"seed={seed} t={times[i]} Key[5].Scale");
                    AssertColorClose(stateFwd.Keys[5].Fill, oracleK5Fill, $"seed={seed} t={times[i]} Key[5].Fill");
                }

                // Backward seek & out-of-order log must be bit-identical
                for (int i = times.Length - 1; i >= 0; i--)
                {
                    evaluator.Evaluate(times[i], sortedLog, stateBwd);
                    Assert.That(BitConverter.SingleToInt32Bits(stateBwd.Playfield.X), Is.EqualTo(fwdPfX[i]), $"Backward seek mismatch Playfield.X seed={seed} i={i}");
                    Assert.That(BitConverter.SingleToInt32Bits(stateBwd.Keys[5].Scale), Is.EqualTo(fwdKeyScale[i]), $"Backward seek mismatch Key[5].Scale seed={seed} i={i}");
                    Assert.That(stateBwd.Keys[5].Fill, Is.EqualTo(fwdKeyFill[i]), $"Backward seek mismatch Key[5].Fill seed={seed} i={i}");

                    evaluator.Evaluate(times[i], shuffledLog, stateOob);
                    Assert.That(BitConverter.SingleToInt32Bits(stateOob.Playfield.X), Is.EqualTo(fwdPfX[i]), $"Out-of-order log mismatch Playfield.X seed={seed} i={i}");
                    Assert.That(BitConverter.SingleToInt32Bits(stateOob.Keys[5].Scale), Is.EqualTo(fwdKeyScale[i]), $"Out-of-order log mismatch Key[5].Scale seed={seed} i={i}");
                    Assert.That(stateOob.Keys[5].Fill, Is.EqualTo(fwdKeyFill[i]), $"Out-of-order log mismatch Key[5].Fill seed={seed} i={i}");
                }
            }
        }

        private static OrtbStoryboard BuildRandomTimeline(Random rng, out List<OrtbInputEvent> chartEvents, out List<OrtbInputEvent> liveEvents)
        {
            var sb = new OrtbStoryboard();
            sb.Objects.Add(new OrtbObject { Kind = OrtbObjectKind.Shape, StartTicks = 1 * Sec, EndTicks = 8 * Sec, Width = 50, Height = 50 });

            // Playfield.X: 2 set tracks (interrupting & equal-start) + 2 add tracks
            for (int tr = 0; tr < 2; tr++)
            {
                var setT = new OrtbTrack { Target = new OrtbTargetRef(OrtbTargetKind.Playfield), Channel = OrtbChannel.X, Mode = OrtbTrackMode.Set };
                long cur = rng.Next(-500, 1000) * Ms;
                int n = rng.Next(2, 6);
                for (int k = 0; k < n; k++)
                {
                    if (k > 0) cur += rng.Next(0, 1500) * Ms; // 0 allows equal-start tiebreak
                    long dur = rng.Next(0, 4) == 0 ? 0 : rng.Next(100, 2500) * Ms;
                    setT.Keyframes.Add(new OrtbKeyframe(cur, dur, rng.Next(-200_000, 200_000), (OrtbEase)rng.Next(0, 16)));
                }
                sb.Tracks.Add(setT);

                var addT = new OrtbTrack { Target = new OrtbTargetRef(OrtbTargetKind.Playfield), Channel = OrtbChannel.X, Mode = OrtbTrackMode.Add };
                cur = rng.Next(0, 1500) * Ms;
                for (int k = 0; k < rng.Next(2, 6); k++)
                {
                    if (k > 0) cur += rng.Next(0, 1200) * Ms;
                    long dur = rng.Next(0, 4) == 0 ? 0 : rng.Next(50, 2000) * Ms;
                    addT.Keyframes.Add(new OrtbKeyframe(cur, dur, rng.Next(-50_000, 50_000), (OrtbEase)rng.Next(0, 16)));
                }
                sb.Tracks.Add(addT);
            }

            // Key Scale (wildcard + key 5) & Key Fill (color set with occasional null reset)
            var kScaleWild = new OrtbTrack { Target = new OrtbTargetRef(OrtbTargetKind.Key), Channel = OrtbChannel.Scale, Mode = OrtbTrackMode.Set };
            kScaleWild.Keyframes.Add(new OrtbKeyframe(rng.Next(0, 3000) * Ms, rng.Next(0, 1500) * Ms, rng.Next(500, 2500), (OrtbEase)rng.Next(0, 16)));
            sb.Tracks.Add(kScaleWild);

            var kScale5 = new OrtbTrack { Target = new OrtbTargetRef(OrtbTargetKind.Key, 5), Channel = OrtbChannel.Scale, Mode = OrtbTrackMode.Set };
            long ksT = rng.Next(0, 2000) * Ms;
            for (int k = 0; k < 3; k++)
            {
                if (k > 0) ksT += rng.Next(0, 2000) * Ms;
                kScale5.Keyframes.Add(new OrtbKeyframe(ksT, rng.Next(0, 1500) * Ms, rng.Next(200, 3000), (OrtbEase)rng.Next(0, 16)));
            }
            sb.Tracks.Add(kScale5);

            var kFill5 = new OrtbTrack { Target = new OrtbTargetRef(OrtbTargetKind.Key, 5), Channel = OrtbChannel.Fill, Mode = OrtbTrackMode.Set };
            long kfT = rng.Next(0, 2000) * Ms;
            for (int k = 0; k < 4; k++)
            {
                if (k > 0) kfT += rng.Next(0, 2000) * Ms;
                bool clear = rng.Next(0, 4) == 0;
                long dur = clear ? 0 : rng.Next(0, 1500) * Ms;
                long? val = clear ? null : (long)(uint)rng.Next();
                kFill5.Keyframes.Add(new OrtbKeyframe(kfT, dur, val, (OrtbEase)rng.Next(0, 16)));
            }
            sb.Tracks.Add(kFill5);

            // Numeric & Color reactions (both chart Note and live Hit with event-key -1)
            sb.Reactions.Add(new OrtbReaction
            {
                Trigger = OrtbTrigger.Note,
                Keys = new List<byte> { 5, 12 },
                Effects = new List<OrtbEffect>
                {
                    new() { Target = new OrtbTargetRef(OrtbTargetKind.Playfield), Channel = OrtbChannel.X, Amount = rng.Next(-20_000, 20_000), AttackTicks = rng.Next(0, 400) * Ms, HoldTicks = rng.Next(0, 400) * Ms, ReleaseTicks = rng.Next(100, 800) * Ms, Ease = (OrtbEase)rng.Next(0, 16) },
                    new() { Target = new OrtbTargetRef(OrtbTargetKind.Key, -1), Channel = OrtbChannel.Fill, Amount = (long)(uint)rng.Next(), AttackTicks = rng.Next(0, 300) * Ms, HoldTicks = rng.Next(0, 300) * Ms, ReleaseTicks = rng.Next(100, 800) * Ms, Ease = (OrtbEase)rng.Next(0, 16) }
                }
            });
            sb.Reactions.Add(new OrtbReaction
            {
                Trigger = OrtbTrigger.Hit,
                Judgments = new List<byte> { 0, 1 },
                FromTicks = 500 * Ms,
                UntilTicks = 10_000 * Ms,
                Effects = new List<OrtbEffect>
                {
                    new() { Target = new OrtbTargetRef(OrtbTargetKind.Key, -1), Channel = OrtbChannel.Scale, Amount = rng.Next(-500, 1000), AttackTicks = rng.Next(0, 300) * Ms, HoldTicks = rng.Next(0, 300) * Ms, ReleaseTicks = rng.Next(100, 800) * Ms, Ease = (OrtbEase)rng.Next(0, 16) },
                    new() { Target = new OrtbTargetRef(OrtbTargetKind.Key, -1), Channel = OrtbChannel.Fill, Amount = (long)(uint)rng.Next(), AttackTicks = rng.Next(0, 300) * Ms, HoldTicks = rng.Next(0, 300) * Ms, ReleaseTicks = rng.Next(100, 800) * Ms, Ease = (OrtbEase)rng.Next(0, 16) }
                }
            });

            chartEvents = new List<OrtbInputEvent>();
            for (int i = 0; i < 6; i++)
                chartEvents.Add(new OrtbInputEvent(rng.Next(0, 10_000) * Ms, OrtbTrigger.Note, rng.Next(0, 2) == 0 ? 5 : 12, OrtmNoteKind.Tap));

            liveEvents = new List<OrtbInputEvent>();
            var usedTicks = new HashSet<long>();
            for (int i = 0; i < 8; i++)
            {
                long lt;
                do { lt = rng.Next(0, 11_000) * Ms; } while (!usedTicks.Add(lt));
                liveEvents.Add(new OrtbInputEvent(lt, OrtbTrigger.Hit, rng.Next(0, 2) == 0 ? 5 : 12, OrtmNoteKind.Tap, (byte)rng.Next(0, 3)));
            }
            return sb;
        }

        private static float OracleEvalNumeric(
            OrtbStoryboard sb, OrtbTargetKind kind, int targetIdx, OrtbChannel ch, long t,
            IReadOnlyList<OrtbInputEvent> chartEvs, IReadOnlyList<OrtbInputEvent> liveEvs)
        {
            var info = OrtbChannelInfo.Get(ch);
            // 1. Collect all set keyframes matching target/channel in file order, then stable-sort by StartTicks
            var setKfs = new List<(OrtbKeyframe Kf, int Order)>();
            var addKfs = new List<OrtbKeyframe>();
            int ord = 0;
            foreach (var tr in sb.Tracks)
            {
                if (tr.Channel != ch || !TargetMatches(tr.Target, kind, targetIdx, -1)) continue;
                foreach (var kf in tr.Keyframes)
                {
                    if (tr.Mode == OrtbTrackMode.Set) setKfs.Add((kf, ord++));
                    else addKfs.Add(kf);
                }
            }
            setKfs.Sort((a, b) => a.Kf.StartTicks != b.Kf.StartTicks ? a.Kf.StartTicks.CompareTo(b.Kf.StartTicks) : a.Order.CompareTo(b.Order));

            // 2. Step through set keyframes sequentially to compute exact start value of each
            double val = info.DefaultValue ?? 0L;
            double curStartVal = val;
            OrtbKeyframe? current = null;
            foreach (var (kf, _) in setKfs)
            {
                if (kf.StartTicks > t) break;
                double valAtStart = current is null ? (info.DefaultValue ?? 0L) : EvalSetNum(current.Value, curStartVal, kf.StartTicks);
                curStartVal = valAtStart;
                current = kf;
            }
            if (current is not null)
                val = EvalSetNum(current.Value, curStartVal, t);

            // 3. Brute-force sum of every add keyframe
            foreach (var kf in addKfs)
            {
                if (t < kf.StartTicks) continue;
                double p = StoryboardEasing.ComputeProgress(t, kf.StartTicks, kf.DurationTicks);
                val += (kf.Value ?? 0L) * StoryboardEasing.Evaluate(kf.Ease, p);
            }

            // 4. Brute-force sum of every matching reaction envelope
            var allEvs = MergeEventsInOrder(chartEvs, liveEvs);
            foreach (var ev in allEvs)
            {
                if (t < ev.TimeTicks) continue;
                foreach (var r in sb.Reactions)
                {
                    if (!OracleReactionMatches(r, ev)) continue;
                    foreach (var eff in r.Effects)
                    {
                        if (eff.Channel != ch || !TargetMatches(eff.Target, kind, targetIdx, ev.KeyNumber)) continue;
                        double env = OracleEnvelope(t - ev.TimeTicks, eff);
                        val += eff.Amount * env;
                    }
                }
            }

            // 5. Clamp & convert thousandths
            if (info.MinValue != long.MinValue && val < info.MinValue) val = info.MinValue;
            if (info.MaxValue != long.MaxValue && val > info.MaxValue) val = info.MaxValue;
            return (float)(val / 1000.0);
        }

        private static OrtbColorState OracleEvalColor(
            OrtbStoryboard sb, OrtbTargetKind kind, int targetIdx, OrtbChannel ch, long t,
            IReadOnlyList<OrtbInputEvent> chartEvs, IReadOnlyList<OrtbInputEvent> liveEvs)
        {
            var setKfs = new List<(OrtbKeyframe Kf, int Order)>();
            int ord = 0;
            foreach (var tr in sb.Tracks)
            {
                if (tr.Channel != ch || tr.Mode != OrtbTrackMode.Set || !TargetMatches(tr.Target, kind, targetIdx, -1)) continue;
                foreach (var kf in tr.Keyframes) setKfs.Add((kf, ord++));
            }
            setKfs.Sort((a, b) => a.Kf.StartTicks != b.Kf.StartTicks ? a.Kf.StartTicks.CompareTo(b.Kf.StartTicks) : a.Order.CompareTo(b.Order));

            OrtbColorState col = OrtbColorState.None;
            OrtbColorState curStart = OrtbColorState.None;
            OrtbKeyframe? current = null;
            foreach (var (kf, _) in setKfs)
            {
                if (kf.StartTicks > t) break;
                curStart = current is null ? OrtbColorState.None : EvalSetCol(current.Value, curStart, kf.StartTicks);
                current = kf;
            }
            if (current is not null)
                col = EvalSetCol(current.Value, curStart, t);

            foreach (var ev in MergeEventsInOrder(chartEvs, liveEvs))
            {
                if (t < ev.TimeTicks) continue;
                foreach (var r in sb.Reactions)
                {
                    if (!OracleReactionMatches(r, ev)) continue;
                    foreach (var eff in r.Effects)
                    {
                        if (eff.Channel != ch || !TargetMatches(eff.Target, kind, targetIdx, ev.KeyNumber)) continue;
                        double env = OracleEnvelope(t - ev.TimeTicks, eff);
                        if (env != 0.0)
                            col = col.BlendToward((uint)eff.Amount, (float)env);
                    }
                }
            }
            return col;
        }

        private static double EvalSetNum(OrtbKeyframe kf, double startVal, long t)
        {
            double endVal = kf.Value ?? 0L;
            if (kf.DurationTicks <= 0) return endVal;
            double p = StoryboardEasing.ComputeProgress(t, kf.StartTicks, kf.DurationTicks);
            if (p <= 0.0) return startVal;
            if (p >= 1.0) return endVal;
            return startVal + (endVal - startVal) * StoryboardEasing.Evaluate(kf.Ease, p);
        }

        private static OrtbColorState EvalSetCol(OrtbKeyframe kf, OrtbColorState startCol, long t)
        {
            OrtbColorState endCol = kf.Value.HasValue ? OrtbColorState.FromRgba((uint)kf.Value.Value) : OrtbColorState.None;
            if (kf.DurationTicks <= 0 || !kf.Value.HasValue) return endCol;
            double p = StoryboardEasing.ComputeProgress(t, kf.StartTicks, kf.DurationTicks);
            if (p <= 0.0) return startCol;
            if (p >= 1.0) return endCol;
            double e = StoryboardEasing.Evaluate(kf.Ease, p);
            if (e == 0.0) return startCol;
            if (e == 1.0) return endCol;
            return OrtbColorState.Lerp(in startCol, in endCol, (float)e);
        }

        private static bool TargetMatches(OrtbTargetRef target, OrtbTargetKind kind, int targetIdx, int evKey)
        {
            if (target.Kind != kind) return false;
            if (kind is OrtbTargetKind.Playfield or OrtbTargetKind.Camera or OrtbTargetKind.Background or OrtbTargetKind.Hud) return true;
            if (target.Index is null) return true;
            if (target.Index.Value == -1) return evKey == targetIdx;
            return target.Index.Value == targetIdx;
        }

        private static bool OracleReactionMatches(OrtbReaction r, OrtbInputEvent ev)
        {
            if (r.Trigger != ev.Trigger) return false;
            if (r.FromTicks.HasValue && ev.TimeTicks < r.FromTicks.Value) return false;
            if (r.UntilTicks.HasValue && ev.TimeTicks >= r.UntilTicks.Value) return false;
            if (r.Keys != null && (ev.KeyNumber < 0 || !r.Keys.Contains((byte)ev.KeyNumber))) return false;
            if (r.NoteTypes != null && (!ev.NoteType.HasValue || !r.NoteTypes.Contains(ev.NoteType.Value))) return false;
            if (r.Judgments != null && (!ev.JudgmentId.HasValue || !r.Judgments.Contains(ev.JudgmentId.Value))) return false;
            return true;
        }

        private static double OracleEnvelope(long elapsed, OrtbEffect eff)
        {
            if (elapsed < 0 || elapsed >= eff.AttackTicks + eff.HoldTicks + eff.ReleaseTicks) return 0.0;
            if (elapsed < eff.AttackTicks) return StoryboardEasing.Evaluate(eff.Ease, (double)elapsed / eff.AttackTicks);
            if (elapsed < eff.AttackTicks + eff.HoldTicks) return 1.0;
            if (eff.ReleaseTicks <= 0) return 0.0;
            return 1.0 - StoryboardEasing.Evaluate(eff.Ease, (double)(elapsed - eff.AttackTicks - eff.HoldTicks) / eff.ReleaseTicks);
        }

        private static List<OrtbInputEvent> MergeEventsInOrder(IReadOnlyList<OrtbInputEvent> chartEvs, IReadOnlyList<OrtbInputEvent> liveEvs)
        {
            var cSorted = chartEvs.OrderBy(e => e.TimeTicks).ToList();
            var lSorted = liveEvs.OrderBy(e => e.TimeTicks).ToList();
            var merged = new List<OrtbInputEvent>(cSorted.Count + lSorted.Count);
            int ci = 0, li = 0;
            while (ci < cSorted.Count || li < lSorted.Count)
            {
                if (li >= lSorted.Count || (ci < cSorted.Count && cSorted[ci].TimeTicks <= lSorted[li].TimeTicks))
                    merged.Add(cSorted[ci++]);
                else
                    merged.Add(lSorted[li++]);
            }
            return merged;
        }

        private static void AssertColorClose(OrtbColorState actual, OrtbColorState expected, string msg)
        {
            Assert.That(actual.Active, Is.EqualTo(expected.Active), msg + " Active");
            Assert.That(actual.BaseWeight, Is.EqualTo(expected.BaseWeight).Within(1e-4f), msg + " BaseWeight");
            Assert.That(actual.FixedR, Is.EqualTo(expected.FixedR).Within(1e-2f), msg + " FixedR");
            Assert.That(actual.FixedG, Is.EqualTo(expected.FixedG).Within(1e-2f), msg + " FixedG");
            Assert.That(actual.FixedB, Is.EqualTo(expected.FixedB).Within(1e-2f), msg + " FixedB");
            Assert.That(actual.FixedA, Is.EqualTo(expected.FixedA).Within(1e-2f), msg + " FixedA");
        }

        [Test]
        public void Vector5_SteadyStateZeroByteAllocation()
        {
            var rng = new Random(20260906);
            var sb = BuildRandomTimeline(rng, out var chartEvents, out var liveEvents);
            var evaluator = new StoryboardEvaluator(sb, typingSectionCount: 2);
            var log = new StoryboardInputLog(chartEvents, initialLiveCapacity: 64);
            foreach (var ev in liveEvents) log.Append(ev);
            var state = evaluator.CreateFrameState();

            // Warmup JIT and caches
            for (int i = 0; i < 20; i++)
                evaluator.Evaluate(i * 500 * Ms, log, state);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 500; i++)
                evaluator.Evaluate((i % 100) * 100 * Ms, log, state);
            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.That(after - before, Is.EqualTo(0L), $"Steady-state Evaluate allocated {after - before} bytes!");
        }

        [Test]
        public void Vector5_ConcurrentFileDropImportOrtbStaging()
        {
            string chartsDir = Path.Combine(root, "Beatmaps");
            string skinsDir = Path.Combine(root, "Skins");
            string sbDir = Path.Combine(root, "Storyboards");
            string srcDir = Path.Combine(root, "DropSources");
            Directory.CreateDirectory(srcDir);

            // Prepare valid .ortb sources (some sharing destination name with different timestamps) + 1 corrupt .ortb
            var validPaths = new List<string>();
            for (int i = 0; i < 8; i++)
            {
                string sub = Path.Combine(srcDir, $"t{i}");
                Directory.CreateDirectory(sub);
                string fileName = (i < 4) ? "shared.ortb" : $"unique_{i}.ortb";
                string full = Path.Combine(sub, fileName);
                OrtbPackage.Write(full, new OrtbStoryboard { Name = $"sb-{i}", Seed = (ulong)i });
                File.SetLastWriteTimeUtc(full, new DateTime(2026, 1, 1, 0, 0, i, DateTimeKind.Utc));
                validPaths.Add(full);
            }
            string corruptPath = Path.Combine(srcDir, "corrupt.ortb");
            File.WriteAllBytes(corruptPath, new byte[] { 0x50, 0x4B, 0x00, 0xFF });

            var exceptions = new System.Collections.Concurrent.ConcurrentBag<Exception>();
            var barrier = new Barrier(8);
            var tasks = Enumerable.Range(0, 8).Select(i => Task.Run(() =>
            {
                try
                {
                    barrier.SignalAndWait(HangGuard.Limit);
                    var res = FileDropImport.Import(new[] { validPaths[i], corruptPath }, chartsDir, skinsDir, sbDir);
                    Assert.That(res.Count, Is.EqualTo(2));
                    Assert.That(res[1].Outcome, Is.EqualTo(DropOutcome.Unreadable));
                }
                catch (Exception ex) { exceptions.Add(ex); }
            })).ToArray();
            HangGuard.Wait("the concurrent file drop imports to finish", tasks);
            Assert.That(exceptions, Is.Empty, () => string.Join(" | ", exceptions));

            // Zero leftover .part files and every landed .ortb is readable
            Assert.That(Directory.GetFiles(sbDir, "*.part"), Is.Empty, "Leftover .part temp files detected!");
            string[] landed = Directory.GetFiles(sbDir, "*.ortb");
            Assert.That(landed.Length, Is.EqualTo(5)); // shared.ortb + unique_4..7.ortb
            foreach (string path in landed)
            {
                var read = OrtbPackage.Read(path);
                Assert.That(read.Succeeded, Is.True, $"Corrupt landed file {path}: {read.Error?.Message}");
            }
        }

        [Test]
        public void Vector5_ConcurrentEvaluatorAndInputLogSafety()
        {
            var sb = new OrtbStoryboard
            {
                Tracks = new List<OrtbTrack>
                {
                    new()
                    {
                        Target = new OrtbTargetRef(OrtbTargetKind.Playfield),
                        Channel = OrtbChannel.X,
                        Keyframes = new List<OrtbKeyframe>
                        {
                            new(0, 10 * Sec, 1_000_000, OrtbEase.Linear)
                        }
                    }
                },
                Reactions = new List<OrtbReaction>
                {
                    new()
                    {
                        Trigger = OrtbTrigger.Hit,
                        Effects = new List<OrtbEffect>
                        {
                            new() { Target = new OrtbTargetRef(OrtbTargetKind.Playfield), Channel = OrtbChannel.Y, Amount = 100_000, ReleaseTicks = 500 * Ms }
                        }
                    }
                }
            };

            var evaluator = new StoryboardEvaluator(sb);
            var log = new StoryboardInputLog(initialLiveCapacity: 4);

            // 1. Concurrent Evaluate on shared StoryboardEvaluator with distinct StoryboardFrameState buffers
            long[] threadTimes = { 1 * Sec, 4 * Sec, 7 * Sec, 9 * Sec };
            float[] expectedX = { 100f, 400f, 700f, 900f };
            var evalRaces = new System.Collections.Concurrent.ConcurrentBag<string>();
            var barrier1 = new Barrier(4);
            var evalTasks = Enumerable.Range(0, 4).Select(tid => Task.Run(() =>
            {
                var st = evaluator.CreateFrameState();
                barrier1.SignalAndWait(HangGuard.Limit);
                for (int iter = 0; iter < 500; iter++)
                {
                    evaluator.Evaluate(threadTimes[tid], log, st);
                    if (MathF.Abs(st.Playfield.X - expectedX[tid]) > 0.01f)
                    {
                        evalRaces.Add($"tid={tid} iter={iter} expected={expectedX[tid]} got={st.Playfield.X}");
                        break;
                    }
                }
            })).ToArray();
            HangGuard.Wait("the concurrent evaluations to finish", evalTasks);
            Assert.That(evalRaces, Is.Empty, () => "Shared StoryboardEvaluator scratch-buffer race: " + string.Join("; ", evalRaces));
        }

        [Test]
        public void Vector5_ConcurrentInputLogAppendAndEvaluateSafety()
        {
            var sb = new OrtbStoryboard
            {
                Reactions = new List<OrtbReaction>
                {
                    new()
                    {
                        Trigger = OrtbTrigger.Hit,
                        Effects = new List<OrtbEffect>
                        {
                            new() { Target = new OrtbTargetRef(OrtbTargetKind.Playfield), Channel = OrtbChannel.Y, Amount = 100_000, ReleaseTicks = 500 * Ms }
                        }
                    }
                }
            };
            var evaluator = new StoryboardEvaluator(sb);
            var log = new StoryboardInputLog(initialLiveCapacity: 4);

            // Concurrent StoryboardInputLog.Append (out-of-order + resize) alongside Evaluate
            var logRaces = new System.Collections.Concurrent.ConcurrentBag<string>();
            var cts = new CancellationTokenSource();
            var readerTask = Task.Run(() =>
            {
                var st = evaluator.CreateFrameState();
                while (!cts.IsCancellationRequested)
                {
                    try { evaluator.Evaluate(5 * Sec, log, st); }
                    catch (Exception ex) { logRaces.Add($"Reader: {ex.GetType().Name}: {ex.Message}"); break; }
                }
            });
            var writers = Enumerable.Range(0, 4).Select(w => Task.Run(() =>
            {
                try
                {
                    for (int i = 0; i < 200; i++)
                        log.RecordHit(((200 - i) * 25 + w) * Ms, (byte)(i % 41), OrtmNoteKind.Tap, 0);
                }
                catch (Exception ex) { logRaces.Add($"Writer{w}: {ex.GetType().Name}: {ex.Message}"); }
            })).ToArray();
            HangGuard.Wait("the input log writers to finish", writers);
            cts.Cancel();
            HangGuard.Wait("the evaluating reader to stop", readerTask);

            if (log.LiveEventCount != 800)
                logRaces.Add($"Lost updates: expected 800 live events, got {log.LiveEventCount}");
            var liveSpan = log.LiveEvents;
            for (int i = 1; i < liveSpan.Length; i++)
            {
                if (liveSpan[i].TimeTicks < liveSpan[i - 1].TimeTicks)
                {
                    logRaces.Add($"Chronological invariant broken at index {i}: {liveSpan[i - 1].TimeTicks} > {liveSpan[i].TimeTicks}");
                    break;
                }
            }

            Assert.That(logRaces, Is.Empty, () => "Concurrent StoryboardInputLog race: " + string.Join("; ", logRaces));
        }
    }
}
