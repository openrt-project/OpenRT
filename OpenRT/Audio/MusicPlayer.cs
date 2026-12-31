using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Mods;
using OpenRT.Storage;

namespace OpenRT.Audio
{
    /// <summary>Whose music is heard.</summary>
    public enum MusicOwner
    {
        /// <summary>Song select plays its selection; the music player waits where it was left.</summary>
        SongSelect,

        /// <summary>The song just played goes on in song select; the player's next button carries on with the queue.</summary>
        AfterPlay,

        /// <summary>The player's own track is heard, on the Music screen and on every screen until another song is selected.</summary>
        Listening
    }

    /// <summary>What the music player's own track is doing.</summary>
    public enum MusicDeck
    {
        /// <summary>No track: the queue's current song waits at <see cref="MusicPlayer.PositionMs"/>.</summary>
        Stopped,
        Loading,
        Playing,
        Paused,

        /// <summary>The song's music could not be opened.</summary>
        Broken
    }

    /// <summary>Which songs, in which order, playback goes through once Up next is empty.</summary>
    public sealed record MusicSource(MusicSet Set, MusicSort? Sort, string Query)
    {
        public static readonly MusicSource All = new(MusicSet.AllSongs, null, "");
    }

    /// <summary>What a music player needs from the game around it.</summary>
    public sealed class MusicPlayerEnvironment
    {
        /// <summary>
        /// Unpacks and opens the music of a difficulty of a set; null when there is none to open. Runs on
        /// <see cref="Background"/>.
        /// </summary>
        public required Func<BeatmapSet, BeatmapDifficulty, AudioTrack?> Load { get; init; }

        /// <summary>Where likes, listens and the queue are kept; null keeps nothing (visual snapshots).</summary>
        public MusicStore? Store { get; init; }

        /// <summary>Plays by chart hash, for the recently and most played lists. Runs on <see cref="Background"/>.</summary>
        public Func<IReadOnlyDictionary<string, ChartPlays>>? LoadPlays { get; init; }

        public Func<BeatmapSet, DateTime>? DateAddedOf { get; init; }

        /// <summary>Runs work off the update thread; tests run it in place.</summary>
        public Action<Action> Background { get; init; } = work => Task.Run(work);

        /// <summary>Whether anything takes sound. Without it no song opens or plays, whatever its file is like.</summary>
        public Func<bool> HasOutput { get; init; } = () => true;

        /// <summary>Called before the player starts a track of its own, so that the other music makes way.</summary>
        public Action? TakingOver { get; init; }

        /// <summary>Called with a sentence for the player when a change could not be saved.</summary>
        public Action<string>? NotSaved { get; init; }

        public Random? Random { get; init; }

        public Func<DateTime> UtcNow { get; init; } = () => DateTime.UtcNow;

        /// <summary>Whether music keeps its pitch when played at another speed; defaults to keeping pitch when null.</summary>
        public Func<bool>? PreservePitch { get; init; }
    }

    /// <summary>
    /// The music player behind the Music screen: the queue, the track it owns, the likes and listens, and what is saved of
    /// them. It changes only the music, never the selected chart, its notes or the wallpaper. Call everything from the
    /// update thread.
    /// </summary>
    public sealed class MusicPlayer : IDisposable
    {
        /// <summary>How long a song that cannot be played is shown before the next one starts.</summary>
        public const long BrokenSkipMs = 2500;

        /// <summary>The shortest time between two saves of the queue while the game runs.</summary>
        public const long SaveIntervalMs = 5000;

        /// <summary>The playback speeds the player offers, slowest first.</summary>
        public static readonly IReadOnlyList<double> Speeds = new[] { 0.5, 0.75, 0.9, 1.0, 1.1, 1.25, 1.5, 2.0 };

        // A tick longer than this (the game was stalled) is not heard as that much listening.
        private const long MaxListenTickMs = 250;

        // With the drive of the songs away every one fails to open, and skipping on would go through the whole library.
        private const int MaxBrokenInARow = 5;

        private static readonly TimeSpan ReadDrainTimeout = TimeSpan.FromSeconds(5);

        private sealed record Loaded(int Generation, string Key, AudioTrack? Track);

        private sealed record Built(int Generation, MusicSongList List, IReadOnlyList<string> Order);

