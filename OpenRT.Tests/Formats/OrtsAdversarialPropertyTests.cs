using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Skinning;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class OrtsAdversarialPropertyTests
    {
        private const int TimeoutBudgetMs = HangGuard.LimitMs;
        private const ulong BaseSeed = 20261124UL;
        private const int ShrinkBudget = 200;

        private static readonly byte[] ValidPng = CreateValidPngBytes();
        private static readonly byte[] ValidJpeg = CreateValidJpegBytes();
        private static readonly byte[] ValidWav = Encoding.ASCII.GetBytes("RIFF\x24\x00\x00\x00WAVEfmt \x10\x00\x00\x00");
        private static readonly byte[] ValidOgg = { (byte)'O', (byte)'g', (byte)'g', (byte)'S', 0x00, 0x02, 0x00, 0x00 };
        private static readonly byte[] ValidMp3Id3 = { (byte)'I', (byte)'D', (byte)'3', 0x03, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
        private static readonly byte[] ValidMp3Frame = { 0xFF, 0xFB, 0x90, 0x00, 0x00, 0x00 };
        private static readonly string[] ShapeTypes = OrtsDefaults.ValidShapeTypes.OrderBy(s => s, StringComparer.Ordinal).ToArray();
        private static readonly string[] SnapModes = { "nearest", "forward", "global" };

        private string root = "";

        private sealed record PropertyFailure(string Kind, string Detail);

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-orts-adv-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static byte[] CreateValidPngBytes() =>
            TestImages.Png(new RgbaImage(2, 2, new RgbaPixel(0x42, 0x84, 0xC6, 0xFF)));

        private static byte[] CreateValidJpegBytes() =>
            TestImages.Jpeg(new RgbaImage(2, 2, new RgbaPixel(0xC6, 0x84, 0x42, 0xFF)));

        private static ulong SplitMix64(ulong x)
        {
            x += 0x9E3779B97F4A7C15UL;
            x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
            x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
            return x ^ (x >> 31);
        }

        private static Random CreateRng(int run, int domainTag)
        {
            ulong mixed = SplitMix64(BaseSeed ^ ((ulong)(uint)domainTag << 32) ^ (uint)run);
            return new Random(unchecked((int)(mixed ^ (mixed >> 32))));
        }

        private static void ForAll<T>(
            string propertyName,
            int seedDomain,
            int cases,
            Func<Random, int, T> generate,
            Func<T, PropertyFailure?> check,
            Func<T, IEnumerable<T>> shrinkCandidates,
            Func<T, string> describe) where T : notnull
        {
            var sw = Stopwatch.StartNew();
            var ct = TestContext.CurrentContext.CancellationToken;
            for (int i = 0; i < cases; i++)
            {
                if (ct.IsCancellationRequested || sw.ElapsedMilliseconds >= TimeoutBudgetMs)
                    Assert.Fail(HangGuard.Message($"{propertyName} to finish; it stopped at case {i}/{cases}"));

                T sample = generate(CreateRng(i, seedDomain), i);
                var failure = SafeCheck(check, sample);
                if (failure != null)
                {
                    var (minSample, minFailure, replays) = Shrink(sample, failure, check, shrinkCandidates, sw);
                    Assert.Fail(
                        $"{propertyName} failed at case {i} (domain {seedDomain}, shrunk in {replays} replay(s)).\n" +
                        $"Minimal counterexample: {describe(minSample)}\n" +
                        $"Failure: [{minFailure.Kind}] {minFailure.Detail}");
                }
            }
        }

        private static PropertyFailure? SafeCheck<T>(Func<T, PropertyFailure?> check, T value)
        {
            try { return check(value); }
            catch (Exception ex) when (ex is not AssertionException)
            {
                return new PropertyFailure("Unhandled:" + ex.GetType().Name, $"{ex.Message}\n{ex.StackTrace}");
            }
        }

        private static (T Value, PropertyFailure Failure, int Replays) Shrink<T>(
            T value,
            PropertyFailure failure,
            Func<T, PropertyFailure?> check,
            Func<T, IEnumerable<T>> shrinkCandidates,
            Stopwatch sw)
        {
            int replays = 0;
            bool improved = true;
            while (improved && replays < ShrinkBudget && sw.ElapsedMilliseconds < TimeoutBudgetMs)
            {
                improved = false;
                foreach (var candidate in shrinkCandidates(value))
                {
                    if (replays >= ShrinkBudget || sw.ElapsedMilliseconds >= TimeoutBudgetMs)
                        break;
                    replays++;
                    var next = SafeCheck(check, candidate);
                    if (next != null)
                    {
                        value = candidate;
                        failure = next;
                        improved = true;
                        break;
                    }
                }
            }
            return (value, failure, replays);
        }

        private static byte[] BuildPackageBytes(byte[] skinJsonBytes, IEnumerable<(string Name, byte[] Data)> extras)
        {
            using var archive = PackageArchive.Create();
            archive.SetEntry(OrtsPackage.SkinEntryName, skinJsonBytes, CompressionLevel.NoCompression);
            foreach (var (name, data) in extras)
                archive.SetEntry(name, data, CompressionLevel.NoCompression);
            using var ms = new MemoryStream();
            archive.Save(ms);
            return ms.ToArray();
        }

        private static byte[] BuildRawZip(params (string Name, byte[] Data, CompressionLevel Level)[] entries)
        {
            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: Encoding.UTF8))
            {
                foreach (var (name, data, level) in entries)
                {
                    var e = zip.CreateEntry(name, level);
                    using var s = e.Open();
                    s.Write(data, 0, data.Length);
                }
            }
            return ms.ToArray();
        }

        private static string RandomOrtsColor(Random rng, bool allowLowercase = false)
        {
            byte r = (byte)rng.Next(256);
            byte g = (byte)rng.Next(256);
            byte b = (byte)rng.Next(256);
            bool withAlpha = rng.Next(2) == 0;
            string hex = withAlpha
                ? $"#{r:X2}{g:X2}{b:X2}{(byte)rng.Next(256):X2}"
                : $"#{r:X2}{g:X2}{b:X2}";
            return allowLowercase && rng.Next(2) == 0 ? hex.ToLowerInvariant() : hex;
        }

        private static JsonElement ParseJsonElement(string rawJson)
        {
            using var doc = JsonDocument.Parse(rawJson);
            return doc.RootElement.Clone();
        }

        private static JsonElement RandomUnknownElement(Random rng) => rng.Next(6) switch
        {
            0 => ParseJsonElement("null"),
            1 => ParseJsonElement(rng.Next(2) == 0 ? "true" : "false"),
            2 => ParseJsonElement(rng.Next(-5000, 5000).ToString(CultureInfo.InvariantCulture)),
            3 => ParseJsonElement(JsonSerializer.Serialize($"u-{rng.Next(1000)}-é")),
            4 => ParseJsonElement($"[{rng.Next(10)},\"x\",null]"),
            _ => ParseJsonElement($"{{\"nested\":{rng.Next(99)},\"flag\":true}}")
        };

        private static double RoundDouble(Random rng, double min, double max) =>
            Math.Round(min + rng.NextDouble() * (max - min), 2);

        private static bool DictionariesEqual<TKey, TVal>(
            IReadOnlyDictionary<TKey, TVal> a,
            IReadOnlyDictionary<TKey, TVal> b,
            Func<TVal, TVal, bool> eq) where TKey : notnull
        {
            if (a.Count != b.Count) return false;
            foreach (var (k, v) in a)
            {
                if (!b.TryGetValue(k, out var bv) || !eq(v, bv)) return false;
            }
            return true;
        }

        private static bool JsonRawEquals(JsonElement a, JsonElement b) =>
            JsonNode.DeepEquals(JsonNode.Parse(a.GetRawText()), JsonNode.Parse(b.GetRawText()));

        private static bool JsonRawEquals(string aRaw, string bRaw) =>
            JsonNode.DeepEquals(JsonNode.Parse(aRaw), JsonNode.Parse(bRaw));

        // The game hands these colors, and every per-key color, to its canvas as they are.
        private static readonly string[] TextOnlyColors = { "border", "label", "approachCircle", "holdNote", "holdNoteActive" };

        // An object among them comes back as text with the same channels and alpha; any other value comes back as it was.
        private static bool KeptAsWritten(JsonElement exported, JsonNode original, bool textOnly)
        {
            if (!textOnly || original is not JsonObject color) return JsonRawEquals(exported.GetRawText(), original.ToJsonString());
            string text = $"rgba({color["r"]!.ToJsonString()}, {color["g"]!.ToJsonString()}, {color["b"]!.ToJsonString()}, {color["a"]!.ToJsonString()})";
            return exported.ValueKind == JsonValueKind.String && exported.GetString() == text;
        }

        // =====================================================================
        // Vector 1: .orts Read -> Write -> Read Idempotency & Unknown/Extra Preservation
        // =====================================================================

        private sealed record ValidOrtsCase(OrtsSkin Skin, bool IncludeBomOnInitial);

        [Test]
        public void Vector1_OrtsReadWriteRead_IdempotencyAndUnknownPreservation()
        {
            ForAll(
                nameof(Vector1_OrtsReadWriteRead_IdempotencyAndUnknownPreservation),
                seedDomain: 101,
                cases: 240,
                generate: GenerateValidOrtsCase,
                check: CheckValidOrtsRoundTrip,
                shrinkCandidates: ShrinkValidOrtsCase,
                describe: c => $"Name='{c.Skin.Name}', Minor={c.Skin.FormatMinorVersion}, BOM={c.IncludeBomOnInitial}, ExtraCount={c.Skin.ExtraEntries.Count}");
        }

        private static ValidOrtsCase GenerateValidOrtsCase(Random rng, int run)
        {
            var skin = new OrtsSkin
            {
                FormatMajorVersion = 1,
                FormatMinorVersion = rng.Next(4) == 0 ? rng.Next(1, 5) : 0,
                Name = rng.Next(6) == 0 ? "" : $"Skin-{run}-{rng.Next(999)}-★",
                Author = rng.Next(4) == 0 ? "" : $"Author-{rng.Next(500)}",
                SkinVersion = rng.Next(4) == 0 ? "" : $"{rng.Next(1, 5)}.{rng.Next(10)}",
                Description = rng.Next(4) == 0 ? "" : $"Desc {rng.Next(1000)}",
                Accent = RandomOrtsColor(rng)
            };

            skin.Keys.Fill = RandomOrtsColor(rng);
            skin.Keys.PressedFill = rng.Next(8) == 0 ? "#11223300" : RandomOrtsColor(rng);
            skin.Keys.Border = RandomOrtsColor(rng);
            skin.Keys.BorderWidth = RoundDouble(rng, 0.0, 10.0);

            skin.Labels.Shown = rng.Next(2) == 0;
            skin.Labels.Size = RoundDouble(rng, 0.0, 50.0);
            skin.Labels.PressedSize = rng.Next(2) == 0 ? RoundDouble(rng, 0.0, 52.0) : null;
            skin.Labels.Color = RandomOrtsColor(rng);
            skin.Labels.PressedColor = RandomOrtsColor(rng);

            skin.Approach.Color = RandomOrtsColor(rng);
            skin.Approach.Thickness = RoundDouble(rng, 1.0, 20.0);

            skin.Hold.Color = rng.Next(3) == 0 ? null : RandomOrtsColor(rng);
            skin.Hold.HeldColor = rng.Next(3) == 0 ? null : RandomOrtsColor(rng);
            skin.Hold.Opacity = RoundDouble(rng, 0.0, 1.0);

            skin.Judgments.Colors.Marvelous = RandomOrtsColor(rng);
            skin.Judgments.Colors.Perfect = RandomOrtsColor(rng);
            skin.Judgments.Colors.Great = RandomOrtsColor(rng);
            skin.Judgments.Colors.Good = RandomOrtsColor(rng);
            skin.Judgments.Colors.Bad = RandomOrtsColor(rng);
            skin.Judgments.Colors.Miss = RandomOrtsColor(rng);

            // Populate subsets up to all 41 keys (0..40)
            bool fullKeys = run % 10 == 0;
            for (byte k = 0; k < FormatKeys.KeyCount; k++)
            {
                if (fullKeys || rng.Next(5) == 0) skin.Keys.Fills[k] = RandomOrtsColor(rng);
                if (fullKeys || rng.Next(5) == 0) skin.Keys.PressedFills[k] = RandomOrtsColor(rng);
                if (fullKeys || rng.Next(5) == 0) skin.Keys.Borders[k] = RandomOrtsColor(rng);
                if (fullKeys || rng.Next(5) == 0) skin.Labels.Colors[k] = RandomOrtsColor(rng);
                if (fullKeys || rng.Next(5) == 0) skin.Approach.Colors[k] = RandomOrtsColor(rng);
                if (fullKeys || rng.Next(5) == 0) skin.Hold.Colors[k] = RandomOrtsColor(rng);
                if (fullKeys || rng.Next(5) == 0) skin.Hold.HeldColors[k] = RandomOrtsColor(rng);

                int imgMode = rng.Next(fullKeys ? 3 : 12);
                if (imgMode == 0)
                    skin.Keys.Images[k] = OrtsAssetRef<OrtsImage>.Null;
                else if (imgMode == 1)
                {
                    bool jpeg = rng.Next(2) == 0;
                    string path = $"images/key-{k}.{(jpeg ? "jpg" : "png")}";
                    skin.ExtraEntries[path] = jpeg ? ValidJpeg : ValidPng;
                    var img = new OrtsImage(path, rng.Next(2) == 0 ? 1.0 : RoundDouble(rng, 0.1, 3.0));
                    if (rng.Next(3) == 0) img.UnknownFields["xImgMeta"] = RandomUnknownElement(rng);
                    skin.Keys.Images[k] = OrtsAssetRef<OrtsImage>.Present(img);
                }
            }

            PopulateValidAssetsAndExtras(rng, skin);
            return new ValidOrtsCase(skin, rng.Next(5) == 0);
        }

        private static void PopulateValidAssetsAndExtras(Random rng, OrtsSkin skin)
        {
            foreach (string name in OrtsDefaults.JudgmentImageNames)
            {
                int state = rng.Next(3);
                if (state == 1) skin.Judgments.Images.Set(name, OrtsAssetRef<OrtsImage>.Null);
                else if (state == 2)
                {
                    string path = $"images/j-{name}.png";
                    skin.ExtraEntries[path] = ValidPng;
                    var img = new OrtsImage(path, rng.Next(2) == 0 ? 1.0 : RoundDouble(rng, 0.1, 3.0));
                    if (rng.Next(2) == 0) img.UnknownFields["xJImg"] = RandomUnknownElement(rng);
                    skin.Judgments.Images.Set(name, OrtsAssetRef<OrtsImage>.Present(img));
                }
            }

            foreach (string name in OrtsDefaults.SoundNames)
            {
                int state = rng.Next(3);
                if (state == 1) skin.Sounds.Set(name, OrtsAssetRef<string>.Null);
                else if (state == 2)
                {
                    string path = rng.Next(2) == 0 ? $"sounds/{name}.wav" : $"sounds/{name}.ogg";
                    skin.ExtraEntries[path] = path.EndsWith(".wav") ? ValidWav : ValidOgg;
                    skin.Sounds.Set(name, OrtsAssetRef<string>.Present(path));
                }
            }

            foreach (string name in OrtsDefaults.HitsoundNames)
            {
                int state = rng.Next(5);
                if (state == 1) skin.Hitsounds.Set(name, OrtsAssetRef<string>.Null);
                else if (state == 2)
                {
                    string path = rng.Next(2) == 0 ? $"hits/{name}.mp3" : $"hits/{name}.wav";
                    skin.ExtraEntries[path] = path.EndsWith(".mp3") ? (rng.Next(2) == 0 ? ValidMp3Id3 : ValidMp3Frame) : ValidWav;
                    skin.Hitsounds.Set(name, OrtsAssetRef<string>.Present(path));
                }
            }

            if (rng.Next(2) == 0)
            {
                var snap = new OrtsSnapColoring
                {
                    Enabled = rng.Next(2) == 0,
                    Mode = SnapModes[rng.Next(SnapModes.Length)],
                    HoldRings = rng.Next(2) == 0
                };
                foreach (string div in OrtsDefaults.SnapDivisions)
                    if (rng.Next(2) == 0) snap.Colors[div] = RandomOrtsColor(rng);
                if (rng.Next(2) == 0) snap.UnknownColorFields["32"] = RandomUnknownElement(rng);
                if (rng.Next(2) == 0) snap.UnknownFields["xSnap"] = RandomUnknownElement(rng);
                skin.NoteColoring.Snap = snap;
            }

            if (rng.Next(2) == 0)
            {
                var sim = new OrtsSimultaneousColoring
                {
                    Enabled = rng.Next(3) == 0 ? null : rng.Next(2) == 0,
                    Color = rng.Next(3) == 0 ? null : RandomOrtsColor(rng)
                };
                if (rng.Next(2) == 0) sim.UnknownFields["xSim"] = RandomUnknownElement(rng);
                skin.NoteColoring.Simultaneous = sim;
            }

            if (rng.Next(2) == 0)
            {
                skin.Typing.TextSize = rng.Next(2) == 0 ? RoundDouble(rng, 12.0, 120.0) : null;
                skin.Typing.Padding = rng.Next(2) == 0 ? RoundDouble(rng, 0.0, 100.0) : null;
                skin.Typing.BoxFill = rng.Next(2) == 0 ? RandomOrtsColor(rng) : null;
                skin.Typing.BoxBorder = rng.Next(2) == 0 ? RandomOrtsColor(rng) : null;
                skin.Typing.TypedColor = rng.Next(2) == 0 ? RandomOrtsColor(rng) : null;
                skin.Typing.WrongColor = rng.Next(2) == 0 ? RandomOrtsColor(rng) : null;
                skin.Typing.CurrentColor = rng.Next(2) == 0 ? RandomOrtsColor(rng) : null;
                skin.Typing.UntypedColor = rng.Next(2) == 0 ? RandomOrtsColor(rng) : null;
                skin.Typing.CurrentGlow = rng.Next(2) == 0 ? RandomOrtsColor(rng) : null;
                skin.Typing.TimeBarColor = rng.Next(2) == 0 ? RandomOrtsColor(rng) : null;
                skin.Typing.TimeBarTrack = rng.Next(2) == 0 ? RandomOrtsColor(rng) : null;
            }

            skin.Keyboard.Size = RoundDouble(rng, 0.2, 3.0);
            skin.Keyboard.Spacing = RoundDouble(rng, 0.2, 3.0);
            skin.Keyboard.RowSpacing = RoundDouble(rng, 0.2, 3.0);
            skin.Keyboard.OffsetX = RoundDouble(rng, -500.0, 500.0);
            skin.Keyboard.OffsetY = RoundDouble(rng, -500.0, 500.0);
            skin.Keyboard.RowOffsets = new[] { RoundDouble(rng, -5, 10), RoundDouble(rng, -5, 10), RoundDouble(rng, -5, 10) };
            skin.Keyboard.Split = RoundDouble(rng, 0.0, 200.0);
            skin.Keyboard.Layout = rng.Next(2) == 0 ? "qwerty" : "dvorak-custom";
            skin.Keyboard.UrBarScale = RoundDouble(rng, 0.0, 2.0);

            skin.Visual.ShapeType = ShapeTypes[rng.Next(ShapeTypes.Length)];
            skin.Visual.ParticlesEnabled = rng.Next(2) == 0;
            skin.Visual.KeyPressAnimation = rng.Next(2) == 0;
            skin.Visual.KeyPressGlowIntensity = RoundDouble(rng, 0.0, 100.0);
            skin.Visual.HitGlowIntensity = RoundDouble(rng, 0.0, 100.0);
            PopulateUnknownsAndUnusedEntries(rng, skin);
        }

        private static void PopulateUnknownsAndUnusedEntries(Random rng, OrtsSkin skin)
        {
            if (rng.Next(2) == 0) skin.UnknownFields["xRoot"] = RandomUnknownElement(rng);
            if (rng.Next(2) == 0) skin.Keys.UnknownFields["xKeys"] = RandomUnknownElement(rng);
            if (rng.Next(2) == 0) skin.Labels.UnknownFields["xLabels"] = RandomUnknownElement(rng);
            if (rng.Next(2) == 0) skin.Approach.UnknownFields["xApproach"] = RandomUnknownElement(rng);
            if (rng.Next(2) == 0) skin.Hold.UnknownFields["xHold"] = RandomUnknownElement(rng);
            if (rng.Next(2) == 0) skin.Judgments.UnknownFields["xJudgments"] = RandomUnknownElement(rng);
            if (rng.Next(2) == 0) skin.Judgments.Colors.UnknownFields["xJColors"] = RandomUnknownElement(rng);
            if (rng.Next(2) == 0) skin.Judgments.Images.UnknownFields["xJImages"] = RandomUnknownElement(rng);
            if (rng.Next(2) == 0) skin.Sounds.UnknownFields["xSounds"] = RandomUnknownElement(rng);
            if (rng.Next(2) == 0) skin.Hitsounds.UnknownFields["xHitsounds"] = RandomUnknownElement(rng);
            if (rng.Next(2) == 0) skin.NoteColoring.UnknownFields["xNoteCol"] = RandomUnknownElement(rng);
            if (rng.Next(2) == 0) skin.Typing.UnknownFields["xTyping"] = RandomUnknownElement(rng);
            if (rng.Next(2) == 0) skin.Keyboard.UnknownFields["xKeyboard"] = RandomUnknownElement(rng);
            if (rng.Next(2) == 0) skin.Visual.UnknownFields["xVisual"] = RandomUnknownElement(rng);
            if (rng.Next(2) == 0) skin.RhythmTyper["colors.holdNoteThickness"] = ParseJsonElement("4.5");
            if (rng.Next(2) == 0) skin.RhythmTyper["customRt"] = RandomUnknownElement(rng);

            int unusedCount = rng.Next(0, 4);
            for (int u = 0; u < unusedCount; u++)
            {
                byte[] payload = new byte[rng.Next(0, 64)];
                rng.NextBytes(payload);
                skin.ExtraEntries[$"unused/nested/file-{u}-é.bin"] = payload;
            }
        }

        private static PropertyFailure? CheckValidOrtsRoundTrip(ValidOrtsCase sample)
        {
            byte[] initialJson = OrtsPackage.EncodeSkinJson(sample.Skin);
            byte[] jsonForPkg = sample.IncludeBomOnInitial
                ? new byte[] { 0xEF, 0xBB, 0xBF }.Concat(initialJson).ToArray()
                : initialJson;

            byte[] pkg0 = BuildPackageBytes(jsonForPkg, sample.Skin.ExtraEntries.Select(kv => (kv.Key, kv.Value)));

            OrtsReadResult read1;
            using (var ms0 = new MemoryStream(pkg0))
                read1 = OrtsPackage.Read(ms0, fallbackName: null);
            if (read1.Warnings.Count > 0)
                return new PropertyFailure("UnexpectedWarnings1", string.Join("; ", read1.Warnings.Select(w => $"{w.Code}:{w.Path}:{w.Message}")));

            byte[] write1Json = OrtsPackage.EncodeSkinJson(read1.Skin);
            using var pkg1Stream = new MemoryStream();
            OrtsPackage.Write(read1.Skin, pkg1Stream);
            pkg1Stream.Position = 0;

            var read2 = OrtsPackage.Read(pkg1Stream, fallbackName: null);
            if (read2.Warnings.Count > 0)
                return new PropertyFailure("UnexpectedWarnings2", string.Join("; ", read2.Warnings.Select(w => $"{w.Code}:{w.Path}:{w.Message}")));

            byte[] write2Json = OrtsPackage.EncodeSkinJson(read2.Skin);
            if (!write1Json.AsSpan().SequenceEqual(write2Json))
                return new PropertyFailure("NotByteIdempotent", $"write1 ({write1Json.Length}B) != write2 ({write2Json.Length}B)");

            if (!DictionariesEqual(sample.Skin.ExtraEntries, read2.Skin.ExtraEntries, (a, b) => a.AsSpan().SequenceEqual(b)))
                return new PropertyFailure("ExtraEntriesLost", $"Expected {sample.Skin.ExtraEntries.Count} entries, got {read2.Skin.ExtraEntries.Count}");

            if (!DictionariesEqual(sample.Skin.UnknownFields, read2.Skin.UnknownFields, JsonRawEquals) ||
                !DictionariesEqual(sample.Skin.Keys.UnknownFields, read2.Skin.Keys.UnknownFields, JsonRawEquals) ||
                !DictionariesEqual(sample.Skin.Judgments.Images.UnknownFields, read2.Skin.Judgments.Images.UnknownFields, JsonRawEquals) ||
                !DictionariesEqual(sample.Skin.RhythmTyper, read2.Skin.RhythmTyper, JsonRawEquals))
                return new PropertyFailure("UnknownFieldsLost", "Unknown or rhythmTyper fields diverged across round-trip.");

            foreach (string name in OrtsDefaults.JudgmentImageNames)
            {
                var orig = sample.Skin.Judgments.Images.Get(name);
                var rt = read2.Skin.Judgments.Images.Get(name);
                if (!orig.Equals(rt))
                    return new PropertyFailure("TriStateMismatch", $"judgments.images.{name} state/value diverged.");
                if (orig.IsPresent && !DictionariesEqual(orig.Value!.UnknownFields, rt.Value!.UnknownFields, JsonRawEquals))
                    return new PropertyFailure("ImageUnknownLost", $"judgments.images.{name} unknown fields lost.");
            }

            foreach (string name in OrtsDefaults.SoundNames)
                if (!sample.Skin.Sounds.Get(name).Equals(read2.Skin.Sounds.Get(name)))
                    return new PropertyFailure("SoundTriStateMismatch", $"sounds.{name} diverged.");

            var skinData = OrtsPackage.ToSkinData(read2.Skin);
            _ = NoteColours.OrtsKey(skinData.Colors, "a", pressed: true);
            _ = NoteColours.OrtsKey(skinData.Colors, " ", pressed: false);
            return null;
        }

        private static IEnumerable<ValidOrtsCase> ShrinkValidOrtsCase(ValidOrtsCase c)
        {
            if (c.IncludeBomOnInitial)
                yield return c with { IncludeBomOnInitial = false };
        }

        // =====================================================================
        // Vector 2: Non-Refusing Per-Field Fuzz (350+ mutated skin.json docs)
        // =====================================================================

        private sealed record MutatedOrtsCase(string SkinJson, (string Name, byte[] Data)[] Assets);

        private static readonly string[] BadValues =
        {
            "null", "true", "false", "[]", "{}", "0", "-1", "-999999", "999999999", "1e308", "-1e308",
            "\"\"", "\"NaN\"", "\"Infinity\"", "\"-Infinity\"", "\"#FFF\"", "\"#12345\"", "\"#GGGGGG\"",
            "\"rgb(1,2,3)\"", "\"red\"", "\"#1234567890\"", "\"../x.png\"", "\"/abs.png\"",
            "\"a\\\\b.png\"", "\"skin.json\"", "\"SKIN.JSON\"", "\"a//b.png\"", "\"dir/\"",
            "\"\\u0000.png\"", "\"images/missing.png\"",
            "\"images/wrong.txt\"", "\"images/corrupt.png\"", "\"images/trunc.png\"", "\"images/corrupt.jpg\"",
            "\"images/trunc.jpg\"", "\"images/jpeg-as-png.png\"", "\"images/png-as-jpg.jpg\"",
            "\"sounds/corrupt.wav\"", "\"sounds/corrupt.ogg\"", "\"sounds/corrupt.mp3\"",
            "{\"file\":\"images/corrupt.png\",\"scale\":999}",
            "{\"file\":\"images/trunc.png\",\"scale\":\"bad\"}",
            "{\"file\":\"images/trunc.jpg\",\"scale\":-5}",
            "{\"file\":\"../escape.png\",\"scale\":1}",
            "{\"scale\":1.5}"
        };

        private static readonly string[] BadKeyIndices =
        {
            "00", "07", "+1", "-1", "41", " 5", "5 ", "q", "space", "", "999", "0", "40"
        };

        private static readonly (string Name, byte[] Data)[] CorruptAssets =
        {
            ("images/corrupt.png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52, 0xFF, 0xFF }),
            ("images/trunc.png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
            ("images/corrupt.jpg", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0xFF, 0xC0, 0x00 }),
            ("images/trunc.jpg", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }),
            ("images/jpeg-as-png.png", ValidJpeg),
            ("images/png-as-jpg.jpg", ValidPng),
            ("images/wrong.txt", Encoding.UTF8.GetBytes("plain text")),
            ("sounds/corrupt.wav", Encoding.ASCII.GetBytes("RIFF\x00\x00\x00\x00NOPE")),
            ("sounds/corrupt.ogg", new byte[] { (byte)'O', (byte)'g', (byte)'g' }),
            ("sounds/corrupt.mp3", new byte[] { 0xFF, 0x00, 0x00, 0x00, 0x00 })
        };

        [Test]
        public void Vector2_NonRefusingPerFieldFuzz_NeverThrowsAndProjectsValidSkinData()
        {
            ForAll(
                nameof(Vector2_NonRefusingPerFieldFuzz_NeverThrowsAndProjectsValidSkinData),
                seedDomain: 202,
                cases: 360,
                generate: GenerateMutatedOrtsCase,
                check: CheckNonRefusingMutatedOrts,
                shrinkCandidates: ShrinkMutatedOrtsCase,
                describe: c => c.SkinJson.Length > 400 ? c.SkinJson[..400] + "..." : c.SkinJson);
        }

        [Test]
        public void Vector2_LoneUtf16SurrogateEscape_OrtsPackageRead_MustNotThrowUnhandledInvalidOperation()
        {
            // Lone UTF-16 surrogate escapes ("\uD800") must be rejected as ERR_ORTS_JSON_INVALID rather than escaping as InvalidOperationException.
            byte[] pkg = BuildPackageBytes(Encoding.UTF8.GetBytes("{\"version\":[1,0],\"name\":\"\\uD800\"}"), Array.Empty<(string, byte[])>());
            using var ms = new MemoryStream(pkg);
            var ex = Assert.Throws<InvalidDataException>(() => OrtsPackage.Read(ms));
            Assert.That(ex!.Message, Does.StartWith("ERR_ORTS_JSON_INVALID"));
        }

        [Test]
        public void Vector2_LoneUtf16SurrogateEscape_OrtsConverterRts_MustNotThrowUnhandledInvalidOperation()
        {
            // Lone UTF-16 surrogate escapes in .rts skin.json must return a failed OrtsConvertResult rather than throwing InvalidOperationException.
            byte[] rts = BuildRawZip((OrtsPackage.SkinEntryName, Encoding.UTF8.GetBytes("{\"name\":\"\\uD800\"}"), CompressionLevel.NoCompression));
            using var inMs = new MemoryStream(rts);
            using var outMs = new MemoryStream();
            var result = OrtsConverter.ConvertRtsToOrts(inMs, outMs, "Fallback");
            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Errors.Any(e => e.Code == "ERR_ORTS_JSON_INVALID"), Is.True);
        }

        [Test]
        public void Vector2_LoneUtf16SurrogateInUnknownAndRhythmTyper_RejectedEverywhere()
        {
            byte[] pkgUnknown = BuildPackageBytes(
                Encoding.UTF8.GetBytes("{\"version\":[1,0],\"futureObj\":{\"nested\":[\"\\uD800\"]}}"),
                Array.Empty<(string, byte[])>());
            using (var ms = new MemoryStream(pkgUnknown))
            {
                var ex = Assert.Throws<InvalidDataException>(() => OrtsPackage.Read(ms));
                Assert.That(ex!.Message, Does.StartWith("ERR_ORTS_JSON_INVALID"));
            }

            byte[] rtsKept = BuildRawZip((OrtsPackage.SkinEntryName,
                Encoding.UTF8.GetBytes("{\"colors\":{\"keyColor\":\"#112233\",\"border\":\"\\uD800\"}}"),
                CompressionLevel.NoCompression));
            using (var inMs = new MemoryStream(rtsKept))
            using (var outMs = new MemoryStream())
            {
                var result = OrtsConverter.ConvertRtsToOrts(inMs, outMs, "Fallback");
                Assert.That(result.Succeeded, Is.False);
                Assert.That(result.Errors.Any(e => e.Code == "ERR_ORTS_JSON_INVALID"), Is.True);
            }
        }

        [Test]
        public void SkinImage_HeaderDeclaringMoreThanTheDecodeLimits_IsRefusedAsInvalidAndSmallPictureIsKept()
        {
            const string json = """
            {
              "version": [1, 0],
              "keys": {
                "images": {
                  "0": { "file": "images/small.png" },
                  "1": { "file": "images/wide.png" },
                  "2": { "file": "images/wide.jpg" }
                }
              }
            }
            """;
            byte[] pkg = BuildPackageBytes(
                Encoding.UTF8.GetBytes(json),
                new (string Name, byte[] Data)[]
                {
                    ("images/small.png", ValidPng),
                    ("images/wide.png", TestImages.PngHeaderOnly(ImageDecoding.MaxSide + 1, 1, withEndChunk: true)),
                    ("images/wide.jpg", TestImages.JpegHeaderOnly(ImageDecoding.MaxSide + 1, 1))
                });

            OrtsReadResult read;
            using (var ms = new MemoryStream(pkg))
                read = OrtsPackage.Read(ms, fallbackName: null);

            Assert.That(read.Skin.Keys.Images[0].IsPresent, Is.True);
            Assert.That(read.Skin.Keys.Images.ContainsKey(1), Is.False);
            Assert.That(read.Skin.Keys.Images.ContainsKey(2), Is.False);
            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTS_IMAGE_INVALID" && w.Path == "keys.images.1"), Is.True);
            Assert.That(read.Warnings.Any(w => w.Code == "ERR_ORTS_IMAGE_INVALID" && w.Path == "keys.images.2"), Is.True);
            Assert.That(read.Warnings.Any(w => w.Path == "keys.images.0"), Is.False);
        }

        private static string PickBad(Random rng) => BadValues[rng.Next(BadValues.Length)];

        private static string BuildBadPerKeyMap(Random rng, bool isImageMap)
        {
            int count = rng.Next(1, 5);
            var parts = new List<string>(count);
            for (int i = 0; i < count; i++)
            {
                string k = BadKeyIndices[rng.Next(BadKeyIndices.Length)];
                string v = isImageMap ? PickBad(rng) : (rng.Next(3) == 0 ? $"\"{RandomOrtsColor(rng, true)}\"" : PickBad(rng));
                parts.Add($"{JsonSerializer.Serialize(k)}:{v}");
            }
            return "{" + string.Join(",", parts) + "}";
        }

        private static MutatedOrtsCase GenerateMutatedOrtsCase(Random rng, int run)
        {
            var fields = new List<string> { "\"version\":[1,0]" };
            void Add(string name, string rawVal) => fields.Add($"{JsonSerializer.Serialize(name)}:{rawVal}");

            if (rng.Next(2) == 0) Add("name", PickBad(rng));
            if (rng.Next(2) == 0) Add("author", PickBad(rng));
            if (rng.Next(2) == 0) Add("skinVersion", PickBad(rng));
            if (rng.Next(2) == 0) Add("description", PickBad(rng));
            if (rng.Next(2) == 0) Add("accent", PickBad(rng));

            if (rng.Next(3) == 0) Add("keys", PickBad(rng));
            else
            {
                var kParts = new List<string>
                {
                    $"\"fill\":{PickBad(rng)}", $"\"Fill\":{PickBad(rng)}",
                    $"\"pressedFill\":{PickBad(rng)}", $"\"border\":{PickBad(rng)}",
                    $"\"borderWidth\":{PickBad(rng)}",
                    $"\"fills\":{(rng.Next(3) == 0 ? PickBad(rng) : BuildBadPerKeyMap(rng, false))}",
                    $"\"pressedFills\":{BuildBadPerKeyMap(rng, false)}",
                    $"\"borders\":{BuildBadPerKeyMap(rng, false)}",
                    $"\"images\":{(rng.Next(3) == 0 ? PickBad(rng) : BuildBadPerKeyMap(rng, true))}"
                };
                Add("keys", "{" + string.Join(",", kParts) + "}");
            }

            if (rng.Next(3) == 0) Add("labels", PickBad(rng));
            else Add("labels", $"{{\"shown\":{PickBad(rng)},\"size\":{PickBad(rng)},\"pressedSize\":{PickBad(rng)},\"color\":{PickBad(rng)},\"pressedColor\":{PickBad(rng)},\"colors\":{BuildBadPerKeyMap(rng, false)}}}");

            if (rng.Next(3) == 0) Add("approach", PickBad(rng));
            else Add("approach", $"{{\"color\":{PickBad(rng)},\"thickness\":{PickBad(rng)},\"colors\":{BuildBadPerKeyMap(rng, false)}}}");

            if (rng.Next(3) == 0) Add("hold", PickBad(rng));
            else Add("hold", $"{{\"color\":{PickBad(rng)},\"heldColor\":{PickBad(rng)},\"opacity\":{PickBad(rng)},\"colors\":{BuildBadPerKeyMap(rng, false)},\"heldColors\":{BuildBadPerKeyMap(rng, false)}}}");

            if (rng.Next(3) == 0) Add("judgments", PickBad(rng));
            else Add("judgments", $"{{\"colors\":{{\"marvelous\":{PickBad(rng)},\"perfect\":{PickBad(rng)},\"miss\":{PickBad(rng)}}},\"images\":{{\"perfect\":{PickBad(rng)},\"miss\":{PickBad(rng)},\"unknownJ\":{PickBad(rng)}}}}}");

            if (rng.Next(2) == 0) Add("sounds", rng.Next(3) == 0 ? PickBad(rng) : $"{{\"hitsound\":{PickBad(rng)},\"typesound\":{PickBad(rng)},\"unknownS\":{PickBad(rng)}}}");
            if (rng.Next(2) == 0) Add("hitsounds", rng.Next(3) == 0 ? PickBad(rng) : $"{{\"normal-hitnormal\":{PickBad(rng)},\"soft-hitclap\":{PickBad(rng)}}}");
            if (rng.Next(2) == 0) Add("noteColoring", rng.Next(3) == 0 ? PickBad(rng) : $"{{\"snap\":{{\"enabled\":{PickBad(rng)},\"mode\":{PickBad(rng)},\"holdRings\":{PickBad(rng)},\"colors\":{{\"1\":{PickBad(rng)},\"99\":{PickBad(rng)}}}}},\"simultaneous\":{{\"enabled\":{PickBad(rng)},\"color\":{PickBad(rng)}}}}}");
            if (rng.Next(2) == 0) Add("typing", rng.Next(3) == 0 ? PickBad(rng) : $"{{\"textSize\":{PickBad(rng)},\"padding\":{PickBad(rng)},\"boxFill\":{PickBad(rng)},\"currentGlow\":{PickBad(rng)}}}");
            if (rng.Next(2) == 0) Add("keyboard", rng.Next(3) == 0 ? PickBad(rng) : $"{{\"size\":{PickBad(rng)},\"spacing\":{PickBad(rng)},\"rowSpacing\":{PickBad(rng)},\"offsetX\":{PickBad(rng)},\"offsetY\":{PickBad(rng)},\"rowOffsets\":[{PickBad(rng)},{PickBad(rng)}],\"split\":{PickBad(rng)},\"layout\":{PickBad(rng)},\"urBarScale\":{PickBad(rng)}}}");
            if (rng.Next(2) == 0) Add("visual", rng.Next(3) == 0 ? PickBad(rng) : $"{{\"shapeType\":{PickBad(rng)},\"particlesEnabled\":{PickBad(rng)},\"keyPressAnimation\":{PickBad(rng)},\"keyPressGlowIntensity\":{PickBad(rng)},\"hitGlowIntensity\":{PickBad(rng)}}}");
            if (rng.Next(3) == 0) Add("rhythmTyper", PickBad(rng));

            return new MutatedOrtsCase("{" + string.Join(",", fields) + "}", CorruptAssets);
        }

        private static PropertyFailure? CheckNonRefusingMutatedOrts(MutatedOrtsCase sample)
        {
            byte[] jsonBytes = Encoding.UTF8.GetBytes(sample.SkinJson);
            byte[] pkg = BuildPackageBytes(jsonBytes, sample.Assets);
            OrtsReadResult res;
            using (var ms = new MemoryStream(pkg))
                res = OrtsPackage.Read(ms, fallbackName: "Fallback");

            var s = res.Skin;
            bool InRange(double v, double lo, double hi) => double.IsFinite(v) && v >= lo && v <= hi;
            if (!InRange(s.Keys.BorderWidth, 0, 10) ||
                !InRange(s.Labels.Size, 0, 50) ||
                (s.Labels.PressedSize is double ps && !InRange(ps, 0, 52)) ||
                !InRange(s.Approach.Thickness, 1, 20) ||
                !InRange(s.Hold.Opacity, 0, 1) ||
                (s.Typing.TextSize is double tts && !InRange(tts, 12, 120)) ||
                (s.Typing.Padding is double tp && !InRange(tp, 0, 100)) ||
                !InRange(s.Keyboard.Size, 0.2, 3.0) ||
                !InRange(s.Keyboard.Spacing, 0.2, 3.0) ||
                !InRange(s.Keyboard.RowSpacing, 0.2, 3.0) ||
                !InRange(s.Keyboard.OffsetX, -500, 500) ||
                !InRange(s.Keyboard.OffsetY, -500, 500) ||
                !InRange(s.Keyboard.Split, 0, 200) ||
                !InRange(s.Keyboard.UrBarScale, 0, 2) ||
                !InRange(s.Visual.KeyPressGlowIntensity, 0, 100) ||
                !InRange(s.Visual.HitGlowIntensity, 0, 100) ||
                s.Keyboard.RowOffsets.Length != 3 ||
                s.Keyboard.RowOffsets.Any(r => !double.IsFinite(r)))
                return new PropertyFailure("RangeViolation", "Numeric field escaped clamped bounds or became non-finite.");

            if (!OrtsPackage.TryNormalizeStrictColor(s.Accent, out _) ||
                !OrtsPackage.TryNormalizeStrictColor(s.Keys.Fill, out _) ||
                !OrtsPackage.TryNormalizeStrictColor(s.Keys.PressedFill, out _) ||
                !OrtsPackage.TryNormalizeStrictColor(s.Keys.Border, out _) ||
                !OrtsPackage.TryNormalizeStrictColor(s.Labels.Color, out _) ||
                !OrtsPackage.TryNormalizeStrictColor(s.Labels.PressedColor, out _) ||
                !OrtsPackage.TryNormalizeStrictColor(s.Approach.Color, out _) ||
                !OrtsDefaults.ValidShapeTypes.Contains(s.Visual.ShapeType))
                return new PropertyFailure("InvalidNormalizedField", "Required color or shape failed normalization.");

            var sd = OrtsPackage.ToSkinData(s);
            _ = NoteColours.KeyFor(sd, "a", pressed: true);
            _ = NoteColours.KeyFor(sd, " ", pressed: false);
            _ = NoteColours.TapRing(sd.Colors, "q", null, null);
            _ = NoteColours.HoldRing(sd.Colors, "q", null, null);
            _ = NoteColours.HoldFill(sd.Colors, "q", active: true, null);
            _ = NoteColours.PressGlow(sd, 50f);

            using var outMs = new MemoryStream();
            OrtsPackage.Write(s, outMs);
            outMs.Position = 0;
            var reread = OrtsPackage.Read(outMs);
            if (reread.Warnings.Count > 0)
                return new PropertyFailure("ReReadWarned", string.Join("; ", reread.Warnings.Select(w => $"{w.Code}:{w.Path}")));

            return null;
        }

        private static IEnumerable<MutatedOrtsCase> ShrinkMutatedOrtsCase(MutatedOrtsCase sample)
        {
            // Shrink by removing one top-level property (other than "version") at a time.
            JsonDocument? doc = null;
            try { doc = JsonDocument.Parse(sample.SkinJson); } catch { yield break; }
            using (doc)
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object) yield break;
                var props = doc.RootElement.EnumerateObject().ToList();
                for (int i = 0; i < props.Count; i++)
                {
                    if (props[i].Name == "version") continue;
                    var reduced = props.Where((_, idx) => idx != i)
                        .Select(p => $"{JsonSerializer.Serialize(p.Name)}:{p.Value.GetRawText()}");
                    yield return sample with { SkinJson = "{" + string.Join(",", reduced) + "}" };
                }
                // Also shrink properties inside any single remaining nested object
                if (props.Count == 2 && props[1].Value.ValueKind == JsonValueKind.Object)
                {
                    var inner = props[1].Value.EnumerateObject().ToList();
                    for (int j = 0; j < inner.Count; j++)
                    {
                        var reducedInner = inner.Where((_, idx) => idx != j)
                            .Select(p => $"{JsonSerializer.Serialize(p.Name)}:{p.Value.GetRawText()}");
                        yield return sample with
                        {
                            SkinJson = $"{{\"version\":[1,0],{JsonSerializer.Serialize(props[1].Name)}:{{{string.Join(",", reducedInner)}}}}}"
                        };
                    }
                }
            }
        }

        // =====================================================================
        // Vector 3: .rts <-> .orts Lossless Round-Trip Property (CustomKey & LegacyKey)
        // =====================================================================

        private sealed record RtsColorSpec(JsonNode Node, string ExpectedHex, double? ExactFractionalAlpha, bool IsLossy);
        private sealed record RtsRoundTripCase(
            bool CustomMode,
            JsonObject Root,
            Dictionary<string, RtsColorSpec> SingleColors,
            Dictionary<string, Dictionary<byte, RtsColorSpec>> PerKeyColors,
            Dictionary<string, byte[]> ExtraEntries,
            Dictionary<string, string> ExpectedRtsOnlyFields,
            List<string> LosingDuplicatePaths);

        private static readonly double[] FractionalAlphas = { 0.0, 0.1, 0.2, 0.333, 0.3333, 0.5, 0.75, 0.9, 1.0 };

        [Test]
        public void Vector3_RtsToOrtsToRts_LosslessRoundTripBothModes()
        {
            ForAll(
                nameof(Vector3_RtsToOrtsToRts_LosslessRoundTripBothModes),
                seedDomain: 303,
                cases: 240,
                generate: GenerateRtsRoundTripCase,
                check: CheckRtsRoundTrip,
                shrinkCandidates: _ => Enumerable.Empty<RtsRoundTripCase>(),
                describe: c => $"CustomMode={c.CustomMode}, Json={c.Root.ToJsonString()}");
        }

        private static RtsColorSpec RandomRtsColor(Random rng, bool forceLossy = false)
        {
            int syntax = forceLossy ? (rng.Next(2) == 0 ? 4 : 6) : rng.Next(7);
            byte r = (byte)rng.Next(256);
            byte g = (byte)rng.Next(256);
            byte b = (byte)rng.Next(256);
            double aVal = forceLossy
                ? (rng.Next(2) == 0 ? 0.5 : (rng.Next(2) == 0 ? 0.1 : 0.3333))
                : FractionalAlphas[rng.Next(FractionalAlphas.Length)];

            JsonNode node;
            double? exactAlpha = null;
            switch (syntax)
            {
                case 0: // #RGB
                    r = (byte)((r >> 4) * 0x11); g = (byte)((g >> 4) * 0x11); b = (byte)((b >> 4) * 0x11);
                    node = JsonValue.Create($"#{r >> 4:x}{g >> 4:x}{b >> 4:x}")!;
                    break;
                case 1: // #RGBA
                    byte a4 = (byte)((rng.Next(16)) * 0x11);
                    r = (byte)((r >> 4) * 0x11); g = (byte)((g >> 4) * 0x11); b = (byte)((b >> 4) * 0x11);
                    node = JsonValue.Create($"#{r >> 4:X}{g >> 4:X}{b >> 4:X}{a4 >> 4:X}")!;
                    break;
                case 2: // #RRGGBB
                    node = JsonValue.Create($"#{r:x2}{g:x2}{b:x2}")!;
                    break;
                case 3: // #RRGGBBAA
                    node = JsonValue.Create($"#{r:X2}{g:X2}{b:X2}{(byte)rng.Next(256):X2}")!;
                    break;
                case 4: // {r,g,b,a}
                    exactAlpha = aVal;
                    node = new JsonObject { ["r"] = r, ["g"] = g, ["b"] = b, ["a"] = aVal };
                    break;
                case 5: // rgb(r, g, b)
                    node = JsonValue.Create($"rgb({r}, {g}, {b})")!;
                    break;
                default: // rgba(r, g, b, a)
                    exactAlpha = aVal;
                    node = JsonValue.Create($"rgba({r}, {g}, {b}, {aVal.ToString(CultureInfo.InvariantCulture)})")!;
                    break;
            }

            using var doc = JsonDocument.Parse(node.ToJsonString());
            Assert.That(OrtsConverter.TryParseRtsColor(doc.RootElement, out string hex, out bool lossy), Is.True);
            return new RtsColorSpec(node, hex, exactAlpha, lossy);
        }

        private static RtsRoundTripCase GenerateRtsRoundTripCase(Random rng, int run)
        {
            bool customMode = (run % 2) == 0;
            var rootObj = new JsonObject
            {
                ["name"] = $"Rts-{run}",
                ["author"] = $"Maker-{rng.Next(100)}",
                ["version"] = $"1.{rng.Next(10)}",
                ["description"] = $"Mode={(customMode ? "Custom" : "Legacy")}"
            };
            var colors = new JsonObject();
            rootObj["colors"] = colors;

            var singleColors = new Dictionary<string, RtsColorSpec>(StringComparer.Ordinal);
            var perKeyColors = new Dictionary<string, Dictionary<byte, RtsColorSpec>>(StringComparer.Ordinal);
            var extraEntries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var expectedRtsOnly = new Dictionary<string, string>(StringComparer.Ordinal);
            var losingDupPaths = new List<string>();

            void PutColor(string key, bool forceLossy = false)
            {
                var spec = RandomRtsColor(rng, forceLossy);
                colors[key] = spec.Node.DeepClone();
                singleColors[key] = spec;
            }

            PutColor("accent", forceLossy: rng.Next(2) == 0);
            PutColor("judgmentMarvelous");
            PutColor("judgment300");
            PutColor("judgment200");
            PutColor("judgment100");
            PutColor("judgment50");
            PutColor("judgmentMiss");

            if (customMode)
            {
                PutColor("keyColor", forceLossy: rng.Next(2) == 0);
                PutColor("keyPressedColor", forceLossy: rng.Next(2) == 0);
                PutColor("keyBorderColor");
                PutColor("keyLabelColor");
                PutColor("keyLabelPressedColor");
                colors["keyLabelSize"] = rng.Next(12, 40);
            }
            else
            {
                PutColor("keyPressedColor", forceLossy: rng.Next(2) == 0);
                PutColor("border");
                PutColor("label");
                colors["labelSize"] = rng.Next(12, 36);
            }

            colors["keyBorderThickness"] = RoundDouble(rng, 0.0, 10.0);
            colors["keyLabelEnabled"] = rng.Next(2) == 0;

            PutColor("approachCircle", forceLossy: rng.Next(2) == 0);
            colors["approachCircleColor"] = RandomRtsColor(rng).Node.DeepClone();
            losingDupPaths.Add("colors.approachCircleColor");
            colors["approachCircleThickness"] = RoundDouble(rng, 1.0, 20.0);

            PutColor("holdNote", forceLossy: rng.Next(2) == 0);
            colors["holdNoteColor"] = RandomRtsColor(rng).Node.DeepClone();
            colors["holdNoteBorderColor"] = RandomRtsColor(rng).Node.DeepClone();
            losingDupPaths.Add("colors.holdNoteColor");
            losingDupPaths.Add("colors.holdNoteBorderColor");

            PutColor("holdNoteActive", forceLossy: rng.Next(2) == 0);
            colors["holdNoteActiveColor"] = RandomRtsColor(rng).Node.DeepClone();
            losingDupPaths.Add("colors.holdNoteActiveColor");
            colors["holdNoteOpacity"] = RoundDouble(rng, 0.0, 1.0);

            // Per-key color maps across keys 0..40 (including space as " " or "SPACE" and non-41 "enter")
            void PutPerKeyMap(string mapName, bool activeInCurrentMode)
            {
                var mapObj = new JsonObject();
                var mapSpecs = new Dictionary<byte, RtsColorSpec>();
                bool allKeys = run % 12 == 0;
                for (byte k = 0; k < FormatKeys.KeyCount; k++)
                {
                    if (!allKeys && rng.Next(6) != 0) continue;
                    string rtsKey = k == FormatKeys.SpaceKey
                        ? (rng.Next(3) switch { 0 => " ", 1 => "SPACE", _ => "space" })
                        : (rng.Next(2) == 0 ? FormatKeys.ToRtsKey(k).ToUpperInvariant() : FormatKeys.ToRtsKey(k));
                    var spec = RandomRtsColor(rng, forceLossy: rng.Next(3) == 0);
                    mapObj[rtsKey] = spec.Node.DeepClone();
                    mapSpecs[k] = spec;
                }
                mapObj["enter"] = "#123456";
                colors[mapName] = mapObj;
                if (activeInCurrentMode) perKeyColors[mapName] = mapSpecs;
            }

            PutPerKeyMap("keyColors", !customMode);
            PutPerKeyMap("keyPressedColors", !customMode);
            PutPerKeyMap("keyBorderColors", !customMode);
            PutPerKeyMap("keyLabelColors", !customMode);
            PutPerKeyMap("keyApproachCircles", true);
            PutPerKeyMap("keyHoldNotes", true);
            PutPerKeyMap("keyHoldNotesActive", true);

            PopulateRtsExtrasAndMeta(rng, rootObj, colors, extraEntries, expectedRtsOnly, singleColors);
            return new RtsRoundTripCase(customMode, rootObj, singleColors, perKeyColors, extraEntries, expectedRtsOnly, losingDupPaths);
        }

        private static void PopulateRtsExtrasAndMeta(
            Random rng,
            JsonObject rootObj,
            JsonObject colors,
            Dictionary<string, byte[]> extraEntries,
            Dictionary<string, string> expectedRtsOnly,
            Dictionary<string, RtsColorSpec> singleColors)
        {
            colors["simultaneousNotesEnabled"] = rng.Next(2) == 0;
            var simSpec = RandomRtsColor(rng, forceLossy: rng.Next(2) == 0);
            colors["simultaneousNoteColor"] = simSpec.Node.DeepClone();
            singleColors["simultaneousNoteColor"] = simSpec;

            // .rts-only fields preserved in rhythmTyper and restored verbatim on export
            colors["holdNoteThickness"] = 6.25;
            expectedRtsOnly["colors.holdNoteThickness"] = "6.25";
            colors["simultaneousNoteGlowColor"] = "#FFEEAA";
            expectedRtsOnly["colors.simultaneousNoteGlowColor"] = "\"#FFEEAA\"";
            colors["ignoreSimultaneousForHoldNotes"] = true;
            expectedRtsOnly["colors.ignoreSimultaneousForHoldNotes"] = "true";
            colors["noteOpacity"] = 0.85;
            expectedRtsOnly["colors.noteOpacity"] = "0.85";
            colors["background"] = "#050607";
            expectedRtsOnly["colors.background"] = "\"#050607\"";
            colors["customColorExtra"] = "keep-me";
            expectedRtsOnly["colors.customColorExtra"] = "\"keep-me\"";
            rootObj["customTopExtra"] = new JsonObject { ["id"] = rng.Next(1000) };

            colors["typingTextSize"] = rng.Next(14, 100);
            colors["typingPadding"] = rng.Next(0, 80);
            foreach (string tc in new[] { "typingBackgroundColor", "typingBorderColor", "correctCharColor", "incorrectCharColor", "currentCharColor", "pendingCharColor", "progressBarColor", "progressBarBackgroundColor" })
            {
                var spec = RandomRtsColor(rng, forceLossy: rng.Next(3) == 0);
                colors[tc] = spec.Node.DeepClone();
                singleColors[tc] = spec;
            }

            rootObj["snapColoringEnabled"] = rng.Next(2) == 0;
            var snapObj = new JsonObject
            {
                ["relativeSnapMode"] = SnapModes[rng.Next(SnapModes.Length)],
                ["holdNoteSnapColoringEnabled"] = rng.Next(2) == 0,
                ["1"] = RandomRtsColor(rng, forceLossy: true).Node.DeepClone(),
                ["4"] = RandomRtsColor(rng).Node.DeepClone(),
                ["customSnapExtra"] = 77
            };
            rootObj["snapColors"] = snapObj;

            extraEntries["images/perfect.png"] = ValidPng;
            extraEntries["images/key-space.png"] = ValidPng;
            extraEntries["sounds/tap.ogg"] = ValidOgg;
            extraEntries["hits/hit.wav"] = ValidWav;
            byte[] unusedPayload = new byte[32];
            rng.NextBytes(unusedPayload);
            extraEntries["unused/readme.bin"] = unusedPayload;

            rootObj["keys"] = new JsonObject { ["space"] = "images/key-space.png", ["enter"] = "images/non41.png" };
            rootObj["judgments"] = new JsonObject { ["perfect"] = new JsonObject { ["image"] = "images/perfect.png", ["scale"] = 1.25 } };
            rootObj["sounds"] = new JsonObject { ["typesound"] = "sounds/tap.ogg" };
            rootObj["hitsounds"] = new JsonObject { ["normal-hitnormal"] = "hits/hit.wav" };
            rootObj["keyboard"] = new JsonObject { ["size"] = 1.2, ["split"] = 15, ["layout"] = "qwerty", ["rowOffsets"] = new JsonArray(1.5, 2.0, 2.25) };
            rootObj["visual"] = new JsonObject { ["shapeType"] = rng.Next(2) == 0 ? "rounded_rect" : "rectangle", ["particlesEnabled"] = true };
        }

        private static PropertyFailure? CheckRtsRoundTrip(RtsRoundTripCase sample)
        {
            byte[] rts1Bytes = BuildRawZip(
                new[] { (OrtsPackage.SkinEntryName, Encoding.UTF8.GetBytes(sample.Root.ToJsonString()), CompressionLevel.NoCompression) }
                    .Concat(sample.ExtraEntries.Select(kv => (kv.Key, kv.Value, CompressionLevel.NoCompression)))
                    .ToArray());

            using var rts1Stream = new MemoryStream(rts1Bytes);
            using var ortsStream = new MemoryStream();
            var imp = OrtsConverter.ConvertRtsToOrts(rts1Stream, ortsStream, "Fallback");
            if (!imp.Succeeded || imp.Errors.Count > 0)
                return new PropertyFailure("RtsToOrtsFailed", string.Join("; ", imp.Errors.Select(e => e.Message)));
            if (imp.Warnings.Count > 0)
                return new PropertyFailure("RtsToOrtsWarned", string.Join("; ", imp.Warnings.Select(w => $"{w.Code}:{w.Path}:{w.Message}")));

            ortsStream.Position = 0;
            var ortsRead = OrtsPackage.Read(ortsStream);
            if (ortsRead.Warnings.Count > 0)
                return new PropertyFailure("OrtsReadWarned", string.Join("; ", ortsRead.Warnings.Select(w => $"{w.Code}:{w.Path}")));

            // Every losing duplicate must be captured in rhythmTyper on import.
            foreach (string dupPath in sample.LosingDuplicatePaths)
            {
                if (!ortsRead.Skin.RhythmTyper.ContainsKey(dupPath))
                    return new PropertyFailure("LosingDuplicateDropped", $"Missing '{dupPath}' in rhythmTyper.");
            }

            ortsStream.Position = 0;
            using var rts2Stream = new MemoryStream();
            var exp = OrtsConverter.ConvertOrtsToRts(ortsStream, rts2Stream);
            if (!exp.Succeeded || exp.Errors.Count > 0)
                return new PropertyFailure("OrtsToRtsFailed", string.Join("; ", exp.Errors.Select(e => e.Message)));

            rts2Stream.Position = 0;
            using var zip2 = new ZipArchive(rts2Stream, ZipArchiveMode.Read, leaveOpen: true);
            foreach (var (entryName, expectedBytes) in sample.ExtraEntries)
            {
                var entry = zip2.GetEntry(entryName);
                if (entry == null)
                    return new PropertyFailure("UnusedEntryLost", $"Entry '{entryName}' missing from exported .rts.");
                using var ms = new MemoryStream();
                using (var es = entry.Open()) es.CopyTo(ms);
                if (!ms.ToArray().AsSpan().SequenceEqual(expectedBytes))
                    return new PropertyFailure("EntryCorrupted", $"Entry '{entryName}' bytes changed.");
            }

            using var skinEntryStream = zip2.GetEntry(OrtsPackage.SkinEntryName)!.Open();
            using var doc2 = JsonDocument.Parse(skinEntryStream);
            var r2 = doc2.RootElement;
            var c2 = r2.GetProperty("colors");

            // Check all single colors: parsed hex matches AND exact lossy fractional alpha preserved!
            foreach (var (propName, spec) in sample.SingleColors)
            {
                if (!c2.TryGetProperty(propName, out var exportedEl))
                    return new PropertyFailure("ColorMissing", $"Exported .rts missing colors.{propName}");
                if (!OrtsConverter.TryParseRtsColor(exportedEl, out string expHex, out _))
                    return new PropertyFailure("ColorUnparseable", $"Exported colors.{propName} unparseable: {exportedEl.GetRawText()}");
                if (!string.Equals(expHex, spec.ExpectedHex, StringComparison.OrdinalIgnoreCase))
                    return new PropertyFailure("ColorHexMismatch", $"colors.{propName}: expected {spec.ExpectedHex}, got {expHex}");
                bool textOnly = TextOnlyColors.Contains(propName);
                if (textOnly && exportedEl.ValueKind != JsonValueKind.String)
                    return new PropertyFailure("ColorNotText", $"colors.{propName}: {exportedEl.GetRawText()}");
                if (spec.IsLossy && !KeptAsWritten(exportedEl, spec.Node, textOnly))
                    return new PropertyFailure("LossyAlphaLost", $"colors.{propName}: expected verbatim {spec.Node.ToJsonString()}, got {exportedEl.GetRawText()}");
                if (spec.ExactFractionalAlpha is double ea && !spec.IsLossy && exportedEl.ValueKind == JsonValueKind.Object)
                {
                    double gotA = exportedEl.GetProperty("a").GetDouble();
                    if (Math.Abs(gotA - ea) > 1e-9)
                        return new PropertyFailure("ExactAlphaDrifted", $"colors.{propName}: expected alpha {ea}, got {gotA}");
                }
            }

            // Check per-key maps (including non-41 "enter" and lossy fractional alphas)
            foreach (var (mapName, mapSpecs) in sample.PerKeyColors)
            {
                if (!c2.TryGetProperty(mapName, out var mapEl) || mapEl.ValueKind != JsonValueKind.Object)
                    return new PropertyFailure("PerKeyMapMissing", $"Exported .rts missing colors.{mapName}");
                if (!mapEl.TryGetProperty("enter", out var enterEl) || enterEl.GetString() != "#123456")
                    return new PropertyFailure("Non41KeyLost", $"Non-41 key 'enter' lost in colors.{mapName}");
                foreach (var (k, spec) in mapSpecs)
                {
                    JsonElement? found = null;
                    foreach (var p in mapEl.EnumerateObject())
                        if (FormatKeys.TryFromRhythmTyper(p.Name, out byte pk) && pk == k) { found = p.Value; break; }
                    if (found == null)
                        return new PropertyFailure("PerKeyEntryMissing", $"Key {k} missing in colors.{mapName}");
                    if (!OrtsConverter.TryParseRtsColor(found.Value, out string expHex, out _) || expHex != spec.ExpectedHex)
                        return new PropertyFailure("PerKeyHexMismatch", $"Key {k} in colors.{mapName}: expected {spec.ExpectedHex}, got {expHex}");
                    if (found.Value.ValueKind != JsonValueKind.String)
                        return new PropertyFailure("PerKeyNotText", $"Key {k} in colors.{mapName}: {found.Value.GetRawText()}");
                    if (spec.IsLossy && !KeptAsWritten(found.Value, spec.Node, textOnly: true))
                        return new PropertyFailure("PerKeyLossyLost", $"Key {k} in colors.{mapName}: expected {spec.Node.ToJsonString()}, got {found.Value.GetRawText()}");
                }
            }

            // Check .rts-only fields preserved verbatim
            foreach (var (dotPath, expectedRaw) in sample.ExpectedRtsOnlyFields)
            {
                string prop = dotPath["colors.".Length..];
                if (!c2.TryGetProperty(prop, out var val) || !JsonRawEquals(val.GetRawText(), expectedRaw))
                    return new PropertyFailure("RtsOnlyFieldLost", $"{dotPath}: expected {expectedRaw}, got {(c2.TryGetProperty(prop, out var v2) ? v2.GetRawText() : "<missing>")}");
            }

            if (!r2.TryGetProperty("customTopExtra", out var topExtra) ||
                !JsonRawEquals(topExtra.GetRawText(), sample.Root["customTopExtra"]!.ToJsonString()))
                return new PropertyFailure("TopExtraLost", "customTopExtra lost on export.");

            if (r2.GetProperty("snapColors").GetProperty("customSnapExtra").GetInt32() != 77)
                return new PropertyFailure("SnapExtraLost", "snapColors.customSnapExtra lost on export.");

            if (r2.GetProperty("keys").GetProperty("enter").GetString() != "images/non41.png")
                return new PropertyFailure("KeyImageNon41Lost", "keys.enter lost on export.");

            return null;
        }

        // =====================================================================
        // Vector 4: Fatal Zip/Version Boundary Fuzz
        // =====================================================================

        private static byte[] PatchZipHeaderFlags(byte[] validZip, ushort gpbfOrMask, ushort? newMethod = null, bool clearUtf8 = false)
        {
            byte[] copy = (byte[])validZip.Clone();
            // Patch local file header (starts at offset 0: PK\x03\x04)
            ushort lfhGpbf = BinaryPrimitives.ReadUInt16LittleEndian(copy.AsSpan(6, 2));
            ushort patchedLfh = (ushort)((clearUtf8 ? (lfhGpbf & ~0x0800) : lfhGpbf) | gpbfOrMask);
            BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(6, 2), patchedLfh);
            if (newMethod is ushort m)
                BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(8, 2), m);

            // Patch central directory entry (find PK\x01\x02)
            for (int i = 0; i <= copy.Length - 46; i++)
            {
                if (BinaryPrimitives.ReadUInt32LittleEndian(copy.AsSpan(i, 4)) == 0x02014b50)
                {
                    ushort cdGpbf = BinaryPrimitives.ReadUInt16LittleEndian(copy.AsSpan(i + 8, 2));
                    ushort patchedCd = (ushort)((clearUtf8 ? (cdGpbf & ~0x0800) : cdGpbf) | gpbfOrMask);
                    BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(i + 8, 2), patchedCd);
                    if (newMethod is ushort cm)
                        BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(i + 10, 2), cm);
                }
            }
            return copy;
        }

        [Test]
        public void Vector4_FatalZipAndVersionBoundaryFuzz_ThrowsDeterministicInvalidDataException()
        {
            byte[] validSkin = Encoding.UTF8.GetBytes("{\"version\":[1,0],\"name\":\"Valid\"}");
            byte[] validPkg = BuildPackageBytes(validSkin, Array.Empty<(string, byte[])>());

            var fatalCases = new List<(string Label, byte[] Bytes, string ExpectedPrefix)>
            {
                ("EncryptedBit0", PatchZipHeaderFlags(validPkg, 0x0001), "ERR_ORTS_PACKAGE_INVALID"),
                ("EncryptedBit6", PatchZipHeaderFlags(validPkg, 0x0040), "ERR_ORTS_PACKAGE_INVALID"),
                ("AesMethod99", PatchZipHeaderFlags(validPkg, 0x0000, newMethod: 99), "ERR_ORTS_PACKAGE_INVALID"),
                ("UnsupportedMethod14", PatchZipHeaderFlags(validPkg, 0x0000, newMethod: 14), "ERR_ORTS_PACKAGE_INVALID"),
                ("MissingUtf8Flag", PatchZipHeaderFlags(validPkg, 0x0000, clearUtf8: true), "ERR_ORTS_PACKAGE_INVALID"),
                ("SkinJsonOver1MiB_Stored", BuildPackageBytes(MakePaddedSkinJson(OrtsPackage.MaxSkinJsonBytes + 1), Array.Empty<(string, byte[])>()), "ERR_ORTS_LIMIT_EXCEEDED"),
                ("SkinJsonOver1MiB_Deflated", BuildDeflatedPackage(MakePaddedSkinJson(OrtsPackage.MaxSkinJsonBytes + 64)), "ERR_ORTS_LIMIT_EXCEEDED"),
                ("DuplicateSkinJsonEntry", BuildRawZipWithUtf8(("skin.json", validSkin), ("skin.json", validSkin)), "ERR_ORTS_PACKAGE_INVALID"),
                ("DuplicateAssetEntry", BuildRawZipWithUtf8(("skin.json", validSkin), ("images/a.png", ValidPng), ("images/a.png", ValidPng)), "ERR_ORTS_PACKAGE_INVALID"),
                ("BackslashEntry", BuildRawZipWithUtf8(("skin.json", validSkin), ("images\\a.png", ValidPng)), "ERR_ORTS_PACKAGE_INVALID"),
                ("TraversalEntry", BuildRawZipWithUtf8(("skin.json", validSkin), ("../evil.png", ValidPng)), "ERR_ORTS_PACKAGE_INVALID"),
                ("MidTraversalEntry", BuildRawZipWithUtf8(("skin.json", validSkin), ("images/../evil.png", ValidPng)), "ERR_ORTS_PACKAGE_INVALID"),
                ("AbsolutePathEntry", BuildRawZipWithUtf8(("skin.json", validSkin), ("/etc/passwd", ValidPng)), "ERR_ORTS_PACKAGE_INVALID"),
                ("EntryNameOver255Bytes", BuildRawZipWithUtf8(("skin.json", validSkin), (new string('a', 256) + ".png", ValidPng)), "ERR_ORTS_LIMIT_EXCEEDED"),
                ("MissingSkinJson", BuildRawZipWithUtf8(("images/a.png", ValidPng)), "ERR_ORTS_SKIN_MISSING"),
                ("InvalidUtf8SkinJson", BuildPackageBytes(new byte[] { 0xFF, 0xFE, 0x7B, 0x7D }, Array.Empty<(string, byte[])>()), "ERR_ORTS_JSON_INVALID"),
                ("MalformedJson", BuildPackageBytes(Encoding.UTF8.GetBytes("{\"version\":[1,0],}"), Array.Empty<(string, byte[])>()), "ERR_ORTS_JSON_INVALID"),
                ("NonObjectArray", BuildPackageBytes(Encoding.UTF8.GetBytes("[1, 0]"), Array.Empty<(string, byte[])>()), "ERR_ORTS_JSON_INVALID"),
                ("NonObjectNumber", BuildPackageBytes(Encoding.UTF8.GetBytes("42"), Array.Empty<(string, byte[])>()), "ERR_ORTS_JSON_INVALID"),
                ("NonObjectString", BuildPackageBytes(Encoding.UTF8.GetBytes("\"hello\""), Array.Empty<(string, byte[])>()), "ERR_ORTS_JSON_INVALID"),
                ("NonObjectNull", BuildPackageBytes(Encoding.UTF8.GetBytes("null"), Array.Empty<(string, byte[])>()), "ERR_ORTS_JSON_INVALID"),
                ("VersionMissing", BuildPackageBytes(Encoding.UTF8.GetBytes("{\"name\":\"NoVer\"}"), Array.Empty<(string, byte[])>()), "ERR_ORTS_VERSION_INVALID"),
                ("VersionMajor2", BuildPackageBytes(Encoding.UTF8.GetBytes("{\"version\":[2,0]}"), Array.Empty<(string, byte[])>()), "ERR_ORTS_VERSION_UNSUPPORTED"),
                ("VersionMajor0", BuildPackageBytes(Encoding.UTF8.GetBytes("{\"version\":[0,1]}"), Array.Empty<(string, byte[])>()), "ERR_ORTS_VERSION_UNSUPPORTED"),
                ("VersionLen1", BuildPackageBytes(Encoding.UTF8.GetBytes("{\"version\":[1]}"), Array.Empty<(string, byte[])>()), "ERR_ORTS_VERSION_INVALID"),
                ("VersionLen3", BuildPackageBytes(Encoding.UTF8.GetBytes("{\"version\":[1,0,0]}"), Array.Empty<(string, byte[])>()), "ERR_ORTS_VERSION_INVALID"),
                ("VersionStringMajor", BuildPackageBytes(Encoding.UTF8.GetBytes("{\"version\":[\"1\",0]}"), Array.Empty<(string, byte[])>()), "ERR_ORTS_VERSION_INVALID"),
                ("VersionNegative", BuildPackageBytes(Encoding.UTF8.GetBytes("{\"version\":[-1,0]}"), Array.Empty<(string, byte[])>()), "ERR_ORTS_VERSION_INVALID"),
                ("VersionFloat", BuildPackageBytes(Encoding.UTF8.GetBytes("{\"version\":[1.5,0]}"), Array.Empty<(string, byte[])>()), "ERR_ORTS_VERSION_INVALID"),
                ("VersionOverflow", BuildPackageBytes(Encoding.UTF8.GetBytes("{\"version\":[2147483648,0]}"), Array.Empty<(string, byte[])>()), "ERR_ORTS_VERSION_INVALID"),
            };

            foreach (var (label, bytes, expectedPrefix) in fatalCases)
            {
                using var ms = new MemoryStream(bytes);
                var ex = Assert.Throws<InvalidDataException>(() => OrtsPackage.Read(ms), $"Case '{label}' should throw InvalidDataException.");
                Assert.That(ex!.Message, Does.StartWith(expectedPrefix), $"Case '{label}' threw unexpected message: {ex.Message}");
            }

            // Positive boundaries: exact 1 MiB skin.json and newer minor version [1, 9] must succeed.
            using (var exactMs = new MemoryStream(BuildPackageBytes(MakePaddedSkinJson(OrtsPackage.MaxSkinJsonBytes), Array.Empty<(string, byte[])>())))
                Assert.That(OrtsPackage.Read(exactMs).Warnings, Is.Empty);
            using (var minorMs = new MemoryStream(BuildPackageBytes(Encoding.UTF8.GetBytes("{\"version\":[1,9],\"futureField\":123}"), Array.Empty<(string, byte[])>())))
            {
                var r = OrtsPackage.Read(minorMs);
                Assert.That((r.Skin.FormatMajorVersion, r.Skin.FormatMinorVersion), Is.EqualTo((1, 9)));
                Assert.That(r.Skin.UnknownFields.ContainsKey("futureField"), Is.True);
            }
        }

        private static byte[] MakePaddedSkinJson(int exactBytes)
        {
            const string prefix = "{\"version\":[1,0],\"description\":\"";
            const string suffix = "\"}";
            int pad = exactBytes - prefix.Length - suffix.Length;
            Assert.That(pad, Is.GreaterThanOrEqualTo(0));
            return Encoding.UTF8.GetBytes(prefix + new string('x', pad) + suffix);
        }

        private static byte[] BuildDeflatedPackage(byte[] skinBytes)
        {
            using var archive = PackageArchive.Create();
            archive.SetEntry(OrtsPackage.SkinEntryName, skinBytes, CompressionLevel.Optimal);
            using var ms = new MemoryStream();
            archive.Save(ms);
            return ms.ToArray();
        }

        private static byte[] BuildRawZipWithUtf8(params (string Name, byte[] Data)[] entries)
        {
            byte[] raw = BuildRawZip(entries.Select(e => (e.Name, e.Data, CompressionLevel.NoCompression)).ToArray());
            // Set UTF-8 GPBF flag (0x0800) on every LFH and CD header so PackageArchive reaches the target validation rule.
            for (int i = 0; i <= raw.Length - 30; i++)
            {
                uint sig = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(i, 4));
                if (sig == 0x04034b50)
                {
                    ushort gpbf = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(i + 6, 2));
                    BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(i + 6, 2), (ushort)(gpbf | 0x0800));
                }
                else if (sig == 0x02014b50 && i <= raw.Length - 46)
                {
                    ushort gpbf = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(i + 8, 2));
                    BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(i + 8, 2), (ushort)(gpbf | 0x0800));
                }
            }
            return raw;
        }

        // =====================================================================
        // Vector 5: NoteColours.OrtsKey, SkinFile.ExportOrts, SkinManager & FileDropImport Edge Cases
        // =====================================================================

        [Test]
        public void Vector5_NoteColoursOrtsKey_TransparentPressedFillPerKeyOverrideAndSpaceLookup()
        {
            // Case A: Transparent base pressedFill (#11223300) suppresses pressed look EVEN with opaque per-key pressedFills override.
            var transparentBase = new OrtsSkin { Name = "TransparentPressed" };
            transparentBase.Keys.Fill = "#203040";
            transparentBase.Keys.PressedFill = "#11223300";
            transparentBase.Keys.PressedFills[10] = "#FF0000"; // 'a' has opaque override
            transparentBase.Keys.PressedFills[40] = "#00FF00"; // space has opaque override
            transparentBase.Keys.Fills[40] = "#102030";
            transparentBase.Keys.Borders[40] = "#ABCDEF";
            transparentBase.Labels.Color = "#EEEEEE";
            transparentBase.Labels.PressedColor = "#111111";
            transparentBase.Labels.Colors[40] = "#445566";
            transparentBase.Labels.Size = 22.0;
            transparentBase.Labels.PressedSize = 30.0;
            transparentBase.Approach.Colors[40] = "#998877";
            transparentBase.Hold.Colors[40] = "#554433";
            transparentBase.Hold.HeldColors[40] = "#776655";

            var sdA = OrtsPackage.ToSkinData(transparentBase);
            Assert.That(NoteColours.HasPressedLook(sdA.Colors), Is.False);
            Assert.That(NoteColours.PressGlow(sdA, 80f), Is.Null);

            foreach (string keyName in new[] { "a", "q", " ", "space", "SPACE" })
            {
                var rest = NoteColours.OrtsKey(sdA.Colors, keyName, pressed: false);
                var pressed = NoteColours.OrtsKey(sdA.Colors, keyName, pressed: true);
                Assert.That(pressed, Is.EqualTo(rest), $"Transparent base pressedFill must make pressed == rest for '{keyName}'.");
            }

            // Space lookup parity across " ", "space", "SPACE"
            var spChar = NoteColours.OrtsKey(sdA.Colors, " ", pressed: false);
            var spLower = NoteColours.OrtsKey(sdA.Colors, "space", pressed: false);
            var spUpper = NoteColours.OrtsKey(sdA.Colors, "SPACE", pressed: false);
            Assert.That(spChar, Is.EqualTo(spLower));
            Assert.That(spChar, Is.EqualTo(spUpper));
            Assert.That(spChar.Fill, Is.EqualTo(Colour4.FromHex("#102030")));
            Assert.That(spChar.Border, Is.EqualTo(Colour4.FromHex("#ABCDEF")));
            Assert.That(spChar.Label, Is.EqualTo(Colour4.FromHex("#445566")));
            Assert.That(NoteColours.TapRing(sdA.Colors, " ", null, null), Is.EqualTo(Colour4.FromHex("#998877")));
            Assert.That(NoteColours.HoldRing(sdA.Colors, " ", null, null), Is.EqualTo(Colour4.FromHex("#554433")));
            Assert.That(NoteColours.HoldFill(sdA.Colors, " ", active: true, null), Is.EqualTo(Colour4.FromHex("#776655")));

            // Case B: Opaque base pressedFill + transparent per-key pressedFills override (#11223300).
            var opaqueBase = new OrtsSkin { Name = "OpaqueBaseTransparentKey" };
            opaqueBase.Keys.Fill = "#203040";
            opaqueBase.Keys.PressedFill = "#FF6A3D";
            opaqueBase.Keys.PressedFills[10] = "#11223300"; // 'a' transparent when pressed
            opaqueBase.Keys.PressedFills[40] = "#224466";   // space opaque override
            opaqueBase.Labels.Color = "#EEEEEE";
            opaqueBase.Labels.PressedColor = "#111111";
            opaqueBase.Labels.Size = 20.0;
            opaqueBase.Labels.PressedSize = 25.0;

            var sdB = OrtsPackage.ToSkinData(opaqueBase);
            Assert.That(NoteColours.HasPressedLook(sdB.Colors), Is.True);
            Assert.That(NoteColours.PressGlow(sdB, 80f), Is.Not.Null);

            var aPressed = NoteColours.OrtsKey(sdB.Colors, "a", pressed: true);
            Assert.That(aPressed.Fill, Is.EqualTo(Colour4.FromHex("#11223300")));
            Assert.That(aPressed.Label, Is.EqualTo(Colour4.FromHex("#111111")));
            Assert.That(aPressed.LabelSize, Is.EqualTo(25f));

            var spPressedChar = NoteColours.OrtsKey(sdB.Colors, " ", pressed: true);
            var spPressedWord = NoteColours.OrtsKey(sdB.Colors, "space", pressed: true);
            Assert.That(spPressedChar, Is.EqualTo(spPressedWord));
            Assert.That(spPressedChar.Fill, Is.EqualTo(Colour4.FromHex("#224466")));
        }

        [Test]
        public void Vector5_SkinFileExportOrtsRoundTrip_PreservesLookAndSanitizesHostileNames()
        {
            var skin = new OrtsSkin
            {
                Name = "../../Hostile:Name*?<>|",
                Author = "Critic",
                SkinVersion = "3.0",
                Accent = "#22CCAA"
            };
            skin.Keys.Fill = "#102030E0";
            skin.Keys.PressedFill = "#FF6A3D";
            skin.Keys.Border = "#AABBCC80";
            skin.Keys.BorderWidth = 3.5;
            skin.Keys.Fills[0] = "#334455";
            skin.Keys.Fills[40] = "#667788";
            skin.Keys.PressedFills[10] = "#11223300";
            skin.Labels.Size = 21.0;
            skin.Labels.PressedSize = 26.0;
            skin.Labels.Color = "#F0F0F0";
            skin.Labels.PressedColor = "#050505";
            skin.Approach.Color = "#00DDFF";
            skin.Hold.Color = "#AA55FF";
            skin.Hold.HeldColor = "#DD99FF";
            skin.Hold.Opacity = 0.75;
            skin.NoteColoring.Snap = new OrtsSnapColoring { Enabled = true, Mode = "forward", HoldRings = false };
            skin.NoteColoring.Snap.Colors["4"] = "#FFE000";
            skin.NoteColoring.Simultaneous = new OrtsSimultaneousColoring { Enabled = true, Color = "#FFFFFF" };
            skin.Typing.TextSize = 48.0;
            skin.Typing.CurrentGlow = "#FFD86680";
            skin.Visual.ShapeType = "triangle_flipped";

            var sd1 = OrtsPackage.ToSkinData(skin);
            string exportsDir = Path.Combine(root, "exports");
            var exported = SkinFile.ExportOrts(sd1, exportsDir);
            Assert.That(exported.Error, Is.Null);
            Assert.That(exported.Path, Is.Not.Null);
            string fullExport = Path.GetFullPath(exported.Path!);
            Assert.That(fullExport.StartsWith(Path.GetFullPath(exportsDir) + Path.DirectorySeparatorChar, StringComparison.Ordinal), Is.True);

            var readBack = OrtsPackage.Read(exported.Path!);
            Assert.That(readBack.Warnings, Is.Empty);
            var sd2 = OrtsPackage.ToSkinData(readBack.Skin);

            foreach (string key in new[] { "q", "a", " ", "space", "1", "0" })
            {
                Assert.That(NoteColours.OrtsKey(sd2.Colors, key, false), Is.EqualTo(NoteColours.OrtsKey(sd1.Colors, key, false)));
                Assert.That(NoteColours.OrtsKey(sd2.Colors, key, true), Is.EqualTo(NoteColours.OrtsKey(sd1.Colors, key, true)));
                Assert.That(NoteColours.TapRing(sd2.Colors, key, null, null), Is.EqualTo(NoteColours.TapRing(sd1.Colors, key, null, null)));
                Assert.That(NoteColours.HoldRing(sd2.Colors, key, null, null), Is.EqualTo(NoteColours.HoldRing(sd1.Colors, key, null, null)));
                Assert.That(NoteColours.HoldFill(sd2.Colors, key, true, null), Is.EqualTo(NoteColours.HoldFill(sd1.Colors, key, true, null)));
            }
            Assert.That(readBack.Skin.Typing.CurrentGlow, Is.EqualTo("#FFD86680"));
            Assert.That(readBack.Skin.Visual.ShapeType, Is.EqualTo("triangle_flipped"));
            Assert.That(readBack.Skin.NoteColoring.Snap?.Mode, Is.EqualTo("forward"));
        }

        [Test]
        public void Vector5_SkinManagerAndFileDropImport_SequentialNameCollisionsAndDropOutcomes()
        {
            string skinsDir = Path.Combine(root, "Skins");
            string chartsDir = Path.Combine(root, "Charts");
            string staging = Path.Combine(root, "Staging");
            Directory.CreateDirectory(staging);

            string srcA = Path.Combine(staging, "collide.orts");
            string srcB = Path.Combine(staging, "other-file.orts");
            var skinV1 = new OrtsSkin { Name = "SharedSkin", Accent = "#111111" };
            var skinV2 = new OrtsSkin { Name = "sharedskin", Accent = "#222222" };
            OrtsPackage.Write(skinV1, srcA);
            OrtsPackage.Write(skinV2, srcB);

            var mgr = new SkinManager(skinsDir);
            Assert.That(mgr.ImportSkin(srcA, replace: false, select: true), Is.True);
            Assert.That(mgr.CurrentSkin.Value.Colors.AccentHex, Is.EqualTo("#111111"));

            OrtsPackage.Write(skinV2, srcA);
            Assert.That(mgr.ImportSkin(srcA, replace: false, select: true), Is.True);
            Assert.That(mgr.CurrentSkin.Value.Colors.AccentHex, Is.EqualTo("#111111"));

            Assert.That(mgr.ImportSkin(srcA, replace: true, select: true), Is.True);
            Assert.That(mgr.CurrentSkin.Value.Colors.AccentHex, Is.EqualTo("#222222"));
            Assert.That(mgr.ImportSkin(srcB, replace: true, select: true), Is.True);
            Assert.That(mgr.AvailableSkinNames.Count(n => string.Equals(n, "SharedSkin", StringComparison.OrdinalIgnoreCase)), Is.EqualTo(1));

            string badOrts = Path.Combine(staging, "corrupt.orts");
            File.WriteAllBytes(badOrts, Encoding.UTF8.GetBytes("not-a-zip"));
            var dropBad = FileDropImport.Import(new[] { badOrts }, chartsDir, skinsDir);
            Assert.That(dropBad, Has.Count.EqualTo(1));
            Assert.That(dropBad[0].Outcome, Is.EqualTo(DropOutcome.Unreadable));

            string freshOrts = Path.Combine(staging, "fresh.orts");
            OrtsPackage.Write(new OrtsSkin { Name = "Fresh", Accent = "#334455" }, freshOrts);
            var drop1 = FileDropImport.Import(new[] { freshOrts }, chartsDir, skinsDir);
            Assert.That(drop1[0].Outcome, Is.EqualTo(DropOutcome.Added));
            var drop2 = FileDropImport.Import(new[] { freshOrts }, chartsDir, skinsDir);
            Assert.That(drop2[0].Outcome, Is.EqualTo(DropOutcome.AlreadyPresent));
        }

        [Test]
        public void Vector5_SkinManagerConcurrentImport_SameTargetFilename_MustNotFailOnTempPartRace()
        {
            string raceSkinsDir = Path.Combine(root, "RaceSkins");
            string staging = Path.Combine(root, "RaceStaging");
            var raceSources = Enumerable.Range(0, 8).Select(i =>
            {
                string dir = Path.Combine(staging, $"r{i}");
                Directory.CreateDirectory(dir);
                string p = Path.Combine(dir, "same-target.orts");
                OrtsPackage.Write(new OrtsSkin { Name = "RaceSkin", Accent = $"#{i * 20:X2}88CC" }, p);
                return p;
            }).ToArray();

            var raceMgr = new SkinManager(raceSkinsDir);
            for (int wave = 0; wave < 12; wave++)
            {
                using var barrier = new System.Threading.Barrier(raceSources.Length);
                var tasks = raceSources.Select(p => Task.Run(() =>
                {
                    barrier.SignalAndWait(HangGuard.Limit);
                    return raceMgr.ImportSkin(p, replace: true, select: false);
                })).ToArray();
                bool[] outcomes = Task.WhenAll(tasks).GetAwaiter().GetResult();
                Assert.That(outcomes.All(ok => ok), Is.True,
                    $"Wave {wave}: concurrent ImportSkin calls against the same target filename raced on fixed '.part' path or shared collections.");
            }
            Assert.That(Directory.GetFiles(raceSkinsDir, "*.part"), Is.Empty, "No leftover .part temporary files allowed.");
            Assert.That(raceMgr.AvailableSkinNames.Count(n => string.Equals(n, "RaceSkin", StringComparison.OrdinalIgnoreCase)), Is.EqualTo(1));
        }
    }
}
