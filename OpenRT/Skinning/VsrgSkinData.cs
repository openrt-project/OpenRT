using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.Serialization;
using Newtonsoft.Json;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;

namespace OpenRT.Skinning
{
    /// <summary>Optional image asset override in a VSRG skin, preserving explicit <c>null</c> suppression.</summary>
    public sealed class VsrgSkinImage
    {
        [JsonProperty("file")]
        public string File { get; set; } = "";

        [JsonProperty("scale")]
        public double Scale { get; set; } = 1.0;

        /// <summary>True when the skin explicitly hides this element via JSON <c>null</c>.</summary>
        [JsonProperty("hidden")]
        public bool Hidden { get; set; }

        public VsrgSkinImage DeepClone() => new()
        {
            File = File,
            Scale = Scale,
            Hidden = Hidden
        };
    }

    /// <summary>
    /// Runtime VSRG playfield skin model matching the <c>vsrg</c> group of <c>.orts</c> <c>[1, 1]</c> and later packages:
    /// scroll defaults, lane geometry, scratch styling, note/receptor/hold/mine colors, hit lighting, and
    /// per-keymode column palettes.
    /// </summary>
    public sealed class VsrgSkinData
    {
        public const float MinReceptorPosition = 0.05f;
        public const float MaxReceptorPosition = 0.95f;
        public const float MinColumnWidth = 20f;
        public const float MaxColumnWidth = 300f;
        public const float MinColumnSpacing = 0f;
        public const float MaxColumnSpacing = 64f;
        public const float MinNoteHeight = 8f;
        public const float MaxNoteHeight = 120f;
        public const float MinLaneDividerWidth = 0f;
        public const float MaxLaneDividerWidth = 10f;
        public const float DefaultScratchWidthMultiplier = 1.45f;
        public const float MinScratchWidthMultiplier = 1.0f;
        public const float MaxScratchWidthMultiplier = 2.5f;
        public const float DefaultHitLightingIntensity = 1.0f;
        public const float MinHitLightingIntensity = 0.0f;
        public const float MaxHitLightingIntensity = 2.0f;

        public const string DefaultOuterLaneHex = "#EBF2FF";
        public const string DefaultInnerLaneHex = "#47C7FF";
        public const string DefaultCenterLaneHex = "#FFD13D";

        /// <summary>The default lane colors of 9K, left to right: the ones PMS players know.</summary>
        public static IReadOnlyList<string> PmsLaneHexes { get; } = new[]
        {
            "#E8E8EC", "#FFE014", "#17B355", "#3D86FF", "#FF4040", "#3D86FF", "#17B355", "#FFE014", "#E8E8EC"
        };

        /// <summary>The other set of lane colors 9K offers: the other keymodes' white and cyan in turns.</summary>
        public static IReadOnlyList<string> AlternatingNineKeyHexes { get; } = new[]
        {
            DefaultOuterLaneHex, DefaultInnerLaneHex, DefaultOuterLaneHex, DefaultInnerLaneHex, DefaultOuterLaneHex,
            DefaultInnerLaneHex, DefaultOuterLaneHex, DefaultInnerLaneHex, DefaultOuterLaneHex
        };

        [JsonProperty("scrollDirection")]
        public string ScrollDirection { get; set; } = OrtsDefaults.VsrgScrollDirection;

        [JsonProperty("receptorPosition")]
        public float ReceptorPosition { get; set; } = (float)OrtsDefaults.VsrgReceptorPosition;

        /// <summary>
        /// A lane's width on the 1080p canvas. Null is the built-in look's width, which goes by the keymode
        /// (<see cref="BuiltInColumnWidth"/>); a skin file says so with <c>columnWidthByKeymode</c> and names no
        /// <c>columnWidth</c>.
        /// </summary>
        [JsonIgnore]
        public float? ColumnWidth { get; set; } = (float)OrtsDefaults.VsrgColumnWidth;