        private readonly MusicPlayerEnvironment environment;
        private readonly SongSelectMusic deck = new();
        private readonly ListenCounter listens = new();
        private readonly object sync = new();
        private Dictionary<string, SongState> songs = new(StringComparer.Ordinal);
        private readonly LikeWrites likeWrites = new();
        private IReadOnlyDictionary<string, ChartPlays> plays = new Dictionary<string, ChartPlays>(StringComparer.OrdinalIgnoreCase);
        private AudioTrack? track;
        private Loaded? loaded;
        private Built? built;
        private int loadGeneration;
        private int libraryGeneration;
        private string? deckKey;
        // Where the queue's current song goes on when it is not on the deck.
        private double waitingMs;
        private double loadStartMs;
        private bool loadPaused;
        private long brokenSinceMs;
        private bool brokenSkips;
        private int brokenInARow;
        // The song did not open for want of an output, so it starts once there is one.
        private bool awaitsOutput;
        // There was no output at some moment since the load under way began.
        private bool loadMissedOutput;
        // The song whose playthrough the listen counter is counting.
        private string? countedKey;
        // The queue's version when its rows were last written.
        private int savedQueueVersion = -1;
        private bool listenedThisSession;
        private bool restored;
        private bool dirty;
        private long lastSaveMs;
        private long nowMs;
        private long lastTickMs;

        public MusicPlayer(MusicPlayerEnvironment environment)
        {
            this.environment = environment ?? throw new ArgumentNullException(nameof(environment));
            Queue = new MusicQueue(key => Library?.Contains(key) == true, environment.Random);
        }

        /// <summary>The queue. Change it through the player, which saves the change.</summary>
        public MusicQueue Queue { get; }

        /// <summary>The songs of the library, or null until it has been read.</summary>
        public MusicSongList? Library { get; private set; }

        public MusicOwner Owner { get; private set; } = MusicOwner.SongSelect;

        public bool IsListening => Owner == MusicOwner.Listening;

        public MusicDeck Deck { get; private set; } = MusicDeck.Stopped;

        /// <summary>The song on the deck, or else the one the queue waits on; null when there is neither.</summary>
        public string? CurrentKey => deckKey ?? Queue.Current;

        public MusicSong? CurrentSong => CurrentKey is { } key ? Library?.Find(key) : null;

        public double Speed { get; private set; } = 1.0;

        private bool ShouldPreservePitch => environment.PreservePitch?.Invoke() ?? PlaybackSpeed.DefaultPreservePitch;

        public MusicSource Source { get; private set; } = MusicSource.All;

        /// <summary>Counts every change a screen shows except the position of the playing song.</summary>
        public int Version { get; private set; }

        /// <summary>Counts changes to Up next, so that a screen copies it only when it changed.</summary>
        public int QueueVersion { get; private set; }

        /// <summary>Counts changes to likes, listens and plays, which the lists are made from.</summary>
        public int ActivityVersion { get; private set; }

        /// <summary>Whether the deck's track is heard, or is about to be once loaded.</summary>
        public bool IsPlaying => Deck == MusicDeck.Playing || (Deck == MusicDeck.Loading && !loadPaused);

        public double PositionMs => track != null && Deck is MusicDeck.Playing or MusicDeck.Paused ? deck.PositionMs
            : Deck == MusicDeck.Loading ? loadStartMs
            : Deck == MusicDeck.Broken ? 0.0
            : waitingMs;

        public double LengthMs => track != null ? track.Length : CurrentSong?.Length.TotalMilliseconds ?? 0.0;

        /// <summary>Whether the song is shown as one that cannot be played.</summary>
        public bool CannotPlay(string key) => (Deck == MusicDeck.Broken && !awaitsOutput && deckKey == key) || Queue.HasFailed(key);

        /// <summary>Whether nothing takes sound at the moment, so that no song is heard.</summary>
        public bool OutputMissing => !environment.HasOutput();

        /// <summary>Whether the player has the music and its song is not heard, for its file or for want of an output.</summary>
        public bool CannotBeHeard => IsListening && (Deck == MusicDeck.Broken || OutputMissing);

        /// <summary>Whether the player is about to skip past a song that cannot be played.</summary>
        public bool SkippingBroken => Deck == MusicDeck.Broken && brokenSkips;

