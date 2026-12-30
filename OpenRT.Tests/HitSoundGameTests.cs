using ManagedBass;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Replay;
using OpenRT.UI.Preview;
using static OpenRT.Tests.HitSoundTestKit;
using static OpenRT.Tests.KeySoundTestKit;

namespace OpenRT.Tests
{
    /// <summary>A RhythmTyper map with its own hit sounds in the game itself, on the silent device.</summary>
    [TestFixture]
    public class HitSoundGameTests
    {
        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        private string root = "";
        private AudioManager audio = null!;
        private RetryTests.Rig rig = null!;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            canvas?.Dispose();
            canvas = null;
        }

        [SetUp]
        public void SetUp()
        {
            if (canvas == null) Assert.Ignore("No Vulkan driver available in this test environment");
            root = Path.Combine(Path.GetTempPath(), "openrt-hit-game-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            audio = OpenAudio();
            rig = new RetryTests.Rig(Path.Combine(root, "data"), audio, canvas);
        }

        [TearDown]
        public void TearDown()
        {
            rig?.Dispose();
            audio?.Dispose();
            HangGuard.Until(() =>
            {
                try
                {
                    if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
                    return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return false;
                }
            }, "the game to let go of its files");
        }

        private BeatmapSet Map(string name, bool hasFiles, params string[] notes)
        {
            // Long enough that a sound still rings when it is looked for; the loop is shorter than the wait below.
            var files = new Dictionary<string, byte[]>
            {
                ["hitsounds/soft-hitnormal.wav"] = Tone(440, Rate * 5),
                ["hitsounds/soft-hitclap.wav"] = new byte[2000],
                ["hitsounds/drum-hitnormal.wav"] = Tone(550, Rate * 5),
                ["hitsounds/drum-sliderslide.wav"] = Tone(660),
            };
            return Read(Write(Path.Combine(root, "songs"), notes, hasFiles, files, name));
        }

        private ChartSoundLoader Sounds => rig.Get<ChartSoundLoader>("chartSoundLoader");

        private void StartAndLoad(BeatmapSet set)
        {
            rig.Start(set);
            HangGuard.Until(() =>
            {
                rig.Tick();
                return !rig.Waiting;
            }, "the hit sounds to load");
        }

        private static int Sample(ChartSoundLoader sounds, BeatmapSet set, string name)
        {
            HitSoundPlan plan = HitSoundPlan.Of(set.Difficulties[0], true)!;
            return sounds.Bank!.SampleHandle(HitSoundPlan.SoundId(plan.Names.ToList().IndexOf(name)));
        }

        private static int[] Channels(int sample) => Bass.SampleGetChannels(sample) ?? Array.Empty<int>();

        [Test]
        public void APlayWaitsForTheMapsSoundsAndHearsThemAtTheHitsoundsVolume()
        {
            BeatmapSet set = Map("Own sounds", true, Tap(1000, Clap), Hold(3000, 4000, DrumHold, "s"), Tap(9000, Plain));
            audio.HitsoundVolume.Value = 60;
            audio.MusicVolume.Value = 20;

            rig.Start(set);
            Assert.That((rig.Waiting, rig.LeadIn.Paused), Is.EqualTo((true, true)));
            HangGuard.Until(() =>
            {
                rig.Tick();
                return !rig.Waiting;
            }, "the hit sounds to load");
            Assert.That(rig.LeadIn.Paused, Is.False);
            Assert.That(rig.Track, Is.Not.Null, "the song is still the music");
            // The damaged clap is not among them, so its note is heard through the rest.
            Assert.That((Sounds.Bank!.LoadedCount, Sounds.Bank.DamagedCount), Is.EqualTo((3, 1)));

            rig.Typing.HandleKeyDown("a", 1000);

            int[] ringing = Channels(Sample(Sounds, set, "soft-hitnormal"));
            Assert.That(ringing, Has.Length.EqualTo(1));
            Bass.ChannelGetAttribute(ringing[0], ChannelAttribute.Volume, out float level);
            Assert.That(level, Is.EqualTo(0.5f * audio.GetEffectiveHitsoundVolume()).Within(0.001f));
        }

        [Test]
        public void AHoldsLoopStopsForAPauseAndItsReleaseAndARetryKeepsTheSounds()
        {
            BeatmapSet set = Map("Loop", true, Hold(3000, 4000, DrumHold, "s"), Tap(9000, Clap));
            StartAndLoad(set);
            int loop = Sample(Sounds, set, "drum-sliderslide");

            rig.Typing.HandleKeyDown("s", 3000);
            int[] going = Channels(loop);
            Assert.That(going, Has.Length.EqualTo(1));
            Assert.That(Bass.ChannelHasFlag(going[0], BassFlags.Loop), Is.True);

            rig.Call("PausePlay");
            Assert.That(Channels(loop), Is.Empty, "a pause silences it");
            rig.Call("ResumePlay");
            Assert.That(Channels(loop), Has.Length.EqualTo(1), "and it goes on with the play");

            rig.Typing.HandleKeyUp("s", 4000);
            Assert.That(Channels(loop), Is.Empty);

            var bank = Sounds.Bank;
            rig.RetryNow();
            Assert.That(rig.Waiting, Is.False);
            Assert.That(Sounds.Bank, Is.SameAs(bank));
            rig.Typing.HandleKeyDown("s", 3000);
            Assert.That(Channels(loop), Has.Length.EqualTo(1));

            rig.Call("ReturnToSongSelect");
            Assert.That(Channels(loop), Is.Empty, "leaving the play stops it");
        }

        [Test]
        public void NoKeyIsJudgedWhileThePlayWaitsForItsHitSounds()
        {
            BeatmapSet set = Map("Waiting", true, Tap(0, Clap));
            rig.Skins.InitialDelayMs.Value = 0;
            rig.Start(set);
            Assert.That(rig.Waiting, Is.True);

            rig.Host.PlayfieldKeyDown(new OpenRT.Input.TimestampedKeyEvent(Veldrid.Key.A, true, Veldrid.ModifierKeys.None, 0));

            Assert.That(set.Difficulties[0].Notes[0].Hit, Is.False);
        }

        [Test]
        public void APauseDuringTheWaitKeepsThePlayHeldUntilItIsClosed()
        {
            rig.Start(Map("Paused", true, Tap(1000, Clap)));
            rig.Call("PausePlay");
            rig.Call("ResumePlay");
            Assert.That((rig.Waiting, rig.LeadIn.Paused), Is.EqualTo((true, true)), "closing the menu starts no play without sounds");

            rig.Call("PausePlay");
            HangGuard.Until(() =>
            {
                rig.Tick();
                return !rig.Waiting;
            }, "the hit sounds to load");
            Assert.That((rig.LeadIn.Paused, rig.Track!.IsPlaying), Is.EqualTo((true, false)), "the menu is still open");

            rig.Call("ResumePlay");
            Assert.That(rig.LeadIn.Paused, Is.False);
        }

        [Test]
        public void HitSoundsKeepTheirOwnSpeedAtAnotherSpeed()
        {
            rig.Game.SetPlaybackRatePermille(1500);

            StartAndLoad(Map("Fast", true, Tap(1000, Clap)));

            Assert.That((Sounds.Bank!.Rate, rig.Track!.Rate), Is.EqualTo((1.0, 1.5)));
        }

        [Test]
        public void AWatchedReplayIsHeardThroughTheMapsSounds()
        {
            BeatmapSet set = Map("Watched", true, Tap(1000, Clap));
            StartAndLoad(set);
            rig.Recorder.RecordKeyDown("a", TimeSpan.FromMilliseconds(1000).Ticks);
            rig.Recorder.RecordKeyUp("a", TimeSpan.FromMilliseconds(1050).Ticks);
            var replay = new ReplayPlayer(rig.Recorder.Finish(rig.Scores)!);
            rig.Call("ReturnToSongSelect");

            rig.Call("BeginReplayGameplay", replay, null, set, set.Difficulties[0], PlayStart.First);
            HangGuard.Until(() =>
            {
                rig.Tick();
                return !rig.Waiting;
            }, "the hit sounds to load");
            int sample = Sample(Sounds, set, "soft-hitnormal");
            Assert.That(Channels(sample), Is.Empty);
            replay.AdvanceTo(1200, rig.Typing);

            Assert.That(Channels(sample), Has.Length.EqualTo(1));
        }

        [Test]
        public void SoundsOverTheMemoryLimitAllFallBackAndHoldNothingUp()
        {
            BeatmapSet set = Map("Too large", true, Tap(1000, Clap));
            HitSoundPlan plan = HitSoundPlan.Of(set.Difficulties[0], true)!;
            using var loader = new ChartSoundLoader(audio, bankByteLimit: 1000);

            loader.Want(ChartSoundRequest.OfHitSounds(set, set.Difficulties[0], plan));
            HangGuard.Until(() =>
            {
                loader.Update();
                return loader.IsReady;
            }, "the load to give up");

            Assert.That(loader.Bank, Is.Null);
            int clap = plan.Names.ToList().IndexOf("soft-hitnormal");
            Assert.That(((IHitSoundOutput)loader).Has(HitSoundPlan.SoundId(clap)), Is.False);
        }

        [Test]
        public void APlainMapWithoutFilesStartsAtOnceWithoutSoundsOfItsOwn()
        {
            rig.Start(Map("Plain", false, Tap(1000, Plain), Hold(3000, 4000, PlainHold)));

            Assert.That(rig.Waiting, Is.False);
            Assert.That(rig.Typing.HitSounds, Is.Null);
        }
    }
}
