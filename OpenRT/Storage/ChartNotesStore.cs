using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Storage
{
    /// <summary>
    /// Stores and loads GZip-compressed canonical <see cref="NotesIdentity"/> text once per chart identity in SQLite
    /// (<c>chart_notes</c>), preserving <c>scratch_mask</c> and <c>two_halves</c>. Every load verifies
    /// <c>SHA256(bytes) == chart_hash</c> and refuses tampered or corrupted blobs without throwing.
    /// </summary>
    public sealed class ChartNotesStore
    {
        /// <summary>Maximum decompressed canonical notes text size accepted on load (64 MiB).</summary>
        public const int MaxUncompressedBytes = 64 * 1024 * 1024;

        private const string InsertSql = """
            INSERT OR IGNORE INTO chart_notes (chart_hash, notes_blob, scratch_mask, two_halves)
            VALUES ($chart_hash, $notes_blob, $scratch_mask, $two_halves);
            """;

        private const string SelectSql = """
            SELECT notes_blob, scratch_mask, two_halves
            FROM chart_notes
            WHERE chart_hash = $chart_hash
            LIMIT 1;
            """;

        private const string ExistsSql = """
            SELECT 1
            FROM chart_notes
            WHERE chart_hash = $chart_hash
            LIMIT 1;
            """;

        public OpenRtDatabase Database { get; }
        public DatabaseWriteQueue? WriteQueue { get; }

        public ChartNotesStore(OpenRtDatabase database, DatabaseWriteQueue? writeQueue = null)
        {
            ArgumentNullException.ThrowIfNull(database);
            Database = database;
            WriteQueue = writeQueue;
        }

        /// <summary>
        /// Saves the canonical notes text of <paramref name="difficulty"/> once under its chart identity. No-op when
        /// read-only, unloaded, or without an identity.
        /// </summary>
        public Task SaveAsync(BeatmapDifficulty difficulty, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(difficulty);
            cancellationToken.ThrowIfCancellationRequested();
            if (!Database.IsWritable || !difficulty.IsLoaded || difficulty.HasNoIdentity)
                return Task.CompletedTask;

            if (!NotesIdentity.TryWriteText(JudgedChart.From(difficulty), out string? text, out _, out _))
                return Task.CompletedTask;

            string hash = NotesIdentity.HashOf(text);
            byte[] compressed = Compress(Encoding.ASCII.GetBytes(text));
            ulong scratchMask = difficulty.Mode == GameMode.Vsrg ? difficulty.ScratchMask : 0UL;
            bool twoHalves = difficulty.Mode == GameMode.Vsrg && difficulty.TwoHalves;
            return SaveCompressedAsync(hash, compressed, scratchMask, twoHalves, cancellationToken);
        }

        /// <summary>Synchronous best-effort save of a loaded chart's canonical notes; logs and swallows storage failures.</summary>
        public bool TrySave(BeatmapDifficulty difficulty)
        {
            try
            {
                if (!Database.IsWritable || !difficulty.IsLoaded || difficulty.HasNoIdentity)
                    return false;
                if (!NotesIdentity.TryWriteText(JudgedChart.From(difficulty), out string? text, out _, out _))
                    return false;

                string hash = NotesIdentity.HashOf(text);
                byte[] compressed = Compress(Encoding.ASCII.GetBytes(text));
                ulong scratchMask = difficulty.Mode == GameMode.Vsrg ? difficulty.ScratchMask : 0UL;
                bool twoHalves = difficulty.Mode == GameMode.Vsrg && difficulty.TwoHalves;
                SaveCompressedAsync(hash, compressed, scratchMask, twoHalves).GetAwaiter().GetResult();
                return true;
            }
            catch (Exception ex) when (ex is SqliteException or IOException or ObjectDisposedException or InvalidOperationException)
            {
                Console.WriteLine($"[WARN] ERR_CHART_NOTES_SAVE_FAILED: {difficulty.ChartHash}: {ex.Message}");
                return false;
            }
        }

        /// <summary>Whether compressed notes are stored for <paramref name="chartHash"/>.</summary>
        public bool HasNotes(string? chartHash)
        {
            if (!NotesIdentity.IsValidHex(chartHash))
                return false;
            try
            {
                using var conn = Database.CreateConnection();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = ExistsSql;
                cmd.Parameters.AddWithValue("$chart_hash", chartHash);
                return cmd.ExecuteScalar() != null;
            }
            catch (Exception ex) when (ex is SqliteException or ObjectDisposedException)
            {
                Console.WriteLine($"[WARN] ERR_CHART_NOTES_READ_FAILED: {chartHash}: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Loads, decompresses, and verifies the canonical notes text stored for <paramref name="chartHash"/>,
        /// reconstructing a playable and judgeable <see cref="BeatmapDifficulty"/>. Returns null if absent, corrupted, or
        /// failing SHA-256 verification.
        /// </summary>
        public BeatmapDifficulty? LoadDifficulty(
            string? chartHash,
            long firstTicks = 0,
            double overallDifficulty = 5.0,
            string? name = null,
            BeatmapSet? parentSet = null)
        {
            if (!TryLoadVerifiedText(chartHash, out string? text, out ulong scratchMask, out bool twoHalves))
                return null;

            if (!NotesIdentity.TryParse(
                text,
                firstTicks,
                overallDifficulty,
                scratchMask,
                twoHalves,
                out BeatmapDifficulty? difficulty,
                out string? fault,
                name,
                parentSet))
            {
                Console.WriteLine($"[WARN] ERR_CHART_NOTES_CORRUPT: {chartHash}: {fault}");
                return null;
            }

            return difficulty;
        }

        /// <summary>
        /// Reads and verifies the canonical ASCII notes text for <paramref name="chartHash"/>, checking
        /// <c>SHA256(bytes) == chartHash</c>. Returns false when missing or tampered.
        /// </summary>
        internal bool TryLoadVerifiedText(
            string? chartHash,
            out string? text,
            out ulong scratchMask,
            out bool twoHalves)
        {
            text = null;
            scratchMask = 0UL;
            twoHalves = false;
            if (!NotesIdentity.IsValidHex(chartHash))
                return false;

            byte[]? blob = null;
            try
            {
                using var conn = Database.CreateConnection();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = SelectSql;
                cmd.Parameters.AddWithValue("$chart_hash", chartHash);
                using var reader = cmd.ExecuteReader();
                if (!reader.Read())
                    return false;
                blob = (byte[])reader.GetValue(0);
                scratchMask = unchecked((ulong)reader.GetInt64(1));
                twoHalves = reader.GetInt64(2) != 0;
            }
            catch (Exception ex) when (ex is SqliteException or ObjectDisposedException or InvalidCastException)
            {
                Console.WriteLine($"[WARN] ERR_CHART_NOTES_READ_FAILED: {chartHash}: {ex.Message}");
                return false;
            }

            if (blob == null || blob.Length == 0)
            {
                Console.WriteLine($"[WARN] ERR_CHART_NOTES_CORRUPT: {chartHash}: stored blob is empty.");
                return false;
            }

            if (!TryDecompressBounded(blob, MaxUncompressedBytes, out byte[]? rawBytes))
            {
                Console.WriteLine($"[WARN] ERR_CHART_NOTES_CORRUPT: {chartHash}: failed to decompress notes blob.");
                return false;
            }

            string actualHash = Convert.ToHexStringLower(SHA256.HashData(rawBytes!));
            if (!string.Equals(actualHash, chartHash, StringComparison.Ordinal))
            {
                Console.WriteLine($"[WARN] ERR_CHART_NOTES_CORRUPT: {chartHash}: SHA-256 mismatch (found {actualHash}).");
                return false;
            }

            text = Encoding.UTF8.GetString(rawBytes!);
            return true;
        }

        private Task SaveCompressedAsync(
            string chartHash,
            byte[] compressed,
            ulong scratchMask,
            bool twoHalves,
            CancellationToken cancellationToken = default)
        {
            void Write(SqliteConnection conn, SqliteTransaction tx)
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = InsertSql;
                cmd.Parameters.AddWithValue("$chart_hash", chartHash);
                cmd.Parameters.AddWithValue("$notes_blob", compressed);
                cmd.Parameters.AddWithValue("$scratch_mask", unchecked((long)scratchMask));
                cmd.Parameters.AddWithValue("$two_halves", twoHalves ? 1 : 0);
                cmd.ExecuteNonQuery();
            }

            if (WriteQueue != null)
                return WriteQueue.EnqueueAsync(Write, cancellationToken);

            Database.ExecuteWriteTransaction(Write);
            return Task.CompletedTask;
        }

        private static byte[] Compress(byte[] rawBytes)
        {
            using var output = new MemoryStream();
            using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
                gzip.Write(rawBytes, 0, rawBytes.Length);
            return output.ToArray();
        }

        private static bool TryDecompressBounded(byte[] compressed, int maxBytes, out byte[]? result)
        {
            result = null;
            try
            {
                using var input = new MemoryStream(compressed, writable: false);
                using var gzip = new GZipStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                byte[] buffer = new byte[8192];
                int total = 0;
                int read;
                while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += read;
                    if (total > maxBytes)
                        return false;
                    output.Write(buffer, 0, read);
                }
                result = output.ToArray();
                return true;
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or OverflowException)
            {
                return false;
            }
        }
    }
}
