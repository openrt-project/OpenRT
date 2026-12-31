using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using OpenRT.Storage;

namespace OpenRT.Tests.Storage
{
    [TestFixture]
    public class OpenRtDatabaseTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-db-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        [Test]
        public void WritableOpenCreatesTheTablesWithWalForeignKeysAndExpectedIndexes()
        {
            using var db = OpenRtDatabase.Open(root);
            Assert.That(db.IsWritable, Is.True);
            Assert.That(db.DatabasePath, Is.EqualTo(OpenRtDatabase.PathIn(root)));
            Assert.That(File.Exists(db.DatabasePath), Is.True);

            using var conn = db.CreateConnection();
            Assert.That(ScalarLong(conn, "PRAGMA user_version;"), Is.EqualTo(OpenRtDatabase.CurrentSchemaVersion));
            Assert.That(ScalarString(conn, "PRAGMA journal_mode;"), Is.EqualTo("wal").IgnoreCase);
            Assert.That(ScalarLong(conn, "PRAGMA foreign_keys;"), Is.EqualTo(1));

            var tables = ReadStrings(conn, "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name;");
            Assert.That(tables, Is.EquivalentTo(new[] { "chart_notes", "chart_ratings", "chart_readers", "chart_state", "charts", "map_sets", "music_queue", "music_state", "plays", "rating_calculators", "song_state" }));
            Assert.That(ReadColumns(conn, "chart_readers"), Is.EqualTo(new[] { "reader_key", "format", "version", "revision" }));
            Assert.That(ReadColumns(conn, "chart_state"), Is.EqualTo(new[] { "chart_hash", "audio_offset_ms" }));
            Assert.That(ReadColumns(conn, "song_state"), Is.EqualTo(new[] { "song_key", "title", "artist", "liked_at_utc", "listen_count", "last_listened_utc" }));
            Assert.That(ReadColumns(conn, "music_queue"), Is.EqualTo(new[] { "position", "song_key" }));
            Assert.That(ReadColumns(conn, "music_state"), Is.EqualTo(new[] { "id", "current_song_key", "position_ms", "shuffle", "repeat_mode", "speed" }));

            var indexes = ReadStrings(conn, "SELECT name FROM sqlite_master WHERE type = 'index' AND name NOT LIKE 'sqlite_autoindex_%' ORDER BY name;");
            Assert.That(indexes, Is.SupersetOf(new[]
            {
                "idx_map_sets_set_key",
                "idx_charts_hash",
                "idx_plays_chart_score",
                "idx_plays_chart_rate_score",
                "idx_plays_chart_rhythm_score",
                "idx_plays_chart_ruleset_keys_score",
                "idx_plays_chart_r7",
                "idx_plays_chart_r7_acc",
                "idx_plays_source_file"
            }));
            Assert.That(indexes, Does.Not.Contain("idx_charts_map_set"));
            Assert.That(indexes, Does.Not.Contain("idx_charts_mode_keys"));
            Assert.That(indexes, Does.Not.Contain("idx_charts_source_file"));

            Assert.That(ReadIndexColumns(conn, "idx_charts_hash"), Is.EqualTo(new[] { "chart_hash" }));
            Assert.That(ReadIndexColumns(conn, "idx_plays_chart_score"), Is.EqualTo(new[] { "chart_hash", "score" }));
            Assert.That(ReadIndexColumns(conn, "idx_plays_chart_rate_score"), Is.EqualTo(new[] { "chart_hash", "rate_permille", "score" }));
            Assert.That(ReadIndexColumns(conn, "idx_plays_chart_rhythm_score"), Is.EqualTo(new[] { "chart_hash", "rhythm_score", "played_at_utc" }));
            Assert.That(ReadIndexColumns(conn, "idx_plays_chart_ruleset_keys_score"), Is.EqualTo(new[] { "chart_hash", "ruleset", "key_count", "score" }));
            Assert.That(ReadIndexColumns(conn, "idx_plays_chart_r7"), Is.EqualTo(new[] { "chart_hash", "r7_score", "r7_accuracy_e5" }));
            Assert.That(ReadIndexColumns(conn, "idx_plays_chart_r7_acc"), Is.EqualTo(new[] { "chart_hash", "r7_accuracy_e5", "r7_miss", "r7_score" }));
            Assert.That(ScalarString(conn, "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = 'idx_plays_chart_score';"), Does.Contain("score DESC"));
            string rateScoreSql = ScalarString(conn, "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = 'idx_plays_chart_rate_score';");
            Assert.That(rateScoreSql, Does.Contain("rate_permille").And.Contain("score DESC"));
            string rhythmScoreSql = ScalarString(conn, "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = 'idx_plays_chart_rhythm_score';");
            Assert.That(rhythmScoreSql, Does.Contain("rhythm_score DESC").And.Contain("played_at_utc DESC"));
            string rulesetKeysScoreSql = ScalarString(conn, "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = 'idx_plays_chart_ruleset_keys_score';");
            Assert.That(rulesetKeysScoreSql, Does.Contain("score DESC"));
            string r7IndexSql = ScalarString(conn, "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = 'idx_plays_chart_r7';");
            Assert.That(r7IndexSql, Does.Contain("r7_score DESC").And.Contain("r7_accuracy_e5 DESC"));
            string r7AccIndexSql = ScalarString(conn, "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = 'idx_plays_chart_r7_acc';");
            Assert.That(r7AccIndexSql, Does.Contain("r7_accuracy_e5 DESC").And.Contain("r7_miss ASC").And.Contain("r7_score DESC"));

            Assert.That(ReadColumns(conn, "map_sets"), Is.EquivalentTo(new[]
            {
                "id", "set_key", "source_path", "source_kind", "is_archive", "file_length", "write_ticks",
                "converted_ortm_path", "converted_length", "converted_write_ticks", "converted_reader_key",
                "mapset_id", "song_name", "title_romanized", "artist_name", "artist_romanized",
                "mapper", "source", "description", "tags", "language", "is_explicit",
                "bpm", "offset_ticks", "preview_time_ticks", "audio_file", "video_file",
                "video_start_ticks", "has_custom_hitsounds", "has_storyboard",
                "audio_entry_name", "background_entry_name", "background_files_json",
                "timing_points_json", "date_added_ticks",
                "state", "stamp", "reader_key", "audio_is_key_sound", "video_entry_name", "stored_files"
            }));
            Assert.That(ReadColumns(conn, "charts"), Is.EquivalentTo(new[]
            {
                "map_set_id", "sort_order", "chart_hash", "diff_id", "entry_name", "name",
                "overall_difficulty", "star_rating",
                "bg_file", "background_entry_name", "custom_keys_enabled",
                "number_row_enabled", "spacebar_enabled", "note_count", "tap_count",
                "hold_count", "catch_count", "mine_count", "roll_count", "typing_section_count", "length_ticks",
                "mode", "key_count", "scratch_mask", "two_halves", "first_ticks", "rating_hash",
                "source_file_sha256", "source_chart", "bms_md5", "song"
            }));
            Assert.That(ReadColumns(conn, "chart_notes"), Is.EquivalentTo(new[]
            {
                "chart_hash", "notes_blob", "scratch_mask", "two_halves"
            }));
            Assert.That(ReadColumns(conn, "rating_calculators"), Is.EquivalentTo(new[]
            {
                "calc_key", "calc_id", "calc_version", "revision", "engine", "scale", "decimals", "slots", "model_sha256"
            }));
            Assert.That(ReadColumns(conn, "chart_ratings"), Is.EquivalentTo(new[]
            {
                "calc_key", "rating_key", "main_blob", "skill_blob", "file_length", "write_ticks"
            }));
            Assert.That(ReadColumns(conn, "plays"), Is.EquivalentTo(new[]
            {
                "id", "replay_path", "replay_sha256", "file_length", "write_ticks",
                "chart_hash", "online_map_id", "online_chart_id", "chart_name", "player",
                "played_at_utc", "game_version", "origin", "ruleset", "rules_version",
                "score", "accuracy", "accuracy_e5", "max_combo", "grade",
                "marvelous", "perfect", "great", "good", "bad", "miss",
                "judge_level", "overall_difficulty", "od_override", "rate_permille",
                "mods", "audio_offset_ms", "visual_offset_ms", "release_offset_ms", "storyboard_visuals",
                "rhythm_score", "pp", "mean_error_ms", "unstable_rate",
                "r7_score", "r7_accuracy", "r7_accuracy_e5", "r7_grade",
                "r7_marvelous", "r7_perfect", "r7_great", "r7_good", "r7_bad", "r7_miss",
                "mode", "key_count", "scratch_mask", "r7_version", "rhythm_judge_level", "halves", "first_ticks", "rating_hash",
                "source_file_sha256", "reading_version", "source_chart", "bms_md5", "profile_id",
                "chart_rating_version", "play_rating_version", "official_rating_version",
                "rating_calc_key", "chart_rating", "chart_skillsets"
            }));
        }

