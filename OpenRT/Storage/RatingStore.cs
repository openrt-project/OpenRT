using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Data.Sqlite;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Rating;

namespace OpenRT.Storage
{
    /// <summary>Partitions cached ratings in <c>chart_ratings</c> by gameplay mode, key count, and calculator identity.</summary>
    public readonly record struct RatingScope(GameMode Mode, int KeyCount, string CalcId, string CalcVersion)
    {
        /// <summary>Default partition for Typing charts rated by Rhythm Rating and the official star formula.</summary>
        public static RatingScope Typing => new(GameMode.Typing, FormatKeys.KeyCount, RatingStore.TypingCalcId, RhythmRating.Version);
    }

    /// <summary>One cached rating entry together with the <see cref="RatingScope"/> partition it belongs to.</summary>
    public sealed record ScopedChartRating(string RatingKey, RatingScope Scope, ChartRatings Ratings);

    /// <summary>
    /// Reads and updates cached chart ratings in SQLite (<c>chart_ratings</c>), partitioned by
    /// <c>(mode, key_count, calc_id, calc_version)</c> so VSRG and Typing calculators never collide.
    /// Failed charts are stored as a single sentinel row at <c>rate = 0.0</c> with <c>failed = 1</c>.
    /// </summary>
    public sealed class RatingStore
    {
        public const string TypingCalcId = "typing";
        private const double FailedSentinelRate = 0.0;

        private const string SelectScopedRatingsSql = """
            SELECT
                rating_key,
                rate,
                file_length,
                write_ticks,
                rr,
                rr_status,
                sr,
                failed,
                overall_difficulty,
                tempo_bpm,
                timing_hash
            FROM chart_ratings
            WHERE mode = $mode
              AND key_count = $key_count
              AND calc_id = $calc_id
              AND calc_version = $calc_version
              AND model_fingerprint = $model_fingerprint
              AND official_version = $official_version
            ORDER BY rating_key, rate;
            """;

        private const string SelectVsrgScopedRatingsSql = """
            SELECT
                rating_key,
                rate,
                file_length,
                write_ticks,
                rr,
                rr_status,
                sr,
                failed,
                chart_hash,
                official_version,
                overall_difficulty,
                tempo_bpm,
                timing_hash
            FROM chart_ratings
            WHERE mode = $mode
              AND key_count = $key_count
              AND calc_id = $calc_id
              AND calc_version = $calc_version
              AND model_fingerprint = $model_fingerprint
              AND ($official_version = '' OR official_version = $official_version)
            ORDER BY rating_key, rate;
            """;

        private const string SelectCalculatorRatingsSql = """
            SELECT
                key_count,
                rating_key,
                rate,
                file_length,
                write_ticks,
                rr,
                rr_status,
                sr,
                failed,
                overall_difficulty,
                tempo_bpm,
                timing_hash
            FROM chart_ratings
            WHERE mode = $mode
              AND calc_id = $calc_id
              AND calc_version = $calc_version
              AND model_fingerprint = $model_fingerprint
              AND official_version = $official_version
            ORDER BY key_count, rating_key, rate;
            """;

        private const string SelectVsrgCalculatorRatingsSql = """
            SELECT
                key_count,
                rating_key,
                rate,
                file_length,
                write_ticks,
                rr,
                rr_status,
                sr,
                failed,
                chart_hash,
                official_version,
                overall_difficulty,
                tempo_bpm,
                timing_hash
            FROM chart_ratings
            WHERE mode = $mode
              AND calc_id = $calc_id
              AND calc_version = $calc_version
              AND model_fingerprint = $model_fingerprint
              AND ($official_version = '' OR official_version = $official_version)
            ORDER BY key_count, rating_key, rate;
            """;

        private const string SelectExactHashSkillsetsSql = """
            SELECT official_version
            FROM chart_ratings
            WHERE chart_hash = $chart_hash
              AND rate = $rate
              AND mode = $mode
              AND key_count = $key_count
              AND calc_id = $calc_id
              AND calc_version = $calc_version
              AND failed = 0
            ORDER BY rating_key = $rating_key DESC, rating_key
            LIMIT 1;
            """;

        private const string SelectClosestHashSkillsetsSql = """
            SELECT official_version
            FROM chart_ratings
            WHERE chart_hash = $chart_hash
              AND mode = $mode
              AND key_count = $key_count
              AND calc_id = $calc_id
              AND calc_version = $calc_version
              AND failed = 0
            ORDER BY rating_key = $rating_key DESC, ABS(rate - $rate) ASC, rate ASC, rating_key;
            """;

