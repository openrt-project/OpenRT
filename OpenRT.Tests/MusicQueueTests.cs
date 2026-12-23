using OpenRT.Audio;

namespace OpenRT.Tests
{
    [TestFixture]
    public class MusicQueueTests
    {
        private HashSet<string> library = null!;

        [SetUp]
        public void SetUp()
        {
            library = new HashSet<string>(Keys("a", "b", "c", "d", "e"));
        }

        private static string[] Keys(params string[] keys) => keys;

        private MusicQueue Queue(int seed = 1, RepeatMode repeat = RepeatMode.All, params string[] list)
        {
            var queue = new MusicQueue(library.Contains, new Random(seed)) { Repeat = repeat };
            queue.SetSongs(list.Length > 0 ? list : Keys("a", "b", "c", "d", "e"));
            return queue;
        }

        private static List<string?> Take(Func<string?> step, int count) => Enumerable.Range(0, count).Select(_ => step()).ToList();

        [Test]
        public void TheListGoesOnAfterThePickedSong()
        {
            var queue = Queue();
            queue.Play("c");

            Assert.That(queue.Current, Is.EqualTo("c"));
            Assert.That(Take(queue.SongEnded, 4), Is.EqualTo(Keys("d", "e", "a", "b")));
        }

        [Test]
        public void WithoutRepeatPlaybackStopsAfterTheLastSong()
        {
            var queue = Queue(repeat: RepeatMode.Off);
            queue.Play("d");

            Assert.That(queue.SongEnded(), Is.EqualTo("e"));
            Assert.That(queue.SongEnded(), Is.Null);
            Assert.That(queue.Next(), Is.Null);
            Assert.That(queue.Current, Is.EqualTo("e"), "the last song stays current");
        }

        [Test]
        public void RepeatOnePlaysTheSongAgainWhenItEndsButNextMovesOn()
        {
            var queue = Queue(repeat: RepeatMode.One);
            queue.Play("b");

            Assert.That(Take(queue.SongEnded, 3), Is.EqualTo(Keys("b", "b", "b")));
            Assert.That(queue.Next(), Is.EqualTo("c"));
            Assert.That(queue.SongEnded(), Is.EqualTo("c"));
        }

        [Test]
        public void RepeatAllWithOneSongPlaysItAgain()
        {
            var queue = Queue(list: Keys("a"));
            queue.Play("a");

            Assert.That(queue.SongEnded(), Is.EqualTo("a"));
            queue.Shuffle = true;
            Assert.That(queue.SongEnded(), Is.EqualTo("a"));
            queue.Repeat = RepeatMode.Off;
            Assert.That(queue.SongEnded(), Is.Null);
        }

        [Test]
        public void UpNextPlaysFirstAndTheListGoesOnAfterTheLastQueuedSong()
        {
            var queue = Queue();
            queue.Play("a");
            queue.Add("d");
            queue.Add("b");

            Assert.That(Take(queue.Next, 3), Is.EqualTo(Keys("d", "b", "c")));
            Assert.That(queue.UpNext, Is.Empty);
        }

        [Test]
        public void ASongNotInTheListLeavesTheListWhereItWas()
        {
            library.Add("x");
            var queue = Queue();
            queue.Play("b");
            queue.Add("x");

            Assert.That(Take(queue.Next, 2), Is.EqualTo(Keys("x", "c")));
        }

        [Test]
        public void QueuedSongsAreRemovedAndMoved()
        {
            var queue = Queue();
            foreach (var key in Keys("a", "b", "c", "a")) queue.Add(key);

            Assert.That(queue.Move(0, 2), Is.True);
            Assert.That(queue.UpNext, Is.EqualTo(Keys("b", "c", "a", "a")));
            Assert.That(queue.Move(3, 0), Is.True);
            Assert.That(queue.UpNext, Is.EqualTo(Keys("a", "b", "c", "a")));
            Assert.That(queue.RemoveAt(1), Is.True);
            Assert.That(queue.UpNext, Is.EqualTo(Keys("a", "c", "a")));

            foreach (int outside in new[] { -1, 3 })
            {
                Assert.That(queue.RemoveAt(outside), Is.False);
                Assert.That(queue.Move(outside, 0), Is.False);
                Assert.That(queue.Move(0, outside), Is.False);
            }
            Assert.That(queue.UpNext, Is.EqualTo(Keys("a", "c", "a")));
        }

