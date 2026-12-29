## Header and search

# Where: Get Maps screen, top bar, the screen's name; also the title of its notices
# Means: the screen that searches and downloads maps
# Room: about 20 letters, one line
get-maps-screen-name = Get Maps

# Where: Get Maps screen, inside the empty search box
# Means: typing here searches song titles, artists and who made the map
# Room: about 60 letters, one line
get-maps-search-box-hint = Search titles, artists, or charters

# Where: Get Maps screen, inside the empty search box, once the number of maps is known
# Means: the same as get-maps-search-box-hint, with how many maps there are to search
# Room: about 60 letters, one line
# $maps: such as 1 or 2,041
get-maps-search-all-hint = { $maps ->
    [one] Search { $maps } map by title, artist, or charter
   *[other] Search { $maps } maps by title, artist, or charter
}

## Order and filters

# Where: Get Maps screen, first of three order buttons under the search box
# Means: the maps added last come first
# Room: about 10 letters; the button grows with its text
get-maps-order-newest = Newest

# Where: Get Maps screen, right of the difficulty slider
# Means: the range does not limit anything
# Room: about 10 characters, equal-width letters
get-maps-range-any = Any

# Where: Get Maps screen, right of the difficulty slider
# Means: only difficulties of at least this value
# Room: about 10 characters, equal-width letters
# $low: a whole number, such as 12
get-maps-range-from = { $low }+

# Where: Get Maps screen, right of the difficulty slider
# Means: only difficulties of at most this value
# Room: about 10 characters, equal-width letters
# $high: a whole number, such as 40
get-maps-range-up-to = Up to { $high }

# Where: Get Maps screen, right of the difficulty slider
# Means: only difficulties between these two values
# Room: about 10 characters, equal-width letters
# $low: a whole number, such as 12
# $high: a whole number, such as 40
get-maps-range-between = { $low }–{ $high }

# Where: Get Maps screen, a box to tick in the filter row, or the first row of the filter list
# Means: hides the maps the player already has
# Room: about 22 letters, one line
get-maps-show-unowned-only = Hide maps in library

# Where: Get Maps screen, button that opens the list of further filters
# Means: shows the filters for length, language, game and explicit maps
# Room: about 10 letters, one line
get-maps-open-filters = Filters

# Where: Get Maps screen, right end of the filter row, only while a filter or a search is on
# Means: removes the search and the filters
# Room: about 10 letters, one line
get-maps-clear-filters = Clear all

# Where: Get Maps screen, value of the length filter
# Means: songs shorter than two minutes
# Room: about 16 letters, one line
get-maps-length-short = Under 2:00

# Where: Get Maps screen, value of the length filter
# Means: songs of two to four minutes
# Room: about 16 letters, one line
get-maps-length-medium = 2:00–4:00

# Where: Get Maps screen, value of the length filter
# Means: songs longer than four minutes
# Room: about 16 letters, one line
get-maps-length-long = Over 4:00

# Where: Get Maps screen, value of the length, language and game filters
# Means: the filter does not limit anything
# Room: about 8 letters, one line
get-maps-choice-any = Any

# Where: Get Maps screen, row of the filter list; also a label among the facts about a map at the right
# Means: the language a song is sung in
# Room: about 10 letters, one line
get-maps-language-filter = Language

# Where: Get Maps screen, value of the language filter
# Means: songs sung in English
# Room: about 16 letters, one line
get-maps-language-english = English

# Where: Get Maps screen, value of the language filter
# Means: songs sung in Japanese
# Room: about 16 letters, one line
get-maps-language-japanese = Japanese

# Where: Get Maps screen, value of the language filter
# Means: songs without singing
# Room: about 16 letters, one line
get-maps-language-instrumental = Instrumental

# Where: Get Maps screen, value of the language filter
# Means: songs in any other language
# Room: about 16 letters, one line
get-maps-language-other = Other

# Where: Get Maps screen, row of the filter list; also a label among the facts about a map at the right
# Means: the game a map was made for
# Room: about 10 letters, one line
get-maps-game-filter = Game

# Where: Get Maps screen, value of the game filter and among the facts about a map
# Means: the name of the other game whose maps have keys all over the keyboard
# Room: about 16 letters; a product name
get-maps-game-rhythm-typer = Rhythm Typer

# Where: Get Maps screen, value of the game filter and among the facts about a map
# Means: the name of the game osu!
# Room: about 16 letters; a product name
get-maps-game-osu = osu!

