# Etterna J4 to J9 judging

How Etterna J4 to J9 hit windows and Mania continuous judging (ruleset `2`) judge taps, holds, rolls, mines, chart mods (including seeded Random lane ordering in [lane-randomization.md](lane-randomization.md)), continuous Gaussian accuracy, score and grades.

In code: `OpenRT/Gameplay/Scoring/VsrgContinuousRuleset.cs`, `Version`

## 2026-12-31

- Changed: the first version with a date. Records Etterna J4 to J9 judging as a dated rule version string in `.ortr` replays and `plays.rules_version` instead of the number `1`, locking J4 to J9 windows and seeded Random lane ordering alongside judging.
- Why: a date marks when judging rules were settled so re-judging stays deterministic and plays with unknown rule versions keep their stored results.
- Features: none
- Old data: plays with an unknown rule version keep their stored results and are not re-judged or offered R7 or live rescoring.
- Examples: OpenRT.Tests/Fixtures/Versions/etterna-judging/2026-12-31/
- Change: #271
