using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace OpenRT.Audio
{
    /// <summary>A sound of a <see cref="KeySoundBank"/> placed at a chart time, at a volume from 0 to 1.</summary>
    public readonly record struct KeySoundEvent(double TimeMs, int SoundId, float Volume = 1f);

    /// <summary>A chart's sounds mixed into one track.</summary>
    /// <param name="Wave">A 44.1 kHz stereo 16-bit WAV file; <see cref="AudioManager.LoadTrack(byte[])"/> plays it.</param>
    /// <param name="Gain">The factor the sounds were scaled by to stay within full scale; 1 when they already did.</param>
    /// <param name="MixedCount">The events that have a sound in the bank.</param>
    /// <param name="SkippedCount">
    /// The events left out: no such sound, or a time that is not a number or is <see cref="KeySoundMixer.MaxLengthMs"/> or later.
    /// </param>
    /// <param name="FramesAdded">The sample frames written into the track, counting each event's own.</param>
    /// <param name="SoundsConverted">The distinct sounds brought to the track's format, each once.</param>
    public sealed record KeySoundMix(byte[] Wave, double LengthMs, float Gain, int MixedCount, int SkippedCount, long FramesAdded, int SoundsConverted);

    /// <summary>
    /// Mixes the background sounds of a chart, and optionally its note sounds, into one track in memory without an audio device.
    /// The work is the same for the same input whatever the number of workers, down to the last bit of the result.
    /// </summary>
    public static class KeySoundMixer
    {
        public const int SampleRate = 44100;

        /// <summary>
        /// A track ends here at the latest, and an event that starts here or later is left out. Mixing a track of this length
        /// takes up to 1.6 GB beside the sounds it is working on, and the track itself 318 MB.
        /// </summary>
        public const double MaxLengthMs = 30 * 60 * 1000.0;

        private const int EventsPerCancelCheck = 4096;

        /// <summary>One list of events, grouped by the sound they play.</summary>
        private sealed class Placements
        {
            /// <summary>The events of sound i are those from First[i] up to First[i + 1].</summary>
            public required int[] First { get; init; }
            public required long[] Start { get; init; }
            public required float[] Volume { get; init; }
            public int Count => Start.Length;
        }

        /// <summary>
        /// Mixes on worker threads. The track runs from chart time 0 to the end of the last sound of either list, or to
        /// <paramref name="lengthMs"/> when given, and holds at least one sample. Whatever lies before time 0 is cut off.
        /// The level is chosen from both lists together, so a chart sounds equally loud whether or not its note sounds are
        /// in the track, and it is handed to <paramref name="bank"/> as <see cref="KeySoundBank.Gain"/>. The lists must not
        /// change while the task runs.
        /// </summary>
        /// <param name="notes">The sounds the chart's notes play.</param>
        /// <param name="includeNotes">Puts <paramref name="notes"/> into the track, as autoplay and replays need.</param>
        /// <param name="workers">Mixing threads; chosen from the processor count when 0.</param>
        /// <exception cref="OperationCanceledException">Through the task, when <paramref name="cancellationToken"/> is cancelled.</exception>
        /// <exception cref="ObjectDisposedException">Through the task, when the bank is disposed while it is mixed.</exception>
        public static Task<KeySoundMix> MixAsync(
            KeySoundBank bank,
            IReadOnlyList<KeySoundEvent> background,
            IReadOnlyList<KeySoundEvent>? notes = null,
            bool includeNotes = false,
            double? lengthMs = null,
            CancellationToken cancellationToken = default,
            int workers = 0) =>
            Task.Run(() => Mix(bank, background, notes ?? Array.Empty<KeySoundEvent>(), includeNotes, lengthMs,
                workers > 0 ? workers : KeySoundBank.DefaultWorkers, cancellationToken), cancellationToken);

        private static KeySoundMix Mix(
            KeySoundBank bank,
            IReadOnlyList<KeySoundEvent> background,
            IReadOnlyList<KeySoundEvent> notes,
            bool includeNotes,
            double? lengthMs,
            int workers,
            CancellationToken cancellationToken)
        {
            var formats = bank.Formats();
            var options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = cancellationToken };

            var outputFrames = new int[formats.Length];
            for (int i = 0; i < outputFrames.Length; i++)
            {
                var (frames, _, rate) = formats[i];
                outputFrames[i] = (int)(((long)frames * SampleRate + rate - 1) / rate);
            }

            long end = 0;
            var backgroundPlaced = Place(bank, background, outputFrames, ref end, cancellationToken);
            var notesPlaced = Place(bank, notes, outputFrames, ref end, cancellationToken);

            long maxFrames = ToFrame(MaxLengthMs);
            long requested = lengthMs is { } wanted && !double.IsNaN(wanted) ? ToFrame(wanted) : end;
            int length = (int)Math.Clamp(requested, 1, maxFrames);

            var track = new float[length * 2];
            // Note sounds that stay out of the track still count towards its level, so they are summed beside it.
            float[]? aside = !includeNotes && notesPlaced.Count > 0 ? new float[length * 2] : null;

            var used = new List<int>();
            for (int i = 0; i < outputFrames.Length; i++)
            {
                if (backgroundPlaced.First[i + 1] > backgroundPlaced.First[i] || notesPlaced.First[i + 1] > notesPlaced.First[i])
                    used.Add(i);
            }

            var source = new short[workers][];
            var stereo = new float[workers][];
            long framesAdded = 0;
            for (int batch = 0; batch < used.Count; batch += workers)
            {
                int size = Math.Min(workers, used.Count - batch);
                try
                {
                    Parallel.For(0, size, options, slot =>
                    {
                        int sound = used[batch + slot];
                        var (frames, channels, rate) = formats[sound];
                        if (source[slot] == null || source[slot].Length < frames * channels) source[slot] = new short[frames * channels];
                        bank.CopyOriginal(sound, source[slot]);
                        if (stereo[slot] == null || stereo[slot].Length < outputFrames[sound] * 2) stereo[slot] = new float[outputFrames[sound] * 2];
                        ToStereo(source[slot].AsSpan(0, frames * channels), channels, rate, stereo[slot].AsSpan(0, outputFrames[sound] * 2));
                    });
                }
                catch (AggregateException ex) when (ex.InnerException is ObjectDisposedException disposed)
                {
                    ExceptionDispatchInfo.Throw(disposed);
                }

                // Each worker owns a stretch of the track, so no two write the same sample and the order of the sums is fixed.
                Parallel.For(0, workers, options, part =>
                {
                    long from = (long)length * part / workers;
                    long to = (long)length * (part + 1) / workers;
                    long added = 0;
                    for (int slot = 0; slot < size; slot++)
                    {
                        int sound = used[batch + slot];
                        var samples = stereo[slot].AsSpan(0, outputFrames[sound] * 2);
                        added += AddSound(track, samples, backgroundPlaced, sound, from, to, cancellationToken);
                        long noteFrames = AddSound(aside ?? track, samples, notesPlaced, sound, from, to, cancellationToken);
                        if (aside == null) added += noteFrames;
                    }
                    Interlocked.Add(ref framesAdded, added);
                });
            }

            cancellationToken.ThrowIfCancellationRequested();
            float peak = Peak(track, aside);
            float gain = peak > 1f ? 1f / peak : 1f;

            byte[] wave = PcmAudio.NewWave(length, 2, SampleRate);
            Parallel.For(0, workers, options, part =>
            {
                var data = PcmAudio.WaveData(wave);
                int to = (int)((long)track.Length * (part + 1) / workers);
                for (int i = (int)((long)track.Length * part / workers); i < to; i++)
                    data[i] = PcmAudio.ToShort(track[i] * gain);
            });

            bank.Gain = gain;
            int mixed = backgroundPlaced.Count + notesPlaced.Count;
            return new KeySoundMix(wave, length * 1000.0 / SampleRate, gain, mixed, background.Count + notes.Count - mixed, framesAdded, used.Count);
        }

        // Times far outside any track are pinned before the conversion, which would otherwise overflow.
        private static long ToFrame(double timeMs) => (long)Math.Round(Math.Clamp(timeMs, -1e12, 1e12) * SampleRate / 1000.0);

        private static Placements Place(
            KeySoundBank bank,
            IReadOnlyList<KeySoundEvent> events,
            int[] outputFrames,
            ref long end,
            CancellationToken cancellationToken)
        {
            var sounds = new int[events.Count];
            var starts = new long[events.Count];
            var volumes = new float[events.Count];
            var first = new int[outputFrames.Length + 1];
            int kept = 0;
            for (int i = 0; i < events.Count; i++)
            {
                if (i % EventsPerCancelCheck == 0) cancellationToken.ThrowIfCancellationRequested();
                var item = events[i];
                // The comparison is negated so that it also leaves out a time that is not a number.
                if (!(item.TimeMs < MaxLengthMs) || !bank.TryGetIndex(item.SoundId, out int sound)) continue;

                sounds[kept] = sound;
                starts[kept] = ToFrame(item.TimeMs);
                volumes[kept] = item.Volume > 0f ? Math.Min(item.Volume, 1f) : 0f;
                end = Math.Max(end, starts[kept] + outputFrames[sound]);
                first[sound + 1]++;
                kept++;
            }

            for (int i = 1; i < first.Length; i++) first[i] += first[i - 1];

            var start = new long[kept];
            var volume = new float[kept];
            var next = (int[])first.Clone();
            for (int i = 0; i < kept; i++)
            {
                int slot = next[sounds[i]]++;
                start[slot] = starts[i];
                volume[slot] = volumes[i];
            }

            return new Placements { First = first, Start = start, Volume = volume };
        }

        /// <summary>
        /// Brings a sound to 44.1 kHz stereo float. Other rates are resampled with a four-point cubic curve, which passes through
        /// every source sample; a mono sound plays on both sides.
        /// </summary>
        private static void ToStereo(ReadOnlySpan<short> source, int channels, int rate, Span<float> output)
        {
            const float scale = 1f / 32768f;
            int frames = source.Length / channels;
            int right = channels - 1;
            if (rate == SampleRate)
            {
                for (int i = 0; i < frames; i++)
                {
                    output[i * 2] = source[i * channels] * scale;
                    output[i * 2 + 1] = source[i * channels + right] * scale;
                }
                return;
            }

            double step = (double)rate / SampleRate;
            for (int i = 0; i < output.Length / 2; i++)
            {
                double position = i * step;
                int at = (int)position;
                float t = (float)(position - at);
                for (int side = 0; side < 2; side++)
                {
                    int channel = side == 0 ? 0 : right;
                    float a = At(source, at - 1, channels, channel);
                    float b = At(source, at, channels, channel);
                    float c = At(source, at + 1, channels, channel);
                    float d = At(source, at + 2, channels, channel);
                    float value = b + 0.5f * t * (c - a + t * (2f * a - 5f * b + 4f * c - d + t * (3f * (b - c) + d - a)));
                    output[i * 2 + side] = value * scale;
                }
            }

            static float At(ReadOnlySpan<short> source, int frame, int channels, int channel)
            {
                int index = frame * channels + channel;
                return frame >= 0 && index < source.Length ? source[index] : 0f;
            }
        }

        /// <summary>Adds the events of one sound that fall between two frames of the track; returns the frames written.</summary>
        private static long AddSound(
            float[] track,
            ReadOnlySpan<float> samples,
            Placements placements,
            int sound,
            long from,
            long to,
            CancellationToken cancellationToken)
        {
            long added = 0;
            long frames = samples.Length / 2;
            for (int i = placements.First[sound]; i < placements.First[sound + 1]; i++)
            {
                // On every event: one long sound placed thousands of times is a lot of work between two checks.
                cancellationToken.ThrowIfCancellationRequested();
                long start = placements.Start[i];
                long low = Math.Max(from, start);
                long high = Math.Min(to, start + frames);
                if (low >= high) continue;

                AddScaled(
                    track.AsSpan((int)(low * 2), (int)((high - low) * 2)),
                    samples.Slice((int)((low - start) * 2), (int)((high - low) * 2)),
                    placements.Volume[i]);
                added += high - low;
            }
            return added;
        }

        private static void AddScaled(Span<float> target, ReadOnlySpan<float> source, float volume)
        {
            int i = 0;
            if (Vector.IsHardwareAccelerated)
            {
                var factor = new Vector<float>(volume);
                for (; i <= source.Length - Vector<float>.Count; i += Vector<float>.Count)
                    (new Vector<float>(target[i..]) + new Vector<float>(source[i..]) * factor).CopyTo(target[i..]);
            }
            for (; i < source.Length; i++) target[i] += source[i] * volume;
        }

        /// <summary>The largest magnitude of the track, with <paramref name="aside"/> added to it when given.</summary>
        private static float Peak(float[] track, float[]? aside)
        {
            int i = 0;
            float peak = 0f;
            if (Vector.IsHardwareAccelerated)
            {
                var highest = Vector<float>.Zero;
                for (; i <= track.Length - Vector<float>.Count; i += Vector<float>.Count)
                {
                    var values = new Vector<float>(track, i);
                    if (aside != null) values += new Vector<float>(aside, i);
                    highest = Vector.Max(highest, Vector.Abs(values));
                }
                for (int lane = 0; lane < Vector<float>.Count; lane++) peak = Math.Max(peak, highest[lane]);
            }
            for (; i < track.Length; i++) peak = Math.Max(peak, Math.Abs(track[i] + (aside?[i] ?? 0f)));
            return peak;
        }
    }
}
