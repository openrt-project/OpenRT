# OD judging for RhythmTyper

How OpenRT OD judging (and J4 to J9 window-scaled plays under ruleset `0`) judges presses, hold releases, typing sections, pauses, continuous Gaussian accuracy, score and grades in RhythmTyper. [Replay format](../formats/ortr.md#re-judging) describes the procedure.

In code: `OpenRT/Gameplay/Scoring/TickJudge.cs`, `OpenRtRulesVersion`

## 2026-12-31

- Changed: the first version with a date. Records RhythmTyper OD judging as a dated rule version string in `.ortr` replays and `plays.rules_version` instead of the number `1`.
- Why: a date marks when judging rules were settled so re-judging stays deterministic and plays with unknown rule versions keep their stored results.
- Features: none
- Old data: plays with an unknown rule version keep their stored results and are not re-judged or offered R7 or live rescoring.
- Examples: OpenRT.Tests/Fixtures/Versions/od-judging-rhythmtyper/2026-12-31/
- Change: #271
