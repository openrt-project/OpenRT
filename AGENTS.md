# OpenRT -- Repository Guide for Agents

OpenRT is a standalone .NET 10 rhythm game built on Veldrid for graphics and
windowing and BASS (via ManagedBass) for low-latency audio playback. It supports
`RhythmTyper` typing gameplay and vertical-scrolling gameplay (`4K`, `7K`,
`7K+1`, and N-key modes), defines native compact package formats (`.ortm`,
`.ortr`, `.orts`, `.ortb`), and interoperates with external chart, skin, and
replay formats (`REFERENCES.md`).

This file is the repository guide for coding agents; `CLAUDE.md` and `GEMINI.md`
import it via `@AGENTS.md`. It holds only what an agent must not miss. The full
rules are in [CONTRIBUTING.md](CONTRIBUTING.md), and commit messages in
[docs/commits.md](docs/commits.md). Read both before committing or opening a pull
request.

## 1. Repository Layout

- `OpenRT/` -- Main .NET 10 executable project (`OpenRT.csproj`, `Game.cs`,
  `Program.cs`) organized by subsystem:
  - `Audio/` and `Timing/` -- ManagedBass audio playback, silent device support,
    and decoupled gameplay clocks.
  - `Beatmaps/` and `Formats/` -- Chart models, external importers (Rhythm Typer
    `.rtm`/`.rtr`/`.rts`, osu!mania `.osu`/`.osz`, StepMania/Etterna `.sm`/`.ssc`,
    BMS/PMS), and native `.ortm`/`.ortr`/`.orts`/`.ortb` packages.
  - `Configuration/` -- Bindable user settings, mode-scoped vertical-scrolling
    overrides, and external song folder management.
  - `Gameplay/` -- Typing and vertical-scrolling gameplay engines, built-in and
    custom judging rulesets (Etterna `J4`–`J9`, osu!mania `OD 0–10`,
    `RhythmTyper`, custom rulesets), mods, and autoplay.
  - `Graphics/`, `UI/`, `Skinning/`, `Storyboards/`, `Input/`, `Framework/`,
    `Threading/` -- Veldrid rendering, Song Select, Ruleset Manager/Editor,
    skins, storyboards, input handling, and UI framework.
  - `Rating/` and `Storage/` -- Deterministic difficulty rating, SQLite local
    library/score/rating caches, replay recording/rescoring, and avatars.
  - `Snapshots/`, `Packaging/`, `Resources/`, `Properties/` -- Visual snapshot
    harness, portable release packaging, shipped fonts, default UI skin, and
    interface audit rules.
- `OpenRT.Tests/` -- NUnit automated test suite (unit, property, storage,
  format, ruleset, and headless UI/rendering tests).
- `docs/` -- Testing (`docs/testing.md`), commit rules (`docs/commits.md`), and
  native format specifications (`docs/formats/`).
- `native/` -- Builds of native libraries from their source: `ffmpeg/`, for the
  background videos of songs (`native/ffmpeg/README.md`).
- `scripts/` -- Zero-dependency Node 22 scripts with `node:test` suites: the
  governance checker, the summary of a test run, the default sounds, the start
  test and the releases.
- `.github/` -- The checks (`ci.yml` and `mac.yml` for the tests, with their
  shared steps in `actions/test/`, and `rules.yml` for the repository rules, all
  named `Checks`), downloads and releases (`downloads.yml`, `release.yml`),
  structured issue forms (`.github/ISSUE_TEMPLATE/`), and pull request template.
- `.husky/` -- Local `commit-msg` hook running `commitlint`.

## 2. Checks

Before each commit, from the repository root (`npm ci` once per clone or
worktree):

```sh
dotnet build OpenRT.slnx
dotnet test OpenRT.slnx --no-build
npm run lint:commits -- --from origin/main --to HEAD
npm run test:governance && npm run check:governance
```

Before a push or a pull request, run the full gate in `CONTRIBUTING.md`
("Checks"). A change that can alter a screen also needs visual snapshot
comparisons, and one in scrolling, search or dense-chart drawing needs
benchmarks (`docs/testing.md`).

## 3. Code Rules

`CONTRIBUTING.md` ("Code rules", "Privacy") has each in full.

- Gameplay timing does not depend on the frame rate; replays and live rescoring
  stay bit-exact.
- Typing and each falling-note key count never share charts, scores, ratings or
  settings.
- Saved data and native packages stay readable or are migrated; a format change
  is described under `docs/formats/`.
- Players never see `ERR_*` codes or internal terms.
- Windows and Linux both work.
- Every control works by mouse and by key, and a test uses both.
- Write as if everything were public, issues and pull requests included: never how
  our servers and storage work inside or are protected.
- No secrets, personal paths, real personal data, copyrighted songs, chart
  libraries, audio assets or `.local/` baselines in the repository.
- GitHub Actions stay pinned to commit SHAs.

## 4. Git And Pull Requests

- Branch from `main` as `<type>/<plain-slug>`; never commit to `main`, `master`
  or `release/X.Y`.
- Every pull request closes an issue of its own (`Closes #N`); `Part of #N` alone
  is refused. Bigger work waits until a maintainer agrees in the issue.
- One commit is one change that builds and passes its tests, with code, tests and
  docs together; never one per file. Subject `type(scope): summary`, at most 50
  characters.
- Stage only paths you wrote, by name. Never `git add .` or `git add -A`.
- No AI attribution anywhere: no `Co-Authored-By`, vendor `noreply@`,
  "Generated by" or "Generated with".
- Fill in all of `.github/PULL_REQUEST_TEMPLATE.md`; the `Rules` check rejects a
  blank or half-filled one.
- Repository rules, templates and CI change in their own pull request, without
  game code.
- Never merge while `main` is red, except the fix (a wrong commit message on
  `main` alone does not block). A check that passed only on a repeat is not green.

## 5. Versions And Changelog

- A change players can notice gets one plain sentence under `## [Unreleased]` in
  `CHANGELOG.md`, and `<Version>` in `OpenRT/OpenRT.csproj` ends in `.dev`
  (`0.1.0-alpha.1.dev` after `0.1.0-alpha.1`). Update `GameVersionTests` when
  `<Version>` changes.
- Otherwise leave both files alone. Releases are `-alpha.N`, `-beta.N`, `X.Y.Z`.
- Releases, tags and urgent fixes are in `CONTRIBUTING.md`
  ("Versions and changelog").
