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

        public static IEnumerable<PreviewScene> All(UiSkin shipped, UiImageCache images, AudioManager audio, string storageRoot)
        {
            var black = new RgbaFloat(0f, 0f, 0f, 1f);
            var charts = UiCapture.BuildVsrgSampleCharts();
            string skinsDirectory = Path.Combine(storageRoot, "Skins");
            var panelRect = SettingsSidebar.PanelRect;

            // Each scene has its own settings and surface, so what one sets up does not show in the next.
            PreviewScene Panel(string name, ThemeMode mode, Action<SettingsSidebar> arrange, MenuRailStyle rail = MenuRailStyle.IconsAndLabels,
                GameMode game = GameMode.Typing, bool headerList = false, uint width = UiCapture.Width, uint height = UiCapture.Height)
            {
                var theme = PreviewTheme.For(shipped, new UiPreferences { Mode = mode });
                return new PreviewScene($"settings-{name}", black, r =>
                {
                    var skins = new SkinManager(skinsDirectory);
                    skins.InterfaceMode.Value = mode;
                    skins.MenuRail.Value = rail;
                    var panel = new SettingsSidebar(Environment(skins, audio, shipped, () => game), () => { }, (_, _, _) => { });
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
                    var page = new SettingsScreen(Environment(skins, audio, shipped, () => GameMode.Typing), () => { }, (_, _, _) => { })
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
            var sections = new[]
            {
                "Appearance", SettingsCatalog.SkinSectionName, "Keyboard", "Gameplay", "Note coloring", "Audio", "Timing", "Display", "Ratings",
                SettingsCatalog.ImportSectionName, "Developer"
            };
            foreach (string section in sections)
                yield return Panel($"panel-light-{section.ToLowerInvariant().Replace(' ', '-')}", light, panel => panel.SelectSection(section));

            foreach (string section in new[] { "Appearance", "Gameplay", "Audio" })
                yield return Panel($"panel-dark-{section.ToLowerInvariant()}", dark, panel => panel.SelectSection(section));

            foreach (string section in new[] { "VSRG", "Keybinds" })
                yield return Panel($"panel-light-{section.ToLowerInvariant()}", light, panel => panel.SelectSection(section), game: GameMode.Vsrg);

            foreach (var mode in new[] { light, dark })
            {
                string m = mode.ToString().ToLowerInvariant();
                yield return Panel($"panel-{m}-search", mode, panel => panel.SetQuery("offset"));
                yield return Panel($"panel-{m}-dropdown", mode, panel =>
                {
                    panel.SelectSection("Gameplay");
                    panel.OpenDropdown("Approach easing", 4);
                });
                yield return Panel($"panel-{m}-focus", mode, panel =>
                {
                    panel.SelectSection("Gameplay");
                    // Far enough down that the list has to scroll to the focused row.
                    for (int i = 0; i < 20; i++) Keyboard(panel);
                });
                yield return Page($"page-{m}", mode, page => page.SelectSection("Appearance"));
                yield return Page($"page-{m}-search", mode, page => page.SetQuery("offset"));
            }

            yield return Page("page-light-import", light, page => page.ShowImportResult(ImportSummary.NotAnExport()));
            yield return Page("page-light-without-rail", light, page => page.SelectSection("Gameplay"), beside: false);

            yield return Panel("panel-light-icons-tooltip", light, panel =>
            {
                var entry = MenuRail.EntryRect(MenuRail.IndexOf(RailDestination.Import), MenuRailStyle.IconsOnly, SettingsSidebar.CanvasHeight);
                panel.PointerMoved(new Vector2(entry.X + entry.Width / 2f, entry.Y + entry.Height / 2f), 0);
            }, rail: MenuRailStyle.IconsOnly);
            // The button to the full page is the second from the panel's right edge, centred on the title line.
            yield return Panel("panel-light-expand-tooltip", light, panel =>
                panel.PointerMoved(new Vector2(panelRect.Right - 28f - 42f - 16f - 21f, panelRect.Y + 37f), 0));
            yield return Panel("panel-light-header-list", light, _ => { }, headerList: true);
            yield return Panel("panel-light-window-1280x720", light, _ => { }, width: 1280, height: 720);
            yield return Panel("panel-light-window-4x3", light, _ => { }, rail: MenuRailStyle.IconsOnly, width: 1440, height: 1080);
            yield return Panel("panel-dark-window-21x9", dark, panel => panel.SelectSection("Audio"), width: 2560, height: 1080);
        }
    }
}