        [Test]
        public void ClearCanBeUndoneOnceAndKeepsSongsQueuedSince()
        {
            var queue = Queue();
            Assert.That(queue.Clear(), Is.False);
            Assert.That(queue.CanUndoClear, Is.False);

            queue.Add("a");
            queue.Add("b");
            Assert.That(queue.Clear(), Is.True);
            Assert.That(queue.UpNext, Is.Empty);
            queue.Add("c");
            Assert.That(queue.Clear() && queue.UndoClear(), Is.True, "clearing again keeps the latest clear");
            Assert.That(queue.UpNext, Is.EqualTo(Keys("c")));

            queue.Clear();
            queue.Add("d");
            Assert.That(queue.UndoClear(), Is.True);
            Assert.That(queue.UpNext, Is.EqualTo(Keys("c", "d")));
            Assert.That(queue.CanUndoClear, Is.False);
            Assert.That(queue.UndoClear(), Is.False);
            Assert.That(queue.UpNext, Is.EqualTo(Keys("c", "d")));
        }

        [Test]
        public void PreviousEarlyInASongGoesBackAndLaterRestartsIt()
        {
            var queue = Queue();
            queue.Play("d");
            queue.Play("b");

            Assert.That(queue.Previous(MusicTiming.RestartAfterPlayedMs + 1), Is.EqualTo("b"));
            Assert.That(queue.Current, Is.EqualTo("b"));
            Assert.That(queue.Previous(MusicTiming.RestartAfterPlayedMs), Is.EqualTo("d"));
            Assert.That(queue.Current, Is.EqualTo("d"));
        }

        [Test]
        public void PreviousBeyondTheHistoryWalksUpTheList()
        {
            var queue = Queue();
            queue.Play("c");

            Assert.That(Take(() => queue.Previous(0), 4), Is.EqualTo(Keys("b", "a", "e", "d")));
            Assert.That(queue.Next(), Is.EqualTo("e"));
        }

        [Test]
        public void PreviousAtTheTopWithoutRepeatRestartsTheSong()
        {
            var queue = Queue(repeat: RepeatMode.Off);
            queue.Play("a");

            Assert.That(queue.Previous(0), Is.EqualTo("a"));
            Assert.That(new MusicQueue(library.Contains).Previous(0), Is.Null, "nothing is current");
        }

        [Test]
        public void SongsThatCannotBePlayedAreSkippedOnceAroundAndThenItStops()
        {
            var queue = Queue();
            queue.Play("a");

            var tried = new List<string>();
            for (string? key = queue.Current; key != null; key = queue.SongFailed())
            {
                tried.Add(key);
                Assert.That(tried, Has.Count.LessThanOrEqualTo(5));
            }

            Assert.That(tried, Is.EqualTo(Keys("a", "b", "c", "d", "e")));
            Assert.That(queue.Next(), Is.Null);
            Assert.That(queue.SongEnded(), Is.Null);
            Assert.That(queue.HasFailed("c"), Is.True);
        }

        [Test]
        public void AFailedSongGetsAnotherTryWhenPickedOrWhenTheLibraryIsReloaded()
        {
            var queue = Queue(repeat: RepeatMode.One);
            queue.Play("a");
            Assert.That(queue.SongFailed(), Is.EqualTo("b"), "repeat one does not repeat a song that fails");
            queue.Repeat = RepeatMode.All;

            queue.Play("e");
            Assert.That(queue.Next(), Is.EqualTo("b"), "the failed song is passed over");
            queue.Play("a");
            Assert.That(queue.HasFailed("a"), Is.False);

            queue.SongFailed();
            queue.LibraryChanged();
            Assert.That(queue.HasFailed("a"), Is.False);
        }

        [Test]
        public void SongsThatLeftTheLibraryStayQueuedUntilTheyComeBack()
        {
            var queue = Queue();
            queue.Play("a");
            queue.Add("b");
            queue.Add("d");

            library.Remove("b");
            Assert.That(queue.Next(), Is.EqualTo("d"));
            Assert.That(queue.UpNext, Is.EqualTo(Keys("b")));

            library.Add("b");
            Assert.That(queue.Next(), Is.EqualTo("b"));
            Assert.That(queue.UpNext, Is.Empty);
        }

