using System;

namespace OpenRT.Audio
{
    /// <summary>
    /// How the reads of a song's file went. BASS takes an unbuffered read that answers -1 for the end of the file, and one that
    /// answers 0 for "nothing yet" and asks again (https://www.un4seen.com/doc/bass/FILEREADPROC.html), at its next update. So
    /// a failing read of a song that plays is first answered with 0, and a fault that passes, as on a network drive, is read
    /// past. A decoder on its way to another place in the song has no such patience: one failing read leaves it somewhere else
    /// or at an end it never comes back from.
    /// </summary>
    internal sealed class FileReads
    {
        // How long failing reads may hold up the song before it counts as lost.
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

        // BASS's own time between two updates (https://www.un4seen.com/doc/bass/BASS_CONFIG_UPDATEPERIOD.html).
        private static readonly TimeSpan BetweenTries = TimeSpan.FromMilliseconds(100);

        private volatile bool failed;
        private volatile bool givenUp;
        private volatile bool opened;
        private volatile int seekingOn;
        private TimeSpan spent;

        /// <summary>
        /// Whether the file could not be read, so that the stream over it may miss a part of the song. A failure while the song
        /// was opened counts even where BASS read the place again, because nothing tells whether it did.
        /// </summary>
        public bool Failed => failed;

        /// <summary>
        /// The stream is made. Until then BASS reads the file on the caller's thread, and one failing read can leave a song that
        /// ends early and looks whole.
        /// </summary>
        public void Opened() => opened = true;

        /// <summary>
        /// The song is being sent to another place, until <see cref="EndSeek"/>. BASS reads the file for that on the caller's
        /// thread; its own threads may still be reading for the sound of the old place.
        /// </summary>
        public void BeginSeek() => seekingOn = Environment.CurrentManagedThreadId;

        public void EndSeek() => seekingOn = 0;

        private bool Seeking => seekingOn == Environment.CurrentManagedThreadId;

        /// <summary>
        /// Whether the file failed for good after the song was opened, so that it is not asked again: BASS goes on asking for
        /// some songs, and a drive that comes back would play on a song that counts as lost. A song whose file failed only while
        /// it was opened still plays what it has.
        /// </summary>
        public bool GivenUp => givenUp;

        /// <summary>A read gave what it was asked for.</summary>
        public void Succeeded() => spent = TimeSpan.Zero;

        /// <summary>
        /// A read failed after <paramref name="took"/>; returns what BASS is told. The time is added up instead of read from a
        /// clock, so that a pause between two reads does not count.
        /// </summary>
        public int NotRead(TimeSpan took)
        {
            spent += took + BetweenTries;
            if (!Seeking && !givenUp && opened && spent < Patience) return 0;
            givenUp = opened;
            failed = true;
            return -1;
        }
    }
}
