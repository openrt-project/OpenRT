using OpenRT.Localization;

namespace OpenRT
{
    public static partial class Texts
    {
        /// <summary>Rulesets, the ruleset editor and Compare (Resources/Texts/en/rulesets.ftl).</summary>
        public static partial class Rulesets
        {
            // ---------------------------------------------------------------- the rulesets screen: top bar and filters

            /// <summary>
            /// Where: rulesets screen, name of the screen in the top bar
            /// Means: the screen that lists the sets of scoring rules
            /// Room: about 16 letters, one line
            /// </summary>
            public static partial string ScreenTitle();

            /// <summary>
            /// Where: rulesets screen, top bar, after the screen's name
            /// Means: how many rulesets the current filter shows
            /// Room: about 20 letters, one line
            /// </summary>
            /// <param name="count">a number such as 12</param>
            public static partial string ListCount(int count);

            /// <summary>
            /// Where: rulesets screen, button in the top bar
            /// Means: asks for a ruleset file and adds it; .ruleset is the file ending and stays as written
            /// Room: about 20 letters, one line
            /// </summary>
            public static partial string AddFile();

            /// <summary>
            /// Where: rulesets screen, button in the top bar, button in the details card, and hint beside the C key
            /// Means: opens the screen that puts two rulesets side by side
            /// Room: about 16 letters, one line
            /// </summary>
            public static partial string CompareRulesets();

            /// <summary>
            /// Where: rulesets screen, first filter tab in the list at the left, also the heading of the list while it is chosen
            /// Means: the list shows every ruleset
            /// Room: about 24 letters, one line
            /// </summary>
            public static partial string FilterEverything();

            /// <summary>
            /// Where: rulesets screen, filter tab with a star, also the heading of the list
            /// Means: only rulesets the player marked with the star
            /// Room: about 20 letters, the star is drawn after it
            /// </summary>
            public static partial string FilterStarred();

            /// <summary>
            /// Where: rulesets screen, filter tab, heading of the list, and a small chip on each row
            /// Means: rulesets that come with the game
            /// Room: about 14 letters on the chip
            /// </summary>
            public static partial string SourceShipped();

            /// <summary>
            /// Where: rulesets screen, filter tab, heading of the list, chip on each row, and a value in the details card
            /// Means: rulesets the player made or added
            /// Room: about 14 letters on the chip
            /// </summary>
            public static partial string SourceOwn();

            // ---------------------------------------------------------------- the list of rulesets

            /// <summary>
            /// Where: rulesets screen, line under the heading of the list
            /// Means: the rulesets shipped with the game cannot be altered; a player makes a copy to alter one
            /// Room: about 90 letters, one line
            /// </summary>
            public static partial string ListExplanation();

            /// <summary>
            /// Where: rulesets screen, grey text in the empty search box above the list
            /// Means: typing narrows the list by the ruleset's name or its short badge
            /// Room: about 75 letters, one line
            /// </summary>
            public static partial string SearchBoxHint();

            /// <summary>
            /// Where: rulesets screen, card with a progress bar above the list while a file is being read
            /// Means: a ruleset file is being added right now
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string FileReading();

            /// <summary>
            /// Where: rulesets screen, middle of the empty list
            /// Means: the filter and search together leave nothing to show
            /// Room: about 75 letters, one line
            /// </summary>
            public static partial string ListEmpty();

            /// <summary>
            /// Where: rulesets screen, smaller line under rulesets-list-empty
            /// Means: two ways to get something into the list: add a file, or show rulesets-filter-everything; .ruleset is the file ending
            /// Room: about 90 letters, one line
            /// </summary>
            public static partial string ListEmptyAdvice();

            /// <summary>
            /// Where: rulesets screen, green chip on the row of the ruleset in use, and the label of the details button that would choose it when it is already in use
            /// Means: new plays are judged by this ruleset
            /// Room: about 10 letters on the chip
            /// </summary>
            public static partial string RulesetInUse();

            // ---------------------------------------------------------------- ranges of time around a note

            /// <summary>
            /// Where: second line of a ruleset row, the card headed rulesets-timing-windows in the editor, and the comparison table
            /// Means: the ruleset has no time range for a hit at all
            /// Room: about 40 letters
            /// </summary>
            public static partial string WindowsMissing();

            /// <summary>
            /// Where: the same places as rulesets-windows-missing
            /// Means: a window equally wide before and after the note
            /// Room: about 12 letters
            /// </summary>
            /// <param name="ms">a number such as 22.5</param>
            public static partial string WindowSymmetric(string ms);

            /// <summary>
            /// Where: the same places as rulesets-windows-missing
            /// Means: a window with different widths before and after the note
            /// Room: about 16 letters
            /// </summary>
            /// <param name="early">milliseconds before, such as 40</param>
            /// <param name="late">milliseconds after, such as 60</param>
            public static partial string WindowUneven(string early, string late);

            /// <summary>
            /// Where: the same places as rulesets-windows-missing
            /// Means: the range from the strictest window to the widest one
            /// Room: about 34 letters
            /// </summary>
            /// <param name="tightest">a rulesets-window-symmetric or rulesets-window-uneven text</param>
            /// <param name="widest">the same kind of text</param>
            public static partial string WindowSpan(string tightest, string widest);

            // ---------------------------------------------------------------- summaries of accuracy, long notes and mines

            /// <summary>
            /// Where: row of the list, details card, editor card and comparison table
            /// Means: accuracy follows a smooth curve over the timing error, at the named strictness
            /// Room: about 40 letters
            /// </summary>
            /// <param name="level">a level code such as J4 or R7</param>
            public static partial string AccuracyCurveSummary(string level);

            /// <summary>
            /// Where: the same places as rulesets-accuracy-curve-summary
            /// Means: an accuracy method the game does not recognise; should never show
            /// Room: about 40 letters
            /// </summary>
            public static partial string AccuracyUnrecognised();

            /// <summary>
            /// Where: details card and comparison table, row of rulesets-holds-label
            /// Means: a long note only has to stay held; releasing within the named time before its end is forgiven
            /// Room: about 42 letters
            /// </summary>
            /// <param name="ms">a number such as 100</param>
            public static partial string HoldsStaySummary(string ms);

            /// <summary>
            /// Where: the same places as rulesets-holds-stay-summary
            /// Means: letting a long note go too early costs a penalty; the named time is forgiven
            /// Room: about 42 letters
            /// </summary>
            /// <param name="ms">a number such as 100</param>
            public static partial string HoldsEarlyPenaltySummary(string ms);

            /// <summary>
            /// Where: details card and comparison table, row of rulesets-mines-label
            /// Means: mine notes count, with the named timing range around each
            /// Room: about 42 letters
            /// </summary>
            /// <param name="ms">a number such as 90</param>
            public static partial string MinesOnSummary(string ms);

            // ---------------------------------------------------------------- the right card of the rulesets screen

            /// <summary>
            /// Where: heading of the right card while nothing is selected, and the first heading inside the editor's first section
            /// Means: the basic facts about one ruleset
            /// Room: about 34 letters, one line
            /// </summary>
            public static partial string DetailsHeading();

            /// <summary>
            /// Where: rulesets screen, line under rulesets-details-heading
            /// Means: nothing is selected, so there is nothing to show; choosing a row lets the player look at it or change it
            /// Room: about 65 letters, one line
            /// </summary>
            public static partial string DetailsEmpty();

            /// <summary>
            /// Where: rulesets screen, details card, line under the name of a Rhythm Judge ruleset
            /// Means: this timing system was made for the game; its rules are fixed and no copy of it can be made
            /// Room: about 65 letters, one line, longer text is cut
            /// </summary>
            public static partial string RhythmJudgeExplanation();

            /// <summary>
            /// Where: rulesets screen, details card, line under the name of a shipped ruleset that has no description
            /// Means: a copy of it can be changed: how close hits must be, what each grade is worth, and the clear awards
            /// Room: about 65 letters, one line, longer text is cut
            /// </summary>
            public static partial string ShippedExplanation();

