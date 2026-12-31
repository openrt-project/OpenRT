using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Threading;
using Microsoft.Data.Sqlite;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Rating;
using OpenRT.Rating.Official;

namespace OpenRT.Storage
{
    /// <summary>Partitions cached ratings in <c>chart_ratings</c> by gameplay mode, key count, and calculator identity.</summary>
    public readonly record struct RatingScope(GameMode Mode, int KeyCount, string CalcId, string CalcVersion)
    {
        /// <summary>Default partition for RhythmTyper charts rated by Rhythm Rating.</summary>
        public static RatingScope Typing => new(GameMode.Typing, FormatKeys.KeyCount, RatingCatalog.TypingCalcId, RhythmRating.Version);

        /// <summary>Creates a per-layout scope for <paramref name="keymode"/>.</summary>
        public static RatingScope For(KeymodeKey keymode, string? calcVersion = null, IRatingCalculator? engineOverride = null)
        {
            CalcInfo info = RatingCatalog.ForKeymode(keymode, engineOverride: engineOverride, versionOverride: calcVersion);
            return new RatingScope(keymode.Mode, keymode.KeyCount, info.Id, info.Version);
        }

        /// <summary>Maps this scope to its canonical <see cref="CalcInfo"/> metadata.</summary>
        public CalcInfo ToCalcInfo(string modelSha256 = "")
        {
            if (Mode == GameMode.Typing)
            {
                if (string.Equals(CalcId, RatingCatalog.TypingStarsCalcId, StringComparison.Ordinal))
                    return RatingCatalog.ForOfficialStars(modelSha256, CalcVersion);
                return RatingCatalog.ForTyping(modelSha256, CalcVersion);
            }

            string scale = KeyCount > 0
                ? string.Create(CultureInfo.InvariantCulture, $"mania-{KeyCount}k")
                : "mania-unknown";
            string rawId = CalcId ?? "";

            if (string.Equals(rawId, MultiKeyRatingCalculator.DefaultCalcId, StringComparison.Ordinal))
            {
                return new CalcInfo(
                    scale,
                    CalcVersion ?? MultiKeyRatingCalculator.DefaultCalcVersion,
                    0,
                    RatingCatalog.ManiaMultiKeyEngine,
                    scale,
                    RatingCatalog.DefaultDecimals,
                    RatingCatalog.ManiaNonScratchSlots,
                    modelSha256 ?? "");
            }

            if (string.Equals(rawId, VsrgBaselineRatingCalculator.DefaultCalcId, StringComparison.Ordinal))
            {
                return new CalcInfo(
                    $"{scale}-baseline",
                    CalcVersion ?? VsrgBaselineRatingCalculator.DefaultCalcVersion,
                    0,
                    RatingCatalog.ManiaBaselineEngine,
                    scale,
                    RatingCatalog.DefaultDecimals,
                    Array.Empty<RatingSlot>(),
                    modelSha256 ?? "");
            }

            if (rawId.StartsWith("mania-", StringComparison.Ordinal))
            {
                bool isBaseline = rawId.EndsWith("-baseline", StringComparison.Ordinal);
                bool hasScratch = !isBaseline && HasScratchSuffix(rawId);
                return new CalcInfo(
                    rawId,
                    CalcVersion ?? MultiKeyRatingCalculator.DefaultCalcVersion,
                    0,
                    isBaseline ? RatingCatalog.ManiaBaselineEngine : RatingCatalog.ManiaMultiKeyEngine,
                    scale,
                    RatingCatalog.DefaultDecimals,
                    isBaseline ? Array.Empty<RatingSlot>() : (hasScratch ? RatingCatalog.ManiaScratchSlots : RatingCatalog.ManiaNonScratchSlots),
                    modelSha256 ?? "");
            }

            return new CalcInfo(
                rawId.Length > 0 ? rawId : scale,
                CalcVersion ?? "",
                0,
                rawId.Length > 0 ? rawId : RatingCatalog.ManiaMultiKeyEngine,
                scale,
                RatingCatalog.DefaultDecimals,
                Array.Empty<RatingSlot>(),
                modelSha256 ?? "");
        }

        private static bool HasScratchSuffix(string calcId)
        {
            int k = calcId.IndexOf('k', 6);
            if (k < 0 || k == calcId.Length - 1)
                return false;
            for (int i = k + 1; i < calcId.Length; i++)
            {
                if (!char.IsAsciiDigit(calcId[i]))
                    return false;
            }
            return true;
        }
    }

    /// <summary>One immutable calculator row registered in <c>rating_calculators</c>.</summary>
    public readonly record struct RegisteredCalculator(long CalcKey, CalcInfo Info);

    /// <summary>One packed row stored in <c>chart_ratings</c>.</summary>
    public readonly record struct PackedChartRatingRow(
        RatingKey Key,
        byte[] MainBlob,
        byte[]? SkillBlob,
        long FileLength,
        long WriteTicks);

    /// <summary>One decoded rating entry together with the calculator metadata it belongs to.</summary>
    public sealed record ScopedChartRating(RatingKey RatingKey, CalcInfo Calculator, ChartRatings Ratings);

    /// <summary>
    /// Reads and updates immutable calculator registrations (<c>rating_calculators</c>) and packed binary
    /// chart ratings (<c>chart_ratings</c>) in SQLite, keyed by <c>(calc_key, rating_key)</c>.
    /// </summary>
    public sealed class RatingStore
    {
        public const string TypingCalcId = RatingCatalog.TypingCalcId;

        private const string FindCalculatorSql = """
            SELECT calc_key
            FROM rating_calculators
            WHERE calc_id = $calc_id
              AND calc_version = $calc_version
              AND engine = $engine
              AND scale = $scale
              AND decimals = $decimals
              AND slots = $slots
              AND model_sha256 = $model_sha256
              AND revision >= $revision
            ORDER BY revision DESC, calc_key DESC
            LIMIT 1;
            """;

        private const string MaxCalculatorRevisionSql = """
            SELECT COALESCE(MAX(revision), -1)
            FROM rating_calculators
            WHERE calc_id = $calc_id
              AND calc_version = $calc_version;
            """;

        private const string InsertCalculatorSql = """
            INSERT INTO rating_calculators (
                calc_id, calc_version, revision, engine, scale, decimals, slots, model_sha256
            ) VALUES (
                $calc_id, $calc_version, $revision, $engine, $scale, $decimals, $slots, $model_sha256
            );
            SELECT last_insert_rowid();
            """;

