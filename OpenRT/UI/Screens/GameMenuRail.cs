using System.Numerics;
using OpenRT.Input;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT
{
    // The game's side of song select's menu rail and of the header's More list.
    public partial class Game
    {
        private RailDestination ActiveRailEntry() =>
            MenuRail.ActiveFor(IsProfileOverlayOpen, settingsSidebarOpen, sidebarOpener, settingsSidebarOpen ? settingsSidebar.OpenSection : null);

        private void OpenFromRail(int entry) => MenuRail.Entries[entry].Open(new RailTargets(this));

        // Whether song select, and so its menu rail, is what the window shows.
        private bool IsMenuRailShown =>
            currentScreen == ScreenState.SongSelect && !settingsOpen && !IsRulesetOverlayOpen && skinGallery?.IsOpen != true;

        // A press on the rail beside a panel opens what it points at, unless an open list, a wait for a key or the colour
        // picker takes that press.
        private bool IsRailBesidePanel => !modSelect.IsOpen && (IsProfileOverlayOpen
            || settingsSidebarOpen && !settingsSidebar.HasOpenDropdown && !settingsSidebar.IsCapturingKey && !settingsSidebar.HasColourPicker);

        // The panel is drawn over song select, so a name the rail shows beside it is drawn again on top.
        private void DrawRailNameOverPanel()
        {
            songSelectScreen.DrawRailNameOverPanel(renderer);
            renderer.ResetViewport();
        }

        /// <summary>What the menu rail's entries open.</summary>
        private sealed class RailTargets : IMenuRailTargets
        {
            private readonly Game game;

            public RailTargets(Game game) => this.game = game;

            public void ShowSongSelect()
            {
                game.CloseSongSelectRulesetMenu();
                game.modSelect.Close();
                game.profileOverlay?.Close();
                if (game.settingsSidebarOpen) game.CloseSettingsSidebar();
                game.songSelectScreen.SetFocus(SongSelectFocus.List);
            }

            public void ShowProfile()
            {
                if (!game.IsProfileOverlayOpen) game.OpenProfileOverlay();
            }

            public void ShowSettingsPanel(RailDestination opener, string? section)
            {
                // The entry of the panel that is up changes nothing, so its search and scroll stay.
                if (game.settingsSidebarOpen && game.ActiveRailEntry() == opener) return;
                game.CloseSongSelectRulesetMenu();
                game.OpenSettingsSidebar();
                if (section != null) game.settingsSidebar.SelectSection(section);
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

            public bool PressMenuRail(Vector2 windowPoint)
            {
                int entry = RailEntryAt(windowPoint);
                if (entry < 0) return false;
                game.OpenFromRail(entry);
                return true;
            }

            // The rail shows only over song select.
            private int RailEntryAt(Vector2 windowPoint)
            {
                if (game.currentScreen != ScreenState.SongSelect) return -1;
                var canvas = game.ToCanvas(windowPoint, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight);
                return game.songSelectScreen.HitAt(canvas) is { Hit: { Action: SongSelectHit.RailAction } hit } ? hit.Index : -1;
            }
        }
    }
}
