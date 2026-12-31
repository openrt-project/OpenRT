using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using OpenRT.Beatmaps;

namespace OpenRT.Library.OsuLazer
{
    /// <summary>What the player chose about the songs of osu!lazer, as library.json holds it.</summary>
    /// <param name="On">Whether its songs are in the library.</param>
    /// <param name="Folder">The folder the player named, or null for the library osu! itself uses on this computer.</param>
    /// <param name="Found">
    /// Where that place led when the library was last there. The place is asked again each time, because osu! can move its library;
    /// this tells one that is away from one that never was.
    /// </param>
    public sealed record LazerChoice(bool On, string? Folder, string? Found)
    {
        public static LazerChoice None { get; } = new(false, null, null);
    }

    /// <summary>The library of osu!lazer as the settings show it; it never changes, so any thread may read it.</summary>
    /// <param name="Place">Where the library is, or null before it was looked for.</param>
    /// <param name="Songs">How many songs it has for OpenRT, or null when they were not counted yet.</param>
    /// <param name="Trouble">Why the last try to read it brought no songs, or null after one that did.</param>
    public sealed record LazerStatus(LazerChoice Choice, LazerLocation? Place, int? Songs, LazerOutcome? Trouble)
    {
        public bool IsAway => Place?.Presence == LazerPresence.Away;

        /// <summary>
        /// Whether it was away at the look before too. osu! has no database for a moment while it tidies it up or moves it, so only
        /// this is worth telling the player.
        /// </summary>
        public bool StaysAway { get; init; }

        /// <summary>Whether it was looked for and there is none, so that the player has to say where it is.</summary>
        public bool IsMissing => Place?.Presence == LazerPresence.None;

        public bool IsFound => Place?.Presence == LazerPresence.Found;
    }

    /// <summary>
    /// The osu!lazer library the player uses: whether and where, what was last read of it, and the reading itself. A scan takes its
    /// songs through <see cref="LazerSource"/>, and <see cref="LazerWatch"/> asks it for changes in between. It may be used from
    /// several threads; only <see cref="Switch"/>, <see cref="WantCount"/> and <see cref="Status"/> are quick enough for one that draws.
    /// </summary>
    internal sealed class LazerLibrary
    {
        /// <summary>What was last read: the state of the database, how it went, and the mark of every song that was listed.</summary>
        /// <param name="Fresh">
        /// The files of those songs that the game's own database did not have. It takes no song with a chart that cannot be
        /// opened, so a later scan finds the files of such a one here.
        /// </param>
        internal sealed record LastRead(
            string Folder, LazerMark? State, LazerOutcome Outcome, IReadOnlyDictionary<Guid, string> Songs, IReadOnlyDictionary<Guid, LazerSongFiles> Fresh);

        private static readonly IReadOnlyDictionary<Guid, LazerSongFiles> NoFiles = new Dictionary<Guid, LazerSongFiles>();

        private readonly record struct Handed(LazerReading Reading, LastRead Since);

        private readonly object sync = new();
        private readonly string dataRoot;
        private readonly LazerReader reader;
        private readonly Func<LazerChoice, LazerLocation> find;
        private volatile LazerStatus status;
        private LastRead? last;
        private Handed? handed;
        private volatile bool countWanted;

        public LazerLibrary(string dataRoot)
            : this(dataRoot, new LazerReader(Path.Combine(dataRoot, "Cache", "OsuLazer")), Find) { }

        /// <param name="find">Looks for the library of a choice; tests give one that knows no other place than theirs.</param>
        internal LazerLibrary(string dataRoot, LazerReader reader, Func<LazerChoice, LazerLocation> find)
        {
            this.dataRoot = dataRoot;
            this.reader = reader;
            this.find = find;
            status = new LazerStatus(ChartLibrary.OsuLazer(dataRoot, unread: null), null, null, null);
        }

        internal static LazerLocation Find(LazerChoice choice) =>
            choice.Folder is { } folder ? LazerLocation.In(folder, known: choice.Found != null) : LazerLocation.Find(choice.Found);

        /// <summary>How a change is saved, given by tests that let it fail.</summary>
        internal ChartLibrary.SettingsDisk Disk { get; init; } = ChartLibrary.SettingsDisk.Real;

        /// <summary>Called on the thread that read, each time the library has been read or counted.</summary>
        internal Action<LazerReading>? ReadDone { get; init; }

        public LazerStatus Status => status;

        /// <summary>What the last scan read, or null before one has, and while the songs are off or away.</summary>
        internal LastRead? Last
        {
            get { lock (sync) return last; }
        }

