using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using ManagedBass;

namespace OpenRT.Audio
{
    /// <summary>
    /// One sound a chart names: its number in the chart and the way to read its file, whether that is a file on disk or an entry
    /// of an archive. <see cref="Read"/> returns the file's bytes, or null when there is no such file. It is called on a worker
    /// thread, and the calls of one load never overlap, so an archive reader needs no lock of its own.
    /// </summary>
    public sealed record KeySoundSource(int Id, Func<byte[]?> Read);

    /// <summary>
    /// The sounds of one chart, decoded into memory: <see cref="Play"/> starts a note's sound, and <see cref="KeySoundMixer"/>
    /// places the same sounds into a track. The bank holds its sounds until it is disposed, so a retry reuses it. Speed and pitch
    /// mode are fixed when it is loaded. <see cref="Play"/>, <see cref="StopAll"/> and <see cref="IDisposable.Dispose"/> belong
    /// to one thread. Dispose it before the <see cref="AudioManager"/> it was loaded with.
    /// </summary>
    public sealed class KeySoundBank : IDisposable
    {
        /// <summary>How many times one sound can ring at once; a further play takes over the one that has played longest.</summary>
        public const int Voices = 8;

        /// <summary>A sound longer than this is cut off; one at a high sample rate is cut off earlier, to bound its memory.</summary>
        public const double MaxSoundSeconds = 600.0;

        /// <summary>
        /// The audio one bank may hold, in bytes (<see cref="MemoryBytes"/>). A chart with more is refused, because which
        /// sounds to leave out would depend on the order the workers finish in.
        /// </summary>
        public const long MaxBankBytes = 2_000_000_000;

        private const int MaxDefaultWorkers = 4;

        // Original is set only when the BASS sample holds a stretched copy; otherwise the sample itself is the original.
        private sealed record Sound(int Sample, int Channels, int Rate, int Frames, long Bytes, short[]? Original);

        private readonly Dictionary<int, int> indexById = new();
        private Sound[] sounds = Array.Empty<Sound>();
        // A mixer copies sounds on worker threads. Freeing a sample under a copy would let BASS hand the handle to another,
        // possibly longer, sample, whose data would overrun the buffer.
        private readonly object sync = new();
        private volatile float gain = 1f;
        private volatile bool disposed;
        private readonly long byteLimit;
        // What the sounds decoded so far take, counted by the workers of the load.
        private long reservedBytes;

        private readonly AudioManager audio;

        private KeySoundBank(AudioManager audio, double rate, bool preservePitch, long byteLimit)
        {
            this.audio = audio;
            Rate = rate;
            PreservePitch = preservePitch;
            this.byteLimit = byteLimit;
        }

        /// <summary>The speed the sounds play at.</summary>
        public double Rate { get; }

        /// <summary>Whether the sounds keep their pitch at <see cref="Rate"/>, or rise and fall with it.</summary>
        public bool PreservePitch { get; }

        public int LoadedCount => sounds.Length;

        /// <summary>Sounds with no file.</summary>
        public int MissingCount { get; private set; }

        /// <summary>Sounds whose file cannot be read, holds no audio BASS understands, or has a sample rate above 192 kHz.</summary>
        public int DamagedCount { get; private set; }

        /// <summary>Every sound of the load that is not in the bank.</summary>
        public int SkippedCount => MissingCount + DamagedCount;

        /// <summary>The audio the bank holds, in bytes.</summary>
        public long MemoryBytes { get; private set; }

        /// <summary>
        /// The factor the chart's mixed track was scaled by to stay within full scale; 1 until a mix scales it. <see cref="Play"/>
        /// applies it, so note sounds keep their balance with the track.
        /// </summary>
        public float Gain
        {
            get => gain;
            internal set => gain = value;
        }

