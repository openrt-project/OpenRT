using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Beatmaps;
using OpenRT.Localization;

namespace OpenRT.UI.Screens
{
    /// <summary>
    /// A switch under a tab's chosen layout: whether it lists the charts made for <paramref name="Layout"/> as well.
    /// </summary>
    public readonly record struct LayoutSwitch(KeymodeKey Layout, bool On);

    /// <summary>A RhythmTyper keymode variation and how many charts of it the library holds.</summary>
    public readonly record struct TypingVariationCount(TypingVariation Variation, int ChartCount);

    /// <summary>A switch under the RhythmTyper tab's chosen variation: whether it lists charts of <paramref name="Variation"/> as well.</summary>
    public readonly record struct TypingVariationSwitch(TypingVariation Variation, bool On, int ChartCount);

    /// <summary>
    /// One mode tab of the Song Select top bar: RhythmTyper, or a number of lanes, with the difficulty and song counts of
    /// all its charts. <paramref name="Keymode"/> is the layout in use.
    /// </summary>
    public readonly record struct SongSelectKeymodeTab(KeymodeKey Keymode, int ChartCount, int SongCount = 0)
    {
        /// <summary>
        /// Player-facing tab label such as <c>"RhythmTyper"</c>, <c>"RhythmTyper · 40K"</c>, <c>"RhythmTyper · 30K + 31K"</c>,
        /// <c>"RhythmTyper · All"</c>, <c>"4K"</c>, <c>"7K"</c>, or <c>"7K+1"</c>.
        /// </summary>
        public string Label
        {
            get
            {
                if (Keymode.Mode != GameMode.Typing || TypingChoice is not { } primary)
                    return TextNames.Mode(Keymode);

                var shown = ShownTypingVariations(primary, TypingAlsoShow);
                if (shown.Count == 1 && shown[0] == Beatmaps.TypingVariations.Default)
                    return TextNames.Mode(Keymode);

                string filter = shown.Count == Beatmaps.TypingVariations.All.Count
                    ? Texts.SongSelect.TypingVariationsAll()
                    : string.Join(" + ", shown.Select(TextNames.TypingVariation));
                return Texts.SongSelect.TypingTabFiltered(TextNames.Mode(Keymode), filter);
            }
        }

        /// <summary>The layouts the tab can be switched to, <see cref="Keymode"/> among them; null for RhythmTyper.</summary>
        public IReadOnlyList<KeymodeKey>? Layouts { get; init; }

        /// <summary>Whether there is a Mania lane layout to choose.</summary>
        public bool HasLayouts => Layouts is { Count: > 1 };

        /// <summary>The other layouts whose charts <see cref="Keymode"/> can list as well, in order; null for RhythmTyper.</summary>
        public IReadOnlyList<LayoutSwitch>? AlsoShow { get; init; }

        /// <summary>The primary RhythmTyper keymode variation chosen; null for Mania tabs.</summary>
        public TypingVariation? TypingChoice { get; init; }

        /// <summary>All four RhythmTyper keymode variations with their live chart counts; null for Mania tabs.</summary>
        public IReadOnlyList<TypingVariationCount>? TypingVariations { get; init; }

        /// <summary>The other RhythmTyper variations whose charts can be listed alongside <see cref="TypingChoice"/>; null for Mania tabs.</summary>
        public IReadOnlyList<TypingVariationSwitch>? TypingAlsoShow { get; init; }

        /// <summary>Whether this tab opens a dropdown menu (Mania layouts or RhythmTyper keymode variations).</summary>
        public bool HasTabMenu => HasLayouts || TypingVariations is { Count: > 1 };

        /// <summary>How many of the tab's charts <see cref="Keymode"/> lists.</summary>
        public int ListedCount { get; init; }

        /// <summary>Whether the header keeps this tab in view when the tabs do not all fit: a core mode that has songs.</summary>
        public bool StaysInView => SongCount > 0 && SongSelectKeymodeTabs.IsCore(Keymode);

        private static List<TypingVariation> ShownTypingVariations(TypingVariation primary, IReadOnlyList<TypingVariationSwitch>? alsoShow)
        {
            var shown = new List<TypingVariation>(Beatmaps.TypingVariations.All.Count) { primary };
            if (alsoShow != null)
            {
                for (int i = 0; i < alsoShow.Count; i++)
                {
                    if (alsoShow[i].On && !shown.Contains(alsoShow[i].Variation))
                        shown.Add(alsoShow[i].Variation);
                }
            }
            shown.Sort();
            return shown;
        }
    }