        /// <summary>
        /// Puts the songs of osu! into the library or takes them out. Taking them out while the library is away also forgets its
        /// place, so that the player can choose another.
        /// </summary>
        /// <exception cref="IOException">library.json cannot be read or written, and nothing has changed.</exception>
        /// <exception cref="UnauthorizedAccessException">library.json may not be read or written, and nothing has changed.</exception>
        public void Switch(bool on)
        {
            bool forget = !on && status.IsAway;
            Change(choice => forget ? LazerChoice.None : choice with { On = on, Found = on ? FoundNow() ?? choice.Found : choice.Found });
        }

        /// <summary>
        /// Uses the library in <paramref name="folder"/>, which the player named, and puts its songs into the library. False, and
        /// nothing changes, when there is none. It asks the disk.
        /// </summary>
        /// <exception cref="IOException">library.json cannot be read or written, and nothing has changed.</exception>
        /// <exception cref="UnauthorizedAccessException">library.json may not be read or written, and nothing has changed.</exception>
        public bool Choose(string folder)
        {
            var chosen = new LazerChoice(true, folder, null);
            LazerLocation place = find(chosen);
            if (place.Presence == LazerPresence.None) return false;
            Change(_ => chosen with { Found = place.Folder });
            lock (sync) status = status with { Place = place };
            return true;
        }

        private string? FoundNow() => status is { IsFound: true, Place.Folder: { } folder } ? folder : null;

        private void Change(Func<LazerChoice, LazerChoice> change)
        {
            LazerChoice saved = ChartLibrary.ChangeOsuLazer(dataRoot, Disk, change);
            lock (sync)
            {
                bool elsewhere = saved.Folder != status.Choice.Folder;
                status = elsewhere ? new LazerStatus(saved, null, null, null) : status with { Choice = saved };
                last = null;
                handed = null;
            }
        }

        /// <summary>
        /// Looks where the library is now, and remembers the place while its songs are used. It asks the disk, so a drive that
        /// answers slowly holds the caller up.
        /// </summary>
        public LazerLocation Look()
        {
            LazerChoice choice = status.Choice;
            LazerLocation place;
            try
            {
                place = find(choice);
            }
            // A path the system cannot take, from a file somebody wrote by hand.
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                Console.WriteLine($"[WARN] ERR_OSU_LAZER_PLACE: {ex.GetType().Name}");
                place = new LazerLocation(LazerPresence.Away, null);
            }
            if (choice.On && place is { Presence: LazerPresence.Found, Folder: { } found } && found != choice.Found) Remember(choice, found);
            lock (sync)
            {
                // The player can have chosen another place meanwhile.
                if (status.Choice.Folder == choice.Folder)
                {
                    bool staysAway = status.IsAway && place.Presence == LazerPresence.Away;
                    status = place.Folder == status.Place?.Folder
                        ? status with { Place = place, StaysAway = staysAway }
                        : status with { Place = place, StaysAway = staysAway, Songs = null, Trouble = null };
                }
            }
            return place;
        }

        /// <summary>osu!'s folder while its songs are in the library, or null while they are off or away. It asks the disk.</summary>
        internal string? ShownFolder() => status.Choice.On && Look() is { Presence: LazerPresence.Found, Folder: { } folder } ? folder : null;

