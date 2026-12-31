# Notes identity

The identity of a chart is a hash of what is judged: the notes, the typing sections and the number of lanes. Two charts with the same ones have one identity, whatever file, map or program they come from. Replays, plays and storyboards name their chart by it. It is version `2026-12-31`.

- **Not in it:** the overall difficulty, tempo, scroll speed, song, sounds, pictures, names, which lanes are scratch lanes, the order of the notes in the file, and how far into the song the chart starts.
- **In it:** when each note starts after the first one, its lane, its kind, when a hold or a roll ends and what a hold asks of its press and release; when each typing section starts and ends and what is typed; how many lanes there are.

The game works the identity out whenever it reads the notes of a chart, never from what a file says it is, and keeps it in its [database](../versions/database.md) for the charts it lists. The first time is kept beside it.

`OpenRT/Formats/NotesIdentity.cs` calculates it. [`examples.json`](../../OpenRT.Tests/Fixtures/NotesIdentity/2026-12-31/examples.json) has examples for another program that does.

## The calculation

1. Write the [text](#the-text) of the chart. It has only ASCII characters, and every line ends with a line feed, the last one too.
2. The identity is the SHA-256 of that text, written as 64 lowercase hexadecimal characters.
3. The **first time** is the start of the first line of a note or typing section, in ticks of the song. It is kept beside the identity, because the text no longer says it. Two charts with one identity are that far apart. It is 0 for a chart with nothing to judge.

For a chart with a chord half a second into the song, then a hold and a typing section:

```text
openrt notes 2026-12-31
keyboard
0 13 tap
0 16 tap
5000000 12 hold catchEnd=true end=13000000
20000000 typing end=40000000 text=11:hello world
```

## The text

All times are whole [ticks](README.md#time) after the first time, so none is negative. Numbers are decimal digits without a leading zero.

**Line 1** is `openrt notes` and the version. **Line 2** is `keyboard` for RhythmTyper. For Mania it is `lanes` and their number, such as `lanes 4`. Scratch lanes are not marked, because no judge reads the mark: `7K+1` and `8K` are layouts of one mode.

**A note** is `<start> <lane> <kind>`, then its properties, each as ` <name>=<value>` in the byte order of their names. In Mania, lanes count from 0. On the keyboard the lane is the [key number](README.md#keys).

| Kind | Note |
|---|---|
| `tap` | A tap |
| `hold` | A hold |
| `catch` | A catch note |
| `typed-tap` | A note that is not drawn and answers with the typing sound (kind 3 of the [map format](ortm.md#notes)) |
| `mine` | A mine, in Mania only |
| `roll` | A [roll](ortr.md#rolls), in Mania only. It is no hold: the same chart with a hold in its place has another identity |

| Property | Of | Written |
|---|---|---|
| `catchEnd=true` | a hold | when the key only has to be down at its end |
| `catchStart=true` | a hold | when the key only has to be down at its start |
| `end=<ticks>` | a hold or a roll | always |

`catchEnd` and `catchStart` of a note that is no hold, rolls included, have no meaning and are ignored, and so is the end of a note that is neither a hold nor a roll.

A roll in lane 2 half a second after the first note, one second long, is this line:

```text
5000000 2 roll end=15000000
```

A program that does not know rolls must give a chart with one [no identity](#charts-without-an-identity), and never take the roll for a hold or a tap. How long a press keeps a roll alive is a rule of the judge and stands in no line.

**A typing section** is `<start> typing end=<ticks> text=<length>:<text>`. It is written as it is [played](ortm.md#typing-sections), which takes these steps in this order:

1. Reduce each text to its characters from U+0020 to U+007E. Leave out the sections with none.
2. Order the others by start. Sections with one start keep the order of the chart.
3. End each section at its own end or at the start of the next one in this list, whichever is earlier.
4. Leave out each section that does not end after it starts. The one before it still ends at its start.

`length` is the number of characters of the reduced text. The sections of a Mania chart have no lines, because nothing is typed there.

**The order.** Lines go by start. At one time the notes come first, then the typing section. Notes with one start go by lane, then by the name of the kind, then property by property as they are written: by name, and for the same name by value. A line whose properties run out first comes first. Names are compared by their bytes, and so are values, except numbers, which are compared as numbers. Two equal notes are two equal lines.

## Charts without an identity

A chart has none when it holds:

- fewer than 1 or more than 18 lanes;
- a note on a lane or key that the chart does not have;
- a kind of note or a property of a hold that is not in the tables above, or a mine or a roll on the keyboard;
- a key in the [play map](ortm.md#play-map-keys) of its `.ortm` package that the program does not know, because a later version may judge the chart by it;
- a hold or a roll that ends before it starts (it may end where it starts);
- a time beyond plus or minus (2^61 - 1) ticks. The start of every note, the end of every hold and roll, and on the keyboard the start and the end of every typing section are looked at, before any section is left out or cut short.

Nothing else takes the identity away: not an unusable tempo, not the end of a note that is neither a hold nor a roll, not a typing section of a Mania chart, and not a typing section that ends before it starts.

An end that is stored as a length is the start plus that length, worked out without overflow and then looked at like any other.

These rules are for times in ticks. [Charts written in beats](README.md#charts-written-in-beats) says how a StepMania or BMS chart gets them, so that moving such a chart in its song does not change its identity. A Rhythm Typer map gives milliseconds. [Reading it](ortm.md#times-and-rounding) rounds every such field to a tick, `duration` too, and sets one beyond the limit to the limit, with its sign. A hold without an `endTime` ends at its start plus its `duration`, and a missing `duration` counts as 0; an end worked out this way that is later than 2^61 - 1 ticks becomes 2^61 - 1. It is never moved the other way, so a negative `duration` still ends the hold before it starts. A typing section whose `startTime` or `endTime` is missing or `null` has 0 there; such a map has an identity, but it cannot be converted. Limiting a field and stopping that end at 2^61 - 1 ticks do not take the identity away.

## Changing it

**A property at its default is not written.** A property or a kind that is added later is therefore written only for the charts that use it, and all others keep their identity. A program that does not know it must not leave it out: such a chart has no identity there.

Anything that changes the text of a chart that has one already needs a new version, which is the UTC date the change was settled on, such as `2027-02-03`. Identities of two versions never match, because line 1 differs. While the calculation is still changing, the version is `draft`.

After setting a version, and after a change to a draft, write the examples again:

```sh
dotnet test OpenRT.slnx --filter Name=RenewTheNotesIdentityExamples
```

The examples of a version with a date never change again.

## The examples

`examples.json` holds one object per example: its `name`, what it `shows`, and the `chart` with the number of its `lanes` (left out for the keyboard), its `notes` in any order and its `typing` sections in the order of the chart. Times are in ticks of the song. A chart with an identity has the `text`, the `first` time and the `identity` beside it, any other `refused` with the reason. Some numbers need all 64 bits of a signed integer.
