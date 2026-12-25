using System;
using System.Collections.Generic;
using System.Text.Json;

namespace OpenRT.Formats
{
    /// <summary>A non-fatal validation warning or conversion diagnostic reported while reading or converting an <c>.orts</c> skin.</summary>
    public sealed record OrtsDiagnostic(string Code, string Message, string? Path = null);

    /// <summary>Result of reading and validating an <c>.orts</c> skin package.</summary>
    public sealed record OrtsReadResult(OrtsSkin Skin, IReadOnlyList<OrtsDiagnostic> Warnings);

    /// <summary>Result of converting between Rhythm Typer <c>.rts</c> and OpenRT <c>.orts</c> skins.</summary>
    public sealed record OrtsConvertResult(
        bool Succeeded,
        OrtsSkin? Skin,
        IReadOnlyList<OrtsDiagnostic> Warnings,
        IReadOnlyList<OrtsDiagnostic> Errors);

    /// <summary>Canonical default values and allowed enumerations for <c>.orts</c> format version <c>[1, 0]</c>.</summary>
    public static class OrtsDefaults
    {
        public const string Accent = "#FF6A3D";

        public const string KeyFill = "#1B1A18E3";
        public const string KeyPressedFill = "#FF6A3D";
        public const string KeyBorder = "#FFFFFF2E";
        public const double KeyBorderWidth = 2.0;

        public const bool LabelsShown = true;
        public const double LabelSize = 24.0;
        public const string LabelColor = "#F3EFE8";
        public const string LabelPressedColor = "#141210";

        public const string ApproachColor = "#FFB089";
        public const double ApproachThickness = 5.0;

        public const double HoldOpacity = 0.6;

        public const string JudgmentMarvelous = "#C3B5FF";
        public const string JudgmentPerfect = "#7FD7FF";
        public const string JudgmentGreat = "#7BE495";
        public const string JudgmentGood = "#F5D76E";
        public const string JudgmentBad = "#F5A35C";
        public const string JudgmentMiss = "#FF5C6C";

        public const string SnapMode = "nearest";
        public const bool SnapHoldRings = true;

        public const double KeyboardSize = 1.0;
        public const double KeyboardSpacing = 1.0;
        public const double KeyboardRowSpacing = 1.0;
        public const double KeyboardOffsetX = 0.0;
        public const double KeyboardOffsetY = 0.0;
        public static readonly double[] KeyboardRowOffsets = { 1.75, 2.0, 2.5 };
        public const double KeyboardSplit = 0.0;
        public const string KeyboardLayout = "qwerty";
        public const double KeyboardUrBarScale = 1.0;

        public const string VisualShapeType = "rounded_square";
        public const bool VisualParticlesEnabled = false;
        public const bool VisualKeyPressAnimation = true;
        public const double VisualKeyPressGlowIntensity = 0.0;
        public const double VisualHitGlowIntensity = 0.0;

        public const string VsrgScrollDirection = "down";
        public const double VsrgReceptorPosition = 0.85;
        public const double VsrgColumnWidth = 96.0;
        public const double VsrgColumnSpacing = 4.0;
        public const double VsrgNoteHeight = 28.0;
        public const string VsrgNoteShape = "bar";
        public const string VsrgReceptorColor = "#FFFFFF66";
        public const string VsrgReceptorPressedColor = "#FF6A3D";
        public const string VsrgLaneBackground = "#0E0D0CE0";
        public const string VsrgLaneDividerColor = "#FFFFFF1A";
        public const double VsrgLaneDividerWidth = 1.0;
        public const string VsrgMineColor = "#FF3B4E";
        public const string VsrgScratchColor = "#FF6A3D";

        public static readonly IReadOnlyList<string> JudgmentImageNames = new[]
        {
            "perfect", "good", "ok", "miss", "catch_miss", "caught"
        };

        public static readonly IReadOnlyList<string> SoundNames = new[]
        {
            "hitsound", "typesound", "correctsound", "combobreak", "applause", "failsound", "buttonsound"
        };

        public static readonly IReadOnlyList<string> HitsoundNames = new[]
        {
            "normal-hitnormal", "normal-hitclap", "normal-hitwhistle", "normal-hitfinish", "normal-sliderslide",
            "soft-hitnormal", "soft-hitclap", "soft-hitwhistle", "soft-hitfinish", "soft-sliderslide",
            "drum-hitnormal", "drum-hitclap", "drum-hitwhistle", "drum-hitfinish", "drum-sliderslide"
        };

