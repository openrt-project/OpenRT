using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Rating;
using OpenRT.Skinning;

namespace OpenRT.UI.Kit
{
    /// <summary>How a skin draws its panels.</summary>
    [JsonConverter(typeof(StringEnumConverter), typeof(Newtonsoft.Json.Serialization.CamelCaseNamingStrategy))]
    public enum SurfaceStyle
    {
        /// <summary>Solid cards with a faint edge and a soft shadow.</summary>
        Solid,

        /// <summary>Raised keycaps: a top face over a darker lip, with a highlight along the top edge.</summary>
        Keycap,

        /// <summary>No fills: 1 px lines on the background.</summary>
        Hairline,

        /// <summary>Flat colour blocks.</summary>
        Flat
    }

    public class UiColours
    {
        [JsonProperty("background")] public Colour4 Background { get; set; } = Colour4.FromHex("#0B0C10");
        [JsonProperty("surface")] public Colour4 Surface { get; set; } = Colour4.FromHex("#15171D");
        [JsonProperty("raised")] public Colour4 Raised { get; set; } = Colour4.FromHex("#1D2028");
        [JsonProperty("edge")] public Colour4 Edge { get; set; } = new(1f, 1f, 1f, 0.07f);
        [JsonProperty("lip")] public Colour4 Lip { get; set; } = Colour4.FromHex("#0B0C10");
        [JsonProperty("text")] public Colour4 Text { get; set; } = Colour4.FromHex("#F2F3F7");
        [JsonProperty("muted")] public Colour4 Muted { get; set; } = Colour4.FromHex("#9CA1AD");
        [JsonProperty("faint")] public Colour4 Faint { get; set; } = Colour4.FromHex("#848891");
        [JsonProperty("accent")] public Colour4 Accent { get; set; } = Colour4.FromHex(DefaultColours.AccentDark);
        [JsonProperty("onAccent")] public Colour4 OnAccent { get; set; } = Colour4.Black;
        [JsonProperty("danger")] public Colour4 Danger { get; set; } = Colour4.FromHex("#FF5C6C");

        /// <summary>The light catching a keycap's top edge.</summary>
        [JsonProperty("highlight")] public Colour4 Highlight { get; set; } = new(1f, 1f, 1f, 0.85f);

        /// <summary>Text drawn straight on the background (top bar, key hints), which may be a dimmed song image.</summary>
        [JsonProperty("onBackdrop")] public Colour4 OnBackdrop { get; set; } = Colour4.FromHex("#F2F3F7");
        [JsonProperty("onBackdropMuted")] public Colour4 OnBackdropMuted { get; set; } = Colour4.FromHex("#9CA1AD");

        /// <summary>
        /// The accent as the dark theme shows it, for the dark surfaces a light theme still has: lane previews, the dimmed
        /// song art, the playfield. Set by <see cref="UiSkin.Themed"/>; <see cref="Accent"/> stands in where it is null.
        /// </summary>
        [JsonIgnore]
        public Colour4? AccentOnDark { get; set; }

        /// <summary>
        /// The accent for a line or text on <paramref name="surface"/> (opaque): the dark theme's step on a dark surface,
        /// shaded further where it still falls short of <paramref name="minimum"/>. Text passes
        /// <see cref="UiContrastCheck.NormalText"/>; lines and shapes keep the default.
        /// </summary>
        public Colour4 AccentOn(Colour4 surface, double minimum = UiContrastCheck.LargeTextAndShapes)
        {
            bool dark = UiColourMath.ContrastText(surface) == Colour4.White;
            return UiColourMath.ReadableOn(dark ? AccentOnDark ?? Accent : Accent, minimum, surface);
        }

        /// <summary>
        /// The accent washed over <paramref name="face"/> at <paramref name="alpha"/> behind <paramref name="text"/>
        /// (see <see cref="UiColourMath.Wash"/>).
        /// </summary>
        public Colour4 AccentWash(Colour4 face, float alpha, Colour4 text) => UiColourMath.Wash(Accent, face, alpha, text);

        public UiColours Copy() => (UiColours)MemberwiseClone();
    }

    [JsonConverter(typeof(StringEnumConverter), typeof(Newtonsoft.Json.Serialization.CamelCaseNamingStrategy))]
    public enum ThemeMode
    {
        Light,
        Dark
    }

