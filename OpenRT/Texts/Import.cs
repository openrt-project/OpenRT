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

            /// <summary>
            /// Where: body of the toast titled import-failure-title, one toast for each of the first three refused files
            /// Means: which file was refused and why
            /// Room: wraps, about 45 letters a line
            /// </summary>
            /// <param name="file">such as song.osz</param>
            /// <param name="reason">one of the texts under the heading about reasons, or a message from the operating system</param>
            public static partial string FailureLine(string file, string reason);

            /// <summary>
            /// Where: body of a toast titled import-failure-title
            /// Means: something dragged in has an ending the game does not read; lists the endings that work, which stay as they are
            /// Room: wraps, about 45 letters a line
            /// </summary>
            public static partial string FileKindUnsupported();

            /// <summary>
            /// Where: body of the toast titled import-notice-title, first part of a list joined with commas
            /// Means: how many charts are new in the game
            /// Room: wraps, about 45 letters a line
            /// </summary>
            /// <param name="count">1 or more</param>
            public static partial string SummaryChartsAdded(int count);

            /// <summary>
            /// Where: the list described at import-summary-charts-added
            /// Means: how many charts replaced an older copy
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="count">1 or more</param>
            public static partial string SummaryChartsUpdated(int count);

            /// <summary>
            /// Where: the list described at import-summary-charts-added
            /// Means: how many charts were there before, so nothing was copied
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="count">1 or more</param>
            public static partial string SummaryChartsPresent(int count);

            /// <summary>
            /// Where: the list described at import-summary-charts-added
            /// Means: how many skins are new in the game
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="count">1 or more</param>
            public static partial string SummarySkinsAdded(int count);

            /// <summary>
            /// Where: the list described at import-summary-charts-added
            /// Means: how many skins replaced an older copy
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="count">1 or more</param>
            public static partial string SummarySkinsUpdated(int count);

            /// <summary>
            /// Where: the list described at import-summary-charts-added
            /// Means: how many skins were there before, so nothing was copied
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="count">1 or more</param>
            public static partial string SummarySkinsPresent(int count);

            /// <summary>
            /// Where: the list described at import-summary-charts-added
            /// Means: how many storyboards (moving scenery behind a song) are new in the game
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="count">1 or more</param>
            public static partial string SummaryStoryboardsAdded(int count);

            /// <summary>
            /// Where: the list described at import-summary-charts-added
            /// Means: how many storyboards replaced an older copy
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="count">1 or more</param>
            public static partial string SummaryStoryboardsUpdated(int count);

            /// <summary>
            /// Where: the list described at import-summary-charts-added
            /// Means: how many storyboards were there before, so nothing was copied
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="count">1 or more</param>
            public static partial string SummaryStoryboardsPresent(int count);

            /// <summary>
            /// Where: the list described at import-summary-charts-added
            /// Means: how many rulesets (sets of scoring rules) are new in the game
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="count">1 or more</param>
            public static partial string SummaryRulesetsAdded(int count);

            /// <summary>
            /// Where: the list described at import-summary-charts-added
            /// Means: how many rulesets replaced an older copy
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="count">1 or more</param>
            public static partial string SummaryRulesetsUpdated(int count);

            /// <summary>
            /// Where: the list described at import-summary-charts-added
            /// Means: how many rulesets were there before, so nothing was copied
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="count">1 or more</param>
            public static partial string SummaryRulesetsPresent(int count);

            /// <summary>
            /// Where: last part of the list described at import-summary-charts-added
            /// Means: how many of the dragged files were refused
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="count">1 or more</param>
            public static partial string SummaryRefusedCount(int count);

            // ---------------------------------------------------------------- reasons shown after a file name

            /// <summary>
            /// Where: $reason of import-failure-line
            /// Means: the chart package is damaged or holds no chart
            /// Room: part of a wrapping line
            /// </summary>
            public static partial string DroppedChartUnreadable();

            /// <summary>
            /// Where: $reason of import-failure-line
            /// Means: the skin file with the .orts ending is damaged or wrong
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="detail">a technical message in English, often starting with an error code</param>
            public static partial string DroppedOrtsUnreadable(string detail);

            /// <summary>
            /// Where: $reason of import-failure-line
            /// Means: the skin archive lacks the file skin.json at its top level, often because the files sit inside one more folder
            /// Room: part of a wrapping line
            /// </summary>
            public static partial string DroppedSkinFileMisplaced();

            /// <summary>
            /// Where: $reason of import-failure-line
            /// Means: the skin archive is damaged
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="detail">a technical message in English from the system</param>
            public static partial string DroppedRtsUnreadable(string detail);

            /// <summary>
            /// Where: $reason of import-failure-line
            /// Means: the storyboard file with the .ortb ending is damaged or wrong
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="detail">a technical message in English, or import-dropped-storyboard-unexplained</param>
            public static partial string DroppedStoryboardUnreadable(string detail);

            /// <summary>
            /// Where: $detail of import-dropped-storyboard-unreadable
            /// Means: the reader gave no reason
            /// Room: part of a wrapping line
            /// </summary>
            public static partial string DroppedStoryboardUnexplained();

            /// <summary>
            /// Where: $reason of import-failure-line, for a file with the .osz ending (an osu! song package)
            /// Means: the package cannot be read and there is no more precise reason
            /// Room: part of a wrapping line
            /// </summary>
            public static partial string DroppedOszUnreadable();

            /// <summary>
            /// Where: $reason of import-failure-line, for a file with the .osz ending
            /// Means: turning the package into the game's own format did not work and there is no more precise reason
            /// Room: part of a wrapping line
            /// </summary>
            public static partial string DroppedOszUnconvertible();

            /// <summary>
            /// Where: $reason of import-failure-line, after an error code that the game prints in front
            /// Means: the package holds no chart file (ending .osu)
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="file">the package, such as song.osz</param>
            public static partial string DroppedOszEmpty(string file);

            /// <summary>
            /// Where: $reason of import-failure-line, after an error code that the game prints in front
            /// Means: the package has charts only for other osu! game types; only osu!mania (type 3 in the file) works
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="file">the package, such as song.osz</param>
            public static partial string DroppedOszOtherModes(string file);

            /// <summary>
            /// Where: $reason of import-failure-line, after an error code that the game prints in front
            /// Means: the music file a chart names is missing from the package
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="audio">the missing file, such as audio.mp3</param>
            public static partial string DroppedOszAudioMissing(string audio);

            /// <summary>
            /// Where: $reason of import-failure-line, after an error code that the game prints in front
            /// Means: reading the package from disk did not work
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="detail">a message from the operating system</param>
            public static partial string DroppedOszDamaged(string detail);

            /// <summary>
            /// Where: $reason of import-failure-line, after an error code that the game prints in front
            /// Means: writing the converted chart did not work
            /// Room: part of a wrapping line
            /// </summary>
            /// <param name="detail">a message from the operating system</param>
            public static partial string DroppedOszWriteFailed(string detail);

            /// <summary>
            /// Where: $reason of import-failure-line, for a ruleset file
            /// Means: there is no such file
            /// Room: part of a wrapping line
            /// </summary>
            public static partial string DroppedRulesetMissing();

            /// <summary>
            /// Where: $reason of import-failure-line, for a ruleset file
            /// Means: the file is only a link to another file, which is not accepted
            /// Room: part of a wrapping line
            /// </summary>
            public static partial string DroppedRulesetLink();

            /// <summary>
            /// Where: $reason of import-failure-line, for a ruleset file
            /// Means: the file's location on disk is not accepted
            /// Room: part of a wrapping line
            /// </summary>
            public static partial string DroppedRulesetPath();

            /// <summary>
            /// Where: $reason of import-failure-line, for a ruleset file
            /// Means: the file holds nothing or is over the size limit of 1 MB
            /// Room: part of a wrapping line
            /// </summary>
            public static partial string DroppedRulesetSize();

            /// <summary>
            /// Where: $reason of import-failure-line, for a ruleset file
            /// Means: the file's contents cannot be read
            /// Room: part of a wrapping line
            /// </summary>
            public static partial string DroppedRulesetUnreadable();

            /// <summary>
            /// Where: $reason of import-failure-line, for a ruleset file
            /// Means: the file can be read, but its hit timing or other values are wrong
            /// Room: part of a wrapping line
            /// </summary>
            public static partial string DroppedRulesetValues();

            /// <summary>
            /// Where: $reason of import-failure-line, for a ruleset file
            /// Means: writing the file into the game's folder did not work
            /// Room: part of a wrapping line
            /// </summary>
            public static partial string DroppedRulesetUncopied();

            /// <summary>
            /// Where: $reason of import-failure-line, for a ruleset file
            /// Means: the file was refused for any other reason
            /// Room: part of a wrapping line
            /// </summary>
            public static partial string DroppedRulesetInvalid();

            /// <summary>
            /// Where: $reason of import-failure-line, for a settings file
            /// Means: the file is gone by the time the game reads it
            /// Room: part of a wrapping line
            /// </summary>
            public static partial string DroppedSettingsMissing();

            // ---------------------------------------------------------------- parts of a skin that have no effect

            /// <summary>
            /// Where: title of a toast after a skin was brought in
            /// Means: the skin works, but some of what it contains is ignored; the body lists what
            /// Room: about 45 letters, one line
            /// </summary>
            public static partial string SkinLeftoversTitle();

            /// <summary>
            /// Where: body of the toast under import-skin-leftovers-title, one sentence among several
            /// Means: the game ignores these kinds of files in the skin for now
            /// Room: wraps, about 45 letters a line; the toast stays 9 seconds
            /// </summary>
            /// <param name="parts">one, two or three of the next three entries, joined with commas and the word "and"</param>
            public static partial string SkinFilesUnused(string parts);

            /// <summary>
            /// Where: inside $parts of import-skin-files-unused
            /// Means: the skin's own pictures for keys
            /// Room: part of a wrapping line
            /// </summary>
            public static partial string SkinPartKeys();

            /// <summary>
            /// Where: inside $parts of import-skin-files-unused
            /// Means: the skin's own pictures for the hit grades
            /// Room: part of a wrapping line
            /// </summary>
            public static partial string SkinPartJudgments();

            /// <summary>
            /// Where: inside $parts of import-skin-files-unused
            /// Means: the skin's own audio files
            /// Room: part of a wrapping line
            /// </summary>
            public static partial string SkinPartAudio();

            /// <summary>
            /// Where: body of the toast under import-skin-leftovers-title
            /// Means: the skin sets how a key looks while the mouse pointer is over it, which has no effect
            /// Room: wraps, about 45 letters a line
            /// </summary>
            public static partial string SkinHoverUnused();

            /// <summary>
            /// Where: body of the toast under import-skin-leftovers-title
            /// Means: the skin sets both a shared key colour and separate ones; the shared one wins
            /// Room: wraps, about 45 letters a line
            /// </summary>
            public static partial string SkinSingleColorsUnused();

            /// <summary>
            /// Where: body of the toast under import-skin-leftovers-title
            /// Means: notes pressed at the same moment get their colour, but the extra glow the skin asks for is missing
            /// Room: wraps, about 45 letters a line
            /// </summary>
            public static partial string SkinChordGlowUnused();

            /// <summary>
            /// Where: body of the toast under import-skin-leftovers-title
            /// Means: the skin writes some colours in a form the game does not understand; those appear white
            /// Room: wraps, about 45 letters a line
            /// </summary>
            public static partial string SkinColorsUnreadable();

            /// <summary>
            /// Where: inside import-skin-files-unused, joining the last two entries of the list; earlier ones are joined with commas
            /// Means: the end of a list such as the one in import-skin-files-unused
            /// Room: free
            /// </summary>
            /// <param name="first">the entries before the last one</param>
            /// <param name="last">the last entry</param>
            public static partial string ListLastPair(string first, string last);
        }
    }
}
