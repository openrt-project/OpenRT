using System;
using OpenRT.Configuration;

namespace OpenRT.Updates
{
    /// <summary>When the game asks for the newest release, and which version it tells the player about.</summary>
    public static class UpdateRules
    {
        /// <summary>The least time between two questions, restarts of the game included.</summary>
        public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);

        /// <summary>The page that lists every release, for a game that has to be updated and knows no newer version.</summary>
        public const string AllReleasesPage = "https://github.com/openrt-project/OpenRT/releases";

        private const string ReleasePages = AllReleasesPage + "/tag/v";

        /// <summary>Whether <paramref name="runningVersion"/> is a build between releases.</summary>
        public static bool IsDevelopmentBuild(string runningVersion) => runningVersion.EndsWith(".dev", StringComparison.Ordinal);

        /// <summary>Whether this build asks at all: the player's choice, or for a player who made none, only a release does.</summary>
        public static bool Asks(UpdateCheckChoice choice, string runningVersion) => choice switch
        {
            UpdateCheckChoice.On => true,
            UpdateCheckChoice.Off => false,
            _ => !IsDevelopmentBuild(runningVersion)
        };

        /// <summary>
        /// Whether a day has passed since <paramref name="lastAsked"/>; true when the game has never asked. A time more than
        /// a day ahead of <paramref name="now"/> counts too, so a clock that was once set wrong does not stop the checks.
        /// </summary>
        public static bool IsCheckDue(DateTimeOffset? lastAsked, DateTimeOffset now) =>
            lastAsked is not { } asked || (now - asked).Duration() >= CheckInterval;

        /// <summary>
        /// The version to tell the player about: <paramref name="newest"/> when it is newer than <paramref name="running"/>
        /// and newer than the version the player dismissed; otherwise null.
        /// </summary>
        public static SemanticVersion? VersionToAnnounce(string running, string? newest, string? dismissed)
        {
            if (!SemanticVersion.TryParse(running, out var current) || !SemanticVersion.TryParse(newest, out var latest)) return null;
            if (latest.CompareTo(current) <= 0) return null;
            if (SemanticVersion.TryParse(dismissed, out var seen) && latest.CompareTo(seen) <= 0) return null;
            return latest;
        }

        /// <summary>The page of the release of <paramref name="version"/>, built from the parsed version and nothing else.</summary>
        public static string ReleasePage(SemanticVersion version) => ReleasePages + version;
    }
}
