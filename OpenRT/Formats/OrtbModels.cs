using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using OpenRT.Beatmaps;

namespace OpenRT.Formats
{
    /// <summary>
    /// Format and sandbox bounds for <c>.ortb</c> storyboards (<c>docs/formats/ortb.md</c>).
    /// An engine may lower these defaults but never raise them above the format maximums.
    /// </summary>
    public sealed record OrtbLimits
    {
        public const int DefaultMaxAssets = 256;
        public const int DefaultMaxFonts = 32;
        public const int DefaultMaxImageDimension = 4096;
        public const int DefaultMaxObjects = 512;
        public const int DefaultMaxTextLength = 1024;
        public const int DefaultMaxTracks = 20_000;
        public const int DefaultMaxKeyframesPerTrack = 20_000;
        public const int DefaultMaxTotalKeyframes = 200_000;
        public const int DefaultMaxReactions = 256;
        public const int DefaultMaxEffectsPerReaction = 16;
        public const int DefaultMaxTypingStyles = 1024;
        public const int DefaultMaxShaders = 8;
        public const long MaxTimeMagnitudeTicks = ChartTime.MaxMagnitudeTicks;
        public const long MaxScriptTimeMagnitudeTicks = 1L << 53;
        public const int DefaultMaxStoryboardCborBytes = 64 * 1024 * 1024;
        public const int DefaultMaxNameUtf8Bytes = 65_536;
        public const int DefaultMaxStatements = 10_000_000;
        public const long DefaultMaxMemoryBytes = 64L * 1024 * 1024;
        public const int DefaultMaxRecursionDepth = 128;
        public const int DefaultMaxScriptFileBytes = 512 * 1024;
        public const int DefaultMaxTotalScriptBytes = 2 * 1024 * 1024;
        public const int DefaultMaxLogLines = 200;
        public const int DefaultMaxLogLineLength = 500;
        public const int DefaultMaxArraySize = 1_000_000;
        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(3);
        public static readonly TimeSpan DefaultRegexTimeout = TimeSpan.FromSeconds(1);

        public static OrtbLimits Default { get; } = new();

        public int MaxAssets { get; init; } = DefaultMaxAssets;
        public int MaxFonts { get; init; } = DefaultMaxFonts;
        public int MaxImageDimension { get; init; } = DefaultMaxImageDimension;
        public int MaxObjects { get; init; } = DefaultMaxObjects;
        public int MaxTextLength { get; init; } = DefaultMaxTextLength;
        public int MaxTracks { get; init; } = DefaultMaxTracks;
        public int MaxKeyframesPerTrack { get; init; } = DefaultMaxKeyframesPerTrack;
        public int MaxTotalKeyframes { get; init; } = DefaultMaxTotalKeyframes;
        public int MaxReactions { get; init; } = DefaultMaxReactions;
        public int MaxEffectsPerReaction { get; init; } = DefaultMaxEffectsPerReaction;
        public int MaxTypingStyles { get; init; } = DefaultMaxTypingStyles;
        public int MaxShaders { get; init; } = DefaultMaxShaders;
        public int MaxStoryboardCborBytes { get; init; } = DefaultMaxStoryboardCborBytes;
        public int MaxStatements { get; init; } = DefaultMaxStatements;
        public TimeSpan Timeout { get; init; } = DefaultTimeout;
        public long MaxMemoryBytes { get; init; } = DefaultMaxMemoryBytes;
        public int MaxRecursionDepth { get; init; } = DefaultMaxRecursionDepth;
        public int MaxScriptFileBytes { get; init; } = DefaultMaxScriptFileBytes;
        public int MaxTotalScriptBytes { get; init; } = DefaultMaxTotalScriptBytes;
        public int MaxLogLines { get; init; } = DefaultMaxLogLines;
        public int MaxLogLineLength { get; init; } = DefaultMaxLogLineLength;
        public TimeSpan RegexTimeout { get; init; } = DefaultRegexTimeout;
        public int MaxArraySize { get; init; } = DefaultMaxArraySize;