        [JsonProperty("columnSpacing")]
        public float ColumnSpacing { get; set; } = (float)OrtsDefaults.VsrgColumnSpacing;

        /// <summary>
        /// A bar's height on the 1080p canvas, which also sizes the other shapes. Null is the built-in look's height,
        /// whose bars go by the keymode as its lanes do; a skin file says so with <c>noteHeightByKeymode</c> and names no
        /// <c>noteHeight</c>.
        /// </summary>
        [JsonIgnore]
        public float? NoteHeight { get; set; } = (float)OrtsDefaults.VsrgNoteHeight;

        // What a skin file says about the two sizes a skin may leave to the keymode. A number it names wins over the
        // word that the keymode decides, and a file with neither means the format's default.
        private float? columnWidthInFile;
        private bool columnWidthByKeymodeInFile;
        private float? noteHeightInFile;
        private bool noteHeightByKeymodeInFile;

        [JsonProperty("columnWidth", NullValueHandling = NullValueHandling.Ignore)]
        private float? ColumnWidthInFile
        {
            get => ColumnWidth;
            set => columnWidthInFile = value;
        }

        [JsonProperty("columnWidthByKeymode", DefaultValueHandling = DefaultValueHandling.Ignore)]
        private bool ColumnWidthByKeymodeInFile
        {
            get => ColumnWidth is null;
            set => columnWidthByKeymodeInFile = value;
        }

        [JsonProperty("noteHeight", NullValueHandling = NullValueHandling.Ignore)]
        private float? NoteHeightInFile
        {
            get => NoteHeight;
            set => noteHeightInFile = value;
        }

        [JsonProperty("noteHeightByKeymode", DefaultValueHandling = DefaultValueHandling.Ignore)]
        private bool NoteHeightByKeymodeInFile
        {
            get => NoteHeight is null;
            set => noteHeightByKeymodeInFile = value;
        }

        [OnDeserialized]
        private void ReadSizes(StreamingContext context)
        {
            if (columnWidthInFile is float width) ColumnWidth = width;
            else if (columnWidthByKeymodeInFile) ColumnWidth = null;
            if (noteHeightInFile is float height) NoteHeight = height;
            else if (noteHeightByKeymodeInFile) NoteHeight = null;
        }

        [JsonProperty("noteShape")]
        public string NoteShape { get; set; } = OrtsDefaults.VsrgNoteShape;

        [JsonProperty("receptorColor")]
        public string ReceptorColor { get; set; } = OrtsDefaults.VsrgReceptorColor;

        [JsonProperty("receptorPressedColor")]
        public string ReceptorPressedColor { get; set; } = OrtsDefaults.VsrgReceptorPressedColor;

        [JsonProperty("laneBackground")]
        public string LaneBackground { get; set; } = OrtsDefaults.VsrgLaneBackground;

        [JsonProperty("laneDividerColor")]
        public string LaneDividerColor { get; set; } = OrtsDefaults.VsrgLaneDividerColor;

        [JsonProperty("laneDividerWidth")]
        public float LaneDividerWidth { get; set; } = (float)OrtsDefaults.VsrgLaneDividerWidth;

        [JsonProperty("mineColor")]
        public string MineColor { get; set; } = OrtsDefaults.VsrgMineColor;

        [JsonProperty("scratchColor")]
        public string ScratchColor { get; set; } = OrtsDefaults.VsrgScratchColor;

        [JsonProperty("scratchWidthMultiplier")]
        public float ScratchWidthMultiplier { get; set; } = DefaultScratchWidthMultiplier;

        [JsonProperty("hitLightingEnabled")]
        public bool HitLightingEnabled { get; set; } = true;

        [JsonProperty("hitLightingIntensity")]
        public float HitLightingIntensity { get; set; } = DefaultHitLightingIntensity;

        [JsonProperty("holdBodyColor", NullValueHandling = NullValueHandling.Ignore)]
        public string? HoldBodyColor { get; set; }

