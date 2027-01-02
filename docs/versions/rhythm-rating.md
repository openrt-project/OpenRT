# RhythmTyper Rhythm Rating

How Rhythm Rating (RR) evaluates the difficulty of a RhythmTyper chart at a playback rate from its notes, snaps, posture model, typing sections and fitted model file.

In code: `OpenRT/Rating/RhythmRating.cs`, `Version`

## 2027-01-01

- Changed: a skill is the average of its strain at every moment, weighted from the hardest down, instead of a sum over the peaks of 400 ms sections. Jack and ergonomics count by a square root instead of a logarithm (`responses` in the model file), and the weights are fitted again. A chart that is only typing rates about 12.3 higher, or less if it was at 0, because typing keeps its weight while the intercept rises: at 5.5 characters per second, 24.5 instead of 12.3.
- Why: where notes fell relative to the 400 ms grid changed with the playback speed, so a faster chart could rate lower. The logarithm flattened the hardest charts, so speeding one up added too little.
- Features: none
- Old data: cached chart ratings and play ratings made under an earlier version are recalculated automatically.
- Examples: OpenRT.Tests/Fixtures/Versions/rhythm-rating/2027-01-01/
- Change: #375

## 2026-12-31

- Changed: the first version with a date. Replaces the integer formula version (`1`) with a dated string used in `chart_ratings.calc_version`, `plays.chart_rating_version`, and `--write-map-ratings` formula tags.
- Why: a date marks when Rhythm Rating code was settled so cached chart ratings and stored play ratings recalculate automatically whenever the calculator changes.
- Features: none
- Old data: cached chart ratings and play ratings made under an earlier version are recalculated automatically.
- Examples: OpenRT.Tests/Fixtures/Versions/rhythm-rating/2026-12-31/
- Change: #271
