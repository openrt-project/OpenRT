using OpenRT.Localization;

namespace OpenRT
{
    public static partial class Texts
    {
        /// <summary>Skins and the skin editor (Resources/Texts/en/skins.ftl).</summary>
        public static partial class Skins
        {
            // ---------------------------------------------------------------- adding a skin

            /// <summary>
            /// Where: top bar button of the skin editor in the falling notes mode
            /// Means: asks for a skin file and adds it
            /// Room: about 16 letters in the top bar
            /// </summary>
            public static partial string AddLaneSkin();

            // ---------------------------------------------------------------- the skin editor: top bar, buttons and hints

            /// <summary>
            /// Where: skin editor, name of the screen in the top bar; the skin's own name follows it
            /// Means: the screen that changes how a skin looks and sounds
            /// Room: about 20 letters
            /// </summary>
            public static partial string EditorTitle();

            /// <summary>
            /// Where: skin editor, top bar button in the typing mode
            /// Means: asks for a skin file and adds it; .rts is a file ending
            /// Room: about 16 letters
            /// </summary>
            public static partial string AddTypingSkin();

            /// <summary>
            /// Where: skin editor, highlighted top bar button in the typing mode
            /// Means: writes the skin as one file to the exports folder; .rts is a file ending
            /// Room: about 16 letters
            /// </summary>
            public static partial string SaveTypingCopy();

            /// <summary>
            /// Where: skin editor, highlighted top bar button in the falling notes mode
            /// Means: the same as skins-save-typing-copy with the game's own file ending .orts
            /// Room: about 16 letters
            /// </summary>
            public static partial string SaveLaneCopy();

            /// <summary>
            /// Where: skin editor, button at the bottom of the list at the left, and title of the dialog it opens
            /// Means: goes back to an earlier saved state of the skin
            /// Room: about 30 letters
            /// </summary>
            public static partial string ReturnToBackup();

            /// <summary>
            /// Where: skin editor, lowest button of the list at the left
            /// Means: puts every setting of the skin back to how a new skin has it, after a question
            /// Room: about 30 letters
            /// </summary>
            public static partial string ResetAllSettings();

            /// <summary>
            /// Where: skin editor, key hint strip, beside Ctrl+Y
            /// Means: applies again the change that was just taken back
            /// Room: about 10 letters
            /// </summary>
            public static partial string RepeatUndoneChange();

            // ---------------------------------------------------------------- pages of the skin editor

            /// <summary>
            /// Where: list at the left and heading of the page about how keys look
            /// Means: shape, colors and size of the keys
            /// Room: about 28 letters
            /// </summary>
            public static partial string KeysPage();

            /// <summary>
            /// Where: list at the left and heading
            /// Means: the letters drawn on the keys
            /// Room: about 28 letters
            /// </summary>
            public static partial string LabelsPage();

            /// <summary>
            /// Where: list at the left and heading
            /// Means: how notes, long notes and hit effects look
            /// Room: about 28 letters
            /// </summary>
            public static partial string NotesEffectsPage();

            /// <summary>
            /// Where: list at the left and heading
            /// Means: extra colors for notes that arrive together or by their place in the beat
            /// Room: about 28 letters
            /// </summary>
            public static partial string NoteColouringPage();

            /// <summary>
            /// Where: list at the left and heading
            /// Means: the box with the text the player types in the typing mode
            /// Room: about 28 letters
            /// </summary>
            public static partial string TypingPage();

            /// <summary>
            /// Where: list at the left and heading
            /// Means: colors set for single keys on a drawn keyboard
            /// Room: about 28 letters
            /// </summary>
            public static partial string KeyColoursPage();

            /// <summary>
            /// Where: list at the left and heading
            /// Means: the skin's general audio files
            /// Room: about 28 letters
            /// </summary>
            public static partial string SoundsPage();

            /// <summary>
            /// Where: list at the left and heading
            /// Means: the audio played when a note is hit, by sound set and kind
            /// Room: about 28 letters
            /// </summary>
            public static partial string HitsoundsPage();

            /// <summary>
            /// Where: list at the left and heading, falling notes mode
            /// Means: the field the notes travel over and the direction they move
            /// Room: about 28 letters
            /// </summary>
            public static partial string PlayfieldPage();

            /// <summary>
            /// Where: list at the left and heading, falling notes mode
            /// Means: the color of each lane, including turntable lanes
            /// Room: about 28 letters
            /// </summary>
            public static partial string LaneColoursPage();

            /// <summary>
            /// Where: list at the left and heading, falling notes mode
            /// Means: how notes and the hit targets at the judgment line look
            /// Room: about 28 letters
            /// </summary>
            public static partial string NotesPage();

            // ---------------------------------------------------------------- messages of the skin editor

            /// <summary>
            /// Where: skin editor, green card above the settings after an export
            /// Means: the file was written to the exports folder
            /// Room: about 80 letters, one line, longer text is cut
            /// </summary>
            /// <param name="file">a file name such as my-skin.rts</param>
            public static partial string CopySaved(string file);

