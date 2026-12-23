using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using OpenRT.Beatmaps;
using OpenRT.Storage;

namespace OpenRT.UI.Screens
{
    /// <summary>
    /// Aggregates mode-partitioned profile statistics, top-20 distinct-chart plays, and weighted skillset bars
    /// from <see cref="PlayStore"/> strictly partitioned by <c>(mode, key_count, scratch_mask)</c>.
    /// </summary>
    public sealed class ProfileSummaryService
    {
        public const int TopPlayLimit = 20;
        private const double SkillsetDecayWeight = 0.90;

        private const string FirstPlaySql = "SELECT MIN(played_at_utc) FROM plays WHERE played_at_utc != '';";

        private const string ModeCountsSql =
            "SELECT mode, key_count, scratch_mask, COUNT(*) FROM plays GROUP BY mode, key_count, scratch_mask;";

        private const string ModeAggregateSql = """
            SELECT
                COUNT(*) AS total_plays,
                AVG(CASE WHEN p7_grade != '' AND p7_accuracy >= 0.0 AND p7_accuracy <= 100.0 THEN p7_accuracy END) AS avg_acc,
                MAX(CASE WHEN p7_grade != '' AND p7_accuracy >= 0.0 AND p7_accuracy <= 100.0 THEN p7_accuracy END) AS best_acc
            FROM plays
            WHERE mode = $mode AND key_count = $key_count AND scratch_mask = $scratch_mask;
            """;

