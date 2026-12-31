using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Library.OsuLazer;

namespace OpenRT.Storage
{
    /// <summary>Recorded background <c>.ortm</c> conversion state for one archive row in <c>map_sets</c>.</summary>
    public sealed record ConversionState(
        string SourcePath,
        int SourceKind,
        long FileLength,
        long WriteTicks,
        string? ConvertedOrtmPath,
        long? ConvertedLength,
        long? ConvertedWriteTicks,
        long? ConvertedReaderKey = null);

    /// <summary>
    /// Reads and updates the metadata of every song in SQLite (<c>map_sets</c>, <c>charts</c>, and <c>chart_readers</c>);
    /// rows of archives have <c>is_archive = 1</c>, rows of song folders and of songs of osu!lazer 0.
    /// </summary>
    public sealed class LibraryStore
    {
        private const string SelectChartReadersSql = """
            SELECT reader_key, format, version, revision
            FROM chart_readers;
            """;

        private const string SelectChartReaderKeySql = """
            SELECT reader_key
            FROM chart_readers
            WHERE format = $format AND version = $version AND revision = $revision
            LIMIT 1;
            """;

        private const string InsertChartReaderSql = """
            INSERT INTO chart_readers (format, version, revision)
            VALUES ($format, $version, $revision)
            ON CONFLICT(format, version, revision) DO NOTHING;
            SELECT reader_key
            FROM chart_readers
            WHERE format = $format AND version = $version AND revision = $revision
            LIMIT 1;
            """;

        private const string SelectMapSetsSql = """
            SELECT
                ms.id,
                ms.set_key,
                ms.source_path,
                ms.source_kind,
                ms.file_length,
                ms.write_ticks,
                ms.mapset_id,
                ms.song_name,
                ms.title_romanized,
                ms.artist_name,
                ms.artist_romanized,
                ms.mapper,
                ms.source,
                ms.description,
                ms.tags,
                ms.language,
                ms.is_explicit,
                ms.bpm,
                ms.offset_ticks,
                ms.preview_time_ticks,
                ms.audio_file,
                ms.video_file,
                ms.video_start_ticks,
                ms.has_custom_hitsounds,
                ms.has_storyboard,
                ms.audio_entry_name,
                ms.background_entry_name,
                ms.background_files_json,
                ms.timing_points_json,
                ms.is_archive,
                ms.state,
                ms.stamp,
                ms.reader_key,
                ms.audio_is_key_sound,
                ms.video_entry_name,
                ms.stored_files,
                cr.version
            FROM map_sets ms
            LEFT JOIN chart_readers cr ON cr.reader_key = ms.reader_key;
            """;

        private const string SelectChartsSql = """
            SELECT
                map_set_id,
                entry_name,
                diff_id,
                name,
                chart_hash,
                overall_difficulty,
                star_rating,
                bg_file,
                background_entry_name,
                custom_keys_enabled,
                number_row_enabled,
                spacebar_enabled,
                note_count,
                tap_count,
                hold_count,
                catch_count,
                mine_count,
                typing_section_count,
                length_ticks,
                mode,
                key_count,
                scratch_mask,
                two_halves,
                roll_count,
                first_ticks,
                rating_hash,
                source_file_sha256,
                source_chart,
                bms_md5,
                song
            FROM charts
            ORDER BY map_set_id, sort_order;
            """;

        private const string DeleteMapSetSql = "DELETE FROM map_sets WHERE source_path = $source_path;";

        private const string InsertMapSetSql = """
            INSERT INTO map_sets (
                set_key, source_path, source_kind, is_archive, file_length, write_ticks,
                converted_ortm_path, converted_length, converted_write_ticks, converted_reader_key,
                mapset_id, song_name, title_romanized, artist_name, artist_romanized,
                mapper, source, description, tags, language, is_explicit, bpm,
                offset_ticks, preview_time_ticks, audio_file, video_file, video_start_ticks,
                has_custom_hitsounds, has_storyboard, audio_entry_name, background_entry_name,
                background_files_json, timing_points_json, state, stamp, reader_key, audio_is_key_sound, video_entry_name,
                stored_files
            ) VALUES (
                $set_key, $source_path, $source_kind, $is_archive, $file_length, $write_ticks,
                $converted_ortm_path, $converted_length, $converted_write_ticks, $converted_reader_key,
                $mapset_id, $song_name, $title_romanized, $artist_name, $artist_romanized,
                $mapper, $source, $description, $tags, $language, $is_explicit, $bpm,
                $offset_ticks, $preview_time_ticks, $audio_file, $video_file, $video_start_ticks,
                $has_custom_hitsounds, $has_storyboard, $audio_entry_name, $background_entry_name,
                $background_files_json, $timing_points_json, $state, $stamp, $reader_key, $audio_is_key_sound, $video_entry_name,
                $stored_files
            ) RETURNING id;
            """;

        private const string InsertChartSql = """
            INSERT INTO charts (
                map_set_id, sort_order, chart_hash, diff_id, entry_name, name, overall_difficulty,
                star_rating, bg_file, background_entry_name,
                custom_keys_enabled, number_row_enabled, spacebar_enabled,
                note_count, tap_count, hold_count, catch_count, mine_count, roll_count, typing_section_count, length_ticks,
                mode, key_count, scratch_mask, two_halves, first_ticks, rating_hash,
                source_file_sha256, source_chart, bms_md5, song
            ) VALUES (
                $map_set_id, $sort_order, $chart_hash, $diff_id, $entry_name, $name, $overall_difficulty,
                $star_rating, $bg_file, $background_entry_name,
                $custom_keys_enabled, $number_row_enabled, $spacebar_enabled,
                $note_count, $tap_count, $hold_count, $catch_count, $mine_count, $roll_count, $typing_section_count, $length_ticks,
                $mode, $key_count, $scratch_mask, $two_halves, $first_ticks, $rating_hash,
                $source_file_sha256, $source_chart, $bms_md5, $song
            );
            """;

