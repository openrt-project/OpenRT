namespace OpenRT
{
    public static partial class Texts
    {
        /// <summary>Toasts, dialogs and errors that belong to no single screen (Resources/Texts/en/messages.ftl).</summary>
        public static partial class Messages
        {
            // ---------------------------------------------------------------- starting the game

            /// <summary>
            /// Where: title of the system's own message box, shown when the game ends during start
            /// Means: the game is not able to run
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string StartFailedTitle();

            /// <summary>
            /// Where: body of the message box under messages-start-failed-title
            /// Means: the game's database did not open; another running copy of the game or a full disk can cause this; no data was lost
            /// Room: free, the system wraps it
            /// </summary>
            public static partial string DatabaseUnreadable();

            /// <summary>
            /// Where: body of the message box under messages-start-failed-title
            /// Means: the data was written by a later release of the game than the one starting; the player needs that release; no data was lost
            /// Room: free, the system wraps it
            /// </summary>
            public static partial string DatabaseNewer();

            /// <summary>
            /// Where: title of the system's own message box, shown at every start that finds scores of an earlier version, until the new database is made
            /// Means: scores begin anew; messages-scores-start-again explains it
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string ScoresStartAgainTitle();

            /// <summary>
            /// Where: body of the message box under messages-scores-start-again-title
            /// Means: scores, replays, likes and listen counts of earlier versions do not count any more, and neither do the music player's queue, shuffle, repeat and speed; songs, skins, rulesets, keys, the avatar and all other settings stay; the old files were not touched and lie in the folder named at the end, where an earlier version still opens them
            /// Room: several lines, broken here at up to 90 letters, because the system does not wrap them everywhere
            /// </summary>
            /// <param name="folder">the full path of the folder with the player's files</param>
            public static partial string ScoresStartAgain(string folder);

            /// <summary>
            /// Where: title of the system's own message box, shown when the player opens the game a second time and the first one does not react
            /// Means: the game is running already
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string AlreadyOpenTitle();

            /// <summary>
            /// Where: body of the message box under messages-already-open-title
            /// Means: the running game did not come to the front and did not end; the player has to close it before the game can be opened again
            /// Room: free, the system wraps it
            /// </summary>
            public static partial string AlreadyOpen();

            /// <summary>
            /// Where: title of a warning toast about the player's settings, at the start or while playing
            /// Means: what the toast is about
            /// Room: about 45 letters, one line
            /// </summary>
            public static partial string SettingsNoticeTitle();

            /// <summary>
            /// Where: body under messages-settings-notice-title, once, right after the start
            /// Means: the saved settings could not be opened, mostly because another program held them, so this run uses the default ones; the saved ones are untouched, and the next start tries to open them again; what the player changes until then is not saved
            /// Room: wraps, about 45 letters a line, up to six lines
            /// </summary>
            public static partial string SettingsUnreadable();

            /// <summary>
            /// Where: body under messages-settings-notice-title, while the game runs
            /// Means: the last changes could not be stored anywhere, most often because the disk is full; the game tries again by itself, but leaving it now would lose them
            /// Room: wraps, about 45 letters a line, up to six lines
            /// </summary>
            public static partial string SettingsUnsaved();

            // ---------------------------------------------------------------- window and song library

            /// <summary>
            /// Where: title of a toast after the player switched how the window is shown
            /// Means: what the toast is about
            /// Room: about 45 letters, one line
            /// </summary>
            public static partial string WindowModeTitle();

            /// <summary>
            /// Where: body under messages-window-mode-title
            /// Means: the window now covers the whole screen, or is an ordinary window again
            /// Room: about 45 letters a line
            /// </summary>
            /// <param name="mode">fullscreen or windowed</param>
            public static partial string WindowModeChanged(string mode);

            /// <summary>
            /// Where: title of the toast shown once the songs are read after the start
            /// Means: what the toast is about: the player's collection of songs
            /// Room: about 45 letters, one line
            /// </summary>
            public static partial string LibraryTitle();

            /// <summary>
            /// Where: title of the toast after the player asked for the folders to be read again (F5 or a button)
            /// Means: the reading is done
            /// Room: about 45 letters, one line
            /// </summary>
            public static partial string LibraryReloadedTitle();

            /// <summary>
            /// Where: body under messages-library-title and messages-library-reloaded-title
            /// Means: how many songs the collection holds (each with its difficulties) and how many charts they hold together
            /// Room: about 45 letters a line
            /// </summary>
            /// <param name="sets">such as 120</param>
            /// <param name="levels">such as 480</param>
            public static partial string LibrarySize(int sets, int levels);

            /// <summary>
            /// Where: title of the toast after F12 saved a picture of the screen; the body is only the file name
            /// Means: a picture of the screen was saved
            /// Room: about 45 letters, one line
            /// </summary>
            public static partial string ScreenshotSaved();

            // ---------------------------------------------------------------- new version

            /// <summary>
            /// Where: title of the notice in the bottom right corner of the menus when a newer version of the game is out
            /// Means: what the notice is about
            /// Room: about 45 letters, one line
            /// </summary>
            public static partial string NewVersionTitle();

            /// <summary>
            /// Where: body under messages-new-version-title
            /// Means: a version newer than the running one can be downloaded; nothing has been downloaded or changed
            /// Room: about 45 letters, one line
            /// </summary>
            /// <param name="version">such as 0.1.0-alpha.2</param>
            public static partial string NewVersionAvailable(string version);

            /// <summary>
            /// Where: the first button of the notice under messages-new-version-title, with the key Ctrl+U beside it
            /// Means: opens the page of that release, with its downloads, in the web browser
            /// Room: about 14 letters, one line
            /// </summary>
            public static partial string NewVersionOpenPage();

            /// <summary>
            /// Where: the second button of the notice under messages-new-version-title, with the key Ctrl+D beside it
            /// Means: puts the notice away for this version; a later version shows one again
            /// Room: about 12 letters, one line
            /// </summary>
            public static partial string NewVersionDismiss();

            // ---------------------------------------------------------------- playing a chart

            /// <summary>
            /// Where: title of a warning toast when a chart could not be started, from Song Select, the results screen or elsewhere
            /// Means: the notice is about the song the player tried to start
            /// Room: about 45 letters, one line
            /// </summary>
            public static partial string SongNoticeTitle();

            /// <summary>
            /// Where: body under messages-song-notice-title
            /// Means: the chart's notes cannot be read, so nothing starts; the file may have been moved, damaged or deleted
            /// Room: wraps, about 45 letters a line
            /// </summary>
            public static partial string SongUnreadable();

            /// <summary>
            /// Where: title of a warning toast, at the start of the game or when headphones or speakers go away in the menus
            /// Means: the game cannot be heard
            /// Room: about 45 letters, one line
            /// </summary>
            public static partial string SoundNoticeTitle();

            /// <summary>
            /// Where: body under messages-sound-notice-title
            /// Means: the computer has no headphones or speakers at the moment; the sound begins by itself once there are some
            /// Room: wraps, about 45 letters a line
            /// </summary>
            public static partial string SoundOutputMissing();

            // ---------------------------------------------------------------- Music screen

            /// <summary>
            /// Where: warning toast under common-music-screen, after the heart button of the Music screen or the header player
            /// Means: marking a song with the heart was not stored, so the heart is empty again; pressing it again tries again. messages-unfavourite-unsaved is the one for taking the heart off
            /// Room: wraps, about 45 letters a line
            /// </summary>
            public static partial string FavouriteUnsaved();

            /// <summary>
            /// Where: warning toast under common-music-screen, after the heart button of the Music screen or the header player
            /// Means: taking the heart off a song was not stored, so the heart is set again; pressing it again tries again
            /// Room: wraps, about 45 letters a line
            /// </summary>
            public static partial string UnfavouriteUnsaved();

            // ---------------------------------------------------------------- colour changes

            /// <summary>
            /// Where: title of a toast with the button common-take-back-change, after a colour was changed in settings or the skin editor
            /// Means: a colour is now different
            /// Room: about 30 letters, one line
            /// </summary>
            public static partial string ColourChanged();

            /// <summary>
            /// Where: body under messages-colour-changed; the button beside it is common-take-back-change and the key Ctrl+Z does the same
            /// Means: which colour changed, from what to what; the key Ctrl+Z takes it back
            /// Room: about 50 letters, one line
            /// </summary>
            /// <param name="setting">the name of the colour's row, sometimes followed by a note fraction</param>
            /// <param name="old">such as #FF0000</param>
            /// <param name="new">such as #00FF00</param>
            public static partial string ColourChangeDetail(string setting, string old, string @new);
        }
    }
}
