# RhythmTyper Rhythm Score

How Rhythm Score (RS) converts a RhythmTyper chart's Rhythm Rating and a play's accuracy percentage into the play's performance rating.

In code: `OpenRT/Rating/RhythmScore.cs`, `Version`

## 2027-01-01

- Changed: the share of the Rhythm Rating a play earns follows the log-odds of its accuracy, `ln(a / (100 - a))`. It is 1 at 95%, loses 0.30 per unit below and gains evenly above, up to 1.30 at 99.5%, where it stays. From 80% to 90% it fades in from 0.
- Why: the old curve gave little for 96% to 98% and much for the last percent, so a clean play of an easier chart beat a good play of a harder or faster one.
- Features: none
- Old data: plays rated under an earlier play rating version are recalculated on the next scan.
- Examples: OpenRT.Tests/Fixtures/Versions/rhythm-score/2027-01-01/
- Change: #375

## 2026-12-31

- Changed: the first version with a date. Records the Rhythm Score accuracy curve version in `plays.play_rating_version` beside every rated RhythmTyper play.
- Why: a date marks when the play rating curve was settled so stored play ratings can be recalculated if the curve changes.
- Features: none
- Old data: plays rated under an earlier play rating version are recalculated on the next scan.
- Examples: OpenRT.Tests/Fixtures/Versions/rhythm-score/2026-12-31/
- Change: #271