        [Test]
        public void WhenTheCurrentSongLeavesTheListGoesOnWithTheSongAfterIt()
        {
            var queue = Queue();
            queue.Play("c");

            library.Remove("c");
            queue.SetSongs(Keys("a", "b", "d", "e"));

            Assert.That(queue.Current, Is.EqualTo("c"));
            Assert.That(queue.Next(), Is.EqualTo("d"));
        }

        [Test]
        public void WhenTheFirstSongLeavesWhileCurrentTheListStartsAtItsTop()
        {
            var queue = Queue();
            queue.Play("a");

            library.Remove("a");
            queue.SetSongs(Keys("b", "c", "d", "e"));

            Assert.That(queue.Next(), Is.EqualTo("b"));
        }

        [Test]
        public void AnAbsentSongIsPassedOverEvenBeforeTheListIsSetAgain()
        {
            var queue = Queue();
            queue.Play("a");
            library.Remove("b");

            Assert.That(queue.Next(), Is.EqualTo("c"));
        }

        [Test]
        public void ARenamedSongKeepsItsPlaces()
        {
            var queue = Queue();
            queue.Play("b");
            queue.Add("b");
            queue.Add("c");

            library.Remove("b");
            library.Add("z");
            queue.Rename(new Dictionary<string, string> { ["b"] = "z" });
            queue.SetSongs(Keys("a", "z", "c", "d", "e"));

            Assert.That(queue.Current, Is.EqualTo("z"));
            Assert.That(queue.UpNext, Is.EqualTo(Keys("z", "c")));
        }

        private void RenameInLibrary(string from, string to)
        {
            library.Remove(from);
            library.Add(to);
        }

        [Test]
        public void ARenameBeforeTheNewListArrivesKeepsThePlaceInTheList()
        {
            var queue = Queue();
            queue.Play("b");

            RenameInLibrary("b", "z");
            queue.Rename(new Dictionary<string, string> { ["b"] = "z" });

            Assert.That(queue.Next(), Is.EqualTo("c"));
        }

        [Test]
        public void ARenameAfterTheNewListArrivedKeepsThePlaceInTheList()
        {
            var queue = Queue();
            queue.Play("b");

            RenameInLibrary("b", "z");
            queue.SetSongs(Keys("a", "z", "c", "d", "e"));
            queue.Rename(new Dictionary<string, string> { ["b"] = "z" });

            Assert.That(queue.Next(), Is.EqualTo("c"));
        }

        [Test]
        public void ARenamedSongTheListWentOnFromKeepsThePlaceInTheList()
        {
            library.Add("x");
            var queue = Queue();
            queue.Play("b");
            queue.Add("x");
            queue.Next();

            RenameInLibrary("b", "z");
            queue.Rename(new Dictionary<string, string> { ["b"] = "z" });

            Assert.That(queue.Next(), Is.EqualTo("c"));
        }

        [Test]
        public void PreviousStillReturnsToARenamedSong()
        {
            var queue = Queue();
            queue.Play("a");
            queue.Play("b");
            queue.Play("c");

            RenameInLibrary("b", "z");
            queue.Rename(new Dictionary<string, string> { ["b"] = "z" });

            Assert.That(queue.Previous(0), Is.EqualTo("z"));
        }

        [Test]
        public void ARenameInTheMiddleOfAShuffledRoundPlaysNoSongTwice()
        {
            for (int seed = 0; seed < 20; seed++)
            {
                library = new HashSet<string>(Keys("a", "b", "c", "d", "e"));
                var queue = Queue(seed, RepeatMode.Off);
                queue.Play("a");
                queue.Shuffle = true;
                string first = queue.SongEnded()!;
                string second = queue.SongEnded()!;

                string renamed = first + " renamed";
                RenameInLibrary(first, renamed);
                queue.Rename(new Dictionary<string, string> { [first] = renamed });
                queue.SetSongs(library.Order().ToList());

                var rest = Take(queue.SongEnded, 2);
                var unheard = library.Except(new[] { "a", renamed, second });
                Assert.That(rest, Is.EquivalentTo(unheard), $"seed {seed}");
                Assert.That(queue.SongEnded(), Is.Null, $"seed {seed}");
            }
        }

