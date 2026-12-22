using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;
using OpenRT.Gameplay.Typing;

namespace OpenRT.Tests
{
    /// <summary>The rules of typing sections: which text is typed, what a character does, how a section is judged.</summary>
    [TestFixture]
    public class TypingPlayTests
    {
        private ScoreProcessor scores = null!;
        private RecordingSamplePlayer samples = null!;
        private TypingPlay typing = null!;

        [SetUp]
        public void SetUp()
        {
            scores = new ScoreProcessor();
            samples = new RecordingSamplePlayer();
            typing = new TypingPlay(scores, samples);
        }

        private static TypingSection Section(string text, double start, double end) => new()
        {
            Text = text,
            StartTime = ChartTime.FromMilliseconds(start),
            EndTime = ChartTime.FromMilliseconds(end)
        };

        private TypingSectionPlay Load(string text, double start = 1000, double end = 5000)
        {
            typing.Load(new[] { Section(text, start, end) });
            return typing.Sections.Single();
        }

        private void Type(string characters, double time = 1500)
        {
            foreach (char c in characters) typing.Type(c, time);
        }

        // ---------------------------------------------------------------- the text

        [Test]
        public void OnlyPrintableAsciiIsKeptOfASectionsText()
        {
            Assert.That(TypingText.Prepare("héllo, wörld! \t日本語\n~"), Is.EqualTo("hllo, wrld! ~"));
            Assert.That(TypingText.Prepare("A z 09 !~"), Is.EqualTo("A z 09 !~"));
            Assert.That(TypingText.Prepare(null), Is.EqualTo(""));
        }

        [Test]
        public void ASectionWithNothingTypableIsSkipped()
        {
            typing.Load(new[] { Section("日本語", 1000, 2000), Section("", 3000, 4000), Section("\n\t", 5000, 6000), Section("ok", 7000, 8000) });

            Assert.That(typing.Sections.Select(s => s.Text), Is.EqualTo(new[] { "ok" }));
        }

        [Test]
        public void ASkippedSectionIsNeverJudgedNotEvenWhenThePlayEnds()
        {
            typing.Load(new[] { Section("日本語", 1000, 2000) });

            typing.Advance(10_000);
            typing.FinishAll(10_000);

            Assert.That(scores.Judgments, Is.Empty);
        }

        [Test]
        public void SectionsAreKeptInTheOrderTheyStart()
        {
            typing.Load(new[] { Section("late", 9000, 10_000), Section("early", 1000, 2000) });

            Assert.That(typing.Sections.Select(s => s.Text), Is.EqualTo(new[] { "early", "late" }));
        }

        [Test]
        public void ASectionWithNoTimeToTypeInIsSkippedLikeAnEmptyText()
        {
            typing.Load(new[] { Section("zero", 1000, 1000), Section("backwards", 2000, 1500), Section("ok", 3000, 4000) });

            Assert.That(typing.Sections.Select(s => s.Text), Is.EqualTo(new[] { "ok" }));
            typing.FinishAll(9000);
            Assert.That(scores.Judgments, Has.Count.EqualTo(1));
        }

        [Test]
        public void ASectionStartingWhereTheNextOneStartsIsSkippedAndTheNextOneKeepsItsTime()
        {
            typing.Load(new[] { Section("first", 1000, 5000), Section("second", 1000, 6000) });

            Assert.That(typing.Sections.Select(s => s.Text), Is.EqualTo(new[] { "second" }));
            Assert.That(typing.Sections[0].DeadlineMs, Is.EqualTo(6000));
        }

        [Test]
        public void ASkippedSectionStillEndsTheOneBeforeIt()
        {
            typing.Load(new[] { Section("open", 1000, 9000), Section("zero", 4000, 4000) });

            Assert.That(typing.Sections.Single().DeadlineMs, Is.EqualTo(4000));
            Assert.That(typing.IsActive(3999.9), Is.True);
            Assert.That(typing.IsActive(4000), Is.False);
        }

        // ---------------------------------------------------------------- characters

