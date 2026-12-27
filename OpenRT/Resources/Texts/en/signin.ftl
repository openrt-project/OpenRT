## Heading

# Where: sign-in card, its heading; also above the key hints of that card
# Means: the card asks for an account name and password
# Room: about 20 letters, one line
signin-title = Sign in

# Where: sign-in card on the Get Maps screen, under the heading
# Means: what signing in is needed for here
# Room: about 40 letters, one line
signin-for-downloads = Download maps

## The form

# Where: sign-in card, inside the first field while it is empty
# Means: the account's name is typed here
# Room: about 30 letters, one line
signin-name-field = Account name

# Where: sign-in card, inside the second field while it is empty
# Means: the password is typed here
# Room: about 30 letters, one line
signin-password-field = Password

# Where: sign-in card, button at the end of the password field while the password is dots
# Means: shows the typed password
# Room: about 8 letters; the button grows with its text
signin-show-password = Show

# Where: sign-in card, the same button while the password is readable
# Means: hides the typed password again
# Room: about 8 letters; the button grows with its text
signin-hide-password = Hide

# Where: sign-in card, label of a switch under the fields
# Means: the player stays signed in when the game is started again
# Room: about 30 letters, one line
signin-stay = Stay signed in

# Where: sign-in card, the main button; also the Enter key hint under the card
# Means: sends the name and password
# Room: about 16 letters, one line
signin-button = Sign in

# Where: sign-in card, the main button after the server did not answer
# Means: sends the name and password once more
# Room: about 16 letters, one line
signin-retry = Try again

# Where: sign-in card, link beside the switch of signin-stay
# Means: opens the website, where a forgotten password is replaced
# Room: about 30 letters; a longer one goes below the switch
signin-forgot = Forgot your password?

# Where: sign-in card, button beside signin-button
# Means: opens the website, where an account is made
# Room: about 20 letters; a longer one is cut
signin-no-account = No account yet?

# Where: sign-in card, small line under the two buttons
# Means: accounts are made with an invitation only, for now
# Room: about 65 letters; a longer line breaks
signin-invite-needed = Accounts need an invite for now.

## While it checks, and after

# Where: sign-in card, on the main button while the name and password are checked
# Means: the sign-in is on its way
# Room: about 20 letters, one line
signin-checking-title = Signing in...

# Where: sign-in card, button while the sign-in is on its way; also the Esc key hint then
# Means: gives the sign-in up
# Room: about 16 letters, one line
signin-cancel = Cancel

# Where: sign-in card, its heading for a moment after the sign-in worked
# Means: the player is signed in
# Room: about 20 letters, one line
signin-done-title = Signed in

# Where: sign-in card, under the heading of signin-done-title
# Means: names the account that signed in
# Room: about 40 letters, one line; a long name is cut
# $name: the account's name
signin-done-as = as { $name }

## Why the player is not signed in

# Where: sign-in card, warning above the fields
# Means: the name or the password was wrong; which one is not told
# Room: about 65 letters, one line
signin-wrong = Wrong account name or password. Check both and try again.

# Where: sign-in card, warning above the fields
# Means: too many wrong passwords were tried, so no further try counts for a while
# Room: about 40 letters, one line
signin-too-many = Too many failed tries

# Where: sign-in card, second line of the warning of signin-too-many, counting down
# Means: how long it is until another try counts
# Room: about 40 letters, one line
# $time: minutes and seconds, such as 4:32
signin-too-many-wait = Try again in { $time }.

# Where: sign-in card, warning above the fields
# Means: the server gave no answer
# Room: about 40 letters, one line
signin-no-answer = Could not reach the server

# Where: sign-in card, second line of the warning of signin-no-answer
# Means: what to look at, and that the player's own songs still play
# Room: about 65 letters, one line
signin-no-answer-detail = Check your connection. Songs in your library still play.

# Where: sign-in card, warning above the fields
# Means: the server ended the sign-in that was in use
# Room: about 50 letters, one line
signin-signed-out = You were signed out by the server.

# Where: sign-in card, second line of the warning of signin-signed-out
# Means: signing in again is all there is to do
# Room: about 60 letters, one line
signin-signed-out-detail = No hurry — sign in again anytime.

# Where: sign-in card, warning above the fields
# Means: this computer has nowhere safe to keep the sign-in, so the switch of signin-stay is off
# Room: about 60 letters, one line
signin-no-keyring = This computer cannot store your sign-in safely.

# Where: sign-in card, second line of the warning of signin-no-keyring
# Means: the sign-in lasts until the game is closed
# Room: about 60 letters, one line
signin-no-keyring-detail = You will stay signed in only until you close OpenRT.

# Where: sign-in card, warning above the fields
# Means: the account is suspended
# Room: about 65 letters, one line
signin-suspended = This account is suspended and cannot sign in to OpenRT.

# Where: sign-in card, warning above the fields
# Means: the account waits to be deleted
# Room: about 60 letters, one line
signin-closing = This account is set for deletion.

# Where: sign-in card, second line of the warning of signin-closing
# Means: signing in on the website does not keep the account by itself; the player has to choose there to keep it
# Room: about 60 letters, one line
signin-closing-detail = To keep it, choose that on the OpenRT website.

# Where: sign-in card, warning above the fields
# Means: the server did not take what was sent, for a reason the game has no words for
# Room: about 65 letters, one line
signin-refused = The server did not accept the sign-in. Try again later.

## Short notices

# Where: notice after a press on signin-button with the name field empty
# Means: the name is missing
# Room: about 40 letters, one line
signin-toast-need-name = Enter your account name first.

# Where: notice after a press on signin-button with the password field empty
# Means: the password is missing
# Room: about 40 letters, one line
signin-toast-need-password = Enter your password first.

# Where: notice when a sign-in worked after the Get Maps screen was left
# Means: the player is signed in
# Room: about 50 letters, one line
# $name: the account's name
signin-toast-done = Signed in as { $name }.

# Where: notice after signing out on this computer
# Means: the sign-in of this computer is gone
# Room: about 40 letters, one line
signin-toast-signed-out = Signed out on this computer.

# Where: notice after signing out everywhere
# Means: no computer or browser is signed in to the account any more
# Room: about 40 letters, one line
signin-toast-signed-out-all = Signed out everywhere.

# Where: notice when signing out everywhere did not work
# Means: the server did not answer, so the player is still signed in everywhere
# Room: about 60 letters, one line
signin-toast-sign-out-failed = Could not sign out everywhere. You are still signed in.