        [Test]
        public void ShuffleAllOnAnEmptyUpNextForgetsAnOlderClear()
        {
            var queue = Queue();
            queue.Add("a");
            queue.Clear();

            queue.ShuffleAll(Keys("b", "c"));

            Assert.That(queue.CanUndoClear, Is.False);
            Assert.That(queue.UndoClear(), Is.False);
            Assert.That(queue.UpNext, Is.EquivalentTo(Keys("b", "c")));
        }

        [Test]
        public void RestoreTakesOverTheSavedSongAndQueue()
        {
            var queue = Queue();
            queue.Add("e");
            queue.Clear();

            queue.Restore("c", Keys("a", "missing"));

            Assert.That(queue.Current, Is.EqualTo("c"));
            Assert.That(queue.UpNext, Is.EqualTo(Keys("a", "missing")));
            Assert.That(queue.CanUndoClear, Is.False);
            Assert.That(Take(queue.Next, 2), Is.EqualTo(Keys("a", "b")));
        }

        [Test]
        public void TheListSetAfterARestoreGoesOnFromTheCurrentSong()
        {
            var queue = new MusicQueue(library.Contains);
            queue.Restore("c", Array.Empty<string>());
            queue.SetSongs(Keys("a", "b", "c", "d"));

            Assert.That(queue.Next(), Is.EqualTo("d"));
        }

        [Test]
        public void ShufflePlaysEveryListedSongOnceBeforeAnyRepeats()
        {
            for (int seed = 0; seed < 50; seed++)
            {
                var queue = Queue(seed);
                queue.Play("c");
                queue.Shuffle = true;

                var round = Take(queue.SongEnded, 4).Append("c").ToList();
                Assert.That(round, Is.EquivalentTo(library), $"seed {seed}");
                Assert.That(Take(queue.SongEnded, 5).Distinct().Count(), Is.GreaterThanOrEqualTo(4), $"seed {seed}");
            }
        }

        [Test]
        public void ShuffleWithoutRepeatStopsWhenEverySongHasPlayed()
        {
            var queue = Queue(repeat: RepeatMode.Off);
            queue.Play("a");
            queue.Shuffle = true;

            Assert.That(Take(queue.SongEnded, 4), Is.EquivalentTo(Keys("b", "c", "d", "e")));
            Assert.That(queue.SongEnded(), Is.Null);

            queue.Play("a");
            Assert.That(queue.SongEnded(), Is.Not.Null, "picking a song after the last one starts a new round");
        }

        [Test]
        public void TurningShuffleOnStartsARoundEvenAfterTheWholeListWasHeard()
        {
            var queue = Queue(repeat: RepeatMode.Off);
            queue.Play("a");
            Take(queue.SongEnded, 4);

            queue.Shuffle = true;

            Assert.That(Take(queue.SongEnded, 4), Is.EquivalentTo(Keys("a", "b", "c", "d")));
        }

        [Test]
        public void ShuffleAllQueuesEveryOtherSongAndCanBeUndone()
        {
            var queue = Queue(repeat: RepeatMode.Off);
            queue.Play("b");
            queue.Add("e");

            queue.ShuffleAll(Keys("a", "b", "c", "d"));

            Assert.That(queue.Shuffle, Is.True);
            Assert.That(queue.Current, Is.EqualTo("b"));
            Assert.That(queue.UpNext, Is.EquivalentTo(Keys("a", "c", "d")));
            Assert.That(queue.CanUndoClear, Is.True);

            Take(queue.SongEnded, 3);
            Assert.That(queue.SongEnded(), Is.Null, "every shuffled song played once");
            Assert.That(queue.UndoClear(), Is.True);
            Assert.That(queue.UpNext, Is.EqualTo(Keys("e")));
        }

        [Test]
        public void AQueuedSongKeepsItsIdWhereverItGoes()
        {
            var queue = Queue();
            foreach (string key in Keys("a", "b", "a")) queue.Add(key);
            long first = queue.EntryId(0), second = queue.EntryId(1), third = queue.EntryId(2);
            Assert.That(new[] { first, second, third, 0L }, Is.Unique, "the same song twice is two entries, and 0 names none");

            queue.Move(2, 0);
            Assert.That(new[] { first, second, third }.Select(queue.IndexOfEntry), Is.EqualTo(new[] { 1, 2, 0 }));

            queue.Rename(new Dictionary<string, string> { ["b"] = "c" });
            Assert.That(queue.UpNext[queue.IndexOfEntry(second)], Is.EqualTo("c"));

            queue.Clear();
            Assert.That(queue.IndexOfEntry(first), Is.EqualTo(-1));
            queue.UndoClear();
            Assert.That(new[] { first, second, third }.Select(queue.IndexOfEntry), Is.EqualTo(new[] { 1, 2, 0 }));

            queue.RemoveAt(0);
            queue.Add("a");
            Assert.That(queue.IndexOfEntry(third), Is.EqualTo(-1));
            Assert.That(new[] { first, second, third }, Does.Not.Contain(queue.EntryId(2)), "an id is never given twice");
        }

