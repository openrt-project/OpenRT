using System.Numerics;
using OpenRT.Graphics;
using OpenRT.UI.Kit;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The set-up and the input shortcuts the colour picker tests share.</summary>
    internal static class ColourPickerTestKit
    {
        /// <summary>A colour control on the right of the canvas, so the panel opens to its left.</summary>
        internal static readonly RectangleF Control = new(1400f, 500f, 220f, 40f);

        internal static readonly ColourPickerLimits Limits = ColourPickerLimits.ForStandardCanvas(margin: 40f, lip: 0f);

        internal static ColourPicker Open(string hex = "#FF6A3D", ColourPickerMode mode = ColourPickerMode.Rgb, bool editHex = false) =>
            new(OpenRT.Framework.Graphics.Colour4.FromHex(hex), mode, Control, Limits, "Test colour", editHex);

        internal static Vector2 Centre(RectangleF rect) => new(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);

        internal static void Press(ColourPicker picker, Key key, ModifierKeys modifiers = ModifierKeys.None)
        {
            Assert.That(picker.HandleKey(key, modifiers), Is.True, $"{key} with {modifiers} is used by the picker");
        }

        internal static void Type(ColourPicker picker, string text)
        {
            foreach (char character in text) picker.HandleText(character);
        }

        internal static void Click(ColourPicker picker, Vector2 point)
        {
            picker.PointerDown(point);
            picker.PointerUp(point);
        }

        internal static void Tab(ColourPicker picker, int times = 1, bool backwards = false)
        {
            for (int i = 0; i < times; i++) Press(picker, Key.Tab, backwards ? ModifierKeys.Shift : ModifierKeys.None);
        }

        /// <summary>Puts the keyboard focus on <paramref name="part"/> by tabbing forward from wherever it is.</summary>
        internal static void FocusPart(ColourPicker picker, ColourPickerPart part)
        {
            for (int i = 0; i < 8 && picker.Snapshot.Focus != part; i++) Tab(picker);
            Assert.That(picker.Snapshot.Focus, Is.EqualTo(part));
        }

        internal static Vector2 SquarePoint(ColourPicker picker, float saturation, float brightness) =>
            ColourPickerLayout.SquareHandle(picker.Origin, saturation, brightness);

        internal static Vector2 ChannelCentre(ColourPicker picker, int index) => Centre(ColourPickerLayout.Channel(picker.Origin, index));
    }
}
