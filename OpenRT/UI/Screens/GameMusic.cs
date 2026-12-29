using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Input;
using OpenRT.Rating;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT
{
    // The game's side of the music screen: who has the music, and what the header player shows while it is the player's.
    public partial class Game
    {
        /// <summary>What the header player shows while the music player has the music.</summary>
        private sealed record HeaderSong(BeatmapSet Set, BeatmapDifficulty Difficulty, string Title, string Artist, MusicPlayerState State,
            bool Liked);

        private MusicPlayer musicPlayer = null!;
        private MusicScreen musicScreen = null!;
        // The selection of song select the player last kept playing through: selecting it again changes nothing.
        private string? listeningSelectionKey;
        // Song select's music is paused because the music screen shows the song the queue waits on.
        private bool musicHeldSongSelect;
        private volatile HeaderSong? headerSong;
        private volatile IReadOnlySet<string> likedSongs = new HashSet<string>();
        private double headerPositionMs, headerLengthMs;
        private int headerVersion = -1;
        private int likedSongsVersion = -1;

        private void CreateMusic()
        {
            musicPlayer = new MusicPlayer(new MusicPlayerEnvironment
            {
                Load = (set, difficulty) =>
                {
                    RtmParser.ExtractMedia(set, ChartLibrary.MediaDirectory(dataRoot));
                    RtmParser.ExtractSong(set, difficulty, ChartLibrary.MediaDirectory(dataRoot));
                    return audioManager.LoadMusic(set, difficulty);
                },
                // A visual snapshot reads and writes nothing, so its shots do not depend on what was played before.
                Store = snapshotDirectory == null ? new MusicStore(database, dbWriteQueue) : null,
                LoadPlays = playStore.LoadChartPlays,
                DateAddedOf = dateAdded.Get,
                HasOutput = () => audioManager.HasOutput,
                TakingOver = MakeWayForMusicPlayer,
                NotSaved = message => notificationOverlay.Post(Texts.Common.MusicScreen(), message, ToastType.Warning),
                PreservePitch = () => audioManager.PreservePitch.Value
            });
            SubscribePitchChanges();
            musicPlayer.Restore();

            musicScreen = new MusicScreen(new MusicScreenEnvironment
            {
                Player = musicPlayer,
                // Counts only while there are no songs to list, so a library read again stays in use meanwhile.
                LibraryLoading = () => libraryLoading || !libraryApplied,
                Volume = () => (float)(audioManager.MusicVolume.Value / 100.0),
                SetVolume = volume => audioManager.MusicVolume.Value = Math.Round(volume * 100.0),
                Muted = () => audioManager.Muted.Value,
                ToggleMute = () => audioManager.Muted.Value = !audioManager.Muted.Value,
                UserPill = () => CurrentUserPill(keymodeTabSnapshot.ActiveKeymode),
                RailStyle = () => skinManager.MenuRail.Value,
                OpenRail = OpenFromRail,
                OpenProfile = OpenProfile,
                Import = () => OpenFromRail(MenuRail.IndexOf(RailDestination.Import)),
                PlayMap = ShowInSongSelect,
                Cleared = undo => notificationOverlay.PostAction(Texts.Music.QueueHeading(), Texts.Music.QueueEmptied(),
                    Texts.Common.TakeBackChange(), "Ctrl+Z", undo),
                Restored = () => notificationOverlay.DismissAction(),
                Closed = ResumeHeldMusic
            })
            {
                Visibility = focusVisibility
            };
        }

        /// <summary>Opens the music screen over song select.</summary>
        private void OpenMusic()
        {
            if (currentScreen != ScreenState.SongSelect || musicScreen.IsOpen) return;
            CancelPendingStart();
            CloseGetMaps();
            CloseSongSelectRulesetMenu();
            songSelectScreen.CloseModeMenu();
            modSelect.Close();
            CloseProfile();
            if (settingsSidebarOpen) CloseSettingsSidebar();
            // The rail stays live beside the settings page, which would otherwise stay over the screen.
            if (settingsOpen) CloseSettings();
            CloseRulesetScreens();
            songSelectScreen.ClearHover();
            songSelectScreen.CancelPointer();
            SettleMusic();
            musicScreen.Open();
        }

        // The music screen and the page of maps both lie over song select, and give way to the same things.
        private void CloseMusic()
        {
            musicScreen?.Close();
            CloseGetMaps();
        }

        /// <summary>
        /// The music screen shows what is heard: the player takes song select's music over when that loses nothing, and song
        /// select's music is held while the screen shows the other song the queue waits on.
        /// </summary>
        private void SettleMusic()
        {
            // While a newer selection is loading, the track is the song being left; its load settles the music again.
            if (musicPlayer.IsListening || MusicLoading() || currentTrack is not { } track || currentTrackSongKey is not { } key) return;
            bool paused = PausedByPlayer;
            // A mix is one chart's sounds and a preview clip is a piece of them, not the song listed under this key, so both
            // stay with song select.
            if (!PlaysSoundMix && !PlaysClip && musicPlayer.TryAdopt(key, track, paused))
            {
                songMusic.Release(track);
                currentTrack = null;
                currentTrackSetKey = null;
                currentTrackSongKey = null;
                musicHeldSongSelect = false;
                listeningSelectionKey = SelectedSongKey();
            }
            else if (musicPlayer.IsWaiting && !songMusic.Paused)
            {
                songMusic.Pause(track);
                musicHeldSongSelect = true;
            }
        }

        // Whether song select's pause is the player's own, not the music screen holding the music.
        private bool PausedByPlayer => songMusic.Paused && !musicHeldSongSelect;

        private void ResumeHeldMusic()
        {
            if (musicHeldSongSelect && !musicPlayer.IsListening && currentTrack is { } track) songMusic.Resume(track);
            musicHeldSongSelect = false;
        }

        private string? SelectedSongKey() =>
            highlighted is { } shown ? shown.Set.SongKeyOf(shown.Difficulty) : currentBeatmapSet?.SongKeyOf(currentDifficulty);

        private void MakeWayForMusicPlayer()
        {
            listeningSelectionKey = SelectedSongKey();
            musicHeldSongSelect = false;
            LeaveTrack();
        }

        /// <summary>
        /// Whether a selection of this difficulty leaves the music player playing, and remembers the selection when it does: its
        /// song is the one kept before, or the one the player plays, or the music screen is up.
        /// </summary>
        private bool KeepListening(BeatmapSet set, BeatmapDifficulty difficulty)
        {
            if (musicPlayer?.IsListening != true) return false;
            string song = set.SongKeyOf(difficulty);
            // The music screen, the page of maps and the profile page take every key and click, so a selection that moves under them came from an
            // import or a reload.
            if (musicScreen?.IsOpen != true && !IsProfileOpen && !IsGetMapsOpen && song != listeningSelectionKey && song != musicPlayer.CurrentKey) return false;
            listeningSelectionKey = song;
            return true;
        }

        /// <summary>Advances the music player and hands the draw thread what it shows (update thread, each tick).</summary>
        private void UpdateMusic(double frameStampMs)
        {
            musicPlayer.Update((long)frameStampMs);
            musicScreen.Publish();

            if (musicPlayer.ActivityVersion != likedSongsVersion)
            {
                likedSongsVersion = musicPlayer.ActivityVersion;
                likedSongs = musicPlayer.Activity().Songs.Values.Where(s => s.Liked).Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
                headerVersion = -1;
            }

            Volatile.Write(ref headerPositionMs, musicPlayer.PositionMs);
            Volatile.Write(ref headerLengthMs, musicPlayer.LengthMs);
            if (musicPlayer.Version == headerVersion) return;
            headerVersion = musicPlayer.Version;
            if (!musicPlayer.IsListening || musicPlayer.CurrentSong is not { } song)
            {
                headerSong = null;
                return;
            }
            var state = musicPlayer.Deck switch
            {
                MusicDeck.Loading => MusicPlayerState.Loading,
                MusicDeck.Playing => MusicPlayerState.Playing,
                _ => MusicPlayerState.Paused
            };
            headerSong = new HeaderSong(song.Set, song.Difficulty, song.Title, song.Artist, state, musicPlayer.IsLiked(song.Key));
        }

        /// <summary>Whether the header player's next button carries on with the queue.</summary>
        private bool NextContinuesQueue() => musicPlayer?.IsListening == true
            || (musicPlayer?.Owner == MusicOwner.AfterPlay && (musicPlayer.Queue.Current != null || musicPlayer.Queue.UpNext.Count > 0));

        private void ToggleHeaderLike()
        {
            string? key = musicPlayer.IsListening ? musicPlayer.CurrentKey : SelectedSongKey();
            if (string.IsNullOrEmpty(key)) return;
            MenuClick.Ask();
            musicPlayer.ToggleLike(key);
        }

        /// <summary>
        /// Leaves the music screen with a difficulty of <paramref name="song"/> selected in song select, on the mode tab that
        /// has it and without a search that would hide it.
        /// </summary>
        private void ShowInSongSelect(MusicSong song)
        {
            CloseMusic();
            var listed = loadedBeatmaps.FirstOrDefault(s => s.SetKey == song.Set.SetKey) ?? song.Set;
            var ofSong = listed.Difficulties.Where(d => listed.SongKeyOf(d) == song.Key).ToList();
            if (ofSong.Count == 0) return;
            var target = ChartSearch.FilterDifficulties(listed, keymodeTabs.ActiveKeymode, keymodeTabs.Choices)
                .FirstOrDefault(d => listed.SongKeyOf(d) == song.Key)
                ?? ofSong[0];
            SelectInSongSelect(listed, target);
            songSelectScreen.SetFocus(SongSelectFocus.List);
        }

        /// <summary>
        /// Whether every song folder the player added can be read; a missing one makes its songs look renamed. It reads the
        /// disk, which a sleeping drive or a network share can stall, so it runs on the library's worker.
        /// </summary>
        private bool SongFoldersPresent() =>
            ChartLibrary.ChartFolders(dataRoot).Skip(1).Concat(ChartLibrary.ExternalFolders(dataRoot)).All(Directory.Exists);

        private SongSelectUserPill CurrentUserPill(KeymodeKey? activeKeymode)
        {
            int generation = Volatile.Read(ref avatarGeneration);
            if (Volatile.Read(ref cachedHeaderAvatarGen) != generation)
            {
                string selectedAvatar = skinManager.PlayerAvatar.Value;
                cachedHeaderAvatar = !string.IsNullOrWhiteSpace(selectedAvatar) ? avatarStore?.ResolveAvatar(selectedAvatar) : null;
                Volatile.Write(ref cachedHeaderAvatarGen, generation);
            }
            var avatar = cachedHeaderAvatar;
            var ratingNow = cachedModeRating;
            var keymode = activeKeymode ?? KeymodeKey.Typing;
            double? rating = ratingNow != null && ratingNow.Keymode == keymode ? ratingNow.Rating : null;
            return SongSelectUserPill.Build(
                skinManager.PlayerName.Value,
                keymode,
                rating,
                avatar?.FullPath,
                avatar?.WriteTicks ?? 0,
                mapDownloads?.Account?.State);
        }

        /// <summary>The header player's model while the music player has the music, else null (draw thread).</summary>
        private NowPlaying? MusicHeader()
        {
            if (headerSong is not { } song) return null;
            return new NowPlaying(song.Title, song.Artist, Volatile.Read(ref headerPositionMs), Volatile.Read(ref headerLengthMs),
                song.State, CanPrevious: true, CanNext: true)
            {
                Cover = new PlayerCover(song.Difficulty.BackgroundFilePath ?? song.Set.BackgroundFilePath, false,
                    ArtPlaceholder.SeedOf(song.Title, song.Artist)),
                Liked = song.Liked,
                CanOpen = true
            };
        }

        private sealed partial class InputHost
        {
            public void OpenMusic() => game.OpenMusic();
        }
    }
}
