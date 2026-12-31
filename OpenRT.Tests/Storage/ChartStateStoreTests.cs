using System;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Storage;

namespace OpenRT.Tests.Storage
{
    [TestFixture]
    public class ChartStateStoreTests
    {
        private const string HashA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private const string HashB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-chart-state-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        [Test]
        public void RoundTripPersistsPerDifficultyOffsetsAndNormalizesHexCase()
        {
            using (var db = OpenRtDatabase.Open(root))
            {
                var store = new ChartStateStore(db);
                Assert.That(store.GetAudioOffset(HashA), Is.EqualTo(0));
                Assert.That(store.TrySetAudioOffset(HashA.ToUpperInvariant(), 25), Is.True);
                Assert.That(store.TrySetAudioOffset(HashB, -15), Is.True);
                Assert.That(store.GetAudioOffset(HashA), Is.EqualTo(25));
                Assert.That(store.GetAudioOffset(HashB), Is.EqualTo(-15));
            }

            using (var reopened = OpenRtDatabase.Open(root))
            {
                var store = new ChartStateStore(reopened);
                var all = store.LoadAudioOffsets();
                Assert.That(all.Count, Is.EqualTo(2));
                Assert.That(all[HashA], Is.EqualTo(25));
                Assert.That(all[HashB], Is.EqualTo(-15));
            }
        }

        [Test]
        public void ClampsOffsetsToAllowedRange()
        {
            using var db = OpenRtDatabase.Open(root);
            var store = new ChartStateStore(db);

            Assert.That(store.TrySetAudioOffset(HashA, 999), Is.True);
            Assert.That(store.TrySetAudioOffset(HashB, -1200), Is.True);

            Assert.That(store.GetAudioOffset(HashA), Is.EqualTo(ChartStateStore.MaxAudioOffsetMs));
            Assert.That(store.GetAudioOffset(HashB), Is.EqualTo(ChartStateStore.MinAudioOffsetMs));

            var all = store.LoadAudioOffsets();
            Assert.That(all[HashA], Is.EqualTo(500));
            Assert.That(all[HashB], Is.EqualTo(-500));
        }

        [Test]
        public void SettingZeroDeletesStoredRow()
        {
            using var db = OpenRtDatabase.Open(root);
            var store = new ChartStateStore(db);

            Assert.That(store.TrySetAudioOffset(HashA, 35), Is.True);
            Assert.That(store.GetAudioOffset(HashA), Is.EqualTo(35));

            Assert.That(store.TrySetAudioOffset(HashA, 0), Is.True);
            Assert.That(store.GetAudioOffset(HashA), Is.EqualTo(0));
            Assert.That(store.LoadAudioOffsets(), Is.Empty);

            using var conn = db.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM chart_state;";
            Assert.That(Convert.ToInt64(cmd.ExecuteScalar()), Is.EqualTo(0));
        }

        [Test]
        public void SurvivesMapSetDeletionAndReimport()
        {
            using var db = OpenRtDatabase.Open(root);
            var store = new ChartStateStore(db);

            db.ExecuteWriteTransaction((conn, tx) =>
            {
                using var setCmd = conn.CreateCommand();
                setCmd.Transaction = tx;
                setCmd.CommandText = """
                    INSERT INTO map_sets (set_key, source_path, is_archive, file_length, write_ticks, song_name)
                    VALUES ('set-1', '/songs/set-1.ortm', 1, 1024, 100, 'Song');
                    SELECT last_insert_rowid();
                    """;
                long setId = Convert.ToInt64(setCmd.ExecuteScalar());

                using var chartCmd = conn.CreateCommand();
                chartCmd.Transaction = tx;
                chartCmd.CommandText = """
                    INSERT INTO charts (map_set_id, sort_order, chart_hash, name, overall_difficulty)
                    VALUES ($setId, 0, $hash, 'Hard', 8.0);
                    """;
                chartCmd.Parameters.AddWithValue("$setId", setId);
                chartCmd.Parameters.Add("$hash", Microsoft.Data.Sqlite.SqliteType.Blob).Value = Convert.FromHexString(HashA);
                chartCmd.ExecuteNonQuery();
            });

            Assert.That(store.TrySetAudioOffset(HashA, -20), Is.True);

            db.ExecuteWriteTransaction((conn, tx) =>
            {
                using var delCmd = conn.CreateCommand();
                delCmd.Transaction = tx;
                delCmd.CommandText = "DELETE FROM map_sets;";
                delCmd.ExecuteNonQuery();
            });

            Assert.That(store.GetAudioOffset(HashA), Is.EqualTo(-20));
            Assert.That(store.LoadAudioOffsets()[HashA], Is.EqualTo(-20));
        }

