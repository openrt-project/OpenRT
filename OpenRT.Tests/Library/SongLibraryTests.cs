using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Library;
using OpenRT.Storage;
using OpenRT.Tests.Storage;

namespace OpenRT.Tests.Library
{
    [TestFixture]
    public class SongLibraryTests
    {
        private TestLibraryFolder folder = null!;

        [SetUp]
        public void SetUp() => folder = new TestLibraryFolder();

        [TearDown]
        public void TearDown() => folder.Dispose();

        private static string[] Described(IEnumerable<BeatmapSet> sets) => sets.Select(TestLibraryFolder.Describe).ToArray();

        private static string[] Titles(IEnumerable<BeatmapSet> sets) => sets.Select(s => s.Meta.SongName).ToArray();

        [Test]
        public void EveryKindOfSongIsListedFromTheDatabaseAsFromItsFiles()
        {
            folder.OneOfEveryKind();

            var read = folder.Load(out var first);
            var remembered = folder.Load(out var second);

            Assert.That(Titles(read), Is.EqualTo(new[] { "Mania", "Measures", "Packed", "Typed", "Unpacked", "Zipped" }));
            Assert.That(first, Has.Count.EqualTo(6));
            Assert.That(second, Is.Empty, "nothing changed, so nothing is read");
            Assert.That(Described(remembered), Is.EqualTo(Described(read)));

            var fromFiles = new ExternalFolderChartSource(folder.External).ScanSets()
                .Concat(new[] { "typed.rtm", "packed.ortm", "zipped.osz" }.Select(name => RtmParser.ReadArchive(Path.Combine(folder.Beatmaps, name))!));
            foreach (var direct in fromFiles)
            {
                var listed = remembered.Single(s => s.Meta.SongName == direct.Meta.SongName);
                Assert.That(listed.SetKey, Is.EqualTo(direct.SetKey), "likes find the song");
                Assert.That(listed.Difficulties.Select(d => (d.ChartHash, d.FirstTicks, d.RatingHash)),
                    Is.EqualTo(direct.Difficulties.Select(d => (d.ChartHash, d.FirstTicks, d.RatingHash))), "scores find the chart");
            }
        }

        [Test]
        public void EveryDifficultyListedFromTheDatabaseLoadsItsNotes()
        {
            folder.OneOfEveryKind();
            folder.Load(out _);

            var sets = folder.Load(out _);

            foreach (var difficulty in sets.SelectMany(s => s.Difficulties))
            {
                int listed = difficulty.NoteCount;
                string hash = difficulty.ChartHash;
                Assert.That(RtmParser.LoadDifficulty(difficulty), Is.True, difficulty.ParentSet!.Meta.SongName);
                Assert.That(difficulty.Notes, Has.Count.EqualTo(listed).And.Not.Empty);
                Assert.That(difficulty.ChartHash, Is.EqualTo(hash));
            }
        }

        [Test]
        public void ASecondScanWithoutChangesWritesNothing()
        {
            folder.OneOfEveryKind();
            File.WriteAllText(Path.Combine(folder.Beatmaps, "broken.rtm"), "not a zip");
            folder.Rtm("gone", "Gone");
            folder.Rtm("copy-a", "Twice", mapsetId: "twice");
            folder.Rtm("copy-b", "Twice", mapsetId: "twice");
            folder.Load(out _);
            File.Delete(Path.Combine(folder.Beatmaps, "gone.rtm"));
            folder.Load(out _);

            using var database = OpenRtDatabase.Open(folder.Root);
            using var watcher = database.CreateConnection();
            long Version()
            {
                using var command = watcher.CreateCommand();
                command.CommandText = "PRAGMA data_version;";
                return (long)command.ExecuteScalar()!;
            }
            long before = Version();
            var read = new List<string>();
            using var library = new SongLibrary(folder.Root, new LibraryStore(database)) { Reading = read.Add };
            var sets = library.Load();

            Assert.That(sets, Has.Count.EqualTo(7));
            Assert.That(read, Is.Empty, "the broken archive is not tried again either");
            Assert.That(Version(), Is.EqualTo(before), "no other connection saw a commit");
        }