            /// <summary>
            /// Where: skin editor, red card above the settings after a chosen file turned out unusable
            /// Means: the chosen file is no usable skin; a usable one holds a file named skin.json
            /// Room: about 80 letters, one line
            /// </summary>
            public static partial string LoadFailed();

            /// <summary>
            /// Where: skin editor, red card above the settings
            /// Means: the chosen earlier state could not be read, and the skin stays as it is
            /// Room: about 80 letters, one line
            /// </summary>
            public static partial string BackupReturnFailed();

            /// <summary>
            /// Where: skin editor, card with a progress bar while a chosen file is being read; today only the design gallery shows it
            /// Means: the named file is being read
            /// Room: about 80 letters, one line
            /// </summary>
            /// <param name="file">a file name such as my-skin.rts</param>
            public static partial string FileReading(string file);

            // ---------------------------------------------------------------- questions and dialogs of the skin editor

            /// <summary>
            /// Where: title of the dialog after skins-reset-all-settings
            /// Means: asks whether to put the skin's settings back to how a new skin has them
            /// Room: about 50 letters, one line
            /// </summary>
            public static partial string ConfirmReset();

            /// <summary>
            /// Where: first line of the dialog skins-confirm-reset
            /// Means: what the reset affects: keys, the letters on them, and notes
            /// Room: about 80 letters, one line, longer text is cut
            /// </summary>
            public static partial string ConfirmResetScope();

            /// <summary>
            /// Where: second line of the same dialog
            /// Means: what was chosen for single keys, and the skin's files, are left alone; Ctrl+Z takes the reset back
            /// Room: about 80 letters, one line, longer text is cut
            /// </summary>
            public static partial string ConfirmResetKept();

            /// <summary>
            /// Where: button of the same dialog that does it
            /// Means: carries out the reset
            /// Room: about 18 letters
            /// </summary>
            public static partial string ResetSkin();

            /// <summary>
            /// Where: title of the dialog after skins-use-shared-colours
            /// Means: asks whether all keys should use one set of colors instead of their own
            /// Room: about 55 letters, one line
            /// </summary>
            public static partial string ConfirmUseSharedColours();

            /// <summary>
            /// Where: first line of the dialog skins-confirm-use-shared-colours
            /// Means: the per-key choices are no longer drawn but are still saved
            /// Room: about 80 letters, one line, longer text is cut
            /// </summary>
            public static partial string ConfirmSharedEffect();

            /// <summary>
            /// Where: title of the dialog after skins-use-own-colours
            /// Means: asks whether each key should use its own colors
            /// Room: about 55 letters, one line
            /// </summary>
            public static partial string ConfirmUseOwnColours();

            /// <summary>
            /// Where: first line of the dialog skins-confirm-use-own-colours
            /// Means: the shared key color is no longer drawn and is taken out of the skin file
            /// Room: about 80 letters, one line, longer text is cut
            /// </summary>
            public static partial string ConfirmOwnEffect();

            /// <summary>
            /// Where: last line of both color dialogs
            /// Means: Ctrl+Z takes the change back
            /// Room: about 80 letters, one line
            /// </summary>
            public static partial string ConfirmColoursUndoable();

            /// <summary>
            /// Where: button of both color dialogs that does it
            /// Means: changes the way keys get their colors
            /// Room: about 18 letters
            /// </summary>
            public static partial string ChangeKeyColouring();

            /// <summary>
            /// Where: dialog skins-return-to-backup, when there is nothing to list
            /// Means: the skin has no earlier saved state
            /// Room: about 80 letters, one line
            /// </summary>
            public static partial string BackupsEmpty();

            /// <summary>
            /// Where: dialog skins-return-to-backup, line above the list of dates
            /// Means: asks the player to pick one saved state from the list
            /// Room: about 80 letters, one line
            /// </summary>
            public static partial string BackupPrompt();

            /// <summary>
            /// Where: button of that dialog that takes the highlighted date
            /// Means: goes on to the question skins-confirm-return
            /// Room: about 18 letters
            /// </summary>
            public static partial string UseBackup();

            /// <summary>
            /// Where: title of the dialog after a saved state was picked
            /// Means: asks whether to go back to it
            /// Room: about 55 letters, one line
            /// </summary>
            public static partial string ConfirmReturn();

            /// <summary>
            /// Where: first line of the dialog skins-confirm-return
            /// Means: the skin will be as it was at that moment
            /// Room: about 80 letters, one line
            /// </summary>
            /// <param name="date">date and time such as 2030-01-02 14:05:09</param>
            public static partial string ConfirmReturnEffect(string date);

            /// <summary>
            /// Where: second line of the same dialog
            /// Means: Ctrl+Z takes it back
            /// Room: about 80 letters, one line
            /// </summary>
            public static partial string ConfirmReturnUndoable();

            /// <summary>
            /// Where: button of the same dialog that does it
            /// Means: puts the chosen saved state back
            /// Room: about 18 letters
            /// </summary>
            public static partial string ReturnSkin();

            // ---------------------------------------------------------------- the page about how keys look

            /// <summary>
            /// Where: page skins-keys-page, color field
            /// Means: fill color of every key; greyed when keys have their own colors
            /// Room: about 35 letters
            /// </summary>
            public static partial string KeyColour();

