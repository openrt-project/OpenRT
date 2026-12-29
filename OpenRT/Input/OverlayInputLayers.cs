using System.Numerics;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Input
{
    /// <summary>
    /// The mod select. While open it takes every key, so none reaches the screen under it; F1 closes it again, Esc closes
    /// it, and so does a press outside its panel.
    /// </summary>
    public class ModSelectInputLayer : InputLayer
    {
        private readonly IGameInputHost host;
        private readonly ModSelectScreen screen;

        public ModSelectInputLayer(IGameInputHost host, ModSelectScreen screen)
        {
            this.host = host;
            this.screen = screen;
        }

        protected IGameInputHost Host => host;

        protected ModSelectScreen Screen => screen;

        public override bool IsOpen => screen.IsOpen;

        public override bool IsModal => true;

        public override bool IsClosable => true;

        public override bool LightDismiss => true;

        public override bool Contains(Vector2 point) =>
            screen.PanelContains(host.ToCanvas(point, ModSelectScreen.CanvasWidth, ModSelectScreen.CanvasHeight));

        public override void Close() => screen.Close();

        // Esc reverts a number field being typed in and goes no further; with none open it is left to the stack, which closes the layer.
        public override bool HandleKeyDown(in TimestampedKeyEvent e)
        {
            if (e.Key == Key.Escape) return screen.HandleEscape();
            if (e.Key == Key.F1)
            {
                screen.Close();
                MenuClick.Ask();
                return true;
            }
            if (InputShortcuts.IsRepeatedActivation(e)) return true;
            return screen.HandleKey(e.Key, e.Modifiers);
        }

        public override bool HandleText(char character)
        {
            screen.HandleText(character);
            return true;
        }

        public override bool HandlePointerDown(Vector2 point, double timestampMs)
        {
            screen.PointerDown(host.ToCanvas(point, ModSelectScreen.CanvasWidth, ModSelectScreen.CanvasHeight));
            return true;
        }

        public override bool HandlePointerMove(Vector2 point, double timestampMs)
        {
            screen.PointerMoved(host.ToCanvas(point, ModSelectScreen.CanvasWidth, ModSelectScreen.CanvasHeight));
            return true;
        }
    }

    /// <summary>
    /// The mod select's Judge list. It sits above the mod select layer, so Esc closes the list before the screen, and a press outside
    /// the list closes it and goes no further. While it is open it takes every key, so Up and Down move its highlight and the
    /// mod select under it sees none.
    /// </summary>
    public sealed class ModSelectDropdownInputLayer : ModSelectInputLayer
    {
        public ModSelectDropdownInputLayer(IGameInputHost host, ModSelectScreen screen)
            : base(host, screen)
        {
        }

        public override bool IsOpen => base.IsOpen && Screen.HasOpenDropdown;

        public override bool Contains(Vector2 point) =>
            Screen.DropdownContains(Host.ToCanvas(point, ModSelectScreen.CanvasWidth, ModSelectScreen.CanvasHeight));

        public override void Close() => Screen.CloseDropdown();

        // Esc is left to the stack, which closes this layer's list.
        public override bool HandleKeyDown(in TimestampedKeyEvent e) => e.Key != Key.Escape && base.HandleKeyDown(e);
    }

    /// <summary>
    /// The settings panel: beside the menu rail and under song select's header, or at the window's left edge over a paused
    /// play. While open it takes the keyboard, the wheel and the pointer over it, and the screen under it receives none; the panel decides what Esc does (revert a number
    /// field, clear the search, then leave) and Ctrl+O closes it. The rail and the header stay usable: a press on either
    /// does what it says. While a list the header opened is out, it takes the keys, and the next press, on the rail too,
    /// only closes it. A press anywhere else closes the panel and goes no further. A number field's text is kept whenever
    /// the panel closes.
    /// </summary>
    public class SettingsSidebarInputLayer : InputLayer
    {
        private readonly IGameInputHost host;
        private readonly SettingsSidebar screen;

        public SettingsSidebarInputLayer(IGameInputHost host, SettingsSidebar screen)
        {
            this.host = host;
            this.screen = screen;
        }

        protected IGameInputHost Host => host;

        protected SettingsSidebar Screen => screen;

        public override bool IsOpen => host.SettingsSidebarOpen;

        public override bool IsModal => true;

        public override bool IsClosable => true;

        public override bool LightDismiss => true;

        // The menu rail and the header stay usable: a press on them goes where it points instead of only closing the panel.
        public override bool Contains(Vector2 point) =>
            screen.PanelContains(ToCanvas(point)) || host.IsOnMenuRail(point) || host.IsForSongSelectHeader(point);

        public override void Close() => CloseSidebar();

        // Separate from Close, which the dropdown layer overrides to close only its list: Ctrl+O through that layer must still close the sidebar.
        private void CloseSidebar()
        {
            // A number field's text is not in its setting until committed; closing the sidebar must not lose it.
            screen.CommitNumberEdit();
            host.CloseSettingsSidebar();
        }

        public override bool HandleKeyDown(in TimestampedKeyEvent e)
        {
            if (InputShortcuts.IsSettingsToggle(e))
            {
                CloseSidebar();
                MenuClick.Ask();
                return true;
            }
            if (InputShortcuts.IsEscHeldFromPlay(host, e)) return true;
            if (InputShortcuts.IsRepeatedActivation(e)) return true;
            // A list the header opened lies over the panel, so it takes the keys it uses first.
            if (host.IsSongSelectHeaderPopupOpen && (host.HandleSongSelectRulesetMenuKey(e.Key) || host.HandleSongSelectModeMenuKey(e.Key)))
            {
                // The space that picks a mode also arrives as text, after the list has closed, and a search on the panel would take it.
                host.DropTextOfKey(e);
                return true;
            }
            return screen.HandleKey(e.Key, e.Modifiers);
        }

        public override bool HandleText(char character)
        {
            if (!host.IsSongSelectHeaderPopupOpen) screen.HandleText(character);
            return true;
        }

        public override bool HandlePointerDown(Vector2 point, double timestampMs) =>
            HandlePointerDown(point, timestampMs, ModifierKeys.None);

        public override bool HandlePointerDown(Vector2 point, double timestampMs, ModifierKeys modifiers)
        {
            // An open colour picker may lie over the rail or the header; a press that reaches here then is the picker's.
            if (!screen.HasColourPicker)
            {
                bool onRail = host.IsOnMenuRail(point);
                if (!onRail && !host.IsSongSelectHeaderPopupOpen && screen.PanelContains(ToCanvas(point)))
                {
                    screen.PointerDown(ToCanvas(point), timestampMs);
                    return true;
                }
                if (onRail && host.PressMenuRail(point)) return true;
                if (host.IsForSongSelectHeader(point))
                {
                    // What the header does may hide the panel, so a number being typed is kept first.
                    screen.CommitNumberEdit();
                    host.PressSongSelectHeader(point, timestampMs, modifiers);
                    return true;
                }
            }
            screen.PointerDown(ToCanvas(point), timestampMs);
            return true;
        }

        public override bool HandlePointerMove(Vector2 point, double timestampMs)
        {
            // While a header list is open a press on the panel only closes it, so nothing there is marked. The rail still names its buttons.
            if (host.IsSongSelectHeaderPopupOpen && !host.IsOnMenuRail(point)) screen.ClearHover();
            else screen.PointerMoved(ToCanvas(point), timestampMs);
            // The header beside the panel marks what is under the pointer, and its seek bar follows a drag.
            host.MovePointerBesidePanel(point, timestampMs);
            return true;
        }

        public override bool HandleSecondaryPointerDown(Vector2 point, double timestampMs)
        {
            // As with the left button, a press under an open header list does not reach the panel.
            if (!host.IsSongSelectHeaderPopupOpen && screen.PanelContains(ToCanvas(point))) screen.SecondaryPointerDown(ToCanvas(point));
            return true;
        }

        public override void HandlePointerUp(Vector2 point, double timestampMs) => screen.PointerUp(ToCanvas(point), timestampMs);

        public override bool HandleWheel(float notches, Vector2 point) =>
            HandleWheel(notches, point, ModifierKeys.None);

        public override bool HandleWheel(float notches, Vector2 point, ModifierKeys modifiers)
        {
            if (host.CurrentScreen == ScreenState.SongSelect
                && !host.IsSongSelectHeaderPopupOpen
                && !screen.HasColourPicker
                && !screen.HasOpenDropdown
                && !screen.IsCapturingKey
                && host.TryStepSongSelectSpeedWheel(notches, point, modifiers))
                return true;
            // Under an open header list the panel stands still, as nothing on it can be pressed.
            if (!host.IsSongSelectHeaderPopupOpen) screen.Wheel(notches, ToCanvas(point));
            return true;
        }

        protected Vector2 ToCanvas(Vector2 point) => host.ToCanvas(point, SettingsSidebar.CanvasWidth, SettingsSidebar.CanvasHeight);
    }

    /// <summary>
    /// A settings sidebar row waiting for the key to bind to it. While it waits this layer takes every key and character, so the
    /// key neither moves the sidebar's focus nor closes it nor reaches a row: the screen binds the key, clears the binding or stops
    /// the wait. A key's auto-repeat is not the key to bind (the Enter that started the wait may still be down). A press outside the
    /// panel stops the wait and goes no further, as it closes a dropdown's list.
    /// </summary>
    public sealed class SettingsSidebarKeyCaptureInputLayer : SettingsSidebarInputLayer
    {
        public SettingsSidebarKeyCaptureInputLayer(IGameInputHost host, SettingsSidebar screen)
            : base(host, screen)
        {
        }

        public override bool IsOpen => base.IsOpen && Screen.IsCapturingKey;

        public override bool Contains(Vector2 point) => Screen.PanelContains(ToCanvas(point));

        public override void Close() => Screen.CancelKeyCapture();

        public override bool HandleKeyDown(in TimestampedKeyEvent e)
        {
            // The character the bound key types arrives after this press, when the layer is closed: it is not search text.
            if (!e.Repeat && Screen.HandleCapturedKey(e.Key)) Host.DropTextOfKey(e);
            return true;
        }

        public override bool HandleText(char character) => true;
    }

    /// <summary>
    /// A settings dropdown's list in the sidebar. Esc closes the list before the sidebar sees it, and a press outside the list
    /// closes it without reaching anything else; a press on an option is the sidebar's to resolve.
    /// </summary>
    public sealed class SettingsSidebarDropdownInputLayer : SettingsSidebarInputLayer
    {
        public SettingsSidebarDropdownInputLayer(IGameInputHost host, SettingsSidebar screen)
            : base(host, screen)
        {
        }

        public override bool IsOpen => base.IsOpen && Screen.HasOpenDropdown;

        public override bool Contains(Vector2 point) => Screen.DropdownContains(ToCanvas(point));

        public override void Close() => Screen.CloseDropdown();

        public override bool HandleKeyDown(in TimestampedKeyEvent e) => e.Key != Key.Escape && base.HandleKeyDown(e);
    }

    /// <summary>
    /// The colour picker beside the settings sidebar. It is modal and takes every event while open, so nothing scrolls or moves under
    /// it; the sidebar hands the keys, text and pointer to the picker, which decides what Esc does itself (it gives the colour up, so
    /// this layer is not closable and Esc never reaches <see cref="Close"/>). A press outside the picker, on the sidebar or beside it,
    /// keeps the colour and closes the picker without reaching anything else.
    /// </summary>
    public sealed class SettingsSidebarColourPickerInputLayer : SettingsSidebarInputLayer
    {
        public SettingsSidebarColourPickerInputLayer(IGameInputHost host, SettingsSidebar screen)
            : base(host, screen)
        {
        }

        public override bool IsOpen => base.IsOpen && Screen.HasColourPicker;

        public override bool IsClosable => false;

        public override bool Contains(Vector2 point) => Screen.ColourPickerContains(ToCanvas(point));

        public override void Close() => Screen.CloseColourPicker();
    }

    /// <summary>
    /// The settings screen, over whichever screen is current. While open it takes every key, text, pointer and wheel event;
    /// the screen decides what Esc does (revert a number field, clear the search, then leave) and Ctrl+O closes it from any state. What a key
    /// does not use stays unused: nothing under a modal layer sees it.
    /// </summary>
    public class SettingsInputLayer : InputLayer
    {
        private readonly IGameInputHost host;
        private readonly SettingsScreen screen;

        public SettingsInputLayer(IGameInputHost host, SettingsScreen screen)
        {
            this.host = host;
            this.screen = screen;
        }

        protected IGameInputHost Host => host;

        protected SettingsScreen Screen => screen;

        public override bool IsOpen => host.SettingsOpen;

        public override bool IsModal => true;

        public override bool HandleKeyDown(in TimestampedKeyEvent e)
        {
            if (InputShortcuts.IsSettingsToggle(e))
            {
                // A number field's text is not in its setting until committed; closing the screen must not lose it.
                screen.CommitNumberEdit();
                host.CloseSettings();
                MenuClick.Ask();
                return true;
            }
            if (InputShortcuts.IsEscHeldFromPlay(host, e)) return true;
            if (InputShortcuts.IsRepeatedActivation(e)) return true;
            return screen.HandleKey(e.Key, e.Modifiers);
        }

        public override bool HandleText(char character)
        {
            screen.HandleText(character);
            return true;
        }

        public override bool HandlePointerDown(Vector2 point, double timestampMs)
        {
            // The menu rail beside the page. A press while a key or a colour is being chosen is that choice's to end.
            if (screen.BesideSongSelect && !screen.HasColourPicker && !screen.IsCapturingKey && host.IsOnMenuRail(point))
            {
                screen.CommitNumberEdit();
                host.PressMenuRail(point);
                return true;
            }
            screen.PointerDown(ToCanvas(point), timestampMs);
            return true;
        }

        public override bool HandlePointerMove(Vector2 point, double timestampMs)
        {
            screen.PointerMoved(ToCanvas(point), timestampMs);
            return true;
        }

        public override bool HandleSecondaryPointerDown(Vector2 point, double timestampMs)
        {
            screen.SecondaryPointerDown(ToCanvas(point));
            return true;
        }

        public override void HandlePointerUp(Vector2 point, double timestampMs) => screen.PointerUp(ToCanvas(point), timestampMs);

        public override bool HandleWheel(float notches, Vector2 point)
        {
            screen.Wheel(notches);
            return true;
        }

        protected Vector2 ToCanvas(Vector2 point) => host.ToCanvas(point, SettingsScreen.CanvasWidth, SettingsScreen.CanvasHeight);
    }

    /// <summary>
    /// A settings row waiting for the key to bind to it. While it waits this layer takes every key and character, so the key
    /// neither moves the focus nor leaves the screen (Esc and Ctrl+O included) nor reaches a row: the screen binds the key,
    /// clears the binding or stops the wait. A key's auto-repeat is not the key to bind (the Enter that started the wait may
    /// still be down). Pointer events go on to the screen, whose press anywhere but on the waiting button stops the wait.
    /// </summary>
    public sealed class SettingsKeyCaptureInputLayer : SettingsInputLayer
    {
        public SettingsKeyCaptureInputLayer(IGameInputHost host, SettingsScreen screen)
            : base(host, screen)
        {
        }

        public override bool IsOpen => base.IsOpen && !Host.SkinEditorOpen && Screen.IsCapturingKey;

        public override bool HandleKeyDown(in TimestampedKeyEvent e)
        {
            // The character the bound key types arrives after this press, when the layer is closed: it is not search text.
            if (!e.Repeat && Screen.HandleCapturedKey(e.Key)) Host.DropTextOfKey(e);
            return true;
        }

        public override bool HandleText(char character) => true;
    }

    /// <summary>
    /// A settings dropdown's list. Esc closes the list before the settings screen sees it, and a press outside the list
    /// closes it without reaching anything else; a press on an option is the screen's to resolve.
    /// </summary>
    public sealed class SettingsDropdownInputLayer : SettingsInputLayer
    {
        public SettingsDropdownInputLayer(IGameInputHost host, SettingsScreen screen)
            : base(host, screen)
        {
        }

        public override bool IsOpen => base.IsOpen && !Host.SkinEditorOpen && Screen.HasOpenDropdown;

        public override bool IsClosable => true;

        public override bool LightDismiss => true;

        public override bool Contains(Vector2 point) => Screen.DropdownContains(ToCanvas(point));

        public override void Close() => Screen.CloseDropdown();

        public override bool HandleKeyDown(in TimestampedKeyEvent e) => e.Key != Key.Escape && base.HandleKeyDown(e);
    }

    /// <summary>
    /// The colour picker of the settings screen. It is modal and takes every event while open, so nothing scrolls or moves under it;
    /// the screen hands the keys, text and pointer to the picker, which decides what Esc does itself (it gives the colour up, so
    /// this layer is not closable and Esc never reaches <see cref="Close"/>). A press outside the panel keeps the colour and closes it.
    /// </summary>
    public sealed class SettingsColourPickerInputLayer : SettingsInputLayer
    {
        public SettingsColourPickerInputLayer(IGameInputHost host, SettingsScreen screen)
            : base(host, screen)
        {
        }

        public override bool IsOpen => base.IsOpen && !Host.SkinEditorOpen && Screen.HasColourPicker;

        public override bool IsClosable => false;

        public override bool LightDismiss => true;

        public override bool Contains(Vector2 point) => Screen.ColourPickerContains(ToCanvas(point));

        public override void Close() => Screen.CloseColourPicker();
    }

    /// <summary>
    /// The skin editor, over the settings screen. It takes every event while open, as the settings screen does; Esc leaves
    /// it when nothing in it is open, and Ctrl+O closes the settings with it. The editor is read from the host for every
    /// event, because the game may replace the screen it edits with.
    /// </summary>
    public class SkinEditorInputLayer : InputLayer
    {
        private readonly IGameInputHost host;

        public SkinEditorInputLayer(IGameInputHost host)
        {
            this.host = host;
        }

        protected IGameInputHost Host => host;

        protected SkinEditorScreen Screen => host.SkinEditor;

        public override bool IsOpen => host.SettingsOpen && host.SkinEditorOpen;

        public override bool IsModal => true;

        public override bool HandleKeyDown(in TimestampedKeyEvent e)
        {
            if (InputShortcuts.IsSettingsToggle(e))
            {
                Screen.CommitNumberEdit();
                host.CloseSettings();
                MenuClick.Ask();
                return true;
            }
            if (InputShortcuts.IsRepeatedActivation(e)) return true;
            return Screen.HandleKey(e.Key, e.Modifiers);
        }

        public override bool HandleText(char character)
        {
            Screen.HandleText(character);
            return true;
        }

        public override bool HandlePointerDown(Vector2 point, double timestampMs)
        {
            Screen.PointerDown(ToCanvas(point));
            return true;
        }

        public override bool HandlePointerMove(Vector2 point, double timestampMs)
        {
            Screen.PointerMoved(ToCanvas(point));
            return true;
        }

        public override void HandlePointerUp(Vector2 point, double timestampMs) => Screen.PointerUp(ToCanvas(point));

        public override bool HandleWheel(float notches, Vector2 point)
        {
            Screen.Wheel(notches);
            return true;
        }

        protected Vector2 ToCanvas(Vector2 point) => host.ToCanvas(point, SkinEditorScreen.CanvasWidth, SkinEditorScreen.CanvasHeight);
    }

    /// <summary>
    /// A skin editor dialog (reset, key style, backups). It takes the keyboard from the editor and closes on Esc; a press
    /// outside it does nothing, as a dialog only closes through its buttons.
    /// </summary>
    public sealed class SkinEditorDialogInputLayer : SkinEditorInputLayer
    {
        public SkinEditorDialogInputLayer(IGameInputHost host)
            : base(host)
        {
        }

        public override bool IsOpen => base.IsOpen && Screen.HasDialog;

        public override bool IsClosable => true;

        public override void Close() => Screen.CloseDialog();

        public override bool HandleKeyDown(in TimestampedKeyEvent e) => e.Key != Key.Escape && base.HandleKeyDown(e);
    }

    /// <summary>
    /// A skin editor dropdown's list. Esc closes the list before the editor sees it, and a press outside the list closes it
    /// without reaching anything else; a press on an option is the editor's to resolve.
    /// </summary>
    public sealed class SkinEditorDropdownInputLayer : SkinEditorInputLayer
    {
        public SkinEditorDropdownInputLayer(IGameInputHost host)
            : base(host)
        {
        }

        public override bool IsOpen => base.IsOpen && Screen.HasOpenDropdown;

        public override bool IsClosable => true;

        public override bool LightDismiss => true;

        public override bool Contains(Vector2 point) => Screen.DropdownContains(ToCanvas(point));

        public override void Close() => Screen.CloseDropdown();

        public override bool HandleKeyDown(in TimestampedKeyEvent e) => e.Key != Key.Escape && base.HandleKeyDown(e);
    }

    /// <summary>
    /// The colour picker of the skin editor. It is modal and takes every event while open, so nothing scrolls or moves under it; the
    /// editor hands the keys, text and pointer to the picker, which decides what Esc does itself (it gives the colour up, so this layer
    /// is not closable and Esc never reaches <see cref="Close"/>), and swallows the undo and redo keys, which would end the picker's
    /// history group early. A press outside the panel keeps the colour and closes it.
    /// </summary>
    public sealed class SkinEditorColourPickerInputLayer : SkinEditorInputLayer
    {
        public SkinEditorColourPickerInputLayer(IGameInputHost host)
            : base(host)
        {
        }

        public override bool IsOpen => base.IsOpen && Screen.HasColourPicker;

        public override bool IsClosable => false;

        public override bool LightDismiss => true;

        public override bool Contains(Vector2 point) => Screen.ColourPickerContains(ToCanvas(point));

        public override void Close() => Screen.CloseColourPicker();
    }

    /// <summary>
    /// A hex colour being typed in the skin editor. It is not modal and has no panel: Enter, Space, Backspace and the modifier
    /// keys are its own, Esc puts the old colour back, a character key goes on to the editor with the colour still open for the
    /// text that follows, and any other key keeps the typed colour and goes on to the editor, which does its usual job with it.
    /// A press is never its own: it goes on to the editor, which keeps the colour unless the press is on it.
    /// </summary>
    public sealed class SkinEditorHexEditInputLayer : InputLayer
    {
        private readonly IGameInputHost host;

        public SkinEditorHexEditInputLayer(IGameInputHost host)
        {
            this.host = host;
        }

        public override bool IsOpen => host.SettingsOpen && host.SkinEditorOpen && host.SkinEditor.IsEditingHex;

        public override bool IsClosable => true;

        public override void Close() => host.SkinEditor.CancelHexEdit();

        public override bool HandleKeyDown(in TimestampedKeyEvent e)
        {
            // Not left to the stack, which would click: giving up what is typed is part of typing.
            if (e.Key == Key.Escape)
            {
                Close();
                return true;
            }
            // Ctrl+O leaves the settings without touching the colour being typed.
            if (InputShortcuts.IsSettingsToggle(e)) return false;
            return host.SkinEditor.HandleHexKey(e.Key, e.Modifiers);
        }

        public override bool HandleText(char character)
        {
            host.SkinEditor.HandleText(character);
            return true;
        }
    }

    /// <summary>
    /// The skin gallery, a developer screen. While open it takes every key, so the screens under it get none, and every
    /// typed character except while the settings page or sidebar is open, where the settings or the skin editor keep receiving them.
    /// Esc closes it. The root's shortcuts still reach past it, and pointer events go on to the screens under it.
    /// </summary>
    public sealed class SkinGalleryInputLayer : InputLayer
    {
        private readonly IGameInputHost host;

        public SkinGalleryInputLayer(IGameInputHost host)
        {
            this.host = host;
        }

        public override bool IsOpen => host.GalleryOpen;

        public override bool IsClosable => true;

        public override void Close() => host.CloseGallery();

        public override bool HandleKeyDown(in TimestampedKeyEvent e)
        {
            if (e.Key == Key.Escape) return false;
            host.HandleGalleryKey(e.Key);
            return true;
        }

        public override bool HandleText(char character) => !host.SettingsOpen && !host.SettingsSidebarOpen;
    }
}
