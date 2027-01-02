namespace OpenRT.Storage
{
    internal sealed partial record DatabaseSchema
    {
        // rating_calculators registers immutable calculator metadata (id, version, revision, engine, scale, decimals, slots,
        // model_sha256). chart_ratings stores one packed row per (calc_key, rating_key) and omits a foreign key to charts so
        // cached ratings survive map_sets/charts rebuilds and keep calculators partitioned by layout.
        internal const string RatingsTablesSql = """
            CREATE TABLE rating_calculators (
                calc_key INTEGER PRIMARY KEY,
                calc_id TEXT NOT NULL,
                calc_version TEXT NOT NULL,
                revision INTEGER NOT NULL DEFAULT 0,
                engine TEXT NOT NULL,
                scale TEXT NOT NULL,
                decimals INTEGER NOT NULL DEFAULT 2,
                slots TEXT NOT NULL,
                model_sha256 TEXT NOT NULL,
                UNIQUE (calc_id, calc_version, revision)
            ) STRICT;

            CREATE TABLE chart_ratings (
                calc_key INTEGER NOT NULL REFERENCES rating_calculators(calc_key),
                rating_key BLOB NOT NULL,
                main_blob BLOB NOT NULL,
                skill_blob BLOB,
                file_length INTEGER NOT NULL DEFAULT 0,
                write_ticks INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (calc_key, rating_key),
                CHECK (length(rating_key) IN (16, 32))
            ) STRICT, WITHOUT ROWID;
            """;
    }
}
