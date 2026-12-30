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
using OpenRT.Localization;
using OpenRT.Rating;
using OpenRT.Storage;

namespace OpenRT.UI.Screens
{
    /// <summary>
    /// Aggregates mode-partitioned profile statistics, top-20 distinct-chart plays, and weighted skillset bars
    /// from <see cref="PlayStore"/>. Layouts with the same number of lanes are one mode, counted together unless the player
    /// has each counted on its own, by the layout each play was played in.
    /// </summary>
    public sealed class ProfileSummaryService
    {
        public const int TopPlayLimit = 20;
        // Ratings are the ones at R7, which only a play judged there has; its own result is read beside them, to be
        // shown as it was played.
        private static string HistorySql(bool filterProfile) => $"""
            SELECT
                id, chart_hash, chart_name, replay_path, grade, accuracy,
                CASE WHEN r7_grade != '' THEN r7_accuracy END,
                CASE WHEN grade = '' AND r7_grade != '' THEN r7_score ELSE score END,
                rate_permille, mods, played_at_utc,
                CASE WHEN r7_grade != '' THEN rhythm_score END,
                miss, mean_error_ms, ruleset, rules_version, r7_grade,
                CASE WHEN r7_grade != '' THEN r7_accuracy_e5 END,
                CASE WHEN r7_grade != '' THEN r7_miss END,
                rhythm_judge_level, judge_level, od_override, overall_difficulty,
                source_file_sha256, source_chart, origin
            FROM plays
            WHERE {PlayStore.PlayedIn()}{(filterProfile ? " AND profile_id = $profile_id" : "")};
            """;
        private const double SkillsetDecayWeight = 0.90;

        private static string FirstPlaySql(bool filterProfile) =>
            filterProfile
                ? "SELECT MIN(played_at_utc) FROM plays WHERE played_at_utc != '' AND profile_id = $profile_id;"
                : "SELECT MIN(played_at_utc) FROM plays WHERE played_at_utc != '';";

        private static string ModeCountsSql(bool filterProfile) =>
            filterProfile
                ? "SELECT mode, key_count, scratch_mask, halves, COUNT(*) FROM plays WHERE profile_id = $profile_id GROUP BY mode, key_count, scratch_mask, halves;"
                : "SELECT mode, key_count, scratch_mask, halves, COUNT(*) FROM plays GROUP BY mode, key_count, scratch_mask, halves;";

        private static string ModeAggregateSql(bool filterProfile) => $"""
            SELECT
                COUNT(*) AS total_plays,
                AVG(CASE WHEN r7_grade != '' AND r7_accuracy >= 0.0 AND r7_accuracy <= 100.0 THEN r7_accuracy END) AS avg_acc,
                MAX(CASE WHEN r7_grade != '' AND r7_accuracy >= 0.0 AND r7_accuracy <= 100.0 THEN r7_accuracy END) AS best_acc
            FROM plays
            WHERE {PlayStore.PlayedIn()}{(filterProfile ? " AND profile_id = $profile_id" : "")};
            """;