        [Test]
        public void AMissingSongKeepsWhatIsKnownAndComesBackUnread()
        {
            folder.OneOfEveryKind();
            var sets = folder.Load(out _);
            using (var database = OpenRtDatabase.Open(folder.Root))
            {
                var music = new MusicStore(database);
                foreach (var set in sets) music.TrySetLiked(SongRef.Of(set), true, DateTime.UtcNow);
            }
            long charts = folder.Query<long>("SELECT COUNT(*) FROM charts");

            string away = Path.Combine(folder.Root, "away");
            Directory.Move(folder.External, away);
            File.Move(Path.Combine(folder.Beatmaps, "typed.rtm"), Path.Combine(folder.Root, "typed.rtm"));

            Assert.That(Titles(folder.Load(out _)), Is.EqualTo(new[] { "Packed", "Unpacked", "Zipped" }));
            Assert.That(folder.Query<long>("SELECT COUNT(*) FROM map_sets WHERE state = 1"), Is.EqualTo(3));
            Assert.That(folder.Query<long>("SELECT COUNT(*) FROM charts"), Is.EqualTo(charts));
            Assert.That(folder.Query<long>("SELECT COUNT(*) FROM song_state WHERE liked_at_utc IS NOT NULL"), Is.EqualTo(6));

            Directory.Move(away, folder.External);
            File.Move(Path.Combine(folder.Root, "typed.rtm"), Path.Combine(folder.Beatmaps, "typed.rtm"));
            var back = folder.Load(out var read);

            Assert.That(Described(back), Is.EqualTo(Described(sets)));
            Assert.That(read, Is.Empty);
            Assert.That(folder.Query<long>("SELECT COUNT(*) FROM map_sets WHERE state != 0"), Is.Zero);
        }

        [Test]
        public void AnUnreadableSongIsRememberedUntilItOrItsFormatReaderChanges()
        {
            string broken = Path.Combine(folder.Beatmaps, "broken.rtm");
            File.WriteAllText(broken, "not a zip");
            string bare = Path.Combine(folder.External, "bare");
            Directory.CreateDirectory(bare);
            File.WriteAllText(Path.Combine(bare, "chart.osu"), "not a chart");

            static ChartReaderSpec Bump(string bumpedFormat, int delta, string format)
            {
                var spec = ChartReading.ReaderFor(format);
                return format == bumpedFormat ? spec with { Revision = spec.Revision + delta } : spec;
            }

            Assert.That(folder.Load(out var first), Is.Empty);
            Assert.That(first, Has.Count.EqualTo(2));
            folder.Load(out var second);
            Assert.That(second, Is.Empty);

            folder.Load(out var rtmUpdated, format => Bump(ChartReading.FormatRtm, 1, format));
            Assert.That(rtmUpdated, Is.EqualTo(new[] { broken }), "bumping rtm retries only broken.rtm");

            folder.Load(out var osuUpdated, format => Bump(ChartReading.FormatOsu, 1, format));
            Assert.That(osuUpdated, Is.EquivalentTo(new[] { broken, bare }), "rtm reverted to its current revision and osu advanced by 1");

            folder.Rtm("broken", "Mended");
            Assert.That(Titles(folder.Load(out var mended, format => Bump(ChartReading.FormatOsu, 1, format))), Is.EqualTo(new[] { "Mended" }));
            Assert.That(mended, Is.EqualTo(new[] { broken }));

            File.Delete(Path.Combine(bare, "chart.osu"));
            folder.Load(out _, format => Bump(ChartReading.FormatOsu, 1, format));
            Assert.That(folder.Query<long>("SELECT COUNT(*) FROM map_sets"), Is.EqualTo(1), "nothing is kept of an unreadable song that is gone");
        }

