using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Configuration;
using OpenRT.Library;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// What song select shows after any order of typing, answers, libraries, dropped charts, orders, modes, layouts
    /// and keys: the songs, the tab, the rows and the chosen chart always belong together, and the choice is compared with the
    /// rules written down a second time and as plainly as possible.
    /// </summary>
    [TestFixture]
    public class LibraryRuleTests
    {
        private static readonly KeymodeKey SixK = KeymodeKey.Vsrg(6);
        private static readonly KeymodeKey FiveOne = KeymodeKey.Vsrg(6, 1UL);
        private static readonly KeymodeKey[] Modes = { KeymodeKey.Vsrg(4), KeymodeKey.Vsrg(4), KeymodeKey.Vsrg(7), KeymodeKey.Vsrg(5), SixK, FiveOne };
        private static readonly string[] Names = { "Hard", "Hard", "Insane", "Easy" };
        private static readonly string[] Queries = { "", "", "Invented 1", "somebody", "some", "nothing has this name" };
        private const int Songs = 12;

        private string root = null!;
        private LibraryGameRig rig = null!;
        private Random random = null!;
        private List<string> story = null!;

        // The songs on the disk, and a library made ready from them with what the screen asked for then.
        private List<BeatmapSet> disk = null!;
        private int notes;
        private object? made;
        private List<BeatmapSet> madeOf = null!;
        private bool madeWhole;
        private (string Query, SortMode Sort, KeymodeKey Mode, bool Settled, KeymodeKey? Chosen, LaneLayouts Layouts, DroppedFile? Drop) madeFor;
        private BeatmapSet? brought;

        // The rows and the difficulty buttons of the last frame drawn.
        private (IReadOnlyList<ChartListItem> Rows, IReadOnlyList<ChartListItem> Buttons) drawn;

        // What the rules say.
        private ChartListItem? chosen;
        private ChartListItem? playing;
        private (string Query, KeymodeKey Mode)? answered;
        private Dictionary<KeymodeKey, (BeatmapDifficulty Chart, string Place)> remembered = null!;
        private (string Query, bool Counts)? running;
        // Whether a tab has shown songs or was chosen, so that it stays.
        private bool settled;
        private BeatmapDifficulty? started;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-rule-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            rig = new LibraryGameRig(root);
            story = new List<string>();
            disk = new List<BeatmapSet>();
            notes = 0;
            made = null;
            chosen = playing = null;
            answered = null;
            running = null;
            settled = false;
            drawn = (Array.Empty<ChartListItem>(), Array.Empty<ChartListItem>());
            remembered = new Dictionary<KeymodeKey, (BeatmapDifficulty, string)>();
            // Enter starts no play here.
            typeof(ChartList).GetField("OnStartGame", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(List, (Action<BeatmapSet, BeatmapDifficulty>)((_, chart) => started = chart));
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

        private ChartList List => rig.Get<ChartList>("chartList");
        private List<BeatmapSet> Loaded => rig.Get<List<BeatmapSet>>("loadedBeatmaps");
        private SongSelectKeymodeTabs Tabs => rig.Get<SongSelectKeymodeTabs>("keymodeTabs");
        private KeymodeKey Mode => Tabs.ActiveKeymode!.Value;
        private string Typed => rig.Get<string>("searchQuery");
        private SortMode Sort => rig.Get<SortMode>("searchSort");
        private VsrgSettings Settings => rig.Get<VsrgSettings>("vsrgSettings");
        private (string, SortMode, KeymodeKey, bool, KeymodeKey?, LaneLayouts, DroppedFile?) Asked =>
            (Typed, Sort, Mode, settled, chosen?.Difficulty.Keymode, Settings.Layouts, rig.Get<DroppedFile?>("dropSelection"));

        // The keymode that stands for every keymode with its number of lanes, and the layout in use for those lanes.
        private static KeymodeKey TabOf(KeymodeKey mode) => mode.Mode == GameMode.Vsrg ? KeymodeKey.Vsrg(mode.KeyCount) : mode;

        private KeymodeKey InUse(KeymodeKey mode) => mode.Mode != GameMode.Vsrg ? mode
            : Settings.Layouts.Chosen(mode.KeyCount, Loaded.SelectMany(song => song.Difficulties).Select(chart => chart.Keymode).Distinct().ToList());

        private T Pick<T>(IReadOnlyList<T> from) => from[random.Next(from.Count)];

        private static string Say(ChartListItem? chart) => chart == null ? "none"
            : $"{chart.Set.ArchivePath} {chart.Difficulty.Keymode.Label} {chart.Difficulty.Name} {chart.Difficulty.ChartHash}";

        // ---------------------------------------------------------------- songs

        // Titles are in the order of the numbers. Every third song is by another mapper.
        private static BeatmapSet Song(int number, int copy, IEnumerable<BeatmapDifficulty> charts)
        {
            var set = new BeatmapSet
            {
                Meta = new BeatmapMeta
                {
                    SongName = $"Invented {number:00}",
                    ArtistName = $"Artist {number * 7 % 10}",
                    Mapper = number % 3 == 0 ? "Somebody" : "Nobody",
                    Bpm = 100 + number * 13 % 50
                },
                SetKey = $"rule-{number:00}",
                ArchivePath = $"charts/rule-{number:00}-{copy}.rtm"
            };
            foreach (var chart in charts)
            {
                chart.ParentSet = set;
                set.Difficulties.Add(chart);
            }
            return set;
        }

        private static BeatmapDifficulty Chart(string name, KeymodeKey mode, string notes) => new()
        {
            Name = name,
            Mode = mode.Mode,
            KeyCount = mode.KeyCount,
            ScratchMask = mode.ScratchMask,
            ChartHash = notes,
            IsLoaded = true
        };

        // Of the charts of one song some have the same notes.
        private BeatmapDifficulty NewChart(int number) =>
            Chart(Pick(Names), Pick(Modes), random.Next(3) == 0 ? $"{number}-same" : $"{number}-{notes++}");

        private void ChangeTheDisk()
        {
            if (random.Next(25) == 0)
            {
                disk = new List<BeatmapSet>();
                story.Add("every song is deleted");
                return;
            }
            // Every reload can make a new object of every song.
            if (random.Next(15) == 0)
            {
                disk = disk.Select(song => Song(int.Parse(song.SetKey.AsSpan(5), CultureInfo.InvariantCulture), song.ArchivePath![^5] - '0',
                    song.Difficulties.Select(chart => Chart(chart.Name, chart.Keymode, chart.ChartHash)).ToList())).ToList();
                story.Add("every song is read anew");
                return;
            }
            // Often it is the chosen song that changes, or the one the player looks for.
            string? wanted = random.Next(3) switch { 0 => chosen?.Set.SetKey, 1 => Typed, _ => null };
            if (!int.TryParse(wanted?[^Math.Min(2, wanted.Length)..], NumberStyles.None, CultureInfo.InvariantCulture, out int number)) number = random.Next(Songs);
            var old = disk.SingleOrDefault(song => song.SetKey == $"rule-{number:00}");
            disk = disk.Where(song => song != old).ToList();
            if (old == null)
            {
                disk.Add(Song(number, 1, Enumerable.Range(0, 1 + random.Next(4)).Select(_ => NewChart(number)).ToList()));
                story.Add($"{number:00} comes");
                return;
            }
            if (random.Next(3) == 0)
            {
                story.Add($"{number:00} is deleted");
                return;
            }
            // Read anew, with a chart less, more, renamed or with other notes.
            var charts = old.Difficulties.Select(chart => Chart(chart.Name, chart.Keymode, chart.ChartHash)).ToList();
            var changed = Pick(charts);
            switch (random.Next(5))
            {
                case 0:
                    charts.Insert(0, NewChart(number));
                    break;
                case 1 when charts.Count > 1:
                    charts.Remove(changed);
                    break;
                case 2:
                    changed.Name = Pick(Names);
                    break;
                case 3:
                    changed.ChartHash = $"{number}-{notes++}";
                    break;
            }
            var newer = Song(number, 1 + random.Next(2), charts);
            disk.Add(newer);
            story.Add($"{number:00} is read anew: {string.Join(", ", charts.Select(chart => Say(new ChartListItem(newer, chart))))}");
        }

        // ---------------------------------------------------------------- the rules

        private int RowOf(BeatmapDifficulty? chart) => List.Items.ToList().FindIndex(row => ReferenceEquals(row.Difficulty, chart));

        // The same song, by the keymode, then the notes, then the name, then the number of the chart. Only the notes or the
        // name can lead to another keymode.
        private ChartListItem? InTheLibrary(ChartListItem? before)
        {
            if (before == null || Loaded.Contains(before.Set)) return before;
            var song = Loaded.SingleOrDefault(set => set.SetKey == before.Set.SetKey);
            if (song == null) return null;
            bool SameNotes(BeatmapDifficulty chart) => chart.ChartHash == before.Difficulty.ChartHash;
            bool SameName(BeatmapDifficulty chart) => chart.Name == before.Difficulty.Name;
            var left = song.Difficulties.Where(chart => chart.Keymode == before.Difficulty.Keymode).ToList();
            if (left.Count == 0) left = song.Difficulties.Where(chart => SameNotes(chart) || SameName(chart)).ToList();
            int number = before.Set.Difficulties.IndexOf(before.Difficulty);
            foreach (var alike in new Func<BeatmapDifficulty, bool>[] { SameNotes, SameName, chart => song.Difficulties.IndexOf(chart) == number })
            {
                if (left.Any(alike)) left = left.Where(alike).ToList();
            }
            return left.Count == 0 ? null : new ChartListItem(song, left[0]);
        }

        private bool IsOfThisMode(ChartListItem? chart) => chart != null && Tabs.Choices.Shows(Mode, chart.Difficulty.Keymode);

        private void Choose(ChartListItem? chart)
        {
            if (chart != null && !ReferenceEquals(chart.Difficulty, chosen?.Difficulty))
                remembered[TabOf(chart.Difficulty.Keymode)] = (chart.Difficulty, chart.Set.ArchivePath!);
            chosen = chart;
        }

        private ChartListItem RememberedAmong(IReadOnlyList<ChartListItem> rows)
        {
            if (!remembered.TryGetValue(TabOf(rows[0].Difficulty.Keymode), out var was)) return rows[0];
            return rows.FirstOrDefault(row => ReferenceEquals(row.Difficulty, was.Chart))
                ?? rows.FirstOrDefault(row => row.Difficulty.ChartHash == was.Chart.ChartHash)
                ?? rows.FirstOrDefault(row => row.Set.ArchivePath == was.Place && row.Difficulty.Name == was.Chart.Name)
                ?? rows[0];
        }

        // New rows are shown for a search, with a chart to choose whatever they list, or without one.
        private void Shown(string query, ChartListItem? wanted = null)
        {
            var rows = List.Items;
            story.Add($"  {rows.Count} rows for '{query}' in {Mode.Label}");
            if (wanted != null)
            {
                Choose(wanted);
                if (query == Typed && rows.Count > 0) answered = (query, Mode);
                return;
            }
            var chart = InTheLibrary(chosen);
            if (IsOfThisMode(chosen) && !IsOfThisMode(chart)) chart = InTheLibrary(playing);
            if (!IsOfThisMode(chart)) chart = null;
            bool isTheAnswer = query == Typed && answered != (query, Mode);
            if (RowOf(chart?.Difficulty) < 0 && rows.Count > 0 && (isTheAnswer || chart == null)) chart = RememberedAmong(rows);
            Choose(chart);
            if (query == Typed && rows.Count > 0) answered = (query, Mode);
        }

        // ---------------------------------------------------------------- the events

        private void MakeReady()
        {
            madeOf = disk.ToList();
            madeOf.Sort(SongLibrary.ByTitle);
            // Only a whole reading can end without a song.
            madeWhole = madeOf.Count == 0 || random.Next(8) == 0;
            made = rig.Call("PrepareLibrary", rig.Get<int>("libraryScan"), madeOf, madeWhole, madeWhole)!;
            MadeNow($"a library of {madeOf.Count}");
        }

        private void MadeNow(string what)
        {
            madeFor = Asked;
            brought = madeOf.SingleOrDefault(song => song.ArchivePath == madeFor.Drop?.Destination);
            // A portion that has the song from before does not bring the dropped file yet.
            if (!madeWhole && brought != null && Loaded.Contains(brought)) brought = null;
            story.Add($"{what} is made ready for '{Typed}' by {Sort} in {Mode.Label}{(brought == null ? "" : $" with the dropped {brought.ArchivePath}")}");
        }

        // The tab wanted, while there is one, else that of the chosen chart, else the first with songs, else the first.
        private KeymodeKey TabToShow(KeymodeKey? wanted, KeymodeKey? chosenMode)
        {
            var withSongs = Loaded.SelectMany(song => song.Difficulties).Select(chart => TabOf(chart.Keymode)).Distinct().ToList();
            bool IsThere(KeymodeKey mode) => SongSelectKeymodeTabs.IsCore(mode) || withSongs.Contains(TabOf(mode));
            if (wanted is { } tab && IsThere(tab)) return InUse(tab);
            if (chosenMode is { } own && IsThere(own)) return InUse(own);
            return withSongs.Count > 0 ? InUse(withSongs.Min()) : KeymodeKey.Typing;
        }

        private void ShowTheLibrary()
        {
            if (made == null) MakeReady();
            bool asAsked = madeFor == Asked;
            var before = (Loaded, List.Items, Mode, Tabs.Choices, Typed);
            rig.Call("ShowLibrary", made!);
            if (!asAsked)
            {
                Assert.That((Loaded, List.Items, Mode, Tabs.Choices, Typed) == before, Is.True, () => "nothing of the library is shown\n  " + Story());
                HangGuard.Until(() => rig.Get<object?>("pendingLibrary") != null, "the library to be made ready again");
                made = rig.Get<object?>("pendingLibrary");
                rig.Set("pendingLibrary", null);
                MadeNow("the same library");
                return;
            }
            Assert.That(Loaded, Is.SameAs(madeOf), Story);
            made = null;
            if (running is { } old) running = (old.Query, false);
            KeymodeKey? wanted = brought != null ? brought.Difficulties[0].Keymode : settled ? before.Mode : null;
            story.Add($"the library is shown in {Mode.Label}");
            Assert.That(Mode, Is.EqualTo(TabToShow(wanted, chosen?.Difficulty.Keymode)), Story);
            SettleTheTab(before.Mode);
            if (brought != null) Assert.That(Typed, Is.Empty, "a dropped chart ends the search");
            Shown(Typed, brought == null ? null : new ChartListItem(brought, brought.Difficulties.First(chart => Tabs.Choices.Shows(Mode, chart.Keymode))));
        }

        // A tab without songs that only takes the place of one that is gone is not settled.
        private void SettleTheTab(KeymodeKey before) =>
            settled = Loaded.SelectMany(song => song.Difficulties).Any(chart => Mode.IsInterchangeableWith(chart.Keymode))
                || (settled && Mode.IsInterchangeableWith(before));

        // A file that a reading still has to bring, or one that the library has already.
        private void DropAChart()
        {
            if (disk.Count == 0) return;
            string file = Pick(disk).ArchivePath!;
            rig.Set("dropSelection", new DroppedFile(file, DropKind.Chart, DropOutcome.Added, file));
            story.Add($"{file} is dropped");
        }

        // The layout in use for 6 lanes, or whether one of the two lists the charts of the other as well.
        private void TellTheLayouts()
        {
            var layout = random.Next(2) == 0 ? FiveOne : SixK;
            if (random.Next(2) == 0) Settings.ChooseLayout(layout);
            else Settings.SetShown(layout, layout == SixK ? FiveOne : SixK, random.Next(2) == 0);
            story.Add($"{InUse(SixK).Label} is to be used, and {layout.Label} is told what it lists");
        }

        private void TakeTheLayouts()
        {
            var before = List.Items;
            rig.Call("TakeLaneLayouts");
            rig.Call("RelistIfDue");
            story.Add($"the layouts are taken, {Mode.Label} is shown");
            if (ReferenceEquals(before, List.Items)) return;
            if (running is { } old) running = (old.Query, false);
            Shown(Typed);
        }

        // From the profile or the music page: the tab and the search give way to the chart.
        private void GoToAChart()
        {
            if (Loaded.Count == 0) return;
            var song = Pick(Loaded);
            var target = new ChartListItem(song, Pick(song.Difficulties));
            var before = List.Items;
            story.Add($"goes to {Say(target)}");
            rig.Call("SelectInSongSelect", song, target.Difficulty);
            settled = true;
            if (!ReferenceEquals(before, List.Items))
            {
                if (running is { } old) running = (old.Query, false);
                Shown(Typed, target);
            }
            Choose(target);
        }

        private void PressEnter()
        {
            started = null;
            List.ConfirmSelection();
            Assert.That(started, Is.SameAs(List.Items.Count > 0 ? chosen?.Difficulty : null), Story);
        }

        private void UpdateSearch()
        {
            var before = rig.Get<Task?>("searchTask");
            rig.Call("UpdateSearch");
            if (running is { } answer)
            {
                running = null;
                if (answer.Counts) Shown(answer.Query);
            }
            if (rig.Get<Task?>("searchTask") is not { } task || ReferenceEquals(task, before)) return;
            HangGuard.Wait("a search", task);
            running = (Typed, true);
            story.Add($"'{Typed}' is searched");
        }

        private void PressAnArrow()
        {
            var rows = List.Items;
            if (rows.Count == 0) return;
            int row = RowOf(chosen?.Difficulty);
            if (row < 0) row = rows.ToList().FindIndex(item => ReferenceEquals(item.Set, chosen?.Set));
            bool down = random.Next(2) == 0;
            if (down) List.SelectNext();
            else List.SelectPrevious();
            Choose(rows[down ? (row + 1) % rows.Count : row > 0 ? row - 1 : rows.Count - 1]);
            story.Add($"{(down ? "down" : "up")} to {Say(chosen)}");
        }

        // Without a chosen song the screen shows the one that plays, in a mode that lists its chart.
        private BeatmapSet? SongShown => chosen?.Set ?? (IsOfThisMode(playing) ? playing!.Set : null);

        private void Draw() => drawn = (List.Items, SongShown is not { } song
            ? Array.Empty<ChartListItem>()
            : ChartSearch.FilterDifficulties(song, Mode, Tabs.Choices).Select(chart => new ChartListItem(song, chart)).ToArray());

        // A row, or the button of another difficulty of the song, whether the search lists it or not. What the last frame
        // showed can be gone: a row that is not listed any more, and a button of another song or of a chart of another mode.
        private void Click()
        {
            if (random.Next(2) == 0) Draw();
            bool button = random.Next(2) == 0;
            var charts = button ? drawn.Buttons : drawn.Rows;
            if (charts.Count == 0) return;
            var chart = Pick(charts);
            story.Add($"clicks the {(button ? "button" : "row")} {Say(chart)}");
            rig.Call("ClickSongSelect", new SongSelectHit(button ? SongSelectHit.PillAction : SongSelectHit.RowAction, 0, default), chart);
            if (!button && RowOf(chart.Difficulty) >= 0) Choose(chart);
            if (button && chart.Set == SongShown && InTheLibrary(chart) is { } known && IsOfThisMode(known)) Choose(known);
        }

        private void Step()
        {
            switch (random.Next(20))
            {
                case 0:
                case 1:
                    ChangeTheDisk();
                    break;
                case 2:
                case 3:
                    MakeReady();
                    break;
                case 4:
                case 5:
                    ShowTheLibrary();
                    break;
                case 6:
                    rig.Set("searchQuery", random.Next(2) == 0 ? Pick(Queries) : $"Invented {random.Next(Songs):00}");
                    rig.Call("SearchChanged", true);
                    story.Add($"types '{Typed}'");
                    break;
                case 7:
                    rig.Set("searchSort", (SortMode)random.Next(4));
                    rig.Call("SearchChanged", true);
                    story.Add($"sorts by {Sort}");
                    break;
                case 8:
                    rig.Call("CycleKeymodeTab", random.Next(3) == 0 ? -1 : 1);
                    settled = true;
                    if (running is { } old) running = (old.Query, false);
                    story.Add($"goes to {Mode.Label}");
                    Shown(Typed);
                    break;
                case 9:
                    PressAnArrow();
                    break;
                case 10:
                    Click();
                    break;
                case 11 when random.Next(2) == 0:
                    rig.Call("RatingDisplayChanged");
                    story.Add("ratings change");
                    break;
                case 11 when chosen != null:
                    playing = chosen;
                    rig.Set("currentBeatmapSet", chosen.Set);
                    rig.Set("currentDifficulty", chosen.Difficulty);
                    story.Add("the music follows");
                    break;
                case 12:
                    DropAChart();
                    break;
                case 13:
                    TellTheLayouts();
                    break;
                case 14:
                case 15:
                    TakeTheLayouts();
                    break;
                case 16:
                    GoToAChart();
                    break;
                case 17:
                    PressEnter();
                    break;
                default:
                    UpdateSearch();
                    break;
            }
        }

        private string Story() => string.Join("\n  ", story.TakeLast(25));

        private void Check()
        {
            Assert.That(Say(List.Selected), Is.EqualTo(Say(chosen)), Story);
            Assert.That(List.SelectedDifficulty, Is.SameAs(chosen?.Difficulty), Story);
            Assert.That(rig.Get<ChartListItem?>("highlighted")?.Difficulty, Is.SameAs(chosen?.Difficulty), Story);

            // The rows, the choice, the tab and the marked row are those of the loaded songs, at every moment.
            var songs = Loaded.ToHashSet();
            bool Belongs(ChartListItem item) => songs.Contains(item.Set) && item.Set.Difficulties.Contains(item.Difficulty) && IsOfThisMode(item);
            Assert.That(List.Items.FirstOrDefault(row => !Belongs(row)), Is.Null, () => $"a row that does not belong to the songs and the tab {Mode.Label}\n  {Story()}");
            Assert.That(chosen == null || Belongs(chosen), Is.True, () => $"{Say(chosen)} does not belong to the songs and the tab {Mode.Label}\n  {Story()}");
            Assert.That(((SongSelectInput)rig.Call("SongSelectInputNow")!).SelectedIndex, Is.EqualTo(RowOf(chosen?.Difficulty)), () => "the marked row\n  " + Story());

            if (!double.IsNaN(rig.Get<double>("searchDueMs")) || running != null || Loaded.Count == 0) return;
            var expected = ChartSearch.Run(Typed, Sort, Loaded, SearchContext.Empty, Mode, Tabs.Choices).SelectMany(found => found.Difficulties);
            Assert.That(List.Items.Select(row => row.Difficulty), Is.EquivalentTo(expected), Story);
        }

        [Test]
        public void TheScreenBelongsTogetherAndTheChoiceFollowsTheRulesInAnyOrderOfEvents([Range(1, 12)] int seed)
        {
            random = new Random(seed);
            for (int i = 0; i < 1000; i++)
            {
                Step();
                Check();
            }
        }
    }
}