    /// <summary>Where the accent colour comes from.</summary>
    [JsonConverter(typeof(StringEnumConverter), typeof(Newtonsoft.Json.Serialization.CamelCaseNamingStrategy))]
    public enum AccentSource
    {
        /// <summary>One of the skin's named presets (the skin's own accent when the name is unknown).</summary>
        Preset,

        /// <summary>A colour the player picked.</summary>
        Custom,

        /// <summary>The selected song's art, changing as the selection changes.</summary>
        Song
    }

    /// <summary>The player's appearance choices, applied on top of a skin.</summary>
    public class UiPreferences
    {
        [JsonProperty("mode")] public ThemeMode Mode { get; set; } = ThemeMode.Light;
        [JsonProperty("accent")] public AccentSource Accent { get; set; } = AccentSource.Preset;
        [JsonProperty("preset")] public string Preset { get; set; } = "";
        [JsonProperty("custom")] public Colour4 Custom { get; set; } = Colour4.FromHex(DefaultColours.AccentLight);

        /// <summary>Wait after a change before the accent starts blending (scrolling past maps does not flicker).</summary>
        [JsonProperty("accentCooldownMs")] public double AccentCooldownMs { get; set; } = 300.0;
        [JsonProperty("accentTransitionMs")] public double AccentTransitionMs { get; set; } = 450.0;

        /// <summary>The player's choices for the settings skins offer: skin name → setting key → choice key.</summary>
        [JsonProperty("skinSettings")] public Dictionary<string, Dictionary<string, string>> SkinSettings { get; set; } = new();

        /// <summary>The choices made for <paramref name="skinName"/>'s settings (empty when none were made).</summary>
        public IReadOnlyDictionary<string, string> ChoicesFor(string skinName) =>
            SkinSettings.TryGetValue(skinName, out var choices) ? choices : new Dictionary<string, string>();
    }

    /// <summary>One choice of a skin setting: its label and the skin values it sets.</summary>
    public class UiSkinChoice
    {
        [JsonProperty("label")] public string Label { get; set; } = "";

        /// <summary>Skin values laid over the skin when this choice is picked, written like a skin file.</summary>
        [JsonProperty("patch")] public JObject Patch { get; set; } = new();
    }

    /// <summary>A setting a skin offers the player, such as its song row style: one choice from a list.</summary>
    public class UiSkinSetting
    {
        [JsonProperty("label")] public string Label { get; set; } = "";

        /// <summary>The choice used until the player picks one.</summary>
        [JsonProperty("default")] public string Default { get; set; } = "";

