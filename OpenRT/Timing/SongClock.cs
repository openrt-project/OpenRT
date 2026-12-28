using System;
using System.Diagnostics;
using OpenRT.Audio;

namespace OpenRT.Timing
{
    /// <summary>
    /// A play's song time: the track's position while the track plays, and wall-clock time at the track's speed once it has
    /// played to its end, so that notes after the music are still reached. Without a track it is wall-clock time from the
    /// start. A track that stops short of its end, or whose device is gone, stops the clock: the objects after that point are
    /// never reached, so such a play never counts as finished. Call everything from the update thread.
    /// </summary>
    public sealed class SongClock : IClock
    {
        // The rule by which song select tells a song that ran out from one that stopped midway. A track that has played out
        // reports a position a little short of its length: a few milliseconds, more at high speed.
        private const double EndToleranceMs = MusicTiming.EndToleranceMs;

        // Once the music is over the clock asks about the device at this interval: a play reads it several times a tick.
        private const double DeviceCheckMs = 250.0;

        private readonly AudioTrack? track;
        private readonly double rateWithoutTrack;
        private readonly Func<double> wallMs;
        private readonly Func<bool> hasDevice;
        private bool deviceFound;
        private double deviceAskedMs = double.NegativeInfinity;
        private double position;
        private double lastWallMs;
        private bool onWall;
        private bool paused;
        // The music has yet to start: it was not asked to, or BASS refused, as it does while the output is stopped. It then still
        // stands where it was sent.
        private bool startOwed = true;
        // The file could not be read through when it was opened, so the track ends early and looks whole.
        private readonly bool incomplete;

        /// <param name="track">The song's music, or null when it has none. The caller keeps and disposes it.</param>
        /// <param name="rateWithoutTrack">The speed of a clock without a track; a track brings its own.</param>
        /// <param name="wallMs">Wall-clock time in milliseconds; a stopwatch when null.</param>
        /// <param name="hasDevice">Whether the track's device is still there; the track's own answer when null.</param>
        public SongClock(AudioTrack? track, double rateWithoutTrack, Func<double>? wallMs = null, Func<bool>? hasDevice = null)
        {
            this.track = track;
            this.rateWithoutTrack = rateWithoutTrack;
            this.wallMs = wallMs ?? (() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
            this.hasDevice = hasDevice ?? (() => track?.HasDevice != false);
            lastWallMs = this.wallMs();
            onWall = track == null;
            incomplete = track?.ReadFailed == true;
        }

        public double Rate => track?.Rate ?? rateWithoutTrack;

        /// <summary>The song time in milliseconds. It goes back only by <see cref="Seek"/>.</summary>
        public double CurrentTime => Read();

        /// <summary>False while paused, and while a track that has not played to its end stands still.</summary>
        public bool IsRunning
        {
            get
            {
                Read();
                return !paused && (onWall ? track == null || deviceFound : track!.IsPlaying);
            }
        }

        /// <summary>Whether a track has played to its end (or was sought past it), as of the last reading.</summary>
        public bool MusicEnded => track != null && onWall;

        /// <summary>
        /// Whether the music does not reach its end because its file could not be read or is damaged: once it has stopped short,
        /// or from the start when the file could not be read through as it was opened. Whole music that has played to its end is
        /// never lost, whatever became of the file since, and neither is music that waits for a slow file.
        /// </summary>
        public bool MusicLost
        {
            get
            {
                // Asked before the reading, which then knows whether the stop was the end of the music.
                bool over = track?.IsOver == true;
                Read();
                if (paused) return false;
                if (incomplete) return true;
                if (!over || onWall) return false;
                // Without a failing read a stream stops short by itself only at a damaged place, or because its device is gone.
                return track!.ReadFailed || (!startOwed && DevicePresent(lastWallMs));
            }
        }

        /// <summary>Moves to <paramref name="timeMs"/> and runs from there, ending any pause.</summary>
        public void Seek(double timeMs)
        {
            position = timeMs;
            lastWallMs = wallMs();
            paused = false;
            startOwed = false;
            // Within the tolerance of the end the music counts as over and only wall-clock time is left. BASS also refuses a
            // position at or past the end and would play from where it stands. The start is always the track's, however short.
            onWall = track == null || (timeMs > 0 && timeMs >= track.Length - EndToleranceMs);
            if (track == null) return;
            if (onWall)
            {
                track.Pause();
                return;
            }
            bool there = track.HoldAt(timeMs);
            startOwed = there && !track.Play();
            // Music that did not get there must not play on from anywhere else.
            if (!there) track.Stop();
        }

        /// <summary>Stops the clock and the music where they are. Pausing a paused clock changes nothing.</summary>
        public void Pause()
        {
            if (paused) return;
            track?.Pause();
            Read();
            paused = true;
        }

        /// <summary>Lets the clock and the music run on from where <see cref="Pause"/> stopped them.</summary>
        public void Resume()
        {
            if (!paused) return;
            paused = false;
            lastWallMs = wallMs();
            // BASS plays a stopped stream again from its start, so music that has ended or failed stays stopped.
            if (!onWall && track != null && (startOwed || !track.IsStopped)) startOwed = !track.Play();
        }

        private double Read()
        {
            if (paused) return position;
            double now = wallMs();
            if (!onWall)
            {
                // The state is asked first: a position read after a stop is the stream's last one.
                bool over = track!.IsOver;
                // A stream that is draining or has stopped can report less than it did before.
                position = Math.Max(position, track.CurrentTime);
                // The wall clock takes over from the last position, not from the length, so the time does not jump.
                onWall = over && position >= track.Length - EndToleranceMs && DevicePresent(now);
            }
            else if (DevicePresent(now))
            {
                position += (now - lastWallMs) * Rate;
            }
            lastWallMs = now;
            return position;
        }

        /// <summary>Whether the track's device was there when it was last asked, asking again once the answer is old.</summary>
        private bool DevicePresent(double now)
        {
            if (track == null) return true;
            if (now - deviceAskedMs >= DeviceCheckMs)
            {
                deviceAskedMs = now;
                deviceFound = hasDevice();
            }
            return deviceFound;
        }
    }
}
