using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using OpenRT.Configuration;
using OpenRT.Library.OsuLazer;
using OpenRT.UI.Notifications;
using OpenRT.UI.Screens;

namespace OpenRT
{
    // The game's side of the songs of osu!lazer: the switch in the settings, the watch, and what the player is told.
    public partial class Game
    {
        // Long enough to read a message that says what to do.
        private const double OsuLazerAdviceMs = 7000.0;

        // Null in a visual snapshot run, which must not depend on what else is on the computer.
        private LazerLibrary? osuLazer;
        private LazerWatch? osuLazerWatch;
        private Task<FilePickerResult>? osuLazerPick;
        private Task<bool>? osuLazerChoice;
        private LazerStatus? osuLazerShown;
        private bool toldOsuLazerAway;
        private bool osuLazerDue;
        private volatile bool osuLazerMayWatch;

        // It waits until the first scan is shown.
        private void WatchOsuLazer()
        {
            if (osuLazer == null) return;
            var clock = Stopwatch.StartNew();
            osuLazerWatch = new LazerWatch(songLibrary, osuLazer, () => !osuLazerMayWatch, () => clock.Elapsed);
            osuLazerWatch.Start();
        }

        /// <summary>Takes up what the watch has seen and what the player has chosen (update thread).</summary>
        private void UpdateOsuLazer()
        {
            if (osuLazer == null) return;
            if (osuLazerWatch?.TakeScanDue() == true) osuLazerDue = true;
            TakeOsuLazerFolder();
            osuLazerMayWatch = libraryApplied && !libraryLoading && !libraryReloadDue && !osuLazerDue;

            var status = osuLazer.Status;
            if (ReferenceEquals(status, osuLazerShown)) return;
            // The row is a button while there is no library and a switch when there is one.
            bool otherRow = osuLazerShown?.IsMissing != status.IsMissing;
            osuLazerShown = status;
            if (otherRow) RefreshSettingsRows();

            bool away = status.Choice.On && status.IsAway;
            if (away && !toldOsuLazerAway)
                notificationOverlay.Post(Texts.Settings.OsuLazerLibrary(), Texts.Import.OsuLazerAway(), ToastType.Warning, OsuLazerAdviceMs);
            toldOsuLazerAway = away;
        }

        private void RefreshSettingsRows()
        {
            settingsScreen?.RefreshCatalog();
            settingsSidebar?.RefreshCatalog();
        }

        private LazerStatus OsuLazerStatus()
        {
            osuLazer!.WantCount();
            return osuLazer.Status;
        }

        private void SwitchOsuLazer()
        {
            if (osuLazer == null) return;
            try
            {
                osuLazer.Switch(!osuLazer.Status.Choice.On);
                osuLazerDue = true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                TellOsuLazerUnsaved(ex);
            }
        }

        private void ChooseOsuLazerFolder()
        {
            if (osuLazer == null || osuLazerPick != null || osuLazerChoice != null) return;
            string title = Texts.Import.OsuLazerWindowTitle();
            osuLazerPick = Task.Run(() => FilePicker.PickFolder(title));
        }

        // The folder can lie on a slow drive, so another thread looks into it.
        private void TakeOsuLazerFolder()
        {
            if (osuLazerPick is { IsCompleted: true } picked)
            {
                osuLazerPick = null;
                if (picked.IsFaulted) Console.WriteLine($"[ERROR] ERR_FILE_PICKER_FAILED: {picked.Exception?.GetBaseException().Message}");
                else if (picked.Result.Path is { } folder) osuLazerChoice = Task.Run(() => osuLazer!.Choose(folder));
                else if (picked.Result.Failed)
                    notificationOverlay.Post(Texts.Settings.OsuLazerLibrary(), Texts.Import.FolderWindowFailed(), ToastType.Warning);
            }

            if (osuLazerChoice is not { IsCompleted: true } chosen) return;
            osuLazerChoice = null;
            if (chosen.Exception?.GetBaseException() is { } fault) TellOsuLazerUnsaved(fault);
            else if (chosen.Result) osuLazerDue = true;
            else notificationOverlay.Post(Texts.Settings.OsuLazerLibrary(), Texts.Import.OsuLazerNotInFolder(), ToastType.Warning, OsuLazerAdviceMs);
        }

        private void TellOsuLazerUnsaved(Exception ex)
        {
            Console.WriteLine($"[WARN] ERR_OSU_LAZER_UNSAVED: {ex.GetType().Name}: {ex.Message}");
            notificationOverlay.Post(Texts.Settings.OsuLazerLibrary(), Texts.Import.OsuLazerUnsaved(), ToastType.Warning, OsuLazerAdviceMs);
        }
    }
}
