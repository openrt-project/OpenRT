# OpenRT

OpenRT is a standalone .NET 10 rhythm typing game built on Veldrid for graphics and windowing and BASS (via ManagedBass) for low-latency audio playback.

It defines compact native package formats (`.ortm`, `.ortr`, `.orts`, `.ortb`) and supports importing existing Rhythm Typer charts, skins, and settings. OpenRT is an independent project and is not affiliated with Rhythm Typer.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

## Build and test

Run commands from the repository root:

```sh
dotnet build OpenRT.slnx
dotnet test OpenRT.slnx --no-build
```

To launch the game from source:

```sh
dotnet run --project OpenRT/OpenRT.csproj
```

## Linux menu entry and icon

The window is named `openrt`, and a Linux desktop takes its taskbar icon from the `openrt.desktop` file. Some desktops show the game's picture without it; others show a generic one until it is installed. A Linux publish holds the file and its icons in `share/`:

```sh
dotnet publish OpenRT/OpenRT.csproj -c Release -r linux-x64 --self-contained -o dist/OpenRT-linux-x64
mkdir -p ~/.local/share
cp -r dist/OpenRT-linux-x64/share/. ~/.local/share/
```

Then set the `Exec=` line of `~/.local/share/applications/openrt.desktop` to the full path of `OpenRT`, in double quotes if it contains spaces, unless it is on your `PATH`. A package installs `share/` under `/usr` and puts `OpenRT` on the `PATH`.

## Documentation

- [File formats](docs/formats/README.md) -- native `.ortm`, `.ortr`, `.orts`, and `.ortb` package specifications and conversion rules
- [Testing](docs/testing.md) -- unit tests, visual snapshot comparisons, and performance runs
- [Contributing](CONTRIBUTING.md) -- branches, pull requests, versions, and how a release is made
- [Commit messages](docs/commits.md) -- Conventional Commits rules and local hook setup
- [References](REFERENCES.md) -- architectural inspiration and external format interoperability
- [Credits](CREDITS.md) -- Rhythm Typer, third-party libraries, native binaries, and font notices
