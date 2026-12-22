OpenRT (portable)
=================

Run OpenRT.exe. No installation is needed, and the game writes only inside this folder.

Charts
  Drag Rhythm Typer chart files (.rtm), or a folder of them, onto the game window: they are copied
  into the Beatmaps folder and the first one is selected. Skins (.rts) dropped the same way go into
  the Skins folder. You can also put .rtm files in the Beatmaps folder yourself before starting the
  game. The first start indexes them in the background; later starts reuse the index.

  To read charts from another folder as well (a synced drive folder, for example), create a file
  named library.json here with that folder's path, then restart the game:

    { "chartFolders": [ "D:\\Charts" ] }

What the game keeps in this folder
  Beatmaps\        your charts
  Cache\           chart index, ratings and unpacked audio and art (safe to delete; rebuilt on start)
  Skins\           Rhythm Typer skins
  Screenshots\     F12 screenshots
  Logs\            openrt.log for this run, openrt.previous.log for the one before
  settings.json    your settings

Moving or backing up
  Copy the whole folder. Everything the game needs travels with it.

Windows SmartScreen
  The build is not code-signed, so Windows may warn on the first start. Choose "More info", then
  "Run anyway".