            /// <summary>
            /// Where: page skins-keys-page, slider 0 to 100 percent in steps of 10
            /// Means: how solid the key fill is
            /// Room: about 35 letters
            /// </summary>
            public static partial string KeyOpacity();

            /// <summary>
            /// Where: page skins-keys-page, color field
            /// Means: color of the line around each key
            /// Room: about 35 letters
            /// </summary>
            public static partial string BorderColour();

            /// <summary>
            /// Where: page skins-keys-page, slider 0 to 10
            /// Means: width of the line around each key
            /// Room: about 35 letters
            /// </summary>
            public static partial string BorderThickness();

            /// <summary>
            /// Where: page skins-keys-page, color field
            /// Means: fill color of a key while it is held down
            /// Room: about 35 letters
            /// </summary>
            public static partial string PressedColour();

            /// <summary>
            /// Where: page skins-keys-page, slider 0 to 100 percent
            /// Means: how solid the fill of a held key is
            /// Room: about 35 letters
            /// </summary>
            public static partial string PressedOpacity();

            /// <summary>
            /// Where: page skins-keys-page, value of skins-pressed-opacity at zero
            /// Means: a held key shows no change of fill
            /// Room: about 10 letters
            /// </summary>
            public static partial string PressedOpacityZero();

            /// <summary>
            /// Where: page skins-keys-page, last line, with a button; the line under the name is one of the two, depending on the skin
            /// Means: whether all keys share one set of colors (first line) or each key has its own, set on the page skins-key-colours-page (second line)
            /// Room: name about 35 letters, description about 80
            /// </summary>
            public static partial string KeyLook();

            /// <summary>
            /// Where: line under skins-key-look while all keys share one set of colors
            /// Means: the colors of this page go for every key
            /// Room: about 80 letters, one line
            /// </summary>
            [TextPart(nameof(KeyLook), "description-shared")]
            public static partial string KeyLookDescriptionShared();

            /// <summary>
            /// Where: line under skins-key-look while each key has its own colors
            /// Means: the colors come from the page skins-key-colours-page
            /// Room: about 80 letters, one line
            /// </summary>
            [TextPart(nameof(KeyLook), "description-own")]
            public static partial string KeyLookDescriptionOwn();

            /// <summary>
            /// Where: button of skins-key-look while all keys share colors
            /// Means: changes to one set of colors for each key, after a question
            /// Room: about 28 letters
            /// </summary>
            public static partial string UseOwnColours();

            /// <summary>
            /// Where: button of skins-key-look while each key has its own colors
            /// Means: changes to one set of colors shared by all keys, after a question
            /// Room: about 28 letters
            /// </summary>
            public static partial string UseSharedColours();

            /// <summary>
            /// Where: line under a greyed setting that needs shared key colors
            /// Means: this skin colors each key separately; change them on the page skins-key-colours-page
            /// Room: about 80 letters, one line
            /// </summary>
            public static partial string OwnColoursActive();

            /// <summary>
            /// Where: line under a greyed setting on the page skins-key-colours-page
            /// Means: this skin uses shared key colors; change them on the page skins-keys-page
            /// Room: about 80 letters, one line
            /// </summary>
            public static partial string SharedColoursActive();

            /// <summary>
            /// Where: line under a skin-wide color when keys have their own colors
            /// Means: this value is the fallback for keys left untouched on the page skins-key-colours-page
            /// Room: about 80 letters, one line
            /// </summary>
            public static partial string ColourFallbackNote();

            /// <summary>
            /// Where: line under a skin setting that also exists on the Settings panel
            /// Means: while this skin is in use, its value wins over the player's own
            /// Room: about 70 letters, one line
            /// </summary>
            /// <param name="setting">the name of the matching switch or list on the Settings panel, taken from the settings file</param>
            public static partial string SettingOverridden(string setting);

            /// <summary>
            /// Where: line under skins-together-note-colour and skins-together-note-opacity
            /// Means: while this skin is in use, its color wins over the player's color for notes that arrive together; the name inside has to match that setting in the settings file
            /// Room: about 80 letters, one line
            /// </summary>
            public static partial string TogetherColourOverridden();

            /// <summary>
            /// Where: line under a typing box setting the skin does not set yet
            /// Means: the value comes from the light or dark menu look until the player changes it here
            /// Room: about 80 letters, one line
            /// </summary>
            public static partial string ThemeFollowed();

            // ---------------------------------------------------------------- letters on keys, notes and long notes

            /// <summary>
            /// Where: page skins-labels-page, switch
            /// Means: whether letters are drawn on the keys
            /// Room: about 35 letters
            /// </summary>
            public static partial string LabelsVisible();

            /// <summary>
            /// Where: page skins-labels-page, color field
            /// Means: color of the letters on the keys
            /// Room: about 35 letters
            /// </summary>
            public static partial string LabelColour();

            /// <summary>
            /// Where: page skins-notes-effects-page, slider 1 to 20
            /// Means: line width of the closing ring and of long note outlines
            /// Room: about 35 letters
            /// </summary>
            public static partial string NoteThickness();

