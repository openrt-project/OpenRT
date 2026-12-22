using System;

namespace OpenRT.Audio
{
    /// <summary>
    /// Decides when a playthrough of a song counts as a listen: after half of the song or four minutes of listening, whichever
    /// comes first, as Last.fm counts a scrobble (https://www.last.fm/api/scrobbling). Only time the music sounded is added, so
    /// seeking ahead counts for nothing. Not thread-safe.
    /// </summary>
    public sealed class ListenCounter
    {
        /// <summary>The listening that counts for a song of any length.</summary>
        public const double LongSongListenMs = 4 * 60 * 1000;

        private double heardSongMs;
        private double heardMs;
        private double songLengthMs;
        private bool waiting;

        /// <summary>A playthrough starts: the song began, or started over.</summary>
        /// <param name="lengthMs">The song's length; 0 or less when unknown, which leaves only the four minutes.</param>
        public void Start(double lengthMs)
        {
            songLengthMs = double.IsFinite(lengthMs) && lengthMs > 0.0 ? lengthMs : 0.0;
            heardSongMs = 0.0;
            heardMs = 0.0;
            waiting = true;
        }

        /// <summary>Adds time the song was heard. True once per playthrough, at the moment it counts.</summary>
        /// <param name="elapsedMs">Real time during which the music sounded since the last call.</param>
        /// <param name="rate">The playback speed, which sets how much of the song that time covered.</param>
        public bool Listen(double elapsedMs, double rate = 1.0)
        {
            if (!waiting || !double.IsFinite(elapsedMs) || elapsedMs <= 0.0) return false;

            heardMs += elapsedMs;
            heardSongMs += elapsedMs * (double.IsFinite(rate) && rate > 0.0 ? rate : 1.0);
            bool halfHeard = songLengthMs > 0.0 && heardSongMs >= songLengthMs / 2.0;
            if (!halfHeard && heardMs < LongSongListenMs) return false;

            waiting = false;
            return true;
        }
    }
}
