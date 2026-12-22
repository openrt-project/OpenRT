using OpenRT.Framework.Graphics;

namespace OpenRT.Skinning
{
    /// <summary>
    /// Invented skins that exercise each key look the game has, for visual snapshots. They are built in code, so they are
    /// not built in to the game's skin list and draw as skins read from a file do.
    /// </summary>
    public static class KeyLookSamples
    {
        /// <summary>
        /// A skin with the game's custom-skin colours: dark keys, a thick gold border, no labels, and a rose pressed key.
        /// </summary>
        public static SkinData CustomColours() => new()
        {
            Name = "Key look sample: custom colours",
            Colors = new SkinColors
            {
                KeyColor = "#14141f",
                KeyBorderColor = "#e8c547",
                KeyBorderThickness = 8f,
                KeyLabelEnabled = false,
                KeyPressedColor = "#d9468f",
                ApproachCircleColor = "#58d6ff"
            },
            Visual = new SkinVisual { ShapeType = "circle", ParticlesEnabled = false }
        };

        /// <summary>
        /// A skin with per-key colours, as an .rts skin carries them: a violet border and cream labels for every key, with
        /// separate fills, pressed fills, borders and labels for a few of them.
        /// </summary>
        public static SkinData PerKeyColours()
        {
            var skin = new SkinData
            {
                Name = "Key look sample: per-key colours",
                Colors = new SkinColors
                {
                    Border = "#7a6ff0",
                    Label = "#fff3c4",
                    LabelSize = 26f,
                    KeyBorderThickness = 4f,
                    KeyPressedColor = "#2ec4b6",
                    ApproachCircle = "#ffd166"
                },
                Visual = new SkinVisual { ShapeType = "rounded_square", ParticlesEnabled = false }
            };
            skin.Colors.KeyColors["f"] = "#3a1f4d";
            skin.Colors.KeyColors["j"] = "#1f3a4d";
            skin.Colors.KeyPressedColors["j"] = "#ff6b6b";
            skin.Colors.KeyBorderColors["a"] = "#ff6b6b";
            skin.Colors.KeyBorderColors["f"] = "#ff9f1c";
            skin.Colors.KeyLabelColors["s"] = "#7bdff2";
            return skin;
        }
    }
}
