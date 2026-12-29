using System;
using OpenRT.Accounts;
using OpenRT.Configuration;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.MapDownloads;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.Updates;
using Veldrid;

namespace OpenRT.UI.Screens
{
    // The sign-in card, which takes the page while nobody is signed in, and the account's panel under the player card.
    public sealed partial class GetMapsScreen
    {
        // How long the card says that the sign-in worked before the maps are back.
        private const double DoneShownMs = 1200.0;
        private const int MaxNameLength = 64;
        private const int MaxPasswordLength = 256;

        private readonly LineEntry name = new(MaxNameLength);
        private readonly LineEntry password = new(MaxPasswordLength);
        private bool showPassword;
        private bool staySignedIn = true;
        // The field that asked for the clipboard, which alone gets what is read.
        private LineEntry? pasting;

        // The state of the account that was last acted on.
        private AccountState? seenAccount;
        // Whether the card has the page, and the control that had the focus before it took it.
        private bool cardUp;
        private GetMapsFocus beforeCard = GetMapsFocus.List;
        private int indexBeforeCard;
        // What the player asked of the account and has not been told the outcome of.
        private bool signingIn;
        private bool signingOutEverywhere;
        private bool askingSignOut;
        private string? accountName;
        private double? doneUntilMs;
        // The seconds until another try counts, and whether a sign-in can be kept, as the card last showed them.
        private long lockedSeconds;
        private bool keepShown = true;

        private AccountService? Account => service.Account;

        // Nobody is signed in, or a sign-in has just worked and is being said.
        private bool SignInShows => Account is { } account && (doneUntilMs != null || account.State switch
        {
            AccountState.SignedOut or AccountState.Refused => true,
            AccountState.ServerAway away => !away.StillSignedIn,
            // The check of a kept sign-in holds a token already, and the maps are asked for with it.
            AccountState.SigningIn => account.Session.Token == null,
            _ => false
        });

        private bool HasAccount => !SignInShows && Account?.Session.Token != null;

        // Until the keyring has answered nothing is said against it, so that the card does not flicker at the start.
        private static bool CanKeep(AccountService account) => !account.KeyringAnswered || account.CanStaySignedIn;

        // The field a typed character goes to; null while the focus is on none that takes any.
        private LineEntry? Typing => focus switch
        {
            GetMapsFocus.SignInName when CardOffers(focus) => name,
            GetMapsFocus.SignInPassword when CardOffers(focus) => password,
            _ => null
        };

        /// <summary>Whether what is typed goes into a field of the sign-in card.</summary>
        public bool TypesInACardField => IsOpen && SignInShows && Typing != null;

        // ---------------------------------------------------------------- what the account does

        // Acts on a change of the account at once, so that the next key meets the page as it now is.
        private void AccountChanged()
        {
            TakeAccount(environment.NowMs());
            if (IsOpen) TakeCard();
            changes++;
        }

        // Also while the page is closed, so that the player is told of a sign-in that worked after it was left.
        private void TakeAccount(double now)
        {
            if (doneUntilMs is { } until && now >= until)
            {
                doneUntilMs = null;
                changes++;
            }
            if (Account is not { } account || ReferenceEquals(account.State, seenAccount)) return;
            seenAccount = account.State;
            changes++;
            switch (account.State)
            {
                case AccountState.SignedIn signedIn:
                    accountName = signedIn.Name;
                    if (signingIn)
                    {
                        name.Clear();
                        if (IsOpen) doneUntilMs = now + DoneShownMs;
                        else environment.Notify(Texts.Signin.ToastDone(signedIn.Name), ToastType.Success);
                    }
                    signingIn = false;
                    break;
                case AccountState.Refused:
                    if (signingIn) focus = GetMapsFocus.SignInPassword;
                    signingIn = false;
                    break;
                case AccountState.ServerAway away:
                    bool old = away.Fault == MapFault.GameTooOld;
                    if (signingOutEverywhere)
                        environment.Notify(old ? Texts.Common.GameTooOldNotice() : Texts.Signin.ToastSignOutFailed(), ToastType.Warning);
                    else if (signingIn) focus = old ? GetMapsFocus.SignInSubmit : GetMapsFocus.SignInPassword;
                    signingOutEverywhere = false;
                    signingIn = false;
                    break;
                case AccountState.SignedOut signedOut:
                    accountName = null;
                    if (signingOutEverywhere && signedOut.Cause == SignOutCause.ByPlayer)
                        environment.Notify(Texts.Signin.ToastSignedOutAll(), ToastType.Info);
                    signingOutEverywhere = false;
                    signingIn = false;
                    break;
            }
        }

        // Gives the page to the card or back to the maps.
        private void TakeCard()
        {
            bool shows = SignInShows;
            if (shows == cardUp) return;
            cardUp = shows;
            changes++;
            if (shows) ShowCard();
            else LeaveCard();
        }

