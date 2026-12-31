# R7 evaluation

How any supported play from RhythmTyper or Mania is re-judged at Rhythm Judge R7 to produce the standardized score, accuracy, hit counts and grade used by ratings.

In code: `OpenRT/Storage/R7Evaluator.cs`, `Version`

## 2026-12-31

- Changed: the first version with a date. Replaces the integer R7 evaluator version (`4`) with a dated string stored in `plays.r7_version`, and refuses replays whose judging rule version or origin is unknown.
- Why: a date marks when standardized R7 scoring was settled so plays judged by an earlier version are re-evaluated automatically and unknown future rules are never mis-judged.
- Features: none
- Old data: plays with an earlier R7 version are re-evaluated on the next scan; plays with an unknown rule version receive no R7 result.
- Examples: OpenRT.Tests/Fixtures/Versions/r7-evaluation/2026-12-31/
- Change: #271
