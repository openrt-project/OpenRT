using System;
using System.Linq;
using System.Threading;
using OpenRT.MapDownloads;

namespace OpenRT.Accounts
{
    /// <summary>
    /// The secret that stands for a signed-in player. It has no text of its own, so that no line of a log and no report holds it
    /// by accident.
    /// </summary>
    internal sealed class SessionToken
    {
        // Far longer than any token; what an answer or a keyring holds beyond it is something else.
        private const int MaxChars = 512;

        private SessionToken(string value) => Value = value;

        /// <summary>For the <c>Authorization</c> header and for the keyring, and nothing else.</summary>
        public string Value { get; }

        /// <summary>The token of <paramref name="text"/>; null when it holds what no header may carry (RFC 6750, b64token).</summary>
        public static SessionToken? From(string? text) =>
            text is { Length: > 0 and <= MaxChars } && text.All(c => char.IsAsciiLetterOrDigit(c) || "-._~+/=".Contains(c))
                ? new SessionToken(text)
                : null;

        public override string ToString() => "(session token)";
    }

    /// <summary>Why the server no longer takes the token of a session.</summary>
    internal enum SessionEnd
    {
        Ended,
        Suspended,
        Closing
    }

    /// <summary>
    /// The session with one server: the token that goes with each question to it, and how many downloads its account has left
    /// today. Safe to use from any thread.
    /// </summary>
    internal sealed class ServerSession
    {
        private readonly object gate = new();
        private volatile SessionToken? token;
        private long signIns;
        private volatile bool endPending;
        private (SessionToken Token, SessionEnd Why) ended;
        private readonly Func<DateTimeOffset> clock;
        private DownloadTally tally;

        /// <param name="clock">The time now; the system's when null.</param>
        public ServerSession(Func<DateTimeOffset>? clock = null)
        {
            this.clock = clock ?? (() => DateTimeOffset.UtcNow);
            tally = new DownloadTally(this.clock);
        }

        /// <summary>Null while nobody is signed in.</summary>
        public SessionToken? Token => token;

        /// <summary>Rises with each token taken up, so that what waited for a sign-in notices one.</summary>
        public long SignIns => Interlocked.Read(ref signIns);

        /// <summary>
        /// The downloads of the day: the server's last word and the downloads it has granted here since. Null while they are not
        /// known.
        /// </summary>
        public DailyDownloads? Downloads
        {
            get
            {
                lock (gate) return token != null ? tally.Today : null;
            }
        }

        /// <summary>
        /// Whether the server is to be asked for <see cref="Downloads"/>: after a sign-in, once their day is over, and when only
        /// the server can know them any more, but never within a minute after a question without an answer.
        /// </summary>
        public bool DownloadsDue
        {
            get
            {
                lock (gate) return token != null && tally.IsDue;
            }
        }

        /// <inheritdoc cref="DownloadTally.UsedUpUntil"/>
        public DateTimeOffset? DownloadsUsedUpUntil
        {
            get
            {
                lock (gate) return token != null ? tally.UsedUpUntil : null;
            }
        }

        public void Begin(SessionToken next)
        {
            lock (gate)
            {
                token = next;
                // What was known was another session's.
                tally = new DownloadTally(clock);
                endPending = false;
                Interlocked.Increment(ref signIns);
            }
        }

        /// <summary>Forgets the token and returns it; null when there was none.</summary>
        public SessionToken? Clear()
        {
            lock (gate)
            {
                var held = token;
                token = null;
                endPending = false;
                return held;
            }
        }

        /// <summary>
        /// The server does not take <paramref name="sent"/> any more. A late answer about an earlier token changes nothing.
        /// </summary>
        public void End(SessionToken sent, SessionEnd why)
        {
            lock (gate)
            {
                if (!ReferenceEquals(token, sent)) return;
                token = null;
                ended = (sent, why);
                endPending = true;
            }
        }

        /// <summary>Forgets the token when the answer to a question that carried it says that it is of no use.</summary>
        public void Heed(SessionToken? sent, MapFailure failure)
        {
            if (sent == null) return;
            switch (failure.Fault)
            {
                case MapFault.SessionEnded:
                    End(sent, SessionEnd.Ended);
                    break;
                case MapFault.Suspended:
                    End(sent, SessionEnd.Suspended);
                    break;
                case MapFault.Closing:
                    End(sent, SessionEnd.Closing);
                    break;
            }
        }

        /// <summary>Notes that the server is being asked for the downloads of the day.</summary>
        public void DownloadsAsked()
        {
            lock (gate) tally.Asked();
        }

        /// <summary>Takes what the server says of the day; see <see cref="DownloadTally.Told"/>.</summary>
        public void DownloadsTold(SessionToken sent, DailyDownloads? told, DateTimeOffset? serverTime) =>
            Count(sent, tally => tally.Told(told, serverTime));

        /// <inheritdoc cref="DownloadTally.Unanswered"/>
        public void DownloadsUnanswered(SessionToken sent) => Count(sent, tally => tally.Unanswered());

        /// <inheritdoc cref="DownloadTally.FilesAsked"/>
        public void FilesAsked(SessionToken? sent) => Count(sent, tally => tally.FilesAsked());

        /// <summary>Takes how a question for the files of a map ended, once for each <see cref="FilesAsked"/>.</summary>
        public void FilesAnswered(SessionToken? sent, FilesAnswer answer, TimeSpan? wait = null) =>
            Count(sent, tally => tally.FilesAnswered(answer, wait));

        // A late answer to an earlier token is about another account's day.
        private void Count(SessionToken? sent, Action<DownloadTally> change)
        {
            lock (gate)
            {
                if (sent != null && ReferenceEquals(token, sent)) change(tally);
            }
        }

        /// <summary>The token the server ended and why, once; null when it has ended none since the last look.</summary>
        public (SessionToken Token, SessionEnd Why)? TakeEnd()
        {
            // Asked at every step of the game, so nothing is locked while nothing has happened.
            if (!endPending) return null;
            lock (gate)
            {
                if (!endPending) return null;
                endPending = false;
                return ended;
            }
        }
    }
}
