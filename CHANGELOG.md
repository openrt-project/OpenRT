# Changelog

All notable changes to OpenRT are documented in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.1.0-alpha.2] - 2026-12-31

Close the game before updating, unpack this release, and copy it over your alpha 1 folder (or into a new folder alongside your Songs, Skins, Rulesets, and settings). Play data uses a new format in alpha 2, so scores, replays, likes, listen counts, and the Music queue start fresh once; your old files stay untouched in place. If you deleted `portable.ini`, delete it again before launching.

Report problems in the bug reports forum on Discord: https://discord.gg/B6KPx22cFG

### Added

- OpenRT is open source under the MIT license, and every download carries a copy of it.
- Every download includes the license notices of the libraries and fonts in it.
- The README in the Windows and Linux downloads says what to keep and how to update.
- BMS and PMS songs, and osu!mania maps without a music file, in your song folders now play whole.
- The menus now check GitHub once a day for newer versions (sending only the app version; GitHub sees your IP as with any web request), and you can turn this off in Settings (Check for updates).
- Mania notes can now be colored by their place in the beat instead of by lane, either in Settings or per skin in the skin editor, where you can also customize the eight beat colors.
- A Mania long note you hold again after releasing it now lights up like any held note, and Settings lets you keep the released color or use a custom one, and choose the released long note color.
- OpenRT can now play osu!mania songs directly from osu!lazer without copying files: turn on "osu!lazer library" in Settings under Import. New, changed, and deleted songs update automatically in the menus.
- Packs with a different song per difficulty now give each difficulty its own audio, preview point, BPM, title, and artist, and list each song on the Music screen.
- For osu! packs imported before this update, import the .osz file again so each difficulty gets its own song.
- Added Official Rhythm Typer scoring with four judgment tiers (Perfect, Good, OK, and Miss) and optional speed-scaled overall difficulty, alongside a Song Select scoring switcher to toggle between Official Rhythm Typer and Rhythm Judge.
- Added a direct ruleset and overall difficulty preview picker with one-click reset on the Results screen.
- When the map server no longer works with your version of OpenRT, the game tells you and lets you open the update page. You stay signed in, your library keeps working, and waiting downloads resume after you update.
- Added the 4K+4K keymode for StepMania and Etterna doubles charts.
- Grouped Mania layouts with the same lane count (such as 7K+1 and 8K) under one tab on Song Select, with a tab menu to pick your layout and toggles to include maps from the other layouts.
- Added song folders now read .rtm, .ortm, and .osz archives in place alongside unpacked song folders.
- Get Maps now gives downloads a tab of their own (Ctrl+J), with controls to move waiting downloads up in the queue, retry failed downloads, fold finished downloads, or cancel all unfinished downloads after confirmation.
- Difficulty ratings are now calculated and saved for every playback speed from 0.50x to 2.00x in 0.05x steps, so switching playback speed shows exact ratings immediately.
- Typing sections in RhythmTyper now scale smoothly at every playback speed for official star ratings and performance points, including with custom overall difficulty.
- Playback speed can now be adjusted directly on Song Select from the header speed control, the scroll wheel, or the - and + (and keypad -/+) keys, with Shift for larger steps and one-click or Ctrl+0 reset to 1.00x.
- Song length, BPM, and ratings on Song Select now scale with the chosen speed and show the base length and BPM underneath while scaled.
- Added a Keep pitch setting under Audio to keep song pitch steady or let it rise and fall with playback speed across song previews, gameplay, the music player, and watched replays, and carried over the matching setting when importing from Rhythm Typer.
- Local scores on Song Select now filter to the chosen playback speed by default, with a toggle in the scores header to view All speeds ranked by Rhythm Score and labeled with each play's speed.
- When no plays are saved at the chosen speed, the scores panel offers a Show all speeds button to switch views right away.
- Added a menu on the RhythmTyper tab on Song Select to filter difficulties by key variation (30K, 31K, 40K, or 41K), defaulting to 30K, with toggles to show other variations alongside it and search support for each key count.
- Added a per-difficulty local audio offset saved across sessions, with controls on Song Select, on the pause menu, and with - and = before the first note.
- Added a live adjustment overlay during gameplay for Mania scroll speed and RhythmTyper approach time (F3/F4, hold Shift for finer steps) as well as per-difficulty local audio offset (including Alt+0/Ctrl+0 to reset).

### Changed

