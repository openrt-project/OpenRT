using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Gameplay.Typing;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.Snapshots;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.UI.Preview
{
    /// <summary>A screen drawn for a preview capture, with the colour the frame is cleared to.</summary>
    public record PreviewScene(string Name, RgbaFloat Clear, Action<VeldridRenderer> Draw)
    {
        /// <summary>The size of the window the scene is drawn in.</summary>
        public uint Width { get; init; } = UiCapture.Width;

        public uint Height { get; init; } = UiCapture.Height;
    }

    /// <summary>
    /// Draws preview scenes with the game's own renderer into an offscreen target, without a window or
    /// sound, and saves each as a PNG (<c>OpenRT --capture-ui &lt;output folder&gt; [name filter]</c>).
    /// </summary>
    public static class UiCapture
    {
        public const uint Width = 1920;
        public const uint Height = 1080;

        public static int Run(string outputDirectory, string? nameFilter)
        {
            Directory.CreateDirectory(outputDirectory);
            RedirectLibdl();

            GraphicsDevice device;
            try
            {
                device = GraphicsDevice.CreateVulkan(new GraphicsDeviceOptions
                {
                    PreferStandardClipSpaceYDirection = true,
                    PreferDepthRangeZeroToOne = true
                });
            }
            catch (VeldridException ex)
            {
                Console.WriteLine($"[ERROR] ERR_CAPTURE_DEVICE_UNAVAILABLE: no headless Vulkan device: {ex.Message}");
                return 69;
            }

            using (device)
            {
                var storage = SnapshotDataFolder.ForRun(
                    UserStorage.Resolve(AppContext.BaseDirectory, Console.WriteLine),
                    AppContext.BaseDirectory,
                    Console.WriteLine);
                try
                {
                    using (var target = new OffscreenTarget(device, Width, Height))
                    using (var renderer = new VeldridRenderer(device, Width, Height, target.Framebuffer.OutputDescription))
                    using (var images = new UiImageCache(renderer.TextureManager))
                    // The settings scenes list the volume settings, which belong to an audio manager; its device plays nothing.
                    using (var audio = new AudioManager(AudioManager.NoSoundDevice))
                    {
                        var data = PreviewData.Load(images, storage.Root);
                        Console.WriteLine($"[INFO] {(data.IsLibrary ? "library" : "sample")} charts: {data.Charts.Count}");
                        var scenes = Scenes(data, images, audio, storage.Root).Where(s => nameFilter == null || s.Name.Contains(nameFilter, StringComparison.OrdinalIgnoreCase)).ToList();
                        foreach (var scene in scenes)
                        {
                            string path = Path.Combine(outputDirectory, scene.Name + ".png");
                            if (scene.Width == Width && scene.Height == Height)
                            {
                                Capture(scene, renderer, target, path);
                                continue;
                            }
                            using var sized = new OffscreenTarget(device, scene.Width, scene.Height);
                            using var windowed = new VeldridRenderer(device, scene.Width, scene.Height, sized.Framebuffer.OutputDescription);
                            using var windowImages = new UiImageCache(windowed.TextureManager);
                            Capture(scene, windowed, sized, path);
                        }
                        Console.WriteLine($"[SUCCESS] {scenes.Count} scene(s) captured");
                    }
                    return 0;
                }
                finally
                {
                    SnapshotDataFolder.TryDelete(storage);
                }
            }
        }

        private static void Capture(PreviewScene scene, VeldridRenderer renderer, OffscreenTarget target, string path)
        {
            renderer.Begin(target.Framebuffer, scene.Clear);
            scene.Draw(renderer);
            renderer.End(present: false);
            target.SavePng(path);
            Console.WriteLine($"[INFO] {path}");
        }

        private static int libdlRedirected;

        /// <summary>
        /// The Vulkan binding loads "libdl", which glibc 2.34 and later no longer ship as an unversioned
        /// library (libdl was merged into libc; only libdl.so.2 remains). Point it at the versioned name.
        /// </summary>
        public static void EnsureVulkanLoader() => RedirectLibdl();

        private static void RedirectLibdl()
        {
            if (!OperatingSystem.IsLinux()) return;
            if (System.Threading.Interlocked.Exchange(ref libdlRedirected, 1) != 0) return;
            try
            {
                System.Runtime.InteropServices.NativeLibrary.SetDllImportResolver(typeof(Vulkan.VulkanNative).Assembly, (name, _, _) =>
                    name == "libdl" && System.Runtime.InteropServices.NativeLibrary.TryLoad("libdl.so.2", out var handle) ? handle : IntPtr.Zero);
            }
            catch (InvalidOperationException)
            {
            }
        }

        internal static IEnumerable<PreviewScene> Scenes(PreviewData data, UiImageCache images, AudioManager audio, string storageRoot)
        {
            // The first difficulty of the first three sets, so captures show different songs.
            var firsts = data.Charts.Select((chart, index) => (chart, index))
                .GroupBy(x => (x.chart.Title, x.chart.Artist)).Select(g => g.First().index).ToList();
            int first = firsts.ElementAtOrDefault(0);
            int second = firsts.Count > 1 ? firsts[1] : first;
            int third = firsts.Count > 2 ? firsts[2] : second;

            var black = new RgbaFloat(0f, 0f, 0f, 1f);
            var skins = UiSkinLoader.LoadAll(UiSkinLoader.DefaultDirectory);

            // The shipped skin in both modes, with each accent source.
            var shipped = skins[UiSkinLoader.DefaultName];
            foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark })
            {
                string m = $"default-{mode.ToString().ToLowerInvariant()}";
                var preset = PreviewTheme.For(shipped, new UiPreferences { Mode = mode, Accent = AccentSource.Preset, Preset = "orange" });
                var song = PreviewTheme.For(shipped, new UiPreferences { Mode = mode, Accent = AccentSource.Song });
                foreach (var state in Enum.GetValues<LibraryState>())
                {
                    var captured = state;
                    yield return new PreviewScene($"{m}-songselect-{captured.ToString().ToLowerInvariant()}", black,
                        r => PreviewScreens.SongSelect(r, preset, PreviewSamples.SongSelect(data, captured, first), images, Width, Height));
                }
                foreach (var (label, index) in new[] { ("a", first), ("b", second), ("c", third) })
                    yield return new PreviewScene($"{m}-songselect-song-accent-{label}", black, r => PreviewScreens.SongSelect(r, song, PreviewSamples.SongSelect(data, LibraryState.Loaded, index), images, Width, Height));
                yield return new PreviewScene($"{m}-results", black, r => PreviewScreens.Results(r, preset, data.Charts[first], PreviewSamples.Result(), images, Width, Height));
                yield return new PreviewScene($"{m}-results-song-accent", black, r => PreviewScreens.Results(r, song, data.Charts[third], PreviewSamples.Result(), images, Width, Height));
                yield return new PreviewScene($"{m}-hud", black, r => PreviewScreens.Hud(r, song, data, images, first, Width, Height));
                foreach (var source in Enum.GetValues<AccentSource>())
                {
                    var preferences = new UiPreferences { Mode = mode, Accent = source, Preset = "orange", Custom = Colour4.FromHex("#3D7BFF") };
                    yield return new PreviewScene($"{m}-appearance-{source.ToString().ToLowerInvariant()}", black,
                        r => PreviewAppearance.Draw(r, shipped, preferences, data, images, second, Width, Height));
                }
            }

            // Local experiment skins, for comparison.
            foreach (var (name, skin) in skins)
            {
                if (name == UiSkinLoader.DefaultName) continue;
                var theme = PreviewTheme.For(skin, null);
                yield return new PreviewScene($"{name}-songselect-loaded", black, r => PreviewScreens.SongSelect(r, theme, PreviewSamples.SongSelect(data, LibraryState.Loaded, first), images, Width, Height));
                yield return new PreviewScene($"{name}-results", black, r => PreviewScreens.Results(r, theme, data.Charts[first], PreviewSamples.Result(), images, Width, Height));
                yield return new PreviewScene($"{name}-hud", black, r => PreviewScreens.Hud(r, theme, data, images, first, Width, Height));
            }

            foreach (var scene in VsrgScenes(storageRoot))
                yield return scene;

            foreach (var scene in Stage3UiScenes(shipped, images, storageRoot))
                yield return scene;

            foreach (var scene in MenuRailCaptures(shipped))
                yield return scene;

            foreach (var scene in SettingsScenes.All(shipped, images, audio, storageRoot))
                yield return scene;
            foreach (var scene in MusicCaptures(shipped, data.Charts[first], images))
                yield return scene;
            foreach (var scene in GetMapsCaptures(shipped, data.Charts[first]))
                yield return scene;

            foreach (var scene in WindowShapeScenes.All(shipped, audio, storageRoot))
                yield return scene;
        }

        private static IEnumerable<PreviewScene> ProfileCaptures(UiSkin shipped, PreviewChart backdrop, UiImageCache images)
        {
            var black = new RgbaFloat(0f, 0f, 0f, 1f);

            PreviewScene Scene(string name, ThemeMode mode, ProfileScene scene, uint width = Width, uint height = Height)
            {
                var theme = PreviewTheme.For(shipped, new UiPreferences { Mode = mode });
                // A scene drawn in another window size has its own renderer, whose textures this cache does not hold.
                bool sameWindow = width == Width && height == Height;
                return new PreviewScene(name, black, renderer =>
                {
                    renderer.SetVirtualViewport(ProfileView.Width, ProfileView.Height);
                    var painter = new UiPainter(renderer, theme(backdrop), sameWindow ? images : null);
                    new ProfileView().Draw(painter, scene, sameWindow ? backdrop.BackgroundPath : null);
                    renderer.ResetViewport();
                })
                { Width = width, Height = height };
            }

            foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark })
            {
                string m = $"profile-{mode.ToString().ToLowerInvariant()}";
                foreach (var (state, scene) in ProfileScenes.All())
                    yield return Scene($"{m}-{state}", mode, scene);
                yield return Scene($"{m}-overview-21x9", mode, ProfileScenes.Overview(), 2560, 1080);
                yield return Scene($"{m}-overview-4x3", mode, ProfileScenes.Overview(), 1440, 1080);
            }
        }

        private static IEnumerable<PreviewScene> MusicCaptures(UiSkin shipped, PreviewChart backdrop, UiImageCache images)
        {
            var black = new RgbaFloat(0f, 0f, 0f, 1f);

            PreviewScene Scene(string name, ThemeMode mode, MusicViewModel model, uint width = Width, uint height = Height)
            {
                var theme = PreviewTheme.For(shipped, new UiPreferences { Mode = mode });
                // A scene drawn in another window size has its own renderer, whose textures this cache does not hold.
                bool sameWindow = width == Width && height == Height;
                return new PreviewScene(name, black, renderer =>
                {
                    renderer.SetVirtualViewport(MusicView.Width, MusicView.Height);
                    var painter = new UiPainter(renderer, theme(backdrop), sameWindow ? images : null);
                    new MusicView().Draw(painter, model, MusicScenes.PositionMs, sameWindow ? backdrop.BackgroundPath : null, null);
                    renderer.ResetViewport();
                })
                { Width = width, Height = height };
            }

            foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark })
            {
                string m = $"music-{mode.ToString().ToLowerInvariant()}";
                foreach (var (state, model) in MusicScenes.All())
                    yield return Scene($"{m}-{state}", mode, model);
                yield return Scene($"{m}-playing-1280x720", mode, MusicScenes.Playing(), 1280, 720);
            }
        }

        // The page of maps in every state, once in each window shape and once in a window of twice the pixels. The maps are
        // invented and have no pictures, so the scenes need no image cache.
        private static IEnumerable<PreviewScene> GetMapsCaptures(UiSkin shipped, PreviewChart backdrop)
        {
            var black = new RgbaFloat(0f, 0f, 0f, 1f);

            PreviewScene Scene(string name, ThemeMode mode, GetMapsViewModel model, uint width = Width, uint height = Height)
            {
                var theme = PreviewTheme.For(shipped, new UiPreferences { Mode = mode });
                return new PreviewScene(name, black, renderer =>
                {
                    // The rail has the entry of the maps only in a game with a map server, which these scenes stand for.
                    bool offered = MenuRail.OffersMaps;
                    MenuRail.OffersMaps = true;
                    MenuRail.MapsWaiting = model.Queue.Count(job => job.Active);
                    try
                    {
                        renderer.SetVirtualViewport(GetMapsView.Width, GetMapsView.Height);
                        new GetMapsView().Draw(new UiPainter(renderer, theme(backdrop)), model, null, preview: 0.4,
                            showFocus: GetMapsDownloadScenes.ByKeyboard(model));
                        renderer.ResetViewport();
                    }
                    finally
                    {
                        MenuRail.OffersMaps = offered;
                        MenuRail.MapsWaiting = 0;
                    }
                })
                { Width = width, Height = height };
            }

            foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark })
            {
                string m = $"get-maps-{mode.ToString().ToLowerInvariant()}";
                foreach (var (state, model) in GetMapsScenes.All())
                    yield return Scene($"{m}-{state}", mode, model);
                yield return Scene($"{m}-results-1280x720", mode, GetMapsScenes.Results(), 1280, 720);
                yield return Scene($"{m}-results-4x3", mode, GetMapsScenes.Results(), 1440, 1080);
                yield return Scene($"{m}-results-21x9", mode, GetMapsScenes.Results(), 2560, 1080);
                yield return Scene($"{m}-results-4k", mode, GetMapsScenes.Results(), 3840, 2160);
                yield return Scene($"{m}-downloads-1280x720", mode, GetMapsDownloadScenes.Many(), 1280, 720);
                yield return Scene($"{m}-downloads-16x10", mode, GetMapsDownloadScenes.Many(), 1920, 1200);
                yield return Scene($"{m}-downloads-21x9", mode, GetMapsDownloadScenes.Many(), 2560, 1080);
                yield return Scene($"{m}-downloads-4k", mode, GetMapsDownloadScenes.Many(), 3840, 2160);
                yield return Scene($"{m}-downloads-cancel-all-1280x720", mode, GetMapsDownloadScenes.AskingToCancelAll(), 1280, 720);
            }
        }

        private static IEnumerable<PreviewScene> MenuRailCaptures(UiSkin shipped)
        {
            var black = new RgbaFloat(0f, 0f, 0f, 1f);
            var charts = BuildVsrgSampleCharts();

            // Drawn on the game's 1920 by 1080 canvas, letterboxed into the window as song select is. The sample songs have no
            // pictures, so the scenes need no image cache.
            PreviewScene Scene(string name, ThemeMode mode, SongSelectView view, uint width = Width, uint height = Height)
            {
                var theme = PreviewTheme.For(shipped, new UiPreferences { Mode = mode });
                return new PreviewScene(name, black, r =>
                {
                    r.SetVirtualViewport(SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight);
                    PreviewScreens.SongSelect(r, theme, view, null, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight);
                })
                { Width = width, Height = height };
            }

            foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark })
            {
                string m = $"menu-rail-{mode.ToString().ToLowerInvariant()}";
                foreach (var style in Enum.GetValues<MenuRailStyle>())
                {
                    string s = style == MenuRailStyle.IconsOnly ? "icons" : "labels";
                    var four = MenuRailScenes.Build(charts, MenuRailScenes.FourModes, style: style);
                    var twelve = MenuRailScenes.Build(charts, MenuRailScenes.TwelveModes, style: style) with { ModeMenuOpen = true, ModeMenuHighlight = 1 };
                    if (style == MenuRailStyle.IconsOnly) four = four with { RailTooltip = MenuRail.IndexOf(RailDestination.Import) };
                    yield return Scene($"{m}-{s}-4-modes", mode, four);
                    yield return Scene($"{m}-{s}-12-modes-more", mode, twelve);
                }
                yield return Scene($"{m}-mode-layouts", mode, LayoutsScene(charts));
                yield return Scene($"{m}-long-title", mode, MenuRailScenes.Build(charts, MenuRailScenes.TwelveModes, activeMode: 11, title: MenuRailScenes.LongTitle));
                yield return Scene($"{m}-no-song", mode, MenuRailScenes.NoSong(charts));
            }

            var wide = MenuRailScenes.Build(charts, MenuRailScenes.TwelveModes) with { ModeMenuOpen = true };
            yield return Scene("menu-rail-window-1280x720", ThemeMode.Light, wide, 1280, 720);
            yield return Scene("menu-rail-window-4x3", ThemeMode.Light, wide, 1440, 1080);
            yield return Scene("menu-rail-window-21x9", ThemeMode.Dark, wide, 2560, 1080);
        }

        // The layouts of the 8 lane tab open, over the list of 7K+1 that also shows the charts of 4K Double.
        private static SongSelectView LayoutsScene(IReadOnlyList<PreviewChart> charts)
        {
            var sevenAndScratch = charts.First(chart => chart.Keymode == KeymodeKey.Vsrg(8, 1UL));
            var lanes = new[] { sevenAndScratch, sevenAndScratch with { Difficulty = StandInWords.Say("4K Double Hard"), Keymode = KeymodeKey.Double(8) } };
            var others = new[] { new LayoutSwitch(KeymodeKey.Vsrg(8), false), new LayoutSwitch(KeymodeKey.Double(8), true) };
            var modes = MenuRailScenes.FourModes.Select(tab => tab.Keymode.KeyCount == 8 ? tab with { AlsoShow = others } : tab).ToList();
            return MenuRailScenes.Build(lanes, modes, activeMode: 3) with
            {
                SearchPlaceholder = StandInWords.Say("Search 7K+1 songs, artists..."),
                CountText = StandInWords.Say("2 difficulties"),
                UserPill = new SongSelectUserPill(StandInWords.Say("Player"), StandInWords.Say("7K+1 · 12.40 RT")),
                ModeMenuOpen = true,
                ModeMenuLayouts = true,
                ModeMenuHighlight = 1
            };
        }

        private static IEnumerable<PreviewScene> Stage3UiScenes(UiSkin shipped, UiImageCache images, string storageRoot)
        {
            var black = new RgbaFloat(0f, 0f, 0f, 1f);
            var theme = PreviewTheme.For(shipped, new UiPreferences { Mode = ThemeMode.Light, Accent = AccentSource.Preset, Preset = "orange" });
            var sampleCharts = BuildVsrgSampleCharts();
            var sampleChart = sampleCharts[0];
            string skinsDir = Path.Combine(storageRoot, "Skins");

            yield return new PreviewScene("vsrg-song-select", black, r =>
                PreviewScreens.SongSelect(r, theme, BuildVsrgSongSelectView(sampleCharts), images, Width, Height));

            yield return new PreviewScene("vsrg-skin-editor", black, r =>
            {
                var skinManager = new SkinManager(skinsDir);
                PreviewSkinEditor.DrawVsrg(r, theme, sampleChart, skinManager.CurrentVsrgSkin.Value, null, skinManager, VsrgSkinEditorState.Lanes, images, Width, Height);
            });

            yield return new PreviewScene("ruleset-manager", black, r =>
                DrawRulesetManagerPreview(r, theme, images, sampleChart, storageRoot));

            yield return new PreviewScene("ruleset-editor", black, r =>
                DrawRulesetEditorPreview(r, theme, images, sampleChart, storageRoot, RulesetEditorSpoke.TimingWindows));

            yield return new PreviewScene("ruleset-compare", black, r =>
                DrawRulesetComparePreview(r, theme, images, sampleChart, storageRoot));

            foreach (var scene in ProfileCaptures(shipped, sampleChart, images))
                yield return scene;
        }

        public static IReadOnlyList<PreviewChart> BuildVsrgSampleCharts() => new[]
        {
            new PreviewChart("Midnight Pulse", "Sora Takahashi", "OpenRT", "4K Hyper", ShownRating.Rated(RatingKind.Official, 4.8), 168, 134, 842, 8.0, "instrumental", 3, null, Colour4.FromHex("#2E5BFF"), Colour4.FromHex("#4E89FF"), Keymode: KeymodeKey.Vsrg(4), Skillsets: new SkillsetRatings(16.4, 15.1, 11.8, 14.2, 12.0, 10.6, 13.5, 0.0)),
            new PreviewChart("Midnight Pulse", "Sora Takahashi", "OpenRT", "4K Another", ShownRating.Rated(RatingKind.Official, 6.2), 168, 134, 1180, 8.5, "instrumental", 3, null, Colour4.FromHex("#2E5BFF"), Colour4.FromHex("#4E89FF"), Keymode: KeymodeKey.Vsrg(4), Skillsets: new SkillsetRatings(19.8, 18.4, 16.2, 17.5, 14.9, 13.8, 15.6, 0.0)),
            new PreviewChart("Skyline Cascade", "Natsumi", "OpenRT", "7K Another", ShownRating.Rated(RatingKind.Official, 5.9), 182, 148, 1320, 8.0, "instrumental", 2, null, Colour4.FromHex("#7B3FE4"), Colour4.FromHex("#A46CFF"), Keymode: KeymodeKey.Vsrg(7), Skillsets: new SkillsetRatings(17.9, 16.8, 18.7, 16.1, 13.4, 15.9, 17.2, 0.0)),
            new PreviewChart("Turntable Horizon", "K. Ren", "OpenRT", "7K+1 Another", ShownRating.Rated(RatingKind.Official, 6.7), 156, 126, 1410, 9.0, "instrumental", 2, null, Colour4.FromHex("#D95B38"), Colour4.FromHex("#F08050"), Keymode: KeymodeKey.Vsrg(8, 1UL << 0), Skillsets: new SkillsetRatings(16.9, 14.3, 13.8, 15.4, 12.1, 11.7, 16.2, 19.4))
        };

        /// <summary>
        /// A typing section part way typed over a dark playfield, drawn as gameplay draws it, with <paramref name="skinColours"/>
        /// as the gameplay skin's colours and text size (for the interface audits).
        /// </summary>
        public static void DrawTypingBoxPreview(VeldridRenderer renderer, Func<PreviewChart, UiSkin> theme, PreviewChart sampleChart, SkinColors skinColours)
        {
            var section = new TypingSection { Text = "keep on typing", StartTime = TimeSpan.Zero, EndTime = TimeSpan.FromSeconds(10) };
            var play = new TypingSectionPlay(section, section.Text, 10_000.0);
            // Typed up to a letter, so the last typed one lies on the glow of the current one.
            foreach (char typed in "keep on t") play.Type(typed);

            renderer.SetVirtualViewport(Width, Height);
            var skin = theme(sampleChart);
            new UiPainter(renderer, skin).Fill(new RectangleF(0f, 0f, Width, Height), Colour4.Black);
            new TypingBoxView().Draw(renderer, () => skin, skinColours, TypingBoxLayout.DefaultKeyboardTop, new[] { play }, timeMs: 2000.0,
                fadeChartMs: 500.0, playbackRate: 1.0, showMarvelous: false, hidePerfect: false, latestNoteJudgedMs: double.NegativeInfinity);
        }

        public static CustomRulesetDefinition BuildSampleLeveledCustomRuleset()
        {
            var custom = CustomRulesetPresets.VsrgContinuous(JudgeLevels.Standard);
            custom.Name = "Tournament Strict";
            custom.Abbreviation = "TS";
            custom.Description = "Etterna-style custom ruleset with 4 strictness levels.";
            // A copy of a shipped ruleset keeps the judgment names it was copied with, which are then the player's own.
            foreach (var tier in custom.Judgements) tier.Name = StandInWords.Say(tier.Name);
            custom.Levels = new[]
            {
                new CustomRulesetLevel("L1", 1.00),
                new CustomRulesetLevel("L2", 0.82),
                new CustomRulesetLevel("L3", 0.65),
                new CustomRulesetLevel("L4", 0.48)
            };
            return custom;
        }

        public static SongSelectView BuildVsrgSongSelectView(
            IReadOnlyList<PreviewChart> charts,
            ScoringPopoverTab popoverTab = ScoringPopoverTab.Etterna,
            int? overrideOd = null)
        {
            var modeCharts = charts.Where(c => c.Keymode == KeymodeKey.Vsrg(4)).ToList();
            if (modeCharts.Count == 0) modeCharts = charts.ToList();
            var selected = modeCharts[0];
            var setCharts = modeCharts.Where(c => c.Title == selected.Title).ToList();
            var say = StandInWords.Say;
            var scores = new[]
            {
                new ScoreRow("S", 964200, 98.42, 612, say("NM"), say("2h ago"), JudgeLabel: say("J7"), PlayerName: say("Player")),
                new ScoreRow("A", 912500, 95.18, 438, say("MR"), say("1d ago"), JudgeLabel: say("J4"), PlayerName: say("Player"))
            };

            bool isOsuTab = popoverTab == ScoringPopoverTab.OsuMania;
            int? rhythmJudgeLevel = popoverTab == ScoringPopoverTab.RhythmJudge ? RhythmJudgeRules.DefaultLevel : null;
            bool useChartOd = !overrideOd.HasValue;
            int resolvedOverrideOd = overrideOd ?? 8;
            double effectiveOd = ScoringPopoverView.EffectiveOd(useChartOd, selected.Od, resolvedOverrideOd);
            var barDef = ScoringPopoverView.ResolveBarDefinition(
                isRhythmTyperMode: false,
                isTimedOd: isOsuTab,
                effectiveOd: effectiveOd,
                rhythmJudgeLevel: rhythmJudgeLevel,
                activeDefinition: CustomRulesetPresets.VsrgContinuous(JudgeLevels.Standard));
            string osuPillLabel = useChartOd
                ? $"osu!mania · OD {selected.Od.ToString("0.0", CultureInfo.InvariantCulture)}"
                : $"osu!mania · OD {resolvedOverrideOd}";
            var popover = new ScoringPopoverView(
                IsOpen: true,
                ActiveTab: popoverTab,
                IsRhythmTyperMode: false,
                ActiveModeLabel: say("4K"),
                TotalInstalledCount: 13,
                ActivePillLabel: say(isOsuTab ? osuPillLabel : rhythmJudgeLevel != null ? "Rhythm Judge · R7" : "Etterna · J4"),
                ActiveEtternaLevel: "J4",
                UseChartOd: useChartOd,
                ChartOd: selected.Od,
                OverrideOd: resolvedOverrideOd,
                BarLeftCaption: say(rhythmJudgeLevel != null ? "Marvelous ±15.5 ms" : "Marvelous ±22.5 ms"),
                BarRightCaption: say(rhythmJudgeLevel != null ? "Bad ±124.5 ms" : "Bad ±180 ms"),
                ActiveRulesetForBar: barDef,
                ActiveRhythmJudgeLevel: rhythmJudgeLevel);

            return new SongSelectView(
                LibraryState.Loaded,
                selected,
                selected,
                setCharts,
                modeCharts,
                FirstRow: 0,
                RowOffset: 0f,
                SelectedRow: 0,
                TotalRows: modeCharts.Count,
                Tabs: new[] { TextNames.Mode(KeymodeKey.Typing), say("4K"), say("7K"), say("7K+1") },
                Mods: new[] { say("Mirror") },
                SearchText: "",
                SearchPlaceholder: say("Search 4K songs, artists…"),
                SortLabel: say("Difficulty"),
                Scores: scores,
                Status: null,
                EmptyMessage: SongSelectKeymodeTabs.EmptyLibraryMessage(KeymodeKey.Vsrg(4)),
                EmptyActions: SongSelectKeymodeTabs.EmptyLibraryActions(KeymodeKey.Vsrg(4)),
                ListMessage: null,
                Hints: new[] { ("Enter", say("Play")), ("Ctrl+Tab", say("Mode")), ("F1", say("Mods")), ("Ctrl+O", say("Settings")) },
                CountText: say($"{modeCharts.Count} difficulties"),
                ActiveTabIndex: 1,
                ActiveRulesetLabel: popover.ActivePillLabel,
                RulesetChoices: new[] { say("Etterna · J4"), say("osu!mania · OD 8.0") },
                ShowPersistentHeader: true,
                UserPill: SongSelectUserPill.Build(say("Player"), KeymodeKey.Vsrg(4), 14.82),
                ScoringPopover: popover,
                EmptyHeading: SongSelectKeymodeTabs.EmptyLibraryHeading(KeymodeKey.Vsrg(4)),
                LocalOffsetMs: 0);
        }

        public static void DrawRulesetManagerPreview(
            VeldridRenderer renderer, Func<PreviewChart, UiSkin> theme, UiImageCache images, PreviewChart sampleChart, string rootDir)
        {
            string tempDir = Path.Combine(rootDir, "ruleset-preview-manager-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var lib = new RulesetLibrary(tempDir);
                var cloned = lib.Clone(RulesetLibrary.IdVsrgContinuousJ4, "Tournament Strict");
                var saved = lib.SaveCustom(cloned.Id, BuildSampleLeveledCustomRuleset());
                lib.SetPinned(saved.Id, true);
                var screen = new RulesetManagerScreen(new RulesetManagerEnvironment(
                    lib,
                    () => GameMode.Vsrg,
                    mode => mode == GameMode.Vsrg ? saved.Id : RulesetLibrary.IdTypingStandardJ4,
                    (_, _) => { },
                    () => true,
                    (_, _) => { }), () => { });
                screen.Open(RulesetModeFilter.All);
                screen.SelectById(saved.Id);
                screen.Draw(renderer, theme, images, sampleChart);
            }
            finally
            {
                TryDeleteTempDir(tempDir);
            }
        }

        public static void DrawRulesetEditorPreview(
            VeldridRenderer renderer, Func<PreviewChart, UiSkin> theme, UiImageCache images, PreviewChart sampleChart, string rootDir, RulesetEditorSpoke spoke)
        {
            string tempDir = Path.Combine(rootDir, "ruleset-preview-editor-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var lib = new RulesetLibrary(tempDir);
                var cloned = lib.Clone(RulesetLibrary.IdVsrgContinuousJ4, "Tournament Strict");
                var saved = lib.SaveCustom(cloned.Id, BuildSampleLeveledCustomRuleset());
                var screen = new RulesetEditorScreen(new RulesetEditorEnvironment(lib), () => { });
                screen.Open(saved.Id);
                screen.SelectSpoke(spoke);
                screen.Draw(renderer, theme, images, sampleChart);
            }
            finally
            {
                TryDeleteTempDir(tempDir);
            }
        }

        public static void DrawRulesetComparePreview(
            VeldridRenderer renderer, Func<PreviewChart, UiSkin> theme, UiImageCache images, PreviewChart sampleChart, string rootDir)
        {
            string tempDir = Path.Combine(rootDir, "ruleset-preview-compare-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var lib = new RulesetLibrary(tempDir);
                var screen = new RulesetCompareScreen(lib, () => { });
                screen.Open(RulesetLibrary.IdVsrgContinuousJ4, RulesetLibrary.IdVsrgTimedOd9);
                screen.Draw(renderer, theme, images, sampleChart);
            }
            finally
            {
                TryDeleteTempDir(tempDir);
            }
        }

        private static void TryDeleteTempDir(string path)
        {
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        private static IEnumerable<PreviewScene> VsrgScenes(string storageRoot)
        {
            var stageBg = new RgbaFloat(0.03f, 0.04f, 0.07f, 1f);
            string skinsDir = Path.Combine(storageRoot, "Skins");

            foreach (var (scene, title, difficulty, keyCount, scratchMask) in SyntheticPlayfields)
            {
                yield return new PreviewScene(scene, stageBg, r =>
                    DrawSyntheticVsrgScene(r, skinsDir, title, difficulty, keyCount, scratchMask, ScratchSide.Left));
            }
        }

        /// <summary>The invented songs of the playfield scenes.</summary>
        internal static readonly (string Scene, string Title, string Difficulty, int KeyCount, ulong ScratchMask)[] SyntheticPlayfields =
        {
            ("vsrg-4k", "4K Synthetic Showcase", "4K Insane", 4, 0UL),
            ("vsrg-7k", "7K Synthetic Showcase", "7K Hyper", 7, 0UL),
            ("vsrg-7k1-scratch", "7K+1 Synthetic Showcase", "7K+1 Another", 8, 1UL << 0)
        };

        private static void DrawSyntheticVsrgScene(
            VeldridRenderer renderer,
            string skinsDir,
            string title,
            string diffName,
            int keyCount,
            ulong scratchMask,
            ScratchSide scratchSide)
        {
            const double chartTimeMs = 2000.0;
            var skinManager = new SkinManager(skinsDir);
            var scores = new ScoreProcessor { JudgeLevel = JudgeLevels.Standard, SpeedMultiplier = 1.0 };

            // Populate realistic HUD & UR bar timing ticks around chartTimeMs.
            double[] sampleOffsets = { -18.5, -9.2, -3.1, 2.4, 7.8, -12.0, 4.5, -1.2, 14.3, -6.4 };
            HitResult[] sampleResults =
            {
                HitResult.Perfect, HitResult.Marvelous, HitResult.Marvelous, HitResult.Marvelous,
                HitResult.Marvelous, HitResult.Marvelous, HitResult.Marvelous, HitResult.Marvelous,
                HitResult.Marvelous, HitResult.Marvelous
            };
            for (int i = 0; i < sampleOffsets.Length; i++)
            {
                scores.ApplyJudgment(
                    sampleResults[i],
                    sampleOffsets[i],
                    chartTimeMs - 400.0 + i * 38.0,
                    $"C{i % keyCount}",
                    mode: GameMode.Vsrg);
            }

            var notes = new List<HitNote>();
            // 0: Active LN clamped cleanly at receptor (column 0)
            notes.Add(MakeHold(0, 1700, 2480));
            // 1: Dropped LN dimmed and scrolling past receptor (column 1)
            notes.Add(MakeHold(1, 1650, 2320));
            // 2: LN let go and held again: gray and headless, from the receptor to its tail (column 2)
            notes.Add(MakeHold(2, 1600, 2540));
            // 3: Pending incoming LN (column 3)
            notes.Add(MakeHold(3, 2180, 2660));

            // Taps placed cleanly above LN tails (and in free upper columns for 7K/8K)
            notes.Add(MakeTap(0, 2660));
            notes.Add(MakeTap(1, 2560));
            notes.Add(MakeTap(2, 2740));
            notes.Add(MakeTap(3, 2820));
            if (keyCount >= 7)
            {
                notes.Add(MakeHold(4, 2160, 2620));
                notes.Add(MakeTap(5, 2080));
                notes.Add(MakeTap(5, 2340));
                notes.Add(MakeTap(6, 2220));
                notes.Add(MakeTap(6, 2520));
            }
            if (keyCount >= 8)
            {
                // Distinct scratch tap above scratch LN and chord accent on lane 7
                notes.Add(MakeTap(0, 2820));
                notes.Add(MakeTap(7, 2120));
                notes.Add(MakeTap(7, 2440));
            }

            // Mines in clear visible gaps
            notes.Add(MakeMine(1, 2450));
            notes.Add(MakeMine(3, 2080));
            if (keyCount >= 7)
                notes.Add(MakeMine(6, 2370));

            var diff = new BeatmapDifficulty
            {
                Name = diffName,
                Mode = GameMode.Vsrg,
                KeyCount = keyCount,
                ScratchMask = scratchMask,
                OverallDifficulty = 8.0,
                IsLoaded = true,
                TimingPoints = new List<TimingPoint>
                {
                    new() { Time = ChartTime.FromMilliseconds(0), Bpm = 160.0 }
                },
                Notes = notes
            };
            diff.ParentSet = new BeatmapSet
            {
                Meta = new BeatmapMeta { ArtistName = "OpenRT", SongName = title },
                Difficulties = new List<BeatmapDifficulty> { diff }
            };
            diff.Summarize();

            using var playfield = new VsrgPlayfieldDrawable(skinManager, scores)
            {
                Upscroll = false,
                ScratchSide = scratchSide,
                ScrollPixelsPerSecond = 880.0,
                PlaybackRate = 1.0,
                ShowHud = true
            };
            playfield.LoadDifficulty(diff);
            playfield.SetVisualHoldState(0, VsrgHoldVisualState.Active, InputTiming.MillisecondsToTicks(chartTimeMs));
            playfield.SetVisualHoldState(1, VsrgHoldVisualState.Dropped, InputTiming.MillisecondsToTicks(1860.0));
            playfield.SetVisualHoldState(2, VsrgHoldVisualState.DroppedRelit, InputTiming.MillisecondsToTicks(chartTimeMs));
            playfield.SetColumnPressed(0, true);
            playfield.SetColumnPressed(2, true);
            playfield.TriggerPreviewFeedback(0, HitResult.Marvelous, chartTimeMs - 30.0, previewCombo: 142);

            playfield.UpdateLayout((int)Width, (int)Height);
            playfield.Update(chartTimeMs, 16.0);

            // Subtle dark stage gradient backdrop
            renderer.DrawVerticalGradient(
                Quad.FromRectangle(0, 0, Width, Height),
                new Colour4(0.05f, 0.06f, 0.11f, 1f),
                new Colour4(0.02f, 0.02f, 0.05f, 1f));

            playfield.Draw(renderer, chartTimeMs);
        }

        private static HitNote MakeTap(byte column, double startMs) => new()
        {
            Column = column,
            StartTime = ChartTime.FromMilliseconds(startMs),
            EndTime = ChartTime.FromMilliseconds(startMs),
            TypeString = "tap"
        };

        private static HitNote MakeHold(byte column, double startMs, double endMs) => new()
        {
            Column = column,
            StartTime = ChartTime.FromMilliseconds(startMs),
            EndTime = ChartTime.FromMilliseconds(endMs),
            Duration = TimeSpan.FromMilliseconds(endMs - startMs),
            TypeString = "hold"
        };

        private static HitNote MakeMine(byte column, double startMs) => new()
        {
            Column = column,
            StartTime = ChartTime.FromMilliseconds(startMs),
            EndTime = ChartTime.FromMilliseconds(startMs),
            TypeString = "mine"
        };
    }
}
