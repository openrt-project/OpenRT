using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using OpenRT.Configuration;

namespace OpenRT.UI.Screens
{
    /// <summary>One line of an import report as the settings screen lists it.</summary>
    /// <param name="Outcome">The outcome's name ("Applied").</param>
    /// <param name="Detail">The report's explanation, or for an ignored setting without one, the reason it is not imported.</param>
    public sealed record ImportEntryView(string Path, string Outcome, ImportOutcome Kind, string Detail);

    /// <summary>What the Import section shows after a file was chosen: a headline, a count per outcome and the report's lines.</summary>
    public sealed record ImportSummaryView(bool Failed, string Headline, IReadOnlyList<(string Label, int Count)> Counts, IReadOnlyList<ImportEntryView> Entries);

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
