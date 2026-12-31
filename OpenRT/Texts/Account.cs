namespace OpenRT
{
    public static partial class Texts
    {
        /// <summary>The panel at the player card of a signed-in player (Resources/Texts/en/account.ftl).</summary>
        public static partial class Account
        {
            /// <summary>
            /// Where: account panel under the player card, first row
            /// Means: opens the profile of this computer, which needs no account
            /// Room: about 24 letters, one line
            /// </summary>
            public static partial string LocalProfile();

            /// <summary>
            /// Where: account panel, under the account's name
            /// Means: the player is signed in with this account
            /// Room: about 24 letters, one line
            /// </summary>
            public static partial string SignedIn();

            /// <summary>
            /// Where: account panel, under the account's name, in place of account-signed-in
            /// Means: the player is signed in, but the server says something about the account that only a newer version of the game knows
            /// Room: about 32 letters, one line
            /// </summary>
            public static partial string StandingUnknown();

            /// <summary>
            /// Where: account panel, a row
            /// Means: signs out on this computer
            /// Room: about 24 letters, one line
            /// </summary>
            public static partial string SignOut();

            /// <summary>
            /// Where: account panel, a row; also the button that confirms the question of account-sign-out-all-question
            /// Means: signs out every computer and browser of the account
            /// Room: about 24 letters, one line
            /// </summary>
            public static partial string SignOutAll();

            /// <summary>
            /// Where: account panel, the question after a press on account-sign-out-all
            /// Means: asks whether every computer and browser should really be signed out
            /// Room: about 32 letters, one line
            /// </summary>
            public static partial string SignOutAllQuestion();

            /// <summary>
            /// Where: account panel, the button that takes back the question of account-sign-out-all-question
            /// Means: nothing is signed out
            /// Room: about 16 letters, one line
            /// </summary>
            public static partial string KeepSignedIn();
        }
    }
}
