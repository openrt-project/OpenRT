using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class TextFitTests
    {
        private static readonly TextLayout Layout = new();

        private static readonly string[] Lines =
        {
            "Freedom Dive",
            "The Quick Brown Fox Jumps Over The Lazy Dog (Extended Mix)",
            "Artist Name  ·  a mapper with spaces   in   odd   places",
            "夜に駆ける  ·  YOASOBI  ·  mapped by someone",
            "a",
            "",
            "   leading and trailing spaces   ",
            "WWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWiiiiiiiiiiiiiiiiiiii",
            "Song 🎵 with family 👨‍👩‍👧 and flags 🇯🇵🇰🇷 and 𝗆𝖺𝗍𝗁 letters",
            "Café crème brûlée (accents written as combining marks: Café crème)",
        };

        private static readonly float[] Widths = { 0f, 8f, 20f, 47.5f, 90f, 150f, 260f, 400f, 1000f };

        // Where each character starts as a reader counts them, found another way than the code under test does.
        private static HashSet<int> Starts(string text)
        {
            var starts = new HashSet<int>();
            var characters = StringInfo.GetTextElementEnumerator(text);
            while (characters.MoveNext()) starts.Add(characters.ElementIndex);
            return starts;
        }

        // The cut a scan from the longest whole-character length finds: what the search must reproduce.
        private static string LongestStart(string text, float maxWidth, Func<string, float> measure)
        {
            if (measure(text) <= maxWidth) return text;
            var starts = Starts(text);
            for (int length = text.Length - 1; length > 0; length--)
            {
                if (!starts.Contains(length)) continue;
                string cut = text[..length].TrimEnd() + TextFit.Ellipsis;
                if (measure(cut) <= maxWidth) return cut;
            }
            return TextFit.Ellipsis;
        }

        private static string LongestEnd(string text, float maxWidth, Func<string, float> measure)
        {
            if (measure(text) <= maxWidth) return text;
            var starts = Starts(text);
            for (int start = 1; start < text.Length; start++)
            {
                if (!starts.Contains(start)) continue;
                string cut = TextFit.Ellipsis + text[start..].TrimStart();
                if (measure(cut) <= maxWidth) return cut;
            }
            return TextFit.Ellipsis;
        }

        // Each character's width in the synthetic measures below; half a surrogate pair measures as a wide box.
        private static float SyntheticWidth(string s)
        {
            float width = 0f;
            var characters = StringInfo.GetTextElementEnumerator(s);
            while (characters.MoveNext())
            {
                string c = (string)characters.Current;
                width += c switch
                {
                    "\U0001D5C2" => 3f,
                    "W" => 18f,
                    TextFit.Ellipsis => 5f,
                    _ => c.Length == 1 && char.IsSurrogate(c[0]) ? 10f : 12f
                };
            }
            return width;
        }

        [Test]
        public void ACutNeverSplitsACharacter()
        {
            // Narrow two-part characters then wide letters: a cut inside a pair would measure wider than a longer cut.
            string line = string.Concat(Enumerable.Repeat("\U0001D5C2", 40)) + new string('W', 20);

            string cut = TextFit.End(line, 50f, SyntheticWidth);

            Assert.That(cut, Is.EqualTo(string.Concat(Enumerable.Repeat("\U0001D5C2", 15)) + TextFit.Ellipsis));
            Assert.That(cut, Is.EqualTo(LongestStart(line, 50f, SyntheticWidth)));
        }

        [Test]
        public void AnEmojiSequenceIsKeptWholeOrLeftOut()
        {
            string family = "👨‍👩‍👧";
            string line = string.Concat(Enumerable.Repeat(family, 10));

            string end = TextFit.End(line, 60f, SyntheticWidth);
            string start = TextFit.Start(line, 60f, SyntheticWidth);

            Assert.That(end, Is.EqualTo(string.Concat(Enumerable.Repeat(family, 4)) + TextFit.Ellipsis));
            Assert.That(start, Is.EqualTo(TextFit.Ellipsis + string.Concat(Enumerable.Repeat(family, 4))));
        }

        [Test]
        public void CutsTheEndLikeAScanFromTheLongestCut([Values(15f, 20f, 32f)] float size)
        {
            Func<string, float> measure = s => Layout.Advance(s, size, FontFace.Text, FontWeight.SemiBold);
            foreach (string line in Lines)
            {
                foreach (float width in Widths)
                    Assert.That(TextFit.End(line, width, measure), Is.EqualTo(LongestStart(line, width, measure)), $"\"{line}\" in {width} px");
            }
        }

        [Test]
        public void CutsTheStartLikeAScanFromTheLongestCut([Values(15f, 17f)] float size)
        {
            Func<string, float> measure = s => Layout.Advance(s, size);
            foreach (string line in Lines)
            {
                foreach (float width in Widths)
                    Assert.That(TextFit.Start(line, width, measure), Is.EqualTo(LongestEnd(line, width, measure)), $"\"{line}\" in {width} px");
            }
        }

        [Test]
        public void ALongLineTakesAFewMeasurementsNotOnePerCharacter()
        {
            string line = new string('x', 500);
            int calls = 0;
            Func<string, float> measure = s =>
            {
                calls++;
                return s.Length * 10f;
            };

            string cut = TextFit.End(line, 1000f, measure);

            Assert.That(cut, Is.EqualTo(new string('x', 99) + TextFit.Ellipsis));
            Assert.That(calls, Is.LessThanOrEqualTo(11));
        }

        [Test]
        public void AnUnevenLineStillTakesFewMeasurements()
        {
            // Narrow letters then wide ones: the guess from the share of the width lands far from the cut.
            string line = new string('i', 400) + new string('W', 100);
            int calls = 0;
            Func<string, float> measure = s =>
            {
                calls++;
                float width = 0f;
                foreach (char c in s) width += c == 'W' ? 20f : c == 'i' ? 2f : 10f;
                return width;
            };

            string cut = TextFit.End(line, 1000f, measure);

            Assert.That(cut, Is.EqualTo(LongestStart(line, 1000f, measure)));
            Assert.That(cut, Is.EqualTo(new string('i', 400) + new string('W', 9) + TextFit.Ellipsis));
            calls = 0;
            TextFit.End(line, 1000f, measure);
            Assert.That(calls, Is.LessThanOrEqualTo(20));
        }

        [Test]
        public void NothingFitsLeavesTheEllipsis()
        {
            Func<string, float> measure = s => s.Length * 10f;

            Assert.That(TextFit.End("abc", 5f, measure), Is.EqualTo(TextFit.Ellipsis));
            Assert.That(TextFit.Start("abc", 5f, measure), Is.EqualTo(TextFit.Ellipsis));
            Assert.That(TextFit.End("abc", 30f, measure), Is.EqualTo("abc"));
        }
    }
}
