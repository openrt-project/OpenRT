using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Beatmaps;

namespace OpenRT.Gameplay.Mods
{
    /// <summary>Canonical identifiers for VSRG chart-transforming mods.</summary>
    public static class VsrgModIds
    {
        public const string Mirror = "mirror";
        public const string Random = "random";
        public const string NoLongNotes = "no-ln";
        public const string NoMines = "no-mines";
    }

    /// <summary>Bitflags representing active VSRG chart-transforming mods.</summary>
    [Flags]
    public enum VsrgModFlags
    {
        None = 0,
        Mirror = 1 << 0,
        Random = 1 << 1,
        NoLongNotes = 1 << 2,
        NoMines = 1 << 3
    }
    /// <summary>
    /// The mods a player can select, and which of them are active. Only mods that change play end to end are
    /// registered; an id that is not registered is ignored by <see cref="ToggleMod"/>.
    /// </summary>
    public class ModManager
    {
        private readonly Dictionary<string, Mod> allMods = new();
        private readonly HashSet<string> activeModIds = new();

        public event Action? OnModsChanged;

        public ModManager()
        {
            RegisterDefaultMods();
        }

        private void RegisterDefaultMods()
        {
            RegisterMod(new Mod
            {
                Id = "half-time",
                NameText = Texts.Mods.SlowerSpeed,
                ShortNameText = Texts.Mods.SlowerSpeedBadge,
                DescriptionText = Texts.Mods.SlowerSpeedTip,
                Category = ModCategory.DifficultyReduction,
                PlaybackRate = 0.75,
                PreservesPitch = true,
                IncompatibleWith = new List<string> { "double-time", "nightcore", "daycore" }
            });

            RegisterMod(new Mod
            {
                Id = "daycore",
                NameText = Texts.Mods.SlowerLowerPitch,
                ShortNameText = Texts.Mods.SlowerLowerPitchBadge,
                DescriptionText = Texts.Mods.SlowerLowerPitchTip,
                Category = ModCategory.DifficultyReduction,
                PlaybackRate = 0.75,
                PreservesPitch = false,
                IncompatibleWith = new List<string> { "double-time", "nightcore", "half-time" }
            });

            RegisterMod(new Mod
            {
                Id = "double-time",
                NameText = Texts.Mods.FasterSpeed,
                ShortNameText = Texts.Mods.FasterSpeedBadge,
                DescriptionText = Texts.Mods.FasterSpeedTip,
                Category = ModCategory.DifficultyIncrease,
                PlaybackRate = 1.5,
                PreservesPitch = true,
                IncompatibleWith = new List<string> { "nightcore", "half-time", "daycore" }
            });

            RegisterMod(new Mod
            {
                Id = "nightcore",
                NameText = Texts.Mods.FasterHigherPitch,
                ShortNameText = Texts.Mods.FasterHigherPitchBadge,
                DescriptionText = Texts.Mods.FasterHigherPitchTip,
                Category = ModCategory.DifficultyIncrease,
                PlaybackRate = 1.5,
                PreservesPitch = false,
                IncompatibleWith = new List<string> { "double-time", "half-time", "daycore" }
            });

            RegisterMod(new Mod
            {
                Id = "autoplay",
                NameText = Texts.Common.AutomaticPlay,
                ShortNameText = Texts.Mods.AutomaticPlayBadge,
                DescriptionText = Texts.Mods.AutomaticPlayTip,
                Category = ModCategory.Special
            });

            RegisterMod(new Mod
            {
                Id = OdOverrideMod.Id,
                NameText = static () => "OD override",
                ShortNameText = Texts.Mods.FixedDifficultyBadge,
                DescriptionText = static () => "Judges and rates every RhythmTyper chart at this OD.",
                Category = ModCategory.Special,
                // The lane modes take their OD from the ruleset menu alone.
                ApplicableMode = GameMode.Typing
            });

            RegisterMod(new Mod
            {
                Id = VsrgModIds.Mirror,
                NameText = Texts.Mods.ReversedLanes,
                ShortNameText = Texts.Mods.ReversedLanesBadge,
                DescriptionText = Texts.Mods.ReversedLanesTip,
                Category = ModCategory.Special,
                ApplicableMode = GameMode.Vsrg,
                IncompatibleWith = new List<string> { VsrgModIds.Random }
            });

            RegisterMod(new Mod
            {
                Id = VsrgModIds.Random,
                NameText = Texts.Mods.MixedLanes,
                ShortNameText = Texts.Mods.MixedLanesBadge,
                DescriptionText = Texts.Mods.MixedLanesTip,
                Category = ModCategory.Special,
                ApplicableMode = GameMode.Vsrg,
                IncompatibleWith = new List<string> { VsrgModIds.Mirror }
            });

            RegisterMod(new Mod
            {
                Id = VsrgModIds.NoLongNotes,
                NameText = Texts.Mods.TapsOnly,
                ShortNameText = Texts.Mods.TapsOnlyBadge,
                DescriptionText = Texts.Mods.TapsOnlyTip,
                Category = ModCategory.DifficultyReduction,
                ApplicableMode = GameMode.Vsrg
            });

            RegisterMod(new Mod
            {
                Id = VsrgModIds.NoMines,
                NameText = Texts.Mods.MineFree,
                ShortNameText = Texts.Mods.MineFreeBadge,
                DescriptionText = Texts.Mods.MineFreeTip,
                Category = ModCategory.DifficultyReduction,
                ApplicableMode = GameMode.Vsrg
            });
        }