        private const string SelectCalculatorByKeySql = """
            SELECT calc_id, calc_version, revision, engine, scale, decimals, slots, model_sha256
            FROM rating_calculators
            WHERE calc_key = $calc_key
            LIMIT 1;
            """;

        private const string SelectCalculatorsSql = """
            SELECT calc_key, calc_id, calc_version, revision, engine, scale, decimals, slots, model_sha256
            FROM rating_calculators
            WHERE ($engine = '' OR engine = $engine)
              AND ($calc_version = '' OR calc_version = $calc_version)
            ORDER BY revision DESC, calc_key DESC;
            """;

        private const string SelectPackedByCalcKeySql = """
            SELECT rating_key, main_blob, skill_blob, file_length, write_ticks
            FROM chart_ratings
            WHERE calc_key = $calc_key;
            """;

        private const string SelectPrefixBoundedSql = """
            SELECT rating_key, main_blob, skill_blob, file_length, write_ticks
            FROM chart_ratings
            WHERE calc_key = $calc_key
              AND rating_key >= $low
              AND rating_key < $high;
            """;

        private const string SelectPrefixUnboundedSql = """
            SELECT rating_key, main_blob, skill_blob, file_length, write_ticks
            FROM chart_ratings
            WHERE calc_key = $calc_key
              AND rating_key >= $low;
            """;

        private const string DeleteRowSql = """
            DELETE FROM chart_ratings
            WHERE calc_key = $calc_key
              AND rating_key = $rating_key;
            """;

        private const string UpsertRowSql = """
            INSERT INTO chart_ratings (
                calc_key, rating_key, main_blob, skill_blob, file_length, write_ticks
            ) VALUES (
                $calc_key, $rating_key, $main_blob, $skill_blob, $file_length, $write_ticks
            )
            ON CONFLICT(calc_key, rating_key) DO UPDATE SET
                main_blob = excluded.main_blob,
                skill_blob = excluded.skill_blob,
                file_length = excluded.file_length,
                write_ticks = excluded.write_ticks;
            """;

        public OpenRtDatabase Database { get; }
        public DatabaseWriteQueue? WriteQueue { get; }

        public RatingStore(OpenRtDatabase database, DatabaseWriteQueue? writeQueue = null)
        {
            ArgumentNullException.ThrowIfNull(database);
            Database = database;
            WriteQueue = writeQueue;
        }

        /// <summary>
        /// Ensures an immutable row exists in <c>rating_calculators</c> for <paramref name="info"/> and returns its
        /// <c>calc_key</c>. Rows are never mutated or deleted; if a distinct configuration appears under an existing
        /// <c>(calc_id, calc_version)</c>, a new <c>revision</c> is allocated.
        /// </summary>
        public long EnsureCalculator(CalcInfo info)
        {
            ArgumentNullException.ThrowIfNull(info);
            if (!Database.IsWritable)
            {
                if (TryGetCalculatorKey(info, out long existing))
                    return existing;
                throw new InvalidOperationException("ERR_DB_READ_ONLY: database is read-only; cannot register calculator.");
            }

            long calcKey = 0;
            ExecuteWrite((conn, tx) => calcKey = EnsureCalculator(conn, tx, info));
            return calcKey;
        }

        internal static long EnsureCalculator(SqliteConnection connection, SqliteTransaction transaction, CalcInfo info)
        {
            ArgumentNullException.ThrowIfNull(info);
            string slotsJson = RatingCatalog.SerializeSlotsJson(info.Slots);
            if (TryGetCalculatorKey(connection, transaction, info, slotsJson, out long existing))
                return existing;

            int nextRevision;
            using (var maxCmd = connection.CreateCommand())
            {
                maxCmd.Transaction = transaction;
                maxCmd.CommandText = MaxCalculatorRevisionSql;
                maxCmd.Parameters.AddWithValue("$calc_id", info.Id);
                maxCmd.Parameters.AddWithValue("$calc_version", info.Version);
                long maxRev = Convert.ToInt64(maxCmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                nextRevision = Math.Max(info.Revision, (int)maxRev + 1);
            }

            using var insertCmd = connection.CreateCommand();
            insertCmd.Transaction = transaction;
            insertCmd.CommandText = InsertCalculatorSql;
            insertCmd.Parameters.AddWithValue("$calc_id", info.Id);
            insertCmd.Parameters.AddWithValue("$calc_version", info.Version);
            insertCmd.Parameters.AddWithValue("$revision", nextRevision);
            insertCmd.Parameters.AddWithValue("$engine", info.Engine);
            insertCmd.Parameters.AddWithValue("$scale", info.Scale);
            insertCmd.Parameters.AddWithValue("$decimals", info.Decimals);
            insertCmd.Parameters.AddWithValue("$slots", slotsJson);
            insertCmd.Parameters.AddWithValue("$model_sha256", info.ModelSha256 ?? "");
            return Convert.ToInt64(insertCmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        /// <summary>Finds the <c>calc_key</c> for <paramref name="info"/> without writing to the database.</summary>
        public bool TryGetCalculatorKey(CalcInfo info, out long calcKey)
        {
            ArgumentNullException.ThrowIfNull(info);
            using var connection = Database.CreateConnection();
            return TryGetCalculatorKey(connection, null, info, RatingCatalog.SerializeSlotsJson(info.Slots), out calcKey);
        }

        internal static bool TryGetCalculatorKey(
            SqliteConnection connection,
            SqliteTransaction? transaction,
            CalcInfo info,
            string slotsJson,
            out long calcKey)
        {
            calcKey = 0;
            using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = FindCalculatorSql;
            cmd.Parameters.AddWithValue("$calc_id", info.Id);
            cmd.Parameters.AddWithValue("$calc_version", info.Version);
            cmd.Parameters.AddWithValue("$revision", info.Revision);
            cmd.Parameters.AddWithValue("$engine", info.Engine);
            cmd.Parameters.AddWithValue("$scale", info.Scale);
            cmd.Parameters.AddWithValue("$decimals", info.Decimals);
            cmd.Parameters.AddWithValue("$slots", slotsJson);
            cmd.Parameters.AddWithValue("$model_sha256", info.ModelSha256 ?? "");
            object? raw = cmd.ExecuteScalar();
            if (raw is null or DBNull)
                return false;
            calcKey = Convert.ToInt64(raw, CultureInfo.InvariantCulture);
            return true;
        }

        /// <summary>Reads immutable calculator metadata by <paramref name="calcKey"/>, or null when absent.</summary>
        public CalcInfo? GetCalculator(long calcKey)
        {
            using var connection = Database.CreateConnection();
            return GetCalculator(connection, calcKey);
        }

        internal static CalcInfo? GetCalculator(SqliteConnection connection, long calcKey)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = SelectCalculatorByKeySql;
            cmd.Parameters.AddWithValue("$calc_key", calcKey);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read())
                return null;
            return ReadCalcInfo(reader, offset: 0);
        }

        /// <summary>Lists registered calculators, optionally filtered by <paramref name="engine"/> and <paramref name="calcVersion"/>.</summary>
        public List<RegisteredCalculator> ListCalculators(string? engine = null, string? calcVersion = null)
        {
            var list = new List<RegisteredCalculator>();
            using var connection = Database.CreateConnection();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = SelectCalculatorsSql;
            cmd.Parameters.AddWithValue("$engine", engine ?? "");
            cmd.Parameters.AddWithValue("$calc_version", calcVersion ?? "");
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                long calcKey = reader.GetInt64(0);
                CalcInfo? info = ReadCalcInfo(reader, offset: 1);
                if (info != null)
                    list.Add(new RegisteredCalculator(calcKey, info));
            }
            return list;
        }