# Where: Get Maps screen, value of the game filter and among the facts about a map
# Means: the name of the map format BMS
# Room: about 16 letters; a product name
get-maps-game-bms = BMS

# Where: Get Maps screen, value of the game filter and among the facts about a map
# Means: the name of the map format PMS
# Room: about 16 letters; a product name
get-maps-game-pms = PMS

# Where: Get Maps screen, last row of the filter list, with a switch
# Means: whether maps with explicit words or pictures are listed
# Room: about 22 letters, one line
get-maps-show-explicit = Show explicit maps

# Where: Get Maps screen, small square mark beside a song title
# Means: the map is explicit
# Room: 1 letter
get-maps-explicit-mark = E

# Where: Get Maps screen, small label among the facts about a map at the right
# Means: the map is explicit
# Room: about 10 letters, one line
get-maps-explicit-content = Explicit

## Modes

# Where: Get Maps screen, first control of the filter row and first entry of its list
# Means: maps of every mode are listed
# Room: about 14 letters, one line
get-maps-mode-all = All modes

# Where: Get Maps screen, heading in the list of modes, above the key counts
# Means: the modes below are the Mania modes
# Room: about 10 letters, one line
get-maps-mania-heading = Mania

# Where: Get Maps screen, right of each mode in the list of modes
# Means: how many maps that mode has
# Room: about 12 letters, one line
# $maps: such as 1 or 2,041
get-maps-map-count = { $maps ->
    [one] { $maps } map
   *[other] { $maps } maps
}

## Maps

# Where: Get Maps screen, label on the picture of a map
# Means: the player already has this map
# Room: about 18 letters, one line
get-maps-map-owned = In library

# Where: Get Maps screen, button on a map and among the facts about it
# Means: downloads the map into the song library
# Room: about 12 letters, one line
get-maps-download-map = Download

# Where: Get Maps screen, button of a download or a page that failed
# Means: tries the same again
# Room: about 12 letters, one line
get-maps-try-again = Try again

# Where: Get Maps screen, size of a map or a download
# Means: a size in megabytes
# Room: about 10 characters
# $size: such as 6.2 or 15
get-maps-size-megabytes = { $size } MB

# Where: Get Maps screen, size of a large map or of the free space
# Means: a size in gigabytes
# Room: about 10 characters
# $size: such as 1.4 or 212
get-maps-size-gigabytes = { $size } GB

# Where: Get Maps screen, right of each difficulty among the facts about a map
# Means: how many notes the difficulty has
# Room: about 14 letters, one line
# $notes: such as 1 or 1,105
get-maps-note-count = { $notes ->
    [one] { $notes } note
   *[other] { $notes } notes
}

# Where: Get Maps screen, after the difficulties or names that fit
# Means: how many more there are and are not shown
# Room: about 8 characters
# $count: such as 3 or 1,200
get-maps-hidden-count = +{ $count }

# Where: Get Maps screen, label among the facts about a map at the right
# Means: what the song comes from, such as a game or an album
# Room: about 10 letters, one line
get-maps-release-fact = Source

# Where: Get Maps screen, label among the facts about a map at the right
# Means: who made the music
# Room: about 10 letters, one line
get-maps-music-fact = Artist

# Where: Get Maps screen, label among the facts about a map at the right
# Means: who made the map
# Room: about 10 letters, one line
get-maps-mapper-fact = Charter

# Where: Get Maps screen, label among the facts about a map at the right
# Means: who else has to be named for this map
# Room: about 10 letters, one line
get-maps-credits-fact = Credits

# Where: Get Maps screen, label among the facts about a map at the right
# Means: the day the map was added to the server
# Room: about 10 letters, one line
get-maps-added-fact = Added

# Where: Get Maps screen, heading above the list of maps
# Means: the column of who made each map
# Room: about 14 letters, one line
get-maps-mapper-column = Charter

# Where: Get Maps screen, heading above the list of maps
# Means: the column of the modes a map has
# Room: about 12 letters, one line
get-maps-mode-column = Modes

# Where: Get Maps screen, heading above the list of maps, above numbers set to the right
# Means: the column of how large each download is
# Room: about 8 letters, one line
get-maps-size-column = Size

## Downloads

# Where: Get Maps screen, in place of the download button and in the list of downloads
# Means: the download has not started yet, or waits before it goes on
# Room: about 12 letters, one line
get-maps-download-waiting = Waiting

# Where: Get Maps screen, in place of the download button and in the list of downloads
# Means: the download goes on when the internet connection is back
# Room: about 12 letters, one line
get-maps-download-offline = Offline

