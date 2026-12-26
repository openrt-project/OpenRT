using System;
using System.Linq;
using System.Reflection;

namespace OpenRT.MapDownloads
{
    /// <summary>
    /// Where the map server is. No address is written in the source: a build takes one from the MSBuild property
    /// <c>MapServerAddress</c> (<c>-p:MapServerAddress=&lt;address&gt;</c> or an environment variable of that name while building),
    /// and the environment variable <c>OPENRT_MAP_SERVER</c> replaces it when the game starts. Without either the download of maps
    /// is off.
    /// </summary>
    public static class MapServerAddress
    {
        public const string OverrideVariable = "OPENRT_MAP_SERVER";

        /// <summary>The key of the assembly metadata the build writes the address into.</summary>
        public const string BuildKey = "MapServerAddress";

        /// <summary>Whether this build may talk without encryption: only a debug build, for a server on a developer's computer.</summary>
        public static bool AllowsHttp
        {
            get
            {
#if DEBUG
                return true;
#else
                return false;
#endif
            }
        }

        /// <summary>Whether the player named the server, through <see cref="OverrideVariable"/>.</summary>
        public static bool SetByPlayer => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(OverrideVariable));

        /// <summary>The address for this run; null when the download of maps is off.</summary>
        public static Uri? Resolve(Action<string> report) =>
            Resolve(BuiltIn(), Environment.GetEnvironmentVariable(OverrideVariable), AllowsHttp, report);

        /// <summary>
        /// <paramref name="overridden"/> when it names anything, else <paramref name="built"/>, as an address that ends in
        /// <c>/</c>. An address that may not be used is reported and turns the feature off.
        /// </summary>
        public static Uri? Resolve(string? built, string? overridden, bool allowHttp, Action<string> report)
        {
            string? text = string.IsNullOrWhiteSpace(overridden) ? built?.Trim() : overridden.Trim();
            if (string.IsNullOrEmpty(text)) return null;
            if (!Uri.TryCreate(text, UriKind.Absolute, out var address) || !Allowed(address, allowHttp)
                || address.UserInfo.Length > 0 || address.Query.Length > 0 || address.Fragment.Length > 0)
            {
                // The value is left out of the line: it can hold a password.
                report($"[WARN] ERR_MAPS_ADDRESS_INVALID: the map server's address is not a usable {(allowHttp ? "http or https" : "https")} address; maps cannot be downloaded");
                return null;
            }
            return address.AbsoluteUri.EndsWith('/') ? address : new Uri(address.AbsoluteUri + "/");
        }

        /// <summary>Whether the game may ask at <paramref name="address"/>.</summary>
        public static bool Allowed(Uri address, bool allowHttp) =>
            address.IsAbsoluteUri && (address.Scheme == Uri.UriSchemeHttps || (allowHttp && address.Scheme == Uri.UriSchemeHttp));

        private static string? BuiltIn() => typeof(MapServerAddress).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == BuildKey)?.Value;
    }
}
