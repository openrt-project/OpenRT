using System;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Storage
{
    /// <summary>Cached file size and UTC write timestamp for an indexed <c>.ortr</c> replay.</summary>
    public readonly record struct PlayFileStamp(long FileLength, long WriteTicks);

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
        public long J4Score { get; init; }
        public double J4Accuracy { get; init; }
        public long J4AccuracyE5 { get; init; }
        public string J4Grade { get; init; } = "";
        public int J4Marvelous { get; init; }
        public int J4Perfect { get; init; }
        public int J4Great { get; init; }
        public int J4Good { get; init; }
        public int J4Bad { get; init; }
        public int J4Miss { get; init; }
    }
}
