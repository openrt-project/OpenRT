using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using OpenRT.Graphics.Fonts;
using SixLabors.Fonts;

namespace OpenRT.Tests
{
    [TestFixture]
    public class FontFallbackTests
    {
        private static FontFamily Inter()
        {
            var collection = new FontCollection();
            return collection.Add(Path.Combine(AppContext.BaseDirectory, "Resources", "Fonts", "Inter-Regular.ttf"));
        }

        private static float Advance(string text, FontFamily primary, IReadOnlyList<FontFamily> fallbacks)
        {
            var options = new TextOptions(primary.CreateFont(13f)) { Dpi = 96, KerningMode = KerningMode.Standard, FallbackFontFamilies = fallbacks };
            return TextMeasurer.MeasureAdvance(text, options).Width;
        }

        [Test]
        public void AFamilyIsNeverItsOwnFallback()
        {
            var inter = Inter();

            var fallbacks = TextLayout.Excluding(new[] { inter }, inter);

            Assert.That(fallbacks, Is.Empty);
            Assert.That(Advance("1.1", inter, fallbacks), Is.LessThan(40f), "\"1.1\" is a few characters wide, not hundreds of pixels");
        }
    }
}
