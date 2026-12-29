using System;
using System.IO;
using System.Linq;
using System.Reflection;
using ManagedBass;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Input;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>How loud the menus' click is, on the sound library's device without an output.</summary>
    [TestFixture, NonParallelizable]
    public class MenuClickVolumeTests
    {
        private sealed class Menu : InputLayer
        {
            public override bool IsOpen => true;
            public override bool HandleKeyDown(in TimestampedKeyEvent e) => MenuClick.AskIf(true);
        }

        private readonly string root = Path.Combine(Path.GetTempPath(), "openrt-menu-click-volume-" + Guid.NewGuid().ToString("N"));
        private AudioManager audio = null!;
        private InputStack stack = null!;

        [SetUp]
        public void SetUp()
        {
            audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS is not available in this test environment");
            Directory.CreateDirectory(root);
            stack = new InputStack(new Menu(), menuClick: () => audio.PlaySample("buttonsound"));
        }

        [TearDown]
        public void TearDown()
        {
            audio.UseDevice();
            Bass.Start();
            audio.Dispose();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private int Load(string key)
        {
            string file = Path.Combine(root, key + ".wav");
            // Two seconds, so that it still sounds when the test looks.
            File.WriteAllBytes(file, HitSoundTestKit.Tone(440.0, frames: 88_200));
            var channel = audio.LoadSample(key, file)!;
            return (int)typeof(SampleChannel).GetField("sampleHandle", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(channel)!;
        }

        private void Press() => stack.KeyDown(new TimestampedKeyEvent(Key.Enter, true, ModifierKeys.None, 0.0, false));

        // The levels of what sounds from a sample, the loudest first.
        private static float[] Levels(int sample) => (Bass.SampleGetChannels(sample) ?? Array.Empty<int>())
            .Select(channel => (float)Bass.ChannelGetAttribute(channel, ChannelAttribute.Volume)).OrderDescending().ToArray();

        [Test]
        public void AtFullVolumeAClickIsAsLoudAsAHitSound()
        {
            int click = Load("buttonsound"), hit = Load("hitsound");

            Press();
            audio.PlaySample("hitsound");

            Assert.That(Levels(click), Has.Length.EqualTo(1).And.All.GreaterThan(0f));
            Assert.That(Levels(click), Is.EqualTo(Levels(hit)));
        }

        [Test]
        public void AChangedVolumeIsHeardAtTheNextClick()
        {
            int click = Load("buttonsound");
            Press();

            audio.ButtonVolume.Value = 50.0;
            Press();

            float full = AudioManager.Gain(100.0, 100.0), half = AudioManager.Gain(100.0, 50.0);
            Assert.That(half, Is.LessThan(full));
            Assert.That(Levels(click), Is.EqualTo(new[] { full, half }).Within(0.0001f));
        }

        [TestCase("buttons")]
        [TestCase("master")]
        [TestCase("mute")]
        public void WithTheButtonsAtZeroOrTheSoundOffNothingIsPlayed(string off)
        {
            int click = Load("buttonsound");
            if (off == "buttons") audio.ButtonVolume.Value = 0.0;
            else if (off == "master") audio.MasterVolume.Value = 0.0;
            else audio.Muted.Value = true;

            Press();

            Assert.That(Levels(click), Is.Empty);
        }

        [Test]
        public void APressWorksWithoutTheSoundOrAnOutputToPlayItOn([Values] bool loaded)
        {
            // What the sound library let go of answers like an output that is gone: with an error, not with a sound.
            if (loaded) Assert.That(Bass.SampleFree(Load("buttonsound")), Is.True);

            Assert.That(ConsoleLog.LinesWith("[", Press), Is.Empty);
        }

        [Test]
        public void APressIsSilentWhileTheSoundOutputIsGone()
        {
            int click = Load("buttonsound");
            audio.UseDevice();
            Assert.That(Bass.Stop(), Is.True);
            Assert.That(audio.FollowOutput(), Is.True);
            Assert.That(audio.HasOutput, Is.False);

            Assert.That(ConsoleLog.LinesWith("[", Press), Is.Empty);
            Assert.That(Levels(click), Is.Empty);
        }

        [Test]
        public void AClickSoundsBesidePlayingMusic()
        {
            int click = Load("buttonsound");
            using var music = audio.LoadTrack(HitSoundTestKit.Tone(220.0, frames: 88_200))!;
            Assert.That(music.Play(), Is.True);

            Press();

            Assert.That(music.IsPlaying, Is.True);
            Assert.That(Levels(click), Is.EqualTo(new[] { AudioManager.Gain(100.0, 100.0) }).Within(0.0001f));
        }
    }
}
