# Versions of formats and rules

Every format the game stores or exchanges, and every rule that gives a result, has its own version: file formats, the
database, caches, the interface of the map server, mode judging, ratings and chart IDs. Its version is the UTC date it
was settled (`2027-02-03`, or `2027-02-03.2` for a second that day, never `.1`). It never expires, and the game never
compares it with the clock.

Each format or rule gets one page here with its first dated version, named with lowercase letters, digits and
hyphens (such as `tea-rules.md`), with entries newest first. Anything still numbered `1`, `2`, `3` has no page.
The game's own version is separate ([CONTRIBUTING.md](../../CONTRIBUTING.md#versions-and-changelog)).

## A page

Sample file `docs/versions/tea-rules.md`, for an invented rule:

```markdown
# Rules for tea

How long tea steeps.

In code: `OpenRT/Gameplay/TeaRules.cs`, `Version`

## 2027-02-03

- Changed: tea steeps for four minutes instead of three.
- Why: three were too few for black tea.
- Features: none
- Old data: written cups keep the rules of 2026-11-15.
- Examples: OpenRT.Tests/Fixtures/Versions/tea-rules/2027-02-03/
- Change: #12
```

- **In code** names the C# file and constant holding the newest version: `"2027-02-03"` or `"tea-rules 2027-02-03"`.
  Where only a number fits (such as SQLite's `user_version`), use `2027020301` (date plus two digits, up to 99 per
  day). Once removed from code, change this line to `No longer in code since 2027-05-01.` and keep the entries.
- **An entry** has these six lines in order, each on one line. `Features` lists lowercase names with a dot for new
  file capabilities (such as `notes.rolls`, separated by commas, unique across all pages), or `none`. `Change` names
  the issue or pull request (`#12`, or `#12, #15`).
- **Examples** are input files and expected results in a folder of their own named after the version, with at least one
  file not ignored by `.gitignore`. Tests in `OpenRT.Tests` run every folder of a format or rule, checking that
  supported old versions keep their results and unsupported ones are refused.

## Making a change

1. On your branch, add a `## draft` entry at the top of the page (or `## draft-<topic>`). Use exactly that name in the
   constant (`-1` for a number) and as the examples folder name.
2. Locally, `draft` passes. On GitHub, `Rules` fails until the date is set, in a "Draft" pull request too. That is
   expected; the tests run all the same.
3. Once reviewed and ready, replace `draft` with today's UTC date everywhere (heading, constant as date or
   `YYYYMMDDNN`, examples folder and its line, inside the examples) and run the checks. If the merge comes days
   later, keep that date.

**Two branches change the same thing:** both add an entry at the top of the page, so Git reports a conflict on the
second merge. Keep the merged entry as it is, place yours above it with a newer version (`.2` on the same UTC day),
update the constant and examples folder, and run the checks again.

**Never edit what is on `main`:** entries and examples on `main` never change and are never removed, even before they
ship, because saved data may already use them. Fix a mistake, or take a version back, with a new version at the top; you
may still add new files to an old version's examples folder. An urgent fix on `release/X.Y` makes no versions; it takes
them from `main` in order. The command does not check that, so a maintainer looks at it.

Run `npm run check:governance` to verify all pages, constants and examples folders, and to catch any string constant
in the program whose version has no page. If such a constant belongs to something else, write
`// not a version of OpenRT` after it on its line. The test suite checks the results of the examples.
