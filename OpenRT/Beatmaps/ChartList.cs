using System;
using System.Collections.Generic;

namespace OpenRT.Beatmaps
{
    /// <summary>One listed difficulty and its set.</summary>
    public sealed record ChartListItem(BeatmapSet Set, BeatmapDifficulty Difficulty);

    /// <summary>
    /// Song select's list: every difficulty of the library or a search's matches, in order, with the selection. The list
    /// is replaced whole, so another thread reading <see cref="Items"/> always sees a complete list. The selection is a
    /// chart, not a row: it is held while a list does not show it. Selecting raises <see cref="OnDifficultySelected"/>
    /// (the game switches the music and art); confirming raises <see cref="OnStartGame"/>.
    /// </summary>
    public sealed class ChartList
    {
        private List<ChartListItem> items = new();
        private volatile bool keptView;
        private ChartListItem? selected;

        public IReadOnlyList<ChartListItem> Items => items;

        /// <summary>
        /// Whether the current <see cref="Items"/> replaced the list before only to refresh its order or contents
        /// (<see cref="PopulateFiltered"/> with <c>keepView</c>). Read after <see cref="Items"/>: it is set before the list is
        /// swapped in, so a reader that sees the new list sees its value.
        /// </summary>
        public bool KeptView => keptView;

        /// <summary>
        /// The row the arrow keys step from: the selected chart's, else the first of its song, else -1, from where the down key
        /// goes to the first row and the up key to the last.
        /// </summary>
        public int SelectedIndex { get; private set; } = -1;

        public ChartListItem? Selected => selected;

        public BeatmapDifficulty? SelectedDifficulty => selected?.Difficulty;

        public BeatmapSet? SelectedSet => selected?.Set;

        /// <summary>
        /// Asked for the chart to select when a new list has to choose one (see <see cref="PopulatePrepared"/>); without an
        /// answer the first row is selected.
        /// </summary>
        public Func<IReadOnlyList<ChartListItem>, ChartListItem?>? Remembered { get; init; }

        public event Action<BeatmapSet, BeatmapDifficulty>? OnDifficultySelected;

        public event Action<BeatmapSet, BeatmapDifficulty>? OnStartGame;

        /// <summary>
        /// Lists every difficulty of <paramref name="beatmapSets"/>. Selects <paramref name="preferred"/> when listed, else
        /// keeps the selected difficulty when it is listed, else chooses one of the rows.
        /// </summary>
        public void PopulateBeatmaps(IEnumerable<BeatmapSet> beatmapSets, BeatmapDifficulty? preferred = null)
        {
            var list = new List<ChartListItem>();
            foreach (var set in beatmapSets)
            {
                foreach (var diff in set.Difficulties) list.Add(new ChartListItem(set, diff));
            }
            int row = RowOf(list, preferred);
            PopulatePrepared(list, row >= 0 ? list[row] : selected, chooses: true, keepView: false);
        }

        /// <summary>
        /// Lists only the given difficulties of each set, in order (search results), for the chart selected now; see
        /// <see cref="PopulatePrepared"/>.
        /// </summary>
        public void PopulateFiltered(
            IEnumerable<(BeatmapSet Set, IReadOnlyList<BeatmapDifficulty> Difficulties)> groups,
            bool keepView = false,
            bool chooses = false)
        {
            var list = new List<ChartListItem>();
            foreach (var (set, difficulties) in groups)
            {
                foreach (var diff in difficulties) list.Add(new ChartListItem(set, diff));
            }
            PopulatePrepared(list, selected, chooses, keepView);
        }

        /// <summary>
        /// Takes over <paramref name="rows"/>, which the caller no longer changes, and decides which chart is selected from
        /// then on:
        /// <list type="bullet">
        /// <item><paramref name="chosen"/>, when it is listed.</item>
        /// <item>Else a row, when the list <paramref name="chooses"/> or nothing is chosen: the one <see cref="Remembered"/>
        /// names, or the first.</item>
        /// <item>Else <paramref name="chosen"/> all the same. That goes for every list with nothing in it, so that the music
        /// keeps playing.</item>
        /// </list>
        /// </summary>
        /// <param name="rows">The new list.</param>
        /// <param name="chosen">
        /// The chart to keep, as the library has it now: the one chosen until now, or the one that takes its place; null when
        /// there is none.
        /// </param>
        /// <param name="chooses">
        /// Whether the player asked for these rows, by what they typed or by showing another mode. False when the same rows
        /// only come in another order or with other songs.
        /// </param>
        /// <param name="keepView">
        /// True when the same search ran again only because ratings or songs arrived (see <see cref="KeptView"/>).
        /// </param>
        public void PopulatePrepared(List<ChartListItem> rows, ChartListItem? chosen, bool chooses, bool keepView)
        {
            int row = RowOf(rows, chosen?.Difficulty);
            if (row < 0 && rows.Count > 0 && (chooses || chosen == null))
                row = Math.Max(0, RowOf(rows, Remembered?.Invoke(rows)?.Difficulty));

            var before = selected;
            selected = row >= 0 ? rows[row] : chosen;
            SelectedIndex = row >= 0 ? row : RowOfSong(rows, selected?.Set);
            keptView = keepView;
            items = rows;
            if (selected != null && selected.Difficulty != before?.Difficulty) OnDifficultySelected?.Invoke(selected.Set, selected.Difficulty);
        }

        private static int RowOf(List<ChartListItem> list, BeatmapDifficulty? difficulty) =>
            difficulty == null ? -1 : list.FindIndex(i => i.Difficulty == difficulty);

        private static int RowOfSong(List<ChartListItem> list, BeatmapSet? set) => set == null ? -1 : list.FindIndex(i => i.Set == set);

        /// <summary>Selects <paramref name="difficulty"/> (marked in the list when it is listed) and raises <see cref="OnDifficultySelected"/>.</summary>
        public void Select(BeatmapSet set, BeatmapDifficulty difficulty)
        {
            int row = RowOf(items, difficulty);
            SelectedIndex = row >= 0 ? row : RowOfSong(items, set);
            selected = new ChartListItem(set, difficulty);
            OnDifficultySelected?.Invoke(set, difficulty);
        }

        public void SelectPrevious()
        {
            if (items.Count == 0) return;
            var item = items[SelectedIndex > 0 ? SelectedIndex - 1 : items.Count - 1];
            Select(item.Set, item.Difficulty);
        }

        public void SelectNext()
        {
            if (items.Count == 0) return;
            var item = items[(SelectedIndex + 1) % items.Count];
            Select(item.Set, item.Difficulty);
        }

        /// <summary>Starts the selected chart (raises <see cref="OnStartGame"/>); a list with nothing in it starts nothing.</summary>
        public void ConfirmSelection()
        {
            if (items.Count > 0 && selected != null) OnStartGame?.Invoke(selected.Set, selected.Difficulty);
        }
    }
}
