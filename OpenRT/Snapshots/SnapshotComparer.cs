using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using OpenRT.Graphics;

namespace OpenRT.Snapshots
{
    /// <summary>Compares the shots of a visual snapshot run with those of a baseline, by shot name.</summary>
    public static class SnapshotComparer
    {
        /// <summary>The folder inside a run where <see cref="CompareFolders"/> writes its diff images; it is not a shot folder.</summary>
        public const string DiffFolderName = "diff";

        private static readonly Regex NumberPrefix = new(@"^\d+-", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>The name a shot goes by in a comparison: the file name without folder, extension and <c>NN-</c> number prefix.</summary>
        public static string ShotName(string path) => NumberPrefix.Replace(Path.GetFileNameWithoutExtension(path), "");

        /// <summary>The PNG files directly inside <paramref name="folder"/> by shot name; a subfolder (the diff images) is not looked into.</summary>
        public static Dictionary<string, string> IndexShots(string folder)
        {
            var shots = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string file in Directory.EnumerateFiles(folder, "*.png", SearchOption.TopDirectoryOnly).OrderBy(f => f, StringComparer.Ordinal))
                shots[ShotName(file)] = file;
            return shots;
        }

        /// <summary>
        /// Compares every shot of <paramref name="runFolder"/> with the one of the same name in <paramref name="baselineFolder"/>.
        /// A shot in only one of the folders is reported, except that a <paramref name="partialRun"/> (a filtered run) is not
        /// missing the baseline shots it never took. A diff image for each shot with differing pixels is written to
        /// <c>diff/</c> inside the run folder.
        /// </summary>
        public static SnapshotReport CompareFolders(string baselineFolder, string runFolder, SnapshotRules rules, bool partialRun)
        {
            var baseline = IndexShots(baselineFolder);
            var run = IndexShots(runFolder);
            string diffFolder = Path.Combine(runFolder, DiffFolderName);
            // The diff images describe this comparison only.
            if (Directory.Exists(diffFolder))
            {
                foreach (string old in Directory.EnumerateFiles(diffFolder, "*.png")) File.Delete(old);
            }

            var names = baseline.Keys.Union(run.Keys).OrderBy(n => n, StringComparer.Ordinal).ToList();
            var results = new ShotResult?[names.Count];
            // A comparison decodes two PNGs and walks every pixel, which dominates the time of a full run.
            Parallel.For(0, names.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount) }, i =>
            {
                string name = names[i];
                bool inBaseline = baseline.TryGetValue(name, out string? baselinePath);
                bool inRun = run.TryGetValue(name, out string? runPath);
                if (!inRun)
                {
                    if (!partialRun) results[i] = new ShotResult(name, ShotVerdict.OnlyInBaseline, 0, 0, 0.0);
                    return;
                }
                if (!inBaseline)
                {
                    results[i] = new ShotResult(name, ShotVerdict.OnlyInRun, 0, 0, 0.0);
                    return;
                }

                try
                {
                    var baselineStatus = ImageDecoding.DecodeFile(baselinePath!, out RgbaImage? baselineImage);
                    var runStatus = ImageDecoding.DecodeFile(runPath!, out RgbaImage? runImage);
                    if (baselineImage == null || runImage == null)
                    {
                        string which = baselineImage == null ? $"baseline shot: {baselineStatus}" : $"run shot: {runStatus}";
                        results[i] = new ShotResult(name, ShotVerdict.Unreadable, 0, 0, 0.0, which);
                        return;
                    }
                    var (result, diff) = Compare(baselineImage, runImage, name, rules, makeDiffImage: true);
                    if (diff != null)
                    {
                        Directory.CreateDirectory(diffFolder);
                        string diffPath = Path.Combine(diffFolder, name + ".png");
                        PngFile.Write(diffPath, diff.Pixels, diff.Width, diff.Height);
                        result = result with { DiffImagePath = diffPath };
                    }
                    results[i] = result;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    results[i] = new ShotResult(name, ShotVerdict.Unreadable, 0, 0, 0.0, ex.Message);
                }
            });
            return new SnapshotReport(results.OfType<ShotResult>().ToList());
        }

        /// <summary>
        /// Compares two images of one shot under the rules for <paramref name="shot"/>: the masked rectangles are left out, a pixel
        /// differs when a color value moves by more than the threshold, and the shot passes when the share of differing pixels
        /// is within the cap. The diff image (null when nothing differs, or the sizes do) shows the run dimmed with differing
        /// pixels in red and masked areas in blue.
        /// </summary>
        public static (ShotResult Result, RgbaImage? Diff) Compare(RgbaImage baseline, RgbaImage run, string shot, SnapshotRules rules, bool makeDiffImage)
        {
            var limits = rules.LimitsFor(shot);
            bool noisy = rules.IsNoisy(shot);

            if (baseline.Width != run.Width || baseline.Height != run.Height)
            {
                string detail = $"baseline is {baseline.Width}x{baseline.Height}, run is {run.Width}x{run.Height}";
                return (new ShotResult(shot, noisy ? ShotVerdict.Noisy : ShotVerdict.SizeMismatch, 0, 0, limits.MaxDifferingShare, detail), null);
            }

            int width = run.Width, height = run.Height;
            var masked = new bool[width * height];
            foreach (var mask in rules.MasksFor(shot))
            {
                int x0 = Math.Clamp((int)Math.Floor(mask.X * width), 0, width), x1 = Math.Clamp((int)Math.Ceiling((mask.X + mask.Width) * width), 0, width);
                int y0 = Math.Clamp((int)Math.Floor(mask.Y * height), 0, height), y1 = Math.Clamp((int)Math.Ceiling((mask.Y + mask.Height) * height), 0, height);
                for (int y = y0; y < y1; y++) Array.Fill(masked, true, y * width + x0, x1 - x0);
            }

            var before = baseline.Pixels;
            var after = run.Pixels;

            var diffPixels = makeDiffImage ? new RgbaPixel[width * height] : null;
            long compared = 0, differing = 0;
            for (int i = 0; i < before.Length; i++)
            {
                if (masked[i])
                {
                    if (diffPixels != null) diffPixels[i] = new RgbaPixel(40, 60, 200, 255);
                    continue;
                }
                compared++;
                var a = before[i];
                var b = after[i];
                bool differs = Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B))) > limits.PixelThreshold;
                if (differs) differing++;
                if (diffPixels != null)
                    diffPixels[i] = differs ? new RgbaPixel(255, 0, 60, 255) : new RgbaPixel((byte)(b.R / 3), (byte)(b.G / 3), (byte)(b.B / 3), 255);
            }

            double share = compared == 0 ? 0.0 : (double)differing / compared;
            ShotVerdict verdict = differing == 0 ? ShotVerdict.Same
                : share <= limits.MaxDifferingShare ? ShotVerdict.Allowed
                : noisy ? ShotVerdict.Noisy
                : ShotVerdict.Different;

            RgbaImage? diff = diffPixels != null && differing > 0 ? new RgbaImage(diffPixels, width, height) : null;
            return (new ShotResult(shot, verdict, differing, compared, limits.MaxDifferingShare), diff);
        }
    }
}
