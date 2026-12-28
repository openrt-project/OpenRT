using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Formats;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// Links in a song folder whose text does not name the place a folder really lies at: the added folder is itself a link,
    /// a link is written relative to a folder that was reached through another link, or passes through one, or leads to the
    /// top of the disk. Each real folder is searched once all the same, so every song is listed once and the search ends.
    /// </summary>
    [TestFixture]
    public class SongFolderLinkTests
    {
        private TestLibraryFolder folder = null!;

        [SetUp]
        public void SetUp() => folder = new TestLibraryFolder();

        [TearDown]
        public void TearDown() => folder.Dispose();

        private static void Link(string link, string target)
        {
            try
            {
                Directory.CreateSymbolicLink(link, target);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Assert.Ignore("This system does not let the test make a link: " + ex.Message);
            }
        }

        private static IEnumerable<string> Walk(string added, Func<DirectoryInfo, IEnumerable<DirectoryInfo>>? list = null) =>
            ExternalFolderChartSource.WalkChartFolders(added, ChartImporterRegistry.Default, skipped: null, list);

        // The songs lie on another drive, and the folder the player added is a link to them.
        private void PutTheSongFolderOnADrive()
        {
            string songs = Path.Combine(folder.Root, "drive", "songs");
            Directory.CreateDirectory(Path.GetDirectoryName(songs)!);
            Directory.Move(folder.External, songs);
            Link(folder.External, songs);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ASongAlsoLinkedToFromAFavoritesFolderIsListedOnce(bool addedFolderIsALink)
        {
            if (addedFolderIsALink) PutTheSongFolderOnADrive();
            string song = folder.OsuFolder(Path.Combine("pack", "song"), "Once");
            Directory.CreateDirectory(Path.Combine(folder.External, "favorites"));
            Link(Path.Combine(folder.External, "favorites", "song"), Path.Combine("..", "pack", "song"));

            Assert.That(Walk(folder.External).ToList(), Is.EqualTo(new[] { song }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LinksThatLeadBackUpEndTheSearch(bool addedFolderIsALink)
        {
            if (addedFolderIsALink) PutTheSongFolderOnADrive();
            for (int i = 1; i <= 3; i++)
            {
                folder.OsuFolder(Path.Combine($"pack-{i}", "song"), $"Song {i}");
                Link(Path.Combine(folder.External, $"pack-{i}", "all"), "..");
            }

            // Cut off there, so that the test ends whatever the search does.
            int listed = Walk(folder.External).Take(20_000).Count();

            Assert.That(listed, Is.EqualTo(3), "one listing for each of the three songs");
        }

        // Two packs on two drives, each with a link to the folder beside it. The links are written alike and lead to two
        // folders.
        [Test]
        public void TwoFoldersWhoseLinksAreWrittenAlikeAreBothSearched()
        {
            for (int i = 1; i <= 2; i++)
            {
                string drive = Path.Combine(folder.Root, $"drive-{i}");
                Directory.CreateDirectory(Path.Combine(drive, "pack"));
                Directory.CreateDirectory(Path.Combine(drive, "extra"));
                Directory.Move(folder.OsuFolder("made", $"Extra {i}"), Path.Combine(drive, "extra", $"song-{i}"));
                Link(Path.Combine(drive, "pack", "more"), Path.Combine("..", "extra"));
                Link(Path.Combine(folder.External, $"pack-{i}"), Path.Combine(drive, "pack"));
            }

            Assert.That(Walk(folder.External).Select(path => Path.GetFileName(path)), Is.EquivalentTo(new[] { "song-1", "song-2" }));
        }

        // As where /home is a link to /var/home: one folder has two names, and links are written with either.
        [Test]
        public void AFolderLinkedToByBothOfItsNamesIsSearchedOnce()
        {
            string real = Path.Combine(folder.Root, "var", "home");
            Directory.CreateDirectory(Path.Combine(real, "pack"));
            Directory.Move(folder.OsuFolder("made", "Once"), Path.Combine(real, "pack", "song"));
            string named = Path.Combine(folder.Root, "home");
            Link(named, real);
            Link(Path.Combine(folder.External, "first"), Path.Combine(real, "pack"));
            Link(Path.Combine(folder.External, "second"), Path.Combine(named, "pack"));

            Assert.That(Walk(folder.External).ToList(), Is.EqualTo(new[] { Path.Combine(folder.External, "first", "song") }));
        }

        // Wine puts such a link beside every Windows program: "z:" is the whole disk.
        [Test]
        public void ALinkToTheTopOfTheDiskIsNotFollowed()
        {
            string song = folder.OsuFolder("song", "Once");
            string link = Path.Combine(folder.External, "z");
            Link(link, Path.GetPathRoot(folder.Root)!);
            var searched = new List<string>();
            List<string> found;
            try
            {
                found = Walk(folder.External, at =>
                {
                    searched.Add(at.FullName);
                    // The test must not search the disk it runs on.
                    return at.FullName == folder.External ? at.EnumerateDirectories() : Array.Empty<DirectoryInfo>();
                }).ToList();
            }
            finally
            {
                if (OperatingSystem.IsWindows()) Directory.Delete(link);
                else File.Delete(link);
            }

            Assert.That(found, Is.EqualTo(new[] { song }));
            Assert.That(searched, Is.EqualTo(new[] { folder.External }), "the folders whose folders were listed");
        }

        // ---------------------------------------------------------------- made-up folders

        // Where a path really leads: every link on the way is followed, not only the last one.
        private static string Real(string path)
        {
            string at = Path.GetPathRoot(path)!;
            var left = new Stack<string>(Parts(path[at.Length..]));
            for (int links = 0; left.TryPop(out string? part);)
            {
                if (part == ".") continue;
                if (part == "..")
                {
                    at = Path.GetDirectoryName(at) ?? at;
                    continue;
                }
                string next = Path.Join(at, part);
                if (new DirectoryInfo(next).LinkTarget is not { } target)
                {
                    at = next;
                    continue;
                }
                if (++links > 40) throw new IOException("a circle of links at " + next);
                // Windows takes ".." in a link as text, before it follows the links in front of it; Linux follows them first.
                if (OperatingSystem.IsWindows()) target = Path.GetFullPath(target, at);
                if (Path.IsPathRooted(target))
                {
                    at = Path.GetPathRoot(target)!;
                    target = target[at.Length..];
                }
                foreach (string piece in Parts(target)) left.Push(piece);
            }
            return at;
        }

        // The names in a path, last one first.
        private static List<string> Parts(string path)
        {
            var parts = path.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries).ToList();
            parts.Reverse();
            return parts;
        }

        // The songs that can be reached from a real folder, by the places they really lie at. As the search promises, a link
        // that leads to the added folder or above it is not followed, and no folder is looked for inside a song.
        private static List<string> SongsReached(string added)
        {
            var songs = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var next = new Queue<string>();
            next.Enqueue(added);
            while (next.TryDequeue(out string? at))
            {
                if (!seen.Add(at)) continue;
                if (File.Exists(Path.Combine(at, "chart.osu")))
                {
                    songs.Add(at);
                    continue;
                }
                foreach (var below in new DirectoryInfo(at).EnumerateDirectories())
                {
                    string real = Real(below.FullName);
                    bool leadsUp = below.LinkTarget != null && (added + Path.DirectorySeparatorChar).StartsWith(real + Path.DirectorySeparatorChar, StringComparison.Ordinal);
                    if (!leadsUp) next.Enqueue(real);
                }
            }
            songs.Sort(StringComparer.Ordinal);
            return songs;
        }

        // Small ones first, so that the first that fails is about the smallest.
        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void EverySongIsListedOnceWhereverTheLinksOfAMadeUpFolderLead(bool addedFolderIsALink, bool linksAreRelative)
        {
            var random = new Random(286);
            string home = Real(folder.Root);
            for (int round = 0; round < 120; round++)
            {
                string root = Path.Combine(home, $"round-{round}");
                string added = Path.Combine(root, "added");
                string inside = addedFolderIsALink ? Path.Combine(root, "drive", "songs") : added;
                string elsewhere = Path.Combine(root, "elsewhere");
                Directory.CreateDirectory(inside);
                Directory.CreateDirectory(elsewhere);
                if (addedFolderIsALink) Link(added, inside);

                var folders = new List<string> { inside, elsewhere };
                var songs = new List<string>();
                var made = new List<string> { addedFolderIsALink ? "added -> " + inside[root.Length..] : "added is a folder" };
                int parts = 2 + round / 15;
                for (int i = 0; i < parts; i++)
                {
                    string parent = folders[random.Next(folders.Count)];
                    string part = Path.Combine(parent, $"n{i}");
                    int kind = random.Next(3);
                    if (kind == 2)
                    {
                        var targets = folders.Concat(songs).ToList();
                        string target = targets[random.Next(targets.Count)];
                        string text = linksAreRelative ? Path.GetRelativePath(parent, target) : target;
                        Link(part, text);
                        made.Add($"{part[root.Length..]} -> {(linksAreRelative ? text : target[root.Length..])}");
                        continue;
                    }
                    Directory.CreateDirectory(part);
                    if (kind == 0) folders.Add(part);
                    else
                    {
                        File.WriteAllText(Path.Combine(part, "chart.osu"), "");
                        songs.Add(part);
                    }
                    made.Add($"{part[root.Length..]} is a {(kind == 0 ? "folder" : "song")}");
                }

                var listed = Walk(added).Take(200).ToList();
                var reallyListed = listed.Select(Real).Order(StringComparer.Ordinal).ToList();

                Assert.That(reallyListed, Is.EqualTo(SongsReached(inside)),
                    $"round {round}:\n{string.Join("\n", made)}\nlisted: {string.Join(", ", listed.Take(20).Select(path => path[root.Length..]))}");
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
