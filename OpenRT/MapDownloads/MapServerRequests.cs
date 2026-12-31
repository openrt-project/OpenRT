using System;
using System.Net.Http;
using System.Net.Http.Headers;
using OpenRT.Accounts;

namespace OpenRT.MapDownloads
{
    /// <summary>
    /// The two kinds of request the game makes: to the map server, and to an address the server gave for a file. Only the first
    /// kind names the version of the interface and can carry the token of a session. It takes a path below the server's own
    /// address and never a whole address, so nothing that an answer names can receive the token.
    /// </summary>
    internal sealed class MapServerRequests
    {
        /// <summary>
        /// The version of the interface this build was written for (<c>docs/versions/map-server.md</c>). Every request to the
        /// server names it, so that the server can tell a game that is too old.
        /// </summary>
        public const string InterfaceVersion = "2026-12-31";

        public const string InterfaceVersionHeader = "OpenRT-Api-Version";

        private readonly Uri server;
        private readonly string version;

        /// <param name="server">The address of the server, ending in <c>/</c>.</param>
        /// <param name="version">The running version, which every request names.</param>
        public MapServerRequests(Uri server, string version)
        {
            this.server = server;
            this.version = version;
        }

        /// <param name="path">Below the server's address, such as <c>api/v1/me</c>.</param>
        /// <param name="token">Of the session; null for a request without one.</param>
        /// <exception cref="ArgumentException"><paramref name="path"/> leads away from the server.</exception>
        public HttpRequestMessage ToServer(HttpMethod method, string path, SessionToken? token)
        {
            var target = new Uri(server, path);
            if (!server.IsBaseOf(target)) throw new ArgumentException("ERR_MAPS_PATH: the path leads away from the server", nameof(path));
            var request = Request(method, target);
            request.Headers.Add(InterfaceVersionHeader, InterfaceVersion);
            if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Value);
            return request;
        }

        /// <summary>A file at an address the server gave, which names nobody, wherever it lies.</summary>
        public HttpRequestMessage ToFile(Uri address) => Request(HttpMethod.Get, address);

        private HttpRequestMessage Request(HttpMethod method, Uri target)
        {
            var request = new HttpRequestMessage(method, target);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("OpenRT", version));
            return request;
        }
    }
}
