using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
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
        long? ConvertedWriteTicks);

    /// <summary>
    /// Reads and updates the metadata of every song in SQLite (<c>map_sets</c> and <c>charts</c>); rows of archives have
    /// <c>is_archive = 1</c>, rows of song folders and of songs of osu!lazer 0.
    /// </summary>
    public sealed class LibraryStore
    {
        private const string SelectMapSetsSql = """
            SELECT
                id,
                set_key,
                source_path,
                source_kind,
                file_length,
                write_ticks,
                mapset_id,
                song_name,
                title_romanized,
                artist_name,
                artist_romanized,
                mapper,
                source,
                description,
                tags,
                language,
                is_explicit,
                bpm,
                offset_ticks,
                preview_time_ticks,
                audio_file,
                video_file,
                video_start_ticks,
                has_custom_hitsounds,
                has_storyboard,
                audio_entry_name,
                background_entry_name,
                background_files_json,
                timing_points_json,
                is_archive,
                state,
                stamp,
                read_by,
                audio_is_key_sound,
                video_entry_name,
                stored_files
            FROM map_sets;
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
                star_rating_nc,
                star_rating_ht,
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
                reading_version,
                source_chart,
                bms_md5,
                song
            FROM charts
            ORDER BY map_set_id, sort_order, id;
            """;

        private const string DeleteMapSetSql = "DELETE FROM map_sets WHERE source_path = $source_path;";

        private const string InsertMapSetSql = """
            INSERT INTO map_sets (
                set_key, source_path, source_kind, is_archive, file_length, write_ticks,
                converted_ortm_path, converted_length, converted_write_ticks,
                mapset_id, song_name, title_romanized, artist_name, artist_romanized,
                mapper, source, description, tags, language, is_explicit, bpm,
                offset_ticks, preview_time_ticks, audio_file, video_file, video_start_ticks,
                has_custom_hitsounds, has_storyboard, audio_entry_name, background_entry_name,
                background_files_json, timing_points_json, state, stamp, read_by, audio_is_key_sound, video_entry_name,
                stored_files
            ) VALUES (
                $set_key, $source_path, $source_kind, $is_archive, $file_length, $write_ticks,
                $converted_ortm_path, $converted_length, $converted_write_ticks,
                $mapset_id, $song_name, $title_romanized, $artist_name, $artist_romanized,
                $mapper, $source, $description, $tags, $language, $is_explicit, $bpm,
                $offset_ticks, $preview_time_ticks, $audio_file, $video_file, $video_start_ticks,
                $has_custom_hitsounds, $has_storyboard, $audio_entry_name, $background_entry_name,
                $background_files_json, $timing_points_json, $state, $stamp, $read_by, $audio_is_key_sound, $video_entry_name,
                $stored_files
            ) RETURNING id;
            """;

        private const string InsertChartSql = """
            INSERT INTO charts (
                map_set_id, chart_hash, sort_order, diff_id, entry_name, name, overall_difficulty,
                star_rating, star_rating_nc, star_rating_ht, bg_file, background_entry_name,
                custom_keys_enabled, number_row_enabled, spacebar_enabled,
                note_count, tap_count, hold_count, catch_count, mine_count, roll_count, typing_section_count, length_ticks,
                mode, key_count, scratch_mask, two_halves, first_ticks, rating_hash,
                source_file_sha256, reading_version, source_chart, bms_md5, song
            ) VALUES (
                $map_set_id, $chart_hash, $sort_order, $diff_id, $entry_name, $name, $overall_difficulty,
                $star_rating, $star_rating_nc, $star_rating_ht, $bg_file, $background_entry_name,
                $custom_keys_enabled, $number_row_enabled, $spacebar_enabled,
                $note_count, $tap_count, $hold_count, $catch_count, $mine_count, $roll_count, $typing_section_count, $length_ticks,
                $mode, $key_count, $scratch_mask, $two_halves, $first_ticks, $rating_hash,
                $source_file_sha256, $reading_version, $source_chart, $bms_md5, $song
            );
            """;

        private const string SelectExistingSetSql = """
            SELECT file_length, write_ticks, converted_ortm_path, converted_length, converted_write_ticks
            FROM map_sets
            WHERE source_path = $source_path;
            """;

        private const string SelectConversionStatesSql = """
            SELECT source_path, source_kind, file_length, write_ticks,
                   converted_ortm_path, converted_length, converted_write_ticks
            FROM map_sets
            WHERE is_archive = 1 AND state = 0;
            """;

        private const string UpdateConversionSql = """
            UPDATE map_sets
            SET converted_ortm_path = $converted_ortm_path,
                converted_length = $converted_length,
                converted_write_ticks = $converted_write_ticks
            WHERE source_path = $source_path;
            """;

        private const string ClearConversionSql = """
            UPDATE map_sets
            SET converted_ortm_path = NULL,
                converted_length = NULL,
                converted_write_ticks = NULL
            WHERE source_path = $source_path;
            """;

        private const string UpdateStateSql = "UPDATE map_sets SET state = $state WHERE source_path = $source_path;";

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

        /// <summary>Every song the database remembers, by its <see cref="BeatmapSet.Place"/>.</summary>
        public Dictionary<string, ChartIndexEntry> LoadEntries()
        {
            var byPath = new Dictionary<string, ChartIndexEntry>(StringComparer.Ordinal);
            var byId = new Dictionary<long, ChartIndexEntry>();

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
                        byPath[sourcePath] = entry;
                        byId[id] = entry;
                    }
                }

                if (byId.Count > 0)
                {
                    using var chartsCmd = connection.CreateCommand();
                    chartsCmd.CommandText = SelectChartsSql;
                    using var reader = chartsCmd.ExecuteReader();
                    long lastMapSetId = -1;
                    ChartIndexEntry? currentEntry = null;
                    while (reader.Read())
                    {
                        long mapSetId = reader.GetInt64(0);
                        if (mapSetId != lastMapSetId)
                        {
                            lastMapSetId = mapSetId;
                            byId.TryGetValue(mapSetId, out currentEntry);
                        }
                        if (currentEntry == null) continue;
                        currentEntry.Difficulties.Add(ReadDifficulty(reader));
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
            IReadOnlyDictionary<string, StoredSongState>? states = null)
        {
            ArgumentNullException.ThrowIfNull(upserts);
            ArgumentNullException.ThrowIfNull(removedPaths);
            if (!Database.IsWritable || (upserts.Count == 0 && removedPaths.Count == 0 && (states == null || states.Count == 0)))
                return;

            ExecuteWrite((connection, transaction) =>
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

                foreach (var (sourcePath, entry) in upserts)
                {
                    var preserved = ReadPreservedIfUnchanged(existingSetCmd, existingSetPath, sourcePath, entry);

                    deletePath.Value = sourcePath;
                    deleteCmd.ExecuteNonQuery();

                    BindSet(setParams, sourcePath, entry, preserved.ConvertedOrtmPath, preserved.ConvertedLength, preserved.ConvertedWriteTicks);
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
            });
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
                    reader.IsDBNull(6) ? null : reader.GetInt64(6));
            }
            return states;
        }

        /// <summary>Records a completed <c>.rtm</c> to <c>.ortm</c> conversion.</summary>
        public void RecordConversion(
            string sourcePath,
            string convertedOrtmPath,
            long convertedLength,
            long convertedWriteTicks)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
            ArgumentException.ThrowIfNullOrWhiteSpace(convertedOrtmPath);
            if (!Database.IsWritable)
                return;

            ExecuteWrite((connection, transaction) =>
            {
                using var updateSetCmd = connection.CreateCommand();
                updateSetCmd.Transaction = transaction;
                updateSetCmd.CommandText = UpdateConversionSql;
                updateSetCmd.Parameters.AddWithValue("$source_path", sourcePath);
                updateSetCmd.Parameters.AddWithValue("$converted_ortm_path", convertedOrtmPath);
                updateSetCmd.Parameters.AddWithValue("$converted_length", convertedLength);
                updateSetCmd.Parameters.AddWithValue("$converted_write_ticks", convertedWriteTicks);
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
            long? ConvertedWriteTicks);

        private static PreservedConversion ReadPreservedIfUnchanged(
            SqliteCommand existingSetCmd,
            SqliteParameter existingSetPath,
            string sourcePath,
            ChartIndexEntry entry)
        {
            existingSetPath.Value = sourcePath;
            using var reader = existingSetCmd.ExecuteReader();
            if (!reader.Read() || reader.GetInt64(0) != entry.Length || reader.GetInt64(1) != entry.WriteTicks)
                return default;

            return new PreservedConversion(
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetInt64(3),
                reader.IsDBNull(4) ? null : reader.GetInt64(4));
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
                entry.Stamp = "";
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
            Stamp = reader.GetString(31),
            ReadBy = reader.GetString(32),
            AudioIsKeySound = reader.GetInt64(33) != 0,
            VideoEntryName = reader.IsDBNull(34) ? null : reader.GetString(34)
        };

        private static DifficultySummary ReadDifficulty(SqliteDataReader reader)
        {
            var mode = (GameMode)reader.GetInt32(21);
            int keyCount = reader.GetInt32(22);
            if (mode == GameMode.Typing && keyCount <= 0)
                keyCount = FormatKeys.KeyCount;

            return new DifficultySummary
            {
                EntryName = reader.GetString(1),
                DiffId = reader.GetString(2),
                Name = reader.GetString(3),
                ChartHash = reader.GetString(4),
                OverallDifficulty = reader.GetDouble(5),
                StarRating = reader.GetDouble(6),
                StarRatingNC = reader.IsDBNull(7) ? null : reader.GetDouble(7),
                StarRatingHT = reader.IsDBNull(8) ? null : reader.GetDouble(8),
                BgFile = reader.IsDBNull(9) ? null : reader.GetString(9),
                BackgroundEntryName = reader.IsDBNull(10) ? null : reader.GetString(10),
                CustomKeysEnabled = reader.GetInt64(11) != 0,
                NumberRowEnabled = reader.GetInt64(12) != 0,
                SpacebarEnabled = reader.GetInt64(13) != 0,
                NoteCount = reader.GetInt32(14),
                TapCount = reader.GetInt32(15),
                HoldCount = reader.GetInt32(16),
                CatchCount = reader.GetInt32(17),
                MineCount = reader.GetInt32(18),
                TypingSectionCount = reader.GetInt32(19),
                Length = TimeSpan.FromTicks(reader.GetInt64(20)),
                Mode = mode,
                KeyCount = keyCount,
                ScratchMask = unchecked((ulong)reader.GetInt64(23)),
                TwoHalves = reader.GetInt64(24) != 0,
                RollCount = reader.GetInt32(25),
                FirstTicks = reader.GetInt64(26),
                RatingHash = reader.GetString(27),
                SourceFileSha256 = reader.GetString(28),
                ReadingVersion = reader.GetString(29),
                SourceChart = reader.GetString(30),
                BmsMd5 = reader.GetString(31),
                Song = reader.IsDBNull(32) ? null : DeserializeSong(reader.GetString(32))
            };
        }

        private readonly record struct SetParameters(
            SqliteParameter SetKey, SqliteParameter SourcePath, SqliteParameter SourceKind, SqliteParameter FileLength,
            SqliteParameter WriteTicks, SqliteParameter ConvertedOrtmPath, SqliteParameter ConvertedLength,
            SqliteParameter ConvertedWriteTicks, SqliteParameter MapsetId, SqliteParameter SongName,
            SqliteParameter TitleRomanized, SqliteParameter ArtistName, SqliteParameter ArtistRomanized,
            SqliteParameter Mapper, SqliteParameter Source, SqliteParameter Description, SqliteParameter Tags,
            SqliteParameter Language, SqliteParameter IsExplicit, SqliteParameter Bpm, SqliteParameter OffsetTicks,
            SqliteParameter PreviewTimeTicks, SqliteParameter AudioFile, SqliteParameter VideoFile,
            SqliteParameter VideoStartTicks, SqliteParameter HasCustomHitsounds, SqliteParameter HasStoryboard,
            SqliteParameter AudioEntryName, SqliteParameter BackgroundEntryName, SqliteParameter BackgroundFilesJson,
            SqliteParameter TimingPointsJson, SqliteParameter IsArchive, SqliteParameter State, SqliteParameter Stamp,
            SqliteParameter ReadBy, SqliteParameter AudioIsKeySound, SqliteParameter VideoEntryName, SqliteParameter StoredFiles);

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
                cmd.Parameters.Add("$stamp", SqliteType.Text),
                cmd.Parameters.Add("$read_by", SqliteType.Text),
                cmd.Parameters.Add("$audio_is_key_sound", SqliteType.Integer),
                cmd.Parameters.Add("$video_entry_name", SqliteType.Text),
                cmd.Parameters.Add("$stored_files", SqliteType.Blob));
            return cmd;
        }

        private static void BindSet(
            SetParameters p,
            string sourcePath,
            ChartIndexEntry entry,
            string? convertedOrtmPath,
            long? convertedLength,
            long? convertedWriteTicks)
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
            p.ReadBy.Value = entry.ReadBy;
            p.AudioIsKeySound.Value = entry.AudioIsKeySound ? 1 : 0;
            p.VideoEntryName.Value = (object?)entry.VideoEntryName ?? DBNull.Value;
            p.StoredFiles.Value = (object?)entry.StoredFiles?.Packed.ToArray() ?? DBNull.Value;
        }

        private readonly record struct ChartParameters(
            SqliteParameter MapSetId, SqliteParameter ChartHash, SqliteParameter SortOrder, SqliteParameter DiffId,
            SqliteParameter EntryName, SqliteParameter Name, SqliteParameter OverallDifficulty,
            SqliteParameter StarRating, SqliteParameter StarRatingNc, SqliteParameter StarRatingHt,
            SqliteParameter BgFile, SqliteParameter BackgroundEntryName, SqliteParameter CustomKeysEnabled,
            SqliteParameter NumberRowEnabled, SqliteParameter SpacebarEnabled, SqliteParameter NoteCount,
            SqliteParameter TapCount, SqliteParameter HoldCount, SqliteParameter CatchCount,
            SqliteParameter MineCount, SqliteParameter RollCount, SqliteParameter TypingSectionCount, SqliteParameter LengthTicks,
            SqliteParameter Mode, SqliteParameter KeyCount, SqliteParameter ScratchMask,
            SqliteParameter TwoHalves, SqliteParameter FirstTicks, SqliteParameter RatingHash,
            SqliteParameter SourceFileSha256, SqliteParameter ReadingVersion, SqliteParameter SourceChart,
            SqliteParameter BmsMd5, SqliteParameter Song);

        private static SqliteCommand CreateInsertChartCommand(SqliteConnection connection, SqliteTransaction transaction, out ChartParameters p)
        {
            var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = InsertChartSql;
            p = new ChartParameters(
                cmd.Parameters.Add("$map_set_id", SqliteType.Integer),
                cmd.Parameters.Add("$chart_hash", SqliteType.Text),
                cmd.Parameters.Add("$sort_order", SqliteType.Integer),
                cmd.Parameters.Add("$diff_id", SqliteType.Text),
                cmd.Parameters.Add("$entry_name", SqliteType.Text),
                cmd.Parameters.Add("$name", SqliteType.Text),
                cmd.Parameters.Add("$overall_difficulty", SqliteType.Real),
                cmd.Parameters.Add("$star_rating", SqliteType.Real),
                cmd.Parameters.Add("$star_rating_nc", SqliteType.Real),
                cmd.Parameters.Add("$star_rating_ht", SqliteType.Real),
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
                cmd.Parameters.Add("$rating_hash", SqliteType.Text),
                cmd.Parameters.Add("$source_file_sha256", SqliteType.Text),
                cmd.Parameters.Add("$reading_version", SqliteType.Text),
                cmd.Parameters.Add("$source_chart", SqliteType.Text),
                cmd.Parameters.Add("$bms_md5", SqliteType.Text),
                cmd.Parameters.Add("$song", SqliteType.Text));
            return cmd;
        }

        private static void BindChart(ChartParameters p, long mapSetId, int sortOrder, DifficultySummary diff)
        {
            p.MapSetId.Value = mapSetId;
            p.ChartHash.Value = diff.ChartHash ?? "";
            p.SortOrder.Value = sortOrder;
            p.DiffId.Value = diff.DiffId ?? "";
            p.EntryName.Value = diff.EntryName ?? "";
            p.Name.Value = diff.Name ?? "";
            p.OverallDifficulty.Value = diff.OverallDifficulty;
            p.StarRating.Value = diff.StarRating;
            p.StarRatingNc.Value = (object?)diff.StarRatingNC ?? DBNull.Value;
            p.StarRatingHt.Value = (object?)diff.StarRatingHT ?? DBNull.Value;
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
            p.RatingHash.Value = diff.RatingHash ?? "";
            p.SourceFileSha256.Value = diff.SourceFileSha256 ?? "";
            p.ReadingVersion.Value = diff.ReadingVersion ?? "";
            p.SourceChart.Value = diff.SourceChart ?? "";
            p.BmsMd5.Value = diff.BmsMd5 ?? "";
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
