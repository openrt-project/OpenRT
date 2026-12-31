# Contributing to OpenRT

Thank you for helping. Bug reports from players are as welcome as code.
Background reading: [README.md](README.md), [docs/testing.md](docs/testing.md),
[docs/formats/README.md](docs/formats/README.md) and
[AGENTS.md](AGENTS.md) (repository layout).

For now only collaborators can open issues and pull requests, because the groundwork
still changes a lot. Everybody else is welcome on [Discord](https://discord.gg/B6KPx22cFG):
report bugs and share ideas there. The rest of this page is for collaborators, and for
everybody once this opens up.

## Your first change

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
and Node.js 22.12 or newer. Node only runs the checks and the release scripts;
the game does not use it.

```sh
git clone <repository-url> OpenRT   # the address on the repository page
cd OpenRT
npm ci                              # check tools and the commit message hook
dotnet build OpenRT.slnx
dotnet test OpenRT.slnx --no-build
dotnet run --project OpenRT/OpenRT.csproj
```

Then pick an issue labelled `good first issue`, leave a comment so nobody else
starts it, branch from `main` (`git switch -c fix/short-name`), make the change
and [commit it](docs/commits.md). Upload the branch with
`git push -u origin fix/short-name` (without write access, fork the repository
first and clone your fork), then open a [pull request](#pull-requests).

## Before you write code

Talk to us first, so you don't work on something we can't merge.

- **Every pull request closes an issue of its own,** even a small one. Use one
  that exists, or open a new one. Work that needs several pull requests gets a
  sub-issue for each.
- **Small fixes:** open the issue and start right away.
- **Features and bigger changes:** describe your idea in the issue, and start
  when a maintainer says yes.
- **Comment that you're working on it,** so nobody does it twice. Issues labelled
  `good first issue` or `help wanted` are free to take.

We probably won't merge big changes nobody agreed on, cleanups nobody asked for,
or anything that deletes files of a player without telling them.

**AI tools are fine.** You're responsible for what you send in, so make sure you
understand it and have tried it out.

## Issues

Use one of the four forms; blank issues are off.

| Form | For |
| :--- | :--- |
| `[BUG]` | Something is broken. |
| `[FEAT]` | Something new or better that players would get. |
| `[TASK]` | Work players do not see: cleanup, tests, tools. |
| `[SPEC]` | A goal that needs several pull requests. |

Report a security problem privately instead: [SECURITY.md](SECURITY.md).

- A `[SPEC]` lists at most 10 steps, one pull request each. Each step is a
  GitHub sub-issue, so the plan shows its own progress.
- Issues carry no time estimates.
- A milestone is a full version (`0.1.0`, not each alpha or beta) and says what
  ships in it. A maintainer sets it on the issue and on its pull request.
- The project board has the columns Backlog (not chosen yet), Ready (clear
  enough to start), In progress, In review (a pull request is open) and Done.

### Labels

| Label | Meaning |
| :--- | :--- |
| `bug` | Something is broken (set by the `[BUG]` form). |
| `enhancement` | Something players would get (set by the `[FEAT]` form). |
| `task` | Work players do not see (set by the `[TASK]` form). |
| `spec` | A plan with several steps (set by the `[SPEC]` form). |
| `security` | Puts a player's computer or data at risk. |
| `triage` | New; a maintainer has not sorted it yet. Every form sets it. |
| `blocked` | Waiting for something else. |
| `needs-decision` | Waiting for a choice before work can start. |
| `good first issue` | Small and clear enough for a first change. |
| `help wanted` | Free for anyone to take. |
| `area:gameplay` | Playing, judging and ratings. |
| `area:audio-input` | Sound, timing and keyboard input. |
| `area:ui` | Menus, screens and settings. |
| `area:skins` | Skins and storyboards. |
| `area:charts` | Chart files, importing and the song library. |
| `area:server` | Online features and the server side. |
| `priority:critical` | Fix before anything else. |
| `priority:high` | Do soon. No priority label means normal. |

## Branches

`main` is the only long-lived branch. Cut a short-lived branch from it, matching
`^(feat|fix|refactor|perf|docs|test|chore|ci|spike)/[a-z0-9]+(-[a-z0-9]+)*$`
(at most 56 characters), and open the pull request against `main`. Only an
[urgent fix](#urgent-fixes) targets `release/X.Y`. Never commit directly to
`main`, `master` or `release/X.Y`, and leave user names and internal plan or
milestone codes out of branch names.

- Good: `feat/header-and-ruleset-ux`, `fix/replay-export-sanitization`
- Bad: `alice/my-branch`, `feat/Add_Rulesets`, `dev/test`

## Commits

`type(scope): summary`, at most 50 characters. One commit is one change that
builds and passes its tests. The full rules and examples are in
[docs/commits.md](docs/commits.md).

## Pull requests

**Size.** One goal per pull request, about 100 to 400 changed lines, not counting
tests and generated files. Split larger work into the steps of a `[SPEC]`, and
keep cleanups out of fixes and features.
Changes to repository rules, templates or CI go in their own pull request without
game code, merged before the game changes that rely on them.

**Title.** The same form as a commit subject, at most 50 characters; it becomes
the commit on `main`. The number GitHub adds there, such as ` (#12)`, does not
count.

**Description.** Fill in
[the template](.github/PULL_REQUEST_TEMPLATE.md). The `Rules` check
asks for:

- all four headings, each filled in, with no placeholder or HTML comment left
  (code such as `List<T>` goes in backticks);
- under `## Why`, the reason, and a line of its own with the issue it closes:
  `Closes #N` or `Fixes #N`. For several issues, repeat the word: "Closes #12,
  closes #13". `Part of #N` may name the plan below it, but alone it links
  nothing on GitHub;
- all the boxes of the template under `## Checklist`, each ticked. A box that
  does not apply is ticked with `(not applicable: reason)` after it;
- no AI attribution trailers.

For anything on screen, add before and after pictures or a clip.

**Before opening it.** Rebase onto `main`, run the
[checks](#checks), and add a file in `changelog.d/` if players can notice the
change ([versions](#versions-and-changelog)).

**Depending on another one.** If yours needs a pull request that is not merged
yet, open it after that one is on `main`; otherwise its checks run without it.

**Review.** A maintainer looks at every pull request. If you hear nothing for a
week, ask again. If you can't finish yours, say so, and someone else can take over.

**Merging.** `Rules`, `Linux` and `Windows` must pass. `Mac` is skipped for now
([Macs](docs/testing.md#macs)). When it runs, GitHub does not enforce it yet, but a
test that fails there is a fault to fix before the merge. A `Mac` job that GitHub
never started says nothing about the change: start it again. Merge with
**Squash and merge**. Replace the suggested commit body with a short summary of what
changed and why, in lines of at most 100 characters.

**Keep `main` green.** A check that passed only on a repeat is not green: find the
cause, or file a `[BUG]`. Look at `main` after each merge. While `main` is red,
nobody merges anything except the fix. If only a commit message on `main` is
wrong, leave it; the next merge turns the check green.

## Checks

Before each commit:

```sh
dotnet build OpenRT.slnx
dotnet test OpenRT.slnx --no-build
npm run lint:commits -- --from origin/main --to HEAD
npm run check:governance && npm run test:governance
```

Before a push or a pull request, the full gate that CI runs:

```sh
dotnet build OpenRT.slnx --configuration Release
dotnet test OpenRT.slnx --configuration Release --no-build
npm run lint:commits -- --from origin/main --to HEAD
npm run check:governance && npm run test:governance
```

If a change can alter any screen, compare visual snapshots with the current
baseline. If it touches scrolling, search or dense-chart drawing, run the
performance benchmarks. See [docs/testing.md](docs/testing.md).

```sh
OpenRT/bin/Debug/net10.0/OpenRT --visual-snapshots <output-folder> --baseline <label>
OpenRT/bin/Debug/net10.0/OpenRT --perf-runs <output-folder>
```

Tests play no sound (`SilentAudioFixture`, audio device 0).

## Code rules

- **Timing and replays.** Gameplay timing does not depend on the frame rate.
  Replay recording, playback and live rescoring stay bit-exact in every mode and
  ruleset, and rescoring never overwrites the original play.
- **Modes stay apart.** Charts, difficulty pills, search results, scores,
  ratings, settings and replays of `RhythmTyper` and of each number of lanes in
  Mania, scratch lanes included, do not mix. Keymodes with the same number of
  lanes, such as `7K+1`, `8K` and 4K Double (two sides of four), are layouts of
  one mode: they share charts, difficulty and judging. Scores and ratings count
  together; players can split their own, but not online. A layout has its own
  controls and look, and which charts it shows first. A play keeps its layout.
- **No player loses files silently.** Saved data the game cannot read must not crash
  it, and no file of a player is deleted without telling them. Alpha and beta versions
  may stop reading databases, settings, scores, replays and `.ortm`, `.ortr`, `.orts`,
  `.ortb` packages of earlier versions, without a migration. Full versions keep reading
  the saved data of earlier full versions, or migrate it. Say in the pull request what
  stops working, describe any format change under `docs/formats/`, and keep importers
  working (`REFERENCES.md`).
- **Formats and rules get dated versions.** Any change to a dated format, or to a
  dated rule such as judging or a rating, adds an entry to its page in
  [docs/versions](docs/versions/README.md). Use `draft` on your branch and replace it
  with today's UTC date right before merging. Never edit entries or examples already on
  `main`.
- **Errors.** Catch specific errors and recover. `ERR_[SUBSYSTEM]_[DETAIL]` codes
  go to `Logs/openrt.log` and tests; players never see them.
- **Words on screen.** Short, everyday rhythm-game English. Well-known names
  (`RhythmTyper`, `Etterna`, `osu!mania`) are fine where they make a mode or
  ruleset clearer; no internal engineering terms. They stand in text files, never
  in the code: [docs/texts.md](docs/texts.md).
- **Every control works by mouse and by key.** A test uses both, through the real
  input path.
- **License.** OpenRT is under the [MIT license](LICENSE). What you write for it
  is too; code from elsewhere keeps its own.
- **Code from elsewhere.** Check that its license allows it, and name the source in
  the code and in `CREDITS.md`.
- **Windows and Linux.** CI runs both, and a Mac when the
  [Mac jobs](docs/testing.md#macs) are on. Mind Windows file sharing and path
  rules, and machines with only software or headless Vulkan in rendering tests.
  Windows does not delete an open file, so a test waits for the game's background
  work before it removes its folder.
- **Line ends.** Every text file has LF, on Windows too. `.gitattributes` and
  `.editorconfig` see to it, whatever your own git settings say. `Rules` refuses a
  text file that is stored with CRLF, and a binary file whose kind `.gitattributes`
  does not name. A file whose exact bytes matter, such as a chart with CRLF for a
  test, is named there with `-text`. New code reads files with LF and with CRLF, and
  writes `\n`, not `Environment.NewLine`.
- **Pinned tools.** Third-party GitHub Actions are pinned to a 40-character
  commit SHA, and `package-lock.json` stays committed and in step with
  `package.json`.

## Privacy

Write everything here, issues and pull requests included, as if it were public:
never how our servers and storage work inside or are protected.

Never commit secrets, licence keys, personal file paths, real personal data,
copyrighted songs, chart libraries (`Beatmaps/`), audio assets
(`raw_web_assets/`), user settings (`settings.json`), local databases
(`playdata.db*`, `openrt.db*`) or `.local/` snapshot baselines. Test data is made up,
and uses reserved domains such as `example.com` or `.test`.

## Versions and changelog

OpenRT follows [Semantic Versioning 2.0.0](https://semver.org/spec/v2.0.0.html)
in the `0.Y.Z` series and
[Keep a Changelog 1.1.0](https://keepachangelog.com/en/1.1.0/) in `CHANGELOG.md`.
A change does not edit that file. It adds a small one of its own in
`changelog.d/`, so two branches never conflict over it.

- Large gameplay, storage or UI work ships in `0.Y.0` stages that each build
  and pass all checks. `0.Y.Z` is for fixes and polish.
- One sentence per change players can notice, in a file named after the issue
  and the kind, such as `changelog.d/12.fixed.md`. The kinds are `added`,
  `changed`, `deprecated`, `removed`, `fixed` and `security`. Write plain text,
  one change per line, at most 300 characters. No file paths, commit hashes,
  refactors or test-only changes. `npm run check:governance` says what is wrong
  with a file.
- `node scripts/changelog.mjs show` prints what the next release will say.
- **A branch that still adds to `CHANGELOG.md`** keeps working. To move its
  lines into files, rebase it onto `main`, run
  `node scripts/changelog.mjs move <issue>` and commit what it changed. If the
  rebase stops at `CHANGELOG.md`, keep the lines of both sides. It compares
  with `origin/main`. Where `origin` is your fork, name the repository's `main`
  as you have it, such as `move <issue> upstream/main`: an old base takes other
  people's lines along.

| Stage | `<Version>` | For players |
| :--- | :--- | :--- |
| Alpha release | `0.1.0-alpha.1`, `0.1.0-alpha.2` | Things can change or break. |
| Builds in between | `0.1.0-alpha.1.dev` | Not a release. |
| Beta release | `0.1.0-beta.1` | Features are complete and being polished. |
| Full release | `0.1.0` | The finished version. |

- **Numbers.** The first alpha and the first beta have number 1. Each alpha or
  beta release raises the last number, whatever it holds. `X.Y.Z` changes only
  for the next planned version: `0.2.0`, or `0.1.1` when only fixes are planned
  after `0.1.0`. A `feat` turns a planned `0.1.1` into `0.2.0`.
- **Between releases.** The first player-visible change sets `<Version>` in
  `OpenRT/OpenRT.csproj` to the last release plus `.dev`. Before the first
  release it is `0.1.0-alpha.0.dev`; after a full release, the next planned
  version with `-alpha.0.dev`.
- **Version test.** Update `GameVersionTests` in
  `OpenRT.Tests/Formats/FormatKeysTests.cs` whenever `<Version>` changes.
- **Open pull requests at a release.** Rebase them after it: the first one
  that players notice also sets `.dev`. A file in `changelog.d/` waits for the
  next release. A line that a branch added to `CHANGELOG.md` can end up under
  the released heading after a rebase, without a conflict, and the check does
  not notice: move it into a file.
- **Nothing players notice.** Add no file and leave the version alone.

`npm run check:governance` checks that the files and `<Version>` agree.

### Releasing

1. Open a `[TASK]` issue for the release, and a branch such as
   `chore/release-0-1-0-alpha-1`.
2. Run `node scripts/prepare-release.mjs 0.1.0-alpha.1`. It sets `<Version>` and
   the version test, and writes the section of the release: the lines under
   `## [Unreleased]`, if there is such a heading, and then those of the files in
   `changelog.d/`, which it removes.
3. Read that section once and make its lines fit together. `node
   scripts/release-notes.mjs 0.1.0-alpha.1` shows the page players will see.
4. Open the pull request `chore(release): 0.1.0-alpha.1`. It changes nothing
   else. If another change with a line reaches `main` first, make the release
   branch again from `main`, so that the line is in the section. If the release
   was merged without that line, `Release` refuses to publish: move the line into
   the section and delete the file. Run the full gate. GitHub then builds the
   downloads for Windows and Linux and opens them; merge when all is green. With
   the [Mac jobs](docs/testing.md#macs) on, it builds the two Mac ones too, and
   opens the Apple one only as described below.

The rest happens by itself: once `Linux` and `Windows` have passed on `main`, the
workflow `Release` builds every download, opens them on their own systems (the
Apple one as described below), makes the tag `v0.1.0-alpha.1` and publishes the
page.

With the Mac jobs on: GitHub often has no Mac with an Apple processor to give, so
that download is built and checked on an Intel Mac, and opened only when the
repository variable `APPLE_MAC` holds the label of a runner to open it on, such
as `macos-26`. While it is empty, that job is skipped and the release page says
that the download was not opened. While it is set, a release waits for the job
and is not published when it fails. Name only a machine that is thrown away after
each job, as GitHub's own are. A pull request from a fork can change the workflow
and run its own code there. If the named machine never starts, clear the variable
and choose "Re-run all jobs" on the `Linux` and `Windows` tests of that commit.
That starts a new `Release` run, which skips the job.

If a step fails, nothing is published. When the cause is outside the
repository, such as a lost connection, choose "Re-run failed jobs". A re-run
uses the same commit, so a fault in the code needs a pull request: keep
`<Version>` as it is, and add the line to the section of the release instead of
a file in `changelog.d/`. Merging it publishes the release. A tag is never moved
or reused.

A full release tells the whole story: the script joins the lines of its alphas
and betas into one list. Drop what only an alpha had, such as the fix of a bug
that no full release contained, and put a short introduction with the highlights
above the list. Close the milestone afterwards.

### Urgent fixes

An urgent fix is the next release: `alpha.2` after `alpha.1`, `0.1.1` after
`0.1.0`. When `main` is not ready to ship:

1. Create `release/X.Y` from the tag of the last release. `Release` and
   `Downloads` run as they are on `main`, but with the scripts of `release/X.Y`.
   After `v0.1.0-alpha.1`, first bring these over from `main`, with their tests:
   `downloads.yml`, `release.yml`, `check-apple-download.mjs`,
   `publish-release.mjs` and `release-notes.mjs`. Without them the downloads
   fail, a release without Mac downloads is refused, or the page does not say
   that the Apple one was not opened. A branch from that tag has no
   `changelog.d/`, so a line for it goes into `CHANGELOG.md`.
2. Branch `fix/<slug>`, then the release pull request's branch (such as
   `chore/release-0-1-0-alpha-2`), from `release/X.Y`, and squash-merge both into
   it. Wherever this guide says `main` for checks and pull requests, use
   `release/X.Y`. Write `Part of #N` in both, because GitHub closes issues only
   from `main`. A fix that needs a new [dated version](docs/versions/README.md)
   goes to `main` first.
3. The workflow publishes it from there as well. Wait until it is on the
   Releases page before you go on, then close the release's issue.
4. Bring the fix to `main` in a second `fix/<slug>` pull request cut from `main`.
   That one closes the issue of the fix.
   Instead of a file in `changelog.d/`, it adds the dated release
   section, keeping releases newest first. It raises `<Version>` if the check
   asks for it.
5. Delete `release/X.Y`.
