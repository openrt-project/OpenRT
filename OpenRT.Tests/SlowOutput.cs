using NUnit.Framework;
using OpenRT.Audio;

namespace OpenRT.Tests
{
    /// <summary>
    /// Stands for a driver that takes its time: every attempt of a manager to open or start its output waits until the test
    /// lets it go, and then goes on to BASS.
    /// </summary>
    internal sealed class SlowOutput : IDisposable
    {
        private readonly AudioManager audio;
        private readonly SemaphoreSlim letGo = new(0);
        private int begun, inside, mostInside;
        private volatile bool keepsTheProcess, onTheGamesThread;
        // The thread of the test, which ticks the game.
        private readonly Thread game = Thread.CurrentThread;

        public SlowOutput(AudioManager audio)
        {
            this.audio = audio;
            audio.RestartDevice = device => Wait() && AudioOutput.Restart(device);
            audio.OpenNewDevice = (device, again) => Wait() && AudioOutput.Open(device, again: again);
        }

        /// <summary>How many attempts have begun.</summary>
        public int Begun => Volatile.Read(ref begun);

        private bool Wait()
        {
            Interlocked.Increment(ref begun);
            if (Thread.CurrentThread == game)
            {
                // Waiting here would only hang the test.
                onTheGamesThread = true;
                return true;
            }
            if (!Thread.CurrentThread.IsBackground) keepsTheProcess = true;
            mostInside = Math.Max(mostInside, Interlocked.Increment(ref inside));
            letGo.Wait();
            Interlocked.Decrement(ref inside);
            return true;
        }

        public void WaitForAttempt() => HangGuard.Until(() => Begun > 0, "an attempt to begin");

        /// <summary>Ends the attempt under way and waits until its result is there. The manager has not taken it over then.</summary>
        public void LetGo()
        {
            letGo.Release();
            WaitForTheEnd(audio);
        }

        public static void WaitForTheEnd(AudioManager audio) => HangGuard.Until(() => !audio.IsOpeningOutput, "the attempt to end");

        public void Dispose()
        {
            letGo.Release(1000);
            WaitForTheEnd(audio);
            Assert.That(onTheGamesThread, Is.False, "the game waited for the driver");
            Assert.That(keepsTheProcess, Is.False, "a thread that waits for a driver would keep the process alive");
            Assert.That(mostInside, Is.LessThanOrEqualTo(1), "two attempts ran side by side");
        }
    }
}
