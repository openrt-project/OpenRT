# Mania difficulty

How OpenRT's multi-key difficulty calculator (`vsrg-multikey`) rates Mania charts across 1 to 18 keys (including scratch lanes and Double Play layouts) into overall difficulty and per-skillset ratings.

In code: `OpenRT/Rating/MultiKey/MultiKeyRatingCalculator.cs`, `DefaultCalcVersion`

## 2026-12-31

- Changed: the first version with a date. Replaces the numbered calculator version (`"3"`) with a dated string stored in `chart_ratings.calc_version` and `plays.chart_rating_version`.
- Why: a date marks when Mania difficulty calculation was settled so cached chart ratings and stored play ratings recalculate whenever the model changes.
- Features: none
- Old data: cached Mania chart ratings and play ratings made under an earlier version are recalculated automatically.
- Examples: OpenRT.Tests/Fixtures/Versions/mania-difficulty/2026-12-31/
- Change: #271