    /// <summary>
    /// Tracks the mode tabs, one for RhythmTyper and one for each number of lanes: those of the core modes
    /// (<c>RhythmTyper | 4K | 7K | 7K+1</c>) always, and any other that has charts. Also the remembered chart of each tab,
    /// <c>Ctrl+Tab</c> cycling, and mode-aware empty-library hints for Song Select.
    /// </summary>
    public sealed class SongSelectKeymodeTabs
    {
        public const string OpenFolderAction = "open-folder";
        public const string AddSongFolderAction = "add-song-folder";

        /// <summary>The modes whose tabs the Song Select mode switcher always shows, even with 0 charts.</summary>
        public static IReadOnlyList<KeymodeKey> CoreKeymodes { get; } = new[]
        {
            KeymodeKey.Typing,
            KeymodeKey.Vsrg(4),
            KeymodeKey.Vsrg(7),
            KeymodeKey.Vsrg(8, 1UL)
        };

        /// <summary>Whether the tab of <paramref name="keymode"/> is that of one of <see cref="CoreKeymodes"/>.</summary>
        public static bool IsCore(KeymodeKey keymode)
        {
            for (int i = 0; i < CoreKeymodes.Count; i++)
            {
                if (CoreKeymodes[i].IsInterchangeableWith(keymode)) return true;
            }
            return false;
        }

        private sealed record SelectionBookmark(
            BeatmapDifficulty? Difficulty,
            string? ChartHash,
            string? Place,
            string DifficultyName);

        private readonly Dictionary<KeymodeKey, SelectionBookmark> rememberedByKeymode = new();
        private SongSelectKeymodeTab[] tabs;
        private int activeIndex;

        public SongSelectKeymodeTabs() => tabs = Build(Array.Empty<BeatmapSet>()).Tabs;

        public IReadOnlyList<SongSelectKeymodeTab> Tabs => tabs;

        private LaneLayouts choices = LaneLayouts.Default;

        /// <summary>The layouts chosen and what each lists; the tabs are named by it. Setting it names them anew.</summary>
        public LaneLayouts Choices
        {
            get => choices;
            set
            {
                choices = value;
                tabs = Named(tabs, LibraryLayouts, charted, typingCharted, value);
            }
        }

        // How many charts were made for each own layout, as last built.
        private IReadOnlyDictionary<KeymodeKey, int> charted = new Dictionary<KeymodeKey, int>();

        // How many RhythmTyper charts exist for each keymode variation, as last built.
        private IReadOnlyDictionary<TypingVariation, int> typingCharted = new Dictionary<TypingVariation, int>();

        /// <summary>The own layouts of the charts the tabs were last built from; a new list after each build.</summary>
        public IReadOnlyList<KeymodeKey> LibraryLayouts { get; private set; } = Array.Empty<KeymodeKey>();

        /// <summary>All core and installed tab labels in display order, in the words in use; a new list each time.</summary>
        public IReadOnlyList<string> Labels => Array.ConvertAll(tabs, static tab => tab.Label);

        /// <summary>Tab labels shown in the persistent header mode switcher.</summary>
        public IReadOnlyList<string> VisibleLabels => tabs.Length > 1 ? Labels : Array.Empty<string>();

        public int ActiveIndex => activeIndex;

        public KeymodeKey? ActiveKeymode => tabs.Length > 0 ? tabs[activeIndex].Keymode : null;

        public GameMode ActiveMode => ActiveKeymode?.Mode ?? GameMode.Typing;

        /// <summary>
        /// Whether the active tab stays when the library changes, because it has shown songs or was chosen; else the first tab
        /// with songs takes its place.
        /// </summary>
        public bool Pinned { get; private set; }

        public int ActiveChartCount => tabs.Length > 0 ? tabs[activeIndex].ChartCount : 0;

        /// <summary>
        /// Builds deterministic mode tabs from <paramref name="library"/>: RhythmTyper, then one for each number of lanes in
        /// their order. The core modes are there even at 0 charts, and each tab is named by the layout it starts with.
        /// </summary>
        public static IReadOnlyList<SongSelectKeymodeTab> BuildTabs(IEnumerable<BeatmapSet> library) => Build(library).Tabs;