        [Test]
        public void ReopeningExistingDatabaseIsIdempotentAndPreservesData()
        {
            using (var first = OpenRtDatabase.Open(root))
            {
                first.ExecuteWriteTransaction((conn, tx) =>
                {
                    long setId = InsertMapSet(conn, tx, "set-1", "/tmp/set-1.rtm");
                    InsertChart(conn, tx, setId, "hash-1", "Normal");
                    InsertChartRating(conn, tx, "hash-1", 1.0, 24.5);
                    InsertPlay(conn, tx, "replays/play-1.ortr", "hash-1", 950_000, 98.5);
                });
            }

            using var reopened = OpenRtDatabase.Open(root);
            using var conn = reopened.CreateConnection();
            Assert.That(ScalarLong(conn, "PRAGMA user_version;"), Is.EqualTo(OpenRtDatabase.CurrentSchemaVersion));
            Assert.That(ScalarString(conn, "PRAGMA journal_mode;"), Is.EqualTo("wal").IgnoreCase);
            Assert.That(ScalarLong(conn, "PRAGMA foreign_keys;"), Is.EqualTo(1));
            Assert.That(CountRows(conn, "map_sets"), Is.EqualTo(1));
            Assert.That(CountRows(conn, "charts"), Is.EqualTo(1));
            Assert.That(CountRows(conn, "chart_ratings"), Is.EqualTo(1));
            Assert.That(CountRows(conn, "plays"), Is.EqualTo(1));
        }

