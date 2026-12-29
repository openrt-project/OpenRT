using System;
using System.Collections.Generic;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRT.Formats;
using OpenRT.Storyboards;

namespace OpenRT.Tests.Storyboards
{
    /// <summary>
    /// Charts with one identity can start at another time or have another tempo: the times written in a storyboard follow the
    /// notes, and a kept timeline is used only for a chart that gives the same one.
    /// </summary>
    [TestFixture]
    public class StoryboardOnAMovedChartTests
    {
        private const string Chart = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        private const string OtherChart = "f123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        private const long Second = TimeSpan.TicksPerSecond;
        private const long Moved = 48 * TimeSpan.TicksPerMillisecond;

        private static StoryboardChartData ChartAt(long firstTicks, double bpm = 120.0, long? beatsFrom = null) => new(
            Chart,
            new[] { new OrtmNote(firstTicks, 12), new OrtmNote(firstTicks + Second, 13) },
            new[] { new StoryboardTimingPoint(beatsFrom ?? firstTicks, bpm) },
            Array.Empty<OrtmTypingSection>());

        /// <summary>One object, one track and one reaction with times of their own, made for charts that start at 0 s and 5 s.</summary>
        private static OrtbStoryboard WithFixedTimes(bool saysFirstTimes = true) => new()
        {
            Charts = new List<byte[]> { Convert.FromHexString(OtherChart), Convert.FromHexString(Chart) },
            FirstTimes = saysFirstTimes ? new List<long> { 0, 5 * Second } : null,
            Objects = new List<OrtbObject>
            {
                new() { Kind = OrtbObjectKind.Shape, RawKind = 2, Width = 10, Height = 10, StartTicks = 5 * Second, EndTicks = 6 * Second }
            },
            Tracks = new List<OrtbTrack>
            {
                new()
                {
                    Target = new OrtbTargetRef(OrtbTargetKind.Playfield),
                    Channel = OrtbChannel.X,
                    Keyframes = new List<OrtbKeyframe> { new(5 * Second, Second, 1000), new(6 * Second, 0, 0) }
                }
            },
            Reactions = new List<OrtbReaction>
            {
                new()
                {
                    Trigger = OrtbTrigger.Note,
                    FromTicks = 5 * Second,
                    Effects = new List<OrtbEffect>
                    {
                        new() { Target = new OrtbTargetRef(OrtbTargetKind.Playfield), Channel = OrtbChannel.Y, Amount = 1, ReleaseTicks = 1 }
                    }
                }
            }
        };

        private static PackageArchive Package(OrtbStoryboard storyboard, string? script = null)
        {
            var package = PackageArchive.Create();
            if (script != null)
            {
                storyboard.Scripts = new List<string> { "scripts/main.js" };
                package.SetEntry("scripts/main.js", Encoding.UTF8.GetBytes(script), CompressionLevel.NoCompression);
            }
            package.SetEntry(OrtbPackage.EntryName, OrtbPackage.EncodeStoryboardCbor(storyboard), CompressionLevel.Optimal);
            return package;
        }

        private static OrtbStoryboard Load(PackageArchive package, StoryboardChartData chart)
        {
            var loaded = StoryboardSandbox.LoadFromOrtb(package, chart);
            Assert.That(loaded.Error, Is.Null);
            Assert.That(loaded.Storyboard, Is.Not.Null);
            return loaded.Storyboard!;
        }

        [TestCase(Moved)]
        [TestCase(-Moved)]
        [TestCase(-7 * Second)]
        [TestCase(0)]
        public void WrittenTimesMoveWithTheNotes(long by)
        {
            using var package = Package(WithFixedTimes());

            var storyboard = Load(package, ChartAt(5 * Second + by));

            Assert.Multiple(() =>
            {
                Assert.That(storyboard.Objects[0].StartTicks, Is.EqualTo(5 * Second + by));
                Assert.That(storyboard.Objects[0].EndTicks, Is.EqualTo(6 * Second + by));
                Assert.That(storyboard.Tracks[0].Keyframes.Select(k => k.StartTicks), Is.EqualTo(new[] { 5 * Second + by, 6 * Second + by }));
                Assert.That(storyboard.Tracks[0].Keyframes[0].DurationTicks, Is.EqualTo(Second));
                Assert.That(storyboard.Reactions[0].FromTicks, Is.EqualTo(5 * Second + by));
                Assert.That(storyboard.Reactions[0].UntilTicks, Is.Null);
            });
        }

