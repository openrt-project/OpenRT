using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using OpenRT.Beatmaps;
using OpenRT.Library;

namespace OpenRT.Formats.Importers
{
    /// <summary>
    /// Imports measure-based key-sounded chart files (<c>.bms</c>, <c>.bme</c>, <c>.bml</c>, <c>.pms</c>)
    /// and folders into OpenRT's canonical <see cref="OrtmMap"/> model and <c>.ortm</c> packages.
    /// Supports 5K+1 (<c>KeyCount=6, ScratchMask=1</c>), 7K+1 (<c>KeyCount=8, ScratchMask=1</c>), both of them for two
    /// players with a scratch at each edge (10K+2 and 14K+2), 9K (<c>KeyCount=9, ScratchMask=0</c>) and 18K.
    /// A chart's identity is made from that chart alone, so it is the same whichever charts share its folder.
    ///
    /// The format has no music file: a song is the <c>#WAV</c> sounds its objects name, so each note keeps its sound and
    /// the background channel keeps every one with its time. The exception is a set whose every sounding chart is one
    /// file placed at the very start under silent notes; that file is its music, and the folder's audio stands for it
    /// when no file has its name.
    ///
    /// As in other BMS players, invisible notes (channels 3x and 4x) only choose what an empty press sounds like and are
    /// never heard by themselves, so they are not read, and neither is a <c>#LNOBJ</c> marker's own sound or a mine's
    /// value. A note left out because the layout has no lane for its channel is still part of the song, so its sound
    /// plays in the background at its time, as those players do with a note that a long note covers.
    /// </summary>
    public sealed class MeasureChartImporter : IChartImporter
    {
        public const string BmsExtension = ".bms";
        public const string BmeExtension = ".bme";
        public const string BmlExtension = ".bml";
        public const string PmsExtension = ".pms";

        private static readonly string[] Extensions = { BmsExtension, BmeExtension, BmlExtension, PmsExtension };

        // Placing a note walks the stops before it, so the two counts multiply. This many steps take a few seconds.
        private const long MaxStopSteps = 2_000_000_000;

        // A note is made of two objects in lanes at most, the two ends of a long note or a note and its #LNOBJ marker, so a
        // chart with more objects than this has more notes than a map can hold.
        private const int MaxLaneObjects = 2 * OrtmPackage.MaxNotesPerChart;

        private readonly Func<string, IEnumerable<FileSystemInfo>>? listFolder;

        /// <param name="listFolder">Lists the entries of one song folder; null reads the disk.</param>
        public MeasureChartImporter(Func<string, IEnumerable<FileSystemInfo>>? listFolder = null)
        {
            this.listFolder = listFolder;
        }

        public string FormatId => "measure";

        public IReadOnlyCollection<string> SupportedExtensions => Extensions;

        public bool CanImportFile(string filePath) => !string.IsNullOrWhiteSpace(filePath) && Reads(filePath);