            /// <summary>
            /// Where: rulesets screen, details card, line under the name of a player's ruleset that has no description
            /// Means: the ruleset is a file in the game's folder for rulesets
            /// Room: about 65 letters, one line
            /// </summary>
            public static partial string OwnExplanation();

            /// <summary>
            /// Where: label above the timing bar in the details card, heading of the left card of the comparison screen, editor section in the list at the left and editor card
            /// Means: how close to the note a hit has to be for each grade
            /// Room: about 28 letters, one line
            /// </summary>
            public static partial string TimingWindows();

            /// <summary>
            /// Where: rulesets screen, details card and comparison table, name of a fact
            /// Means: which mode of play the ruleset is for
            /// Room: about 17 letters
            /// </summary>
            public static partial string ModeLabel();

            /// <summary>
            /// Where: rulesets screen, details card, name of a fact
            /// Means: whether the ruleset came with the game or from the player
            /// Room: about 17 letters
            /// </summary>
            public static partial string SourceLabel();

            /// <summary>
            /// Where: rulesets screen, details card, value of rulesets-source-label
            /// Means: it came with the game and cannot be changed
            /// Room: about 55 letters
            /// </summary>
            public static partial string SourceLocked();

            /// <summary>
            /// Where: details card fact, comparison table row, and a heading in the editor
            /// Means: the rules for long notes that are held down
            /// Room: about 17 letters
            /// </summary>
            public static partial string HoldsLabel();

            /// <summary>
            /// Where: details card fact, comparison table row, and a heading in the editor
            /// Means: the notes that must not be hit
            /// Room: about 17 letters
            /// </summary>
            public static partial string MinesLabel();

            /// <summary>
            /// Where: rulesets screen, details card, value of the judgments fact
            /// Means: how many timing grades, letter grades and clear awards the ruleset has
            /// Room: about 55 letters, one line
            /// </summary>
            /// <param name="tiers">a number such as 6</param>
            /// <param name="grades">a number such as 7</param>
            /// <param name="lamps">a number such as 5</param>
            public static partial string CountsFull(int tiers, int grades, int lamps);

            /// <summary>
            /// Where: editor, first section, small card for the timing grades
            /// Means: how many timing grades there are
            /// Room: about 40 letters
            /// </summary>
            /// <param name="tiers">a number such as 6</param>
            public static partial string CountsTiers(int tiers);

            /// <summary>
            /// Where: editor, first section, small card for letter grades and clear awards
            /// Means: how many of each there are
            /// Room: about 40 letters
            /// </summary>
            /// <param name="grades">a number such as 7</param>
            /// <param name="lamps">a number such as 5</param>
            public static partial string CountsRewards(int grades, int lamps);

            // ---------------------------------------------------------------- buttons of the details card

            /// <summary>
            /// Where: rulesets screen, upper left button of the details card, and hint beside Enter
            /// Means: makes the selected ruleset the one that judges new plays
            /// Room: about 26 letters
            /// </summary>
            public static partial string UseRuleset();

            /// <summary>
            /// Where: rulesets screen, button of the details card for a shipped ruleset
            /// Means: makes a copy and opens the editor on it, because the original cannot be changed
            /// Room: about 26 letters
            /// </summary>
            public static partial string CopyToEdit();

            /// <summary>
            /// Where: rulesets screen, button of the details card for a player's own ruleset
            /// Means: opens the editor on this ruleset
            /// Room: about 26 letters
            /// </summary>
            public static partial string EditRuleset();

            /// <summary>
            /// Where: rulesets screen, lower left button of the details card
            /// Means: makes a second, editable ruleset with the same rules, without opening it
            /// Room: about 16 letters
            /// </summary>
            public static partial string CopyRuleset();

            /// <summary>
            /// Where: rulesets screen, lower right button of the details card (greyed for shipped rulesets) and the red button of the confirm dialog
            /// Means: erases the player's ruleset file
            /// Room: about 16 letters
            /// </summary>
            public static partial string RemoveRuleset();

            // ---------------------------------------------------------------- key hints of the rulesets screen

            /// <summary>
            /// Where: rulesets screen, key hint strip, beside Ctrl+Tab
            /// Means: goes to the next filter tab
            /// Room: about 16 letters
            /// </summary>
            public static partial string ChangeFilter();

            /// <summary>
            /// Where: rulesets screen, key hint strip beside the up and down arrows; also the text of an empty picker on the comparison screen
            /// Means: choose one ruleset from the list
            /// Room: about 20 letters
            /// </summary>
            public static partial string ChooseRuleset();

            /// <summary>
            /// Where: rulesets screen, key hint strip, beside the E key
            /// Means: opens the editor, making a copy first when the ruleset came with the game
            /// Room: about 18 letters
            /// </summary>
            public static partial string EditOrCopy();

            // ---------------------------------------------------------------- messages on the rulesets screen

            /// <summary>
            /// Where: rulesets screen, card above the list, after a ruleset was chosen
            /// Means: the chosen ruleset now judges new plays of that mode
            /// Room: about 58 letters, one line, longer text is cut
            /// </summary>
            /// <param name="name">a ruleset's name</param>
            /// <param name="mode">common-lane-mode, common-typing-mode or rulesets-mode-target-any</param>
            public static partial string RulesetActivated(string name, string mode);

            /// <summary>
            /// Where: rulesets screen, card above the list
            /// Means: a copy was made; this is the copy's name
            /// Room: about 58 letters, one line
            /// </summary>
            /// <param name="name">a ruleset's name</param>
            public static partial string RulesetCopied(string name);

            /// <summary>
            /// Where: rulesets screen, card above the list, failure
            /// Means: the copy could not be written
            /// Room: about 58 letters, one line
            /// </summary>
            public static partial string CopyFailed();

            /// <summary>
            /// Where: rulesets screen, card above the list, when the copy or edit key is pressed on a Rhythm Judge ruleset
            /// Means: Rhythm Judge can be neither changed nor copied
            /// Room: about 58 letters, one line
            /// </summary>
            public static partial string RhythmJudgeLocked();

            /// <summary>
            /// Where: rulesets screen, card above the list, when the Delete key is pressed on a shipped ruleset
            /// Means: rulesets that come with the game stay
            /// Room: about 58 letters, one line
            /// </summary>
            public static partial string ShippedProtected();

            /// <summary>
            /// Where: rulesets screen, card above the list
            /// Means: the file was gone before the game tried to erase it
            /// Room: about 58 letters, one line
            /// </summary>
            public static partial string RulesetAlreadyGone();

            /// <summary>
            /// Where: rulesets screen, card above the list
            /// Means: the ruleset is gone now
            /// Room: about 58 letters, one line
            /// </summary>
            /// <param name="name">a ruleset's name</param>
            public static partial string RulesetRemoved(string name);

            /// <summary>
            /// Where: rulesets screen, card above the list, failure
            /// Means: the file could not be erased
            /// Room: about 58 letters, one line
            /// </summary>
            public static partial string RemoveFailed();

            /// <summary>
            /// Where: rulesets screen, card above the list, failure
            /// Means: the star of a ruleset (rulesets-filter-starred) could not be set or taken away: mostly a full disk or one that takes no changes
            /// Room: about 58 letters, one line
            /// </summary>
            public static partial string StarFailed();

            /// <summary>
            /// Where: rulesets screen, card above the list, failure
            /// Means: no file window exists on this system; the player can still drag a file with the ending .ruleset into the game, or put it in the folder that common-open-folder opens
            /// Room: about 58 letters, one line, longer text is cut today
            /// </summary>
            public static partial string FileWindowMissing();

