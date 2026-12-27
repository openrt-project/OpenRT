using OpenRT.UI.Screens;

namespace OpenRT
{
    // The game's side of the song folders the player adds in the settings.
    public partial class Game
    {
        private SongFolderChanges? songFolders;

        private SongFolderChanges SongFolders => songFolders ??= new SongFolderChanges(dataRoot, notificationOverlay, SongFoldersChanged);

        // The rows of the settings follow the list at once, the songs with the next reload.
        private void SongFoldersChanged()
        {
            settingsScreen?.RefreshCatalog();
            settingsSidebar?.RefreshCatalog();
            libraryReloadDue = true;
        }
    }
}