        private const string DeleteScopedRatingKeySql = """
            DELETE FROM chart_ratings
            WHERE rating_key = $rating_key
              AND mode = $mode
              AND key_count = $key_count
              AND calc_id = $calc_id;
            """;

        private const string InsertRatingSql = """
            INSERT INTO chart_ratings (
                rating_key, chart_hash, rate, mode, key_count, calc_id, calc_version,
                file_length, write_ticks, model_fingerprint, official_version,
                overall_difficulty, tempo_bpm, timing_hash,
                rr, rr_status, sr, failed, updated_utc
            ) VALUES (
                $rating_key, $chart_hash, $rate, $mode, $key_count, $calc_id, $calc_version,
                $file_length, $write_ticks, $model_fingerprint, $official_version,
                $overall_difficulty, $tempo_bpm, $timing_hash,
                $rr, $rr_status, $sr, $failed, $updated_utc
            );
            """;

        public OpenRtDatabase Database { get; }
        public DatabaseWriteQueue? WriteQueue { get; }

        public RatingStore(OpenRtDatabase database, DatabaseWriteQueue? writeQueue = null)
        {
            ArgumentNullException.ThrowIfNull(database);
            Database = database;
            WriteQueue = writeQueue;
        }

        public Dictionary<string, ChartRatings> LoadValid(
            string modelFingerprint,
            string officialVersion,
            IReadOnlyList<double> rates)
        {
            ArgumentNullException.ThrowIfNull(modelFingerprint);
            ArgumentNullException.ThrowIfNull(officialVersion);
            ArgumentNullException.ThrowIfNull(rates);

            return LoadScopedCore(RatingScope.Typing, modelFingerprint, officialVersion, SortedCopy(rates));
        }

        /// <summary>Loads cached ratings scoped strictly to <paramref name="scope"/>.</summary>
        public Dictionary<string, ChartRatings> LoadValid(
            RatingScope scope,
            IReadOnlyList<double> rates,
            string modelFingerprint = "",
            string officialVersion = "")
        {
            ArgumentNullException.ThrowIfNull(rates);
            ArgumentNullException.ThrowIfNull(modelFingerprint);
            ArgumentNullException.ThrowIfNull(officialVersion);
            return LoadScopedCore(scope, modelFingerprint, officialVersion, SortedCopy(rates));
        }

        private Dictionary<string, ChartRatings> LoadScopedCore(
            RatingScope scope,
            string modelFingerprint,
            string officialVersion,
            double[] expectedRates)
        {
            var results = new Dictionary<string, ChartRatings>(StringComparer.Ordinal);

            bool isVsrg = scope.Mode != GameMode.Typing;
            using (var connection = Database.CreateConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = isVsrg ? SelectVsrgScopedRatingsSql : SelectScopedRatingsSql;
                command.Parameters.AddWithValue("$mode", (int)scope.Mode);
                command.Parameters.AddWithValue("$key_count", scope.KeyCount);
                command.Parameters.AddWithValue("$calc_id", scope.CalcId ?? "");
                command.Parameters.AddWithValue("$calc_version", scope.CalcVersion ?? "");
                command.Parameters.AddWithValue("$model_fingerprint", modelFingerprint);
                command.Parameters.AddWithValue("$official_version", officialVersion);

                using var reader = command.ExecuteReader();
                ReadGroupedRatings(
                    reader,
                    expectedRates,
                    keyOrdinal: 0,
                    rateOrdinal: 1,
                    lengthOrdinal: 2,
                    ticksOrdinal: 3,
                    rrOrdinal: 4,
                    statusOrdinal: 5,
                    srOrdinal: 6,
                    failedOrdinal: 7,
                    chartHashOrdinal: isVsrg ? 8 : -1,
                    skillsetsOrdinal: isVsrg ? 9 : -1,
                    odOrdinal: isVsrg ? 10 : 8,
                    bpmOrdinal: isVsrg ? 11 : 9,
                    timingHashOrdinal: isVsrg ? 12 : 10,
                    (key, rating) => results[key] = rating);
            }

            return results;
        }

