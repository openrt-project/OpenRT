using System;
using System.Collections.Generic;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.UI.Kit;
using Veldrid;
using static OpenRT.UI.Kit.KitControls;

namespace OpenRT.UI.Screens
{
    /// <summary>
    /// What a screen draws of its number editing: the field being typed in, and the remarks of the commits so far. It is
    /// replaced, never changed, so the draw thread can hold one while the update thread edits.
    /// </summary>
    /// <param name="Row">The label of the row whose field is being typed in, or null.</param>
    /// <param name="Notes">The remark to show under each row's field, by row label.</param>
    /// <param name="Hex">The text of the hex colour field being typed in (then <paramref name="Edit"/> is null), or null.</param>
    /// <param name="Text">The draft of the single-line text field being typed in, or null.</param>
    internal sealed record NumberView(string? Row, FieldEdit? Edit, IReadOnlyDictionary<string, FieldNote> Notes, string? Hex = null, TextFieldEditState? Text = null)
    {
        public static NumberView None { get; } = new(null, null, new Dictionary<string, FieldNote>());

        public bool IsEditing => Row != null;
    }

    /// <summary>
    /// The typed entry of a screen's number fields, hex colour fields and single-line text fields: at most one field is edited
    /// at a time, and every way of leaving a field (Enter, another control, Esc) ends in <see cref="Commit"/> or <see cref="Cancel"/>.
    /// A colour field shows its colour as it is typed, applying it once all six digits are in; Cancel puts the old colour back,
    /// and so does a commit of a colour that is not complete. Shared by the settings screen, the settings sidebar and the skin
    /// editor (numbers), so a field behaves the same in each. Its state changes only on the update thread under the screen's lock;
    /// the draw thread reads <see cref="View"/> through the screen's snapshot, and the static <see cref="Shown"/> and <see cref="HintsOf"/>.
    /// </summary>
    internal sealed class NumberEditing
    {
        private static readonly TextBuilt<IReadOnlyList<(string Key, string Label)>> NumberHints = new(() => new[]
        {
            ("Enter", Texts.Common.ApplyValue()), ("Esc", Texts.Common.RestoreValue()), ("↑↓", Texts.Common.NudgeValue()),
            ("Shift", Texts.Common.NudgeFaster())
        });

        private static readonly TextBuilt<IReadOnlyList<(string Key, string Label)>> ColourHints = new(() => new[]
        {
            ("Enter", Texts.Common.ApplyValue()), ("Esc", Texts.Common.RestoreValue())
        });

        private static readonly TextBuilt<IReadOnlyList<(string Key, string Label)>> LineHints = new(() => new[]
        {
            ("Enter", Texts.Common.SaveChanges()), ("Esc", Texts.Common.AbandonChange())
        });

        /// <summary>The key hints while a field is edited.</summary>
        internal static IReadOnlyList<(string Key, string Label)> Hints => NumberHints.Value;

        /// <summary>The key hints while a colour field is edited.</summary>
        internal static IReadOnlyList<(string Key, string Label)> HexHints => ColourHints.Value;

        /// <summary>The key hints while a single-line text field is edited.</summary>
        internal static IReadOnlyList<(string Key, string Label)> TextHints => LineHints.Value;

        private SettingRow? row;
        private int part;
        private NumberFieldEdit? edit;
        private HexFieldEdit? hex;
        private TextFieldEdit? text;
        private IReadOnlyDictionary<string, FieldNote> notes = NumberView.None.Notes;

        /// <summary>Whether a field (number, colour or text) is being typed in.</summary>
        public bool IsActive => edit != null || hex != null || text != null;

        /// <summary>Whether a colour field is being typed in.</summary>
        public bool IsColourActive => hex != null;

        /// <summary>Whether a single-line text field is being typed in.</summary>
        public bool IsEditingText => text != null;

        /// <summary>What to draw now.</summary>
        public NumberView View { get; private set; } = NumberView.None;

        /// <summary>The active text field's draw state, or null when no text field is being edited.</summary>
        public TextFieldEditState? TextView => View.Text;

