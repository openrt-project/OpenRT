using System.Numerics;
using NUnit.Framework;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    /// <summary>Where the remark chip of a colour picker's number field may lie.</summary>
    [TestFixture]
    public class ColourPickerLayoutTests
    {
        private static readonly Vector2 Origin = new(100f, 50f);

        private static float InnerLeft => Origin.X + ColourPickerLayout.Pad;

        private static float InnerRight => Origin.X + ColourPickerLayout.Width - ColourPickerLayout.Pad;

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void AChipStaysBetweenThePanelsPaddingsWhicheverFieldItBelongsTo(int field)
        {
            const float chipWidth = 110f;

            float right = ColourPickerLayout.NoteRight(Origin, field, chipWidth);

            Assert.That(right - chipWidth, Is.GreaterThanOrEqualTo(InnerLeft));
            Assert.That(right, Is.LessThanOrEqualTo(InnerRight));
        }

        [Test]
        public void AChipThatFitsUnderItsFieldEndsAtTheFieldsRightEdge()
        {
            float right = ColourPickerLayout.NoteRight(Origin, 1, 60f);

            Assert.That(right, Is.EqualTo(ColourPickerLayout.Channel(Origin, 1).Right));
        }

        [Test]
        public void AChipUnderTheRedFieldMovesRightByWhatItWouldHangOutOfThePanel()
        {
            var red = ColourPickerLayout.Channel(Origin, 0);

            float right = ColourPickerLayout.NoteRight(Origin, 0, red.Width + 20f);

            Assert.That(right, Is.EqualTo(red.Right + 20f).Within(0.001f));
        }

        [Test]
        public void AChipWiderThanTheInnerAreaKeepsItsLeftEdgeOnThePadding()
        {
            float right = ColourPickerLayout.NoteRight(Origin, 2, 400f);

            Assert.That(right - 400f, Is.EqualTo(InnerLeft));
        }
    }
}
