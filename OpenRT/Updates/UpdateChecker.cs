using System;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Configuration;
using OpenRT.UI.Notifications;

namespace OpenRT.Updates
{
    /// <summary>
    /// Asks for the newest release in the background, at most once a day, and shows the notice of a newer version on the menus.
    /// Every member is called on the update thread. A question never starts during a play, and a play that starts stops the one
    /// under way. Every failure is one line in the log and nothing on screen.
    /// </summary>
    public sealed class UpdateChecker : IDisposable
    {
        public const string OpenKeyHint = "Ctrl+U";
        public const string DismissKeyHint = "Ctrl+D";

        private readonly IReleaseFeed feed;
        private readonly UpdateSettings settings;
        private readonly NotificationOverlay toasts;
        private readonly string running;
        private readonly Func<DateTimeOffset> clock;
        private readonly Action<string> openPage;
        private readonly Action<string> log;

        private CancellationTokenSource? cancel;
        private Task<ReleaseAnswer>? asking;

        // The version whose notice has had its time or whose page was opened: it waits for the next start of the game.
        private string? closed;
        private string? shown;

        // What to announce, worked out again only when a saved version changes: a frame builds no text.
        private string? knownNewest;
        private string? knownDismissed;
        private SemanticVersion? announced;

        /// <param name="running">The version of the running game.</param>
        /// <param name="clock">The time now.</param>
        /// <param name="openPage">Opens an address in the player's browser.</param>
        /// <param name="log">Takes the lines of the log.</param>
        public UpdateChecker(IReleaseFeed feed, UpdateSettings settings, NotificationOverlay toasts, string running,
            Func<DateTimeOffset> clock, Action<string> openPage, Action<string> log)
        {
            this.feed = feed;
            this.settings = settings;
            this.toasts = toasts;
            this.running = running;
            this.clock = clock;
            this.openPage = openPage;
            this.log = log;
        }

        /// <summary>The question under way; null while there is none.</summary>
        public Task? Pending => asking;

        /// <summary>One step of the game.</summary>
        /// <param name="playing">A play or a replay is on.</param>
        /// <param name="menuInView">A menu screen is in view with no dialog over it, where a notice may show.</param>
        public void Update(bool playing, bool menuInView)
        {
            if (!UpdateRules.Asks(settings.Check.Value, running))
            {
                StopAsking();
                toasts.WithdrawNotice();
                return;
            }

            TakeAnswer();
            if (playing) cancel?.Cancel();
            else if (asking == null && IsDue()) Ask();

            var version = menuInView && !playing ? Announced() : null;
            if (version == null || version.ToString() == closed)
            {
                toasts.WithdrawNotice();
                return;
            }
            if (!toasts.HasNotice || shown != version.ToString()) Show(version);
        }

        /// <summary>The notice of <paramref name="version"/>: what it says, its two buttons and what each does.</summary>
        public static NoticeToast Notice(SemanticVersion version, Action open, Action dismiss, Action expired) => new()
        {
            Title = Texts.Messages.NewVersionTitle(),
            Description = Texts.Messages.NewVersionAvailable(version.ToString()),
            ButtonLabel = Texts.Messages.NewVersionOpenPage(),
            KeyHint = OpenKeyHint,
            OnAction = open,
            DismissLabel = Texts.Messages.NewVersionDismiss(),
            DismissKeyHint = DismissKeyHint,
            OnDismiss = dismiss,
            OnExpired = expired
        };

        public void Dispose() => StopAsking();

        private bool IsDue()
        {
            long asked = settings.LastAsked.Value;
            // 0 is "never asked"; a clock set before 1970 gives a time below it, which counts like any other.
            DateTimeOffset? last = asked != 0 && asked >= DateTimeOffset.MinValue.ToUnixTimeSeconds() && asked <= DateTimeOffset.MaxValue.ToUnixTimeSeconds()
                ? DateTimeOffset.FromUnixTimeSeconds(asked)
                : null;
            return UpdateRules.IsCheckDue(last, clock());
        }

        private void Ask()
        {
            // Noted when the question starts, so one that fails or is stopped counts for the day as well.
            settings.LastAsked.Value = clock().ToUnixTimeSeconds();
            var source = new CancellationTokenSource();
            cancel = source;
            var token = source.Token;
            // On a worker from the first line: making the connection's parts must not hold up a frame.
            asking = Task.Run(() => feed.AskAsync(token), token);
        }

        private void StopAsking()
        {
            cancel?.Cancel();
            cancel?.Dispose();
            cancel = null;
            asking = null;
        }

        private void TakeAnswer()
        {
            if (asking is not { IsCompleted: true } done) return;
            asking = null;
            cancel?.Dispose();
            cancel = null;

            if (done.IsCanceled)
            {
                log("[INFO] updates: the check was stopped because a play started");
                return;
            }
            if (done.IsFaulted)
            {
                Fail("ERR_UPDATE_FAILED", done.Exception.GetBaseException().Message);
                return;
            }
            switch (done.Result)
            {
                case ReleaseAnswer.Failed failed:
                    Fail(failed.Code, failed.Detail);
                    break;
                case ReleaseAnswer.Listed { Newest: null } empty:
                    Fail("ERR_UPDATE_NO_VERSION", $"no release has a version tag ({empty.Ignored} ignored)");
                    break;
                case ReleaseAnswer.Listed { Newest: { } newest } listed:
                    settings.Newest.Value = newest.ToString();
                    log($"[INFO] updates: the newest release is {newest} (ignored without a version tag: {listed.Ignored})");
                    break;
            }
        }

        private void Fail(string code, string detail) => log($"[WARN] {code}: {detail.ReplaceLineEndings(" ")}");

        private SemanticVersion? Announced()
        {
            string newest = settings.Newest.Value, dismissed = settings.Dismissed.Value;
            if (!ReferenceEquals(newest, knownNewest) || !ReferenceEquals(dismissed, knownDismissed))
            {
                knownNewest = newest;
                knownDismissed = dismissed;
                announced = UpdateRules.VersionToAnnounce(running, newest, dismissed);
            }
            return announced;
        }

        private void Show(SemanticVersion version)
        {
            string named = version.ToString();
            shown = named;
            toasts.PostNotice(Notice(version,
                open: () =>
                {
                    closed = named;
                    openPage(UpdateRules.ReleasePage(version));
                },
                dismiss: () => settings.Dismissed.Value = named,
                expired: () => closed = named));
        }
    }
}
