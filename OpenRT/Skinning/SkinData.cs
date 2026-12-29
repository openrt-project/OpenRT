using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using Newtonsoft.Json;
using OpenRT.Framework.Graphics;

namespace OpenRT.Skinning
{
    public class SkinData
    {
        [JsonProperty("name")]
        public string Name { get; set; } = "Default Skin";

        private string author = "OpenRT";
        private bool statesAuthor;
        private string? creator;

        [JsonProperty("author")]
        public string Author
        {
            get => author;
            set
            {
                author = value;
                statesAuthor = !string.IsNullOrEmpty(value);
            }
        }

        // Rhythm Typer's skin files name their maker "creator"; it is read when the file names no author.
        [JsonProperty("creator")]
        private string? Creator
        {
            set => creator = value;
        }

        [OnDeserialized]
        private void TakeCreatorAsAuthor(StreamingContext context)
        {
            if (!statesAuthor && !string.IsNullOrEmpty(creator)) author = creator;
        }

        [JsonProperty("version")]
        public string Version { get; set; } = "1.0";

        [JsonProperty("description")]
        public string Description { get; set; } = "";

        /// <summary>
        /// True for the skins OpenRT ships (<see cref="SkinManager"/>), whose keys keep OpenRT's own look; a skin read from a
        /// file never is. Not stored in skin files.
        /// </summary>
        [JsonIgnore]
        public bool IsBuiltIn { get; set; }

        /// <summary>
        /// True for the built-in OpenRT skins for typing and lanes, which draw their accent-coloured parts in the player's
        /// accent (<see cref="SkinManager.ApplyAccent"/>). Not stored in skin files.
        /// </summary>
        [JsonIgnore]
        public bool FollowsAccent { get; set; }

        [JsonProperty("colors")]
        public SkinColors Colors { get; set; } = new();

        [JsonProperty("keyboard")]
        public SkinKeyboard Keyboard { get; set; } = new();

        [JsonProperty("visual")]
        public SkinVisual Visual { get; set; } = new();

        [JsonProperty("keys")]
        public Dictionary<string, string> Keys { get; set; } = new();

        [JsonProperty("judgments")]
        public Dictionary<string, object> Judgments { get; set; } = new();

        [JsonProperty("sounds")]
        public Dictionary<string, string> Sounds { get; set; } = new();

        [JsonProperty("hitsounds")]
        public Dictionary<string, string> Hitsounds { get; set; } = new();

        /// <summary>
        /// Overrides the player's snap colouring switch while this skin is active, when set. Rhythm Typer reads it from the
        /// top level of an .rts skin.json, not from its colours.
        /// </summary>
        [JsonProperty("snapColoringEnabled")]
        public bool? SnapColoringEnabled { get; set; }

        /// <summary>
        /// The skin's snap table (divisor "1", "2", ... "16" to colour, plus the game's "relativeSnapMode" and
        /// "holdNoteSnapColoringEnabled" entries), used only when <see cref="SnapColoringEnabled"/> is set; without a table
        /// the game's default colours apply.
        /// </summary>
        [JsonProperty("snapColors")]
        public Dictionary<string, object>? SnapColors { get; set; }

        /// <summary>
        /// The divisions of <see cref="SnapColors"/> that the skin's <c>.orts</c> file does not name: the reader filled in
        /// RhythmTyper's default, while Mania takes its own.
        /// </summary>
        [JsonIgnore]
        public IReadOnlyCollection<string> SnapColorsUnnamed { get; set; } = Array.Empty<string>();

        /// <summary>Optional VSRG playfield styling; null for pure Typing skins.</summary>
        [JsonProperty("vsrg", NullValueHandling = NullValueHandling.Ignore)]
        public VsrgSkinData? Vsrg { get; set; }
    }

    public class SkinColors
    {
        // A setter runs only for a value a file or the code gives, so it also records that the skin states the colour.
        private string accentHex = "#8B5CF6";
        private string judgmentMarvelousHex = DefaultColours.Marvelous;
        private string judgment300Hex = "#34D399";
        private string judgment200Hex = "#38BDF8";
        private string judgment100Hex = "#60A5FA";
        private string judgment50Hex = "#FBBF24";
        private string judgmentMissHex = "#EF4444";

