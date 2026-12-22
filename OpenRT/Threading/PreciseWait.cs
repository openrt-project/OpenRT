using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace OpenRT.Threading
{
    /// <summary>
    /// Waits until a moment on the <see cref="Stopwatch"/> clock, to within a few microseconds, without keeping a processor core
    /// busy for the whole wait. <see cref="Thread.Sleep(int)"/> only knows whole milliseconds, and on Windows it may last a whole
    /// scheduler tick (about 15 ms), so most of the wait is left to the system's own precise timer: an absolute
    /// <c>clock_nanosleep</c> on Linux and a high-resolution waitable timer on Windows (version 1803 and later). The last stretch,
    /// about as long as such a timer can be late, is spun. Where neither timer exists the wait falls back to sleeping and spinning.
    /// <para>One instance belongs to one thread.</para>
    /// </summary>
    public sealed class PreciseWait : IDisposable
    {
        // How late each timer wakes in practice, rounded up: a wait this short is spun, and a longer one is asked to end this early.
        private const double LinuxSpinMs = 0.12;
        private const double WindowsSpinMs = 0.6;
        private const double FallbackSpinMs = 2.0;

        // The longest single system wait, so a cancelled wait is noticed soon even at a very low rate.
        private const double LongestWaitMs = 50.0;

        private static readonly double TicksPerMs = Stopwatch.Frequency / 1000.0;

        private readonly double spinMs;
        private readonly WaitKind kind;
        private IntPtr windowsTimer;

        private enum WaitKind
        {
            LinuxClock,
            WindowsTimer,
            Sleep
        }

        public PreciseWait()
        {
            // The Linux wait is given the stopwatch's own reading as its deadline, which needs that clock to count nanoseconds.
            if (OperatingSystem.IsLinux() && Stopwatch.Frequency == 1_000_000_000L)
            {
                kind = WaitKind.LinuxClock;
                spinMs = LinuxSpinMs;
                return;
            }

            if (OperatingSystem.IsWindows())
            {
                windowsTimer = WindowsNative.CreateWaitableTimerExW(IntPtr.Zero, IntPtr.Zero, WindowsNative.HighResolution, WindowsNative.AllAccess);
                if (windowsTimer != IntPtr.Zero)
                {
                    kind = WaitKind.WindowsTimer;
                    spinMs = WindowsSpinMs;
                    return;
                }
                Console.WriteLine($"[WARN] ERR_TIMER_HIGH_RESOLUTION_UNAVAILABLE: Windows error {Marshal.GetLastPInvokeError()}; waits use the ordinary timer");
            }

            kind = WaitKind.Sleep;
            spinMs = FallbackSpinMs;
        }

        /// <summary>Returns at <paramref name="deadline"/> (a <see cref="Stopwatch"/> timestamp), at once when it has passed, or soon after <paramref name="token"/> is cancelled.</summary>
        public void Until(long deadline, CancellationToken token = default)
        {
            while (!token.IsCancellationRequested)
            {
                double remainingMs = (deadline - Stopwatch.GetTimestamp()) / TicksPerMs;
                if (remainingMs <= 0.0) return;
                if (remainingMs <= spinMs)
                {
                    Thread.SpinWait(20);
                    continue;
                }
                SystemWait(deadline, Math.Min(remainingMs - spinMs, LongestWaitMs));
            }
        }

        private void SystemWait(long deadline, double waitMs)
        {
            switch (kind)
            {
                case WaitKind.LinuxClock:
                    // An absolute time, so being interrupted between reading the clock and falling asleep does not make the wait longer.
                    long wakeAt = Math.Min(deadline - (long)(spinMs * TicksPerMs), Stopwatch.GetTimestamp() + (long)(waitMs * TicksPerMs));
                    var time = new LinuxNative.Timespec { Seconds = (nint)(wakeAt / 1_000_000_000L), Nanoseconds = (nint)(wakeAt % 1_000_000_000L) };
                    // A signal ends the wait early; the caller's loop then waits again for what is left. After any other error that loop
                    // would only repeat the failing call, so the ordinary sleep takes over.
                    int error = LinuxNative.ClockNanosleep(LinuxNative.ClockMonotonic, LinuxNative.AbsoluteTime, in time, IntPtr.Zero);
                    if (error != 0 && error != LinuxNative.Interrupted) Thread.Sleep(1);
                    break;

                case WaitKind.WindowsTimer:
                    // Negative means relative, in units of 100 ns.
                    long due = -Math.Max(1L, (long)(waitMs * TimeSpan.TicksPerMillisecond));
                    if (WindowsNative.SetWaitableTimer(windowsTimer, in due, 0, IntPtr.Zero, IntPtr.Zero, false))
                        WindowsNative.WaitForSingleObject(windowsTimer, (uint)Math.Ceiling(waitMs) + 1u);
                    else
                        Thread.Sleep(1);
                    break;

                default:
                    Thread.Sleep(Math.Max(1, (int)waitMs));
                    break;
            }
        }

        public void Dispose()
        {
            if (windowsTimer == IntPtr.Zero) return;
            WindowsNative.CloseHandle(windowsTimer);
            windowsTimer = IntPtr.Zero;
        }

        private static class LinuxNative
        {
            public const int ClockMonotonic = 1;
            public const int AbsoluteTime = 1;
            public const int Interrupted = 4;

            [StructLayout(LayoutKind.Sequential)]
            public struct Timespec
            {
                public nint Seconds;
                public nint Nanoseconds;
            }

            [DllImport("libc", EntryPoint = "clock_nanosleep")]
            public static extern int ClockNanosleep(int clock, int flags, in Timespec request, IntPtr remaining);
        }

        private static class WindowsNative
        {
            public const uint HighResolution = 0x2;
            public const uint AllAccess = 0x1F0003;

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern IntPtr CreateWaitableTimerExW(IntPtr attributes, IntPtr name, uint flags, uint access);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool SetWaitableTimer(IntPtr timer, in long dueTime, int period, IntPtr completion, IntPtr argument, [MarshalAs(UnmanagedType.Bool)] bool resume);

            [DllImport("kernel32.dll")]
            public static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

            [DllImport("kernel32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool CloseHandle(IntPtr handle);
        }
    }
}
