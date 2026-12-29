using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Replay;
using OpenRT.Library;
using OpenRT.Timing;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// A play keeps its chart, its music and its clock, whatever a search, an order, ratings or a reading of the library
    /// bring meanwhile. Back on song select the rows are those asked for, and the chart played is still chosen.
    /// </summary>
    [TestFixture]
    public class LibraryDuringPlayTests
    {
        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        private string root = null!;
        private LibraryGameRig rig = null!;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            canvas?.Dispose();
            canvas = null;
        }

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-during-play-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            File.WriteAllBytes(Music, KeySoundTestKit.Wave(new short[8000 * 60], rate: 8000));
            rig = new LibraryGameRig(root);
        }

        [TearDown]
        public void TearDown()
        {
            UiBusy.Track(null);
            rig.Call("WaitForPendingReplaySaves");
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

        // ---------------------------------------------------------------- the library

        private string Music => Path.Combine(root, "music.wav");

        // Titles are in the order of the numbers. The first note comes so late that no test ever reaches it.
        private BeatmapSet Song(int number)
        {
            var set = new BeatmapSet
            {
                Meta = new BeatmapMeta
                {
                    SongName = $"Invented {number:00}",
                    ArtistName = "Artist",
                    Mapper = number > 5 ? "Somebody" : "Nobody",
                    Bpm = 120,
                    PreviewTime = TimeSpan.FromSeconds(24)
                },
                SetKey = $"play-{number:00}",
                ArchivePath = Path.Combine(root, $"play-{number:00}.rtm"),
                AudioFilePath = Music
            };
            var chart = new BeatmapDifficulty
            {
                ParentSet = set,
                Name = "Normal",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 8.0,
                ChartHash = number.ToString("x64"),
                IsLoaded = true,
                TimingPoints = new List<TimingPoint> { new() { Time = TimeSpan.Zero, Bpm = 120.0 } }
            };
            foreach (var (lane, seconds) in new[] { (0, 3600), (3, 3630) })
            {
                chart.Notes.Add(new HitNote
                {
                    Column = (byte)lane,
                    StartTime = TimeSpan.FromSeconds(seconds),
                    EndTime = TimeSpan.FromSeconds(seconds),
                    TypeString = "tap"
                });
            }
            set.Difficulties.Add(chart);
            return set;
        }

        // Five songs, then three by another mapper; each call reads them into new objects.
        private List<BeatmapSet> Songs() => Enumerable.Range(1, 8).Select(Song).ToList();

        private object MadeReady(List<BeatmapSet> sets) => rig.Call("PrepareLibrary", rig.Get<int>("libraryScan"), sets, false, false)!;

        // ---------------------------------------------------------------- the game

        private ChartList List => rig.Get<ChartList>("chartList");

        private string[] Listed => List.Items.Select(item => item.Set.SetKey).ToArray();

        private ScreenState Screen => rig.Get<ScreenState>("currentScreen");

        private bool SelectionPending => (bool)rig.Call("get_SelectionPending")!;

        // All that a play goes by.
        private (ScreenState Screen, BeatmapSet? Set, BeatmapDifficulty? Chart, object? Music, object? Clock, LeadInClock? LeadIn, object? Marks) PlayNow => (
            Screen, rig.Get<BeatmapSet?>("currentBeatmapSet"), rig.Get<BeatmapDifficulty?>("currentDifficulty"), rig.Get<object?>("currentTrack"),
            rig.Get<object?>("songClock"), rig.Get<LeadInClock?>("leadIn"), rig.Get<object?>("gameplayMarks"));

        private void TickUntil(Func<bool> condition, string what) => HangGuard.Until(() =>
        {
            rig.Tick();
            return condition();
        }, what);

        // The library with one song chosen and its music playing.
        private List<BeatmapSet> ChosenAmongSongs(int number)
        {
            var songs = Songs();
            rig.Call("ShowLibrary", MadeReady(songs));
            List.Select(songs[number - 1], songs[number - 1].Difficulties[0]);
            TickUntil(() => !SelectionPending, "the chosen song to be loaded");
            if (rig.Get<object?>("currentTrack") == null) Assert.Ignore("BASS audio device not available in this test environment");
            return songs;
        }

        private void Type(string query)
        {
            rig.Set("searchQuery", query);
            rig.Call("SearchChanged", true);
        }

        private void SortBy(SortMode sort)
        {
            rig.Set("searchSort", sort);
            rig.Call("SearchChanged", true);
        }

        // Runs the search that is due, whose answer the list has not taken yet.
        private void SearchWithoutAnswer()
        {
            rig.Call("UpdateSearch");
            HangGuard.Wait("the search", rig.Get<Task>("searchTask"));
        }

        private void PressEnter()
        {
            List.ConfirmSelection();
            Assert.That((Screen, rig.Get<object?>("gameplayMarks") != null), Is.EqualTo((ScreenState.Gameplay, true)), "the play has begun");
        }

        // Gives everything that is under way the time to arrive: a search that is due, its answer, a library made ready again
        // and the music of a chart chosen by them.
        private void LetEverythingArrive()
        {
            for (int i = 0; i < 4; i++)
            {
                rig.Tick();
                foreach (string work in new[] { "searchTask", "preparingAgain" })
                {
                    if (rig.Get<Task?>(work) is { } task) HangGuard.Wait(work, task);
                }
            }
            TickUntil(() => !SelectionPending, "music that is still to be loaded");
        }

        private void BackToSongSelect()
        {
            rig.Game.ReturnToSongSelect();
            LetEverythingArrive();
            TickUntil(() => rig.Get<int>("searchMatches") >= 0 && rig.Get<object?>("pendingLibrary") == null, "the search to be answered");
            Assert.That(Screen, Is.EqualTo(ScreenState.SongSelect));
        }

        // ---------------------------------------------------------------- a search

        // Enter comes before the typed search has run, or when it has run and its answer is on its way.
        [Test]
        public void ASearchAnsweredDuringAPlayLeavesThePlayAlone(
            [Values("somebody", "nobody", "nothing has this name")] string query, [Values] bool searchRan)
        {
            var songs = ChosenAmongSongs(3);
            Type(query);
            if (searchRan) SearchWithoutAnswer();
            PressEnter();
            var play = PlayNow;
            Assert.That(play.Chart, Is.SameAs(songs[2].Difficulties[0]), "Enter starts the chart chosen at that moment");

            LetEverythingArrive();
            Assert.That(PlayNow, Is.EqualTo(play));

            BackToSongSelect();
            Assert.That(Listed, Is.EqualTo(songs.Where(song => song.Meta.Mapper.Equals(query, StringComparison.OrdinalIgnoreCase)).Select(song => song.SetKey)));
            Assert.That(List.SelectedDifficulty, Is.SameAs(songs[2].Difficulties[0]));
            Assert.That((PlayNow.Chart, PlayNow.Music), Is.EqualTo((play.Chart, play.Music)), "its music plays on");
        }

        [Test]
        public void ASearchTypedAfterAPlayChoosesFromWhatItLists()
        {
            var songs = ChosenAmongSongs(3);
            Type("some");
            PressEnter();
            BackToSongSelect();
            Assert.That(List.SelectedSet, Is.SameAs(songs[2]));

            Type("somebody");
            LetEverythingArrive();

            Assert.That(List.SelectedSet, Is.SameAs(songs[5]));
        }

        [Test]
        public void AnOrderChangedJustBeforeAPlayIsShownAfterIt([Values] bool searchRan)
        {
            var songs = ChosenAmongSongs(3);
            SortBy(SortMode.Mapper);
            if (searchRan) SearchWithoutAnswer();
            var rows = List.Items;
            PressEnter();
            var play = PlayNow;

            LetEverythingArrive();
            Assert.That(PlayNow, Is.EqualTo(play));
            Assert.That(List.Items, Is.SameAs(rows), "a play keeps the list");

            BackToSongSelect();
            Assert.That(List.Items, Is.Not.SameAs(rows));
            Assert.That(Listed, Is.EquivalentTo(songs.Select(song => song.SetKey)));
            Assert.That(List.SelectedDifficulty, Is.SameAs(songs[2].Difficulties[0]));
        }

        // ---------------------------------------------------------------- a reading of the library

        // The reading makes a new object of every song. It was made ready before the player typed or changed the order, so it is
        // made ready again, and Enter comes first.
        [TestCase("")]
        [TestCase("somebody")]
        [TestCase("nobody")]
        [TestCase("nothing has this name")]
        public void SongsReadAnewDuringAPlayLeaveThePlayAlone(string query)
        {
            var songs = ChosenAmongSongs(3);
            var anew = Songs();
            var reading = MadeReady(anew);
            if (query.Length > 0) Type(query);
            else SortBy(SortMode.Mapper);
            rig.Call("ShowLibrary", reading);
            Assert.That(rig.Get<List<BeatmapSet>>("loadedBeatmaps"), Is.SameAs(songs), "the reading is made ready again");
            PressEnter();
            var play = PlayNow;

            LetEverythingArrive();
            Assert.That(PlayNow, Is.EqualTo(play));

            BackToSongSelect();
            Assert.That(rig.Get<List<BeatmapSet>>("loadedBeatmaps"), Is.SameAs(anew));
            Assert.That(List.Items, Has.Count.EqualTo(query switch { "" => 8, "somebody" => 3, "nobody" => 5, _ => 0 }));
            Assert.That(List.SelectedDifficulty, Is.SameAs(anew[2].Difficulties[0]));
        }

        // The new songs are shown and chosen, and the player changes the order before the music of the new object is there.
        [Test]
        public void APlayOfASongJustReadAnewKeepsItsClock()
        {
            ChosenAmongSongs(3);
            var anew = Songs();
            rig.Call("ShowLibrary", MadeReady(anew));
            SortBy(SortMode.Mapper);
            PressEnter();
            var play = PlayNow;
            Assert.That(play.Chart, Is.SameAs(anew[2].Difficulties[0]));

            LetEverythingArrive();

            Assert.That(PlayNow, Is.EqualTo(play));
        }

        [Test]
        public void AnotherSongIsChosenAfterAPlayWhoseSongIsGone()
        {
            var songs = ChosenAmongSongs(3);
            Type("somebody");
            PressEnter();
            var play = PlayNow;
            var without = songs.Where(song => song != songs[2]).ToList();
            rig.Call("Hand", MadeReady(without));

            LetEverythingArrive();
            Assert.That(PlayNow, Is.EqualTo(play));

            BackToSongSelect();
            Assert.That(List.SelectedSet, Is.SameAs(songs[5]));
        }

        // ---------------------------------------------------------------- pause, results and other plays

        [Test]
        public void APausedPlayIsLeftAlone()
        {
            ChosenAmongSongs(3);
            PressEnter();
            rig.Call("PausePlay");
            var play = PlayNow;
            Type("somebody");
            rig.Call("RatingDisplayChanged");

            LetEverythingArrive();
            Assert.That(PlayNow, Is.EqualTo(play));
            Assert.That((rig.Get<bool>("paused"), play.LeadIn!.Paused), Is.EqualTo((true, true)));

            rig.Call("ResumePlay");
            LetEverythingArrive();
            Assert.That(PlayNow, Is.EqualTo(play));
        }

        [Test]
        public void TheResultsAndPlayAgainKeepTheChart()
        {
            var songs = ChosenAmongSongs(3);
            Type("somebody");
            PressEnter();
            rig.Call("ShowResults");
            var results = PlayNow;
            Assert.That(results.Screen, Is.EqualTo(ScreenState.Results));

            LetEverythingArrive();
            Assert.That(PlayNow, Is.EqualTo(results));

            rig.Call("PerformResultsAction", PlayResult.RetryAction);
            TickUntil(() => Screen == ScreenState.Gameplay, "the play to be started again");
            var again = PlayNow;
            Assert.That(again.Chart, Is.SameAs(songs[2].Difficulties[0]));
            LetEverythingArrive();
            Assert.That(PlayNow, Is.EqualTo(again));

            BackToSongSelect();
            Assert.That(Listed, Has.Length.EqualTo(3));
            Assert.That(List.SelectedDifficulty, Is.SameAs(songs[2].Difficulties[0]));
        }

        [Test]
        public void AutoplayAndAWatchedReplayAreLeftAlone([Values] bool replay)
        {
            var songs = ChosenAmongSongs(3);
            if (!replay) Assert.That(rig.Get<ModManager>("modManager").ToggleMod("autoplay"), Is.True);
            Type("somebody");
            if (replay)
            {
                var player = new ReplayPlayer(LaneReplays.Late(songs[2], root, 5));
                rig.Call("BeginReplayGameplay", player, null, songs[2], songs[2].Difficulties[0], PlayStart.First);
            }
            else
            {
                PressEnter();
            }
            Assert.That(rig.Game.IsWatchingReplay, Is.EqualTo(replay));
            var play = PlayNow;

            LetEverythingArrive();
            Assert.That(PlayNow, Is.EqualTo(play));

            BackToSongSelect();
            Assert.That(Listed, Has.Length.EqualTo(3));
            Assert.That(List.SelectedDifficulty, Is.SameAs(songs[2].Difficulties[0]));
        }

        // ---------------------------------------------------------------- pictures

        // A picture is taken once nothing is under way, and the search stands still until the play is over.
        [Test]
        public void APictureOfAPlayDoesNotWaitForTheSearch()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            ChosenAmongSongs(3);
            Type("somebody");
            Assert.That(WaitsForTheSearch(), Is.True, "on song select");

            PressEnter();

            Assert.That(WaitsForTheSearch(), Is.False, "during a play");
        }

        private bool WaitsForTheSearch()
        {
            var tracker = new BusyTracker();
            UiBusy.Track(tracker);
            rig.Set("renderer", canvas!.Renderer);
            rig.Call("ReportPendingWork");
            rig.Set("renderer", null);
            UiBusy.Track(null);
            return tracker.TakeFrame().HasFlag(BusySource.Search);
        }
    }
}
