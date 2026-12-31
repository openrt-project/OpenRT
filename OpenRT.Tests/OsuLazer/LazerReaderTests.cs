using System.Diagnostics;
using System.Security.Cryptography;
using OpenRT.Library.OsuLazer;
using Realms;
using Realms.Schema;

namespace OpenRT.Tests.OsuLazer
{
    /// <summary>Reads invented libraries through the second process, which is the game as this test run built it.</summary>
    [TestFixture]
    public class LazerReaderTests
    {
        private static readonly Dictionary<Guid, string> Nothing = [];

        private LazerTestLibrary library = null!;

        [SetUp]
        public void SetUp() => library = new LazerTestLibrary();

        [TearDown]
        public void TearDown() => library.Dispose();

        private LazerReader Reader(Func<ProcessStartInfo>? program = null, TimeSpan? limit = null, Action? pause = null, Action<long>? copied = null) =>
            new(library.WorkFolder, program ?? LazerStandIn.TheGame, limit ?? HangGuard.Limit) { Pause = pause ?? (() => { }), Copied = copied };

        private LazerSongs Read(Dictionary<Guid, string>? known = null)
        {
            LazerReading reading = Reader().Read(library.Folder, known ?? Nothing);
            Assert.That(reading.Outcome, Is.EqualTo(LazerOutcome.Read), reading.Problem);
            Assert.That(reading.Mark, Is.EqualTo(LiveDatabase.Mark(library.Database)));
            Assert.That(reading.Problem, Is.Null);
            NothingIsLeft();
            return reading.Songs!;
        }

        private void NothingIsLeft() => Assert.That(Directory.GetFileSystemEntries(library.WorkFolder), Is.Empty, "the copy is deleted");

        private void Refused(LazerReading reading, LazerOutcome outcome, string problem)
        {
            Assert.That((reading.Outcome, reading.Songs), Is.EqualTo((outcome, (LazerSongs?)null)));
            Assert.That(reading.Problem, Does.Contain(problem).And.Not.Contain(library.Folder).And.Not.Contain(library.WorkFolder));
            NothingIsLeft();
        }

        /// <summary>The mark of a reading that this computer spoiled says nothing against the library.</summary>
        private void TheNextReadingOfTheSameStateSucceeds(LazerReading failed)
        {
            Assert.That(LazerReader.HasChanged(library.Folder, failed.Mark!.Value), Is.False);
            Assert.That(Read().Changed, Is.Not.Empty);
        }

        private static Dictionary<Guid, string> KnownFrom(LazerSongs songs) => songs.Changed.ToDictionary(set => set.Id, set => set.ComputeMark());

        private static string[] Texts(IEnumerable<LazerSet> sets) => [.. sets.Select(LazerTestLibrary.Text).Order(StringComparer.Ordinal)];

        [Test]
        public void EverySetWithManiaThatOsuShowsIsRead()
        {
            library.Save([.. Enumerable.Range(1, 4).Select(number => LazerTestLibrary.Example(number)), WithoutMania(5),
                LazerTestLibrary.Example(6) with { Deleted = true }, LazerTestLibrary.Example(7) with { Protected = true }]);

            LazerSongs songs = Read();

            Assert.That(Texts(songs.Changed), Is.EqualTo(Texts(Enumerable.Range(1, 4).Select(number => LazerTestLibrary.Expected(number)))));
            Assert.That((songs.Total, songs.Gone.Count, songs.LeftOut), Is.EqualTo((4, 0, 0)));
        }

        private static MadeSet WithoutMania(int number) =>
            LazerTestLibrary.Example(number) with { Charts = [LazerTestLibrary.Example(number).Charts[2]] };