        [Test]
        public void ACorrectCharacterAdvancesTheCursorAndPlaysTheTypeSound()
        {
            var play = Load("abc");

            typing.Type('a', 1500);

            Assert.That(play.Progress.Typed, Is.EqualTo("a"));
            Assert.That(play.Progress.Correct, Is.EqualTo(1));
            Assert.That(samples.Played, Is.EqualTo(new[] { ("typesound", 1f) }));
        }

        [Test]
        public void CharactersAreCaseSensitive()
        {
            var play = Load("aB");

            Type("A");
            Assert.That(play.Progress.Typed, Is.EqualTo(""), "a capital A is not a at the first position, so it is dropped");

            Type("a");
            Type("b");
            Assert.That(play.Progress.Typed, Is.EqualTo("ab"), "a lower case b is a wrong character where B is wanted");
            Assert.That(play.Progress.Correct, Is.EqualTo(1));
            Assert.That(play.Progress.HasWrong, Is.True);
        }

        [Test]
        public void SpacesAndPunctuationAreCharactersToType()
        {
            var play = Load("a, b!");

            Type("a, b!");

            Assert.That(play.Progress.Result, Is.EqualTo(HitResult.Marvelous));
            Assert.That(play.Progress.Typed, Is.EqualTo("a, b!"));
        }

        [Test]
        public void AWrongFirstCharacterIsIgnoredSilently()
        {
            var play = Load("abc");

            Type("x");

            Assert.That(play.Progress.Typed, Is.EqualTo(""));
            Assert.That(play.Progress.HasWrong, Is.False);
            Assert.That(samples.Played, Is.Empty);
        }

        [Test]
        public void AWrongCharacterElsewhereIsShownAndKeptWithoutSoundOrPenalty()
        {
            var play = Load("abc");
            Type("a");
            samples.Played.Clear();

            Type("x");

            Assert.That(play.Progress.Typed, Is.EqualTo("ax"));
            Assert.That(play.Progress.Correct, Is.EqualTo(1), "the cursor stays");
            Assert.That(play.Progress.HasWrong, Is.True);
            Assert.That(samples.Played, Is.Empty);
            Assert.That(scores.Judgments, Is.Empty, "a wrong character costs nothing");
        }

        [Test]
        public void EveryCharacterAfterAWrongOneIsBlockedUntilBackspace()
        {
            var play = Load("abc");
            Type("axbc");
            samples.Played.Clear();

            Type("b");
            Type("x");
            Assert.That(play.Progress.Typed, Is.EqualTo("ax"), "not even the right character gets through");
            Assert.That(samples.Played, Is.Empty);

            typing.Backspace(1500);
            Assert.That(play.Progress.Typed, Is.EqualTo("a"));
            Type("bc");
            Assert.That(play.Progress.Result, Is.EqualTo(HitResult.Marvelous));
        }

        [Test]
        public void BackspaceRemovesACorrectCharacterAndMovesTheCursorBackSilently()
        {
            var play = Load("abc");
            Type("ab");
            samples.Played.Clear();

            typing.Backspace(1500);

            Assert.That(play.Progress.Typed, Is.EqualTo("a"));
            Assert.That(play.Progress.Correct, Is.EqualTo(1));
            Assert.That(samples.Played, Is.Empty);

            Type("b");
            Assert.That(play.Progress.Typed, Is.EqualTo("ab"), "the removed character is typed again");
        }

        [Test]
        public void BackspaceWithNothingTypedDoesNothing()
        {
            var play = Load("abc");

            typing.Backspace(1500);

            Assert.That(play.Progress, Is.EqualTo(TypingProgress.Empty));
        }

        [Test]
        public void AfterDeletingBackToTheStartAWrongFirstCharacterIsIgnoredAgain()
        {
            var play = Load("abc");
            Type("a");
            typing.Backspace(1500);

            Type("x");

            Assert.That(play.Progress.Typed, Is.EqualTo(""));
        }

        [Test]
        public void ControlCharactersAreDropped()
        {
            var play = Load("abc");
            Type("a");

            Type("\b\r\t\u001b");

            Assert.That(play.Progress.Typed, Is.EqualTo("a"));
        }