        [JsonProperty("holdTailColor", NullValueHandling = NullValueHandling.Ignore)]
        public string? HoldTailColor { get; set; }

        /// <summary>Per-keymode column color palettes keyed by keymode label (such as <c>"4K"</c>, <c>"7K"</c>, <c>"7K+1"</c>).</summary>
        [JsonProperty("columnColors")]
        public Dictionary<string, List<string>> ColumnColors { get; set; } = new(StringComparer.Ordinal);

        [JsonProperty("noteImage", NullValueHandling = NullValueHandling.Ignore)]
        public VsrgSkinImage? NoteImage { get; set; }

        [JsonProperty("holdBodyImage", NullValueHandling = NullValueHandling.Ignore)]
        public VsrgSkinImage? HoldBodyImage { get; set; }

        [JsonProperty("holdTailImage", NullValueHandling = NullValueHandling.Ignore)]
        public VsrgSkinImage? HoldTailImage { get; set; }

        [JsonProperty("mineImage", NullValueHandling = NullValueHandling.Ignore)]
        public VsrgSkinImage? MineImage { get; set; }

        [JsonProperty("receptorImage", NullValueHandling = NullValueHandling.Ignore)]
        public VsrgSkinImage? ReceptorImage { get; set; }

        [JsonProperty("receptorPressedImage", NullValueHandling = NullValueHandling.Ignore)]
        public VsrgSkinImage? ReceptorPressedImage { get; set; }

        [JsonIgnore]
        public bool IsUpscroll => string.Equals(ScrollDirection, "up", StringComparison.OrdinalIgnoreCase);

        [JsonIgnore]
        public string SafeScrollDirection => IsUpscroll ? "up" : OrtsDefaults.VsrgScrollDirection;

        [JsonIgnore]
        public float SafeReceptorPosition => float.IsFinite(ReceptorPosition)
            ? Math.Clamp(ReceptorPosition, MinReceptorPosition, MaxReceptorPosition)
            : (float)OrtsDefaults.VsrgReceptorPosition;

        [JsonIgnore]
        public float? SafeColumnWidth => ColumnWidth is not float width ? null
            : float.IsFinite(width) ? Math.Clamp(width, MinColumnWidth, MaxColumnWidth)
            : (float)OrtsDefaults.VsrgColumnWidth;

        /// <summary>
        /// The built-in look's lane width on the 1080p canvas for a keymode with this many lanes beside its scratch
        /// lanes. With many lanes the playfield's share of the window narrows them further.
        /// </summary>
        public static float BuiltInColumnWidth(int lanes) => lanes switch
        {
            <= 4 => 144f,
            5 => 132f,
            6 => 122f,
            7 => 112f,
            8 => 106f,
            _ => 102f
        };

        // The lane width the default note height was drawn for.
        private const float BarHeightLaneWidth = 96f;

        /// <summary>How much taller than the default note height the built-in look draws its bars.</summary>
        public static float BuiltInBarGrowth(int lanes) => BuiltInColumnWidth(lanes) / BarHeightLaneWidth;

        /// <summary>The width of a lane that is not a scratch lane in <paramref name="keymode"/>, on the 1080p canvas.</summary>
        public float ColumnWidthFor(KeymodeKey keymode) => SafeColumnWidth ?? BuiltInColumnWidth(NormalLanes(keymode));

        /// <summary>
        /// The note height of this skin in <paramref name="keymode"/>: what it names, or for the built-in look the default,
        /// with bars taller as their lanes are wider.
        /// </summary>
        public float NoteHeightFor(KeymodeKey keymode) => SafeNoteHeight
            ?? (SafeNoteShape == OrtsDefaults.VsrgNoteShape
                ? (float)OrtsDefaults.VsrgNoteHeight * BuiltInBarGrowth(NormalLanes(keymode))
                : ShapeNoteHeight);