        public bool Reads(string fileName)
        {
            string ext = Path.GetExtension(fileName);
            for (int i = 0; i < Extensions.Length; i++)
            {
                if (string.Equals(ext, Extensions[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public bool CanImportDirectory(string directoryPath)
        {
            if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
                return false;
            return Directory.EnumerateFiles(directoryPath).Any(CanImportFile);
        }

        public ChartImportResult ImportFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return ChartImportResult.Failure("ERR_IMPORT_SOURCE_MISSING", $"Chart file '{filePath}' does not exist.", FormatId);
            if (!CanImportFile(filePath))
                return ChartImportResult.Failure("ERR_IMPORT_FORMAT_UNSUPPORTED", $"Unsupported file extension '{Path.GetExtension(filePath)}'.", FormatId);

            string fullPath = Path.GetFullPath(filePath);
            string baseDir = Path.GetDirectoryName(fullPath) ?? "";
            using var files = SongFiles.OpenFolder(baseDir, listFolder);
            return ChartImportUtilities.OnDisk(Read(files, new[] { Path.GetFileName(fullPath) }, default), baseDir);
        }

        public ChartImportResult ImportDirectory(string directoryPath)
        {
            if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
                return ChartImportResult.Failure("ERR_IMPORT_SOURCE_MISSING", $"Chart directory '{directoryPath}' does not exist.", FormatId);

            string fullDir = Path.GetFullPath(directoryPath);
            using var files = SongFiles.OpenFolder(fullDir, listFolder);
            if (!files.Names.Any(Reads))
                return ChartImportResult.Failure("ERR_IMPORT_NO_SUPPORTED_CHARTS", $"No .bms/.bme/.bml/.pms charts found in '{fullDir}'.", FormatId);

            return ChartImportUtilities.OnDisk(ReadSong(files), fullDir);
        }

        public ChartImportResult ReadSong(ISongFiles files, CancellationToken stop = default)
        {
            ArgumentNullException.ThrowIfNull(files);
            var charts = files.Names
                .Where(Reads)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(name => name, StringComparer.Ordinal)
                .ToList();
            if (charts.Count == 0)
                return ChartImportResult.Failure("ERR_IMPORT_NO_SUPPORTED_CHARTS", $"No .bms/.bme/.bml/.pms charts found in '{files.Name}'.", FormatId);

            return Read(files, charts, stop);
        }

        public ChartImportResult ConvertToOrtm(string sourcePath, string outputOrtmPath)
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
                return ChartImportResult.Failure("ERR_IMPORT_SOURCE_MISSING", "Source path cannot be empty.", FormatId);

            ChartImportResult imported = Directory.Exists(sourcePath)
                ? ImportDirectory(sourcePath)
                : ImportFile(sourcePath);

            return ChartImportUtilities.WriteDiskImportToOrtm(imported, outputOrtmPath, FormatId);
        }

        private ChartImportResult Read(ISongFiles files, IReadOnlyList<string> charts, CancellationToken stop)
        {
            var warnings = new List<OrtmDiagnostic>();
            // Own is the chart as earlier builds read it, with the identity its own tempos gave it, when that was another.
            var playable = new List<(ParsedMeasureChart Parsed, OrtmChart Chart, (ParsedMeasureChart Parsed, OrtmChart Chart)? Own)>();
            // The timing of the folder's first readable chart, playable or not: earlier builds hashed every chart of a
            // folder against it, and plays saved by them carry those hashes.
            List<OrtmTimingPoint>? firstFileTiming = null;

            foreach (string file in charts)
            {
                stop.ThrowIfCancellationRequested();
                try
                {
                    bool isPms = string.Equals(Path.GetExtension(file), PmsExtension, StringComparison.OrdinalIgnoreCase);
                    bool isBme = string.Equals(Path.GetExtension(file), BmeExtension, StringComparison.OrdinalIgnoreCase);
                    var chartFile = files.Find(file) ?? throw new FileNotFoundException($"'{file}' is not a file of the song.");
                    string content = ChartText.Decode(ChartImportUtilities.ReadChartBytes(chartFile));
                    string fallbackName = Path.GetFileNameWithoutExtension(file);
                    var parsed = ParseMeasureText(content, fallbackName, isPms, isBme, earlierReading: false);
                    var earlier = parsed.MayHaveBeenReadOtherwise ? ReadAsEarlier(content, fallbackName, isPms, isBme) : null;
                    firstFileTiming ??= earlier?.Parsed.TimingPoints ?? parsed.TimingPoints;

                    var chart = ToChart(parsed);
                    playable.Add((parsed, chart, earlier?.Chart.ChartHash == chart.ChartHash ? null : earlier));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    Skip(warnings, "ERR_IMPORT_FILE_UNREADABLE", "This chart file couldn't be read.", files, file, ex.Message);
                }
                catch (Exception ex) when (ex is InvalidDataException || ex is OverflowException)
                {
                    Skip(warnings, "ERR_IMPORT_CHART_INVALID", "This chart is too big or damaged to play.", files, file, ex.Message);
                }
            }

            if (playable.Count == 0)
            {
                var reason = warnings.FirstOrDefault()
                    ?? new OrtmDiagnostic("ERR_IMPORT_NO_SUPPORTED_CHARTS", "No readable measure charts found.");
                return ChartImportResult.Failure(reason.Code, reason.Message, FormatId, warnings);
            }

            var primary = playable[0].Parsed;
            var assetPaths = new Dictionary<string, string>(StringComparer.Ordinal);
            string? resolvedAudio = ResolveChartAudio(primary, files)
                ?? files.FirstWithExtensions(ChartImportUtilities.AudioExtensions);
            string audioEntryName = resolvedAudio != null
                ? ChartImportUtilities.SanitizeRelativeEntryName(Path.GetFileName(resolvedAudio)) ?? "audio.ogg"
                : "audio.ogg";
            if (resolvedAudio != null)
                assetPaths[audioEntryName] = resolvedAudio;

            var tags = new List<string>();
            if (!string.IsNullOrWhiteSpace(primary.Genre))
                tags.Add(primary.Genre);

            var map = new OrtmMap
            {
                Title = !string.IsNullOrWhiteSpace(primary.Title) ? primary.Title : primary.FallbackName,
                Artist = !string.IsNullOrWhiteSpace(primary.Artist) ? primary.Artist : "Unknown Artist",
                Mapper = !string.IsNullOrWhiteSpace(primary.Artist) ? primary.Artist : "Unknown Mapper",
                Tags = tags,
                Audio = audioEntryName
            };

            // A set has one music file for all its charts, so it is the music of a chart with sounds only when every such
            // chart is that one song. A song whose file is not found under its name is still the one song, and takes what
            // the folder has.
            var sounding = playable.Where(p => p.Parsed.Sounds.Count > 0).ToList();
            bool oneSong = sounding.Count > 0 && resolvedAudio != null
                && sounding.All(p => p.Parsed.SongFile is { } song && (files.FindAudio(song)?.Name ?? resolvedAudio) == resolvedAudio);

            map.TimingPoints = new List<OrtmTimingPoint>(primary.TimingPoints);
            var addedBackgrounds = new HashSet<string>(StringComparer.Ordinal);
            var earlierHashes = new List<string?>(playable.Count);

            foreach (var (parsed, chart, own) in playable)
            {
                string? resolvedBg = ResolveChartBackground(parsed, files);
                string? rawBgName = parsed.StageFile ?? parsed.Banner ?? parsed.BackBmp;
                string? safeBg = ChartImportUtilities.SanitizeRelativeEntryName(rawBgName)
                    ?? (resolvedBg != null ? ChartImportUtilities.SanitizeRelativeEntryName(Path.GetFileName(resolvedBg)) : null);
                if (safeBg != null)
                {
                    chart.Background = safeBg;
                    if (resolvedBg != null)
                        assetPaths[safeBg] = resolvedBg;
                    if (addedBackgrounds.Add(safeBg))
                        map.Backgrounds.Add(safeBg);
                }

                // Plays of a chart that is read another way were saved by the identity it had by its own tempos; the one
                // against the folder's first chart is older still, and a chart has room for one.
                string? earlier = own?.Chart.ChartHash;
                if (earlier == null && firstFileTiming != null && !ChartImportUtilities.TimingPointsEqual(firstFileTiming, parsed.TimingPoints))
                {
                    chart.Play.TimingPoints = parsed.TimingPoints;
                    earlier = ChartIdentity.ComputeFromModel(firstFileTiming, chart.Play);
                }
                earlierHashes.Add(earlier);

                Complete(chart, parsed);
                if (own is { } was)
                {
                    was.Chart.Background = chart.Background;
                    Complete(was.Chart, was.Parsed);
                }
                map.Charts.Add(chart);
            }

            if (map.Backgrounds.Count == 0)
            {
                string? fallbackBg = files.FirstWithExtensions(ChartImportUtilities.ImageExtensions);
                string? safeBg = fallbackBg != null ? ChartImportUtilities.SanitizeRelativeEntryName(Path.GetFileName(fallbackBg)) : null;
                if (fallbackBg != null && safeBg != null)
                {
                    map.Backgrounds.Add(safeBg);
                    assetPaths[safeBg] = fallbackBg;
                }
            }

            // What a chart takes from its set, once its identity is made: a map holds one timing list, and a chart that
            // differs from it keeps its own.
            void Complete(OrtmChart chart, ParsedMeasureChart parsed)
            {
                chart.Play.TimingPoints = OwnTiming(map.TimingPoints, parsed.TimingPoints);
                // The song file is the music, so it is not a sound to play over itself.
                if (oneSong) return;
                chart.Sounds = parsed.Sounds;
                chart.BackgroundSounds = parsed.BackgroundSounds;
                chart.PlaysNoMusic = parsed.Sounds.Count > 0;
            }

            return new ChartImportResult(map, assetPaths, warnings, Array.Empty<OrtmDiagnostic>(), FormatId)
            {
                EarlierChartHashes = earlierHashes,
                EarlierCharts = playable.Select(p => p.Own?.Chart).ToList(),
                AudioIsKeySound = resolvedAudio != null && !IsSongRecording(primary, files, resolvedAudio)
            };
        }

        private static OrtmChart ToChart(ParsedMeasureChart parsed)
        {
            var chart = new OrtmChart
            {
                Name = parsed.ChartName,
                OverallDifficulty = parsed.OverallDifficulty,
                Mode = GameMode.Vsrg,
                KeyCount = parsed.KeyCount,
                ScratchMask = parsed.ScratchMask,
                TwoHalves = parsed.TwoHalves,
                Notes = parsed.Notes,
                ScrollVelocities = parsed.ScrollVelocities,
                BeatAnchors = parsed.BeatAnchors
            };
            chart.ChartHash = ChartIdentity.ComputeFromModel(parsed.TimingPoints, chart.Play);
            return chart;
        }

        // The chart as earlier builds read it, or null when they could not.
        private static (ParsedMeasureChart Parsed, OrtmChart Chart)? ReadAsEarlier(string content, string fallbackName, bool isPms, bool isBme)
        {
            try
            {
                var parsed = ParseMeasureText(content, fallbackName, isPms, isBme, earlierReading: true);
                return (parsed, ToChart(parsed));
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is OverflowException)
            {
                return null;
            }
        }

        // The format has no notion of a song file: everything heard is a sound the chart places. A recording of the whole
        // song is the one case where the background channel places a single sound, once. Several events there, or none,
        // mean the chosen file is one piece of the song (a drum hit, a phrase), whatever its name or size.
        private static bool IsSongRecording(ParsedMeasureChart chart, ISongFiles files, string audioName) =>
            chart.BgmWavIds.Count == 1
            && chart.Wavs.TryGetValue(chart.BgmWavIds[0], out string? wavName)
            && string.Equals(files.FindAudio(wavName)?.Name, audioName, StringComparison.Ordinal);

        private static void Skip(List<OrtmDiagnostic> warnings, string code, string message, ISongFiles files, string file, string detail)
        {
            Console.WriteLine($"[WARN] {code}: {files.Name}/{file}: {detail}");
            warnings.Add(new OrtmDiagnostic(code, message, Path.GetFileName(file)));
        }

        private static List<OrtmTimingPoint>? OwnTiming(IReadOnlyList<OrtmTimingPoint> shared, List<OrtmTimingPoint> own) =>
            ChartImportUtilities.TimingPointsEqual(shared, own) ? null : new List<OrtmTimingPoint>(own);

        private static string? ResolveChartAudio(ParsedMeasureChart chart, ISongFiles files)
        {
            foreach (string id in chart.BgmWavIds)
            {
                if (chart.Wavs.TryGetValue(id, out string? wavName))
                {
                    string? found = files.FindAudio(wavName)?.Name;
                    if (found != null) return found;
                }
            }
            foreach (var kv in chart.Wavs.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                string? found = files.FindAudio(kv.Value)?.Name;
                if (found != null) return found;
            }
            return null;
        }

        private static string? ResolveChartBackground(ParsedMeasureChart chart, ISongFiles files)
        {
            foreach (string? candidate in new[] { chart.StageFile, chart.Banner, chart.BackBmp })
            {
                if (!string.IsNullOrWhiteSpace(candidate))
                {
                    string? resolved = files.Find(candidate)?.Name;
                    if (resolved != null) return resolved;
                }
            }
            foreach (var kv in chart.Bmps.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                string? resolved = files.Find(kv.Value)?.Name;
                if (resolved != null) return resolved;
            }
            return null;
        }

        private sealed class ParsedMeasureChart
        {
            public string FallbackName { get; set; } = "Normal";
            public string ChartName { get; set; } = "Normal";
            public string Title { get; set; } = "";
            public string Subtitle { get; set; } = "";
            public string Artist { get; set; } = "";
            public string Genre { get; set; } = "";
            public string? StageFile { get; set; }
            public string? Banner { get; set; }
            public string? BackBmp { get; set; }
            public double OverallDifficulty { get; set; } = 5.5;
            public int KeyCount { get; set; } = 8;
            public ulong ScratchMask { get; set; } = 1UL;
            public bool TwoHalves { get; set; }
            public Dictionary<string, string> Wavs { get; } = new(StringComparer.Ordinal);
            public Dictionary<string, string> Bmps { get; } = new(StringComparer.Ordinal);
            public List<string> BgmWavIds { get; } = new();
            public List<OrtmTimingPoint> TimingPoints { get; set; } = new();
            public List<OrtmScrollVelocity> ScrollVelocities { get; set; } = new();
            public IReadOnlyList<BeatAnchor> BeatAnchors { get; set; } = Array.Empty<BeatAnchor>();
            public List<OrtmNote> Notes { get; set; } = new();

            // The #WAV lines as the chart writes their ids, which in base 62 tell two cases apart.
            public List<(string Id, string File)> SoundDefinitions { get; } = new();

            // The #BPMxx, #STOPxx and #LNOBJ ids as the chart writes them, in its order. Whether two cases are one id is
            // known only once every line is read, since #BASE may come after them.
            public List<(string Id, double Bpm)> TempoDefinitions { get; } = new();
            public List<(string Id, double Units)> StopDefinitions { get; } = new();
            public List<string> LongNoteEndIds { get; } = new();
            public bool Base62 { get; set; }
            public int? Rank { get; set; }

            /// <summary>
            /// Whether 0.1.0-alpha.1 and builds before it may have read the chart another way, and so given it another
            /// identity.
            /// </summary>
            public bool MayHaveBeenReadOtherwise => Base62 || Rank == 4;

            public double? VolumeWav { get; set; }
            public IReadOnlyList<ChartSound> Sounds { get; set; } = Array.Empty<ChartSound>();
            public IReadOnlyList<BackgroundSound> BackgroundSounds { get; set; } = Array.Empty<BackgroundSound>();

            /// <summary>The file of a chart that is one sound at the very start under silent notes, else null.</summary>
            public string? SongFile =>
                Sounds.Count == 1 && BackgroundSounds.Count == 1 && BackgroundSounds[0].TimeTicks == 0
                && Notes.TrueForAll(note => note.Sound == null)
                    ? Sounds[0].Name
                    : null;
        }

        private readonly record struct RawChannelLine(int Measure, string Channel, string Data);

        // With earlierReading, a chart is read as 0.1.0-alpha.1 read it: tempo, stop and #LNOBJ ids that differ only in case
        // are one id in every chart, and #RANK 4 has the difficulty of #RANK 2.
        private static ParsedMeasureChart ParseMeasureText(string content, string fallbackName, bool isPms, bool isBme, bool earlierReading)
        {
            var chart = new ParsedMeasureChart { FallbackName = string.IsNullOrWhiteSpace(fallbackName) ? "Normal" : fallbackName };
            double initialBpm = 130.0;
            int? difficultyCode = null;
            string playLevel = "";
            var measureLengths = new Dictionary<int, double>();
            var dataLines = new List<RawChannelLine>();

            var branches = new MeasureBranches();

            using var reader = new StringReader(content);
            string? rawLine;
            while ((rawLine = reader.ReadLine()) != null)
            {
                string line = rawLine.Trim();
                if (line.Length < 2 || line[0] != '#')
                    continue;

                if (branches.TryConsume(line))
                    continue;
                if (!branches.IsActive)
                    continue;

                if (TryParseChannelLine(line, out int measure, out string channel, out string data))
                {
                    if (channel == "02")
                    {
                        if (double.TryParse(data.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double mLen)
                            && double.IsFinite(mLen) && mLen > 0.0 && mLen <= 1024.0)
                            measureLengths[measure] = mLen;
                    }
                    else
                    {
                        dataLines.Add(new RawChannelLine(measure, channel, data.Trim()));
                    }
                    continue;
                }

                ParseHeaderDirective(line, chart, ref initialBpm, ref difficultyCode, ref playLevel);
            }

            if (chart.Rank is { } rank)
                chart.OverallDifficulty = MapRankToOverallDifficulty(earlierReading && rank == 4 ? 2 : rank);

            chart.ChartName = ResolveMeasureChartName(chart.Subtitle, difficultyCode, playLevel, chart.FallbackName);

            int maxMeasure = 0;
            foreach (var m in measureLengths.Keys) if (m > maxMeasure) maxMeasure = m;
            foreach (var dl in dataLines) if (dl.Measure > maxMeasure) maxMeasure = dl.Measure;

            double[] measureStartBeats = new double[maxMeasure + 2];
            for (int m = 0; m <= maxMeasure; m++)
            {
                double length = measureLengths.TryGetValue(m, out double l) ? l : 1.0;
                measureStartBeats[m + 1] = measureStartBeats[m] + (4.0 * length);
            }

            var lanes = MeasureLanes.Read(dataLines.Select(d => (d.Channel, d.Data)).ToList(), isPms, isBme);
            chart.KeyCount = lanes.KeyCount;
            chart.ScratchMask = lanes.ScratchMask;
            chart.TwoHalves = lanes.TwoHalves;

            // Only a base 62 chart tells two cases of an id apart.
            var ids = chart.Base62 && !earlierReading ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
            var extendedBpms = new Dictionary<string, double>(ids);
            foreach (var (id, bpm) in chart.TempoDefinitions) extendedBpms[id] = bpm;
            var stopDefs = new Dictionary<string, double>(ids);
            foreach (var (id, units) in chart.StopDefinitions) stopDefs[id] = units;
            var lnObjIds = new HashSet<string>(chart.LongNoteEndIds, ids);

            BuildTimelineAndNotes(chart, initialBpm, extendedBpms, stopDefs, lnObjIds, measureStartBeats, dataLines, lanes);
            return chart;
        }

        private static bool TryParseChannelLine(string line, out int measure, out string channel, out string data)
        {
            measure = 0;
            channel = "";
            data = "";
            if (line.Length < 7 || line[6] != ':')
                return false;
            if (!char.IsAsciiDigit(line[1]) || !char.IsAsciiDigit(line[2]) || !char.IsAsciiDigit(line[3]))
                return false;
            if (!char.IsAsciiLetterOrDigit(line[4]) || !char.IsAsciiLetterOrDigit(line[5]))
                return false;

            measure = (line[1] - '0') * 100 + (line[2] - '0') * 10 + (line[3] - '0');
            channel = line.Substring(4, 2).ToUpperInvariant();
            data = line[7..];
            return true;
        }

        private static void ParseHeaderDirective(
            string line,
            ParsedMeasureChart chart,
            ref double initialBpm,
            ref int? difficultyCode,
            ref string playLevel)
        {
            int sep = line.IndexOfAny(new[] { ' ', '\t', ':' });
            if (sep <= 1) return;
            string cmd = line[1..sep].ToUpperInvariant();
            string val = line[(sep + 1)..].Trim();
            if (val.Length == 0) return;

            if (cmd.Length == 5 && cmd.StartsWith("BPM", StringComparison.Ordinal))
            {
                if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double extBpm)
                    && double.IsFinite(extBpm) && extBpm > 0.0)
                    chart.TempoDefinitions.Add((line.Substring(4, 2), extBpm));
                return;
            }
            if (cmd.Length == 6 && cmd.StartsWith("STOP", StringComparison.Ordinal))
            {
                if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double stopVal)
                    && double.IsFinite(stopVal) && stopVal > 0.0)
                    chart.StopDefinitions.Add((line.Substring(5, 2), stopVal));
                return;
            }
            if (cmd.Length == 5 && cmd.StartsWith("WAV", StringComparison.Ordinal))
            {
                chart.Wavs[cmd[3..]] = val;
                chart.SoundDefinitions.Add((line.Substring(4, 2), val));
                return;
            }
            if (cmd.Length == 5 && cmd.StartsWith("BMP", StringComparison.Ordinal))
            {
                chart.Bmps[cmd[3..]] = val;
                return;
            }