        private static string TopPlaysSql(bool filterProfile) => $"""
            WITH ranked AS (
                SELECT
                    p.chart_hash,
                    COALESCE(
                        NULLIF(TRIM(p.chart_name), ''),
                        (SELECT CASE
                            WHEN TRIM(ms.song_name) != '' AND TRIM(c.name) != '' THEN TRIM(ms.song_name) || ' [' || TRIM(c.name) || ']'
                            WHEN TRIM(ms.song_name) != '' THEN TRIM(ms.song_name)
                            ELSE TRIM(c.name)
                         END
                         FROM charts c
                         JOIN map_sets ms ON ms.id = c.map_set_id
                         WHERE p.chart_hash != '' AND c.chart_hash != X'' AND c.chart_hash = unhex(p.chart_hash)
                         LIMIT 1),
                        ''
                    ) AS resolved_title,
                    p.replay_path,
                    p.r7_grade AS grade,
                    CASE WHEN p.r7_grade != '' THEN p.r7_accuracy END AS accuracy,
                    p.score,
                    p.max_combo,
                    p.rate_permille,
                    p.mods,
                    p.played_at_utc,
                    CASE WHEN p.r7_grade != '' THEN p.rhythm_score END AS perf_rating,
                    p.rating_hash,
                    p.source_file_sha256,
                    p.source_chart,
                    p.chart_skillsets,
                    rc.slots AS calc_slots,
                    COALESCE(rc.decimals, 2) AS calc_decimals,
                    p.mode,
                    p.key_count,
                    p.scratch_mask,
                    p.halves,
                    ROW_NUMBER() OVER (
                        PARTITION BY CASE WHEN p.chart_hash != '' THEN p.chart_hash ELSE p.replay_path END
                        ORDER BY
                            COALESCE(CASE WHEN p.r7_grade != '' THEN p.rhythm_score END, -1.0) DESC,
                            CASE WHEN p.r7_grade != '' THEN p.r7_accuracy_e5 END DESC,
                            p.score DESC,
                            p.played_at_utc DESC,
                            p.id DESC
                    ) AS rn
                FROM plays p
                LEFT JOIN rating_calculators rc ON rc.calc_key = p.rating_calc_key
                WHERE {PlayStore.PlayedIn("p.")}{(filterProfile ? " AND p.profile_id = $profile_id" : "")}
            )
            SELECT
                chart_hash, resolved_title, replay_path, grade, accuracy,
                score, max_combo, rate_permille, mods, played_at_utc, perf_rating, rating_hash,
                source_file_sha256, source_chart, chart_skillsets, calc_slots, calc_decimals,
                mode, key_count, scratch_mask, halves
            FROM ranked
            WHERE rn = 1
            ORDER BY
                COALESCE(perf_rating, -1.0) DESC,
                accuracy DESC,
                score DESC,
                played_at_utc DESC
            LIMIT $limit;
            """;

        private readonly PlayStore playStore;
        private readonly IProfileSkillsetProvider? skillsetProvider;
        private readonly Func<DateTimeOffset> clock;
        private readonly Func<string, string?>? chartTitleResolver;
        private readonly Func<Func<string, string?, double, ProfileChartInfo?>>? chartLookup;
        private readonly Func<Func<string, string?, string, string, double, ProfileChartInfo?>>? sourceChartLookup;
        private readonly Func<bool> splitByLayout;
        private readonly Func<KeymodeKey, KeymodeKey> groupOf;
        private readonly Func<string?>? localProfileId;

        /// <param name="splitByLayout">Whether each layout is counted on its own; by default they are counted together.</param>
        /// <param name="groupOf">
        /// The layout that names the tab of the layouts counted together with the one given; by default the usual one.
        /// </param>
        /// <param name="localProfileId">
        /// When provided and non-empty, restricts profile queries to plays recorded under that local profile identifier.
        /// </param>
        public ProfileSummaryService(
            PlayStore playStore,
            IProfileSkillsetProvider? skillsetProvider = null,
            Func<DateTimeOffset>? clock = null,
            Func<string, string?>? chartTitleResolver = null,
            Func<Func<string, string?, double, ProfileChartInfo?>>? chartLookup = null,
            Func<bool>? splitByLayout = null,
            Func<KeymodeKey, KeymodeKey>? groupOf = null,
            Func<Func<string, string?, string, string, double, ProfileChartInfo?>>? sourceChartLookup = null,
            Func<string?>? localProfileId = null)
        {
            this.splitByLayout = splitByLayout ?? (static () => false);
            this.groupOf = groupOf ?? (static keymode => LaneLayouts.UsualLayout(keymode.KeyCount));
            this.chartLookup = chartLookup;
            this.sourceChartLookup = sourceChartLookup;
            this.localProfileId = localProfileId;
            this.playStore = playStore ?? throw new ArgumentNullException(nameof(playStore));
            this.skillsetProvider = skillsetProvider;
            this.clock = clock ?? (() => DateTimeOffset.UtcNow);
            this.chartTitleResolver = chartTitleResolver;
        }

