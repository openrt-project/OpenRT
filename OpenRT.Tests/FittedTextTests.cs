using NUnit.Framework;
using OpenRT.Graphics.Fonts;

namespace OpenRT.Tests
{
    [TestFixture]
    public class FittedTextTests
    {
        private static readonly FontAtlas Atlas = new(null!);

        [OneTimeTearDown]
        public void StopWorkers() => Atlas.Dispose();

        private const string SubLine = "Some Fairly Long Artist Name  ·  mapped by Another Long Mapper Name, Together";

        [Test]
        public void ACutLineIsNeverWiderThanTheRoomItWasCutForAtTheWeightItIsDrawnAt()
        {
            const float room = 420f;
            var spec = new TextLineSpec(SubLine, 17f, FontFace.Text, FontWeight.Medium, false);

            var prepared = Atlas.Prepare(new TextJob(spec, room));

            Assert.That(prepared.Metrics.Width, Is.LessThanOrEqualTo(room));
            Assert.That(prepared.LineKey, Is.EqualTo((spec with { Text = Atlas.Fit(SubLine, room, 17f, FontFace.Text, FontWeight.Medium) }).Key));
        }

        [Test]
        public void CuttingAtAnotherWeightThanTheOneDrawnCanOverflowTheRoom()
        {
            // The song row's second line is drawn at Medium; a cut made at Regular is the case this guards against.
            var overflowing = Enumerable.Range(300, 400)
                .Select(room => (float)room)
                .Where(room =>
                {
                    string regularCut = Atlas.Fit(SubLine, room, 17f, FontFace.Text, FontWeight.Regular);
                    return Atlas.Measure(regularCut, 17f, FontFace.Text, FontWeight.Medium) > room;
                })
                .ToList();

            Assert.That(overflowing, Is.Not.Empty, "a Regular cut drawn at Medium overflows for some rooms");
            foreach (float room in overflowing.Take(10))
            {
                var prepared = Atlas.Prepare(new TextJob(new TextLineSpec(SubLine, 17f, FontFace.Text, FontWeight.Medium, false), room));
                Assert.That(prepared.Metrics.Width, Is.LessThanOrEqualTo(room));
            }
        }
    }
}
