using System;
using System.Threading;

namespace OpenRT.UI.Kit
{
    /// <summary>What can keep a drawn screen from being still. Looping effects that never end are not sources.</summary>
    [Flags]
    public enum BusySource
    {
        None = 0,

        /// <summary>The accent colour waits out its cooldown or blends to a new target.</summary>
        AccentBlend = 1 << 0,

        /// <summary>Art is queued, decoding or waiting for its upload, or a row shows its placeholder because the art is not unpacked yet.</summary>
        ArtLoad = 1 << 1,

        /// <summary>A placeholder fades off art that has just arrived.</summary>
        ArtFade = 1 << 2,

        /// <summary>The song list eases towards its target position.</summary>
        ScrollEase = 1 << 3,

        /// <summary>A released drag keeps a list moving.</summary>
        Glide = 1 << 4,

        /// <summary>A toast slides in or moves to make room.</summary>
        Toast = 1 << 5,

        /// <summary>Lines of text are queued or drawn by workers and not yet uploaded.</summary>
        TextRaster = 1 << 6,

        /// <summary>A search is due, running, or finished and not yet applied to the list.</summary>
        Search = 1 << 7,

        /// <summary>Local scores for the selected chart are being read on a background worker.</summary>
        Scores = 1 << 8
    }

    /// <summary>
    /// Collects the <see cref="BusySource"/>s reported while one frame is drawn. A source reports on every frame in which it is still
    /// in progress; a frame that nothing reported on is still. Thread-safe and allocation-free.
    /// </summary>
    public sealed class BusyTracker
    {
        private int reported;

        /// <summary>Notes that <paramref name="source"/> is in progress in the frame being drawn.</summary>
        public void Report(BusySource source) => Interlocked.Or(ref reported, (int)source);

        /// <summary>Ends the frame: returns what was reported since the last call and starts the next frame with nothing reported.</summary>
        public BusySource TakeFrame() => (BusySource)Interlocked.Exchange(ref reported, 0);

        /// <summary>The names of <paramref name="sources"/> for a log line, such as "AccentBlend, ArtLoad"; "none" for no source.</summary>
        public static string Describe(BusySource sources) => sources == BusySource.None ? "none" : sources.ToString();
    }

    /// <summary>
    /// The one place animations, fades, eases and pending loads say that they are still going. A visual snapshot run installs a
    /// tracker and takes a shot once a screen stays unreported for a few frames; in play no tracker is installed, so a report is a
    /// single read of a field and nothing more.
    /// </summary>
    public static class UiBusy
    {
        private static BusyTracker? tracker;

        /// <summary>Whether a tracker is installed. Check it before computing a report that costs more than a field read.</summary>
        public static bool IsTracking => Volatile.Read(ref tracker) != null;

        /// <summary>Notes that <paramref name="source"/> is in progress in the frame being drawn; does nothing without a tracker.</summary>
        public static void Report(BusySource source) => Volatile.Read(ref tracker)?.Report(source);

        /// <summary>Installs the tracker that collects reports, or removes it when null.</summary>
        public static void Track(BusyTracker? collector) => Volatile.Write(ref tracker, collector);
    }
}