            /// <summary>
            /// Where: rulesets screen, card above the list
            /// Means: the file was added under this name
            /// Room: about 58 letters, one line
            /// </summary>
            /// <param name="name">a ruleset's name</param>
            public static partial string RulesetAdded(string name);

            /// <summary>
            /// Where: rulesets screen, card above the list
            /// Means: the system was asked to show the folder for rulesets
            /// Room: about 58 letters, one line
            /// </summary>
            public static partial string FolderOpened();

            /// <summary>
            /// Where: rulesets screen, card above the list, failure
            /// Means: the folder for rulesets could not be created or shown
            /// Room: about 58 letters, one line
            /// </summary>
            public static partial string FolderFailed();

            /// <summary>
            /// Where: rulesets screen, card above the list, failure after adding a file
            /// Means: the chosen file does not exist
            /// Room: about 58 letters, one line
            /// </summary>
            public static partial string FileMissing();

            /// <summary>
            /// Where: the same card as rulesets-file-missing
            /// Means: the file holds nothing or is over the limit of 1 MB
            /// Room: about 58 letters, one line
            /// </summary>
            public static partial string FileSizeInvalid();

            /// <summary>
            /// Where: the same card as rulesets-file-missing
            /// Means: the chosen file only points to another file, which is refused
            /// Room: about 58 letters, one line
            /// </summary>
            public static partial string FileLinkRefused();

            /// <summary>
            /// Where: the same card as rulesets-file-missing
            /// Means: the location of the file is not accepted
            /// Room: about 58 letters, one line
            /// </summary>
            public static partial string FilePathRefused();

            /// <summary>
            /// Where: the same card as rulesets-file-missing
            /// Means: the file is damaged or not in the JSON data format; .ruleset is the file ending
            /// Room: about 58 letters, one line, longer text is cut today
            /// </summary>
            public static partial string FileUnreadable();

            /// <summary>
            /// Where: the same card as rulesets-file-missing
            /// Means: the file was read, but its rules break a limit, so nothing was added
            /// Room: about 58 letters, one line, longer text is cut today
            /// </summary>
            public static partial string FileValuesInvalid();

            /// <summary>
            /// Where: the same card as rulesets-file-missing
            /// Means: adding the file failed for any other reason
            /// Room: about 58 letters, one line
            /// </summary>
            public static partial string FileAddFailed();

            // ---------------------------------------------------------------- question before a ruleset is erased

            /// <summary>
            /// Where: rulesets screen, title of the dialog
            /// Means: asks whether the player's ruleset should be erased
            /// Room: about 50 letters, one line
            /// </summary>
            public static partial string ConfirmRemove();

            /// <summary>
            /// Where: first line of the dialog under rulesets-confirm-remove
            /// Means: names the ruleset whose file leaves the rulesets folder
            /// Room: about 75 letters, one line, longer text is cut
            /// </summary>
            /// <param name="name">a ruleset's name</param>
            public static partial string ConfirmRemoveDetail(string name);

            /// <summary>
            /// Where: second line of the same dialog
            /// Means: saved scores stay, and rulesets that come with the game are not touched
            /// Room: about 75 letters, one line, longer text is cut
            /// </summary>
            public static partial string ConfirmRemoveEffect();

            // ---------------------------------------------------------------- rulesets that come with the game

            /// <summary>
            /// Where: name of the shipped ruleset for the falling notes mode; rows, details, comparison and elsewhere
            /// Means: the game's own timing system at one level; Rhythm Judge is its name
            /// Room: about 35 letters
            /// </summary>
            /// <param name="level">a level code from R1 to R13</param>
            public static partial string NameRhythmJudgeLanes(string level);

            /// <summary>
            /// Where: name of the shipped ruleset for the typing mode
            /// Means: the same system as rulesets-name-rhythm-judge-lanes, for typing
            /// Room: about 35 letters
            /// </summary>
            /// <param name="level">a level code from R1 to R13</param>
            public static partial string NameRhythmJudgeTyping(string level);

            /// <summary>
            /// Where: name of a shipped ruleset
            /// Means: the scoring of the game Rhythm Typer at its usual strictness; a proper name
            /// Room: about 35 letters
            /// </summary>
            public static partial string NameTypingStandard();

            /// <summary>
            /// Where: name of the same ruleset at another strictness
            /// Means: the scoring of Rhythm Typer at a chosen level of judging
            /// Room: about 35 letters
            /// </summary>
            /// <param name="level">a level code from J5 to J9</param>
            public static partial string NameTypingJudged(string level);

            /// <summary>
            /// Where: name of the Official Rhythm Typer scoring preset at one overall difficulty
            /// Means: Rhythm Typer's own scoring rules at the given OD
            /// Room: about 35 letters
            /// </summary>
            /// <param name="od">a number from 0 to 10</param>
            public static partial string NameOfficialRt(string od);

            /// <summary>
            /// Where: name of the rulesets that come with the game that score like the game Etterna
            /// Means: Etterna's scoring at one level of judging; Etterna is a proper name
            /// Room: about 35 letters
            /// </summary>
            /// <param name="level">a level code from J4 to J9</param>
            public static partial string NameEtterna(string level);

            /// <summary>
            /// Where: name of the rulesets that come with the game that score like osu!mania
            /// Means: that game's scoring at one difficulty setting; osu!mania is a proper name
            /// Room: about 35 letters
            /// </summary>
            /// <param name="od">a number from 0 to 10</param>
            public static partial string NameOsumania(string od);

            /// <summary>
            /// Where: the same name when the hit time ranges were also stretched or shrunk
            /// Means: osu!mania scoring with a factor applied to all windows
            /// Room: about 35 letters
            /// </summary>
            /// <param name="od">a number from 0 to 10</param>
            /// <param name="scale">a factor such as 1.2</param>
            public static partial string NameOsumaniaScaled(string od, string scale);

            /// <summary>
            /// Where: small badge for the Rhythm Judge rulesets, on rows and with plays
            /// Means: whose rules these are, the game's own; at most 6 characters
            /// Room: 6 letters
            /// </summary>
            public static partial string BadgeRhythmJudge();

            /// <summary>
            /// Where: small badge for the Rhythm Typer scoring ruleset
            /// Means: its two-letter short form; at most 6 characters
            /// Room: 6 letters
            /// </summary>
            public static partial string BadgeTyping();

            /// <summary>
            /// Where: small badge for the Etterna rulesets
            /// Means: their two-letter short form; at most 6 characters
            /// Room: 6 letters
            /// </summary>
            public static partial string BadgeEtterna();

            /// <summary>
            /// Where: small badge for the osu!mania rulesets
            /// Means: their two-letter short form; at most 6 characters
            /// Room: 6 letters
            /// </summary>
            public static partial string BadgeOsumania();

            /// <summary>
            /// Where: small badge of a player's ruleset when neither a badge nor a name is set
            /// Means: a stand-in short form; at most 6 characters
            /// Room: 6 letters
            /// </summary>
            public static partial string BadgeFallback();

            /// <summary>
            /// Where: description of the Rhythm Judge rulesets; the list search reads it
            /// Means: the game's own timing system with thirteen levels, the first the most forgiving
            /// Room: about 65 letters
            /// </summary>
            public static partial string RhythmJudgeDescription();

            /// <summary>
            /// Where: rulesets screen, details card, under the name of the Rhythm Typer scoring ruleset
            /// Means: the usual scoring of Rhythm Typer
            /// Room: about 65 letters
            /// </summary>
            public static partial string TypingDescription();

            /// <summary>
            /// Where: rulesets screen and previews, description of the Official Rhythm Typer scoring preset
            /// Means: Rhythm Typer's own OD-based scoring rules
            /// Room: about 65 letters
            /// </summary>
            public static partial string OfficialRtDescription();

            /// <summary>
            /// Where: rulesets screen, details card, under the name of an osu!mania ruleset
            /// Means: the scoring of osu!mania, with difficulty settings 0 to 10
            /// Room: about 65 letters
            /// </summary>
            public static partial string OsumaniaDescription();