        /// <summary>The note height that sizes circle, diamond and arrow notes.</summary>
        [JsonIgnore]
        public float ShapeNoteHeight => SafeNoteHeight ?? (float)OrtsDefaults.VsrgNoteHeight;

        private static int NormalLanes(KeymodeKey keymode)
        {
            int lanes = 0;
            for (int c = 0; c < keymode.KeyCount; c++)
            {
                if (keymode.RoleOf(c) != LaneRole.Scratch) lanes++;
            }
            return lanes;
        }

        [JsonIgnore]
        public float SafeColumnSpacing => float.IsFinite(ColumnSpacing)
            ? Math.Clamp(ColumnSpacing, MinColumnSpacing, MaxColumnSpacing)
            : (float)OrtsDefaults.VsrgColumnSpacing;

        [JsonIgnore]
        public float? SafeNoteHeight => NoteHeight is not float height ? null
            : float.IsFinite(height) ? Math.Clamp(height, MinNoteHeight, MaxNoteHeight)
            : (float)OrtsDefaults.VsrgNoteHeight;

        [JsonIgnore]
        public string SafeNoteShape => !string.IsNullOrEmpty(NoteShape) && OrtsDefaults.ValidVsrgNoteShapes.Contains(NoteShape)
            ? NoteShape
            : OrtsDefaults.VsrgNoteShape;

        [JsonIgnore]
        public float SafeLaneDividerWidth => float.IsFinite(LaneDividerWidth)
            ? Math.Clamp(LaneDividerWidth, MinLaneDividerWidth, MaxLaneDividerWidth)
            : (float)OrtsDefaults.VsrgLaneDividerWidth;

        [JsonIgnore]
        public float SafeScratchWidthMultiplier => float.IsFinite(ScratchWidthMultiplier)
            ? Math.Clamp(ScratchWidthMultiplier, MinScratchWidthMultiplier, MaxScratchWidthMultiplier)
            : DefaultScratchWidthMultiplier;

        [JsonIgnore]
        public float SafeHitLightingIntensity => float.IsFinite(HitLightingIntensity)
            ? Math.Clamp(HitLightingIntensity, MinHitLightingIntensity, MaxHitLightingIntensity)
            : DefaultHitLightingIntensity;

        public Colour4 ResolveLaneBackground() => ParseColorOrFallback(LaneBackground, OrtsDefaults.VsrgLaneBackground);
        public Colour4 ResolveLaneDividerColor() => ParseColorOrFallback(LaneDividerColor, OrtsDefaults.VsrgLaneDividerColor);
        public Colour4 ResolveReceptorColor() => ParseColorOrFallback(ReceptorColor, OrtsDefaults.VsrgReceptorColor);
        public Colour4 ResolveReceptorPressedColor() => ParseColorOrFallback(ReceptorPressedColor, OrtsDefaults.VsrgReceptorPressedColor);
        public Colour4 ResolveMineColor() => ParseColorOrFallback(MineColor, OrtsDefaults.VsrgMineColor);
        public Colour4 ResolveScratchColor() => ParseColorOrFallback(ScratchColor, OrtsDefaults.VsrgScratchColor);

        public Colour4? ResolveHoldBodyColor() => TryParseColor(HoldBodyColor, out var col) ? col : null;
        public Colour4? ResolveHoldTailColor() => TryParseColor(HoldTailColor, out var col) ? col : null;

        /// <summary>Resolves the display color for <paramref name="logicalColumn"/> in <paramref name="keymode"/>.</summary>
        public Colour4 ResolveColumnColor(KeymodeKey keymode, int logicalColumn) =>
            ParseColorOrFallback(ResolveColumnHex(keymode, logicalColumn), DefaultOuterLaneHex);