        /// <summary>Whether the skin names an accent, rather than leaving the default. Not stored in skin files.</summary>
        [JsonIgnore]
        public bool StatesAccent { get; set; }

        /// <summary>
        /// Which judgment tiers the skin names a colour for, bit 0 for Marvelous up to bit 5 for Miss. Not stored in skin files.
        /// </summary>
        [JsonIgnore]
        public int StatedJudgments { get; set; }

        /// <summary>
        /// The colour of <paramref name="tier"/> (0 Marvelous to 5 Miss) in a skin that names any judgment colour: its whole
        /// set, with the default where it leaves a tier out, as its judgment text shows them. Null when it names none.
        /// </summary>
        public string? StatedJudgmentHex(int tier) => StatedJudgments == 0 ? null : tier switch
        {
            0 => judgmentMarvelousHex,
            1 => judgment300Hex,
            2 => judgment200Hex,
            3 => judgment100Hex,
            4 => judgment50Hex,
            _ => judgmentMissHex
        };

        [JsonProperty("accent")]
        public string AccentHex
        {
            get => accentHex;
            set
            {
                accentHex = value;
                StatesAccent = value != null;
            }
        }

        [JsonProperty("background")]
        public string BackgroundHex { get; set; } = "#0D0E15";

        [JsonProperty("keyboardBackground")]
        public string KeyboardBackgroundHex { get; set; } = "#161824";

        [JsonProperty("keyDefault")]
        public string KeyDefaultHex { get; set; } = "#24273A";

        [JsonProperty("keyPressed")]
        public string KeyPressedHex { get; set; } = "#8B5CF6";

        [JsonProperty("noteDefault")]
        public string NoteDefaultHex { get; set; } = "#38BDF8";

        [JsonProperty("judgmentMarvelous")]
        public string JudgmentMarvelousHex
        {
            get => judgmentMarvelousHex;
            set => State(ref judgmentMarvelousHex, value, 0);
        }

        [JsonProperty("judgment300")]
        public string Judgment300Hex
        {
            get => judgment300Hex;
            set => State(ref judgment300Hex, value, 1);
        }

        [JsonProperty("judgment200")]
        public string Judgment200Hex
        {
            get => judgment200Hex;
            set => State(ref judgment200Hex, value, 2);
        }

        [JsonProperty("judgment100")]
        public string Judgment100Hex
        {
            get => judgment100Hex;
            set => State(ref judgment100Hex, value, 3);
        }

        [JsonProperty("judgment50")]
        public string Judgment50Hex
        {
            get => judgment50Hex;
            set => State(ref judgment50Hex, value, 4);
        }

        [JsonProperty("judgmentMiss")]
        public string JudgmentMissHex
        {
            get => judgmentMissHex;
            set => State(ref judgmentMissHex, value, 5);
        }

        private void State(ref string field, string value, int tier)
        {
            field = value;
            if (value != null) StatedJudgments |= 1 << tier;
        }

        [JsonProperty("keyColors")]
        public Dictionary<string, object> KeyColors { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonProperty("keyPressedColors")]
        public Dictionary<string, object> KeyPressedColors { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonProperty("keyBorderColors")]
        public Dictionary<string, object> KeyBorderColors { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonProperty("keyLabelColors")]
        public Dictionary<string, object> KeyLabelColors { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonProperty("keyApproachCircles")]
        public Dictionary<string, object> KeyApproachCircles { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonProperty("label")]
        public object? Label { get; set; }

        [JsonProperty("labelSize")]
        public float LabelSize { get; set; } = 24.0f;

        [JsonProperty("keyLabelEnabled")]
        public bool KeyLabelEnabled { get; set; } = true;

        [JsonProperty("keyLabelPressedColor")]
        public object? KeyLabelPressedColor { get; set; }

        [JsonProperty("keyBorderThickness")]
        public float KeyBorderThickness { get; set; } = 2.0f;

