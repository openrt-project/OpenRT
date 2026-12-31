using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using OpenRT.Formats;
using OpenRT.Snapshots;

namespace OpenRT.Tests.Formats
{
    /// <summary>
    /// Holds the game to the examples of <see cref="NotesIdentity"/> that are checked in for other programs, and the
    /// examples to the game.
    /// </summary>
    [TestFixture]
    public class NotesIdentityExampleTests
    {
        private const string Renew = "dotnet test OpenRT.slnx --filter Name=RenewTheNotesIdentityExamples";
        private const string Draft = "draft";

        [Test]
        public void TheExamplesOfThisVersionAreTheOnesTheGameGives()
        {
            string file = NotesIdentityExamples.FileOf(NotesIdentity.Version);

            Assert.That(File.Exists(file), Is.True, $"There are no examples of {NotesIdentity.Version}. Write them: {Renew}");
            Assert.That(File.ReadAllText(file), Is.EqualTo(NotesIdentityExamples.ToJson(NotesIdentityExamples.All)),
                $"Another program would no longer agree with the game. A version with a date never changes: set a new one. A draft may: {Renew}");
        }

        [Test]
        public void TheChartInTheFileGivesWhatStandsBesideIt()
        {
            var read = NotesIdentityExamples.FromJson(File.ReadAllText(NotesIdentityExamples.FileOf(NotesIdentity.Version))).ToList();

            Assert.That(read, Has.Count.EqualTo(NotesIdentityExamples.All.Length));
            Assert.Multiple(() =>
            {
                foreach (var (name, chart, outcome) in read)
                    Assert.That(NotesIdentityExamples.OutcomeOf(chart), Is.EqualTo(outcome), name);
            });
        }

        [Test]
        public void ADraftIsGoneOnceTheVersionHasADate()
        {
            bool isDraft = NotesIdentity.Version == Draft;
            bool isDate = Regex.IsMatch(NotesIdentity.Version, @"\A[0-9]{4}-[0-9]{2}-[0-9]{2}(\.([2-9]|[1-9][0-9]+))?\z")
                && DateOnly.TryParseExact(NotesIdentity.Version[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

            Assert.That(isDraft || isDate, Is.True, NotesIdentity.Version);
            Assert.That(Directory.Exists(NotesIdentityExamples.FolderOf(Draft)), Is.EqualTo(isDraft), Renew);
        }

        [Test]
        public void ThePageOfTheIdentityIsAboutThisVersion()
        {
            string page = File.ReadAllText(Path.Combine(SourceCheckout.FindRoot(AppContext.BaseDirectory)!, "docs", "formats", "notes-identity.md"));

            Assert.That(page, Does.Contain($"It is version `{NotesIdentity.Version}`"));
            Assert.That(page, Does.Contain($"openrt notes {NotesIdentity.Version}\n"));
            Assert.That(page, Does.Contain($"(../../OpenRT.Tests/Fixtures/NotesIdentity/{NotesIdentity.Version}/examples.json)"));
        }

        [Test, Explicit("Writes the examples of this version into the source tree")]
        public void RenewTheNotesIdentityExamples()
        {
            string file = NotesIdentityExamples.FileOf(NotesIdentity.Version);
            Assert.That(NotesIdentity.Version != Draft && File.Exists(file), Is.False,
                $"The examples of {NotesIdentity.Version} never change. Set a new version.");

            string draft = NotesIdentityExamples.FolderOf(Draft);
            if (NotesIdentity.Version != Draft && Directory.Exists(draft)) Directory.Delete(draft, recursive: true);

            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, NotesIdentityExamples.ToJson(NotesIdentityExamples.All), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
    }
}
