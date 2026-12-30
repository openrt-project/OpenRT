using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Mods;

namespace OpenRT.Storage
{
    /// <summary>
    /// Reads and updates indexed <c>.ortr</c> play records in the SQLite <c>plays</c> table.
    /// Writes route through <see cref="DatabaseWriteQueue"/> when supplied and become no-ops when
    /// <see cref="OpenRtDatabase.IsWritable"/> is false.
    /// </summary>
    public sealed class PlayStore
    {
        private const string SelectColumns = """
            id, replay_path, replay_sha256, file_length, write_ticks,
            chart_hash, online_map_id, online_chart_id, chart_name, player,
            played_at_utc, game_version, origin, ruleset, rules_version,
            score, accuracy, accuracy_e5, max_combo, grade,
            marvelous, perfect, great, good, bad, miss,
            judge_level, overall_difficulty, od_override, rate_permille,
            mods, audio_offset_ms, visual_offset_ms, release_offset_ms, storyboard_visuals,
            rhythm_score, pp, mean_error_ms, unstable_rate,
            r7_score, r7_accuracy, r7_accuracy_e5, r7_grade,
            r7_marvelous, r7_perfect, r7_great, r7_good, r7_bad, r7_miss,
            mode, key_count, scratch_mask,
            r7_version, rhythm_judge_level, halves, first_ticks, rating_hash,
            source_file_sha256, reading_version, source_chart, bms_md5, profile_id,
            chart_rating_version, play_rating_version, official_rating_version,
            rating_calc_key, chart_rating, chart_skillsets
            """;

        /// <summary>
        /// The condition for the plays of one keymode (<see cref="KeymodeKey.OfPlay"/>), or of every layout with its number of
        /// lanes, to be bound with <see cref="BindPlayedIn"/>; <paramref name="table"/> is the alias of <c>plays</c> with its
        /// dot, or empty.
        /// </summary>
        internal static string PlayedIn(string table = "") =>
            $"{table}mode = $mode AND {table}key_count = $key_count AND ($every_layout = 1 OR ({table}scratch_mask = $scratch_mask"
            + $" AND {table}halves IN ($halves_0, $halves_1, $halves_2)))";

        internal static void BindPlayedIn(SqliteCommand cmd, KeymodeKey keymode, bool everyLayout = false)
        {
            cmd.Parameters.AddWithValue("$every_layout", everyLayout ? 1 : 0);
            cmd.Parameters.AddWithValue("$mode", (int)keymode.Mode);
            cmd.Parameters.AddWithValue("$key_count", keymode.KeyCount);
            cmd.Parameters.AddWithValue("$scratch_mask", unchecked((long)keymode.ScratchMask));
            // The stored halves that give this keymode back; -1 matches no row.
            for (int halves = 0; halves <= 2; halves++)
            {
                bool gives = KeymodeKey.OfPlay(keymode.Mode, keymode.KeyCount, keymode.ScratchMask, halves) == keymode;
                cmd.Parameters.AddWithValue(string.Create(CultureInfo.InvariantCulture, $"$halves_{halves}"), gives ? halves : -1);
            }
        }

        internal const string TopStandardizedOrder =
            " ORDER BY (r7_grade = '')," +
            " (CASE WHEN r7_grade != '' THEN r7_accuracy_e5 ELSE accuracy_e5 END) DESC," +
            " (CASE WHEN r7_grade != '' THEN r7_miss ELSE miss END) ASC," +
            " (CASE WHEN r7_grade != '' THEN r7_score ELSE score END) DESC," +
            " score DESC, played_at_utc DESC LIMIT $limit;";

        private const string SelectTopStandardizedSql =
            "SELECT " + SelectColumns + " FROM plays WHERE chart_hash = $chart_hash" + TopStandardizedOrder;

        private const string SelectTopWithSourceSql =
            "SELECT " + SelectColumns +
            " FROM plays WHERE chart_hash = $chart_hash OR (source_file_sha256 = $source_file_sha256 AND source_chart = $source_chart)" +
            TopStandardizedOrder;

        private const string SelectTopBySourceOnlySql =
            "SELECT " + SelectColumns +
            " FROM plays WHERE source_file_sha256 = $source_file_sha256 AND source_chart = $source_chart" +
            TopStandardizedOrder;

        internal const string TopRhythmScoreOrder =
            " ORDER BY (r7_grade = ''), (rhythm_score IS NULL), rhythm_score DESC," +
            " (CASE WHEN r7_grade != '' THEN r7_accuracy_e5 ELSE accuracy_e5 END) DESC," +
            " score DESC, played_at_utc DESC LIMIT $limit;";

        private const string SelectTopAtRateSql =
            "SELECT " + SelectColumns + " FROM plays WHERE chart_hash = $chart_hash AND rate_permille = $rate_permille" + TopStandardizedOrder;

        private const string SelectTopAtRateWithSourceSql =
            "SELECT " + SelectColumns +
            " FROM plays WHERE (chart_hash = $chart_hash OR (source_file_sha256 = $source_file_sha256 AND source_chart = $source_chart)) AND rate_permille = $rate_permille" +
            TopStandardizedOrder;

        private const string SelectTopAtRateBySourceOnlySql =
            "SELECT " + SelectColumns +
            " FROM plays WHERE source_file_sha256 = $source_file_sha256 AND source_chart = $source_chart AND rate_permille = $rate_permille" +
            TopStandardizedOrder;

        private const string SelectTopByRhythmScoreSql =
            "SELECT " + SelectColumns + " FROM plays WHERE chart_hash = $chart_hash" + TopRhythmScoreOrder;

        private const string SelectTopByRhythmScoreWithSourceSql =
            "SELECT " + SelectColumns +
            " FROM plays WHERE chart_hash = $chart_hash OR (source_file_sha256 = $source_file_sha256 AND source_chart = $source_chart)" +
            TopRhythmScoreOrder;

        private const string SelectTopByRhythmScoreSourceOnlySql =
            "SELECT " + SelectColumns +
            " FROM plays WHERE source_file_sha256 = $source_file_sha256 AND source_chart = $source_chart" +
            TopRhythmScoreOrder;

        private const string SelectByReplayPathSql =
            "SELECT " + SelectColumns +
            " FROM plays WHERE replay_path = $replay_path LIMIT 1;";

        private const string SelectFileStampsSql =
            "SELECT replay_path, file_length, write_ticks, replay_sha256 FROM plays;";

        private const string SelectChartPlaysSql =
            "SELECT chart_hash, COUNT(*), MAX(played_at_utc) FROM plays WHERE chart_hash != '' GROUP BY chart_hash;";

        private const string CountAllSql = "SELECT COUNT(*) FROM plays;";
        private const string CountByChartSql = "SELECT COUNT(*) FROM plays WHERE chart_hash = $chart_hash;";

        // Of the rows that hold one replay, the one that says most about the play stays.
        private const string DeleteRepeatedRowsSql = """
            DELETE FROM plays WHERE id IN (
                SELECT id FROM (
                    SELECT id, ROW_NUMBER() OVER (
                        PARTITION BY lower(replay_sha256)
                        ORDER BY (r7_grade != '') DESC, (rhythm_score IS NOT NULL) DESC,
                            (mean_error_ms IS NOT NULL) DESC, (pp IS NOT NULL) DESC,
                            (r7_version != '' AND r7_version NOT LIKE 'failed:%') DESC, r7_version DESC, id
                    ) AS place
                    FROM plays WHERE replay_sha256 != '')
                WHERE place > 1);
            """;