        [Test]
        public void DeletingMapSetCascadesToChartsWhilePreservingChartRatingsAndPlays()
        {
            using var db = OpenRtDatabase.Open(root);
            long setAId = 0;
            long setBId = 0;

            db.ExecuteWriteTransaction((conn, tx) =>
            {
                setAId = InsertMapSet(conn, tx, "set-a", "/tmp/set-a.rtm");
                setBId = InsertMapSet(conn, tx, "set-b", "/tmp/set-b.rtm");
                InsertChart(conn, tx, setAId, "hash-a1", "Easy", sortOrder: 0);
                InsertChart(conn, tx, setAId, "hash-a2", "Hard", sortOrder: 1);
                InsertChart(conn, tx, setBId, "hash-b1", "Insane", sortOrder: 0);
                InsertChartRating(conn, tx, "hash-a1", 1.0, 18.0);
                InsertChartRating(conn, tx, "hash-a2", 1.5, 29.0);
                InsertPlay(conn, tx, "replays/play-a1.ortr", "hash-a1", 800_000, 94.2);
                InsertPlay(conn, tx, "replays/play-b1.ortr", "hash-b1", 910_000, 97.1);
            });

            var fkEx = Assert.Throws<SqliteException>(() =>
                db.ExecuteWriteTransaction((conn, tx) => InsertChart(conn, tx, 999_999, "orphan", "Orphan")));
            Assert.That(fkEx?.SqliteErrorCode, Is.EqualTo(19));

            db.ExecuteWriteTransaction((conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM map_sets WHERE id = $id;";
                cmd.Parameters.AddWithValue("$id", setAId);
                cmd.ExecuteNonQuery();
            });

            using var readConn = db.CreateConnection();
            Assert.That(CountRows(readConn, "map_sets"), Is.EqualTo(1));
            Assert.That(CountRows(readConn, "charts", $"map_set_id = {setAId}"), Is.EqualTo(0));
            Assert.That(CountRows(readConn, "charts", $"map_set_id = {setBId}"), Is.EqualTo(1));
            Assert.That(CountRows(readConn, "chart_ratings"), Is.EqualTo(2));
            Assert.That(CountRows(readConn, "plays"), Is.EqualTo(2));
        }

