# Testing OpenRT

OpenRT has two kinds of checks that run on your own computer: unit tests that run in a few seconds, and a visual snapshot run that plays through the game's screens and compares them with approved pictures.

Run every command from the repository root. Both kinds of check are silent: they open the audio library's "No sound" device (device 0), so nothing plays through the speakers.

## The fast check

```sh
dotnet build OpenRT.slnx
dotnet test OpenRT.slnx --no-build
```

The unit tests use NUnit and run in under a minute. They open the "No sound" device through the `SilentAudioFixture` setup fixture, which sets `AudioManager.DefaultDevice` before any test creates an audio manager. The device keeps real-time timing, so the tests that measure playback rates and positions still measure something.

GitHub runs them on Linux and Windows, as `Linux` and `Windows`. The job `Mac` is skipped for now ([Macs](#macs)). With the Mac jobs on, a test that fails on `Mac` is a fault to fix before the merge, and a `Mac` job that GitHub never started, for want of a free Mac, says nothing about the change: start it again.

Several hundred tests draw screens and need a Vulkan driver. Without one they skip themselves, and the run still passes. The `Linux` check installs a driver that draws on the processor and sets `OPENRT_TESTS_DRAW=1`, which fails the run when drawing is not possible; `Windows` and `Mac` skip these tests. On your own computer, look at the number of skipped tests after a change to a screen. On Ubuntu, the package `mesa-vulkan-drivers` brings the same driver.

One test keeps and removes an invented entry in the system's keyring. It always runs on Windows. Elsewhere set `OPENRT_TESTS_KEYRING=1` to run it, because a desktop's keyring can ask you to unlock it.

## Time in the tests

A test fails when the code is wrong, never because the machine is slow. The build machines that run the tests can be several times slower than a developer's, with uneven disks.

- The only limit on how long a test may wait is `HangGuard` in `OpenRT.Tests/TestLimits.cs`: five minutes, there to end a test that would never finish, and ten seconds for the rest of the run once one wait has hung, so that the run still reports before the build job is cancelled. Wait for the event itself (`HangGuard.Wait`, `HangGuard.Until`, `HangGuard.Within`) and say what is waited for.
- A property test checks a fixed number of cases. The clock never cuts it short. The exception is three stress loops, which run for a set time (the playfield race in `ConcurrencyAndResilienceTests` and two replay scanner races in `PlayPersistenceAdversarialTests`): slowness cannot fail them, but a slow machine gets through fewer rounds.
- A sleep may give something the chance to happen that must not happen. It never decides that something has happened.
- Where a fault shows only as time, hold it against something measured in the same run, such as the same work at another size, or take the fastest of several attempts (`Fastest.Of`).

### Speed claims

Some tests hold the code to a number of milliseconds. They mean something only on a quiet machine, so they are marked `[Explicit]` with the category `Performance`: the fast check and CI leave them out. Run them after a change to a path they cover:

```sh
dotnet test OpenRT.slnx --configuration Release --filter TestCategory=Performance
```

| Test | Claim |
|---|---|
| `EndToEndSaveEvaluateAndCommitCompletesUnder25MsWarmAndMatchesReplayPath` | A warm play save, judging and database commit: median up to 25 ms |
| `ScaleGate1800Sets3500Charts50000PlaysColdLoadUnder150MsAndTop50Under2MsWithIndexPlans` | With 50,000 plays, the library reloads in 150 ms (p95) and a chart's top 50 is read in 2 ms (p95; 5 ms when `CI` is `true`) |
| `ColdLoadBenchmarkLoads1800SetsAnd3500ChartsWithZeroParsesUnder150MsP95` | A cold load of 1,800 sets and 3,500 charts: p95 up to 150 ms |
| `SearchingAThousandSetsOfFourDifficultiesIsFast` | A search and sort of 4,000 difficulties: under 100 ms |
| `DenseTenThousandNoteChartMeetsSingleRateAndSweepLatencyBudgets` | Rating a 10,000-note 7K chart: under 150 ms for one rate, 500 ms for all 14 |
| `DenseTenThousandNoteSevenKeyPlusOneLatencyMeetsCiBudgets` | The same for a 7K+1 chart |
| `Benchmark512Objects20kKeyframes16ReactionsAllocatesZeroBytesAndRunsUnderOneMillisecond` | A frame of a storyboard with 512 objects: under 1 ms on average |
| `AWaitUsuallyEndsWithinHalfAMillisecond` | A precise wait ends less than 0.5 ms late (median) |
| `AFrameOfADenseChartByBeatTakesNoLongerThanByLane` | A frame of a dense Mania chart colored by beat: under 1.1 times the frame by lane |
| `TheFirstQuestionAboutALargeLibraryDoesNotHoldItsCaller` | Asking whether the library of 20,000 charts has a listed map, right after it was read again: under 1 ms |

`TimeTheDrawThreadSpendsOnANewSearchAndAScroll`, in the same category, holds nothing to a number: it prints what the draw call of the page of maps takes for the first frame of a new search and for the frames of a scroll, to compare two runs on one machine. `TimeAScanOfThirtyThousandSetsWithNothingChanged` does the same for an osu!lazer library: what a start, a look for changes and one new set cost in time and memory.

The fast check still runs what these tests check apart from the time: that a saved play is stored exactly as it was judged, the index plans, the ranking order, that a cold load parses no chart, the rating results, and that a storyboard frame allocates nothing. The search claim has no such counterpart: the fast check does not search a library of that size. The precise wait has its own tests in the fast check, which hold the earliest of 60 waits to half a millisecond.

## Translated shaders

The game does not translate its shaders while it runs: it loads the files in `OpenRT/Graphics/Shaders/Translated`, for each graphics backend one vertex shader and the fragment shaders: `SingleFragment` for textures and single shapes, `LayeredFragment` for the shapes of several layers. They are made from `OpenRT/Graphics/Shaders/ShaderSources.cs`, and `TranslatedShaderTests` fails when the two no longer agree. After a change to the sources, renew the files and commit them with it:

```sh
dotnet test OpenRT.slnx --filter Name=RenewTheTranslatedShaders
```

The translator does not run on Windows or Linux on ARM: the check is skipped there, and the files are renewed on another computer.

Where the processor draws the picture, as in these checks and on a computer without a working graphics driver, every pixel pays for the size of the fragment shader that draws it, not only for the branch it takes. So a kind of shape that needs much code of its own gets a fragment shader of its own and leaves the others as they are. A graphics chip hardly shows that cost, so do not expect frames to get faster on one. To add one, give `FragmentShaderKind` a value and `ShaderSources.Fragment` its source (the shared start, the functions that other shaders call too, and its own text), then renew the files. The game makes a pipeline for every value, and `TranslatedShaderTests` covers it. What draws with it adds its quads to `QuadBatch` through a method and a vertex type of their own, as `AddLayered` and `LayeredQuad` do, so that no caller can pair them with another shader. A run of quads ends where the texture or the shader changes, so count the draw calls of the screen that mixes them.

## The downloads

The workflow `Downloads` builds what players download, unpacks each one on its own system, opens the game, and fails when its window stays blank. That covers Windows and Linux; with the Mac jobs on ([Macs](#macs)) it covers Macs too, and nobody has to own one to find out whether the game opens there.

The download for Macs with Apple processors is then the exception, because GitHub has too few of those. A Mac with an Intel processor builds it and checks it without starting it (`scripts/check-apple-download.mjs`): it has to hold every file that the Intel download holds, every program and library in it needs code for Apple processors, and its signature has to be whole. The job that opens it runs only when the repository variable `APPLE_MAC` is set ([Releasing](../CONTRIBUTING.md#releasing)). That check cannot find a game that crashes or stays blank on such a Mac.

- Every release runs it first. If one download fails to open, or the Apple one fails its check, nothing is published.
- A pull request that changes how the game is packed runs it too, and so does the one of a release.
- Start it by hand under Actions, `Downloads`, `Run workflow` after a change to graphics, windows or threads.

A run keeps a picture of the window, what the game printed and its log for seven days. The downloads themselves are deleted when every job has passed, because they would soon fill the storage that GitHub gives us; `keep` leaves them there for a week. After a failure they stay for a day, so that "Re-run failed jobs" works; later, choose "Re-run all jobs". The computers are virtual, so a real one can still behave differently.

To try one on your own computer:

```sh
node scripts/get-default-sounds.mjs
dotnet publish OpenRT/OpenRT.csproj -p:PublishProfile=linux-x64-portable
node scripts/start-test.mjs dist/OpenRT-linux-x64.tar.gz start-test
```

The other profiles are `linux-arm64-portable`, `win-x64-portable`, `win-arm64-portable`, and on a Mac `osx-arm64-portable` and `osx-x64-portable`. The sounds need the [GitHub command line tool](https://cli.github.com), and the test on Linux needs Xvfb.

## Macs

Support for Macs is planned, but not there yet. GitHub's Macs at times hang or never start, so every job that needs one is skipped, and a release offers downloads for Windows and Linux only. The game's code for Macs, the publish profiles, the check scripts and their tests stay in the repository. Whoever has a Mac can build the game from source, as the [README](../README.md#build-from-source) shows.

To turn the Mac jobs on, add a repository variable `MAC_RUNNERS` with the value `true` (on GitHub under Settings, Secrets and variables, Actions, Variables). Then:

- `Checks` runs the tests on a Mac too, as `Mac`.
- `Downloads` builds, checks and opens the Mac downloads. The one for Apple processors is opened only when `APPLE_MAC` is set as well.
- A release publishes the two Mac downloads, and its page offers them. `MAC_RUNNERS=true node scripts/release-notes.mjs <version>` shows that page beforehand.
- `FFmpeg` builds its Mac sets, and a run by hand on `main` can publish again.

Then bring Macs back into the README too: its first sentence, the two downloads, the warning at the first start and the folder of the player's files, and take out the sentence that says support for Macs is planned.

## Catch filters around a lock

In a Release build the C# compiler can give the temporary of an `or` pattern in a catch filter (`when (ex is A or B)`) the hidden local in which `lock` remembers that it holds the lock. A filter runs before the `finally` of the `try` it guards, so one that says no leaves the lock held for good, and whatever asks for it next on another thread waits forever. (Later compilers have the fix for [dotnet/roslyn #86658](https://github.com/dotnet/roslyn/issues/86658).) Around a `lock`, or anything else with a `finally`, write `ex is A || ex is B`; `CatchFilterSlotTests` reads the compiled game and fails on a filter that does this, in Release builds only.

## A snapshot run with a comparison

```sh
OpenRT/bin/Debug/net10.0/OpenRT --visual-snapshots <output folder> --baseline <label>
```

The game opens a window, visits each screen, saves one PNG per screen into `<output folder>`, and exits. A full run takes about five minutes. Use a new or empty output folder: the run refuses a folder that already holds PNG files, because the `NN-` number prefixes of an old run may not match this run's.

Every run starts from a new empty data folder in the system's temporary folder, so it never reads or changes your own settings, caches or logs. Its `Beatmaps` folder is a link to the chart library of your own data folder, or to the main checkout's `Beatmaps` folder when you work in a linked worktree (a second working folder of the same repository). The log shows the folder as `[INFO] data folder: <path> (snapshot)`. The folder is removed when the run passes and kept, with its `Logs/openrt.log`, when it fails. Set `OPENRT_DATA_DIR` to an absolute path to use a folder of your own instead; it is never removed. A relative or unwritable value is not used: the run starts from a fresh folder instead, logs why with an `ERR_STORAGE_*` warning, and therefore fails with exit code 2. On Windows, creating the link needs Developer Mode (or an elevated prompt); without it the run logs `ERR_SNAPSHOT_LIBRARY_LINK_FAILED`, has no charts, and fails.

To take only some shots, add a name filter after the output folder: `--visual-snapshots <output folder> fast-scroll`. A filtered run is compared only on the shots it took.

### What a comparison checks

`--baseline` takes a label or a folder. A name without a path separator is a label, a folder of the baseline store described below. Anything else is a folder path.

Shots are matched by name without their `NN-` number prefix. A pixel differs when its red, green or blue value moves by more than a threshold. For each shot the comparison reports one of:

| Result | Meaning | Fails the run |
|---|---|---|
| same | No pixel differs | No |
| allowed | Some pixels differ, within the shot's tolerance | No |
| noisy | The shot is on the noisy list and differs | No |
| different | More pixels differ than the tolerance allows | Yes |
| size mismatch | The two pictures have different sizes (a noisy shot is reported as noisy) | Yes |
| missing | The baseline has the shot and the run does not | Yes |
| extra | The run has the shot and the baseline does not | Yes |
| unreadable | One of the two files is not a readable picture | Yes |

Each shot that differs gets a diff image in `diff/` inside the run folder: the run dimmed, differing pixels in red, masked areas in blue.

The run also fails when its log holds an `ERR_*` code the rules do not allow. The two deliberate `ERR_SKIN_*` lines of the skin import shots are allowed, and so is `ERR_SNAPSHOT_NOT_SETTLED`: a still
screen that is not settled by its step's limit is shot at that limit, and the comparison still checks the picture.

### The rules

The rules are data in `OpenRT/Snapshots/snapshot-rules.json`, copied next to the program at build time:

- `defaults`: `pixelThreshold` (0 to 255) and `maxDifferingShare` (0 to 1, the share of compared pixels that may differ).
- `masks`: rectangles left out of the comparison, as fractions of the picture. The FPS readout in the bottom right corner is masked in every shot. A mask can name the shots it applies to.
- `tolerances`: per-shot `pixelThreshold` and `maxDifferingShare`. Entries apply in file order, and a later one overrides an earlier one field by field.
- `noisy`: shots known to change from run to run, such as the shots of moving notes. They are reported but never fail the run.
- `allowedErrorCodes`: the `ERR_*` codes a run may log.

Shot names in the rules use `*` for any run of characters, for example `gameplay-judgment-*`.

### The exit code

The exit code is the sum of these values, so 0 means the run passed:

| Value | Meaning |
|---|---|
| 1 | A shot differs, is missing, is extra, or cannot be read |
| 2 | The log holds an `ERR_*` code the rules do not allow |
| 4 | The baseline, the baseline store or the rules cannot be used |
| 8 | The game stopped with an unhandled exception |
| 64 | The command line is wrong, or the output folder already holds shots |

## Baselines

Approved runs live in `.local/snapshots/<label>/` at the root of the main checkout, one store shared by every worktree. The shots hold art from your chart library, so the folder is ignored by version control and must never be committed. Set `OPENRT_SNAPSHOT_STORE` to an absolute path to keep the store somewhere else.

Approve a run as a baseline:

```sh
OpenRT/bin/Debug/net10.0/OpenRT --approve-snapshots <run folder> <label>
```

The shots of the run replace the baseline shots of the same name, and the other shots of the baseline stay, so approving a filtered run updates only its shots. Add `--replace` to empty the baseline first.

Compare two folders that already exist, without running the game:

```sh
OpenRT/bin/Debug/net10.0/OpenRT --compare-snapshots <label or folder> <run folder> [--partial]
```

`--partial` means the run holds only some of the baseline's shots, so the others are not reported missing.

## Performance runs

```sh
OpenRT/bin/Debug/net10.0/OpenRT --perf-runs <output folder>
```

The timed runs live in their own mode, so a visual run is not slowed by them. The mode measures, one after another:

- `game-song-select-fast-scroll`: 300 rows of song select scrolled at about 33 rows a second, drawn without a frame cap.
- `game-song-select-search`: eight searches 400 ms apart through the search path a typing player uses.
- `gameplay-dense`: the densest chart of the library on autoplay, for 8 seconds from its first note (3 seconds in the warm-up).

Each run logs one `[INFO]` line, and `perf-runs.json` in the output folder holds the statistics of all of them. For each run it has the frame count, the mean, 99th percentile and maximum frame time in milliseconds, the number of frames over the 144 Hz budget and over twice that budget, the garbage collection pause in milliseconds and the number of generation 2 collections. A `details` object holds what only that run measures, such as the notes per second of the dense chart or the longest frame after each search.

A run starts with empty caches, because it uses a fresh data folder. Each timed run is therefore preceded by an untimed warm-up pass of the same work (the same scroll, the same queries, 3 seconds of the dense chart), so the numbers are warm: they describe a game that has already shown these screens once.

A visual run takes stand-in shots of the screens those runs pass through, without measuring anything. Run the performance mode on a quiet machine, and compare the numbers of two runs made on the same machine.
