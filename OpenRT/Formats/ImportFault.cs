using System.Linq;

namespace OpenRT.Formats
{
    /// <summary>A failure of an import that the screen says in the game's own words.</summary>
    public enum ImportFaultKind
    {
        NoCharts,
        NoPlayableCharts,
        AudioMissing,
        TooLarge,
        Unreadable,
        Unwritable
    }

    /// <summary>What an <see cref="OrtmDiagnostic"/> is about, for the screen that words it.</summary>
    /// <param name="Value">What the words name: the package, the missing file or the system's message.</param>
    public sealed record ImportFault(ImportFaultKind Kind, string Value);

    internal static class ImportFaults
    {
        /// <summary>A copy of <paramref name="failure"/> whose errors say what they are about.</summary>
        public static ChartImportResult Because(this ChartImportResult failure, ImportFaultKind kind, string value) =>
            failure with { Errors = failure.Errors.Select(error => error with { Fault = new ImportFault(kind, value) }).ToArray() };
    }
}