        [Test]
        public void ACharacterTypedBetweenSectionsGoesNowhere()
        {
            Load("abc");

            typing.Type('a', 500);
            typing.Type('a', 6000);

            Assert.That(samples.Played, Is.Empty);
        }

        // ---------------------------------------------------------------- the window

        [Test]
        public void ASectionTakesCharactersFromItsStartUpToButNotIncludingItsEnd()
        {
            var play = Load("abcd", 1000, 5000);

            typing.Type('a', 999.9);
            Assert.That(play.Progress.Typed, Is.EqualTo(""), "before the start");

            typing.Type('a', 1000);
            Assert.That(play.Progress.Typed, Is.EqualTo("a"), "the start is inside");

            typing.Type('b', 4999.9);
            Assert.That(play.Progress.Typed, Is.EqualTo("ab"), "just before the end is inside");

            typing.Type('c', 5000);
            Assert.That(play.Progress.Typed, Is.EqualTo("ab"), "the end is outside");
            Assert.That(play.Progress.IsJudged, Is.True);
        }

        [Test]
        public void ActivityFollowsTheSameWindow()
        {
            Load("abc", 1000, 5000);

            Assert.That(typing.IsActive(999.9), Is.False);
            Assert.That(typing.IsActive(1000), Is.True);
            Assert.That(typing.IsActive(4999.9), Is.True);
            Assert.That(typing.IsActive(5000), Is.False);
        }

        [Test]
        public void ASectionIsNotActiveOnceItIsJudged()
        {
            Load("ab", 1000, 5000);
            Type("ab");

            Assert.That(typing.IsActive(2000), Is.False);
        }

        // ---------------------------------------------------------------- judging

        [Test]
        public void TypingTheWholeTextJudgesMarvelousAtTheLastCharactersTimeWithBothSounds()
        {
            var play = Load("ab", 1000, 5000);
            typing.Type('a', 1200);
            samples.Played.Clear();

            typing.Type('b', 2200);

            var judgment = scores.Judgments.Single();
            Assert.That(judgment.Result, Is.EqualTo(HitResult.Marvelous));
            Assert.That(judgment.Time, Is.EqualTo(2200));
            Assert.That(judgment.IsTyping, Is.True);
            Assert.That(judgment.TimeOffset, Is.EqualTo(0.0));
            Assert.That(judgment.Note, Is.SameAs(play.Section));
            Assert.That(samples.Count("correctsound"), Is.EqualTo(1));
            Assert.That(samples.Count("typesound"), Is.EqualTo(1), "the last character is a keystroke too");
            Assert.That(play.Progress.JudgedAtMs, Is.EqualTo(2200));
        }

        [Test]
        public void ACompletedSectionTakesNoMoreCharactersAndIsJudgedOnce()
        {
            var play = Load("ab");
            Type("ab");
            samples.Played.Clear();

            Type("ab");
            typing.Backspace(1500);
            typing.Advance(9000);
            typing.FinishAll(9000);

            Assert.That(scores.Judgments, Has.Count.EqualTo(1));
            Assert.That(play.Progress.Typed, Is.EqualTo("ab"));
            Assert.That(samples.Played, Is.Empty);
        }

        [TestCase(4, 3, HitResult.Good)]
        [TestCase(4, 2, HitResult.Bad)]
        [TestCase(4, 1, HitResult.Miss)]
        [TestCase(4, 0, HitResult.Miss)]
        [TestCase(8, 6, HitResult.Good)]
        [TestCase(8, 5, HitResult.Bad)]
        [TestCase(8, 4, HitResult.Bad)]
        [TestCase(8, 3, HitResult.Miss)]
        [TestCase(100, 75, HitResult.Good)]
        [TestCase(100, 74, HitResult.Bad)]
        [TestCase(100, 50, HitResult.Bad)]
        [TestCase(100, 49, HitResult.Miss)]
        [TestCase(3, 2, HitResult.Bad)]
        [TestCase(1, 0, HitResult.Miss)]
        public void ATimeoutIsGradedByTheShareTypedCorrectly(int length, int correct, HitResult expected)
        {
            string text = new string('a', length);
            Load(text, 1000, 5000);
            Type(new string('a', correct));

            typing.Advance(5000);

            var judgment = scores.Judgments.Single();
            Assert.That(judgment.Result, Is.EqualTo(expected));
            Assert.That(judgment.Time, Is.EqualTo(5000), "a timeout is judged at the section's end");
            Assert.That(judgment.IsTyping, Is.True);
        }