            /// <summary>
            /// Where: page skins-notes-effects-page, color field
            /// Means: color of the ring that shrinks toward a key to show when to press
            /// Room: about 35 letters
            /// </summary>
            public static partial string TimingRingColour();

            /// <summary>
            /// Where: page skins-notes-effects-page, color field
            /// Means: fill color of a long note that is not held yet
            /// Room: about 35 letters
            /// </summary>
            public static partial string HoldFill();

            /// <summary>
            /// Where: page skins-notes-effects-page, color field
            /// Means: color of a long note while it is being held
            /// Room: about 35 letters
            /// </summary>
            public static partial string HoldActive();

            /// <summary>
            /// Where: page skins-notes-effects-page, slider 0 to 100 percent
            /// Means: how solid the fill of long notes is
            /// Room: about 35 letters
            /// </summary>
            public static partial string HoldOpacity();

            // ---------------------------------------------------------------- colors by timing and place in the beat

            /// <summary>
            /// Where: page skins-note-colouring-page, switch
            /// Means: notes that are due at the same moment get a color of their own
            /// Room: about 35 letters
            /// </summary>
            public static partial string TogetherNotesSwitch();

            /// <summary>
            /// Where: page skins-note-colouring-page, color field
            /// Means: the color those notes get
            /// Room: about 35 letters
            /// </summary>
            public static partial string TogetherNoteColour();

            /// <summary>
            /// Where: page skins-note-colouring-page, slider 0 to 100 percent
            /// Means: how solid that color is
            /// Room: about 35 letters
            /// </summary>
            public static partial string TogetherNoteOpacity();

            /// <summary>
            /// Where: page skins-note-colouring-page, switch
            /// Means: notes are colored by where they fall within the beat
            /// Room: about 35 letters
            /// </summary>
            public static partial string BeatColouringSwitch();

            /// <summary>
            /// Where: page skins-note-colouring-page, list; its choices are common-beat-rounding-closest, common-beat-rounding-following and common-beat-rounding-song-grid
            /// Means: how the beat position of a note is found
            /// Room: about 35 letters
            /// </summary>
            public static partial string BeatRounding();

            /// <summary>
            /// Where: page skins-note-colouring-page, row of color squares labelled 1/1, 1/2 and so on
            /// Means: one color for each way a beat is divided
            /// Room: about 30 letters, the squares take the rest
            /// </summary>
            public static partial string BeatColourList();

            /// <summary>
            /// Where: page skins-note-colouring-page, switch
            /// Means: the rings of long notes are colored by beat position too
            /// Room: about 35 letters
            /// </summary>
            public static partial string HoldBeatColouring();

            // ---------------------------------------------------------------- the box with the text to type

            /// <summary>
            /// Where: page skins-typing-page, slider 12 to 120 pixels
            /// Means: size of the text to be typed
            /// Room: about 35 letters
            /// </summary>
            public static partial string TypingTextSize();

            /// <summary>
            /// Where: page skins-typing-page, color field
            /// Means: background color of the box that holds the text to type
            /// Room: about 35 letters
            /// </summary>
            public static partial string TypingBoxColour();

            /// <summary>
            /// Where: page skins-typing-page, color field
            /// Means: color of the line around that box
            /// Room: about 35 letters
            /// </summary>
            public static partial string TypingBorderColour();

            /// <summary>
            /// Where: page skins-typing-page, slider 0 to 100 pixels
            /// Means: space between the text and the edge of the box
            /// Room: about 35 letters
            /// </summary>
            public static partial string TypingPadding();

            /// <summary>
            /// Where: page skins-typing-page, color field
            /// Means: color of letters already typed correctly
            /// Room: about 35 letters
            /// </summary>
            public static partial string TypedColour();

            /// <summary>
            /// Where: page skins-typing-page, color field
            /// Means: color of letters typed incorrectly
            /// Room: about 35 letters
            /// </summary>
            public static partial string MistypedColour();

            /// <summary>
            /// Where: page skins-typing-page, color field
            /// Means: color of the letter to type now
            /// Room: about 35 letters
            /// </summary>
            public static partial string CurrentLetterColour();

            /// <summary>
            /// Where: page skins-typing-page, color field
            /// Means: color of letters still to come
            /// Room: about 35 letters
            /// </summary>
            public static partial string PendingColour();

            /// <summary>
            /// Where: page skins-typing-page, color field
            /// Means: color of the light around the letter to type now
            /// Room: about 35 letters
            /// </summary>
            public static partial string CurrentLetterLight();

            /// <summary>
            /// Where: page skins-typing-page, color field
            /// Means: color of the bar that shows the time left
            /// Room: about 35 letters
            /// </summary>
            public static partial string TimebarColour();

            /// <summary>
            /// Where: page skins-typing-page, color field
            /// Means: color of the empty part behind that bar
            /// Room: about 35 letters
            /// </summary>
            public static partial string TimebarTrackColour();

            // ---------------------------------------------------------------- the page for single keys

            /// <summary>
            /// Where: page skins-key-colours-page, label left of the three choices at the top
            /// Means: says that the choices decide how many keys a change reaches
            /// Room: about 20 letters
            /// </summary>
            public static partial string ChangeReach();

