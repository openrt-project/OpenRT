using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Gameplay.Mods;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Library.OsuLazer;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.UI.Preview
{
    /// <summary>The settings panel over song select and the full settings page, as the game draws them, for captures.</summary>
    public static class SettingsScenes
    {
        /// <summary>
        /// The settings both surfaces list in the scenes: every section the game can show, over <paramref name="skins"/> and
        /// <paramref name="audio"/>, with the accent colors of <paramref name="shipped"/>. Buttons do nothing.
        /// </summary>
        public static SettingsEnvironment Environment(SkinManager skins, AudioManager audio, UiSkin shipped, Func<GameMode> mode) =>
            new(skins, audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { },
                Mods: new ModManager(), AccentSkin: () => shipped, Vsrg: new VsrgSettings(),
                ActiveMode: mode, ActiveKeymode: () => mode() == GameMode.Vsrg ? KeymodeKey.Vsrg(4) : KeymodeKey.Typing,
                OpenRulesets: () => { });

        /// <summary>
        /// How the osu!lazer library can be, each with the word that names its picture's file: what its row says and whether it is
        /// a switch or a button follow from it.
        /// </summary>
        internal static IEnumerable<(string File, LazerStatus Library, bool CanPickFiles)> OsuLazerStates()
        {
            const string Folder = "/songs/osu";
            const int Songs = 1234;
            var on = new LazerChoice(true, null, Folder);
            var found = new LazerLocation(LazerPresence.Found, Folder);
            var none = new LazerLocation(LazerPresence.None, null);
            yield return ("off", new LazerStatus(LazerChoice.None, found, Songs, null), true);
            yield return ("on", new LazerStatus(on, found, Songs, null), true);
            yield return ("missing", new LazerStatus(LazerChoice.None, none, null, null), true);
            yield return ("no-picker", new LazerStatus(LazerChoice.None, none, null, null), false);
            yield return ("away", new LazerStatus(on, new LazerLocation(LazerPresence.Away, Folder), null, null), true);
            yield return ("other-version", new LazerStatus(on, found, Songs, LazerOutcome.OtherLayout), true);
            yield return ("damaged", new LazerStatus(on, found, Songs, LazerOutcome.Unreadable), true);
        }

        /// <summary><paramref name="environment"/> with the rows of the song folders, the osu!lazer library among them.</summary>
        internal static SettingsEnvironment WithOsuLazer(SettingsEnvironment environment, LazerStatus library, bool canPickFiles) => environment with
        {
            CanPickFiles = () => canPickFiles,
            AddExternalFolder = () => { },
            OsuLazer = () => library,
            SwitchOsuLazer = () => { },
            ChooseOsuLazerFolder = () => { }
        };

        public static IEnumerable<PreviewScene> All(UiSkin shipped, UiImageCache images, AudioManager audio, string storageRoot)
        {
            var black = new RgbaFloat(0f, 0f, 0f, 1f);
            var charts = UiCapture.BuildVsrgSampleCharts();
            string skinsDirectory = Path.Combine(storageRoot, "Skins");
            var panelRect = SettingsSidebar.PanelRect;

            // Each scene has its own settings and surface, so what one sets up does not show in the next.
            PreviewScene Panel(string name, ThemeMode mode, Action<SettingsSidebar> arrange, MenuRailStyle rail = MenuRailStyle.IconsAndLabels,
                GameMode game = GameMode.Typing, bool headerList = false, uint width = UiCapture.Width, uint height = UiCapture.Height,
                Func<SettingsEnvironment, SettingsEnvironment>? with = null)
            {
                var theme = PreviewTheme.For(shipped, new UiPreferences { Mode = mode });
                return new PreviewScene($"settings-{name}", black, r =>
                {
                    var skins = new SkinManager(skinsDirectory);
                    skins.InterfaceMode.Value = mode;
                    skins.MenuRail.Value = rail;
                    var environment = Environment(skins, audio, shipped, () => game);
                    var panel = new SettingsSidebar(with?.Invoke(environment) ?? environment, () => { }, (_, _) => { });
                    arrange(panel);
                    var modes = headerList ? MenuRailScenes.TwelveModes : MenuRailScenes.FourModes;
                    var view = MenuRailScenes.Build(charts, modes, game == GameMode.Vsrg ? 1 : 0, rail) with
                    {
                        RailActive = RailDestination.Settings,
                        ModeMenuOpen = headerList
                    };
                    r.SetVirtualViewport(SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight);
                    PreviewScreens.SongSelect(r, theme, view, null, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight,
                        beforePopups: () => panel.Draw(r, theme, images, view.Theme));
                })
                { Width = width, Height = height };
            }

            PreviewScene Page(string name, ThemeMode mode, Action<SettingsScreen> arrange, bool beside = true)
            {
                var theme = PreviewTheme.For(shipped, new UiPreferences { Mode = mode });
                return new PreviewScene($"settings-{name}", black, r =>
                {
                    var skins = new SkinManager(skinsDirectory);
                    skins.InterfaceMode.Value = mode;
                    var page = new SettingsScreen(Environment(skins, audio, shipped, () => GameMode.Typing), () => { }, (_, _) => { })
                    {
                        BesideSongSelect = beside
                    };
                    arrange(page);
                    page.Draw(r, theme, images, charts[0]);
                });
            }

            void Keyboard(SettingsSidebar panel)
            {
                panel.Visibility.NoteKey(Key.Down);
                panel.HandleKey(Key.Down, ModifierKeys.None);
            }

            var light = ThemeMode.Light;
            var dark = ThemeMode.Dark;
            // Each section with the word that names its picture's file, which the words of the game do not decide.
            (string File, Func<string> Name) appearance = ("appearance", Texts.Settings.SectionMenuLook);
            (string File, Func<string> Name) gameplay = ("gameplay", Texts.Settings.SectionDuringPlay);
            (string File, Func<string> Name) sound = ("audio", Texts.Settings.SectionSound);
            var sections = new (string File, Func<string> Name)[]
            {
                appearance, ("skin", Texts.Settings.SectionSkin), ("keyboard", Texts.Settings.SectionTypingKeyboard), gameplay,
                ("note-coloring", Texts.Settings.SectionNoteColours), sound, ("timing", Texts.Settings.SectionTiming),
                ("display", Texts.Settings.SectionScreen), ("ratings", Texts.Settings.SectionDifficultyNumbers),
                ("import", Texts.Settings.SectionBringOver)
            };
            foreach (var (file, name) in sections)
                yield return Panel($"panel-light-{file}", light, panel => panel.SelectSection(name()));

            foreach (var (file, name) in new[] { appearance, gameplay, sound })
                yield return Panel($"panel-dark-{file}", dark, panel => panel.SelectSection(name()));

            foreach (var (file, name) in new (string File, Func<string> Name)[] { ("vsrg", Texts.Settings.SectionLaneModes), ("keybinds", Texts.Settings.SectionLaneKeys) })
                yield return Panel($"panel-light-{file}", light, panel => panel.SelectSection(name()), game: GameMode.Vsrg);

            foreach (var mode in new[] { light, dark })
            {
                string m = mode.ToString().ToLowerInvariant();
                yield return Panel($"panel-{m}-search", mode, panel => panel.SetQuery(StandInWords.Say("offset")));
                yield return Panel($"panel-{m}-dropdown", mode, panel =>
                {
                    panel.SelectSection(Texts.Settings.SectionDuringPlay());
                    panel.OpenDropdown(Texts.Settings.RingCurve(), 4);
                });
                yield return Panel($"panel-{m}-focus", mode, panel =>
                {
                    panel.SelectSection(Texts.Settings.SectionDuringPlay());
                    // Far enough down that the list has to scroll to the focused row.
                    for (int i = 0; i < 20; i++) Keyboard(panel);
                });
                yield return Page($"page-{m}", mode, page => page.SelectSection(Texts.Settings.SectionMenuLook()));
                yield return Page($"page-{m}-search", mode, page => page.SetQuery(StandInWords.Say("offset")));
            }

            yield return Page("page-light-import", light, page => page.ShowImportResult(ImportSummary.NotAnExport()));
            yield return Page("page-light-without-rail", light, page => page.SelectSection(Texts.Settings.SectionDuringPlay()), beside: false);

            yield return Panel("panel-light-icons-tooltip", light, panel =>
            {
                var entry = MenuRail.EntryRect(MenuRail.IndexOf(RailDestination.Import), MenuRailStyle.IconsOnly, SettingsSidebar.CanvasHeight);
                panel.PointerMoved(new Vector2(entry.X + entry.Width / 2f, entry.Y + entry.Height / 2f), 0);
            }, rail: MenuRailStyle.IconsOnly);
            // The button to the full page is the second from the panel's right edge, centred on the title line.
            yield return Panel("panel-light-expand-tooltip", light, panel =>
                panel.PointerMoved(new Vector2(panelRect.Right - 28f - 42f - 16f - 21f, panelRect.Y + 37f), 0));
            foreach (var (file, library, canPickFiles) in OsuLazerStates())
            {
                yield return Panel($"panel-light-osu-lazer-{file}", light, panel => panel.SetQuery(Texts.Settings.OsuLazerLibrary()),
                    with: environment => WithOsuLazer(environment, library, canPickFiles));
            }
            yield return Panel("panel-light-osu-lazer-window-1280x720", light, panel => panel.SelectSection(Texts.Settings.SectionBringOver()), width: 1280, height: 720,
                with: environment => WithOsuLazer(environment, OsuLazerStates().Single(state => state.File == "away").Library, canPickFiles: true));
            yield return Panel("panel-light-header-list", light, _ => { }, headerList: true);
            yield return Panel("panel-light-window-1280x720", light, _ => { }, width: 1280, height: 720);
            yield return Panel("panel-light-window-4x3", light, _ => { }, rail: MenuRailStyle.IconsOnly, width: 1440, height: 1080);
            yield return Panel("panel-dark-window-21x9", dark, panel => panel.SelectSection(Texts.Settings.SectionSound()), width: 2560, height: 1080);
        }
    }
}
