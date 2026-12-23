using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Kit;
using static OpenRT.UI.Kit.KitControls;

namespace OpenRT.UI.Preview
{
    /// <summary>The settings mock's states, so each can be reviewed before the settings screen is built.</summary>
    public enum SettingsMockState
    {
        /// <summary>The Gameplay section with nothing open.</summary>
        Gameplay,

        /// <summary>The Gameplay section with the Approach easing dropdown open.</summary>
        GameplayEasingOpen,

        /// <summary>The Note colouring section, with the snap colour swatches.</summary>
        NoteColouring,

        /// <summary>The Keyboard section with the Layout dropdown open.</summary>
        KeyboardLayoutOpen,

        /// <summary>A search for "fade" listing matching settings from several sections.</summary>
        SearchFade,

        /// <summary>The Import section after a Rhythm Typer settings file was applied.</summary>
        ImportSucceeded,

        /// <summary>The Import section after a file that is not a Rhythm Typer settings export was chosen.</summary>
        ImportFailed
    }

    /// <summary>
    /// Draw-only mock of the settings screen, styled like the song select (backdrop, top bar, search box, keycap
    /// tabs, key hints): a rail of sections, a panel of rows (label, one-line description, control), and dropdowns
    /// that open as a list over the rows. This is a non-production mock: nothing here reads or writes real settings.
    /// Rows, ranges and dropdown options come from the settings the game has (skin presets, enums, bindables); the
    /// values shown are examples within those ranges. The game's own screen is <see cref="OpenRT.UI.Screens.SettingsScreen"/>;
    /// it and the skin editor mock draw through the same <see cref="KitControls"/>.
    /// </summary>
    public static class PreviewSettings
    {
        private enum ImportOutcome
        {
            None,
            Succeeded,
            Failed
        }

        // ---------------------------------------------------------------- sample content

        private sealed record Section(string Name, string Blurb, IReadOnlyList<Item> Items);

        /// <summary>What a mock state shows.</summary>
        /// <param name="Section">The section shown; ignored while the query is not empty.</param>
        /// <param name="Rows">The row focus, open dropdown and scroll position.</param>
        private sealed record Scene(string Section, RowScene Rows, ImportOutcome Import);

        private static Scene SceneOf(SettingsMockState state) => state switch
        {
            SettingsMockState.GameplayEasingOpen => new("Gameplay", new("Approach easing", "", "Approach easing", 4, "Approach easing"), ImportOutcome.None),
            SettingsMockState.NoteColouring => new("Note coloring", new("Snap coloring", "", null, -1, null), ImportOutcome.None),
            SettingsMockState.KeyboardLayoutOpen => new("Keyboard", new("Layout", "", "Layout", 1, null), ImportOutcome.None),
            SettingsMockState.SearchFade => new("", new("Note fade in", "fade", null, -1, null), ImportOutcome.None),
            SettingsMockState.ImportSucceeded => new("Import", new("Rhythm Typer settings", "", null, -1, null), ImportOutcome.Succeeded),
            SettingsMockState.ImportFailed => new("Import", new("Rhythm Typer settings", "", null, -1, null), ImportOutcome.Failed),
            _ => new("Gameplay", new("Approach time", "", null, -1, null), ImportOutcome.None)
        };

        /// <summary>The skins SkinManager registers itself, in its order; the Active skin dropdown lists them (player skin folders add more).</summary>
        private static readonly string[] PresetSkinNames = { "OpenRT", "Classic" };

