using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Library;
using static OpenRT.Tests.HitSoundTestKit;

namespace OpenRT.Tests
{
    /// <summary>Which hit sounds a chart's notes choose, and which of a map's files hold them.</summary>
    [TestFixture]
    public class HitSoundReadingTests
    {
        private string root = "";

        [SetUp]
        public void SetUp() => root = Path.Combine(Path.GetTempPath(), "openrt-hit-reading-" + Guid.NewGuid().ToString("N"));

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private BeatmapDifficulty Chart(params string[] notes) => Read(Write(root, notes, false, name: Guid.NewGuid().ToString("N"))).Difficulties[0];

        private static string[] Chosen(HitSoundPlan plan, HitSoundPlan.Moment moment) =>
            Enumerable.Range(moment.First, moment.Count).Select(i => plan.Choices[i])
                .Select(c => (c.Numbered >= 0 ? plan.Names[c.Numbered] + " or " : "") + plan.Names[c.Plain]).ToArray();

        [Test]
        public void AChartOfPlainHitSoundsWithoutFilesNeedsNone()
        {
            BeatmapDifficulty plain = Chart(Tap(1000, Plain), Tap(2000, null), Hold(3000, 4000, PlainHold), Hold(5000, 6000, null));

            Assert.That(HitSoundPlan.Of(plain, hasMapFiles: false), Is.Null);
            Assert.That(HitSoundPlan.Of(plain, hasMapFiles: true), Is.Not.Null, "the map's own files may be the plain sound");
        }

        [TestCase("""{"sampleSet":"soft","volume":100,"sounds":{"hitnormal":true}}""")]
        [TestCase("""{"sampleSet":"normal","volume":100,"sounds":{"hitnormal":true,"hitwhistle":true}}""")]
        [TestCase("""{"sampleSet":"normal","volume":100,"sounds":{"hitnormal":false,"hitfinish":true}}""")]
        [TestCase("""{"sampleSet":"normal","volume":40,"sounds":{"hitnormal":true}}""")]
        public void AnyOtherChoiceNeedsThem(string hitsound) =>
            Assert.That(HitSoundPlan.Of(Chart(Tap(1000, hitsound)), hasMapFiles: false), Is.Not.Null);

        [Test]
        public void ANotesChoiceIsItsSetItsSoundsItsVariantAndItsVolume()
        {
            const string numbered = """{"sampleSet":"drum","volume":100,"index":7,"sounds":{"hitnormal":true}}""";
            HitSoundPlan plan = HitSoundPlan.Of(Chart(Tap(1000, Clap), Tap(2000, numbered), Hold(3000, 4000, DrumHold)), hasMapFiles: false)!;

            Assert.That((Chosen(plan, plan.Notes[0].Start), plan.Notes[0].Start.Volume),
                Is.EqualTo((new[] { "soft-hitnormal", "soft-hitclap" }, 0.5f)));
            Assert.That(Chosen(plan, plan.Notes[1].Start), Is.EqualTo(new[] { "drum-hitnormal7 or drum-hitnormal" }));
            HitSoundPlan.Note hold = plan.Notes[2];
            Assert.That((Chosen(plan, hold.Start), hold.Start.Volume, plan.Names[hold.Loop], hold.LoopVolume),
                Is.EqualTo((new[] { "drum-hitnormal" }, 0.8f, "drum-sliderslide", 0.6f)));
            Assert.That((Chosen(plan, hold.End), hold.End.Volume), Is.EqualTo((new[] { "drum-hitfinish" }, 0.4f)));
        }

        [Test]
        public void AConvertedMapKeepsTheChoice()
        {
            const string numbered = """{"sampleSet":"drum","volume":100,"index":7,"sounds":{"hitnormal":true}}""";
            string ortm = Path.Combine(root, "converted.ortm");
            Assert.That(OrtmConverter.ConvertRtmToOrtm(Write(root, new[] { Tap(1000, numbered) }, false), ortm).Succeeded, Is.True);

            HitSoundPlan plan = HitSoundPlan.Of(Read(ortm).Difficulties[0], hasMapFiles: false)!;

            Assert.That(Chosen(plan, plan.Notes[0].Start), Is.EqualTo(new[] { "drum-hitnormal7 or drum-hitnormal" }));
        }

        [TestCase("""{"sampleSet":"soft","volume":100,"sounds":{"hitnormal":false}}""", TestName = "nothing chosen")]
        [TestCase("""{"sampleSet":"soft","volume":0,"sounds":{"hitnormal":true}}""", TestName = "volume zero")]
        [TestCase("""{"sampleSet":"soft","sounds":{"hitnormal":true}}""", TestName = "a tap without a volume")]
        [TestCase("""{"sampleSet":"made up","volume":100,"sounds":{"hitnormal":true}}""", TestName = "an unknown set")]
        public void WhatIsSilentInRhythmTyperIsSilent(string hitsound)
        {
            HitSoundPlan.Moment moment = HitSoundPlan.Of(Chart(Tap(1000, hitsound)), hasMapFiles: true)!.Notes[0].Start;

            Assert.That(moment.Default, Is.False);
            Assert.That(moment.Count == 0 || moment.Volume == 0f, Is.True);
        }

