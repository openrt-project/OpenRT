using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Storage;

namespace OpenRT.Rating
{
    /// <summary>
    /// The command line that writes the Rhythm Rating of every RhythmTyper map in a folder to a file, so that a program that
    /// lists maps shows the number song select shows (docs/formats/README.md). It opens no window, reads no library, settings or database,
    /// and only reads the folder.
    /// </summary>
    /// <remarks>
    /// The file is UTF-8 with LF line ends, one JSON object per chart, sorted by chart identity:
    /// <c>{"chart": "&lt;identity&gt;", "formula": "&lt;formula&gt;", "rating": 4.25}</c>. The rating is unrounded and
    /// <c>null</c> when the formula gives no number. The formula is equal for two files only when their numbers come from the
    /// same calculator and model.
    /// </remarks>
    public static class MapRatingsCommand
    {
        public const string Flag = "--write-map-ratings";

        /// <summary>The file is written without at least one map or difficulty, each named on the error output.</summary>
        public const int ExitLeftOut = 1;

        /// <summary>The folder or the model could not be read, or the file could not be written.</summary>
        public const int ExitUnusable = 4;

        public const int ExitUsage = 64;

        private const int ProgressEvery = 100;

        // Each worker holds one map at a time, so this also bounds the memory of the run.
        private const int MaxWorkers = 8;

        private const int MaxReasonLength = 300;

        private static readonly StringComparison PathComparison =
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        public static string Usage { get; } = $"OpenRT {Flag} <folder> <file>";

        public static bool IsCommand(string[] args) => args.Length > 0 && args[0] == Flag;

        /// <summary>
        /// Writes the ratings with the model that lies beside the program in <paramref name="programDirectory"/>.
        /// <paramref name="log"/> takes progress and the final count, <paramref name="complain"/> what is wrong or left out.
        /// Returns the process exit code.
        /// </summary>
        public static int Run(string[] args, string programDirectory, Action<string> log, Action<string> complain)
        {
            if (args.Length != 3 || string.IsNullOrWhiteSpace(args[1]) || string.IsNullOrWhiteSpace(args[2]))
            {
                complain($"[ERROR] ERR_RATINGS_USAGE: {Usage}");
                return ExitUsage;
            }

            string folder = Path.GetFullPath(args[1]);
            string output = Path.GetFullPath(args[2]);
            if (!Directory.Exists(folder))
            {
                complain($"[ERROR] ERR_RATINGS_NO_FOLDER: there is no folder {folder}");
                return ExitUnusable;
            }
            string inside = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
            if (output.StartsWith(inside, PathComparison))
            {
                complain($"[ERROR] ERR_RATINGS_FILE_IN_FOLDER: {output} lies in the folder of the maps, which is only read");
                return ExitUnusable;
            }
            // Found now rather than after every map has been rated.
            if (Directory.Exists(output) || !Directory.Exists(Path.GetDirectoryName(output)))
            {
                complain($"[ERROR] ERR_RATINGS_WRITE: {output} is a folder, or the folder for it is missing");
                return ExitUnusable;
            }

            RhythmRatingModel model;
            string formula;
            try
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(programDirectory, "Resources", "Rating", "rr-model.json"));
                using var reader = new StreamReader(new MemoryStream(bytes));
                model = RhythmRatingModel.Parse(reader.ReadToEnd());
                formula = FormulaOf(bytes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or RatingException)
            {
                complain($"[ERROR] ERR_RATINGS_MODEL: the rating model cannot be read: {ex.Message}");
                return ExitUnusable;
            }