        /// <summary>Loads raw packed rows for <paramref name="calcKey"/>.</summary>
        public List<PackedChartRatingRow> LoadPacked(long calcKey)
        {
            using var connection = Database.CreateConnection();
            return LoadPacked(connection, calcKey);
        }

        private static List<PackedChartRatingRow> LoadPacked(SqliteConnection connection, long calcKey, CancellationToken cancel = default)
        {
            var rows = new List<PackedChartRatingRow>();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = SelectPackedByCalcKeySql;
            cmd.Parameters.AddWithValue("$calc_key", calcKey);
            using var reader = cmd.ExecuteReader();
            while (!cancel.IsCancellationRequested && reader.Read())
            {
                if (TryReadPackedRow(reader, out var row))
                    rows.Add(row);
            }
            return rows;
        }

        /// <summary>Loads valid RhythmTyper ratings combining <c>rhythm-typer</c> (RR) and <c>rhythm-typer-stars</c> (official stars).</summary>
        public Dictionary<RatingKey, ChartRatings> LoadValid(
            string modelFingerprint,
            string officialVersion,
            IReadOnlyList<double> rates,
            CancellationToken cancel = default) =>
            LoadTypingCore(modelFingerprint, officialVersion, rates, requireAllRates: true, cancel);

        /// <summary>
        /// Loads RhythmTyper ratings that contain any non-empty subset of <paramref name="rates"/> (or a failed
        /// sentinel), so staged background passes resume from saved speeds such as 1.00x without discarding them.
        /// </summary>
        public Dictionary<RatingKey, ChartRatings> LoadPartial(
            string modelFingerprint,
            string officialVersion,
            IReadOnlyList<double> rates,
            CancellationToken cancel = default) =>
            LoadTypingCore(modelFingerprint, officialVersion, rates, requireAllRates: false, cancel);

        private Dictionary<RatingKey, ChartRatings> LoadTypingCore(
            string modelFingerprint,
            string officialVersion,
            IReadOnlyList<double> rates,
            bool requireAllRates,
            CancellationToken cancel)
        {
            ArgumentNullException.ThrowIfNull(modelFingerprint);
            ArgumentNullException.ThrowIfNull(officialVersion);
            ArgumentNullException.ThrowIfNull(rates);

            var results = new Dictionary<RatingKey, ChartRatings>();
            if (cancel.IsCancellationRequested || !TryBuildSpeedMask(rates, out uint expectedMask))
                return results;

            CalcInfo rrCalc = RatingCatalog.ForTyping(modelFingerprint);
            CalcInfo srCalc = RatingCatalog.ForOfficialStars(officialVersion);

            using var connection = Database.CreateConnection();
            if (cancel.IsCancellationRequested || !TryGetCalculatorKey(connection, null, rrCalc, RatingCatalog.SerializeSlotsJson(rrCalc.Slots), out long rrCalcKey))
                return results;

            var rrRows = LoadPacked(connection, rrCalcKey, cancel);
            if (rrRows.Count == 0 || cancel.IsCancellationRequested)
                return results;

            Dictionary<RatingKey, PackedChartRatingRow>? srMap = null;
            if (TryGetCalculatorKey(connection, null, srCalc, RatingCatalog.SerializeSlotsJson(srCalc.Slots), out long srCalcKey))
            {
                var srRows = LoadPacked(connection, srCalcKey, cancel);
                if (cancel.IsCancellationRequested)
                    return results;
                srMap = new Dictionary<RatingKey, PackedChartRatingRow>(srRows.Count);
                for (int i = 0; i < srRows.Count; i++)
                    srMap[srRows[i].Key] = srRows[i];
            }

            for (int i = 0; i < rrRows.Count; i++)
            {
                if (cancel.IsCancellationRequested)
                    return results;
                PackedChartRatingRow rrRow = rrRows[i];
                PackedChartRatingRow? srRow = srMap != null && srMap.TryGetValue(rrRow.Key, out var foundSr) ? foundSr : null;
                ChartRatings? decoded = DecodeTypingPair(rrRow, srRow, expectedMask, requireAllRates);
                if (decoded != null)
                    results[rrRow.Key] = decoded;
            }
            return results;
        }

        /// <summary>Loads valid ratings for a single calculator registration.</summary>
        public Dictionary<RatingKey, ChartRatings> LoadValid(CalcInfo calc, IReadOnlyList<double> rates)
        {
            ArgumentNullException.ThrowIfNull(calc);
            ArgumentNullException.ThrowIfNull(rates);

            var results = new Dictionary<RatingKey, ChartRatings>();
            if (!TryBuildSpeedMask(rates, out uint expectedMask))
                return results;

            using var connection = Database.CreateConnection();
            if (!TryGetCalculatorKey(connection, null, calc, RatingCatalog.SerializeSlotsJson(calc.Slots), out long calcKey))
                return results;

            bool isTyping = string.Equals(calc.Id, RatingCatalog.TypingCalcId, StringComparison.Ordinal)
                || string.Equals(calc.Id, RatingCatalog.TypingStarsCalcId, StringComparison.Ordinal);
            var rows = LoadPacked(connection, calcKey);
            for (int i = 0; i < rows.Count; i++)
            {
                ChartRatings? decoded = DecodeSingleCalculator(calc, rows[i], expectedMask, mirrorSrFromRr: !isTyping, requireAllRates: true);
                if (decoded != null)
                    results[rows[i].Key] = decoded;
            }
            return results;
        }

