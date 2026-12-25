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
    Unpacked osu!mania, StepMania, Etterna or BMS songs: add the folder in the game, under
    Settings, Import, Song folders.
    Rhythm Typer chart files (.rtm): put that folder's path into a file named library.json here,
    then restart the game:

      { "chartFolders": [ "D:/Charts" ] }

    On Linux a path looks like "/mnt/charts". If the game cannot open a folder window there, add
    unpacked songs in the same file, with "externalFolders" instead of "chartFolders".

What the game keeps in this folder
  openrt.db        your plays, likes and ratings (keep together with openrt.db-wal and
                   openrt.db-shm whenever they are present)
  Beatmaps/        your charts
  Replays/         saved replays
  Skins/           Rhythm Typer skins
  Storyboards/     storyboards for maps that do not carry their own
  Avatars/         profile pictures
  Rulesets/        your own rulesets
  Exports/         exported replays and other copies
  Screenshots/     F12 screenshots
  Logs/            openrt.log for this run, openrt.previous.log for the one before
  settings.json    your settings
  library.json     song folders you added
  Cache/           chart index, ratings and unpacked audio and art (rebuilt on start)

  Only Cache/ is safe to delete. Everything else above holds your plays, setup or charts.

Updating
  Unpack the new version over this folder to keep everything listed above. Or unpack it into a new
  folder and copy over everything listed above except Cache/. An older version may no longer open
  the folder after an update. If you deleted portable.ini before, delete it again after unpacking,
  because each download brings it back.

Moving or backing up
  Copy the whole folder. Everything the game needs travels with it.

Reporting a problem
  Report bugs in the bug reports forum on Discord: https://discord.gg/B6KPx22cFG
  Attach Logs/openrt.log, or Logs/openrt.previous.log if the game crashed and you started it again.

Windows SmartScreen
  The build is not code-signed, so Windows may warn on the first start. Choose "More info", then
  "Run anyway".