        private string? ResolveProfileFilter()
        {
            string? id = localProfileId?.Invoke();
            return string.IsNullOrEmpty(id) ? null : id;
        }

        /// <summary>
        /// Builds the ordered list of profile mode tabs: core modes (<c>RhythmTyper | 4K | 7K | 7K+1</c>),
        /// plus any installed or played keymodes, with indexed play counts per mode. Counted together, the layouts with a
        /// number of lanes share one tab.
        /// </summary>
        public IReadOnlyList<ProfileModeTab> GetModeTabs(IEnumerable<KeymodeKey>? installedKeymodes = null)
        {
            bool split = splitByLayout();
            KeymodeKey TabOf(KeymodeKey keymode) => split || keymode.Mode != GameMode.Vsrg ? keymode : groupOf(keymode);

            var counts = new Dictionary<KeymodeKey, long>(SongSelectKeymodeTabs.CoreKeymodes.Count);
            for (int i = 0; i < SongSelectKeymodeTabs.CoreKeymodes.Count; i++)
                counts[TabOf(SongSelectKeymodeTabs.CoreKeymodes[i])] = 0L;

            if (installedKeymodes != null)
            {
                foreach (var km in installedKeymodes)
                {
                    if (km.IsValid)
                        counts.TryAdd(TabOf(km), 0L);
                }
            }

            string? profileFilter = ResolveProfileFilter();
            using var conn = playStore.Database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = ModeCountsSql(profileFilter != null);
            if (profileFilter != null)
                cmd.Parameters.AddWithValue("$profile_id", profileFilter);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var mode = (GameMode)reader.GetInt32(0);
                int keyCount = reader.GetInt32(1);
                ulong scratchMask = unchecked((ulong)reader.GetInt64(2));
                int halves = reader.GetInt32(3);
                long count = reader.GetInt64(4);
                var km = KeymodeKey.OfPlay(mode, keyCount, scratchMask, halves);
                if (!km.IsValid) continue;
                // Plays with and without noted halves can belong to one keymode, and several layouts to one tab.
                var tab = TabOf(km);
                counts[tab] = counts.GetValueOrDefault(tab) + count;
            }

            var tabs = new ProfileModeTab[counts.Count];
            int idx = 0;
            foreach (var kv in counts)
                tabs[idx++] = new ProfileModeTab(kv.Key, kv.Value);

            Array.Sort(tabs, static (a, b) => a.Keymode.CompareTo(b.Keymode));
            return tabs;
        }

        /// <summary>Runs <see cref="GetModeSummary"/> asynchronously on a background worker thread.</summary>
        public Task<ProfileModeSummary> GetModeSummaryAsync(KeymodeKey keymode, CancellationToken cancellationToken = default)
        {
            if (!keymode.IsValid)
                throw new ArgumentException($"ERR_PROFILE_KEYMODE_INVALID: keymode {keymode} is invalid.", nameof(keymode));
            cancellationToken.ThrowIfCancellationRequested();
            return Task.Run(() => GetModeSummary(keymode, cancellationToken), cancellationToken);
        }

