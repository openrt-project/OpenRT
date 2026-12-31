using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.Skinning;
using Veldrid;

namespace OpenRT.UI.Kit
{
    /// <summary>What a surface learns from polling a colour picker.</summary>
    public enum ColourPickerResult
    {
        /// <summary>Nothing for the surface to do.</summary>
        None,

        /// <summary>The colour differs from the one last reported: show it now, as a live preview.</summary>
        Changed,

        /// <summary>
        /// The picker closed and keeps its colour: apply <see cref="ColourPicker.Colour"/> if it is not what the surface last showed,
        /// then end the session.
        /// </summary>
        ClosedKeep,

        /// <summary>The picker closed and gives the colour up: put <see cref="ColourPicker.Opening"/> back, then end the session.</summary>
        ClosedRevert
    }

    /// <param name="Result">What to do with the colour.</param>
    /// <param name="ModeChanged">The channel mode changed since the last poll, so the surface can remember <see cref="ColourPicker.Mode"/>.</param>
    public readonly record struct ColourPickerUpdate(ColourPickerResult Result, bool ModeChanged);

    /// <summary>
    /// The state of one colour picker session: the colour being edited, which part has the keyboard focus, the typed fields and
    /// the open mode list. The picker edits a colour only, never its alpha. A surface creates one when a colour control is
    /// opened, feeds it the pointer and the keys while <see cref="IsOpen"/>, polls <see cref="Poll"/> every update, and hands
    /// <see cref="Snapshot"/> to the draw thread.
    /// <para>
    /// The colour is kept as hue, saturation and value, so a gray still has the hue it passed through and a field that is
    /// committed unchanged cannot move it. A field edit changes the value from that field's own model: red, green and blue
    /// from the 8-bit colour (a gray result keeps the hue), hue, saturation and lightness through HSL, hue, saturation and
    /// brightness directly. The colour the picker reports is always whole 8-bit channels, so the hex text, the red, green and
    /// blue fields and <see cref="Colour"/> agree.
    /// </para>
    /// <para>
    /// The picker is modal for the keyboard: <see cref="HandleKey"/> uses every key except a Control or Alt chord, which the
    /// surface keeps for its own shortcuts. It holds no locks and belongs to the update thread; only <see cref="Snapshot"/> is
    /// handed on.
    /// </para>
    /// </summary>
    public sealed class ColourPicker
    {
        /// <summary>The names of <see cref="ColourPickerMode"/> in the order of its values, as the mode dropdown lists them.</summary>
        internal static string[] ModeNames => ModeWords.Value;

        private static readonly TextBuilt<string[]> ModeWords = new(() => new[]
        {
            Texts.Common.ColourModelRgb(), Texts.Common.ColourModelHsl(), Texts.Common.ColourModelHsb()
        });

        // The letters beside the three number fields of each mode, in the order of the modes.
        internal static IReadOnlyList<string> LabelsOf(ColourPickerMode channels) => ChannelLabels.Value[(int)channels];

        private static readonly TextBuilt<string[][]> ChannelLabels = new(() => new[]
        {
            new[] { Texts.Common.ChannelRed(), Texts.Common.ChannelGreen(), Texts.Common.ChannelBlue() },
            new[] { Texts.Common.ChannelHue(), Texts.Common.ChannelSaturation(), Texts.Common.ChannelLightness() },
            new[] { Texts.Common.ChannelHue(), Texts.Common.ChannelSaturation(), Texts.Common.ChannelBrightness() }
        });

        private const float KeyStep = 0.01f;
        private const float BigKeyStep = 0.10f;
        private const float HueKeyStep = 1f;
        private const float BigHueKeyStep = 10f;
        private const float HandleHitRadius = ColourPickerLayout.HandleRadius + ColourPickerLayout.HandleGrowth + 1f;

        private enum Drag
        {
            None,
            Square,
            Hue
        }

        private readonly ColourPickerLimits limits;
        private readonly Vector2 origin;
        private readonly Colour4 opening;
        private readonly int openingPacked;
        private readonly (float Hue, float Saturation, float Brightness) openingModel;

        // The canonical colour. Hue is in [0, 360], saturation and value in [0, 1].
        private float hue;
        private float saturation;
        private float brightness;
        private Colour4 colour;
        private int packed;

        private ColourPickerMode mode;
        private ColourPickerPart focus = ColourPickerPart.Square;
        private bool open = true;
        private Drag drag;
        private bool squareHover;
        private bool hueHover;
        private bool listOpen;
        private int highlight;

