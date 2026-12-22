using System;
using System.Collections.Generic;

namespace OpenRT.Audio
{
    /// <summary>
    /// The level envelopes of the music changing songs at song select. All times are whole milliseconds since the fade began, so
    /// a level is the same for the same time on every machine. A level multiplies the volume the sliders give
    /// (<see cref="AudioTrack.Fade"/>).
    /// </summary>
    public static class MusicFade
    {
        /// <summary>How long the song being left takes to fade out.</summary>
        public const int OutMs = 150;

        /// <summary>How long the new song stays silent after it begins, while the song being left fades out, before its fade-in starts.</summary>
        public const int InDelayMs = 30;

        /// <summary>How long the new song takes to fade in once its delay has passed.</summary>
        public const int InMs = 220;

        /// <summary>The time from the new song beginning to it being at full level.</summary>
        public const int InTotalMs = InDelayMs + InMs;

        /// <summary>The level of a song <paramref name="elapsedMs"/> into its fade-out: 1 at the start, 0 from <see cref="OutMs"/> on.</summary>
        public static float Out(long elapsedMs)
        {
            if (elapsedMs <= 0) return 1f;
            if (elapsedMs >= OutMs) return 0f;
            return (OutMs - elapsedMs) / (float)OutMs;
        }

        /// <summary>The level of a song <paramref name="elapsedMs"/> after it began: 0 for the delay, then rising to 1 over <see cref="InMs"/>.</summary>
        public static float In(long elapsedMs)
        {
            if (elapsedMs <= InDelayMs) return 0f;
            if (elapsedMs >= InTotalMs) return 1f;
            return (elapsedMs - InDelayMs) / (float)InMs;
        }
    }

    /// <summary>
    /// Runs the fades of the tracks it is given: a track fading in rises to full level, a track fading out sinks to silence and
    /// is then stopped and disposed. Levels go to <see cref="AudioTrack.Fade"/> only, so the volume sliders keep working while a
    /// fade runs. Call <see cref="Update"/> every tick with the same clock. Not thread-safe; use it from one thread.
    /// </summary>
    public sealed class TrackFader
    {
        private readonly record struct Fading(AudioTrack Track, long StartMs, float StartLevel);

        private readonly List<Fading> fadingIn = new();
        private readonly List<Fading> fadingOut = new();

        /// <summary>How many tracks are fading out and still waiting to be disposed.</summary>
        public int FadingOutCount => fadingOut.Count;

        /// <summary>Whether <paramref name="track"/> is fading in.</summary>
        public bool IsFadingIn(AudioTrack track) => fadingIn.Exists(f => ReferenceEquals(f.Track, track));

        /// <summary>Silences <paramref name="track"/> at once and raises it to full level on the fade-in envelope.</summary>
        public void FadeIn(AudioTrack track, long nowMs)
        {
            Forget(track);
            track.Fade = MusicFade.In(0);
            fadingIn.Add(new Fading(track, nowMs, 0f));
        }

        /// <summary>
        /// Lowers <paramref name="track"/> from the level it has now to silence, then stops and disposes it. A track that was
        /// still fading in leaves from the level it reached, so the level never jumps.
        /// </summary>
        public void FadeOut(AudioTrack track, long nowMs)
        {
            float level = track.Fade;
            Forget(track);
            fadingOut.Add(new Fading(track, nowMs, level));
        }

        /// <summary>
        /// Drops <paramref name="track"/> from every fade without changing its level, for a track the caller stops and disposes
        /// itself.
        /// </summary>
        public void Forget(AudioTrack track)
        {
            fadingIn.RemoveAll(f => ReferenceEquals(f.Track, track));
            fadingOut.RemoveAll(f => ReferenceEquals(f.Track, track));
        }

        /// <summary>Sets every fading track's level for <paramref name="nowMs"/>, and disposes the tracks whose fade-out is over.</summary>
        public void Update(long nowMs)
        {
            for (int i = fadingIn.Count - 1; i >= 0; i--)
            {
                var fade = fadingIn[i];
                long elapsed = nowMs - fade.StartMs;
                fade.Track.Fade = MusicFade.In(elapsed);
                if (elapsed >= MusicFade.InTotalMs) fadingIn.RemoveAt(i);
            }

            for (int i = fadingOut.Count - 1; i >= 0; i--)
            {
                var fade = fadingOut[i];
                long elapsed = nowMs - fade.StartMs;
                if (elapsed >= MusicFade.OutMs)
                {
                    fadingOut.RemoveAt(i);
                    Retire(fade.Track);
                    continue;
                }
                fade.Track.Fade = fade.StartLevel * MusicFade.Out(elapsed);
            }
        }

        /// <summary>Stops and disposes every track still fading out, as when the game closes.</summary>
        public void DisposeAll()
        {
            foreach (var fade in fadingOut) Retire(fade.Track);
            fadingOut.Clear();
            fadingIn.Clear();
        }

        /// <summary>Stops and disposes <paramref name="track"/> now, with no fade.</summary>
        public static void Retire(AudioTrack track)
        {
            track.Stop();
            track.Dispose();
        }
    }
}
