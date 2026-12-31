# RhythmTyper official rating

How OpenRT calculates official Rhythm Typer star ratings (SR) and performance points (pp) for RhythmTyper charts and plays.

In code: `OpenRT/Rating/Official/OfficialFormulas.cs`, `Version`

## 2026-12-31

- Changed: the first version with a date. Adds a dated version for OpenRT's port of the official Rhythm Typer star rating and pp formulas, stored in `chart_ratings.official_version` (paired with the upstream formula version) and `plays.official_rating_version`.
- Why: a date separates changes in OpenRT's implementation from upstream server formula versions and invalidates cached star ratings when either changes.
- Features: none
- Old data: cached star ratings from an earlier version are recalculated automatically.
- Examples: OpenRT.Tests/Fixtures/Versions/rhythmtyper-official-rating/2026-12-31/
- Change: #271
