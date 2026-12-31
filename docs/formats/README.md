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

- A minor version adds optional keys, or note kinds for which an older reader leaves the chart out. A reader opens a file with a newer minor version and skips what it does not know.
- A major version may change or remove keys. A reader refuses a file with a newer major version than it supports, and says which version it found.
- Formats that use a date as their version instead of `[major, minor]` list their changes on a page in [docs/versions](../versions/README.md).
- **Conditional versioning.** Pure Typing files keep writing version `[1, 0]` with byte-identical output. Writers emit `[2, 0]` for `.ortm` maps and `.ortr` replays only when VSRG features are used, and `[1, 1]` for `.orts` skins only when a `vsrg` section is present, or `[1, 2]` or `[1, 3]` only when a field added in that version is. A map with `audioReader` writes minor version `1`, `.ortm` maps with a chart that states its `halves` or the scratch lanes of its layout write `[2, 2]`, and those with a roll `[2, 3]`. Rhythm Judge replays are the exception: `[1, 1]` for Typing and `[2, 1]` for VSRG.

## Time

- Every time is a whole number of ticks. Times may be negative, for example a note before the song's audio starts.
- Times lie within plus or minus (2^61 - 1) ticks.
- Time `0` of a chart is the start of the song's audio file.
- Lists of times sorted in order are stored as differences: the first value is the time itself, and each later value is the difference from the one before it. Small differences take fewer bytes in CBOR, and the lists compress well.

### Charts written in beats

StepMania, Etterna and BMS files give beats, tempos and stops instead of times. Their ticks are worked out in whole numbers only, so every program gets the same ones. Every rounding below is to the nearest, halves up: towards plus infinity, so -0.5 becomes 0.