        /// <summary>Computes mode-partitioned statistics, skillset bars, and up to 20 distinct-chart best plays.</summary>
        public ProfileModeSummary GetModeSummary(KeymodeKey keymode, CancellationToken cancellationToken = default)
        {
            if (!keymode.IsValid)
                throw new ArgumentException($"ERR_PROFILE_KEYMODE_INVALID: keymode {keymode} is invalid.", nameof(keymode));
            cancellationToken.ThrowIfCancellationRequested();

            DateTimeOffset nowUtc = clock();
            bool everyLayout = !splitByLayout();
            long totalPlays;
            double? avgAccuracy = null;
            double? bestAccuracy = null;

            string? profileFilter = ResolveProfileFilter();
            using var conn = playStore.Database.CreateConnection();
            using (var aggCmd = conn.CreateCommand())
            {
                aggCmd.CommandText = ModeAggregateSql(profileFilter != null);
                PlayStore.BindPlayedIn(aggCmd, keymode, everyLayout);
                if (profileFilter != null)
                    aggCmd.Parameters.AddWithValue("$profile_id", profileFilter);
                using var reader = aggCmd.ExecuteReader();
                if (!reader.Read())
                {
                    totalPlays = 0;
                }
                else
                {
                    totalPlays = reader.GetInt64(0);
                    if (!reader.IsDBNull(1))
                    {
                        double avg = reader.GetDouble(1);
                        if (double.IsFinite(avg)) avgAccuracy = Math.Clamp(avg, 0.0, 100.0);
                    }
                    if (!reader.IsDBNull(2))
                    {
                        double best = reader.GetDouble(2);
                        if (double.IsFinite(best)) bestAccuracy = Math.Clamp(best, 0.0, 100.0);
                    }
                }
            }

            DateTime? playingSince = null;
            using (var firstCmd = conn.CreateCommand())
            {
                firstCmd.CommandText = FirstPlaySql(profileFilter != null);
                if (profileFilter != null)
                    firstCmd.Parameters.AddWithValue("$profile_id", profileFilter);
                if (firstCmd.ExecuteScalar() is string first
                    && DateTimeOffset.TryParse(first, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
                    playingSince = parsed.UtcDateTime;
            }

            if (totalPlays == 0)
            {
                return new ProfileModeSummary(
                    keymode,
                    TotalPlays: 0,
                    OverallRating: null,
                    AverageAccuracy: null,
                    BestAccuracy: null,
                    Skillsets: BuildEmptySkillsets(keymode),
                    TopPlays: Array.Empty<ProfileTopPlayRow>())
                {
                    PlayingSinceUtc = playingSince
                };
            }

            cancellationToken.ThrowIfCancellationRequested();

            var topPlays = new List<ProfileTopPlayRow>(TopPlayLimit);
            var sourceLookup = sourceChartLookup?.Invoke();
            double ratingSum = 0.0;
            int ratedCount = 0;

            using (var topCmd = conn.CreateCommand())
            {
                topCmd.CommandText = TopPlaysSql(profileFilter != null);
                PlayStore.BindPlayedIn(topCmd, keymode, everyLayout);
                if (profileFilter != null)
                    topCmd.Parameters.AddWithValue("$profile_id", profileFilter);
                topCmd.Parameters.AddWithValue("$limit", TopPlayLimit);
                using var reader = topCmd.ExecuteReader();
                while (reader.Read())
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    string chartHash = reader.GetString(0);
                    string sqlTitle = reader.GetString(1);
                    string replayPath = reader.GetString(2);
                    string rawGrade = reader.GetString(3);
                    // Grade and accuracy are those at R7; a play without a result there has neither.
                    double rawAcc = reader.IsDBNull(4) ? double.NaN : reader.GetDouble(4);
                    long score = reader.GetInt64(5);
                    int maxCombo = reader.GetInt32(6);
                    int ratePermille = PlaybackSpeed.SanitizePermille(reader.GetInt32(7));
                    string mods = reader.GetString(8);
                    string playedAtUtc = reader.GetString(9);
                    double perfRating = 0.0;
                    if (!reader.IsDBNull(10))
                    {
                        double candidate = reader.GetDouble(10);
                        if (double.IsFinite(candidate) && candidate > 0.0)
                        {
                            perfRating = candidate;
                            ratingSum += candidate;
                            ratedCount++;
                        }
                    }

                    double safeAcc = double.IsFinite(rawAcc) ? Math.Clamp(rawAcc, 0.0, 100.0) : double.NaN;
                    double safeRate = PlaybackSpeed.ToRate(ratePermille);
                    string grade = string.IsNullOrWhiteSpace(rawGrade) ? "-" : rawGrade.Trim();

                    string sourceFileSha256 = reader.GetString(12);
                    string sourceChart = reader.GetString(13);
                    ProfileChartInfo? info = sourceLookup != null
                        ? sourceLookup(chartHash, sqlTitle, sourceFileSha256, sourceChart, safeRate)
                        : null;
                    string? resolved = chartTitleResolver?.Invoke(chartHash);
                    string title = !string.IsNullOrWhiteSpace(resolved)
                        ? resolved.Trim()
                        : info?.Title is { Length: > 0 } infoTitle
                            ? (info.Level.Length > 0 ? $"{infoTitle} [{info.Level}]" : infoTitle)
                            : !string.IsNullOrWhiteSpace(sqlTitle)
                                ? sqlTitle.Trim()
                                : "";

                    var playedIn = KeymodeKey.OfPlay(
                        (GameMode)reader.GetInt32(17),
                        reader.GetInt32(18),
                        unchecked((ulong)reader.GetInt64(19)),
                        reader.GetInt32(20));

                    topPlays.Add(new ProfileTopPlayRow(
                        Rank: topPlays.Count + 1,
                        ChartHash: chartHash,
                        ChartTitle: title,
                        Grade: grade,
                        Accuracy: safeAcc,
                        PerformanceRating: perfRating,
                        RatePermille: ratePermille,
                        Mods: mods ?? "",
                        PlayedAtUtc: playedAtUtc ?? "",
                        Score: score,
                        MaxCombo: Math.Max(0, maxCombo),
                        ReplayPath: replayPath)
                    {
                        RatingHash = reader.GetString(11),
                        IsEarlierReading = info?.IsEarlierReading ?? false,
                        ChartSkillsets = reader.IsDBNull(14) ? null : (byte[])reader.GetValue(14),
                        CalculatorSlotsJson = reader.IsDBNull(15) ? null : reader.GetString(15),
                        CalculatorDecimals = reader.IsDBNull(16) ? RatingCatalog.DefaultDecimals : reader.GetInt32(16),
                        PlayedIn = playedIn.IsValid ? playedIn : keymode
                    });
                }
            }

            double? overallRating = ratedCount > 0 ? ratingSum / ratedCount : null;
            var skillsets = AggregateSkillsets(keymode, everyLayout, topPlays, cancellationToken);

            return new ProfileModeSummary(
                keymode,
                totalPlays,
                overallRating,
                avgAccuracy,
                bestAccuracy,
                skillsets,
                topPlays)
            {
                PlayingSinceUtc = playingSince
            };
        }

        /// <summary>Runs <see cref="GetHistory"/> on a background worker thread.</summary>
        public Task<IReadOnlyList<ProfilePlay>> GetHistoryAsync(KeymodeKey keymode, CancellationToken cancellationToken = default) =>
            Task.Run(() => GetHistory(keymode, cancellationToken), cancellationToken);

        /// <summary>Every saved play of the mode, in the order they were played, read with one query.</summary>
        public IReadOnlyList<ProfilePlay> GetHistory(KeymodeKey keymode, CancellationToken cancellationToken = default)
        {
            if (!keymode.IsValid)
                throw new ArgumentException($"ERR_PROFILE_KEYMODE_INVALID: keymode {keymode} is invalid.", nameof(keymode));
            cancellationToken.ThrowIfCancellationRequested();

            var sourceLookup = sourceChartLookup?.Invoke();
            var lookup = sourceLookup == null ? chartLookup?.Invoke() : null;
            // A chart is looked up once for each speed it was played at, however often it was played.
            var charts = new Dictionary<(string, string?, string, string, double), ProfileChartInfo?>();
            var plays = new List<ProfilePlay>();

            string? profileFilter = ResolveProfileFilter();
            using var conn = playStore.Database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = HistorySql(profileFilter != null);
            PlayStore.BindPlayedIn(cmd, keymode, everyLayout: !splitByLayout());
            if (profileFilter != null)
                cmd.Parameters.AddWithValue("$profile_id", profileFilter);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                string hash = reader.GetString(1);
                string? name = reader.IsDBNull(2) ? null : reader.GetString(2);
                string sourceFileSha256 = reader.GetString(23);
                string sourceChart = reader.GetString(24);
                int ratePermille = PlaybackSpeed.SanitizePermille(reader.GetInt32(8));
                double rate = PlaybackSpeed.ToRate(ratePermille);
                ProfileChartInfo? chart = null;
                var cacheKey = (hash, name, sourceFileSha256, sourceChart, rate);
                if (!charts.TryGetValue(cacheKey, out chart))
                {
                    if (sourceLookup != null && (hash.Length > 0 || sourceFileSha256.Length > 0))
                        chart = sourceLookup(hash, name, sourceFileSha256, sourceChart, rate);
                    else if (hash.Length > 0 && lookup != null)
                        chart = lookup(hash, name, rate);
                    charts[cacheKey] = chart;
                }

                double? rating = reader.IsDBNull(11) ? null : reader.GetDouble(11);
                _ = DateTimeOffset.TryParse(reader.GetString(10), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var played);
                // What the game's own rules for a saved play read, so that the page shows and names a play as song select does.
                var record = new PlayRecord
                {
                    Grade = reader.GetString(4).Trim(),
                    Accuracy = reader.GetDouble(5),
                    Score = reader.GetInt64(7),
                    RatePermille = ratePermille,
                    Mods = reader.GetString(9),
                    Miss = reader.GetInt32(12),
                    MeanErrorMs = reader.IsDBNull(13) ? null : reader.GetDouble(13),
                    Origin = reader.GetInt32(25),
                    Ruleset = reader.GetInt32(14),
                    RulesVersion = reader.IsDBNull(15) ? "" : reader.GetString(15),
                    R7Grade = reader.GetString(16),
                    R7Accuracy = reader.IsDBNull(6) ? 0.0 : reader.GetDouble(6),
                    R7Score = reader.GetInt64(7),
                    R7Miss = reader.IsDBNull(18) ? 0 : reader.GetInt32(18),
                    RhythmJudgeLevel = reader.IsDBNull(19) ? null : reader.GetInt32(19),
                    JudgeLevel = reader.IsDBNull(20) ? null : reader.GetInt32(20),
                    OdOverride = reader.IsDBNull(21) ? null : reader.GetDouble(21),
                    OverallDifficulty = reader.GetDouble(22)
                };
                // A play without a result at R7 is listed, and none of its results is shown or counted.
                bool judged = record.R7Grade.Length > 0;
                var shown = Game.ShownResult(record, atR7: false);

                plays.Add(new ProfilePlay
                {
                    Id = reader.GetInt64(0),
                    ChartHash = hash,
                    ChartName = name,
                    Title = chart?.Title is { Length: > 0 } title ? title : name?.Trim() ?? "",
                    Level = chart?.Level ?? "",
                    Difficulty = chart?.Difficulty,
                    OtherSpeed = chart?.OtherSpeed ?? false,
                    ReplayPath = reader.GetString(3),
                    Grade = shown.Grade,
                    Accuracy = double.IsNaN(shown.Accuracy) ? null : shown.Accuracy,
                    Misses = judged ? shown.Misses : null,
                    TimingMs = judged ? record.MeanErrorMs : null,
                    R7Accuracy = judged && double.IsFinite(record.R7Accuracy) ? Math.Clamp(record.R7Accuracy, 0.0, 100.0) : null,
                    R7AccuracyE5 = reader.IsDBNull(17) ? -1 : reader.GetInt64(17),
                    R7Misses = judged ? record.R7Miss : null,
                    Score = record.Score,
                    Rate = rate,
                    // The speed has its own column, so the mods are formatted without it.
                    Mods = new TextBuilt<string>(() =>
                        Game.FormatModsSummary(record.Mods, record.JudgeLevel, record.OdOverride, 1.0, includeRateSuffix: false) ?? ""),
                    Rules = TextBuilt.IfAny(() => Game.StoredLabel(record)),
                    PlayedUtc = played.UtcDateTime,
                    Rating = rating is double r && double.IsFinite(r) && r > 0.0 ? r : null,
                    CanWatch = record.Origin == OrtrReplay.OriginOpenRt
                        && Game.IsTypingPlayable((ulong)record.Ruleset, record.RulesVersion),
                    IsEarlierReading = chart?.IsEarlierReading ?? false,
                    Seconds = chart?.LengthSeconds is double length && length > 0.0 ? length / rate : null
                });
            }

            plays.Sort(static (a, b) =>
            {
                int by = a.PlayedUtc.CompareTo(b.PlayedUtc);
                return by != 0 ? by : a.Id.CompareTo(b.Id);
            });
            return plays;
        }

