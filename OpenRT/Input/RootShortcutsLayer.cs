using System;
using System.Numerics;
using OpenRT.UI.Kit;
using Veldrid;

namespace OpenRT.Input
{
    /// <summary>The key combinations that more than one layer has to recognize.</summary>
    public static class InputShortcuts
    {
        /// <summary>Ctrl+O: opens the settings, and closes them again from inside.</summary>
        public static bool IsSettingsToggle(in TimestampedKeyEvent e) => e.Key == Key.O && e.Modifiers.HasFlag(ModifierKeys.Control);

        /// <summary>Ctrl+P: opens the profile page, and closes it again from inside.</summary>
        public static bool IsProfileToggle(in TimestampedKeyEvent e) => e.Key == Key.P && e.Modifiers.HasFlag(ModifierKeys.Control);

        /// <summary>Ctrl+M: opens the music screen over song select, and closes it again from inside.</summary>
        public static bool IsMusicToggle(in TimestampedKeyEvent e) => e.Key == Key.M && e.Modifiers.HasFlag(ModifierKeys.Control);

        /// <summary>
        /// An auto-repeat of Enter or Space. A held activation key must not carry on into the overlay it opened (it would toggle
        /// the first row there), so the overlays that open from a key ignore the repeats.
        /// </summary>
        public static bool IsRepeatedActivation(in TimestampedKeyEvent e) =>
            e.Repeat && FocusNavigator.Classify(e.Key, e.Modifiers) == FocusCommand.Activate;

        /// <summary>
        /// An auto-repeat of Esc over a play. The settings pause a play whatever opens them, so the Esc may be the one held to
        /// pause it, and only a fresh press leaves them.
        /// </summary>
        public static bool IsEscHeldFromPlay(IGameInputHost host, in TimestampedKeyEvent e) =>
            e.Repeat && e.Key == Key.Escape && host.CurrentScreen == ScreenState.Gameplay;

        /// <summary>F11 or Alt+Enter: the next window mode.</summary>
        public static bool IsWindowModeKey(in TimestampedKeyEvent e) =>
            e.Key == Key.F11 || (e.Key == Key.Enter && e.Modifiers.HasFlag(ModifierKeys.Alt));

        /// <summary>Ctrl+Shift+G: the skin gallery, a developer screen.</summary>
        public static bool IsGalleryToggle(in TimestampedKeyEvent e) =>
            e.Key == Key.G && e.Modifiers.HasFlag(ModifierKeys.Control) && e.Modifiers.HasFlag(ModifierKeys.Shift);
    }

    /// <summary>
    /// The shortcuts that work whatever is open, so they sit in the stack's root, which sees every key press first: F12
    /// takes a screenshot, F11 and Alt+Enter change the window mode, and Ctrl+Shift+G shows or hides the skin gallery
    /// (which has to open over the settings and the mod select as well). The volume control is here too, because it works on
    /// every screen including a play: the wheel with Alt held and Alt+Up / Alt+Down change the selected volume (the first one
    /// only shows the control), Alt+Left / Alt+Right choose the previous or next meter while it is shown, and the wheel over
    /// the shown card changes the meter under the pointer. Keys with Alt held that these use never reach the layers below,
    /// so a play never sees Alt+Up or Alt+Down; plain arrows and a plain wheel are not touched.
    /// The auto-repeats of Ctrl+O, F11, Alt+Enter and F1 end here: what these keys open or switch, they would close or
    /// switch back while the key is held.
    /// </summary>
    public sealed class RootShortcutsLayer : InputLayer
    {
        private readonly IGameInputHost host;

        public RootShortcutsLayer(IGameInputHost host)
        {
            this.host = host;
        }

        public override bool HandleKeyDown(in TimestampedKeyEvent e)
        {
            if (e.Key == Key.F12)
            {
                // A held F12 is swallowed but takes one screenshot, not one per repeat.
                if (!e.Repeat) host.RequestScreenshot();
                return true;
            }
            if (e.Repeat && (InputShortcuts.IsSettingsToggle(e) || InputShortcuts.IsWindowModeKey(e) || e.Key == Key.F1))
                return true;
            if (InputShortcuts.IsGalleryToggle(e)) return MenuClick.AskIf(host.ToggleGallery());
            if (InputShortcuts.IsWindowModeKey(e))
            {
                host.CycleWindowMode();
                return true;
            }
            if (e.Modifiers.HasFlag(ModifierKeys.Alt)) return HandleVolumeKey(e);
            return false;
        }

        public override bool HandleRootWheel(float notches, Vector2 point, ModifierKeys modifiers, double timestampMs)
        {
            if (notches == 0f) return false;
            var hit = host.Volume.Visible ? host.VolumeHitAt(point) : VolumeHit.Outside;
            bool overShownCard = hit.Kind != VolumeHitKind.Outside;
            if (!modifiers.HasFlag(ModifierKeys.Alt) && !overShownCard) return false;

            // The card can appear under a pointer that has not moved since, so the turn itself counts as pointing at it.
            if (overShownCard) host.Volume.PointerMoved(true, hit.Kind == VolumeHitKind.Meter ? hit.Meter : null, (long)timestampMs);

            // A window may report several notches in one turn; each counts as a notch of its own, so a fast spin speeds up.
            int count = Math.Max(1, (int)MathF.Round(MathF.Abs(notches)));
            for (int i = 0; i < count; i++) host.Volume.Step(notches > 0f ? 1 : -1, (long)timestampMs);
            return true;
        }

        private bool HandleVolumeKey(in TimestampedKeyEvent e)
        {
            long nowMs = (long)e.TimestampMs;
            switch (e.Key)
            {
                case Key.Up:
                    host.Volume.Step(1, nowMs);
                    return true;
                case Key.Down:
                    host.Volume.Step(-1, nowMs);
                    return true;
                case Key.Left:
                    return host.Volume.Select(-1, nowMs);
                case Key.Right:
                    return host.Volume.Select(1, nowMs);
                default:
                    return false;
            }
        }
    }
}