        /// <summary>
        /// Called with the row, the colour it had when typing began and the colour it keeps, when a commit leaves a typed colour
        /// different from where it started; not called for a cancel, or for a commit that puts the old colour back.
        /// </summary>
        public Action<ColourFieldRow, string, string>? ColourKept { get; set; }

        /// <summary>The key hints for the field being typed in, as <paramref name="view"/> describes it.</summary>
        public static IReadOnlyList<(string Key, string Label)> HintsOf(NumberView view) =>
            view.Text != null ? TextHints : view.Hex != null ? HexHints : Hints;

        /// <summary>Whether the field <paramref name="partIndex"/> of the row named <paramref name="label"/> is the one being typed in. Colour and text rows use part 0.</summary>
        public bool IsEditing(string? label, int partIndex) => (edit != null || hex != null || text != null) && row?.Label == label && part == partIndex;

        /// <summary>
        /// Starts typing in field <paramref name="partIndex"/> of <paramref name="target"/> with its value selected, after
        /// committing any other field. Returns false when the row is off or has no such field. Starting a field that is
        /// already being typed in keeps its draft.
        /// </summary>
        public bool Begin(SettingRow target, int partIndex)
        {
            if (!target.Enabled || target.NumberAt(partIndex) is not { } source) return false;
            if (IsEditing(target.Label, partIndex)) return true;
            Commit();
            row = target;
            part = partIndex;
            edit = new NumberFieldEdit(source);
            ClearNote(target.Label);
            Publish();
            return true;
        }

        /// <summary>
        /// Starts typing in the hex field of <paramref name="target"/> with its text selected, after committing any other field.
        /// Returns false when the row is off. Starting the field that is already being typed in keeps its draft.
        /// </summary>
        public bool BeginColour(ColourFieldRow target)
        {
            if (!target.Enabled) return false;
            if (IsEditing(target.Label, 0) && hex != null) return true;
            Commit();
            row = target;
            part = 0;
            hex = new HexFieldEdit(target.Hex);
            ClearNote(target.Label);
            Publish();
            return true;
        }

        /// <summary>Starts typing in <paramref name="target"/> after committing any other field. Returns false when the row is disabled.</summary>
        public bool OpenText(TextFieldRow target)
        {
            if (!target.Enabled) return false;
            if (IsEditing(target.Label, 0) && text != null) return true;
            Commit();
            row = target;
            part = 0;
            text = new TextFieldEdit(target.Value, target.MaxLength);
            ClearNote(target.Label);
            Publish();
            return true;
        }

        /// <summary>Inserts a printable character into the active text field draft.</summary>
        public void InsertText(char character)
        {
            if (text == null) return;
            text.Insert(character);
            Publish();
        }

        /// <summary>Deletes the last character of the active text field draft, or all of it when selected or <paramref name="whole"/> is set.</summary>
        public void BackspaceText(bool whole = false)
        {
            if (text == null) return;
            text.Backspace(whole);
            Publish();
        }

        /// <summary>Commits the normalized text draft to its row and leaves edit mode.</summary>
        public void CommitText()
        {
            if (text == null || row is not TextFieldRow field) return;
            string value = text.Commit();
            EndField();
            field.SetValue(value);
        }

        /// <summary>Discards the active text draft without changing the underlying setting.</summary>
        public void CancelText()
        {
            if (text == null) return;
            EndField();
        }

        public void Type(char character)
        {
            if (text != null)
            {
                InsertText(character);
                return;
            }
            if (hex != null && row is ColourFieldRow colour)
            {
                hex.Type(character);
                ApplyIfComplete(colour, hex);
                Publish();
                return;
            }
            if (edit == null) return;
            edit.Type(character);
            Publish();
        }

        /// <summary>
        /// Ends the field, keeping what the draft means: a number changes the setting and a remark may show; a colour stays as
        /// typed when it is complete and goes back to its old value when it is not.
        /// </summary>
        public void Commit()
        {
            if (text != null)
            {
                CommitText();
                return;
            }
            if (hex != null && row is ColourFieldRow colour)
            {
                if (!colour.TryApply(hex.Draft)) colour.TryApply(hex.Original);
                string before = hex.Original;
                string after = colour.Hex;
                EndField();
                if (!string.Equals(after, before, StringComparison.OrdinalIgnoreCase)) ColourKept?.Invoke(colour, before, after);
                return;
            }
            if (edit == null || row == null) return;
            var result = edit.Commit();
            string label = row.Label;
            EndField();
            if (result.Remark != null) SetNote(label, result.Remark);
            Publish();
        }