        private const string SelectExistingSetSql = """
            SELECT file_length, write_ticks, converted_ortm_path, converted_length, converted_write_ticks, converted_reader_key
            FROM map_sets
            WHERE source_path = $source_path;
            """;

        private const string SelectConversionStatesSql = """
            SELECT source_path, source_kind, file_length, write_ticks,
                   converted_ortm_path, converted_length, converted_write_ticks, converted_reader_key
            FROM map_sets
            WHERE is_archive = 1 AND state = 0;
            """;

        private const string UpdateConversionSql = """
            UPDATE map_sets
            SET converted_ortm_path = $converted_ortm_path,
                converted_length = $converted_length,
                converted_write_ticks = $converted_write_ticks,
                converted_reader_key = $converted_reader_key
            WHERE source_path = $source_path;
            """;

        private const string ClearConversionSql = """
            UPDATE map_sets
            SET converted_ortm_path = NULL,
                converted_length = NULL,
                converted_write_ticks = NULL,
                converted_reader_key = NULL
            WHERE source_path = $source_path;
            """;

        private const string UpdateStateSql = "UPDATE map_sets SET state = $state WHERE source_path = $source_path;";
        private const string UpdateWriteTicksSql = "UPDATE map_sets SET write_ticks = $write_ticks WHERE source_path = $source_path;";

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        private sealed class StoredTimingPoint
        {
            [JsonPropertyName("o")] public long? OffsetTicks { get; set; }
            [JsonPropertyName("t")] public double? TimeSeconds { get; set; }
            [JsonPropertyName("b")] public double Bpm { get; set; }
            [JsonPropertyName("s")] public int[]? TimeSignature { get; set; }
        }

        public OpenRtDatabase Database { get; }
        public DatabaseWriteQueue? WriteQueue { get; }

        public LibraryStore(OpenRtDatabase database, DatabaseWriteQueue? writeQueue = null)
        {
            ArgumentNullException.ThrowIfNull(database);
            Database = database;
            WriteQueue = writeQueue;
        }

        /// <summary>Loads every registered row of <c>chart_readers</c> without writing to the database.</summary>
        public Dictionary<ChartReaderSpec, long> LoadReaderKeys()
        {
            var keys = new Dictionary<ChartReaderSpec, long>();
            using var connection = Database.CreateConnection();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = SelectChartReadersSql;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                long key = reader.GetInt64(0);
                var spec = new ChartReaderSpec(reader.GetString(1), reader.GetString(2), reader.GetInt32(3));
                keys[spec] = key;
            }
            return keys;
        }

        /// <summary>Returns the <c>reader_key</c> for <paramref name="spec"/> if already registered, else null.</summary>
        public long? TryGetReaderKey(ChartReaderSpec spec)
        {
            using var connection = Database.CreateConnection();
            return TryGetReaderKey(connection, transaction: null, spec);
        }

        /// <summary>
        /// Ensures a row exists in <c>chart_readers</c> for <paramref name="spec"/> and returns its <c>reader_key</c>.
        /// Avoids opening a write transaction when the row already exists.
        /// </summary>
        public long EnsureChartReader(ChartReaderSpec spec)
        {
            if (TryGetReaderKey(spec) is long existing)
                return existing;
            if (!Database.IsWritable)
                throw new InvalidOperationException("ERR_DB_READ_ONLY: database is read-only; cannot register chart reader.");

            long key = 0;
            ExecuteWrite((conn, tx) => key = EnsureChartReader(conn, tx, spec));
            return key;
        }