        /// <summary>Returns a copy whose bounds never exceed the format defaults.</summary>
        public OrtbLimits ClampToDefaults() => new()
        {
            MaxAssets = Math.Clamp(MaxAssets, 0, DefaultMaxAssets),
            MaxFonts = Math.Clamp(MaxFonts, 0, DefaultMaxFonts),
            MaxImageDimension = Math.Clamp(MaxImageDimension, 1, DefaultMaxImageDimension),
            MaxObjects = Math.Clamp(MaxObjects, 0, DefaultMaxObjects),
            MaxTextLength = Math.Clamp(MaxTextLength, 0, DefaultMaxTextLength),
            MaxTracks = Math.Clamp(MaxTracks, 0, DefaultMaxTracks),
            MaxKeyframesPerTrack = Math.Clamp(MaxKeyframesPerTrack, 0, DefaultMaxKeyframesPerTrack),
            MaxTotalKeyframes = Math.Clamp(MaxTotalKeyframes, 0, DefaultMaxTotalKeyframes),
            MaxReactions = Math.Clamp(MaxReactions, 0, DefaultMaxReactions),
            MaxEffectsPerReaction = Math.Clamp(MaxEffectsPerReaction, 0, DefaultMaxEffectsPerReaction),
            MaxTypingStyles = Math.Clamp(MaxTypingStyles, 0, DefaultMaxTypingStyles),
            MaxShaders = Math.Clamp(MaxShaders, 0, DefaultMaxShaders),
            MaxStoryboardCborBytes = Math.Clamp(MaxStoryboardCborBytes, 1, DefaultMaxStoryboardCborBytes),
            MaxStatements = Math.Clamp(MaxStatements, 1, DefaultMaxStatements),
            Timeout = Timeout <= TimeSpan.Zero ? DefaultTimeout : (Timeout > DefaultTimeout ? DefaultTimeout : Timeout),
            MaxMemoryBytes = Math.Clamp(MaxMemoryBytes, 1024, DefaultMaxMemoryBytes),
            MaxRecursionDepth = Math.Clamp(MaxRecursionDepth, 1, DefaultMaxRecursionDepth),
            MaxScriptFileBytes = Math.Clamp(MaxScriptFileBytes, 0, DefaultMaxScriptFileBytes),
            MaxTotalScriptBytes = Math.Clamp(MaxTotalScriptBytes, 0, DefaultMaxTotalScriptBytes),
            MaxLogLines = Math.Clamp(MaxLogLines, 0, DefaultMaxLogLines),
            MaxLogLineLength = Math.Clamp(MaxLogLineLength, 0, DefaultMaxLogLineLength),
            RegexTimeout = RegexTimeout <= TimeSpan.Zero ? DefaultRegexTimeout : (RegexTimeout > DefaultRegexTimeout ? DefaultRegexTimeout : RegexTimeout),
            MaxArraySize = Math.Clamp(MaxArraySize, 1, DefaultMaxArraySize)
        };
    }

    /// <summary>A non-fatal warning recorded while reading, validating, or caching an <c>.ortb</c> storyboard.</summary>
    public sealed record OrtbDiagnostic(string Code, string Message);

    /// <summary>A fatal validation, asset, limit, or script error that drops the entire storyboard.</summary>
    public sealed record OrtbError(
        string Code,
        string Message,
        string? Script = null,
        int? Line = null,
        int? Column = null);

    /// <summary>
    /// All-or-nothing result of loading a storyboard. <see cref="Storyboard"/> is always <see langword="null"/> when
    /// <see cref="Error"/> is non-null or when the storyboard's <c>charts</c> filter excludes the played chart.
    /// </summary>
    public sealed record OrtbLoadResult(
        OrtbStoryboard? Storyboard,
        OrtbError? Error,
        IReadOnlyList<OrtbDiagnostic> Warnings,
        IReadOnlyList<string>? ScriptLogs = null,
        bool FromCache = false,
        string? CacheKey = null)
    {
        public bool Succeeded => Storyboard != null && Error == null;
        public bool IsSkippedForChart => Storyboard == null && Error == null;
    }