        /// <summary>Loads cached ratings across all key counts for a given calculator identity and version.</summary>
        public List<ScopedChartRating> LoadValidForCalculator(
            GameMode mode,
            string calcId,
            string calcVersion,
            IReadOnlyList<double> rates,
            string modelFingerprint = "",
            string officialVersion = "")
        {
            ArgumentNullException.ThrowIfNull(calcId);
            ArgumentNullException.ThrowIfNull(calcVersion);
            ArgumentNullException.ThrowIfNull(rates);
            ArgumentNullException.ThrowIfNull(modelFingerprint);
            ArgumentNullException.ThrowIfNull(officialVersion);

            bool isVsrg = mode != GameMode.Typing;
            double[] expectedRates = SortedCopy(rates);
            var results = new List<ScopedChartRating>();
            using var connection = Database.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = isVsrg ? SelectVsrgCalculatorRatingsSql : SelectCalculatorRatingsSql;
            command.Parameters.AddWithValue("$mode", (int)mode);
            command.Parameters.AddWithValue("$calc_id", calcId);
            command.Parameters.AddWithValue("$calc_version", calcVersion);
            command.Parameters.AddWithValue("$model_fingerprint", modelFingerprint);
            command.Parameters.AddWithValue("$official_version", officialVersion);

            using var reader = command.ExecuteReader();
            int currentKeyCount = -1;
            string? currentKey = null;
            string currentChartHash = "";
            double? currentOd = null;
            double? currentBpm = null;
            string currentTimingHash = "";
            long currentLength = 0;
            long currentTicks = 0;
            bool currentFailed = false;
            bool currentInvalid = false;
            bool hasNonFailedRow = false;
            var currentAt = new List<RateRating>(expectedRates.Length);

            int odOrdinal = isVsrg ? 11 : 9;
            int bpmOrdinal = isVsrg ? 12 : 10;
            int timingHashOrdinal = isVsrg ? 13 : 11;

            void FlushGroup()
            {
                if (currentKey == null) return;
                var scope = new RatingScope(mode, currentKeyCount, calcId, calcVersion);
                if (currentFailed)
                {
                    results.Add(new ScopedChartRating(currentKey, scope, new ChartRatings
                    {
                        Length = currentLength,
                        WriteTicks = currentTicks,
                        ChartHash = currentChartHash,
                        OverallDifficulty = currentOd,
                        TempoBpm = currentBpm,
                        TimingHash = currentTimingHash,
                        Failed = true
                    }));
                }
                else if (!currentInvalid && SameRates(currentAt, expectedRates))
                {
                    results.Add(new ScopedChartRating(currentKey, scope, new ChartRatings
                    {
                        Length = currentLength,
                        WriteTicks = currentTicks,
                        ChartHash = currentChartHash,
                        OverallDifficulty = currentOd,
                        TempoBpm = currentBpm,
                        TimingHash = currentTimingHash,
                        Failed = false,
                        At = currentAt
                    }));
                }
            }

            while (reader.Read())
            {
                int keyCount = reader.GetInt32(0);
                string ratingKey = reader.GetString(1);
                if (keyCount != currentKeyCount || !string.Equals(ratingKey, currentKey, StringComparison.Ordinal))
                {
                    FlushGroup();
                    currentKeyCount = keyCount;
                    currentKey = ratingKey;
                    currentChartHash = "";
                    currentOd = null;
                    currentBpm = null;
                    currentTimingHash = "";
                    currentLength = reader.GetInt64(3);
                    currentTicks = reader.GetInt64(4);
                    currentFailed = false;
                    currentInvalid = false;
                    hasNonFailedRow = false;
                    currentAt = new List<RateRating>(expectedRates.Length);
                }

                if (isVsrg && string.IsNullOrEmpty(currentChartHash) && !reader.IsDBNull(9))
                {
                    string rowHash = reader.GetString(9);
                    if (!string.IsNullOrEmpty(rowHash))
                        currentChartHash = rowHash;
                }

                if (reader.GetInt64(8) != 0)
                {
                    if (!hasNonFailedRow)
                    {
                        if (currentOd == null && !reader.IsDBNull(odOrdinal))
                            currentOd = reader.GetDouble(odOrdinal);
                        if (currentBpm == null && !reader.IsDBNull(bpmOrdinal))
                            currentBpm = reader.GetDouble(bpmOrdinal);
                        if (string.IsNullOrEmpty(currentTimingHash) && !reader.IsDBNull(timingHashOrdinal))
                        {
                            string rowTiming = reader.GetString(timingHashOrdinal);
                            if (!string.IsNullOrEmpty(rowTiming))
                                currentTimingHash = rowTiming;
                        }
                    }
                    currentFailed = true;
                    currentLength = reader.GetInt64(3);
                    currentTicks = reader.GetInt64(4);
                    continue;
                }

                if (!MergeNonFailedRowInputs(
                        reader,
                        odOrdinal,
                        bpmOrdinal,
                        timingHashOrdinal,
                        ref hasNonFailedRow,
                        ref currentOd,
                        ref currentBpm,
                        ref currentTimingHash))
                {
                    currentInvalid = true;
                    continue;
                }

                int rrStatusRaw = reader.GetInt32(6);
                if (rrStatusRaw is not ((int)RatingStatus.Rated or (int)RatingStatus.Unrated or (int)RatingStatus.Failed))
                {
                    currentInvalid = true;
                    continue;
                }

                SkillsetRatings? skillsets = null;
                if (isVsrg && !reader.IsDBNull(10) && SkillsetRatings.TryParseCompact(reader.GetString(10), out var parsedSkillsets))
                    skillsets = parsedSkillsets;

                currentAt.Add(new RateRating
                {
                    Rate = reader.GetDouble(2),
                    Rr = reader.IsDBNull(5) ? null : reader.GetDouble(5),
                    RrStatus = (RatingStatus)rrStatusRaw,
                    Sr = reader.IsDBNull(7) ? null : reader.GetDouble(7),
                    Skillsets = skillsets
                });
            }

            FlushGroup();
            return results;
        }

