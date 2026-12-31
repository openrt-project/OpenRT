using System;
using System.Numerics;
using OpenRT.Audio;
using OpenRT.UI.Notifications;
using OpenRT.UI.Screens;

namespace OpenRT.Input
{
    /// <summary>
    /// The game's input stack: which layers exist and in what order. Nothing here needs a window, so the routing can be
    /// tested with a fake host and real screens.
    /// </summary>
    public static class GameInputLayout
    {
        /// <summary>
        /// Builds the stack. From the bottom: the three screens (one is current), the pause menu over a play, the music screen, the page of maps, the profile page, the settings
        /// panel with its dropdown and key capture, the mod select (which the header can open while the panel is up), the settings with its dropdown and key capture, the skin editor with its colour typing, dropdown and
        /// dialog, the ruleset manager/comparator/editor overlays when provided, the skin gallery, the volume control's card and, above it, the cards of the notice toast and the undo toast. The settings, the panel, the
        /// skin editor and the ruleset editor each have a colour picker layer above their other layers. The root holds the shortcuts that work whatever is
        /// open. The skin editor is the host's current one.
        /// <paramref name="focusVisibility"/>, when given, follows the keys and presses the stack routes.
        /// <paramref name="toasts"/> and <paramref name="windowSize"/> (in window units) add the layers of the two toasts with buttons;
        /// without both the stack has none.
        /// <paramref name="menuSounds"/> plays the menus' click, the sample <c>buttonsound</c>; without it the menus are silent.
        /// </summary>
        public static InputStack Create(IGameInputHost host, SettingsScreen settings, SettingsSidebar sidebar, ModSelectScreen modSelect, FocusVisibility? focusVisibility = null,
            NotificationOverlay? toasts = null, Func<Vector2>? windowSize = null,
            RulesetManagerScreen? rulesetManager = null, RulesetCompareScreen? rulesetCompare = null, RulesetEditorScreen? rulesetEditor = null,
            ProfileScreen? profile = null, MusicScreen? music = null, GetMapsScreen? maps = null, ISamplePlayer? menuSounds = null)
        {
            var stack = new InputStack(new RootShortcutsLayer(host), focusVisibility,
                menuSounds == null ? null : () => menuSounds.PlaySample("buttonsound"),
                () => host.CurrentScreen == ScreenState.Gameplay && !host.IsPaused);
            stack.Push(new SongSelectInputLayer(host));
            stack.Push(new ResultsInputLayer(host));
            stack.Push(new GameplayInputLayer(host));
            stack.Push(new PauseInputLayer(host));
            // Under the overlays, which close it before they open, and over song select, which it covers.
            if (music != null)
                stack.Push(new MusicInputLayer(host, music));
            if (maps != null)
                stack.Push(new GetMapsInputLayer(host, maps));
            if (profile != null)
                stack.Push(new ProfileInputLayer(host, profile));
            stack.Push(new SettingsSidebarInputLayer(host, sidebar));
            stack.Push(new SettingsSidebarDropdownInputLayer(host, sidebar));
            stack.Push(new SettingsSidebarKeyCaptureInputLayer(host, sidebar));
            stack.Push(new SettingsSidebarColourPickerInputLayer(host, sidebar));
            stack.Push(new ModSelectInputLayer(host, modSelect));
            stack.Push(new ModSelectDropdownInputLayer(host, modSelect));
            stack.Push(new SettingsInputLayer(host, settings));
            stack.Push(new SettingsDropdownInputLayer(host, settings));
            stack.Push(new SettingsKeyCaptureInputLayer(host, settings));
            stack.Push(new SettingsColourPickerInputLayer(host, settings));
            stack.Push(new SkinEditorInputLayer(host));
            stack.Push(new SkinEditorHexEditInputLayer(host));
            stack.Push(new SkinEditorDropdownInputLayer(host));
            stack.Push(new SkinEditorDialogInputLayer(host));
            stack.Push(new SkinEditorColourPickerInputLayer(host));
            if (rulesetManager != null && rulesetCompare != null && rulesetEditor != null)
                RulesetInputLayers.PushAll(stack, host, rulesetManager, rulesetCompare, rulesetEditor);
            stack.Push(new SkinGalleryInputLayer(host));
            stack.Push(new VolumeControlInputLayer(host));
            if (toasts != null && windowSize != null)
            {
                stack.Push(new NoticeToastInputLayer(toasts, windowSize));
                stack.Push(new UndoToastInputLayer(toasts, windowSize));
            }
            return stack;
        }
    }
}
