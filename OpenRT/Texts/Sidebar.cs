namespace OpenRT
{
    public static partial class Texts
    {
        /// <summary>
        /// The menu rail, the header of Song Select with its lists and panels, and the key hints (Resources/Texts/en/sidebar.ftl).
        /// </summary>
        public static partial class Sidebar
        {
            // ---------------------------------------------------------------- menu at the left edge

            /// <summary>
            /// Where: left edge of the screen, first button under the logo; its name shows under the icon, or on hover when the menu shows pictures without names
            /// Means: goes to the screen where a song is chosen and started
            /// Room: about 8 letters, one line
            /// </summary>
            public static partial string ChooseSong();

            /// <summary>
            /// Where: left edge of the screen, second button; name under the icon or on hover
            /// Means: opens the screen that plays music without a game
            /// Room: about 8 letters, one line; may need to match the title of the screen it opens
            /// </summary>
            public static partial string OpenMusic();

            /// <summary>
            /// Where: left edge of the screen, button under the one of common-music-screen; name under the icon or on hover; only in a game with a map server
            /// Means: opens the screen that searches and downloads maps
            /// Room: about 8 letters, one line; may need to match the title of the screen it opens
            /// </summary>
            public static partial string OpenMaps();

            /// <summary>
            /// Where: left edge of the screen, third button; name under the icon or on hover
            /// Means: opens the player's own page with rating and history
            /// Room: about 8 letters, one line; may need to match the title of the page it opens
            /// </summary>
            public static partial string OpenProfile();

            /// <summary>
            /// Where: left edge of the screen, fourth button; name under the icon or on hover
            /// Means: opens the part of the settings panel where songs, skins and settings from files and other games are brought in
            /// Room: about 8 letters, one line; may need to match the name of that part of the panel
            /// </summary>
            public static partial string AddFiles();

            /// <summary>
            /// Where: left edge of the screen, fifth button; name under the icon or on hover
            /// Means: opens the screen of the rulesets, which say how hits are judged and scored
            /// Room: about 8 letters, one line; may need to match the title of the screen it opens
            /// </summary>
            public static partial string OpenRulesets();

            /// <summary>
            /// Where: left edge of the screen, sixth button; name under the icon or on hover
            /// Means: opens the part of the settings panel where the looks of the game are chosen
            /// Room: about 8 letters, one line; may need to match the name of that part of the panel
            /// </summary>
            public static partial string OpenSkins();

            /// <summary>
            /// Where: button at the bottom of the left edge (name under the icon or on hover), and the Ctrl+O key hint at the bottom of Song Select
            /// Means: opens the settings panel
            /// Room: about 8 letters, one line; may need to match the title of the panel
            /// </summary>
            public static partial string OpenSettings();

            // ---------------------------------------------------------------- header: mode tabs

            /// <summary>
            /// Where: header at the top, last tab after the mode tabs, with a small arrow; only when the header cannot hold every mode
            /// Means: opens the list of the modes that have no tab of their own
            /// Room: about 8 letters, one line
            /// </summary>
            public static partial string ShowOtherModes();

            /// <summary>
            /// Where: header, a small heading in the list behind sidebar-show-other-modes, over the layouts with one number of lanes
            /// Means: the modes under it have this many lanes and share their songs
            /// Room: about 14 letters, one line; the number of songs stands to its right
            /// </summary>
            /// <param name="lanes">number of lanes, 2 or more, such as 8</param>
            public static partial string LanesHeading(int lanes);

            /// <summary>
            /// Where: header, a small heading in the list under the chosen mode tab, over one switch for each other layout
            /// Means: a switch that is on adds the songs made for that layout to the list of the layout in use
            /// Room: about 14 letters, one line
            /// </summary>
            public static partial string AlsoShow();

            // ---------------------------------------------------------------- header: music player

            /// <summary>
            /// Where: header, inside the music player in the middle, in place of a title and artist
            /// Means: the music player holds no song
            /// Room: about 35 letters, one line; cut with an ellipsis on a narrow window
            /// </summary>
            public static partial string PlayerEmpty();

            // ---------------------------------------------------------------- header: mods

            /// <summary>
            /// Where: header, the button of common-open-modifiers while at least one mod is on
            /// Means: shows which mods are on; a click opens the mod menu
            /// Room: about 22 letters in all, one line; cut with an ellipsis when longer
            /// </summary>
            /// <param name="mods">short mod names separated by commas, such as MR, NL</param>
            public static partial string ModsActive(string mods);

            // ---------------------------------------------------------------- header: speed control

            /// <summary>
            /// Where: floating tip under the speed control in the header of Song Select, while the pointer is over it at normal speed
            /// Means: tells the player that the mouse wheel or the minus and equals keys change the speed
            /// Room: about 34 letters, one line
            /// </summary>
            public static partial string SpeedStepTip();

            /// <summary>
            /// Where: floating tip under the speed control in the header of Song Select, while the pointer is over it at a speed other than normal
            /// Means: clicking the speed number returns playback to normal speed
            /// Room: about 30 letters, one line
            /// </summary>
            /// <param name="speed">common-speed-factor at normal speed, such as 1.00x</param>
            public static partial string SpeedResetTip(string speed);

            /// <summary>
            /// Where: floating tip under the speed control in the header of Song Select, while the pointer is over it at the slowest speed
            /// Means: the speed cannot go any slower
            /// Room: about 30 letters, one line
            /// </summary>
            /// <param name="speed">common-speed-factor at the lowest speed, such as 0.50x</param>
            public static partial string SpeedMinimumTip(string speed);

            /// <summary>
            /// Where: floating tip under the speed control in the header of Song Select, while the pointer is over it at the fastest speed
            /// Means: the speed cannot go any faster
            /// Room: about 30 letters, one line
            /// </summary>
            /// <param name="speed">common-speed-factor at the highest speed, such as 2.00x</param>
            public static partial string SpeedMaximumTip(string speed);

            // ---------------------------------------------------------------- header: the player's card

            /// <summary>
            /// Where: header, top right, second line of the card with the picture and name of the player
            /// Means: the current mode and the player's one rating in it
            /// Room: about 20 characters, one line, equal-width letters; cut when longer
            /// </summary>
            /// <param name="mode">name of the mode, such as 4K</param>
            /// <param name="rating">a number with two decimals, such as 14.82</param>
            public static partial string PlayerRating(string mode, string rating);

            /// <summary>
            /// Where: header, the same line as sidebar-player-rating
            /// Means: the player has no rating in the current mode
            /// Room: about 20 characters, one line, equal-width letters
            /// </summary>
            /// <param name="mode">name of the mode, such as 7K</param>
            public static partial string PlayerRatingMissing(string mode);

            // ---------------------------------------------------------------- header: button that shows the rules in use

            /// <summary>
            /// Where: header, button with a small arrow left of common-open-modifiers, while osu!mania rules are in use
            /// Means: plays are judged by osu!mania rules at this overall difficulty; a click opens the panel to change it
            /// Room: about 25 letters, one line; cut with an ellipsis when longer
            /// </summary>
            /// <param name="od">common-od-value, such as OD 8</param>
            public static partial string RulesOsu(string od);

            /// <summary>
            /// Where: header, the same button in the typing mode
            /// Means: which rules judge a play in the typing mode
            /// Room: about 25 letters, one line
            /// </summary>
            /// <param name="rules">common-rhythm-judge-level (such as R7), common-od-value, or common-chart-own-rules</param>
            public static partial string RulesTyping(string rules);

            /// <summary>
            /// Where: header, the same button in a key mode while Rhythm Judge rules are in use
            /// Means: plays are judged by Rhythm Judge, the game's own timing levels
            /// Room: about 25 letters, one line
            /// </summary>
            /// <param name="level">common-rhythm-judge-level, such as R7</param>
            public static partial string RulesRhythmJudge(string level);

            /// <summary>
            /// Where: header, the same button in a key mode while Etterna rules are in use
            /// Means: plays are judged as in Etterna at this judge level
            /// Room: about 25 letters, one line
            /// </summary>
            /// <param name="level">common-judge-level, such as J4</param>
            public static partial string RulesEtterna(string level);

            // ---------------------------------------------------------------- panel of the judging rules, under that button

            /// <summary>
            /// Where: heading at the top left of the panel
            /// Means: the panel chooses how hits are judged and what they are worth
            /// Room: about 24 letters, one line
            /// </summary>
            public static partial string JudgingRules();

            /// <summary>
            /// Where: top right of the panel, beside sidebar-judging-rules
            /// Means: the current mode and how many rulesets the game has in all
            /// Room: about 24 letters, one line
            /// </summary>
            /// <param name="mode">name of the mode, such as 4K</param>
            /// <param name="count">a number, such as 9</param>
            public static partial string JudgingRulesCount(string mode, int count);

            /// <summary>
            /// Where: first of the tabs in the panel
            /// Means: shows the choices of Rhythm Judge, the game's own timing levels
            /// Room: about 16 letters; cut with an ellipsis when longer
            /// </summary>
            public static partial string ShowRhythmJudgeRules();

            /// <summary>
            /// Where: second of the tabs in the panel, RhythmTyper mode only
            /// Means: switches to Official Rhythm Typer scoring and OD controls
            /// Room: about 16 letters; cut with an ellipsis when longer
            /// </summary>
            public static partial string ShowOfficialRtRules();

            /// <summary>
            /// Where: Official RT tab of the scoring panel, toggle row under the OD chips
            /// Means: when on, faster playback tightens hit windows and slower playback widens them, matching Rhythm Typer
            /// Room: about 24 letters, one line
            /// </summary>
            public static partial string SpeedScalesOd();

            /// <summary>
            /// Where: right side of sidebar-speed-scales-od when playback speed differs from normal
            /// Means: shows the active speed and the effective OD it produces
            /// Room: about 20 characters, equal-width letters
            /// </summary>
            /// <param name="speed">playback speed, such as 1.50x</param>
            /// <param name="od">effective OD with one decimal, such as 9.8</param>
            public static partial string SpeedScaledOdPreview(string speed, string od);

            /// <summary>
            /// Where: Official RT tab of the scoring panel, bottom right under the timing bar
            /// Means: how far off a hold release may be for a Perfect in Official Rhythm Typer
            /// Room: about 24 characters, equal-width letters
            /// </summary>
            /// <param name="ms">milliseconds with one decimal, such as 48.0</param>
            public static partial string OfficialHoldReleaseWindow(string ms);

            /// <summary>
            /// Where: second of the tabs in the panel, key modes only
            /// Means: shows the choices that judge as Etterna does, with its judge levels
            /// Room: about 16 letters; cut with an ellipsis when longer
            /// </summary>
            public static partial string ShowEtternaRules();

            /// <summary>
            /// Where: third of the tabs in the panel, key modes only
            /// Means: shows the choices that judge as osu!mania does, by overall difficulty
            /// Room: about 16 letters; cut with an ellipsis when longer
            /// </summary>
            public static partial string ShowOsuRules();

            /// <summary>
            /// Where: line under the tabs, on the Rhythm Judge tab, above the level buttons numbered 1 to 13
            /// Means: which end of the thirteen levels is lenient and which is tight
            /// Room: about 55 letters, one line
            /// </summary>
            public static partial string RhythmJudgeLevelsRange();

            /// <summary>
            /// Where: wide button at the top of the osu!mania tab, with common-od-value of the chart at its right
            /// Means: judges each chart at its own overall difficulty instead of one chosen number
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string ChooseChartOd();

            /// <summary>
            /// Where: osu!mania tab, bottom left under the coloured bar of hit time ranges
            /// Means: how far off a hit may be to earn the best osu!mania judgement
            /// Room: about 22 characters, equal-width letters
            /// </summary>
            /// <param name="ms">milliseconds with one decimal, such as 40.0</param>
            public static partial string TopWindow(string ms);

            /// <summary>
            /// Where: osu!mania tab, bottom right under the coloured bar of hit time ranges
            /// Means: how far off the end of a long note may be for the best judgement
            /// Room: about 24 characters, equal-width letters
            /// </summary>
            /// <param name="ms">milliseconds with one decimal, such as 60.0</param>
            public static partial string HoldEndWindow(string ms);

            /// <summary>
            /// Where: Rhythm Judge and Etterna tabs, left and right under the coloured bar of hit time ranges
            /// Means: how far off a hit may be for one judgement; shown for the tightest and the widest one
            /// Room: about 24 characters, equal-width letters
            /// </summary>
            /// <param name="judgement">name of a judgement, such as common-first-tier, or a name from a player's own ruleset</param>
            /// <param name="ms">milliseconds, such as 22.5</param>
            public static partial string JudgementWindow(string judgement, string ms);

            /// <summary>
            /// Where: button at the bottom left of the panel
            /// Means: opens the screen with every ruleset, where they can be edited and compared
            /// Room: about 30 letters, one line
            /// </summary>
            /// <param name="count">how many rulesets there are, such as 9</param>
            public static partial string OpenAllRulesets(int count);

            // ---------------------------------------------------------------- key hints at the bottom of Song Select

            /// <summary>
            /// Where: row of key hints, after the F3 key cap
            /// Means: the key moves to the next way of ordering the song list
            /// Room: about 14 letters, one line
            /// </summary>
            public static partial string ChangeOrder();

            /// <summary>
            /// Where: row of key hints, after the F5 key cap
            /// Means: the key loads the song folders again, for songs added or removed while the game runs
            /// Room: about 14 letters, one line
            /// </summary>
            public static partial string ReloadLibrary();

            /// <summary>
            /// Where: row of key hints, after the Ctrl+Tab key cap; only with more than one mode tab
            /// Means: the key goes to the next mode
            /// Room: about 14 letters, one line
            /// </summary>
            public static partial string SwitchMode();

            /// <summary>
            /// Where: row of key hints at the bottom of Song Select, after the -/= key cap
            /// Means: the keys make the song slower or faster
            /// Room: about 14 letters, one line
            /// </summary>
            public static partial string ChangeSpeed();
        }
    }
}
