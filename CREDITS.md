# Credits

OpenRT is an independent game. It reads Rhythm Typer charts, skins, and settings so players can bring their setup with them, and it is not affiliated with Rhythm Typer.

For external projects, games, and formats referenced for design inspiration or interoperability, see [REFERENCES.md](REFERENCES.md) in the source code.

## Rhythm Typer

[Rhythm Typer](https://rhythmtyper.net) by Andrew Li is the free browser-based rhythm game that uses the whole keyboard. OpenRT's RhythmTyper mode is modeled on it and takes from it:

- the official star rating and performance formulas, ported to C#
- the way the rhythm of each note is found (its snaps)
- its letter grades, and how unfinished typing sections are judged
- the formats of its charts, skins and settings, which OpenRT can import

Its [source code](https://github.com/andrewli336/RhythmTyper) is public under the MIT license:

```text
MIT License

Copyright (c) 2025-2026 Andrew Li

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## osu! and osu!framework

OpenRT reads osu! maps the way [osu!](https://github.com/ppy/osu) by ppy Pty Ltd does. The measuring of a slider's
path and the generator that draws a spinner's column are ported from it and from
[osu!framework](https://github.com/ppy/osu-framework), under the MIT license. The first line below is that of osu!,
the second that of osu!framework:

```text
Copyright (c) 2025 ppy Pty Ltd <contact@ppy.sh>.
Copyright (c) 2024 ppy Pty Ltd <contact@ppy.sh>.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Libraries and assets

Each component keeps its own license. The notices and full license texts are in `THIRD-PARTY-NOTICES.txt`, which every download carries (in the source code: `OpenRT/Packaging`).

| Component | Used for |
|---|---|
| [Veldrid](https://github.com/veldrid/veldrid) | Graphics and windowing |
| [ManagedBass](https://github.com/ManagedBass/ManagedBass) | Calling BASS from C#, under the MIT license |
| [BASS](https://www.un4seen.com) and its add-ons, from the [osu!framework native libraries](https://github.com/ppy/osu-framework) | Audio playback. Free only for non-commercial use; whoever earns money with it needs a license from Un4seen |
| [FFmpeg](https://ffmpeg.org), from the same package | For background videos, not used yet, under the LGPL 2.1 or later |
| [SDL](https://www.libsdl.org), for Macs, Windows on ARM and the Linux downloads from [Silk.NET](https://github.com/dotnet/Silk.NET) | The window, keyboard and mouse |
| [ImageSharp, ImageSharp.Drawing and Fonts](https://github.com/SixLabors) by Six Labors | Drawing text, and reading JPEG pictures on Windows, under the Apache License 2.0 |
| [SkiaSharp](https://github.com/mono/SkiaSharp) and [Skia](https://skia.org) | Reading, resizing, blurring and writing pictures |
| [Newtonsoft.Json](https://www.newtonsoft.com/json) | Reading and writing JSON files |
| [System.Formats.Cbor](https://github.com/dotnet/runtime) | Reading and writing deterministic CBOR data in native package formats |
| [Microsoft.Data.Sqlite](https://github.com/dotnet/efcore) and [SQLite](https://www.sqlite.org) | Local chart, rating, and play database |
| [Realm](https://github.com/realm/realm-dotnet), with [MongoDB.Bson](https://github.com/mongodb/mongo-csharp-driver) and [re-linq](https://github.com/re-motion/Relinq) | Reading the song library of osu!lazer, under the Apache License 2.0 |
| [Jint](https://github.com/sebastienros/jint) and [Acornima](https://github.com/adams85/acornima) | Sandboxed JavaScript execution for `.ortb` storyboards |
| [Linguini](https://github.com/Ygg01/Linguini) | Reading the files the game's words are written in ([Project Fluent](https://projectfluent.org)) |
| [NUnit](https://nunit.org) | Tests |
| The osu! community | The sounds of a hit and of a finished typing section. They are part of the downloads, not of this repository |
| [osu!resources](https://github.com/ppy/osu-resources) by ppy Pty Ltd | The sounds of typing and of a combo break, under [CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/), also only in the downloads |
| [Interface Sounds](https://kenney.nl/assets/interface-sounds) by Kenney | The sound of buttons, under CC0, also only in the downloads |
| [Inter](https://github.com/rsms/inter) and [JetBrains Mono](https://github.com/JetBrains/JetBrainsMono) | Fonts, under the SIL Open Font License 1.1 (copies in `OpenRT/Resources/Fonts`) |