        [Test]
        public void TimesStayWhereTheyAreWithoutAFirstTime()
        {
            using var package = Package(WithFixedTimes(saysFirstTimes: false));

            Assert.That(Load(package, ChartAt(5 * Second + Moved)).Objects[0].StartTicks, Is.EqualTo(5 * Second));
        }

        [Test]
        public void ScriptsReadTheMovedChartAndTheirTimesMoveOnlyOnce()
        {
            var storyboard = WithFixedTimes();
            using var package = Package(storyboard, """
                sb.camera.set("x", 1, sb.chart.notes[0].start);
                sb.camera.set("y", 1, sb.beat(0));
                """);

            var loaded = Load(package, ChartAt(5 * Second + Moved));

            var byChannel = loaded.Tracks.ToDictionary(t => (t.Target.Kind, t.Channel), t => t.Keyframes[0].StartTicks);
            Assert.Multiple(() =>
            {
                Assert.That(byChannel[(OrtbTargetKind.Camera, OrtbChannel.X)], Is.EqualTo(5 * Second + Moved));
                Assert.That(byChannel[(OrtbTargetKind.Camera, OrtbChannel.Y)], Is.EqualTo(5 * Second + Moved));
                Assert.That(byChannel[(OrtbTargetKind.Playfield, OrtbChannel.X)], Is.EqualTo(5 * Second + Moved));
            });
        }

        [Test]
        public void AKeptTimelineIsUsedOnlyForTheTempoAndTheTimesItWasMadeFor()
        {
            using var package = Package(WithFixedTimes(), "sb.camera.set('x', 1, sb.beat(4));");
            string kept = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "openrt-storyboards-" + Guid.NewGuid().ToString("N"));
            try
            {
                Load("the first time", ChartAt(5 * Second), fromCache: false, 7 * Second);
                Load("the same chart", ChartAt(5 * Second), fromCache: true, 7 * Second);
                Load("another tempo", ChartAt(5 * Second, bpm: 60), fromCache: false, 9 * Second);
                Load("another beat", ChartAt(5 * Second, beatsFrom: 4 * Second), fromCache: false, 6 * Second);
                Load("other times", ChartAt(5 * Second + Moved), fromCache: false, 7 * Second + Moved);
                Load("other times, kept", ChartAt(5 * Second + Moved), fromCache: true, 7 * Second + Moved);
            }
            finally
            {
                if (System.IO.Directory.Exists(kept)) System.IO.Directory.Delete(kept, recursive: true);
            }

            void Load(string what, StoryboardChartData chart, bool fromCache, long fourthBeat)
            {
                var loaded = StoryboardSandbox.LoadFromOrtb(package, chart, externalCacheDirectory: kept, writeExternalCache: true);
                Assert.Multiple(() =>
                {
                    Assert.That(loaded.FromCache, Is.EqualTo(fromCache), what);
                    Assert.That(loaded.Storyboard!.Tracks.Single(t => t.Target.Kind == OrtbTargetKind.Camera).Keyframes[0].StartTicks,
                        Is.EqualTo(fourthBeat), what);
                    Assert.That(loaded.Storyboard.Objects[0].StartTicks, Is.EqualTo(chart.FirstTicks), what);
                });
            }
        }

        [Test]
        public void FirstTimesAreReadBackAndBelongToOneChartEach()
        {
            byte[] written = OrtbPackage.EncodeStoryboardCbor(WithFixedTimes());

            var read = OrtbPackage.ReadCbor(written).Storyboard!;

            Assert.That(read.FirstTimes, Is.EqualTo(new long[] { 0, 5 * Second }));
            Assert.That(OrtbPackage.EncodeStoryboardCbor(read), Is.EqualTo(written));

            byte[] oneTooMany = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(3);
                w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteUInt64(3); w.WriteStartArray(1); w.WriteByteString(Convert.FromHexString(Chart)); w.WriteEndArray();
                w.WriteUInt64(12); w.WriteStartArray(2); w.WriteUInt64(0); w.WriteUInt64(0); w.WriteEndArray();
                w.WriteEndMap();
            });
            Assert.That(OrtbPackage.ReadCbor(oneTooMany).Error?.Code, Is.EqualTo("format.invalid"));
        }

        [Test]
        public void ATimeAtTheEdgeOfTheRangeStaysInIt()
        {
            var storyboard = WithFixedTimes();
            storyboard.Objects[0].EndTicks = OrtbLimits.MaxTimeMagnitudeTicks;
            using var package = Package(storyboard);

            Assert.That(Load(package, ChartAt(5 * Second + Moved)).Objects[0].EndTicks, Is.EqualTo(OrtbLimits.MaxTimeMagnitudeTicks));
        }
    }
}