        /// <summary>The border of every key without its own entry in <see cref="KeyBorderColors"/> (Rhythm Typer's colors.border).</summary>
        [JsonProperty("border")]
        public object? Border { get; set; }

        [JsonProperty("approachCircle")]
        public object? ApproachCircle { get; set; }

        [JsonProperty("approachCircleThickness")]
        public float ApproachCircleThickness { get; set; } = 5.0f;

        [JsonProperty("holdNoteOpacity")]
        public float HoldNoteOpacity { get; set; } = 0.6f;

        [JsonProperty("noteOpacity")]
        public float NoteOpacity { get; set; } = 1.0f;

        // Rhythm Typer's custom-skin colours (its "customColors"; an .rts skin may also carry them). A skin with a
        // KeyColor draws every key from these, as the game's custom skin does; see NoteColours for the precedence.

        [JsonProperty("keyColor")]
        public object? KeyColor { get; set; }

        [JsonProperty("keyBorderColor")]
        public object? KeyBorderColor { get; set; }

        /// <summary>The pressed key's fill; a fully transparent colour turns the pressed look off.</summary>
        [JsonProperty("keyPressedColor")]
        public object? KeyPressedColor { get; set; }

        [JsonProperty("keyLabelColor")]
        public object? KeyLabelColor { get; set; }

        /// <summary>Label size in pixels at 1080p for custom-colour keys; pressed labels are 2 px larger.</summary>
        [JsonProperty("keyLabelSize")]
        public float? KeyLabelSize { get; set; }

        [JsonProperty("approachCircleColor")]
        public object? ApproachCircleColor { get; set; }

        [JsonProperty("holdNote")]
        public object? HoldNote { get; set; }

        [JsonProperty("holdNoteActive")]
        public object? HoldNoteActive { get; set; }

        [JsonProperty("holdNoteColor")]
        public object? HoldNoteColor { get; set; }

        [JsonProperty("holdNoteActiveColor")]
        public object? HoldNoteActiveColor { get; set; }

        [JsonProperty("holdNoteBorderColor")]
        public object? HoldNoteBorderColor { get; set; }

