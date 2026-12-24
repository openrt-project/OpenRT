using System;
using System.Collections.Generic;
using System.Numerics;
using OpenRT.Framework.Bindables;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using Veldrid;

namespace OpenRT.UI.Screens
{
    /// <summary>The colour a picker edits: a colour row of a screen, by its label and the two ways to read and set it.</summary>
    /// <param name="Label">The name of the colour in the undo text: the row's label, followed for the snap colours by the division as its swatch shows it.</param>
    /// <param name="Hex">The colour now as "#RRGGBB".</param>
    /// <param name="TryApply">Sets the colour from hex text, keeping whatever else the row stores (its opacity); false when the text is no colour.</param>
    /// <param name="LowerHex">The row shows its hex in lower case (the snap colour table), and so does the undo text.</param>
    internal sealed record ColourTarget(string Label, Func<string> Hex, Func<string, bool> TryApply, bool LowerHex = false)
    {
        /// <summary>The target of a colour row or of the skin editor's snap colour row; null for any other row.</summary>
        public static ColourTarget? Of(SettingRow? row) => row switch
        {
            ColourFieldRow colour => new ColourTarget(colour.Label, () => colour.Hex, colour.TryApply),
            SnapColoursRow snap => new ColourTarget($"{snap.Label} {snap.SelectedDivision}", () => snap.Hex, snap.TryApply, LowerHex: true),
            _ => null
        };
    }

    /// <summary>
    /// One screen's colour picker and what surrounds it: the live preview of the colour on its row, the undo toast a kept
    /// change posts, the remembered channel mode, and, for the skin editor, the edit group that makes one picker session one
    /// history step. The screen calls the members below on the update thread under its own lock, from its input entry points;
    /// every member that can change the picker polls it afterwards, so the end of the session and a colour from a press or a key
    /// follow the input that caused them, and a colour from pointer moves follows at the screen's next <see cref="ApplyPending"/>.
    /// The draw thread only reads <see cref="Snapshot"/> and calls <see cref="PublishLimits"/>.
    /// </summary>
    internal sealed class ColourPickerSession
    {
        private const string ToastTitle = "Color changed";
        private const string ToastButton = "Undo";
        private const string ToastKeyHint = "Ctrl+Z";

        private readonly object sync;
        private readonly Bindable<ColourPickerMode> mode;
        private readonly NotificationOverlay? toasts;
        private readonly Action? beginGroup;
        private readonly Func<Action?>? endGroup;
        private readonly Action? settle;

        // A reference, so the update thread never reads half of a limits value the draw thread is replacing.
        private sealed record LimitsHolder(ColourPickerLimits Value);

        private ColourPicker? picker;
        private ColourTarget? target;
        private bool pending;
        private volatile ColourPickerSnapshot? shown;
        private volatile LimitsHolder limits = new(ColourPickerLimits.ForStandardCanvas(0f, 0f));

        /// <param name="sync">The screen's lock, which the toast's undo takes: the toast button runs it outside any input entry point.</param>
        /// <param name="mode">The remembered channel mode: read when a picker opens and written when the player changes it.</param>
        /// <param name="toasts">Where the undo toast is posted, or null for a screen with no toasts.</param>
        /// <param name="beginGroup">
        /// Starts a history group (the skin editor); a picker session, or a hex typed in place, then makes one step. Null when the
        /// screen keeps no history, which makes the toast's undo put the old colour back if the row still shows the new one.
        /// </param>
        /// <param name="endGroup">Ends the group and returns the action that takes its step back, or null when the group left no step.</param>
        /// <param name="settle">
        /// Ends whatever the screen still has open on the row's colour (a hex typed in place); the value undo of a screen with no
        /// history runs it, under the screen's lock, before it restores the old colour, so a field still open cannot write the
        /// colour it holds back over the restored one. Null when the screen has nothing of the kind.
        /// </param>
        public ColourPickerSession(object sync, Bindable<ColourPickerMode> mode, NotificationOverlay? toasts, Action? beginGroup = null, Func<Action?>? endGroup = null, Action? settle = null)
        {
            this.sync = sync;
            this.mode = mode;
            this.toasts = toasts;
            this.beginGroup = beginGroup;
            this.endGroup = endGroup;
            this.settle = settle;
        }

        /// <summary>
        /// Where a picker is anchored when the last frame offered no control for the row (before the first frame is drawn, or when the
        /// row is scrolled out of the list): the usual place of a colour control on the right half of the canvas.
        /// </summary>
        public static readonly RectangleF FallbackAnchor = new(1280f, 520f, 200f, 38f);

