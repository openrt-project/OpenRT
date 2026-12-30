using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Framework.Bindables;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Mods;
using OpenRT.Input;
using OpenRT.Library.OsuLazer;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.Threading;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.Updates;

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
    /// <param name="Toasts">Where a kept colour change and a reset post their undo toast; no toast is posted when null.</param>
    /// <param name="IsExternalFolderAway">Whether an added song folder was missing when the songs were last read, which its row then says.</param>
    /// <param name="FolderNote">What the row of an added song folder says in place of its path while the folder is read, or once parts of it were left out; null for the path.</param>
    /// <param name="OsuLazer">How the library of osu!lazer is, asked by the drawing thread too; its row is left out when null.</param>
    /// <param name="OsuLazerShown">Called by the drawing thread for every frame that shows the switch of osu!lazer with its number of songs.</param>
    /// <param name="SwitchOsuLazer">Puts the songs of osu!lazer into the library or takes them out.</param>
    /// <param name="ChooseOsuLazerFolder">Asks for the folder of osu!lazer.</param>
    /// <param name="AccentSkin">The UI skin whose ready accent colours the Accent color rows offer; the rows are left out when null.</param>
    /// <param name="ScreenRefreshHz">The refresh rate of the screen the window is on, for the Frame limit row's numbers; unknown when null or 0.</param>
    /// <param name="SongSelectSkinDim">
    /// The percent the menu skin in use dims a song's picture by, which the Song select dim row shows until the player sets
    /// a number; taken from <paramref name="AccentSkin"/> when null.
    /// </param>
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
        Func<string, bool>? IsExternalFolderAway = null,
        Func<string, string?>? FolderNote = null,
        Func<LazerStatus>? OsuLazer = null,
        Action? OsuLazerShown = null,
        Action? SwitchOsuLazer = null,
        Action? ChooseOsuLazerFolder = null,
        Action? OpenRulesets = null,
        Func<UiSkin>? AccentSkin = null,
        Func<double>? ScreenRefreshHz = null,
        Func<double>? SongSelectSkinDim = null,
        Func<IReadOnlyList<KeymodeKey>>? LibraryLayouts = null);

    /// <summary>Which section is meant, whatever words name it.</summary>
    public enum SettingsSectionId
    {
        MenuLook,
        Skin,
        LaneModes,
        LaneKeys,
        TypingKeyboard,
        DuringPlay,
        NoteColours,
        Sound,
        Timing,
        Screen,
        DifficultyNumbers,
        BringOver
    }

    /// <summary>A named group of settings, one tab of the screen's rail.</summary>
    internal sealed record SettingsSection(
        SettingsSectionId Id, Func<string> NameText, Func<string> BlurbText, IReadOnlyList<CatalogEntry> Entries, SettingModeScope Scope = SettingModeScope.Shared)
    {
        public string Name => NameText();

        public string Blurb => BlurbText();

        public IEnumerable<SettingRow> Rows => Entries.OfType<SettingRow>();
    }

    /// <summary>The settings screen's sections and rows, each row bound to the setting it shows.</summary>
    internal static class SettingsCatalog
    {
        public static string DropHint => Texts.Settings.OtherGameFileDrop();

        /// <summary>What the Rhythm Judge row says it does; the mod menu's Rhythm Judge row says the same.</summary>
        public static string RhythmJudgeDescription => Texts.Settings.JudgingStrictnessDescription();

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

            yield return new ToggleRow(Texts.Settings.ForcedDifficulty, Texts.Settings.ForcedDifficultyDescription, On, () => mods.SetOdEnabled(!On()),
                enabled: Official,
                describe: () => Official() ? Texts.Settings.ForcedDifficultyDescription() : Texts.Settings.ForcedDifficultyUnavailable())
            {
                Scope = SettingModeScope.Typing,
                SearchWords = Texts.Settings.ForcedDifficultySearch
            };
            yield return new SliderRow(Texts.Settings.ForcedDifficultyValue, Texts.Settings.ForcedDifficultyValueDescription,
                new SliderPart(OdOverrideMod.Min, OdOverrideMod.Max, OdOverrideMod.Step, () => mods.OdValue, v => mods.SetOd(v), OdOverrideMod.Format, NumberEntry.Plain),
                enabled: () => Official() && On(),
                describe: () => !Official() ? Texts.Settings.ForcedDifficultyValueUnavailable()
                    : !On() ? Texts.Settings.ForcedDifficultyValueSwitchFirst()
                    : Texts.Settings.ForcedDifficultyValueDescription())
            {
                Scope = SettingModeScope.Typing,
                SearchWords = Texts.Settings.ForcedDifficultyValueSearch
            };
        }

        // Without a number of the player's the row shows the skin's own dim; a step or a typed number then is the player's.
        private static SliderPart SongSelectDimPart(SettingsEnvironment env, Bindable<double?> setting) => new(
            0.0, 100.0, 1.0,
            () => Math.Clamp(setting.Value
                ?? env.SongSelectSkinDim?.Invoke()
                ?? Math.Round((env.AccentSkin?.Invoke().Backdrop ?? new UiBackdrop()).Dim * 100.0, 4), 0.0, 100.0),
            value => setting.Value = value, SettingsLabels.Percent, NumberEntry.Percent);

        /// <summary>
        /// The accent colour: the UI skin's ready colours or the player's own, and the own colour itself. Whichever row holds
        /// the colour in use says so when that colour looks like Bad or Miss.
        /// </summary>
        private static IEnumerable<CatalogEntry> AccentRows(SettingsEnvironment env)
        {
            if (env.AccentSkin is not { } skin) yield break;
            var accent = env.Skins.Accent;

            bool Own() => accent.Source.Value == AccentSource.Custom;
            string? Hint() => skin().MistakeLookalike(accent.Preferences(env.Skins.InterfaceMode.Value)) is { } judgment
                ? Texts.Settings.HighlightLikeJudgment(judgment)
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

            yield return new DropdownRow(Texts.Settings.HighlightColour, Texts.Settings.HighlightColourDescription,
                () => Ready().Select(SettingsLabels.AccentName).Append(Texts.Settings.HighlightColourOwn()).ToList(), Selected, Select,
                fallback: Texts.Settings.HighlightColourSkin, note: () => Own() ? null : Hint())
            {
                SearchWords = Texts.Settings.HighlightColourSearch
            };
            // Listed only while it is the choice; each screen rebuilds its rows when the choice changes.
            if (!Own()) yield break;
            yield return new ColourFieldRow(Texts.Settings.OwnHighlightColour, () => accent.OwnColour, c => accent.Own.Value = HexColour.Format(c),
                describe: Texts.Settings.OwnHighlightColourDescription, note: Hint)
            {
                SearchWords = Texts.Settings.OwnHighlightColourSearch
            };
        }

        // The switch shows what this build does, and a press is the player's own choice from then on.
        private static ToggleRow NewVersionRow(SkinManager skins)
        {
            var choice = skins.Updates.Check;
            bool Asks() => UpdateRules.Asks(choice.Value, GameVersion.Current);
            return new ToggleRow(Texts.Settings.NewVersionNotice, Texts.Settings.NewVersionNoticeDescription, Asks,
                () => choice.Value = Asks() ? UpdateCheckChoice.Off : UpdateCheckChoice.On)
            {
                SearchWords = Texts.Settings.NewVersionNoticeSearch
            };
        }

        private static IEnumerable<CatalogEntry> ReplayAndProfileRows(SettingsEnvironment env)
        {
            var s = env.Skins;
            yield return new HeadingEntry(Texts.Settings.GroupPlayer);
            yield return new TextFieldRow(Texts.Settings.PlayerName, Texts.Settings.PlayerNameDescription, s.PlayerName,
                Texts.Common.PlayerUnnamed, SkinManager.MaxPlayerNameLength)
            {
                SearchWords = Texts.Settings.PlayerNameSearch
            };

            if (env.AvatarFileNames is { } avatarFiles)
            {
                IReadOnlyList<string> AvatarOptions()
                {
                    var files = avatarFiles();
                    var list = new string[files.Count + 1];
                    list[0] = Texts.Settings.ProfilePictureInitials();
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
                yield return new DropdownRow(Texts.Settings.ProfilePicture, Texts.Settings.ProfilePictureDescription,
                    AvatarOptions, SelectedAvatarIndex, SelectAvatarIndex, fallback: Texts.Settings.ProfilePictureInitials)
                {
                    SearchWords = Texts.Settings.ProfilePictureSearch
                };
            }

            if (env.ImportAvatar is { } importAvatar)
            {
                yield return new ActionRow(Texts.Settings.PictureFile, Texts.Settings.PictureFileDescription, Texts.Settings.ChoosePictureFile, importAvatar,
                    describe: () => env.CanPickFiles() ? Texts.Settings.PictureFileDescription() : Texts.Settings.PictureFileDrop())
                {
                    SearchWords = Texts.Settings.PictureFileSearch
                };
            }

            if (env.OpenAvatarsFolder is { } openAvatarsFolder)
            {
                yield return new ActionRow(Texts.Settings.PictureFolder, Texts.Settings.PictureFolderDescription, Texts.Common.OpenFolder, openAvatarsFolder)
                {
                    SearchWords = Texts.Settings.PictureFolderSearch
                };
            }

            yield return new ToggleRow(Texts.Settings.ComparisonLevelScores, Texts.Settings.ComparisonLevelScoresDescription, s.StandardizeR7Scores)
            {
                SearchWords = Texts.Settings.ComparisonLevelScoresSearch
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
            // A layout the library has charts of, such as 4K Double, has its settings too, as has the one in use for its lanes.
            if (env.LibraryLayouts != null && env.Vsrg is { } vsrg)
            {
                var library = env.LibraryLayouts();
                foreach (var own in library)
                {
                    Ensure(own);
                    if (own.Mode == GameMode.Vsrg) Ensure(vsrg.Layouts.Chosen(own.KeyCount, library));
                }
            }
            list.Sort();
            return list;
        }

        private static IEnumerable<CatalogEntry> VsrgSkinRows(SkinManager skins, SettingsEnvironment env)
        {
            if (env.Vsrg is not { } vsrg || env.VsrgSkinNames is not { } names || env.VsrgSkin is not { } current || env.SelectVsrgSkin is not { } select)
                yield break;

            yield return new DropdownRow(Texts.Settings.LaneSkin, Texts.Settings.LaneSkinDescription, () => names().Select(name => ShippedNames.SkinName(skins, name)).ToList(),
                () => IndexOf(names(), current()),
                i =>
                {
                    var list = names();
                    if (i < 0 || i >= list.Count) return;
                    select(list[i]);
                    vsrg.ActiveSkin.Value = list[i];
                },
                () => ShippedNames.SkinName(skins, current()))
            {
                Scope = SettingModeScope.Vsrg,
                SearchWords = Texts.Settings.LaneSkinSearch
            };
        }

        private static IEnumerable<CatalogEntry> RulesetRows(SettingsEnvironment env)
        {
            if (env.OpenRulesets is not { } openRulesets) yield break;
            yield return new HeadingEntry(Texts.Settings.GroupRulesets);
            yield return new ActionRow(Texts.Settings.ScoringRuleSets, Texts.Settings.ScoringRuleSetsDescription, Texts.Settings.OpenRulesets, openRulesets)
            {
                SearchWords = Texts.Settings.ScoringRuleSetsSearch
            };
        }

        private static IEnumerable<CatalogEntry> ExternalFolderRows(SettingsEnvironment env)
        {
            if (env.ExternalFolders == null && env.AddExternalFolder == null) yield break;
            yield return new HeadingEntry(Texts.Settings.GroupSongFolders);

            if (env.AddExternalFolder is { } addFolder)
            {
                yield return new ActionRow(Texts.Settings.NewSongFolder, Texts.Settings.NewSongFolderDescription, Texts.Settings.AddSongFolder, addFolder,
                    describe: () => env.CanPickFiles() ? Texts.Settings.NewSongFolderDescription() : Texts.Settings.NewSongFolderNoPicker())
                {
                    SearchWords = Texts.Settings.NewSongFolderSearch
                };
            }

            if (OsuLazerRow(env) is { } osuLazer) yield return osuLazer;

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
                int number = count;
                Func<string> label = number == 1
                    ? () => Texts.Settings.SongFolder(shortName)
                    : () => Texts.Settings.SongFolderRepeated(shortName, number);
                string target = folder;
                yield return new ActionRow(label, () => target, Texts.Common.RemoveEntry, () => env.RemoveExternalFolder?.Invoke(target),
                    describe: () => env.IsExternalFolderAway?.Invoke(target) == true
                        ? Texts.Settings.SongFolderAway(target)
                        : env.FolderNote?.Invoke(target) ?? target,
                    enabled: () => env.RemoveExternalFolder != null)
                {
                    SearchWords = Texts.Settings.SongFolderSearch
                };
            }
        }

        /// <summary>
        /// The library of osu!lazer: a switch, or a button that asks for its folder while none is found; each screen rebuilds its
        /// rows when that changes. Null when the game has no such library.
        /// </summary>
        private static SettingRow? OsuLazerRow(SettingsEnvironment env)
        {
            if (env.OsuLazer is not { } library) return null;
            if (library().IsMissing)
            {
                return new ActionRow(Texts.Settings.OsuLazerLibrary, Texts.Settings.OsuLazerMissing, Texts.Settings.ChooseOsuLazerFolder,
                    () => env.ChooseOsuLazerFolder?.Invoke(),
                    describe: () => env.CanPickFiles() ? Texts.Settings.OsuLazerMissing() : Texts.Settings.OsuLazerNoPicker(),
                    enabled: env.CanPickFiles)
                {
                    SearchWords = Texts.Settings.OsuLazerSearch
                };
            }
            return new ToggleRow(Texts.Settings.OsuLazerLibrary, Texts.Settings.OsuLazerLibraryDescription, () => library().Choice.On,
                () => env.SwitchOsuLazer?.Invoke(), describe: () => OsuLazerState(library(), env))
            {
                Shown = env.OsuLazerShown,
                SearchWords = Texts.Settings.OsuLazerSearch
            };
        }

        // What stops the songs comes first, then how far they are read.
        private static string OsuLazerState(LazerStatus library, SettingsEnvironment env) =>
            library.IsAway ? Texts.Settings.OsuLazerAway()
            : library.Trouble == LazerOutcome.OtherLayout ? Texts.Settings.OsuLazerOtherVersion()
            : library.Trouble == LazerOutcome.Unreadable ? Texts.Settings.OsuLazerDamaged()
            : library is { Choice.On: true, Place.Folder: { } folder } && env.FolderNote?.Invoke(folder) is { } note ? note
            : library.Songs is int songs ? Texts.Settings.OsuLazerSongs(songs)
            : Texts.Settings.OsuLazerLibraryDescription();

        /// <summary>
        /// How a Mania long note looks once it was let go. The color of a note held again is listed only while it is the
        /// choice; each screen rebuilds its rows when the choice changes.
        /// </summary>
        private static IEnumerable<CatalogEntry> LetGoHoldRows(SettingsEnvironment env)
        {
            var skins = env.Skins;
            yield return new ColourFieldRow(Texts.Settings.ManiaLetGoColour, () => skins.ManiaLetGoColourValue,
                c => skins.ManiaLetGoColour.Value = HexColour.Format(c), describe: Texts.Settings.ManiaLetGoColourDescription)
            {
                Scope = SettingModeScope.Vsrg,
                SearchWords = Texts.Settings.ManiaLetGoColourSearch
            };
            yield return DropdownRow.ForEnum(Texts.Settings.ManiaHeldAgain, Texts.Settings.ManiaHeldAgainDescription, skins.ManiaHeldAgain,
                SettingsLabels.ManiaHeldAgain, Texts.Settings.ManiaHeldAgainSearch, SettingModeScope.Vsrg);
            if (skins.ManiaHeldAgain.Value != ManiaHeldAgainLook.OwnColour) yield break;
            yield return new ColourFieldRow(Texts.Settings.ManiaHeldAgainColour, () => skins.ManiaHeldAgainColourValue,
                c => skins.ManiaHeldAgainColour.Value = HexColour.Format(c), describe: Texts.Settings.ManiaHeldAgainColourDescription)
            {
                Scope = SettingModeScope.Vsrg,
                SearchWords = Texts.Settings.ManiaHeldAgainColourSearch
            };
        }

        private static SettingsSection BuildVsrgSection(SettingsEnvironment env, KeymodeKey selectedKeymode, Action<KeymodeKey>? onSelectKeymode)
        {
            VsrgSettings vsrg = env.Vsrg!;
            var choices = KeymodeChoices(env, selectedKeymode);
            var choiceLabels = new TextBuilt<IReadOnlyList<string>>(() => choices.Select(TextNames.Mode).ToList());
            int selectedIndex = Math.Max(0, choices.ToList().FindIndex(k => k == selectedKeymode));
            KeymodeKey km = choices[selectedIndex];

            bool HasSpeedOverride() => vsrg.GetProfile(km)?.ScrollSpeedPxPerSec.HasValue == true;
            bool HasReceptorOverride() => vsrg.GetProfile(km)?.ReceptorPosition.HasValue == true;
            // Where the keymode's hit line stands now, the lane skin's place included.
            double HitLine() => VsrgHitLine.Position(vsrg.Resolve(km).PlayerReceptorPosition, env.Skins.CurrentVsrgSkin.Value.Vsrg ?? VsrgSkinData.CreateDefault());

            var entries = new CatalogEntry[]
            {
                new HeadingEntry(Texts.Settings.GroupLaneDefaults, SettingModeScope.Vsrg),
                new SliderRow(Texts.Settings.ScrollSpeed, Texts.Settings.ScrollSpeedDescription,
                    SliderPart.Of(vsrg.ScrollSpeed, SettingsLabels.PixelsPerSecond, NumberEntry.Plain, SettingsLabels.Whole))
                {
                    Scope = SettingModeScope.Vsrg,
                    SearchWords = Texts.Settings.ScrollSpeedSearch
                },
                new ToggleRow(Texts.Settings.NotesRiseUp, Texts.Settings.NotesRiseUpDescription, vsrg.Upscroll)
                {
                    Scope = SettingModeScope.Vsrg,
                    SearchWords = Texts.Settings.NotesRiseUpSearch
                },
                DropdownRow.ForEnum(Texts.Settings.ScratchSide, Texts.Settings.ScratchSideDescription, vsrg.ScratchSide, SettingsLabels.ScratchSide,
                    Texts.Settings.ScratchSideSearch, SettingModeScope.Vsrg),
                new SliderRow(Texts.Settings.HitLinePosition, Texts.Settings.HitLinePositionDescription,
                    SliderPart.Of(vsrg.ReceptorPosition, v => SettingsLabels.Percent(v * 100.0), NumberEntry.FractionPercent))
                {
                    Scope = SettingModeScope.Vsrg,
                    SearchWords = Texts.Settings.HitLinePositionSearch
                },
                new ToggleRow(Texts.Settings.SplitPlayfield, Texts.Settings.SplitPlayfieldDescription, vsrg.SplitPlayfield)
                {
                    Scope = SettingModeScope.Vsrg,
                    SearchWords = Texts.Settings.SplitPlayfieldSearch
                },
                DropdownRow.ForEnum(Texts.Settings.ManiaNoteColours, Texts.Settings.ManiaNoteColoursDescription, env.Skins.ManiaNoteColours,
                    SettingsLabels.ManiaNoteColouring, Texts.Settings.ManiaNoteColoursSearch, SettingModeScope.Vsrg),
            }.Concat(LetGoHoldRows(env)).Concat(new CatalogEntry[]
            {
                new ToggleRow(Texts.Settings.SplitRatings, Texts.Settings.SplitRatingsDescription, vsrg.SplitRatings)
                {
                    Scope = SettingModeScope.Vsrg,
                    SearchWords = Texts.Settings.SplitRatingsSearch
                },
                new HeadingEntry(Texts.Settings.GroupPerKeymode, SettingModeScope.Vsrg),
                new DropdownRow(Texts.Settings.EditedKeymode, Texts.Settings.EditedKeymodeDescription,
                    () => choiceLabels.Value, () => selectedIndex, i => onSelectKeymode?.Invoke(choices[i]))
                {
                    Scope = SettingModeScope.Vsrg,
                    SearchWords = Texts.Settings.EditedKeymodeSearch
                },
                new ToggleRow(Texts.Settings.OwnScrollSpeed, Texts.Settings.OwnScrollSpeedDescription,
                    HasSpeedOverride,
                    () => vsrg.SetProfileScrollSpeed(km, HasSpeedOverride() ? null : vsrg.Resolve(km).ScrollSpeedPxPerSec))
                {
                    Scope = SettingModeScope.Vsrg,
                    SearchWords = Texts.Settings.OwnScrollSpeedSearch
                },
                new SliderRow(Texts.Settings.KeymodeScrollSpeed, Texts.Settings.KeymodeScrollSpeedDescription,
                    new SliderPart(VsrgSettings.MinScrollSpeedPxPerSec, VsrgSettings.MaxScrollSpeedPxPerSec, VsrgSettings.ScrollSpeedStep,
                        () => vsrg.Resolve(km).ScrollSpeedPxPerSec,
                        v => vsrg.SetProfileScrollSpeed(km, v),
                        SettingsLabels.PixelsPerSecond, NumberEntry.Plain, SettingsLabels.Whole),
                    enabled: HasSpeedOverride,
                    describe: () => HasSpeedOverride() ? Texts.Settings.KeymodeScrollSpeedDescription() : Texts.Settings.KeymodeScrollSpeedUnavailable())
                {
                    Scope = SettingModeScope.Vsrg,
                    SearchWords = Texts.Settings.KeymodeScrollSpeedSearch
                },
                new DropdownRow(Texts.Settings.KeymodeNoteDirection, Texts.Settings.KeymodeNoteDirectionDescription,
                    () => SettingsLabels.ScrollDirectionOverrideOptions,
                    () => vsrg.GetProfile(km)?.Upscroll switch { false => 1, true => 2, _ => 0 },
                    i => vsrg.SetProfileUpscroll(km, i switch { 1 => false, 2 => true, _ => null }))
                {
                    Scope = SettingModeScope.Vsrg,
                    SearchWords = Texts.Settings.KeymodeNoteDirectionSearch
                },
                new DropdownRow(Texts.Settings.KeymodeScratchSide, Texts.Settings.KeymodeScratchSideDescription,
                    () => SettingsLabels.ScratchSideOverrideOptions,
                    () => vsrg.GetProfile(km)?.ScratchSide switch { ScratchSide.Left => 1, ScratchSide.Right => 2, _ => 0 },
                    i => vsrg.SetProfileScratchSide(km, i switch { 1 => ScratchSide.Left, 2 => ScratchSide.Right, _ => null }))
                {
                    Scope = SettingModeScope.Vsrg,
                    SearchWords = Texts.Settings.KeymodeScratchSideSearch
                },
            }).Concat(ShowsHalves(km) ? new CatalogEntry[]
            {
                new DropdownRow(Texts.Settings.KeymodeSplitPlayfield, Texts.Settings.KeymodeSplitPlayfieldDescription,
                    () => SettingsLabels.SplitPlayfieldOverrideOptions,
                    () => vsrg.GetProfile(km)?.SplitPlayfield switch { true => 1, false => 2, _ => 0 },
                    i => vsrg.SetProfileSplitPlayfield(km, i switch { 1 => true, 2 => false, _ => null }))
                {
                    Scope = SettingModeScope.Vsrg,
                    SearchWords = Texts.Settings.KeymodeSplitPlayfieldSearch
                }
            } : Array.Empty<CatalogEntry>()).Concat(new CatalogEntry[]
            {
                new ToggleRow(Texts.Settings.OwnHitLine, Texts.Settings.OwnHitLineDescription,
                    HasReceptorOverride,
                    () => vsrg.SetProfileReceptorPosition(km, HasReceptorOverride() ? null : HitLine()))
                {
                    Scope = SettingModeScope.Vsrg,
                    SearchWords = Texts.Settings.OwnHitLineSearch
                },
                new SliderRow(Texts.Settings.KeymodeHitLine, Texts.Settings.KeymodeHitLineDescription,
                    new SliderPart(VsrgSettings.MinReceptorPosition, VsrgSettings.MaxReceptorPosition, VsrgSettings.ReceptorPositionStep,
                        HitLine,
                        v => vsrg.SetProfileReceptorPosition(km, v),
                        v => SettingsLabels.Percent(v * 100.0), NumberEntry.FractionPercent),
                    enabled: HasReceptorOverride,
                    describe: () => HasReceptorOverride() ? Texts.Settings.KeymodeHitLineDescription() : Texts.Settings.KeymodeHitLineUnavailable())
                {
                    Scope = SettingModeScope.Vsrg,
                    SearchWords = Texts.Settings.KeymodeHitLineSearch
                },
                new ActionRow(Texts.Settings.OwnKeymodeReset, Texts.Settings.OwnKeymodeResetDescription, Texts.Settings.ResetKeymodeSettings,
                    () => KeymodeResets.Overrides(vsrg, km, env.Toasts), enabled: () => vsrg.HasOverrides(km))
                {
                    Scope = SettingModeScope.Vsrg,
                    SearchWords = Texts.Settings.OwnKeymodeResetSearch
                }
            }).ToArray();
            return new SettingsSection(SettingsSectionId.LaneModes, Texts.Settings.SectionLaneModes, Texts.Settings.SectionLaneModesDescription,
                entries, SettingModeScope.Vsrg);
        }

        // Whether charts can be drawn as two halves in the keymode: it has them itself, or a named layout with as many lanes
        // has and no scratch stands in the way.
        private static bool ShowsHalves(KeymodeKey keymode) =>
            keymode.IsDouble || (!keymode.HasScratch && KeymodeKey.LayoutsWith(keymode.KeyCount).Any(layout => layout.IsDouble));

        private static SettingsSection BuildKeybindsSection(SettingsEnvironment env, KeymodeKey selectedKeymode, Action<KeymodeKey>? onSelectKeymode)
        {
            VsrgSettings vsrg = env.Vsrg!;
            var choices = KeymodeChoices(env, selectedKeymode);
            var choiceLabels = new TextBuilt<IReadOnlyList<string>>(() => choices.Select(TextNames.Mode).ToList());
            int selectedIndex = Math.Max(0, choices.ToList().FindIndex(k => k == selectedKeymode));
            KeymodeKey km = choices[selectedIndex];

            var entries = new List<CatalogEntry>
            {
                new HeadingEntry(Texts.Settings.GroupLaneKeys, SettingModeScope.Vsrg),
                new DropdownRow(Texts.Settings.KeysKeymode, Texts.Settings.KeysKeymodeDescription,
                    () => choiceLabels.Value, () => selectedIndex, i => onSelectKeymode?.Invoke(choices[i]))
                {
                    Scope = SettingModeScope.Vsrg,
                    SearchWords = Texts.Settings.KeysKeymodeSearch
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
                    int number = scratchNumber;
                    Func<string> primaryLabel = Texts.Settings.ScratchKey, primaryDescription = Texts.Settings.ScratchKeyDescription;
                    Func<string> altLabel = Texts.Settings.ScratchSecondKey, altDescription = Texts.Settings.ScratchSecondKeyDescription;
                    if (scratchTotal != 1)
                    {
                        primaryLabel = () => Texts.Settings.ScratchKeyNumbered(number);
                        primaryDescription = Texts.Settings.ScratchKeyNumberedDescription;
                        altLabel = () => Texts.Settings.ScratchSecondKeyNumbered(number);
                        altDescription = Texts.Settings.ScratchSecondKeyNumberedDescription;
                    }
                    entries.Add(new KeyBindingRow(primaryLabel, primaryDescription,
                        () => vsrg.GetKeybindMap(km).GetBinding(logicalCol).PrimaryKey,
                        k => { if (k is Veldrid.Key key) vsrg.TrySetLanePrimary(km, logicalCol, key, out _); },
                        () => vsrg.GetKeybindMap(km).CreatePolicyForLane(logicalCol, isAlternate: false),
                        allowClear: false)
                    {
                        Scope = SettingModeScope.Vsrg,
                        SearchWords = Texts.Settings.ScratchKeySearch
                    });
                    entries.Add(new KeyBindingRow(altLabel, altDescription,
                        () => vsrg.GetKeybindMap(km).GetBinding(logicalCol).AlternateKey,
                        k => vsrg.TrySetLaneAlternate(km, logicalCol, k, out _),
                        () => vsrg.GetKeybindMap(km).CreatePolicyForLane(logicalCol, isAlternate: true),
                        allowClear: true)
                    {
                        Scope = SettingModeScope.Vsrg,
                        SearchWords = Texts.Settings.ScratchSecondKeySearch
                    });
                }
                else
                {
                    normalNumber++;
                    int lane = normalNumber;
                    entries.Add(new KeyBindingRow(() => Texts.Settings.LaneKey(lane), () => Texts.Settings.LaneKeyDescription(lane),
                        () => vsrg.GetKeybindMap(km).GetBinding(logicalCol).PrimaryKey,
                        k => { if (k is Veldrid.Key key) vsrg.TrySetLanePrimary(km, logicalCol, key, out _); },
                        () => vsrg.GetKeybindMap(km).CreatePolicyForLane(logicalCol, isAlternate: false),
                        allowClear: false)
                    {
                        Scope = SettingModeScope.Vsrg,
                        SearchWords = Texts.Settings.LaneKeySearch
                    });
                }
            }

            entries.Add(new ActionRow(Texts.Settings.LaneKeysReset, Texts.Settings.LaneKeysResetDescription, Texts.Settings.ResetLaneKeys,
                () => KeymodeResets.Keys(vsrg, km, env.Toasts))
            {
                Scope = SettingModeScope.Vsrg,
                SearchWords = Texts.Settings.LaneKeysResetSearch
            });

            return new SettingsSection(SettingsSectionId.LaneKeys, Texts.Settings.SectionLaneKeys, Texts.Settings.SectionLaneKeysDescription,
                entries, SettingModeScope.Vsrg);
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
            static CatalogEntry Heading(Func<string> text, SettingModeScope scope = SettingModeScope.Shared) => new HeadingEntry(text, scope);
            static CatalogEntry Scoped(CatalogEntry entry, SettingModeScope scope)
            {
                entry.Scope = scope;
                return entry;
            }

            KeymodeKey effectiveKeymode = selectedKeymode is { Mode: GameMode.Vsrg, IsValid: true } chosen
                ? chosen
                : env.ActiveKeymode?.Invoke() is { Mode: GameMode.Vsrg, IsValid: true } active
                    ? active
                    : KeymodeKey.Vsrg(4);

            var all = new List<SettingsSection>
            {
                new SettingsSection(SettingsSectionId.MenuLook, Texts.Settings.SectionMenuLook, Texts.Settings.SectionMenuLookDescription, new CatalogEntry[]
                {
                    DropdownRow.ForEnum(Texts.Settings.MenuTheme, Texts.Settings.MenuThemeDescription, s.InterfaceMode, SettingsLabels.Theme,
                        Texts.Settings.MenuThemeSearch),
                }.Concat(AccentRows(env)).Concat(new CatalogEntry[]
                {
                    new DropdownRow(Texts.Settings.MenuSkin, Texts.Settings.MenuSkinDescription, env.UiSkinNames,
                        () => IndexOf(env.UiSkinNames(), env.UiSkin()), i => env.SelectUiSkin(env.UiSkinNames()[i]), env.UiSkin)
                    {
                        SearchWords = Texts.Settings.MenuSkinSearch
                    },
                    new SliderRow(Texts.Settings.PlayBackgroundDarkening, Texts.Settings.PlayBackgroundDarkeningDescription,
                        SliderPart.Of(s.BackgroundDim, SettingsLabels.Percent, NumberEntry.Percent))
                    {
                        SearchWords = Texts.Settings.PlayBackgroundDarkeningSearch
                    },
                    new SliderRow(Texts.Settings.SelectBackgroundDarkening, Texts.Settings.SelectBackgroundDarkeningDescription,
                        SongSelectDimPart(env, s.SongSelectDim))
                    {
                        SearchWords = Texts.Settings.SelectBackgroundDarkeningSearch
                    },
                    new ColourFieldRow(Texts.Settings.BackdropColour, () => s.BackgroundColourValue, c => s.BackgroundColour.Value = HexColour.Format(c),
                        describe: Texts.Settings.BackdropColourDescription)
                    {
                        SearchWords = Texts.Settings.BackdropColourSearch
                    },
                    DropdownRow.ForEnum(Texts.Settings.SideMenu, Texts.Settings.SideMenuDescription, s.MenuRail, SettingsLabels.MenuRail,
                        Texts.Settings.SideMenuSearch),
                    NewVersionRow(s)
                }).ToArray()),
                new SettingsSection(SettingsSectionId.Skin, Texts.Settings.SectionSkin, Texts.Settings.SectionSkinDescription, new CatalogEntry[]
                {
                    new DropdownRow(Texts.Settings.TypingSkin, Texts.Settings.TypingSkinDescription, () => s.AvailableSkinNames.Select(name => ShippedNames.SkinName(s, name)).ToList(),
                        () => s.AvailableSkinNames.IndexOf(s.CurrentSkin.Value.Name), i => s.SelectSkin(s.AvailableSkinNames[i]), () => ShippedNames.SkinName(s, s.CurrentSkin.Value.Name))
                    {
                        Scope = SettingModeScope.Typing,
                        SearchWords = Texts.Settings.TypingSkinSearch
                    },
                    Scoped(SettingAliases.KeyShape(s), SettingModeScope.Typing),
                }.Concat(VsrgSkinRows(s, env)).Concat(new CatalogEntry[]
                {
                    new ActionRow(Texts.Settings.SkinEditor, Texts.Settings.SkinEditorDescription, Texts.Settings.OpenSkinEditor, env.EditSkin ?? (() => { }))
                    {
                        SearchWords = Texts.Settings.SkinEditorSearch
                    },
                    new ActionRow(Texts.Settings.SkinFile, Texts.Settings.SkinFileDescription, Texts.Settings.AddSkinFile, env.ImportSkin)
                    {
                        SearchWords = Texts.Settings.SkinFileSearch
                    }
                }).ToArray()),
                new SettingsSection(SettingsSectionId.TypingKeyboard, Texts.Settings.SectionTypingKeyboard, Texts.Settings.SectionTypingKeyboardDescription, new CatalogEntry[]
                {
                    new DropdownRow(Texts.Settings.KeyboardLayout, Texts.Settings.KeyboardLayoutDescription,
                        () => SettingsLabels.LayoutChoices(s.CustomLayouts.Value).Select(l => l.Name).ToList(),
                        () => Math.Max(0, SettingsLabels.LayoutChoices(s.CustomLayouts.Value).ToList().FindIndex(l => l.Id == s.Layout.Value)),
                        i => s.Layout.Value = SettingsLabels.LayoutChoices(s.CustomLayouts.Value)[i].Id)
                    {
                        SearchWords = Texts.Settings.KeyboardLayoutSearch
                    },
                    SettingAliases.KeySize(s),
                    SettingAliases.KeySpacing(s),
                    new SliderRow(Texts.Settings.RowSpacing, Texts.Settings.RowSpacingDescription,
                        SliderPart.Of(s.RowSpacing, v => SettingsLabels.Multiplier(v, 2), NumberEntry.Multiplier))
                    {
                        SearchWords = Texts.Settings.RowSpacingSearch
                    },
                    new MiniSlidersRow(Texts.Settings.KeyboardPosition, Texts.Settings.KeyboardPositionDescription, new[]
                    {
                        SliderPart.Of(s.OffsetX, SettingsLabels.Pixels, NumberEntry.Pixels),
                        SliderPart.Of(s.OffsetY, SettingsLabels.Pixels, NumberEntry.Pixels)
                    })
                    {
                        SearchWords = Texts.Settings.KeyboardPositionSearch
                    },
                    new SliderRow(Texts.Settings.KeyboardHalvesGap, Texts.Settings.KeyboardHalvesGapDescription,
                        SliderPart.Of(s.Split, SettingsLabels.Pixels, NumberEntry.Pixels))
                    {
                        SearchWords = Texts.Settings.KeyboardHalvesGapSearch
                    },
                    SettingAliases.LabelSize(s),
                    SettingAliases.UnpressedKeyOpacity(s)
                }, SettingModeScope.Typing),
                new SettingsSection(SettingsSectionId.DuringPlay, Texts.Settings.SectionDuringPlay, Texts.Settings.SectionDuringPlayDescription, new CatalogEntry[]
                {
                    new ToggleRow(Texts.Settings.PauseWithoutHolding, Texts.Settings.PauseWithoutHoldingDescription, s.InstantPause)
                    {
                        SearchWords = Texts.Settings.PauseWithoutHoldingSearch
                    },
                    // The reason for the dimming shows only while the row is dimmed.
                    new SliderRow(Texts.Settings.PauseHoldTime, Texts.Settings.PauseHoldTimeDescription,
                        SliderPart.Of(s.PauseHoldMs, SettingsLabels.Seconds, NumberEntry.Seconds),
                        () => !s.InstantPause.Value,
                        () => s.InstantPause.Value ? Texts.Settings.PauseHoldTimeUnavailable() : Texts.Settings.PauseHoldTimeDescription())
                    {
                        SearchWords = Texts.Settings.PauseHoldTimeSearch
                    },
                    new SliderRow(Texts.Settings.RetryHoldTime, Texts.Settings.RetryHoldTimeDescription,
                        SliderPart.Of(s.RetryHoldMs, SettingsLabels.Seconds, NumberEntry.Seconds))
                    {
                        SearchWords = Texts.Settings.RetryHoldTimeSearch
                    },
                    Heading(Texts.Settings.GroupIncomingNotes, SettingModeScope.Typing),
                    new SliderRow(Texts.Settings.NoteLeadTime, Texts.Settings.NoteLeadTimeDescription,
                        SliderPart.Of(s.ApproachTimeMs, SettingsLabels.Milliseconds, NumberEntry.Milliseconds))
                    {
                        Scope = SettingModeScope.Typing,
                        SearchWords = Texts.Settings.NoteLeadTimeSearch
                    },
                    new ToggleRow(Texts.Settings.BackwardTimingRing, Texts.Settings.BackwardTimingRingDescription, s.ReverseApproachCircles)
                    {
                        Scope = SettingModeScope.Typing,
                        SearchWords = Texts.Settings.BackwardTimingRingSearch
                    },
                    new ToggleRow(Texts.Settings.BackwardHoldRings, Texts.Settings.BackwardHoldRingsDescription, s.MixedApproach)
                    {
                        Scope = SettingModeScope.Typing,
                        SearchWords = Texts.Settings.BackwardHoldRingsSearch
                    },
                    new ToggleRow(Texts.Settings.BothTimingRings, Texts.Settings.BothTimingRingsDescription, s.CombinedApproach)
                    {
                        Scope = SettingModeScope.Typing,
                        SearchWords = Texts.Settings.BothTimingRingsSearch
                    },
                    new SliderRow(Texts.Settings.RingStartingSize, Texts.Settings.RingStartingSizeDescription,
                        SliderPart.Of(s.ApproachStartScale, v => SettingsLabels.Multiplier(v, 1), NumberEntry.Multiplier))
                    {
                        Scope = SettingModeScope.Typing,
                        SearchWords = Texts.Settings.RingStartingSizeSearch
                    },
                    DropdownRow.ForEnum(Texts.Settings.RingCurve, Texts.Settings.RingCurveDescription, s.ApproachEasing, SettingsLabels.Easing,
                        Texts.Settings.RingCurveSearch, SettingModeScope.Typing),
                    Heading(Texts.Settings.GroupNotes, SettingModeScope.Typing),
                    new SliderRow(Texts.Settings.NoteAppearTime, Texts.Settings.NoteAppearTimeDescription,
                        SliderPart.Of(s.NoteFadeInMs, SettingsLabels.Milliseconds, NumberEntry.Milliseconds))
                    {
                        Scope = SettingModeScope.Typing,
                        SearchWords = Texts.Settings.NoteAppearTimeSearch
                    },
                    new SliderRow(Texts.Settings.NoteVanishTime, Texts.Settings.NoteVanishTimeDescription,
                        SliderPart.Of(s.NoteFadeOutMs, SettingsLabels.Milliseconds, NumberEntry.Milliseconds))
                    {
                        Scope = SettingModeScope.Typing,
                        SearchWords = Texts.Settings.NoteVanishTimeSearch
                    },
                    new ToggleRow(Texts.Settings.RingVanishingEarly, Texts.Settings.RingVanishingEarlyDescription, s.HiddenApproach)
                    {
                        Scope = SettingModeScope.Typing,
                        SearchWords = Texts.Settings.RingVanishingEarlySearch
                    },
                    new SliderRow(Texts.Settings.RingVanishPoint, Texts.Settings.RingVanishPointDescription,
                        SliderPart.Of(s.HiddenFadePoint, v => SettingsLabels.Percent(v * 100.0), NumberEntry.FractionPercent), () => s.HiddenApproach.Value)
                    {
                        Scope = SettingModeScope.Typing,
                        SearchWords = Texts.Settings.RingVanishPointSearch
                    },
                    Heading(Texts.Settings.GroupHitResponse),
                    new ToggleRow(Texts.Settings.KeyPressMotion, Texts.Settings.KeyPressMotionDescription, s.KeyPressAnimation)
                    {
                        Scope = SettingModeScope.Typing,
                        SearchWords = Texts.Settings.KeyPressMotionSearch
                    },
                    Scoped(SettingAliases.KeyPressGlow(s), SettingModeScope.Typing),
                    Scoped(SettingAliases.HitGlow(s), SettingModeScope.Typing),
                    Scoped(SettingAliases.Particles(s), SettingModeScope.Typing),
                    DropdownRow.ForEnum(Texts.Settings.JudgmentPosition, Texts.Settings.JudgmentPositionDescription, s.JudgmentPosition,
                        SettingsLabels.JudgmentPosition, Texts.Settings.JudgmentPositionSearch),
                    new SliderRow(Texts.Settings.JudgmentSize, Texts.Settings.JudgmentSizeDescription,
                        SliderPart.Of(s.JudgmentSize, SettingsLabels.Percent, NumberEntry.Percent))
                    {
                        SearchWords = Texts.Settings.JudgmentSizeSearch
                    },
                    new MiniSlidersRow(Texts.Settings.JudgmentNudge, Texts.Settings.JudgmentNudgeDescription, new[]
                    {
                        SliderPart.Of(s.JudgmentOffsetX, SettingsLabels.Pixels, NumberEntry.Pixels),
                        SliderPart.Of(s.JudgmentOffsetY, SettingsLabels.Pixels, NumberEntry.Pixels)
                    },
                    () => s.JudgmentPosition.Value == JudgmentPosition.TopOfPlayfield,
                    () => s.JudgmentPosition.Value == JudgmentPosition.TopOfPlayfield
                        ? Texts.Settings.JudgmentNudgeDescription()
                        : Texts.Settings.JudgmentNudgeUnavailable())
                    {
                        SearchWords = Texts.Settings.JudgmentNudgeSearch
                    },
                    new ToggleRow(Texts.Settings.BestJudgmentsOff, Texts.Settings.BestJudgmentsOffDescription, s.HidePerfectJudgments)
                    {
                        SearchWords = Texts.Settings.BestJudgmentsOffSearch
                    },
                    new ToggleRow(Texts.Settings.TopJudgmentShown, Texts.Settings.TopJudgmentShownDescription, s.ShowMarvelousJudgments,
                        () => !s.HidePerfectJudgments.Value,
                        () => s.HidePerfectJudgments.Value ? Texts.Settings.TopJudgmentShownUnavailable() : Texts.Settings.TopJudgmentShownDescription())
                    {
                        SearchWords = Texts.Settings.TopJudgmentShownSearch
                    },
                    Heading(Texts.Settings.GroupTypingParts, SettingModeScope.Typing),
                    new SliderRow(Texts.Settings.TypingFadeTime, Texts.Settings.TypingFadeTimeDescription,
                        SliderPart.Of(s.TypingFadeMs, SettingsLabels.MillisecondsOrOff, NumberEntry.Milliseconds, fieldFormat: SettingsLabels.Milliseconds))
                    {
                        Scope = SettingModeScope.Typing,
                        SearchWords = Texts.Settings.TypingFadeTimeSearch
                    },
                    new ToggleRow(Texts.Settings.CapsLockWarning, Texts.Settings.CapsLockWarningDescription, s.ShowCapsLockIndicator)
                    {
                        Scope = SettingModeScope.Typing,
                        SearchWords = Texts.Settings.CapsLockWarningSearch
                    },
                    new KeyBindingRow(Texts.Settings.FreeTypingKey, Texts.Settings.FreeTypingKeyDescription, s.FreeTypingKey)
                    {
                        Scope = SettingModeScope.Typing,
                        SearchWords = Texts.Settings.FreeTypingKeySearch
                    },
                    // Only RhythmTyper plays load a storyboard.
                    Heading(Texts.Settings.GroupStoryboards, SettingModeScope.Typing),
                    new ToggleRow(Texts.Settings.StoryboardEffects, Texts.Settings.StoryboardEffectsDescription, s.StoryboardVisuals)
                    {
                        Scope = SettingModeScope.Typing,
                        SearchWords = Texts.Settings.StoryboardEffectsSearch
                    }
                }.Concat(ReplayAndProfileRows(env)).ToArray()),
                new SettingsSection(SettingsSectionId.NoteColours, Texts.Settings.SectionNoteColours, Texts.Settings.SectionNoteColoursDescription, new CatalogEntry[]
                {
                    new ToggleRow(Texts.Settings.BeatColouring, Texts.Settings.BeatColouringDescription, s.SnapColoringEnabled)
                    {
                        SearchWords = Texts.Settings.BeatColouringSearch
                    },
                    DropdownRow.ForEnum(Texts.Settings.BeatRounding, Texts.Settings.BeatRoundingDescription, s.SnapMode, SettingsLabels.SnapMode,
                        Texts.Settings.BeatRoundingSearch),
                    new ToggleRow(Texts.Settings.HoldBeatColouring, Texts.Settings.HoldBeatColouringDescription, s.HoldSnapColoring)
                    {
                        SearchWords = Texts.Settings.HoldBeatColouringSearch
                    },
                    new ToggleSwatchRow(Texts.Settings.TogetherNoteColour, Texts.Settings.TogetherNoteColourDescription, s.SimultaneousNotes, s.SimultaneousNoteColour)
                    {
                        SearchWords = Texts.Settings.TogetherNoteColourSearch
                    },
                    SettingAliases.IgnoreHolds(s)
                }, SettingModeScope.Typing),
                new SettingsSection(SettingsSectionId.Sound, Texts.Settings.SectionSound, Texts.Settings.SectionSoundDescription, new CatalogEntry[]
                {
                    new SliderRow(Texts.Settings.OverallVolume, Texts.Settings.OverallVolumeDescription,
                        SliderPart.Of(audio.MasterVolume, SettingsLabels.Volume, NumberEntry.Percent))
                    {
                        SearchWords = Texts.Settings.OverallVolumeSearch
                    },
                    new SliderRow(Texts.Settings.MusicVolume, Texts.Settings.MusicVolumeDescription,
                        SliderPart.Of(audio.MusicVolume, SettingsLabels.Volume, NumberEntry.Percent))
                    {
                        SearchWords = Texts.Settings.MusicVolumeSearch
                    },
                    new SliderRow(Texts.Settings.HitSoundVolume, Texts.Settings.HitSoundVolumeDescription,
                        SliderPart.Of(audio.HitsoundVolume, SettingsLabels.Volume, NumberEntry.Percent))
                    {
                        SearchWords = Texts.Settings.HitSoundVolumeSearch
                    },
                    new SliderRow(Texts.Settings.MenuClickVolume, Texts.Settings.MenuClickVolumeDescription,
                        SliderPart.Of(audio.ButtonVolume, SettingsLabels.Volume, NumberEntry.Percent))
                    {
                        SearchWords = Texts.Settings.MenuClickVolumeSearch
                    },
                    new ToggleRow(Texts.Settings.KeepPitch, Texts.Settings.KeepPitchDescription, audio.PreservePitch)
                    {
                        SearchWords = Texts.Settings.KeepPitchSearch
                    }
                }),
                new SettingsSection(SettingsSectionId.Timing, Texts.Settings.SectionTiming, Texts.Settings.SectionTimingDescription, new CatalogEntry[]
                {
                    new SliderRow(Texts.Settings.MusicTimingShift, Texts.Settings.MusicTimingShiftDescription,
                        SliderPart.Of(s.AudioOffset, SettingsLabels.Milliseconds, NumberEntry.Milliseconds))
                    {
                        SearchWords = Texts.Settings.MusicTimingShiftSearch
                    },
                    new SliderRow(Texts.Settings.VisualTimingShift, Texts.Settings.VisualTimingShiftDescription,
                        SliderPart.Of(s.VisualOffset, SettingsLabels.Milliseconds, NumberEntry.Milliseconds))
                    {
                        SearchWords = Texts.Settings.VisualTimingShiftSearch
                    },
                    new SliderRow(Texts.Settings.ReleaseTimingShift, Texts.Settings.ReleaseTimingShiftDescription,
                        SliderPart.Of(s.ReleaseOffsetMs, SettingsLabels.Milliseconds, NumberEntry.Milliseconds))
                    {
                        SearchWords = Texts.Settings.ReleaseTimingShiftSearch
                    },
                    new SliderRow(Texts.Settings.StartWaitTime, Texts.Settings.StartWaitTimeDescription,
                        SliderPart.Of(s.InitialDelayMs, SettingsLabels.Seconds, NumberEntry.Seconds))
                    {
                        SearchWords = Texts.Settings.StartWaitTimeSearch
                    },
                    new SliderRow(Texts.Settings.RetryWaitTime, Texts.Settings.RetryWaitTimeDescription,
                        SliderPart.Of(s.RetryDelayMs, SettingsLabels.Seconds, NumberEntry.Seconds))
                    {
                        SearchWords = Texts.Settings.RetryWaitTimeSearch
                    },
                    // The typing mode's level; the lane modes are judged by the ruleset chosen in song select. Official mode takes its
                    // windows from the chart, so the row stays visible but cannot change anything; the reason shows only while it is
                    // dimmed.
                    new DropdownRow(Texts.Settings.JudgingStrictness, Texts.Settings.JudgingStrictnessDescription, () => SettingsLabels.RhythmJudgeOptions,
                        () => s.RhythmJudgeLevel.Value - Gameplay.Scoring.RhythmJudgeRules.MinLevel, i => s.RhythmJudgeLevel.Value = Gameplay.Scoring.RhythmJudgeRules.MinLevel + i,
                        enabled: () => !s.ShowOfficialRatings.Value,
                        describe: () => s.ShowOfficialRatings.Value
                            ? Texts.Settings.JudgingStrictnessUnavailable()
                            : Texts.Settings.JudgingStrictnessDescription())
                    {
                        Scope = SettingModeScope.Typing,
                        SearchWords = Texts.Settings.JudgingStrictnessSearch
                    }
                }.Concat(OdOverrideRows(env)).Concat(RulesetRows(env)).ToArray()),
                new SettingsSection(SettingsSectionId.Screen, Texts.Settings.SectionScreen, Texts.Settings.SectionScreenDescription, new CatalogEntry[]
                {
                    DropdownRow.ForEnum(Texts.Settings.WindowMode, Texts.Settings.WindowModeDescription, s.WindowMode, SettingsLabels.Window,
                        Texts.Settings.WindowModeSearch),
                    FrameLimitRow(env),
                    new ToggleRow(Texts.Settings.FrameCounter, Texts.Settings.FrameCounterDescription, s.ShowFps)
                    {
                        SearchWords = Texts.Settings.FrameCounterSearch
                    }
                }),
                new SettingsSection(SettingsSectionId.DifficultyNumbers, Texts.Settings.SectionDifficultyNumbers, Texts.Settings.SectionDifficultyNumbersDescription, new CatalogEntry[]
                {
                    // Lane charts have one difficulty rating and are judged by the ruleset chosen in song select.
                    new ToggleRow(Texts.Settings.RhythmTyperNumbers, Texts.Settings.RhythmTyperNumbersDescription, s.ShowOfficialRatings)
                    {
                        Scope = SettingModeScope.Typing,
                        SearchWords = Texts.Settings.RhythmTyperNumbersSearch
                    }
                }),
                new SettingsSection(SettingsSectionId.BringOver, Texts.Settings.SectionBringOver, Texts.Settings.SectionBringOverDescription, new CatalogEntry[]
                {
                    new ActionRow(Texts.Settings.OtherGameFile, Texts.Settings.OtherGameFileDescription, Texts.Settings.ChooseSettingsFile, env.ImportSettings,
                        () => env.CanPickFiles() ? Texts.Settings.OtherGameFileDescription() : DropHint)
                    {
                        ShortText = Texts.Settings.ChooseFile,
                        SearchWords = Texts.Settings.OtherGameFileSearch
                    }
                }.Concat(ExternalFolderRows(env)).ToArray())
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
        /// again only when the screen's refresh rate, the choice or the words in use change, not in every frame.
        /// </summary>
        private static DropdownRow FrameLimitRow(SettingsEnvironment env)
        {
            var limit = env.Skins.FrameLimit;
            var values = Enum.GetValues<FrameLimit>();
            double Refresh() => DrawPacing.RefreshOrFallback(env.ScreenRefreshHz?.Invoke() ?? 0.0);

            // Each cache is one reference, because the update and the draw thread both read the row.
            Tuple<double, TextSet, IReadOnlyList<string>>? options = null;
            IReadOnlyList<string> Options()
            {
                double hz = Refresh();
                var texts = TextStore.Current;
                var built = options;
                if (built == null || built.Item1 != hz || !ReferenceEquals(built.Item2, texts))
                    options = built = Tuple.Create(hz, texts, SettingsLabels.EnumOptions<FrameLimit>(value => SettingsLabels.FrameLimit(value, hz)));
                return built.Item3;
            }

            Tuple<double, FrameLimit, TextSet, string>? description = null;
            string Describe()
            {
                double hz = Refresh();
                var chosen = limit.Value;
                var texts = TextStore.Current;
                var built = description;
                if (built == null || built.Item1 != hz || built.Item2 != chosen || !ReferenceEquals(built.Item3, texts))
                    description = built = Tuple.Create(hz, chosen, texts, SettingsLabels.FrameLimitDescription(chosen, hz));
                return built.Item4;
            }

            // The description is always the one of the choice, which Describe gives.
            return new DropdownRow(Texts.Settings.FrameLimit, () => "", Options, () => Array.IndexOf(values, limit.Value), i => limit.Value = values[i], describe: Describe)
            {
                SearchWords = Texts.Settings.FrameLimitSearch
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
