using System;
using System.Reflection;

namespace OpenRT.Formats
{
    /// <summary>
    /// Reads the running OpenRT version from assembly informational metadata for format headers such as
    /// <c>replay.cbor</c>.
    /// </summary>
    public static class GameVersion
    {
        /// <summary>Version used when an assembly carries no informational version attribute.</summary>
        public const string Fallback = "0.0.0";

        /// <summary>OpenRT's version without build metadata (<c>+sha</c>).</summary>
        public static string Current { get; } = FromAssembly(typeof(GameVersion).Assembly);

        /// <summary>
        /// Reads <see cref="AssemblyInformationalVersionAttribute"/> from <paramref name="assembly"/> and strips any
        /// <c>+metadata</c> suffix, falling back to <see cref="Fallback"/> when missing or blank.
        /// </summary>
        public static string FromAssembly(Assembly? assembly)
        {
            string? raw = assembly?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            return StripBuildMetadata(raw);
        }

        /// <summary>
        /// Strips any <c>+sha</c> SemVer build-metadata suffix from <paramref name="informationalVersion"/>,
        /// returning <see cref="Fallback"/> when null, empty, or containing only metadata.
        /// </summary>
        public static string StripBuildMetadata(string? informationalVersion)
        {
            if (string.IsNullOrWhiteSpace(informationalVersion))
                return Fallback;

            int plusIndex = informationalVersion.IndexOf('+');
            string stripped = (plusIndex >= 0 ? informationalVersion[..plusIndex] : informationalVersion).Trim();
            return stripped.Length == 0 ? Fallback : stripped;
        }
    }
}