        /// <summary>
        /// Looks up cached VSRG skillset ratings by <paramref name="chartHash"/> using <c>idx_chart_ratings_hash</c>,
        /// preferring an exact <paramref name="rate"/> match and falling back to the closest cached rate when absent. Of
        /// several charts with that identity the one with <paramref name="ratingHash"/> comes first.
        /// </summary>
        public SkillsetRatings? TryLoadSkillsetsByChartHash(
            string chartHash,
            GameMode mode,
            int keyCount,
            string calcId,
            string calcVersion,
            double rate,
            string ratingHash = "")
        {
            if (string.IsNullOrWhiteSpace(chartHash)
                || mode == GameMode.Typing
                || string.IsNullOrEmpty(calcId)
                || !double.IsFinite(rate)
                || rate <= 0.0)
            {
                return null;
            }

            using var connection = Database.CreateConnection();
            using (var exactCmd = connection.CreateCommand())
            {
                exactCmd.CommandText = SelectExactHashSkillsetsSql;
                exactCmd.Parameters.AddWithValue("$chart_hash", chartHash);
                exactCmd.Parameters.AddWithValue("$rating_key", RatingCache.KeyOf(chartHash, ratingHash));
                exactCmd.Parameters.AddWithValue("$rate", rate);
                exactCmd.Parameters.AddWithValue("$mode", (int)mode);
                exactCmd.Parameters.AddWithValue("$key_count", keyCount);
                exactCmd.Parameters.AddWithValue("$calc_id", calcId);
                exactCmd.Parameters.AddWithValue("$calc_version", calcVersion ?? "");

                object? rawExact = exactCmd.ExecuteScalar();
                if (rawExact is string exactJson && SkillsetRatings.TryParseCompact(exactJson, out var exactSkillsets))
                    return exactSkillsets;
            }

            using var fallbackCmd = connection.CreateCommand();
            fallbackCmd.CommandText = SelectClosestHashSkillsetsSql;
            fallbackCmd.Parameters.AddWithValue("$chart_hash", chartHash);
            fallbackCmd.Parameters.AddWithValue("$rating_key", RatingCache.KeyOf(chartHash, ratingHash));
            fallbackCmd.Parameters.AddWithValue("$rate", rate);
            fallbackCmd.Parameters.AddWithValue("$mode", (int)mode);
            fallbackCmd.Parameters.AddWithValue("$key_count", keyCount);
            fallbackCmd.Parameters.AddWithValue("$calc_id", calcId);
            fallbackCmd.Parameters.AddWithValue("$calc_version", calcVersion ?? "");

            using var reader = fallbackCmd.ExecuteReader();
            while (reader.Read())
            {
                if (!reader.IsDBNull(0) && SkillsetRatings.TryParseCompact(reader.GetString(0), out var closestSkillsets))
                    return closestSkillsets;
            }

            return null;
        }

        public void SaveChanges(
            IReadOnlyDictionary<string, ChartRatings> upserts,
            IReadOnlyCollection<string> removedKeys,
            string modelFingerprint,
            string officialVersion) =>
            SaveChanges(RatingScope.Typing, upserts, removedKeys, modelFingerprint, officialVersion);