    public enum OrtbAssetKind : byte { Image = 0, Font = 1, Shader = 2 }
    public enum OrtbObjectKind : byte { Sprite = 0, Text = 1, Shape = 2 }
    public enum OrtbLayer : byte { Background = 0, Field = 1, Foreground = 2, Overlay = 3 }
    public enum OrtbAnchor : byte { Center = 0, Top = 1, Bottom = 2, Left = 3, Right = 4, TopLeft = 5, TopRight = 6, BottomLeft = 7, BottomRight = 8 }
    public enum OrtbTextAlign : byte { Left = 0, Center = 1, Right = 2 }
    public enum OrtbShapeKind : byte { Circle = 1, RoundedSquare = 2, Heart = 3, Star = 4, Hexagon = 5, Diamond = 6, Triangle = 7, Donut = 8, Square = 9 }
    public enum OrtbTrackMode : byte { Set = 0, Add = 1 }
    public enum OrtbChannelUnit : byte { Pixels = 0, Degrees = 1, Ratio = 2, Color = 3 }

    public enum OrtbTargetKind : byte
    {
        Playfield = 0, Camera = 1, Background = 2, Hud = 3,
        Key = 4, Note = 5, Ring = 6, Typing = 7, Object = 8, Shader = 9
    }

    /// <summary>Identifies a storyboard target (<c>[kind]</c> or <c>[kind, index]</c>). Index <c>-1</c> is valid only in reaction effects.</summary>
    public readonly record struct OrtbTargetRef(OrtbTargetKind Kind, int? Index = null) : IComparable<OrtbTargetRef>
    {
        public int CompareTo(OrtbTargetRef other)
        {
            int kindCmp = Kind.CompareTo(other.Kind);
            if (kindCmp != 0) return kindCmp;
            return (Index ?? int.MinValue).CompareTo(other.Index ?? int.MinValue);
        }
    }

    public enum OrtbChannel : byte
    {
        X = 0, Y = 1, Rotation = 2, Scale = 3, ScaleX = 4, ScaleY = 5, Alpha = 6,
        PivotX = 7, PivotY = 8, Zoom = 9, Dim = 10, Thickness = 11,
        Color = 12, ColorEnd = 13, Fill = 14, Border = 15, Label = 16, Glow = 17,
        ColorTyped = 18, ColorPending = 19, ColorCurrent = 20
    }

    public enum OrtbEase : byte
    {
        Linear = 0, CubicIn = 1, CubicOut = 2, CubicInOut = 3,
        ExpoIn = 4, ExpoOut = 5, ExpoInOut = 6, BounceOut = 7,
        BackOut = 8, Jump = 9, SineIn = 10, SineOut = 11,
        SineInOut = 12, QuadIn = 13, QuadOut = 14, QuadInOut = 15
    }

    public enum OrtbTrigger : byte
    {
        Note = 0, Hit = 1, Miss = 2, Press = 3, Release = 4, SectionStart = 5, SectionEnd = 6
    }

