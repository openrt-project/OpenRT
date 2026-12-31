using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Mods;

namespace OpenRT.Gameplay
{
    /// <summary>The sounds one chart needs for one way of playing it. Make it with <see cref="Of"/>.</summary>
    /// <param name="NoLongNotes">The chart is played with its holds turned into taps, which moves their end sounds.</param>
    /// <param name="Rate">The speed of the note sounds.</param>
    /// <param name="NotesInMusic">The music holds the note sounds too, each at its note, as autoplay and replays need.</param>
    public readonly record struct ChartSoundRequest(
        BeatmapSet Set, BeatmapDifficulty Chart, bool NoLongNotes, double Rate, bool PreservePitch, bool NotesInMusic)
    {
        /// <summary>A request that compares equal to every other one that needs the same sounds.</summary>
        public static ChartSoundRequest Of(
            BeatmapSet set, BeatmapDifficulty chart, bool noLongNotes = false, double rate = 1.0, bool preservePitch = true, bool notesInMusic = false) =>
            // At 1.0x the two ways of changing speed give the same sounds.
            new(set, chart, noLongNotes, rate, preservePitch || rate == 1.0, notesInMusic);

        /// <summary>The hit sounds of a RhythmTyper chart, which has its music already; null for a chart made of its sounds.</summary>
        public HitSoundPlan? HitSounds { get; init; }

        /// <summary>The request for a chart's hit sounds, which play as they are at every speed, as in Rhythm Typer.</summary>
        public static ChartSoundRequest OfHitSounds(BeatmapSet set, BeatmapDifficulty chart, HitSoundPlan hitSounds) =>
            Of(set, chart) with { HitSounds = hitSounds };
    }

    /// <summary>
    /// Holds the sounds of one chart and loads them on workers: the decoded note sounds, and the background sounds mixed into a
    /// track that is the chart's music, or the hit sounds of a RhythmTyper chart. <see cref="Want"/> names the chart; the
    /// sounds of the chart before are freed and its loading stops. Asking again for the same sounds keeps what is there, so a
    /// retry starts at once. Call everything from the update thread; nothing here waits for a worker except
    /// <see cref="Dispose"/>, and <see cref="Want"/> for the copy of one sound.
    /// </summary>
    public sealed class ChartSoundLoader : INoteSoundOutput, IHitSoundOutput, IDisposable
    {
        private readonly record struct BankKey(BeatmapDifficulty Chart, double Rate, bool PreservePitch, HitSoundPlan? HitSounds);

        private readonly record struct MusicKey(BeatmapDifficulty Chart, bool NoLongNotes, bool NotesInMusic);

        private sealed class Job<TKey, TResult>
        {
            public required TKey Key { get; init; }
            public required Task<TResult> Work { get; init; }
            public required CancellationTokenSource Cancel { get; init; }
        }

        private static readonly TimeSpan DisposeTimeout = TimeSpan.FromSeconds(5);

        // The share of the computer's memory one chart's sounds may take, and the limit where that memory is not known:
        // what a computer with 8 GB gets.
        private const int MemoryShare = 8;
        private const long UnknownMemoryBankBytes = 1_000_000_000;

        private readonly AudioManager audio;
        private readonly long? bankByteLimit;
        private ChartSoundRequest? wanted;

        private KeySoundBank? bank;
        private BankKey bankKey;
        private BankKey? failedBank;
        private Job<BankKey, KeySoundBank?>? bankJob;

        private KeySoundMix? music;
        private MusicKey musicKey;
        private MusicKey? failedMusic;
        private Job<MusicKey, KeySoundMix>? musicJob;

        public ChartSoundLoader(AudioManager audio)
        {
            this.audio = audio ?? throw new ArgumentNullException(nameof(audio));
        }

        /// <summary>A loader whose charts may take <paramref name="bankByteLimit"/> bytes of sounds each.</summary>
        internal ChartSoundLoader(AudioManager audio, long bankByteLimit)
            : this(audio)
        {
            this.bankByteLimit = bankByteLimit;
        }

        /// <summary>Told of each bank on the worker that loaded it, before the loader takes it; for tests.</summary>
        internal Action<KeySoundBank>? BankLoaded { get; set; }