        /// <summary>
        /// Loads <paramref name="sources"/> off the calling thread, on at most <paramref name="workers"/> threads. A missing or
        /// damaged file is skipped and counted. Sources that repeat an id are ignored after the first. Returns null when
        /// <paramref name="audio"/> has no device or is just opening one. A cancelled or failed load frees what it had loaded.
        /// </summary>
        /// <param name="rate">The speed, clamped like <see cref="AudioTrack.SetRate"/>.</param>
        /// <param name="preservePitch">With a rate other than 1, stretches every sound once here instead of shifting its pitch.</param>
        /// <param name="progress">Told after each sound, in order, from a worker thread.</param>
        /// <param name="workers">Decoding threads; chosen from the processor count when 0.</param>
        /// <exception cref="OperationCanceledException">
        /// Through the task, when <paramref name="cancellationToken"/> is cancelled. A cancel that comes after the last sound
        /// may still return a bank, which the caller must dispose.
        /// </exception>
        /// <exception cref="InvalidDataException">Through the task, when the sounds take more than <see cref="MaxBankBytes"/>.</exception>
        public static Task<KeySoundBank?> LoadAsync(
            AudioManager audio,
            IReadOnlyList<KeySoundSource> sources,
            double rate = 1.0,
            bool preservePitch = true,
            IProgress<(int Done, int Total)>? progress = null,
            CancellationToken cancellationToken = default,
            int workers = 0) =>
            LoadWithinAsync(MaxBankBytes, audio, sources, rate, preservePitch, progress, cancellationToken, workers);

        /// <summary><see cref="LoadAsync"/> with a limit other than <see cref="MaxBankBytes"/>.</summary>
        internal static Task<KeySoundBank?> LoadWithinAsync(
            long byteLimit,
            AudioManager audio,
            IReadOnlyList<KeySoundSource> sources,
            double rate = 1.0,
            bool preservePitch = true,
            IProgress<(int Done, int Total)>? progress = null,
            CancellationToken cancellationToken = default,
            int workers = 0)
        {
            double clamped = Math.Clamp(rate, 0.25, 4.0);
            return Task.Run(
                () => audio.CanLoad
                    ? Load(audio, sources, new KeySoundBank(audio, clamped, preservePitch, byteLimit), progress, workers, cancellationToken)
                    : null,
                cancellationToken);
        }

        internal static int DefaultWorkers => Math.Clamp(Environment.ProcessorCount - 2, 1, MaxDefaultWorkers);

        private static KeySoundBank Load(
            AudioManager audio,
            IReadOnlyList<KeySoundSource> sources,
            KeySoundBank bank,
            IProgress<(int Done, int Total)>? progress,
            int workers,
            CancellationToken cancellationToken)
        {
            var seen = new HashSet<int>();
            var wanted = new List<KeySoundSource>(sources.Count);
            foreach (var source in sources)
            {
                if (seen.Add(source.Id)) wanted.Add(source);
            }

            // A slot per source keeps the bank's order, and with it the order a mix adds sounds in, the same on every load.
            var loaded = new Sound?[wanted.Count];
            var readLock = new object();
            var progressLock = new object();
            int done = 0, missing = 0, damaged = 0;

            try
            {
                var options = new ParallelOptions
                {
                    MaxDegreeOfParallelism = workers > 0 ? workers : DefaultWorkers,
                    CancellationToken = cancellationToken
                };
                Parallel.For(0, wanted.Count, options, i =>
                {
                    byte[]? file = null;
                    bool unreadable = false;
                    // The errors are caught inside the lock. The compiler keeps the lock's own flag and the outcome of a filter
                    // with "or" in one local, and a filter runs before the lock is released: a filter outside that says no
                    // would leave the lock held for good. See https://github.com/dotnet/roslyn/issues/86658.
                    lock (readLock)
                    {
                        try
                        {
                            if (!cancellationToken.IsCancellationRequested) file = wanted[i].Read();
                        }
                        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                        {
                            // Counted as missing below.
                        }
                        // ArgumentException is what .NET file calls throw for a name no file can have, such as one with a null in it.
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or ArgumentException)
                        {
                            unreadable = true;
                        }
                    }
                    cancellationToken.ThrowIfCancellationRequested();

                    if (file != null) loaded[i] = bank.Create(audio, file, cancellationToken);
                    if (loaded[i] == null)
                    {
                        if (file == null && !unreadable) Interlocked.Increment(ref missing);
                        else Interlocked.Increment(ref damaged);
                    }

                    lock (progressLock) progress?.Report((++done, wanted.Count));
                });
                cancellationToken.ThrowIfCancellationRequested();
            }
            catch (Exception ex)
            {
                // Parallel.For returns only after every worker has stopped, so nothing is added after this.
                foreach (var sound in loaded)
                {
                    if (sound != null) Bass.SampleFree(sound.Sample);
                }
                // A cancelled load ends as cancelled, whatever else went wrong at the same moment.
                cancellationToken.ThrowIfCancellationRequested();
                // The refusal of a chart that is too large reaches the caller as itself.
                if (ex is AggregateException { InnerException: InvalidDataException refused }) ExceptionDispatchInfo.Throw(refused);
                throw;
            }

