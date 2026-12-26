using System.IO.Compression;
using System.Text;
using OpenRT.Beatmaps;
using static OpenRT.Tests.KeySoundTestKit;

namespace OpenRT.Tests
{
    /// <summary>Invented Rhythm Typer maps with hit sounds, and an output that records what a play would sound like.</summary>
    internal static class HitSoundTestKit
    {
        public const string Clap = """{"sampleSet":"soft","volume":50,"sounds":{"hitnormal":true,"hitclap":true}}""";

        /// <summary>The editor's hitsound of a tap nobody changed.</summary>
        public const string Plain = """{"sampleSet":"normal","volume":100,"sounds":{"hitnormal":true,"hitclap":false,"hitwhistle":false,"hitfinish":false}}""";

        public const string PlainHold =
            """{"sampleSet":"normal","start":{"volume":100,"sounds":{"hitnormal":true}},"hold":{"volume":100,"loop":"normal"},"end":{"volume":100,"sounds":{"hitnormal":true}}}""";

        public const string DrumHold =
            """{"sampleSet":"drum","start":{"volume":80,"sounds":{"hitnormal":true}},"hold":{"volume":60,"loop":"drum"},"end":{"volume":40,"sounds":{"hitfinish":true}}}""";

        public static string Tap(int ms, string? hitsound, string key = "a") =>
            $$"""{"key":"{{key}}","time":{{ms}},"type":"tap"{{(hitsound == null ? "" : ",\"hitsound\":" + hitsound)}}}""";

        public static string Hold(int ms, int endMs, string? hitsound, string key = "s") =>
            $$"""{"key":"{{key}}","startTime":{{ms}},"endTime":{{endMs}},"type":"hold"{{(hitsound == null ? "" : ",\"hitsound\":" + hitsound)}}}""";

        public static byte[] Tone(double hertz, int frames = 4410) => Wave(Sine(hertz, frames));

        /// <summary>Writes a .rtm of one chart with <paramref name="notes"/> and the files given by their names in the archive.</summary>
        public static string Write(
            string folder, IEnumerable<string> notes, bool hasCustomHitsounds, IReadOnlyDictionary<string, byte[]>? files = null,
            string name = "Invented", string inside = "")
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, name + ".rtm");
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            void Add(string entry, byte[] bytes)
            {
                using var stream = zip.CreateEntry(inside + entry).Open();
                stream.Write(bytes);
            }

            Add("meta.json", Encoding.UTF8.GetBytes($$"""
                {"mapsetId":"{{name}}","songName":"{{name}}","artistName":"The Lantern Club","audioFile":"audio.wav",
                 "hasCustomHitsounds":{{(hasCustomHitsounds ? "true" : "false")}},"timingPoints":[{"time":0,"bpm":120}],
                 "difficulties":[{"filename":"{{name}}.rtm.json"}]}
                """));
            Add(name + ".rtm.json", Encoding.UTF8.GetBytes($$"""
                {"diffId":"invented","name":"Hard","overallDifficulty":5,"notes":[{{string.Join(",", notes)}}]}
                """));
            Add("audio.wav", Wave(Constant(0, Rate * 8)));
            foreach (var (entry, bytes) in files ?? new Dictionary<string, byte[]>()) Add(entry, bytes);
            return path;
        }

        /// <summary>The set of the archive at <paramref name="path"/> as the library lists it, with its chart's notes read.</summary>
        public static BeatmapSet Read(string path)
        {
            BeatmapSet set = RtmParser.ReadArchive(path)!;
            Assert.That(set, Is.Not.Null);
            Assert.That(RtmParser.LoadDifficulty(set.Difficulties[0]), Is.True);
            return set;
        }
    }
}
