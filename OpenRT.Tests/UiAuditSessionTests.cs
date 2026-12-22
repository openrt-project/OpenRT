using Newtonsoft.Json.Linq;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class UiAuditSessionTests
    {
        private string folder = null!;

        [SetUp]
        public void MakeFolder() => folder = Path.Combine(Path.GetTempPath(), "openrt-audit-" + Guid.NewGuid().ToString("N"));

        [TearDown]
        public void RemoveFolder()
        {
            UiPainter.Audit = null;
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }

        [Test]
        public void TheReportListsShotsInTheOrderTheyWereTaken()
        {
            var session = UiAuditSession.TryStart(folder)!;

            foreach (string shot in new[] { "09-a", "10-b", "99-c", "100-d", "101-e" })
            {
                session.BeginFrame();
                session.EndFrame(shot);
            }
            session.Write();

            var json = JObject.Parse(File.ReadAllText(Path.Combine(folder, UiAuditSession.JsonFile)));
            Assert.That(json["shots"]!.Select(s => s["shot"]!.Value<string>()), Is.EqualTo(new[] { "09-a", "10-b", "99-c", "100-d", "101-e" }));
        }

        [Test]
        public void RecordingStopsWhenTheFrameEnds()
        {
            var session = UiAuditSession.TryStart(folder)!;

            session.BeginFrame();
            Assert.That(UiPainter.Audit, Is.Not.Null);
            session.EndFrame("01-a");

            Assert.That(UiPainter.Audit, Is.Null);
        }

        [Test]
        public void AnErrorInTheAuditNeverEscapesAndSwitchesTheAuditOff()
        {
            // Rules that skipped validation: the cut-text audit throws when it runs.
            var broken = UiAuditRules.Default with { CutText = null! };
            var session = UiAuditSession.Create(folder, broken);

            session.BeginFrame();
            Assert.DoesNotThrow(() => session.EndFrame("01-a"));

            Assert.That(session.Disabled, Is.True);
            Assert.That(UiPainter.Audit, Is.Null);
            session.BeginFrame();
            Assert.That(UiPainter.Audit, Is.Null, "a disabled audit records nothing more");
            Assert.DoesNotThrow(() => session.EndFrame("02-b"));
            Assert.DoesNotThrow(() => session.Write());
            Assert.That(File.Exists(Path.Combine(folder, UiAuditSession.JsonFile)), Is.False);
        }

        [Test]
        public void BothReportFilesAreWrittenIntoTheFolder()
        {
            var session = UiAuditSession.TryStart(folder)!;
            session.BeginFrame();
            session.EndFrame("01-a");

            session.Write();

            Assert.That(File.Exists(Path.Combine(folder, UiAuditSession.JsonFile)), Is.True);
            Assert.That(File.ReadAllText(Path.Combine(folder, UiAuditSession.HtmlFile)), Does.Contain("id=\"shot-01-a\""));
        }
    }
}