        [Test]
        public void ASetComesAndGoesWithItsManiaCharts()
        {
            library.Save(LazerTestLibrary.Example(1), WithoutMania(2), LazerTestLibrary.Example(3));
            Dictionary<Guid, string> known = KnownFrom(Read());
            Assert.That(known.Keys, Is.EquivalentTo(new[] { 1, 3 }.Select(LazerTestLibrary.IdOf)));

            library.Save(WithoutMania(1), LazerTestLibrary.Example(2));
            LazerSongs songs = Read(known);

            Assert.That(Texts(songs.Changed), Is.EqualTo(Texts([LazerTestLibrary.Expected(2)])));
            Assert.That(songs.Gone, Is.EqualTo(new[] { LazerTestLibrary.IdOf(1) }));
            Assert.That((songs.Total, songs.LeftOut), Is.EqualTo((2, 0)));
        }

        [Test]
        public void OnlyWhatChangedIsReadAgain()
        {
            library.Save([.. Enumerable.Range(1, 6).Select(number => LazerTestLibrary.Example(number))]);
            Dictionary<Guid, string> known = KnownFrom(Read());
            LazerSongs same = Read(known);
            Assert.That((same.Changed.Count, same.Gone.Count, same.Total), Is.EqualTo((0, 0, 6)));

            library.Save(LazerTestLibrary.Example(1, revision: 1), LazerTestLibrary.Example(7),
                LazerTestLibrary.Example(2) with { Deleted = true }, LazerTestLibrary.Example(3) with { Protected = true },
                LazerTestLibrary.Example(5) with { Offset = -40 });
            library.Remove(4);
            LazerSongs songs = Read(known);

            Assert.That(Texts(songs.Changed), Is.EqualTo(Texts([LazerTestLibrary.Expected(1, revision: 1), LazerTestLibrary.Expected(7),
                LazerTestLibrary.Expected(5) with { OnlineOffset = -40 }])));
            Assert.That(songs.Gone, Is.EquivalentTo(new[] { 2, 3, 4 }.Select(LazerTestLibrary.IdOf)));
            Assert.That(songs.Total, Is.EqualTo(4));
        }

        /// <summary>A whole set, one with a file that is left out, and one without an osu!mania chart, which is not listed.</summary>
        private static MadeSet[] ThreeKinds(string music, string leftOut) =>
        [
            .. new[]
            {
                LazerTestLibrary.Example(1),
                LazerTestLibrary.Example(2) with { Files = [.. LazerTestLibrary.Example(2).Files, ("../example", LazerTestLibrary.Sha(leftOut))] },
                WithoutMania(3)
            }.Select(set => set with { Files = [.. set.Files.Select(file => file.Name == "audio.mp3" ? (file.Name, LazerTestLibrary.Sha(music)) : file)] })
        ];

        [Test]
        public void AFileReplacedUnderTheSameNameIsReadAgain()
        {
            library.Save(ThreeKinds("music", "example"));
            Dictionary<Guid, string> known = KnownFrom(Read());

            // osu!'s own hash of a set stays, because it only covers the charts.
            library.Save(ThreeKinds("other music", "example"));
            LazerSongs songs = Read(known);

            Assert.That(songs.Changed.Select(set => set.Id), Is.EquivalentTo(new[] { LazerTestLibrary.IdOf(1), LazerTestLibrary.IdOf(2) }));
            Assert.That(songs.Changed.Select(set => set.Files.Single(file => file.Name == "audio.mp3").Hash), Is.All.EqualTo(LazerTestLibrary.Sha("other music")));
            Assert.That((songs.Total, songs.Gone.Count, songs.LeftOut), Is.EqualTo((2, 0, 1)));
        }

        [Test]
        public void ASecondReadingWithoutAChangeGivesNothing()
        {
            library.Save(ThreeKinds("music", "example"));
            Dictionary<Guid, string> known = KnownFrom(Read());
            Assert.That(known, Has.Count.EqualTo(2));

            foreach (string leftOut in new[] { "example", "another" })
            {
                library.Save(ThreeKinds("music", leftOut));
                LazerSongs songs = Read(known);

                Assert.That(songs.Changed, Is.Empty, "what is left out changes nothing either");
                Assert.That((songs.Total, songs.Gone.Count, songs.LeftOut), Is.EqualTo((2, 0, 1)));
            }
        }

