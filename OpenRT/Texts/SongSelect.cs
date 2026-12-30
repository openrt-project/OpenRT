namespace OpenRT
{
    public static partial class Texts
    {
        /// <summary>Song Select: the search box, the list, the details and the saved results (Resources/Texts/en/song-select.ftl).</summary>
        public static partial class SongSelect
        {
            // ---------------------------------------------------------------- search box and order of the list

            /// <summary>
            /// Where: Song Select, inside the search box above the song list, while nothing is typed
            /// Means: tells the player that typing searches the list, and over how much
            /// Room: about 55 letters, one line
            /// </summary>
            /// <param name="count">number of charts in the current mode, such as 3,550</param>
            public static partial string SearchBox(int count);

            /// <summary>
            /// Where: Song Select, at the right end of the search box
            /// Means: names the order the list is in now; the F3 key changes it
            /// Room: about 20 letters, one line; some looks show the word before the value in capitals
            /// </summary>
            /// <param name="order">one of common-song-title, common-song-artist, common-song-length, song-select-order-maker, song-select-order-tempo, song-select-order-difficulty or song-select-order-newest</param>
            public static partial string ListOrder(string order);

            /// <summary>
            /// Where: Song Select, right end of the search box, as the value in song-select-list-order
            /// Means: the list is in alphabetical order by the person who made the chart
            /// Room: about 10 letters
            /// </summary>
            public static partial string OrderMaker();

            /// <summary>
            /// Where: Song Select, right end of the search box, as the value in song-select-list-order
            /// Means: the list runs from the slowest tempo to the fastest
            /// Room: about 10 letters
            /// </summary>
            public static partial string OrderTempo();

            /// <summary>
            /// Where: Song Select, right end of the search box, as the value in song-select-list-order
            /// Means: the list runs from the easiest to the hardest, by the difficulty number shown on the rows
            /// Room: about 10 letters
            /// </summary>
            public static partial string OrderDifficulty();

            /// <summary>
            /// Where: Song Select, right end of the search box, as the value in song-select-list-order
            /// Means: the songs that joined the collection last come first
            /// Room: about 12 letters
            /// </summary>
            public static partial string OrderNewest();

            /// <summary>
            /// Where: Song Select, in place of the song list
            /// Means: the typed search finds nothing; the Esc key empties the search box
            /// Room: about 65 letters, one line
            /// </summary>
            public static partial string SearchEmpty();

            // ---------------------------------------------------------------- counts under the list

            /// <summary>
            /// Where: Song Select, bottom right corner, at the end of the row of key hints, while a search is typed
            /// Means: how many charts the search finds, out of all charts of the mode
            /// Room: about 25 letters, one line
            /// </summary>
            /// <param name="found">a number, such as 12</param>
            /// <param name="total">a number, such as 3,550</param>
            public static partial string SearchCount(int found, int total);

            /// <summary>
            /// Where: Song Select, bottom right corner, at the end of the row of key hints, while no search is typed
            /// Means: how many charts the current mode holds; each difficulty of a song counts as one
            /// Room: about 25 letters, one line
            /// </summary>
            /// <param name="count">a number, such as 3,550</param>
            public static partial string LibraryCount(int count);

            // ---------------------------------------------------------------- details of the chosen song

            /// <summary>
            /// Where: Song Select, large panel at the top left, where the title of a song normally stands
            /// Means: no chart is chosen, because the collection of this mode is empty
            /// Room: about 28 letters, one line, large type
            /// </summary>
            public static partial string DetailsEmpty();

            /// <summary>
            /// Where: Song Select, large panel at the top left, under song-select-details-empty
            /// Means: what the player has to do first, with an empty collection
            /// Room: about 55 letters, one line
            /// </summary>
            public static partial string DetailsAdvice();

            /// <summary>
            /// Where: Song Select, large panel at the top left, a small tag after common-chart-author
            /// Means: how many difficulties the chosen song has in this mode
            /// Room: about 16 letters
            /// </summary>
            /// <param name="count">a number, such as 4</param>
            public static partial string DifficultyCount(int count);

            /// <summary>
            /// Where: heading of a small box under the details of a song
            /// Means: how many notes the chart has
            /// Room: about 18 letters
            /// </summary>
            public static partial string NoteCount();

            /// <summary>
            /// Where: heading of a small box under the details of a song
            /// Means: overall difficulty, the number that sets how strict the timing is
            /// Room: about 18 letters
            /// </summary>
            public static partial string OverallDifficulty();

            /// <summary>
            /// Where: heading of the rating box under the details of a song, in the typing mode
            /// Means: the game's own measure of how hard a chart is
            /// Room: about 18 letters
            /// </summary>
            public static partial string GameRating();

            /// <summary>
            /// Where: small tag on a song row and on a difficulty button, typing mode
            /// Means: short form of song-select-game-rating with its number
            /// Room: about 9 characters
            /// </summary>
            /// <param name="rating">a number such as 24.37, or an ellipsis while it is being worked out</param>
            public static partial string GameRatingShort(string rating);

            /// <summary>
            /// Where: heading of the rating box under the details of a song, typing mode, when the original rating is switched on
            /// Means: the typing game's original measure of how hard a chart is
            /// Room: about 18 letters
            /// </summary>
            public static partial string OriginalRating();

            /// <summary>
            /// Where: Song Select, small line under the scaled length or tempo inside its box while a speed other than normal is chosen
            /// Means: shows the chart's original length or tempo at normal speed beside the speed-adjusted figure
            /// Room: about 14 letters, one line
            /// </summary>
            /// <param name="value">a length such as 2:23, or a tempo such as 192</param>
            public static partial string BaseValue(string value);

            /// <summary>
            /// Where: heading of the timing offset box under the details of a song
            /// Means: the per-difficulty audio offset saved for the chosen difficulty, adjusted with the minus and plus buttons
            /// Room: about 18 letters
            /// </summary>
            public static partial string LocalOffset();

            // ---------------------------------------------------------------- rows of the list

            /// <summary>
            /// Where: Song Select, second line of the large row in the song list, in the looks that draw large rows
            /// Means: the artist of the song, then who made the chart; the line is cut with an ellipsis when too long
            /// Room: about 50 letters including both names, one line
            /// </summary>
            /// <param name="artist">a name</param>
            /// <param name="mapper">a person's name</param>
            public static partial string RowMaker(string artist, string mapper);

            /// <summary>
            /// Where: Song Select, bottom line of the large row of the chosen song, in the look with a tall chosen row
            /// Means: three figures of the chart: how long it lasts, its tempo and how many notes it has
            /// Room: about 40 letters, one line
            /// </summary>
            /// <param name="length">such as 3:07</param>
            /// <param name="bpm">a number, such as 174</param>
            /// <param name="notes">a number, such as 1,204</param>
            public static partial string RowFigures(string length, string bpm, int notes);

            // ---------------------------------------------------------------- while the charts load

            /// <summary>
            /// Where: Song Select, strip between the search box and the list, at its left, above a progress bar; also in the middle of the list while the charts of a mode are read
            /// Means: the game is loading the charts after it started
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string LibraryLoading();

            /// <summary>
            /// Where: Song Select, right end of the strip of song-select-library-loading
            /// Means: how many files are loaded, out of all
            /// Room: about 20 letters
            /// </summary>
            /// <param name="done">a number, such as 250</param>
            /// <param name="total">a number, such as 1,830</param>
            public static partial string LibraryProgress(int done, int total);

            /// <summary>
            /// Where: Song Select, left of the strip of song-select-library-loading, in its place
            /// Means: the game is reading the song in the named folder
            /// Room: about 40 letters, one line
            /// </summary>
            /// <param name="folder">the folder's or file's name, at most 40 letters</param>
            public static partial string LibraryReadingFolder(string folder);

            /// <summary>
            /// Where: Song Select, right end of the strip of song-select-library-loading
            /// Means: the folders are still searched; how many songs were found so far
            /// Room: about 24 letters
            /// </summary>
            /// <param name="count">a number, such as 1,200</param>
            public static partial string LibraryFound(int count);

            /// <summary>
            /// Where: Song Select, right end of the strip of song-select-library-loading
            /// Means: how many songs are read, out of all, and about how long the rest takes
            /// Room: about 36 letters
            /// </summary>
            /// <param name="done">a number, such as 250</param>
            /// <param name="total">a number, such as 1,830</param>
            /// <param name="minutes">a whole number of minutes, such as 3</param>
            public static partial string LibraryProgressLeft(int done, int total, int minutes);

            /// <summary>
            /// Where: Song Select with songs, bottom right, in place of song-select-library-count
            /// Means: folders are still searched for more songs; how many were found so far
            /// Room: about 40 letters, one line
            /// </summary>
            /// <param name="count">a number, such as 1,200</param>
            public static partial string LibraryReadingFound(int count);

            /// <summary>
            /// Where: Song Select with songs, bottom right, in place of song-select-library-count
            /// Means: more songs are still being read; how many are done, out of all
            /// Room: about 40 letters, one line
            /// </summary>
            /// <param name="done">a number, such as 250</param>
            /// <param name="total">a number, such as 1,830</param>
            public static partial string LibraryReading(int done, int total);

            /// <summary>
            /// Where: Song Select with songs, bottom right, in place of song-select-library-count
            /// Means: as song-select-library-reading, with about how long the rest takes
            /// Room: about 50 letters, one line
            /// </summary>
            /// <param name="done">a number, such as 250</param>
            /// <param name="total">a number, such as 1,830</param>
            /// <param name="minutes">a whole number of minutes, such as 3</param>
            public static partial string LibraryReadingLeft(int done, int total, int minutes);

            /// <summary>
            /// Where: Song Select, button at the right of the card that says the charts could not be loaded
            /// Means: shows more about what went wrong
            /// Room: about 10 letters, one line
            /// </summary>
            public static partial string ShowLoadFault();

            // ---------------------------------------------------------------- a mode without songs, also the first start

            /// <summary>
            /// Where: Song Select, large heading in the middle of the list area, under a plus sign
            /// Means: the collection holds nothing for the current mode; this is what a new player sees first
            /// Room: about 40 letters, one line, large type
            /// </summary>
            /// <param name="mode">name of the mode, common-typing-mode or common-mode-keys, such as 4K</param>
            public static partial string ModeEmpty(string mode);

            /// <summary>
            /// Where: Song Select, one line under song-select-mode-empty, above two buttons (common-open-folder, song-select-add-folder)
            /// Means: the two ways to get charts: drag files onto the window, or connect a folder of songs; .ortm files work in every mode; also drawn inside the empty song list
            /// Room: about 70 letters, one line; cut with an ellipsis when longer
            /// </summary>
            /// <param name="format">a file ending, .osz for the key modes and .rtm for the typing mode</param>
            public static partial string ModeEmptyHelp(string format);

            /// <summary>
            /// Where: Song Select, in place of song-select-mode-empty-help when the mode has songs and the layout in use shows none
            /// Means: another layout on the mode tab, or a switch there, brings the songs into the list
            /// Room: about 70 letters, one line; cut with an ellipsis when longer
            /// </summary>
            public static partial string LayoutEmptyHelp();

            /// <summary>
            /// Where: Song Select, in place of song-select-mode-empty-help when the typing mode has songs and the chosen keymode variation shows none
            /// Means: another variation on the typing mode tab, or a switch there, brings the songs into the list
            /// Room: about 70 letters, one line; cut with an ellipsis when longer
            /// </summary>
            public static partial string TypingVariationEmptyHelp();

            /// <summary>
            /// Where: Song Select, header at the top, on the typing mode tab when a non-default keymode variation filter is active
            /// Means: names the typing mode together with the keymode variations currently listed
            /// Room: about 28 letters, one line
            /// </summary>
            /// <param name="mode">name of the typing mode, common-typing-mode</param>
            /// <param name="filter">selected keymode variations such as 40K, 30K + 31K, or song-select-typing-variations-all</param>
            public static partial string TypingTabFiltered(string mode, string filter);

            /// <summary>
            /// Where: Song Select, header at the top, as the filter value in song-select-typing-tab-filtered
            /// Means: every keymode variation of the typing mode is listed together
            /// Room: about 6 letters, one line
            /// </summary>
            public static partial string TypingVariationsAll();

            /// <summary>
            /// Where: first or second button of an empty Song Select list
            /// Means: asks for a folder of songs on this computer, which then joins the collection; the settings row for the same is settings-new-song-folder
            /// Room: about 20 letters, one line
            /// </summary>
            public static partial string AddFolder();

            /// <summary>
            /// Where: Song Select, heading over an empty song list
            /// Means: no song has been added yet, whatever the mode
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string LibraryEmpty();

            // ---------------------------------------------------------------- earlier results of the chosen chart

            /// <summary>
            /// Where: Song Select, heading of the panel at the bottom left
            /// Means: the panel lists the best results saved for the chosen chart
            /// Room: about 25 letters, one line; some looks show it in capitals
            /// </summary>
            public static partial string ScoreList();

            /// <summary>
            /// Where: Song Select, small tag at the right of song-select-score-list, while there is no switch there
            /// Means: the results are the ones saved on this computer; there are no shared rankings
            /// Room: about 14 letters; some looks show it in capitals
            /// </summary>
            public static partial string ScoresLocal();

            /// <summary>
            /// Where: Song Select, right half of the speed switch in the Scores heading
            /// Means: lists plays from every speed together, ranked by Rhythm Score
            /// Room: about 14 letters, one line
            /// </summary>
            public static partial string ScoresAllSpeeds();

            /// <summary>
            /// Where: Song Select, centre of the results panel
            /// Means: nothing has been saved for this chart
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string ScoresEmpty();

            /// <summary>
            /// Where: Song Select, centre of the results panel when no play is saved at the chosen speed
            /// Means: nothing has been saved for this chart at the speed currently selected
            /// Room: about 40 letters, one line
            /// </summary>
            /// <param name="speed">a playback speed such as 1.00x or 1.25x</param>
            public static partial string ScoresEmptyAtSpeed(string speed);

            /// <summary>
            /// Where: Song Select, button under song-select-scores-empty-at-speed in the results panel
            /// Means: switches the results panel to list plays from every speed together
            /// Room: about 18 letters, one line
            /// </summary>
            public static partial string ShowAllSpeeds();

            /// <summary>
            /// Where: Song Select, centre of the results panel, in place of song-select-scores-empty
            /// Means: the chosen chart can be played, but neither score nor replay of a play on it can be saved, because its file has a mistake
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string PlaysUnsavable();

            /// <summary>
            /// Where: Song Select, centre of the results panel
            /// Means: the saved results could not be loaded from disk
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string ScoresUnreadable();

            /// <summary>
            /// Where: Song Select, small tag on a score row from an earlier way OpenRT read the chart file
            /// Means: this play was saved before a build read the chart's notes differently; its original result is kept
            /// Room: about 18 letters, one line
            /// </summary>
            public static partial string EarlierReading();
        }
    }
}
