using System;
using System.Collections.Generic;
using System.IO;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Mods;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.UI.Preview
{
    /// <summary>
    /// Each kind of screen drawn on the game's canvas, once in a window wider than the canvas and once in a taller one, over
    /// black: whatever a screen leaves of the margins shows. For captures and tests; the sample songs have no pictures.
    /// </summary>
    public static class WindowShapeScenes
    {
        private const float CanvasWidth = 1920f, CanvasHeight = 1080f;

        /// <summary>The window shapes: 21:9 and 4:3.</summary>
        public static IReadOnlyList<(string Name, uint Width, uint Height)> Shapes { get; } = new[] { ("wide", 2560u, 1080u), ("tall", 1440u, 1080u) };

        /// <summary>The scenes, named <c>shape-&lt;screen&gt;-&lt;shape&gt;</c>.</summary>
        public static IEnumerable<PreviewScene> All(UiSkin shipped, AudioManager audio, string storageRoot)
        {
            var black = new RgbaFloat(0f, 0f, 0f, 1f);
            var theme = PreviewTheme.For(shipped, new UiPreferences { Mode = ThemeMode.Light });
            var charts = UiCapture.BuildVsrgSampleCharts();
            var chart = charts[0];
            string skinsDirectory = Path.Combine(storageRoot, "Skins");
            var library = MenuRailScenes.Build(charts, MenuRailScenes.FourModes);

            void SongSelect(VeldridRenderer r, SongSelectView view, Action? beforePopups = null)
            {
                r.SetVirtualViewport(CanvasWidth, CanvasHeight);
                PreviewScreens.SongSelect(r, theme, view, null, CanvasWidth, CanvasHeight, beforePopups: beforePopups);
            }

            // The textures a screen asks for belong to the renderer of its window, so each drawing has its own cache.
            void WithImages(VeldridRenderer r, Action<UiImageCache> draw)
            {
                using var images = new UiImageCache(r.TextureManager);
                draw(images);
            }

            var screens = new (string Name, Action<VeldridRenderer> Draw)[]
            {
                ("song-select", r => SongSelect(r, library)),
                ("song-select-empty", r => SongSelect(r, MenuRailScenes.NoSong(charts))),
                ("settings-panel", r => WithImages(r, images =>
                {
                    var skins = new SkinManager(skinsDirectory);
                    var panel = new SettingsSidebar(SettingsScenes.Environment(skins, audio, shipped, () => GameMode.Typing), () => { }, (_, _, _) => { });
                    SongSelect(r, library with { RailActive = RailDestination.Settings }, () => panel.Draw(r, theme, images, chart));
                })),
                ("settings-page", r => WithImages(r, images =>
                {
                    var skins = new SkinManager(skinsDirectory);
                    var page = new SettingsScreen(SettingsScenes.Environment(skins, audio, shipped, () => GameMode.Typing), () => { }, (_, _, _) => { })
                    {
                        BesideSongSelect = true
                    };
                    page.Draw(r, theme, images, chart);
                })),
                ("rulesets", r => WithImages(r, images => UiCapture.DrawRulesetManagerPreview(r, theme, images, chart, storageRoot))),
                ("ruleset-editor", r => WithImages(r, images => UiCapture.DrawRulesetEditorPreview(r, theme, images, chart, storageRoot, RulesetEditorSpoke.TimingWindows))),
                ("ruleset-compare", r => WithImages(r, images => UiCapture.DrawRulesetComparePreview(r, theme, images, chart, storageRoot))),
                ("skin-editor", r => WithImages(r, images =>
                {
                    var skins = new SkinManager(skinsDirectory);
                    using var editor = new SkinEditorScreen(new SkinEditorEnvironment(skins, Path.Combine(storageRoot, "Exports"), () => false, (_, _) => { }), () => { });
                    editor.Open();
                    editor.Draw(r, theme, images, chart);
                })),
                ("mods", r => WithImages(r, images =>
                {
                    SongSelect(r, library);
                    var mods = new ModSelectScreen(new ModManager());
                    mods.Open();
                    mods.Draw(r, theme, images, chart);
                })),
                ("profile", r =>
                {
                    SongSelect(r, library with { RailActive = RailDestination.Profile });
                    var scene = UiCapture.BuildSampleProfileOverlayScene(KeymodeKey.Vsrg(4));
                    ProfileOverlayView.Draw(new UiPainter(r, theme(chart)), scene, CanvasWidth, CanvasHeight, new ProfileOverlayHits(), MenuRail.Width);
                }),
                ("music", r =>
                {
                    r.SetVirtualViewport(MusicView.Width, MusicView.Height);
                    new MusicView().Draw(new UiPainter(r, theme(chart)), MusicScenes.Playing(), MusicScenes.PositionMs, null, null);
                }),
                ("results", r =>
                {
                    r.SetVirtualViewport(CanvasWidth, CanvasHeight);
                    PreviewScreens.Results(r, theme, chart, PreviewSamples.Result(), null, CanvasWidth, CanvasHeight);
                }),
                ("pause", r =>
                {
                    // A flat colour stands for the play, which fills the window by itself.
                    r.DrawQuad(Quad.FromRectangle(0, 0, r.ViewportWidth, r.ViewportHeight), Colour4.FromHex("#9AA6C8"));
                    r.SetVirtualViewport(PauseMenu.CanvasWidth, PauseMenu.CanvasHeight);
                    new PauseMenu().PaintOver(new UiPainter(r, theme(chart)), ringVisible: true);
                })
            };

            foreach (var (name, draw) in screens)
            {
                foreach (var (shape, width, height) in Shapes)
                    yield return new PreviewScene($"shape-{name}-{shape}", black, draw) { Width = width, Height = height };
            }
        }
    }
}
