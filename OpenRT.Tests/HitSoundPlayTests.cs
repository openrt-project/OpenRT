using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using static OpenRT.Tests.HitSoundTestKit;
using static OpenRT.Tests.KeySoundTestKit;

namespace OpenRT.Tests
{
    /// <summary>What a play hears of the hit sounds its chart chooses, and when.</summary>
    [TestFixture]
    public class HitSoundPlayTests
    {
        private string root = "";

        [SetUp]
        public void SetUp() => root = Path.Combine(Path.GetTempPath(), "openrt-hit-sounds-" + Guid.NewGuid().ToString("N"));

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private BeatmapDifficulty Chart(params string[] notes) => Read(Write(root, notes, false, name: Guid.NewGuid().ToString("N"))).Difficulties[0];

        private (HitSoundPlay Play, RecordingHitSounds Output, HitSoundPlan Plan) PlayOf(params string[] notes)
        {
            HitSoundPlan plan = HitSoundPlan.Of(Chart(notes), hasMapFiles: true)!;
            var output = new RecordingHitSounds();
            return (new HitSoundPlay(plan, output), output, plan);
        }

        [Test]
        public void ANotesSoundsPlayTogetherAtItsVolume()
        {
            var (play, output, plan) = PlayOf(Tap(1000, Clap));
            output.Load(plan, "soft-hitnormal", "soft-hitclap");

            play.Hit(0);

            Assert.That(output.Take(), Is.EqualTo(new[] { "soft-hitnormal 0.5", "soft-hitclap 0.5" }));
        }

        [Test]
        public void ANumberedSoundWithoutAFileIsThePlainOneOfItsSet()
        {
            const string numbered = """{"sampleSet":"drum","volume":100,"index":7,"sounds":{"hitnormal":true}}""";
            var (play, output, plan) = PlayOf(Tap(1000, numbered), Tap(2000, numbered.Replace("7", "8")));
            output.Load(plan, "drum-hitnormal7", "drum-hitnormal");

            play.Hit(0);
            play.Hit(1);

            Assert.That(output.Take(), Is.EqualTo(new[] { "drum-hitnormal7 1", "drum-hitnormal 1" }));
        }

        [Test]
        public void TheGamesHitSoundStandsInForWhatHasNoFile()
        {
            const string whistle = """{"sampleSet":"soft","volume":30,"sounds":{"hitwhistle":true}}""";
            var (play, output, plan) = PlayOf(Tap(1000, Clap), Tap(2000, whistle));

            play.Hit(0);
            Assert.That(output.Take(), Is.EqualTo(new[] { "default 0.5" }), "once, not once for each sound");

            output.Load(plan, "soft-hitclap");
            play.Hit(0);
            Assert.That(output.Take(), Is.EqualTo(new[] { "soft-hitclap 0.5", "default 0.5" }), "the basic sound is still owed");

            play.Hit(1);
            Assert.That(output.Take(), Is.EqualTo(new[] { "default 0.3" }), "a note is never silent for want of files");

            output.Load(plan, "soft-hitnormal");
            play.Hit(0);
            Assert.That(output.Take(), Is.EqualTo(new[] { "soft-hitnormal 0.5", "soft-hitclap 0.5" }));
        }

        [TestCase("""{"sampleSet":"soft","volume":100,"sounds":{"hitnormal":false}}""", TestName = "nothing chosen")]
        [TestCase("""{"sampleSet":"soft","volume":0,"sounds":{"hitnormal":true}}""", TestName = "volume zero")]
        [TestCase("""{"sampleSet":"soft","sounds":{"hitnormal":true}}""", TestName = "a tap without a volume")]
        [TestCase("""{"sampleSet":"made up","volume":100,"sounds":{"hitnormal":true}}""", TestName = "an unknown set")]
        public void WhatIsSilentInRhythmTyperIsSilent(string hitsound)
        {
            var (play, output, _) = PlayOf(Tap(1000, hitsound), Tap(2000, Clap));

            play.Hit(0);

            Assert.That(output.Take(), Is.Empty);
        }

