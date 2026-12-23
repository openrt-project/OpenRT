using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Notifications;

namespace OpenRT.UI.Screens
{
    /// <summary>One line of an import report as the settings screen lists it.</summary>
    /// <param name="Outcome">The outcome's name ("Applied").</param>
    /// <param name="Detail">The report's explanation, or for an ignored setting without one, the reason it is not imported.</param>
    public sealed record ImportEntryView(string Path, string Outcome, ImportOutcome Kind, string Detail)
    {
        /// <summary>The setting in a player's words; the line shows this instead of <see cref="Path"/>.</summary>
        public string Name => RtSettingsSchema.NameOf(Path);
    }

    /// <summary>What the Import section shows after a file was chosen: a headline, a count per outcome and the report's lines.</summary>
    public sealed record ImportSummaryView(bool Failed, string Headline, IReadOnlyList<(string Label, int Count)> Counts, IReadOnlyList<ImportEntryView> Entries);

    /// <summary>
    /// What a Rhythm Typer skin sets that OpenRT does not show or play, told to the player who adds it. The skin's files
    /// keep all of it, so an export gives it back.
    /// </summary>
    public static class SkinImportSummary
    {
        public const string Title = "Not all of this skin is used";

        // Long enough to read a few sentences.
        private const double ShownMs = 9000.0;

        private static readonly string[] SingleKeyColourTables = { "keyColors", "keyPressedColors", "keyBorderColors", "keyLabelColors" };

        private static readonly string[] ColourTables =
            SingleKeyColourTables.Concat(new[] { "keyApproachCircles", "keyHoldNotes", "keyHoldNotesActive" }).ToArray();

        /// <summary>One sentence per thing left out of <paramref name="skin"/>, a skin file's document; empty when nothing is.</summary>
        public static IReadOnlyList<string> Notes(JObject skin)
        {
            ArgumentNullException.ThrowIfNull(skin);
            var notes = new List<string>();

            var unused = new List<string>();
            if (HasEntries(skin["keys"])) unused.Add("key pictures");
            if (HasEntries(skin["judgments"])) unused.Add("judgment pictures");
            if (HasEntries(skin["sounds"]) || HasEntries(skin["hitsounds"])) unused.Add("sounds");
            if (unused.Count > 0) notes.Add($"OpenRT does not show or play its {Listed(unused)} yet.");

            if (skin["colors"] is not JObject colours) return notes;

            if (HasEntries(colours["keyHoverColors"]) || colours["keyHoverColor"] != null || colours["keyLabelHoverColor"] != null)
                notes.Add("Colors for a hovered key are not used.");
            if (colours["keyColor"] is { Type: not JTokenType.Null } && HasSingleKeyColours(colours))
                notes.Add("It has one color for all keys, so its colors for single keys are not used.");
            if (colours["simultaneousNoteGlowColor"] is { Type: not JTokenType.Null } glow && IsReadableColour(glow)
                && !SameColour(glow, colours["simultaneousNoteColor"]))
                notes.Add("Notes hit together have one color, without a separate glow.");
            if (HasUnreadableColour(colours))
                notes.Add("Some of its colors cannot be read and show as white.");
            return notes;
        }

        /// <summary>
        /// Posts what the skin in <paramref name="folder"/> has that is not used. Nothing is posted for a skin that is used
        /// whole, or for one that is no folder with a readable skin file.
        /// </summary>
        public static void Post(NotificationOverlay toasts, string? folder)
        {
            ArgumentNullException.ThrowIfNull(toasts);
            if (folder == null || !Directory.Exists(folder)) return;
            IReadOnlyList<string> notes;
            try
            {
                notes = Notes(SkinFile.ReadDocument(folder));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Console.WriteLine($"[WARN] ERR_SKIN_IMPORT_SUMMARY_UNREADABLE: {folder}: {ex.Message}");
                return;
            }
            if (notes.Count > 0) toasts.Post(Title, string.Join(" ", notes), ToastType.Info, ShownMs);
        }

