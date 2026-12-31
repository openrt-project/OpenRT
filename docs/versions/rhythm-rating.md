# RhythmTyper Rhythm Rating

How Rhythm Rating (RR) evaluates the difficulty of a RhythmTyper chart at a playback rate from its notes, snaps, posture model, typing sections and fitted model file.

In code: `OpenRT/Rating/RhythmRating.cs`, `Version`

## 2026-12-31

- Changed: the first version with a date. Replaces the integer formula version (`1`) with a dated string used in `chart_ratings.calc_version`, `plays.chart_rating_version`, and `--write-map-ratings` formula tags.
- Why: a date marks when Rhythm Rating code was settled so cached chart ratings and stored play ratings recalculate automatically whenever the calculator changes.
- Features: none
- Old data: cached chart ratings and play ratings made under an earlier version are recalculated automatically.
- Examples: OpenRT.Tests/Fixtures/Versions/rhythm-rating/2026-12-31/
- Change: #271
