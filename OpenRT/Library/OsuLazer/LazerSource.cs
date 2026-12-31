using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Library.OsuLazer
{
    /// <summary>
    /// The songs of an osu!lazer library, for one scan. One reading of osu!'s database says which songs are new, changed or gone;
    /// the others are taken as they are remembered. When it cannot be read, the songs listed before stay.
    /// </summary>
    internal sealed class LazerSource : SongSource
    {
        private readonly record struct Song(LazerSongFiles? Files, long Stamp, DateTime Added);

        private readonly LazerLibrary library;
        private readonly IReadOnlyDictionary<string, ChartIndexEntry> known;
        private readonly long? currentOsuReaderKey;
        private readonly Func<CancellationTokenSource> interrupted;
        private readonly ConcurrentDictionary<string, Song> songs = new(StringComparer.Ordinal);
        private volatile bool wasRead;

        /// <param name="root">osu!'s folder, or where it should be.</param>
        /// <param name="currentOsuReaderKey">The active <c>chart_readers</c> key for osu! charts; a song that this reader could not read is not read again until osu! changes it.</param>
        /// <param name="interrupted">Ends a reading that runs; asked anew before each.</param>
        public LazerSource(
            LazerLibrary library, string root, IReadOnlyDictionary<string, ChartIndexEntry> known, long? currentOsuReaderKey, Func<CancellationTokenSource> interrupted)
            : base(root)
        {
            this.library = library;
            this.known = known;
            this.currentOsuReaderKey = currentOsuReaderKey;
            this.interrupted = interrupted;
        }

        /// <summary>
        /// Whether osu!'s database was read and its songs are listed. Until then a song that is not listed is not known to be gone.
        /// </summary>
        public bool WasRead => wasRead;

        public override bool IsAddedFolder => true;

        public override int? SourceKind => LazerSongFiles.SourceKind;

        public override bool ProbeRoot(IReadOnlyDictionary<string, ChartIndexEntry> known) => IsThere(_ => true);

        public override bool IsThere(Func<string, bool> folderIsThere) =>
            library.Look() is { Presence: LazerPresence.Found, Folder: { } folder } && folder == Root;

        public override IEnumerable<string> List(Action<string, FolderSkip>? skipped = null) => List(skipped, () => true);

        public override IEnumerable<string> List(Action<string, FolderSkip>? skipped, Func<bool> goOn)
        {
            // The songs of a library that is away are not listed, as those of a song folder.
            if (!IsThere(_ => true)) yield break;

            var remembered = Remembered();
            var marks = remembered.ToDictionary(song => song.Key, song => LazerSet.StampToHex(song.Value.Entry.Stamp));
            if (ReadWithTurns(marks, goOn) is not var (reading, since)) yield break;

            var listed = new Dictionary<Guid, string>();
            var fresh = new Dictionary<Guid, LazerSongFiles>();
            if (reading.Songs is { } read)
            {
                foreach (LazerSet set in read.Changed)
                {
                    var files = new LazerSongFiles(Root, set);
                    long stamp = LazerSet.StampOf(set.ComputeMark());
                    listed[set.Id] = LazerSet.StampToHex(stamp);
                    songs[files.Place] = new Song(files, stamp, files.AddedUtc);
                    fresh[set.Id] = files;
                }
                var gone = read.Gone.ToHashSet();
                foreach (var (id, mark) in since.Songs)
                {
                    if (gone.Contains(id) || listed.ContainsKey(id)) continue;
                    if (remembered.TryGetValue(id, out var song) && LazerSet.StampToHex(song.Entry.Stamp) == mark) songs[song.Place] = AsRemembered(song.Entry);
                    else if (since.Fresh.TryGetValue(id, out var files)) songs[files.Place] = new Song(fresh[id] = files, LazerSet.StampOf(mark), files.AddedUtc);
                    else continue;
                    listed[id] = mark;
                }
            }
            else
            {
                foreach (var (id, song) in remembered)
                {
                    if (song.Entry.State == StoredSongState.Missing) continue;
                    songs[song.Place] = AsRemembered(song.Entry);
                    listed[id] = LazerSet.StampToHex(song.Entry.Stamp);
                }
            }

            foreach (string place in songs.Keys.Order(StringComparer.Ordinal)) yield return place;
            library.Listed(new LazerLibrary.LastRead(Root, reading.Mark, reading.Outcome, listed, fresh));
            // The scan then takes the source for one that was not listed whole, and no song for gone.
            if (reading.Songs == null) throw new IOException($"osu!lazer: {reading.Outcome}");
            wasRead = true;
        }

        // A play ends the reading, which goes on from its start afterwards; null once the scan is to stop.
        private (LazerReading Reading, LazerLibrary.LastRead Since)? ReadWithTurns(IReadOnlyDictionary<Guid, string> marks, Func<bool> goOn)
        {
            while (goOn())
            {
                using CancellationTokenSource ending = interrupted();
                try
                {
                    return library.ReadFor(Root, marks, ending.Token);
                }
                catch (OperationCanceledException)
                {
                    // Asked again above.
                }
            }
            return null;
        }

        private static Song AsRemembered(ChartIndexEntry entry) =>
            new(entry.StoredFiles, entry.Stamp, new DateTime(Math.Clamp(entry.WriteTicks, 0, DateTime.MaxValue.Ticks), DateTimeKind.Utc));

        // The songs that need no look at osu!'s database: those with their files, and those this reader could not read.
        private Dictionary<Guid, (string Place, ChartIndexEntry Entry)> Remembered()
        {
            var songs = new Dictionary<Guid, (string, ChartIndexEntry)>();
            foreach (var (place, entry) in known)
            {
                if (entry.SourceKind != LazerSongFiles.SourceKind || entry.Stamp == 0) continue;
                if (entry.StoredFiles == null && (!currentOsuReaderKey.HasValue || entry.ReaderKey != currentOsuReaderKey.Value)) continue;
                if (LazerSongFiles.IdOf(place) is { } id && LazerSongFiles.PlaceOf(Root, id) == place) songs[id] = (place, entry);
            }
            return songs;
        }

        public override FoundSong? Look(string path) =>
            songs.TryGetValue(path, out Song song) ? new FoundSong(0, 0, song.Stamp, song.Added, IsFolder: true, Format: ChartReading.FormatOsu) : null;

        public override BeatmapSet? Read(string path) =>
            songs[path].Files is { } files ? ExternalFolderChartSource.LoadStored(files, loadNotes: false) : null;

        public override IEnumerable<string> ChartFiles(string path) => songs[path].Files?.ChartPaths() ?? [];

        // Its place says nothing to a player.
        public override string NameOf(string path, BeatmapSet? read) => read?.Meta.SongName ?? "";
    }
}
