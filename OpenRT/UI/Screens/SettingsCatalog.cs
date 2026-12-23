using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Mods;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.Threading;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;

namespace OpenRT.UI.Screens
{
    /// <summary>
    /// What the settings screen needs from the game: the settings themselves, the UI skin the game keeps outside them, and
    /// what the two import buttons do. The callbacks run on the update thread.
    /// </summary>
    /// <param name="UiSkinNames">The UI skins that can be chosen.</param>
    /// <param name="UiSkin">The UI skin in use.</param>
    /// <param name="SelectUiSkin">Switches the UI skin.</param>
    /// <param name="CanPickFiles">Whether the system can show a file picker; when false, settings files are dropped onto the window.</param>
    /// <param name="ImportSettings">The Import Rhythm Typer settings button.</param>
    /// <param name="ImportSkin">The Import .rts skin button.</param>
    /// <param name="EditSkin">The Edit skin button, which opens the skin editor; the button does nothing when null.</param>
    /// <param name="Mods">The mods, whose OD override the Timing rows edit (the same state as the mod menu's row); the rows are left out when null.</param>
    /// <param name="Toasts">Where a kept colour change posts its undo toast; no toast is posted when null.</param>
    /// <param name="AccentSkin">The UI skin whose ready accent colours the Accent color rows offer; the rows are left out when null.</param>
    /// <param name="ScreenRefreshHz">The refresh rate of the screen the window is on, for the Frame limit row's numbers; unknown when null or 0.</param>
    public sealed record SettingsEnvironment(
        SkinManager Skins,
        AudioManager Audio,
        Func<IReadOnlyList<string>> UiSkinNames,
        Func<string> UiSkin,
        Action<string> SelectUiSkin,
        Func<bool> CanPickFiles,
        Action ImportSettings,
        Action ImportSkin,
        Action? EditSkin = null,
        ModManager? Mods = null,
        NotificationOverlay? Toasts = null,
        Func<IReadOnlyList<string>>? AvatarFileNames = null,
        Action? ImportAvatar = null,
        Action? OpenAvatarsFolder = null,
        VsrgSettings? Vsrg = null,
        Func<GameMode>? ActiveMode = null,
        Func<KeymodeKey>? ActiveKeymode = null,
        Func<IReadOnlyList<string>>? VsrgSkinNames = null,
        Func<string>? VsrgSkin = null,
        Action<string>? SelectVsrgSkin = null,
        Func<IReadOnlyList<string>>? ExternalFolders = null,
        Action? AddExternalFolder = null,
        Action<string>? RemoveExternalFolder = null,
        Action? OpenRulesets = null,
        Func<UiSkin>? AccentSkin = null,
        Func<double>? ScreenRefreshHz = null);

    /// <summary>A named group of settings, one tab of the screen's rail.</summary>
    internal sealed record SettingsSection(string Name, string Blurb, IReadOnlyList<CatalogEntry> Entries, SettingModeScope Scope = SettingModeScope.Shared)
    {
        public IEnumerable<SettingRow> Rows => Entries.OfType<SettingRow>();
    }

    /// <summary>The settings screen's sections and rows, each row bound to the setting it shows.</summary>
    internal static class SettingsCatalog
    {
        public const string ImportSectionName = "Import";
        public const string SkinSectionName = "Skin";

        public const string DropHint = "Drop the settings file exported from Rhythm Typer onto the window.";

        private const string ChooseHint = "Choose a settings file exported from Rhythm Typer.";

        /// <summary>What the Judge row says it does; the mod menu's Judge row says the same.</summary>
        public const string JudgeDescription = "How strict hit timing is in RhythmTyper.";

        private const string NeedsOfficialOn = "Needs Official star rating & pp on.";
        private const string NeedsOfficialOff = "Needs Official star rating & pp off.";
        private const string NeedsOdOverrideOn = "Needs OD override on.";

        private static string[] Words(params string[] words) => words;

        /// <summary>
        /// The OD override's switch and value, rows of the typing mode which edit the same state as the mod menu's row. Both are
        /// dimmed in Rhythm Rating mode, where the override has no effect, and the value also while the override is off; each says
        /// why only while it is dimmed.
        /// </summary>
        private static IEnumerable<CatalogEntry> OdOverrideRows(SettingsEnvironment env)
        {
            if (env.Mods is not { } mods) yield break;
            bool Official() => env.Skins.ShowOfficialRatings.Value;
            // Read on the draw thread, where the set of active mods is not safe to read.
            bool On() => mods.OdOverrideSelected;
            const string Description = "Judges and rates every RhythmTyper chart at this OD.";

            yield return new ToggleRow("OD override", Description, On, () => mods.SetOdEnabled(!On()),
                enabled: Official, describe: () => Official() ? Description : $"{Description} {NeedsOfficialOn}")
            {
                Scope = SettingModeScope.Typing,
                Keywords = Words("od", "overall", "difficulty", "windows", "strict", "accuracy")
            };
            const string ValueDescription = "The OD every RhythmTyper chart is judged and rated at.";
            yield return new SliderRow("OD override value", ValueDescription,
                new SliderPart(OdOverrideMod.Min, OdOverrideMod.Max, OdOverrideMod.Step, () => mods.OdValue, v => mods.SetOd(v), OdOverrideMod.Format, NumberEntry.Plain),
                enabled: () => Official() && On(),
                describe: () => !Official() ? $"{ValueDescription} {NeedsOfficialOn}" : !On() ? $"{ValueDescription} {NeedsOdOverrideOn}" : ValueDescription)
            {
                Scope = SettingModeScope.Typing,
                Keywords = Words("od", "overall", "difficulty", "windows", "value", "strict")
            };
        }

