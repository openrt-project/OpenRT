using System.Globalization;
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

        [TestCase("en-US", -240, "8:00 PM")]
        [TestCase("en-US", 0, "12:00 AM")]
        [TestCase("de-DE", 60, "01:00")]
        [TestCase("es-ES", 60, "1:00")]
        [TestCase("ja-JP", 540, "9:00")]
        [TestCase("ko-KR", 540, "9:00 AM")]
        [TestCase("en-IN", 330, "5:30 AM")]
        public void ATimeOfDayFollowsTheZoneAndTheHoursOfTheSystem(string system, int minutes, string expected)
        {
            var zone = TimeZoneInfo.CreateCustomTimeZone("invented", TimeSpan.FromMinutes(minutes), "invented", "invented");
            var midnight = new DateTimeOffset(2027, 3, 2, 0, 0, 0, TimeSpan.Zero);

            Assert.That(TextNames.TimeOfDay(midnight, zone, CultureInfo.GetCultureInfo(system)), Is.EqualTo(expected));
        }

        [TestCase(null, "de_DE.UTF-8", "en_US.UTF-8", "de-DE")]
        [TestCase("fr_FR.UTF-8", "de_DE.UTF-8", "en_US.UTF-8", "fr-FR")]
        [TestCase("", "", "de_DE", "de-DE", Description = "an empty one is no setting")]
        [TestCase(null, "sr_RS@latin", null, "sr-RS")]
        [TestCase(null, "C", "en_US.UTF-8", "", Description = "24 hours")]
        [TestCase(null, null, null, "ja-JP")]
        [TestCase(null, "not a culture!", null, "ja-JP")]
        [TestCase(null, ".UTF-8", "de_DE", "ja-JP", Description = "no name before the dot")]
        [TestCase(null, "@euro", "de_DE", "ja-JP")]
        [TestCase(null, "xx_YY.UTF-8", "de_DE", "ja-JP", Description = "well formed, and no culture")]
        [TestCase(null, "en_DK.UTF-8", null, "en-DK", Description = "English with 24 hours")]
        [TestCase(null, "zh_TW.UTF-8", null, "zh-TW", Description = "another name of a culture")]
        public void TheTimesOfALinuxSystemHaveASettingOfTheirOwn(string? all, string? time, string? lang, string expected)
        {
            string? Variable(string name) => name switch { "LC_ALL" => all, "LC_TIME" => time, "LANG" => lang, _ => null };

            Assert.That(TimeCulture.OfVariables(Variable, CultureInfo.GetCultureInfo("ja-JP")).Name, Is.EqualTo(expected));
        }
    }
}
