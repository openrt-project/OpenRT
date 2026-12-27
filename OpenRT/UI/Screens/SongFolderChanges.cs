using System;
using System.IO;
using OpenRT.Beatmaps;
using OpenRT.Storage;
using OpenRT.UI.Notifications;

namespace OpenRT.UI.Screens
{
    /// <summary>
    /// Adds and removes the player's song folders for the settings and tells the player how it went. A change that cannot be
    /// saved leaves the list as it was. It runs on the update thread, where an exception would end the game.
    /// </summary>
    internal sealed class SongFolderChanges
    {
        // Long enough to read the messages that say what to do.
        private const double AdviceMs = 7000.0;

        private readonly string dataRoot;
        private readonly NotificationOverlay toasts;
        private readonly Action changed;

        /// <param name="changed">Runs after each change, before the player is told.</param>
        public SongFolderChanges(string dataRoot, NotificationOverlay toasts, Action changed)
        {
            this.dataRoot = dataRoot;
            this.toasts = toasts;
            this.changed = changed;
        }

        /// <summary>The step that replaces the saved list, given by tests that let it fail.</summary>
        internal Action<string, string, bool> Move { get; init; } = FileReplacement.Move;

        /// <summary>Whether the player can still take back the last removal; until then the songs of that folder are not gone.</summary>
        public bool OffersPutBack => toasts.HasActionOf(this);

        public void Add(string folderPath)
        {
            string name = SettingsLabels.FolderDisplayName(folderPath);
            try
            {
                if (ChartLibrary.AddExternalFolder(dataRoot, folderPath, Move))
                {
                    changed();
                    Tell(Texts.Import.SongFolderAdded(name), ToastType.Success);
                }
                else if (!Directory.Exists(folderPath)) Tell(Texts.Import.SongFolderMissing(), ToastType.Warning);
                else Tell(Texts.Import.SongFolderDuplicate(), ToastType.Info);
            }
            catch (Exception ex) when (IsDiskFailure(ex))
            {
                TellUnsaved(folderPath, ex, Texts.Import.SongFolderAddFailed(name));
            }
        }

        /// <summary>Removes the folder at once and offers to take that back.</summary>
        public void Remove(string folderPath)
        {
            string name = SettingsLabels.FolderDisplayName(folderPath);
            try
            {
                if (!ChartLibrary.RemoveExternalFolder(dataRoot, folderPath, Move, out int place)) return;
                changed();
                toasts.PostAction(Texts.Settings.GroupSongFolders(), Texts.Import.SongFolderRemoved(name), Texts.Common.TakeBackChange(), "Ctrl+Z",
                    () => PutBack(folderPath, place), owner: this);
            }
            catch (Exception ex) when (IsDiskFailure(ex))
            {
                TellUnsaved(folderPath, ex, Texts.Import.SongFolderRemoveFailed(name));
            }
        }

        private void PutBack(string folderPath, int place)
        {
            try
            {
                if (ChartLibrary.PutBackExternalFolder(dataRoot, folderPath, place, Move)) changed();
            }
            catch (Exception ex) when (IsDiskFailure(ex))
            {
                TellUnsaved(folderPath, ex, Texts.Import.SongFolderAddFailed(SettingsLabels.FolderDisplayName(folderPath)));
            }
        }

        /// <summary>Tells the player that the saved list, or a part of it, could not be read.</summary>
        public void TellUnread() =>
            toasts.Post(Texts.Settings.GroupSongFolders(), Texts.Import.SongFoldersUnreadable(), ToastType.Warning, AdviceMs);

        private static bool IsDiskFailure(Exception ex) => ex is IOException || ex is UnauthorizedAccessException;

        private void Tell(string message, ToastType type) => toasts.Post(Texts.Settings.GroupSongFolders(), message, type);

        private void TellUnsaved(string folderPath, Exception ex, string message)
        {
            Console.WriteLine($"[WARN] ERR_SONG_FOLDERS_UNSAVED: {folderPath}: {ex.Message}");
            toasts.Post(Texts.Settings.GroupSongFolders(), message, ToastType.Warning, AdviceMs);
        }
    }
}
