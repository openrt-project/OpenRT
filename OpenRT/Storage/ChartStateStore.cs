using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace OpenRT.Storage
{
    /// <summary>
    /// Per-difficulty player state keyed by binary SHA-256 <c>chart_hash</c> (<c>chart_state</c>).
    /// Omitting a foreign key to <c>charts</c> preserves local audio offsets across library re-imports,
    /// folder renames, and per-difficulty audio changes.
    /// <para>
    /// Writes route through <see cref="DatabaseWriteQueue"/> when supplied so update and draw threads
    /// never wait on SQLite; callers keep an in-memory cache synchronized with writes.
    /// </para>
    /// </summary>
    public sealed class ChartStateStore
    {
        public const int MinAudioOffsetMs = -500;
        public const int MaxAudioOffsetMs = 500;
        public const int CoarseStepMs = 5;
        public const int FineStepMs = 1;
        public const int ChartHashByteLength = 32;
        public const int ChartHashHexLength = ChartHashByteLength * 2;

        private const string UpsertOffsetSql =
            "INSERT INTO chart_state (chart_hash, audio_offset_ms) VALUES ($chart_hash, $audio_offset_ms) " +
            "ON CONFLICT(chart_hash) DO UPDATE SET audio_offset_ms = excluded.audio_offset_ms;";

        private const string DeleteOffsetSql =
            "DELETE FROM chart_state WHERE chart_hash = $chart_hash;";

        private const string SelectOffsetSql =
            "SELECT audio_offset_ms FROM chart_state WHERE chart_hash = $chart_hash LIMIT 1;";

        private const string SelectAllOffsetsSql =
            "SELECT chart_hash, audio_offset_ms FROM chart_state WHERE audio_offset_ms != 0;";

        public OpenRtDatabase Database { get; }
        public DatabaseWriteQueue? WriteQueue { get; }

        public ChartStateStore(OpenRtDatabase database, DatabaseWriteQueue? writeQueue = null)
        {
            ArgumentNullException.ThrowIfNull(database);
            Database = database;
            WriteQueue = writeQueue;
        }

        /// <summary>Clamps a local beatmap audio offset to <c>[-500, +500]</c> ms.</summary>
        public static int ClampAudioOffset(int offsetMs) => Math.Clamp(offsetMs, MinAudioOffsetMs, MaxAudioOffsetMs);

        /// <summary>Formats a signed millisecond offset through <see cref="Texts.Common.TimeMilliseconds"/> (e.g. <c>+15 ms</c>, <c>-5 ms</c>, <c>0 ms</c>).</summary>
        public static string FormatSignedMilliseconds(int offsetMs)
        {
            string number = offsetMs > 0
                ? "+" + offsetMs.ToString(CultureInfo.InvariantCulture)
                : offsetMs.ToString(CultureInfo.InvariantCulture);
            return Texts.Common.TimeMilliseconds(number);
        }

        /// <summary>Normalizes a valid 64-character hex SHA-256 chart hash to lowercase, or returns null when absent or malformed.</summary>
        public static string? NormalizeChartHash(string? chartHash)
        {
            if (!TryHexToBlob(chartHash, out byte[] blob))
                return null;
            return Convert.ToHexStringLower(blob);
        }

        /// <summary>Reads every non-zero local audio offset stored in <c>chart_state</c>, keyed by lowercase hex <c>chart_hash</c>.</summary>
        public Dictionary<string, int> LoadAudioOffsets()
        {
            var offsets = new Dictionary<string, int>(StringComparer.Ordinal);
            using var conn = Database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = SelectAllOffsetsSql;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                string hex = LibraryStore.BlobToHex(reader, 0);
                if (hex.Length != ChartHashHexLength) continue;
                int offset = ClampAudioOffset((int)Math.Clamp(reader.GetInt64(1), int.MinValue, int.MaxValue));
                if (offset != 0) offsets[hex] = offset;
            }
            return offsets;
        }

        /// <summary>Reads the stored local audio offset for <paramref name="chartHash"/>, returning 0 when absent or invalid.</summary>
        public int GetAudioOffset(string? chartHash)
        {
            if (!TryHexToBlob(chartHash, out byte[] blob))
                return 0;

            using var conn = Database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = SelectOffsetSql;
            cmd.Parameters.Add("$chart_hash", SqliteType.Blob).Value = blob;
            object? raw = cmd.ExecuteScalar();
            if (raw is null or DBNull) return 0;
            long stored = Convert.ToInt64(raw, CultureInfo.InvariantCulture);
            return ClampAudioOffset((int)Math.Clamp(stored, int.MinValue, int.MaxValue));
        }

        /// <summary>
        /// Persists the local audio offset for <paramref name="chartHash"/> (clamped to <c>[-500, +500]</c> ms).
        /// Storing 0 removes the row. Returns false without writing when the hash is invalid, the database is read-only,
        /// or the write queue cannot accept more work.
        /// </summary>
        public bool TrySetAudioOffset(string? chartHash, int offsetMs, Action<bool>? settled = null)
        {
            if (!TryHexToBlob(chartHash, out byte[] blob))
                return false;

            int clamped = ClampAudioOffset(offsetMs);
            return TryWrite((conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                if (clamped == 0)
                {
                    cmd.CommandText = DeleteOffsetSql;
                    cmd.Parameters.Add("$chart_hash", SqliteType.Blob).Value = blob;
                }
                else
                {
                    cmd.CommandText = UpsertOffsetSql;
                    cmd.Parameters.Add("$chart_hash", SqliteType.Blob).Value = blob;
                    cmd.Parameters.Add("$audio_offset_ms", SqliteType.Integer).Value = clamped;
                }
                cmd.ExecuteNonQuery();
            }, settled);
        }

        private bool TryWrite(Action<SqliteConnection, SqliteTransaction> work, Action<bool>? settled = null)
        {
            if (!Database.IsWritable)
                return false;

            if (WriteQueue != null)
                return WriteQueue.TryEnqueue(work, settled);

            Database.ExecuteWriteTransaction(work);
            settled?.Invoke(true);
            return true;
        }

        private static bool TryHexToBlob(string? hex, out byte[] blob)
        {
            blob = Array.Empty<byte>();
            if (string.IsNullOrWhiteSpace(hex))
                return false;
            string trimmed = hex.Trim();
            if (trimmed.Length != ChartHashHexLength)
                return false;
            try
            {
                blob = Convert.FromHexString(trimmed);
                return blob.Length == ChartHashByteLength;
            }
            catch (FormatException)
            {
                return false;
            }
        }
    }
}