            /// <summary>
            /// Where: name given to a ruleset or a timing grade that was made by copying another
            /// Means: tells the copy apart from its original; it becomes part of the saved name
            /// Room: the whole name should stay under 32 letters for a timing grade, 64 for a ruleset
            /// </summary>
            /// <param name="name">the original's name</param>
            public static partial string CopiedName(string name);

            /// <summary>
            /// Where: name given to a copied timing grade that had no name
            /// Means: a copy of a nameless grade
            /// Room: about 32 letters
            /// </summary>
            public static partial string CopiedUnnamedTier();

            // ---------------------------------------------------------------- the comparison screen

            /// <summary>
            /// Where: comparison screen, name of the screen in the top bar
            /// Means: the screen that puts two rulesets side by side
            /// Room: about 30 letters
            /// </summary>
            public static partial string CompareTitle();

            /// <summary>
            /// Where: comparison screen, button in the top bar and hint beside the S key
            /// Means: the left and right ruleset change places
            /// Room: about 12 letters
            /// </summary>
            public static partial string ExchangeSides();

            /// <summary>
            /// Where: comparison screen, label left of the first picker
            /// Means: the first of the two rulesets compared
            /// Room: about 11 letters, one line
            /// </summary>
            public static partial string SideFirst();

            /// <summary>
            /// Where: comparison screen, label left of the second picker
            /// Means: the second of the two rulesets compared
            /// Room: about 11 letters, one line
            /// </summary>
            public static partial string SideSecond();

            /// <summary>
            /// Where: comparison screen, key hint strip, beside Tab
            /// Means: moves the keyboard to the other picker
            /// Room: about 16 letters
            /// </summary>
            public static partial string FocusOtherSide();

            /// <summary>
            /// Where: comparison screen, key hint strip, beside the up and down arrows
            /// Means: steps the focused picker to another ruleset
            /// Room: about 18 letters
            /// </summary>
            public static partial string StepRuleset();

            /// <summary>
            /// Where: comparison screen, line under rulesets-timing-windows
            /// Means: the two bars are drawn to one measure, so their widths can be compared
            /// Room: about 90 letters, one line
            /// </summary>
            public static partial string ScaleShared();

            /// <summary>
            /// Where: comparison screen, row of the table under the bars
            /// Means: the range of hit times of each ruleset
            /// Room: about 17 letters
            /// </summary>
            public static partial string WindowsShortLabel();

            /// <summary>
            /// Where: comparison screen, last row of the table
            /// Means: how many digits after the point accuracy is shown with
            /// Room: about 17 letters
            /// </summary>
            public static partial string DecimalsLabel();

            /// <summary>
            /// Where: comparison screen, heading of the right card
            /// Means: a chart of the accuracy a single hit earns for timing errors from 0 to 200 milliseconds
            /// Room: about 45 letters, one line
            /// </summary>
            public static partial string CurveHeading();

            /// <summary>
            /// Where: comparison screen, line under rulesets-curve-heading
            /// Means: the chart shows the score of one note against how far off the hit was
            /// Room: about 90 letters, one line
            /// </summary>
            public static partial string CurveExplanation();

            // ---------------------------------------------------------------- the ruleset editor: top bar, sections and hints

            /// <summary>
            /// Where: editor, name of the screen in the top bar
            /// Means: the screen that changes one of the player's rulesets
            /// Room: about 24 letters
            /// </summary>
            public static partial string EditorTitle();

            /// <summary>
            /// Where: editor, top bar, after the badge, when the ruleset's name field is empty
            /// Means: the ruleset has no name yet
            /// Room: about 40 letters
            /// </summary>
            public static partial string RulesetUnnamed();

            /// <summary>
            /// Where: editor, top bar, after the badge
            /// Means: there are edits that are not on disk yet
            /// Room: the added part about 12 letters
            /// </summary>
            /// <param name="name">a ruleset's name</param>
            public static partial string RulesetUnsaved(string name);

            /// <summary>
            /// Where: editor, button in the top bar
            /// Means: throws away every edit since the last save
            /// Room: about 12 letters
            /// </summary>
            public static partial string ResetChanges();

            /// <summary>
            /// Where: editor, first section in the list at the left and its heading
            /// Means: the basic facts and a summary of the other sections
            /// Room: about 28 letters
            /// </summary>
            public static partial string SummarySection();

            /// <summary>
            /// Where: editor, section in the list at the left, its heading, and a card in the first section
            /// Means: how hits become a score, and the rules for notes, long notes and mines
            /// Room: about 28 letters
            /// </summary>
            public static partial string ScoringSection();

            /// <summary>
            /// Where: editor, section in the list at the left, its heading, and a card in the first section
            /// Means: letter grades for a result and awards for clearing cleanly
            /// Room: about 28 letters
            /// </summary>
            public static partial string RewardsSection();

            /// <summary>
            /// Where: editor, line under the heading of the first section
            /// Means: the basic facts are edited here, and the cards lead to the other sections
            /// Room: about 110 letters, one line
            /// </summary>
            public static partial string SummaryExplanation();

            /// <summary>
            /// Where: editor, line under the heading of the timing grades section
            /// Means: each grade's name, color and whether it ends a combo are set here
            /// Room: about 110 letters, one line
            /// </summary>
            public static partial string JudgmentsExplanation();

            /// <summary>
            /// Where: editor, line under the heading of the section headed rulesets-timing-windows
            /// Means: the player gives, in milliseconds, how long before and after the note a press counts; a more forgiving grade can never be narrower than a harsher one
            /// Room: about 110 letters, one line
            /// </summary>
            public static partial string WindowsExplanation();

            /// <summary>
            /// Where: editor, line under the heading of the scoring section
            /// Means: what the section holds: the score method, which note a press takes, long notes and mines
            /// Room: about 110 letters, one line
            /// </summary>
            public static partial string ScoringExplanation();

            /// <summary>
            /// Where: editor, line under the heading of the grades and awards section
            /// Means: what the section holds: the letter grades and the clear awards
            /// Room: about 110 letters, one line
            /// </summary>
            public static partial string RewardsExplanation();

            /// <summary>
            /// Where: editor, key hint strip, beside the up and down arrows
            /// Means: moves the keyboard from one setting line to another
            /// Room: about 14 letters
            /// </summary>
            public static partial string ChooseRow();

            // ---------------------------------------------------------------- messages in the editor

            /// <summary>
            /// Where: editor, red card above the settings while something is wrong
            /// Means: how many problems block saving, followed by the first of them; with one problem only that problem shows
            /// Room: about 110 letters, one line, longer text is cut
            /// </summary>
            /// <param name="count">a number such as 3</param>
            /// <param name="issue">one of the problem sentences below</param>
            public static partial string IssuesSummary(int count, string issue);

            /// <summary>
            /// Where: editor, card above the settings
            /// Means: the edits are on disk now
            /// Room: about 110 letters, one line
            /// </summary>
            public static partial string ChangesSaved();

            /// <summary>
            /// Where: editor, card above the settings, failure
            /// Means: the file could not be written
            /// Room: about 110 letters, one line
            /// </summary>
            public static partial string SaveFailed();

            /// <summary>
            /// Where: editor, card above the settings
            /// Means: the edits since the last save are gone
            /// Room: about 110 letters, one line
            /// </summary>
            public static partial string ChangesReset();

            /// <summary>
            /// Where: editor, card above the settings, after rulesets-order-rewards was pressed
            /// Means: letter grades and awards are now in order from easiest to hardest
            /// Room: about 110 letters, one line
            /// </summary>
            public static partial string RewardsOrdered();

            // ---------------------------------------------------------------- question before leaving the editor

            /// <summary>
            /// Where: editor, title of the dialog shown when leaving with edits not on disk
            /// Means: asks whether to throw the edits away
            /// Room: about 50 letters, one line
            /// </summary>
            public static partial string ConfirmDrop();