    /// <summary>Static specification metadata for one storyboard channel (<c>docs/formats/ortb.md</c>).</summary>
    public sealed record OrtbChannelInfo(
        OrtbChannel Channel,
        string Name,
        OrtbChannelUnit Unit,
        long? DefaultValue,
        long MinValue,
        long MaxValue,
        int AllowedTargetsMask)
    {
        public bool IsColor => Unit == OrtbChannelUnit.Color;

        public bool AcceptsTarget(OrtbTargetKind kind) =>
            (uint)kind <= 8 && (AllowedTargetsMask & (1 << (int)kind)) != 0;

        private const int TPlayfield = 1 << (int)OrtbTargetKind.Playfield;
        private const int TCamera = 1 << (int)OrtbTargetKind.Camera;
        private const int TBackground = 1 << (int)OrtbTargetKind.Background;
        private const int THud = 1 << (int)OrtbTargetKind.Hud;
        private const int TKey = 1 << (int)OrtbTargetKind.Key;
        private const int TNote = 1 << (int)OrtbTargetKind.Note;
        private const int TRing = 1 << (int)OrtbTargetKind.Ring;
        private const int TTyping = 1 << (int)OrtbTargetKind.Typing;
        private const int TObject = 1 << (int)OrtbTargetKind.Object;

        private const int SpatialTargets = TPlayfield | TCamera | TBackground | THud | TKey | TNote | TTyping | TObject;
        private const int ScaleTargets = TPlayfield | TBackground | THud | TKey | TNote | TRing | TTyping | TObject;
        private const int AlphaTargets = TPlayfield | THud | TKey | TNote | TRing | TTyping | TObject;

        public static IReadOnlyList<OrtbChannelInfo> All { get; } = new OrtbChannelInfo[]
        {
            new(OrtbChannel.X, "x", OrtbChannelUnit.Pixels, 0, -10_000_000, 10_000_000, SpatialTargets),
            new(OrtbChannel.Y, "y", OrtbChannelUnit.Pixels, 0, -10_000_000, 10_000_000, SpatialTargets),
            new(OrtbChannel.Rotation, "rotation", OrtbChannelUnit.Degrees, 0, long.MinValue, long.MaxValue, SpatialTargets),
            new(OrtbChannel.Scale, "scale", OrtbChannelUnit.Ratio, 1000, -20_000, 20_000, ScaleTargets),
            new(OrtbChannel.ScaleX, "scaleX", OrtbChannelUnit.Ratio, 1000, -20_000, 20_000, TPlayfield | THud | TObject),
            new(OrtbChannel.ScaleY, "scaleY", OrtbChannelUnit.Ratio, 1000, -20_000, 20_000, TPlayfield | THud | TObject),
            new(OrtbChannel.Alpha, "alpha", OrtbChannelUnit.Ratio, 1000, 0, 1_000, AlphaTargets),
            new(OrtbChannel.PivotX, "pivotX", OrtbChannelUnit.Pixels, 0, -10_000_000, 10_000_000, TPlayfield),
            new(OrtbChannel.PivotY, "pivotY", OrtbChannelUnit.Pixels, 0, -10_000_000, 10_000_000, TPlayfield),
            new(OrtbChannel.Zoom, "zoom", OrtbChannelUnit.Ratio, 1000, 100, 10_000, TCamera),
            new(OrtbChannel.Dim, "dim", OrtbChannelUnit.Ratio, 0, 0, 1_000, TBackground),
            new(OrtbChannel.Thickness, "thickness", OrtbChannelUnit.Pixels, null, 0, 100_000, TRing),
            new(OrtbChannel.Color, "color", OrtbChannelUnit.Color, null, 0, uint.MaxValue, TRing | TBackground | TObject),
            new(OrtbChannel.ColorEnd, "colorEnd", OrtbChannelUnit.Color, null, 0, uint.MaxValue, TRing),
            new(OrtbChannel.Fill, "fill", OrtbChannelUnit.Color, null, 0, uint.MaxValue, TKey | TNote),
            new(OrtbChannel.Border, "border", OrtbChannelUnit.Color, null, 0, uint.MaxValue, TKey),
            new(OrtbChannel.Label, "label", OrtbChannelUnit.Color, null, 0, uint.MaxValue, TKey),
            new(OrtbChannel.Glow, "glow", OrtbChannelUnit.Color, null, 0, uint.MaxValue, TKey),
            new(OrtbChannel.ColorTyped, "colorTyped", OrtbChannelUnit.Color, null, 0, uint.MaxValue, TTyping),
            new(OrtbChannel.ColorPending, "colorPending", OrtbChannelUnit.Color, null, 0, uint.MaxValue, TTyping),
            new(OrtbChannel.ColorCurrent, "colorCurrent", OrtbChannelUnit.Color, null, 0, uint.MaxValue, TTyping)
        };

        private static readonly Dictionary<string, OrtbChannelInfo> ByName = BuildByName();

        private static Dictionary<string, OrtbChannelInfo> BuildByName()
        {
            var map = new Dictionary<string, OrtbChannelInfo>(All.Count, StringComparer.Ordinal);
            foreach (var info in All) map[info.Name] = info;
            return map;
        }

        public static OrtbChannelInfo Get(OrtbChannel channel) => All[(int)channel];

        public static bool TryGet(ulong id, [NotNullWhen(true)] out OrtbChannelInfo? info)
        {
            if (id < (ulong)All.Count) { info = All[(int)id]; return true; }
            info = null;
            return false;
        }

        public static bool TryGetByName(string? name, [NotNullWhen(true)] out OrtbChannelInfo? info)
        {
            if (name != null && ByName.TryGetValue(name, out info)) return true;
            info = null;
            return false;
        }
    }