            /// <summary>
            /// Where: page skins-key-colours-page, legend with a small dot, left of skins-change-reach
            /// Means: a dot on a key of the drawn keyboard marks a key with colors of its own
            /// Room: about 20 letters
            /// </summary>
            public static partial string OwnColourLegend();

            /// <summary>
            /// Where: first of the three choices at the top of the page
            /// Means: a change reaches only the chosen key
            /// Room: about 8 letters
            /// </summary>
            public static partial string ReachSingle();

            /// <summary>
            /// Where: second choice
            /// Means: a change reaches the whole keyboard row of the chosen key
            /// Room: about 8 letters
            /// </summary>
            public static partial string ReachRow();

            /// <summary>
            /// Where: third choice
            /// Means: a change reaches every key
            /// Room: about 8 letters
            /// </summary>
            public static partial string ReachEverything();

            /// <summary>
            /// Where: page skins-key-colours-page, color field
            /// Means: fill color of the chosen key while it is not held
            /// Room: about 35 letters
            /// </summary>
            public static partial string OwnKeyFill();

            /// <summary>
            /// Where: same page, color field
            /// Means: fill color of the chosen key while held
            /// Room: about 35 letters
            /// </summary>
            public static partial string OwnPressedFill();

            /// <summary>
            /// Where: same page, color field
            /// Means: color of the line around the chosen key
            /// Room: about 35 letters
            /// </summary>
            public static partial string OwnOutline();

            /// <summary>
            /// Where: same page, color field
            /// Means: color of the letter on the chosen key
            /// Room: about 35 letters
            /// </summary>
            public static partial string OwnLetter();

            /// <summary>
            /// Where: same page, color field
            /// Means: color of the ring that shrinks toward the chosen key
            /// Room: about 35 letters
            /// </summary>
            public static partial string OwnTimingRing();

            /// <summary>
            /// Where: same page, color field
            /// Means: color of long notes on the chosen key before they are held
            /// Room: about 35 letters
            /// </summary>
            public static partial string OwnHoldNote();

            /// <summary>
            /// Where: same page, color field
            /// Means: color of long notes on the chosen key while held
            /// Room: about 35 letters
            /// </summary>
            public static partial string OwnHeldNote();

            // ---------------------------------------------------------------- drawn examples beside the settings

            /// <summary>
            /// Where: drawn example beside the settings, caption under the first drawn key
            /// Means: how a key looks while nothing touches it
            /// Room: about 18 letters
            /// </summary>
            public static partial string PreviewResting();

            /// <summary>
            /// Where: drawn example, caption under the second drawn key
            /// Means: how a key looks while held down
            /// Room: about 18 letters
            /// </summary>
            public static partial string PreviewHeld();

            // ---------------------------------------------------------------- picture and sound lines

            /// <summary>
            /// Where: value of a picture or sound line, and first choice of its list
            /// Means: the skin brings no file, so the game's own is used
            /// Room: about 26 letters
            /// </summary>
            public static partial string FileBuiltIn();

            /// <summary>
            /// Where: skin editor, second choice in the list of a picture or sound line
            /// Means: opens the system's file window to put the player's own file into the skin
            /// Room: about 26 letters
            /// </summary>
            public static partial string ChooseFile();

            /// <summary>
            /// Where: label left of the number field of a timing picture that has a file
            /// Means: how big the picture is drawn, 0.1 to 3 times its size
            /// Room: about 8 letters
            /// </summary>
            public static partial string PictureSize();

            /// <summary>
            /// Where: timing pictures page (common-judgments-heading), name of a line; the game shows the word the skin file uses
            /// Means: the picture for the best hit of the typing mode
            /// Room: about 30 letters
            /// </summary>
            public static partial string PictureBestHit();

            /// <summary>
            /// Where: same page
            /// Means: the picture for the second best hit
            /// Room: about 30 letters
            /// </summary>
            public static partial string PictureMiddleHit();

            /// <summary>
            /// Where: same page
            /// Means: the picture for the weakest hit
            /// Room: about 30 letters
            /// </summary>
            public static partial string PictureWeakHit();

            /// <summary>
            /// Where: same page
            /// Means: the picture for a note that was not hit
            /// Room: about 30 letters
            /// </summary>
            public static partial string PictureNoteMissed();

            /// <summary>
            /// Where: same page
            /// Means: the picture for a catch note that got away
            /// Room: about 30 letters
            /// </summary>
            public static partial string PictureCatchFailed();

            /// <summary>
            /// Where: same page
            /// Means: the picture for a catch note that was taken
            /// Room: about 30 letters
            /// </summary>
            public static partial string PictureCatchSuccess();

            /// <summary>
            /// Where: page skins-sounds-page, name of a line; the game shows the word the skin file uses
            /// Means: the sound of hitting a note
            /// Room: about 30 letters
            /// </summary>
            public static partial string SoundNoteHit();

            /// <summary>
            /// Where: same page
            /// Means: the sound of each letter typed
            /// Room: about 30 letters
            /// </summary>
            public static partial string SoundLetterTyped();

            /// <summary>
            /// Where: same page
            /// Means: the sound of a correct letter
            /// Room: about 30 letters
            /// </summary>
            public static partial string SoundLetterRight();