        private static IReadOnlyList<Section> Sections(ThemeMode mode) => new[]
        {
            new Section("Appearance", "Menu look and the map background.", new Item[]
            {
                Dropdown("Menu theme", "Light or dark menus.", mode == ThemeMode.Light ? 0 : 1, "Light", "Dark"),
                Dropdown("UI skin", "The look of menus: panels, type and layout.", 0, UiSkinLoader.DefaultName),
                Slider("Background dim", "Darkens the map background during play.", 80, 0, 100, "80%"),
                Slider("Song select dim", "Darkens the map background on song select.", 50, 0, 100, "50%")
            }),
            new Section("Skin", "Key shapes and the skin you play with.", new Item[]
            {
                Dropdown("Active skin", "The skin that colors keys, notes and judgments.", 0, PresetSkinNames),
                Dropdown("Key shape", "The outline of every key.", 1, "Circle", "Rounded square", "Heart", "Star", "Hexagon", "Diamond", "Triangle", "Upside-down triangle", "Square"),
                ButtonRow("Edit skin", "Open the skin editor for the active skin.", "Edit skin…"),
                ButtonRow("Import skin", "Add a Rhythm Typer skin from an .rts file.", "Import .rts skin…")
            }),
            new Section("Keyboard", "Where keys sit, their size and their opacity.", new Item[]
            {
                Dropdown("Layout", "Which character each key position needs and shows.", 0, "QWERTY"),
                Slider("Key size", "Size of each key.", 1f, 0.2f, 3f, "1.00×"),
                Slider("Key spacing", "Gap between keys in a row.", 1f, 0.2f, 3f, "1.00×"),
                Slider("Row spacing", "Gap between rows.", 1f, 0.2f, 3f, "1.00×"),
                new Setting("Offset X / Y", "Moves the whole keyboard: left-right, then up-down.", new MiniSlidersControl(new[] { (0.5f, "0 px"), (0.5f, "0 px") })),
                Slider("Split", "Splits the keyboard into two halves with this gap.", 0, 0, 200, "0 px"),
                Slider("Label size", "Size of the letters on keys.", 32, 10, 50, "32 px"),
                Slider("Unpressed key opacity", "Opacity of keys that are not pressed.", 100, 0, 100, "100%")
            }),
            new Section("Gameplay", "How notes approach, fade and react.", new Item[]
            {
                Toggle("Instant pause", "Esc pauses as soon as it is pressed.", false),
                Slider("Hold to pause", "How long Esc must be held.", 500, 0, 5000, "0.5 s"),
                Slider("Hold to retry", "How long ` must be held.", 500, 0, 5000, "0.5 s"),
                new Heading("Approach"),
                Slider("Approach time", "How long a note takes to reach its key.", 1300, 200, 10000, "1300 ms"),
                Toggle("Reverse approach", "Play the approach indicator backwards.", false),
                Toggle("Mixed approach", "Reverses hold notes only. Turns Combined approach off.", false),
                Toggle("Combined approach", "Shows normal and reversed indicators together. Turns Mixed approach off.", true),
                Slider("Approach start scale", "How large the indicator is when it appears.", 3f, 1f, 30f, "3.0×"),
                Dropdown("Approach easing", "The curve the indicator follows while closing in.", 0,
                    "Linear", "Cubic in", "Cubic out", "Cubic in-out", "Expo in", "Expo out", "Expo in-out", "Bounce out", "Back out", "Metronome"),
                new Heading("Notes"),
                Slider("Note fade in", "Time a note takes to appear.", 300, 0, 10000, "300 ms"),
                Slider("Note fade out", "Time a note takes to disappear after a hit.", 150, 0, 1000, "150 ms"),
                Toggle("Hidden approach", "Approach indicators fade out before reaching the key.", false),
                Slider("Hidden fade point", "How close to the key the indicator starts to fade. Needs Hidden approach.", 70, 10, 100, "70%", enabled: false),
                new Heading("Feedback"),
                Toggle("Key press animation", "Keys dip when pressed.", true),
                Slider("Key press glow", "Glow around a pressed key.", 30, 0, 100, "30"),
                Slider("Hit glow", "Glow when a note is hit.", 80, 0, 100, "80"),
                Toggle("Particles", "Particle effects when a note is hit.", true),
                Toggle("Hide perfect judgments", "Hide the marvelous and perfect judgment text.", false),
                Toggle("Show marvelous", "Show the marvelous judgment text.", false),
                new Heading("Typing"),
                Slider("Typing section fade", "How long typing sections fade in and out.", 200, 0, 2000, "200 ms"),
                Toggle("Caps lock indicator", "Shows when Caps Lock is on during typing sections.", false)
            }),
            new Section("Note coloring", "Colors that show each note's beat.", new Item[]
            {
                Toggle("Snap coloring", "Color notes by their position in the beat.", true),
                Dropdown("Snap mode", "How a note's beat is chosen: nearest, forward, or on the map's global grid.", 0, "Nearest", "Forward", "Global"),
                Toggle("Hold note snap coloring", "Color hold note rings by snap too.", true),
                new Setting("Snap colors", "One color for each beat division.", new SwatchesControl(new[]
                {
                    ("1/1", "#ff4444"), ("1/2", "#6666ff"), ("1/3", "#cc44cc"), ("1/4", "#ffff44"),
                    ("1/6", "#cc44cc"), ("1/8", "#ff8844"), ("1/12", "#44ffff"), ("1/16", "#44ff44")
                })),
                new Setting("Simultaneous notes", "Give notes hit at the same time their own color.", new ToggleSwatchControl(true, "#FFD700")),
                Toggle("Ignore holds", "Holds do not count as simultaneous notes.", false)
            }),
            new Section("Audio", "Volume of each sound group.", new Item[]
            {
                Slider("Master", "Overall volume.", 100, 0, 100, "100%"),
                Slider("Music", "Volume of the map's music.", 50, 0, 100, "50%"),
                Slider("Hitsounds", "Volume of hit sounds.", 100, 0, 100, "100%"),
                Slider("Buttons", "Volume of menu clicks.", 100, 0, 100, "100%")
            }),
            new Section("Timing", "Offsets, delays and judging.", new Item[]
            {
                Slider("Audio offset", "Shifts the music against the notes.", 0, -1000, 1000, "0 ms"),
                Slider("Visual offset", "Shifts the notes against the music.", 0, -1000, 1000, "0 ms"),
                Slider("Release offset", "Added to the audio offset when judging hold releases.", 0, 0, 100, "0 ms"),
                Slider("Initial delay", "Wait before a map starts.", 1500, 0, 3000, "1.5 s"),
                Slider("Retry delay", "Wait before a retry starts.", 1500, 0, 3000, "1.5 s"),
                Dropdown("Judge", "How strict hit timing is in RhythmTyper.", 0, "Judge 4 (standard)", "Judge 5", "Judge 6", "Judge 7", "Judge 8", "Judge 9")
            }),
            new Section("Display", "Window and frame rate.", new Item[]
            {
                Dropdown("Window mode", "How the game window is shown.", 0, "Windowed", "Borderless", "Fullscreen"),
                Dropdown("Frame limit", "Draws one frame for each screen refresh.", 0, "VSync", "2x (480 FPS)", "4x (960 FPS)", "8x (1920 FPS)", "Unlimited"),
                Toggle("Show FPS", "Show the frame rate in a corner of the screen.", true)
            }),
            new Section("Ratings", "Which ratings the game shows.", new Item[]
            {
                Toggle("Official star rating & pp", "Off: Rhythm Rating (RR) and Rhythm Score (RS).", false)
            }),
            new Section("Import", "Bring settings over from Rhythm Typer.", new Item[]
            {
                ButtonRow("Rhythm Typer settings", "Choose a settings file exported from Rhythm Typer.", "Import Rhythm Typer settings…")
            }),
            new Section("Developer", "Tools for skin and UI work.", new Item[]
            {
                Toggle("Contrast & readability checks", "Lists low-contrast colors and text under 14 px in the skin gallery.", false)
            })
        };

