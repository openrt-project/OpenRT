# Map format (`.ortm`)

An `.ortm` file is a map: a song, one or more charts, and the images that go with them. A chart can have a song of its own in place of the map's. This page defines versions 1.0, 1.1, 2.0, 2.1, 2.2 and 2.3 of the format.

Pure Typing maps (no VSRG charts, no mines or rolls, no scroll velocities, no per-chart timing overrides and no scratch lanes) write version `[1, 0]` and omit play map keys 10 to 14, producing byte-identical files. Maps using any of those features write version `[2, 0]`. A map with `audioReader` writes minor version `1`, a map with a chart that states `halves` or `layoutScratches` writes `[2, 2]`, and a map with a roll writes `[2, 3]`. Of several, the highest counts. Readers accept major versions `1` and `2` and refuse any major version above `2`.

The rules every OpenRT format shares (zip packages, CBOR encoding, integer keys, versions, ticks, delta-encoded time lists, key numbers, chart identity) are on the [formats overview](README.md). This page does not repeat them. It lists what is specific to maps.

Maps convert to and from Rhythm Typer `.rtm` files. [Converting to and from Rhythm Typer](#converting-to-and-from-rhythm-typer) lists every field.

## Contents

1. [The package](#the-package)
2. [`map.cbor`](#mapcbor)
3. [Audio of StepMania maps](#audio-of-stepmania-maps)
4. [Timing points](#timing-points)
5. [Charts](#charts)
6. [Chart identity](#chart-identity)
7. [Converting to and from Rhythm Typer](#converting-to-and-from-rhythm-typer)
8. [Worked example](#worked-example)
9. [Validation](#validation)

## The package

An `.ortm` file is a zip package with the rules in the [overview](README.md#every-file-is-a-zip-package). Its entries are:

| Entry | Required | What it is |
|---|---|---|
| `map.cbor` | Yes | The map: its metadata, timing points and charts. |
| An audio file | Yes | The song. `map.cbor` names it. |
| More audio files | No | Songs of single charts. `map.cbor` names them. |
| Image files | No | Backgrounds. `map.cbor` names them. |
| A video file | No | A background video. `map.cbor` names it. |
| `storyboard/` | No | A folder that holds what an `.ortb` package holds. |
| `hitsounds/` | No | The map's own [hit sound files](#hit-sound-files). |
| Any other entry | No | Ignored by readers. A program that re-saves the package keeps it. |

How the map points to its entries:

- **Audio, backgrounds, video.** `map.cbor` stores the entry's full name, for example `audio.ogg` or `images/bg.png`. A reader matches the name exactly, with the same upper and lower case. It does not search by file name or by extension.
- **Hit sounds.** `map.cbor` has no key for them. A map brings its own when an entry under `hitsounds/` has the name of a hit sound; see [Hit sound files](#hit-sound-files).
- **Storyboard.** `map.cbor` has no key for it. A map has a storyboard when the entry `storyboard/storyboard.cbor` exists. This version of the map format defines nothing else about it; the [storyboard format](ortb.md) does.
- **Video.** The format can name a video and where it starts (keys 14 and 15 of `map.cbor`). OpenRT does not play videos yet. The reference is kept so that a map converted from Rhythm Typer converts back unchanged.

Maps converted from Rhythm Typer use `.mp3`, `.ogg` or `.wav` audio and `.jpg`, `.jpeg`, `.png` or `.webp` images. The format itself does not restrict the type; a reader that cannot decode a file treats it as missing (see [Validation](#validation)).

Limits, on top of the [2 GiB package limit](README.md#every-file-is-a-zip-package):

| Limit | Value |
|---|---|
| Size of `map.cbor` once unpacked | 64 MiB |
| Charts in one map | 64 |
| Notes in one chart | 1,000,000 |
| Typing sections in one chart | 10,000 |
| Timing points in one map or chart override | 100,000 |
| Scroll velocity changes in one chart | 100,000 |
| Length of one text value | 65,536 bytes of UTF-8 |
| Length of an entry name | 255 bytes of UTF-8 |
| Nesting depth of CBOR values | 8 |

A reader that meets a larger value refuses the map (`ERR_ORTM_LIMIT_EXCEEDED`). Because CBOR states every length before the data, a reader also refuses an array or text whose stated length is larger than the bytes left in `map.cbor`, before it allocates anything for it.

## `map.cbor`

`map.cbor` is one CBOR map with integer keys. Key `0` is the version: `[1, 0]` for pure Typing maps and `[2, 0]` for maps that use VSRG features, mines, rolls, scroll velocities, per-chart timing overrides or scratch lanes. A map with `audioReader` writes minor version `1`, one with a chart that states `halves` or `layoutScratches` minor version `2`, and one with a roll minor version `3`. The [shared CBOR rules](README.md#data-is-cbor) apply, with one addition for numbers:

- **Floats.** The format uses floating-point numbers in four places: the tempo of a timing point (`bpm`), a chart's `overallDifficulty`, the `exactSeconds` of a timing point, and the multiplier of a scroll velocity point (`scrollVelocities`). A writer always writes these as CBOR floats, even when the value is whole (`120.0`, not `120`), so one value has exactly one encoding. Writers normalize `-0.0` to `+0.0` (`0xF90000`), and finite floats use the shortest lossless IEEE-754 width per [RFC 8949, section 4.2.1](https://www.rfc-editor.org/rfc/rfc8949.html#section-4.2.1). NaN and infinity are not allowed. The one other place is the copied [hitsounds](#hitsounds) column, which keeps whatever numbers Rhythm Typer wrote: a whole number is a CBOR integer, any other number is a CBOR float.

Types used in the tables below: *uint* is a non-negative integer, *int* is any integer, *text* is a UTF-8 string, *bytes* is a CBOR byte string, *array* is a CBOR list.

Optional keys are left out when they have no value. A writer must not write an empty text, an empty array, `false`, or a default in their place, because that would give one map two possible encodings.

### Map keys

| Key | Name | Type | Required | Meaning |
|---|---|---|---|---|
| 0 | `version` | array of 2 uint | Yes | `[major, minor]`. |
| 1 | `title` | text | Yes | The song title, in its original script. |
| 2 | `titleRomanized` | text | No | The title in Latin letters, for readers who cannot read the original script. |
| 3 | `artist` | text | Yes | The artist, in the original script. |
| 4 | `artistRomanized` | text | No | The artist in Latin letters. |
| 5 | `mapper` | text | Yes | Who made the charts. |
| 6 | `source` | text | No | Where the song comes from, for example an album, show or game. |
| 7 | `description` | text | No | Free text from the mapper. |
| 8 | `tags` | array of text | No | Search words. A tag contains no whitespace. Left out when there are none. |
| 9 | `language` | text | No | The language of the song, as a lowercase English word such as `japanese`. |
| 10 | `explicit` | bool | No | `true` when the song has explicit content. Left out when `false`. |
| 11 | `onlineId` | text | No | The map's id on an online map site. Opaque text; OpenRT does not interpret it. |
| 12 | `audio` | text | Yes | Entry name of the audio file. |
| 13 | `backgrounds` | array of text | No | Entry names of background images, in order of preference. A chart can name its own (chart key 3). |
| 14 | `video` | text | No | Entry name of a video file. |
| 15 | `videoStart` | int | No | Tick of the song at which the video starts. Only used with key 14. |
| 16 | `previewTime` | int | No | Tick of the song where the song-list preview starts. Left out to start at the beginning. |
| 17 | `timingPoints` | array of maps | Yes | The tempo sections of the song. At least one. See [Timing points](#timing-points). |
| 18 | `charts` | array of maps | Yes | The charts, in the order the map lists them. At least one. See [Charts](#charts). |
| 19 | `audioReader` | uint | No | Whose decoding of the audio the chart times fit. `1` for a StepMania or Etterna map. Left out otherwise. See [Audio of StepMania maps](#audio-of-stepmania-maps). |

Keys 2, 4, 6 and 19 have no equivalent in Rhythm Typer. They are not part of a conversion to `.rtm`.

The map has no key for breaks, bookmarks or layers. The format does not store them (see [what is not kept](#what-is-not-kept)).

## Audio of StepMania maps

The audio entry is the song's file, unchanged. Where an MP3's sound starts depends on the program that decodes it: the encoder and the decoder each add silence at the start, the first frame may state how much, and programs differ in what they take off. StepMania and Etterna charts are timed against their own decoder, which takes nothing off.

A map with `audioReader` `1` is played that way. In an MP3:

- Nothing is taken off the start, whatever the first frame or an ID3 tag states.
- A first frame with an `Info` or `VBRI` tag is played as one frame of silence.
- A first frame with a `Xing` tag is not played. One with a `Xing` tag and a frame checksum is played.

Other audio formats are not affected. A reader that does not know the key, or a value other than `1`, ignores it and plays the audio as it decodes it. It is not part of a chart's identity.

## Timing points

A timing point starts a tempo section. The section lasts until the next point starts. The tempo section in force at a time `t` is the last point whose `time` is at or before `t`; for a `t` before the first point, it is the first point.

Each point is a CBOR map. Points are listed in order of `time`; points with the same `time` keep their listed order. Unlike the long note lists, each point stores its own absolute time. There are few points, and each one is its own map.

| Key | Name | Type | Required | Meaning |
|---|---|---|---|---|
| 1 | `time` | int | Yes | Start of the section, in ticks. |
| 2 | `bpm` | float | Yes | Tempo in beats per minute. Finite, 0 or more. A tempo of 0 means the section has no beat grid, and the star rating gives its notes no rhythm snap. |
| 3 | `meter` | array of 2 uint | No | `[beats per bar, beat unit]`, for example `[3, 4]` for three quarter-note beats. Left out for the default `[4, 4]`. Both numbers are 1 or more. |
| 4 | `exactSeconds` | float | No | The start of the section in seconds, exactly as the Rhythm Typer map wrote it. See below. |
| 5 | `secondsOnly` | bool | No | `true` when the Rhythm Typer point gave its start only in seconds. Left out otherwise. |

The beat unit sets the length of one beat: a beat lasts `60 / bpm * 4 / unit` seconds. With a unit of 4, that is `60 / bpm`.

### Keeping the exact Rhythm Typer time

Rhythm Typer stores a timing point's start in up to two fields: `time` in seconds as a fractional number (for example `18.779999999999998`), and `offset` in whole milliseconds. When both are present, `offset` is the start. Converting seconds to ticks rounds the value to the nearest tick, so the exact seconds cannot be rebuilt from `time` alone. The star rating (Rhythm Typer's difficulty number for a chart, which OpenRT computes with its own implementation of Rhythm Typer's formula) needs the original seconds, because a note that sits exactly on the edge of a rhythm-snap tolerance is decided by the last digits of the grid's start.

The three keys keep both values:

- `time` (key 1) is the start in ticks: the Rhythm Typer `offset` when the point has one, otherwise its `time` rounded to the nearest tick (halves away from zero), otherwise 0.
- `exactSeconds` (key 4) is the Rhythm Typer `time`, unchanged, when the point has one. A writer leaves it out when it equals `time` (key 1) divided by 10,000,000, computed as an IEEE 754 double, because it then adds nothing; this keeps one encoding per point.
- `secondsOnly` (key 5) is `true` when the point had no `offset`. Then key 1 is only a rounded copy of key 4.

A reader gets the start of a point **in seconds** for the star rating like this:

1. If `secondsOnly` is `true` and `exactSeconds` is present, use `exactSeconds`.
2. Otherwise use `time` divided by 10,000,000.

Everything else, such as drawing notes and playing, uses `time` in ticks.

A point made by OpenRT's own tools leaves out keys 4 and 5.

## Charts

Each entry of `charts` is a CBOR map. The tick `0` of a chart is the start of the song's audio.

A chart has two parts:

- The **play data** decides how the chart plays: the overall difficulty, the notes and the typing sections. It sits in one nested map under chart key 4, called the **play map**. The chart's [identity](#chart-identity) is made from its notes and typing sections.
- Everything else about the chart sits beside the play map in the chart map: its name, ids, background, hitsounds, the two halves of its lanes and the scratch lanes of its layout. These do not change the chart's identity.

### Chart keys

| Key | Name | Type | Required | Meaning |
|---|---|---|---|---|
| 1 | `name` | text | Yes | The difficulty's name, for example `Hard`. |
| 2 | `onlineId` | text | No | The chart's id on an online map site. Opaque text. |
| 3 | `background` | text | No | Entry name of this chart's own background image. Without it, the chart uses the map's `backgrounds`. |
| 4 | `play` | map | Yes | The play map: the chart's play data. See [Play map keys](#play-map-keys). |
| 5 | `hitsounds` | array | No | Rhythm Typer's per-note hitsounds, kept so that export gives them back. See [Hitsounds](#hitsounds). |
| 6 | `halves` | uint | No | `2` when the lanes of a VSRG chart form two halves, one for each hand, such as the two pads of dance-double or the two players of a BMS chart. Left out otherwise. The number of lanes is even, and the lane roles of the two halves mirror each other, with at most one scratch in each. See [Lane layout](#lane-layout). |
| 7 | `layoutScratches` | uint | No | Bit `i` set: lane `i` is a scratch in the layout a VSRG chart was made for, where the play map names none, such as the first lane of an osu!mania chart with `SpecialStyle: 1`. Left out when 0, and never beside `laneRoles`. |
| 8 | `sourceFileSha256` | text | No | 64 lowercase hexadecimal SHA-256 of the original chart file bytes from which this chart was read (such as `.osu`, `.sm`, `.ssc`, `.bms` or `.rtm.json`). Left out when empty. |
| 9 | `readingVersion` | text | No | Dated version of the chart reader that turned the source file into notes (see [Chart reading](../versions/chart-reading.md)). Left out when empty. |
| 10 | `sourceChart` | text | No | Deterministic selector of which chart inside a multi-chart source file (`.sm` or `.ssc`) this chart came from. Left out when empty. |
| 11 | `bmsMd5` | text | No | 32 lowercase hexadecimal MD5 of the original BMS/BME/BML/PMS chart file bytes. Left out for other formats or when empty. |
| 12 | `song` | map | No | What the chart has of its own song. See [A chart's own song](#a-charts-own-song). |

### A chart's own song

A map can hold charts of several songs, such as a pack. A chart that is played to another song than the map's carries chart key 12, a map with its own integer keys. A chart without it is played to the map's song with the map's preview point and video.

| Key | Name | Type | Required | Meaning |
|---|---|---|---|---|
| 1 | `audio` | text | No | Entry name of the chart's audio file. Without it, the chart plays the map's. |
| 2 | `previewTime` | int | No | Tick of the chart's song where the song-list preview starts. Only used with key 1; left out to start where a song without a preview point does. |
| 3 | `title` | text | No | The song's title, where it is not the map's. |
| 4 | `titleRomanized` | text | No | As map key 2, for key 3. |
| 5 | `artist` | text | No | The song's artist, where it is not the map's. |
| 6 | `artistRomanized` | text | No | As map key 4, for key 5. |
| 7 | `video` | text | No | Entry name of a video timed to the chart's song. A chart with its own audio and no video of its own has none: the map's video is timed to the map's song. |
| 8 | `videoStart` | int | No | Tick of the chart's song at which its video starts. Only used with key 7. |

A chart with its own song usually has its own timing points too (play map key 13). The song map is beside the play map, so it is not part of the chart's [identity](#chart-identity), and a map whose charts all share one song is written without it. A reader that does not know key 12 skips it and plays such a chart with the map's song.

A chart whose own audio entry is missing from the package, or cannot be read, has no music; the other charts are not affected. The map's audio entry may be missing only while some chart has its own audio that is there.

### Lane layout

A VSRG chart's lane layout is its number of lanes, its scratch lanes and whether it has two halves. A chart file states what it knows: `keyCount`, `laneRoles` or `layoutScratches`, and `halves`. The layout follows from them:

| What the file states | Layout | Name |
|---|---|---|
| No scratch lane, no `halves`, up to 10 lanes or an odd number | `n` lanes in one block | `4K`, `7K`, `8K`, `11K` |
| No scratch lane, no `halves`, 12, 14, 16 or 18 lanes | two halves | `6K Double`, `9K Double` |
| Scratch lanes, no `halves` | those lanes; a scratch as first and last lane forms two halves | `5K+1`, `7K+1`, `10K+2` |
| `halves` | two halves | `4K Double`, `9K Double` |

The second row is an assumption: osu!mania, whose files do not say it, plays a chart of more than 10 keys as two halves. A reader makes it when it is asked for the layout, and a writer never states `halves` because of it, so a package holds only what the chart's own file says.

Layouts with the same number of lanes play each other's charts: lane `i` of one is lane `i` of the other.

### Play map keys

The play map is a CBOR map with its own integer keys, numbered from 1.

| Key | Name | Type | Required | Meaning |
|---|---|---|---|---|
| 1 | `overallDifficulty` | float | Yes | The chart's overall difficulty (OD): how strict the hit windows are. Finite. |
| 2 | `noteStarts` | array of int | Yes | Start times of the notes, as differences. Empty when the chart has no notes. |
| 3 | `noteKeys` | bytes | Yes | The key number of each note, one byte per note. |
| 4 | `noteKinds` | bytes | No | The kind of each note, one byte per note. Left out when every note is a tap. |
| 5 | `holdLengths` | array of uint | When the chart has holds or rolls | The length of each hold and roll, in ticks. |
| 6 | `holdFlags` | bytes | No | Flags of each hold and roll, one byte each. Left out when every flag byte is 0. |
| 7 | `typingStarts` | array of int | When the chart has typing sections | Start times of the typing sections, as differences. |
| 8 | `typingLengths` | array of uint | Same | The length of each typing section, in ticks. |
| 9 | `typingTexts` | array of text | Same | The text of each typing section. |
| 10 | `mode` | uint | No (v2.0+) | Gameplay mode: `0` for Typing, `1` for VSRG. Omitted when `0` (Typing). |
| 11 | `keyCount` | uint | When `mode` is `1` (v2.0+) | Number of vertical lanes for VSRG charts (`1` to `18`). Omitted when `mode` is `0`. |
| 12 | `scrollVelocities` | array of `[int, float]` | No (v2.0+) | Scroll-velocity multiplier changes: each item is `[deltaTicks, multiplier]`, delta-encoded like `noteStarts`, with a finite float multiplier (may be `0` or negative). Omitted when empty. |
| 13 | `timingPoints` | array of maps | No (v2.0+) | Per-chart timing point override using the same map layout as `map[17]`. Omitted when the chart inherits `map[17]`. |
| 14 | `laneRoles` | array of uint | No (v2.0+) | Per-lane roles for VSRG charts, length `keyCount`, each entry `0` (normal) or `1` (scratch). Omitted when no lane is a scratch lane (`scratchMask == 0`). |

Keys 2 and 3 are always present, even for a chart with no notes (an empty array and an empty byte string). Keys 5 and 6 are left out when the chart has no holds and no rolls, and keys 7 to 9 when it has no typing sections. In version `[1, 0]` files, keys 10 to 14 are undefined and treated as unknown keys. In version `[2, 0]` files, pure Typing charts omit keys 10 to 14.

A reader skips keys it does not know in the chart map and in the play map. A chart with an unknown key in its play map has no [identity](#chart-identity); an unknown key in the chart map changes nothing about it.

### Hitsounds

Rhythm Typer stores a hitsound with every note. A hitsound does not change how a chart plays, but a map converted from Rhythm Typer must convert back unchanged, so the hitsounds are kept.

- Key 5 is an array with one item per note, in the order of the notes. Item `i` belongs to note `i`.
- Each item is the note's Rhythm Typer `hitsound` value, copied value by value: whole numbers, other numbers, text, booleans, lists and maps. A note without a hitsound gets `null`.
- Because the items are copies, their maps may use text keys, and the copy counts toward the nesting limit above.
- The key is left out when no note has a hitsound. Export then writes `null` for every note.
- The hitsounds are not part of the chart's identity.

### Hit sound files

A map can bring the sounds its hitsounds name, as entries under `hitsounds/`. All charts of the map share them. They are not listed in `map.cbor`, are not part of any chart's identity, and a reader that does not know them ignores them, as it does [any other entry](#the-package).

An entry is `hitsounds/<set>-<sound><number><extension>`:

| Part | Values |
|---|---|
| `<set>` | `normal`, `soft` or `drum`. |
| `<sound>` | `hitnormal`, `hitclap`, `hitwhistle`, `hitfinish`, or `sliderslide`, the sound that goes round while a hold is down. |
| `<number>` | Left out, or 1 to 999,999,999 without leading zeros, for a note whose hitsound has that `index`. Not used with `sliderslide`. |
| `<extension>` | `.wav`, `.ogg` or `.mp3`. |

Names are matched exactly, in lower case as shown. When one name has files in several formats, a reader takes the first of `.wav`, `.ogg`, `.mp3`. An entry of any other name, or in a folder below `hitsounds/`, is no hit sound.

Limits: a reader uses at most 2,000 of these files, none larger than 16 MiB, and at most 200 MiB of them together, and leaves out the rest. A file it leaves out, or cannot decode, counts as missing. A file under 100 bytes is silence on purpose, whatever it holds. A map without a file that the reader takes, by its name and size, counts as one without hit sound files.

### Why columns

A chart can hold thousands of notes. Writing each note as its own CBOR map would repeat a key for every field of every note. Instead, the play map stores one list per field, and the list position ties the lists together: item `i` of `noteStarts`, `noteKeys` and `noteKinds` all describe note `i`. Differences between sorted start times are small numbers, which CBOR writes in one byte, and a byte string of key numbers is one byte per note. The result is small before compression, and compresses well inside the zip.

### Notes

The notes are in order of start time. Notes with the same start time keep a fixed order, described below.

`noteKinds`, one byte per note:

| Byte | Kind | Meaning |
|---|---|---|
| 0 | Tap | One key press at one time. |
| 1 | Hold | A key pressed at the start and let go at the end. Has an entry in `holdLengths`. |
| 2 | Catch | A note at one time, like a tap, that keeps Rhythm Typer's note type `catch`. |
| 3 | Typing note | A single-key note that is judged but not drawn as a note, and answered with the typing sound. |
| 4 | Mine | (v2.0+) A hazard note that must not be hit. Has no hold length. |
| 5 | Roll (`roll`) | (v2.3+, VSRG charts only) A long note that is kept alive by pressing its key again and again; the [replay format](ortr.md#rolls) says how it is judged. Has an entry in `holdLengths`. |

Any other byte (or kind `4` or `5` in a version `[1, 0]` map, or kind `5` in a Typing chart) makes the chart invalid. A version of OpenRT that does not know a kind leaves the chart out.

`holdFlags`, one byte per hold and roll. A roll's byte is `0`. Each flag of a hold is one bit of the byte:

| Bit | Value | Name | Meaning |
|---|---|---|---|
| 0 | 1 | Catch start | Rhythm Typer's catch start. Kept for conversion; the replay format says how a ruleset judges it. |
| 1 | 2 | Catch end | Rhythm Typer's catch end. Kept for conversion; the replay format says how a ruleset judges it. |

Bits 2 to 7 are 0 in this version.

Key numbers in `noteKeys` are `0` to `40` for Typing charts (`mode` `0`), as in the [key table](README.md#keys), and `0` to `keyCount - 1` for VSRG charts (`mode` `1`).

### Rebuilding the notes

A reader rebuilds the notes of a chart like this. `n` is the length of `noteKeys`.

```text
time      = 0
holdIndex = 0
for i = 0 to n - 1:
    time = time + noteStarts[i]          // item 0 is the first start itself
    note.key   = noteKeys[i]
    note.kind  = noteKinds[i], or 0 (tap) when noteKinds is absent
    note.start = time
    if note.kind is hold or roll:
        note.end   = time + holdLengths[holdIndex]
        note.flags = holdFlags[holdIndex], or 0 when holdFlags is absent
        holdIndex  = holdIndex + 1
```

Rules that follow from this:

- `noteStarts[0]` is a time and can be negative. Every later item is a difference and is 0 or more, so the start times never go back.
- `noteStarts` and `noteKeys` have the same length. `noteKinds`, when present, has that length too.
- `holdLengths` has exactly one item per note of kind 1 or 5, and `holdFlags`, when present, has the same length. Holds and rolls are matched to the lengths in note order, not by start time.
- **Notes with the same start time.** Item `i` comes before item `i + 1`. The list order is the order in which the notes are read, and it is part of the chart: the star rating reads the keys of a chord in that order, and a different order can give a different rating. A writer must therefore write notes with equal start times in the order they should be read; when it sorts, it uses a stable sort. A reader must not reorder them.

### Typing sections

A typing section is a stretch where the player types a text. It is stored in the three typing columns, again by list position:

```text
time = 0
for i = 0 to count - 1:
    time = time + typingStarts[i]
    section.start = time
    section.end   = time + typingLengths[i]
    section.text  = typingTexts[i]
```

The sections are in order of start time (equal starts keep their listed order). Sections may touch or overlap. A length may be 0. The text may hold any Unicode characters, which is where characters other than the 41 keys appear.

When a chart is played, a section takes characters from its start up to, but not including, its end, and only the printable ASCII characters of its text (U+0020 to U+007E, which is the space up to the tilde) are typed. A text with none of them is skipped: it is not shown and not judged. When a section starts before the previous one has ended, the previous one ends there. A section with no time left to type in, because its length is 0 or it starts when the next one starts, is skipped like an empty text; it still ends the section before it.

### Breaks

Rhythm Typer does not store breaks, and neither does this version of the map format. A break is the gap between notes; a program that needs one works it out from the note times.

## Chart identity

A package does not hold the identities of its charts. A reader works them out as the page [Notes identity](notes-identity.md) says.

- Changing a note or a typing section gives a new identity.
- Changing the overall difficulty, a timing point, a scroll speed, the scratch lanes, the name, the id, the background, the hitsounds, the map's metadata or another chart keeps it. So does moving all notes and typing sections by the same time.
- A map that is converted or saved again keeps the identities, whatever bytes it is written with.
- A chart whose play map has a key that the reader does not know has none, because that key can change how the chart is played. The chart can be played, but no play of it is saved.

## Converting to and from Rhythm Typer

A Rhythm Typer `.rtm` file is a zip archive. It holds `meta.json` for the map, one JSON file per difficulty (named like `Title-Difficulty.rtm.json`), the audio file and the images.

### Times and rounding

Rhythm Typer note times, hold times and typing section times are milliseconds, whole or fractional. Timing point `time` values are seconds as fractional numbers. The map format stores whole ticks of 100 nanoseconds, so every time is rounded once, on import:

- A time in milliseconds becomes ticks by multiplying by 10,000 and rounding to the nearest tick, with halves rounded away from zero. A whole number of milliseconds converts exactly.
- A time in seconds becomes ticks by multiplying by 10,000,000 and rounding the same way. (For timing points the original seconds are kept as well; see [Timing points](#keeping-the-exact-rhythm-typer-time).)
- A time whose size is more than 2^61 - 1 ticks (about 7,300 years) is set to that limit, with its sign. A time that is not a finite number makes the chart not convertible (`ERR_ORTM_IMPORT_TIME_INVALID`).
- On export, ticks become milliseconds written as exact decimal numbers with at most four digits after the point. Ticks that came from a whole or short decimal number of milliseconds export as the same number, and the rounding on import is the only loss.

### Import steps

For each chart the importer:

1. Reads each note's start as `startTime`, else `time`, else 0.
2. Sorts the notes by start time with a stable sort, so notes with equal start times keep the order of the Rhythm Typer file.
3. Turns each key into a key number (below). If a chart has any note on a key outside the 41, the chart is **not converted**, and the importer lists the notes it could not place (each note's key, time and position in the file) with `ERR_ORTM_IMPORT_KEY_OUTSIDE_LAYOUT`.
4. Turns each note's type into a kind (below).
5. Checks the chart (below).
6. Writes the play map and the hitsounds.

When `meta.json` says `hasCustomHitsounds`, the importer also copies the files of the `.rtm` under `hitsounds/` (beside `meta.json`, in that folder or one below it) that have a [hit sound name](#hit-sound-files), each to `hitsounds/<file name>` in the package. A song, picture or video that the map or a converted chart uses keeps its name, so a hit sound from another folder that would get the same name is not copied.

A chart that fails a check is **not converted**, like a chart with keys outside the 41. The importer lists the reason, and other charts of the same map still convert. When no chart of a map converts, the map is not converted.

Key text is lowercased and then matched to a position: `qwertyuiop` are 0 to 9, `asdfghjkl;` are 10 to 19, `zxcvbnm,./` are 20 to 29, `1234567890` are 30 to 39, and `" "` or `"space"` (case-insensitively) is 40.

Note types are matched without regard to case: `tap` is kind 0, `hold` kind 1, `catch` kind 2, `typing` kind 3. A note with no type is a tap. A note with any other type is imported as a tap and reported as a warning.

A hold's end is its `endTime`, else its start plus its `duration`, and at most 2^61 - 1 ticks.

The checks of step 5 are the chart rules of [Validation](#validation), applied to Rhythm Typer's values before they are written:

- A hold whose length is 0 or less cannot be a hold in OpenRT (a hold length must be above 0). The importer lists the holds (`ERR_ORTM_IMPORT_HOLD_EMPTY`).
- A typing section that ends before it starts, and any time that is not a finite number, make the chart invalid (`ERR_ORTM_IMPORT_TIME_INVALID`).
- A `hitsound` value nested deeper than the [nesting limit](#the-package) makes the chart invalid (`ERR_ORTM_LIMIT_EXCEEDED`).

If `meta.json` has no timing points, the importer writes one point from the map's `bpm` and `offset`: its time is the offset in milliseconds, its tempo is the `bpm` (120 when it is 0 or less), and its meter is the default.

### Map fields (`meta.json`)

| Rhythm Typer field | OpenRT key | Notes |
|---|---|---|
| `songName` | 1 `title` | A missing value becomes `Unknown Title`. |
| `artistName` | 3 `artist` | A missing value becomes `Unknown Artist`. |
| `mapper` | 5 `mapper` | A missing value becomes `Unknown Mapper`. |
| `description` | 7 `description` | Left out when empty. |
| `tags` | 8 `tags` | Rhythm Typer stores one text of space-separated words. The importer splits it at whitespace; the exporter joins the tags with single spaces. |
| `language` | 9 `language` | Left out when empty. |
| `explicit` | 10 `explicit` | Left out when `false`. |
| `mapsetId` | 11 `onlineId` | Left out when empty. |
| `audioFile` | 12 `audio` | See below. |
| `backgroundFiles` | 13 `backgrounds` | See below. |
| `videoFile` | 14 `video` | Left out when `null` or empty. |
| `videoStartTime` | 15 `videoStart` | Milliseconds to ticks. Left out when there is no video. |
| `previewTime` | 16 `previewTime` | Milliseconds to ticks. Left out when 0 or less, which means the start of the song. On export, a missing preview time is written as `-1`. |
| `timingPoints` | 17 `timingPoints` | See the next table. |
| `difficulties` | 18 `charts` | One chart per entry that can be read, in the listed order. When `meta.json` lists none, every `*.rtm.json` file in the archive, sorted by name. |
| `bpm`, `offset` (top level) | none | Used only to make a timing point when there are none (above). On export they are written from the first timing point. |
| `hasCustomHitsounds` | entries under `hitsounds/` | When `true`, the [hit sound files](#hit-sound-files) are kept. Export copies those of the package, and writes `true` when it copied any. |
| `difficulties[].name`, `.diffId` | chart keys 1 and 2 | The difficulty file's own `name` and `diffId` are used. |
| `difficulties[].filename` | none | Used to find the difficulty file. Export makes new file names. |
| `difficulties[].starRating` | none | Not stored; export computes it. See [what is not kept](#what-is-not-kept). |

Finding the media files: the importer looks for the entry named by `audioFile` (default `audio.mp3`), then for an entry with the same file name in any folder, then for the first audio entry (`.mp3`, `.ogg`, `.wav`) in the archive, and writes the entry's name as key 12. If the archive has no audio, the map is not converted (`ERR_ORTM_IMPORT_AUDIO_MISSING`). For backgrounds, it resolves each name of `backgroundFiles` the same way and keeps the ones it finds; when none is found, it uses the first image entry (`.jpg`, `.png`, `.jpeg`, `.webp`) if there is one. Entries are copied into the package under their names, unchanged. Export copies them back in the same way, and leaves out one that cannot be unpacked beside the files it writes itself: `meta.json`, the difficulty files and the map's hit sounds (`ERR_ORTM_EXPORT_NAME_TAKEN`). These are names equal to one of them, names in a folder called like one of them, and names equal to a folder that holds one of them. For this, upper and lower case are the same and `.` parts of a name do not count, because such names can be one file once the archive is unpacked. A song, picture or video that is itself one of the hit sounds is written once.

### Timing point fields

| Rhythm Typer field | OpenRT key | Notes |
|---|---|---|
| `offset` (milliseconds) | 1 `time` | Used when present. |
| `time` (seconds) | 1 `time`, 4 `exactSeconds` | Key 4 holds the value unchanged. Key 1 is its rounded copy only when `offset` is missing. A missing `time` counts as 0. |
| (no `offset`) | 5 `secondsOnly` | `true` when the point has no `offset`. |
| `bpm` | 2 `bpm` | Always written as a float. |
| `timeSignature` | 3 `meter` | A list of two whole numbers, both 1 or more, is kept, and left out when it is `[4, 4]`. Anything else (missing, too short, a zero or negative number) becomes `[4, 4]` and is reported. |
| `id` | none | An editor's id for the point. Not kept. |

On export, `time` is `exactSeconds` when the point has one, else the ticks divided by 10,000,000; `offset` is written, in milliseconds, unless `secondsOnly` is `true`. `bpm` and `timeSignature` are written as they are, with `[4, 4]` when the meter is missing.

### Chart fields (difficulty file)

| Rhythm Typer field | OpenRT key | Notes |
|---|---|---|
| `name` | 1 `name` | A missing value becomes `Normal`. |
| `overallDifficulty` | play map 1 `overallDifficulty` | Always a float. A missing value becomes 5. |
| `diffId` | 2 `onlineId` | Left out when empty. |
| `bgFile` | 3 `background` | Kept when the entry exists in the archive, with the same lookup as the map's media. The image of a chart that is not converted is not copied for it. |
| `notes` | play map 2 to 6, and 5 `hitsounds` | See the next table. |
| `typingSections` | play map 7 to 9 | See the table after next. |
| `mapsetId` | none | It repeats the map's id. Export writes the map's `onlineId`. |
| `starRating`, `starRatingNC`, `starRatingHT` | none | Not stored; export computes them. See [what is not kept](#what-is-not-kept). |
| `audioFile`, `previewTime` | chart key 12, keys 1 and 2 | Only when the difficulty names another audio file than `meta.json` that exists in the archive: its own song. A missing file falls back to the map's song and timing. |
| `videoFile`, `videoStartTime` | chart key 12, keys 7 and 8 | With its own song, a video of its own. |
| `timingPoints`, `bpm`, `offset` | play map 13 `timingPoints` | With its own song. Without `timingPoints`, one point made of `offset` and `bpm`. Left out when they are the map's. |
| `customKeysEnabled`, `numberRowEnabled`, `spacebarEnabled` | none | Not kept. A chart converts only when all its notes are on the 41 keys. On export, `numberRowEnabled` is `true` when any note uses keys 30 to 39, `spacebarEnabled` is `true` when any note uses key 40, and `customKeysEnabled` is `false`. |
| `layersEnabled`, `layers`, `bookmarks` | none | Editor data. Not kept. |

### Note fields

A map is read by these rules when it is converted and when it is played from its `.rtm` file. Names and switches are read as Rhythm Typer reads them: a name counts only as it is spelled here, so `Type` is an unknown field, and of a name that stands twice in a note the last counts, also when it is `null`.

| Rhythm Typer field | OpenRT | Notes |
|---|---|---|
| `key` | play map 3 `noteKeys` | Key number, 0 to 40. Export writes `qwertyuiop`, `asdfghjkl;`, `zxcvbnm,./` for 0 to 29, `1234567890` for 30 to 39, and `" "` for 40. |
| `type` | play map 4 `noteKinds` | `tap` 0, `hold` 1, `catch` 2, `typing` 3. |
| `startTime`, else `time` | play map 2 `noteStarts` | Start in ticks, then written as a difference. |
| `endTime`, else `startTime` + `duration` | play map 5 `holdLengths` | Holds only: end minus start, in ticks. |
| `catchStart`, `catchEnd` | play map 6 `holdFlags` | Holds only: bit 0 and bit 1. Every value sets the bit except `false`, `null`, `0` and an empty text. On other notes the two fields have no effect and are not kept. |
| `endTime`, `duration` on a note that is not a hold | none | No effect. Not kept. |
| `hitsound` | 5 `hitsounds` | Copied value by value, one item per note; see [Hitsounds](#hitsounds). |
| `layer` | none | Editor data. Not kept. |

On export a tap, catch or typing note is written with `key`, `time` and `type`. A hold is written with `key`, `startTime`, `endTime` and `type: "hold"`, plus `catchStart` or `catchEnd` set to `true` when the flag is set. `.rtm` has no rolls: a roll is written as a hold, and the exporter says how many (`ERR_ORTM_EXPORT_ROLL_AS_HOLD`). Each note also gets its `hitsound`: the copied value when the chart has a `hitsounds` column, else `null`, as Rhythm Typer writes for a note without one. The notes are written in the chart's order, so notes with equal start times keep it.

### Typing section fields

| Rhythm Typer field | OpenRT | Notes |
|---|---|---|
| `startTime` | play map 7 `typingStarts` | Ticks, as a difference. |
| `endTime` | play map 8 `typingLengths` | End minus start, in ticks. An end before the start makes the chart not convertible (`ERR_ORTM_IMPORT_TIME_INVALID`). |
| `text` | play map 9 `typingTexts` | Unchanged, but half of a character that JSON escapes as two, such as an emoji cut in half, becomes U+FFFD, as in every text of the map. |
| `layer` | none | Editor data. Not kept. |

### What is not kept

Everything that decides what the player does and what the star rating reads is kept: every note's key, time, kind and hold length, the order of notes with equal start times, the typing sections, the overall difficulty, the timing points with their exact seconds, and the audio and images. The per-note hitsounds are kept too, outside the play map. These Rhythm Typer fields are not kept:

| Field | Why | What export writes |
|---|---|---|
| `layer`, `layers`, `layersEnabled`, `bookmarks` | Editor data with no effect on play. | No `layer` on notes, an empty `bookmarks`, `layersEnabled` set to `false`. |
| `starRating`, `starRatingNC`, `starRatingHT` | Ratings follow from the chart. A stored copy could disagree with the chart it sits in. | The ratings that OpenRT's implementation of Rhythm Typer's star rating gives the chart, at normal speed, with the speed-up and slow-down variants. |
| Timing point `id` | An editor's id. | A new number for each point. |
| `customKeysEnabled`, `numberRowEnabled`, `spacebarEnabled` | Derived from the notes' keys (a chart with custom keys outside the 41 is not converted). | `numberRowEnabled` is `true` when any note uses keys 30 to 39, `spacebarEnabled` is `true` when any note uses key 40, and `customKeysEnabled` is `false`. |
| Files under `hitsounds/` that are not named like a [hit sound](#hit-sound-files) | No note can name them. | None of them, except one the map uses as its song, video or background. |
| Hit sound files that are not used: all of them when `hasCustomHitsounds` is not `true`, a second file for one sound, in another format or folder, one past the [limits](#hit-sound-files), or one of 100 bytes or more that cannot be unpacked | The notes sound the same without them, with one exception. When every file a reader takes is damaged and so left out, the map counts as one without hit sound files from then on. A chart in which no note chooses more than the plain hit sound can then sound different, such as at the end of a hold. | None of them, except one the map uses as its song, video or background. |

Converting a map that came from Rhythm Typer to `.rtm` and back to `.ortm` gives the same timing points and play maps. A timing point written without `time`, and the point made from `bpm` and `offset` when a map has none, come back with a `time` that equals their ticks divided by 10,000,000, so the writer leaves `exactSeconds` out again. `titleRomanized`, `artistRomanized` and `source` have no Rhythm Typer field and do not survive a trip through `.rtm`.

A chart with its own audio is exported with `audioFile`, `timingPoints`, `bpm`, `offset`, `previewTime` and, when it has one, its video in its difficulty file. Rhythm Typer names one title and artist for a whole map, so a chart's own are not exported.

Storyboards are left out of an export, as the [overview](README.md#converting-to-and-from-rhythm-typer) says.

## Worked example

A small map with six notes, a hold and one typing section. The values are invented.

The notes, as Rhythm Typer stores them (`notes` of the difficulty file; real files also carry a `hitsound` on every note, left out here, so the chart below has no `hitsounds` key):

```json
[
  { "key": "j", "time": 500,  "type": "tap" },
  { "key": "k", "time": 750,  "type": "tap" },
  { "key": "f", "time": 1000, "type": "tap" },
  { "key": "j", "time": 1000, "type": "tap" },
  { "key": "d", "startTime": 1500, "endTime": 2300, "type": "hold", "catchEnd": true },
  { "key": "a", "time": 2500, "type": "catch" }
]
```

The typing section (`typingSections`):

```json
[ { "text": "hello world", "startTime": 3000, "endTime": 5000 } ]
```

The timing points (`timingPoints` of `meta.json`; real files also carry an `id` in each point):

```json
[
  { "time": 0.19999999999999998, "offset": 200, "bpm": 120, "timeSignature": [4, 4] },
  { "time": 10.5, "bpm": 90, "timeSignature": [3, 4] }
]
```

The same map as `map.cbor`, in CBOR diagnostic notation ([RFC 8949, section 8](https://www.rfc-editor.org/rfc/rfc8949.html#section-8)), the readable text form of CBOR. `h'...'` is a byte string written in hexadecimal.

```text
{
  0: [1, 0],
  1: "Example Song",
  3: "Example Artist",
  5: "Example Mapper",
  8: ["example", "demo"],
  9: "english",
  12: "audio.ogg",
  13: ["bg.png"],
  16: 200000000,
  17: [
    {1: 2000000, 2: 120.0, 4: 0.19999999999999998},
    {1: 105000000, 2: 90.0, 3: [3, 4], 5: true}
  ],
  18: [
    {
      1: "Normal",
      4: {
        1: 5.0,
        2: [5000000, 2500000, 2500000, 0, 5000000, 10000000],
        3: h'10110d100c0a',
        4: h'000000000102',
        5: [8000000],
        6: h'02',
        7: [30000000],
        8: [20000000],
        9: ["hello world"]
      }
    }
  ]
}
```

How a reader rebuilds the six notes:

| Item | `noteStarts` | Start (ticks) | `noteKeys` | Key | `noteKinds` | Kind | Hold |
|---|---|---|---|---|---|---|---|
| 0 | 5000000 | 5000000 | `10` | 16 (J) | 0 | Tap | |
| 1 | 2500000 | 7500000 | `11` | 17 (K) | 0 | Tap | |
| 2 | 2500000 | 10000000 | `0d` | 13 (F) | 0 | Tap | |
| 3 | 0 | 10000000 | `10` | 16 (J) | 0 | Tap | |
| 4 | 5000000 | 15000000 | `0c` | 12 (D) | 1 | Hold | Length 8000000, so it ends at 23000000. Flag byte `02`: catch end. |
| 5 | 10000000 | 25000000 | `0a` | 10 (A) | 2 | Catch | |

Items 2 and 3 share a start time, so their order (F, then J) is the order in the list. The typing section starts at 30,000,000 ticks (3,000 ms) and ends at 50,000,000 ticks (5,000 ms).

In the timing points, the first one has an `offset`, so key 1 holds it in ticks, and key 4 keeps Rhythm Typer's `time`, `0.19999999999999998`, because that is not exactly 2,000,000 divided by 10,000,000. The second one has only `time`, so key 1 is its rounded copy and key 5 is `true`; key 4 is left out because `10.5` is exactly 105,000,000 divided by 10,000,000.

The preview time, key 16, is 20 seconds (200,000,000 ticks). The chart has no key 2 or key 3, because it has no online id and no background of its own, and no key 5, because the example has no hitsounds.

The package holds `map.cbor`, `audio.ogg` and `bg.png`. The chart's [identity](#chart-identity) is `21ed58bda61f5b5af815644c6f4c4bca3ac7bcd16259e5087f7dd41670d6a147` in version `2026-12-31` of its calculation. Renaming the chart from `Normal` to `Easy` or changing the tempo of the second timing point would keep it. Moving the second note by one tick would change it.

## Validation

A reader checks a map in this order. A failure in the package or the map stops the whole map from loading. A failure in one chart leaves that chart out and loads the others; the reader reports the chart's name and the reason. The map is refused when no chart is left.

| Check | On failure |
|---|---|
| The package follows the [zip rules](README.md#every-file-is-a-zip-package) and the limits above. | The map is refused (`ERR_ORTM_PACKAGE_INVALID`, or `ERR_ORTM_LIMIT_EXCEEDED` for a limit). |
| `map.cbor` exists. | The map is refused (`ERR_ORTM_MAP_MISSING`). |
| `map.cbor` is one complete CBOR item with no bytes after it, has only definite lengths, and is within the nesting limit. | The map is refused (`ERR_ORTM_CBOR_INVALID`). |
| Key 0 is `[major, minor]` and the major version is `1` or `2`. | The map is refused, and the reader says which version it found (`ERR_ORTM_VERSION_UNSUPPORTED`). |
| Every required map key is present with the right type. Text is valid UTF-8. Every `bpm` is finite. | The map is refused (`ERR_ORTM_FIELD_INVALID`). |
| The timing points are in order of `time`. `meter` numbers are 1 or more. `bpm` is 0 or more. `exactSeconds` is finite. There is at least one point. | The map is refused (`ERR_ORTM_FIELD_INVALID`). |
| The entry named by `audio` exists in the package, or some chart names its own audio that does. | The map is refused (`ERR_ORTM_ENTRY_MISSING`). |
| The entry a chart's `song` names as its audio exists in the package. | The chart is loaded without music. It reports a warning (`ERR_ORTM_ASSET_MISSING`). |
| `song`, when present, is a map whose known keys have the types of [its table](#a-charts-own-song). | The chart is left out. |
| An entry named by `backgrounds`, a chart's `background` or `video` is missing, or cannot be decoded. | The reader goes on without it: a chart falls back to the map's backgrounds, then to none. It reports a warning (`ERR_ORTM_ASSET_MISSING`). |
| Every time is within 2^61 - 1 ticks of 0 in size, and so is every hold end and typing section end (start plus length). | The chart is left out (`ERR_ORTM_CHART_INVALID`). |
| The chart map has its required keys (`name` and `play`), and the play map has its required keys (`overallDifficulty`, `noteStarts` and `noteKeys`). Each key has the type the tables above state. | The chart is left out. |
| In `noteStarts`, every item after the first is 0 or more. | The chart is left out. |
| `noteStarts` and `noteKeys` have the same length, and `noteKinds`, when present, has it too. | The chart is left out. |
| Every key number is `0` to `40` for Typing (`mode` `0`), or `0` to `keyCount - 1` for VSRG (`mode` `1`). | The chart is left out. |
| Every kind byte is `0` to `3` in version 1, or `0` to `5` in version 2 (kind `5` since 2.3). Kind `5` stands only in a VSRG chart. | The chart is left out. |
| In version 2: `mode` (when present) is `0` or `1`; VSRG charts require `keyCount` in `1..18`; Typing charts omit `keyCount` and `laneRoles`; `scrollVelocities` (when present) is non-empty with non-decreasing tick deltas and finite multipliers; `timingPoints` (when present) follows the map timing point rules; `laneRoles` (when present) has length `keyCount` with values `0` or `1`. | The chart is left out. |
| `holdLengths` has one item per hold and roll. Every length is above 0. `holdFlags`, when present, has the same length, and uses bits 0 and 1 only, none of them for a roll. | The chart is left out. |
| `holdLengths` is absent when the chart has no holds and no rolls, and `holdFlags` is absent when there is no `holdLengths`. | The chart is left out. |
| The three typing columns are either all present or all absent, have the same length, and have at least one item. Every item after the first of `typingStarts` is 0 or more. | The chart is left out. |
| `halves`, when present, is `2`, on a VSRG chart with an even number of lanes whose two halves have mirrored lane roles. | The chart is left out. |
| `layoutScratches`, when present, is an unsigned integer with no bit at or above `keyCount`, on a VSRG chart without `laneRoles`. | The chart is left out. |
| The chart's `name` is text, and `overallDifficulty` is a finite float. | The chart is left out (a non-finite `overallDifficulty` drops only that chart). |
| `hitsounds`, when present, has one item per note. | The chart is left out. |

A reader skips keys it does not know, in the map and in every chart, play map and timing point, and a program that re-saves the map writes them back unchanged ([versions](README.md#versions)). A reader that finds a map that is not in deterministic CBOR still reads it. A chart with such a key in its play map has no [identity](#chart-identity).