        // A row never takes the path of another one.
        private const string UpdateFileSql =
            "UPDATE OR IGNORE plays SET replay_path = $replay_path, file_length = $file_length, write_ticks = $write_ticks" +
            " WHERE replay_path = $from_path;";

        private const string SelectPlaysWithoutR7Sql = """
            SELECT
                replay_path,
                chart_hash,
                chart_name,
                replay_sha256,
                first_ticks,
                overall_difficulty,
                mode,
                (r7_version != $version) AS needs_r7,
                ((rhythm_score IS NOT NULL OR chart_rating_version != '' OR play_rating_version != '') AND (
                    (mode = 0 AND (chart_rating_version != $typing_chart_ver OR play_rating_version != $typing_play_ver))
                    OR (mode = 1 AND (chart_rating_version != $mania_chart_ver OR play_rating_version != $mania_play_ver))
                )) AS needs_rhythm_rating,
                (ruleset = $ruleset_openrt AND (pp IS NOT NULL OR official_rating_version != '') AND official_rating_version != $official_ver) AS needs_official_rating
            FROM plays
            WHERE origin = $origin_openrt
              AND (
                  (ruleset = $ruleset_openrt AND rules_version = $rules_openrt_ver)
                  OR (ruleset = $ruleset_vsrg_continuous AND rules_version = $rules_vsrg_continuous_ver)
                  OR (ruleset = $ruleset_vsrg_timed_od AND rules_version = $rules_vsrg_timed_od_ver)
                  OR (ruleset = $ruleset_rj_typing AND rules_version = $rules_rj_typing_ver)
                  OR (ruleset = $ruleset_rj_lanes AND rules_version = $rules_rj_lanes_ver)
              )
              AND r7_version != $failed_version
              AND (
                  r7_version != $version
                  OR ((rhythm_score IS NOT NULL OR chart_rating_version != '' OR play_rating_version != '') AND (
                      (mode = 0 AND (chart_rating_version != $typing_chart_ver OR play_rating_version != $typing_play_ver))
                      OR (mode = 1 AND (chart_rating_version != $mania_chart_ver OR play_rating_version != $mania_play_ver))
                  ))
                  OR (ruleset = $ruleset_openrt AND (pp IS NOT NULL OR official_rating_version != '') AND official_rating_version != $official_ver)
              )
            ORDER BY chart_hash, rate_permille, replay_path;
            """;

        // Marks that this R7 version has tried the play and failed; another version tries it again.
        private const string MarkR7FailedSql = "UPDATE plays SET r7_version = $failed_version WHERE replay_path = $replay_path;";

        // A record without an R7 result (its chart is missing) leaves the R7 columns and the rating of the same replay as
        // they are, so that reading a library without the chart loses nothing.
        private const string UpsertPlaySql = """
            INSERT INTO plays (
                replay_path, replay_sha256, file_length, write_ticks,
                chart_hash, online_map_id, online_chart_id, chart_name, player,
                played_at_utc, game_version, origin, ruleset, rules_version,
                score, accuracy, accuracy_e5, max_combo, grade,
                marvelous, perfect, great, good, bad, miss,
                judge_level, overall_difficulty, od_override, rate_permille,
                mods, audio_offset_ms, visual_offset_ms, release_offset_ms, storyboard_visuals,
                rhythm_score, pp, mean_error_ms, unstable_rate,
                r7_score, r7_accuracy, r7_accuracy_e5, r7_grade,
                r7_marvelous, r7_perfect, r7_great, r7_good, r7_bad, r7_miss,
                mode, key_count, scratch_mask,
                r7_version, rhythm_judge_level, halves, first_ticks, rating_hash,
                source_file_sha256, reading_version, source_chart, bms_md5, profile_id,
                chart_rating_version, play_rating_version, official_rating_version,
                rating_calc_key, chart_rating, chart_skillsets
            ) VALUES (
                $replay_path, $replay_sha256, $file_length, $write_ticks,
                $chart_hash, $online_map_id, $online_chart_id, $chart_name, $player,
                $played_at_utc, $game_version, $origin, $ruleset, $rules_version,
                $score, $accuracy, $accuracy_e5, $max_combo, $grade,
                $marvelous, $perfect, $great, $good, $bad, $miss,
                $judge_level, $overall_difficulty, $od_override, $rate_permille,
                $mods, $audio_offset_ms, $visual_offset_ms, $release_offset_ms, $storyboard_visuals,
                $rhythm_score, $pp, $mean_error_ms, $unstable_rate,
                $r7_score, $r7_accuracy, $r7_accuracy_e5, $r7_grade,
                $r7_marvelous, $r7_perfect, $r7_great, $r7_good, $r7_bad, $r7_miss,
                $mode, $key_count, $scratch_mask,
                $r7_version, $rhythm_judge_level, $halves, $first_ticks, $rating_hash,
                $source_file_sha256, $reading_version, $source_chart, $bms_md5, $profile_id,
                $chart_rating_version, $play_rating_version, $official_rating_version,
                $rating_calc_key, $chart_rating, $chart_skillsets
            )
            ON CONFLICT(replay_path) DO UPDATE SET
                replay_sha256 = excluded.replay_sha256,
                file_length = excluded.file_length,
                write_ticks = excluded.write_ticks,
                chart_hash = excluded.chart_hash,
                online_map_id = excluded.online_map_id,
                online_chart_id = excluded.online_chart_id,
                chart_name = excluded.chart_name,
                player = CASE WHEN excluded.player IS NULL AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.player ELSE excluded.player END,
                played_at_utc = CASE WHEN excluded.replay_sha256 = plays.replay_sha256 THEN plays.played_at_utc ELSE excluded.played_at_utc END,
                game_version = excluded.game_version,
                origin = excluded.origin,
                ruleset = excluded.ruleset,
                rules_version = excluded.rules_version,
                score = excluded.score,
                accuracy = excluded.accuracy,
                accuracy_e5 = excluded.accuracy_e5,
                max_combo = excluded.max_combo,
                grade = excluded.grade,
                marvelous = excluded.marvelous,
                perfect = excluded.perfect,
                great = excluded.great,
                good = excluded.good,
                bad = excluded.bad,
                miss = excluded.miss,
                judge_level = excluded.judge_level,
                overall_difficulty = excluded.overall_difficulty,
                od_override = excluded.od_override,
                rate_permille = excluded.rate_permille,
                mods = excluded.mods,
                audio_offset_ms = excluded.audio_offset_ms,
                visual_offset_ms = excluded.visual_offset_ms,
                release_offset_ms = excluded.release_offset_ms,
                storyboard_visuals = excluded.storyboard_visuals,
                rhythm_score = CASE WHEN (excluded.r7_version = '' OR (excluded.rhythm_score IS NULL AND excluded.chart_rating_version = '')) AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.rhythm_score ELSE excluded.rhythm_score END,
                pp = CASE WHEN (excluded.r7_version = '' OR (excluded.pp IS NULL AND excluded.official_rating_version = '')) AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.pp ELSE excluded.pp END,
                mean_error_ms = excluded.mean_error_ms,
                unstable_rate = excluded.unstable_rate,
                r7_score = CASE WHEN excluded.r7_version = '' AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.r7_score ELSE excluded.r7_score END,
                r7_accuracy = CASE WHEN excluded.r7_version = '' AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.r7_accuracy ELSE excluded.r7_accuracy END,
                r7_accuracy_e5 = CASE WHEN excluded.r7_version = '' AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.r7_accuracy_e5 ELSE excluded.r7_accuracy_e5 END,
                r7_grade = CASE WHEN excluded.r7_version = '' AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.r7_grade ELSE excluded.r7_grade END,
                r7_marvelous = CASE WHEN excluded.r7_version = '' AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.r7_marvelous ELSE excluded.r7_marvelous END,
                r7_perfect = CASE WHEN excluded.r7_version = '' AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.r7_perfect ELSE excluded.r7_perfect END,
                r7_great = CASE WHEN excluded.r7_version = '' AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.r7_great ELSE excluded.r7_great END,
                r7_good = CASE WHEN excluded.r7_version = '' AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.r7_good ELSE excluded.r7_good END,
                r7_bad = CASE WHEN excluded.r7_version = '' AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.r7_bad ELSE excluded.r7_bad END,
                r7_miss = CASE WHEN excluded.r7_version = '' AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.r7_miss ELSE excluded.r7_miss END,
                mode = excluded.mode,
                key_count = excluded.key_count,
                scratch_mask = excluded.scratch_mask,
                r7_version = CASE WHEN excluded.r7_version = '' AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.r7_version ELSE excluded.r7_version END,
                rhythm_judge_level = excluded.rhythm_judge_level,
                halves = excluded.halves,
                first_ticks = CASE WHEN excluded.first_ticks IS NULL AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.first_ticks ELSE excluded.first_ticks END,
                rating_hash = CASE WHEN (excluded.r7_version = '' OR excluded.rating_hash = '') AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.rating_hash ELSE excluded.rating_hash END,
                source_file_sha256 = CASE WHEN excluded.source_file_sha256 = '' AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.source_file_sha256 ELSE excluded.source_file_sha256 END,
                reading_version = CASE WHEN excluded.reading_version = '' AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.reading_version ELSE excluded.reading_version END,
                source_chart = CASE WHEN excluded.source_file_sha256 = '' AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.source_chart ELSE excluded.source_chart END,
                bms_md5 = CASE WHEN excluded.bms_md5 = '' AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.bms_md5 ELSE excluded.bms_md5 END,
                profile_id = CASE WHEN excluded.profile_id = '' AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.profile_id ELSE excluded.profile_id END,
                chart_rating_version = CASE WHEN (excluded.r7_version = '' OR (excluded.rhythm_score IS NULL AND excluded.chart_rating_version = '')) AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.chart_rating_version ELSE excluded.chart_rating_version END,
                play_rating_version = CASE WHEN (excluded.r7_version = '' OR (excluded.rhythm_score IS NULL AND excluded.chart_rating_version = '')) AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.play_rating_version ELSE excluded.play_rating_version END,
                official_rating_version = CASE WHEN (excluded.r7_version = '' OR (excluded.pp IS NULL AND excluded.official_rating_version = '')) AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.official_rating_version ELSE excluded.official_rating_version END,
                rating_calc_key = CASE WHEN (excluded.r7_version = '' OR (excluded.rhythm_score IS NULL AND excluded.chart_rating_version = '')) AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.rating_calc_key ELSE excluded.rating_calc_key END,
                chart_rating = CASE WHEN (excluded.r7_version = '' OR (excluded.rhythm_score IS NULL AND excluded.chart_rating_version = '')) AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.chart_rating ELSE excluded.chart_rating END,
                chart_skillsets = CASE WHEN (excluded.r7_version = '' OR (excluded.rhythm_score IS NULL AND excluded.chart_rating_version = '')) AND excluded.replay_sha256 = plays.replay_sha256 THEN plays.chart_skillsets ELSE excluded.chart_skillsets END;
            """;