        private void ShowCard()
        {
            (beforeCard, indexBeforeCard) = focus == GetMapsFocus.Account ? (GetMapsFocus.List, 0) : (focus, focusIndex);
            panel = GetMapsPanel.None;
            askingSignOut = false;
            CancelPointer();
            preview.Stop();
            focus = StartOfCard();
        }

        // The page goes on where the player left it.
        private void LeaveCard()
        {
            ForgetPassword();
            (focus, focusIndex) = (beforeCard, indexBeforeCard);
            // The downloads went on meanwhile: the line may be folded away, or have nothing left to fold.
            if (focus == GetMapsFocus.Queue && !IsLine(focusedMap)) FocusNearest(list);
            if (focus == GetMapsFocus.QueueDone && !list.FoldsFinished) focusIndex = 1;
            if (IsLineGone) (focus, focusIndex) = (DefaultFocus(), 0);
            if (service.Search.State.Query != BuildQuery()) Ask();
        }

        private void ForgetPassword()
        {
            password.Clear();
            showPassword = false;
            ForgetPaste();
        }

        private void ForgetPaste()
        {
            pasting = null;
            environment.Clipboard?.Forget();
        }

        private long SecondsLocked()
        {
            if (Account?.State is not AccountState.Refused { Reason: SignInRefusal.TooManyTries, RetryAt: { } at }) return 0;
            double left = (at - environment.Clock()).TotalSeconds;
            return left > 0 ? (long)Math.Ceiling(left) : 0;
        }

        // The card's countdown and what was pasted into it, which come by themselves.
        private void UpdateCard()
        {
            long left = SecondsLocked();
            bool keep = Account is not { } account || CanKeep(account);
            if (left != lockedSeconds || keep != keepShown)
            {
                lockedSeconds = left;
                keepShown = keep;
                changes++;
            }
            // Read some time after the key, so it goes where it was asked for, whatever has the focus by now.
            if (environment.Clipboard?.Take() is { } text && pasting is { } field && SignInShows && CardOffers(FocusOf(field)))
            {
                field.Paste(text);
                changes++;
            }
        }

        // ---------------------------------------------------------------- the card's controls

        private bool CardOffers(GetMapsFocus stop)
        {
            if (stop == GetMapsFocus.Rail) return true;
            if (stop == GetMapsFocus.Player) return environment.Player() != null;
            if (doneUntilMs != null) return false;
            bool checking = Account?.State is AccountState.SigningIn;
            bool open = !checking && SecondsLocked() == 0;
            return stop switch
            {
                GetMapsFocus.SignInName or GetMapsFocus.SignInPassword or GetMapsFocus.SignInReveal => open,
                GetMapsFocus.SignInStay => open && Account is { } account && CanKeep(account),
                GetMapsFocus.SignInSubmit => checking || open,
                GetMapsFocus.SignInForgot or GetMapsFocus.SignInRegister => !checking,
                _ => false
            };
        }

        private GetMapsFocus StartOfCard() =>
            Account?.State is AccountState.SigningIn ? GetMapsFocus.SignInSubmit
            : SecondsLocked() > 0 ? GetMapsFocus.SignInForgot
            : name.Length == 0 ? GetMapsFocus.SignInName
            : GetMapsFocus.SignInPassword;

        private GetMapsFocus FocusOf(LineEntry field) => field == name ? GetMapsFocus.SignInName : GetMapsFocus.SignInPassword;

        private static GetMapsFocus FocusOf(GetMapsSignInPart part) => part switch
        {
            GetMapsSignInPart.Name => GetMapsFocus.SignInName,
            GetMapsSignInPart.Password => GetMapsFocus.SignInPassword,
            GetMapsSignInPart.Reveal => GetMapsFocus.SignInReveal,
            GetMapsSignInPart.Stay => GetMapsFocus.SignInStay,
            GetMapsSignInPart.Forgot => GetMapsFocus.SignInForgot,
            GetMapsSignInPart.Register => GetMapsFocus.SignInRegister,
            _ => GetMapsFocus.SignInSubmit
        };

        private void PressCard(GetMapsSignInPart part)
        {
            var stop = FocusOf(part);
            if (!SignInShows || !CardOffers(stop)) return;
            focus = stop;
            MenuClick.AskIf(part is GetMapsSignInPart.Reveal or GetMapsSignInPart.Stay or GetMapsSignInPart.Forgot or GetMapsSignInPart.Register);
            switch (part)
            {
                case GetMapsSignInPart.Reveal:
                    showPassword = !showPassword;
                    break;
                case GetMapsSignInPart.Stay:
                    staySignedIn = !staySignedIn;
                    break;
                case GetMapsSignInPart.Submit:
                    if (Account?.State is AccountState.SigningIn) CancelSignIn();
                    // Enter in a field still tries again, for a server that has changed its mind.
                    else if (MenuClick.AskIf(Account?.State is AccountState.ServerAway { Fault: MapFault.GameTooOld }))
                        environment.OpenPage(UpdateRules.AllReleasesPage);
                    else Submit();
                    break;
                case GetMapsSignInPart.Forgot:
                    environment.OpenPage(WebsitePages.ForgottenPassword);
                    break;
                case GetMapsSignInPart.Register:
                    environment.OpenPage(WebsitePages.Register);
                    break;
            }
            changes++;
        }

