# OpenRT.Judge

Judges replays with the game's own classes, without window, sound, graphics card, settings, library or database. It reads only the
files a job names, and it writes every single result. Another program that judges replays by
[the replay format](../docs/formats/ortr.md) checks itself against it. It is no part of any download of the game.

## Commands

Build it with `dotnet build OpenRT.Judge`, then run `OpenRT.Judge/bin/Debug/net10.0/OpenRT.Judge`:

```sh
OpenRT.Judge judge [--workers N] < jobs.jsonl > results.jsonl
OpenRT.Judge cases <seed> <count> <folder>
```

`judge` reads one job per line and writes one line per job, in the same order. Messages go to the error output, first the version
of the program, of the game and of the rules. The same input gives the same bytes on every system and with any number of workers.
Paths are taken from the current folder.

`cases` writes into a new or empty folder: the cases made by hand, then `count` cases made from `seed`, as `jobs.jsonl`, the
charts and replays it names, `expected.jsonl` (what `judge` answers to those jobs), `cases.json` (seed, count and versions) and a
table of rules and cases.

## Formats

A job is `{"id": "a", "chart": "charts/a.ortm", "index": 0, "replay": "replays/a.ortr"}`. `index` counts, from `0`, the charts
of the package that can be read, so a broken chart moves the later ones up; it may be left out. Other members are ignored.

A result line holds `id`, `program` (raised when this output changes), `chart` (the chart's identity), `chartMatches` (whether
the replay names it, `null` when it names none), `ruleset`, `rulesVersion`, `level`, then `own` (the play judged by its own
rule) and `r7` (judged at R7, with the `version` of that evaluation). Both hold:

- `results`, in the order made, each `[note, on, judgment, ticks, worth, at]`. `note` is the place in the chart of the note, or of
  the typing section when `on` is `"section"`. `on` is `"press"`, `"release"`, `"end"` (the end of a
  [roll](../docs/formats/ortr.md#rolls)), `"section"` or `"mine"` (a mine hit, which is no
  result but stands where it ends the combo). `judgment` is `"marvelous"` to `"miss"`, `null` for a mine. `ticks` is the signed
  distance, negative when early, `null` for a miss, a section and the end of a roll. `worth` is `null` for a mine. `at` is
  [the tick of the result](../docs/formats/ortr.md#the-tick-of-a-result).
- `counts` (Marvelous to Miss), `score`, `maxCombo`, `accuracy` (hundred-thousandths of a percent), `mineHits` and `grade`.

All numbers are whole. Only Rhythm Judge is offered: rulesets `4` and `5`, with their dated rules versions (`docs/versions/rhythm-judge-rhythmtyper.md` and `docs/versions/rhythm-judge-mania.md`). A job that cannot be judged gives
`{"id": "a", "program": 1, "error": "<code>"}`, and the others go on:

| Code | Meaning |
|---|---|
| `ERR_JUDGE_JOB_INVALID` | The line is not a job. |
| `ERR_JUDGE_CHART_UNREADABLE` | The chart package cannot be read, or the chart has no [identity](../docs/formats/notes-identity.md). |
| `ERR_JUDGE_NO_SUCH_CHART` | The package has no chart at `index`. |
| `ERR_JUDGE_REPLAY_UNREADABLE` | The replay cannot be read, or breaks the rules of its format. |
| `ERR_JUDGE_RULESET_UNSUPPORTED` | Another ruleset (`0` to `3`) or rules version. |
| `ERR_JUDGE_PLAY_UNJUDGEABLE` | The replay holds values that cannot be judged. |
| `ERR_JUDGE_INTERNAL` | A fault of the program; report it. |

Exit codes: `0` all judged, `1` at least one job not judged, `4` a file or stream could not be read or written, `64` wrong
arguments.

## The committed cases

[`Cases`](Cases/README.md) is what `cases 20261226 80` writes. Another program answers the `jobs.jsonl` in it and compares with
`expected.jsonl`; the tests here judge it again and compare every byte. To change a
rule on purpose: raise its rules version (and `R7Evaluator.Version` when R7 results change), delete `Cases`, run
`cases 20261226 80 OpenRT.Judge/Cases`, and read the differences in `expected.jsonl` before committing them. The expected results
of the cases made by hand are written down from the document in `CaseMaking/RuleCases.cs`; correct them there first.
