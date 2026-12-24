using System.Text;
using OpenRT.Localization;
using OpenRT.Snapshots;

namespace OpenRT.Tests.Localization
{
    /// <summary>
    /// The text files of the source tree against the texts the code declares. Each rule is also tried on files made to break
    /// it, so that a rule which stopped looking would fail.
    /// </summary>
    [TestFixture]
    public class TextFilesTests
    {
        internal static string Folder => Path.Combine(SourceCheckout.FindRoot(AppContext.BaseDirectory)
            ?? throw new DirectoryNotFoundException("The tests run from a source checkout."), "OpenRT", "Resources", "Texts");

        private static IEnumerable<string> Languages(string folder) =>
            Directory.GetDirectories(folder).Select(d => Path.GetFileName(d));

        private static List<string> Mistakes(string folder) =>
            Languages(folder).SelectMany(language => FluentFiles.Read(folder, language).Mistakes).ToList();

        private static List<string> Unused(string folder)
        {
            var declared = TextCatalog.All.Select(t => (t.Screen, t.Key, t.Part)).ToHashSet();
            return Languages(folder)
                .SelectMany(language => FluentFiles.Read(folder, language).Texts.Select(t => (language, Text: t)))
                .Where(x => !declared.Contains((x.Text.Screen, x.Text.Key, x.Text.Part)))
                .Select(x => $"{x.language}/{x.Text.Screen}.ftl: {x.Text.Key} {x.Text.Part}".TrimEnd())
                .ToList();
        }

        // English uses every value the code passes; another language may leave one out.
        private static List<string> WrongValues(string folder)
        {
            var declared = TextCatalog.All.ToDictionary(t => (t.Key, t.Part));
            var wrong = new List<string>();
            foreach (string language in Languages(folder))
            {
                foreach (var text in FluentFiles.Read(folder, language).Texts)
                {
                    if (!declared.TryGetValue((text.Key, text.Part), out var entry)) continue;
                    var passed = entry.Values.Select(v => v.Name).ToHashSet();
                    bool fits = language == TextSet.English ? passed.SetEquals(text.Variables) : text.Variables.All(passed.Contains);
                    if (!fits)
                        wrong.Add($"{language}: {entry.FullKey} asks for [{string.Join(", ", text.Variables.Order())}], " +
                                  $"the code passes [{string.Join(", ", passed.Order())}]");
                }
            }
            return wrong;
        }

        private static List<string> StaleNotes(string folder) =>
            Directory.GetFiles(Path.Combine(folder, TextSet.English), "*.ftl")
                .Where(path =>
                {
                    string content = File.ReadAllText(path, Encoding.UTF8);
                    string screen = Path.GetFileNameWithoutExtension(path);
                    return TextNotes.Apply(content, TextCatalog.All.Where(t => t.Screen == screen)) != content;
                })
                .Select(path => Path.GetFileName(path))
                .ToList();

        [Test]
        public void EveryFileReadsWithoutMistakes() => Assert.That(Mistakes(Folder), Is.Empty);

        [Test]
        public void EveryEntryIsUsedByTheCode() =>
            Assert.That(Unused(Folder), Is.Empty, "No method in OpenRT/Texts has these entries. Remove them or declare the text.");

        // The mark stands for a text without words: the hint looks for it, and the check for cut texts lets it pass.
        [Test]
        public void NoEnglishWordsHoldTheOpenMark() =>
            Assert.That(Directory.GetFiles(Path.Combine(Folder, TextSet.English), "*.ftl")
                .SelectMany(file => File.ReadLines(file)
                    .Where(line => !line.StartsWith('#') && line.Contains(TextSet.OpenMark))), Is.Empty);

        [Test]
        public void TheValuesInTheFilesAreThoseTheCodePasses() => Assert.That(WrongValues(Folder), Is.Empty);

        [Test]
        public void TheNotesInTheEnglishFilesAreThoseOfTheCode() =>
            Assert.That(StaleNotes(Folder), Is.Empty, $"Run: OpenRT {TextCommand.NotesFlag}");

        [Test]
        public void EveryNoteSaysWhereMeansAndRoom()
        {
            foreach (var text in TextCatalog.All)
            {
                var lines = text.Note.Split('\n');
                Assert.That(lines.Select(line => line.Split(':')[0]), Is.EqualTo(new[] { "Where", "Means", "Room" }), text.FullKey);
                Assert.That(text.Values.Select(v => v.Note), Has.None.Empty, $"{text.FullKey}: say what each value can look like");
            }
        }

        [Test]
        public void TheRulesFindWhatTheyLookFor()
        {
            using var folder = new TextFolder();
            folder.Write("en", "common",
                "# Where: an older note\ncommon-song-title = A\n\n" +
                "common-song-count = { $count }\n\n" +
                "common-nothing-uses-this = B\n\n" +
                "common-song-artist = { $broken\n");
            folder.Write("de", "common", "common-speed-factor = { $pace }\n");
            folder.Write("de", "music", "music-songs-total-hours = { $songs }\ncommon-song-length = C\n");

            Assert.Multiple(() =>
            {
                Assert.That(Mistakes(folder.Path), Has.Some.Contains("ERR_TEXTS_FILE_INVALID").And.Contains("common.ftl"));
                Assert.That(Unused(folder.Path), Is.EquivalentTo(new[]
                    { "en/common.ftl: common-nothing-uses-this", "de/music.ftl: common-song-length" }));
                Assert.That(WrongValues(folder.Path), Has.Count.EqualTo(2)
                    .And.Some.Contains("en: common-song-count asks for [count], the code passes [songs]")
                    .And.Some.Contains("de: common-speed-factor"));
                Assert.That(StaleNotes(folder.Path), Is.EqualTo(new[] { "common.ftl" }));
            });
        }
    }

    /// <summary>A folder of text files of a test's own, removed afterwards.</summary>
    internal sealed class TextFolder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("openrt-texts-").FullName;

        public void Write(string language, string screen, string content)
        {
            string directory = System.IO.Path.Combine(Path, language);
            Directory.CreateDirectory(directory);
            File.WriteAllText(System.IO.Path.Combine(directory, $"{screen}.ftl"), content, new UTF8Encoding(false));
        }

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