        private void Submit()
        {
            if (Account is not { } account || !SignInShows || doneUntilMs != null || account.State is AccountState.SigningIn
                || SecondsLocked() > 0) return;
            if (string.IsNullOrWhiteSpace(name.Text))
            {
                focus = GetMapsFocus.SignInName;
                environment.Notify(Texts.Signin.ToastNeedName(), ToastType.Info);
                return;
            }
            if (password.Length == 0)
            {
                focus = GetMapsFocus.SignInPassword;
                environment.Notify(Texts.Signin.ToastNeedPassword(), ToastType.Info);
                return;
            }
            MenuClick.Ask();
            showPassword = false;
            // A paste still on its way would put text into the field after what it held was sent.
            ForgetPaste();
            focus = GetMapsFocus.SignInSubmit;
            signingIn = true;
            // The field is wiped as its characters are handed on. Without a keyring that answers, nothing is kept anyway.
            account.SignIn(name.Text, password.Take(), staySignedIn && CanKeep(account));
            AccountChanged();
        }

        private void CancelSignIn()
        {
            MenuClick.Ask();
            signingIn = false;
            Account?.SignOut();
            focus = name.Length == 0 ? GetMapsFocus.SignInName : GetMapsFocus.SignInPassword;
            AccountChanged();
        }

        // ---------------------------------------------------------------- the card's keys

        // A key while the card has the page; false leaves it to the layers below, and Esc then closes the page.
        private bool CardKey(Key key, ModifierKeys modifiers)
        {
            bool control = modifiers.HasFlag(ModifierKeys.Control), shift = modifiers.HasFlag(ModifierKeys.Shift);
            if (key == Key.Escape)
            {
                if (Account?.State is not AccountState.SigningIn) return false;
                CancelSignIn();
                return true;
            }
            if ((key == Key.V && control && !modifiers.HasFlag(ModifierKeys.Alt)) || (key == Key.Insert && shift))
            {
                if (Typing is { } asking)
                {
                    pasting = asking;
                    environment.Clipboard?.Ask();
                }
                return true;
            }
            if (key == Key.BackSpace)
            {
                if (Typing is { } field)
                {
                    field.Backspace(control);
                    changes++;
                }
                return true;
            }
            switch (FocusNavigator.Classify(key, modifiers))
            {
                case FocusCommand.NextStop:
                    Step(1);
                    return true;
                case FocusCommand.PreviousStop:
                    Step(-1);
                    return true;
                case FocusCommand.Activate:
                    // In a field a space is text, which arrives on its own.
                    if (Typing == null) ActivateCard();
                    else if (key != Key.Space) EnterInField();
                    changes++;
                    return true;
            }
            switch (key)
            {
                case Key.Up or Key.Down:
                    if (focus == GetMapsFocus.Rail) Along(key == Key.Up ? -1 : 1);
                    else Step(key == Key.Up ? -1 : 1);
                    return true;
                case Key.Left or Key.Right when focus == GetMapsFocus.Player:
                    Across(key == Key.Left ? -1 : 1);
                    return true;
            }
            // The keys that type belong to the field, whatever else listens for them.
            return !control && Typing != null && TextKeys.ProducesText(key);
        }

        private void ActivateCard()
        {
            switch (focus)
            {
                case GetMapsFocus.Rail:
                    environment.OpenRail(railEntry);
                    break;
                case GetMapsFocus.Player:
                    environment.PlayerAction((MusicPlayerAction)focusIndex, 0.0);
                    break;
                // A second press of Enter would give up, without a word, what the first has just sent; Esc does that.
                case GetMapsFocus.SignInSubmit when Account?.State is AccountState.SigningIn:
                    break;
                case >= GetMapsFocus.SignInName and <= GetMapsFocus.SignInSubmit:
                    PressCard((GetMapsSignInPart)(focus - GetMapsFocus.SignInName));
                    break;
            }
        }

        // From the name the Enter key goes on to an empty password; anywhere else it signs in.
        private void EnterInField()
        {
            if (focus == GetMapsFocus.SignInName && name.Length > 0 && password.Length == 0) focus = GetMapsFocus.SignInPassword;
            else Submit();
        }

        private void CardText(char character)
        {
            if (Typing is { } field && field.Insert(character)) changes++;
        }

