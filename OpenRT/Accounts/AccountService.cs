using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.MapDownloads;

namespace OpenRT.Accounts
{
    /// <summary>
    /// The player's sign-in to the map server. Every member but <see cref="Dispose"/> is called on the update thread and none
    /// waits for the server or the keyring: a command returns at once, and <see cref="Update"/> publishes what came of it in
    /// <see cref="State"/>. A later command replaces the question of an earlier one, whose answer is then not taken.
    /// </summary>
    public sealed class AccountService : IDisposable
    {
        /// <summary>What closing the game waits for, at most, for the keyring and the server together.</summary>
        internal static readonly TimeSpan DefaultCloseLimit = TimeSpan.FromSeconds(1);

        private readonly AccountClient client;
        private readonly ServerSession session;
        private readonly ITokenKeyring keyring;
        private readonly string server;
        private readonly string device;
        private readonly Func<DateTimeOffset> clock;
        private readonly Action<string> log;

        // One piece after another, so that a token removed after it was written stays removed.
        private readonly DiskWorker keyringWorker;
        private readonly CancellationTokenSource closing = new();
        // The sessions being ended behind the player's back, which closing the game waits for briefly.
        private readonly List<Task> endings = new();

        private Task<(bool Answers, string? Token)>? loading;
        private Task<Action>? asking;
        private CancellationTokenSource? cancel;
        // The token the keyring holds; a session with any other ends when the game closes.
        private volatile SessionToken? kept;
        private bool started;
        private bool commanded;
        private bool disposed;

        /// <param name="server">The server's address, which the keyring keeps the token under.</param>
        /// <param name="device">How the server lists this session.</param>
        internal AccountService(AccountClient client, ServerSession session, ITokenKeyring keyring, string server, string device,
            Func<DateTimeOffset> clock, Action<string> log)
        {
            this.client = client;
            this.session = session;
            this.keyring = keyring;
            this.server = server;
            this.device = device;
            this.clock = clock;
            this.log = log;
            keyringWorker = new DiskWorker(log);
        }

        /// <summary>How the server lists a session of this computer: the game and the system, nothing of the computer itself.</summary>
        public static string DeviceName =>
            OperatingSystem.IsWindows() ? "OpenRT on Windows" :
            OperatingSystem.IsLinux() ? "OpenRT on Linux" :
            OperatingSystem.IsMacOS() ? "OpenRT on macOS" : "OpenRT";

        public AccountState State { get; private set; } = new AccountState.SignedOut(SignOutCause.None);

        /// <summary>
        /// Whether a keyring answers that can keep the sign-in. False until it has been asked, which the first steps of the game
        /// do.
        /// </summary>
        public bool CanStaySignedIn { get; private set; }

        /// <summary>Whether the keyring has had its say, before which <see cref="CanStaySignedIn"/> says nothing yet.</summary>
        internal bool KeyringAnswered => started && loading == null;

        /// <summary>Whether the session is kept for the next start of the game.</summary>
        public bool StaysSignedIn => session.Token is { } held && ReferenceEquals(held, kept);

        /// <summary>
        /// How many maps the account may download today and has; null while it is not known. Downloads count here as the server
        /// grants them; <see cref="AskDownloads"/> asks for its own number.
        /// </summary>
        public DailyDownloads? DownloadsToday => session.Downloads;

        /// <summary>
        /// Whether the server has refused this account a download today because the day's are used up, and has not told of any left
        /// since. A download refused on another day or to another account does not count.
        /// </summary>
        public bool DownloadsRefused => session.DownloadsRefused;

        internal ServerSession Session => session;

        /// <summary>A test that looks for the end of a session gives a busy machine longer than a player would wait.</summary>
        internal TimeSpan CloseLimit { get; set; } = DefaultCloseLimit;

        internal Task? Pending => asking;

        /// <summary>
        /// Takes up the kept token of an earlier run, in the background, and asks the server who is signed in. Done once;
        /// <see cref="Update"/> does it when nothing else has.
        /// </summary>
        public void Start()
        {
            if (started || disposed) return;
            started = true;
            (bool Answers, string? Token) found = default;
            loading = keyringWorker.Run(() => found = keyring.Read(server))
                .ContinueWith(_ => found, CancellationToken.None, TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default);
        }

        /// <summary>
        /// Signs in. Ignored while a sign-in or sign-out is on its way, and while a session is held. The name and password are
        /// sent and then forgotten.
        /// </summary>
        /// <param name="staySignedIn">Keeps the session in the system's keyring; otherwise it ends when the game closes.</param>
        public void SignIn(string name, string password, bool staySignedIn)
        {
            if (disposed) return;
            Start();
            TakeEnd();
            if (State is AccountState.SigningIn or AccountState.SigningOut || session.Token != null) return;
            commanded = true;
            State = new AccountState.SigningIn();
            string typed = name.Trim();
            Ask(token => client.SignInAsync(typed, password, device, token), answer => TakeSignIn(answer, staySignedIn));
        }

