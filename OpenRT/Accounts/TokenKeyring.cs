namespace OpenRT.Accounts
{
    /// <summary>
    /// Where the system keeps a secret for the player: one token for each server's address. Reading and writing can wait for
    /// the player, to unlock the keyring, so no caller does either on the update or draw thread. No member throws.
    /// </summary>
    internal interface ITokenKeyring
    {
        /// <summary>Whether this computer has a keyring the game can ask.</summary>
        bool Available { get; }

        /// <summary>The token kept for <paramref name="server"/>; null when there is none or it cannot be read.</summary>
        string? Read(string server);

        /// <summary>Keeps <paramref name="token"/> for <paramref name="server"/> in place of an earlier one. False when it is not kept.</summary>
        bool Write(string server, string token);

        /// <summary>Removes the token of <paramref name="server"/>, when there is one.</summary>
        void Delete(string server);
    }

    /// <summary>For a system without a keyring the game knows: a token stays in memory and ends with the game.</summary>
    internal sealed class NoKeyring : ITokenKeyring
    {
        public bool Available => false;

        public string? Read(string server) => null;

        public bool Write(string server, string token) => false;

        public void Delete(string server)
        {
        }
    }
}
