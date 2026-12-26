using System.Collections.Concurrent;
using System.Threading.Tasks;
using OpenRT.Accounts;

namespace OpenRT.Tests.Accounts
{
    /// <summary>A keyring in memory, which a test can take away, refuse writes with, or keep waiting as a locked one does.</summary>
    internal sealed class TestKeyring : ITokenKeyring
    {
        public ConcurrentDictionary<string, string> Kept { get; } = new();

        public bool Available { get; set; } = true;

        /// <summary>While the task runs, nothing is answered.</summary>
        public Task? Locked { get; set; }

        public string? Read(string server)
        {
            Locked?.Wait();
            return Available && Kept.TryGetValue(server, out var token) ? token : null;
        }

        public bool Write(string server, string token)
        {
            Locked?.Wait();
            if (!Available) return false;
            Kept[server] = token;
            return true;
        }

        public void Delete(string server)
        {
            Locked?.Wait();
            Kept.TryRemove(server, out _);
        }
    }
}
