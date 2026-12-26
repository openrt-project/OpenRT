# Changelog

All notable changes to OpenRT are documented in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- OpenRT is open source under the MIT license, and every download carries a copy of it.
- Every download includes the license notices of the libraries and fonts in it.
- The README in the Windows and Linux downloads says what to keep and how to update.
- BMS and PMS songs, and osu!mania maps without a music file, in your song folders now play whole.
- The menus now check GitHub once a day for newer versions (sending only the app version; GitHub sees your IP as with any web request), and you can turn this off in Settings (Check for updates).
- Mania notes can now be colored by their place in the beat instead of by lane, either in Settings or per skin in the skin editor, where you can also customize the eight beat colors.
- A Mania long note you hold again after releasing it now lights up like any held note, and Settings lets you keep the released color or use a custom one, and choose the released long note color.

### Changed

- Menus draw faster, most of all at high resolutions, because what is hidden behind something else is no longer drawn.
- The Window mode setting has two choices, Windowed and Fullscreen, and F11 or Alt+Enter switches between them.
- After the update, the difficulties of RhythmTyper charts are calculated once more in the background.
- The game now starts in fullscreen on Windows and Linux, even if it opened in a window before; choose Windowed in Settings to get the window back.
- On Windows and Linux, maximizing the window switches to fullscreen, and leaving fullscreen puts a normal window back on the same screen.
- Plays are now judged by Rhythm Judge, OpenRT's own timing levels R1 to R13, with R7 as the default in place of Judge 4; Etterna J4 to J9 and osu!mania OD remain available in Mania.
- With Rhythm Judge, skipping a note no longer forces your next press onto the missed one: once you are 70% of the way to the next note on that lane or key, the press counts for the newer note (Etterna and osu!mania rulesets are unchanged).
- With Rhythm Judge, long notes now follow osu!lazer rules: dropping one breaks combo, but dropping the same one again does not, and you can re-hold it until shortly after its end. It counts as missed as soon as you hit a later note on the same lane or key.
- Ratings now compare every play on the same timing level (Rhythm Judge R7), regardless of the ruleset it was played with, so your existing ratings can change noticeably.
- Your profile is now a full page with graphs of your rating, accuracy, timing and days played, and a list of all your plays that you can search, sort and filter.
- A song that goes missing keeps its difficulty ratings, so they are there as soon as it comes back.
- Large numbers look the same on every computer, such as 1,807.
- The score, accuracy, combo and judgment counts take less time to draw when they change during play.
- 9K Mania lanes now use PMS colors by default, with a white-and-cyan option in the skin editor; existing custom skins keep their own colors.
- RhythmTyper's "Snap coloring" setting now applies only to RhythmTyper and no longer affects Mania notes or Mania skins; to color Mania notes by beat, choose "By beat" under Mania's Note colors setting.
- The results of a Mania play call its rating Rhythm Score, also right after the play.
- Mania lanes and bar notes are larger in the default skin, especially in lower keymodes like 4K and 7K; custom and imported skins keep their own sizes.
- Circle, diamond, and arrow notes in Mania now fill their lanes with matching receptors and long notes, arrows point in each lane's direction (with a center diamond in 7K), and mines use a spiked wheel with a white cross.
- The Linux menu entry now names both modes, Mania and RhythmTyper.
- The scratch lane is now red by default in every keymode that has one; existing player skins keep their own colors.
- In scratch keymodes with up to 7 normal keys (such as 5K+1 and 7K+1), the scratch lane now defaults to A or Left Shift on the left, and ; or Right Shift on the right; keys you have set yourself stay unchanged.
- Reduced audio delay for music, hit sounds, and key sounds. If you set a manual audio offset, check and adjust it.
- MP3 files that do not say how much silence their encoder added now start as they do in osu!, usually about 12 ms later than before.

### Removed

- There are no new downloads for Macs for now; support for Macs is planned.

### Fixed