    /// <summary>Bidirectional name mappings for <c>.ortb</c> string tokens used by the JavaScript API.</summary>
    public static class OrtbNames
    {
        public static bool TryParseEase(string? name, out OrtbEase ease)
        {
            switch (name)
            {
                case "linear": ease = OrtbEase.Linear; return true;
                case "cubicIn": ease = OrtbEase.CubicIn; return true;
                case "cubicOut": ease = OrtbEase.CubicOut; return true;
                case "cubicInOut": ease = OrtbEase.CubicInOut; return true;
                case "expoIn": ease = OrtbEase.ExpoIn; return true;
                case "expoOut": ease = OrtbEase.ExpoOut; return true;
                case "expoInOut": ease = OrtbEase.ExpoInOut; return true;
                case "bounceOut": ease = OrtbEase.BounceOut; return true;
                case "backOut": ease = OrtbEase.BackOut; return true;
                case "jump": ease = OrtbEase.Jump; return true;
                case "sineIn": ease = OrtbEase.SineIn; return true;
                case "sineOut": ease = OrtbEase.SineOut; return true;
                case "sineInOut": ease = OrtbEase.SineInOut; return true;
                case "quadIn": ease = OrtbEase.QuadIn; return true;
                case "quadOut": ease = OrtbEase.QuadOut; return true;
                case "quadInOut": ease = OrtbEase.QuadInOut; return true;
                default: ease = OrtbEase.Linear; return false;
            }
        }

        public static bool TryParseTrigger(string? name, out OrtbTrigger trigger)
        {
            switch (name)
            {
                case "note": trigger = OrtbTrigger.Note; return true;
                case "hit": trigger = OrtbTrigger.Hit; return true;
                case "miss": trigger = OrtbTrigger.Miss; return true;
                case "press": trigger = OrtbTrigger.Press; return true;
                case "release": trigger = OrtbTrigger.Release; return true;
                case "sectionStart": trigger = OrtbTrigger.SectionStart; return true;
                case "sectionEnd": trigger = OrtbTrigger.SectionEnd; return true;
                default: trigger = OrtbTrigger.Note; return false;
            }
        }

        public static bool TryParseLayer(string? name, out OrtbLayer layer)
        {
            switch (name)
            {
                case "background": layer = OrtbLayer.Background; return true;
                case "field": layer = OrtbLayer.Field; return true;
                case "foreground": layer = OrtbLayer.Foreground; return true;
                case "overlay": layer = OrtbLayer.Overlay; return true;
                default: layer = OrtbLayer.Foreground; return false;
            }
        }

