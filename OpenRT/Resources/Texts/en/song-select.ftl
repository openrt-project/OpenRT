## Search box and order of the list

# Where: Song Select, inside the search box above the song list, while nothing is typed
# Means: tells the player that typing searches the list, and over how much
# Room: about 55 letters, one line
# $count: number of charts in the current mode, such as 3,550
song-select-search-box = { $count ->
    [one] Search { $count } charts, artists and mappers
   *[other] Search { $count } charts, artists and mappers
}

# Where: Song Select, at the right end of the search box
# Means: names the order the list is in now; the F3 key changes it
# Room: about 20 letters, one line; some looks show the word before the value in capitals
# $order: one of common-song-title, common-song-artist, common-song-length, song-select-order-maker, song-select-order-tempo, song-select-order-difficulty or song-select-order-newest
song-select-list-order = Sort  { $order }

# Where: Song Select, right end of the search box, as the value in song-select-list-order
# Means: the list is in alphabetical order by the person who made the chart
# Room: about 10 letters
song-select-order-maker = Mapper

# Where: Song Select, right end of the search box, as the value in song-select-list-order
# Means: the list runs from the slowest tempo to the fastest
# Room: about 10 letters
song-select-order-tempo = Bpm

# Where: Song Select, right end of the search box, as the value in song-select-list-order
# Means: the list runs from the easiest to the hardest, by the difficulty number shown on the rows
# Room: about 10 letters
song-select-order-difficulty = Rating

# Where: Song Select, right end of the search box, as the value in song-select-list-order
# Means: the songs that joined the collection last come first
# Room: about 12 letters
song-select-order-newest = DateAdded

# Where: Song Select, in place of the song list
# Means: the typed search finds nothing; the Esc key empties the search box
# Room: about 65 letters, one line
song-select-search-empty = No matches. Esc clears the search.

## Counts under the list

# Where: Song Select, bottom right corner, at the end of the row of key hints, while a search is typed
# Means: how many charts the search finds, out of all charts of the mode
# Room: about 25 letters, one line
# $found: a number, such as 12
# $total: a number, such as 3,550
song-select-search-count = { $found } of { $total }

# Where: Song Select, bottom right corner, at the end of the row of key hints, while no search is typed
# Means: how many charts the current mode holds; each difficulty of a song counts as one
# Room: about 25 letters, one line
# $count: a number, such as 3,550
song-select-library-count = { $count ->
    [one] { $count } difficulties
   *[other] { $count } difficulties
}

## Details of the chosen song

# Where: Song Select, large panel at the top left, where the title of a song normally stands
# Means: no chart is chosen, because the collection of this mode is empty
# Room: about 28 letters, one line, large type
song-select-details-empty = Nothing selected

# Where: Song Select, large panel at the top left, under song-select-details-empty
# Means: what the player has to do first, with an empty collection
# Room: about 55 letters, one line
song-select-details-advice = Add charts to start playing.

# Where: Song Select, large panel at the top left, a small tag after common-chart-author
# Means: how many difficulties the chosen song has in this mode
# Room: about 16 letters
# $count: a number, such as 4
song-select-difficulty-count = { $count ->
    [one] { $count } difficulty
   *[other] { $count } difficulties
}

# Where: heading of a small box under the details of a song
# Means: how many notes the chart has
# Room: about 18 letters
song-select-note-count = Notes

# Where: heading of a small box under the details of a song
# Means: overall difficulty, the number that sets how strict the timing is
# Room: about 18 letters
song-select-overall-difficulty = OD

# Where: heading of the rating box under the details of a song, in the typing mode
# Means: the game's own measure of how hard a chart is
# Room: about 18 letters
song-select-game-rating = Rhythm Rating

# Where: small tag on a song row and on a difficulty button, typing mode
# Means: short form of song-select-game-rating with its number
# Room: about 9 characters
# $rating: a number such as 24.37, or an ellipsis while it is being worked out
song-select-game-rating-short = RR { $rating }

# Where: heading of the rating box under the details of a song, typing mode, when the original rating is switched on
# Means: the typing game's original measure of how hard a chart is
# Room: about 18 letters
song-select-original-rating = Stars

