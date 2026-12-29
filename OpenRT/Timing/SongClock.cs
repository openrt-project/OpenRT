using System;
using System.Diagnostics;
using OpenRT.Audio;

namespace OpenRT.Timing
{
    /// <summary>
    /// A play's song time: the track's position while the track plays, and wall-clock time at the track's speed once it has
    /// played to its end, so that notes after the music are still reached. Without a track it is wall-clock time from the
    /// start, and so it is in a play that goes on without sound. A track whose file can no longer be read, or whose device goes
    /// away while it plays, stops the clock: the objects after that point are never reached, so such a play never counts as
    /// finished. Call everything from the update thread.
    /// </summary>
    public sealed class SongClock : IClock
    {
        // Once the music is over the clock asks about the device at this interval: a play reads it several times a tick.
        private const double DeviceCheckMs = 250.0;

        private readonly double rateWithoutTrack;
        private readonly Func<double> wallMs;
        private readonly Func<bool>? hasDevice;
        private readonly Func<bool> withoutSound;
        private AudioTrack? track;
        private bool deviceFound;
        private double deviceAskedMs = double.NegativeInfinity;
        private double position;
        private double lastWallMs;
        // The track has nothing left to play.
        private bool ended;
        // The play goes on without sound: the track stands still, wherever that is, until there is an output again.
        private bool silent;
        private bool paused;
        // BASS refused to start the music, as it does while the output is stopped; it still stands where it was sent.
        private bool startOwed;
        // The file could not be read through when it was opened, so the track may end early and look whole.
        private bool incomplete;

        /// <param name="track">The song's music, or null when it has none. The caller keeps and disposes it.</param>
        /// <param name="rateWithoutTrack">The speed of a clock without a track; a track brings its own.</param>
        /// <param name="wallMs">Wall-clock time in milliseconds; a stopwatch when null.</param>
        /// <param name="hasDevice">Whether the track's device is still there; the track's own answer when null.</param>
        /// <param name="withoutSound">
        /// Whether nothing takes sound, asked by <see cref="Seek"/> and <see cref="Resume"/>: the clock then runs on without the
        /// music until one of them finds an output again. Never when null.
        /// </param>
        public SongClock(AudioTrack? track, double rateWithoutTrack, Func<double>? wallMs = null, Func<bool>? hasDevice = null,
            Func<bool>? withoutSound = null)
        {
            this.track = track;
            this.rateWithoutTrack = rateWithoutTrack;
            this.wallMs = wallMs ?? (() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
            this.hasDevice = hasDevice;
            this.withoutSound = withoutSound ?? (() => false);
            lastWallMs = this.wallMs();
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
                return !paused && (OnWall ? track == null || silent || deviceFound : track!.IsPlaying);
            }
        }

        /// <summary>
        /// Whether a track has played to its end (or was sought past it), as of the last reading. The end can come before the
        /// track's length, as in a file that is shorter than it says.
        /// </summary>
        public bool MusicEnded => track != null && (ended || (silent && position >= track.Length));

        /// <summary>
        /// Whether the music does not reach its end because its file could not be read: once nothing more comes, or from the
        /// start when the file could not be read through as it was opened. Music that has played to its end is never lost,
        /// whatever became of the file since, and neither is music that waits for a slow file, whose output has stopped, or
        /// that nobody would hear.
        /// </summary>
        public bool MusicLost => !paused && !silent && (incomplete || (!OnWall && track!.IsLost));

        // Whether the wall clock moves the time on, not the track.
        private bool OnWall => track == null || silent || ended;

        /// <summary>
        /// Hands over the music of a play that began while it could not be opened. It sets in where the play is at the next
        /// <see cref="Seek"/> or <see cref="Resume"/>. The track has the speed of this clock.
        /// </summary>
        public void Attach(AudioTrack music)
        {
            track = music ?? throw new ArgumentNullException(nameof(music));
            incomplete = music.ReadFailed;
            silent = true;
        }

        /// <summary>Moves to <paramref name="timeMs"/> and runs from there, ending any pause.</summary>
        public void Seek(double timeMs)
        {
            position = timeMs;
            lastWallMs = wallMs();
            paused = false;
            silent = withoutSound();
            startOwed = HoldMusicAt(timeMs) && !track!.Play();
        }

        /// <summary>Stops the clock and the music where they are. Pausing a paused clock changes nothing.</summary>
        public void Pause()
        {
            if (paused) return;
            track?.Pause();
            Read();
            paused = true;
        }

        /// <summary>
        /// Lets the clock and the music run on from where <see cref="Pause"/> stopped them. After a stretch without sound the
        /// music is taken to where the clock is.
        /// </summary>
        public void Resume()
        {
            if (!paused) return;
            paused = false;
            lastWallMs = wallMs();
            bool nowSilent = withoutSound();
            if (nowSilent != silent)
            {
                silent = nowSilent;
                if (!ended) startOwed = HoldMusicAt(position);
            }
            // BASS plays a stopped stream again from its start, so music that has ended or failed stays stopped.
            if (!OnWall && (startOwed || !track!.IsStopped)) startOwed = !track!.Play();
        }

        // Holds the music at the time and says whether it is ready to play on from there.
        private bool HoldMusicAt(double timeMs)
        {
            // Within the tolerance of the end the music counts as over and only wall-clock time is left. BASS also refuses a
            // position at or past the end and would play from where it stands. The start is always the track's, however short.
            ended = track != null && timeMs > 0 && timeMs >= track.Length - MusicTiming.EndToleranceMs;
            if (track == null) return false;
            if (OnWall)
            {
                track.Pause();
                return false;
            }
            if (track.HoldAt(timeMs)) return true;
            // Music that did not get there must not play on from anywhere else. Without a failing read it counts as ended, and the
            // play goes on in silence.
            track.Stop();
            ended = !track.ReadFailed;
            return false;
        }

        private double Read()
        {
            if (paused) return position;
            double now = wallMs();
            if (!OnWall)
            {
                // The state is asked first: a position read after a stop is the stream's last one.
                bool playedOut = track!.HasEnded;
                // A stream that is draining or has stopped can report less than it did before.
                position = Math.Max(position, track.CurrentTime);
                // The wall clock takes over from the last position, not from the length, so the time does not jump.
                ended = playedOut && DevicePresent(now);
            }
            else if (silent || DevicePresent(now))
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
                deviceFound = hasDevice?.Invoke() ?? track.HasDevice;
            }
            return deviceFound;
        }
    }
}