        /// <summary>
        /// Signs out here. The token is forgotten at once; the server is told in the background, and an unreachable server ends
        /// the unused session by itself later.
        /// </summary>
        public void SignOut()
        {
            if (disposed) return;
            Start();
            TakeEnd();
            commanded = true;
            Stop();
            var held = session.Clear();
            Forget(held);
            State = new AccountState.SignedOut(SignOutCause.ByPlayer);
            if (held != null) EndQuietly(held);
        }

        /// <summary>
        /// Ends every session of the account. The player stays signed in until the server has done it, so that a failure is
        /// seen: the state is then <see cref="AccountState.ServerAway"/>.
        /// </summary>
        public void SignOutEverywhere()
        {
            if (disposed) return;
            TakeEnd();
            if (State is AccountState.SigningIn or AccountState.SigningOut || session.Token is not { } held) return;
            State = new AccountState.SigningOut();
            Ask(token => client.EndAllAsync(held, token), answer =>
            {
                if (answer is MapAnswer<bool>.Failed { Failure: var failure })
                {
                    Away(failure, stillSignedIn: true);
                    return;
                }
                session.Clear();
                Forget(held);
                State = new AccountState.SignedOut(SignOutCause.ByPlayer);
            });
        }

        /// <summary>Asks the server again who is signed in, after it gave no answer.</summary>
        public void Check()
        {
            if (disposed) return;
            TakeEnd();
            if (asking == null && session.Token is { } held) AskWho(held);
        }

        /// <summary>
        /// Asks the server how many downloads the day has left, in the background and without a change of <see cref="State"/>.
        /// Nothing is asked while nobody is signed in or while the check of a sign-in is on its way, which brings the number too.
        /// </summary>
        public void AskDownloads()
        {
            if (disposed) return;
            TakeEnd();
            if (asking == null && State is AccountState.SignedIn && session.Token is { } held) AskWho(held, quietly: true);
        }

        /// <summary>
        /// Does <see cref="AskDownloads"/> whenever the number is due, for a page that shows it (each step).
        /// </summary>
        public void KeepDownloadsCurrent()
        {
            if (session.DownloadsDue) AskDownloads();
        }

        /// <summary>One step of the game: takes what has arrived.</summary>
        public void Update()
        {
            if (disposed) return;
            Start();
            if (loading is { IsCompleted: true }) TakeLoaded(loading);
            if (asking is { IsCompleted: true } done)
            {
                asking = null;
                if (done.IsCompletedSuccessfully) done.Result();
                else if (done.IsFaulted)
                {
                    // Only the kind of the error: its text could hold what was sent.
                    var failure = new MapFailure(MapFault.Unreadable, "ERR_ACCOUNT_FAILED", done.Exception.GetBaseException().GetType().Name);
                    Away(failure, session.Token != null);
                }
            }
            TakeEnd();
        }

        /// <summary>
        /// Ends a session that is not kept in the keyring, and waits <see cref="CloseLimit"/> at most in all. Called once the
        /// update thread has stopped.
        /// </summary>
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Stop();
            var waited = Stopwatch.StartNew();
            // What the keyring still writes decides whether the session is kept. It gets a quarter; the server gets the rest.
            if (!keyringWorker.Finish(CloseLimit / 4)) log("[WARN] ERR_ACCOUNT_KEYRING_BUSY: the keyring has not answered; the game closes without it");
            var held = session.Clear();
            if (held != null && !ReferenceEquals(held, kept)) EndQuietly(held);
            var rest = CloseLimit - waited.Elapsed;
            if (rest < TimeSpan.Zero) rest = TimeSpan.Zero;
            closing.CancelAfter(rest);
            if (!Task.WaitAll(endings.ToArray(), rest))
                log("[WARN] ERR_ACCOUNT_END_UNSENT: the server did not answer in time; the unused session ends by itself");
            client.Dispose();
        }

        private void TakeLoaded(Task<(bool Answers, string? Token)> read)
        {
            loading = null;
            var (answers, text) = read.IsCompletedSuccessfully ? read.Result : default;
            CanStaySignedIn = answers;
            var token = SessionToken.From(text);
            if (token == null) return;
            // The player signed in or out before the keyring answered: the kept session is not wanted any more.
            if (commanded)
            {
                EndQuietly(token);
                return;
            }
            kept = token;
            session.Begin(token);
            AskWho(token);
        }