        [JsonProperty("keyHoldNotes")]
        public Dictionary<string, object> KeyHoldNotes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonProperty("keyHoldNotesActive")]
        public Dictionary<string, object> KeyHoldNotesActive { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Overrides the player's simultaneous-note colouring while this skin is active, when set.</summary>
        [JsonProperty("simultaneousNotesEnabled")]
        public bool? SimultaneousNotesEnabled { get; set; }

        [JsonProperty("ignoreSimultaneousForHoldNotes")]
        public bool? IgnoreSimultaneousForHoldNotes { get; set; }

        [JsonProperty("simultaneousNoteColor")]
        public object? SimultaneousNoteColor { get; set; }

        /// <summary>The hit glow of simultaneous notes; Rhythm Typer's editor sets it together with <see cref="SimultaneousNoteColor"/>. Nothing draws with it yet.</summary>
        [JsonProperty("simultaneousNoteGlowColor")]
        public object? SimultaneousNoteGlowColor { get; set; }

        /// <summary>The hold note outline width Rhythm Typer's editor sets together with <see cref="ApproachCircleThickness"/>; its drawing ignores it, and so does this game.</summary>
        [JsonProperty("holdNoteThickness")]
        public float? HoldNoteThickness { get; set; }

        // The typing box's look (see TypingSkinKeys). Every key is optional: one that is not set follows the UI theme.

        [JsonProperty(TypingSkinKeys.TextSize)]
        [JsonConverter(typeof(OptionalNumberConverter))]
        public float? TypingTextSize { get; set; }

        [JsonProperty(TypingSkinKeys.BackgroundColor)]
        public object? TypingBackgroundColor { get; set; }

        [JsonProperty(TypingSkinKeys.BorderColor)]
        public object? TypingBorderColor { get; set; }

        [JsonProperty(TypingSkinKeys.Padding)]
        [JsonConverter(typeof(OptionalNumberConverter))]
        public float? TypingPadding { get; set; }

        [JsonProperty(TypingSkinKeys.CorrectCharColor)]
        public object? CorrectCharColor { get; set; }

        [JsonProperty(TypingSkinKeys.IncorrectCharColor)]
        public object? IncorrectCharColor { get; set; }

        [JsonProperty(TypingSkinKeys.CurrentCharColor)]
        public object? TypingCurrentCharColor { get; set; }

        [JsonProperty(TypingSkinKeys.PendingCharColor)]
        public object? TypingPendingCharColor { get; set; }

        /// <summary>The soft light behind the character to type next, and the bar under it.</summary>
        [JsonProperty(TypingSkinKeys.GlowColor)]
        public object? TypingGlowColor { get; set; }

        [JsonProperty(TypingSkinKeys.TimeBarColor)]
        public object? TypingTimeBarColor { get; set; }

        [JsonProperty(TypingSkinKeys.TimeBarTrackColor)]
        public object? TypingTimeBarTrackColor { get; set; }

        /// <summary>Unsets every typing key, so the box follows the UI theme again.</summary>
        public void ClearTypingLook()
        {
            TypingTextSize = null;
            TypingPadding = null;
            TypingBackgroundColor = null;
            TypingBorderColor = null;
            CorrectCharColor = null;
            IncorrectCharColor = null;
            TypingCurrentCharColor = null;
            TypingPendingCharColor = null;
            TypingGlowColor = null;
            TypingTimeBarColor = null;
            TypingTimeBarTrackColor = null;
        }

        /// <summary>True when the skin draws keys from Rhythm Typer's custom-skin colours rather than per-key colours.</summary>
        [JsonIgnore]
        public bool UsesCustomColours => KeyColor != null;

        /// <summary>
        /// True when these colours were projected from an <c>.orts</c> package (<c>docs/formats/orts.md</c>), which resolves
        /// per-key overrides over base colours, suppresses the pressed look when <see cref="KeyPressedColor"/> is fully
        /// transparent, and applies <see cref="KeyLabelPressedSize"/>. Not stored in <c>.rts</c> files.
        /// </summary>
        [JsonIgnore]
        public bool UsesOrtsKeyLook { get; set; }

        /// <summary>
        /// Explicit pressed label size in pixels at 1080p for <c>.orts</c> skins; null means the rest label size plus 2 px.
        /// Not stored in <c>.rts</c> files.
        /// </summary>
        [JsonIgnore]
        public float? KeyLabelPressedSize { get; set; }

        // The accent is the fallback of every note colour lookup, so its parse is cached per hex string; a record keeps the
        // string and colour together, so the draw and update threads never read a mismatched pair.
        private sealed record ParsedColour(string Hex, Colour4 Colour);
        private ParsedColour? accent;

        public Colour4 Accent
        {
            get
            {
                string hex = AccentHex;
                var cached = accent;
                if (cached == null || !ReferenceEquals(cached.Hex, hex))
                {
                    cached = new ParsedColour(hex, Colour4.FromHex(hex));
                    accent = cached;
                }
                return cached.Colour;
            }
        }
        public Colour4 Background => Colour4.FromHex(BackgroundHex);
        public Colour4 KeyboardBackground => Colour4.FromHex(KeyboardBackgroundHex);
        public Colour4 KeyDefault => Colour4.FromHex(KeyDefaultHex);
        public Colour4 KeyPressed => Colour4.FromHex(KeyPressedHex);
        public Colour4 NoteDefault => Colour4.FromHex(NoteDefaultHex);
        public Colour4 JudgmentMarvelous => Colour4.FromHex(JudgmentMarvelousHex);
        public Colour4 Judgment300 => Colour4.FromHex(Judgment300Hex);
        public Colour4 Judgment200 => Colour4.FromHex(Judgment200Hex);
        public Colour4 Judgment100 => Colour4.FromHex(Judgment100Hex);
        public Colour4 Judgment50 => Colour4.FromHex(Judgment50Hex);
        public Colour4 JudgmentMiss => Colour4.FromHex(JudgmentMissHex);

        /// <summary>
        /// A key table's entry for <paramref name="key"/>, or null. A skin file names the space bar <c>" "</c> or
        /// <c>"space"</c>, and the game asks with either or with <c>"SPACE"</c>; <c>" "</c> wins.
        /// </summary>
        internal static object? KeyEntry(Dictionary<string, object> map, string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (key == " " || key.Equals("space", StringComparison.OrdinalIgnoreCase))
                return map.TryGetValue(" ", out var spaced) ? spaced : map.TryGetValue("space", out var named) ? named : null;
            return map.TryGetValue(key, out var value) ? value : null;
        }

        public Colour4 GetKeyColor(string key)
        {
            if (KeyEntry(KeyColors, key) is { } val)
            {
                return Colour4.FromObject(val, KeyDefault);
            }
            return KeyDefault;
        }

        public Colour4 GetKeyPressedColor(string key)
        {
            if (KeyEntry(KeyPressedColors, key) is { } val)
            {
                return Colour4.FromObject(val, KeyPressed);
            }
            return KeyPressed;
        }

        public Colour4 GetKeyBorderColor(string key)
        {
            var fallback = Colour4.FromObject(Border, new Colour4(0.35f, 0.35f, 0.45f, 0.85f));
            if (KeyEntry(KeyBorderColors, key) is { } val)
            {
                return Colour4.FromObject(val, fallback);
            }
            return fallback;
        }

        public Colour4 GetKeyLabelColor(string key, bool isPressed)
        {
            if (isPressed && KeyLabelPressedColor != null)
            {
                return Colour4.FromObject(KeyLabelPressedColor, Colour4.White);
            }
            if (KeyEntry(KeyLabelColors, key) is { } val)
            {
                return Colour4.FromObject(val, Colour4.White);
            }
            if (Label != null)
            {
                return Colour4.FromObject(Label, new Colour4(0.85f, 0.85f, 0.95f, 0.9f));
            }
            return isPressed ? Colour4.White : new Colour4(0.85f, 0.85f, 0.95f, 0.9f);
        }
    }