        /// <summary>
        /// The accent colour: the UI skin's ready colours or the player's own, and the own colour itself. Whichever row holds
        /// the colour in use says so when that colour looks like Bad or Miss.
        /// </summary>
        private static IEnumerable<CatalogEntry> AccentRows(SettingsEnvironment env)
        {
            if (env.AccentSkin is not { } skin) yield break;
            var accent = env.Skins.Accent;
            const string OwnOption = "Your own";

            bool Own() => accent.Source.Value == AccentSource.Custom;
            string? Hint() => skin().MistakeLookalike(accent.Preferences(env.Skins.InterfaceMode.Value)) is { } judgment
                ? $"Looks a lot like {judgment}."
                : null;
            List<string> Ready() => skin().AccentPresets.Keys.ToList();

            int Selected()
            {
                var ready = Ready();
                if (Own()) return ready.Count;
                int chosen = ready.IndexOf(accent.Preset.Value);
                if (chosen >= 0) return chosen;
                // Nothing picked yet: the skin's own accent is in use, which may be one of its ready colours.
                var current = skin();
                return ready.FindIndex(name => current.AccentPresets[name] == current.Colours.Accent);
            }

            void Select(int index)
            {
                var ready = Ready();
                if (index < ready.Count)
                {
                    accent.Preset.Value = ready[index];
                    accent.Source.Value = AccentSource.Preset;
                }
                else
                {
                    accent.Source.Value = AccentSource.Custom;
                }
            }

            yield return new DropdownRow("Accent color", "Colors highlights in menus and in the OpenRT skins.",
                () => Ready().Select(SettingsLabels.AccentName).Append(OwnOption).ToList(), Selected, Select,
                fallback: () => "Skin color", note: () => Own() ? null : Hint())
            {
                Keywords = Words("accent", "colour", "highlight", "purple", "theme")
            };
            // Listed only while it is the choice; each screen rebuilds its rows when the choice changes.
            if (!Own()) yield break;
            yield return new ColourFieldRow("Your own color", () => accent.OwnColour, c => accent.Own.Value = HexColour.Format(c),
                describe: () => "The color you picked for highlights.", note: Hint)
            {
                Keywords = Words("accent", "colour", "highlight", "custom", "hex")
            };
        }

        private static IEnumerable<CatalogEntry> ReplayAndProfileRows(SettingsEnvironment env)
        {
            var s = env.Skins;
            yield return new HeadingEntry("Replays");
            yield return new TextFieldRow("Player name", "Shown on your local score cards and saved in new replays.", s.PlayerName, "Player", SkinManager.MaxPlayerNameLength)
            {
                Keywords = Words("player", "name", "replay", "profile", "handle", "username")
            };

            if (env.AvatarFileNames is { } avatarFiles)
            {
                const string UseInitials = "Use initials";
                IReadOnlyList<string> AvatarOptions()
                {
                    var files = avatarFiles();
                    var list = new string[files.Count + 1];
                    list[0] = UseInitials;
                    for (int i = 0; i < files.Count; i++) list[i + 1] = files[i];
                    return list;
                }
                int SelectedAvatarIndex()
                {
                    string current = s.PlayerAvatar.Value;
                    if (string.IsNullOrEmpty(current)) return 0;
                    var files = avatarFiles();
                    for (int i = 0; i < files.Count; i++)
                        if (string.Equals(files[i], current, StringComparison.Ordinal)) return i + 1;
                    for (int i = 0; i < files.Count; i++)
                        if (string.Equals(files[i], current, StringComparison.OrdinalIgnoreCase)) return i + 1;
                    return 0;
                }
                void SelectAvatarIndex(int index)
                {
                    if (index <= 0) { s.PlayerAvatar.Value = ""; return; }
                    var files = avatarFiles();
                    if (index - 1 < files.Count) s.PlayerAvatar.Value = files[index - 1];
                }
                yield return new DropdownRow("Profile picture", "Choose an image from the Avatars folder, or use your initial.",
                    AvatarOptions, SelectedAvatarIndex, SelectAvatarIndex, fallback: () => UseInitials)
                {
                    Keywords = Words("avatar", "photo", "icon", "pfp", "initial", "portrait")
                };
            }

            if (env.ImportAvatar is { } importAvatar)
            {
                const string PickHint = "Copy a PNG, JPEG or WebP image into Avatars and select it.";
                const string DropAvatarHint = "Put PNG, JPEG or WebP images in the Avatars folder.";
                yield return new ActionRow("Import profile picture", PickHint, "Import image…", importAvatar,
                    describe: () => env.CanPickFiles() ? PickHint : DropAvatarHint)
                {
                    Keywords = Words("avatar", "upload", "png", "jpeg", "webp", "pfp")
                };
            }

            if (env.OpenAvatarsFolder is { } openAvatarsFolder)
            {
                yield return new ActionRow("Avatars folder", "Open the local folder holding saved profile pictures.", "Open folder", openAvatarsFolder)
                {
                    Keywords = Words("avatar", "directory", "browse", "files", "local", "pfp")
                };
            }

            yield return new ToggleRow("Standardize scores to J4", "Show Judge 4 standardized accuracy and grades by default.", s.StandardizeJ4Scores)
            {
                Keywords = Words("j4", "standard", "scores", "leaderboard", "grade", "compare")
            };
        }

        private static IReadOnlyList<KeymodeKey> KeymodeChoices(SettingsEnvironment env, KeymodeKey selected)
        {
            var list = new List<KeymodeKey>(VsrgSettings.StandardKeymodes);
            void Ensure(KeymodeKey km)
            {
                if (km.Mode == GameMode.Vsrg && km.IsValid && !list.Contains(km))
                    list.Add(km);
            }
            Ensure(selected);
            if (env.ActiveKeymode != null) Ensure(env.ActiveKeymode());
            return list;
        }

        private static IEnumerable<CatalogEntry> VsrgSkinRows(SettingsEnvironment env)
        {
            if (env.Vsrg is not { } vsrg || env.VsrgSkinNames is not { } names || env.VsrgSkin is not { } current || env.SelectVsrgSkin is not { } select)
                yield break;

            yield return new DropdownRow("VSRG skin", "The skin used for VSRG lanes, notes and receptors.", names,
                () => IndexOf(names(), current()),
                i =>
                {
                    var list = names();
                    if (i < 0 || i >= list.Count) return;
                    select(list[i]);
                    vsrg.ActiveSkin.Value = list[i];
                },
                current)
            {
                Scope = SettingModeScope.Vsrg,
                Keywords = Words("vsrg", "skin", "preset", "lanes", "notes", "receptors")
            };
        }

