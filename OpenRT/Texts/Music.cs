namespace OpenRT
{
    public static partial class Texts
    {
        /// <summary>The Music screen, its queue and lists (Resources/Texts/en/music.ftl).</summary>
        public static partial class Music
        {
            // ---------------------------------------------------------------- screen header

            /// <summary>
            /// Where: Music screen, top bar, right of the screen's name
            /// Means: how many songs the collection holds and how long they last together; this form is for totals of an hour and a half or more
            /// Room: about 60 letters, one line
            /// </summary>
            /// <param name="songs">such as 2 or 1,204</param>
            /// <param name="hours">rounded total length in hours, such as 2 or 86</param>
            public static partial string SongsTotalHours(int songs, int hours);

            /// <summary>
            /// Where: Music screen, top bar, right of the screen's name
            /// Means: the same line as music-songs-total-hours, for totals under an hour and a half
            /// Room: about 60 letters, one line
            /// </summary>
            /// <param name="songs">such as 1 or 14</param>
            /// <param name="minutes">rounded total length in minutes, from 1 to 90</param>
            public static partial string SongsTotalMinutes(int songs, int minutes);

            /// <summary>
            /// Where: Music screen, top bar, right of the screen's name
            /// Means: the collection is still being read from disk
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string SongsBusy();

            /// <summary>
            /// Where: Music screen, top bar right of the screen's name, and as the large heading in the middle of the list panel
            /// Means: there is not one song to list
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string LibraryEmpty();

            // ---------------------------------------------------------------- choosing what the list shows

            /// <summary>
            /// Where: Music screen, first of four tabs above the song list
            /// Means: lists every song that has audio
            /// Room: about 20 letters; the tab grows with its text and four tabs share one row
            /// </summary>
            public static partial string ShowWholeLibrary();

            /// <summary>
            /// Where: Music screen, second of the four tabs above the song list
            /// Means: lists only the songs the player marked with the heart button
            /// Room: about 20 letters; the tab grows with its text
            /// </summary>
            public static partial string ShowHeartedSongs();

            /// <summary>
            /// Where: Music screen, third of the four tabs above the song list
            /// Means: lists the songs with a saved play or a counted listen, the latest ones first unless another order is chosen
            /// Room: about 20 letters; the tab grows with its text
            /// </summary>
            public static partial string ShowListeningHistory();

            /// <summary>
            /// Where: Music screen, fourth of the four tabs above the song list
            /// Means: lists the same songs as music-show-listening-history, those with the highest number of plays and listens first
            /// Room: about 20 letters; the tab grows with its text
            /// </summary>
            public static partial string ShowFrequentSongs();

            // ---------------------------------------------------------------- search, order and random order

            /// <summary>
            /// Where: Music screen, grey text inside the empty search box above the list
            /// Means: what can be typed to narrow the list: titles, artist names and the names of the people who made the charts; the same search rules as Song Select
            /// Room: about 65 letters, one line
            /// </summary>
            public static partial string SearchBoxHint();

            /// <summary>
            /// Where: Music screen, button right of the sort button, with an icon of two crossing arrows
            /// Means: fills the list of songs that play next with every listed song in random order and turns random order on
            /// Room: about 20 letters; the button grows with its text and the search box gets narrower
            /// </summary>
            public static partial string PlayRandomOrder();

            /// <summary>
            /// Where: Music screen, text on the sort button above the list
            /// Means: the list is ordered by when a song was added to the game, latest first
            /// Room: about 14 letters; fixed button width
            /// </summary>
            public static partial string OrderDateAdded();

            /// <summary>
            /// Where: Music screen, text on the sort button above the list
            /// Means: the order of the tab music-show-listening-history: the song heard latest comes first
            /// Room: about 14 letters; fixed button width
            /// </summary>
            public static partial string OrderHeardRecently();

            /// <summary>
            /// Where: Music screen, text on the sort button above the list
            /// Means: the order of the tab music-show-frequent-songs: the highest number of plays and listens comes first
            /// Room: about 14 letters; fixed button width
            /// </summary>
            public static partial string OrderTimesHeard();

            // ---------------------------------------------------------------- column names

            /// <summary>
            /// Where: Music screen, column name above the song list, over the small labels that name the modes a song has charts for
            /// Means: which modes a song can be played in
            /// Room: about 16 letters, one line
            /// </summary>
            public static partial string ModesHeading();

            // ---------------------------------------------------------------- song list

            /// <summary>
            /// Where: Music screen, under the title of a song row and of a row in the list of songs that play next, in red, where the artist usually stands
            /// Means: the song's audio failed to open
            /// Room: about 50 letters, one line
            /// </summary>
            public static partial string RowAudioBroken();

            /// <summary>
            /// Where: Music screen, large heading in the middle of the empty list, while the search box is empty
            /// Means: the chosen tab has no songs; the line below says how it fills
            /// Room: about 50 letters, one line
            /// </summary>
            public static partial string ListEmpty();

            /// <summary>
            /// Where: Music screen, line under common-search-no-results in the middle of the list
            /// Means: the typed search fits no song; repeats what was typed
            /// Room: about 100 letters, one line; longer text is cut
            /// </summary>
            /// <param name="query">what the player typed, such as camellia</param>
            public static partial string SearchListEmpty(string query);

            /// <summary>
            /// Where: Music screen, line under music-list-empty
            /// Means: the tab music-show-hearted-songs has nothing in it; marking a song with the heart puts it there
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string HeartedListEmpty();

            /// <summary>
            /// Where: Music screen, line under music-list-empty on the first tab, and under music-library-empty when charts are installed but none has audio
            /// Means: only songs with an audio track are listed; chart packs without one are left out
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string LibraryNoAudio();

            /// <summary>
            /// Where: Music screen, line under music-list-empty on the third and fourth tab
            /// Means: songs get onto these two tabs by playing their charts or by hearing them on this screen
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string HistoryListEmpty();

            // ---------------------------------------------------------------- empty collection

            /// <summary>
            /// Where: Music screen, line under music-library-empty when no chart is installed
            /// Means: tells the player that adding content to the game also fills this screen
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string LibraryEmptyHint();

            /// <summary>
            /// Where: Music screen, button under music-library-empty-hint
            /// Means: opens the panel where songs are brought into the game
            /// Room: about 30 letters; the button grows with its text
            /// </summary>
            public static partial string AddSongs();

            /// <summary>
            /// Where: Music screen, line in the middle of the right panel while there are no songs, under music-player-idle
            /// Means: this panel will hold the current song and the list of songs that play next
            /// Room: about 65 letters, one line
            /// </summary>
            public static partial string PlayerEmptyHint();

            // ---------------------------------------------------------------- the current song

            /// <summary>
            /// Where: Music screen, large heading in the right panel
            /// Means: no song is chosen on this screen's player
            /// Room: about 35 letters, one line
            /// </summary>
            public static partial string PlayerIdle();

            /// <summary>
            /// Where: Music screen, line under music-player-idle when there are songs
            /// Means: how to start: choose one in the list, or use the round middle button of the player
            /// Room: about 65 letters, one line
            /// </summary>
            public static partial string PlayerIdleHint();

            /// <summary>
            /// Where: Music screen, in place of the title in the right panel and in a row of the list of songs that play next
            /// Means: the song is no longer installed, for example after its files were removed
            /// Room: about 22 letters in the right panel, which shows it large and does not cut it
            /// </summary>
            public static partial string SongGone();

            /// <summary>
            /// Where: Music screen, coloured button under the current song
            /// Means: leaves this screen and shows the song selected in Song Select; it does not start gameplay
            /// Room: about 30 letters; the button grows with its text
            /// </summary>
            public static partial string ShowInSongSelect();

            /// <summary>
            /// Where: Music screen, red outlined box where the bar of the song's progress usually is
            /// Means: the current song's audio failed to open and the player stays on this song
            /// Room: about 70 letters, one line; longer text is cut
            /// </summary>
            public static partial string AudioUnreadable();

            /// <summary>
            /// Where: Music screen, the same red box as music-audio-unreadable
            /// Means: the current song's audio failed to open and the player is moving on to another song by itself
            /// Room: about 70 letters, one line; longer text is cut
            /// </summary>
            public static partial string AudioUnreadableSkipping();

            /// <summary>
            /// Where: Music screen, the same red box as music-audio-unreadable
            /// Means: the computer has no headphones or speakers at the moment, so no song can be heard; the song itself is fine
            /// Room: about 70 letters, one line; longer text is cut
            /// </summary>
            public static partial string OutputMissing();

            /// <summary>
            /// Where: small rounded label under the current song on the Music screen
            /// Means: the song's tempo in beats per minute
            /// Room: about 8 letters
            /// </summary>
            /// <param name="bpm">a whole number, such as 174</param>
            public static partial string CurrentTempo(string bpm);

            // ---------------------------------------------------------------- the queue

            /// <summary>
            /// Where: Music screen, heading over the lower part of the right panel, and title of the toast shown after that list is emptied
            /// Means: the songs that play after the current one; the player can add, drag and remove them
            /// Room: about 20 letters; the number of songs and the button music-remove-queued-songs share the row
            /// </summary>
            public static partial string QueueHeading();

            /// <summary>
            /// Where: Music screen, small text button at the right end of the row of music-queue-heading
            /// Means: removes every song from the list of songs that play next; a notice then offers to bring them back
            /// Room: about 12 letters, one line
            /// </summary>
            public static partial string RemoveQueuedSongs();

            /// <summary>
            /// Where: Music screen, middle of the empty list of songs that play next
            /// Means: the current song starts over when it ends, because repeating one song is on
            /// Room: about 75 letters, one line
            /// </summary>
            public static partial string QueueEmptyRepeatOne();

            /// <summary>
            /// Where: Music screen, middle of the empty list of songs that play next
            /// Means: no song follows the current one, because the list it came from is at its end and repeating is off
            /// Room: about 75 letters, one line
            /// </summary>
            public static partial string QueueEmptyListEnds();

            /// <summary>
            /// Where: Music screen, middle of the empty list of songs that play next
            /// Means: random order is on, so what follows is chosen by chance
            /// Room: about 75 letters, one line
            /// </summary>
            public static partial string QueueEmptyShuffle();

            /// <summary>
            /// Where: Music screen, middle of the empty list of songs that play next
            /// Means: what follows is the entry under the current one in the list it was started from
            /// Room: about 75 letters, one line
            /// </summary>
            public static partial string QueueEmptyListOrder();

            // ---------------------------------------------------------------- notices

            /// <summary>
            /// Where: toast under music-queue-heading, with the button common-take-back-change and the key Ctrl+Z beside it
            /// Means: every song was removed from the list of songs that play next
            /// Room: free, wraps
            /// </summary>
            public static partial string QueueEmptied();
        }
    }
}
