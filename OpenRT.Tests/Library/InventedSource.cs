using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Library;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// A song folder that is not on any disk: invented songs of several charts, listed and read with the delays of a slow
    /// drive.
    /// </summary>
    internal sealed class InventedSource : SongSource
    {
        private const int SongsPerListing = 100;

        private readonly int songs;
        private readonly int charts;

        public InventedSource(int songs, int charts, string name = "invented-pack")
            : base(Path.Combine(Path.GetTempPath(), name))
        {
            this.songs = songs;
            this.charts = charts;
        }

        /// <summary>The wait before every hundred songs listed.</summary>
        public TimeSpan ListDelay { get; init; }

        /// <summary>The wait before a song is read.</summary>
        public TimeSpan ReadDelay { get; init; }

        /// <summary>Called with a song's number before it is read.</summary>
        public Action<int>? Reading { get; init; }

        /// <summary>The write time and set key of a song; by default each has its own key.</summary>
        public Func<int, (string SetKey, DateTime Written)>? Copy { get; init; }

        public override bool IsAddedFolder => true;

        public override bool ProbeRoot(IReadOnlyDictionary<string, ChartIndexEntry> known) => true;

        public override IEnumerable<string> List(Action<string, FolderSkip>? skipped = null)
        {
            for (int i = 0; i < songs; i++)
            {
                if (i % SongsPerListing == 0) Thread.Sleep(ListDelay);
                yield return Path.Combine(Root, $"song-{i:D5}");
            }
        }

        public override FoundSong? Look(string path) => new FoundSong(0, 0, 1L, Named(NumberOf(path)).Written, IsFolder: true, Format: ChartReading.FormatOsu);

        public override BeatmapSet? Read(string path)
        {
            int number = NumberOf(path);
            Reading?.Invoke(number);
            Thread.Sleep(ReadDelay);
            var set = new BeatmapSet
            {
                Meta = new BeatmapMeta { SongName = $"Invented Song {number:D5}", ArtistName = "Nobody", Mapper = "Nobody", Bpm = 120 },
                SetKey = Named(number).SetKey,
                SourceKind = ExternalFolderChartSource.ExternalSourceKind,
                FolderPath = path
            };
            for (int i = 0; i < charts; i++)
            {
                set.Difficulties.Add(new BeatmapDifficulty
                {
                    ParentSet = set,
                    Name = $"Level {i}",
                    Mode = GameMode.Vsrg,
                    KeyCount = 9,
                    ChartHash = ChartReading.Sha256Of(Encoding.UTF8.GetBytes($"invented-{number}-{i}")),
                    NoteCount = 100,
                    IsLoaded = true
                });
            }
            return set;
        }

        public override IEnumerable<string> ChartFiles(string path) => Array.Empty<string>();

        private (string SetKey, DateTime Written) Named(int number) =>
            Copy?.Invoke(number) ?? ($"invented-{number:D5}", new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        private static int NumberOf(string path) => int.Parse(path.AsSpan(path.Length - 5), System.Globalization.CultureInfo.InvariantCulture);
    }
}
