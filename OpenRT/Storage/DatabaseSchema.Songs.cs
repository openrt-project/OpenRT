namespace OpenRT.Storage
{
    internal sealed partial record DatabaseSchema
    {
        // chart_readers registers per-format chart reader metadata (format, version, revision) so changing one format's
        // reader invalidates only sets of that format without forcing a full library re-read on new builds.
        //
        // Per-difficulty player state (such as local audio_offset_ms) lives in chart_state keyed by binary chart_hash
        // with no foreign key to charts so settings survive library re-imports and folder renames.
        //
        // stored_files is only there for songs of an osu!lazer library: for each file its name and its SHA-256, as
        // LazerSongFiles packs them. source_path is then osu!'s folder and osu!'s ID of the set, and write_ticks when it was added.
        internal const string SongsTablesSql = """
            CREATE TABLE chart_readers (
                reader_key INTEGER PRIMARY KEY,
                format TEXT NOT NULL,
                version TEXT NOT NULL,
                revision INTEGER NOT NULL DEFAULT 0,
                UNIQUE (format, version, revision)
            ) STRICT;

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
                converted_reader_key INTEGER REFERENCES chart_readers(reader_key),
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
                stamp INTEGER NOT NULL DEFAULT 0,
                reader_key INTEGER REFERENCES chart_readers(reader_key),
                audio_is_key_sound INTEGER NOT NULL DEFAULT 0,
                video_entry_name TEXT,
                stored_files BLOB
            );
            CREATE INDEX idx_map_sets_set_key ON map_sets(set_key);

            CREATE TABLE charts (
                map_set_id INTEGER NOT NULL REFERENCES map_sets(id) ON DELETE CASCADE,
                sort_order INTEGER NOT NULL DEFAULT 0,
                chart_hash BLOB NOT NULL DEFAULT X'',
                diff_id TEXT NOT NULL DEFAULT '',
                entry_name TEXT NOT NULL DEFAULT '',
                name TEXT NOT NULL DEFAULT '',
                overall_difficulty REAL NOT NULL,
                star_rating REAL NOT NULL DEFAULT 1.0,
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
                rating_hash BLOB NOT NULL DEFAULT X'',
                source_file_sha256 BLOB NOT NULL DEFAULT X'',
                source_chart TEXT NOT NULL DEFAULT '',
                bms_md5 BLOB NOT NULL DEFAULT X'',
                song TEXT,
                PRIMARY KEY (map_set_id, sort_order)
            ) WITHOUT ROWID;
            CREATE INDEX idx_charts_hash ON charts(chart_hash);

            CREATE TABLE chart_notes (
                chart_hash TEXT NOT NULL PRIMARY KEY,
                notes_blob BLOB NOT NULL,
                scratch_mask INTEGER NOT NULL DEFAULT 0,
                two_halves INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE chart_state (
                chart_hash BLOB NOT NULL PRIMARY KEY,
                audio_offset_ms INTEGER NOT NULL DEFAULT 0,
                CHECK (length(chart_hash) = 32)
            ) STRICT, WITHOUT ROWID;
            """;
    }
}