        /// <summary>The tabs of a library with the own layouts of its charts.</summary>
        internal readonly record struct Built(
            SongSelectKeymodeTab[] Tabs,
            KeymodeKey[] Layouts,
            IReadOnlyDictionary<KeymodeKey, int> Charts,
            IReadOnlyDictionary<TypingVariation, int> TypingCharts)
        {
            /// <summary>Whether there is a tab for the lanes of <paramref name="keymode"/>.</summary>
            public bool Has(KeymodeKey keymode) => Array.Exists(Tabs, tab => tab.Keymode.IsInterchangeableWith(keymode));

            /// <summary>The first tab with a chart, else the first tab.</summary>
            public KeymodeKey First =>
                Array.Find(Tabs, static tab => tab.ChartCount > 0) is { ChartCount: > 0 } listed ? listed.Keymode : Tabs[0].Keymode;
        }

        // The keymode that stands for every keymode of one tab.
        private static KeymodeKey TabOf(KeymodeKey keymode) =>
            keymode.Mode == GameMode.Vsrg ? KeymodeKey.Vsrg(keymode.KeyCount) : keymode;

        // The tabs named by the layouts chosen: the counts stay, since a tab counts every chart of its lanes. It passes
        // over the library's layouts, never its charts.
        private static SongSelectKeymodeTab[] Named(SongSelectKeymodeTab[] tabs, IReadOnlyList<KeymodeKey> library,
            IReadOnlyDictionary<KeymodeKey, int> charted, IReadOnlyDictionary<TypingVariation, int> typingCharted, LaneLayouts chosen)
        {
            var named = new SongSelectKeymodeTab[tabs.Length];
            for (int i = 0; i < tabs.Length; i++)
            {
                var tab = tabs[i];
                if (tab.Keymode.Mode == GameMode.Vsrg)
                {
                    int lanes = tab.Keymode.KeyCount;
                    var layout = chosen.Chosen(lanes, library);
                    var others = library.Where(own => own.Mode == GameMode.Vsrg && own.KeyCount == lanes)
                        // One switched on whose charts have gone can still be switched off.
                        .Concat(chosen.AlsoShown.Where(pair => pair.Layout == layout).Select(pair => pair.Other))
                        .Where(other => other != layout).Distinct().Order()
                        .Select(other => new LayoutSwitch(other, chosen.Shows(layout, other))).ToList();
                    int listed = charted.Where(made => chosen.Shows(layout, made.Key)).Sum(made => made.Value);
                    tab = tab with { Keymode = layout, Layouts = LaneLayouts.Offered(lanes, library), AlsoShow = others, ListedCount = listed };
                }
                else
                {
                    var primary = chosen.TypingChoice;
                    var variations = new TypingVariationCount[TypingVariations.All.Count];
                    var others = new List<TypingVariationSwitch>(TypingVariations.All.Count - 1);
                    int listed = 0;
                    for (int v = 0; v < TypingVariations.All.Count; v++)
                    {
                        var variation = TypingVariations.All[v];
                        int count = typingCharted.GetValueOrDefault(variation);
                        variations[v] = new TypingVariationCount(variation, count);
                        bool shown = chosen.ShowsTyping(primary, variation);
                        if (shown) listed += count;
                        if (variation != primary)
                            others.Add(new TypingVariationSwitch(variation, shown, count));
                    }
                    tab = tab with
                    {
                        TypingChoice = primary,
                        TypingVariations = variations,
                        TypingAlsoShow = others,
                        ListedCount = listed
                    };
                }
                named[i] = tab;
            }
            return named;
        }

