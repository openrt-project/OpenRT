using System;
using System.Collections.Generic;
using System.Diagnostics;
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

        [Test]
        public void GiantStringsNeverReachTheMeasurerUnbounded()
        {
            string giant = "Start " + new string('A', 150_000) + " End";
            int maxMeasured = 0;
            Func<string, float> measure = s =>
            {
                maxMeasured = Math.Max(maxMeasured, s.Length);
                return Layout.Advance(s, 17f, FontFace.Text, FontWeight.SemiBold);
            };

            var watch = Stopwatch.StartNew();
            string endCut = TextFit.End(giant, 300f, measure);
            string startCut = TextFit.Start(giant, 300f, measure);
            watch.Stop();

            Assert.That(maxMeasured, Is.LessThanOrEqualTo(TextSanitiser.MaxDisplayLength));
            Assert.That(endCut, Does.StartWith("Start ").And.EndWith(TextFit.Ellipsis));
            Assert.That(startCut, Does.StartWith(TextFit.Ellipsis).And.EndWith(" End"));
            Assert.That(Layout.Advance(endCut, 17f, FontFace.Text, FontWeight.SemiBold), Is.LessThanOrEqualTo(300f));
            Assert.That(Layout.Advance(startCut, 17f, FontFace.Text, FontWeight.SemiBold), Is.LessThanOrEqualTo(300f));
            Assert.That(watch.ElapsedMilliseconds, Is.LessThan(2000));
        }

        [Test]
        public void PreTruncatedGiantStringsStillCarryAnEllipsisAtWideWidths()
        {
            string giant = new string('x', 150_000);
            Func<string, float> measure = s => s.Length;
            int bodyLength = TextSanitiser.MaxDisplayLength - TextFit.Ellipsis.Length;

            string endCut = TextFit.End(giant, 100_000f, measure);
            string startCut = TextFit.Start(giant, 100_000f, measure);

            Assert.That(endCut, Is.EqualTo(new string('x', bodyLength) + TextFit.Ellipsis));
            Assert.That(startCut, Is.EqualTo(TextFit.Ellipsis + new string('x', bodyLength)));
            Assert.That(endCut.Length, Is.LessThanOrEqualTo(TextSanitiser.MaxDisplayLength));
            Assert.That(startCut.Length, Is.LessThanOrEqualTo(TextSanitiser.MaxDisplayLength));
        }

        [Test]
        public void CapForFitStaysWithinMaxDisplayLengthAndIsIdempotent()
        {
            string longText = "A" + new string('x', 600) + "Z";

            string cappedEnd = TextSanitiser.CapForFit(longText, keepEnd: false);
            string cappedStart = TextSanitiser.CapForFit(longText, keepEnd: true);

            Assert.That(cappedEnd.Length, Is.LessThanOrEqualTo(TextSanitiser.MaxDisplayLength));
            Assert.That(cappedStart.Length, Is.LessThanOrEqualTo(TextSanitiser.MaxDisplayLength));
            Assert.That(cappedEnd, Does.StartWith("A").And.EndWith(TextFit.Ellipsis));
            Assert.That(cappedStart, Does.StartWith(TextFit.Ellipsis).And.EndWith("Z"));
            Assert.That(TextSanitiser.CapForFit(cappedEnd, keepEnd: false), Is.EqualTo(cappedEnd));
            Assert.That(TextSanitiser.CapForFit(cappedStart, keepEnd: true), Is.EqualTo(cappedStart));
            Assert.That(TextSanitiser.Sanitise(cappedEnd), Is.EqualTo(cappedEnd));
            Assert.That(TextSanitiser.Sanitise(cappedStart), Is.EqualTo(cappedStart));
        }

        [Test]
        public void StackedCombiningMarksAreCappedWithoutStalling()
        {
            string zalgo = "°" + new string('\u034C', 120_000);
            Func<string, float> measure = s => Layout.Advance(s, 17f);

            var watch = Stopwatch.StartNew();
            string endCut = TextFit.End(zalgo, 260f, measure);
            string startCut = TextFit.Start(zalgo, 260f, measure);
            watch.Stop();

            string expected = "°" + new string('\u034C', TextSanitiser.MaxCombiningMarksPerBase);
            Assert.That(endCut, Is.EqualTo(expected));
            Assert.That(startCut, Is.EqualTo(expected));
            Assert.That(watch.ElapsedMilliseconds, Is.LessThan(2000));
        }

        [Test]
        public void SanitiserPreservesLegitimateMultilingualAndEmojiTextVerbatim()
        {
            string[] samples =
            {
                "Tiếng Việt — nghệ thuật (decomposed: e\u0302\u0323)",
                "ภาษาไทย กึ่ง ที่นี่",
                "हिन्दी क्षत्रिय",
                "Song 🎵 family 👨‍👩‍👧‍👦 flags 🇯🇵🇰🇷 keycap 1️⃣ IVS 葛\U000E0100城",
                "Cafe\u0301 cre\u0300me bru\u0302le\u0301e"
            };

            foreach (string sample in samples)
            {
                Assert.That(TextSanitiser.CapFromStart(sample, TextSanitiser.MaxDisplayLength, out bool startTrunc), Is.SameAs(sample));
                Assert.That(startTrunc, Is.False);
                Assert.That(TextSanitiser.CapFromEnd(sample, TextSanitiser.MaxDisplayLength, out bool endTrunc), Is.SameAs(sample));
                Assert.That(endTrunc, Is.False);
            }
        }

        [Test]
        public void SanitiserNeverSplitsGraphemeClustersAtTheLengthBoundary()
        {
            // Cutting right inside an emoji ZWJ sequence, flag pair, or combining mark trims to the whole cluster boundary.
            string withFamily = "abc👨‍👩‍👧xyz";
            Assert.That(TextSanitiser.CapFromStart(withFamily, 6, out bool t1), Is.EqualTo("abc"));
            Assert.That(t1, Is.True);
            Assert.That(TextSanitiser.CapFromEnd(withFamily, 6, out bool t2), Is.EqualTo("xyz"));
            Assert.That(t2, Is.True);

            string withFlags = "a🇯🇵🇰🇷b";
            Assert.That(TextSanitiser.CapFromStart(withFlags, 3, out _), Is.EqualTo("a"));
            Assert.That(TextSanitiser.CapFromStart(withFlags, 5, out _), Is.EqualTo("a🇯🇵"));
            Assert.That(TextSanitiser.CapFromEnd(withFlags, 3, out _), Is.EqualTo("b"));
            Assert.That(TextSanitiser.CapFromEnd(withFlags, 5, out _), Is.EqualTo("🇰🇷b"));

            string withAccent = "abe\u0301z";
            Assert.That(TextSanitiser.CapFromStart(withAccent, 3, out _), Is.EqualTo("ab"));
            Assert.That(TextSanitiser.CapFromEnd(withAccent, 2, out _), Is.EqualTo("z"));
        }

        [Test]
        public void CapFromEndNeverSplitsSurrogatePairsOrLeavesOrphanedRegionalIndicatorMarks()
        {
            string singleEmoji = TextSanitiser.CapFromEnd("🎵", 1, out bool emojiTruncated);
            Assert.That(singleEmoji, Is.Empty);
            Assert.That(emojiTruncated, Is.True);

            string supplementaryMarksTight = TextSanitiser.CapFromEnd("a\U000E0100\U000E0101", 2, out bool tightTruncated);
            Assert.That(supplementaryMarksTight, Is.EqualTo("a"));
            Assert.That(tightTruncated, Is.True);

            string supplementaryMarksRoom = TextSanitiser.CapFromEnd("a\U000E0100\U000E0101", 3, out bool roomTruncated);
            Assert.That(supplementaryMarksRoom, Is.EqualTo("a\U000E0100"));
            Assert.That(roomTruncated, Is.True);

            string flagWithMarks = TextSanitiser.CapFromEnd("🇯🇵" + new string('\u0301', 10), 5, out bool flagTruncated);
            Assert.That(flagTruncated, Is.True);
            Assert.That(flagWithMarks.Length, Is.LessThanOrEqualTo(5));
            Assert.That(flagWithMarks.EnumerateRunes().All(r => r != System.Text.Rune.ReplacementChar), Is.True);

            string splitFlagWithMarksAndTail = TextSanitiser.CapFromEnd("🇯🇵\u0301\u0301xyz", 7, out bool splitTruncated);
            Assert.That(splitTruncated, Is.True);
            Assert.That(splitFlagWithMarksAndTail, Is.EqualTo("xyz"));

            string splitFlagBeforeCompleteFlag = TextSanitiser.CapFromEnd("a🇯🇵🇰🇷xyz", 9, out bool pairTruncated);
            Assert.That(pairTruncated, Is.True);
            Assert.That(splitFlagBeforeCompleteFlag, Is.EqualTo("🇰🇷xyz"));
        }
    }
}
