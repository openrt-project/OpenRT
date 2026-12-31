using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using OpenRT.Beatmaps;
using OpenRT.Library;

namespace OpenRT.Formats.Importers
{
    /// <summary>
    /// Imports <c>.sm</c> and <c>.ssc</c> step-chart files and folders into OpenRT's canonical
    /// <see cref="OrtmMap"/> model and <c>.ortm</c> packages.
    /// </summary>
    public sealed class StepChartImporter : IChartImporter
    {
        public const string SmExtension = ".sm";
        public const string SscExtension = ".ssc";

        private static readonly string[] Extensions = { SscExtension, SmExtension };

        private const int RowsPerMeasure = 4 * StepTiming.RowsPerBeat;

        public string FormatId => "step";

        public IReadOnlyCollection<string> SupportedExtensions => Extensions;

        public bool Reads(string fileName)
        {
            string ext = Path.GetExtension(fileName);
            return string.Equals(ext, SmExtension, StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, SscExtension, StringComparison.OrdinalIgnoreCase);
        }

        public bool CanImportFile(string filePath) => !string.IsNullOrWhiteSpace(filePath) && Reads(filePath);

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
            using var files = SongFiles.OpenFolder(baseDir);
            return ChartImportUtilities.OnDisk(Read(files, new[] { Path.GetFileName(fullPath) }, default), baseDir);
        }

        public ChartImportResult ImportDirectory(string directoryPath)
        {
            if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
                return ChartImportResult.Failure("ERR_IMPORT_SOURCE_MISSING", $"Chart directory '{directoryPath}' does not exist.", FormatId);

            string fullDir = Path.GetFullPath(directoryPath);
            using var files = SongFiles.OpenFolder(fullDir);
            if (!files.Names.Any(Reads))
                return ChartImportResult.Failure("ERR_IMPORT_NO_SUPPORTED_CHARTS", $"No .sm or .ssc charts found in '{fullDir}'.", FormatId);

            return ChartImportUtilities.OnDisk(ReadSong(files), fullDir);
        }

