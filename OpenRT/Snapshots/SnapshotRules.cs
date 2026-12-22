using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace OpenRT.Snapshots
{
    /// <summary>
    /// A rectangle ignored when two shots are compared, in fractions of the image so it holds at any window size.
    /// </summary>
    /// <param name="Name">What the rectangle hides, for the rules file's readers.</param>
    /// <param name="Shot">The shot names it applies to (<see cref="SnapshotRules.Matches"/>); <c>*</c> for all.</param>
    public sealed record SnapshotMask(string Name, string Shot, double X, double Y, double Width, double Height);

    /// <summary>A tolerance for the shots whose name matches <paramref name="Shot"/>; a null field keeps the rules' default.</summary>
    public sealed record SnapshotTolerance(string Shot, int? PixelThreshold, double? MaxDifferingShare);

    /// <summary>The per-pixel and per-shot limits that apply to one shot.</summary>
    /// <param name="PixelThreshold">A pixel differs when any of its red, green or blue values differs by more than this (0-255).</param>
    /// <param name="MaxDifferingShare">The largest share (0-1) of compared pixels that may differ; 0 allows none.</param>
    public readonly record struct SnapshotLimits(int PixelThreshold, double MaxDifferingShare);

    /// <summary>
    /// What makes two runs of the visual snapshots equal, kept as data in <c>Snapshots/snapshot-rules.json</c>: the rectangles to
    /// ignore, the tolerances, the shots known to change from run to run, and the error codes a run may log.
    /// Shot names in the rules are matched without the <c>NN-</c> number prefix; <c>*</c> stands for any run of characters.
    /// </summary>
    public sealed class SnapshotRules
    {
        public const string FileName = "snapshot-rules.json";

        /// <summary>The rules file next to the program: <c>Snapshots/snapshot-rules.json</c> in the output folder.</summary>
        public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "Snapshots", FileName);

        public int DefaultPixelThreshold { get; }
        public double DefaultMaxDifferingShare { get; }
        public IReadOnlyList<SnapshotMask> Masks { get; }
        public IReadOnlyList<SnapshotTolerance> Tolerances { get; }
        public IReadOnlyList<string> Noisy { get; }
        public IReadOnlyList<string> AllowedErrorCodes { get; }

        public SnapshotRules(int defaultPixelThreshold, double defaultMaxDifferingShare, IReadOnlyList<SnapshotMask> masks,
            IReadOnlyList<SnapshotTolerance> tolerances, IReadOnlyList<string> noisy, IReadOnlyList<string> allowedErrorCodes)
        {
            DefaultPixelThreshold = defaultPixelThreshold;
            DefaultMaxDifferingShare = defaultMaxDifferingShare;
            Masks = masks;
            Tolerances = tolerances;
            Noisy = noisy;
            AllowedErrorCodes = allowedErrorCodes;
        }

        /// <summary>Rules that ignore nothing and allow no difference.</summary>
        public static SnapshotRules Strict { get; } = new(0, 0.0, Array.Empty<SnapshotMask>(), Array.Empty<SnapshotTolerance>(),
            Array.Empty<string>(), Array.Empty<string>());

        /// <summary>Whether <paramref name="shot"/> (a name without the number prefix or extension) is covered by <paramref name="pattern"/>.</summary>
        public static bool Matches(string pattern, string shot) =>
            Regex.IsMatch(shot, "^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public IEnumerable<SnapshotMask> MasksFor(string shot) => Masks.Where(mask => Matches(mask.Shot, shot));

        public bool IsNoisy(string shot) => Noisy.Any(pattern => Matches(pattern, shot));

        public bool IsErrorCodeAllowed(string code) => AllowedErrorCodes.Contains(code, StringComparer.Ordinal);

        /// <summary>
        /// The limits for <paramref name="shot"/>: the defaults, then each matching tolerance in file order, so a later entry
        /// overrides an earlier one field by field.
        /// </summary>
        public SnapshotLimits LimitsFor(string shot)
        {
            int threshold = DefaultPixelThreshold;
            double share = DefaultMaxDifferingShare;
            foreach (var tolerance in Tolerances)
            {
                if (!Matches(tolerance.Shot, shot)) continue;
                threshold = tolerance.PixelThreshold ?? threshold;
                share = tolerance.MaxDifferingShare ?? share;
            }
            return new SnapshotLimits(threshold, share);
        }

        /// <summary>Reads the rules file at <paramref name="path"/>; throws <see cref="InvalidDataException"/> with <c>ERR_SNAPSHOT_RULES_INVALID</c> when it is missing or malformed.</summary>
        public static SnapshotRules Load(string path)
        {
            try
            {
                return Parse(File.ReadAllText(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new InvalidDataException($"ERR_SNAPSHOT_RULES_INVALID: {path}: {ex.Message}", ex);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"{ex.Message} ({path})", ex);
            }
        }

        /// <summary>Parses the rules from JSON text; throws <see cref="InvalidDataException"/> with <c>ERR_SNAPSHOT_RULES_INVALID</c> when it is malformed or a value is out of range.</summary>
        public static SnapshotRules Parse(string json)
        {
            try
            {
                var root = JObject.Parse(json);
                var defaults = root["defaults"] as JObject;
                int threshold = defaults?["pixelThreshold"]?.Value<int>() ?? 8;
                double share = defaults?["maxDifferingShare"]?.Value<double>() ?? 0.0;
                CheckLimits("defaults", threshold, share);

                var masks = new List<SnapshotMask>();
                foreach (var entry in (root["masks"] as JArray) ?? new JArray())
                {
                    string name = entry["name"]?.Value<string>() ?? "mask";
                    double x = Required<double>(entry, "x", name), y = Required<double>(entry, "y", name);
                    double width = Required<double>(entry, "width", name), height = Required<double>(entry, "height", name);
                    if (x < 0 || y < 0 || width <= 0 || height <= 0 || x + width > 1.0 + 1e-9 || y + height > 1.0 + 1e-9)
                        throw Invalid($"mask '{name}' must lie inside the image (fractions from 0 to 1)");
                    masks.Add(new SnapshotMask(name, entry["shot"]?.Value<string>() ?? "*", x, y, width, height));
                }

                var tolerances = new List<SnapshotTolerance>();
                foreach (var entry in (root["tolerances"] as JArray) ?? new JArray())
                {
                    string shot = Required<string>(entry, "shot", "tolerance");
                    int? pixel = entry["pixelThreshold"]?.Value<int>();
                    double? limit = entry["maxDifferingShare"]?.Value<double>();
                    CheckLimits($"tolerance '{shot}'", pixel ?? threshold, limit ?? share);
                    tolerances.Add(new SnapshotTolerance(shot, pixel, limit));
                }

                return new SnapshotRules(threshold, share, masks, tolerances, Strings(root, "noisy"), Strings(root, "allowedErrorCodes"));
            }
            catch (Exception ex) when (ex is JsonException or InvalidCastException or FormatException or OverflowException)
            {
                throw Invalid(ex.Message);
            }
        }

        private static InvalidDataException Invalid(string reason) => new($"ERR_SNAPSHOT_RULES_INVALID: {reason}");

        private static void CheckLimits(string where, int threshold, double share)
        {
            if (threshold is < 0 or > 255) throw Invalid($"{where}: pixelThreshold must be from 0 to 255");
            if (share is < 0.0 or > 1.0) throw Invalid($"{where}: maxDifferingShare must be from 0 to 1");
        }

        private static T Required<T>(JToken entry, string field, string owner)
        {
            var token = entry[field];
            if (token == null || token.Type == JTokenType.Null) throw Invalid($"{owner} needs '{field}'");
            return token.Value<T>()!;
        }

        private static List<string> Strings(JObject root, string field) =>
            ((root[field] as JArray) ?? new JArray()).Select(token => token.Value<string>() ?? throw Invalid($"{field} holds a null entry")).ToList();
    }
}
