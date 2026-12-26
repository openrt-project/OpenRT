using System;
using System.Linq;
using System.Threading;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using Veldrid;

namespace OpenRT.UI.Preview
{
    /// <summary>
    /// A developer screen (Ctrl+Shift+G) that shows the preview screens in any UI skin, with the player's chart
    /// library, while the skin files are edited: saving a skin redraws it. Arrow keys move between screens
    /// and songs (a song accent blends from one song to the next); [ and ] switch skins, M the mode,
    /// A the accent source, P the preset, S the skin setting and O its choice, R reloads by hand.
    /// </summary>
    public sealed class SkinGallery : IDisposable
    {
        private const float CanvasWidth = 1920f;
        private const float CanvasHeight = 1080f;

        private static readonly string[] ScreenNames =
        {
            "Song select", "Importing", "Empty library", "Import failed", "Results", "HUD", "Appearance",
            "Skin editor", "Skin editor: importing", "Skin editor: import failed", "Skin editor: exported",
            "Skin editor: label settings", "Skin editor: game elements", "Skin editor: extra note coloring", "Skin editor: per-key colors",
            "Skin editor: judgments", "Skin editor: sounds", "Skin editor: hitsounds",
            "Settings mock: gameplay", "Settings mock: easing dropdown", "Settings mock: note coloring", "Settings mock: layout dropdown",
            "Settings mock: search", "Settings mock: import done", "Settings mock: import failed"
        };
        private const int FirstSkinEditorScreen = 7;

        /// <summary>The skin editor mock's screens (see <see cref="PreviewSkinEditor"/>), one per <see cref="SkinEditorState"/> in its order.</summary>
        private const int SkinEditorScreenCount = 11;

        /// <summary>
        /// The first of the settings screen mocks (draw-only designs for review, see <see cref="PreviewSettings"/>); they run in
        /// <see cref="SettingsMockState"/> order after the skin editor screens, to the end of <see cref="Screens"/>.
        /// </summary>
        public const int FirstSettingsScreen = FirstSkinEditorScreen + SkinEditorScreenCount;

        /// <summary>The settings screen mocks, one per <see cref="SettingsMockState"/> in its order.</summary>
        private const int SettingsMockScreenCount = 7;

        static SkinGallery()
        {
            if (Enum.GetValues<SkinEditorState>().Length != SkinEditorScreenCount)
                throw new InvalidOperationException("ERR_GALLERY_SCREEN_COUNT: SkinEditorScreenCount differs from the SkinEditorState values");
            if (Enum.GetValues<SettingsMockState>().Length != SettingsMockScreenCount)
                throw new InvalidOperationException("ERR_GALLERY_SCREEN_COUNT: SettingsMockScreenCount differs from the SettingsMockState values");
            if (FirstSettingsScreen + SettingsMockScreenCount != ScreenNames.Length)
                throw new InvalidOperationException("ERR_GALLERY_SCREEN_COUNT: the screen names differ from the screens the gallery draws");
        }

        private readonly UiSkinLibrary library;
        private readonly Func<UiImageCache, PreviewData> loadData;
        private readonly SkinManager player;
        private readonly Func<(SkinData? Skin, string? Folder)> rhythmTyperSkin;
        private readonly object sync = new();
        private readonly UiPreferences preferences = new() { Mode = ThemeMode.Light };
        private readonly AccentTransition accent = new(Colour4.White);
        private bool accentShown;
        private UiImageCache? images;
        private PreviewData? data;
        private int screen;
        private int chart;
        private int settingIndex;
        private float smallestTextSize = float.MaxValue;

        /// <summary>
        /// The smallest text size the last drawn screen used, on the 1920×1080 canvas: the visual snapshots report
        /// screens below <see cref="UiPainter.MinimumReadableTextSize"/> (a quality check, never shown to players).
        /// </summary>
        public float SmallestTextSize => Volatile.Read(ref smallestTextSize);

