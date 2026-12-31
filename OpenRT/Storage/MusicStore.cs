using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Data.Sqlite;
using OpenRT.Audio;
using OpenRT.Beatmaps;

namespace OpenRT.Storage
{
    /// <summary>
    /// A song as the music tables name it: its set key (<see cref="BeatmapSet.SetKey"/>), with the title and artist that find
    /// it again after a rename. A song the library no longer lists may have an empty title and artist; saving it keeps the
    /// names stored before.
    /// </summary>
    public sealed record SongRef(string Key, string Title, string Artist)
    {
        /// <summary>The song of <paramref name="difficulty"/>, or the set's own without one.</summary>
        public static SongRef Of(BeatmapSet set, BeatmapDifficulty? difficulty = null)
        {
            ArgumentNullException.ThrowIfNull(set);
            // meta.json can hold an explicit null, which the title and artist columns refuse.
            return new SongRef(set.SongKeyOf(difficulty), set.TitleOf(difficulty) ?? "", set.ArtistOf(difficulty) ?? "");
        }
    }

    /// <summary>What is remembered about one song: when it was liked (null when it is not) and how often it was listened to.</summary>
    public sealed record SongState(
        string Key,
        string Title,
        string Artist,
        DateTime? LikedAtUtc,
        int ListenCount,
        DateTime? LastListenedUtc)
    {
        public bool Liked => LikedAtUtc.HasValue;

        /// <summary>Whether the player did something with the song; a row without this only carries its names.</summary>
        public bool HasHistory => Liked || ListenCount > 0;
    }

    /// <summary>The music player as it was left: the current song, Up next in order, and the player's switches.</summary>
    public sealed record SavedMusic(
        SongRef? Current,
        IReadOnlyList<SongRef> UpNext,
        double PositionMs,
        bool Shuffle,
        RepeatMode Repeat,
        double Speed)
    {
        /// <summary>What a player who has never played a song starts with.</summary>
        public static readonly SavedMusic Empty = new(null, Array.Empty<SongRef>(), 0.0, false, RepeatMode.All, 1.0);
    }

    /// <summary>
    /// Likes, listen counts and the saved queue (<c>song_state</c>, <c>music_queue</c>, <c>music_state</c>). Writes route
    /// through <see cref="DatabaseWriteQueue"/> when supplied, so a read just after a write may not see it yet: the caller
    /// keeps what it wrote in memory. Every write returns false, having written nothing, when the database is read-only or the
    /// queue takes no more work, so that the caller can say the change was not saved. A write the queue took can still fail
    /// later, which a caller hears of through the <c>settled</c> call of the write.
    /// </summary>
    public sealed class MusicStore
    {
        // A song saved without names (the library no longer lists it) keeps the ones stored before.
        private const string KeepNamesSql =
            "title = CASE WHEN excluded.title = '' AND excluded.artist = '' THEN title ELSE excluded.title END, " +
            "artist = CASE WHEN excluded.title = '' AND excluded.artist = '' THEN artist ELSE excluded.artist END";

        private const string LikeSql =
            "INSERT INTO song_state (song_key, title, artist, liked_at_utc) VALUES ($key, $title, $artist, $now) " +
            "ON CONFLICT(song_key) DO UPDATE SET " + KeepNamesSql + ", liked_at_utc = COALESCE(liked_at_utc, excluded.liked_at_utc);";

        private const string UnlikeSql =
            "INSERT INTO song_state (song_key, title, artist) VALUES ($key, $title, $artist) " +
            "ON CONFLICT(song_key) DO UPDATE SET " + KeepNamesSql + ", liked_at_utc = NULL;";

        private const string CountListenSql =
            "INSERT INTO song_state (song_key, title, artist, listen_count, last_listened_utc) VALUES ($key, $title, $artist, 1, $now) " +
            "ON CONFLICT(song_key) DO UPDATE SET " + KeepNamesSql + ", listen_count = listen_count + 1, last_listened_utc = excluded.last_listened_utc;";

        private const string RememberNamesSql =
            "INSERT INTO song_state (song_key, title, artist) VALUES ($key, $title, $artist) " +
            "ON CONFLICT(song_key) DO UPDATE SET " + KeepNamesSql + ";";

        private const string SaveStateSql =
            "INSERT INTO music_state (id, current_song_key, position_ms, shuffle, repeat_mode, speed) " +
            "VALUES (1, $current, $position, $shuffle, $repeat, $speed) " +
            "ON CONFLICT(id) DO UPDATE SET current_song_key = excluded.current_song_key, position_ms = excluded.position_ms, " +
            "shuffle = excluded.shuffle, repeat_mode = excluded.repeat_mode, speed = excluded.speed;";