        private HexFieldEdit? hexEdit;
        private (float Hue, float Saturation, float Brightness) hexBefore;
        private int hexBeforePacked;
        private bool hexTouched;
        private NumberFieldEdit? fieldEdit;
        private int editField;
        private bool fieldTouched;
        private int fieldShown;
        private TextBuilt<string>? note;
        private int noteField;

        private int reported;
        private ColourPickerResult closing;
        private bool modeChanged;

        private ColourPickerSnapshot snapshot;
        private ViewKey shown;

        /// <param name="opening">The colour the control holds now; its alpha is ignored.</param>
        /// <param name="mode">The channel mode the number fields start in.</param>
        /// <param name="anchor">The whole colour control (swatch and hex field) on the surface's canvas; the panel opens beside it.</param>
        /// <param name="limits">The room the panel may use on that canvas.</param>
        /// <param name="rowLabel">The name of the colour being edited, for the surface's undo text.</param>
        /// <param name="editHex">Start with the hex field typed in and its text selected, as when the picker is opened from the keyboard.</param>
        public ColourPicker(Colour4 opening, ColourPickerMode mode, RectangleF anchor, ColourPickerLimits limits, string rowLabel, bool editHex = false)
        {
            this.limits = limits;
            this.mode = mode;
            RowLabel = rowLabel;
            this.opening = UiColourMath.ToEightBit(opening);
            openingPacked = Pack(this.opening);
            (hue, saturation, brightness) = UiColourMath.ToHsv(this.opening);
            openingModel = (hue, saturation, brightness);
            SetColour();
            reported = packed;
            origin = ColourPickerPlacement.Place(anchor, ColourPickerLayout.Width, ColourPickerLayout.BaseHeight, ColourPickerLayout.NoteHeight, limits);
            if (editHex)
            {
                focus = ColourPickerPart.Hex;
                BeginHex();
            }
            snapshot = BuildSnapshot();
            shown = BuildKey();
        }

        /// <summary>The name of the colour being edited, as the surface gave it.</summary>
        public string RowLabel { get; }

        /// <summary>The colour the picker opened with, opaque.</summary>
        public Colour4 Opening => opening;

        /// <summary>The colour now, opaque, in whole 8-bit channels.</summary>
        public Colour4 Colour => colour;

        /// <summary>The colour now as "#RRGGBB".</summary>
        public string Hex => HexColour.Format(colour);

        /// <summary>Whether the colour is not the one the picker opened with.</summary>
        public bool DiffersFromOpening => packed != openingPacked;

        /// <summary>The channel mode the number fields show now.</summary>
        public ColourPickerMode Mode => mode;

        /// <summary>False once the picker closed; it then uses no more input.</summary>
        public bool IsOpen => open;

        /// <summary>The top-left corner of the panel.</summary>
        public Vector2 Origin => origin;

        /// <summary>
        /// What to draw. It is replaced only when something visible changed, so the same instance comes back while nothing did.
        /// </summary>
        public ColourPickerSnapshot Snapshot => snapshot;

        /// <summary>
        /// Whether <paramref name="canvasPoint"/> is over the panel or the open mode list, lips included; false for a point that
        /// is not finite. A press outside is the surface's cue for <see cref="LightDismiss"/>, which keeps the color.
        /// </summary>
        public bool Contains(Vector2 canvasPoint)
        {
            if (!open || !IsFinite(canvasPoint)) return false;
            var panel = ColourPickerLayout.Panel(origin, note != null);
            if (new RectangleF(panel.X, panel.Y, panel.Width, panel.Height + limits.Lip).Contains(canvasPoint)) return true;
            if (!listOpen) return false;
            var list = ColourPickerLayout.ModeList(origin, limits);
            return new RectangleF(list.X, list.Y, list.Width, list.Height + limits.Lip).Contains(canvasPoint);
        }

        /// <summary>
        /// Takes what the surface needs to do now: at most one result per call, and a colour change is reported once. A closed
        /// picker reports its close once.
        /// </summary>
        public ColourPickerUpdate Poll()
        {
            var result = ColourPickerResult.None;
            if (closing != ColourPickerResult.None)
            {
                result = closing;
                closing = ColourPickerResult.None;
                reported = packed;
            }
            else if (open && packed != reported)
            {
                result = ColourPickerResult.Changed;
                reported = packed;
            }
            bool changedMode = modeChanged;
            modeChanged = false;
            return new ColourPickerUpdate(result, changedMode);
        }

