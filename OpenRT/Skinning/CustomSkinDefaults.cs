using System;
using Newtonsoft.Json.Linq;
using OpenRT.Framework.Graphics;

namespace OpenRT.Skinning
{
    /// <summary>
    /// Rhythm Typer's custom-skin defaults (the colours its "Custom skin" editor starts from and resets to): what a skin
    /// shows in the skin editor where it sets nothing, and what a new "Custom skin" is made of, apart from its pressed key
    /// and that key's label, which take the player's accent.
    /// </summary>
    public static class CustomSkinDefaults
    {
        /// <summary>The name of the skin the editor opens when a built-in skin is selected.</summary>
        public const string SkinName = "Custom skin";

        public static readonly Colour4 Key = new((byte)31, (byte)31, (byte)51);
        public static readonly Colour4 Border = new((byte)71, (byte)71, (byte)91);
        public static readonly Colour4 Pressed = new((byte)59, (byte)130, (byte)246);
        public static readonly Colour4 Label = new((byte)226, (byte)232, (byte)240);
        public static readonly Colour4 LabelPressed = Colour4.White;
        public static readonly Colour4 Approach = new((byte)0, (byte)217, (byte)255);
        public static readonly Colour4 HoldFill = new(1f, 0f, 1f, 0.6f);
        public static readonly Colour4 HoldBorder = new(1f, 0f, 1f, 1f);
        public static readonly Colour4 HoldActive = new(1f, 0f, 1f, 0.8f);
        public static readonly Colour4 Simultaneous = new((byte)255, (byte)215, (byte)0);

        public const float BorderThickness = 2f;
        public const float LabelSize = 28f;
        public const float NoteThickness = 5f;
        public const float HoldNoteThickness = 3f;
        public const float HoldOpacity = 0.6f;

        /// <summary>
        /// Gives <paramref name="colors"/> the custom-skin defaults for the key, label and game element fields. Per-key maps,
        /// the simultaneous-note and snap colouring (which stay the player's own settings until a skin sets them) and every
        /// other field are left as they are.
        /// </summary>
        public static void Apply(SkinColors colors)
        {
            colors.KeyColor = Rgba(Key);
            colors.KeyBorderColor = Rgba(Border);
            colors.KeyBorderThickness = BorderThickness;
            colors.KeyPressedColor = Rgba(Pressed);
            colors.KeyLabelEnabled = true;
            colors.KeyLabelColor = Rgba(Label);
            colors.KeyLabelSize = LabelSize;
            colors.KeyLabelPressedColor = Rgba(LabelPressed);
            colors.ApproachCircleColor = Rgba(Approach);
            colors.ApproachCircleThickness = NoteThickness;
            colors.HoldNoteThickness = HoldNoteThickness;
            colors.HoldNoteColor = Rgba(HoldFill);
            colors.HoldNoteBorderColor = Rgba(HoldBorder);
            colors.HoldNoteActiveColor = Rgba(HoldActive);
            colors.HoldNoteOpacity = HoldOpacity;
            // The legacy forms would take precedence over the fields set above (see NoteColours).
            colors.ApproachCircle = null;
            colors.HoldNote = null;
            colors.HoldNoteActive = null;
        }

        /// <summary>A colour as Rhythm Typer stores it: an object with channels 0-255 and alpha 0-1.</summary>
        public static JObject Rgba(Colour4 colour) => new()
        {
            ["r"] = (int)Math.Round(Math.Clamp(colour.R, 0f, 1f) * 255f),
            ["g"] = (int)Math.Round(Math.Clamp(colour.G, 0f, 1f) * 255f),
            ["b"] = (int)Math.Round(Math.Clamp(colour.B, 0f, 1f) * 255f),
            ["a"] = Math.Round(Math.Clamp(colour.A, 0f, 1f), 3)
        };
    }
}
