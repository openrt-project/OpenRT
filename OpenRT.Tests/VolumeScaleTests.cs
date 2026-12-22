using System;
using NUnit.Framework;
using OpenRT.Audio;

namespace OpenRT.Tests
{
    [TestFixture]
    public class VolumeScaleTests
    {
        private static double Db(float gain) => 20.0 * Math.Log10(gain);

        [Test]
        public void SlidersMoveTheLevelEvenlyInDecibels()
        {
            Assert.That(AudioManager.SliderDb(100), Is.EqualTo(0.0));
            Assert.That(AudioManager.SliderDb(50), Is.EqualTo(-20.0).Within(1e-9));
            Assert.That(AudioManager.SliderDb(25), Is.EqualTo(-30.0).Within(1e-9));
            Assert.That(AudioManager.SliderDb(0), Is.EqualTo(double.NegativeInfinity));
        }

        [Test]
        public void FullVolumeLeavesSixDecibelsOfHeadroom()
        {
            Assert.That(Db(AudioManager.Gain(100, 100)), Is.EqualTo(-6.0).Within(1e-4));
            Assert.That(AudioManager.Gain(100, 100), Is.LessThan(1f), "music and hitsounds together stay below full scale");
        }

        [Test]
        public void MasterAndChannelLevelsAdd()
        {
            Assert.That(Db(AudioManager.Gain(50, 100)), Is.EqualTo(-26.0).Within(1e-4));
            Assert.That(Db(AudioManager.Gain(50, 50)), Is.EqualTo(-46.0).Within(1e-4));
        }

        [Test]
        public void ZeroOnEitherSliderIsSilent()
        {
            Assert.That(AudioManager.Gain(0, 100), Is.EqualTo(0f));
            Assert.That(AudioManager.Gain(100, 0), Is.EqualTo(0f));
        }

        [Test]
        public void LouderSlidersAreNeverQuieter()
        {
            float previous = 0f;
            for (int percent = 0; percent <= 100; percent++)
            {
                float gain = AudioManager.Gain(100, percent);
                Assert.That(gain, Is.GreaterThanOrEqualTo(previous), $"{percent}%");
                previous = gain;
            }
        }
    }
}
