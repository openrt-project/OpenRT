# Skin format (`.orts`)

A skin changes how OpenRT looks and sounds: the colors and shape of the keys, the labels on them, the rings that show when to hit a note, the colors of hold notes and judgments, and the images and sounds used in play. A skin is one `.orts` file.

This page defines the skin format. The rules every OpenRT format shares (the zip package, versions, key numbers, converting to and from Rhythm Typer) are on the [shared rules page](README.md). This page does not repeat them. It adds the rules that belong to skins.

Rhythm Typer's skin files are `.rts` files. A skin converts to `.rts` and back. [Converting to and from Rhythm Typer](#converting-to-and-from-rhythm-typer) lists every field.

## Words used on this page

- **Key number**: the position of a key, from 0 to 40, as defined in [Keys](README.md#keys). `Q` is 0, `A` is 10, `Z` is 20, `/` is 29, `1` is 30, `0` is 39 and `Space` is 40.
- **1080p canvas**: OpenRT draws the keyboard on a fixed canvas 1920 pixels wide and 1080 pixels high, then scales it to the window. A size in "pixels" on this page is a size on that canvas.
- **Approach ring**: the ring that shrinks onto a key to show when a note must be hit.
- **Hold note**: a note the player holds down. It has a ring at its start, a ring at its end, and a fill between them.
- **Judgment**: the result of one hit, such as "perfect" or "miss".
- **Hitsound**: the sound played when a note is hit.
- **Alpha**: how opaque a color is. `00` is fully transparent and `FF` is fully opaque.
- **Beat division**: a note's position within the beat. A note on the beat is division 1. Snap coloring gives each division its own ring color.
- **Simultaneous notes**: notes on two or more keys at the same moment.

## The package

A skin is a zip package, as described in [Every file is a zip package](README.md#every-file-is-a-zip-package). Its main entry is `skin.json`, at the root of the archive.

```text
paper-lanterns.orts
  skin.json
  images/perfect.png
  sounds/tap.ogg
  sounds/hit.wav
```

Rules for the files in the package:

- **Layout.** Only `skin.json` has a fixed place. Images and sounds can sit anywhere in the package, and a field names them by their path (see [Files and images](#files-and-images)). Putting images in `images/` and sounds in `sounds/` keeps a package easy to read.
- **Images** are PNG (`.png`) or JPEG (`.jpg`, `.jpeg`). **Sounds and hitsounds** are WAV (`.wav`), Ogg Vorbis (`.ogg`) or MP3 (`.mp3`). The file's extension, in any letter case, tells the reader which kind it is.
- **Unused files.** A package may hold files that no field names. A reader ignores them, and a program that re-saves the skin keeps them.
- **Limits.** The shared rules limit all entries together to 2 GiB unpacked. A skin adds two limits: `skin.json` is at most 1 MiB, and no entry name is longer than 255 bytes in UTF-8. A reader refuses a package that exceeds a limit.

## `skin.json`

`skin.json` is a JSON object ([RFC 8259](https://www.rfc-editor.org/rfc/rfc8259)) written as UTF-8 without a byte order mark. A reader also accepts a byte order mark.

- Field names are case-sensitive and written in camelCase.
- **Version.** The `version` field holds the format version as `[major, minor]`, as in [Versions](README.md#versions). Pure Typing skins write `[1, 0]` and omit the `vsrg` group (byte-identical to v1.0). Skins that include the optional `vsrg` group write `[1, 1]`. Skins that use `keys.image`, `keys.pressedImage` or `keys.pressedImages` write `[1, 2]`, with or without `vsrg`. Skins that use `vsrg.columnWidthByKeymode` or `vsrg.noteHeightByKeymode` write `[1, 3]`. A reader accepts `[1, 0]` to `[1, 3]` (as well as newer `[1, minor]` versions), and refuses a skin whose `version` is missing, is not a list of two whole numbers, or has a major version other than `1`, saying which version it found.
- **Unknown fields.** A reader skips fields it does not know. A program that re-saves a skin keeps them.
- Groups of fields are JSON objects, such as `keys` and `labels`. The tables below write a field inside a group as `group.field`.

### Colors

Every color in the file is a string in one of two forms:

| Form | Meaning | Example |
|---|---|---|
| `#RRGGBB` | Red, green and blue, fully opaque | `#F2A65A` |
| `#RRGGBBAA` | The same, with an alpha part | `#F2A65A80` |

Each part is two hex digits. Writers use capital letters. A reader also accepts small letters. A color needs the leading `#`. The short form `#RGB`, color names, and `rgb()` text are not colors in this format.

Alpha runs from `00` (transparent) to `FF` (opaque) in steps of 1/255. Alpha is the only place a skin sets opacity: a key fill with alpha `80` is half see-through.

### Key numbers and per-key values

Some fields give a value for single keys. Each is a JSON object (a "map") whose names are key numbers written as plain decimal text, `"0"` to `"40"`, and whose values are the same kind of value the field's base field holds. A key without an entry takes the base value.

```json
"fills": { "10": "#3A2B1D", "13": "#3A2B1D" }
```

Skins give values to a few keys more often than to all 41, so this format uses maps and not lists of 41. Other names (`"41"`, `"07"`, `"q"`) are not key numbers and a reader ignores their entries.

### Files and images

A field that names a file holds the file's path inside the package. The path is exact: it matches an entry name letter for letter, uses `/` between folders, does not start with `/`, does not contain `..`, and does not name `skin.json`.

A field that holds an image holds an **image object**:

| Field | Type | Default | Meaning |
|---|---|---|---|
| `file` | string | required | The path of the image file |
| `scale` | number, 0.1 to 3 | 1 | How large the image is drawn. At 1 the image is drawn one image pixel per pixel of the 1080p canvas. |

The scale lives in `skin.json`, never in the file name. Sound fields hold the path as a plain string.

A file field has three states:

| Value | Meaning |
|---|---|
| The field is missing | The skin does not set it. OpenRT's default applies. |
| `null` | None. The element is hidden or silent, even though a default exists. |
| An image object or a path | The skin's own file. |

A reader reads, checks, keeps and converts the image and sound fields. Whether a game draws the images or plays the sounds during play is not part of this format. A skin that sets these fields loses nothing when a game starts using them.

### Numbers

A number is a finite JSON number. Each field's range is in its table.

## Fields

Defaults are the values of OpenRT's built-in default skin (see [Defaults and fallback](#defaults-and-fallback)). A dash means the field has no default value; the Meaning column says what happens without it. Four `vsrg` fields differ from the built-in skin. Without them a skin has the values in the table, while the built-in skin leaves `columnWidth` and `noteHeight` to the keymode (see [Sizes by keymode](#sizes-by-keymode)), has a red `scratchColor`, and takes `receptorPressedColor` from the player's accent.

### About the skin

| Field | Type | Default | Meaning |
|---|---|---|---|
| `version` | list of 2 whole numbers | required | The format version: `[1, 0]` for pure Typing skins, `[1, 1]` when `vsrg` is present, `[1, 2]` or `[1, 3]` when a field added in that version is present |
| `name` | string | the package's file name without `.orts` | The name shown in OpenRT |
| `author` | string | `""` | Who made the skin |
| `skinVersion` | string | `""` | The author's own release label, such as `"1.2"`. It is not the format version. |
| `description` | string | `""` | A short text about the skin |
| `accent` | color | `#FF6A3D` | The skin's main color. OpenRT's interface uses it for highlights, and a hold fill without a color of its own is the accent at 60% opacity. |

### Keys

| Field | Type | Default | Meaning |
|---|---|---|---|
| `keys.fill` | color | `#1B1A18E3` | The fill of a key at rest |
| `keys.pressedFill` | color | `#FF6A3D` | The fill of a pressed key. If it is fully transparent (alpha `00`), a pressed key keeps its look at rest, which turns the pressed look off. |
| `keys.border` | color | `#FFFFFF2E` | The color of a key's outline |
| `keys.borderWidth` | number, 0 to 10 | 2 | The outline's width in pixels. 0 draws none. |
| `keys.fills` | map of key number to color | `{}` | The fill of single keys, instead of `keys.fill` |
| `keys.pressedFills` | map of key number to color | `{}` | The fill of single keys when pressed, instead of `keys.pressedFill` |
| `keys.borders` | map of key number to color | `{}` | The outline color of single keys, instead of `keys.border` |
| `keys.images` | map of key number to image object or `null` | `{}` | An image for single keys. A key without an entry takes `keys.image`. |
| `keys.pressedImages` | map of key number to image object or `null` | `{}` | Since 1.2. An image for single keys while they are pressed |
| `keys.image` | image object or `null` | - | Since 1.2. The image of every key but `Space` that has none of its own |
| `keys.pressedImage` | image object or `null` | - | Since 1.2. The same, while the key is pressed |

The image of a pressed key is the first that exists of `keys.pressedImages[n]`, `keys.images[n]`, `keys.pressedImage` and `keys.image`; at rest it is `keys.images[n]`, else `keys.image`. This is Rhythm Typer's order. `Space` takes only the two per-key entries.

### Labels

A label is the letter printed on a key.

| Field | Type | Default | Meaning |
|---|---|---|---|
| `labels.shown` | true or false | `true` | Whether keys show labels |
| `labels.size` | number, 0 to 50 | 24 | The label's size in pixels. |
| `labels.pressedSize` | number, 0 to 52 | `labels.size` + 2 | The size in pixels of a pressed key's label. Without it, a pressed key's label is drawn 2 pixels larger than at rest, which is how Rhythm Typer draws it in a skin with custom colors. |
| `labels.color` | color | `#F3EFE8` | The label color of a key at rest |
| `labels.pressedColor` | color | `#141210` | The label color of a pressed key |
| `labels.colors` | map of key number to color | `{}` | The label color of single keys, at rest and pressed, instead of `labels.color` and `labels.pressedColor` |

### Approach rings

| Field | Type | Default | Meaning |
|---|---|---|---|
| `approach.color` | color | `#FFB089` | The color of approach rings |
| `approach.thickness` | number, 1 to 20 | 5 | The ring's width in pixels |
| `approach.colors` | map of key number to color | `{}` | The ring color of notes on single keys, instead of `approach.color` |

### Hold notes

| Field | Type | Default | Meaning |
|---|---|---|---|
| `hold.color` | color | - | The color of a hold note's rings and of its fill. Without it the rings take the approach ring color and the fill is the accent at 60% opacity. |
| `hold.heldColor` | color | - | The fill color while the key is held. Without it the fill is `hold.color`, or the accent at 80% opacity when that is missing too. |
| `hold.opacity` | number, 0 to 1 | 0.6 | How opaque the fill is. It multiplies the alpha of the fill's color. |
| `hold.colors` | map of key number to color | `{}` | The hold color of notes on single keys |
| `hold.heldColors` | map of key number to color | `{}` | The held fill of notes on single keys. It applies only to a key that also has an entry in `hold.colors`. |

### Judgments

| Field | Type | Default | Meaning |
|---|---|---|---|
| `judgments.colors.marvelous` | color | `#C3B5FF` | The color of a marvelous judgment |
| `judgments.colors.perfect` | color | `#7FD7FF` | The color of a perfect judgment |
| `judgments.colors.great` | color | `#7BE495` | The color of a great judgment |
| `judgments.colors.good` | color | `#F5D76E` | The color of a good judgment |
| `judgments.colors.bad` | color | `#F5A35C` | The color of a bad judgment |
| `judgments.colors.miss` | color | `#FF5C6C` | The color of a miss |
| `judgments.images.<name>` | image object or `null` | - | An image for a judgment. `<name>` is one of `perfect`, `good`, `ok`, `miss`, `catch_miss` and `caught`. Without an entry, OpenRT's default applies. |

These are Rhythm Typer's judgment names; its `good` and `ok` are not the `good` and `bad` of `judgments.colors`.

### Sounds and hitsounds

| Field | Type | Default | Meaning |
|---|---|---|---|
| `sounds.<name>` | path string or `null` | - | A sound. `<name>` is one of `hitsound`, `typesound`, `correctsound`, `combobreak`, `applause`, `failsound` and `buttonsound`. Without an entry, OpenRT's default applies. |
| `hitsounds.<set>-<part>` | path string or `null` | - | A hitsound. `<set>` is `normal`, `soft` or `drum`. `<part>` is `hitnormal`, `hitclap`, `hitwhistle`, `hitfinish` or `sliderslide`. That makes 15 names, such as `soft-hitclap`. |

### Note coloring overrides

Players choose their own note coloring in OpenRT's settings: snap coloring (ring colors by beat division) and simultaneous-note coloring. A skin can replace those choices while it is active. A group that is missing leaves the player's choice alone. The fields describe RhythmTyper; [VSRG playfields](#note-colors-by-beat) read `enabled` and `colors` alone.

| Field | Type | Default | Meaning |
|---|---|---|---|
| `noteColoring.snap` | object | missing | The skin's own snap coloring. When present it replaces the player's snap switch, mode, hold rule and colors, all four at once. An object without `enabled` is ignored. |
| `noteColoring.snap.enabled` | true or false | required | Whether rings take their beat division's color |
| `noteColoring.snap.mode` | `"nearest"`, `"forward"` or `"global"` | `"nearest"` | How a note's beat division is chosen |
| `noteColoring.snap.holdRings` | true or false | `true` | Whether the rings of hold notes take snap colors too. Hold fills never do. |
| `noteColoring.snap.colors` | map of beat division to color | the defaults below | The color of each beat division. The divisions are `"1"`, `"2"`, `"3"`, `"4"`, `"6"`, `"8"`, `"12"` and `"16"`. A division without an entry takes its default. |
| `noteColoring.simultaneous` | object | missing | The skin's own simultaneous-note coloring |
| `noteColoring.simultaneous.enabled` | true or false | missing | Whether simultaneous notes take the color below. Without it the player's choice applies. |
| `noteColoring.simultaneous.color` | color | missing | The ring color of simultaneous notes. Without it the player's color applies (`#FFD700` unless they changed it). |

The default snap colors are: `"1"` `#FF4444`, `"2"` `#6666FF`, `"3"` `#CC44CC`, `"4"` `#FFFF44`, `"6"` `#CC44CC`, `"8"` `#FF8844`, `"12"` `#44FFFF` and `"16"` `#44FF44`.

### Typing sections

A typing section shows its text in a box with a time bar under it. By default the box takes every color from OpenRT's interface theme, so it fits both the light and the dark theme. A skin can set any part of it. Every field is optional, and a part the skin does not set keeps following the theme.

| Field | Type | Default | Meaning |
|---|---|---|---|
| `typing.textSize` | number, 12 to 120 | follows the theme (54) | The size of the text, in pixels on the 1080p canvas. A box that would grow too tall shrinks its text to fit. |
| `typing.padding` | number, 0 to 100 | follows the theme (24) | The space between the box's edge and its text, in pixels |
| `typing.boxFill` | color | follows the theme | The fill of the box |
| `typing.boxBorder` | color | follows the theme | The thin outline of the box |
| `typing.typedColor` | color | follows the theme | Characters typed correctly |
| `typing.wrongColor` | color | follows the theme | A wrong character, and the underline and tint behind it |
| `typing.currentColor` | color | follows the theme | The character to type next |
| `typing.untypedColor` | color | follows the theme | Characters not typed yet |
| `typing.currentGlow` | color | follows the theme | The soft light behind the character to type next, and the bar under it |
| `typing.timeBarColor` | color | follows the theme | The remaining time on the time bar |
| `typing.timeBarTrack` | color | follows the theme | The empty part of the time bar |

### Layout and effects

A skin can set where the keyboard sits and how it behaves. These values are OpenRT's own: Rhythm Typer has no field for them. When a skin is chosen, they set the player's matching settings.

| Field | Type | Default | Meaning |
|---|---|---|---|
| `keyboard.size` | number, 0.2 to 3 | 1 | Key size, as a multiple |
| `keyboard.spacing` | number, 0.2 to 3 | 1 | The distance between keys in a row, as a multiple |
| `keyboard.rowSpacing` | number, 0.2 to 3 | 1 | The distance between rows, as a multiple |
| `keyboard.offsetX` | number, -500 to 500 | 0 | Moves the keyboard sideways, in pixels |
| `keyboard.offsetY` | number, -500 to 500 | 0 | Moves the keyboard up (negative) or down (positive), in pixels |
| `keyboard.rowOffsets` | list of 3 numbers | `[1.75, 2, 2.5]` | How far the top, middle and bottom letter rows are indented, in key widths. A missing, short or non-numeric entry uses its default. |
| `keyboard.split` | number, 0 to 200 | 0 | The gap between the left and right halves, in key widths |
| `keyboard.layout` | string | `"qwerty"` | The keyboard layout. `"qwerty"` exists everywhere. Any other value names a layout the player has defined; a reader that does not have it uses `"qwerty"`. |
| `keyboard.urBarScale` | number, 0 to 2 | 1 | The size of the timing-error bar. 0 hides it. |
| `visual.shapeType` | string | `"rounded_square"` | The key shape: `circle`, `square`, `rounded_square`, `heart`, `star`, `hexagon`, `diamond`, `triangle`, `triangle_flipped` (the triangle turned upside down) or `donut` |
| `visual.particlesEnabled` | true or false | `false` | Whether hits throw particles |
| `visual.keyPressAnimation` | true or false | `true` | Whether a key shrinks slightly when pressed |
| `visual.keyPressGlowIntensity` | number, 0 to 100 | 0 | The strength of the glow around a pressed key, in percent |
| `visual.hitGlowIntensity` | number, 0 to 100 | 0 | The strength of the glow a hit leaves on its key, in percent |

### VSRG playfield (`[1, 1]`)

The optional `vsrg` object configures the vertical-scrolling lane playfield. Omitting `vsrg` keeps the skin at version `[1, 0]`. When `vsrg` is present, writers emit version `[1, 1]`, or `[1, 3]` when a size goes by the keymode (see [Sizes by keymode](#sizes-by-keymode)).

| Field | Type | Default | Meaning |
|---|---|---|---|
| `vsrg.scrollDirection` | `"down"` or `"up"` | `"down"` | Direction notes travel toward the receptors |
| `vsrg.receptorPosition` | number, 0 to 1 | 0.85 | Vertical position of the receptor line as a fraction of the 1080p canvas height |
| `vsrg.columnWidth` | number, 20 to 300 | 96 | Width of each lane in pixels on the 1080p canvas |
| `vsrg.columnWidthByKeymode` | boolean | `false` | Since 1.3. When `true` and `columnWidth` is absent, the lane width goes by the keymode |
| `vsrg.columnSpacing` | number, 0 to 64 | 4 | Horizontal gap between adjacent lanes in pixels |
| `vsrg.noteHeight` | number, 8 to 120 | 28 | Height of a bar note head in pixels; sizes the other shapes in proportion (see [Note shapes](#note-shapes)) |
| `vsrg.noteHeightByKeymode` | boolean | `false` | Since 1.3. When `true` and `noteHeight` is absent, the height of bars goes by the keymode |
| `vsrg.noteShape` | `"bar"`, `"circle"`, `"arrow"` or `"diamond"` | `"bar"` | Shape used to draw VSRG notes when no `noteImage` is set |
| `vsrg.receptorColor` | color | `#FFFFFF66` | Idle color of receptors |
| `vsrg.receptorPressedColor` | color | `#FF6A3D` | Pressed color of receptors |
| `vsrg.laneBackground` | color | `#0E0D0CE0` | Background fill behind the lane stage |
| `vsrg.laneDividerColor` | color | `#FFFFFF1A` | Color of vertical dividers between lanes |
| `vsrg.laneDividerWidth` | number, 0 to 10 | 1 | Width of lane dividers in pixels. 0 draws none. |
| `vsrg.mineColor` | color | `#FF3B4E` | Color of mine notes when no `mineImage` is set |
| `vsrg.scratchColor` | color | `#FF6A3D` | Accent color for scratch lanes |
| `vsrg.holdBodyColor` | color | - | Override fill color for hold bodies; falls back to the lane's note color when omitted |
| `vsrg.holdTailColor` | color | - | Override color for hold tails; falls back to the hold body color when omitted |
| `vsrg.columnColors` | map of keymode label to array of colors | `{}` | Per-keymode column palettes keyed by label (such as `"4K"`, `"7K"`, `"7K+1"`). `#FF6A3D` in the entry of a scratch lane stands for `vsrg.scratchColor`. |
| `vsrg.noteImage` | image object or `null` | - | Image override for tap notes |
| `vsrg.holdBodyImage` | image object or `null` | - | Image override for hold bodies |
| `vsrg.holdTailImage` | image object or `null` | - | Image override for hold tails |
| `vsrg.mineImage` | image object or `null` | - | Image override for mine notes |
| `vsrg.receptorImage` | image object or `null` | - | Image override for idle receptors |
| `vsrg.receptorPressedImage` | image object or `null` | - | Image override for pressed receptors |

#### Default lane colors

A keymode without an entry in `vsrg.columnColors` takes the built-in colors. In every keymode but 9K, lanes are white (`#EBF2FF`) and cyan (`#47C7FF`) from the edges inward, with a yellow (`#FFD13D`) middle lane where the number of lanes that are not scratch lanes is odd. In a keymode of two halves, such as 4K Double or 14K+2, each half is colored as the keymode of its own lanes.

9K, nine lanes with no scratch lane, has the colors PMS players know, from left to right:

| Lane | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 |
|---|---|---|---|---|---|---|---|---|---|
| Color | `#E8E8EC` | `#FFE014` | `#17B355` | `#3D86FF` | `#FF4040` | `#3D86FF` | `#17B355` | `#FFE014` | `#E8E8EC` |

A file that names 9K colors keeps them. The other set the skin editor offers is white and cyan in turns, starting with white.

#### Note colors by beat

A VSRG note takes the color of its lane, or a color for its place in the beat. The player chooses which, by lane unless changed, and a skin with `noteColoring.snap` chooses instead: by beat when `enabled` is `true`, by lane when it is `false`. `noteColoring.snap.mode` and `holdRings` have no meaning here.

The place in the beat is rounded to the nearest 48th of a beat, and the note takes the coarsest division whose grid holds that step. A long note keeps the color of its head. Notes of scratch lanes keep the scratch color either way, and the receptors of the other lanes are gray (`#9A9AA2`) while notes are colored by beat, with a white light above a lane while it is held.

| Division | `"1"` | `"2"` | `"3"` | `"4"` | `"6"` | `"8"` | `"12"` | `"16"` | none of them |
|---|---|---|---|---|---|---|---|---|---|
| Notes | 4th | 8th | 12th | 16th | 24th | 32nd | 48th | 64th | |
| Default color | `#FF4040` | `#4D7CFF` | `#3DDC5A` | `#FFDB3B` | `#FF4FC8` | `#FF9A2E` | `#35E6F0` | `#A8A8A8` | `#FFFFFF` |

A color named in `noteColoring.snap.colors` replaces the default of its division; a division without one keeps the default in this table, not the snap color of the table under [Note coloring overrides](#note-coloring-overrides).

##### Where a beat starts

`.sm`, `.ssc` and BMS charts read from their own files count beats on through stops and tempo changes, and a BMS chart starts its beats anew at each measure line. Every other chart starts a beat at each timing point. An `.ortm` package does not store that count, so a package converted from such a file can show other colors after a stop, after a tempo change inside a beat, or after a BMS measure that does not hold a whole number of beats. Where the tempo is 0, a note keeps its lane's color.

##### Readers from before these rules

A reader from before these rules draws a 9K skin without an entry in `vsrg.columnColors` in white, cyan and yellow. It colors VSRG notes by beat only while the player's own snap coloring is on and the skin does not set `enabled` to `false`, choosing the division by `mode` and following `holdRings`.

#### Sizes by keymode

The built-in look names neither a lane width nor a note height: both go by the keymode, counted in lanes that are not scratch lanes.

| Lanes | 1 to 4 | 5 | 6 | 7 | 8 | 9 and more |
|---|---|---|---|---|---|---|
| Lane width on the 1080p canvas | 144 | 132 | 122 | 112 | 106 | 102 |
| Bar height | 42 | 38.5 | 35.6 | 32.7 | 30.9 | 29.8 |

A skin file says so with `columnWidthByKeymode` and `noteHeightByKeymode` and names no `columnWidth` or `noteHeight`. A number the file names wins, the default values 96 and 28 included, and a file with neither has the default. A reader that does not know the two words therefore draws such a skin with 96 and 28.

However wide the lanes are, the playfield takes at most 72% of the window's width.

#### Note shapes

`bar` notes are as wide as their lane, less a small margin, and `noteHeight` tall. `circle`, `diamond` and `arrow` notes take their size from the lane instead:

- At a `noteHeight` of 28, or by keymode, a circle spans 0.93 of its lane's width, and a diamond (tip to tip) and an arrow 0.95. Other values multiply that by `noteHeight / 28`, up to the whole width of the lane, so from about 30 a shape is as wide as its lane.
- A wider lane, such as a scratch lane, counts as at most 1.15 times a normal lane.
- A shape is at least 8 pixels wide on screen, or as wide as its lane where that is narrower.
- Receptors are outlines of the note's shape and size.
- A long note's body is 0.84 of its note wide and drawn quieter than the head. Its far end is round for circles and for the disc of a scratch lane, and pointed, away from the head, for diamonds and the other arrow notes.
- A mine is an eight-pointed star with a white cross, 0.68 of a note.

The direction of an arrow belongs to the lane's place on screen among the lanes that are not scratch lanes. It does not change with the scroll direction. In the table, the middle lane (&#9670;) is a rounded diamond with a hole.

| Lanes | From left to right |
|---|---|
| 1 | &#9670; |
| 2 | left, right |
| 3 | left, &#9670;, right |
| 4 | left, down, up, right |
| 5 | left, down, &#9670;, up, right |
| 6 | left, down, right, left, up, right |
| 7 | left, down, right, &#9670;, left, up, right |
| 8 and more | the set of half as many lanes twice, around a &#9670; when the number is odd |

A scratch lane of an `arrow` skin has a disc with a hole.

A note of every shape is on time when its center is on the receptor line. A long note that was let go takes one color of the player's setting in every lane, gray unless changed, and is drawn under the receptors. Held again, it looks like any held note, unless the player chooses otherwise. A skin has no say in either.

### Values kept for Rhythm Typer

| Field | Type | Default | Meaning |
|---|---|---|---|
| `rhythmTyper` | map of text to any JSON value | `{}` | Rhythm Typer values that this format has no field for, written back when the skin is converted to `.rts`. Each name is a dot-separated path in the `.rts` file, such as `colors.holdNoteThickness`. See [What is kept](#what-is-kept). |

## How colors are chosen

These rules say which field a color comes from. They apply to every skin, whether it was made as an `.orts` or converted from an `.rts`.

**A key.** For key `n`, at rest or pressed:

1. The fill is `keys.fills[n]` at rest, or `keys.pressedFills[n]` when pressed. Without an entry it is `keys.fill` or `keys.pressedFill`.
2. The outline color is `keys.borders[n]`, else `keys.border`. Its width is `keys.borderWidth`.
3. The label color is `labels.colors[n]` when it exists, whether the key is pressed or not. Otherwise it is `labels.color` at rest and `labels.pressedColor` when pressed.
4. If `keys.pressedFill` is fully transparent, a pressed key is drawn exactly like a key at rest.

**A note's ring.** A tap or catch note on key `n` takes the first color that applies:

1. The simultaneous-note color, when simultaneous coloring is on and the note is simultaneous.
2. The snap color of its beat division, when snap coloring is on.
3. `approach.colors[n]`, else `approach.color`.

**A hold note on key `n`.** Its *hold color* is the first that exists of `hold.colors[n]`, `approach.colors[n]` and `hold.color`. Its *held color*, used while the key is held, depends on whether the key has its own hold color:

- If `hold.colors[n]` exists, the held color is `hold.heldColors[n]` when that exists, and `hold.colors[n]` otherwise.
- If it does not, the held color is the first that exists of `approach.colors[n]`, `hold.heldColor` and `hold.color`.

- A start or end ring takes the simultaneous color, then the snap color (when `holdRings` allows it), then the hold color, then the approach ring color. A ring never takes the held color.
- The fill takes the simultaneous color when both ends of the hold are simultaneous notes, then the held color while the key is held (the hold color otherwise), then the accent at 60% opacity (80% while held). The fill is then made `hold.opacity` as opaque.

## Defaults and fallback

A field that is missing, or that a reader ignores because its value is invalid, means the value of OpenRT's default skin. The Default column of each table gives it. For the four `vsrg` fields named under [Fields](#fields), the table applies, not the built-in skin.

- A skin never inherits from another skin. A field is either in the skin or it takes the default. This version has no way to name a parent skin.
- Groups can be left out whole. A missing group is the same as a group with no fields.
- A missing per-key map is the same as an empty map.
- Elements with no default value (`hold.color`, `hold.heldColor`, and every image and sound) behave as the tables say.

## Converting to and from Rhythm Typer

A Rhythm Typer skin is a `.rts` file: a zip archive with a `skin.json` at its root. The conversion follows [Converting to and from Rhythm Typer](README.md#converting-to-and-from-rhythm-typer). Nothing that matters for play is dropped on import, and a converted skin looks the same in Rhythm Typer, except for [Differences that remain](#differences-that-remain).

### Two kinds of `.rts` key look

A `.rts` skin can describe its keys in two ways, and the importer reads whichever the file uses:

- **Custom colors.** The file sets `colors.keyColor`. Every key is drawn from one fill, one border, one label color and one label size.
- **Per-key colors (the legacy look).** The file does not set `colors.keyColor`. Each key takes its own entry in `keyColors`, `keyBorderColors` and `keyLabelColors`, then the file's `border` and `label`, then Rhythm Typer's fixed colors.

The importer writes the result into the fields of this format. It writes a value for every field where Rhythm Typer would have used a fixed color of its own, so that the skin looks the same without it:

| `.orts` field | Custom colors, when the file leaves it out | Per-key colors, when the file leaves it out |
|---|---|---|
| `keys.fill` | (always set, from `keyColor`) | `#2A2A3E` |
| `keys.pressedFill` | `#3B82F6` | `#6366F1` |
| `keys.border` | `#47475B` | `#444444` |
| `labels.color` | `#E2E8F0` | `#FFFFFF` |
| `labels.pressedColor` | `#FFFFFF` | the value of `labels.color` |
| `labels.size` | 28 | 18 |
| `labels.pressedSize` | (not written: the default, `labels.size` + 2, is what Rhythm Typer draws) | the value of `labels.size`, always, because Rhythm Typer draws a pressed label at the normal size |
| `approach.color` | `#00D9FF` | `#00D9FF` |

### Reading and writing colors

- **Import.** The importer reads `#RGB`, `#RRGGBB`, `#RRGGBBAA`, `rgb(r, g, b)`, `rgba(r, g, b, a)`, and the object `{ "r": 0-255, "g": 0-255, "b": 0-255, "a": 0-1 }`. It writes `#RRGGBB`, or `#RRGGBBAA` when the alpha is below 1. Alpha times 255 is rounded to the nearest whole number, a tie going away from zero (an alpha of 0.5 gives 128). A color the importer cannot read is left out, so the field takes its default, and the importer lists it.
- **Export.** Rhythm Typer hands some colors to its canvas as they are, and an object there draws nothing. So `colors.border`, `colors.label`, `colors.approachCircle`, `colors.holdNote`, `colors.holdNoteActive`, every per-key map and `snapColors` are written as text: `#RRGGBB`, or `#RRGGBBAA` when the alpha is below 1. A kept color whose alpha that text cannot hold is written as `rgba(r, g, b, a)`. Every other color is the `{ "r", "g", "b", "a" }` object, with alpha as `AA / 255` rounded to three decimals, which can differ from the original in the third decimal. [What is kept](#what-is-kept) says how the original is restored.

### Fields, both ways

Names starting with `colors.` are inside the `colors` object of the `.rts` skin's `skin.json`. All others are at its top level. A key name in a per-key map is lowercased and matched to one of the 41 keys: `qwertyuiop`, `asdfghjkl;`, `zxcvbnm,./` for `0` to `29`, `1234567890` for `30` to `39`, and `" "` or `"space"` (case-insensitively) for `40`. Rhythm Typer looks up `" "` for the space bar in these maps, so export writes that, and import takes `" "` when a map has both. Export writes letters in lowercase.

| `.orts` field | `.rts` field | Notes |
|---|---|---|
| `version` | none | The `.rts` has no format version. The converter writes `[1, 0]`. |
| `name` | `name` | An empty or missing name becomes the file's name. |
| `author` | `author` and `creator` | Rhythm Typer's skin files say `creator`. Import reads `author`, else `creator`, and keeps a `creator` that says something else. Export writes both. |
| `skinVersion` | `version` | Rhythm Typer's `version` is the author's text label. On export an empty `skinVersion` writes `"1.0"`. |
| `description` | `description` | |
| `accent` | `colors.accent` | |
| `judgments.colors.marvelous` | `colors.judgmentMarvelous` | |
| `judgments.colors.perfect` | `colors.judgment300` | |
| `judgments.colors.great` | `colors.judgment200` | |
| `judgments.colors.good` | `colors.judgment100` | |
| `judgments.colors.bad` | `colors.judgment50` | |
| `judgments.colors.miss` | `colors.judgmentMiss` | |
| `judgments.images.<name>` | `judgments.<name>` | The `.rts` holds a path, or an object `{ "image": path, "scale": number }`. Import turns a path into `{ "file": path, "scale": 1 }`. Export writes a path when the scale is 1 and the object otherwise. |
| `keys.images`, `keys.pressedImages`, `keys.image`, `keys.pressedImage` | `keys` | The `.rts` maps a [picture name](#picture-and-sound-names) to a path. It has no scale, so import sets 1 and export drops any other scale. |
| `keys.fill` | `colors.keyColor`; on export also `colors.keyColors.<key>` for every key that is in neither `keys.fills` nor the kept `colors.keyColors` | Import reads `keyColor` only when the file uses custom colors. Rhythm Typer's legacy look has no base fill, so export gives each key its own entry. |
| `keys.fills` | `colors.keyColors` | Rhythm Typer draws these whether or not the file has `keyColor`, so both kinds of look import them. With custom colors, an entry equal to `keyColor` is what export writes for a key without a fill of its own and is not imported. On export the skin's entries are merged key by key with the kept ones. |
| `keys.pressedFill` | `colors.keyPressedColor` | |
| `keys.pressedFills` | `colors.keyPressedColors` | Imported with either kind of look. |
| `keys.border` | `colors.keyBorderColor` and `colors.border` | Import reads `keyBorderColor` with custom colors and `border` with per-key colors. Export writes both. |
| `keys.borders` | `colors.keyBorderColors` | Imported with either kind of look. |
| `keys.borderWidth` | `colors.keyBorderThickness` | Default 2. |
| `labels.shown` | `colors.keyLabelEnabled` | |
| `labels.size` | `colors.keyLabelSize` and `colors.labelSize` | Import reads `keyLabelSize` with custom colors and `labelSize` with per-key colors. Export writes both. |
| `labels.color` | `colors.keyLabelColor` and `colors.label` | Import reads `keyLabelColor` with custom colors and `label` with per-key colors. Export writes both. |
| `labels.pressedColor` | `colors.keyLabelPressedColor` | With per-key colors Rhythm Typer does not read a pressed label color, so import sets `labels.pressedColor` to the value of `labels.color` and keeps any `keyLabelPressedColor` in `rhythmTyper`. |
| `labels.colors` | `colors.keyLabelColors` | Imported with either kind of look. |
| `approach.color` | `colors.approachCircle` and `colors.approachCircleColor` | Import reads `approachCircle` first, then `approachCircleColor`. Export writes both. |
| `approach.thickness` | `colors.approachCircleThickness` | |
| `approach.colors` | `colors.keyApproachCircles` | Imported with either kind of look. |
| `hold.color` | `colors.holdNote`, `colors.holdNoteColor` and `colors.holdNoteBorderColor` | Import reads the first of `holdNote`, `holdNoteColor` and `holdNoteBorderColor` that exists. Export writes all three. When `hold.color` is missing, export writes none of them and Rhythm Typer uses its own. |
| `hold.heldColor` | `colors.holdNoteActive` and `colors.holdNoteActiveColor` | Import reads `holdNoteActive` first. Export writes both, and neither when the field is missing. |
| `hold.opacity` | `colors.holdNoteOpacity` | |
| `hold.colors` | `colors.keyHoldNotes` | |
| `hold.heldColors` | `colors.keyHoldNotesActive` | |
| `sounds.<name>` | `sounds.<name>` | A path in both. |
| `hitsounds.<set>-<part>` | `hitsounds.<set>-<part>` | A path in both. |
| `noteColoring.snap.enabled` | `snapColoringEnabled` | The `.rts` holds the whole snap override at its top level. It is imported only when `snapColoringEnabled` is present. |
| `noteColoring.snap.mode` | `snapColors.relativeSnapMode` | A skin that names none is imported as `"forward"`, as Rhythm Typer reads it, and a name Rhythm Typer does not know as `"global"`. |
| `noteColoring.snap.holdRings` | `snapColors.holdNoteSnapColoringEnabled` | |
| `noteColoring.snap.colors` | `snapColors.1`, `snapColors.2`, and so on | One entry per beat division. |
| `noteColoring.simultaneous.enabled` | `colors.simultaneousNotesEnabled` | |
| `noteColoring.simultaneous.color` | `colors.simultaneousNoteColor` and `colors.simultaneousNoteGlowColor` | Import reads `simultaneousNoteColor`. Export writes the same color to both, because Rhythm Typer sets them together, unless the glow color is kept. |
| `typing.textSize` | `colors.typingTextSize` | Read with either kind of look. A size outside 12 to 120 is held to that range. |
| `typing.padding` | `colors.typingPadding` | A padding outside 0 to 100 is held to that range. |
| `typing.boxFill` | `colors.typingBackgroundColor` | |
| `typing.boxBorder` | `colors.typingBorderColor` | |
| `typing.typedColor` | `colors.correctCharColor` | |
| `typing.wrongColor` | `colors.incorrectCharColor` | |
| `typing.currentColor` | `colors.currentCharColor` | |
| `typing.untypedColor` | `colors.pendingCharColor` | |
| `typing.timeBarColor` | `colors.progressBarColor` | |
| `typing.timeBarTrack` | `colors.progressBarBackgroundColor` | |
| `typing.currentGlow` | none | The `.rts` has no field for it. Export leaves it out, so the `.rts` holds only the ten typing fields above, and an import of an `.rts` never sets it. |
| `keyboard.*` | `keyboard.*` | Same names. A converter writes these to a `.rts` and Rhythm Typer ignores them. |
| `labels.pressedSize` | none | Rhythm Typer has no field for it. See [Differences that remain](#differences-that-remain). |
| `visual.*` | `visual.*` | Same names. Import turns the shape names `rectangle` into `square` and `rounded_rect` into `rounded_square`. Export writes `triangle` for `triangle_flipped`, which Rhythm Typer does not have, and Rhythm Typer settings never name it. |
| `rhythmTyper` | everything below | See [What is kept](#what-is-kept). |

### Picture and sound names

These are the names Rhythm Typer looks up in a skin file. The last column says what OpenRT's game does with a `.rts` skin that uses the name; everything in the table is kept and written back on export, whether or not the game uses it yet.

| `.rts` name | What it is | `.orts` field | Used in play by OpenRT |
|---|---|---|---|
| `keys.key-<key>` | The picture of one key. `<key>` is the label on the key in lowercase, such as `key-a` or `key-;` | `keys.images` | Not yet |
| `keys.key-down-<key>` | The picture of one key while pressed | `keys.pressedImages` | Not yet |
| `keys.key-all` | The picture of every key without its own | `keys.image` | Not yet |
| `keys.key-down-all` | The same, while pressed | `keys.pressedImage` | Not yet |
| `judgments.<name>` | A judgment picture: `perfect`, `good`, `ok`, `miss`, `caught`, `catch_miss` | `judgments.images.<name>` | Not yet |
| `sounds.<name>` | `hitsound`, `typesound`, `correctsound`, `combobreak`, `applause`, `failsound`, `buttonsound` | `sounds.<name>` | Not yet |
| `sounds.burstsound` | A press that a burst note counts | none, kept in `rhythmTyper` | Not yet |
| `hitsounds.<set>-<part>` | `<set>` is `normal`, `soft` or `drum`; `<part>` is `hitnormal`, `hitclap`, `hitwhistle`, `hitfinish` or `sliderslide` | `hitsounds.<set>-<part>` | Not yet |
| `hitsounds.<set>-<part><number>` | A numbered hitsound, such as `soft-hitclap2` | none, kept in `rhythmTyper` | Not yet |

A key is one of the 41 [keys](README.md#keys), written by its QWERTY label. Import also reads a key name without the prefix (`a`), which counts only when the file has no `key-a`, and export writes it as `key-a`. A label from another layout (`key-ö`) has no key number and is kept in `rhythmTyper`. Rhythm Typer draws no picture on the space bar.

### What is kept

These `.rts` fields have no field in this format. Import copies them into `rhythmTyper`, and export writes them back unchanged:

| `.rts` field | Why it has no `.orts` field |
|---|---|
| `colors.holdNoteThickness` | A hold outline uses `approach.thickness` |
| `colors.simultaneousNoteGlowColor` | This format has one simultaneous color |
| `colors.ignoreSimultaneousForHoldNotes` | Only the player's setting decides it, so the value stays in the `rhythmTyper` map |
| `colors.noteOpacity` | The player sets how opaque idle keys are |
| `colors.background`, `colors.keyboardBackground`, `colors.keyDefault`, `colors.keyPressed`, `colors.noteDefault` | A skin that is not built into OpenRT does not use them |
| `sounds.burstsound`, numbered hitsounds, `colors.keyHoverColors` | This format has no field for them |
| Entries of a per-key map whose name is not one of the 41 keys, such as `enter` | Notes use only the 41 keys |
| Fields that the file's kind of key look does not read, such as `colors.keyBorderColor`, `colors.keyLabelColor`, `colors.keyLabelSize` and `colors.keyLabelPressedColor` in a file with per-key colors, or `colors.border`, `colors.label` and `colors.labelSize` in a file with custom colors | Only the fields of the kind in use are imported |
| Losing duplicates, such as `colors.approachCircleColor` when `colors.approachCircle` also exists | The first field in the order above is the one read |
| Any field the importer does not know | Unknown fields are always kept |

Two more things are kept: a color whose alpha cannot be written exactly in `#RRGGBBAA` (for example `a` of 0.5, which rounds to 128 out of 255 and then reads back as 0.502), and every value the importer could not read. For these, `rhythmTyper` holds the original `.rts` value under its path.

When the skin is exported, `rhythmTyper` is written first. Then every field of this format is written over it, except a kept color whose conversion equals the skin's current color: that one stays as it was, with its original alpha. A skin edited after import therefore exports its new values.

A per-key map is kept as one whole object under the map's own path, such as `colors.keyColors`. An empty or missing per-key map is not written, so a kept map of the same name stays. A per-key map that holds entries is merged into the kept one key by key: the skin's entry wins for a key that both have, and kept entries for other keys stay.

### Differences that remain

- **Hidden elements.** A `null` image or sound has no `.rts` form. Export leaves the entry out, and Rhythm Typer shows or plays its default.
- **A missing hold color.** When `hold.color` is missing, the hold fields are left out of the `.rts` and Rhythm Typer uses its own colors.
- **Key image scale.** An image scale other than 1 on a key image is lost on export.
- **One color for all keys.** A `.rts` can hold both `colors.keyColor` and per-key tables. Rhythm Typer draws the per-key colors, and so does the skin once converted to `.orts`; OpenRT's game draws the `.rts` itself with the one color.
- **Pressed label size.** Rhythm Typer has no field for it. A `.rts` with custom colors draws a pressed label 2 pixels larger, and one with per-key colors draws it at the normal size. Import sets `labels.pressedSize` so the skin looks the same. An exported skin always has a base fill (`colors.keyColor`), so Rhythm Typer draws its pressed labels 2 pixels larger, whatever `labels.pressedSize` says.
- **Layout and effects.** Rhythm Typer ignores `keyboard` and `visual`.

## Example

A short skin: warm colors, round keys, a few overrides and two sounds.

```json
{
  "version": [1, 0],
  "name": "Paper Lanterns",
  "author": "Example Studio",
  "skinVersion": "1.2",
  "description": "Warm paper colors with round keys.",
  "accent": "#F2A65A",
  "keys": {
    "fill": "#2B2118E6",
    "pressedFill": "#F2A65A",
    "border": "#FFFFFF33",
    "borderWidth": 3,
    "fills": { "10": "#3A2B1D", "13": "#3A2B1D" }
  },
  "labels": { "size": 26, "color": "#F7E8D0", "pressedColor": "#1C140C" },
  "approach": {
    "color": "#FFD08A",
    "thickness": 4,
    "colors": { "10": "#FF9F6B" }
  },
  "hold": { "color": "#FFD08A99", "heldColor": "#FFD08ACC", "opacity": 0.6 },
  "judgments": {
    "colors": { "perfect": "#FFE9B8", "miss": "#E5484D" },
    "images": {
      "perfect": { "file": "images/perfect.png", "scale": 1.2 },
      "miss": null
    }
  },
  "sounds": { "typesound": "sounds/tap.ogg", "combobreak": null },
  "hitsounds": { "normal-hitnormal": "sounds/hit.wav" },
  "noteColoring": {
    "snap": {
      "enabled": true,
      "mode": "nearest",
      "holdRings": true,
      "colors": { "4": "#FFD866", "8": "#FF8A5B" }
    },
    "simultaneous": { "enabled": true, "color": "#FFFFFF" }
  },
  "keyboard": { "size": 1.1, "split": 40 },
  "visual": { "shapeType": "circle", "keyPressGlowIntensity": 30 }
}
```

In this skin the keys `A` (10) and `F` (13) have their own fill, and `A` also has its own ring color. The `miss` image is `null`, so no miss image is shown. `combobreak` is `null`, so that sound is silent. Everything the file leaves out takes the default.

## Validation

A reader checks the package first, then `skin.json`. A problem in a value is never a reason to refuse the skin: the reader uses the default for that one field, keeps the rest, and lists the problem so the skin's author can fix it.

| Problem | The reader |
|---|---|
| The zip breaks a rule of [the shared package rules](README.md#every-file-is-a-zip-package) (unsafe name, repeated name, unknown compression, encryption, too large) | Refuses the package |
| `skin.json` is missing, is larger than 1 MiB, is not valid JSON, or is not an object | Refuses the package |
| `version` is missing or is not a list of two whole numbers | Refuses the package |
| The major version is newer than the reader supports | Refuses the package and says which version it found |
| The minor version is newer than the reader supports | Opens the skin and skips fields it does not know |
| A field has the wrong type, such as text where a number belongs | Uses the field's default |
| A color is not `#RRGGBB` or `#RRGGBBAA` (a color name, `#FFF`, `rgb(1, 2, 3)`, or a wrong digit) | Uses the field's default. In a per-key map, ignores that entry. |
| A number is outside its range | Uses the nearest end of the range |
| A per-key map has a name that is not a key number from `"0"` to `"40"` | Ignores that entry |
| A file path is not allowed (absolute, `..`, backslash, or `skin.json`) | Treats the field as missing |
| A file path names no entry in the package | Treats the field as missing |
| A file has the wrong type for its field (such as a `.txt` file as an image) or cannot be decoded | Treats the field as missing |
| `scale` is missing | Uses 1 |
| `file` is missing from an image object | Treats the field as missing |
| An image or sound name is not in the lists above, or an unknown field appears | Skips it and keeps it on re-save |
| `noteColoring.snap` has no `enabled` | Ignores the whole `noteColoring.snap` object |
| `visual.shapeType` is not one of the ten shapes | Uses the default shape |
| `keyboard.rowOffsets` has a missing or non-numeric entry | Uses the default for that row |
