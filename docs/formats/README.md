# OpenRT file formats

OpenRT defines its own file formats for maps, skins, replays and storyboards. They are compact and quick to read, and maps, skins and replays convert to and from Rhythm Typer's formats.

| File | What it holds | Converts to Rhythm Typer | Page |
|---|---|---|---|
| `.ortm` | A map: its charts, the song, images and an optional storyboard | Yes, to `.rtm` | [Map format](ortm.md) |
| `.orts` | A skin: colors, sizes, images and sounds | Yes, to `.rts` | [Skin format](orts.md) |
| `.ortr` | A replay: every key press and release of one play | Yes, to `.rtr` (with less precision) | [Replay format](ortr.md) |
| `.ortb` | A storyboard: a timeline, and the scripts that build it, that animate the game's visuals | No | [Storyboard format](ortb.md) |

This page lists the rules every format shares. Each format's page describes its own contents.

## Words used on these pages

- **Chart**: one difficulty of a map. It has a name and a few other details, and its **play data**: the overall difficulty, the notes, any typing sections, and (for VSRG charts in format version 2.0) the keymode, scroll velocities, optional per-chart timing points and scratch lane roles.
- **Map**: a song with one or more charts.
- **Keymode**: either Typing (the mode RhythmTyper, with 41 positional keyboard keys) or VSRG (the mode Mania, with 1 to 18 vertical lanes, an optional scratch bitmask and one block or two halves, written such as `4K`, `7K+1`, `4K Double` or `14K+2`).
- **Tick**: one ten-millionth of a second (100 nanoseconds), the unit of every time in these formats.
- **Typing section**: a stretch of a chart where the player types a text instead of hitting notes.
- **CBOR**: a compact binary encoding of the same kinds of data as JSON (numbers, text, lists and maps), defined in [IETF RFC 8949](https://www.rfc-editor.org/rfc/rfc8949.html).

## Every file is a zip package

Each format is a zip archive with one main entry and any number of files beside it:

| Format | Main entry | Main entry encoding |
|---|---|---|
| `.ortm` | `map.cbor` | CBOR |
| `.orts` | `skin.json` | JSON |
| `.ortr` | `replay.cbor` | CBOR |
| `.ortb` | `storyboard.cbor` | CBOR |

Skins are JSON because images make up nearly all of a skin's size and a readable manifest is easy to edit by hand.

A map package may carry one storyboard as a folder named `storyboard/`. The folder holds exactly what an `.ortb` package holds, so a standalone `.ortb` is that folder zipped.

Rules for the archive:

- Entry names are UTF-8 (the zip "language encoding" flag is set) and use `/` between folders.
- No entry name is absolute, contains `..`, or appears twice. A reader refuses a package that breaks this rule.
- Entries are stored or compressed with Deflate. A reader refuses other compression methods and encrypted entries.
- A reader refuses a package whose entries would unpack to more than 2 GiB.
- A reader ignores entries it does not know. A program that re-saves a package keeps them.

## Data is CBOR

The CBOR files follow these rules:

- **Deterministic encoding.** Writers use the core deterministic encoding of [RFC 8949, section 4.2.1](https://www.rfc-editor.org/rfc/rfc8949.html#section-4.2.1): integers in their shortest form, lengths always stated, and map keys in sorted order. The same content therefore always produces the same bytes, which keeps file hashes stable.
- **Integer keys.** Maps use small unsigned integers as keys, which keeps files small. Each format's page lists its keys and their names. Key `0` of the main entry's top-level map is the format version; nested maps number their own keys.
- **Unknown keys.** A reader skips keys it does not know. A program that re-saves a file keeps them.
- **Text** is UTF-8.
- **No floating-point numbers**, except where a format's page allows one (such as a tempo in beats per minute).

## Versions

Every main entry stores its version as `[major, minor]`: key `0` in the CBOR files, the `version` field in `skin.json`.

- A minor version adds optional keys only. A reader opens a file with a newer minor version and skips what it does not know.
- A major version may change or remove keys. A reader refuses a file with a newer major version than it supports, and says which version it found.
- Formats that use a date as their version instead of `[major, minor]` list their changes on a page in [docs/versions](../versions/README.md).
- **Conditional versioning.** Pure Typing files keep writing version `[1, 0]` with byte-identical output and identical chart identities. Writers emit `[2, 0]` for `.ortm` maps and `.ortr` replays only when VSRG features are used, and `[1, 1]` for `.orts` skins only when a `vsrg` section is present, or `[1, 2]` or `[1, 3]` only when a field added in that version is. A map with `audioReader` writes minor version `1`, and `.ortm` maps with a chart that states its `halves` or the scratch lanes of its layout write `[2, 2]`. Rhythm Judge replays are the exception: `[1, 1]` for Typing and `[2, 1]` for VSRG.

## Time

- Every time is a whole number of ticks. Times may be negative, for example a note before the song's audio starts.
- Times lie within plus or minus (2^61 - 1) ticks.
- Time `0` of a chart is the start of the song's audio file.
- Lists of times sorted in order are stored as differences: the first value is the time itself, and each later value is the difference from the one before it. Small differences take fewer bytes in CBOR, and the lists compress well.

### Charts written in beats

StepMania, Etterna and BMS files give beats, tempos and stops instead of times. Their ticks are worked out in whole numbers only, so every program gets the same ones. Every rounding below is to the nearest, halves up: towards plus infinity, so -0.5 becomes 0.

1. **Numbers.** Each number of the file is read as the decimal it is and rounded once, to 12 digits after the point. After that, one beyond plus or minus 10^12 counts as that. A number that is not finite as a double-precision number is not read, and one that is 0 there is 0.
2. **Places in StepMania and Etterna files.** As in Etterna, everything stands on a whole 48th of a beat. The beat of a tempo, a stop, a delay, a warp or a stretch of fakes is rounded to one. Line `i` of the `n` lines of a measure, both counted from 0, stands `192 × i / n` 48ths after the start of the measure, rounded, and a measure has 192 of them.
3. **Notes in StepMania and Etterna files.** A lane holds one tap, mine or start of a hold on a 48th: of several, the last in the file. The end of a hold belongs to the last start on an earlier 48th of its lane, and is passed over when that start has an end already. A hold without an end is no note. A hold whose end gets the same tick as its start is a tap.
4. **Places in BMS files.** Object `i` of the `n` objects of a line stands `i / n` of the measure after its start. This stays an exact fraction, such as a third. A measure is 4 beats times its length, which is 1 where the file states none, one of 0 or less, or one above 1024. A length above 0 that rounds to 0 is 0.
5. **Tempos.** The first tempo also runs before its beat. A StepMania or Etterna chart without one has 60, and a BMS chart starts with `#BPM`, or 130. A tempo that is 0 or less after rounding is ignored, except that `.sm` files can go below 0 ([below](#tempos-and-stops-of-sm-files)). Of several on one beat, the last one written counts. A tempo equal to the one that already runs changes nothing.
6. **Stops and delays.** A stop holds back what comes after its beat, not what is on it. A delay (`#DELAYS`) holds back what is on its beat too. One that is 0 or less after rounding is ignored, except for stops below 0 in `.sm` files. On one 48th of a StepMania or Etterna file a stop and a delay both count, but only one of each. BMS stops on one beat add up. A BMS stop of 48 units lasts one beat, at the tempo that runs from its beat on, and at most 10^12 seconds.
7. **Lengths.** The song offset, each stretch of one tempo and each stop or delay are rounded once, to a picosecond. A stretch ends at the next tempo and where a warp starts, and a new one starts where a warp ends. Beat 0 of a StepMania chart is at minus the offset, and that of a BMS chart at 0.
8. **Times.** The time of a note is the start of its stretch, plus the stops on earlier beats, plus the delays on earlier beats and on its own, plus the way from the start of the stretch to the note, which is not rounded on its own. In a warp there is no way. The sum is rounded once, to a tick, and set to the limit of times, with its sign, if it is beyond it.

So a song offset that changes by a whole number of ticks moves every note by exactly that, and stating a tempo again moves none.

#### Lists of StepMania and Etterna files

- `//` and what follows it on its line are left out first. A tag `#NAME:value;` without its `;` ends before the next `#` that has only spaces, tabs or nothing in front of it, back to the start of its line or to a `:`. A `#` right behind a `:` belongs to the value.
- A list holds entries `beat=value`, separated by commas. Of each side only the number it starts with counts, as in `#OFFSET`: `120.000.5` is 120, and `inf` is 10^12. An entry without a number on each side, or with a second `=`, is ignored. Of a tag that is there twice the last one counts. `#FREEZES` is another name of `#STOPS` in `.sm` files.
- Of several entries of a list on one 48th, the last one in the file counts. Only the tempos and stops of `.sm` files are put in the order of their beats as written first, those of one beat in the order of the file.
- `.ssc` files: tempos and stops before beat 0 are ignored.
- A delay before beat 0 makes the whole chart later. A warp that starts before beat 0 starts at the time that the first tempo gives its beat, and ends on beat 0 at the earliest.
- **What a `.ssc` chart takes from its song.** A chart with an entry of its own that is not ignored, in `#BPMS`, `#STOPS`, `#DELAYS`, `#WARPS`, `#FAKES` or `#SCROLLS`, or with any in `#TIMESIGNATURES`, `#TICKCOUNTS`, `#COMBOS`, `#SPEEDS` or `#LABELS`, takes nothing of all these from the song, only the offset where it has none itself. Every other chart takes everything from the song, the offset too, and so does every chart of a file whose `#VERSION` is below 0.7. A song without a tempo has those of the first chart that has some.

#### Warps

The beats of a warp take no time: every 48th from its start to its end has the time of its start, plus the stops and delays in between by rules 6 and 8. A tempo in a warp counts from its end on. Beats in several warps are left out once.

- `.ssc` files list them in `#WARPS` with their length in beats. It is rounded to whole 48ths on its own, and a warp of 0 of them is none. One that is 0 or less is ignored. In a file whose `#VERSION` is below 0.7, a value above the beat of the warp is the beat of its end instead, and its length is the difference.
- `.sm` files have none of their own. They come from the next section.

#### Tempos and stops of `.sm` files

A tempo below 0 and a stop below 0 take time back, and a tempo above 9,999,999 takes none. Etterna turns them into warps, and so do these steps. They use the beats as they are written, and seconds in whole picoseconds.

1. Every stop before beat 0 makes beat 0 later by its length, or earlier if it is below 0. It is no stop of the chart.
2. The chart starts with the last tempo on beat 0 or before it. Without one, the first tempo is ignored if there is another, and the chart starts with the next. A starting tempo that is below 0 or above 9,999,999 runs in these steps, but is no tempo of the chart.
3. Go through the later tempos and the other stops by beat, on one beat the tempos first. Outside a warp, a tempo from 0 to 9,999,999 and a stop above 0 are what they are. Any other tempo starts a warp in which 0 seconds are missing, and a stop below 0 starts one in which its length is missing.
4. In a warp, first look at the way from the last tempo or stop, wherever it was, to this one: `beats × 60 / tempo` seconds, rounded, which is below 0 for a tempo below 0; 0 for one above 9,999,999. If it is longer than what is missing, the warp ended `missing × tempo / 60` beats after that last one, rounded to 12 digits after the point, and this tempo or stop is outside it. Otherwise subtract the way from what is missing.
5. A stop in a warp that is longer than what is missing ends the warp on its beat, and what is left of it is a stop there. If the tempo that runs is below 0 or above 9,999,999, a new warp starts on that beat, with 0 seconds missing. Any other stop is only subtracted from what is missing.
6. A tempo in a warp starts to run in these steps. It is no tempo of the chart, but when the warp ends, the one that runs then, if it is from 0 to 9,999,999, is one on the 48th of the start of the warp.
7. After the last of them, a warp ends as in step 4, however long the way is. With a tempo below 0 or above 9,999,999 it never ends.

A warp starts on the 48th of its start, and its length is rounded to whole 48ths on its own. More than 10^12 seconds are never missing.

#### Notes that are not judged

What Etterna does not judge is no note. After rule 3, these are left out:

- a tap, a mine or a hold that starts in a warp, on its start too but not on its end, unless a stop or a delay is on the same 48th. Only the warp with the last start on that 48th or before it is asked, even if an earlier one is longer;
- a tap, a mine or a hold that starts in a stretch of `#FAKES`, which `.ssc` files list like warps, always with a length. A stop or a delay changes nothing here.

The start of a hold decides for all of it. An end in a warp has the time of its 48th like any other. Signs other than `1`, `2`, `3`, `4` and `M` or `m` are not read, so lifts (`L`) and fakes (`F`) are no notes either.

## Keys

Notes use the 41 keys of a keyboard, numbered by position, row by row:

| Row | Keys (numbers) |
|---|---|
| Top | Q W E R T Y U I O P (0 to 9) |
| Middle | A S D F G H J K L ; (10 to 19) |
| Bottom | Z X C V B N M , . / (20 to 29) |
| Number | 1 2 3 4 5 6 7 8 9 0 (30 to 39) |
| Space | Space (40) |

A key number names a position, not a character: on another keyboard layout the player presses the key in that position. Other characters, such as accented letters or punctuation outside those keys, appear only in the text of typing sections.

VSRG charts (format version 2.0) number vertical lanes from `0` to `keyCount - 1`, where `keyCount` is between `1` and `18`. Each lane is either a normal key (`0`) or a scratch lane (`1`), and the lanes can form two halves (see the map format's [lane layout](ortm.md#lane-layout)).

## Identity and integrity

- A chart's **identity** is the SHA-256 hash of its play data as the [map format](ortm.md#chart-identity) stores it: the exact stored bytes of the map's timing points, followed by the exact stored bytes of the chart's play map (overall difficulty, notes and typing sections). Replays, scores and storyboards use it to name the chart they belong to. Changing a note, a typing section, the overall difficulty or a timing point gives a new identity, so a changed chart never matches an old replay. Renaming a chart, or changing its online id, background or hitsounds, does not. A package hashes every chart against its one shared timing list, so a mounted measure chart (BMS or PMS), which is hashed with its own timing, can have another identity there.
- A chart also has a [notes identity](notes-identity.md), made only from what is judged. It is a draft, and nothing stored uses it.
- A replay package stores the SHA-256 hash of its `replay.cbor` entry in a second entry, `replay.sha256`, so damage is detected on opening.

## Ratings of a folder of maps

A program that lists maps gets the difficulty song select shows from the game itself, so that it needs no copy of the formula:

```sh
OpenRT --write-map-ratings <folder> <file>
```

It opens no window and reads every `.rtm` file in the folder and below, without writing there and without touching the library, settings or database. The file is UTF-8 with LF line ends, one JSON object per chart, sorted by chart identity:

```json
{"chart": "<64 hex characters>", "formula": "<name of the calculator and its model>", "rating": 4.25}
```

- `chart` is the chart's [identity](ortm.md#chart-identity) after conversion. A chart in several files is written once.
- `formula` changes whenever a number could change. Numbers with different formulas do not compare.
- `rating` is the Rhythm Rating at normal speed, unrounded, and `null` where the formula gives no number. Song select cuts it to two decimals.

A map or difficulty that cannot be read or converted is named on standard error and left out. A whole map is left out when its JSON files are stated at more than 64 MiB, when one of its charts is over a limit of the [map format](ortm.md), or when it changes during the run. The exit code is `0` when nothing was left out, `1` when something was, `4` when the folder, the rating model or the file cannot be used, and `64` for a wrong command line.

## Converting to and from Rhythm Typer

- **Import.** Every value of a Rhythm Typer map, skin or replay that matters for play is kept. A value that OpenRT's own fields cannot hold exactly, such as a timing point time in fractional seconds, is kept beside it, so that converting back gives the original value. Note and typing section times are rounded once to the nearest tick; that is the only loss.
- **Export.** A converted map or skin plays the same in Rhythm Typer. A replay is rounded to the precision Rhythm Typer's replay format allows, in one place, at export.
- **Keys outside the 41.** A Rhythm Typer chart with notes on keys outside those 41 (`0` to `40`) is not converted; the importer lists the notes it could not place.
- **Storyboards** have no Rhythm Typer equivalent and are left out of an export.
