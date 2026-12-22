using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenRT.UI.Screens
{
    /// <summary>Which mode tabs the header shows and which it puts behind its More tab, as positions in the tab list.</summary>
    public readonly record struct KeymodeTabSplit(IReadOnlyList<int> Shown, IReadOnlyList<int> More);

    /// <summary>Fits the header's mode tabs into the room they have.</summary>
    public static class KeymodeTabOverflow
    {
        // The positions 0, 1, 2 and so on of the last row laid out, kept so that a row that fits, the usual case, builds no lists
        // per frame.
        private static volatile int[] allPositions = Array.Empty<int>();

        /// <summary>
        /// Every tab when they all fit <paramref name="available"/>. Otherwise the active tab and the modes that stay in view
        /// (<see cref="SongSelectKeymodeTab.StaysInView"/>) are shown, in their order, and the rest go behind More. Where even
        /// those are too wide, kept tabs are moved behind More from the end; the active tab always stays.
        /// </summary>
        /// <param name="widths">The width of each tab.</param>
        /// <param name="modes">The mode of each tab, in the same order.</param>
        /// <param name="gap">The space between two tabs.</param>
        /// <param name="padding">The space the row takes besides its tabs and gaps.</param>
        /// <param name="moreWidth">The width of the More tab.</param>
        public static KeymodeTabSplit Split(
            IReadOnlyList<float> widths, IReadOnlyList<SongSelectKeymodeTab> modes, int active, float gap, float padding, float moreWidth,
            float available)
        {
            ArgumentNullException.ThrowIfNull(widths);
            ArgumentNullException.ThrowIfNull(modes);
            float whole = padding - gap;
            for (int i = 0; i < widths.Count; i++) whole += widths[i] + gap;
            if (widths.Count <= 1 || whole <= available)
                return new KeymodeTabSplit(Positions(widths.Count), Array.Empty<int>());

            var all = Positions(widths.Count);
            var shown = all.Where(i => i == active || (i < modes.Count && modes[i].StaysInView)).ToList();

            float Taken() => padding + moreWidth + shown.Sum(i => widths[i]) + gap * shown.Count;
            for (int i = shown.Count - 1; i >= 0 && Taken() > available; i--)
            {
                if (shown[i] != active) shown.RemoveAt(i);
            }
            return new KeymodeTabSplit(shown, all.Except(shown).ToList());
        }

        private static int[] Positions(int count)
        {
            var positions = allPositions;
            if (positions.Length != count) allPositions = positions = Enumerable.Range(0, count).ToArray();
            return positions;
        }
    }
}
