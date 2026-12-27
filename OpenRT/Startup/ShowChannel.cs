using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace OpenRT.Startup
{
    /// <summary>
    /// The way from a second start to the running game of the same data folder. It carries one wish, to see the game's window, and
    /// one byte back (<see cref="ShowAnswer"/>).
    /// </summary>
    // To connect is the wish: the game reads nothing from whoever connects, so there is nothing else to be had from it, whatever a
    // program sends. Neither side deals with another user of the computer: they cannot ask, and a pipe of theirs under the same name
    // is not believed. Where they take the name first, the game has no channel until it is free. Which game runs is not decided here
    // but by DataFolderLock, so a channel that fails costs the wish and nothing more.
    internal sealed class ShowChannel : IDisposable
    {
        /// <summary>
        /// How many starts can wait for their answer at the same time. Each has a pipe of its own that listens from the beginning, so
        /// two starts at once both find one, and more than these cost the game nothing.
        /// </summary>
        internal const int AnswersAtOnce = 4;

        // An asker reads its answer at once. One that does not must not keep the pipe.
        private static readonly TimeSpan WriteLimit = TimeSpan.FromSeconds(1);

        private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(2);

        // Room for what .NET and the systems allow for the path of a socket (108 bytes on Linux with its end).
        private const int LongestSocketPath = 100;

        private static readonly string WindowsSession =
            OperatingSystem.IsWindows() && ProcessIdToSessionId((uint)Environment.ProcessId, out uint session) ? "|" + session : "";

        private readonly string name;
        private readonly ShowRequests requests;
        private readonly CancellationTokenSource end = new();
        private readonly Task listening;
        private volatile bool nameIsOurs;

        /// <summary>
        /// Opens the channel of the game that runs in <paramref name="dataFolder"/>. Where the system refuses, which
        /// <paramref name="report"/> is told, the game does without it and tries again now and then.
        /// </summary>
        public ShowChannel(string dataFolder, ShowRequests requests, Action<string> report)
        {
            name = NameOf(dataFolder);
            this.requests = requests;
            var pipes = new NamedPipeServerStream?[AnswersAtOnce];
            try
            {
                for (int i = 0; i < pipes.Length; i++) pipes[i] = Serve();
            }
            catch (Exception ex) when (IsFailure(ex))
            {
                report($"[WARN] ERR_GAME_CHANNEL_UNAVAILABLE: a second start may not bring this game to the front: {ex.Message}");
            }
            listening = Task.WhenAll(pipes.Select(pipe => Task.Run(() => Listen(pipe))));
        }

        internal static string NameOf(string dataFolder) => NameOf(dataFolder, Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"));

        /// <summary>
        /// The name of the channel: the same for every way to the folder, and short, as a Mac's limit for it is low. On Windows each
        /// desktop session has its own, because a window of another session cannot be seen.
        /// </summary>
        /// <param name="runtimeFolder">The folder for sockets that a Linux desktop gives each user (XDG Base Directory Specification).</param>
        internal static string NameOf(string dataFolder, string? runtimeFolder)
        {
            string place = RealPath.Of(dataFolder);
            string name = "openrt-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(place + WindowsSession)))[..16];

            // A rooted name is the path of the socket file. Any other name becomes a file in the temporary folder, where every user can
            // take it first.
            if (!RealPath.IsOursAlone(runtimeFolder)) return name;
            string socket = Path.Combine(runtimeFolder!, name);
            return Encoding.UTF8.GetByteCount(socket) <= LongestSocketPath ? socket : name;
        }

        /// <summary>
        /// Asks the game that runs in <paramref name="dataFolder"/> to show its window. The task ends with its answer, or when
        /// <paramref name="cancel"/> ends the wait for one. It never fails.
        /// </summary>
        public static async Task<ShowAnswer> Ask(string dataFolder, CancellationToken cancel)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", NameOf(dataFolder), PipeDirection.In, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                // One attempt, however long a busy computer takes for it; the caller asks again.
                await pipe.ConnectAsync(0, cancel).ConfigureAwait(false);
                var answer = new byte[1];
                return await pipe.ReadAsync(answer, cancel).ConfigureAwait(false) == 0 ? ShowAnswer.NotReached : (ShowAnswer)answer[0];
            }
            catch (Exception ex) when (IsFailure(ex) || ex is TimeoutException || ex is OperationCanceledException)
            {
                return ShowAnswer.NotReached;
            }
        }

        // Answers one start after the other until the channel closes.
        private async Task Listen(NamedPipeServerStream? pipe)
        {
            while (!end.IsCancellationRequested)
            {
                bool connected = false;
                NamedPipeServerStream? next = null;
                try
                {
                    using (pipe ??= Serve())
                    {
                        try
                        {
                            await pipe.WaitForConnectionAsync(end.Token).ConfigureAwait(false);
                            connected = true;
                            ShowAnswer answer = await requests.Ask().WaitAsync(end.Token).ConfigureAwait(false);
                            using var limit = CancellationTokenSource.CreateLinkedTokenSource(end.Token);
                            limit.CancelAfter(WriteLimit);
                            await pipe.WriteAsync(new[] { (byte)answer }, limit.Token).ConfigureAwait(false);
                        }
                        finally
                        {
                            // Before this one goes: with no pipe left for a moment, the name would be free for others, and on Linux
                            // the starts that wait for their turn would be sent away.
                            if (!end.IsCancellationRequested) next = Serve();
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    // The channel closes, or the asker takes no answer.
                }
                catch (Exception ex) when (IsFailure(ex))
                {
                    // An asker that has gone is nothing to wait for. Another user who asks, or a system without a pipe to give, is.
                    if (!connected) await Task.WhenAny(Task.Delay(RetryAfter, end.Token)).ConfigureAwait(false);
                }
                pipe = next;
            }
            pipe?.Dispose();
        }

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ProcessIdToSessionId(uint process, out uint session);

        private NamedPipeServerStream Serve()
        {
            var options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
            // On Windows a further pipe of a name keeps the access rights of the first, whoever made that. Elsewhere the flag would refuse
            // the socket file that a killed game left, which is otherwise replaced.
            if (OperatingSystem.IsWindows() && !nameIsOurs) options |= PipeOptions.FirstPipeInstance;
            var pipe = new NamedPipeServerStream(name, PipeDirection.Out, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, options);
            nameIsOurs = true;
            return pipe;
        }

        // ArgumentException: the temporary folder's path is too long for a socket.
        private static bool IsFailure(Exception ex) =>
            ex is IOException or UnauthorizedAccessException or SocketException or ArgumentException or PlatformNotSupportedException;

        /// <summary>Stops listening. Whoever asks from now on reaches no game.</summary>
        public void Dispose()
        {
            end.Cancel();
            // The end of the process may follow at once, and the socket file should be gone by then. One that stays does no harm.
            listening.Wait(TimeSpan.FromSeconds(1));
        }
    }
}
