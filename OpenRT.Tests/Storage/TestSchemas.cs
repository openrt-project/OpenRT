using System.Globalization;
using Microsoft.Data.Sqlite;
using OpenRT.Storage;

namespace OpenRT.Tests.Storage
{
    /// <summary>Two made-up versions of the database, for tests of an upgrade from one version to the next.</summary>
    internal static class TestSchemas
    {
        /// <summary>A version after any that the game has.</summary>
        public const int FarAhead = 2147123101;

        /// <summary>The index that the step to <see cref="Later"/> makes last. Something else of this name stops the step.</summary>
        public const string LastIndex = "idx_plays_made_up";

        private const string Step = "ALTER TABLE plays ADD COLUMN made_up INTEGER NOT NULL DEFAULT 7; CREATE INDEX idx_plays_made_up ON plays(made_up);";

        public static DatabaseSchema Earlier { get; } = new(2026010101, DatabaseSchema.Current.Tables, []);

        public static DatabaseSchema Later { get; } = new(2026010102, Earlier.Tables + Step, [new UpgradeStep(Earlier.Version, Step)]);

        /// <summary>Gives the database file another version and changes nothing else in it.</summary>
        public static void SetVersion(string path, int version)
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = string.Create(CultureInfo.InvariantCulture, $"PRAGMA user_version = {version};");
            command.ExecuteNonQuery();
        }
    }
}
