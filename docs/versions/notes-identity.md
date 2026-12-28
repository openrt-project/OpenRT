# Notes identity

The identity of a chart made only from what is judged. [Notes identity](../formats/notes-identity.md) describes the calculation.

In code: `OpenRT/Formats/NotesIdentity.cs`, `Version`

## draft

- Changed: a chart gets a second identity, the hash of a text that lists its lanes, notes and typing sections.
- Why: the identity in use also covers tempo, scroll speed and overall difficulty, so the same notes can have several.
- Features: none
- Old data: nothing stored holds this identity yet, and the identity in use stays as it is.
- Examples: OpenRT.Tests/Fixtures/NotesIdentity/draft/
- Change: #269
