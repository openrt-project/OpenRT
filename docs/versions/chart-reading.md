# Chart reading

How chart files (`.rtm.json`, `.osu`, `.sm`, `.ssc`, `.bms`, `.bme`, `.bml`, `.pms`) are read into notes and timing.

In code: `OpenRT/Formats/ChartReading.cs`, `Version`

## 2026-12-31

- Changed: the first version with a date. Every read chart keeps the SHA-256 of its source chart file, the reading version that turned it into notes, and (for multi-chart `.sm` and `.ssc` files) the chart's selector inside that file.
- Why: when a build reads the same chart file into different notes, earlier plays stay listed beside the chart instead of disappearing.
- Features: none
- Old data: plays and `.ortm` packages written before this version carry no source file hash or reading version and continue to match by chart identity alone.
- Examples: OpenRT.Tests/Fixtures/Versions/chart-reading/2026-12-31/
- Change: #243
