using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;
using OpenRT.Gameplay.Typing;

namespace OpenRT.Tests
{
    /// <summary>
    /// Which typing box and which judgment popup show at a moment, and how opaque: never two boxes or two popups at once, a section
    /// being typed stays whole, and a later section waits for it and makes room.
    /// </summary>
    [TestFixture]
    public class TypingVisibilityTests
    {
        private const double Fade = 200.0;
        private const float Tolerance = 1e-6f;

        private static TypingPlay PlayOf(params (double Start, double End)[] windows)
        {
            var play = new TypingPlay(new ScoreProcessor(), new RecordingSamplePlayer());
            play.Load(windows.Select(w => new TypingSection
            {
                Text = "go",
                StartTime = ChartTime.FromMilliseconds(w.Start),
                EndTime = ChartTime.FromMilliseconds(w.End)
            }));
            return play;
        }

        // What the draw loop sees at one moment, after the update thread has timed out what ran out of time.
        private static TypingVisibility[] At(TypingPlay play, double timeMs, double fade = Fade, double rate = 1.0)
        {
            play.Advance(timeMs);
            var sections = play.Sections;
            var seen = new TypingVisibility[sections.Count];
            for (int i = 0; i < seen.Length; i++) seen[i] = TypingFade.Visibility(sections, i, timeMs, fade, rate);
            return seen;
        }

        private static void Complete(TypingPlay play, double timeMs)
        {
            play.Type('g', timeMs);
            play.Type('o', timeMs);
        }

        // ---------------------------------------------------------------- where a box starts to show

        [Test]
        public void ABoxWithNothingBeforeItShowsOneFadeBeforeItsStart()
        {
            Assert.That(TypingFade.ShowsFrom(1000, 200, double.NegativeInfinity), Is.EqualTo(800));
            Assert.That(TypingFade.ShowsFrom(1000, 0, double.NegativeInfinity), Is.EqualTo(1000));
            Assert.That(TypingFade.ShowsFrom(1000, -50, double.NegativeInfinity), Is.EqualTo(1000));
        }

        [Test]
        public void ABoxWaitsForTheSectionBeforeItToEndAndNeverShowsAfterItsOwnStart()
        {
            Assert.That(TypingFade.ShowsFrom(1000, 200, 700), Is.EqualTo(800), "room enough: the usual fade");
            Assert.That(TypingFade.ShowsFrom(1000, 200, 900), Is.EqualTo(900), "100 ms of room: a shorter fade");
            Assert.That(TypingFade.ShowsFrom(1000, 200, 1000), Is.EqualTo(1000), "no room: no fade");
            Assert.That(TypingFade.ShowsFrom(1000, 200, 1300), Is.EqualTo(1000), "the section before ended after this one started");
        }

        [Test]
        public void ABoxCutOffAtOnceIsHiddenFromThatMomentOn()
        {
            Assert.That(TypingFade.BoxAlpha(1499, 800, 1000, 1500, 1500, 200), Is.EqualTo(1f));
            Assert.That(TypingFade.BoxAlpha(1500, 800, 1000, 1500, 1500, 200), Is.EqualTo(0f));
            Assert.That(TypingFade.BoxAlpha(1600, 800, 1000, 1500, 1800, 200), Is.EqualTo(0.5f).Within(Tolerance), "a cut that comes later leaves the fade-out alone");
        }

