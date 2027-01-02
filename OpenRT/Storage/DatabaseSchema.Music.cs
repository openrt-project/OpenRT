namespace OpenRT.Storage
{
    internal sealed partial record DatabaseSchema
    {
        // Songs are keyed by BeatmapSet.SetKey in song_state and music_queue, never by map_sets.id, which a re-import
        // replaces, and for the same reason no foreign key ties these rows to map_sets. The title and artist find a song again
        // after its file or folder is renamed.
        internal const string MusicTablesSql = """
            CREATE TABLE song_state (
                song_key TEXT NOT NULL PRIMARY KEY,
                title TEXT NOT NULL DEFAULT '',
                artist TEXT NOT NULL DEFAULT '',
                liked_at_utc TEXT,
                listen_count INTEGER NOT NULL DEFAULT 0,
                last_listened_utc TEXT
            );

            CREATE TABLE music_queue (
                position INTEGER NOT NULL PRIMARY KEY,
                song_key TEXT NOT NULL
            );

            CREATE TABLE music_state (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                current_song_key TEXT,
                position_ms REAL NOT NULL DEFAULT 0,
                shuffle INTEGER NOT NULL DEFAULT 0,
                repeat_mode INTEGER NOT NULL DEFAULT 0,
                speed REAL NOT NULL DEFAULT 1.0
            );
            """;
    }
}
