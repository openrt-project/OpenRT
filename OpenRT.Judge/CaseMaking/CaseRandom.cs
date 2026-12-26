namespace OpenRT.Judge.CaseMaking
{
    /// <summary>
    /// SplitMix64, written out here so that a seed gives the same cases on every system and with every version of .NET.
    /// </summary>
    internal struct CaseRandom
    {
        private ulong state;

        public CaseRandom(ulong seed) => state = seed;

        /// <summary>A generator of its own for each list of numbers, such as a seed, a purpose and a case.</summary>
        public static CaseRandom Of(params ulong[] parts)
        {
            ulong mixed = 0;
            foreach (ulong part in parts)
            {
                var step = new CaseRandom(mixed ^ part);
                mixed = step.Next();
            }
            return new CaseRandom(mixed);
        }

        public ulong Next()
        {
            unchecked
            {
                state += 0x9E3779B97F4A7C15UL;
                ulong z = state;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        /// <summary>A whole number from 0 to below <paramref name="count"/>.</summary>
        public int Below(int count) => (int)(Next() % (ulong)count);

        /// <summary>A whole number from <paramref name="low"/> to <paramref name="high"/>, both included.</summary>
        public long Between(long low, long high) => low + (long)(Next() % (ulong)(high - low + 1));

        public bool Chance(int percent) => Below(100) < percent;
    }
}
