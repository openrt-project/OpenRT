namespace OpenRT
{
    /// <summary>
    /// Every word the game shows players, one nested class per screen. A text is a method without words: its doc comment is
    /// the note for whoever writes them, and the words stand in Resources/Texts (docs/texts.md).
    /// </summary>
    public static partial class Texts
    {
        /// <summary>Words that several screens use with the same meaning (Resources/Texts/en/common.ftl).</summary>
        public static partial class Common
        {
            // ---------------------------------------------------------------- buttons used by several screens

            /// <summary>
            /// Where: the button of a question box that does nothing (ruleset removal, skin editor), and the label beside the Esc key while something is typed
            /// Means: closes the question or stops the typing, and leaves things as they were
            /// Room: about 14 letters, one line; several key hints share a line
            /// </summary>
            public static partial string AbandonChange();

            /// <summary>
            /// Where: button of the mod menu, the only button of a box that just informs, and the label beside the Esc key in panels and open lists
            /// Means: puts away the box, panel or list on top; what was chosen is kept
            /// Room: about 12 letters, one line
            /// </summary>
            public static partial string CloseView();

            /// <summary>
            /// Where: button at the far right of the top bar of the ruleset, comparison and skin editor screens, and the label beside the Esc key on those screens, on results and on the settings page
            /// Means: leaves this screen for the one before it
            /// Room: about 10 letters, one line
            /// </summary>
            public static partial string LeaveScreen();

            /// <summary>
            /// Where: results screen, button at the bottom right; also the button at the bottom right of the panel of judging rules on Song Select
            /// Means: the player has seen or chosen enough; leaves the screen or panel
            /// Room: about 10 letters, one line
            /// </summary>
            public static partial string FinishViewing();

            /// <summary>
            /// Where: results screen, main button for a play from the past; also the label beside the Enter key at the bottom of Song Select
            /// Means: starts a new play of this chart
            /// Room: about 14 letters, one line
            /// </summary>
            public static partial string PlaySong();

            /// <summary>
            /// Where: results screen, main button after a fresh play; second button of the pause menu
            /// Means: starts the same chart again from the beginning
            /// Room: about 18 letters, one line
            /// </summary>
            public static partial string PlayAgain();

            /// <summary>
            /// Where: title of the mod menu; the header button that opens it while no mod is on; the label beside the F1 key at the bottom of Song Select
            /// Means: the switches that change how a chart plays, and the way into their menu
            /// Room: about 10 letters on the button; the title has room for 40
            /// </summary>
            public static partial string OpenModifiers();

            /// <summary>
            /// Where: button in the top bar of the ruleset editor; the label beside Ctrl+S there, and beside Enter while a name is typed
            /// Means: keeps the edits or the typed text
            /// Room: about 10 letters, one line
            /// </summary>
            public static partial string SaveChanges();

            /// <summary>
            /// Where: button at the right of a connected song folder in settings; buttons of the ruleset editor that take away the chosen level of judging, timing grade, letter grade or award
            /// Means: takes the item off its list; greyed when that is not possible
            /// Room: about 12 letters, one line
            /// </summary>
            public static partial string RemoveEntry();

            /// <summary>
            /// Where: empty Song Select screen, top bar of the rulesets screen, and settings rows for the folders of the game
            /// Means: shows a folder of the game in the system's file manager
            /// Room: about 14 letters, one line
            /// </summary>
            public static partial string OpenFolder();

            /// <summary>
            /// Where: button on a notice in a corner of the screen (after a colour change, after the queue is emptied, after a song folder is removed, after a reset in settings); the label beside Ctrl+Z in the skin editor
            /// Means: takes the last change back; the key Ctrl+Z does the same
            /// Room: about 10 letters, one line
            /// </summary>
            public static partial string TakeBackChange();

            // ---------------------------------------------------------------- a game that is too old for the map server

            /// <summary>
            /// Where: Get Maps screen, large heading in the middle of the screen or a warning line above the list; sign-in card, warning above the fields
            /// Means: the map server no longer works with this version of the game; only a newer version of the game helps
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string GameTooOld();

            /// <summary>
            /// Where: small line under common-game-too-old, on the Get Maps screen and on the sign-in card
            /// Means: the player has to update the game, and the address of the page that has the new version
            /// Room: about 65 letters, one line
            /// </summary>
            public static partial string GameTooOldHint();

            /// <summary>
            /// Where: button beside or under common-game-too-old, on the Get Maps screen and on the sign-in card
            /// Means: opens the page that has every version of the game, with its downloads, in the web browser
            /// Room: about 16 letters, one line
            /// </summary>
            public static partial string OpenReleases();

            /// <summary>
            /// Where: notice after a press to hear part of a song, or after signing out everywhere did not work
            /// Means: the map server no longer works with this version of the game, and the address of the page that has the new one
            /// Room: about 90 letters; a longer line breaks
            /// </summary>
            public static partial string GameTooOldNotice();

            // ---------------------------------------------------------------- key hints used by several screens

            /// <summary>
            /// Where: key hints of the settings panel and page, the ruleset editor and the skin editor, beside Ctrl+Tab
            /// Means: moves to the following section in the list at the left
            /// Room: about 16 letters, one line
            /// </summary>
            public static partial string ChangeSection();

            /// <summary>
            /// Where: key hints of the settings panel and page and of the skin editor, beside the up and down arrows
            /// Means: the arrows move from one setting line to another
            /// Room: about 16 letters, one line
            /// </summary>
            public static partial string ChooseSetting();

            /// <summary>
            /// Where: key hints of the settings panel and page and of the skin editor, beside Enter
            /// Means: opens the list of the focused line, or flips its switch
            /// Room: about 16 letters, one line
            /// </summary>
            public static partial string OpenOrSwitch();

            /// <summary>
            /// Where: key hints at the bottom of Song Select and of the settings panel and page, after the Esc key; only while a search is typed
            /// Means: the key empties the search box
            /// Room: about 14 letters, one line
            /// </summary>
            public static partial string EraseSearch();

            /// <summary>
            /// Where: key hints beside the left and right arrows: in the mod menu on the row of the timing level, and on the rulesets screen
            /// Means: moves to another level of judging, looser or tighter
            /// Room: about 16 letters, one line
            /// </summary>
            public static partial string ChangeLevel();

            /// <summary>
            /// Where: key hints while a list of choices is open, beside the up and down arrows
            /// Means: the arrows move the mark through the list
            /// Room: about 12 letters, one line
            /// </summary>
            public static partial string MoveHighlight();

            /// <summary>
            /// Where: key hints of the pause menu and of open lists, beside Enter
            /// Means: Enter presses or takes the thing that has the focus
            /// Room: about 12 letters, one line
            /// </summary>
            public static partial string PickHighlighted();

            /// <summary>
            /// Where: key hints of the settings page, the ruleset editor, the skin editor and the colour picker, beside the arrow keys
            /// Means: the arrows make the focused value larger or smaller, or move in a colour field
            /// Room: about 10 letters, one line
            /// </summary>
            public static partial string ChangeValue();

            /// <summary>
            /// Where: key hints while a number or colour code is typed, beside Enter
            /// Means: the typed value takes effect
            /// Room: about 14 letters, one line
            /// </summary>
            public static partial string ApplyValue();

            /// <summary>
            /// Where: key hints while a number or colour code is typed or the colour picker is open, beside Esc
            /// Means: the value from before this editing returns
            /// Room: about 10 letters, one line
            /// </summary>
            public static partial string RestoreValue();

            /// <summary>
            /// Where: key hints of the colour picker, beside Enter
            /// Means: closes the picker and leaves the new colour in place
            /// Room: about 10 letters, one line
            /// </summary>
            public static partial string AcceptColour();

            /// <summary>
            /// Where: key hints of the colour picker, beside Tab
            /// Means: moves the keyboard to the following control inside the picker
            /// Room: about 14 letters, one line
            /// </summary>
            public static partial string ChangePickerPart();

            /// <summary>
            /// Where: key hints while a number is typed, beside the up and down arrows
            /// Means: raises or lowers the number by one notch
            /// Room: about 10 letters, one line
            /// </summary>
            public static partial string NudgeValue();

            /// <summary>
            /// Where: key hints while a number is typed, beside Shift
            /// Means: held with the arrows, changes the number ten notches at a time
            /// Room: about 14 letters, one line
            /// </summary>
            public static partial string NudgeFaster();

            // ---------------------------------------------------------------- typed fields and switches

            /// <summary>
            /// Where: small line under a text box while typing in it
            /// Means: which key keeps the text and which drops it; Enter and Esc are key names and stay
            /// Room: about 30 letters, one line
            /// </summary>
            public static partial string TextFieldKeys();

            /// <summary>
            /// Where: small remark under a number field, in the mod menu, settings, skin editor and ruleset editor
            /// Means: what was typed is not a number, so nothing changed
            /// Room: about 24 letters, one line
            /// </summary>
            public static partial string NumberUnreadable();

            /// <summary>
            /// Where: small remark under a number field, in the same places as common-number-unreadable
            /// Means: the typed number was outside the allowed range and was set to the nearest end of it
            /// Room: about 28 letters, one line
            /// </summary>
            /// <param name="limit">the limit with its unit, such as 1300 ms</param>
            public static partial string NumberLimited(string limit);

            /// <summary>
            /// Where: word beside a switch, in the mod menu, settings and both editors
            /// Means: the thing named by the row is active
            /// Room: about 4 letters
            /// </summary>
            public static partial string SwitchOn();

            /// <summary>
            /// Where: word beside a switch; also a slider value that means disabled, the first choice of rulesets-stray-press-penalty, and the mines value on the ruleset details and comparison
            /// Means: the thing is not active
            /// Room: about 4 letters beside a switch
            /// </summary>
            public static partial string SwitchOff();

            // ---------------------------------------------------------------- names of modes

            /// <summary>
            /// Where: mode tabs in the header, mode labels of song rows, settings, ruleset screens, headings and messages
            /// Means: the mode in which the player types on the whole keyboard, about 30 keys; RhythmTyper is its proper name
            /// Room: about 12 letters
            /// </summary>
            public static partial string TypingMode();

            /// <summary>
            /// Where: settings mode button and search line, mode chips and lists of the ruleset screens
            /// Means: all the modes where notes move along lanes, as one group
            /// Room: about 8 letters
            /// </summary>
            public static partial string LaneMode();

            /// <summary>
            /// Where: mode tabs, chips on song rows, headings, lane layout chips of the skin editor
            /// Means: a lane mode or layout named by its number of keys
            /// Room: about 4 characters
            /// </summary>
            /// <param name="keys">number of keys, such as 4 or 7</param>
            public static partial string ModeKeys(int keys);

            /// <summary>
            /// Where: the same places as common-mode-keys
            /// Means: a mode with this many keys and turntable lanes besides them
            /// Room: about 5 characters
            /// </summary>
            /// <param name="keys">number of normal keys, such as 7</param>
            /// <param name="scratch">number of scratch lanes, such as 1</param>
            public static partial string ModeKeysScratch(int keys, int scratch);

            /// <summary>
            /// Where: the same places as common-mode-keys
            /// Means: a mode whose lanes form two halves without a turntable, named by the keys of one half
            /// Room: about 9 characters
            /// </summary>
            /// <param name="keys">number of keys of one half, such as 4</param>
            public static partial string ModeKeysDouble(int keys);

            // ---------------------------------------------------------------- the player and the names of screens

            /// <summary>
            /// Where: the player's card in the header, saved plays and replays, and grey text inside the empty name box of the settings
            /// Means: stands for a player who set no name; its first letter is drawn on the placeholder picture; it is also the starting value of the saved name
            /// Room: about 16 letters
            /// </summary>
            public static partial string PlayerUnnamed();

            /// <summary>
            /// Where: saved plays and results for a replay that does not belong to the local profile
            /// Means: stands for a replay recorded on another profile without storing a player name
            /// Room: about 16 letters
            /// </summary>
            public static partial string OtherPlayer();

            /// <summary>
            /// Where: top bar of the Music screen as its title, and title of notices about playing music
            /// Means: the name of the screen for listening to songs; should agree with sidebar-open-music
            /// Room: about 15 letters
            /// </summary>
            public static partial string MusicScreen();

            /// <summary>
            /// Where: top bar of the Profile page as its title, and title of notices from that page
            /// Means: the name of the page about the player; should agree with sidebar-open-profile
            /// Room: about 15 letters; the mode tabs get less space if it is long
            /// </summary>
            public static partial string ProfileScreen();

            // ---------------------------------------------------------------- facts about songs

            /// <summary>
            /// Where: sort button of the Music screen, and the order named in song-select-list-order
            /// Means: ordered by, or the column of, the name of the song
            /// Room: about 10 letters
            /// </summary>
            public static partial string SongTitle();

            /// <summary>
            /// Where: sort button of the Music screen, and the order named in song-select-list-order
            /// Means: who made the music
            /// Room: about 10 letters
            /// </summary>
            public static partial string SongArtist();

            /// <summary>
            /// Where: column name and sort button of the Music screen; on Song Select a small box under the details and a value in song-select-list-order
            /// Means: how long a song or chart lasts
            /// Room: about 9 letters as a column name
            /// </summary>
            public static partial string SongLength();

            /// <summary>
            /// Where: column name and sort button of the Music screen; on Song Select the heading of a small box under the details
            /// Means: the tempo of the song in beats per minute
            /// Room: about 6 letters as a column name
            /// </summary>
            public static partial string SongTempo();

            /// <summary>
            /// Where: column name above the song list of the Music screen and above the table of plays on the Profile page
            /// Means: the column holds song names, with the artist or the chart below
            /// Room: about 30 letters
            /// </summary>
            public static partial string SongHeading();

            /// <summary>
            /// Where: Music screen, beside the heading of the list of songs that play next; header, at the right of each mode in the list of other modes
            /// Means: a number of songs
            /// Room: about 14 letters
            /// </summary>
            /// <param name="songs">such as 1 or 312</param>
            public static partial string SongCount(int songs);

            /// <summary>
            /// Where: small tag on Song Select and on the Music screen under the title and artist; the results screen uses the same form inside results-chart-credits
            /// Means: who made the chart of the song
            /// Room: about 40 letters, cut off with dots
            /// </summary>
            /// <param name="mapper">a name</param>
            public static partial string ChartAuthor(string mapper);

            /// <summary>
            /// Where: song rows, song details, music player
            /// Means: stands for the name of a song whose file gives none
            /// Room: about 20 letters
            /// </summary>
            public static partial string SongTitleMissing();

            /// <summary>
            /// Where: the same places as common-song-title-missing
            /// Means: stands for the maker of the music when the file gives none
            /// Room: about 20 letters
            /// </summary>
            public static partial string ArtistNameMissing();

            /// <summary>
            /// Where: the same places as common-song-title-missing
            /// Means: stands for the maker of the chart when the file gives none
            /// Room: about 20 letters
            /// </summary>
            public static partial string MapperNameMissing();

            /// <summary>
            /// Where: music player in the header, at the start of the seek bar, and under the progress bar of the Music screen
            /// Means: the song's audio is still being opened
            /// Room: about 7 letters in the header player, one line; a longer text runs into the bar
            /// </summary>
            public static partial string AudioOpening();

            /// <summary>
            /// Where: large heading in the middle of an empty list on the Music screen and the Profile page, when a search or filter is the reason
            /// Means: no entry fits what was asked for
            /// Room: about 50 letters
            /// </summary>
            public static partial string SearchNoResults();

            // ---------------------------------------------------------------- ratings and judging rules

            /// <summary>
            /// Where: heading of the rating box under the details of a song in the key modes; column name of the table of plays on the Profile page
            /// Means: how hard a chart is, as a number
            /// Room: about 14 letters
            /// </summary>
            public static partial string ChartDifficulty();

            /// <summary>
            /// Where: large number of the Profile page's card, rows of highest rated plays, a tile of the results screen
            /// Means: a rating number with the short name of the game's own rating unit, RT
            /// Room: about 9 letters
            /// </summary>
            /// <param name="rating">with two decimals, such as 14.82</param>
            public static partial string RatingValue(string rating);

            /// <summary>
            /// Where: in place of a rating number: Song Select rows and rating box, results tile, Profile card and rows of plays
            /// Means: no rating can be worked out
            /// Room: about 9 letters in a row of plays
            /// </summary>
            public static partial string RatingMissing();

            /// <summary>
            /// Where: chips of saved plays, the replay badge, and the header button of the judging rules in the typing mode
            /// Means: the play was judged by the timing that the chart itself sets, as Rhythm Typer does
            /// Room: about 10 letters
            /// </summary>
            public static partial string ChartOwnRules();

            /// <summary>
            /// Where: tags of saved plays, the replay badge, the mod menu, the header button and panel of the judging rules, the right half of the switch on the results panels
            /// Means: short name of a level of Rhythm Judge, the game's own timing levels; level 7 is the one plays are compared at
            /// Room: about 3 characters
            /// </summary>
            /// <param name="level">a number from 1 to 13</param>
            public static partial string RhythmJudgeLevel(int level);

            /// <summary>
            /// Where: level buttons of the rules panel, tags of saved plays, the header button of the judging rules
            /// Means: short name of a judge level, the timing scale of Etterna
            /// Room: about 3 characters
            /// </summary>
            /// <param name="level">a number from 4 to 9</param>
            public static partial string JudgeLevel(int level);

            /// <summary>
            /// Where: header button and panel of the judging rules, tags of saved plays, level chips of the rulesets screen
            /// Means: an overall difficulty (OD, the number that sets how strict the timing is) and its value
            /// Room: about 8 letters
            /// </summary>
            /// <param name="od">a number, such as 8 or 8.5</param>
            public static partial string OdValue(string od);

            /// <summary>
            /// Where: panel of judging rules under the header button and on Song Select, in the typing mode; card above the list of the rulesets screen
            /// Means: the chosen Rhythm Judge level has no effect while a certain setting is on; the sentence names that setting, so the name must match settings-rhythm-typer-numbers
            /// Room: about 58 letters, one line
            /// </summary>
            public static partial string RhythmJudgeRulesUnused();

            /// <summary>
            /// Where: rulesets screen, details card under the name of an Etterna ruleset; rules panel on Song Select, above the level buttons
            /// Means: the scoring of Etterna, with its levels of judging J4 to J9
            /// Room: about 40 letters
            /// </summary>
            public static partial string EtternaScoringSummary();

            /// <summary>
            /// Where: left half of the two-part switch on the results panel of Song Select and on the results screen; also inside results-played-ruleset-trigger
            /// Means: stands for the rules a play was recorded under, when they have no name of their own
            /// Room: about 10 letters, one line
            /// </summary>
            public static partial string ShowRecordedResult();

            // ---------------------------------------------------------------- timing grades and accuracy

            /// <summary>
            /// Where: results screen heading, page of the skin editor, section of the ruleset editor, card and details line of the ruleset screens
            /// Means: the list of the timing grades that a single hit can get
            /// Room: about 16 letters. May be shown in capitals
            /// </summary>
            public static partial string JudgmentsHeading();

            /// <summary>
            /// Where: heading on the results screen, rows of the ruleset details and comparison, heading in the ruleset editor, column of the table of plays
            /// Means: the share of the possible score that the timing earned
            /// Room: about 14 letters. May be shown in capitals
            /// </summary>
            public static partial string HitAccuracy();

            /// <summary>
            /// Where: results list, rulesets that come with the game, timing bars and rules panel
            /// Means: name of timing grade 1 of 6, the closest. The capital and short forms in play.ftl must match it
            /// Room: about 10 letters, one line
            /// </summary>
            public static partial string FirstTier();

            /// <summary>
            /// Where: the same places as common-first-tier
            /// Means: name of timing grade 2 of 6. The capital and short forms in play.ftl must match it
            /// Room: about 12 letters, one line
            /// </summary>
            public static partial string SecondTier();

            /// <summary>
            /// Where: the same places as common-first-tier
            /// Means: name of timing grade 3 of 6. The capital and short forms in play.ftl must match it
            /// Room: about 12 letters, one line
            /// </summary>
            public static partial string ThirdTier();

            /// <summary>
            /// Where: the same places as common-first-tier
            /// Means: name of timing grade 4 of 6. The capital and short forms in play.ftl must match it
            /// Room: about 12 letters, one line
            /// </summary>
            public static partial string FourthTier();

            /// <summary>
            /// Where: the same places as common-first-tier
            /// Means: name of timing grade 5 of 6, the widest that still counts as a hit. The capital and short forms in play.ftl must match it
            /// Room: about 10 letters, one line
            /// </summary>
            public static partial string FifthTier();

            /// <summary>
            /// Where: the same places as common-first-tier
            /// Means: name of timing grade 6 of 6, no press in time. The capital and short forms in play.ftl must match it
            /// Room: about 12 letters, one line
            /// </summary>
            public static partial string SixthTier();

            /// <summary>
            /// Where: results screen, ruleset previews, and timing breakdowns under Official RT rules
            /// Means: the third hittable timing grade in Official Rhythm Typer, below Good and above Miss
            /// Room: about 10 letters, one line
            /// </summary>
            public static partial string OfficialOkTier();

            // ---------------------------------------------------------------- letter grades of a result

            /// <summary>
            /// Where: large on the results screen; score lists of Song Select; plays and the grade filter of the Profile page; grade names of the rulesets that come with the game
            /// Means: the best letter grade of the typing scale: full accuracy without a miss
            /// Room: 1 to 4 characters, drawn large in a fixed box
            /// </summary>
            public static partial string GradeFirst();

            /// <summary>
            /// Where: large on the results screen; score lists of Song Select; plays and the grade filter of the Profile page; grade names of the rulesets that come with the game
            /// Means: the letter grade below common-grade-first: very high accuracy without a miss
            /// Room: 1 to 4 characters, drawn large in a fixed box
            /// </summary>
            public static partial string GradeSecond();

            /// <summary>
            /// Where: large on the results screen; score lists of Song Select; plays and the grade filter of the Profile page; grade names of the rulesets that come with the game
            /// Means: the next letter grade down; both grade scales use it
            /// Room: 1 to 4 characters, drawn large in a fixed box
            /// </summary>
            public static partial string GradeThird();

            /// <summary>
            /// Where: large on the results screen; score lists of Song Select; plays and the grade filter of the Profile page; grade names of the rulesets that come with the game
            /// Means: the letter grade below common-grade-third; both grade scales use it
            /// Room: 1 to 4 characters, drawn large in a fixed box
            /// </summary>
            public static partial string GradeFourth();

            /// <summary>
            /// Where: large on the results screen; score lists of Song Select; plays and the grade filter of the Profile page; grade names of the rulesets that come with the game
            /// Means: the letter grade below common-grade-fourth; both grade scales use it
            /// Room: 1 to 4 characters, drawn large in a fixed box
            /// </summary>
            public static partial string GradeFifth();

            /// <summary>
            /// Where: large on the results screen; score lists of Song Select; plays and the grade filter of the Profile page; grade names of the rulesets that come with the game
            /// Means: the letter grade below common-grade-fifth; in the lane scale it is the lowest
            /// Room: 1 to 4 characters, drawn large in a fixed box
            /// </summary>
            public static partial string GradeSixth();

            /// <summary>
            /// Where: large on the results screen; score lists of Song Select; plays and the grade filter of the Profile page; grade names of the rulesets that come with the game
            /// Means: the lowest grade of the typing scale, for accuracy under 60 percent
            /// Room: 1 to 4 characters, drawn large in a fixed box
            /// </summary>
            public static partial string GradeFailed();

            /// <summary>
            /// Where: large on the results screen; score lists of Song Select; plays and the grade filter of the Profile page; grade names of the rulesets that come with the game
            /// Means: lane scale only: one step above common-grade-third
            /// Room: 1 to 4 characters, drawn large in a fixed box
            /// </summary>
            public static partial string GradeAboveThird();

            /// <summary>
            /// Where: large on the results screen; score lists of Song Select; plays and the grade filter of the Profile page; grade names of the rulesets that come with the game
            /// Means: lane scale only: two steps above common-grade-third
            /// Room: 1 to 4 characters, drawn large in a fixed box
            /// </summary>
            public static partial string GradeTwoAboveThird();

            /// <summary>
            /// Where: large on the results screen; score lists of Song Select; plays and the grade filter of the Profile page; grade names of the rulesets that come with the game
            /// Means: lane scale only: three steps above common-grade-third, the best of that scale
            /// Room: 1 to 4 characters, drawn large in a fixed box
            /// </summary>
            public static partial string GradeThreeAboveThird();

            // ---------------------------------------------------------------- clear awards

            /// <summary>
            /// Where: tile of the results screen in a recalculated view, award chips of the rulesets that come with the game, saved plays
            /// Means: the award for a play whose combo broke nine times at most. A short code that players of this kind of game know
            /// Room: about 5 letters
            /// </summary>
            public static partial string AwardFewBreaks();

            /// <summary>
            /// Where: the same places as common-award-few-breaks
            /// Means: the award for a play whose combo never broke
            /// Room: about 5 letters
            /// </summary>
            public static partial string AwardUnbroken();

            /// <summary>
            /// Where: the same places as common-award-few-breaks
            /// Means: the award for a play in which every hit got common-third-tier or better
            /// Room: about 5 letters
            /// </summary>
            public static partial string AwardTopThree();

            /// <summary>
            /// Where: the same places as common-award-few-breaks
            /// Means: the award for a play in which every hit got common-second-tier or better
            /// Room: about 5 letters
            /// </summary>
            public static partial string AwardTopTwo();

            /// <summary>
            /// Where: the same places as common-award-few-breaks
            /// Means: the award for a play in which every hit got common-first-tier
            /// Room: about 5 letters
            /// </summary>
            public static partial string AwardTopOnly();

            // ---------------------------------------------------------------- mods and notes

            /// <summary>
            /// Where: mod menu, name of one mod in its row; results screen, top right, in place of the date
            /// Means: the mode in which the game plays by itself
            /// Room: about 14 letters
            /// </summary>
            public static partial string AutomaticPlay();

            /// <summary>
            /// Where: choice of the scroll direction lists in settings and the skin editor, and caption of the drawn lane example
            /// Means: notes travel from the top of the screen to the bottom
            /// Room: about 14 letters
            /// </summary>
            public static partial string ScrollDown();

            /// <summary>
            /// Where: the same places as common-scroll-down
            /// Means: notes travel from the bottom of the screen to the top
            /// Room: about 14 letters
            /// </summary>
            public static partial string ScrollUp();

            /// <summary>
            /// Where: first choice of the list settings-mania-note-colours, second of skins-mania-note-colours
            /// Means: each Mania note takes the color of its lane
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string NoteColoursByLane();

            /// <summary>
            /// Where: second choice of the list settings-mania-note-colours, third of skins-mania-note-colours
            /// Means: each Mania note takes a color that shows where in the musical beat it lies
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string NoteColoursByBeat();

            /// <summary>
            /// Where: first choice of the lists settings-beat-rounding and skins-beat-rounding
            /// Means: a note takes the beat line closest to it
            /// Room: about 28 letters
            /// </summary>
            public static partial string BeatRoundingClosest();

            /// <summary>
            /// Where: second choice of the same lists
            /// Means: a note takes the next beat line in time
            /// Room: about 28 letters
            /// </summary>
            public static partial string BeatRoundingFollowing();

            /// <summary>
            /// Where: third choice of the same lists
            /// Means: beat lines are counted on the whole song's grid and not from neighbouring notes
            /// Room: about 28 letters
            /// </summary>
            public static partial string BeatRoundingSongGrid();

            // ---------------------------------------------------------------- values with units

            /// <summary>
            /// Where: accuracy figures, sliders for opacity and strength, grade limits and chart axes
            /// Means: a share of a hundred, and the number comes first: a number field takes the value to edit from the start
            /// Room: about 9 characters with the number
            /// </summary>
            /// <param name="value">such as 98.12</param>
            public static partial string PercentValue(string value);

            /// <summary>
            /// Where: results screen, sliders, number fields, summaries and chart axes
            /// Means: a time in thousandths of a second, and the number comes first: a number field takes the value to edit from the start
            /// Room: about 9 characters with the number
            /// </summary>
            /// <param name="value">a number</param>
            public static partial string TimeMilliseconds(string value);

            /// <summary>
            /// Where: size sliders of settings and the skin editor
            /// Means: how many times the normal size, and the number comes first: a number field takes the value to edit from the start
            /// Room: about 6 letters with the number
            /// </summary>
            /// <param name="value">a number</param>
            public static partial string FactorTimes(string value);

            /// <summary>
            /// Where: speed chip in the header of Song Select, speed button of the Music screen, speed filter and rows of plays on the Profile page
            /// Means: how many times faster than normal; the letter stands for a multiplication sign
            /// Room: about 6 letters
            /// </summary>
            /// <param name="speed">such as 1.25 or 1.00</param>
            public static partial string SpeedFactor(string speed);

            /// <summary>
            /// Where: results screen, saved plays in score lists and on the Profile page
            /// Means: the longest run of hits without a break
            /// Room: about 8 characters with the number
            /// </summary>
            /// <param name="count">such as 1,204</param>
            public static partial string ComboLength(int count);

            /// <summary>
            /// Where: beside sliders and number fields of settings and the skin editor
            /// Means: a distance in screen pixels, and the number comes first: a number field takes the value to edit from the start
            /// Room: about 9 characters with the number
            /// </summary>
            /// <param name="value">a number</param>
            public static partial string LengthPixels(string value);

            /// <summary>
            /// Where: number fields of the colour picker
            /// Means: an angle, used for the hue of a colour, and the number comes first: a number field takes the value to edit from the start
            /// Room: about 9 characters with the number
            /// </summary>
            /// <param name="value">a number</param>
            public static partial string AngleDegrees(string value);

            // ---------------------------------------------------------------- how long ago

            /// <summary>
            /// Where: saved plays in score lists, date column and rows of highest rated plays on the Profile page
            /// Means: the play carries no date that can be shown
            /// Room: about 14 letters
            /// </summary>
            public static partial string DateMissing();

            /// <summary>
            /// Where: score lists, profile, and inside results-finished-earlier
            /// Means: less than a minute old
            /// Room: about 12 letters
            /// </summary>
            public static partial string AgeSeconds();

            /// <summary>
            /// Where: the same places as common-age-seconds
            /// Means: less than an hour old, counted in minutes
            /// Room: about 10 letters
            /// </summary>
            /// <param name="minutes">1 to 59</param>
            public static partial string AgeMinutes(int minutes);

            /// <summary>
            /// Where: the same places as common-age-seconds
            /// Means: less than a day old, counted in hours
            /// Room: about 10 letters
            /// </summary>
            /// <param name="hours">1 to 23</param>
            public static partial string AgeHours(int hours);

            /// <summary>
            /// Where: the same places as common-age-seconds, and the date column of the Profile page
            /// Means: from the day before
            /// Room: about 12 letters
            /// </summary>
            public static partial string AgeOneDay();

            /// <summary>
            /// Where: the same places as common-age-seconds
            /// Means: two to six days old; anything older shows the date instead
            /// Room: about 10 letters
            /// </summary>
            /// <param name="days">2 to 6</param>
            public static partial string AgeDays(int days);

            // ---------------------------------------------------------------- readouts over any screen

            /// <summary>
            /// Where: bottom right corner of every screen, during a song too, if the player turned it on
            /// Means: pictures drawn per second and the time each one takes
            /// Room: about 22 letters, one line
            /// </summary>
            /// <param name="fps">such as 480</param>
            /// <param name="frame_time">such as 2.1</param>
            public static partial string FrameRate(string fps, string frame_time);

            /// <summary>
            /// Where: the same corner, with the detailed readout turned on
            /// Means: how often the game handles input and how often it draws, each with the time one round takes
            /// Room: about 70 letters, one line
            /// </summary>
            /// <param name="update_rate">such as 1000</param>
            /// <param name="update_time">such as 1.0</param>
            /// <param name="fps">such as 480</param>
            /// <param name="frame_time">such as 2.1</param>
            public static partial string ThreadReadout(string update_rate, string update_time, string fps, string frame_time);

            /// <summary>
            /// Where: volume control at the left edge, inside the large dial, under its number
            /// Means: all sound is switched off for now
            /// Room: about 8 letters, one line
            /// </summary>
            public static partial string SoundSilenced();

            // ---------------------------------------------------------------- colour picker: models and number fields

            /// <summary>
            /// Where: colour picker, list that chooses what the number fields hold
            /// Means: red, green and blue; a standard short name
            /// Room: about 5 letters
            /// </summary>
            public static partial string ColourModelRgb();

            /// <summary>
            /// Where: the same list
            /// Means: hue, saturation and lightness; a standard short name
            /// Room: about 5 letters
            /// </summary>
            public static partial string ColourModelHsl();

            /// <summary>
            /// Where: the same list
            /// Means: hue, saturation and brightness; a standard short name
            /// Room: about 5 letters
            /// </summary>
            public static partial string ColourModelHsb();

            /// <summary>
            /// Where: colour picker, beside a number field
            /// Means: how much red the colour holds
            /// Room: 1 or 2 letters
            /// </summary>
            public static partial string ChannelRed();

            /// <summary>
            /// Where: colour picker, beside a number field
            /// Means: how much green the colour holds
            /// Room: 1 or 2 letters
            /// </summary>
            public static partial string ChannelGreen();

            /// <summary>
            /// Where: colour picker, beside a number field
            /// Means: how much blue the colour holds; not the same as common-channel-brightness, which is written alike today
            /// Room: 1 or 2 letters
            /// </summary>
            public static partial string ChannelBlue();

            /// <summary>
            /// Where: colour picker, beside a number field
            /// Means: the position of the colour on the colour wheel
            /// Room: 1 or 2 letters
            /// </summary>
            public static partial string ChannelHue();

            /// <summary>
            /// Where: colour picker, beside a number field
            /// Means: how strong the colour is
            /// Room: 1 or 2 letters
            /// </summary>
            public static partial string ChannelSaturation();

            /// <summary>
            /// Where: colour picker, beside a number field
            /// Means: how close the colour is to white or black, in the second model
            /// Room: 1 or 2 letters
            /// </summary>
            public static partial string ChannelLightness();

            /// <summary>
            /// Where: colour picker, beside a number field
            /// Means: how bright the colour is, in the third model
            /// Room: 1 or 2 letters
            /// </summary>
            public static partial string ChannelBrightness();

            // ---------------------------------------------------------------- kinds of note patterns

            /// <summary>
            /// Where: bar names of the Profile page, and the line under the artist in the song details of Song Select
            /// Means: skill at long fast runs of single notes
            /// Room: about 12 letters; up to three with numbers share about 55 letters
            /// </summary>
            public static partial string PatternStream();

            /// <summary>
            /// Where: bar names of the Profile page, and the line under the artist in the song details of Song Select
            /// Means: skill at fast runs that have pairs of notes pressed together mixed in
            /// Room: about 12 letters; up to three with numbers share about 55 letters
            /// </summary>
            public static partial string PatternJumpstream();

            /// <summary>
            /// Where: bar names of the Profile page, and the line under the artist in the song details of Song Select
            /// Means: skill at fast runs that have groups of three notes pressed together mixed in
            /// Room: about 12 letters; up to three with numbers share about 55 letters
            /// </summary>
            public static partial string PatternHandstream();

            /// <summary>
            /// Where: bar names of the Profile page, and the line under the artist in the song details of Song Select
            /// Means: skill at keeping up hard play for a long time
            /// Room: about 12 letters; up to three with numbers share about 55 letters
            /// </summary>
            public static partial string PatternStamina();

            /// <summary>
            /// Where: bar names of the Profile page, and the line under the artist in the song details of Song Select
            /// Means: skill at hitting the same key many times in quick succession
            /// Room: about 12 letters; up to three with numbers share about 55 letters
            /// </summary>
            public static partial string PatternJack();

            /// <summary>
            /// Where: bar names of the Profile page, and the line under the artist in the song details of Song Select
            /// Means: skill at groups of notes pressed together over and over on the same keys
            /// Room: about 12 letters; up to three with numbers share about 55 letters
            /// </summary>
            public static partial string PatternChordjack();

            /// <summary>
            /// Where: bar names of the Profile page, and the line under the artist in the song details of Song Select
            /// Means: skill at awkward or irregular rhythms and shapes
            /// Room: about 12 letters; up to three with numbers share about 55 letters
            /// </summary>
            public static partial string PatternTechnical();

            /// <summary>
            /// Where: bar names of the Profile page, and the line under the artist in the song details of Song Select
            /// Means: skill at the turntable lane; only in modes that have one
            /// Room: about 12 letters; up to three with numbers share about 55 letters
            /// </summary>
            public static partial string PatternScratch();
        }
    }
}
