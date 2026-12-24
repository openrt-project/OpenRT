using System;
using System.Numerics;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Input
{
    /// <summary>
    /// Helper for pushing all self-contained ruleset UI input layers onto an <see cref="InputStack"/> in z-order:
    /// Manager (+ Dialog), Compare (+ Dropdown), and Editor (+ Dropdown, Dialog, ColourPicker).
    /// </summary>
    public static class RulesetInputLayers
    {
        public static void PushAll(
            InputStack stack,
            IGameInputHost host,
            RulesetManagerScreen manager,
            RulesetCompareScreen compare,
            RulesetEditorScreen editor)
        {
            ArgumentNullException.ThrowIfNull(stack);
            ArgumentNullException.ThrowIfNull(host);
            PushAll(stack, host.ToCanvas, manager, compare, editor, e => host.DropTextOfKey(e));
        }

        /// <param name="dropText">Keeps the character a key types out of the manager's filter when the key ran a command.</param>
        public static void PushAll(
            InputStack stack,
            Func<Vector2, float, float, Vector2> toCanvas,
            RulesetManagerScreen manager,
            RulesetCompareScreen compare,
            RulesetEditorScreen editor,
            Action<TimestampedKeyEvent>? dropText = null)
        {
            ArgumentNullException.ThrowIfNull(stack);
            ArgumentNullException.ThrowIfNull(toCanvas);
            ArgumentNullException.ThrowIfNull(manager);
            ArgumentNullException.ThrowIfNull(compare);
            ArgumentNullException.ThrowIfNull(editor);

            stack.Push(new RulesetManagerInputLayer(toCanvas, manager, dropText));
            stack.Push(new RulesetManagerDialogInputLayer(toCanvas, manager, dropText));
            stack.Push(new RulesetCompareInputLayer(toCanvas, compare));
            stack.Push(new RulesetCompareDropdownInputLayer(toCanvas, compare));
            stack.Push(new RulesetEditorInputLayer(toCanvas, editor));
            stack.Push(new RulesetEditorDropdownInputLayer(toCanvas, editor));
            stack.Push(new RulesetEditorDialogInputLayer(toCanvas, editor));
            stack.Push(new RulesetEditorColourPickerInputLayer(toCanvas, editor));
        }
    }

    /// <summary>Modal input layer for <see cref="RulesetManagerScreen"/>.</summary>
    public class RulesetManagerInputLayer : InputLayer
    {
        private readonly Func<Vector2, float, float, Vector2> toCanvas;
        private readonly RulesetManagerScreen screen;
        private readonly Action<TimestampedKeyEvent>? dropText;

        public RulesetManagerInputLayer(IGameInputHost host, RulesetManagerScreen screen)
            : this(host.ToCanvas, screen, e => host.DropTextOfKey(e))
        {
        }

        public RulesetManagerInputLayer(Func<Vector2, float, float, Vector2> toCanvas, RulesetManagerScreen screen,
            Action<TimestampedKeyEvent>? dropText = null)
        {
            this.toCanvas = toCanvas ?? throw new ArgumentNullException(nameof(toCanvas));
            this.screen = screen ?? throw new ArgumentNullException(nameof(screen));
            this.dropText = dropText;
        }

        protected RulesetManagerScreen Screen => screen;

        public override bool IsOpen => screen.IsOpen;

        public override bool IsModal => true;

        public override bool HandleKeyDown(in TimestampedKeyEvent e)
        {
            if (InputShortcuts.IsRepeatedActivation(e)) return true;
            bool typing = screen.IsTyping;
            bool used = screen.HandleKey(e.Key, e.Modifiers);
            // Outside the filter box a key that ran a command types nothing; any other character starts or extends the filter.
            if (used && !typing) dropText?.Invoke(e);
            return used;
        }

        public override bool HandleText(char character)
        {
            screen.HandleText(character);
            return true;
        }

        public override bool HandlePointerDown(Vector2 point, double timestampMs)
        {
            screen.PointerDown(ToCanvas(point));
            return true;
        }

        public override bool HandlePointerMove(Vector2 point, double timestampMs)
        {
            screen.PointerMoved(ToCanvas(point));
            return true;
        }

        public override void HandlePointerUp(Vector2 point, double timestampMs) => screen.PointerUp(ToCanvas(point));

        public override bool HandleWheel(float notches, Vector2 point)
        {
            screen.Wheel(notches);
            return true;
        }

        protected Vector2 ToCanvas(Vector2 point) => toCanvas(point, RulesetManagerScreen.CanvasWidth, RulesetManagerScreen.CanvasHeight);
    }

    /// <summary>Delete-confirmation dialog layer over <see cref="RulesetManagerScreen"/>; Esc cancels the dialog before closing the manager.</summary>
    public sealed class RulesetManagerDialogInputLayer : RulesetManagerInputLayer
    {
        public RulesetManagerDialogInputLayer(IGameInputHost host, RulesetManagerScreen screen)
            : base(host, screen)
        {
        }

        public RulesetManagerDialogInputLayer(Func<Vector2, float, float, Vector2> toCanvas, RulesetManagerScreen screen,
            Action<TimestampedKeyEvent>? dropText = null)
            : base(toCanvas, screen, dropText)
        {
        }

        public override bool IsOpen => base.IsOpen && Screen.HasDialog;

        public override bool IsClosable => true;

        public override void Close() => Screen.CancelDialog();

        public override bool HandleKeyDown(in TimestampedKeyEvent e) => e.Key != Key.Escape && base.HandleKeyDown(e);
    }

    /// <summary>Modal input layer for <see cref="RulesetCompareScreen"/>.</summary>
    public class RulesetCompareInputLayer : InputLayer
    {
        private readonly Func<Vector2, float, float, Vector2> toCanvas;
        private readonly RulesetCompareScreen screen;

        public RulesetCompareInputLayer(IGameInputHost host, RulesetCompareScreen screen)
            : this(host.ToCanvas, screen)
        {
        }

        public RulesetCompareInputLayer(Func<Vector2, float, float, Vector2> toCanvas, RulesetCompareScreen screen)
        {
            this.toCanvas = toCanvas ?? throw new ArgumentNullException(nameof(toCanvas));
            this.screen = screen ?? throw new ArgumentNullException(nameof(screen));
        }

        protected RulesetCompareScreen Screen => screen;

        public override bool IsOpen => screen.IsOpen;

        public override bool IsModal => true;

        public override bool HandleKeyDown(in TimestampedKeyEvent e)
        {
            if (InputShortcuts.IsRepeatedActivation(e)) return true;
            return screen.HandleKey(e.Key, e.Modifiers);
        }

        public override bool HandleText(char character) => true;

        public override bool HandlePointerDown(Vector2 point, double timestampMs)
        {
            screen.PointerDown(ToCanvas(point));
            return true;
        }

        public override bool HandlePointerMove(Vector2 point, double timestampMs)
        {
            screen.PointerMoved(ToCanvas(point));
            return true;
        }

        public override void HandlePointerUp(Vector2 point, double timestampMs) => screen.PointerUp(ToCanvas(point));

        public override bool HandleWheel(float notches, Vector2 point)
        {
            screen.Wheel(notches);
            return true;
        }

        protected Vector2 ToCanvas(Vector2 point) => toCanvas(point, RulesetCompareScreen.CanvasWidth, RulesetCompareScreen.CanvasHeight);
    }

    /// <summary>Open ruleset-picker dropdown layer over <see cref="RulesetCompareScreen"/>.</summary>
    public sealed class RulesetCompareDropdownInputLayer : RulesetCompareInputLayer
    {
        public RulesetCompareDropdownInputLayer(IGameInputHost host, RulesetCompareScreen screen)
            : base(host, screen)
        {
        }

        public RulesetCompareDropdownInputLayer(Func<Vector2, float, float, Vector2> toCanvas, RulesetCompareScreen screen)
            : base(toCanvas, screen)
        {
        }

        public override bool IsOpen => base.IsOpen && Screen.HasOpenDropdown;

        public override bool IsClosable => true;

        public override bool LightDismiss => true;

        public override bool Contains(Vector2 point) => Screen.DropdownContains(ToCanvas(point));

        public override void Close() => Screen.CloseDropdown();

        public override bool HandleKeyDown(in TimestampedKeyEvent e) => e.Key != Key.Escape && base.HandleKeyDown(e);
    }

    /// <summary>Modal input layer for <see cref="RulesetEditorScreen"/>.</summary>
    public class RulesetEditorInputLayer : InputLayer
    {
        private readonly Func<Vector2, float, float, Vector2> toCanvas;
        private readonly RulesetEditorScreen screen;

        public RulesetEditorInputLayer(IGameInputHost host, RulesetEditorScreen screen)
            : this(host.ToCanvas, screen)
        {
        }

        public RulesetEditorInputLayer(Func<Vector2, float, float, Vector2> toCanvas, RulesetEditorScreen screen)
        {
            this.toCanvas = toCanvas ?? throw new ArgumentNullException(nameof(toCanvas));
            this.screen = screen ?? throw new ArgumentNullException(nameof(screen));
        }

        protected RulesetEditorScreen Screen => screen;

        public override bool IsOpen => screen.IsOpen;

        public override bool IsModal => true;

        public override bool HandleKeyDown(in TimestampedKeyEvent e)
        {
            if (!screen.IsEditingField && InputShortcuts.IsRepeatedActivation(e)) return true;
            return screen.HandleKey(e.Key, e.Modifiers);
        }

        public override bool HandleText(char character)
        {
            screen.HandleText(character);
            return true;
        }

        public override bool HandlePointerDown(Vector2 point, double timestampMs)
        {
            screen.PointerDown(ToCanvas(point));
            return true;
        }

        public override bool HandlePointerMove(Vector2 point, double timestampMs)
        {
            screen.PointerMoved(ToCanvas(point));
            return true;
        }

        public override void HandlePointerUp(Vector2 point, double timestampMs) => screen.PointerUp(ToCanvas(point));

        public override bool HandleWheel(float notches, Vector2 point)
        {
            screen.Wheel(notches);
            return true;
        }

        protected Vector2 ToCanvas(Vector2 point) => toCanvas(point, RulesetEditorScreen.CanvasWidth, RulesetEditorScreen.CanvasHeight);
    }

    /// <summary>Open dropdown list layer over <see cref="RulesetEditorScreen"/>.</summary>
    public sealed class RulesetEditorDropdownInputLayer : RulesetEditorInputLayer
    {
        public RulesetEditorDropdownInputLayer(IGameInputHost host, RulesetEditorScreen screen)
            : base(host, screen)
        {
        }

        public RulesetEditorDropdownInputLayer(Func<Vector2, float, float, Vector2> toCanvas, RulesetEditorScreen screen)
            : base(toCanvas, screen)
        {
        }

        public override bool IsOpen => base.IsOpen && Screen.HasOpenDropdown;

        public override bool IsClosable => true;

        public override bool LightDismiss => true;

        public override bool Contains(Vector2 point) => Screen.DropdownContains(ToCanvas(point));

        public override void Close() => Screen.CloseDropdown();

        public override bool HandleKeyDown(in TimestampedKeyEvent e) => e.Key != Key.Escape && base.HandleKeyDown(e);
    }

    /// <summary>Unsaved-changes dialog layer over <see cref="RulesetEditorScreen"/>.</summary>
    public sealed class RulesetEditorDialogInputLayer : RulesetEditorInputLayer
    {
        public RulesetEditorDialogInputLayer(IGameInputHost host, RulesetEditorScreen screen)
            : base(host, screen)
        {
        }

        public RulesetEditorDialogInputLayer(Func<Vector2, float, float, Vector2> toCanvas, RulesetEditorScreen screen)
            : base(toCanvas, screen)
        {
        }

        public override bool IsOpen => base.IsOpen && Screen.HasDialog;

        public override bool IsClosable => true;

        public override void Close() => Screen.CloseDialog();

        public override bool HandleKeyDown(in TimestampedKeyEvent e) => e.Key != Key.Escape && base.HandleKeyDown(e);
    }

    /// <summary>
    /// Colour picker popover layer over <see cref="RulesetEditorScreen"/>. Esc is handled by the picker itself
    /// (reverting the colour), while a click outside keeps the colour and closes the picker.
    /// </summary>
    public sealed class RulesetEditorColourPickerInputLayer : RulesetEditorInputLayer
    {
        public RulesetEditorColourPickerInputLayer(IGameInputHost host, RulesetEditorScreen screen)
            : base(host, screen)
        {
        }

        public RulesetEditorColourPickerInputLayer(Func<Vector2, float, float, Vector2> toCanvas, RulesetEditorScreen screen)
            : base(toCanvas, screen)
        {
        }

        public override bool IsOpen => base.IsOpen && Screen.HasColourPicker;

        public override bool IsClosable => false;

        public override bool LightDismiss => true;

        public override bool Contains(Vector2 point) => Screen.ColourPickerContains(ToCanvas(point));

        public override void Close() => Screen.CloseColourPicker();
    }
}