        /// <summary>Saves rating upserts and removals strictly within <paramref name="scope"/>.</summary>
        public void SaveChanges(
            RatingScope scope,
            IReadOnlyDictionary<string, ChartRatings> upserts,
            IReadOnlyCollection<string> removedKeys,
            string modelFingerprint = "",
            string officialVersion = "")
        {
            ArgumentNullException.ThrowIfNull(upserts);
            ArgumentNullException.ThrowIfNull(removedKeys);
            ArgumentNullException.ThrowIfNull(modelFingerprint);
            ArgumentNullException.ThrowIfNull(officialVersion);

            if (!Database.IsWritable || (upserts.Count == 0 && removedKeys.Count == 0))
                return;

            string updatedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);

            void WriteWork(SqliteConnection connection, SqliteTransaction transaction)
            {
                using var deleteCmd = CreateDeleteScopedCommand(connection, transaction, out var deleteParams);
                deleteParams.Mode.Value = (int)scope.Mode;
                deleteParams.KeyCount.Value = scope.KeyCount;
                deleteParams.CalcId.Value = scope.CalcId ?? "";

                foreach (var key in removedKeys)
                {
                    deleteParams.RatingKey.Value = key;
                    deleteCmd.ExecuteNonQuery();
                }

                if (upserts.Count == 0)
                    return;

                using var insertCmd = CreateInsertCommand(connection, transaction, updatedUtc, out var p);
                bool isTyping = scope.Mode == GameMode.Typing && string.Equals(scope.CalcId, TypingCalcId, StringComparison.Ordinal);
                p.Mode.Value = (int)scope.Mode;
                p.KeyCount.Value = scope.KeyCount;
                p.CalcId.Value = scope.CalcId ?? "";
                p.CalcVersion.Value = scope.CalcVersion ?? "";
                p.ModelFingerprint.Value = modelFingerprint;

                foreach (var (ratingKey, ratings) in upserts)
                {
                    deleteParams.RatingKey.Value = ratingKey;
                    deleteCmd.ExecuteNonQuery();
                    if (ratings == null) continue;
                    InsertRatings(insertCmd, p, ratingKey, ratings, isTyping, officialVersion);
                }
            }

            ExecuteWrite(WriteWork);
        }

        /// <summary>Saves a mixed batch of scoped rating upserts and removals in one transaction.</summary>
        public void SaveScopedChanges(
            IReadOnlyList<ScopedChartRating> upserts,
            IReadOnlyList<(string RatingKey, RatingScope Scope)> removedKeys,
            string typingModelFingerprint = "",
            string typingOfficialVersion = "")
        {
            ArgumentNullException.ThrowIfNull(upserts);
            ArgumentNullException.ThrowIfNull(removedKeys);
            ArgumentNullException.ThrowIfNull(typingModelFingerprint);
            ArgumentNullException.ThrowIfNull(typingOfficialVersion);

            if (!Database.IsWritable || (upserts.Count == 0 && removedKeys.Count == 0))
                return;

            string updatedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);

            void WriteWork(SqliteConnection connection, SqliteTransaction transaction)
            {
                using var deleteCmd = CreateDeleteScopedCommand(connection, transaction, out var deleteParams);
                for (int i = 0; i < removedKeys.Count; i++)
                {
                    var (key, scope) = removedKeys[i];
                    deleteParams.RatingKey.Value = key;
                    deleteParams.Mode.Value = (int)scope.Mode;
                    deleteParams.KeyCount.Value = scope.KeyCount;
                    deleteParams.CalcId.Value = scope.CalcId ?? "";
                    deleteCmd.ExecuteNonQuery();
                }

                if (upserts.Count == 0)
                    return;

                using var insertCmd = CreateInsertCommand(connection, transaction, updatedUtc, out var p);
                for (int i = 0; i < upserts.Count; i++)
                {
                    var item = upserts[i];
                    deleteParams.RatingKey.Value = item.RatingKey;
                    deleteParams.Mode.Value = (int)item.Scope.Mode;
                    deleteParams.KeyCount.Value = item.Scope.KeyCount;
                    deleteParams.CalcId.Value = item.Scope.CalcId ?? "";
                    deleteCmd.ExecuteNonQuery();

                    if (item.Ratings == null) continue;
                    bool isTyping = item.Scope.Mode == GameMode.Typing && string.Equals(item.Scope.CalcId, TypingCalcId, StringComparison.Ordinal);
                    p.Mode.Value = (int)item.Scope.Mode;
                    p.KeyCount.Value = item.Scope.KeyCount;
                    p.CalcId.Value = item.Scope.CalcId ?? "";
                    p.CalcVersion.Value = item.Scope.CalcVersion ?? "";
                    p.ModelFingerprint.Value = isTyping ? typingModelFingerprint : "";
                    InsertRatings(insertCmd, p, item.RatingKey, item.Ratings, isTyping, isTyping ? typingOfficialVersion : "");
                }
            }

