using System;
using System.Numerics;
using OpenRT.Input;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT
{
    // The game's side of song select's menu rail, of the header's More list, and of the settings panel and page beside them.
    public partial class Game
    {
        private Action? drawSettingsPanel;

        private RailDestination ActiveRailEntry() => musicScreen?.IsOpen == true
            ? RailDestination.Music
            : MenuRail.ActiveFor(IsProfileOverlayOpen, settingsSidebarOpen || settingsOpen, sidebarOpener,
                settingsOpen ? settingsScreen.ShownSection : settingsSidebarOpen ? settingsSidebar.OpenSection : null);

        private void OpenFromRail(int entry) => MenuRail.Entries[entry].Open(new RailTargets(this));

        // Whether the menu rail is on screen: beside song select, and beside the settings page opened from there.
        private bool IsMenuRailShown =>
            currentScreen == ScreenState.SongSelect && !IsRulesetOverlayOpen && skinGallery?.IsOpen != true
            && (!settingsOpen || (settingsScreen.BesideSongSelect && !skinEditorOpen));

        // A press on the rail beside a panel, and on the header beside the settings panel, does what it points at, unless an
        // open list, a wait for a key or the colour picker takes that press.
        private bool IsRailBesidePanel => !modSelect.IsOpen && (IsProfileOverlayOpen
            || settingsSidebarOpen && !settingsSidebar.HasOpenDropdown && !settingsSidebar.IsCapturingKey && !settingsSidebar.HasColourPicker);

        // The profile is drawn over song select, so a name the rail shows beside it is drawn again on top. The settings panel
        // draws that name itself.
        private void DrawRailNameOverPanel()
        {
            songSelectScreen.DrawRailNameOverPanel(renderer);
            renderer.ResetViewport();
        }

        /// <summary>The settings panel, drawn by song select between its rail and the header's lists (draw thread).</summary>
        private void DrawSettingsPanel()
        {
            if (skinGallery is not { } gallery) return;
            var images = gallery.Images(renderer);
            settingsSidebar.Draw(renderer, gallery.Theme(), images, songSelectScreen.ThemeChart(currentBeatmapSet, currentDifficulty, images));
        }

        /// <summary>The full page's button back to the panel: the panel opens on the page's section and search.</summary>
        private void OpenSettingsPanelFromPage(string section, string query, bool bySpace)
        {
            var mode = settingsScreen.ModeFilter;
            var keymode = settingsScreen.SelectedKeymode;
            var opener = sidebarOpener;
            settingsScreen.CommitNumberEdit();
            CloseSettings();
            OpenSettingsSidebar();
            sidebarOpener = opener;
            settingsSidebar.SetModeFilter(mode);
            settingsSidebar.SelectKeymode(keymode);
            settingsSidebar.SelectSection(section);
            if (query.Length > 0) settingsSidebar.SetQuery(query);
            // The space the key types next goes to the panel, which is now the top layer; it must not extend the query.
            if (bySpace) settingsSidebar.IgnoreNextSpace();
        }

        /// <summary>What the menu rail's entries open.</summary>
        private sealed class RailTargets : IMenuRailTargets
        {
            private readonly Game game;

            public RailTargets(Game game) => this.game = game;

            public void ShowSongSelect()
            {
                game.CloseMusic();
                game.CloseSongSelectRulesetMenu();
                game.modSelect.Close();
                game.profileOverlay?.Close();
                if (game.settingsSidebarOpen) game.CloseSettingsSidebar();
                if (game.settingsOpen) game.CloseSettings();
                game.songSelectScreen.SetFocus(SongSelectFocus.List);
            }

            public void ShowMusic() => game.OpenMusic();

            public void ShowProfile()
            {
                if (!game.IsProfileOverlayOpen) game.OpenProfileOverlay();
            }

            public void ShowSettingsPanel(RailDestination opener, string? section)
            {
                // The highlighted entry's second press closes what it opened, the panel or the full page.
                if ((game.settingsSidebarOpen || game.settingsOpen) && game.ActiveRailEntry() == opener)
                {
                    if (game.settingsOpen) game.CloseSettings();
                    else game.CloseSettingsSidebar();
                    return;
                }
                game.CloseSongSelectRulesetMenu();
                // Beside the full page the rail keeps the page, and only changes its section.
                if (game.settingsOpen)
                {
                    if (section != null) game.settingsScreen.SelectSection(section);
                }
                else
                {
                    game.OpenSettingsSidebar();
                    if (section != null) game.settingsSidebar.SelectSection(section);
                }
                game.sidebarOpener = opener;
            }

            public void ShowRulesets() => game.OpenRulesetManager();
        }

        private sealed partial class InputHost
        {
            public bool HandleSongSelectModeMenuKey(Key key)
            {
                if (!game.songSelectScreen.HandleModeMenuKey(key, out int chosen)) return false;
                if (chosen >= 0)
                {
                    // The list opens from the focused tabs, which keep the focus; opened by the mouse it leaves the focus
                    // wherever it was, and Enter must then play the new mode's chart.
                    if (game.songSelectScreen.FocusedStop != SongSelectFocus.Tabs) game.songSelectScreen.SetFocus(SongSelectFocus.List);
                    game.SelectKeymodeTab(chosen);
                }
                return true;
            }

            public bool IsOnMenuRail(Vector2 windowPoint) => RailEntryAt(windowPoint) >= 0;

            // Song select holds the pointer for the rail; under an overlay it shows it nowhere else.
            public void MoveMenuRailPointer(Vector2 windowPoint, double timestampMs) =>
                game.songSelectScreen.Hover(game.ToCanvas(windowPoint, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight));

            public void MovePointerBesidePanel(Vector2 windowPoint, double timestampMs) =>
                game.songSelectScreen.HoverBesidePanel(game.ToCanvas(windowPoint, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight));

            public bool PressMenuRail(Vector2 windowPoint)
            {
                int entry = RailEntryAt(windowPoint);
                if (entry < 0) return false;
                // As a press beside it does, one on the rail ends a list the header opened.
                game.CloseSongSelectRulesetMenu();
                game.songSelectScreen.CloseModeMenu();
                game.OpenFromRail(entry);
                return true;
            }

            // The rail shows only over song select, and beside the panel and the page it lies where the layout puts it.
            private int RailEntryAt(Vector2 windowPoint)
            {
                if (game.currentScreen != ScreenState.SongSelect) return -1;
                var canvas = game.ToCanvas(windowPoint, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight);
                return MenuRail.IndexAt(canvas, game.skinManager.MenuRail.Value, SongSelectScreen.CanvasHeight);
            }

            public bool IsSongSelectHeaderPopupOpen => game.rulesetMenuOpen || game.songSelectScreen.IsModeMenuOpen;

            public bool IsForSongSelectHeader(Vector2 windowPoint)
            {
                if (game.currentScreen != ScreenState.SongSelect) return false;
                if (IsSongSelectHeaderPopupOpen) return true;
                var canvas = game.ToCanvas(windowPoint, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight);
                return canvas.Y >= 0f && canvas.Y < PreviewScreens.PersistentHeaderHeight && canvas.X >= MenuRail.Width && canvas.X < SongSelectScreen.CanvasWidth;
            }

            public bool PressSongSelectHeader(Vector2 windowPoint, double timestampMs)
            {
                if (!IsForSongSelectHeader(windowPoint)) return false;
                var canvas = game.ToCanvas(windowPoint, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight);
                bool onList = game.songSelectScreen.HitAt(canvas) is { } hit
                    && (hit.Hit.Action is SongSelectHit.ModeChoiceAction or SongSelectHit.ModeMenuAreaAction or SongSelectHit.RulesetChoiceAction
                        || SongSelectHit.IsScoringPopoverAction(hit.Hit.Action));
                if (onList || canvas.Y < PreviewScreens.PersistentHeaderHeight)
                {
                    PressSongSelect(windowPoint, timestampMs);
                    return true;
                }
                // A press beside an open list only closes it.
                game.CloseSongSelectRulesetMenu();
                game.songSelectScreen.CloseModeMenu();
                return true;
            }
        }
    }
}
