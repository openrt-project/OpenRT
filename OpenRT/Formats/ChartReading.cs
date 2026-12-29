using System;
using System.Security.Cryptography;

namespace OpenRT.Formats
{
    /// <summary>
    /// Version of how OpenRT turns chart files into notes and timing (<c>docs/versions/chart-reading.md</c>).
    /// </summary>
    public static class ChartReading
    {
        /// <summary>
        /// The dated version of the chart reader, or <c>chart-reading draft</c> while it can still change.
        /// </summary>
        public const string Version = "chart-reading draft";

        /// <summary>Computes the 64-character lowercase SHA-256 hex digest of a source chart file's raw bytes.</summary>
        public static string Sha256Of(ReadOnlySpan<byte> bytes) =>
            Convert.ToHexStringLower(SHA256.HashData(bytes));
    }
}
