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
            /// Where: toast under settings-group-song-folders with the button common-take-back-change; the key Ctrl+Z does the same
            /// Means: the folder is no longer connected; its files are untouched
            /// Room: about 50 letters, one line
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
            /// Means: the folder is not connected, because the list of folders in the game's own data could not be opened or saved: mostly a full disk or one that takes no changes
            /// Room: wraps, about 45 letters a line, 3 lines at most
            /// </summary>
            /// <param name="folder">the last part of the folder's path, such as Songs</param>
            public static partial string SongFolderAddFailed(string folder);

            /// <summary>
            /// Where: warning toast under settings-group-song-folders
            /// Means: the folder is still connected, because the list of folders in the game's own data could not be opened or saved: mostly a full disk or one that takes no changes
            /// Room: wraps, about 45 letters a line, 3 lines at most
            /// </summary>
            /// <param name="folder">the last part of the folder's path, such as Songs</param>
            public static partial string SongFolderRemoveFailed(string folder);

            /// <summary>
            /// Where: warning toast under settings-group-song-folders, after the game has started
            /// Means: the saved list of connected folders is damaged; what could be read of it is used, the rest is left out, and no song file is touched
            /// Room: wraps, about 45 letters a line, 3 lines at most
            /// </summary>
            public static partial string SongFoldersUnreadable();

            /// <summary>
            /// Where: title bar of the system's folder window opened by settings-choose-osu-lazer-folder
            /// Means: what the window is asking for: the folder in which the game osu!lazer keeps its songs
            /// Room: about 50 letters, one line
            /// </summary>
            public static partial string OsuLazerWindowTitle();

            /// <summary>
            /// Where: warning toast under settings-osu-lazer-library
            /// Means: the picked folder is not one of osu!lazer, so nothing changes; client.realm is the name of a file that lies in the right one
            /// Room: wraps, about 45 letters a line, 3 lines at most
            /// </summary>
            public static partial string OsuLazerNotInFolder();

            /// <summary>
            /// Where: warning toast under settings-osu-lazer-library
            /// Means: the switch or the folder stays as it was, because the game's own data could not be opened or saved: mostly a full disk or one that takes no changes
            /// Room: wraps, about 45 letters a line, 3 lines at most
            /// </summary>
            public static partial string OsuLazerUnsaved();

            /// <summary>
            /// Where: warning toast under settings-osu-lazer-library, once each time the library goes away
            /// Means: the library was there before and is not now, mostly because its drive is not connected; its songs are not listed until it is back, and nothing is lost
            /// Room: wraps, about 45 letters a line, 3 lines at most
            /// </summary>
            public static partial string OsuLazerAway();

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
            /// Where: $reason of import-failure-line, sometimes after an error code that the game prints in front
            /// Means: the file holds more than the game loads, or more than the computer's memory takes
            /// Room: part of a wrapping line
            /// </summary>
            public static partial string DroppedTooLarge();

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

            // ---------------------------------------------------------------- the report on a settings file, card at the top

            /// <summary>
            /// Where: settings page, big line of the card after a Rhythm Typer file was read
            /// Means: the file was read and handled; counts and a list follow
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string SettingsReadFinished();

            /// <summary>
            /// Where: the same card, marked red, without counts or list
            /// Means: the picked file is not the kind that Rhythm Typer saves its settings in; the player needs the right file
            /// Room: about 60 letters, one line, cut off with an ellipsis
            /// </summary>
            public static partial string SettingsFileUnrecognized();

            /// <summary>
            /// Where: small count labels on the card, each followed by a number, and the tag beside each line of the list
            /// Means: the value was taken over unchanged
            /// Room: about 12 letters, one line
            /// </summary>
            public static partial string ResultTaken();

            /// <summary>
            /// Where: the places described at import-result-taken
            /// Means: the value was taken over in another unit or form
            /// Room: about 12 letters, one line
            /// </summary>
            public static partial string ResultReshaped();

            /// <summary>
            /// Where: the places described at import-result-taken
            /// Means: the setting was left out on purpose; the line says why
            /// Room: about 12 letters, one line
            /// </summary>
            public static partial string ResultSkipped();

            /// <summary>
            /// Where: the places described at import-result-taken
            /// Means: the value in the file is out of range or broken, so the player's own stays
            /// Room: about 12 letters, one line
            /// </summary>
            public static partial string ResultRejected();

            /// <summary>
            /// Where: the places described at import-result-taken
            /// Means: the setting points to a skin or keyboard layout this computer does not have
            /// Room: about 12 letters, one line
            /// </summary>
            public static partial string ResultAbsent();

            /// <summary>
            /// Where: the places described at import-result-taken
            /// Means: the value is fine but writing it did not work
            /// Room: about 12 letters, one line
            /// </summary>
            public static partial string ResultUnsaved();

            // ---------------------------------------------------------------- report list, last column: what happened and why

            /// <summary>
            /// Where: last column of the report list, one line per setting
            /// Means: the web game has removed this setting since the file was saved
            /// Room: about 100 letters, one line, cut off with an ellipsis
            /// </summary>
            public static partial string DetailSettingRemoved();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the setting changes nothing in the web game either
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailSettingInert();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the file holds an entry the web game does not know
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailSettingUnknown();

            /// <summary>
            /// Where: last column of the report list
            /// Means: this game cannot do that so far
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailFeatureAbsent();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the setting only concerns playing on the internet
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailInternetOnly();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the setting only concerns the web game's own site
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailWebsiteOnly();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the setting only concerns the web game's tool for making charts
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailEditorOnly();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the value belongs to the web game's self-made skin, which the file does not select
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailUnusedSkinValue();

            /// <summary>
            /// Where: last column of the report list
            /// Means: there is only one shipped collection of note sounds here so far
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailSoundsetsAbsent();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the beat ticker is not built so far
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailTickerAbsent();

            /// <summary>
            /// Where: last column of the report list
            /// Means: here note sounds are heard at the key press, not at the note's moment
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailPressSounds();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the shared timing corrections are fetched from the web game's own computers, which this game does not use
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailSharedDelays();

            /// <summary>
            /// Where: last column of the report list
            /// Means: rounded keys cannot have their corner roundness changed here so far
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailCornersAbsent();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the song list's background picture is not drawn out of focus here so far
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailBlurAbsent();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the thickness of the link between notes cannot be changed
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailLinksAbsent();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the spikes of notes to avoid cannot be changed
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailSpikesAbsent();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the fading of repeat-hit notes cannot be changed
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailBurstsAbsent();

            /// <summary>
            /// Where: last column of the report list
            /// Means: no switch is needed, since this game never narrows the ranges
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailRangesOpen();

            /// <summary>
            /// Where: last column of the report list
            /// Means: playing faster or slower cannot be set in this way so far
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailSpeedAbsent();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the turned-around modifier is not built so far
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailReverseAbsent();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the chance placement modifier is not built so far
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailRandomAbsent();

            /// <summary>
            /// Where: last column of the report list
            /// Means: flipping the chart is not available in the typing mode so far
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailMirrorAbsent();

            /// <summary>
            /// Where: last column of the report list
            /// Means: menus cannot be made bigger or smaller so far
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailScalingAbsent();

            /// <summary>
            /// Where: last column of the report list
            /// Means: menus here come only in a light and a dark look, not in a chosen background colour
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailLightDark();

            /// <summary>
            /// Where: last column of the report list
            /// Means: this game's own drawing speed setting stays as the player has it
            /// Room: about 100 letters, one line; the capitalised words match a setting's name in settings.ftl
            /// </summary>
            public static partial string DetailOwnLimit();

            /// <summary>
            /// Where: last column of the report list
            /// Means: keys cannot be reassigned in this way so far
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailRebindingAbsent();

            /// <summary>
            /// Where: last column of the report list
            /// Means: moving pictures behind songs are not supported according to this line
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailVideoAbsent();

            /// <summary>
            /// Where: last column of the report list
            /// Means: an outdated entry that the web game's self-made skin does not read
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailOutdatedSkinValue();

            /// <summary>
            /// Where: last column of the report list
            /// Means: keys here do not change under the mouse pointer
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailPointerAbsent();

            /// <summary>
            /// Where: last column of the report list
            /// Means: notes due at the same moment cannot have a light of their own
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailChordglowAbsent();

            /// <summary>
            /// Where: last column of the report list
            /// Means: long-note colours per individual key are not carried over
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailPerkeyLongs();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the entry describes the file itself, such as its date
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailFileInformation();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the file stores the value twice, in an old and a new place; the new one counts
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailNewerUsed();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the unit of the value is the width of one key
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailKeyUnits();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the value before and after, without units
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="from">such as 0.5</param>
            /// <param name="to">such as 50</param>
            public static partial string DetailPercentChange(string from, string to);

            /// <summary>
            /// Where: last column of the report list
            /// Means: the value before in seconds and after in milliseconds
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="from">the value in the file, such as 0.42</param>
            /// <param name="to">the value used here, such as 420</param>
            public static partial string DetailSecondsChange(string from, string to);

            /// <summary>
            /// Where: last column of the report list
            /// Means: a value in milliseconds was rounded
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="from">the value in the file, such as -24.5</param>
            /// <param name="to">the value used here, such as -25</param>
            public static partial string DetailRoundedMilliseconds(string from, string to);

            /// <summary>
            /// Where: last column of the report list
            /// Means: the file says how much of the background picture shows; this game says how much it is darkened
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="visible">such as 80</param>
            /// <param name="dimmed">such as 20</param>
            public static partial string DetailDimChange(string visible, string dimmed);

            /// <summary>
            /// Where: last column of the report list
            /// Means: the file holds the web game's default highlight colour, so the player's choice here is not replaced
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailDefaultHighlight();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the file's highlight colour now colours the menus and the skins that come with the game
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="color">such as #EC4899</param>
            public static partial string DetailHighlightTaken(string color);

            /// <summary>
            /// Where: last column of the report list
            /// Means: the file also stores the scheme's colours themselves, which win over its name
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailSchemeSuperseded();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the file names a colour scheme that nobody knows
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailSchemeUnknown();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the file holds the default scheme, so the player's highlight colour is not replaced
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailDefaultScheme();

            /// <summary>
            /// Where: last column of the report list
            /// Means: a named scheme was turned into its highlight colour only; scheme backgrounds do not exist here
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="scheme">such as sakura</param>
            /// <param name="color">such as #EC4899</param>
            public static partial string DetailSchemeTaken(string scheme, string color);

            /// <summary>
            /// Where: last column of the report list
            /// Means: the transparency part of the background colour was dropped
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="from">such as #11223344</param>
            /// <param name="to">such as #112233</param>
            public static partial string DetailOpaqueBackdrop(string from, string to);

            /// <summary>
            /// Where: last column of the report list, for a loudness value
            /// Means: the file's level is so low that the matching level here is silence
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="level">such as 0%</param>
            /// <param name="from">the level in the file, such as 1</param>
            public static partial string DetailVolumeSilent(string level, string from);

            /// <summary>
            /// Where: last column of the report list, for a loudness value
            /// Means: the slider here ends below the file's level, so this game stays somewhat quieter, by the given number of decibels
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="level">such as 100%</param>
            /// <param name="decibels">such as 2.5</param>
            /// <param name="from">the level in the file, such as 100</param>
            public static partial string DetailVolumeCapped(string level, string decibels, string from);

            /// <summary>
            /// Where: last column of the report list, for a loudness value
            /// Means: the number differs, but it sounds as loud as before
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="level">such as 85%</param>
            /// <param name="from">the level in the file, such as 40</param>
            public static partial string DetailVolumeMatched(string level, string from);

            /// <summary>
            /// Where: last column of the report list
            /// Means: the value was below the lower limit here and was raised to it
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="from">the value in the file, such as 0.1</param>
            /// <param name="to">the value used here, such as 0.2</param>
            public static partial string DetailRaisedMinimum(string from, string to);

            /// <summary>
            /// Where: last column of the report list
            /// Means: the row shifts need one number per row of letters and the file has something else
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailRowsIncomplete();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the value is kept inside the skin
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailSkinStored();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the strictness value was outside its range and the nearest limit is used
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="from">the value in the file, such as 12</param>
            /// <param name="min">the lowest allowed number, such as 0</param>
            /// <param name="max">the highest allowed number, such as 11</param>
            /// <param name="to">the value used here, such as 11</param>
            public static partial string DetailStrictnessLimited(string from, string min, string max, string to);

            /// <summary>
            /// Where: last column of the report list
            /// Means: the strictness value (OD) was rounded to the nearest allowed step
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="from">the value in the file, such as 7.26</param>
            /// <param name="to">the value used here, such as 7.3</param>
            /// <param name="step">such as 0.1</param>
            public static partial string DetailStrictnessStepped(string from, string to, string step);

            /// <summary>
            /// Where: last column of the report list
            /// Means: the file assigns no key to the box for typing anything
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailTypingkeyUnset();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the key written in the file is not recognised, so the player's key is not changed
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="key">the key as the file names it</param>
            public static partial string DetailTypingkeyUnrecognized(string key);

            /// <summary>
            /// Where: last column of the report list
            /// Means: that key already does something during play, so it cannot open the typing box
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="key">such as F11</param>
            public static partial string DetailTypingkeyTaken(string key);

            /// <summary>
            /// Where: last column of the report list
            /// Means: that key removes characters inside the box, so it cannot open the box
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="key">Backspace or Delete</param>
            public static partial string DetailTypingkeyErasing(string key);

            /// <summary>
            /// Where: last column of the report list
            /// Means: a player-made letter arrangement is incomplete or repeats letters
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailArrangementUnusable();

            /// <summary>
            /// Where: last column of the report list; may be joined to import-detail-numberrow-dropped with "; "
            /// Means: keys without any writing were kept as blank
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="count">how many keys had no writing</param>
            public static partial string DetailBlankLabels(int count);

            /// <summary>
            /// Where: last column of the report list; may follow import-detail-blank-labels
            /// Means: the arrangement is taken over without its number keys, which keep showing digits
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailNumberrowDropped();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the installed skin with the same name as in the file is now chosen
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailSkinChosen();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the file should name a skin but does not
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailSkinUnnamed();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the skin name matters only when the web game used a skin file the player had brought there
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailSkinnameIrrelevant();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the colour entry is not one the web game knows
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailColorUnknown();

            /// <summary>
            /// Where: last column of the report list
            /// Means: a size in pixels was rounded or limited to the range allowed here
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="from">the value in the file, such as 500</param>
            /// <param name="to">the value used here, such as 120</param>
            /// <param name="min">the lowest allowed number, such as 12</param>
            /// <param name="max">the highest allowed number, such as 120</param>
            public static partial string DetailPixelsLimited(string from, string to, string min, string max);

            /// <summary>
            /// Where: last column of the report list
            /// Means: the file holds an untouched default, so this game's own look of the typing box is kept
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailDefaultTypebox();

            /// <summary>
            /// Where: last column of the report list
            /// Means: a skin value was moved inside the range allowed here
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="from">the value in the file</param>
            /// <param name="to">the value used here, one of the two limits</param>
            /// <param name="min">the lowest allowed number, such as 1</param>
            /// <param name="max">the highest allowed number, such as 20</param>
            public static partial string DetailRangeLimited(string from, string to, string min, string max);

            /// <summary>
            /// Where: last column of the report list
            /// Means: the file names a colouring method the web game does not know, which it treats as another one
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="from">the word found in the file</param>
            /// <param name="to">the word used instead</param>
            public static partial string DetailMethodSubstituted(string from, string to);

            /// <summary>
            /// Where: last column of the report list
            /// Means: the web game colours only the listed note fractions, so this entry has no effect
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailFractionUnused();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the beat-colour entry is not one the web game knows
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailFractionUnknown();

            /// <summary>
            /// Where: last column of the report list
            /// Means: two note display styles exclude each other, so one of them was switched off
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailStylesExclusive();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the value holds for this session only, because no skin file is written for it
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailSessionOnly();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the same as import-detail-session-only, after a description of how the value changed
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="change">one of the texts that show a value before and after</param>
            public static partial string DetailSessionAfterChange(string change);

            /// <summary>
            /// Where: last column of the report list
            /// Means: a placement counted in key widths was turned into pixels
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="widths">such as 0.5</param>
            /// <param name="pixels">such as 40</param>
            public static partial string DetailOffsetConverted(string widths, string pixels);

            /// <summary>
            /// Where: last column of the report list
            /// Means: as import-detail-offset-converted, and the result was limited to the allowed range
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="widths">such as 4</param>
            /// <param name="pixels">such as 500</param>
            /// <param name="min">always -500</param>
            /// <param name="max">always 500</param>
            public static partial string DetailOffsetLimited(string widths, string pixels, string min, string max);

            /// <summary>
            /// Where: last column of the report list
            /// Means: the file picks a letter arrangement it does not contain
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailArrangementAbsent();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the file picks a shipped arrangement that this game does not offer
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailArrangementUnsupported();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the web game's self-made skin was rebuilt as a new skin here, which is now chosen
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="skin">the name of the new skin</param>
            public static partial string DetailSkinRebuilt(string skin);

            /// <summary>
            /// Where: last column of the report list
            /// Means: the web game's default skin does not ship here, so a lookalike was made from its default colours
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="skin">the name of the new skin</param>
            public static partial string DetailDefaultSkinRebuilt(string skin);

            /// <summary>
            /// Where: last column of the report list
            /// Means: the number is out of range, so the player's own value is kept
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="value">the number found in the file</param>
            /// <param name="min">the lowest allowed number, such as 0</param>
            /// <param name="max">the highest allowed number, such as 11</param>
            public static partial string DetailOutOfRange(string value, string min, string max);

            /// <summary>
            /// Where: last column of the report list
            /// Means: the file holds a choice that does not exist
            /// Room: about 100 letters, one line
            /// </summary>
            /// <param name="value">the word found in the file</param>
            public static partial string DetailChoiceUnknown(string value);

            /// <summary>
            /// Where: last column of the report list
            /// Means: the value in the file is broken, so the player's own is kept
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailValueDamaged();

            /// <summary>
            /// Where: last column of the report list
            /// Means: a colour in the file is broken, so the player's own is kept
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailColorDamaged();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the settings file carries no skin files, so the skin in use is not changed
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailSkinfilesAbsent();

            /// <summary>
            /// Where: last column of the report list
            /// Means: the skin the file names is not installed here, and the file carries no skin files
            /// Room: about 100 letters, one line, cut off with an ellipsis
            /// </summary>
            /// <param name="skin">the skin's name</param>
            public static partial string DetailSkinUninstalled(string skin);

            /// <summary>
            /// Where: last column of the report list
            /// Means: writing the rebuilt skin did not work
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string DetailSkinUnsaved();
        }
    }
}
