OpenRT (portable)
=================

Run OpenRT.exe on Windows, or OpenRT on Linux. No installation is needed, and the game writes only
inside this folder.

Charts
  Drag Rhythm Typer chart files (.rtm), or a folder of them, onto the game window: they are copied
  into the Beatmaps folder and the first one is selected. Skins (.rts) dropped the same way go into
  the Skins folder. You can also put .rtm files in the Beatmaps folder yourself before starting the
  game. The first start indexes them in the background; later starts reuse the index.

  To play songs from another folder without copying them:
    Add the folder in the game, under Settings, Import, Song folders. It reads unpacked osu!mania,
    StepMania, Etterna, and BMS songs as well as .rtm, .ortm, and .osz archives in place.
    If the game cannot open a folder window there, put the folder's path into a file named
    library.json here, then restart the game:

      { "externalFolders": [ "D:/Songs" ] }

    On Linux a path looks like "/mnt/songs".

What the game keeps in this folder
  playdata.db      your plays, likes, song list and chart ratings (keep together with
                   playdata.db-wal and playdata.db-shm whenever they are present)
  playdata.db.before-schema-*.bak
                   a backup of playdata.db from before an update (not needed for playing)
  openrt.db, openrt.db-wal, openrt.db.before-schema-*.bak
                   the plays and likes of an earlier version, if you used one; this version
                   leaves them as they are
  Beatmaps/        your charts, and in Beatmaps/.downloads the maps that are still downloading
  downloads.json   the maps you downloaded in the game
  downloads.lock, downloads.json.bad
                   an empty file that lets one window download, and a copy kept when the list
                   could not be read
  openrt.lock      an empty file that keeps two copies of the game from running at once
  Replays/         saved replays for watching and exporting plays
  Skins/           Rhythm Typer (.rts) and OpenRT (.orts) skins, including skins edited in-game
  Storyboards/     standalone storyboards (.ortb) for maps that do not carry their own
  Avatars/         profile pictures
  Rulesets/        your own rulesets
  Exports/         exported replays and other copies
  Screenshots/     F12 screenshots
  Logs/            openrt.log for this run, openrt.previous.log for the one before
  settings.json    your settings
  library.json     song folders you added
  Cache/           unpacked audio and art, converted charts, and cover pictures of listed maps
                   (rebuilt when needed)

  Only Cache/ is safe to delete. Everything else above holds your plays, setup or charts.

Updating
  Close the game first. Unpack the new version somewhere else and open the folder that holds its
  README.txt. Copy everything in there over this folder (merge folders and replace files);
  everything listed above stays. Or keep that new folder and, before starting the game in it, copy
  everything listed above except Cache/ into it. An older version may no longer open the folder
  after an update. If you deleted portable.ini before, delete it again before starting the game,
  because each download brings it back.

Moving or backing up
  Close the game first, then copy the whole folder. Everything the game needs travels with it.

Sound that breaks up
  The game keeps little sound waiting for your sound device, so that a key press is heard soon. If
  the sound crackles or drops out, set the environment variable OPENRT_AUDIO_BUFFER_MS to the number
  of milliseconds to keep waiting, such as 40, and start the game again.

Reporting a problem
  Report bugs in the bug reports forum on Discord: https://discord.gg/B6KPx22cFG
  Attach Logs/openrt.log, or Logs/openrt.previous.log if the game crashed and you started it again.
  The forum is public; remove your name and folder paths from the log before posting.

Windows SmartScreen
  The build is not code-signed, so Windows may warn on the first start. Choose "More info", then
  "Run anyway".
