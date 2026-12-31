# RhythmTyper Rhythm Score

How Rhythm Score (RS) converts a RhythmTyper chart's Rhythm Rating and a play's accuracy percentage into the play's performance rating.

In code: `OpenRT/Rating/RhythmScore.cs`, `Version`

## 2026-12-31

- Changed: the first version with a date. Records the Rhythm Score accuracy curve version in `plays.play_rating_version` beside every rated RhythmTyper play.
- Why: a date marks when the play rating curve was settled so stored play ratings can be recalculated if the curve changes.
- Features: none
- Old data: plays rated under an earlier play rating version are recalculated on the next scan.
- Examples: OpenRT.Tests/Fixtures/Versions/rhythm-score/2026-12-31/
- Change: #271