        private static bool Matches(Setting setting, string query) =>
            setting.Label.Contains(query, StringComparison.OrdinalIgnoreCase) || setting.Description.Contains(query, StringComparison.OrdinalIgnoreCase);

        private static IEnumerable<Setting> SettingsOf(Section section) => section.Items.OfType<Setting>();

        private static IReadOnlyList<(string Key, string Label)> HintsOf(Scene scene)
        {
            if (scene.Rows.OpenDropdown != null) return new[] { ("Esc", "Close"), ("↑↓", "Choose"), ("Enter", "Select") };
            if (scene.Import != ImportOutcome.None) return new[] { ("Esc", "Back"), ("Ctrl+Tab", "Next section"), ("Enter", "Choose file") };
            if (scene.Rows.Query.Length > 0) return new[] { ("Esc", "Clear search"), ("↑↓", "Select result"), ("Enter", "Go to setting"), ("Ctrl+Tab", "Next section") };
            return new[] { ("Esc", "Back"), ("Ctrl+Tab", "Next section"), ("↑↓", "Select setting"), ("←→", "Adjust"), ("Enter", "Open or toggle") };
        }

        // ---------------------------------------------------------------- screen

        /// <summary>Draws the settings mock in <paramref name="state"/> over <paramref name="song"/>'s themed backdrop.</summary>
        /// <param name="mode">The menu theme the Menu theme dropdown shows as chosen.</param>
        public static void Draw(VeldridRenderer renderer, Func<PreviewChart, UiSkin> skinFor, PreviewChart song, ThemeMode mode, SettingsMockState state, UiImageCache? images, float width, float height) =>
            DrawScene(renderer, skinFor, song, mode, SceneOf(state), images, width, height);