# Where: Get Maps screen, in place of the download button
# Means: the player stopped the download part of the way
# Room: about 12 letters with the number, one line
# $percent: common-percent-value, such as 40%
get-maps-paused-at = Paused { $percent }

# Where: Get Maps screen, in the list of downloads
# Means: the player stopped the download
# Room: about 22 letters, one line
get-maps-download-paused = Paused

# Where: Get Maps screen, in place of the download button and in the list of downloads
# Means: the files are here and are being put into the song library
# Room: about 12 letters, one line
get-maps-download-installing = Adding

# Where: Get Maps screen, second line of a download in the list
# Means: how much has arrived of how much
# Room: about 26 characters, one line
# $done: a size, such as 2.1 MB
# $total: a size, such as 6.2 MB
get-maps-download-progress = { $done } of { $total }

# Where: Get Maps screen, second line of a download in the list
# Means: the download failed; it can be tried again
# Room: about 26 letters, one line
get-maps-download-failed = Download failed

# Where: Get Maps screen, second line of a download in the list, or the heading over all that failed for this reason
# Means: the account has had as many downloads as a day allows; it can be tried again after midnight (UTC)
# Room: about 26 letters, one line
get-maps-download-daily-limit = Daily limit reached

# Where: Get Maps screen, second line of a download in the list
# Means: the download failed because the drive is full
# Room: about 26 letters, one line
get-maps-download-no-space = Drive is full

# Where: Get Maps screen, second line of a download in the list
# Means: this version of the game cannot read the map, or the server no longer works with it; a newer one may do
# Room: about 26 letters, one line
get-maps-download-too-new = Needs a newer OpenRT

# Where: Get Maps screen, second line of a download in the list
# Means: a file of the map has a name this computer cannot give a file
# Room: about 26 letters, one line
get-maps-download-bad-name = Unsupported file name

# Where: Get Maps screen, second line of a download in the list
# Means: the server does not offer the map any more
# Room: about 26 letters, one line
get-maps-download-withdrawn = No longer available

# Where: Get Maps screen, second line of a finished download in the list
# Means: nothing was added; the player's own copy of the map was left as it is
# Room: about 26 letters, one line
get-maps-download-kept-copy = Kept your own copy

# Where: Get Maps screen, second tab of the column at the right, and the label beside the Ctrl+J key
# Means: the maps being downloaded or just downloaded
# Room: about 14 letters, one line
get-maps-downloads-heading = Downloads

# Where: Get Maps screen, first tab of the column at the right, beside get-maps-downloads-heading
# Means: shows the facts about the marked map
# Room: about 8 letters, one line
get-maps-map-tab = Map

# Where: Get Maps screen, on the tab get-maps-downloads-heading, at its right end
# Means: how many downloads are not finished
# Room: about 12 letters, one line
# $count: such as 1 or 12
get-maps-downloads-left = { $count } left

# Where: Get Maps screen, on the tab get-maps-downloads-heading, in red
# Means: how many downloads failed
# Room: about 10 letters, one line
# $count: such as 1 or 12
get-maps-downloads-failed-count = { $count ->
    [one] { $count } failed
   *[other] { $count } failed
}

# Where: Get Maps screen, line under the list of downloads; also on the tab get-maps-downloads-heading when all are finished
# Means: how many downloads are finished
# Room: about 12 letters, one line
# $count: such as 1 or 12
get-maps-downloads-done-count = { $count ->
    [one] { $count } done
   *[other] { $count } done
}

# Where: Get Maps screen, above the list of downloads, over the size of all of them
# Means: how long the downloads still take, roughly
# Room: about 14 letters, one line
# $minutes: a whole number, at least 1
get-maps-time-left = { $minutes ->
    [one] About { $minutes } min
   *[other] About { $minutes } min
}

# Where: Get Maps screen, small button above the list of downloads
# Means: stops every download until it is resumed
# Room: about 14 letters, one line
get-maps-pause-all = Pause all

# Where: Get Maps screen, small button above the list of downloads
# Means: continues every stopped download
# Room: about 14 letters, one line
get-maps-resume-all = Resume all

# Where: Get Maps screen, small button above the list of downloads, right of get-maps-pause-all; also the button of get-maps-cancel-all-question that does it
# Means: takes every download that is not finished off the list
# Room: about 12 letters, one line
get-maps-cancel-all = Cancel all