        /// <summary>Resolves the canonical hex string for <paramref name="logicalColumn"/> in <paramref name="keymode"/>.</summary>
        public string ResolveColumnHex(KeymodeKey keymode, int logicalColumn)
        {
            if (keymode.Mode != GameMode.Vsrg || !keymode.IsValid || (uint)logicalColumn >= (uint)keymode.KeyCount)
                return DefaultOuterLaneHex;

            bool isScratch = keymode.RoleOf(logicalColumn) == LaneRole.Scratch;
            if (ColumnColors != null && ColumnColors.TryGetValue(keymode.Label, out var palette)
                && palette != null && logicalColumn < palette.Count
                && OrtsPackage.TryNormalizeStrictColor(palette[logicalColumn], out string customHex))
            {
                // When ScratchColor was customized without editing the per-keymode scratch entry, let ScratchColor take effect.
                if (!isScratch || !string.Equals(customHex, OrtsDefaults.VsrgScratchColor, StringComparison.OrdinalIgnoreCase))
                    return customHex;
            }

            if (isScratch)
            {
                return OrtsPackage.TryNormalizeStrictColor(ScratchColor, out string scratchHex)
                    ? scratchHex
                    : OrtsDefaults.VsrgScratchColor;
            }

            return DefaultNormalLaneHex(keymode.KeyCount, keymode.ScratchMask, logicalColumn);
        }

        /// <summary>Builds the built-in default VSRG skin data with clean 4K..10K and 7K+1 palettes.</summary>
        public static VsrgSkinData CreateDefault()
        {
            var data = new VsrgSkinData { ScratchColor = DefaultColours.ScratchLane, ColumnWidth = null, NoteHeight = null };
            foreach (string label in new[] { "4K", "5K", "6K", "7K", "7K+1", "8K", "9K", "10K" })
                data.ColumnColors[label] = DefaultPalette(label);
            return data;
        }

        /// <summary>Returns a fresh copy of the default column palette for <paramref name="keymodeLabel"/>.</summary>
        public static List<string> DefaultPalette(string keymodeLabel) =>
            DefaultPaletteForKeymode(ParseKeymodeLabel(keymodeLabel));

        /// <summary>Builds a symmetric default column color palette for any valid VSRG <paramref name="keymode"/>.</summary>
        public static List<string> DefaultPaletteForKeymode(KeymodeKey keymode)
        {
            if (keymode.Mode != GameMode.Vsrg || !keymode.IsValid)
                keymode = KeymodeKey.Vsrg(4);

            var palette = new List<string>(keymode.KeyCount);
            for (int c = 0; c < keymode.KeyCount; c++)
            {
                // The format's default in a scratch entry stands for the skin's ScratchColor (see ResolveColumnHex).
                palette.Add(keymode.RoleOf(c) == LaneRole.Scratch
                    ? OrtsDefaults.VsrgScratchColor
                    : DefaultNormalLaneHex(keymode.KeyCount, keymode.ScratchMask, c));
            }
            return palette;
        }

        /// <summary>Parses a keymode label such as <c>"4K"</c>, <c>"7K"</c>, or <c>"7K+1"</c>; falls back to 4K.</summary>
        public static KeymodeKey ParseKeymodeLabel(string? label)
        {
            if (string.IsNullOrWhiteSpace(label)) return KeymodeKey.Vsrg(4);
            string trimmed = label.Trim().ToUpperInvariant();
            int plus = trimmed.IndexOf('+');
            if (plus > 0)
            {
                string left = trimmed[..plus];
                string right = trimmed[(plus + 1)..];
                if (left.EndsWith('K')) left = left[..^1];
                if (int.TryParse(left, NumberStyles.None, CultureInfo.InvariantCulture, out int normal)
                    && int.TryParse(right, NumberStyles.None, CultureInfo.InvariantCulture, out int scratch)
                    && normal >= 1 && scratch >= 1 && normal + scratch <= KeymodeKey.MaxVsrgKeyCount)
                {
                    ulong mask = (1UL << scratch) - 1UL;
                    return KeymodeKey.Vsrg(normal + scratch, mask);
                }
                return KeymodeKey.Vsrg(4);
            }

            if (trimmed.EndsWith('K')) trimmed = trimmed[..^1];
            if (int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out int count)
                && FormatKeys.IsValidVsrgKeyCount(count))
                return KeymodeKey.Vsrg(count);

