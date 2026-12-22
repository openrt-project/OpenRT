using System.Collections.Generic;
using System.Linq;
using OpenRT.Audio;

namespace OpenRT.Tests
{
    /// <summary>A sample player that plays nothing and remembers which samples were asked for, in order.</summary>
    internal sealed class RecordingSamplePlayer : ISamplePlayer
    {
        public List<(string Key, float Volume)> Played { get; } = new();

        public void PlaySample(string key, float volumeScale = 1.0f) => Played.Add((key, volumeScale));

        /// <summary>How many times the sample <paramref name="key"/> was played.</summary>
        public int Count(string key) => Played.Count(p => p.Key == key);
    }
}
