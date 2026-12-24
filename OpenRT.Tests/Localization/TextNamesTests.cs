using OpenRT.Beatmaps;
using OpenRT.Localization;
using OpenRT.Rating;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Localization
{
    [TestFixture]
    public class TextNamesTests
    {
        [Test]
        public void AModeIsNamedByItsKeys() =>
            Assert.That(
                new[] { KeymodeKey.Typing, KeymodeKey.Vsrg(4), KeymodeKey.Vsrg(8, 1UL) }.Select(TextNames.Mode),
                Is.EqualTo(new[] { Texts.Common.TypingMode(), Texts.Common.ModeKeys(4), Texts.Common.ModeKeysScratch(7, 1) }));

        [Test]
        public void AModeTheGameDoesNotKnowKeepsItsOwnLabel()
        {
            var unknown = new KeymodeKey((GameMode)9, 5);

            Assert.That(TextNames.Mode(unknown), Is.EqualTo(unknown.Label));
        }

        [Test]
        public void ARulesetsModeIsOneOfTheGroupsOrEveryMode() =>
            Assert.That(
                new GameMode?[] { GameMode.Typing, GameMode.Vsrg, null, (GameMode)9 }.Select(TextNames.TargetMode),
                Is.EqualTo(new[]
                {
                    Texts.Common.TypingMode(), Texts.Common.LaneMode(), Texts.Rulesets.ModeTargetAny(), Texts.Rulesets.ModeTargetAny()
                }));

        [Test]
        public void AGradeOfAPlayersOwnRulesetKeepsItsName() =>
            Assert.That(new[] { "SS", "F", "AAAA", "Platinum" }.Select(TextNames.Grade), Is.EqualTo(new[]
                { Texts.Common.GradeFirst(), Texts.Common.GradeFailed(), Texts.Common.GradeThreeAboveThird(), "Platinum" }));

        [Test]
        public void APatternHasOneNameByIdAndByTheNameOfItsBar()
        {
            foreach (var id in Enum.GetValues<SkillsetId>())
                Assert.That(TextNames.Pattern(ProfileSkillsetLabels.Normalize(id.ToString())), Is.EqualTo(TextNames.Pattern(id)), $"{id}");
            Assert.That(TextNames.Pattern("Rolls"), Is.EqualTo("Rolls"));
        }

        [Test]
        public void DatesAreWrittenWithEnglishMonths() =>
            Assert.That(
                (TextNames.MonthAndYear(new DateTime(2026, 3, 5)), TextNames.MonthAndDay(new DateOnly(2026, 3, 5)),
                    TextNames.FullDate(new DateOnly(2026, 3, 5))),
                Is.EqualTo(("March 2026", "Mar 5", "Mar 5, 2026")));
    }
}