        /// <summary>Ends the field and drops the draft: the setting keeps the value it had (a colour typed so far goes back to its old value).</summary>
        public void Cancel()
        {
            if (text != null)
            {
                CancelText();
                return;
            }
            if (hex != null && row is ColourFieldRow colour)
            {
                colour.TryApply(hex.Original);
                EndField();
                return;
            }
            if (edit == null) return;
            EndField();
        }

        /// <summary>Forgets the remark of one row, as when its setting changes some other way.</summary>
        public void ClearNote(string label)
        {
            if (!notes.ContainsKey(label)) return;
            var next = new Dictionary<string, FieldNote>(notes);
            next.Remove(label);
            notes = next;
            Publish();
        }

        /// <summary>Forgets every remark, as when the rows shown change.</summary>
        public void ClearNotes()
        {
            if (notes.Count == 0) return;
            notes = NumberView.None.Notes;
            Publish();
        }

        /// <summary>
        /// A key press while a field is edited; returns whether the field used it. A key it does not use is left to the
        /// screen, which handles it as it would with no field open; a Control chord, and Tab off the last field of a row,
        /// commit the field first.
        /// </summary>
        public bool HandleKey(Key key, ModifierKeys modifiers)
        {
            if (text != null) return HandleTextKey(key, modifiers);
            if (hex != null) return HandleHexKey(key, modifiers);
            if (edit == null || row == null) return false;
            bool shift = modifiers.HasFlag(ModifierKeys.Shift);
            switch (key)
            {
                case Key.Escape:
                    Cancel();
                    return true;
                case Key.Enter:
                case Key.KeypadEnter:
                    Commit();
                    return true;
                case Key.BackSpace:
                    edit.Backspace(modifiers.HasFlag(ModifierKeys.Control));
                    Publish();
                    return true;
                case Key.Up:
                case Key.Down:
                    edit.Step(key == Key.Up ? 1 : -1, shift);
                    Publish();
                    return true;
                case Key.Space:
                    // The space arrives as text next, and belongs to the draft.
                    return true;
                case var modifier when TextKeys.IsModifier(modifier):
                    // Holding a modifier to type a character or to step by ten is no reason to leave the field.
                    return true;
                case Key.Left:
                case Key.Right:
                    // The caret stays at the end of the text, so these have nothing to move; they must not step the row either.
                    return true;
                case Key.Tab when FocusNavigator.Classify(key, modifiers) is FocusCommand.NextStop or FocusCommand.PreviousStop:
                    var target = row;
                    int next = part + (shift ? -1 : 1);
                    Commit();
                    return Begin(target, next);
                default:
                    // The window sends a key press and then the character it types, so a character key must leave the field
                    // open for the text that follows. Only a chord (Ctrl+Tab, Ctrl+Z) means the player is moving on.
                    if (modifiers.HasFlag(ModifierKeys.Control)) Commit();
                    return false;
            }
        }

        /// <summary>
        /// A key press while a colour is edited. Enter keeps it, Esc puts the old colour back and Backspace deletes; Space, the
        /// arrow keys sideways and a modifier held for a character have nothing to do here and leave the field open. A character
        /// key leaves it open for the text that follows; any other key (Up, Down, Tab, a Control chord) keeps the colour and goes
        /// on to the screen, which moves the focus.
        /// </summary>
        private bool HandleHexKey(Key key, ModifierKeys modifiers)
        {
            switch (key)
            {
                case Key.Escape:
                    Cancel();
                    return true;
                case Key.Enter:
                case Key.KeypadEnter:
                    Commit();
                    return true;
                case Key.BackSpace:
                    hex!.Backspace(modifiers.HasFlag(ModifierKeys.Control));
                    if (row is ColourFieldRow colour) ApplyIfComplete(colour, hex);
                    Publish();
                    return true;
                case Key.Space:
                case Key.Left:
                case Key.Right:
                    return true;
                case var modifier when TextKeys.IsModifier(modifier):
                    return true;
                default:
                    // The window sends a key press and then the character it types, so a character key must leave the field
                    // open for the text that follows.
                    if (TextKeys.ProducesText(key) && !modifiers.HasFlag(ModifierKeys.Control)) return false;
                    Commit();
                    return false;
            }
        }