        /// <summary><see cref="BuildTabs"/>, on any thread: it passes over every chart of <paramref name="library"/>.</summary>
        internal static Built Build(IEnumerable<BeatmapSet> library)
        {
            ArgumentNullException.ThrowIfNull(library);
            var owns = new Dictionary<KeymodeKey, int>();
            var typingOwns = new Dictionary<TypingVariation, int>(TypingVariations.All.Count);
            var counts = new Dictionary<KeymodeKey, int>(CoreKeymodes.Count);
            for (int i = 0; i < CoreKeymodes.Count; i++)
                counts[TabOf(CoreKeymodes[i])] = 0;

            var songs = new Dictionary<KeymodeKey, int>(CoreKeymodes.Count);
            var inSet = new HashSet<KeymodeKey>();
            foreach (var set in library)
            {
                if (set?.Difficulties == null) continue;
                inSet.Clear();
                for (int i = 0; i < set.Difficulties.Count; i++)
                {
                    var diff = set.Difficulties[i];
                    var own = diff.Keymode;
                    if (!own.IsValid) continue;
                    owns[own] = owns.GetValueOrDefault(own) + 1;
                    if (own.Mode == GameMode.Typing)
                    {
                        var variation = diff.TypingVariation;
                        typingOwns[variation] = typingOwns.GetValueOrDefault(variation) + 1;
                    }
                    var tab = TabOf(own);
                    counts.TryGetValue(tab, out int current);
                    counts[tab] = current + 1;
                    if (!inSet.Add(tab)) continue;
                    songs.TryGetValue(tab, out int songCount);
                    songs[tab] = songCount + 1;
                }
            }

            var result = new SongSelectKeymodeTab[counts.Count];
            int idx = 0;
            foreach (var kv in counts)
                result[idx++] = new SongSelectKeymodeTab(kv.Key, kv.Value, songs.GetValueOrDefault(kv.Key));

            // RhythmTyper first, then by the number of lanes, so that no tab moves when a layout is chosen.
            Array.Sort(result, static (a, b) => a.Keymode.CompareTo(b.Keymode));
            var layouts = new KeymodeKey[owns.Count];
            owns.Keys.CopyTo(layouts, 0);
            Array.Sort(layouts);
            return new Built(Named(result, layouts, owns, typingOwns, LaneLayouts.Default), layouts, owns, typingOwns);
        }

        /// <summary>Rebuilds the tab list from <paramref name="library"/> while keeping the active or preferred tab.</summary>
        public void Rebuild(IEnumerable<BeatmapSet> library, KeymodeKey? preferredKeymode = null) =>
            Rebuild(Build(library), preferredKeymode);

        /// <summary><see cref="Rebuild(IEnumerable{BeatmapSet}, KeymodeKey?)"/> with tabs already built from the library.</summary>
        internal void Rebuild(Built built, KeymodeKey? preferredKeymode = null)
        {
            KeymodeKey? previous = ActiveKeymode;
            tabs = Named(built.Tabs, built.Layouts, built.Charts, built.TypingCharts, choices);
            LibraryLayouts = built.Layouts;
            charted = built.Charts;
            typingCharted = built.TypingCharts;

            if (tabs.Length == 0)
            {
                activeIndex = 0;
                return;
            }

            if (preferredKeymode is KeymodeKey pref && TryFindIndex(pref, out int prefIndex))
            {
                activeIndex = prefIndex;
                // A tab that only takes the place of one that is gone has neither shown songs nor been chosen.
                Pinned = tabs[prefIndex].ChartCount > 0 || (Pinned && previous is { } before && before.IsInterchangeableWith(pref));
                return;
            }

            if (Pinned && previous is KeymodeKey prev && TryFindIndex(prev, out int prevIndex))
            {
                activeIndex = prevIndex;
                return;
            }

            for (int i = 0; i < tabs.Length; i++)
            {
                if (tabs[i].ChartCount > 0)
                {
                    activeIndex = i;
                    Pinned = true;
                    return;
                }
            }

            activeIndex = 0;
        }

        /// <summary>Selects the tab at <paramref name="index"/>; returns true when the active tab changed.</summary>
        public bool SelectTab(int index)
        {
            if (tabs.Length <= 1 || index < 0 || index >= tabs.Length || index == activeIndex)
                return false;
            activeIndex = index;
            Pinned = true;
            return true;
        }

        /// <summary>Selects the tab of <paramref name="keymode"/>'s lanes; returns true when the active tab changed.</summary>
        public bool SelectKeymode(KeymodeKey keymode)
        {
            if (!TryFindIndex(keymode, out int idx))
                return false;
            Pinned = true;
            if (idx == activeIndex)
                return false;
            activeIndex = idx;
            return true;
        }

        /// <summary>Cycles the active tab forward (<paramref name="direction"/> &gt;= 0) or backward (&lt; 0), wrapping at the ends.</summary>
        public bool Cycle(int direction)
        {
            if (tabs.Length <= 1)
                return false;
            int step = direction >= 0 ? 1 : -1;
            activeIndex = (activeIndex + step + tabs.Length) % tabs.Length;
            Pinned = true;
            return true;
        }