        /// <summary>
        /// The whole colour control of <paramref name="row"/> in the last frame's <paramref name="hits"/>, for the picker's anchor: the
        /// swatch and hex field of a colour row, or the strip of swatches of the snap colours row. <paramref name="rows"/> maps a hit's
        /// index to its row.
        /// </summary>
        public static RectangleF AnchorOf(IEnumerable<KitControls.RowHit> hits, IReadOnlyList<SettingRow?> rows, SettingRow row)
        {
            var part = row is SnapColoursRow ? KitControls.HitPart.Swatch : KitControls.HitPart.Colour;
            float left = float.MaxValue, top = float.MaxValue, right = float.MinValue, bottom = float.MinValue;
            foreach (var hit in hits)
            {
                if (hit.Part != part || hit.Index < 0 || hit.Index >= rows.Count || rows[hit.Index]?.Label != row.Label) continue;
                left = Math.Min(left, hit.Rect.X);
                top = Math.Min(top, hit.Rect.Y);
                right = Math.Max(right, hit.Rect.Right);
                bottom = Math.Max(bottom, hit.Rect.Bottom);
            }
            return right < left ? FallbackAnchor : new RectangleF(left, top, right - left, bottom - top);
        }

        /// <summary>
        /// Gives the room the next picker may use on the screen's canvas (draw thread, once per frame). The skin that sets it is
        /// known only to the draw thread; before the first frame the room is that of a standard canvas with no margin or lip.
        /// </summary>
        public void PublishLimits(ColourPickerLimits room)
        {
            if (limits.Value != room) limits = new LimitsHolder(room);
        }

        /// <summary>Whether a picker is open and takes the input.</summary>
        public bool IsOpen => picker is { IsOpen: true };

        /// <summary>What to draw, or null while no picker is open (any thread).</summary>
        public ColourPickerSnapshot? Snapshot => shown;

        /// <summary>Whether <paramref name="canvasPoint"/> is over the open picker's panel or mode list.</summary>
        public bool Contains(Vector2 canvasPoint) => picker?.Contains(canvasPoint) == true;

        /// <summary>
        /// Opens a picker on <paramref name="target"/>, ending one that is open. An undo toast that is showing goes: its undo
        /// would act on a colour the picker is about to change. <paramref name="editHex"/> starts with the hex field typed in
        /// and its text selected, as opening from the keyboard does.
        /// </summary>
        public void Open(ColourTarget target, RectangleF anchor, bool editHex)
        {
            Keep();
            toasts?.DismissAction();
            this.target = target;
            picker = new ColourPicker(Colour4.FromHex(target.Hex()), mode.Value, anchor, limits.Value, target.Label, editHex);
            beginGroup?.Invoke();
            shown = picker.Snapshot;
        }

        /// <summary>
        /// A key press. Returns whether the picker used it: every key except a Control or Alt chord, and, because an undo or redo
        /// would end the history group early, except that Ctrl+Z and Ctrl+Y are swallowed whole. False when no picker is open.
        /// </summary>
        public bool HandleKey(Key key, ModifierKeys modifiers)
        {
            if (picker is not { IsOpen: true } open) return false;
            bool used = open.HandleKey(key, modifiers);
            Sync();
            return used || modifiers.HasFlag(ModifierKeys.Control) && key is Key.Z or Key.Y;
        }

        /// <summary>A typed character, for the field that has the focus.</summary>
        public void HandleText(char character)
        {
            if (picker is not { IsOpen: true } open) return;
            open.HandleText(character);
            Sync();
        }

        /// <summary>A press of the primary button: on the panel it is the picker's; elsewhere it is a light dismiss that keeps the colour.</summary>
        public void PointerDown(Vector2 canvasPoint)
        {
            if (picker is not { IsOpen: true } open) return;
            if (!open.PointerDown(canvasPoint)) open.LightDismiss();
            Sync();
        }

        public void PointerMoved(Vector2 canvasPoint)
        {
            if (picker is not { IsOpen: true } open) return;
            open.PointerMoved(canvasPoint);
            Sync(pointerMove: true);
        }

        public void PointerUp(Vector2 canvasPoint)
        {
            if (picker is not { IsOpen: true } open) return;
            open.PointerUp(canvasPoint);
            Sync();
        }

        /// <summary>Puts out the handle the pointer was over, as when the pointer leaves the window; a drag goes on.</summary>
        public void ClearHover()
        {
            if (picker is not { IsOpen: true } open) return;
            open.ClearHover();
            shown = open.Snapshot;
        }

        /// <summary>Drops a drag and the hover, as when the window loses focus and the button's release never arrives.</summary>
        public void CancelPointer()
        {
            if (picker is not { IsOpen: true } open) return;
            open.CancelPointer();
            Sync();
        }