        private static IEnumerable<CatalogEntry> RulesetRows(SettingsEnvironment env)
        {
            if (env.OpenRulesets is not { } openRulesets) yield break;
            yield return new HeadingEntry("Rulesets");
            yield return new ActionRow("Manage rulesets", "Choose, compare, or customize timing and accuracy rulesets.", "Rulesets…", openRulesets)
            {
                Keywords = Words("rulesets", "timing", "judge", "windows", "custom", "accuracy")
            };
        }

        private static IEnumerable<CatalogEntry> ExternalFolderRows(SettingsEnvironment env)
        {
            if (env.ExternalFolders == null && env.AddExternalFolder == null) yield break;
            yield return new HeadingEntry("Song folders");

            if (env.AddExternalFolder is { } addFolder)
            {
                const string PickHint = "Mount an existing folder of charts without copying files.";
                const string ManualHint = "No folder picker is available on this system. Add song folders in library.json.";
                yield return new ActionRow("Add song folder", PickHint, "Add folder…", addFolder,
                    describe: () => env.CanPickFiles() ? PickHint : ManualHint)
                {
                    Keywords = Words("song", "folder", "mount", "external", "library", "charts")
                };
            }

            if (env.ExternalFolders is not { } getFolders) yield break;
            var folders = getFolders();
            var usedNames = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (string folder in folders)
            {
                if (string.IsNullOrWhiteSpace(folder)) continue;
                string shortName = SettingsLabels.FolderDisplayName(folder);
                usedNames.TryGetValue(shortName, out int count);
                count++;
                usedNames[shortName] = count;
                string label = count == 1 ? $"Song folder: {shortName}" : $"Song folder: {shortName} ({count})";
                string target = folder;
                yield return new ActionRow(label, target, "Remove", () => env.RemoveExternalFolder?.Invoke(target),
                    enabled: () => env.RemoveExternalFolder != null)
                {
                    Keywords = Words("song", "folder", "remove", "unmount", "external", "library")
                };
            }
        }

        private static SettingsSection BuildVsrgSection(SettingsEnvironment env, KeymodeKey selectedKeymode, Action<KeymodeKey>? onSelectKeymode)
        {
            VsrgSettings vsrg = env.Vsrg!;
            var choices = KeymodeChoices(env, selectedKeymode);
            var choiceLabels = choices.Select(k => k.Label).ToList();
            int selectedIndex = Math.Max(0, choices.ToList().FindIndex(k => k == selectedKeymode));
            KeymodeKey km = choices[selectedIndex];

            bool HasSpeedOverride() => vsrg.GetProfile(km)?.ScrollSpeedPxPerSec.HasValue == true;
            bool HasReceptorOverride() => vsrg.GetProfile(km)?.ReceptorPosition.HasValue == true;

            var entries = new CatalogEntry[]
            {
                new HeadingEntry("Defaults", SettingModeScope.Vsrg),
                new SliderRow("Scroll speed", "How fast notes move down the lanes.",
                    SliderPart.Of(vsrg.ScrollSpeed, SettingsLabels.PixelsPerSecond, NumberEntry.Plain, SettingsLabels.Whole))
                {
                    Scope = SettingModeScope.Vsrg,
                    Keywords = Words("scroll", "speed", "vsrg", "notes", "fast", "slow")
                },
                new ToggleRow("Upscroll", "Notes travel upward toward receptors at the top.", vsrg.Upscroll)
                {
                    Scope = SettingModeScope.Vsrg,
                    Keywords = Words("upscroll", "downscroll", "direction", "scroll", "flip", "vsrg")
                },
                DropdownRow.ForEnum("Scratch side", "Which side of the playfield holds scratch lanes.", vsrg.ScratchSide, SettingsLabels.ScratchSide,
                    Words("scratch", "turntable", "side", "left", "right", "vsrg"), SettingModeScope.Vsrg),
                new SliderRow("Receptor position", "Where the hit line sits along the playfield.",
                    SliderPart.Of(vsrg.ReceptorPosition, v => SettingsLabels.Percent(v * 100.0), NumberEntry.FractionPercent))
                {
                    Scope = SettingModeScope.Vsrg,
                    Keywords = Words("receptor", "hitline", "line", "position", "height", "vsrg")
                },
                new HeadingEntry("Per-keymode overrides", SettingModeScope.Vsrg),
                new DropdownRow("Keymode profile", "Choose which keymode's overrides to edit.",
                    () => choiceLabels, () => selectedIndex, i => onSelectKeymode?.Invoke(choices[i]))
                {
                    Scope = SettingModeScope.Vsrg,
                    Keywords = Words("keymode", "profile", "4k", "7k", "override", "vsrg")
                },
                new ToggleRow("Custom scroll speed", "Override the default scroll speed for this keymode.",
                    HasSpeedOverride,
                    () => vsrg.SetProfileScrollSpeed(km, HasSpeedOverride() ? null : vsrg.Resolve(km).ScrollSpeedPxPerSec))
                {
                    Scope = SettingModeScope.Vsrg,
                    Keywords = Words("custom", "override", "scroll", "speed", "keymode", "vsrg")
                },
                new SliderRow("Keymode scroll speed", "Scroll speed used only for this keymode.",
                    new SliderPart(VsrgSettings.MinScrollSpeedPxPerSec, VsrgSettings.MaxScrollSpeedPxPerSec, VsrgSettings.ScrollSpeedStep,
                        () => vsrg.Resolve(km).ScrollSpeedPxPerSec,
                        v => vsrg.SetProfileScrollSpeed(km, v),
                        SettingsLabels.PixelsPerSecond, NumberEntry.Plain, SettingsLabels.Whole),
                    enabled: HasSpeedOverride,
                    describe: () => HasSpeedOverride() ? "Scroll speed used only for this keymode." : "Scroll speed used only for this keymode. Needs Custom scroll speed on.")
                {
                    Scope = SettingModeScope.Vsrg,
                    Keywords = Words("keymode", "scroll", "speed", "override", "profile", "vsrg")
                },
                new DropdownRow("Keymode scroll direction", "Use default or override scroll direction for this keymode.",
                    () => SettingsLabels.ScrollDirectionOverrideOptions,
                    () => vsrg.GetProfile(km)?.Upscroll switch { false => 1, true => 2, _ => 0 },
                    i => vsrg.SetProfileUpscroll(km, i switch { 1 => false, 2 => true, _ => null }))
                {
                    Scope = SettingModeScope.Vsrg,
                    Keywords = Words("keymode", "upscroll", "downscroll", "direction", "override", "vsrg")
                },
                new DropdownRow("Keymode scratch side", "Use default or override scratch side for this keymode.",
                    () => SettingsLabels.ScratchSideOverrideOptions,
                    () => vsrg.GetProfile(km)?.ScratchSide switch { ScratchSide.Left => 1, ScratchSide.Right => 2, _ => 0 },
                    i => vsrg.SetProfileScratchSide(km, i switch { 1 => ScratchSide.Left, 2 => ScratchSide.Right, _ => null }))
                {
                    Scope = SettingModeScope.Vsrg,
                    Keywords = Words("keymode", "scratch", "side", "left", "right", "override")
                },
                new ToggleRow("Custom receptor position", "Override the default receptor position for this keymode.",
                    HasReceptorOverride,
                    () => vsrg.SetProfileReceptorPosition(km, HasReceptorOverride() ? null : vsrg.Resolve(km).ReceptorPosition))
                {
                    Scope = SettingModeScope.Vsrg,
                    Keywords = Words("custom", "override", "receptor", "position", "keymode", "vsrg")
                },
                new SliderRow("Keymode receptor position", "Receptor position used only for this keymode.",
                    new SliderPart(VsrgSettings.MinReceptorPosition, VsrgSettings.MaxReceptorPosition, VsrgSettings.ReceptorPositionStep,
                        () => vsrg.Resolve(km).ReceptorPosition,
                        v => vsrg.SetProfileReceptorPosition(km, v),
                        v => SettingsLabels.Percent(v * 100.0), NumberEntry.FractionPercent),
                    enabled: HasReceptorOverride,
                    describe: () => HasReceptorOverride() ? "Receptor position used only for this keymode." : "Receptor position used only for this keymode. Needs Custom receptor position on.")
                {
                    Scope = SettingModeScope.Vsrg,
                    Keywords = Words("keymode", "receptor", "position", "override", "profile", "vsrg")
                },
                new ActionRow("Reset keymode overrides", "Revert this keymode's overrides back to VSRG defaults.", "Reset overrides",
                    () => vsrg.ResetProfileOverrides(km), enabled: () => vsrg.HasOverrides(km))
                {
                    Scope = SettingModeScope.Vsrg,
                    Keywords = Words("reset", "default", "clear", "override", "keymode", "vsrg")
                }
            };
            return new SettingsSection("VSRG", "Scroll speed, lane layout and per-keymode overrides.", entries, SettingModeScope.Vsrg);
        }