        /// <summary>Lists the shown skin's contrast and text size findings in the key strip (the debug checks setting).</summary>
        public bool ShowChecks { get; set; }
        // The skin with the player's setting choices applied, rebuilt only when the skin or the choices change.
        private (UiSkin Base, string Choices, UiSkin Applied)? applied;
        private string skinName = UiSkinLoader.DefaultName;

        public bool IsOpen { get; set; }

        /// <summary>Screen names in order; <see cref="Screen"/> indexes this list.</summary>
        public static IReadOnlyList<string> Screens => ScreenNames;

        /// <summary>The screen shown (for automation such as visual snapshots).</summary>
        public int Screen
        {
            get { lock (sync) return screen; }
            set { lock (sync) screen = ((value % ScreenNames.Length) + ScreenNames.Length) % ScreenNames.Length; }
        }

        /// <summary>The selected chart, by index into the gallery's charts.</summary>
        public int Chart
        {
            get { lock (sync) return chart; }
            set { lock (sync) chart = Math.Max(0, value); }
        }

        public ThemeMode Mode
        {
            get { lock (sync) return preferences.Mode; }
            set { lock (sync) preferences.Mode = value; }
        }

        public AccentSource Accent
        {
            get { lock (sync) return preferences.Accent; }
            set { lock (sync) preferences.Accent = value; }
        }

        /// <summary>The preset accent; a name the skin does not have means the skin's own accent.</summary>
        public string Preset
        {
            get { lock (sync) return preferences.Preset; }
            set { lock (sync) preferences.Preset = value; }
        }

        /// <summary>Takes the player's accent setting for every screen <see cref="Theme"/> themes.</summary>
        public void ShowAccent(AccentSettings choice)
        {
            lock (sync)
            {
                preferences.Accent = choice.Source.Value;
                preferences.Preset = choice.Preset.Value;
                preferences.Custom = choice.OwnColour;
            }
        }

        /// <summary>The UI skin in use, before the player's theme and accent are applied.</summary>
        public UiSkin ActiveSkin
        {
            get { lock (sync) return CurrentSkin(); }
        }

        /// <summary>The opacity the skin shown, with the player's choices for it, dims a menu's picture with, 0 to 1.</summary>
        public float BackdropDim
        {
            get { lock (sync) return WithSettings(CurrentSkin(), preferences).Backdrop.Dim; }
        }

        /// <summary>The skin shown; an unknown name shows the default.</summary>
        public string SkinName
        {
            get { lock (sync) return skinName; }
            set { lock (sync) skinName = value; }
        }

        /// <summary>The skins available, the default first.</summary>
        public IReadOnlyList<string> SkinNames =>
            library.Skins.Keys.OrderBy(n => n == UiSkinLoader.DefaultName ? "" : n, StringComparer.Ordinal).ToList();

        /// <summary>The index of the first chart of the <paramref name="setNumber"/>-th set (0 when the charts are not loaded yet).</summary>
        public int FirstChartOfSet(int setNumber)
        {
            lock (sync)
            {
                if (data == null) return 0;
                var firsts = data.Charts.Select((c, i) => (c, i)).GroupBy(x => (x.c.Title, x.c.Artist)).Select(g => g.First().i).ToList();
                return firsts.Count == 0 ? 0 : firsts[Math.Clamp(setNumber, 0, firsts.Count - 1)];
            }
        }

        /// <param name="player">The player's settings, which the skin editor screens show on the rows that offer a setting a second time.</param>
        /// <param name="rhythmTyperSkin">The Rhythm Typer skin the skin editor screens show, with the folder it came from.</param>
        public SkinGallery(UiSkinLibrary library, Func<UiImageCache, PreviewData> loadData, SkinManager player, Func<(SkinData? Skin, string? Folder)>? rhythmTyperSkin = null)
        {
            this.library = library;
            this.loadData = loadData;
            this.player = player;
            this.rhythmTyperSkin = rhythmTyperSkin ?? (() => (null, null));
        }

