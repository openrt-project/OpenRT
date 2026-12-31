using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Input;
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
        // Set from opening a play on the profile page until a new play starts or song select is reached: leaving its results,
        // or the replay watched from them, then goes back to the page.
        private bool returnToProfile;

        private void CreateProfile()
        {
            var service = new ProfileSummaryService(playStore, new RatingStoreSkillsetProvider(ratingStore),
                chartLookup: ProfileChartLookup, splitByLayout: () => vsrgSettings.SplitRatings.Value,
                groupOf: keymode => vsrgSettings.Layouts.Chosen(keymode.KeyCount, LibraryLayouts()),
                sourceChartLookup: ProfileSourceChartLookup,
                localProfileId: () => skinManager.PlayerProfileId.Value);
            // The header's rating and an open page read the plays anew.
            vsrgSettings.SplitRatings.ValueChanged += _ => PlaysChanged();
            profileScreen = new ProfileScreen(new ProfileScreenEnvironment
            {
                LoadSummary = service.GetModeSummaryAsync,
                LoadHistory = service.GetHistoryAsync,
                LoadModeTabs = token => Task.Run(() => service.GetModeTabs(LibraryLayouts()), token),
                RatesByLayout = () => vsrgSettings.SplitRatings.Value,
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
        private Func<string, string?, double, ProfileChartInfo?> ProfileChartLookup()
        {
            var lookup = ProfileSourceChartLookup();
            return (hash, name, rate) => lookup(hash, name, "", "", rate);
        }

        private Func<string, string?, string, string, double, ProfileChartInfo?> ProfileSourceChartLookup()
        {
            // ChartsOfPlay for many plays: the library is passed over once.
            var all = LibraryCharts(diff => !string.IsNullOrEmpty(diff.ChartHash) || !string.IsNullOrEmpty(diff.SourceFileSha256)).ToList();
            var byHash = all
                .Where(chart => !string.IsNullOrEmpty(chart.Difficulty.ChartHash))
                .ToLookup(chart => chart.Difficulty.ChartHash, StringComparer.OrdinalIgnoreCase);
            var bySource = all
                .Where(chart => !string.IsNullOrEmpty(chart.Difficulty.SourceFileSha256))
                .ToLookup(chart => (chart.Difficulty.SourceFileSha256, chart.Difficulty.SourceChart ?? ""));
            return (hash, name, sourceFileSha256, sourceChart, rate) =>
            {
                if (!string.IsNullOrEmpty(hash) && NamedFirst(byHash[hash], name).FirstOrDefault() is { } chart)
                {
                    var rating = ratingCache?.RatingAt(chart.Difficulty, rate);
                    double? difficulty = rating is { RrStatus: RatingStatus.Rated, Rr: double value } ? value : null;
                    bool otherSpeed = !RatingCache.Rates.Any(rated => Math.Abs(rated - rate) < ChartRatings.RateTolerance);
                    return new ProfileChartInfo(chart.Set.TitleOf(chart.Difficulty), chart.Difficulty.Name, difficulty, chart.Difficulty.Length.TotalSeconds, otherSpeed, IsEarlierReading: false);
                }
                if (!string.IsNullOrEmpty(sourceFileSha256)
                    && NamedFirst(bySource[(sourceFileSha256, sourceChart ?? "")], name).FirstOrDefault() is { } earlierChart)
                {
                    return new ProfileChartInfo(earlierChart.Set.TitleOf(earlierChart.Difficulty), earlierChart.Difficulty.Name, Difficulty: null, earlierChart.Difficulty.Length.TotalSeconds, OtherSpeed: false, IsEarlierReading: true);
                }
                return null;
            };
        }

        private bool IsProfileOpen => profileScreen?.IsOpen == true;

        private void CloseProfile() => profileScreen?.Close();

        /// <summary>Opens the profile page, from song select or the music screen.</summary>
        private void OpenProfile()
        {
            if (currentScreen != ScreenState.SongSelect || profileScreen == null || profileScreen.IsOpen) return;
            CancelPendingStart();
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
                    MenuClick.Ask();
                    OpenMusic();
                    break;
            }
        }

        // The picture and the name are chosen in the settings, so the page hands over to the panel at those rows.
        private void ShowPictureSettings()
        {
            MenuClick.Ask();
            OpenSettingsSidebar();
            settingsSidebar.SetQuery(Texts.Profile.PictureSearchQuery());
        }

        private void FindChartFromProfile(KeymodeKey keymode)
        {
            MenuClick.Ask();
            CloseProfile();
            // Only a page of its own for each layout names one the player asked for: its charts are played in that one, where
            // it lists any.
            if (vsrgSettings.SplitRatings.Value && keymode.Mode == GameMode.Vsrg
                && LibraryLayouts().Any(own => vsrgSettings.Layouts.Shows(keymode, own)))
                ChooseLayout(keymode);
            if (keymodeTabs.SelectKeymode(keymode)) ApplyActiveKeymodeSwitch();
            else RelistIfDue();
            songSelectScreen.SetFocus(SongSelectFocus.List);
        }

        /// <summary>Shows a saved play's results as song select's score cards do, or starts its replay.</summary>
        private void OpenPlayFromProfile(string replayPath, string chartHash, string? chartName, bool watch)
        {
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
                notificationOverlay.Post(Texts.Common.ProfileScreen(), Texts.Profile.PlayUnreadable(), ToastType.Warning);
                return;
            }
            ChartListItem? chart = ChartsOfPlay(chartHash, chartName).FirstOrDefault()
                ?? ChartsBySourceFile(record.SourceFileSha256, record.SourceChart, chartName).FirstOrDefault();

            if (chart != null)
            {
                MenuClick.Ask();
                // As a click on the chart and then on its score would: the chart is selected first, so that its music is what plays
                // there and on the way back.
                SelectInSongSelect(chart.Set, chart.Difficulty);
                ShowPastPlay(record, chart.Set, chart.Difficulty);
            }
            else if (TryLoadKeptDifficultyForProfilePlay(record, chartName, dataRoot, playStore.ChartNotes) is { } keptDiff)
            {
                MenuClick.Ask();
                var syntheticSet = SyntheticSetForKeptPlay(record, keptDiff);
                ShowPastPlay(record, syntheticSet, keptDiff, isSyntheticChart: true);
            }
            else
            {
                notificationOverlay.Post(Texts.Common.ProfileScreen(), Texts.Profile.ChartMissing(), ToastType.Warning);
                return;
            }
            // The music player plays on through a selection only while the page is open, so the page closes last.
            CloseProfile();
            returnToProfile = true;
            if (watch && playResult?.CanWatchReplay == true) PerformResultsAction(PlayResult.WatchReplayAction);
        }

        internal static BeatmapDifficulty? TryLoadKeptDifficultyForProfilePlay(
            PlayRecord record,
            string? chartName,
            string dataRoot,
            ChartNotesStore chartNotes)
        {
            long? keptFirstTicks = record.FirstTicks;
            double keptOd = record.OverallDifficulty;
            if (keptFirstTicks == null && !string.IsNullOrWhiteSpace(record.ReplayPath))
            {
                try
                {
                    if (TryResolveReplayFile(dataRoot, record.ReplayPath, out _, out string resolvedFullPath, out _))
                    {
                        OrtrReplay replay = OrtrPackage.Read(resolvedFullPath).Replay;
                        if (!string.IsNullOrEmpty(replay.ChartHashHex)
                            && string.Equals(replay.ChartHashHex, record.ChartHash, StringComparison.OrdinalIgnoreCase))
                        {
                            keptFirstTicks = replay.FirstTicks;
                            keptOd = OrtrPackage.OdPlayed(replay, keptOd);
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    Console.WriteLine($"[WARN] ERR_PROFILE_REPLAY_READ_FAILED: {record.ReplayPath}: {ex.Message}");
                }
            }

            if (keptFirstTicks is not long ft)
                return null;

            return chartNotes.LoadDifficulty(
                record.ChartHash,
                firstTicks: ft,
                overallDifficulty: keptOd,
                name: record.ChartName ?? chartName);
        }

        private void PlayChartFromProfile(string chartHash, string? chartName, KeymodeKey keymode)
        {
            ChartListItem? chart = ChartsOfPlay(chartHash, chartName).FirstOrDefault();
            if (chart == null && !string.IsNullOrEmpty(chartHash))
            {
                PlayRecord? sample = playStore.GetBestPlayForChart(chartHash);
                if (sample != null)
                    chart = ChartsBySourceFile(sample.SourceFileSha256, sample.SourceChart, chartName).FirstOrDefault();
            }
            if (chart == null)
            {
                notificationOverlay.Post(Texts.Common.ProfileScreen(), Texts.Profile.ChartMissing(), ToastType.Warning);
                return;
            }
            MenuClick.Ask();
            CloseProfile();
            // The layout of a page of its own, where it lists the chart; else song select goes by the layout in use.
            if (vsrgSettings.SplitRatings.Value && keymode.Mode == GameMode.Vsrg
                && vsrgSettings.Layouts.Shows(keymode, chart.Difficulty.Keymode))
                ChooseLayout(keymode);
            SelectInSongSelect(chart.Set, chart.Difficulty);
            songSelectScreen.SetFocus(SongSelectFocus.List);
        }

        // Leaving results, or a watched replay, that began on the profile page goes back to the page as it was left.
        private void LeavePlay()
        {
            bool back = returnToProfile && (currentScreen == ScreenState.Results || IsWatchingReplay);
            ReturnToSongSelect();
            if (back) profileScreen.Reopen();
        }

        private sealed partial class InputHost
        {
            public void ToggleProfile() => game.ToggleProfile();
        }
    }
}