        /// <summary>
        /// Ends the session keeping the colour, as a press outside the panel does: a field being typed in is committed first.
        /// </summary>
        public void LightDismiss()
        {
            if (!open) return;
            EndEdit(commit: true);
            Close(ColourPickerResult.ClosedKeep);
            Publish();
        }

        // ---------------------------------------------------------------- pointer

        /// <summary>
        /// A press of the primary button; returns whether the picker used it, which it does for any point over the panel or the
        /// open list. A press elsewhere is not used and changes nothing. Pressing a part focuses it, and a field starts to be typed
        /// in with its text selected; pressing anything else ends a field being typed in, keeping its draft. A point that is not
        /// finite is used and ignored, so a broken canvas transform cannot dismiss the picker.
        /// </summary>
        public bool PointerDown(Vector2 canvasPoint)
        {
            if (!open) return false;
            if (!IsFinite(canvasPoint)) return true;
            if (!Contains(canvasPoint)) return false;
            if (listOpen)
            {
                PressList(canvasPoint);
                Publish();
                return true;
            }

            if (ColourPickerLayout.Hex(origin).Contains(canvasPoint))
            {
                focus = ColourPickerPart.Hex;
                BeginHex();
            }
            else if (ColourPickerLayout.Mode(origin).Contains(canvasPoint))
            {
                EndEdit(commit: true);
                focus = ColourPickerPart.Mode;
                OpenList();
            }
            else if (FieldAt(canvasPoint) is { } field)
            {
                focus = ColourPickerPart.Field1 + field;
                BeginField(field);
            }
            else if (OverSquare(canvasPoint))
            {
                EndEdit(commit: true);
                focus = ColourPickerPart.Square;
                ClearNote();
                drag = Drag.Square;
                ApplySquare(canvasPoint);
            }
            else if (OverHue(canvasPoint))
            {
                EndEdit(commit: true);
                focus = ColourPickerPart.Hue;
                ClearNote();
                drag = Drag.Hue;
                ApplyHue(canvasPoint);
            }
            else
            {
                EndEdit(commit: true);
            }
            Publish();
            return true;
        }

        /// <summary>
        /// The pointer moved: continues a drag, which follows the pointer wherever it goes, and updates what is hovered. A point
        /// that is not finite is ignored.
        /// </summary>
        public void PointerMoved(Vector2 canvasPoint)
        {
            if (!open || !IsFinite(canvasPoint)) return;
            switch (drag)
            {
                case Drag.Square:
                    ApplySquare(canvasPoint);
                    break;
                case Drag.Hue:
                    ApplyHue(canvasPoint);
                    break;
                default:
                    squareHover = Near(ColourPickerLayout.SquareHandle(origin, saturation, brightness), canvasPoint);
                    hueHover = Near(ColourPickerLayout.HueHandle(origin, hue), canvasPoint);
                    break;
            }
            if (listOpen && ListSlotAt(canvasPoint) is { } slot) highlight = slot;
            Publish();
        }

        /// <summary>
        /// The primary button went up: ends a drag at the pointer's place. A point that is not finite ends the drag where it was.
        /// </summary>
        public void PointerUp(Vector2 canvasPoint)
        {
            if (!open || drag == Drag.None) return;
            if (IsFinite(canvasPoint))
            {
                if (drag == Drag.Square) ApplySquare(canvasPoint);
                else ApplyHue(canvasPoint);
                squareHover = Near(ColourPickerLayout.SquareHandle(origin, saturation, brightness), canvasPoint);
                hueHover = Near(ColourPickerLayout.HueHandle(origin, hue), canvasPoint);
            }
            drag = Drag.None;
            Publish();
        }

        private static bool IsFinite(Vector2 point) => float.IsFinite(point.X) && float.IsFinite(point.Y);

        /// <summary>Forgets what the pointer was over, as when it leaves the window; a drag goes on.</summary>
        public void ClearHover()
        {
            if (!open) return;
            squareHover = false;
            hueHover = false;
            Publish();
        }

        /// <summary>Drops a drag and the hover, as when the window loses the pointer.</summary>
        public void CancelPointer()
        {
            if (!open) return;
            drag = Drag.None;
            squareHover = false;
            hueHover = false;
            Publish();
        }

        private void PressList(Vector2 point)
        {
            if (ListSlotAt(point) is { } slot)
            {
                SetMode((ColourPickerMode)slot);
                focus = ColourPickerPart.Mode;
            }
            MenuClick.Ask();
            CloseList();
        }

