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
        public void WritableOpenCreatesSchemaV1WithWalForeignKeysAndExpectedIndexes()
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
            Assert.That(tables, Is.EquivalentTo(new[] { "chart_ratings", "charts", "map_sets", "music_queue", "music_state", "plays", "song_state" }));
            Assert.That(ReadColumns(conn, "song_state"), Is.EqualTo(new[] { "song_key", "title", "artist", "liked_at_utc", "listen_count", "last_listened_utc" }));
            Assert.That(ReadColumns(conn, "music_queue"), Is.EqualTo(new[] { "position", "song_key" }));
            Assert.That(ReadColumns(conn, "music_state"), Is.EqualTo(new[] { "id", "current_song_key", "position_ms", "shuffle", "repeat_mode", "speed" }));

            var indexes = ReadStrings(conn, "SELECT name FROM sqlite_master WHERE type = 'index' AND name NOT LIKE 'sqlite_autoindex_%' ORDER BY name;");
            Assert.That(indexes, Is.SupersetOf(new[]
            {
                "idx_map_sets_set_key",
                "idx_charts_hash",
                "idx_charts_map_set",
                "idx_charts_mode_keys",
                "idx_chart_ratings_hash",
                "idx_plays_chart_score",
                "idx_plays_chart_ruleset_keys_score",
                "idx_plays_chart_r7",
                "idx_plays_chart_r7_acc"
            }));

            Assert.That(ReadIndexColumns(conn, "idx_charts_hash"), Is.EqualTo(new[] { "chart_hash" }));
            Assert.That(ReadIndexColumns(conn, "idx_charts_mode_keys"), Is.EqualTo(new[] { "mode", "key_count", "scratch_mask" }));
            Assert.That(ReadIndexColumns(conn, "idx_chart_ratings_hash"), Is.EqualTo(new[] { "chart_hash", "rate" }));
            Assert.That(ReadIndexColumns(conn, "idx_plays_chart_score"), Is.EqualTo(new[] { "chart_hash", "score" }));
            Assert.That(ReadIndexColumns(conn, "idx_plays_chart_ruleset_keys_score"), Is.EqualTo(new[] { "chart_hash", "ruleset", "key_count", "score" }));
            Assert.That(ReadIndexColumns(conn, "idx_plays_chart_r7"), Is.EqualTo(new[] { "chart_hash", "r7_score", "r7_accuracy_e5" }));
            Assert.That(ReadIndexColumns(conn, "idx_plays_chart_r7_acc"), Is.EqualTo(new[] { "chart_hash", "r7_accuracy_e5", "r7_miss", "r7_score" }));
            Assert.That(ScalarString(conn, "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = 'idx_plays_chart_score';"), Does.Contain("score DESC"));
            string rulesetKeysScoreSql = ScalarString(conn, "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = 'idx_plays_chart_ruleset_keys_score';");
            Assert.That(rulesetKeysScoreSql, Does.Contain("score DESC"));
            string r7IndexSql = ScalarString(conn, "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = 'idx_plays_chart_r7';");
            Assert.That(r7IndexSql, Does.Contain("r7_score DESC").And.Contain("r7_accuracy_e5 DESC"));
            string r7AccIndexSql = ScalarString(conn, "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = 'idx_plays_chart_r7_acc';");
            Assert.That(r7AccIndexSql, Does.Contain("r7_accuracy_e5 DESC").And.Contain("r7_miss ASC").And.Contain("r7_score DESC"));

            Assert.That(ReadColumns(conn, "map_sets"), Is.EquivalentTo(new[]
            {
                "id", "set_key", "source_path", "source_kind", "is_archive", "file_length", "write_ticks",
                "converted_ortm_path", "converted_length", "converted_write_ticks",
                "mapset_id", "song_name", "title_romanized", "artist_name", "artist_romanized",
                "mapper", "source", "description", "tags", "language", "is_explicit",
                "bpm", "offset_ticks", "preview_time_ticks", "audio_file", "video_file",
                "video_start_ticks", "has_custom_hitsounds", "has_storyboard",
                "audio_entry_name", "background_entry_name", "background_files_json",
                "timing_points_json", "date_added_ticks",
                "state", "stamp", "read_by", "audio_is_key_sound", "video_entry_name"
            }));
            Assert.That(ReadColumns(conn, "charts"), Is.EquivalentTo(new[]
            {
                "id", "map_set_id", "chart_hash", "sort_order", "diff_id", "entry_name", "name",
                "overall_difficulty", "star_rating", "star_rating_nc", "star_rating_ht",
                "bg_file", "background_entry_name", "custom_keys_enabled",
                "number_row_enabled", "spacebar_enabled", "note_count", "tap_count",
                "hold_count", "catch_count", "mine_count", "typing_section_count", "length_ticks",
                "mode", "key_count", "scratch_mask", "earlier_chart_hash", "two_halves"
            }));
            Assert.That(ReadColumns(conn, "chart_ratings"), Is.EquivalentTo(new[]
            {
                "rating_key", "chart_hash", "rate", "mode", "key_count", "calc_id", "calc_version",
                "file_length", "write_ticks", "model_fingerprint", "official_version", "rr",
                "rr_status", "sr", "failed", "updated_utc"
            }));
            Assert.That(ReadColumns(conn, "plays"), Is.EquivalentTo(new[]
            {
                "id", "replay_path", "replay_sha256", "file_length", "write_ticks",
                "chart_hash", "online_map_id", "online_chart_id", "chart_name", "player",
                "played_at_utc", "game_version", "origin", "ruleset", "rules_version",
                "score", "accuracy", "accuracy_e5", "max_combo", "grade",
                "marvelous", "perfect", "great", "good", "bad", "miss",
                "judge_level", "overall_difficulty", "od_override", "playback_rate", "rate_permille",
                "mods", "audio_offset_ms", "visual_offset_ms", "release_offset_ms", "storyboard_visuals",
                "rhythm_score", "pp", "mean_error_ms", "unstable_rate",
                "r7_score", "r7_accuracy", "r7_accuracy_e5", "r7_grade",
                "r7_marvelous", "r7_perfect", "r7_great", "r7_good", "r7_bad", "r7_miss",
                "mode", "key_count", "scratch_mask", "r7_version", "rhythm_judge_level", "halves"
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
                InsertChart(conn, tx, setAId, "hash-a1", "Easy");
                InsertChart(conn, tx, setAId, "hash-a2", "Hard");
                InsertChart(conn, tx, setBId, "hash-b1", "Insane");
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
                InsertChartRating(conn, tx, "rtm:/songs/a/hard.rtm", 1.5, 31.0);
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
            Assert.That(CountRows(readConn, "chart_ratings"), Is.EqualTo(3));
            Assert.That(CountRows(readConn, "plays"), Is.EqualTo(2));
        }

        [Test]
        public void UnsupportedSchemaVersionThrowsInBothWritableAndReadOnlyModes()
        {
            string futureDir = Path.Combine(root, "future-schema");
            using (var seed = OpenRtDatabase.Open(futureDir))
            using (var conn = seed.CreateConnection())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = $"PRAGMA user_version = {OpenRtDatabase.CurrentSchemaVersion + 1};";
                cmd.ExecuteNonQuery();
            }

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

        [Test]
        public void SchemaV1ToV2MigrationZerosPlayWriteTicksAndAddsStandardizedJ4Index()
        {
            string legacyDir = Path.Combine(root, "legacy-v1");
            using (var seeded = OpenRtDatabase.Open(legacyDir))
            {
                seeded.ExecuteWriteTransaction((conn, tx) =>
                {
                    InsertPlay(conn, tx, "Replays/2026-07/legacy.ortr", "hash-legacy", 880_000, 97.5);
                    using var stampCmd = conn.CreateCommand();
                    stampCmd.Transaction = tx;
                    OldSchema.BackToVersion4(conn, tx);
                    stampCmd.CommandText = """
                        UPDATE plays SET write_ticks = 638700000000000000;
                        DROP INDEX IF EXISTS idx_plays_chart_j4_acc;
                        PRAGMA user_version = 1;
                        """;
                    stampCmd.ExecuteNonQuery();
                });
            }

            using var migrated = OpenRtDatabase.Open(legacyDir);
            using var verifyConn = migrated.CreateConnection();
            Assert.That(ScalarLong(verifyConn, "PRAGMA user_version;"), Is.EqualTo(OpenRtDatabase.CurrentSchemaVersion));
            Assert.That(ScalarLong(verifyConn, "SELECT write_ticks FROM plays WHERE replay_path = 'Replays/2026-07/legacy.ortr';"), Is.EqualTo(0L));
            Assert.That(ReadIndexColumns(verifyConn, "idx_plays_chart_r7_acc"), Is.EqualTo(new[] { "chart_hash", "r7_accuracy_e5", "r7_miss", "r7_score" }));
        }

        [Test]
        public void SchemaV3ToV4MigrationKeepsEveryRowAndMatchesANewDatabase()
        {
            string oldDir = Path.Combine(root, "version-3");
            using (var seeded = OpenRtDatabase.Open(oldDir))
            {
                // Version 4 only adds tables, so a version 3 file is a new one without them.
                seeded.ExecuteWriteTransaction((conn, tx) =>
                {
                    long setId = InsertMapSet(conn, tx, "set-1", "/tmp/set-1.rtm");
                    InsertChart(conn, tx, setId, "hash-1", "Normal");
                    InsertChartRating(conn, tx, "hash-1", 1.0, 24.5);
                    InsertPlay(conn, tx, "replays/play-1.ortr", "hash-1", 950_000, 98.5);
                    OldSchema.BackToVersion4(conn, tx);
                    using var downgrade = conn.CreateCommand();
                    downgrade.Transaction = tx;
                    downgrade.CommandText = "DROP TABLE song_state; DROP TABLE music_queue; DROP TABLE music_state; PRAGMA user_version = 3;";
                    downgrade.ExecuteNonQuery();
                });
            }

            const string schemaSql = "SELECT type || ' ' || name || ' ' || COALESCE(sql, '') FROM sqlite_master ORDER BY type, name;";
            List<string> fresh;
            using (var db = OpenRtDatabase.Open(Path.Combine(root, "new")))
            using (var conn = db.CreateConnection())
                fresh = ReadStrings(conn, schemaSql);

            // Twice: the second open finds version 4 and changes nothing.
            for (int open = 0; open < 2; open++)
            {
                using var db = OpenRtDatabase.Open(oldDir);
                using var conn = db.CreateConnection();
                Assert.That(ScalarLong(conn, "PRAGMA user_version;"), Is.EqualTo(OpenRtDatabase.CurrentSchemaVersion));
                Assert.That(ReadStrings(conn, schemaSql), Is.EqualTo(fresh));
                Assert.That(ScalarString(conn, "SELECT set_key FROM map_sets;"), Is.EqualTo("set-1"));
                Assert.That(ScalarString(conn, "SELECT chart_hash FROM charts;"), Is.EqualTo("hash-1"));
                Assert.That(ScalarString(conn, "SELECT rating_key FROM chart_ratings;"), Is.EqualTo("hash-1"));
                Assert.That(ScalarString(conn, "SELECT replay_path FROM plays;"), Is.EqualTo("replays/play-1.ortr"));
                Assert.That(CountRows(conn, "song_state"), Is.Zero);
            }
        }

        [Test]
        public void AnInterruptedMigrationToV4LeavesTheVersionThreeFileUntouched()
        {
            string dir = Path.Combine(root, "interrupted");
            using (var seeded = OpenRtDatabase.Open(dir))
            {
                seeded.ExecuteWriteTransaction((conn, tx) =>
                {
                    InsertPlay(conn, tx, "replays/play-1.ortr", "hash-1", 950_000, 98.5);
                    OldSchema.BackToVersion4(conn, tx);
                    using var downgrade = conn.CreateCommand();
                    downgrade.Transaction = tx;
                    // An index under the name of the last table stops the migration after it has made the first two.
                    downgrade.CommandText = "DROP TABLE song_state; DROP TABLE music_queue; DROP TABLE music_state; " +
                                            "CREATE INDEX music_state ON plays(id); PRAGMA user_version = 3;";
                    downgrade.ExecuteNonQuery();
                });
            }

            Assert.Throws<SqliteException>(() => OpenRtDatabase.Open(dir));

            var file = new SqliteConnectionStringBuilder { DataSource = OpenRtDatabase.PathIn(dir), Pooling = false };
            using (var conn = new SqliteConnection(file.ConnectionString))
            {
                conn.Open();
                Assert.That(ScalarLong(conn, "PRAGMA user_version;"), Is.EqualTo(3L));
                Assert.That(CountRows(conn, "sqlite_master", "name IN ('song_state', 'music_queue')"), Is.Zero);
                Assert.That(CountRows(conn, "plays"), Is.EqualTo(1));
                using var drop = conn.CreateCommand();
                drop.CommandText = "DROP INDEX music_state;";
                drop.ExecuteNonQuery();
            }

            using var reopened = OpenRtDatabase.Open(dir);
            using var migrated = reopened.CreateConnection();
            Assert.That(ScalarLong(migrated, "PRAGMA user_version;"), Is.EqualTo(OpenRtDatabase.CurrentSchemaVersion));
            Assert.That(CountRows(migrated, "song_state"), Is.Zero);
            Assert.That(CountRows(migrated, "plays"), Is.EqualTo(1));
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

        private static void InsertChart(SqliteConnection conn, SqliteTransaction tx, long mapSetId, string chartHash, string name)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO charts (map_set_id, chart_hash, name, overall_difficulty)
                VALUES ($mapSetId, $chartHash, $name, 7.0);
                """;
            cmd.Parameters.AddWithValue("$mapSetId", mapSetId);
            cmd.Parameters.AddWithValue("$chartHash", chartHash);
            cmd.Parameters.AddWithValue("$name", name);
            cmd.ExecuteNonQuery();
        }

        private static void InsertChartRating(SqliteConnection conn, SqliteTransaction tx, string ratingKey, double rate, double rr)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO chart_ratings (rating_key, rate, model_fingerprint, official_version, rr, rr_status, sr, failed, updated_utc)
                VALUES ($ratingKey, $rate, 'fp-v1', 'v1', $rr, 1, 4.5, 0, '2026-01-01T00:00:00Z');
                """;
            cmd.Parameters.AddWithValue("$ratingKey", ratingKey);
            cmd.Parameters.AddWithValue("$rate", rate);
            cmd.Parameters.AddWithValue("$rr", rr);
            cmd.ExecuteNonQuery();
        }

        private static void InsertPlay(SqliteConnection conn, SqliteTransaction tx, string replayPath, string chartHash, long score, double j4Accuracy)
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
                    380, 100, 15, 5, 0, 0, $j4Accuracy
                );
                """;
            cmd.Parameters.AddWithValue("$replayPath", replayPath);
            cmd.Parameters.AddWithValue("$chartHash", chartHash);
            cmd.Parameters.AddWithValue("$score", score);
            cmd.Parameters.AddWithValue("$j4Accuracy", j4Accuracy);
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