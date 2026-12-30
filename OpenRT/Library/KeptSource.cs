using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Library
{
    /// <summary>
    /// A place as the last scan left it, for a scan that looks at another one: its songs are listed and taken without asking the
    /// disk.
    /// </summary>
    internal sealed class KeptSource : SongSource
    {
        private readonly SongSource place;
        private readonly IReadOnlyDictionary<string, FoundSong> songs;

        /// <param name="notSearched">How many folders inside the place that scan left out.</param>
        public KeptSource(SongSource place, IReadOnlyDictionary<string, FoundSong> songs, int notSearched) : base(place.Root)
        {
            NotSearched = notSearched;
            this.place = place is KeptSource kept ? kept.place : place;
            this.songs = songs;
        }

        public int NotSearched { get; }

        public override bool IsAddedFolder => place.IsAddedFolder;

        public override int? SourceKind => place.SourceKind;

        public override bool ProbeRoot(IReadOnlyDictionary<string, ChartIndexEntry> known) => true;

        public override bool IsThere(Func<string, bool> folderIsThere) => place.IsThere(folderIsThere);

        public override IEnumerable<string> List(Action<string, FolderSkip>? skipped = null) => songs.Keys.Order(StringComparer.Ordinal);

        public override FoundSong? Look(string path) => songs[path];

        public override BeatmapSet? Read(string path) => place.Read(path);

        public override IEnumerable<string> ChartFiles(string path) => place.ChartFiles(path);

        public override string NameOf(string path, BeatmapSet? read) => place.NameOf(path, read);
    }
}