        [Test]
        public void ReadOnlyOpenWhenDatabaseIsAbsentCreatesNoDiskFilesAndRejectsWrites()
        {
            string absentDir = Path.Combine(root, "absent-sub");
            using var db = OpenRtDatabase.Open(absentDir, writable: false);

            Assert.That(db.IsWritable, Is.False);
            Assert.That(Directory.Exists(absentDir), Is.False);
            Assert.That(Directory.GetFileSystemEntries(root), Is.Empty);

            using (var conn = db.CreateConnection())
            {
                Assert.That(ScalarLong(conn, "PRAGMA user_version;"), Is.EqualTo(OpenRtDatabase.CurrentSchemaVersion));
                Assert.That(ScalarLong(conn, "PRAGMA foreign_keys;"), Is.EqualTo(1));
                Assert.That(CountRows(conn, "map_sets"), Is.EqualTo(0));
                Assert.That(CountRows(conn, "charts"), Is.EqualTo(0));
                Assert.That(CountRows(conn, "chart_ratings"), Is.EqualTo(0));
                Assert.That(CountRows(conn, "plays"), Is.EqualTo(0));

                Assert.Throws<SqliteException>(() =>
                {
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "INSERT INTO map_sets (set_key, source_path, is_archive, file_length, write_ticks) VALUES ('k', 'p', 1, 1, 1);";
                    cmd.ExecuteNonQuery();
                });
            }

            var ex = Assert.Throws<InvalidOperationException>(() =>
                db.ExecuteWriteTransaction((conn, tx) => InsertMapSet(conn, tx, "k", "/tmp/k.rtm")));
            Assert.That(ex?.Message, Does.Contain("ERR_DB_READ_ONLY"));
            Assert.That(Directory.Exists(absentDir), Is.False);
            Assert.That(Directory.GetFileSystemEntries(root), Is.Empty);
        }

        [Test]
        public void ReadOnlyOpenWhenDatabaseExistsReadsRowsAndRefusesWrites()
        {
            using (var writable = OpenRtDatabase.Open(root))
            {
                writable.ExecuteWriteTransaction((conn, tx) =>
                {
                    long setId = InsertMapSet(conn, tx, "existing-set", "/tmp/existing.rtm");
                    InsertChart(conn, tx, setId, "existing-hash", "Hard");
                    InsertChartRating(conn, tx, "existing-hash", 1.0, 30.2);
                    InsertPlay(conn, tx, "replays/existing.ortr", "existing-hash", 990_000, 99.1);
                });
            }

            using var ro = OpenRtDatabase.Open(root, writable: false);
            Assert.That(ro.IsWritable, Is.False);
            using (var conn = ro.CreateConnection())
            {
                Assert.That(CountRows(conn, "map_sets"), Is.EqualTo(1));
                Assert.That(CountRows(conn, "charts"), Is.EqualTo(1));
                Assert.That(CountRows(conn, "chart_ratings"), Is.EqualTo(1));
                Assert.That(CountRows(conn, "plays"), Is.EqualTo(1));
                Assert.Throws<SqliteException>(() =>
                {
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "INSERT INTO map_sets (set_key, source_path, is_archive, file_length, write_ticks) VALUES ('k2', 'p2', 1, 1, 1);";
                    cmd.ExecuteNonQuery();
                });
            }

            var ex = Assert.Throws<InvalidOperationException>(() =>
                ro.ExecuteWriteTransaction((conn, tx) => InsertMapSet(conn, tx, "k2", "/tmp/k2.rtm")));
            Assert.That(ex?.Message, Does.Contain("ERR_DB_READ_ONLY"));

            using var verifyConn = ro.CreateConnection();
            Assert.That(CountRows(verifyConn, "map_sets"), Is.EqualTo(1));
        }

        [Test]
        public void DisposeReleasesFileLocksImmediatelySoTempDirectoryDeletesCleanly()
        {
            string subDir = Path.Combine(root, "lock-release");
            var db = OpenRtDatabase.Open(subDir);
            string dbPath = db.DatabasePath;

            db.ExecuteWriteTransaction((conn, tx) =>
            {
                long setId = InsertMapSet(conn, tx, "lock-set", "/tmp/lock.rtm");
                InsertChart(conn, tx, setId, "lock-hash", "Normal");
            });

            using (var conn = db.CreateConnection())
            {
                Assert.That(CountRows(conn, "charts"), Is.EqualTo(1));
            }

            db.Dispose();
            db.Dispose();

            Assert.Throws<ObjectDisposedException>(() => db.CreateConnection());
            Assert.Throws<ObjectDisposedException>(() => db.ExecuteWriteTransaction((_, _) => { }));
            Assert.That(File.Exists(dbPath + "-wal"), Is.False);
            Assert.That(File.Exists(dbPath + "-shm"), Is.False);

            Directory.Delete(subDir, recursive: true);
            Assert.That(Directory.Exists(subDir), Is.False);
        }

