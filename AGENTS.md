# OpenRT: Repository Guide for Agents

OpenRT is a standalone .NET 10 keyboard rhythm game built on Veldrid (graphics and
windowing) and BASS via ManagedBass (low-latency audio). It supports **RhythmTyper**
(timed notes on a 41-position on-screen keyboard, with optional typing sections) and
**Mania** (1-18 keys, e.g. `4K`, `5K+1`, `7K`, `7K+1`, `9K`, `10K+2`, `14K+2`, `18K`,
including scratch columns and Double Play), defines native compact package formats
(`.ortm`, `.ortr`, `.orts`, `.ortb`), and interoperates with external chart, skin, and
replay formats ([REFERENCES.md](REFERENCES.md)).

`CLAUDE.md` and `GEMINI.md` import this file via `@AGENTS.md`. Read `CONTRIBUTING.md`
and `docs/commits.md` before committing. This file holds only what agents and
contributors must not miss; full policy and procedures live in:

- [CONTRIBUTING.md](CONTRIBUTING.md): workflow, branches, PRs, code rules, releases
- [docs/commits.md](docs/commits.md): Conventional Commits format and local hooks
- [docs/testing.md](docs/testing.md): unit tests, visual snapshots, and benchmarks
- [docs/formats/README.md](docs/formats/README.md): native package specs and conversion
- [docs/versions/README.md](docs/versions/README.md): dated versions of formats and rules
- [docs/texts.md](docs/texts.md): the game's words, how to add one and how they are checked

## 1. Repository Layout

- `OpenRT/`: Main .NET 10 executable (`OpenRT.csproj`, `Game.cs`, `Program.cs`):
  - `Audio/`, `Timing/`: ManagedBass audio, silent device support, decoupled clocks.
  - `Beatmaps/`, `Formats/`: Chart models, external song folders (`ChartLibrary.cs`),
    external importers (Rhythm Typer `.rtm`/`.rts`, `.rtr` conversion, osu!mania
    `.osu`/`.osz`, StepMania/Etterna `.sm`/`.ssc`, BMS/PMS), and native
    `.ortm`/`.ortr`/`.orts`/`.ortb` packages.
  - `Library/`: Song discovery, indexing, and external sources (`SongFiles.cs`,
    `SongLibrary.cs`, `SongSources.cs`).
  - `Configuration/`: Bindable settings and per-keymode Mania overrides.
  - `Gameplay/`: RhythmTyper and Mania engines, judging rulesets (Rhythm
    Judge (`RhythmJudgeRules`, `R1`-`R13`, default `R7`), Etterna `J4`-`J9`, osu!mania
    `OD 0-10`, `RhythmTyper`, custom rulesets), mods, and autoplay.
  - `Graphics/`, `UI/`, `Skinning/`, `Storyboards/`, `Input/`, `Framework/`,
    `Threading/`: Veldrid rendering, screens, Ruleset Editor, skins, storyboards, input.
  - `Texts/`, `Resources/Texts/`, `Localization/`: Every word players read, in Fluent files; no
    screen writes its words in code.
  - `Rating/`, `Storage/`: Deterministic difficulty rating, SQLite library/score/rating
    caches, replay recording/rescoring, and avatars.
  - `Snapshots/`, `Packaging/`, `Resources/`, `Properties/`: Visual snapshots, portable
    packaging, fonts, default UI skin, and interface audit rules.
- `OpenRT.TextGenerator/`: Source generator that writes the bodies of the text methods.
- `OpenRT.Tests/`: NUnit suite (unit, property, storage, format, ruleset, headless UI).
- `docs/`: Format specs (`docs/formats/`), `docs/testing.md`, `docs/texts.md`, `docs/commits.md`.
- `native/`: Source builds of native libraries (`native/ffmpeg/` for song videos).
- `scripts/`: Node 22 scripts (no external dependencies) and `node:test` suites
  (governance, test summary, default sounds, startup test, releases).
- `.github/`: `Checks` workflows (`ci.yml`, `mac.yml`, `rules.yml`, `actions/test/`),
  FFmpeg (`ffmpeg.yml`, `ffmpeg-system.yml`), releases (`downloads.yml`, `release.yml`),
  issue forms (`.github/ISSUE_TEMPLATE/`), and `.github/PULL_REQUEST_TEMPLATE.md`.
- `.husky/`: Local `commit-msg` hook running `commitlint`.

## 2. Terminology Boundary (Code vs. Player Copy)

- New player-facing text says **Mania**, **Keymode**, **Double Play**, **RhythmTyper**
  (the mode), **Rhythm Typer** (the other game), and **Rhythm Judge** (`R1`-`R13`,
  default `R7`).
- The rename is not done: code, screens, and `docs/formats/` still say `VSRG` for Mania
  and, in places, `Typing` for RhythmTyper. Keep **Typing Section**, **Typing Box**, and
  **Free Typing Key** strictly for text stretches inside RhythmTyper charts and the
  unscored free typing box, never for the mode itself. On a screen that still shows an
  old name, keep it until the whole screen is renamed.
- Players never see `ERR_*` codes or internal terms.

