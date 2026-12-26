using System;
using System.Threading;

namespace OpenRT.Audio
{
    /// <summary>
    /// The music of song select: songs start at the chart's preview point and fade in, the song being left fades out, a song
    /// that runs out starts over, and the player's pause holds until play is pressed or another song starts. The game keeps the
    /// current track; this keeps what is done to it. Call everything from the update thread; <see cref="Paused"/>,
    /// <see cref="PositionMs"/> and <see cref="LengthMs"/> may be read from any thread.
    /// </summary>
    public sealed class SongSelectMusic
    {
        // A tick longer than this (the game was stalled) does not count as played time, so a freeze is not heard as 5 seconds of music.
        private const long MaxCountedTickMs = 250;

        private readonly TrackFader fader = new();
        private long playedMs;
        private long lastTickMs;
        private int paused;
        private double positionMs;
        private double lengthMs;
        // BASS refused to start the track, as it does while the output is stopped: it is asked again at each update.
        private bool startOwed;

        /// <summary>Whether the player paused the music. It holds until <see cref="Resume"/> or <see cref="Begin"/>.</summary>
        public bool Paused => Volatile.Read(ref paused) != 0;

        /// <summary>The current track's position at the last <see cref="Update"/>, in milliseconds; 0 without a track.</summary>
        public double PositionMs => Volatile.Read(ref positionMs);

        /// <summary>The current track's length at the last <see cref="Update"/>, in milliseconds; 0 without a track.</summary>
        public double LengthMs => Volatile.Read(ref lengthMs);

        /// <summary>How much of the current song has played since it began, in milliseconds (time spent paused is not counted).</summary>
        public long PlayedMs => playedMs;

        /// <summary>How many tracks are fading out.</summary>
        public int FadingOutCount => fader.FadingOutCount;

        /// <summary>
        /// Starts <paramref name="track"/> at silence and fades it in; also the restart of a song that is already the current
        /// one. Ends any pause.
        /// </summary>
        /// <param name="previewTimeMs">The chart's preview time, or 0 or less when it has none.</param>
        /// <param name="startMs">
        /// Where to start; null starts at the preview point (<see cref="MusicTiming.PreviewPoint"/>). A position outside the
        /// song starts at its beginning.
        /// </param>
        public void Begin(AudioTrack track, double previewTimeMs, long nowMs, double? startMs = null)
        {
            double start = startMs is double asked
                ? (asked > 0.0 && double.IsFinite(asked) && (track.Length <= 0.0 || asked < track.Length) ? asked : 0.0)
                : MusicTiming.PreviewPoint(previewTimeMs, track.Length);
            fader.FadeIn(track, nowMs);
            track.CurrentTime = start;
            startOwed = !track.Play();
            Volatile.Write(ref paused, 0);
            playedMs = 0;
            lastTickMs = nowMs;
            Volatile.Write(ref positionMs, start);
            Volatile.Write(ref lengthMs, Math.Max(0.0, track.Length));
        }

        /// <summary>
        /// Takes over a track that is already playing or paused and carries on from where it is, at full level: no seek and no
        /// fade, so a change of owner is not heard.
        /// </summary>
        public void Continue(AudioTrack track, bool isPaused, long nowMs)
        {
            fader.Forget(track);
            startOwed = false;
            track.Fade = 1f;
            Volatile.Write(ref paused, isPaused ? 1 : 0);
            playedMs = 0;
            lastTickMs = nowMs;
            Volatile.Write(ref positionMs, track.CurrentTime);
            Volatile.Write(ref lengthMs, Math.Max(0.0, track.Length));
        }

        /// <summary>
        /// Lets go of the track the music is leaving: it fades out and is then disposed. A track that is paused or has already
        /// stopped is silent, so it is disposed at once.
        /// </summary>
        public void HandOver(AudioTrack old, long nowMs)
        {
            if (Paused || !old.IsPlaying)
            {
                fader.Forget(old);
                TrackFader.Retire(old);
            }
            else
            {
                fader.FadeOut(old, nowMs);
            }
            ForgetTrackState();
        }

        /// <summary>
        /// Drops <paramref name="track"/> from the fades because the caller stops and disposes it directly (a play starts, or
        /// its audio file is about to be unpacked again). Clears the pause and the readings, which belonged to it.
        /// </summary>
        public void Release(AudioTrack track)
        {
            fader.Forget(track);
            ForgetTrackState();
        }

        private void ForgetTrackState()
        {
            startOwed = false;
            Volatile.Write(ref paused, 0);
            playedMs = 0;
            Volatile.Write(ref positionMs, 0.0);
            Volatile.Write(ref lengthMs, 0.0);
        }

        /// <summary>Pauses <paramref name="track"/> and holds the pause until <see cref="Resume"/> or the next <see cref="Begin"/>.</summary>
        public void Pause(AudioTrack track)
        {
            track.Pause();
            Volatile.Write(ref paused, 1);
        }

        /// <summary>Continues <paramref name="track"/> from where <see cref="Pause"/> stopped it.</summary>
        public void Resume(AudioTrack track)
        {
            startOwed = !track.Play();
            Volatile.Write(ref paused, 0);
        }

        /// <summary>
        /// Advances the fades, counts the played time and publishes the position. With <paramref name="loop"/>, a track that ran
        /// out starts over at its preview point (<see cref="MusicTiming.ShouldLoop"/>).
        /// </summary>
        /// <param name="current">The track song select is playing, or null.</param>
        /// <param name="previewTimeMs">The current chart's preview time, or 0 or less when it has none.</param>
        /// <param name="loop">Whether song select is the screen on top; during a play the music belongs to the play.</param>
        public void Update(AudioTrack? current, double previewTimeMs, bool loop, long nowMs)
        {
            fader.Update(nowMs);
            if (current == null)
            {
                lastTickMs = nowMs;
                return;
            }

            if (startOwed && !Paused) startOwed = !current.Play();
            bool playing = current.IsPlaying;
            long tick = nowMs - lastTickMs;
            lastTickMs = nowMs;
            if (playing && tick > 0) playedMs += Math.Min(tick, MaxCountedTickMs);

            double length = current.Length;
            double position = current.CurrentTime;
            Volatile.Write(ref positionMs, position);
            Volatile.Write(ref lengthMs, Math.Max(0.0, length));

            if (loop && MusicTiming.ShouldLoop(Paused, playing, length, position)) Begin(current, previewTimeMs, nowMs);
        }

        /// <summary>Stops and disposes every track still fading out.</summary>
        public void Dispose() => fader.DisposeAll();
    }
}