        [Test]
        public async Task QueuedWritesCommitAsynchronouslyAndReportSettled()
        {
            using var db = OpenRtDatabase.Open(root);
            using var queue = new DatabaseWriteQueue(db);
            var store = new ChartStateStore(db, queue);
            var settled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            Assert.That(store.TrySetAudioOffset(HashA, 15, ok => settled.TrySetResult(ok)), Is.True);
            await queue.FlushAsync();

            Assert.That(await settled.Task, Is.True);
            Assert.That(store.GetAudioOffset(HashA), Is.EqualTo(15));
        }

        [Test]
        public void RejectsInvalidHashesAndReadOnlyDatabases()
        {
            using (var db = OpenRtDatabase.Open(root))
            {
                var store = new ChartStateStore(db);
                Assert.That(ChartStateStore.NormalizeChartHash(null), Is.Null);
                Assert.That(ChartStateStore.NormalizeChartHash("aabbccdd"), Is.Null);
                Assert.That(ChartStateStore.NormalizeChartHash(HashA + "00"), Is.Null);
                Assert.That(ChartStateStore.NormalizeChartHash(HashA.ToUpperInvariant()), Is.EqualTo(HashA));

                Assert.That(store.TrySetAudioOffset(null, 10), Is.False);
                Assert.That(store.TrySetAudioOffset("", 10), Is.False);
                Assert.That(store.TrySetAudioOffset("abc", 10), Is.False);
                Assert.That(store.TrySetAudioOffset("aabbccdd", 10), Is.False);
                Assert.That(store.TrySetAudioOffset("not-hex!", 10), Is.False);
                Assert.That(store.GetAudioOffset("aabbccdd"), Is.EqualTo(0));
                Assert.That(store.GetAudioOffset("not-hex!"), Is.EqualTo(0));
                Assert.That(store.TrySetAudioOffset(HashA, 10), Is.True);

                Assert.That(() => db.ExecuteWriteTransaction((conn, tx) =>
                {
                    using var cmd = conn.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = "INSERT INTO chart_state (chart_hash, audio_offset_ms) VALUES (X'aabbccdd', 5);";
                    cmd.ExecuteNonQuery();
                }), Throws.TypeOf<Microsoft.Data.Sqlite.SqliteException>());
            }

            using var ro = OpenRtDatabase.Open(root, writable: false);
            var roStore = new ChartStateStore(ro);
            Assert.That(roStore.GetAudioOffset(HashA), Is.EqualTo(10));
            Assert.That(roStore.TrySetAudioOffset(HashA, 20), Is.False);
            Assert.That(roStore.GetAudioOffset(HashA), Is.EqualTo(10));
        }

        [Test]
        public void FormatsSignedMillisecondsUsingLocalizedUnit()
        {
            Assert.That(ChartStateStore.FormatSignedMilliseconds(0), Is.EqualTo(Texts.Common.TimeMilliseconds("0")));
            Assert.That(ChartStateStore.FormatSignedMilliseconds(15), Is.EqualTo(Texts.Common.TimeMilliseconds("+15")));
            Assert.That(ChartStateStore.FormatSignedMilliseconds(-5), Is.EqualTo(Texts.Common.TimeMilliseconds("-5")));
        }
    }
}
