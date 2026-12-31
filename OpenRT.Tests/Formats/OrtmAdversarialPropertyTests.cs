using System;
using System.Collections.Generic;
using System.Diagnostics;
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
using OpenRT.Storage;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class OrtmAdversarialPropertyTests
    {
        private const int PropertyIterations = 1000;
        private const int TimeoutBudgetMs = HangGuard.LimitMs;
        private const ulong BaseSeed = 20261122UL;
        private const int ShrinkBudget = 120;

        private string root = "";

        private sealed record PropertyFailure(string Kind, string Detail);

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-ortm-adv-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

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
                return new PropertyFailure("Unhandled:" + ex.GetType().Name, ex.Message);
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
                foreach (var cand in shrinkCandidates(value))
                {
                    if (++replays > ShrinkBudget || sw.ElapsedMilliseconds >= TimeoutBudgetMs) break;
                    var f = SafeCheck(check, cand);
                    if (f != null && f.Kind == failure.Kind)
                    {
                        value = cand;
                        failure = f;
                        improved = true;
                        break;
                    }
                }
            }
            return (value, failure, replays);
        }

        private static string RandomText(Random rng, int minLen, int maxLen, bool allowSpaces = true)
        {
            const string ascii = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-./";
            string[] unicode = { "é", "日", "本", "語", "♪", "★", "Ω", "\U0001F3B5" };
            int len = rng.Next(minLen, maxLen + 1);
            var sb = new StringBuilder(len * 2);
            for (int i = 0; i < len; i++)
            {
                int pick = rng.Next(8);
                if (pick == 0) sb.Append(unicode[rng.Next(unicode.Length)]);
                else if (pick == 1 && allowSpaces) sb.Append(' ');
                else sb.Append(ascii[rng.Next(ascii.Length)]);
            }
            return sb.ToString();
        }

        private static double RandomFiniteDouble(Random rng, double min, double max)
        {
            return rng.Next(6) switch
            {
                0 => min,
                1 => max,
                2 => Math.Round(min + rng.NextDouble() * (max - min), 2),
                3 => min == 0.0 ? -0.0 : 0.0,
                _ => min + rng.NextDouble() * (max - min)
            };
        }

        private static byte[] RandomCanonicalCbor(Random rng, int maxSubDepth)
        {
            int pick = rng.Next(maxSubDepth <= 0 ? 7 : 9);
            return DeterministicCbor.Encode(w =>
            {
                switch (pick)
                {
                    case 0: w.WriteUInt64((ulong)rng.Next(0, 100000)); break;
                    case 1: w.WriteInt64(rng.Next(-50000, 50000)); break;
                    case 2: w.WriteTextString(RandomText(rng, 0, 12)); break;
                    case 3:
                        byte[] b = new byte[rng.Next(0, 12)];
                        rng.NextBytes(b);
                        w.WriteByteString(b);
                        break;
                    case 4: DeterministicCbor.WriteFiniteDouble(w, RandomFiniteDouble(rng, -500, 500)); break;
                    case 5: w.WriteBoolean(rng.Next(2) == 0); break;
                    case 6: w.WriteNull(); break;
                    case 7:
                        int alen = rng.Next(0, 3);
                        w.WriteStartArray(alen);
                        for (int i = 0; i < alen; i++) w.WriteEncodedValue(RandomCanonicalCbor(rng, maxSubDepth - 1));
                        w.WriteEndArray();
                        break;
                    default:
                        int mlen = rng.Next(0, 3);
                        w.WriteStartMap(mlen);
                        for (int i = 0; i < mlen; i++)
                        {
                            w.WriteUInt64((ulong)(i * 3 + 1));
                            w.WriteEncodedValue(RandomCanonicalCbor(rng, maxSubDepth - 1));
                        }
                        w.WriteEndMap();
                        break;
                }
            });
        }

        private static OrtmHitsoundEntry RandomHitsound(Random rng, int remainingContainerDepth)
        {
            int pick = rng.Next(remainingContainerDepth <= 0 ? 7 : 9);
            switch (pick)
            {
                case 0: return OrtmHitsoundEntry.Null;
                case 1: return OrtmHitsoundEntry.FromBoolean(rng.Next(2) == 0);
                case 2: return OrtmHitsoundEntry.FromInteger(rng.Next(-10000, 10000));
                case 3: return OrtmHitsoundEntry.FromUnsignedInteger(rng.Next(2) == 0 ? (ulong)rng.Next(0, 1000) : ulong.MaxValue - (ulong)rng.Next(0, 100));
                case 4: return OrtmHitsoundEntry.FromFloat(RandomFiniteDouble(rng, -100, 100));
                case 5: return OrtmHitsoundEntry.FromString(RandomText(rng, 0, 10));
                case 6:
                    byte[] raw = new byte[rng.Next(0, 8)];
                    rng.NextBytes(raw);
                    return OrtmHitsoundEntry.FromBytes(raw);
                case 7:
                {
                    int len = rng.Next(0, 3);
                    var items = new OrtmHitsoundEntry[len];
                    for (int i = 0; i < len; i++)
                        items[i] = RandomHitsound(rng, remainingContainerDepth - 1);
                    return OrtmHitsoundEntry.FromArray(items);
                }
                default:
                {
                    int len = rng.Next(0, 3);
                    var pairs = new List<KeyValuePair<string, OrtmHitsoundEntry>>(len);
                    var used = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < len; i++)
                    {
                        string k = $"k{i}_{RandomText(rng, 0, 4, allowSpaces: false)}";
                        if (used.Add(k))
                            pairs.Add(new KeyValuePair<string, OrtmHitsoundEntry>(k, RandomHitsound(rng, remainingContainerDepth - 1)));
                    }
                    return OrtmHitsoundEntry.FromMap(pairs);
                }
            }
        }

        private sealed record GeneratedPackage(
            OrtmMap Map,
            Dictionary<int, byte[]> UnknownMapKeys,
            Dictionary<string, byte[]> ExtraZipEntries,
            bool HasStoryboard,
            bool UseDisk);

        private static Dictionary<int, byte[]> RandomUnknownKeys(Random rng, int minKey, int maxSubDepth)
        {
            var dict = new Dictionary<int, byte[]>();
            int count = rng.Next(0, 3);
            for (int i = 0; i < count; i++)
            {
                int k = minKey + rng.Next(0, 50);
                dict[k] = RandomCanonicalCbor(rng, maxSubDepth);
            }
            return dict;
        }

        private static OrtmChart GenerateRandomChart(Random rng, int index)
        {
            int noteCount = rng.Next(0, 18);
            var notes = new List<OrtmNote>(noteCount);
            long t = rng.Next(-20_000_000, 20_000_000);
            for (int i = 0; i < noteCount; i++)
            {
                if (i > 0)
                    t += rng.Next(3) == 0 ? 0 : rng.Next(1, 5_000_000); // Frequent ties for chord-order checks.
                byte key = (byte)rng.Next(0, FormatKeys.KeyCount);
                var kind = (OrtmNoteKind)rng.Next(0, 4);
                long holdLen = kind == OrtmNoteKind.Hold ? rng.Next(1, 10_000_000) : 0;
                var flags = kind == OrtmNoteKind.Hold ? (OrtmHoldFlags)rng.Next(0, 4) : OrtmHoldFlags.None;
                notes.Add(new OrtmNote(t, key, kind, holdLen, flags));
            }

            int tsCount = rng.Next(0, 5);
            var typing = new List<OrtmTypingSection>(tsCount);
            long tt = rng.Next(-10_000_000, 10_000_000);
            for (int i = 0; i < tsCount; i++)
            {
                if (i > 0) tt += rng.Next(3) == 0 ? 0 : rng.Next(0, 4_000_000);
                typing.Add(new OrtmTypingSection(tt, rng.Next(0, 5_000_000), RandomText(rng, 0, 16)));
            }

            List<OrtmHitsoundEntry>? hs = null;
            if (noteCount > 0 && rng.Next(2) == 0)
            {
                hs = new List<OrtmHitsoundEntry>(noteCount);
                for (int i = 0; i < noteCount; i++)
                    hs.Add(RandomHitsound(rng, remainingContainerDepth: 4)); // 4 + 4 = MaxCborDepth (8).
            }

            return new OrtmChart
            {
                Name = rng.Next(5) == 0 ? "" : RandomText(rng, 1, 12),
                OnlineId = rng.Next(3) == 0 ? null : (rng.Next(3) == 0 ? "" : RandomText(rng, 1, 10)),
                Background = rng.Next(3) == 0 ? null : $"images/cbg{index}.png",
                OverallDifficulty = RandomFiniteDouble(rng, 0.0, 10.0),
                Notes = notes,
                TypingSections = typing,
                Hitsounds = hs,
                UnknownChartKeys = RandomUnknownKeys(rng, minKey: 12, maxSubDepth: 2),
                UnknownPlayKeys = RandomUnknownKeys(rng, minKey: 10, maxSubDepth: 2)
            };
        }

        private static GeneratedPackage GenerateRandomPackage(Random rng, int run)
        {
            int tpCount = rng.Next(1, 5);
            var tps = new List<OrtmTimingPoint>(tpCount);
            long tpTime = rng.Next(-10_000_000, 10_000_000);
            for (int i = 0; i < tpCount; i++)
            {
                if (i > 0) tpTime += rng.Next(3) == 0 ? 0 : rng.Next(1, 20_000_000);
                double? exactSec = rng.Next(3) switch
                {
                    0 => null,
                    1 => tpTime / (double)TimeSpan.TicksPerSecond,
                    _ => tpTime / (double)TimeSpan.TicksPerSecond + (rng.NextDouble() - 0.5) * 1e-4
                };
                tps.Add(new OrtmTimingPoint
                {
                    TimeTicks = tpTime,
                    Bpm = rng.Next(5) == 0 ? 0.0 : RandomFiniteDouble(rng, 1.0, 320.0),
                    MeterNumerator = rng.Next(2) == 0 ? 4 : rng.Next(1, 13),
                    MeterDenominator = rng.Next(2) == 0 ? 4 : new[] { 1, 2, 4, 8, 16 }[rng.Next(5)],
                    ExactSeconds = exactSec,
                    SecondsOnly = rng.Next(2) == 0,
                    UnknownKeys = RandomUnknownKeys(rng, minKey: 6, maxSubDepth: 2)
                });
            }

            int chartCount = rng.Next(1, 4);
            var charts = new List<OrtmChart>(chartCount);
            for (int i = 0; i < chartCount; i++) charts.Add(GenerateRandomChart(rng, i));

            bool hasVideo = rng.Next(3) == 0;
            var map = new OrtmMap
            {
                Title = rng.Next(6) == 0 ? "" : RandomText(rng, 1, 16),
                TitleRomanized = rng.Next(3) == 0 ? null : (rng.Next(3) == 0 ? "" : RandomText(rng, 1, 12)),
                Artist = rng.Next(6) == 0 ? "" : RandomText(rng, 1, 16),
                ArtistRomanized = rng.Next(3) == 0 ? null : (rng.Next(3) == 0 ? "" : RandomText(rng, 1, 12)),
                Mapper = rng.Next(6) == 0 ? "" : RandomText(rng, 1, 14),
                Source = rng.Next(3) == 0 ? null : RandomText(rng, 0, 10),
                Description = rng.Next(3) == 0 ? null : RandomText(rng, 0, 20),
                Tags = Enumerable.Range(0, rng.Next(0, 4)).Select(_ => RandomText(rng, 1, 8, allowSpaces: false)).ToList(),
                Language = rng.Next(3) == 0 ? null : new[] { "", "english", "japanese", "instrumental" }[rng.Next(4)],
                Explicit = rng.Next(2) == 0,
                OnlineId = rng.Next(3) == 0 ? null : RandomText(rng, 0, 10),
                Audio = rng.Next(2) == 0 ? "audio.ogg" : "media/song.mp3",
                Backgrounds = rng.Next(2) == 0 ? new List<string>() : new List<string> { "images/bg0.png" },
                Video = hasVideo ? "media/bg.mp4" : null,
                VideoStartTicks = hasVideo && rng.Next(2) == 0 ? rng.Next(-5_000_000, 5_000_000) : null,
                PreviewTimeTicks = rng.Next(3) switch { 0 => null, 1 => 0L, _ => rng.Next(1, 30_000_000) },
                TimingPoints = tps,
                Charts = charts
            };

            var extras = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            int extraCount = rng.Next(0, 3);
            for (int i = 0; i < extraCount; i++)
            {
                byte[] payload = new byte[rng.Next(0, 32)];
                rng.NextBytes(payload);
                extras[$"unknown/extra{i}.bin"] = payload;
            }

            return new GeneratedPackage(
                map,
                RandomUnknownKeys(rng, minKey: 20, maxSubDepth: 2),
                extras,
                HasStoryboard: rng.Next(2) == 0,
                UseDisk: run % 20 == 0);
        }

        private static IEnumerable<GeneratedPackage> ShrinkPackage(GeneratedPackage pkg)
        {
            if (pkg.Map.Charts.Count > 1)
            {
                var c = CloneMap(pkg.Map);
                c.Charts = new List<OrtmChart> { c.Charts[0] };
                yield return pkg with { Map = c };
            }
            if (pkg.Map.TimingPoints.Count > 1)
            {
                var c = CloneMap(pkg.Map);
                c.TimingPoints = new List<OrtmTimingPoint> { c.TimingPoints[0] };
                yield return pkg with { Map = c };
            }
            if (pkg.UnknownMapKeys.Count > 0)
                yield return pkg with { UnknownMapKeys = new Dictionary<int, byte[]>() };
            if (pkg.ExtraZipEntries.Count > 0)
                yield return pkg with { ExtraZipEntries = new Dictionary<string, byte[]>(StringComparer.Ordinal) };
            if (pkg.HasStoryboard)
                yield return pkg with { HasStoryboard = false };
            if (pkg.Map.Charts[0].Notes.Count > 1)
            {
                var c = CloneMap(pkg.Map);
                c.Charts[0].Notes = c.Charts[0].Notes.Take(1).ToList();
                if (c.Charts[0].Hitsounds is { } hs) c.Charts[0].Hitsounds = hs.Take(1).ToList();
                yield return pkg with { Map = c };
            }
        }

        private static OrtmMap CloneMap(OrtmMap src) => new()
        {
            FormatMajorVersion = src.FormatMajorVersion,
            FormatMinorVersion = src.FormatMinorVersion,
            Title = src.Title,
            TitleRomanized = src.TitleRomanized,
            Artist = src.Artist,
            ArtistRomanized = src.ArtistRomanized,
            Mapper = src.Mapper,
            Source = src.Source,
            Description = src.Description,
            Tags = new List<string>(src.Tags),
            Language = src.Language,
            Explicit = src.Explicit,
            OnlineId = src.OnlineId,
            Audio = src.Audio,
            Backgrounds = new List<string>(src.Backgrounds),
            Video = src.Video,
            VideoStartTicks = src.VideoStartTicks,
            PreviewTimeTicks = src.PreviewTimeTicks,
            TimingPoints = src.TimingPoints.Select(tp => new OrtmTimingPoint
            {
                TimeTicks = tp.TimeTicks,
                Bpm = tp.Bpm,
                MeterNumerator = tp.MeterNumerator,
                MeterDenominator = tp.MeterDenominator,
                ExactSeconds = tp.ExactSeconds,
                SecondsOnly = tp.SecondsOnly,
                UnknownKeys = tp.UnknownKeys.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray())
            }).ToList(),
            Charts = src.Charts.Select(c => new OrtmChart
            {
                Name = c.Name,
                OnlineId = c.OnlineId,
                Background = c.Background,
                OverallDifficulty = c.OverallDifficulty,
                Notes = new List<OrtmNote>(c.Notes),
                TypingSections = new List<OrtmTypingSection>(c.TypingSections),
                Hitsounds = c.Hitsounds == null ? null : new List<OrtmHitsoundEntry>(c.Hitsounds),
                ChartHash = c.ChartHash,
                UnknownChartKeys = c.UnknownChartKeys.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray()),
                UnknownPlayKeys = c.UnknownPlayKeys.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray())
            }).ToList()
        };

        private static PackageArchive BuildAssetsArchive(GeneratedPackage pkg, byte[] mapCbor)
        {
            var archive = PackageArchive.Create();
            archive.SetEntry(OrtmPackage.MapEntryName, mapCbor, CompressionLevel.Optimal);
            archive.SetEntry(pkg.Map.Audio, new byte[] { 0x4F, 0x67, 0x67, 0x53 }, CompressionLevel.NoCompression);
            foreach (string bg in pkg.Map.Backgrounds)
                archive.SetEntry(bg, new byte[] { 0x89, 0x50, 0x4E, 0x47 }, CompressionLevel.NoCompression);
            if (!string.IsNullOrEmpty(pkg.Map.Video))
                archive.SetEntry(pkg.Map.Video, new byte[] { 0x00, 0x00, 0x00, 0x18 }, CompressionLevel.NoCompression);
            foreach (var ch in pkg.Map.Charts)
            {
                if (!string.IsNullOrEmpty(ch.Background) && !archive.Contains(ch.Background))
                    archive.SetEntry(ch.Background, new byte[] { 0x89, 0x50, 0x4E, 0x47 }, CompressionLevel.NoCompression);
            }
            if (pkg.HasStoryboard)
                archive.SetEntry(OrtmPackage.StoryboardEntryName, DeterministicCbor.Encode(w => { w.WriteStartMap(0); w.WriteEndMap(); }));
            foreach (var (name, data) in pkg.ExtraZipEntries)
                archive.SetEntry(name, data);
            return archive;
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void CanonicalCbor_AndChartHash_RoundTrip_PreservesBytesUnknownsAndIdentity()
        {
            ForAll(
                nameof(CanonicalCbor_AndChartHash_RoundTrip_PreservesBytesUnknownsAndIdentity),
                seedDomain: 101,
                cases: PropertyIterations,
                GenerateRandomPackage,
                CheckRoundTrip,
                ShrinkPackage,
                p => $"charts={p.Map.Charts.Count}, tps={p.Map.TimingPoints.Count}, notes0={p.Map.Charts[0].Notes.Count}, sb={p.HasStoryboard}, unk={p.UnknownMapKeys.Count}");
        }

        private PropertyFailure? CheckRoundTrip(GeneratedPackage pkg)
        {
            byte[] cbor1 = OrtmPackage.EncodeMapCbor(pkg.Map, pkg.UnknownMapKeys);
            OrtmReadResult r1;
            OrtmReadResult r2;
            byte[] cbor2;

            if (pkg.UseDisk)
            {
                string path1 = Path.Combine(root, "rt1.ortm");
                string path2 = Path.Combine(root, "rt2.ortm");
                using (var a1 = BuildAssetsArchive(pkg, cbor1))
                    OrtmPackage.Write(path1, pkg.Map, a1, pkg.UnknownMapKeys);

                using (var open1 = PackageArchive.Open(path1))
                {
                    r1 = OrtmPackage.Read(open1);
                    OrtmPackage.Write(path2, r1.Map, open1, r1.UnknownMapKeys);
                }

                using var open2 = PackageArchive.Open(path2);
                cbor2 = open2.ReadAllBytes(OrtmPackage.MapEntryName);
                r2 = OrtmPackage.Read(open2);
                if (!VerifyZipEntries(open2, pkg, out string? zipErr))
                    return new PropertyFailure("ZipEntryLost", zipErr!);
            }
            else
            {
                using var ms1 = new MemoryStream();
                using (var a1 = BuildAssetsArchive(pkg, cbor1)) a1.Save(ms1);
                ms1.Position = 0;
                using var open1 = PackageArchive.Open(ms1, leaveOpen: true);
                r1 = OrtmPackage.Read(open1);
                cbor2 = OrtmPackage.EncodeMapCbor(r1.Map, r1.UnknownMapKeys);
                open1.SetEntry(OrtmPackage.MapEntryName, cbor2, CompressionLevel.Optimal);
                using var ms2 = new MemoryStream();
                open1.Save(ms2);
                ms2.Position = 0;
                using var open2 = PackageArchive.Open(ms2, leaveOpen: true);
                r2 = OrtmPackage.Read(open2);
                if (!VerifyZipEntries(open2, pkg, out string? zipErr))
                    return new PropertyFailure("ZipEntryLost", zipErr!);
            }

            if (!cbor1.AsSpan().SequenceEqual(cbor2))
                return new PropertyFailure("CborNotByteIdentical", $"len1={cbor1.Length}, len2={cbor2.Length}");
            if (r1.HasStoryboard != pkg.HasStoryboard || r2.HasStoryboard != pkg.HasStoryboard)
                return new PropertyFailure("StoryboardMismatch", $"expected={pkg.HasStoryboard}, r1={r1.HasStoryboard}, r2={r2.HasStoryboard}");
            if (!DictEqual(pkg.UnknownMapKeys, r2.UnknownMapKeys))
                return new PropertyFailure("UnknownMapKeysLost", "Unknown map keys differed after round-trip.");

            for (int i = 0; i < pkg.Map.TimingPoints.Count; i++)
            {
                if (!DictEqual(pkg.Map.TimingPoints[i].UnknownKeys, r2.Map.TimingPoints[i].UnknownKeys))
                    return new PropertyFailure("UnknownTpKeysLost", $"TimingPoint[{i}] unknown keys differed.");
            }
            for (int i = 0; i < pkg.Map.Charts.Count; i++)
            {
                var orig = pkg.Map.Charts[i];
                var c1 = r1.Map.Charts[i];
                var c2 = r2.Map.Charts[i];
                if (c1.ChartHash != orig.ChartHash || c2.ChartHash != orig.ChartHash)
                    return new PropertyFailure("ChartHashMismatch", $"Chart[{i}] hash drifted across round-trip.");
                if (!orig.Notes.SequenceEqual(c2.Notes))
                    return new PropertyFailure("NotesDrifted", $"Chart[{i}] notes or tie order drifted.");
                if (!orig.TypingSections.SequenceEqual(c2.TypingSections))
                    return new PropertyFailure("TypingDrifted", $"Chart[{i}] typing sections drifted.");
                if (!DictEqual(orig.UnknownChartKeys, c2.UnknownChartKeys) || !DictEqual(orig.UnknownPlayKeys, c2.UnknownPlayKeys))
                    return new PropertyFailure("UnknownChartOrPlayKeysLost", $"Chart[{i}] unknown keys differed.");
            }
            return null;
        }

        private static bool VerifyZipEntries(PackageArchive archive, GeneratedPackage pkg, out string? error)
        {
            error = null;
            if (pkg.HasStoryboard && !archive.Contains(OrtmPackage.StoryboardEntryName))
            {
                error = "storyboard/storyboard.cbor missing after re-save.";
                return false;
            }
            foreach (var (name, expected) in pkg.ExtraZipEntries)
            {
                if (!archive.TryReadAllBytes(name, out byte[] actual) || !actual.AsSpan().SequenceEqual(expected))
                {
                    error = $"Extra zip entry '{name}' missing or modified after re-save.";
                    return false;
                }
            }
            return true;
        }

        private static bool DictEqual(IReadOnlyDictionary<int, byte[]> a, IReadOnlyDictionary<int, byte[]> b)
        {
            if (a.Count != b.Count) return false;
            foreach (var (k, v) in a)
            {
                if (!b.TryGetValue(k, out byte[]? bv) || !v.AsSpan().SequenceEqual(bv))
                    return false;
            }
            return true;
        }

        private sealed record HashMutationCase(OrtmMap Map, int PlayMutationKind, int Seed);

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void ChartHash_InvariantToMetadataAndTempo_AndSensitiveToNotes()
        {
            ForAll(
                nameof(ChartHash_InvariantToMetadataAndTempo_AndSensitiveToNotes),
                seedDomain: 102,
                cases: PropertyIterations,
                (rng, run) => new HashMutationCase(GenerateRandomPackage(rng, run).Map, run % 11, run),
                CheckHashSensitivity,
                c =>
                {
                    var list = new List<HashMutationCase>();
                    if (c.Map.Charts.Count > 1)
                    {
                        var m = CloneMap(c.Map);
                        m.Charts = new List<OrtmChart> { m.Charts[0] };
                        list.Add(c with { Map = m });
                    }
                    return list;
                },
                c => $"mutationKind={c.PlayMutationKind}, seed={c.Seed}, notes={c.Map.Charts[0].Notes.Count}");
        }

        private static PropertyFailure? CheckHashSensitivity(HashMutationCase sample)
        {
            var baseMap = CloneMap(sample.Map);
            // With a key it does not know a chart has no identity.
            foreach (var chart in baseMap.Charts) chart.UnknownPlayKeys.Clear();
            OrtmPackage.EncodeMapCbor(baseMap);
            string baseHash = baseMap.Charts[0].ChartHash;

            // 1. Metadata-only mutations MUST NOT change ChartHash.
            var metaMap = CloneMap(baseMap);
            metaMap.Title = "Mutated Title " + sample.Seed;
            metaMap.TitleRomanized = "Rom " + sample.Seed;
            metaMap.Artist = "Mutated Artist";
            metaMap.ArtistRomanized = "ArtRom";
            metaMap.Mapper = "Other Mapper";
            metaMap.Source = "Other Source";
            metaMap.Description = "Different description";
            metaMap.Tags = new List<string> { "tagA", "tagB" };
            metaMap.Language = "japanese";
            metaMap.Explicit = !metaMap.Explicit;
            metaMap.OnlineId = "online-99999";
            metaMap.Audio = "renamed-audio.ogg";
            metaMap.Backgrounds = new List<string> { "bg-other.png" };
            metaMap.Video = "vid-other.mp4";
            metaMap.VideoStartTicks = 123456;
            metaMap.PreviewTimeTicks = 987654;
            metaMap.Charts[0].Name = "Renamed Difficulty";
            metaMap.Charts[0].OnlineId = "diff-999";
            metaMap.Charts[0].Background = "cbg-other.png";
            metaMap.Charts[0].UnknownChartKeys[77] = DeterministicCbor.Encode(w => w.WriteTextString("meta-only"));
            metaMap.Charts[0].Hitsounds = metaMap.Charts[0].Notes.Count == 0
                ? null
                : Enumerable.Repeat(OrtmHitsoundEntry.FromInteger(42), metaMap.Charts[0].Notes.Count).ToList();
            metaMap.Charts.Add(new OrtmChart { Name = "ExtraSibling", OverallDifficulty = 8.0 });
            OrtmPackage.EncodeMapCbor(metaMap, new Dictionary<int, byte[]> { [99] = DeterministicCbor.Encode(w => w.WriteInt32(99)) });
            if (metaMap.Charts[0].ChartHash != baseHash)
                return new PropertyFailure("MetadataMutatedHash", $"Expected {baseHash}, got {metaMap.Charts[0].ChartHash}");

            // 2. What is judged MUST ALWAYS change ChartHash, and the rest of the play data MUST NOT.
            var mut = CloneMap(baseMap);
            var ch = mut.Charts[0];
            var tp0 = mut.TimingPoints[0];
            bool kept = sample.PlayMutationKind is 0 or 8 or 9 or 10;
            switch (sample.PlayMutationKind)
            {
                case 0:
                    ch.OverallDifficulty = ch.OverallDifficulty == 5.5 ? 6.25 : 5.5;
                    break;
                case 1:
                    if (ch.Notes.Count < 2) ch.Notes.Add(new OrtmNote(ch.Notes.Count == 0 ? 0 : ch.Notes[0].StartTicks + 1000, 0));
                    else
                    {
                        var last = ch.Notes[^1];
                        ch.Notes[^1] = last with { StartTicks = last.StartTicks + 1 };
                    }
                    break;
                case 2:
                    if (ch.Notes.Count == 0) ch.Notes.Add(new OrtmNote(1000, 1));
                    else
                    {
                        var n = ch.Notes[0];
                        ch.Notes[0] = n with { Key = (byte)((n.Key + 1) % FormatKeys.KeyCount) };
                    }
                    break;
                case 3:
                    if (ch.Notes.Count == 0) ch.Notes.Add(new OrtmNote(1000, 0, OrtmNoteKind.Catch));
                    else
                    {
                        var n = ch.Notes[0];
                        var nextKind = n.Kind == OrtmNoteKind.Tap ? OrtmNoteKind.Catch : OrtmNoteKind.Tap;
                        ch.Notes[0] = new OrtmNote(n.StartTicks, n.Key, nextKind);
                    }
                    break;
                case 4:
                    int holdIdx = ch.Notes.FindIndex(n => n.Kind == OrtmNoteKind.Hold);
                    if (holdIdx >= 0)
                        ch.Notes[holdIdx] = ch.Notes[holdIdx] with { HoldLengthTicks = ch.Notes[holdIdx].HoldLengthTicks + 1 };
                    else
                        ch.Notes.Add(new OrtmNote(ch.Notes.Count == 0 ? 0 : ch.Notes[^1].StartTicks, 5, OrtmNoteKind.Hold, 5000, OrtmHoldFlags.CatchStart));
                    break;
                case 5:
                    int hIdx = ch.Notes.FindIndex(n => n.Kind == OrtmNoteKind.Hold);
                    if (hIdx >= 0)
                        ch.Notes[hIdx] = ch.Notes[hIdx] with { HoldFlags = ch.Notes[hIdx].HoldFlags ^ OrtmHoldFlags.CatchEnd };
                    else
                        ch.Notes.Add(new OrtmNote(ch.Notes.Count == 0 ? 0 : ch.Notes[^1].StartTicks, 6, OrtmNoteKind.Hold, 5000, OrtmHoldFlags.CatchEnd));
                    break;
                case 6:
                    // Tied chord order change vs adding a typing section.
                    int tieIdx = -1;
                    for (int i = 0; i + 1 < ch.Notes.Count; i++)
                    {
                        if (ch.Notes[i].StartTicks == ch.Notes[i + 1].StartTicks && ch.Notes[i] != ch.Notes[i + 1])
                        {
                            tieIdx = i;
                            break;
                        }
                    }
                    if (tieIdx >= 0)
                    {
                        (ch.Notes[tieIdx], ch.Notes[tieIdx + 1]) = (ch.Notes[tieIdx + 1], ch.Notes[tieIdx]);
                        kept = true;
                    }
                    else
                        ch.TypingSections.Add(new OrtmTypingSection(ch.TypingSections.Count == 0 ? 0 : ch.TypingSections[^1].StartTicks + 1, 1000, "mut"));
                    break;
                case 7:
                    ch.UnknownPlayKeys[88] = DeterministicCbor.Encode(w => w.WriteInt32(sample.Seed + 1));
                    break;
                case 8:
                    tp0.TimeTicks = tp0.TimeTicks - 1;
                    break;
                case 9:
                    tp0.Bpm = tp0.Bpm == 123.5 ? 145.25 : 123.5;
                    break;
                default:
                    if (sample.Seed % 3 == 0) tp0.MeterNumerator = tp0.MeterNumerator == 3 ? 5 : 3;
                    else if (sample.Seed % 3 == 1) tp0.SecondsOnly = !tp0.SecondsOnly;
                    else
                    {
                        double baseSec = tp0.TimeTicks / (double)TimeSpan.TicksPerSecond;
                        tp0.ExactSeconds = tp0.ExactSeconds.HasValue && tp0.ExactSeconds.Value != baseSec
                            ? null
                            : baseSec + 0.000123456;
                    }
                    break;
            }

            if (ch.Hitsounds != null && ch.Hitsounds.Count != ch.Notes.Count)
                ch.Hitsounds = null;
            OrtmPackage.EncodeMapCbor(mut);
            if (kept != (mut.Charts[0].ChartHash == baseHash))
                return new PropertyFailure(kept ? "MutationChangedHash" : "MutationDidNotChangeHash", $"MutationKind={sample.PlayMutationKind} gave {mut.Charts[0].ChartHash} after {baseHash}.");
            return null;
        }

        private sealed record CborAttack(string Kind, byte[] Payload, bool IncludeAudio, bool MustFail, bool CorruptZip = false);

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void AdversarialOrtmCborChaos_AlwaysReturnsDeterministicOrtmErrorWithoutCrashing()
        {
            ForAll(
                nameof(AdversarialOrtmCborChaos_AlwaysReturnsDeterministicOrtmErrorWithoutCrashing),
                seedDomain: 201,
                cases: PropertyIterations,
                GenerateCborAttack,
                CheckCborAttack,
                ShrinkCborAttack,
                a => $"kind={a.Kind}, len={a.Payload.Length}, audio={a.IncludeAudio}, hex={Convert.ToHexStringLower(a.Payload.AsSpan(0, Math.Min(a.Payload.Length, 32)))}");
        }

        private static CborAttack GenerateCborAttack(Random rng, int run)
        {
            return (run % 16) switch
            {
                0 => new CborAttack("DepthGt8", BuildDeepArrayCbor(9 + rng.Next(0, 6)), true, true),
                1 => new CborAttack("OversizedDeclaredArray", new byte[] { 0x9A, 0x7F, 0xFF, 0xFF, 0xFF, 0x01 }, true, true),
                2 => new CborAttack("OversizedDeclaredText", new byte[] { 0x7A, 0x7F, 0xFF, 0xFF, 0xFF, 0x61 }, true, true),
                3 => new CborAttack("NegativeNoteDelta", BuildForgedPlayMap(w =>
                {
                    w.WriteStartMap(3);
                    w.WriteUInt64(1); w.WriteDouble(5.0);
                    w.WriteUInt64(2); w.WriteStartArray(2); w.WriteInt64(100); w.WriteInt64(-1 - rng.Next(0, 1000)); w.WriteEndArray();
                    w.WriteUInt64(3); w.WriteByteString(new byte[] { 0, 1 });
                    w.WriteEndMap();
                }), true, true),
                4 => new CborAttack("InvalidKeyGe41", BuildForgedPlayMap(w =>
                {
                    w.WriteStartMap(3);
                    w.WriteUInt64(1); w.WriteDouble(5.0);
                    w.WriteUInt64(2); w.WriteStartArray(1); w.WriteInt64(0); w.WriteEndArray();
                    w.WriteUInt64(3); w.WriteByteString(new byte[] { (byte)(41 + rng.Next(0, 215)) });
                    w.WriteEndMap();
                }), true, true),
                5 => new CborAttack("ZeroHoldLength", BuildForgedPlayMap(w =>
                {
                    w.WriteStartMap(5);
                    w.WriteUInt64(1); w.WriteDouble(5.0);
                    w.WriteUInt64(2); w.WriteStartArray(1); w.WriteInt64(0); w.WriteEndArray();
                    w.WriteUInt64(3); w.WriteByteString(new byte[] { 0 });
                    w.WriteUInt64(4); w.WriteByteString(new byte[] { 1 });
                    w.WriteUInt64(5); w.WriteStartArray(1); w.WriteUInt64(0); w.WriteEndArray();
                    w.WriteEndMap();
                }), true, true),
                6 => new CborAttack("NonFiniteFloat", BuildNonFiniteFloatMap(rng), true, true),
                7 => new CborAttack("WrongCborType", BuildWrongTypeMap(rng), true, true),
                8 => new CborAttack("ZeroValidCharts", BuildZeroChartsMap(rng), true, true),
                9 => new CborAttack("MissingAudio", BuildMinimalValidCbor(), IncludeAudio: false, MustFail: true),
                10 => new CborAttack("IndefiniteLength", new byte[] { 0xBF, 0x00, 0x9F, 0x01, 0x00, 0xFF, 0xFF }, true, true),
                11 => new CborAttack("ReservedHoldFlags", BuildForgedPlayMap(w =>
                {
                    w.WriteStartMap(6);
                    w.WriteUInt64(1); w.WriteDouble(5.0);
                    w.WriteUInt64(2); w.WriteStartArray(1); w.WriteInt64(0); w.WriteEndArray();
                    w.WriteUInt64(3); w.WriteByteString(new byte[] { 0 });
                    w.WriteUInt64(4); w.WriteByteString(new byte[] { 1 });
                    w.WriteUInt64(5); w.WriteStartArray(1); w.WriteUInt64(100); w.WriteEndArray();
                    w.WriteUInt64(6); w.WriteByteString(new byte[] { (byte)(0x04 | rng.Next(1, 64)) });
                    w.WriteEndMap();
                }), true, true),
                12 => new CborAttack("TickRangeOverflow", BuildForgedPlayMap(w =>
                {
                    w.WriteStartMap(3);
                    w.WriteUInt64(1); w.WriteDouble(5.0);
                    w.WriteUInt64(2); w.WriteStartArray(2); w.WriteInt64(OrtmPackage.MaxTimeMagnitudeTicks); w.WriteUInt64(1); w.WriteEndArray();
                    w.WriteUInt64(3); w.WriteByteString(new byte[] { 0, 1 });
                    w.WriteEndMap();
                }), true, true),
                13 => new CborAttack("UnsupportedVersion", BuildUnsupportedVersionMap(rng), true, true),
                14 => new CborAttack("CorruptZip", RandomBytes(rng, 4, 64), true, true, CorruptZip: true),
                _ => new CborAttack("MutatedValidCbor", MutateBytes(rng, BuildMinimalValidCbor()), true, MustFail: false)
            };
        }

        private static PropertyFailure? CheckCborAttack(CborAttack attack)
        {
            using var ms = new MemoryStream();
            if (attack.CorruptZip)
            {
                ms.Write(attack.Payload, 0, attack.Payload.Length);
            }
            else
            {
                using var pkg = PackageArchive.Create();
                pkg.SetEntry(OrtmPackage.MapEntryName, attack.Payload, CompressionLevel.Optimal);
                if (attack.IncludeAudio)
                    pkg.SetEntry("audio.ogg", new byte[] { 0x4F, 0x67, 0x67, 0x53 }, CompressionLevel.NoCompression);
                pkg.Save(ms);
            }
            ms.Position = 0;

            try
            {
                OrtmPackage.Read(ms);
                return attack.MustFail
                    ? new PropertyFailure("AcceptedInvalidOrtm", $"Attack '{attack.Kind}' unexpectedly succeeded.")
                    : null;
            }
            catch (InvalidDataException ex)
            {
                if (!ex.Message.StartsWith("ERR_ORTM_", StringComparison.Ordinal))
                    return new PropertyFailure("NonDeterministicErrorCode", $"Expected ERR_ORTM_*, got: {ex.Message}");
                return null;
            }
        }

        private static IEnumerable<CborAttack> ShrinkCborAttack(CborAttack attack)
        {
            if (attack.Payload.Length > 2)
            {
                yield return attack with { Payload = attack.Payload[..(attack.Payload.Length / 2)] };
                yield return attack with { Payload = attack.Payload[..^1] };
            }
        }

        private static byte[] BuildDeepArrayCbor(int depth)
        {
            var w = new CborWriter(CborConformanceMode.Lax);
            for (int i = 0; i < depth; i++) w.WriteStartArray(1);
            w.WriteUInt64(1);
            for (int i = 0; i < depth; i++) w.WriteEndArray();
            return w.Encode();
        }

        private static byte[] BuildMinimalValidCbor()
        {
            var map = new OrtmMap
            {
                Title = "T", Artist = "A", Mapper = "M", Audio = "audio.ogg",
                TimingPoints = { new OrtmTimingPoint { TimeTicks = 0, Bpm = 120.0 } },
                Charts = { new OrtmChart { Name = "Normal", OverallDifficulty = 5.0, Notes = { new OrtmNote(0, 0) } } }
            };
            return OrtmPackage.EncodeMapCbor(map);
        }

        private static byte[] BuildForgedPlayMap(Action<CborWriter> writePlay)
        {
            var pw = new CborWriter(CborConformanceMode.Lax);
            writePlay(pw);
            byte[] playBytes = pw.Encode();

            var w = new CborWriter(CborConformanceMode.Lax);
            w.WriteStartMap(7);
            w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
            w.WriteUInt64(1); w.WriteTextString("T");
            w.WriteUInt64(3); w.WriteTextString("A");
            w.WriteUInt64(5); w.WriteTextString("M");
            w.WriteUInt64(12); w.WriteTextString("audio.ogg");
            w.WriteUInt64(17); w.WriteStartArray(1); w.WriteStartMap(2); w.WriteUInt64(1); w.WriteInt64(0); w.WriteUInt64(2); w.WriteDouble(120.0); w.WriteEndMap(); w.WriteEndArray();
            w.WriteUInt64(18); w.WriteStartArray(1); w.WriteStartMap(2); w.WriteUInt64(1); w.WriteTextString("Bad"); w.WriteUInt64(4); w.WriteEncodedValue(playBytes); w.WriteEndMap(); w.WriteEndArray();
            w.WriteEndMap();
            return w.Encode();
        }

        private static byte[] BuildNonFiniteFloatMap(Random rng)
        {
            double bad = rng.Next(3) switch { 0 => double.NaN, 1 => double.PositiveInfinity, _ => double.NegativeInfinity };
            int target = rng.Next(4);
            var w = new CborWriter(CborConformanceMode.Lax);
            w.WriteStartMap(7);
            w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
            w.WriteUInt64(1); w.WriteTextString("T");
            w.WriteUInt64(3); w.WriteTextString("A");
            w.WriteUInt64(5); w.WriteTextString("M");
            w.WriteUInt64(12); w.WriteTextString("audio.ogg");
            w.WriteUInt64(17);
            w.WriteStartArray(1);
            w.WriteStartMap(target == 1 ? 3 : 2);
            w.WriteUInt64(1); w.WriteInt64(0);
            w.WriteUInt64(2); w.WriteDouble(target == 0 ? bad : 120.0);
            if (target == 1) { w.WriteUInt64(4); w.WriteDouble(bad); }
            w.WriteEndMap();
            w.WriteEndArray();
            w.WriteUInt64(18);
            w.WriteStartArray(1);
            w.WriteStartMap(target == 3 ? 3 : 2);
            w.WriteUInt64(1); w.WriteTextString("C");
            w.WriteUInt64(4);
            w.WriteStartMap(3);
            w.WriteUInt64(1); w.WriteDouble(target == 2 ? bad : 5.0);
            w.WriteUInt64(2); w.WriteStartArray(1); w.WriteInt64(0); w.WriteEndArray();
            w.WriteUInt64(3); w.WriteByteString(new byte[] { 0 });
            w.WriteEndMap();
            if (target == 3) { w.WriteUInt64(5); w.WriteStartArray(1); w.WriteDouble(bad); w.WriteEndArray(); }
            w.WriteEndMap();
            w.WriteEndArray();
            w.WriteEndMap();
            return w.Encode();
        }

        private static byte[] BuildWrongTypeMap(Random rng)
        {
            var w = new CborWriter(CborConformanceMode.Lax);
            switch (rng.Next(5))
            {
                case 0: w.WriteStartArray(1); w.WriteInt32(1); w.WriteEndArray(); return w.Encode();
                case 1:
                    w.WriteStartMap(2);
                    w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
                    w.WriteUInt64(1); w.WriteInt32(12345);
                    w.WriteEndMap();
                    return w.Encode();
                case 2:
                    return BuildForgedPlayMap(pw => { pw.WriteStartMap(3); pw.WriteUInt64(1); pw.WriteInt64(5); pw.WriteUInt64(2); pw.WriteStartArray(0); pw.WriteEndArray(); pw.WriteUInt64(3); pw.WriteByteString(Array.Empty<byte>()); pw.WriteEndMap(); });
                case 3:
                    return BuildForgedPlayMap(pw => { pw.WriteStartMap(3); pw.WriteUInt64(1); pw.WriteDouble(5.0); pw.WriteUInt64(2); pw.WriteTextString("bad"); pw.WriteUInt64(3); pw.WriteByteString(Array.Empty<byte>()); pw.WriteEndMap(); });
                default:
                    return BuildForgedPlayMap(pw => { pw.WriteStartMap(4); pw.WriteUInt64(1); pw.WriteDouble(5.0); pw.WriteUInt64(2); pw.WriteStartArray(0); pw.WriteEndArray(); pw.WriteUInt64(3); pw.WriteByteString(Array.Empty<byte>()); pw.WriteUInt64(7); pw.WriteStartArray(1); pw.WriteInt64(0); pw.WriteEndArray(); pw.WriteEndMap(); });
            }
        }

        private static byte[] BuildZeroChartsMap(Random rng)
        {
            var w = new CborWriter(CborConformanceMode.Lax);
            w.WriteStartMap(7);
            w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
            w.WriteUInt64(1); w.WriteTextString("T");
            w.WriteUInt64(3); w.WriteTextString("A");
            w.WriteUInt64(5); w.WriteTextString("M");
            w.WriteUInt64(12); w.WriteTextString("audio.ogg");
            w.WriteUInt64(17); w.WriteStartArray(1); w.WriteStartMap(2); w.WriteUInt64(1); w.WriteInt64(0); w.WriteUInt64(2); w.WriteDouble(120.0); w.WriteEndMap(); w.WriteEndArray();
            w.WriteUInt64(18);
            if (rng.Next(2) == 0) { w.WriteStartArray(0); w.WriteEndArray(); }
            else { w.WriteStartArray(1); w.WriteStartMap(1); w.WriteUInt64(1); w.WriteTextString("NoPlay"); w.WriteEndMap(); w.WriteEndArray(); }
            w.WriteEndMap();
            return w.Encode();
        }

        private static byte[] BuildUnsupportedVersionMap(Random rng)
        {
            var w = new CborWriter(CborConformanceMode.Lax);
            w.WriteStartMap(1);
            w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64((ulong)(rng.Next(2) == 0 ? 0 : 2 + rng.Next(0, 50))); w.WriteUInt64(0); w.WriteEndArray();
            w.WriteEndMap();
            return w.Encode();
        }

        private static byte[] MutateBytes(Random rng, byte[] src)
        {
            byte[] copy = src.ToArray();
            int op = rng.Next(4);
            if (op == 0 && copy.Length > 1) return copy[..rng.Next(1, copy.Length)];
            if (op == 1) return copy.Concat(new byte[] { (byte)rng.Next(256) }).ToArray();
            int flips = rng.Next(1, 4);
            for (int i = 0; i < flips; i++) copy[rng.Next(copy.Length)] ^= (byte)(1 << rng.Next(8));
            return copy;
        }

        private static byte[] RandomBytes(Random rng, int minLen, int maxLen)
        {
            byte[] buf = new byte[rng.Next(minLen, maxLen + 1)];
            rng.NextBytes(buf);
            return buf;
        }

        private sealed record RtmAttack(string Kind, string? MetaJson, string? DiffJson, bool IncludeAudio, bool MustFail, string AudioName = "audio.mp3");

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void AdversarialRawRtmJsonChaos_AlwaysReturnsDeterministicOrtmErrorWithoutCrashing()
        {
            ForAll(
                nameof(AdversarialRawRtmJsonChaos_AlwaysReturnsDeterministicOrtmErrorWithoutCrashing),
                seedDomain: 202,
                cases: PropertyIterations,
                GenerateRtmAttack,
                CheckRtmAttack,
                ShrinkRtmAttack,
                a => $"kind={a.Kind}, audio={a.IncludeAudio}, meta={a.MetaJson}, diff={a.DiffJson}");
        }

        private static RtmAttack GenerateRtmAttack(Random rng, int run)
        {
            const string okMeta = """{"songName":"S","artistName":"A","mapper":"M","bpm":120,"audioFile":"audio.mp3","difficulties":[{"name":"N","filename":"N.rtm.json"}]}""";
            const string okDiff = """{"name":"N","overallDifficulty":5,"notes":[{"key":"a","time":100,"type":"tap"}]}""";
            string[] badTokens = { "NaN", "Infinity", "-Infinity", "+Infinity", "-NaN" };
            string tok = badTokens[rng.Next(badTokens.Length)];

            return (run % 15) switch
            {
                0 => new RtmAttack("UnquotedNonFiniteMeta", $$"""{"songName":"S","bpm":{{tok}},"audioFile":"audio.mp3","difficulties":[{"name":"N","filename":"N.rtm.json"}]}""", okDiff, true, true),
                1 => new RtmAttack("UnquotedNonFiniteNote", okMeta, $$"""{"name":"N","overallDifficulty":5,"notes":[{"key":"a","time":{{tok}},"type":"tap"}]}""", true, true),
                2 => new RtmAttack("UnquotedNonFiniteOd", okMeta, $$"""{"name":"N","overallDifficulty":{{tok}},"notes":[{"key":"a","time":100,"type":"tap"}]}""", true, true),
                3 => new RtmAttack("ExtremeTimestampHoldSpan", okMeta, """{"name":"N","overallDifficulty":5,"notes":[{"key":"a","startTime":-99999999999999999999999,"endTime":99999999999999999999999,"type":"hold"}]}""", true, true),
                4 => new RtmAttack("ExtremeTimestampTapClamp", okMeta, """{"name":"N","overallDifficulty":5,"notes":[{"key":"a","time":99999999999999999999999,"type":"tap"},{"key":"s","time":-99999999999999999999999,"type":"tap"}]}""", true, false),
                5 => new RtmAttack("ExtremeDoubleOverflow", okMeta, """{"name":"N","overallDifficulty":5,"notes":[{"key":"a","time":1e309,"type":"tap"}]}""", true, true),
                6 => new RtmAttack("MismatchedKey", okMeta, $$"""{"name":"N","overallDifficulty":5,"notes":[{"key":{{new[] { "\"tab\"", "\"enter\"", "\"\"", "\"é\"", "123", "null" }[rng.Next(6)]}},"time":100,"type":"tap"}]}""", true, true),
                7 => new RtmAttack("NullArrayElementNote", okMeta, """{"name":"N","overallDifficulty":5,"notes":[null,{"key":"a","time":100}]}""", true, true),
                8 => new RtmAttack("NullArrayElementMetaTp", """{"songName":"S","audioFile":"audio.mp3","timingPoints":[null],"difficulties":[{"name":"N","filename":"N.rtm.json"}]}""", okDiff, true, true),
                9 => new RtmAttack("NullArrayElementTyping", okMeta, """{"name":"N","overallDifficulty":5,"notes":[],"typingSections":[null]}""", true, true),
                10 => new RtmAttack("HitsoundDepthGt8Array", okMeta, """{"name":"N","overallDifficulty":5,"notes":[{"key":"a","time":100,"hitsound":[[[[[1]]]]]}]}""", true, true),
                11 => new RtmAttack("HitsoundDepthGt8Obj", okMeta, """{"name":"N","overallDifficulty":5,"notes":[{"key":"a","time":100,"hitsound":{"a":{"b":{"c":{"d":{"e":1}}}}}}]}""", true, true),
                12 => rng.Next(2) == 0
                    ? new RtmAttack("TypingEndBeforeStart", okMeta, """{"name":"N","overallDifficulty":5,"notes":[],"typingSections":[{"text":"hi","startTime":500,"endTime":400}]}""", true, true)
                    : new RtmAttack("OversizedEntryName", okMeta, okDiff, true, true, AudioName: new string('a', 260) + ".mp3"),
                13 => new RtmAttack("MissingAudioOrEmptyHold", okMeta, """{"name":"N","overallDifficulty":5,"notes":[{"key":"a","startTime":100,"endTime":100,"type":"hold"}]}""", rng.Next(2) == 0, true),
                _ => new RtmAttack("MalformedJsonOrRoot", rng.Next(2) == 0 ? "[]" : "{broken", rng.Next(2) == 0 ? "null" : okDiff, true, true)
            };
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void OrtmConverter_DuplicateHitsoundJsonKey_ReturnsDeterministicResultWithoutThrowing()
        {
            var attack = new RtmAttack(
                "HitsoundDuplicateJsonKey",
                """{"audioFile":"audio.mp3","difficulties":[{"name":"N","filename":"N.rtm.json"}]}""",
                """{"name":"N","overallDifficulty":5,"notes":[{"key":"a","time":100,"hitsound":{"volume":100,"volume":50}}]}""",
                IncludeAudio: true,
                MustFail: false);
            var failure = SafeCheck(CheckRtmAttack, attack);
            Assert.That(failure, Is.Null, failure == null ? "" : $"[{failure.Kind}] {failure.Detail}");
        }

        private PropertyFailure? CheckRtmAttack(RtmAttack attack)
        {
            string rtmPath = Path.Combine(root, "chaos.rtm");
            string outPath = Path.Combine(root, "chaos.ortm");
            if (File.Exists(outPath)) File.Delete(outPath);

            using (var fs = new FileStream(rtmPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false, entryNameEncoding: Encoding.UTF8))
            {
                if (attack.MetaJson != null)
                {
                    using var sw = new StreamWriter(zip.CreateEntry("meta.json").Open(), Encoding.UTF8);
                    sw.Write(attack.MetaJson);
                }
                if (attack.DiffJson != null)
                {
                    using var sw = new StreamWriter(zip.CreateEntry("N.rtm.json").Open(), Encoding.UTF8);
                    sw.Write(attack.DiffJson);
                }
                if (attack.IncludeAudio)
                {
                    using var s = zip.CreateEntry(attack.AudioName).Open();
                    s.Write(new byte[] { 0x49, 0x44, 0x33 });
                }
            }

            var res = OrtmConverter.ConvertRtmToOrtm(rtmPath, outPath);
            if (!res.Succeeded)
            {
                if (res.Errors.Count == 0)
                    return new PropertyFailure("FailedWithoutDiagnostics", $"Attack '{attack.Kind}' failed with 0 errors.");
                foreach (var err in res.Errors)
                {
                    if (string.IsNullOrEmpty(err.Code) || !err.Code.StartsWith("ERR_ORTM_", StringComparison.Ordinal))
                        return new PropertyFailure("NonDeterministicErrorCode", $"Expected ERR_ORTM_*, got '{err.Code}': {err.Message}");
                }
                return null;
            }

            if (attack.MustFail)
                return new PropertyFailure("AcceptedInvalidRtm", $"Attack '{attack.Kind}' unexpectedly succeeded.");
            OrtmPackage.Read(outPath);
            return null;
        }

        private static IEnumerable<RtmAttack> ShrinkRtmAttack(RtmAttack attack)
        {
            const string minMeta = """{"audioFile":"audio.mp3","difficulties":[{"name":"N","filename":"N.rtm.json"}]}""";
            if (attack.MetaJson != null && attack.MetaJson != minMeta && attack.DiffJson != null && attack.Kind.Contains("Hitsound"))
                yield return attack with { MetaJson = minMeta };
        }

        private static void WriteSyntheticRtm(string path, string title, int noteTimeMs, double bpm = 120.0)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false, entryNameEncoding: Encoding.UTF8))
            {
                using (var sw = new StreamWriter(zip.CreateEntry("meta.json").Open(), Encoding.UTF8))
                {
                    sw.Write($$"""
                        {
                          "mapsetId": "{{title}}",
                          "songName": "{{title}}",
                          "artistName": "Artist",
                          "mapper": "Mapper",
                          "bpm": {{bpm}},
                          "audioFile": "audio.mp3",
                          "difficulties": [{ "diffId": "d1", "name": "Normal", "filename": "Normal.rtm.json" }]
                        }
                        """);
                }
                using (var sw = new StreamWriter(zip.CreateEntry("Normal.rtm.json").Open(), Encoding.UTF8))
                {
                    sw.Write($$"""
                        {
                          "diffId": "d1",
                          "name": "Normal",
                          "overallDifficulty": 5.0,
                          "notes": [
                            { "key": "a", "time": {{noteTimeMs}}, "type": "tap" },
                            { "key": "s", "time": {{noteTimeMs * 2}}, "type": "tap" }
                          ]
                        }
                        """);
                }
                using (var s = zip.CreateEntry("audio.mp3").Open())
                    s.Write(new byte[] { 0x49, 0x44, 0x33, 0x03, 0x00 });
            }
            try
            {
                WindowsFileLock.Retry(() => File.Move(tmp, path, overwrite: true));
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { }
                throw;
            }
        }

        private static (BeatmapSet Set, ChartIndexEntry Entry) BuildSetAndEntry(string rtmPath, string title)
        {
            var info = new FileInfo(rtmPath);
            string hash = RtmParser.ReadArchive(rtmPath)!.Difficulties.Single().ChartHash;
            var set = new BeatmapSet
            {
                ArchivePath = rtmPath,
                FolderPath = Path.GetDirectoryName(rtmPath) ?? "",
                SetKey = title,
                SourceKind = 0,
                Meta = new BeatmapMeta { SongName = title, ArtistName = "Artist", Mapper = "Mapper", AudioFile = "audio.mp3" },
                Difficulties = { new BeatmapDifficulty { DiffId = "d1", Name = "Normal", EntryName = "Normal.rtm.json", OverallDifficulty = 5.0, ChartHash = hash } }
            };
            var entry = new ChartIndexEntry
            {
                SetKey = title,
                SourceKind = 0,
                Length = info.Length,
                WriteTicks = info.LastWriteTimeUtc.Ticks,
                Meta = set.Meta,
                AudioEntryName = "audio.mp3",
                Difficulties = { new DifficultySummary { DiffId = "d1", EntryName = "Normal.rtm.json", Name = "Normal", OverallDifficulty = 5.0, ChartHash = hash } }
            };
            return (set, entry);
        }

        // False only for a worker that hangs, so the callers can report which step left it busy.
        private static bool WaitForIdle(OrtmConversionWorker worker)
        {
            var sw = Stopwatch.StartNew();
            while (worker.Busy && sw.Elapsed < HangGuard.Limit)
                Thread.Sleep(5);
            return !worker.Busy;
        }

        private static PropertyFailure? VerifyDiskAndSqliteParityAfterReopen(string dataRoot, IReadOnlyCollection<string> survivingRtmPaths)
        {
            string mapsDir = ChartLibrary.ConvertedMapsDirectory(dataRoot);
            if (Directory.Exists(mapsDir))
            {
                var tmps = Directory.GetFiles(mapsDir, "*.tmp", SearchOption.AllDirectories);
                if (tmps.Length > 0)
                    return new PropertyFailure("StaleTmpFiles", $"Found {tmps.Length} stale .tmp file(s): {string.Join(", ", tmps.Select(Path.GetFileName))}");
            }

            using var reopenedDb = OpenRtDatabase.Open(dataRoot, writable: false);
            var reopenedStore = new LibraryStore(reopenedDb);
            var states = reopenedStore.GetConversionStates();
            var entries = reopenedStore.LoadEntries();

            var expectedDiskOrtms = new HashSet<string>(StringComparer.Ordinal);
            foreach (string src in survivingRtmPaths)
            {
                string fullSrc = Path.GetFullPath(src);
                var fi = new FileInfo(fullSrc);
                if (!states.TryGetValue(fullSrc, out var st))
                    return new PropertyFailure("MissingDbRow", $"Surviving .rtm missing from SQLite: {fullSrc}");
                if (string.IsNullOrEmpty(st.ConvertedOrtmPath) || !File.Exists(st.ConvertedOrtmPath))
                    return new PropertyFailure("MissingConvertedOrtm", $"SQLite lacks converted .ortm for {fullSrc} (path='{st.ConvertedOrtmPath}').");
                if (st.ConvertedLength != fi.Length || st.ConvertedWriteTicks != fi.LastWriteTimeUtc.Ticks)
                    return new PropertyFailure("StaleConversionStamp", $"Stamp mismatch for {fullSrc}: db=({st.ConvertedLength},{st.ConvertedWriteTicks}) disk=({fi.Length},{fi.LastWriteTimeUtc.Ticks}).");

                var read = OrtmPackage.Read(st.ConvertedOrtmPath);
                if (!entries.TryGetValue(fullSrc, out var idxEntry) || idxEntry.Difficulties.Count != read.Map.Charts.Count)
                    return new PropertyFailure("ChartCountMismatch", $"Chart count mismatch for {fullSrc}.");
                if (idxEntry.Difficulties[0].ChartHash != read.Map.Charts[0].ChartHash)
                    return new PropertyFailure("ChartHashMismatch", $"DB chart_hash '{idxEntry.Difficulties[0].ChartHash}' != ortm '{read.Map.Charts[0].ChartHash}'.");

                expectedDiskOrtms.Add(Path.GetFullPath(st.ConvertedOrtmPath));
            }

            if (Directory.Exists(mapsDir))
            {
                foreach (string ortm in Directory.GetFiles(mapsDir, "*" + OrtmPackage.Extension))
                {
                    string fullOrtm = Path.GetFullPath(ortm);
                    if (!expectedDiskOrtms.Contains(fullOrtm))
                        return new PropertyFailure("OrphanedOrtmFile", $"Orphaned .ortm left in Cache/Maps/: {Path.GetFileName(fullOrtm)}");
                }
            }

            foreach (var st in states.Values)
            {
                if (!survivingRtmPaths.Contains(st.SourcePath) && !string.IsNullOrEmpty(st.ConvertedOrtmPath))
                    return new PropertyFailure("StaleDbConversionPath", $"Deleted source '{st.SourcePath}' still has converted_ortm_path '{st.ConvertedOrtmPath}'.");
            }
            return null;
        }

        private sealed record WorkerChaosSchedule(int Seed, int FileCount, int OpsCount);

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void OrtmConversionWorker_ConcurrencyPauseStatChangeChaos_PreservesDiskAndSqliteParity()
        {
            ForAll(
                nameof(OrtmConversionWorker_ConcurrencyPauseStatChangeChaos_PreservesDiskAndSqliteParity),
                seedDomain: 301,
                cases: 12,
                (rng, run) => new WorkerChaosSchedule(run, rng.Next(3, 6), rng.Next(8, 16)),
                RunWorkerChaosSchedule,
                s => s.FileCount > 2 ? new[] { s with { FileCount = s.FileCount - 1, OpsCount = Math.Max(4, s.OpsCount - 2) } } : Array.Empty<WorkerChaosSchedule>(),
                s => $"seed={s.Seed}, files={s.FileCount}, ops={s.OpsCount}");
        }

        private PropertyFailure? RunWorkerChaosSchedule(WorkerChaosSchedule sched)
        {
            string dataRoot = Path.Combine(root, $"chaos-{sched.Seed}-{Guid.NewGuid():N}");
            string mapsIn = Path.Combine(dataRoot, "Beatmaps");
            Directory.CreateDirectory(mapsIn);

            var rng = CreateRng(sched.Seed, 302);
            var livePaths = new List<string>();
            var upserts = new Dictionary<string, ChartIndexEntry>(StringComparer.Ordinal);
            var sets = new Dictionary<string, BeatmapSet>(StringComparer.Ordinal);

            for (int i = 0; i < sched.FileCount; i++)
            {
                string p = Path.GetFullPath(Path.Combine(mapsIn, $"song_{i}.rtm"));
                WriteSyntheticRtm(p, $"Song{i}", 500 + i * 100);
                var (set, entry) = BuildSetAndEntry(p, $"Song{i}");
                livePaths.Add(p);
                sets[p] = set;
                upserts[p] = entry;
            }

            using (var db = OpenRtDatabase.Open(dataRoot, writable: true))
            using (var queue = new DatabaseWriteQueue(db))
            {
                var store = new LibraryStore(db, queue);
                store.ApplyChanges(upserts, Array.Empty<string>());

                using (var worker = new OrtmConversionWorker(dataRoot, store, persist: true))
                {
                    worker.Start(sets.Values.ToList());
                    int modCounter = 1;
                    for (int op = 0; op < sched.OpsCount; op++)
                    {
                        switch (rng.Next(5))
                        {
                            case 0: worker.Pause(); break;
                            case 1: worker.Resume(); break;
                            case 2:
                                if (livePaths.Count > 0)
                                {
                                    string target = livePaths[rng.Next(livePaths.Count)];
                                    WriteSyntheticRtm(target, Path.GetFileNameWithoutExtension(target), 1000 + modCounter++ * 75);
                                    WindowsFileLock.Retry(() => File.SetLastWriteTimeUtc(target, DateTime.UtcNow.AddSeconds(modCounter)));
                                    var (s2, e2) = BuildSetAndEntry(target, Path.GetFileNameWithoutExtension(target));
                                    sets[target] = s2;
                                    store.ApplyChanges(new Dictionary<string, ChartIndexEntry> { [target] = e2 }, Array.Empty<string>());
                                    worker.Start(sets.Values.ToList());
                                }
                                break;
                            case 3:
                                if (livePaths.Count > 1)
                                {
                                    int idx = rng.Next(livePaths.Count);
                                    string victim = livePaths[idx];
                                    livePaths.RemoveAt(idx);
                                    sets.Remove(victim);
                                    if (File.Exists(victim)) WindowsFileLock.Retry(() => File.Delete(victim));
                                    store.ApplyChanges(new Dictionary<string, ChartIndexEntry>(), new[] { victim });
                                    worker.Start(sets.Values.ToList());
                                }
                                break;
                            default:
                                worker.Start(sets.Values.ToList());
                                break;
                        }
                        if (op % 3 == 0) Thread.Sleep(2);
                    }

                    worker.Resume();
                    worker.Start(sets.Values.ToList());
                    if (!WaitForIdle(worker))
                        return new PropertyFailure("WorkerDeadlock", $"Worker remained busy (pending={worker.Pending}) after Resume+Start.");
                }
                queue.FlushAsync().GetAwaiter().GetResult();
            }

            return VerifyDiskAndSqliteParityAfterReopen(dataRoot, livePaths);
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void OrtmConversionWorker_InFlightDeleteDuringReconversion_LeavesNoOrphanedOrtm()
        {
            string dataRoot = Path.Combine(root, "race-reconvert-delete");
            string rtmPath = Path.GetFullPath(Path.Combine(dataRoot, "Beatmaps", "target.rtm"));
            WriteSyntheticRtm(rtmPath, "Target", 500);
            var (setV1, entryV1) = BuildSetAndEntry(rtmPath, "Target");

            using var enteredV2 = new ManualResetEventSlim(false);
            using var releaseV2 = new ManualResetEventSlim(false);
            int calls = 0;

            using (var db = OpenRtDatabase.Open(dataRoot, writable: true))
            using (var queue = new DatabaseWriteQueue(db))
            {
                var store = new LibraryStore(db, queue);
                store.ApplyChanges(new Dictionary<string, ChartIndexEntry> { [rtmPath] = entryV1 }, Array.Empty<string>());

                using (var worker = new OrtmConversionWorker(dataRoot, store, persist: true, converter: (src, dst) =>
                {
                    int n = Interlocked.Increment(ref calls);
                    if (n == 2)
                    {
                        enteredV2.Set();
                        releaseV2.Wait(HangGuard.Limit);
                    }
                    return OrtmConverter.ConvertRtmToOrtm(src, dst);
                }))
                {
                    // Phase 1: convert v1 cleanly so cached .ortm exists on disk + in SQLite.
                    worker.Start(new[] { setV1 });
                    Assert.That(WaitForIdle(worker), Is.True, HangGuard.Message("the v1 conversion to finish"));
                    string expectedOrtm = OrtmConversionWorker.ConvertedPathFor(dataRoot, rtmPath);
                    Assert.That(File.Exists(expectedOrtm), Is.True, "v1 .ortm should exist.");

                    // Phase 2: modify source to trigger v2 reconversion, then delete source + Start([]) while v2 is in flight.
                    WriteSyntheticRtm(rtmPath, "Target", 900);
                    File.SetLastWriteTimeUtc(rtmPath, DateTime.UtcNow.AddSeconds(5));
                    var (setV2, entryV2) = BuildSetAndEntry(rtmPath, "Target");
                    store.ApplyChanges(new Dictionary<string, ChartIndexEntry> { [rtmPath] = entryV2 }, Array.Empty<string>());
                    worker.Start(new[] { setV2 });
                    HangGuard.Wait(enteredV2, "the v2 conversion to enter the converter");

                    File.Delete(rtmPath);
                    store.ApplyChanges(new Dictionary<string, ChartIndexEntry>(), new[] { rtmPath });
                    worker.Start(Array.Empty<BeatmapSet>());

                    releaseV2.Set();
                    Assert.That(WaitForIdle(worker), Is.True, HangGuard.Message("the worker to settle after the delete"));
                }
                queue.FlushAsync().GetAwaiter().GetResult();
            }

            var failure = VerifyDiskAndSqliteParityAfterReopen(dataRoot, Array.Empty<string>());
            Assert.That(failure, Is.Null, failure == null ? "" : $"[{failure.Kind}] {failure.Detail}");
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void OrtmConversionWorker_ConcurrentDisposeDuringPauseAndInFlight_DoesNotDeadlockOrLeaveTmpFiles()
        {
            for (int iter = 0; iter < 8; iter++)
            {
                string dataRoot = Path.Combine(root, $"dispose-chaos-{iter}");
                string rtmA = Path.GetFullPath(Path.Combine(dataRoot, "Beatmaps", "a.rtm"));
                string rtmB = Path.GetFullPath(Path.Combine(dataRoot, "Beatmaps", "b.rtm"));
                WriteSyntheticRtm(rtmA, "A", 400 + iter);
                WriteSyntheticRtm(rtmB, "B", 800 + iter);
                var (setA, entryA) = BuildSetAndEntry(rtmA, "A");
                var (setB, entryB) = BuildSetAndEntry(rtmB, "B");

                using (var db = OpenRtDatabase.Open(dataRoot, writable: true))
                using (var queue = new DatabaseWriteQueue(db))
                {
                    var store = new LibraryStore(db, queue);
                    store.ApplyChanges(new Dictionary<string, ChartIndexEntry> { [rtmA] = entryA, [rtmB] = entryB }, Array.Empty<string>());

                    var worker = new OrtmConversionWorker(dataRoot, store, persist: true);
                    var t1 = Task.Run(() =>
                    {
                        for (int k = 0; k < 6; k++) { worker.Start(new[] { setA, setB }); worker.Pause(); worker.Resume(); }
                    });
                    var t2 = Task.Run(() => { Thread.Sleep(iter % 4); worker.Dispose(); });
                    HangGuard.Wait($"Dispose to get past Start, Pause and Resume in iteration {iter}", t1, t2);
                    queue.FlushAsync().GetAwaiter().GetResult();
                }

                string mapsDir = ChartLibrary.ConvertedMapsDirectory(dataRoot);
                if (Directory.Exists(mapsDir))
                    Assert.That(Directory.GetFiles(mapsDir, "*.tmp", SearchOption.AllDirectories), Is.Empty, $"Stale .tmp files left after dispose iteration {iter}.");
            }
        }
    }
}
