namespace OpenRT
{
    public static partial class Texts
    {
        /// <summary>The card that signs a player in to the map server (Resources/Texts/en/signin.ftl).</summary>
        public static partial class Signin
        {
            // ---------------------------------------------------------------- heading

            /// <summary>
            /// Where: sign-in card, its heading; also above the key hints of that card
            /// Means: the card asks for an account name and password
            /// Room: about 20 letters, one line
            /// </summary>
            public static partial string Title();

            /// <summary>
            /// Where: sign-in card on the Get Maps screen, under the heading
            /// Means: what signing in is needed for here
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string ForDownloads();

            // ---------------------------------------------------------------- the form

            /// <summary>
            /// Where: sign-in card, inside the first field while it is empty
            /// Means: the account's name is typed here
            /// Room: about 30 letters, one line
            /// </summary>
            public static partial string NameField();

            /// <summary>
            /// Where: sign-in card, inside the second field while it is empty
            /// Means: the password is typed here
            /// Room: about 30 letters, one line
            /// </summary>
            public static partial string PasswordField();

            /// <summary>
            /// Where: sign-in card, button at the end of the password field while the password is dots
            /// Means: shows the typed password
            /// Room: about 8 letters; the button grows with its text
            /// </summary>
            public static partial string ShowPassword();

            /// <summary>
            /// Where: sign-in card, the same button while the password is readable
            /// Means: hides the typed password again
            /// Room: about 8 letters; the button grows with its text
            /// </summary>
            public static partial string HidePassword();

            /// <summary>
            /// Where: sign-in card, label of a switch under the fields
            /// Means: the player stays signed in when the game is started again
            /// Room: about 30 letters, one line
            /// </summary>
            public static partial string Stay();

            /// <summary>
            /// Where: sign-in card, the main button; also the Enter key hint under the card
            /// Means: sends the name and password
            /// Room: about 16 letters, one line
            /// </summary>
            public static partial string Button();

            /// <summary>
            /// Where: sign-in card, the main button after the server did not answer
            /// Means: sends the name and password once more
            /// Room: about 16 letters, one line
            /// </summary>
            public static partial string Retry();

            /// <summary>
            /// Where: sign-in card, link beside the switch of signin-stay
            /// Means: opens the website, where a forgotten password is replaced
            /// Room: about 30 letters; a longer one goes below the switch
            /// </summary>
            public static partial string Forgot();

            /// <summary>
            /// Where: sign-in card, button beside signin-button
            /// Means: opens the website, where an account is made
            /// Room: about 20 letters; a longer one is cut
            /// </summary>
            public static partial string NoAccount();

            /// <summary>
            /// Where: sign-in card, small line under the two buttons
            /// Means: accounts are made with an invitation only, for now
            /// Room: about 65 letters; a longer line breaks
            /// </summary>
            public static partial string InviteNeeded();

            // ---------------------------------------------------------------- while it checks, and after

            /// <summary>
            /// Where: sign-in card, on the main button while the name and password are checked
            /// Means: the sign-in is on its way
            /// Room: about 20 letters, one line
            /// </summary>
            public static partial string CheckingTitle();

            /// <summary>
            /// Where: sign-in card, button while the sign-in is on its way; also the Esc key hint then
            /// Means: gives the sign-in up
            /// Room: about 16 letters, one line
            /// </summary>
            public static partial string Cancel();

            /// <summary>
            /// Where: sign-in card, its heading for a moment after the sign-in worked
            /// Means: the player is signed in
            /// Room: about 20 letters, one line
            /// </summary>
            public static partial string DoneTitle();

            /// <summary>
            /// Where: sign-in card, under the heading of signin-done-title
            /// Means: names the account that signed in
            /// Room: about 40 letters, one line; a long name is cut
            /// </summary>
            /// <param name="name">the account's name</param>
            public static partial string DoneAs(string name);

            // ---------------------------------------------------------------- why the player is not signed in

            /// <summary>
            /// Where: sign-in card, warning above the fields
            /// Means: the name or the password was wrong; which one is not told
            /// Room: about 65 letters, one line
            /// </summary>
            public static partial string Wrong();

            /// <summary>
            /// Where: sign-in card, warning above the fields
            /// Means: too many wrong passwords were tried, so no further try counts for a while
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string TooMany();

            /// <summary>
            /// Where: sign-in card, second line of the warning of signin-too-many, counting down
            /// Means: how long it is until another try counts
            /// Room: about 40 letters, one line
            /// </summary>
            /// <param name="time">minutes and seconds, such as 4:32</param>
            public static partial string TooManyWait(string time);

            /// <summary>
            /// Where: sign-in card, warning above the fields
            /// Means: the server gave no answer
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string NoAnswer();

            /// <summary>
            /// Where: sign-in card, second line of the warning of signin-no-answer
            /// Means: what to look at, and that the player's own songs still play
            /// Room: about 65 letters, one line
            /// </summary>
            public static partial string NoAnswerDetail();

            /// <summary>
            /// Where: sign-in card, warning above the fields
            /// Means: the server ended the sign-in that was in use
            /// Room: about 50 letters, one line
            /// </summary>
            public static partial string SignedOut();

            /// <summary>
            /// Where: sign-in card, second line of the warning of signin-signed-out
            /// Means: signing in again is all there is to do
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string SignedOutDetail();

            /// <summary>
            /// Where: sign-in card, warning above the fields
            /// Means: this computer has nowhere safe to keep the sign-in, so the switch of signin-stay is off
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string NoKeyring();

            /// <summary>
            /// Where: sign-in card, second line of the warning of signin-no-keyring
            /// Means: the sign-in lasts until the game is closed
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string NoKeyringDetail();

            /// <summary>
            /// Where: sign-in card, warning above the fields
            /// Means: the account is suspended
            /// Room: about 65 letters, one line
            /// </summary>
            public static partial string Suspended();

            /// <summary>
            /// Where: sign-in card, warning above the fields
            /// Means: the account waits to be deleted
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string Closing();

            /// <summary>
            /// Where: sign-in card, second line of the warning of signin-closing
            /// Means: signing in on the website does not keep the account by itself; the player has to choose there to keep it
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string ClosingDetail();

            /// <summary>
            /// Where: sign-in card, warning above the fields
            /// Means: the server did not take what was sent, for a reason the game has no words for
            /// Room: about 65 letters, one line
            /// </summary>
            public static partial string Refused();

            // ---------------------------------------------------------------- short notices

            /// <summary>
            /// Where: notice after a press on signin-button with the name field empty
            /// Means: the name is missing
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string ToastNeedName();

            /// <summary>
            /// Where: notice after a press on signin-button with the password field empty
            /// Means: the password is missing
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string ToastNeedPassword();

            /// <summary>
            /// Where: notice when a sign-in worked after the Get Maps screen was left
            /// Means: the player is signed in
            /// Room: about 50 letters, one line
            /// </summary>
            /// <param name="name">the account's name</param>
            public static partial string ToastDone(string name);

            /// <summary>
            /// Where: notice after signing out on this computer
            /// Means: the sign-in of this computer is gone
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string ToastSignedOut();

            /// <summary>
            /// Where: notice after signing out everywhere
            /// Means: no computer or browser is signed in to the account any more
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string ToastSignedOutAll();

            /// <summary>
            /// Where: notice when signing out everywhere did not work
            /// Means: the server did not answer, so the player is still signed in everywhere
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string ToastSignOutFailed();
        }
    }
}
