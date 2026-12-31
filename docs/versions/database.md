# Database

The tables of `playdata.db` in the data folder: songs, ratings, plays, likes, listen counts and the music queue.

In code: `OpenRT/Storage/OpenRtDatabase.cs`, `CurrentSchemaVersion`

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