        private static SettingsSection BuildKeybindsSection(SettingsEnvironment env, KeymodeKey selectedKeymode, Action<KeymodeKey>? onSelectKeymode)
        {
            VsrgSettings vsrg = env.Vsrg!;
            var choices = KeymodeChoices(env, selectedKeymode);
            var choiceLabels = choices.Select(k => k.Label).ToList();
            int selectedIndex = Math.Max(0, choices.ToList().FindIndex(k => k == selectedKeymode));
            KeymodeKey km = choices[selectedIndex];

            var entries = new List<CatalogEntry>
            {
                new HeadingEntry("Lane bindings", SettingModeScope.Vsrg),
                new DropdownRow("Keybinds keymode", "Choose which keymode's lane keys to edit.",
                    () => choiceLabels, () => selectedIndex, i => onSelectKeymode?.Invoke(choices[i]))
                {
                    Scope = SettingModeScope.Vsrg,
                    Keywords = Words("keymode", "keybinds", "4k", "7k", "lanes", "vsrg")
                }
            };

            ScratchSide side = vsrg.Resolve(km).ScratchSide;
            int[] visualOrder = VsrgKeybindMap.GetVisualColumnOrder(km.KeyCount, km.ScratchMask, side);
            int scratchTotal = km.ScratchCount;
            int scratchNumber = 0;
            int normalNumber = 0;

            foreach (int col in visualOrder)
            {
                int logicalCol = col;
                bool isScratch = km.RoleOf(logicalCol) == LaneRole.Scratch;
                if (isScratch)
                {
                    scratchNumber++;
                    string primaryLabel = scratchTotal == 1 ? "Scratch" : $"Scratch {scratchNumber}";
                    string altLabel = scratchTotal == 1 ? "Scratch alternate" : $"Scratch {scratchNumber} alternate";
                    entries.Add(new KeyBindingRow(primaryLabel, "Primary key for the scratch lane.",
                        () => vsrg.GetKeybindMap(km).GetBinding(logicalCol).PrimaryKey,
                        k => { if (k is Veldrid.Key key) vsrg.TrySetLanePrimary(km, logicalCol, key, out _); },
                        () => vsrg.GetKeybindMap(km).CreatePolicyForLane(logicalCol, isAlternate: false),
                        allowClear: false)
                    {
                        Scope = SettingModeScope.Vsrg,
                        Keywords = Words("scratch", "keybind", "lane", "key", "turntable", "vsrg")
                    });
                    entries.Add(new KeyBindingRow(altLabel, "Optional second key for alternating scratch presses.",
                        () => vsrg.GetKeybindMap(km).GetBinding(logicalCol).AlternateKey,
                        k => vsrg.TrySetLaneAlternate(km, logicalCol, k, out _),
                        () => vsrg.GetKeybindMap(km).CreatePolicyForLane(logicalCol, isAlternate: true),
                        allowClear: true)
                    {
                        Scope = SettingModeScope.Vsrg,
                        Keywords = Words("scratch", "alternate", "dual", "keybind", "secondary", "vsrg")
                    });
                }
                else
                {
                    normalNumber++;
                    entries.Add(new KeyBindingRow($"Lane {normalNumber}", $"Key for lane {normalNumber}.",
                        () => vsrg.GetKeybindMap(km).GetBinding(logicalCol).PrimaryKey,
                        k => { if (k is Veldrid.Key key) vsrg.TrySetLanePrimary(km, logicalCol, key, out _); },
                        () => vsrg.GetKeybindMap(km).CreatePolicyForLane(logicalCol, isAlternate: false),
                        allowClear: false)
                    {
                        Scope = SettingModeScope.Vsrg,
                        Keywords = Words("lane", "keybind", "key", "column", "controls", "vsrg")
                    });
                }
            }

            entries.Add(new ActionRow("Reset keybinds", "Restore default lane keys for this keymode.", "Reset keybinds",
                () => vsrg.ResetKeybinds(km))
            {
                Scope = SettingModeScope.Vsrg,
                Keywords = Words("reset", "default", "keybinds", "keys", "lanes", "vsrg")
            });

            return new SettingsSection("Keybinds", "Lane keys for each VSRG keymode.", entries, SettingModeScope.Vsrg);
        }