            /// <summary>
            /// Where: same page
            /// Means: the sound when the combo is lost
            /// Room: about 30 letters
            /// </summary>
            public static partial string SoundComboLost();

            /// <summary>
            /// Where: same page
            /// Means: the cheering sound of a good result; the game does not play it yet
            /// Room: about 30 letters
            /// </summary>
            public static partial string SoundSongCleared();

            /// <summary>
            /// Where: same page
            /// Means: the sound of a failed song; the game does not play it on its own yet
            /// Room: about 30 letters
            /// </summary>
            public static partial string SoundSongFailed();

            /// <summary>
            /// Where: same page
            /// Means: the sound of menu buttons
            /// Room: about 30 letters
            /// </summary>
            public static partial string SoundMenuButton();

            /// <summary>
            /// Where: page skins-hitsounds-page, heading of the first column
            /// Means: the first of three sound sets that charts can ask for
            /// Room: about 30 letters
            /// </summary>
            public static partial string HitsoundSetFirst();

            /// <summary>
            /// Where: same page, heading of the second column
            /// Means: the set with quieter sounds
            /// Room: about 30 letters
            /// </summary>
            public static partial string HitsoundSetSecond();

            /// <summary>
            /// Where: same page, heading of the third column
            /// Means: the set with drum sounds
            /// Room: about 30 letters
            /// </summary>
            public static partial string HitsoundSetThird();

            /// <summary>
            /// Where: same page, name of the first line of the table
            /// Means: the basic sound of a hit
            /// Room: about 18 letters
            /// </summary>
            public static partial string HitsoundBasic();

            /// <summary>
            /// Where: same page, name of a line
            /// Means: the extra clapping sound some notes add
            /// Room: about 18 letters
            /// </summary>
            public static partial string HitsoundClap();

            /// <summary>
            /// Where: same page, name of a line
            /// Means: the extra whistling sound some notes add
            /// Room: about 18 letters
            /// </summary>
            public static partial string HitsoundWhistle();

            /// <summary>
            /// Where: same page, name of a line
            /// Means: the extra crashing sound some notes add
            /// Room: about 18 letters
            /// </summary>
            public static partial string HitsoundCrash();

            /// <summary>
            /// Where: same page, name of the last line
            /// Means: the sound heard while a long note slides
            /// Room: about 18 letters
            /// </summary>
            public static partial string HitsoundLongNote();

            // ---------------------------------------------------------------- falling notes: field and scroll

            /// <summary>
            /// Where: page skins-playfield-page, list with the choices common-scroll-down and common-scroll-up
            /// Means: whether notes go up or down the screen
            /// Room: name about 35 letters, description about 80
            /// </summary>
            public static partial string ScrollDirection();

            /// <summary>
            /// Where: line under skins-scroll-direction
            /// Means: says which way the notes go toward the hit targets
            /// Room: about 80 letters, one line
            /// </summary>
            [TextPart(nameof(ScrollDirection), "description")]
            public static partial string ScrollDirectionDescription();

            /// <summary>
            /// Where: same page, slider 5 to 95 percent
            /// Means: how far along the field the judgment line sits
            /// Room: about 35 letters
            /// </summary>
            public static partial string HitLinePosition();

            /// <summary>
            /// Where: line under skins-hit-line-position
            /// Means: the setting settings-hit-line-position, and a keymode's own, take the place of this value
            /// Room: about 80 letters
            /// </summary>
            [TextPart(nameof(HitLinePosition), "description")]
            public static partial string HitLinePositionDescription();

            /// <summary>
            /// Where: same page, slider 20 to 300
            /// Means: how wide each lane is
            /// Room: about 35 letters
            /// </summary>
            public static partial string LaneWidth();

            /// <summary>
            /// Where: same page, slider 0 to 64
            /// Means: gap between lanes
            /// Room: about 35 letters
            /// </summary>
            public static partial string LaneSpacing();

            /// <summary>
            /// Where: same page, slider 1 to 2.5 times
            /// Means: how much wider a turntable lane is than the others
            /// Room: about 35 letters
            /// </summary>
            public static partial string ScratchWidth();

            /// <summary>
            /// Where: same page, color field
            /// Means: fill color behind the notes of a lane
            /// Room: about 35 letters
            /// </summary>
            public static partial string LaneBackground();

            /// <summary>
            /// Where: same page, slider 0 to 100 percent
            /// Means: how solid that fill is
            /// Room: about 35 letters
            /// </summary>
            public static partial string LaneBackgroundOpacity();

            /// <summary>
            /// Where: same page, color field
            /// Means: color of the lines between lanes
            /// Room: about 35 letters
            /// </summary>
            public static partial string DividerColour();

            /// <summary>
            /// Where: same page, slider 0 to 10
            /// Means: width of the lines between lanes
            /// Room: about 35 letters
            /// </summary>
            public static partial string DividerWidth();

            // ---------------------------------------------------------------- falling notes: the color of each lane

            /// <summary>
            /// Where: page skins-lane-colours-page, label left of the lane layout chips at the top
            /// Means: the chips choose which number of lanes is shown and edited
            /// Room: about 14 letters
            /// </summary>
            public static partial string KeymodeChooser();