        [Test]
        public void UniqueConstraintsRejectDuplicateReplayPathsAndDuplicateRatingKeyRates()
        {
            using var db = OpenRtDatabase.Open(root);

            db.ExecuteWriteTransaction((conn, tx) =>
            {
                InsertChartRating(conn, tx, "rtm:/songs/a/hard.rtm", 1.0, 22.0);
                InsertChartRating(conn, tx, "rtm:/songs/b/hard.rtm", 1.0, 25.0);
                InsertPlay(conn, tx, "replays/run-1.ortr", "hash-1", 900_000, 96.0);
                InsertPlay(conn, tx, "replays/run-2.ortr", "hash-1", 920_000, 97.5);
            });

            var ratingDupEx = Assert.Throws<SqliteException>(() =>
                db.ExecuteWriteTransaction((conn, tx) =>
                    InsertChartRating(conn, tx, "rtm:/songs/a/hard.rtm", 1.0, 23.0)));
            Assert.That(ratingDupEx?.SqliteErrorCode, Is.EqualTo(19));

            var replayDupEx = Assert.Throws<SqliteException>(() =>
                db.ExecuteWriteTransaction((conn, tx) =>
                    InsertPlay(conn, tx, "replays/run-1.ortr", "hash-2", 950_000, 99.0)));
            Assert.That(replayDupEx?.SqliteErrorCode, Is.EqualTo(19));

            using var readConn = db.CreateConnection();
            Assert.That(CountRows(readConn, "chart_ratings"), Is.EqualTo(2));
            Assert.That(CountRows(readConn, "plays"), Is.EqualTo(2));
        }

        [Test]
        public void UnsupportedSchemaVersionThrowsInBothWritableAndReadOnlyModes()
        {
            string futureDir = Path.Combine(root, "future-schema");
            OpenRtDatabase.Open(futureDir).Dispose();
            TestSchemas.SetVersion(OpenRtDatabase.PathIn(futureDir), TestSchemas.FarAhead);

            var writableEx = Assert.Throws<InvalidOperationException>(() => OpenRtDatabase.Open(futureDir, writable: true));
            Assert.That(writableEx?.Message, Does.Contain("ERR_DB_SCHEMA_VERSION_UNSUPPORTED"));

            var readOnlyEx = Assert.Throws<InvalidOperationException>(() => OpenRtDatabase.Open(futureDir, writable: false));
            Assert.That(readOnlyEx?.Message, Does.Contain("ERR_DB_SCHEMA_VERSION_UNSUPPORTED"));
        }

        [Test]
        public void ZeroByteDatabaseFileInReadOnlyModeFallsBackToInMemorySchemaWithoutMutatingDisk()
        {
            string zeroDir = Path.Combine(root, "zero-byte");
            Directory.CreateDirectory(zeroDir);
            string dbPath = OpenRtDatabase.PathIn(zeroDir);
            File.WriteAllBytes(dbPath, Array.Empty<byte>());

            using (var ro = OpenRtDatabase.Open(zeroDir, writable: false))
            using (var conn = ro.CreateConnection())
            {
                Assert.That(ro.IsWritable, Is.False);
                Assert.That(ScalarLong(conn, "PRAGMA user_version;"), Is.EqualTo(OpenRtDatabase.CurrentSchemaVersion));
                Assert.That(ScalarLong(conn, "PRAGMA query_only;"), Is.EqualTo(1));
                Assert.That(CountRows(conn, "map_sets"), Is.EqualTo(0));
                Assert.That(CountRows(conn, "plays"), Is.EqualTo(0));
            }

            Assert.That(new FileInfo(dbPath).Length, Is.EqualTo(0));
            Assert.That(Directory.GetFileSystemEntries(zeroDir), Is.EqualTo(new[] { dbPath }));
        }

