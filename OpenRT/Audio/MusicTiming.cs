using System;
using System.Globalization;

namespace OpenRT.Audio
{
    /// <summary>What the previous button does; see <see cref="MusicTiming.PreviousButton"/>.</summary>
    public enum PreviousAction
    {
        /// <summary>Nothing: the song it would act on is about to change.</summary>
        Ignore,

        /// <summary>Start the playing song over from its preview point.</summary>
        Restart,

        /// <summary>Go back to the song played before this one.</summary>
        GoBack
    }

    /// <summary>
    /// The timing rules of the music at song select: where a song starts, when it starts over, what the previous button does and
    /// how a time reads. Pure, so they hold without an audio device.
    /// </summary>
    public static class MusicTiming
    {
        /// <summary>Where a song without a usable preview time starts, as a fraction of its length.</summary>
        public const double DefaultPreviewFraction = 0.4;

        /// <summary>The previous button starts the song over when more than this has played since it started.</summary>
        public const long RestartAfterPlayedMs = 5000;

        /// <summary>A track that stopped this close to its end (or past it) has finished rather than been stopped midway.</summary>
        public const double EndToleranceMs = 250.0;

        /// <summary>
        /// The position song select starts a song at: the chart's own preview time when it lies inside the song, otherwise
        /// <see cref="DefaultPreviewFraction"/> of the way in. Milliseconds; 0 when the length is unknown.
        /// </summary>
        public static double PreviewPoint(double previewTimeMs, double lengthMs)
        {
            if (double.IsNaN(lengthMs) || lengthMs <= 0.0) return 0.0;
            if (previewTimeMs > 0.0 && previewTimeMs < lengthMs) return previewTimeMs;
            return lengthMs * DefaultPreviewFraction;
        }

        /// <summary>
        /// Whether song select starts the song over: it was not paused by the player, nothing is playing, and the position is at
        /// the end, so the track ran out. A track that stopped elsewhere (the audio device went away) is left alone, since
        /// starting it again would only repeat the failure every tick.
        /// </summary>
        public static bool ShouldLoop(bool pausedByPlayer, bool isPlaying, double lengthMs, double positionMs) =>
            !pausedByPlayer && !isPlaying && lengthMs > 0.0 && positionMs >= lengthMs - EndToleranceMs;

        /// <summary>Whether the previous button starts the playing song over (true) or goes back to the song before it (false).</summary>
        public static bool PreviousRestartsSong(long playedMs) => playedMs > RestartAfterPlayedMs;

        /// <summary>
        /// What the previous button does. While a newly selected song is still loading, the played time and the history belong to
        /// the song being left, so the press is ignored; after that, a song with more than <see cref="RestartAfterPlayedMs"/>
        /// played starts over, and any other press goes back.
        /// </summary>
        public static PreviousAction PreviousButton(bool selectionLoading, bool hasTrack, long playedMs)
        {
            if (selectionLoading) return PreviousAction.Ignore;
            return hasTrack && PreviousRestartsSong(playedMs) ? PreviousAction.Restart : PreviousAction.GoBack;
        }

        /// <summary>
        /// Whole non-negative seconds for <paramref name="ms"/>, rounded down and clamped to <see cref="long.MaxValue"/>;
        /// negative or non-finite values return 0.
        /// </summary>
        internal static long WholeSeconds(double ms)
        {
            if (!double.IsFinite(ms) || ms <= 0.0) return 0L;
            double seconds = ms / 1000.0;
            // (double)long.MaxValue rounds up to 2^63, so anything below it converts without overflowing long.
            return seconds >= long.MaxValue ? long.MaxValue : (long)seconds;
        }

        /// <summary>
        /// The number of characters <see cref="FormatTime"/> gives <paramref name="ms"/>, counted without building the string, for
        /// layouts that size a slot for a time label every frame.
        /// </summary>
        public static int TimeLabelLength(double ms)
        {
            long seconds = WholeSeconds(ms);
            long hours = seconds / 3600;
            if (hours > 0) return DigitCount(hours) + 6;
            return DigitCount(seconds / 60) + 3;
        }

        private static int DigitCount(long value)
        {
            int digits = 1;
            while (value >= 10)
            {
                value /= 10;
                digits++;
            }
            return digits;
        }

        /// <summary>A time as "0:13", "12:05" or, from an hour on, "1:02:03"; whole seconds, rounded down. Negative or non-finite times read as 0:00.</summary>
        public static string FormatTime(double ms)
        {
            long seconds = WholeSeconds(ms);
            long hours = seconds / 3600;
            long minutes = seconds / 60 % 60;
            long rest = seconds % 60;
            return hours > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{hours}:{minutes:00}:{rest:00}")
                : string.Create(CultureInfo.InvariantCulture, $"{minutes}:{rest:00}");
        }
    }
}
