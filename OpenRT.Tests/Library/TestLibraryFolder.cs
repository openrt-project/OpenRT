using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Library;
using OpenRT.Storage;

namespace OpenRT.Tests.Library
{
    /// <summary>A data folder of made-up songs of every kind the library reads.</summary>
    internal sealed class TestLibraryFolder : IDisposable
    {
        public TestLibraryFolder()
        {
            Root = Path.Combine(Path.GetTempPath(), "openrt-song-library-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Beatmaps);
            Directory.CreateDirectory(External);
            File.WriteAllText(Path.Combine(Root, ChartLibrary.SettingsFileName),
                "{ \"externalFolders\": [ \"external\" ] }");
        }

        public string Root { get; }
        public string Beatmaps => ChartLibrary.ImportDirectory(Root);
        public string External => Path.Combine(Root, "external");
        public string Extracted => ChartLibrary.SongsDirectory(Root);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            // A scan the game left behind can still hold a file for a moment.
            WindowsFileLock.Retry(() =>
            {
                if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
            });
        }

        /// <summary>The songs of a data folder, read without leaving anything in it.</summary>
        public static List<BeatmapSet> Read(string root, IProgress<(int Done, int Total)>? progress = null)
        {
            using var database = OpenRtDatabase.Open(root, writable: false);
            return ChartLibrary.LoadAll(root, new LibraryStore(database), progress);
        }

        private static void Write(string path, string text) => File.WriteAllText(path, text, new UTF8Encoding(false));

        private static string Zip(string path, params (string Name, string Text)[] entries)
        {
            if (File.Exists(path)) File.Delete(path);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (name, text) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
            return path;
        }

        private static string Difficulty(int firstNote) =>
            "{ \"name\": \"Hard\", \"overallDifficulty\": 7, \"starRating\": 4.5, \"notes\": [ "
            + $"{{ \"key\": \"a\", \"time\": {firstNote}, \"type\": \"tap\" }}, {{ \"key\": \"s\", \"time\": {firstNote + 500}, \"type\": \"tap\" }} ] }}";

        private static string Meta(string title, string mapsetId) =>
            $"{{ \"mapsetId\": \"{mapsetId}\", \"songName\": \"{title}\", \"artistName\": \"Artist\", \"audioFile\": \"audio.mp3\", "
            + "\"backgroundFiles\": [\"bg.jpg\"], \"videoFile\": \"clip.mp4\", \"timingPoints\": [ { \"time\": 0.5, \"bpm\": 150 } ] }";

        public string Rtm(string name, string title, int firstNote = 1000, string mapsetId = "") => Zip(
            Path.Combine(Beatmaps, name + ".rtm"),
            ("meta.json", Meta(title, mapsetId)), ("song-Hard.rtm.json", Difficulty(firstNote)), ("audio.mp3", "a"), ("bg.jpg", "b"));

        private static string Osu(string title, string version, int firstNote) =>
            "osu file format v14\n\n[General]\nAudioFilename: audio.ogg\nMode: 3\n\n[Metadata]\n"
            + $"Title:{title}\nArtist:Artist\nCreator:Mapper\nVersion:{version}\n\n[Difficulty]\nCircleSize:4\nOverallDifficulty:8\n\n"
            + "[Events]\n0,0,\"art/bg.png\",0,0\n\n[TimingPoints]\n0,500,4,2,0,100,1,0\n\n[HitObjects]\n"
            + $"64,192,{firstNote},1,0,0:0:0:0:\n192,192,{firstNote + 400},1,0,0:0:0:0:\n";

        public string Osz(string name, string title) => Zip(
            Path.Combine(Beatmaps, name + ".osz"),
            ("Hard.osu", Osu(title, "Hard", 1100)), ("audio.ogg", "a"), ("art/bg.png", "b"));

        public string Ortm(string name, string title)
        {
            string path = Path.Combine(Beatmaps, name + ".ortm");
            var map = new OrtmMap
            {
                Title = title,
                Artist = "Artist",
                Mapper = "Mapper",
                Audio = "audio.ogg",
                TimingPoints = new List<OrtmTimingPoint> { new() { TimeTicks = 0L, Bpm = 120.0 } },
                Charts = new List<OrtmChart>
                {
                    new()
                    {
                        Name = "Normal",
                        Notes = new List<OrtmNote> { new(12_000_000L, FormatKeys.FromRhythmTyper("a"), OrtmNoteKind.Tap) }
                    }
                }
            };
            using var assets = PackageArchive.Create();
            assets.SetEntry("audio.ogg", new byte[] { 1 });
            OrtmPackage.Write(path, map, assets);
            return path;
        }