        private int? ListSlotAt(Vector2 point)
        {
            var list = ColourPickerLayout.ModeList(origin, limits);
            for (int slot = 0; slot < ColourPickerLayout.ModeCount; slot++)
            {
                if (ColourPickerLayout.ModeOption(list, slot).Contains(point)) return slot;
            }
            return null;
        }

        private int? FieldAt(Vector2 point)
        {
            for (int i = 0; i < 3; i++)
            {
                if (ColourPickerLayout.Channel(origin, i).Contains(point)) return i;
            }
            return null;
        }

        // A handle on the square's edge reaches past the square, and a press on it still takes hold of it.
        private bool OverSquare(Vector2 point) =>
            ColourPickerLayout.Square(origin).Contains(point) || Near(ColourPickerLayout.SquareHandle(origin, saturation, brightness), point);

        private bool OverHue(Vector2 point) =>
            ColourPickerLayout.HueStrip(origin).Contains(point) || Near(ColourPickerLayout.HueHandle(origin, hue), point);

        private static bool Near(Vector2 centre, Vector2 point) => Vector2.DistanceSquared(centre, point) <= HandleHitRadius * HandleHitRadius;

        private void ApplySquare(Vector2 point)
        {
            var (s, v) = ColourPickerLayout.SquareValueAt(origin, point);
            SetModel(hue, s, v);
        }

        private void ApplyHue(Vector2 point) => SetModel(ColourPickerLayout.HueAt(origin, point), saturation, brightness);

        // ---------------------------------------------------------------- keys

        /// <summary>
        /// A key press (with auto-repeat). Returns false for a Control or Alt chord, which belongs to the surface, and for every
        /// key once the picker is closed; every other key is used, since the picker is modal. Characters arrive through
        /// <see cref="HandleText"/>.
        /// </summary>
        public bool HandleKey(Key key, ModifierKeys modifiers)
        {
            if (!open) return false;
            if (TextKeys.IsModifier(key)) return true;
            bool control = modifiers.HasFlag(ModifierKeys.Control);
            // Control with Backspace deletes a whole draft; every other chord is the surface's.
            if (modifiers.HasFlag(ModifierKeys.Alt) || control && key != Key.BackSpace) return false;
            bool shift = modifiers.HasFlag(ModifierKeys.Shift);

            switch (key)
            {
                case Key.Escape:
                    Escape();
                    break;
                case Key.Enter:
                case Key.KeypadEnter:
                    Enter();
                    break;
                case Key.Tab:
                    MoveFocus(shift ? -1 : 1);
                    break;
                default:
                    if (listOpen) ListKey(key);
                    else FocusedKey(key, shift, control);
                    break;
            }
            Publish();
            return true;
        }

        /// <summary>A typed character: it goes to the field that has the focus, which is started with its text selected when it is not being typed in.</summary>
        public void HandleText(char character)
        {
            if (!open || listOpen || char.IsControl(character)) return;
            if (focus == ColourPickerPart.Hex)
            {
                BeginHex();
                var (draft, selected) = (hexEdit!.Draft, hexEdit.Selected);
                hexEdit.Type(character);
                if (hexEdit.Draft != draft || hexEdit.Selected != selected)
                {
                    hexTouched = true;
                    ApplyHexIfComplete();
                }
            }
            else if (FieldOf(focus) is { } field)
            {
                BeginField(field);
                var (draft, selected) = (fieldEdit!.Draft, fieldEdit.Selected);
                fieldEdit.Type(character);
                if (fieldEdit.Draft != draft || fieldEdit.Selected != selected) fieldTouched = true;
            }
            Publish();
        }

        // Esc takes the nearest thing off: the open list, then the draft being typed, then the whole picker. A field nobody has
        // typed in or deleted from holds no draft: it only mirrors the colour, so Esc goes on to the picker.
        private void Escape()
        {
            if (listOpen)
            {
                MenuClick.Ask();
                CloseList();
            }
            else if (hexEdit != null && hexTouched || fieldEdit != null && fieldTouched) EndEdit(commit: false);
            else Close(ColourPickerResult.ClosedRevert);
        }

        // Enter does the nearest thing: picks the highlighted mode, opens the mode list that has the focus, or keeps the colour.
        private void Enter()
        {
            if (listOpen)
            {
                PickHighlighted();
            }
            else if (focus == ColourPickerPart.Mode)
            {
                OpenList();
            }
            else
            {
                EndEdit(commit: true);
                Close(ColourPickerResult.ClosedKeep);
            }
        }

