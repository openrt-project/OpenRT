namespace OpenRT.Gameplay.Drawables
{
    /// <summary>When a short-lived effect (an error tick, a popup, a particle) is over, judged against the chart clock.</summary>
    public static class EffectLifetime
    {
        /// <summary>
        /// The furthest an effect's spawn time can be ahead of the clock and still belong to the running play. Effects are
        /// stamped with the judged time, which leads the update clock by at most the audio offset limit (1000 ms) times the
        /// fastest playback rate (1.5), so 1500 ms; the bound sits above that so no effect of a running play is dropped.
        /// </summary>
        public const double MaxLeadMs = 2500.0;

        /// <summary>
        /// True once the effect has outlived <paramref name="lifetimeMs"/>, or when its spawn time is further ahead of
        /// <paramref name="now"/> than <see cref="MaxLeadMs"/>. The second case is a clock that restarted below the effect's
        /// time: the effect would stay until the new clock passed its old time, which a shorter chart never reaches.
        /// </summary>
        public static bool IsExpired(double now, double spawnTime, double lifetimeMs)
        {
            double age = now - spawnTime;
            return age > lifetimeMs || age < -MaxLeadMs;
        }
    }
}
