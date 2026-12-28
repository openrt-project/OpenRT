using System.Collections.Generic;
using System.Linq;

namespace OpenRT.Beatmaps
{
    /// <summary>
    /// Which keymodes list a chart, by the chart's own layout. At first a layout stands in its
    /// <see cref="KeymodeKey.Home"/>. A keymode can be told to list, or to leave out, any layout with its number of lanes,
    /// so one chart can stand in several keymodes. A layout that no keymode would list stands in its home, so no chart is
    /// ever missing from the library. Immutable.
    /// </summary>
    public sealed class ModeLists
    {
        /// <summary>Every layout in its home.</summary>
        public static ModeLists Default { get; } = new(new Dictionary<(KeymodeKey, KeymodeKey), bool>());

        // Whether a keymode lists an own layout, only where that differs from the default.
        private readonly Dictionary<(KeymodeKey Mode, KeymodeKey Own), bool> chosen;

        private ModeLists(Dictionary<(KeymodeKey Mode, KeymodeKey Own), bool> chosen) => this.chosen = chosen;

        /// <summary>The choices that differ from the default, in the order of the keymodes and then of the layouts.</summary>
        public IEnumerable<(KeymodeKey Mode, KeymodeKey Own, bool Listed)> Choices => chosen
            .OrderBy(choice => choice.Key.Mode)
            .ThenBy(choice => choice.Key.Own)
            .Select(choice => (choice.Key.Mode, choice.Key.Own, choice.Value));

        /// <summary>Whether <paramref name="mode"/> lists charts whose own layout is <paramref name="own"/>.</summary>
        public bool Lists(KeymodeKey mode, KeymodeKey own)
        {
            if (mode == own && mode.Mode != GameMode.Vsrg) return true;
            if (mode.Mode != GameMode.Vsrg || !mode.IsInterchangeableWith(own)) return false;
            if (Chooses(mode, own)) return true;
            return mode == own.Home && !ChosenOutsideHome(own);
        }

        /// <summary>Every keymode that lists charts of <paramref name="own"/>, in order; never empty.</summary>
        public IReadOnlyList<KeymodeKey> ModesOf(KeymodeKey own)
        {
            if (own.Mode != GameMode.Vsrg) return new[] { own };
            var modes = new SortedSet<KeymodeKey>();
            if (Lists(own.Home, own)) modes.Add(own.Home);
            foreach (var choice in chosen)
            {
                if (choice.Value && choice.Key.Own == own && choice.Key.Mode.IsInterchangeableWith(own))
                    modes.Add(choice.Key.Mode);
            }
            return modes.ToArray();
        }

        /// <summary>The keymode a chart of <paramref name="own"/> belongs to where none is chosen: its home, or the first that lists it.</summary>
        public KeymodeKey ModeOf(KeymodeKey own) => Lists(own.Home, own) ? own.Home : ModesOf(own)[0];

        /// <summary>
        /// The keymode a chart of <paramref name="own"/> is played in: the chosen one when it lists the chart, else
        /// <see cref="ModeOf"/>.
        /// </summary>
        public KeymodeKey PlayIn(KeymodeKey own, KeymodeKey? chosenMode) =>
            chosenMode is KeymodeKey mode && Lists(mode, own) ? mode : ModeOf(own);

        /// <summary>
        /// Whether <paramref name="mode"/> is the one keymode that lists <paramref name="own"/>, so that it cannot be
        /// told to leave it out.
        /// </summary>
        public bool IsOnlyPlace(KeymodeKey mode, KeymodeKey own) => Lists(mode, own) && ModesOf(own).Count == 1;

        /// <summary>These lists with <paramref name="mode"/> listing, or leaving out, <paramref name="own"/>.</summary>
        public ModeLists With(KeymodeKey mode, KeymodeKey own, bool listed)
        {
            if (mode.Mode != GameMode.Vsrg || !mode.IsInterchangeableWith(own)) return this;
            var next = new Dictionary<(KeymodeKey Mode, KeymodeKey Own), bool>(chosen);
            if (listed == (mode == own.Home)) next.Remove((mode, own));
            else next[(mode, own)] = listed;
            return new ModeLists(next);
        }

        private bool Chooses(KeymodeKey mode, KeymodeKey own) =>
            chosen.TryGetValue((mode, own), out bool listed) ? listed : mode == own.Home;

        private bool ChosenOutsideHome(KeymodeKey own)
        {
            foreach (var choice in chosen)
            {
                if (choice.Value && choice.Key.Own == own && choice.Key.Mode != own.Home) return true;
            }
            return false;
        }
    }
}
