namespace OpenRT
{
    public static partial class Texts
    {
        /// <summary>What the sign-in card says of downloads that wait for it (Resources/Texts/en/maps.ftl).</summary>
        public static partial class Maps
        {
            /// <summary>
            /// Where: sign-in card, under the heading, while one download waits for the sign-in
            /// Means: the download goes on by itself once the player has signed in
            /// Room: about 50 letters, one line
            /// </summary>
            public static partial string DownloadAfterSignin();

            /// <summary>
            /// Where: sign-in card, under the heading, while several downloads wait for the sign-in
            /// Means: the same as maps-download-after-signin, with how many wait
            /// Room: about 55 letters, one line
            /// </summary>
            /// <param name="count">how many downloads wait, such as 3</param>
            public static partial string DownloadsAfterSignin(int count);
        }
    }
}
