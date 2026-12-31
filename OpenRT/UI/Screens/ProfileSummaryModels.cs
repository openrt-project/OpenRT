using System;
using System.Collections.Generic;
using System.Globalization;
using OpenRT.Accounts;
using OpenRT.Beatmaps;
using OpenRT.Localization;

namespace OpenRT.UI.Screens
{
    /// <summary>Explicit four-state loading lifecycle of the profile page.</summary>
    public enum ProfileLoadState
    {
        Idle = 0,
        Loading = 1,
        Success = 2,
        Error = 3
    }

    /// <summary>Single named skillset value supplied for a chart play by an <see cref="IProfileSkillsetProvider"/>.</summary>
    public readonly record struct ProfileSkillsetValue(string Label, double Value);

    /// <summary>
    /// Decoupled lookup for per-chart skillset ratings used by <see cref="ProfileSummaryService"/> to aggregate
    /// mode skillset bars without coupling the profile UI directly to a specific rating calculator or cache.
    /// </summary>
    public interface IProfileSkillsetProvider
    {
        /// <summary>
        /// Returns per-skillset values for the specified chart play, or null/empty when skillset data is unavailable.
        /// <paramref name="ratingHash"/> is the <see cref="OpenRT.Rating.RatingHash"/> of the chart it was judged on.
        /// </summary>
        IReadOnlyList<ProfileSkillsetValue>? GetSkillsets(
            string chartHash,
            string ratingHash,
            KeymodeKey keymode,
            double playbackRate,
            double accuracyPercent);
    }

    /// <summary>The names skillset bars are kept under, in display order; the page draws the words for them.</summary>
    public static class ProfileSkillsetLabels
    {
        public const string Stream = "Stream";
        public const string Jumpstream = "Jumpstream";
        public const string Handstream = "Handstream";
        public const string Stamina = "Stamina";
        public const string Jack = "Jack";
        public const string Chordjack = "Chordjack";
        public const string Technical = "Technical";
        public const string Scratch = "Scratch";

        /// <summary>Seven VSRG skillsets shown for non-scratch keymodes (4K, 6K, 7K, etc.).</summary>
        public static IReadOnlyList<string> VsrgNonScratch { get; } = new[]
        {
            Stream, Jumpstream, Handstream, Stamina, Jack, Chordjack, Technical
        };

        /// <summary>Eight VSRG skillsets shown for scratch-enabled keymodes (7K+1, 5K+1, etc.).</summary>
        public static IReadOnlyList<string> VsrgScratch { get; } = new[]
        {
            Stream, Jumpstream, Handstream, Stamina, Jack, Chordjack, Technical, Scratch
        };

        /// <summary>Turns known skillset identifiers (such as <c>JackSpeed</c>) into the names the bars are kept under.</summary>
        public static string Normalize(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string trimmed = raw.Trim();
            if (trimmed.Equals("JackSpeed", StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("Jack", StringComparison.OrdinalIgnoreCase))
                return Jack;
            if (trimmed.Equals(Stream, StringComparison.OrdinalIgnoreCase)) return Stream;
            if (trimmed.Equals(Jumpstream, StringComparison.OrdinalIgnoreCase)) return Jumpstream;
            if (trimmed.Equals(Handstream, StringComparison.OrdinalIgnoreCase)) return Handstream;
            if (trimmed.Equals(Stamina, StringComparison.OrdinalIgnoreCase)) return Stamina;
            if (trimmed.Equals(Chordjack, StringComparison.OrdinalIgnoreCase)) return Chordjack;
            if (trimmed.Equals(Technical, StringComparison.OrdinalIgnoreCase)) return Technical;
            if (trimmed.Equals(Scratch, StringComparison.OrdinalIgnoreCase)) return Scratch;
            return trimmed;
        }
    }

    /// <summary>One aggregated skillset bar displayed in the profile breakdown panel.</summary>
    public sealed record ProfileSkillsetBar(string Label, double Value, double FillFraction)
    {
        public bool HasValue => double.IsFinite(Value) && Value > 0.0;

        public string FormattedValue => HasValue
            ? Value.ToString("0.00", CultureInfo.InvariantCulture)
            : "--";
    }