        private const string SelectSongsSql =
            "SELECT song_key, title, artist, liked_at_utc, listen_count, last_listened_utc FROM song_state;";

        private const string SelectQueueSql =
            "SELECT q.song_key, COALESCE(s.title, ''), COALESCE(s.artist, '') FROM music_queue q " +
            "LEFT JOIN song_state s ON s.song_key = q.song_key ORDER BY q.position;";

        private const string SelectStateSql =
            "SELECT m.current_song_key, COALESCE(s.title, ''), COALESCE(s.artist, ''), m.position_ms, m.shuffle, m.repeat_mode, m.speed " +
            "FROM music_state m LEFT JOIN song_state s ON s.song_key = m.current_song_key WHERE m.id = 1;";

        // A row under the new key that only carries names makes way; one with history stays, and the old row with it.
        private const string RenameSql =
            "DELETE FROM song_state WHERE song_key = $new AND liked_at_utc IS NULL AND listen_count = 0 " +
            "AND EXISTS (SELECT 1 FROM song_state WHERE song_key = $old); " +
            "UPDATE OR IGNORE song_state SET song_key = $new WHERE song_key = $old; " +
            "UPDATE music_queue SET song_key = $new WHERE song_key = $old; " +
            "UPDATE music_state SET current_song_key = $new WHERE current_song_key = $old;";

        public OpenRtDatabase Database { get; }
        public DatabaseWriteQueue? WriteQueue { get; }

        public MusicStore(OpenRtDatabase database, DatabaseWriteQueue? writeQueue = null)
        {
            ArgumentNullException.ThrowIfNull(database);
            Database = database;
            WriteQueue = writeQueue;
        }

        /// <summary>Likes or unlikes a song. Liking a liked song keeps the time it was first liked.</summary>
        /// <param name="settled">Told whether a write that was taken is stored; see <see cref="DatabaseWriteQueue.TryEnqueue"/>.</param>
        public bool TrySetLiked(SongRef song, bool liked, DateTime nowUtc, Action<bool>? settled = null)
        {
            ArgumentNullException.ThrowIfNull(song);
            ArgumentException.ThrowIfNullOrEmpty(song.Key);
            string? now = liked ? Timestamp(nowUtc) : null;
            return TryWrite((conn, tx) => ExecuteSong(conn, tx, liked ? LikeSql : UnlikeSql, song, now), settled);
        }

        /// <summary>Counts one listen of a song (see <see cref="ListenCounter"/> for when a playthrough counts).</summary>
        public bool TryCountListen(SongRef song, DateTime nowUtc)
        {
            ArgumentNullException.ThrowIfNull(song);
            ArgumentException.ThrowIfNullOrEmpty(song.Key);
            string now = Timestamp(nowUtc);
            return TryWrite((conn, tx) => ExecuteSong(conn, tx, CountListenSql, song, now));
        }

        /// <summary>Every song with a like, a listen or remembered names, by set key.</summary>
        public Dictionary<string, SongState> LoadSongs()
        {
            var songs = new Dictionary<string, SongState>(StringComparer.Ordinal);
            using var conn = Database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = SelectSongsSql;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                string key = reader.GetString(0);
                songs[key] = new SongState(
                    key,
                    reader.GetString(1),
                    reader.GetString(2),
                    ReadTimestamp(reader, 3),
                    reader.GetInt32(4),
                    ReadTimestamp(reader, 5));
            }
            return songs;
        }