        private static bool HasEntries(JToken? token) => token is JObject { Count: > 0 };

        private static string Listed(IReadOnlyList<string> items) =>
            items.Count == 1 ? items[0] : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";

        // An entry that repeats keyColor is what an export writes for a key without a color of its own.
        private static bool HasSingleKeyColours(JObject colours) =>
            SingleKeyColourTables.Any(table => colours[table] is JObject entries && entries.Properties().Any(entry =>
                table != "keyColors" || !SameColour(entry.Value, colours["keyColor"])));

        private static bool SameColour(JToken colour, JToken? other) =>
            other != null && IsReadableColour(colour) && IsReadableColour(other)
            && HexColour.SameShade(Colour4.FromObject(Plain(colour), Colour4.White), Colour4.FromObject(Plain(other), Colour4.White));

        // The casts keep a text a string: JToken converts from string, which would turn it back into a token.
        private static object? Plain(JToken token) => token.Type == JTokenType.String ? (object?)token.Value<string>() : (object)token;

        private static bool HasUnreadableColour(JObject colours)
        {
            foreach (var property in colours.Properties())
            {
                if (ColourTables.Contains(property.Name))
                {
                    if (property.Value is JObject entries && entries.Properties().Any(entry => !IsReadableColour(entry.Value))) return true;
                }
                else if (property.Name.EndsWith("Color", StringComparison.Ordinal) || property.Name is "border" or "label" or "approachCircle" or "holdNote" or "holdNoteActive")
                {
                    if (!IsReadableColour(property.Value)) return true;
                }
            }
            return false;
        }

        // The forms Colour4.FromObject reads; anything else draws as white.
        private static bool IsReadableColour(JToken token)
        {
            if (token.Type == JTokenType.Null) return true;
            if (token is JObject channels)
                return new[] { "r", "g", "b", "a" }.All(name => channels[name] is not { } value || value.Type is JTokenType.Integer or JTokenType.Float);
            if (token.Type != JTokenType.String) return false;
            string text = token.Value<string>()!.Trim();
            if (text.StartsWith("rgb", StringComparison.OrdinalIgnoreCase)) return true;
            string digits = text.TrimStart('#');
            return digits.Length is 3 or 6 or 8 && digits.All(Uri.IsHexDigit);
        }
    }

    /// <summary>Turns the result of reading a Rhythm Typer settings file into what the Import section shows.</summary>
    public static class ImportSummary
    {
        public const string FinishedHeadline = "Import finished";
        public const string NotAnExportHeadline = "This file is not a Rhythm Typer settings export";

        /// <summary>The summary of a report: every outcome counted (zero included), in the order of <see cref="ImportOutcome"/>, and every entry in report order.</summary>
        public static ImportSummaryView Of(ImportReport report)
        {
            var counts = System.Enum.GetValues<ImportOutcome>().Select(o => (o.ToString(), report.Count(o))).ToList();
            var entries = report.Entries.Select(e => new ImportEntryView(e.Path, e.Outcome.ToString(), e.Outcome, DetailOf(e))).ToList();
            return new ImportSummaryView(false, FinishedHeadline, counts, entries);
        }

        /// <summary>The summary of a file that is not a settings export: a failed card without counts or entries.</summary>
        public static ImportSummaryView NotAnExport() =>
            new(true, NotAnExportHeadline, new List<(string, int)>(), new List<ImportEntryView>());

        private static string DetailOf(ImportReportEntry entry)
        {
            if (entry.Detail.Length > 0 || entry.Reason is not { } reason) return entry.Detail;
            // "NotSupportedYet" reads "Not supported yet".
            string words = Regex.Replace(reason.ToString(), "(?<=[a-z])(?=[A-Z])", " ").ToLowerInvariant();
            return char.ToUpperInvariant(words[0]) + words[1..];
        }
    }
}
