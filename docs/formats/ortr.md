# Replay format (`.ortr`)

An `.ortr` file is a replay: every key press and release of one play, with the facts needed to judge that play again. A program that has the file and the chart can reproduce the play's judgments, score and accuracy exactly.

This page lists the replay's contents. The rules every OpenRT format shares (zip packages, CBOR encoding, versions, ticks, key numbers, chart identity) are in the [format overview](README.md) and are not repeated here, except where this format adds to them.

## Words used on this page

- **Press** and **release**: a key going down and a key coming up.
- **Event**: one press or one release.
- **Judged time**: the time an event counts as for judging, after the player's offsets are applied.
- **Offset**: a number of milliseconds the player sets to make up for audio or display delay.
- **Window**: how far from a note's time, in either direction, a press still earns a given judgment.
- **Judging rules**: the code that turns events into judgments, a score and an accuracy. The replay records which rules it was made with, as a ruleset number and a rules version.
- **Recorder**: the program that writes a replay while a chart is played.

## Package

An `.ortr` file is a zip package with these entries:

| Entry | Required | Content |
|---|---|---|
| `replay.cbor` | Yes | The replay, in CBOR. Described below. |
| `replay.sha256` | Yes | The SHA-256 hash of `replay.cbor`. See [Integrity](#integrity). |

A reader ignores other entries, and a program that re-saves a replay keeps them. The package rules of the [overview](README.md#every-file-is-a-zip-package) apply.

## `replay.cbor`

The file holds one CBOR map. The encoding rules of the [overview](README.md#data-is-cbor) apply: deterministic encoding, integer keys, and no floating-point numbers outside `import.metadata`. Key `0` is the version: `[1, 0]` for Typing replays (`ruleset` `0` or `1`, byte-identical to v1.0) and `[2, 0]` for VSRG replays (`ruleset` `2` or `3`). [Rhythm Judge](#rhythm-judge) replays are `[1, 1]` for Typing (`ruleset` `4`) and `[2, 1]` for VSRG (`ruleset` `5`). Readers accept major versions `1` and `2` and refuse any major version above `2`.

### Top-level keys

| Key | Name | CBOR type | Required | Meaning |
|---|---|---|---|---|
| 0 | `version` | array of 2 unsigned integers | Yes | Format version `[major, minor]`. |
| 1 | `origin` | unsigned integer | Yes | `0`: recorded by OpenRT. `1`: converted from a Rhythm Typer replay. See [Importing from Rhythm Typer](#importing-from-rhythm-typer). |
| 2 | `chartHash` | byte string, 32 bytes | Yes when `origin` is `0` | Identity of the chart that was played: the [notes identity](notes-identity.md). |
| 3 | `mapId` | text | No | The map's online id (`map.cbor` key 11), if the map has one. A hint for finding the chart. It never replaces `chartHash`. |
| 4 | `chartId` | text | No | The chart's online id (chart key 2), if the chart has one. A hint, like `mapId`. |
| 5 | `chartName` | text | No | The chart's name (its difficulty name), for display. |
| 6 | `player` | text | No | The player's name. |
| 7 | `playedAt` | CBOR tag 1 (epoch date/time) holding an unsigned integer | No | When the play started: whole seconds since 1970-01-01T00:00:00 UTC. Floating-point values are not allowed. |
| 8 | `gameVersion` | text | Yes | The version of OpenRT that recorded the replay (or, for `origin` `1`, that converted it). |
| 9 | `ruleset` | unsigned integer | Yes | The set of judging rules. `0`: OpenRT Typing rules. `1`: Rhythm Typer rules. `2`: VSRG continuous rules (v2.0+). `3`: VSRG timed-OD rules (v2.0+). `4`: Rhythm Judge, Typing (v1.1+). `5`: Rhythm Judge, VSRG (v2.1+). Other values are reserved. |
| 10 | `rulesVersion` | unsigned integer | Yes | The revision of the rules inside the ruleset, starting at `1`. It changes whenever a change to the rules could change a judgment, a score or an accuracy. |
| 11 | `mods` | array of text | Yes | The ids of the mods that were on, such as `"double-time"`. Empty when none were. For display only, except the [chart mods](#re-judging-a-vsrg-replay) of a VSRG replay, which change its notes: the effect of every other mod on judging is carried by keys 12 to 16. |
| 12 | `ratePermille` | unsigned integer | Yes | Playback rate in thousandths: `1000` is normal speed, `1500` is 1.5 times, `750` is 0.75 times. Greater than 0. |
| 13 | `audioOffset` | integer | Yes | The audio offset that was applied, in milliseconds. |
| 14 | `visualOffset` | integer | Yes | The visual offset that was applied, in milliseconds. It changes drawing only and plays no part in judging. |
| 15 | `releaseOffset` | integer | Yes | The release offset that was applied, in milliseconds. It is added to the audio offset for releases. |
| 16 | `windows` | array of 6 unsigned integers | Yes when `ruleset` is `0`, `4` or `5` | The hit windows the play was judged with, in ticks, in this order: Marvelous, Perfect, Great, Good, Bad, Miss. Each is a half-width: a press whose error is at most that many ticks, early or late, is inside the window. The values never decrease from one entry to the next. Version 1.0 defines no `windows` for ruleset `1`; the window layout of ruleset `1` is defined in a later minor version. |
| 17 | `events` | map | Yes | Every press and release. See [Events](#events). |
| 18 | `results` | map | No | The results the recorder computed, stored for convenience. See [Results](#results). |
| 19 | `import` | map | Only when `origin` is `1` | What the conversion kept from the Rhythm Typer replay. See [Importing from Rhythm Typer](#importing-from-rhythm-typer). |
| 20 | `typing` | map | No | Typing inputs recorded during the play (characters, backspaces and free-typing toggles). Omitted when empty. See [Typing](#typing). |
| 21 | `pauses` | map | No | Pauses during the play and which events happened while paused. Omitted when empty. See [Pauses](#pauses). |
| 22 | `storyboardVisuals` | boolean | No | Whether the player's Storyboard visuals setting was on during the play (see the [storyboard format](ortb.md#storyboard-visuals)). Left out when the chart has no storyboard. It plays no part in judging. |
| 23 | `keyCount` | unsigned integer | When `ruleset` is `2`, `3` or `5` (v2.0+) | Number of VSRG vertical lanes (`1` to `18`). Omitted for Typing rulesets (`0`, `1` or `4`). |
| 24 | `scratchMask` | unsigned integer | No (v2.0+) | Bitmask of scratch lanes (bit `i` marks lane `i` as a scratch lane; bits outside `0..keyCount-1` are forbidden). Omitted when `0` or for Typing rulesets. |
| 25 | `releaseWindows` | array of 6 unsigned integers | When `ruleset` is `4` or `5` (v1.1+) | The windows the release of a hold was judged with, laid out like `windows`. Not written for other rulesets. |
| 26 | `level` | unsigned integer | When `ruleset` is `4` or `5` (v1.1+) | The [Rhythm Judge](#rhythm-judge) level, `1` to `13`. Not written for other rulesets. |
| 27 | `halves` | unsigned integer | No (v2.0+) | `2` when the lanes the play was played in form two halves and `scratchMask` does not show it, such as 4K Double or 6K Double. Without this key, lanes without a scratch are one block, also 12, 14, 16 and 18 of them: the assumption a reader makes for a [map](ortm.md#lane-layout) does not apply to a replay. `1` means the same as leaving the key out. Not written for Typing rulesets. |
| 28 | `firstTime` | integer | No | When the first note or typing section of the chart started, in ticks of song time, when it was played: the time that the [notes identity](notes-identity.md) leaves out. A writer that knows the chart writes it for every ruleset. See [When the notes lie elsewhere](#when-the-notes-lie-elsewhere). |

Notes on the header:

- **Offsets are the offsets that were applied.** While the autoplay mod is on, no offsets apply, so an autoplay replay stores `0` for keys 13, 14 and 15.
- **Offsets and rate are stored as integers.** Offsets are whole milliseconds, and the rate is a whole number of thousandths, so judging needs no floating-point arithmetic.
- **The windows are stored, not recomputed.** A recorder derives them from a judge level (for ruleset `0` a judge level J4 to J9, which only older builds record, for ruleset `2` the level chosen in the ruleset menu), from an overall difficulty (for ruleset `0` the official windows' OD, for ruleset `3` the OD chosen in the ruleset menu, else the chart's) or from a [Rhythm Judge](#rhythm-judge) level (rulesets `4` and `5`), and from the playback rate, and writes the result in ticks, rounded down to a whole tick. Errors are whole ticks, so rounding down judges every press as the exact window does. A reader that re-judges uses the stored values and needs no judge table or difficulty formula. A reader that can derive the windows itself may check them against the stored values; a difference means the replay was made with other rules.
- **The overall difficulty of an osu!mania play.** A replay of ruleset `3` states its OD only when the player chose one, as `od-override=<OD>` in `mods`. Else it was the chart's, which can have another one by now, and `windows` tell which it was. At normal speed, the windows of an OD from `0` to `10` are 16, `64 − 3 × OD`, `97 − 3 × OD`, `127 − 3 × OD`, `151 − 3 × OD` and `188 − 3 × OD` ms, each multiplied by the speed and rounded down to a tick. So the OD is `(188 − windows[5] / (ratePermille × 10)) / 3`, rounded to three decimals, provided that it lies in that range and gives all six stored windows; otherwise, and when the chart's present OD gives them, the chart's present OD counts. The release windows, which this ruleset does not store, are 1.5 times the windows of that OD, multiplied before rounding down.
- **The scoring version is `ruleset` plus `rulesVersion`.** A reader that does not know a ruleset, or a rules version it cannot reproduce, shows the stored results but does not re-judge.
- **Mods reach judging only through keys 12 to 16,** except the chart mods of a VSRG replay, which change its notes. A mod that would change judging in some other way gets a new rules version.
- **Storyboard visuals.** A storyboard can hide or move notes. Key 22 tells anyone who watches or ranks the replay whether the player saw the storyboard or the plain look. It is recorded as a fact and has no effect on re-judging.

### Events

Key 17 is a map with three lists of the same length, one entry per event, in the order the events were processed:

| Key | Name | CBOR type | Meaning |
|---|---|---|---|
| 0 | `times` | array of integers | When each event happened, in ticks on the chart's clock, stored as differences. The first value is the first event's time. Each later value is the time since the event before it, and is never negative. |
| 1 | `keys` | array of unsigned integers | The key of each event: `0` to `40` for Typing replays (`ruleset` `0`, `1` or `4`, numbered as in the [overview](README.md#keys)), or `0` to `keyCount - 1` for VSRG replays (`ruleset` `2`, `3` or `5`). |
| 2 | `kinds` | array of unsigned integers | `0` for a press, `1` for a release. |

The three lists are columns: event `i` is `times[i]`, `keys[i]` and `kinds[i]`. Columns keep the lists small, because the time differences are small numbers and the kinds repeat, and they let a reader decode one column without the others.

Rules for events:

- **Times are raw chart-clock times.** The chart's clock starts at the start of the song's audio, so a time can be negative during the lead-in. Offsets are not subtracted; they are in the header, and a reader applies them when judging. For a replay played at another speed, the chart clock still counts chart time, not real time.
- **One rounding, at recording.** A recorder works out an event's time in milliseconds as a fraction, and converts it to ticks once, to the nearest tick with halves away from zero. Nothing after that rounds.
- **Order.** Events are stored in non-decreasing time. Events at the same tick keep the order in which the recorder processed them, and a reader applies them in the stored order. There is no other tie rule, such as a key-number order.
- **Stored times never go back.** An input that reaches the recorder stamped earlier than an input already judged (stored or not), or than the start of the last pause, is stored at the later of those times. A typing input that is not later than the last key event is stored one tick after it, because on equal ticks typing is judged first. OpenRT judges every play it records at the stored times, under every ruleset. What time alone decides it judges 50 real milliseconds behind the clock, so an input that arrives up to that late is still judged first and the file judges as the play did.
- **Only real changes are recorded.** A writer stores a press only when the key goes down and a release only when it comes up. Key repeat from the operating system is not stored. A reader ignores a press of a key that is already down and a release of a key that is already up.
- **At the start** every key counts as up.
- **At the end** the last event ends the play. A key still down after the last event stays down; no release is added. Every note still waiting after the last event is judged as a miss (see [Re-judging](#re-judging)).
- **Focus loss.** When the game window loses focus, a recorder stores a release for every key that is down. Those releases are ordinary release events at that time.
- **Pauses.** See [Pauses](#pauses). Events whose indices lie inside a pause's `[startEvents, endEvents)` range happened while paused.
- **Typing.** Events cover the 41 chart keys (`0` to `40`). Characters typed, backspaces and free-typing toggles are recorded separately in [Typing](#typing).

### Typing

Key `20` is omitted when no typing inputs were recorded. When present, it is a map with three non-empty columns of the same length:

| Key | Name | CBOR type | Meaning |
|---|---|---|---|
| 0 | `times` | array of integers | Raw chart-clock times when each typing input happened, in ticks, stored as differences (first value is the time itself; each later value is `>= 0`). |
| 1 | `kinds` | array of unsigned integers | `0` for a typed character (`char`), `1` for Backspace/Delete (`backspace`), `2` for a free-typing toggle (`freeToggle`). |
| 2 | `chars` | array of unsigned integers | Unicode scalar value (`0` to `0x10FFFF`, excluding surrogates `0xD800` to `0xDFFF`) when `kind` is `0`; `0` when `kind` is `1` or `2`. |

Writers record only successful `freeToggle` inputs (when opening or closing the free-typing box succeeded) and `char` / `backspace` inputs that arrived while a typing section was active or the free-typing box was open. Key `20` is omitted when empty.

A replay shows the free typing box on purpose: what a player types there is a message to whoever watches, as in Rhythm Typer, so these inputs are part of the replay and of every `.ortr` copy of it.

### Pauses

Key `21` is omitted when the play had no pauses. When present, it is a map with four non-empty columns of the same length:

| Key | Name | CBOR type | Meaning |
|---|---|---|---|
| 0 | `times` | array of integers | Raw chart-clock times when each pause started, in ticks, stored as differences (first value is the pause tick itself; each later value is `>= 0`). |
| 1 | `durationsMs` | array of unsigned integers | How long each pause lasted, in whole wall-clock milliseconds. |
| 2 | `startEvents` | array of unsigned integers | Inclusive start index into `events` of the events recorded during this pause. |
| 3 | `endEvents` | array of unsigned integers | Exclusive end index into `events` of the events recorded during this pause. |

Each pause `i` covers the half-open slice `[startEvents[i], endEvents[i])` of `events`, with `0 <= startEvents[i] <= endEvents[i] <= events.length` and `endEvents[i] <= startEvents[i + 1]` (`startEvents[i] == endEvents[i]` when no event was recorded during pause `i`). Releases recorded during a pause are stored no earlier than the pause's time and the event before them, so `events.times` stays non-decreasing; key `21` is omitted when empty.

### Results

Key 18 holds what the recorder computed during the play. A reader never relies on it (see below). Its keys:

| Key | Name | CBOR type | Meaning |
|---|---|---|---|
| 0 | `counts` | array of 6 unsigned integers | Judgments in this order: Marvelous, Perfect, Great, Good, Bad, Miss. |
| 1 | `score` | unsigned integer | The score. |
| 2 | `accuracy` | unsigned integer | The accuracy in hundred-thousandths of a percent: `10000000` is 100%. Step 6 of [Re-judging](#re-judging) gives the continuous millisecond formula. |
| 3 | `maxCombo` | unsigned integer | The longest run of judgments that were not misses. |
| 4 | `mineHits` | unsigned integer | Ruleset `5` only (v2.1+): the number of mines hit, which a grade needs and no other key holds. Left out when none were hit. Under any other ruleset, key `4` is an unknown key. |

**A reader re-judges and compares.** The results are a convenience for lists and previews. A reader that needs the real numbers re-judges the replay from its events and header. If its counts, score, accuracy or maximum combo differ from the stored results, the replay was made with different judging rules, or the recorder judged a window edge differently (see [Re-judging](#re-judging)). The reader then reports the difference, uses its own numbers, and does not treat the file as damaged. The hash catches damage; this comparison catches a rules change.

## Integrity

`replay.sha256` holds the SHA-256 hash of `replay.cbor`, written as 64 lowercase hexadecimal characters. A writer writes no line feed; a reader accepts one.

- **What it covers.** Exactly the bytes of the `replay.cbor` entry after decompression. It does not cover other entries or the zip structure.
- **On mismatch** a reader refuses to load the replay for play or scoring and says that the file is damaged. A diagnostic tool may open it, clearly marked as damaged.
- **A missing or malformed hash entry** is treated the same way as a mismatch.
- **A program that changes `replay.cbor`** writes a new hash.

The hash detects damage, such as a truncated download or a flipped bit. It does not detect cheating. Anyone can edit a replay and write the matching hash.

## Re-judging

Re-judging turns the header, events, typing inputs and pauses of a replay with `ruleset` `0` into the judgments of the play, given the chart. Rules version 1 of ruleset `0` is this procedure. Version 1.0 of the format defines no re-judging for ruleset `1`.

This section is the whole procedure. OpenRT's live gameplay and replay re-judging share the exact same state machine in [`TickJudge.cs`](../../OpenRT/Gameplay/Scoring/TickJudge.cs), [`TimingAccuracy.cs`](../../OpenRT/Gameplay/Scoring/TimingAccuracy.cs), [`ScoreProcessor.cs`](../../OpenRT/Gameplay/Scoring/ScoreProcessor.cs), [`PlayfieldDrawable.cs`](../../OpenRT/Gameplay/Drawables/PlayfieldDrawable.cs), [`TypingPlay.cs`](../../OpenRT/Gameplay/Typing/TypingPlay.cs), [`TypingText.cs`](../../OpenRT/Gameplay/Typing/TypingText.cs) and [`InputTiming.cs`](../../OpenRT/Timing/InputTiming.cs).

**Steps 1 through 5, combo and score use exact integer arithmetic on ticks; Step 6 accuracy uses IEEE-754 binary64 floating-point arithmetic.**

1. **Offsets and quiet window in ticks.** Three values, each a whole number of ticks:
   - `pressOffset = audioOffset × ratePermille × 10`
   - `releaseOffsetTotal = (audioOffset + releaseOffset) × ratePermille × 10`
   - `freeTypingQuietTicks = 500 × ratePermille × 10`

   One millisecond is 10,000 ticks and the rate is in thousandths, so `ms × 10,000 × ratePermille / 1000` is `ms × ratePermille × 10`. The result is always whole. Offsets and the 500 ms free-typing quiet window scale with the rate because the player and the game measure them in real milliseconds while the chart clock counts chart time.
2. **Judged times.** A press, typing input (`char`, `backspace` or `freeToggle`) or pause at raw tick `t` is judged at `t − pressOffset`. A release at raw tick `t` is judged at `t − releaseOffsetTotal`.
3. **Notes, typing sections and initial state.**
   - **Notes.** The chart's notes are taken in the [judging order](#the-judging-order). Tap, catch and typing notes (kinds 0, 2, 3) are judged as taps. A hold is judged by its press, and by its release as below. Rules version 1 ignores the hold flags.
   - **Typing sections.** Take the chart's typing sections in chart order (keeping chart order on equal starts), strip every character outside printable ASCII (`U+0020` to `U+007E`) from each text, and drop any section whose prepared text is empty. For each remaining section `i`, set `deadline = min(section[i].end, section[i + 1].start)` if a next remaining section exists, else `section[i].end`; keep the section only if `deadline > section[i].start` (a zero-length section still shortens the one before it). Each kept section starts unjudged with `correct = 0` and `hasWrong = false`.
   - **Initial state.** Every key starts up, `freeTypingOpen = false`, and `suspendedHolds` starts empty.
4. **Merge and process inputs in raw-tick order.** Tag each event `k` in `events` that lies in `[startEvents[p], endEvents[p])` of a pause `p` in `pauses` with `pausedAt = pauses.times[p] − pressOffset`. Merge `typing` (key 20, if present) and `events` (key 17) in non-decreasing raw tick `T` order; on an equal raw tick `T`, process `typing` entries before `events`, keeping stored order within each list. For each merged item at raw tick `T`, let `s = T − pressOffset`:
   1. **Expire chronologically up to `s`.** If `freeTypingOpen` is `true` and any unjudged kept typing section has `section.start <= s`, set `freeTypingOpen = false`. Then repeatedly apply the earliest eligible expiration among:
      - unjudged kept typing sections with `section.deadline <= s`, at expiry tick `section.deadline`;
      - unhit and unmissed notes with `note.start + Miss < s`, at expiry tick `note.start + Miss` (in the judging order);
      - pairs `(note, pausedAt)` in `suspendedHolds` with `pausedAt + Miss < s`, at expiry tick `pausedAt + Miss`.
      Break equal expiry-tick ties in the order **typing section -> note -> suspended hold** (and the judging order among notes). Only note and suspended-hold deadlines strictly before `s` expire here; a press on the exact deadline still hits or resumes.
      - An expiring typing section is judged at `judgedAt = section.deadline` from `correct` and `length = section.text.Length`: `Good` if `4 × correct >= 3 × length`, else `Bad` if `2 × correct >= length`, else `Miss`.
      - An expiring note is marked missed and judged a `Miss`.
      - An expiring suspended hold `(note, pausedAt)` is removed from `suspendedHolds`; if `pausedAt < note.end − Miss`, it is judged a `Miss`, otherwise it judges nothing.
   2. **Typing entry (`typing`).**
      - `freeToggle` (`kind = 2`): if `freeTypingOpen` is `true`, set `freeTypingOpen = false`. Otherwise, if every kept typing section with `section.start <= s` is already judged and satisfies `s >= section.judgedAt + freeTypingQuietTicks`, set `freeTypingOpen = true`.
      - `char` (`kind = 0`, Unicode scalar `c`): find the active kept typing section (`!section.isJudged && section.start <= s && s < section.deadline`). If one exists, `c` is not a control character (`U+0000` to `U+001F` or `U+007F` to `U+009F`), and `section.hasWrong` is `false`: if `c` equals `section.text[section.correct]`, increment `section.correct`, and if `section.correct == section.text.Length`, judge the section `Marvelous` at `judgedAt = s`; otherwise if `section.correct > 0`, set `section.hasWrong = true`. (Outside an active section, `char` affects only the free-typing box and does not change judging.)
      - `backspace` (`kind = 1`): if an active kept typing section exists at `s`, set `section.hasWrong = false` if it is `true`, otherwise decrement `section.correct` if `section.correct > 0`.
   3. **Press (`events`, `kind = 0`).** Ignore it if the key is already down; otherwise mark the key down. First, if `freeTypingOpen` is `false`, look through `suspendedHolds` in list order for the first `(note, pausedAt)` on this key with `s <= pausedAt + Miss`; if found, remove it from `suspendedHolds`, mark that hold as held again, and stop (it hits no other note). Otherwise, if a kept typing section is active at `s` or `freeTypingOpen` is `true`, stop (the press judges no note). Otherwise, among the notes on this key that are not yet hit or missed, take those whose error `|s − note.start|` is within the Miss window and pick the one with the earliest start (the first in the judging order on a tie). If there is none, the press judges nothing. Otherwise the note is hit: pick the first window in the order Marvelous, Perfect, Great, Good, Bad that is at least as wide as `|s − note.start|` (or Miss if wider than Bad within Miss; windows are inclusive). A hit hold is now held.
   4. **Release (`events`, `kind = 1`).** Ignore it if the key is already up; otherwise mark the key up. Every hold that is held on this key stops being held. If this event belongs to a pause (`[startEvents[p], endEvents[p])`), append `(note, pausedAt)` to `suspendedHolds` (`pausedAt = pauses.times[p] − pressOffset`) and do not judge it yet. Otherwise, if `T − releaseOffsetTotal < note.end − Miss`, the hold is judged a `Miss`; a release at or after that point judges nothing.
5. **After the last input.** Drain all remaining expirations chronologically (`s = +infinity`) using the same rules and tie-breaking (`typing section -> note -> suspended hold`) as step 4.1, until every kept typing section, every note and every suspended hold has settled.
6. **Combo, score and accuracy.** Take the judgments in the order the steps above made them. Start `combo`, `maxCombo`, `score` and `judgedCount` at `0`, and `earnedPoints` at `0.0` (IEEE-754 binary64), and count the judgments of each kind.
   - A **Miss** sets `combo` to 0. The score does not change.
   - **Any other judgment**, including Bad, first adds 1 to `combo`. It then adds `base + floor(base × (combo − 1) / 20)` to `score`, using the new `combo`. The base is 320 for Marvelous, 300 for Perfect, 200 for Great, 100 for Good and 50 for Bad. The division is a whole-number division that drops the remainder.
   - After each judgment, `maxCombo` becomes `combo` if `combo` is larger.
   - Let `ts = clamp(windows[1] / (450.0 × ratePermille), 0.05, 1000000.0)`, where `windows[1]` is the Perfect window in ticks, and let `scalePow = pow(ts, 0.75)`, `zero = 65.0 × scalePow`, `dev = 22.7 × scalePow`, and `maxBad = max(zero + 1.0, 180.0 × ts)`. Each judgment adds 1 to `judgedCount` and adds to `earnedPoints` in chronological order:
     - **Any `Miss`** (note expiry, early hold release, suspended-hold miss, typing timeout miss, or note press outside Bad within Miss): `−5.5`.
     - **Typing non-miss**: `+2.0` for `Marvelous`, `+1.0` for `Good`, `0.0` for `Bad`.
     - **Note non-miss** with tick error `e` (`realAbsMs = |e| / (10.0 × ratePermille)`): `+2.0` when `realAbsMs <= 5.0 × ts`; else `2.0 × erf((zero − realAbsMs) / dev)` when `realAbsMs <= zero`, using the Abramowitz and Stegun 7.1.26 rational-exponential formula (`t = 1 / (1 + 0.3275911 × |x|)`, `erf(x) = sign(x) × (1 − (((((1.061405429 × t − 1.453152027) × t + 1.421413741) × t − 0.284496736) × t + 0.254829592) × t) × exp(−x²))`, `erf(0) = 0`); else `((realAbsMs − zero) / (maxBad − zero)) × (−5.5)` when `realAbsMs <= maxBad`; else `−5.5`.
   - After the last judgment, the accuracy is `10000000` when `judgedCount` is `0`. Otherwise let `pct = clamp((earnedPoints / (2.0 × judgedCount)) × 100.0, 0.0, 100.0)`; the stored integer accuracy is `clamp(floor(pct × 100000.0 + 0.5), 0, 10000000)`.

A hold gets one judgment, at its press, plus a Miss if it is released early. Holding a key past the end of a hold judges nothing.

## Rolls

A roll (kind `5` of the [map format](ortm.md#notes)) is a long note of a Mania chart that is kept alive by pressing its key again and again. The VSRG rulesets, `2`, `3` and `5`, judge it by the rules below, which are part of their rules version 1: a roll gives its chart another [identity](ortm.md#chart-identity), so no replay made before rolls were judged names a chart with one. A Typing chart holds none.

The times below are ticks on the press clock: a press or a pause at raw tick `t` is judged at `s = t - pressOffset`. `L = 5000 × ratePermille` ticks is 0.5 s of real time, and `G = 1350 × ratePermille` ticks is 135 ms of real time.

- **Head.** The head is judged by its press as a tap is: the same [choice of note](#the-note-a-press-counts-for), the same press windows, and the same miss at `start + W.Miss` when it is not pressed. A head that is missed ends the roll in a miss at that moment, and the roll is never alive.
- **Life.** A head hit at `s` makes the roll alive, with the deadline `max(start, s) + L`. Every later press of its lane at `s` makes the deadline `max(deadline, s + L)`, whatever else the press does, such as judging a note or hitting a mine. A press is one that is not ignored: the key was up. A press in a pause's slice only marks the key down. A release does nothing to a roll, and neither does holding the key.
- **End.** With `deadline >= end` the roll is kept, and is settled at the tick `end` once `end < s`. With `deadline < end` it is dropped, and is settled at the tick `deadline` once `deadline < s`, so a press judged at the deadline itself still counts. A dropped roll cannot be pressed up again. The release offset plays no part, as nothing the player does judges a roll's end. Nothing expires during a pause, so the time in a pause does not count against a roll.
- **Order.** Of everything overdue on one raw tick, rolls are settled last, and among themselves in the [judging order](#the-judging-order).
- **The note a press counts for.** While a roll of a lane is alive, a note of that lane is a candidate of a press only when `|s - note.start| <= G`. Among the candidates the choice is made as always. A press with no candidate only keeps the roll alive: it is no result, adds nothing to the combo, takes up no dropped hold and, under the rules of a ruleset file, is no empty press.
- **Dropped holds.** A roll's head is a hit like any other for [a dropped hold that a later note passes](#a-dropped-hold-that-a-later-note-passes). A roll's end passes none.

What a roll counts for depends on the ruleset. The end of a roll has no distance from anything, so it enters no mean error and no unstable rate.

| Ruleset | Head | End of a kept roll | End of a dropped roll | Missed head |
|---|---|---|---|---|
| `5`, Rhythm Judge | a result | a result with the head's judgment and worth | a miss | two misses, the head's first |
| `3`, osu!mania OD | a result | a result with the head's judgment | a miss | two misses, the head's first |
| `2`, Etterna judges | a result | nothing | a miss, as for a dropped hold | the head's miss, then a drop |

The combo ends where the miss is made: at the drop, not at the end of the roll.

Etterna's rolls last as long after a press, and holding does not help there either. A play under its judges (ruleset `2`) can still come out otherwise than in Etterna:

- A dropped roll ends the combo here. In Etterna it does not.
- A dropped roll costs as much as a missed note here. In Etterna it takes away a fixed 4.5 points.
- The limit of 135 ms holds here only while the roll is alive, and for every note of the lane. In Etterna it holds until the end of the roll, also after a drop, does not count for the heads of holds and rolls, and holds inside holds as well.
- A press fills up every live roll of its lane here. In Etterna it fills up one.
- The deadline is exact here. Etterna counts the time down once a frame, so a press close to the deadline can come out either way there.

## The judging order

Two notes can lie where their times do not say which comes first, such as two holds of one lane with one start, or the notes of a chord that are all missed. The judging order decides then. It is the order of the lines that the [text of the notes identity](notes-identity.md) gives the notes: by start, then by lane or key, then by the name of the kind, and so on over every lane. So two charts with one identity give one result for the same inputs, in whatever order their files list the notes. Notes whose lines are equal keep the order of the chart, which changes no result and only says which note's sound plays. A chart without an identity keeps the order of the chart throughout.

A note has its place in this order before the chart mods. `mirror`, `random` and `no-ln` leave it the place it had, and `no-mines` leaves the others theirs. A judgment still names a note by its place in the chart.

## When the notes lie elsewhere

A chart keeps its identity when all its notes move by the same time, as when a mapper corrects the offset of the song. The inputs of a replay stay at the times of the chart that was played. Before a reader re-judges or shows a replay on a chart with its `chartHash` whose first note or typing section starts at another time than `firstTime`, it adds the difference, the time of the chart less `firstTime`, to every event time, typing time and pause time. The judgments are then those of the play. The reader does this on a copy: the file stays as it was recorded.

Without `firstTime`, nothing moves. A replay with a moved time beyond the range that [event times](#validation-and-reader-behavior) have cannot be re-judged on that chart.

## Rhythm Judge

Rhythm Judge (rulesets `4` and `5`, rules version 1) is OpenRT's set of timing levels, `R1` (easiest) to `R13` (strictest), with `R7` the default. This section defines its levels, its windows, what one hit is worth, and how a [Typing replay](#re-judging-a-typing-replay) (ruleset `4`) and a [VSRG replay](#re-judging-a-vsrg-replay) (ruleset `5`) are re-judged.

Everything in this section is whole-number arithmetic, so it gives the same result on every system. The game holds the tables in [`RhythmJudgeRules.cs`](../../OpenRT/Gameplay/Scoring/RhythmJudgeRules.cs).

### Windows

The press and release windows of `R7` at normal speed are these, in milliseconds:

| | Marvelous | Perfect | Great | Good | Bad |
|---|---|---|---|---|---|
| Press | 15.5 | 37.5 | 70.5 | 100.5 | 124.5 |
| Release | 29.25 | 74.25 | 123.75 | 168.75 | 204.75 |

Each level multiplies them by `2^(-(level - 7) / 6)`, so that six levels double or halve a window. Two rules come on top:

- From `R7` to `R13`, Bad stays at its `R7` value: a stricter level turns no hit into a miss.
- Below `R7`, no press window is wider than 180 ms and no release window wider than 270 ms.

Miss is the same as Bad: anything outside Bad misses. In ticks at normal speed, rounded down, this gives:

| Level | Press: Marvelous, Perfect, Great, Good, Bad | Release: Marvelous, Perfect, Great, Good, Bad |
|---|---|---|
| 1 | 310000, 750000, 1410000, 1800000, 1800000 | 585000, 1485000, 2475000, 2700000, 2700000 |
| 2 | 276178, 668174, 1256167, 1790706, 1800000 | 521175, 1322984, 2204974, 2700000, 2700000 |
| 3 | 246047, 595275, 1119117, 1595338, 1800000 | 464314, 1178645, 1964408, 2678739, 2700000 |
| 4 | 219203, 530330, 997020, 1421284, 1760695 | 413657, 1050053, 1750089, 2386485, 2700000 |
| 5 | 195287, 472470, 888244, 1266220, 1568601 | 368526, 935491, 1559152, 2126116, 2579688 |
| 6 | 173981, 420923, 791335, 1128074, 1397465 | 328320, 833428, 1389046, 1894154, 2298241 |
| 7 | 155000, 375000, 705000, 1005000, 1245000 | 292500, 742500, 1237500, 1687500, 2047500 |
| 8 | 138089, 334087, 628083, 895353, 1245000 | 260587, 661492, 1102487, 1503391, 2047500 |
| 9 | 123023, 297637, 559558, 797669, 1245000 | 232157, 589322, 982204, 1339369, 2047500 |
| 10 | 109601, 265165, 498510, 710642, 1245000 | 206828, 525026, 875044, 1193242, 2047500 |
| 11 | 97643, 236235, 444122, 633110, 1245000 | 184263, 467745, 779576, 1063058, 2047500 |
| 12 | 86990, 210461, 395667, 564037, 1245000 | 164160, 416714, 694523, 947077, 2047500 |
| 13 | 77500, 187500, 352500, 502500, 1245000 | 146250, 371250, 618750, 843750, 2047500 |

At a playback speed of `ratePermille`, each value is `value × ratePermille / 1000`, rounded down. These are the values of keys `16` (presses) and `25` (releases), with the Bad value repeated as Miss. A reader of rules version 1 refuses a replay whose keys `16` or `25` differ from the ones its level and speed give.

### What one hit is worth

A hit is worth between `0` and `10000000` hundred-thousandths of a percent, and only a hit with no error at all is worth `10000000`. A miss is worth `0`.

The measure is one curve, written for a press at `R7`, with the distance `x` from the note in milliseconds:

```text
v(x) = (erf((66 - x) / 32) - erf((66 - 124.5) / 32)) / (erf(66 / 32) - erf((66 - 124.5) / 32))
```

The curve is used as a table `C` of 250 whole numbers, one every half millisecond: `C[i]` is `10000000 × v(i / 2)` rounded to the nearest whole number, for `i` from `0` to `249`, so `C[0]` is `10000000` and `C[249]` is `0`. No entry lies close to a half, so any `erf` with an error below `1e-12` gives the same table; the approximation of step 6 of [Re-judging](#re-judging) does not.

Each level has a factor `F = 2^((level - 7) / 6)` in billionths, rounded to the nearest whole number:

| Level | 1 | 2 | 3 | 4 | 5 | 6 | 7 |
|---|---|---|---|---|---|---|---|
| `F` | 500000000 | 561231024 | 629960525 | 707106781 | 793700526 | 890898718 | 1000000000 |

| Level | 8 | 9 | 10 | 11 | 12 | 13 |
|---|---|---|---|---|---|---|
| `F` | 1122462048 | 1259921050 | 1414213562 | 1587401052 | 1781797436 | 2000000000 |

For a hit `d` ticks early or late, without sign:

1. Work out the distance on the `R7` press curve, in real ticks, **rounded up**: `u = ceil(d × F × 1000 × n / (ratePermille × 1000000000 × m))`. For a press, `n / m` is `1 / 1`. For a release, it is `166 / 273`, which is `124.5 / 204.75`, so that the curve of a release ends at its own window. The products can pass 64 bits.
2. If `u` is `1245000` (124.5 ms) or more, the hit is worth `0`.
3. Otherwise let `i = floor(u / 5000)` and `p = u - 5000 × i`. The hit is worth `C[i] - ceil((C[i] - C[i + 1]) × p / 5000)`.

The windows decide the judgment and this curve the worth, each on its own: a Bad hit at a strict level can be worth `0`.

### The note a press counts for

The candidates of a press judged at `s` are the notes of its column or key that are not yet judged and within `W.Miss` of `s`, mines left out. While a [roll](#rolls) of the lane is alive, only those within 135 ms of `s` are candidates. Let `a` be the candidate with the latest start at or before `s`, and `b` the candidate with the earliest start after `s`; of equal starts, the first in the [judging order](#the-judging-order). With only one of the two, the press takes it. With both, it takes `a` while `(s - a.start) × 10 < (b.start - a.start) × 7`, and `b` otherwise, also at equality. So the older note keeps the press for the first seven tenths of the gap between the two. A note passed over this way stays open for a later press until its window ends.

### Taking up a dropped hold

A hold that was let go early, or whose press missed, waits to be pressed until its release is judged. A press judged at `s` can take it up when `3 × s <= 3 × note.end + 2 × Bad`, where `Bad` is the Bad value of `releaseWindows`, and `s < next.start`.

`next` is the note after the hold on the same column or key, in order of start and then the judging order, mines left out. It may start inside the hold. A hold with no such note has no `next.start` limit. The first condition reaches two thirds of the Bad release window past the end of the hold.

### A dropped hold that a later note passes

A hold that waits to be pressed misses its release at once when a note of its column or key that lies after the hold's end is hit: by the press of a note that starts after that end, or by the release of a hold that ends after it, in both cases judged other than a miss. From then on the hold cannot be taken up. The hit is counted first and the hold's miss right after it, so the miss ends the combo the hit has just added to. A hold that comes to wait after such a hit, as one whose own press expires, misses its release at that moment. Of several such holds the earlier start goes first, then the judging order. A missed note ends no hold: the hold then misses its release when its window ends.

### A release after a break

A hold that was let go and pressed again, or whose press missed, can still have its release judged. Such a release is judged Bad at best, and is worth at most `1404900` at level 1 and `591958` at every other level: a press at the edge of the level's Good window at normal speed.

### Re-judging a Typing replay

A replay of ruleset `4`, rules version 1, is re-judged from its header, events, typing inputs, pauses and the chart. All arithmetic is on whole numbers. OpenRT judges a Typing play by these steps in [`TickJudge.cs`](../../OpenRT/Gameplay/Scoring/TickJudge.cs).

**Chart, times and state.** As in steps 1 to 3 of [Re-judging](#re-judging): the offsets, the free-typing quiet window, the judged times, the notes, the typing sections and the initial state. A note of any kind but a hold is judged as a tap. `W` is `windows`, the press windows, `R` is `releaseWindows`, and `shift` is `releaseOffsetTotal - pressOffset`. No hold is marked at the start, and none is waiting to be pressed.

**Results.** A tap is one result, a hold two (its press and its release) and a typing section one.

**Order of inputs.** As in step 4: `typing` and `events` are merged by raw tick `T`, typing first on a tie. With `s = T - pressOffset`, what is overdue at `s` is settled before the item is processed.

**Expiry.** First, free typing closes as in step 4.1. Then the earliest of these is settled, again and again, each at its own tick:

- A typing section with `deadline <= s`, at `deadline`: judged as in step 4.1.
- A note not yet pressed, at `note.start + W.Miss < s`: a miss. A hold missed this way is marked and waits to be pressed.
- A hold set aside by a pause at `q`, at `q + W.Miss < s`: released, as below, at the tick `q - shift`.
- A hold that is held or waits to be pressed, at `note.end + R.Miss + shift < s`: its release is a miss, and the hold is over. A hold that waits can miss [sooner](#a-dropped-hold-that-a-later-note-passes).

On equal ticks the order is the order of this list. Among notes it is the earlier start, then the judging order; among holds set aside, the earlier `q`, then the one set aside first; among releases, the judging order.

**Press.** A press in a pause's slice is a press like any other. It is ignored when the key is already down. Otherwise the key is down, and the first of these applies:

1. Unless free typing is open: the first hold set aside by a pause, in the order they were set aside, that is on this key and has `s <= q + W.Miss` is held again.
2. When free typing is open or a typing section is active at `s`, the press does nothing.
3. The note on this key that [the press counts for](#the-note-a-press-counts-for) is judged by its distance and `W`. A hold is now held. `Miss` equals `Bad`, so a press never takes a note as a miss.
4. A hold on this key that waits to be pressed and [can be taken up](#taking-up-a-dropped-hold) at `s` is held again: the earliest start, then the judging order.

**Release.** It is ignored when the key is up. Otherwise the key is up, and every hold held on it stops being held, in the judging order. In a pause's slice, each is set aside with `q = times[p] - pressOffset` and judges nothing yet. Outside one, each is released at the tick `t = T - releaseOffsetTotal`:

- With `t < note.end - R.Miss` it is let go early: there is no result, and the hold is marked and waits to be pressed. The first time a hold is let go early, the combo is `0`; a later time leaves the combo as it is. A missed press is not a time the hold was let go early.
- Otherwise its release is judged by `|t - note.end|` and `R`, a miss beyond `R.Miss`, and the hold is over.

**After a break or a missed press.** A marked hold has its release judged and valued as [A release after a break](#a-release-after-a-break) says.

**Typing entries.** As in step 4.2.

**End.** As in step 5: everything still open is settled with `s` past every deadline, in the same order.

**Totals.** Counts, combo, score and maximum combo are those of step 6, over all results, and a hold let go early for the first time also sets the combo to `0`. A press or a release is worth what [What one hit is worth](#what-one-hit-is-worth) gives. A typing section is worth `10000000` when `Marvelous`, `5000000` when `Good` and `0` when `Bad`. A miss is worth `0`. The accuracy is the sum of what the results are worth divided by their number, rounded down, and `10000000` when there is none.

### Re-judging a VSRG replay

A replay of ruleset `5`, rules version 1, re-judged against its chart gives the stored counts, score, accuracy and maximum combo exactly. All arithmetic is on whole numbers.

**Chart and times.** The notes are the chart's, after the replay's chart mods (`mirror`, `random=`, `no-ln`, `no-mines`). A hold that ends before it starts ends at its start. Kinds `0`, `2` and `3` are taps, kind `1` holds, kind `4` mines, kind `5` [rolls](#rolls); a note on a column outside `keyCount` is left out. With `pressOffset` and `releaseOffsetTotal` as in [Re-judging](#re-judging), a press or pause at raw tick `t` is judged at `t - pressOffset`, and a release at `t - releaseOffsetTotal`. `W` is `windows`, the press windows, and `R` is `releaseWindows`.

**Chart mods.** The ids in `mods` are read ignoring case and surrounding white space. `no-mines` drops every mine, and `no-ln` turns every hold and roll into a tap at its start. Then lanes move, except scratch lanes. With `c[0]` to `c[m - 1]` the other lanes in ascending order, `to[i]` starts as `c[i]`:

- `mirror` sets `to[i] = c[m - 1 - i]`.
- `random=<seed>`, with `<seed>` a signed 32-bit number in decimal digits, then shuffles `to`. A sign, and spaces, tabs or line breaks (`U+0009` to `U+000D`, `U+0020`) around the digits, are allowed; an id with anything else after `random=` is no chart mod. Of several seeds the last counts; `random` alone sets none, and without a `random=<seed>` the seed is `0`. `x` starts as the seed, read as an unsigned 32-bit number, XOR `0x9E3779B97F4A7C15`, and for `i` from `m - 1` down to `1`, `to[i]` and `to[next() mod (i + 1)]` change places.

Last, the notes of lane `c[i]` move to lane `to[i]`. `next()` is SplitMix64, modulo `2^64`: `x += 0x9E3779B97F4A7C15`, then `z = x`, `z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9`, `z = (z ^ (z >> 27)) * 0x94D049BB133111EB`, and the result is `z ^ (z >> 31)`.

**Results.** A tap is one result and a hold two, its press and its release. A [roll](#rolls) is two as well, its head and its end. A mine is no result. A press result is judged by its distance from the note's start and `W`, a release result by its distance from the hold's end and `R`, each window inclusive.

**Expiry.** Before an event is processed, everything overdue at the event's raw tick `T` is settled, earliest deadline first:

- A note not yet pressed is a miss when `note.start + W.Miss + pressOffset < T`. A hold missed this way is waiting to be pressed.
- A hold that is held, let go early or waiting to be pressed misses its release when `note.end + R.Miss + releaseOffsetTotal < T`. One let go early or waiting can miss [sooner](#a-dropped-hold-that-a-later-note-passes).
- A hold set aside by a pause at judged tick `q` is settled when `q + W.Miss + pressOffset < T`, as a release at judged tick `q - releaseOffset` (`releaseOffset` in ticks at the replay's speed). Before `note.end - R.Miss` it is let go early instead, with the effect on the combo given under **Release**; after `note.end + R.Miss` its release is a miss.
- A live [roll](#rolls) whose end or drop lies at judged tick `d` is settled when `d + pressOffset < T`.

On equal deadlines the order is: the note not yet pressed, the holds, the holds set aside by a pause, the rolls; among several of one kind, the one first in the [judging order](#the-judging-order).

**Press.** It is ignored when the key is already down. Otherwise it first fills up the live [rolls](#rolls) of its column, and then, in this order:

1. A hold of this column set aside by a pause at `q` is held again when the press is judged no later than `q + W.Miss`. The press does nothing else.
2. The press takes the note of the column that [it counts for](#the-note-a-press-counts-for). A mine of the column not yet hit and within 90 ms (scaled by the speed) is taken instead: the earliest one when there is no such note, otherwise the earliest one not before the press, if it lies before that note.
3. Otherwise, unless the press kept a roll alive, a hold of the column that was let go early or missed, whose release is not yet judged and that [can be taken up](#taking-up-a-dropped-hold) at the press, is held again (the earliest start, then the one waiting longest).

**Release.** It is ignored when the key is up. Every held hold of the column, judged at tick `s`: with `s < note.end - R.Miss` the hold is let go early, which judges nothing; otherwise its release is judged at `s`. The first time a hold is let go early, the combo is `0`; a later time leaves the combo as it is. A missed press is not a time the hold was let go early.

**After a break or a missed press.** A hold that was let go early at least once, or whose press was a miss, has its release judged and valued as [A release after a break](#a-release-after-a-break) says.

**Pauses.** As in [Re-judging](#re-judging), the events of a pause's slice happen while the game stands still at the pause's time `q = times[p] - pressOffset`. What is overdue at `times[p]` is settled before the first of them, and nothing expires between them. A release of the slice sets the column's held holds aside at `q` and judges nothing; a press of the slice only marks the key down.

**Mines.** A mine hit sets the combo to `0`. A mine not pressed counts for nothing.

**End.** After the last event, everything still open is settled by the rules of expiry, with `T` past every deadline.

**Totals.** In the order the results are made, a miss sets the combo to `0` and any other result adds `1` to it. A result is worth what [What one hit is worth](#what-one-hit-is-worth) gives, and a miss `0`. Let `n` be the number of results and `h` the number of mines hit.

- **Accuracy.** Let `e` be the sum of what the results are worth, less `35000000` for each mine hit, and not below `0`. The accuracy is `floor(e / n)`. With `n = 0` it is `10000000`, or `0` when `h > 0`.
- **Score.** Each result earns its judgment's share (Marvelous `10000000`, Perfect `9500000`, Great `6500000`, Good `3500000`, Bad `1500000`, Miss `0`) plus what it is worth. Each mine hit takes `10000000` away. Let `s` be that sum, not below `0`, and `o` the number of results the chart holds. The score is `floor((2 × s × 1000000 + F) / (2 × F))` with `F = o × 20000000`, at most `1000000`, and `0` when `o = 0`.

### The tick of a result

Re-judging makes its results one after another, each at one tick on a judged clock:

- from a press or a release, at the event's judged tick, and a typing section typed in full at the judged tick of its last character;
- a note not pressed at `note.start + W.Miss`, the release of a hold whose window passed at `note.end + R.Miss`, and an unfinished typing section at its deadline;
- a hold set aside by a pause at `q`, settled with a release result, at `q` less the release offset;
- a dropped hold that a later note passes: at the tick of that hit when the hold was already waiting. Otherwise at the tick at which it came to wait, even when that lies before the hit: `note.start + W.Miss` after a missed press, the release's judged tick after it was let go early, and for a hold set aside by a pause `q` less the release offset in a Typing play and `q + W.Miss` in a VSRG play;
- the end of a kept [roll](#rolls) at `note.end`, the end of a dropped one at its deadline, and both results of a roll whose head is missed at the tick of the head's miss.

### Grade

A play's grade follows from its accuracy and from its results below Perfect. `S` is an accuracy of `9499500` or more, `A` of `8999500`, `B` of `7999500`, `C` of `6999500`, and `D` anything less. An `S` with no Great, Good, Bad or Miss and no mine hit is shown as `SS`.

### Checking another program

[`OpenRT.Judge`](../../OpenRT.Judge/README.md) re-judges replays with OpenRT's own classes and writes every result, and it makes charts and plays with those results to check another program with.

### Older readers

A reader made before Rhythm Judge opens a Rhythm Judge replay, shows its stored results and does not re-judge it. It keeps keys `25` and `26` as unknown keys. It does not know that ruleset `5` counts lanes, so it can list such a replay as a Typing play. When it saves such a replay again, it leaves out the number of lanes (key `23`), and a reader that knows Rhythm Judge then refuses the file.

## Converting to and from Rhythm Typer

Rhythm Typer replays are `.rtr` files. A converter reads and writes the replay as a JSON object with the fields below, and also accepts it inside a `replay` or `replayData` field.

Rhythm Typer records less than OpenRT does: times are whole milliseconds, they already have the audio offset applied, and the file does not say which offsets, windows or rules were used. A converted replay therefore cannot be re-judged exactly, and a replay exported from OpenRT carries less precision than the original.

### Exporting to Rhythm Typer

| OpenRT | Rhythm Typer field | How it converts |
|---|---|---|
| `events` press or release | `inputs[].type` | `"keydown"` for a press, `"keyup"` for a release. |
| `events` key number | `inputs[].key` | The character in that position on a US keyboard layout, in lower case: `qwertyuiop`, `asdfghjkl;` and `zxcvbnm,./` for 0 to 29, `1234567890` for 30 to 39, and `" "` for 40. |
| `events` key number | `inputs[].actualChar` | The same character. |
| `events` time | `inputs[].timestamp` | Whole milliseconds on the chart's clock with the offset subtracted. See [Rounding](#rounding-on-export). |
| (none) | `inputs[].preciseTimestamp` | Not written. |
| `chartName` | `difficultyName` | Copied. |
| `mapId` | `mapsetId` | Copied. |
| `chartId` | `difficultyId` | Copied. |
| `mods` | `mods` | Short names: `double-time` `DT`, `nightcore` `NC`, `half-time` `HT`, `daycore` `DC`, `no-fail` `NF`, `sudden-death` `SD`, `perfect` `PF`, `autoplay` `AT`. Other mods have no Rhythm Typer name. A replay with such a mod is not exported, and the exporter lists those mods. |
| `results` | `judgments`, `accuracy` | A replay recorded under OpenRT's own rules (`ruleset` `0`) is exported without them: OpenRT's six judgments do not correspond to Rhythm Typer's perfect, good, ok, miss, caught and catch miss. For a replay with `origin` `1`, the values kept in `import` are written back as they were. |
| `playedAt`, `player`, `ratePermille`, `windows`, `audioOffset`, `visualOffset`, `releaseOffset`, `storyboardVisuals` | none | Not written. Rhythm Typer has no field for them. The audio and release offsets are applied to the times; the speed is carried by the mods. |

#### Rounding on export

The replay file itself is exact. The only rounding happens once, when an exported timestamp is computed. Let `d = time − offset`, where `time` is the event's time in ticks, and `offset` is `pressOffset` for a press and `releaseOffsetTotal` for a release, as in [Re-judging](#re-judging). The timestamp in milliseconds is `d / 10,000` rounded to the nearest whole number, a tie going away from zero, like every other rounding in these formats. In integers: the sign of `d` times `floor((|d| + 5,000) / 10,000)`.

The error is at most half a millisecond for each event. Because presses and releases are shifted by different offsets and then rounded, two events can swap places or land on the same millisecond. The exporter sorts the events by their exported timestamp and keeps the stored order between equal timestamps.

### Importing from Rhythm Typer

| Rhythm Typer field | OpenRT | How it converts |
|---|---|---|
| `inputs[].type` | `events.kinds` | `"keydown"` becomes `0`, `"keyup"` becomes `1`. |
| `inputs[].key` | `events.keys` | One of the 41 keys (case-insensitively: `qwertyuiop`, `asdfghjkl;`, `zxcvbnm,./` for 0 to 29, `1234567890` for 30 to 39, and `" "` or `"space"` for 40) becomes its key number. Any other key is not an event; see `import.otherInputs`. |
| `inputs[].timestamp` | `events.times` | Milliseconds times 10,000, exactly. These times already have the audio offset applied, so `audioOffset`, `visualOffset` and `releaseOffset` are `0`. |
| `inputs[].actualChar` | none | Dropped for the 41 keys. Kept inside `import.otherInputs` for other inputs. |
| `inputs[].preciseTimestamp` | none | Dropped. Where a file has it, it is the same time in seconds and adds no precision. |
| `inputs[]` of type `"freeType"` | `import.otherInputs` | Kept there, not an event. |
| earlier attempts | none | A replay can hold several attempts, one after another, with the timestamps jumping back when an attempt restarts. A timestamp that falls back by more than 200 ms starts a new attempt. Only the last attempt is the play that was scored, so only it is converted. `import.attemptsDropped` counts the others. |
| `mapsetId` | `mapId` | Copied. |
| `difficultyId` | `chartId` | Copied. |
| `difficultyName` | `chartName` | Copied. |
| `mods` | `mods` | Short names to ids, the reverse of the export table. Names the converter does not know are dropped. |
| `judgments` | `import.judgments` | Kept as given. |
| `accuracy` | `import.accuracy` | Kept as given, as decimal text. |
| `isFailed` | `import.isFailed` | Kept as given when present. |
| `metadata` | `import.metadata` | Kept as given. |
| `clientVersion` | `import.clientVersion` | Kept as given when present. |

The converted file has `origin` `1`, `ruleset` `1`, `ratePermille` from the mods (`1500`, `750` or `1000`), no `windows`, no `results` and no `storyboardVisuals`. `chartHash` is filled in when the importer has the chart the replay belongs to, found by `mapId` and `chartName`, and left out otherwise. A replay without a hash is matched to its chart by name only.

#### What a converted replay lacks

- **Exact timing.** The times are whole milliseconds, and the offset that was applied is not known.
- **The windows and the rules.** Rhythm Typer judged the play with its own rules and the difficulty setting it had at the time. The file does not carry them, and version 1.0 defines no re-judging for ruleset `1`.
- **A consistent record.** The recorded judgments in `import.judgments` are Rhythm Typer's, not OpenRT's.

`origin` `1` is how the file says so. A reader never presents numbers it computes from a converted replay as exact. It shows `import.judgments` as the recorded result and labels any numbers it computes itself as estimated.

#### Import keys

Key 19 is a map:

| Key | Name | CBOR type | Meaning |
|---|---|---|---|
| 0 | `judgments` | array of 6 unsigned integers, or absent | Rhythm Typer's counts in this order: perfect, good, ok, miss, caught, catch miss. |
| 1 | `accuracy` | text, or absent | Rhythm Typer's accuracy, as it wrote it. |
| 2 | `isFailed` | boolean, or absent | Whether Rhythm Typer marked the play as failed. |
| 3 | `clientVersion` | text, or absent | The version string Rhythm Typer wrote. |
| 4 | `attemptsDropped` | unsigned integer | The number of earlier attempts that were left out. `0` when the replay held one attempt. |
| 5 | `otherInputs` | array of arrays | Inputs that are not events: every input on a key outside the 41 and every `"freeType"` input, each as `[position, timestamp, type, key, actualChar]`. `position` is the input's place in the converted attempt's input list, `timestamp` is in milliseconds, `type`, `key` and `actualChar` are text as given, and `actualChar` is `null` when the input had none. The list is sorted by `position`. |
| 6 | `metadata` | any CBOR value, or absent | Rhythm Typer's `metadata` object, copied value by value. Because it is a copy, its maps may use text keys and it may hold floating-point numbers. |

`otherInputs` keeps what the OpenRT ruleset has no use for, so that converting back restores the original input list. Writing the file back to Rhythm Typer puts each entry at its `position` and fills the remaining positions with the converted events in stored order. The one thing an export cannot restore is the earlier attempts that were dropped.

## Example

A play of a chart with a hold on `D` and a tap on `K`, shown in CBOR diagnostic notation ([RFC 8949, section 8](https://www.rfc-editor.org/rfc/rfc8949.html#section-8)). All values are invented. The chart has a hold on `D` from tick 11,900,000 to tick 12,780,000 and a tap on `K` at tick 18,520,000. The play is at normal speed with a 12 ms audio offset, so `pressOffset` is `12 × 1000 × 10 = 120,000` ticks. The chart has no storyboard, so key 22 is absent.

```text
{
  0: [1, 0],
  1: 0,
  2: h'2d711642b726b04401627ca9fbac32f5c8530fb1903cc4db02258717921a4881',
  5: "Expert",
  6: "Mira",
  7: 1(1792434600),
  8: "0.9.0",
  9: 0,
  10: 1,
  11: [],
  12: 1000,
  13: 12,
  14: 0,
  15: 0,
  16: [195000, 495000, 825000, 1125000, 1365000, 1735000],
  17: {
    0: [12000000, 800000, 5700000, 510000],
    1: [12, 12, 17, 17],
    2: [0, 1, 0, 1]
  },
  18: {
    0: [2, 0, 0, 0, 0, 0],
    1: 656,
    2: 9993970,
    3: 2
  }
}
```

Reading the events: the times add up to 12,000,000, 12,800,000, 18,500,000 and 19,010,000 ticks. They are a press and a release of key 12 (`D`), then a press and a release of key 17 (`K`).

Re-judging it:

- The press of `D` is judged at 12,000,000 − 120,000 = 11,880,000. The hold starts at 11,900,000, so the error is −20,000 ticks (2.0 ms). That is inside the Marvelous window of 195,000, so the hold's press is a Marvelous. With `ts = 495,000 / 450,000 = 1.1`, `2.0 <= 5.0 × 1.1`, so it earns `2.0` accuracy points. The combo becomes 1 and the score is 320 + floor(320 × 0 / 20) = 320.
- The release of `D` is judged at 12,800,000 − 120,000 = 12,680,000. That is not earlier than 12,780,000 − 1,735,000 (the end minus the Miss window), so the release judges nothing.
- The press of `K` is judged at 18,380,000. The error is −140,000 ticks (14.0 ms), a Marvelous earning `2.0 × erf((65.0 × 1.1^0.75 − 14.0) / (22.7 × 1.1^0.75)) ≈ 1.997588` accuracy points. The combo becomes 2 and the score grows by 320 + floor(320 × 1 / 20) = 336, to 656.
- The release of `K` hits no hold and judges nothing.
- No note is left, so nothing is missed. The counts are two Marvelous, the score is 656 and the maximum combo is 2. The earned points `3.997588...` over `4.0` maximum points give `99.9397046...%`, so `results.accuracy` is `9,993,970` (`99.93970%`).

## Validation and reader behavior

A reader checks a file in this order and stops at the first failure, saying which check failed:

1. **Package.** The zip rules of the [overview](README.md#every-file-is-a-zip-package) hold, and both `replay.cbor` and `replay.sha256` are present. `replay.cbor` unpacks to at most 64 MiB.
2. **Hash.** The hash matches `replay.cbor`. See [Integrity](#integrity).
3. **Encoding.** `replay.cbor` is one well-formed CBOR map with integer keys and no floating-point numbers outside `import.metadata`. Writers use deterministic encoding, but a reader accepts any valid encoding of the same data.
4. **Version.** Key 0 is `[major, minor]`. A reader accepts major versions `1` and `2`, refuses any major version above `2` (or `0`), and says which version it found. It opens a larger minor version and skips the keys it does not know. In major version `1`, keys `23` and `24` are undefined and kept as unknown keys.
5. **Required keys.** Keys 0, 1, 8, 9, 10, 11, 12, 13, 14, 15 and 17 are present with the stated types. `chartHash` (2) is present when `origin` is `0`, and `windows` (16) when `ruleset` is `0`. `import` (19) is present when `origin` is `1`. `typing` (20), when present, is a map with keys `0`, `1` and `2`. `pauses` (21), when present, is a map with keys `0`, `1`, `2` and `3`. `storyboardVisuals` (22), when present, is a boolean. In major version `2`, `keyCount` (23) is required when `ruleset` is `2`, `3` or `5` (`1` to `18`), and `scratchMask` (24), when present, has no bits outside `0..keyCount-1`; `halves` (27), when present in a VSRG replay, is `1` or `2`, and `2` only where the lanes can form two mirrored halves; Typing rulesets (`0`, `1` or `4`) forbid keys `23` and `24`, and VSRG rulesets (`2`, `3` or `5`) require major version `2`. Rulesets `4` and `5` require minor version `1` or later and keys `16`, `25` and `26`; under any other ruleset, keys `25` and `26` are unknown keys. `firstTime` (28), when present, is an integer. A key whose type is wrong is an error. A key the reader does not know is skipped.
6. **Values.**
   - `origin` is `0` or `1`. `ratePermille` is greater than 0.
   - `chartHash` is 32 bytes.
   - `windows` and `releaseWindows` have 6 entries that never decrease.
   - For ruleset `4` or `5` with rules version 1: `level` is `1` to `13`, `ratePermille` is at most `2147483647`, and `windows` and `releaseWindows` are exactly those of [Rhythm Judge](#rhythm-judge) at that level and speed.
   - Each offset multiplied by `ratePermille × 10`, and `500 × ratePermille × 10`, fits in a signed 64-bit integer, and so does every decoded event time, typing time and pause time.
   - `firstTime`, event times, typing times and pause times lie within plus or minus `(2^61 − 1)` ticks, as the [overview](README.md#time) states.
7. **Events.**
   - There are at most `5000000` events.
   - `times`, `keys` and `kinds` have the same length.
   - Every difference after the first is at least 0.
   - Every key is between `0` and `40` for Typing replays, or between `0` and `keyCount - 1` for VSRG replays (`ruleset` `2`, `3` or `5`), and every kind is `0` or `1`.
   - A press of a key that is already down, and a release of a key that is already up, are not errors. A reader ignores them, and a checking tool may report them as a warning.
8. **Typing (when key 20 is present).**
   - There are at most `1000000` typing inputs.
   - `times`, `kinds` and `chars` are arrays of the same non-zero length.
   - Every difference in `times` after the first is at least 0.
   - Every `kind` is `0`, `1` or `2`.
   - When `kind` is `0`, `chars[i]` is a valid Unicode scalar value (`0` to `0x10FFFF`, excluding `0xD800` to `0xDFFF`); when `kind` is `1` or `2`, `chars[i]` is `0`.
9. **Pauses (when key 21 is present).**
   - There are at most `100000` pauses.
   - `times`, `durationsMs`, `startEvents` and `endEvents` are arrays of the same non-zero length.
   - Every difference in `times` after the first is at least 0.
   - Every `durationsMs[i]` is an unsigned integer.
   - Indices satisfy `0 <= startEvents[i] <= endEvents[i] <= events.length` and `endEvents[i] <= startEvents[i + 1]`.
10. **Results.** If `results` is present, `counts` has 6 entries and every number is an unsigned integer. For ruleset `5` with rules version 1, `mineHits` is at most the number of presses in `events`. The results are not checked against the events in any other way at this step; see [Results](#results).

After the checks:

- **Chart.** The reader finds the chart whose identity equals `chartHash`. Where its notes start at another time than `firstTime`, the inputs [move with them](#when-the-notes-lie-elsewhere). If it has none, it shows the replay's header and stored results but cannot re-judge, and says the chart is missing. A chart with a different hash is not the chart that was played, even if its name matches.
- **Rules.** If the reader does not know `ruleset`, or cannot reproduce `rulesVersion`, it shows the stored results and does not re-judge. If it can, it re-judges and compares with the stored results, as described in [Results](#results).
- **Converted replays.** For `origin` `1`, the reader labels numbers it computes itself as estimated. See [What a converted replay lacks](#what-a-converted-replay-lacks).
- **Unknown keys.** A reader skips them, and a program that re-saves the replay writes them back unchanged.
