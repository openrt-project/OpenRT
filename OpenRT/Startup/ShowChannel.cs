using System;
using System.IO;
using System.IO.Pipes;
using System.Net.Sockets;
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
    // program sends. The pipe is also closed to other users of the computer, on both sides: neither can they ask, nor can a pipe of
    // theirs under the same name answer. Which game runs is not decided here but by DataFolderLock, so a channel that fails costs
    // the wish and nothing more.
    internal sealed class ShowChannel : IDisposable
    {
        private readonly string name;
        private readonly ShowRequests requests;
        private readonly CancellationTokenSource end = new();
        private readonly Task listening;

        private ShowChannel(string name, ShowRequests requests, NamedPipeServerStream first)
        {
            this.name = name;
            this.requests = requests;
            listening = Task.Run(() => Listen(first));
        }

        /// <summary>
        /// Opens the channel of the game that runs in <paramref name="dataFolder"/>. Null when the system allows none, which
        /// <paramref name="report"/> is told; the game does without it.
        /// </summary>
        public static ShowChannel? Open(string dataFolder, ShowRequests requests, Action<string> report)
        {
            string name = NameOf(dataFolder);
            return TryServe(name, report) is { } pipe ? new ShowChannel(name, requests, pipe) : null;
        }

        /// <summary>The name of the channel: the same for every way to the folder, and short, as a Mac's limit for it is low.</summary>
        internal static string NameOf(string dataFolder) =>
            "openrt-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(RealPath.Of(dataFolder))))[..16];

        /// <summary>
        /// Asks the game that runs in <paramref name="dataFolder"/> to show its window. The task ends with its answer; a game that
        /// is there and does not answer leaves it waiting until <paramref name="cancel"/>. It never fails.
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
            catch (Exception ex) when (IsRefusal(ex))
            {
                // A game of another user, or one started as administrator, is there and cannot be asked.
                await Task.Delay(Timeout.Infinite, cancel).ContinueWith(_ => { }, TaskScheduler.Default).ConfigureAwait(false);
                return ShowAnswer.NotReached;
            }
            catch (Exception ex) when (IsFailure(ex) || ex is TimeoutException || ex is OperationCanceledException)
            {
                return ShowAnswer.NotReached;
            }
        }

        private async Task Listen(NamedPipeServerStream pipe)
        {
            while (true)
            {
                bool connected = false;
                try
                {
                    await pipe.WaitForConnectionAsync(end.Token).ConfigureAwait(false);
                    connected = true;
                }
                catch (OperationCanceledException)
                {
                    pipe.Dispose();
                    return;
                }
                catch (Exception ex) when (IsFailure(ex))
                {
                    // Whoever it was has gone again, or is another user.
                }

                // The next one can connect before this one is answered: the answer waits for the window's thread.
                var next = TryServe(name, Console.WriteLine);
                if (connected) _ = Answer(pipe);
                else pipe.Dispose();
                if (next == null) return;
                pipe = next;
            }
        }

        private async Task Answer(NamedPipeServerStream pipe)
        {
            using (pipe)
            {
                ShowAnswer answer = await requests.Ask().ConfigureAwait(false);
                try
                {
                    await pipe.WriteAsync(new[] { (byte)answer }).ConfigureAwait(false);
                }
                catch (Exception ex) when (IsFailure(ex))
                {
                    // The other start did not wait for the answer.
                }
            }
        }

        private static NamedPipeServerStream? TryServe(string name, Action<string> report)
        {
            try
            {
                // On Linux and Macs the pipe is a socket file in the temporary folder. One that a killed game left there is replaced.
                return new NamedPipeServerStream(name, PipeDirection.Out, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            }
            catch (Exception ex) when (IsFailure(ex))
            {
                report($"[WARN] ERR_GAME_CHANNEL_UNAVAILABLE: a second start cannot bring this game to the front: {ex.Message}");
                return null;
            }
        }

        private static bool IsRefusal(Exception ex) =>
            ex is UnauthorizedAccessException or SocketException { SocketErrorCode: SocketError.AccessDenied };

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