        private static long InsertMapSet(SqliteConnection conn, SqliteTransaction tx, string setKey, string sourcePath)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO map_sets (set_key, source_path, is_archive, file_length, write_ticks, song_name)
                VALUES ($setKey, $sourcePath, 1, 1024, 100, 'Test Song');
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$setKey", setKey);
            cmd.Parameters.AddWithValue("$sourcePath", sourcePath);
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        private static void InsertChart(SqliteConnection conn, SqliteTransaction tx, long mapSetId, string chartHash, string name, int sortOrder = 0)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO charts (map_set_id, sort_order, chart_hash, name, overall_difficulty)
                VALUES ($mapSetId, $sortOrder, $chartHash, $name, 7.0);
                """;
            cmd.Parameters.AddWithValue("$mapSetId", mapSetId);
            cmd.Parameters.AddWithValue("$sortOrder", sortOrder);
            cmd.Parameters.Add("$chartHash", SqliteType.Blob).Value = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(chartHash));
            cmd.Parameters.AddWithValue("$name", name);
            cmd.ExecuteNonQuery();
        }

        private static void InsertChartRating(SqliteConnection conn, SqliteTransaction tx, string ratingKey, double rate, double rr)
        {
            long calcKey = RatingStore.EnsureCalculator(conn, tx, OpenRT.Rating.RatingCatalog.ForTyping("fp-v1"));
            byte[] keyBytes = OpenRT.Rating.RatingKey.FromString(ratingKey).ToBytes();
            uint q = OpenRT.Rating.RatingBlobCodec.TryQuantizeThousandths(rr, out uint quantized) ? quantized : 0u;
            int speedIdx = OpenRT.Rating.RatingBlobCodec.TryGetSpeedIndex(rate, out int idx) ? idx : 10;
            byte[] blob = OpenRT.Rating.RatingBlobCodec.EncodeMainBlob(
                new OpenRT.Rating.MainBlobData(OpenRT.Rating.MainBlobState.Rated, 1u << speedIdx, 0u, 0u, new[] { q }));
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO chart_ratings (calc_key, rating_key, main_blob, skill_blob, file_length, write_ticks)
                VALUES ($calcKey, $ratingKey, $mainBlob, NULL, 0, 0);
                """;
            cmd.Parameters.AddWithValue("$calcKey", calcKey);
            cmd.Parameters.Add("$ratingKey", SqliteType.Blob).Value = keyBytes;
            cmd.Parameters.Add("$mainBlob", SqliteType.Blob).Value = blob;
            cmd.ExecuteNonQuery();
        }

        private static void InsertPlay(SqliteConnection conn, SqliteTransaction tx, string replayPath, string chartHash, long score, double r7Accuracy)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO plays (
                    replay_path, chart_hash, played_at_utc, score, accuracy, max_combo, grade,
                    marvelous, perfect, great, good, bad, miss, overall_difficulty,
                    r7_marvelous, r7_perfect, r7_great, r7_good, r7_bad, r7_miss, r7_accuracy
                ) VALUES (
                    $replayPath, $chartHash, '2026-01-01T00:00:00Z', $score, 98.5, 500, 'S',
                    400, 90, 8, 2, 0, 0, 7.0,
                    380, 100, 15, 5, 0, 0, $r7Accuracy
                );
                """;
            cmd.Parameters.AddWithValue("$replayPath", replayPath);
            cmd.Parameters.AddWithValue("$chartHash", chartHash);
            cmd.Parameters.AddWithValue("$score", score);
            cmd.Parameters.AddWithValue("$r7Accuracy", r7Accuracy);
            cmd.ExecuteNonQuery();
        }

        private static long CountRows(SqliteConnection conn, string table, string? whereClause = null)
        {
            string sql = whereClause == null ? $"SELECT COUNT(*) FROM {table};" : $"SELECT COUNT(*) FROM {table} WHERE {whereClause};";
            return ScalarLong(conn, sql);
        }

        private static long ScalarLong(SqliteConnection conn, string sql)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        private static string ScalarString(SqliteConnection conn, string sql)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            return Convert.ToString(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) ?? "";
        }

        private static List<string> ReadStrings(SqliteConnection conn, string sql) =>
            ReadColumnAt(conn, sql, 0);

        private static List<string> ReadColumns(SqliteConnection conn, string table) =>
            ReadColumnAt(conn, $"PRAGMA table_info({table});", 1);

        private static List<string> ReadIndexColumns(SqliteConnection conn, string indexName) =>
            ReadColumnAt(conn, $"PRAGMA index_info('{indexName}');", 2);

        private static List<string> ReadColumnAt(SqliteConnection conn, string sql, int ordinal)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            using var reader = cmd.ExecuteReader();
            var values = new List<string>();
            while (reader.Read())
                values.Add(reader.GetString(ordinal));
            return values;
        }
    }
}