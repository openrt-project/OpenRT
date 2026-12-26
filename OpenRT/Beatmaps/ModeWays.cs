using System.Collections.Generic;
using System.Linq;

namespace OpenRT.Beatmaps
{
    /// <summary>
    /// The way each number of lanes is played in. Keymodes with the same number of lanes list the same charts, and the one
    /// chosen among them gives the keys, look and settings those are played with. Immutable.
    /// </summary>
    public sealed class ModeWays
    {
        /// <summary>Nothing chosen: each number of lanes is played in its <see cref="DefaultWay"/>.</summary>
        public static ModeWays Default { get; } = new(new Dictionary<int, KeymodeKey>());

        // By number of lanes, only where the way differs from the default.
        private readonly Dictionary<int, KeymodeKey> chosen;

        private ModeWays(Dictionary<int, KeymodeKey> chosen) => this.chosen = chosen;

        /// <summary>The ways chosen that differ from the default, in the order of their numbers of lanes.</summary>
        public IEnumerable<KeymodeKey> Choices => chosen.OrderBy(choice => choice.Key).Select(choice => choice.Value);

        /// <summary>
        /// The way <paramref name="lanes"/> lanes are played in while none is chosen: 7K+1 for 8, 14K+2 for 16, else the
        /// keymode of one block without a scratch.
        /// </summary>
        public static KeymodeKey DefaultWay(int lanes) => lanes switch
        {
            8 => KeymodeKey.Vsrg(8, 1UL),
            16 => KeymodeKey.Vsrg(16, KeymodeKey.EdgeScratches(16)),
            _ => KeymodeKey.Vsrg(lanes)
        };

        /// <summary>
        /// The ways <paramref name="lanes"/> lanes can be played in, in the order they are listed. Where the game names one
        /// keymode with that many lanes, they are the layouts <paramref name="library"/> has charts of, or else that one.
        /// </summary>
        public static IReadOnlyList<KeymodeKey> WaysOf(int lanes, IReadOnlyList<KeymodeKey> library)
        {
            var named = KeymodeKey.LayoutsWith(lanes);
            if (named.Count != 1) return named;
            var own = library.Where(layout => layout.Mode == GameMode.Vsrg && layout.KeyCount == lanes).Distinct().Order().ToList();
            return own.Count > 0 ? own : named;
        }

        /// <summary>The one of <paramref name="ways"/>, all of <paramref name="lanes"/> lanes, that is chosen.</summary>
        public KeymodeKey Among(int lanes, IReadOnlyList<KeymodeKey> ways)
        {
            if (chosen.TryGetValue(lanes, out var way) && ways.Contains(way)) return way;
            var usual = DefaultWay(lanes);
            return ways.Contains(usual) ? usual : ways[0];
        }

        /// <summary>
        /// The keymode a chart whose own layout is <paramref name="own"/> is played in, with a library of
        /// <paramref name="library"/>'s layouts. A chart the library does not hold, such as one of a replay, keeps its own
        /// layout where the game names one keymode with its lanes.
        /// </summary>
        public KeymodeKey PlayIn(KeymodeKey own, IReadOnlyList<KeymodeKey> library)
        {
            if (own.Mode != GameMode.Vsrg) return own;
            var ways = WaysOf(own.KeyCount, library);
            if (KeymodeKey.LayoutsWith(own.KeyCount).Count == 1 && !ways.Contains(own)) return own;
            return Among(own.KeyCount, ways);
        }

        /// <summary>These ways with <paramref name="way"/> chosen for its number of lanes.</summary>
        public ModeWays With(KeymodeKey way)
        {
            if (way.Mode != GameMode.Vsrg) return this;
            bool usual = way == DefaultWay(way.KeyCount);
            if (chosen.TryGetValue(way.KeyCount, out var old) ? old == way : usual) return this;
            var next = new Dictionary<int, KeymodeKey>(chosen);
            if (usual) next.Remove(way.KeyCount);
            else next[way.KeyCount] = way;
            return new ModeWays(next);
        }
    }
}