# Where: Song Select, small line under the scaled length or tempo inside its box while a speed other than normal is chosen
# Means: shows the chart's original length or tempo at normal speed beside the speed-adjusted figure
# Room: about 14 letters, one line
# $value: a length such as 2:23, or a tempo such as 192
song-select-base-value = Base { $value }

# Where: heading of the timing offset box under the details of a song
# Means: the per-difficulty audio offset saved for the chosen difficulty, adjusted with the minus and plus buttons
# Room: about 18 letters
song-select-local-offset = Offset

## Rows of the list

# Where: Song Select, second line of the large row in the song list, in the looks that draw large rows
# Means: the artist of the song, then who made the chart; the line is cut with an ellipsis when too long
# Room: about 50 letters including both names, one line
# $artist: a name
# $mapper: a person's name
song-select-row-maker = { $artist }  ·  mapped by { $mapper }

# Where: Song Select, bottom line of the large row of the chosen song, in the look with a tall chosen row
# Means: three figures of the chart: how long it lasts, its tempo and how many notes it has
# Room: about 40 letters, one line
# $length: such as 3:07
# $bpm: a number, such as 174
# $notes: a number, such as 1,204
song-select-row-figures = { $length }   ·   { $bpm } BPM   ·   { $notes ->
    [one] { $notes } notes
   *[other] { $notes } notes
}

## While the charts load

# Where: Song Select, strip between the search box and the list, at its left, above a progress bar; also in the middle of the list while the charts of a mode are read
# Means: the game is loading the charts after it started
# Room: about 40 letters, one line
song-select-library-loading = Reading charts

# Where: Song Select, right end of the strip of song-select-library-loading
# Means: how many files are loaded, out of all
# Room: about 20 letters
# $done: a number, such as 250
# $total: a number, such as 1,830
song-select-library-progress = { $done } of { $total }

# Where: Song Select, left of the strip of song-select-library-loading, in its place
# Means: the game is reading the song in the named folder
# Room: about 40 letters, one line
# $folder: the folder's or file's name, at most 40 letters
song-select-library-reading-folder = Reading { $folder }

# Where: Song Select, right end of the strip of song-select-library-loading
# Means: the folders are still searched; how many songs were found so far
# Room: about 24 letters
# $count: a number, such as 1,200
song-select-library-found = { $count } found

# Where: Song Select, right end of the strip of song-select-library-loading
# Means: how many songs are read, out of all, and about how long the rest takes
# Room: about 36 letters
# $done: a number, such as 250
# $total: a number, such as 1,830
# $minutes: a whole number of minutes, such as 3
song-select-library-progress-left = { $done } of { $total }, about { $minutes } min left

# Where: Song Select with songs, bottom right, in place of song-select-library-count
# Means: folders are still searched for more songs; how many were found so far
# Room: about 40 letters, one line
# $count: a number, such as 1,200
song-select-library-reading-found = Searching: { $count } found

# Where: Song Select with songs, bottom right, in place of song-select-library-count
# Means: more songs are still being read; how many are done, out of all
# Room: about 40 letters, one line
# $done: a number, such as 250
# $total: a number, such as 1,830
song-select-library-reading = Reading { $done } of { $total }

# Where: Song Select with songs, bottom right, in place of song-select-library-count
# Means: as song-select-library-reading, with about how long the rest takes
# Room: about 50 letters, one line
# $done: a number, such as 250
# $total: a number, such as 1,830
# $minutes: a whole number of minutes, such as 3
song-select-library-reading-left = Reading { $done } of { $total }, about { $minutes } min left

# Where: Song Select, button at the right of the card that says the charts could not be loaded
# Means: shows more about what went wrong
# Room: about 10 letters, one line
song-select-show-load-fault = Details

## A mode without songs, also the first start

# Where: Song Select, large heading in the middle of the list area, under a plus sign
# Means: the collection holds nothing for the current mode; this is what a new player sees first
# Room: about 40 letters, one line, large type
# $mode: name of the mode, common-typing-mode or common-mode-keys, such as 4K
song-select-mode-empty = No { $mode } charts yet

