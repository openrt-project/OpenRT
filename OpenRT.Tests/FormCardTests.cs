using OpenRT.Configuration;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;

namespace OpenRT.Tests
{
    /// <summary>The form on one panel, drawn by the real renderer: how its rows make room and how its parts look.</summary>
    [TestFixture]
    public class FormCardTests
    {
        private const float Width = 560f;

        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            UiPainter.Audit = null;
            canvas?.Dispose();
            canvas = null;
        }

        private delegate void Draws(UiPainter p);

        private static IReadOnlyList<UiTextRecord> Draw(Draws draw)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Dark });
            var chart = UiCapture.BuildVsrgSampleCharts()[0];
            var (_, texts) = canvas.DrawAndRecord("form-card", r => draw(new UiPainter(r, theme(chart), canvas.Images)));
            return texts;
        }

        [Test]
        public void ALinkThatHasNoRoomBesideTheSwitchGoesBelowIt()
        {
            var lines = new FormLines();
            (RectangleF Switch, RectangleF Link) Row(string label, string link)
            {
                RectangleF first = default, second = default;
                Draw(p => new FormCard(p, lines, 0f, 0f, Width, draws: true).SwitchAndLink(label, true, true, link, true, out first, out second));
                return (first, second);
            }

            var shortWords = Row("Stay signed in", "Forgot your password?");
            var longWords = Row("Keep me signed in on this computer until I say otherwise",
                "I cannot remember the password of my account any more");

            Assert.Multiple(() =>
            {
                Assert.That(shortWords.Link.Y, Is.EqualTo(shortWords.Switch.Y));
                Assert.That(shortWords.Link.Right, Is.EqualTo(Width - FormCard.Padding));
                Assert.That(longWords.Link.Y, Is.GreaterThanOrEqualTo(longWords.Switch.Bottom), "no overlap");
                Assert.That(longWords.Link.X, Is.EqualTo(longWords.Switch.X));
                Assert.That(longWords.Switch.Right, Is.LessThanOrEqualTo(Width - FormCard.Padding));
                Assert.That(longWords.Link.Right, Is.LessThanOrEqualTo(Width - FormCard.Padding));
            });
        }

        [Test]
        public void TheLinesOfWordsAreKeptForTheirWeightAndTheirRoom()
        {
            const string Words = "Wrong account name or password. Check both and try again.";
            var lines = new FormLines();
            Draw(p =>
            {
                float regular = p.Measure(Words, 15f, FontFace.Text, FontWeight.Regular);
                float bold = p.Measure(Words, 15f, FontFace.Text, FontWeight.Bold);
                Assert.That(bold, Is.GreaterThan(regular + 2f));
                float room = (regular + bold) / 2f;

                Assert.That(lines.Of(p, Words, 15f, FontWeight.Regular, room), Has.Count.EqualTo(1));
                Assert.That(lines.Of(p, Words, 15f, FontWeight.Bold, room), Has.Count.EqualTo(2), "the lines of the lighter weight were used");
                Assert.That(lines.Of(p, Words, 15f, FontWeight.Bold, bold + 1f), Has.Count.EqualTo(1), "the lines of the narrower room were used");
            });
        }

        [Test]
        public void APrimaryButtonSaysThatItTakesNothingAndThatItLeadsOutside()
        {
            var lines = new FormLines();
            UiTextRecord Primary(bool outside, bool enabled)
            {
                var texts = Draw(p => new FormCard(p, lines, 0f, 0f, Width, draws: true)
                    .Buttons(new FormButton("Open", Primary: true, Outside: outside, Enabled: enabled), new FormButton("Other"), out _, out _));
                return texts.Single(t => t.Text == "Open");
            }

            var plain = Primary(outside: false, enabled: true);
            var outside = Primary(outside: true, enabled: true);
            var resting = Primary(outside: false, enabled: false);

            Assert.Multiple(() =>
            {
                Assert.That(outside.Box.X, Is.LessThan(plain.Box.X), "no room was made for the arrow");
                Assert.That(resting.Colour, Is.Not.EqualTo(plain.Colour), "a button that takes nothing looks like one that does");
            });
        }
    }
}
