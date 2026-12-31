using System;
using OpenRT.Accounts;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.MapDownloads;

namespace OpenRT
{
    // The game's side of downloading maps: whether it is on, its step, and showing a downloaded map in song select.
    public partial class Game
    {
        // Null in a visual snapshot run, and while no map server is set, which turns the download of maps off.
        private MapDownloadService? mapDownloads;
        private AccountState? lastAccountState;

        // Making it opens no connection and reads no file: an earlier run's downloads are taken up once the songs are in.
        private void CreateMapDownloads()
        {
            if (snapshotDirectory != null || MapServerAddress.Resolve(Console.WriteLine) is not { } address) return;
            mapDownloads = MapDownloadService.Create(address, dataRoot, GameVersion.Current, Console.WriteLine);
            lastAccountState = mapDownloads.Account?.State;
        }

        private void UpdateMapDownloads()
        {
            if (mapDownloads == null) return;
            mapDownloads.Update(libraryApplied ? loadedBeatmaps : null, currentScreen == ScreenState.Gameplay);
            var accountState = mapDownloads.Account?.State;
            if (!ReferenceEquals(accountState, lastAccountState))
            {
                lastAccountState = accountState;
                InvalidateAvatarProjection();
            }
            // Read again the way dropped files are: once song select is in view. Not before a scan that runs has ended, or
            // maps that land one after the other would start it anew each time.
            if (!libraryLoading && mapDownloads.TakeNewMaps()) libraryReloadDue = true;
        }

        /// <summary>
        /// Chooses a downloaded map in song select, which has to be in view; one the library has yet to read is chosen once it
        /// has. False when the player does not have the map.
        /// </summary>
        private bool SelectDownloadedMap(ListedMap map)
        {
            if (mapDownloads?.SetOf(map) is { } set)
            {
                SelectInSongSelect(set, set.Difficulties[0]);
                return true;
            }
            if (mapDownloads?.FileOf(map.Number) is not { } file) return false;
            dropSelection = new DroppedFile(file, DropKind.Chart, DropOutcome.AlreadyPresent, file);
            libraryReloadDue = true;
            return true;
        }
    }
}