        /// <summary>
        /// Saves the queue and player state in one transaction. With <paramref name="replaceUpNext"/> false the saved Up next
        /// stays as it is and <see cref="SavedMusic.UpNext"/> is not read, for a save after a change that left it alone.
        /// </summary>
        public bool TrySaveQueue(SavedMusic music, bool replaceUpNext = true)
        {
            ArgumentNullException.ThrowIfNull(music);
            ArgumentNullException.ThrowIfNull(music.UpNext);

            // The write runs later on another thread, so it works from its own copy of the queue.
            var upNext = replaceUpNext ? music.UpNext.ToArray() : Array.Empty<SongRef>();
            var current = music.Current;
            double position = double.IsFinite(music.PositionMs) ? Math.Max(0.0, music.PositionMs) : 0.0;
            double speed = double.IsFinite(music.Speed) && music.Speed > 0.0 ? music.Speed : 1.0;
            bool shuffle = music.Shuffle;
            var repeat = music.Repeat;

            return TryWrite((conn, tx) =>
            {
                if (replaceUpNext) Execute(conn, tx, "DELETE FROM music_queue;");

                using (var insert = conn.CreateCommand())
                {
                    insert.Transaction = tx;
                    insert.CommandText = "INSERT INTO music_queue (position, song_key) VALUES ($position, $key);";
                    var positionParameter = insert.Parameters.Add("$position", SqliteType.Integer);
                    var keyParameter = insert.Parameters.Add("$key", SqliteType.Text);
                    for (int i = 0; i < upNext.Length; i++)
                    {
                        positionParameter.Value = i;
                        keyParameter.Value = upNext[i].Key;
                        insert.ExecuteNonQuery();
                    }
                }

                using (var names = conn.CreateCommand())
                {
                    names.Transaction = tx;
                    names.CommandText = RememberNamesSql;
                    var keyParameter = names.Parameters.Add("$key", SqliteType.Text);
                    var titleParameter = names.Parameters.Add("$title", SqliteType.Text);
                    var artistParameter = names.Parameters.Add("$artist", SqliteType.Text);
                    var remembered = current == null ? upNext : upNext.Append(current);
                    foreach (var song in remembered.DistinctBy(s => s.Key, StringComparer.Ordinal))
                    {
                        if (song.Title.Length == 0 && song.Artist.Length == 0) continue;
                        keyParameter.Value = song.Key;
                        titleParameter.Value = song.Title;
                        artistParameter.Value = song.Artist;
                        names.ExecuteNonQuery();
                    }
                }

                using var state = conn.CreateCommand();
                state.Transaction = tx;
                state.CommandText = SaveStateSql;
                state.Parameters.AddWithValue("$current", (object?)current?.Key ?? DBNull.Value);
                state.Parameters.AddWithValue("$position", position);
                state.Parameters.AddWithValue("$shuffle", shuffle ? 1 : 0);
                state.Parameters.AddWithValue("$repeat", (int)repeat);
                state.Parameters.AddWithValue("$speed", speed);
                state.ExecuteNonQuery();
            });
        }