        /// <summary>
        /// What one chart's sounds may take on a computer with <paramref name="memoryBytes"/> of memory, 0 when that is not
        /// known. A song's mix and the buffers it is made with come on top, so the sounds alone get only a share.
        /// </summary>
        internal static long BankByteLimit(long memoryBytes) =>
            memoryBytes > 0 ? Math.Min(KeySoundBank.MaxBankBytes, memoryBytes / MemoryShare) : UnknownMemoryBankBytes;

        private static BankKey BankKeyOf(in ChartSoundRequest request) =>
            new(request.Chart, request.Rate, request.PreservePitch, request.HitSounds);

        private static MusicKey MusicKeyOf(in ChartSoundRequest request) => new(request.Chart, request.NoLongNotes, request.NotesInMusic);

        /// <summary>The loaded note sounds of the wanted chart, or null.</summary>
        public KeySoundBank? Bank => wanted is { } request && bank != null && bankKey == BankKeyOf(request) ? bank : null;

        /// <summary>
        /// The wanted chart's music as a file in memory (<see cref="AudioManager.LoadTrack(byte[])"/>), or null while it is made
        /// or when it cannot be.
        /// </summary>
        public byte[]? Music => wanted is { } request && music != null && musicKey == MusicKeyOf(request) ? music.Wave : null;

        /// <summary>Counts the music made so far, so that a caller knows its track plays an older one.</summary>
        public int MusicVersion { get; private set; }

        /// <summary>
        /// Whether there is nothing left to wait for: the wanted sounds are loaded, or what is missing cannot be had, in which
        /// case the chart plays without it. False when nothing is wanted.
        /// </summary>
        public bool IsReady
        {
            get
            {
                if (wanted is not { } request) return false;
                if (failedBank == BankKeyOf(request)) return true;
                return Bank != null && (request.HitSounds != null || Music != null || failedMusic == MusicKeyOf(request));
            }
        }

        /// <summary>
        /// Names the sounds needed now, or none. Whatever is held or being loaded for something else is freed or stopped.
        /// </summary>
        public void Want(ChartSoundRequest? request)
        {
            // Naming none always frees: after a Leave, nothing is wanted while the sounds of the chart before are still held.
            if (request != null && request == wanted) return;
            wanted = request;
            if (request is not { } next)
            {
                Cancel(ref bankJob);
                Cancel(ref musicJob);
                FreeBank();
                music = null;
                failedBank = null;
                failedMusic = null;
                return;
            }

            BankKey nextBank = BankKeyOf(next);
            MusicKey nextMusic = MusicKeyOf(next);
            if (bankJob != null && bankJob.Key != nextBank) Cancel(ref bankJob);
            // A mix reads the bank it was started with, so it ends before that bank is freed.
            if (musicJob != null && (musicJob.Key != nextMusic || bankKey != nextBank)) Cancel(ref musicJob);
            if (bank != null && bankKey != nextBank) FreeBank();
            if (music != null && musicKey != nextMusic) music = null;
            // A failed load is tried again when the player comes back to the chart.
            if (failedBank != nextBank) failedBank = null;
            if (failedMusic != nextMusic) failedMusic = null;
        }

        /// <summary>
        /// Stops loading for any chart but <paramref name="next"/>, which the player has moved on to. What is already loaded
        /// stays until <see cref="Want"/> names something else.
        /// </summary>
        public void Leave(BeatmapDifficulty next)
        {
            if (wanted is not { } request || ReferenceEquals(request.Chart, next)) return;
            Cancel(ref bankJob);
            Cancel(ref musicJob);
            wanted = null;
        }

        /// <summary>
        /// Lets <see cref="Update"/> try again what could not be had. Sounds that are loaded or still being loaded stay, and so
        /// do those of a chart that lacks only some, which many charts do.
        /// </summary>
        public void RetryFailed()
        {
            failedBank = null;
            failedMusic = null;
            if (bank is { LoadedCount: 0 }) FreeBank();
        }

