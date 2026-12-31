# Rhythm Judge for RhythmTyper

How Rhythm Judge (levels R1 to R13, ruleset `4`) judges presses, hold releases, typing sections, pauses, score, accuracy and grades on the 41-key keyboard. [Replay format](../formats/ortr.md#rhythm-judge) describes the procedure.

In code: `OpenRT/Gameplay/Scoring/RhythmJudgeRules.cs`, `RhythmTyperVersion`

## 2026-12-31

- Changed: the first version with a date. Records Rhythm Judge for RhythmTyper as a dated rule version string in `.ortr` replays and `plays.rules_version` instead of the number `1`.
- Why: a date marks when judging rules were settled so re-judging never drifts silently and replays from unknown future rule versions keep their stored results instead of being re-judged.
- Features: none
- Old data: plays with an unknown rule version keep their stored results and are not re-judged or offered R7 or live rescoring.
- Examples: OpenRT.Tests/Fixtures/Versions/rhythm-judge-rhythmtyper/2026-12-31/
- Change: #271