        internal static bool MatchesMode(SettingModeScope scope, GameMode? filter) => filter switch
        {
            GameMode.Typing => scope is SettingModeScope.Shared or SettingModeScope.Typing,
            GameMode.Vsrg => scope is SettingModeScope.Shared or SettingModeScope.Vsrg,
            _ => true
        };

        private static IReadOnlyList<SettingsSection> FilterForMode(IReadOnlyList<SettingsSection> all, GameMode? filter)
        {
            if (filter == null) return all;
            var filtered = new List<SettingsSection>(all.Count);
            foreach (var section in all)
            {
                if (!MatchesMode(section.Scope, filter)) continue;
                var raw = section.Entries.Where(e => MatchesMode(e.Scope, filter)).ToList();
                var entries = new List<CatalogEntry>(raw.Count);
                for (int i = 0; i < raw.Count; i++)
                {
                    if (raw[i] is HeadingEntry)
                    {
                        // Drop headings that have no visible setting rows under them.
                        bool hasRow = i + 1 < raw.Count && raw[i + 1] is SettingRow;
                        if (!hasRow) continue;
                    }
                    entries.Add(raw[i]);
                }
                if (entries.OfType<SettingRow>().Any())
                    filtered.Add(section with { Entries = entries });
            }
            return filtered;
        }

