using System;
using System.Collections.Generic;

namespace OpenRT.Beatmaps
{
    /// <summary>One listed difficulty and its set.</summary>
    public sealed record ChartListItem(BeatmapSet Set, BeatmapDifficulty Difficulty);

    /// <summary>
    /// Song select's list: every difficulty of the library or a search's matches, in order, with the selection. The list
    /// is replaced whole, so another thread reading <see cref="Items"/> always sees a complete list. Selecting raises
    /// <see cref="OnDifficultySelected"/> (the game switches the music and art); confirming raises <see cref="OnStartGame"/>.
    /// </summary>
    public sealed class ChartList
    {
        private List<ChartListItem> items = new();
        private volatile bool keptView;

        public IReadOnlyList<ChartListItem> Items => items;

        /// <summary>
        /// Whether the current <see cref="Items"/> replaced the list before only to refresh its order or contents
        /// (<see cref="PopulateFiltered"/> with <c>keepView</c>). Read after <see cref="Items"/>: it is set before the list is
        /// swapped in, so a reader that sees the new list sees its value.
        /// </summary>
        public bool KeptView => keptView;

        public int SelectedIndex { get; private set; }

        public BeatmapDifficulty? SelectedDifficulty => SelectedIndex >= 0 && SelectedIndex < items.Count ? items[SelectedIndex].Difficulty : null;

        public BeatmapSet? SelectedSet => SelectedIndex >= 0 && SelectedIndex < items.Count ? items[SelectedIndex].Set : null;

        public event Action<BeatmapSet, BeatmapDifficulty>? OnDifficultySelected;

        public event Action<BeatmapSet, BeatmapDifficulty>? OnStartGame;

        /// <summary>Lists every difficulty of <paramref name="beatmapSets"/> and selects <paramref name="preferred"/> when listed, else the first.</summary>
        public void PopulateBeatmaps(IEnumerable<BeatmapSet> beatmapSets, BeatmapDifficulty? preferred = null)
        {
            var list = new List<ChartListItem>();
            foreach (var set in beatmapSets)
            {
                foreach (var diff in set.Difficulties) list.Add(new ChartListItem(set, diff));
            }
            keptView = false;
            items = list;

            if (items.Count > 0)
            {
                int index = preferred == null ? 0 : Math.Max(0, items.FindIndex(i => i.Difficulty == preferred));
                SelectedIndex = index;
                Select(items[index].Set, items[index].Difficulty);
            }
        }

        /// <summary>
        /// Lists only the given difficulties of each set, in order (search results). The selected difficulty stays
        /// selected when it is still listed, so the music keeps playing; otherwise the first one is selected.
        /// </summary>
        /// <param name="keepView">True when the same search ran again only because ratings arrived (see <see cref="KeptView"/>).</param>
        public void PopulateFiltered(IEnumerable<(BeatmapSet Set, IReadOnlyList<BeatmapDifficulty> Difficulties)> groups, bool keepView = false)
        {
            var keep = SelectedDifficulty;
            var list = new List<ChartListItem>();
            foreach (var (set, difficulties) in groups)
            {
                foreach (var diff in difficulties) list.Add(new ChartListItem(set, diff));
            }

            int kept = keep == null ? -1 : list.FindIndex(i => i.Difficulty == keep);
            SelectedIndex = Math.Max(0, kept);
            keptView = keepView;
            items = list;
            if (list.Count > 0 && kept < 0) Select(list[0].Set, list[0].Difficulty);
        }

        /// <summary>Selects <paramref name="difficulty"/> (marked in the list when it is listed) and raises <see cref="OnDifficultySelected"/>.</summary>
        public void Select(BeatmapSet set, BeatmapDifficulty difficulty)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Difficulty == difficulty)
                {
                    SelectedIndex = i;
                    break;
                }
            }
            OnDifficultySelected?.Invoke(set, difficulty);
        }

        public void SelectPrevious()
        {
            if (items.Count == 0) return;
            SelectedIndex = (SelectedIndex - 1 + items.Count) % items.Count;
            var item = items[SelectedIndex];
            Select(item.Set, item.Difficulty);
        }

        public void SelectNext()
        {
            if (items.Count == 0) return;
            SelectedIndex = (SelectedIndex + 1) % items.Count;
            var item = items[SelectedIndex];
            Select(item.Set, item.Difficulty);
        }

        /// <summary>Starts the selected chart (raises <see cref="OnStartGame"/>).</summary>
        public void ConfirmSelection()
        {
            if (SelectedSet != null && SelectedDifficulty != null) OnStartGame?.Invoke(SelectedSet, SelectedDifficulty);
        }
    }
}