        [Test]
        public void ASongThatRunsOutOfMemoryIsLeftOutForNowAndTheOthersAreListed()
        {
            string large = folder.Rtm("large", "Large");
            folder.Rtm("small", "Small");
            int reads = 0;
            using (var database = OpenRtDatabase.Open(folder.Root))
            {
                using var library = new SongLibrary(folder.Root, new LibraryStore(database))
                {
                    ReadDone = path =>
                    {
                        if (path != large) return;
                        reads++;
                        throw new OutOfMemoryException();
                    }
                };

                Assert.That(Titles(library.Load()), Is.EqualTo(new[] { "Small" }));
            }

            Assert.That(reads, Is.EqualTo(1), "read again it would take as much");
            Assert.That(folder.Query<long>("SELECT COUNT(*) FROM map_sets"), Is.EqualTo(1), "another program can have taken the memory");
            Assert.That(Titles(folder.Load(out _)), Is.EqualTo(new[] { "Large", "Small" }));
        }

        [Test]
        public void RunningOutOfMemoryAroundASongDoesNotEndTheScan()
        {
            string large = folder.Rtm("large", "Large");
            folder.Rtm("small", "Small");
            using var database = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database))
            {
                Reading = path => { if (path == large) throw new OutOfMemoryException(); }
            };