        /// <summary>The queue and player state saved last; <see cref="SavedMusic.Empty"/> when nothing was saved.</summary>
        public SavedMusic LoadQueue()
        {
            using var conn = Database.CreateConnection();
            // One transaction, so that a save running on the write thread cannot give half of the old state and half of the new.
            using var transaction = conn.BeginTransaction(deferred: true);

            var upNext = new List<SongRef>();
            using (var queue = conn.CreateCommand())
            {
                queue.Transaction = transaction;
                queue.CommandText = SelectQueueSql;
                using var reader = queue.ExecuteReader();
                while (reader.Read())
                    upNext.Add(new SongRef(reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            }

            using var state = conn.CreateCommand();
            state.Transaction = transaction;
            state.CommandText = SelectStateSql;
            using var row = state.ExecuteReader();
            if (!row.Read()) return SavedMusic.Empty with { UpNext = upNext };

            var current = row.IsDBNull(0) ? null : new SongRef(row.GetString(0), row.GetString(1), row.GetString(2));
            int repeat = row.GetInt32(5);
            return new SavedMusic(
                current,
                upNext,
                row.GetDouble(3),
                row.GetInt64(4) != 0,
                Enum.IsDefined((RepeatMode)repeat) ? (RepeatMode)repeat : SavedMusic.Empty.Repeat,
                row.GetDouble(6));
        }

        /// <summary>
        /// Finds the remembered songs whose key the library no longer lists but that it has under another one. Only a set
        /// without an online id changes its key when it is renamed, so only such a set can be the new home; it is taken when
        /// it alone has the song's title and artist and has no history of its own. A set of several songs is one home for
        /// each of them (<see cref="BeatmapSet.SongKeyOf"/>).
        /// </summary>
        /// <param name="songs">The remembered songs, as <see cref="LoadSongs"/> gives them.</param>
        /// <param name="sets">The whole library; a partly loaded one would make present songs look renamed.</param>
        /// <param name="hidden">The keys of songs that are not in <paramref name="sets"/> and have not gone; null for none.</param>
        /// <returns>New key by old key.</returns>
        public static Dictionary<string, string> FindRenames(
            IReadOnlyDictionary<string, SongState> songs, IEnumerable<BeatmapSet> sets, IReadOnlySet<string>? hidden = null)
        {
            ArgumentNullException.ThrowIfNull(songs);
            ArgumentNullException.ThrowIfNull(sets);

            if (songs.Count == 0) return new Dictionary<string, string>(StringComparer.Ordinal);
            var listed = new HashSet<string>(StringComparer.Ordinal);
            var byName = new Dictionary<(string Title, string Artist), HashSet<string>>();
            // Only what a remembered song can match is noted: this runs on the update thread and passes over every song.
            var wanted = new HashSet<(string Title, string Artist)>(songs.Values.Select(song => (song.Title, song.Artist)));
            foreach (var set in sets)
            {
                if (songs.ContainsKey(set.SetKey)) listed.Add(set.SetKey);
                Name(set, null);
                foreach (var difficulty in set.Difficulties)
                {
                    if (BeatmapSet.SongIdOf(difficulty).Length == 0) continue;
                    string key = set.SongKeyOf(difficulty);
                    if (songs.ContainsKey(key)) listed.Add(key);
                    Name(set, difficulty);
                }
            }

            void Name(BeatmapSet set, BeatmapDifficulty? difficulty)
            {
                // A set without a key cannot be named by likes or the queue, so nothing moves to it.
                if (string.IsNullOrEmpty(set.SetKey) || !string.IsNullOrEmpty(set.Meta.MapsetId) || string.IsNullOrEmpty(set.TitleOf(difficulty))) return;
                var name = (set.TitleOf(difficulty), set.ArtistOf(difficulty) ?? "");
                if (!wanted.Contains(name)) return;
                if (!byName.TryGetValue(name, out var keys)) byName[name] = keys = new HashSet<string>(StringComparer.Ordinal);
                keys.Add(set.SongKeyOf(difficulty));
            }

            var claims = new Dictionary<string, List<SongState>>(StringComparer.Ordinal);
            foreach (var song in songs.Values)
            {
                if (listed.Contains(song.Key) || hidden?.Contains(song.Key) == true) continue;
                if (!byName.TryGetValue((song.Title, song.Artist), out var keys) || keys.Count != 1) continue;
                string target = keys.First();
                if (songs.TryGetValue(target, out var there) && there.HasHistory) continue;
                if (!claims.TryGetValue(target, out var claimants)) claims[target] = claimants = new List<SongState>();
                claimants.Add(song);
            }

            var renames = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (target, claimants) in claims)
            {
                // A song with a like or a listen matters more than one only remembered from the queue; two of equal
                // weight cannot both move, and guessing would give one the other's history.
                var withHistory = claimants.Where(c => c.HasHistory).ToList();
                var candidates = withHistory.Count > 0 ? withHistory : claimants;
                if (candidates.Count == 1) renames[candidates[0].Key] = target;
            }
            return renames;
        }

        /// <summary>
        /// Moves renamed songs to their new keys, in <paramref name="songs"/> and in the database: likes, listens, Up next and
        /// the current song. When the database takes no write, the next load finds the same renames again. Do not call this
        /// while a configured song folder is missing: its songs would look renamed, and their history would move for good to
        /// songs of the same name elsewhere.
        /// </summary>
        /// <returns>What <see cref="FindRenames"/> found, for the queue in memory (<see cref="MusicQueue.Rename"/>).</returns>
        public Dictionary<string, string> FollowRenames(
            IDictionary<string, SongState> songs, IEnumerable<BeatmapSet> sets, IReadOnlySet<string>? hidden = null)
        {
            ArgumentNullException.ThrowIfNull(songs);
            var renames = FindRenames(new Dictionary<string, SongState>(songs, StringComparer.Ordinal), sets, hidden);
            if (renames.Count == 0) return renames;

            foreach (var (oldKey, newKey) in renames)
            {
                var state = songs[oldKey];
                songs.Remove(oldKey);
                songs[newKey] = state with { Key = newKey };
            }

            var moves = renames.ToArray();
            TryWrite((conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = RenameSql;
                var oldParameter = cmd.Parameters.Add("$old", SqliteType.Text);
                var newParameter = cmd.Parameters.Add("$new", SqliteType.Text);
                foreach (var (oldKey, newKey) in moves)
                {
                    oldParameter.Value = oldKey;
                    newParameter.Value = newKey;
                    cmd.ExecuteNonQuery();
                }
            });
            return renames;
        }

        private bool TryWrite(Action<SqliteConnection, SqliteTransaction> work, Action<bool>? settled = null)
        {
            if (!Database.IsWritable)
                return false;

            if (WriteQueue != null)
                return WriteQueue.TryEnqueue(work, settled);

            Database.ExecuteWriteTransaction(work);
            settled?.Invoke(true);
            return true;
        }

        private static void ExecuteSong(SqliteConnection conn, SqliteTransaction tx, string sql, SongRef song, string? now)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("$key", song.Key);
            cmd.Parameters.AddWithValue("$title", song.Title);
            cmd.Parameters.AddWithValue("$artist", song.Artist);
            if (now != null) cmd.Parameters.AddWithValue("$now", now);
            cmd.ExecuteNonQuery();
        }

        private static void Execute(SqliteConnection conn, SqliteTransaction tx, string sql)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        private static string Timestamp(DateTime utc) => utc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

        private static DateTime? ReadTimestamp(SqliteDataReader reader, int column) =>
            !reader.IsDBNull(column)
            && DateTime.TryParse(reader.GetString(column), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time)
                ? time
                : null;
    }
}
