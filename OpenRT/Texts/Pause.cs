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
        }
    }
}
