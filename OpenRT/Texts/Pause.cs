namespace OpenRT
{
    public static partial class Texts
    {
        /// <summary>The pause menu (Resources/Texts/en/pause.ftl).</summary>
        public static partial class Pause
        {
            /// <summary>
            /// Where: pause menu, large heading at the top of the card
            /// Means: the song is stopped and waiting for the player
            /// Room: about 18 letters, one line
            /// </summary>
            public static partial string HaltedHeading();

            /// <summary>
            /// Where: pause menu, first button, and the label beside the Esc key at the foot of the card
            /// Means: closes the menu and the song goes on from where it stopped. One text serves both places. The second button is common-play-again
            /// Room: about 12 letters beside the key, 35 on the button, one line
            /// </summary>
            public static partial string ContinueSong();

            /// <summary>
            /// Where: pause menu, third button
            /// Means: gives up this play and goes to the list where songs are chosen
            /// Room: about 35 letters, one line
            /// </summary>
            public static partial string LeaveSong();

            /// <summary>
            /// Where: pause menu, large heading, when the song's file can no longer be read during a play
            /// Means: the music is gone, so the play was stopped
            /// Room: about 18 letters, one line
            /// </summary>
            public static partial string MusicLostHeading();

            /// <summary>
            /// Where: pause menu, line under pause-music-lost-heading
            /// Means: the file of the song could not be read, for example because its drive was unplugged
            /// Room: about 34 letters, one line
            /// </summary>
            public static partial string MusicLostCause();

            /// <summary>
            /// Where: pause menu, large heading, while there is nothing the sound could come from
            /// Means: the headphones or speakers have gone away; the song can go on without sound
            /// Room: about 18 letters, one line
            /// </summary>
            public static partial string SoundGoneHeading();

            /// <summary>
            /// Where: pause menu, line under pause-sound-gone-heading
            /// Means: the computer has no headphones or speakers at the moment; once there are some, pause-sound-returned stands here
            /// Room: about 38 letters, one line
            /// </summary>
            public static partial string SoundGoneCause();

            /// <summary>
            /// Where: pause menu, line under pause-halted-heading
            /// Means: the sound had stopped, which is why the song is paused, and it works again
            /// Room: about 38 letters, one line
            /// </summary>
            public static partial string SoundReturned();

            /// <summary>
            /// Where: pause menu, first button in place of pause-continue-song, under pause-sound-gone-cause
            /// Means: closes the menu and the song goes on without any sound
            /// Room: about 35 letters, one line
            /// </summary>
            public static partial string ContinueSilently();

            /// <summary>
            /// Where: pause menu, label on the left of the timing offset stepper below the buttons
            /// Means: names the per-difficulty audio offset that the stepper adjusts for this difficulty
            /// Room: about 18 letters, one line
            /// </summary>
            public static partial string LocalOffsetLabel();
        }
    }
}