- Menus draw faster, most of all at high resolutions, because what is hidden behind something else is no longer drawn.
- The Window mode setting has two choices, Windowed and Fullscreen, and F11 or Alt+Enter switches between them.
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
- osu!mania scroll speed now follows BPM changes like osu!, and a new BPM point cancels any earlier speed change.
- Songs added earlier by dropping an .osz keep their old notes and speed.
- osu!mania sliders and spinners now play as long notes instead of single taps, matching osu!.
- RhythmTyper now shows MARVELOUS by default, as Mania does; Show marvelous turns it off in both modes, and a choice made before this version is not kept.
- RhythmTyper notes now follow their map: they have the volume it sets, are silent where it chooses no sound, and the end of a long note can have a sound, also in maps without sound files.
- Starting OpenRT while it is already running now brings up the open window, or highlights it in the taskbar, instead of opening a second copy.
- Play data is now saved in a new way, so your scores, replays, likes and listen counts start over once, along with the Music screen's shuffle, repeat, speed and queue. Your songs, skins, rulesets, keybinds and other settings are untouched, and the old files stay where they are.
- The scores of a map now stay when an update changes only its tempo, scroll speed, overall difficulty or offset.
- Replays now use a new format that stores all chart details, lane layouts, and timing windows needed to judge them again, and no longer saves your player name in the file.
- Replays from older versions of OpenRT can no longer be opened or imported, and their files are left untouched in your Replays folder.
- Plays made under newer or unrecognized judging rules now keep their saved results instead of being re-judged or overwritten.
- Difficulty and play ratings now recalculate automatically whenever rating rules or a difficulty's timing or overall difficulty change.
- Maps now keep the same difficulty rating and judging across layouts of the same lane count, and your chosen ruleset applies to all of them.
- Your rating and profile now combine all layouts of the same lane count by default, with a new setting to track each layout separately.
- Chart difficulties are recalculated in the background after this update.
- osu!mania maps with special style now load as 5K+1, 7K+1, 10K+2 and 14K+2; without it, 8-key maps load as 8K and 12, 14, 16 and 18 keys load as two halves, as in osu!mania.
- Charts with two halves now show a gap between the hands, and you can turn it off in Settings (Split playfield).
- While reading your song folders, Song Select now shows how many songs have been found and read, with about how many minutes are left when known, and Settings shows each song folder's counts too.
- Songs now appear and can be played while the rest are still being read, keeping your chosen song and place in the list, and reading pauses during play.
- The skin editor now notes on the Judgments, Sounds, and Hitsounds pages that OpenRT does not use those files yet.
- Settings labels, descriptions, and Profile progression wording are clearer, and non-working Snap colors and Settings-page debug options have been removed.
- When signed in, the top header shows the signed-in account name alongside any distinct local profile name, newly saved plays record the active display name without embedding it in replay files, and the Settings rail button uses a six-tooth gear icon.
- Song Select now hides the OD tile when the active scoring ruleset does not use overall difficulty (such as Rhythm Judge, Etterna, and fixed-window custom rulesets), expanding the remaining stat tiles across the bar.

### Removed

