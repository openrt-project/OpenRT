using System;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Typing;
using OpenRT.Skinning;
using OpenRT.UI.Kit;

namespace OpenRT.UI.Preview
{
    /// <summary>
    /// The look of a typing box. Colors come from the UI theme so light and dark themes both
    /// work, except where the active skin sets them; sizes are pixels on the 1080p canvas.
    /// </summary>
    /// <param name="TextSize">The em size of the text.</param>
    /// <param name="Padding">The space between the box edge and the text.</param>
    /// <param name="LineSpacing">The line pitch as a multiple of <paramref name="TextSize"/>.</param>
    /// <param name="MaxTextWidth">The widest a line may be before the text wraps at a space.</param>
    /// <param name="Background">The box fill.</param>
    /// <param name="Border">The thin outline.</param>
    /// <param name="Correct">Characters typed correctly.</param>
    /// <param name="Incorrect">A wrong character, and the underline and tint behind it.</param>
    /// <param name="Current">The character to type next.</param>
    /// <param name="Glow">The soft light behind the current character, and its underline.</param>
    /// <param name="Pending">Characters not typed yet.</param>
    /// <param name="TimeTrack">The time bar's empty part.</param>
    /// <param name="TimeFill">The time bar's remaining time.</param>
    public sealed record TypingStyle(
        float TextSize, float Padding, float LineSpacing, float CornerRadius, float BorderWidth, float MaxTextWidth,
        Colour4 Background, Colour4 Border, Colour4 Correct, Colour4 Incorrect, Colour4 Current, Colour4 Glow, Colour4 Pending,
        Colour4 TimeTrack, Colour4 TimeFill)
    {
        /// <summary>The glow behind the current character: this many faint halos, then its slot, at these opacities.</summary>
        public const int GlowHalos = 3;
        public const float GlowHaloAlpha = 0.07f;
        public const float GlowSlotAlpha = 0.16f;

        /// <summary>
        /// The share of those opacities the glow is drawn with: less than 1 where the theme's glow would otherwise leave the
        /// current character under the contrast text needs. A glow the skin names is drawn as named.
        /// </summary>
        public float GlowStrength { get; init; } = 1f;

        /// <summary>The time bar's size: about 500 x 8, rounded.</summary>
        public const float TimeBarWidth = 500f;
        public const float TimeBarHeight = 8f;

        /// <summary>The gap between the box and the time bar.</summary>
        public const float TimeBarGap = 30f;

        /// <summary>The space kept between the time bar and the keyboard's highest point.</summary>
        public const float KeyboardClearance = 16f;

        /// <summary>
        /// The lowest a box's bottom edge may be so its time bar ends <see cref="KeyboardClearance"/> above the keyboard, whose
        /// highest point on the canvas is <paramref name="keyboardTop"/>.
        /// </summary>
        public static float BoxBottomLimit(float keyboardTop) => keyboardTop - KeyboardClearance - TimeBarHeight - TimeBarGap;

        // How opaque the theme's box fill and outline are: a section's, and the fainter free box's.
        private const float SectionBackgroundAlpha = 0.94f;
        private const float SectionBorderAlpha = 0.45f;
        private const float FreeBackgroundAlpha = 0.8f;
        private const float FreeBorderAlpha = 0.3f;

        /// <summary>The look of the box a section shows, following the UI theme in every part.</summary>
        public static TypingStyle Section(UiColours c, float cornerRadius)
        {
            var background = c.Raised.MultiplyAlpha(SectionBackgroundAlpha);
            var glow = GlowInBox(c, background);
            float strength = ReadableGlow(glow, background, c.Text);
            // The time bar lies outside the box, on the playfield, which is dark in a light theme too.
            return new(
                TextSize: 54f, Padding: 24f, LineSpacing: 1.2f, CornerRadius: cornerRadius, BorderWidth: 2f, MaxTextWidth: 1400f,
                Background: background, Border: c.Muted.MultiplyAlpha(SectionBorderAlpha),
                Correct: TypedInBox(c, background, glow, strength), Incorrect: c.Danger, Current: c.Text, Glow: glow, Pending: c.Muted,
                TimeTrack: c.Muted.MultiplyAlpha(0.35f), TimeFill: c.AccentOn(Colour4.Black))
            {
                GlowStrength = strength
            };
        }

        // How much of the glow's opacity leaves the current character readable on it.
        private static float ReadableGlow(Colour4 glow, Colour4 background, Colour4 current)
        {
            static float Stacked(float strength) =>
                1f - MathF.Pow(1f - GlowHaloAlpha * strength, GlowHalos) * (1f - GlowSlotAlpha * strength);

            var box = UiPainter.Over(background, Colour4.Black);
            float most = UiColourMath.Wash(glow, box, Stacked(1f), current).A;
            float strength = 1f;
            while (strength > 0f && Stacked(strength) > most) strength -= 0.02f;
            return Math.Max(strength, 0f);
        }

        // The accent as it reads in a box with this fill over the playfield: typed characters are text (the skin may make
        // them small), the glow and the underline are shapes. The letters just typed lie on the current character's halos,
        // which reach past it, so they read on those too.
        private static Colour4 TypedInBox(UiColours c, Colour4 background, Colour4 glow, float glowStrength)
        {
            var box = UiPainter.Over(background, Colour4.Black);
            var lit = box;
            for (int i = 0; i < GlowHalos; i++) lit = UiPainter.Over(glow.MultiplyAlpha(GlowHaloAlpha * glowStrength), lit);
            return UiColourMath.ReadableOn(c.AccentOn(box, UiContrastCheck.NormalText), UiContrastCheck.NormalText, box, lit);
        }

        private static Colour4 GlowInBox(UiColours c, Colour4 background) => c.AccentOn(UiPainter.Over(background, Colour4.Black));

        /// <summary>
        /// The look of the box a section shows: the UI theme's, with every part the skin sets taken from the skin instead. A size
        /// outside <see cref="TypingSkinKeys"/>'s range is held to it, so a skin file cannot make the box unreadable.
        /// </summary>
        public static TypingStyle Section(UiColours c, float cornerRadius, SkinColors skin)
        {
            var themed = Section(c, cornerRadius);
            var background = Colour4.FromObject(skin.TypingBackgroundColor, themed.Background);
            var current = Colour4.FromObject(skin.TypingCurrentCharColor, themed.Current);
            var glow = Colour4.FromObject(skin.TypingGlowColor, GlowInBox(c, background));
            float strength = skin.TypingGlowColor == null ? ReadableGlow(glow, background, current) : 1f;
            return themed with
            {
                GlowStrength = strength,
                TextSize = Clamped(skin.TypingTextSize, TypingSkinKeys.MinTextSize, TypingSkinKeys.MaxTextSize, themed.TextSize),
                Padding = Clamped(skin.TypingPadding, TypingSkinKeys.MinPadding, TypingSkinKeys.MaxPadding, themed.Padding),
                Background = background,
                Border = Colour4.FromObject(skin.TypingBorderColor, themed.Border),
                Correct = Colour4.FromObject(skin.CorrectCharColor, TypedInBox(c, background, glow, strength)),
                Incorrect = Colour4.FromObject(skin.IncorrectCharColor, themed.Incorrect),
                Current = current,
                Glow = glow,
                Pending = Colour4.FromObject(skin.TypingPendingCharColor, themed.Pending),
                TimeTrack = Colour4.FromObject(skin.TypingTimeBarTrackColor, themed.TimeTrack),
                TimeFill = Colour4.FromObject(skin.TypingTimeBarColor, themed.TimeFill)
            };
        }

        /// <summary>
        /// The look of the free typing box: smaller and quieter than a section's, so it never competes with the notes. Typed text
        /// is <see cref="Correct"/>, the caret is <see cref="Glow"/>, and the time bar parts are not drawn.
        /// </summary>
        public static TypingStyle Free(UiColours c, float cornerRadius) => Section(c, cornerRadius) with
        {
            TextSize = 36f, Padding = 18f, MaxTextWidth = 900f, BorderWidth = 1.5f,
            Background = c.Raised.MultiplyAlpha(FreeBackgroundAlpha), Border = c.Muted.MultiplyAlpha(FreeBorderAlpha),
            Correct = c.Text, Current = c.Text, Pending = c.Muted
        };

        /// <summary>
        /// The look of the free typing box: the UI theme's, with every color the skin sets taken from the skin instead. The size, padding
        /// and wrap width stay the free box's own, because the skin's typing sizes are for a section's box. The skin's background and
        /// border are the section box's, so they are made fainter by the share the theme's free box is fainter by.
        /// </summary>
        public static TypingStyle Free(UiColours c, float cornerRadius, SkinColors skin)
        {
            var themed = Free(c, cornerRadius);
            // A value no color parses to, so a skin color that is set (whatever it is) is told from one that is not.
            var unset = new Colour4(-1f, -1f, -1f, -1f);
            var background = Colour4.FromObject(skin.TypingBackgroundColor, unset);
            var border = Colour4.FromObject(skin.TypingBorderColor, unset);
            return themed with
            {
                Background = background == unset ? themed.Background : background.MultiplyAlpha(FreeBackgroundAlpha / SectionBackgroundAlpha),
                Border = border == unset ? themed.Border : border.MultiplyAlpha(FreeBorderAlpha / SectionBorderAlpha),
                Correct = Colour4.FromObject(skin.CorrectCharColor, themed.Correct),
                Incorrect = Colour4.FromObject(skin.IncorrectCharColor, themed.Incorrect),
                Current = Colour4.FromObject(skin.TypingCurrentCharColor, themed.Current),
                Glow = Colour4.FromObject(skin.TypingGlowColor, background == unset ? themed.Glow : GlowInBox(c, background)),
                Pending = Colour4.FromObject(skin.TypingPendingCharColor, themed.Pending)
            };
        }

        private static float Clamped(float? value, float min, float max, float fallback) =>
            value is float v && !float.IsNaN(v) ? Math.Clamp(v, min, max) : fallback;

        /// <summary>How this style wraps text.</summary>
        public TypingBoxMetrics Metrics => new(Padding, LineSpacing, MaxTextWidth);
    }
}
