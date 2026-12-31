# Mania baseline difficulty

How OpenRT's baseline Mania difficulty calculator (`vsrg-baseline`) computes density, peak notes per second, hold/mine/chord ratios and overall difficulty across 1 to 18 keys.

In code: `OpenRT/Rating/VsrgBaselineRatingCalculator.cs`, `DefaultCalcVersion`

## 2026-12-31

- Changed: the first version with a date. Replaces the numbered calculator version (`"3"`) with a dated string stored in `chart_ratings.calc_version`.
- Why: a date marks when the baseline Mania difficulty formula was settled so cached rows invalidate cleanly on any change.
- Features: none
- Old data: cached baseline ratings made under an earlier version are recalculated automatically.
- Examples: OpenRT.Tests/Fixtures/Versions/mania-baseline-difficulty/2026-12-31/
- Change: #271
