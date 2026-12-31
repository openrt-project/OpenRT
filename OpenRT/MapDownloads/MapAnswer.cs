using System;

namespace OpenRT.MapDownloads
{
    /// <summary>Why the map server gave no answer that can be used. The page tells these apart.</summary>
    public enum MapFault
    {
        /// <summary>The computer has no connection.</summary>
        Offline,

        /// <summary>The computer is connected, but no whole answer came from the server.</summary>
        Unreachable,

        /// <summary>The server is not open (503).</summary>
        Closed,

        /// <summary>The server asks to wait (429).</summary>
        TooManyRequests,

        /// <summary>There is no such map or file (404).</summary>
        NotFound,

        /// <summary>The map is withdrawn or may not be passed on (410).</summary>
        Gone,

        /// <summary>The request was refused.</summary>
        Refused,

        /// <summary>The answer is damaged, too long, or not what was asked for.</summary>
        Unreadable,

        /// <summary>The server answers this only to a signed-in player (401).</summary>
        SignInNeeded,

        /// <summary>The session of the token that was sent is over (401).</summary>
        SessionEnded,

        /// <summary>The name or the password of a sign-in is wrong (401).</summary>
        SignInRefused,

        /// <summary>The account is suspended (403).</summary>
        Suspended,

        /// <summary>The account waits to be deleted (403).</summary>
        Closing,

        /// <summary>Too many wrong passwords were tried (429).</summary>
        TooManyTries,

        /// <summary>The downloads or previews of the day are used up (429).</summary>
        DailyLimit,

        /// <summary>
        /// The server no longer takes the version of the interface that this game names (400). Only a newer game mends it.
        /// </summary>
        GameTooOld
    }

    /// <param name="Fault">What kind of failure it is.</param>
    /// <param name="Code">The <c>ERR_*</c> code for the log; never shown to players.</param>
    /// <param name="Detail">For the log. It can name the host that was asked, never a file's whole address or what was searched.</param>
    /// <param name="RetryAfter">How long the server asks to wait; null when it names no time.</param>
    public sealed record MapFailure(MapFault Fault, string Code, string Detail, TimeSpan? RetryAfter = null);

    /// <summary>What came of one question to the map server.</summary>
    public abstract record MapAnswer<T>
    {
        private MapAnswer()
        {
        }

        public sealed record Ok(T Value) : MapAnswer<T>;

        public sealed record Failed(MapFailure Failure) : MapAnswer<T>;
    }
}