        [Test]
        public void ATimeoutWithNothingTypedIsAMissThatBreaksTheCombo()
        {
            Load("abc", 1000, 5000);
            scores.ApplyJudgment(HitResult.Perfect, 3.0, 500, "A");
            Assert.That(scores.Combo, Is.EqualTo(1));

            typing.Advance(5000);

            Assert.That(scores.Judgments.Last().Result, Is.EqualTo(HitResult.Miss));
            Assert.That(scores.Combo, Is.EqualTo(0));
            Assert.That(scores.CountMiss, Is.EqualTo(1));
        }

        [Test]
        public void ACorrectCharactersCountDropsWhenItIsDeletedBeforeTheTimeout()
        {
            Load("abcd", 1000, 5000);
            Type("abc");
            typing.Backspace(2000);
            typing.Backspace(2000);

            typing.Advance(5000);

            Assert.That(scores.Judgments.Single().Result, Is.EqualTo(HitResult.Miss), "1 of 4 is under half");
        }

        [Test]
        public void AWrongCharacterIsNotCountedAsCorrectAtTheTimeout()
        {
            Load("abcd", 1000, 5000);
            Type("abx");

            typing.Advance(5000);

            Assert.That(scores.Judgments.Single().Result, Is.EqualTo(HitResult.Bad), "2 of 4 typed correctly");
        }

        [Test]
        public void ATimeoutHappensWhenTheClockReachesTheEndNotBefore()
        {
            Load("abc", 1000, 5000);

            typing.Advance(4999.9);
            Assert.That(scores.Judgments, Is.Empty);

            typing.Advance(5000);
            Assert.That(scores.Judgments, Has.Count.EqualTo(1));
        }

        [Test]
        public void TheNextSectionStartingFirstTimesTheOpenOneOutAtThatStart()
        {
            typing.Load(new[] { Section("abcd", 1000, 9000), Section("xyz", 4000, 6000) });
            Type("abc", 2000);

            typing.Type('x', 4000);

            Assert.That(scores.Judgments, Has.Count.EqualTo(1));
            Assert.That(scores.Judgments[0].Result, Is.EqualTo(HitResult.Good), "3 of 4");
            Assert.That(scores.Judgments[0].Time, Is.EqualTo(4000));
            Assert.That(typing.Sections[1].Progress.Typed, Is.EqualTo("x"), "the new section took the character");
        }

        [Test]
        public void ThePreviousSectionTakesNoCharacterOnceTheNextOneStarts()
        {
            typing.Load(new[] { Section("abcd", 1000, 9000), Section("xyz", 4000, 6000) });
            Type("a", 2000);

            Assert.That(typing.ActiveAt(3999.9), Is.SameAs(typing.Sections[0]));
            Assert.That(typing.ActiveAt(4000), Is.SameAs(typing.Sections[1]));
        }

        [Test]
        public void EndingThePlayJudgesEverySectionStillOpenIncludingOnesNotStarted()
        {
            typing.Load(new[] { Section("ab", 1000, 2000), Section("cd", 8000, 9000) });
            Type("a", 1500);

            typing.FinishAll(3000);

            Assert.That(scores.Judgments.Select(j => j.Result), Is.EqualTo(new[] { HitResult.Bad, HitResult.Miss }));
            Assert.That(scores.Judgments.All(j => j.Time == 3000), Is.True);
        }

