using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Storage;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Storage
{
    [TestFixture]
    public class LibraryStoreTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-library-store-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, ChartLibrary.ImportFolderName));
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        [Test]
        public void RoundTripPreservesFullChartIndexEntryFidelityAndDifficultyOrder()
        {
            string alphaPath = Path.GetFullPath(Path.Combine(root, "Beatmaps", "alpha-set.rtm"));
            string betaPath = Path.GetFullPath(Path.Combine(root, "Beatmaps", "beta-set.rtm"));
            ChartIndexEntry expectedAlpha = BuildRichEntry();
            var initialBeta = new ChartIndexEntry
            {
                Length = 4096L,
                WriteTicks = 638_700_000_000_000_000L,
                SetKey = "ms-beta",
                AudioEntryName = null,
                BackgroundEntryName = null,
                Meta = new BeatmapMeta
                {
                    MapsetId = "ms-beta",
                    SongName = "Minimal Drift",
                    ArtistName = "Studio Example",
                    Mapper = "Mapper Two",
                    Explicit = false,
                    HasCustomHitsounds = false,
                    Bpm = 140.0,
                    AudioFile = "minimal.mp3",
                    VideoFile = null
                },
                Difficulties =
                {
                    new DifficultySummary
                    {
                        EntryName = "normal.rtm.json",
                        DiffId = "beta-normal",
                        Name = "Normal",
                        OverallDifficulty = 5.0,
                        StarRating = 3.25,
                        NoteCount = 200,
                        TapCount = 200,
                        Length = TimeSpan.FromTicks(600_000_000L)
                    }
                }
            };

            using (var db = OpenRtDatabase.Open(root))
            {
                var store = new LibraryStore(db);
                Assert.That(store.Database, Is.SameAs(db));

                store.ApplyChanges(
                    new Dictionary<string, ChartIndexEntry>(StringComparer.Ordinal)
                    {
                        [alphaPath] = new ChartIndexEntry
                        {
                            Length = 100L,
                            WriteTicks = 200L,
                            SetKey = "stale-alpha",
                            Meta = new BeatmapMeta { SongName = "Stale Title" },
                            Difficulties =
                            {
                                new DifficultySummary { Name = "Obsolete", EntryName = "old.rtm.json" },
                                new DifficultySummary { Name = "Obsolete 2", EntryName = "old2.rtm.json" },
                                new DifficultySummary { Name = "Obsolete 3", EntryName = "old3.rtm.json" }
                            }
                        },
                        [betaPath] = initialBeta
                    },
                    Array.Empty<string>());

                store.ApplyChanges(
                    new Dictionary<string, ChartIndexEntry>(StringComparer.Ordinal)
                    {
                        [alphaPath] = expectedAlpha
                    },
                    new[] { betaPath });
            }

            using var reopened = OpenRtDatabase.Open(root);
            var reloadedStore = new LibraryStore(reopened);
            var entries = reloadedStore.LoadEntries();

            Assert.That(entries.Keys, Is.EqualTo(new[] { alphaPath }));
            AssertRichEntryEqual(entries[alphaPath], expectedAlpha);

            using var conn = reopened.CreateConnection();
            Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM map_sets;"), Is.EqualTo(1));
            Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM charts;"), Is.EqualTo(2));
        }

        private BeatmapSet SongFolder(string path)
        {
            var set = new BeatmapSet
            {
                FolderPath = path,
                SetKey = "song",
                SourceKind = 3,
                AudioFilePath = Path.Combine(path, "audio.ogg"),
                BackgroundFilePath = Path.Combine(path, "art", "bg.png"),
                AudioIsKeySound = true,
                Meta = new BeatmapMeta { SongName = "Song" }
            };
            set.Difficulties.Add(new BeatmapDifficulty
            {
                ParentSet = set,
                Name = "Hard",
                EntryName = "chart:0",
                ChartHash = new string('a', 64),
                FirstTicks = -1_234_567,
                RatingHash = new string('b', 32),
                BackgroundFilePath = set.BackgroundFilePath,
                IsLoaded = false
            });
            return set;
        }

        [Test]
        public void ASongFolderComesBackWithItsFilesAndAMissingSongHasNoConversion()
        {
            string song = Path.GetFullPath(Path.Combine(root, "external", "song"));
            string archive = Path.GetFullPath(Path.Combine(root, "Beatmaps", "a.rtm"));
            using var database = OpenRtDatabase.Open(root);
            var store = new LibraryStore(database);
            store.ApplyChanges(
                new Dictionary<string, ChartIndexEntry>(StringComparer.Ordinal)
                {
                    [song] = ChartIndexEntry.FromFolder(SongFolder(song)),
                    [archive] = new ChartIndexEntry { SetKey = "a", Length = 1, WriteTicks = 2 }
                },
                Array.Empty<string>());
            store.RecordConversion(archive, Path.Combine(root, "a.ortm"), 3, 4);

            var remembered = store.LoadEntries();
            var set = remembered[song].ToSet(song);
            var difficulty = set.Difficulties.Single();

            Assert.That(remembered[song].IsFolder, Is.True);
            Assert.That(remembered[archive].IsFolder, Is.False);
            Assert.That(set.FolderPath, Is.EqualTo(song));
            Assert.That(set.ArchivePath, Is.Null);
            Assert.That(set.AudioFilePath, Is.EqualTo(Path.Combine(song, "audio.ogg")));
            Assert.That(set.BackgroundFilePath, Is.EqualTo(Path.Combine(song, "art", "bg.png")));
            Assert.That(difficulty.BackgroundFilePath, Is.EqualTo(set.BackgroundFilePath));
            Assert.That(set.AudioIsKeySound, Is.True);
            Assert.That(difficulty.FirstTicks, Is.EqualTo(-1_234_567));
            Assert.That(difficulty.RatingHash, Is.EqualTo(new string('b', 32)));
            Assert.That(store.GetConversionStates().Keys, Is.EqualTo(new[] { archive }), "a song folder has nothing to convert");

            store.ApplyChanges(
                new Dictionary<string, ChartIndexEntry>(),
                Array.Empty<string>(),
                new Dictionary<string, StoredSongState> { [archive] = StoredSongState.Missing });

            Assert.That(store.GetConversionStates(), Is.Empty);
            Assert.That(store.LoadEntries()[archive].State, Is.EqualTo(StoredSongState.Missing));
        }

        [Test]
        public void LoadAllReusesUnchangedEntriesReparsesStatChangesAndKeepsDeletedArchivesAsMissing()
        {
            string beatmapsDir = Path.Combine(root, ChartLibrary.ImportFolderName);
            string alphaArchive = WriteArchive(beatmapsDir, "alpha.rtm", "alpha", "Alpha Original", difficultyCount: 1);
            string betaArchive = WriteArchive(beatmapsDir, "beta.rtm", "beta", "Beta Removable", difficultyCount: 1);
            (int Done, int Total) lastProgress = default;

            using var db = OpenRtDatabase.Open(root);
            var store = new LibraryStore(db);

            var initialSets = ChartLibrary.LoadAll(root, store, new SynchronousProgress(p => lastProgress = p));
            Assert.That(initialSets.Select(s => s.Meta.SongName), Is.EqualTo(new[] { "Alpha Original", "Beta Removable" }));
            Assert.That(lastProgress, Is.EqualTo((2, 2)));

            db.ExecuteWriteTransaction((conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE map_sets SET song_name = 'Alpha From Sqlite' WHERE source_path = $path;";
                cmd.Parameters.AddWithValue("$path", Path.GetFullPath(alphaArchive));
                cmd.ExecuteNonQuery();
            });

            var reusedSets = ChartLibrary.LoadAll(root, store);
            Assert.That(reusedSets.Select(s => s.Meta.SongName), Is.EqualTo(new[] { "Alpha From Sqlite", "Beta Removable" }));

            var previousWriteUtc = File.GetLastWriteTimeUtc(alphaArchive);
            WriteArchive(beatmapsDir, "alpha.rtm", "alpha", "Alpha Reparsed", difficultyCount: 2);
            File.SetLastWriteTimeUtc(alphaArchive, previousWriteUtc.AddMinutes(2));
            File.Delete(betaArchive);

            var updatedSets = ChartLibrary.LoadAll(root, store);
            Assert.That(updatedSets, Has.Count.EqualTo(1));
            Assert.That(updatedSets[0].Meta.SongName, Is.EqualTo("Alpha Reparsed"));
            Assert.That(updatedSets[0].Difficulties.Select(d => d.Name), Is.EqualTo(new[] { "Diff 0", "Diff 1" }));

            using var verifyConn = db.CreateConnection();
            Assert.That(ScalarLong(verifyConn, "SELECT COUNT(*) FROM map_sets;"), Is.EqualTo(2));
            Assert.That(ScalarLong(verifyConn, "SELECT COUNT(*) FROM charts;"), Is.EqualTo(3));
            var remembered = store.LoadEntries();
            Assert.That(remembered[Path.GetFullPath(alphaArchive)].State, Is.EqualTo(StoredSongState.Here));
            Assert.That(remembered[Path.GetFullPath(betaArchive)].State, Is.EqualTo(StoredSongState.Missing));
        }

        [Test]
        public void ColdLoadOf1800SetsAnd3500ChartsParsesNoChart() => ColdLoadALargeLibrary(holdToBudget: false);

        [Test]
        [Category(SpeedClaims.Category), Explicit(SpeedClaims.Reason)]
        public void ColdLoadBenchmarkLoads1800SetsAnd3500ChartsWithZeroParsesUnder150MsP95() => ColdLoadALargeLibrary(holdToBudget: true);

        private void ColdLoadALargeLibrary(bool holdToBudget)
        {
            const int targetSets = 1800;
            const int targetDifficulties = 3500;
            const int twoDifficultySets = targetDifficulties - targetSets;

            string benchRoot = Path.Combine(root, "cold-benchmark");
            string beatmapsDir = Path.Combine(benchRoot, ChartLibrary.ImportFolderName);
            Directory.CreateDirectory(beatmapsDir);

            byte[] poisonPayload = Encoding.ASCII.GetBytes("INVALID_RTM_POISON_PAYLOAD_BYTES");
            var upserts = new Dictionary<string, ChartIndexEntry>(targetSets, StringComparer.Ordinal);
            string firstArchivePath = "";

            for (int i = 0; i < targetSets; i++)
            {
                string archivePath = Path.GetFullPath(Path.Combine(beatmapsDir, $"set-{i:D4}.rtm"));
                if (i == 0) firstArchivePath = archivePath;

                File.WriteAllBytes(archivePath, poisonPayload);
                var info = new FileInfo(archivePath);
                int diffCount = i < twoDifficultySets ? 2 : 1;
                upserts[archivePath] = BuildBenchmarkEntry(i, info.Length, info.LastWriteTimeUtc.Ticks, diffCount);
            }

            // Poison bytes are not a valid ZIP archive, so any parse attempt returns null and drops the set.
            Assert.That(RtmParser.ReadArchive(firstArchivePath), Is.Null);

            using (var seedDb = OpenRtDatabase.Open(benchRoot))
            {
                new LibraryStore(seedDb).ApplyChanges(upserts, Array.Empty<string>());
            }

            for (int warm = 0; warm < 2; warm++)
            {
                using var warmDb = OpenRtDatabase.Open(benchRoot);
                var warmSets = ChartLibrary.LoadAll(benchRoot, new LibraryStore(warmDb));
                Assert.That(warmSets, Has.Count.EqualTo(targetSets));
                Assert.That(warmSets.Sum(s => s.Difficulties.Count), Is.EqualTo(targetDifficulties));
            }

            // One cold load shows that nothing is parsed; a percentile of the load time needs several.
            var elapsedMs = new double[holdToBudget ? 9 : 1];
            for (int run = 0; run < elapsedMs.Length; run++)
            {
                List<BeatmapSet> loadedSets;
                var sw = Stopwatch.StartNew();
                var coldDb = OpenRtDatabase.Open(benchRoot);
                try
                {
                    loadedSets = ChartLibrary.LoadAll(benchRoot, new LibraryStore(coldDb));
                    sw.Stop();
                }
                finally
                {
                    coldDb.Dispose();
                }

                elapsedMs[run] = sw.Elapsed.TotalMilliseconds;
                int parsedCount = targetSets - loadedSets.Count;
                Assert.That(parsedCount, Is.EqualTo(0));
                Assert.That(loadedSets, Has.Count.EqualTo(targetSets));
                Assert.That(loadedSets.Sum(s => s.Difficulties.Count), Is.EqualTo(targetDifficulties));
            }

            if (!holdToBudget) return;

            Array.Sort(elapsedMs);
            int p95Index = (int)Math.Ceiling(0.95 * elapsedMs.Length) - 1;
            double p95Ms = elapsedMs[p95Index];
            TestContext.Out.WriteLine($"[BENCH] ColdLoad 1800 sets / 3500 charts: p50={elapsedMs[4]:F2} ms, p95={p95Ms:F2} ms");
            Assert.That(
                p95Ms,
                Is.LessThanOrEqualTo(150.0),
                $"Cold-load p95 {p95Ms:F2} ms exceeded 150 ms gate (runs: {string.Join(", ", elapsedMs.Select(v => v.ToString("F2", CultureInfo.InvariantCulture)))} ms).");
        }

        [Test]
        public void NullTimingPointElementInSqliteJsonIsSkippedSafely()
        {
            string archivePath = Path.GetFullPath(Path.Combine(root, "Beatmaps", "null-tp.rtm"));
            using var db = OpenRtDatabase.Open(root);
            var store = new LibraryStore(db);
            store.ApplyChanges(
                new Dictionary<string, ChartIndexEntry>(StringComparer.Ordinal) { [archivePath] = BuildRichEntry() },
                Array.Empty<string>());

            db.ExecuteWriteTransaction((conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE map_sets SET timing_points_json = '[null,{\"o\":1000,\"b\":150.0}]' WHERE source_path = $path;";
                cmd.Parameters.AddWithValue("$path", archivePath);
                cmd.ExecuteNonQuery();
            });

            var loaded = store.LoadEntries();
            Assert.That(loaded.ContainsKey(archivePath), Is.True);
            Assert.That(loaded[archivePath].Meta.TimingPoints, Has.Count.EqualTo(1));
            Assert.That(loaded[archivePath].Meta.TimingPoints[0].Offset, Is.EqualTo(TimeSpan.FromTicks(1000)));
            Assert.That(loaded[archivePath].Meta.TimingPoints[0].Bpm, Is.EqualTo(150.0));
        }

        [Test]
        public void ChartsBlobHashesRoundTripWithoutRowidAndRejectInvalidHex()
        {
            string sourcePath = Path.GetFullPath(Path.Combine(root, "Beatmaps", "blob-hashes.ortm"));
            const string chartHex = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
            const string ratingHex = "fedcba9876543210fedcba9876543210";
            const string sourceShaHex = "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789";
            const string bmsMd5Hex = "00112233445566778899aabbccddeeff";

            var entry = new ChartIndexEntry
            {
                Length = 512,
                WriteTicks = 123456,
                SetKey = "blob-set",
                ReaderSpec = ChartReading.ReaderFor(ChartReading.FormatBms),
                Meta = new BeatmapMeta { SongName = "Blob Track", ArtistName = "Synth" },
                Difficulties =
                {
                    new DifficultySummary
                    {
                        Name = "Identified",
                        ChartHash = chartHex.ToUpperInvariant(),
                        RatingHash = ratingHex,
                        SourceFileSha256 = sourceShaHex,
                        BmsMd5 = bmsMd5Hex,
                        OverallDifficulty = 7.0
                    },
                    new DifficultySummary
                    {
                        Name = "EmptyHashes",
                        ChartHash = "",
                        RatingHash = "",
                        SourceFileSha256 = "",
                        BmsMd5 = "",
                        OverallDifficulty = 5.0
                    }
                }
            };

            using var db = OpenRtDatabase.Open(root);
            var store = new LibraryStore(db);
            store.ApplyChanges(new Dictionary<string, ChartIndexEntry> { [sourcePath] = entry }, Array.Empty<string>());

            var loaded = store.LoadEntries()[sourcePath];
            Assert.That(loaded.Difficulties, Has.Count.EqualTo(2));
            Assert.That(loaded.Difficulties[0].ChartHash, Is.EqualTo(chartHex));
            Assert.That(loaded.Difficulties[0].RatingHash, Is.EqualTo(ratingHex));
            Assert.That(loaded.Difficulties[0].SourceFileSha256, Is.EqualTo(sourceShaHex));
            Assert.That(loaded.Difficulties[0].BmsMd5, Is.EqualTo(bmsMd5Hex));
            Assert.That(loaded.Difficulties[0].ReadingVersion, Is.EqualTo(ChartReading.Version));
            Assert.That(loaded.Difficulties[1].ChartHash, Is.EqualTo(""));
            Assert.That(loaded.Difficulties[1].RatingHash, Is.EqualTo(""));
            Assert.That(loaded.Difficulties[1].SourceFileSha256, Is.EqualTo(""));
            Assert.That(loaded.Difficulties[1].BmsMd5, Is.EqualTo(""));

            using var conn = db.CreateConnection();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT typeof(chart_hash), length(chart_hash), typeof(rating_hash), length(rating_hash), typeof(source_file_sha256), length(source_file_sha256), typeof(bms_md5), length(bms_md5) FROM charts ORDER BY sort_order;";
                using var r = cmd.ExecuteReader();
                Assert.That(r.Read(), Is.True);
                Assert.That((r.GetString(0), r.GetInt64(1), r.GetString(2), r.GetInt64(3), r.GetString(4), r.GetInt64(5), r.GetString(6), r.GetInt64(7)),
                    Is.EqualTo(("blob", 32L, "blob", 16L, "blob", 32L, "blob", 16L)));
                Assert.That(r.Read(), Is.True);
                Assert.That((r.GetString(0), r.GetInt64(1), r.GetString(2), r.GetInt64(3), r.GetString(4), r.GetInt64(5), r.GetString(6), r.GetInt64(7)),
                    Is.EqualTo(("blob", 0L, "blob", 0L, "blob", 0L, "blob", 0L)));
            }

            // Lookup by BLOB chart_hash uses idx_charts_hash.
            using (var lookup = conn.CreateCommand())
            {
                lookup.CommandText = "SELECT name FROM charts WHERE chart_hash = $h;";
                lookup.Parameters.Add("$h", SqliteType.Blob).Value = Convert.FromHexString(chartHex);
                Assert.That(lookup.ExecuteScalar(), Is.EqualTo("Identified"));
            }

            // WITHOUT ROWID table has no rowid column.
            Assert.That(() => ScalarLong(conn, "SELECT rowid FROM charts LIMIT 1;"), Throws.TypeOf<SqliteException>());

            // Invalid hex is refused cleanly.
            var badEntry = new ChartIndexEntry
            {
                Length = 1,
                WriteTicks = 1,
                SetKey = "bad",
                Difficulties = { new DifficultySummary { Name = "Bad", ChartHash = "not-valid-hex!" } }
            };
            Assert.That(() => store.ApplyChanges(new Dictionary<string, ChartIndexEntry> { [sourcePath + ".bad"] = badEntry }, Array.Empty<string>()),
                Throws.ArgumentException.With.Message.Contains("ERR_LIBRARY_STORE_INVALID_HEX"));
        }

        [Test]
        public void ChartReadersRegistrationIsIdempotentAndWriteFreeWhenPresent()
        {
            using var db = OpenRtDatabase.Open(root);
            var store = new LibraryStore(db);
            var bms0 = new ChartReaderSpec(ChartReading.FormatBms, ChartReading.Version, 0);
            var bms1 = new ChartReaderSpec(ChartReading.FormatBms, ChartReading.Version, 1);
            var osu0 = new ChartReaderSpec(ChartReading.FormatOsu, ChartReading.Version, 0);

            Assert.That(store.TryGetReaderKey(bms0), Is.Null);
            long kBms0 = store.EnsureChartReader(bms0);
            long kBms1 = store.EnsureChartReader(bms1);
            long kOsu0 = store.EnsureChartReader(osu0);
            Assert.That(new[] { kBms0, kBms1, kOsu0 }, Is.Unique);

            using var watcher = db.CreateConnection();
            long before = ScalarLong(watcher, "PRAGMA data_version;");
            Assert.That(store.EnsureChartReader(bms0), Is.EqualTo(kBms0));
            Assert.That(store.TryGetReaderKey(bms1), Is.EqualTo(kBms1));
            Assert.That(store.LoadReaderKeys()[osu0], Is.EqualTo(kOsu0));
            Assert.That(ScalarLong(watcher, "PRAGMA data_version;"), Is.EqualTo(before), "existing reader triggers no write");
        }

        [Test]
        public void ProfileSummaryResolvesPlayTitleFromBlobChartHash()
        {
            const string chartHex = "11223344556677889900aabbccddeeff11223344556677889900aabbccddeeff";
            string sourcePath = Path.GetFullPath(Path.Combine(root, "Beatmaps", "profile-join.ortm"));

            using var db = OpenRtDatabase.Open(root);
            var libStore = new LibraryStore(db);
            libStore.ApplyChanges(new Dictionary<string, ChartIndexEntry>
            {
                [sourcePath] = new ChartIndexEntry
                {
                    Length = 100,
                    WriteTicks = 200,
                    SetKey = "profile-join",
                    Meta = new BeatmapMeta { SongName = "Binary Title" },
                    Difficulties = { new DifficultySummary { Name = "Insane", ChartHash = chartHex, OverallDifficulty = 7.0 } }
                }
            }, Array.Empty<string>());

            var playStore = new PlayStore(db);
            playStore.UpsertAsync(new PlayRecord
            {
                ReplayPath = "Replays/2026-12/join-test.ortr",
                ChartHash = chartHex,
                ChartName = "",
                PlayedAtUtc = "2026-12-29T00:00:00Z",
                Ruleset = (int)OrtrReplay.RulesetRhythmJudgeTyping,
                RulesVersion = "2026-12-31",
                Score = 950_000,
                Accuracy = 98.5,
                AccuracyE5 = 9_850_000,
                MaxCombo = 200,
                Grade = "S",
                R7Score = 950_000,
                R7Accuracy = 98.5,
                R7AccuracyE5 = 9_850_000,
                R7Grade = "S",
                RhythmScore = 15.0,
                OverallDifficulty = 7.0,
                Mode = GameMode.Typing,
                KeyCount = FormatKeys.KeyCount
            }).GetAwaiter().GetResult();

            var service = new ProfileSummaryService(playStore);
            var summary = service.GetModeSummary(KeymodeKey.Typing);
            Assert.That(summary.TopPlays, Has.Count.EqualTo(1));
            Assert.That(summary.TopPlays[0].ChartTitle, Is.EqualTo("Binary Title [Insane]"));
        }

        private static ChartIndexEntry BuildRichEntry()
        {
            double exactThird = 1.0 / 3.0;
            double irrationalLike = Math.PI * 0.125;
            return new ChartIndexEntry
            {
                Length = 987_654_321L,
                WriteTicks = 638_765_432_109_876_543L,
                SetKey = "ms-fidelity-alpha",
                AudioEntryName = "audio/chromatic.ogg",
                BackgroundEntryName = "art/stage-primary.png",
                Meta = new BeatmapMeta
                {
                    MapsetId = "ms-fidelity-alpha",
                    SongName = "Chromatic Velocity",
                    ArtistName = "Synth Ensemble",
                    Mapper = "Charter Alpha",
                    Description = "Polyrhythmic endurance study",
                    Tags = "electronic technical polyrhythm",
                    Language = "Instrumental",
                    Explicit = true,
                    Bpm = 178.25,
                    Offset = TimeSpan.FromTicks(12_345L),
                    PreviewTime = TimeSpan.FromTicks(456_789_123L),
                    AudioFile = "chromatic.ogg",
                    VideoFile = "intro.mp4",
                    HasCustomHitsounds = true,
                    BackgroundFiles = new List<string> { "stage-primary.png", "stage-hyper.webp" },
                    TimingPoints = new List<TimingPoint>
                    {
                        new()
                        {
                            Offset = TimeSpan.FromTicks(12_345_678L),
                            TimeSeconds = 1.25,
                            Time = TimeSpan.FromTicks(12_345_678L),
                            Bpm = 178.25,
                            TimeSignature = new[] { 7, 8 }
                        },
                        new()
                        {
                            Offset = null,
                            TimeSeconds = exactThird,
                            Time = ChartTime.FromSeconds(exactThird),
                            Bpm = 222.5,
                            TimeSignature = new[] { 5, 4 }
                        },
                        new()
                        {
                            Offset = TimeSpan.FromTicks(-25_007L),
                            TimeSeconds = irrationalLike,
                            Time = TimeSpan.FromTicks(-25_007L),
                            Bpm = 95.125,
                            TimeSignature = new[] { 3, 4 }
                        }
                    }
                },
                Difficulties = new List<DifficultySummary>
                {
                    new()
                    {
                        EntryName = "charts/01-zenith.rtm.json",
                        DiffId = "diff-zenith-01",
                        Name = "Zenith",
                        ChartHash = new string('a', 64),
                        RatingHash = new string('b', 32),
                        SourceFileSha256 = new string('c', 64),
                        BmsMd5 = new string('d', 32),
                        OverallDifficulty = 8.75,
                        StarRating = 6.42,
                        BgFile = "stage-hyper.webp",
                        BackgroundEntryName = "art/stage-hyper.webp",
                        NumberRowEnabled = true,
                        SpacebarEnabled = false,
                        CustomKeysEnabled = true,
                        NoteCount = 1420,
                        TapCount = 1100,
                        HoldCount = 240,
                        CatchCount = 80,
                        TypingSectionCount = 6,
                        Length = TimeSpan.FromTicks(1_845_678_901L)
                    },
                    new()
                    {
                        EntryName = "charts/02-apex.rtm.json",
                        DiffId = "diff-apex-02",
                        Name = "Apex",
                        OverallDifficulty = 6.25,
                        StarRating = 4.125,
                        BgFile = null,
                        BackgroundEntryName = null,
                        NumberRowEnabled = false,
                        SpacebarEnabled = true,
                        CustomKeysEnabled = false,
                        NoteCount = 815,
                        TapCount = 700,
                        HoldCount = 90,
                        CatchCount = 25,
                        TypingSectionCount = 0,
                        Length = TimeSpan.FromTicks(912_345_678L)
                    }
                }
            };
        }

        private static void AssertRichEntryEqual(ChartIndexEntry actual, ChartIndexEntry expected)
        {
            Assert.That(actual.Length, Is.EqualTo(expected.Length));
            Assert.That(actual.WriteTicks, Is.EqualTo(expected.WriteTicks));
            Assert.That(actual.SetKey, Is.EqualTo(expected.SetKey));
            Assert.That(actual.AudioEntryName, Is.EqualTo(expected.AudioEntryName));
            Assert.That(actual.BackgroundEntryName, Is.EqualTo(expected.BackgroundEntryName));

            Assert.That(actual.Meta.MapsetId, Is.EqualTo(expected.Meta.MapsetId));
            Assert.That(actual.Meta.SongName, Is.EqualTo(expected.Meta.SongName));
            Assert.That(actual.Meta.ArtistName, Is.EqualTo(expected.Meta.ArtistName));
            Assert.That(actual.Meta.Mapper, Is.EqualTo(expected.Meta.Mapper));
            Assert.That(actual.Meta.Description, Is.EqualTo(expected.Meta.Description));
            Assert.That(actual.Meta.Tags, Is.EqualTo(expected.Meta.Tags));
            Assert.That(actual.Meta.Language, Is.EqualTo(expected.Meta.Language));
            Assert.That(actual.Meta.Explicit, Is.EqualTo(expected.Meta.Explicit));
            Assert.That(actual.Meta.Bpm, Is.EqualTo(expected.Meta.Bpm));
            Assert.That(actual.Meta.Offset.Ticks, Is.EqualTo(expected.Meta.Offset.Ticks));
            Assert.That(actual.Meta.PreviewTime.Ticks, Is.EqualTo(expected.Meta.PreviewTime.Ticks));
            Assert.That(actual.Meta.AudioFile, Is.EqualTo(expected.Meta.AudioFile));
            Assert.That(actual.Meta.VideoFile, Is.EqualTo(expected.Meta.VideoFile));
            Assert.That(actual.Meta.HasCustomHitsounds, Is.EqualTo(expected.Meta.HasCustomHitsounds));
            Assert.That(actual.Meta.BackgroundFiles, Is.EqualTo(expected.Meta.BackgroundFiles));

            Assert.That(actual.Meta.TimingPoints, Has.Count.EqualTo(expected.Meta.TimingPoints.Count));
            for (int i = 0; i < expected.Meta.TimingPoints.Count; i++)
            {
                TimingPoint actualTp = actual.Meta.TimingPoints[i];
                TimingPoint expectedTp = expected.Meta.TimingPoints[i];
                Assert.That(actualTp.Offset?.Ticks, Is.EqualTo(expectedTp.Offset?.Ticks));
                Assert.That(actualTp.TimeSeconds, Is.EqualTo(expectedTp.TimeSeconds));
                if (expectedTp.TimeSeconds.HasValue)
                {
                    Assert.That(
                        BitConverter.DoubleToInt64Bits(actualTp.TimeSeconds!.Value),
                        Is.EqualTo(BitConverter.DoubleToInt64Bits(expectedTp.TimeSeconds.Value)));
                }
                Assert.That(actualTp.Time.Ticks, Is.EqualTo(expectedTp.Time.Ticks));
                Assert.That(actualTp.Bpm, Is.EqualTo(expectedTp.Bpm));
                Assert.That(actualTp.TimeSignature, Is.EqualTo(expectedTp.TimeSignature));
            }

            Assert.That(actual.Difficulties, Has.Count.EqualTo(expected.Difficulties.Count));
            for (int i = 0; i < expected.Difficulties.Count; i++)
            {
                DifficultySummary actualDiff = actual.Difficulties[i];
                DifficultySummary expectedDiff = expected.Difficulties[i];
                Assert.That(actualDiff.EntryName, Is.EqualTo(expectedDiff.EntryName));
                Assert.That(actualDiff.DiffId, Is.EqualTo(expectedDiff.DiffId));
                Assert.That(actualDiff.Name, Is.EqualTo(expectedDiff.Name));
                Assert.That(actualDiff.ChartHash, Is.EqualTo(expectedDiff.ChartHash));
                Assert.That(actualDiff.RatingHash, Is.EqualTo(expectedDiff.RatingHash));
                Assert.That(actualDiff.SourceFileSha256, Is.EqualTo(expectedDiff.SourceFileSha256));
                Assert.That(actualDiff.BmsMd5, Is.EqualTo(expectedDiff.BmsMd5));
                Assert.That(actualDiff.OverallDifficulty, Is.EqualTo(expectedDiff.OverallDifficulty));
                Assert.That(actualDiff.StarRating, Is.EqualTo(expectedDiff.StarRating));
                Assert.That(actualDiff.BgFile, Is.EqualTo(expectedDiff.BgFile));
                Assert.That(actualDiff.BackgroundEntryName, Is.EqualTo(expectedDiff.BackgroundEntryName));
                Assert.That(actualDiff.NumberRowEnabled, Is.EqualTo(expectedDiff.NumberRowEnabled));
                Assert.That(actualDiff.SpacebarEnabled, Is.EqualTo(expectedDiff.SpacebarEnabled));
                Assert.That(actualDiff.CustomKeysEnabled, Is.EqualTo(expectedDiff.CustomKeysEnabled));
                Assert.That(actualDiff.NoteCount, Is.EqualTo(expectedDiff.NoteCount));
                Assert.That(actualDiff.TapCount, Is.EqualTo(expectedDiff.TapCount));
                Assert.That(actualDiff.HoldCount, Is.EqualTo(expectedDiff.HoldCount));
                Assert.That(actualDiff.CatchCount, Is.EqualTo(expectedDiff.CatchCount));
                Assert.That(actualDiff.TypingSectionCount, Is.EqualTo(expectedDiff.TypingSectionCount));
                Assert.That(actualDiff.Length.Ticks, Is.EqualTo(expectedDiff.Length.Ticks));
            }
        }

        private static ChartIndexEntry BuildBenchmarkEntry(int index, long length, long writeTicks, int diffCount)
        {
            string setKey = $"bench-set-{index:D4}";
            var entry = new ChartIndexEntry
            {
                Length = length,
                WriteTicks = writeTicks,
                SetKey = setKey,
                ReaderSpec = ChartReading.ReaderFor(ChartReading.FormatRtm),
                AudioEntryName = "audio.mp3",
                BackgroundEntryName = "bg.jpg",
                Meta = new BeatmapMeta
                {
                    MapsetId = setKey,
                    SongName = $"Benchmark Track {index:D4}",
                    ArtistName = $"Artist {index % 64:D2}",
                    Mapper = $"Mapper {index % 32:D2}",
                    Bpm = 120.0 + (index % 80),
                    AudioFile = "audio.mp3",
                    BackgroundFiles = new List<string> { "bg.jpg" },
                    TimingPoints = new List<TimingPoint>
                    {
                        new() { TimeSeconds = 0.0, Time = TimeSpan.Zero, Bpm = 120.0 + (index % 80), TimeSignature = new[] { 4, 4 } }
                    }
                }
            };

            for (int d = 0; d < diffCount; d++)
            {
                entry.Difficulties.Add(new DifficultySummary
                {
                    EntryName = $"diff-{d}.rtm.json",
                    DiffId = $"{setKey}-d{d}",
                    Name = d == 0 ? "Normal" : "Hard",
                    OverallDifficulty = 5.0 + d * 2.0,
                    StarRating = 3.0 + d * 1.5,
                    NoteCount = 300 + d * 150,
                    TapCount = 260 + d * 120,
                    HoldCount = 30 + d * 20,
                    CatchCount = 10 + d * 10,
                    TypingSectionCount = d,
                    Length = TimeSpan.FromSeconds(90 + d * 15),
                    ReadingVersion = ChartReading.Version
                });
            }

            return entry;
        }

        private static string WriteArchive(string folder, string fileName, string mapsetId, string title, int difficultyCount)
        {
            string path = Path.Combine(folder, fileName);
            Directory.CreateDirectory(folder);

            var diffRefs = new List<string>(difficultyCount);
            for (int i = 0; i < difficultyCount; i++)
                diffRefs.Add($"{{ \"diffId\": \"{mapsetId}-d{i}\", \"name\": \"Diff {i}\", \"filename\": \"diff-{i}.rtm.json\" }}");

            string meta = $$"""
                {
                  "mapsetId": "{{mapsetId}}",
                  "songName": "{{title}}",
                  "artistName": "Synthetic Artist",
                  "mapper": "Synthetic Mapper",
                  "audioFile": "audio.mp3",
                  "backgroundFiles": ["bg.jpg"],
                  "timingPoints": [{ "time": 0.5, "bpm": 120 }],
                  "difficulties": [{{string.Join(", ", diffRefs)}}]
                }
                """;

            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                WriteEntry(zip, "meta.json", meta);
                for (int i = 0; i < difficultyCount; i++)
                {
                    string diffJson = $$"""
                        {
                          "diffId": "{{mapsetId}}-d{{i}}",
                          "name": "Diff {{i}}",
                          "overallDifficulty": {{(5 + i).ToString(CultureInfo.InvariantCulture)}},
                          "starRating": {{(3.5 + i).ToString(CultureInfo.InvariantCulture)}},
                          "notes": [
                            { "key": "a", "time": 1000, "type": "tap" },
                            { "key": "s", "startTime": 2000, "endTime": 2600, "type": "hold" }
                          ],
                          "typingSections": [
                            { "text": "hello", "startTime": 3000, "endTime": 3800 }
                          ]
                        }
                        """;
                    WriteEntry(zip, $"diff-{i}.rtm.json", diffJson);
                }
                WriteEntry(zip, "audio.mp3", "synthetic audio");
                WriteEntry(zip, "bg.jpg", "synthetic image");
            }
            return path;
        }

        private static void WriteEntry(ZipArchive zip, string name, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(content);
        }

        private static long ScalarLong(SqliteConnection connection, string sql)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        private sealed class SynchronousProgress : IProgress<(int Done, int Total)>
        {
            private readonly Action<(int Done, int Total)> report;
            public SynchronousProgress(Action<(int Done, int Total)> report) => this.report = report;
            public void Report((int Done, int Total) value) => report(value);
        }
    }
}