        /// <summary>Remembers the selected chart under its tab, so switching tabs restores it later.</summary>
        public void RememberSelection(BeatmapSet? set, BeatmapDifficulty? difficulty)
        {
            if (difficulty == null || !difficulty.Keymode.IsValid)
                return;
            rememberedByKeymode[TabOf(difficulty.Keymode)] = new SelectionBookmark(
                difficulty,
                string.IsNullOrEmpty(difficulty.ChartHash) ? null : difficulty.ChartHash,
                string.IsNullOrEmpty(set?.Place) ? null : set.Place,
                difficulty.Name);
        }

        /// <summary>
        /// Resolves the remembered chart for <paramref name="keymode"/> from <paramref name="items"/>, falling back
        /// to the first listed item when the previous chart is absent.
        /// </summary>
        public ChartListItem? ResolveSelection(KeymodeKey keymode, IReadOnlyList<ChartListItem> items)
        {
            if (items == null || items.Count == 0)
                return null;

            if (rememberedByKeymode.TryGetValue(TabOf(keymode), out var bookmark))
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (ReferenceEquals(items[i].Difficulty, bookmark.Difficulty))
                        return items[i];
                }

                // Charts of one song can hold the same notes: the one that was chosen has its place and its name.
                ChartListItem? alike = null;
                bool alikeNamed = false;
                for (int i = 0; i < items.Count && !string.IsNullOrEmpty(bookmark.ChartHash); i++)
                {
                    if (!string.Equals(items[i].Difficulty.ChartHash, bookmark.ChartHash, StringComparison.OrdinalIgnoreCase)) continue;
                    bool named = string.Equals(items[i].Difficulty.Name, bookmark.DifficultyName, StringComparison.Ordinal);
                    if (named && string.Equals(items[i].Set.Place, bookmark.Place, StringComparison.Ordinal)) return items[i];
                    if (alike == null || (named && !alikeNamed)) (alike, alikeNamed) = (items[i], named);
                }
                if (alike != null) return alike;

                if (bookmark.Place != null)
                {
                    for (int i = 0; i < items.Count; i++)
                    {
                        if (string.Equals(items[i].Set.Place, bookmark.Place, StringComparison.Ordinal)
                            && string.Equals(items[i].Difficulty.Name, bookmark.DifficultyName, StringComparison.Ordinal))
                            return items[i];
                    }
                }
            }

            return items[0];
        }

        /// <summary>Heading shown on the mode-aware empty-library card.</summary>
        public static string EmptyLibraryHeading(KeymodeKey? activeKeymode) =>
            activeKeymode is { } km
                ? Texts.SongSelect.ModeEmpty(TextNames.Mode(km))
                : Texts.SongSelect.LibraryEmpty();

        /// <summary>
        /// How to get charts into an empty library or mode, in one short sentence under <see cref="EmptyLibraryHeading"/>, which
        /// says what is missing.
        /// </summary>
        public static string EmptyLibraryMessage(KeymodeKey? activeKeymode) =>
            Texts.SongSelect.ModeEmptyHelp(activeKeymode is { Mode: GameMode.Vsrg } ? ".osz" : ".rtm");

        /// <summary>The words on the button of <paramref name="action"/>; what is no action of this class shows as it is.</summary>
        public static string EmptyActionLabel(string action) => action switch
        {
            OpenFolderAction => Texts.Common.OpenFolder(),
            AddSongFolderAction => Texts.SongSelect.AddFolder(),
            _ => action
        };

        /// <summary>Primary and secondary action buttons for an empty library in <paramref name="activeKeymode"/>.</summary>
        public static IReadOnlyList<string> EmptyLibraryActions(KeymodeKey? activeKeymode) =>
            activeKeymode is { Mode: GameMode.Vsrg }
                ? new[] { AddSongFolderAction, OpenFolderAction }
                : new[] { OpenFolderAction, AddSongFolderAction };

        /// <summary>Message shown inside the chart list when no rows are listed while the library is loaded.</summary>
        public static string? EmptyListMessage(string? searchQuery, KeymodeKey? activeKeymode)
        {
            if (!string.IsNullOrEmpty(searchQuery))
                return Texts.SongSelect.SearchEmpty();
            return EmptyLibraryMessage(activeKeymode);
        }

        private bool TryFindIndex(KeymodeKey keymode, out int index)
        {
            for (int i = 0; i < tabs.Length; i++)
            {
                if (tabs[i].Keymode.IsInterchangeableWith(keymode))
                {
                    index = i;
                    return true;
                }
            }
            index = -1;
            return false;
        }
    }
}