        /// <summary>Handles a key press (update thread); returns whether the gallery used it.</summary>
        public bool HandleKey(Key key)
        {
            lock (sync)
            {
                int charts = Math.Max(1, data?.Charts.Count ?? 1);
                switch (key)
                {
                    case Key.Left: screen = (screen + ScreenNames.Length - 1) % ScreenNames.Length; return true;
                    case Key.Right: screen = (screen + 1) % ScreenNames.Length; return true;
                    case Key.Up: chart = (chart + charts - 1) % charts; return true;
                    case Key.Down: chart = (chart + 1) % charts; return true;
                    case Key.BracketLeft: skinName = NextSkin(-1); return true;
                    case Key.BracketRight: skinName = NextSkin(1); return true;
                    case Key.M: preferences.Mode = preferences.Mode == ThemeMode.Light ? ThemeMode.Dark : ThemeMode.Light; return true;
                    case Key.A: preferences.Accent = (AccentSource)(((int)preferences.Accent + 1) % 3); return true;
                    case Key.P:
                        var presets = CurrentSkin().AccentPresets.Keys.ToList();
                        if (presets.Count > 0)
                        {
                            int index = presets.IndexOf(preferences.Preset);
                            preferences.Preset = presets[(index + 1) % presets.Count];
                            preferences.Accent = AccentSource.Preset;
                        }
                        return true;
                    case Key.S:
                        int settingCount = CurrentSkin().Settings.Count;
                        if (settingCount > 0) settingIndex = (settingIndex + 1) % settingCount;
                        return true;
                    case Key.O:
                        CycleSetting();
                        return true;
                    case Key.R: library.Reload(); return true;
                    default: return false;
                }
            }
        }

        private UiSkin CurrentSkin()
        {
            var skins = library.Skins;
            return skins.TryGetValue(skinName, out var skin) ? skin : skins[UiSkinLoader.DefaultName];
        }

        /// <summary>The settings <paramref name="skinName"/> offers (empty for an unknown skin or one without settings).</summary>
        public IReadOnlyDictionary<string, UiSkinSetting> SettingsOf(string skinName) =>
            library.Skins.TryGetValue(skinName, out var skin) ? skin.Settings : new Dictionary<string, UiSkinSetting>();

        /// <summary>Picks <paramref name="choice"/> for the shown skin's setting <paramref name="setting"/> (for automation such as visual snapshots).</summary>
        public void SetSkinSetting(string setting, string choice)
        {
            lock (sync)
            {
                if (!preferences.SkinSettings.TryGetValue(skinName, out var choices))
                    preferences.SkinSettings[skinName] = choices = new Dictionary<string, string>();
                choices[setting] = choice;
            }
        }

        /// <summary>Moves the selected setting of the shown skin to its next choice (caller holds the lock).</summary>
        private void CycleSetting()
        {
            var settings = CurrentSkin().Settings;
            if (settings.Count == 0) return;
            var (key, setting) = settings.ElementAt(Math.Min(settingIndex, settings.Count - 1));
            var keys = setting.Choices.Keys.ToList();
            if (!preferences.SkinSettings.TryGetValue(skinName, out var choices))
                preferences.SkinSettings[skinName] = choices = new Dictionary<string, string>();
            int index = keys.IndexOf(setting.ChoiceOrDefault(choices.GetValueOrDefault(key)));
            choices[key] = keys[(index + 1) % keys.Count];
        }

        /// <summary><paramref name="skin"/> with the choices in <paramref name="prefs"/> applied, reusing the last result when nothing changed.</summary>
        private UiSkin WithSettings(UiSkin skin, UiPreferences prefs)
        {
            if (skin.Settings.Count == 0) return skin;
            var choices = prefs.ChoicesFor(skin.Name);
            string key = string.Join(";", choices.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => $"{e.Key}={e.Value}"));
            if (applied is { } last && ReferenceEquals(last.Base, skin) && last.Choices == key) return last.Applied;
            var result = UiSkinLoader.ApplySettings(skin, choices);
            applied = (skin, key, result);
            return result;
        }

