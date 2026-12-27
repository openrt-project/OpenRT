using OpenRT.UI.Screens;

namespace OpenRT
{
    // The game's side of the song folders the player adds in the settings.
    public partial class Game
    {
        private SongFolderChanges? songFolders;
        private bool toldOfUnreadSongFolders;

        private SongFolderChanges SongFolders => songFolders ??= new SongFolderChanges(dataRoot, notificationOverlay, SongFoldersChanged);

        // The rows of the settings follow the list at once, the songs with the next reload.
        private void SongFoldersChanged()
        {
            settingsScreen?.RefreshCatalog();
            settingsSidebar?.RefreshCatalog();
            libraryReloadDue = true;
        }

        // Whether a song that a library just read does not list may be taken for gone or renamed. Not while the removal of its
        // folder can be taken back, nor when the folders have changed since: likes would move to another song for good. The
        // next load finds the same renames again.
        private bool UnlistedSongsAreGone => !libraryReloadDue && songFolders?.OffersPutBack != true;

        // Once in a run of the game: the list is read again with every reload.
        private void TellOfUnreadSongFolders()
        {
            if (toldOfUnreadSongFolders || songLibrary?.FoldersUnread != true) return;
            toldOfUnreadSongFolders = true;
            SongFolders.TellUnread();
        }
    }
}
