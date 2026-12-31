using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenRT.Storage
{
    /// <summary>What the database file of a data folder is to this build.</summary>
    internal enum StoredDatabase
    {
        /// <summary>There is none, or one whose tables were never saved, such as that of a start that ended early.</summary>
        Nothing,

        /// <summary>It has the tables of this build.</summary>
        Current,

        /// <summary>It is of an earlier version that this build has the upgrade steps for.</summary>
        Upgradable,

        /// <summary>It is of a draft, or of an earlier version that this build has no upgrade steps for. It is refused and left as it is.</summary>
        Outdated,

        /// <summary>It is of a version this build does not know, such as that of a newer game.</summary>
        Unknown
    }

    /// <summary>What brings the tables of the version <paramref name="From"/> to the next one.</summary>
    internal sealed record UpgradeStep(int From, string Sql);

    /// <summary>The tables of a version, and the steps that bring databases of earlier versions to it.</summary>
    /// <param name="Version">As <see cref="OpenRtDatabase.CurrentSchemaVersion"/>.</param>
    /// <param name="Tables">Makes every table and index in a new database.</param>
    /// <param name="Steps">Oldest first. The last one leads to <paramref name="Version"/>, and to the same tables.</param>
    internal sealed record DatabaseSchema(int Version, string Tables, IReadOnlyList<UpgradeStep> Steps)
    {
        // Before versions were dates they were numbers, of which this is the last.
        private const int LastNumberedVersion = 8;

        public static DatabaseSchema Current { get; } = new(OpenRtDatabase.CurrentSchemaVersion, TablesSql, [
            new UpgradeStep(2026123101, """
                ALTER TABLE charts ADD COLUMN roll_count INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE charts DROP COLUMN earlier_chart_hash;
                ALTER TABLE charts ADD COLUMN first_ticks INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE charts ADD COLUMN rating_hash TEXT NOT NULL DEFAULT '';
                ALTER TABLE plays ADD COLUMN first_ticks INTEGER;
                ALTER TABLE plays ADD COLUMN rating_hash TEXT NOT NULL DEFAULT '';
                """),
            new UpgradeStep(2026123102, """
                ALTER TABLE charts ADD COLUMN source_file_sha256 TEXT NOT NULL DEFAULT '';
                ALTER TABLE charts ADD COLUMN reading_version TEXT NOT NULL DEFAULT '';
                ALTER TABLE charts ADD COLUMN source_chart TEXT NOT NULL DEFAULT '';
                CREATE INDEX idx_charts_source_file ON charts(source_file_sha256, source_chart);
                CREATE TABLE chart_notes (
                    chart_hash TEXT NOT NULL PRIMARY KEY,
                    notes_blob BLOB NOT NULL,
                    scratch_mask INTEGER NOT NULL DEFAULT 0,
                    two_halves INTEGER NOT NULL DEFAULT 0
                );
                ALTER TABLE plays ADD COLUMN source_file_sha256 TEXT NOT NULL DEFAULT '';
                ALTER TABLE plays ADD COLUMN reading_version TEXT NOT NULL DEFAULT '';
                ALTER TABLE plays ADD COLUMN source_chart TEXT NOT NULL DEFAULT '';
                CREATE INDEX idx_plays_source_file ON plays(source_file_sha256, source_chart);
                """),
            new UpgradeStep(2026123103, """
                ALTER TABLE charts ADD COLUMN bms_md5 TEXT NOT NULL DEFAULT '';
                ALTER TABLE plays ADD COLUMN bms_md5 TEXT NOT NULL DEFAULT '';
                ALTER TABLE plays ADD COLUMN profile_id TEXT NOT NULL DEFAULT '';
                """),
            new UpgradeStep(2026123104, """
                ALTER TABLE chart_ratings ADD COLUMN overall_difficulty REAL;
                ALTER TABLE chart_ratings ADD COLUMN tempo_bpm REAL;
                ALTER TABLE chart_ratings ADD COLUMN timing_hash TEXT NOT NULL DEFAULT '';
                CREATE TABLE plays_new (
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
                    playback_rate REAL NOT NULL DEFAULT 1.0,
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
                    official_rating_version TEXT NOT NULL DEFAULT ''
                );
                INSERT INTO plays_new (
                    id, replay_path, replay_sha256, file_length, write_ticks,
                    chart_hash, online_map_id, online_chart_id, chart_name, player,
                    played_at_utc, game_version, origin, ruleset, rules_version,
                    score, accuracy, accuracy_e5, max_combo, grade,
                    marvelous, perfect, great, good, bad, miss,
                    judge_level, overall_difficulty, od_override, playback_rate, rate_permille,
                    mods, audio_offset_ms, visual_offset_ms, release_offset_ms, storyboard_visuals,
                    rhythm_score, pp, mean_error_ms, unstable_rate,
                    r7_score, r7_accuracy, r7_accuracy_e5, r7_grade,
                    r7_marvelous, r7_perfect, r7_great, r7_good, r7_bad, r7_miss,
                    mode, key_count, scratch_mask, r7_version, rhythm_judge_level, halves,
                    first_ticks, rating_hash, source_file_sha256, reading_version, source_chart, bms_md5, profile_id
                )
                SELECT
                    id, replay_path, replay_sha256, file_length, write_ticks,
                    chart_hash, online_map_id, online_chart_id, chart_name, player,
                    played_at_utc, game_version, origin, ruleset,
                    CASE WHEN typeof(rules_version) = 'text' THEN rules_version ELSE '' END,
                    score, accuracy, accuracy_e5, max_combo, grade,
                    marvelous, perfect, great, good, bad, miss,
                    judge_level, overall_difficulty, od_override, playback_rate, rate_permille,
                    mods, audio_offset_ms, visual_offset_ms, release_offset_ms, storyboard_visuals,
                    rhythm_score, pp, mean_error_ms, unstable_rate,
                    r7_score, r7_accuracy, r7_accuracy_e5, r7_grade,
                    r7_marvelous, r7_perfect, r7_great, r7_good, r7_bad, r7_miss,
                    mode, key_count, scratch_mask,
                    CASE WHEN typeof(r7_version) = 'text' THEN r7_version ELSE '' END,
                    rhythm_judge_level, halves,
                    first_ticks, rating_hash, source_file_sha256, reading_version, source_chart, bms_md5, profile_id
                FROM plays;
                DROP TABLE plays;
                ALTER TABLE plays_new RENAME TO plays;
                CREATE INDEX idx_plays_chart_score ON plays(chart_hash, score DESC);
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
                """),
            new UpgradeStep(2026123105, """
                ALTER TABLE map_sets ADD COLUMN stored_files BLOB;
                """),
            new UpgradeStep(2026123106, """
                ALTER TABLE charts ADD COLUMN song TEXT;
                """)
        ]);

        /// <summary>What a database with <paramref name="version"/> in its header is to this schema.</summary>
        public StoredDatabase Judge(int version)
        {
            if (version == Version) return StoredDatabase.Current;
            // A draft is neither older nor newer than any version, so this comes before every comparison.
            if (version == OpenRtDatabase.DraftSchemaVersion) return StoredDatabase.Outdated;
            if (version == 0) return StoredDatabase.Nothing;
            if (Steps.Any(step => step.From == version)) return StoredDatabase.Upgradable;
            return version > 0 && (version < Version || version <= LastNumberedVersion) ? StoredDatabase.Outdated : StoredDatabase.Unknown;
        }

        /// <summary>What to run on a database of <paramref name="version"/>, in this order.</summary>
        public IEnumerable<string> StepsFrom(int version) => Steps.SkipWhile(step => step.From != version).Select(step => step.Sql);

        // chart_ratings keys rows by (rating_key, rate, mode, key_count, calc_id) and omits a foreign key to charts so
        // cached ratings survive map_sets/charts rebuilds and keep Typing and VSRG calculators partitioned.
        //
        // The r7_ columns of plays hold the result at R7. An empty r7_grade says that there is none yet, and an empty r7_version
        // puts the play in line for it. halves is 1 or 2, the halves of the layout a play was played in, or 0 where a play does not
        // say.
        //
        // Songs are keyed by BeatmapSet.SetKey in song_state and music_queue, never by map_sets.id, which a re-import
        // replaces, and for the same reason no foreign key ties these rows to map_sets. The title and artist find a song again
        // after its file or folder is renamed.
        //
        // stored_files is only there for songs of an osu!lazer library: for each file its name and its SHA-256, as
        // LazerSongFiles packs them. source_path is then osu!'s folder and osu!'s ID of the set, and write_ticks when it was added.
        private const string TablesSql = """
            CREATE TABLE map_sets (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                set_key TEXT NOT NULL,
                source_path TEXT NOT NULL UNIQUE,
                source_kind INTEGER NOT NULL DEFAULT 0,
                is_archive INTEGER NOT NULL,
                file_length INTEGER NOT NULL,
                write_ticks INTEGER NOT NULL,
                converted_ortm_path TEXT,
                converted_length INTEGER,
                converted_write_ticks INTEGER,
                mapset_id TEXT NOT NULL DEFAULT '',
                song_name TEXT NOT NULL DEFAULT '',
                title_romanized TEXT NOT NULL DEFAULT '',
                artist_name TEXT NOT NULL DEFAULT '',
                artist_romanized TEXT NOT NULL DEFAULT '',
                mapper TEXT NOT NULL DEFAULT '',
                source TEXT NOT NULL DEFAULT '',
                description TEXT NOT NULL DEFAULT '',
                tags TEXT NOT NULL DEFAULT '',
                language TEXT NOT NULL DEFAULT '',
                is_explicit INTEGER NOT NULL DEFAULT 0,
                bpm REAL NOT NULL DEFAULT 120.0,
                offset_ticks INTEGER NOT NULL DEFAULT 0,
                preview_time_ticks INTEGER NOT NULL DEFAULT 0,
                audio_file TEXT NOT NULL DEFAULT '',
                video_file TEXT,
                video_start_ticks INTEGER,
                has_custom_hitsounds INTEGER NOT NULL DEFAULT 0,
                has_storyboard INTEGER NOT NULL DEFAULT 0,
                audio_entry_name TEXT,
                background_entry_name TEXT,
                background_files_json TEXT NOT NULL DEFAULT '[]',
                timing_points_json TEXT NOT NULL DEFAULT '[]',
                date_added_ticks INTEGER NOT NULL DEFAULT 0,
                state INTEGER NOT NULL DEFAULT 0,
                stamp TEXT NOT NULL DEFAULT '',
                read_by TEXT NOT NULL DEFAULT '',
                audio_is_key_sound INTEGER NOT NULL DEFAULT 0,
                video_entry_name TEXT,
                stored_files BLOB
            );
            CREATE INDEX idx_map_sets_set_key ON map_sets(set_key);

            CREATE TABLE charts (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                map_set_id INTEGER NOT NULL REFERENCES map_sets(id) ON DELETE CASCADE,
                chart_hash TEXT NOT NULL DEFAULT '',
                sort_order INTEGER NOT NULL DEFAULT 0,
                diff_id TEXT NOT NULL DEFAULT '',
                entry_name TEXT NOT NULL DEFAULT '',
                name TEXT NOT NULL DEFAULT '',
                overall_difficulty REAL NOT NULL,
                star_rating REAL NOT NULL DEFAULT 1.0,
                star_rating_nc REAL,
                star_rating_ht REAL,
                bg_file TEXT,
                background_entry_name TEXT,
                custom_keys_enabled INTEGER NOT NULL DEFAULT 0,
                number_row_enabled INTEGER NOT NULL DEFAULT 0,
                spacebar_enabled INTEGER NOT NULL DEFAULT 0,
                note_count INTEGER NOT NULL DEFAULT 0,
                tap_count INTEGER NOT NULL DEFAULT 0,
                hold_count INTEGER NOT NULL DEFAULT 0,
                catch_count INTEGER NOT NULL DEFAULT 0,
                mine_count INTEGER NOT NULL DEFAULT 0,
                roll_count INTEGER NOT NULL DEFAULT 0,
                typing_section_count INTEGER NOT NULL DEFAULT 0,
                length_ticks INTEGER NOT NULL DEFAULT 0,
                mode INTEGER NOT NULL DEFAULT 0,
                key_count INTEGER NOT NULL DEFAULT 41,
                scratch_mask INTEGER NOT NULL DEFAULT 0,
                two_halves INTEGER NOT NULL DEFAULT 0,
                first_ticks INTEGER NOT NULL DEFAULT 0,
                rating_hash TEXT NOT NULL DEFAULT '',
                source_file_sha256 TEXT NOT NULL DEFAULT '',
                reading_version TEXT NOT NULL DEFAULT '',
                source_chart TEXT NOT NULL DEFAULT '',
                bms_md5 TEXT NOT NULL DEFAULT '',
                song TEXT
            );
            CREATE INDEX idx_charts_hash ON charts(chart_hash);
            CREATE INDEX idx_charts_map_set ON charts(map_set_id);
            CREATE INDEX idx_charts_mode_keys ON charts(mode, key_count, scratch_mask);
            CREATE INDEX idx_charts_source_file ON charts(source_file_sha256, source_chart);

            CREATE TABLE chart_notes (
                chart_hash TEXT NOT NULL PRIMARY KEY,
                notes_blob BLOB NOT NULL,
                scratch_mask INTEGER NOT NULL DEFAULT 0,
                two_halves INTEGER NOT NULL DEFAULT 0
            );


            CREATE TABLE chart_ratings (
                rating_key TEXT NOT NULL,
                chart_hash TEXT NOT NULL DEFAULT '',
                rate REAL NOT NULL,
                mode INTEGER NOT NULL DEFAULT 0,
                key_count INTEGER NOT NULL DEFAULT 41,
                calc_id TEXT NOT NULL DEFAULT 'typing',
                calc_version TEXT NOT NULL DEFAULT '',
                file_length INTEGER NOT NULL DEFAULT 0,
                write_ticks INTEGER NOT NULL DEFAULT 0,
                model_fingerprint TEXT NOT NULL,
                official_version TEXT NOT NULL,
                overall_difficulty REAL,
                tempo_bpm REAL,
                timing_hash TEXT NOT NULL DEFAULT '',
                rr REAL,
                rr_status INTEGER NOT NULL,
                sr REAL,
                failed INTEGER NOT NULL DEFAULT 0,
                updated_utc TEXT NOT NULL,
                PRIMARY KEY (rating_key, rate, mode, key_count, calc_id)
            );
            CREATE INDEX idx_chart_ratings_hash ON chart_ratings(chart_hash, rate);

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
                playback_rate REAL NOT NULL DEFAULT 1.0,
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
                official_rating_version TEXT NOT NULL DEFAULT ''
            );
            CREATE INDEX idx_plays_chart_score ON plays(chart_hash, score DESC);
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

            CREATE TABLE song_state (
                song_key TEXT NOT NULL PRIMARY KEY,
                title TEXT NOT NULL DEFAULT '',
                artist TEXT NOT NULL DEFAULT '',
                liked_at_utc TEXT,
                listen_count INTEGER NOT NULL DEFAULT 0,
                last_listened_utc TEXT
            );

            CREATE TABLE music_queue (
                position INTEGER NOT NULL PRIMARY KEY,
                song_key TEXT NOT NULL
            );

            CREATE TABLE music_state (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                current_song_key TEXT,
                position_ms REAL NOT NULL DEFAULT 0,
                shuffle INTEGER NOT NULL DEFAULT 0,
                repeat_mode INTEGER NOT NULL DEFAULT 0,
                speed REAL NOT NULL DEFAULT 1.0
            );
            """;
    }
}
