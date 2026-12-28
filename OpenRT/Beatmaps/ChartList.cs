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
        // The row that stands for the selected chart; or when none does, the row in front of which its place is, which is the
        // number of rows when that is the end.
        private int place;
        private bool outside;

        public IReadOnlyList<ChartListItem> Items => items;

        /// <summary>
        /// Whether the current <see cref="Items"/> replaced the list before only to refresh its order or contents
        /// (<see cref="PopulateFiltered"/> with <c>keepView</c>). Read after <see cref="Items"/>: it is set before the list is
        /// swapped in, so a reader that sees the new list sees its value.
        /// </summary>
        public bool KeptView => keptView;

        /// <summary>
        /// The row the arrow keys step from: the selected chart's, or for a chart selected beside the list, a row of its
        /// song, else the row that was selected before it. When a new list left the selected chart out, it is the row that
        /// comes after the place the chart had, if there is one, and the down key goes to that row itself.
        /// </summary>
        public int SelectedIndex => Math.Clamp(place, 0, Math.Max(0, items.Count - 1));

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
        /// The chart chosen until now, as the library has it now, which can be a newer copy; null when it is gone or was never
        /// chosen.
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
            if (row >= 0) (place, outside) = (row, false);
            else (place, outside) = PlaceIn(rows);
            keptView = keepView;
            items = rows;
            if (selected != null && selected.Difficulty != before?.Difficulty) OnDifficultySelected?.Invoke(selected.Set, selected.Difficulty);
        }

        // Where the arrow keys go on from in a list without the selected chart: at the row that stood for it, else between the
        // rows that it lay between, of those that are still listed.
        private (int Place, bool Outside) PlaceIn(List<ChartListItem> rows)
        {
            if (rows.Count == 0 || items.Count == 0) return (0, true);
            var rowOf = new Dictionary<BeatmapDifficulty, int>(rows.Count, ReferenceEqualityComparer.Instance);
            for (int i = 0; i < rows.Count; i++) rowOf.TryAdd(rows[i].Difficulty, i);
            for (int i = place; i < items.Count; i++)
            {
                if (rowOf.TryGetValue(items[i].Difficulty, out int row)) return (row, outside || i > place);
            }
            for (int i = Math.Min(place, items.Count) - 1; i >= 0; i--)
            {
                if (rowOf.TryGetValue(items[i].Difficulty, out int row)) return (row + 1, true);
            }
            return (0, true);
        }

        private static int RowOf(List<ChartListItem> list, BeatmapDifficulty? difficulty) =>
            difficulty == null ? -1 : list.FindIndex(i => i.Difficulty == difficulty);

        /// <summary>Selects <paramref name="difficulty"/> (marked in the list when it is listed) and raises <see cref="OnDifficultySelected"/>.</summary>
        public void Select(BeatmapSet set, BeatmapDifficulty difficulty)
        {
            int row = RowOf(items, difficulty);
            if (row < 0 && (outside || place >= items.Count || items[place].Set != set)) row = items.FindIndex(i => i.Set == set);
            if (row >= 0) (place, outside) = (row, false);
            selected = new ChartListItem(set, difficulty);
            OnDifficultySelected?.Invoke(set, difficulty);
        }

        /// <summary>Leaves nothing selected, as when the selected song is gone.</summary>
        public void Deselect() => selected = null;

        public void SelectPrevious()
        {
            if (items.Count == 0) return;
            var item = items[(place - 1 + items.Count) % items.Count];
            Select(item.Set, item.Difficulty);
        }

        public void SelectNext()
        {
            if (items.Count == 0) return;
            var item = items[(outside ? place : place + 1) % items.Count];
            Select(item.Set, item.Difficulty);
        }

        /// <summary>Starts the selected chart (raises <see cref="OnStartGame"/>); a list with nothing in it starts nothing.</summary>
        public void ConfirmSelection()
        {
            if (items.Count > 0 && selected != null) OnStartGame?.Invoke(selected.Set, selected.Difficulty);
        }
    }
}
