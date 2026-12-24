using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using OpenRT.Formats;
using OpenRT.Library;

namespace OpenRT.Tests.Library
{
    /// <summary>The files of a song, in a folder or in an archive: how a name finds one and how one is read.</summary>
    [TestFixture]
    public class SongFilesTests
    {
        private const long Ample = 1 << 20;

        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-song-files-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private string Folder(string name, params (string Name, string Text)[] files)
        {
            string folder = Path.Combine(root, name);
            Directory.CreateDirectory(folder);
            foreach (var (file, text) in files)
            {
                string path = Path.Combine(folder, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text, new UTF8Encoding(false));
            }
            return folder;
        }

        private string Archive(string name, params (string Name, string Text)[] entries)
        {
            string path = Path.Combine(root, name);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (entry, text) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(entry).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
            return path;
        }

        private static string Text(SongFile file) => Encoding.UTF8.GetString(file.ReadAll(Ample));

        [Test]
        public void ANameSpelledAsAskedWinsAndElseTheFirstInAFixedOrder()
        {
            string archive = Archive("cases.rtm", ("kick.wav", "lower"), ("Kick.wav", "capital"), ("Sub/Snare.wav", "snare"));
            using var files = SongFiles.OpenArchive(archive);

            Assert.Multiple(() =>
            {
                Assert.That(Text(files.Find("kick.wav")!), Is.EqualTo("lower"));
                Assert.That(Text(files.Find("Kick.wav")!), Is.EqualTo("capital"));
                Assert.That(files.Find("KICK.WAV")!.Name, Is.EqualTo("Kick.wav"));
                Assert.That(files.Find("sub\\snare.WAV")!.Name, Is.EqualTo("Sub/Snare.wav"));
                Assert.That(files.Names, Is.EqualTo(new[] { "kick.wav", "Kick.wav", "Sub/Snare.wav" }));
            });
        }

        [Test]
        public void AFolderListsItsFilesByNameAndFindsThoseBelow()
        {
            string folder = Folder("song", ("b.osu", "b"), ("A.osu", "a"), ("sb/Loop.wav", "loop"));
            using var files = SongFiles.OpenFolder(folder);

            Assert.Multiple(() =>
            {
                Assert.That(files.Name, Is.EqualTo("song"));
                Assert.That(files.IsPacked, Is.False);
                Assert.That(files.Names, Is.EqualTo(new[] { "A.osu", "b.osu" }));
                Assert.That(files.Find("SB\\loop.WAV")!.Name, Is.EqualTo("sb/Loop.wav"));
                Assert.That(files.Find("sb"), Is.Null, "a folder is not a file");
                Assert.That(files.FindByFileName("Loop.wav"), Is.Null, "only an archive is searched by file name");
            });
        }

        [Test]
        public void ANameNeverLeadsOutsideItsSong()
        {
            string outside = Path.Combine(root, "outside.wav");
            File.WriteAllText(outside, "not of this song");
            string folder = Folder("song", ("sub/keep.txt", "a folder to climb out of"));
            string pack = Archive("pack.rtm", ("outside.wav", "another song's"), ("One/sub/keep.txt", "kept"), ("Two/b.wav", "b"));
            using var disk = SongFiles.OpenFolder(folder);
            using var packed = SongFiles.OpenArchive(pack, "One/");

            Assert.Multiple(() =>
            {
                foreach (string name in new[] { "../outside.wav", "sub/../../outside.wav", "..\\outside.wav", outside, "sub/./keep.txt" })
                {
                    Assert.That(disk.Find(name), Is.Null, name);
                    Assert.That(disk.FindAudio(name), Is.Null, name);
                    Assert.That(packed.Find(name), Is.Null, name);
                }
                Assert.That(packed.Find("Two/b.wav"), Is.Null);
                Assert.That(packed.Find("../Two/b.wav"), Is.Null);
                Assert.That(packed.FindByFileName("b.wav"), Is.Null);
            });
        }

        // A Mac can store a mark apart from its letter: these are the same names as the ones written whole below.
        private const string TakenApart = "\u1100\u1161/\u304b\u3099 e\u0301.mp3";
        private const string Whole = "\uac00/\u304c \u00e9.mp3";

