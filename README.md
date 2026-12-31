<p align="center">
  <img src="OpenRT/Resources/Icons/openrt.svg" alt="OpenRT" width="96" height="96" />
</p>

<h1 align="center">OpenRT</h1>

<p align="center">
  OpenRT is a free, open-source rhythm game for Windows and Linux. It has two modes: <strong>Mania</strong>, a vertical scrolling rhythm game (VSRG) with 1 to 18 keys, and <strong>RhythmTyper</strong>, which uses your whole keyboard.
</p>

<p align="center">
  <a href="https://github.com/openrt-project/OpenRT/releases">Download</a> |
  <a href="#adding-songs">Adding songs</a> |
  <a href="https://discord.gg/B6KPx22cFG">Discord</a>
</p>

> **Alpha notice:** OpenRT is in early alpha, so features and saved data can still change or break. It is an independent project and is not affiliated with Rhythm Typer, osu!, StepMania, Etterna, or any other game.

## Download and first launch

Get the download for your computer from the [Releases page](https://github.com/openrt-project/OpenRT/releases). Unpack the download and run the game; no installer is needed.

| System | Download | Requirements |
| :--- | :--- | :--- |
| Windows (standard PC, 64-bit) | `OpenRT-win-x64.zip` | Windows 11 (Windows 10 may work) |
| Windows on ARM (e.g. Snapdragon) | `OpenRT-win-arm64.zip` | Windows 11 |
| Linux (standard PC, 64-bit) | `OpenRT-linux-x64.tar.gz` | 2022 or newer Linux system (e.g. Ubuntu 22.04, Debian 12, Fedora 36) |
| Linux on ARM (64-bit) | `OpenRT-linux-arm64.tar.gz` | 2022 or newer 64-bit Linux system |

macOS support is planned for the future, but is not available yet.

Alpha builds are not signed yet, so your operating system may warn you on first launch:

- **Windows:** Unpack the entire zip and open `OpenRT.exe`. If a blue warning window appears, choose **More info**, then **Run anyway**.
- **Linux:** Unpack the folder and open `OpenRT`.

## Adding songs

OpenRT does **not** include starter songs yet. Use your own songs (charts) from Rhythm Typer, osu!mania, StepMania, Etterna, or BMS/PMS, and add them in either of two ways:

1. **Drag and drop** `.rtm`, `.ortm`, or `.osz` files onto the OpenRT window, or drop a folder that has those files directly inside it (subfolders are skipped). The game imports them into `Beatmaps/` automatically. You can also copy chart files directly into `Beatmaps/`.
2. **Link existing song folders** without copying them: open **Settings -> Import -> Song folders** to add unpacked osu!mania, StepMania, Etterna, or BMS/PMS song folders. This works on Windows and on Linux desktops with a file picker (`zenity` or `kdialog`). For osu!lazer, turn on **osu!lazer library** in the same place to play its osu!mania songs directly (OpenRT finds it automatically, or lets you choose its data folder).

**Where your data is stored:** Charts, skins, replays, and settings stay inside the unpacked game folder, so you can move or back up your setup by copying it.

## Features

- **Mania and RhythmTyper:** Mania is a VSRG with any number of keys from 1 to 18, including Double Play (10K+2 and 14K+2). RhythmTyper uses your whole keyboard (up to 41 keys).
- **Chart support:** Plays charts from Rhythm Typer (`.rtm`), osu!mania (`.osu`, `.osz`), StepMania and Etterna (`.sm`, `.ssc`), BMS/PMS (`.bms`, `.bme`, `.bml`, `.pms`), and OpenRT's own `.ortm` format. Some charts do not play correctly yet: a few StepMania and Etterna charts drift out of time or do not load, and Rhythm Typer charts play without their own hit sounds.
- **Separate mode tracking:** Keeps separate profiles, difficulty ratings, and replays for RhythmTyper and each number of keys in Mania.
- **Custom judging:** Choose a judging style, create your own judging rules, and score finished plays again with different rules.
- **Custom skins:** Import Rhythm Typer skins (`.rts`) or create your own skins in the game.
- **Music screen:** Play your song library in the background while doing something else.

## Help, bugs, and community

During the alpha, GitHub issues and pull requests are limited to collaborators. To report bugs, ask for help, share skins or charts, or suggest ideas, join the [OpenRT Discord](https://discord.gg/B6KPx22cFG). Report a security problem [in private](SECURITY.md) instead.

---

## Linux menu entry and icon

The window identifies itself as `openrt`. Some Linux desktops show the game icon automatically; others need the `openrt.desktop` entry from the `share/` folder included in the Linux download. From the game folder:

```sh
mkdir -p ~/.local/share
cp -r share/. ~/.local/share/
```

Then set the `Exec=` line in `~/.local/share/applications/openrt.desktop` to the full path of `OpenRT` (in double quotes if it contains spaces), unless `OpenRT` is already on your `PATH`. A distribution package built with `dotnet publish OpenRT/OpenRT.csproj -r linux-x64 --self-contained` installs `share/` under `/usr` and places `OpenRT` on `PATH`.

## Build from source

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), then run from the repository root:

```sh
dotnet run --project OpenRT/OpenRT.csproj
```

To build and run the test suite:

```sh
dotnet build OpenRT.slnx
dotnet test OpenRT.slnx --no-build
```

## Documentation

- [File formats](docs/formats/README.md): native `.ortm`, `.ortr`, `.orts`, and `.ortb` package specifications and conversion rules
- [Testing](docs/testing.md): unit tests, visual snapshot comparisons, and performance runs
- [Words of the game](docs/texts.md): how texts are named, written, and checked
- [Contributing](CONTRIBUTING.md): branches, pull requests, versions, and releases
- [Commit messages](docs/commits.md): Conventional Commits rules and local hook setup
- [References](REFERENCES.md): architectural inspiration and external format interoperability
- [Credits](CREDITS.md): Rhythm Typer, third-party libraries, native binaries, and font notices

## About the name

The project began as an independent whole-keyboard rhythm game, and the name OpenRT was just short for "Open Rhythm Typer". Later, playing Etterna led to a fork of Etterna and a theme for it to try out a different look and broader changes; that was useful, though working inside an unfamiliar codebase built around Etterna's own direction only went so far. Returning to OpenRT came down to a straightforward thought: a keyboard rhythm game can hold a VSRG just as well as RhythmTyper, with room to grow beyond a single mode or key count. The scope widened, and the original name stayed, though it may still change one day; nobody knows what the future holds.

## License

OpenRT is open source under the [MIT License](LICENSE): you may use, change, and share the code as long as you keep the notice. The name OpenRT and its logo are not part of the license.

Bundled third-party components carry their own terms, listed in [CREDITS.md](CREDITS.md). The BASS audio library, for example, is free only for non-commercial use; release downloads include BASS and may not be sold.