        private const string TopPlaysSql = """
            WITH ranked AS (
                SELECT
                    current_chart_hash(p.chart_hash) AS chart_hash,
                    COALESCE(
                        NULLIF(TRIM(p.chart_name), ''),
                        (SELECT CASE
                            WHEN TRIM(ms.song_name) != '' AND TRIM(c.name) != '' THEN TRIM(ms.song_name) || ' [' || TRIM(c.name) || ']'
                            WHEN TRIM(ms.song_name) != '' THEN TRIM(ms.song_name)
                            ELSE TRIM(c.name)
                         END
                         FROM charts c
                         JOIN map_sets ms ON ms.id = c.map_set_id
                         WHERE p.chart_hash != '' AND c.chart_hash = p.chart_hash
                         LIMIT 1),
                        ''
                    ) AS resolved_title,
                    p.replay_path,
                    p.p7_grade AS grade,
                    CASE WHEN p.p7_grade != '' THEN p.p7_accuracy END AS accuracy,
                    p.score,
                    p.max_combo,
                    p.playback_rate,
                    p.mods,
                    p.played_at_utc,
                    CASE WHEN p.p7_grade != '' THEN p.rhythm_score END AS perf_rating,
                    ROW_NUMBER() OVER (
                        PARTITION BY CASE WHEN p.chart_hash != '' THEN current_chart_hash(p.chart_hash) ELSE p.replay_path END
                        ORDER BY
                            COALESCE(CASE WHEN p.p7_grade != '' THEN p.rhythm_score END, -1.0) DESC,
                            CASE WHEN p.p7_grade != '' THEN p.p7_accuracy_e5 END DESC,
                            p.score DESC,
                            p.played_at_utc DESC,
                            p.id DESC
                    ) AS rn
                FROM plays p
                WHERE p.mode = $mode AND p.key_count = $key_count AND p.scratch_mask = $scratch_mask
            )
            SELECT
                chart_hash, resolved_title, replay_path, grade, accuracy,
                score, max_combo, playback_rate, mods, played_at_utc, perf_rating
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
        private readonly Func<IReadOnlyDictionary<string, string>>? earlierChartHashes;

        /// <param name="earlierChartHashes">
        /// Identities an earlier build gave charts, each mapped to the chart's current one, so that old and new plays
        /// of a chart count as one chart.
        /// </param>
        public ProfileSummaryService(
            PlayStore playStore,
            IProfileSkillsetProvider? skillsetProvider = null,
            Func<DateTimeOffset>? clock = null,
            Func<string, string?>? chartTitleResolver = null,
            Func<IReadOnlyDictionary<string, string>>? earlierChartHashes = null)
        {
            this.earlierChartHashes = earlierChartHashes;
            this.playStore = playStore ?? throw new ArgumentNullException(nameof(playStore));
            this.skillsetProvider = skillsetProvider;
            this.clock = clock ?? (() => DateTimeOffset.UtcNow);
            this.chartTitleResolver = chartTitleResolver;
        }

        /// <summary>
        /// Builds the ordered list of profile mode tabs: core modes (<c>RhythmTyper | 4K | 7K | 7K+1</c>),
        /// plus any installed or played keymodes, with indexed play counts per mode.
        /// </summary>
        public IReadOnlyList<ProfileModeTab> GetModeTabs(IEnumerable<KeymodeKey>? installedKeymodes = null)
        {
            var counts = new Dictionary<KeymodeKey, long>(SongSelectKeymodeTabs.CoreKeymodes.Count);
            for (int i = 0; i < SongSelectKeymodeTabs.CoreKeymodes.Count; i++)
                counts[SongSelectKeymodeTabs.CoreKeymodes[i]] = 0L;

            if (installedKeymodes != null)
            {
                foreach (var km in installedKeymodes)
                {
                    if (km.IsValid)
                        counts.TryAdd(km, 0L);
                }
            }

            using var conn = playStore.Database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = ModeCountsSql;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var mode = (GameMode)reader.GetInt32(0);
                int keyCount = reader.GetInt32(1);
                ulong scratchMask = unchecked((ulong)reader.GetInt64(2));
                long count = reader.GetInt64(3);
                var km = new KeymodeKey(mode, keyCount, scratchMask);
                if (!km.IsValid) continue;
                counts[km] = count;
            }

            var tabs = new ProfileModeTab[counts.Count];
            int idx = 0;
            foreach (var kv in counts)
                tabs[idx++] = new ProfileModeTab(kv.Key, kv.Value);

            Array.Sort(tabs, static (a, b) => SongSelectKeymodeTabs.CompareKeymodes(a.Keymode, b.Keymode));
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
            long totalPlays;
            double? avgAccuracy = null;
            double? bestAccuracy = null;

            using var conn = playStore.Database.CreateConnection();
            using (var aggCmd = conn.CreateCommand())
            {
                aggCmd.CommandText = ModeAggregateSql;
                BindKeymode(aggCmd, keymode);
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
                firstCmd.CommandText = FirstPlaySql;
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
            double ratingSum = 0.0;
            int ratedCount = 0;

            var renamed = earlierChartHashes?.Invoke();
            conn.CreateFunction("current_chart_hash", (string hash) => renamed?.GetValueOrDefault(hash) ?? hash, isDeterministic: true);

            using (var topCmd = conn.CreateCommand())
            {
                topCmd.CommandText = TopPlaysSql;
                BindKeymode(topCmd, keymode);
                topCmd.Parameters.AddWithValue("$limit", TopPlayLimit);
                using var reader = topCmd.ExecuteReader();
                while (reader.Read())
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    string chartHash = reader.GetString(0);
                    string sqlTitle = reader.GetString(1);
                    string replayPath = reader.GetString(2);
                    string rawGrade = reader.GetString(3);
                    // Grade and accuracy are those at P7; a play without a result there has neither.
                    double rawAcc = reader.IsDBNull(4) ? double.NaN : reader.GetDouble(4);
                    long score = reader.GetInt64(5);
                    int maxCombo = reader.GetInt32(6);
                    double playbackRate = reader.GetDouble(7);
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

                    string? resolved = chartTitleResolver?.Invoke(chartHash);
                    string title = !string.IsNullOrWhiteSpace(resolved)
                        ? resolved.Trim()
                        : !string.IsNullOrWhiteSpace(sqlTitle)
                            ? sqlTitle.Trim()
                            : "Untitled Chart";

                    double safeAcc = double.IsFinite(rawAcc) ? Math.Clamp(rawAcc, 0.0, 100.0) : double.NaN;
                    double safeRate = double.IsFinite(playbackRate) && playbackRate > 0.0 ? playbackRate : 1.0;
                    string grade = string.IsNullOrWhiteSpace(rawGrade) ? "-" : rawGrade.Trim();

                    topPlays.Add(new ProfileTopPlayRow(
                        Rank: topPlays.Count + 1,
                        ChartHash: chartHash,
                        ChartTitle: title,
                        Grade: grade,
                        Accuracy: safeAcc,
                        PerformanceRating: perfRating,
                        PlaybackRate: safeRate,
                        Mods: mods ?? "",
                        PlayedAtUtc: playedAtUtc ?? "",
                        PlayedAgo: RelativeTime.Format(playedAtUtc, nowUtc),
                        Score: score,
                        MaxCombo: Math.Max(0, maxCombo),
                        ReplayPath: replayPath));
                }
            }

            double? overallRating = ratedCount > 0 ? ratingSum / ratedCount : null;
            var skillsets = AggregateSkillsets(keymode, topPlays, cancellationToken);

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

        private IReadOnlyList<ProfileSkillsetBar> AggregateSkillsets(
            KeymodeKey keymode,
            IReadOnlyList<ProfileTopPlayRow> topPlays,
            CancellationToken cancellationToken)
        {
            if (skillsetProvider == null || topPlays.Count == 0)
                return BuildEmptySkillsets(keymode);

            var weightedSums = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            var weightTotals = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            var perPlayMax = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < topPlays.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var play = topPlays[i];
                // A play without a P7 result does not count.
                if (!double.IsFinite(play.Accuracy)) continue;
                var entries = skillsetProvider.GetSkillsets(play.ChartHash, keymode, play.PlaybackRate, play.Accuracy);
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
                var labels = keymode.HasScratch ? ProfileSkillsetLabels.VsrgScratch : ProfileSkillsetLabels.VsrgNonScratch;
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

        private static void BindKeymode(SqliteCommand cmd, KeymodeKey keymode)
        {
            cmd.Parameters.AddWithValue("$mode", (int)keymode.Mode);
            cmd.Parameters.AddWithValue("$key_count", keymode.KeyCount);
            cmd.Parameters.AddWithValue("$scratch_mask", unchecked((long)keymode.ScratchMask));
        }
    }
}