        private IReadOnlyList<ProfileSkillsetBar> AggregateSkillsets(
            KeymodeKey keymode,
            bool everyLayout,
            IReadOnlyList<ProfileTopPlayRow> topPlays,
            CancellationToken cancellationToken)
        {
            if (topPlays.Count == 0)
                return BuildEmptySkillsets(keymode);

            var weightedSums = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            var weightTotals = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            var perPlayMax = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

            // Counted together, a chart with a scratch keeps that skillset whichever layout names the page.
            var asked = everyLayout && keymode.Mode == GameMode.Vsrg
                ? KeymodeKey.LayoutsWith(keymode.KeyCount).Where(layout => layout.HasScratch).Cast<KeymodeKey?>().FirstOrDefault() ?? keymode
                : keymode;

            for (int i = 0; i < topPlays.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var play = topPlays[i];
                // A play without an R7 result does not count.
                if (!double.IsFinite(play.Accuracy)) continue;
                var lookupKeymode = play.PlayedIn.IsValid ? play.PlayedIn : keymode;
                IReadOnlyList<ProfileSkillsetValue>? entries = DecodeStoredPlaySkillsets(keymode, play)
                    ?? skillsetProvider?.GetSkillsets(play.ChartHash, play.RatingHash, lookupKeymode, PlaybackSpeed.ToRate(play.RatePermille), play.Accuracy);
                if (entries == null || entries.Count == 0) continue;

                perPlayMax.Clear();
                for (int j = 0; j < entries.Count; j++)
                {
                    var item = entries[j];
                    string label = ProfileSkillsetLabels.Normalize(item.Label);
                    if (label.Length == 0 || !double.IsFinite(item.Value) || item.Value < 0.0)
                        continue;

                    if (!perPlayMax.TryGetValue(label, out double existing) || item.Value > existing)
                        perPlayMax[label] = item.Value;
                }

                if (perPlayMax.Count == 0) continue;
                double weight = Math.Pow(SkillsetDecayWeight, i);
                foreach (var kv in perPlayMax)
                {
                    weightedSums.TryGetValue(kv.Key, out double sum);
                    weightTotals.TryGetValue(kv.Key, out double total);
                    weightedSums[kv.Key] = sum + kv.Value * weight;
                    weightTotals[kv.Key] = total + weight;
                }
            }

            if (keymode.Mode == GameMode.Vsrg)
            {
                // Where another layout counted on this page has a scratch, what that adds is shown when a counted chart has it.
                bool scratched = keymode.HasScratch || (asked.HasScratch && ProfileSkillsetLabels.VsrgScratch
                    .Except(ProfileSkillsetLabels.VsrgNonScratch).Any(label => weightedSums.GetValueOrDefault(label) > 0.0));
                var labels = scratched ? ProfileSkillsetLabels.VsrgScratch : ProfileSkillsetLabels.VsrgNonScratch;
                var values = new double[labels.Count];
                double maxVal = 0.0;
                for (int i = 0; i < labels.Count; i++)
                {
                    if (weightedSums.TryGetValue(labels[i], out double sum)
                        && weightTotals.TryGetValue(labels[i], out double total)
                        && total > 0.0)
                    {
                        double avg = sum / total;
                        values[i] = double.IsFinite(avg) && avg > 0.0 ? avg : 0.0;
                        if (values[i] > maxVal) maxVal = values[i];
                    }
                }

                double scale = Math.Max(maxVal, 1.0);
                var bars = new ProfileSkillsetBar[labels.Count];
                for (int i = 0; i < labels.Count; i++)
                {
                    double fill = values[i] > 0.0 ? Math.Clamp(values[i] / scale, 0.0, 1.0) : 0.0;
                    bars[i] = new ProfileSkillsetBar(labels[i], values[i], fill);
                }
                return bars;
            }

            var typingValues = new List<(string Label, double Value)>(weightedSums.Count);
            double typingMax = 0.0;
            foreach (var kv in weightedSums)
            {
                if (!weightTotals.TryGetValue(kv.Key, out double total) || total <= 0.0) continue;
                double avg = kv.Value / total;
                if (!double.IsFinite(avg) || avg <= 0.0) continue;
                typingValues.Add((kv.Key, avg));
                if (avg > typingMax) typingMax = avg;
            }

            if (typingValues.Count == 0)
                return Array.Empty<ProfileSkillsetBar>();

            typingValues.Sort(static (a, b) =>
            {
                int cmp = b.Value.CompareTo(a.Value);
                return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Label, b.Label);
            });