        public static IReadOnlyList<SettingsSection> Build(
            SettingsEnvironment env,
            GameMode? modeFilter = null,
            KeymodeKey? selectedKeymode = null,
            Action<KeymodeKey>? onSelectKeymode = null)
        {
            var s = env.Skins;
            var audio = env.Audio;
            static CatalogEntry Heading(string text, SettingModeScope scope = SettingModeScope.Shared) => new HeadingEntry(text, scope);
            static CatalogEntry Scoped(CatalogEntry entry, SettingModeScope scope)
            {
                entry.Scope = scope;
                return entry;
            }
            static string[] Words(params string[] words) => words;

            KeymodeKey effectiveKeymode = selectedKeymode is { Mode: GameMode.Vsrg, IsValid: true } chosen
                ? chosen
                : env.ActiveKeymode?.Invoke() is { Mode: GameMode.Vsrg, IsValid: true } active
                    ? active
                    : KeymodeKey.Vsrg(4);

            var all = new List<SettingsSection>
            {
                new SettingsSection("Appearance", "Menu look and the map background.", new CatalogEntry[]
                {
                    DropdownRow.ForEnum("Menu theme", "Light or dark menus.", s.InterfaceMode, SettingsLabels.Theme, Words("dark", "light", "mode", "night")),
                }.Concat(AccentRows(env)).Concat(new CatalogEntry[]
                {
                    new DropdownRow("UI skin", "The look of menus: panels, type and layout.", env.UiSkinNames,
                        () => IndexOf(env.UiSkinNames(), env.UiSkin()), i => env.SelectUiSkin(env.UiSkinNames()[i]), env.UiSkin)
                    {
                        Keywords = Words("interface", "theme")
                    },
                    new SliderRow("Background dim", "Darkens the map background during play.", SliderPart.Of(s.BackgroundDim, SettingsLabels.Percent, NumberEntry.Percent))
                    {
                        Keywords = Words("brightness", "darken", "bg", "wallpaper")
                    },
                    new SliderRow("Song select dim", "Darkens the map background on song select.", SliderPart.Of(s.SongSelectDim, SettingsLabels.Percent, NumberEntry.Percent))
                    {
                        Keywords = Words("dim", "darken", "wallpaper", "menu", "select", "brightness")
                    },
                    new ColourFieldRow("Background color", () => s.BackgroundColourValue, c => s.BackgroundColour.Value = HexColour.Format(c),
                        describe: () => "The color behind the map background.")
                    {
                        Keywords = Words("colour", "black", "backdrop", "wallpaper", "solid", "fill")
                    },
                    DropdownRow.ForEnum("Menu rail", "The buttons at the left of song select.", s.MenuRail, SettingsLabels.MenuRail, Words("sidebar", "navigation", "icons", "labels", "tooltip"))
                }).ToArray()),
                new SettingsSection(SkinSectionName, "Key shapes and the skin you play with.", new CatalogEntry[]
                {
                    new DropdownRow("Active skin", "The skin that colors keys, notes and judgments.", () => s.AvailableSkinNames,
                        () => s.AvailableSkinNames.IndexOf(s.CurrentSkin.Value.Name), i => s.SelectSkin(s.AvailableSkinNames[i]), () => s.CurrentSkin.Value.Name)
                    {
                        Scope = SettingModeScope.Typing,
                        Keywords = Words("preset", "current", "switch")
                    },
                    Scoped(SettingAliases.KeyShape(s), SettingModeScope.Typing),
                }.Concat(VsrgSkinRows(env)).Concat(new CatalogEntry[]
                {
                    new ActionRow("Edit skin", "Open the skin editor for the active skin.", "Edit skin…", env.EditSkin ?? (() => { }))
                    {
                        Keywords = Words("editor", "customize", "create")
                    },
                    new ActionRow("Import skin", "Add a Rhythm Typer skin from an .rts file.", "Import .rts skin…", env.ImportSkin)
                    {
                        Keywords = Words("load", "install", "open")
                    }
                }).ToArray()),
                new SettingsSection("Keyboard", "Where keys sit, their size and their opacity.", new CatalogEntry[]
                {
                    new DropdownRow("Layout", "Which character each key position needs and shows.",
                        () => SettingsLabels.LayoutChoices(s.CustomLayouts.Value).Select(l => l.Name).ToList(),
                        () => Math.Max(0, SettingsLabels.LayoutChoices(s.CustomLayouts.Value).ToList().FindIndex(l => l.Id == s.Layout.Value)),
                        i => s.Layout.Value = SettingsLabels.LayoutChoices(s.CustomLayouts.Value)[i].Id)
                    {
                        Keywords = Words("qwerty", "azerty", "dvorak", "colemak", "keymap")
                    },
                    SettingAliases.KeySize(s),
                    SettingAliases.KeySpacing(s),
                    new SliderRow("Row spacing", "Gap between rows.", SliderPart.Of(s.RowSpacing, v => SettingsLabels.Multiplier(v, 2), NumberEntry.Multiplier))
                    {
                        Keywords = Words("distance", "padding", "vertical")
                    },
                    new MiniSlidersRow("Offset X / Y", "Moves the whole keyboard: left-right, then up-down.", new[]
                    {
                        SliderPart.Of(s.OffsetX, SettingsLabels.Pixels, NumberEntry.Pixels),
                        SliderPart.Of(s.OffsetY, SettingsLabels.Pixels, NumberEntry.Pixels)
                    })
                    {
                        Keywords = Words("position", "center", "horizontal", "vertical")
                    },
                    new SliderRow("Split", "Splits the keyboard into two halves with this gap.", SliderPart.Of(s.Split, SettingsLabels.Pixels, NumberEntry.Pixels))
                    {
                        Keywords = Words("separate", "divide", "apart")
                    },
                    SettingAliases.LabelSize(s),
                    SettingAliases.UnpressedKeyOpacity(s)
                }, SettingModeScope.Typing),
                new SettingsSection("Gameplay", "How notes approach, fade and react.", new CatalogEntry[]
                {
                    new ToggleRow("Instant pause", "Esc pauses as soon as it is pressed.", s.InstantPause)
                    {
                        Keywords = Words("pause", "hold", "escape", "quit", "immediate", "menu")
                    },
                    // The reason for the dimming shows only while the row is dimmed.
                    new SliderRow("Hold to pause", "How long Esc must be held.", SliderPart.Of(s.PauseHoldMs, SettingsLabels.Seconds, NumberEntry.Seconds),
                        () => !s.InstantPause.Value,
                        () => s.InstantPause.Value ? "How long Esc must be held. Needs Instant pause off." : "How long Esc must be held.")
                    {
                        Keywords = Words("pause", "hold", "escape", "quit", "delay", "menu")
                    },
                    new SliderRow("Hold to retry", "How long ` must be held.", SliderPart.Of(s.RetryHoldMs, SettingsLabels.Seconds, NumberEntry.Seconds))
                    {
                        Keywords = Words("retry", "restart", "hold", "delay", "backtick", "tilde")
                    },
                    Heading("Approach", SettingModeScope.Typing),
                    new SliderRow("Approach time", "How long a note takes to reach its key.", SliderPart.Of(s.ApproachTimeMs, SettingsLabels.Milliseconds, NumberEntry.Milliseconds))
                    {
                        Scope = SettingModeScope.Typing,
                        Keywords = Words("ar", "rate", "speed", "fast", "slow")
                    },
                    new ToggleRow("Reverse approach", "Play the approach indicator backwards.", s.ReverseApproachCircles)
                    {
                        Scope = SettingModeScope.Typing,
                        Keywords = Words("invert", "inverse", "grow")
                    },
                    new ToggleRow("Mixed approach", "Reverses hold notes only. Turns Combined approach off.", s.MixedApproach)
                    {
                        Scope = SettingModeScope.Typing,
                        Keywords = Words("invert", "inverse")
                    },
                    new ToggleRow("Combined approach", "Shows normal and reversed indicators together. Turns Mixed approach off.", s.CombinedApproach)
                    {
                        Scope = SettingModeScope.Typing,
                        Keywords = Words("both", "double", "dual")
                    },
                    new SliderRow("Approach start scale", "How large the indicator is when it appears.", SliderPart.Of(s.ApproachStartScale, v => SettingsLabels.Multiplier(v, 1), NumberEntry.Multiplier))
                    {
                        Scope = SettingModeScope.Typing,
                        Keywords = Words("size", "circle", "ring")
                    },
                    DropdownRow.ForEnum("Approach easing", "The curve the indicator follows while closing in.", s.ApproachEasing, SettingsLabels.Easing, Words("ease", "animation", "linear", "bounce"), SettingModeScope.Typing),
                    Heading("Notes", SettingModeScope.Typing),
                    new SliderRow("Note fade in", "Time a note takes to appear.", SliderPart.Of(s.NoteFadeInMs, SettingsLabels.Milliseconds, NumberEntry.Milliseconds))
                    {
                        Scope = SettingModeScope.Typing,
                        Keywords = Words("fadein", "opacity", "alpha")
                    },
                    new SliderRow("Note fade out", "Time a note takes to disappear after a hit.", SliderPart.Of(s.NoteFadeOutMs, SettingsLabels.Milliseconds, NumberEntry.Milliseconds))
                    {
                        Scope = SettingModeScope.Typing,
                        Keywords = Words("fadeout", "opacity", "alpha", "vanish")
                    },
                    new ToggleRow("Hidden approach", "Approach indicators fade out before reaching the key.", s.HiddenApproach)
                    {
                        Scope = SettingModeScope.Typing,
                        Keywords = Words("hd", "invisible", "vanish")
                    },
                    new SliderRow("Hidden fade point", "How close to the key the indicator starts to fade. Needs Hidden approach.",
                        SliderPart.Of(s.HiddenFadePoint, v => SettingsLabels.Percent(v * 100.0), NumberEntry.FractionPercent), () => s.HiddenApproach.Value)
                    {
                        Scope = SettingModeScope.Typing,
                        Keywords = Words("hd", "invisible", "distance")
                    },
                    Heading("Feedback"),
                    new ToggleRow("Key press animation", "Keys dip when pressed.", s.KeyPressAnimation)
                    {
                        Scope = SettingModeScope.Typing,
                        Keywords = Words("bounce", "shrink", "effect")
                    },
                    Scoped(SettingAliases.KeyPressGlow(s), SettingModeScope.Typing),
                    Scoped(SettingAliases.HitGlow(s), SettingModeScope.Typing),
                    Scoped(SettingAliases.Particles(s), SettingModeScope.Typing),
                    DropdownRow.ForEnum("Judgment position", "Where hit judgments appear.", s.JudgmentPosition, SettingsLabels.JudgmentPosition,
                        Words("where", "location", "place", "top", "popup")),
                    new SliderRow("Judgment size", "How large hit judgments are.", SliderPart.Of(s.JudgmentSize, SettingsLabels.Percent, NumberEntry.Percent))
                    {
                        Keywords = Words("scale", "bigger", "smaller", "font", "text", "popup")
                    },
                    new MiniSlidersRow("Judgment offset X / Y", "Moves the judgment: left-right, then up-down. Needs Top of playfield.", new[]
                    {
                        SliderPart.Of(s.JudgmentOffsetX, SettingsLabels.Pixels, NumberEntry.Pixels),
                        SliderPart.Of(s.JudgmentOffsetY, SettingsLabels.Pixels, NumberEntry.Pixels)
                    }, () => s.JudgmentPosition.Value == JudgmentPosition.TopOfPlayfield)
                    {
                        Keywords = Words("position", "move", "place", "horizontal", "vertical")
                    },
                    new ToggleRow("Hide perfect judgments", "Hide the marvelous and perfect judgment text.", s.HidePerfectJudgments)
                    {
                        Keywords = Words("judgement", "popup", "marvellous")
                    },
                    new ToggleRow("Show marvelous", "Show the marvelous judgment text.", s.ShowMarvelousJudgments)
                    {
                        Keywords = Words("judgement", "marvellous", "popup")
                    },
                    Heading("Typing", SettingModeScope.Typing),
                    new SliderRow("Typing section fade", "How long typing sections fade in and out.",
                        SliderPart.Of(s.TypingFadeMs, SettingsLabels.MillisecondsOrOff, NumberEntry.Milliseconds, fieldFormat: SettingsLabels.Milliseconds))
                    {
                        Scope = SettingModeScope.Typing,
                        Keywords = Words("typing", "text", "lyrics", "fade", "opacity")
                    },
                    new ToggleRow("Caps lock indicator", "Shows when Caps Lock is on during typing sections.", s.ShowCapsLockIndicator)
                    {
                        Scope = SettingModeScope.Typing,
                        Keywords = Words("caps", "capital", "uppercase", "typing", "warning")
                    },
                    new KeyBindingRow("Free typing key", "Opens an unscored text box during a play.", s.FreeTypingKey)
                    {
                        Scope = SettingModeScope.Typing,
                        Keywords = Words("typing", "text", "chat", "keybind", "hotkey", "shortcut")
                    },
                    Heading("Storyboards"),
                    new ToggleRow("Storyboard visuals", "Show storyboard effects. Off hides them without changing judging.", s.StoryboardVisuals)
                    {
                        Keywords = Words("storyboard", "effects", "visuals", "sprites", "animation", "background")
                    }
                }.Concat(ReplayAndProfileRows(env)).ToArray()),
                new SettingsSection("Note coloring", "Colors that show each note's beat.", new CatalogEntry[]
                {
                    new ToggleRow("Snap coloring", "Color notes by their position in the beat.", s.SnapColoringEnabled)
                    {
                        Keywords = Words("colour", "divisor", "rhythm", "tick")
                    },
                    DropdownRow.ForEnum("Snap mode", "How a note's beat is chosen: nearest, forward, or on the map's global grid.", s.SnapMode, SettingsLabels.SnapMode, Words("divisor", "colour")),
                    new ToggleRow("Hold note snap coloring", "Color hold note rings by snap too.", s.HoldSnapColoring)
                    {
                        Keywords = Words("colour", "long", "ln")
                    },
                    new SwatchRow("Snap colors", "One color for each beat division.", () => SettingsLabels.SnapSwatches(s.SnapColours.Value))
                    {
                        Keywords = Words("palette", "colour", "divisor")
                    },
                    new ToggleSwatchRow("Simultaneous notes", "Give notes hit at the same time their own color.", s.SimultaneousNotes, s.SimultaneousNoteColour)
                    {
                        Keywords = Words("chord", "jump", "double", "colour")
                    },
                    SettingAliases.IgnoreHolds(s)
                }, SettingModeScope.Typing),
                new SettingsSection("Audio", "Volume of each sound group.", new CatalogEntry[]
                {
                    new SliderRow("Master", "Overall volume.", SliderPart.Of(audio.MasterVolume, SettingsLabels.Volume, NumberEntry.Percent))
                    {
                        Keywords = Words("sound", "mute", "loud", "quiet")
                    },
                    new SliderRow("Music", "Volume of the map's music.", SliderPart.Of(audio.MusicVolume, SettingsLabels.Volume, NumberEntry.Percent))
                    {
                        Keywords = Words("song", "track", "bgm", "mute")
                    },
                    new SliderRow("Hitsounds", "Volume of hit sounds.", SliderPart.Of(audio.HitsoundVolume, SettingsLabels.Volume, NumberEntry.Percent))
                    {
                        Keywords = Words("sfx", "effects", "clap", "mute")
                    },
                    new SliderRow("Buttons", "Volume of menu clicks.", SliderPart.Of(audio.ButtonVolume, SettingsLabels.Volume, NumberEntry.Percent))
                    {
                        Keywords = Words("ui", "interface", "sfx", "mute")
                    }
                }),
                new SettingsSection("Timing", "Offsets, delays and judging.", new CatalogEntry[]
                {
                    new SliderRow("Audio offset", "Shifts the music against the notes.", SliderPart.Of(s.AudioOffset, SettingsLabels.Milliseconds, NumberEntry.Milliseconds))
                    {
                        Keywords = Words("latency", "sync", "lag", "delay", "calibration")
                    },
                    new SliderRow("Visual offset", "Shifts the notes against the music.", SliderPart.Of(s.VisualOffset, SettingsLabels.Milliseconds, NumberEntry.Milliseconds))
                    {
                        Keywords = Words("latency", "sync", "lag", "display", "calibration")
                    },
                    new SliderRow("Release offset", "Added to the audio offset when judging hold releases.", SliderPart.Of(s.ReleaseOffsetMs, SettingsLabels.Milliseconds, NumberEntry.Milliseconds))
                    {
                        Keywords = Words("hold", "ln", "late", "early")
                    },
                    new SliderRow("Initial delay", "Wait before a map starts.", SliderPart.Of(s.InitialDelayMs, SettingsLabels.Seconds, NumberEntry.Seconds))
                    {
                        Keywords = Words("start", "lead", "countdown", "intro")
                    },
                    new SliderRow("Retry delay", "Wait before a retry starts.", SliderPart.Of(s.RetryDelayMs, SettingsLabels.Seconds, NumberEntry.Seconds))
                    {
                        Keywords = Words("restart", "reset", "again")
                    },
                    // The typing mode's level; the lane modes are judged by the ruleset chosen in song select. Official mode takes its
                    // windows from the chart, so the row stays visible but cannot change anything; the reason shows only while it is
                    // dimmed.
                    new DropdownRow("Judge", JudgeDescription, () => SettingsLabels.JudgeOptions,
                        () => s.JudgeLevel.Value - Gameplay.Scoring.JudgeLevels.Min, i => s.JudgeLevel.Value = Gameplay.Scoring.JudgeLevels.Min + i,
                        enabled: () => !s.ShowOfficialRatings.Value,
                        describe: () => s.ShowOfficialRatings.Value ? $"{JudgeDescription} {NeedsOfficialOff}" : JudgeDescription)
                    {
                        Scope = SettingModeScope.Typing,
                        Keywords = Words("od", "overall", "difficulty", "windows", "accuracy", "j4")
                    }
                }.Concat(OdOverrideRows(env)).Concat(RulesetRows(env)).ToArray()),
                new SettingsSection("Display", "Window and frame rate.", new CatalogEntry[]
                {
                    DropdownRow.ForEnum("Window mode", "How the game window is shown.", s.WindowMode, SettingsLabels.Window, Words("fullscreen", "borderless", "windowed", "screen")),
                    FrameLimitRow(env),
                    new ToggleRow("Show FPS", "Show the frame rate in a corner of the screen.", s.ShowFps)
                    {
                        Keywords = Words("framerate", "counter", "performance", "overlay")
                    }
                }),
                new SettingsSection("Ratings", "Which ratings the game shows.", new CatalogEntry[]
                {
                    new ToggleRow("Official star rating & pp", "Off: Rhythm Rating (RR) and Rhythm Score (RS).", s.ShowOfficialRatings)
                    {
                        Keywords = Words("stars", "difficulty", "sr", "points", "ranked")
                    }
                }),
                new SettingsSection(ImportSectionName, "Bring settings over from Rhythm Typer.", new CatalogEntry[]
                {
                    new ActionRow("Rhythm Typer settings", ChooseHint, "Import Rhythm Typer settings…", env.ImportSettings,
                        () => env.CanPickFiles() ? ChooseHint : DropHint)
                    {
                        Keywords = Words("rt", "transfer", "migrate", "copy")
                    }
                }.Concat(ExternalFolderRows(env)).ToArray()),
                new SettingsSection("Developer", "Tools for skin and UI work.", new CatalogEntry[]
                {
                    new ToggleRow("Contrast & readability checks", "Lists low-contrast colors and text under 14 px in the skin gallery.", s.ShowDebugChecks)
                    {
                        Keywords = Words("accessibility", "wcag", "debug", "legibility")
                    }
                })
            };

            if (env.Vsrg != null)
            {
                // Place VSRG and Keybinds right after Skin (where Keyboard sits for Typing).
                all.Insert(2, BuildVsrgSection(env, effectiveKeymode, onSelectKeymode));
                all.Insert(3, BuildKeybindsSection(env, effectiveKeymode, onSelectKeymode));
            }

            return FilterForMode(all, modeFilter);
        }