# Where: Get Maps screen, small button beside get-maps-failed-heading, or above the list when every open download failed
# Means: tries every failed download again
# Room: about 16 letters, one line
get-maps-try-all-again = Try all again

# Where: Get Maps screen, heading in the list of downloads, with a number after it
# Means: the downloads below failed
# Room: about 14 letters, one line
get-maps-failed-heading = Failed

# Where: Get Maps screen, box over the arrow button of a waiting download; also the label beside the Ctrl+Home key
# Means: moves the download to the front, so that it starts before the others
# Room: about 18 letters, one line
get-maps-download-next = Download next

# Where: Get Maps screen, box over a button of a download; also the label beside the Enter key
# Means: stops this download until it is resumed
# Room: about 12 letters, one line
get-maps-pause-download = Pause

# Where: Get Maps screen, box over a button of a download; also the label beside the Enter key
# Means: continues this stopped download
# Room: about 12 letters, one line
get-maps-resume-download = Resume

# Where: Get Maps screen, box over a button of a download; also the label beside the Del key
# Means: takes this download off the list and deletes what has arrived
# Room: about 12 letters, one line
get-maps-cancel-download = Cancel

# Where: Get Maps screen, button in the line of the finished downloads
# Means: lists the finished downloads
# Room: about 7 letters, one line
get-maps-show-finished = Show

# Where: Get Maps screen, the same button as get-maps-show-finished, while they are listed
# Means: folds the finished downloads into one line again
# Room: about 7 letters, one line
get-maps-hide-finished = Hide

# Where: Get Maps screen, button in the line of the finished downloads, right of get-maps-show-finished
# Means: takes the finished downloads off the list; the maps stay
# Room: about 16 letters, one line
get-maps-clear-finished = Dismiss

# Where: Get Maps screen, heading of the question over the list of downloads, after a press on get-maps-cancel-all
# Means: asks whether all downloads that are not finished should really go
# Room: about 30 letters, one line
# $count: such as 1 or 40
get-maps-cancel-all-question = { $count ->
    [one] Cancel { $count } download?
   *[other] Cancel { $count } downloads?
}

# Where: Get Maps screen, under get-maps-cancel-all-question
# Means: what has arrived of these downloads is deleted, and the maps in the song library are not touched
# Room: about 45 letters a line, two lines
get-maps-cancel-all-detail = Unfinished downloads are deleted. Maps already in your library stay.

# Where: Get Maps screen, the button of get-maps-cancel-all-question that changes nothing; also the label beside the Esc key then
# Means: closes the question, and the downloads go on
# Room: about 18 letters, one line
get-maps-cancel-all-keep = Keep downloads

# Where: Get Maps screen, middle of the tab get-maps-downloads-heading while there are no downloads
# Means: nothing has been downloaded yet
# Room: about 24 letters, one line
get-maps-no-downloads-heading = No downloads yet

# Where: Get Maps screen, under get-maps-no-downloads-heading
# Means: what this tab is for
# Room: about 45 letters, one line
get-maps-no-downloads-hint = Maps you download show up here.

# Where: Get Maps screen, bottom right, with a size at its right
# Means: how much room is left on the drive the maps go to
# Room: about 18 letters, one line
get-maps-free-space = Free space

# Where: Get Maps screen, bottom right, under get-maps-free-space, with get-maps-left-of-allowance at its right
# Means: the account can download only so many maps a day; the box over it is get-maps-download-limit-tip
# Room: about 20 letters, one line
get-maps-download-limit = Daily download limit

# Where: Get Maps screen, bottom right, right of get-maps-download-limit
# Means: how many downloads are left today, of all that a day allows
# Room: about 31 characters with the longest numbers, equal-width letters
# $left: such as 0 or 1,150
# $allowance: such as 1,200
get-maps-left-of-allowance = { $left } of { $allowance } left

# Where: Get Maps screen, first line of the box over get-maps-download-limit, while the pointer or the focus is on it
# Means: how many maps the account can download each day
# Room: about 50 letters, one line
# $maps: such as 1 or 1,200
get-maps-download-limit-tip = { $maps ->
    [one] You can download { $maps } map a day
   *[other] You can download { $maps } maps a day
}

# Where: Get Maps screen, under get-maps-download-limit-tip in the same box
# Means: how many downloads the account has had today, and when the next day begins, in the player's time zone
# Room: about 65 letters a line, up to three lines
# $taken: such as 0 or 150; more than a day allows after the limit was lowered
# $time: a time of day, such as 8:00 PM or 20:00
get-maps-downloads-taken-tip = { $taken } downloaded today. Resets at { $time }.