        [TestCase(false, TestName = "a name in another Unicode form is found in a folder")]
        [TestCase(true, TestName = "a name in another Unicode form is found in an archive")]
        public void ANameInAnotherUnicodeFormIsFound(bool packed)
        {
            using var apart = packed
                ? SongFiles.OpenArchive(Archive("apart.rtm", (TakenApart, "song")))
                : SongFiles.OpenFolder(Folder("apart", (TakenApart, "song")));
            using var whole = packed
                ? SongFiles.OpenArchive(Archive("whole.rtm", (Whole, "song")))
                : SongFiles.OpenFolder(Folder("whole", (Whole, "song")));

            Assert.Multiple(() =>
            {
                Assert.That(apart.Find(Whole)?.Name, Is.EqualTo(TakenApart));
                Assert.That(whole.Find(TakenApart)?.Name, Is.EqualTo(Whole));
                Assert.That(apart.Find("\ud800.mp3"), Is.Null, "half a character names nothing and breaks nothing");
            });
        }

        [Test]
        public void ANameSpelledAsAskedWinsOverTheSameNameInAnotherForm()
        {
            using var files = SongFiles.OpenArchive(Archive("both.rtm", ("e\u0301.png", "apart"), ("\u00e9.png", "whole")));

            Assert.That(Text(files.Find("e\u0301.png")!), Is.EqualTo("apart"));
            Assert.That(Text(files.Find("\u00e9.png")!), Is.EqualTo("whole"));
        }

        [TestCase(false, TestName = "a song folder whose listing fails halfway gives no files")]
        [TestCase(true, TestName = "a folder below whose listing fails halfway gives no files")]
        public void AListingThatFailsHalfwayGivesNoFiles(bool below)
        {
            string folder = Folder("halfway", ("a.osu", "a"), ("b.osu", "b"), ("sb/one.wav", "one"), ("sb/two.wav", "two"));
            string failing = below ? Path.Combine(folder, "sb") : folder;
            IEnumerable<FileSystemInfo> List(string directory)
            {
                var entries = new DirectoryInfo(directory).EnumerateFileSystemInfos().OrderBy(e => e.Name, StringComparer.Ordinal);
                if (directory != failing) return entries;
                return Halfway(entries.First());
            }
            static IEnumerable<FileSystemInfo> Halfway(FileSystemInfo first)
            {
                yield return first;
                throw new IOException("the drive went away");
            }
            using var files = SongFiles.OpenFolder(folder, List);

            if (below)
            {
                Assert.That(files.Find("sb/one.wav"), Is.Null);
                Assert.That(files.Names, Is.EqualTo(new[] { "a.osu", "b.osu" }));
            }
            else
            {
                Assert.That(files.Names, Is.Empty);
                Assert.That(files.Find("a.osu"), Is.Null);
            }
        }

        [Test]
        public void AFolderInsideAnArchiveIsTakenAsItIsSpelled()
        {
            string pack = Archive("spelled.rtm", ("Song /a.txt", "spaced"), ("\"Song\"/a.txt", "quoted"), ("Song/a.txt", "plain"));
            using var spaced = SongFiles.OpenArchive(pack, "Song ");
            using var quoted = SongFiles.OpenArchive(pack, "\"Song\"/");

            Assert.That(Text(spaced.Find("a.txt")!), Is.EqualTo("spaced"));
            Assert.That(Text(quoted.Find("a.txt")!), Is.EqualTo("quoted"));
            Assert.That(spaced.Name, Is.EqualTo("Song "));
        }

        [Test]
        public void MemoryFollowsWhatIsUnpackedNotWhatIsStated()
        {
            string archive = Archive("stated.osz", ("big.wav", "tiny"));
            ZipDamage.StateSize(archive, "big.wav", 1_000_000_000);
            using var files = SongFiles.OpenArchive(archive);
            SongFile file = files.Find("big.wav")!;

            long before = GC.GetAllocatedBytesForCurrentThread();
            Assert.That(() => file.ReadAll(2_000_000_000), Throws.TypeOf<InvalidDataException>());

            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(32 << 20));
        }

        [TestCase(false, TestName = "a large file of a folder is read whole")]
        [TestCase(true, TestName = "a large file of an archive is read whole")]
        public void ALargeFileIsReadWhole(bool packed)
        {
            var large = new byte[(64 << 20) + 5];
            large[^1] = 7;
            string folder = Folder("large");
            File.WriteAllBytes(Path.Combine(folder, "large.wav"), large);
            string archive = Path.Combine(root, "large.rtm");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            using (var entry = zip.CreateEntry("large.wav").Open())
                entry.Write(large);
            using var files = packed ? SongFiles.OpenArchive(archive) : SongFiles.OpenFolder(folder);

            byte[] read = files.Find("large.wav")!.ReadAll(1L << 30);

            Assert.That(read.AsSpan().SequenceEqual(large), Is.True);
        }