# Where: Song Select, one line under song-select-mode-empty, above two buttons (common-open-folder, song-select-add-folder)
# Means: the two ways to get charts: drag files onto the window, or connect a folder of songs; .ortm files work in every mode; also drawn inside the empty song list
# Room: about 70 letters, one line; cut with an ellipsis when longer
# $format: a file ending, .osz for the key modes and .rtm for the typing mode
song-select-mode-empty-help = Drop { $format } or .ortm files here, or add a song folder.

# Where: Song Select, in place of song-select-mode-empty-help when the mode has songs and the layout in use shows none
# Means: another layout on the mode tab, or a switch there, brings the songs into the list
# Room: about 70 letters, one line; cut with an ellipsis when longer
song-select-layout-empty-help = No songs in this layout. Pick another or show more in the tab menu.

# Where: Song Select, in place of song-select-mode-empty-help when the typing mode has songs and the chosen keymode variation shows none
# Means: another variation on the typing mode tab, or a switch there, brings the songs into the list
# Room: about 70 letters, one line; cut with an ellipsis when longer
song-select-typing-variation-empty-help = No songs in this keymode. Pick another or show more in the tab menu.

# Where: Song Select, header at the top, on the typing mode tab when a non-default keymode variation filter is active
# Means: names the typing mode together with the keymode variations currently listed
# Room: about 28 letters, one line
# $mode: name of the typing mode, common-typing-mode
# $filter: selected keymode variations such as 40K, 30K + 31K, or song-select-typing-variations-all
song-select-typing-tab-filtered = { $mode } · { $filter }

# Where: Song Select, header at the top, as the filter value in song-select-typing-tab-filtered
# Means: every keymode variation of the typing mode is listed together
# Room: about 6 letters, one line
song-select-typing-variations-all = All

# Where: first or second button of an empty Song Select list
# Means: asks for a folder of songs on this computer, which then joins the collection; the settings row for the same is settings-new-song-folder
# Room: about 20 letters, one line
song-select-add-folder = Add song folder

# Where: Song Select, heading over an empty song list
# Means: no song has been added yet, whatever the mode
# Room: about 40 letters, one line
song-select-library-empty = Your library is empty

## Earlier results of the chosen chart

# Where: Song Select, heading of the panel at the bottom left
# Means: the panel lists the best results saved for the chosen chart
# Room: about 25 letters, one line; some looks show it in capitals
song-select-score-list = Scores

# Where: Song Select, small tag at the right of song-select-score-list, while there is no switch there
# Means: the results are the ones saved on this computer; there are no shared rankings
# Room: about 14 letters; some looks show it in capitals
song-select-scores-local = Offline

# Where: Song Select, right half of the speed switch in the Scores heading
# Means: lists plays from every speed together, ranked by Rhythm Score
# Room: about 14 letters, one line
song-select-scores-all-speeds = All speeds

# Where: Song Select, centre of the results panel
# Means: nothing has been saved for this chart
# Room: about 60 letters, one line
song-select-scores-empty = No plays yet

# Where: Song Select, centre of the results panel when no play is saved at the chosen speed
# Means: nothing has been saved for this chart at the speed currently selected
# Room: about 40 letters, one line
# $speed: a playback speed such as 1.00x or 1.25x
song-select-scores-empty-at-speed = No plays at { $speed } yet

# Where: Song Select, button under song-select-scores-empty-at-speed in the results panel
# Means: switches the results panel to list plays from every speed together
# Room: about 18 letters, one line
song-select-show-all-speeds = Show all speeds

# Where: Song Select, centre of the results panel, in place of song-select-scores-empty
# Means: the chosen chart can be played, but neither score nor replay of a play on it can be saved, because its file has a mistake
# Room: about 60 letters, one line
song-select-plays-unsavable = Plays on this chart can't be saved

# Where: Song Select, centre of the results panel
# Means: the saved results could not be loaded from disk
# Room: about 60 letters, one line
song-select-scores-unreadable = Scores unavailable

# Where: Song Select, small tag on a score row from an earlier way OpenRT read the chart file
# Means: this play was saved before a build read the chart's notes differently; its original result is kept
# Room: about 18 letters, one line
song-select-earlier-reading = Earlier reading
