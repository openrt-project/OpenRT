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
        public void AnUnreadableSongIsRememberedUntilItOrTheGameChanges()
        {
            string broken = Path.Combine(folder.Beatmaps, "broken.rtm");
            File.WriteAllText(broken, "not a zip");
            string bare = Path.Combine(folder.External, "bare");
            Directory.CreateDirectory(bare);
            File.WriteAllText(Path.Combine(bare, "chart.osu"), "not a chart");

            Assert.That(folder.Load(out var first, "build-1"), Is.Empty);
            Assert.That(first, Has.Count.EqualTo(2));
            folder.Load(out var second, "build-1");
            Assert.That(second, Is.Empty);

            folder.Load(out var updated, "build-2");
            Assert.That(updated, Is.EquivalentTo(first), "a newer build may read what an older one could not");

            folder.Rtm("broken", "Mended");
            Assert.That(Titles(folder.Load(out var mended, "build-2")), Is.EqualTo(new[] { "Mended" }));
            Assert.That(mended, Is.EqualTo(new[] { broken }));

            File.Delete(Path.Combine(bare, "chart.osu"));
            folder.Load(out _, "build-2");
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
        public void SongFoldersAndOszArchivesAreReadAgainByAnotherBuild()
        {
            folder.OneOfEveryKind();
            folder.Load(out _, "build-1");

            folder.Load(out var read, "build-2");

            Assert.That(read.Select(Path.GetFileName), Is.EquivalentTo(new[] { "unpacked", "mania", "measures", "zipped.osz" }));
        }

        [Test]
        public void AnOszArchiveKeptFromAnEarlierBuildIsListedAsItsChartsSayNow()
        {
            folder.Osz("zipped", "Zipped");
            folder.Load(out _, "build-1");
            // As a build that read an 8 key chart its own way left it.
            using (var database = OpenRtDatabase.Open(folder.Root))
                database.ExecuteWriteTransaction((connection, transaction) =>
                {
                    using var command = connection.CreateCommand();
                    command.Transaction = transaction;
                    command.CommandText = "UPDATE charts SET key_count = 8, scratch_mask = 1;";
                    command.ExecuteNonQuery();
                });

            var kept = folder.Load(out var none, "build-1").Single().Difficulties.Single();
            var again = folder.Load(out var read, "build-2").Single().Difficulties.Single();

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
            string hash = folder.Query<string>("SELECT chart_hash FROM charts");
            Assert.That(hash, Does.Match("^[0-9a-f]{64}$"));

            File.Move(path, path + ".away");
            Convert(folder.Load(out _));

            Assert.That(folder.Query<string>("SELECT chart_hash FROM charts"), Is.EqualTo(hash));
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

            folder.Load(out _, "build-1");
            Assert.That(folder.Query<string>("SELECT read_by FROM map_sets"), Is.EqualTo("build-1"));

            // Mark the archive Missing, then bring back an unreadable copy with identical length and timestamp.
            File.Move(path, path + ".away");
            folder.Load(out _, "build-1");
            Assert.That(folder.Query<long>("SELECT state FROM map_sets"), Is.EqualTo((long)StoredSongState.Missing));

            File.WriteAllBytes(path, new byte[original.Length]);
            File.SetLastWriteTimeUtc(path, written);

            var kept = folder.Load(out var failedRead, "build-2");

            Assert.That(failedRead, Is.EqualTo(new[] { path }));
            Assert.That(Titles(kept), Is.EqualTo(new[] { "Zipped" }));
            Assert.That(folder.Query<long>("SELECT state FROM map_sets"), Is.EqualTo((long)StoredSongState.Here));
            Assert.That(folder.Query<string>("SELECT read_by FROM map_sets"), Is.EqualTo("build-1"));

            // Restoring the valid bytes lets the next scan retry and update to the new build.
            File.WriteAllBytes(path, original);
            File.SetLastWriteTimeUtc(path, written);

            var retried = folder.Load(out var retryRead, "build-2");
            folder.Load(out var settled, "build-2");

            Assert.That(retryRead, Is.EqualTo(new[] { path }));
            Assert.That(settled, Is.Empty);
            Assert.That(Titles(retried), Is.EqualTo(new[] { "Zipped" }));
            Assert.That(folder.Query<string>("SELECT read_by FROM map_sets"), Is.EqualTo("build-2"));
        }
    }
}