        [Test]
        public void AHoldSoundsItsStartItsLoopAndItsEnd()
        {
            var (play, output, plan) = PlayOf(Hold(1000, 2000, DrumHold));
            output.Load(plan, "drum-hitnormal", "drum-sliderslide", "drum-hitfinish");

            play.Hit(0);
            Assert.That(output.Take(), Is.EqualTo(new[] { "drum-hitnormal 0.8", "loop drum-sliderslide 0.6" }));
            play.Complete(0);
            play.Complete(0);

            Assert.That(output.Take(), Is.EqualTo(new[] { "stop 1", "drum-hitfinish 0.4" }), "told twice, heard once");
        }

        [Test]
        public void AHoldLetGoTooEarlyHasNoEndAndTakenUpAgainOnlyItsLoop()
        {
            var (play, output, plan) = PlayOf(Hold(1000, 2000, DrumHold));
            output.Load(plan, "drum-hitnormal", "drum-sliderslide", "drum-hitfinish");
            play.Hit(0);
            output.Take();

            play.Lose(0);
            play.Complete(0);
            Assert.That(output.Take(), Is.EqualTo(new[] { "stop 1" }));

            play.Resume(0);
            play.Complete(0);
            Assert.That(output.Take(), Is.EqualTo(new[] { "loop drum-sliderslide 0.6", "stop 2", "drum-hitfinish 0.4" }));
        }

        [Test]
        public void ALoopStopsForAPauseAndWhenItsHoldRunsOut()
        {
            var (play, output, plan) = PlayOf(Hold(1000, 2000, DrumHold));
            output.Load(plan, "drum-sliderslide");
            play.Hit(0);
            output.Take();

            play.Pause();
            play.Continue();
            Assert.That(output.Take(), Is.EqualTo(new[] { "stop 1", "loop drum-sliderslide 0.6" }));

            long end = TimeSpan.FromMilliseconds(2000).Ticks, grace = TimeSpan.FromMilliseconds(150).Ticks;
            play.Update(end + grace, grace);
            Assert.That(output.Take(), Is.Empty, "the hold may still be let go");
            play.Update(end + grace + 1, grace);
            play.Pause();
            play.Continue();
            Assert.That(output.Take(), Is.EqualTo(new[] { "stop 2" }));

            play.Reset();
            Assert.That(output.Take(), Is.Empty);
        }

        private static (PlayfieldDrawable Playfield, ScoreProcessor Scores, RecordingSamplePlayer Samples) Playfield(int? rhythmJudge = null)
        {
            var samples = new RecordingSamplePlayer();
            var scores = new ScoreProcessor { OverallDifficulty = 5, RhythmJudgeLevel = rhythmJudge };
            var skins = new SkinManager(Path.Combine(Path.GetTempPath(), "openrt-hit-sound-skins-" + Guid.NewGuid().ToString("N")));
            return (new PlayfieldDrawable(skins, samples, scores), scores, samples);
        }

        [Test]
        public void APlainChartSoundsAsTheGamesHitSoundAsBefore()
        {
            var (playfield, _, samples) = Playfield();
            playfield.LoadDifficulty(Chart(Tap(1000, Plain)));

            playfield.HandleKeyDown("a", 1000);

            Assert.That(samples.Played, Is.EqualTo(new[] { ("hitsound", 1f) }));
        }