            var kept = new List<Sound>(wanted.Count);
            for (int i = 0; i < wanted.Count; i++)
            {
                if (loaded[i] is not { } sound) continue;
                bank.indexById[wanted[i].Id] = kept.Count;
                bank.MemoryBytes += sound.Bytes;
                kept.Add(sound);
            }

            bank.sounds = kept.ToArray();
            bank.MissingCount = missing;
            bank.DamagedCount = damaged;
            if (bank.SkippedCount > 0)
                Console.WriteLine($"[WARN] ERR_AUDIO_KEYSOUND_SKIPPED: {missing} missing and {damaged} damaged of {wanted.Count} sounds.");
            return bank;
        }

        private Sound? Create(AudioManager audio, byte[] file, CancellationToken cancellationToken)
        {
            // Before the first stream, so that every stream and the sample are on the manager's device.
            audio.UseDevice();
            if (PcmAudio.TryDecode(file, MaxSoundSeconds, cancellationToken) is not { } original) return null;

            // Counted before the stretched copy is made, so that a chart over the limit is refused before it is allocated.
            bool stretch = PreservePitch && Rate != 1.0;
            long held = original.Samples.LongLength * sizeof(short);
            if (stretch) held += (long)PcmAudio.StretchedFrames(original.Frames, Rate) * original.Channels * sizeof(short);
            if (Interlocked.Add(ref reservedBytes, held) > byteLimit)
                throw new InvalidDataException($"ERR_AUDIO_KEYSOUND_LIMIT_EXCEEDED: the sounds take more than {byteLimit} bytes.");

            Pcm played = original;
            short[]? kept = null;
            double frequency = original.Rate;
            if (Rate != 1.0)
            {
                if (PreservePitch)
                {
                    if (PcmAudio.TryStretch(original, Rate, cancellationToken) is not { } stretched) return null;
                    played = stretched;
                    kept = original.Samples;
                }
                else
                {
                    // The sample states the faster or slower rate itself, so a play needs no attribute change.
                    frequency = original.Rate * Rate;
                }
            }

            int bytes = played.Samples.Length * sizeof(short);
            int sample = Bass.CreateSample(bytes, (int)Math.Round(frequency), played.Channels, Voices, BassFlags.SampleOverrideLongestPlaying);
            if (sample == 0 || !Bass.SampleSetData(sample, played.Samples))
            {
                Console.WriteLine($"[WARN] ERR_AUDIO_KEYSOUND_CREATE_FAILED: {bytes} bytes: {Bass.LastError}");
                if (sample != 0) Bass.SampleFree(sample);
                return null;
            }

            return new Sound(sample, original.Channels, original.Rate, original.Frames, held, kept);
        }