        public static readonly IReadOnlyList<string> SnapDivisions = new[]
        {
            "1", "2", "3", "4", "6", "8", "12", "16"
        };

        public static readonly IReadOnlyDictionary<string, string> SnapColors = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["1"] = "#FF4444",
            ["2"] = "#6666FF",
            ["3"] = "#CC44CC",
            ["4"] = "#FFFF44",
            ["6"] = "#CC44CC",
            ["8"] = "#FF8844",
            ["12"] = "#44FFFF",
            ["16"] = "#44FF44"
        };

        public static readonly IReadOnlySet<string> ValidSnapModes = new HashSet<string>(StringComparer.Ordinal)
        {
            "nearest", "forward", "global"
        };

        public static readonly IReadOnlySet<string> ValidShapeTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "circle", "square", "rounded_square", "heart", "star",
            "hexagon", "diamond", "triangle", "triangle_flipped", "donut"
        };

        public static readonly IReadOnlySet<string> ValidVsrgScrollDirections = new HashSet<string>(StringComparer.Ordinal)
        {
            "down", "up"
        };

        public static readonly IReadOnlySet<string> ValidVsrgNoteShapes = new HashSet<string>(StringComparer.Ordinal)
        {
            "bar", "circle", "arrow", "diamond"
        };

        public static readonly IReadOnlySet<string> JudgmentImageNameSet = new HashSet<string>(JudgmentImageNames, StringComparer.Ordinal);
        public static readonly IReadOnlySet<string> SoundNameSet = new HashSet<string>(SoundNames, StringComparer.Ordinal);
        public static readonly IReadOnlySet<string> HitsoundNameSet = new HashSet<string>(HitsoundNames, StringComparer.Ordinal);
        public static readonly IReadOnlySet<string> SnapDivisionSet = new HashSet<string>(SnapDivisions, StringComparer.Ordinal);
    }

    /// <summary>Tri-state discriminator for optional asset references in an <c>.orts</c> skin.</summary>
    public enum OrtsAssetRefState : byte
    {
        /// <summary>The field was omitted; OpenRT's default applies.</summary>
        Missing = 0,

        /// <summary>The field was explicitly set to JSON <c>null</c>; the element is hidden or silent.</summary>
        Null = 1,

        /// <summary>The field holds a skin-provided asset value.</summary>
        Present = 2
    }

    /// <summary>
    /// Tri-state asset reference distinguishing omitted fields (<see cref="Missing"/>), explicit JSON <c>null</c>
    /// suppression (<see cref="Null"/>), and a skin-supplied asset (<see cref="Present"/>).
    /// </summary>
    public readonly struct OrtsAssetRef<T> : IEquatable<OrtsAssetRef<T>>
    {
        public OrtsAssetRefState State { get; }
        public T? Value { get; }

        public bool IsMissing => State == OrtsAssetRefState.Missing;
        public bool IsNull => State == OrtsAssetRefState.Null;
        public bool IsPresent => State == OrtsAssetRefState.Present;

        private OrtsAssetRef(OrtsAssetRefState state, T? value)
        {
            State = state;
            Value = value;
        }

        public static OrtsAssetRef<T> Missing => default;
        public static OrtsAssetRef<T> Null => new(OrtsAssetRefState.Null, default);

        public static OrtsAssetRef<T> Present(T value)
        {
            ArgumentNullException.ThrowIfNull(value);
            return new(OrtsAssetRefState.Present, value);
        }

        public bool TryGetValue(out T value)
        {
            if (State == OrtsAssetRefState.Present)
            {
                value = Value!;
                return true;
            }
            value = default!;
            return false;
        }

        public bool Equals(OrtsAssetRef<T> other) =>
            State == other.State && EqualityComparer<T>.Default.Equals(Value, other.Value);
        public override bool Equals(object? obj) => obj is OrtsAssetRef<T> other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(State, Value);
        public static bool operator ==(OrtsAssetRef<T> left, OrtsAssetRef<T> right) => left.Equals(right);
        public static bool operator !=(OrtsAssetRef<T> left, OrtsAssetRef<T> right) => !left.Equals(right);
    }

    /// <summary>An image asset entry (<c>file</c> path and drawing <c>scale</c>) in an <c>.orts</c> skin.</summary>
    public sealed class OrtsImage : IEquatable<OrtsImage>
    {
        public string File { get; set; } = "";
        public double Scale { get; set; } = 1.0;
        public Dictionary<string, JsonElement> UnknownFields { get; set; } = new(StringComparer.Ordinal);

        public OrtsImage()
        {
        }

        public OrtsImage(string file, double scale = 1.0)
        {
            File = file ?? throw new ArgumentNullException(nameof(file));
            Scale = scale;
        }

        public bool Equals(OrtsImage? other) =>
            other != null && string.Equals(File, other.File, StringComparison.Ordinal) && Scale.Equals(other.Scale);

        public override bool Equals(object? obj) => Equals(obj as OrtsImage);
        public override int GetHashCode() => HashCode.Combine(File, Scale);
    }

    /// <summary>Key fills, borders, per-key color maps, and per-key images (<c>keys</c> group).</summary>
    public sealed class OrtsKeys
    {
        public string Fill { get; set; } = OrtsDefaults.KeyFill;
        public string PressedFill { get; set; } = OrtsDefaults.KeyPressedFill;
        public string Border { get; set; } = OrtsDefaults.KeyBorder;
        public double BorderWidth { get; set; } = OrtsDefaults.KeyBorderWidth;
        public Dictionary<byte, string> Fills { get; set; } = new();
        public Dictionary<byte, string> PressedFills { get; set; } = new();
        public Dictionary<byte, string> Borders { get; set; } = new();
        public Dictionary<byte, OrtsAssetRef<OrtsImage>> Images { get; set; } = new();

        /// <summary>Images for single keys while they are pressed.</summary>
        public Dictionary<byte, OrtsAssetRef<OrtsImage>> PressedImages { get; set; } = new();

        /// <summary>The image of every key but the space bar that has none of its own in <see cref="Images"/>.</summary>
        public OrtsAssetRef<OrtsImage> Image { get; set; }

        /// <summary>As <see cref="Image"/>, while the key is pressed.</summary>
        public OrtsAssetRef<OrtsImage> PressedImage { get; set; }

        public Dictionary<string, JsonElement> UnknownFields { get; set; } = new(StringComparer.Ordinal);
    }

    /// <summary>Key label visibility, sizing, and colors (<c>labels</c> group).</summary>
    public sealed class OrtsLabels
    {
        public bool Shown { get; set; } = OrtsDefaults.LabelsShown;
        public double Size { get; set; } = OrtsDefaults.LabelSize;

        /// <summary>Pressed label size in 1080p pixels; null means <see cref="Size"/> + 2.</summary>
        public double? PressedSize { get; set; }

        public double EffectivePressedSize => PressedSize ?? (Size + 2.0);
        public string Color { get; set; } = OrtsDefaults.LabelColor;
        public string PressedColor { get; set; } = OrtsDefaults.LabelPressedColor;
        public Dictionary<byte, string> Colors { get; set; } = new();
        public Dictionary<string, JsonElement> UnknownFields { get; set; } = new(StringComparer.Ordinal);
    }

    /// <summary>Approach ring color, thickness, and per-key overrides (<c>approach</c> group).</summary>
    public sealed class OrtsApproach
    {
        public string Color { get; set; } = OrtsDefaults.ApproachColor;
        public double Thickness { get; set; } = OrtsDefaults.ApproachThickness;
        public Dictionary<byte, string> Colors { get; set; } = new();
        public Dictionary<string, JsonElement> UnknownFields { get; set; } = new(StringComparer.Ordinal);
    }

    /// <summary>Hold note colors, fill opacity, and per-key overrides (<c>hold</c> group).</summary>
    public sealed class OrtsHold
    {
        public string? Color { get; set; }
        public string? HeldColor { get; set; }
        public double Opacity { get; set; } = OrtsDefaults.HoldOpacity;
        public Dictionary<byte, string> Colors { get; set; } = new();
        public Dictionary<byte, string> HeldColors { get; set; } = new();
        public Dictionary<string, JsonElement> UnknownFields { get; set; } = new(StringComparer.Ordinal);
    }

    /// <summary>Judgment text colors (<c>judgments.colors</c>).</summary>
    public sealed class OrtsJudgmentColors
    {
        private string marvelous = OrtsDefaults.JudgmentMarvelous;
        private string perfect = OrtsDefaults.JudgmentPerfect;
        private string great = OrtsDefaults.JudgmentGreat;
        private string good = OrtsDefaults.JudgmentGood;
        private string bad = OrtsDefaults.JudgmentBad;
        private string miss = OrtsDefaults.JudgmentMiss;

        public string Marvelous { get => marvelous; set => State(ref marvelous, value, 0); }
        public string Perfect { get => perfect; set => State(ref perfect, value, 1); }
        public string Great { get => great; set => State(ref great, value, 2); }
        public string Good { get => good; set => State(ref good, value, 3); }
        public string Bad { get => bad; set => State(ref bad, value, 4); }
        public string Miss { get => miss; set => State(ref miss, value, 5); }
        public Dictionary<string, JsonElement> UnknownFields { get; set; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Which tiers were given a colour rather than left to the default, bit 0 for Marvelous up to bit 5 for Miss
        /// (<see cref="Skinning.SkinColors.StatedJudgments"/>). Not part of the file.
        /// </summary>
        public int StatedTiers { get; private set; }

        private void State(ref string field, string value, int tier)
        {
            field = value;
            StatedTiers |= 1 << tier;
        }
    }

    /// <summary>Judgment image overrides (<c>judgments.images</c>).</summary>
    public sealed class OrtsJudgmentImages
    {
        public Dictionary<string, OrtsAssetRef<OrtsImage>> Entries { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, JsonElement> UnknownFields { get; set; } = new(StringComparer.Ordinal);

        public OrtsAssetRef<OrtsImage> Get(string name) =>
            Entries.TryGetValue(name, out var value) ? value : OrtsAssetRef<OrtsImage>.Missing;

        public void Set(string name, OrtsAssetRef<OrtsImage> value)
        {
            if (value.IsMissing)
                Entries.Remove(name);
            else
                Entries[name] = value;
        }
    }

    /// <summary>Judgment colors and images (<c>judgments</c> group).</summary>
    public sealed class OrtsJudgments
    {
        public OrtsJudgmentColors Colors { get; set; } = new();
        public OrtsJudgmentImages Images { get; set; } = new();
        public Dictionary<string, JsonElement> UnknownFields { get; set; } = new(StringComparer.Ordinal);
    }

    /// <summary>Sound overrides (<c>sounds</c> group).</summary>
    public sealed class OrtsSounds
    {
        public Dictionary<string, OrtsAssetRef<string>> Entries { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, JsonElement> UnknownFields { get; set; } = new(StringComparer.Ordinal);

        public OrtsAssetRef<string> Get(string name) =>
            Entries.TryGetValue(name, out var value) ? value : OrtsAssetRef<string>.Missing;

        public void Set(string name, OrtsAssetRef<string> value)
        {
            if (value.IsMissing)
                Entries.Remove(name);
            else
                Entries[name] = value;
        }
    }

    /// <summary>Hitsound overrides (<c>hitsounds</c> group).</summary>
    public sealed class OrtsHitsounds
    {
        public Dictionary<string, OrtsAssetRef<string>> Entries { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, JsonElement> UnknownFields { get; set; } = new(StringComparer.Ordinal);

        public OrtsAssetRef<string> Get(string name) =>
            Entries.TryGetValue(name, out var value) ? value : OrtsAssetRef<string>.Missing;

        public void Set(string name, OrtsAssetRef<string> value)
        {
            if (value.IsMissing)
                Entries.Remove(name);
            else
                Entries[name] = value;
        }
    }

    /// <summary>Beat-snap coloring override (<c>noteColoring.snap</c>).</summary>
    public sealed class OrtsSnapColoring
    {
        public bool Enabled { get; set; }
        public string Mode { get; set; } = OrtsDefaults.SnapMode;
        public bool HoldRings { get; set; } = OrtsDefaults.SnapHoldRings;
        public Dictionary<string, string> Colors { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, JsonElement> UnknownColorFields { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, JsonElement> UnknownFields { get; set; } = new(StringComparer.Ordinal);

        public string GetColorOrDefault(string division) =>
            Colors.TryGetValue(division, out string? value)
                ? value
                : OrtsDefaults.SnapColors.TryGetValue(division, out string? def) ? def : OrtsDefaults.Accent;
    }

    /// <summary>Simultaneous-note coloring override (<c>noteColoring.simultaneous</c>).</summary>
    public sealed class OrtsSimultaneousColoring
    {
        public bool? Enabled { get; set; }
        public string? Color { get; set; }
        public Dictionary<string, JsonElement> UnknownFields { get; set; } = new(StringComparer.Ordinal);
    }

    /// <summary>Note coloring overrides (<c>noteColoring</c> group).</summary>
    public sealed class OrtsNoteColoring
    {
        public OrtsSnapColoring? Snap { get; set; }
        public OrtsSimultaneousColoring? Simultaneous { get; set; }
        public Dictionary<string, JsonElement> UnknownFields { get; set; } = new(StringComparer.Ordinal);
    }

    /// <summary>Typing section box styling (<c>typing</c> group); null fields follow OpenRT's UI theme.</summary>
    public sealed class OrtsTyping
    {
        public double? TextSize { get; set; }
        public double? Padding { get; set; }
        public string? BoxFill { get; set; }
        public string? BoxBorder { get; set; }
        public string? TypedColor { get; set; }
        public string? WrongColor { get; set; }
        public string? CurrentColor { get; set; }
        public string? UntypedColor { get; set; }
        public string? CurrentGlow { get; set; }
        public string? TimeBarColor { get; set; }
        public string? TimeBarTrack { get; set; }
        public Dictionary<string, JsonElement> UnknownFields { get; set; } = new(StringComparer.Ordinal);
    }

    /// <summary>Keyboard geometry and layout preferences (<c>keyboard</c> group).</summary>
    public sealed class OrtsKeyboard
    {
        public double Size { get; set; } = OrtsDefaults.KeyboardSize;
        public double Spacing { get; set; } = OrtsDefaults.KeyboardSpacing;
        public double RowSpacing { get; set; } = OrtsDefaults.KeyboardRowSpacing;
        public double OffsetX { get; set; } = OrtsDefaults.KeyboardOffsetX;
        public double OffsetY { get; set; } = OrtsDefaults.KeyboardOffsetY;
        public double[] RowOffsets { get; set; } = (double[])OrtsDefaults.KeyboardRowOffsets.Clone();
        public double Split { get; set; } = OrtsDefaults.KeyboardSplit;
        public string Layout { get; set; } = OrtsDefaults.KeyboardLayout;
        public double UrBarScale { get; set; } = OrtsDefaults.KeyboardUrBarScale;
        public Dictionary<string, JsonElement> UnknownFields { get; set; } = new(StringComparer.Ordinal);
    }

    /// <summary>Key shape and visual effect preferences (<c>visual</c> group).</summary>
    public sealed class OrtsVisual
    {
        public string ShapeType { get; set; } = OrtsDefaults.VisualShapeType;
        public bool ParticlesEnabled { get; set; } = OrtsDefaults.VisualParticlesEnabled;
        public bool KeyPressAnimation { get; set; } = OrtsDefaults.VisualKeyPressAnimation;
        public double KeyPressGlowIntensity { get; set; } = OrtsDefaults.VisualKeyPressGlowIntensity;
        public double HitGlowIntensity { get; set; } = OrtsDefaults.VisualHitGlowIntensity;
        public Dictionary<string, JsonElement> UnknownFields { get; set; } = new(StringComparer.Ordinal);
    }

    /// <summary>VSRG playfield styling and per-keymode column palettes (<c>vsrg</c> group, <c>.orts</c> <c>[1, 1]</c> and later).</summary>
    public sealed class OrtsVsrgSkin
    {
        public string ScrollDirection { get; set; } = OrtsDefaults.VsrgScrollDirection;
        public double ReceptorPosition { get; set; } = OrtsDefaults.VsrgReceptorPosition;
        /// <summary>A lane's width, or null where it goes by the keymode (<c>columnWidthByKeymode</c>).</summary>
        public double? ColumnWidth { get; set; } = OrtsDefaults.VsrgColumnWidth;
        public double ColumnSpacing { get; set; } = OrtsDefaults.VsrgColumnSpacing;

        /// <summary>A bar's height, or null where it goes by the keymode (<c>noteHeightByKeymode</c>).</summary>
        public double? NoteHeight { get; set; } = OrtsDefaults.VsrgNoteHeight;
        public string NoteShape { get; set; } = OrtsDefaults.VsrgNoteShape;
        public string ReceptorColor { get; set; } = OrtsDefaults.VsrgReceptorColor;
        public string ReceptorPressedColor { get; set; } = OrtsDefaults.VsrgReceptorPressedColor;
        public string LaneBackground { get; set; } = OrtsDefaults.VsrgLaneBackground;
        public string LaneDividerColor { get; set; } = OrtsDefaults.VsrgLaneDividerColor;
        public double LaneDividerWidth { get; set; } = OrtsDefaults.VsrgLaneDividerWidth;
        public string MineColor { get; set; } = OrtsDefaults.VsrgMineColor;
        public string ScratchColor { get; set; } = OrtsDefaults.VsrgScratchColor;
        public string? HoldBodyColor { get; set; }
        public string? HoldTailColor { get; set; }

        /// <summary>Per-keymode column color palettes keyed by keymode label (such as <c>"4K"</c>, <c>"7K"</c>, <c>"7K+1"</c>).</summary>
        public Dictionary<string, List<string>> ColumnColors { get; set; } = new(StringComparer.Ordinal);

        public OrtsAssetRef<OrtsImage> NoteImage { get; set; }
        public OrtsAssetRef<OrtsImage> HoldBodyImage { get; set; }
        public OrtsAssetRef<OrtsImage> HoldTailImage { get; set; }
        public OrtsAssetRef<OrtsImage> MineImage { get; set; }
        public OrtsAssetRef<OrtsImage> ReceptorImage { get; set; }
        public OrtsAssetRef<OrtsImage> ReceptorPressedImage { get; set; }

        public Dictionary<string, JsonElement> UnknownFields { get; set; } = new(StringComparer.Ordinal);
    }

    /// <summary>Decoded contents of an <c>.orts</c> skin package (<c>skin.json</c> plus preserved archive entries).</summary>
    public sealed class OrtsSkin
    {
        public int FormatMajorVersion { get; set; } = OrtsPackage.SupportedMajorVersion;
        public int FormatMinorVersion { get; set; } = OrtsPackage.CurrentMinorVersion;
        public string Name { get; set; } = "";
        public string Author { get; set; } = "";
        public string SkinVersion { get; set; } = "";
        public string Description { get; set; } = "";
        private string accent = OrtsDefaults.Accent;

        public string Accent
        {
            get => accent;
            set
            {
                accent = value;
                StatesAccent = true;
            }
        }

        /// <summary>Whether the accent was given rather than left to the default. Not part of the file.</summary>
        public bool StatesAccent { get; private set; }

        public OrtsKeys Keys { get; set; } = new();
        public OrtsLabels Labels { get; set; } = new();
        public OrtsApproach Approach { get; set; } = new();
        public OrtsHold Hold { get; set; } = new();
        public OrtsJudgments Judgments { get; set; } = new();
        public OrtsSounds Sounds { get; set; } = new();
        public OrtsHitsounds Hitsounds { get; set; } = new();
        public OrtsNoteColoring NoteColoring { get; set; } = new();
        public OrtsTyping Typing { get; set; } = new();
        public OrtsKeyboard Keyboard { get; set; } = new();
        public OrtsVisual Visual { get; set; } = new();

        /// <summary>Optional VSRG playfield section (<c>vsrg</c>); null for pure Typing (<c>[1, 0]</c>) skins.</summary>
        public OrtsVsrgSkin? Vsrg { get; set; }

        /// <summary>Rhythm Typer values without <c>.orts</c> fields, keyed by dot-separated <c>.rts</c> path.</summary>
        public Dictionary<string, JsonElement> RhythmTyper { get; set; } = new(StringComparer.Ordinal);

        /// <summary>Unknown top-level JSON fields preserved verbatim across read/write round-trips.</summary>
        public Dictionary<string, JsonElement> UnknownFields { get; set; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Non-<c>skin.json</c> archive entries (referenced assets and unused files) captured on read or supplied for
        /// writing, so standalone read/write round-trips preserve every package entry.
        /// </summary>
        public Dictionary<string, byte[]> ExtraEntries { get; set; } = new(StringComparer.Ordinal);
    }
}
