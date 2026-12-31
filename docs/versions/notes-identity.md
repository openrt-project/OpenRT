# Notes identity

The identity of a chart, made only from what is judged. [Notes identity](../formats/notes-identity.md) describes the calculation.

In code: `OpenRT/Formats/NotesIdentity.cs`, `Version`

## 2026-12-31

- Changed: the identity of a chart is the hash of a text that lists its lanes, notes and typing sections. It was a hash of the stored bytes of its play map and timing points. Notes that their times do not tell apart are judged in the order of this text; before, in the order of the chart.
- Why: the old one also covered tempo, scroll speed and overall difficulty, and the order in which the notes were written, so the same notes could have several.
- Features: none
- Old data: plays, replays and storyboards that name a chart by the old identity do not find it. Nothing is deleted.
- Examples: OpenRT.Tests/Fixtures/NotesIdentity/2026-12-31/
- Change: #269
