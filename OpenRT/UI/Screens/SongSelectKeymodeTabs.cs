using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;
using OpenRT.Localization;

namespace OpenRT.UI.Screens
{
    /// <summary>One keymode tab shown in the Song Select top bar, with its difficulty and song counts.</summary>
    public readonly record struct SongSelectKeymodeTab(KeymodeKey Keymode, int ChartCount, int SongCount = 0)
    {
        /// <summary>Player-facing tab label such as <c>"RhythmTyper"</c>, <c>"4K"</c>, <c>"7K"</c>, or <c>"7K+1"</c>.</summary>
        public string Label => TextNames.Mode(Keymode);

        /// <summary>Whether the header keeps this tab in view when the tabs do not all fit: a core mode that has songs.</summary>
        public bool StaysInView => SongCount > 0 && SongSelectKeymodeTabs.IsCore(Keymode);
    }

    /// <summary>
    /// Tracks always-visible core mode tabs (<c>RhythmTyper | 4K | 7K | 7K+1</c>) plus any additional installed keycounts,
    /// per-tab remembered chart selections, <c>Ctrl+Tab</c> cycling, and mode-aware empty-library hints for Song Select.
    /// </summary>
    public sealed class SongSelectKeymodeTabs
    {
        public const string OpenFolderAction = "open-folder";
        public const string AddSongFolderAction = "add-song-folder";

        /// <summary>Core mode tabs always shown in the Song Select mode switcher, even when a mode has 0 charts.</summary>
        public static IReadOnlyList<KeymodeKey> CoreKeymodes { get; } = new[]
        {
            KeymodeKey.Typing,
            KeymodeKey.Vsrg(4),
            KeymodeKey.Vsrg(7),
            KeymodeKey.Vsrg(8, 1UL)
        };

        /// <summary>Whether <paramref name="keymode"/> is one of <see cref="CoreKeymodes"/>.</summary>
        public static bool IsCore(KeymodeKey keymode)
        {
            for (int i = 0; i < CoreKeymodes.Count; i++)
            {
                if (CoreKeymodes[i] == keymode) return true;
            }
            return false;
        }

        private sealed record SelectionBookmark(
            BeatmapDifficulty? Difficulty,
            string? ChartHash,
            string? ArchivePath,
            string DifficultyName);

        private readonly Dictionary<KeymodeKey, SelectionBookmark> rememberedByKeymode = new();
        private SongSelectKeymodeTab[] tabs;
        private int activeIndex;

        public SongSelectKeymodeTabs()
        {
            tabs = new SongSelectKeymodeTab[CoreKeymodes.Count];
            for (int i = 0; i < CoreKeymodes.Count; i++)
                tabs[i] = new SongSelectKeymodeTab(CoreKeymodes[i], 0);
        }

        public IReadOnlyList<SongSelectKeymodeTab> Tabs => tabs;

        /// <summary>Which charts each keymode lists; the tabs, their counts and the remembered choices go by it.</summary>
        public ModeLists Lists { get; set; } = ModeLists.Default;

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
        /// Builds deterministic keymode tabs from <paramref name="library"/>: always includes the core modes
        /// (<c>RhythmTyper | 4K | 7K | 7K+1</c>) even at 0 charts, plus any additional installed keymodes ordered by
        /// normal key count, scratch count, and scratch bitmask.
        /// </summary>
        public static IReadOnlyList<SongSelectKeymodeTab> BuildTabs(IEnumerable<BeatmapSet> library, ModeLists? lists = null) =>
            Build(library, lists).Tabs;

        /// <summary>The tabs of a library with the own layouts of its charts.</summary>
        internal readonly record struct Built(SongSelectKeymodeTab[] Tabs, KeymodeKey[] Layouts)
        {
            public bool Has(KeymodeKey keymode) => Array.Exists(Tabs, tab => tab.Keymode == keymode);

            /// <summary>The first tab with a chart, else the first tab.</summary>
            public KeymodeKey First =>
                Array.Find(Tabs, static tab => tab.ChartCount > 0) is { ChartCount: > 0 } listed ? listed.Keymode : Tabs[0].Keymode;
        }

