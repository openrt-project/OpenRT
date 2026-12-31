## Timing grades over the playfield

# Where: during a song, large over the playfield, and small beside a single note
# Means: timing grade 1 of 6, the closest. Shown unless the player switches settings-top-judgment-shown off. The same grade as common-first-tier, written in capitals
# Room: about 12 letters large, 10 small, one line
play-first-tier-popup = MARVELOUS

# Where: during a song, large over the playfield, and small beside a single note
# Means: timing grade 2 of 6. The same grade as common-second-tier. The player can hide it with settings-best-judgments-off
# Room: about 12 letters large, 10 small, one line
play-second-tier-popup = PERFECT

# Where: during a song, large over the playfield, and small beside a single note
# Means: timing grade 3 of 6. The same grade as common-third-tier
# Room: about 12 letters large, 10 small, one line
play-third-tier-popup = GREAT

# Where: during a song, large over the playfield, and small beside a single note
# Means: timing grade 4 of 6. The same grade as common-fourth-tier
# Room: about 12 letters large, 10 small, one line
play-fourth-tier-popup = GOOD

# Where: during a song, large over the playfield, and small beside a single note
# Means: timing grade 5 of 6, barely in time. The same grade as common-fifth-tier
# Room: about 12 letters large, 10 small, one line
play-fifth-tier-popup = BAD

# Where: during a song, large over the playfield, and small beside a single note
# Means: timing grade 6 of 6, the note got no press in time. The same grade as common-sixth-tier
# Room: about 12 letters large, 10 small, one line
play-sixth-tier-popup = MISS

# Where: during a song under Official Rhythm Typer rules, large over the playfield, and small beside a single note
# Means: timing grade 3 of 4, barely in time. The same grade as common-official-ok-tier, written in capitals
# Room: about 12 letters large, 10 small, one line
play-official-ok-popup = OK

# Where: during a song with falling notes, in the middle of the lanes where the timing grades appear
# Means: the player pressed on a mine, a note that must not be pressed
# Room: about 12 letters, one line
play-mine-popup = MINE

## Running counts at the bottom left

# Where: during a song, bottom left, first of six counts on one small line
# Means: how many notes got timing grade 1 so far. A short form of common-first-tier
# Room: about 6 letters before the number; all six share one line
# $count: such as 214
play-first-tier-count = Marv: { $count }

# Where: during a song, bottom left, second of six counts on one small line
# Means: how many notes got timing grade 2 so far. A short form of common-second-tier
# Room: about 6 letters before the number
# $count: such as 214
play-second-tier-count = Perf: { $count }

# Where: during a song, bottom left, third of six counts on one small line
# Means: how many notes got timing grade 3 so far. A form of common-third-tier
# Room: about 6 letters before the number
# $count: such as 31
play-third-tier-count = Great: { $count }

# Where: during a song, bottom left, fourth of six counts on one small line
# Means: how many notes got timing grade 4 so far. A form of common-fourth-tier
# Room: about 6 letters before the number
# $count: such as 8
play-fourth-tier-count = Good: { $count }

# Where: during a song, bottom left, fifth of six counts on one small line
# Means: how many notes got timing grade 5 so far. A form of common-fifth-tier
# Room: about 6 letters before the number
# $count: such as 2
play-fifth-tier-count = Bad: { $count }

# Where: during a song, bottom left, last of six counts on one small line
# Means: how many notes got timing grade 6 so far. A form of common-sixth-tier
# Room: about 6 letters before the number
# $count: such as 1
play-sixth-tier-count = Miss: { $count }

# Where: during a song under Official Rhythm Typer rules, bottom left, third of four counts on one small line
# Means: how many notes got common-official-ok-tier so far
# Room: about 6 letters before the number
# $count: such as 2
play-official-ok-count = OK: { $count }

# Where: during a song, bottom left, large, above the six counts
# Means: how many notes were hit in a row without a break
# Room: about 6 characters with the number
# $count: such as 214
play-combo-counter = { $count }x

## Badges under the song title

# Where: during a song, small badge at the top left under the song title
# Means: the game is playing the song by itself; the player's presses do not count
# Room: about 30 letters, one line
play-automatic-play-badge = ★ AUTOPLAY ACTIVE

# Where: during a song, small badge at the top left under the song title
# Means: a recorded play is being shown, and neither the player's name nor the rules are known
# Room: about 40 letters, one line. The arrow symbol in front is part of the text
play-replay-badge = ▶ REPLAY

# Where: the same badge as play-replay-badge
# Means: a recorded play is being shown, with who made it
# Room: about 40 letters with the name, one line
# $player: a player's name, such as Mira
play-replay-badge-player = ▶ REPLAY · { $player }

# Where: the same badge as play-replay-badge
# Means: a recorded play is being shown, with the timing rules it was judged by
# Room: about 40 letters with the rules, one line
# $rules: a short rules name, such as common-rhythm-judge-level (R7), common-judge-level (J4), common-od-value (OD 8) or common-chart-own-rules
play-replay-badge-rules = ▶ REPLAY · { $rules }

# Where: the same badge as play-replay-badge
# Means: a recorded play is being shown, with who made it and the timing rules
# Room: about 50 letters in all, one line
# $player: a player's name, such as Mira
# $rules: a short rules name, such as R7 or J4
play-replay-badge-both = ▶ REPLAY · { $player } · { $rules }

## Intro and breaks

# Where: during a song, a button in the upper middle while the song has a long start without notes
# Means: clicking it or pressing the Space key jumps ahead to just before the first note. The number counts down the seconds left of the start. Keep the key name Space
# Room: about 28 letters with the number, one line
# $seconds: whole seconds, such as 12
play-jump-to-notes = Skip intro (Space)  { $seconds }

# Where: during a song, a small card in the upper middle
# Means: a stretch without notes inside the song; the number counts down the seconds until notes return
# Room: about 18 letters with the number, one line
# $seconds: whole seconds, such as 8
play-rest-countdown = Break  { $seconds }

# Where: a small card in the upper part of the playfield, after a song was started and before it begins
# Means: the sounds that the song is made of, or its hit sounds, are still being read. The song starts by itself when they are ready, usually after one to five seconds
# Room: about 24 letters, one line; the card does not grow
play-sounds-busy = Loading sounds

# Where: during a song's start before the first note, a small card in the upper middle after the player changes this difficulty's timing offset
# Means: shows the active timing offset saved for this difficulty, in milliseconds
# Room: about 28 letters with the value, one line
# $offset: a signed millisecond value from common-time-milliseconds, such as +15 ms, -5 ms or 0 ms
play-local-offset-status = Local offset: { $offset }

## Typing sections

# Where: during a typing song, a small pill above the box the player types into
# Means: capitals are locked on the keyboard, which the player may not have noticed. The key is called Caps Lock
# Room: about 30 letters, one line
play-capitals-warning = Caps Lock is on

# Where: during a typing song, above the typing box, under the timing grade of the finished line
# Means: how fast the player typed that line, in words per minute
# Room: about 10 letters, one line
# $speed: such as 84
play-typing-speed = { $speed } WPM

# Where: during a song, printed on the space bar of the on-screen keyboard
# Means: marks which key of the drawn keyboard is the space bar
# Room: about 10 letters, one line; the text is not shrunk to fit
play-space-bar = [ SPACE ]