        /// <summary>
        /// Starts sound <paramref name="id"/> at <paramref name="volume"/> (0 to 1) times <see cref="Gain"/>, without allocating.
        /// To keep the balance with the mixed track, pass the level the music plays at. Returns the BASS channel, or 0 when
        /// nothing plays: the id is not in the bank, the level is zero, the bank is disposed, or BASS cannot start the sound.
        /// </summary>
        public int Play(int id, float volume = 1f)
        {
            if (disposed || audio.OutputBusy || !indexById.TryGetValue(id, out int index)) return 0;
            float level = Math.Clamp(volume, 0f, 1f) * gain;
            // A silent play would still take a voice from an audible one. NaN is not above zero either.
            if (!(level > 0f)) return 0;

            int channel = Bass.SampleGetChannel(sounds[index].Sample, false);
            if (channel == 0) return 0;
            Bass.ChannelSetAttribute(channel, ChannelAttribute.Volume, level);
            // Fails while the output is stopped or paused.
            return Bass.ChannelPlay(channel, false) ? channel : 0;
        }

        /// <summary>Whether sound <paramref name="id"/> is loaded.</summary>
        public bool Contains(int id) => !disposed && indexById.ContainsKey(id);

        /// <summary>
        /// Starts sound <paramref name="id"/> as <see cref="Play"/> does, going round until <see cref="Stop"/>. A sound played
        /// this way must not be played once as well, since a voice keeps going round until it is stopped.
        /// </summary>
        public int PlayLoop(int id, float volume = 1f)
        {
            int channel = Play(id, volume);
            if (channel != 0) Bass.ChannelFlags(channel, BassFlags.Loop, BassFlags.Loop);
            return channel;
        }

        /// <summary>Silences one sound, by the channel <see cref="Play"/> or <see cref="PlayLoop"/> returned.</summary>
        public void Stop(int channel)
        {
            if (!disposed && channel != 0) audio.WhenOutputIsFree(() => Bass.ChannelStop(channel));
        }

        /// <summary>Silences every ringing sound, for a pause or a retry.</summary>
        public void StopAll()
        {
            if (disposed) return;
            var ringing = sounds;
            audio.WhenOutputIsFree(() =>
            {
                foreach (var sound in ringing) Bass.SampleStop(sound.Sample);
            });
        }

        internal bool TryGetIndex(int id, out int index) => indexById.TryGetValue(id, out index);

        /// <summary>The unstretched form of every sound, by index; safe on a worker thread.</summary>
        /// <exception cref="ObjectDisposedException">The bank was disposed.</exception>
        internal (int Frames, int Channels, int Rate)[] Formats()
        {
            lock (sync)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                return Array.ConvertAll(sounds, sound => (sound.Frames, sound.Channels, sound.Rate));
            }
        }

        /// <summary>The BASS sample that sound <paramref name="id"/> plays from; 0 when there is none.</summary>
        internal int SampleHandle(int id) => !disposed && indexById.TryGetValue(id, out int index) ? sounds[index].Sample : 0;

        /// <summary>Copies the unstretched samples of the sound at <paramref name="index"/>; safe on a worker thread.</summary>
        /// <exception cref="ObjectDisposedException">The bank was disposed.</exception>
        internal void CopyOriginal(int index, short[] destination)
        {
            lock (sync)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                var sound = sounds[index];
                if (sound.Original != null)
                    sound.Original.CopyTo(destination, 0);
                else if (!Bass.SampleGetData(sound.Sample, destination))
                    throw new InvalidOperationException($"ERR_AUDIO_KEYSOUND_READ_FAILED: {Bass.LastError}");
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            audio.WhenOutputIsFree(Free);
        }

        private void Free()
        {
            lock (sync)
            {
                // Freeing a sample also stops and frees its channels.
                foreach (var sound in sounds) Bass.SampleFree(sound.Sample);
                // The ids stay: a mix on a worker thread may be looking them up.
                sounds = Array.Empty<Sound>();
                MemoryBytes = 0;
            }
        }
    }
}
