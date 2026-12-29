using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Acornima;
using Jint;
using Jint.Native;
using Jint.Native.Array;
using Jint.Native.Object;
using Jint.Runtime;
using Jint.Runtime.Descriptors;
using Jint.Runtime.Interop;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Storyboards
{
    /// <summary>Read-only chart snapshot exposed to storyboard scripts via <c>sb.chart</c>.</summary>
    public sealed class StoryboardChartData
    {
        public string ChartId { get; }
        public byte[] ChartHashBytes { get; }
        public IReadOnlyList<OrtmNote> Notes { get; }
        public IReadOnlyList<StoryboardTimingPoint> TimingPoints { get; }
        public IReadOnlyList<OrtmTypingSection> TypingSections { get; }
        public long LengthTicks { get; }

        /// <summary>When the first note of the chart starts (<see cref="NotesIdentity.FirstTicks"/>), in ticks.</summary>
        public long FirstTicks { get; }

        /// <param name="firstTicks">The chart's own first time. Left out, it is the start of the first of these notes and sections.</param>
        public StoryboardChartData(
            string chartId,
            IReadOnlyList<OrtmNote> notes,
            IReadOnlyList<StoryboardTimingPoint> timingPoints,
            IReadOnlyList<OrtmTypingSection> typingSections,
            long? lengthTicks = null,
            long? firstTicks = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(chartId);
            if (chartId.Length != NotesIdentity.HexLength)
                throw new ArgumentException($"ERR_ORTB_CHART_ID_INVALID: chart id must be {NotesIdentity.HexLength} hex chars.", nameof(chartId));
            ChartId = chartId.ToLowerInvariant();
            ChartHashBytes = Convert.FromHexString(ChartId);
            Notes = notes.OrderBy(n => n.StartTicks).ToArray();
            TimingPoints = timingPoints.OrderBy(t => t.TimeTicks).ToArray();
            TypingSections = typingSections.OrderBy(t => t.StartTicks).ToArray();

            if (lengthTicks is long explicitLen)
            {
                LengthTicks = explicitLen;
            }
            else
            {
                long maxEnd = 0;
                foreach (var n in Notes) if (n.EndTicks > maxEnd) maxEnd = n.EndTicks;
                foreach (var s in TypingSections) if (s.EndTicks > maxEnd) maxEnd = s.EndTicks;
                LengthTicks = maxEnd;
            }

            long firstNote = Notes.Count > 0 ? Notes[0].StartTicks : long.MaxValue;
            long firstSection = TypingSections.Count > 0 ? TypingSections[0].StartTicks : long.MaxValue;
            FirstTicks = firstTicks ?? (Notes.Count + TypingSections.Count > 0 ? Math.Min(firstNote, firstSection) : 0);
        }

        /// <summary>
        /// Everything a storyboard's timeline is made from besides the chart's identity, as the bytes of
        /// <c>docs/formats/ortb.md</c>: two charts with one identity and the same bytes give one timeline.
        /// </summary>
        public byte[] TimelineInput()
        {
            using var stream = new MemoryStream();
            Span<byte> number = stackalloc byte[8];
            Write64(stream, number, FirstTicks);
            Write64(stream, number, LengthTicks);
            Write32(stream, number, Notes.Count);
            foreach (OrtmNote note in Notes)
            {
                stream.WriteByte(note.Key);
                stream.WriteByte((byte)note.Kind);
                Write64(stream, number, note.StartTicks);
                Write64(stream, number, note.EndTicks);
            }
            Write32(stream, number, TimingPoints.Count);
            foreach (StoryboardTimingPoint point in TimingPoints)
            {
                Write64(stream, number, point.TimeTicks);
                Write64(stream, number, BitConverter.DoubleToInt64Bits(point.Bpm));
                Write32(stream, number, point.BeatsPerBar);
                Write32(stream, number, point.BeatUnit);
            }
            Write32(stream, number, TypingSections.Count);
            foreach (OrtmTypingSection section in TypingSections)
            {
                byte[] text = Encoding.UTF8.GetBytes(section.Text ?? "");
                Write64(stream, number, section.StartTicks);
                Write64(stream, number, section.EndTicks);
                Write32(stream, number, text.Length);
                stream.Write(text);
            }
            return stream.ToArray();
        }

        private static void Write64(MemoryStream stream, Span<byte> buffer, long value)
        {
            BinaryPrimitives.WriteInt64BigEndian(buffer, value);
            stream.Write(buffer);
        }

        private static void Write32(MemoryStream stream, Span<byte> buffer, int value)
        {
            BinaryPrimitives.WriteInt32BigEndian(buffer, value);
            stream.Write(buffer[..4]);
        }

        public static StoryboardChartData FromOrtm(OrtmMap map, OrtmChart chart)
        {
            ArgumentNullException.ThrowIfNull(map);
            ArgumentNullException.ThrowIfNull(chart);
            var tps = new StoryboardTimingPoint[map.TimingPoints.Count];
            for (int i = 0; i < map.TimingPoints.Count; i++)
            {
                var tp = map.TimingPoints[i];
                tps[i] = new StoryboardTimingPoint(tp.TimeTicks, tp.Bpm, tp.MeterNumerator, tp.MeterDenominator);
            }
            return new StoryboardChartData(chart.ChartHash, chart.Notes, tps, chart.TypingSections, firstTicks: chart.FirstTicks);
        }
    }

    /// <summary>
    /// Deterministic <c>xoshiro256**</c> generator seeded from a 64-bit seed via four SplitMix64 outputs,
    /// returning <c>(next64 &gt;&gt; 11) / 2^53</c> (<c>docs/formats/ortb.md</c>).
    /// </summary>
    public sealed class Xoshiro256StarStar
    {
        private ulong s0, s1, s2, s3;

        public Xoshiro256StarStar(ulong seed)
        {
            ulong state = seed;
            s0 = SplitMix64(ref state);
            s1 = SplitMix64(ref state);
            s2 = SplitMix64(ref state);
            s3 = SplitMix64(ref state);
        }

        public static ulong SplitMix64(ref ulong state)
        {
            ulong z = (state += 0x9E3779B97F4A7C15UL);
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        public ulong NextUInt64()
        {
            ulong result = BitOperations.RotateLeft(s1 * 5UL, 7) * 9UL;
            ulong t = s1 << 17;
            s2 ^= s0;
            s3 ^= s1;
            s1 ^= s2;
            s0 ^= s3;
            s2 ^= t;
            s3 = BitOperations.RotateLeft(s3, 45);
            return result;
        }

        public double NextDouble() => (NextUInt64() >> 11) / (double)(1UL << 53);
    }

    /// <summary>
    /// Loads a storyboard for a chart: checks <c>charts</c> applicability, resolves the generated-timeline cache,
    /// executes scripts in a fresh sandboxed Jint engine, merges output after static <c>storyboard.cbor</c>
    /// data, and validates the complete timeline all-or-nothing.
    /// </summary>
    public static class StoryboardSandbox
    {
        private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static OrtbLoadResult LoadFromOrtb(
            PackageArchive ortbArchive,
            StoryboardChartData chart,
            OrtbLimits? limits = null,
            string? externalCacheDirectory = null,
            bool useCache = true,
            bool writeExternalCache = false) =>
            Load(OrtbPackage.CreateArchiveSource(ortbArchive, ""), chart, limits, externalCacheDirectory, useCache, writeExternalCache);

        public static OrtbLoadResult LoadFromOrtm(
            PackageArchive ortmArchive,
            StoryboardChartData chart,
            OrtbLimits? limits = null,
            string? externalCacheDirectory = null,
            bool useCache = true,
            bool writeExternalCache = false) =>
            Load(OrtbPackage.CreateArchiveSource(ortmArchive, OrtbPackage.OrtmPrefix), chart, limits, externalCacheDirectory, useCache, writeExternalCache);

        public static OrtbLoadResult LoadFromDirectory(
            string directoryPath,
            StoryboardChartData chart,
            OrtbLimits? limits = null,
            string? externalCacheDirectory = null,
            bool useCache = true,
            bool writeExternalCache = false) =>
            Load(OrtbPackage.CreateDirectorySource(directoryPath), chart, limits, externalCacheDirectory, useCache, writeExternalCache);

        public static OrtbLoadResult Load(
            IOrtbFileSource source,
            StoryboardChartData chart,
            OrtbLimits? limits = null,
            string? externalCacheDirectory = null,
            bool useCache = true,
            bool writeExternalCache = false)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(chart);
            var eff = (limits ?? OrtbLimits.Default).ClampToDefaults();

            if (!source.Contains(OrtbPackage.EntryName))
                return new OrtbLoadResult(null, new OrtbError("format.missing", $"ERR_ORTB_MISSING: missing '{OrtbPackage.EntryName}'."), Array.Empty<OrtbDiagnostic>());

            byte[] rawCbor;
            try
            {
                if (!source.TryReadAllBytes(OrtbPackage.EntryName, out rawCbor, eff.MaxStoryboardCborBytes))
                    return new OrtbLoadResult(null, new OrtbError("format.missing", $"ERR_ORTB_MISSING: missing '{OrtbPackage.EntryName}'."), Array.Empty<OrtbDiagnostic>());
            }
            catch (InvalidDataException ex) when (ex.Message.StartsWith("ERR_PACKAGE_SIZE_EXCEEDED", StringComparison.Ordinal))
            {
                return new OrtbLoadResult(null, new OrtbError("limit.timeline", ex.Message), Array.Empty<OrtbDiagnostic>());
            }
            catch (IOException ex)
            {
                return new OrtbLoadResult(null, new OrtbError("format.package", ex.Message), Array.Empty<OrtbDiagnostic>());
            }

            var staticResult = OrtbPackage.ReadCbor(rawCbor, source, eff);
            if (!staticResult.Succeeded)
                return staticResult;

            var staticSb = staticResult.Storyboard!;
            var warnings = new List<OrtbDiagnostic>(staticResult.Warnings);
            if (!staticSb.AppliesToChart(chart.ChartHashBytes))
                return new OrtbLoadResult(null, null, warnings);
            staticSb = staticSb.MovedTo(chart.ChartHashBytes, chart.FirstTicks);

            if (staticSb.Scripts.Count == 0)
                return new OrtbLoadResult(staticSb, null, warnings, Array.Empty<string>(), FromCache: false, CacheKey: null);

            if (staticSb.ApiVersion != OrtbPackage.SupportedApiVersion)
            {
                return new OrtbLoadResult(
                    null,
                    new OrtbError(
                        "format.api_version",
                        $"ERR_ORTB_API_VERSION_UNSUPPORTED: storyboard requires JavaScript API version {staticSb.ApiVersion}, supported version is {OrtbPackage.SupportedApiVersion}."),
                    warnings);
            }

            return LoadWithScripts(source, rawCbor, staticSb, chart, eff, externalCacheDirectory, useCache, writeExternalCache, warnings);
        }

        private static OrtbLoadResult LoadWithScripts(
            IOrtbFileSource source,
            byte[] rawCbor,
            OrtbStoryboard staticSb,
            StoryboardChartData chart,
            OrtbLimits limits,
            string? externalCacheDirectory,
            bool useCache,
            bool writeExternalCache,
            List<OrtbDiagnostic> warnings)
        {
            var scriptRawBytes = new List<byte[]>(staticSb.Scripts.Count);
            var scriptSources = new List<(string Path, string Code)>(staticSb.Scripts.Count);
            long totalScriptBytes = 0;

            foreach (string scriptPath in staticSb.Scripts)
            {
                if (!source.Contains(scriptPath))
                    return new OrtbLoadResult(null, new OrtbError("asset.missing", $"ERR_ORTB_SCRIPT_MISSING: script '{scriptPath}' is missing from package.", scriptPath), warnings);

                byte[] bytes;
                try
                {
                    if (!source.TryReadAllBytes(scriptPath, out bytes, limits.MaxScriptFileBytes))
                        return new OrtbLoadResult(null, new OrtbError("asset.missing", $"ERR_ORTB_SCRIPT_MISSING: script '{scriptPath}' is missing from package.", scriptPath), warnings);
                }
                catch (InvalidDataException ex) when (ex.Message.StartsWith("ERR_PACKAGE_SIZE_EXCEEDED", StringComparison.Ordinal))
                {
                    return new OrtbLoadResult(null, new OrtbError("limit.size", $"ERR_ORTB_SCRIPT_SIZE: script '{scriptPath}' exceeds {limits.MaxScriptFileBytes} bytes.", scriptPath), warnings);
                }
                catch (IOException ex)
                {
                    return new OrtbLoadResult(null, new OrtbError("format.package", ex.Message, scriptPath), warnings);
                }

                if (bytes.Length > limits.MaxScriptFileBytes)
                    return new OrtbLoadResult(null, new OrtbError("limit.size", $"ERR_ORTB_SCRIPT_SIZE: script '{scriptPath}' ({bytes.Length} bytes) exceeds {limits.MaxScriptFileBytes} bytes.", scriptPath), warnings);

                totalScriptBytes += bytes.Length;
                if (totalScriptBytes > limits.MaxTotalScriptBytes)
                    return new OrtbLoadResult(null, new OrtbError("limit.size", $"ERR_ORTB_SCRIPT_SIZE: total script size ({totalScriptBytes} bytes) exceeds {limits.MaxTotalScriptBytes} bytes.", scriptPath), warnings);

                string code;
                try
                {
                    code = DecodeScriptUtf8(bytes);
                }
                catch (DecoderFallbackException ex)
                {
                    return new OrtbLoadResult(null, new OrtbError("script.syntax", $"ERR_ORTB_SCRIPT_ENCODING: script '{scriptPath}' is not valid UTF-8: {ex.Message}", scriptPath), warnings);
                }

                scriptRawBytes.Add(bytes);
                scriptSources.Add((scriptPath, code));
            }

            string? cacheKey = null;
            if (staticSb.FormatMajorVersion <= ushort.MaxValue && staticSb.FormatMinorVersion <= ushort.MaxValue)
            {
                cacheKey = StoryboardCache.ComputeKey(
                    (uint)staticSb.ApiVersion,
                    (ushort)staticSb.FormatMajorVersion,
                    (ushort)staticSb.FormatMinorVersion,
                    chart.ChartHashBytes,
                    chart.TimelineInput(),
                    rawCbor,
                    scriptRawBytes);
            }

            if (useCache && cacheKey != null)
            {
                OrtbStoryboard? cached = StoryboardCache.TryRead(source, externalCacheDirectory, cacheKey, limits, warnings);
                if (cached != null)
                    return new OrtbLoadResult(cached, null, warnings, Array.Empty<string>(), FromCache: true, CacheKey: cacheKey);
            }

            var runner = new SandboxRunner(source, staticSb, chart, limits);
            OrtbLoadResult runResult = runner.Run(scriptSources, warnings, cacheKey);
            if (runResult.Succeeded && writeExternalCache && cacheKey != null && !string.IsNullOrWhiteSpace(externalCacheDirectory))
            {
                try { StoryboardCache.WriteToExternalCache(externalCacheDirectory, cacheKey, runResult.Storyboard!, limits); }
                catch (IOException ex) { warnings.Add(new OrtbDiagnostic("cache.write_failed", ex.Message)); }
            }
            return runResult;
        }

        private static string DecodeScriptUtf8(byte[] bytes)
        {
            ReadOnlySpan<byte> span = bytes;
            if (span.Length >= 3 && span[0] == 0xEF && span[1] == 0xBB && span[2] == 0xBF)
                span = span[3..];
            return StrictUtf8.GetString(span);
        }

        private sealed class SandboxRunner
        {
            private readonly IOrtbFileSource source;
            private readonly OrtbStoryboard staticSb;
            private readonly StoryboardChartData chart;
            private readonly OrtbLimits limits;
            private readonly StoryboardBeatClock beatClock;
            private readonly Xoshiro256StarStar rng;

            private readonly List<OrtbAsset> assets;
            private readonly Dictionary<(OrtbAssetKind Kind, string Path), int> assetLookup = new();
            private int fontCount;
            private readonly List<OrtbObject> objects;
            private readonly List<OrtbTrack> tracks;
            private readonly Dictionary<(OrtbTargetRef Target, OrtbChannel Channel, OrtbTrackMode Mode), OrtbTrack> scriptTrackMap = new();
            private int totalKeyframeCount;
            private readonly List<OrtbReaction> reactions;
            private readonly List<OrtbTypingStyle> typingStyles;
            private readonly List<string> logs = new();

            private readonly Dictionary<ObjectInstance, (OrtbAssetKind Kind, int Index)> assetHandles = new();
            private readonly Dictionary<ObjectInstance, (OrtbTargetRef Target, bool IsEventTarget)> targetHandles = new();

            private Engine engine = null!;
            private JsValue objectFreeze = JsValue.Undefined;
            private string currentScriptPath = "";

            public SandboxRunner(IOrtbFileSource source, OrtbStoryboard staticSb, StoryboardChartData chart, OrtbLimits limits)
            {
                this.source = source;
                this.staticSb = staticSb;
                this.chart = chart;
                this.limits = limits;
                beatClock = new StoryboardBeatClock(chart.TimingPoints);
                rng = new Xoshiro256StarStar(staticSb.Seed);

                assets = new List<OrtbAsset>(staticSb.Assets.Count);
                for (int i = 0; i < staticSb.Assets.Count; i++)
                {
                    var a = staticSb.Assets[i];
                    assets.Add(a);
                    assetLookup.TryAdd((a.Kind, a.Path), i);
                    if (a.Kind == OrtbAssetKind.Font) fontCount++;
                }
                objects = new List<OrtbObject>(staticSb.Objects);
                tracks = new List<OrtbTrack>(staticSb.Tracks.Count);
                foreach (var tr in staticSb.Tracks)
                {
                    tracks.Add(tr);
                    totalKeyframeCount += tr.Keyframes.Count;
                }
                reactions = new List<OrtbReaction>(staticSb.Reactions);
                typingStyles = new List<OrtbTypingStyle>(staticSb.TypingStyles);
            }

            public OrtbLoadResult Run(List<(string Path, string Code)> scripts, List<OrtbDiagnostic> warnings, string? cacheKey)
            {
                engine = CreateEngine();
                objectFreeze = engine.Intrinsics.Object.Get("freeze");
                var randomFn = new ClrFunction(engine, "random", (_, _) => JsNumber.Create(rng.NextDouble()));
                HardenEngine(randomFn);

                try
                {
                    var sbObj = BuildSbObject(randomFn);
                    DeepFreeze(sbObj, new HashSet<ObjectInstance>());
                    engine.Global.FastSetProperty("sb", new PropertyDescriptor(sbObj, writable: false, enumerable: true, configurable: false));

                    var prepOpts = new ScriptPreparationOptions
                    {
                        ParsingOptions = new ScriptParsingOptions { RegexTimeout = limits.RegexTimeout }
                    };
                    foreach (var (path, code) in scripts)
                    {
                        currentScriptPath = path;
                        var prepared = Engine.PrepareScript(code, path, strict: false, prepOpts);
                        engine.Execute(prepared);
                    }
                }
                catch (Exception ex)
                {
                    return new OrtbLoadResult(null, MapException(ex), warnings, logs, FromCache: false, CacheKey: cacheKey);
                }

                var merged = BuildMergedStoryboard();
                OrtbError? err = OrtbPackage.Validate(merged, source, limits);
                if (err != null)
                    return new OrtbLoadResult(null, err, warnings, logs, FromCache: false, CacheKey: cacheKey);

                return new OrtbLoadResult(merged, null, warnings, logs, FromCache: false, CacheKey: cacheKey);
            }

            private Engine CreateEngine() => new(options =>
            {
                options.MaxStatements(limits.MaxStatements);
                options.TimeoutInterval(limits.Timeout);
                options.LimitMemory(limits.MaxMemoryBytes);
                options.LimitRecursion(limits.MaxRecursionDepth);
                options.Interop.Enabled = false;
                options.Interop.AllowGetType = false;
                options.Interop.AllowSystemReflection = false;
                options.DisableStringCompilation(true);
                options.Constraints.RegexTimeout = limits.RegexTimeout;
                options.Constraints.MaxArraySize = (uint)limits.MaxArraySize;
            });

            private void HardenEngine(ClrFunction randomFn)
            {
                DeletePrototypeMember("Object", "toLocaleString");
                DeletePrototypeMember("Number", "toLocaleString");
                DeletePrototypeMember("Array", "toLocaleString");
                DeletePrototypeMember("BigInt", "toLocaleString");
                DeletePrototypeMember("String", "localeCompare");
                DeletePrototypeMember("String", "toLocaleLowerCase");
                DeletePrototypeMember("String", "toLocaleUpperCase");

                // Shadow constructor on Function, async/generator function, and Promise prototypes with undefined
                // so lookup does not expose blocked constructors or fall through to Object.
                ShadowConstructor(engine.Evaluate("Function.prototype"));
                ShadowConstructor(engine.Evaluate("Object.getPrototypeOf(async function(){})"));
                ShadowConstructor(engine.Evaluate("Object.getPrototypeOf(function*(){})"));
                ShadowConstructor(engine.Evaluate("Object.getPrototypeOf(async function*(){})"));
                ShadowConstructor(engine.Evaluate("Promise.prototype"));

                if (engine.Global.Get("Int8Array") is ObjectInstance int8Ctor &&
                    int8Ctor.Get("prototype") is ObjectInstance int8Proto &&
                    int8Proto.Prototype is ObjectInstance typedArrayProto)
                {
                    typedArrayProto.Delete("toLocaleString");
                }

                if (engine.Global.Get("Math") is ObjectInstance mathObj)
                    mathObj.Set("random", randomFn, throwOnError: false);

                engine.Global.Delete("Date");
                engine.Global.Delete("Intl");
                engine.Global.Delete("Promise");
                engine.Global.Delete("Temporal");
                engine.Global.Delete("eval");
                engine.Global.Delete("Function");
            }

            private static void ShadowConstructor(JsValue protoVal)
            {
                if (protoVal is ObjectInstance proto)
                {
                    proto.FastSetProperty("constructor", new PropertyDescriptor(JsValue.Undefined, writable: false, enumerable: false, configurable: false));
                }
            }

            private void DeletePrototypeMember(string ctorName, string propName)
            {
                if (engine.Global.Get(ctorName) is ObjectInstance ctor &&
                    ctor.Get("prototype") is ObjectInstance proto)
                {
                    proto.Delete(propName);
                }
            }

            private OrtbError MapException(Exception ex)
            {
                if (ex is ScriptPreparationException prepEx)
                {
                    if (prepEx.InnerException is ParseErrorException innerParse)
                        return new OrtbError("script.syntax", innerParse.Message, innerParse.SourceFile ?? currentScriptPath, innerParse.LineNumber, innerParse.Column);
                    return WithLocation("script.syntax", prepEx.Message, prepEx);
                }

                if (ex is ParseErrorException parseEx)
                    return new OrtbError("script.syntax", parseEx.Message, parseEx.SourceFile ?? currentScriptPath, parseEx.LineNumber, parseEx.Column);

                if (ex is SyntaxErrorException synEx)
                    return WithLocation("script.syntax", synEx.Message, synEx);

                if (ex is StatementsCountOverflowException stmtEx)
                    return WithLocation("limit.statements", stmtEx.Message, stmtEx);

                if (ex is TimeoutException or RegexMatchTimeoutException)
                    return WithLocation("limit.time", ex.Message, ex);

                if (ex is MemoryLimitExceededException memEx)
                    return WithLocation("limit.memory", memEx.Message, memEx);

                if (ex is RecursionDepthOverflowException recEx)
                    return WithLocation("limit.recursion", recEx.Message, recEx);

                if (ex is OrtbScriptException apiEx)
                    return WithLocation(apiEx.ErrorCode, apiEx.Message, apiEx);

                if (ex is JavaScriptException jsEx)
                {
                    if (JintException.TryGetClrException(jsEx, out var clrEx) && clrEx is OrtbScriptException wrappedApi)
                        return new OrtbError(wrappedApi.ErrorCode, wrappedApi.Message, jsEx.Location.SourceFile ?? currentScriptPath, jsEx.Location.Start.Line, jsEx.Location.Start.Column);
                    return new OrtbError("script.exception", jsEx.Message, jsEx.Location.SourceFile ?? currentScriptPath, jsEx.Location.Start.Line, jsEx.Location.Start.Column);
                }

                return WithLocation("script.exception", ex.Message, ex);
            }

            private OrtbError WithLocation(string code, string message, Exception ex)
            {
                if (JintException.TryGetJavaScriptLocation(ex, out var loc))
                    return new OrtbError(code, message, loc.SourceFile ?? currentScriptPath, loc.Start.Line, loc.Start.Column);
                return new OrtbError(code, message, currentScriptPath);
            }

            private OrtbStoryboard BuildMergedStoryboard() => new()
            {
                FormatMajorVersion = staticSb.FormatMajorVersion,
                FormatMinorVersion = staticSb.FormatMinorVersion,
                ApiVersion = staticSb.ApiVersion,
                Name = staticSb.Name,
                Charts = staticSb.Charts,
                Seed = staticSb.Seed,
                Assets = assets,
                Scripts = new List<string>(),
                Objects = objects,
                Tracks = OrtbPackage.CanonicalizeTracks(tracks),
                Reactions = reactions,
                TypingStyles = typingStyles,
                UnknownKeys = new Dictionary<ulong, byte[]>(staticSb.UnknownKeys),
                ExtraUnknownEntries = staticSb.ExtraUnknownEntries
            };

            private void FreezeObject(ObjectInstance obj) => engine.Invoke(objectFreeze, obj);

            private void DeepFreeze(ObjectInstance obj, HashSet<ObjectInstance> visited)
            {
                if (!visited.Add(obj)) return;
                foreach (var kv in obj.GetOwnProperties())
                {
                    if (kv.Value.Value is ObjectInstance child)
                        DeepFreeze(child, visited);
                }
                FreezeObject(obj);
            }

            private JsObject BuildSbObject(ClrFunction randomFn)
            {
                var sb = new JsObject(engine);
                sb.Set("apiVersion", JsNumber.Create(OrtbPackage.SupportedApiVersion));
                sb.Set("TICKS_PER_SECOND", JsNumber.Create(TimeSpan.TicksPerSecond));
                sb.Set("ms", new ClrFunction(engine, "ms", (_, args) => ConvertScaledTime(args.At(0), 10_000.0, "ms")));
                sb.Set("seconds", new ClrFunction(engine, "seconds", (_, args) => ConvertScaledTime(args.At(0), 10_000_000.0, "seconds")));
                sb.Set("beat", new ClrFunction(engine, "beat", (_, args) => JsNumber.Create(beatClock.Beat(RequireFiniteNumber(args.At(0), "beat")))));
                sb.Set("beatAt", new ClrFunction(engine, "beatAt", (_, args) => JsNumber.Create(beatClock.BeatAt(RequireFiniteNumber(args.At(0), "tick")))));
                sb.Set("beatLength", new ClrFunction(engine, "beatLength", (_, args) => JsNumber.Create(beatClock.BeatLength(RequireFiniteNumber(args.At(0), "tick")))));
                sb.Set("downbeats", new ClrFunction(engine, "downbeats", (_, _) =>
                {
                    long[] dbs = beatClock.Downbeats(chart.LengthTicks, limits.MaxArraySize);
                    var arr = new JsArray(engine, (uint)dbs.Length);
                    for (int i = 0; i < dbs.Length; i++) arr.Push(JsNumber.Create(dbs[i]));
                    return arr;
                }));

                sb.Set("chart", BuildChartObject());
                sb.Set("image", new ClrFunction(engine, "image", (_, args) => DeclareAsset(OrtbAssetKind.Image, args.At(0))));
                sb.Set("font", new ClrFunction(engine, "font", (_, args) => DeclareAsset(OrtbAssetKind.Font, args.At(0))));
                sb.Set("sprite", new ClrFunction(engine, "sprite", (_, args) => DeclareSprite(args.At(0))));
                sb.Set("text", new ClrFunction(engine, "text", (_, args) => DeclareText(args.At(0))));
                sb.Set("shape", new ClrFunction(engine, "shape", (_, args) => DeclareShape(args.At(0))));
                sb.Set("rgba", new ClrFunction(engine, "rgba", (_, args) => ComputeRgba(args)));

                sb.Set("playfield", CreateTargetHandle(new OrtbTargetRef(OrtbTargetKind.Playfield)));
                sb.Set("camera", CreateTargetHandle(new OrtbTargetRef(OrtbTargetKind.Camera)));
                sb.Set("background", CreateTargetHandle(new OrtbTargetRef(OrtbTargetKind.Background)));
                sb.Set("hud", CreateTargetHandle(new OrtbTargetRef(OrtbTargetKind.Hud)));
                sb.Set("key", new ClrFunction(engine, "key", (_, args) => CreateKeyTargetHandle(OrtbTargetKind.Key, args.At(0))));
                sb.Set("note", new ClrFunction(engine, "note", (_, args) => CreateKeyTargetHandle(OrtbTargetKind.Note, args.At(0))));
                sb.Set("ring", new ClrFunction(engine, "ring", (_, args) => CreateKeyTargetHandle(OrtbTargetKind.Ring, args.At(0))));
                sb.Set("typing", new ClrFunction(engine, "typing", (_, args) => CreateTypingTargetHandle(args.At(0))));

                var evObj = new JsObject(engine);
                evObj.Set("key", CreateEventTargetHandle(OrtbTargetKind.Key));
                evObj.Set("note", CreateEventTargetHandle(OrtbTargetKind.Note));
                evObj.Set("ring", CreateEventTargetHandle(OrtbTargetKind.Ring));
                sb.Set("event", evObj);

                sb.Set("on", new ClrFunction(engine, "on", (_, args) => { AddReaction(args.At(0), args.At(1), args.At(2)); return JsValue.Undefined; }));
                sb.Set("random", randomFn);
                sb.Set("log", new ClrFunction(engine, "log", (_, args) => { AppendLog(args.At(0)); return JsValue.Undefined; }));
                return sb;
            }

            private JsObject BuildChartObject()
            {
                var c = new JsObject(engine);
                c.Set("id", JsString.Create(chart.ChartId));

                var notesArr = new JsArray(engine, (uint)chart.Notes.Count);
                foreach (var n in chart.Notes)
                {
                    var no = new JsObject(engine);
                    no.Set("key", JsNumber.Create(n.Key));
                    no.Set("type", JsString.Create(NoteKindName(n.Kind)));
                    no.Set("start", JsNumber.Create(ClampScriptReadableTick(n.StartTicks)));
                    no.Set("end", JsNumber.Create(ClampScriptReadableTick(n.EndTicks)));
                    notesArr.Push(no);
                }
                c.Set("notes", notesArr);

                var timingArr = new JsArray(engine, (uint)chart.TimingPoints.Count);
                foreach (var tp in chart.TimingPoints)
                {
                    var to = new JsObject(engine);
                    to.Set("time", JsNumber.Create(ClampScriptReadableTick(tp.TimeTicks)));
                    to.Set("bpm", JsNumber.Create(tp.Bpm));
                    to.Set("beatsPerBar", JsNumber.Create(tp.BeatsPerBar));
                    to.Set("beatUnit", JsNumber.Create(tp.BeatUnit));
                    timingArr.Push(to);
                }
                c.Set("timing", timingArr);

                var typingArr = new JsArray(engine, (uint)chart.TypingSections.Count);
                foreach (var ts in chart.TypingSections)
                {
                    var tso = new JsObject(engine);
                    tso.Set("text", JsString.Create(ts.Text));
                    tso.Set("start", JsNumber.Create(ClampScriptReadableTick(ts.StartTicks)));
                    tso.Set("end", JsNumber.Create(ClampScriptReadableTick(ts.EndTicks)));
                    typingArr.Push(tso);
                }
                c.Set("typing", typingArr);
                c.Set("length", JsNumber.Create(ClampScriptReadableTick(chart.LengthTicks)));
                return c;
            }

            private static JsValue ConvertScaledTime(JsValue val, double factor, string name)
            {
                double n = RequireFiniteNumber(val, name);
                double rounded = Math.Round(n * factor, MidpointRounding.AwayFromZero);
                if (!double.IsFinite(rounded) || Math.Abs(rounded) > OrtbLimits.MaxScriptTimeMagnitudeTicks)
                    throw new OrtbScriptException("script.api", $"{name}({n}) exceeds +/-2^53 tick bounds.");
                return JsNumber.Create((long)rounded);
            }

            private static JsValue ComputeRgba(JsValue[] args)
            {
                int r = RequireWholeIntInRange(args.At(0), 0, 255, "rgba.r");
                int g = RequireWholeIntInRange(args.At(1), 0, 255, "rgba.g");
                int b = RequireWholeIntInRange(args.At(2), 0, 255, "rgba.b");
                int a = args.Length < 4 || args.At(3).IsUndefined() ? 255 : RequireWholeIntInRange(args.At(3), 0, 255, "rgba.a");
                uint packed = ((uint)r << 24) | ((uint)g << 16) | ((uint)b << 8) | (uint)a;
                return JsNumber.Create(packed);
            }

            private JsValue DeclareAsset(OrtbAssetKind kind, JsValue pathVal)
            {
                if (!pathVal.IsString())
                    throw new OrtbScriptException("script.api", "Asset path must be a string.");
                string path = pathVal.AsString();
                if (!OrtbPackage.IsValidRelativePath(path))
                    throw new OrtbScriptException("script.api", $"Asset path '{path}' is not a valid package entry path.");
                if (!source.Contains(path))
                    throw new OrtbScriptException("asset.missing", $"Asset '{path}' does not exist in the package.");
                if (kind == OrtbAssetKind.Image)
                {
                    try { OrtbPackage.CheckImageAssetBounds(source, path, limits); }
                    catch (Exception ex) { throw new OrtbScriptException("limit.timeline", ex.Message, ex); }
                }

                if (!assetLookup.TryGetValue((kind, path), out int index))
                {
                    if (assets.Count >= limits.MaxAssets)
                        throw new OrtbScriptException("limit.timeline", $"Asset count exceeds limit {limits.MaxAssets}.");
                    if (kind == OrtbAssetKind.Font && fontCount >= limits.MaxFonts)
                        throw new OrtbScriptException("limit.timeline", $"Font asset count exceeds limit {limits.MaxFonts}.");
                    index = assets.Count;
                    assets.Add(new OrtbAsset { Kind = kind, Path = path });
                    assetLookup[(kind, path)] = index;
                    if (kind == OrtbAssetKind.Font) fontCount++;
                }

                var handle = new JsObject(engine);
                FreezeObject(handle);
                assetHandles[handle] = (kind, index);
                return handle;
            }

            private JsValue DeclareSprite(JsValue optsVal)
            {
                var opts = RequireOptionsObject(optsVal, "sprite");
                var obj = CreateBaseObject(OrtbObjectKind.Sprite, opts);
                obj.AssetIndex = RequireAssetHandle(GetOwn(opts, "image"), OrtbAssetKind.Image, "sprite.image");
                return RegisterObject(obj);
            }

            private JsValue DeclareText(JsValue optsVal)
            {
                var opts = RequireOptionsObject(optsVal, "text");
                var obj = CreateBaseObject(OrtbObjectKind.Text, opts);
                JsValue textVal = GetOwn(opts, "text");
                if (!textVal.IsString())
                    throw new OrtbScriptException("script.api", "text.text must be a string.");
                string text = textVal.AsString();
                if (text.Length > limits.MaxTextLength)
                    throw new OrtbScriptException("limit.timeline", $"Text length {text.Length} exceeds limit {limits.MaxTextLength}.");
                obj.Text = text;
                JsValue fontVal = GetOwn(opts, "font");
                if (!fontVal.IsUndefined() && !fontVal.IsNull())
                    obj.AssetIndex = RequireAssetHandle(fontVal, OrtbAssetKind.Font, "text.font");
                JsValue sizeVal = GetOwn(opts, "fontSize");
                if (!sizeVal.IsUndefined())
                    obj.FontSize = RequireWholeIntInRange(sizeVal, 0, int.MaxValue, "text.fontSize");
                JsValue boldVal = GetOwn(opts, "bold");
                if (!boldVal.IsUndefined())
                {
                    if (!boldVal.IsBoolean()) throw new OrtbScriptException("script.api", "text.bold must be a boolean.");
                    obj.Bold = boldVal.AsBoolean();
                }
                JsValue alignVal = GetOwn(opts, "align");
                if (!alignVal.IsUndefined())
                {
                    if (!alignVal.IsString() || !OrtbNames.TryParseAlign(alignVal.AsString(), out var align))
                        throw new OrtbScriptException("script.api", "text.align must be 'left', 'center', or 'right'.");
                    obj.Align = align;
                }
                return RegisterObject(obj);
            }

            private JsValue DeclareShape(JsValue optsVal)
            {
                var opts = RequireOptionsObject(optsVal, "shape");
                var obj = CreateBaseObject(OrtbObjectKind.Shape, opts);
                obj.Width = RequireWholeIntInRange(GetOwn(opts, "width"), 0, int.MaxValue, "shape.width");
                obj.Height = RequireWholeIntInRange(GetOwn(opts, "height"), 0, int.MaxValue, "shape.height");
                JsValue shapeVal = GetOwn(opts, "shape");
                if (!shapeVal.IsUndefined())
                {
                    if (!shapeVal.IsString() || !OrtbNames.TryParseShape(shapeVal.AsString(), out var kind))
                        throw new OrtbScriptException("script.api", $"Unknown shape '{shapeVal}'.");
                    obj.Shape = kind;
                }
                return RegisterObject(obj);
            }

            private OrtbObject CreateBaseObject(OrtbObjectKind kind, ObjectInstance opts)
            {
                var obj = new OrtbObject { Kind = kind, RawKind = (ulong)kind };
                obj.StartTicks = RequireTick(GetOwn(opts, "start"), $"{kind}.start");
                obj.EndTicks = RequireTick(GetOwn(opts, "end"), $"{kind}.end");

                JsValue layerVal = GetOwn(opts, "layer");
                if (!layerVal.IsUndefined())
                {
                    if (!layerVal.IsString() || !OrtbNames.TryParseLayer(layerVal.AsString(), out var layer))
                        throw new OrtbScriptException("script.api", $"Unknown layer '{layerVal}'.");
                    obj.Layer = layer;
                }
                JsValue zVal = GetOwn(opts, "z");
                if (!zVal.IsUndefined())
                    obj.Z = RequireWholeLong(zVal, $"{kind}.z");
                JsValue anchorVal = GetOwn(opts, "anchor");
                if (!anchorVal.IsUndefined())
                {
                    if (!anchorVal.IsString() || !OrtbNames.TryParseAnchor(anchorVal.AsString(), out var anchor))
                        throw new OrtbScriptException("script.api", $"Unknown anchor '{anchorVal}'.");
                    obj.Anchor = anchor;
                }
                JsValue originVal = GetOwn(opts, "origin");
                if (!originVal.IsUndefined())
                {
                    if (!originVal.IsString() || !OrtbNames.TryParseAnchor(originVal.AsString(), out var origin))
                        throw new OrtbScriptException("script.api", $"Unknown origin '{originVal}'.");
                    obj.Origin = origin;
                }
                return obj;
            }

            private JsValue RegisterObject(OrtbObject obj)
            {
                if (objects.Count >= limits.MaxObjects)
                    throw new OrtbScriptException("limit.timeline", $"Object count exceeds limit {limits.MaxObjects}.");
                int idx = objects.Count;
                objects.Add(obj);
                return CreateTargetHandle(new OrtbTargetRef(OrtbTargetKind.Object, idx));
            }

            private JsValue CreateKeyTargetHandle(OrtbTargetKind kind, JsValue keyArg)
            {
                int? index = keyArg.IsUndefined() ? null : RequireWholeIntInRange(keyArg, 0, FormatKeys.KeyCount - 1, $"{kind}.key");
                return CreateTargetHandle(new OrtbTargetRef(kind, index));
            }

            private JsValue CreateTypingTargetHandle(JsValue idxArg)
            {
                int? index = idxArg.IsUndefined() ? null : RequireWholeIntInRange(idxArg, 0, int.MaxValue, "typing.index");
                return CreateTargetHandle(new OrtbTargetRef(OrtbTargetKind.Typing, index));
            }

            private JsObject CreateEventTargetHandle(OrtbTargetKind kind)
            {
                var h = new JsObject(engine);
                targetHandles[h] = (new OrtbTargetRef(kind, -1), true);
                FreezeObject(h);
                return h;
            }

            private JsObject CreateTargetHandle(OrtbTargetRef target)
            {
                var h = new JsObject(engine);
                h.Set("set", new ClrFunction(engine, "set", (_, args) => { HandleSet(target, args); return JsValue.Undefined; }));
                h.Set("ease", new ClrFunction(engine, "ease", (_, args) => { HandleEaseOrAdd(target, OrtbTrackMode.Set, args); return JsValue.Undefined; }));
                h.Set("add", new ClrFunction(engine, "add", (_, args) => { HandleEaseOrAdd(target, OrtbTrackMode.Add, args); return JsValue.Undefined; }));
                h.Set("pulse", new ClrFunction(engine, "pulse", (_, args) => { HandlePulse(target, args); return JsValue.Undefined; }));
                h.Set("clear", new ClrFunction(engine, "clear", (_, args) => { HandleClear(target, args); return JsValue.Undefined; }));
                if (target.Kind == OrtbTargetKind.Typing)
                    h.Set("style", new ClrFunction(engine, "style", (_, args) => { HandleTypingStyle(target, args.At(0)); return JsValue.Undefined; }));
                targetHandles[h] = (target, false);
                FreezeObject(h);
                return h;
            }

            private void HandleSet(OrtbTargetRef target, JsValue[] args)
            {
                var ch = RequireTargetChannel(target, args.At(0));
                long value = ConvertChannelValue(ch, args.At(1), "set.value");
                long start = args.Length < 3 || args.At(2).IsUndefined() ? 0L : RequireTick(args.At(2), "set.start");
                AddKeyframe(target, ch.Channel, OrtbTrackMode.Set, new OrtbKeyframe(start, 0, value, OrtbEase.Linear));
            }

            private void HandleEaseOrAdd(OrtbTargetRef target, OrtbTrackMode mode, JsValue[] args)
            {
                var ch = RequireTargetChannel(target, args.At(0));
                if (mode == OrtbTrackMode.Add && ch.IsColor)
                    throw new OrtbScriptException("script.api", $"Add changes are not allowed on color channel '{ch.Name}'.");
                long value = ConvertChannelValue(ch, args.At(1), mode == OrtbTrackMode.Add ? "add.amount" : "ease.to");
                var when = RequireOptionsObject(args.At(2), "when");
                long start = ParseWhenStart(when);
                long duration = ParseWhenDuration(when, start, "duration", "beats", defaultZero: false);
                OrtbEase ease = ParseOptionalEase(GetOwn(when, "ease"));
                AddKeyframe(target, ch.Channel, mode, new OrtbKeyframe(start, duration, value, ease));
            }

            private void HandlePulse(OrtbTargetRef target, JsValue[] args)
            {
                var ch = RequireTargetChannel(target, args.At(0));
                if (ch.IsColor)
                    throw new OrtbScriptException("script.api", $"Pulse is not allowed on color channel '{ch.Name}'.");
                long amount = ConvertChannelValue(ch, args.At(1), "pulse.amount");
                if (amount == long.MinValue)
                    throw new OrtbScriptException("script.api", "pulse.amount is out of range.");
                var when = RequireOptionsObject(args.At(2), "when");
                long start = ParseWhenStart(when);
                long attack = ParseWhenDuration(when, start, "attack", "attackBeats", defaultZero: true);
                Int128 releaseStart128 = (Int128)start + attack;
                if (releaseStart128 > OrtbLimits.MaxScriptTimeMagnitudeTicks || releaseStart128 < -OrtbLimits.MaxScriptTimeMagnitudeTicks)
                    throw new OrtbScriptException("script.api", "pulse release start exceeds +/-2^53 tick bounds.");
                long releaseStart = (long)releaseStart128;
                long release = ParseWhenDuration(when, releaseStart, "release", "releaseBeats", defaultZero: false);
                OrtbEase ease = ParseOptionalEase(GetOwn(when, "ease"));

                AddKeyframe(target, ch.Channel, OrtbTrackMode.Add, new OrtbKeyframe(start, attack, amount, ease));
                AddKeyframe(target, ch.Channel, OrtbTrackMode.Add, new OrtbKeyframe(releaseStart, release, -amount, ease));
            }

            private void HandleClear(OrtbTargetRef target, JsValue[] args)
            {
                var ch = RequireTargetChannel(target, args.At(0));
                if (!ch.IsColor)
                    throw new OrtbScriptException("script.api", $"clear() is only allowed on color channels, not '{ch.Name}'.");
                long start = args.Length < 2 || args.At(1).IsUndefined() ? 0L : RequireTick(args.At(1), "clear.start");
                AddKeyframe(target, ch.Channel, OrtbTrackMode.Set, new OrtbKeyframe(start, 0, null, OrtbEase.Linear));
            }

            private void HandleTypingStyle(OrtbTargetRef target, JsValue optsVal)
            {
                if (typingStyles.Count >= limits.MaxTypingStyles)
                    throw new OrtbScriptException("limit.timeline", $"Typing style count exceeds limit {limits.MaxTypingStyles}.");
                var opts = RequireOptionsObject(optsVal, "style");
                var style = new OrtbTypingStyle { Section = target.Index };
                JsValue fontVal = GetOwn(opts, "font");
                if (!fontVal.IsUndefined() && !fontVal.IsNull())
                    style.FontAssetIndex = RequireAssetHandle(fontVal, OrtbAssetKind.Font, "style.font");
                JsValue sizeVal = GetOwn(opts, "size");
                if (!sizeVal.IsUndefined())
                    style.FontSize = RequireWholeIntInRange(sizeVal, 0, int.MaxValue, "style.size");
                JsValue boldVal = GetOwn(opts, "bold");
                if (!boldVal.IsUndefined())
                {
                    if (!boldVal.IsBoolean()) throw new OrtbScriptException("script.api", "style.bold must be a boolean.");
                    style.Bold = boldVal.AsBoolean();
                }
                JsValue alignVal = GetOwn(opts, "align");
                if (!alignVal.IsUndefined())
                {
                    if (!alignVal.IsString() || !OrtbNames.TryParseAlign(alignVal.AsString(), out var align))
                        throw new OrtbScriptException("script.api", "style.align must be 'left', 'center', or 'right'.");
                    style.Align = align;
                }
                typingStyles.Add(style);
            }

            private void AddKeyframe(OrtbTargetRef target, OrtbChannel channel, OrtbTrackMode mode, OrtbKeyframe kf)
            {
                if (totalKeyframeCount >= limits.MaxTotalKeyframes)
                    throw new OrtbScriptException("limit.timeline", $"Total keyframe count exceeds limit {limits.MaxTotalKeyframes}.");
                var key = (target, channel, mode);
                if (!scriptTrackMap.TryGetValue(key, out var track))
                {
                    if (tracks.Count >= limits.MaxTracks)
                        throw new OrtbScriptException("limit.timeline", $"Track count exceeds limit {limits.MaxTracks}.");
                    track = new OrtbTrack { Target = target, Channel = channel, Mode = mode };
                    scriptTrackMap[key] = track;
                    tracks.Add(track);
                }
                if (track.Keyframes.Count >= limits.MaxKeyframesPerTrack)
                    throw new OrtbScriptException("limit.timeline", $"Track keyframe count exceeds limit {limits.MaxKeyframesPerTrack}.");
                track.Keyframes.Add(kf);
                totalKeyframeCount++;
            }

            private void AddReaction(JsValue triggerVal, JsValue filterVal, JsValue effectsVal)
            {
                if (!triggerVal.IsString() || !OrtbNames.TryParseTrigger(triggerVal.AsString(), out var trigger))
                    throw new OrtbScriptException("script.api", $"Unknown reaction trigger '{triggerVal}'.");
                if (reactions.Count >= limits.MaxReactions)
                    throw new OrtbScriptException("limit.timeline", $"Reaction count exceeds limit {limits.MaxReactions}.");

                var reaction = new OrtbReaction { Trigger = trigger };
                if (!filterVal.IsUndefined() && !filterVal.IsNull())
                {
                    var filter = RequireOptionsObject(filterVal, "on.filter");
                    JsValue keysVal = GetOwn(filter, "keys");
                    if (!keysVal.IsUndefined() && !keysVal.IsNull())
                        reaction.Keys = ParseKeyFilterArray(keysVal);
                    JsValue typesVal = GetOwn(filter, "types");
                    if (!typesVal.IsUndefined() && !typesVal.IsNull())
                        reaction.NoteTypes = ParseNoteTypeFilterArray(typesVal);
                    JsValue judgVal = GetOwn(filter, "judgments");
                    if (!judgVal.IsUndefined() && !judgVal.IsNull())
                        reaction.Judgments = ParseJudgmentFilterArray(judgVal);
                    JsValue fromVal = GetOwn(filter, "from");
                    if (!fromVal.IsUndefined() && !fromVal.IsNull())
                        reaction.FromTicks = RequireTick(fromVal, "filter.from");
                    JsValue untilVal = GetOwn(filter, "until");
                    if (!untilVal.IsUndefined() && !untilVal.IsNull())
                        reaction.UntilTicks = RequireTick(untilVal, "filter.until");
                }

                if (!effectsVal.IsArray())
                    throw new OrtbScriptException("script.api", "on() effects must be an array.");
                var arr = effectsVal.AsArray();
                int count = (int)arr.Length;
                if (count == 0)
                    throw new OrtbScriptException("script.api", "on() requires at least one effect.");
                if (count > limits.MaxEffectsPerReaction)
                    throw new OrtbScriptException("limit.timeline", $"Reaction effect count {count} exceeds limit {limits.MaxEffectsPerReaction}.");

                for (int i = 0; i < count; i++)
                {
                    var effObj = RequireOptionsObject(arr.Get((uint)i), $"effects[{i}]");
                    var target = RequireTargetHandle(GetOwn(effObj, "target"), allowEventTarget: true, $"effects[{i}].target");
                    var ch = RequireTargetChannel(target, GetOwn(effObj, "channel"));
                    long amount = ConvertChannelValue(ch, GetOwn(effObj, "amount"), $"effects[{i}].amount");
                    JsValue atkVal = GetOwn(effObj, "attack");
                    JsValue holdVal = GetOwn(effObj, "hold");
                    JsValue relVal = GetOwn(effObj, "release");
                    long attack = atkVal.IsUndefined() ? 0 : RequireDuration(atkVal, $"effects[{i}].attack");
                    long hold = holdVal.IsUndefined() ? 0 : RequireDuration(holdVal, $"effects[{i}].hold");
                    long release = relVal.IsUndefined() ? 0 : RequireDuration(relVal, $"effects[{i}].release");
                    OrtbEase ease = ParseOptionalEase(GetOwn(effObj, "ease"));

                    reaction.Effects.Add(new OrtbEffect
                    {
                        Target = target,
                        Channel = ch.Channel,
                        Amount = amount,
                        AttackTicks = attack,
                        HoldTicks = hold,
                        ReleaseTicks = release,
                        Ease = ease
                    });
                }
                reactions.Add(reaction);
            }

            private void AppendLog(JsValue textVal)
            {
                if (logs.Count >= limits.MaxLogLines) return;
                string line = textVal.IsUndefined() ? "" : TypeConverter.ToString(textVal);
                if (line.Length > limits.MaxLogLineLength)
                    line = line[..limits.MaxLogLineLength];
                logs.Add(line);
            }

            private static JsValue GetOwn(ObjectInstance obj, string key) =>
                obj.HasOwnProperty(key) ? obj.Get(key) : JsValue.Undefined;

            private long ParseWhenStart(ObjectInstance when)
            {
                JsValue startVal = GetOwn(when, "start");
                JsValue startBeatVal = GetOwn(when, "startBeat");
                bool hasTick = !startVal.IsUndefined();
                bool hasBeat = !startBeatVal.IsUndefined();
                if (hasTick && hasBeat)
                    throw new OrtbScriptException("script.api", "when cannot specify both 'start' and 'startBeat'.");
                if (!hasTick && !hasBeat)
                    throw new OrtbScriptException("script.api", "when must specify either 'start' or 'startBeat'.");
                return hasTick ? RequireTick(startVal, "when.start") : beatClock.Beat(RequireFiniteNumber(startBeatVal, "when.startBeat"));
            }

            private long ParseWhenDuration(ObjectInstance when, long startTicks, string tickKey, string beatKey, bool defaultZero)
            {
                JsValue tickVal = GetOwn(when, tickKey);
                JsValue beatVal = GetOwn(when, beatKey);
                bool hasTick = !tickVal.IsUndefined();
                bool hasBeat = !beatVal.IsUndefined();
                if (hasTick && hasBeat)
                    throw new OrtbScriptException("script.api", $"when cannot specify both '{tickKey}' and '{beatKey}'.");
                if (!hasTick && !hasBeat)
                {
                    if (defaultZero) return 0;
                    throw new OrtbScriptException("script.api", $"when must specify either '{tickKey}' or '{beatKey}'.");
                }
                if (hasTick) return RequireDuration(tickVal, $"when.{tickKey}");
                double beats = RequireFiniteNumber(beatVal, $"when.{beatKey}");
                if (beats < 0.0)
                    throw new OrtbScriptException("script.api", $"when.{beatKey} cannot be negative.");
                long endTicks = beatClock.Beat(beatClock.BeatAt(startTicks) + beats);
                long dur = endTicks - startTicks;
                if (dur < 0 || dur > OrtbLimits.MaxScriptTimeMagnitudeTicks)
                    throw new OrtbScriptException("script.api", $"when.{beatKey} computed duration {dur} is out of range.");
                return dur;
            }

            private static OrtbEase ParseOptionalEase(JsValue easeVal)
            {
                if (easeVal.IsUndefined()) return OrtbEase.Linear;
                if (!easeVal.IsString() || !OrtbNames.TryParseEase(easeVal.AsString(), out var ease))
                    throw new OrtbScriptException("script.api", $"Unknown ease '{easeVal}'.");
                return ease;
            }

            private static List<byte> ParseKeyFilterArray(JsValue val)
            {
                if (!val.IsArray()) throw new OrtbScriptException("script.api", "filter.keys must be an array.");
                var arr = val.AsArray();
                var list = new List<byte>((int)arr.Length);
                for (uint i = 0; i < arr.Length; i++)
                    list.Add((byte)RequireWholeIntInRange(arr.Get(i), 0, FormatKeys.KeyCount - 1, $"filter.keys[{i}]"));
                return list;
            }

            private static List<OrtmNoteKind> ParseNoteTypeFilterArray(JsValue val)
            {
                if (!val.IsArray()) throw new OrtbScriptException("script.api", "filter.types must be an array.");
                var arr = val.AsArray();
                var list = new List<OrtmNoteKind>((int)arr.Length);
                for (uint i = 0; i < arr.Length; i++)
                {
                    JsValue item = arr.Get(i);
                    if (!item.IsString()) throw new OrtbScriptException("script.api", $"filter.types[{i}] must be a string.");
                    OrtmNoteKind kind = item.AsString() switch
                    {
                        "tap" => OrtmNoteKind.Tap,
                        "hold" => OrtmNoteKind.Hold,
                        "catch" => OrtmNoteKind.Catch,
                        "typing" => OrtmNoteKind.Typing,
                        _ => throw new OrtbScriptException("script.api", $"Unknown note type '{item.AsString()}'.")
                    };
                    list.Add(kind);
                }
                return list;
            }

            private static List<byte> ParseJudgmentFilterArray(JsValue val)
            {
                if (!val.IsArray()) throw new OrtbScriptException("script.api", "filter.judgments must be an array.");
                var arr = val.AsArray();
                var list = new List<byte>((int)arr.Length);
                for (uint i = 0; i < arr.Length; i++)
                {
                    JsValue item = arr.Get(i);
                    if (!item.IsString()) throw new OrtbScriptException("script.api", $"filter.judgments[{i}] must be a string.");
                    byte j = item.AsString() switch
                    {
                        "marvelous" => 0,
                        "perfect" => 1,
                        "great" => 2,
                        "good" => 3,
                        "bad" => 4,
                        "miss" => 5,
                        _ => throw new OrtbScriptException("script.api", $"Unknown judgment '{item.AsString()}'.")
                    };
                    list.Add(j);
                }
                return list;
            }

            private static ObjectInstance RequireOptionsObject(JsValue val, string name)
            {
                if (!val.IsObject() || val.IsArray() || val.IsNull())
                    throw new OrtbScriptException("script.api", $"{name} must be an options object.");
                return val.AsObject();
            }

            private int RequireAssetHandle(JsValue val, OrtbAssetKind expectedKind, string name)
            {
                if (!val.IsObject() || !assetHandles.TryGetValue(val.AsObject(), out var entry))
                    throw new OrtbScriptException("script.api", $"{name} must be a valid asset handle.");
                if (entry.Kind != expectedKind)
                    throw new OrtbScriptException("script.api", $"{name} expected a {expectedKind} asset handle, got {entry.Kind}.");
                return entry.Index;
            }

            private OrtbTargetRef RequireTargetHandle(JsValue val, bool allowEventTarget, string name)
            {
                if (!val.IsObject() || !targetHandles.TryGetValue(val.AsObject(), out var entry))
                    throw new OrtbScriptException("script.api", $"{name} must be a valid target handle.");
                if (entry.IsEventTarget && !allowEventTarget)
                    throw new OrtbScriptException("script.api", $"{name} cannot be an event target here.");
                return entry.Target;
            }

            private static OrtbChannelInfo RequireTargetChannel(OrtbTargetRef target, JsValue channelVal)
            {
                if (!channelVal.IsString() || !OrtbChannelInfo.TryGetByName(channelVal.AsString(), out var info))
                    throw new OrtbScriptException("script.api", $"Unknown channel '{channelVal}'.");
                if (!info.AcceptsTarget(target.Kind))
                    throw new OrtbScriptException("script.api", $"Target {target.Kind} does not accept channel '{info.Name}'.");
                return info;
            }

            private static long ConvertChannelValue(OrtbChannelInfo ch, JsValue val, string name)
            {
                double n = RequireFiniteNumber(val, name);
                if (ch.IsColor)
                {
                    if (n < 0.0 || n > uint.MaxValue || Math.Truncate(n) != n)
                        throw new OrtbScriptException("script.api", $"{name} must be a whole 32-bit unsigned color integer.");
                    return (long)(uint)n;
                }
                double scaled = Math.Round(n * 1000.0, MidpointRounding.AwayFromZero);
                // (double)long.MaxValue rounds up to 2^63, which is 1 above Int64.MaxValue, so exclude it with >=.
                if (!double.IsFinite(scaled) || scaled >= (double)long.MaxValue || scaled < (double)long.MinValue)
                    throw new OrtbScriptException("script.api", $"{name} ({n}) exceeds stored integer bounds.");
                return (long)scaled;
            }

            private static double RequireFiniteNumber(JsValue val, string name)
            {
                if (!val.IsNumber())
                    throw new OrtbScriptException("script.api", $"{name} must be a finite number.");
                double n = val.AsNumber();
                if (!double.IsFinite(n))
                    throw new OrtbScriptException("script.api", $"{name} must be a finite number.");
                return n;
            }

            private static int RequireWholeIntInRange(JsValue val, int min, int max, string name)
            {
                double n = RequireFiniteNumber(val, name);
                if (Math.Truncate(n) != n || n < min || n > max)
                    throw new OrtbScriptException("script.api", $"{name} must be a whole integer in {min}..{max}.");
                return (int)n;
            }

            private static long RequireWholeLong(JsValue val, string name)
            {
                double n = RequireFiniteNumber(val, name);
                if (Math.Truncate(n) != n || Math.Abs(n) > OrtbLimits.MaxScriptTimeMagnitudeTicks)
                    throw new OrtbScriptException("script.api", $"{name} must be a whole integer within +/-2^53.");
                return (long)n;
            }

            private static long RequireTick(JsValue val, string name)
            {
                double n = RequireFiniteNumber(val, name);
                if (Math.Abs(n) > OrtbLimits.MaxScriptTimeMagnitudeTicks)
                    throw new OrtbScriptException("script.api", $"{name} ({n}) exceeds +/-2^53 tick bounds.");
                double rounded = Math.Round(n, MidpointRounding.AwayFromZero);
                if (Math.Abs(rounded) > OrtbLimits.MaxScriptTimeMagnitudeTicks)
                    throw new OrtbScriptException("script.api", $"{name} ({n}) exceeds +/-2^53 tick bounds.");
                return (long)rounded;
            }

            private static long RequireDuration(JsValue val, string name)
            {
                long ticks = RequireTick(val, name);
                if (ticks < 0)
                    throw new OrtbScriptException("script.api", $"{name} cannot be negative ({ticks}).");
                return ticks;
            }

            private static long ClampScriptReadableTick(long ticks)
            {
                if (Math.Abs(ticks) > OrtbLimits.MaxScriptTimeMagnitudeTicks)
                    throw new OrtbScriptException("script.api", $"Chart time {ticks} exceeds +/-2^53 script tick bounds.");
                return ticks;
            }

            private static string NoteKindName(OrtmNoteKind kind) => kind switch
            {
                OrtmNoteKind.Tap => "tap",
                OrtmNoteKind.Hold => "hold",
                OrtmNoteKind.Catch => "catch",
                OrtmNoteKind.Typing => "typing",
                _ => "tap"
            };
        }
    }
}
