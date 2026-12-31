# Rhythm Judge for Mania

How Rhythm Judge (levels R1 to R13, ruleset `5`) judges presses, hold releases, rolls, mines, pauses, chart mods (including seeded Random lane ordering in [lane-randomization.md](lane-randomization.md)), score, accuracy and grades in Mania. [Replay format](../formats/ortr.md#rhythm-judge) describes the procedure.

In code: `OpenRT/Gameplay/Scoring/VsrgRhythmJudgeRuleset.cs`, `Version`

## 2026-12-31

- Changed: the first version with a date. Records Rhythm Judge for Mania as a dated rule version string in `.ortr` replays and `plays.rules_version` instead of the number `1`, locking seeded Random lane ordering alongside judging.
- Why: a date marks when judging rules were settled and binds lane randomization to the rule contract, since replays store only the Random seed.
- Features: none
- Old data: plays with an unknown rule version keep their stored results and are not re-judged or offered R7 or live rescoring.
- Examples: OpenRT.Tests/Fixtures/Versions/rhythm-judge-mania/2026-12-31/
- Change: #271
