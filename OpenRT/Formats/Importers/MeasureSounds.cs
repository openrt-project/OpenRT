using System;
using System.Collections.Generic;
using System.Globalization;
using OpenRT.Beatmaps;

namespace OpenRT.Formats.Importers
{
    /// <summary>
    /// The sounds of one measure chart: what its <c>#WAV</c> lines define, and which of those it plays. A sound's number
    /// is its two-character id read in base 36, or in base 62, where upper and lower case are different ids, in a chart
    /// that says <c>#BASE 62</c>. Only the sounds are read that way: tempos, stops and <c>#LNOBJ</c> ignore case in every
    /// chart, because note times and so chart identities rest on them.
    /// </summary>
    internal sealed class MeasureSounds
    {
        private const int Base36 = 36;
        private const int Base62 = 62;
        private const int IdCount = Base62 * Base62;

        private readonly string?[] files = new string?[IdCount];
        private readonly bool[] used = new bool[IdCount];
        private readonly Dictionary<(int Start, int End), NoteSound> shared = new();
        private readonly int radix;
        private readonly float volume;

        /// <param name="definitions">The <c>#WAV</c> lines in the order the chart has them; a later one wins.</param>
        /// <param name="base62">The chart says <c>#BASE 62</c>.</param>
        /// <param name="volumeWav">The chart's <c>#VOLWAV</c> percentage, or null without one.</param>
        public MeasureSounds(IEnumerable<(string Id, string File)> definitions, bool base62, double? volumeWav)
        {
            radix = base62 ? Base62 : Base36;
            // A percentage for every sound of the chart. As other BMS players do, anything outside 0 to 200 is ignored.
            volume = volumeWav is > 0.0 and < 200.0 ? (float)(volumeWav.Value / 100.0) : 1f;
            foreach (var (id, file) in definitions)
            {
                int number = Number(id);
                if (number > 0) files[number] = file;
            }
        }

        /// <summary>The loudness every sound of the chart plays at, times that of its file.</summary>
        public float Volume => volume;

        /// <summary>
        /// The number of the sound an object of a data line names, or 0 when the chart defines none for it. A sound asked
        /// for here is one the chart plays.
        /// </summary>
        public int Use(string token)
        {
            int number = Number(token);
            if (number <= 0 || files[number] == null) return 0;
            used[number] = true;
            return number;
        }

        /// <summary>What a note with these sounds sounds like, or null when it has neither.</summary>
        public NoteSound? Note(int start, int end = 0)
        {
            if (start == 0 && end == 0) return null;
            if (!shared.TryGetValue((start, end), out var sound))
            {
                sound = new NoteSound(start, start == 0 ? 0f : volume, end, end == 0 ? 0f : volume);
                shared.Add((start, end), sound);
            }
            return sound;
        }

        /// <summary>The sounds the chart plays, by number.</summary>
        public IReadOnlyList<ChartSound> Used()
        {
            var sounds = new List<ChartSound>();
            for (int number = 1; number < IdCount; number++)
            {
                if (used[number]) sounds.Add(new ChartSound(number, files[number]!));
            }
            return sounds.Count == 0 ? Array.Empty<ChartSound>() : sounds;
        }

        // The number a two-character id stands for, or -1 when it is not one.
        private int Number(string id)
        {
            if (id.Length != 2) return -1;
            int high = Digit(id[0]);
            int low = Digit(id[1]);
            return high < 0 || low < 0 ? -1 : high * radix + low;
        }

        private int Digit(char c)
        {
            if (char.IsAsciiDigit(c)) return c - '0';
            if (char.IsAsciiLetterUpper(c)) return c - 'A' + 10;
            if (char.IsAsciiLetterLower(c)) return radix == Base62 ? c - 'a' + Base36 : c - 'a' + 10;
            return -1;
        }
    }
}
