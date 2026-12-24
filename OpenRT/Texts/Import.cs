namespace OpenRT
{
    public static partial class Texts
    {
        /// <summary>Import and everything said while files are added (Resources/Texts/en/import.ftl).</summary>
        public static partial class Import
        {
            // ---------------------------------------------------------------- a settings file from Rhythm Typer

            /// <summary>
            /// Where: title bar of the system's file window opened by settings-choose-settings-file
            /// Means: what the window is asking for
            /// Room: about 50 letters, one line
            /// </summary>
            public static partial string SettingsWindowTitle();

            /// <summary>
            /// Where: the file type list of that system file window
            /// Means: names the kind of file shown (.json)
            /// Room: about 30 letters, one line
            /// </summary>
            public static partial string SettingsFileKind();

            // ---------------------------------------------------------------- skins

            /// <summary>
            /// Where: title bar of the system's file window for picking a skin, from settings-add-skin-file and from the skin editor
            /// Means: what the window is asking for
            /// Room: about 50 letters, one line
            /// </summary>
            public static partial string SkinWindowTitle();

            /// <summary>
            /// Where: the file type list of the system's file window for picking a skin, from the settings row or the skin editor
            /// Means: names the kind of file shown (.rts, .orts, .zip)
            /// Room: about 30 letters, one line
            /// </summary>
            public static partial string SkinFileKind();

            /// <summary>
            /// Where: toast under import-notice-title, when the skin button is pressed on a system without a file window
            /// Means: the player has to drag the skin onto the game window instead
            /// Room: wraps, about 45 letters a line
            /// </summary>
            public static partial string SkinDragInstruction();

            /// <summary>
            /// Where: toast after a skin file was brought in from the file window or in the skin editor
            /// Means: the skin is now installed
            /// Room: wraps, about 45 letters a line
            /// </summary>
            /// <param name="file">such as my-skin.zip</param>
            public static partial string SkinAdded(string file);

            /// <summary>
            /// Where: toast under import-failure-title after a skin was picked in the file window
            /// Means: the file could not be read as a skin; the player needs another file
            /// Room: wraps, about 45 letters a line
            /// </summary>
            /// <param name="file">such as my-skin.zip</param>
            public static partial string SkinUnusable(string file);

            // ---------------------------------------------------------------- files that skins are made of

            /// <summary>
            /// Where: title bar of the system's file window opened by skins-choose-file
            /// Means: which part of the skin the picked file is for
            /// Room: about 50 letters, one line
            /// </summary>
            /// <param name="element">the name of the skin editor row</param>
            public static partial string ElementWindowTitle(string element);

            /// <summary>
            /// Where: the file type list of that window when a picture is wanted
            /// Means: names the kind of file shown
            /// Room: about 30 letters, one line
            /// </summary>
            public static partial string PictureTypeFilter();

            /// <summary>
            /// Where: the file type list of that window when a sound is wanted
            /// Means: names the kind of file shown
            /// Room: about 30 letters, one line
            /// </summary>
            public static partial string SoundTypeFilter();

            // ---------------------------------------------------------------- the player's picture

            /// <summary>
            /// Where: title bar of the system's file window for the player's picture, opened by settings-choose-picture-file
            /// Means: what the window is asking for
            /// Room: about 50 letters, one line
            /// </summary>
            public static partial string PictureWindowTitle();

            /// <summary>
            /// Where: the file type list of that window
            /// Means: names the kind of file shown
            /// Room: about 30 letters, one line
            /// </summary>
            public static partial string PictureWindowFilter();

            /// <summary>
            /// Where: toast under settings-profile-picture
            /// Means: the named picture is now the player's picture
            /// Room: wraps, about 45 letters a line
            /// </summary>
            /// <param name="file">such as me.png</param>
            public static partial string PictureChosen(string file);

            /// <summary>
            /// Where: toast under import-failure-title
            /// Means: the picked file could not be read as a picture; only the three named formats work
            /// Room: wraps, about 45 letters a line
            /// </summary>
            /// <param name="file">such as me.gif</param>
            public static partial string PictureUnreadable(string file);

            // ---------------------------------------------------------------- folders of songs

            /// <summary>
            /// Where: title bar of the system's folder window opened by settings-add-song-folder or song-select-add-folder
            /// Means: what the window is asking for
            /// Room: about 50 letters, one line
            /// </summary>
            public static partial string FolderWindowTitle();

            /// <summary>
            /// Where: toast under settings-group-song-folders
            /// Means: the folder is now connected and its songs are read
            /// Room: wraps, about 45 letters a line
            /// </summary>
            /// <param name="folder">the last part of the folder's path, such as Songs</param>
            public static partial string SongFolderAdded(string folder);

            /// <summary>
            /// Where: toast under settings-group-song-folders
            /// Means: the folder is no longer connected; its files are untouched
            /// Room: wraps, about 45 letters a line
            /// </summary>
            /// <param name="folder">the last part of the folder's path, such as Songs</param>
            public static partial string SongFolderRemoved(string folder);

            /// <summary>
            /// Where: warning toast under settings-group-song-folders
            /// Means: the picked folder does not exist
            /// Room: wraps, about 45 letters a line
            /// </summary>
            public static partial string SongFolderMissing();

            /// <summary>
            /// Where: toast under settings-group-song-folders
            /// Means: the picked folder was connected earlier, so nothing changes
            /// Room: wraps, about 45 letters a line
            /// </summary>
            public static partial string SongFolderDuplicate();

            /// <summary>
            /// Where: warning toast under settings-group-song-folders
            /// Means: the system's folder window did not open
            /// Room: wraps, about 45 letters a line
            /// </summary>
            public static partial string FolderWindowFailed();

            /// <summary>
            /// Where: warning toast under import-notice-title or settings-profile-picture, from settings, the skin editor or the rulesets screen
            /// Means: the system's file window did not open
            /// Room: wraps, about 45 letters a line
            /// </summary>
            public static partial string FileWindowFailed();

            // ---------------------------------------------------------------- rulesets

            /// <summary>
            /// Where: title bar of the system's file window opened by rulesets-add-file
            /// Means: what the window is asking for
            /// Room: about 50 letters, one line
            /// </summary>
            public static partial string RulesetWindowTitle();

            /// <summary>
            /// Where: the file type list of that window
            /// Means: names the kind of file shown
            /// Room: about 30 letters, one line
            /// </summary>
            public static partial string RulesetFileKind();

            // ---------------------------------------------------------------- results of dragging files onto the window

            /// <summary>
            /// Where: title of the toasts about files being brought in, including from the skin editor
            /// Means: says what the toast is about
            /// Room: about 45 letters, one line
            /// </summary>
            public static partial string NoticeTitle();

            /// <summary>
            /// Where: title of a warning toast
            /// Means: a file was refused; the body names the file or the kinds of files that work
            /// Room: about 45 letters, one line
            /// </summary>
            public static partial string FailureTitle();
        }
    }
}