        [Test]
        public void ResultsFollowTheAccuracyPointsOfEachJudgment()
        {
            typing.Load(new[] { Section("ab", 1000, 2000), Section("abcd", 3000, 4000), Section("abcd", 5000, 6000), Section("abcd", 7000, 8000) });
            Type("ab", 1500);
            Type("abc", 3500);
            Type("ab", 5500);
            typing.Advance(6500);
            Assert.That(scores.Accuracy, Is.EqualTo((2.0 + 1.0 + 0.0) / (3 * 2.0) * 100.0).Within(1e-9));

            typing.Advance(9000);

            Assert.That(scores.CountMarvelous, Is.EqualTo(1));
            Assert.That(scores.CountGood, Is.EqualTo(1));
            Assert.That(scores.CountBad, Is.EqualTo(1));
            Assert.That(scores.CountMiss, Is.EqualTo(1));
            Assert.That(scores.Accuracy, Is.EqualTo(0.0).Within(1e-9));
        }

        [Test]
        public void JudgeLevelsAndOverallDifficultyDoNotChangeASectionsResult()
        {
            Load("ab", 1000, 2000);
            scores.JudgeLevel = 9;
            scores.OverallDifficulty = 10.0;

            Type("ab", 1999);

            Assert.That(scores.Judgments.Single().Result, Is.EqualTo(HitResult.Marvelous));
        }

        [Test]
        public void ResetForgetsWhatWasTypedAndJudgedButKeepsTheSections()
        {
            var play = Load("ab");
            Type("ab");

            typing.Reset();

            Assert.That(typing.Sections, Has.Count.EqualTo(1));
            Assert.That(play.Progress, Is.EqualTo(TypingProgress.Empty));
            Type("ab");
            Assert.That(play.Progress.Result, Is.EqualTo(HitResult.Marvelous), "the section plays again");
        }

        // ---------------------------------------------------------------- speed

        // Text of a given length: speeds count characters, so what the characters are does not matter.
        private static string Chars(int count) => new('x', count);

        [Test]
        public void TheSpeedIsFiveCharactersAWordPerRealMinuteOfTheTimeFromTheSectionsStart()
        {
            var play = Load("one two three", 1000, 20_000);
            Type("one two three", 7000);

            Assert.That(play.Progress.Wpm, Is.EqualTo(26), "13 characters are 2.6 words, in 6 seconds");
        }

        [Test]
        public void TheSpeedUsesRealTimeSoItDoublesWithAChartThatPlaysTwiceAsFast()
        {
            typing.PlaybackRate = 2.0;
            var play = Load("one two three", 1000, 20_000);
            Type("one two three", 7000);

            Assert.That(play.Progress.Wpm, Is.EqualTo(52), "6 chart seconds are 3 real seconds");
        }

        [Test]
        public void TheSpeedCountsSpacesAsCharacters()
        {
            Assert.That(TypingText.WordsPerMinute("a b c d e", 6000, 1.0), Is.EqualTo(18), "9 characters, not 5 words");
            Assert.That(TypingText.WordsPerMinute("ab", 6000, 1.0), Is.EqualTo(4), "2 characters, one word or less");
            Assert.That(TypingText.WordsPerMinute("  ab  ", 6000, 1.0), Is.EqualTo(12), "edge spaces count too");
        }

        [TestCase(5, 10_000.0, 1.0, 6)]
        [TestCase(25, 8000.0, 1.0, 38)]
        [TestCase(26, 8000.0, 1.0, 39)]
        [TestCase(24, 8000.0, 1.0, 36)]
        [TestCase(20, 4000.0, 1.0, 60)]
        [TestCase(20, 3000.0, 0.75, 60)]
        [TestCase(20, 6000.0, 1.5, 60)]
        [TestCase(20, 2000.0, 0.75, 90)]
        [TestCase(20, 3000.0, 1.5, 120)]
        public void TheSpeedIsCharactersOverFivePerRealMinuteRoundedToAWholeNumber(int length, double chartMs, double rate, int expected)
        {
            Assert.That(TypingText.WordsPerMinute(Chars(length), chartMs, rate), Is.EqualTo(expected));
        }

