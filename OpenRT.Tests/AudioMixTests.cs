using NUnit.Framework;
using OpenRT.Audio;

namespace OpenRT.Tests
{
    /// <summary>
    /// How the volume sliders and mute reach the music. The tracks here have no stream behind them, so these tests run without
    /// an audio device; they check the levels the mixer hands the tracks.
    /// </summary>
    [TestFixture]
    public class AudioMixTests
    {
        private AudioManager audio = null!;

        [SetUp]
        public void SetUp() => audio = new AudioManager();

        [TearDown]
        public void TearDown() => audio.Dispose();

        [Test]
        public void MutingSilencesEveryGroupAndUnmutingRestoresTheSliders()
        {
            audio.MasterVolume.Value = 80;
            audio.MusicVolume.Value = 60;
            float music = audio.GetEffectiveMusicVolume();
            float hitsounds = audio.GetEffectiveHitsoundVolume();
            float buttons = audio.GetEffectiveButtonVolume();

            audio.Muted.Value = true;
            Assert.That(audio.GetEffectiveMusicVolume(), Is.Zero);
            Assert.That(audio.GetEffectiveHitsoundVolume(), Is.Zero);
            Assert.That(audio.GetEffectiveButtonVolume(), Is.Zero);
            Assert.That(audio.MasterVolume.Value, Is.EqualTo(80));

            audio.Muted.Value = false;
            Assert.That(audio.GetEffectiveMusicVolume(), Is.EqualTo(music));
            Assert.That(audio.GetEffectiveHitsoundVolume(), Is.EqualTo(hitsounds));
            Assert.That(audio.GetEffectiveButtonVolume(), Is.EqualTo(buttons));
        }

        [Test]
        public void AnAdoptedTrackFollowsMasterMusicAndMute()
        {
            var track = audio.Adopt(new AudioTrack(0));
            Assert.That(track.MixGain, Is.EqualTo(audio.GetEffectiveMusicVolume()));

            audio.MasterVolume.Value = 50;
            Assert.That(track.MixGain, Is.EqualTo(AudioManager.Gain(50, 100)));

            audio.MusicVolume.Value = 25;
            Assert.That(track.MixGain, Is.EqualTo(AudioManager.Gain(50, 25)));

            audio.Muted.Value = true;
            Assert.That(track.MixGain, Is.Zero);
        }

        [Test]
        public void ADisposedTrackNoLongerFollowsTheSliders()
        {
            var track = audio.Adopt(new AudioTrack(0));
            audio.MasterVolume.Value = 50;
            float before = track.MixGain;

            track.Dispose();
            audio.MasterVolume.Value = 90;

            Assert.That(track.MixGain, Is.EqualTo(before));
        }

        [Test]
        public void AdoptingTwiceReturnsTheSameTrackAndDisposingTwiceIsHarmless()
        {
            var track = new AudioTrack(0);
            Assert.That(audio.Adopt(track), Is.SameAs(track));
            Assert.That(audio.Adopt(track), Is.SameAs(track));

            track.Dispose();
            Assert.DoesNotThrow(() => track.Dispose());
        }

        [Test]
        public void AFadeScalesTheTrackWithoutChangingItsMixGain()
        {
            var track = audio.Adopt(new AudioTrack(0));
            audio.MasterVolume.Value = 70;
            float gain = track.MixGain;

            track.Fade = 0.25f;
            audio.MusicVolume.Value = 40;

            Assert.That(track.Fade, Is.EqualTo(0.25f));
            Assert.That(track.MixGain, Is.EqualTo(AudioManager.Gain(70, 40)));
            Assert.That(gain, Is.Not.EqualTo(track.MixGain));
        }
    }
}