        public void RegisterMod(Mod mod)
        {
            allMods[mod.Id] = mod;
        }

        private double odValue = OdOverrideMod.DefaultValue;
        private bool odSeeded;
        private volatile bool officialMode;
        private volatile bool odSelected;
        private volatile GameMode activeMode = GameMode.Typing;

        /// <summary>
        /// Gameplay mode currently active for mod listing, toggling, and active mod queries. Defaults to
        /// <see cref="GameMode.Typing"/> so VSRG-only mods remain hidden and inactive in Typing mode.
        /// </summary>
        public GameMode ActiveMode
        {
            get => activeMode;
            set
            {
                if (activeMode == value) return;
                activeMode = value;
                OnModsChanged?.Invoke();
            }
        }

        /// <summary>
        /// Whether the OD override is selected, in either rating mode (<see cref="OdOverride"/> also needs the official mode). One
        /// field read, so it is safe on the draw thread, where the set of active mods is not.
        /// </summary>
        public bool OdOverrideSelected => odSelected;

        /// <summary>
        /// Whether the official rating mode is on. The OD override applies only in it: in Rhythm Rating mode the mod is hidden
        /// and has no effect, and it comes back as it was when the mode does.
        /// </summary>
        public bool OfficialMode
        {
            get => officialMode;
            set
            {
                if (officialMode == value) return;
                officialMode = value;
                OnModsChanged?.Invoke();
            }
        }

        /// <summary>
        /// The overall difficulty of the selected chart, asked when the OD override is turned on for the first time so the
        /// field starts there; null when no chart is selected.
        /// </summary>
        public Func<double?>? ChartOd { get; set; }

        /// <summary>The value of the OD override field (0 to 11, in steps of 0.1), held also while the mod is off.</summary>
        public double OdValue => odValue;

        /// <summary>
        /// The OD every chart is judged and rated at, or null while the mod is off, the rating mode is not official or a lane
        /// mode is active.
        /// </summary>
        public double? OdOverride =>
            officialMode && activeMode == GameMode.Typing && activeModIds.Contains(OdOverrideMod.Id) ? odValue : null;

        /// <summary>
        /// Sets the OD override value to <paramref name="raw"/> clamped to 0 to 11 and rounded to a step of 0.1, and counts it
        /// as chosen, so turning the mod on later keeps it. Returns the value held.
        /// </summary>
        public double SetOd(double raw)
        {
            double value = OdOverrideMod.Normalize(raw);
            odSeeded = true;
            if (value == odValue) return value;
            odValue = value;
            if (activeModIds.Contains(OdOverrideMod.Id)) OnModsChanged?.Invoke();
            return value;
        }

        /// <summary>
        /// Turns the OD override on or off without changing the speed mods, in any <see cref="ActiveMode"/>: an import of the
        /// game's settings and Settings edit the typing mode's override while a lane mode is active.
        /// </summary>
        public void SetOdEnabled(bool enabled)
        {
            if (activeModIds.Contains(OdOverrideMod.Id) == enabled) return;
            Flip(allMods[OdOverrideMod.Id]);
        }

        /// <summary>
        /// The text of <paramref name="mod"/>'s chip: its short name, and for the OD override while it is on, "OD" with the
        /// value ("OD 8.5").
        /// </summary>
        public string ChipOf(Mod mod) =>
            mod.Id == OdOverrideMod.Id && activeModIds.Contains(OdOverrideMod.Id) ? OdOverrideMod.ChipText(odValue) : mod.ShortName;