        private string NextSkin(int step)
        {
            var names = library.Skins.Keys.OrderBy(n => n == UiSkinLoader.DefaultName ? "" : n, StringComparer.Ordinal).ToList();
            int index = Math.Max(0, names.IndexOf(skinName));
            return names[(index + step + names.Count) % names.Count];
        }

        /// <summary>
        /// The current UI skin with the player's preferences, as a theme for kit screens outside the gallery (the results
        /// screen); the accent is the target colour, without the gallery's transition. The gallery owns the preferences
        /// until the kit screens replace the old ones and a UI service takes them over.
        /// </summary>
        public Func<PreviewChart, UiSkin> Theme()
        {
            var prefs = SnapshotPreferences();
            return PreviewTheme.For(WithSettings(CurrentSkin(), prefs), prefs);
        }

        /// <summary>The gallery's art cache, shared with kit screens outside it (draw thread).</summary>
        public UiImageCache Images(VeldridRenderer renderer) => images ??= new UiImageCache(renderer.TextureManager);

        private UiPreferences SnapshotPreferences()
        {
            lock (sync)
            {
                return new UiPreferences
                {
                    Mode = preferences.Mode, Accent = preferences.Accent, Preset = preferences.Preset, Custom = preferences.Custom,
                    AccentCooldownMs = preferences.AccentCooldownMs, AccentTransitionMs = preferences.AccentTransitionMs,
                    SkinSettings = preferences.SkinSettings.ToDictionary(e => e.Key, e => new Dictionary<string, string>(e.Value))
                };
            }
        }

        /// <summary>Draws the gallery (draw thread, inside a frame) on a 1920×1080 canvas fitted to the window.</summary>
        public void Draw(VeldridRenderer renderer, double nowMs, bool showStrip = true)
        {
            images ??= new UiImageCache(renderer.TextureManager);
            int screenIndex, chartIndex;
            lock (sync)
            {
                data ??= loadData(images);
                chart = Math.Clamp(chart, 0, data.Charts.Count - 1);
                screenIndex = screen;
                chartIndex = chart;
            }
            var prefs = SnapshotPreferences();

            var skin = WithSettings(CurrentSkin(), prefs);
            var song = data.Charts[chartIndex];
            var target = skin.ForSong(song.ArtColour).AccentFor(prefs, song.VibrantColour);
            accent.CooldownMs = prefs.AccentCooldownMs;
            accent.DurationMs = prefs.AccentTransitionMs;
            if (!accentShown)
            {
                accent.Snap(target);
                accentShown = true;
            }
            var shown = accent.Update(nowMs, target);
            if (accent.IsMoving) UiBusy.Report(BusySource.AccentBlend);
            var theme = PreviewTheme.For(skin, prefs, shown);

            renderer.SetVirtualViewport(CanvasWidth, CanvasHeight);
            UiPainter.ResetTextSizeTracking();
            switch (screenIndex)
            {
                case <= 3:
                    PreviewScreens.SongSelect(renderer, theme, PreviewSamples.SongSelect(data, (LibraryState)screenIndex, chartIndex), images, CanvasWidth, CanvasHeight);
                    break;
                case 4:
                    PreviewScreens.Results(renderer, theme, data.Charts[chartIndex], PreviewSamples.Result(), images, CanvasWidth, CanvasHeight);
                    break;
                case 5:
                    PreviewScreens.Hud(renderer, theme, data, images, chartIndex, CanvasWidth, CanvasHeight);
                    break;
                case 6:
                    PreviewAppearance.Draw(renderer, skin, prefs, data, images, chartIndex, CanvasWidth, CanvasHeight);
                    break;
                case >= FirstSettingsScreen:
                    PreviewSettings.Draw(renderer, theme, song, prefs.Mode, (SettingsMockState)(screenIndex - FirstSettingsScreen), images, CanvasWidth, CanvasHeight);
                    break;
                default:
                    var (rtSkin, folder) = rhythmTyperSkin();
                    PreviewSkinEditor.Draw(renderer, theme, song, rtSkin, folder, player, (SkinEditorState)(screenIndex - FirstSkinEditorScreen), images, CanvasWidth, CanvasHeight);
                    break;
            }

            Volatile.Write(ref smallestTextSize, UiPainter.SmallestTextSize);
            if (showStrip) DrawStrip(new UiPainter(renderer, skin, images), skin, prefs, song, ScreenNames[screenIndex]);
        }