            switch (cmd)
            {
                case "TITLE": chart.Title = val; break;
                case "SUBTITLE": chart.Subtitle = val; break;
                case "ARTIST": chart.Artist = val; break;
                case "GENRE": chart.Genre = val; break;
                case "STAGEFILE": chart.StageFile = val; break;
                case "BANNER": chart.Banner = val; break;
                case "BACKBMP": chart.BackBmp = val; break;
                case "PLAYLEVEL": playLevel = val; break;
                case "BASE": chart.Base62 = val == "62"; break;
                case "VOLWAV":
                    if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double volume))
                        chart.VolumeWav = volume;
                    break;
                case "DIFFICULTY":
                    if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int diff))
                        difficultyCode = diff;
                    break;
                case "BPM":
                    if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double bpm)
                        && double.IsFinite(bpm) && bpm > 0.0)
                        initialBpm = bpm;
                    break;
                case "RANK":
                    if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rank))
                        chart.Rank = rank;
                    break;
                case "LNOBJ":
                    if (val.Length >= 2)
                        chart.LongNoteEndIds.Add(val[..2]);
                    break;
            }
        }

        // Very hard, hard, normal, easy and very easy. Very easy continues the row: it stands as far below easy as easy
        // does below normal, so its windows are wider by the same amount again.
        private static double MapRankToOverallDifficulty(int rank) => rank switch
        {
            0 => 9.0,
            1 => 7.5,
            2 => 5.5,
            3 => 3.5,
            4 => 1.5,
            _ => 5.5
        };

        private static string ResolveMeasureChartName(string subtitle, int? difficultyCode, string playLevel, string fallbackName)
        {
            if (!string.IsNullOrWhiteSpace(subtitle)) return subtitle;
            string? diffLabel = difficultyCode switch
            {
                1 => "Beginner",
                2 => "Normal",
                3 => "Hyper",
                4 => "Another",
                5 => "Insane",
                _ => null
            };
            if (diffLabel != null && !string.IsNullOrWhiteSpace(playLevel))
                return $"{diffLabel} Lv.{playLevel}";
            if (diffLabel != null)
                return diffLabel;
            return fallbackName;
        }

        private readonly record struct MeasureEvent(double Beat, double Bpm, double StopUnits, bool IsBpm);
        // Written is the object's id in the case the chart writes it.
        private readonly record struct RawLaneEvent(double Beat, int Lane, string Written);

        private static void BuildTimelineAndNotes(
            ParsedMeasureChart chart,
            double initialBpm,
            Dictionary<string, double> extendedBpms,
            Dictionary<string, double> stopDefs,
            HashSet<string> lnObjIds,
            double[] measureStartBeats,
            List<RawChannelLine> dataLines,
            MeasureLanes lanes)
        {
            var timingEvents = new List<MeasureEvent>();
            var tapEvents = new List<RawLaneEvent>();
            var lnEvents = new List<RawLaneEvent>();
            var mineEvents = new List<RawLaneEvent>();
            var sounds = new MeasureSounds(chart.SoundDefinitions, chart.Base62, chart.VolumeWav);
            var background = new List<(double Beat, int Sound)>();
            // Long note ends of channels that have no lane, with the channel in place of a lane.
            var leftOutLong = new List<RawLaneEvent>();

            void PlaceInBackground(double beat, int sound)
            {
                if (sound == 0) return;
                RequireRoom(background.Count);
                background.Add((beat, sound));
            }

            static void RequireRoom(int held)
            {
                if (held >= ChartImportUtilities.MaxBackgroundSounds)
                    throw new InvalidDataException($"ERR_IMPORT_CHART_TOO_LARGE: more than {ChartImportUtilities.MaxBackgroundSounds} background sounds.");
            }

            foreach (var dl in dataLines)
            {
                double mStart = measureStartBeats[dl.Measure];
                double mSpan = measureStartBeats[dl.Measure + 1] - mStart;
                int count = dl.Data.Length / 2;
                if (count <= 0) continue;

                for (int i = 0; i < count; i++)
                {
                    string written = dl.Data.Substring(i * 2, 2);
                    string token = written.ToUpperInvariant();
                    if (token == "00") continue;

                    double beat = mStart + (mSpan * i) / count;
                    if (dl.Channel == "01")
                    {
                        if (chart.BgmWavIds.Count < 8)
                            chart.BgmWavIds.Add(token);
                        PlaceInBackground(beat, sounds.Use(written));
                        continue;
                    }
                    if (dl.Channel == "03")
                    {
                        if (int.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hexBpm) && hexBpm > 0)
                            timingEvents.Add(new MeasureEvent(beat, hexBpm, 0.0, IsBpm: true));
                        continue;
                    }
                    if (dl.Channel == "08")
                    {
                        if (extendedBpms.TryGetValue(written, out double extBpm) && extBpm > 0.0)
                            timingEvents.Add(new MeasureEvent(beat, extBpm, 0.0, IsBpm: true));
                        continue;
                    }
                    if (dl.Channel == "09")
                    {
                        if (stopDefs.TryGetValue(written, out double stopUnits) && stopUnits > 0.0)
                            timingEvents.Add(new MeasureEvent(beat, 0.0, stopUnits, IsBpm: false));
                        continue;
                    }

                    if (lanes.TryMap(dl.Channel, out int lane, out int kind))
                    {
                        if (tapEvents.Count + lnEvents.Count + mineEvents.Count >= MaxLaneObjects)
                            throw new InvalidDataException($"ERR_IMPORT_CHART_TOO_LARGE: more than {MaxLaneObjects} objects in lanes.");
                        if (kind == 0) tapEvents.Add(new RawLaneEvent(beat, lane, written));
                        else if (kind == 1) lnEvents.Add(new RawLaneEvent(beat, lane, written));
                        else if (kind == 2) mineEvents.Add(new RawLaneEvent(beat, lane, written));
                    }
                    else if (MeasureLanes.IsKeyChannel(dl.Channel, out bool longNote))
                    {
                        if (longNote)
                        {
                            // Held until the ends are paired, and each may become a background sound.
                            RequireRoom(leftOutLong.Count);
                            leftOutLong.Add(new RawLaneEvent(beat, (dl.Channel[0] << 8) | dl.Channel[1], written));
                        }
                        else if (!lnObjIds.Contains(written))
                            PlaceInBackground(beat, sounds.Use(written));
                    }
                }
            }

            // Sort timing events by beat; at identical beat, BPM updates apply before STOP duration is computed.
            timingEvents.Sort((a, b) =>
            {
                int c = a.Beat.CompareTo(b.Beat);
                if (c != 0) return c;
                return a.IsBpm == b.IsBpm ? 0 : (a.IsBpm ? -1 : 1);
            });

            var bpmSegments = new List<(double Beat, double TimeSec, double Bpm)> { (0.0, 0.0, initialBpm) };
            var stopWindows = new List<(double Beat, double StartSec, double DurationSec)>();
            double curBeat = 0.0;
            double curTime = 0.0;
            double curBpm = initialBpm;

            foreach (var ev in timingEvents)
            {
                if (ev.Beat > curBeat)
                {
                    curTime += (ev.Beat - curBeat) * (60.0 / curBpm);
                    curBeat = ev.Beat;
                }

                if (ev.IsBpm)
                {
                    curBpm = ev.Bpm;
                    if (bpmSegments[^1].Beat == curBeat)
                        bpmSegments[^1] = (curBeat, curTime, curBpm);
                    else
                        bpmSegments.Add((curBeat, curTime, curBpm));
                }
                else
                {
                    // 192 stop units = 1 4/4 measure = 4 beats, so 1 beat = 48 stop units.
                    double durationSec = (ev.StopUnits / 48.0) * (60.0 / curBpm);
                    stopWindows.Add((curBeat, curTime, durationSec));
                    curTime += durationSec;
                }
            }

            // A chart over the limit can never be kept, so no time is spent placing its notes.
            if (bpmSegments.Count > OrtmPackage.MaxTimingPoints)
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: timing point count {bpmSegments.Count} exceeds limit {OrtmPackage.MaxTimingPoints}.");

            // Every stop writes at least one scroll change, so more stops than changes can never be kept either.
            long placed = tapEvents.Count + lnEvents.Count + mineEvents.Count;
            if (stopWindows.Count > OrtmPackage.MaxScrollVelocitiesPerChart || stopWindows.Count * placed > MaxStopSteps)
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: {stopWindows.Count} stops for {placed} objects exceed the limit.");

            // Seconds at the start of each tempo segment, stops apart. They are added up one segment after another,
            // which is what fixes the last bit of a note's time and so the chart's identity.
            var segmentStarts = new double[bpmSegments.Count];
            for (int i = 1; i < bpmSegments.Count; i++)
                segmentStarts[i] = segmentStarts[i - 1] + (bpmSegments[i].Beat - bpmSegments[i - 1].Beat) * (60.0 / bpmSegments[i - 1].Bpm);

            double SecondsWithoutStops(double beat)
            {
                // The last segment that starts before the beat, or the first one.
                int segment = 0;
                for (int low = 1, high = bpmSegments.Count - 1; low <= high;)
                {
                    int middle = low + (high - low) / 2;
                    if (bpmSegments[middle].Beat < beat)
                    {
                        segment = middle;
                        low = middle + 1;
                    }
                    else
                    {
                        high = middle - 1;
                    }
                }

                return segmentStarts[segment] + (beat - bpmSegments[segment].Beat) * (60.0 / bpmSegments[segment].Bpm);
            }

            long BeatToTicks(double beat)
            {
                double t = SecondsWithoutStops(beat);
                for (int i = 0; i < stopWindows.Count; i++)
                {
                    if (stopWindows[i].Beat < beat) t += stopWindows[i].DurationSec;
                    else break;
                }
                return ChartTime.FromSeconds(t).Ticks;
            }

            chart.TimingPoints = bpmSegments
                .Select(s => new OrtmTimingPoint
                {
                    TimeTicks = ChartTime.FromSeconds(s.TimeSec).Ticks,
                    Bpm = s.Bpm,
                    MeterNumerator = 4,
                    MeterDenominator = 4
                })
                .OrderBy(tp => tp.TimeTicks)
                .ToList();

            var svs = new List<OrtmScrollVelocity>();
            foreach (var sw in stopWindows)
            {
                long startTicks = ChartTime.FromSeconds(sw.StartSec).Ticks;
                long endTicks = ChartTime.FromSeconds(sw.StartSec + sw.DurationSec).Ticks;
                svs.Add(new OrtmScrollVelocity(startTicks, 0.0));
                if (endTicks > startTicks)
                    svs.Add(new OrtmScrollVelocity(endTicks, 1.0));
            }
            if (svs.Count > 1)
                svs = svs.OrderBy(sv => sv.TimeTicks).ToList();
            chart.ScrollVelocities = svs;
            chart.BeatAnchors = BeatAnchorsOf(measureStartBeats, bpmSegments, stopWindows, SecondsWithoutStops);

            var notes = new List<OrtmNote>(tapEvents.Count + lnEvents.Count / 2 + mineEvents.Count);

            // Process visible channels per lane so #LNOBJ converts the preceding tap on that lane to a hold.
            foreach (var group in tapEvents.GroupBy(e => e.Lane))
            {
                var ordered = group.OrderBy(e => e.Beat).ToList();
                var laneNotes = new List<OrtmNote>(ordered.Count);
                foreach (var ev in ordered)
                {
                    long ticks = BeatToTicks(ev.Beat);
                    if (lnObjIds.Contains(ev.Written) && laneNotes.Count > 0)
                    {
                        var prev = laneNotes[^1];
                        if (prev.Kind == OrtmNoteKind.Tap && ticks > prev.StartTicks)
                        {
                            laneNotes[^1] = new OrtmNote(prev.StartTicks, prev.Key, OrtmNoteKind.Hold, ticks - prev.StartTicks, Sound: prev.Sound);
                            continue;
                        }
                    }
                    laneNotes.Add(new OrtmNote(ticks, (byte)ev.Lane, OrtmNoteKind.Tap, Sound: sounds.Note(sounds.Use(ev.Written))));
                }
                notes.AddRange(laneNotes);
            }

            // The sound of a long note's end where it is another than its start's; a release is silent otherwise.
            int EndSound(int start, string written)
            {
                int end = sounds.Use(written);
                return end == start ? 0 : end;
            }

            // Process #LNTYPE 1 long-note channels: pair consecutive events on each lane.
            foreach (var group in lnEvents.GroupBy(e => e.Lane))
            {
                var ordered = group.OrderBy(e => e.Beat).ToList();
                for (int i = 0; i < ordered.Count; i += 2)
                {
                    long startTicks = BeatToTicks(ordered[i].Beat);
                    int sound = sounds.Use(ordered[i].Written);
                    if (i + 1 < ordered.Count)
                    {
                        long endTicks = BeatToTicks(ordered[i + 1].Beat);
                        long length = endTicks - startTicks;
                        int end = EndSound(sound, ordered[i + 1].Written);
                        if (length > 0)
                        {
                            notes.Add(new OrtmNote(startTicks, (byte)ordered[i].Lane, OrtmNoteKind.Hold, length, Sound: sounds.Note(sound, end)));
                        }
                        else
                        {
                            // A tap has no release, so the end's sound plays on its own.
                            notes.Add(new OrtmNote(startTicks, (byte)ordered[i].Lane, OrtmNoteKind.Tap, Sound: sounds.Note(sound)));
                            PlaceInBackground(ordered[i + 1].Beat, end);
                        }
                    }
                    else
                    {
                        notes.Add(new OrtmNote(startTicks, (byte)ordered[i].Lane, OrtmNoteKind.Tap, Sound: sounds.Note(sound)));
                    }
                }
            }

            foreach (var group in leftOutLong.GroupBy(e => e.Lane))
            {
                var ordered = group.OrderBy(e => e.Beat).ToList();
                for (int i = 0; i < ordered.Count; i += 2)
                {
                    int sound = sounds.Use(ordered[i].Written);
                    PlaceInBackground(ordered[i].Beat, sound);
                    if (i + 1 < ordered.Count)
                        PlaceInBackground(ordered[i + 1].Beat, EndSound(sound, ordered[i + 1].Written));
                }
            }

            foreach (var ev in mineEvents)
                notes.Add(new OrtmNote(BeatToTicks(ev.Beat), (byte)ev.Lane, OrtmNoteKind.Mine));

            if (notes.Count > 1)
                notes = notes.OrderBy(n => n.StartTicks).ThenBy(n => n.Key).ToList();
            chart.Notes = notes;
            chart.Sounds = sounds.Used();
            if (background.Count == 0) return;

            // A note adds the stops before it one by one, which fixes the last bit of its time and so the chart's
            // identity. Sounds have no part in that and can be tens of thousands, so they take a running total.
            var stopTotals = StopTotals(stopWindows);

            chart.BackgroundSounds = background
                .OrderBy(sound => sound.Beat)
                .Select(sound => new BackgroundSound(
                    ChartTime.FromSeconds(SecondsWithoutStops(sound.Beat) + stopTotals[StopsBefore(stopWindows, sound.Beat)]).Ticks,
                    sound.Sound,
                    sounds.Volume))
                .ToArray();
        }

        // The seconds of all stops before each stop, with the total of all of them at the end.
        private static double[] StopTotals(List<(double Beat, double StartSec, double DurationSec)> stopWindows)
        {
            var totals = new double[stopWindows.Count + 1];
            for (int i = 0; i < stopWindows.Count; i++)
                totals[i + 1] = totals[i] + stopWindows[i].DurationSec;
            return totals;
        }

        private static int StopsBefore(List<(double Beat, double StartSec, double DurationSec)> stopWindows, double beat)
        {
            int low = 0, high = stopWindows.Count;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (stopWindows[middle].Beat < beat) low = middle + 1;
                else high = middle;
            }
            return low;
        }

        // Where the chart's beats stand: one anchor for each tempo change, one where each stop ends and one at each measure
        // line, where the beat starts anew. A measure need not hold a whole number of beats, and its own beats are the ones
        // its notes are written on.
        private static List<BeatAnchor> BeatAnchorsOf(
            double[] measureStartBeats,
            List<(double Beat, double TimeSec, double Bpm)> bpmSegments,
            List<(double Beat, double StartSec, double DurationSec)> stopWindows,
            Func<double, double> secondsWithoutStops)
        {
            var stopTotals = StopTotals(stopWindows);
            var anchors = new List<BeatAnchor>(measureStartBeats.Length + bpmSegments.Count + stopWindows.Count);
            int measure = 0, tempo = 0;

            void Add(double beat, int stopsPassed)
            {
                double seconds = secondsWithoutStops(beat) + stopTotals[stopsPassed];
                anchors.Add(new BeatAnchor(
                    ChartTime.FromSeconds(seconds).Ticks,
                    beat - measureStartBeats[measure],
                    60000.0 / bpmSegments[tempo].Bpm));
            }

            void MoveTo(double beat)
            {
                while (measure + 1 < measureStartBeats.Length && measureStartBeats[measure + 1] <= beat) measure++;
                while (tempo + 1 < bpmSegments.Count && bpmSegments[tempo + 1].Beat <= beat) tempo++;
            }

            var places = measureStartBeats.Select(beat => (Beat: beat, Stop: -1))
                .Concat(bpmSegments.Select(segment => (segment.Beat, Stop: -1)))
                .Concat(stopWindows.Select((window, index) => (window.Beat, Stop: index)))
                .OrderBy(place => place.Beat)
                .ThenBy(place => place.Stop);
            foreach (var (beat, stop) in places)
            {
                MoveTo(beat);
                Add(beat, stop < 0 ? StopsBefore(stopWindows, beat) : stop + 1);
            }
            return anchors;
        }
    }
}