            /// <summary>
            /// Where: first line of the dialog under rulesets-confirm-drop
            /// Means: some edits are not on disk
            /// Room: about 75 letters, one line
            /// </summary>
            public static partial string ConfirmDropState();

            /// <summary>
            /// Where: second line of the same dialog
            /// Means: asks whether to leave and lose them
            /// Room: about 75 letters, one line
            /// </summary>
            public static partial string ConfirmDropQuestion();

            /// <summary>
            /// Where: red button of the same dialog
            /// Means: leaves the editor and loses the edits
            /// Room: about 18 letters
            /// </summary>
            public static partial string DropChanges();

            /// <summary>
            /// Where: other button of the same dialog
            /// Means: closes the dialog and stays in the editor
            /// Room: about 18 letters
            /// </summary>
            public static partial string ContinueEditing();

            // ---------------------------------------------------------------- problems that block saving

            /// <summary>
            /// Where: inside the red card of rulesets-issues-summary; same for every entry of this group
            /// Means: a problem without further detail; should not happen
            /// Room: about 80 letters
            /// </summary>
            public static partial string SettingInvalid();

            /// <summary>
            /// Where: the red card
            /// Means: a problem the game has no sentence for
            /// Room: about 80 letters
            /// </summary>
            public static partial string SettingUnclear();

            /// <summary>
            /// Where: the red card
            /// Means: the name field is empty
            /// Room: about 80 letters
            /// </summary>
            public static partial string NameMissing();

            /// <summary>
            /// Where: the red card
            /// Means: the number of digits after the point is outside the allowed range
            /// Room: about 80 letters
            /// </summary>
            /// <param name="minimum">2</param>
            /// <param name="maximum">4</param>
            public static partial string DecimalsOutOfRange(int minimum, int maximum);

            /// <summary>
            /// Where: the red card
            /// Means: the chosen mode of play does not exist
            /// Room: about 80 letters
            /// </summary>
            public static partial string GameModeInvalid();

            /// <summary>
            /// Where: the red card
            /// Means: there are fewer timing grades than allowed
            /// Room: about 80 letters
            /// </summary>
            /// <param name="minimum">2</param>
            public static partial string TiersTooFew(int minimum);

            /// <summary>
            /// Where: the red card
            /// Means: a timing grade entry is absent from the file
            /// Room: about 80 letters
            /// </summary>
            public static partial string TierAbsent();

            /// <summary>
            /// Where: the red card
            /// Means: a timing grade has an empty name
            /// Room: about 80 letters
            /// </summary>
            public static partial string TierNameMissing();

            /// <summary>
            /// Where: the red card
            /// Means: a color is not a color code; #66E6FF is an example code and may stay
            /// Room: about 80 letters
            /// </summary>
            public static partial string ColourInvalid();

            /// <summary>
            /// Where: the red card
            /// Means: the time range of a grade reaches more than half a second before or after the note
            /// Room: about 80 letters
            /// </summary>
            public static partial string WindowsOutOfRange();

            /// <summary>
            /// Where: the red card
            /// Means: a looser grade has a narrower window than a stricter one
            /// Room: about 80 letters
            /// </summary>
            public static partial string WindowsOutOfOrder();

            /// <summary>
            /// Where: the red card
            /// Means: no timing grade can be hit at all
            /// Room: about 80 letters
            /// </summary>
            public static partial string WindowsAllMissing();

            /// <summary>
            /// Where: the red card
            /// Means: no method of scoring accuracy is set
            /// Room: about 80 letters
            /// </summary>
            public static partial string AccuracyModelMissing();

            /// <summary>
            /// Where: the red card
            /// Means: the list of point values and the list of timing grades differ in length
            /// Room: about 80 letters
            /// </summary>
            public static partial string WeightsCountWrong();

            /// <summary>
            /// Where: the red card
            /// Means: a point value is not a number
            /// Room: about 80 letters
            /// </summary>
            public static partial string WeightsNotNumbers();

            /// <summary>
            /// Where: the red card
            /// Means: no timing grade earns points
            /// Room: about 80 letters
            /// </summary>
            public static partial string WeightsNonePositive();

            /// <summary>
            /// Where: the red card
            /// Means: the curve's level of judging is outside the allowed range
            /// Room: about 80 letters
            /// </summary>
            /// <param name="minimum">4</param>
            /// <param name="maximum">9</param>
            public static partial string StrictnessOutOfRange(int minimum, int maximum);

            /// <summary>
            /// Where: the red card
            /// Means: no rule for which note a press takes
            /// Room: about 80 letters
            /// </summary>
            public static partial string NotePriorityInvalid();

            /// <summary>
            /// Where: the red card
            /// Means: the penalty for pressing with no note near points to a grade that does not exist
            /// Room: about 80 letters
            /// </summary>
            public static partial string StrayTierMissing();

            /// <summary>
            /// Where: the red card
            /// Means: no rule for long notes
            /// Room: about 80 letters
            /// </summary>
            public static partial string HoldRuleInvalid();

            /// <summary>
            /// Where: the red card
            /// Means: the forgiven time before the end of a long note is out of range
            /// Room: about 80 letters
            /// </summary>
            public static partial string AllowanceOutOfRange();

            /// <summary>
            /// Where: the red card
            /// Means: the file has more or fewer entries for letting go than it has timing grades
            /// Room: about 80 letters
            /// </summary>
            public static partial string ReleaseCountWrong();

            /// <summary>
            /// Where: the red card
            /// Means: a window for letting go of a long note reaches more than half a second
            /// Room: about 80 letters
            /// </summary>
            public static partial string ReleaseOutOfRange();

            /// <summary>
            /// Where: the red card
            /// Means: a looser release window is narrower than a stricter one
            /// Room: about 80 letters
            /// </summary>
            public static partial string ReleaseOutOfOrder();

            /// <summary>
            /// Where: the red card
            /// Means: release is judged, but no release window exists
            /// Room: about 80 letters
            /// </summary>
            public static partial string ReleaseAllMissing();

            /// <summary>
            /// Where: the red card
            /// Means: the grade given for letting go too early does not exist
            /// Room: about 80 letters
            /// </summary>
            public static partial string EarlyReleaseTierMissing();

            /// <summary>
            /// Where: the red card
            /// Means: the grade given for holding too long does not exist
            /// Room: about 80 letters
            /// </summary>
            public static partial string LateReleaseTierMissing();

            /// <summary>
            /// Where: the red card
            /// Means: the file lacks the block for mines
            /// Room: about 80 letters
            /// </summary>
            public static partial string MineSettingsMissing();

            /// <summary>
            /// Where: the red card
            /// Means: the timing range around a mine is out of range
            /// Room: about 80 letters
            /// </summary>
            public static partial string MineWindowRange();

            /// <summary>
            /// Where: the red card
            /// Means: hitting a mine would add points, which is not allowed
            /// Room: about 80 letters
            /// </summary>
            public static partial string MinePenaltyPositive();

            /// <summary>
            /// Where: the red card
            /// Means: a letter grade entry is absent from the file
            /// Room: about 80 letters
            /// </summary>
            public static partial string GradeAbsent();

            /// <summary>
            /// Where: the red card
            /// Means: a letter grade has an empty name
            /// Room: about 80 letters
            /// </summary>
            public static partial string GradeNameMissing();

            /// <summary>
            /// Where: the red card
            /// Means: the accuracy needed for a letter grade is below nothing or above the whole
            /// Room: about 80 letters
            /// </summary>
            public static partial string GradeLimitRange();

            /// <summary>
            /// Where: the red card
            /// Means: a clear award entry is absent from the file
            /// Room: about 80 letters
            /// </summary>
            public static partial string AwardAbsent();

            /// <summary>
            /// Where: the red card
            /// Means: a clear award has an empty name
            /// Room: about 80 letters
            /// </summary>
            public static partial string AwardNameMissing();

