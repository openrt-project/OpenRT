using OpenRT.Audio;

namespace OpenRT.Tests
{
    /// <summary>
    /// The fade envelopes and the objects that run them. The tracks have no stream behind them, so these tests run without an
    /// audio device and check the levels the fades give.
    /// </summary>
    [TestFixture]
    public class MusicFadeTests
    {
        [Test]
        public void TheFadeOutFallsLinearlyOverOneHundredFiftyMilliseconds()
        {
            Assert.That(MusicFade.OutMs, Is.EqualTo(150));
            Assert.That(MusicFade.Out(0), Is.EqualTo(1f));
            Assert.That(MusicFade.Out(75), Is.EqualTo(0.5f).Within(1e-6));
            Assert.That(MusicFade.Out(149), Is.EqualTo(1f / 150f).Within(1e-6));
            Assert.That(MusicFade.Out(150), Is.Zero);
            Assert.That(MusicFade.Out(10_000), Is.Zero);
            Assert.That(MusicFade.Out(-20), Is.EqualTo(1f));
        }

        [Test]
        public void TheFadeInWaitsThirtyMillisecondsThenRisesOverTwoHundredTwentyMilliseconds()
        {
            Assert.That(MusicFade.InDelayMs, Is.EqualTo(30));
            Assert.That(MusicFade.InMs, Is.EqualTo(220));
            Assert.That(MusicFade.In(0), Is.Zero);
            Assert.That(MusicFade.In(30), Is.Zero);
            Assert.That(MusicFade.In(31), Is.EqualTo(1f / 220f).Within(1e-6));
            Assert.That(MusicFade.In(140), Is.EqualTo(0.5f).Within(1e-6));
            Assert.That(MusicFade.In(250), Is.EqualTo(1f));
            Assert.That(MusicFade.In(5000), Is.EqualTo(1f));
            Assert.That(MusicFade.In(-5), Is.Zero);
        }

        [Test]
        public void BothEnvelopesNeverLeaveTheZeroToOneRangeAndNeverTurnTheWrongWay()
        {
            float previousOut = 1f, previousIn = 0f;
            for (long ms = -10; ms < 400; ms++)
            {
                float fadeOut = MusicFade.Out(ms), fadeIn = MusicFade.In(ms);
                Assert.That(fadeOut, Is.InRange(0f, 1f));
                Assert.That(fadeIn, Is.InRange(0f, 1f));
                Assert.That(fadeOut, Is.LessThanOrEqualTo(previousOut));
                Assert.That(fadeIn, Is.GreaterThanOrEqualTo(previousIn));
                previousOut = fadeOut;
                previousIn = fadeIn;
            }
        }

        [Test]
        public void AFadeInSilencesTheTrackAtOnceAndRaisesItToFullLevel()
        {
            var fader = new TrackFader();
            var track = new AudioTrack(0);

            fader.FadeIn(track, 1000);
            Assert.That(track.Fade, Is.Zero);
            Assert.That(fader.IsFadingIn(track), Is.True);

            fader.Update(1020);
            Assert.That(track.Fade, Is.Zero, "the delay");
            fader.Update(1140);
            Assert.That(track.Fade, Is.EqualTo(0.5f).Within(1e-6));
            fader.Update(1250);
            Assert.That(track.Fade, Is.EqualTo(1f));
            Assert.That(fader.IsFadingIn(track), Is.False, "a finished fade is let go");
        }

        [Test]
        public void AFadeOutLowersTheTrackThenDisposesIt()
        {
            using var audio = new AudioManager();
            var fader = new TrackFader();
            var track = audio.Adopt(new AudioTrack(0));
            audio.MasterVolume.Value = 80;

            fader.FadeOut(track, 500);
            fader.Update(575);
            Assert.That(track.Fade, Is.EqualTo(0.5f).Within(1e-6));
            Assert.That(fader.FadingOutCount, Is.EqualTo(1));

            fader.Update(650);
            Assert.That(fader.FadingOutCount, Is.Zero);
            float gain = track.MixGain;
            audio.MasterVolume.Value = 20;
            Assert.That(track.MixGain, Is.EqualTo(gain), "a disposed track no longer follows the sliders");
        }

        [Test]
        public void AFadeOutKeepsTheSlidersLevelSeparateFromTheFade()
        {
            using var audio = new AudioManager();
            var fader = new TrackFader();
            var track = audio.Adopt(new AudioTrack(0));

            fader.FadeOut(track, 0);
            fader.Update(75);
            audio.MusicVolume.Value = 50;

            Assert.That(track.Fade, Is.EqualTo(0.5f).Within(1e-6));
            Assert.That(track.MixGain, Is.EqualTo(AudioManager.Gain(100, 50)));
        }

        [Test]
        public void ATrackLeavingMidFadeInFallsFromTheLevelItReached()
        {
            var fader = new TrackFader();
            var track = new AudioTrack(0);
            fader.FadeIn(track, 0);
            fader.Update(140);
            float reached = track.Fade;

            fader.FadeOut(track, 140);
            Assert.That(fader.IsFadingIn(track), Is.False);
            fader.Update(140 + 75);

            Assert.That(reached, Is.EqualTo(0.5f).Within(1e-6));
            Assert.That(track.Fade, Is.EqualTo(0.25f).Within(1e-6));
        }

        [Test]
        public void ForgettingATrackStopsTheFaderTouchingIt()
        {
            var fader = new TrackFader();
            var fadingIn = new AudioTrack(0);
            var fadingOut = new AudioTrack(0);
            fader.FadeIn(fadingIn, 0);
            fader.FadeOut(fadingOut, 0);
            fadingIn.Fade = 0.7f;
            fadingOut.Fade = 0.7f;

            fader.Forget(fadingIn);
            fader.Forget(fadingOut);
            fader.Update(75);

            Assert.That(fadingIn.Fade, Is.EqualTo(0.7f));
            Assert.That(fadingOut.Fade, Is.EqualTo(0.7f));
            Assert.That(fader.FadingOutCount, Is.Zero);
        }

        [Test]
        public void DisposeAllDisposesTheTracksStillFadingOut()
        {
            using var audio = new AudioManager();
            var fader = new TrackFader();
            var track = audio.Adopt(new AudioTrack(0));
            fader.FadeOut(track, 0);

            fader.DisposeAll();
            float gain = track.MixGain;
            audio.MasterVolume.Value = 10;

            Assert.That(fader.FadingOutCount, Is.Zero);
            Assert.That(track.MixGain, Is.EqualTo(gain));
        }

        [Test]
        public void AFadeThatEndsBetweenTwoUpdatesStillEndsAtItsFinalLevel()
        {
            var fader = new TrackFader();
            var track = new AudioTrack(0);
            fader.FadeIn(track, 0);

            fader.Update(10_000);

            Assert.That(track.Fade, Is.EqualTo(1f));
        }
    }
}