            Assert.That(Titles(library.Load()), Is.EqualTo(new[] { "Small" }));
        }

        [Test]
        public void ASongAnotherProgramHoldsIsTriedAgainAtTheNextScan()
        {
            string held = folder.Rtm("held", "Held");
            using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.That(folder.Load(out _), Is.Empty);
                Assert.That(folder.Query<long>("SELECT COUNT(*) FROM map_sets"), Is.Zero);
            }

            Assert.That(Titles(folder.Load(out var read)), Is.EqualTo(new[] { "Held" }));
            Assert.That(read, Is.EqualTo(new[] { held }));
        }

        // Loads while another program holds a file and lets it go right after the first attempt to read the song.
        private List<BeatmapSet> LoadWhileHeldOnce(string file)
        {
            var held = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            using var database = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database)) { ReadDone = _ => held.Dispose() };
            return library.Load();
        }

        [Test]
        public void ASongLetGoBetweenTheReadAndTheCheckIsNotTakenForUnreadable()
        {
            string song = folder.Rtm("held", "Held");

            Assert.That(Titles(LoadWhileHeldOnce(song)), Is.EqualTo(new[] { "Held" }));

            Assert.That(folder.Query<long>("SELECT COUNT(*) FROM map_sets WHERE state = 2"), Is.Zero);
            Assert.That(Titles(folder.Load(out _)), Is.EqualTo(new[] { "Held" }));
        }

        [Test]
        public void ASongFolderReadWithoutAHeldChartIsReadAgain()
        {
            string song = folder.OsuFolder("mania", "Mania");

            Assert.That(LoadWhileHeldOnce(Path.Combine(song, "Insane.osu")).Single().Difficulties, Has.Count.EqualTo(1));

            Assert.That(folder.Load(out var read).Single().Difficulties, Has.Count.EqualTo(2));
            Assert.That(read, Is.EqualTo(new[] { song }));
        }

        [Test]
        public void OnlyWhatChangedIsReadAgain()
        {
            folder.OneOfEveryKind();
            folder.Load(out _);

            string rtm = folder.Rtm("typed", "Typed again", firstNote: 2000);
            string mania = folder.OsuFolder("mania", "Mania again", firstNote: 2000);
            var sets = folder.Load(out var read);

            Assert.That(read, Is.EquivalentTo(new[] { rtm, mania }));
            Assert.That(Titles(sets), Does.Contain("Typed again").And.Contain("Mania again"));

            string bms = Path.Combine(folder.External, "measures");
            File.WriteAllText(Path.Combine(bms, "banner.png"), "b");
            folder.Load(out read);
            Assert.That(read, Is.EqualTo(new[] { bms }), "a file added to a song folder can be its art");

            File.WriteAllText(Path.Combine(mania, "art", "other.png"), "b");
            folder.Load(out read);
            Assert.That(read, Is.EqualTo(new[] { mania }), "so can one added to a folder inside it");
        }

        [Test]
        public void ALinkThatLeadsInACircleLeavesItsSongListed()
        {
            string song = folder.OsuFolder("mania", "Mania");
            string link = Path.Combine(song, "loop");
            try
            {
                File.CreateSymbolicLink(link, link);
            }
            catch (IOException ex)
            {
                Assert.Ignore("This system does not let the test make a link: " + ex.Message);
            }

            Assert.That(Titles(folder.Load(out _)), Is.EqualTo(new[] { "Mania" }));
        }

        [Test]
        public void ChangingOneFormatReaderOnlyInvalidatesSetsOfThatFormat()
        {
            folder.OneOfEveryKind();
            folder.StepFolder("steps", "Steps");

            var revisions = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                [ChartReading.FormatRtm] = ChartReading.RtmRevision,
                [ChartReading.FormatOrtm] = ChartReading.OrtmRevision,
                [ChartReading.FormatOsu] = ChartReading.OsuRevision,
                [ChartReading.FormatStep] = ChartReading.StepRevision,
                [ChartReading.FormatBms] = ChartReading.BmsRevision
            };
            ChartReaderSpec Active(string format) => new(format, ChartReading.Version, revisions[format]);

            folder.Load(out var initial, Active);
            Assert.That(initial, Has.Count.EqualTo(7));

            // Restart with unchanged readers rereads 0 songs.
            folder.Load(out var restart, Active);
            Assert.That(restart, Is.Empty);

            // Bumping BMS rereads only the BMS set.
            revisions[ChartReading.FormatBms]++;
            folder.Load(out var bmsRead, Active);
            Assert.That(bmsRead.Select(Path.GetFileName), Is.EqualTo(new[] { "measures" }));

            // Bumping Step rereads only the Step set.
            revisions[ChartReading.FormatStep]++;
            folder.Load(out var stepRead, Active);
            Assert.That(stepRead.Select(Path.GetFileName), Is.EqualTo(new[] { "steps" }));

            // Bumping Osu rereads only the .osu folder and .osz archive.
            revisions[ChartReading.FormatOsu]++;
            folder.Load(out var osuRead, Active);
            Assert.That(osuRead.Select(Path.GetFileName), Is.EquivalentTo(new[] { "mania", "zipped.osz" }));

            // Bumping Rtm rereads only the .rtm archive and extracted folder.
            revisions[ChartReading.FormatRtm]++;
            folder.Load(out var rtmRead, Active);
            Assert.That(rtmRead.Select(Path.GetFileName), Is.EquivalentTo(new[] { "typed.rtm", "unpacked" }));

            // Bumping Ortm rereads only the .ortm archive.
            revisions[ChartReading.FormatOrtm]++;
            folder.Load(out var ortmRead, Active);
            Assert.That(ortmRead.Select(Path.GetFileName), Is.EqualTo(new[] { "packed.ortm" }));

            // Another restart with the updated revisions rereads 0 songs.
            folder.Load(out var settled, Active);
            Assert.That(settled, Is.Empty);
        }

        [Test]
        public void AnOszArchiveKeptFromAnEarlierReaderIsReadAgainWhenOsuReaderAdvances()
        {
            folder.Osz("zipped", "Zipped");
            static ChartReaderSpec OsuRev(int rev, string format)
            {
                var spec = ChartReading.ReaderFor(format);
                return format == ChartReading.FormatOsu ? spec with { Revision = rev } : spec;
            }

            folder.Load(out _, f => OsuRev(0, f));
            // As a build that read an 8 key chart its own way left it.
            using (var database = OpenRtDatabase.Open(folder.Root))
                database.ExecuteWriteTransaction((connection, transaction) =>
                {
                    using var command = connection.CreateCommand();
                    command.Transaction = transaction;
                    command.CommandText = "UPDATE charts SET key_count = 8, scratch_mask = 1;";
                    command.ExecuteNonQuery();
                });

            var kept = folder.Load(out var none, f => OsuRev(0, f)).Single().Difficulties.Single();
            var again = folder.Load(out var read, f => OsuRev(1, f)).Single().Difficulties.Single();

            Assert.That(none, Is.Empty);
            Assert.That(kept.Keymode.Label, Is.EqualTo("7K+1"));
            Assert.That(read, Has.Count.EqualTo(1));
            Assert.That(again.Keymode.Label, Is.EqualTo("4K"));
        }

        [Test]
        public void TheLibraryStoresOfALayoutOnlyWhatTheFileSays()
        {
            string song = folder.OsuFolder("mania", "Mania");
            foreach (string file in new[] { "Hard.osu", "Insane.osu" })
            {
                string path = Path.Combine(song, file);
                File.WriteAllText(path, File.ReadAllText(path)
                    .Replace("CircleSize:4", "CircleSize:12")
                    .Replace("[General]", file == "Insane.osu" ? "[General]\nSpecialStyle: 1" : "[General]"));
            }
            folder.Load(out _);

            var kept = folder.Load(out var read).Single().Difficulties;

            Assert.That(read, Is.Empty, "from the database");
            Assert.That(kept.Select(d => $"{d.Name} {d.Keymode.Label}"), Is.EquivalentTo(new[] { "Hard 6K Double", "Insane 10K+2" }));
            using var database = OpenRtDatabase.Open(folder.Root);
            using var connection = database.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT group_concat(name || ' ' || scratch_mask || ' ' || two_halves, ', ') FROM (SELECT * FROM charts ORDER BY name);";
            Assert.That(command.ExecuteScalar(), Is.EqualTo("Hard 0 0, Insane 2049 0"));
        }

        private sealed class Killed : Exception { }

        [Test]
        public void AScanThatStoppedGoesOnWhereItStopped()
        {
            const int songs = SongLibrary.BatchSize * 2 + 20;
            for (int i = 0; i < songs; i++) folder.Rtm($"song-{i:D4}", $"Song {i:D4}", firstNote: 1000 + i);

            int reads = 0;
            using (var database = OpenRtDatabase.Open(folder.Root))
            using (var library = new SongLibrary(folder.Root, new LibraryStore(database))
            {
                Reading = _ => { if (++reads == SongLibrary.BatchSize + 50) throw new Killed(); }
            })
            {
                Assert.That(() => library.Load(), Throws.TypeOf<Killed>());
            }

            Assert.That(folder.Query<long>("SELECT COUNT(*) FROM map_sets"), Is.EqualTo(SongLibrary.BatchSize));
            Assert.That(folder.Load(out var rest), Has.Count.EqualTo(songs));
            Assert.That(rest, Has.Count.EqualTo(songs - SongLibrary.BatchSize));
        }

        // The database files as they are while the scan runs are what a killed game leaves behind.
        [Test]
        public void TheDatabaseOfAScanKilledAtAnyMomentIsAWorkingLibrary()
        {
            const int songs = SongLibrary.BatchSize + 30;
            for (int i = 0; i < songs; i++) folder.Rtm($"song-{i:D4}", $"Song {i:D4}", firstNote: 1000 + i);
            string copies = Path.Combine(folder.Root, "copies");
            var taken = new List<string>();
            List<BeatmapSet> complete;
            using (var database = OpenRtDatabase.Open(folder.Root))
            using (var library = new SongLibrary(folder.Root, new LibraryStore(database))
            {
                Reading = path =>
                {
                    int number = int.Parse(Path.GetFileNameWithoutExtension(path)[5..]);
                    if (number % 40 != 1 && number != SongLibrary.BatchSize) return;
                    string copy = Path.Combine(copies, number.ToString());
                    Directory.CreateDirectory(copy);
                    foreach (string suffix in new[] { "", "-wal" })
                        File.Copy(database.DatabasePath + suffix, OpenRtDatabase.PathIn(copy) + suffix);
                    taken.Add(copy);
                }
            })
            {
                complete = library.Load();
            }

            Assert.That(taken, Has.Count.GreaterThanOrEqualTo(4));
            foreach (string copy in taken)
            {
                using var database = OpenRtDatabase.Open(copy);
                using (var connection = database.CreateConnection())
                using (var check = connection.CreateCommand())
                {
                    check.CommandText = "PRAGMA integrity_check;";
                    Assert.That(check.ExecuteScalar(), Is.EqualTo("ok"), copy);
                    check.CommandText = "SELECT COUNT(*) FROM map_sets m WHERE NOT EXISTS (SELECT 1 FROM charts c WHERE c.map_set_id = m.id);";
                    Assert.That(check.ExecuteScalar(), Is.EqualTo(0L), "no song was written without its charts");
                }
                using var library = new SongLibrary(folder.Root, new LibraryStore(database));
                Assert.That(Described(library.Load()), Is.EqualTo(Described(complete)), copy);
            }
        }

        [Test]
        public void APausedScanReadsNothingAndAStoppedOneMarksNothingMissing()
        {
            folder.Rtm("one", "One");
            folder.Rtm("two", "Two");
            folder.Load(out _);
            File.Delete(Path.Combine(folder.Beatmaps, "two.rtm"));
            folder.Rtm("three", "Three");
            using var database = OpenRtDatabase.Open(folder.Root);
            var read = new List<string>();
            var library = new SongLibrary(folder.Root, new LibraryStore(database)) { Reading = read.Add };

            library.Pause();
            var load = Task.Run(() => library.Load());
            Assert.That(load.Wait(TimeSpan.FromMilliseconds(200)), Is.False, "a paused scan waits");
            Assert.That(read, Is.Empty);

            library.Dispose();
            HangGuard.Wait("the stopped scan", load);
            Assert.That(folder.Query<long>("SELECT COUNT(*) FROM map_sets WHERE state != 0"), Is.Zero);
        }

        [Test]
        public void AScanThatComesAfterTheLibraryWasStoppedDoesNotAskTheDatabase()
        {
            folder.Rtm("one", "One");
            var database = OpenRtDatabase.Open(folder.Root);
            var library = new SongLibrary(folder.Root, new LibraryStore(database));
            library.Dispose();
            database.Dispose();

            Assert.That(library.Load(), Is.Empty);
            Assert.That(library.LastScanWhole, Is.False);
            // Asked for when a scan ends in a fault, which can be while the game closes.
            Assert.That(library.Remembered(), Is.Empty);
        }

        [Test]
        public void AResumedScanFinishes()
        {
            folder.Rtm("one", "One");
            using var database = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database));

            library.Pause();
            var load = Task.Run(() => library.Load());
            library.Resume();

            HangGuard.Wait("the resumed scan", load);
            Assert.That(Titles(load.Result), Is.EqualTo(new[] { "One" }));
        }

        [Test]
        public void AReadOnlyDatabaseListsTheSongsAndCreatesNothing()
        {
            folder.OneOfEveryKind();
            using var database = OpenRtDatabase.Open(folder.Root, writable: false);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database));

            Assert.That(library.Load(), Has.Count.EqualTo(6));
            Assert.That(File.Exists(database.DatabasePath), Is.False);
        }

        private void Convert(IEnumerable<BeatmapSet> sets)
        {
            using var database = OpenRtDatabase.Open(folder.Root);
            using var worker = new OrtmConversionWorker(folder.Root, new LibraryStore(database));
            worker.Start(sets);
            HangGuard.Until(() => !worker.Busy, "the conversions to finish");
        }

        [Test]
        public void AMissingArchiveKeepsItsChartIdentitiesThroughTheConversionWorker()
        {
            string path = folder.Rtm("typed", "Typed");
            Convert(folder.Load(out _));
            string hash = folder.Query<string>("SELECT lower(hex(chart_hash)) FROM charts");
            Assert.That(hash, Does.Match("^[0-9a-f]{64}$"));

            File.Move(path, path + ".away");
            Convert(folder.Load(out _));

            Assert.That(folder.Query<string>("SELECT lower(hex(chart_hash)) FROM charts"), Is.EqualTo(hash));
            File.Move(path + ".away", path);
            Assert.That(folder.Load(out var read).Single().Difficulties.Single().ChartHash, Is.EqualTo(hash));
            Assert.That(read, Is.Empty);
        }

        [Test]
        public void ADatabaseOfANewerVersionIsRefusedAndLeftAsItIs()
        {
            folder.OneOfEveryKind();
            folder.Load(out _);
            string path = OpenRtDatabase.PathIn(folder.Root);
            TestSchemas.SetVersion(path, TestSchemas.FarAhead);
            byte[] before = File.ReadAllBytes(path);
            string? told = null;

            Assert.That(() => Game.OpenDatabase(folder.Root, writable: true, (_, message) => told = message),
                Throws.InvalidOperationException.With.Message.StartsWith("ERR_DB_SCHEMA_VERSION_UNSUPPORTED"));

            Assert.That(told, Does.Contain("newer version"));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
            Assert.That(Directory.GetFiles(folder.Root, "*.bak"), Is.Empty);
        }

        [Test]
        public void AnUnchangedArchiveThatFailsToReadKeepsRememberedEntryAndRetries()
        {
            string path = folder.Osz("zipped", "Zipped");
            byte[] original = File.ReadAllBytes(path);
            DateTime written = File.GetLastWriteTimeUtc(path);
            static Func<string, ChartReaderSpec> Specs(string version) => format => new ChartReaderSpec(format, version, 0);

            folder.Load(out _, Specs("build-1"));
            Assert.That(folder.Query<string>("SELECT cr.version FROM map_sets ms JOIN chart_readers cr ON cr.reader_key = ms.reader_key"), Is.EqualTo("build-1"));

            // Mark the archive Missing, then bring back an unreadable copy with identical length and timestamp.
            File.Move(path, path + ".away");
            folder.Load(out _, Specs("build-1"));
            Assert.That(folder.Query<long>("SELECT state FROM map_sets"), Is.EqualTo((long)StoredSongState.Missing));

            File.WriteAllBytes(path, new byte[original.Length]);
            File.SetLastWriteTimeUtc(path, written);

            var kept = folder.Load(out var failedRead, Specs("build-2"));

            Assert.That(failedRead, Is.EqualTo(new[] { path }));
            Assert.That(Titles(kept), Is.EqualTo(new[] { "Zipped" }));
            Assert.That(folder.Query<long>("SELECT state FROM map_sets"), Is.EqualTo((long)StoredSongState.Here));
            Assert.That(folder.Query<string>("SELECT cr.version FROM map_sets ms JOIN chart_readers cr ON cr.reader_key = ms.reader_key"), Is.EqualTo("build-1"));

            // Restoring the valid bytes lets the next scan retry and update to the new reader version.
            File.WriteAllBytes(path, original);
            File.SetLastWriteTimeUtc(path, written);

            var retried = folder.Load(out var retryRead, Specs("build-2"));
            folder.Load(out var settled, Specs("build-2"));

            Assert.That(retryRead, Is.EqualTo(new[] { path }));
            Assert.That(settled, Is.Empty);
            Assert.That(Titles(retried), Is.EqualTo(new[] { "Zipped" }));
            Assert.That(folder.Query<string>("SELECT cr.version FROM map_sets ms JOIN chart_readers cr ON cr.reader_key = ms.reader_key"), Is.EqualTo("build-2"));
        }
    }
}