        [Test]
        public void WhatNoSongCanHaveIsLeftOut()
        {
            MadeSet good = LazerTestLibrary.Example(1);
            string hash = good.Charts[0].Hash!;
            (string, string?)[] tooMany = [.. Enumerable.Range(0, LazerRules.MaxFilesPerSet + 1).Select(i => ($"{i}.wav", (string?)hash))];
            library.Save(
                good with
                {
                    Offset = 40_000,
                    Charts = [good.Charts[0] with { Md5 = "example", Keys = 4.5f, Difficulty = "a\nb" }, good.Charts[1] with { Md5 = null, Keys = null },
                        good.Charts[1] with { Hash = "../example" }, good.Charts[1] with { Hash = null }, good.Charts[1] with { Ruleset = null }],
                    Files = [good.Files[0], ("../a.osu", hash), ("/etc/example", hash), ("C:/example", hash), ("a\\b", hash), ("a\u0001b", hash), ("", hash),
                        (new string('a', 1_001), hash), ("audio.mp3", "example"), ("video.mp4", null)]
                },
                WithoutMania(2) with { Files = tooMany },
                LazerTestLibrary.Example(3) with { Files = tooMany },
                LazerTestLibrary.Example(4));

            LazerSongs songs = Read(new Dictionary<Guid, string> { [LazerTestLibrary.IdOf(3)] = LazerTestLibrary.Sha("before") });

            LazerSet cleaned = LazerTestLibrary.Expected(1) with
            {
                OnlineOffset = 0,
                Charts = [new LazerChart(hash, null, "", null), new LazerChart(good.Charts[1].Hash!, null, good.Charts[1].Difficulty, null)],
                Files = [new LazerFile(good.Files[0].Name, hash)]
            };
            Assert.That(Texts(songs.Changed), Is.EqualTo(Texts([cleaned, LazerTestLibrary.Expected(4)])));
            Assert.That(songs.LeftOut, Is.EqualTo(2 + 9 + 1), "two charts, nine files and the set with too many files");
            Assert.That(songs.Gone, Is.EqualTo(new[] { LazerTestLibrary.IdOf(3) }));
        }

        [Test]
        public void ALibraryWithMoreInItIsRead()
        {
            library.SchemaVersion = 60;
            library.Classes["Later"] = [Property.Primitive("Name", RealmValueType.String)];
            library.Classes["BeatmapSet"].Add(Property.PrimitiveList("Later", RealmValueType.String));
            library.Save(LazerTestLibrary.Example(1));

            Assert.That(Texts(Read().Changed), Is.EqualTo(Texts([LazerTestLibrary.Expected(1)])));
        }

        [Test]
        public void ALibraryWithoutMd5KeysAndOffsetIsRead()
        {
            library.SchemaVersion = 52;
            library.Classes["BeatmapSet"].RemoveAll(field => field.Name == "OnlineOffset");
            library.Classes["Beatmap"].RemoveAll(field => field.Name is "MD5Hash" or "Difficulty");
            library.Classes.Remove("BeatmapDifficulty");
            library.Save(LazerTestLibrary.Example(1));

            LazerSet expected = LazerTestLibrary.Expected(1);
            expected = expected with { OnlineOffset = 0, Charts = [.. expected.Charts.Select(chart => chart with { Md5 = null, Keys = null })] };
            Assert.That(Texts(Read().Changed), Is.EqualTo(Texts([expected])));
        }

        [TestCase("BeatmapSet", "Protected", false)]
        [TestCase("BeatmapSet", "DateAdded", true)]
        [TestCase("Beatmap", "DifficultyName", false)]
        [TestCase("RealmNamedFileUsage", "Filename", true)]
        public void ALibraryWithAFieldMissingOrOfAnotherTypeIsNamedAsSuch(string type, string field, bool retyped)
        {
            library.Classes[type].RemoveAll(one => one.Name == field);
            if (retyped) library.Classes[type].Add(Property.Primitive(field, RealmValueType.Int));
            using (library.Open())
            {
            }

            Refused(Reader().Read(library.Folder, Nothing), LazerOutcome.OtherLayout, $"{type}.{field}");
        }

