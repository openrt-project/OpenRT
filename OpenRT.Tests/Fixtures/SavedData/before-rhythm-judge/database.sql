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
    date_added_ticks INTEGER NOT NULL DEFAULT 0
, state INTEGER NOT NULL DEFAULT 0, stamp TEXT NOT NULL DEFAULT '', read_by TEXT NOT NULL DEFAULT '', audio_is_key_sound INTEGER NOT NULL DEFAULT 0, video_entry_name TEXT);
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
    typing_section_count INTEGER NOT NULL DEFAULT 0,
    length_ticks INTEGER NOT NULL DEFAULT 0,
    mode INTEGER NOT NULL DEFAULT 0,
    key_count INTEGER NOT NULL DEFAULT 41,
    scratch_mask INTEGER NOT NULL DEFAULT 0
, earlier_chart_hash TEXT NOT NULL DEFAULT '');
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
    rr REAL,
    rr_status INTEGER NOT NULL,
    sr REAL,
    failed INTEGER NOT NULL DEFAULT 0,
    updated_utc TEXT NOT NULL,
    PRIMARY KEY (rating_key, rate, mode, key_count, calc_id)
);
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
    rules_version INTEGER NOT NULL DEFAULT 1,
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
    p7_score INTEGER NOT NULL DEFAULT 0,
    p7_accuracy REAL NOT NULL,
    p7_accuracy_e5 INTEGER NOT NULL DEFAULT 0,
    p7_grade TEXT NOT NULL DEFAULT '',
    p7_marvelous INTEGER NOT NULL,
    p7_perfect INTEGER NOT NULL,
    p7_great INTEGER NOT NULL,
    p7_good INTEGER NOT NULL,
    p7_bad INTEGER NOT NULL,
    p7_miss INTEGER NOT NULL,
    mode INTEGER NOT NULL DEFAULT 0,
    key_count INTEGER NOT NULL DEFAULT 41,
    scratch_mask INTEGER NOT NULL DEFAULT 0
, p7_version INTEGER NOT NULL DEFAULT 0, pulse_level INTEGER);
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
CREATE INDEX idx_map_sets_set_key ON map_sets(set_key);
CREATE INDEX idx_charts_hash ON charts(chart_hash);
CREATE INDEX idx_charts_map_set ON charts(map_set_id);
CREATE INDEX idx_charts_mode_keys ON charts(mode, key_count, scratch_mask);
CREATE INDEX idx_chart_ratings_hash ON chart_ratings(chart_hash, rate);
CREATE INDEX idx_plays_chart_score ON plays(chart_hash, score DESC);
CREATE INDEX idx_plays_chart_ruleset_keys_score ON plays(chart_hash, ruleset, key_count, score DESC);
CREATE INDEX idx_plays_chart_p7 ON plays(chart_hash, p7_score DESC, p7_accuracy_e5 DESC);
CREATE INDEX idx_plays_chart_p7_acc ON plays(chart_hash, p7_accuracy_e5 DESC, p7_miss ASC, p7_score DESC);
CREATE INDEX idx_plays_chart_std_rank ON plays(
    chart_hash,
    (CASE WHEN p7_grade != '' THEN p7_accuracy_e5 ELSE accuracy_e5 END) DESC,
    (CASE WHEN p7_grade != '' THEN p7_miss ELSE miss END) ASC,
    (CASE WHEN p7_grade != '' THEN p7_score ELSE score END) DESC,
    score DESC,
    played_at_utc DESC
);
INSERT INTO plays VALUES (1, 'Replays/2026-12/typing.ortr', '1111111111111111111111111111111111111111111111111111111111111111', 0, 0, 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa', NULL, NULL, 'Hard', 'Player', '2026-12-20T10:00:00Z', '0.1.0-alpha.1.dev', 0, 4, 1, 912345, 97.25, 9725000, 320, 'S', 200, 100, 15, 3, 1, 1, NULL, 7.0, NULL, 1.0, 1000, '', 0, 0, 0, NULL, 21.5, NULL, NULL, NULL, 901234, 96.5, 9650000, 'S', 190, 105, 18, 4, 2, 1, 0, 41, 0, 1, 9);
INSERT INTO plays VALUES (2, 'Replays/2026-12/four-keys.ortr', '2222222222222222222222222222222222222222222222222222222222222222', 0, 0, 'bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb', NULL, NULL, NULL, NULL, '2026-12-21T10:00:00Z', '0.1.0-alpha.1.dev', 0, 5, 1, 845000, 94.75, 9475000, 210, 'A', 150, 90, 20, 6, 2, 4, NULL, 8.0, NULL, 1.0, 1000, '', 0, 0, 0, NULL, NULL, NULL, NULL, NULL, 850000, 95.5, 9550000, 'S', 155, 90, 17, 5, 1, 4, 1, 4, 0, 1, 11);
PRAGMA user_version = 6;