            return KeymodeKey.Vsrg(4);
        }

        public static Colour4 ParseColorOrFallback(string? hex, string fallbackHex) =>
            TryParseColor(hex, out var col) ? col : Colour4.FromHex(fallbackHex);

        public static bool TryParseColor(string? hex, out Colour4 colour)
        {
            if (OrtsPackage.TryNormalizeStrictColor(hex, out string normalized))
            {
                colour = Colour4.FromHex(normalized);
                return true;
            }
            colour = default;
            return false;
        }

        public static string FormatHex(Colour4 color)
        {
            byte r = (byte)Math.Clamp((int)Math.Round(color.R * 255f, MidpointRounding.AwayFromZero), 0, 255);
            byte g = (byte)Math.Clamp((int)Math.Round(color.G * 255f, MidpointRounding.AwayFromZero), 0, 255);
            byte b = (byte)Math.Clamp((int)Math.Round(color.B * 255f, MidpointRounding.AwayFromZero), 0, 255);
            byte a = (byte)Math.Clamp((int)Math.Round(color.A * 255f, MidpointRounding.AwayFromZero), 0, 255);
            return a == 255 ? $"#{r:X2}{g:X2}{b:X2}" : $"#{r:X2}{g:X2}{b:X2}{a:X2}";
        }

        public VsrgSkinData DeepClone()
        {
            var clone = new VsrgSkinData
            {
                ScrollDirection = ScrollDirection,
                ReceptorPosition = ReceptorPosition,
                ColumnWidth = ColumnWidth,
                ColumnSpacing = ColumnSpacing,
                NoteHeight = NoteHeight,
                NoteShape = NoteShape,
                ReceptorColor = ReceptorColor,
                ReceptorPressedColor = ReceptorPressedColor,
                LaneBackground = LaneBackground,
                LaneDividerColor = LaneDividerColor,
                LaneDividerWidth = LaneDividerWidth,
                MineColor = MineColor,
                ScratchColor = ScratchColor,
                ScratchWidthMultiplier = ScratchWidthMultiplier,
                HitLightingEnabled = HitLightingEnabled,
                HitLightingIntensity = HitLightingIntensity,
                HoldBodyColor = HoldBodyColor,
                HoldTailColor = HoldTailColor,
                NoteImage = NoteImage?.DeepClone(),
                HoldBodyImage = HoldBodyImage?.DeepClone(),
                HoldTailImage = HoldTailImage?.DeepClone(),
                MineImage = MineImage?.DeepClone(),
                ReceptorImage = ReceptorImage?.DeepClone(),
                ReceptorPressedImage = ReceptorPressedImage?.DeepClone()
            };
            if (ColumnColors != null)
            {
                foreach (var (key, colors) in ColumnColors)
                {
                    if (colors != null)
                        clone.ColumnColors[key] = new List<string>(colors);
                }
            }
            return clone;
        }

        private static string DefaultNormalLaneHex(int keyCount, ulong scratchMask, int logicalColumn)
        {
            int normalTotal = 0;
            int normalPos = 0;
            for (int c = 0; c < keyCount; c++)
            {
                if (((scratchMask >> c) & 1UL) != 0UL) continue;
                if (c == logicalColumn) normalPos = normalTotal;
                normalTotal++;
            }

            if (keyCount == PmsLaneHexes.Count && scratchMask == 0UL)
                return PmsLaneHexes[logicalColumn];

            if (normalTotal % 2 == 1 && normalPos == normalTotal / 2)
                return DefaultCenterLaneHex;

            int distFromEdge = Math.Min(normalPos, Math.Max(0, normalTotal - 1 - normalPos));
            return (distFromEdge % 2 == 0) ? DefaultOuterLaneHex : DefaultInnerLaneHex;
        }
    }
}