        private void MoveFocus(int direction)
        {
            EndEdit(commit: true);
            CloseList();
            int count = Enum.GetValues<ColourPickerPart>().Length;
            focus = (ColourPickerPart)(((int)focus + direction + count) % count);
            if (focus == ColourPickerPart.Hex) BeginHex();
            else if (FieldOf(focus) is { } field) BeginField(field);
        }

        private void ListKey(Key key)
        {
            switch (key)
            {
                case Key.Up:
                    highlight = Math.Max(0, highlight - 1);
                    break;
                case Key.Down:
                    highlight = Math.Min(ColourPickerLayout.ModeCount - 1, highlight + 1);
                    break;
                case Key.Space:
                    PickHighlighted();
                    break;
            }
        }

        private void FocusedKey(Key key, bool shift, bool control)
        {
            switch (focus)
            {
                case ColourPickerPart.Square:
                    SquareKey(key, shift);
                    break;
                case ColourPickerPart.Hue:
                    HueKey(key, shift);
                    break;
                case ColourPickerPart.Hex:
                    if (key == Key.BackSpace)
                    {
                        BeginHex();
                        var (draft, selected) = (hexEdit!.Draft, hexEdit.Selected);
                        hexEdit.Backspace(control);
                        if (hexEdit.Draft != draft || hexEdit.Selected != selected)
                        {
                            hexTouched = true;
                            ApplyHexIfComplete();
                        }
                    }
                    break;
                case ColourPickerPart.Mode:
                    if (key == Key.Space) OpenList();
                    break;
                default:
                    NumberFieldKey(key, shift, control);
                    break;
            }
        }

        // Saturation grows to the right and brightness upward. The sums are cut to four decimals, which drops the float noise a
        // run of one percent steps would leave.
        private void SquareKey(Key key, bool shift)
        {
            float step = shift ? BigKeyStep : KeyStep;
            switch (key)
            {
                case Key.Left:
                    Nudge(-step, 0f);
                    break;
                case Key.Right:
                    Nudge(step, 0f);
                    break;
                case Key.Up:
                    Nudge(0f, step);
                    break;
                case Key.Down:
                    Nudge(0f, -step);
                    break;
                case Key.PageUp:
                    Nudge(0f, BigKeyStep);
                    break;
                case Key.PageDown:
                    Nudge(0f, -BigKeyStep);
                    break;
                case Key.Home:
                    ClearNote();
                    SetModel(hue, 0f, brightness);
                    break;
                case Key.End:
                    ClearNote();
                    SetModel(hue, 1f, brightness);
                    break;
            }
        }

        // Only the channel that moves is rounded: the other keeps the exact value it has, which a pointer or a field may have set.
        private void Nudge(float saturationBy, float brightnessBy)
        {
            ClearNote();
            SetModel(
                hue,
                saturationBy != 0f ? Rounded(saturation + saturationBy) : saturation,
                brightnessBy != 0f ? Rounded(brightness + brightnessBy) : brightness);
        }

        private static float Rounded(float value) => MathF.Round(Math.Clamp(value, 0f, 1f) * 10000f) / 10000f;

        private void HueKey(Key key, bool shift)
        {
            float step = shift ? BigHueKeyStep : HueKeyStep;
            switch (key)
            {
                case Key.Left:
                case Key.Down:
                    ClearNote();
                    SetModel(hue - step, saturation, brightness);
                    break;
                case Key.Right:
                case Key.Up:
                    ClearNote();
                    SetModel(hue + step, saturation, brightness);
                    break;
                case Key.PageUp:
                    ClearNote();
                    SetModel(hue + BigHueKeyStep, saturation, brightness);
                    break;
                case Key.PageDown:
                    ClearNote();
                    SetModel(hue - BigHueKeyStep, saturation, brightness);
                    break;
                case Key.Home:
                    ClearNote();
                    SetModel(0f, saturation, brightness);
                    break;
                case Key.End:
                    ClearNote();
                    SetModel(360f, saturation, brightness);
                    break;
            }
        }

        private void NumberFieldKey(Key key, bool shift, bool control)
        {
            if (FieldOf(focus) is not { } field) return;
            switch (key)
            {
                case Key.Up:
                case Key.Down:
                    BeginField(field);
                    fieldEdit!.Step(key == Key.Up ? 1 : -1, shift);
                    break;
                case Key.BackSpace:
                    BeginField(field);
                    var (draft, selected) = (fieldEdit!.Draft, fieldEdit.Selected);
                    fieldEdit.Backspace(control);
                    if (fieldEdit.Draft != draft || fieldEdit.Selected != selected) fieldTouched = true;
                    break;
            }
        }

