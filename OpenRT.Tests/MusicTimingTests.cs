using OpenRT.Audio;

namespace OpenRT.Tests
{
    [TestFixture]
    public class MusicTimingTests
    {
        [Test]
        public void ASongStartsAtItsPreviewTimeWhenThatLiesInsideIt()
        {
            Assert.That(MusicTiming.PreviewPoint(63_500, 180_000), Is.EqualTo(63_500));
        }

        [TestCase(0.0)]
        [TestCase(-1.0)]
        [TestCase(double.NaN)]
        public void ASongWithoutAPreviewTimeStartsFortyPercentIn(double previewMs)
        {
            Assert.That(MusicTiming.PreviewPoint(previewMs, 200_000), Is.EqualTo(80_000).Within(1e-9));
        }

        [TestCase(180_000.0)]
        [TestCase(240_000.0)]
        public void APreviewTimeAtOrPastTheEndIsIgnored(double previewMs)
        {
            Assert.That(MusicTiming.PreviewPoint(previewMs, 180_000), Is.EqualTo(72_000).Within(1e-9));
        }

        [TestCase(0.0)]
        [TestCase(-1000.0)]
        [TestCase(double.NaN)]
        public void AnUnknownLengthStartsAtTheBeginning(double lengthMs)
        {
            Assert.That(MusicTiming.PreviewPoint(30_000, lengthMs), Is.Zero);
        }

        [Test]
        public void ATrackThatRanOutLoops()
        {
            Assert.That(MusicTiming.ShouldLoop(pausedByPlayer: false, isPlaying: false, lengthMs: 180_000, positionMs: 180_000), Is.True);
            Assert.That(MusicTiming.ShouldLoop(false, false, 180_000, 179_800), Is.True, "stopped within the end tolerance");
        }

        [Test]
        public void ATrackThatIsPlayingOrPausedByThePlayerDoesNotLoop()
        {
            Assert.That(MusicTiming.ShouldLoop(false, true, 180_000, 180_000), Is.False);
            Assert.That(MusicTiming.ShouldLoop(true, false, 180_000, 180_000), Is.False);
        }

        [Test]
        public void ATrackThatStoppedMidwayDoesNotLoop()
        {
            Assert.That(MusicTiming.ShouldLoop(false, false, 180_000, 90_000), Is.False);
        }

        [Test]
        public void ATrackWithoutALengthDoesNotLoop()
        {
            Assert.That(MusicTiming.ShouldLoop(false, false, 0, 0), Is.False);
            Assert.That(MusicTiming.ShouldLoop(false, false, -1, 0), Is.False);
        }

        [Test]
        public void PreviousRestartsTheSongOnlyAfterMoreThanFiveSeconds()
        {
            Assert.That(MusicTiming.PreviousRestartsSong(0), Is.False);
            Assert.That(MusicTiming.PreviousRestartsSong(5000), Is.False);
            Assert.That(MusicTiming.PreviousRestartsSong(5001), Is.True);
            Assert.That(MusicTiming.PreviousRestartsSong(120_000), Is.True);
        }

        [Test]
        public void PreviousIsIgnoredWhileANewSongLoads()
        {
            Assert.That(MusicTiming.PreviousButton(selectionLoading: true, hasTrack: true, playedMs: 60_000), Is.EqualTo(PreviousAction.Ignore));
            Assert.That(MusicTiming.PreviousButton(true, true, 0), Is.EqualTo(PreviousAction.Ignore));
            Assert.That(MusicTiming.PreviousButton(true, false, 0), Is.EqualTo(PreviousAction.Ignore));
        }

        [Test]
        public void PreviousRestartsAfterFiveSecondsAndOtherwiseGoesBack()
        {
            Assert.That(MusicTiming.PreviousButton(false, true, 5001), Is.EqualTo(PreviousAction.Restart));
            Assert.That(MusicTiming.PreviousButton(false, true, 5000), Is.EqualTo(PreviousAction.GoBack));
            Assert.That(MusicTiming.PreviousButton(false, true, 0), Is.EqualTo(PreviousAction.GoBack));
        }

        [Test]
        public void PreviousGoesBackWhenThereIsNoTrackToRestart()
        {
            Assert.That(MusicTiming.PreviousButton(false, false, 120_000), Is.EqualTo(PreviousAction.GoBack));
        }

        [TestCase(0.0)]
        [TestCase(9_999.0)]
        [TestCase(13_000.0)]
        [TestCase(599_000.0)]
        [TestCase(600_000.0)]
        [TestCase(725_000.0)]
        [TestCase(3_599_000.0)]
        [TestCase(3_600_000.0)]
        [TestCase(36_000_000.0)]
        [TestCase(-5000.0)]
        [TestCase(double.NaN)]
        public void TheLabelLengthIsTheLengthOfTheFormattedTime(double ms)
        {
            Assert.That(MusicTiming.TimeLabelLength(ms), Is.EqualTo(MusicTiming.FormatTime(ms).Length));
        }

        [TestCase(0.0, "0:00")]
        [TestCase(13_000.0, "0:13")]
        [TestCase(13_999.0, "0:13")]
        [TestCase(59_999.0, "0:59")]
        [TestCase(60_000.0, "1:00")]
        [TestCase(225_000.0, "3:45")]
        [TestCase(725_000.0, "12:05")]
        [TestCase(3_599_000.0, "59:59")]
        [TestCase(3_600_000.0, "1:00:00")]
        [TestCase(3_723_000.0, "1:02:03")]
        [TestCase(-5000.0, "0:00")]
        [TestCase(double.NaN, "0:00")]
        [TestCase(double.PositiveInfinity, "0:00")]
        [TestCase(double.NegativeInfinity, "0:00")]
        public void TimesReadAsMinutesAndSeconds(double ms, string expected)
        {
            Assert.That(MusicTiming.FormatTime(ms), Is.EqualTo(expected));
        }

        [Test]
        public void HugeFiniteDurationsFormatWithoutOverflowingNegative()
        {
            double maxChartMs = OpenRT.Beatmaps.ChartTime.MaxMagnitude.TotalMilliseconds;
            foreach (double ms in new[] { maxChartMs, double.MaxValue })
            {
                string formatted = MusicTiming.FormatTime(ms);
                Assert.That(formatted, Does.Not.Contain("-"));
                Assert.That(MusicTiming.TimeLabelLength(ms), Is.EqualTo(formatted.Length));
            }
        }
    }
}