        public static bool TryParseAnchor(string? name, out OrtbAnchor anchor)
        {
            switch (name)
            {
                case "center": anchor = OrtbAnchor.Center; return true;
                case "top": anchor = OrtbAnchor.Top; return true;
                case "bottom": anchor = OrtbAnchor.Bottom; return true;
                case "left": anchor = OrtbAnchor.Left; return true;
                case "right": anchor = OrtbAnchor.Right; return true;
                case "topLeft": anchor = OrtbAnchor.TopLeft; return true;
                case "topRight": anchor = OrtbAnchor.TopRight; return true;
                case "bottomLeft": anchor = OrtbAnchor.BottomLeft; return true;
                case "bottomRight": anchor = OrtbAnchor.BottomRight; return true;
                default: anchor = OrtbAnchor.Center; return false;
            }
        }

        public static bool TryParseAlign(string? name, out OrtbTextAlign align)
        {
            switch (name)
            {
                case "left": align = OrtbTextAlign.Left; return true;
                case "center": align = OrtbTextAlign.Center; return true;
                case "right": align = OrtbTextAlign.Right; return true;
                default: align = OrtbTextAlign.Left; return false;
            }
        }

        public static bool TryParseShape(string? name, out OrtbShapeKind shape)
        {
            switch (name)
            {
                case "circle": shape = OrtbShapeKind.Circle; return true;
                case "rounded_square": shape = OrtbShapeKind.RoundedSquare; return true;
                case "heart": shape = OrtbShapeKind.Heart; return true;
                case "star": shape = OrtbShapeKind.Star; return true;
                case "hexagon": shape = OrtbShapeKind.Hexagon; return true;
                case "diamond": shape = OrtbShapeKind.Diamond; return true;
                case "triangle": shape = OrtbShapeKind.Triangle; return true;
                case "donut": shape = OrtbShapeKind.Donut; return true;
                case "square": shape = OrtbShapeKind.Square; return true;
                default: shape = OrtbShapeKind.Square; return false;
            }
        }
    }

    /// <summary>Asset declaration in <c>storyboard.cbor</c> key 5 (<c>assets</c>).</summary>
    public sealed class OrtbAsset
    {
        public OrtbAssetKind Kind { get; set; }
        public string Path { get; set; } = "";
        public Dictionary<ulong, byte[]> UnknownKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownEntries { get; set; }
    }

    /// <summary>
    /// Sprite, text, or shape object declared in <c>storyboard.cbor</c> key 7 (<c>objects</c>).
    /// An unknown future kind (<see cref="RawKind"/> &gt; 2) stays in the list as a placeholder to preserve indices.
    /// </summary>
    public sealed class OrtbObject
    {
        public OrtbObjectKind Kind { get; set; }
        public ulong RawKind { get; set; }
        public bool IsUnknown => RawKind > 2;
        public OrtbLayer Layer { get; set; } = OrtbLayer.Foreground;
        public long Z { get; set; }
        public OrtbAnchor Anchor { get; set; } = OrtbAnchor.Center;
        public OrtbAnchor Origin { get; set; } = OrtbAnchor.Center;
        public long StartTicks { get; set; }
        public long EndTicks { get; set; }
        public int? AssetIndex { get; set; }
        public string? Text { get; set; }
        public int FontSize { get; set; } = 32;
        public bool Bold { get; set; }
        public OrtbTextAlign Align { get; set; } = OrtbTextAlign.Left;
        public int Width { get; set; }
        public int Height { get; set; }
        public OrtbShapeKind Shape { get; set; } = OrtbShapeKind.Square;
        public Dictionary<ulong, byte[]> UnknownKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownEntries { get; set; }

        /// <summary>A copy that is drawn from <paramref name="startTicks"/> to <paramref name="endTicks"/>.</summary>
        internal OrtbObject WithTimes(long startTicks, long endTicks)
        {
            var copy = (OrtbObject)MemberwiseClone();
            copy.StartTicks = startTicks;
            copy.EndTicks = endTicks;
            return copy;
        }
    }

