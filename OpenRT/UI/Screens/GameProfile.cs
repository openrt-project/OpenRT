using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Beatmaps;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;

namespace OpenRT
{
    // The game's side of the profile page.
    public partial class Game
    {
        private ProfileScreen profileScreen = null!;

        private void CreateProfile()
        {
            var service = new ProfileSummaryService(playStore, new RatingStoreSkillsetProvider(ratingStore), earlierChartHashes: EarlierChartHashes);
            profileScreen = new ProfileScreen(new ProfileScreenEnvironment
            {
                LoadSummary = service.GetModeSummaryAsync,
                LoadModeTabs = token => Task.Run(() => service.GetModeTabs(GetInstalledKeymodesForProfile()), token),
                Identity = GetProfilePlayerIdentity,
                Player = () => PlayerNow(chartList.Items, highlighted?.Set ?? currentBeatmapSet),
                PlayerAction = ProfilePlayerAction,
                RailStyle = () => skinManager.MenuRail.Value,
                OpenRail = OpenFromRail,
                ChangePicture = ShowPictureSettings,
                FindChart = FindChartFromProfile,
                Closed = () => dropSpaceThisTick = true
            })
            {
                Visibility = focusVisibility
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

        private sealed partial class InputHost
        {
            public void ToggleProfile() => game.ToggleProfile();
        }
    }
}
