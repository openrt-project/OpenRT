using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Rating;
using OpenRT.Storage;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public sealed class ScoreCardsAdversarialTests
    {
        private string root = "";
        private HeadlessCanvas? sharedCanvas;

        [OneTimeSetUp]
        public void OneTimeSetUp() => sharedCanvas = HeadlessCanvas.TryCreate();

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            sharedCanvas?.Dispose();
            sharedCanvas = null;
        }

        static ScoreCardsAdversarialTests()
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

        [SetUp]
        public void SetUp()
        {
            UiPainter.Audit = null;
            root = Path.Combine(Path.GetTempPath(), "openrt-scorecards-adv-" + Guid.NewGuid().ToString("N"));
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

        private static OrtrReplay CreateMinimalReplay() => new()
        {
            Origin = OrtrReplay.OriginOpenRt,
            ChartHash = Enumerable.Repeat((byte)0x5A, NotesIdentity.DigestByteLength).ToArray(),
            ChartName = "Cascade",
            ProfileId = "0123456789abcdef0123456789abcdef",
            PlayedAtUnixSeconds = 1_784_116_800UL,
            GameVersion = "0.1.0",
            Ruleset = OrtrReplay.RulesetOpenRt,
            RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
            Mods = new() { "double-time" },
            RatePermille = 1500,
            WindowsTicks = new long[] { 225_000, 450_000, 900_000, 1_350_000, 1_800_000, 1_800_000 },
            ReleaseWindowsTicks = new long[] { 225_000, 450_000, 900_000, 1_350_000, 1_800_000, 1_800_000 },
            Events = new()
        };

        // ================================================================== Vector 1: ReplayExporter.ExportOrtr

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void ExportOrtr_16ConcurrentThreadsAcross10Waves_All160SucceedByteIdenticalWithZeroPartResidue()
        {
            string dataRoot = Path.Combine(root, "concurrent-export");
            Directory.CreateDirectory(dataRoot);
            var written = ReplayPath.WriteAtomic(dataRoot, CreateMinimalReplay(), "Cascade");
            byte[] sourceBytes = File.ReadAllBytes(written.FullPath);
            string stem = Path.GetFileNameWithoutExtension(written.FullPath);
            string exportsDir = ReplayExporter.ExportsDirectory(dataRoot);

            const int threadsPerWave = 16;
            const int waves = 10;
            var allExportedPaths = new HashSet<string>(StringComparer.Ordinal);

            for (int wave = 0; wave < waves; wave++)
            {
                using var barrier = new Barrier(threadsPerWave);
                var waveResults = new ReplayExportResult[threadsPerWave];
                var tasks = new Task[threadsPerWave];
                for (int t = 0; t < threadsPerWave; t++)
                {
                    int slot = t;
                    string inputPath = (slot & 1) == 0 ? written.RelativePath : written.FullPath;
                    tasks[slot] = Task.Run(() =>
                    {
                        barrier.SignalAndWait(HangGuard.Limit);
                        waveResults[slot] = ReplayExporter.ExportOrtr(dataRoot, inputPath);
                    });
                }
                Task.WaitAll(tasks);

                for (int slot = 0; slot < threadsPerWave; slot++)
                {
                    var res = waveResults[slot];
                    Assert.That(res.Succeeded, Is.True, $"wave={wave} slot={slot}: {res.ErrorMessage}");
                    Assert.That(res.ErrorCode, Is.Null, $"wave={wave} slot={slot}");
                    Assert.That(res.ExportedPath, Is.Not.Null, $"wave={wave} slot={slot}");
                    Assert.That(allExportedPaths.Add(res.ExportedPath!), Is.True, $"duplicate path in wave={wave}: {res.ExportedPath}");
                    Assert.That(File.ReadAllBytes(res.ExportedPath!), Is.EqualTo(sourceBytes), $"byte mismatch at {res.ExportedPath}");
                }

                int expectedTotal = (wave + 1) * threadsPerWave;
                var expectedNames = Enumerable.Range(0, expectedTotal)
                    .Select(i => i == 0 ? $"{stem}.ortr" : $"{stem}-{i + 1}.ortr")
                    .ToHashSet(StringComparer.Ordinal);
                var actualNames = allExportedPaths.Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
                Assert.That(actualNames, Is.EquivalentTo(expectedNames), $"wave={wave} suffix sequence mismatch");
                Assert.That(Directory.GetFiles(exportsDir, "*.part", SearchOption.AllDirectories), Is.Empty, $"wave={wave} leftover .part");
            }
        }

        private sealed record BadExportInput(string? Input, string Category)
        {
            public override string ToString() => Input == null ? "null" : $"\"{Input.Replace("\0", "\\0")}\" ({Category})";
        }

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void ExportOrtr_PathEscapeAndMalformedInputs_PropertyFuzz1000Runs()
        {
            string dataRoot = Path.Combine(root, "escape-fuzz", "data");
            string outsideDir = Path.Combine(root, "escape-fuzz", "outside");
            Directory.CreateDirectory(dataRoot);
            Directory.CreateDirectory(outsideDir);

            var valid = ReplayPath.WriteAtomic(dataRoot, CreateMinimalReplay(), "Safe Map");
            string monthDir = Path.GetDirectoryName(valid.FullPath)!;
            string outsideOrtr = Path.Combine(outsideDir, "outside.ortr");
            string rootSecretOrtr = Path.Combine(dataRoot, "root-secret.ortr");
            string evilSiblingDir = Path.Combine(dataRoot, "Replays-evil");
            string evilSiblingOrtr = Path.Combine(evilSiblingDir, "evil.ortr");
            string nonOrtrTxt = Path.Combine(monthDir, "notes.txt");
            string dirNamedOrtr = Path.Combine(monthDir, "directory.ortr");

            Directory.CreateDirectory(evilSiblingDir);
            Directory.CreateDirectory(dirNamedOrtr);
            File.Copy(valid.FullPath, outsideOrtr);
            File.Copy(valid.FullPath, rootSecretOrtr);
            File.Copy(valid.FullPath, evilSiblingOrtr);
            File.WriteAllText(nonOrtrTxt, "plain text");

            bool symlinksAvailable = true;
            string absFileLink = Path.Combine(monthDir, "abs-escape.ortr");
            string relFileLink = Path.Combine(monthDir, "rel-escape.ortr");
            string danglingLink = Path.Combine(monthDir, "dangling.ortr");
            string loopLinkA = Path.Combine(monthDir, "loop-a.ortr");
            string loopLinkB = Path.Combine(monthDir, "loop-b.ortr");
            string escapingDirLink = Path.Combine(ChartLibrary.ReplaysDirectory(dataRoot), "linked-outside");
            try
            {
                File.CreateSymbolicLink(absFileLink, outsideOrtr);
                File.CreateSymbolicLink(relFileLink, Path.Combine("..", "..", "root-secret.ortr"));
                File.CreateSymbolicLink(danglingLink, Path.Combine(outsideDir, "missing-target.ortr"));
                File.CreateSymbolicLink(loopLinkA, loopLinkB);
                File.CreateSymbolicLink(loopLinkB, loopLinkA);
                Directory.CreateSymbolicLink(escapingDirLink, outsideDir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                symlinksAvailable = false;
            }

            var seeds = new List<BadExportInput>
            {
                new(null, "null"),
                new("", "empty"),
                new("   \t\r\n ", "whitespace"),
                new("\0", "nul"),
                new(valid.RelativePath + "\0.ortr", "embedded-nul"),
                new(valid.RelativePath + " ", "trailing-space"),
                new("Replays/../root-secret.ortr", "dotdot-root"),
                new("Replays\\..\\root-secret.ortr", "backslash-dotdot"),
                new("Replays/2026-07/../../../outside/outside.ortr", "dotdot-outside"),
                new(outsideOrtr, "absolute-outside"),
                new(rootSecretOrtr, "absolute-root-sibling"),
                new("Replays-evil/evil.ortr", "prefix-collision-relative"),
                new(evilSiblingOrtr, "prefix-collision-absolute"),
                new("Replays/../Replays-evil/evil.ortr", "dotdot-prefix-collision"),
                new(ReplayPath.NormalizeRelativePath(dataRoot, nonOrtrTxt), "non-ortr-ext"),
                new(ReplayPath.NormalizeRelativePath(dataRoot, dirNamedOrtr), "directory-as-ortr"),
                new("Replays", "replays-dir-root"),
            };
            if (symlinksAvailable)
            {
                seeds.Add(new(ReplayPath.NormalizeRelativePath(dataRoot, absFileLink), "symlink-abs-outside"));
                seeds.Add(new(ReplayPath.NormalizeRelativePath(dataRoot, relFileLink), "symlink-rel-outside"));
                seeds.Add(new(ReplayPath.NormalizeRelativePath(dataRoot, danglingLink), "symlink-dangling"));
                seeds.Add(new(ReplayPath.NormalizeRelativePath(dataRoot, loopLinkA), "symlink-loop"));
                seeds.Add(new("Replays/linked-outside/outside.ortr", "dir-symlink-outside"));
            }

            var rng = new Random(89_1001);
            var candidates = new List<BadExportInput>(ColourPickerPropertyKit.Cases);
            candidates.AddRange(seeds);
            while (candidates.Count < ColourPickerPropertyKit.Cases)
            {
                candidates.Add(GenerateBadExportInput(rng, dataRoot, outsideOrtr, evilSiblingOrtr, symlinksAvailable));
            }

            string exportsDir = ReplayExporter.ExportsDirectory(dataRoot);
            ColourPickerPropertyKit.CheckAll(
                "ReplayExporter.ExportOrtr rejects traversal, symlinks outside Replays/, and malformed paths cleanly",
                "seed 89_1001",
                candidates,
                item =>
                {
                    if (Directory.Exists(exportsDir))
                        Directory.Delete(exportsDir, recursive: true);
                    var res = ReplayExporter.ExportOrtr(dataRoot, item.Input!);
                    if (res.Succeeded || res.ExportedPath != null)
                        return new PropertyFailure("escaped confinement", $"exported to '{res.ExportedPath}' for {item}");
                    if (res.ErrorCode == null || !res.ErrorCode.StartsWith("ERR_REPLAY_", StringComparison.Ordinal))
                        return new PropertyFailure("missing ERR_REPLAY_* code", $"got '{res.ErrorCode}' for {item}");
                    if (Directory.Exists(exportsDir) && Directory.GetFileSystemEntries(exportsDir).Length > 0)
                        return new PropertyFailure("left files in Exports/", $"entries={Directory.GetFileSystemEntries(exportsDir).Length}");
                    return null;
                },
                SimplerBadExportInputs);
        }

        private static BadExportInput GenerateBadExportInput(
            Random rng, string dataRoot, string outsideOrtr, string evilSiblingOrtr, bool symlinks)
        {
            return rng.Next(9) switch
            {
                0 => new("Replays/" + string.Join("/", Enumerable.Repeat("..", rng.Next(1, 6))) + "/outside/outside.ortr", "fuzz-dotdot"),
                1 => new("Replays-evil/" + new string('a', rng.Next(1, 40)) + ".ortr", "fuzz-prefix-collision"),
                2 => new("Replays/2026-07/bad" + (char)rng.Next(0, 32) + "\0" + rng.Next(100) + ".ortr", "fuzz-control-nul"),
                3 => new("Replays/2026-07/file" + rng.Next(1000) + (rng.Next(2) == 0 ? ".txt" : ".ortr.zip"), "fuzz-bad-ext"),
                4 => new(new string(' ', rng.Next(0, 12)) + (rng.Next(2) == 0 ? "" : "\t\n"), "fuzz-whitespace"),
                5 => new(outsideOrtr, "fuzz-abs-outside"),
                6 => new(evilSiblingOrtr, "fuzz-abs-prefix"),
                7 when symlinks => new("Replays/linked-outside/" + (rng.Next(2) == 0 ? "outside.ortr" : "./outside.ortr"), "fuzz-dir-symlink"),
                _ => new(Path.Combine(dataRoot, "..", "escape-" + rng.Next(1000) + ".ortr"), "fuzz-parent")
            };
        }

        private static IEnumerable<BadExportInput> SimplerBadExportInputs(BadExportInput item)
        {
            if (item.Input is not { Length: > 1 } s) yield break;
            if (s.Contains("./", StringComparison.Ordinal))
                yield return item with { Input = s.Replace("./", "", StringComparison.Ordinal) };
            for (int len = s.Length / 2; len >= 1; len /= 2)
            {
                yield return item with { Input = s[..len] };
                yield return item with { Input = s[^len..] };
            }
        }

        // ================================================================== Vector 2: RelativeTime.Format

        // Every line an age can be, in the words in use.
        private static Regex ValidRelativeTimePattern()
        {
            var ages = new[] { Texts.Common.DateMissing(), Texts.Common.AgeSeconds(), Texts.Common.AgeOneDay() }
                .Concat(Enumerable.Range(1, 59).Select(Texts.Common.AgeMinutes))
                .Concat(Enumerable.Range(1, 23).Select(Texts.Common.AgeHours))
                .Concat(Enumerable.Range(2, 5).Select(Texts.Common.AgeDays));
            return new Regex($@"^({string.Join("|", ages.Select(Regex.Escape))}|\d{{4}}-\d{{2}}-\d{{2}})$", RegexOptions.CultureInvariant);
        }

        private sealed record RelativeTimeCase(string? RawInput, DateTimeOffset NowUtc, DateTimeOffset? KnownInstantUtc)
        {
            public override string ToString() =>
                $"RelativeTime.Format({(RawInput == null ? "null" : $"\"{RawInput.Replace("\0", "\\0")}\"")}, DateTimeOffset.Parse(\"{NowUtc:O}\"))";
        }

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void RelativeTime_ExactBoundariesClockSkewAndExtremeOffsets_DeterministicAndPropertyFuzz1000Runs()
        {
            var now = new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
            var tick = TimeSpan.FromTicks(1);

            Assert.Multiple(() =>
            {
                Assert.That(RelativeTime.Format(null, now), Is.EqualTo(Texts.Common.DateMissing()));
                Assert.That(RelativeTime.Format("", now), Is.EqualTo(Texts.Common.DateMissing()));
                Assert.That(RelativeTime.Format("   \t\n ", now), Is.EqualTo(Texts.Common.DateMissing()));
                Assert.That(RelativeTime.Format("0001-01-01T00:00:00+14:00", now), Is.EqualTo(Texts.Common.DateMissing()));
                Assert.That(RelativeTime.Format("9999-12-31T23:59:59-14:00", now), Is.EqualTo(Texts.Common.DateMissing()));

                // Clock skew: a time ahead of the clock reads as the newest age, never as a negative one.
                Assert.That(RelativeTime.Format((now + tick).ToString("O", CultureInfo.InvariantCulture), now), Is.EqualTo(Texts.Common.AgeSeconds()));
                Assert.That(RelativeTime.Format(now.AddMinutes(5).ToString("O", CultureInfo.InvariantCulture), now), Is.EqualTo(Texts.Common.AgeSeconds()));
                Assert.That(RelativeTime.Format(now.AddDays(400).ToString("O", CultureInfo.InvariantCulture), now), Is.EqualTo(Texts.Common.AgeSeconds()));
                Assert.That(RelativeTime.Format(DateTimeOffset.MaxValue.ToString("O", CultureInfo.InvariantCulture), DateTimeOffset.MinValue), Is.EqualTo(Texts.Common.AgeSeconds()));
                Assert.That(RelativeTime.Format(DateTimeOffset.MinValue.ToString("O", CultureInfo.InvariantCulture), DateTimeOffset.MaxValue), Is.EqualTo("0001-01-01"));

                // Exact bucket boundaries.
                Assert.That(RelativeTime.Format((now - TimeSpan.FromSeconds(59)).ToString("O", CultureInfo.InvariantCulture), now), Is.EqualTo(Texts.Common.AgeSeconds()));
                Assert.That(RelativeTime.Format((now - TimeSpan.FromSeconds(60) + tick).ToString("O", CultureInfo.InvariantCulture), now), Is.EqualTo(Texts.Common.AgeSeconds()));
                Assert.That(RelativeTime.Format((now - TimeSpan.FromSeconds(60)).ToString("O", CultureInfo.InvariantCulture), now), Is.EqualTo(Texts.Common.AgeMinutes(1)));
                Assert.That(RelativeTime.Format((now - new TimeSpan(0, 59, 59)).ToString("O", CultureInfo.InvariantCulture), now), Is.EqualTo(Texts.Common.AgeMinutes(59)));
                Assert.That(RelativeTime.Format((now - TimeSpan.FromMinutes(60) + tick).ToString("O", CultureInfo.InvariantCulture), now), Is.EqualTo(Texts.Common.AgeMinutes(59)));
                Assert.That(RelativeTime.Format((now - TimeSpan.FromMinutes(60)).ToString("O", CultureInfo.InvariantCulture), now), Is.EqualTo(Texts.Common.AgeHours(1)));
                Assert.That(RelativeTime.Format((now - new TimeSpan(23, 59, 0)).ToString("O", CultureInfo.InvariantCulture), now), Is.EqualTo(Texts.Common.AgeHours(23)));
                Assert.That(RelativeTime.Format((now - TimeSpan.FromHours(24) + tick).ToString("O", CultureInfo.InvariantCulture), now), Is.EqualTo(Texts.Common.AgeHours(23)));
                Assert.That(RelativeTime.Format((now - TimeSpan.FromHours(24)).ToString("O", CultureInfo.InvariantCulture), now), Is.EqualTo(Texts.Common.AgeOneDay()));
                Assert.That(RelativeTime.Format((now - TimeSpan.FromDays(2) + tick).ToString("O", CultureInfo.InvariantCulture), now), Is.EqualTo(Texts.Common.AgeOneDay()));
                Assert.That(RelativeTime.Format((now - TimeSpan.FromDays(2)).ToString("O", CultureInfo.InvariantCulture), now), Is.EqualTo(Texts.Common.AgeDays(2)));
                Assert.That(RelativeTime.Format((now - TimeSpan.FromDays(6)).ToString("O", CultureInfo.InvariantCulture), now), Is.EqualTo(Texts.Common.AgeDays(6)));
                Assert.That(RelativeTime.Format((now - TimeSpan.FromDays(7) + tick).ToString("O", CultureInfo.InvariantCulture), now), Is.EqualTo(Texts.Common.AgeDays(6)));
                Assert.That(RelativeTime.Format((now - TimeSpan.FromDays(7)).ToString("O", CultureInfo.InvariantCulture), now), Is.EqualTo("2026-07-08"));

                // Non-UTC offset normalization on both playedAtUtc and nowUtc.
                Assert.That(RelativeTime.Format("2026-07-15T20:50:00+09:00", now.ToOffset(TimeSpan.FromHours(-5))), Is.EqualTo(Texts.Common.AgeMinutes(10)));
            });

            Regex valid = ValidRelativeTimePattern();
            ColourPickerPropertyKit.ForAll(
                "RelativeTime.Format obeys closed output grammar, offset invariance, and non-negative clock-skew bounds",
                89_2002,
                GenerateRelativeTimeCase,
                tc =>
                {
                    string formatted = RelativeTime.Format(tc.RawInput, tc.NowUtc);
                    if (!valid.IsMatch(formatted))
                        return new PropertyFailure("invalid output format", $"got '{formatted}'");
                    if (tc.KnownInstantUtc is DateTimeOffset instant)
                    {
                        string canonical = RelativeTime.Format(
                            instant.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                            tc.NowUtc.ToUniversalTime());
                        if (formatted != canonical)
                            return new PropertyFailure("offset variance", $"got '{formatted}' vs UTC '{canonical}'");
                        if (instant > tc.NowUtc && formatted != Texts.Common.AgeSeconds())
                            return new PropertyFailure("future skew not clamped", $"got '{formatted}'");
                    }
                    return null;
                },
                SimplerRelativeTimeCases);
        }

        private static RelativeTimeCase GenerateRelativeTimeCase(Random rng)
        {
            var baseNow = rng.Next(6) switch
            {
                0 => DateTimeOffset.MinValue,
                1 => DateTimeOffset.MaxValue,
                _ => new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.FromMinutes(rng.Next(-12, 15) * 30))
            };
            if (rng.Next(3) == 0)
            {
                string? malformed = rng.Next(7) switch
                {
                    0 => null,
                    1 => "",
                    2 => "   \t\r\n ",
                    3 => "2026-13-45T99:99:99Z",
                    4 => "0001-01-01T00:00:00+14:00",
                    5 => "9999-12-31T23:59:59-14:00",
                    _ => new string(Enumerable.Range(0, rng.Next(1, 48)).Select(_ => (char)rng.Next(0, 128)).ToArray())
                };
                return new RelativeTimeCase(malformed, baseNow, null);
            }

            long minTicks = DateTimeOffset.MinValue.Ticks + TimeSpan.FromHours(15).Ticks;
            long maxTicks = DateTimeOffset.MaxValue.Ticks - TimeSpan.FromHours(15).Ticks;
            long anchorTicks = Math.Clamp(baseNow.UtcTicks, minTicks, maxTicks);
            long deltaTicks = rng.Next(6) switch
            {
                0 => rng.NextInt64(-TimeSpan.FromDays(10).Ticks, TimeSpan.FromDays(10).Ticks),
                1 => TimeSpan.FromSeconds(rng.Next(58, 62)).Ticks * -1,
                2 => TimeSpan.FromMinutes(rng.Next(58, 62)).Ticks * -1,
                3 => TimeSpan.FromHours(rng.Next(23, 49)).Ticks * -1,
                4 => TimeSpan.FromDays(rng.Next(1, 8)).Ticks * -1,
                _ => TimeSpan.FromMinutes(rng.Next(1, 5000)).Ticks
            };
            var instantUtc = new DateTimeOffset(Math.Clamp(anchorTicks + deltaTicks, minTicks, maxTicks), TimeSpan.Zero);
            var offset = TimeSpan.FromMinutes(rng.Next(-12, 15) * 30);
            bool compact = rng.Next(5) == 0;
            if (compact)
                instantUtc = new DateTimeOffset(instantUtc.Year, instantUtc.Month, instantUtc.Day, instantUtc.Hour, instantUtc.Minute, instantUtc.Second, TimeSpan.Zero);
            string raw = compact
                ? instantUtc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)
                : instantUtc.ToOffset(offset).ToString("O", CultureInfo.InvariantCulture);
            return new RelativeTimeCase(raw, baseNow, instantUtc);
        }

        private static IEnumerable<RelativeTimeCase> SimplerRelativeTimeCases(RelativeTimeCase tc)
        {
            var fixedNow = new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
            if (tc.NowUtc != fixedNow && tc.KnownInstantUtc == null)
                yield return tc with { NowUtc = fixedNow };
            if (tc.RawInput is { Length: > 1 } s && tc.KnownInstantUtc == null)
                yield return tc with { RawInput = s[..(s.Length / 2)] };
        }

        // ================================================================== Vector 3: SongSelectScreen & ResultsControls

        private static ScoreRow[] MakeScoreRows(int count) =>
            Enumerable.Range(0, count)
                .Select(i => new ScoreRow("S", 9_500_000 - i * 5_000, 99.50 - i * 0.05, 600 - i, "DT", "just now", $"Replays/2026-07/s{i}.ortr", "J7"))
                .ToArray();

        private static void SetSimulatedDrawnHits(SongSelectScreen screen, IReadOnlyList<SongSelectHit> hits, IReadOnlyList<ChartListItem> items, BeatmapSet? set)
        {
            var field = typeof(SongSelectScreen).GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!;
            field.SetValue(screen, Activator.CreateInstance(field.FieldType, hits, items, set));
        }

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void SongSelectAndResultsControls_DrawVsUpdateRaceChaos_200Iterations()
        {
            var canvas = sharedCanvas;
            var screen = new SongSelectScreen(root) { SynchronousArt = true };
            var resultsControls = new ResultsControls();
            var diffA = SearchTestData.Diff("Hard");
            var diffB = SearchTestData.Diff("Insane");
            var set = SearchTestData.Set("Nebula", difficulties: new[] { diffA, diffB });
            var items = new[] { new ChartListItem(set, diffA), new ChartListItem(set, diffB) };
            var previewChart = new PreviewChart(
                "Nebula", "Artist", "Mapper", "Hard", ShownRating.Rated(RatingKind.Rhythm, 5.2),
                180, 120, 400, 8.0, "EN", 2, null, Colour4.FromHex("#2A3B4C"), Colour4.FromHex("#4DA3FF"));
            var rows50 = MakeScoreRows(50);
            var rows1 = MakeScoreRows(1);
            var rows0 = Array.Empty<ScoreRow>();

            var exceptions = new ConcurrentQueue<Exception>();
            const int iterations = 200;

            for (int iter = 0; iter < iterations; iter++)
            {
                int seed = 89_3000 + iter;
                int[] counts = { 50, 1, 0, (iter % 3 == 0 ? 50 : 0) };
                string chartKey = $"chart-{iter % 4}";
                bool startJ4 = (iter & 1) == 1;

                screen.SyncScores(rows50, ScoreListState.Ready, startJ4, chartKey, viewportHeight: 208f);
                screen.SelectScore(49);
                screen.SetFocus((iter & 2) == 0 ? SongSelectFocus.Scores : SongSelectFocus.ScoreMode);

                IReadOnlyList<(string Action, RectangleF Rect)> latestResultsButtons = new[]
                {
                    (PlayResult.PlayAction, new RectangleF(40f, 980f, 180f, 48f)),
                    (PlayResult.PlayedModeAction, new RectangleF(1500f, 20f, 90f, 28f)),
                    (PlayResult.R7ModeAction, new RectangleF(1592f, 20f, 50f, 28f)),
                    (PlayResult.ExportReplayAction, new RectangleF(234f, 980f, 200f, 48f)),
                    (PlayResult.DoneAction, new RectangleF(1730f, 980f, 150f, 48f))
                };

                var updateTask = Task.Run(() =>
                {
                    try
                    {
                        var rng = new Random(seed);
                        foreach (int nextCount in counts)
                        {
                            var slice = nextCount == 50 ? rows50 : nextCount == 1 ? rows1 : rows0;
                            var st = nextCount > 0 ? ScoreListState.Ready : ScoreListState.Empty;
                            bool j4 = rng.Next(2) == 1;
                            string key = rng.Next(4) == 0 ? $"chart-{rng.Next(6)}" : chartKey;
                            screen.SyncScores(slice, st, j4, key, viewportHeight: 208f);
                            screen.MoveFocus(rng.Next(2) == 0 ? -1 : 1);
                            screen.MoveScoreMode(rng.Next(2) == 0 ? -1 : 1);
                            screen.MoveScoreSelection(rng.Next(2) == 0 ? -1 : 1);
                            screen.ScrollScores((float)(rng.NextDouble() * 8.0 - 4.0));
                            if (screen.HitAt(new Vector2(200f, 720f)) is { } hit)
                                screen.HandleScoreClick(hit.Hit);
                            screen.ActivateFocusedScore();

                            var btns = Volatile.Read(ref latestResultsButtons);
                            resultsControls.MoveFocus(btns.Select(b => b.Action).ToArray(), rng.Next(2) == 0 ? -1 : 1);
                            resultsControls.PointerMoved(new Vector2(1520f, 30f));
                            if (rng.Next(5) == 0) resultsControls.Reset();
                        }
                    }
                    catch (Exception ex) { exceptions.Enqueue(ex); }
                });

                try
                {
                    int[] drawSteps = { 50, 1, 0 };
                    for (int stepIdx = 0; stepIdx < drawSteps.Length; stepIdx++)
                    {
                        int drawCount = drawSteps[stepIdx];
                        var slice = drawCount == 50 ? rows50 : drawCount == 1 ? rows1 : rows0;
                        var st = drawCount > 0 ? ScoreListState.Ready : ScoreListState.Empty;
                        bool j4 = (iter + drawCount) % 2 == 0;
                        var input = new SongSelectInput(
                            items, 0, (set, diffA), LibraryState.Loaded, null, Array.Empty<string>(),
                            "", "Search", "Title", "Empty", Array.Empty<string>(), null,
                            new[] { ("Enter", "Play") }, "2 difficulties",
                            Scores: slice, ScoreState: st, IsR7Scores: j4, ScoreChartKey: chartKey);

                        if (canvas != null && stepIdx == iter % drawSteps.Length)
                        {
                            canvas.DrawFrame(r =>
                            {
                                screen.Draw(r, canvas.Theme, canvas.Images, input);
                                var playRes = new PlayResult(
                                    "S", 9_000_000, 99.1, 400, 350, 40, 8, 2, 0, 0,
                                    "Rhythm Score", "30.10", new[] { -4.0, 3.5 }, 180, 22.5, 45.0,
                                    "DT 1.5×", "Played just now", HasReplay: drawCount > 0, JudgeLabelWords: "J7",
                                    GoodWindowMs: 67.5,
                                    AlternateR7: drawCount > 0 ? new PlayResultR7View("SS", 9_800_000, 100.0, 390, 10, 0, 0, 0, 0) : null,
                                    IsR7Selected: j4 && drawCount > 0,
                                    PrimaryActionLabel: PlayResult.PlayAction);
                                var drawnBtns = PreviewScreens.Results(r, canvas.Theme, previewChart, playRes, canvas.Images, 1920f, 1080f);
                                Volatile.Write(ref latestResultsButtons, drawnBtns);
                                resultsControls.Paint(new UiPainter(r, canvas.Skin, canvas.Images), drawnBtns, PlayResult.PlayAction);
                            });
                        }
                        else
                        {
                            screen.SyncScores(slice, st, j4, chartKey, viewportHeight: 208f);
                            var simHits = new List<SongSelectHit>
                            {
                                new(SongSelectHit.ScoresAreaAction, -1, new RectangleF(40f, 680f, 880f, 208f)),
                                new(SongSelectHit.ListAction, -1, new RectangleF(1000f, 160f, 860f, 840f))
                            };
                            for (int r = 0; r < Math.Min(drawCount, 4); r++)
                                simHits.Add(new(SongSelectHit.ScoreAction, r, new RectangleF(48f, 680f + r * 52f, 860f, 52f)));
                            SetSimulatedDrawnHits(screen, simHits, items, set);
                        }
                    }
                }
                catch (Exception ex) { exceptions.Enqueue(ex); }

                updateTask.Wait();
                Assert.That(exceptions, Is.Empty, $"iter={iter}: {string.Join(" | ", exceptions)}");

                // Settle onto a 0-score chart in Played mode and verify valid focus and exact 0-score Tab cycle.
                screen.SyncScores(rows0, ScoreListState.Empty, r7Mode: false, chartKey: $"empty-{iter}", viewportHeight: 208f);
                Assert.That(float.IsFinite(screen.ScoreScrollOffset), Is.True, $"iter={iter}: non-finite scroll offset");
                Assert.That(screen.ScoreScrollOffset, Is.EqualTo(0f), $"iter={iter}");
                Assert.That(screen.SelectedScoreIndex, Is.EqualTo(0), $"iter={iter}");
                Assert.That(screen.FocusedStop, Is.Not.EqualTo(SongSelectFocus.Scores).And.Not.EqualTo(SongSelectFocus.ScoreMode), $"iter={iter}");

                screen.SetFocus(SongSelectFocus.List);
                var expectedZeroScoreOrder = canvas != null
                    ? new[] { SongSelectFocus.Mods, SongSelectFocus.Settings, SongSelectFocus.Difficulties, SongSelectFocus.Search, SongSelectFocus.List }
                    : new[] { SongSelectFocus.Mods, SongSelectFocus.Settings, SongSelectFocus.Search, SongSelectFocus.List };
                var actualForward = Enumerable.Range(0, expectedZeroScoreOrder.Length)
                    .Select(_ => { screen.MoveFocus(1); return screen.FocusedStop; })
                    .ToArray();
                Assert.That(actualForward, Is.EqualTo(expectedZeroScoreOrder), $"iter={iter}: 0-score Tab parity broken");
            }
        }

        private sealed record ScoreStateStep(string Name, Action<SongSelectScreen, ScoreModelState> Apply)
        {
            public override string ToString() => Name;
        }

        private sealed class ScoreModelState
        {
            public int Count = 50;
            public ScoreListState State = ScoreListState.Ready;
            public bool HasLibrary = true;
            public float ViewportHeight = 208f;
        }

        private sealed record ScoreStepSequence(IReadOnlyList<ScoreStateStep> Steps)
        {
            public override string ToString() => $"[{string.Join("; ", Steps)}]";
        }

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void SongSelectScreen_WheelScrollFuzz_Property1000Runs()
        {
            var rowsPool = MakeScoreRows(50);
            ColourPickerPropertyKit.ForAll(
                "SongSelectScreen.ScrollScores keeps ScoreScrollOffset finite across arbitrary float wheel deltas",
                89_3003,
                rng => GenerateScoreStepSequence(rng, rowsPool, allowNonFiniteWheel: true),
                seq => CheckScoreStepSequence(seq, rowsPool),
                SimplerScoreStepSequences);
        }

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void SongSelectScreen_FocusAndZeroScoreTabParity_Property1000Runs()
        {
            var rowsPool = MakeScoreRows(50);
            ColourPickerPropertyKit.ForAll(
                "SongSelectScreen keeps valid focus targets and exact 0-score Tab parity across shrink races and mode toggles",
                89_3004,
                rng => GenerateScoreStepSequence(rng, rowsPool, allowNonFiniteWheel: false),
                seq => CheckScoreStepSequence(seq, rowsPool),
                SimplerScoreStepSequences);
        }

        private PropertyFailure? CheckScoreStepSequence(ScoreStepSequence seq, ScoreRow[] rowsPool)
        {
            var screen = new SongSelectScreen(root);
            var model = new ScoreModelState();
            screen.SyncScores(rowsPool, ScoreListState.Ready, r7Mode: false, chartKey: "c0", viewportHeight: model.ViewportHeight);

            foreach (var step in seq.Steps)
            {
                step.Apply(screen, model);

                if (!float.IsFinite(screen.ScoreScrollOffset))
                    return new PropertyFailure("non-finite ScoreScrollOffset", $"offset={screen.ScoreScrollOffset} after {step}");

                float maxScroll = Math.Max(0f, model.Count * PreviewScreens.ScoreRowHeight - Math.Max(0f, model.ViewportHeight));
                if (screen.ScoreScrollOffset < -0.01f || screen.ScoreScrollOffset > maxScroll + 0.01f)
                    return new PropertyFailure("scroll out of bounds", $"offset={screen.ScoreScrollOffset}, max={maxScroll} after {step}");

                int maxIdx = Math.Max(0, model.Count - 1);
                if (screen.SelectedScoreIndex < 0 || screen.SelectedScoreIndex > maxIdx)
                    return new PropertyFailure("SelectedScoreIndex out of bounds", $"idx={screen.SelectedScoreIndex}, count={model.Count} after {step}");

                bool scoresVisible = model.HasLibrary && model.State == ScoreListState.Ready && model.Count > 0;
                bool modeVisible = model.HasLibrary && ((model.State == ScoreListState.Ready && model.Count > 0) || screen.IsR7Scores);
                if (!scoresVisible && screen.FocusedStop == SongSelectFocus.Scores)
                    return new PropertyFailure("orphaned Scores focus", $"FocusedStop=Scores while count={model.Count}, state={model.State} after {step}");
                if (!modeVisible && screen.FocusedStop == SongSelectFocus.ScoreMode)
                    return new PropertyFailure("orphaned ScoreMode focus", $"FocusedStop=ScoreMode while count={model.Count}, isR7={screen.IsR7Scores} after {step}");
            }
            return null;
        }

        private static ScoreStepSequence GenerateScoreStepSequence(Random rng, ScoreRow[] rowsPool, bool allowNonFiniteWheel)
        {
            float[] wheelValues = allowNonFiniteWheel
                ? new[] { -4f, -1f, 0f, 0.5f, 2f, 100f, float.NaN, float.PositiveInfinity, float.NegativeInfinity }
                : new[] { -4f, -1f, 0f, 0.5f, 2f, 100f };
            int[] counts = { 0, 1, 5, 50 };
            int len = rng.Next(4, 14);
            var steps = new List<ScoreStateStep>(len);
            for (int i = 0; i < len; i++)
            {
                steps.Add(rng.Next(9) switch
                {
                    0 => MakeSyncStep(counts[rng.Next(counts.Length)], rng.Next(2) == 1, $"c{rng.Next(3)}", rowsPool),
                    1 => MakeScrollStep(wheelValues[rng.Next(wheelValues.Length)]),
                    2 => MakeMoveFocusStep(rng.Next(2) == 0 ? -1 : 1),
                    3 => MakeMoveModeStep(rng.Next(2) == 0 ? -1 : 1),
                    4 => new ScoreStateStep("ToggleScoreMode()", (s, _) => s.ToggleScoreMode()),
                    5 => MakeSelectModeStep(rng.Next(2) == 1),
                    6 => MakeMoveScoreStep(rng.Next(2) == 0 ? -1 : 1),
                    7 => MakeStaleClickStep(rng.Next(3) switch { 0 => SongSelectHit.ScoreAction, 1 => SongSelectHit.ScoreModePlayedAction, _ => SongSelectHit.ScoreModeR7Action }, rng.Next(2) == 0 ? 0 : 49),
                    _ => new ScoreStateStep("ActivateFocusedScore()", (s, _) => s.ActivateFocusedScore())
                });
            }
            return new ScoreStepSequence(steps);
        }

        private static ScoreStateStep MakeSyncStep(int count, bool j4, string key, ScoreRow[] pool) =>
            new($"SyncScores(count:{count}, j4:{j4}, key:\"{key}\")", (s, m) =>
            {
                m.Count = count;
                m.State = count > 0 ? ScoreListState.Ready : ScoreListState.Empty;
                var slice = count == 0 ? Array.Empty<ScoreRow>() : pool.Take(count).ToArray();
                s.SyncScores(slice, m.State, j4, key, viewportHeight: m.ViewportHeight, hasLibrary: m.HasLibrary);
            });

        private static ScoreStateStep MakeScrollStep(float notches) =>
            new($"ScrollScores({ColourPickerPropertyKit.F(notches)})", (s, _) => s.ScrollScores(notches));

        private static ScoreStateStep MakeMoveFocusStep(int dir) =>
            new($"MoveFocus({dir})", (s, _) => s.MoveFocus(dir));

        private static ScoreStateStep MakeMoveModeStep(int dir) =>
            new($"MoveScoreMode({dir})", (s, _) => s.MoveScoreMode(dir));

        private static ScoreStateStep MakeSelectModeStep(bool j4) =>
            new($"SelectScoreMode({j4})", (s, _) => s.SelectScoreMode(j4));

        private static ScoreStateStep MakeMoveScoreStep(int dir) =>
            new($"MoveScoreSelection({dir})", (s, _) => s.MoveScoreSelection(dir));

        private static ScoreStateStep MakeStaleClickStep(string action, int index) =>
            new($"HandleScoreClick({action}, {index})", (s, _) =>
                s.HandleScoreClick(new SongSelectHit(action, index, new RectangleF(48f, 700f, 800f, 52f))));

        private static IEnumerable<ScoreStepSequence> SimplerScoreStepSequences(ScoreStepSequence seq)
        {
            var list = seq.Steps;
            for (int size = list.Count / 2; size >= 1; size /= 2)
            {
                for (int start = 0; start + size <= list.Count; start += size)
                    yield return new ScoreStepSequence(list.Take(start).Concat(list.Skip(start + size)).ToList());
            }
            for (int i = 0; i < list.Count; i++)
                yield return new ScoreStepSequence(list.Take(i).Concat(list.Skip(i + 1)).ToList());
        }

        // ================================================================== Vector 4: PlayResult & J4 Projections

        private static readonly double[] FuzzDoubles =
        {
            0.0, -0.0, -12.5, 12.5, 95.0, 99.95, 100.0, 180.0, 1e200, -1e200,
            double.NaN, double.PositiveInfinity, double.NegativeInfinity
        };

        private static string D(double v) =>
            double.IsNaN(v) ? "double.NaN"
            : double.IsPositiveInfinity(v) ? "double.PositiveInfinity"
            : double.IsNegativeInfinity(v) ? "double.NegativeInfinity"
            : v.ToString("R", CultureInfo.InvariantCulture);

        private sealed record PlayProjectionCase(
            double[] HitErrors,
            double? StoredMeanErrorMs,
            double? StoredUnstableRate,
            double Accuracy,
            double TimingRangeMs,
            double PerfectWindowMs,
            double GreatWindowMs,
            double GoodWindowMs,
            bool HasAlternateJ4,
            double R7Accuracy,
            bool IsR7Selected,
            bool NullTimingStatus,
            double PlaybackRate,
            double? OdOverride,
            int? JudgeLevel)
        {
            public override string ToString() =>
                $"PlayProjectionCase(HitErrors:[{string.Join(", ", HitErrors.Select(D))}], " +
                $"StoredMean:{(StoredMeanErrorMs is double m ? D(m) : "null")}, " +
                $"StoredUr:{(StoredUnstableRate is double u ? D(u) : "null")}, " +
                $"Acc:{D(Accuracy)}, Range:{D(TimingRangeMs)}, HasJ4:{HasAlternateJ4}, J4Sel:{IsR7Selected}, " +
                $"NullTimingStatus:{NullTimingStatus}, Rate:{D(PlaybackRate)}, OdOverride:{(OdOverride is double o ? D(o) : "null")}, Judge:{JudgeLevel?.ToString() ?? "null"})";
        }

        private static bool ContainsNonFiniteToken(string? text) =>
            text != null && (text.Contains("NaN", StringComparison.OrdinalIgnoreCase)
                             || text.Contains("Infinity", StringComparison.OrdinalIgnoreCase)
                             || text.Contains('∞'));

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void PlayResult_BoundedHitsNonFiniteStoredAndNullAlternateJ4_Property1000Runs()
        {
            var recorder = new UiTextRecorder();
            int drawnCount = 0;
            ColourPickerPropertyKit.ForAll(
                "PlayResult with bounded HitErrors, non-finite StoredMeanErrorMs/StoredUnstableRate, and IsR7Selected with null AlternateR7",
                89_4003,
                GenerateBoundedHitsNonFiniteStoredCase,
                tc => CheckPlayProjectionCase(tc, recorder, drawUi: drawnCount++ < 48),
                SimplerPlayProjectionCases);
        }

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void PlayResultAndJ4Projections_PropertyFuzz1000Runs_NeverThrowOrEmitNonFiniteStrings()
        {
            var recorder = new UiTextRecorder();
            ColourPickerPropertyKit.ForAll(
                "PlayResult and Game J4 projections never emit non-finite numbers or NaN/Infinity strings",
                89_4004,
                GeneratePlayProjectionCase,
                tc => CheckPlayProjectionCase(tc, recorder, drawUi: false),
                SimplerPlayProjectionCases);
        }

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void PreviewScreensResults_TimingHistogramAndLabels_Property1000Runs()
        {
            var recorder = new UiTextRecorder();
            var chart = new PreviewChart(
                "Horizon", "Artist", "Mapper", "Expert", ShownRating.Rated(RatingKind.Rhythm, 6.4),
                175, 110, 500, 8.5, "EN", 1, null, Colour4.FromHex("#2E2A3A"), Colour4.FromHex("#E85D75"));

            ColourPickerPropertyKit.ForAll(
                "PreviewScreens.Results never throws IndexOutOfRangeException or renders NaN/Infinity text",
                89_4006,
                GeneratePlayProjectionCase,
                tc =>
                {
                    if (sharedCanvas == null)
                        return CheckPlayProjectionCase(tc, recorder, drawUi: false);
                    var result = new PlayResult(
                        PlayResult.GradeOf(tc.Accuracy, misses: 0), 9_100_000, tc.Accuracy, 420,
                        320, 60, 15, 4, 1, 0, "Rhythm Score", "29.40",
                        tc.HitErrors, tc.TimingRangeMs, tc.PerfectWindowMs, tc.GreatWindowMs,
                        "DT 1.5×", "Played 5m ago", HasReplay: true,
                        GoodWindowMs: tc.GoodWindowMs,
                        AlternateR7: tc.HasAlternateJ4 ? new PlayResultR7View("S", 8_900_000, tc.R7Accuracy, 300, 50, 10, 2, 0, 1) : null,
                        IsR7Selected: tc.IsR7Selected,
                        TimingStatusWords: tc.NullTimingStatus ? null : "Loading timing…",
                        StoredMeanErrorMs: tc.StoredMeanErrorMs,
                        StoredUnstableRate: tc.StoredUnstableRate);
                    UiPainter.Audit = recorder;
                    try
                    {
                        recorder.Begin();
                        sharedCanvas.DrawFrame(r => PreviewScreens.Results(r, sharedCanvas.Theme, chart, result, sharedCanvas.Images, 1920f, 1080f));
                        foreach (var drawnText in recorder.End())
                        {
                            if (ContainsNonFiniteToken(drawnText.Text))
                                return new PropertyFailure("non-finite Results UI text", $"drew '{drawnText.Text}'");
                        }
                        return null;
                    }
                    finally { UiPainter.Audit = null; }
                },
                SimplerPlayProjectionCases,
                cases: 250);
        }

        private PropertyFailure? CheckPlayProjectionCase(PlayProjectionCase tc, UiTextRecorder recorder, bool drawUi)
        {
            var canvas = drawUi ? sharedCanvas : null;
            var fixedNow = new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
            var chart = new PreviewChart(
                "Horizon", "Artist", "Mapper", "Expert", ShownRating.Rated(RatingKind.Rhythm, 6.4),
                175, 110, 500, 8.5, "EN", 1, null, Colour4.FromHex("#2E2A3A"), Colour4.FromHex("#E85D75"));
                    var altJ4 = tc.HasAlternateJ4
                        ? new PlayResultR7View("S", 8_900_000, tc.R7Accuracy, 300, 50, 10, 2, 0, 1)
                        : null;
                    var result = new PlayResult(
                        PlayResult.GradeOf(tc.Accuracy, misses: 0), 9_100_000, tc.Accuracy, 420,
                        320, 60, 15, 4, 1, 0,
                        "Rhythm Score", "29.40",
                        tc.HitErrors, tc.TimingRangeMs, tc.PerfectWindowMs, tc.GreatWindowMs,
                        "DT 1.5×", "Played 5m ago", HasReplay: true,
                        JudgeLabelWords: tc.JudgeLevel is int jl ? JudgeLevels.LabelOf(jl) : null,
                        GoodWindowMs: tc.GoodWindowMs,
                        AlternateR7: altJ4,
                        IsR7Selected: tc.IsR7Selected,
                        CanExport: true,
                        PrimaryActionLabel: PlayResult.PlayAction,
                        TimingStatusWords: tc.NullTimingStatus ? null : "Loading timing…",
                        ReplayPath: "Replays/2026-07/play.ortr",
                        StoredMeanErrorMs: tc.StoredMeanErrorMs,
                        StoredUnstableRate: tc.StoredUnstableRate);

                    if (!double.IsFinite(result.MeanError))
                        return new PropertyFailure("non-finite PlayResult.MeanError", $"MeanError={D(result.MeanError)}");
                    if (!double.IsFinite(result.UnstableRate))
                        return new PropertyFailure("non-finite PlayResult.UnstableRate", $"UnstableRate={D(result.UnstableRate)}");

                    var record = new PlayRecord
                    {
                        ReplayPath = "Replays/2026-07/play.ortr",
                        PlayedAtUtc = "2026-07-15T11:55:00Z",
                        Ruleset = (int)OrtrReplay.RulesetOpenRt,
                        Grade = "",
                        Score = 9_100_000,
                        Accuracy = tc.Accuracy,
                        MaxCombo = 420,
                        Marvelous = 320, Perfect = 60, Great = 15, Good = 4, Bad = 1, Miss = 0,
                        JudgeLevel = tc.JudgeLevel,
                        OdOverride = tc.OdOverride,
                        OverallDifficulty = 8.0,
                        RatePermille = double.IsFinite(tc.PlaybackRate) && tc.PlaybackRate > 0.0 && tc.PlaybackRate <= 1_000_000.0
                            ? OpenRT.Timing.InputTiming.RateToPermille(tc.PlaybackRate)
                            : tc.PlaybackRate < 0.0 ? -1000 : int.MaxValue,
                        Mods = tc.OdOverride != null ? "od-override=8.5" : "",
                        RhythmScore = tc.StoredMeanErrorMs,
                        Pp = tc.StoredUnstableRate,
                        MeanErrorMs = tc.StoredMeanErrorMs,
                        UnstableRate = tc.StoredUnstableRate,
                        R7Grade = tc.HasAlternateJ4 ? "S" : "",
                        R7Score = 8_900_000,
                        R7Accuracy = tc.R7Accuracy,
                        R7Marvelous = 300, R7Perfect = 50, R7Great = 10, R7Good = 2, R7Bad = 0, R7Miss = 1
                    };

                    var scoreRow = Game.ProjectScoreRow(record, tc.IsR7Selected, fixedNow);
                    var pastPlay = Game.BuildPastPlayResult(record, tc.IsR7Selected, canExport: true, fixedNow);
                    _ = Game.BuildAlternateR7(record);

                    if (ContainsNonFiniteToken(scoreRow.Mods) || ContainsNonFiniteToken(scoreRow.Grade) || ContainsNonFiniteToken(scoreRow.When))
                        return new PropertyFailure("non-finite ScoreRow text", $"row={scoreRow}");
                    // A play without a result at R7 shows no accuracy, which is not a number; every other shows a finite one.
                    if (tc.HasAlternateJ4 ? !double.IsFinite(scoreRow.Accuracy) : !double.IsNaN(scoreRow.Accuracy))
                        return new PropertyFailure("wrong ScoreRow.Accuracy", $"Accuracy={D(scoreRow.Accuracy)}");
                    if (ContainsNonFiniteToken(pastPlay.ModsLabel) || ContainsNonFiniteToken(pastPlay.RatingText) || ContainsNonFiniteToken(pastPlay.PlayedText))
                        return new PropertyFailure("non-finite BuildPastPlayResult text", $"Mods={pastPlay.ModsLabel}, Rating={pastPlay.RatingText}");
                    if (!double.IsFinite(pastPlay.TimingRangeMs) || !double.IsFinite(pastPlay.MeanError) || !double.IsFinite(pastPlay.UnstableRate))
                        return new PropertyFailure("non-finite BuildPastPlayResult numeric", $"Range={D(pastPlay.TimingRangeMs)}, Mean={D(pastPlay.MeanError)}, UR={D(pastPlay.UnstableRate)}");

                    if (canvas != null)
                    {
                        UiPainter.Audit = recorder;
                        try
                        {
                            recorder.Begin();
                            canvas.DrawFrame(r => PreviewScreens.Results(r, canvas.Theme, chart, result, canvas.Images, 1920f, 1080f));
                            foreach (var drawnText in recorder.End())
                            {
                                if (ContainsNonFiniteToken(drawnText.Text))
                                    return new PropertyFailure("non-finite Results UI text", $"drew '{drawnText.Text}'");
                            }

                            recorder.Begin();
                            var view = new SongSelectView(
                                LibraryState.Loaded, chart, chart, new[] { chart }, new[] { chart },
                                0, 0f, 0, 1, Array.Empty<string>(), Array.Empty<string>(),
                                "", "Search", "Title", new[] { scoreRow }, null, "Empty",
                                Array.Empty<string>(), null, Array.Empty<(string, string)>(), "1 difficulty",
                                ScoreState: ScoreListState.Ready, IsR7Scores: tc.IsR7Selected);
                            canvas.DrawFrame(r => PreviewScreens.SongSelect(r, canvas.Theme, view, canvas.Images, 1920f, 1080f));
                            foreach (var drawnText in recorder.End())
                            {
                                if (ContainsNonFiniteToken(drawnText.Text))
                                    return new PropertyFailure("non-finite SongSelect UI text", $"drew '{drawnText.Text}'");
                            }
                        }
                        finally
                        {
                            UiPainter.Audit = null;
                        }
                    }
                    return null;
        }

        private static double PickDouble(Random rng) => FuzzDoubles[rng.Next(FuzzDoubles.Length)];

        private static PlayProjectionCase GenerateBoundedHitsNonFiniteStoredCase(Random rng)
        {
            double[] boundedHits = { -45.0, -12.5, 0.0, 12.5, 45.0 };
            int errLen = rng.Next(2) == 0 ? 0 : rng.Next(1, 5);
            var errs = new double[errLen];
            for (int i = 0; i < errLen; i++) errs[i] = boundedHits[rng.Next(boundedHits.Length)];
            return new PlayProjectionCase(
                HitErrors: errs,
                StoredMeanErrorMs: rng.Next(3) == 0 ? null : PickDouble(rng),
                StoredUnstableRate: rng.Next(3) == 0 ? null : PickDouble(rng),
                Accuracy: 98.5,
                TimingRangeMs: 180.0,
                PerfectWindowMs: 45.0,
                GreatWindowMs: 90.0,
                GoodWindowMs: 135.0,
                HasAlternateJ4: rng.Next(2) == 1,
                R7Accuracy: 99.2,
                IsR7Selected: rng.Next(2) == 1,
                NullTimingStatus: rng.Next(2) == 1,
                PlaybackRate: rng.Next(2) == 0 ? 1.0 : 1.5,
                OdOverride: rng.Next(2) == 0 ? null : 8.5,
                JudgeLevel: rng.Next(2) == 0 ? null : 7);
        }

        private static PlayProjectionCase GeneratePlayProjectionCase(Random rng)
        {
            int errLen = rng.Next(4) == 0 ? 0 : rng.Next(1, 6);
            var errs = new double[errLen];
            for (int i = 0; i < errLen; i++) errs[i] = PickDouble(rng);
            return new PlayProjectionCase(
                HitErrors: errs,
                StoredMeanErrorMs: rng.Next(3) == 0 ? null : PickDouble(rng),
                StoredUnstableRate: rng.Next(3) == 0 ? null : PickDouble(rng),
                Accuracy: rng.Next(5) == 0 ? PickDouble(rng) : 98.5,
                TimingRangeMs: rng.Next(5) == 0 ? PickDouble(rng) : 180.0,
                PerfectWindowMs: rng.Next(6) == 0 ? PickDouble(rng) : 45.0,
                GreatWindowMs: rng.Next(6) == 0 ? PickDouble(rng) : 90.0,
                GoodWindowMs: rng.Next(6) == 0 ? PickDouble(rng) : 135.0,
                HasAlternateJ4: rng.Next(2) == 1,
                R7Accuracy: rng.Next(5) == 0 ? PickDouble(rng) : 99.2,
                IsR7Selected: rng.Next(2) == 1,
                NullTimingStatus: rng.Next(2) == 1,
                PlaybackRate: rng.Next(5) == 0 ? PickDouble(rng) : 1.5,
                OdOverride: rng.Next(3) == 0 ? null : PickDouble(rng),
                JudgeLevel: rng.Next(3) == 0 ? null : rng.Next(4, 10));
        }

        private static IEnumerable<PlayProjectionCase> SimplerPlayProjectionCases(PlayProjectionCase tc)
        {
            if (tc.HitErrors.Length > 1)
            {
                yield return tc with { HitErrors = Array.Empty<double>() };
                for (int i = 0; i < tc.HitErrors.Length; i++)
                    yield return tc with { HitErrors = tc.HitErrors.Where((_, idx) => idx != i).ToArray() };
            }
            else if (tc.HitErrors.Length == 1 && tc.HitErrors[0] != 0.0)
            {
                yield return tc with { HitErrors = Array.Empty<double>() };
                yield return tc with { HitErrors = new[] { 0.0 } };
            }
            if (tc.StoredMeanErrorMs != null) yield return tc with { StoredMeanErrorMs = null };
            if (tc.StoredUnstableRate != null) yield return tc with { StoredUnstableRate = null };
            if (tc.Accuracy != 98.5) yield return tc with { Accuracy = 98.5 };
            if (tc.TimingRangeMs != 180.0) yield return tc with { TimingRangeMs = 180.0 };
            if (tc.PerfectWindowMs != 45.0) yield return tc with { PerfectWindowMs = 45.0 };
            if (tc.GreatWindowMs != 90.0) yield return tc with { GreatWindowMs = 90.0 };
            if (tc.GoodWindowMs != 135.0) yield return tc with { GoodWindowMs = 135.0 };
            if (tc.HasAlternateJ4) yield return tc with { HasAlternateJ4 = false };
            if (tc.R7Accuracy != 99.2) yield return tc with { R7Accuracy = 99.2 };
            if (tc.IsR7Selected) yield return tc with { IsR7Selected = false };
            if (!tc.NullTimingStatus) yield return tc with { NullTimingStatus = true };
            if (tc.PlaybackRate != 1.0) yield return tc with { PlaybackRate = 1.0 };
            if (tc.OdOverride != null) yield return tc with { OdOverride = null };
            if (tc.JudgeLevel != null) yield return tc with { JudgeLevel = null };
        }
    }
}
