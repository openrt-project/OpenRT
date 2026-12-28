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
using OpenRT.Library;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// Which chart is chosen after any order of typing, answers, libraries, orders, modes and keys, compared with the rules
    /// written down a second time and as plainly as possible.
    /// </summary>
    [TestFixture]
    public class LibraryRuleTests
    {
        private static readonly KeymodeKey[] Modes = { KeymodeKey.Vsrg(4), KeymodeKey.Vsrg(4), KeymodeKey.Vsrg(7), KeymodeKey.Vsrg(5) };
        private static readonly string[] Names = { "Hard", "Hard", "Insane", "Easy" };
        private static readonly string[] Queries = { "", "", "Invented 1", "somebody", "some", "nothing has this name" };
        private const int Songs = 12;

        private string root = null!;
        private LibraryGameRig rig = null!;
        private Random random = null!;
        private List<string> story = null!;

        // The songs on the disk, and a library made ready from them.
        private List<BeatmapSet> disk = null!;
        private int notes;
        private object? made;

        // What the rules say.
        private ChartListItem? chosen;
        private ChartListItem? playing;
        private (string Query, KeymodeKey Mode)? answered;
        private Dictionary<KeymodeKey, (BeatmapDifficulty Chart, string Place)> remembered = null!;
        private (string Query, bool Counts)? running;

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
            remembered = new Dictionary<KeymodeKey, (BeatmapDifficulty, string)>();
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

        private bool IsOfThisMode(ChartListItem? chart) => chart != null && Tabs.Lists.Lists(Mode, chart.Difficulty.Keymode);

        private void Choose(ChartListItem? chart)
        {
            if (chart != null && !ReferenceEquals(chart.Difficulty, chosen?.Difficulty))
                remembered[Tabs.Lists.PlayIn(chart.Difficulty.Keymode, Mode)] = (chart.Difficulty, chart.Set.ArchivePath!);
            chosen = chart;
        }

        private ChartListItem RememberedAmong(IReadOnlyList<ChartListItem> rows)
        {
            if (!remembered.TryGetValue(Mode, out var was)) return rows[0];
            return rows.FirstOrDefault(row => ReferenceEquals(row.Difficulty, was.Chart))
                ?? rows.FirstOrDefault(row => row.Difficulty.ChartHash == was.Chart.ChartHash)
                ?? rows.FirstOrDefault(row => row.Set.ArchivePath == was.Place && row.Difficulty.Name == was.Chart.Name)
                ?? rows[0];
        }

        // New rows are shown for a search.
        private void Shown(string query)
        {
            var rows = List.Items;
            story.Add($"  {rows.Count} rows for '{query}'");
            var chart = InTheLibrary(chosen);
            if (IsOfThisMode(chosen) && !IsOfThisMode(chart)) chart = InTheLibrary(playing);
            if (!IsOfThisMode(chart)) chart = null;
            bool isTheAnswer = query == Typed && answered != (query, Mode);
            if (RowOf(chart?.Difficulty) < 0 && rows.Count > 0 && (isTheAnswer || chart == null)) chart = RememberedAmong(rows);
            Choose(chart);
            if (query == Typed && rows.Count > 0) answered = (query, Mode);
        }

        // ---------------------------------------------------------------- the events

        private T Made<T>(string property) =>
            (T)made!.GetType().GetProperty(property, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(made)!;

        private void MakeReady()
        {
            var sets = disk.ToList();
            sets.Sort(SongLibrary.ByTitle);
            made = rig.Call("PrepareLibrary", rig.Get<int>("libraryScan"), sets, false, false)!;
            story.Add($"a library of {sets.Count} is made ready for '{Typed}'");
        }

        private void ShowTheLibrary()
        {
            if (made == null) MakeReady();
            rig.Call("ShowLibrary", made!);
            story.Add("the library is shown");
            if (running is { } old) running = (old.Query, false);
            if (Made<string>("Query") == Typed && Made<SortMode>("Sort") == Sort && Made<KeymodeKey?>("Keymode") == Mode) Shown(Typed);
            made = null;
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

        // A row, or the button of another difficulty of the song, whether the search lists it or not.
        private void Click()
        {
            var charts = random.Next(3) == 0 && chosen != null
                ? ChartSearch.FilterDifficulties(chosen.Set, Mode, Tabs.Lists).Select(chart => new ChartListItem(chosen.Set, chart)).ToList()
                : List.Items;
            if (charts.Count == 0) return;
            var chart = Pick(charts);
            rig.Call("ChooseDifficulty", chart);
            Choose(chart);
            story.Add($"clicks {Say(chosen)}");
        }

        private void Step()
        {
            switch (random.Next(14))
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
                default:
                    UpdateSearch();
                    break;
            }
        }

        private void Check()
        {
            string Story() => string.Join("\n  ", story.TakeLast(25));
            Assert.That(Say(List.Selected), Is.EqualTo(Say(chosen)), Story);
            Assert.That(List.SelectedDifficulty, Is.SameAs(chosen?.Difficulty), Story);
            Assert.That(rig.Get<ChartListItem?>("highlighted")?.Difficulty, Is.SameAs(chosen?.Difficulty), Story);
            if (!double.IsNaN(rig.Get<double>("searchDueMs")) || running != null || Loaded.Count == 0) return;
            var expected = ChartSearch.Run(Typed, Sort, Loaded, SearchContext.Empty, Mode, Tabs.Lists).SelectMany(found => found.Difficulties);
            Assert.That(List.Items.Select(row => row.Difficulty), Is.EquivalentTo(expected), Story);
            Assert.That(chosen == null || Loaded.Contains(chosen.Set), Is.True, Story);
        }

        [Test]
        public void TheChosenChartFollowsTheRulesInAnyOrderOfEvents([Range(1, 12)] int seed)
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