        [Test]
        public void TheCopyAPackedFileSeeksInLeavesNothingBehind()
        {
            using var files = SongFiles.OpenArchive(Archive("copy.rtm", ("video.mp4", "0123456789")));
            string copy;
            using (var stream = (FileStream)files.Find("video.mp4")!.OpenSeekable(Ample))
            {
                copy = stream.Name;
                // Windows removes it when it is closed, even for a game that is killed; elsewhere it has no name at all.
                Assert.That(File.Exists(copy), Is.EqualTo(OperatingSystem.IsWindows()));
                Assert.That(stream.Length, Is.EqualTo(10));
            }

            Assert.That(File.Exists(copy), Is.False);
        }

        [Test]
        public void AFolderInsideAnArchiveIsASongOfItsOwn()
        {
            string pack = Archive("pack.rtm", ("top.txt", "top"), ("One/a.txt", "one"), ("One/art/bg.png", "picture"), ("Two/a.txt", "two"));
            using var files = SongFiles.OpenArchive(pack, "One");

            Assert.Multiple(() =>
            {
                Assert.That(files.Name, Is.EqualTo("One"));
                Assert.That(files.Names, Is.EqualTo(new[] { "a.txt", "art/bg.png" }));
                Assert.That(Text(files.Find("a.txt")!), Is.EqualTo("one"));
                Assert.That(Text(files.FindByFileName("BG.png")!), Is.EqualTo("picture"));
            });
            Assert.That(() => SongFiles.OpenArchive(pack, "../One"), Throws.ArgumentException);
        }

        [TestCase(false, TestName = "a file of a folder over the limit is refused")]
        [TestCase(true, TestName = "a file of an archive over the limit is refused")]
        public void AFileOverTheLimitIsRefusedEveryWay(bool packed)
        {
            using var files = packed
                ? SongFiles.OpenArchive(Archive("big.rtm", ("big.wav", "0123456789"), ("small.wav", "01")))
                : SongFiles.OpenFolder(Folder("big", ("big.wav", "0123456789"), ("small.wav", "01")));
            SongFile big = files.Find("big.wav")!;

            Assert.Multiple(() =>
            {
                Assert.That(() => big.ReadAll(9), Throws.TypeOf<InvalidDataException>().With.Message.StartsWith("ERR_SONG_FILE_TOO_LARGE"));
                Assert.That(() => big.OpenRead(9), Throws.TypeOf<InvalidDataException>());
                Assert.That(() => big.OpenSeekable(9), Throws.TypeOf<InvalidDataException>());
                Assert.That(big.ReadAll(10), Has.Length.EqualTo(10));
                Assert.That(Text(files.Find("small.wav")!), Is.EqualTo("01"));
            });
        }

        [Test]
        public void ABrokenEntryIsRefusedAndTheOthersAreRead()
        {
            string archive = Archive("broken.osz", ("broken.wav", new string('a', 500)), ("good.wav", "good"));
            ZipDamage.BreakData(archive, "broken.wav");
            using var files = SongFiles.OpenArchive(archive);

            Assert.That(() => files.Find("broken.wav")!.ReadAll(Ample), Throws.TypeOf<InvalidDataException>());
            Assert.That(Text(files.Find("good.wav")!), Is.EqualTo("good"));
        }

        [Test]
        public void AnEntryThatEndsBeforeTheSizeItStatesIsRefused()
        {
            string archive = Archive("short.osz", ("short.wav", new string('a', 500)));
            ZipDamage.StateSize(archive, "short.wav", 900);
            using var files = SongFiles.OpenArchive(archive);
            SongFile file = files.Find("short.wav")!;

            Assert.That(() => file.ReadAll(Ample), Throws.TypeOf<InvalidDataException>().With.Message.StartsWith("ERR_SONG_FILE_DAMAGED"));
            Assert.That(() =>
            {
                using var stream = file.OpenRead(Ample);
                stream.CopyTo(Stream.Null);
            }, Throws.TypeOf<InvalidDataException>());
        }

        [Test]
        public void NothingIsUnpackedPastTheSizeAnEntryStates()
        {
            string archive = Archive("long.osz", ("long.wav", new string('a', 500)));
            ZipDamage.StateSize(archive, "long.wav", 100);
            using var files = SongFiles.OpenArchive(archive);

            Assert.That(files.Find("long.wav")!.ReadAll(Ample), Has.Length.EqualTo(100));
        }