        [Test]
        public void AShortenedFadeInRampsOverTheTimeThereIs()
        {
            Assert.That(TypingFade.BoxAlpha(900, 900, 1000, 3000, double.PositiveInfinity, 200), Is.EqualTo(0f));
            Assert.That(TypingFade.BoxAlpha(950, 900, 1000, 3000, double.PositiveInfinity, 200), Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(TypingFade.BoxAlpha(1000, 900, 1000, 3000, double.PositiveInfinity, 200), Is.EqualTo(1f));
        }

        [Test]
        public void ABoxWithNoRoomToFadeInIsFullAtItsStartAndNotBefore()
        {
            Assert.That(TypingFade.BoxAlpha(999.9, 1000, 1000, 3000, double.PositiveInfinity, 200), Is.EqualTo(0f));
            Assert.That(TypingFade.BoxAlpha(1000, 1000, 1000, 3000, double.PositiveInfinity, 200), Is.EqualTo(1f));
        }

        // ---------------------------------------------------------------- two sections in a row

        [Test]
        public void ASectionWithNoSectionAroundItRampsInAndOutOverTheFade()
        {
            var play = PlayOf((1000, 3000));
            Complete(play, 2000);

            foreach (double time in new[] { 700.0, 800, 900, 1000, 1500, 2000, 2100, 2200, 2300 })
            {
                var expected = TypingFade.BoxAlpha(time, 1000, 2000, 200);
                Assert.That(At(play, time)[0].BoxAlpha, Is.EqualTo(expected).Within(Tolerance), $"{time} ms");
            }
        }

        [Test]
        public void WithNoGapTheEarlierBoxStaysWholeToItsDeadlineAndTheNextIsWholeAtItsStart()
        {
            var play = PlayOf((1000, 1300), (1300, 1600));

            Assert.That(At(play, 1000)[0].BoxAlpha, Is.EqualTo(1f));
            Assert.That(At(play, 1100)[1].BoxAlpha, Is.EqualTo(0f), "the later box does not fade in while the earlier one is open");
            Assert.That(At(play, 1299.9)[0].BoxAlpha, Is.EqualTo(1f));
            Assert.That(At(play, 1299.9)[1].BoxAlpha, Is.EqualTo(0f));
            var atTheSwitch = At(play, 1300);
            Assert.That(atTheSwitch[0].BoxAlpha, Is.EqualTo(0f), "the timed-out box goes at once");
            Assert.That(atTheSwitch[0].JudgmentShows, Is.True, "its judgment does not");
            Assert.That(atTheSwitch[1].JudgmentShows, Is.False);
            Assert.That(atTheSwitch[1].BoxAlpha, Is.EqualTo(1f));
        }

        [Test]
        public void WithAGapShorterThanTheFadeTheNextFadeInTakesTheGap()
        {
            var play = PlayOf((1000, 1300), (1350, 1650));

            Assert.That(At(play, 1299)[0].BoxAlpha, Is.EqualTo(1f));
            Assert.That(At(play, 1299)[1].BoxAlpha, Is.EqualTo(0f));
            var halfway = At(play, 1325);
            Assert.That(halfway[0].BoxAlpha, Is.EqualTo(0f));
            Assert.That(halfway[0].JudgmentShows, Is.True);
            Assert.That(halfway[1].BoxAlpha, Is.EqualTo(0.5f).Within(Tolerance), "50 ms of room: half of it is half the fade");
            Assert.That(At(play, 1350)[1].BoxAlpha, Is.EqualTo(1f));
        }

        [Test]
        public void WithAGapLongerThanTheFadeBothFadesRunInFull()
        {
            var play = PlayOf((1000, 1300), (1800, 2100));

            var earlierFadingOut = At(play, 1400);
            Assert.That(earlierFadingOut[0].BoxAlpha, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(earlierFadingOut[1].BoxAlpha, Is.EqualTo(0f));
            Assert.That(At(play, 1500)[0].BoxAlpha, Is.EqualTo(0f));
            Assert.That(At(play, 1700)[1].BoxAlpha, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(At(play, 1800)[1].BoxAlpha, Is.EqualTo(1f));
        }

        [Test]
        public void WithAGapOfOneAndAHalfFadesTheNextBoxCutsTheFadingEarlierBoxAtOnce()
        {
            var play = PlayOf((1000, 1300), (1600, 1900));

            var before = At(play, 1399);
            Assert.That(before[0].BoxAlpha, Is.GreaterThan(0f));
            Assert.That(before[1].BoxAlpha, Is.EqualTo(0f));
            var after = At(play, 1400);
            Assert.That(after[0].BoxAlpha, Is.EqualTo(0f), "the next box begins to show, so the one still fading goes");
            Assert.That(after[0].JudgmentShows, Is.True, "the judgment stays");
            Assert.That(after[1].BoxAlpha, Is.EqualTo(0f).Within(Tolerance));
        }

        [Test]
        public void AnEarlierPopupLastsItsFullTimeOverTheNextBox()
        {
            var play = PlayOf((1000, 1300), (1800, 3000));

            Assert.That(At(play, 1599)[0].JudgmentShows, Is.True, "timed out at 1300: its popup shows through the gap");
            var next = At(play, 1700);
            Assert.That(next[0].JudgmentShows, Is.True, "the next box has begun to show; the popup stays");
            Assert.That(next[1].BoxAlpha, Is.GreaterThan(0f));
            Assert.That(next[1].JudgmentShows, Is.False);
            Assert.That(At(play, 2100)[0].JudgmentShows, Is.True, "800 ms from 1300");
            Assert.That(At(play, 2101)[0].JudgmentShows, Is.False);
        }

        [Test]
        public void ANewerJudgmentReplacesAnEarlierPopupAtOnce()
        {
            var play = PlayOf((1000, 1300), (1300, 1600));

            Assert.That(At(play, 1300).Select(v => v.JudgmentShows), Is.EqualTo(new[] { true, false }), "the timed-out section's judgment over the next box");
            Complete(play, 1400);
            Assert.That(At(play, 1399).Select(v => v.JudgmentShows), Is.EqualTo(new[] { true, false }));
            Assert.That(At(play, 1400).Select(v => v.JudgmentShows), Is.EqualTo(new[] { false, true }));
        }

        [Test]
        public void SectionsJudgedAtOneInstantShowOnlyTheLastPopup()
        {
            var play = PlayOf((1000, 1300), (1500, 1800), (2000, 2300));

            play.FinishAll(1100);

            Assert.That(At(play, 1100).Select(v => v.JudgmentShows), Is.EqualTo(new[] { false, false, true }));
            Assert.That(At(play, 1900).Select(v => v.JudgmentShows), Is.EqualTo(new[] { false, false, true }));
            Assert.That(At(play, 1901).Select(v => v.JudgmentShows), Is.EqualTo(new[] { false, false, false }), "800 ms from 1100");
        }

        [Test]
        public void ASectionTypedEarlyFadesOutAndTheNextFadesInInFullWhenThereIsRoom()
        {
            var play = PlayOf((1000, 3000), (3000, 4000));
            Complete(play, 1500);

            Assert.That(At(play, 1600)[0].BoxAlpha, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(At(play, 1600)[0].JudgmentShows, Is.True);
            Assert.That(At(play, 1700)[0].BoxAlpha, Is.EqualTo(0f));
            Assert.That(At(play, 2300)[0].JudgmentShows, Is.True, "the popup lasts 800 ms");
            Assert.That(At(play, 2301)[0].JudgmentShows, Is.False);
            Assert.That(At(play, 2799)[1].BoxAlpha, Is.EqualTo(0f));
            Assert.That(At(play, 2900)[1].BoxAlpha, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(At(play, 3000)[1].BoxAlpha, Is.EqualTo(1f));
        }

        [Test]
        public void ASectionTypedJustBeforeTheNextCutsItsOwnFadeOutShort()
        {
            var play = PlayOf((1000, 3000), (3000, 4000));
            Complete(play, 2700);

            var justBefore = At(play, 2799);
            Assert.That(justBefore[0].BoxAlpha, Is.EqualTo(0.505f).Within(Tolerance), "fading out");
            Assert.That(justBefore[0].JudgmentShows, Is.True);
            Assert.That(justBefore[1].BoxAlpha, Is.EqualTo(0f));
            var next = At(play, 2800);
            Assert.That(next[0].BoxAlpha, Is.EqualTo(0f), "cut at the moment the next box begins to show");
            Assert.That(next[0].JudgmentShows, Is.True);
            Assert.That(next[1].BoxAlpha, Is.EqualTo(0f));
            Assert.That(At(play, 2900)[1].BoxAlpha, Is.EqualTo(0.5f).Within(Tolerance));
        }

        [Test]
        public void ASectionTypedLateGivesTheNextOnlyTheTimeThatIsLeft()
        {
            var play = PlayOf((1000, 3000), (3000, 4000));

            Assert.That(At(play, 2899)[1].BoxAlpha, Is.EqualTo(0f), "the earlier section is still open, so it is whole and the next waits");
            Assert.That(At(play, 2899)[0].BoxAlpha, Is.EqualTo(1f));
            Complete(play, 2900);
            var typed = At(play, 2900);
            Assert.That(typed[0].BoxAlpha, Is.EqualTo(0f));
            Assert.That(typed[0].JudgmentShows, Is.True);
            Assert.That(typed[1].BoxAlpha, Is.EqualTo(0f));
            Assert.That(At(play, 2950)[1].BoxAlpha, Is.EqualTo(0.5f).Within(Tolerance), "100 ms of room");
            Assert.That(At(play, 3000)[1].BoxAlpha, Is.EqualTo(1f));
        }

        [Test]
        public void ASectionTypedInTheLastMillisecondLeavesTheNextThatMillisecondToFadeIn()
        {
            var play = PlayOf((1000, 3000), (3000, 4000));

            Complete(play, 2999);
            Assert.That(At(play, 2999)[0].BoxAlpha, Is.EqualTo(0f));
            Assert.That(At(play, 2999)[1].BoxAlpha, Is.EqualTo(0f));
            Assert.That(At(play, 2999.5)[1].BoxAlpha, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(At(play, 3000)[1].BoxAlpha, Is.EqualTo(1f));
        }

        [Test]
        public void AHardCutNeverShowsTwoBoxesEither()
        {
            var play = PlayOf((1000, 1300), (1300, 1600));

            Assert.That(At(play, 1299.9, fade: 0.0).Select(v => v.BoxAlpha), Is.EqualTo(new[] { 1f, 0f }));
            Assert.That(At(play, 1300, fade: 0.0).Select(v => v.BoxAlpha), Is.EqualTo(new[] { 0f, 1f }));
        }

        // ---------------------------------------------------------------- three short sections in a row

        [Test]
        public void ThreeSuccessiveShortSectionsEachShowAloneWhenNobodyTypesAnything()
        {
            var play = PlayOf((1000, 1300), (1300, 1600), (1600, 1900));

            Assert.That(At(play, 1150).Select(v => v.BoxAlpha), Is.EqualTo(new[] { 1f, 0f, 0f }));
            Assert.That(At(play, 1450).Select(v => v.BoxAlpha), Is.EqualTo(new[] { 0f, 1f, 0f }));
            Assert.That(At(play, 1750).Select(v => v.BoxAlpha), Is.EqualTo(new[] { 0f, 0f, 1f }));
            Assert.That(At(play, 1900).Select(v => v.IsHidden), Is.EqualTo(new[] { true, true, false }), "the last box fades out and its popup shows");
        }

        [Test]
        public void ThreeSuccessiveShortSectionsTypedInFullShowOneBoxAndOnePopupAtATime()
        {
            var play = PlayOf((1000, 1300), (1300, 1600), (1600, 1900));

            Complete(play, 1010);
            var first = At(play, 1010);
            Assert.That(first[0].BoxAlpha, Is.EqualTo(1f));
            Assert.That(first[0].JudgmentShows, Is.True);
            Assert.That(At(play, 1099)[0].BoxAlpha, Is.EqualTo(0.555f).Within(Tolerance), "fading out until the next box begins to show");
            var nextBegins = At(play, 1100);
            Assert.That(nextBegins.Select(v => v.BoxAlpha), Is.EqualTo(new[] { 0f, 0f, 0f }), "the 290 ms left are enough for the whole fade-in, which has just begun");
            Assert.That(nextBegins.Select(v => v.JudgmentShows), Is.EqualTo(new[] { true, false, false }), "the first judgment stays over the next box");
            Assert.That(At(play, 1200).Select(v => v.BoxAlpha), Is.EqualTo(new[] { 0f, 0.5f, 0f }).Within(Tolerance));

            Complete(play, 1310);
            var second = At(play, 1310);
            Assert.That(second.Select(v => v.JudgmentShows), Is.EqualTo(new[] { false, true, false }), "the second judgment replaces the first at once");
            Assert.That(At(play, 1399)[1].BoxAlpha, Is.GreaterThan(0f));
            var thirdBegins = At(play, 1400);
            Assert.That(thirdBegins.Select(v => v.BoxAlpha), Is.EqualTo(new[] { 0f, 0f, 0f }));
            Assert.That(thirdBegins.Select(v => v.JudgmentShows), Is.EqualTo(new[] { false, true, false }));

            Complete(play, 1610);
            Assert.That(At(play, 1620).Select(v => v.JudgmentShows), Is.EqualTo(new[] { false, false, true }));
        }

        // ---------------------------------------------------------------- the popup

        [Test]
        public void APopupLastsEightHundredRealMillisecondsWhateverThePlaybackRate()
        {
            var play = PlayOf((1000, 1300), (3000, 3300));

            Assert.That(At(play, 2499, rate: 1.5)[0].JudgmentShows, Is.True, "1200 chart ms from the judgment at 1300");
            Assert.That(At(play, 2501, rate: 1.5)[0].JudgmentShows, Is.False);
        }

        [Test]
        public void ASectionNobodyHasJudgedYetShowsNoPopup()
        {
            var play = PlayOf((1000, 3000));

            Assert.That(At(play, 2000)[0].JudgmentShows, Is.False);
        }

        // ---------------------------------------------------------------- what a popup is made of

        private static TypingProgress Judged(HitResult result, int? wpm) => new("ab", 2, result, 1000.0, wpm);

        [TestCase(HitResult.Marvelous, false, false, false, TestName = "AMarvelousWordIsHiddenByDefault")]
        [TestCase(HitResult.Marvelous, true, false, true, TestName = "AMarvelousWordShowsWithShowMarvelous")]
        [TestCase(HitResult.Marvelous, true, true, false, TestName = "AMarvelousWordIsHiddenByHidePerfectEvenWithShowMarvelous")]
        [TestCase(HitResult.Marvelous, false, true, false, TestName = "AMarvelousWordIsHiddenWhenBothSettingsHideIt")]
        [TestCase(HitResult.Perfect, false, false, true, TestName = "APerfectWordShowsByDefault")]
        [TestCase(HitResult.Perfect, true, true, false, TestName = "APerfectWordIsHiddenByHidePerfect")]
        [TestCase(HitResult.Good, true, true, true, TestName = "AGoodWordIsNeverHidden")]
        [TestCase(HitResult.Bad, false, true, true, TestName = "ABadWordIsNeverHidden")]
        [TestCase(HitResult.Miss, false, true, true, TestName = "AMissWordIsNeverHidden")]
        public void TheJudgmentWordFollowsTheSettingsAsANotesDoes(HitResult result, bool showMarvelous, bool hidePerfect, bool wordShows)
        {
            Assert.That(TypingFade.PopupParts(Judged(result, null), showMarvelous, hidePerfect).Word, Is.EqualTo(wordShows));
            Assert.That(TypingFade.PopupParts(Judged(result, 80), showMarvelous, hidePerfect).Word, Is.EqualTo(wordShows), "a speed changes nothing about the word");
        }

        [TestCase(HitResult.Marvelous, false, false)]
        [TestCase(HitResult.Marvelous, true, true)]
        [TestCase(HitResult.Perfect, true, true)]
        [TestCase(HitResult.Good, false, false)]
        public void TheSpeedLineShowsWheneverTheSectionHasOneWhateverTheSettings(HitResult result, bool showMarvelous, bool hidePerfect)
        {
            Assert.That(TypingFade.PopupParts(Judged(result, 101), showMarvelous, hidePerfect).Speed, Is.True);
            Assert.That(TypingFade.PopupParts(Judged(result, null), showMarvelous, hidePerfect).Speed, Is.False);
        }

        [Test]
        public void AHiddenWordLeavesTheSpeedLineAlone()
        {
            var parts = TypingFade.PopupParts(Judged(HitResult.Marvelous, 101), showMarvelous: true, hidePerfect: true);

            Assert.That(parts, Is.EqualTo(new TypingPopupParts(Word: false, Speed: true)));
            Assert.That(parts.IsEmpty, Is.False);
        }

        [Test]
        public void AHiddenWordWithNoSpeedLeavesNothing()
        {
            Assert.That(TypingFade.PopupParts(Judged(HitResult.Marvelous, null), showMarvelous: false, hidePerfect: false).IsEmpty, Is.True);
        }

        [Test]
        public void ASectionNotJudgedYetHasNoPopupParts()
        {
            Assert.That(TypingFade.PopupParts(TypingProgress.Empty, showMarvelous: true, hidePerfect: false).IsEmpty, Is.True);
        }

        // ---------------------------------------------------------------- the rules over many timelines

        // Sections of 300 ms with a gap between them; each is typed in full at an offset after its start, or never.
        private static IEnumerable<TestCaseData> Timelines()
        {
            foreach (double gap in new[] { 0.0, 50, 199, 200, 201, 400, 1500 })
            foreach (double fade in new[] { 0.0, 200, 1000 })
            foreach (double rate in new[] { 1.0, 1.5 })
            foreach (double typedAt in new[] { -1.0, 0, 10, 100, 150, 299 })
            {
                yield return new TestCaseData(gap, fade, rate, typedAt).SetName($"Gap{gap}Fade{fade}Rate{rate}TypedAt{typedAt}");
            }
        }

        [TestCaseSource(nameof(Timelines))]
        public void AtMostOneBoxAndOnePopupShowAtAnyMomentAndAnOpenSectionIsAlwaysWhole(double gap, double fade, double rate, double typedAt)
        {
            double Start(int i) => 1000 + i * (300 + gap);
            var play = PlayOf((Start(0), Start(0) + 300), (Start(1), Start(1) + 300), (Start(2), Start(2) + 300));

            for (double time = 500; time < Start(2) + 3000; time++)
            {
                for (int i = 0; i < 3; i++)
                {
                    if (typedAt >= 0 && time == Start(i) + typedAt) Complete(play, time);
                }
                var seen = At(play, time, fade, rate);

                // Failures are raised by hand: an assertion per section per millisecond over every timeline would take minutes.
                if (seen.Count(v => v.BoxAlpha > 0f) > 1) Assert.Fail($"{time} ms: two boxes: {string.Join(", ", seen)}");
                if (seen.Count(v => v.JudgmentShows) > 1) Assert.Fail($"{time} ms: two popups: {string.Join(", ", seen)}");
                for (int i = 0; i < 3; i++)
                {
                    // A judgment shows for its full time unless a newer one has come.
                    var judged = play.Sections[i].Progress;
                    bool newer = Enumerable.Range(i + 1, 2 - i).Any(j => play.Sections[j].Progress.IsJudged && play.Sections[j].Progress.JudgedAtMs <= time);
                    bool popup = judged.IsJudged && judged.JudgedAtMs <= time && time <= judged.JudgedAtMs + 800.0 * rate && !newer;
                    if (seen[i].JudgmentShows != popup) Assert.Fail($"{time} ms: section {i} popup is {seen[i].JudgmentShows}, expected {popup}");
                    if (seen[i].BoxAlpha is < 0f or > 1f) Assert.Fail($"{time} ms, section {i}: opacity {seen[i].BoxAlpha}");
                    var progress = play.Sections[i].Progress;
                    bool open = !progress.IsJudged && time >= Start(i) && time < Start(i) + 300;
                    if (open && seen[i].BoxAlpha != 1f) Assert.Fail($"{time} ms: section {i} is open but shows at {seen[i].BoxAlpha}");
                    if (time < Start(i) - fade - 1 && !seen[i].IsHidden) Assert.Fail($"{time} ms: section {i} shows long before it starts");
                }
            }
        }
    }
}
