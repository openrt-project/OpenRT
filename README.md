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

## Documentation

- [File formats](docs/formats/README.md) -- native `.ortm`, `.ortr`, `.orts`, and `.ortb` package specifications and conversion rules
- [Testing](docs/testing.md) -- unit tests, visual snapshot comparisons, and performance runs
- [Contributing](CONTRIBUTING.md) -- branches, pull requests, versions, and how a release is made
- [Commit messages](docs/commits.md) -- Conventional Commits rules and local hook setup
- [References](REFERENCES.md) -- architectural inspiration and external format interoperability
- [Credits](CREDITS.md) -- Rhythm Typer, third-party libraries, native binaries, and font notices
