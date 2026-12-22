using NUnit.Framework;
using OpenRT.Framework.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;

namespace OpenRT.Tests
{
    /// <summary>The look of the free typing box: smaller and fainter than a section's, with the skin's colors when it sets them.</summary>
    [TestFixture]
    public class FreeTypingStyleTests
    {
        private static readonly UiColours Theme = new();

        [Test]
        public void TheFreeBoxIsSmallerAndFainterThanASectionsAndTypesInTheThemesTextColour()
        {
            var free = TypingStyle.Free(Theme, 9f);
            var section = TypingStyle.Section(Theme, 9f);

            Assert.That(free.TextSize, Is.EqualTo(36f));
            Assert.That(free.Padding, Is.EqualTo(18f));
            Assert.That(free.MaxTextWidth, Is.EqualTo(900f));
            Assert.That(free.BorderWidth, Is.EqualTo(1.5f));
            Assert.That(free.CornerRadius, Is.EqualTo(9f));
            Assert.That(free.Background, Is.EqualTo(Theme.Raised.MultiplyAlpha(0.8f)));
            Assert.That(free.Border, Is.EqualTo(Theme.Muted.MultiplyAlpha(0.3f)));
            Assert.That(free.Correct, Is.EqualTo(Theme.Text));
            Assert.That(free.Current, Is.EqualTo(Theme.Text));
            Assert.That(free.Pending, Is.EqualTo(Theme.Muted));
            Assert.That(free.TextSize, Is.LessThan(section.TextSize));
            Assert.That(free.Background.A, Is.LessThan(section.Background.A));
        }

        [Test]
        public void ASkinThatSetsNothingLeavesTheFreeBoxToTheTheme()
        {
            Assert.That(TypingStyle.Free(Theme, 9f, new SkinColors()), Is.EqualTo(TypingStyle.Free(Theme, 9f)));
        }

        [Test]
        public void ASkinsBackgroundAndBorderLeaveTheFreeBoxFainterThanASectionsWithTheSameSkin()
        {
            var skin = new SkinColors { TypingBackgroundColor = "#171726F2", TypingBorderColor = "#3B82F680" };

            var free = TypingStyle.Free(Theme, 9f, skin);
            var section = TypingStyle.Section(Theme, 9f, skin);

            Assert.That(free.Background.A, Is.LessThan(section.Background.A));
            Assert.That(free.Border.A, Is.LessThan(section.Border.A));
            Assert.That(free.Background.A / section.Background.A, Is.EqualTo(0.8f / 0.94f).Within(0.001f));
        }

        [Test]
        public void TheSkinsColoursApplyToTheFreeBoxButItsSizesStayItsOwn()
        {
            var skin = new SkinColors
            {
                TypingBackgroundColor = "#102030",
                TypingBorderColor = "#405060",
                CorrectCharColor = "#708090",
                TypingGlowColor = "#A0B0C0",
                TypingTextSize = 80f,
                TypingPadding = 60f
            };

            var style = TypingStyle.Free(Theme, 9f, skin);

            Assert.That(style.Background, Is.EqualTo(Colour4.FromHex("#102030").MultiplyAlpha(0.8f / 0.94f)), "the section's fill, as much fainter as the theme's free box is");
            Assert.That(style.Border, Is.EqualTo(Colour4.FromHex("#405060").MultiplyAlpha(0.3f / 0.45f)));
            Assert.That(style.Correct, Is.EqualTo(Colour4.FromHex("#708090")));
            Assert.That(style.Glow, Is.EqualTo(Colour4.FromHex("#A0B0C0")));
            Assert.That(style.TextSize, Is.EqualTo(36f));
            Assert.That(style.Padding, Is.EqualTo(18f));
            Assert.That(style.MaxTextWidth, Is.EqualTo(900f));
        }
    }
}
