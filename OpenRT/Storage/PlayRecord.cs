using System;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Rating;

namespace OpenRT.Storage
{
    /// <summary>An indexed play that needs R7 judging or a rating refresh.</summary>
    public readonly record struct PlayWithoutR7(
        string ReplayPath,
        string ChartHash,
        string? ChartName,
        string ReplaySha256,
        long? FirstTicks = null,
        double OverallDifficulty = 5.0,
        GameMode Mode = GameMode.Typing,
        bool NeedsR7 = true,
        bool NeedsRhythmRating = false,
        bool NeedsOfficialRating = false);

    /// <summary>
    /// Cached file size and UTC write timestamp for an indexed <c>.ortr</c> replay, and the hash of the replay itself.
    /// </summary>
    public readonly record struct PlayFileStamp(long FileLength, long WriteTicks, string ReplaySha256);

    /// <summary>The file of an indexed play as it is now, for the row that was saved under <paramref name="FromPath"/>.</summary>
    public readonly record struct PlayFileChange(string FromPath, string ReplayPath, long FileLength, long WriteTicks);

    /// <summary>How often one chart was played and when last (UTC); the time is null when no stored one can be read.</summary>
    public readonly record struct ChartPlays(int Count, DateTime? LastPlayedUtc);

    /// <summary>
    /// One row of the SQLite <c>plays</c> table in <see cref="OpenRtDatabase"/>, mapping every stored
    /// column for a saved or indexed <c>.ortr</c> play.
    /// </summary>
    public sealed record PlayRecord
    {
        public long Id { get; init; }
        public string ReplayPath { get; init; } = "";
        public string ReplaySha256 { get; init; } = "";
        public long FileLength { get; init; }
        public long WriteTicks { get; init; }
        public string ChartHash { get; init; } = "";
        /// <summary>When the first note of the chart started in the play (<see cref="OrtrReplay.FirstTicks"/>), or null when its replay does not say.</summary>
        public long? FirstTicks { get; init; }
        /// <summary>
        /// The <see cref="BeatmapDifficulty.RatingHash"/> of the chart the play was judged on, which tells apart the ratings of
        /// charts with one identity; empty while the chart is missing.
        /// </summary>
        public string RatingHash { get; init; } = "";
        /// <summary>64 lowercase hex SHA-256 of the source chart file bytes when the play was made, or empty.</summary>
        public string SourceFileSha256 { get; init; } = "";
        /// <summary>Dated chart-reading version that produced the chart when the play was made, or empty.</summary>
        public string ReadingVersion { get; init; } = "";
        /// <summary>Multi-chart selector inside the source file (for <c>.sm</c>/<c>.ssc</c>) when the play was made, or empty.</summary>
        public string SourceChart { get; init; } = "";
        /// <summary>32 lowercase hex MD5 of the BMS/BME/BML/PMS chart file when the play was made, or empty.</summary>
        public string BmsMd5 { get; init; } = "";
        /// <summary>32 lowercase hex random local profile id of the player who made the play, or empty.</summary>
        public string ProfileId { get; init; } = "";

