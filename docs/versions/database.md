# Database

The tables of `playdata.db` in the data folder: songs, ratings, plays, likes, listen counts and the music queue.

In code: `OpenRT/Storage/OpenRtDatabase.cs`, `CurrentSchemaVersion`

## 2026-12-31.10

- Changed: adds `chart_state` (`STRICT, WITHOUT ROWID`) keyed by 32-byte binary `chart_hash` with `audio_offset_ms`.
- Why: keeping per-difficulty local audio offsets in a table keyed by binary `chart_hash` without a foreign key to `charts` preserves saved offsets across library re-imports and folder renames.
- Features: none
- Old data: databases of 2026-12-31.9 are upgraded in place after a backup copy; existing songs, charts, ratings, plays, song states and music queue keep their rows, and `chart_state` starts empty.
- Examples: OpenRT.Tests/Fixtures/Versions/database/2026-12-31.10/
- Change: #345

## 2026-12-31.9

- Changed: `plays` drops `playback_rate`, keeps `rate_permille` as its sole playback speed column, and adds `idx_plays_chart_rate_score` and `idx_plays_chart_rhythm_score`.
- Why: storing playback speed once as an integer permille value removes duplicate speed columns, and indexing `(chart_hash, rate_permille, score DESC)` and `(chart_hash, rhythm_score DESC, played_at_utc DESC)` supports per-speed and all-speeds score listings.
- Features: none
- Old data: databases of 2026-12-31.8 are upgraded in place after a backup copy; existing songs, charts, ratings, plays, song states and music queue keep their rows, `plays.playback_rate` is dropped while preserving `rate_permille` and rating snapshots, and the two speed and Rhythm Score indexes are created.
- Examples: OpenRT.Tests/Fixtures/Versions/database/2026-12-31.9/
- Change: #338

## 2026-12-31.8

- Changed: adds `chart_readers` (`format`, `version`, `revision`) and `rating_calculators` (`STRICT`), replaces `map_sets.read_by` with `reader_key`, adds `map_sets.converted_reader_key`, changes `map_sets.stamp` to a 64-bit integer, rebuilds `charts` as `WITHOUT ROWID` keyed by `(map_set_id, sort_order)` with binary `BLOB` hashes (`chart_hash`, `rating_hash`, `source_file_sha256`, `bms_md5`) and without `id`, `star_rating_nc`, `star_rating_ht`, `reading_version` or redundant indexes, replaces `chart_ratings` with a `STRICT, WITHOUT ROWID` packed-blob table keyed by `(calc_key, rating_key)`, and adds `rating_calc_key`, `chart_rating` and `chart_skillsets` to `plays`.
- Why: tracking per-format chart readers and binary chart hashes avoids rereading unchanged songs across builds and shrinks library storage, packing 31-speed chart ratings and calculator metadata scales to large libraries, and snapshotting per-play ratings and skillsets keeps profile breakdowns intact after charts are deleted.
- Features: none
- Old data: databases of 2026-12-31.7 are upgraded in place after a backup copy; existing songs, charts, plays, song states and music queue keep their rows, cached per-rate chart ratings are cleared to recompute as packed blobs, and song reader keys start unset until the next library scan.
- Examples: OpenRT.Tests/Fixtures/Versions/database/2026-12-31.8/
- Change: #337

## 2026-12-31.7

- Changed: `charts` adds `song`.
- Why: a difficulty can have a song of its own with its audio, preview point, title, artist, tempo and video, stored as JSON only on charts that differ from their set.
- Features: none
- Old data: databases of 2026-12-31.6 are upgraded in place after a backup copy; existing charts keep their rows with `NULL` in `song`.
- Examples: OpenRT.Tests/Fixtures/Versions/database/2026-12-31.7/
- Change: #23

## 2026-12-31.6

- Changed: `map_sets` adds `stored_files`.
- Why: a song of an osu!lazer library has neither a folder nor an archive, so the names and hashes of its files are kept with it.
- Features: none
- Old data: databases of 2026-12-31.5 are upgraded in place after a backup copy; existing songs keep their rows with `NULL` in `stored_files`.
- Examples: OpenRT.Tests/Fixtures/Versions/database/2026-12-31.6/
- Change: #10

## 2026-12-31.5

- Changed: `chart_ratings` adds `overall_difficulty`, `tempo_bpm` and `timing_hash`; `plays` changes `rules_version` and `r7_version` to text and adds `chart_rating_version`, `play_rating_version` and `official_rating_version`.
- Why: storing dated rule and rating versions on plays and rating inputs on cached chart ratings detects stale ratings and keeps plays under unknown rules untouched.
- Features: none
- Old data: databases of 2026-12-31.4 are upgraded in place after a backup copy; existing charts, ratings and plays keep their rows with empty defaults for the added columns and refreshed text version fields.
- Examples: OpenRT.Tests/Fixtures/Versions/database/2026-12-31.5/
- Change: #271

## 2026-12-31.4

- Changed: `charts` adds `bms_md5`, and `plays` adds `bms_md5` and `profile_id`.
- Why: storing BMS MD5 hashes and local profile identifiers lets replays stay self-contained without embedding player names.
- Features: none
- Old data: databases of 2026-12-31.3 are upgraded in place after a backup copy; existing charts and plays keep their rows with empty defaults for the added columns.
- Examples: OpenRT.Tests/Fixtures/Versions/database/2026-12-31.4/
- Change: #270

## 2026-12-31.3

- Changed: `charts` and `plays` add `source_file_sha256`, `reading_version` and `source_chart` with source-file indexes, and `chart_notes` stores compressed canonical notes once per chart identity.
- Why: keeping the source file identity and canonical notes preserves scores and replays when a later build reads the same chart file differently.
- Features: none
- Old data: databases of 2026-12-31.2 are upgraded in place after a backup copy; existing charts and plays keep their rows with empty defaults for the added columns and an empty `chart_notes` table.
- Examples: OpenRT.Tests/Fixtures/Versions/database/2026-12-31.3/
- Change: #243

## 2026-12-31.2

- Changed: `charts` adds `roll_count`, `first_ticks` and `rating_hash` and drops `earlier_chart_hash`; `plays` adds `first_ticks` and `rating_hash`.
- Why: charts are identified from their notes, rolls are counted beside other note kinds, and charts and plays keep the time of the first note and the rating hash beside the identity.
- Features: none
- Old data: databases of 2026-12-31 are upgraded in place after a backup copy; existing charts and plays keep their rows with defaults for the added columns.
- Examples: OpenRT.Tests/Fixtures/Versions/database/2026-12-31.2/
- Change: #269

## 2026-12-31

- Changed: the first version with a date. The tables are those that the number 8 had.
- Why: a date says when the tables were settled, and two branches cannot take the same number unseen.
- Features: none
- Old data: databases with the numbers 1 to 8, in `openrt.db`, are not read. The game leaves them where they are and says once that scores start again.
- Examples: OpenRT.Tests/Fixtures/Versions/database/2026-12-31/
- Change: #268
