using System;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps.Filtering;

namespace OpenRT.Tests
{
    [TestFixture]
    public class FilterQueryParserTests
    {
        private static NumericCriterion OnlyNumeric(string query)
        {
            var criteria = FilterQueryParser.Parse(query);
            Assert.That(criteria.Numeric, Has.Count.EqualTo(1), $"'{query}' should give one numeric condition");
            return criteria.Numeric[0];
        }

        private static TextCriterion OnlyText(string query)
        {
            var criteria = FilterQueryParser.Parse(query);
            Assert.That(criteria.Text, Has.Count.EqualTo(1), $"'{query}' should give one text condition");
            return criteria.Text[0];
        }

        [Test]
        public void BareWordsBecomeSubstringTerms()
        {
            var criteria = FilterQueryParser.Parse("looking for a beatmap");

            Assert.That(criteria.SearchText, Is.EqualTo("looking for a beatmap"));
            Assert.That(criteria.SearchTerms.Select(t => t.SearchTerm), Is.EqualTo(new[] { "looking", "for", "a", "beatmap" }));
            Assert.That(criteria.SearchTerms.All(t => t.MatchMode == TextMatchMode.Substring));
            Assert.That(criteria.Numeric, Is.Empty);
            Assert.That(criteria.Text, Is.Empty);
        }

        [Test]
        public void QuotedPhrasesKeepTheirSpacesAndComeBeforeTheOtherWords()
        {
            var criteria = FilterQueryParser.Parse("looking for \"a beatmap\"! like \"this\"");

            Assert.That(criteria.SearchTerms, Has.Count.EqualTo(5));
            Assert.That((criteria.SearchTerms[0].SearchTerm, criteria.SearchTerms[0].MatchMode), Is.EqualTo(("a beatmap", TextMatchMode.FullPhrase)));
            Assert.That((criteria.SearchTerms[1].SearchTerm, criteria.SearchTerms[1].MatchMode), Is.EqualTo(("this", TextMatchMode.IsolatedPhrase)));
            Assert.That(criteria.SearchTerms.Skip(2).Select(t => t.SearchTerm), Is.EqualTo(new[] { "looking", "for", "like" }));
        }

        [Test]
        public void AnExclamationMarkInsideAFullPhraseIsPartOfTheTerm()
        {
            var criteria = FilterQueryParser.Parse("looking for \"circles!\"!");

            Assert.That(criteria.SearchTerms, Has.Count.EqualTo(3));
            Assert.That((criteria.SearchTerms[0].SearchTerm, criteria.SearchTerms[0].MatchMode), Is.EqualTo(("circles!", TextMatchMode.FullPhrase)));
        }

        [Test]
        public void ALoneQuoteAndBangIsAnIsolatedBang()
        {
            var criteria = FilterQueryParser.Parse("\"!");

            Assert.That(criteria.SearchTerms, Has.Count.EqualTo(1));
            Assert.That((criteria.SearchTerms[0].SearchTerm, criteria.SearchTerms[0].MatchMode), Is.EqualTo(("!", TextMatchMode.IsolatedPhrase)));
        }

        [Test]
        public void AQuoteLeftOpenStillSelectsTheIsolatedPhrase()
        {
            var criteria = FilterQueryParser.Parse("\"night");

            Assert.That((criteria.SearchTerms[0].SearchTerm, criteria.SearchTerms[0].MatchMode), Is.EqualTo(("night", TextMatchMode.IsolatedPhrase)));
        }

        [Test]
        public void ANullOrBlankQueryConstrainsNothing()
        {
            Assert.That(FilterQueryParser.Parse(null).IsEmpty);
            Assert.That(FilterQueryParser.Parse("").IsEmpty);
            Assert.That(FilterQueryParser.Parse("   \t ").IsEmpty);
            Assert.That(FilterQueryParser.Parse("\"\"").IsEmpty, "an empty phrase has no term");
        }

        [TestCase("star")]
        [TestCase("stars")]
        [TestCase("sr")]
        [TestCase("STARS")]
        public void StarKeywordsAreAliases(string keyword)
        {
            var criterion = OnlyNumeric($"{keyword}>=5 song");

            Assert.That(criterion.Field, Is.EqualTo(NumericField.Stars));
            Assert.That(FilterQueryParser.Parse($"{keyword}>=5 song").SearchText, Is.EqualTo("song"));
        }

