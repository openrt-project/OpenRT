using System;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;

namespace OpenRT.Storyboards
{
    /// <summary>
    /// Affine representation of an evaluated storyboard color channel in non-linear straight-alpha <c>0..255</c> space:
    /// <c>C = BaseWeight * Base + (FixedR, FixedG, FixedB, FixedA)</c>. Allows set changes starting from "no override"
    /// and overlapping reaction blends to compose without knowing the skin's base color during evaluation.
    /// </summary>
    public readonly struct OrtbColorState : IEquatable<OrtbColorState>
    {
        public readonly bool Active;
        public readonly float BaseWeight;
        public readonly float FixedR;
        public readonly float FixedG;
        public readonly float FixedB;
        public readonly float FixedA;

        public OrtbColorState(bool active, float baseWeight, float fixedR, float fixedG, float fixedB, float fixedA)
        {
            Active = active;
            BaseWeight = baseWeight;
            FixedR = fixedR;
            FixedG = fixedG;
            FixedB = fixedB;
            FixedA = fixedA;
        }

        /// <summary>Identity state representing "no override" (<c>Active == false</c>).</summary>
        public static OrtbColorState None => new(false, 1f, 0f, 0f, 0f, 0f);

        /// <summary>Creates a fully overridden color state from a packed <c>0xRRGGBBAA</c> integer.</summary>
        public static OrtbColorState FromRgba(uint rgba) => new(
            active: true,
            baseWeight: 0f,
            fixedR: (rgba >> 24) & 0xFF,
            fixedG: (rgba >> 16) & 0xFF,
            fixedB: (rgba >> 8) & 0xFF,
            fixedA: rgba & 0xFF);

        /// <summary>
        /// Linearly interpolates two affine color states by eased progress <paramref name="e"/>.
        /// Progress is intentionally unclamped so overshooting curves (such as <c>backOut</c>) compose accurately before final clamping.
        /// </summary>
        public static OrtbColorState Lerp(in OrtbColorState from, in OrtbColorState to, float e)
        {
            float fromW = from.Active ? from.BaseWeight : 1f;
            float fromR = from.Active ? from.FixedR : 0f;
            float fromG = from.Active ? from.FixedG : 0f;
            float fromB = from.Active ? from.FixedB : 0f;
            float fromA = from.Active ? from.FixedA : 0f;

            float toW = to.Active ? to.BaseWeight : 1f;
            float toR = to.Active ? to.FixedR : 0f;
            float toG = to.Active ? to.FixedG : 0f;
            float toB = to.Active ? to.FixedB : 0f;
            float toA = to.Active ? to.FixedA : 0f;

            float inv = 1f - e;
            return new OrtbColorState(
                active: true,
                baseWeight: fromW * inv + toW * e,
                fixedR: fromR * inv + toR * e,
                fixedG: fromG * inv + toG * e,
                fixedB: fromB * inv + toB * e,
                fixedA: fromA * inv + toA * e);
        }

        /// <summary>Blends this color state toward packed <c>0xRRGGBBAA</c> color <paramref name="targetRgba"/> by clamped <paramref name="weight"/>.</summary>
        public OrtbColorState BlendToward(uint targetRgba, float weight)
        {
            float k = Math.Clamp(weight, 0f, 1f);
            if (k <= 0f)
                return this;

            float bw = Active ? BaseWeight : 1f;
            float fr = Active ? FixedR : 0f;
            float fg = Active ? FixedG : 0f;
            float fb = Active ? FixedB : 0f;
            float fa = Active ? FixedA : 0f;
            float inv = 1f - k;

            float tr = (targetRgba >> 24) & 0xFF;
            float tg = (targetRgba >> 16) & 0xFF;
            float tb = (targetRgba >> 8) & 0xFF;
            float ta = targetRgba & 0xFF;

            return new OrtbColorState(
                active: true,
                baseWeight: bw * inv,
                fixedR: fr * inv + tr * k,
                fixedG: fg * inv + tg * k,
                fixedB: fb * inv + tb * k,
                fixedA: fa * inv + ta * k);
        }

        /// <summary>
        /// Resolves a color override channel against the part's skin/game <paramref name="baseColor"/>.
        /// RGB replaces the part's RGB (blended from <paramref name="baseColor"/> if fading from "no override"),
        /// and the override alpha multiplies <paramref name="baseColor"/>'s alpha (<c>docs/formats/ortb.md</c>).
        /// </summary>
        public Colour4 ResolveOverride(Colour4 baseColor)
        {
            if (!Active)
                return baseColor;

            float r = Math.Clamp((BaseWeight * (baseColor.R * 255f) + FixedR) / 255f, 0f, 1f);
            float g = Math.Clamp((BaseWeight * (baseColor.G * 255f) + FixedG) / 255f, 0f, 1f);
            float b = Math.Clamp((BaseWeight * (baseColor.B * 255f) + FixedB) / 255f, 0f, 1f);
            // An override with alpha 0xFF keeps the part's own alpha; fading from "no override" interpolates that multiplier from 255.
            float alphaMultiplier = Math.Clamp((BaseWeight * 255f + FixedA) / 255f, 0f, 1f);
            return new Colour4(r, g, b, Math.Clamp(baseColor.A * alphaMultiplier, 0f, 1f));
        }

        /// <summary>
        /// Resolves a tint channel (<c>object.color</c> or <c>background.color</c>) whose "no override" default is opaque white.
        /// </summary>
        public Colour4 ResolveTint()
        {
            if (!Active)
                return Colour4.White;

            float r = Math.Clamp((BaseWeight * 255f + FixedR) / 255f, 0f, 1f);
            float g = Math.Clamp((BaseWeight * 255f + FixedG) / 255f, 0f, 1f);
            float b = Math.Clamp((BaseWeight * 255f + FixedB) / 255f, 0f, 1f);
            float a = Math.Clamp((BaseWeight * 255f + FixedA) / 255f, 0f, 1f);
            return new Colour4(r, g, b, a);
        }

        public bool Equals(OrtbColorState other) =>
            Active == other.Active &&
            BaseWeight.Equals(other.BaseWeight) &&
            FixedR.Equals(other.FixedR) &&
            FixedG.Equals(other.FixedG) &&
            FixedB.Equals(other.FixedB) &&
            FixedA.Equals(other.FixedA);

        public override bool Equals(object? obj) => obj is OrtbColorState other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Active, BaseWeight, FixedR, FixedG, FixedB, FixedA);
        public static bool operator ==(OrtbColorState left, OrtbColorState right) => left.Equals(right);
        public static bool operator !=(OrtbColorState left, OrtbColorState right) => !left.Equals(right);
    }

    public struct OrtbPlayfieldState
    {
        public float X;
        public float Y;
        public float Rotation;
        public float Scale;
        public float ScaleX;
        public float ScaleY;
        public float Alpha;
        public float PivotX;
        public float PivotY;

        public static OrtbPlayfieldState Default => new() { Scale = 1f, ScaleX = 1f, ScaleY = 1f, Alpha = 1f };
    }

    public struct OrtbCameraState
    {
        public float X;
        public float Y;
        public float Rotation;
        public float Zoom;

        public static OrtbCameraState Default => new() { Zoom = 1f };
    }

    public struct OrtbBackgroundState
    {
        public float X;
        public float Y;
        public float Rotation;
        public float Scale;
        public float Dim;
        public OrtbColorState Color;

        public static OrtbBackgroundState Default => new() { Scale = 1f, Color = OrtbColorState.None };
    }

    public struct OrtbHudState
    {
        public float X;
        public float Y;
        public float Rotation;
        public float Scale;
        public float ScaleX;
        public float ScaleY;
        public float Alpha;

        public static OrtbHudState Default => new() { Scale = 1f, ScaleX = 1f, ScaleY = 1f, Alpha = 1f };
    }

    public struct OrtbKeyState
    {
        public float X;
        public float Y;
        public float Rotation;
        public float Scale;
        public float Alpha;
        public OrtbColorState Fill;
        public OrtbColorState Border;
        public OrtbColorState Label;
        public OrtbColorState Glow;

        public static OrtbKeyState Default => new()
        {
            Scale = 1f,
            Alpha = 1f,
            Fill = OrtbColorState.None,
            Border = OrtbColorState.None,
            Label = OrtbColorState.None,
            Glow = OrtbColorState.None
        };
    }

    public struct OrtbNoteState
    {
        public float X;
        public float Y;
        public float Rotation;
        public float Scale;
        public float Alpha;
        public OrtbColorState Fill;

        public static OrtbNoteState Default => new() { Scale = 1f, Alpha = 1f, Fill = OrtbColorState.None };
    }

    public struct OrtbRingState
    {
        public float Scale;
        public float Alpha;
        public bool HasThicknessOverride;
        public float ThicknessPx;
        public OrtbColorState Color;
        public OrtbColorState ColorEnd;

        public static OrtbRingState Default => new()
        {
            Scale = 1f,
            Alpha = 1f,
            HasThicknessOverride = false,
            ThicknessPx = 0f,
            Color = OrtbColorState.None,
            ColorEnd = OrtbColorState.None
        };
    }

    public struct OrtbTypingState
    {
        public float X;
        public float Y;
        public float Rotation;
        public float Scale;
        public float Alpha;
        public OrtbColorState ColorTyped;
        public OrtbColorState ColorPending;
        public OrtbColorState ColorCurrent;

        public static OrtbTypingState Default => new()
        {
            Scale = 1f,
            Alpha = 1f,
            ColorTyped = OrtbColorState.None,
            ColorPending = OrtbColorState.None,
            ColorCurrent = OrtbColorState.None
        };
    }

    public struct OrtbObjectState
    {
        public bool Visible;
        public float X;
        public float Y;
        public float Rotation;
        public float Scale;
        public float ScaleX;
        public float ScaleY;
        public float Alpha;
        public OrtbColorState Color;

        public static OrtbObjectState Default => new()
        {
            Visible = false,
            Scale = 1f,
            ScaleX = 1f,
            ScaleY = 1f,
            Alpha = 1f,
            Color = OrtbColorState.None
        };
    }

    /// <summary>
    /// Flat, preallocated per-frame storyboard evaluation buffer reused across frames with zero heap allocations.
    /// </summary>
    public sealed class StoryboardFrameState
    {
        public OrtbPlayfieldState Playfield;
        public OrtbCameraState Camera;
        public OrtbBackgroundState Background;
        public OrtbHudState Hud;
        public OrtbKeyState[] Keys { get; }
        public OrtbNoteState[] Notes { get; }
        public OrtbRingState[] Rings { get; }
        public OrtbTypingState[] TypingSections { get; }
        public OrtbObjectState[] Objects { get; }

        internal double[] NumericScratch;
        internal bool[] NumericActiveScratch;
        internal OrtbColorState[] ColorScratch;

        public StoryboardFrameState(int typingSectionCount = 0, int objectCount = 0)
            : this(typingSectionCount, objectCount, 0, 0)
        {
        }

        internal StoryboardFrameState(int typingSectionCount, int objectCount, int numericSlotCount, int colorSlotCount)
        {
            if (typingSectionCount < 0)
                throw new ArgumentOutOfRangeException(nameof(typingSectionCount), typingSectionCount, "ERR_ORTB_FRAME_STATE_INVALID: typing section count must be non-negative.");
            if (objectCount < 0)
                throw new ArgumentOutOfRangeException(nameof(objectCount), objectCount, "ERR_ORTB_FRAME_STATE_INVALID: object count must be non-negative.");

            Keys = new OrtbKeyState[FormatKeys.KeyCount];
            Notes = new OrtbNoteState[FormatKeys.KeyCount];
            Rings = new OrtbRingState[FormatKeys.KeyCount];
            TypingSections = typingSectionCount == 0 ? Array.Empty<OrtbTypingState>() : new OrtbTypingState[typingSectionCount];
            Objects = objectCount == 0 ? Array.Empty<OrtbObjectState>() : new OrtbObjectState[objectCount];
            NumericScratch = numericSlotCount <= 0 ? Array.Empty<double>() : new double[numericSlotCount];
            NumericActiveScratch = numericSlotCount <= 0 ? Array.Empty<bool>() : new bool[numericSlotCount];
            ColorScratch = colorSlotCount <= 0 ? Array.Empty<OrtbColorState>() : new OrtbColorState[colorSlotCount];

            ResetToDefaults();
        }

        internal void EnsureScratchCapacity(int numericSlotCount, int colorSlotCount)
        {
            if (NumericScratch.Length < numericSlotCount)
            {
                NumericScratch = new double[numericSlotCount];
                NumericActiveScratch = new bool[numericSlotCount];
            }
            if (ColorScratch.Length < colorSlotCount)
                ColorScratch = new OrtbColorState[colorSlotCount];
        }

        /// <summary>Resets every target and channel in this buffer to its <c>docs/formats/ortb.md</c> default without allocating.</summary>
        public void ResetToDefaults()
        {
            Playfield = OrtbPlayfieldState.Default;
            Camera = OrtbCameraState.Default;
            Background = OrtbBackgroundState.Default;
            Hud = OrtbHudState.Default;

            Array.Fill(Keys, OrtbKeyState.Default);
            Array.Fill(Notes, OrtbNoteState.Default);
            Array.Fill(Rings, OrtbRingState.Default);
            if (TypingSections.Length > 0)
                Array.Fill(TypingSections, OrtbTypingState.Default);
            if (Objects.Length > 0)
                Array.Fill(Objects, OrtbObjectState.Default);
        }
    }
}
