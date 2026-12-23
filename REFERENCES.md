# References

This page lists the external projects, games, and file formats that OpenRT draws design ideas from or interoperates with.

## Architectural and design inspiration

- [osu!](https://github.com/ppy/osu) and [osu!framework](https://github.com/ppy/osu-framework) by ppy: OpenRT's internal architecture follows patterns established by these projects, including decoupled gameplay clocks, bindable configuration and settings, draw-call render batching, and song-select search and filtering.
- [Etterna](https://github.com/etternagame/etterna): continuous millisecond accuracy curves, standardized Judge 4 score comparison, and local folder-based profile avatars.

## Format and compatibility interoperability

- [Rhythm Typer](https://rhythmtyper.net): OpenRT is an independent project and is not affiliated with Rhythm Typer. For player convenience and migration, OpenRT supports importing and interoperating with Rhythm Typer's external formats and compatibility features:
  - Chart archives (`.rtm`)
  - Skin packages (`.rts`)
  - Replay files (`.rtr`): the conversion is written, but the game cannot import a replay
  - Exported settings JSON import
  - Official and reference difficulty/performance rating compatibility
  - The settings names, theme colors and default values of the settings import follow its public source (MIT license): <https://github.com/andrewli336/RhythmTyper>
- [osu!mania](https://osu.ppy.sh/wiki/en/Client/File_formats/osu_%28file_format%29) (`.osu`, `.osz`): OpenRT imports and mounts mode-3 vertical scrolling charts, long notes, timing sections, and scroll-velocity points from `.osu` files and `.osz` archives.
- [StepMania](https://github.com/stepmania/stepmania) / [Etterna](https://github.com/etternagame/etterna) (`.sm`, `.ssc`): OpenRT imports and mounts vertical scrolling step charts, BPM changes, stops, scroll multipliers, holds, and mines from `.sm` and `.ssc` chart files.
- [Be-Music Source (BMS)](https://hitkey.nekokan.dyndns.info/cmds.htm) and [Po-Mu Source (PMS)](https://hitkey.nekokan.dyndns.info/cmds.htm) (`.bms`, `.bme`, `.bml`, `.pms`): OpenRT imports and mounts 5K+1, 7K+1, 10K+2, 14K+2, 9K, and 18K vertical scrolling charts, scratch channels, long notes, mines, BPM changes, and stops.

## Related documents

- [OpenRT file formats](docs/formats/README.md): specifications for OpenRT's own native package formats (`.ortm`, `.ortr`, `.orts`, `.ortb`) and their conversion rules.
- [Credits](CREDITS.md): Rhythm Typer, third-party libraries, native binaries, and font notices.