        [TestCase(23)]
        [TestCase(25)]
        public void ALibraryInAnotherFileFormatIsNamedAsSuch(byte format)
        {
            library.Save(LazerTestLibrary.Example(1));
            byte[] bytes = File.ReadAllBytes(library.Database);
            bytes[20] = bytes[21] = format;
            File.WriteAllBytes(library.Database, bytes);

            Refused(Reader().Read(library.Folder, Nothing), LazerOutcome.OtherLayout, $"format {format}");
        }

        [Test]
        public void AFileThatIsNoLibraryCannotBeRead()
        {
            library.Save(LazerTestLibrary.Example(1));
            byte[] whole = File.ReadAllBytes(library.Database);
            var noise = new byte[100_000];
            new Random(1).NextBytes(noise);

            foreach (byte[] wrong in new[] { [], whole[..20], whole[..(whole.Length / 3)], noise })
            {
                File.WriteAllBytes(library.Database, wrong);
                Refused(Reader().Read(library.Folder, Nothing), LazerOutcome.Unreadable, "ERR_OSU_LAZER_UNREADABLE");
            }

            File.Delete(library.Database);
            LazerReading missing = Reader().Read(library.Folder, Nothing);
            Refused(missing, LazerOutcome.Unreadable, "FileNotFoundException");
            Assert.That(missing.Mark, Is.Null);
        }

        [Test]
        public void ADamagedLibraryThatCrashesTheReadingProcessLeavesTheGameRunning()
        {
            library.Save([.. Enumerable.Range(1, 200).Select(number => LazerTestLibrary.Example(number))]);
            byte[] whole = File.ReadAllBytes(library.Database);
            var problems = new List<string?>();

            // Where the blocks lie that the package trusts differs from one database to the next.
            for (int part = 1; part < 40 && !problems.Any(problem => problem?.Contains("process ended with") == true); part++)
            {
                byte[] damaged = [.. whole];
                int start = (int)((long)whole.Length * part / 40);
                damaged.AsSpan(start, Math.Min(60_000, whole.Length - start)).Clear();
                File.WriteAllBytes(library.Database, damaged);
                problems.Add(Reader().Read(library.Folder, Nothing).Problem);
                NothingIsLeft();
            }

            Assert.That(problems, Has.Some.Contains("process ended with"), "none of the damaged files crashed the process");
            File.WriteAllBytes(library.Database, whole);
            Assert.That(Read().Total, Is.EqualTo(200));
        }

        [TestCase(LazerStandIn.Crashes, "process ended with")]
        [TestCase(LazerStandIn.WritesNothing, "FileNotFoundException")]
        [TestCase(LazerStandIn.CutsTheList, "the list")]
        [TestCase(LazerStandIn.WritesTooMuch, "too large")]
        public void AReadingProcessThatGoesWrongIsSurvived(string goesWrong, string problem)
        {
            library.Save(LazerTestLibrary.Example(1), LazerTestLibrary.Example(2));

            LazerReading reading = Reader(() => LazerStandIn.That(goesWrong)).Read(library.Folder, Nothing);

            Refused(reading, LazerOutcome.Unreadable, problem);
            TheNextReadingOfTheSameStateSucceeds(reading);
        }

        [Test]
        public void AReadingProcessThatHangsIsEndedAfterItsLimit()
        {
            library.Save(LazerTestLibrary.Example(1));

            LazerReading reading = Reader(() => LazerStandIn.That(LazerStandIn.Hangs), TimeSpan.FromMilliseconds(50)).Read(library.Folder, Nothing);

            Refused(reading, LazerOutcome.Unreadable, "did not end within");
            TheNextReadingOfTheSameStateSucceeds(reading);
        }

        [Test]
        public void AProgramThatIsNotThereIsSurvived()
        {
            library.Save(LazerTestLibrary.Example(1));
            string missing = Path.Combine(library.Folder, "missing");

            LazerReading reading = Reader(() => new ProcessStartInfo(missing)).Read(library.Folder, Nothing);

            Refused(reading, LazerOutcome.Unreadable, "Win32Exception");
            TheNextReadingOfTheSameStateSucceeds(reading);
        }