        /// <summary>Takes in what the workers finished and starts what is still to do.</summary>
        public void Update()
        {
            if (bankJob is { Work.IsCompleted: true } loaded)
            {
                bankJob = null;
                KeySoundBank? result = loaded.Work.IsCompletedSuccessfully ? loaded.Work.Result : null;
                loaded.Cancel.Dispose();
                if (result == null)
                {
                    failedBank = loaded.Key;
                }
                else
                {
                    FreeBank();
                    bank = result;
                    bankKey = loaded.Key;
                    // A bank loaded again, for another speed, plays at the level its chart's music was mixed to.
                    if (music != null && ReferenceEquals(musicKey.Chart, bankKey.Chart)) bank.Gain = music.Gain;
                }
            }

            if (musicJob is { Work.IsCompleted: true } mixed)
            {
                musicJob = null;
                mixed.Cancel.Dispose();
                if (mixed.Work.IsCompletedSuccessfully)
                {
                    music = mixed.Work.Result;
                    musicKey = mixed.Key;
                    MusicVersion++;
                }
                else
                {
                    failedMusic = mixed.Key;
                    if (mixed.Work.Exception is { } failure)
                        Console.WriteLine($"[WARN] ERR_AUDIO_KEYSOUND_MIX_FAILED: {Describe(failure, wanted?.Set)}");
                }
            }

            if (wanted is not { } request) return;
            BankKey wantedBank = BankKeyOf(request);
            if (Bank == null && bankJob == null && failedBank != wantedBank) bankJob = StartBank(request, wantedBank);
            MusicKey wantedMusic = MusicKeyOf(request);
            if (request.HitSounds == null && Bank is { } ready && Music == null && musicJob == null && failedMusic != wantedMusic)
            {
                // A track of no sound at all has no length to play through, so such a chart is played without one.
                if (ready.LoadedCount == 0) failedMusic = wantedMusic;
                else musicJob = StartMusic(request, wantedMusic, ready);
            }
        }

        /// <summary>Plays a note's sound of the wanted chart at once, at the level the music plays at; nothing while it loads.</summary>
        public void Play(int soundId, float volume) =>
            // A sound is mixed into the music at full volume at most, so it plays at no more beside it.
            Bank?.Play(soundId, Math.Min(volume, 1f) * audio.GetEffectiveMusicVolume());

        // Hit sounds are on the Hitsounds volume, like the game's own hit sound.
        private float HitLevel(float volume) => Math.Min(volume, 1f) * audio.GetEffectiveHitsoundVolume();

        bool IHitSoundOutput.Has(int soundId) => Bank?.Contains(soundId) == true;

        void IHitSoundOutput.Play(int soundId, float volume) => Bank?.Play(soundId, HitLevel(volume));

        int IHitSoundOutput.StartLoop(int soundId, float volume) => Bank?.PlayLoop(soundId, HitLevel(volume)) ?? 0;

        void IHitSoundOutput.StopLoop(int loop) => bank?.Stop(loop);

        void IHitSoundOutput.PlayDefault(float volume) => audio.PlaySample("hitsound", volume);

        /// <summary>Silences every ringing note sound.</summary>
        public void StopAll() => bank?.StopAll();

        /// <summary>Stops the workers and frees the sounds; before the <see cref="AudioManager"/> is disposed.</summary>
        public void Dispose()
        {
            Task? loading = bankJob?.Work, mixing = musicJob?.Work;
            BeatmapSet? set = wanted?.Set;
            Want(null);
            try
            {
                if (!Task.WaitAll(new[] { loading ?? Task.CompletedTask, mixing ?? Task.CompletedTask }, DisposeTimeout))
                    Console.WriteLine("[WARN] ERR_AUDIO_KEYSOUND_DRAIN_TIMEOUT: a chart's sounds were still loading.");
            }
            catch (AggregateException ex)
            {
                // A stopped load ends as cancelled. A load that failed before it was taken in ends here too, and must not
                // keep the game from freeing the rest as it closes.
                foreach (var inner in ex.InnerExceptions.Where(e => e is not (OperationCanceledException or ObjectDisposedException)))
                    Console.WriteLine($"[WARN] ERR_AUDIO_KEYSOUND_LOAD_FAILED: {Describe(inner, set)}");
            }
        }

        // How many of each a report follows: enough to place a fault, and a bound on what one failure writes.
        private const int ReportedDepth = 3;
        private const int ReportedCalls = 8;

        /// <summary>The file name of the song's folder or archive, or osu!lazer's ID of the song, for the log.</summary>
        internal static string SongName(BeatmapSet set) =>
            Path.GetFileName(Path.TrimEndingDirectorySeparator(set.Place));

