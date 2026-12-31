using System;
using OpenRT.Skinning;

namespace OpenRT.Accounts
{
    /// <summary>
    /// Resolved player display identity combining the active server account state with the local profile name.
    /// </summary>
    /// <param name="PrimaryName">Account username when signed in, otherwise the local profile name or unnamed fallback.</param>
    /// <param name="LocalProfileName">
    /// Local profile name when signed in and case-insensitively different from <paramref name="PrimaryName"/>; otherwise null.
    /// </param>
    /// <param name="IsSignedIn">Whether a non-blank signed-in account is active.</param>
    public readonly record struct PlayerDisplayIdentity(
        string PrimaryName,
        string? LocalProfileName,
        bool IsSignedIn)
    {
        /// <summary>
        /// Compact label for the persistent header user pill: <c>"Account · Local"</c> when signed in under a distinct local
        /// profile name, otherwise <see cref="PrimaryName"/>.
        /// </summary>
        public string HeaderPillName =>
            LocalProfileName is { Length: > 0 } local ? $"{PrimaryName} · {local}" : PrimaryName;

        /// <summary>
        /// Resolves display identity from <paramref name="accountState"/> and <paramref name="localPlayerName"/>.
        /// </summary>
        public static PlayerDisplayIdentity Resolve(AccountState? accountState, string? localPlayerName)
        {
            string local = string.IsNullOrWhiteSpace(localPlayerName) ? "" : localPlayerName.Trim();
            if (accountState is AccountState.SignedIn { Name: var rawAccount } && !string.IsNullOrWhiteSpace(rawAccount))
            {
                string primary = rawAccount.Trim();
                string? distinctLocal = local.Length > 0 && !string.Equals(local, primary, StringComparison.OrdinalIgnoreCase)
                    ? local
                    : null;
                return new PlayerDisplayIdentity(primary, distinctLocal, IsSignedIn: true);
            }

            string offlinePrimary = local.Length > 0 ? local : Texts.Common.PlayerUnnamed();
            return new PlayerDisplayIdentity(offlinePrimary, LocalProfileName: null, IsSignedIn: false);
        }

        /// <summary>
        /// Resolves the normalized player name stamped onto newly recorded plays and displayed on local score rows:
        /// the signed-in account username when signed in, otherwise the local profile name (empty when blank).
        /// </summary>
        public static string ResolveRecordedName(AccountState? accountState, string? localPlayerName)
        {
            if (accountState is AccountState.SignedIn { Name: var rawAccount } && !string.IsNullOrWhiteSpace(rawAccount))
                return SkinManager.NormalizePlayerName(rawAccount);
            return SkinManager.NormalizePlayerName(localPlayerName);
        }
    }
}