        public OpenRtDatabase Database { get; }
        public DatabaseWriteQueue? WriteQueue { get; }
        public ChartNotesStore ChartNotes { get; }

        public PlayStore(OpenRtDatabase database, DatabaseWriteQueue? writeQueue = null)
        {
            ArgumentNullException.ThrowIfNull(database);
            Database = database;
            WriteQueue = writeQueue;
            ChartNotes = new ChartNotesStore(database, writeQueue);
        }

        /// <summary>
        /// Enqueues a fire-and-forget upsert when <see cref="WriteQueue"/> is attached, or executes synchronously
        /// otherwise. Returns false without writing when the database is read-only or the queue rejects the item.
        /// </summary>
        public bool TryEnqueueUpsert(PlayRecord record)
        {
            ArgumentNullException.ThrowIfNull(record);
            if (!Database.IsWritable)
                return false;

            if (WriteQueue != null)
                return WriteQueue.TryEnqueue((conn, tx) => UpsertOne(conn, tx, record));

            Database.ExecuteWriteTransaction((conn, tx) => UpsertOne(conn, tx, record));
            return true;
        }

        /// <summary>Upserts <paramref name="record"/> by <see cref="PlayRecord.ReplayPath"/>. No-op when read-only.</summary>
        public Task UpsertAsync(PlayRecord record, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(record);
            cancellationToken.ThrowIfCancellationRequested();
            if (!Database.IsWritable)
                return Task.CompletedTask;

            return ExecuteWriteAsync((conn, tx) => UpsertOne(conn, tx, record), cancellationToken);
        }

        /// <summary>Upserts all <paramref name="records"/> in a single write transaction. No-op when read-only or empty.</summary>
        public Task UpsertBatchAsync(IReadOnlyList<PlayRecord> records, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(records);
            cancellationToken.ThrowIfCancellationRequested();
            if (!Database.IsWritable || records.Count == 0)
                return Task.CompletedTask;

            var snapshot = new PlayRecord[records.Count];
            for (int i = 0; i < records.Count; i++)
                snapshot[i] = records[i] ?? throw new ArgumentException("ERR_PLAY_STORE_INVALID_RECORD: play record cannot be null.", nameof(records));

            return ExecuteWriteAsync((conn, tx) =>
            {
                using var cmd = CreateUpsertCommand(conn, tx, out var p);
                for (int i = 0; i < snapshot.Length; i++)
                {
                    BindPlay(conn, tx, p, snapshot[i]);
                    cmd.ExecuteNonQuery();
                }
            }, cancellationToken);
        }

        /// <summary>
        /// Removes rows that repeat a play: of the rows that hold one replay, told by its hash, the one that says most about
        /// it stays. A row without a hash is left alone. Returns how many went. No-op when read-only.
        /// </summary>
        public async Task<int> RemoveRepeatedRowsAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Database.IsWritable)
                return 0;

