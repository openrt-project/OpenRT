using OpenRT.Localization;

namespace OpenRT
{
    public static partial class Texts
    {
        /// <summary>The Settings panel and page (Resources/Texts/en/settings.ftl).</summary>
        public static partial class Settings
        {
            // ---------------------------------------------------------------- sections

            /// <summary>
            /// Where: Settings (side panel and full page): the section list at the left and the title over the rows
            /// Means: the section about how the menus and the picture behind them look
            /// Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
            /// </summary>
            public static partial string SectionMenuLook();

            /// <summary>
            /// Where: Settings full page, the line under the title settings-section-menu-look
            /// Means: says what the section is for
            /// Room: about 110 letters, one line
            /// </summary>
            [TextPart(nameof(SectionMenuLook), "description")]
            public static partial string SectionMenuLookDescription();

            /// <summary>
            /// Where: Settings (side panel and full page): the section list at the left and the title over the rows
            /// Means: the section about skins and the look of keys
            /// Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
            /// </summary>
            public static partial string SectionSkin();

            /// <summary>
            /// Where: Settings full page, the line under the title settings-section-skin
            /// Means: says what the section is for
            /// Room: about 110 letters, one line
            /// </summary>
            [TextPart(nameof(SectionSkin), "description")]
            public static partial string SectionSkinDescription();

            /// <summary>
            /// Where: Settings (side panel and full page): the section list at the left and the title over the rows
            /// Means: the section for the modes where notes move down lanes (mode name: common-lane-mode). Listed only for those modes.
            /// Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
            /// </summary>
            public static partial string SectionLaneModes();

            /// <summary>
            /// Where: Settings full page, the line under the title settings-section-lane-modes
            /// Means: says what the section is for
            /// Room: about 110 letters, one line
            /// </summary>
            [TextPart(nameof(SectionLaneModes), "description")]
            public static partial string SectionLaneModesDescription();

            /// <summary>
            /// Where: Settings (side panel and full page): the section list at the left and the title over the rows
            /// Means: the section where the player chooses which keyboard key plays each lane
            /// Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
            /// </summary>
            public static partial string SectionLaneKeys();

            /// <summary>
            /// Where: Settings full page, the line under the title settings-section-lane-keys
            /// Means: says what the section is for
            /// Room: about 110 letters, one line
            /// </summary>
            [TextPart(nameof(SectionLaneKeys), "description")]
            public static partial string SectionLaneKeysDescription();

            /// <summary>
            /// Where: Settings (side panel and full page): the section list at the left and the title over the rows
            /// Means: the section about the on-screen keyboard of the typing mode
            /// Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
            /// </summary>
            public static partial string SectionTypingKeyboard();

            /// <summary>
            /// Where: Settings full page, the line under the title settings-section-typing-keyboard
            /// Means: says what the section is for
            /// Room: about 110 letters, one line
            /// </summary>
            [TextPart(nameof(SectionTypingKeyboard), "description")]
            public static partial string SectionTypingKeyboardDescription();

            /// <summary>
            /// Where: Settings (side panel and full page): the section list at the left and the title over the rows
            /// Means: the section about what happens during a song
            /// Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
            /// </summary>
            public static partial string SectionDuringPlay();

            /// <summary>
            /// Where: Settings full page, the line under the title settings-section-during-play
            /// Means: says what the section is for
            /// Room: about 110 letters, one line
            /// </summary>
            [TextPart(nameof(SectionDuringPlay), "description")]
            public static partial string SectionDuringPlayDescription();

            /// <summary>
            /// Where: Settings (side panel and full page): the section list at the left and the title over the rows
            /// Means: the section about colouring notes by where they fall in the musical beat
            /// Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
            /// </summary>
            public static partial string SectionNoteColours();

            /// <summary>
            /// Where: Settings full page, the line under the title settings-section-note-colours
            /// Means: says what the section is for
            /// Room: about 110 letters, one line
            /// </summary>
            [TextPart(nameof(SectionNoteColours), "description")]
            public static partial string SectionNoteColoursDescription();

            /// <summary>
            /// Where: Settings (side panel and full page): the section list at the left and the title over the rows
            /// Means: the section with volume sliders and playback pitch
            /// Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
            /// </summary>
            public static partial string SectionSound();

            /// <summary>
            /// Where: Settings full page, the line under the title settings-section-sound
            /// Means: says what the section is for
            /// Room: about 110 letters, one line
            /// </summary>
            [TextPart(nameof(SectionSound), "description")]
            public static partial string SectionSoundDescription();

            /// <summary>
            /// Where: Settings (side panel and full page): the section list at the left and the title over the rows
            /// Means: the section about timing corrections, waiting times and how strictly hits are judged
            /// Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
            /// </summary>
            public static partial string SectionTiming();

            /// <summary>
            /// Where: Settings full page, the line under the title settings-section-timing
            /// Means: says what the section is for
            /// Room: about 110 letters, one line
            /// </summary>
            [TextPart(nameof(SectionTiming), "description")]
            public static partial string SectionTimingDescription();

            /// <summary>
            /// Where: Settings (side panel and full page): the section list at the left and the title over the rows
            /// Means: the section about the game window and how often it is redrawn
            /// Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
            /// </summary>
            public static partial string SectionScreen();

            /// <summary>
            /// Where: Settings full page, the line under the title settings-section-screen
            /// Means: says what the section is for
            /// Room: about 110 letters, one line
            /// </summary>
            [TextPart(nameof(SectionScreen), "description")]
            public static partial string SectionScreenDescription();

            /// <summary>
            /// Where: Settings (side panel and full page): the section list at the left and the title over the rows
            /// Means: the section that chooses which system of difficulty and score numbers is shown
            /// Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
            /// </summary>
            public static partial string SectionDifficultyNumbers();

            /// <summary>
            /// Where: Settings full page, the line under the title settings-section-difficulty-numbers
            /// Means: says what the section is for
            /// Room: about 110 letters, one line
            /// </summary>
            [TextPart(nameof(SectionDifficultyNumbers), "description")]
            public static partial string SectionDifficultyNumbersDescription();

            /// <summary>
            /// Where: Settings (side panel and full page): the section list at the left and the title over the rows
            /// Means: the section that reads a settings file of the other game Rhythm Typer and connects song folders; sidebar-add-files leads here
            /// Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
            /// </summary>
            public static partial string SectionBringOver();

            /// <summary>
            /// Where: Settings full page, the line under the title settings-section-bring-over
            /// Means: says what the section is for
            /// Room: about 110 letters, one line
            /// </summary>
            [TextPart(nameof(SectionBringOver), "description")]
            public static partial string SectionBringOverDescription();

            // ---------------------------------------------------------------- group headings inside a section

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, one setting row
            /// Means: the player's rating and profile count each lane layout on its own, not all with as many lanes together
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string SplitRatings();

