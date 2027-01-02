namespace OpenRT.Storage
{
    internal sealed partial record DatabaseSchema
    {
        // The r7_ columns of plays hold the result at R7. An empty r7_grade says that there is none yet, and an empty r7_version
        // puts the play in line for it. halves is 1 or 2, the halves of the layout a play was played in, or 0 where a play does not
        // say. rating_calc_key, chart_rating, and chart_skillsets snapshot the chart's rating at the played speed so profile
        // skillsets survive deleted charts.
        internal const string PlaysTablesSql = """
            CREATE TABLE plays (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                replay_path TEXT NOT NULL UNIQUE,
                replay_sha256 TEXT NOT NULL DEFAULT '',
                file_length INTEGER NOT NULL DEFAULT 0,
                write_ticks INTEGER NOT NULL DEFAULT 0,
                chart_hash TEXT NOT NULL,
                online_map_id TEXT,
                online_chart_id TEXT,
                chart_name TEXT,
                player TEXT,
                played_at_utc TEXT NOT NULL,
                game_version TEXT NOT NULL DEFAULT '',
                origin INTEGER NOT NULL DEFAULT 0,
                ruleset INTEGER NOT NULL DEFAULT 0,
                rules_version TEXT NOT NULL DEFAULT '',
                score INTEGER NOT NULL,
                accuracy REAL NOT NULL,
                accuracy_e5 INTEGER NOT NULL DEFAULT 0,
                max_combo INTEGER NOT NULL,
                grade TEXT NOT NULL,
                marvelous INTEGER NOT NULL,
                perfect INTEGER NOT NULL,
                great INTEGER NOT NULL,
                good INTEGER NOT NULL,
                bad INTEGER NOT NULL,
                miss INTEGER NOT NULL,
                judge_level INTEGER,
                overall_difficulty REAL NOT NULL,
                od_override REAL,
                rate_permille INTEGER NOT NULL DEFAULT 1000,
                mods TEXT NOT NULL DEFAULT '',
                audio_offset_ms INTEGER NOT NULL DEFAULT 0,
                visual_offset_ms INTEGER NOT NULL DEFAULT 0,
                release_offset_ms INTEGER NOT NULL DEFAULT 0,
                storyboard_visuals INTEGER,
                rhythm_score REAL,
                pp REAL,
                mean_error_ms REAL,
                unstable_rate REAL,
                r7_score INTEGER NOT NULL DEFAULT 0,
                r7_accuracy REAL NOT NULL,
                r7_accuracy_e5 INTEGER NOT NULL DEFAULT 0,
                r7_grade TEXT NOT NULL DEFAULT '',
                r7_marvelous INTEGER NOT NULL,
                r7_perfect INTEGER NOT NULL,
                r7_great INTEGER NOT NULL,
                r7_good INTEGER NOT NULL,
                r7_bad INTEGER NOT NULL,
                r7_miss INTEGER NOT NULL,
                mode INTEGER NOT NULL DEFAULT 0,
                key_count INTEGER NOT NULL DEFAULT 41,
                scratch_mask INTEGER NOT NULL DEFAULT 0,
                r7_version TEXT NOT NULL DEFAULT '',
                rhythm_judge_level INTEGER,
                halves INTEGER NOT NULL DEFAULT 0,
                first_ticks INTEGER,
                rating_hash TEXT NOT NULL DEFAULT '',
                source_file_sha256 TEXT NOT NULL DEFAULT '',
                reading_version TEXT NOT NULL DEFAULT '',
                source_chart TEXT NOT NULL DEFAULT '',
                bms_md5 TEXT NOT NULL DEFAULT '',
                profile_id TEXT NOT NULL DEFAULT '',
                chart_rating_version TEXT NOT NULL DEFAULT '',
                play_rating_version TEXT NOT NULL DEFAULT '',
                official_rating_version TEXT NOT NULL DEFAULT '',
                rating_calc_key INTEGER REFERENCES rating_calculators(calc_key),
                chart_rating INTEGER,
                chart_skillsets BLOB
            );
            CREATE INDEX idx_plays_chart_score ON plays(chart_hash, score DESC);
            CREATE INDEX idx_plays_chart_rate_score ON plays(chart_hash, rate_permille, score DESC);
            CREATE INDEX idx_plays_chart_rhythm_score ON plays(chart_hash, rhythm_score DESC, played_at_utc DESC);
            CREATE INDEX idx_plays_chart_ruleset_keys_score ON plays(chart_hash, ruleset, key_count, score DESC);
            CREATE INDEX idx_plays_chart_r7 ON plays(chart_hash, r7_score DESC, r7_accuracy_e5 DESC);
            CREATE INDEX idx_plays_chart_r7_acc ON plays(chart_hash, r7_accuracy_e5 DESC, r7_miss ASC, r7_score DESC);
            CREATE INDEX idx_plays_source_file ON plays(source_file_sha256, source_chart);
            CREATE INDEX idx_plays_chart_std_rank ON plays(
                chart_hash,
                (CASE WHEN r7_grade != '' THEN r7_accuracy_e5 ELSE accuracy_e5 END) DESC,
                (CASE WHEN r7_grade != '' THEN r7_miss ELSE miss END) ASC,
                (CASE WHEN r7_grade != '' THEN r7_score ELSE score END) DESC,
                score DESC,
                played_at_utc DESC
            );
            """;
    }
}