            int removed = 0;
            await ExecuteWriteAsync((conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = DeleteRepeatedRowsSql;
                removed = cmd.ExecuteNonQuery();
            }, cancellationToken).ConfigureAwait(false);
            return removed;
        }

        /// <summary>
        /// Records where the files of indexed plays are now and how they are stamped, in one write transaction. Nothing else
        /// of a row changes. No-op when read-only or empty.
        /// </summary>
        public Task UpdateFilesAsync(IReadOnlyList<PlayFileChange> changes, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(changes);
            cancellationToken.ThrowIfCancellationRequested();
            if (!Database.IsWritable || changes.Count == 0)
                return Task.CompletedTask;

            var snapshot = new List<PlayFileChange>(changes);
            return ExecuteWriteAsync((conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = UpdateFileSql;
                var from = cmd.Parameters.Add("$from_path", SqliteType.Text);
                var path = cmd.Parameters.Add("$replay_path", SqliteType.Text);
                var length = cmd.Parameters.Add("$file_length", SqliteType.Integer);
                var ticks = cmd.Parameters.Add("$write_ticks", SqliteType.Integer);
                foreach (PlayFileChange change in snapshot)
                {
                    from.Value = change.FromPath;
                    path.Value = change.ReplayPath;
                    length.Value = change.FileLength;
                    ticks.Value = change.WriteTicks;
                    cmd.ExecuteNonQuery();
                }
            }, cancellationToken);
        }

        /// <summary>
        /// Returns up to <paramref name="limit"/> top plays for <paramref name="chartHash"/> ordered by standardized
        /// R7 accuracy, R7 misses, R7 score, played score, and play timestamp. Plays without a result at R7
        /// (<c>r7_grade</c> empty) follow all that have one. The <paramref name="orderByR7"/> parameter
        /// is retained for caller compatibility.
        /// </summary>
        public List<PlayRecord> GetTopPlaysForChart(string chartHash, int limit = 50, bool orderByR7 = false)
        {
            ArgumentNullException.ThrowIfNull(chartHash);
            _ = orderByR7;
            if (limit <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(limit),
                    limit,
                    "ERR_PLAY_STORE_LIMIT_INVALID: limit must be greater than 0.");
            }

            var results = new List<PlayRecord>();
            using var conn = Database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.Parameters.AddWithValue("$chart_hash", chartHash);
            cmd.CommandText = SelectTopStandardizedSql;
            cmd.Parameters.AddWithValue("$limit", limit);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                results.Add(ReadPlay(reader));
            return results;
        }

        /// <summary>
        /// Returns up to <paramref name="limit"/> top plays for <paramref name="chartHash"/> partitioned by
        /// <paramref name="ruleset"/> and <paramref name="keyCount"/> (plus optional <paramref name="mode"/> and
        /// <paramref name="scratchMask"/>). Typing rulesets rank by R7 accuracy; VSRG rulesets rank by
        /// score descending (using <c>idx_plays_chart_ruleset_keys_score</c>), then accuracy and timestamp.
        /// </summary>
        public List<PlayRecord> GetTopPlaysForChart(
            string chartHash,
            int ruleset,
            int keyCount,
            int limit = 50,
            GameMode? mode = null,
            ulong? scratchMask = null)
        {
            ArgumentNullException.ThrowIfNull(chartHash);
            if (limit <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(limit),
                    limit,
                    "ERR_PLAY_STORE_LIMIT_INVALID: limit must be greater than 0.");
            }

            bool isTypingRuleset = ruleset is (int)OrtrRuleset.OpenRt or (int)OrtrRuleset.RhythmJudgeTyping;
            string orderClause = isTypingRuleset
                ? " ORDER BY (CASE WHEN r7_grade != '' THEN r7_accuracy_e5 ELSE accuracy_e5 END) DESC," +
                  " (CASE WHEN r7_grade != '' THEN r7_miss ELSE miss END) ASC," +
                  " (CASE WHEN r7_grade != '' THEN r7_score ELSE score END) DESC," +
                  " score DESC, played_at_utc DESC LIMIT $limit;"
                : " ORDER BY score DESC, accuracy_e5 DESC, played_at_utc DESC LIMIT $limit;";

            string sql = "SELECT " + SelectColumns + " FROM plays WHERE chart_hash = $chart_hash AND ruleset = $ruleset AND key_count = $key_count";
            if (mode.HasValue) sql += " AND mode = $mode";
            if (scratchMask.HasValue) sql += " AND scratch_mask = $scratch_mask";
            sql += orderClause;

            var results = new List<PlayRecord>();
            using var conn = Database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("$chart_hash", chartHash);
            cmd.Parameters.AddWithValue("$ruleset", ruleset);
            cmd.Parameters.AddWithValue("$key_count", keyCount);
            if (mode.HasValue) cmd.Parameters.AddWithValue("$mode", (int)mode.Value);
            if (scratchMask.HasValue) cmd.Parameters.AddWithValue("$scratch_mask", unchecked((long)scratchMask.Value));
            cmd.Parameters.AddWithValue("$limit", limit);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                results.Add(ReadPlay(reader));
            return results;
        }

        /// <summary>
        /// Returns up to <paramref name="limit"/> top plays for <paramref name="chartHash"/> and, when
        /// <paramref name="sourceFileSha256"/> is non-empty, earlier readings of the same source chart identified by
        /// (<paramref name="sourceFileSha256"/>, <paramref name="sourceChart"/>).
        /// </summary>
        public List<PlayRecord> GetTopPlaysForChart(
            string chartHash,
            string? sourceFileSha256,
            string? sourceChart,
            int limit = 50,
            bool orderByR7 = false)
        {
            ArgumentNullException.ThrowIfNull(chartHash);
            _ = orderByR7;
            if (limit <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(limit),
                    limit,
                    "ERR_PLAY_STORE_LIMIT_INVALID: limit must be greater than 0.");
            }

            bool hasHash = !string.IsNullOrEmpty(chartHash);
            bool hasSource = !string.IsNullOrEmpty(sourceFileSha256);
            if (!hasHash && !hasSource)
                return new List<PlayRecord>();

            var results = new List<PlayRecord>();
            using var conn = Database.CreateConnection();
            using var cmd = conn.CreateCommand();
            if (hasHash && hasSource)
            {
                cmd.CommandText = SelectTopWithSourceSql;
                cmd.Parameters.AddWithValue("$chart_hash", chartHash);
                cmd.Parameters.AddWithValue("$source_file_sha256", sourceFileSha256!);
                cmd.Parameters.AddWithValue("$source_chart", sourceChart ?? "");
            }
            else if (hasSource)
            {
                cmd.CommandText = SelectTopBySourceOnlySql;
                cmd.Parameters.AddWithValue("$source_file_sha256", sourceFileSha256!);
                cmd.Parameters.AddWithValue("$source_chart", sourceChart ?? "");
            }
            else
            {
                cmd.CommandText = SelectTopStandardizedSql;
                cmd.Parameters.AddWithValue("$chart_hash", chartHash);
            }
            cmd.Parameters.AddWithValue("$limit", limit);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                results.Add(ReadPlay(reader));
            return results;
        }

        /// <summary>Returns up to <paramref name="limit"/> top plays for <paramref name="difficulty"/>, including earlier readings of the same source chart.</summary>
        public List<PlayRecord> GetTopPlaysForChart(BeatmapDifficulty difficulty, int limit = 50, bool orderByR7 = false)
        {
            ArgumentNullException.ThrowIfNull(difficulty);
            return GetTopPlaysForChart(difficulty.ChartHash ?? "", difficulty.SourceFileSha256, difficulty.SourceChart, limit, orderByR7);
        }

        /// <summary>
        /// Returns up to <paramref name="limit"/> top plays for a chart at <paramref name="ratePermille"/>, ordered by
        /// standardized R7 rank.
        /// </summary>
        public List<PlayRecord> GetTopPlaysForChartAtRate(
            string chartHash,
            int ratePermille,
            string? sourceFileSha256 = null,
            string? sourceChart = null,
            int limit = 50)
        {
            ArgumentNullException.ThrowIfNull(chartHash);
            if (ratePermille <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(ratePermille),
                    ratePermille,
                    "ERR_PLAY_STORE_RATE_INVALID: ratePermille must be greater than 0.");
            }
            if (limit <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(limit),
                    limit,
                    "ERR_PLAY_STORE_LIMIT_INVALID: limit must be greater than 0.");
            }

            bool hasHash = !string.IsNullOrEmpty(chartHash);
            bool hasSource = !string.IsNullOrEmpty(sourceFileSha256);
            if (!hasHash && !hasSource)
                return new List<PlayRecord>();

            var results = new List<PlayRecord>();
            using var conn = Database.CreateConnection();
            using var cmd = conn.CreateCommand();
            if (hasHash && hasSource)
            {
                cmd.CommandText = SelectTopAtRateWithSourceSql;
                cmd.Parameters.AddWithValue("$chart_hash", chartHash);
                cmd.Parameters.AddWithValue("$source_file_sha256", sourceFileSha256!);
                cmd.Parameters.AddWithValue("$source_chart", sourceChart ?? "");
            }
            else if (hasSource)
            {
                cmd.CommandText = SelectTopAtRateBySourceOnlySql;
                cmd.Parameters.AddWithValue("$source_file_sha256", sourceFileSha256!);
                cmd.Parameters.AddWithValue("$source_chart", sourceChart ?? "");
            }
            else
            {
                cmd.CommandText = SelectTopAtRateSql;
                cmd.Parameters.AddWithValue("$chart_hash", chartHash);
            }
            cmd.Parameters.AddWithValue("$rate_permille", ratePermille);
            cmd.Parameters.AddWithValue("$limit", limit);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                results.Add(ReadPlay(reader));
            return results;
        }

        /// <summary>
        /// Returns up to <paramref name="limit"/> top plays for a chart across all playback speeds, ordered by
        /// Rhythm Score descending, then standardized R7 accuracy, score, and play timestamp.
        /// </summary>
        public List<PlayRecord> GetTopPlaysForChartByRhythmScore(
            string chartHash,
            string? sourceFileSha256 = null,
            string? sourceChart = null,
            int limit = 50)
        {
            ArgumentNullException.ThrowIfNull(chartHash);
            if (limit <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(limit),
                    limit,
                    "ERR_PLAY_STORE_LIMIT_INVALID: limit must be greater than 0.");
            }

            bool hasHash = !string.IsNullOrEmpty(chartHash);
            bool hasSource = !string.IsNullOrEmpty(sourceFileSha256);
            if (!hasHash && !hasSource)
                return new List<PlayRecord>();

            var results = new List<PlayRecord>();
            using var conn = Database.CreateConnection();
            using var cmd = conn.CreateCommand();
            if (hasHash && hasSource)
            {
                cmd.CommandText = SelectTopByRhythmScoreWithSourceSql;
                cmd.Parameters.AddWithValue("$chart_hash", chartHash);
                cmd.Parameters.AddWithValue("$source_file_sha256", sourceFileSha256!);
                cmd.Parameters.AddWithValue("$source_chart", sourceChart ?? "");
            }
            else if (hasSource)
            {
                cmd.CommandText = SelectTopByRhythmScoreSourceOnlySql;
                cmd.Parameters.AddWithValue("$source_file_sha256", sourceFileSha256!);
                cmd.Parameters.AddWithValue("$source_chart", sourceChart ?? "");
            }
            else
            {
                cmd.CommandText = SelectTopByRhythmScoreSql;
                cmd.Parameters.AddWithValue("$chart_hash", chartHash);
            }
            cmd.Parameters.AddWithValue("$limit", limit);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                results.Add(ReadPlay(reader));
            return results;
        }

        /// <summary>Returns the highest-ranked play for <paramref name="chartHash"/>, or null when none exist.</summary>
        public PlayRecord? GetBestPlayForChart(string chartHash, bool orderByR7 = false)
        {
            var top = GetTopPlaysForChart(chartHash, limit: 1, orderByR7: orderByR7);
            return top.Count > 0 ? top[0] : null;
        }

        /// <summary>Returns the highest-ranked play for a chart including earlier readings of the same source chart, or null when none exist.</summary>
        public PlayRecord? GetBestPlayForChart(string chartHash, string? sourceFileSha256, string? sourceChart, bool orderByR7 = false)
        {
            var top = GetTopPlaysForChart(chartHash, sourceFileSha256, sourceChart, limit: 1, orderByR7: orderByR7);
            return top.Count > 0 ? top[0] : null;
        }

        /// <summary>
        /// Returns the highest-ranked play for <paramref name="chartHash"/> scoped to <paramref name="ruleset"/> and
        /// <paramref name="keyCount"/> (plus optional <paramref name="mode"/> and <paramref name="scratchMask"/>), or null when none exist.
        /// </summary>
        public PlayRecord? GetBestPlayForChart(
            string chartHash,
            int ruleset,
            int keyCount,
            GameMode? mode = null,
            ulong? scratchMask = null)
        {
            var top = GetTopPlaysForChart(chartHash, ruleset, keyCount, limit: 1, mode: mode, scratchMask: scratchMask);
            return top.Count > 0 ? top[0] : null;
        }

        /// <summary>Returns the play indexed at <paramref name="replayPath"/>, or null when absent.</summary>
        public PlayRecord? GetByReplayPath(string replayPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(replayPath);
            using var conn = Database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = SelectByReplayPathSql;
            cmd.Parameters.AddWithValue("$replay_path", replayPath);
            using var reader = cmd.ExecuteReader();
            return reader.Read() ? ReadPlay(reader) : null;
        }

        /// <summary>Loads the file stamp of every indexed play, keyed by <c>replay_path</c>.</summary>
        public Dictionary<string, PlayFileStamp> LoadFileStamps()
        {
            var stamps = new Dictionary<string, PlayFileStamp>(StringComparer.Ordinal);
            using var conn = Database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = SelectFileStampsSql;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                string path = reader.GetString(0);
                stamps[path] = new PlayFileStamp(reader.GetInt64(1), reader.GetInt64(2), reader.GetString(3));
            }
            return stamps;
        }

        /// <summary>
        /// Every play still to be judged at R7, the plays of one chart together. A play that this
        /// <see cref="R7Evaluator.Version"/> has failed to judge is not one of them.
        /// </summary>
        public List<PlayWithoutR7> LoadPlaysWithoutR7()
        {
            var plays = new List<PlayWithoutR7>();
            using var conn = Database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = SelectPlaysWithoutR7Sql;
            cmd.Parameters.AddWithValue("$origin_openrt", (int)OrtrReplay.OriginOpenRt);
            cmd.Parameters.AddWithValue("$ruleset_openrt", (int)OrtrReplay.RulesetOpenRt);
            cmd.Parameters.AddWithValue("$rules_openrt_ver", OrtrPackage.CurrentRulesVersionFor(OrtrReplay.RulesetOpenRt)!);
            cmd.Parameters.AddWithValue("$ruleset_vsrg_continuous", (int)OrtrReplay.RulesetVsrgContinuous);
            cmd.Parameters.AddWithValue("$rules_vsrg_continuous_ver", OrtrPackage.CurrentRulesVersionFor(OrtrReplay.RulesetVsrgContinuous)!);
            cmd.Parameters.AddWithValue("$ruleset_vsrg_timed_od", (int)OrtrReplay.RulesetVsrgTimedOd);
            cmd.Parameters.AddWithValue("$rules_vsrg_timed_od_ver", OrtrPackage.CurrentRulesVersionFor(OrtrReplay.RulesetVsrgTimedOd)!);
            cmd.Parameters.AddWithValue("$ruleset_rj_typing", (int)OrtrReplay.RulesetRhythmJudgeTyping);
            cmd.Parameters.AddWithValue("$rules_rj_typing_ver", OrtrPackage.CurrentRulesVersionFor(OrtrReplay.RulesetRhythmJudgeTyping)!);
            cmd.Parameters.AddWithValue("$ruleset_rj_lanes", (int)OrtrReplay.RulesetRhythmJudgeLanes);
            cmd.Parameters.AddWithValue("$rules_rj_lanes_ver", OrtrPackage.CurrentRulesVersionFor(OrtrReplay.RulesetRhythmJudgeLanes)!);
            cmd.Parameters.AddWithValue("$version", R7Evaluator.Version);
            cmd.Parameters.AddWithValue("$failed_version", R7Evaluator.FailedVersion);
            cmd.Parameters.AddWithValue("$typing_chart_ver", Rating.RhythmRating.Version);
            cmd.Parameters.AddWithValue("$typing_play_ver", Rating.RhythmScore.Version);
            cmd.Parameters.AddWithValue("$mania_chart_ver", Rating.MultiKeyRatingCalculator.DefaultCalcVersion);
            cmd.Parameters.AddWithValue("$mania_play_ver", Rating.VsrgPerformanceCalculator.Version);
            cmd.Parameters.AddWithValue("$official_ver", Rating.Official.OfficialFormulas.Version);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                plays.Add(new PlayWithoutR7(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetInt64(4),
                    reader.IsDBNull(5) ? 5.0 : reader.GetDouble(5),
                    (GameMode)reader.GetInt32(6),
                    reader.GetInt64(7) != 0,
                    reader.GetInt64(8) != 0,
                    reader.GetInt64(9) != 0));
            }
            return plays;
        }

        /// <summary>
        /// Records that judging these plays at R7 failed, leaving everything else of their rows as it is. No-op when
        /// read-only.
        /// </summary>
        public Task MarkR7FailedAsync(IReadOnlyList<string> replayPaths, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(replayPaths);
            cancellationToken.ThrowIfCancellationRequested();
            if (!Database.IsWritable || replayPaths.Count == 0)
                return Task.CompletedTask;

            var snapshot = new List<string>(replayPaths);
            return ExecuteWriteAsync((conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = MarkR7FailedSql;
                cmd.Parameters.AddWithValue("$failed_version", R7Evaluator.FailedVersion);
                var pathParam = cmd.Parameters.Add("$replay_path", SqliteType.Text);
                for (int i = 0; i < snapshot.Count; i++)
                {
                    pathParam.Value = snapshot[i];
                    cmd.ExecuteNonQuery();
                }
            }, cancellationToken);
        }

        /// <summary>
        /// The plays of every chart that has any, keyed by chart hash without regard to case. Matching them to the library
        /// happens in memory, because sets from external folders have no rows in the database.
        /// </summary>
        public Dictionary<string, ChartPlays> LoadChartPlays()
        {
            var plays = new Dictionary<string, ChartPlays>(StringComparer.OrdinalIgnoreCase);
            using var conn = Database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = SelectChartPlaysSql;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                string hash = reader.GetString(0);
                int count = reader.GetInt32(1);
                DateTime? last = !reader.IsDBNull(2)
                    && DateTime.TryParse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var time)
                        ? time
                        : null;
                // Two spellings of one hash are one chart.
                if (plays.TryGetValue(hash, out var other))
                {
                    count += other.Count;
                    if (other.LastPlayedUtc > last || last == null) last = other.LastPlayedUtc;
                }
                plays[hash] = new ChartPlays(count, last);
            }
            return plays;
        }

        /// <summary>Counts all indexed plays, or plays for a specific <paramref name="chartHash"/> when supplied.</summary>
        public long CountPlays(string? chartHash = null)
        {
            using var conn = Database.CreateConnection();
            using var cmd = conn.CreateCommand();
            if (chartHash == null)
            {
                cmd.CommandText = CountAllSql;
            }
            else
            {
                cmd.CommandText = CountByChartSql;
                cmd.Parameters.AddWithValue("$chart_hash", chartHash);
            }
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        /// <summary>Counts indexed plays matching optional <paramref name="mode"/> and <paramref name="keyCount"/> filters.</summary>
        public long CountPlays(GameMode? mode, int? keyCount)
        {
            using var conn = Database.CreateConnection();
            using var cmd = conn.CreateCommand();
            if (!mode.HasValue && !keyCount.HasValue)
            {
                cmd.CommandText = CountAllSql;
            }
            else
            {
                var clauses = new List<string>(2);
                if (mode.HasValue)
                {
                    clauses.Add("mode = $mode");
                    cmd.Parameters.AddWithValue("$mode", (int)mode.Value);
                }
                if (keyCount.HasValue)
                {
                    clauses.Add("key_count = $key_count");
                    cmd.Parameters.AddWithValue("$key_count", keyCount.Value);
                }
                cmd.CommandText = "SELECT COUNT(*) FROM plays WHERE " + string.Join(" AND ", clauses) + ";";
            }
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        private Task ExecuteWriteAsync(Action<SqliteConnection, SqliteTransaction> work, CancellationToken cancellationToken)
        {
            if (WriteQueue != null)
                return WriteQueue.EnqueueAsync(work, cancellationToken);

            Database.ExecuteWriteTransaction(work);
            return Task.CompletedTask;
        }

        private static void UpsertOne(SqliteConnection conn, SqliteTransaction tx, PlayRecord record)
        {
            using var cmd = CreateUpsertCommand(conn, tx, out var p);
            BindPlay(conn, tx, p, record);
            cmd.ExecuteNonQuery();
        }

        private static PlayRecord ReadPlay(SqliteDataReader r) => new()
        {
            Id = r.GetInt64(0),
            ReplayPath = r.GetString(1),
            ReplaySha256 = r.GetString(2),
            FileLength = r.GetInt64(3),
            WriteTicks = r.GetInt64(4),
            ChartHash = r.GetString(5),
            OnlineMapId = r.IsDBNull(6) ? null : r.GetString(6),
            OnlineChartId = r.IsDBNull(7) ? null : r.GetString(7),
            ChartName = r.IsDBNull(8) ? null : r.GetString(8),
            Player = r.IsDBNull(9) ? null : r.GetString(9),
            PlayedAtUtc = r.GetString(10),
            GameVersion = r.GetString(11),
            Origin = r.GetInt32(12),
            Ruleset = r.GetInt32(13),
            RulesVersion = r.GetString(14),
            Score = r.GetInt64(15),
            Accuracy = r.GetDouble(16),
            AccuracyE5 = r.GetInt64(17),
            MaxCombo = r.GetInt32(18),
            Grade = r.GetString(19),
            Marvelous = r.GetInt32(20),
            Perfect = r.GetInt32(21),
            Great = r.GetInt32(22),
            Good = r.GetInt32(23),
            Bad = r.GetInt32(24),
            Miss = r.GetInt32(25),
            JudgeLevel = r.IsDBNull(26) ? null : r.GetInt32(26),
            OverallDifficulty = r.GetDouble(27),
            OdOverride = r.IsDBNull(28) ? null : r.GetDouble(28),
            RatePermille = r.GetInt32(29),
            Mods = r.GetString(30),
            AudioOffsetMs = r.GetInt64(31),
            VisualOffsetMs = r.GetInt64(32),
            ReleaseOffsetMs = r.GetInt64(33),
            StoryboardVisuals = r.IsDBNull(34) ? null : r.GetInt64(34) != 0,
            RhythmScore = r.IsDBNull(35) ? null : r.GetDouble(35),
            Pp = r.IsDBNull(36) ? null : r.GetDouble(36),
            MeanErrorMs = r.IsDBNull(37) ? null : r.GetDouble(37),
            UnstableRate = r.IsDBNull(38) ? null : r.GetDouble(38),
            R7Score = r.GetInt64(39),
            R7Accuracy = r.GetDouble(40),
            R7AccuracyE5 = r.GetInt64(41),
            R7Grade = r.GetString(42),
            R7Marvelous = r.GetInt32(43),
            R7Perfect = r.GetInt32(44),
            R7Great = r.GetInt32(45),
            R7Good = r.GetInt32(46),
            R7Bad = r.GetInt32(47),
            R7Miss = r.GetInt32(48),
            Mode = (GameMode)r.GetInt32(49),
            KeyCount = r.GetInt32(50),
            ScratchMask = unchecked((ulong)r.GetInt64(51)),
            R7Version = r.GetString(52),
            RhythmJudgeLevel = r.IsDBNull(53) ? null : r.GetInt32(53),
            Halves = r.GetInt32(54),
            FirstTicks = r.IsDBNull(55) ? null : r.GetInt64(55),
            RatingHash = r.GetString(56),
            SourceFileSha256 = r.GetString(57),
            ReadingVersion = r.GetString(58),
            SourceChart = r.GetString(59),
            BmsMd5 = r.GetString(60),
            ProfileId = r.GetString(61),
            ChartRatingVersion = r.GetString(62),
            PlayRatingVersion = r.GetString(63),
            OfficialRatingVersion = r.GetString(64),
            RatingCalcKey = r.IsDBNull(65) ? null : r.GetInt64(65),
            ChartRating = r.IsDBNull(66) ? null : r.GetInt32(66),
            ChartSkillsets = r.IsDBNull(67) ? null : (byte[])r.GetValue(67)
        };

        private readonly record struct PlayParameters(
            SqliteParameter ReplayPath, SqliteParameter ReplaySha256, SqliteParameter FileLength, SqliteParameter WriteTicks,
            SqliteParameter ChartHash, SqliteParameter OnlineMapId, SqliteParameter OnlineChartId, SqliteParameter ChartName,
            SqliteParameter Player, SqliteParameter PlayedAtUtc, SqliteParameter GameVersion, SqliteParameter Origin,
            SqliteParameter Ruleset, SqliteParameter RulesVersion, SqliteParameter Score, SqliteParameter Accuracy,
            SqliteParameter AccuracyE5, SqliteParameter MaxCombo, SqliteParameter Grade, SqliteParameter Marvelous,
            SqliteParameter Perfect, SqliteParameter Great, SqliteParameter Good, SqliteParameter Bad, SqliteParameter Miss,
            SqliteParameter JudgeLevel, SqliteParameter OverallDifficulty, SqliteParameter OdOverride,
            SqliteParameter RatePermille, SqliteParameter Mods, SqliteParameter AudioOffsetMs,
            SqliteParameter VisualOffsetMs, SqliteParameter ReleaseOffsetMs, SqliteParameter StoryboardVisuals,
            SqliteParameter RhythmScore, SqliteParameter Pp, SqliteParameter MeanErrorMs, SqliteParameter UnstableRate,
            SqliteParameter R7Score, SqliteParameter R7Accuracy, SqliteParameter R7AccuracyE5, SqliteParameter R7Grade,
            SqliteParameter R7Marvelous, SqliteParameter R7Perfect, SqliteParameter R7Great, SqliteParameter R7Good,
            SqliteParameter R7Bad, SqliteParameter R7Miss,
            SqliteParameter Mode, SqliteParameter KeyCount, SqliteParameter ScratchMask,
            SqliteParameter R7Version, SqliteParameter RhythmJudgeLevel, SqliteParameter Halves,
            SqliteParameter FirstTicks, SqliteParameter RatingHash,
            SqliteParameter SourceFileSha256, SqliteParameter ReadingVersion, SqliteParameter SourceChart,
            SqliteParameter BmsMd5, SqliteParameter ProfileId,
            SqliteParameter ChartRatingVersion, SqliteParameter PlayRatingVersion, SqliteParameter OfficialRatingVersion,
            SqliteParameter RatingCalcKey, SqliteParameter ChartRating, SqliteParameter ChartSkillsets);

        private static SqliteCommand CreateUpsertCommand(SqliteConnection conn, SqliteTransaction tx, out PlayParameters p)
        {
            var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = UpsertPlaySql;
            p = new PlayParameters(
                cmd.Parameters.Add("$replay_path", SqliteType.Text),
                cmd.Parameters.Add("$replay_sha256", SqliteType.Text),
                cmd.Parameters.Add("$file_length", SqliteType.Integer),
                cmd.Parameters.Add("$write_ticks", SqliteType.Integer),
                cmd.Parameters.Add("$chart_hash", SqliteType.Text),
                cmd.Parameters.Add("$online_map_id", SqliteType.Text),
                cmd.Parameters.Add("$online_chart_id", SqliteType.Text),
                cmd.Parameters.Add("$chart_name", SqliteType.Text),
                cmd.Parameters.Add("$player", SqliteType.Text),
                cmd.Parameters.Add("$played_at_utc", SqliteType.Text),
                cmd.Parameters.Add("$game_version", SqliteType.Text),
                cmd.Parameters.Add("$origin", SqliteType.Integer),
                cmd.Parameters.Add("$ruleset", SqliteType.Integer),
                cmd.Parameters.Add("$rules_version", SqliteType.Text),
                cmd.Parameters.Add("$score", SqliteType.Integer),
                cmd.Parameters.Add("$accuracy", SqliteType.Real),
                cmd.Parameters.Add("$accuracy_e5", SqliteType.Integer),
                cmd.Parameters.Add("$max_combo", SqliteType.Integer),
                cmd.Parameters.Add("$grade", SqliteType.Text),
                cmd.Parameters.Add("$marvelous", SqliteType.Integer),
                cmd.Parameters.Add("$perfect", SqliteType.Integer),
                cmd.Parameters.Add("$great", SqliteType.Integer),
                cmd.Parameters.Add("$good", SqliteType.Integer),
                cmd.Parameters.Add("$bad", SqliteType.Integer),
                cmd.Parameters.Add("$miss", SqliteType.Integer),
                cmd.Parameters.Add("$judge_level", SqliteType.Integer),
                cmd.Parameters.Add("$overall_difficulty", SqliteType.Real),
                cmd.Parameters.Add("$od_override", SqliteType.Real),
                cmd.Parameters.Add("$rate_permille", SqliteType.Integer),
                cmd.Parameters.Add("$mods", SqliteType.Text),
                cmd.Parameters.Add("$audio_offset_ms", SqliteType.Integer),
                cmd.Parameters.Add("$visual_offset_ms", SqliteType.Integer),
                cmd.Parameters.Add("$release_offset_ms", SqliteType.Integer),
                cmd.Parameters.Add("$storyboard_visuals", SqliteType.Integer),
                cmd.Parameters.Add("$rhythm_score", SqliteType.Real),
                cmd.Parameters.Add("$pp", SqliteType.Real),
                cmd.Parameters.Add("$mean_error_ms", SqliteType.Real),
                cmd.Parameters.Add("$unstable_rate", SqliteType.Real),
                cmd.Parameters.Add("$r7_score", SqliteType.Integer),
                cmd.Parameters.Add("$r7_accuracy", SqliteType.Real),
                cmd.Parameters.Add("$r7_accuracy_e5", SqliteType.Integer),
                cmd.Parameters.Add("$r7_grade", SqliteType.Text),
                cmd.Parameters.Add("$r7_marvelous", SqliteType.Integer),
                cmd.Parameters.Add("$r7_perfect", SqliteType.Integer),
                cmd.Parameters.Add("$r7_great", SqliteType.Integer),
                cmd.Parameters.Add("$r7_good", SqliteType.Integer),
                cmd.Parameters.Add("$r7_bad", SqliteType.Integer),
                cmd.Parameters.Add("$r7_miss", SqliteType.Integer),
                cmd.Parameters.Add("$mode", SqliteType.Integer),
                cmd.Parameters.Add("$key_count", SqliteType.Integer),
                cmd.Parameters.Add("$scratch_mask", SqliteType.Integer),
                cmd.Parameters.Add("$r7_version", SqliteType.Text),
                cmd.Parameters.Add("$rhythm_judge_level", SqliteType.Integer),
                cmd.Parameters.Add("$halves", SqliteType.Integer),
                cmd.Parameters.Add("$first_ticks", SqliteType.Integer),
                cmd.Parameters.Add("$rating_hash", SqliteType.Text),
                cmd.Parameters.Add("$source_file_sha256", SqliteType.Text),
                cmd.Parameters.Add("$reading_version", SqliteType.Text),
                cmd.Parameters.Add("$source_chart", SqliteType.Text),
                cmd.Parameters.Add("$bms_md5", SqliteType.Text),
                cmd.Parameters.Add("$profile_id", SqliteType.Text),
                cmd.Parameters.Add("$chart_rating_version", SqliteType.Text),
                cmd.Parameters.Add("$play_rating_version", SqliteType.Text),
                cmd.Parameters.Add("$official_rating_version", SqliteType.Text),
                cmd.Parameters.Add("$rating_calc_key", SqliteType.Integer),
                cmd.Parameters.Add("$chart_rating", SqliteType.Integer),
                cmd.Parameters.Add("$chart_skillsets", SqliteType.Blob));
            return cmd;
        }

        private static void BindPlay(SqliteConnection conn, SqliteTransaction tx, PlayParameters p, PlayRecord r)
        {
            p.ReplayPath.Value = r.ReplayPath ?? "";
            p.ReplaySha256.Value = r.ReplaySha256 ?? "";
            p.FileLength.Value = r.FileLength;
            p.WriteTicks.Value = r.WriteTicks;
            p.ChartHash.Value = r.ChartHash ?? "";
            p.FirstTicks.Value = (object?)r.FirstTicks ?? DBNull.Value;
            p.RatingHash.Value = r.RatingHash ?? "";
            p.SourceFileSha256.Value = r.SourceFileSha256 ?? "";
            p.ReadingVersion.Value = r.ReadingVersion ?? "";
            p.SourceChart.Value = r.SourceChart ?? "";
            p.BmsMd5.Value = r.BmsMd5 ?? "";
            p.ProfileId.Value = r.ProfileId ?? "";
            p.OnlineMapId.Value = (object?)r.OnlineMapId ?? DBNull.Value;
            p.OnlineChartId.Value = (object?)r.OnlineChartId ?? DBNull.Value;
            p.ChartName.Value = (object?)r.ChartName ?? DBNull.Value;
            p.Player.Value = (object?)r.Player ?? DBNull.Value;
            p.PlayedAtUtc.Value = r.PlayedAtUtc ?? "";
            p.GameVersion.Value = r.GameVersion ?? "";
            p.Origin.Value = r.Origin;
            p.Ruleset.Value = r.Ruleset;
            p.RulesVersion.Value = r.RulesVersion ?? "";
            p.Score.Value = r.Score;
            p.Accuracy.Value = r.Accuracy;
            p.AccuracyE5.Value = r.AccuracyE5;
            p.MaxCombo.Value = r.MaxCombo;
            p.Grade.Value = r.Grade ?? "";
            p.Marvelous.Value = r.Marvelous;
            p.Perfect.Value = r.Perfect;
            p.Great.Value = r.Great;
            p.Good.Value = r.Good;
            p.Bad.Value = r.Bad;
            p.Miss.Value = r.Miss;
            p.JudgeLevel.Value = (object?)r.JudgeLevel ?? DBNull.Value;
            p.OverallDifficulty.Value = r.OverallDifficulty;
            p.OdOverride.Value = (object?)r.OdOverride ?? DBNull.Value;
            p.RatePermille.Value = PlaybackSpeed.SanitizePermille(r.RatePermille);
            p.Mods.Value = PlaybackSpeed.StripSpeedModsCsv(r.Mods);
            p.AudioOffsetMs.Value = r.AudioOffsetMs;
            p.VisualOffsetMs.Value = r.VisualOffsetMs;
            p.ReleaseOffsetMs.Value = r.ReleaseOffsetMs;
            p.StoryboardVisuals.Value = r.StoryboardVisuals is bool sb ? (sb ? 1 : 0) : DBNull.Value;
            p.RhythmScore.Value = (object?)r.RhythmScore ?? DBNull.Value;
            p.Pp.Value = (object?)r.Pp ?? DBNull.Value;
            p.MeanErrorMs.Value = (object?)r.MeanErrorMs ?? DBNull.Value;
            p.UnstableRate.Value = (object?)r.UnstableRate ?? DBNull.Value;
            p.R7Score.Value = r.R7Score;
            p.R7Accuracy.Value = r.R7Accuracy;
            p.R7AccuracyE5.Value = r.R7AccuracyE5;
            p.R7Grade.Value = r.R7Grade ?? "";
            p.R7Marvelous.Value = r.R7Marvelous;
            p.R7Perfect.Value = r.R7Perfect;
            p.R7Great.Value = r.R7Great;
            p.R7Good.Value = r.R7Good;
            p.R7Bad.Value = r.R7Bad;
            p.R7Miss.Value = r.R7Miss;
            p.Mode.Value = (int)r.Mode;
            p.KeyCount.Value = r.Mode == GameMode.Typing && r.KeyCount <= 0 ? FormatKeys.KeyCount : r.KeyCount;
            p.ScratchMask.Value = unchecked((long)r.ScratchMask);
            p.R7Version.Value = r.R7Version ?? "";
            p.RhythmJudgeLevel.Value = (object?)r.RhythmJudgeLevel ?? DBNull.Value;
            p.Halves.Value = r.Halves;
            p.ChartRatingVersion.Value = r.ChartRatingVersion ?? "";
            p.PlayRatingVersion.Value = r.PlayRatingVersion ?? "";
            p.OfficialRatingVersion.Value = r.OfficialRatingVersion ?? "";
            long? calcKey = r.RatingCalcKey;
            if (calcKey == null && r.RatingCalculator != null)
                calcKey = RatingStore.EnsureCalculator(conn, tx, r.RatingCalculator);
            p.RatingCalcKey.Value = (object?)calcKey ?? DBNull.Value;
            p.ChartRating.Value = (object?)r.ChartRating ?? DBNull.Value;
            p.ChartSkillsets.Value = (object?)r.ChartSkillsets ?? DBNull.Value;
        }
    }
}
