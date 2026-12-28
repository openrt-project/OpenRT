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
        /// The row the arrow keys step from: the selected chart's, or for a chart selected beside the list, a row of its
        /// song, else the row that was selected before it.
        /// </summary>
        public int SelectedIndex { get; private set; }

        public BeatmapDifficulty? SelectedDifficulty => selected?.Difficulty;

        public BeatmapSet? SelectedSet => selected?.Set;

        /// <summary>
        /// Asked for the chart to select when a new list leaves out the selected one (it shows another mode, the search
        /// excludes it, or the library was read again); without an answer the first row is selected.
        /// </summary>
        public Func<IReadOnlyList<ChartListItem>, ChartListItem?>? Remembered { get; init; }

        public event Action<BeatmapSet, BeatmapDifficulty>? OnDifficultySelected;

        public event Action<BeatmapSet, BeatmapDifficulty>? OnStartGame;

        /// <summary>
        /// Lists every difficulty of <paramref name="beatmapSets"/>. Selects <paramref name="preferred"/> when listed, else
        /// keeps the selection as <see cref="PopulateFiltered"/> does.
        /// </summary>
        public void PopulateBeatmaps(IEnumerable<BeatmapSet> beatmapSets, BeatmapDifficulty? preferred = null)
        {
            var list = new List<ChartListItem>();
            foreach (var set in beatmapSets)
            {
                foreach (var diff in set.Difficulties) list.Add(new ChartListItem(set, diff));
            }
            Replace(list, preferred, keepView: false);
        }

        /// <summary>
        /// Lists only the given difficulties of each set, in order (search results). The selected difficulty stays
        /// selected when it is listed, and through a list with nothing in it, so the music keeps playing; a list that leaves
        /// it out selects the one <see cref="Remembered"/> names, or the first, unless <paramref name="keepView"/> is true.
        /// </summary>
        /// <param name="keepView">
        /// True when the same search ran again only because ratings or songs arrived (see <see cref="KeptView"/>). The player
        /// asked for nothing new then, so the selected difficulty stays selected also when the list leaves it out.
        /// </param>
        public void PopulateFiltered(IEnumerable<(BeatmapSet Set, IReadOnlyList<BeatmapDifficulty> Difficulties)> groups, bool keepView = false)
        {
            var list = new List<ChartListItem>();
            foreach (var (set, difficulties) in groups)
            {
                foreach (var diff in difficulties) list.Add(new ChartListItem(set, diff));
            }
            Replace(list, preferred: null, keepView);
        }

        /// <summary>
        /// Takes over <paramref name="rows"/>, which the caller no longer changes, as <see cref="PopulateFiltered"/> takes
        /// its rows; for rows made off the update thread.
        /// </summary>
        public void PopulatePrepared(List<ChartListItem> rows, bool keepView) => Replace(rows, preferred: null, keepView);

        private void Replace(List<ChartListItem> list, BeatmapDifficulty? preferred, bool keepView)
        {
            int row = RowOf(list, preferred);
            if (row < 0) row = RowOf(list, selected?.Difficulty);
            // A chart selected beside the list (a difficulty the search left out) stays while the row it was chosen from does.
            bool beside = row < 0 && selected != null && SelectedIndex < items.Count && RowOf(items, selected.Difficulty) < 0;
            if (beside) row = RowOf(list, items[SelectedIndex].Difficulty);
            beside &= row >= 0;
            bool held = row < 0 && keepView && selected != null;
            if (row < 0 && list.Count > 0 && !held) row = Math.Max(0, RowOf(list, Remembered?.Invoke(list)?.Difficulty));

            SelectedIndex = held ? Math.Clamp(SelectedIndex, 0, Math.Max(0, list.Count - 1)) : Math.Max(0, row);
            keptView = keepView;
            items = list;
            if (row >= 0 && !beside && list[row].Difficulty != selected?.Difficulty) Select(list[row].Set, list[row].Difficulty);
        }

        private static int RowOf(List<ChartListItem> list, BeatmapDifficulty? difficulty) =>
            difficulty == null ? -1 : list.FindIndex(i => i.Difficulty == difficulty);

        /// <summary>Selects <paramref name="difficulty"/> (marked in the list when it is listed) and raises <see cref="OnDifficultySelected"/>.</summary>
        public void Select(BeatmapSet set, BeatmapDifficulty difficulty)
        {
            int row = RowOf(items, difficulty);
            if (row < 0 && (SelectedIndex >= items.Count || items[SelectedIndex].Set != set)) row = items.FindIndex(i => i.Set == set);
            if (row >= 0) SelectedIndex = row;
            selected = new ChartListItem(set, difficulty);
            OnDifficultySelected?.Invoke(set, difficulty);
        }

        /// <summary>Leaves nothing selected, as on a mode's tab that has nothing to list.</summary>
        public void Deselect() => selected = null;

        public void SelectPrevious()
        {
            if (items.Count == 0) return;
            var item = items[(SelectedIndex - 1 + items.Count) % items.Count];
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
