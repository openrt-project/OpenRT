using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using OpenRT.Accounts;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Input;
using OpenRT.MapDownloads;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Screens;

namespace OpenRT
{
    // The game's side of the page of maps: what it is given, when it opens, and who has the music while a preview sounds.
    public partial class Game
    {
        // Null while the game has no map server, which leaves the menu rail without its entry.
        private GetMapsScreen? getMapsScreen;
        // The downloads the number on the menu rail was last counted from.
        private IReadOnlyList<MapDownload>? countedDownloads;
        // Cached header user-pill stamp so unchanged ticks allocate nothing.
        private GetMapsPillStamp? cachedGetMapsPillStamp;
        // Served by the message pump, on the window's thread.
        private readonly ClipboardText clipboard = ClipboardText.OfSystem(Console.WriteLine);

        private bool IsGetMapsOpen => getMapsScreen?.IsOpen == true;

        /// <summary>
        /// Immutable stamp for the Get Maps header user pill, reused across ticks when unchanged so polling allocates nothing.
        /// </summary>
        internal sealed record GetMapsPillStamp(
            object? Rating,
            bool IsSignedIn,
            string? AccountName,
            string LocalName,
            int AvatarGeneration);

        /// <summary>
        /// Returns <paramref name="cached"/> unchanged when nothing affecting the header user pill changed, otherwise
        /// updates <paramref name="cached"/> with a new <see cref="GetMapsPillStamp"/>.
        /// </summary>
        internal static GetMapsPillStamp UpdateGetMapsPillStamp(
            ref GetMapsPillStamp? cached,
            object? rating,
            AccountState? accountState,
            string? localName,
            int avatarGen)
        {
            string? accountName = accountState is AccountState.SignedIn { Name: var rawAccount } && !string.IsNullOrWhiteSpace(rawAccount)
                ? rawAccount.Trim()
                : null;
            bool isSignedIn = accountName != null;
            string local = localName ?? "";
            if (cached is { } prev
                && Equals(prev.Rating, rating)
                && prev.IsSignedIn == isSignedIn
                && string.Equals(prev.AccountName, accountName, StringComparison.Ordinal)
                && string.Equals(prev.LocalName, local, StringComparison.Ordinal)
                && prev.AvatarGeneration == avatarGen)
            {
                return prev;
            }
            return cached = new GetMapsPillStamp(rating, isSignedIn, accountName, local, avatarGen);
        }

        internal static GetMapsPillStamp BuildGetMapsPillStamp(
            object? rating,
            AccountState? accountState,
            string? localName,
            int avatarGen)
        {
            GetMapsPillStamp? stamp = null;
            return UpdateGetMapsPillStamp(ref stamp, rating, accountState, localName, avatarGen);
        }

        private void CreateGetMaps()
        {
            MenuRail.OffersMaps = mapDownloads != null;
            MenuRail.MapsWaiting = 0;
            if (mapDownloads is not { } service) return;
            var covers = new CoverCache(service.Server, Path.Combine(dataRoot, "Cache", "map-covers"), Console.WriteLine);
            var preview = new MapPreviewPlayer(service.Server, audioManager.LoadTrack, new MenuMusic(this), PreviewFailed, Console.WriteLine);
            getMapsScreen = new GetMapsScreen(new GetMapsEnvironment
            {
                Service = service,
                Covers = covers,
                Preview = preview,
                Library = () => libraryApplied ? loadedBeatmaps : null,
                NowMs = () => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency,
                Player = () => PlayerNow(chartList.Items, highlighted?.Set ?? currentBeatmapSet),
                PlayerAction = ProfilePlayerAction,
                PlayerStamp = () => (object?)headerSong ?? currentTrack,
                UserPill = () => CurrentUserPill(keymodeTabSnapshot.ActiveKeymode),
                PillStamp = () => UpdateGetMapsPillStamp(
                    ref cachedGetMapsPillStamp,
                    cachedModeRating,
                    service.Account?.State,
                    skinManager.PlayerName.Value,
                    Volatile.Read(ref avatarGeneration)),
                RailStyle = () => skinManager.MenuRail.Value,
                ShowExplicit = skinManager.ShowExplicitMaps,
                OpenRail = OpenFromRail,
                OpenProfile = OpenProfile,
                PlayMap = ShowMapInSongSelect,
                PlayOwnMaps = () => OpenFromRail(MenuRail.IndexOf(RailDestination.Play)),
                OpenMapsFolder = () => OpenFolder(ChartLibrary.ImportDirectory(dataRoot)),
                OpenPage = OpenPage,
                Notify = (message, type) => notificationOverlay.Post(Texts.GetMaps.ScreenName(), message, type),
                Clipboard = clipboard
            })
            {
                Visibility = focusVisibility
            };
        }