## 3. Verification Commands

Run `npm ci` once per clone or worktree. Before every commit, from the repository root:

```sh
dotnet build OpenRT.slnx
dotnet test OpenRT.slnx --no-build
npm run lint:commits -- --from origin/main --to HEAD
npm run check:governance && npm run test:governance
```

Tests that draw screens skip themselves without a Vulkan driver, and the run still
passes. After a screen change, check the number of skipped tests, or set
`OPENRT_TESTS_DRAW=1` to make the run fail instead.

Before pushing or opening a PR, run the full gate in [CONTRIBUTING.md](CONTRIBUTING.md#checks).
Screen changes also need visual snapshot comparisons; scrolling, search, or dense chart
drawing changes need benchmarks ([docs/testing.md](docs/testing.md)).

## 4. Code Invariants

Full details in [CONTRIBUTING.md](CONTRIBUTING.md#code-rules) ("Code rules", "Privacy"):

- Gameplay timing is frame-rate independent; replays and live rescoring stay bit-exact.
- RhythmTyper and each number of lanes in Mania, scratch lanes included, never share
  charts, scores, ratings, or settings. Keymodes with the same number of lanes (`7K+1`,
  `8K`, 4K Double) are layouts of one mode: they share charts, difficulty, and judging.
  Scores and ratings count together; players can split their own, but not online. A layout
  has its own controls and look, and which charts it shows first. A play keeps its layout.
- Saved data the game cannot read must not crash it, and no file of a player is deleted
  without telling them. Alpha and beta versions may stop reading saved data and native
  packages of earlier versions; say in the pull request what stops working. Full versions
  keep reading those of earlier full versions, or migrate them. Document format changes
  under `docs/formats/`, and add an entry in `docs/versions/` whenever a dated format or
  rule changes.
- Windows and Linux both work (macOS support is planned for the future, not currently
  shipping); every UI control works by mouse and keyboard, with tests covering both.
- Write code, issues, and PRs as public (no internal server/storage internals or
  defenses). Never commit secrets, personal paths, real PII, copyrighted songs/libraries/
  audio assets, or `.local/` baselines.
- Pin GitHub Actions `uses:` to 40-char commit SHAs (or `./`) and container `image:` to
  `@sha256:` digests.

## 5. Git, PR, and Governance Rules

`scripts/check-repo-governance.mjs` (`Rules` job in `rules.yml`) checks branch names,
commit subjects, attribution lines, the pull request title and text, line ends (LF),
pinned actions, the files in `changelog.d/`, and that they, `CHANGELOG.md` and `<Version>`
agree. `scripts/check-version-pages.mjs` checks `docs/versions/`; reviewers check the rest.
Full procedure in [CONTRIBUTING.md](CONTRIBUTING.md#branches):

- Branch from `main` as `<type>/<plain-slug>` (`feat|fix|refactor|perf|docs|test|chore|ci|spike`,
  <= 56 chars); never commit directly to `main`, `master`, or `release/X.Y`.
- Every PR closes its own issue (`Closes #N` or `Fixes #N` under `## Why` on a line of
  its own; repeat the word for each issue; `Part of #N` alone is rejected except on
  `release/X.Y`). Bigger work waits for maintainer agreement.
- One commit = one self-contained, building, passing change (code, tests, docs together;
  never one per file). Subject: `type(scope): summary`, lowercase, <= 50 chars, no
  trailing period ([docs/commits.md](docs/commits.md)). The pull request title follows
  the commit subject rule.
- Stage only paths you wrote, by name (`git add <path> ...`); never `git add .` or `-A`.
- No AI attribution: no `Co-Authored-By` or `Signed-off-by` naming an AI tool, vendor
  `noreply@` address, or "Generated/Created/Authored by/with" an AI tool.
- Fill every section of `.github/PULL_REQUEST_TEMPLATE.md` (`## What changes`, `## Why`,
  `## How it was checked`, `## Checklist` with all 4 items `[x]`), with no HTML comments
  or template placeholders left behind.
- Repository rules, templates, and CI workflows change in their own PR without game code.
- Never merge while `main` is red, except the fix (a bad commit message on `main` alone
  does not block). A check that passed only on retry is not green.

## 6. Versions and Changelog

Full release and hotfix rules in [CONTRIBUTING.md](CONTRIBUTING.md#versions-and-changelog):

- A player-visible change adds one plain sentence in a file of its own,
  `changelog.d/<issue>.<added|changed|deprecated|removed|fixed|security>.md`, one change per
  line, no commit SHAs or source paths. Do not edit `CHANGELOG.md`; the release gathers the
  files into it. The change also keeps `<Version>` in
  `OpenRT/OpenRT.csproj` ending in `.dev` (e.g. `0.1.0-alpha.1.dev` after
  `0.1.0-alpha.1`). Update `GameVersionTests` (`OpenRT.Tests/Formats/FormatKeysTests.cs`)
  whenever `<Version>` changes.
- Otherwise add no file and leave `<Version>` alone. Versions are `X.Y.Z-alpha.N`,
  `X.Y.Z-beta.N`, or `X.Y.Z`; the tag adds a `v`.
