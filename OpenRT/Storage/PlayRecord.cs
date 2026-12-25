using System;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Storage
{
    /// <summary>An indexed play that has not been judged at R7 yet.</summary>
    public readonly record struct PlayWithoutP7(string ReplayPath, string ChartHash, string ReplaySha256);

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
        public GameMode Mode { get; init; } = GameMode.Typing;
        public int KeyCount { get; init; } = FormatKeys.KeyCount;
        public ulong ScratchMask { get; init; }
        public string? OnlineMapId { get; init; }
        public string? OnlineChartId { get; init; }
        public string? ChartName { get; init; }
        public string? Player { get; init; }
        public string PlayedAtUtc { get; init; } = "";
        public string GameVersion { get; init; } = "";
        public int Origin { get; init; }
        public int Ruleset { get; init; }
        public int RulesVersion { get; init; } = 1;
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
        /// <summary>The Pulse level the play was made with; null under any other rules.</summary>
        public int? PulseLevel { get; init; }

        /// <summary>
        /// The <see cref="P7Evaluator.Version"/> that judged the play at R7, or 0 while it has not been: its chart is
        /// missing or the judging failed. The database holds the version negated once that version's judging of an old play
        /// has failed, so that it is not tried again. A play counts for ratings only with a <see cref="P7Grade"/>.
        /// </summary>
        public int P7Version { get; init; }

        public long P7Score { get; init; }
        public double P7Accuracy { get; init; }
        public long P7AccuracyE5 { get; init; }

        /// <summary>The grade at R7; empty when the play has no R7 result.</summary>
        public string P7Grade { get; init; } = "";

        public int P7Marvelous { get; init; }
        public int P7Perfect { get; init; }
        public int P7Great { get; init; }
        public int P7Good { get; init; }
        public int P7Bad { get; init; }
        public int P7Miss { get; init; }

        /// <summary>
        /// Whether the play has a result at R7 and none as it was played, as a converted replay of another game does. Such a
        /// play shows its R7 result wherever a played one would stand.
        /// </summary>
        public bool HasOnlyP7 => Grade.Length == 0 && P7Grade.Length > 0;
    }
}