            /// <summary>
            /// Where: the red card
            /// Means: a clear award uses a condition that does not exist
            /// Room: about 80 letters
            /// </summary>
            public static partial string AwardRuleInvalid();

            /// <summary>
            /// Where: the red card
            /// Means: the allowed count of an award is below zero
            /// Room: about 80 letters
            /// </summary>
            public static partial string AwardLimitNegative();

            /// <summary>
            /// Where: the red card
            /// Means: an award points to a timing grade that does not exist
            /// Room: about 80 letters
            /// </summary>
            public static partial string AwardTierMissing();

            /// <summary>
            /// Where: the red card
            /// Means: the short badge is too long or holds characters that cannot be drawn
            /// Room: about 80 letters
            /// </summary>
            /// <param name="minimum">1</param>
            /// <param name="maximum">6</param>
            public static partial string ShortBadgeInvalid(int minimum, int maximum);

            /// <summary>
            /// Where: the red card
            /// Means: a level of judging has an empty or too long name
            /// Room: about 80 letters
            /// </summary>
            /// <param name="maximum">16</param>
            public static partial string LevelNameInvalid(int maximum);

            /// <summary>
            /// Where: the red card
            /// Means: the stretch factor of a level of judging is out of range
            /// Room: about 80 letters
            /// </summary>
            /// <param name="minimum">0.05</param>
            /// <param name="maximum">5</param>
            public static partial string LevelScaleRange(string minimum, string maximum);

            /// <summary>
            /// Where: the red card
            /// Means: two levels of judging share a name
            /// Room: about 80 letters
            /// </summary>
            public static partial string LevelNameRepeated();

            // ---------------------------------------------------------------- editor: basic facts

            /// <summary>
            /// Where: editor, first section, text field; the description sits under the name, the placeholder fills the empty field
            /// Means: the ruleset's name, at most 64 letters
            /// Room: name about 50 letters, description about 120, one line each
            /// </summary>
            public static partial string RulesetName();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-ruleset-name
            /// Means: says where the name shows
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(RulesetName), "description")]
            public static partial string RulesetNameDescription();

            /// <summary>
            /// Where: editor, grey text in the empty field of rulesets-ruleset-name
            /// Means: asks the player to type a name
            /// Room: about 50 letters, one line
            /// </summary>
            [TextPart(nameof(RulesetName), "placeholder")]
            public static partial string RulesetNamePlaceholder();