        [Test]
        public void OnlyTheNamesANoteCanAskForAreHitSoundFiles()
        {
            string path = Write(root, new[] { Tap(1000, Clap) }, true, new Dictionary<string, byte[]>
            {
                ["hitsounds/deeper/soft-hitclap.ogg"] = new byte[200],
                ["hitsounds/soft-hitclap.wav"] = new byte[200],
                ["hitsounds/normal-hitnormal12.mp3"] = new byte[200],
                ["hitsounds/drum-sliderslide.wav"] = new byte[200],
                ["hitsounds/normal-hitnormal0.wav"] = new byte[200],
                ["hitsounds/normal-sliderslide2.wav"] = new byte[200],
                ["hitsounds/Soft-HitClap.wav"] = new byte[200],
                ["hitsounds/soft-hitfinish.flac"] = new byte[200],
                ["hitsounds/music.wav"] = new byte[200],
                ["soft-hitwhistle.wav"] = new byte[200],
                ["hitsounds/drum-hitclap.wav"] = new byte[HitSoundFiles.MaxFileBytes + 1],
            }, inside: "map/");
            using ISongFiles files = SongFiles.OpenArchive(path);

            var found = HitSoundFiles.Find(files, "map/hitsounds/", out int leftOut);

            Assert.That(found.Select(f => (f.Name, f.Extension, f.File.Name)), Is.EqualTo(new[]
            {
                ("drum-sliderslide", ".wav", "map/hitsounds/drum-sliderslide.wav"),
                ("normal-hitnormal12", ".mp3", "map/hitsounds/normal-hitnormal12.mp3"),
                ("soft-hitclap", ".wav", "map/hitsounds/soft-hitclap.wav"),
            }));
            Assert.That(leftOut, Is.EqualTo(1), "the file over the limit");
        }

        [Test]
        public void AMapHoldsNoMoreHitSoundFilesThanTheLimit()
        {
            var many = Enumerable.Range(1, HitSoundFiles.MaxFiles + 3)
                .ToDictionary(i => $"hitsounds/soft-hitclap{i}.wav", _ => new byte[1]);
            using ISongFiles files = SongFiles.OpenArchive(Write(root, new[] { Tap(1000, Clap) }, true, many));

            var found = HitSoundFiles.Find(files, HitSoundFiles.Folder, out int leftOut);

            Assert.That((found.Count, leftOut), Is.EqualTo((HitSoundFiles.MaxFiles, 3)));
        }

        [Test]
        public void AMapsHitSoundFilesHoldNoMoreBytesTogetherThanTheLimit()
        {
            // Twelve full files leave 8 MiB: too little for a thirteenth, enough for the smaller file after it.
            var full = new byte[HitSoundFiles.MaxFileBytes];
            var files = Enumerable.Range(10, 13).ToDictionary(i => $"hitsounds/soft-hitclap{i}.wav", _ => full);
            files["hitsounds/soft-hitfinish.wav"] = new byte[HitSoundFiles.MaxTotalBytes - 12 * HitSoundFiles.MaxFileBytes];
            using ISongFiles archive = SongFiles.OpenArchive(Write(root, new[] { Tap(1000, Clap) }, true, files));

            var found = HitSoundFiles.Find(archive, HitSoundFiles.Folder, out int leftOut);

            Assert.That(found.Sum(f => f.File.Length), Is.EqualTo(HitSoundFiles.MaxTotalBytes));
            Assert.That((found.Count, leftOut), Is.EqualTo((13, 1)));
            Assert.That(found.Select(f => f.Name), Does.Not.Contain("soft-hitclap22"));
        }

        [Test]
        public void TheFilesComeFromTheMapAndOnlyThoseTheChartAsksFor()
        {
            var files = new Dictionary<string, byte[]>
            {
                ["hitsounds/soft-hitnormal.wav"] = new byte[99],
                ["hitsounds/drum-hitclap.wav"] = Tone(660),
            };
            BeatmapSet set = Read(Write(root, new[] { Tap(1000, Clap) }, true, files));
            HitSoundPlan plan = HitSoundPlan.Of(set.Difficulties[0], true)!;

            using HitSoundSources sources = HitSoundSources.Open(set, plan);

            int normal = plan.Names.ToList().IndexOf("soft-hitnormal");
            Assert.That(sources.Sources.Select(s => s.Id), Is.EqualTo(new[] { HitSoundPlan.SoundId(normal) }));
            byte[] silent = sources.Sources[0].Read()!;
            Assert.That(silent.Length, Is.GreaterThan(99), "a file under 100 bytes is silence on purpose");
            Assert.That(silent.Skip(44), Is.All.Zero);
        }

        [Test]
        public void AMapThatDoesNotSayItBringsSoundsHasItsFilesLeftAlone()
        {
            var files = new Dictionary<string, byte[]> { ["hitsounds/soft-hitclap.wav"] = Tone(880) };
            BeatmapSet set = Read(Write(root, new[] { Tap(1000, Clap) }, false, files));
            HitSoundPlan plan = HitSoundPlan.Of(set.Difficulties[0], set.Meta.HasCustomHitsounds)!;

            using HitSoundSources sources = HitSoundSources.Open(set, plan);

            Assert.That(sources.Sources, Is.Empty);
        }
    }
}