        /// <summary>
        /// One line that says enough to find a fault that shows only sometimes: each exception's type, message and the methods
        /// it came through, down through its inner exceptions. Players share their logs, so it holds no source paths, and the
        /// folders of <paramref name="set"/>, of its music and of the player are left out of the messages.
        /// </summary>
        internal static string Describe(Exception failure, BeatmapSet? set)
        {
            var report = new StringBuilder();
            Append(failure, 0);
            string line = report.ToString();
            // The music comes first, while its path is still whole: in a song folder it begins with the folder's.
            if (set?.AudioFilePath is { Length: > 0 } music) line = line.Replace(music, Path.GetFileName(music));
            if (set?.ArchivePath is { Length: > 0 } archive) line = line.Replace(archive, SongName(set));
            if (set?.FolderPath is { Length: > 0 } folder) line = line.Replace(folder, SongName(set));
            if (set?.StoredFiles is { } stored) line = line.Replace(stored.Library, "osu!");
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            // Flattened last: a folder can have a line break in its name, and is only found while that is whole.
            return (home.Length > 1 ? line.Replace(home, "~") : line).ReplaceLineEndings(" ");

            void Append(Exception current, int depth)
            {
                // An aggregate says nothing itself; what the workers threw does.
                if (current is AggregateException { InnerExceptions.Count: > 0 } several)
                {
                    var inner = several.Flatten().InnerExceptions;
                    for (int i = 0; i < Math.Min(inner.Count, ReportedDepth); i++)
                    {
                        if (i > 0) report.Append("; also ");
                        Append(inner[i], depth);
                    }
                    if (inner.Count > ReportedDepth) report.Append(CultureInfo.InvariantCulture, $"; and {inner.Count - ReportedDepth} more");
                    return;
                }

                report.Append(current.GetType().Name).Append(": ").Append(current.Message);
                var calls = new StackTrace(current).GetFrames()
                    .Select(DiagnosticMethodInfo.Create)
                    .OfType<DiagnosticMethodInfo>()
                    .Take(ReportedCalls)
                    .Select(method => $"{method.DeclaringTypeName}.{method.Name}")
                    .ToArray();
                if (calls.Length > 0) report.Append(" [at ").AppendJoin(" < ", calls).Append(']');
                if (current.InnerException is { } cause && depth + 1 < ReportedDepth)
                {
                    report.Append(", caused by ");
                    Append(cause, depth + 1);
                }
            }
        }

        private void FreeBank()
        {
            bank?.Dispose();
            bank = null;
        }

        private static void Cancel<TKey, TResult>(ref Job<TKey, TResult>? job)
        {
            if (job == null) return;
            job.Cancel.Cancel();
            // A load that finishes all the same hands back a bank that nobody will take. Looking at the failure of one that
            // does not keeps it from being reported as unobserved.
            job.Work.ContinueWith(
                finished =>
                {
                    if (finished.IsCompletedSuccessfully) (finished.Result as IDisposable)?.Dispose();
                    else _ = finished.Exception;
                },
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            job = null;
        }

        /// <summary>
        /// How the sounds of <paramref name="chart"/> are read from <paramref name="files"/>, which must stay open until the
        /// last of them is: the one place the game reaches a chart's sound files.
        /// </summary>
        private static KeySoundSource[] Sources(ChartSoundFiles files, BeatmapDifficulty chart) =>
            chart.Sounds.Select(sound => new KeySoundSource(sound.Id, () => files.Read(sound))).ToArray();

        private Job<BankKey, KeySoundBank?> StartBank(ChartSoundRequest request, BankKey key)
        {
            var cancel = new CancellationTokenSource();
            CancellationToken token = cancel.Token;
            AudioManager manager = audio;
            long limit = bankByteLimit ?? BankByteLimit(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
            Action<KeySoundBank>? told = BankLoaded;
            var work = Task.Run(async () =>
            {
                var watch = Stopwatch.StartNew();
                try
                {
                    // The archive opens with the first read and closes when this block is left: after a full load, a failure or
                    // a stop. The await returns only once no worker reads any more.
                    using var files = new ChartSoundFiles(request.Set);
                    using HitSoundSources? hitSounds = request.HitSounds is { } plan ? HitSoundSources.Open(request.Set, plan) : null;
                    if (hitSounds is { LeftOut: > 0 })
                        Console.WriteLine($"[WARN] ERR_AUDIO_HITSOUND_LEFT_OUT: {SongName(request.Set)}: {hitSounds.LeftOut} hit sound files are too large or too many.");
                    KeySoundBank? loaded = await KeySoundBank.LoadWithinAsync(
                        limit, manager, hitSounds?.Sources ?? Sources(files, request.Chart), request.Rate, request.PreservePitch,
                        cancellationToken: token);
                    if (loaded != null)
                    {
                        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                            $"[INFO] chart sounds: {loaded.LoadedCount} loaded, {loaded.MissingCount} missing, {loaded.DamagedCount} damaged, {loaded.MemoryBytes / 1_000_000.0:F1} MB in {watch.ElapsedMilliseconds} ms"));
                        told?.Invoke(loaded);
                    }
                    return loaded;
                }
                // Whatever fails, the song is still played: without these sounds.
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    Console.WriteLine($"[WARN] ERR_AUDIO_KEYSOUND_LOAD_FAILED: {SongName(request.Set)}: {Describe(ex, request.Set)}");
                    return null;
                }
            }, token);
            return new Job<BankKey, KeySoundBank?> { Key = key, Work = work, Cancel = cancel };
        }