    /// <summary>One decoded change in a track; stored in CBOR as <c>[delta, duration, value]</c> or with <c>ease</c>.</summary>
    public readonly record struct OrtbKeyframe(
        long StartTicks,
        long DurationTicks,
        long? Value,
        OrtbEase Ease = OrtbEase.Linear);

    /// <summary>All changes of one mode on one channel of one target (<c>storyboard.cbor</c> key 8).</summary>
    public sealed class OrtbTrack
    {
        public OrtbTargetRef Target { get; set; }
        public OrtbChannel Channel { get; set; }
        public OrtbTrackMode Mode { get; set; } = OrtbTrackMode.Set;
        public List<OrtbKeyframe> Keyframes { get; set; } = new();
        public Dictionary<ulong, byte[]> UnknownKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownEntries { get; set; }

        /// <summary>A copy with <paramref name="keyframes"/> as its changes.</summary>
        internal OrtbTrack WithKeyframes(List<OrtbKeyframe> keyframes)
        {
            var copy = (OrtbTrack)MemberwiseClone();
            copy.Keyframes = keyframes;
            return copy;
        }
    }

    /// <summary>One envelope effect inside a reaction (<c>reaction[4]</c>).</summary>
    public sealed class OrtbEffect
    {
        public OrtbTargetRef Target { get; set; }
        public OrtbChannel Channel { get; set; }
        public long Amount { get; set; }
        public long AttackTicks { get; set; }
        public long HoldTicks { get; set; }
        public long ReleaseTicks { get; set; }
        public OrtbEase Ease { get; set; } = OrtbEase.Linear;
        public Dictionary<ulong, byte[]> UnknownKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownEntries { get; set; }
    }

    /// <summary>Declared event-driven reaction (<c>storyboard.cbor</c> key 9).</summary>
    public sealed class OrtbReaction
    {
        public OrtbTrigger Trigger { get; set; }
        public List<byte>? Keys { get; set; }
        public List<OrtmNoteKind>? NoteTypes { get; set; }
        public List<byte>? Judgments { get; set; }
        public List<OrtbEffect> Effects { get; set; } = new();
        public long? FromTicks { get; set; }
        public long? UntilTicks { get; set; }
        public Dictionary<ulong, byte[]> UnknownKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownEntries { get; set; }

        /// <summary>A copy that reacts from <paramref name="fromTicks"/> until <paramref name="untilTicks"/>.</summary>
        internal OrtbReaction WithTimes(long? fromTicks, long? untilTicks)
        {
            var copy = (OrtbReaction)MemberwiseClone();
            copy.FromTicks = fromTicks;
            copy.UntilTicks = untilTicks;
            return copy;
        }
    }

    /// <summary>Static text styling for typing sections (<c>storyboard.cbor</c> key 10).</summary>
    public sealed class OrtbTypingStyle
    {
        public int? Section { get; set; }
        public int? FontAssetIndex { get; set; }
        public int? FontSize { get; set; }
        public bool? Bold { get; set; }
        public OrtbTextAlign? Align { get; set; }
        public Dictionary<ulong, byte[]> UnknownKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownEntries { get; set; }
    }

    /// <summary>Decoded contents of an <c>.ortb</c> storyboard or generated timeline.</summary>
    public sealed class OrtbStoryboard
    {
        public int FormatMajorVersion { get; set; } = 1;
        public int FormatMinorVersion { get; set; }
        public int ApiVersion { get; set; } = 1;
        public string? Name { get; set; }
        public List<byte[]>? Charts { get; set; }

        /// <summary>
        /// When the first note of each chart in <see cref="Charts"/> started, in ticks, when the fixed times of this storyboard
        /// were written, or null when the file does not say (<see cref="MovedTo"/>).
        /// </summary>
        public List<long>? FirstTimes { get; set; }