    /// <summary>One distinct-chart best play row in the profile Top Plays list.</summary>
    public sealed record ProfileTopPlayRow(
        int Rank,
        string ChartHash,
        string ChartTitle,
        string Grade,
        double Accuracy,
        double PerformanceRating,
        double PlaybackRate,
        string Mods,
        string PlayedAtUtc,
        long Score,
        int MaxCombo,
        string ReplayPath)
    {
        /// <summary>The <see cref="OpenRT.Rating.RatingHash"/> of the chart the play was judged on, or empty.</summary>
        public string RatingHash { get; init; } = "";

        /// <summary>Whether the library holds the play's source chart under a newer reading's notes identity.</summary>
        public bool IsEarlierReading { get; init; }

        /// <summary>Packed per-play skillset snapshot from <c>plays.chart_skillsets</c>, or null.</summary>
        internal byte[]? ChartSkillsets { get; init; }

        /// <summary>JSON slot key array from <c>rating_calculators.slots</c> for <see cref="ChartSkillsets"/>.</summary>
        internal string? CalculatorSlotsJson { get; init; }

        /// <summary>Decimal precision from <c>rating_calculators.decimals</c> for <see cref="ChartSkillsets"/>.</summary>
        internal int CalculatorDecimals { get; init; } = 2;

        /// <summary>The layout the play was recorded in, or <c>default</c> when unspecified.</summary>
        internal KeymodeKey PlayedIn { get; init; }

        public string FormattedAccuracy => double.IsFinite(Accuracy)
            ? Texts.Common.PercentValue(Math.Clamp(Accuracy, 0.0, 100.0).ToString("0.00", CultureInfo.InvariantCulture))
            : "--";
    }

    /// <summary>One mode tab shown in the profile page.</summary>
    public readonly record struct ProfileModeTab(KeymodeKey Keymode, long PlayCount)
    {
        public string Label => TextNames.Mode(Keymode);
    }

    /// <summary>Player identity shown in the profile page.</summary>
    public sealed record ProfilePlayerIdentity(
        string DisplayName,
        string? AvatarPath = null,
        long AvatarWriteTicks = 0,
        bool IsSignedIn = false,
        string? LocalProfileName = null)
    {
        public static ProfilePlayerIdentity Default { get; } = new("");

        public string EffectiveName => string.IsNullOrWhiteSpace(DisplayName) ? Texts.Common.PlayerUnnamed() : DisplayName.Trim();

        /// <summary>
        /// Local profile name shown beside the signed-in badge when signed in under a case-insensitively different local name;
        /// otherwise null.
        /// </summary>
        public string? DistinctLocalProfileName
        {
            get
            {
                if (!IsSignedIn || string.IsNullOrWhiteSpace(LocalProfileName)) return null;
                string trimmed = LocalProfileName.Trim();
                return string.Equals(trimmed, EffectiveName, StringComparison.OrdinalIgnoreCase) ? null : trimmed;
            }
        }

        /// <summary>Builds a resolved <see cref="ProfilePlayerIdentity"/> from the active account state and local profile name.</summary>
        public static ProfilePlayerIdentity Build(
            AccountState? accountState,
            string? localPlayerName,
            string? avatarPath = null,
            long avatarWriteTicks = 0)
        {
            var resolved = PlayerDisplayIdentity.Resolve(accountState, localPlayerName);
            return new ProfilePlayerIdentity(
                resolved.PrimaryName,
                avatarPath,
                avatarWriteTicks,
                resolved.IsSignedIn,
                resolved.LocalProfileName);
        }
    }

    /// <summary>Aggregated statistics, skillset bars, and distinct-chart top plays for one partitioned keymode.</summary>
    public sealed record ProfileModeSummary(
        KeymodeKey Keymode,
        long TotalPlays,
        double? OverallRating,
        double? AverageAccuracy,
        double? BestAccuracy,
        IReadOnlyList<ProfileSkillsetBar> Skillsets,
        IReadOnlyList<ProfileTopPlayRow> TopPlays)
    {
        /// <summary>When the first saved play of any mode was made, or null without one.</summary>
        public DateTime? PlayingSinceUtc { get; init; }

        public string ModeLabel => TextNames.Mode(Keymode);
        public bool HasPlays => TotalPlays > 0;
        public bool HasOverallRating => OverallRating is double r && double.IsFinite(r) && r > 0.0;

        public string FormattedOverallRating => HasOverallRating
            ? Texts.Common.RatingValue(OverallRating!.Value.ToString("0.00", CultureInfo.InvariantCulture))
            : Texts.Common.RatingMissing();
    }
}
