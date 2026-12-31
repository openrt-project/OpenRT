using System;
using System.Numerics;
using OpenRT.Input;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT
{
    // The game's side of song select's menu rail, of the header's lists of modes, and of the settings panel and page beside them.
    public partial class Game
    {
        private Action? drawSettingsPanel;

        private RailDestination ActiveRailEntry() => IsGetMapsOpen ? RailDestination.GetMaps
            : musicScreen?.IsOpen == true
            ? RailDestination.Music
            : MenuRail.ActiveFor(IsProfileOpen, settingsSidebarOpen || settingsOpen, sidebarOpener,
                settingsOpen ? settingsScreen.ShownSectionId : settingsSidebarOpen ? settingsSidebar.OpenSectionId : null);

        private void OpenFromRail(int entry)
        {
            var target = MenuRail.Entries[entry].Destination;
            // The entry of the screen that is up leads nowhere, except that an entry of the settings closes them again.
            bool isUp = target is RailDestination.Play or RailDestination.Music or RailDestination.GetMaps or RailDestination.Profile
                && target == ActiveRailEntry();
            MenuClick.AskIf(!isUp);
            MenuRail.Entries[entry].Open(new RailTargets(this));
        }

        // Whether the menu rail is on screen: beside song select, and beside the settings page opened from there.
        private bool IsMenuRailShown =>
            currentScreen == ScreenState.SongSelect && !IsRulesetOverlayOpen && skinGallery?.IsOpen != true
            && (!settingsOpen || (settingsScreen.BesideSongSelect && !skinEditorOpen));

        // A press on the rail beside a panel, and on the header beside the settings panel, does what it points at, unless an
        // open list, a wait for a key or the colour picker takes that press.
        private bool IsRailBesidePanel => !modSelect.IsOpen
            && settingsSidebarOpen && !settingsSidebar.HasOpenDropdown && !settingsSidebar.IsCapturingKey && !settingsSidebar.HasColourPicker;

        /// <summary>The settings panel, drawn by song select between its rail and the header's lists (draw thread).</summary>
        private void DrawSettingsPanel()
        {
            if (skinGallery is not { } gallery) return;
            var images = gallery.Images(renderer);
            settingsSidebar.Draw(renderer, gallery.Theme(), images, songSelectScreen.ThemeChart(currentBeatmapSet, currentDifficulty, images));
        }

        /// <summary>The full page's button back to the panel: the panel opens on the page's section and search.</summary>
        private void OpenSettingsPanelFromPage(string query, bool bySpace)
        {
            var opener = sidebarOpener;
            settingsScreen.CommitNumberEdit();
            var place = settingsScreen.Place;
            CloseSettings();
            OpenSettingsSidebar();
            sidebarOpener = opener;
            // The mode filter, the section or the search, the chosen row and the scroll position come along.
            settingsSidebar.Resume(place with { Query = query });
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
                game.CloseProfile();
                if (game.settingsSidebarOpen) game.CloseSettingsSidebar();
                if (game.settingsOpen) game.CloseSettings();
                game.songSelectScreen.SetFocus(SongSelectFocus.List);
            }

            public void ShowMusic() => game.OpenMusic();

            public void ShowGetMaps() => game.OpenGetMaps();

            public void ShowProfile()
            {
                game.OpenProfile();
            }

            public void ShowSettingsPanel(RailDestination opener, SettingsSectionId? section)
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
                    if (section is { } shown) game.settingsScreen.SelectSection(shown);
                }
                else
                {
                    game.OpenSettingsSidebar();
                    if (section is { } opened) game.settingsSidebar.SelectSection(opened);
                }
                game.sidebarOpener = opener;
            }

            public void ShowRulesets() => game.OpenRulesetManager();
        }

        private sealed partial class InputHost
        {
            public bool HandleSongSelectModeMenuKey(Key key)
            {
                if (!game.songSelectScreen.HandleModeMenuKey(key, out var pick)) return false;
                if (pick is { } chosen)
                {
                    // The list opens from the focused tabs, which keep the focus; opened by the mouse it leaves the focus
                    // wherever it was, and Enter must then play the new mode's chart.
                    if (chosen.Action == SongSelectHit.ModeChoiceAction && game.songSelectScreen.FocusedStop != SongSelectFocus.Tabs)
                        game.songSelectScreen.SetFocus(SongSelectFocus.List);
                    game.ChooseMode(chosen);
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
                // A press beside an open list of the header only closes it, on the rail too.
                if (IsSongSelectHeaderPopupOpen)
                {
                    MenuClick.Ask();
                    game.CloseSongSelectRulesetMenu();
                    game.songSelectScreen.CloseModeMenu();
                    return true;
                }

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

            public bool PressSongSelectHeader(Vector2 windowPoint, double timestampMs) =>
                PressSongSelectHeader(windowPoint, timestampMs, ModifierKeys.None);

            public bool PressSongSelectHeader(Vector2 windowPoint, double timestampMs, ModifierKeys modifiers)
            {
                if (!IsForSongSelectHeader(windowPoint)) return false;
                var canvas = game.ToCanvas(windowPoint, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight);
                bool onList = game.songSelectScreen.HitAt(canvas) is { } hit
                    && (SongSelectHit.IsModeRow(hit.Hit.Action) || hit.Hit.Action is SongSelectHit.ModeMenuAreaAction or SongSelectHit.RulesetChoiceAction
                        || SongSelectHit.IsScoringPopoverAction(hit.Hit.Action));
                if (onList || canvas.Y < PreviewScreens.PersistentHeaderHeight)
                {
                    PressSongSelect(windowPoint, timestampMs, modifiers);
                    return true;
                }
                // A press beside an open list only closes it.
                MenuClick.Ask();
                game.CloseSongSelectRulesetMenu();
                game.songSelectScreen.CloseModeMenu();
                return true;
            }
        }
    }
}
