# Packed rating blobs

Binary encoding of `chart_ratings.main_blob`, `chart_ratings.skill_blob`, and `plays.chart_skillsets` ([specification](../formats/rating-blob.md)).

In code: `OpenRT/Rating/RatingBlobCodec.cs`, `Version`

## 2026-12-31

- Changed: initial layout 1 packed codec for 0.50x to 2.00x chart difficulty columns, per-slot skillset columns, and per-play skillset varint snapshots.
- Why: storing all 31 speeds and calculator-defined slots in compact Golomb-Rice columns replaces per-rate SQLite rows and JSON skillset strings.
- Features: none
- Old data: earlier databases stored one row per speed without binary blobs; upgrading to database 2026-12-31.8 clears cached chart ratings to recompute as packed blobs.
- Examples: OpenRT.Tests/Fixtures/Versions/rating-blob/2026-12-31/
- Change: #337
