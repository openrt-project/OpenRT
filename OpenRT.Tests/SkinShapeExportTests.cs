using System;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    [TestFixture]
    public class SkinShapeExportTests
    {
        private static JObject Document(string? shape) => new()
        {
            ["name"] = "Sample",
            ["colors"] = new JObject(),
            ["visual"] = shape == null ? new JObject() : new JObject { ["shapeType"] = shape }
        };

        private static string? ExportedShape(string? shape) =>
            SkinFile.ExportDocument(Document(shape), new SkinData(), Array.Empty<string>())["visual"]?.Value<string>("shapeType");

        [TestCase("triangle_flipped")]
        [TestCase("Triangle_Flipped")]
        public void AnExportedArchiveNamesTheTriangleForTheUpsideDownOne(string shape)
        {
            Assert.That(ExportedShape(shape), Is.EqualTo("triangle"));
        }

        [TestCase("triangle")]
        [TestCase("heart")]
        [TestCase("rounded_square")]
        [TestCase("square")]
        public void OtherShapesAreExportedAsTheyAre(string shape)
        {
            Assert.That(ExportedShape(shape), Is.EqualTo(shape));
        }

        [Test]
        public void ADocumentWithoutAShapeStaysWithoutOne()
        {
            Assert.That(ExportedShape(null), Is.Null);
        }

        [Test]
        public void TheExportDoesNotChangeTheDocumentItWasGiven()
        {
            var document = Document("triangle_flipped");
            SkinFile.ExportDocument(document, new SkinData(), Array.Empty<string>());
            Assert.That(document["visual"]!.Value<string>("shapeType"), Is.EqualTo("triangle_flipped"));
        }

        [Test]
        public void TheUpsideDownTriangleHasItsOwnShaderShape()
        {
            Assert.That(new SkinVisual { ShapeType = "triangle_flipped" }.GetShapeTypeIndex(), Is.EqualTo(10f));
            Assert.That(new SkinVisual { ShapeType = "triangle" }.GetShapeTypeIndex(), Is.EqualTo(7f));
        }
    }
}