        // Quietly, the state changes only when the answer tells something new.
        private void AskWho(SessionToken held, bool quietly = false)
        {
            if (!quietly) State = new AccountState.SigningIn();
            session.DownloadsAsked();
            Ask(token => client.MeAsync(held, token), answer =>
            {
                // A session that ended meanwhile is published by TakeEnd.
                if (!ReferenceEquals(session.Token, held)) return;
                switch (answer)
                {
                    case MapAnswer<Account>.Ok { Value: { Standing: AccountStanding.Suspended } }:
                        session.End(held, SessionEnd.Suspended);
                        break;
                    case MapAnswer<Account>.Ok { Value: { Standing: AccountStanding.Closing } }:
                        session.End(held, SessionEnd.Closing);
                        break;
                    case MapAnswer<Account>.Ok { Value: var account }:
                        session.DownloadsTold(held, account.Downloads, account.ServerTime);
                        if (State is not AccountState.SignedIn { Name: var name } || name != account.Name)
                            State = new AccountState.SignedIn(account.Name);
                        break;
                    case MapAnswer<Account>.Failed { Failure: var failure }:
                        session.DownloadsUnanswered(held);
                        if (quietly) Report(failure);
                        else Away(failure, stillSignedIn: true);
                        break;
                }
            });
        }

        private void TakeSignIn(MapAnswer<NewSession> answer, bool staySignedIn)
        {
            if (answer is MapAnswer<NewSession>.Ok { Value: var made })
            {
                session.Begin(made.Token);
                Keep(made.Token, staySignedIn);
                State = new AccountState.SignedIn(made.Name);
                return;
            }
            var failure = ((MapAnswer<NewSession>.Failed)answer).Failure;
            SignInRefusal? refusal = failure.Fault switch
            {
                MapFault.SignInRefused => SignInRefusal.NameOrPassword,
                MapFault.TooManyTries => SignInRefusal.TooManyTries,
                MapFault.Suspended => SignInRefusal.Suspended,
                MapFault.Closing => SignInRefusal.Closing,
                MapFault.Refused => SignInRefusal.Other,
                _ => null
            };
            if (refusal is not { } reason)
            {
                Away(failure, stillSignedIn: false);
                return;
            }
            Report(failure);
            State = new AccountState.Refused(reason, reason == SignInRefusal.TooManyTries ? clock() + failure.RetryAfter : null);
        }

        private void TakeEnd()
        {
            if (session.TakeEnd() is not { } over) return;
            Stop();
            Forget(over.Token);
            log($"[INFO] ERR_ACCOUNT_SESSION_ENDED: the server ended the session ({over.Why})");
            State = over.Why switch
            {
                SessionEnd.Suspended => new AccountState.Refused(SignInRefusal.Suspended, null),
                SessionEnd.Closing => new AccountState.Refused(SignInRefusal.Closing, null),
                _ => new AccountState.SignedOut(SignOutCause.ByServer)
            };
        }

        private void Away(MapFailure failure, bool stillSignedIn)
        {
            Report(failure);
            State = new AccountState.ServerAway(failure.Fault, stillSignedIn);
        }

        private void Report(MapFailure failure) => log($"[WARN] {failure.Code}: {failure.Detail.ReplaceLineEndings(" ")}");

        private void Keep(SessionToken token, bool stay)
        {
            kept = null;
            keyringWorker.Post(() =>
            {
                if (stay && keyring.Write(server, token.Value)) kept = token;
                // An earlier token of this server must not come back at the next start.
                else keyring.Delete(server);
            });
        }

        // Removes the kept token when it is `gone`, or whatever is kept for null. Another window of the game can have signed in
        // meanwhile, and its newer token stays.
        private void Forget(SessionToken? gone)
        {
            kept = null;
            keyringWorker.Post(() =>
            {
                if (gone == null || keyring.Read(server).Token == gone.Value) keyring.Delete(server);
            });
        }

        private void Ask<T>(Func<CancellationToken, Task<MapAnswer<T>>> send, Action<MapAnswer<T>> take)
        {
            Stop();
            var source = new CancellationTokenSource();
            cancel = source;
            var token = source.Token;
            // On a worker from the first line: making the connection's parts must not hold up a frame.
            asking = Task.Run<Action>(async () =>
            {
                var answer = await send(token).ConfigureAwait(false);
                return () => take(answer);
            }, token);
        }

        private void Stop()
        {
            cancel?.Cancel();
            cancel?.Dispose();
            cancel = null;
            asking = null;
        }

        private void EndQuietly(SessionToken token)
        {
            var until = closing.Token;
            endings.RemoveAll(task => task.IsCompleted);
            endings.Add(Task.Run(async () =>
            {
                try
                {
                    if (await client.EndAsync(token, until).ConfigureAwait(false) is MapAnswer<bool>.Failed { Failure: var failure })
                        Report(failure);
                }
                catch (OperationCanceledException)
                {
                    // The game is closing and does not wait longer.
                }
                // The boundary of the worker: closing the game waits for it, and must not fail for it.
                catch (Exception ex)
                {
                    log($"[WARN] ERR_ACCOUNT_END_FAILED: {ex.GetType().Name}");
                }
            }));
        }
    }
}