        /// <summary>Loads cached ratings scoped strictly to <paramref name="scope"/>.</summary>
        public Dictionary<RatingKey, ChartRatings> LoadValid(
            RatingScope scope,
            IReadOnlyList<double> rates,
            string modelFingerprint = "",
            string officialVersion = "")
        {
            ArgumentNullException.ThrowIfNull(rates);
            ArgumentNullException.ThrowIfNull(modelFingerprint);
            ArgumentNullException.ThrowIfNull(officialVersion);

            if (scope.Mode == GameMode.Typing && string.Equals(scope.CalcId, RatingCatalog.TypingCalcId, StringComparison.Ordinal)
                && string.Equals(scope.CalcVersion, RhythmRating.Version, StringComparison.Ordinal))
            {
                return LoadValid(modelFingerprint, officialVersion, rates);
            }

            return LoadValid(scope.ToCalcInfo(modelFingerprint), rates);
        }

        /// <summary>
        /// Loads valid ratings across registered calculators matching <paramref name="engine"/> and <paramref name="calcVersion"/>,
        /// ordered newest revision first and skipping older revisions for any <c>calc_id</c> already matched.
        /// </summary>
        public List<ScopedChartRating> LoadValidForEngine(
            string engine,
            string calcVersion,
            IReadOnlyList<double> rates,
            Func<CalcInfo, bool>? calculatorFilter = null,
            CancellationToken cancel = default) =>
            LoadForEngineCore(engine, calcVersion, rates, calculatorFilter, requireAllRates: true, cancel);

        /// <summary>
        /// Like <see cref="LoadValidForEngine"/>, also returning rows that hold a non-empty subset of <paramref name="rates"/>.
        /// </summary>
        public List<ScopedChartRating> LoadPartialForEngine(
            string engine,
            string calcVersion,
            IReadOnlyList<double> rates,
            Func<CalcInfo, bool>? calculatorFilter = null,
            CancellationToken cancel = default) =>
            LoadForEngineCore(engine, calcVersion, rates, calculatorFilter, requireAllRates: false, cancel);

        private List<ScopedChartRating> LoadForEngineCore(
            string engine,
            string calcVersion,
            IReadOnlyList<double> rates,
            Func<CalcInfo, bool>? calculatorFilter,
            bool requireAllRates,
            CancellationToken cancel)
        {
            ArgumentNullException.ThrowIfNull(engine);
            ArgumentNullException.ThrowIfNull(calcVersion);
            ArgumentNullException.ThrowIfNull(rates);

            var results = new List<ScopedChartRating>();
            if (cancel.IsCancellationRequested || !TryBuildSpeedMask(rates, out uint expectedMask))
                return results;

            using var connection = Database.CreateConnection();
            var calcs = new List<RegisteredCalculator>();
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = SelectCalculatorsSql;
                cmd.Parameters.AddWithValue("$engine", engine);
                cmd.Parameters.AddWithValue("$calc_version", calcVersion);
                using var reader = cmd.ExecuteReader();
                while (!cancel.IsCancellationRequested && reader.Read())
                {
                    CalcInfo? info = ReadCalcInfo(reader, offset: 1);
                    if (info != null)
                        calcs.Add(new RegisteredCalculator(reader.GetInt64(0), info));
                }
            }

            var seenCalcIds = new HashSet<string>(StringComparer.Ordinal);
            for (int c = 0; c < calcs.Count; c++)
            {
                if (cancel.IsCancellationRequested)
                    return results;
                var reg = calcs[c];
                if (calculatorFilter != null && !calculatorFilter(reg.Info))
                    continue;
                if (!seenCalcIds.Add(reg.Info.Id))
                    continue;

                bool isTyping = string.Equals(reg.Info.Id, RatingCatalog.TypingCalcId, StringComparison.Ordinal)
                    || string.Equals(reg.Info.Id, RatingCatalog.TypingStarsCalcId, StringComparison.Ordinal);
                var rows = LoadPacked(connection, reg.CalcKey, cancel);
                for (int i = 0; i < rows.Count; i++)
                {
                    if (cancel.IsCancellationRequested)
                        return results;
                    ChartRatings? decoded = DecodeSingleCalculator(reg.Info, rows[i], expectedMask, mirrorSrFromRr: !isTyping, requireAllRates);
                    if (decoded != null)
                        results.Add(new ScopedChartRating(rows[i].Key, reg.Info, decoded));
                }
            }

            return results;
        }

        /// <summary>
        /// Looks up cached Mania skillset ratings by <paramref name="chartHash"/> using a primary-key prefix range scan
        /// on <c>(calc_key, rating_key)</c>, preferring an exact <paramref name="ratingHash"/>, calculator ID, and
        /// <paramref name="rate"/> match and falling back across interchangeable calculators sharing the same scale
        /// and engine.
        /// </summary>
        public SkillsetRatings? TryLoadSkillsetsByChartHash(
            string chartHash,
            KeymodeKey keymode,
            double rate,
            string ratingHash = "",
            string? calcVersion = null,
            IRatingCalculator? engineOverride = null)
        {
            if (keymode.Mode != GameMode.Vsrg)
                return null;

            CalcInfo calc = RatingCatalog.ForKeymode(keymode, engineOverride: engineOverride, versionOverride: calcVersion);
            return TryLoadSkillsetsByChartHashCore(
                chartHash,
                calc.Id,
                calc.Scale,
                calc.Version,
                calc.Engine,
                calc.ModelSha256,
                rate,
                ratingHash);
        }

        /// <summary>
        /// Compatibility overload resolving calculator ID from <paramref name="mode"/>, <paramref name="keyCount"/>,
        /// and <paramref name="calcId"/>.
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
            if (mode == GameMode.Typing || string.IsNullOrEmpty(calcId))
                return null;