        /// <summary>The key strip along the top edge, and any problems the last skin reload reported.</summary>
        private void DrawStrip(UiPainter p, UiSkin skin, UiPreferences prefs, PreviewChart song, string screenName)
        {
            string accentText = prefs.Accent switch
            {
                AccentSource.Preset => $"preset {prefs.Preset}",
                AccentSource.Custom => "custom",
                _ => "from song"
            };
            string settingText = "";
            if (skin.Settings.Count > 0)
            {
                var (key, setting) = skin.Settings.ElementAt(Math.Min(settingIndex, skin.Settings.Count - 1));
                string choice = setting.ChoiceOrDefault(prefs.ChoicesFor(skin.Name).GetValueOrDefault(key));
                settingText = $"S/O: {setting.Label} = {setting.Choices[choice].Label}   ";
            }
            string text = $"GALLERY   [ ] skin: {skin.Name}   M: {prefs.Mode.ToString().ToLowerInvariant()}   A/P: accent {accentText}   {settingText}" +
                          $"←→ {screenName}   ↑↓ {song.Title}   R: reload ({library.LastReload:HH:mm:ss})   Esc: close";
            float width = p.Measure(text, 14f, FontFace.Mono, FontWeight.Medium) + 28f;
            var strip = new RectangleF((CanvasWidth - width) / 2f, 6f, width, 26f);
            p.Fill(strip, new Colour4(0f, 0f, 0f, 0.72f), 13f);
            p.TextMiddle(text, strip.X + 14f, strip.Y + 13f, 14f, Colour4.White, FontFace.Mono, FontWeight.Medium);

            // WCAG contrast failures and too-small text are a developer aid, shown only with the debug checks on; skins
            // may use any colours they like.
            var problems = library.Problems.ToList();
            if (ShowChecks)
            {
                problems.AddRange(UiContrastCheck.Check(skin, prefs.Mode).Select(issue => $"contrast ({prefs.Mode.ToString().ToLowerInvariant()}): {issue}"));
                float smallest = SmallestTextSize;
                if (smallest < UiPainter.MinimumReadableTextSize)
                    problems.Add($"readability: {screenName} draws {smallest:0.#} px text; keep text at {UiPainter.MinimumReadableTextSize:0} px or more on the 1080p canvas");
            }
            for (int i = 0; i < Math.Min(problems.Count, 4); i++)
            {
                string line = p.Fit(problems[i], CanvasWidth - 120f, 14f, FontFace.Mono, FontWeight.Medium);
                float w = p.Measure(line, 14f, FontFace.Mono, FontWeight.Medium) + 28f;
                var box = new RectangleF((CanvasWidth - w) / 2f, 38f + i * 30f, w, 26f);
                p.Fill(box, new Colour4(0.55f, 0.08f, 0.08f, 0.9f), 13f);
                p.TextMiddle(line, box.X + 14f, box.Y + 13f, 14f, Colour4.White, FontFace.Mono, FontWeight.Medium);
            }
        }

        public void Dispose()
        {
            images?.Dispose();
        }
    }
}