        [Test]
        public void CancellingEndsTheReadingProcess()
        {
            library.Save(LazerTestLibrary.Example(1));
            using var cancel = new CancellationTokenSource();
            LazerReader reader = Reader(() => LazerStandIn.That(LazerStandIn.Hangs), Timeout.InfiniteTimeSpan);
            Task<LazerReading> reading = Task.Run(() => reader.Read(library.Folder, Nothing, cancel.Token));

            using Process process = LazerStandIn.HangingBelow(library.WorkFolder);
            cancel.Cancel();

            Assert.That(() => HangGuard.Wait("the reading to end", reading), Throws.InstanceOf<AggregateException>());
            Assert.That(reading.IsCanceled || reading.Exception?.InnerException is OperationCanceledException, Is.True);
            HangGuard.Wait("the reading process to end", process.WaitForExitAsync());
            NothingIsLeft();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CancellingEndsTheWaitForAnotherReading(bool tidying)
        {
            library.Save(LazerTestLibrary.Example(1));
            using CancellationTokenSource first = new(), second = new();
            LazerReader reader = Reader(() => LazerStandIn.That(LazerStandIn.Hangs), Timeout.InfiniteTimeSpan);
            Task<LazerReading> running = Task.Run(() => reader.Read(library.Folder, Nothing, first.Token));
            using Process process = LazerStandIn.HangingBelow(library.WorkFolder);
            Exception? ended = null;
            var waiting = new Thread(() =>
            {
                try
                {
                    if (tidying) reader.RemoveLeftovers(second.Token);
                    else reader.Read(library.Folder, Nothing, second.Token);
                }
                catch (Exception ex)
                {
                    ended = ex;
                }
            }) { IsBackground = true };

            try
            {
                waiting.Start();
                HangGuard.Until(() => waiting.ThreadState.HasFlag(System.Threading.ThreadState.WaitSleepJoin), "the second one to wait for the first");
                second.Cancel();

                HangGuard.Until(() => waiting.Join(0), "the second one to end");
                Assert.That(ended, Is.InstanceOf<OperationCanceledException>());
                Assert.That(running.IsCompleted, Is.False, "the first one goes on");
            }
            finally
            {
                first.Cancel();
                Assert.That(() => HangGuard.Wait("the first one to end", running), Throws.InstanceOf<AggregateException>());
            }
        }

        [Test]
        public void TheReadingProcessEndsWithTheGameAndTheNextReadingDeletesItsCopy()
        {
            library.Save(LazerTestLibrary.Example(1));
            string[] others = ["osu-lazer-example", "something else"];
            foreach (string other in others) Directory.CreateDirectory(Path.Combine(library.WorkFolder, other));
            using (Process game = LazerStandIn.StartGame(library.Folder, library.WorkFolder))
            {
                using Process process = LazerStandIn.HangingBelow(library.WorkFolder);
                game.Kill();
                HangGuard.Until(() => game.HasExited && HasEnded(process), "the reading process to end with the game");
            }
            Assert.That(Directory.GetFiles(library.WorkFolder, LazerReadCommand.CopyName, SearchOption.AllDirectories), Has.Length.EqualTo(1));

            Assert.That(Reader().Read(library.Folder, Nothing).Outcome, Is.EqualTo(LazerOutcome.Read));

            Assert.That(Directory.GetFileSystemEntries(library.WorkFolder).Select(Path.GetFileName), Is.EquivalentTo(others));
        }

        /// <summary>
        /// Whether a process has ended that this one did not start. On Linux it stays listed, in state Z, until the process that took
        /// it over asks for it, which in some containers never happens.
        /// </summary>
        private static bool HasEnded(Process process)
        {
            if (process.HasExited) return true;
            if (!OperatingSystem.IsLinux()) return false;
            try
            {
                return File.ReadAllText($"/proc/{process.Id}/stat").Contains(") Z ");
            }
            catch (IOException)
            {
                // It is gone since the first question.
                return true;
            }
        }

        [Test]
        public void ALibraryThatIsSavedDuringEveryCopyIsBusy()
        {
            library.Save(LazerTestLibrary.Example(1));
            using Realm realm = library.Open();
            int saves = 0;

            LazerReading reading = Reader(copied: _ => library.Save(realm, LazerTestLibrary.Example(1, ++saves))).Read(library.Folder, Nothing);

            Refused(reading, LazerOutcome.Busy, "ERR_OSU_LAZER_BUSY");
            Assert.That(saves, Is.GreaterThanOrEqualTo(LiveDatabase.MaxTries));
        }

        /// <summary>
        /// Save n adds set n up to <c>most</c> and always writes a counter set whose number and first file both say n. So a list that
        /// mixes two states, or lacks a set of its own state, does not add up.
        /// </summary>
        [Test]
        public void AListReadBesideSavesHoldsAllOfOneState()
        {
            const int most = 1_000, counter = 1_000_000, rounds = 12;
            MadeSet Counter(int save) => LazerTestLibrary.Example(0) with { Number = counter + save, Files = [("audio.mp3", LazerTestLibrary.Sha($"save {save}"))] };

            library.Save(LazerTestLibrary.Example(1));
            using var free = new ManualResetEventSlim(true);
            using var stop = new CancellationTokenSource();
            int saved = 0;
            Task osu = Task.Factory.StartNew(() =>
            {
                using Realm realm = library.Open();
                Guid? last = null;
                for (int save = 1; !stop.IsCancellationRequested; save++)
                {
                    free.Wait();
                    realm.Write(() =>
                    {
                        if (last != null) realm.Remove(realm.DynamicApi.Find("BeatmapSet", last)!);
                        MadeSet[] sets = save <= most ? [Counter(save), LazerTestLibrary.Example(save)] : [Counter(save)];
                        foreach (MadeSet set in sets) library.Put(realm, set);
                    });
                    last = Counter(save).Id;
                    Volatile.Write(ref saved, save);
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

            try
            {
                for (int round = 0; round < rounds; round++)
                {
                    int before = Volatile.Read(ref saved);
                    HangGuard.Until(() => Volatile.Read(ref saved) > before || osu.IsCompleted, "the next save");
                    int tries = 1;
                    // After some tries in the middle of the saves the last ones get a quiet moment, on a machine of any speed.
                    LazerReading reading = Reader(pause: () =>
                    {
                        if (++tries == 20) free.Reset();
                    }).Read(library.Folder, Nothing);
                    free.Set();

                    Assert.That(reading.Outcome, Is.EqualTo(LazerOutcome.Read), reading.Problem);
                    LazerSongs songs = reading.Songs!;
                    LazerSet state = songs.Changed.Single(set => set.OnlineId > counter);
                    int save = state.OnlineId!.Value - counter;
                    Assert.That(save, Is.GreaterThanOrEqualTo(before));
                    Assert.That(state.Files.Single().Hash, Is.EqualTo(LazerTestLibrary.Sha($"save {save}")));
                    Assert.That(songs.Total, Is.EqualTo(Math.Min(save, most) + 1));
                    Assert.That(Texts(songs.Changed.Where(set => set != state)),
                        Is.EqualTo(Texts(Enumerable.Range(1, Math.Min(save, most)).Select(number => LazerTestLibrary.Expected(number)))));
                }
            }
            finally
            {
                stop.Cancel();
                free.Set();
                HangGuard.Wait("the saves to end", osu);
            }
        }

        [Test]
        public void TheFolderOfOsuStaysAsItWas()
        {
            library.Save([.. Enumerable.Range(1, 20).Select(number => LazerTestLibrary.Example(number))]);
            string stored = LazerLocation.FileOf(library.Folder, LazerTestLibrary.Sha("example"));
            Directory.CreateDirectory(Path.GetDirectoryName(stored)!);
            File.WriteAllText(stored, "example");
            File.WriteAllText(Path.Combine(library.Folder, "storage.ini"), "FullPath = \n");
            SettleTimes(library.Folder);
            // Open as it is while osu! runs.
            using Realm realm = library.Open();
            string[] before = State(library.Folder);

            Assert.That(LazerLocation.In(library.Folder).Presence, Is.EqualTo(LazerPresence.Found));
            LazerMark mark = Reader().Read(library.Folder, Nothing).Mark!.Value;
            Assert.That(LazerReader.HasChanged(library.Folder, mark), Is.False);

            Assert.That(State(library.Folder), Is.EqualTo(before));
        }

        /// <summary>
        /// Sets every file and folder in <paramref name="folder"/> to an earlier write time before the snapshot, so NTFS has
        /// already flushed directory timestamps from fixture creation and any real write by the reader moves them visibly.
        /// </summary>
        private static void SettleTimes(string folder)
        {
            DateTime settled = LazerTestLibrary.Added.UtcDateTime;
            FileSystemInfo[] entries =
            [
                .. new DirectoryInfo(folder).EnumerateFileSystemInfos("*", SearchOption.AllDirectories),
                new DirectoryInfo(folder)
            ];
            foreach (FileInfo file in entries.OfType<FileInfo>())
                file.LastWriteTimeUtc = settled;
            foreach (DirectoryInfo dir in entries.OfType<DirectoryInfo>().OrderByDescending(dir => dir.FullName.Length))
                dir.LastWriteTimeUtc = settled;
        }

        /// <summary>
        /// Names, times, sizes and contents. Only the database, its settings and its stored files are plain files everywhere: the
        /// database package also makes a named pipe, and opening one waits for ever.
        /// </summary>
        internal static string[] State(string folder) =>
        [
            .. new DirectoryInfo(folder).EnumerateFileSystemInfos("*", SearchOption.AllDirectories).Append(new DirectoryInfo(folder))
                .OrderBy(entry => entry.FullName, StringComparer.Ordinal)
                .Select(entry =>
                {
                    // Query the entry's own metadata rather than its parent's directory index, which NTFS updates lazily.
                    entry.Refresh();
                    return $"{entry.FullName} {entry.Attributes} {entry.CreationTimeUtc:O} {entry.LastWriteTimeUtc:O} "
                        + (entry is FileInfo file && (file.Name is "client.realm" or "storage.ini" || file.Name.Length == 64) ? $"{file.Length} {Digest(file)}" : "");
                })
        ];

        private static string Digest(FileInfo file)
        {
            using FileStream stream = new(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(stream));
        }

        [Test]
        public void TheReadingProcessOpensNothingOfTheGame()
        {
            library.Save(LazerTestLibrary.Example(1));
            SettleTimes(library.Folder);
            string data = Directory.CreateDirectory(Path.Combine(library.WorkFolder, "data")).FullName;
            string own = Directory.CreateDirectory(Path.Combine(library.WorkFolder, "own")).FullName;
            File.Copy(library.Database, Path.Combine(own, LazerReadCommand.CopyName));
            File.WriteAllText(Path.Combine(own, LazerReadCommand.KnownName), "{}");
            string[] osu = State(library.Folder);

            Assert.That(ExitCode(data, own), Is.EqualTo(LazerReadCommand.ExitRead));
            Assert.That(LazerList.Read(Path.Combine(own, LazerReadCommand.ListName)).Total, Is.EqualTo(1));
            Assert.That(ExitCode(data), Is.EqualTo(LazerReadCommand.ExitUsage));
            Assert.That(ExitCode(data, "own"), Is.EqualTo(LazerReadCommand.ExitUsage));
            Assert.That(ExitCode(data, library.Folder), Is.EqualTo(LazerReadCommand.ExitUsage), "osu!'s own folder is not opened");

            Assert.That(Directory.GetFileSystemEntries(data), Is.Empty);
            Assert.That(State(library.Folder), Is.EqualTo(osu));
        }

        private static int ExitCode(string dataFolder, params string[] arguments)
        {
            ProcessStartInfo start = LazerStandIn.TheGame();
            start.ArgumentList.Add(LazerReadCommand.Flag);
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            start.RedirectStandardInput = true;
            start.Environment["OPENRT_DATA_DIR"] = dataFolder;
            using Process process = Process.Start(start)!;
            HangGuard.Wait("the game to end", process.WaitForExitAsync());
            return process.ExitCode;
        }
    }
}
