using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Library;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// The song the player chose while the library is read stays chosen, whatever the reading brings later.
    /// </summary>
    [TestFixture]
    public class LibraryChoiceTests
    {
        private string root = null!;
        private LibraryGameRig rig = null!;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-choice-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            rig = new LibraryGameRig(root);
        }

        [TearDown]
        public void TearDown()
        {
            rig.Dispose();
            HangGuard.Until(() =>
            {
                try
                {
                    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                    if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
                    return true;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    return false;
                }
            }, "the game to let go of its files");
        }

        // Titles are in the order of the numbers.
        private static BeatmapSet Song(int number)
        {
            var set = new BeatmapSet
            {
                Meta = new BeatmapMeta { SongName = $"Invented {number:00}", ArtistName = "Nobody", Mapper = "Nobody", Bpm = 120 },
                SetKey = $"choice-{number:00}",
                ArchivePath = $"charts/choice-{number:00}.rtm"
            };
            set.Difficulties.Add(new BeatmapDifficulty
            {
                ParentSet = set,
                Name = "Normal",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                ChartHash = $"choice-{number:00}",
                IsLoaded = true
            });
            return set;
        }

        private ChartList List => rig.Get<ChartList>("chartList");

        private List<BeatmapSet> Loaded => rig.Get<List<BeatmapSet>>("loadedBeatmaps");

        private void TickUntil(Func<bool> condition, string what) => HangGuard.Until(() =>
        {
            rig.Tick();
            return condition();
        }, what);

        private void Portion(List<BeatmapSet> sets) =>
            rig.Call("ShowLibrary", rig.Call("PrepareLibrary", rig.Get<int>("libraryScan"), sets, false, false));

        private bool SearchAnswered() => rig.Get<int>("searchMatches") >= 0 && double.IsNaN(rig.Get<double>("searchDueMs"))
            && rig.Get<Task?>("searchTask") is null or { IsCompleted: true } && rig.Get<object?>("pendingSearchResult") == null;

        private void Search(string query)
        {
            rig.Set("searchQuery", query);
            rig.Call("SearchChanged", true);
            TickUntil(SearchAnswered, "the search to be answered");
        }

        // The last song is a newer copy of the eleventh, as with an older and a newer download of one map.
        [Test]
        public void TheChosenSongStaysChosenWhenANewerCopyOfItIsReadLater()
        {
            using var go = new ManualResetEventSlim();
            var day = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var source = new InventedSource(songs: 200, charts: 1)
            {
                Copy = number => (number == 10 || number == 199) ? ("twice", day.AddDays(number)) : ($"invented-{number:D5}", day),
                Reading = number =>
                {
                    if (number >= 100) go.Wait(HangGuard.Limit);
                }
            };
            rig.Set("songLibrary", new SongLibrary(root, rig.Store) { Sources = () => new SongSource[] { source }, Readers = 2 });
            rig.Call("DiscoverBeatmaps");
            TickUntil(() => List.Items.Any(item => item.Set.SetKey == "twice"), "the first songs");
            var chosen = List.Items.First(item => item.Set.SetKey == "twice");
            List.Select(chosen.Set, chosen.Difficulty);

            go.Set();
            TickUntil(() => !rig.Get<bool>("libraryLoading"), "the rest to be read");

            Assert.That(Loaded.Single(set => set.SetKey == "twice").Meta.SongName, Is.EqualTo("Invented Song 00199"), "the newer copy is listed");
            Assert.That(List.SelectedSet?.SetKey, Is.EqualTo("twice"));
        }

        // The player looks for a song that is not read yet: the list is empty and the chosen song plays on.
        [Test]
        public void TheChosenSongStaysChosenWhenAPortionBringsTheFirstMatchOfASearch()
        {
            var songs = new[] { 1, 2, 4, 5, 7 }.Select(Song).ToList();
            Portion(songs.Take(4).ToList());
            List.Select(songs[2], songs[2].Difficulties[0]);
            Search("Invented 07");
            Assert.That(List.Items, Is.Empty);
            Assert.That(List.SelectedDifficulty, Is.SameAs(songs[2].Difficulties[0]), "a search without a match leaves the choice");

            Portion(songs);

            Assert.That(List.Items.Select(item => item.Set), Is.EqualTo(new[] { songs[4] }));
            Assert.That(List.SelectedDifficulty, Is.SameAs(songs[2].Difficulties[0]));
        }

        // The one match is replaced by a newer copy, so that the row the list held is gone.
        [Test]
        public void TheChosenSongStaysChosenWhenTheOnlyMatchOfASearchIsReplaced()
        {
            var songs = new[] { 1, 2, 4, 5, 7 }.Select(Song).ToList();
            Portion(songs.Take(4).ToList());
            List.Select(songs[2], songs[2].Difficulties[0]);
            Search("Invented 07");
            Portion(songs);
            var newer = Song(7);
            newer.ArchivePath = "charts/newer.rtm";

            Portion(songs.Take(4).Append(newer).ToList());

            Assert.That(List.Items.Select(item => item.Set), Is.EqualTo(new[] { newer }));
            Assert.That(List.SelectedDifficulty, Is.SameAs(songs[2].Difficulties[0]));
        }

        // A search typed a moment ago chooses from what it lists, also when a portion brings the answer.
        [Test]
        public void ASearchAnsweredByAPortionChoosesFromWhatItLists()
        {
            var songs = new[] { 1, 2, 4, 5, 7 }.Select(Song).ToList();
            Portion(songs.Take(4).ToList());
            List.Select(songs[2], songs[2].Difficulties[0]);
            rig.Set("searchQuery", "Invented 07");
            rig.Call("SearchChanged", false);

            Portion(songs);

            Assert.That(List.SelectedDifficulty, Is.SameAs(songs[4].Difficulties[0]));
        }

        [Test]
        public void TheChosenSongStaysChosenWhenItsNewerCopyNamesItsChartsAnew()
        {
            var songs = new[] { 1, 2, 4, 5 }.Select(Song).ToList();
            Portion(songs);
            List.Select(songs[2], songs[2].Difficulties[0]);
            var newer = Song(4);
            newer.ArchivePath = "charts/newer.rtm";
            newer.Difficulties[0].Name = "Renamed";
            newer.Difficulties[0].ChartHash = "choice-renamed";

            Portion(songs.Select(song => song.SetKey == newer.SetKey ? newer : song).ToList());

            Assert.That(List.SelectedDifficulty, Is.SameAs(newer.Difficulties[0]));
        }
    }
}
