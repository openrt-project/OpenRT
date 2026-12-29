# Database

The tables of `playdata.db` in the data folder: songs, ratings, plays, likes, listen counts and the music queue.

In code: `OpenRT/Storage/OpenRtDatabase.cs`, `CurrentSchemaVersion`

## 2026-12-31

- Changed: the first version with a date. The tables are those that the number 8 had, with the number of rolls and two values beside the identity of a chart: the time of its first note, in place of an earlier identity, and a hash of what its rating reads and the identity leaves out. A play has both too, of the chart as it was played.
- Why: a date says when the tables were settled, and two branches cannot take the same number unseen.
- Features: none
- Old data: databases with the numbers 1 to 8, in `openrt.db`, are not read. The game leaves them where they are and says once that scores start again.
- Examples: OpenRT.Tests/Fixtures/Versions/database/2026-12-31/
- Change: #268
