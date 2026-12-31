# Storyboard format (`.ortb`)

A storyboard changes how OpenRT looks while a chart plays. It can move and rotate the playfield, restyle single keys, notes and approach rings, move a camera, add images, text and colored shapes, and style the text of typing sections. It never changes the notes, the timing or the score.

This page defines the storyboard format, the contract between the game and storyboard writers. Storyboards have no Rhythm Typer equivalent and are left out of any export.

The rules every OpenRT format shares (zip packages, CBOR encoding, versions, ticks, key numbers) are in the [format overview](README.md). This page assumes you have read them.

## Contents

1. [The package](#the-package)
2. [The model](#the-model)
3. [Targets and channels](#targets-and-channels)
4. [`storyboard.cbor`](#storyboardcbor)
5. [Scripts](#scripts)
6. [Beats and ticks](#beats-and-ticks)
7. [Limits](#limits)
8. [A worked example](#a-worked-example)
9. [Versioning](#versioning)

## The package

A storyboard is a zip archive with the extension `.ortb`. A map package (`.ortm`) may carry the same content as a folder named `storyboard/`. The two hold exactly the same entries, so a standalone `.ortb` is that folder zipped. All paths below are relative to the package root (or to the `storyboard/` folder).

| Entry | Required | Holds |
|---|---|---|
| `storyboard.cbor` | Yes | The main entry: version, declared assets, the list of scripts, and any timeline data written directly. See [`storyboard.cbor`](#storyboardcbor). |
| `scripts/*.js` | No | JavaScript files that build more of the timeline. See [Scripts](#scripts). |
| `images/*` | No | PNG or JPEG images for sprites. |
| `fonts/*` | No | TrueType or OpenType fonts for text. |
| `shaders/*` | No | Shader source files. Reserved: see [Reserved for later](#reserved-for-later). |
| `cache/<key>.cbor` | No | A timeline that scripts already generated. See [The generated-timeline cache](#the-generated-timeline-cache). |

The folder names are conventions. A script or an asset can sit at any path that follows the [archive rules](README.md#every-file-is-a-zip-package).

## The model

### The words

- **Target**: a thing the storyboard changes, such as the playfield, key 12, the camera or a sprite the storyboard created.
- **Channel**: one number or color of a target, such as the playfield's `rotation` or a key's `scale`. Every channel has a default value, which is what the game draws when the storyboard says nothing.
- **Change** (also called a **keyframe**): an instruction on one channel: "starting at this time, move to this value over this long, using this ease".
- **Ease**: the curve of a change. It maps the progress of a change (0 at its start, 1 at its end) to how far the value has moved. `linear` moves at a steady speed. `cubicOut` starts fast and slows down.
- **Track**: all the changes of one kind on one channel of one target, in time order.
- **Reaction**: a declared effect that starts when something happens, such as a hit on key 5. See [Reactions](#reactions).
- **Layer**: where a sprite, text or shape is drawn relative to the playfield. See [Layers and draw order](#layers-and-draw-order).
- **Script**: a JavaScript program that builds tracks, objects and reactions when the map loads. A script never runs while the chart plays.

### Pure function of song time

The engine computes every channel's value from the timeline, the song time and the play's input log, and from nothing else. There is no clock, no random number and no state carried from the previous frame. Seeking, retrying and watching a replay therefore show the same picture at the same song time and the same log.

The only input that is not a function of time alone is the player's own play. Reactions to hits, misses and key presses (`hit`, `miss`, `press` and `release`) are a function of song time and the **input log**: the list of the play's presses, releases, hits and misses so far. A live play builds the log as it happens. A replay rebuilds it by judging the recorded events again. A retry starts with an empty log. For the same log, the picture is the same. The reactions `note`, `sectionStart` and `sectionEnd` need no input: they depend on the chart alone.

"Song time" is the time of the picture being drawn: the chart clock with the player's audio and visual offsets already taken off, as for drawing the notes, so a storyboard lines up with the notes on screen. Every duration in a storyboard is song time. At a playback rate of 1.5, a 300 ms change lasts 200 ms of real time.

### Coordinates and units

- The screen is the 1920 by 1080 **canvas** that OpenRT scales to the window. The origin is the center of the screen. X grows to the right and y grows downward.
- A rotation is in degrees, clockwise when positive.
- A scale of 1 is normal size. A negative scale mirrors.

In the file, every channel value is a whole number. The format uses no floating-point numbers, so each value is stored in thousandths of its unit:

| Unit | Stored as | Example |
|---|---|---|
| Pixels (`px`) | Canvas pixels times 1000 | `-120500` is 120.5 pixels to the left |
| Degrees (`deg`) | Degrees times 1000 | `4000` is 4 degrees |
| Ratio (`ratio`) | The ratio times 1000 | `1000` is 1.0; alpha `1000` is fully opaque |
| Color (`color`) | One unsigned integer `0xRRGGBBAA`: red, green, blue and alpha, 8 bits each | `0xff8800ff` is opaque orange |

Scripts do not use thousandths. They write pixels, degrees and plain ratios, and the script API rounds to the nearest thousandth (a tie rounds away from zero) when it writes the timeline.

A color change blends the four components separately. Blending happens in the stored (non-linear) color values, with straight (non-premultiplied) alpha.

### How a channel gets its value

At song time `t`, the engine computes a channel's value in five steps:

1. **Base.** Start from the channel's default. A color channel such as a key's `fill` starts as "no override": the game draws the color it would draw without a storyboard.
2. **Set changes.** Take all *set* changes on the channel (see below) and apply the rules for set changes. If none has started yet, the value stays at the base.
3. **Add changes.** Add the contribution of every *add* change on the channel.
4. **Reactions.** Add the contribution of every active reaction effect on the channel.
5. **Range.** Clamp the result to the channel's range, listed in the [channel table](#channels).

A track has a **mode**, either *set* or *add*. A change is one entry `(start, duration, value, ease)` in a track.

**Set changes** give the channel a value.

- The changes of all set tracks on one channel are merged into one list ordered by start time. Changes with equal start times keep the order of the file: track order first, then position in the track.
- Look at the last change in that list whose start is at or before `t`. Call it the *current change*. Earlier changes matter only through the value they left at the moment the current change started.
- A change starts from the channel's value at the moment the change starts, as the earlier changes defined it. That start value is the set value, before add changes, reactions and clamping. The current change moves from that start value to its `value` over its `duration`, following its ease. After its end it holds `value` until a later change starts.
- A change that starts while an earlier one is still running cuts the earlier one off. The new change starts from where the earlier one had got to.
- A duration of 0 is an instant jump.
- A color change that starts while the channel has no override starts from the color the game would draw without the storyboard.
- The value `null` on a color channel clears the override. It is allowed only with a duration of 0.

**Add changes** offset the value on top of the set value.

- An add change contributes `amount * ease(progress)`: nothing before its start, a rising share during the change, and the full `amount` after its end. The contribution stays at `amount` until the end of the song.
- The contributions of all add changes on a channel are summed, in any order. To make a pulse, add an amount, then add the same amount with the opposite sign. The script helper `pulse` does this.
- Add changes are not allowed on color channels, because adding colors has no useful meaning.

Progress is `(t - start) / duration`, clamped to the range 0 to 1 before the ease is applied. With duration 0, progress is 1 from the start on.

### Eases

An ease turns progress `p` (0 to 1) into eased progress `e`. Ids 0 to 8 are the curves OpenRT already offers for approach rings, with the same formulas. Unlike the approach ring's `linear`, storyboard eases always clamp `p` first.

| Id | Name | Eased progress `e` |
|---|---|---|
| 0 | `linear` | `p` |
| 1 | `cubicIn` | `p^3` |
| 2 | `cubicOut` | `1 - (1 - p)^3` |
| 3 | `cubicInOut` | `4 * p^3` for `p < 0.5`, else `1 - (-2p + 2)^3 / 2` |
| 4 | `expoIn` | `0` for `p = 0`, else `2^(10p - 10)` |
| 5 | `expoOut` | `1` for `p = 1`, else `1 - 2^(-10p)` |
| 6 | `expoInOut` | `0` at `p = 0`, `1` at `p = 1`, else `2^(20p - 10) / 2` for `p < 0.5` and `(2 - 2^(-20p + 10)) / 2` otherwise |
| 7 | `bounceOut` | with `n = 7.5625` and `d = 2.75`: `n * p^2` for `p < 1/d`; else `n * q^2 + 0.75` with `q = p - 1.5/d` for `p < 2/d`; else `n * q^2 + 0.9375` with `q = p - 2.25/d` for `p < 2.5/d`; else `n * q^2 + 0.984375` with `q = p - 2.625/d` |
| 8 | `backOut` | `1 + 4 * (p - 1)^3 + 3 * (p - 1)^2` (overshoots 1) |
| 9 | `jump` | `0` until the change ends, then `1` (not the beat-grid `stepped` curve of approach rings) |
| 10 | `sineIn` | `1 - cos(pi * p / 2)` |
| 11 | `sineOut` | `sin(pi * p / 2)` |
| 12 | `sineInOut` | `-(cos(pi * p) - 1) / 2` |
| 13 | `quadIn` | `p^2` |
| 14 | `quadOut` | `1 - (1 - p)^2` |
| 15 | `quadInOut` | `2 * p^2` for `p < 0.5`, else `1 - (-2p + 2)^2 / 2` |

Ids 16 to 255 are reserved for later eases. A reader that meets an unknown id treats it as `linear` and logs a warning. The eased value of a change is `from + (value - from) * e`, so an ease that overshoots 1 goes past `value` for a while.

### Reactions

A **reaction** is declared data, not code that runs during play. It says: "when this kind of event happens, apply these effects to these channels".

An event is one of:

| Id | Trigger | When it happens | Depends on the player's input |
|---|---|---|---|
| 0 | `note` | At a note's scheduled start time, as if it were hit perfectly | No |
| 1 | `hit` | When the player hits a note with any judgment but Miss | Yes |
| 2 | `miss` | When a note is judged a Miss | Yes |
| 3 | `press` | When the player presses a key | Yes |
| 4 | `release` | When the player releases a key | Yes |
| 5 | `sectionStart` | At the start of a typing section | No |
| 6 | `sectionEnd` | At the end of a typing section | No |

A reaction can narrow the events it reacts to with filters: key numbers, note types (0 tap, 1 hold, 2 catch, 3 typing note), judgments (0 marvelous, 1 perfect, 2 great, 3 good, 4 bad, 5 miss) and a time window in song time. A filter that is absent matches everything.

The time of an event is the song time at which its envelopes start. For `note`, `sectionStart` and `sectionEnd` it is the scheduled time. For `press`, `release` and for the `hit` or `miss` that a press or release causes, it is the event's judged time on the chart clock: the raw event time with the judgment offsets applied, as the [replay format](ortr.md#re-judging) defines it. A note that expires unplayed is missed at its start time plus the Miss window.

Each event starts one **envelope** for each effect of the reaction. An effect has an `amount`, an `attack`, a `hold` and a `release`, all durations in ticks:

- During the attack, the envelope rises from 0 to 1 (`ease(progress)`).
- During the hold, it stays at 1.
- During the release, it falls from 1 back to 0 (`1 - ease(progress)`).

On a numeric channel, the effect adds `amount * envelope` to the channel. On a color channel, the effect blends the channel's color toward `amount` (a color) by the envelope. Envelopes of the same reaction overlap and add up: ten hits in quick succession give a larger pulse. The effect's target may be "the key of the event", so one reaction can flash whichever key was hit.

### Layers and draw order

A sprite, text or shape belongs to one of four layers. From back to front, the game draws:

| Order | What | Camera | Playfield transform |
|---|---|---|---|
| 1 | The map's background image (target `background`) | No | No |
| 2 | Layer 0, `background` | Yes | No |
| 3 | The keys | Yes | Yes |
| 4 | Layer 1, `field` | Yes | Yes |
| 5 | Notes and approach rings, hit particles and judgment popups | Yes | Yes |
| 6 | Layer 2, `foreground` | Yes | No |
| 7 | The HUD: the score display and the hit-timing bar (target `hud`) | No | No |
| 8 | Layer 3, `overlay` | No | No |

The **camera** moves the whole scene except the HUD, the overlay layer and the map's background image. The camera does not move the map background; the background has its own channels (`x`, `y`, `rotation`, `scale`, `dim` and `color`). The **playfield transform** applies to what belongs to the playfield (rows 3 to 5, and layer 1). A key's own transform applies first, then the playfield's, then the camera's. Keys, notes and rings are rotated, scaled and moved inside that chain.

Inside one layer, objects are drawn in order of their `z` number (lower first). Objects with equal `z` are drawn in the order they were created.

The player's own background dim always applies. The storyboard's `dim` channel only darkens further.

### Storyboard visuals

A storyboard may change anything it is allowed to touch, including hiding notes. The player keeps control through a setting called **Storyboard visuals**:

- With the setting on, the storyboard is applied.
- With the setting off, the storyboard's visual changes are not applied at all, and the chart plays with the plain look, as if it had no storyboard. The scripts then have no part in drawing and need not run.
- The setting changes only what is drawn. Notes, timing, judging and the score are the same either way.
- A replay records the setting as it was during the play (key 22 of the [replay format](ortr.md#top-level-keys)). The key is left out when the chart has no storyboard.

## Targets and channels

A target is named by a **target reference**: a CBOR array `[kind]` or `[kind, index]`.

| Kind | Target | Index | What it covers |
|---|---|---|---|
| 0 | `playfield` | none | The keys, notes, rings, hit particles, judgment popups and layer 1. Not the HUD. |
| 1 | `camera` | none | The view of the whole scene except the HUD, the overlay layer and the map's background image. |
| 2 | `background` | none | The map's background image. |
| 3 | `hud` | none | The score display and the hit-timing bar. |
| 4 | `key` | Key number 0 to 40, or absent for all 41 keys | One keyboard key: its shape, fill, border, label and glow. |
| 5 | `note` | Key number 0 to 40, or absent for all 41 | The indicators of the notes of that key: the rings and a hold's fill. |
| 6 | `ring` | Key number 0 to 40, or absent for all 41 | The closing rings of the notes of that key. |
| 7 | `typing` | Typing section number (0 is the first by start time), or absent for all | The text of a typing section. |
| 8 | `object` | Index into the storyboard's `objects` list | A sprite, text or shape the storyboard created. |
| 9 | `shader` | Index into the `shaders` list | Reserved. |

Key numbers are positions, as in the [overview](README.md#keys): 0 to 29 are the letter keys, 30 to 39 are the number row, and 40 is Space. An index of `-1` is allowed only in a reaction effect: it means "the key of the event" and applies to kinds 4, 5 and 6.

When a target reference names all 41 keys (or all typing sections), a change on it applies to each one with the same values.

A note and its rings follow the key's `x` and `y` offsets, so moving a key moves its notes with it. The key's own `rotation` and `scale` do not apply to its notes; use the `note` target for that.

### Channels

Every channel has one id, used in `storyboard.cbor`, and one name, used in scripts. The "Used by" column lists the target kinds that accept the channel. A track that names a channel its target does not accept is invalid.

The **Unit** column is the unit scripts use. The **Default** and **Range** columns are in the stored form of the file: the script value times 1000, so `1000` is a ratio of 1, and `-10000000` is -10,000 pixels. A color is one stored integer, as in the [units table](#coordinates-and-units).

| Id | Name | Unit | Default | Range | Used by | Meaning |
|---|---|---|---|---|---|---|
| 0 | `x` | px | 0 | -10000000 to 10000000 | playfield, camera, background, hud, key, note, typing, object | Move to the right. For `camera`: the point of the scene the view is centered on moves right, so the scene appears to move left. |
| 1 | `y` | px | 0 | -10000000 to 10000000 | same as `x` | Move down. Same camera rule as `x`. |
| 2 | `rotation` | deg | 0 | any whole number | playfield, camera, background, hud, key, note, typing, object | Turn clockwise about the target's center (for `playfield`, about its pivot: see `pivotX`; for `camera`, about the screen center). Multiples of 360000 are full turns. |
| 3 | `scale` | ratio | 1000 | -20000 to 20000 | playfield, background, hud, key, note, ring, typing, object | Uniform size multiplier. For `ring`: multiplies the radius of the closing rings. For `note`: multiplies the whole indicator about the key's center. |
| 4 | `scaleX` | ratio | 1000 | -20000 to 20000 | playfield, hud, object | Extra horizontal stretch, multiplied with `scale`. |
| 5 | `scaleY` | ratio | 1000 | -20000 to 20000 | playfield, hud, object | Extra vertical stretch, multiplied with `scale`. |
| 6 | `alpha` | ratio | 1000 | 0 to 1000 | playfield, hud, key, note, ring, typing, object | Opacity multiplier on top of the opacity the game gives the part (fades, hidden notes). `0` hides it. |
| 7 | `pivotX` | px | 0 | -10000000 to 10000000 | playfield | Horizontal position of the point the playfield turns and scales about, measured from the screen center. |
| 8 | `pivotY` | px | 0 | -10000000 to 10000000 | playfield | Vertical position of that point. |
| 9 | `zoom` | ratio | 1000 | 100 to 10000 | camera | Magnification about the screen center. `2000` shows half the scene at twice the size. |
| 10 | `dim` | ratio | 0 | 0 to 1000 | background | Extra darkness over the background image, added to the player's own dim. `1000` is black. |
| 11 | `thickness` | px | the skin's | 0 to 100000 | ring | Stroke width of the rings. |
| 12 | `color` | color | no override (white for objects) | any | ring, background, object | Ring color override; tint of the background image; tint of a sprite, text or shape. |
| 13 | `colorEnd` | color | no override | any | ring | Color override of a hold's release ring. |
| 14 | `fill` | color | no override | any | key, note | Key fill color; for `note`, the fill between a hold's rings. |
| 15 | `border` | color | no override | any | key | Key border color. |
| 16 | `label` | color | no override | any | key | Key label (the letter) color. |
| 17 | `glow` | color | no override | any | key | Color of the glow around the key. |
| 18 | `colorTyped` | color | no override | any | typing | Color of the characters the player has typed. |
| 19 | `colorPending` | color | no override | any | typing | Color of the characters still to type. |
| 20 | `colorCurrent` | color | no override | any | typing | Color of the character to type next. |

A color override replaces the red, green and blue of the part it names. Its alpha multiplies the part's own alpha, so an override with alpha `0xff` keeps the fades and transparency the skin gives the part. The tint on a sprite, text or shape (`color` on kind 8) instead multiplies the object's own color, so white (`0xffffffff`) changes nothing.

### Notes on specific targets

- **`playfield`** turns and scales about the pivot, which defaults to the screen center. Setting `alpha` to 0 hides the notes. A player who cannot read the chart turns off [Storyboard visuals](#storyboard-visuals).
- **`camera`** offsets, turns and magnifies the view. The camera's `x` is the point of the scene at the center of the screen, so a positive `x` shows what lies to the right.
- **`key`** channels combine with the key's press animation (a key shrinks a little while it is down). The press animation still happens on top of `scale`.
- **`note`** and **`ring`** change how notes of that key are drawn. They never change when a note can be hit or how it is judged.
- **`typing`** changes the text of a typing section, wherever the game draws it. Offsets and scales are relative to the text's default place and center. Static style (font, size, weight, alignment) is set in the [`typing` key](#storyboardcbor) of the file.
- **`object`** channels move, turn, scale, fade and tint the object. The object's size comes from its image, its text or its `width` and `height` (see [Objects](#objects)); `scale`, `scaleX` and `scaleY` multiply it.

### Reserved for later

These are named so that files written today stay valid. A writer does not emit them. A reader ignores them and logs a warning.

| Item | What it will be |
|---|---|
| Channel id 21, `blur` (px), on `background` | Gaussian blur of the background image. |
| Target kind 9, `shader`, and key 11 of `storyboard.cbor` | Shader programs declared as assets and attached by reference to a layer, the background or the playfield, with parameters exposed as channels. Shader source files (asset kind 2) are accepted in the package but not run. |
| Per-key `shape` | Change a key's shape (circle, star, heart, and so on). |
| Hit particles and judgment popups | Styling of the particles and judgment texts as targets of their own. |
| Object parenting (object key 15) | An object that moves with another object. |
| Channel ids 22 to 63 and target kinds 10 to 31 | Future channels and targets. |

## `storyboard.cbor`

`storyboard.cbor` is a CBOR map that follows the [shared CBOR rules](README.md#data-is-cbor): deterministic encoding, integer keys, unknown keys skipped. Key `0` is the version. One more rule makes the encoding unique: **a writer leaves out any key, and any trailing array item, whose value is its default.**

This is the layout of the file the creator writes. The same layout, without the `scripts` key, is what the engine builds from the scripts and, optionally, caches.

| Key | Name | Type | Default | Meaning |
|---|---|---|---|---|
| 0 | `version` | `[major, minor]` | none | The timeline data version. This page describes `[1, 0]`. |
| 1 | `apiVersion` | unsigned integer | 1 | The JavaScript API version the scripts were written for. See [Versioning](#versioning). |
| 2 | `name` | text | none | A display name for the storyboard. |
| 3 | `charts` | list of 32-byte strings | all charts | The chart identities (the [notes identity](notes-identity.md)) the storyboard applies to. When the played chart is not in the list, the storyboard is not used and its scripts do not run. |
| 4 | `seed` | unsigned integer | 0 | The seed of the random numbers scripts get. |
| 5 | `assets` | list of asset maps | empty | Files the storyboard uses. |
| 6 | `scripts` | list of text | empty | Script paths, run in this order. |
| 7 | `objects` | list of object maps | empty | The sprites, text and shapes. |
| 8 | `tracks` | list of track maps | empty | The changes. |
| 9 | `reactions` | list of reaction maps | empty | The declared reactions. |
| 10 | `typing` | list of typing style maps | empty | The static style of typing section text. |
| 11 | `shaders` | list | empty | Reserved. |
| 12 | `firstTimes` | list of integers (ticks) | none | For each entry of `charts`, in the same order, the time of the chart's first note when the times in this file were written. See [When the notes of a chart lie elsewhere](#when-the-notes-of-a-chart-lie-elsewhere). |

An asset, an object and a typing section are referred to by their **index** in their list (the first entry is 0).

### When the notes of a chart lie elsewhere

The [notes identity](notes-identity.md) does not hold when a chart starts in its song, so an edit that moves all notes by the same time keeps the identity. `firstTimes` keeps the written times of the storyboard on the notes. When the first note of the played chart starts at another time than `firstTimes` says, the reader adds the difference to every song time in this file: `start` and `end` of an object, the start of every keyframe, and `from` and `until` of a reaction. Durations stay. A sum beyond the [range of times](#limits) stays at the edge of the range. Without `firstTimes`, nothing moves.

The times move before the scripts run, and what a script adds is not moved: a script reads the notes, the tempo and the beats of the chart as they lie now, so its times have moved already. A time that is written as a number in a script does not move. A script takes such a time from `sb.chart` or `sb.beat` instead.

A list whose length differs from that of `charts` makes the storyboard invalid.

### Assets

An asset map names one file of the package.

| Key | Name | Type | Meaning |
|---|---|---|---|
| 0 | `kind` | unsigned integer | 0 image (PNG or JPEG), 1 font (TrueType or OpenType), 2 shader source (reserved). |
| 1 | `path` | text | The entry's path, following the [archive rules](README.md#every-file-is-a-zip-package). |

An asset entry whose file is missing from the package makes the storyboard invalid.

### Objects

An object map describes a sprite, a block of text or a shape. Everything that changes over time about it is a [track](#tracks), not a key here.

| Key | Name | Type | Default | Meaning |
|---|---|---|---|---|
| 0 | `kind` | unsigned integer | none | 0 sprite, 1 text, 2 shape. |
| 1 | `layer` | unsigned integer | 2 | 0 `background`, 1 `field`, 2 `foreground`, 3 `overlay`. |
| 2 | `z` | integer | 0 | Draw order inside the layer. |
| 3 | `anchor` | unsigned integer | 0 | The point of the canvas that `x` and `y` are measured from: 0 center, 1 top, 2 bottom, 3 left, 4 right, 5 top left, 6 top right, 7 bottom left, 8 bottom right. |
| 4 | `origin` | unsigned integer | 0 | The point of the object that sits on the anchor, and that it turns and scales about. Same values as `anchor`. |
| 5 | `start` | integer (ticks) | none | The object is not drawn before this time. |
| 6 | `end` | integer (ticks) | none | The object is not drawn after this time. |
| 7 | `asset` | unsigned integer | none | Sprite: the image. Text: the font (absent for the game's own font). |
| 8 | `text` | text | none | Text only: the string to draw. |
| 9 | `fontSize` | unsigned integer | 32 | Text only: font size in canvas pixels. Animate size with `scale`; the text is not re-drawn at other sizes. |
| 10 | `bold` | boolean | false | Text only. |
| 11 | `align` | unsigned integer | 0 | Text only: 0 left, 1 center, 2 right. |
| 12 | `width` | unsigned integer | none | Shape only: width in canvas pixels. |
| 13 | `height` | unsigned integer | none | Shape only: height in canvas pixels. |
| 14 | `shape` | unsigned integer | 9 | Shape only: 1 circle, 2 rounded_square, 3 heart, 4 star, 5 hexagon, 6 diamond, 7 triangle, 8 donut, 9 square. |

A sprite is drawn at its image's size in canvas pixels. A shape is drawn with the game's own shape drawing, filled with its `color`. A shape that covers the whole screen is how you make a flash or a fade. An object that a reader does not know (a `kind` above 2) is skipped, but keeps its index so later references stay correct. An object keeps updating its channels while it is outside its `start` and `end`, so an object can be faded in before it is shown.

### Tracks

A track map holds the changes of one channel of one target.

| Key | Name | Type | Default | Meaning |
|---|---|---|---|---|
| 0 | `target` | target reference | none | See [Targets and channels](#targets-and-channels). |
| 1 | `channel` | unsigned integer | none | A channel id from the [channel table](#channels). |
| 2 | `mode` | unsigned integer | 0 | 0 set, 1 add. |
| 3 | `keyframes` | list of keyframes | none | The changes, in order of start time. |

A keyframe is an array:

```text
[delta, duration, value]
[delta, duration, value, ease]
```

| Item | Type | Meaning |
|---|---|---|
| `delta` | integer (ticks) | The start time as a difference from the previous keyframe's start, as in the [shared time rule](README.md#time). The first keyframe's `delta` is its own start time and may be negative. Every later `delta` is 0 or more. |
| `duration` | unsigned integer (ticks) | How long the change lasts. 0 is an instant change. |
| `value` | integer, color or `null` | The value the change moves to (set mode), or the amount it adds (add mode), in the channel's stored form (thousandths of its unit). A numeric channel takes an integer, a color channel takes a color integer or, in set mode with a duration of 0, `null`. |
| `ease` | unsigned integer | An [ease](#eases) id. Absent means 0, `linear`. |

Writers order tracks by target kind, then target index, then channel id, then mode, and put all changes of one target, channel and mode in a single track. Readers accept any order and any number of tracks for the same channel, and merge them as described in [How a channel gets its value](#how-a-channel-gets-its-value).

### Reactions in the file

A reaction map declares a [reaction](#reactions).

| Key | Name | Type | Default | Meaning |
|---|---|---|---|---|
| 0 | `trigger` | unsigned integer | none | A trigger id from the [reaction table](#reactions). |
| 1 | `keys` | list of key numbers (0 to 40) | any key | Only events on these keys. |
| 2 | `types` | list of note types | any | Only events of these note types (0 tap, 1 hold, 2 catch, 3 typing note). |
| 3 | `judgments` | list of judgment ids | any | Only `hit` and `miss` events with one of these judgments (0 marvelous, 1 perfect, 2 great, 3 good, 4 bad, 5 miss), numbered as in the [replay format](ortr.md#results). |
| 4 | `effects` | list of effect maps | none | What happens. At least one. |
| 5 | `from` | integer (ticks) | none | Only events at or after this song time. |
| 6 | `until` | integer (ticks) | none | Only events before this song time. |

An effect map:

| Key | Name | Type | Default | Meaning |
|---|---|---|---|---|
| 0 | `target` | target reference | none | The target. A key index of `-1` means the key of the event. |
| 1 | `channel` | unsigned integer | none | The channel. |
| 2 | `amount` | integer or color | none | The amount added at full envelope, in the channel's stored form (thousandths of its unit), or, for a color channel, the color blended toward. |
| 3 | `attack` | unsigned integer (ticks) | 0 | Time to rise to full. |
| 4 | `hold` | unsigned integer (ticks) | 0 | Time held at full. |
| 5 | `release` | unsigned integer (ticks) | 0 | Time to fall back to nothing. |
| 6 | `ease` | unsigned integer | 0 | An ease id, used for the rise and the fall. |

### Typing styles

A typing style map sets how the text of typing sections looks. It is static: it does not change over time. To animate text, use tracks on target kind 7.

| Key | Name | Type | Default | Meaning |
|---|---|---|---|---|
| 0 | `section` | unsigned integer | all sections | The typing section number the style applies to. |
| 1 | `font` | unsigned integer | the game's font | An asset index (a font). |
| 2 | `size` | unsigned integer | the game's size | Font size in canvas pixels. |
| 3 | `bold` | boolean | the game's weight | Bold or regular. |
| 4 | `align` | unsigned integer | the game's alignment | 0 left, 1 center, 2 right. |

When two styles apply to the same section, the later one in the list wins for each key it sets. A typing section's text may hold characters outside the 41 keys, such as accented letters and punctuation. The font must supply them; the game falls back to its own font for any character the storyboard's font lacks.

### What makes a file invalid

A reader refuses the whole storyboard, and tells the creator why, when it finds any of these: a missing required key, a value of the wrong type, an index out of range, a negative duration or a negative `delta` after the first, a channel that the target does not accept, an add track on a color channel, a color change with a duration above 0 and a `null` value, a missing asset, or a count above the [limits](#limits). The reader never applies part of a storyboard. Reserved and unknown items, as listed above, are skipped and are not errors.

## Scripts

A script is a JavaScript file that builds timeline data. This is easier than writing thousands of keyframes by hand: a loop over the chart's notes, a function that makes the same effect on every downbeat, random but repeatable motion.

### How scripts run

1. When a chart that the storyboard applies to is loaded for play, the engine checks the [cache](#the-generated-timeline-cache). If a valid cached timeline exists, no script runs.
2. Otherwise the engine creates a **fresh sandbox**: a new Jint JavaScript engine, started with Jint's limits for untrusted code, and with only the `sb` object and the standard JavaScript built-ins. There is no `Date`, timer, `Promise`, `eval`, `Function` constructor or module loading. Scripts reach no object of the game, no file and no network. The sandbox is a language-level wall, not an operating-system one, so the game also bounds what scripts can produce.
3. The scripts in the storyboard's `scripts` list run once each, in list order, in the same global scope, from top to bottom. A later script sees the global variables of an earlier one.
4. The engine collects what the scripts declared through `sb`, merges it after the data written directly in `storyboard.cbor`, checks it against the [limits](#limits), and throws the sandbox away.

Scripts run once per chart load, never during play. A retry reuses the generated timeline. The data a script produces is the timeline; the script has no part in drawing.

### What a script can see

The only inputs are the chart and the storyboard itself: the chart's notes, timing points and typing sections, and the seed. A script cannot see the skin, the player's settings, the window size, the platform, the date or the player. This is why the same storyboard makes the same timeline for every player of a chart.

### Determinism rules

- **No clock.** `Date` does not exist.
- **Seeded random only.** `sb.random()` is the only random source, and `Math.random()` is the same function. It returns a number from 0 up to but not including 1. It is the xoshiro256** generator, seeded from the storyboard's `seed` through SplitMix64 (four outputs fill the state), and returns `(next64 >> 11) / 2^53`. The same seed always gives the same sequence.
- **No locale.** `Intl` and the locale-aware functions (`toLocaleString`, `localeCompare`) do not exist. Use `sort` with an explicit compare function.
- **No outside input.** Nothing else enters a script.

The same scripts, chart and seed produce the same timeline data on one build of the engine. Standard math functions such as `Math.sin` come from the platform, so on another platform a value can differ in its last digit and, after rounding to a thousandth, occasionally by one thousandth. A `cache/` entry shipped in the package removes that difference: every machine then reads the same timeline.

### JavaScript API v1

Everything is on one frozen global object, `sb`. Times are in ticks unless a name ends in `Beat` or `Beats`. Positions, sizes and offsets are in canvas pixels, rotations in degrees, and scales and alpha as plain ratios (1 is normal). Colors are integers from `sb.rgba`. Times and durations that are passed to `sb` or read from it lie within plus or minus 2^53 ticks, so that JavaScript numbers hold them exactly. A bad call (an unknown channel, a key outside 0 to 40, a value that is not a finite number, a time or duration outside that range, a duration below 0) stops the run with a `script.api` error.

**Time**

| Call | Returns |
|---|---|
| `sb.apiVersion` | The API version, `1`. |
| `sb.TICKS_PER_SECOND` | `10000000`. |
| `sb.ms(n)` | `n` milliseconds in ticks, rounded. |
| `sb.seconds(n)` | `n` seconds in ticks, rounded. |
| `sb.beat(b)` | The song time in ticks of beat position `b` (a number, may be fractional or negative). See [Beats and ticks](#beats-and-ticks). |
| `sb.beatAt(tick)` | The beat position of a song time. |
| `sb.beatLength(tick)` | Ticks in one beat at that song time, rounded. |
| `sb.downbeats()` | A list of the song times of every first beat of a measure, over the whole chart. |

**Chart (read-only)**

`sb.chart` and everything in it is deeply frozen.

| Member | Holds |
|---|---|
| `sb.chart.id` | The [notes identity](notes-identity.md), as a lowercase hex SHA-256 string. |
| `sb.chart.notes` | A list sorted by start time of `{ key, type, start, end }`. `key` is 0 to 40, `type` is `"tap"`, `"hold"`, `"catch"` or `"typing"`, `start` and `end` are ticks (equal for every type but a hold). Typing sections are in `sb.chart.typing`. |
| `sb.chart.timing` | A list of `{ time, bpm, beatsPerBar, beatUnit }` in time order: the timing points. `beatsPerBar` and `beatUnit` are the two numbers of the point's meter (4 and 4 when the point has none). |
| `sb.chart.typing` | A list sorted by start time of `{ text, start, end }`: the typing sections. The index of an entry is its typing section number. |
| `sb.chart.length` | The time in ticks of the end of the last note or typing section. |

**Declaring files and objects**

| Call | Returns |
|---|---|
| `sb.image(path)` | An image asset handle. The script does not read the file; it only names a package entry. A missing entry stops the run with `asset.missing`. |
| `sb.font(path)` | A font asset handle. |
| `sb.sprite({ image, layer, z, anchor, origin, start, end })` | A target handle for a new sprite. `layer` is `"background"`, `"field"`, `"foreground"` (default) or `"overlay"`. `anchor` and `origin` are `"center"`, `"top"`, `"bottom"`, `"left"`, `"right"`, `"topLeft"`, `"topRight"`, `"bottomLeft"` or `"bottomRight"`. |
| `sb.text({ text, font, fontSize, bold, align, layer, z, anchor, origin, start, end })` | A target handle for new text. `align` is `"left"`, `"center"` or `"right"`. |
| `sb.shape({ shape, width, height, layer, z, anchor, origin, start, end })` | A target handle for a new shape. `shape` is `"circle"`, `"rounded_square"`, `"heart"`, `"star"`, `"hexagon"`, `"diamond"`, `"triangle"`, `"donut"` or `"square"` (default). |
| `sb.rgba(r, g, b, a = 255)` | A color integer. `r`, `g`, `b` and `a` are whole numbers from 0 to 255. |

**Targets**

| Handle | Target |
|---|---|
| `sb.playfield`, `sb.camera`, `sb.background`, `sb.hud` | The single targets. |
| `sb.key(k)`, `sb.note(k)`, `sb.ring(k)` | Key number `k` (0 to 40). With no argument, all 41 keys. |
| `sb.typing(i)` | Typing section number `i`. With no argument, all sections. |
| the handle returned by `sb.sprite`, `sb.text` or `sb.shape` | That object. |

**Changes** (methods on every target handle; `channel` is a name from the [channel table](#channels))

| Call | Does |
|---|---|
| `h.set(channel, value, start = 0)` | An instant set change at `start`. |
| `h.ease(channel, to, when)` | A set change that moves to `to`. `when` is `{ start, duration, ease }` or `{ startBeat, beats, ease }`. `ease` is a name from the [ease table](#eases), default `"linear"`. |
| `h.add(channel, amount, when)` | An add change. Same `when`. Not allowed on color channels. |
| `h.pulse(channel, amount, when)` | An add change up by `amount`, then back down by `amount`. `when` is `{ start \| startBeat, attack \| attackBeats, release \| releaseBeats, ease }`. Attack defaults to 0. |
| `h.clear(channel, start = 0)` | Clears a color override at `start`. |
| `h.style({ font, size, bold, align })` | Typing handles only: the static typing style. |

When a duration is given in beats, it is measured from the start: it ends at `sb.beat(sb.beatAt(start) + beats)`. A `when` may give a start in ticks or in beats, not both. The values `to` and `amount` for `x`, `y`, pivots and `thickness` are pixels, for `rotation` degrees, and for `scale`, `scaleX`, `scaleY`, `alpha`, `zoom` and `dim` ratios.

**Reactions**

```js
sb.on(trigger, filter, effects)
```

- `trigger` is `"note"`, `"hit"`, `"miss"`, `"press"`, `"release"`, `"sectionStart"` or `"sectionEnd"`.
- `filter` is `{ keys, types, judgments, from, until }`, all optional. `types` are `"tap"`, `"hold"`, `"catch"` or `"typing"`. `judgments` are `"marvelous"`, `"perfect"`, `"great"`, `"good"`, `"bad"` or `"miss"`.
- `effects` is a list of `{ target, channel, amount, attack, hold, release, ease }`. `target` is a target handle, or `sb.event.key`, `sb.event.note` or `sb.event.ring`, which stand for the key, the notes of the key and the rings of the key of whichever event happened (a reference with the key index `-1` in the file).

For the same effect, you can also loop over `sb.chart.notes` and call `pulse` for each note. The result is the same on screen but the timeline holds one keyframe pair per note, where a reaction holds one entry in total. Use a reaction when the effect follows a rule and a loop when each note is treated differently.

**Other**

| Call | Does |
|---|---|
| `sb.random()` | The next seeded random number. |
| `sb.log(text)` | Adds a line to the creator's log. Not seen during play. |

### Errors and limits

A script runs under limits. The limits are the same on every machine for statements, memory and recursion, and a time limit protects the game from a runaway script.

| Limit | Default | Notes |
|---|---|---|
| Executed statements | 10,000,000 | The limit that decides in practice. It is counted, so it does not depend on the speed of the computer. |
| Run time | 3 seconds, wall clock | A safety net. A script that needs more than a fraction of it is too heavy for a slower computer. |
| Memory | 64 MiB | For everything the scripts allocate. |
| Call depth | 128 | Nested function calls. |
| Script size | 512 KiB per file, 2 MiB in total | |
| Log | 200 lines of at most 500 characters | Extra lines are dropped. |

A storyboard cannot raise these values. The game may lower them.

When a script fails, the **whole storyboard is dropped** and the map plays without it. The data written directly in `storyboard.cbor` is dropped too, because the engine never applies part of a storyboard. The error is written to the game's log, and shown to the creator when the storyboard is opened as an unpacked folder (the files of an `.ortb` package, not yet zipped). A player of a finished package sees the map play normally. The error names the script, the line and the column when there is one:

| Error | Plain meaning |
|---|---|
| `script.syntax` | A script file does not parse as JavaScript. |
| `script.exception` | A script threw an error. |
| `script.api` | A call to `sb` was wrong: an unknown channel, a channel the target does not accept, a key outside 0 to 40, a number that is not finite, a negative duration, or an add on a color channel. |
| `asset.missing` | A named image or font is not in the package. |
| `limit.statements`, `limit.time`, `limit.memory`, `limit.recursion`, `limit.size` | A sandbox limit in the table above was reached. |
| `limit.timeline` | The scripts produced more than the [timeline limits](#limits) allow. |

### The generated-timeline cache

The timeline that scripts generate may be stored inside the package, so a map loads without running its scripts. The entry is `cache/<key>.cbor`, where `<key>` is 64 lowercase hex digits. Its content is a timeline in the layout of `storyboard.cbor` without the `scripts` key.

The key is the SHA-256 hash of the following items, each one preceded by its length in bytes as an 8-byte big-endian unsigned integer:

1. The storyboard's `apiVersion`, as a 4-byte big-endian unsigned integer.
2. The timeline's data version as one 4-byte item: the major number then the minor number, each a 2-byte big-endian unsigned integer.
3. The 32-byte chart identity ([notes identity](notes-identity.md)).
4. What the timeline is made from besides the identity, as the bytes below.
5. The bytes of `storyboard.cbor`.
6. The bytes of each script file, in the order of the `scripts` list.

Charts with one identity can have other times, another tempo or another order of the notes in a chord, and mods change the notes of a play. Item 4 therefore holds all that a script can read of the chart. Integers are big-endian and signed, times are ticks:

- the time of the first note of the chart (8 bytes) and `sb.chart.length` (8 bytes);
- the number of notes (4 bytes), then for each note in the order of `sb.chart.notes` its key and its type (1 byte each, numbered as in the [map format](ortm.md)), its start and its end (8 bytes each);
- the number of timing points (4 bytes), then for each its time (8 bytes), its tempo (IEEE 754 double, 8 bytes), `beatsPerBar` and `beatUnit` (4 bytes each);
- the number of typing sections (4 bytes), then for each its start and end (8 bytes each), and the length in bytes (4 bytes) and the bytes of its text in UTF-8.

Both versions are the ones the file states (`apiVersion` and key `0` of `storyboard.cbor`), not the ones the reader supports.

Rules:

- The cache is per chart, because the scripts read the chart. Entries for several charts can sit side by side. The times of an entry are already those of its chart, so it has no `firstTimes`.
- A reader uses a cache entry only when its name equals the key it computes. A different script, seed, chart or version gives a different key, so a stale entry is never used.
- A cache entry is checked exactly like any other timeline, against the same invalid-file rules and limits. A cache entry that fails the check is ignored, and the scripts run instead.
- A reader may always ignore the cache. The scripts and `storyboard.cbor` are the source; the cache is only a copy.
- A tool that changes a script should remove the stale entries.
- The cache may ship inside the package. The engine may also keep its own cache outside the package, with the same key.

## Beats and ticks

Chart creators think in beats and the engine in ticks. The helpers `sb.beat`, `sb.beatAt`, `sb.beatLength` and `sb.downbeats` convert between them using the chart's timing points. The conversion is part of the format, so every engine gets the same ticks.

A **beat position** is the number of beats since the first timing point, counting each stretch of the chart at its own tempo. Beat position 0 is the time of the first timing point.

- Point `i` has time `T[i]`, tempo `B[i]` and beat unit `U[i]` (the second meter number, 4 when absent). One beat lasts `L[i] = 2,400,000,000 / (B[i] x U[i])` ticks, as in the [map format](ortm.md#timing-points). `P[0] = 0`, `P[i+1] = P[i] + (T[i+1] - T[i]) / L[i]`.
- Beat position `b` to ticks: take the last `i` with `P[i] <= b` and compute `T[i] + round((b - P[i]) x L[i])`, a tie going away from zero.
- Before the first timing point, the first tempo continues backward, so beat positions are negative there. For a `b` below `P[0]`, use `i = 0`.
- Ticks `t` to a beat position: take the last `i` with `T[i] <= t` (`i = 0` when `t` is before `T[0]`) and compute `P[i] + (t - T[i]) / L[i]`. The result is a fractional number.
- `sb.beatLength(t)` is `L[i]` for that same `i`, rounded to the nearest whole tick, a tie going away from zero.
- `sb.downbeats()` lists, for each timing point `i`, the times of the beat positions `P[i] + k x beatsPerBar` for `k = 0, 1, 2, ...`, taking the positions below `P[i+1]` (for the last point, the positions whose time is at or before `sb.chart.length`). Each is converted to ticks as above. `beatsPerBar` is the first meter number of point `i`.
- The arithmetic is IEEE 754 double, evaluated in the order written.

When any timing point has tempo 0, these helpers stop with `script.api`. If a chart has no timing point, they stop with `script.api` too; the script can check `sb.chart.timing.length` first.

## Limits

These limits bound the work the engine does per frame and the memory it holds. They apply to a storyboard read directly, to the output of scripts and to a cache entry. They are fixed numbers of the format. A storyboard within the stated defaults works on every engine that keeps the defaults; an engine may lower them but never raise them.

| What | Limit |
|---|---|
| Assets | 256 (at most 32 fonts) |
| Image size | 4096 by 4096 pixels per image |
| Objects (sprites, text, shapes) | 512 |
| Text length of one text object | 1024 characters |
| Tracks | 20,000 |
| Keyframes in one track | 20,000 |
| Keyframes in total | 200,000 |
| Reactions | 256 |
| Effects in one reaction | 16 |
| Typing styles | 1024 |
| Shaders | Reserved. When shaders are supported, at most 8. |
| Times | Within plus or minus (2^61 - 1) ticks, as in the [overview](README.md#time). Times and durations that scripts pass in or read out lie within plus or minus 2^53 ticks. |

A storyboard that goes over a limit is invalid: the engine does not use part of it. The data is dropped as a whole, the map plays without the storyboard, and the creator is told which limit was passed (`limit.timeline` for script output). Cutting off the extra items would make the storyboard look different from what its author saw, so the engine never does it.

## A worked example

This script tilts the playfield on the first downbeat, pulses key 12 on every note of that key, and styles the first typing section.

`scripts/main.js`:

```js
const first = sb.chart.timing[0];

// Tilt 4 degrees over the first beat, then level again from beat 4.
sb.playfield.ease("rotation", 4, { startBeat: 0, beats: 1, ease: "cubicOut" });
sb.playfield.ease("rotation", 0, { startBeat: 4, beats: 1, ease: "cubicInOut" });

// Key 12 grows by 15% on each of its notes and settles back in 150 ms.
sb.on("note", { keys: [12] }, [
  { target: sb.key(12), channel: "scale", amount: 0.15, release: sb.ms(150), ease: "cubicOut" },
]);

// Style the first typing section and fade it in over 300 ms.
const section = sb.chart.typing[0];
if (section) {
  const text = sb.typing(0);
  text.style({ font: sb.font("fonts/Display.ttf"), size: 56, bold: true, align: "center" });
  text.set("colorTyped", sb.rgba(127, 219, 202));
  text.set("alpha", 0);
  text.ease("alpha", 1, { start: section.start, duration: sb.ms(300) });
}
```

`storyboard.cbor`, as the creator writes it, in CBOR diagnostic notation ([RFC 8949, section 8](https://www.rfc-editor.org/rfc/rfc8949.html#section-8)):

```text
{
  0: [1, 0],
  6: ["scripts/main.js"]
}
```

Take a chart whose first timing point is at 5,000,000 ticks (0.5 s) with 120 beats per minute, so one beat is 5,000,000 ticks, and whose first typing section starts at 60,000,000 ticks (6 s). The timeline that the script produces is, abbreviated:

```text
{
  0: [1, 0],
  5: [{0: 1, 1: "fonts/Display.ttf"}],
  8: [
    {0: [0], 1: 2, 3: [[5000000, 5000000, 4000, 2], [20000000, 5000000, 0, 3]]},
    {0: [7, 0], 1: 6, 3: [[0, 0, 0], [60000000, 3000000, 1000]]},
    {0: [7, 0], 1: 18, 3: [[0, 0, 2145110783]]}
  ],
  9: [
    {0: 0, 1: [12], 4: [{0: [4, 12], 1: 3, 2: 150, 5: 1500000, 6: 2}]}
  ],
  10: [{0: 0, 1: 0, 2: 56, 3: true, 4: 1}]
}
```

How to read it:

- Key `5`: one asset, kind 1 (a font).
- Key `8`, first track: target `[0]` (the playfield), channel 2 (`rotation`), set mode. The first keyframe starts at 5,000,000 ticks (beat 0), lasts one beat, goes to 4000 (4 degrees) with ease 2 (`cubicOut`). The second keyframe's `delta` is 20,000,000, so it starts at 25,000,000 ticks (beat 4), lasts one beat, and goes back to 0 with ease 3 (`cubicInOut`).
- Key `8`, second track: target `[7, 0]` (typing section 0), channel 6 (`alpha`). It sets 0 at time 0, then at 60,000,000 ticks fades to 1000 (fully opaque) over 3,000,000 ticks (300 ms). The ease is left out, so it is `linear`.
- Key `8`, third track: channel 18 (`colorTyped`) is set to `2145110783` (that is `0x7fdbcaff`: red 127, green 219, blue 202, alpha 255) at time 0.
- Key `9`: one reaction on trigger 0 (`note`), only for key 12 (`1: [12]`). Its single effect targets `[4, 12]` (key 12), channel 3 (`scale`), adds 150 (0.15) with no attack and no hold, then falls back over 1,500,000 ticks (150 ms) with ease 2.
- Key `10`: the typing style for section 0: font asset 0, size 56, bold, alignment 1 (center).

Key `6` is gone from the generated timeline: it holds only data, not scripts. This is what a `cache/<key>.cbor` entry holds.

## Versioning

There are two version numbers, and they change independently.

**Timeline data version.** Key `0` of `storyboard.cbor` is `[major, minor]`, as in the [shared versioning rules](README.md#versions). This page describes `[1, 0]`.

- A minor version adds optional keys, channels, targets, eases, triggers or object kinds. A reader of an older minor version skips what it does not know: it ignores unknown keys, skips a track with an unknown channel or target, treats an unknown ease as `linear`, and skips an unknown object while keeping its index.
- A major version may change or remove keys, or change how values combine. A reader refuses a storyboard with a newer major version than it supports and says which version it found.

**JavaScript API version.** `apiVersion` (key `1`) is the version of the `sb` API the scripts were written for. It is a whole number, and this page describes version `1`.

- Within one API version, new calls and new options may be added and no existing call changes meaning. A storyboard that works on an engine keeps working on later engines of the same API version.
- A change or removal of a call is a new API version.
- An engine supports its newest API version and may keep older ones. It runs a script with an `apiVersion` it supports. It refuses a script written for a newer version, with an error that names both numbers. A script can read `sb.apiVersion` to see which one it runs under.
- The API version and the data version are both part of the [cache key](#the-generated-timeline-cache), so changing either makes old cache entries unusable.

An API version produces data of one data major version. API version 1 produces data version `[1, 0]` or any later `[1, n]`.