            double typingScale = Math.Max(typingMax, 1.0);
            var typingBars = new ProfileSkillsetBar[typingValues.Count];
            for (int i = 0; i < typingValues.Count; i++)
            {
                double val = typingValues[i].Value;
                typingBars[i] = new ProfileSkillsetBar(typingValues[i].Label, val, Math.Clamp(val / typingScale, 0.0, 1.0));
            }
            return typingBars;
        }

        private static IReadOnlyList<ProfileSkillsetValue>? DecodeStoredPlaySkillsets(KeymodeKey keymode, ProfileTopPlayRow play)
        {
            if (keymode.Mode != GameMode.Vsrg
                || play.ChartSkillsets is not { Length: >= 2 } blob
                || !RatingCatalog.TryParseSlotsJson(play.CalculatorSlotsJson, out string[] slotKeys)
                || slotKeys.Length == 0
                || !RatingBlobCodec.TryDecodePlaySkillsets(blob, slotKeys.Length, out ushort mask, out uint[] quantized)
                || mask == 0)
            {
                return null;
            }

            double multiplier = VsrgPerformanceCalculator.ComputeAccuracyMultiplier(play.Accuracy);
            var values = new ProfileSkillsetValue[slotKeys.Length];
            for (int i = 0; i < slotKeys.Length; i++)
            {
                double raw = RatingBlobCodec.DequantizeDecimals(quantized[i], play.CalculatorDecimals);
                values[i] = new ProfileSkillsetValue(ProfileSkillsetLabels.Normalize(slotKeys[i]), raw * multiplier);
            }
            return values;
        }

        private static IReadOnlyList<ProfileSkillsetBar> BuildEmptySkillsets(KeymodeKey keymode)
        {
            if (keymode.Mode != GameMode.Vsrg)
                return Array.Empty<ProfileSkillsetBar>();

            var labels = keymode.HasScratch ? ProfileSkillsetLabels.VsrgScratch : ProfileSkillsetLabels.VsrgNonScratch;
            var bars = new ProfileSkillsetBar[labels.Count];
            for (int i = 0; i < labels.Count; i++)
                bars[i] = new ProfileSkillsetBar(labels[i], 0.0, 0.0);
            return bars;
        }
    }
}
