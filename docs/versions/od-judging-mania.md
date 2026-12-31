# OD judging for Mania

How timed OD judging (ruleset `3`) judges Mania taps, holds with 1.5x release windows, rolls, mines, chart mods (including seeded Random lane ordering in [lane-randomization.md](lane-randomization.md)), weighted discrete accuracy, score and grades.

In code: `OpenRT/Gameplay/Scoring/VsrgTimedOdRuleset.cs`, `Version`

## 2026-12-31

- Changed: the first version with a date. Records Mania timed OD judging as a dated rule version string in `.ortr` replays and `plays.rules_version` instead of the number `1`, locking seeded Random lane ordering alongside judging.
- Why: a date marks when judging rules were settled and keeps re-judged replays reproducing live play even when Random is active.
- Features: none
- Old data: plays with an unknown rule version keep their stored results and are not re-judged or offered R7 or live rescoring.
- Examples: OpenRT.Tests/Fixtures/Versions/od-judging-mania/2026-12-31/
- Change: #271
