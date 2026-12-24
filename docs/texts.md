# The words of the game

Words that players read stand in text files, not in the code. The code names a text and says what it is for; the file
holds the words. The files use [Fluent](https://projectfluent.org/fluent/guide/), which handles plurals and word order.

| What | Where |
| :--- | :--- |
| The texts a screen has, with their notes | `OpenRT/Texts/<Screen>.cs` |
| The words, one file per screen and language | `OpenRT/Resources/Texts/<language>/<screen>.ftl` |
| Words that several screens use with the same meaning | `Texts/Common.cs`, `common.ftl` |

The files lie beside the built game, so words can be tried without building: change a file in `Resources/Texts` next to
the program and start the game again. The English files are also built into the program, for a file that goes missing
or breaks.

## Adding a text

Look in `Texts.Common` first: a word with the same meaning on several screens is declared there once.

1. Declare it in the screen's class, with a note and no body:

   ```csharp
   namespace OpenRT
   {
       public static partial class Texts
       {
           public static partial class Skins
           {
               /// <summary>
               /// Where: Skins screen, dialog before a skin is removed
               /// Means: asks whether the skin and its files should really go
               /// Room: about 60 letters, one line
               /// </summary>
               /// <param name="skin">the skin's name, such as Classic</param>
               public static partial string ConfirmDelete(string skin);
           }
       }
   }
   ```

2. Draw `Texts.Skins.ConfirmDelete(name)`. That is enough to build and run: until it has words, the screen shows
   `‹confirm delete: Classic›`, and pointing at it shows its key and note.
3. Give it words in `en/skins.ftl`, under the key made from the two names: `skins-confirm-delete = Delete { $skin }?`
4. Run `OpenRT --write-text-notes` to put the note above the entry.

A value is an `int`, a `long` or a `string`. Whole numbers are written with thousands separators, the same on every
computer (`1,807`). Pass anything with another format, such as a rating with two decimals, as a string.

## Moving a screen

- Read a text where it is drawn, or where the screen's model is built for drawing. Never keep one in a field or a table,
  `static` or not: it would keep the old language. Keep the id or the numbers, and choose the text in a `switch`, as
  `MusicView.SetLabel` does.
- One sentence is one text. Never join texts or add an "s".
- A string made only to be passed in is made every frame. Keep it, as `MusicView.SpeedNumbers` does.
- A list made from texts, such as the choices of a dropdown or a line of key hints, or a text made from a number that is
  formatted first, is kept in a `TextBuilt<T>` (`OpenRT.Localization`): built once from the words in use, and again when
  those change.
- Data that outlives a frame, such as a play result, keeps a `TextBuilt<string>` as well: how to ask for a line from ids
  and numbers, never the line alone.
- While a map is played, a frame and a judged note build no text. A text with a number is already kept by its value; a
  line whose numbers change with every note keeps the words around them, as `CountLine` does.
- Names of modes, grades and patterns, and dates, come from `TextNames`. Add a missing one there, not in the screen.
- The words stay as they were: the pictures of the screen are byte for byte the same before and after.

## Names

The key is the class name and the method name in small letters with hyphens: `Texts.SongSelect.ClearSearch` is
`song-select-clear-search`. The name says what the text is for, never how it is worded, in two to four words:

| Kind of text | Form | Example |
| :--- | :--- | :--- |
| Button, menu entry, link | starts with a verb: what it does | `ClearQueue` |
| Label, heading, column | the thing itself | `SongCount` |
| State | thing, then state | `QueueEmpty` |
| Question before an action | `Confirm`, then the action | `ConfirmDelete` |
| Explanation on hover | ends in `Tip` | `AccuracyTip` |
| Message after something happened | thing, then what happened | `SkinSaved` |
| Failure | thing, then `Failed` or the reason | `ReplayUnreadable` |

A note has three lines. **Where** finds the place for somebody who does not see the game. **Means** says what a player
has to understand, or when it shows. **Room** says how many letters and lines fit. A note never quotes the words it is
for, and points to another text by its key.

## Settings and other entries with parts

What belongs together is one entry with attributes. A method marked with `[TextPart]` fills an attribute of another
method's entry:

```csharp
public static partial string MenuRail();

[TextPart(nameof(MenuRail), "description")]
public static partial string MenuRailDescription();
```

```fluent
settings-menu-rail = ...
    .description = ...
```

`TextPartAttribute` is in `OpenRT.Localization`. Each part has its own note.

## Plurals

```fluent
common-song-count = { $songs ->
    [one] { $songs } song
   *[other] { $songs } songs
}
```

## Commands

Both work from a source checkout and open no window:

```sh
dotnet run --project OpenRT/OpenRT.csproj -- --list-open-texts     # every text without English words, with its note
dotnet run --project OpenRT/OpenRT.csproj -- --write-text-notes    # copies the notes from the code into the English files
```

`--list-open-texts` ends with exit code 1 while a text is open.

## What is checked

- The tests fail on an entry without a method, on a text that nothing in the game reads, on values that do not match
  the code, on a file with a mistake and on a note that differs between code and file.
- A value missing in a call does not compile.
- A development build accepts open texts. A release build (the publish profiles) fails on a text without English words
  (`ORT003`).
- At run time a broken or missing file is logged and never stops the game: another language falls back to English, and
  an English file to the words the program was built with. What none of them has shows as an open text.
- An open text may be cut or overlap. Whether a text fits is checked once it has words, so run the tests again then.
- Tests compare with `Texts.<Screen>.<Name>()`, not with the words, so that better wording breaks no test.

## Words on screen that no file holds

`WordsComeFromFilesTests` draws the screens with every English letter accented (Settings becomes Šéţţîñĝš) and fails for
a drawn text with a plain letter in it: the code wrote it, or a record kept it from before the words changed. It names
the scene, the text and its place. It draws, so it is skipped where no Vulkan driver is found.

What is data may stay in plain letters. Declare it as narrowly as it is:

- A status, hint or label that an invented screen hands in where the game would hand in words of these files passes
  through `StandInWords.Say`.
- The names of an invented screen's songs, people and rulesets are asked of the objects the screen draws them from
  (`DataOf` in the test), never copied into a list.
- Anything else that stays in every language, such as a key on its cap or a file's ending, is a line of `Everywhere` in
  the test with what it is. A pattern that would also pass a word does not belong there.

A screen or a state that no scene draws is not checked: add its scene to the captures, or to the test. Not drawn today:
notifications, the frame readout, the typing playfield, and the words `Game` and `SongSelectScreen` hand to a screen.
The mock-ups of the skin gallery are left out (`IsMockUp`), and a text without words yet is let pass.

## What stays in the code

Song titles, artists, names of skins and players, file names, key names, numbers on their own, log lines, error codes
and texts only developers see. Saved data holds ids, never words.