        private static Job<MusicKey, KeySoundMix> StartMusic(ChartSoundRequest request, MusicKey key, KeySoundBank sounds)
        {
            var cancel = new CancellationTokenSource();
            CancellationToken token = cancel.Token;
            var work = Task.Run(async () =>
            {
                var watch = Stopwatch.StartNew();
                BeatmapDifficulty played = request.NoLongNotes
                    ? VsrgChartTransforms.Apply(request.Chart, new VsrgTransformOptions { NoLongNotes = true })
                    : request.Chart;
                var (background, notes) = Events(played);
                int beyond = background.Concat(notes).Count(sound => sound.TimeMs >= KeySoundMixer.MaxLengthMs);
                if (beyond > 0)
                {
                    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"[WARN] ERR_AUDIO_KEYSOUND_CHART_TOO_LONG: {beyond} sounds start {KeySoundMixer.MaxLengthMs / 60_000:F0} minutes or more into the chart and are left out of its music."));
                }

                KeySoundMix mix = await KeySoundMixer.MixAsync(sounds, background, notes, request.NotesInMusic, cancellationToken: token);
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"[INFO] chart music: {mix.MixedCount} sounds, {mix.LengthMs / 1000.0:F1} s, {mix.Wave.Length / 1_000_000.0:F1} MB, level {mix.Gain:F2}, in {watch.ElapsedMilliseconds} ms"));
                return mix;
            }, token);
            return new Job<MusicKey, KeySoundMix> { Key = key, Work = work, Cancel = cancel };
        }

        /// <summary>
        /// The sounds of a chart placed in time: those that play by themselves, and those of its notes and the ends of its holds.
        /// A sound that stands twice at one moment is placed once, at the louder of its volumes, and among the background
        /// sounds when it stands there.
        /// </summary>
        internal static (List<KeySoundEvent> Background, List<KeySoundEvent> Notes) Events(BeatmapDifficulty chart)
        {
            var background = new List<KeySoundEvent>(chart.BackgroundSounds.Count);
            var notes = new List<KeySoundEvent>(chart.Notes.Count);
            var placed = new Dictionary<(long Ticks, int SoundId), (List<KeySoundEvent> List, int Index)>();

            void Place(List<KeySoundEvent> list, long ticks, int soundId, float volume)
            {
                if (soundId <= 0) return;
                if (placed.TryGetValue((ticks, soundId), out var there))
                {
                    KeySoundEvent kept = there.List[there.Index];
                    if (volume > kept.Volume) there.List[there.Index] = kept with { Volume = volume };
                    return;
                }
                placed.Add((ticks, soundId), (list, list.Count));
                list.Add(new KeySoundEvent(ticks / (double)TimeSpan.TicksPerMillisecond, soundId, volume));
            }

            foreach (var sound in chart.BackgroundSounds) Place(background, sound.TimeTicks, sound.SoundId, sound.Volume);
            foreach (var note in chart.Notes)
            {
                if (note.Sound is not { } sound || note.Type == NoteType.Mine) continue;
                Place(notes, note.StartTime.Ticks, sound.SoundId, sound.Volume);
                if (note.Type == NoteType.Hold && sound.EndSoundId != sound.SoundId)
                    Place(notes, note.EffectiveEndTime.Ticks, sound.EndSoundId, sound.EndVolume);
            }
            return (background, notes);
        }
    }
}