1. **Numbers.** Each number of the file is read as the decimal it is and rounded once, to 12 digits after the point. After that, one beyond plus or minus 10^12 counts as that. A number that is not finite as a double-precision number is not read, and one that is 0 there is 0. In StepMania and Etterna files, one that is not finite as a single-precision number is 0.
2. **Places in StepMania and Etterna files.** As in Etterna, everything stands on a whole 48th of a beat. The beat of a tempo, a stop, a delay, a warp or a stretch of fakes is rounded to one, with halves away from beat 0: -1.5 of 48ths becomes -2. Line `i` of the `n` lines of a measure, both counted from 0, stands `192 × i / n` 48ths after the start of the measure, rounded, and a measure has 192 of them.
3. **Notes in StepMania and Etterna files.** A lane holds one tap, mine, start of a hold or a roll, lift, fake or sound on a 48th: of several, the last in the file. The end of a hold or a roll belongs to the last start on an earlier 48th of its lane, whichever of the two that starts, and is passed over when that start has an end already. A hold or a roll without an end is no note. One whose end gets the same tick as its start is a tap. A program that has no rolls gives a chart with one no [identity](notes-identity.md), instead of reading the roll as a hold.
4. **Places in BMS files.** Object `i` of the `n` objects of a line stands `i / n` of the measure after its start. This stays an exact fraction, such as a third. A measure is 4 beats times its length, which is 1 where the file states none, one of 0 or less, or one above 1024. A length above 0 that rounds to 0 is 0.
5. **Tempos.** The first tempo also runs before its beat. A StepMania or Etterna chart without one has 60, and a BMS chart starts with `#BPM`, or 130. A tempo that is 0 or less after rounding is ignored, except that `.sm` files can go below 0 ([below](#tempos-and-stops-of-sm-files)). Of several on one beat, the last one written counts. A tempo equal to the one that already runs changes nothing. For StepMania and Etterna files, [Lists as Etterna keeps them](#lists-as-etterna-keeps-them) says more exactly which tempos stay.
6. **Stops and delays.** A stop holds back what comes after its beat, not what is on it. A delay (`#DELAYS`) holds back what is on its beat too. One that is 0 or less after rounding is ignored, except for stops below 0 in `.sm` files. On one 48th of a StepMania or Etterna file a stop and a delay both count, but only one of each. BMS stops on one beat add up. A BMS stop of 48 units lasts one beat, at the tempo that runs from its beat on, and at most 10^12 seconds.
7. **Lengths.** The song offset, each stretch of one tempo and each stop or delay are rounded once, to a picosecond. A stretch ends at the next tempo and where a warp starts, and a new one starts where a warp ends. Beat 0 of a StepMania chart is at minus the offset, and that of a BMS chart at 0.
8. **Times.** The time of a note is the start of its stretch, plus the stops on earlier beats, plus the delays on earlier beats and on its own, plus the way from the start of the stretch to the note, which is not rounded on its own. In a warp there is no way. The sum is rounded once, to a tick, and set to the limit of times, with its sign, if it is beyond it.

So a song offset that changes by a whole number of ticks moves every note by exactly that, and stating a tempo again moves none.

#### Which lists a StepMania or Etterna chart is played by

How the lists are read from the bytes of a file, and which of their entries stay, is said [at the end](#the-text-of-stepmania-and-etterna-files) of this part.

- A `.sm` file has one timing for all its charts. Its lists are `#BPMS`, `#STOPS`, also called `#FREEZES`, and `#DELAYS`.
- A `.ssc` file has lists of its song and may have lists of each chart: `#BPMS`, `#STOPS`, `#DELAYS`, `#WARPS`, `#FAKES` and `#SCROLLS`. Tempos, stops and scroll speeds before beat 0 are ignored.
- A delay before beat 0 makes the whole chart later. A warp that starts before beat 0 starts at the time that the first tempo gives its beat, and ends on beat 0 at the earliest.
- **What a `.ssc` chart takes from its song.** A chart that has a timing of its own takes nothing from the song but the offset, and that only where it states none itself. Every other chart takes everything from the song, the offset too, even if it states one. A chart has a timing of its own when at least one entry stays in its lists, or when it has at least one of these entries: `#TIMESIGNATURES` with three sides or more, a beat of 0 or more, and a whole number of 1 or more at the start of the second and of the third; `#SPEEDS` with three sides or more, and 0 or more as first and third; `#LABELS` with two sides and a beat of 0 or more; `#TICKCOUNTS` with two sides; `#COMBOS` with two sides or more.

#### Warps

The beats of a warp take no time: every 48th from its start to its end has the time of its start, plus the stops and delays in between by rules 6 and 8. A tempo in a warp counts from its end on. Beats in several warps are left out once.

- `.ssc` files list them in `#WARPS` with their length in beats. A length of 0 or less is ignored, and any other is rounded to whole 48ths on its own. A warp of 0 of them takes no beat away, except from its start to beat 0 if it starts before that, but it can stay in the list and hide an earlier warp ([below](#notes-that-are-not-judged)). Where the `#VERSION` is below 0.7, a value above the beat of the warp is the beat of its end instead, and its length is the difference.
- `.sm` files have none of their own. They come from the next section.

#### Tempos and stops of `.sm` files

A tempo below 0 and a stop below 0 take time back, and a tempo above 9,999,999 takes none. Etterna turns them into warps, and so do these steps. They use the beats as they are written, and seconds in whole picoseconds.

1. Every stop before beat 0 makes beat 0 later by its length, or earlier if it is below 0. It is no stop of the chart.
2. The chart starts with the last tempo on beat 0 or before it. Without one, the first tempo is ignored if there is another, and the chart starts with the next. A starting tempo that is below 0 or above 9,999,999 runs in these steps, but is no tempo of the chart.
3. Go through the later tempos and the other stops by beat, on one beat the tempos first. Outside a warp, a tempo from 0 to 9,999,999 and a stop above 0 are what they are. Any other tempo starts a warp in which 0 seconds are missing, and a stop below 0 starts one in which its length is missing.
4. In a warp, first look at the way to this tempo or stop from the start of the warp or, if there is one, from the last tempo in it: `beats × 60 / tempo` seconds, rounded, which is below 0 for a tempo below 0; 0 for one above 9,999,999. The *rest* is what is missing minus this way. If it is below 0, the warp ended `missing × tempo / 60` beats after the start of the way, which is not rounded on its own, and this tempo or stop is outside it.
5. A stop above 0 in a warp that is longer than the rest ends the warp on its beat, and is a stop there that is shorter by the rest. If the tempo that runs is below 0 or above 9,999,999, a new warp starts on that beat, with 0 seconds missing. Any other stop is subtracted from what is missing, so one below 0 adds its length to it, and the way still counts from the same place.
6. A tempo in a warp starts to run in these steps, and the rest is then what is missing. It is no tempo of the chart, but when the warp ends, the one that runs then, if it is from 0 to 9,999,999, is one on the 48th of the start of the warp.
7. After the last of them, a warp ends `missing × tempo / 60` beats after the start of the warp or, if there is one, the last tempo in it, unrounded as in step 4. With a tempo below 0 or above 9,999,999 it never ends.

A warp starts on the 48th of its start. Its length is worked out from the beats as they are written and rounded once, to whole 48ths. More than 10^12 seconds are never missing. The tempos, stops and warps that these steps give are added to the lists of the chart in their order.

#### Notes that are not judged

What Etterna does not judge is no note. After rule 3, these are left out:

- a tap, a mine, a hold or a roll that starts in a warp, on its start too but not on its end, unless a stop or a delay is on the same 48th. Only the warp with the last start on that 48th or before it is asked, even if an earlier one is longer;
- a tap, a mine, a hold or a roll that starts in a stretch of `#FAKES`, which `.ssc` files list like warps, always with a length. A stop or a delay changes nothing here.

The start of a hold or a roll decides for all of it. An end in a warp has the time of its 48th like any other. Lifts (`L`), fakes (`F`) and sounds that play by themselves (`K`) are no notes either.

#### The text of StepMania and Etterna files

Etterna takes a file apart byte by byte, and so does OpenRT, because a slip in a file decides which notes it has. A byte order mark is passed over, and a file in UTF-16 is taken as if it were UTF-8. A *blank* is a space, a tab, a carriage return or a line feed.

**Tags.** A tag is `#NAME:part:part;`.

- Outside a tag, `#` starts one. `//` and everything up to the next line feed is passed over, and so are `\` with the byte behind it and every other byte.
- In a tag, `:` ends a part and `;` ends the last part and the tag. `\` makes the byte behind it an ordinary one. `//` means nothing.
- A `#` in a tag ends the tag, if only spaces and tabs stand between it and the last line feed or carriage return, or the start of the part, and if the byte right before it is no `:`. The part loses the blanks at its end, and the `#` starts the next tag. Any other `#` is an ordinary byte. The end of the file ends a tag too.
- The first part is the name, in which small letters count as large ones. The value is the second part, or nothing. Later parts do not count, except in the `#NOTES` of a `.sm` file and in words such as a title.

**Lists.** The entries of a list are separated by `,` and the sides of an entry by `=`. Empty entries and empty sides do not count, so `,,0==125,` has one entry with two sides. An entry of `#BPMS`, `#STOPS`, `#DELAYS`, `#WARPS` or `#FAKES` that has not exactly two sides is ignored, and one of `#SCROLLS` that has fewer.

**Numbers.** Only what a text starts with counts: blanks, a sign, digits `0` to `9` with or without a point among or beside them, and `e` or `E` with a sign and digits. So `120.000.5` is 120. A text that starts with no number is 0, and so are `inf` and `nan`. In the lists `#DELAYS`, `#FAKES`, `#TIMESIGNATURES` and `#SPEEDS`, and in the `#BPMS` and `#STOPS` of a `.sm` file, a beat that starts or ends with `r` or `R` is meant to count rows. Etterna makes it negative instead: `96r` is beat -96.

**Tags of a `.sm` file.** The timing is that of the whole file, also for the charts in front of it. Of `#OFFSET`, `#BPMS` and `#STOPS` or `#FREEZES` the last one counts, and an empty one too. Each `#DELAYS` adds to those before it. A chart is a `#NOTES` or `#NOTES2` with at least seven parts, its name included: the second is its kind, and the seventh has its notes.

**Tags of a `.ssc` file.** The order of the tags matters:

- `#NOTEDATA` starts a chart. The tags behind it belong to the chart, up to a `#NOTES` or `#NOTES2`, whose value has its notes and ends it. `#STEPFILENAME` ends it too, without notes. All other tags belong to the song, also those behind a chart, and a chart is played by the song as it is at the end of the file. A chart that does not end is none, and neither are notes outside a chart.
- `#VERSION` counts for the tags behind it, also when it stands in a chart, and up to the next one. An empty one is 0. Without one the version is a new one. It is compared with 0.7 in single precision. Below 0.7, all tags of a chart that say something about its times are ignored, its offset too.
- A chart starts with the offset that the song has at its `#NOTEDATA`.
- Of `#OFFSET` the last one counts. The lists of a second tag of a name add to those of the first.
- A `#BPMS` in a chart, of any version, also adds its tempos to the song, if that has none by then.

**Notes.**

- First, the blanks and bytes of 0 at both ends of the notes are taken away. So a comma behind blanks only is not the end of a measure. Then each `//` is left out with the rest of its line and the line feed. So a comment behind a line of notes joins the next line to it.
- Measures are separated by `,`. Nothing between two commas is no measure. Blanks between them are a measure without notes.
- Lines are separated by line feeds and lose the blanks and bytes of 0 at both ends. A line that is empty then is none.
- Each byte of a line is one lane, from the first on: `1` is a tap, `2` starts a hold and `4` a roll, `3` ends either, `M` is a mine, `L` a lift, `F` a fake and `K` a sound that plays by itself. Any other byte is nothing. If `[` follows, everything up to the next `]`, or to the end of the line, is passed over. A short line fills the first lanes, and what is too long is left out.

#### Lists as Etterna keeps them

Etterna compares each entry with the list as it is by then, so the order of the entries matters. In `.ssc` files, and for all delays, it is that of the file. The first entry of a list always stays, also a warp or a stretch of fakes that is 0 of 48ths long. When a chart has a timing of its own, its lists are gone through once more in the order of their 48ths, and the entries added to empty lists by the same rules. Two tempos are the same when they are at most 0.00006 apart, two scroll speeds, stops or delays when they are at most 0.000001 apart, and two warps or stretches of fakes when they are equally long.

- **A stop, a delay, a warp or a stretch of fakes** takes the place of the one on its 48th, if it is not the same. A warp or a stretch of 0 of 48ths takes the one on its 48th away and does not stay itself.
- **A tempo or a scroll speed** is compared with two others. The one that *runs* is the last one on an earlier 48th, or the first of the list if there is none. The *next* is the first one on a later 48th; for an entry in front of all others it is the second of the list.
  - If it is the same as the one that runs, it is not added. The one on its own 48th is removed, unless that is the one that runs, and so is the next, if that is the same too.
  - If it is the same as the next only, the next is moved to its 48th, and the one there is removed.
  - Otherwise it takes the place of the one on its 48th, or is added.

#### Where OpenRT differs from Etterna on purpose

- Etterna adds up times in single precision, which moves notes by up to some milliseconds and can put the end of a warp one 48th earlier or later. OpenRT calculates exactly.
- A tap, a mine, a lift or a fake inside a hold or a roll leaves it as it is. In Etterna it is lost.
- A number in hexadecimal is 0, and so is one that rounds to 0 at 12 digits after the point.
- A `.sm` file whose tempos, from the one it starts with on, are all below 0 or above 9,999,999 has 60 BPM. Etterna does the same when there is only one, and else runs the last of them.
- A tempo or scroll speed that is the same as the second one of its list is moved as the rule above says, also when it is written on the 48th of the first one or in front of it. Etterna then keeps the first one in front of it in the list.
- The kinds `dance-couple` and `para-single` of `.sm` files are not read. Etterna takes them for `dance-double` and `pump-single`.
- A file that is too large is not read, and beats, times and tempos end at the limit of rule 1.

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

- A chart's **identity** is the SHA-256 hash of a text that lists what is judged of it: how many lanes it has, its notes and its typing sections ([Notes identity](notes-identity.md)). Replays, scores and storyboards use it to name the chart they belong to. Changing a note or a typing section gives a new identity, so a changed chart never matches an old replay. Changing the overall difficulty, a tempo, a scroll speed, a name, a background or a hitsound does not, and neither does moving the whole chart in its song. The same notes have one identity in every format they come in.
- A replay package stores the SHA-256 hash of its `replay.cbor` entry in a second entry, `replay.sha256`, so damage is detected on opening.

## Ratings of a folder of maps

A program that lists maps gets the difficulty song select shows from the game itself, so that it needs no copy of the formula:

```sh
OpenRT --write-map-ratings <folder> <file>
```

It opens no window and reads every `.rtm` file in the folder and below, without writing there and without touching the library, settings or database. The file is UTF-8 with LF line ends, one JSON object per chart, sorted by chart identity and then by rating hash:

```json
{"chart": "<64 hex characters>", "ratingHash": "<32 hex characters>", "formula": "<name of the calculator and its model>", "rating": 4.25}
```

- `chart` is the chart's [identity](notes-identity.md).
- `ratingHash` stands for what the rating reads and the identity leaves out, such as the tempo ([below](#the-rating-hash)). Charts with one identity and one rating hash have one rating and are written once.
- `formula` changes whenever a number could change. Numbers with different formulas do not compare.
- `rating` is the Rhythm Rating at normal speed, unrounded, and `null` where the formula gives no number. Song select cuts it to two decimals.

A map or difficulty that cannot be read or converted, and a difficulty without an identity, is named on standard error and left out. A whole map is left out when its JSON files are stated at more than 64 MiB, when one of its charts is over a limit of the [map format](ortm.md), or when it changes during the run. The exit code is `0` when nothing was left out, `1` when something was, `4` when the folder, the rating model or the file cannot be used, and `64` for a wrong command line.

### The rating hash

The identity of a chart says what is judged. Its rating also reads the overall difficulty, the tempo, where the notes lie on the beat and in what order the notes of a chord are written, so two charts with one identity can have two ratings. The rating hash is the first 16 bytes of a SHA-256, as 32 lowercase hex digits, over these bytes. Integers are big-endian and signed unless stated, floating-point numbers are IEEE 754 doubles, times without another unit are ticks:

1. The overall difficulty (8 bytes, double), the scratch lanes as a mask with bit `i` for lane `i` (8 bytes, unsigned), and the halves the lanes are played in, `1` or `2` (1 byte). A RhythmTyper chart has the mask `0` and `1`.
2. The number of timing points (4 bytes), then for each its start [in seconds](ortm.md#timing-points) and its tempo (8 bytes each, doubles) and its beat unit (4 bytes).
3. The number of notes (4 bytes), then for each, by start and with equal starts in the order of the chart, its start and its end (8 bytes each), its lane or key, its kind and its hold flags (1 byte each). The end of a note without a length (not a hold or a roll) is its start, and the flags of any note that is no hold are `0`. A hold of a RhythmTyper map whose file gives a `duration` and no `endTime` has the end `-9223372036854775808`, because the rating does not work its end out.
4. The number of typing sections (4 bytes), then for each in the order of the chart its start and its end (8 bytes each), the length of its text in bytes (4 bytes) and the text in UTF-8.

## Converting to and from Rhythm Typer

- **Import.** Every value of a Rhythm Typer map, skin or replay that matters for play is kept. A value that OpenRT's own fields cannot hold exactly, such as a timing point time in fractional seconds, is kept beside it, so that converting back gives the original value. Note and typing section times are rounded once to the nearest tick; that is the only loss.
- **Export.** A converted map or skin plays the same in Rhythm Typer. A replay is rounded to the precision Rhythm Typer's replay format allows, in one place, at export.
- **Keys outside the 41.** A Rhythm Typer chart with notes on keys outside those 41 (`0` to `40`) is not converted; the importer lists the notes it could not place.
- **Storyboards** have no Rhythm Typer equivalent and are left out of an export.
