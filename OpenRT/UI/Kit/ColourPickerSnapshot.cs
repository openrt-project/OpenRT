using System.Collections.Generic;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Localization;

namespace OpenRT.UI.Kit
{
    /// <summary>The channel set the number fields of a colour picker show.</summary>
    public enum ColourPickerMode
    {
        Rgb,
        Hsl,
        Hsb
    }

    /// <summary>
    /// A part of the colour picker the keyboard focus can be on. The values follow the Tab order, which wraps from the last field
    /// to the square.
    /// </summary>
    public enum ColourPickerPart
    {
        Square,
        Hue,
        Hex,
        Mode,
        Field1,
        Field2,
        Field3
    }

    /// <summary>
    /// What one drawn colour picker shows. The picker builds a new one on the update thread whenever something visible changed,
    /// and the draw thread reads it without changing it: its texts are built by the picker or once for the words in use, so
    /// drawing formats nothing and allocates nothing.
    /// </summary>
    public sealed class ColourPickerSnapshot
    {
        private readonly TextBuilt<string[]> values;

        internal ColourPickerSnapshot(TextBuilt<string[]> values, IReadOnlyList<KitControls.FieldEdit?> edits)
        {
            this.values = values;
            Edits = edits;
        }

        /// <summary>The top-left corner of the panel on the surface's canvas.</summary>
        public Vector2 Origin { get; init; }

        /// <summary>The colour now, opaque.</summary>
        public Colour4 Colour { get; init; }

        /// <summary>The colour the picker opened with, shown as the old half of the swatch pair.</summary>
        public Colour4 Original { get; init; }

        /// <summary>The colour at full saturation and brightness in <see cref="Hue"/>, which the square's right edge and the hue handle show.</summary>
        public Colour4 HueColour { get; init; }

        /// <summary>Degrees in [0, 360]; a gray or black keeps the hue it had.</summary>
        public float Hue { get; init; }

        public float Saturation { get; init; }

        public float Brightness { get; init; }

        /// <summary>The text of the hex field: "#RRGGBB" in capitals, or the draft while the field is typed in.</summary>
        public string Hex { get; init; } = "";

        /// <summary>The hex field is typed in.</summary>
        public bool HexEditing { get; init; }

        /// <summary>The whole hex text is selected: the next character replaces it.</summary>
        public bool HexSelected { get; init; }

        /// <summary>The draft is empty, and <see cref="Hex"/> holds the colour's text to show faintly in its place.</summary>
        public bool HexDraftEmpty { get; init; }

        public ColourPickerMode Mode { get; init; }

        /// <summary>The name of <see cref="Mode"/> as the closed dropdown shows it.</summary>
        public string ModeName => ColourPicker.ModeNames[(int)Mode];

        /// <summary>The mode dropdown's list is open.</summary>
        public bool ModeListOpen { get; init; }

        /// <summary>The row of the list the pointer or the keyboard is on.</summary>
        public int ModeHighlight { get; init; }

        /// <summary>The open list's rectangle.</summary>
        public RectangleF ModeListRect { get; init; }

        /// <summary>The three channel names of <see cref="Mode"/>.</summary>
        public IReadOnlyList<string> Labels => ColourPicker.LabelsOf(Mode);

        /// <summary>The three channel values as the number fields show them, with their units.</summary>
        public IReadOnlyList<string> Values => values.Value;

        /// <summary>The part the keyboard focus is on.</summary>
        public ColourPickerPart Focus { get; init; }

        /// <summary>The pointer is over the square's handle, or drags it.</summary>
        public bool SquareHandleHovered { get; init; }

        /// <summary>The pointer is over the hue strip's handle, or drags it.</summary>
        public bool HueHandleHovered { get; init; }

        /// <summary>The remark under a number field after a limited or rejected commit, or null.</summary>
        public string? Note => Remark?.Value;

        /// <summary>The words of <see cref="Note"/>, asked for again when the words in use change.</summary>
        internal TextBuilt<string>? Remark { get; init; }

        /// <summary>The number field (0 to 2) <see cref="Note"/> belongs to.</summary>
        public int NoteField { get; init; }

        /// <summary>The panel's height; it grows by a note row while <see cref="Note"/> shows.</summary>
        public float Height => ColourPickerLayout.HeightOf(Remark != null);

        /// <summary>The draft being typed into number field <paramref name="field"/> (0 to 2), or null when the field shows its value.</summary>
        public string? DraftOf(int field) => Edits[field]?.Draft;

        /// <summary>Whether the draft of number field <paramref name="field"/> is selected: the next character replaces it.</summary>
        public bool DraftSelected(int field) => Edits[field]?.Selected ?? false;

        /// <summary>For each number field the draft being typed in, or null when the field shows its value; built once so drawing allocates nothing.</summary>
        internal IReadOnlyList<KitControls.FieldEdit?> Edits { get; }
    }
}
