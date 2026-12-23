using System;
using System.Threading;
using OpenRT.Configuration;

namespace OpenRT.Threading
{
    /// <summary>How the draw thread runs.</summary>
    /// <param name="TargetHz">The most frames a second; 0 for no limit.</param>
    /// <param name="VerticalSync">Whether presenting waits for the screen.</param>
    public sealed record FramePace(double TargetHz, bool VerticalSync)
    {
        /// <summary>No limit of the game's and no vertical sync.</summary>
        public static FramePace Uncapped { get; } = new(0.0, false);
    }

    /// <summary>
    /// The draw thread's pace, from the player's frame limit and from the window: the refresh rate of the screen it is on,
    /// and whether it has the focus or is minimized. Only drawing slows down in the background; the update thread, key
    /// handling and sound keep their pace. Thread-safe: the setting changes on the update thread, the window is read on the
    /// main thread and the draw thread reads <see cref="Current"/> in every frame.
    /// </summary>
    public sealed class DrawPacing
    {
        /// <summary>The refresh rate assumed while the system does not tell the screen's.</summary>
        public const double FallbackRefreshHz = 60.0;

        public const double MinimizedHz = 30.0;

        // No screen refreshes slower than this; Windows reports 0 or 1 for "the hardware's default rate".
        private const double LowestRefreshHz = 20.0;

        /// <summary>
        /// The lowest ceiling VSync runs under. Presenting does not always wait for the screen (a driver setting can turn
        /// vertical sync off, and a covered window is not waited for), so VSync keeps a limit of its own. It is twice the
        /// refresh rate or more: a limit close to the refresh rate would drift against the screen and drop frames.
        /// </summary>
        public const double VSyncCeilingHz = 240.0;

        private readonly object sync = new();
        private FrameLimit limit = FrameLimit.VSync;
        private double refreshHz = FallbackRefreshHz;
        private bool focused = true;
        private bool minimized;
        private volatile FramePace current = Resolve(FrameLimit.VSync, FallbackRefreshHz, focused: true, minimized: false);

        public FramePace Current => current;

        /// <summary>The refresh rate the limits are counted from.</summary>
        public double RefreshHz => Volatile.Read(ref refreshHz);

        /// <summary><paramref name="hz"/>, or <see cref="FallbackRefreshHz"/> when it is not a screen's refresh rate.</summary>
        public static double RefreshOrFallback(double hz) => double.IsFinite(hz) && hz >= LowestRefreshHz ? hz : FallbackRefreshHz;

        public static FramePace Resolve(FrameLimit limit, double refreshHz, bool focused, bool minimized)
        {
            double refresh = RefreshOrFallback(refreshHz);
            // A value that names no choice draws like the default.
            bool verticalSync = limit is not (FrameLimit.Refresh2x or FrameLimit.Refresh4x or FrameLimit.Refresh8x or FrameLimit.Unlimited);
            double hz = limit switch
            {
                FrameLimit.Refresh2x => 2.0 * refresh,
                FrameLimit.Refresh4x => 4.0 * refresh,
                FrameLimit.Refresh8x => 8.0 * refresh,
                FrameLimit.Unlimited => 0.0,
                _ => Math.Max(VSyncCeilingHz, 2.0 * refresh)
            };
            if (minimized) hz = MinimizedHz;
            else if (!focused) hz = hz > 0.0 ? Math.Min(hz, refresh) : refresh;
            return new FramePace(hz, verticalSync);
        }

        public void SetLimit(FrameLimit value)
        {
            lock (sync)
            {
                limit = value;
                Publish();
            }
        }

        /// <summary>The refresh rate of the screen the window is on; anything that is not a rate counts as unknown.</summary>
        public void SetRefreshRate(double hz)
        {
            double rate = RefreshOrFallback(hz);
            lock (sync)
            {
                if (refreshHz == rate) return;
                Volatile.Write(ref refreshHz, rate);
                Publish();
            }
        }

        public void SetWindow(bool hasFocus, bool isMinimized)
        {
            lock (sync)
            {
                if (focused == hasFocus && minimized == isMinimized) return;
                focused = hasFocus;
                minimized = isMinimized;
                Publish();
            }
        }

        private void Publish() => current = Resolve(limit, refreshHz, focused, minimized);
    }
}