        [Test]
        public void OneOpenedArchiveServesEveryFileWhileAnotherProgramDeletesIt()
        {
            var entries = Enumerable.Range(0, 300).Select(i => (Name: $"sound{i}.wav", Text: $"bytes {i}")).ToArray();
            string archive = Archive("many.osz", entries);
            using var files = SongFiles.OpenArchive(archive);

            // Nothing can read the archive by its path from here on.
            File.Delete(archive);

            Assert.That(entries.Select(e => Text(files.Find(e.Name)!)), Is.EqualTo(entries.Select(e => e.Text)));
        }

        // Windows refuses these when the first handle does not share; elsewhere another .NET program can always do them.
        [Test]
        public void AnOpenedSongCanBeWrittenAndDeletedByAnotherProgram()
        {
            string folder = Folder("shared", ("kick.wav", "first"));
            string path = Path.Combine(folder, "kick.wav");
            string archive = Archive("shared.osz", ("kick.wav", "kick"));
            using var disk = SongFiles.OpenFolder(folder);
            using var packed = SongFiles.OpenArchive(archive);
            using var open = disk.Find("kick.wav")!.OpenSeekable(Ample);

            foreach (string held in new[] { path, archive })
            {
                Assert.That(() =>
                {
                    using var other = new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
                    other.Position = other.Length;
                    other.WriteByte((byte)'!');
                }, Throws.Nothing, held);
                Assert.That(() => File.Delete(held), Throws.Nothing, held);
            }
        }

        [TestCase(false, TestName = "a file of a folder can be read with seeking")]
        [TestCase(true, TestName = "a file of an archive can be read with seeking")]
        public void ASeekableStreamOutlivesTheSongItCameFrom(bool packed)
        {
            var files = packed
                ? SongFiles.OpenArchive(Archive("video.rtm", ("video.mp4", "0123456789")))
                : SongFiles.OpenFolder(Folder("video", ("video.mp4", "0123456789")));
            using var stream = files.Find("video.mp4")!.OpenSeekable(Ample);
            files.Dispose();

            stream.Seek(-3, SeekOrigin.End);
            var end = new byte[3];
            stream.ReadExactly(end);
            stream.Position = 0;

            Assert.That(Encoding.UTF8.GetString(end), Is.EqualTo("789"));
            Assert.That(stream.ReadByte(), Is.EqualTo('0'));
            Assert.That(() => files.Find("video.mp4"), Throws.TypeOf<ObjectDisposedException>());
        }

        [Test]
        public void AnOszArchiveMayHoldNamesThatDifferInCaseButNotTheSameNameTwice()
        {
            string cases = Archive("cases.osz", ("bg.jpg", "lower"), ("BG.jpg", "upper"));
            string twice = Archive("twice.osz", ("bg.jpg", "one"), ("bg.jpg", "two"));
            string unsafeName = Archive("unsafe.osz", ("../evil.osu", "evil"));

            using (var files = SongFiles.OpenArchive(cases))
                Assert.That(Text(files.Find("BG.jpg")!), Is.EqualTo("upper"));
            Assert.That(() => SongFiles.OpenArchive(twice),
                Throws.TypeOf<InvalidDataException>().With.Message.StartsWith("ERR_IMPORT_DUPLICATE_ENTRY"));
            Assert.That(() => SongFiles.OpenArchive(unsafeName),
                Throws.TypeOf<InvalidDataException>().With.Message.StartsWith("ERR_IMPORT_PATH_TRAVERSAL"));
            Assert.That(() => SongFiles.OpenArchive(cases, maxUnpackedBytes: 8),
                Throws.TypeOf<InvalidDataException>().With.Message.StartsWith("ERR_IMPORT_SIZE_EXCEEDED"));
        }

        [Test]
        public void APackageIsOpenedByItsRulesWithoutUnpackingAnything()
        {
            string path = Path.Combine(root, "song.ortm");
            using (var package = PackageArchive.Create())
            {
                package.SetEntry("audio.ogg", Encoding.UTF8.GetBytes(new string('a', 500)));
                package.SetEntry("map.cbor", Encoding.UTF8.GetBytes("map"));
                package.Save(path);
            }
            ZipDamage.BreakData(path, "audio.ogg");

            using (var files = SongFiles.OpenArchive(path))
                Assert.That(Text(files.Find("map.cbor")!), Is.EqualTo("map"));

            // A plain zip lacks the flag that packages require on every entry.
            string plain = Archive("plain.ortm", ("map.cbor", "map"));
            Assert.That(() => SongFiles.OpenArchive(plain),
                Throws.TypeOf<InvalidDataException>().With.Message.StartsWith("ERR_PACKAGE_ENTRY_UTF8_FLAG_MISSING"));
        }
    }
}
