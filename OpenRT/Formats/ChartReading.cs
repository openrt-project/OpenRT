using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace OpenRT.Formats
{
    /// <summary>
    /// Identifies one format-specific chart reader stored in <c>chart_readers</c>.
    /// </summary>
    public readonly record struct ChartReaderSpec(string Format, string Version, int Revision);

    /// <summary>
    /// Version of how OpenRT turns chart files into notes and timing (<c>docs/versions/chart-reading.md</c>).
    /// </summary>
    public static class ChartReading
    {
        /// <summary>
        /// The dated version of the chart reader, or <c>draft</c> while it can still change.
        /// </summary>
        public const string Version = "2026-12-31";

        public const string FormatRtm = "rtm";
        public const string FormatOrtm = "ortm";
        public const string FormatOsu = "osu";
        public const string FormatStep = "step";
        public const string FormatBms = "bms";

        // Per-format revisions. Bumping one invalidates only sets of that format in the library database.
        public const int RtmRevision = 1;
        public const int OrtmRevision = 0;
        public const int OsuRevision = 0;
        public const int StepRevision = 0;
        public const int BmsRevision = 0;

        /// <summary>Current reader descriptor for a canonical <c>chart_readers.format</c> identifier.</summary>
        public static ChartReaderSpec ReaderFor(string format) => format switch
        {
            FormatRtm => new ChartReaderSpec(FormatRtm, Version, RtmRevision),
            FormatOrtm => new ChartReaderSpec(FormatOrtm, Version, OrtmRevision),
            FormatOsu => new ChartReaderSpec(FormatOsu, Version, OsuRevision),
            FormatStep => new ChartReaderSpec(FormatStep, Version, StepRevision),
            FormatBms => new ChartReaderSpec(FormatBms, Version, BmsRevision),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "ERR_CHART_READER_UNKNOWN_FORMAT: unknown chart reader format.")
        };

        /// <summary>Every format reader registered by this build.</summary>
        public static IReadOnlyList<ChartReaderSpec> AllReaders { get; } = new[]
        {
            ReaderFor(FormatRtm),
            ReaderFor(FormatOrtm),
            ReaderFor(FormatOsu),
            ReaderFor(FormatStep),
            ReaderFor(FormatBms)
        };

        /// <summary>Maps an <see cref="IChartImporter.FormatId"/> to its canonical <c>chart_readers.format</c> value.</summary>
        public static string? FormatForImporterId(string? importerFormatId) => importerFormatId switch
        {
            "mania" => FormatOsu,
            "step" => FormatStep,
            "measure" => FormatBms,
            _ => null
        };

        /// <summary>Length of a lowercase hexadecimal MD5 digest for BMS/BME/BML/PMS chart identification.</summary>
        public const int Md5HexLength = 32;

        /// <summary>Computes the 64-character lowercase SHA-256 hex digest of a source chart file's raw bytes.</summary>
        public static string Sha256Of(ReadOnlySpan<byte> bytes) =>
            Convert.ToHexStringLower(SHA256.HashData(bytes));

        /// <summary>
        /// Computes the 32-character lowercase MD5 hex digest of a BMS/BME/BML/PMS chart file's raw bytes.
        /// MD5 is used solely for compatibility with BMS chart lookup tables and never for security or integrity.
        /// </summary>
        [SuppressMessage("Security", "CA5351:Do Not Use Broken Cryptographic Algorithms", Justification = "BMS chart identification uses raw-file MD5 by ecosystem convention; SHA-256 is stored alongside it.")]
        public static string Md5Of(ReadOnlySpan<byte> bytes) =>
            Convert.ToHexStringLower(MD5.HashData(bytes));

        /// <summary>Whether <paramref name="hex"/> is 32 lowercase hexadecimal characters.</summary>
        public static bool IsValidMd5Hex([NotNullWhen(true)] string? hex) =>
            hex is { Length: Md5HexLength } && !hex.AsSpan().ContainsAnyExcept("0123456789abcdef");
    }
}