    public class SkinKeyboard
    {
        [JsonProperty("size")]
        public float Size { get; set; } = 1.0f;

        [JsonProperty("spacing")]
        public float Spacing { get; set; } = 1.0f;

        [JsonProperty("rowSpacing")]
        public float RowSpacing { get; set; } = 1.0f;

        [JsonProperty("offsetX")]
        public float OffsetX { get; set; } = 0.0f;

        [JsonProperty("offsetY")]
        public float OffsetY { get; set; } = 0.0f;

        [JsonProperty("rowOffsets")]
        public float[] RowOffsets { get; set; } = new float[] { 1.75f, 2.0f, 2.5f };

        [JsonProperty("split")]
        public float Split { get; set; } = 0.0f;

        [JsonProperty("layout")]
        public string Layout { get; set; } = "qwerty";

        [JsonProperty("urBarScale")]
        public float UrBarScale { get; set; } = 1.0f;
    }

    public class SkinVisual
    {
        [JsonProperty("shapeType")]
        public string ShapeType { get; set; } = "circle";

        [JsonProperty("particlesEnabled")]
        public bool ParticlesEnabled { get; set; } = true;

        [JsonProperty("keyPressAnimation")]
        public bool KeyPressAnimation { get; set; } = true;

        [JsonProperty("keyPressGlowIntensity")]
        public float KeyPressGlowIntensity { get; set; } = 30.0f;

        [JsonProperty("hitGlowIntensity")]
        public float HitGlowIntensity { get; set; } = 80.0f;

        /// <summary>
        /// The fragment shader's shape number for <see cref="ShapeType"/>. Keys, borders and approach indicators all
        /// draw with it, so every shape needs a real SDF (a plain quad cannot be outlined).
        /// </summary>
        public float GetShapeTypeIndex() => ShapeType.ToLowerInvariant() switch
        {
            "rectangle" or "square" => 9f,
            "circle" => 1f,
            "rounded_square" or "rounded_rect" => 2f,
            "heart" => 3f,
            "star" => 4f,
            "hexagon" => 5f,
            "diamond" => 6f,
            "triangle" => 7f,
            "triangle_flipped" => 10f,
            "donut" => 8f,
            _ => 1f
        };
    }
}