            /// <summary>
            /// Where: Settings, under the name settings-split-ratings
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(SplitRatings), "description")]
            public static partial string SplitRatingsDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-split-ratings, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(SplitRatings), "search")]
            public static partial string SplitRatingsSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, a small heading over a group of rows
            /// Means: heads the settings that apply to every key count
            /// Room: about 50 letters, one line; some looks show it in capitals
            /// </summary>
            public static partial string GroupLaneDefaults();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, a small heading over a group of rows
            /// Means: heads the settings that replace the general ones for one key count only (4K, 7K and so on)
            /// Room: about 50 letters, one line; some looks show it in capitals
            /// </summary>
            public static partial string GroupPerKeymode();

            /// <summary>
            /// Where: Settings, section settings-section-lane-keys, a small heading over a group of rows
            /// Means: heads the rows that assign a keyboard key to each lane
            /// Room: about 50 letters, one line; some looks show it in capitals
            /// </summary>
            public static partial string GroupLaneKeys();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, a small heading over a group of rows
            /// Means: heads the settings about how a coming note announces itself before it must be hit
            /// Room: about 50 letters, one line; some looks show it in capitals
            /// </summary>
            public static partial string GroupIncomingNotes();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, a small heading over a group of rows
            /// Means: heads the settings about notes appearing and disappearing
            /// Room: about 50 letters, one line; some looks show it in capitals
            /// </summary>
            public static partial string GroupNotes();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, a small heading over a group of rows
            /// Means: heads the settings about what the screen does when the player presses or hits
            /// Room: about 50 letters, one line; some looks show it in capitals
            /// </summary>
            public static partial string GroupHitResponse();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, a small heading over a group of rows
            /// Means: heads the settings about the parts of a song where the player types running text (not the mode name)
            /// Room: about 50 letters, one line; some looks show it in capitals
            /// </summary>
            public static partial string GroupTypingParts();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, a small heading over a group of rows
            /// Means: heads the setting about the animated visuals some songs carry
            /// Room: about 50 letters, one line; some looks show it in capitals
            /// </summary>
            public static partial string GroupStoryboards();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, a small heading over a group of rows
            /// Means: heads the player name, avatar and score display settings
            /// Room: about 50 letters, one line; some looks show it in capitals
            /// </summary>
            public static partial string GroupPlayer();

            /// <summary>
            /// Where: Settings, section settings-section-timing, a small heading over a group of rows
            /// Means: heads the button that opens the rulesets (sets of timing and accuracy rules)
            /// Room: about 50 letters, one line; some looks show it in capitals
            /// </summary>
            public static partial string GroupRulesets();

            /// <summary>
            /// Where: Settings, section settings-section-bring-over, small heading; also the title of the toasts about song folders
            /// Means: the folders elsewhere on the computer that the game reads songs from
            /// Room: about 45 letters, one line
            /// </summary>
            public static partial string GroupSongFolders();

            // ---------------------------------------------------------------- menu look

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, one setting row
            /// Means: chooses bright or dark menu colours .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string MenuTheme();

            /// <summary>
            /// Where: Settings, under the name settings-menu-theme
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(MenuTheme), "description")]
            public static partial string MenuThemeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-menu-theme, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(MenuTheme), "search")]
            public static partial string MenuThemeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, a choice in the list of settings-menu-theme
            /// Means: bright menu colours
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string MenuThemeLight();

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, a choice in the list of settings-menu-theme
            /// Means: dark menu colours
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string MenuThemeDark();

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, one setting row
            /// Means: the one colour used to mark chosen and important things in menus and in the skins that come with OpenRT .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string HighlightColour();

            /// <summary>
            /// Where: Settings, under the name settings-highlight-colour
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(HighlightColour), "description")]
            public static partial string HighlightColourDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-highlight-colour, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(HighlightColour), "search")]
            public static partial string HighlightColourSearch();

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, a choice in the list of settings-highlight-colour
            /// Means: a ready colour
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string HighlightColourPurple();

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, a choice in the list of settings-highlight-colour
            /// Means: a ready colour
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string HighlightColourBlue();

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, a choice in the list of settings-highlight-colour
            /// Means: a ready colour, blue-green
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string HighlightColourTeal();

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, a choice in the list of settings-highlight-colour
            /// Means: a ready colour
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string HighlightColourOrange();

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, a choice in the list of settings-highlight-colour
            /// Means: a ready colour, pinkish purple
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string HighlightColourMagenta();

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, a choice in the list of settings-highlight-colour
            /// Means: the player picks any colour; a colour row (settings-own-highlight-colour) appears below
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string HighlightColourOwn();

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, a choice in the list of settings-highlight-colour
            /// Means: shown in the closed box when nothing is picked yet and the menu look supplies its own colour
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string HighlightColourSkin();

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, small remark under the colour row in use
            /// Means: a warning that the chosen colour is easy to confuse with the colour of a poor hit result
            /// Room: about 40 letters, one line
            /// </summary>
            /// <param name="judgment">the name of one of the two worst hit results: common-fifth-tier or common-sixth-tier</param>
            public static partial string HighlightLikeJudgment(string judgment);

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, one setting row
            /// Means: the colour the player chose; listed only while settings-highlight-colour-own is selected .search holds words that find this setting in the search box.
            /// Room: name about 45 letters, one line; description about 55 letters a line, 3 lines at most
            /// </summary>
            public static partial string OwnHighlightColour();

            /// <summary>
            /// Where: Settings, under the name settings-own-highlight-colour
            /// Means: says what the setting does
            /// Room: about 55 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(OwnHighlightColour), "description")]
            public static partial string OwnHighlightColourDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-own-highlight-colour, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(OwnHighlightColour), "search")]
            public static partial string OwnHighlightColourSearch();

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, one setting row
            /// Means: chooses the whole visual style of the menus (not of the notes) .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string MenuSkin();

            /// <summary>
            /// Where: Settings, under the name settings-menu-skin
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(MenuSkin), "description")]
            public static partial string MenuSkinDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-menu-skin, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(MenuSkin), "search")]
            public static partial string MenuSkinSearch();

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, one setting row
            /// Means: how much the picture behind a song is darkened while playing .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string PlayBackgroundDarkening();

            /// <summary>
            /// Where: Settings, under the name settings-play-background-darkening
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(PlayBackgroundDarkening), "description")]
            public static partial string PlayBackgroundDarkeningDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-play-background-darkening, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(PlayBackgroundDarkening), "search")]
            public static partial string PlayBackgroundDarkeningSearch();

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, one setting row
            /// Means: how much the song picture is darkened on the screen where songs are picked .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string SelectBackgroundDarkening();

            /// <summary>
            /// Where: Settings, under the name settings-select-background-darkening
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(SelectBackgroundDarkening), "description")]
            public static partial string SelectBackgroundDarkeningDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-select-background-darkening, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(SelectBackgroundDarkening), "search")]
            public static partial string SelectBackgroundDarkeningSearch();

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, one setting row
            /// Means: the solid colour that shows behind the song picture. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
            /// Room: name about 45 letters, one line; description about 55 letters a line, 3 lines at most
            /// </summary>
            public static partial string BackdropColour();

            /// <summary>
            /// Where: Settings, under the name settings-backdrop-colour
            /// Means: says what the setting does
            /// Room: about 55 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(BackdropColour), "description")]
            public static partial string BackdropColourDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-backdrop-colour, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(BackdropColour), "search")]
            public static partial string BackdropColourSearch();

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, one setting row
            /// Means: how the column of buttons at the left edge of the song picking screen looks .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string SideMenu();

            /// <summary>
            /// Where: Settings, under the name settings-side-menu
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(SideMenu), "description")]
            public static partial string SideMenuDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-side-menu, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(SideMenu), "search")]
            public static partial string SideMenuSearch();

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, a choice in the list of settings-side-menu
            /// Means: each button shows a picture and its name
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string SideMenuNamed();

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, a choice in the list of settings-side-menu
            /// Means: each button shows a picture without its name
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string SideMenuPictures();

            /// <summary>
            /// Where: Settings, section settings-section-menu-look, one setting row, a switch
            /// Means: whether the game asks on the internet for a newer version and says when one is out .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string NewVersionNotice();

            /// <summary>
            /// Where: Settings, under the name settings-new-version-notice
            /// Means: says what the setting does: once a day the game asks GitHub, where its releases are
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(NewVersionNotice), "description")]
            public static partial string NewVersionNoticeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-new-version-notice, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(NewVersionNotice), "search")]
            public static partial string NewVersionNoticeSearch();

            // ---------------------------------------------------------------- skin

            /// <summary>
            /// Where: Settings, section settings-section-skin, one setting row
            /// Means: which skin is in use in the typing mode .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string TypingSkin();

            /// <summary>
            /// Where: Settings, under the name settings-typing-skin
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(TypingSkin), "description")]
            public static partial string TypingSkinDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-typing-skin, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(TypingSkin), "search")]
            public static partial string TypingSkinSearch();

            /// <summary>
            /// Where: Settings, section settings-section-skin, one setting row
            /// Means: the shape of the on-screen keys. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). The skin editor shows the same setting. .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string KeyShape();

            /// <summary>
            /// Where: Settings and skin editor, under the name settings-key-shape
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(KeyShape), "description")]
            public static partial string KeyShapeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-key-shape, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(KeyShape), "search")]
            public static partial string KeyShapeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-skin, a choice in the list of settings-key-shape
            /// Means: a key shape: round
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string KeyShapeCircle();

            /// <summary>
            /// Where: Settings, section settings-section-skin, a choice in the list of settings-key-shape
            /// Means: a key shape: four sides with soft corners
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string KeyShapeRoundedSquare();

            /// <summary>
            /// Where: Settings, section settings-section-skin, a choice in the list of settings-key-shape
            /// Means: a key shape: heart outline
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string KeyShapeHeart();

            /// <summary>
            /// Where: Settings, section settings-section-skin, a choice in the list of settings-key-shape
            /// Means: a key shape: star outline
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string KeyShapeStar();

            /// <summary>
            /// Where: Settings, section settings-section-skin, a choice in the list of settings-key-shape
            /// Means: a key shape: six sides
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string KeyShapeHexagon();

            /// <summary>
            /// Where: Settings, section settings-section-skin, a choice in the list of settings-key-shape
            /// Means: a key shape: square standing on a corner
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string KeyShapeDiamond();

            /// <summary>
            /// Where: Settings, section settings-section-skin, a choice in the list of settings-key-shape
            /// Means: a key shape: three sides, point up
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string KeyShapeTriangle();

            /// <summary>
            /// Where: Settings, section settings-section-skin, a choice in the list of settings-key-shape
            /// Means: a key shape: three sides, point down
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string KeyShapeFlippedTriangle();

            /// <summary>
            /// Where: Settings, section settings-section-skin, a choice in the list of settings-key-shape
            /// Means: a key shape: four sides with sharp corners
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string KeyShapeSquare();

            /// <summary>
            /// Where: Settings, section settings-section-skin, one setting row
            /// Means: which skin is in use in the lane modes; the targets sit at the hit line .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string LaneSkin();

            /// <summary>
            /// Where: Settings, under the name settings-lane-skin
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(LaneSkin), "description")]
            public static partial string LaneSkinDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-lane-skin, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(LaneSkin), "search")]
            public static partial string LaneSkinSearch();

            /// <summary>
            /// Where: Settings, section settings-section-skin, one setting row
            /// Means: the row that leads to the skin editor .search holds words that find this setting in the search box.
            /// Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
            /// </summary>
            public static partial string SkinEditor();

            /// <summary>
            /// Where: Settings, under the name settings-skin-editor
            /// Means: says what the setting does
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(SkinEditor), "description")]
            public static partial string SkinEditorDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-skin-editor, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(SkinEditor), "search")]
            public static partial string SkinEditorSearch();

            /// <summary>
            /// Where: Settings, section settings-section-skin, the button on the row settings-skin-editor
            /// Means: opens the skin editor
            /// Room: the button grows with the text; about 20 letters keeps the row readable
            /// </summary>
            public static partial string OpenSkinEditor();

            /// <summary>
            /// Where: Settings, section settings-section-skin, one setting row
            /// Means: the row for adding a skin from a file. .search holds words that find this setting in the search box.
            /// Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
            /// </summary>
            public static partial string SkinFile();

            /// <summary>
            /// Where: Settings, under the name settings-skin-file
            /// Means: says what the setting does
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(SkinFile), "description")]
            public static partial string SkinFileDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-skin-file, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(SkinFile), "search")]
            public static partial string SkinFileSearch();

            /// <summary>
            /// Where: Settings, section settings-section-skin, the button on the row settings-skin-file
            /// Means: opens a file window to import a skin
            /// Room: the button grows with the text; about 20 letters keeps the row readable
            /// </summary>
            public static partial string AddSkinFile();

            // ---------------------------------------------------------------- on-screen keyboard (typing mode)

            /// <summary>
            /// Where: Settings, section settings-section-typing-keyboard, one setting row
            /// Means: which character labels appear on the virtual keyboard (keyboard layout). The other choices are layouts the player made, shown by their names. .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string KeyboardLayout();

            /// <summary>
            /// Where: Settings, under the name settings-keyboard-layout
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(KeyboardLayout), "description")]
            public static partial string KeyboardLayoutDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-keyboard-layout, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(KeyboardLayout), "search")]
            public static partial string KeyboardLayoutSearch();

            /// <summary>
            /// Where: Settings, section settings-section-typing-keyboard, a choice in the list of settings-keyboard-layout
            /// Means: the layout that comes with the game: its standard name and country
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string KeyboardLayoutQwerty();

            /// <summary>
            /// Where: Settings, section settings-section-typing-keyboard, one setting row
            /// Means: how large the keys are. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). The skin editor shows the same setting. .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string KeySize();

            /// <summary>
            /// Where: Settings and skin editor, under the name settings-key-size
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(KeySize), "description")]
            public static partial string KeySizeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-key-size, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(KeySize), "search")]
            public static partial string KeySizeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-typing-keyboard, one setting row
            /// Means: the distance between neighbouring keys side by side. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). The skin editor shows the same setting. .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string KeySpacing();

            /// <summary>
            /// Where: Settings and skin editor, under the name settings-key-spacing
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(KeySpacing), "description")]
            public static partial string KeySpacingDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-key-spacing, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(KeySpacing), "search")]
            public static partial string KeySpacingSearch();

            /// <summary>
            /// Where: Settings, section settings-section-typing-keyboard, one setting row
            /// Means: the distance between the three rows of keys. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string RowSpacing();

            /// <summary>
            /// Where: Settings, under the name settings-row-spacing
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(RowSpacing), "description")]
            public static partial string RowSpacingDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-row-spacing, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(RowSpacing), "search")]
            public static partial string RowSpacingSearch();

            /// <summary>
            /// Where: Settings, section settings-section-typing-keyboard, one setting row
            /// Means: two sliders, marked X and Y: where the keyboard sits .search holds words that find this setting in the search box.
            /// Room: name about 32 letters, one line; description about 40 letters a line, 3 lines at most
            /// </summary>
            public static partial string KeyboardPosition();

            /// <summary>
            /// Where: Settings, under the name settings-keyboard-position
            /// Means: says what the setting does
            /// Room: about 40 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(KeyboardPosition), "description")]
            public static partial string KeyboardPositionDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-keyboard-position, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(KeyboardPosition), "search")]
            public static partial string KeyboardPositionSearch();

            /// <summary>
            /// Where: Settings, section settings-section-typing-keyboard, one setting row
            /// Means: how far apart the left and right halves of the keyboard are .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string KeyboardHalvesGap();

            /// <summary>
            /// Where: Settings, under the name settings-keyboard-halves-gap
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(KeyboardHalvesGap), "description")]
            public static partial string KeyboardHalvesGapDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-keyboard-halves-gap, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(KeyboardHalvesGap), "search")]
            public static partial string KeyboardHalvesGapSearch();

            /// <summary>
            /// Where: Settings, section settings-section-typing-keyboard, one setting row
            /// Means: how large the letters drawn on keys are. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). The skin editor shows the same setting. .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string KeyLetterSize();

            /// <summary>
            /// Where: Settings and skin editor, under the name settings-key-letter-size
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(KeyLetterSize), "description")]
            public static partial string KeyLetterSizeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-key-letter-size, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(KeyLetterSize), "search")]
            public static partial string KeyLetterSizeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-typing-keyboard, one setting row
            /// Means: how see-through the keys are while nobody presses them. The skin editor shows the same setting. .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string IdleKeyOpacity();

            /// <summary>
            /// Where: Settings and skin editor, under the name settings-idle-key-opacity
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(IdleKeyOpacity), "description")]
            public static partial string IdleKeyOpacityDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-idle-key-opacity, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(IdleKeyOpacity), "search")]
            public static partial string IdleKeyOpacitySearch();

            /// <summary>
            /// Where: Settings, in front of the upper slider of a row with two sliders (settings-keyboard-position, settings-judgment-nudge)
            /// Means: the sideways direction
            /// Room: 1 letter
            /// </summary>
            public static partial string FirstAxisLetter();

            /// <summary>
            /// Where: Settings, in front of the lower slider of such a row
            /// Means: the up and down direction
            /// Room: 1 letter
            /// </summary>
            public static partial string SecondAxisLetter();

            // ---------------------------------------------------------------- pausing and retrying

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: when on, one press of Esc pauses; when off, Esc must be held .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string PauseWithoutHolding();

            /// <summary>
            /// Where: Settings, under the name settings-pause-without-holding
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(PauseWithoutHolding), "description")]
            public static partial string PauseWithoutHoldingDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-pause-without-holding, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(PauseWithoutHolding), "search")]
            public static partial string PauseWithoutHoldingSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: the time Esc is held before the game pauses. .description-unavailable shows while the row is greyed out, and names the setting settings-pause-without-holding. .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string PauseHoldTime();

            /// <summary>
            /// Where: Settings, under the name settings-pause-hold-time
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(PauseHoldTime), "description")]
            public static partial string PauseHoldTimeDescription();

            /// <summary>
            /// Where: Settings, under the name settings-pause-hold-time while the row is greyed out
            /// Means: says what the setting does and which other setting it needs
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(PauseHoldTime), "description-unavailable")]
            public static partial string PauseHoldTimeUnavailable();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-pause-hold-time, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(PauseHoldTime), "search")]
            public static partial string PauseHoldTimeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: the time the ` key (above Tab) is held before the song restarts .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string RetryHoldTime();

            /// <summary>
            /// Where: Settings, under the name settings-retry-hold-time
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(RetryHoldTime), "description")]
            public static partial string RetryHoldTimeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-retry-hold-time, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(RetryHoldTime), "search")]
            public static partial string RetryHoldTimeSearch();

            // ---------------------------------------------------------------- coming notes

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: how early before its hit time a note starts to show on its key .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string NoteLeadTime();

            /// <summary>
            /// Where: Settings, under the name settings-note-lead-time
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(NoteLeadTime), "description")]
            public static partial string NoteLeadTimeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-note-lead-time, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(NoteLeadTime), "search")]
            public static partial string NoteLeadTimeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: the shape that closes in on a key to show the hit time runs the other way round .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string BackwardTimingRing();

            /// <summary>
            /// Where: Settings, under the name settings-backward-timing-ring
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(BackwardTimingRing), "description")]
            public static partial string BackwardTimingRingDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-backward-timing-ring, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(BackwardTimingRing), "search")]
            public static partial string BackwardTimingRingSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: the timing shape runs backwards for notes that are held, not for taps. Switching it on switches settings-both-timing-rings off; the name of that setting appears in the description. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string BackwardHoldRings();

            /// <summary>
            /// Where: Settings, under the name settings-backward-hold-rings
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(BackwardHoldRings), "description")]
            public static partial string BackwardHoldRingsDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-backward-hold-rings, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(BackwardHoldRings), "search")]
            public static partial string BackwardHoldRingsSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: both directions of the timing shape are drawn at once. Switching it on switches settings-backward-hold-rings off; the name of that setting appears in the description. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string BothTimingRings();

            /// <summary>
            /// Where: Settings, under the name settings-both-timing-rings
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(BothTimingRings), "description")]
            public static partial string BothTimingRingsDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-both-timing-rings, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(BothTimingRings), "search")]
            public static partial string BothTimingRingsSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: the size of the closing timing shape at the moment it shows up .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string RingStartingSize();

            /// <summary>
            /// Where: Settings, under the name settings-ring-starting-size
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(RingStartingSize), "description")]
            public static partial string RingStartingSizeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-ring-starting-size, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(RingStartingSize), "search")]
            public static partial string RingStartingSizeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: how the speed of the closing timing shape changes on its way. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string RingCurve();

            /// <summary>
            /// Where: Settings, under the name settings-ring-curve
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(RingCurve), "description")]
            public static partial string RingCurveDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-ring-curve, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(RingCurve), "search")]
            public static partial string RingCurveSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
            /// Means: a motion curve: constant speed. The other game uses the same curve names.
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string RingCurveLinear();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
            /// Means: a motion curve: starts slow, ends fast. The other game uses the same curve names.
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string RingCurveCubicIn();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
            /// Means: a motion curve: starts fast, ends slow. The other game uses the same curve names.
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string RingCurveCubicOut();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
            /// Means: a motion curve: slow at both ends, moderate curve. The other game uses the same curve names.
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string RingCurveCubicInout();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
            /// Means: a motion curve: starts very slow, ends very fast. The other game uses the same curve names.
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string RingCurveExpoIn();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
            /// Means: a motion curve: starts very fast, ends very slow. The other game uses the same curve names.
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string RingCurveExpoOut();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
            /// Means: a motion curve: slow at both ends, steep curve. The other game uses the same curve names.
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string RingCurveExpoInout();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
            /// Means: a motion curve: bounces like a ball as it arrives. The other game uses the same curve names.
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string RingCurveBounceOut();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
            /// Means: a motion curve: goes a little past the end and comes back. The other game uses the same curve names.
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string RingCurveOvershoot();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
            /// Means: a motion curve: moves in jumps, like a ticking beat counter. The other game uses the same curve names.
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string RingCurveStepped();

            // ---------------------------------------------------------------- notes appearing and disappearing

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: how long a note takes to become fully visible. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string NoteAppearTime();

            /// <summary>
            /// Where: Settings, under the name settings-note-appear-time
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(NoteAppearTime), "description")]
            public static partial string NoteAppearTimeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-note-appear-time, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(NoteAppearTime), "search")]
            public static partial string NoteAppearTimeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: how long a hit note takes to vanish. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string NoteVanishTime();

            /// <summary>
            /// Where: Settings, under the name settings-note-vanish-time
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(NoteVanishTime), "description")]
            public static partial string NoteVanishTimeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-note-vanish-time, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(NoteVanishTime), "search")]
            public static partial string NoteVanishTimeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: the timing shape disappears before the hit time, which makes the game harder .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string RingVanishingEarly();

            /// <summary>
            /// Where: Settings, under the name settings-ring-vanishing-early
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(RingVanishingEarly), "description")]
            public static partial string RingVanishingEarlyDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-ring-vanishing-early, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(RingVanishingEarly), "search")]
            public static partial string RingVanishingEarlySearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: how early on its way the timing shape finishes fading out; greyed out unless settings-ring-vanishing-early is on, and the description names that setting .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string RingVanishPoint();

            /// <summary>
            /// Where: Settings, under the name settings-ring-vanish-point
            /// Means: says what the setting does and which other setting it needs
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(RingVanishPoint), "description")]
            public static partial string RingVanishPointDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-ring-vanish-point, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(RingVanishPoint), "search")]
            public static partial string RingVanishPointSearch();

            // ---------------------------------------------------------------- screen response to presses and hits

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: pressed keys move down a little. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string KeyPressMotion();

            /// <summary>
            /// Where: Settings, under the name settings-key-press-motion
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(KeyPressMotion), "description")]
            public static partial string KeyPressMotionDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-key-press-motion, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(KeyPressMotion), "search")]
            public static partial string KeyPressMotionSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: strength of the light around a key while it is pressed. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). The skin editor shows the same setting. .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string PressedKeyLight();

            /// <summary>
            /// Where: Settings and skin editor, under the name settings-pressed-key-light
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(PressedKeyLight), "description")]
            public static partial string PressedKeyLightDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-pressed-key-light, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(PressedKeyLight), "search")]
            public static partial string PressedKeyLightSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: strength of the light that flashes when a note is hit. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). The skin editor shows the same setting. .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string NoteHitLight();

            /// <summary>
            /// Where: Settings and skin editor, under the name settings-note-hit-light
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(NoteHitLight), "description")]
            public static partial string NoteHitLightDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-note-hit-light, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(NoteHitLight), "search")]
            public static partial string NoteHitLightSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: small flying bits on each hit. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). The skin editor shows the same setting. .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string HitParticles();

            /// <summary>
            /// Where: Settings and skin editor, under the name settings-hit-particles
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(HitParticles), "description")]
            public static partial string HitParticlesDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-hit-particles, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(HitParticles), "search")]
            public static partial string HitParticlesSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: where the word that rates each hit (the judgment) is shown .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string JudgmentPosition();

            /// <summary>
            /// Where: Settings, under the name settings-judgment-position
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(JudgmentPosition), "description")]
            public static partial string JudgmentPositionDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-judgment-position, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(JudgmentPosition), "search")]
            public static partial string JudgmentPositionSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, a choice in the list of settings-judgment-position
            /// Means: one fixed place on the playfield (above the keyboard in RhythmTyper, centered in the lanes in Mania)
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string JudgmentPositionPlayfield();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, a choice in the list of settings-judgment-position
            /// Means: at the key that was hit
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string JudgmentPositionNote();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: size of the hit rating words .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string JudgmentSize();

            /// <summary>
            /// Where: Settings, under the name settings-judgment-size
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(JudgmentSize), "description")]
            public static partial string JudgmentSizeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-judgment-size, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(JudgmentSize), "search")]
            public static partial string JudgmentSizeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: two sliders, marked X and Y; greyed out unless settings-judgment-position-playfield is chosen. .description-unavailable shows while greyed out and names that choice. .search holds words that find this setting in the search box.
            /// Room: name about 32 letters, one line; description about 40 letters a line, 3 lines at most
            /// </summary>
            public static partial string JudgmentNudge();

            /// <summary>
            /// Where: Settings, under the name settings-judgment-nudge
            /// Means: says what the setting does
            /// Room: about 40 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(JudgmentNudge), "description")]
            public static partial string JudgmentNudgeDescription();

            /// <summary>
            /// Where: Settings, under the name settings-judgment-nudge while the row is greyed out
            /// Means: says what the setting does and which choice it needs
            /// Room: about 40 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(JudgmentNudge), "description-unavailable")]
            public static partial string JudgmentNudgeUnavailable();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-judgment-nudge, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(JudgmentNudge), "search")]
            public static partial string JudgmentNudgeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: no word is shown for the two best hit ratings; their names must match play.ftl. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string BestJudgmentsOff();

            /// <summary>
            /// Where: Settings, under the name settings-best-judgments-off
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(BestJudgmentsOff), "description")]
            public static partial string BestJudgmentsOffDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-best-judgments-off, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(BestJudgmentsOff), "search")]
            public static partial string BestJudgmentsOffSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: whether the word for the very best hit rating is shown; its name must match play.ftl. .description-unavailable shows while greyed out and names settings-best-judgments-off. .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string TopJudgmentShown();

            /// <summary>
            /// Where: Settings, under the name settings-top-judgment-shown
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(TopJudgmentShown), "description")]
            public static partial string TopJudgmentShownDescription();

            /// <summary>
            /// Where: Settings, under the name settings-top-judgment-shown while the row is greyed out
            /// Means: says what the setting does and which other setting it needs
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(TopJudgmentShown), "description-unavailable")]
            public static partial string TopJudgmentShownUnavailable();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-top-judgment-shown, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(TopJudgmentShown), "search")]
            public static partial string TopJudgmentShownSearch();

            // ---------------------------------------------------------------- typed text parts and storyboards

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: how long a part with running text takes to appear and disappear. At zero the value reads common-switch-off. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string TypingFadeTime();

            /// <summary>
            /// Where: Settings, under the name settings-typing-fade-time
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(TypingFadeTime), "description")]
            public static partial string TypingFadeTimeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-typing-fade-time, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(TypingFadeTime), "search")]
            public static partial string TypingFadeTimeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: a sign that warns while the Caps Lock key is on. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string CapsLockWarning();

            /// <summary>
            /// Where: Settings, under the name settings-caps-lock-warning
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(CapsLockWarning), "description")]
            public static partial string CapsLockWarningDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-caps-lock-warning, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(CapsLockWarning), "search")]
            public static partial string CapsLockWarningSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: the keyboard key that opens a box for typing that does not count for the score. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
            /// Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
            /// </summary>
            public static partial string FreeTypingKey();

            /// <summary>
            /// Where: Settings, under the name settings-free-typing-key
            /// Means: says what the setting does
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(FreeTypingKey), "description")]
            public static partial string FreeTypingKeyDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-free-typing-key, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(FreeTypingKey), "search")]
            public static partial string FreeTypingKeySearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: whether the animated pictures that come with a song are drawn; hit rating is the same either way. A mention of the off state must use the same word as common-switch-off. .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string StoryboardEffects();

            /// <summary>
            /// Where: Settings, under the name settings-storyboard-effects
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(StoryboardEffects), "description")]
            public static partial string StoryboardEffectsDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-storyboard-effects, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(StoryboardEffects), "search")]
            public static partial string StoryboardEffectsSearch();

            // ---------------------------------------------------------------- player and scores

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: the player's own name, typed into a text box .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string PlayerName();

            /// <summary>
            /// Where: Settings, under the name settings-player-name
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(PlayerName), "description")]
            public static partial string PlayerNameDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-player-name, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(PlayerName), "search")]
            public static partial string PlayerNameSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row; its name also titles the toasts about the picture
            /// Means: the picture shown for the player. 'Avatars' is the name of a folder on disk (settings-picture-folder). The button profile-choose-picture types profile-picture-search-query into the search box, which must find this row. .search holds words that find this setting
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string ProfilePicture();

            /// <summary>
            /// Where: Settings, under the name settings-profile-picture
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(ProfilePicture), "description")]
            public static partial string ProfilePictureDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-profile-picture, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(ProfilePicture), "search")]
            public static partial string ProfilePictureSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, a choice in the list of settings-profile-picture
            /// Means: no picture: the first letter of the player's name is drawn instead. The other choices are image file names.
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string ProfilePictureInitials();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: the row for adding a new picture. .description-drop replaces the description where the system has no file window, and is also sent as a pop-up message. PNG, JPEG and WebP are file types. .search holds words that find this setting in the search box.
            /// Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
            /// </summary>
            public static partial string PictureFile();

            /// <summary>
            /// Where: Settings, under the name settings-picture-file
            /// Means: says what the setting does
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(PictureFile), "description")]
            public static partial string PictureFileDescription();

            /// <summary>
            /// Where: Settings, under the name settings-picture-file, and the pop-up message where the system has no file window
            /// Means: says where to put a picture by hand
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(PictureFile), "description-drop")]
            public static partial string PictureFileDrop();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-picture-file, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(PictureFile), "search")]
            public static partial string PictureFileSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, the button on the row settings-picture-file
            /// Means: opens a file window to pick a picture
            /// Room: the button grows with the text; about 20 letters keeps the row readable
            /// </summary>
            public static partial string ChoosePictureFile();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row; its name also titles the toast settings-picture-folder-failed
            /// Means: the folder on disk where the pictures are kept. The name also titles a pop-up message. .search holds words that find this setting in the search box.
            /// Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
            /// </summary>
            public static partial string PictureFolder();

            /// <summary>
            /// Where: Settings, under the name settings-picture-folder
            /// Means: says what the setting does
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(PictureFolder), "description")]
            public static partial string PictureFolderDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-picture-folder, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(PictureFolder), "search")]
            public static partial string PictureFolderSearch();

            /// <summary>
            /// Where: Settings, section settings-section-during-play, one setting row
            /// Means: scores are shown as judged at the usual level of judging, whatever level they were played at. R7 is the name of that level. .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string ComparisonLevelScores();

            /// <summary>
            /// Where: Settings, under the name settings-comparison-level-scores
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(ComparisonLevelScores), "description")]
            public static partial string ComparisonLevelScoresDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-comparison-level-scores, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(ComparisonLevelScores), "search")]
            public static partial string ComparisonLevelScoresSearch();

            // ---------------------------------------------------------------- note colours by beat

            /// <summary>
            /// Where: Settings, section settings-section-note-colours, one setting row
            /// Means: notes get a colour that tells where in the musical beat they fall. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string BeatColouring();

            /// <summary>
            /// Where: Settings, under the name settings-beat-colouring
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(BeatColouring), "description")]
            public static partial string BeatColouringDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-beat-colouring, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(BeatColouring), "search")]
            public static partial string BeatColouringSearch();

            /// <summary>
            /// Where: Settings, section settings-section-note-colours, one setting row
            /// Means: how a note that is not exactly on a beat line is assigned to one; the description names the three choices, which must match common-beat-rounding-closest, common-beat-rounding-following and common-beat-rounding-song-grid. .search holds words that find this setting
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string BeatRounding();

            /// <summary>
            /// Where: Settings, under the name settings-beat-rounding
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(BeatRounding), "description")]
            public static partial string BeatRoundingDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-beat-rounding, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(BeatRounding), "search")]
            public static partial string BeatRoundingSearch();

            /// <summary>
            /// Where: Settings, section settings-section-note-colours, one setting row
            /// Means: held notes are coloured by beat as well .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string HoldBeatColouring();

            /// <summary>
            /// Where: Settings, under the name settings-hold-beat-colouring
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(HoldBeatColouring), "description")]
            public static partial string HoldBeatColouringDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-hold-beat-colouring, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(HoldBeatColouring), "search")]
            public static partial string HoldBeatColouringSearch();

            /// <summary>
            /// Where: Settings, section settings-section-note-colours, one setting row
            /// Means: notes that must be pressed at the same moment get a special colour .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string TogetherNoteColour();

            /// <summary>
            /// Where: Settings, under the name settings-together-note-colour
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(TogetherNoteColour), "description")]
            public static partial string TogetherNoteColourDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-together-note-colour, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(TogetherNoteColour), "search")]
            public static partial string TogetherNoteColourSearch();

            /// <summary>
            /// Where: Settings, section settings-section-note-colours, one setting row
            /// Means: held notes are left out when deciding which notes are pressed together. The skin editor shows the same setting. .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string TogetherIgnoreHolds();

            /// <summary>
            /// Where: Settings and skin editor, under the name settings-together-ignore-holds
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(TogetherIgnoreHolds), "description")]
            public static partial string TogetherIgnoreHoldsDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-together-ignore-holds, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(TogetherIgnoreHolds), "search")]
            public static partial string TogetherIgnoreHoldsSearch();

            // ---------------------------------------------------------------- volume

            /// <summary>
            /// Where: Settings, section settings-section-sound; also the name under the large dial of the volume control at the left edge, over any screen
            /// Means: volume of everything at once .search holds words that find this setting in the search box.
            /// Room: about 14 letters under the dial
            /// </summary>
            public static partial string OverallVolume();

            /// <summary>
            /// Where: Settings, under the name settings-overall-volume
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(OverallVolume), "description")]
            public static partial string OverallVolumeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-overall-volume, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(OverallVolume), "search")]
            public static partial string OverallVolumeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-sound; also the name under the second dial of the volume control
            /// Means: volume of the songs .search holds words that find this setting in the search box.
            /// Room: about 10 letters under the dial
            /// </summary>
            public static partial string MusicVolume();

            /// <summary>
            /// Where: Settings, under the name settings-music-volume
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(MusicVolume), "description")]
            public static partial string MusicVolumeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-music-volume, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(MusicVolume), "search")]
            public static partial string MusicVolumeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-sound; also the name under the third dial of the volume control
            /// Means: volume of the sounds played on hits .search holds words that find this setting in the search box.
            /// Room: about 10 letters under the dial
            /// </summary>
            public static partial string HitSoundVolume();

            /// <summary>
            /// Where: Settings, under the name settings-hit-sound-volume
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(HitSoundVolume), "description")]
            public static partial string HitSoundVolumeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-hit-sound-volume, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(HitSoundVolume), "search")]
            public static partial string HitSoundVolumeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-sound; also the name under the fourth dial of the volume control
            /// Means: volume of the sounds menus make .search holds words that find this setting in the search box.
            /// Room: about 10 letters under the dial
            /// </summary>
            public static partial string MenuClickVolume();

            /// <summary>
            /// Where: Settings, under the name settings-menu-click-volume
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(MenuClickVolume), "description")]
            public static partial string MenuClickVolumeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-menu-click-volume, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(MenuClickVolume), "search")]
            public static partial string MenuClickVolumeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-sound, one setting row
            /// Means: keeps song pitch steady when playback speed changes; off lets pitch rise and fall with speed. .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string KeepPitch();

            /// <summary>
            /// Where: Settings, under the name settings-keep-pitch
            /// Means: says what the setting does when on and when off
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(KeepPitch), "description")]
            public static partial string KeepPitchDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-keep-pitch, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(KeepPitch), "search")]
            public static partial string KeepPitchSearch();

            // ---------------------------------------------------------------- timing and judging

            /// <summary>
            /// Where: Settings, section settings-section-timing, one setting row
            /// Means: moves the sound earlier or later to make up for the computer's delay; in milliseconds. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string MusicTimingShift();

            /// <summary>
            /// Where: Settings, under the name settings-music-timing-shift
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(MusicTimingShift), "description")]
            public static partial string MusicTimingShiftDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-music-timing-shift, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(MusicTimingShift), "search")]
            public static partial string MusicTimingShiftSearch();

            /// <summary>
            /// Where: Settings, section settings-section-timing, one setting row
            /// Means: moves what is drawn earlier or later to make up for screen delay. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string VisualTimingShift();

            /// <summary>
            /// Where: Settings, under the name settings-visual-timing-shift
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(VisualTimingShift), "description")]
            public static partial string VisualTimingShiftDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-visual-timing-shift, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(VisualTimingShift), "search")]
            public static partial string VisualTimingShiftSearch();

            /// <summary>
            /// Where: Settings, section settings-section-timing, one setting row
            /// Means: an extra correction used only when rating the letting go of a held note; refers to settings-music-timing-shift .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string ReleaseTimingShift();

            /// <summary>
            /// Where: Settings, under the name settings-release-timing-shift
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(ReleaseTimingShift), "description")]
            public static partial string ReleaseTimingShiftDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-release-timing-shift, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(ReleaseTimingShift), "search")]
            public static partial string ReleaseTimingShiftSearch();

            /// <summary>
            /// Where: Settings, section settings-section-timing, one setting row
            /// Means: pause before a song begins. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string StartWaitTime();

            /// <summary>
            /// Where: Settings, under the name settings-start-wait-time
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(StartWaitTime), "description")]
            public static partial string StartWaitTimeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-start-wait-time, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(StartWaitTime), "search")]
            public static partial string StartWaitTimeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-timing, one setting row
            /// Means: pause before a restarted song begins. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string RetryWaitTime();

            /// <summary>
            /// Where: Settings, under the name settings-retry-wait-time
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(RetryWaitTime), "description")]
            public static partial string RetryWaitTimeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-retry-wait-time, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(RetryWaitTime), "search")]
            public static partial string RetryWaitTimeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-timing, one setting row; the mod menu has a row with the same name and description
            /// Means: the game's own name for its scale of timing strictness, levels R1 to R13. RhythmTyper is the typing mode. The mod menu has a row with the same name and description. .description-unavailable shows while greyed out and names the setting settings-rhythm-typer-numbers. .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string JudgingStrictness();

            /// <summary>
            /// Where: Settings and mod menu, under the name settings-judging-strictness
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(JudgingStrictness), "description")]
            public static partial string JudgingStrictnessDescription();

            /// <summary>
            /// Where: Settings, under the name settings-judging-strictness while the row is greyed out
            /// Means: says what the setting does and which other setting it needs
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(JudgingStrictness), "description-unavailable")]
            public static partial string JudgingStrictnessUnavailable();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-judging-strictness, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(JudgingStrictness), "search")]
            public static partial string JudgingStrictnessSearch();

            /// <summary>
            /// Where: Settings, section settings-section-timing, a choice in the list of settings-judging-strictness; the mod menu lists the same
            /// Means: the most forgiving level. Levels without a remark show only their number
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            /// <param name="level">the level number with its letter, such as R1, R7 or R13</param>
            public static partial string JudgingStrictnessLoosest(string level);

            /// <summary>
            /// Where: Settings, section settings-section-timing, a choice in the list of settings-judging-strictness; the mod menu lists the same
            /// Means: the level used when the game is new and for comparing plays. Levels without a remark show only their number
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            /// <param name="level">the level number with its letter, such as R1, R7 or R13</param>
            public static partial string JudgingStrictnessDefault(string level);

            /// <summary>
            /// Where: Settings, section settings-section-timing, a choice in the list of settings-judging-strictness; the mod menu lists the same
            /// Means: the least forgiving level. Levels without a remark show only their number
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            /// <param name="level">the level number with its letter, such as R1, R7 or R13</param>
            public static partial string JudgingStrictnessTightest(string level);

            /// <summary>
            /// Where: Settings, section settings-section-timing, one setting row; the mod menu shows the same name and description on its row for this switch
            /// Means: replaces each chart's timing strictness number (OD, overall difficulty) with one the player picks; typing mode, and only while the rating system of Rhythm Typer is chosen. RhythmTyper is the name of that mode. .description-unavailable shows while greyed out and names settings-rhythm-typer-numbers. .search holds words that find this setting
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string ForcedDifficulty();

            /// <summary>
            /// Where: Settings and mod menu, under the name settings-forced-difficulty
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(ForcedDifficulty), "description")]
            public static partial string ForcedDifficultyDescription();

            /// <summary>
            /// Where: Settings, under the name settings-forced-difficulty while the row is greyed out
            /// Means: says what the setting does and which other setting it needs
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(ForcedDifficulty), "description-unavailable")]
            public static partial string ForcedDifficultyUnavailable();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-forced-difficulty, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(ForcedDifficulty), "search")]
            public static partial string ForcedDifficultySearch();

            /// <summary>
            /// Where: Settings, section settings-section-timing, one setting row
            /// Means: the number used by settings-forced-difficulty, 0 to 11. The two longer descriptions show while greyed out; they name the settings settings-rhythm-typer-numbers and settings-forced-difficulty. .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string ForcedDifficultyValue();

            /// <summary>
            /// Where: Settings, under the name settings-forced-difficulty-value
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(ForcedDifficultyValue), "description")]
            public static partial string ForcedDifficultyValueDescription();

            /// <summary>
            /// Where: Settings, under the name settings-forced-difficulty-value while the rating system rules the row out
            /// Means: says what the setting does and which other setting it needs
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(ForcedDifficultyValue), "description-unavailable")]
            public static partial string ForcedDifficultyValueUnavailable();

            /// <summary>
            /// Where: Settings, under the name settings-forced-difficulty-value while the switch settings-forced-difficulty is off
            /// Means: says what the setting does and which switch it needs
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(ForcedDifficultyValue), "description-switch-first")]
            public static partial string ForcedDifficultyValueSwitchFirst();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-forced-difficulty-value, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(ForcedDifficultyValue), "search")]
            public static partial string ForcedDifficultyValueSearch();

            /// <summary>
            /// Where: Settings, section settings-section-timing, one setting row
            /// Means: the row that leads to the rulesets screen .search holds words that find this setting in the search box.
            /// Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
            /// </summary>
            public static partial string ScoringRuleSets();

            /// <summary>
            /// Where: Settings, under the name settings-scoring-rule-sets
            /// Means: says what the setting does
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(ScoringRuleSets), "description")]
            public static partial string ScoringRuleSetsDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-scoring-rule-sets, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(ScoringRuleSets), "search")]
            public static partial string ScoringRuleSetsSearch();

            /// <summary>
            /// Where: Settings, section settings-section-timing, the button on the row settings-scoring-rule-sets
            /// Means: opens the rulesets screen
            /// Room: the button grows with the text; about 20 letters keeps the row readable
            /// </summary>
            public static partial string OpenRulesets();

            // ---------------------------------------------------------------- the game window and redraw speed

            /// <summary>
            /// Where: Settings, section settings-section-screen, one setting row
            /// Means: whether the game runs in a window or fills the screen .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string WindowMode();

            /// <summary>
            /// Where: Settings, under the name settings-window-mode
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(WindowMode), "description")]
            public static partial string WindowModeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-window-mode, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(WindowMode), "search")]
            public static partial string WindowModeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-screen, a choice in the list of settings-window-mode
            /// Means: the game sits in a normal window
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string WindowModeWindowed();

            /// <summary>
            /// Where: Settings, section settings-section-screen, a choice in the list of settings-window-mode
            /// Means: the game covers the whole screen
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string WindowModeFullscreen();

            /// <summary>
            /// Where: Settings, section settings-section-screen, one setting row
            /// Means: how many pictures per second the game may draw at most. The three descriptions belong to the three kinds of choice: matched to the screen, a multiple of the screen, no cap. .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string FrameLimit();

            /// <summary>
            /// Where: Settings, under the name settings-frame-limit while the choice is matched to the screen
            /// Means: says what the chosen limit does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(FrameLimit), "description-screen-match")]
            public static partial string FrameLimitScreenMatchDescription();

            /// <summary>
            /// Where: Settings, under the name settings-frame-limit while the choice is a multiple of the screen
            /// Means: says what the chosen limit does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            /// <param name="fps">a number of frames per second, such as 240</param>
            [TextPart(nameof(FrameLimit), "description-multiple")]
            public static partial string FrameLimitMultipleDescription(string fps);

            /// <summary>
            /// Where: Settings, under the name settings-frame-limit while there is no cap
            /// Means: says what the chosen limit does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(FrameLimit), "description-uncapped")]
            public static partial string FrameLimitUncappedDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-frame-limit, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(FrameLimit), "search")]
            public static partial string FrameLimitSearch();

            /// <summary>
            /// Where: Settings, section settings-section-screen, a choice in the list of settings-frame-limit
            /// Means: draws in step with the screen; a common technical name
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string FrameLimitScreenMatch();

            /// <summary>
            /// Where: Settings, section settings-section-screen, a choice in the list of settings-frame-limit
            /// Means: a cap of so many times the screen refresh rate, with the resulting number
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            /// <param name="multiple">2, 4 or 8</param>
            /// <param name="fps">the frames per second that gives, such as 480</param>
            public static partial string FrameLimitMultiple(int multiple, string fps);

            /// <summary>
            /// Where: Settings, section settings-section-screen, a choice in the list of settings-frame-limit
            /// Means: no cap at all
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string FrameLimitUncapped();

            /// <summary>
            /// Where: Settings, section settings-section-screen, one setting row
            /// Means: a small number of frames per second is drawn during the game .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string FrameCounter();

            /// <summary>
            /// Where: Settings, under the name settings-frame-counter
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(FrameCounter), "description")]
            public static partial string FrameCounterDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-frame-counter, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(FrameCounter), "search")]
            public static partial string FrameCounterSearch();

            // ---------------------------------------------------------------- which difficulty and score numbers are shown

            /// <summary>
            /// Where: Settings, section settings-section-difficulty-numbers, one setting row
            /// Means: when on, the other game's own difficulty stars and performance points are shown; when off, OpenRT's own two numbers, named in the description with their short forms. The description says what the off state gives, with the same word for off as common-switch-off. .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string RhythmTyperNumbers();

            /// <summary>
            /// Where: Settings, under the name settings-rhythm-typer-numbers
            /// Means: says what the switch gives while it is off
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(RhythmTyperNumbers), "description")]
            public static partial string RhythmTyperNumbersDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-rhythm-typer-numbers, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(RhythmTyperNumbers), "search")]
            public static partial string RhythmTyperNumbersSearch();

            // ---------------------------------------------------------------- settings from the other game

            /// <summary>
            /// Where: Settings, section settings-section-bring-over, one setting row
            /// Means: the row for reading a settings file of the other game Rhythm Typer. .description-drop replaces the description where the system has no file window, and is also sent as a pop-up message. .search holds words that find this setting in the search box.
            /// Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
            /// </summary>
            public static partial string OtherGameFile();

            /// <summary>
            /// Where: Settings, under the name settings-other-game-file
            /// Means: says what the setting does
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(OtherGameFile), "description")]
            public static partial string OtherGameFileDescription();

            /// <summary>
            /// Where: Settings, under the name settings-other-game-file, and the pop-up message where the system has no file window
            /// Means: says to drop the file onto the window
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(OtherGameFile), "description-drop")]
            public static partial string OtherGameFileDrop();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-other-game-file, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(OtherGameFile), "search")]
            public static partial string OtherGameFileSearch();

            /// <summary>
            /// Where: Settings, section settings-section-bring-over, the button on the row settings-other-game-file
            /// Means: opens a file window to pick the settings file
            /// Room: the button grows with the text; about 20 letters keeps the row readable
            /// </summary>
            public static partial string ChooseSettingsFile();

            // ---------------------------------------------------------------- folders the player connected

            /// <summary>
            /// Where: Settings, section settings-section-bring-over, one setting row
            /// Means: the row for adding a folder of songs that stays where it is, nothing is copied; a chart is one playable song file. .description-no-picker replaces the description where the system has no folder window and is also sent as a toast; library.json is a file name. .search holds words that find this setting
            /// Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
            /// </summary>
            public static partial string NewSongFolder();

            /// <summary>
            /// Where: Settings, under the name settings-new-song-folder
            /// Means: says what the setting does
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(NewSongFolder), "description")]
            public static partial string NewSongFolderDescription();

            /// <summary>
            /// Where: Settings, under the name settings-new-song-folder, and the toast where the system has no folder window
            /// Means: says how to add a folder by hand
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(NewSongFolder), "description-no-picker")]
            public static partial string NewSongFolderNoPicker();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-new-song-folder, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(NewSongFolder), "search")]
            public static partial string NewSongFolderSearch();

            /// <summary>
            /// Where: Settings, section settings-section-bring-over, the button on the row settings-new-song-folder
            /// Means: opens a folder window
            /// Room: the button grows with the text; about 20 letters keeps the row readable
            /// </summary>
            public static partial string AddSongFolder();

            /// <summary>
            /// Where: Settings, section settings-section-bring-over, one setting row, and the title of the toasts about it
            /// Means: the songs of the game osu!lazer on this computer, which can be played here without copying them. A switch, or the button settings-choose-osu-lazer-folder while the game does not find osu!lazer. .search holds words that find this setting
            /// Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
            /// </summary>
            public static partial string OsuLazerLibrary();

            /// <summary>
            /// Where: Settings, under the name settings-osu-lazer-library
            /// Means: says what the switch does; shows until the songs are counted
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(OsuLazerLibrary), "description")]
            public static partial string OsuLazerLibraryDescription();

            /// <summary>
            /// Where: Settings, under the name settings-osu-lazer-library
            /// Means: how many songs osu!lazer has with charts of osu!mania, whether the switch is on or off; they stay where they are
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            /// <param name="count">a number, such as 1,200</param>
            [TextPart(nameof(OsuLazerLibrary), "description-songs")]
            public static partial string OsuLazerSongs(int count);

            /// <summary>
            /// Where: Settings, under the name settings-osu-lazer-library
            /// Means: the library was there before and is not now, mostly because its drive is not connected; the songs come back by themselves
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(OsuLazerLibrary), "description-away")]
            public static partial string OsuLazerAway();

            /// <summary>
            /// Where: Settings, under the name settings-osu-lazer-library
            /// Means: osu!lazer is newer or older than OpenRT knows, so the songs read before stay and no new ones come
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(OsuLazerLibrary), "description-other-version")]
            public static partial string OsuLazerOtherVersion();

            /// <summary>
            /// Where: Settings, under the name settings-osu-lazer-library
            /// Means: the file in which osu!lazer lists its songs could not be read; the songs read before stay
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(OsuLazerLibrary), "description-damaged")]
            public static partial string OsuLazerDamaged();

            /// <summary>
            /// Where: Settings, under the name settings-osu-lazer-library, beside the button settings-choose-osu-lazer-folder
            /// Means: osu!lazer is not where it usually is, so the player has to say where
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(OsuLazerLibrary), "description-missing")]
            public static partial string OsuLazerMissing();

            /// <summary>
            /// Where: Settings, under the name settings-osu-lazer-library
            /// Means: as .description-missing, where the system has no folder window, so the button does nothing
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(OsuLazerLibrary), "description-no-picker")]
            public static partial string OsuLazerNoPicker();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-osu-lazer-library, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(OsuLazerLibrary), "search")]
            public static partial string OsuLazerSearch();

            /// <summary>
            /// Where: Settings, section settings-section-bring-over, the button on the row settings-osu-lazer-library
            /// Means: opens a folder window
            /// Room: the button grows with the text; about 20 letters keeps the row readable
            /// </summary>
            public static partial string ChooseOsuLazerFolder();

            /// <summary>
            /// Where: Settings, section settings-section-bring-over, one setting row (one per added folder; the line under it is the full path)
            /// Means: one folder the player has added. .search holds words that find this setting in the search box.
            /// Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
            /// </summary>
            /// <param name="folder">the last part of the folder path, such as Songs</param>
            public static partial string SongFolder(string folder);

            /// <summary>
            /// Where: Settings, under the name settings-song-folder, in place of the path
            /// Means: the folder was not there, or was empty, when the game last read the songs, mostly because its drive is not connected; F5 in Song Select reads them again
            /// Room: about 48 letters a line, 3 lines at most; a long path is cut
            /// </summary>
            /// <param name="path">the full path of the folder</param>
            [TextPart(nameof(SongFolder), "description-away")]
            public static partial string SongFolderAway(string path);

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-song-folder, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(SongFolder), "search")]
            public static partial string SongFolderSearch();

            /// <summary>
            /// Where: Settings, section settings-section-bring-over, one setting row
            /// Means: as settings-song-folder, when two added folders have the same last part
            /// Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
            /// </summary>
            /// <param name="folder">the last part of the folder path</param>
            /// <param name="number">2, 3 and so on</param>
            public static partial string SongFolderRepeated(string folder, int number);

            /// <summary>
            /// Where: Settings, under the name settings-song-folder, in place of the path
            /// Means: the folder is being searched; how many songs were found so far
            /// Room: description about 48 letters a line, 3 lines at most
            /// </summary>
            /// <param name="count">a number, such as 1,200</param>
            public static partial string SongFolderSearching(int count);

            /// <summary>
            /// Where: Settings, under the name settings-song-folder, in place of the path
            /// Means: the folder's songs are being read; how many are done, out of all
            /// Room: description about 48 letters a line, 3 lines at most
            /// </summary>
            /// <param name="done">a number, such as 250</param>
            /// <param name="total">a number, such as 1,830</param>
            public static partial string SongFolderReading(int done, int total);

            /// <summary>
            /// Where: Settings, under the name settings-song-folder, in place of the path
            /// Means: some folders inside were not searched: too deep down, or the game may not open them
            /// Room: description about 48 letters a line, 3 lines at most
            /// </summary>
            /// <param name="count">how many folders were left out</param>
            /// <param name="folder">the full path of the added folder</param>
            public static partial string SongFolderSkipped(int count, string folder);

            /// <summary>
            /// Where: Settings, section settings-section-bring-over, one setting row
            /// Means: stands in for a folder name when the path is blank; not expected to show in normal use
            /// Room: about 20 letters
            /// </summary>
            public static partial string SongFolderUnnamed();

            // ---------------------------------------------------------------- lane modes: general settings

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, one setting row
            /// Means: the speed of falling notes; the value is pixels per second .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string ScrollSpeed();

            /// <summary>
            /// Where: Settings, under the name settings-scroll-speed
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(ScrollSpeed), "description")]
            public static partial string ScrollSpeedDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-scroll-speed, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(ScrollSpeed), "search")]
            public static partial string ScrollSpeedSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, one setting row
            /// Means: reverses the direction of the notes; the targets sit at the hit line .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string NotesRiseUp();

            /// <summary>
            /// Where: Settings, under the name settings-notes-rise-up
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(NotesRiseUp), "description")]
            public static partial string NotesRiseUpDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-notes-rise-up, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(NotesRiseUp), "search")]
            public static partial string NotesRiseUpSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, one setting row
            /// Means: some key counts have an extra turntable lane (scratch); this puts it left or right .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string ScratchSide();

            /// <summary>
            /// Where: Settings, under the name settings-scratch-side
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(ScratchSide), "description")]
            public static partial string ScratchSideDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-scratch-side, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(ScratchSide), "search")]
            public static partial string ScratchSideSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, a choice in the list of settings-scratch-side
            /// Means: at the left edge
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string ScratchSideLeft();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, a choice in the list of settings-scratch-side
            /// Means: at the right edge
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string ScratchSideRight();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, one setting row
            /// Means: the height of the line where notes are hit, as a percentage .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string HitLinePosition();

            /// <summary>
            /// Where: Settings, under the name settings-hit-line-position
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(HitLinePosition), "description")]
            public static partial string HitLinePositionDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-hit-line-position, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(HitLinePosition), "search")]
            public static partial string HitLinePositionSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, one setting row
            /// Means: charts made for two halves, one for each hand, are drawn with a gap in the middle of the lanes; off draws them as one block
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string SplitPlayfield();

            /// <summary>
            /// Where: Settings, under the name settings-split-playfield
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(SplitPlayfield), "description")]
            public static partial string SplitPlayfieldDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-split-playfield, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(SplitPlayfield), "search")]
            public static partial string SplitPlayfieldSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, one setting row
            /// Means: what the colors of Mania notes show: the lane a note falls in, or where in the musical beat it lies .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string ManiaNoteColours();

            /// <summary>
            /// Where: Settings, under the name settings-mania-note-colours
            /// Means: says what the setting does; a skin can make this choice itself
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(ManiaNoteColours), "description")]
            public static partial string ManiaNoteColoursDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-mania-note-colours, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(ManiaNoteColours), "search")]
            public static partial string ManiaNoteColoursSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, one setting row
            /// Means: what color a long note has after the player let go of it, in Mania .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string ManiaLetGoColour();

            /// <summary>
            /// Where: Settings, under the name settings-mania-let-go-colour
            /// Means: says what the color is used for
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(ManiaLetGoColour), "description")]
            public static partial string ManiaLetGoColourDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-mania-let-go-colour, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(ManiaLetGoColour), "search")]
            public static partial string ManiaLetGoColourSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, one setting row
            /// Means: how a long note looks while the player holds it again after letting go, in Mania .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string ManiaHeldAgain();

            /// <summary>
            /// Where: Settings, under the name settings-mania-held-again
            /// Means: says what the choice decides
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(ManiaHeldAgain), "description")]
            public static partial string ManiaHeldAgainDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-mania-held-again, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(ManiaHeldAgain), "search")]
            public static partial string ManiaHeldAgainSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, one setting row
            /// Means: the color of a long note held again; listed while settings-held-again-own-colour is chosen .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string ManiaHeldAgainColour();

            /// <summary>
            /// Where: Settings, under the name settings-mania-held-again-colour
            /// Means: says what the color is used for
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(ManiaHeldAgainColour), "description")]
            public static partial string ManiaHeldAgainColourDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-mania-held-again-colour, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(ManiaHeldAgainColour), "search")]
            public static partial string ManiaHeldAgainColourSearch();

            /// <summary>
            /// Where: Settings, one choice of settings-mania-held-again
            /// Means: the long note looks like one held from the start
            /// Room: about 24 letters, one line
            /// </summary>
            public static partial string HeldAgainLightsUp();

            /// <summary>
            /// Where: Settings, one choice of settings-mania-held-again
            /// Means: the long note keeps the color it has after being let go
            /// Room: about 24 letters, one line
            /// </summary>
            public static partial string HeldAgainAsLetGo();

            /// <summary>
            /// Where: Settings, one choice of settings-mania-held-again
            /// Means: the long note gets a color the player picks in settings-mania-held-again-colour
            /// Room: about 24 letters, one line
            /// </summary>
            public static partial string HeldAgainOwnColour();

            // ---------------------------------------------------------------- lane modes: settings for one key count

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, one setting row
            /// Means: picks the key count (choices such as 4K or 7K+1) whose own settings the rows below change .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string EditedKeymode();

            /// <summary>
            /// Where: Settings, under the name settings-edited-keymode
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(EditedKeymode), "description")]
            public static partial string EditedKeymodeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-edited-keymode, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(EditedKeymode), "search")]
            public static partial string EditedKeymodeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, one setting row
            /// Means: this key count gets its own note speed instead of settings-scroll-speed .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string OwnScrollSpeed();

            /// <summary>
            /// Where: Settings, under the name settings-own-scroll-speed
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(OwnScrollSpeed), "description")]
            public static partial string OwnScrollSpeedDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-own-scroll-speed, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(OwnScrollSpeed), "search")]
            public static partial string OwnScrollSpeedSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, one setting row
            /// Means: the note speed of this key count. .description-unavailable shows while greyed out and names settings-own-scroll-speed. .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string KeymodeScrollSpeed();

            /// <summary>
            /// Where: Settings, under the name settings-keymode-scroll-speed
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(KeymodeScrollSpeed), "description")]
            public static partial string KeymodeScrollSpeedDescription();

            /// <summary>
            /// Where: Settings, under the name settings-keymode-scroll-speed while the row is greyed out
            /// Means: says what the setting does and which other setting it needs
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(KeymodeScrollSpeed), "description-unavailable")]
            public static partial string KeymodeScrollSpeedUnavailable();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-keymode-scroll-speed, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(KeymodeScrollSpeed), "search")]
            public static partial string KeymodeScrollSpeedSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, one setting row
            /// Means: which way notes move for this key count; the other choices are common-scroll-down and common-scroll-up
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string KeymodeNoteDirection();

            /// <summary>
            /// Where: Settings, under the name settings-keymode-note-direction
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(KeymodeNoteDirection), "description")]
            public static partial string KeymodeNoteDirectionDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-keymode-note-direction, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(KeymodeNoteDirection), "search")]
            public static partial string KeymodeNoteDirectionSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, a choice in the list of settings-keymode-note-direction
            /// Means: follow the general setting settings-notes-rise-up
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string KeymodeNoteDirectionInherited();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, one setting row
            /// Means: turntable lane side for this key count .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string KeymodeScratchSide();

            /// <summary>
            /// Where: Settings, under the name settings-keymode-scratch-side
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(KeymodeScratchSide), "description")]
            public static partial string KeymodeScratchSideDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-keymode-scratch-side, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(KeymodeScratchSide), "search")]
            public static partial string KeymodeScratchSideSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, a choice in the list of settings-keymode-scratch-side
            /// Means: follow the general setting settings-scratch-side
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string KeymodeScratchSideInherited();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, a choice in the list of settings-keymode-scratch-side
            /// Means: at the left edge
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string KeymodeScratchSideLeft();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, a choice in the list of settings-keymode-scratch-side
            /// Means: at the right edge
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string KeymodeScratchSideRight();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, one setting row
            /// Means: whether this key count draws charts made for two halves with a gap in the middle; the general setting is settings-split-playfield
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string KeymodeSplitPlayfield();

            /// <summary>
            /// Where: Settings, under the name settings-keymode-split-playfield
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(KeymodeSplitPlayfield), "description")]
            public static partial string KeymodeSplitPlayfieldDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-keymode-split-playfield, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(KeymodeSplitPlayfield), "search")]
            public static partial string KeymodeSplitPlayfieldSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, a choice in the list of settings-keymode-split-playfield
            /// Means: follow the general setting settings-split-playfield
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string KeymodeSplitPlayfieldInherited();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, a choice in the list of settings-keymode-split-playfield
            /// Means: with a gap between the two halves
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string KeymodeSplitPlayfieldHalves();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, a choice in the list of settings-keymode-split-playfield
            /// Means: all lanes side by side without a gap
            /// Room: about 20 letters, one line (dropdown list and closed box)
            /// </summary>
            public static partial string KeymodeSplitPlayfieldBlock();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, one setting row
            /// Means: this key count gets its own hit line height instead of settings-hit-line-position .search holds words that find this setting in the search box.
            /// Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
            /// </summary>
            public static partial string OwnHitLine();

            /// <summary>
            /// Where: Settings, under the name settings-own-hit-line
            /// Means: says what the setting does
            /// Room: about 65 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(OwnHitLine), "description")]
            public static partial string OwnHitLineDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-own-hit-line, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(OwnHitLine), "search")]
            public static partial string OwnHitLineSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, one setting row
            /// Means: the hit line height of this key count. .description-unavailable shows while greyed out and names settings-own-hit-line. .search holds words that find this setting in the search box.
            /// Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
            /// </summary>
            public static partial string KeymodeHitLine();

            /// <summary>
            /// Where: Settings, under the name settings-keymode-hit-line
            /// Means: says what the setting does
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(KeymodeHitLine), "description")]
            public static partial string KeymodeHitLineDescription();

            /// <summary>
            /// Where: Settings, under the name settings-keymode-hit-line while the row is greyed out
            /// Means: says what the setting does and which other setting it needs
            /// Room: about 42 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(KeymodeHitLine), "description-unavailable")]
            public static partial string KeymodeHitLineUnavailable();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-keymode-hit-line, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(KeymodeHitLine), "search")]
            public static partial string KeymodeHitLineSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, one setting row
            /// Means: the row that removes all own settings of the chosen key count .search holds words that find this setting in the search box.
            /// Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
            /// </summary>
            public static partial string OwnKeymodeReset();

            /// <summary>
            /// Where: Settings, under the name settings-own-keymode-reset
            /// Means: says what the setting does
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(OwnKeymodeReset), "description")]
            public static partial string OwnKeymodeResetDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-own-keymode-reset, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(OwnKeymodeReset), "search")]
            public static partial string OwnKeymodeResetSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-modes, the button on the row settings-own-keymode-reset
            /// Means: this key count goes back to the general settings
            /// Room: the button grows with the text; about 20 letters keeps the row readable
            /// </summary>
            public static partial string ResetKeymodeSettings();

            /// <summary>
            /// Where: title of a toast with the button common-take-back-change, after settings-reset-keymode-settings
            /// Means: this key count has no settings of its own any more
            /// Room: about 30 letters, one line
            /// </summary>
            public static partial string KeymodeWasReset();

            /// <summary>
            /// Where: body under settings-keymode-was-reset; the key Ctrl+Z takes the reset back
            /// Means: which key count uses the general settings now
            /// Room: about 50 letters, one line
            /// </summary>
            /// <param name="keymode">common-mode-keys or common-mode-keys-scratch</param>
            [TextPart(nameof(KeymodeWasReset), "detail")]
            public static partial string KeymodeWasResetDetail(string keymode);

            // ---------------------------------------------------------------- lane keys

            /// <summary>
            /// Where: Settings, section settings-section-lane-keys, one setting row
            /// Means: picks the key count whose keys the rows below change .search holds words that find this setting in the search box.
            /// Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
            /// </summary>
            public static partial string KeysKeymode();

            /// <summary>
            /// Where: Settings, under the name settings-keys-keymode
            /// Means: says what the setting does
            /// Room: about 50 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(KeysKeymode), "description")]
            public static partial string KeysKeymodeDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-keys-keymode, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(KeysKeymode), "search")]
            public static partial string KeysKeymodeSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-keys, one setting row
            /// Means: the key that plays one lane, counted from the left .search holds words that find this setting in the search box.
            /// Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
            /// </summary>
            /// <param name="lane">1, 2, 3 and so on</param>
            public static partial string LaneKey(int lane);

            /// <summary>
            /// Where: Settings, under the name settings-lane-key
            /// Means: says what the setting does
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            /// <param name="lane">1, 2, 3 and so on</param>
            [TextPart(nameof(LaneKey), "description")]
            public static partial string LaneKeyDescription(int lane);

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-lane-key, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(LaneKey), "search")]
            public static partial string LaneKeySearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-keys, one setting row
            /// Means: the key for the single turntable lane .search holds words that find this setting in the search box.
            /// Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
            /// </summary>
            public static partial string ScratchKey();

            /// <summary>
            /// Where: Settings, under the name settings-scratch-key
            /// Means: says what the setting does
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(ScratchKey), "description")]
            public static partial string ScratchKeyDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-scratch-key and settings-scratch-key-numbered, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(ScratchKey), "search")]
            public static partial string ScratchKeySearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-keys, one setting row
            /// Means: the same row when there are two turntable lanes; search words as settings-scratch-key
            /// Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
            /// </summary>
            /// <param name="number">1 or 2</param>
            public static partial string ScratchKeyNumbered(int number);

            /// <summary>
            /// Where: Settings, under the name settings-scratch-key-numbered
            /// Means: says what the setting does
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(ScratchKeyNumbered), "description")]
            public static partial string ScratchKeyNumberedDescription();

            /// <summary>
            /// Where: Settings, section settings-section-lane-keys, one setting row
            /// Means: a second key for the same turntable lane, so two fingers can take turns .search holds words that find this setting in the search box.
            /// Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
            /// </summary>
            public static partial string ScratchSecondKey();

            /// <summary>
            /// Where: Settings, under the name settings-scratch-second-key
            /// Means: says what the setting does
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(ScratchSecondKey), "description")]
            public static partial string ScratchSecondKeyDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-scratch-second-key and settings-scratch-second-key-numbered, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(ScratchSecondKey), "search")]
            public static partial string ScratchSecondKeySearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-keys, one setting row
            /// Means: the same row when there are two turntable lanes; search words as settings-scratch-second-key
            /// Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
            /// </summary>
            /// <param name="number">1 or 2</param>
            public static partial string ScratchSecondKeyNumbered(int number);

            /// <summary>
            /// Where: Settings, under the name settings-scratch-second-key-numbered
            /// Means: says what the setting does
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(ScratchSecondKeyNumbered), "description")]
            public static partial string ScratchSecondKeyNumberedDescription();

            /// <summary>
            /// Where: Settings, section settings-section-lane-keys, one setting row
            /// Means: the row that puts the standard keys back for the chosen key count .search holds words that find this setting in the search box.
            /// Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
            /// </summary>
            public static partial string LaneKeysReset();

            /// <summary>
            /// Where: Settings, under the name settings-lane-keys-reset
            /// Means: says what the setting does
            /// Room: about 48 letters a line, 3 lines at most
            /// </summary>
            [TextPart(nameof(LaneKeysReset), "description")]
            public static partial string LaneKeysResetDescription();

            /// <summary>
            /// Where: not shown; typed into the search box of Settings
            /// Means: words that find settings-lane-keys-reset, single words separated by commas
            /// Room: 6 words at most
            /// </summary>
            [TextPart(nameof(LaneKeysReset), "search")]
            public static partial string LaneKeysResetSearch();

            /// <summary>
            /// Where: Settings, section settings-section-lane-keys, the button on the row settings-lane-keys-reset
            /// Means: puts the standard keys back
            /// Room: the button grows with the text; about 20 letters keeps the row readable
            /// </summary>
            public static partial string ResetLaneKeys();

            /// <summary>
            /// Where: title of a toast with the button common-take-back-change, after settings-reset-lane-keys
            /// Means: this key count has the standard keys again
            /// Room: about 30 letters, one line
            /// </summary>
            public static partial string LaneKeysWereReset();

            /// <summary>
            /// Where: body under settings-lane-keys-were-reset; the key Ctrl+Z takes the reset back
            /// Means: which key count has the standard keys now
            /// Room: about 50 letters, one line
            /// </summary>
            /// <param name="keymode">common-mode-keys or common-mode-keys-scratch</param>
            [TextPart(nameof(LaneKeysWereReset), "detail")]
            public static partial string LaneKeysWereResetDetail(string keymode);

            // ---------------------------------------------------------------- choosing a key

            /// <summary>
            /// Where: Settings, a row where a keyboard key is assigned (settings-section-lane-keys and settings-free-typing-key), the button text
            /// Means: the game waits for the player to press the key to assign
            /// Room: about 15 letters; the button widens beyond
            /// </summary>
            public static partial string KeyWaiting();

            /// <summary>
            /// Where: Settings, a row where a keyboard key is assigned (settings-section-lane-keys and settings-free-typing-key), the button text
            /// Means: no key is assigned
            /// Room: about 15 letters
            /// </summary>
            public static partial string KeyUnbound();

            /// <summary>
            /// Where: Settings, a row where a keyboard key is assigned (settings-section-lane-keys and settings-free-typing-key), small remark under the row
            /// Means: the player tried to remove the first key of a lane, which is not allowed
            /// Room: about 50 letters, one line
            /// </summary>
            public static partial string LaneKeyRequired();

            /// <summary>
            /// Where: Settings, a row where a keyboard key is assigned (settings-section-lane-keys and settings-free-typing-key), small remark under the row
            /// Means: the pressed key was refused because the game already uses it (note keys, Esc and others)
            /// Room: about 50 letters, one line
            /// </summary>
            public static partial string KeyUsedInPlay();

            /// <summary>
            /// Where: Settings, a row where a keyboard key is assigned (settings-section-lane-keys and settings-free-typing-key), small remark under the row
            /// Means: the pressed key is of a kind that cannot play a lane, such as a function key
            /// Room: about 50 letters, one line
            /// </summary>
            public static partial string LaneKeyRefused();

            /// <summary>
            /// Where: Settings, a row where a keyboard key is assigned (settings-section-lane-keys and settings-free-typing-key), small remark under the row
            /// Means: the pressed key already plays a different lane
            /// Room: about 50 letters, one line
            /// </summary>
            public static partial string LaneKeyTaken();

            // ---------------------------------------------------------------- around the rows: search, buttons, counts

            /// <summary>
            /// Where: Settings (side panel and full page), grey text in the empty search box
            /// Means: says what the box is for
            /// Room: about 25 letters, one line
            /// </summary>
            public static partial string SearchBox();

            /// <summary>
            /// Where: Settings (side panel and full page), title over the rows while searching
            /// Means: the rows below are those found
            /// Room: about 13 letters, one line, cut off beyond
            /// </summary>
            public static partial string SearchResults();

            /// <summary>
            /// Where: Settings (side panel and full page), line under the title while searching
            /// Means: how many settings were found and in how many sections
            /// Room: about 80 letters in the panel, 110 on the full page, one line, cut off beyond; settings-search-other-mode may follow on the same line
            /// </summary>
            /// <param name="settings">number found, such as 4</param>
            /// <param name="query">what the player typed</param>
            /// <param name="sections">number of sections, such as 2</param>
            public static partial string SearchMatches(int settings, string query, int sections);

            /// <summary>
            /// Where: Settings (side panel and full page), line under the title while searching
            /// Means: the search found nothing
            /// Room: about 80 letters, one line; settings-search-other-mode may follow
            /// </summary>
            /// <param name="query">what the player typed</param>
            public static partial string SearchEmpty(string query);

            /// <summary>
            /// Where: Settings (side panel and full page), added after settings-search-matches or settings-search-empty, one space between
            /// Means: settings of the other mode of play also fit the search but are hidden; the button settings-switch-listed-mode shows them, and the text names that button
            /// Room: what is left of the line, about 50 letters
            /// </summary>
            /// <param name="count">number of hidden finds</param>
            /// <param name="mode">common-typing-mode or common-lane-mode</param>
            public static partial string SearchOtherMode(int count, string mode);

            /// <summary>
            /// Where: Settings (side panel and full page), button at the foot of the section list; each press moves to the next choice
            /// Means: which mode of play has its settings listed; $mode is common-typing-mode, common-lane-mode or settings-listed-mode-all
            /// Room: about 18 letters, one line
            /// </summary>
            /// <param name="mode">common-typing-mode, common-lane-mode or settings-listed-mode-all</param>
            public static partial string SwitchListedMode(string mode);

            /// <summary>
            /// Where: Settings, full page, right end of the line of key hints
            /// Means: how many settings are listed in all
            /// Room: about 15 letters; left out when there is no room
            /// </summary>
            /// <param name="count">such as 80</param>
            public static partial string SettingCount(int count);

            /// <summary>
            /// Where: Settings side panel, words over the arrow button beside the search box while the pointer is on it
            /// Means: the button enlarges the panel to the whole screen
            /// Room: free, one line
            /// </summary>
            public static partial string OpenPageTip();

            /// <summary>
            /// Where: Settings full page, words over the arrow button beside the search box while the pointer is on it
            /// Means: the button shrinks the page to the side panel
            /// Room: free, one line
            /// </summary>
            public static partial string OpenPanelTip();

            /// <summary>
            /// Where: as $mode in settings-switch-listed-mode
            /// Means: no mode is filtered out
            /// Room: about 8 letters
            /// </summary>
            public static partial string ListedModeAll();

            // ---------------------------------------------------------------- key hints at the foot of the panel and page

            /// <summary>
            /// Where: Settings (side panel and full page), key hints at the foot
            /// Means: beside the up and down arrows while searching
            /// Room: about 16 letters; several hints share one line
            /// </summary>
            public static partial string ChooseResult();

            /// <summary>
            /// Where: Settings (side panel and full page), key hints at the foot
            /// Means: beside Enter while searching: shows the marked find in its own section
            /// Room: about 16 letters; several hints share one line
            /// </summary>
            public static partial string OpenResult();

            /// <summary>
            /// Where: Settings (side panel and full page), key hints at the foot
            /// Means: stands on a key cap while the game waits for a key, in front of settings-assign-key; names no particular key
            /// Room: about 16 letters; several hints share one line
            /// </summary>
            public static partial string AnyKey();

            /// <summary>
            /// Where: Settings (side panel and full page), key hints at the foot
            /// Means: beside settings-any-key: the pressed key gets assigned
            /// Room: about 16 letters; several hints share one line
            /// </summary>
            public static partial string AssignKey();

            /// <summary>
            /// Where: Settings (side panel and full page), key hints at the foot
            /// Means: beside Backspace while the game waits for a key: the row ends up with no key
            /// Room: about 16 letters; several hints share one line
            /// </summary>
            public static partial string RemoveKey();

            /// <summary>
            /// Where: Settings, full page only, key hints at the foot
            /// Means: beside Enter on the row settings-other-game-file: opens the file window
            /// Room: about 16 letters; several hints share one line
            /// </summary>
            public static partial string ChooseFile();

            // ---------------------------------------------------------------- pop-up messages started from settings

            /// <summary>
            /// Where: toast under settings-picture-folder
            /// Means: the file manager could not be started on that folder; Avatars is the folder name
            /// Room: about 45 letters a line, wraps
            /// </summary>
            public static partial string PictureFolderFailed();

            // ---------------------------------------------------------------- import report: names of the other game's settings

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the version number written in the file itself
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedFileVersion();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the day the file was made
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedFileDate();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: volume of everything; here it is settings-overall-volume
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedOverallVolume();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: volume of songs; here it is settings-music-volume
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedMusicVolume();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: how loud hit sounds are; here it is settings-hit-sound-volume
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedHitSoundVolume();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: volume of menu sounds; here it is settings-menu-click-volume
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedMenuClickVolume();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: volume of the metronome
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedBeatClickVolume();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: whether the metronome ticks
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedBeatClickSwitch();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: whether the metronome marks the first beat of a bar
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedFirstBeatAccent();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: whether songs start playing by themselves in menus
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedMusicAutostart();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: sound stops while the game is not the window in use
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedSilenceInBackground();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: hit sounds that come with a song
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedSongHitSounds();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: whether hit sounds play at the moment written in the song instead of at the key press
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedHitSoundTiming();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: which collection of hit sounds is used
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedHitSoundPack();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: here it is settings-release-timing-shift
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedReleaseTimingShift();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: timing corrections of songs shared over the internet
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedSharedTimingCorrections();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: where the on-screen keyboard sits, left to right
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedKeyboardSidewaysPosition();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: where the on-screen keyboard sits, top to bottom
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedKeyboardHeightPosition();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: how far each key row is shifted sideways against the others
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedRowShifts();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: here it is settings-keyboard-halves-gap
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedKeyboardHalvesGap();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: here it is settings-keyboard-layout
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedKeyboardLayout();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: fixes the place of added keys on keyboards with up to 30 extra keys (the game calls them 30k)
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedExtraKeyPlacing();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the other game's name for how early notes show; here it is settings-note-lead-time
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedNoteLeadTime();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: here it is settings-ring-starting-size
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedRingStartingSize();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: here it is settings-backward-timing-ring
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedBackwardTimingRing();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: here it is settings-ring-vanishing-early
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedRingVanishingEarly();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: here it is settings-ring-vanish-point
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedRingVanishPoint();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: how round the corners of rounded keys are
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedCornerRounding();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: here it is settings-idle-key-opacity
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedIdleKeyOpacity();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: whether song pictures are drawn out of focus
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedSoftFocusBackgrounds();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the drawing of the sound wave along the time bar of the song editor
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedEditorSoundGraph();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: how thick the lines between linked notes are
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedNoteLinkThickness();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: length of the spikes drawn on mines (notes not to hit)
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedMineSpikeLength();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: how long burst notes (a fast run on one key) take to disappear
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedBurstNoteVanishing();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: light effects on hits; an old switch
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedHitLightEffects();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: whether sliders allow unusual values
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedWiderValueRanges();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: here it is settings-forced-difficulty
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedForcedDifficultySwitch();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: how long the timing shape takes to become visible; removed from the other game
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedRingAppearTime();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: an outdated switch for colouring notes by beat
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedOldBeatColouring();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: playing songs faster or slower
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedSpeedChange();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: playing by touching the screen
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedTouchScreenPlay();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: a game modifier that reverses the song or notes (a mod)
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedReverseModifier();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: a modifier that puts notes on random keys
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedRandomNoteModifier();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: a modifier that flips the keys from side to side
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedMirrorSideways();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: a modifier that flips the key rows
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedMirrorUpsideDown();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the speed factor the player picked for songs
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedChosenSongSpeed();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the sound keeps its pitch when the speed changes
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedToneUnchanged();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: here it is settings-forced-difficulty-value
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedChosenDifficultyValue();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: size of the whole interface
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedMenuZoom();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the named menu style of the other game
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedMenuTheme();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the background colour of that style
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedThemeBackdrop();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the highlight colour of that style; becomes settings-own-highlight-colour here
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedThemeHighlightColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: score bars in one colour each
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedPlainScoreBars();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: everything but the notes is hidden while playing
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedHiddenPlayOverlay();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: size of the bar that shows how early or late hits are
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedTimingMeterSize();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: a counter of performance points (pp) during a song
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedRunningPointsCounter();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: shows scores in the newer score system, called ScoreV2
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedSecondScoreSystem();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: a list of top scores shown while playing
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedPlayScoreBoard();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: extra statistics on the screen after a song
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedResultStatistics();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: performance points (pp) shown in the bar at the top
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedTopBarPoints();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: messages about new versions of the game
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedUpdateNotices();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the other game's limit of pictures per second; here the player uses settings-frame-limit
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedFrameLimit();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: a browser drawing option that lowers delay
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedLowDelayDrawing();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: other players online cannot see the player
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedOnlineHiding();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the key that goes back
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedLeaveKey();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the key that restarts a song
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedRetryKey();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the key that pauses
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedPauseKey();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the key that switches full screen
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedFullscreenKey();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the key that picks the marked item
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedConfirmChoiceKey();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the key that picks a song by chance
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedRandomSongKey();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the key that opens the score list
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedScoreBoardKey();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: how visible the song picture is; becomes settings-play-background-darkening
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedSongPictureVisibility();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: whether songs play their background video
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedVideoSwitch();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: how visible that video is
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedVideoVisibility();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: music volume in the song editor
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedEditorMusicVolume();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: hit sound volume in the song editor
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedEditorHitVolume();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: how visible the song picture is in the song editor
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedEditorPictureVisibility();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the older form of the time bar in the song editor
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedEditorOldTimeline();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the editor steps forward after a note is set
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedEditorAutoAdvance();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: which kind of skin the player used
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedSkinKind();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the name of the skin the player used
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedSkinName();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: colour of keys
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedKeyColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: colour of the outline of keys
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedKeyEdgeColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: how thick the outline of keys is
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedKeyEdgeWidth();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: colour of a key while pressed
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedPressedKeyColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outline colour of a pressed key
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedPressedEdgeColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: colour of a key under the mouse pointer
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedPointedKeyColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outline colour of a key under the pointer
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedPointedEdgeColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: whether letters are drawn on keys
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedKeyLettersSwitch();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: colour of the letters on keys
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedLetterColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: letter colour on a pressed key
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedPressedLetterColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: letter colour on a key under the pointer
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedPointedLetterColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: colour of the closing timing shape
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedRingColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: line width of the timing shape
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedRingLineWidth();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: colour of the light around the timing shape
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedRingLightColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: colour of a timing shape that is selected
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedRingSelectedColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: colour of a note that must be held
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedHoldNoteColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outline colour of a held note
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedHoldEdgeColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: colour while the note is being held
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedHeldNoteColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: how see-through held notes are
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedHoldNoteOpacity();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: how thick held notes are drawn
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedHoldNoteWidth();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: whether notes pressed at once get their own colour; here it is settings-together-note-colour
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedTogetherNoteSwitch();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: here it is settings-together-ignore-holds
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedTogetherWithoutHolds();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the colour of notes pressed at once
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedTogetherNoteColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: colour of the light around such notes
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedTogetherNoteLight();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: here it is settings-beat-rounding
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedBeatRounding();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: here it is settings-hold-beat-colouring
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedHoldBeatColouring();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outdated colour of held notes in beat colouring
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedFormerHoldShade();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outdated colour of a note being held in beat colouring
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedFormerHeldShade();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outdated see-through value of held notes in beat colouring
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedFormerHoldOpacity();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outdated outline colour of keys
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedOldEdgeColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outdated letter colour
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedOldLetterColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outdated letter size
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedOldLetterSize();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outdated background colour
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedOldBackdropColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outdated key colour
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedOldKeyColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outdated colour of a pressed key
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedOldPressedColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outdated colour of a key under the pointer
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedOldPointedColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outdated colour of the timing shape
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedOldRingColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outdated colour of held notes
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedOldHoldColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outdated colour of a note being held
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedOldHeldColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: a colour for each key separately
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedPerKeyColours();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: a pressed colour for each key separately
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedPerKeyPressed();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: an outline colour for each key separately
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedPerKeyEdges();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: a letter colour for each key separately
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedPerKeyLetters();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: an under-the-pointer colour for each key separately
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedPerKeyPointed();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: a timing shape colour for each key separately
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedPerKeyRings();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: a held note colour for each key separately
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedPerKeyHolds();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: a while-holding colour for each key separately
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedPerKeyHeld();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outdated colour of the light of a pressed key
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedOldPressedLight();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outdated colour of an unbroken held note
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedOutdatedHoldColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outdated colour of an unbroken note being held
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedOutdatedHeldColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outdated see-through value of an unbroken held note
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedOutdatedHoldOpacity();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: text size in the parts where the player types running text
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedTypedTextSize();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: empty room inside the edge of that text box
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedTextBoxPadding();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: fill colour of that text box
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedTextBoxColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: outline colour of that text box
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedTextBoxEdge();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: colour of a letter typed correctly
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedRightLetterColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: colour of a letter typed wrongly
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedMistypedLetterColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: colour of the letter to type now
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedPresentLetterColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: colour of letters still to come
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedLaterLetterColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: colour of the bar that shows the time left
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedCountdownBarColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: colour of the used-up part of that bar
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedCountdownTrackColour();

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: the colour for one fraction of a beat
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            /// <param name="division">1, 2, 3, 4, 6, 8, 12 or 16</param>
            public static partial string ImportedBeatColour(string division);

            /// <summary>
            /// Where: Report of settings-section-bring-over, first column of a line
            /// Means: one keyboard layout the player made
            /// Room: about 36 letters, one line, fixed-width type, cut off beyond
            /// </summary>
            public static partial string ImportedOwnLayout();

            // ---------------------------------------------------------------- values of sliders

            /// <summary>
            /// Where: beside sliders and number fields
            /// Means: a time in seconds, and the number comes first: a number field takes the value to edit from the start
            /// Room: about 9 characters with the number
            /// </summary>
            /// <param name="value">a number</param>
            public static partial string TimeSeconds(string value);

            /// <summary>
            /// Where: beside sliders and number fields
            /// Means: pixels per second
            /// Room: about 9 characters with the number
            /// </summary>
            /// <param name="value">a number</param>
            public static partial string SpeedPixels(string value);
        }
    }
}