            ExecuteWrite(WriteWork);
        }

        private void ExecuteWrite(Action<SqliteConnection, SqliteTransaction> writeWork)
        {
            if (WriteQueue != null)
                WriteQueue.EnqueueAsync(writeWork).GetAwaiter().GetResult();
            else
                Database.ExecuteWriteTransaction(writeWork);
        }

        private static void ReadGroupedRatings(
            SqliteDataReader reader,
            double[] expectedRates,
            int keyOrdinal,
            int rateOrdinal,
            int lengthOrdinal,
            int ticksOrdinal,
            int rrOrdinal,
            int statusOrdinal,
            int srOrdinal,
            int failedOrdinal,
            int chartHashOrdinal,
            int skillsetsOrdinal,
            int odOrdinal,
            int bpmOrdinal,
            int timingHashOrdinal,
            Action<string, ChartRatings> onGroup)
        {
            string? currentKey = null;
            string currentChartHash = "";
            double? currentOd = null;
            double? currentBpm = null;
            string currentTimingHash = "";
            long currentLength = 0;
            long currentTicks = 0;
            bool currentFailed = false;
            bool currentInvalid = false;
            bool hasNonFailedRow = false;
            var currentAt = new List<RateRating>(expectedRates.Length);

            void FlushGroup()
            {
                if (currentKey == null) return;
                if (currentFailed)
                {
                    onGroup(currentKey, new ChartRatings
                    {
                        Length = currentLength,
                        WriteTicks = currentTicks,
                        ChartHash = currentChartHash,
                        OverallDifficulty = currentOd,
                        TempoBpm = currentBpm,
                        TimingHash = currentTimingHash,
                        Failed = true
                    });
                }
                else if (!currentInvalid && SameRates(currentAt, expectedRates))
                {
                    onGroup(currentKey, new ChartRatings
                    {
                        Length = currentLength,
                        WriteTicks = currentTicks,
                        ChartHash = currentChartHash,
                        OverallDifficulty = currentOd,
                        TempoBpm = currentBpm,
                        TimingHash = currentTimingHash,
                        Failed = false,
                        At = currentAt
                    });
                }
            }

            while (reader.Read())
            {
                string ratingKey = reader.GetString(keyOrdinal);
                if (!string.Equals(ratingKey, currentKey, StringComparison.Ordinal))
                {
                    FlushGroup();
                    currentKey = ratingKey;
                    currentChartHash = "";
                    currentOd = null;
                    currentBpm = null;
                    currentTimingHash = "";
                    currentLength = reader.GetInt64(lengthOrdinal);
                    currentTicks = reader.GetInt64(ticksOrdinal);
                    currentFailed = false;
                    currentInvalid = false;
                    hasNonFailedRow = false;
                    currentAt = new List<RateRating>(expectedRates.Length);
                }

                if (chartHashOrdinal >= 0 && string.IsNullOrEmpty(currentChartHash) && !reader.IsDBNull(chartHashOrdinal))
                {
                    string rowHash = reader.GetString(chartHashOrdinal);
                    if (!string.IsNullOrEmpty(rowHash))
                        currentChartHash = rowHash;
                }

                if (reader.GetInt64(failedOrdinal) != 0)
                {
                    if (!hasNonFailedRow)
                    {
                        if (odOrdinal >= 0 && currentOd == null && !reader.IsDBNull(odOrdinal))
                            currentOd = reader.GetDouble(odOrdinal);
                        if (bpmOrdinal >= 0 && currentBpm == null && !reader.IsDBNull(bpmOrdinal))
                            currentBpm = reader.GetDouble(bpmOrdinal);
                        if (timingHashOrdinal >= 0 && string.IsNullOrEmpty(currentTimingHash) && !reader.IsDBNull(timingHashOrdinal))
                        {
                            string rowTiming = reader.GetString(timingHashOrdinal);
                            if (!string.IsNullOrEmpty(rowTiming))
                                currentTimingHash = rowTiming;
                        }
                    }
                    currentFailed = true;
                    currentLength = reader.GetInt64(lengthOrdinal);
                    currentTicks = reader.GetInt64(ticksOrdinal);
                    continue;
                }

                if (!MergeNonFailedRowInputs(
                        reader,
                        odOrdinal,
                        bpmOrdinal,
                        timingHashOrdinal,
                        ref hasNonFailedRow,
                        ref currentOd,
                        ref currentBpm,
                        ref currentTimingHash))
                {
                    currentInvalid = true;
                    continue;
                }

                int rrStatusRaw = reader.GetInt32(statusOrdinal);
                if (rrStatusRaw is not ((int)RatingStatus.Rated or (int)RatingStatus.Unrated or (int)RatingStatus.Failed))
                {
                    currentInvalid = true;
                    continue;
                }

                SkillsetRatings? skillsets = null;
                if (skillsetsOrdinal >= 0 && !reader.IsDBNull(skillsetsOrdinal)
                    && SkillsetRatings.TryParseCompact(reader.GetString(skillsetsOrdinal), out var parsedSkillsets))
                {
                    skillsets = parsedSkillsets;
                }

                currentAt.Add(new RateRating
                {
                    Rate = reader.GetDouble(rateOrdinal),
                    Rr = reader.IsDBNull(rrOrdinal) ? null : reader.GetDouble(rrOrdinal),
                    RrStatus = (RatingStatus)rrStatusRaw,
                    Sr = reader.IsDBNull(srOrdinal) ? null : reader.GetDouble(srOrdinal),
                    Skillsets = skillsets
                });
            }

            FlushGroup();
        }

        private readonly record struct DeleteParameters(
            SqliteParameter RatingKey,
            SqliteParameter Mode,
            SqliteParameter KeyCount,
            SqliteParameter CalcId);

        private static SqliteCommand CreateDeleteScopedCommand(
            SqliteConnection connection,
            SqliteTransaction transaction,
            out DeleteParameters p)
        {
            var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = DeleteScopedRatingKeySql;
            p = new DeleteParameters(
                cmd.Parameters.Add("$rating_key", SqliteType.Text),
                cmd.Parameters.Add("$mode", SqliteType.Integer),
                cmd.Parameters.Add("$key_count", SqliteType.Integer),
                cmd.Parameters.Add("$calc_id", SqliteType.Text));
            return cmd;
        }

        private readonly record struct InsertParameters(
            SqliteParameter RatingKey,
            SqliteParameter ChartHash,
            SqliteParameter Rate,
            SqliteParameter Mode,
            SqliteParameter KeyCount,
            SqliteParameter CalcId,
            SqliteParameter CalcVersion,
            SqliteParameter FileLength,
            SqliteParameter WriteTicks,
            SqliteParameter ModelFingerprint,
            SqliteParameter OfficialVersion,
            SqliteParameter OverallDifficulty,
            SqliteParameter TempoBpm,
            SqliteParameter TimingHash,
            SqliteParameter Rr,
            SqliteParameter RrStatus,
            SqliteParameter Sr,
            SqliteParameter Failed);

        private static SqliteCommand CreateInsertCommand(
            SqliteConnection connection,
            SqliteTransaction transaction,
            string updatedUtc,
            out InsertParameters p)
        {
            var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = InsertRatingSql;
            cmd.Parameters.AddWithValue("$updated_utc", updatedUtc);

            p = new InsertParameters(
                cmd.Parameters.Add("$rating_key", SqliteType.Text),
                cmd.Parameters.Add("$chart_hash", SqliteType.Text),
                cmd.Parameters.Add("$rate", SqliteType.Real),
                cmd.Parameters.Add("$mode", SqliteType.Integer),
                cmd.Parameters.Add("$key_count", SqliteType.Integer),
                cmd.Parameters.Add("$calc_id", SqliteType.Text),
                cmd.Parameters.Add("$calc_version", SqliteType.Text),
                cmd.Parameters.Add("$file_length", SqliteType.Integer),
                cmd.Parameters.Add("$write_ticks", SqliteType.Integer),
                cmd.Parameters.Add("$model_fingerprint", SqliteType.Text),
                cmd.Parameters.Add("$official_version", SqliteType.Text),
                cmd.Parameters.Add("$overall_difficulty", SqliteType.Real),
                cmd.Parameters.Add("$tempo_bpm", SqliteType.Real),
                cmd.Parameters.Add("$timing_hash", SqliteType.Text),
                cmd.Parameters.Add("$rr", SqliteType.Real),
                cmd.Parameters.Add("$rr_status", SqliteType.Integer),
                cmd.Parameters.Add("$sr", SqliteType.Real),
                cmd.Parameters.Add("$failed", SqliteType.Integer));
            return cmd;
        }

        private static void InsertRatings(
            SqliteCommand insertCmd,
            InsertParameters p,
            string ratingKey,
            ChartRatings ratings,
            bool isTyping,
            string fallbackOfficialVersion)
        {
            p.RatingKey.Value = ratingKey;
            p.ChartHash.Value = isTyping ? "" : (ratings.ChartHash ?? "");
            p.FileLength.Value = ratings.Length;
            p.WriteTicks.Value = ratings.WriteTicks;
            p.OverallDifficulty.Value = ratings.OverallDifficulty is double od && double.IsFinite(od) ? od : DBNull.Value;
            p.TempoBpm.Value = ratings.TempoBpm is double bpm && double.IsFinite(bpm) ? bpm : DBNull.Value;
            p.TimingHash.Value = ratings.TimingHash ?? "";

            if (ratings.Failed)
            {
                p.OfficialVersion.Value = fallbackOfficialVersion;
                p.Rate.Value = FailedSentinelRate;
                p.Rr.Value = DBNull.Value;
                p.RrStatus.Value = (int)RatingStatus.Failed;
                p.Sr.Value = DBNull.Value;
                p.Failed.Value = 1;
                insertCmd.ExecuteNonQuery();
                return;
            }

            if (ratings.At == null) return;
            for (int i = 0; i < ratings.At.Count; i++)
            {
                var entry = ratings.At[i];
                if (entry == null) continue;
                p.OfficialVersion.Value = isTyping
                    ? fallbackOfficialVersion
                    : (entry.Skillsets is { } skillsets ? skillsets.SerializeCompact() : fallbackOfficialVersion);
                p.Rate.Value = entry.Rate;
                p.Rr.Value = (object?)entry.Rr ?? DBNull.Value;
                p.RrStatus.Value = (int)entry.RrStatus;
                p.Sr.Value = (object?)entry.Sr ?? DBNull.Value;
                p.Failed.Value = 0;
                insertCmd.ExecuteNonQuery();
            }
        }

        private static bool MergeNonFailedRowInputs(
            SqliteDataReader reader,
            int odOrdinal,
            int bpmOrdinal,
            int timingHashOrdinal,
            ref bool hasNonFailedRow,
            ref double? currentOd,
            ref double? currentBpm,
            ref string currentTimingHash)
        {
            double? rowOd = odOrdinal >= 0 && !reader.IsDBNull(odOrdinal) ? reader.GetDouble(odOrdinal) : null;
            double? rowBpm = bpmOrdinal >= 0 && !reader.IsDBNull(bpmOrdinal) ? reader.GetDouble(bpmOrdinal) : null;
            string rowTiming = timingHashOrdinal >= 0 && !reader.IsDBNull(timingHashOrdinal)
                ? reader.GetString(timingHashOrdinal)
                : "";

            if ((rowOd is double od && !double.IsFinite(od)) || (rowBpm is double bpm && !double.IsFinite(bpm)))
                return false;

            bool hasAnyInput = rowOd.HasValue || rowBpm.HasValue || rowTiming.Length > 0;
            bool hasAllInputs = rowOd.HasValue && rowBpm.HasValue && rowTiming.Length > 0;
            if (hasAnyInput && !hasAllInputs)
                return false;

            if (!hasNonFailedRow)
            {
                hasNonFailedRow = true;
                currentOd = rowOd;
                currentBpm = rowBpm;
                currentTimingHash = rowTiming;
                return true;
            }

            return SameNullableDouble(currentOd, rowOd)
                && SameNullableDouble(currentBpm, rowBpm)
                && string.Equals(currentTimingHash, rowTiming, StringComparison.Ordinal);
        }

        private static bool SameNullableDouble(double? left, double? right)
        {
            if (left is null && right is null) return true;
            if (left is not double l || right is not double r) return false;
            return l == r;
        }

        private static double[] SortedCopy(IReadOnlyList<double> rates)
        {
            var copy = new double[rates.Count];
            for (int i = 0; i < rates.Count; i++)
                copy[i] = rates[i];
            Array.Sort(copy);
            return copy;
        }

        private static bool SameRates(List<RateRating> orderedAt, double[] expectedSorted)
        {
            if (orderedAt.Count != expectedSorted.Length) return false;
            for (int i = 0; i < orderedAt.Count; i++)
            {
                if (Math.Abs(orderedAt[i].Rate - expectedSorted[i]) > ChartRatings.RateTolerance) return false;
            }
            return true;
        }
    }
}