        /// <summary><see cref="BuildTabs"/>, on any thread: it passes over every chart of <paramref name="library"/>.</summary>
        internal static Built Build(IEnumerable<BeatmapSet> library, ModeLists? lists)
        {
            ArgumentNullException.ThrowIfNull(library);
            lists ??= ModeLists.Default;
            var modesOf = new Dictionary<KeymodeKey, IReadOnlyList<KeymodeKey>>();
            var counts = new Dictionary<KeymodeKey, int>(CoreKeymodes.Count);
            for (int i = 0; i < CoreKeymodes.Count; i++)
                counts[CoreKeymodes[i]] = 0;

            var songs = new Dictionary<KeymodeKey, int>(CoreKeymodes.Count);
            var inSet = new HashSet<KeymodeKey>();
            foreach (var set in library)
            {
                if (set?.Difficulties == null) continue;
                inSet.Clear();
                for (int i = 0; i < set.Difficulties.Count; i++)
                {
                    var own = set.Difficulties[i].Keymode;
                    if (!own.IsValid) continue;
                    if (!modesOf.TryGetValue(own, out var modes))
                        modesOf[own] = modes = lists.ModesOf(own);
                    foreach (var keymode in modes)
                    {
                        counts.TryGetValue(keymode, out int current);
                        counts[keymode] = current + 1;
                        if (!inSet.Add(keymode)) continue;
                        songs.TryGetValue(keymode, out int songCount);
                        songs[keymode] = songCount + 1;
                    }
                }
            }

            var result = new SongSelectKeymodeTab[counts.Count];
            int idx = 0;
            foreach (var kv in counts)
                result[idx++] = new SongSelectKeymodeTab(kv.Key, kv.Value, songs.GetValueOrDefault(kv.Key));

            Array.Sort(result, static (a, b) => a.Keymode.CompareTo(b.Keymode));
            var layouts = new KeymodeKey[modesOf.Count];
            modesOf.Keys.CopyTo(layouts, 0);
            Array.Sort(layouts);
            return new Built(result, layouts);
        }

        /// <summary>Rebuilds the tab list from <paramref name="library"/> while keeping the active or preferred keymode.</summary>
        public void Rebuild(IEnumerable<BeatmapSet> library, KeymodeKey? preferredKeymode = null) =>
            Rebuild(Build(library, Lists), preferredKeymode);

        /// <summary><see cref="Rebuild(IEnumerable{BeatmapSet}, KeymodeKey?)"/> with tabs built from the library by <see cref="Lists"/>.</summary>
        internal void Rebuild(Built built, KeymodeKey? preferredKeymode = null)
        {
            KeymodeKey? previous = ActiveKeymode;
            tabs = built.Tabs;
            LibraryLayouts = built.Layouts;

            if (tabs.Length == 0)
            {
                activeIndex = 0;
                return;
            }

            if (preferredKeymode is KeymodeKey pref && TryFindIndex(pref, out int prefIndex))
            {
                activeIndex = prefIndex;
                // A tab that only takes the place of one that is gone has neither shown songs nor been chosen.
                Pinned = tabs[prefIndex].ChartCount > 0 || (Pinned && pref == previous);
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

        /// <summary>Selects the tab matching <paramref name="keymode"/>; returns true when the active tab changed.</summary>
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

        /// <summary>Remembers the selected chart under the keymode it is chosen in, so switching tabs restores it later.</summary>
        public void RememberSelection(BeatmapSet? set, BeatmapDifficulty? difficulty)
        {
            if (difficulty == null || !difficulty.Keymode.IsValid)
                return;
            rememberedByKeymode[Lists.PlayIn(difficulty.Keymode, ActiveKeymode)] = new SelectionBookmark(
                difficulty,
                string.IsNullOrEmpty(difficulty.ChartHash) ? null : difficulty.ChartHash,
                string.IsNullOrEmpty(set?.ArchivePath) ? null : set.ArchivePath,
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

            if (rememberedByKeymode.TryGetValue(keymode, out var bookmark))
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (ReferenceEquals(items[i].Difficulty, bookmark.Difficulty))
                        return items[i];
                }

                if (!string.IsNullOrEmpty(bookmark.ChartHash))
                {
                    for (int i = 0; i < items.Count; i++)
                    {
                        if (string.Equals(items[i].Difficulty.ChartHash, bookmark.ChartHash, StringComparison.OrdinalIgnoreCase))
                            return items[i];
                    }
                }

                if (!string.IsNullOrEmpty(bookmark.ArchivePath))
                {
                    for (int i = 0; i < items.Count; i++)
                    {
                        if (string.Equals(items[i].Set.ArchivePath, bookmark.ArchivePath, StringComparison.Ordinal)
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
                if (tabs[i].Keymode == keymode)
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
