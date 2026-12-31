using System.Reflection;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Localization;
using OpenRT.Tests.Localization;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The music screen's list, focus and keyboard, without a renderer.</summary>
    [TestFixture]
    public class MusicScreenTests
    {
        private MusicTestLibrary library = null!;
        private MusicPlayer player = null!;
        private MusicScreen screen = null!;
        private List<BeatmapSet> sets = null!;
        private readonly List<string> asked = new();
        private Action? undo;
        private float volume;

        [SetUp]
        public void SetUp()
        {
            library = new MusicTestLibrary();
            sets = library.Songs("Alpha", "Bravo", "Charlie Delta");
            asked.Clear();
            undo = null;
            volume = 0.5f;
            Open(sets);
        }

        [TearDown]
        public void TearDown()
        {
            player.Dispose();
            library.Dispose();
        }

        private void Open(IReadOnlyList<BeatmapSet> songs)
        {
            player = library.Loaded(songs);
            screen = new MusicScreen(new MusicScreenEnvironment
            {
                Player = player,
                Volume = () => volume,
                SetVolume = v => volume = v,
                ToggleMute = () => asked.Add("mute"),
                OpenRail = entry => asked.Add($"rail {entry}"),
                Import = () => asked.Add("import"),
                PlayMap = song => asked.Add($"play {song.Set.SetKey}"),
                Cleared = action => undo = action,
                Closed = () => asked.Add("closed"),
                Background = work => work()
            });
            screen.Open();
        }

        private void Press(Key key, ModifierKeys modifiers = ModifierKeys.None)
        {
            screen.HandleKey(key, modifiers);
            player.Update(0);
            screen.Publish();
        }

        private void Type(string text)
        {
            foreach (char character in text) screen.HandleText(character);
            screen.Publish();
        }

        // The library read again, as after an import.
        private void Reload(IReadOnlyList<BeatmapSet> songs)
        {
            player.LibraryLoaded(songs, everyFolderPresent: true);
            player.Update(0);
            screen.Publish();
        }

        // A screen whose worker work waits until the test runs it.
        private Queue<Action> OpenWithHeldWork()
        {
            var work = new Queue<Action>();
            screen.Close();
            screen = new MusicScreen(new MusicScreenEnvironment { Player = player, Background = work.Enqueue });
            screen.Open();
            return work;
        }

        private MusicViewModel Model
        {
            get
            {
                var published = typeof(MusicScreen).GetField("published", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(screen)!;
                return (MusicViewModel)published.GetType().GetProperty("Model")!.GetValue(published)!;
            }
        }

        private void TabTo(MusicFocus focus)
        {
            for (int i = 0; i < 40 && screen.Focus != focus; i++) Press(Key.Tab);
            Assert.That(screen.Focus, Is.EqualTo(focus), "Tab reaches it");
        }

        [Test]
        public void TheSummaryIsWordedWhenTheModelIsBuilt()
        {
            string before = Model.Summary;
            using var folder = new TextFolder();
            folder.Write("en", "music",
                "music-songs-total-minutes = { $songs } in { $minutes }, anew\nmusic-songs-total-hours = { $songs } in { $hours }, anew\n");
            using var used = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }));

            // Another tab builds the model again from the same library.
            screen.SelectSet(MusicSet.Liked);
            screen.Publish();

            Assert.That(Model.Summary, Does.EndWith("anew").And.Not.EqualTo(before));
        }

        [Test]
        public void TheListHasTheFocusAndEnterPlaysTheSelectedRow()
        {
            Press(Key.Down);
            Press(Key.Enter);

            Assert.That((screen.Focus, player.CurrentKey, player.IsListening), Is.EqualTo((MusicFocus.List, "Bravo", true)));
        }

        [Test]
        public void SpaceTogglesPlaybackFromEverywhereButTheSearchBox()
        {
            Press(Key.Enter);
            Assume.That(player.Deck, Is.EqualTo(MusicDeck.Playing));

            Press(Key.Space);
            Assert.That(player.Deck, Is.EqualTo(MusicDeck.Paused));
            Type(" ");
            Assert.That(screen.Query, Is.Empty, "the space the key types is not search text");

            TabTo(MusicFocus.Repeat);
            Press(Key.Space);
            Assert.That((player.Deck, player.Queue.Repeat), Is.EqualTo((MusicDeck.Playing, RepeatMode.All)), "Space plays; Enter presses a button");

            TabTo(MusicFocus.Search);
            Press(Key.Space);
            Type("charlie ");
            Assert.That((screen.Query, player.Deck), Is.EqualTo(("charlie ", MusicDeck.Playing)));
        }

        [Test]
        public void TypingSearchesFromTheListAndEscClearsBeforeItCloses()
        {
            Type("delta");

            Assert.That(screen.Focus, Is.EqualTo(MusicFocus.Search));
            Assert.That(screen.Rows.Select(r => r.Key), Is.EqualTo(new[] { "Charlie Delta" }));

            Press(Key.BackSpace);
            Assert.That(screen.Query, Is.EqualTo("delt"));
            Assert.That(screen.HandleKey(Key.Escape, ModifierKeys.None), Is.True);
            screen.Publish();
            Assert.That((screen.Query, screen.Rows.Count), Is.EqualTo(("", 3)));
            Assert.That(screen.HandleKey(Key.Escape, ModifierKeys.None), Is.False, "left to the layer, which closes the screen");
        }

        [Test]
        public void TheRowsButtonsLikeAndQueueTheSong()
        {
            Press(Key.Right);
            Press(Key.Enter);
            Press(Key.Right);
            Press(Key.Enter);

            Assert.That(player.IsLiked("Alpha"), Is.True);
            Assert.That(player.Queue.UpNext, Is.EqualTo(new[] { "Alpha" }));
            Assert.That(player.IsListening, Is.False, "neither starts the song");
        }

        [Test]
        public void UpNextCanBeReorderedRemovedClearedAndBroughtBack()
        {
            player.Add("Alpha");
            player.Add("Bravo");
            player.Add("Charlie Delta");
            screen.Publish();
            TabTo(MusicFocus.Queue);

            Press(Key.Down, ModifierKeys.Control);
            Assert.That(player.Queue.UpNext, Is.EqualTo(new[] { "Bravo", "Alpha", "Charlie Delta" }));
            Assert.That(screen.SelectedQueueRow, Is.EqualTo(1), "the focus goes with the song");

            Press(Key.Delete);
            Assert.That(player.Queue.UpNext, Is.EqualTo(new[] { "Bravo", "Charlie Delta" }));

            TabTo(MusicFocus.Clear);
            Press(Key.Enter);
            Assert.That(player.Queue.UpNext, Is.Empty);
            Assert.That(screen.FocusOrder(), Does.Not.Contain(MusicFocus.Queue));

            undo!();
            Assert.That(player.Queue.UpNext, Is.EqualTo(new[] { "Bravo", "Charlie Delta" }));
            player.Clear();
            Press(Key.Z, ModifierKeys.Control);
            Assert.That(player.Queue.UpNext, Has.Count.EqualTo(2));
        }

        [Test]
        public void EveryControlIsReachedByTabAndActsFromTheKeyboard()
        {
            Press(Key.Enter);
            Assume.That(player.Deck, Is.EqualTo(MusicDeck.Playing));
            player.Add("Bravo");
            screen.Publish();

            Assert.That(screen.FocusOrder(), Is.EquivalentTo(Enum.GetValues<MusicFocus>().Except(new[] { MusicFocus.Import })));

            TabTo(MusicFocus.PlayMap);
            Press(Key.Enter);
            TabTo(MusicFocus.Like);
            Press(Key.Enter);
            TabTo(MusicFocus.Seek);
            Press(Key.Right);
            Assert.That(player.PositionMs, Is.EqualTo(5000).Within(1500));
            TabTo(MusicFocus.Shuffle);
            Press(Key.Enter);
            TabTo(MusicFocus.Next);
            Press(Key.Enter);
            Assert.That(player.CurrentKey, Is.EqualTo("Bravo"));
            TabTo(MusicFocus.Previous);
            Press(Key.Enter);
            Assert.That(player.CurrentKey, Is.EqualTo("Alpha"));
            TabTo(MusicFocus.Speed);
            Press(Key.Right);
            TabTo(MusicFocus.Mute);
            Press(Key.Enter);
            TabTo(MusicFocus.Volume);
            Press(Key.Right);
            TabTo(MusicFocus.PlayPause);
            Press(Key.Enter);

            Assert.That(asked, Is.EqualTo(new[] { "play Alpha", "mute" }));
            Assert.That((player.IsLiked("Alpha"), player.Queue.Shuffle, player.Speed, player.Deck),
                Is.EqualTo((true, true, 1.1, MusicDeck.Paused)));
            Assert.That(volume, Is.EqualTo(0.55f).Within(1e-4f));
        }

        [Test]
        public void TheSetsSortAndShuffleAllFollowTheKeyboard()
        {
            player.ToggleLike("Bravo");
            Press(Key.Tab, ModifierKeys.Control);
            Assert.That((screen.Set, screen.Rows.Single().Key), Is.EqualTo((MusicSet.Liked, "Bravo")));
            Press(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift);

            TabTo(MusicFocus.Sort);
            Press(Key.Enter);
            Press(Key.Enter);
            Press(Key.Enter);
            Press(Key.Enter);
            Assert.That(screen.Set, Is.EqualTo(MusicSet.AllSongs));

            TabTo(MusicFocus.ShuffleAll);
            Press(Key.Enter);
            Assert.That((player.IsListening, player.Queue.Shuffle, player.Queue.UpNext.Count), Is.EqualTo((true, true, 2)));
        }

        [Test]
        public void TheFocusStaysOnItsQueuedSongWhenTheOneAboveItStarts()
        {
            screen.Close();
            Open(library.Songs("Alpha", "Bravo", "Charlie", "Delta"));
            foreach (string key in new[] { "Alpha", "Bravo", "Charlie", "Delta" }) player.Add(key);
            screen.Publish();
            TabTo(MusicFocus.Queue);
            Press(Key.Down);

            // Takes the first queued song out of Up next, as the end of a song does.
            player.Next();
            player.Update(0);
            screen.Publish();
            Assert.That(screen.SelectedQueueRow, Is.Zero);
            Press(Key.Delete);

            Assert.That(player.Queue.UpNext, Is.EqualTo(new[] { "Charlie", "Delta" }));
        }

        [Test]
        public void TheSelectedRowStaysOnItsSongWhenTheListIsMadeAgain()
        {
            Press(Key.Down);

            Reload(sets.Append(library.Song("Aardvark")).ToList());

            Assert.That((screen.SelectedRow, screen.Rows[screen.SelectedRow].Key), Is.EqualTo((2, "Bravo")));
            Press(Key.Enter);
            Assert.That(player.CurrentKey, Is.EqualTo("Bravo"));
        }

        [Test]
        public void EnterWaitsForTheRowsOfWhatWasTyped()
        {
            var work = OpenWithHeldWork();
            Type("bra");

            Press(Key.Enter);
            Assert.That(player.IsListening, Is.False, "the rows still shown are not the search's");

            while (work.TryDequeue(out var next)) next();
            screen.Publish();
            player.Update(0);
            Assert.That(player.CurrentKey, Is.EqualTo("Bravo"));
        }

        [Test]
        public void ShuffleAllWaitsForTheRowsOfWhatWasTyped()
        {
            var work = OpenWithHeldWork();
            Type("delta");
            TabTo(MusicFocus.ShuffleAll);

            Press(Key.Enter);
            Assert.That(player.IsListening, Is.False);

            while (work.TryDequeue(out var next)) next();
            screen.Publish();
            player.Update(0);
            Assert.That((player.CurrentKey, player.Queue.UpNext.Count), Is.EqualTo(("Charlie Delta", 0)));
        }

        [Test]
        public void ASearchFinishedIsNotLostToAnOlderOneFinishingAfterIt()
        {
            var work = OpenWithHeldWork();
            Type("l");
            Type("p");
            Assert.That(work, Has.Count.EqualTo(2));
            var older = work.Dequeue();

            work.Dequeue()();
            older();
            screen.Publish();

            Assert.That(screen.Rows.Select(r => r.Key), Is.EqualTo(new[] { "Alpha" }));
        }

        [Test]
        public void AListStillBeingMadeIsNotCalledEmpty()
        {
            var work = OpenWithHeldWork();
            Type("zzz");
            while (work.TryDequeue(out var next)) next();
            screen.Publish();

            Press(Key.BackSpace);

            Assert.That(Model.Rows, Is.Empty);
            Assert.That(Model.Listing, Is.True);
        }

        [Test]
        public void TheEndOfAShuffledRoundIsToldOnlyWithNothingQueued()
        {
            Press(Key.Enter);
            player.Queue.Shuffle = true;
            player.Queue.Repeat = RepeatMode.Off;
            player.Next();
            screen.Publish();
            Assert.That(Model.ListEnds, Is.False, "one song is left to hear");

            player.Next();
            screen.Publish();
            Assert.That(Model.ListEnds, Is.True);

            player.Add("Alpha");
            screen.Publish();
            Assert.That(Model.ListEnds, Is.False, "the queued song follows");
        }

        // Publishes until the bars read on a worker are shown and are not <paramref name="previous"/>.
        private float[] WaitForBars(float[]? previous = null)
        {
            HangGuard.Until(() =>
            {
                screen.Publish();
                return Model.Now?.Density is { } bars && !ReferenceEquals(bars, previous);
            }, "the worker's note density bars");
            return Model.Now!.Density!;
        }

        [Test]
        public void TheSeekBarsStayWhileTheTracksLengthReplacesTheChartsAndGoWithTheSong()
        {
            if (!library.Audio.IsInitialized) Assert.Ignore("BASS audio device not available in this test environment");
            // The chart ends before the music does, so the length changes once the track is open.
            sets[0].Difficulties[0].Length = ChartTime.FromMilliseconds(30_000);
            screen.Close();
            Open(sets);
            player.Play("Alpha", MusicTestLibrary.Keys(sets), MusicSource.All);
            screen.Publish();
            Assert.That(Model.Now!.LengthMs, Is.EqualTo(30_000.0));
            var charted = WaitForBars();

            player.Update(0);
            screen.Publish();

            Assert.That(Model.Now!.LengthMs, Is.EqualTo(60_000.0).Within(50.0));
            Assert.That(Model.Now.Density, Is.Not.Null, "the bars do not go flat between the two");
            var measured = WaitForBars(charted);

            player.Play("Bravo", MusicTestLibrary.Keys(sets), MusicSource.All);
            screen.Publish();
            Assert.That(Model.Now!.Density, Is.Not.SameAs(measured), "another song never shows these bars");
        }

        [Test]
        public void TheSortStepsThroughTheOrdersAndNamesEach()
        {
            var songs = new List<BeatmapSet>
            {
                library.Song("Alpha", seconds: 30, artist: "Cedar"),
                library.Song("Bravo", seconds: 10, artist: "Birch"),
                library.Song("Charlie", seconds: 20, artist: "Alder")
            };
            songs[0].Meta.Bpm = 150;
            songs[1].Meta.Bpm = 180;
            songs[2].Meta.Bpm = 120;
            screen.Close();
            Open(songs);
            (string, string) Shown() => (Model.SortLabel, string.Join(" ", screen.Rows.Select(r => r.Key)));
            Assert.That(Shown(), Is.EqualTo((Texts.Common.SongTitle(), "Alpha Bravo Charlie")));
            TabTo(MusicFocus.Sort);

            foreach (var expected in new[]
            {
                (Texts.Common.SongArtist(), "Charlie Bravo Alpha"),
                (Texts.Common.SongTempo(), "Charlie Alpha Bravo"),
                (Texts.Common.SongLength(), "Bravo Charlie Alpha"),
                (Texts.Music.OrderDateAdded(), "Alpha Bravo Charlie"),
                (Texts.Common.SongTitle(), "Alpha Bravo Charlie")
            })
            {
                Press(Key.Enter);
                Assert.That(Shown(), Is.EqualTo(expected));
            }
        }

        [Test]
        public void TheIconsOnlyRailNamesTheEntryTheKeyboardIsOn()
        {
            screen.Close();
            screen = new MusicScreen(new MusicScreenEnvironment
            {
                Player = player,
                RailStyle = () => MenuRailStyle.IconsOnly,
                Background = work => work()
            });
            screen.Open();
            screen.Visibility.NoteKey(Key.Tab);

            TabTo(MusicFocus.Rail);
            Press(Key.Down);

            Assert.That(Model.RailTooltip, Is.EqualTo(1));
            screen.Visibility.NotePointerPress();
            screen.Publish();
            Assert.That(Model.RailTooltip, Is.EqualTo(-1), "no name without the ring");
        }

        [Test]
        public void TheVolumeMovedWhileMutedIsHeard()
        {
            bool muted = true;
            screen.Close();
            screen = new MusicScreen(new MusicScreenEnvironment
            {
                Player = player,
                Volume = () => volume,
                SetVolume = v => volume = v,
                Muted = () => muted,
                ToggleMute = () => muted = !muted,
                Background = work => work()
            });
            screen.Open();
            TabTo(MusicFocus.Volume);

            Press(Key.Right);

            Assert.That(muted, Is.False);
            Assert.That(volume, Is.EqualTo(0.55f).Within(1e-4f));
        }

        [Test]
        public void TheSeekBarOfASongThatCannotBePlayedIsNoTabStop()
        {
            library.Broken.Add("Alpha");

            Press(Key.Enter);

            Assert.That(player.Deck, Is.EqualTo(MusicDeck.Broken));
            Assert.That(screen.FocusOrder(), Does.Not.Contain(MusicFocus.Seek));
        }

        [Test]
        public void WithoutAnOutputTheScreenNamesThatAndNotTheFile([Values] bool openedBefore)
        {
            string? Warning() => ((MusicNowView)typeof(MusicScreen)
                .GetMethod("NowView", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(screen, null)!).Warning;
            library.HasOutput = openedBefore;
            Press(Key.Enter);
            library.HasOutput = false;

            Assert.That(Warning(), Is.EqualTo(Texts.Music.OutputMissing()));
            Assert.That(screen.FocusOrder(), Does.Not.Contain(MusicFocus.Seek));
        }

        // Every half second the screen is published whatever changed, so one step alone could be right by chance.
        [Test]
        public void TheNextPublishedScreenSaysWhenTheOutputGoesAndComes()
        {
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            string? Published()
            {
                object shot = typeof(MusicScreen).GetField("published", flags)!.GetValue(screen)!;
                return ((MusicViewModel)shot.GetType().GetProperty("Model")!.GetValue(shot)!).Now!.Warning;
            }
            Press(Key.Enter);

            for (int i = 0; i < 20; i++)
            {
                library.HasOutput = i % 2 != 0;
                screen.Publish();
                Assert.That(Published(), Is.EqualTo(library.HasOutput ? null : Texts.Music.OutputMissing()));
            }
        }

        [Test]
        public void TheRailIsWalkedWithUpAndDown()
        {
            TabTo(MusicFocus.Rail);

            Press(Key.Down);
            Press(Key.Enter);

            Assert.That(asked, Is.EqualTo(new[] { "rail 1" }));
        }

        [Test]
        public void AnEmptyLibraryOffersImporting()
        {
            screen.Close();
            Open(new List<BeatmapSet>());

            Assert.That(screen.FocusOrder(), Is.EqualTo(new[] { MusicFocus.Rail, MusicFocus.Import }));
            TabTo(MusicFocus.Import);
            Press(Key.Enter);

            Assert.That(asked, Does.Contain("import"));
        }

        [Test]
        public void TenThousandSongsAreListedOnceAndOnlyTheRowsInViewAreWalked()
        {
            screen.Close();
            var many = Enumerable.Range(0, 10_000).Select(i =>
            {
                var set = SearchTestData.Set($"Song {i:00000}", "Artist", key: $"Song {i:00000}", difficulties: new[] { SearchTestData.Diff("Normal") });
                set.AudioFilePath = "music.ogg";
                return set;
            }).ToList();
            Open(many);
            int builds = screen.RowBuilds;

            for (int i = 0; i < 1000; i++) screen.Publish();
            Press(Key.End);

            Assert.That(screen.RowBuilds, Is.EqualTo(builds), "nothing changed what is listed");
            Assert.That(screen.Rows, Has.Count.EqualTo(10_000));
            Assert.That(screen.SelectedRow, Is.EqualTo(9_999));
            var (first, count) = MusicView.VisibleRows(MusicView.MaxListScroll(10_000), 10_000);
            Assert.That(count, Is.InRange(1, 13));
            Assert.That(first + count, Is.EqualTo(10_000));

            Type("09999");
            Assert.That(screen.Rows.Single().Key, Is.EqualTo("Song 09999"));
            Assert.That(screen.RowBuilds, Is.EqualTo(builds + 1), "once for the query, whatever was typed within the tick");
        }

        [Test]
        public void ExtremeSongLengthsDoNotOverflowTheLibrarySummary()
        {
            var extreme = Enumerable.Range(0, 10).Select(i =>
            {
                var set = library.Song($"Long {i:00}");
                set.Difficulties[0].Length = ChartTime.MaxMagnitude;
                return set;
            }).ToList();

            screen.Close();
            Assert.DoesNotThrow(() => Open(extreme));

            int expectedHours = (int)Math.Round(ChartTime.MaxMagnitude.TotalSeconds * 10.0 / 3600.0);
            Assert.That(expectedHours, Is.GreaterThan(0));
            Assert.That(Model.Summary, Is.EqualTo(Texts.Music.SongsTotalHours(10, expectedHours)));
            Assert.That(Model.Summary, Does.Not.Contain("-"));
        }

        [Test]
        public void TotalHoursBeyondIntMaxClampWithoutWrappingNegative()
        {
            var extreme = Enumerable.Range(0, 50).Select(i =>
            {
                var set = library.Song($"Huge {i:00}");
                set.Difficulties[0].Length = ChartTime.MaxMagnitude;
                return set;
            }).ToList();

            screen.Close();
            Assert.DoesNotThrow(() => Open(extreme));

            Assert.That(Model.Summary, Is.EqualTo(Texts.Music.SongsTotalHours(50, int.MaxValue)));
            Assert.That(Model.Summary, Does.Not.Contain("-"));
        }

        [Test]
        public void NegativeAndZeroSongLengthsProduceAValidPositiveSummary()
        {
            var zeroed = Enumerable.Range(0, 3).Select(i =>
            {
                var set = library.Song($"Short {i:00}");
                set.Difficulties[0].Length = i == 0 ? TimeSpan.FromSeconds(-30) : TimeSpan.Zero;
                return set;
            }).ToList();

            screen.Close();
            Assert.DoesNotThrow(() => Open(zeroed));

            Assert.That(Model.Summary, Is.EqualTo(Texts.Music.SongsTotalMinutes(3, 1)));
        }
    }
}
