using System.Threading;
using OpenRT.Configuration;
using OpenRT.Storage;
using OpenRT.UI.Notifications;

namespace OpenRT
{
    // What the player is told when the file of the settings cannot be read or written.
    public partial class Game
    {
        // Three sentences about something the player has to do take longer to read than other toasts.
        private const double SettingsFileToastMs = 15_000.0;

        // Shared by the read of the window mode before the window opens and the later one of all settings.
        private FilePatience settingsPatience = new();

        private SettingsStore OpenSettingsStore()
        {
            var store = new SettingsStore(dataRoot, writable: snapshotDirectory == null, patience: settingsPatience);
            store.ChangesAtRisk += () => PostAboutSettings(Texts.Messages.SettingsUnsaved());
            if (store.StartedUnread) PostAboutSettings(Texts.Messages.SettingsUnreadable());
            return store;
        }

        private void PostAboutSettings(string text) =>
            notificationOverlay?.Post(Texts.Messages.SettingsNoticeTitle(), text, ToastType.Warning, SettingsFileToastMs);

        // The window opened in the mode of its own, earlier read. Where the later one failed, the setting holds the default.
        private void ShowTheBoundWindowMode()
        {
            if (snapshotDirectory == null && skinManager.WindowMode.Value != appliedWindowMode)
                Interlocked.Exchange(ref pendingWindowMode, (int)skinManager.WindowMode.Value);
        }
    }
}