        /// <summary>The choices by key, in the order the skin lists them.</summary>
        [JsonProperty("choices", ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public Dictionary<string, UiSkinChoice> Choices { get; set; } = new();

        /// <summary><paramref name="chosen"/> when it is one of the choices, otherwise the default.</summary>
        public string ChoiceOrDefault(string? chosen) => chosen != null && Choices.ContainsKey(chosen) ? chosen : Default;
    }

    /// <summary>The selected song's background image behind the screen.</summary>
    public class UiBackdrop
    {
        [JsonProperty("show")] public bool Show { get; set; }

        /// <summary>Opacity of the colour laid over the image, 0 (none) to 1 (image hidden).</summary>
        [JsonProperty("dim")] public float Dim { get; set; } = 0.6f;

        /// <summary>Blur radius in pixels of the 480×270 copy the backdrop is drawn from.</summary>
        [JsonProperty("blur")] public float Blur { get; set; } = 6f;

        [JsonProperty("colour")] public Colour4 Colour { get; set; } = Colour4.Black;
    }

    /// <summary>How song list rows show their map.</summary>
    [JsonConverter(typeof(StringEnumConverter), typeof(Newtonsoft.Json.Serialization.CamelCaseNamingStrategy))]
    public enum ListStyle
    {
        /// <summary>The title's first letter on the art colour.</summary>
        Letter,

        /// <summary>A small thumbnail of the background image.</summary>
        Thumbnail,

        /// <summary>The background image across the whole row under a shade (see <see cref="UiRowArt"/>).</summary>
        Cover,

        /// <summary>The panel's own colour on the left, fading into the art on the right.</summary>
        Banner,

        /// <summary>Compact thumbnail rows; the selected row grows and shows its art as a cover.</summary>
        Spotlight
    }

    /// <summary>What the shade over row art is mixed from.</summary>
    [JsonConverter(typeof(StringEnumConverter), typeof(Newtonsoft.Json.Serialization.CamelCaseNamingStrategy))]
    public enum ShadeTone
    {
        Black,

        /// <summary>A deep tone of the art's own colour, so the shade reads as part of the picture.</summary>
        Art,

        /// <summary>The panel's fill colour; text keeps the skin's panel text colours.</summary>
        Surface
    }

    /// <summary>How map art is laid into song rows for the cover, banner and spotlight list styles.</summary>
    public class UiRowArt
    {
        /// <summary>
        /// Shade opacity across the row, left to right, as [position, opacity] pairs with positions from 0 to 1;
        /// opacity is interpolated linearly between pairs and held past the ends.
        /// </summary>
        // Replace: Json.NET otherwise appends a skin's pairs to the default ones.
        [JsonProperty("shade", ObjectCreationHandling = ObjectCreationHandling.Replace)] public List<float[]> Shade { get; set; } = new() { new[] { 0f, 0.5f }, new[] { 0.4f, 0.5f }, new[] { 0.6f, 0.3f }, new[] { 1f, 0.2f } };

        [JsonProperty("tone")] public ShadeTone Tone { get; set; } = ShadeTone.Black;

        /// <summary>How far the shade's edges lean, as a horizontal shift per unit of row height (0 upright).</summary>
        [JsonProperty("slant")] public float Slant { get; set; }

        /// <summary>Blur (sigma in pixels) of the art under the shade, fading out where the shade does; 0 keeps it sharp.</summary>
        [JsonProperty("blur")] public float Blur { get; set; }

        /// <summary>The share of a banner row's width, from the right, that shows art; the rest is the panel's face.</summary>
        [JsonProperty("width")] public float Width { get; set; } = 1f;

        /// <summary>Where the crop is centred, as a fraction of the image's height (subjects usually sit above the middle).</summary>
        [JsonProperty("focus")] public float Focus { get; set; } = 0.4f;

        /// <summary>Art brightness on rows that are not selected (1 unchanged).</summary>
        [JsonProperty("inactiveBrightness")] public float InactiveBrightness { get; set; } = 1f;

        /// <summary>The selected row has an accent glow around it and an accent wash from the right.</summary>
        [JsonProperty("glow")] public bool Glow { get; set; }

        /// <summary>Rows that are not selected are indented by this many pixels, so the selected row stands out to the left.</summary>
        [JsonProperty("indent")] public float Indent { get; set; }

        [JsonProperty("textShadow")] public bool TextShadow { get; set; } = true;

        [JsonProperty("height")] public float Height { get; set; } = 96f;

        /// <summary>The selected row's height (spotlight rows); 0 means <see cref="Height"/>.</summary>
        [JsonProperty("activeHeight")] public float ActiveHeight { get; set; }

        /// <summary>What makes these values unusable for drawing, or null when they are fine.</summary>
        public string? Problem() =>
            Shade == null || Shade.Exists(s => s == null || s.Length != 2) ? "rowArt.shade must be a list of [position, opacity] pairs" : null;

        /// <summary>The shade opacity at <paramref name="position"/> (0 left edge, 1 right edge).</summary>
        public float ShadeAt(float position)
        {
            if (Shade.Count == 0) return 0f;
            if (position <= Shade[0][0]) return Shade[0][1];
            for (int i = 1; i < Shade.Count; i++)
            {
                if (position <= Shade[i][0])
                {
                    float span = Shade[i][0] - Shade[i - 1][0];
                    float t = span <= 0f ? 1f : (position - Shade[i - 1][0]) / span;
                    return Shade[i - 1][1] + (Shade[i][1] - Shade[i - 1][1]) * t;
                }
            }
            return Shade[^1][1];
        }
    }

    public class JudgementColours
    {
        /// <summary>The tier above perfect, which only the OpenRT ruleset awards.</summary>
        [JsonProperty("marvelous")] public Colour4 Marvelous { get; set; } = Colour4.FromHex(DefaultColours.Marvelous);
        [JsonProperty("perfect")] public Colour4 Perfect { get; set; } = Colour4.FromHex(DefaultColours.Perfect);
        [JsonProperty("great")] public Colour4 Great { get; set; } = Colour4.FromHex(DefaultColours.Great);
        [JsonProperty("good")] public Colour4 Good { get; set; } = Colour4.FromHex(DefaultColours.Good);
        [JsonProperty("bad")] public Colour4 Bad { get; set; } = Colour4.FromHex(DefaultColours.Bad);
        [JsonProperty("miss")] public Colour4 Miss { get; set; } = Colour4.FromHex(DefaultColours.Miss);
    }

    public class UiShape
    {
        [JsonProperty("style")] public SurfaceStyle Style { get; set; } = SurfaceStyle.Solid;
        [JsonProperty("radius")] public float Radius { get; set; } = 16f;
        [JsonProperty("gap")] public float Gap { get; set; } = 16f;

        /// <summary>Space between the window edge and the screen's content.</summary>
        [JsonProperty("margin")] public float Margin { get; set; } = 40f;
    }

    public class UiType
    {
        [JsonProperty("titleFace"), JsonConverter(typeof(StringEnumConverter), typeof(Newtonsoft.Json.Serialization.CamelCaseNamingStrategy))]
        public FontFace TitleFace { get; set; } = FontFace.Display;
        [JsonProperty("numberFace"), JsonConverter(typeof(StringEnumConverter), typeof(Newtonsoft.Json.Serialization.CamelCaseNamingStrategy))]
        public FontFace NumberFace { get; set; } = FontFace.Text;
        [JsonProperty("titleSize")] public float TitleSize { get; set; } = 60f;
        [JsonProperty("textSize")] public float TextSize { get; set; } = 17f;
        [JsonProperty("uppercaseLabels")] public bool UppercaseLabels { get; set; }
    }

    /// <summary>
    /// A UI skin: colours, shapes, type and the order of each screen's sections, loaded from a JSON file
    /// (Resources/UiSkins/&lt;name&gt;.json). A skin can extend another and override only what differs.
    /// </summary>
    public class UiSkin
    {
        [JsonProperty("name")] public string Name { get; set; } = "default";

        /// <summary>The skin whose values this one starts from.</summary>
        [JsonProperty("extends")] public string? Extends { get; set; }

        /// <summary>Derive background, surfaces and accent from the selected song's art (see <see cref="ForSong"/>).</summary>
        [JsonProperty("tintFromSong")] public bool TintFromSong { get; set; }

        /// <summary>Selected and primary panels are filled with the accent colour instead of outlined.</summary>
        [JsonProperty("accentFill")] public bool AccentFill { get; set; }

        [JsonProperty("listStyle")] public ListStyle ListStyle { get; set; } = ListStyle.Thumbnail;
        [JsonProperty("rowArt")] public UiRowArt RowArt { get; set; } = new();
        [JsonProperty("backdrop")] public UiBackdrop Backdrop { get; set; } = new();

        [JsonProperty("colors")] public UiColours Colours { get; set; } = new();

        /// <summary>The colours used in dark mode; light colours when the skin has none.</summary>
        [JsonProperty("dark")] public UiColours? Dark { get; set; }

        /// <summary>Named accents the player can choose between.</summary>
        [JsonProperty("accentPresets")] public Dictionary<string, Colour4> AccentPresets { get; set; } = new();
        [JsonProperty("judgements")] public JudgementColours Judgements { get; set; } = new();

        /// <summary>
        /// The judgment colours used in dark mode and on song-tinted panels; <see cref="Judgements"/> when the skin has none.
        /// A skin that sets judgment colours and no dark ones sets them for both (see <see cref="UiSkinLoader"/>).
        /// </summary>
        [JsonProperty("darkJudgements")] public JudgementColours? DarkJudgements { get; set; }
        [JsonProperty("shape")] public UiShape Shape { get; set; } = new();
        [JsonProperty("type")] public UiType Type { get; set; } = new();
        [JsonProperty("layouts")] public Dictionary<string, ScreenLayout> Layouts { get; set; } = new();

        /// <summary>Settings the skin offers the player; each choice patches the skin (see UiSkinLoader.ApplySettings).</summary>
        [JsonProperty("settings")] public Dictionary<string, UiSkinSetting> Settings { get; set; } = new();

        public static readonly string[] ScreenNames = { "songSelect", "results", "hud" };

        /// <summary>The built-in skin every other skin starts from, with every screen's default layout spelled out.</summary>
        public static UiSkin CreateDefault()
        {
            var skin = new UiSkin { Name = "default" };
            foreach (var screen in ScreenNames) skin.Layouts[screen] = ScreenLayout.Default(screen);
            return skin;
        }

        public string Label(string text) => Type.UppercaseLabels ? text.ToUpperInvariant() : text;

        public UiColours ModeColours(ThemeMode mode) => mode == ThemeMode.Dark && Dark != null ? Dark : Colours;

        public JudgementColours ModeJudgements(ThemeMode mode) =>
            mode == ThemeMode.Dark && Dark != null && DarkJudgements != null ? DarkJudgements : Judgements;

        /// <summary>The accent <paramref name="preferences"/> ask for, before any transition.</summary>
        public Colour4 AccentFor(UiPreferences preferences, Colour4? songColour)
        {
            return preferences.Accent switch
            {
                AccentSource.Custom => StepFor(preferences.Custom, preferences.Mode),
                AccentSource.Song when songColour.HasValue => UiColourMath.AsAccent(songColour.Value),
                AccentSource.Preset when AccentPresets.TryGetValue(preferences.Preset, out var preset) => StepFor(preset, preferences.Mode),
                _ => ModeColours(preferences.Mode).Accent
            };
        }

        /// <summary>
        /// The step of a colour the player chose that reads in <paramref name="mode"/>. The skin's own accent comes in the
        /// pair the skin states; any other colour is kept where it reads and shaded where it does not.
        /// </summary>
        private Colour4 StepFor(Colour4 chosen, ThemeMode mode)
        {
            var colours = ModeColours(mode);
            if (chosen == Colours.Accent || (Dark != null && chosen == Dark.Accent)) return colours.Accent;
            return UiColourMath.ReadableOn(chosen, UiContrastCheck.LargeTextAndShapes, colours.Surface, colours.Raised);
        }

        /// <summary>
        /// The name of the judgment Bad or Miss when the accent <paramref name="preferences"/> ask for looks like its colour in
        /// either theme, the nearer of the two; null otherwise. Only those two can pass for a mistake, so an accent near another
        /// judgment's colour is no concern.
        /// </summary>
        public string? MistakeLookalike(UiPreferences preferences)
        {
            // In Oklab a red-orange is about 0.06 from the miss red and a magenta 0.09 from the bad pink, while the purple
            // accent is at least 0.15 from both.
            const float close = 0.1f;
            string? nearest = null;
            float nearestDistance = close;
            foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark })
            {
                var shown = AccentFor(new UiPreferences { Mode = mode, Accent = preferences.Accent, Preset = preferences.Preset, Custom = preferences.Custom }, null);
                var j = ModeJudgements(mode);
                foreach (var (name, colour) in new[] { (Texts.Common.FifthTier(), j.Bad), (Texts.Common.SixthTier(), j.Miss) })
                {
                    float distance = UiColourMath.PerceptualDistance(shown, colour);
                    if (distance >= nearestDistance) continue;
                    nearest = name;
                    nearestDistance = distance;
                }
            }
            return nearest;
        }