        [TestCase(1.0, 499.0, false)]
        [TestCase(1.0, 500.0, true)]
        [TestCase(0.75, 374.0, false)]
        [TestCase(0.75, 375.0, true)]
        [TestCase(1.5, 749.0, false)]
        [TestCase(1.5, 750.0, true)]
        public void NoSpeedIsGivenForARealTimeUnderHalfASecond(double rate, double chartMs, bool shown)
        {
            Assert.That(TypingText.WordsPerMinute(Chars(10), chartMs, rate).HasValue, Is.EqualTo(shown));
        }

        [Test]
        public void TheShortestTimeThatShowsASpeedGivesTheRealisticSpeedOfThatTime()
        {
            Assert.That(TypingText.WordsPerMinute(Chars(1), 500, 1.0), Is.EqualTo(24), "a character in half a second");
            Assert.That(TypingText.WordsPerMinute(Chars(10), 500, 1.0), Is.EqualTo(240));
        }

        [Test]
        public void ARateThatIsNotPositiveCountsAsOne()
        {
            Assert.That(TypingText.WordsPerMinute(Chars(20), 4000, 0.0), Is.EqualTo(60));
            Assert.That(TypingText.WordsPerMinute(Chars(20), 4000, -2.0), Is.EqualTo(60));
        }

        [Test]
        public void AWindowUnderHalfASecondNeverGivesASpeedHoweverLongTheText()
        {
            for (double chartMs = -5; chartMs < 500; chartMs++)
            {
                Assert.That(TypingText.WordsPerMinute(Chars(1000), chartMs, 1.0), Is.Null, $"{chartMs} ms");
            }
            Assert.That(TypingText.WordsPerMinute(Chars(1000), double.NaN, 1.0), Is.Null);
        }

        [Test]
        public void ASectionOfOneCharacterTypedAtItsStartShowsNoSpeed()
        {
            var play = Load("a", 1000, 5000);
            Type("a", 1000);

            Assert.That(play.Progress.Result, Is.EqualTo(HitResult.Marvelous));
            Assert.That(play.Progress.Wpm, Is.Null);
        }

        [Test]
        public void ASectionTypedInFullInUnderHalfARealSecondIsStillJudgedMarvelous()
        {
            typing.PlaybackRate = 2.0;
            var play = Load("quick", 1000, 5000);
            Type("quick", 1999);

            Assert.That(play.Progress.Result, Is.EqualTo(HitResult.Marvelous));
            Assert.That(play.Progress.Wpm, Is.Null, "999 chart ms are under 500 real ms at twice the speed");
        }

        [Test]
        public void ASectionTypedInHalfARealSecondShowsItsSpeed()
        {
            typing.PlaybackRate = 2.0;
            var play = Load("quick", 1000, 5000);
            Type("quick", 2000);

            Assert.That(play.Progress.Wpm, Is.EqualTo(120), "5 characters, one word, in 0.5 s");
        }

        [Test]
        public void ASectionThatTimedOutHasNoSpeed()
        {
            var play = Load("ab", 1000, 2000);
            Type("a", 1500);

            typing.Advance(2000);

            Assert.That(play.Progress.Wpm, Is.Null);
        }

        // ---------------------------------------------------------------- autoplay schedule

        [Test]
        public void AnAutoplayTypesAtLeastEightCharactersPerSecond()
        {
            Assert.That(TypingText.AutoplayCharsPerSecond(10, 10_000), Is.EqualTo(8.0), "1 per second is below the floor");
            Assert.That(TypingText.AutoplayCharsPerSecond(100, 5000), Is.EqualTo(20.0), "the text fits the duration");
            Assert.That(TypingText.AutoplayCharsPerSecond(10, 0), Is.EqualTo(8.0));
        }

        [Test]
        public void AnAutoplaysCharacterIsTypedAtTheStartPlusItsIndexOverTheRate()
        {
            Assert.That(TypingText.AutoplayCharTimeMs(1000, 0, 8.0), Is.EqualTo(1000));
            Assert.That(TypingText.AutoplayCharTimeMs(1000, 4, 8.0), Is.EqualTo(1500));
            Assert.That(TypingText.AutoplayCharTimeMs(1000, 20, 20.0), Is.EqualTo(2000));
        }
    }
}