## Choosing several

# Where: Get Maps screen, bar under the list while maps are chosen
# Means: how many maps are chosen and how large they are together
# Room: about 30 letters, one line
# $maps: such as 1 or 12
# $size: a size, such as 21 MB
get-maps-chosen-summary = { $maps ->
    [one] { $maps } map selected ({ $size })
   *[other] { $maps } maps selected ({ $size })
}

# Where: Get Maps screen, in the same bar, when the chosen maps do not fit on the drive
# Means: how much room is left, which is less than the chosen maps need
# Room: about 22 letters, one line
# $size: a size, such as 2 MB
get-maps-only-free = Only { $size } free

# Where: Get Maps screen, button in the bar under the list while maps are chosen
# Means: chooses every listed map that can be downloaded
# Room: about 18 letters, one line
# $maps: such as 14 or 50
get-maps-choose-all = Select all { $maps }

# Where: Get Maps screen, button in the bar under the list while maps are chosen
# Means: chooses nothing any more
# Room: about 10 letters, one line
get-maps-clear-chosen = Deselect

# Where: Get Maps screen, main button in the bar under the list while maps are chosen
# Means: downloads all chosen maps
# Room: about 22 letters, one line
# $maps: such as 1 or 12
get-maps-download-chosen = { $maps ->
    [one] Download { $maps } map
   *[other] Download { $maps } maps
}

## States

# Where: Get Maps screen, heading above maps with similar names
# Means: nothing matched the search, and these names are spelled like it
# Room: about 30 letters, one line
get-maps-close-matches-heading = Close matches

# Where: Get Maps screen, line above the heading of the similar maps
# Means: the search found no map
# Room: about 60 letters; cut with an ellipsis when the search is long
# $query: what the player typed
get-maps-nothing-found-for = No exact matches for "{ $query }".

# Where: Get Maps screen, small line under common-search-no-results in the middle of the list
# Means: another word or fewer filters may find maps
# Room: about 50 letters, one line
get-maps-nothing-found-hint = Try a different search or fewer filters.

# Where: Get Maps screen, button in the middle of an empty list
# Means: removes the search and the filters
# Room: about 30 letters, one line
get-maps-clear-everything = Clear search and filters

# Where: Get Maps screen, large heading in the middle of an empty list
# Means: every map that fits is one the player already has, and those are hidden
# Room: about 30 letters, one line
get-maps-all-owned-heading = You have all matching maps

# Where: Get Maps screen, small line under get-maps-all-owned-heading
# Means: the player has every map that fits the search and filters
# Room: about 60 letters, one line
get-maps-all-owned-hint = Every matching map is already in your library.

# Where: Get Maps screen, button under get-maps-all-owned-hint
# Means: lists the maps the player has as well
# Room: about 20 letters, one line
get-maps-show-owned = Show all maps

# Where: Get Maps screen, large heading in the middle of the screen, or a warning line above the list
# Means: the map server is not open at the moment
# Room: about 40 letters, one line
get-maps-server-closed-heading = Map downloads are closed right now

# Where: Get Maps screen, small line under get-maps-server-closed-heading
# Means: it may be open later
# Room: about 60 letters, one line
get-maps-server-closed-hint = Check back later when downloads reopen.

# Where: Get Maps screen, large heading in the middle of the screen
# Means: the computer is not connected to the internet
# Room: about 40 letters, one line
get-maps-offline-heading = You are offline

# Where: Get Maps screen, small line under get-maps-offline-heading
# Means: the connection is what to look at
# Room: about 60 letters, one line
get-maps-offline-hint = Check your internet connection and try again.

# Where: Get Maps screen, large heading in the middle of the screen, or a warning line above the list
# Means: the computer is connected, but the map server gave no usable answer
# Room: about 40 letters, one line
get-maps-unreachable-heading = Could not reach the map server

# Where: Get Maps screen, small line under get-maps-unreachable-heading
# Means: it may work later
# Room: about 60 letters, one line
get-maps-unreachable-hint = The server did not respond properly. Try again later.

# Where: Get Maps screen, second small line when the server cannot be used
# Means: songs already on the computer are not affected
# Room: about 60 letters, one line
get-maps-own-maps-unaffected = Your library is unaffected and ready to play.

# Where: Get Maps screen, second button when the server cannot be used
# Means: goes to the screen where a song of the library is chosen
# Room: about 20 letters, one line
get-maps-play-own-maps = Go to Song Select

