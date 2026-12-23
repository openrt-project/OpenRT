using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using OpenRT.Beatmaps;
using OpenRT.Rating;
using OpenRT.Storage;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;

namespace OpenRT
{
    // The game's side of the profile page.
    public partial class Game
    {
        private ProfileScreen profileScreen = null!;
        // Set while the results on screen were opened from the profile page, which leaving them goes back to.
        private bool returnToProfile;

        private void CreateProfile()
        {
            var service = new ProfileSummaryService(playStore, new RatingStoreSkillsetProvider(ratingStore), earlierChartHashes: EarlierChartHashes,
                chartLookup: ProfileChartLookup);
            profileScreen = new ProfileScreen(new ProfileScreenEnvironment
            {
                LoadSummary = service.GetModeSummaryAsync,
                LoadHistory = service.GetHistoryAsync,
                LoadModeTabs = token => Task.Run(() => service.GetModeTabs(GetInstalledKeymodesForProfile()), token),
                Identity = GetProfilePlayerIdentity,
                Player = () => PlayerNow(chartList.Items, highlighted?.Set ?? currentBeatmapSet),
                PlayerAction = ProfilePlayerAction,
                RailStyle = () => skinManager.MenuRail.Value,
                OpenRail = OpenFromRail,
                ChangePicture = ShowPictureSettings,
                FindChart = FindChartFromProfile,
                OpenPlay = OpenPlayFromProfile,
                PlayChart = PlayChartFromProfile,
                Closed = () => dropSpaceThisTick = true
            })
            {
                Visibility = focusVisibility
            };
        }

        // Titles and difficulties of played charts come from the library as it is when the page is read; the ratings are
        // the ones already worked out, so nothing is rated here.
        private Func<string, double, ProfileChartInfo?> ProfileChartLookup()
        {
            var byHash = new Dictionary<string, (BeatmapSet Set, BeatmapDifficulty Difficulty)>(StringComparer.OrdinalIgnoreCase);
            foreach (var set in Volatile.Read(ref loadedBeatmaps))
            {
                foreach (var difficulty in set.Difficulties)
                {
                    if (!string.IsNullOrEmpty(difficulty.ChartHash)) byHash.TryAdd(difficulty.ChartHash, (set, difficulty));
                }
            }
            return (hash, rate) =>
            {
                if (!byHash.TryGetValue(hash, out var chart)) return null;
                var rating = ratingCache?.RatingAt(chart.Difficulty, rate) ?? ratingCache?.RatingAt(chart.Difficulty, 1.0);
                double? difficulty = rating is { RrStatus: RatingStatus.Rated, Rr: double value } ? value : null;
                return new ProfileChartInfo(chart.Set.Meta.SongName, chart.Difficulty.Name, difficulty, chart.Difficulty.Length.TotalSeconds);
            };
        }

        private bool IsProfileOpen => profileScreen?.IsOpen == true;

        private void CloseProfile() => profileScreen?.Close();

        /// <summary>Opens the profile page, from song select or the music screen.</summary>
        private void OpenProfile()
        {
            if (currentScreen != ScreenState.SongSelect || profileScreen == null || profileScreen.IsOpen) return;
            CloseMusic();
            CloseSongSelectRulesetMenu();
            songSelectScreen.CloseModeMenu();
            modSelect.Close();
            if (settingsSidebarOpen) CloseSettingsSidebar();
            if (skinEditorOpen) CloseSkinEditor();
            if (settingsOpen) CloseSettings();
            CloseRulesetScreens();
            if (skinGallery?.IsOpen == true) skinGallery.IsOpen = false;
            songSelectScreen.ClearHover();
            songSelectScreen.CancelPointer();
            profileScreen.Open(keymodeTabSnapshot.ActiveKeymode ?? KeymodeKey.Typing);
        }

        private void ToggleProfile()
        {
            if (IsProfileOpen) CloseProfile();
            else OpenProfile();
        }

        private void ProfilePlayerAction(MusicPlayerAction action, double seek)
        {
            switch (action)
            {
                case MusicPlayerAction.Previous:
                    PlayerPrevious();
                    break;
                case MusicPlayerAction.PlayPause:
                    TogglePlayerPause();
                    break;
                case MusicPlayerAction.Next:
                    PlayerNext();
                    break;
                case MusicPlayerAction.Seek:
                    SeekMusic(seek);
                    break;
                case MusicPlayerAction.Like:
                    ToggleHeaderLike();
                    break;
                case MusicPlayerAction.Open:
                    OpenMusic();
                    break;
            }
        }

        // The picture and the name are chosen in the settings, so the page hands over to the panel at those rows.
        private void ShowPictureSettings()
        {
            OpenSettingsSidebar();
            settingsSidebar.SetQuery("profile picture");
        }

        private void FindChartFromProfile(KeymodeKey keymode)
        {
            CloseProfile();
            if (keymodeTabs.SelectKeymode(keymode)) ApplyActiveKeymodeSwitch();
            songSelectScreen.SetFocus(SongSelectFocus.List);
        }

        private (BeatmapSet Set, BeatmapDifficulty Difficulty)? ChartOfHash(string chartHash)
        {
            if (string.IsNullOrEmpty(chartHash)) return null;
            foreach (var set in loadedBeatmaps)
            {
                foreach (var difficulty in set.Difficulties)
                {
                    if (string.Equals(difficulty.ChartHash, chartHash, StringComparison.OrdinalIgnoreCase)) return (set, difficulty);
                }
            }
            return null;
        }

        /// <summary>Shows a saved play's results as song select's score cards do, or starts its replay.</summary>
        private void OpenPlayFromProfile(string replayPath, string chartHash, bool watch)
        {
            if (ChartOfHash(chartHash) is not { } chart)
            {
                notificationOverlay.Post("Profile", "This chart is no longer in your library.", ToastType.Warning);
                return;
            }
            PlayRecord? record;
            try
            {
                record = playStore.GetByReplayPath(replayPath);
            }
            catch (Exception ex) when (ex is SqliteException or IOException or ArgumentException)
            {
                Console.WriteLine($"[WARN] ERR_PROFILE_PLAY_OPEN_FAILED: {ex.Message}");
                record = null;
            }
            if (record == null)
            {
                notificationOverlay.Post("Profile", "This play can't be opened right now.", ToastType.Warning);
                return;
            }
            CloseProfile();
            ShowPastPlay(record, chart.Set, chart.Difficulty);
            returnToProfile = true;
            if (watch && playResult?.CanWatchReplay == true) PerformResultsAction(PlayResult.WatchReplayAction);
        }

        private void PlayChartFromProfile(string chartHash)
        {
            if (ChartOfHash(chartHash) is not { } chart)
            {
                notificationOverlay.Post("Profile", "This chart is no longer in your library.", ToastType.Warning);
                return;
            }
            CloseProfile();
            SelectInSongSelect(chart.Set, chart.Difficulty);
            songSelectScreen.SetFocus(SongSelectFocus.List);
        }

        // Results opened from the profile page go back to it, as it was left.
        private void LeaveResults()
        {
            bool back = returnToProfile && currentScreen == ScreenState.Results;
            ReturnToSongSelect();
            if (back) profileScreen.Reopen();
        }

        private sealed partial class InputHost
        {
            public void ToggleProfile() => game.ToggleProfile();
        }
    }
}