        /// <summary>
        /// Whether this play belongs to an earlier reading of a chart whose current notes identity is
        /// <paramref name="currentChartHash"/>.
        /// </summary>
        public bool IsEarlierReadingOf(string? currentChartHash) =>
            !string.IsNullOrEmpty(ChartHash)
            && (!string.IsNullOrEmpty(currentChartHash)
                ? !string.Equals(ChartHash, currentChartHash, StringComparison.OrdinalIgnoreCase)
                : !string.IsNullOrEmpty(SourceFileSha256));
        public GameMode Mode { get; init; } = GameMode.Typing;
        public int KeyCount { get; init; } = FormatKeys.KeyCount;
        public ulong ScratchMask { get; init; }
        /// <summary>
        /// 1 or 2 halves of the lanes the play was played in, stored only where lanes and scratches do not say it
        /// (<see cref="KeymodeKey.StoredHalves"/>), else 0.
        /// </summary>
        public int Halves { get; init; }
        /// <summary>The keymode the play was played in (<see cref="KeymodeKey.OfPlay"/>).</summary>
        public KeymodeKey PlayedIn => KeymodeKey.OfPlay(Mode, KeyCount, ScratchMask, Halves);
        public string? OnlineMapId { get; init; }
        public string? OnlineChartId { get; init; }
        public string? ChartName { get; init; }
        public string? Player { get; init; }
        public string PlayedAtUtc { get; init; } = "";
        public string GameVersion { get; init; } = "";
        public int Origin { get; init; }
        public int Ruleset { get; init; }
        /// <summary>Dated version of the judging rule that produced this play's result, or empty.</summary>
        public string RulesVersion { get; init; } = "";
        public long Score { get; init; }
        public double Accuracy { get; init; }
        public long AccuracyE5 { get; init; }
        public int MaxCombo { get; init; }
        public string Grade { get; init; } = "";
        public int Marvelous { get; init; }
        public int Perfect { get; init; }
        public int Great { get; init; }
        public int Good { get; init; }
        public int Bad { get; init; }
        public int Miss { get; init; }
        public int? JudgeLevel { get; init; }
        public double OverallDifficulty { get; init; }
        public double? OdOverride { get; init; }
        public double PlaybackRate { get; init; } = 1.0;
        public int RatePermille { get; init; } = 1000;
        public string Mods { get; init; } = "";
        public long AudioOffsetMs { get; init; }
        public long VisualOffsetMs { get; init; }
        public long ReleaseOffsetMs { get; init; }
        public bool? StoryboardVisuals { get; init; }
        public double? RhythmScore { get; init; }
        public double? Pp { get; init; }
        public double? MeanErrorMs { get; init; }
        public double? UnstableRate { get; init; }
        /// <summary>The Rhythm Judge level the play was made with; null under any other rules.</summary>
        public int? RhythmJudgeLevel { get; init; }

        /// <summary>
        /// The dated <see cref="R7Evaluator.Version"/> that judged the play at R7, empty while it has not been (its chart is
        /// missing or the judging failed), or <see cref="R7Evaluator.FailedVersion"/> once that version's judging of an old
        /// play has failed so it is not tried again. A play counts for ratings only with a <see cref="R7Grade"/>.
        /// </summary>
        public string R7Version { get; init; } = "";

        /// <summary>Dated version of the chart difficulty calculator behind <see cref="RhythmScore"/>, or empty.</summary>
        public string ChartRatingVersion { get; init; } = "";

        /// <summary>Dated version of the play rating formula behind <see cref="RhythmScore"/>, or empty.</summary>
        public string PlayRatingVersion { get; init; } = "";

        /// <summary>Dated version of the official rating formula behind <see cref="Pp"/>, or empty.</summary>
        public string OfficialRatingVersion { get; init; } = "";

        /// <summary>Foreign key into <c>rating_calculators</c> for the snapshot in <see cref="ChartRating"/> and <see cref="ChartSkillsets"/>.</summary>
        public long? RatingCalcKey { get; init; }

        /// <summary>Calculator metadata resolved into <see cref="RatingCalcKey"/> when persisting through <see cref="PlayStore"/>.</summary>
        public CalcInfo? RatingCalculator { get; init; }

        /// <summary>Chart difficulty at the played speed in <c>10^-decimals</c> (null when unrated).</summary>
        public int? ChartRating { get; init; }

        /// <summary>Packed per-slot chart skillset snapshot (<c>u16</c> slot mask + varints in <c>10^-decimals</c>), or null.</summary>
        public byte[]? ChartSkillsets { get; init; }

        public long R7Score { get; init; }
        public double R7Accuracy { get; init; }
        public long R7AccuracyE5 { get; init; }

        /// <summary>The grade at R7; empty when the play has no R7 result.</summary>
        public string R7Grade { get; init; } = "";

        public int R7Marvelous { get; init; }
        public int R7Perfect { get; init; }
        public int R7Great { get; init; }
        public int R7Good { get; init; }
        public int R7Bad { get; init; }
        public int R7Miss { get; init; }

        /// <summary>
        /// Whether the play has a result at R7 and none as it was played, as a converted replay of another game does. Such a
        /// play shows its R7 result wherever a played one would stand.
        /// </summary>
        public bool HasOnlyR7 => Grade.Length == 0 && R7Grade.Length > 0;
    }
}
