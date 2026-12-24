using Microsoft.Data.Sqlite;

namespace OpenRT.Tests.Storage
{
    /// <summary>Turns a database of the current schema into one of an older schema, for tests of the upgrade.</summary>
    internal static class OldSchema
    {
        /// <summary>
        /// Schema 5: <c>map_sets</c> and <c>charts</c> without the columns of the song library. The user version is set
        /// to 5.
        /// </summary>
        public static void BackToVersion5(SqliteConnection connection, SqliteTransaction transaction)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                ALTER TABLE map_sets DROP COLUMN state;
                ALTER TABLE map_sets DROP COLUMN stamp;
                ALTER TABLE map_sets DROP COLUMN read_by;
                ALTER TABLE map_sets DROP COLUMN audio_is_key_sound;
                ALTER TABLE map_sets DROP COLUMN video_entry_name;
                ALTER TABLE charts DROP COLUMN earlier_chart_hash;
                PRAGMA user_version = 5;
                """;
            command.ExecuteNonQuery();
        }

        /// <summary>
        /// Schema 4: the <c>plays</c> table with its J4 columns and their indexes, and neither <c>p7_version</c> nor
        /// <c>pulse_level</c>. The user version is set to 4.
        /// </summary>
        public static void BackToVersion4(SqliteConnection connection, SqliteTransaction transaction)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                DROP INDEX IF EXISTS idx_plays_chart_p7;
                DROP INDEX IF EXISTS idx_plays_chart_p7_acc;
                DROP INDEX IF EXISTS idx_plays_chart_std_rank;
                ALTER TABLE plays DROP COLUMN pulse_level;
                ALTER TABLE plays DROP COLUMN p7_version;
                ALTER TABLE plays RENAME COLUMN p7_score TO j4_score;
                ALTER TABLE plays RENAME COLUMN p7_accuracy TO j4_accuracy;
                ALTER TABLE plays RENAME COLUMN p7_accuracy_e5 TO j4_accuracy_e5;
                ALTER TABLE plays RENAME COLUMN p7_grade TO j4_grade;
                ALTER TABLE plays RENAME COLUMN p7_marvelous TO j4_marvelous;
                ALTER TABLE plays RENAME COLUMN p7_perfect TO j4_perfect;
                ALTER TABLE plays RENAME COLUMN p7_great TO j4_great;
                ALTER TABLE plays RENAME COLUMN p7_good TO j4_good;
                ALTER TABLE plays RENAME COLUMN p7_bad TO j4_bad;
                ALTER TABLE plays RENAME COLUMN p7_miss TO j4_miss;
                CREATE INDEX idx_plays_chart_j4 ON plays(chart_hash, j4_score DESC, j4_accuracy_e5 DESC);
                CREATE INDEX idx_plays_chart_j4_acc ON plays(chart_hash, j4_accuracy_e5 DESC, j4_miss ASC, j4_score DESC);
                CREATE INDEX idx_plays_chart_std_rank ON plays(
                    chart_hash,
                    (CASE WHEN j4_grade != '' THEN j4_accuracy_e5 ELSE accuracy_e5 END) DESC,
                    (CASE WHEN j4_grade != '' THEN j4_miss ELSE miss END) ASC,
                    (CASE WHEN j4_grade != '' THEN j4_score ELSE score END) DESC,
                    score DESC,
                    played_at_utc DESC
                );
                PRAGMA user_version = 4;
                """;
            command.ExecuteNonQuery();
        }
    }
}
