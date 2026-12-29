using System;

namespace OpenRT.MapDownloads
{
    /// <summary>Why a download that holds its place waits.</summary>
    public enum WaitReason
    {
        /// <summary>The server asked to wait; the wait cannot be cut short.</summary>
        TooManyRequests,

        /// <summary>The connection is missing or broke. <see cref="DownloadQueue.Retry"/> tries at once.</summary>
        Connection,

        /// <summary>The server is not open. <see cref="DownloadQueue.Retry"/> tries at once.</summary>
        Closed
    }

    /// <summary>Why a download failed.</summary>
    public enum DownloadFailure
    {
        /// <summary>The connection broke again and again.</summary>
        Connection,

        /// <summary>The server is closed for now, or refuses to give the files for now.</summary>
        Closed,
        NoSpace,

        /// <summary>The drive or folder would not take the files.</summary>
        Unwritable,

        /// <summary>Another window of the game holds the downloads; this one downloads nothing while it does.</summary>
        UsedByAnotherWindow,
        NotFound,

        /// <summary>The map is withdrawn or may not be passed on.</summary>
        Gone,
        Refused,

        /// <summary>The server's answer about the files cannot be used.</summary>
        Unreadable,

        /// <summary>A file did not have the size or the content it was to have.</summary>
        Damaged,

        /// <summary>A name in the map, of a file or of its set, is not safe on every system.</summary>
        UnsafeName,

        /// <summary>A file of the map has a name this system cannot give a file: Windows takes no <c>? * &lt; &gt; | "</c>.</summary>
        NameUnusableHere,
        TooLarge,

        /// <summary>The map holds its files in packs, which this version of the game does not read.</summary>
        NeedsNewerVersion,

        /// <summary>A map of a game this version cannot put together.</summary>
        UnsupportedGame,

        /// <summary>The files arrived whole but the game cannot read them as a map.</summary>
        NotImportable,

        /// <summary>The downloads of the day are used up; another try works after midnight (UTC).</summary>
        DailyLimit,

        /// <summary>The server no longer takes this version of the game. The next start, which can be a newer one, tries again.</summary>
        GameTooOld
    }

    /// <summary>How a finished download left the library.</summary>
    public enum DownloadOutcome
    {
        /// <summary>The map was added, or replaced an earlier download of it.</summary>
        Installed,

        /// <summary>The library already had it; nothing was written.</summary>
        AlreadyPresent,

        /// <summary>The player's own copy of the map differs; it was left as it is.</summary>
        KeptPlayerCopy
    }

    /// <summary>Where one download stands.</summary>
    public abstract record DownloadState
    {
        private DownloadState()
        {
        }

        /// <summary>Waiting for one of the places to get free.</summary>
        public sealed record Queued : DownloadState;

        public sealed record Downloading : DownloadState;

        /// <summary>Holds its place and goes on by itself, at the latest at <paramref name="Until"/>.</summary>
        public sealed record Waiting(WaitReason Reason, DateTimeOffset Until) : DownloadState;

        /// <summary>The files are here and are being put into the library; this cannot be paused.</summary>
        public sealed record Installing : DownloadState;

        public sealed record Paused : DownloadState;

        public sealed record Done(DownloadOutcome Outcome) : DownloadState;

        public sealed record Failed(DownloadFailure Reason) : DownloadState;
    }

    /// <summary>One download as the page shows it.</summary>
    /// <param name="Number">The number of the map, which names the download in every command.</param>
    /// <param name="ReceivedBytes">The bytes that are here.</param>
    /// <param name="TotalBytes">The bytes of all files.</param>
    public sealed record MapDownload(long Number, long Version, string Title, string Artist, DownloadState State, long ReceivedBytes, long TotalBytes);
}
