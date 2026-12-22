using System;
using System.IO;
using System.Threading;
using ManagedBass;
using ManagedBass.Fx;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    [TestFixture]
    public class AudioRateTests
    {
        private const int WarmUpMs = 100;
        private const int MeasuredMs = 250;
        // On the "No sound" device a measured rate is within 0.2% of the set one; the margin absorbs a scheduling hiccup of a
        // few tens of milliseconds inside the measured window.
        private const double RateTolerance = 0.10;
        // Windows measured before a rate is called wrong; all of them fit in the tone at the fastest rate.
        private const int Windows = 20;

        private AudioManager audioManager = null!;

        [SetUp]
        public void Setup()
        {
            audioManager = new AudioManager();
        }

        [TearDown]
        public void Teardown()
        {
            audioManager.Dispose();
        }

        [Test]
        public void TestRateAdjustmentsOnTrack()
        {
            if (!audioManager.IsInitialized)
            {
                Assert.Ignore("BASS audio device not available in this test environment");
                return;
            }

            string? testAudio = null;
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            for (int i = 0; i < 5 && dir != null; i++)
            {
                string candidate = Path.Combine(dir.FullName, "Beatmaps");
                if (Directory.Exists(candidate))
                {
                    var mp3s = Directory.GetFiles(candidate, "*.mp3", SearchOption.AllDirectories);
                    if (mp3s.Length > 0) { testAudio = mp3s[0]; break; }
                }
                dir = dir.Parent;
            }

            if (testAudio == null)
            {
                Assert.Ignore("No test mp3 found in Beatmaps");
                return;
            }

            var track = audioManager.LoadTrack(testAudio);
            Assert.That(track, Is.Not.Null);

            // Test DT (1.5x, preserve pitch = true)
            track!.SetRate(1.5, true);
            Assert.That(track.Rate, Is.EqualTo(1.5));

            // Test NC (1.5x, preserve pitch = false)
            track.SetRate(1.5, false);
            Assert.That(track.Rate, Is.EqualTo(1.5));

            // Test HT (0.75x, preserve pitch = true)
            track.SetRate(0.75, true);
            Assert.That(track.Rate, Is.EqualTo(0.75));

            // Test DC (0.75x, preserve pitch = false)
            track.SetRate(0.75, false);
            Assert.That(track.Rate, Is.EqualTo(0.75));

            track.Dispose();
        }

        [TestCase(1.0, true)]
        [TestCase(1.5, true)]
        [TestCase(1.5, false)]
        [TestCase(0.75, true)]
        [TestCase(0.75, false)]
        public void TestChartTimeAdvancesWithTheRate(double rate, bool preservePitch)
        {
            if (!audioManager.IsInitialized)
            {
                Assert.Ignore("BASS audio device not available in this test environment");
                return;
            }

            string tone = Path.Combine(Path.GetTempPath(), $"openrt-rate-{Guid.NewGuid():N}.wav");
            WriteTone(tone, seconds: 20);
            try
            {
                var track = audioManager.LoadTrack(tone);
                Assert.That(track, Is.Not.Null);
                track!.SetRate(rate, preservePitch);

                // Seeking and reading back use the same unit whatever the rate: song milliseconds.
                const double start = 5000;
                track.CurrentTime = start;
                Assert.That(track.CurrentTime, Is.EqualTo(start).Within(50));

                track.Play();
                // The tempo stream starts slowly: its first buffers are filled before the position moves at the full rate. The
                // rate is read from the difference between two positions after that start-up, not from the position since zero.
                Thread.Sleep(WarmUpMs);

                // Song time moves by real time times the rate; counting the rate twice would give rate squared. The tolerance
                // is far narrower than the gap between the rates tried (0.75, 1.0, 1.5). A busy machine can hold up the test or
                // the playback inside a window, so one window that measures the rate decides; a wrong rate is wrong in all.
                var measured = new List<double>();
                do
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    double firstPosition = track.CurrentTime;
                    Thread.Sleep(MeasuredMs);
                    double secondPosition = track.CurrentTime;
                    measured.Add((secondPosition - firstPosition) / watch.Elapsed.TotalMilliseconds);
                }
                while (measured.Count < Windows && Math.Abs(measured[^1] - rate) > rate * RateTolerance);
                track.Stop();

                Assert.That(measured[^1], Is.EqualTo(rate).Within(rate * RateTolerance),
                    $"rates measured: {string.Join(", ", measured.Select(value => value.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)))}");
                track.Dispose();
            }
            finally
            {
                File.Delete(tone);
            }
        }

        private static void WriteTone(string path, int seconds)
        {
            const int sampleRate = 44100;
            int samples = sampleRate * seconds;
            using var writer = new BinaryWriter(File.Create(path));
            writer.Write("RIFF"u8.ToArray());
            writer.Write(36 + samples * 2);
            writer.Write("WAVEfmt "u8.ToArray());
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(sampleRate);
            writer.Write(sampleRate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8.ToArray());
            writer.Write(samples * 2);
            for (int i = 0; i < samples; i++)
                writer.Write((short)(8000 * Math.Sin(2 * Math.PI * 440 * i / sampleRate)));
        }
    }
}
