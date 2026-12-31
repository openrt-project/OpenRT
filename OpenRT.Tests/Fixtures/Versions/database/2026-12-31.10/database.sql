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


CREATE TABLE rating_calculators (
    calc_key INTEGER PRIMARY KEY,
    calc_id TEXT NOT NULL,
    calc_version TEXT NOT NULL,
    revision INTEGER NOT NULL DEFAULT 0,
    engine TEXT NOT NULL,
    scale TEXT NOT NULL,
    decimals INTEGER NOT NULL DEFAULT 2,
    slots TEXT NOT NULL,
    model_sha256 TEXT NOT NULL,
    UNIQUE (calc_id, calc_version, revision)
) STRICT;

CREATE TABLE chart_ratings (
    calc_key INTEGER NOT NULL REFERENCES rating_calculators(calc_key),
    rating_key BLOB NOT NULL,
    main_blob BLOB NOT NULL,
    skill_blob BLOB,
    file_length INTEGER NOT NULL DEFAULT 0,
    write_ticks INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (calc_key, rating_key),
    CHECK (length(rating_key) IN (16, 32))
) STRICT, WITHOUT ROWID;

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

INSERT INTO chart_readers (reader_key, format, version, revision)
VALUES (1, 'ortm', '2026-12-31', 0);
INSERT INTO map_sets (id, set_key, source_path, source_kind, is_archive, file_length, write_ticks, song_name, artist_name, mapper, bpm, audio_file, reader_key)
VALUES (1, 'song-one', '/songs/one.ortm', 0, 1, 1234, 5678, 'First Song', 'Made-up Artist', 'Made-up Mapper', 174.5, 'audio.ogg', 1);
INSERT INTO charts (map_set_id, sort_order, chart_hash, name, overall_difficulty, star_rating, note_count, roll_count, mode, key_count, two_halves)
VALUES (1, 0, X'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa', 'Hard', 8.0, 4.25, 640, 0, 0, 41, 0), (1, 1, X'bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb', '4K Double', 8.5, 5.5, 1200, 7, 1, 8, 1);
INSERT INTO chart_state (chart_hash, audio_offset_ms)
VALUES (X'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa', 15);
INSERT INTO rating_calculators (calc_key, calc_id, calc_version, revision, engine, scale, decimals, slots, model_sha256)
VALUES (1, 'rhythm-typer', '2026-12-31', 0, 'rhythm-rating-csharp', 'rhythm-typer', 2, '["stream","jackspeed","chordstream","precision","ergonomics","displacement","stamina","typing"]', 'made-up'),
       (2, 'rhythm-typer-stars', '2026-12-31', 0, 'official-stars-csharp', 'rhythm-typer-stars', 2, '[]', 'made-up');
INSERT INTO chart_ratings (calc_key, rating_key, main_blob, skill_blob, file_length, write_ticks)
VALUES (1, X'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa11111111111111111111111111111111', X'0100000400000030d4', NULL, 1234, 5678),
       (2, X'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa11111111111111111111111111111111', X'01000004000000109a', NULL, 1234, 5678);
INSERT INTO plays (replay_path, replay_sha256, chart_hash, played_at_utc, ruleset, rules_version, score, accuracy, accuracy_e5, max_combo, grade,
    marvelous, perfect, great, good, bad, miss, overall_difficulty,
    r7_score, r7_accuracy, r7_accuracy_e5, r7_grade, r7_marvelous, r7_perfect, r7_great, r7_good, r7_bad, r7_miss,
    mode, key_count, scratch_mask, r7_version, rhythm_judge_level, halves, chart_rating_version, play_rating_version, official_rating_version,
    rating_calc_key, chart_rating, chart_skillsets)
VALUES ('Replays/2026-12/typing.ortr', '1111111111111111111111111111111111111111111111111111111111111111', 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa', '2026-12-20T10:00:00Z', 4, '2026-12-31', 912345, 97.25, 9725000, 320, 'S',
    200, 100, 15, 3, 1, 1, 8.0,
    901234, 96.5, 9650000, 'S', 190, 105, 18, 4, 2, 1,
    0, 41, 0, '2026-12-31', 9, 0, '2026-12-31', '2026-12-31', '',
    1, 1250, NULL),
    ('Replays/2026-12/double.ortr', '2222222222222222222222222222222222222222222222222222222222222222', 'bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb', '2026-12-21T10:00:00Z', 5, '2026-12-31', 845000, 94.75, 9475000, 210, 'A',
    150, 90, 20, 6, 2, 4, 8.5,
    0, 0.0, 0, '', 0, 0, 0, 0, 0, 0,
    1, 8, 0, '', NULL, 2, '', '', '',
    NULL, NULL, NULL);
INSERT INTO song_state (song_key, title, artist, liked_at_utc, listen_count, last_listened_utc)
VALUES ('song-one', 'First Song', 'Made-up Artist', '2026-12-20T11:00:00Z', 3, '2026-12-21T11:00:00Z');
INSERT INTO music_queue (position, song_key) VALUES (0, 'song-one');
INSERT INTO music_state (id, current_song_key, position_ms, shuffle, repeat_mode, speed) VALUES (1, 'song-one', 1500.0, 1, 1, 1.25);
PRAGMA user_version = 2026123110;