# Where: Get Maps screen, warning line above the list
# Means: the map server asked the game to wait; the list goes on by itself
# Room: about 70 letters, one line
get-maps-server-busy = The server is busy. The list will continue loading on its own.

# Where: Get Maps screen, large heading in the middle of an empty list
# Means: maps the player lacks may still come; the ones looked at so far are all in the library
# Room: about 30 letters, one line
get-maps-owned-so-far-heading = All checked maps in library

# Where: Get Maps screen, small line under get-maps-owned-so-far-heading
# Means: only part of the list has been searched for a map the player does not have
# Room: about 60 letters, one line
get-maps-owned-so-far-hint = Only the first part was checked; there may be more.

# Where: Get Maps screen, button under get-maps-owned-so-far-hint
# Means: searches further down the list for maps the player does not have
# Room: about 20 letters, one line
get-maps-look-further = Check more

# Where: Get Maps screen, warning line above the list, with a button at its right
# Means: the connection broke; downloads continue by themselves once it is back
# Room: about 70 letters, one line
get-maps-connection-lost = Connection lost. Downloads resume once you are back online.

# Where: Get Maps screen, warning line above the list, with two buttons at its right
# Means: downloads failed because the drive is full
# Room: about 60 letters, one line
get-maps-drive-full = Your drive is full. Free up some space and try again.

# Where: Get Maps screen, warning line above the list, with two buttons at its right
# Means: the maps folder takes no file
# Room: about 70 letters, one line
get-maps-cannot-save = Cannot save to the download folder. Check the folder and try again.

# Where: Get Maps screen, warning line above the list, with a button at its right
# Means: another window of the game is downloading, so this one downloads nothing
# Room: about 70 letters, one line
get-maps-another-window = Another OpenRT window is downloading. Close it and try again.

# Where: Get Maps screen, warning line above the list, with a button at its right
# Means: the server gives no downloads at the moment; searching may still work
# Room: about 60 letters, one line
get-maps-downloads-closed = Downloads are closed right now. Searching may still work.

# Where: Get Maps screen, warning line above the list, with a button at its right
# Means: the account has had as many downloads as a day allows; more work after midnight (UTC)
# Room: about 60 letters, one line
get-maps-daily-limit = Today's downloads are used up. Try again after 00:00 UTC.

# Where: Get Maps screen, line above the list, with a button at its right; good news, not a warning
# Means: there are downloads left again; the ones refused by get-maps-daily-limit wait for a press on the button
# Room: about 60 letters, one line
get-maps-refused-downloads-ready = You can download again. Retry downloads that hit the limit.

## Notices and key hints

# Where: notice after a press to hear part of a song
# Means: hearing a song needs the internet connection
# Room: about 40 letters, one line
get-maps-preview-offline = No connection for song previews.

# Where: notice after a press to hear part of a song
# Means: the part of the song could not be fetched or played
# Room: about 40 letters, one line
get-maps-preview-failed = Could not play preview.

# Where: notice after a press to hear part of a song
# Means: the account has heard as many parts of songs as a day allows
# Room: about 40 letters, one line
get-maps-preview-daily-limit = No more previews today.

# Where: notice after a press to play a map
# Means: the map is not in the song library after all
# Room: about 40 letters, one line
get-maps-map-missing = This map is no longer in your library.

# Where: row of key hints at the bottom, after the Enter key cap
# Means: the key downloads the marked map, or plays one the player has
# Room: about 20 letters, one line
get-maps-download-or-play-hint = Download or play

# Where: row of key hints at the bottom, after the Space key cap
# Means: the key plays or stops part of the marked map's song
# Room: about 14 letters, one line
get-maps-preview-hint = Preview

# Where: row of key hints at the bottom, after the Shift+Enter key cap
# Means: the key chooses the marked map to download it together with others
# Room: about 14 letters, one line
get-maps-choose-hint = Select

# Where: row of key hints at the bottom, after the Ctrl+Enter key cap; only while maps are chosen
# Means: the key downloads all chosen maps
# Room: about 18 letters, one line
get-maps-download-chosen-hint = Download selected

# Where: row of key hints at the bottom, after the left and right arrow keys, while the downloads have the focus
# Means: the keys go from one button to the next
# Room: about 10 letters, one line
get-maps-buttons-hint = Buttons

# Where: row of key hints at the bottom, after the Esc key cap, while the downloads have the focus
# Means: the key goes back to the list of maps
# Room: about 8 letters, one line
get-maps-maps-hint = Maps