            /// <summary>
            /// Where: same page, color field; the line under it names the lane being edited, one of the two below
            /// Means: color of the lane picked in the drawing
            /// Room: name about 35 letters, description about 80
            /// </summary>
            public static partial string LaneColour();

            /// <summary>
            /// Where: line under skins-lane-colour while a normal lane is picked
            /// Means: names the lane being edited and its layout
            /// Room: about 80 letters, one line
            /// </summary>
            /// <param name="number">position of the lane counted without turntable lanes, such as 3</param>
            /// <param name="keymode">common-mode-keys or common-mode-keys-scratch</param>
            [TextPart(nameof(LaneColour), "description-lane")]
            public static partial string LaneColourDescriptionLane(int number, string keymode);

            /// <summary>
            /// Where: line under skins-lane-colour while a turntable lane is picked
            /// Means: says that the turntable lane of the layout is being edited
            /// Room: about 80 letters, one line
            /// </summary>
            /// <param name="keymode">common-mode-keys or common-mode-keys-scratch</param>
            [TextPart(nameof(LaneColour), "description-scratch")]
            public static partial string LaneColourDescriptionScratch(string keymode);

            /// <summary>
            /// Where: same page, color field
            /// Means: color that marks every turntable lane
            /// Room: name about 35 letters, description about 80
            /// </summary>
            public static partial string ScratchColour();

            /// <summary>
            /// Where: line under skins-scratch-colour
            /// Means: says that the color marks turntable lanes
            /// Room: about 80 letters, one line
            /// </summary>
            [TextPart(nameof(ScratchColour), "description")]
            public static partial string ScratchColourDescription();

            /// <summary>
            /// Where: same page, last line with a button
            /// Means: the set of lane colors of the shown layout
            /// Room: name about 35 letters, description about 80
            /// </summary>
            public static partial string LaneColourSet();

            /// <summary>
            /// Where: line under skins-lane-colour-set
            /// Means: says that the button brings back the lane colors of the shown layout
            /// Room: about 80 letters, one line
            /// </summary>
            /// <param name="keymode">common-mode-keys or common-mode-keys-scratch</param>
            [TextPart(nameof(LaneColourSet), "description")]
            public static partial string LaneColourSetDescription(string keymode);

            /// <summary>
            /// Where: page skins-notes-page, list; its choices are skins-mania-note-colours-followed, common-note-colours-by-lane and common-note-colours-by-beat
            /// Means: what the colors of this skin's Mania notes show
            /// Room: about 35 letters, one line
            /// </summary>
            public static partial string ManiaNoteColours();

            /// <summary>
            /// Where: first choice of skins-mania-note-colours
            /// Means: the skin chooses nothing, so settings-mania-note-colours decides
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string ManiaNoteColoursFollowed();

            /// <summary>
            /// Where: page skins-notes-page, row of color squares labelled 1/1, 1/2 and so on
            /// Means: the color of a note for each way a beat is divided, used when the notes are colored by beat
            /// Room: about 30 letters, the squares take the rest
            /// </summary>
            public static partial string ManiaBeatColourList();

            /// <summary>
            /// Where: page skins-lane-colours-page, list below the lane colors
            /// Means: which set of colors the nine lanes of the 9K layout have
            /// Room: name about 35 letters
            /// </summary>
            public static partial string NineKeyColours();

            /// <summary>
            /// Where: line under skins-nine-key-colours
            /// Means: says that the list sets the colors of the nine lanes
            /// Room: about 80 letters, one line
            /// </summary>
            [TextPart(nameof(NineKeyColours), "description")]
            public static partial string NineKeyColoursDescription();

            /// <summary>
            /// Where: line under skins-nine-key-colours while another layout is shown
            /// Means: says that the list works once 9K is chosen at the top of the page
            /// Room: about 80 letters, one line
            /// </summary>
            public static partial string NineKeyColoursUnavailable();

            /// <summary>
            /// Where: choice of skins-nine-key-colours
            /// Means: white, yellow, green, blue and red lanes, as PMS players know them
            /// Room: about 28 letters
            /// </summary>
            public static partial string NineKeyColoursPms();

            /// <summary>
            /// Where: choice of skins-nine-key-colours
            /// Means: lanes that are white and cyan in turns
            /// Room: about 28 letters
            /// </summary>
            public static partial string NineKeyColoursAlternating();

            /// <summary>
            /// Where: closed box of skins-nine-key-colours while the lanes match neither choice
            /// Means: the skin has colors of its own
            /// Room: about 28 letters
            /// </summary>
            public static partial string NineKeyColoursOwn();

            /// <summary>
            /// Where: button of skins-lane-colour-set
            /// Means: puts the shown layout's lane colors back to how a new skin has them
            /// Room: about 28 letters
            /// </summary>
            public static partial string ResetLaneColours();

            /// <summary>
            /// Where: inside the lane drawing and drawn lane example, on the turntable lane
            /// Means: very short mark for a turntable lane
            /// Room: 1 or 2 letters
            /// </summary>
            public static partial string ScratchMark();