            var run = new Rater(folder, model, complain);
            var maps = run.FindMaps();
            log($"[INFO] {maps.Count} maps in {folder}");
            int done = 0;
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, MaxWorkers) };
            Parallel.For(0, maps.Count, options, i =>
            {
                run.Rate(i, maps[i]);
                int count = Interlocked.Increment(ref done);
                if (count % ProgressEvery == 0) log($"[INFO] {count} of {maps.Count} maps");
            });

            var charts = run.Ratings.OrderBy(entry => entry.Key, StringComparer.Ordinal).ToList();
            try
            {
                WriteFile(output, charts.Select(entry => Line(entry.Key, formula, entry.Value.Rating)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                complain($"[ERROR] ERR_RATINGS_WRITE: {output} was not written: {ex.Message}");
                return ExitUnusable;
            }

            int rated = charts.Count(entry => entry.Value.Rating != null);
            log($"[INFO] {output}: {rated} charts with a number, {charts.Count - rated} without one, {run.LeftOut} maps or difficulties left out");
            return run.LeftOut == 0 ? 0 : ExitLeftOut;
        }

        /// <summary>Names the calculator and the model: <see cref="RhythmRating.FormulaVersion"/> and a hash of the model file.</summary>
        internal static string FormulaOf(byte[] model) =>
            $"rr{RhythmRating.FormulaVersion}-{Convert.ToHexStringLower(SHA256.HashData(model))[..16]}";

        /// <summary>One line of the file. The identity and the formula hold no character that JSON escapes.</summary>
        internal static string Line(string chart, string formula, double? rating)
        {
            string number = rating is double value ? value.ToString("R", CultureInfo.InvariantCulture) : "null";
            return $"{{\"chart\": \"{chart}\", \"formula\": \"{formula}\", \"rating\": {number}}}";
        }

        /// <summary>
        /// Writes <paramref name="lines"/> to a temporary file beside <paramref name="path"/> and moves it into place, so a run
        /// that stops leaves an earlier file as it was.
        /// </summary>
        internal static void WriteFile(string path, IEnumerable<string> lines)
        {
            string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { NewLine = "\n" };
                    foreach (string line in lines) writer.WriteLine(line);
                    writer.Flush();
                    stream.Flush(flushToDisk: true);
                }
                FileReplacement.Move(temporary, path, overwrite: true);
            }
            finally
            {
                // Gone after a move; deleting a file that is not there does nothing.
                File.Delete(temporary);
            }
        }

        /// <summary>
        /// The number song select shows for a loaded difficulty at normal speed, before it cuts it to two decimals
        /// (<see cref="ShownRating.Hundredths"/>); null where song select shows no number.
        /// </summary>
        private static double? RatingOf(BeatmapSet set, BeatmapDifficulty difficulty, RhythmRatingModel model)
        {
            var result = RhythmRating.Rate(set, difficulty, 1.0, model);
            return result.Status == RatingStatus.Rated && result.Rr is double rr && double.IsFinite(rr) ? rr : null;
        }

        /// <summary>The maps of one folder and what has been rated of them. <see cref="Rate"/> runs on several threads.</summary>
        private sealed class Rater
        {
            private readonly string folder;
            private readonly RhythmRatingModel model;
            private readonly Action<string> complain;
            private readonly object gate = new();
            private int leftOut;

            public Rater(string folder, RhythmRatingModel model, Action<string> complain)
            {
                this.folder = folder;
                this.model = model;
                this.complain = complain;
            }

            /// <summary>Each chart's rating, and the place in the list of maps it was taken from.</summary>
            public Dictionary<string, (int Map, double? Rating)> Ratings { get; } = new(StringComparer.Ordinal);

            public int LeftOut => leftOut;

            /// <summary>Every .rtm file in the folder and below, by path. A folder that cannot be listed is left out.</summary>
            public List<string> FindMaps()
            {
                var maps = new List<string>();
                var pending = new Stack<string>();
                pending.Push(folder);
                // By where a link leads, so that a link to a folder above is not walked without end.
                var seen = new HashSet<string>(StringComparer.Ordinal) { folder };
                while (pending.TryPop(out string? current))
                {
                    try
                    {
                        maps.AddRange(Directory.EnumerateFiles(current)
                            .Where(file => Path.GetExtension(file).Equals(RtmParser.ArchiveExtension, StringComparison.OrdinalIgnoreCase)));
                        foreach (string below in Directory.EnumerateDirectories(current))
                        {
                            if (seen.Add(new DirectoryInfo(below).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? below))
                                pending.Push(below);
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        LeaveOut(current, "ERR_RATINGS_FOLDER_UNREADABLE", ex.Message);
                    }
                }
                // Of one chart in several maps the first by path is kept, so two runs on one folder agree.
                maps.Sort(StringComparer.Ordinal);
                return maps;
            }

            /// <summary>Rates the charts of the map at <paramref name="path"/>, the <paramref name="index"/>th of the list.</summary>
            public void Rate(int index, string path)
            {
                // Charts of maps from anywhere: whatever one of them breaks is named and the rest goes on.
                try
                {
                    RateMap(index, path);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    LeaveOut(path, "ERR_RATINGS_MAP_UNREADABLE", $"{ex.GetType().Name}: {ex.Message}");
                }
            }

            private void RateMap(int index, string path)
            {
                var identities = OrtmConverter.ReadRtmIdentities(path);
                if (identities.Charts.Count == 0)
                {
                    var reasons = identities.Errors.Count > 0 ? identities.Errors : identities.Refused.Select(r => r.Reason).ToList();
                    LeaveOut(path, reasons.FirstOrDefault()?.Code ?? "ERR_RATINGS_MAP_UNREADABLE",
                        string.Join("; ", reasons.Select(r => r.Message).Distinct()));
                    return;
                }

                // Read the way the library reads it, because the rating takes the timing from what song select reads.
                var set = RtmParser.ReadArchive(path);
                if (set == null)
                {
                    LeaveOut(path, "ERR_RATINGS_MAP_UNREADABLE", "the game cannot read this map");
                    return;
                }

                foreach (var (entry, reason) in identities.Refused) LeaveOut($"{path} ({entry})", reason.Code, reason.Message);

                foreach (var (entry, chart) in identities.Charts)
                {
                    lock (gate)
                    {
                        if (Ratings.TryGetValue(chart, out var earlier) && earlier.Map <= index) continue;
                    }

                    var listed = set.Difficulties.FirstOrDefault(d => d.EntryName == entry);
                    var full = listed == null ? null : RtmParser.ReadDetached(listed);
                    if (full == null)
                    {
                        LeaveOut($"{path} ({entry})", "ERR_RATINGS_DIFFICULTY_UNREADABLE", "the game cannot read this difficulty");
                        continue;
                    }

                    double? rating = RatingOf(set, full, model);
                    lock (gate)
                    {
                        if (!Ratings.TryGetValue(chart, out var earlier) || index < earlier.Map) Ratings[chart] = (index, rating);
                    }
                }
            }

            private void LeaveOut(string what, string code, string reason)
            {
                string name = Path.GetRelativePath(folder, what);
                // Names and messages quote the maps, which can hold line breaks and very long lists.
                string plain = new(reason.Select(c => char.IsControl(c) ? ' ' : c).ToArray());
                if (plain.Length > MaxReasonLength) plain = plain[..MaxReasonLength] + "...";
                string shown = new(name.Select(c => char.IsControl(c) ? ' ' : c).ToArray());
                lock (gate)
                {
                    leftOut++;
                    complain($"[WARN] {code}: left out {shown}: {plain}");
                }
            }
        }
    }
}