            /// <summary>
            /// Where: editor, first section, text field; also a fact in the details card of the rulesets screen
            /// Means: a badge of 1 to 6 characters, saved in capitals; an empty field uses one made from the name
            /// Room: name about 17 letters, description about 120
            /// </summary>
            public static partial string ShortBadge();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-short-badge
            /// Means: says that the badge may stay empty, how long it may be, and where it shows
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(ShortBadge), "description")]
            public static partial string ShortBadgeDescription();

            /// <summary>
            /// Where: editor, first section, text field
            /// Means: free text from the player about this ruleset, at most 160 characters, may stay empty
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string AboutField();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-about-field
            /// Means: says what to write there: how the ruleset scores
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(AboutField), "description")]
            public static partial string AboutFieldDescription();

            /// <summary>
            /// Where: editor, grey text in the empty field of rulesets-about-field
            /// Means: the field may stay empty
            /// Room: about 50 letters, one line
            /// </summary>
            [TextPart(nameof(AboutField), "placeholder")]
            public static partial string AboutFieldPlaceholder();

            /// <summary>
            /// Where: editor, first section, dropdown
            /// Means: picks whether the ruleset is used with falling notes, typing, or both; the choices are rulesets-mode-target-any, common-lane-mode and common-typing-mode
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string ModeTarget();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-mode-target
            /// Means: says that the choice sets the mode the ruleset is for
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(ModeTarget), "description")]
            public static partial string ModeTargetDescription();

            /// <summary>
            /// Where: choice of rulesets-mode-target; also the mode chip and fact for such a ruleset on the rulesets screen
            /// Means: the ruleset works in both kinds of play
            /// Room: about 14 letters on the chip
            /// </summary>
            public static partial string ModeTargetAny();

            /// <summary>
            /// Where: editor, first section, slider from 2 to 4
            /// Means: how many digits after the point accuracy is shown with
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string AccuracyDecimals();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-accuracy-decimals
            /// Means: says that the number sets the digits of accuracy figures
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(AccuracyDecimals), "description")]
            public static partial string AccuracyDecimalsDescription();

            // ---------------------------------------------------------------- editor: levels of judging

            /// <summary>
            /// Where: editor, first section, heading above the fields of the chosen level
            /// Means: which level is being edited, out of how many
            /// Room: about 50 letters
            /// </summary>
            /// <param name="number">such as 2</param>
            /// <param name="count">such as 6</param>
            public static partial string LevelHeading(int number, int count);

            /// <summary>
            /// Where: editor, field under rulesets-level-heading
            /// Means: what the level is called on its button, at most 16 characters; the first two examples are codes, the last is a word a player might pick
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string LevelLabel();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-level-label
            /// Means: says that the field names the level's button, with examples
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(LevelLabel), "description")]
            public static partial string LevelLabelDescription();

            /// <summary>
            /// Where: editor, grey text in the empty field of rulesets-level-label
            /// Means: asks the player to type the level's name
            /// Room: about 50 letters, one line
            /// </summary>
            [TextPart(nameof(LevelLabel), "placeholder")]
            public static partial string LevelLabelPlaceholder();

            /// <summary>
            /// Where: editor, slider under rulesets-level-heading, from 0.10 to 2.00
            /// Means: a factor that makes this level more forgiving above 1 and harder below 1
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string LevelScale();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-level-scale
            /// Means: says which windows the factor stretches
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(LevelScale), "description")]
            public static partial string LevelScaleDescription();

            /// <summary>
            /// Where: editor, value of rulesets-level-scale
            /// Means: how many times the normal window width
            /// Room: about 8 letters
            /// </summary>
            /// <param name="scale">a number such as 0.85</param>
            public static partial string LevelScaleValue(string scale);

            /// <summary>
            /// Where: editor, first section, label left of the row of level chips
            /// Means: the levels of judging of this ruleset
            /// Room: about 10 letters
            /// </summary>
            public static partial string LevelsLabel();

            /// <summary>
            /// Where: editor, button at the right of the level chips
            /// Means: makes one more level of judging
            /// Room: about 13 letters
            /// </summary>
            public static partial string AddLevel();

            /// <summary>
            /// Where: editor, in place of the level chips
            /// Means: the ruleset has no extra levels of judging, only its own values
            /// Room: about 40 letters
            /// </summary>
            public static partial string LevelsEmpty();

            /// <summary>
            /// Where: editor, first chip before the level chips
            /// Means: the ruleset's own values with no level applied
            /// Room: about 10 letters
            /// </summary>
            public static partial string LevelUnscaled();

            /// <summary>
            /// Where: editor, chip of one level of judging
            /// Means: the level's name and its stretch factor
            /// Room: about 16 letters
            /// </summary>
            /// <param name="label">the level's name, such as J6</param>
            /// <param name="scale">a number such as 0.85</param>
            public static partial string LevelChip(string label, string scale);

            /// <summary>
            /// Where: editor, section headed rulesets-timing-windows, label left of the level chips
            /// Means: the chips change which level the bar below shows
            /// Room: about 20 letters
            /// </summary>
            public static partial string ShownLevel();

            // ---------------------------------------------------------------- editor: timing grades

            /// <summary>
            /// Where: editor, timing grades section, heading above the fields
            /// Means: which grade is being edited, counted from the strictest
            /// Room: about 40 letters
            /// </summary>
            /// <param name="number">such as 2</param>
            /// <param name="count">such as 6</param>
            public static partial string TierHeading(int number, int count);

            /// <summary>
            /// Where: stands in for the name of a timing grade that has none, on chips, bars, rows and lists
            /// Means: the grade at this position
            /// Room: about 16 letters
            /// </summary>
            /// <param name="number">such as 2</param>
            public static partial string TierUnnamed(int number);

            /// <summary>
            /// Where: editor, name of a settings line when two timing grades share a name
            /// Means: the shared name followed by the grade's position
            /// Room: about 40 letters
            /// </summary>
            /// <param name="name">a grade's name</param>
            /// <param name="number">such as 3</param>
            public static partial string TierRepeated(string name, int number);

            /// <summary>
            /// Where: editor, timing grades section, text field
            /// Means: the word the player sees for this grade, at most 32 characters
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string TierName();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-tier-name
            /// Means: says where the grade's name shows
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(TierName), "description")]
            public static partial string TierNameDescription();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-tier-name, for the last timing grade in the list
            /// Means: says that this grade also counts the notes that were not hit, and that it cannot be removed
            /// Room: about 120 letters, one line
            /// </summary>
            public static partial string LastTierDescription();

            /// <summary>
            /// Where: editor, grey text in the empty field of rulesets-tier-name
            /// Means: asks the player to type the grade's name
            /// Room: about 50 letters, one line
            /// </summary>
            [TextPart(nameof(TierName), "placeholder")]
            public static partial string TierNamePlaceholder();

            /// <summary>
            /// Where: editor, timing grades section, color field
            /// Means: the grade's own tint everywhere the grade is drawn
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string TierColour();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-tier-colour
            /// Means: says where the color is used
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(TierColour), "description")]
            public static partial string TierColourDescription();

            /// <summary>
            /// Where: editor, timing grades section, switch
            /// Means: getting this grade ends the current combo
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string TierComboReset();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-tier-combo-reset
            /// Means: says what the switch does to the combo
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(TierComboReset), "description")]
            public static partial string TierComboResetDescription();

            /// <summary>
            /// Where: editor, timing grades section, switch
            /// Means: off makes the grade one that is only given when the note is not hit at all
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string TierWindowEnabled();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-tier-window-enabled
            /// Means: says when to switch it off
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(TierWindowEnabled), "description")]
            public static partial string TierWindowEnabledDescription();

            /// <summary>
            /// Where: editor, button at the right of the grade chips
            /// Means: adds a second copy of the selected timing grade right after it
            /// Room: about 13 letters
            /// </summary>
            public static partial string CopyTier();

            // ---------------------------------------------------------------- editor: how far off each grade reaches

            /// <summary>
            /// Where: editor, section headed rulesets-timing-windows, heading above the sliders
            /// Means: the sliders set how far before and after the note each grade reaches, in milliseconds
            /// Room: about 60 letters
            /// </summary>
            public static partial string WindowsHeading();

            /// <summary>
            /// Where: editor, line under the name of each grade's pair of sliders; the name of the line is the grade's name
            /// Means: the first slider is the time before the note, the second the time after it, from 0 to 500 milliseconds each
            /// Room: about 80 letters, one line
            /// </summary>
            public static partial string WindowSlidersExplanation();

            /// <summary>
            /// Where: editor, value of the second slider of a pair
            /// Means: a time after the note
            /// Room: about 9 letters
            /// </summary>
            /// <param name="ms">a number such as 45</param>
            public static partial string LateValue(string ms);

            // ---------------------------------------------------------------- editor: accuracy and note rules

            /// <summary>
            /// Where: editor, scoring section, dropdown
            /// Means: how hits turn into accuracy; its choices are the two entries below
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string AccuracyModel();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-accuracy-model
            /// Means: says what the two choices score by
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(AccuracyModel), "description")]
            public static partial string AccuracyModelDescription();

            /// <summary>
            /// Where: choice of rulesets-accuracy-model; also a summary on rows, cards and comparison
            /// Means: each timing grade is worth a fixed number of points
            /// Room: about 28 letters
            /// </summary>
            public static partial string AccuracyModelPoints();

            /// <summary>
            /// Where: choice of rulesets-accuracy-model
            /// Means: points fall smoothly as the hit gets further from the note
            /// Room: about 28 letters
            /// </summary>
            public static partial string AccuracyModelCurve();

            /// <summary>
            /// Where: editor, scoring section, slider from J4 to J9, shown with the curve method
            /// Means: how demanding the accuracy curve is; J4 is the usual level and J9 the hardest
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string CurveStrictness();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-curve-strictness
            /// Means: says what the level changes and how far it goes
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(CurveStrictness), "description")]
            public static partial string CurveStrictnessDescription();

            /// <summary>
            /// Where: editor, scoring section, one slider per timing grade from -500 to 500, shown with the point method
            /// Means: what a single press of that grade is worth. The name of the line holds the grade's name
            /// Room: name about 50 letters, description about 120
            /// </summary>
            /// <param name="tier">a timing grade's name</param>
            public static partial string TierWeight(string tier);

            /// <summary>
            /// Where: editor, the line under the name of rulesets-tier-weight
            /// Means: says that the slider gives the points of the grade
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(TierWeight), "description")]
            public static partial string TierWeightDescription();

            /// <summary>
            /// Where: editor, scoring section, heading
            /// Means: rules for how presses are matched to notes
            /// Room: about 40 letters
            /// </summary>
            public static partial string PressRulesHeading();

            /// <summary>
            /// Where: editor, scoring section, dropdown; its choices are the two entries below
            /// Means: settles whom a key stroke belongs to when notes in one column are very close
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string NotePriority();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-note-priority
            /// Means: says when the choice matters: two notes of one lane that overlap
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(NotePriority), "description")]
            public static partial string NotePriorityDescription();

            /// <summary>
            /// Where: choice of rulesets-note-priority
            /// Means: the older note gets the press and later ones wait until it is done
            /// Room: about 28 letters
            /// </summary>
            public static partial string NotePriorityOldest();

            /// <summary>
            /// Where: choice of rulesets-note-priority
            /// Means: the note closest in time gets the press
            /// Room: about 28 letters
            /// </summary>
            public static partial string NotePriorityClosest();

            /// <summary>
            /// Where: editor, scoring section, dropdown; choices are common-switch-off and every timing grade name
            /// Means: the grade given for a press while no note is close enough to hit
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string StrayPressPenalty();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-stray-press-penalty
            /// Means: says which presses are punished and that punishing them is a choice
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(StrayPressPenalty), "description")]
            public static partial string StrayPressPenaltyDescription();

            // ---------------------------------------------------------------- editor: long notes

            /// <summary>
            /// Where: editor, scoring section, dropdown under rulesets-holds-label; its choices are the three entries below
            /// Means: what a long note asks of the player after the first press
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string HoldStyle();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-hold-style
            /// Means: says what each of the three choices asks
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(HoldStyle), "description")]
            public static partial string HoldStyleDescription();

            /// <summary>
            /// Where: choice of rulesets-hold-style; also the fallback summary of long note rules
            /// Means: it is enough to stay pressed to the end
            /// Room: about 28 letters
            /// </summary>
            public static partial string HoldStyleStayDown();

            /// <summary>
            /// Where: choice of rulesets-hold-style; also a summary on details and comparison
            /// Means: letting go gets a timing grade of its own
            /// Room: about 28 letters
            /// </summary>
            public static partial string HoldStyleGradedRelease();

            /// <summary>
            /// Where: choice of rulesets-hold-style
            /// Means: only the first press is graded, and letting go early costs a penalty
            /// Room: about 28 letters
            /// </summary>
            public static partial string HoldStyleStartOnly();

            /// <summary>
            /// Where: editor, slider from 0 to 500 milliseconds
            /// Means: the time before the end of a long note in which letting go is forgiven
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string EarlyReleaseAllowance();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-early-release-allowance
            /// Means: says how early a long note may be let go
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(EarlyReleaseAllowance), "description")]
            public static partial string EarlyReleaseAllowanceDescription();

            /// <summary>
            /// Where: editor, dropdown of timing grade names
            /// Means: the grade given when a long note is let go too early
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string EarlyReleaseJudgment();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-early-release-judgment
            /// Means: says when the grade is given
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(EarlyReleaseJudgment), "description")]
            public static partial string EarlyReleaseJudgmentDescription();

            /// <summary>
            /// Where: editor, dropdown of timing grade names
            /// Means: the grade given when the key stays down too long
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string LateReleaseJudgment();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-late-release-judgment
            /// Means: says when the grade is given
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(LateReleaseJudgment), "description")]
            public static partial string LateReleaseJudgmentDescription();

            /// <summary>
            /// Where: editor, name of the pair of sliders for letting go, one per timing grade
            /// Means: the window for letting go at the end of a long note for that grade
            /// Room: about 50 letters
            /// </summary>
            /// <param name="tier">a timing grade's name, or rulesets-tier-repeated</param>
            public static partial string ReleaseRow(string tier);

            /// <summary>
            /// Where: editor, line under the name in rulesets-release-row
            /// Means: the sliders set the milliseconds before and after the end of a long note
            /// Room: about 80 letters, one line
            /// </summary>
            public static partial string ReleaseSlidersExplanation();

            // ---------------------------------------------------------------- editor: mines

            /// <summary>
            /// Where: editor, scoring section, switch under rulesets-mines-label
            /// Means: pressing a lane while a mine is close counts against the player
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string MinesEnabled();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-mines-enabled
            /// Means: says when a mine counts
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(MinesEnabled), "description")]
            public static partial string MinesEnabledDescription();

            /// <summary>
            /// Where: editor, slider from 0 to 500 milliseconds
            /// Means: how close in time to a mine a press sets it off
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string MineWindow();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-mine-window
            /// Means: says what the time range around a mine does
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(MineWindow), "description")]
            public static partial string MineWindowDescription();

            /// <summary>
            /// Where: editor, slider from -500 to 0
            /// Means: what setting off a mine costs; the number is never positive
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string MinePenalty();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-mine-penalty
            /// Means: says that the points are taken away, so the number is zero or below
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(MinePenalty), "description")]
            public static partial string MinePenaltyDescription();

            /// <summary>
            /// Where: editor, switch
            /// Means: setting off a mine ends the current combo
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string MineComboReset();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-mine-combo-reset
            /// Means: says what the switch does to the combo
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(MineComboReset), "description")]
            public static partial string MineComboResetDescription();

            // ---------------------------------------------------------------- editor: letter grades

            /// <summary>
            /// Where: editor, grades section, label left of the grade chips
            /// Means: the letter grades of the ruleset
            /// Room: about 8 letters
            /// </summary>
            public static partial string GradesLabel();

            /// <summary>
            /// Where: editor, button right of the grade chips
            /// Means: makes one more letter grade
            /// Room: about 9 letters
            /// </summary>
            public static partial string AddGrade();

            /// <summary>
            /// Where: editor, button at the far right of the grade chips
            /// Means: puts letter grades and awards in order from easiest to hardest
            /// Room: about 15 letters
            /// </summary>
            public static partial string OrderRewards();

            /// <summary>
            /// Where: editor, heading above the fields of the chosen letter grade
            /// Means: which letter grade is being edited, out of how many
            /// Room: about 50 letters
            /// </summary>
            /// <param name="number">such as 2</param>
            /// <param name="count">such as 7</param>
            public static partial string GradeHeading(int number, int count);

            /// <summary>
            /// Where: editor, text field
            /// Means: the letters that stand for this grade after a play, at most 16 characters
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string GradeName();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-grade-name
            /// Means: says where the grade shows
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(GradeName), "description")]
            public static partial string GradeNameDescription();

            /// <summary>
            /// Where: editor, grey text in the empty field of rulesets-grade-name
            /// Means: asks the player to type the grade's name
            /// Room: about 50 letters, one line
            /// </summary>
            [TextPart(nameof(GradeName), "placeholder")]
            public static partial string GradeNamePlaceholder();

            /// <summary>
            /// Where: editor, slider from 0 to 100 percent
            /// Means: the score a result needs at least to get this letter
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string GradeMinimum();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-grade-minimum
            /// Means: says that the number is the least accuracy that earns the grade
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(GradeMinimum), "description")]
            public static partial string GradeMinimumDescription();

            /// <summary>
            /// Where: editor, color field
            /// Means: the tint of this letter on screen
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string GradeColour();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-grade-colour
            /// Means: says where the color is used
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(GradeColour), "description")]
            public static partial string GradeColourDescription();

            // ---------------------------------------------------------------- editor: clear awards

            /// <summary>
            /// Where: editor, grades section, label left of the award chips
            /// Means: the awards for clearing a song cleanly; each is a small colored mark
            /// Room: about 8 letters
            /// </summary>
            public static partial string AwardsLabel();

            /// <summary>
            /// Where: editor, button right of the award chips
            /// Means: makes one more clear award
            /// Room: about 9 letters
            /// </summary>
            public static partial string AddAward();

            /// <summary>
            /// Where: editor, heading above the fields of the chosen award
            /// Means: which award is being edited, out of how many
            /// Room: about 50 letters
            /// </summary>
            /// <param name="number">such as 2</param>
            /// <param name="count">such as 5</param>
            public static partial string AwardHeading(int number, int count);

            /// <summary>
            /// Where: editor, text field
            /// Means: the award's short code, at most 16 characters; the examples are common-award-unbroken, common-award-top-three and common-award-top-two
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string AwardName();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-award-name
            /// Means: says that the field is the award's short code, with examples
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(AwardName), "description")]
            public static partial string AwardNameDescription();

            /// <summary>
            /// Where: editor, grey text in the empty field of rulesets-award-name
            /// Means: asks the player to type the award's name
            /// Room: about 50 letters, one line
            /// </summary>
            [TextPart(nameof(AwardName), "placeholder")]
            public static partial string AwardNamePlaceholder();

            /// <summary>
            /// Where: editor, dropdown; its choices are the two entries below
            /// Means: what is counted to decide whether the award is earned
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string AwardRule();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-award-rule
            /// Means: says what each of the two choices counts
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(AwardRule), "description")]
            public static partial string AwardRuleDescription();

            /// <summary>
            /// Where: choice of rulesets-award-rule
            /// Means: counts how often the combo was lost
            /// Room: about 28 letters
            /// </summary>
            public static partial string AwardRuleBreaks();

            /// <summary>
            /// Where: choice of rulesets-award-rule
            /// Means: counts how many notes got the chosen grade or one below it
            /// Room: about 28 letters
            /// </summary>
            public static partial string AwardRuleTier();

            /// <summary>
            /// Where: editor, slider from 0 to 100
            /// Means: the limit for what rulesets-award-rule counts before the award is lost
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string AwardLimit();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-award-limit
            /// Means: says what the number is the highest count of
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(AwardLimit), "description")]
            public static partial string AwardLimitDescription();

            /// <summary>
            /// Where: editor, dropdown of timing grade names, shown for rulesets-award-rule-tier
            /// Means: the grade from which hits are counted, worse ones included
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string AwardTier();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-award-tier
            /// Means: says when the chosen grade is used
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(AwardTier), "description")]
            public static partial string AwardTierDescription();

            /// <summary>
            /// Where: editor, color field
            /// Means: color of the award's mark
            /// Room: name about 50 letters, description about 120
            /// </summary>
            public static partial string AwardColour();

            /// <summary>
            /// Where: editor, the line under the name of rulesets-award-colour
            /// Means: says where the color is used
            /// Room: about 120 letters, one line
            /// </summary>
            [TextPart(nameof(AwardColour), "description")]
            public static partial string AwardColourDescription();
        }
    }
}
