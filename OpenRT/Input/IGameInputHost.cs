using System.Numerics;
using OpenRT.Audio;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Input
{
    /// <summary>
    /// What the input layers ask of the game: its state to decide which layer is open, and the actions a key or click
    /// triggers. The layers carry no game state of their own, so a fake host is enough to test the routing. Everything
    /// runs on the update thread. Points are in window units.
    /// </summary>
    public interface IGameInputHost
    {
        /// <summary>The screen under every overlay.</summary>
        ScreenState CurrentScreen { get; }

        /// <summary>Maps a window point onto a canvas of the given size letterboxed into the window.</summary>
        Vector2 ToCanvas(Vector2 windowPoint, float canvasWidth, float canvasHeight);

        /// <summary>Modifier keys held for the pointer or wheel event currently being routed.</summary>
        ModifierKeys CurrentModifiers => ModifierKeys.None;

        // ---------------------------------------------------------------- global shortcuts

        /// <summary>Takes a screenshot of the next frame.</summary>
        void RequestScreenshot();

        /// <summary>Switches between the window and fullscreen.</summary>
        void CycleWindowMode();

        /// <summary>The global volume control, which the root shortcuts and the pointer layer on top of the stack drive.</summary>
        VolumeControlState Volume { get; }

        /// <summary>What a pointer at <paramref name="windowPoint"/> is over on the volume control's card, whether or not it is shown.</summary>
        VolumeHit VolumeHitAt(Vector2 windowPoint);

        /// <summary>Opens the skin gallery, or closes it when open; false when this build has no gallery.</summary>
        bool ToggleGallery();

        bool GalleryOpen { get; }

        void CloseGallery();

        /// <summary>A key pressed while the skin gallery is open.</summary>
        void HandleGalleryKey(Key key);

        // ---------------------------------------------------------------- settings

        bool SettingsOpen { get; }

        /// <summary>Whether the skin editor is open over the settings screen.</summary>
        bool SkinEditorOpen { get; }

        /// <summary>The skin editor in use now; the game may replace it, so layers read it for every event.</summary>
        SkinEditorScreen SkinEditor { get; }

        /// <summary>Opens the full settings page over the current screen; a running play is paused first.</summary>
        void OpenSettings();

        void CloseSettings();

        /// <summary>Whether the settings sidebar is open over the song select or a paused play.</summary>
        bool SettingsSidebarOpen { get; }

        /// <summary>Opens the settings sidebar over the song select or a play; a running play is paused first.</summary>
        void OpenSettingsSidebar();

        /// <summary>Closes the settings sidebar, keeping a number being typed in it; the sidebar keeps its section for the next time.</summary>
        void CloseSettingsSidebar();

        // ---------------------------------------------------------------- song select

        /// <summary>Whether the song search holds text.</summary>
        bool HasSearchQuery { get; }

        /// <summary>
        /// Whether the player is actively typing in or focused on the Song Select search box, so plain
        /// <c>-</c> and <c>=</c> enter search text rather than stepping playback speed.
        /// </summary>
        bool IsSearchFocused => HasSearchQuery;

        /// <summary>
        /// Whether an earlier text-producing key press in the same window pump (<paramref name="timestampMs"/>) will
        /// still deliver a search character after the key press currently being routed.
        /// </summary>
        bool HasPendingSearchText(double timestampMs) => false;

        void TypeSearch(char character);

        /// <summary>Deletes the last character of the search, or all of it when <paramref name="wholeQuery"/>.</summary>
        void EraseSearch(bool wholeQuery);

        void ClearSearch();

        void CycleSort();

        void RefreshLibrary();

        void OpenMods();

        /// <summary>Selects the previous (-1) or next (1) chart; <paramref name="repeat"/> says the key is held.</summary>
        void MoveSelection(int direction, bool repeat);

        void ConfirmSelection();

        /// <summary>Moves the focus to the next (1) or previous (-1) visible song select control (Mods, Settings, difficulties, score mode, scores, search, list).</summary>
        void MoveSongSelectFocus(int direction);

        /// <summary>
        /// Activates the focused song select control (Mods, Settings, focused difficulty, score mode toggle, or focused score row);
        /// false when the focus is on the search box or the list, which no button stands for.
        /// </summary>
        bool ActivateSongSelectButton();

        /// <summary>
        /// Left (-1) or Right (1) with the focus on the difficulty buttons moves it over them; false, and the key left alone,
        /// when the focus is elsewhere.
        /// </summary>
        bool MoveSongSelectDifficulty(int direction);

        /// <summary>
        /// The left button went down. A press on a button or the search box acts at once; a press on the list waits for the
        /// release, because it may turn into a drag (see <see cref="MoveSongSelectPointer"/>).
        /// </summary>
        void PressSongSelect(Vector2 windowPoint, double timestampMs);

        /// <summary>The left button went down on Song Select with <paramref name="modifiers"/> held.</summary>
        void PressSongSelect(Vector2 windowPoint, double timestampMs, ModifierKeys modifiers) => PressSongSelect(windowPoint, timestampMs);

        /// <summary>The pointer moved: it hovers the control under it, and drags the list while a press on the list is held.</summary>
        void MoveSongSelectPointer(Vector2 windowPoint, double timestampMs);

        /// <summary>The left button went up: a press on the list that never became a drag clicks the row it landed on, and a drag glides on.</summary>
        void ReleaseSongSelect(Vector2 windowPoint, double timestampMs);

        /// <summary>Scrolls the chart list by <paramref name="notches"/> of the wheel (positive is up) without moving the selection.</summary>
        void ScrollSongList(float notches);

        /// <summary>Scrolls the local scores panel when <paramref name="windowPoint"/> lies over it; false when outside.</summary>
        bool TryScrollSongSelectScores(float notches, Vector2 windowPoint) => false;

        /// <summary>
        /// Steps playback speed when <paramref name="windowPoint"/> lies over the Song Select speed control chip, consuming
        /// the wheel event so neither the song list nor the scores panel scrolls; false when outside the chip.
        /// </summary>
        bool TryStepSongSelectSpeedWheel(float notches, Vector2 windowPoint, ModifierKeys modifiers) => false;

        /// <summary>Steps Song Select playback speed by <paramref name="deltaSteps"/> steps of 0.05x within 0.50x..2.00x.</summary>
        void StepSongSelectSpeed(int deltaSteps) { }

        /// <summary>Resets Song Select playback speed to normal 1.00x.</summary>
        void ResetSongSelectSpeed() { }

        /// <summary>Switches Played | R7 on song select when the score mode toggle has focus; false otherwise.</summary>
        bool MoveSongSelectScoreMode(int direction) => false;

        /// <summary>Moves up (-1) or down (1) within the focused control, the menu rail or the local score rows; false otherwise.</summary>
        bool MoveSongSelectScore(int direction) => false;

        /// <summary>Cycles the active keymode tab forward (1) or backward (-1) on song select; false when fewer than two keymodes exist.</summary>
        bool CycleSongSelectKeymode(int direction) => false;

        /// <summary>Whether the song select quick ruleset switcher menu is currently open.</summary>
        bool IsSongSelectRulesetMenuOpen => false;

        /// <summary>Handles a key press (Up, Down, Enter, Space, Esc) while the song select ruleset menu is open; false when closed.</summary>
        bool HandleSongSelectRulesetMenuKey(Key key) => false;

        /// <summary>Closes the song select quick ruleset switcher menu when open.</summary>
        void CloseSongSelectRulesetMenu() { }

        /// <summary>Takes a key for the list behind the header's More tab (which Down on the focused tabs opens); false otherwise.</summary>
        bool HandleSongSelectModeMenuKey(Key key) => false;

        /// <summary>Whether <paramref name="windowPoint"/> is on a button of song select's menu rail.</summary>
        bool IsOnMenuRail(Vector2 windowPoint) => false;

        /// <summary>The pointer moved while a panel lies beside the menu rail, which marks and names the button under it.</summary>
        void MoveMenuRailPointer(Vector2 windowPoint, double timestampMs) { }

        /// <summary>
        /// The pointer moved while the settings panel is up: song select marks its rail and header under it, and a held seek bar
        /// follows. A press still held on the song list does not scroll it.
        /// </summary>
        void MovePointerBesidePanel(Vector2 windowPoint, double timestampMs) { }

        /// <summary>
        /// A press on the menu rail button at <paramref name="windowPoint"/>, from over a panel: it opens what the button leads
        /// to, or only closes a list of the header that is open. False when no button is there.
        /// </summary>
        bool PressMenuRail(Vector2 windowPoint) => false;

        /// <summary>Whether a list opened from song select's header (rulesets, or the modes without a tab) is up.</summary>
        bool IsSongSelectHeaderPopupOpen => false;

        /// <summary>
        /// Whether a press at <paramref name="windowPoint"/> is song select's header's to take from under the settings panel:
        /// it lies on the header, or a list the header opened is up.
        /// </summary>
        bool IsForSongSelectHeader(Vector2 windowPoint) => false;

        /// <summary>
        /// A press on song select's header, or while one of its lists is up, from over the settings panel: it does what the
        /// header's control does, picks from the list, or closes it. False when the press is not the header's.
        /// </summary>
        bool PressSongSelectHeader(Vector2 windowPoint, double timestampMs) => false;

        /// <summary>A press on Song Select's header with <paramref name="modifiers"/> held, from over the settings panel.</summary>
        bool PressSongSelectHeader(Vector2 windowPoint, double timestampMs, ModifierKeys modifiers) => PressSongSelectHeader(windowPoint, timestampMs);

        /// <summary>Moves across top-bar keymode tabs, adjusts focused speed, or cycles the quick ruleset switcher with Left (-1) or Right (1); false otherwise.</summary>
        bool MoveSongSelectTopControl(int direction) => false;

        /// <summary>Moves across top-bar controls with <paramref name="modifiers"/> held; defaults to <see cref="MoveSongSelectTopControl(int)"/>.</summary>
        bool MoveSongSelectTopControl(int direction, ModifierKeys modifiers) => MoveSongSelectTopControl(direction);

        /// <summary>Adjusts the selected difficulty's local audio offset when focused on the Song Select offset stepper (Left/Right); false otherwise.</summary>
        bool AdjustFocusedSongSelectOffset(int deltaMs) => false;

        /// <summary>Adjusts the selected difficulty's local audio offset when the wheel turns over the Song Select offset tile; false otherwise.</summary>
        bool TryScrollSongSelectOffset(float notches, Vector2 windowPoint) => false;

        /// <summary>Opens or closes the profile page.</summary>
        void ToggleProfile() { }

        /// <summary>Opens the music screen over Song Select.</summary>
        void OpenMusic() { }

        // ---------------------------------------------------------------- results

        void ReturnToSongSelect();

        /// <summary>Moves the focus to the next (1) or previous (-1) button or mode segment of the results screen.</summary>
        void MoveResultsFocus(int direction);

        /// <summary>Presses the focused button or mode segment of the results screen.</summary>
        void ActivateResultsFocus();

        /// <summary>Switches Played | R7 on the results screen when an R7 result is available; false otherwise.</summary>
        bool MoveResultsScoreMode(int direction) => false;

        /// <summary>Cycles the temporary live replay rescore ruleset forward (1) or backward (-1) on the results screen; false when unavailable.</summary>
        bool CycleResultsRuleset(int direction) => false;

        /// <summary>The pointer moved over the results screen.</summary>
        void MoveResultsPointer(Vector2 windowPoint);

        void RetryPlay();

        void ClickResults(Vector2 windowPoint);

        // ---------------------------------------------------------------- gameplay

        /// <summary>Whether the play is run by the autoplay, which takes no key presses.</summary>
        bool IsAutoplay { get; }

        /// <summary>Jumps over the intro when that is on offer; false when there is nothing to skip.</summary>
        bool TrySkipIntro();

        /// <summary>
        /// Adjusts gameplay scroll speed (Mania) or approach time (RhythmTyper) in <paramref name="direction"/>
        /// (<c>-1</c> slower, <c>+1</c> faster), using a finer step when <paramref name="fine"/> is true.
        /// Allowed during live play, replays, and autoplay while unpaused.
        /// </summary>
        bool TryAdjustGameplayScrollSpeed(int direction, bool fine) => false;

        /// <summary>
        /// Adjusts the active difficulty's local audio offset by <paramref name="deltaMs"/> while in gameplay before the
        /// first note (excluding replays and synthetic charts). Returns false when inactive so the key passes through.
        /// </summary>
        bool TryAdjustGameplayBeatmapOffset(int deltaMs) => false;

        /// <summary>
        /// Key-aware overload of <see cref="TryAdjustGameplayBeatmapOffset(int)"/> so post-cutoff feedback is skipped
        /// when <paramref name="key"/> is bound to an active Mania lane.
        /// </summary>
        bool TryAdjustGameplayBeatmapOffset(int deltaMs, Key key) => TryAdjustGameplayBeatmapOffset(deltaMs);

        /// <summary>
        /// Resets the active difficulty's local audio offset to 0 ms while in gameplay before the first note
        /// (excluding replays and synthetic charts). Returns false when inactive.
        /// </summary>
        bool TryResetGameplayBeatmapOffset() => false;

        bool IsOverSkipButton(Vector2 windowPoint);

        /// <summary>The key that opens and closes the free typing box during a play, or null when none is set.</summary>
        Key? FreeTypingKey { get; }

        /// <summary>Whether the free typing box is open: it takes every character, so no key does anything else with its character.</summary>
        bool IsFreeTypingOpen { get; }

        /// <summary>
        /// The free typing key went down during a play: the unscored box opens, or closes and loses its text. Returns false, and
        /// changes nothing, when it may not open now (a typing section is open or just ended, or the play is autoplay), so the
        /// key is then an ordinary one.
        /// </summary>
        bool ToggleFreeTyping(in TimestampedKeyEvent e);

        /// <summary>
        /// A character the keyboard layout produced during a play, with its moment and auto-repeat flag known to the host. Only
        /// an open typing section or the open free typing box takes it; a character typed from a held key, or by the press of the
        /// free typing key, is dropped.
        /// </summary>
        void PlayfieldText(char character);

        /// <summary>
        /// A binding took the key press <paramref name="e"/> (the free typing key, or the key a settings row bound): the character it
        /// types, if any, is not text for the search or the box that would otherwise get it.
        /// </summary>
        void DropTextOfKey(in TimestampedKeyEvent e);

        void PlayfieldKeyDown(in TimestampedKeyEvent e);

        void PlayfieldKeyUp(in TimestampedKeyEvent e);

        /// <summary>
        /// Esc or the ` key went down during a play. The action happens only once the key has been held for the hold time
        /// (see <see cref="HoldToAct"/>); <paramref name="repeat"/> marks an auto-repeat, which never extends a hold.
        /// </summary>
        void HoldKeyDown(HoldAction action, bool repeat, double timestampMs);

        /// <summary>Esc or the ` key came up; a hold that has not filled drains away.</summary>
        void HoldKeyUp(HoldAction action, double timestampMs);

        /// <summary>Whether the play is paused: the pause menu is open over it and the clock and music stand still.</summary>
        bool IsPaused { get; }

        /// <summary>The pause menu in use now: its focus and pointer.</summary>
        PauseMenu PauseMenu { get; }

        /// <summary>Closes the pause menu and lets the play carry on from the moment it stopped.</summary>
        void ResumePlay();

        /// <summary>Adjusts the current difficulty's local audio offset by <paramref name="deltaMs"/> from the pause menu.</summary>
        void AdjustPauseBeatmapOffset(int deltaMs) { }

        /// <summary>Resets the current difficulty's local audio offset to 0 ms from the pause menu.</summary>
        void ResetPauseBeatmapOffset() { }
    }
}