        /// <summary>
        /// This skin in <paramref name="mode"/> with <paramref name="accent"/> as its accent, and accent text
        /// chosen to stay readable on it. A song-tinted skin keeps its own colours.
        /// </summary>
        /// <param name="accentOnDark">
        /// The same choice as the dark theme shows it (<see cref="UiColours.AccentOnDark"/>); worked out from
        /// <paramref name="accent"/> when null, which loses what a shade for light panels took away.
        /// </param>
        public UiSkin Themed(ThemeMode mode, Colour4 accent, Colour4? accentOnDark = null)
        {
            if (TintFromSong) return this;
            var themed = (UiSkin)MemberwiseClone();
            themed.Colours = ModeColours(mode).Copy();
            themed.Colours.Accent = accent;
            themed.Colours.OnAccent = UiColourMath.ContrastText(accent);
            themed.Colours.AccentOnDark = accentOnDark ?? StepFor(accent, ThemeMode.Dark);
            themed.Judgements = ModeJudgements(mode);
            return themed;
        }

        /// <summary>The layout of <paramref name="screen"/>, or its built-in default when the skin has none.</summary>
        public ScreenLayout Layout(string screen) =>
            Layouts.TryGetValue(screen, out var layout) ? layout : ScreenLayout.Default(screen);

