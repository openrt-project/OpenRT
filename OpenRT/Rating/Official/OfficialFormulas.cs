using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace OpenRT.Rating.Official
{
    /// <summary>Whether the formula versions a server reports match the ones ported here.</summary>
    public enum OfficialVersionOutcome
    {
        /// <summary>Both formulas are at <see cref="OfficialFormulas.FormulaVersion"/>.</summary>
        Current,

        /// <summary>At least one formula is at a different version, so the ported numbers may disagree with the server's.</summary>
        Drifted,

        /// <summary>The response could not be read as a formula version listing.</summary>
        Unreadable,
    }

    /// <summary>The result of comparing a server's formula versions with the ported ones.</summary>
    /// <param name="Outcome">The verdict.</param>
    /// <param name="StarRatingVersion">The server's star rating version; null when unreadable.</param>
    /// <param name="PpVersion">The server's pp version; null when unreadable.</param>
    /// <param name="ErrorCode">An <c>ERR_OFFICIAL_*</c> code when <paramref name="Outcome"/> is unreadable, otherwise null.</param>
    public sealed record OfficialVersionCheck(OfficialVersionOutcome Outcome, string? StarRatingVersion, string? PpVersion, string? ErrorCode);

    /// <summary>The version of the official formulas this folder ports, and the check against a server's.</summary>
    public static class OfficialFormulas
    {
        /// <summary>The version of both ported formulas, the star rating and the pp.</summary>
        public const string FormulaVersion = "10.0.0";

        /// <summary>
        /// Compares the versions in the JSON body of the server's current-formulas response, shaped
        /// <c>{"pp":{"version":"..."},"starRating":{"version":"..."}}</c>, with <see cref="FormulaVersion"/>.
        /// Never throws: a body that is not that shape is reported as unreadable.
        /// </summary>
        public static OfficialVersionCheck CheckServerVersions(string? currentFormulasJson)
        {
            if (string.IsNullOrWhiteSpace(currentFormulasJson))
                return Unreadable("ERR_OFFICIAL_VERSION_RESPONSE_EMPTY");

            JObject root;
            try
            {
                root = JObject.Parse(currentFormulasJson);
            }
            catch (JsonException)
            {
                return Unreadable("ERR_OFFICIAL_VERSION_RESPONSE_INVALID");
            }

            string? starRating = VersionOf(root, "starRating");
            string? pp = VersionOf(root, "pp");
            if (starRating == null || pp == null)
                return Unreadable("ERR_OFFICIAL_VERSION_RESPONSE_INCOMPLETE");

            bool current = starRating == FormulaVersion && pp == FormulaVersion;
            return new OfficialVersionCheck(current ? OfficialVersionOutcome.Current : OfficialVersionOutcome.Drifted, starRating, pp, null);
        }

        private static OfficialVersionCheck Unreadable(string errorCode) =>
            new(OfficialVersionOutcome.Unreadable, null, null, errorCode);

        private static string? VersionOf(JObject root, string formula)
        {
            if (root[formula] is JObject entry && entry["version"] is JValue { Type: JTokenType.String } version)
            {
                string? text = version.Value<string>();
                return string.IsNullOrWhiteSpace(text) ? null : text;
            }
            return null;
        }
    }
}