        // ---------------------------------------------------------------- the account's panel

        private AccountPanel? PanelOfAccount() =>
            HasAccount
                ? new AccountPanel(accountName, askingSignOut, Account!.State is AccountState.SigningOut,
                    Account.State is AccountState.SignedIn { StandingUnknown: true })
                : null;

        private void PressAccount(GetMapsAccountRow row)
        {
            if (panel != GetMapsPanel.Account || PanelOfAccount() is not { } shown) return;
            bool offered = false;
            foreach (var one in shown.Rows) offered |= one == row;
            if (!MenuClick.AskIf(offered)) return;
            switch (row)
            {
                case GetMapsAccountRow.Profile:
                    ClosePanel();
                    environment.OpenProfile();
                    break;
                case GetMapsAccountRow.SignOut:
                    ClosePanel();
                    Account!.SignOut();
                    environment.Notify(Texts.Signin.ToastSignedOut(), ToastType.Info);
                    AccountChanged();
                    break;
                case GetMapsAccountRow.SignOutEverywhere:
                    askingSignOut = true;
                    // The answer that changes nothing is the one under the cursor.
                    panelCursor = 1;
                    break;
                case GetMapsAccountRow.ConfirmSignOut:
                    ClosePanel();
                    Account!.SignOutEverywhere();
                    // The service asks nothing while the check of a kept sign-in is on its way, which is said at once.
                    signingOutEverywhere = Account.State is AccountState.SigningOut;
                    if (Account.State is AccountState.SigningIn)
                        environment.Notify(Texts.Signin.ToastSignOutFailed(), ToastType.Warning);
                    AccountChanged();
                    break;
                case GetMapsAccountRow.KeepSignedIn:
                    TakeBackQuestion();
                    break;
            }
            changes++;
        }

        private void TakeBackQuestion()
        {
            MenuClick.Ask();
            askingSignOut = false;
            panelCursor = 2;
            changes++;
        }

        // ---------------------------------------------------------------- publishing

        private GetMapsViewModel BuildCard()
        {
            var account = Account!;
            var state = account.State;
            long left = SecondsLocked();
            var stage = doneUntilMs != null ? SignInStage.Done : state is AccountState.SigningIn ? SignInStage.Checking : SignInStage.Form;
            var notice = state switch
            {
                AccountState.Refused { Reason: SignInRefusal.NameOrPassword } => SignInNotice.NameOrPassword,
                // Without a time from the server the warning stays and nothing is locked.
                AccountState.Refused { Reason: SignInRefusal.TooManyTries, RetryAt: var at } =>
                    at == null || left > 0 ? SignInNotice.TooManyTries : SignInNotice.None,
                AccountState.Refused { Reason: SignInRefusal.Suspended } => SignInNotice.Suspended,
                AccountState.Refused { Reason: SignInRefusal.Closing } => SignInNotice.Closing,
                AccountState.Refused => SignInNotice.Refused,
                AccountState.ServerAway { Fault: MapFault.GameTooOld } => SignInNotice.GameTooOld,
                AccountState.ServerAway => SignInNotice.ServerAway,
                AccountState.SignedOut { Cause: SignOutCause.ByServer } => SignInNotice.SignedOutByServer,
                _ => SignInNotice.None
            };
            bool canStay = CanKeep(account);
            if (notice == SignInNotice.None && !canStay) notice = SignInNotice.NoKeyring;

            int waiting = 0;
            if (downloads.NeedsSignIn)
            {
                foreach (var job in queue)
                {
                    if (job.Item.State is DownloadState.Queued) waiting++;
                }
            }
            string time = $"{left / 60}:{left % 60:00}";
            string? signedIn = accountName;

            return new GetMapsViewModel
            {
                Page = GetMapsPage.SignIn,
                SignIn = new SignInCard
                {
                    Stage = stage,
                    Notice = notice,
                    Name = name.Text,
                    Password = password,
                    ShowPassword = showPassword,
                    Stay = staySignedIn,
                    CanStay = canStay,
                    Wait = left > 0 ? new TextBuilt<string>(() => Texts.Signin.TooManyWait(time)) : null,
                    Downloads = waiting == 0 ? null : new TextBuilt<string>(() =>
                        waiting == 1 ? Texts.Maps.DownloadAfterSignin() : Texts.Maps.DownloadsAfterSignin(waiting)),
                    DoneAs = stage == SignInStage.Done && signedIn != null
                        ? new TextBuilt<string>(() => Texts.Signin.DoneAs(signedIn)) : null
                },
                Focus = focus,
                FocusIndex = focusIndex,
                Hover = hover,
                UserPill = environment.UserPill(),
                RailStyle = environment.RailStyle(),
                RailTooltip = NamedRailEntry()
            };
        }
    }
}
