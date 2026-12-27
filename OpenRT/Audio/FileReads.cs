namespace OpenRT.Audio
{
    /// <summary>
    /// How the reads of a song's file went. BASS takes an unbuffered read that answers -1 for the end of the file and never
    /// asks again, and one that answers 0 for "nothing yet" and asks again about ten times a second
    /// (https://www.un4seen.com/doc/bass/FILEREADPROC.html). So a failing read of a song that plays is first answered with 0,
    /// and a fault that passes, as on a network drive, is read past.
    /// </summary>
    internal sealed class FileReads
    {
        // About a second.
        private const int Tries = 10;

        private volatile bool failed;
        private volatile bool opened;
        private int failures;

        /// <summary>Whether the file could not be read, so that the stream over it does not hold the whole song.</summary>
        public bool Failed => failed;

        /// <summary>
        /// The stream is made. Until then BASS reads the file on the caller's thread and does not ask again, so one failing
        /// read leaves a song that ends early.
        /// </summary>
        public void Opened() => opened = true;

        /// <summary>A read gave what it was asked for.</summary>
        public void Succeeded() => failures = 0;

        /// <summary>A read failed; returns what BASS is told.</summary>
        public int NotRead()
        {
            if (!failed && opened && ++failures < Tries) return 0;
            failed = true;
            return -1;
        }
    }
}