            /// <summary>
            /// Where: same place when a layout has more than one turntable lane
            /// Means: the mark with the lane's number
            /// Room: 2 or 3 letters
            /// </summary>
            /// <param name="number">1 or 2</param>
            public static partial string ScratchMarkNumbered(int number);

            // ---------------------------------------------------------------- falling notes: shapes and hit targets

            /// <summary>
            /// Where: page skins-notes-page, list; its choices are the four entries below
            /// Means: the outline of the falling notes
            /// Room: name about 35 letters, description about 80
            /// </summary>
            public static partial string NoteShape();

            /// <summary>
            /// Where: line under skins-note-shape
            /// Means: says that the list sets the outline of the notes
            /// Room: about 80 letters, one line
            /// </summary>
            [TextPart(nameof(NoteShape), "description")]
            public static partial string NoteShapeDescription();

            /// <summary>
            /// Where: choice of skins-note-shape
            /// Means: a flat wide block
            /// Room: about 28 letters
            /// </summary>
            public static partial string NoteShapeBar();

            /// <summary>
            /// Where: choice of skins-note-shape
            /// Means: a round note
            /// Room: about 28 letters
            /// </summary>
            public static partial string NoteShapeCircle();

            /// <summary>
            /// Where: choice of skins-note-shape
            /// Means: a pointed note showing a direction
            /// Room: about 28 letters
            /// </summary>
            public static partial string NoteShapeArrow();

            /// <summary>
            /// Where: choice of skins-note-shape
            /// Means: a square standing on a corner
            /// Room: about 28 letters
            /// </summary>
            public static partial string NoteShapeDiamond();

            /// <summary>
            /// Where: same page, slider 8 to 120
            /// Means: how tall a note is
            /// Room: about 35 letters
            /// </summary>
            public static partial string NoteHeight();

            /// <summary>
            /// Where: same page, color field
            /// Means: color of a hit target while its key is not held
            /// Room: about 35 letters
            /// </summary>
            public static partial string HitTargetColour();

            /// <summary>
            /// Where: same page, color field
            /// Means: color of a hit target while its key is held
            /// Room: about 35 letters
            /// </summary>
            public static partial string HeldTargetColour();

            /// <summary>
            /// Where: same page, color field; the line under it shows while no own color is set
            /// Means: color of the long part of a long note
            /// Room: name about 35 letters, description about 80
            /// </summary>
            public static partial string HoldBodyColour();

            /// <summary>
            /// Where: line under skins-hold-body-colour while the skin sets none
            /// Means: each note's own color is used until one is chosen
            /// Room: about 80 letters, one line
            /// </summary>
            [TextPart(nameof(HoldBodyColour), "description")]
            public static partial string HoldBodyColourDescription();

            /// <summary>
            /// Where: same page, color field; the line under it shows while no own color is set
            /// Means: color of the end piece of a long note
            /// Room: name about 35 letters, description about 80
            /// </summary>
            public static partial string HoldTailColour();

            /// <summary>
            /// Where: line under skins-hold-tail-colour while the skin sets none
            /// Means: the color of skins-hold-body-colour is used until one is chosen
            /// Room: about 80 letters, one line
            /// </summary>
            [TextPart(nameof(HoldTailColour), "description")]
            public static partial string HoldTailColourDescription();

            /// <summary>
            /// Where: same page, color field
            /// Means: color of the notes that must not be hit
            /// Room: about 35 letters
            /// </summary>
            public static partial string MineColour();

            /// <summary>
            /// Where: same page, switch
            /// Means: lights the target at the judgment line after a successful press
            /// Room: name about 35 letters, description about 80
            /// </summary>
            public static partial string TargetFlash();

            /// <summary>
            /// Where: line under skins-target-flash
            /// Means: says when the hit target lights up
            /// Room: about 80 letters, one line
            /// </summary>
            [TextPart(nameof(TargetFlash), "description")]
            public static partial string TargetFlashDescription();

            /// <summary>
            /// Where: same page, slider 0 to 200 percent
            /// Means: how strong that light is
            /// Room: about 35 letters
            /// </summary>
            public static partial string TargetFlashStrength();

            // ---------------------------------------------------------------- skins that come with the game

            /// <summary>
            /// Where: skin lists on the Settings panel and the skin editor's top bar
            /// Means: the name of the second shipped skin of the typing mode; only shown, so it may be translated
            /// Room: about 26 letters
            /// </summary>
            public static partial string ShippedNameSecond();

            /// <summary>
            /// Where: skin list of the falling notes mode
            /// Means: the shipped skin of that mode; contains the game's name; only shown
            /// Room: about 26 letters
            /// </summary>
            public static partial string ShippedNameLanes();

            /// <summary>
            /// Where: skin lists and the skin editor's top bar
            /// Means: the skin the editor makes when it is opened on a shipped one in the typing mode; only shown, its folder keeps a fixed name
            /// Room: about 26 letters
            /// </summary>
            public static partial string OwnNameTyping();

            /// <summary>
            /// Where: the same places, falling notes mode
            /// Means: the skin the editor makes for the falling notes mode; only shown, its folder keeps a fixed name
            /// Room: about 26 letters
            /// </summary>
            public static partial string OwnNameLanes();
        }
    }
}