        /// <summary>
        /// This skin for a song whose art has the colour <paramref name="artColour"/>: with
        /// <see cref="TintFromSong"/>, background, surfaces, text and accent are mixed from it; otherwise unchanged.
        /// </summary>
        public UiSkin ForSong(Colour4? artColour)
        {
            if (!TintFromSong || artColour == null) return this;

            var tint = artColour.Value;
            var black = new Colour4(0.02f, 0.02f, 0.03f, 1f);
            var white = Colour4.White;
            var tinted = (UiSkin)MemberwiseClone();
            // Song-tinted panels are dark whatever the player's theme.
            tinted.Judgements = DarkJudgements ?? Judgements;
            tinted.Colours = new UiColours
            {
                Background = Colour4.Lerp(black, tint, 0.13f),
                Surface = Colour4.Lerp(black, tint, 0.22f),
                Raised = Colour4.Lerp(black, tint, 0.32f),
                Edge = tint.MultiplyAlpha(0.22f),
                Lip = Colour4.Lerp(black, tint, 0.08f),
                Text = Colour4.Lerp(white, tint, 0.05f),
                Muted = Colour4.Lerp(white, tint, 0.45f).MultiplyAlpha(0.85f),
                Faint = Colour4.Lerp(white, tint, 0.6f).MultiplyAlpha(0.45f),
                Accent = Colour4.Lerp(tint, white, 0.12f),
                OnAccent = Colour4.Lerp(black, tint, 0.1f),
                Danger = Colours.Danger,
                OnBackdrop = Colour4.Lerp(white, tint, 0.05f),
                OnBackdropMuted = Colour4.Lerp(white, tint, 0.45f).MultiplyAlpha(0.85f)
            };
            return tinted;
        }