        public ulong Seed { get; set; }
        public List<OrtbAsset> Assets { get; set; } = new();
        public List<string> Scripts { get; set; } = new();
        public List<OrtbObject> Objects { get; set; } = new();
        public List<OrtbTrack> Tracks { get; set; } = new();
        public List<OrtbReaction> Reactions { get; set; } = new();
        public List<OrtbTypingStyle> TypingStyles { get; set; } = new();
        public Dictionary<ulong, byte[]> UnknownKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownEntries { get; set; }

        /// <summary>Whether this storyboard applies to the chart with 32-byte identity <paramref name="chartHash"/>.</summary>
        public bool AppliesToChart(ReadOnlySpan<byte> chartHash)
        {
            if (Charts is null || Charts.Count == 0)
                return true;
            foreach (byte[] allowed in Charts)
            {
                if (allowed != null && allowed.AsSpan().SequenceEqual(chartHash))
                    return true;
            }
            return false;
        }

        /// <summary>Whether this storyboard applies to the chart with 64-char hex identity <paramref name="chartHashHex"/>.</summary>
        public bool AppliesToChart(string chartHashHex)
        {
            if (Charts is null || Charts.Count == 0)
                return true;
            if (string.IsNullOrEmpty(chartHashHex) || chartHashHex.Length != NotesIdentity.HexLength)
                return false;
            try
            {
                return AppliesToChart(Convert.FromHexString(chartHashHex));
            }
            catch (FormatException)
            {
                return false;
            }
        }

        /// <summary>
        /// This storyboard on the chart with the identity <paramref name="chartHash"/> whose first note starts at
        /// <paramref name="firstTicks"/>: a copy with every fixed song time moved by as much as the notes lie elsewhere than
        /// <see cref="FirstTimes"/> says, and without <see cref="FirstTimes"/>, so nothing moves twice. It is the storyboard
        /// itself when it names no first time for the chart. A time that would leave the range of times stays at its edge.
        /// </summary>
        public OrtbStoryboard MovedTo(ReadOnlySpan<byte> chartHash, long firstTicks)
        {
            if (Charts is null || FirstTimes is null)
                return this;
            int chart = 0;
            while (chart < Charts.Count && !Charts[chart].AsSpan().SequenceEqual(chartHash)) chart++;
            if (chart >= Charts.Count || chart >= FirstTimes.Count)
                return this;

            long madeAt = FirstTimes[chart];
            var moved = (OrtbStoryboard)MemberwiseClone();
            moved.FirstTimes = null;
            if (madeAt == firstTicks)
                return moved;
            moved.Objects = Objects.ConvertAll(o => o.WithTimes(Moved(o.StartTicks), Moved(o.EndTicks)));
            moved.Tracks = Tracks.ConvertAll(t => t.WithKeyframes(t.Keyframes.ConvertAll(k => k with { StartTicks = Moved(k.StartTicks) })));
            moved.Reactions = Reactions.ConvertAll(r => r.WithTimes(
                r.FromTicks is long start ? Moved(start) : null,
                r.UntilTicks is long end ? Moved(end) : null));
            return moved;

            long Moved(long ticks) => (long)Int128.Clamp(
                (Int128)ticks + firstTicks - madeAt, -OrtbLimits.MaxTimeMagnitudeTicks, OrtbLimits.MaxTimeMagnitudeTicks);
        }
    }

    /// <summary>
    /// Uniform read-only file access over a standalone <c>.ortb</c> archive, an <c>.ortm</c> package's
    /// <c>storyboard/</c> folder, or an unpacked storyboard directory on disk.
    /// </summary>
    public interface IOrtbFileSource
    {
        bool Contains(string relativePath);
        bool TryReadAllBytes(string relativePath, out byte[] data, long maxBytes = PackageArchive.MaxUnpackedBytes);
    }
}