        [Test]
        public void TheRhythmRatingHasItsOwnKeyword()
        {
            Assert.That(OnlyNumeric("rr<4").Field, Is.EqualTo(NumericField.Rating));
        }

        [TestCase("stars=5", 5.0, 5.0, true, true, false)]
        [TestCase("stars:5", 5.0, 5.0, true, true, false)]
        [TestCase("stars!=5", 5.0, 5.0, true, true, true)]
        [TestCase("stars!:5", 5.0, 5.0, true, true, true)]
        [TestCase("stars>5", 5.0, null, false, false, false)]
        [TestCase("stars>=5", 5.0, null, true, false, false)]
        [TestCase("stars>:5", 5.0, null, true, false, false)]
        [TestCase("stars<5", null, 5.0, false, false, false)]
        [TestCase("stars<=5", null, 5.0, false, true, false)]
        [TestCase("stars<:5", null, 5.0, false, true, false)]
        public void StarOperatorsGiveExactBounds(string query, double? min, double? max, bool lowerInclusive, bool upperInclusive, bool invert)
        {
            var range = OnlyNumeric(query).Range;

            Assert.That(range.Min, Is.EqualTo(min));
            Assert.That(range.Max, Is.EqualTo(max));
            if (min.HasValue) Assert.That(range.IsLowerInclusive, Is.EqualTo(lowerInclusive));
            if (max.HasValue) Assert.That(range.IsUpperInclusive, Is.EqualTo(upperInclusive));
            Assert.That(range.Invert, Is.EqualTo(invert));
        }

        [TestCase("bpm=120", 119.5, 120.5, false)]
        [TestCase("bpm!=120", 119.5, 120.5, true)]
        [TestCase("bpm>120", 120.5, null, false)]
        [TestCase("bpm>=120", 119.5, null, false)]
        [TestCase("bpm<120", null, 119.5, false)]
        [TestCase("bpm<=120", null, 120.5, false)]
        public void BpmBoundsAreWidenedByHalfABeatAndExclusive(string query, double? min, double? max, bool invert)
        {
            var range = OnlyNumeric(query).Range;

            Assert.That(range.Min, Is.EqualTo(min));
            Assert.That(range.Max, Is.EqualTo(max));
            Assert.That(range.IsLowerInclusive, Is.False);
            Assert.That(range.IsUpperInclusive, Is.False);
            Assert.That(range.Invert, Is.EqualTo(invert));
        }

        [Test]
        public void OverallDifficultyUsesAHundredthTolerance()
        {
            var range = OnlyNumeric("od>=8").Range;

            Assert.That(range.Min, Is.EqualTo(7.95).Within(1e-9));
            Assert.That(OnlyNumeric("od=8").Field, Is.EqualTo(NumericField.OverallDifficulty));
        }

        [TestCase("notes", NumericField.Notes)]
        [TestCase("holds", NumericField.Holds)]
        [TestCase("typing", NumericField.Typing)]
        public void CountKeywordsAreExact(string keyword, NumericField field)
        {
            var criterion = OnlyNumeric($"{keyword}>0");

            Assert.That(criterion.Field, Is.EqualTo(field));
            Assert.That(criterion.Range.Min, Is.EqualTo(0.0));
            Assert.That(criterion.Range.IsLowerInclusive, Is.False);
        }

        [Test]
        public void SeveralConditionsOnOneKeywordAllApply()
        {
            var criteria = FilterQueryParser.Parse("bpm>100 bpm<200");

            Assert.That(criteria.Numeric, Has.Count.EqualTo(2));
            Assert.That(criteria.Numeric.Select(c => c.Field), Is.All.EqualTo(NumericField.Bpm));
        }