        /// <summary>
        /// Ends the session keeping the colour, as a press outside the panel does; nothing happens when none is open. Also how a
        /// screen that closes or reopens ends a picker it still holds, so the session never outlives its screen.
        /// </summary>
        public void Keep()
        {
            if (picker is not { IsOpen: true } open) return;
            open.LightDismiss();
            Sync();
        }

        /// <summary>Starts a history group around a colour typed in place (the skin editor); a no-op for a screen with no history.</summary>
        public void BeginGroup() => beginGroup?.Invoke();

        /// <summary>Ends the group <see cref="BeginGroup"/> started and returns the action that takes its step back, or null when it left none.</summary>
        public Action? EndGroup() => endGroup?.Invoke();

        /// <summary>
        /// Posts the undo toast for a colour that changed from <paramref name="oldHex"/> to <paramref name="newHex"/>.
        /// <paramref name="undo"/> runs when the player presses the toast's button or Ctrl+Z.
        /// </summary>
        public void PostChange(string label, string oldHex, string newHex, Action undo) =>
            toasts?.PostAction(ToastTitle, $"{label}: {oldHex} to {newHex}", ToastButton, ToastKeyHint, undo, owner: this);

        /// <summary>
        /// Takes back the undo toast this session posted, for a screen that lets go of what the undo would write to. A toast of
        /// another screen stays.
        /// </summary>
        public void Withdraw() => toasts?.DismissActionOf(this);

        /// <summary>
        /// Posts the undo toast for a change on a screen with no history: the undo puts <paramref name="oldHex"/> back, but only
        /// while the row still shows <paramref name="newHex"/>, so it never overwrites a colour set since.
        /// </summary>
        public void PostValueChange(ColourTarget changed, string oldHex, string newHex) =>
            PostChange(changed.Label, oldHex, newHex, () =>
            {
                lock (sync)
                {
                    settle?.Invoke();
                    if (SameColour(changed.Hex(), newHex)) changed.TryApply(oldHex);
                }
            });

        // The snap colour table keeps its hex in lower case, the other colours in capitals.
        private static bool SameColour(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Shows on the row the colour a pointer move left pending. The screen calls it once per update, so a drag, which the window
        /// reports as many moves between two updates, writes the row (and, in the skin editor, renders the skin) once. Nothing
        /// happens when no colour is pending.
        /// </summary>
        public void ApplyPending()
        {
            if (!pending || picker is not { IsOpen: true } open || target is not { } edited) return;
            pending = false;
            edited.TryApply(open.Hex);
        }

        // Takes what the picker reports: a colour to show, or the end of the session. A colour that changed because the pointer moved
        // is only noted (see ApplyPending); one from a press, a key or a typed character is shown at once, as those arrive at a
        // rate of a few per update. The end of the session always shows the final colour.
        private void Sync(bool pointerMove = false)
        {
            if (picker is not { } current || target is not { } edited) return;
            var update = current.Poll();
            if (update.ModeChanged) mode.Value = current.Mode;
            switch (update.Result)
            {
                case ColourPickerResult.Changed when pointerMove:
                    pending = true;
                    break;
                case ColourPickerResult.Changed:
                    pending = false;
                    edited.TryApply(current.Hex);
                    break;
                case ColourPickerResult.ClosedKeep:
                    // The final colour may not have been reported as a change before the close.
                    if (!SameColour(edited.Hex(), current.Hex)) edited.TryApply(current.Hex);
                    End(edited, HexColour.Format(current.Opening), current.Hex, keep: true);
                    break;
                case ColourPickerResult.ClosedRevert:
                    edited.TryApply(HexColour.Format(current.Opening));
                    End(edited, HexColour.Format(current.Opening), HexColour.Format(current.Opening), keep: false);
                    break;
            }
            shown = picker is { IsOpen: true } stillOpen ? stillOpen.Snapshot : null;
        }

        private void End(ColourTarget edited, string openingHex, string finalHex, bool keep)
        {
            picker = null;
            target = null;
            pending = false;
            var step = endGroup?.Invoke();
            if (!keep || SameColour(finalHex, openingHex)) return;
            if (edited.LowerHex)
            {
                openingHex = openingHex.ToLowerInvariant();
                finalHex = finalHex.ToLowerInvariant();
            }
            // With a history the step is what the toast takes back; no step means nothing is left to undo.
            if (endGroup == null) PostValueChange(edited, openingHex, finalHex);
            else if (step != null) PostChange(edited.Label, openingHex, finalHex, step);
        }
    }
}
