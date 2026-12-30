# Replay format

How `.ortr` replay files store a play's inputs, judging windows, chart references, lane layout, and local profile identifier.

In code: `OpenRT/Formats/OrtrPackage.cs`, `Version`

## 2026-12-31.3

- Changed: playback speed is carried exclusively by `ratePermille` (key `12`), and writers never emit speed mod names in `mods` (key `11`).
- Why: replacing speed mods with a continuous session speed value keeps replay headers unambiguous across arbitrary speeds.
- Features: none
- Old data: replays written with `2026-12-31.2`, `2026-12-31`, older numbered versions (`[1, 0]`, `[1, 1]`, `[2, 0]`, `[2, 1]`), or unknown dated versions are refused without modifying or deleting the file on disk.
- Examples: OpenRT.Tests/Fixtures/Versions/replay/2026-12-31.3/
- Change: #338

## 2026-12-31.2

- Changed: `rulesVersion` (key `10`) is now a dated text string instead of an unsigned integer.
- Why: dated rule versions identify the exact judging rule revision per ruleset and prevent silently re-judging replays from unknown rules.
- Features: none
- Old data: replays written with `2026-12-31` (integer `rulesVersion`), older numbered versions (`[1, 0]`, `[1, 1]`, `[2, 0]`, `[2, 1]`), or unknown dated versions are refused without modifying or deleting the file on disk.
- Examples: OpenRT.Tests/Fixtures/Versions/replay/2026-12-31.2/
- Change: #271

## 2026-12-31

- Changed: the first version with a date. Replays now store a dated version string instead of `[major, minor]`, require both press and release windows for every ruleset, record the source chart file SHA-256, chart reading version, multi-chart selector, BMS MD5, both map-specified and played lane layouts, and a random local profile identifier instead of a player name, and drop the `.rtr` converter.
- Why: re-judging any stored replay must reproduce the live play across every ruleset and chart change without leaking a player name into replay files.
- Features: none
- Old data: replays written with older numbered versions (`[1, 0]`, `[1, 1]`, `[2, 0]`, `[2, 1]`) or unknown dated versions are refused without modifying or deleting the file on disk.
- Examples: OpenRT.Tests/Fixtures/Versions/replay/2026-12-31/
- Change: #270
