using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Kit;
using Veldrid.Sdl2;

namespace OpenRT.UI.Preview
{
    /// <summary>
    /// The small "Caps Lock is on" pill above a typing box, and the rule for when it shows. It sits in the theme's raised
    /// surface with an accent dot, so it reads on any background the box does.
    /// </summary>
    public static class CapsLockIndicator
    {
        public static string Text => Texts.Play.CapitalsWarning();

        /// <summary>The gap between the pill and the top of the box.</summary>
        public const float GapToBox = 14f;

        private const float TextSize = 20f;
        private const float Height = 40f;

        /// <summary>The pill shows when the player turned the setting on, Caps Lock is on, and a typing box is on screen (fading in or out included).</summary>
        public static bool IsShown(bool settingOn, bool capsLockOn, bool sectionShown) => settingOn && capsLockOn && sectionShown;

        /// <summary>
        /// Whether Caps Lock is on now, from SDL's keyboard modifier state. SDL takes the lock keys' state from the operating
        /// system when the window gains keyboard focus and follows the key events after that, so a Caps Lock toggled before the
        /// game started is counted once the window has focus, while a toggle made with another window focused is seen only at
        /// the next focus. The key events carry no Caps Lock flag, which is why this reads the state directly. Call it from the
        /// thread that pumps window events.
        /// </summary>
        public static bool IsCapsLockOn() => (Sdl2Native.SDL_GetModState() & SDL_Keymod.Caps) != 0;

        /// <summary>The pill's rectangle for a box at <paramref name="box"/>: right edges aligned, <see cref="GapToBox"/> above it.</summary>
        public static RectangleF PillFor(RectangleF box, float textWidth)
        {
            float width = textWidth + 28f + 24f;
            return new RectangleF(box.Right - width, box.Y - GapToBox - Height, width, Height);
        }

        /// <summary>Draws the pill above <paramref name="box"/> at <paramref name="alpha"/>, the box's own opacity so the two fade together.</summary>
        public static void Draw(UiPainter p, RectangleF box, float alpha)
        {
            if (alpha <= 0f) return;
            var c = p.Skin.Colours;
            var pill = PillFor(box, p.Measure(Text, TextSize, FontFace.Text, FontWeight.SemiBold));
            float radius = pill.Height / 2f;
            p.Fill(pill, c.Raised.MultiplyAlpha(0.94f * alpha), radius);
            p.Outline(pill, radius, 1.5f, c.Muted.MultiplyAlpha(0.45f * alpha));
            p.Circle(pill.X + 22f, pill.Y + pill.Height / 2f, 5f, c.Accent.MultiplyAlpha(alpha));
            p.TextMiddle(Text, pill.X + 38f, pill.Y + pill.Height / 2f, TextSize, c.Text.MultiplyAlpha(alpha), FontFace.Text, FontWeight.SemiBold);
        }
    }
}