        internal static long? TryGetReaderKey(SqliteConnection connection, SqliteTransaction? transaction, ChartReaderSpec spec)
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = SelectChartReaderKeySql;
            cmd.Parameters.AddWithValue("$format", spec.Format);
            cmd.Parameters.AddWithValue("$version", spec.Version);
            cmd.Parameters.AddWithValue("$revision", spec.Revision);
            object? value = cmd.ExecuteScalar();
            return value is long key ? key : null;
        }

        internal static long EnsureChartReader(SqliteConnection connection, SqliteTransaction transaction, ChartReaderSpec spec)
        {
            if (TryGetReaderKey(connection, transaction, spec) is long existing)
                return existing;

            using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = InsertChartReaderSql;
            cmd.Parameters.AddWithValue("$format", spec.Format);
            cmd.Parameters.AddWithValue("$version", spec.Version);
            cmd.Parameters.AddWithValue("$revision", spec.Revision);
            return (long)cmd.ExecuteScalar()!;
        }

        /// <summary>Every song the database remembers, by its <see cref="BeatmapSet.Place"/>.</summary>
        public Dictionary<string, ChartIndexEntry> LoadEntries()
        {
            var byPath = new Dictionary<string, ChartIndexEntry>(StringComparer.Ordinal);
            var byId = new Dictionary<long, (ChartIndexEntry Entry, string ReaderVersion)>();

            using (var connection = Database.CreateConnection())
            {
                using (var setsCmd = connection.CreateCommand())
                {
                    setsCmd.CommandText = SelectMapSetsSql;
                    using var reader = setsCmd.ExecuteReader();
                    while (reader.Read())
                    {
                        long id = reader.GetInt64(0);
                        string sourcePath = reader.GetString(2);
                        var entry = ReadEntry(reader);
                        string readerVersion = reader.IsDBNull(36) ? "" : reader.GetString(36);
                        byPath[sourcePath] = entry;
                        byId[id] = (entry, readerVersion);
                    }
                }

                if (byId.Count > 0)
                {
                    using var chartsCmd = connection.CreateCommand();
                    chartsCmd.CommandText = SelectChartsSql;
                    using var reader = chartsCmd.ExecuteReader();
                    long lastMapSetId = -1;
                    ChartIndexEntry? currentEntry = null;
                    string currentReaderVersion = "";
                    while (reader.Read())
                    {
                        long mapSetId = reader.GetInt64(0);
                        if (mapSetId != lastMapSetId)
                        {
                            lastMapSetId = mapSetId;
                            if (byId.TryGetValue(mapSetId, out var pair))
                            {
                                currentEntry = pair.Entry;
                                currentReaderVersion = pair.ReaderVersion;
                            }
                            else
                            {
                                currentEntry = null;
                                currentReaderVersion = "";
                            }
                        }
                        if (currentEntry == null) continue;
                        currentEntry.Difficulties.Add(ReadDifficulty(reader, currentReaderVersion));
                    }
                }
            }

            return byPath;
        }

        /// <summary>
        /// Writes <paramref name="upserts"/>, deletes the rows of <paramref name="removedPaths"/> and sets the state of the
        /// rows in <paramref name="states"/>, all in one transaction, so that a game killed meanwhile keeps all or none.
        /// </summary>
        public void ApplyChanges(
            IReadOnlyDictionary<string, ChartIndexEntry> upserts,
            IReadOnlyCollection<string> removedPaths,
            IReadOnlyDictionary<string, StoredSongState>? states = null,
            IReadOnlyDictionary<string, long>? writeTicks = null)
        {
            var work = BuildApplyChangesWork(upserts, removedPaths, states, writeTicks);
            if (work != null) ExecuteWrite(work);
        }

        /// <summary>
        /// Enqueues <see cref="ApplyChanges"/> on <see cref="WriteQueue"/> without blocking the caller, or executes it
        /// synchronously when no write queue is attached.
        /// </summary>
        internal Task EnqueueApplyChanges(
            IReadOnlyDictionary<string, ChartIndexEntry> upserts,
            IReadOnlyCollection<string> removedPaths,
            IReadOnlyDictionary<string, StoredSongState>? states = null,
            IReadOnlyDictionary<string, long>? writeTicks = null)
        {
            var work = BuildApplyChangesWork(upserts, removedPaths, states, writeTicks);
            if (work == null) return Task.CompletedTask;
            if (WriteQueue != null) return WriteQueue.EnqueueAsync(work);
            Database.ExecuteWriteTransaction(work);
            return Task.CompletedTask;
        }

        private Action<SqliteConnection, SqliteTransaction>? BuildApplyChangesWork(
            IReadOnlyDictionary<string, ChartIndexEntry> upserts,
            IReadOnlyCollection<string> removedPaths,
            IReadOnlyDictionary<string, StoredSongState>? states,
            IReadOnlyDictionary<string, long>? writeTicks)
        {
            ArgumentNullException.ThrowIfNull(upserts);
            ArgumentNullException.ThrowIfNull(removedPaths);
            if (!Database.IsWritable || (upserts.Count == 0 && removedPaths.Count == 0
                && (states == null || states.Count == 0)
                && (writeTicks == null || writeTicks.Count == 0)))
                return null;

            HashSet<string>? unresolvedReaders = null;
            foreach (var (sourcePath, entry) in upserts)
            {
                if (!entry.ReaderKey.HasValue && entry.ReaderSpec != null)
                    (unresolvedReaders ??= new HashSet<string>(StringComparer.Ordinal)).Add(sourcePath);
            }

            return (connection, transaction) =>
            {
                if (states != null && states.Count > 0)
                {
                    using var stateCmd = connection.CreateCommand();
                    stateCmd.Transaction = transaction;
                    stateCmd.CommandText = UpdateStateSql;
                    var statePath = stateCmd.Parameters.Add("$source_path", SqliteType.Text);
                    var stateValue = stateCmd.Parameters.Add("$state", SqliteType.Integer);
                    foreach (var (path, state) in states)
                    {
                        statePath.Value = path;
                        stateValue.Value = (int)state;
                        stateCmd.ExecuteNonQuery();
                    }
                }

                if (writeTicks != null && writeTicks.Count > 0)
                {
                    using var ticksCmd = connection.CreateCommand();
                    ticksCmd.Transaction = transaction;
                    ticksCmd.CommandText = UpdateWriteTicksSql;
                    var ticksPath = ticksCmd.Parameters.Add("$source_path", SqliteType.Text);
                    var ticksValue = ticksCmd.Parameters.Add("$write_ticks", SqliteType.Integer);
                    foreach (var (path, ticks) in writeTicks)
                    {
                        ticksPath.Value = path;
                        ticksValue.Value = ticks;
                        ticksCmd.ExecuteNonQuery();
                    }
                }

                using var deleteCmd = connection.CreateCommand();
                deleteCmd.Transaction = transaction;
                deleteCmd.CommandText = DeleteMapSetSql;
                var deletePath = deleteCmd.Parameters.Add("$source_path", SqliteType.Text);

                foreach (var path in removedPaths)
                {
                    deletePath.Value = path;
                    deleteCmd.ExecuteNonQuery();
                }

                if (upserts.Count == 0)
                    return;

                using var existingSetCmd = connection.CreateCommand();
                existingSetCmd.Transaction = transaction;
                existingSetCmd.CommandText = SelectExistingSetSql;
                var existingSetPath = existingSetCmd.Parameters.Add("$source_path", SqliteType.Text);

                using var insertSetCmd = CreateInsertSetCommand(connection, transaction, out var setParams);
                using var insertChartCmd = CreateInsertChartCommand(connection, transaction, out var chartParams);
                var resolvedReaders = new Dictionary<ChartReaderSpec, long>();

                foreach (var (sourcePath, entry) in upserts)
                {
                    var preserved = ReadPreservedIfUnchanged(existingSetCmd, existingSetPath, sourcePath, entry, out bool existed);

                    long? readerKey = entry.ReaderKey;
                    bool needsReaderResolve = !readerKey.HasValue
                        || (unresolvedReaders != null && unresolvedReaders.Contains(sourcePath));
                    if (needsReaderResolve && entry.ReaderSpec is { } spec)
                    {
                        if (!resolvedReaders.TryGetValue(spec, out long resolved))
                        {
                            resolved = EnsureChartReader(connection, transaction, spec);
                            resolvedReaders[spec] = resolved;
                        }
                        readerKey = resolved;
                        entry.ReaderKey = resolved;
                    }

                    if (existed)
                    {
                        deletePath.Value = sourcePath;
                        deleteCmd.ExecuteNonQuery();
                    }

                    BindSet(
                        setParams,
                        sourcePath,
                        entry,
                        readerKey,
                        preserved.ConvertedOrtmPath,
                        preserved.ConvertedLength,
                        preserved.ConvertedWriteTicks,
                        preserved.ConvertedReaderKey);
                    long mapSetId = (long)insertSetCmd.ExecuteScalar()!;

                    var difficulties = entry.Difficulties;
                    if (difficulties == null) continue;
                    int sortOrder = 0;
                    for (int i = 0; i < difficulties.Count; i++)
                    {
                        var difficulty = difficulties[i]
                            ?? throw new ArgumentException("ERR_LIBRARY_STORE_INVALID_ENTRY: difficulty entry cannot be null.", nameof(upserts));
                        BindChart(chartParams, mapSetId, sortOrder++, difficulty);
                        insertChartCmd.ExecuteNonQuery();
                    }
                }
            };
        }

        /// <summary>Reads conversion state for every archive row in <c>map_sets</c>, keyed by <c>source_path</c>.</summary>
        public Dictionary<string, ConversionState> GetConversionStates()
        {
            var states = new Dictionary<string, ConversionState>(StringComparer.Ordinal);
            using var connection = Database.CreateConnection();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = SelectConversionStatesSql;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                string sourcePath = reader.GetString(0);
                states[sourcePath] = new ConversionState(
                    sourcePath,
                    reader.GetInt32(1),
                    reader.GetInt64(2),
                    reader.GetInt64(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4),
                    reader.IsDBNull(5) ? null : reader.GetInt64(5),
                    reader.IsDBNull(6) ? null : reader.GetInt64(6),
                    reader.IsDBNull(7) ? null : reader.GetInt64(7));
            }
            return states;
        }

        /// <summary>Records a completed <c>.rtm</c> to <c>.ortm</c> conversion.</summary>
        public void RecordConversion(
            string sourcePath,
            string convertedOrtmPath,
            long convertedLength,
            long convertedWriteTicks,
            ChartReaderSpec? reader = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
            ArgumentException.ThrowIfNullOrWhiteSpace(convertedOrtmPath);
            if (!Database.IsWritable)
                return;

            ChartReaderSpec spec = reader ?? ChartReading.ReaderFor(ChartReading.FormatRtm);
            ExecuteWrite((connection, transaction) =>
            {
                long readerKey = EnsureChartReader(connection, transaction, spec);
                using var updateSetCmd = connection.CreateCommand();
                updateSetCmd.Transaction = transaction;
                updateSetCmd.CommandText = UpdateConversionSql;
                updateSetCmd.Parameters.AddWithValue("$source_path", sourcePath);
                updateSetCmd.Parameters.AddWithValue("$converted_ortm_path", convertedOrtmPath);
                updateSetCmd.Parameters.AddWithValue("$converted_length", convertedLength);
                updateSetCmd.Parameters.AddWithValue("$converted_write_ticks", convertedWriteTicks);
                updateSetCmd.Parameters.AddWithValue("$converted_reader_key", readerKey);
                updateSetCmd.ExecuteNonQuery();
            });
        }

        /// <summary>
        /// Records a permanent <c>.rtm</c> conversion failure for the exact file size, write time, and reader, storing an
        /// empty <c>converted_ortm_path</c> so subsequent launches do not retry it until the file or reader changes.
        /// </summary>
        public void RecordConversionFailure(
            string sourcePath,
            long convertedLength,
            long convertedWriteTicks,
            ChartReaderSpec? reader = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
            if (!Database.IsWritable)
                return;

            ChartReaderSpec spec = reader ?? ChartReading.ReaderFor(ChartReading.FormatRtm);
            ExecuteWrite((connection, transaction) =>
            {
                long readerKey = EnsureChartReader(connection, transaction, spec);
                using var updateSetCmd = connection.CreateCommand();
                updateSetCmd.Transaction = transaction;
                updateSetCmd.CommandText = UpdateConversionSql;
                updateSetCmd.Parameters.AddWithValue("$source_path", sourcePath);
                updateSetCmd.Parameters.AddWithValue("$converted_ortm_path", "");
                updateSetCmd.Parameters.AddWithValue("$converted_length", convertedLength);
                updateSetCmd.Parameters.AddWithValue("$converted_write_ticks", convertedWriteTicks);
                updateSetCmd.Parameters.AddWithValue("$converted_reader_key", readerKey);
                updateSetCmd.ExecuteNonQuery();
            });
        }

        /// <summary>
        /// Forgets the converted copy of <paramref name="sourcePath"/>. The chart identities stay: they belong to the
        /// archive of the recorded size and write time, whether or not a copy of it exists.
        /// </summary>
        public void ClearConversion(string sourcePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
            if (!Database.IsWritable)
                return;

            ExecuteWrite((connection, transaction) =>
            {
                using var clearSetCmd = connection.CreateCommand();
                clearSetCmd.Transaction = transaction;
                clearSetCmd.CommandText = ClearConversionSql;
                clearSetCmd.Parameters.AddWithValue("$source_path", sourcePath);
                clearSetCmd.ExecuteNonQuery();
            });
        }

        private void ExecuteWrite(Action<SqliteConnection, SqliteTransaction> work)
        {
            if (WriteQueue != null)
                WriteQueue.EnqueueAsync(work).GetAwaiter().GetResult();
            else
                Database.ExecuteWriteTransaction(work);
        }

        private readonly record struct PreservedConversion(
            string? ConvertedOrtmPath,
            long? ConvertedLength,
            long? ConvertedWriteTicks,
            long? ConvertedReaderKey);

        private static PreservedConversion ReadPreservedIfUnchanged(
            SqliteCommand existingSetCmd,
            SqliteParameter existingSetPath,
            string sourcePath,
            ChartIndexEntry entry,
            out bool existed)
        {
            existingSetPath.Value = sourcePath;
            using var reader = existingSetCmd.ExecuteReader();
            if (!reader.Read())
            {
                existed = false;
                return default;
            }
            existed = true;
            if (reader.GetInt64(0) != entry.Length || reader.GetInt64(1) != entry.WriteTicks)
                return default;

            return new PreservedConversion(
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetInt64(3),
                reader.IsDBNull(4) ? null : reader.GetInt64(4),
                reader.IsDBNull(5) ? null : reader.GetInt64(5));
        }

        private static ChartIndexEntry ReadEntry(SqliteDataReader reader)
        {
            var entry = ReadColumns(reader);
            if (entry.SourceKind != LazerSongFiles.SourceKind || entry.State == StoredSongState.Unreadable) return entry;
            entry.StoredFiles = LazerSongFiles.Restore(reader.GetString(2), entry.WriteTicks, reader.IsDBNull(35) ? null : reader.GetFieldValue<byte[]>(35));
            if (entry.StoredFiles == null)
            {
                // Without its files the song cannot be opened, so it is read anew; it keeps its key, as it has not gone.
                entry.State = StoredSongState.Unreadable;
                entry.Stamp = 0L;
                entry.ReaderKey = null;
            }
            return entry;
        }

        private static ChartIndexEntry ReadColumns(SqliteDataReader reader) => new()
        {
            SetKey = reader.GetString(1),
            SourceKind = reader.GetInt32(3),
            Length = reader.GetInt64(4),
            WriteTicks = reader.GetInt64(5),
            Meta = new BeatmapMeta
            {
                MapsetId = reader.GetString(6),
                SongName = reader.GetString(7),
                TitleRomanized = reader.GetString(8),
                ArtistName = reader.GetString(9),
                ArtistRomanized = reader.GetString(10),
                Mapper = reader.GetString(11),
                Source = reader.GetString(12),
                Description = reader.GetString(13),
                Tags = reader.GetString(14),
                Language = reader.GetString(15),
                Explicit = reader.GetInt64(16) != 0,
                Bpm = reader.GetDouble(17),
                Offset = TimeSpan.FromTicks(reader.GetInt64(18)),
                PreviewTime = TimeSpan.FromTicks(reader.GetInt64(19)),
                AudioFile = reader.GetString(20),
                VideoFile = reader.IsDBNull(21) ? null : reader.GetString(21),
                VideoStartTime = reader.IsDBNull(22) ? null : TimeSpan.FromTicks(reader.GetInt64(22)),
                HasCustomHitsounds = reader.GetInt64(23) != 0,
                BackgroundFiles = DeserializeBackgroundFiles(reader.GetString(27)),
                TimingPoints = DeserializeTimingPoints(reader.GetString(28))
            },
            HasStoryboard = reader.GetInt64(24) != 0,
            AudioEntryName = reader.IsDBNull(25) ? null : reader.GetString(25),
            BackgroundEntryName = reader.IsDBNull(26) ? null : reader.GetString(26),
            IsFolder = reader.GetInt64(29) == 0,
            State = (StoredSongState)reader.GetInt32(30),
            Stamp = reader.GetInt64(31),
            ReaderKey = reader.IsDBNull(32) ? null : reader.GetInt64(32),
            AudioIsKeySound = reader.GetInt64(33) != 0,
            VideoEntryName = reader.IsDBNull(34) ? null : reader.GetString(34)
        };

        private static DifficultySummary ReadDifficulty(SqliteDataReader reader, string readerVersion)
        {
            var mode = (GameMode)reader.GetInt32(19);
            int keyCount = reader.GetInt32(20);
            if (mode == GameMode.Typing && keyCount <= 0)
                keyCount = FormatKeys.KeyCount;

            return new DifficultySummary
            {
                EntryName = reader.GetString(1),
                DiffId = reader.GetString(2),
                Name = reader.GetString(3),
                ChartHash = BlobToHex(reader, 4),
                OverallDifficulty = reader.GetDouble(5),
                StarRating = reader.GetDouble(6),
                BgFile = reader.IsDBNull(7) ? null : reader.GetString(7),
                BackgroundEntryName = reader.IsDBNull(8) ? null : reader.GetString(8),
                CustomKeysEnabled = reader.GetInt64(9) != 0,
                NumberRowEnabled = reader.GetInt64(10) != 0,
                SpacebarEnabled = reader.GetInt64(11) != 0,
                NoteCount = reader.GetInt32(12),
                TapCount = reader.GetInt32(13),
                HoldCount = reader.GetInt32(14),
                CatchCount = reader.GetInt32(15),
                MineCount = reader.GetInt32(16),
                TypingSectionCount = reader.GetInt32(17),
                Length = TimeSpan.FromTicks(reader.GetInt64(18)),
                Mode = mode,
                KeyCount = keyCount,
                ScratchMask = unchecked((ulong)reader.GetInt64(21)),
                TwoHalves = reader.GetInt64(22) != 0,
                RollCount = reader.GetInt32(23),
                FirstTicks = reader.GetInt64(24),
                RatingHash = BlobToHex(reader, 25),
                SourceFileSha256 = BlobToHex(reader, 26),
                ReadingVersion = readerVersion,
                SourceChart = reader.GetString(27),
                BmsMd5 = BlobToHex(reader, 28),
                Song = reader.IsDBNull(29) ? null : DeserializeSong(reader.GetString(29))
            };
        }

        private readonly record struct SetParameters(
            SqliteParameter SetKey, SqliteParameter SourcePath, SqliteParameter SourceKind, SqliteParameter FileLength,
            SqliteParameter WriteTicks, SqliteParameter ConvertedOrtmPath, SqliteParameter ConvertedLength,
            SqliteParameter ConvertedWriteTicks, SqliteParameter ConvertedReaderKey, SqliteParameter MapsetId,
            SqliteParameter SongName, SqliteParameter TitleRomanized, SqliteParameter ArtistName,
            SqliteParameter ArtistRomanized, SqliteParameter Mapper, SqliteParameter Source,
            SqliteParameter Description, SqliteParameter Tags, SqliteParameter Language, SqliteParameter IsExplicit,
            SqliteParameter Bpm, SqliteParameter OffsetTicks, SqliteParameter PreviewTimeTicks,
            SqliteParameter AudioFile, SqliteParameter VideoFile, SqliteParameter VideoStartTicks,
            SqliteParameter HasCustomHitsounds, SqliteParameter HasStoryboard, SqliteParameter AudioEntryName,
            SqliteParameter BackgroundEntryName, SqliteParameter BackgroundFilesJson, SqliteParameter TimingPointsJson,
            SqliteParameter IsArchive, SqliteParameter State, SqliteParameter Stamp, SqliteParameter ReaderKey,
            SqliteParameter AudioIsKeySound, SqliteParameter VideoEntryName, SqliteParameter StoredFiles);

        private static SqliteCommand CreateInsertSetCommand(SqliteConnection connection, SqliteTransaction transaction, out SetParameters p)
        {
            var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = InsertMapSetSql;
            p = new SetParameters(
                cmd.Parameters.Add("$set_key", SqliteType.Text),
                cmd.Parameters.Add("$source_path", SqliteType.Text),
                cmd.Parameters.Add("$source_kind", SqliteType.Integer),
                cmd.Parameters.Add("$file_length", SqliteType.Integer),
                cmd.Parameters.Add("$write_ticks", SqliteType.Integer),
                cmd.Parameters.Add("$converted_ortm_path", SqliteType.Text),
                cmd.Parameters.Add("$converted_length", SqliteType.Integer),
                cmd.Parameters.Add("$converted_write_ticks", SqliteType.Integer),
                cmd.Parameters.Add("$converted_reader_key", SqliteType.Integer),
                cmd.Parameters.Add("$mapset_id", SqliteType.Text),
                cmd.Parameters.Add("$song_name", SqliteType.Text),
                cmd.Parameters.Add("$title_romanized", SqliteType.Text),
                cmd.Parameters.Add("$artist_name", SqliteType.Text),
                cmd.Parameters.Add("$artist_romanized", SqliteType.Text),
                cmd.Parameters.Add("$mapper", SqliteType.Text),
                cmd.Parameters.Add("$source", SqliteType.Text),
                cmd.Parameters.Add("$description", SqliteType.Text),
                cmd.Parameters.Add("$tags", SqliteType.Text),
                cmd.Parameters.Add("$language", SqliteType.Text),
                cmd.Parameters.Add("$is_explicit", SqliteType.Integer),
                cmd.Parameters.Add("$bpm", SqliteType.Real),
                cmd.Parameters.Add("$offset_ticks", SqliteType.Integer),
                cmd.Parameters.Add("$preview_time_ticks", SqliteType.Integer),
                cmd.Parameters.Add("$audio_file", SqliteType.Text),
                cmd.Parameters.Add("$video_file", SqliteType.Text),
                cmd.Parameters.Add("$video_start_ticks", SqliteType.Integer),
                cmd.Parameters.Add("$has_custom_hitsounds", SqliteType.Integer),
                cmd.Parameters.Add("$has_storyboard", SqliteType.Integer),
                cmd.Parameters.Add("$audio_entry_name", SqliteType.Text),
                cmd.Parameters.Add("$background_entry_name", SqliteType.Text),
                cmd.Parameters.Add("$background_files_json", SqliteType.Text),
                cmd.Parameters.Add("$timing_points_json", SqliteType.Text),
                cmd.Parameters.Add("$is_archive", SqliteType.Integer),
                cmd.Parameters.Add("$state", SqliteType.Integer),
                cmd.Parameters.Add("$stamp", SqliteType.Integer),
                cmd.Parameters.Add("$reader_key", SqliteType.Integer),
                cmd.Parameters.Add("$audio_is_key_sound", SqliteType.Integer),
                cmd.Parameters.Add("$video_entry_name", SqliteType.Text),
                cmd.Parameters.Add("$stored_files", SqliteType.Blob));
            return cmd;
        }

        private static void BindSet(
            SetParameters p,
            string sourcePath,
            ChartIndexEntry entry,
            long? readerKey,
            string? convertedOrtmPath,
            long? convertedLength,
            long? convertedWriteTicks,
            long? convertedReaderKey)
        {
            var meta = entry.Meta ?? new BeatmapMeta();
            p.SetKey.Value = entry.SetKey ?? "";
            p.SourcePath.Value = sourcePath;
            p.SourceKind.Value = entry.SourceKind;
            p.FileLength.Value = entry.Length;
            p.WriteTicks.Value = entry.WriteTicks;
            p.ConvertedOrtmPath.Value = (object?)convertedOrtmPath ?? DBNull.Value;
            p.ConvertedLength.Value = (object?)convertedLength ?? DBNull.Value;
            p.ConvertedWriteTicks.Value = (object?)convertedWriteTicks ?? DBNull.Value;
            p.ConvertedReaderKey.Value = (object?)convertedReaderKey ?? DBNull.Value;
            p.MapsetId.Value = meta.MapsetId ?? "";
            p.SongName.Value = meta.SongName ?? "";
            p.TitleRomanized.Value = meta.TitleRomanized ?? "";
            p.ArtistName.Value = meta.ArtistName ?? "";
            p.ArtistRomanized.Value = meta.ArtistRomanized ?? "";
            p.Mapper.Value = meta.Mapper ?? "";
            p.Source.Value = meta.Source ?? "";
            p.Description.Value = meta.Description ?? "";
            p.Tags.Value = meta.Tags ?? "";
            p.Language.Value = meta.Language ?? "";
            p.IsExplicit.Value = meta.Explicit ? 1 : 0;
            p.Bpm.Value = meta.Bpm;
            p.OffsetTicks.Value = meta.Offset.Ticks;
            p.PreviewTimeTicks.Value = meta.PreviewTime.Ticks;
            p.AudioFile.Value = meta.AudioFile ?? "";
            p.VideoFile.Value = (object?)meta.VideoFile ?? DBNull.Value;
            p.VideoStartTicks.Value = (object?)meta.VideoStartTime?.Ticks ?? DBNull.Value;
            p.HasCustomHitsounds.Value = meta.HasCustomHitsounds ? 1 : 0;
            p.HasStoryboard.Value = entry.HasStoryboard ? 1 : 0;
            p.AudioEntryName.Value = (object?)entry.AudioEntryName ?? DBNull.Value;
            p.BackgroundEntryName.Value = (object?)entry.BackgroundEntryName ?? DBNull.Value;
            p.BackgroundFilesJson.Value = SerializeBackgroundFiles(meta.BackgroundFiles);
            p.TimingPointsJson.Value = SerializeTimingPoints(meta.TimingPoints);
            p.IsArchive.Value = entry.IsFolder ? 0 : 1;
            p.State.Value = (int)entry.State;
            p.Stamp.Value = entry.Stamp;
            p.ReaderKey.Value = (object?)readerKey ?? DBNull.Value;
            p.AudioIsKeySound.Value = entry.AudioIsKeySound ? 1 : 0;
            p.VideoEntryName.Value = (object?)entry.VideoEntryName ?? DBNull.Value;
            p.StoredFiles.Value = (object?)entry.StoredFiles?.Packed.ToArray() ?? DBNull.Value;
        }

        private readonly record struct ChartParameters(
            SqliteParameter MapSetId, SqliteParameter SortOrder, SqliteParameter ChartHash, SqliteParameter DiffId,
            SqliteParameter EntryName, SqliteParameter Name, SqliteParameter OverallDifficulty,
            SqliteParameter StarRating, SqliteParameter BgFile, SqliteParameter BackgroundEntryName,
            SqliteParameter CustomKeysEnabled, SqliteParameter NumberRowEnabled, SqliteParameter SpacebarEnabled,
            SqliteParameter NoteCount, SqliteParameter TapCount, SqliteParameter HoldCount, SqliteParameter CatchCount,
            SqliteParameter MineCount, SqliteParameter RollCount, SqliteParameter TypingSectionCount, SqliteParameter LengthTicks,
            SqliteParameter Mode, SqliteParameter KeyCount, SqliteParameter ScratchMask,
            SqliteParameter TwoHalves, SqliteParameter FirstTicks, SqliteParameter RatingHash,
            SqliteParameter SourceFileSha256, SqliteParameter SourceChart, SqliteParameter BmsMd5, SqliteParameter Song);

        private static SqliteCommand CreateInsertChartCommand(SqliteConnection connection, SqliteTransaction transaction, out ChartParameters p)
        {
            var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = InsertChartSql;
            p = new ChartParameters(
                cmd.Parameters.Add("$map_set_id", SqliteType.Integer),
                cmd.Parameters.Add("$sort_order", SqliteType.Integer),
                cmd.Parameters.Add("$chart_hash", SqliteType.Blob),
                cmd.Parameters.Add("$diff_id", SqliteType.Text),
                cmd.Parameters.Add("$entry_name", SqliteType.Text),
                cmd.Parameters.Add("$name", SqliteType.Text),
                cmd.Parameters.Add("$overall_difficulty", SqliteType.Real),
                cmd.Parameters.Add("$star_rating", SqliteType.Real),
                cmd.Parameters.Add("$bg_file", SqliteType.Text),
                cmd.Parameters.Add("$background_entry_name", SqliteType.Text),
                cmd.Parameters.Add("$custom_keys_enabled", SqliteType.Integer),
                cmd.Parameters.Add("$number_row_enabled", SqliteType.Integer),
                cmd.Parameters.Add("$spacebar_enabled", SqliteType.Integer),
                cmd.Parameters.Add("$note_count", SqliteType.Integer),
                cmd.Parameters.Add("$tap_count", SqliteType.Integer),
                cmd.Parameters.Add("$hold_count", SqliteType.Integer),
                cmd.Parameters.Add("$catch_count", SqliteType.Integer),
                cmd.Parameters.Add("$mine_count", SqliteType.Integer),
                cmd.Parameters.Add("$roll_count", SqliteType.Integer),
                cmd.Parameters.Add("$typing_section_count", SqliteType.Integer),
                cmd.Parameters.Add("$length_ticks", SqliteType.Integer),
                cmd.Parameters.Add("$mode", SqliteType.Integer),
                cmd.Parameters.Add("$key_count", SqliteType.Integer),
                cmd.Parameters.Add("$scratch_mask", SqliteType.Integer),
                cmd.Parameters.Add("$two_halves", SqliteType.Integer),
                cmd.Parameters.Add("$first_ticks", SqliteType.Integer),
                cmd.Parameters.Add("$rating_hash", SqliteType.Blob),
                cmd.Parameters.Add("$source_file_sha256", SqliteType.Blob),
                cmd.Parameters.Add("$source_chart", SqliteType.Text),
                cmd.Parameters.Add("$bms_md5", SqliteType.Blob),
                cmd.Parameters.Add("$song", SqliteType.Text));
            return cmd;
        }

        private static void BindChart(ChartParameters p, long mapSetId, int sortOrder, DifficultySummary diff)
        {
            p.MapSetId.Value = mapSetId;
            p.SortOrder.Value = sortOrder;
            p.ChartHash.Value = HexToBlob(diff.ChartHash, nameof(diff.ChartHash));
            p.DiffId.Value = diff.DiffId ?? "";
            p.EntryName.Value = diff.EntryName ?? "";
            p.Name.Value = diff.Name ?? "";
            p.OverallDifficulty.Value = diff.OverallDifficulty;
            p.StarRating.Value = diff.StarRating;
            p.BgFile.Value = (object?)diff.BgFile ?? DBNull.Value;
            p.BackgroundEntryName.Value = (object?)diff.BackgroundEntryName ?? DBNull.Value;
            p.CustomKeysEnabled.Value = diff.CustomKeysEnabled ? 1 : 0;
            p.NumberRowEnabled.Value = diff.NumberRowEnabled ? 1 : 0;
            p.SpacebarEnabled.Value = diff.SpacebarEnabled ? 1 : 0;
            p.NoteCount.Value = diff.NoteCount;
            p.TapCount.Value = diff.TapCount;
            p.HoldCount.Value = diff.HoldCount;
            p.CatchCount.Value = diff.CatchCount;
            p.MineCount.Value = diff.MineCount;
            p.RollCount.Value = diff.RollCount;
            p.TypingSectionCount.Value = diff.TypingSectionCount;
            p.LengthTicks.Value = diff.Length.Ticks;
            p.Mode.Value = (int)diff.Mode;
            p.KeyCount.Value = diff.Mode == GameMode.Typing && diff.KeyCount <= 0 ? FormatKeys.KeyCount : diff.KeyCount;
            p.ScratchMask.Value = unchecked((long)diff.ScratchMask);
            p.TwoHalves.Value = diff.TwoHalves ? 1 : 0;
            p.FirstTicks.Value = diff.FirstTicks;
            p.RatingHash.Value = HexToBlob(diff.RatingHash, nameof(diff.RatingHash));
            p.SourceFileSha256.Value = HexToBlob(diff.SourceFileSha256, nameof(diff.SourceFileSha256));
            p.SourceChart.Value = diff.SourceChart ?? "";
            p.BmsMd5.Value = HexToBlob(diff.BmsMd5, nameof(diff.BmsMd5));
            p.Song.Value = diff.Song == null ? DBNull.Value : Newtonsoft.Json.JsonConvert.SerializeObject(diff.Song);
        }

        // Null for nearly every chart, so a library of songs that are each one song stores nothing here.
        private static DifficultySong? DeserializeSong(string json)
        {
            try
            {
                return Newtonsoft.Json.JsonConvert.DeserializeObject<DifficultySong>(json);
            }
            catch (Newtonsoft.Json.JsonException ex)
            {
                Console.WriteLine($"[WARN] ERR_LIBRARY_STORE_JSON_INVALID: song: {ex.Message}");
                return null;
            }
        }

        internal static byte[] HexToBlob(string? hex, string fieldName)
        {
            if (string.IsNullOrEmpty(hex))
                return Array.Empty<byte>();
            if ((hex.Length & 1) != 0)
                throw new ArgumentException($"ERR_LIBRARY_STORE_INVALID_HEX: {fieldName} has odd length {hex.Length}.", fieldName);
            try
            {
                return Convert.FromHexString(hex);
            }
            catch (FormatException ex)
            {
                throw new ArgumentException($"ERR_LIBRARY_STORE_INVALID_HEX: {fieldName} is not valid hexadecimal.", fieldName, ex);
            }
        }

        internal static string BlobToHex(SqliteDataReader reader, int ordinal)
        {
            if (reader.IsDBNull(ordinal))
                return "";
            byte[] bytes = reader.GetFieldValue<byte[]>(ordinal);
            return bytes.Length == 0 ? "" : Convert.ToHexStringLower(bytes);
        }

        private static string SerializeBackgroundFiles(List<string>? files) =>
            files == null || files.Count == 0 ? "[]" : JsonSerializer.Serialize(files);

        private static List<string> DeserializeBackgroundFiles(string json)
        {
            if (string.IsNullOrEmpty(json) || json == "[]")
                return new List<string>();
            try
            {
                return JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>();
            }
            catch (JsonException ex)
            {
                Console.WriteLine($"[WARN] ERR_LIBRARY_STORE_JSON_INVALID: background_files_json: {ex.Message}");
                return new List<string>();
            }
        }

        private static string SerializeTimingPoints(List<TimingPoint>? points)
        {
            if (points == null || points.Count == 0)
                return "[]";

            var stored = new List<StoredTimingPoint>(points.Count);
            for (int i = 0; i < points.Count; i++)
            {
                var tp = points[i];
                if (tp == null) continue;
                stored.Add(new StoredTimingPoint
                {
                    OffsetTicks = tp.Offset?.Ticks,
                    TimeSeconds = tp.TimeSeconds,
                    Bpm = tp.Bpm,
                    TimeSignature = tp.TimeSignature
                });
            }
            return JsonSerializer.Serialize(stored, JsonOptions);
        }

        private static List<TimingPoint> DeserializeTimingPoints(string json)
        {
            if (string.IsNullOrEmpty(json) || json == "[]")
                return new List<TimingPoint>();
            try
            {
                var stored = JsonSerializer.Deserialize<List<StoredTimingPoint>>(json, JsonOptions);
                if (stored == null || stored.Count == 0)
                    return new List<TimingPoint>();

                var points = new List<TimingPoint>(stored.Count);
                for (int i = 0; i < stored.Count; i++)
                {
                    var item = stored[i];
                    if (item == null) continue;
                    TimeSpan? offset = item.OffsetTicks is long ticks ? TimeSpan.FromTicks(ticks) : null;
                    // Snaps.TimingFromMeta uses Offset ticks when present and raw IEEE-754 TimeSeconds otherwise.
                    points.Add(new TimingPoint
                    {
                        Offset = offset,
                        TimeSeconds = item.TimeSeconds,
                        Time = offset ?? ChartTime.FromSeconds(item.TimeSeconds ?? 0.0),
                        Bpm = item.Bpm,
                        TimeSignature = item.TimeSignature
                    });
                }
                return points;
            }
            catch (Exception ex) when (ex is JsonException or OverflowException)
            {
                Console.WriteLine($"[WARN] ERR_LIBRARY_STORE_JSON_INVALID: timing_points_json: {ex.Message}");
                return new List<TimingPoint>();
            }
        }
    }
}