        private static int? FieldOf(ColourPickerPart part) =>
            part >= ColourPickerPart.Field1 ? part - ColourPickerPart.Field1 : null;

        // ---------------------------------------------------------------- mode list

        private void OpenList()
        {
            MenuClick.Ask();
            EndEdit(commit: true);
            listOpen = true;
            highlight = (int)mode;
        }

        private void CloseList() => listOpen = false;

        private void PickHighlighted()
        {
            MenuClick.Ask();
            SetMode((ColourPickerMode)highlight);
            CloseList();
        }

        private void SetMode(ColourPickerMode next)
        {
            if (next == mode) return;
            mode = next;
            modeChanged = true;
            ClearNote();
        }

        // ---------------------------------------------------------------- typed fields

        private void BeginHex()
        {
            if (hexEdit != null) return;
            EndEdit(commit: true);
            hexBefore = (hue, saturation, brightness);
            hexBeforePacked = packed;
            hexEdit = new HexFieldEdit(HexColour.Format(colour));
            hexTouched = false;
        }

        // The colour shows as it is typed, but only once all six digits are in: the "#RGB" shorthand reads as a colour on the way
        // to "#RRGGBB" and would flash a wrong one. Commit still reads a shorthand.
        private void ApplyHexIfComplete()
        {
            ClearNote();
            if (hexEdit!.Draft.Length == HexFieldEdit.MaxLength) ApplyHex(hexEdit.Draft);
        }

        private bool ApplyHex(string text)
        {
            if (!HexColour.TryParse(text, out var parsed)) return false;
            SetFromBytes(UiColourMath.ToByte(parsed.R), UiColourMath.ToByte(parsed.G), UiColourMath.ToByte(parsed.B));
            return true;
        }

        private void BeginField(int field)
        {
            if (fieldEdit != null && editField == field) return;
            EndEdit(commit: true);
            if (note != null && noteField == field) ClearNote();
            fieldEdit = new NumberFieldEdit(new ChannelSource(this, mode, field));
            editField = field;
            fieldShown = ChannelValue(mode, field);
            fieldTouched = false;
        }

        // A field nobody has typed in or deleted from only mirrors the colour, which a drag held while Tab moved the focus may
        // still change; its text follows, so ending it later cannot put an old colour back.
        private void FollowColour()
        {
            if (hexEdit != null && !hexTouched)
            {
                string text = HexColour.Format(colour);
                if (hexEdit.Original != text)
                {
                    hexBefore = (hue, saturation, brightness);
                    hexBeforePacked = packed;
                    hexEdit = new HexFieldEdit(text);
                }
            }
            if (fieldEdit != null && !fieldTouched && ChannelValue(mode, editField) != fieldShown)
            {
                fieldEdit = new NumberFieldEdit(new ChannelSource(this, mode, editField));
                fieldShown = ChannelValue(mode, editField);
            }
        }

        // Ends the field being typed in. A commit keeps what the draft means and may leave a remark; a revert puts the colour
        // back that a hex field showed when it began (a number field changes the colour only when committed or stepped). A field
        // nobody has typed in or deleted from has no draft: ending it changes nothing.
        private void EndEdit(bool commit)
        {
            if (hexEdit != null)
            {
                if (hexTouched)
                {
                    bool applied = commit && ApplyHex(hexEdit.Draft);
                    // The colour typed back to the one the field began with leaves the canonical colour as it was, with its hue.
                    if (!applied || packed == hexBeforePacked) SetModel(hexBefore.Hue, hexBefore.Saturation, hexBefore.Brightness);
                }
                hexEdit = null;
                hexTouched = false;
            }
            if (fieldEdit != null)
            {
                int field = editField;
                var edit = fieldEdit;
                bool touched = fieldTouched;
                fieldEdit = null;
                fieldTouched = false;
                if (commit && touched)
                {
                    var result = edit.Commit();
                    ClearNote();
                    if (result.Remark != null)
                    {
                        note = new TextBuilt<string>(result.Remark);
                        noteField = field;
                    }
                }
            }
        }

        private void ClearNote() => note = null;

        // ---------------------------------------------------------------- the colour