        /// <summary>
        /// The mock with a search for <paramref name="query"/> and the row focus on <paramref name="focusedRow"/>, so the
        /// focus wash and the match washes lie on each other (for the interface audits).
        /// </summary>
        public static void DrawSearch(VeldridRenderer renderer, Func<PreviewChart, UiSkin> skinFor, PreviewChart song, ThemeMode mode, string query, string focusedRow, UiImageCache? images, float width, float height) =>
            DrawScene(renderer, skinFor, song, mode, new Scene("", new(focusedRow, query, null, -1, null), ImportOutcome.None), images, width, height);

        private static void DrawScene(VeldridRenderer renderer, Func<PreviewChart, UiSkin> skinFor, PreviewChart song, ThemeMode mode, Scene scene, UiImageCache? images, float width, float height)
        {
            var skin = skinFor(song);
            var p = new UiPainter(renderer, skin, images);
            var c = skin.Colours;
            var sections = Sections(mode);
            string query = scene.Rows.Query;
            bool searching = query.Length > 0;
            float margin = skin.Shape.Margin;
            float gap = skin.Shape.Gap;
            int total = sections.Sum(s => SettingsOf(s).Count());

            p.Fill(new RectangleF(0, 0, width, height), c.Background);
            p.Backdrop(song.BackgroundPath, width, height);

            // ---- top bar, search box and hints share the song select's geometry
            var topbar = new RectangleF(margin, margin, width - margin * 2, 48f);
            Topbar(p, topbar, "Settings");

            var search = new RectangleF(margin, topbar.Bottom + gap, width - margin * 2, 50f);
            SearchBox(p, search, query, "Search settings");

            var hints = new RectangleF(margin, height - margin - 30f, width - margin * 2, 30f);
            Hints(p, hints, HintsOf(scene), $"{total} settings");

            float middleTop = search.Bottom + p.PanelDepth(true) + gap * 1.5f;
            float middleBottom = hints.Y - gap * 1.5f;

            // ---- section rail
            var matchCounts = sections.ToDictionary(s => s.Name, s => searching ? SettingsOf(s).Count(x => Matches(x, query)) : 0);
            Rail(p, margin, middleTop, sections
                .Select(s => new RailTab(s.Name, !searching && s.Name == scene.Section, matchCounts[s.Name], searching && matchCounts[s.Name] > 0))
                .ToList());

            // ---- content panel
            float panelX = margin + RailWidth + gap * 2f;
            var panel = new RectangleF(panelX, middleTop, width - margin - panelX, middleBottom - middleTop - p.PanelDepth());
            p.Panel(panel);

            var shown = searching ? null : sections.First(s => s.Name == scene.Section);
            var items = new List<Item>();
            string title, blurb;
            if (shown != null)
            {
                items.AddRange(shown.Items);
                title = shown.Name;
                blurb = shown.Blurb;
            }
            else
            {
                int matchTotal = matchCounts.Values.Sum();
                int matchSections = matchCounts.Values.Count(n => n > 0);
                foreach (var section in sections)
                {
                    var found = SettingsOf(section).Where(x => Matches(x, query)).ToList();
                    if (found.Count == 0) continue;
                    items.Add(new Heading($"{section.Name}  ·  {found.Count}"));
                    items.AddRange(found);
                }
                title = "Search results";
                blurb = $"{matchTotal} settings match \"{query}\" in {matchSections} sections.";
            }

            var layout = DrawRows(p, panel, PanelHeader(p, panel, title, blurb), items, scene.Rows, hints.Y - 8f);

            if (scene.Import != ImportOutcome.None)
                StatusCard(p, new RectangleF(panel.X + 36f, layout.ListTop + layout.ContentHeight + 24f, panel.Width - 72f, 72f),
                    scene.Import == ImportOutcome.Failed,
                    scene.Import == ImportOutcome.Failed ? "This file is not a Rhythm Typer settings export" : "Import finished");
        }
    }
}