        public bool IsLiked(string key) => songs.TryGetValue(key, out var state) && state.Liked;

        /// <summary>What the player has done, as a copy that may be read on a worker.</summary>
        public MusicActivity Activity() => new(new Dictionary<string, SongState>(songs, StringComparer.Ordinal), plays);

        /// <summary>Reads likes, listens and the saved queue. The queue comes back paused.</summary>
        public void Restore()
        {
            restored = true;
            if (environment.Store is not { } store) return;
            try
            {
                songs = store.LoadSongs();
                var saved = store.LoadQueue();
                Queue.Shuffle = saved.Shuffle;
                Queue.Repeat = saved.Repeat;
                Queue.Restore(saved.Current?.Key, saved.UpNext.Select(s => s.Key));
                waitingMs = Math.Max(0.0, saved.PositionMs);
                Speed = Nearest(saved.Speed);
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
            {
                // Nothing is saved over what could not be read.
                restored = false;
                Console.WriteLine($"[WARN] ERR_MUSIC_RESTORE_FAILED: {ex.Message}");
            }
            Touch(queue: true, activity: true);
        }

        // ---------------------------------------------------------------- library

        /// <summary>
        /// The library was read. Renamed songs are followed first, unless a song folder is missing, since its songs would look
        /// renamed; the list is then made off the update thread and taken over by <see cref="Update"/>.
        /// </summary>
        /// <param name="hidden">The keys of songs that are not in <paramref name="sets"/> and have not gone; null for none.</param>
        public void LibraryLoaded(IReadOnlyList<BeatmapSet> sets, bool everyFolderPresent, IReadOnlySet<string>? hidden = null)
        {
            ArgumentNullException.ThrowIfNull(sets);
            if (everyFolderPresent && environment.Store is { } store)
            {
                var renames = store.FollowRenames(songs, sets, hidden);
                if (renames.Count > 0)
                {
                    Queue.Rename(renames);
                    if (deckKey != null && renames.TryGetValue(deckKey, out string? renamed)) deckKey = renamed;
                    if (countedKey != null && renames.TryGetValue(countedKey, out string? counted)) countedKey = counted;
                    Touch(queue: true, activity: true, save: true);
                }
            }

            int generation = ++libraryGeneration;
            var source = Source;
            var activity = Activity();
            var copy = sets.ToArray();
            environment.Background(() =>
            {
                var list = MusicSongList.Build(copy, environment.DateAddedOf);
                var order = list.Show(source.Set, source.Sort, source.Query, activity).Select(s => s.Key).ToArray();
                lock (sync)
                {
                    if (built == null || built.Generation < generation) built = new Built(generation, list, order);
                }
            });
        }

        /// <summary>Reads the plays again, for the recently and most played lists.</summary>
        public void RefreshPlays()
        {
            if (environment.LoadPlays is not { } load) return;
            lock (sync)
            {
                if (readingEnded) return;
                reads++;
            }
            environment.Background(() =>
            {
                try
                {
                    bool ended;
                    lock (sync) ended = readingEnded;
                    if (!ended) ReadPlays(load);
                }
                finally
                {
                    lock (sync)
                    {
                        reads--;
                        Monitor.PulseAll(sync);
                    }
                }
            });
        }

        private void ReadPlays(Func<IReadOnlyDictionary<string, ChartPlays>> load)
        {
            // The lock stays outside the try: in Release an "is A or B" filter that turns an exception down can leave a lock
            // inside its try held (https://github.com/dotnet/roslyn/issues/86658).
            IReadOnlyDictionary<string, ChartPlays> read;
            try
            {
                read = load();
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException || ex is IOException)
            {
                Console.WriteLine($"[WARN] ERR_MUSIC_PLAYS_UNREADABLE: {ex.Message}");
                return;
            }
            lock (sync) pendingPlays = read;
        }

        /// <summary>
        /// Waits until no read of the plays is under way and starts no other, so that the database can be closed. A read that
        /// takes longer than <see cref="ReadDrainTimeout"/> is left behind.
        /// </summary>
        public void FinishReading()
        {
            long end = Environment.TickCount64 + (long)ReadDrainTimeout.TotalMilliseconds;
            lock (sync)
            {
                readingEnded = true;
                while (reads > 0)
                {
                    long left = end - Environment.TickCount64;
                    if (left <= 0)
                    {
                        Console.WriteLine($"[WARN] ERR_MUSIC_READ_DRAIN_TIMEOUT: the plays were still being read after {ReadDrainTimeout.TotalSeconds:F0} s");
                        return;
                    }
                    Monitor.Wait(sync, (int)left);
                }
            }
        }

        private IReadOnlyDictionary<string, ChartPlays>? pendingPlays;
        private int reads;
        private bool readingEnded;

        private void TakeBuiltLibrary()
        {
            Built? next;
            IReadOnlyDictionary<string, ChartPlays>? read;
            lock (sync)
            {
                next = built;
                built = null;
                read = pendingPlays;
                pendingPlays = null;
            }
            if (read != null)
            {
                plays = read;
                Touch(activity: true);
            }
            if (next == null || next.Generation != libraryGeneration) return;

            Library = next.List;
            Queue.SetSongs(next.Order);
            Queue.LibraryChanged();
            Touch(queue: true, activity: true);
            if (IsListening) ReopenDeck();
        }

        // Every set of a reloaded library is a new object, and a replaced archive unpacks its audio over the file an open
        // track holds, so the deck's song is opened again from the new set.
        private void ReopenDeck()
        {
            if (deckKey == null || Deck == MusicDeck.Stopped) return;
            bool paused = !IsPlaying;
            double position = PositionMs;
            ReleaseNow();
            if (Library?.Find(deckKey) is not null)
            {
                Start(deckKey, position, paused);
                return;
            }

            // The song was removed: the queue goes on, and stays paused if it was.
            deckKey = null;
            waitingMs = 0.0;
            if (Queue.Next() is { } following)
            {
                Start(following, 0.0, paused);
                return;
            }

            // Nothing follows, so there is no track to show as playing and song select has the music again.
            EmptyDeck();
            Owner = MusicOwner.SongSelect;
            Touch(save: true);
        }

        // ---------------------------------------------------------------- hand-over

        /// <summary>
        /// The Music screen was opened while <paramref name="track"/>, the music of <paramref name="key"/>, sounds in song
        /// select. The player takes it over and returns true when that loses nothing: the queue waits on no other song, or
        /// the song is the one just played. A song without sound stays with song select.
        /// </summary>
        public bool TryAdopt(string key, AudioTrack track, bool paused)
        {
            ArgumentNullException.ThrowIfNull(track);
            if (IsListening || !HasSound(track) || Library?.Find(key) is null) return false;
            string? waiting = Queue.Current is { } current && Library.Contains(current) ? current : null;
            bool same = waiting == key;
            if (waiting != null && !same && Owner != MusicOwner.AfterPlay) return false;

            // After a play the queue keeps its place, so that next carries on from it.
            if (waiting == null || same) Queue.Play(key);
            Owner = MusicOwner.Listening;
            listenedThisSession = true;
            this.track = track;
            deckKey = key;
            track.SetRate(Speed, ShouldPreservePitch);
            deck.Continue(track, paused, nowMs);
            Deck = paused ? MusicDeck.Paused : MusicDeck.Playing;
            CountPlaythrough();
            Touch(save: true);
            return true;
        }

        /// <summary>Whether the queue waits on a song of the library while song select has the music.</summary>
        public bool IsWaiting => !IsListening && Queue.Current is { } key && Library?.Contains(key) == true;

        /// <summary>Song select starts music of its own: the player's track fades out and the queue waits with its position.</summary>
        public void Yield()
        {
            if (Owner == MusicOwner.AfterPlay)
            {
                Owner = MusicOwner.SongSelect;
                Touch();
                return;
            }
            if (Owner != MusicOwner.Listening) return;
            RememberPosition();
            if (track != null) deck.HandOver(track, nowMs);
            track = null;
            EmptyDeck();
            Owner = MusicOwner.SongSelect;
            Touch(save: true);
        }

        /// <summary>A play starts: the player's track is closed at once, and the queue waits for the next button.</summary>
        public void BeforePlay()
        {
            if (IsListening)
            {
                RememberPosition();
                ReleaseNow();
                EmptyDeck();
                Touch(save: true);
            }
            Owner = listenedThisSession ? MusicOwner.AfterPlay : MusicOwner.SongSelect;
            Touch();
            // Saved now: a save left pending would run during the play.
            if (dirty) Save();
        }

        private void RememberPosition()
        {
            // A song that is not the queue's current one (the one just played) leaves the queue's position alone.
            if (deckKey != null && deckKey == Queue.Current && Deck is not MusicDeck.Stopped) waitingMs = PositionMs;
        }

        private void EmptyDeck()
        {
            Interlocked.Increment(ref loadGeneration);
            deckKey = null;
            Deck = MusicDeck.Stopped;
        }

        private void ReleaseNow()
        {
            Interlocked.Increment(ref loadGeneration);
            if (track == null) return;
            deck.Release(track);
            TrackFader.Retire(track);
            track = null;
        }

        // ---------------------------------------------------------------- playing

        /// <summary>
        /// The player picked a song of a list: it starts, and playback goes on through <paramref name="order"/> once Up next is
        /// empty.
        /// </summary>
        public void Play(string key, IReadOnlyList<string> order, MusicSource source)
        {
            Source = source;
            Queue.SetSongs(order);
            Queue.Play(key);
            brokenInARow = 0;
            Touch(queue: true, save: true);
            Start(key, 0.0, paused: false);
        }

        /// <summary>Starts the queued song at <paramref name="index"/> and takes it out of Up next.</summary>
        public void PlayQueued(int index)
        {
            if (index < 0 || index >= Queue.UpNext.Count) return;
            string key = Queue.UpNext[index];
            if (Library?.Contains(key) != true) return;
            Queue.RemoveAt(index);
            Queue.Play(key);
            brokenInARow = 0;
            Touch(queue: true, save: true);
            Start(key, 0.0, paused: false);
        }

        /// <summary>Queues the list in a random order and starts the first song of it.</summary>
        public void ShuffleAll(IReadOnlyList<string> order, MusicSource source)
        {
            if (order.Count == 0) return;
            Source = source;
            Queue.ShuffleAll(order);
            brokenInARow = 0;
            string? first = Queue.Next();
            Touch(queue: true, save: true);
            if (first != null) Start(first, 0.0, paused: false);
        }

        /// <summary>The next button; false when the queue had no song to go to.</summary>
        public bool Next()
        {
            // Skipping a broken song marks it, so that the queue does not come back to it.
            string? next = Deck == MusicDeck.Broken && !awaitsOutput && deckKey == Queue.Current ? Queue.SongFailed() : Queue.Next();
            Touch(queue: true);
            if (next == null) return false;
            Start(next, 0.0, paused: false);
            return true;
        }

        /// <summary>The previous button: the song over again after 5 seconds of it, else the song before.</summary>
        public void Previous()
        {
            double position = PositionMs;
            if (IsListening && deckKey != null && deckKey != Queue.Current)
            {
                // The song just played is not in the queue's order: before it lies the song the queue waits on.
                if (MusicTiming.PreviousRestartsSong((long)position)) Start(deckKey, 0.0, paused: false);
                else if (Queue.Current is { } waiting) Start(waiting, waitingMs, paused: false);
                return;
            }
            if (Queue.Previous(position) is not { } back) return;
            Touch(queue: true);
            Start(back, 0.0, paused: false);
        }

        /// <summary>The play and pause button.</summary>
        public void TogglePlay()
        {
            if (!IsListening)
            {
                if (IsWaiting) Start(Queue.Current!, waitingMs, paused: false);
                else Next();
                return;
            }

            switch (Deck)
            {
                case MusicDeck.Loading:
                    loadPaused = !loadPaused;
                    break;
                case MusicDeck.Playing when track != null:
                    deck.Pause(track);
                    Deck = MusicDeck.Paused;
                    break;
                case MusicDeck.Paused when track != null:
                    deck.Resume(track);
                    Deck = MusicDeck.Playing;
                    break;
                case MusicDeck.Broken when deckKey != null:
                    Queue.Play(deckKey);
                    brokenInARow = 0;
                    Start(deckKey, 0.0, paused: false);
                    break;
                default:
                    if (IsWaiting) Start(Queue.Current!, waitingMs, paused: false);
                    else Next();
                    return;
            }
            Touch(save: true);
        }

        /// <summary>Moves to <paramref name="fraction"/> (0 to 1) of the song.</summary>
        public void Seek(double fraction)
        {
            double length = LengthMs;
            if (length <= 0.0 || !double.IsFinite(fraction)) return;
            // BASS refuses a position at or past the end; just short of it is accepted and the song plays out.
            double target = Math.Max(0.0, Math.Min(Math.Clamp(fraction, 0.0, 1.0) * length, length - 50.0));
            if (track != null && Deck is MusicDeck.Playing or MusicDeck.Paused)
            {
                track.CurrentTime = target;
                deck.Continue(track, Deck == MusicDeck.Paused, nowMs);
            }
            else if (Deck == MusicDeck.Loading)
            {
                loadStartMs = target;
            }
            else
            {
                waitingMs = target;
            }
            Touch(save: true);
        }

        public void SetSpeed(double speed)
        {
            double next = Nearest(speed);
            if (next == Speed) return;
            Speed = next;
            track?.SetRate(Speed, ShouldPreservePitch);
            Touch(save: true);
        }

        /// <summary>Applies the current pitch setting to the playing track, if any.</summary>
        public void RefreshPitch() => track?.SetRate(Speed, ShouldPreservePitch);

        /// <summary>The speed one step up (1) or down (-1); <paramref name="wrap"/> goes round at the ends.</summary>
        public void StepSpeed(int direction, bool wrap = false)
        {
            int at = 0;
            while (at < Speeds.Count - 1 && Speeds[at] < Speed) at++;
            int next = at + direction;
            next = wrap ? (next + Speeds.Count) % Speeds.Count : Math.Clamp(next, 0, Speeds.Count - 1);
            SetSpeed(Speeds[next]);
        }

        private static double Nearest(double speed)
        {
            if (!double.IsFinite(speed) || speed <= 0.0) return 1.0;
            double best = Speeds[0];
            foreach (double offered in Speeds)
            {
                if (Math.Abs(offered - speed) < Math.Abs(best - speed)) best = offered;
            }
            return best;
        }

        private void Start(string key, double startMs, bool paused)
        {
            if (Library?.Find(key) is not { } song) return;
            if (!IsListening)
            {
                environment.TakingOver?.Invoke();
                Owner = MusicOwner.Listening;
            }
            listenedThisSession = true;
            if (startMs <= 0.0) countedKey = null;

            // The same song starting over keeps its open track.
            if (track != null && deckKey == key && Deck is MusicDeck.Playing or MusicDeck.Paused)
            {
                deck.Begin(track, 0.0, nowMs, startMs);
                if (paused) deck.Pause(track);
                Deck = paused ? MusicDeck.Paused : MusicDeck.Playing;
                CountPlaythrough();
                Touch(save: true);
                return;
            }

            if (track != null) deck.HandOver(track, nowMs);
            track = null;
            deckKey = key;
            Deck = MusicDeck.Loading;
            loadStartMs = Math.Max(0.0, startMs);
            loadPaused = paused;
            loadMissedOutput = OutputMissing;
            int generation = Interlocked.Increment(ref loadGeneration);
            Touch(save: true);
            environment.Background(() => Load(generation, key, song.Set, song.Difficulty));
        }

        private void Load(int generation, string key, BeatmapSet set, BeatmapDifficulty difficulty)
        {
            if (generation != Volatile.Read(ref loadGeneration)) return;
            AudioTrack? opened = null;
            try
            {
                opened = environment.Load(set, difficulty);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A fault in a decoder or the audio backend must still publish a result, or the song would load for ever.
                Console.WriteLine($"[ERROR] ERR_MUSIC_LOAD_FAILED: {ChartSoundLoader.SongName(set)}: {ChartSoundLoader.Describe(ex, set)}");
            }

            Loaded? replaced;
            lock (sync)
            {
                if (loaded != null && loaded.Generation > generation)
                {
                    opened?.Dispose();
                    return;
                }
                replaced = loaded;
                loaded = new Loaded(generation, key, opened);
            }
            replaced?.Track?.Dispose();
        }

        private void TakeLoadedTrack()
        {
            Loaded? done;
            lock (sync)
            {
                done = loaded;
                loaded = null;
            }
            if (done == null) return;
            if (done.Generation != Volatile.Read(ref loadGeneration) || Deck != MusicDeck.Loading)
            {
                done.Track?.Dispose();
                return;
            }

            var opened = done.Track;
            if (opened != null && !HasSound(opened))
            {
                opened.Dispose();
                opened = null;
            }

            if (opened == null)
            {
                Deck = MusicDeck.Broken;
                brokenSinceMs = nowMs;
                // One that is there by now says nothing about the file, so the song is opened once more.
                awaitsOutput = loadMissedOutput;
                if (!awaitsOutput) brokenInARow++;
                brokenSkips = !awaitsOutput && !loadPaused && deckKey == Queue.Current && brokenInARow < MaxBrokenInARow;
                Touch();
                return;
            }

            track = opened;
            brokenInARow = 0;
            track.SetRate(Speed, ShouldPreservePitch);
            deck.Begin(track, 0.0, nowMs, loadStartMs);
            if (loadPaused) deck.Pause(track);
            Deck = loadPaused ? MusicDeck.Paused : MusicDeck.Playing;
            CountPlaythrough();
            Touch();
        }

        // A file without sound opens, but it never reaches an end, so the queue would stay on it for ever.
        private static bool HasSound(AudioTrack track) => track.Length > 0.0;

        // A song that goes on after a wait or a reload is the same playthrough; starting it from its beginning forgets it.
        private void CountPlaythrough()
        {
            if (countedKey != deckKey) listens.Start(track!.Length);
            countedKey = deckKey;
        }

        // ---------------------------------------------------------------- each tick

        /// <summary>Takes over finished loads, runs the fades, moves on when a song ends, counts listens and saves (each tick).</summary>
        public void Update(long now)
        {
            nowMs = now;
            long tick = now - lastTickMs;
            lastTickMs = now;
            if (Deck == MusicDeck.Loading && OutputMissing) loadMissedOutput = true;
            TakeBuiltLibrary();
            TakeLoadedTrack();
            TakeSettledLikes();
            if (Deck == MusicDeck.Broken && awaitsOutput && !OutputMissing) Start(deckKey!, loadStartMs, loadPaused);
            deck.Update(track, 0.0, loop: false, now);

            if (IsListening && Deck == MusicDeck.Playing && track != null)
            {
                bool playing = track.IsPlaying;
                if (playing && tick > 0 && listens.Listen(Math.Min(tick, MaxListenTickMs), Speed)) CountListen(deckKey!);
                if (MusicTiming.ShouldLoop(false, playing, track.Length, track.CurrentTime)) SongEnded();
            }
            else if (IsListening && SkippingBroken && now - brokenSinceMs >= BrokenSkipMs)
            {
                string? next = Queue.SongFailed();
                Touch(queue: true);
                if (next != null) Start(next, 0.0, paused: false);
                else brokenSkips = false;
            }

            if (dirty && now - lastSaveMs >= SaveIntervalMs) Save();
        }

        private void SongEnded()
        {
            string? next = deckKey == Queue.Current ? Queue.SongEnded()
                : Queue.Repeat == RepeatMode.One ? deckKey
                : Queue.Next();
            Touch(queue: true);
            if (next != null)
            {
                Start(next, 0.0, paused: false);
                return;
            }

            // Nothing follows: the song stays, ready to be played again from its start.
            deck.Begin(track!, 0.0, nowMs, 0.0);
            deck.Pause(track!);
            Deck = MusicDeck.Paused;
            countedKey = null;
            CountPlaythrough();
            Touch(save: true);
        }

        // ---------------------------------------------------------------- queue, likes, saving

        public void Add(string key)
        {
            Queue.Add(key);
            Touch(queue: true, save: true);
        }

        public void RemoveAt(int index)
        {
            if (Queue.RemoveAt(index)) Touch(queue: true, save: true);
        }

        public void Move(int from, int to)
        {
            if (from != to && Queue.Move(from, to)) Touch(queue: true, save: true);
        }

        public bool Clear()
        {
            if (!Queue.Clear()) return false;
            Touch(queue: true, save: true);
            return true;
        }

        /// <summary>Brings cleared songs back; false when there was nothing to bring back.</summary>
        public bool UndoClear()
        {
            if (!Queue.UndoClear()) return false;
            Touch(queue: true, save: true);
            return true;
        }

        public void ToggleShuffle()
        {
            Queue.Shuffle = !Queue.Shuffle;
            Touch(save: true);
        }

        public void CycleRepeat()
        {
            Queue.Repeat = Queue.Repeat switch
            {
                RepeatMode.Off => RepeatMode.All,
                RepeatMode.All => RepeatMode.One,
                _ => RepeatMode.Off
            };
            Touch(save: true);
        }

        public void ToggleLike(string key)
        {
            ArgumentException.ThrowIfNullOrEmpty(key);
            bool like = !IsLiked(key);
            var now = environment.UtcNow();
            var song = RefOf(key);
            var before = StateOf(song).LikedAtUtc;
            DateTime? after = like ? now : null;
            songs[key] = StateOf(song) with { LikedAtUtc = after };
            Touch(activity: true);
            if (environment.Store is not { } store) return;

            var settled = likeWrites.Begin(key, before, after);
            if (!store.TrySetLiked(song, like, now, settled)) settled(false);
            TakeSettledLikes();
        }

        // A like that could not be stored would be gone after a restart, so the heart goes back to what is stored.
        private void TakeSettledLikes()
        {
            foreach (var (key, stored, lost) in likeWrites.TakeFailed())
            {
                // A song renamed meanwhile is no longer known by this key.
                if (songs.TryGetValue(key, out var state)) songs[key] = state with { LikedAtUtc = stored };
                Touch(activity: true);
                if (lost) environment.NotSaved?.Invoke(stored.HasValue ? Texts.Messages.UnfavouriteUnsaved() : Texts.Messages.FavouriteUnsaved());
            }
        }

        private void CountListen(string key)
        {
            var now = environment.UtcNow();
            var song = RefOf(key);
            environment.Store?.TryCountListen(song, now);
            var state = StateOf(song);
            songs[key] = state with { ListenCount = state.ListenCount + 1, LastListenedUtc = now };
            Touch(activity: true);
        }

        private SongState StateOf(SongRef song) => songs.TryGetValue(song.Key, out var state)
            ? state
            : new SongState(song.Key, song.Title, song.Artist, null, 0, null);

        // A song the library does not list is saved without names, which keeps the ones stored before.
        private SongRef RefOf(string key) =>
            Library?.Find(key) is { } song ? SongRef.Of(song.Set, song.Difficulty) : new SongRef(key, "", "");

        /// <summary>Saves the queue and the position now, as when the game closes.</summary>
        public void SaveNow()
        {
            if (!dirty && !listenedThisSession) return;
            // Everything is written once more, so that a write that failed on the write thread is made up for.
            savedQueueVersion = -1;
            Save();
        }

        private void Save()
        {
            lastSaveMs = nowMs;
            dirty = false;
            if (!restored || environment.Store is not { } store) return;
            RememberPosition();
            // Up next can hold thousands of songs, so its rows are written only when it changed.
            bool rows = savedQueueVersion != QueueVersion;
            var saved = new SavedMusic(
                Queue.Current is { } current ? RefOf(current) : null,
                rows ? Queue.UpNext.Select(RefOf).ToArray() : Array.Empty<SongRef>(),
                waitingMs, Queue.Shuffle, Queue.Repeat, Speed);
            try
            {
                if (store.TrySaveQueue(saved, replaceUpNext: rows)) savedQueueVersion = QueueVersion;
                else Console.WriteLine("[WARN] ERR_MUSIC_SAVE_REFUSED: the queue was not saved");
            }
            catch (Microsoft.Data.Sqlite.SqliteException ex)
            {
                Console.WriteLine($"[WARN] ERR_MUSIC_SAVE_FAILED: {ex.Message}");
            }
        }

        private void Touch(bool queue = false, bool activity = false, bool save = false)
        {
            Version++;
            if (queue) QueueVersion++;
            if (activity) ActivityVersion++;
            if (save || queue && listenedThisSession) dirty = true;
        }

        public void Dispose()
        {
            Interlocked.Increment(ref loadGeneration);
            lock (sync)
            {
                loaded?.Track?.Dispose();
                loaded = null;
            }
            deck.Dispose();
            track?.Dispose();
            track = null;
        }
    }
}