        /// <summary>Opens the page of maps over song select.</summary>
        private void OpenGetMaps()
        {
            if (currentScreen != ScreenState.SongSelect || getMapsScreen is not { IsOpen: false } screen) return;
            CancelPendingStart();
            CloseMusic();
            CloseSongSelectRulesetMenu();
            songSelectScreen.CloseModeMenu();
            modSelect.Close();
            CloseProfile();
            if (settingsSidebarOpen) CloseSettingsSidebar();
            if (skinEditorOpen) CloseSkinEditor();
            if (settingsOpen) CloseSettings();
            CloseRulesetScreens();
            if (skinGallery?.IsOpen == true) skinGallery.IsOpen = false;
            songSelectScreen.ClearHover();
            songSelectScreen.CancelPointer();
            screen.Open();
        }

        private void CloseGetMaps() => getMapsScreen?.Close();

        /// <summary>Moves the page on and keeps the number of downloads on the menu rail (update thread, each tick).</summary>
        private void UpdateGetMaps()
        {
            if (getMapsScreen == null || mapDownloads == null) return;
            // Nothing of the page runs during a play or on any screen but song select, which also ends a preview there.
            if (currentScreen != ScreenState.SongSelect)
            {
                CloseGetMaps();
                return;
            }
            getMapsScreen.Update();
            var items = mapDownloads.Downloads.Items;
            if (ReferenceEquals(items, countedDownloads)) return;
            countedDownloads = items;
            int waiting = 0;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].State is not (DownloadState.Done or DownloadState.Failed)) waiting++;
            }
            MenuRail.MapsWaiting = waiting;
        }

        private void DisposeGetMaps()
        {
            getMapsScreen?.Dispose();
            if (getMapsScreen == null) return;
            MenuRail.OffersMaps = false;
            MenuRail.MapsWaiting = 0;
        }

        /// <summary>Leaves the page with a downloaded map chosen in song select.</summary>
        private void ShowMapInSongSelect(ListedMap map)
        {
            CloseGetMaps();
            if (!SelectDownloadedMap(map))
            {
                notificationOverlay.Post(Texts.GetMaps.ScreenName(), Texts.GetMaps.MapMissing(), ToastType.Warning);
                return;
            }
            songSelectScreen.SetFocus(SongSelectFocus.List);
        }

        private void PreviewFailed(MapFault? fault)
        {
            // The sign-in card says that itself.
            if (fault is MapFault.SignInNeeded or MapFault.SessionEnded or MapFault.Suspended or MapFault.Closing) return;
            notificationOverlay.Post(Texts.GetMaps.ScreenName(), fault switch
            {
                MapFault.Offline => Texts.GetMaps.PreviewOffline(),
                MapFault.DailyLimit => Texts.GetMaps.PreviewDailyLimit(),
                MapFault.GameTooOld => Texts.Common.GameTooOldNotice(),
                _ => Texts.GetMaps.PreviewFailed()
            }, ToastType.Warning);
        }

        /// <summary>
        /// The music of the menus, whoever plays it: the music player while it listens, else song select's track. A preview
        /// pauses it and gives it back, and ends when the player starts the music again.
        /// </summary>
        private sealed class MenuMusic : IPreviewMusic
        {
            private readonly Game game;
            private bool heldPlayer;
            private AudioTrack? heldTrack;

            public MenuMusic(Game game) => this.game = game;

            public void Hold()
            {
                heldPlayer = false;
                heldTrack = null;
                if (game.musicPlayer.IsListening)
                {
                    if (!game.musicPlayer.IsPlaying) return;
                    game.musicPlayer.TogglePlay();
                    heldPlayer = true;
                }
                else if (game.currentTrack is { } track && !game.songMusic.Paused)
                {
                    game.songMusic.Pause(track);
                    heldTrack = track;
                }
            }

            public bool Keep()
            {
                if (game.musicPlayer.IsListening) return !game.musicPlayer.IsPlaying;
                if (game.currentTrack is not { } track || game.songMusic.Paused) return true;
                // The track that was held plays again: the player asked for it.
                if (ReferenceEquals(track, heldTrack)) return false;
                // A library read again while the preview sounds starts its song anew.
                game.songMusic.Pause(track);
                heldTrack = track;
                return true;
            }

            public void Return()
            {
                if (heldPlayer && game.musicPlayer.IsListening && !game.musicPlayer.IsPlaying) game.musicPlayer.TogglePlay();
                if (heldTrack != null && ReferenceEquals(game.currentTrack, heldTrack) && game.songMusic.Paused) game.songMusic.Resume(heldTrack);
                heldPlayer = false;
                heldTrack = null;
            }
        }
    }
}