        [Test]
        public void TheListEndsOnlyAtItsLastPlayableSongPlayedInOrder()
        {
            var queue = Queue(repeat: RepeatMode.Off);
            queue.Play("d");
            Assert.That(queue.ListEndsHere, Is.False);
            library.Remove("e");
            Assert.That(queue.ListEndsHere, Is.True, "nothing after it can be played");
            library.Add("e");
            queue.Next();
            Assert.That(queue.ListEndsHere, Is.True);

            queue.Repeat = RepeatMode.All;
            Assert.That(queue.ListEndsHere, Is.False);
            queue.Repeat = RepeatMode.Off;
            queue.Shuffle = true;
            Assert.That(queue.ListEndsHere, Is.False);
        }

        [Test]
        public void AShuffledRoundWithoutRepeatEndsAtItsLastUnheardSong()
        {
            var queue = Queue(repeat: RepeatMode.Off);
            queue.Shuffle = true;
            queue.Play("a");
            var heard = new List<string> { "a" };
            for (int i = 0; i < 3; i++) heard.Add(queue.Next()!);
            string unheard = Keys("a", "b", "c", "d", "e").Except(heard).Single();
            Assert.That(queue.ListEndsHere, Is.False, "one song is left to hear");

            library.Remove(unheard);
            Assert.That(queue.ListEndsHere, Is.True, "the only unheard song cannot be played");
            library.Add(unheard);

            Assert.That(queue.Next(), Is.EqualTo(unheard));
            Assert.That(queue.ListEndsHere, Is.True, "every song has been heard");
            queue.Add("a");
            Assert.That(queue.Next(), Is.EqualTo("a"), "what is queued still plays");
            Assert.That(queue.ListEndsHere, Is.True);
            Assert.That(queue.Next(), Is.Null);

            queue.Repeat = RepeatMode.All;
            Assert.That(queue.ListEndsHere, Is.False);
        }

        [Test]
        public void ShuffleAllOrdersTheSongsAtRandom()
        {
            var orders = new HashSet<string>();
            for (int seed = 0; seed < 20; seed++)
            {
                var queue = Queue(seed);
                queue.ShuffleAll(Keys("a", "b", "c", "d", "e"));
                orders.Add(string.Join("", queue.UpNext));
            }

            Assert.That(orders, Has.Count.GreaterThan(5));
        }

