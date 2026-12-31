# Mania play rating

How OpenRT converts a Mania chart's difficulty breakdown and a play's accuracy percentage into an accuracy-scaled skillset performance rating.

In code: `OpenRT/Rating/MultiKey/VsrgPerformanceCalculator.cs`, `Version`

## 2026-12-31

- Changed: the first version with a date. Records the Mania play performance curve version in `plays.play_rating_version` beside every rated Mania play.
- Why: a date marks when the Mania play rating curve was settled so stored play ratings can be recalculated if the curve changes.
- Features: none
- Old data: plays rated under an earlier play rating version are recalculated on the next scan.
- Examples: OpenRT.Tests/Fixtures/Versions/mania-play-rating/2026-12-31/
- Change: #271
