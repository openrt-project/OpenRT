namespace OpenRT
{
    public static partial class Texts
    {
        /// <summary>The mod menu and the short marks of the mods (Resources/Texts/en/mods.ftl).</summary>
        public static partial class Mods
        {
            // ---------------------------------------------------------------- group headings

            /// <summary>
            /// Where: mod menu, small heading over a group of mods. May be shown in capitals
            /// Means: the mods under it make a song easier
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string EasierGroup();

            /// <summary>
            /// Where: mod menu, small heading over a group of mods. May be shown in capitals
            /// Means: the mods under it make a song harder
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string HarderGroup();

            /// <summary>
            /// Where: mod menu, small heading over a group of mods. May be shown in capitals
            /// Means: the mods under it change play in other ways, neither easier nor harder as such
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string OtherGroup();

            // ---------------------------------------------------------------- mods that change the speed

            /// <summary>
            /// Where: mod menu, name of one mod in its row
            /// Means: the mod that slows the song down and leaves the height of its sound unchanged
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string SlowerSpeed();

            /// <summary>
            /// Where: mod menu, second line of the row of mods-slower-speed
            /// Means: the song runs at three quarters of its speed and the music keeps its pitch
            /// Room: about 85 letters, one line, cut off with dots
            /// </summary>
            public static partial string SlowerSpeedTip();

            /// <summary>
            /// Where: small chip left of mods-slower-speed; also on the Mods button, the results screen and score lists
            /// Means: very short mark for mods-slower-speed. Players of rhythm games read such marks as codes
            /// Room: about 7 letters
            /// </summary>
            public static partial string SlowerSpeedBadge();

            /// <summary>
            /// Where: mod menu, name of one mod in its row
            /// Means: the mod that slows the song down and lets the music sound lower. A name known from other rhythm games
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string SlowerLowerPitch();

            /// <summary>
            /// Where: mod menu, second line of the row of mods-slower-lower-pitch
            /// Means: the song runs at three quarters of its speed and the music sounds lower
            /// Room: about 85 letters, one line, cut off with dots
            /// </summary>
            public static partial string SlowerLowerPitchTip();

            /// <summary>
            /// Where: small chip left of mods-slower-lower-pitch; also on the Mods button, the results screen and score lists
            /// Means: very short mark for mods-slower-lower-pitch. Players of rhythm games read such marks as codes
            /// Room: about 7 letters
            /// </summary>
            public static partial string SlowerLowerPitchBadge();

            /// <summary>
            /// Where: mod menu, name of one mod in its row
            /// Means: the mod that speeds the song up to 150 percent and keeps how it sounds. A name known from other rhythm games
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string FasterSpeed();

            /// <summary>
            /// Where: mod menu, second line of the row of mods-faster-speed
            /// Means: the song runs one and a half times as fast and the music keeps its pitch
            /// Room: about 85 letters, one line, cut off with dots
            /// </summary>
            public static partial string FasterSpeedTip();

            /// <summary>
            /// Where: small chip left of mods-faster-speed; also on the Mods button, the results screen and score lists
            /// Means: very short mark for mods-faster-speed. Players of rhythm games read such marks as codes
            /// Room: about 7 letters
            /// </summary>
            public static partial string FasterSpeedBadge();

            /// <summary>
            /// Where: mod menu, name of one mod in its row
            /// Means: the mod that speeds the song up and lets the music sound higher. A name known from other rhythm games
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string FasterHigherPitch();

            /// <summary>
            /// Where: mod menu, second line of the row of mods-faster-higher-pitch
            /// Means: the song runs one and a half times as fast and the music sounds much higher
            /// Room: about 85 letters, one line, cut off with dots
            /// </summary>
            public static partial string FasterHigherPitchTip();

            /// <summary>
            /// Where: small chip left of mods-faster-higher-pitch; also on the Mods button, the results screen and score lists
            /// Means: very short mark for mods-faster-higher-pitch. Players of rhythm games read such marks as codes
            /// Room: about 7 letters
            /// </summary>
            public static partial string FasterHigherPitchBadge();

            // ---------------------------------------------------------------- other mods

            /// <summary>
            /// Where: mod menu, second line of the row of common-automatic-play
            /// Means: the game presses every note by itself with a flawless result; the player does nothing
            /// Room: about 85 letters, one line, cut off with dots
            /// </summary>
            public static partial string AutomaticPlayTip();

            /// <summary>
            /// Where: small chip left of common-automatic-play; also on the Mods button, the results screen and score lists
            /// Means: very short mark for common-automatic-play. Players of rhythm games read such marks as codes
            /// Room: about 7 letters
            /// </summary>
            public static partial string AutomaticPlayBadge();

            /// <summary>
            /// Where: mod menu, small chip left of settings-forced-difficulty while that mod is off
            /// Means: very short mark for settings-forced-difficulty, read as a code. Once the mod is on, and on other screens, common-od-value shows
            /// Room: about 7 letters
            /// </summary>
            public static partial string FixedDifficultyBadge();

            /// <summary>
            /// Where: mod menu, name of one mod in its row
            /// Means: falling notes only: the lanes swap sides
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string ReversedLanes();

            /// <summary>
            /// Where: mod menu, second line of the row of mods-reversed-lanes
            /// Means: the order of the lanes is reversed; the lane of the turntable keeps its place
            /// Room: about 85 letters, one line, cut off with dots
            /// </summary>
            public static partial string ReversedLanesTip();

            /// <summary>
            /// Where: small chip left of mods-reversed-lanes; also on the Mods button, the results screen and score lists
            /// Means: very short mark for mods-reversed-lanes. Players of rhythm games read such marks as codes
            /// Room: about 7 letters
            /// </summary>
            public static partial string ReversedLanesBadge();

            /// <summary>
            /// Where: mod menu, name of one mod in its row
            /// Means: falling notes only: the lanes are put in a chance order
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string MixedLanes();

            /// <summary>
            /// Where: mod menu, second line of the row of mods-mixed-lanes
            /// Means: the lanes change places by chance, the same arrangement when a replay is shown; the lane of the turntable keeps its place
            /// Room: about 85 letters, one line, cut off with dots
            /// </summary>
            public static partial string MixedLanesTip();

            /// <summary>
            /// Where: small chip left of mods-mixed-lanes; also on the Mods button, the results screen and score lists
            /// Means: very short mark for mods-mixed-lanes. Players of rhythm games read such marks as codes
            /// Room: about 7 letters
            /// </summary>
            public static partial string MixedLanesBadge();

            /// <summary>
            /// Where: mod menu, name of one mod in its row
            /// Means: falling notes only: there is nothing to hold down
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string TapsOnly();

            /// <summary>
            /// Where: mod menu, second line of the row of mods-taps-only
            /// Means: every note that must be held becomes a single press
            /// Room: about 85 letters, one line, cut off with dots
            /// </summary>
            public static partial string TapsOnlyTip();

            /// <summary>
            /// Where: small chip left of mods-taps-only; also on the Mods button, the results screen and score lists
            /// Means: very short mark for mods-taps-only. Players of rhythm games read such marks as codes
            /// Room: about 7 letters
            /// </summary>
            public static partial string TapsOnlyBadge();

            /// <summary>
            /// Where: mod menu, name of one mod in its row
            /// Means: falling notes only: mines, notes that must not be pressed, are taken out
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string MineFree();

            /// <summary>
            /// Where: mod menu, second line of the row of mods-mine-free
            /// Means: the chart is played without any mine
            /// Room: about 85 letters, one line, cut off with dots
            /// </summary>
            public static partial string MineFreeTip();

            /// <summary>
            /// Where: small chip left of mods-mine-free; also on the Mods button, the results screen and score lists
            /// Means: very short mark for mods-mine-free. Players of rhythm games read such marks as codes
            /// Room: about 7 letters
            /// </summary>
            public static partial string MineFreeBadge();

            // ---------------------------------------------------------------- chips of mods from plays made in other games

            /// <summary>
            /// Where: chip on the results screen and score lists for an imported play; not in the mod menu
            /// Means: the play was made with notes or their cues fading out before they are due
            /// Room: about 7 letters
            /// </summary>
            public static partial string FadingNotesBadge();

            /// <summary>
            /// Where: chip on the results screen and score lists for an imported play; not in the mod menu
            /// Means: the play was made with the mod that tightens the chart's settings
            /// Room: about 7 letters
            /// </summary>
            public static partial string StricterChartBadge();

            /// <summary>
            /// Where: chip on the results screen and score lists for an imported play; not in the mod menu
            /// Means: the play was made so that it could not end early however badly it went
            /// Room: about 7 letters
            /// </summary>
            public static partial string NoGameOverBadge();

            /// <summary>
            /// Where: chip on the results screen and score lists for an imported play; not in the mod menu
            /// Means: the play was made so that a single dropped note ends it
            /// Room: about 7 letters
            /// </summary>
            public static partial string OneErrorEndsBadge();

            // ---------------------------------------------------------------- buttons and key hints

            /// <summary>
            /// Where: mod menu, button at the bottom right, left of common-close-view
            /// Means: turns every chosen mod off
            /// Room: about 20 letters, one line; the button grows with the text
            /// </summary>
            public static partial string RemoveAll();

            /// <summary>
            /// Where: mod menu, key hints at the bottom left, label beside the up and down arrow keys
            /// Means: the arrows move the focus from one row to the next
            /// Room: about 14 letters; several hints share one line
            /// </summary>
            public static partial string MoveBetweenRows();

            /// <summary>
            /// Where: mod menu, key hints at the bottom left, label beside the Enter key
            /// Means: turns the mod in the focused row on or off
            /// Room: about 14 letters; several hints share one line
            /// </summary>
            public static partial string SwitchMod();

            /// <summary>
            /// Where: mod menu, key hints at the bottom left, label beside the right arrow key, on the row of settings-forced-difficulty while it is on
            /// Means: starts typing the difficulty value in the field of that row; OD as in mods-fixed-difficulty-badge
            /// Room: about 14 letters; several hints share one line
            /// </summary>
            public static partial string TypeDifficultyValue();
        }
    }
}
