using System;
using System.ComponentModel;
using System.Diagnostics;
using OpenRT.Formats;
using OpenRT.Updates;

namespace OpenRT
{
    // The game's side of the notice of a newer version: what counts as a menu in view, and the browser.
    public partial class Game
    {
        // Null in a visual snapshot run, which asks nobody.
        private UpdateChecker? updateChecker;

        // Making it opens no connection: the first question is asked from the update step, once the songs are in.
        private void CreateUpdateChecker()
        {
            if (snapshotDirectory != null) return;
            updateChecker = new UpdateChecker(new GitHubReleaseFeed(GameVersion.Current), skinManager.Updates, notificationOverlay,
                GameVersion.Current, () => DateTimeOffset.UtcNow, OpenPage, Console.WriteLine);
        }

        // Song select, its music screen or the profile page, with nothing over it.
        private bool IsMenuInView => currentScreen == ScreenState.SongSelect && !settingsOpen && !settingsSidebarOpen
            && !modSelect.IsOpen && !IsRulesetOverlayOpen && skinGallery?.IsOpen != true;

        /// <summary>Opens <paramref name="address"/> in the player's web browser.</summary>
        private static void OpenPage(string address)
        {
            try
            {
                using var browser = Process.Start(new ProcessStartInfo { FileName = address, UseShellExecute = true });
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
            {
                Console.WriteLine($"[WARN] ERR_OPEN_PAGE_FAILED: {address}: {ex.Message}");
            }
        }
    }
}