        private static readonly object[] ValidLengths =
        {
            new object[] { "23s", 23_000.0, 500.0 },
            new object[] { "9m", 540_000.0, 30_000.0 },
            new object[] { "0.25h", 900_000.0, 1_800_000.0 },
            new object[] { "70", 70_000.0, 500.0 },
            new object[] { "7m27s", 447_000.0, 500.0 },
            new object[] { "7:27", 447_000.0, 500.0 },
            new object[] { "1h2m3s", 3_723_000.0, 500.0 },
            new object[] { "1h2m3.5s", 3_723_500.0, 500.0 },
            new object[] { "1:2:3", 3_723_000.0, 500.0 },
            new object[] { "1:02:03", 3_723_000.0, 500.0 },
            new object[] { "6", 6_000.0, 500.0 },
            new object[] { "6.5", 6_500.0, 500.0 },
            new object[] { "6.5s", 6_500.0, 500.0 },
            new object[] { "6.5m", 390_000.0, 30_000.0 },
            new object[] { "6h5m", 21_900_000.0, 30_000.0 },
            new object[] { "65m", 3_900_000.0, 30_000.0 },
            new object[] { "90s", 90_000.0, 500.0 },
            new object[] { "80m20s", 4_820_000.0, 500.0 },
            new object[] { "1h20s", 3_620_000.0, 500.0 },
        };

        [TestCaseSource(nameof(ValidLengths))]
        public void LengthAcceptsClockUnitAndBareSecondForms(string length, double milliseconds, double tolerance)
        {
            var criteria = FilterQueryParser.Parse($"length={length} time");

            Assert.That(criteria.SearchText, Is.EqualTo("time"));
            Assert.That(criteria.SearchTerms, Has.Count.EqualTo(1));
            var criterion = criteria.Numeric.Single();
            Assert.That(criterion.Field, Is.EqualTo(NumericField.Length));
            Assert.That(criterion.Range.Min, Is.EqualTo(milliseconds - tolerance).Within(1e-6));
            Assert.That(criterion.Range.Max, Is.EqualTo(milliseconds + tolerance).Within(1e-6));
        }

        [TestCase("7.5m27s")]
        [TestCase("7m27")]
        [TestCase("7m7m7m")]
        [TestCase("7m70s")]
        [TestCase("5s6m")]
        [TestCase("0:")]
        [TestCase(":0")]
        [TestCase("0:3:")]
        [TestCase("3:15.5")]
        [TestCase("1:90")]
        [TestCase("")]
        [TestCase("m")]
        [TestCase("-5")]
        [TestCase("٣٤s")]
        public void LengthRejectsMalformedValuesAndLeavesThemInTheText(string length)
        {
            var criteria = FilterQueryParser.Parse($"length={length} time");

            Assert.That(criteria.Numeric, Is.Empty);
            Assert.That(criteria.SearchText, Is.EqualTo($"length={length} time"));
        }

        [TestCase("artist")]
        [TestCase("title")]
        [TestCase("mapper")]
        [TestCase("creator")]
        [TestCase("author")]
        [TestCase("diff")]
        [TestCase("difficulty")]
        [TestCase("tag")]
        [TestCase("tags")]
        [TestCase("language")]
        public void TextKeywordsAreRecognisedAndRemovedFromTheText(string keyword)
        {
            var criteria = FilterQueryParser.Parse($"{keyword}=value rest");

            Assert.That(criteria.Text, Has.Count.EqualTo(1));
            Assert.That(criteria.Text[0].Filter.SearchTerm, Is.EqualTo("value"));
            Assert.That(criteria.SearchText, Is.EqualTo("rest"));
        }

        [TestCase("mapper", TextField.Mapper)]
        [TestCase("creator", TextField.Mapper)]
        [TestCase("author", TextField.Mapper)]
        [TestCase("diff", TextField.Difficulty)]
        [TestCase("difficulty", TextField.Difficulty)]
        [TestCase("tag", TextField.Tag)]
        [TestCase("tags", TextField.Tag)]
        [TestCase("artist", TextField.Artist)]
        [TestCase("title", TextField.Title)]
        [TestCase("language", TextField.Language)]
        public void TextKeywordAliasesShareAField(string keyword, TextField field)
        {
            Assert.That(OnlyText($"{keyword}=x").Field, Is.EqualTo(field));
        }

        [Test]
        public void QuotedKeywordValuesSelectTheMatchMode()
        {
            var phrase = OnlyText("artist=\"the band\"").Filter;
            var full = OnlyText("artist=\"the band\"!").Filter;
            var plain = OnlyText("artist=band").Filter;

            Assert.That((phrase.SearchTerm, phrase.MatchMode), Is.EqualTo(("the band", TextMatchMode.IsolatedPhrase)));
            Assert.That((full.SearchTerm, full.MatchMode), Is.EqualTo(("the band", TextMatchMode.FullPhrase)));
            Assert.That((plain.SearchTerm, plain.MatchMode), Is.EqualTo(("band", TextMatchMode.Substring)));
        }

