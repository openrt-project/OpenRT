using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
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

        // Etterna plays whole rows only, 48 to a beat: it moves a tempo, a stop, a scroll change or a note that is written
        // between two rows to the nearest one. So a note is on the beat of a stop however many digits the file gives it.
        private const int RowsPerBeat = 48;
        private const int RowsPerMeasure = 4 * RowsPerBeat;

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
            var allCharts = new List<(OrtmChart Chart, List<OrtmTimingPoint> TimingPoints)>();

            foreach (string file in charts)
            {
                stop.ThrowIfCancellationRequested();
                try
                {
                    var chartFile = files.Find(file) ?? throw new FileNotFoundException($"'{file}' is not a file of the song.");
                    string content = ChartImportUtilities.ReadChartText(chartFile);
                    bool isSsc = string.Equals(Path.GetExtension(file), SscExtension, StringComparison.OrdinalIgnoreCase);
                    var song = ParseStepText(content, isSsc, Path.GetFileNameWithoutExtension(file), warnings);
                    primarySong ??= song;
                    allCharts.AddRange(song.Charts);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is OverflowException)
                {
                    warnings.Add(new OrtmDiagnostic("ERR_IMPORT_FILE_UNREADABLE", $"Skipped unreadable chart '{Path.GetFileName(file)}': {ex.Message}"));
                }
            }

            if (primarySong == null || allCharts.Count == 0)
                return ChartImportResult.Failure("ERR_IMPORT_NO_SUPPORTED_CHARTS", "No supported charts found in .sm/.ssc file.", FormatId, warnings);

            var assetPaths = new Dictionary<string, string>(StringComparer.Ordinal);
            string? resolvedAudio = files.Find(primarySong.Music)?.Name
                ?? files.FirstWithExtensions(ChartImportUtilities.AudioExtensions);
            string audioEntryName = ChartImportUtilities.SanitizeRelativeEntryName(primarySong.Music)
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
                var songTimeline = BuildTimingProfile(primarySong.OffsetSeconds, primarySong.Bpms, primarySong.Stops, primarySong.Scrolls);
                var map = new OrtmMap
                {
                    Title = !string.IsNullOrWhiteSpace(primarySong.Title) ? primarySong.Title : primarySong.FallbackTitle,
                    TitleRomanized = !string.IsNullOrWhiteSpace(primarySong.TitleTranslit) && !string.Equals(primarySong.TitleTranslit, primarySong.Title, StringComparison.Ordinal) ? primarySong.TitleTranslit : null,
                    Artist = !string.IsNullOrWhiteSpace(primarySong.Artist) ? primarySong.Artist : "Unknown Artist",
                    ArtistRomanized = !string.IsNullOrWhiteSpace(primarySong.ArtistTranslit) && !string.Equals(primarySong.ArtistTranslit, primarySong.Artist, StringComparison.Ordinal) ? primarySong.ArtistTranslit : null,
                    Mapper = !string.IsNullOrWhiteSpace(primarySong.Credit) ? primarySong.Credit : "Unknown Mapper",
                    Audio = audioEntryName,
                    AudioReader = AudioReader.StepMania,
                    Backgrounds = backgrounds,
                    PreviewTimeTicks = primarySong.SampleStartTicks,
                    TimingPoints = songTimeline.TimingPoints
                };

                var perChartTimings = new List<List<OrtmTimingPoint>>(allCharts.Count);
                foreach (var (chart, timing) in allCharts)
                {
                    map.Charts.Add(chart);
                    perChartTimings.Add(timing);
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
            public ChartNumber OffsetSeconds { get; set; }
            public List<(ChartNumber Beat, ChartNumber Bpm)> Bpms { get; set; } = new();
            public List<(ChartNumber Beat, ChartNumber Duration)> Stops { get; set; } = new();
            public List<(ChartNumber Beat, ChartNumber Multiplier)> Scrolls { get; set; } = new();
            public List<(OrtmChart Chart, List<OrtmTimingPoint> TimingPoints)> Charts { get; } = new();
        }

        private sealed class PendingSscChart
        {
            public string StepsType { get; set; } = "";
            public string Description { get; set; } = "";
            public string ChartName { get; set; } = "";
            public string Difficulty { get; set; } = "";
            public string Meter { get; set; } = "";
            public ChartNumber? OffsetSeconds { get; set; }
            public List<(ChartNumber Beat, ChartNumber Bpm)>? Bpms { get; set; }
            public List<(ChartNumber Beat, ChartNumber Duration)>? Stops { get; set; }
            public List<(ChartNumber Beat, ChartNumber Multiplier)>? Scrolls { get; set; }
            public string? NoteData { get; set; }
        }

        private static ParsedStepSong ParseStepText(string content, bool isSsc, string fallbackTitle, List<OrtmDiagnostic> warnings)
        {
            var song = new ParsedStepSong { FallbackTitle = string.IsNullOrWhiteSpace(fallbackTitle) ? "Unknown Title" : fallbackTitle };
            var tags = ParseTags(StripLineComments(content));
            PendingSscChart? activeSsc = null;

            void FlushSscChart()
            {
                if (activeSsc == null) return;
                if (!string.IsNullOrWhiteSpace(activeSsc.NoteData))
                {
                    var built = BuildChart(
                        activeSsc.StepsType,
                        ResolveChartName(activeSsc.ChartName, activeSsc.Difficulty, activeSsc.Meter, activeSsc.Description),
                        activeSsc.OffsetSeconds ?? song.OffsetSeconds,
                        activeSsc.Bpms is { Count: > 0 } ? activeSsc.Bpms : song.Bpms,
                        activeSsc.Stops is { Count: > 0 } ? activeSsc.Stops : song.Stops,
                        activeSsc.Scrolls is { Count: > 0 } ? activeSsc.Scrolls : song.Scrolls,
                        activeSsc.NoteData,
                        warnings);
                    if (built != null)
                        song.Charts.Add(built.Value);
                }
                activeSsc = null;
            }

            foreach (var (rawKey, rawValue) in tags)
            {
                string key = rawKey.ToUpperInvariant();
                if (key == "NOTEDATA")
                {
                    FlushSscChart();
                    activeSsc = new PendingSscChart();
                    continue;
                }

                if (activeSsc != null)
                {
                    switch (key)
                    {
                        case "STEPSTYPE": activeSsc.StepsType = rawValue.Trim(); break;
                        case "DESCRIPTION": activeSsc.Description = rawValue.Trim(); break;
                        case "CHARTNAME": activeSsc.ChartName = rawValue.Trim(); break;
                        case "DIFFICULTY": activeSsc.Difficulty = rawValue.Trim(); break;
                        case "METER": activeSsc.Meter = rawValue.Trim(); break;
                        case "OFFSET":
                            if (ChartNumber.TryRead(rawValue, out ChartNumber chartOffset))
                                activeSsc.OffsetSeconds = chartOffset;
                            break;
                        case "BPMS":
                        {
                            var parsed = ParseBeatValuePairs(rawValue, requirePositiveValue: true);
                            if (parsed.Count > 0) activeSsc.Bpms = parsed;
                            break;
                        }
                        case "STOPS":
                        {
                            var parsed = ParseBeatValuePairs(rawValue, requirePositiveValue: true);
                            if (parsed.Count > 0) activeSsc.Stops = parsed;
                            break;
                        }
                        case "SCROLLS":
                        {
                            var parsed = ParseBeatValuePairs(rawValue, requirePositiveValue: false);
                            if (parsed.Count > 0) activeSsc.Scrolls = parsed;
                            break;
                        }
                        case "NOTES":
                        case "NOTES2":
                            activeSsc.NoteData = rawValue;
                            break;
                    }
                    continue;
                }

                switch (key)
                {
                    case "TITLE": song.Title = rawValue.Trim(); break;
                    case "TITLETRANSLIT": song.TitleTranslit = rawValue.Trim(); break;
                    case "ARTIST": song.Artist = rawValue.Trim(); break;
                    case "ARTISTTRANSLIT": song.ArtistTranslit = rawValue.Trim(); break;
                    case "CREDIT": song.Credit = rawValue.Trim(); break;
                    case "MUSIC": song.Music = rawValue.Trim(); break;
                    case "BACKGROUND": song.Background = rawValue.Trim(); break;
                    case "SAMPLESTART":
                        if (ChartNumber.TryRead(rawValue, out ChartNumber sampleStart) && sampleStart.Value > 0.0)
                            song.SampleStartTicks = ChartTime.FromSeconds(sampleStart.Value).Ticks;
                        break;
                    case "OFFSET":
                        if (ChartNumber.TryRead(rawValue, out ChartNumber songOffset))
                            song.OffsetSeconds = songOffset;
                        break;
                    case "BPMS":
                        song.Bpms = ParseBeatValuePairs(rawValue, requirePositiveValue: true);
                        break;
                    case "STOPS":
                        song.Stops = ParseBeatValuePairs(rawValue, requirePositiveValue: true);
                        break;
                    case "SCROLLS":
                        song.Scrolls = ParseBeatValuePairs(rawValue, requirePositiveValue: false);
                        break;
                    case "NOTES":
                        if (!isSsc || activeSsc == null)
                        {
                            var built = ParseSmNotesBlock(rawValue, song, warnings);
                            if (built != null)
                                song.Charts.Add(built.Value);
                        }
                        break;
                }
            }

            FlushSscChart();
            return song;
        }

        private static (OrtmChart Chart, List<OrtmTimingPoint> TimingPoints)? ParseSmNotesBlock(
            string rawValue,
            ParsedStepSong song,
            List<OrtmDiagnostic> warnings)
        {
            string[] fields = rawValue.Split(':');
            if (fields.Length < 6)
                return null;

            string stepsType = fields[0].Trim();
            string description = fields[1].Trim();
            string difficulty = fields[2].Trim();
            string meter = fields[3].Trim();
            string noteData = string.Join(":", fields.Skip(5));

            return BuildChart(
                stepsType,
                ResolveChartName("", difficulty, meter, description),
                song.OffsetSeconds,
                song.Bpms,
                song.Stops,
                song.Scrolls,
                noteData,
                warnings);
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
            ChartNumber offsetSeconds,
            List<(ChartNumber Beat, ChartNumber Bpm)> bpms,
            List<(ChartNumber Beat, ChartNumber Duration)> stops,
            List<(ChartNumber Beat, ChartNumber Multiplier)> scrolls,
            string noteData,
            List<OrtmDiagnostic> warnings)
        {
            int? keyCountOpt = MapStepsTypeToKeyCount(stepsType);
            if (keyCountOpt is not int keyCount)
            {
                warnings.Add(new OrtmDiagnostic("ERR_IMPORT_STEPTYPE_UNSUPPORTED", $"Skipped unsupported step type '{stepsType}'.", chartName));
                return null;
            }

            var timeline = BuildTimingProfile(offsetSeconds, bpms, stops, scrolls);
            var notes = ParseNoteData(noteData, keyCount, timeline);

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

        // An object of a lane by its row; a hold has the row of its end once that is read.
        private readonly record struct StepObject(long Row, byte Lane, OrtmNoteKind Kind, long? EndRow = null);

        private static List<OrtmNote> ParseNoteData(string noteData, int keyCount, StepTimeline timeline)
        {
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
            void Place(long row, int lane, OrtmNoteKind kind)
            {
                if (last[lane] < 0 || objects[last[lane]].Row != row)
                {
                    last[lane] = objects.Count;
                    objects.Add(default);
                }
                objects[last[lane]] = new StepObject(row, (byte)lane, kind);
                if (held[lane] == last[lane]) held[lane] = before[lane];
                if (kind != OrtmNoteKind.Hold) return;
                before[lane] = held[lane];
                held[lane] = last[lane];
            }

            string[] measures = noteData.Split(',');
            for (int measureIndex = 0; measureIndex < measures.Length; measureIndex++)
            {
                var lines = measures[measureIndex]
                    .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(r => r.Trim())
                    .Where(r => r.Length > 0)
                    .ToList();

                for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
                {
                    string line = lines[lineIndex];
                    if (line.Length < keyCount) continue;

                    // The nearest row, halves up.
                    long row = (long)measureIndex * RowsPerMeasure + (2L * RowsPerMeasure * lineIndex + lines.Count) / (2L * lines.Count);
                    for (int col = 0; col < keyCount; col++)
                    {
                        switch (line[col])
                        {
                            case '1':
                                Place(row, col, OrtmNoteKind.Tap);
                                break;
                            case '2':
                            case '4':
                                Place(row, col, OrtmNoteKind.Hold);
                                break;
                            // An end belongs to a start on an earlier row, also when the next hold already begins on its own.
                            case '3':
                                ref int ended = ref (held[col] >= 0 && objects[held[col]].Row == row ? ref before[col] : ref held[col]);
                                if (ended < 0) break;
                                objects[ended] = objects[ended] with { EndRow = row };
                                ended = -1;
                                break;
                            case 'M':
                            case 'm':
                                Place(row, col, OrtmNoteKind.Mine);
                                break;
                        }
                    }
                }
            }

            // A hold without an end is no note. Of notes that start together, the one that ends first comes first.
            return objects
                .Where(placed => placed.Kind != OrtmNoteKind.Hold || placed.EndRow != null)
                .OrderBy(placed => placed.EndRow ?? placed.Row)
                .Select(placed =>
                {
                    long start = timeline.Clock.TicksAt(PlaceOf(placed.Row));
                    if (placed.EndRow is not long endRow) return new OrtmNote(start, placed.Lane, placed.Kind);
                    long length = timeline.Clock.TicksAt(PlaceOf(endRow)) - start;
                    return length > 0
                        ? new OrtmNote(start, placed.Lane, OrtmNoteKind.Hold, length)
                        : new OrtmNote(start, placed.Lane, OrtmNoteKind.Tap);
                })
                .OrderBy(note => note.StartTicks)
                .ToList();
        }

        // The nearest row to a beat that is not negative, halves up.
        private static long RowOf(ChartNumber beat) =>
            (long)((2 * RowsPerBeat * beat.Exact + ChartNumber.One) / (2 * ChartNumber.One));

        private static BeatPlace PlaceOf(long row) => BeatPlace.InMeasure(0, ChartNumber.One, row, RowsPerBeat);

        // The anchors say where the chart's beats stand: one for each tempo change and one where each stop ends.
        private sealed record StepTimeline(
            BeatClock Clock,
            List<OrtmTimingPoint> TimingPoints,
            List<OrtmScrollVelocity> ScrollVelocities,
            List<BeatAnchor> BeatAnchors);

        // Beat 0 is at minus the offset, and a stop holds back every row after its own.
        private static StepTimeline BuildTimingProfile(
            ChartNumber offsetSeconds,
            List<(ChartNumber Beat, ChartNumber Bpm)> rawBpms,
            List<(ChartNumber Beat, ChartNumber Duration)> rawStops,
            List<(ChartNumber Beat, ChartNumber Multiplier)> rawScrolls)
        {
            var stops = LastOfEachRow(rawStops);
            var scrolls = LastOfEachRow(rawScrolls);
            // Trillionths of a second are picoseconds.
            var clock = new BeatClock(
                -offsetSeconds.Exact,
                NormalizeTempos(rawBpms).Select(tempo => (PlaceOf(tempo.Row), tempo.Value)),
                stops.Select(stop => (PlaceOf(stop.Row), stop.Value.Exact)).ToList());

            var timingPoints = new List<OrtmTimingPoint>(clock.TempoCount);
            var anchors = new List<BeatAnchor>(clock.TempoCount + stops.Count);
            for (int i = 0; i < clock.TempoCount; i++)
            {
                BeatPlace beat = clock.BeatOfTempo(i);
                long ticks = clock.TicksAt(beat);
                anchors.Add(new BeatAnchor(ticks, beat.Beats, 60000.0 / clock.Bpm(i)));
                timingPoints.Add(new OrtmTimingPoint
                {
                    TimeTicks = ticks,
                    Bpm = clock.Bpm(i),
                    MeterNumerator = 4,
                    MeterDenominator = 4
                });
            }
            timingPoints = timingPoints.OrderBy(tp => tp.TimeTicks).ToList();

            var svList = new List<OrtmScrollVelocity>();
            foreach (var (row, multiplier) in scrolls)
                svList.Add(new OrtmScrollVelocity(clock.TicksAt(PlaceOf(row)), multiplier.Value));

            int tempo = 0;
            for (int i = 0; i < stops.Count; i++)
            {
                BeatPlace beat = PlaceOf(stops[i].Row);
                long startTicks = clock.TicksAtStop(i);
                long endTicks = clock.TicksAfterStop(i);
                double resumeMultiplier = ActiveScrollMultiplierAt(scrolls, stops[i].Row);
                svList.Add(new OrtmScrollVelocity(startTicks, 0.0));
                if (endTicks > startTicks)
                    svList.Add(new OrtmScrollVelocity(endTicks, resumeMultiplier));
                while (tempo + 1 < clock.TempoCount && clock.BeatOfTempo(tempo + 1).CompareTo(beat) <= 0) tempo++;
                anchors.Add(new BeatAnchor(endTicks, beat.Beats, 60000.0 / clock.Bpm(tempo)));
            }

            if (svList.Count > 1)
                svList = svList.OrderBy(sv => sv.TimeTicks).ToList();

            // Stable, so that of two anchors at one time the later beat stands last.
            return new StepTimeline(clock, timingPoints, svList, anchors.OrderBy(a => a.TimeTicks).ThenBy(a => a.Beat).ToList());
        }

        // The tempos by row, the first one on row 0.
        private static List<(long Row, ChartNumber Value)> NormalizeTempos(List<(ChartNumber Beat, ChartNumber Bpm)> raw)
        {
            var tempos = LastOfEachRow(raw);
            if (tempos.Count == 0) tempos.Add((0, ChartNumber.Whole(120)));
            else if (tempos[0].Row != 0) tempos.Insert(0, (0, tempos[0].Value));
            return tempos;
        }

        // By row, one value for each, of stops too: the one of the latest beat, and for one beat the last one written. Etterna
        // does so for .sm files. In .ssc files it takes the last one written, which is the same where the beats are in order.
        // What stands before the first beat is left out.
        private static List<(long Row, ChartNumber Value)> LastOfEachRow(List<(ChartNumber Beat, ChartNumber Value)> raw)
        {
            var byRow = new SortedDictionary<long, ChartNumber>();
            foreach (var (beat, value) in raw.OrderBy(entry => entry.Beat.Exact))
            {
                if (beat.Exact >= 0) byRow[RowOf(beat)] = value;
            }
            return byRow.Select(entry => (entry.Key, entry.Value)).ToList();
        }

        private static double ActiveScrollMultiplierAt(List<(long Row, ChartNumber Value)> scrolls, long row)
        {
            double active = 1.0;
            for (int i = 0; i < scrolls.Count; i++)
            {
                if (scrolls[i].Row <= row)
                    active = scrolls[i].Value.Value;
                else
                    break;
            }
            return active;
        }

        private static string StripLineComments(string content)
        {
            var sb = new StringBuilder(content.Length);
            using var reader = new StringReader(content);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                int commentIndex = line.IndexOf("//", StringComparison.Ordinal);
                sb.Append(commentIndex >= 0 ? line.AsSpan(0, commentIndex) : line.AsSpan());
                sb.Append('\n');
            }
            return sb.ToString();
        }

        // A tag without its ';' ends before the next '#' that has only blanks in front of it, back to the start of its line or
        // to a ':'. A '#' right behind a ':' belongs to the value.
        private static List<(string Key, string Value)> ParseTags(string content)
        {
            var tags = new List<(string, string)>();
            int i = 0;
            while ((i = content.IndexOf('#', i)) >= 0)
            {
                i++;
                var text = new StringBuilder();
                int colon = -1;
                bool onlyBlanks = true;
                for (; i < content.Length && content[i] != ';'; i++)
                {
                    char ch = content[i];
                    if (ch == '#' && onlyBlanks && content[i - 1] != ':') break;
                    if (ch == '\\' && i + 1 < content.Length)
                    {
                        text.Append(content[++i]);
                        onlyBlanks = false;
                        continue;
                    }
                    if (ch == ':' && colon < 0) colon = text.Length;
                    onlyBlanks = ch is '\n' or ':' || (onlyBlanks && char.IsWhiteSpace(ch));
                    text.Append(ch);
                }

                string tag = text.ToString();
                string key = (colon < 0 ? tag : tag[..colon]).Trim();
                if (key.Length > 0)
                    tags.Add((key, colon < 0 ? "" : tag[(colon + 1)..]));
            }
            return tags;
        }

        private static List<(ChartNumber Beat, ChartNumber Value)> ParseBeatValuePairs(string raw, bool requirePositiveValue)
        {
            var list = new List<(ChartNumber, ChartNumber)>();
            if (string.IsNullOrWhiteSpace(raw)) return list;

            string[] entries = raw.Split(',', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < entries.Length; i++)
            {
                string entry = entries[i].Trim();
                int eq = entry.IndexOf('=');
                if (eq <= 0 || eq >= entry.Length - 1) continue;
                if (!ChartNumber.TryRead(entry[..eq], out ChartNumber beat)) continue;
                if (!ChartNumber.TryRead(entry[(eq + 1)..], out ChartNumber value)) continue;
                if (requirePositiveValue && value.Exact <= 0) continue;
                list.Add((beat, value));
            }
            return list;
        }
    }
}