        private void Remember(LazerChoice asked, string found)
        {
            try
            {
                LazerChoice saved = ChartLibrary.ChangeOsuLazer(dataRoot, Disk, now => now.On && now.Folder == asked.Folder ? now with { Found = found } : now);
                lock (sync)
                {
                    if (status.Choice == asked) status = status with { Choice = saved };
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // The songs are there all the same. Without the place, a later start cannot tell that the library is away.
                Console.WriteLine($"[WARN] ERR_OSU_LAZER_PLACE_UNSAVED: {ex.GetType().Name}");
                lock (sync)
                {
                    if (status.Choice == asked) status = status with { Choice = asked with { Found = found } };
                }
            }
        }

        /// <summary>
        /// The library for one scan, or null when its songs are off or nothing says where it could be.
        /// </summary>
        /// <param name="unread">Called when the player's choice cannot be read.</param>
        /// <param name="interrupted">Ends a reading that runs; asked anew before each.</param>
        internal LazerSource? Source(
            IReadOnlyDictionary<string, ChartIndexEntry> known, long? currentOsuReaderKey, Action unread, Func<CancellationTokenSource> interrupted)
        {
            LazerChoice choice = ChartLibrary.OsuLazer(dataRoot, unread);
            lock (sync)
            {
                if (status.Choice.On != choice.On || status.Choice.Folder != choice.Folder) status = new LazerStatus(choice, null, null, null);
                last = null;
            }
            if (!choice.On) return null;
            LazerLocation place = Look();
            return (place.Folder ?? choice.Found ?? choice.Folder) is { } root ? new LazerSource(this, root, known, currentOsuReaderKey, interrupted) { MustBeThere = true } : null;
        }

        /// <summary>
        /// Every song of the library in <paramref name="folder"/>, as far as it differs from <paramref name="known"/>: what the
        /// watch has read a moment ago when that says all, else read now.
        /// </summary>
        /// <exception cref="OperationCanceledException"><paramref name="cancel"/> ended the reading.</exception>
        internal (LazerReading Reading, LastRead Since) ReadFor(
            string folder, IReadOnlyDictionary<Guid, string> known, CancellationToken cancel)
        {
            Handed? ready;
            lock (sync)
            {
                ready = handed;
                handed = null;
            }
            if (ready is { } waiting && waiting.Since.Folder == folder
                && waiting.Since.Songs.All(song => (known.TryGetValue(song.Key, out string? mark) && mark == song.Value) || waiting.Since.Fresh.ContainsKey(song.Key)))
                return (waiting.Reading, waiting.Since);
            LazerReading reading = Read(folder, known, cancel);
            return (reading, new LastRead(folder, reading.Mark, reading.Outcome, known, NoFiles));
        }

        /// <summary>Notes what a scan has listed, so that the next look needs to read only what changed since.</summary>
        internal void Listed(LastRead read)
        {
            lock (sync) last = read;
        }

        /// <summary>Reads what differs from <see cref="Last"/>. True when a scan has something to take from it.</summary>
        /// <exception cref="OperationCanceledException"><paramref name="cancel"/> ended the reading.</exception>
        internal bool ReadChanges(LastRead since, CancellationToken cancel)
        {
            LazerReading reading = Read(since.Folder, since.Songs, cancel);
            lock (sync)
            {
                // A scan or a change of the settings came first.
                if (!ReferenceEquals(last, since)) return false;
                if (reading.Songs is not { } songs)
                {
                    last = since with { State = reading.Mark, Outcome = reading.Outcome };
                    return false;
                }
                // After a reading that failed, the last list can lack songs that nobody could tell had come back.
                if (since.Outcome == LazerOutcome.Read && songs.Changed.Count == 0 && songs.Gone.Count == 0)
                {
                    last = since with { State = reading.Mark };
                    return false;
                }
                handed = new Handed(reading, since);
                return true;
            }
        }

        private LazerReading Read(string folder, IReadOnlyDictionary<Guid, string>? known, CancellationToken cancel)
        {
            var clock = Stopwatch.StartNew();
            LazerReading reading = known == null ? reader.Count(folder, cancel) : reader.Read(folder, known, cancel);
            Console.WriteLine(reading.Songs is { } songs
                ? $"[INFO] osu!lazer library: {songs.Total} sets, {songs.Changed.Count} new or changed, {songs.Gone.Count} gone, {songs.LeftOut} left out, in {clock.Elapsed.TotalSeconds:F1} s"
                : $"[WARN] {reading.Problem}");
            // Without a copy the reading knows no state. It is that of now: only a later change is a reason to try again at once.
            if (reading.Mark == null) reading = reading with { Mark = StateOf(folder) };
            lock (sync)
            {
                if (status.Place?.Folder == folder)
                    status = status with { Songs = reading.Songs?.Total ?? status.Songs, Trouble = reading.Songs == null ? reading.Outcome : null };
            }
            ReadDone?.Invoke(reading);
            return reading;
        }

        /// <summary>
        /// Asks for the number of songs of a library that is off. Call it with every frame that shows the number: the watch counts
        /// only while it is wanted, and again after a change.
        /// </summary>
        public void WantCount() => countWanted = true;

        /// <summary>Whether the number was wanted since the last call.</summary>
        internal bool TakeCountWanted()
        {
            bool wanted = countWanted;
            countWanted = false;
            return wanted;
        }

        /// <summary>Counts the songs of the library in <paramref name="folder"/>. It reads the disk.</summary>
        /// <exception cref="OperationCanceledException"><paramref name="cancel"/> ended the reading.</exception>
        internal LazerReading Count(string folder, CancellationToken cancel) => Read(folder, known: null, cancel);

        /// <summary>The state of the database in <paramref name="folder"/>, or null when it cannot be looked at.</summary>
        internal static LazerMark? StateOf(string folder)
        {
            try
            {
                return LiveDatabase.Mark(Path.Combine(folder, LazerLocation.DatabaseName));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