        /// <summary>
        /// The frame limit, whose options and description carry the numbers of the screen the window is on. They are built
        /// again only when the screen's refresh rate or the choice changes, not in every frame.
        /// </summary>
        private static DropdownRow FrameLimitRow(SettingsEnvironment env)
        {
            var limit = env.Skins.FrameLimit;
            var values = Enum.GetValues<FrameLimit>();
            double Refresh() => DrawPacing.RefreshOrFallback(env.ScreenRefreshHz?.Invoke() ?? 0.0);

            // Each cache is one reference, because the update and the draw thread both read the row.
            Tuple<double, IReadOnlyList<string>>? options = null;
            IReadOnlyList<string> Options()
            {
                double hz = Refresh();
                var built = options;
                if (built == null || built.Item1 != hz)
                    options = built = Tuple.Create(hz, SettingsLabels.EnumOptions<FrameLimit>(value => SettingsLabels.FrameLimit(value, hz)));
                return built.Item2;
            }

            Tuple<double, FrameLimit, string>? description = null;
            string Describe()
            {
                double hz = Refresh();
                var chosen = limit.Value;
                var built = description;
                if (built == null || built.Item1 != hz || built.Item2 != chosen)
                    description = built = Tuple.Create(hz, chosen, SettingsLabels.FrameLimitDescription(chosen, hz));
                return built.Item3;
            }

            return new DropdownRow("Frame limit", "", Options, () => Array.IndexOf(values, limit.Value), i => limit.Value = values[i], describe: Describe)
            {
                Keywords = Words("fps", "vsync", "framerate", "performance", "lag", "unlimited")
            };
        }

        internal static int IndexOf(IReadOnlyList<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], value, StringComparison.Ordinal)) return i;
            }
            return -1;
        }
    }
}
