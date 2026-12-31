using System;
using OpenRT.MapDownloads;

namespace OpenRT.Accounts
{
    /// <summary>Why nobody is signed in.</summary>
    public enum SignOutCause
    {
        /// <summary>Nobody has been since the game started.</summary>
        None,
        ByPlayer,

        /// <summary>The server ended the session, so the player signs in again.</summary>
        ByServer
    }

    /// <summary>Why the server did not sign the player in, or does not let them stay signed in.</summary>
    public enum SignInRefusal
    {
        NameOrPassword,

        /// <summary><see cref="AccountState.Refused.RetryAt"/> says when the next try counts.</summary>
        TooManyTries,
        Suspended,

        /// <summary>The account waits to be deleted.</summary>
        Closing,

        /// <summary>The server refused what was sent for another reason.</summary>
        Other
    }

    /// <summary>Where the player stands with the server. A new object replaces it at every change.</summary>
    public abstract record AccountState
    {
        private AccountState()
        {
        }

        public sealed record SignedOut(SignOutCause Cause) : AccountState;

        /// <summary>A sign-in, or the check of a kept one, is on its way.</summary>
        public sealed record SigningIn : AccountState;

        /// <param name="StandingUnknown">Whether the server gave the account a state that this version of the game does not know.</param>
        public sealed record SignedIn(string Name, bool StandingUnknown = false) : AccountState;

        /// <summary>Signing out everywhere is on its way.</summary>
        public sealed record SigningOut : AccountState;

        /// <param name="RetryAt">When the server takes the next try; null unless it asked to wait.</param>
        public sealed record Refused(SignInRefusal Reason, DateTimeOffset? RetryAt) : AccountState;

        /// <summary>The server gave no answer that can be used.</summary>
        /// <param name="StillSignedIn">
        /// Whether the session is kept: <see cref="AccountService.Check"/> asks again, and <see cref="AccountService.SignOut"/>
        /// ends it here.
        /// </param>
        public sealed record ServerAway(MapFault Fault, bool StillSignedIn) : AccountState;
    }
}
