using System;

namespace OpenRT.Audio
{
    /// <summary>
    /// How the reads of a song's file went. BASS takes an unbuffered read that answers -1 for the end of the file and never
    /// asks again, and one that answers 0 for "nothing yet" and asks again
    /// (https://www.un4seen.com/doc/bass/FILEREADPROC.html), at its next update. So a failing read of a song that plays is
    /// first answered with 0, and a fault that passes, as on a network drive, is read past.
    /// </summary>
    internal sealed class FileReads
    {
        // How long failing reads may hold up the song before it counts as lost.
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

        // BASS's own time between two updates (https://www.un4seen.com/doc/bass/BASS_CONFIG_UPDATEPERIOD.html).
        private static readonly TimeSpan BetweenTries = TimeSpan.FromMilliseconds(100);

        private volatile bool failed;
        private volatile bool opened;
        private TimeSpan spent;

        /// <summary>Whether the file could not be read, so that the stream over it does not hold the whole song.</summary>
        public bool Failed => failed;

        /// <summary>
        /// The stream is made. Until then BASS reads the file on the caller's thread and does not ask again, so one failing
        /// read leaves a song that ends early.
        /// </summary>
        public void Opened() => opened = true;

        /// <summary>A read gave what it was asked for.</summary>
        public void Succeeded() => spent = TimeSpan.Zero;

        /// <summary>
        /// A read failed after <paramref name="took"/>; returns what BASS is told. The time is added up instead of read from a
        /// clock, so that a pause between two reads does not count.
        /// </summary>
        public int NotRead(TimeSpan took)
        {
            spent += took + BetweenTries;
            if (!failed && opened && spent < Patience) return 0;
            failed = true;
            return -1;
        }
    }
}