        private void SetModel(float newHue, float newSaturation, float newBrightness)
        {
            hue = Math.Clamp(newHue, 0f, 360f);
            saturation = Math.Clamp(newSaturation, 0f, 1f);
            brightness = Math.Clamp(newBrightness, 0f, 1f);
            SetColour();
        }

        private void SetColour()
        {
            colour = UiColourMath.ToEightBit(UiColourMath.FromHsv(hue, saturation, brightness));
            packed = Pack(colour);
        }

        // A colour already shown leaves the canonical value alone: it is finer than 8 bits, and rebuilding it from the 8-bit
        // colour would move it. A gray has no hue, so the hue it had stays.
        private void SetFromBytes(int red, int green, int blue)
        {
            if (((red << 16) | (green << 8) | blue) == packed) return;
            var (h, s, v) = UiColourMath.ToHsv(new Colour4((byte)red, (byte)green, (byte)blue), hue);
            SetModel(h, s, v);
        }

        private static int Pack(Colour4 c) => (UiColourMath.ToByte(c.R) << 16) | (UiColourMath.ToByte(c.G) << 8) | UiColourMath.ToByte(c.B);

        private static int Whole(float value) => (int)Math.Round(value);

        private static int MaxOf(ColourPickerMode channels, int field) => channels == ColourPickerMode.Rgb ? 255 : field == 0 ? 360 : 100;

        // The value a number field shows: the canonical colour as the field's model gives it, rounded to a whole number.
        private int ChannelValue(ColourPickerMode channels, int field)
        {
            switch (channels)
            {
                case ColourPickerMode.Rgb:
                    return UiColourMath.ToByte(field == 0 ? colour.R : field == 1 ? colour.G : colour.B);
                case ColourPickerMode.Hsl:
                    var (h, s, l) = UiColourMath.HsvToHsl(hue, saturation, brightness);
                    return field == 0 ? Whole(h) : Whole((field == 1 ? s : l) * 100f);
                default:
                    return field == 0 ? Whole(hue) : Whole((field == 1 ? saturation : brightness) * 100f);
            }
        }

        private static string FormatChannel(ColourPickerMode channels, int field, int value)
        {
            string number = value.ToString(CultureInfo.InvariantCulture);
            if (channels == ColourPickerMode.Rgb) return number;
            return field == 0 ? Texts.Common.AngleDegrees(number) : Texts.Common.PercentValue(number);
        }

        // Sets the colour from one number field alone: only that field's model decides what changes.
        private void ApplyChannel(ColourPickerMode channels, int field, int value)
        {
            switch (channels)
            {
                case ColourPickerMode.Rgb:
                    int red = UiColourMath.ToByte(colour.R), green = UiColourMath.ToByte(colour.G), blue = UiColourMath.ToByte(colour.B);
                    if (field == 0) red = value;
                    else if (field == 1) green = value;
                    else blue = value;
                    SetFromBytes(red, green, blue);
                    break;
                case ColourPickerMode.Hsl when field != 0:
                    var (_, hslSaturation, lightness) = UiColourMath.HsvToHsl(hue, saturation, brightness);
                    if (field == 1) hslSaturation = value / 100f;
                    else lightness = value / 100f;
                    var (_, newSaturation, newBrightness) = UiColourMath.HslToHsv(hue, hslSaturation, lightness);
                    SetModel(hue, newSaturation, newBrightness);
                    break;
                default:
                    if (field == 0) SetModel(value, saturation, brightness);
                    else if (field == 1) SetModel(hue, value / 100f, brightness);
                    else SetModel(hue, saturation, value / 100f);
                    break;
            }
        }

        // A closed picker that gave its colour up holds the opening colour again, so nothing that reads it afterwards can take
        // the abandoned one for a change that was kept.
        private void Close(ColourPickerResult how)
        {
            MenuClick.Ask();
            open = false;
            closing = how;
            drag = Drag.None;
            listOpen = false;
            squareHover = false;
            hueHover = false;
            hexEdit = null;
            hexTouched = false;
            fieldEdit = null;
            fieldTouched = false;
            if (how == ColourPickerResult.ClosedRevert) SetModel(openingModel.Hue, openingModel.Saturation, openingModel.Brightness);
        }

        /// <summary>One number field of the current mode as a number source: its value is the rounded number the field shows.</summary>
        private sealed class ChannelSource : INumberSource
        {
            private readonly ColourPicker picker;
            private readonly ColourPickerMode channels;
            private readonly int index;
            private readonly NumberRange range;