        public ChartImportResult ReadSong(ISongFiles files, CancellationToken stop = default)
        {
            ArgumentNullException.ThrowIfNull(files);
            var sscFiles = files.Names
                .Where(f => string.Equals(Path.GetExtension(f), SscExtension, StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                .ThenBy(f => Path.GetFileName(f), StringComparer.Ordinal)
                .ToList();

            var smFiles = files.Names
                .Where(f => string.Equals(Path.GetExtension(f), SmExtension, StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                .ThenBy(f => Path.GetFileName(f), StringComparer.Ordinal)
                .ToList();

            // Prefer .ssc over a paired .sm when both exist in the same folder.
            var selected = new List<string>(sscFiles);
            var coveredStems = new HashSet<string>(sscFiles.Select(Path.GetFileNameWithoutExtension)!, StringComparer.OrdinalIgnoreCase);
            foreach (string sm in smFiles)
            {
                if (!coveredStems.Contains(Path.GetFileNameWithoutExtension(sm)))
                    selected.Add(sm);
            }

            if (selected.Count == 0)
                return ChartImportResult.Failure("ERR_IMPORT_NO_SUPPORTED_CHARTS", $"No .sm or .ssc charts found in '{files.Name}'.", FormatId);

            return Read(files, selected, stop);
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
            ParsedStepSong? primarySong = null;
            // Each chart with the simfile it came from and the music it names itself, if any.
            var allCharts = new List<(OrtmChart Chart, List<OrtmTimingPoint> TimingPoints, ParsedStepSong Song, string? Music)>();

            foreach (string file in charts)
            {
                stop.ThrowIfCancellationRequested();
                try
                {
                    var chartFile = files.Find(file) ?? throw new FileNotFoundException($"'{file}' is not a file of the song.");
                    byte[] rawBytes = ChartImportUtilities.ReadChartBytes(chartFile);
                    string sourceFileSha256 = ChartReading.Sha256Of(rawBytes);
                    string content = StepText.BytesOf(rawBytes);
                    bool isSsc = string.Equals(Path.GetExtension(file), SscExtension, StringComparison.OrdinalIgnoreCase);
                    var song = ParseStepText(content, isSsc, Path.GetFileNameWithoutExtension(file), sourceFileSha256, warnings);
                    primarySong ??= song;
                    allCharts.AddRange(song.Charts.Select(c => (c.Chart, c.TimingPoints, song, c.Music)));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is OverflowException)
                {
                    warnings.Add(new OrtmDiagnostic("ERR_IMPORT_FILE_UNREADABLE", $"Skipped unreadable chart '{Path.GetFileName(file)}': {ex.Message}"));
                }
            }

            if (primarySong == null || allCharts.Count == 0)
                return ChartImportResult.Failure("ERR_IMPORT_NO_SUPPORTED_CHARTS", "No supported charts found in .sm/.ssc file.", FormatId, warnings);

            var assetPaths = new Dictionary<string, string>(StringComparer.Ordinal);
            // The map's song is the first simfile's, else the first one a chart names that is there.
            string sharedMusic = primarySong.Music;
            string? resolvedAudio = files.Find(sharedMusic)?.Name;
            if (resolvedAudio == null)
            {
                foreach (var chart in allCharts)
                {
                    string music = chart.Music ?? chart.Song.Music;
                    resolvedAudio = files.Find(music)?.Name;
                    if (resolvedAudio != null)
                    {
                        sharedMusic = music;
                        break;
                    }
                }
            }
            bool named = resolvedAudio != null;
            resolvedAudio ??= files.FirstWithExtensions(ChartImportUtilities.AudioExtensions);
            string audioEntryName = ChartImportUtilities.SanitizeRelativeEntryName(sharedMusic)
                ?? (resolvedAudio != null ? ChartImportUtilities.SanitizeRelativeEntryName(Path.GetFileName(resolvedAudio)) : null)
                ?? "audio.ogg";
            if (resolvedAudio != null)
                assetPaths[audioEntryName] = resolvedAudio;

            var backgrounds = new List<string>();
            string? resolvedBg = files.Find(primarySong.Background)?.Name
                ?? files.FirstWithExtensions(ChartImportUtilities.ImageExtensions);
            string? bgEntryName = ChartImportUtilities.SanitizeRelativeEntryName(primarySong.Background)
                ?? (resolvedBg != null ? ChartImportUtilities.SanitizeRelativeEntryName(Path.GetFileName(resolvedBg)) : null);
            if (bgEntryName != null)
            {
                backgrounds.Add(bgEntryName);
                if (resolvedBg != null)
                    assetPaths[bgEntryName] = resolvedBg;
            }

            try
            {
                var songTimeline = primarySong.Timing.Timeline;
                var title = ChartImportUtilities.Names(primarySong.Title, primarySong.TitleTranslit);
                var artist = ChartImportUtilities.Names(primarySong.Artist, primarySong.ArtistTranslit);
                var map = new OrtmMap
                {
                    Title = title.Name ?? primarySong.FallbackTitle,
                    TitleRomanized = title.Romanized,
                    Artist = artist.Name ?? "Unknown Artist",
                    ArtistRomanized = artist.Romanized,
                    Mapper = !string.IsNullOrWhiteSpace(primarySong.Credit) ? primarySong.Credit : "Unknown Mapper",
                    Audio = audioEntryName,
                    AudioReader = AudioReader.StepMania,
                    Backgrounds = backgrounds,
                    PreviewTimeTicks = primarySong.SampleStartTicks,
                    TimingPoints = songTimeline.TimingPoints
                };

                var perChartTimings = new List<List<OrtmTimingPoint>>(allCharts.Count);
                // Two spellings of one file are one song.
                var songNames = new Dictionary<string, string>(StringComparer.Ordinal);
                if (resolvedAudio != null) songNames[resolvedAudio] = audioEntryName;
                foreach (var (chart, timing, song, chartMusic) in allCharts)
                {
                    map.Charts.Add(chart);
                    perChartTimings.Add(timing);

                    // Another song than the map's: another file, or a named file that is not there while the map's is.
                    string music = chartMusic ?? song.Music;
                    string? ownName = ChartImportUtilities.SanitizeRelativeEntryName(music);
                    if (!named || ownName == null) continue;
                    string? ownAudio = files.Find(music)?.Name;
                    if (ownAudio != null ? ownAudio == resolvedAudio
                        : string.Equals(ownName, audioEntryName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (ownAudio != null)
                    {
                        if (songNames.TryGetValue(ownAudio, out string? already)) ownName = already;
                        else songNames[ownAudio] = ownName;
                        assetPaths[ownName] = ownAudio;
                    }
                    chart.Song = new DifficultySong
                    {
                        AudioName = ownName,
                        PreviewTime = TimeSpan.FromTicks(song.SampleStartTicks ?? 0)
                    }.Named(map,
                        ChartImportUtilities.Names(song.Title, song.TitleTranslit),
                        ChartImportUtilities.Names(song.Artist, song.ArtistTranslit));
                }

                ChartImportUtilities.FinalizeMapIdentities(map, perChartTimings);
                return new ChartImportResult(map, assetPaths, warnings, Array.Empty<OrtmDiagnostic>(), FormatId);
            }
            catch (Exception ex) when (ex is InvalidDataException or OverflowException)
            {
                return ChartImportResult.Failure("ERR_IMPORT_CHART_INVALID", ex.Message, FormatId, warnings);
            }
        }

        private sealed class ParsedStepSong
        {
            public string FallbackTitle { get; set; } = "Unknown Title";
            public string Title { get; set; } = "";
            public string TitleTranslit { get; set; } = "";
            public string Artist { get; set; } = "";
            public string ArtistTranslit { get; set; } = "";
            public string Credit { get; set; } = "";
            public string Music { get; set; } = "";
            public string Background { get; set; } = "";
            public long? SampleStartTicks { get; set; }
            public required StepTiming Timing { get; init; }
            public List<(OrtmChart Chart, List<OrtmTimingPoint> TimingPoints, string? Music)> Charts { get; } = new();
        }

        private sealed class PendingSscChart
        {
            public string StepsType { get; set; } = "";
            public string Description { get; set; } = "";
            public string ChartName { get; set; } = "";
            public string Difficulty { get; set; } = "";
            public string Meter { get; set; } = "";
            public string? Music { get; set; }
            public required StepTiming Timing { get; init; }
        }

        private static ParsedStepSong ParseStepText(string content, bool isSsc, string fallbackTitle, string sourceFileSha256, List<OrtmDiagnostic> warnings)
        {
            var song = new ParsedStepSong
            {
                FallbackTitle = string.IsNullOrWhiteSpace(fallbackTitle) ? "Unknown Title" : fallbackTitle,
                Timing = new StepTiming()
            };
            // The charts are built at the end, because the timing of the song may stand behind them.
            var found = new List<(string StepsType, string Name, StepTiming? Timing, string Notes, string? Music)>();
            // The chart whose tags are read: in a .ssc file those from #NOTEDATA to its #NOTES.
            PendingSscChart? chart = null;
            // From version 0.7 of .ssc on, charts have a timing of their own and a warp states its length instead of its end. A
            // #VERSION counts from where it stands, also between the tags of a chart.
            bool isOld = false;

            foreach (List<string> tag in StepText.Tags(content))
            {
                string key = tag[0].ToUpperInvariant();
                string value = tag.Count > 1 ? tag[1] : "";
                if (isSsc && key == "VERSION")
                {
                    isOld = (float)StepText.Number(value).Value < 0.7f;
                }
                else if (chart != null)
                {
                    switch (key)
                    {
                        case "STEPSTYPE": chart.StepsType = StepText.Words(value); break;
                        case "DESCRIPTION": chart.Description = StepText.Words(value); break;
                        case "CHARTNAME": chart.ChartName = StepText.Words(value); break;
                        case "DIFFICULTY": chart.Difficulty = StepText.Words(value); break;
                        case "METER": chart.Meter = StepText.Words(value); break;
                        case "MUSIC":
                            string chartMusic = StepText.Words(string.Join(':', tag.Skip(1)));
                            if (!string.IsNullOrWhiteSpace(chartMusic)) chart.Music = chartMusic;
                            break;
                        case "NOTES" or "NOTES2" or "STEPFILENAME":
                            string name = ResolveChartName(chart.ChartName, chart.Difficulty, chart.Meter, chart.Description);
                            if (key != "STEPFILENAME") found.Add((chart.StepsType, name, chart.Timing, value, chart.Music));
                            chart = null;
                            break;
                        default:
                            if (!isOld) chart.Timing.ReadSsc(key, value, isOld);
                            // A song without a tempo so far has those of this chart.
                            if (key == "BPMS" && !song.Timing.HasTempos) song.Timing.ReadSsc(key, value, isOld);
                            break;
                    }
                }
                else
                {
                    // Words may hold a ':' that a careful file would write as '\:'.
                    string Words() => StepText.Words(string.Join(':', tag.Skip(1)));
                    switch (key)
                    {
                        case "TITLE": song.Title = Words(); break;
                        case "TITLETRANSLIT": song.TitleTranslit = Words(); break;
                        case "ARTIST": song.Artist = Words(); break;
                        case "ARTISTTRANSLIT": song.ArtistTranslit = Words(); break;
                        case "CREDIT": song.Credit = Words(); break;
                        case "MUSIC": song.Music = Words(); break;
                        case "BACKGROUND": song.Background = Words(); break;
                        case "SAMPLESTART":
                            if (ChartNumber.TryRead(value, out ChartNumber sampleStart) && sampleStart.Value > 0.0)
                                song.SampleStartTicks = ChartTime.FromSeconds(sampleStart.Value).Ticks;
                            break;
                        case "NOTEDATA" when isSsc: chart = new PendingSscChart { Timing = song.Timing.ForChart() }; break;
                        // A chart of a .sm file: its kind, description, difficulty, meter, radar values and notes.
                        case "NOTES" or "NOTES2" when !isSsc:
                            if (tag.Count < 7) break;
                            string[] about = tag.GetRange(1, 4).Select(StepText.Words).ToArray();
                            found.Add((about[0], ResolveChartName("", about[2], about[3], about[1]), null, tag[6], null));
                            break;
                        default:
                            if (isSsc) song.Timing.ReadSsc(key, value, isOld);
                            else song.Timing.ReadSm(key, value);
                            break;
                    }
                }
            }

            for (int foundIdx = 0; foundIdx < found.Count; foundIdx++)
            {
                var (stepsType, name, timing, notes, chartMusic) = found[foundIdx];
                if (string.IsNullOrWhiteSpace(notes)) continue;
                var built = BuildChart(stepsType, name, timing == null ? song.Timing : song.Timing.Of(timing), notes, warnings);
                if (built != null)
                {
                    built.Value.Chart.SourceFileSha256 = sourceFileSha256;
                    built.Value.Chart.ReadingVersion = ChartReading.Version;
                    built.Value.Chart.SourceChart = foundIdx.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    song.Charts.Add((built.Value.Chart, built.Value.TimingPoints, chartMusic));
                }
            }
            return song;
        }

        private static int? MapStepsTypeToKeyCount(string stepsType) => stepsType.Trim().ToLowerInvariant() switch
        {
            "dance-threepanel" => 3,
            "dance-single" => 4,
            "pump-single" => 5,
            "dance-solo" => 6,
            "kb7-single" => 7,
            "dance-double" => 8,
            "pnm-nine" => 9,
            _ => null
        };

        private static string ResolveChartName(string chartName, string difficulty, string meter, string description)
        {
            if (!string.IsNullOrWhiteSpace(chartName)) return chartName;
            if (!string.IsNullOrWhiteSpace(difficulty) && !string.IsNullOrWhiteSpace(meter))
                return $"{difficulty} {meter}";
            if (!string.IsNullOrWhiteSpace(difficulty)) return difficulty;
            if (!string.IsNullOrWhiteSpace(description)) return description;
            return "Normal";
        }

        private static (OrtmChart Chart, List<OrtmTimingPoint> TimingPoints)? BuildChart(
            string stepsType,
            string chartName,
            StepTiming timing,
            string noteData,
            List<OrtmDiagnostic> warnings)
        {
            int? keyCountOpt = MapStepsTypeToKeyCount(stepsType);
            if (keyCountOpt is not int keyCount)
            {
                warnings.Add(new OrtmDiagnostic("ERR_IMPORT_STEPTYPE_UNSUPPORTED", $"Skipped unsupported step type '{stepsType}'.", chartName));
                return null;
            }

            StepTimeline timeline = timing.Timeline;
            var notes = ParseNoteData(noteData, keyCount, timeline, out int lifts, out int fakes);
            string[] leftOut = new[] { (Count: lifts, Name: "lift note"), (Count: fakes, Name: "fake note") }
                .Where(kind => kind.Count > 0)
                .Select(kind => $"{kind.Count} {kind.Name}{(kind.Count == 1 ? "" : "s")}")
                .ToArray();
            if (leftOut.Length > 0)
            {
                warnings.Add(new OrtmDiagnostic("ERR_IMPORT_NOTES_LEFT_OUT",
                    $"Left out {string.Join(" and ", leftOut)}, which OpenRT does not play.", chartName));
            }

            var chart = new OrtmChart
            {
                Name = chartName,
                OverallDifficulty = 5.0,
                Mode = GameMode.Vsrg,
                KeyCount = keyCount,
                ScratchMask = 0UL,
                // The two pads of dance-double, four lanes each.
                TwoHalves = stepsType.Trim().Equals("dance-double", StringComparison.OrdinalIgnoreCase),
                Notes = notes,
                ScrollVelocities = timeline.ScrollVelocities,
                BeatAnchors = timeline.BeatAnchors
            };

            return (chart, timeline.TimingPoints);
        }

        // An object of a lane by its row; a hold or a roll has the row of its end once that is read. One without a kind is never
        // judged.
        private readonly record struct StepObject(long Row, byte Lane, OrtmNoteKind? Kind, long? EndRow = null);

        private static List<OrtmNote> ParseNoteData(string noteData, int keyCount, StepTimeline timeline, out int lifts, out int fakes)
        {
            lifts = 0;
            fakes = 0;
            var objects = new List<StepObject>();
            // For each lane, where in that list its last object is, where the hold that has not ended, and where the one that had
            // not when that hold began. -1 is nowhere.
            var last = new int[keyCount];
            var held = new int[keyCount];
            var before = new int[keyCount];
            Array.Fill(last, -1);
            Array.Fill(held, -1);
            Array.Fill(before, -1);

            // A lane has room for one object on a row. Of two that fall on one, the later in the file stays.
            void Place(long row, int lane, OrtmNoteKind? kind)
            {
                if (last[lane] < 0 || objects[last[lane]].Row != row)
                {
                    last[lane] = objects.Count;
                    objects.Add(default);
                }
                objects[last[lane]] = new StepObject(row, (byte)lane, kind);
                if (held[lane] == last[lane]) held[lane] = before[lane];
                if (kind?.HasLength() != true) return;
                before[lane] = held[lane];
                held[lane] = last[lane];
            }

            long measureStart = -RowsPerMeasure;
            foreach (List<string> lines in StepText.Measures(noteData))
            {
                measureStart += RowsPerMeasure;
                for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
                {
                    string line = lines[lineIndex];
                    // The nearest row, halves up.
                    long row = measureStart + (2L * RowsPerMeasure * lineIndex + lines.Count) / (2L * lines.Count);
                    // A short line fills the first lanes.
                    for (int lane = 0, at = 0; lane < keyCount && at < line.Length; lane++)
                    {
                        char sign = line[at++];
                        // The number of a key sound may follow in brackets.
                        if (at < line.Length && line[at] == '[')
                        {
                            int end = line.IndexOf(']', at);
                            at = end < 0 ? line.Length : end + 1;
                        }
                        switch (sign)
                        {
                            case '1':
                                Place(row, lane, OrtmNoteKind.Tap);
                                break;
                            case '2':
                                Place(row, lane, OrtmNoteKind.Hold);
                                break;
                            case '4':
                                Place(row, lane, OrtmNoteKind.Roll);
                                break;
                            // An end belongs to a start on an earlier row, also when the next hold already begins on its own.
                            case '3':
                                ref int ended = ref (held[lane] >= 0 && objects[held[lane]].Row == row ? ref before[lane] : ref held[lane]);
                                if (ended < 0) break;
                                objects[ended] = objects[ended] with { EndRow = row };
                                ended = -1;
                                break;
                            case 'M':
                                Place(row, lane, OrtmNoteKind.Mine);
                                break;
                            // A lift, a fake note and a sound that plays by itself are not judged here, but take the place of a note.
                            case 'L' or 'F' or 'K':
                                if (sign == 'L') lifts++;
                                if (sign == 'F') fakes++;
                                Place(row, lane, null);
                                break;
                        }
                    }
                }
            }

            // A hold or a roll without an end is no note, and neither is what Etterna does not judge: the start of one decides
            // for all of it. Of notes that start together, the one that ends first comes first.
            return objects
                .Where(placed => placed.Kind is { } kind && (!kind.HasLength() || placed.EndRow != null) && timeline.IsJudged(placed.Row))
                .OrderBy(placed => placed.EndRow ?? placed.Row)
                .Select(placed =>
                {
                    long start = timeline.TicksAt(placed.Row);
                    if (placed.EndRow is not long endRow) return new OrtmNote(start, placed.Lane, placed.Kind!.Value);
                    long length = timeline.TicksAt(endRow) - start;
                    return length > 0
                        ? new OrtmNote(start, placed.Lane, placed.Kind!.Value, length)
                        : new OrtmNote(start, placed.Lane, OrtmNoteKind.Tap);
                })
                .OrderBy(note => note.StartTicks)
                .ToList();
        }
    }
}