        [TestCase(null, TestName = "RhythmTyper judging")]
        [TestCase(7, TestName = "Rhythm Judge")]
        public void APlayHearsAHoldThroughItsJudging(int? rhythmJudge)
        {
            var (playfield, _, samples) = Playfield(rhythmJudge);
            BeatmapDifficulty chart = Chart(Hold(1000, 2000, DrumHold, "s"), Hold(3000, 4000, DrumHold, "s"), Tap(5000, Clap));
            HitSoundPlan plan = HitSoundPlan.Of(chart, hasMapFiles: true)!;
            var output = new RecordingHitSounds();
            output.Load(plan,
                "drum-hitnormal", "drum-sliderslide", "drum-hitfinish", "soft-hitnormal", "soft-hitclap");
            playfield.LoadDifficulty(chart);
            playfield.HitSounds = new HitSoundPlay(plan, output);

            playfield.HandleKeyDown("s", 1000);
            playfield.HandleKeyUp("s", 2000);
            Assert.That(output.Take(), Is.EqualTo(new[]
                { "drum-hitnormal 0.8", "loop drum-sliderslide 0.6", "stop 1", "drum-hitfinish 0.4" }));

            playfield.HandleKeyDown("s", 3000);
            playfield.HandleKeyUp("s", 3200);
            Assert.That(output.Take(), Is.EqualTo(new[] { "drum-hitnormal 0.8", "loop drum-sliderslide 0.6", "stop 2" }),
                "let go too early");

            playfield.HandleKeyDown("a", 5000);
            Assert.That(output.Take(), Is.EqualTo(new[] { "soft-hitnormal 0.5", "soft-hitclap 0.5" }));
            Assert.That(samples.Count("hitsound"), Is.Zero);

            playfield.HandleKeyDown("d", 5100);
            Assert.That(output.Take(), Is.Empty, "a key press that hits nothing is heard as before");
        }

        [Test]
        public void AutoplayHearsTheEndOfAHold()
        {
            var (playfield, scores, _) = Playfield();
            BeatmapDifficulty chart = Chart(Hold(1000, 2000, DrumHold));
            HitSoundPlan plan = HitSoundPlan.Of(chart, hasMapFiles: true)!;
            var output = new RecordingHitSounds();
            output.Load(plan, "drum-hitnormal", "drum-hitfinish");
            playfield.LoadDifficulty(chart);
            playfield.HitSounds = new HitSoundPlay(plan, output);
            using var audio = new OpenRT.Audio.AudioManager();
            var autoplay = new AutoplayEngine(playfield, audio, scores);
            autoplay.SetDifficulty(chart);

            autoplay.Update(1000);
            autoplay.Update(2000);

            Assert.That(output.Take(), Is.EqualTo(new[] { "drum-hitnormal 0.8", "drum-hitfinish 0.4" }));
        }
    }

    /// <summary>Records what a play would sound like. It holds the sounds of <see cref="Loaded"/>, and its loops are numbers.</summary>
    internal sealed class RecordingHitSounds : IHitSoundOutput
    {
        private readonly Dictionary<int, string> heardNames = new();
        private int loops;

        public HashSet<int> Loaded { get; } = new();

        /// <summary>What was heard or stopped, in order.</summary>
        public List<string> Heard { get; } = new();

        /// <summary>Loads the sounds of these names of the plan, as from the map's files.</summary>
        public void Load(HitSoundPlan plan, params string[] names)
        {
            foreach (string name in names)
            {
                int slot = plan.Names.ToList().IndexOf(name);
                Assert.That(slot, Is.GreaterThanOrEqualTo(0), $"the plan asks for no {name}");
                Loaded.Add(HitSoundPlan.SoundId(slot));
                heardNames[HitSoundPlan.SoundId(slot)] = name;
            }
        }

        public bool Has(int soundId) => Loaded.Contains(soundId);

        public void Play(int soundId, float volume) => Heard.Add(FormattableString.Invariant($"{heardNames[soundId]} {volume:0.##}"));

        public int StartLoop(int soundId, float volume)
        {
            Heard.Add(FormattableString.Invariant($"loop {heardNames[soundId]} {volume:0.##}"));
            return ++loops;
        }

        public void StopLoop(int loop) => Heard.Add($"stop {loop}");

        public void PlayDefault(float volume) => Heard.Add(FormattableString.Invariant($"default {volume:0.##}"));

        /// <summary>What was heard since the last call.</summary>
        public string[] Take()
        {
            string[] heard = Heard.ToArray();
            Heard.Clear();
            return heard;
        }
    }
}