        [Test]
        public void AKeywordPhraseWithSpacesDoesNotLeakIntoTheFreeText()
        {
            var criteria = FilterQueryParser.Parse("find me songs with source=\"unit tests\" please artist=\"two words\"");

            Assert.That(criteria.SearchText, Is.EqualTo("find me songs with source=\"unit tests\" please"));
            Assert.That(criteria.SearchTerms.Select(t => t.SearchTerm), Is.EqualTo(new[] { "unit tests", "find", "me", "songs", "with", "source=", "please" }));
        }

        [TestCase("artist!=band")]
        [TestCase("artist!:band")]
        public void NotEqualExcludesTheTerm(string query)
        {
            Assert.That(OnlyText(query).Filter.ExcludeTerm);
        }

        [TestCase("artist:band")]
        [TestCase("artist=band")]
        public void EqualDoesNotExclude(string query)
        {
            Assert.That(OnlyText(query).Filter.ExcludeTerm, Is.False);
        }

        [Test]
        public void ARepeatedTextKeywordAddsAnotherCondition()
        {
            var criteria = FilterQueryParser.Parse("tag=\"simple\" tag=\"clean\"!");

            Assert.That(criteria.Text, Has.Count.EqualTo(2));
            Assert.That((criteria.Text[0].Filter.SearchTerm, criteria.Text[0].Filter.MatchMode), Is.EqualTo(("simple", TextMatchMode.IsolatedPhrase)));
            Assert.That((criteria.Text[1].Filter.SearchTerm, criteria.Text[1].Filter.MatchMode), Is.EqualTo(("clean", TextMatchMode.FullPhrase)));
        }

        [Test]
        public void OnlyTheMatchedSpanIsRemovedFromTheText()
        {
            // Removing by string replacement would also cut "title=a" out of "title=ab".
            var criteria = FilterQueryParser.Parse("title=a x title=ab");

            Assert.That(criteria.Text.Select(c => c.Filter.SearchTerm), Is.EqualTo(new[] { "a", "ab" }));
            Assert.That(criteria.SearchText, Is.EqualTo("x"));
        }

        [Test]
        public void AnOperatorAfterTheFirstIsPartOfTheValue()
        {
            var filter = OnlyText("artist=><something").Filter;

            Assert.That(filter.SearchTerm, Is.EqualTo("><something"));
        }

        [TestCase("artist>band")]
        [TestCase("title<=x")]
        [TestCase("tag>=a")]
        public void ComparisonOperatorsOnTextKeywordsStayInTheText(string query)
        {
            var criteria = FilterQueryParser.Parse(query);

            Assert.That(criteria.Text, Is.Empty);
            Assert.That(criteria.SearchText, Is.EqualTo(query));
            Assert.That(criteria.SearchTerms, Has.Count.EqualTo(1));
        }

        [TestCase("unrecognised=keyword")]
        [TestCase("source=anything")]
        [TestCase("status=ranked")]
        [TestCase("played=yes")]
        [TestCase("unknownfield>4")]
        public void UnknownKeywordsStayInTheText(string query)
        {
            var criteria = FilterQueryParser.Parse(query);

            Assert.That(criteria.IsEmpty, Is.False);
            Assert.That(criteria.Numeric, Is.Empty);
            Assert.That(criteria.Text, Is.Empty);
            Assert.That(criteria.SearchText, Is.EqualTo(query));
            Assert.That(criteria.SearchTerms.Single().SearchTerm, Is.EqualTo(query));
        }

        [TestCase("od=nope")]
        [TestCase("bpm>=bad")]
        [TestCase("stars<")]
        [TestCase("notes=-5")]
        [TestCase("notes=1e3")]
        [TestCase("rr>=1,5")]
        [TestCase("bpm>=NaN")]
        [TestCase("bpm>=Infinity")]
        [TestCase("bpm=\"120\"")]
        public void InvalidKeywordValuesStayInTheText(string query)
        {
            var criteria = FilterQueryParser.Parse(query);

            Assert.That(criteria.Numeric, Is.Empty);
            Assert.That(criteria.SearchText, Is.EqualTo(query));
        }

        [Test]
        public void ANumberTooLargeForADoubleStaysInTheText()
        {
            string query = "bpm>" + new string('9', 400);

            var criteria = FilterQueryParser.Parse(query);

            Assert.That(criteria.Numeric, Is.Empty);
            Assert.That(criteria.SearchTerms, Has.Count.EqualTo(1));
        }

