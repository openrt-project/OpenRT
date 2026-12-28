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
        /// <summary>No choice made: each layout lists what <see cref="ListsAtFirst"/> gives it.</summary>
        public static LaneLayouts Default { get; } =
            new(new Dictionary<int, KeymodeKey>(), new HashSet<(KeymodeKey, KeymodeKey)>(), new HashSet<(KeymodeKey, KeymodeKey)>());

        // By number of lanes.
        private readonly Dictionary<int, KeymodeKey> chosen;
        private readonly HashSet<(KeymodeKey Layout, KeymodeKey Other)> shown;
        // Only pairs that are listed at first.
        private readonly HashSet<(KeymodeKey Layout, KeymodeKey Other)> hidden;

        private LaneLayouts(
            Dictionary<int, KeymodeKey> chosen,
            HashSet<(KeymodeKey Layout, KeymodeKey Other)> shown,
            HashSet<(KeymodeKey Layout, KeymodeKey Other)> hidden)
        {
            this.chosen = chosen;
            this.shown = shown;
            this.hidden = hidden;
        }

        /// <summary>The layouts chosen, in the order of their numbers of lanes.</summary>
        public IEnumerable<KeymodeKey> Choices => chosen.OrderBy(choice => choice.Key).Select(choice => choice.Value);

        /// <summary>Each layout told to list another's charts as well, with that other one, in order.</summary>
        public IEnumerable<(KeymodeKey Layout, KeymodeKey Other)> AlsoShown =>
            shown.OrderBy(pair => pair.Layout).ThenBy(pair => pair.Other);

        /// <summary>Each layout told not to list charts that <see cref="ListsAtFirst"/> gives it, with their own layout, in order.</summary>
        public IEnumerable<(KeymodeKey Layout, KeymodeKey Other)> Hidden =>
            hidden.OrderBy(pair => pair.Layout).ThenBy(pair => pair.Other);

        /// <summary>
        /// Whether <paramref name="layout"/> lists charts made for <paramref name="own"/> until it is told not to: its own,
        /// and one block of lanes those whose file names neither scratch nor halves, however <see cref="KeymodeKey.Own"/>
        /// reads them. So 12K lists the 12 key charts of osu!mania, which are 6K Double.
        /// </summary>
        public static bool ListsAtFirst(KeymodeKey layout, KeymodeKey own) =>
            layout == own || (layout.Mode == GameMode.Vsrg && layout == KeymodeKey.Vsrg(layout.KeyCount)
                && own == KeymodeKey.Own(GameMode.Vsrg, layout.KeyCount, 0UL, twoHalves: false));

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
        /// the usual one, or, where the library has charts of these lanes and none that one lists at first, the first that
        /// lists some.
        /// </summary>
        public KeymodeKey Chosen(int lanes, IReadOnlyList<KeymodeKey> library)
        {
            var offered = Offered(lanes, library);
            if (chosen.TryGetValue(lanes, out var layout) && offered.Contains(layout)) return layout;
            var usual = UsualLayout(lanes);
            if (offered.Contains(usual) && ListsAny(usual)) return usual;
            foreach (var other in offered)
            {
                if (ListsAny(other)) return other;
            }
            return offered.Contains(usual) ? usual : offered[0];

            bool ListsAny(KeymodeKey candidate) => library.Any(own => ListsAtFirst(candidate, own));
        }

        /// <summary>
        /// Whether <paramref name="layout"/> lists charts made for <paramref name="own"/>: its own always, and those of
        /// another with as many lanes where it was told to or, unless it was told not to, does so at first.
        /// </summary>
        public bool Shows(KeymodeKey layout, KeymodeKey own) =>
            layout == own || (layout.IsInterchangeableWith(own)
                && (ListsAtFirst(layout, own) ? !hidden.Contains((layout, own)) : shown.Contains((layout, own))));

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
            return new LaneLayouts(next, shown, hidden);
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
                || Shows(layout, other) == listed)
                return this;
            bool atFirst = ListsAtFirst(layout, other);
            var next = new HashSet<(KeymodeKey Layout, KeymodeKey Other)>(atFirst ? hidden : shown);
            if (atFirst != listed) next.Add((layout, other));
            else next.Remove((layout, other));
            return atFirst ? new LaneLayouts(chosen, shown, next) : new LaneLayouts(chosen, next, hidden);
        }
    }
}