- There are no new downloads for Macs for now; support for Macs is planned.
- The skin editor no longer offers a scroll direction, which changed nothing in play; Upscroll in Settings decides it.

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
- "Add song folder" in Settings now opens the Windows folder picker reliably without freezing the game, and reports an error if the dialog cannot be opened.
- Replays of new plays now show the free typing box when you opened it right after a typing section.
- Replays of new plays now get the same judgments, combo and score as the play under every ruleset; with rules other than Rhythm Judge, a miss can show a moment later than before.
- A like, a listen count or a queue place no longer moves to another song with the same title and artist when a song or folder cannot be read, or the game is closed during loading.
- One song with unexpected contents no longer keeps all songs from appearing.
- In Mania, a long note you let go of is now gray in every lane, and holding it again no longer draws a white line down its middle.
- In Mania, a long note whose start your press missed, under a ruleset that counts such a press, no longer stays gray while you hold the key.
- Fixed very old osu!mania maps (format 4 and older) playing 24 ms early so they now match osu! timing.
- OpenRT no longer keeps an .osz file open after loading a chart's note sounds.
- A play on a Rhythm Typer map now stays in the scores of that map after OpenRT has converted it.
- When a map file is replaced while OpenRT runs, a play on it is now saved for the new version, not for the old one.
- In Mania, Receptor position and a keymode's own now move the hit line; at 85 % the setting leaves the line where the lane skin puts it.
- In Mania, Judgment position, size and offset, Hide perfect judgments and Show marvelous now work; MARVELOUS shows only with Show marvelous on.
- Storyboard visuals is now listed only for RhythmTyper, as Mania shows no storyboards yet.
- If a song's music file can no longer be read during a play, such as when its drive is disconnected, the play no longer freezes; OpenRT stops it, explains why, and lets you play again or go back to Song Select.
- RhythmTyper maps now play their own hit sound files for the notes that choose them, at your hit sound volume.
- Fixed BMS and PMS charts using #BASE 62 mixing up uppercase and lowercase tempo, stop, and long-note end entries.
- BMS and PMS charts with the VERY EASY judge now use OD 1.5 (looser than EASY) instead of NORMAL (OD 5.5).
- Most log lines about sound files now show only the file name instead of the full folder path, which often includes your computer's account name.
- Fixed OpenRT sometimes staying running in the background after closing the window.
- Scores saved before an update that reads a difficulty's notes differently now stay listed beside that difficulty, marked as from an earlier reading, with their original results kept and their replays playable on the notes they were made on.
- Dropping a song again under a different file name now updates the existing copy instead of leaving a duplicate, and updates that change only the audio or hitsounds now arrive in your library.
- Songs and charts that are too large to load are now skipped, so one song no longer leaves the library stuck loading and one chart no longer stops the other charts in its song from loading.
- In Mania, each hit now plays its hit sound once instead of twice, so hits are about 6 dB quieter; you may want to raise the hit sound volume.
- In Mania, songs with their own note sounds no longer play the game's hit sounds on top.
- In Mania, the combo break sound no longer repeats during a run of misses and now also works when you let go of a long note early.
- After a Mania play, the fade to the results keeps showing the lanes instead of flashing RhythmTyper's score display, and a watched replay keeps its look during the fade.
- The results screen now shows when a play could not be saved and lets you try saving again, keeping your score even if the replay cannot be saved.
- Finished plays are now saved even if you retry, leave, or close the game before the results screen appears.
- Song Select and the results screen now show when plays on a chart cannot be saved.
- A like that could not be saved is no longer shown as saved.
- Replays can now be watched when the Replays folder is a link to another drive.
- OpenRT now shows a message instead of closing if saving a song folder change or ruleset pin fails, such as on a full or read-only drive.
- A damaged song folder list no longer keeps OpenRT from starting, and a notice warns you when the list could not be read completely.
- Removing a song folder or resetting a keymode's overrides or keybinds in Settings can now be undone.
- Settings now shows when a song folder cannot be found, such as when its drive is disconnected.
- Notes of some StepMania and Etterna charts now come at the time Etterna plays them, mostly around stops and tempo changes.
- Your settings are no longer replaced by the defaults when another program is using their file while OpenRT starts.
- When another program is using the settings file while OpenRT saves, your changes are now kept and saved later, even after closing the game.
- OpenRT now tells you when your settings could not be opened or saved.
- In your own rulesets, a note you do not hit is always a miss, and the last judgment tier can no longer be removed.
- In your own rulesets, ghost taps and dropped holds no longer raise the score.
- With timed releases, a dropped hold counts as one combo break instead of two.
- Rulesets now count typing sections in RhythmTyper charts and no longer treat typed letters as hits or ghost taps.
- Removing the last grade or lamp from a ruleset no longer closes the game.
- Closing the window while editing a ruleset now asks about unsaved changes first.
- Song folders are now searched up to 16 levels deep instead of 4, and Settings shows how many folders inside were not read.
- After songs are read again, your chosen difficulty stays selected, even when a song has several difficulties with the same name.
- If reading your songs fails, your existing songs stay listed instead of disappearing.
- A file with an invalid date no longer keeps your other songs from loading.
- A search or sort change that finishes after you start a song no longer switches to another song or difficulty during play, during a replay, or on the results screen.
- The difficulty you played stays selected when you retry or return to Song Select.
- Large song libraries now use much less memory and no longer briefly freeze the game during play, when switching mode tabs, or when a search or library scan finishes.
- Large mode tabs show "Reading charts" while their list is prepared.
- Official star rating & pp is now listed only for RhythmTyper, as it has no effect in Mania.
- When headphones or speakers disconnect during a play, audio recovers automatically instead of freezing, and the pause menu explains why and lets you resume without sound.
- Headphones or speakers connected after OpenRT starts now work without a restart. The Music screen now says when no headphones or speakers are found instead of blaming the song's file.
- Fixed crashes, freezes, and blank cards caused by songs with extreme durations or very long and heavily decorated titles, artists, or difficulty names.
- RhythmTyper judgment colors now match the active scoring mode: official colors under official scoring and the 6-tier Mania colors under Rhythm Judge, while custom skin judgment colors still take precedence.
- The selected UI skin now persists across restarts and falls back to the default skin if a saved skin is missing.
- Menus now click when you open, close, choose, or switch something, with the mouse or the keyboard, at the Buttons volume in the settings, which had no effect before.
- Switching songs, difficulties, or speeds on Song Select no longer flickers the scores panel, shifts buttons or difficulty pills, or pops in cover art and titles; previous cover art now crossfades smoothly into the new one and status banners stay anchored at the bottom of the list.
- While updated scores are loading for a newly chosen song, difficulty, or speed, previous score rows can no longer be focused, navigated with the keyboard, or opened by mistake.
- Long mapper names on Song Select now shorten with an ellipsis so the difficulty count and language tags never overflow past the song header card.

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
