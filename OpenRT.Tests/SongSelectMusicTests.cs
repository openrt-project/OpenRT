using ManagedBass;
using OpenRT.Audio;

namespace OpenRT.Tests
{
    /// <summary>
    /// What song select does to its music. Most tracks here have no stream behind them, so those tests run without an audio
    /// device and check the levels, the pause and the disposal; the start position needs a stream, and its test is skipped
    /// without one. The decisions that need a playing stream are covered in the timing tests.
    /// </summary>
    [TestFixture]
    public class SongSelectMusicTests
    {
        private AudioManager audio = null!;
        private SongSelectMusic music = null!;

        [SetUp]
        public void SetUp()
        {
            audio = new AudioManager();
            music = new SongSelectMusic();
        }

        [TearDown]
        public void TearDown()
        {
            music.Dispose();
            audio.Dispose();
        }

        [Test]
        public void ASongBeginsSilentAndFadesInOnTheEnvelope()
        {
            var track = audio.Adopt(new AudioTrack(0));

            music.Begin(track, previewTimeMs: 0, nowMs: 1000);
            Assert.That(track.Fade, Is.Zero);

            music.Update(track, 0, loop: true, nowMs: 1140);
            Assert.That(track.Fade, Is.EqualTo(0.5f).Within(1e-6));

            music.Update(track, 0, loop: true, nowMs: 1250);
            Assert.That(track.Fade, Is.EqualTo(1f));
        }

        [Test]
        public void ASongBeginsAtThePositionAskedForAndOtherwiseAtThePreviewPoint()
        {
            string tone = Path.Combine(Path.GetTempPath(), $"openrt-music-{Guid.NewGuid():N}.wav");
            WriteSilence(tone, seconds: 10);
            try
            {
                var track = audio.LoadTrack(tone);
                if (track == null) Assert.Ignore("BASS audio device not available in this test environment");

                double Begin(double? startMs)
                {
                    music.Begin(track!, previewTimeMs: 4000, nowMs: 0, startMs);
                    track!.Pause();
                    return music.PositionMs;
                }

                Assert.That(Begin(null), Is.EqualTo(4000), "the preview point");
                var sinceBegin = System.Diagnostics.Stopwatch.StartNew();
                Assert.That(Begin(0), Is.Zero);
                // A track plays no faster than the clock, so this bound holds however long the machine stalls.
                Assert.That(track!.CurrentTime, Is.LessThanOrEqualTo(sinceBegin.Elapsed.TotalMilliseconds + 500),
                    "the track itself was moved");
                Assert.That(Begin(2500), Is.EqualTo(2500));
                Assert.That(track.CurrentTime, Is.GreaterThanOrEqualTo(2450));
                Assert.That(Begin(-5), Is.Zero);
                Assert.That(Begin(10_000), Is.Zero, "a position at the end starts the song over");
                Assert.That(Begin(double.NaN), Is.Zero);
                music.Release(track);
                track.Dispose();
            }
            finally
            {
                File.Delete(tone);
            }
        }

        [Test, NonParallelizable]
        public void ASongAskedForWhileTheOutputIsStoppedStartsWhenItIsBack([Values] bool resumed)
        {
            string tone = Path.Combine(Path.GetTempPath(), $"openrt-music-{Guid.NewGuid():N}.wav");
            WriteSilence(tone, seconds: 10);
            try
            {
                var track = audio.LoadTrack(tone);
                if (track == null) Assert.Ignore("BASS audio device not available in this test environment");
                if (resumed)
                {
                    music.Begin(track, previewTimeMs: 4000, nowMs: 0);
                    music.Pause(track);
                }
                Bass.CurrentDevice = audio.Device;
                Assert.That(Bass.Pause(), Is.True);
                try
                {
                    if (resumed) music.Resume(track);
                    else music.Begin(track, previewTimeMs: 4000, nowMs: 0);
                    music.Update(track, 4000, loop: true, nowMs: 100);
                    Assert.That(track.IsPlaying, Is.False, "BASS starts nothing on a stopped output");
                    Bass.Start();

                    music.Update(track, 4000, loop: true, nowMs: 200);

                    Assert.That(track.IsPlaying, Is.True);
                    Assert.That(track.CurrentTime, Is.GreaterThanOrEqualTo(3950), "from where it was asked to play");
                }
                finally
                {
                    Bass.Start();
                }
                music.Release(track);
                track.Dispose();
            }
            finally
            {
                File.Delete(tone);
            }
        }

        private static void WriteSilence(string path, int seconds)
        {
            const int sampleRate = 8000;
            int bytes = sampleRate * seconds * 2;
            using var writer = new BinaryWriter(File.Create(path));
            writer.Write("RIFF"u8.ToArray());
            writer.Write(36 + bytes);
            writer.Write("WAVEfmt "u8.ToArray());
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(sampleRate);
            writer.Write(sampleRate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8.ToArray());
            writer.Write(bytes);
            writer.Write(new byte[bytes]);
        }

        [Test]
        public void BeginningASongEndsThePauseAndCountsItsPlayedTimeAfresh()
        {
            var track = new AudioTrack(0);
            music.Pause(track);
            Assert.That(music.Paused, Is.True);

            music.Begin(track, 0, 0);

            Assert.That(music.Paused, Is.False);
            Assert.That(music.PlayedMs, Is.Zero);
        }

        [Test]
        public void ThePauseHoldsUntilResumed()
        {
            var track = new AudioTrack(0);

            music.Pause(track);
            music.Update(track, 0, loop: true, nowMs: 5000);
            Assert.That(music.Paused, Is.True);

            music.Resume(track);
            Assert.That(music.Paused, Is.False);
        }

        [Test]
        public void ReleasingATrackClearsThePauseAndTheReadings()
        {
            var track = new AudioTrack(0);
            music.Pause(track);

            music.Release(track);

            Assert.That(music.Paused, Is.False);
            Assert.That(music.PositionMs, Is.Zero);
            Assert.That(music.LengthMs, Is.Zero);
        }

        [Test]
        public void ASilentTrackHandedOverIsDisposedAtOnce()
        {
            var old = audio.Adopt(new AudioTrack(0));
            audio.MasterVolume.Value = 60;
            float gain = old.MixGain;

            music.HandOver(old, nowMs: 0);
            audio.MasterVolume.Value = 30;

            Assert.That(music.FadingOutCount, Is.Zero);
            Assert.That(old.MixGain, Is.EqualTo(gain), "a disposed track no longer follows the sliders");
        }

        [Test]
        public void HandingATrackOverEndsThePauseSoTheNextSongPlays()
        {
            var old = new AudioTrack(0);
            music.Pause(old);

            music.HandOver(old, nowMs: 0);

            Assert.That(music.Paused, Is.False);
        }

        [Test]
        public void ReleasedTracksAreNotTouchedByLaterFades()
        {
            var track = new AudioTrack(0);
            music.Begin(track, 0, 0);
            music.Release(track);
            track.Fade = 0.8f;

            music.Update(null, 0, loop: true, nowMs: 100);

            Assert.That(track.Fade, Is.EqualTo(0.8f));
        }

        [Test]
        public void UpdatingWithoutATrackIsHarmless()
        {
            Assert.DoesNotThrow(() => music.Update(null, 0, loop: true, nowMs: 10));
            Assert.That(music.PositionMs, Is.Zero);
        }
    }
}
