using System;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Localization;
using OpenRT.UI.Notifications;

namespace OpenRT.UI.Screens
{
    /// <summary>
    /// The buttons that put a keymode's own settings or keys back to the defaults. Each acts at once and offers to take that
    /// back; where the keymode had nothing of its own, nothing is told.
    /// </summary>
    internal static class KeymodeResets
    {
        public static void Overrides(VsrgSettings settings, KeymodeKey keymode, NotificationOverlay? toasts)
        {
            var before = settings.GetProfile(keymode);
            settings.ResetProfileOverrides(keymode);
            if (before?.HasOverrides != true) return;
            Offer(toasts, Texts.Settings.KeymodeWasReset(), Texts.Settings.KeymodeWasResetDetail(TextNames.Mode(keymode)),
                () => settings.RestoreProfileOverrides(keymode, before));
        }

        public static void Keys(VsrgSettings settings, KeymodeKey keymode, NotificationOverlay? toasts)
        {
            var before = settings.GetProfile(keymode);
            settings.ResetKeybinds(keymode);
            if (before?.Keybinds == null) return;
            Offer(toasts, Texts.Settings.LaneKeysWereReset(), Texts.Settings.LaneKeysWereResetDetail(TextNames.Mode(keymode)),
                () => settings.RestoreKeybinds(keymode, before));
        }

        private static void Offer(NotificationOverlay? toasts, string title, string detail, Action undo) =>
            toasts?.PostAction(title, detail, Texts.Common.TakeBackChange(), "Ctrl+Z", undo);
    }
}