        /// <summary>A star rating's colour on a shared scale: easy blue through green, yellow and red to hard violet.</summary>
        public static Colour4 DifficultyColour(double stars)
        {
            var stops = new (double Stars, string Hex)[]
            {
                (1.0, "#4FA8FF"), (2.5, "#4FD1C5"), (3.5, "#7BE495"), (4.5, "#F5D76E"),
                (5.5, "#F5A35C"), (6.5, "#FF5C6C"), (7.5, "#C86BFA"), (9.0, "#7B61FF")
            };
            if (stars <= stops[0].Stars) return Colour4.FromHex(stops[0].Hex);
            for (int i = 1; i < stops.Length; i++)
            {
                if (stars <= stops[i].Stars)
                {
                    float t = (float)((stars - stops[i - 1].Stars) / (stops[i].Stars - stops[i - 1].Stars));
                    return Colour4.Lerp(Colour4.FromHex(stops[i - 1].Hex), Colour4.FromHex(stops[i].Hex), t);
                }
            }
            return Colour4.FromHex(stops[^1].Hex);
        }

        // Rhythm Rating bands: one colour per five levels, the last for everything from level 40 up.
        private static readonly Colour4[] RhythmRatingTiers = new[]
        {
            "#10B981", "#22D3EE", "#60A5FA", "#818CF8", "#C084FC", "#F472B6", "#F87171", "#FBBF24", "#F5F5F5"
        }.Select(Colour4.FromHex).ToArray();

        private const int RhythmRatingTierSize = 5;

        /// <summary>A Rhythm Rating's colour: bands of five levels, green for the lowest through blue, violet, pink and amber to white from level 40.</summary>
        public static Colour4 RhythmRatingColour(double rr)
        {
            int level = double.IsFinite(rr) ? (int)Math.Floor(rr) : 0;
            int tier = Math.Clamp(level / RhythmRatingTierSize, 0, RhythmRatingTiers.Length - 1);
            return RhythmRatingTiers[tier];
        }

        /// <summary>
        /// The colour of a shown rating: its band on the scale of its kind when it has a value, and a neutral grey while it is
        /// pending or has none.
        /// </summary>
        public static Colour4 RatingColour(ShownRating rating) => rating.State switch
        {
            ShownState.Rated when rating.Kind == RatingKind.Rhythm => RhythmRatingColour(rating.Value),
            ShownState.Rated => DifficultyColour(rating.Value),
            _ => Colour4.FromHex("#8A8F98")
        };
    }
}