            CalcInfo calc = new RatingScope(mode, keyCount, calcId, calcVersion ?? "").ToCalcInfo();
            return TryLoadSkillsetsByChartHashCore(
                chartHash,
                calc.Id,
                calc.Scale,
                calc.Version,
                calc.Engine,
                calc.ModelSha256,
                rate,
                ratingHash);
        }

        private SkillsetRatings? TryLoadSkillsetsByChartHashCore(
            string chartHash,
            string calcId,
            string scale,
            string calcVersion,
            string engine,
            string modelSha256,
            double rate,
            string ratingHash)
        {
            if (string.IsNullOrWhiteSpace(chartHash)
                || string.IsNullOrEmpty(calcId)
                || !double.IsFinite(rate)
                || rate <= 0.0
                || !RatingKey.TryChartHashPrefixRange(chartHash, out byte[] low, out byte[]? high))
            {
                return null;
            }

            using var connection = Database.CreateConnection();
            var matchingCalcs = new List<(long CalcKey, bool ExactCalcMatch, string[] SlotKeys)>();
            var seenCalcIds = new HashSet<string>(StringComparer.Ordinal);
            using (var calcCmd = connection.CreateCommand())
            {
                calcCmd.CommandText = """
                    SELECT calc_key, calc_id, slots
                    FROM rating_calculators
                    WHERE (calc_id = $calc_id OR ($scale != '' AND scale = $scale))
                      AND calc_version = $calc_version
                      AND engine = $engine
                      AND model_sha256 = $model_sha256
                    ORDER BY (calc_id = $calc_id) DESC, revision DESC, calc_key DESC;
                    """;
                calcCmd.Parameters.AddWithValue("$calc_id", calcId);
                calcCmd.Parameters.AddWithValue("$scale", scale ?? "");
                calcCmd.Parameters.AddWithValue("$calc_version", calcVersion ?? "");
                calcCmd.Parameters.AddWithValue("$engine", engine ?? "");
                calcCmd.Parameters.AddWithValue("$model_sha256", modelSha256 ?? "");
                using var calcReader = calcCmd.ExecuteReader();
                while (calcReader.Read())
                {
                    string rowCalcId = calcReader.GetString(1);
                    if (!seenCalcIds.Add(rowCalcId))
                        continue;
                    if (RatingCatalog.TryParseSlotsJson(calcReader.GetString(2), out string[] slots) && slots.Length > 0)
                    {
                        bool exactCalc = string.Equals(rowCalcId, calcId, StringComparison.Ordinal);
                        matchingCalcs.Add((calcReader.GetInt64(0), exactCalc, slots));
                    }
                }
            }

            if (matchingCalcs.Count == 0)
                return null;

            bool hasExactRate = RatingBlobCodec.TryGetSpeedIndex(rate, out int exactSpeedIdx);
            SkillsetRatings? best = null;
            int bestTier = -1;
            double bestDistance = double.PositiveInfinity;
            double bestRate = double.PositiveInfinity;

            Span<double> slotValuesBuffer = stackalloc double[RatingBlobCodec.MaxSlotCount];
            for (int c = 0; c < matchingCalcs.Count; c++)
            {
                var (calcKey, exactCalcMatch, slotKeys) = matchingCalcs[c];
                using var cmd = connection.CreateCommand();
                cmd.CommandText = high != null ? SelectPrefixBoundedSql : SelectPrefixUnboundedSql;
                cmd.Parameters.AddWithValue("$calc_key", calcKey);
                cmd.Parameters.Add("$low", SqliteType.Blob).Value = low;
                if (high != null)
                    cmd.Parameters.Add("$high", SqliteType.Blob).Value = high;

                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    if (!TryReadPackedRow(reader, out var row) || row.SkillBlob == null)
                        continue;
                    if (!RatingBlobCodec.TryDecodeMainBlob(row.MainBlob, out var main) || main.State != MainBlobState.Rated)
                        continue;
                    if (!RatingBlobCodec.TryDecodeSkillBlob(row.SkillBlob, main.Values.Length, slotKeys.Length, out var skillData))
                        continue;

                    uint ratedMask = main.RatedMask;
                    if (ratedMask == 0u)
                        continue;

                    bool suffixMatches = !string.IsNullOrEmpty(ratingHash) && row.Key.MatchesSuffixHex(ratingHash);
                    int candidateTier = (suffixMatches ? 2 : 0) + (exactCalcMatch ? 1 : 0);
                    int chosenSpeedIdx = -1;
                    int chosenValueIdx = -1;
                    double chosenDistance = double.PositiveInfinity;
                    double chosenRate = double.PositiveInfinity;

                    int valueIdx = 0;
                    for (int s = 0; s < RatingBlobCodec.GridSpeedCount; s++)
                    {
                        if ((ratedMask & (1u << s)) == 0u)
                            continue;

                        double sRate = RatingBlobCodec.SpeedAtIndex(s);
                        double dist = hasExactRate && s == exactSpeedIdx ? 0.0 : Math.Abs(sRate - rate);
                        if (dist < chosenDistance - 1e-12 || (Math.Abs(dist - chosenDistance) <= 1e-12 && sRate < chosenRate))
                        {
                            chosenDistance = dist;
                            chosenRate = sRate;
                            chosenSpeedIdx = s;
                            chosenValueIdx = valueIdx;
                        }
                        valueIdx++;
                    }

                    if (chosenSpeedIdx < 0)
                        continue;

                    bool better = best == null
                        || candidateTier > bestTier
                        || (candidateTier == bestTier && (chosenDistance < bestDistance - 1e-12
                            || (Math.Abs(chosenDistance - bestDistance) <= 1e-12 && chosenRate < bestRate)));
                    if (!better)
                        continue;

                    Span<double> slotValues = slotValuesBuffer.Slice(0, slotKeys.Length);
                    for (int k = 0; k < slotKeys.Length; k++)
                    {
                        uint[]? col = skillData.SlotColumns[k];
                        slotValues[k] = col != null ? RatingBlobCodec.DequantizeThousandths(col[chosenValueIdx]) : 0.0;
                    }

                    best = RatingCatalog.ToSkillsetRatings(slotKeys, slotValues);
                    bestTier = candidateTier;
                    bestDistance = chosenDistance;
                    bestRate = chosenRate;
                }
            }

            return best;
        }

        /// <summary>Saves RhythmTyper rating upserts and removals (both <c>rhythm-typer</c> and <c>rhythm-typer-stars</c>).</summary>
        public void SaveChanges(
            IReadOnlyDictionary<string, ChartRatings> upserts,
            IReadOnlyCollection<string> removedKeys,
            string modelFingerprint,
            string officialVersion) =>
            SaveChanges(RatingScope.Typing, upserts, removedKeys, modelFingerprint, officialVersion);

        /// <summary>Saves rating upserts and removals strictly within <paramref name="scope"/> using string keys.</summary>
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

            var keyedUpserts = new Dictionary<RatingKey, ChartRatings>(upserts.Count);
            foreach (var (k, v) in upserts)
                keyedUpserts[RatingKey.FromString(k)] = v;

            var keyedRemovals = new List<RatingKey>(removedKeys.Count);
            foreach (var k in removedKeys)
                keyedRemovals.Add(RatingKey.FromString(k));

            if (scope.Mode == GameMode.Typing && string.Equals(scope.CalcId, RatingCatalog.TypingCalcId, StringComparison.Ordinal))
            {
                SaveTypingChanges(keyedUpserts, keyedRemovals, modelFingerprint, officialVersion, scope.CalcVersion);
                return;
            }

            SaveChanges(scope.ToCalcInfo(modelFingerprint), keyedUpserts, keyedRemovals);
        }

        /// <summary>Saves RhythmTyper ratings using binary <see cref="RatingKey"/> values.</summary>
        public void SaveTypingChanges(
            IReadOnlyDictionary<RatingKey, ChartRatings> upserts,
            IReadOnlyCollection<RatingKey> removedKeys,
            string modelFingerprint,
            string officialVersion,
            string? calcVersion = null)
        {
            ArgumentNullException.ThrowIfNull(upserts);
            ArgumentNullException.ThrowIfNull(removedKeys);
            ArgumentNullException.ThrowIfNull(modelFingerprint);
            ArgumentNullException.ThrowIfNull(officialVersion);

            if (!Database.IsWritable || (upserts.Count == 0 && removedKeys.Count == 0))
                return;

            CalcInfo rrCalc = RatingCatalog.ForTyping(modelFingerprint, calcVersion);
            CalcInfo srCalc = RatingCatalog.ForOfficialStars(officialVersion);

            var rrUpserts = new List<PackedChartRatingRow>(upserts.Count);
            var srUpserts = new List<PackedChartRatingRow>(upserts.Count);
            var rrRemovals = new List<RatingKey>(removedKeys);
            var srRemovals = new List<RatingKey>(removedKeys);

            foreach (var (key, ratings) in upserts)
            {
                if (ratings == null)
                {
                    rrRemovals.Add(key);
                    srRemovals.Add(key);
                    continue;
                }
                rrUpserts.Add(EncodeRow(rrCalc, key, ratings, forOfficialStars: false));
                if (!ratings.Failed)
                    srUpserts.Add(EncodeRow(srCalc, key, ratings, forOfficialStars: true));
                else
                    srRemovals.Add(key);
            }

            SavePackedBatches(new[]
            {
                (rrCalc, (IReadOnlyList<PackedChartRatingRow>)rrUpserts, (IReadOnlyList<RatingKey>)rrRemovals),
                (srCalc, (IReadOnlyList<PackedChartRatingRow>)srUpserts, (IReadOnlyList<RatingKey>)srRemovals)
            });
        }

        /// <summary>Saves upserts and removals for a single calculator registration.</summary>
        public void SaveChanges(
            CalcInfo calc,
            IReadOnlyDictionary<RatingKey, ChartRatings> upserts,
            IReadOnlyCollection<RatingKey> removedKeys)
        {
            ArgumentNullException.ThrowIfNull(calc);
            ArgumentNullException.ThrowIfNull(upserts);
            ArgumentNullException.ThrowIfNull(removedKeys);

            if (!Database.IsWritable || (upserts.Count == 0 && removedKeys.Count == 0))
                return;

            var packedUpserts = new List<PackedChartRatingRow>(upserts.Count);
            var removals = new List<RatingKey>(removedKeys);
            foreach (var (key, ratings) in upserts)
            {
                if (ratings == null)
                    removals.Add(key);
                else
                    packedUpserts.Add(EncodeRow(calc, key, ratings, forOfficialStars: string.Equals(calc.Id, RatingCatalog.TypingStarsCalcId, StringComparison.Ordinal)));
            }

            SavePackedBatches(new[] { (calc, (IReadOnlyList<PackedChartRatingRow>)packedUpserts, (IReadOnlyList<RatingKey>)removals) });
        }

        /// <summary>Saves a mixed batch of packed rating upserts and removals across calculators in one transaction.</summary>
        public void SavePackedBatches(
            IReadOnlyList<(CalcInfo Calc, IReadOnlyList<PackedChartRatingRow> Upserts, IReadOnlyList<RatingKey> Removals)> batches)
        {
            ArgumentNullException.ThrowIfNull(batches);
            if (!Database.IsWritable || batches.Count == 0)
                return;

            bool anyWork = false;
            for (int i = 0; i < batches.Count; i++)
            {
                if (batches[i].Upserts.Count > 0 || batches[i].Removals.Count > 0)
                {
                    anyWork = true;
                    break;
                }
            }
            if (!anyWork)
                return;

            void WriteWork(SqliteConnection connection, SqliteTransaction transaction)
            {
                using var deleteCmd = connection.CreateCommand();
                deleteCmd.Transaction = transaction;
                deleteCmd.CommandText = DeleteRowSql;
                var delCalc = deleteCmd.Parameters.Add("$calc_key", SqliteType.Integer);
                var delKey = deleteCmd.Parameters.Add("$rating_key", SqliteType.Blob);

                using var upsertCmd = connection.CreateCommand();
                upsertCmd.Transaction = transaction;
                upsertCmd.CommandText = UpsertRowSql;
                var upCalc = upsertCmd.Parameters.Add("$calc_key", SqliteType.Integer);
                var upKey = upsertCmd.Parameters.Add("$rating_key", SqliteType.Blob);
                var upMain = upsertCmd.Parameters.Add("$main_blob", SqliteType.Blob);
                var upSkill = upsertCmd.Parameters.Add("$skill_blob", SqliteType.Blob);
                var upLen = upsertCmd.Parameters.Add("$file_length", SqliteType.Integer);
                var upTicks = upsertCmd.Parameters.Add("$write_ticks", SqliteType.Integer);

                for (int b = 0; b < batches.Count; b++)
                {
                    var (calc, upserts, removals) = batches[b];
                    if (upserts.Count == 0 && removals.Count == 0)
                        continue;

                    long calcKey;
                    if (upserts.Count > 0)
                    {
                        calcKey = EnsureCalculator(connection, transaction, calc);
                    }
                    else
                    {
                        if (!TryGetCalculatorKey(connection, transaction, calc, RatingCatalog.SerializeSlotsJson(calc.Slots), out calcKey))
                            continue;
                    }

                    delCalc.Value = calcKey;
                    for (int i = 0; i < removals.Count; i++)
                    {
                        if (!removals[i].IsValid) continue;
                        delKey.Value = removals[i].ToBytes();
                        deleteCmd.ExecuteNonQuery();
                    }

                    upCalc.Value = calcKey;
                    for (int i = 0; i < upserts.Count; i++)
                    {
                        var row = upserts[i];
                        if (!row.Key.IsValid) continue;
                        upKey.Value = row.Key.ToBytes();
                        upMain.Value = row.MainBlob;
                        upSkill.Value = (object?)row.SkillBlob ?? DBNull.Value;
                        upLen.Value = row.FileLength;
                        upTicks.Value = row.WriteTicks;
                        upsertCmd.ExecuteNonQuery();
                    }
                }
            }

            ExecuteWrite(WriteWork);
        }

        /// <summary>Encodes <paramref name="ratings"/> into a packed <see cref="PackedChartRatingRow"/> for <paramref name="calc"/>.</summary>
        public static PackedChartRatingRow EncodeRow(CalcInfo calc, RatingKey key, ChartRatings ratings, bool forOfficialStars = false)
        {
            ArgumentNullException.ThrowIfNull(calc);
            ArgumentNullException.ThrowIfNull(ratings);

            if (ratings.Failed)
            {
                return new PackedChartRatingRow(
                    key,
                    RatingBlobCodec.EncodeMainBlob(MainBlobData.FailedSentinel),
                    null,
                    ratings.Length,
                    ratings.WriteTicks);
            }

            var bySpeed = new RateRating?[RatingBlobCodec.GridSpeedCount];
            if (ratings.At != null)
            {
                for (int i = 0; i < ratings.At.Count; i++)
                {
                    RateRating? entry = ratings.At[i];
                    if (entry != null && RatingBlobCodec.TryGetSpeedIndex(entry.Rate, out int idx))
                        bySpeed[idx] = entry;
                }
            }

            uint presentMask = 0u;
            uint unratedMask = 0u;
            uint failedMask = 0u;
            var mainValues = new List<uint>(RatingBlobCodec.GridSpeedCount);
            var ratedEntries = new List<RateRating>(RatingBlobCodec.GridSpeedCount);

            for (int s = 0; s < RatingBlobCodec.GridSpeedCount; s++)
            {
                RateRating? entry = bySpeed[s];
                if (entry == null)
                    continue;

                uint bit = 1u << s;
                presentMask |= bit;

                if (forOfficialStars)
                {
                    if (entry.Sr is double sr && RatingBlobCodec.TryQuantizeThousandths(sr, out uint qSr))
                    {
                        mainValues.Add(qSr);
                        ratedEntries.Add(entry);
                    }
                    else
                    {
                        unratedMask |= bit;
                    }
                }
                else
                {
                    if (entry.RrStatus == RatingStatus.Rated && entry.Rr is double rr && RatingBlobCodec.TryQuantizeThousandths(rr, out uint qRr))
                    {
                        mainValues.Add(qRr);
                        ratedEntries.Add(entry);
                    }
                    else if (entry.RrStatus == RatingStatus.Failed)
                    {
                        failedMask |= bit;
                    }
                    else
                    {
                        unratedMask |= bit;
                    }
                }
            }

            byte[] mainBlob = RatingBlobCodec.EncodeMainBlob(
                new MainBlobData(MainBlobState.Rated, presentMask, unratedMask, failedMask, mainValues.ToArray()));

            byte[]? skillBlob = null;
            if (!forOfficialStars && calc.Slots.Count > 0 && ratedEntries.Count > 0)
            {
                bool anySkillsets = false;
                for (int i = 0; i < ratedEntries.Count; i++)
                {
                    if (ratedEntries[i].Skillsets is { HasAnyPositive: true })
                    {
                        anySkillsets = true;
                        break;
                    }
                }

                if (anySkillsets)
                {
                    int slotCount = calc.Slots.Count;
                    var cols = new uint[]?[slotCount];
                    for (int s = 0; s < slotCount; s++)
                        cols[s] = new uint[ratedEntries.Count];

                    Span<double> slotVals = stackalloc double[slotCount];
                    for (int i = 0; i < ratedEntries.Count; i++)
                    {
                        if (ratedEntries[i].Skillsets is not { } sk)
                            continue;
                        RatingCatalog.ExtractManiaSlotValues(calc.Slots, sk, slotVals);
                        for (int s = 0; s < slotCount; s++)
                            cols[s]![i] = RatingBlobCodec.TryQuantizeThousandths(slotVals[s], out uint q) ? q : 0u;
                    }

                    skillBlob = RatingBlobCodec.EncodeSkillBlob(cols);
                }
            }

            return new PackedChartRatingRow(key, mainBlob, skillBlob, ratings.Length, ratings.WriteTicks);
        }

        private static ChartRatings? DecodeTypingPair(PackedChartRatingRow rrRow, PackedChartRatingRow? srRow, uint expectedMask, bool requireAllRates)
        {
            if (!RatingBlobCodec.TryDecodeMainBlob(rrRow.MainBlob, out var rrMain))
                return null;

            if (rrMain.State == MainBlobState.Failed)
                return new ChartRatings { Length = rrRow.FileLength, WriteTicks = rrRow.WriteTicks, Failed = true };
            if (rrMain.State != MainBlobState.Rated)
                return null;
            if (requireAllRates ? (rrMain.PresentMask & expectedMask) != expectedMask : (rrMain.PresentMask & expectedMask) == 0u)
                return null;

            if (srRow is not { } stars || !RatingBlobCodec.TryDecodeMainBlob(stars.MainBlob, out var srMain)
                || srMain.State != MainBlobState.Rated)
            {
                return null;
            }
            if (requireAllRates
                ? (srMain.PresentMask & expectedMask) != expectedMask
                : (srMain.PresentMask & rrMain.PresentMask) != rrMain.PresentMask)
            {
                return null;
            }

            var chart = new ChartRatings { Length = rrRow.FileLength, WriteTicks = rrRow.WriteTicks };
            int rrIdx = 0;
            int srIdx = 0;
            for (int s = 0; s < RatingBlobCodec.GridSpeedCount; s++)
            {
                uint bit = 1u << s;
                bool rrPresent = (rrMain.PresentMask & bit) != 0u;
                bool srPresent = (srMain.PresentMask & bit) != 0u;

                double? rrVal = null;
                RatingStatus rrStatus = RatingStatus.Unrated;
                if (rrPresent)
                {
                    if ((rrMain.UnratedMask & bit) != 0u)
                    {
                        rrStatus = RatingStatus.Unrated;
                    }
                    else if ((rrMain.FailedSpeedMask & bit) != 0u)
                    {
                        rrStatus = RatingStatus.Failed;
                    }
                    else
                    {
                        rrStatus = RatingStatus.Rated;
                        rrVal = RatingBlobCodec.DequantizeThousandths(rrMain.Values[rrIdx++]);
                    }
                }

                double? srVal = null;
                if (srPresent)
                {
                    if ((srMain.UnratedMask & bit) == 0u && (srMain.FailedSpeedMask & bit) == 0u)
                        srVal = RatingBlobCodec.DequantizeThousandths(srMain.Values[srIdx++]);
                }

                if (rrPresent)
                {
                    chart.At.Add(new RateRating
                    {
                        Rate = RatingBlobCodec.SpeedAtIndex(s),
                        Rr = rrVal,
                        RrStatus = rrStatus,
                        Sr = srVal
                    });
                }
            }

            chart.WarmGrid();
            return chart;
        }

        private static ChartRatings? DecodeSingleCalculator(CalcInfo calc, PackedChartRatingRow row, uint expectedMask, bool mirrorSrFromRr, bool requireAllRates)
        {
            if (!RatingBlobCodec.TryDecodeMainBlob(row.MainBlob, out var main))
                return null;

            if (main.State == MainBlobState.Failed)
                return new ChartRatings { Length = row.FileLength, WriteTicks = row.WriteTicks, Failed = true };
            if (main.State != MainBlobState.Rated)
                return null;
            if (requireAllRates ? (main.PresentMask & expectedMask) != expectedMask : (main.PresentMask & expectedMask) == 0u)
                return null;

            SkillBlobData? skills = null;
            if (row.SkillBlob != null)
            {
                if (!RatingBlobCodec.TryDecodeSkillBlob(row.SkillBlob, main.Values.Length, calc.Slots.Count, out var decodedSkills))
                    return null;
                skills = decodedSkills;
            }

            var chart = new ChartRatings { Length = row.FileLength, WriteTicks = row.WriteTicks };
            Span<double> slotVals = calc.Slots.Count > 0 ? stackalloc double[calc.Slots.Count] : Span<double>.Empty;
            int valIdx = 0;

            for (int s = 0; s < RatingBlobCodec.GridSpeedCount; s++)
            {
                uint bit = 1u << s;
                if ((main.PresentMask & bit) == 0u)
                    continue;

                double? rrVal = null;
                RatingStatus status;
                SkillsetRatings? skillsets = null;

                if ((main.UnratedMask & bit) != 0u)
                {
                    status = RatingStatus.Unrated;
                }
                else if ((main.FailedSpeedMask & bit) != 0u)
                {
                    status = RatingStatus.Failed;
                }
                else
                {
                    status = RatingStatus.Rated;
                    rrVal = RatingBlobCodec.DequantizeThousandths(main.Values[valIdx]);
                    if (skills is { } skData && calc.Slots.Count > 0)
                    {
                        for (int k = 0; k < calc.Slots.Count; k++)
                        {
                            uint[]? col = skData.SlotColumns[k];
                            slotVals[k] = col != null ? RatingBlobCodec.DequantizeThousandths(col[valIdx]) : 0.0;
                        }
                        skillsets = RatingCatalog.ToSkillsetRatings(calc.Slots, slotVals);
                    }
                    valIdx++;
                }

                chart.At.Add(new RateRating
                {
                    Rate = RatingBlobCodec.SpeedAtIndex(s),
                    Rr = rrVal,
                    RrStatus = status,
                    Sr = mirrorSrFromRr ? rrVal : null,
                    Skillsets = skillsets
                });
            }

            chart.WarmGrid();
            return chart;
        }

        private static bool TryReadPackedRow(SqliteDataReader reader, out PackedChartRatingRow row)
        {
            row = default;
            if (reader.IsDBNull(0) || reader.IsDBNull(1))
                return false;
            byte[] keyBytes = (byte[])reader.GetValue(0);
            if (!RatingKey.TryFromBytes(keyBytes, out var key))
                return false;
            byte[] mainBlob = (byte[])reader.GetValue(1);
            byte[]? skillBlob = reader.IsDBNull(2) ? null : (byte[])reader.GetValue(2);
            long fileLength = reader.GetInt64(3);
            long writeTicks = reader.GetInt64(4);
            row = new PackedChartRatingRow(key, mainBlob, skillBlob, fileLength, writeTicks);
            return true;
        }

        private static CalcInfo? ReadCalcInfo(SqliteDataReader reader, int offset)
        {
            string calcId = reader.GetString(offset);
            string calcVersion = reader.GetString(offset + 1);
            int revision = reader.GetInt32(offset + 2);
            string engine = reader.GetString(offset + 3);
            string scale = reader.GetString(offset + 4);
            int decimals = reader.GetInt32(offset + 5);
            string slotsJson = reader.GetString(offset + 6);
            string modelSha256 = reader.GetString(offset + 7);

            if (!RatingCatalog.TryParseSlotsJson(slotsJson, out string[] slotKeys))
                return null;

            bool filterable = !string.Equals(calcId, RatingCatalog.TypingCalcId, StringComparison.Ordinal);
            var slots = new RatingSlot[slotKeys.Length];
            for (int i = 0; i < slotKeys.Length; i++)
                slots[i] = new RatingSlot(slotKeys[i], Array.Empty<string>(), Filterable: filterable);

            return new CalcInfo(calcId, calcVersion, revision, engine, scale, decimals, slots, modelSha256);
        }

        private static bool TryBuildSpeedMask(IReadOnlyList<double> rates, out uint mask)
        {
            mask = 0u;
            if (rates.Count == 0)
                return false;
            for (int i = 0; i < rates.Count; i++)
            {
                if (!RatingBlobCodec.TryGetSpeedIndex(rates[i], out int idx))
                    return false;
                mask |= 1u << idx;
            }
            return mask != 0u;
        }

        private void ExecuteWrite(Action<SqliteConnection, SqliteTransaction> writeWork)
        {
            if (WriteQueue != null)
                WriteQueue.EnqueueAsync(writeWork).GetAwaiter().GetResult();
            else
                Database.ExecuteWriteTransaction(writeWork);
        }
    }
}
