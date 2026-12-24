# OpenRT

OpenRT is a rhythm game for Windows, Linux and Macs. Type along to a song on the keyboard, or play falling notes with 1 to 18 keys.

- Plays songs from Rhythm Typer, osu!mania, StepMania, Etterna, BMS and PMS, and has formats of its own.
- Keeps a profile, difficulty ratings and replays for each mode.
- Lets you choose the rules you are judged by, score finished plays again with rules of your own, and make your own skins.
- Has a Music screen that plays your songs while you do something else.

OpenRT is in its alpha: things can still change or break. It is an independent project and not affiliated with any of these games.

## Download

Get the newest version from the [Releases page](https://github.com/openrt-project/OpenRT/releases). There is nothing to install.

| Your computer | File | Needs |
| :--- | :--- | :--- |
| Windows | `OpenRT-win-x64.zip` | Windows 11; Windows 10 may work |
| Windows on ARM | `OpenRT-win-arm64.zip` | Windows 11 |
| Linux | `OpenRT-linux-x64.tar.gz` | A system from 2022 or later, such as Ubuntu 22.04 or Debian 12 |
| Linux on ARM | `OpenRT-linux-arm64.tar.gz` | The same, with a 64-bit processor |
| Mac with an Apple processor | `OpenRT-mac-apple.zip` | macOS 15 or later; 12 to 14 may work |
| Mac with an Intel processor | `OpenRT-mac-intel.zip` | The same |

Unpack the file and open `OpenRT`. Windows and Macs warn about it the first time, because it is not signed yet; each release explains how to open it anyway.

On Windows and Linux everything you add stays in the folder of the game, so you can move it or copy it as a backup. On a Mac it is in `~/Library/Application Support/OpenRT`.

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). From the repository root, start the game with

```sh
dotnet run --project OpenRT/OpenRT.csproj
```

and build and test everything with

```sh
dotnet build OpenRT.slnx
dotnet test OpenRT.slnx --no-build
```

## Linux menu entry and icon

The window is named `openrt`, and a Linux desktop takes its taskbar icon from the `openrt.desktop` file. Some desktops show the game's picture without it; others show a generic one until it is installed. The Linux download holds the file and its icons in `share/`. From the folder of the game:

```sh
mkdir -p ~/.local/share
cp -r share/. ~/.local/share/
```

Then set the `Exec=` line of `~/.local/share/applications/openrt.desktop` to the full path of `OpenRT`, in double quotes if it contains spaces, unless it is on your `PATH`. A package for a Linux distribution comes from a plain `dotnet publish OpenRT/OpenRT.csproj -r linux-x64 --self-contained`; it installs `share/` under `/usr` and puts `OpenRT` on the `PATH`.

## Documentation

- [File formats](docs/formats/README.md) -- native `.ortm`, `.ortr`, `.orts`, and `.ortb` package specifications and conversion rules
- [Testing](docs/testing.md) -- unit tests, visual snapshot comparisons, and performance runs
- [Contributing](CONTRIBUTING.md) -- branches, pull requests, versions, and how a release is made
- [Commit messages](docs/commits.md) -- Conventional Commits rules and local hook setup
- [References](REFERENCES.md) -- architectural inspiration and external format interoperability
- [Credits](CREDITS.md) -- Rhythm Typer, third-party libraries, native binaries, and font notices

## License

OpenRT is open source under the [MIT license](LICENSE): you can use, change and share it, as long as you keep the notice. The name OpenRT and its logo are not part of the license.

Some parts have terms of their own, listed in the [credits](CREDITS.md). The audio library BASS, for example, is free only for non-commercial use. The downloads contain such parts, so they may not be sold.