        public string OsuFolder(string name, string title, int firstNote = 1000)
        {
            string folder = Path.Combine(External, name);
            Directory.CreateDirectory(Path.Combine(folder, "art"));
            Write(Path.Combine(folder, "Hard.osu"), Osu(title, "Hard", firstNote));
            Write(Path.Combine(folder, "Insane.osu"), Osu(title, "Insane", firstNote + 30));
            Write(Path.Combine(folder, "audio.ogg"), "a");
            Write(Path.Combine(folder, "art", "bg.png"), "b");
            return folder;
        }

        public string BmsFolder(string name, string title)
        {
            string folder = Path.Combine(External, name);
            Directory.CreateDirectory(folder);
            Write(Path.Combine(folder, "chart.bms"),
                $"#PLAYER 1\n#TITLE {title}\n#BPM 120\n#WAV01 s.wav\n#00101:01000000\n#00111:00010000\n#00212:00000100\n");
            Write(Path.Combine(folder, "s.wav"), "a");
            return folder;
        }

        public string StepFolder(string name, string title)
        {
            string folder = Path.Combine(External, name);
            Directory.CreateDirectory(folder);
            Write(Path.Combine(folder, "song.sm"),
                $"#TITLE:{title};\n#ARTIST:Artist;\n#MUSIC:audio.ogg;\n#BPMS:0.000=120.000;\n#NOTES:\n     dance-single:\n     :\n     Hard:\n     8:\n     0,0,0,0,0:\n1000\n0100\n0010\n0001\n;\n");
            Write(Path.Combine(folder, "audio.ogg"), "a");
            return folder;
        }

        public string ExtractedFolder(string name, string title)
        {
            string folder = Path.Combine(Extracted, name);
            Directory.CreateDirectory(folder);
            Write(Path.Combine(folder, "meta.json"), Meta(title, ""));
            Write(Path.Combine(folder, "song-Hard.rtm.json"), Difficulty(1300));
            foreach (string asset in new[] { "audio.mp3", "bg.jpg", "clip.mp4" })
                Write(Path.Combine(folder, asset), "x");
            return folder;
        }

        public void OneOfEveryKind()
        {
            Rtm("typed", "Typed");
            Ortm("packed", "Packed");
            Osz("zipped", "Zipped");
            ExtractedFolder("unpacked", "Unpacked");
            OsuFolder("mania", "Mania");
            BmsFolder("measures", "Measures");
        }

        /// <summary>Loads the library and reports the paths of the songs it had to read.</summary>
        public List<BeatmapSet> Load(out List<string> read, Func<string, ChartReaderSpec>? readerSpecs = null)
        {
            var paths = new List<string>();
            using var database = OpenRtDatabase.Open(Root);
            using var library = readerSpecs == null
                ? new SongLibrary(Root, new LibraryStore(database)) { Reading = paths.Add }
                : new SongLibrary(Root, new LibraryStore(database)) { Reading = paths.Add, ReaderSpecs = readerSpecs };
            var sets = library.Load();
            read = paths;
            return sets;
        }

        /// <summary>Everything the game takes from a set of the list, as one line.</summary>
        public static string Describe(BeatmapSet set) => string.Join("|",
            set.SetKey, set.Meta.SongName, set.Meta.ArtistName, set.Meta.Mapper, set.Meta.Bpm, set.Meta.VideoFile,
            set.SourceKind, set.ArchivePath, set.FolderPath, set.HasStoryboard, set.AudioIsKeySound,
            set.AudioFilePath, set.BackgroundFilePath, set.VideoFilePath, set.AudioEntryName, set.BackgroundEntryName,
            string.Join(";", set.TimingPoints.Select(t => $"{t.Time.Ticks},{t.Bpm}")),
            string.Join(";", set.Difficulties.Select(d => string.Join(",",
                d.Name, d.ChartHash, d.FirstTicks, d.RatingHash, d.EntryName, d.DiffId, d.Mode, d.KeyCount, d.ScratchMask,
                d.NoteCount, d.TapCount, d.HoldCount, d.Length.Ticks, d.OverallDifficulty, d.StarRating,
                d.BackgroundFilePath, d.BackgroundEntryName))));

        public T Query<T>(string sql)
        {
            using var database = OpenRtDatabase.Open(Root);
            using var connection = database.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            object? value = command.ExecuteScalar();
            Assert.That(value, Is.Not.Null, sql);
            return (T)Convert.ChangeType(value!, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