        /// <summary>
        /// A key press while a single-line text field is edited. Enter saves, Esc discards, Backspace deletes, and navigation or
        /// printable keys stay inside the field so typing never triggers screen navigation or search shortcuts; Tab and Control
        /// chords commit first before letting the screen handle them.
        /// </summary>
        private bool HandleTextKey(Key key, ModifierKeys modifiers)
        {
            switch (key)
            {
                case Key.Escape:
                    CancelText();
                    return true;
                case Key.Enter:
                case Key.KeypadEnter:
                    CommitText();
                    return true;
                case Key.BackSpace:
                    BackspaceText(modifiers.HasFlag(ModifierKeys.Control));
                    return true;
                case Key.Space:
                case Key.Left:
                case Key.Right:
                case Key.Up:
                case Key.Down:
                case Key.Home:
                case Key.End:
                case Key.Delete:
                    return true;
                case var modifier when TextKeys.IsModifier(modifier):
                    return true;
                default:
                    if ((key == Key.Unknown || TextKeys.ProducesText(key)) && !modifiers.HasFlag(ModifierKeys.Control)) return true;
                    CommitText();
                    return false;
            }
        }

        /// <summary><paramref name="setting"/> as drawn with the field being typed in and the remarks of <paramref name="view"/>.</summary>
        public static Setting Shown(Setting setting, SettingRow row, NumberView view)
        {
            if (setting.Control is TextFieldControl textField && view.Row == row.Label && view.Text != null)
                return setting with { Control = textField with { Edit = view.Text } };
            if (setting.Control is ColourControl colour && view.Row == row.Label && view.Hex != null)
                return setting with { Control = colour with { Typing = view.Hex } };
            if (row.NumberCount == 0) return setting;
            var edit = view.Row == row.Label ? view.Edit : null;
            view.Notes.TryGetValue(row.Label, out var note);
            if (edit == null && note == null) return setting;
            return setting.Control switch
            {
                SliderControl slider => setting with { Control = slider with { Edit = edit, Note = note } },
                MiniSlidersControl mini => setting with { Control = mini with { Edit = edit, Note = note } },
                FileControl { Scale: not null } file => setting with { Control = file with { Edit = edit, Note = note } },
                _ => setting
            };
        }

        private void SetNote(string label, Func<string> words)
        {
            // The remark is read in every frame it shows, and making it formats the limit: kept until the words change.
            var kept = new TextBuilt<string>(words);
            notes = new Dictionary<string, FieldNote>(notes) { [label] = new FieldNote(() => kept.Value) };
        }

        // The colour shows as it is typed, but only once all six digits are in: the "#RGB" shorthand reads as a colour on the way
        // to "#RRGGBB" and would flash a wrong one. An incomplete draft leaves the last previewed colour; Commit still reads
        // a shorthand.
        private static void ApplyIfComplete(ColourFieldRow colour, HexFieldEdit typing)
        {
            if (typing.Draft.Length == HexFieldEdit.MaxLength) colour.TryApply(typing.Draft);
        }

        private void EndField()
        {
            edit = null;
            hex = null;
            text = null;
            row = null;
            Publish();
        }

        private void Publish()
        {
            if (row == null) View = new NumberView(null, null, notes);
            else if (text != null) View = new NumberView(row.Label, null, notes, Text: new TextFieldEditState(text.Draft, text.Selected, () => TextFieldEditHint));
            else if (hex != null) View = new NumberView(row.Label, null, notes, hex.Draft);
            else if (edit != null) View = new NumberView(row.Label, new FieldEdit(part, edit.Draft, edit.Selected, edit.OutOfRange), notes);
            else View = new NumberView(null, null, notes);
        }
    }
}