        // Random use and reloads against a plain list: Up next holds exactly what was put there and not yet played or
        // removed, in order, whatever leaves the library, comes back or is renamed in between.
        [Test]
        public void RandomEditsAndReloadsNeverLoseOrDoubleAQueuedSong()
        {
            var names = Enumerable.Range(0, 12).Select(i => $"s{i}").ToArray();
            for (int seed = 0; seed < 200; seed++)
            {
                var random = new Random(seed);
                var all = names.ToList();
                library = new HashSet<string>(all);
                var queue = new MusicQueue(library.Contains, new Random(seed));
                queue.SetSongs(all);
                var expected = new List<string>();
                List<string>? cleared = null;

                for (int step = 0; step < 300; step++)
                {
                    string where = $"seed {seed}, step {step}";
                    int slot = random.Next(all.Count);
                    string key = all[slot];
                    int index = random.Next(-1, expected.Count + 1);
                    int other = random.Next(-1, expected.Count + 1);
                    string? current = queue.Current;
                    bool CanPlay(string song) => library.Contains(song) && !queue.HasFailed(song);
                    switch (random.Next(15))
                    {
                        case 0:
                        case 1:
                            queue.Add(key);
                            expected.Add(key);
                            break;
                        case 2:
                            if (queue.RemoveAt(index)) expected.RemoveAt(index);
                            break;
                        case 3:
                            if (!queue.Move(index, other)) break;
                            string moved = expected[index];
                            expected.RemoveAt(index);
                            expected.Insert(other, moved);
                            break;
                        case 4:
                            queue.Shuffle = !queue.Shuffle;
                            break;
                        case 5:
                            if (!library.Remove(key)) library.Add(key);
                            queue.SetSongs(all.Where(library.Contains).ToList());
                            queue.LibraryChanged();
                            break;
                        case 6:
                            if (random.Next(2) == 0)
                            {
                                if (!queue.Clear()) break;
                                cleared = new List<string>(expected);
                                expected.Clear();
                            }
                            else if (queue.UndoClear())
                            {
                                expected.InsertRange(0, cleared!);
                                cleared = null;
                            }
                            break;
                        case 7:
                            var others = all.Where(k => CanPlay(k) && k != current).ToList();
                            queue.ShuffleAll(all.Where(library.Contains).ToList());
                            Assert.That(queue.UpNext, Is.EquivalentTo(others), where);
                            cleared = expected.Count > 0 ? expected : null;
                            expected = queue.UpNext.ToList();
                            break;
                        case 8:
                            queue.Repeat = (RepeatMode)random.Next(3);
                            break;
                        case 9:
                            queue.Play(key);
                            Assert.That(queue.Current, Is.EqualTo(key), where);
                            break;
                        case 10:
                            bool restarts = random.Next(2) == 0;
                            string? back = queue.Previous(restarts ? MusicTiming.RestartAfterPlayedMs + 1 : 0);
                            Assert.That(queue.Current, Is.EqualTo(back), where);
                            if (current == null || restarts) Assert.That(back, Is.EqualTo(current), where);
                            else if (back != current) Assert.That(CanPlay(back!), Is.True, where);
                            break;
                        case 11:
                            string to = key + "'";
                            all[slot] = to;
                            if (library.Remove(key)) library.Add(to);
                            expected = expected.ConvertAll(k => k == key ? to : k);
                            cleared = cleared?.ConvertAll(k => k == key ? to : k);
                            queue.Rename(new Dictionary<string, string> { [key] = to });
                            queue.SetSongs(all.Where(library.Contains).ToList());
                            Assert.That(queue.Current, Is.EqualTo(current == key ? to : current), where);
                            break;
                        default:
                            int action = random.Next(3);
                            // A song that ends under repeat one plays again and takes nothing from the queue. A failing song is
                            // passed over even when it is queued again; with nothing current it cannot fail.
                            bool repeats = action == 1 && queue.Repeat == RepeatMode.One && current != null && CanPlay(current);
                            string? failing = action == 2 ? current : null;
                            bool takes = !repeats && (action != 2 || failing != null);
                            int first = expected.FindIndex(k => CanPlay(k) && k != failing);
                            string? played = action switch
                            {
                                0 => queue.Next(),
                                1 => queue.SongEnded(),
                                _ => queue.SongFailed()
                            };
                            if (repeats)
                            {
                                Assert.That(played, Is.EqualTo(current), where);
                            }
                            else if (takes && first >= 0)
                            {
                                Assert.That(played, Is.EqualTo(expected[first]), where);
                                expected.RemoveAt(first);
                            }
                            if (played != null) Assert.That(CanPlay(played), Is.True, where);
                            break;
                    }

                    Assert.That(queue.UpNext, Is.EqualTo(expected), where);
                }
            }
        }

        [Test]
        public void EveryShuffledRoundPlaysEverySongOnce()
        {
            for (int seed = 0; seed < 100; seed++)
            {
                var random = new Random(seed);
                var all = Enumerable.Range(0, random.Next(2, 30)).Select(i => $"s{i}").ToArray();
                library = new HashSet<string>(all);
                var queue = new MusicQueue(library.Contains, random);
                queue.SetSongs(all);
                queue.Play(all[random.Next(all.Length)]);
                queue.Shuffle = true;

                var heard = new HashSet<string> { queue.Current! };
                for (int step = 1; step < all.Length * 4; step++)
                {
                    string before = queue.Current!;
                    string next = queue.SongEnded()!;
                    Assert.That(next, Is.Not.EqualTo(before), $"seed {seed}, step {step}");
                    if (heard.Count == all.Length)
                    {
                        heard.Clear();
                        heard.Add(before);
                    }
                    Assert.That(heard.Add(next), Is.True, $"seed {seed}, step {step}: {next} repeated early");
                }
            }
        }
    }
}
