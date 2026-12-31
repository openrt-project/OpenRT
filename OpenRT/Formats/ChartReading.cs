using System;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace OpenRT.Formats
{
    /// <summary>
    /// Version of how OpenRT turns chart files into notes and timing (<c>docs/versions/chart-reading.md</c>).
    /// </summary>
    public static class ChartReading
    {
        /// <summary>
        /// The dated version of the chart reader, or <c>draft</c> while it can still change.
        /// </summary>
        public const string Version = "2026-12-31";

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