        [Test]
        public void ALargeButFiniteNumberIsAccepted()
        {
            var criterion = OnlyNumeric("notes<" + new string('9', 300));

            Assert.That(double.IsFinite(criterion.Range.Max!.Value));
        }

        [Test]
        public void KeywordsAreCaseInsensitive()
        {
            var criteria = FilterQueryParser.Parse("ARTIST=Neon BPM>=100 Stars<4");

            Assert.That(criteria.Text.Single().Field, Is.EqualTo(TextField.Artist));
            Assert.That(criteria.Numeric.Select(c => c.Field), Is.EqualTo(new[] { NumericField.Bpm, NumericField.Stars }));
        }

        [Test]
        public void AKeywordWithAnEmptyTextValueIsConsumedWithoutEffect()
        {
            var criteria = FilterQueryParser.Parse("artist= night");

            Assert.That(criteria.Text, Is.Empty);
            Assert.That(criteria.SearchTerms.Select(t => t.SearchTerm), Is.EqualTo(new[] { "night" }));
        }

        [Test]
        public void BracketedDifficultiesAreExtractedAfterWhitespaceOnly()
        {
            var attached = FilterQueryParser.Parse("My[Favourite]");
            var detached = FilterQueryParser.Parse("song [Insane]");

            Assert.That(attached.Text, Is.Empty);
            Assert.That(attached.SearchTerms.Single().SearchTerm, Is.EqualTo("My[Favourite]"));
            Assert.That(detached.Text.Single().Field, Is.EqualTo(TextField.Difficulty));
            Assert.That(detached.Text.Single().Filter.SearchTerm, Is.EqualTo("Insane"));
            Assert.That(detached.SearchTerms.Select(t => t.SearchTerm), Is.EqualTo(new[] { "song" }));
        }

        [Test]
        public void AnOpenBracketTakesTheRestOfTheQuery()
        {
            var criteria = FilterQueryParser.Parse("song [Hard Mode");

            Assert.That(criteria.Text.Single().Filter.SearchTerm, Is.EqualTo("Hard Mode"));
        }

        [Test]
        public void SeveralBracketedDifficultiesAreSeparateConditions()
        {
            var criteria = FilterQueryParser.Parse("[Hard] song [Insane]");

            Assert.That(criteria.Text.Select(c => c.Filter.SearchTerm), Is.EqualTo(new[] { "Hard", "Insane" }));
        }

        [Test]
        public void BracketsInsideAQuotedPhraseBelongToThePhrase()
        {
            var criteria = FilterQueryParser.Parse("\"Song [TV Size]\"");

            Assert.That(criteria.Text, Is.Empty);
            Assert.That(criteria.SearchTerms.Single().SearchTerm, Is.EqualTo("Song [TV Size]"));
        }

        [Test]
        public void AnOverlongQueryIsCutToTheLimit()
        {
            var criteria = FilterQueryParser.Parse(new string('a', FilterQueryParser.MaxQueryLength * 5));

            Assert.That(criteria.SearchText.Length, Is.EqualTo(FilterQueryParser.MaxQueryLength));
        }

        [TestCase("")]
        [TestCase(">")]
        [TestCase("=")]
        [TestCase(":")]
        [TestCase("!=")]
        [TestCase("<=:")]
        [TestCase("bpm>")]
        [TestCase("bpm>>5")]
        [TestCase("=5")]
        [TestCase("\"")]
        [TestCase("\"\"\"")]
        [TestCase("artist=\"")]
        [TestCase("[")]
        [TestCase("[]")]
        [TestCase("]")]
        [TestCase("\"\\\"")]
        [TestCase("artist=ひかり bpm>１２０")]
        [TestCase("🎵 \uD800 night")]
        public void OddInputNeverThrows(string query)
        {
            Assert.DoesNotThrow(() => FilterQueryParser.Parse(query));
        }

        [Test]
        public void ParsingUsesTheInvariantCultureForNumbers()
        {
            var previous = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");

                Assert.That(OnlyNumeric("stars>=4.5").Range.Min, Is.EqualTo(4.5));
                Assert.That(FilterQueryParser.Parse("stars>=4,5").Numeric, Is.Empty);
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentCulture = previous;
            }
        }
    }
}