        public IReadOnlyList<Mod> GetAllMods() =>
            allMods.Values.Where(m => m.IsApplicableTo(activeMode)).ToList();

        public IReadOnlyList<Mod> GetModsForMode(GameMode mode) =>
            allMods.Values.Where(m => m.IsApplicableTo(mode)).ToList();

        public IReadOnlyList<Mod> GetModsByCategory(ModCategory category) =>
            allMods.Values.Where(m => m.Category == category && m.IsApplicableTo(activeMode)).ToList();

        public IReadOnlyList<Mod> GetModsByCategory(ModCategory category, GameMode mode) =>
            allMods.Values.Where(m => m.Category == category && m.IsApplicableTo(mode)).ToList();

        public bool IsModActive(string modId) => activeModIds.Contains(modId);

        /// <summary>
        /// Selects <paramref name="modId"/>, or deselects it when it is selected; selecting a mod deselects the mods it
        /// is incompatible with. Returns whether the mod is active afterwards; an id that is not registered or not
        /// applicable to <see cref="ActiveMode"/> changes nothing and returns false. The first time the OD override is
        /// selected its value becomes the OD of the selected chart (<see cref="ChartOd"/>), unless a value was chosen before.
        /// </summary>
        public bool ToggleMod(string modId) =>
            allMods.TryGetValue(modId, out var mod) && mod.IsApplicableTo(activeMode) && Flip(mod);

        // Selects or deselects the mod, whatever mode is active; returns whether it is active afterwards.
        private bool Flip(Mod mod)
        {
            string modId = mod.Id;
            if (activeModIds.Contains(modId))
            {
                activeModIds.Remove(modId);
            }
            else
            {
                foreach (var incomp in mod.IncompatibleWith)
                {
                    activeModIds.Remove(incomp);
                }
                // In a lane mode the selected chart is not one the override applies to.
                if (modId == OdOverrideMod.Id && !odSeeded && activeMode == GameMode.Typing)
                {
                    odValue = OdOverrideMod.Normalize(ChartOd?.Invoke() ?? odValue);
                    odSeeded = true;
                }
                activeModIds.Add(modId);
            }

            // The flag follows every change of the set, before the handlers that read it run.
            odSelected = activeModIds.Contains(OdOverrideMod.Id);
            OnModsChanged?.Invoke();
            return activeModIds.Contains(modId);
        }

        /// <summary>
        /// Deselects every mod, except that outside the typing mode the OD override stays as it is: no lane mode lists it.
        /// </summary>
        public void ClearMods()
        {
            bool typing = activeMode == GameMode.Typing;
            if (activeModIds.RemoveWhere(id => typing || id != OdOverrideMod.Id) == 0) return;
            odSelected = activeModIds.Contains(OdOverrideMod.Id);
            OnModsChanged?.Invoke();
        }

        /// <summary>The mods in effect for <see cref="ActiveMode"/>: the OD override is left out in Rhythm Rating mode, where it has no effect.</summary>
        public IReadOnlyList<Mod> GetActiveMods() =>
            activeModIds
                .Where(id => (officialMode || id != OdOverrideMod.Id) && allMods[id].IsApplicableTo(activeMode))
                .Select(id => allMods[id])
                .ToList();

        /// <summary>Active VSRG chart-transforming mod flags, or <see cref="VsrgModFlags.None"/> when <see cref="ActiveMode"/> is not VSRG.</summary>
        public VsrgModFlags GetActiveVsrgModFlags()
        {
            if (activeMode != GameMode.Vsrg)
                return VsrgModFlags.None;

            VsrgModFlags flags = VsrgModFlags.None;
            if (activeModIds.Contains(VsrgModIds.Mirror)) flags |= VsrgModFlags.Mirror;
            if (activeModIds.Contains(VsrgModIds.Random)) flags |= VsrgModFlags.Random;
            if (activeModIds.Contains(VsrgModIds.NoLongNotes)) flags |= VsrgModFlags.NoLongNotes;
            if (activeModIds.Contains(VsrgModIds.NoMines)) flags |= VsrgModFlags.NoMines;
            return flags;
        }

        public double GetPlaybackRate()
        {
            if (activeModIds.Contains("double-time") || activeModIds.Contains("nightcore"))
                return 1.5;
            if (activeModIds.Contains("half-time") || activeModIds.Contains("daycore"))
                return 0.75;
            return 1.0;
        }

        public bool PreservesPitch()
        {
            if (activeModIds.Contains("nightcore") || activeModIds.Contains("daycore"))
                return false;
            return true;
        }
    }
}
