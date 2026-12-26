using System.Collections.Generic;
using System.Linq;

namespace OpenRT.Beatmaps
{
    /// <summary>
    /// What the player has chosen about the layouts of each number of lanes. Layouts with the same number of lanes play each
    /// other's charts, and a layout gives the keys, the look and which charts are listed at first, those made for it. One
    /// layout of a number of lanes is chosen at a time, and each can be told to list the charts of others as well.
    /// Immutable.
    /// </summary>
    public sealed class LaneLayouts
    {
        /// <summary>Nothing chosen and nothing shown besides.</summary>
        public static LaneLayouts Default { get; } = new(new Dictionary<int, KeymodeKey>(), new HashSet<(KeymodeKey, KeymodeKey)>());

        // By number of lanes.
        private readonly Dictionary<int, KeymodeKey> chosen;
        private readonly HashSet<(KeymodeKey Layout, KeymodeKey Other)> shown;

        private LaneLayouts(Dictionary<int, KeymodeKey> chosen, HashSet<(KeymodeKey Layout, KeymodeKey Other)> shown)
        {
            this.chosen = chosen;
            this.shown = shown;
        }

        /// <summary>The layouts chosen, in the order of their numbers of lanes.</summary>
        public IEnumerable<KeymodeKey> Choices => chosen.OrderBy(choice => choice.Key).Select(choice => choice.Value);

        /// <summary>Each layout told to list another's charts as well, with that other one, in order.</summary>
        public IEnumerable<(KeymodeKey Layout, KeymodeKey Other)> AlsoShown =>
            shown.OrderBy(pair => pair.Layout).ThenBy(pair => pair.Other);

        /// <summary>
        /// The layout <paramref name="lanes"/> lanes start with: 7K+1 for 8, 14K+2 for 16, else one block without a scratch.
        /// </summary>
        public static KeymodeKey UsualLayout(int lanes) => lanes switch
        {
            8 => KeymodeKey.Vsrg(8, 1UL),
            16 => KeymodeKey.Vsrg(16, KeymodeKey.EdgeScratches(16)),
            _ => KeymodeKey.Vsrg(lanes)
        };

        /// <summary>
        /// The layouts of <paramref name="lanes"/> lanes that can be chosen, in the order they are listed, with a library
        /// whose charts are made for <paramref name="library"/>. Where the game names several they are those and any other the
        /// library has charts of; where it names one, those the library has charts of, or else that one.
        /// </summary>
        public static IReadOnlyList<KeymodeKey> Offered(int lanes, IReadOnlyList<KeymodeKey> library)
        {
            var named = KeymodeKey.LayoutsWith(lanes);
            var charted = library.Where(layout => layout.Mode == GameMode.Vsrg && layout.KeyCount == lanes);
            if (named.Count != 1) return named.Union(charted).Order().ToList();
            var own = charted.Distinct().Order().ToList();
            return own.Count > 0 ? own : named;
        }

        /// <summary>
        /// The layout in use for <paramref name="lanes"/> lanes: the one chosen where it is offered. Without a choice it is
        /// the usual one, or, where the library has charts of these lanes and none made for that one, the first it has
        /// charts of.
        /// </summary>
        public KeymodeKey Chosen(int lanes, IReadOnlyList<KeymodeKey> library)
        {
            var offered = Offered(lanes, library);
            if (chosen.TryGetValue(lanes, out var layout) && offered.Contains(layout)) return layout;
            var usual = UsualLayout(lanes);
            if (offered.Contains(usual) && library.Contains(usual)) return usual;
            foreach (var other in offered)
            {
                if (library.Contains(other)) return other;
            }
            return offered.Contains(usual) ? usual : offered[0];
        }

        /// <summary>
        /// Whether <paramref name="layout"/> lists charts made for <paramref name="own"/>: its own always, and another with
        /// as many lanes where it was told to.
        /// </summary>
        public bool Shows(KeymodeKey layout, KeymodeKey own) =>
            layout == own || (layout.IsInterchangeableWith(own) && shown.Contains((layout, own)));

        /// <summary>
        /// The layout a chart made for <paramref name="own"/> is reached in: the one in use for its lanes where that lists
        /// it, else its own, so that it is never looked for in a list without it.
        /// </summary>
        public KeymodeKey LayoutFor(KeymodeKey own, IReadOnlyList<KeymodeKey> library)
        {
            if (own.Mode != GameMode.Vsrg) return own;
            var layout = Chosen(own.KeyCount, library);
            return Shows(layout, own) ? layout : own;
        }

        /// <summary>These choices with <paramref name="layout"/> chosen for its number of lanes.</summary>
        public LaneLayouts With(KeymodeKey layout)
        {
            if (layout.Mode != GameMode.Vsrg || (chosen.TryGetValue(layout.KeyCount, out var old) && old == layout)) return this;
            var next = new Dictionary<int, KeymodeKey>(chosen) { [layout.KeyCount] = layout };
            return new LaneLayouts(next, shown);
        }

        /// <summary>
        /// These choices with <paramref name="layout"/> chosen where nothing is chosen for its number of lanes; a choice
        /// already made stays, also while it is not offered.
        /// </summary>
        public LaneLayouts Keeping(KeymodeKey layout) => chosen.ContainsKey(layout.KeyCount) ? this : With(layout);

        /// <summary>
        /// These choices once a chart made for <paramref name="own"/> has been opened, with a library whose charts are made
        /// for <paramref name="library"/>: the layout in use for its lanes stays the one in use, and lists charts of the
        /// chart's kind as well where it did not.
        /// </summary>
        public LaneLayouts Opening(KeymodeKey own, IReadOnlyList<KeymodeKey> library)
        {
            if (own.Mode != GameMode.Vsrg) return this;
            var inUse = Chosen(own.KeyCount, library);
            // WithShown leaves a layout's own charts as they are.
            return Keeping(inUse).WithShown(inUse, own, listed: true);
        }

        /// <summary>
        /// These choices with <paramref name="layout"/> told to list, or no longer to list, the charts made for
        /// <paramref name="other"/>; unchanged unless the two are different layouts with the same number of lanes.
        /// </summary>
        public LaneLayouts WithShown(KeymodeKey layout, KeymodeKey other, bool listed)
        {
            if (layout.Mode != GameMode.Vsrg || layout == other || !layout.IsInterchangeableWith(other)
                || shown.Contains((layout, other)) == listed)
                return this;
            var next = new HashSet<(KeymodeKey Layout, KeymodeKey Other)>(shown);
            if (listed) next.Add((layout, other));
            else next.Remove((layout, other));
            return new LaneLayouts(chosen, next);
        }
    }
}
