using System.Net;
using System.Net.Http;
using OpenRT.Accounts;
using OpenRT.MapDownloads;
using OpenRT.UI.Notifications;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests.MapDownloads
{
    /// <summary>The page of maps while nobody is signed in: its card, the way through it by key, and the account's panel.</summary>
    [TestFixture]
    public class GetMapsSignInTests
    {
        private const string Name = "Invented_Player", Password = "an invented passphrase";
        private const string Sessions = "/api/v1/game/sessions";

        private GetMapsWorld maps = null!;

        [TearDown]
        public void TearDown() => maps.Dispose();

        private FakeMapServer Server => maps.World.Server;
        private AccountService Account => maps.World.Account;
        private SignInCard Card => maps.Model.SignIn!;

        private static FakeMap Map(long number) => DownloadWorld.RhythmTyper(number, mapsetId: "set-" + number, noteAt: 1000 + (int)number);

        // A server that answers maps to a session only, with the page open on it.
        private void Open(bool signedIn = false)
        {
            maps = new GetMapsWorld(signedIn);
            Server.RequiresSession = true;
            Server.Maps[1] = Map(1);
            maps.Screen.Open();
            maps.Step();
        }

        private void Write(string text)
        {
            foreach (char character in text) maps.Screen.HandleText(character);
            maps.Step();
        }

        private void Fill(string name = Name, string password = Password)
        {
            maps.Focus(GetMapsFocus.SignInName);
            Write(name);
            maps.Focus(GetMapsFocus.SignInPassword);
            Write(password);
        }

        private void UntilTheMaps() => maps.Until(() => maps.Model.Page == GetMapsPage.Results, "the maps");

        private int Asked(string path) => Server.Requests.Count(a => a.Address.AbsolutePath == path);

        private static bool SignsIn(HttpRequestMessage request) => request.RequestUri!.AbsolutePath == Sessions;

        private string[] Notices => maps.Notices.Select(n => n.Message).ToArray();

        [Test]
        public void TheCardTakesThePageAndAsksForNoList()
        {
            Open();

            Assert.Multiple(() =>
            {
                Assert.That(maps.Model.Page, Is.EqualTo(GetMapsPage.SignIn));
                Assert.That(maps.Screen.Focus, Is.EqualTo(GetMapsFocus.SignInName));
                Assert.That(Card.Stage, Is.EqualTo(SignInStage.Form));
                Assert.That(Card.Notice, Is.EqualTo(SignInNotice.None));
                Assert.That(Asked("/api/v1/maps"), Is.Zero);
                Assert.That(maps.World.Service.Search.State.Phase, Is.EqualTo(SearchPhase.Idle), "nor is one on its way");
                Assert.That(maps.Model.Cards, Is.Empty);
                Assert.That(maps.Model.Account, Is.Null);
            });
        }

        [Test]
        public void ASignInByKeyBringsTheMapsAndForgetsThePassword()
        {
            Open();
            Fill();
            var typed = Card.Password;
            Assert.That(typed.Length, Is.EqualTo(Password.Length));

            maps.Press(Key.Enter);

            Assert.That(typed.Length, Is.Zero, "gone once it is sent");
            maps.Until(() => maps.Model.SignIn?.Stage == SignInStage.Done, "the card to say that it worked");
            Assert.That(Card.DoneAs?.Value, Is.EqualTo(Texts.Signin.DoneAs(Name)));
            maps.Step(1500.0);
            UntilTheMaps();
            Assert.Multiple(() =>
            {
                Assert.That(maps.Model.SignIn, Is.Null);
                Assert.That(Server.Requests.Where(a => a.Address.AbsolutePath == "/api/v1/maps").Select(a => a.Authorization), Is.All.Not.Null);
                Assert.That(Notices, Is.Empty, "the card has said it");
                Assert.That(maps.World.Log, Has.None.Contains("passphrase"));
                Assert.That(Server.Requests.Where(a => a.Body?.Contains("passphrase", StringComparison.Ordinal) == true)
                    .Select(a => a.Address.AbsolutePath), Is.EqualTo(new[] { Sessions }));
            });
        }

        [Test]
        public void TabAndShiftTabWalkTheCard()
        {
            Open();
            var order = new[]
            {
                GetMapsFocus.SignInName, GetMapsFocus.SignInPassword, GetMapsFocus.SignInReveal, GetMapsFocus.SignInStay,
                GetMapsFocus.SignInForgot, GetMapsFocus.SignInRegister, GetMapsFocus.SignInSubmit, GetMapsFocus.Rail
            };

            foreach (var expected in order.Skip(1).Append(order[0]))
            {
                maps.Press(Key.Tab);
                Assert.That(maps.Screen.Focus, Is.EqualTo(expected));
            }
            foreach (var expected in order.Reverse())
            {
                maps.Press(Key.Tab, ModifierKeys.Shift);
                Assert.That(maps.Screen.Focus, Is.EqualTo(expected));
            }
        }

        [Test]
        public void TheKeysWorkTheSwitchTheRevealAndTheLinks()
        {
            Open();

            maps.Focus(GetMapsFocus.SignInReveal);
            maps.Press(Key.Enter);
            Assert.That(Card.ShowPassword, Is.True);
            maps.Press(Key.Space);
            Assert.That(Card.ShowPassword, Is.False);

            maps.Focus(GetMapsFocus.SignInStay);
            maps.Press(Key.Space);
            Assert.That(Card.Stay, Is.False);

            maps.Focus(GetMapsFocus.SignInForgot);
            maps.Press(Key.Enter);
            maps.Focus(GetMapsFocus.SignInRegister);
            maps.Press(Key.Enter);
            Assert.That(maps.OpenedPages, Is.EqualTo(new[] { WebsitePages.ForgottenPassword, WebsitePages.Register }));
        }

        [TestCase(true, 1)]
        [TestCase(false, 0)]
        public void TheSwitchSaysWhetherTheSignInIsKept(bool stay, int kept)
        {
            Open();
            if (!stay)
            {
                maps.Focus(GetMapsFocus.SignInStay);
                maps.Press(Key.Space);
            }
            Fill();
            maps.Press(Key.Enter);
            maps.Until(() => Account.State is AccountState.SignedIn, "the sign-in");
            // The keyring holds the token a moment before the account knows that it is kept.
            if (stay) maps.Until(() => Account.StaysSignedIn, "the token to be kept");
            // Closing waits for the keyring's work, so that a token written after all is there by now.
            else maps.World.Service.Dispose();

            Assert.That(maps.World.Keyring.Kept, Has.Count.EqualTo(kept));
        }

        [Test]
        public void WithoutAKeyringTheSwitchIsOffAndSaysWhy()
        {
            maps = new GetMapsWorld(signedIn: false);
            maps.World.Keyring.Available = false;
            maps.Screen.Open();

            maps.Until(() => Card.Notice == SignInNotice.NoKeyring, "the keyring to have said nothing");
            Assert.That(Card.CanStay, Is.False);
            for (int i = 0; i < 10; i++)
            {
                maps.Press(Key.Tab);
                Assert.That(maps.Screen.Focus, Is.Not.EqualTo(GetMapsFocus.SignInStay));
            }
        }

        [Test]
        public void NothingIsSaidAgainstTheKeyringBeforeItHasAnswered()
        {
            maps = new GetMapsWorld(signedIn: false);
            var unlocked = new TaskCompletionSource();
            maps.World.Keyring.Locked = unlocked.Task;
            maps.World.Keyring.Available = false;
            maps.Screen.Open();
            maps.Step();

            Assert.That(Card.Notice, Is.EqualTo(SignInNotice.None));
            Assert.That(Card.CanStay, Is.True);

            unlocked.SetResult();
            maps.Until(() => Card.Notice == SignInNotice.NoKeyring, "the keyring's answer");
        }

        [Test]
        public void AnEmptyFieldIsAskedForAndNothingIsSent()
        {
            Open();

            maps.Press(Key.Enter);
            Assert.That(Notices, Is.EqualTo(new[] { Texts.Signin.ToastNeedName() }));
            Assert.That(maps.Screen.Focus, Is.EqualTo(GetMapsFocus.SignInName));

            Write(Name);
            maps.Press(Key.Enter);
            Assert.That(maps.Screen.Focus, Is.EqualTo(GetMapsFocus.SignInPassword), "from the name on to the password");
            maps.Press(Key.Enter);
            Assert.That(Notices[^1], Is.EqualTo(Texts.Signin.ToastNeedPassword()));
            Assert.That(Asked(Sessions), Is.Zero);
            Assert.That(Account.State, Is.InstanceOf<AccountState.SignedOut>(), "nothing is on its way either");
        }

        [Test]
        public void BackspaceErasesAndControlBackspaceErasesAll()
        {
            Open();
            Write("abc");

            maps.Press(Key.BackSpace);
            Assert.That(Card.Name, Is.EqualTo("ab"));
            maps.Press(Key.BackSpace, ModifierKeys.Control);
            Assert.That(Card.Name, Is.Empty);
        }

        [Test]
        public void ControlVPastesTheFirstLineIntoTheField()
        {
            Open();
            maps.Focus(GetMapsFocus.SignInName);
            Write(Name);
            maps.Focus(GetMapsFocus.SignInPassword);
            maps.Copied = Password + "\r\nanother line";

            maps.Press(Key.V, ModifierKeys.Control);
            maps.Clipboard.Serve();
            maps.Step();

            Assert.That(Card.Password.Length, Is.EqualTo(Password.Length));
            maps.Press(Key.Enter);
            maps.Until(() => Account.State is AccountState.SignedIn, "the sign-in");
        }

        [Test]
        public void AWrongPasswordIsSaidAndTheNameStays()
        {
            Open();
            Fill(password: "not the one");
            maps.Press(Key.Enter);
            maps.Until(() => Card.Notice == SignInNotice.NameOrPassword, "the refusal");

            Assert.Multiple(() =>
            {
                Assert.That(Card.Name, Is.EqualTo(Name));
                Assert.That(Card.Password.Length, Is.Zero);
                Assert.That(maps.Screen.Focus, Is.EqualTo(GetMapsFocus.SignInPassword));
            });
        }

        [Test]
        public void TooManyTriesLockTheCardUntilTheCountdownEnds()
        {
            Open();
            maps.Intercept = request => SignsIn(request)
                ? FakeMapServer.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromSeconds(272), "ERR_TOO_MANY_TRIES")
                : null;
            Fill();
            maps.Press(Key.Enter);
            maps.Until(() => Card.Notice == SignInNotice.TooManyTries, "the refusal");
            string first = Card.Wait!.Value;

            Write("more");
            maps.Press(Key.Enter);
            Assert.That(Card.Locked, Is.True);
            Assert.That(Card.Password.Length, Is.Zero, "a locked field takes nothing");
            Assert.That(Asked(Sessions), Is.EqualTo(1));

            maps.World.Ahead = TimeSpan.FromSeconds(200);
            maps.Step();
            Assert.That(Card.Wait!.Value, Is.Not.EqualTo(first), "the countdown runs");

            maps.World.Ahead = TimeSpan.FromSeconds(300);
            maps.Step();
            Assert.That(Card.Notice, Is.EqualTo(SignInNotice.None));
            maps.Focus(GetMapsFocus.SignInPassword);
            Write("again");
            Assert.That(Card.Password.Length, Is.EqualTo(5));
        }

        [TestCase("ERR_ACCOUNT_SUSPENDED", SignInNotice.Suspended)]
        [TestCase("ERR_ACCOUNT_CLOSING", SignInNotice.Closing)]
        [TestCase("ERR_SOMETHING_ELSE", SignInNotice.Refused)]
        public void AnAccountThatMayNotSignInIsToldSo(string code, SignInNotice notice)
        {
            Open();
            maps.Intercept = request => SignsIn(request) ? FakeMapServer.Status(HttpStatusCode.Forbidden, code: code) : null;
            Fill();
            maps.Press(Key.Enter);

            maps.Until(() => Card.Notice == notice, "the refusal");
        }

        [Test]
        public void AServerThatIsAwayIsSaidAndTheNextTryReachesIt()
        {
            Open();
            maps.Intercept = request => SignsIn(request) ? throw new HttpRequestException("the connection was refused") : null;
            Fill();
            maps.Press(Key.Enter);
            maps.Until(() => Card.Notice == SignInNotice.ServerAway, "the lack of an answer");
            Assert.That(maps.Screen.Focus, Is.EqualTo(GetMapsFocus.SignInPassword));
            Assert.That(Card.Name, Is.EqualTo(Name));

            maps.Intercept = null;
            Write(Password);
            maps.Press(Key.Enter);
            maps.Until(() => Account.State is AccountState.SignedIn, "the sign-in");
        }

        [Test]
        public void EscapeGivesUpASignInOnItsWay()
        {
            Open();
            using var answer = new ManualResetEventSlim();
            maps.Intercept = request =>
            {
                if (SignsIn(request)) answer.Wait(HangGuard.Limit);
                return null;
            };
            Fill();
            maps.Press(Key.Enter);
            Assert.That(Card.Stage, Is.EqualTo(SignInStage.Checking));
            Assert.That(maps.Screen.Focus, Is.EqualTo(GetMapsFocus.SignInSubmit), "on Cancel");

            Assert.That(maps.Screen.HandleKey(Key.Escape, ModifierKeys.None), Is.True, "the page stays");
            maps.Step();
            answer.Set();
            for (int i = 0; i < 20; i++) maps.Step();

            Assert.Multiple(() =>
            {
                Assert.That(Card.Stage, Is.EqualTo(SignInStage.Form));
                Assert.That(Card.Notice, Is.EqualTo(SignInNotice.None));
                Assert.That(Account.State, Is.InstanceOf<AccountState.SignedOut>());
                Assert.That(Notices, Is.Empty);
            });
        }

        [Test]
        public void ASecondEnterDoesNotGiveUpWhatTheFirstSent()
        {
            Open();
            using var answer = new ManualResetEventSlim();
            maps.Intercept = request =>
            {
                if (SignsIn(request)) answer.Wait(HangGuard.Limit);
                return null;
            };
            Fill();

            maps.Press(Key.Enter);
            maps.Press(Key.Enter);
            maps.Press(Key.Space);

            Assert.That(Account.State, Is.InstanceOf<AccountState.SigningIn>(), "a second press gave the sign-in up");
            answer.Set();
            maps.Until(() => Account.State is AccountState.SignedIn, "the sign-in");
        }

        // The clipboard answers from the window's thread, so the focus can have moved on when its text arrives.
        [Test]
        public void APasteReadLateGoesToTheFieldThatAskedAndNoOther()
        {
            Open();
            maps.Focus(GetMapsFocus.SignInName);
            Write(Name);
            maps.Focus(GetMapsFocus.SignInPassword);
            maps.Copied = Password;

            maps.Press(Key.V, ModifierKeys.Control);
            maps.Press(Key.Tab, ModifierKeys.Shift);
            maps.Clipboard.Serve();
            maps.Step();

            Assert.Multiple(() =>
            {
                Assert.That(Card.Name, Is.EqualTo(Name), "the password must not reach the field that shows its text");
                Assert.That(Card.Password.Length, Is.EqualTo(Password.Length));
            });
        }

        [Test]
        public void APasteStillOnItsWayIsDroppedOnceThePasswordIsSent()
        {
            Open();
            Fill(password: "not the one");
            maps.Copied = Password;
            maps.Press(Key.V, ModifierKeys.Control);

            maps.Press(Key.Enter);
            maps.Until(() => Card.Notice == SignInNotice.NameOrPassword, "the refusal");
            maps.Clipboard.Serve();
            maps.Step();

            Assert.That(Card.Password.Length, Is.Zero, "the field took text after its password was sent");
        }

        [Test]
        public void SigningOutEverywhereWhileAKeptSignInIsCheckedSaysThatItCouldNot()
        {
            maps = new GetMapsWorld(signedIn: false);
            maps.World.Keyring.Kept[FakeMapServer.Address] = Server.OpenSession();
            using var answer = new ManualResetEventSlim();
            maps.Intercept = request =>
            {
                if (request.RequestUri!.AbsolutePath == "/api/v1/me") answer.Wait(HangGuard.Limit);
                return null;
            };
            maps.OpenWith(Map(1));
            maps.Until(() => Account.State is AccountState.SigningIn && maps.Model.Page == GetMapsPage.Results, "the check to be on its way");

            maps.Focus(GetMapsFocus.Account);
            maps.Press(Key.Enter);
            maps.Press(Key.Down);
            maps.Press(Key.Down);
            maps.Press(Key.Enter);
            maps.Press(Key.Up);
            maps.Press(Key.Enter);

            Assert.That(Notices, Is.EqualTo(new[] { Texts.Signin.ToastSignOutFailed() }), "nothing was sent, so that has to be said");
            Assert.That(maps.Notices[0].Type, Is.EqualTo(ToastType.Warning));
            Assert.That(Asked("/api/v1/me/sessions"), Is.Zero);

            answer.Set();
            maps.Until(() => Account.State is AccountState.SignedIn, "the check");
            maps.Notices.Clear();
            maps.Focus(GetMapsFocus.Account);
            maps.Press(Key.Enter);
            maps.Press(Key.Down);
            maps.Press(Key.Enter);
            maps.Step();

            Assert.That(Notices, Is.EqualTo(new[] { Texts.Signin.ToastSignedOut() }), "only this computer was signed out");
        }

        [Test]
        public void EscapeOnTheCardLeavesThePageAndForgetsThePassword()
        {
            Open();
            Fill();

            Assert.That(maps.Screen.HandleKey(Key.Escape, ModifierKeys.None), Is.False, "left to the layer, which closes the page");
            maps.Screen.Close();
            maps.Screen.Open();
            maps.Step();

            Assert.That(Card.Password.Length, Is.Zero);
            Assert.That(Card.Name, Is.EqualTo(Name));
        }

        [Test]
        public void ASignInThatEndsAfterThePageWasLeftIsSaidByANotice()
        {
            Open();
            using var answer = new ManualResetEventSlim();
            maps.Intercept = request =>
            {
                if (SignsIn(request)) answer.Wait(HangGuard.Limit);
                return null;
            };
            Fill();
            maps.Press(Key.Enter);
            maps.Screen.Close();
            answer.Set();

            maps.Until(() => Notices.Length > 0, "the notice");

            Assert.That(Notices, Is.EqualTo(new[] { Texts.Signin.ToastDone(Name) }));
        }

        [Test]
        public void ASessionTheServerEndsShowsTheCardAndTheSignInGoesOnWhereThePlayerWas()
        {
            Open(signedIn: true);
            UntilTheMaps();
            Server.EndSessions();
            var seen = new HashSet<GetMapsPage>();

            maps.Type("song");
            maps.Until(() =>
            {
                seen.Add(maps.Model.Page);
                return maps.Model.Page == GetMapsPage.SignIn;
            }, "the card");

            Assert.That(seen, Has.None.EqualTo(GetMapsPage.Unreachable));
            Assert.That(Card.Notice, Is.EqualTo(SignInNotice.SignedOutByServer));
            Fill();
            maps.Press(Key.Enter);
            maps.Until(() => Account.State is AccountState.SignedIn, "the sign-in");
            maps.Step(1500.0);
            UntilTheMaps();
            Assert.That(maps.Screen.Query, Is.EqualTo("song"));
            Assert.That(maps.Screen.Focus, Is.EqualTo(GetMapsFocus.Search));
        }

        // Two downloads, the first of them finished. The session ends while the keys are where the caller puts them, the second
        // download finishes behind the card, and the player signs in again.
        private void SignInAgainWhileADownloadFinishes(Action<DownloadQueue> begin, Action place, Func<IReadOnlyList<MapDownload>, bool> finished)
        {
            Open(signedIn: true);
            for (int number = 2; number <= 3; number++) Server.Maps[number] = Map(number);
            UntilTheMaps();
            begin(maps.World.Service.Downloads);
            Server.EndSessions();

            // The search that finds the session gone waits for a pause in the typing.
            maps.Screen.HandleText('s');
            place();
            maps.Until(() => maps.Model.Page == GetMapsPage.SignIn, "the card");
            maps.Until(() => finished(maps.World.Service.Downloads.Items), "the download to finish");
            // Past the moment in which the list keeps its lines.
            maps.Step(1_000.0);
            maps.Step();
            Fill();
            maps.Press(Key.Enter);
            maps.Until(() => Account.State is AccountState.SignedIn, "the sign-in");
            maps.Step(1_500.0);
            UntilTheMaps();
        }

        [Test]
        public void ADownloadThatFinishesBehindTheCardLeavesTheFocusOnTheNext()
        {
            var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            SignInAgainWhileADownloadFinishes(queue =>
            {
                Server.Hold = (1, first.Task);
                queue.Add(maps.World.Listed(Map(1)));
                // With a byte of it here, it is held whatever holds the next one.
                maps.Until(() => queue.Items[0].ReceivedBytes > 0, "the first to begin");
                Server.Hold = (1, new TaskCompletionSource().Task);
                queue.Add(maps.World.Listed(Map(2)));
                maps.Until(() => queue.Items[1].ReceivedBytes > 0, "the second to begin");
            }, () =>
            {
                maps.Press(Key.J, ModifierKeys.Control);
                Assert.That(maps.Model.Queue[maps.Model.FocusedJob].Item.Number, Is.EqualTo(1));
                // Its other files are not held; the file of the second that is on its way stays so.
                Server.Hold = null;
                first.SetResult();
            }, items => items[0].State is DownloadState.Done);

            Assert.That(maps.Model.Focus, Is.EqualTo(GetMapsFocus.Queue));
            Assert.That(maps.Model.Queue[maps.Model.FocusedJob].Item.Number, Is.EqualTo(2), "the first is folded away");
        }

        [Test]
        public void TheLastDownloadThatFinishesBehindTheCardLeavesTheFocusOnAButtonThatIsThere()
        {
            var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            SignInAgainWhileADownloadFinishes(queue =>
            {
                queue.Add(maps.World.Listed(Map(1)));
                maps.Until(() => queue.Items[0].State is DownloadState.Done, "the first to finish");
                Server.Hold = (1, second.Task);
                queue.Add(maps.World.Listed(Map(2)));
                maps.Until(() => queue.Items[1].ReceivedBytes > 0, "the second to begin");
            }, () =>
            {
                maps.Press(Key.J, ModifierKeys.Control);
                maps.Focus(GetMapsFocus.QueueDone);
                Assert.That(maps.Model.FocusIndex, Is.Zero, "on the button that shows the finished ones");
                second.SetResult();
            }, items => items.All(i => i.State is DownloadState.Done));

            Assert.That((maps.Model.Focus, maps.Model.FocusIndex), Is.EqualTo(((GetMapsFocus?)GetMapsFocus.QueueDone, 1)), "with all finished nothing is folded");
        }

        [Test]
        public void WhatWasAskedForDownloadsOnceThePlayerHasSignedInAgain()
        {
            Open(signedIn: true);
            UntilTheMaps();
            Server.EndSessions();

            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.SignIn?.Downloads != null, "the download to wait");
            Assert.That(Card.Downloads!.Value, Is.EqualTo(Texts.Maps.DownloadAfterSignin()));

            Fill();
            maps.Press(Key.Enter);
            maps.Until(() => maps.World.Service.Downloads.Items.Any(i => i.State is DownloadState.Done), "the map to arrive");
        }

        [Test]
        public void ThePanelSignsOutOnThisComputer()
        {
            Open(signedIn: true);
            UntilTheMaps();

            maps.Focus(GetMapsFocus.Account);
            maps.Press(Key.Enter);
            Assert.That(maps.Screen.Panel, Is.EqualTo(GetMapsPanel.Account));
            maps.Press(Key.Down);
            maps.Press(Key.Enter);

            Assert.Multiple(() =>
            {
                Assert.That(maps.Model.Page, Is.EqualTo(GetMapsPage.SignIn));
                Assert.That(maps.Screen.Panel, Is.EqualTo(GetMapsPanel.None));
                Assert.That(Card.Notice, Is.EqualTo(SignInNotice.None));
                Assert.That(Notices, Is.EqualTo(new[] { Texts.Signin.ToastSignedOut() }));
            });
            maps.Until(() => Server.Sessions.IsEmpty, "the server to be told");
        }

        [Test]
        public void SigningOutEverywhereAsksOnceAndEndsEverySession()
        {
            Open(signedIn: true);
            UntilTheMaps();
            Server.OpenSession();
            maps.Focus(GetMapsFocus.Account);
            maps.Press(Key.Enter);
            maps.Press(Key.Down);
            maps.Press(Key.Down);
            maps.Press(Key.Enter);
            Assert.That(maps.Model.Account!.Asking, Is.True);

            // The cursor lies on the answer that keeps the sign-in.
            maps.Press(Key.Enter);
            Assert.That(maps.Model.Account!.Asking, Is.False);
            Assert.That(Server.Sessions, Has.Count.EqualTo(2));

            maps.Press(Key.Enter);
            maps.Press(Key.Up);
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Page == GetMapsPage.SignIn, "the card");

            Assert.That(Server.Sessions, Is.Empty);
            Assert.That(Notices, Is.EqualTo(new[] { Texts.Signin.ToastSignedOutAll() }));
        }

        [Test]
        public void EscapeTakesBackTheQuestionAndThenClosesThePanel()
        {
            Open(signedIn: true);
            UntilTheMaps();
            maps.Focus(GetMapsFocus.Account);
            maps.Press(Key.Enter);
            maps.Press(Key.Down);
            maps.Press(Key.Down);
            maps.Press(Key.Enter);

            maps.Press(Key.Escape);
            Assert.That(maps.Screen.Panel, Is.EqualTo(GetMapsPanel.Account));
            Assert.That(maps.Model.Account!.Asking, Is.False);
            maps.Press(Key.Escape);
            Assert.That(maps.Screen.Panel, Is.EqualTo(GetMapsPanel.None));
            Assert.That(maps.Screen.Focus, Is.EqualTo(GetMapsFocus.Account));
        }

        [Test]
        public void SigningOutEverywhereThatFailsSaysSoAndKeepsThePlayerSignedIn()
        {
            Open(signedIn: true);
            UntilTheMaps();
            maps.Intercept = request => request.RequestUri!.AbsolutePath == "/api/v1/me/sessions"
                ? FakeMapServer.Status(HttpStatusCode.InternalServerError)
                : null;
            maps.Focus(GetMapsFocus.Account);
            maps.Press(Key.Enter);
            maps.Press(Key.Down);
            maps.Press(Key.Down);
            maps.Press(Key.Enter);
            maps.Press(Key.Up);
            maps.Press(Key.Enter);

            maps.Until(() => Notices.Length > 0, "the notice");

            Assert.That(Notices, Is.EqualTo(new[] { Texts.Signin.ToastSignOutFailed() }));
            Assert.That(maps.Notices[0].Type, Is.EqualTo(ToastType.Warning));
            Assert.That(maps.Model.Page, Is.EqualTo(GetMapsPage.Results));
        }

        [Test]
        public void TheProfileOfTheComputerStaysInReach()
        {
            Open(signedIn: true);
            UntilTheMaps();
            maps.Focus(GetMapsFocus.Account);
            maps.Press(Key.Enter);
            maps.Press(Key.Enter);

            Assert.That(maps.OpenedProfile, Is.EqualTo(1));
            Assert.That(maps.Screen.Panel, Is.EqualTo(GetMapsPanel.None));
        }

        [Test]
        public void HeaderUserPillRedrawsImmediatelyOnSignInLocalNameChangeAndSignOut()
        {
            Open(signedIn: false);
            maps.LocalPlayerName = "Practice";
            maps.Step();
            Assert.That(maps.Model.UserPill, Is.Not.Null);
            Assert.That((maps.Model.UserPill!.DisplayName, maps.Model.UserPill.IsSignedIn), Is.EqualTo(("Practice", false)));

            Fill();
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.SignIn?.Stage == SignInStage.Done, "sign in");
            maps.Step(1500.0);
            UntilTheMaps();
            Assert.That((maps.Model.UserPill!.DisplayName, maps.Model.UserPill.IsSignedIn),
                Is.EqualTo(($"{Name} · Practice", true)));

            // Changing local profile name to match account name (case-insensitively) deduplicates via PillStamp.
            maps.LocalPlayerName = Name.ToLowerInvariant();
            maps.Step();
            Assert.That((maps.Model.UserPill!.DisplayName, maps.Model.UserPill.IsSignedIn),
                Is.EqualTo((Name, true)));

            // Signing out immediately restores offline display and clears the online flag.
            maps.LocalPlayerName = "Practice";
            Account.SignOut();
            maps.Step();
            Assert.That((maps.Model.UserPill!.DisplayName, maps.Model.UserPill.IsSignedIn),
                Is.EqualTo(("Practice", false)));
        }
    }
}