            public ChannelSource(ColourPicker picker, ColourPickerMode channels, int index)
            {
                this.picker = picker;
                this.channels = channels;
                this.index = index;
                range = new NumberRange(0, MaxOf(channels, index), 1);
                Entry = channels == ColourPickerMode.Rgb ? NumberEntry.Plain : index == 0 ? NumberEntry.Degrees : NumberEntry.Percent;
            }

            public NumberEntry Entry { get; }

            public double Min => range.Min;

            public double Max => range.Max;

            public double Value => picker.ChannelValue(channels, index);

            public string Format(double value) => FormatChannel(channels, index, Whole((float)value));

            public double Normalize(double raw) => range.Normalize(raw);

            public void Set(double value) => picker.ApplyChannel(channels, index, (int)Math.Round(value));

            public void StepBy(int steps) => Set(Math.Clamp(Value + steps, Min, Max));
        }

        // ---------------------------------------------------------------- the snapshot

        /// <param name="Draft">The text being typed, or null when the field is not.</param>
        private readonly record struct FieldKey(string? Draft, bool Selected, bool OutOfRange);

        // Everything the snapshot shows, compared to decide whether a new one is needed.
        private readonly record struct ViewKey(
            float Hue, float Saturation, float Brightness, ColourPickerMode Mode, bool ListOpen, int Highlight,
            bool SquareHover, bool HueHover, ColourPickerPart Focus, string? HexDraft, bool HexSelected,
            FieldKey Field1, FieldKey Field2, FieldKey Field3, TextBuilt<string>? Note, int NoteField);

        private FieldKey KeyOfField(int field) =>
            fieldEdit != null && editField == field ? new FieldKey(fieldEdit.Draft, fieldEdit.Selected, fieldEdit.OutOfRange) : default;

        private ViewKey BuildKey() => new(
            hue, saturation, brightness, mode, listOpen, highlight,
            squareHover || drag == Drag.Square, hueHover || drag == Drag.Hue, focus, hexEdit?.Draft, hexEdit?.Selected ?? false,
            KeyOfField(0), KeyOfField(1), KeyOfField(2), note, noteField);

        private void Publish()
        {
            FollowColour();
            var key = BuildKey();
            if (key == shown) return;
            shown = key;
            snapshot = BuildSnapshot();
        }

        private ColourPickerSnapshot BuildSnapshot()
        {
            var channels = mode;
            var numbers = new int[3];
            var edits = new KitControls.FieldEdit?[3];
            for (int i = 0; i < 3; i++)
            {
                numbers[i] = ChannelValue(mode, i);
                edits[i] = fieldEdit != null && editField == i
                    ? new KitControls.FieldEdit(i, fieldEdit.Draft, fieldEdit.Selected, fieldEdit.OutOfRange)
                    : null;
            }

            // A snapshot is replaced when the picker's state changes, not when the words do. It keeps the numbers, and the values
            // with their units are made from them again for other words.
            var values = new TextBuilt<string[]>(() =>
            {
                var built = new string[3];
                for (int i = 0; i < 3; i++)
                {
                    built[i] = FormatChannel(channels, i, numbers[i]);
                    // The number field splits its text into number and unit while drawing; splitting it here fills the cache
                    // that split reads.
                    NumberEntry.Split(built[i]);
                }
                return built;
            });
            // Built now, so that a value first seen during a drag allocates on the update thread and not in drawing.
            _ = values.Value;

            bool draftEmpty = hexEdit is { Draft.Length: 0 };
            return new ColourPickerSnapshot(values, edits)
            {
                Origin = origin,
                Colour = colour,
                Original = opening,
                HueColour = UiColourMath.FromHsv(hue, 1f, 1f),
                Hue = hue,
                Saturation = saturation,
                Brightness = brightness,
                Hex = hexEdit == null ? HexColour.Format(colour) : (draftEmpty ? hexEdit.Original : hexEdit.Draft).ToUpperInvariant(),
                HexEditing = hexEdit != null,
                HexSelected = hexEdit?.Selected ?? false,
                HexDraftEmpty = draftEmpty,
                Mode = mode,
                ModeListOpen = listOpen,
                ModeHighlight = highlight,
                ModeListRect = ColourPickerLayout.ModeList(origin, limits),
                Focus = focus,
                SquareHandleHovered = squareHover || drag == Drag.Square,
                HueHandleHovered = hueHover || drag == Drag.Hue,
                Remark = note,
                NoteField = noteField
            };
        }
    }
}