- Fixed StepMania and Etterna MP3 charts playing 25–50 ms early; if you set a manual offset for them, check it.
- The Song select dim setting now works: it says how dark the song's picture is on song select, and starts at the menu skin's own dim (55% in the built-in one).
- Buttons such as Back, Save and Delete on the Rulesets screen, the compare screen and the ruleset editor now work with the mouse.
- The filter box on the Rulesets screen takes typing, and the arrow keys keep the chosen ruleset in view.
- The settings reopen at the same section, row and scroll position, also between panel and full page.
- A click beside an open list above the song list now only closes it, and F1 closes the rules list.
- A dropped settings file no longer discards unsaved ruleset edits unasked or leaves Mods stuck open.
- Buttons no longer stay lit after the pointer leaves the window.
- Ctrl+Z still works for a message's Undo after the screen that showed it is closed.
- Undoing a color change in the ruleset editor after deleting an entry no longer closes the game or colors the wrong entry.
- Menus reach the edges of the window at any window shape, with no black bars beside them.
- In Mania, the song title and judgment counts no longer overlap the playfield lanes in higher keymodes or small windows.
- Holding Ctrl+O, F11, Alt+Enter or F1 now acts once instead of switching back and forth.
- Opening the settings during a song now pauses it and keeps the playfield in view beside them, showing your changes to its look at once.
- The empty Song Select shows its sentence about adding charts in full.
- Starting a song whose file was deleted or unplugged now shows a message instead of closing the game.
- Songs now find their audio, pictures and details when a file name differs only in upper and lower case.
- Scores are no longer deleted on startup or song refresh when their replay file is missing or damaged, and restoring the replay file re-links it to the existing score without duplicating the play.
- Trying a map again changes the screen smoothly, through black, instead of cutting to the start.
- Song Select keeps your chosen song when you switch modes, clear a search with no results or refresh your songs.
- Clicking a song no longer starts a different one, and double-clicking a song starts it.
- The song count no longer drops to 0 while you type a search.
- "Add song folder" now opens the folder window on Windows instead of freezing the game.
- Replays of new plays now show the free typing box when you opened it right after a typing section.
- Replays of new plays now get the same judgments, combo and score as the play under every ruleset; with rules other than Rhythm Judge, a miss can show a moment later than before.
- A like, a listen count or a queue place no longer moves to another song with the same title and artist when a song or folder cannot be read, or the game is closed during loading.
- One song with unexpected contents no longer keeps all songs from appearing.
- In Mania, a long note you let go of is now gray in every lane, and holding it again no longer draws a white line down its middle.
- In Mania, a long note whose start your press missed, under a ruleset that counts such a press, no longer stays gray while you hold the key.
- Audio now recovers automatically if your audio device disconnects, and an active song pauses instead of freezing.

## [0.1.0-alpha.1] - 2026-12-23

### Added

- Downloads for Windows, Linux and Macs, also with ARM processors, that need no installation and bring sounds for hits, typing, combo breaks and buttons.
- Typing charts for up to 41 keys of the keyboard, and lane charts with 1 to 18 keys, with a scratch lane where the chart has one.
- Long notes, mines and scroll speed changes in lane charts, scrolling up or down.
- Songs from Rhythm Typer, and charts from osu!mania, StepMania, Etterna, BMS and PMS.
- Song folders anywhere on your computer can be added in Settings without copying the songs.
- Settings open as a panel attached to the menu rail, with a list of sections, or as a full page.
- A Song Select with a tab for every mode, search, your best scores, and a music player with a seek bar.
- A Music screen (Ctrl+M) plays your songs with likes, search, a queue, shuffle, repeat and playback speed, and keeps the queue for next time.
- The header player has a heart to like the song, and its cover or title opens the Music screen.
- RhythmTyper charts are judged at levels J4 to J9, or by their OD with "Official star rating & pp" on; lane charts by Etterna's Judge 4 to 9 or osu!mania's OD 0 to 10.
- Your own rulesets, with an editor and a side-by-side comparison.
- Every finished play is saved as a replay that you can watch or score again under other rules, your own included.
- A Frame limit setting: VSync, 2x, 4x or 8x your screen's refresh rate, or Unlimited.
- The game draws less often while its window is in the background, to save power.
- Difficulty ratings for every chart, and a profile for each mode with your rating, skills and best plays.
- Mods such as Half Time, Double Time and autoplay, plus Mirror, Random, No Long Notes and No Mines for lane charts.
- OpenRT comes as an app for Macs with Apple and Intel processors, but little of it has been tried there yet.
- The OpenRT logo as the icon of the window, the taskbar and the Windows program file, with a menu entry for Linux desktops.
- Skins for typing and lane modes, with a skin editor and an accent color of your choice.
- Skins and settings from the current Rhythm Typer can be imported, and the game tells you what it does not use yet.
- Storyboards for typing charts, made in OpenRT's own format.
- A menu rail at the left of Song Select opens Play, Music, Profile, Import, Rulesets, Skins and Settings.
