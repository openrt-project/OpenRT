using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using OpenRT.Localization;
using OpenRT.TextGenerator;

namespace OpenRT.Tests.Localization
{
    /// <summary>The generator's refusals and the commands for whoever writes the words.</summary>
    [TestFixture]
    public class TextToolTests
    {
        private const string Note = "/// <summary>\n/// Where: a\n/// Means: b\n/// Room: c\n/// </summary>\n";

        private static string Screen(string methods) =>
            "namespace OpenRT.Localization { public sealed class TextPartAttribute : System.Attribute " +
            "{ public TextPartAttribute(string of, string part) { } } }\n" +
            "namespace OpenRT { public static partial class Texts { public static partial class SongSelect {\n" + methods + "\n} } }";

        private static string[] Generate(string methods, string? english, bool release)
        {
            var compilation = CSharpCompilation.Create("texts",
                new[] { CSharpSyntaxTree.ParseText(Screen(methods)) },
                new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var files = english == null
                ? Array.Empty<AdditionalText>()
                : new AdditionalText[] { new EnglishFile(Path.Combine("Texts", "en", "song-select.ftl"), english) };
            var driver = CSharpGeneratorDriver.Create(
                new[] { new global::OpenRT.TextGenerator.TextGenerator().AsSourceGenerator() },
                files,
                optionsProvider: new Properties(release));
            var result = driver.RunGenerators(compilation).GetRunResult();
            written = string.Concat(result.GeneratedTrees.Select(tree => tree.ToString()));
            return result.Diagnostics
                .Select(d => $"{d.Id} {d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}").ToArray();
        }

        // The code the last Generate wrote.
        private static string written = "";

        private const string TwoTexts =
            Note + "public static partial string PlaySong();\n" +
            Note + "[OpenRT.Localization.TextPart(nameof(PlaySong), \"tip\")]\npublic static partial string PlaySongTip();\n";

        [Test]
        public void AReleaseFailsWhileAnEnglishTextIsOpen()
        {
            Assert.Multiple(() =>
            {
                Assert.That(Generate(TwoTexts, null, release: true), Has.Length.EqualTo(2));
                Assert.That(Generate(TwoTexts, "song-select-play-song = Words\n", release: true),
                    Is.EqualTo(new[] { "ORT003 The text 'song-select-play-song.tip' has no words in Resources/Texts/en/song-select.ftl, and a release needs all English texts" }));
                Assert.That(Generate(TwoTexts, "song-select-play-song =\n    .tip = More words\n", release: true),
                    Has.Length.EqualTo(1).And.Some.Contains("'song-select-play-song' has no words"));
                Assert.That(Generate(TwoTexts, "song-select-play-song = Words\n    .tip = More words\n", release: true), Is.Empty);
                Assert.That(Generate(TwoTexts, "song-select-play-song =\n    Words\n    .tip =\n        More words\n", release: true), Is.Empty);
            });
        }

        [Test]
        public void ADevelopmentBuildDoesNotCare() => Assert.That(Generate(TwoTexts, null, release: false), Is.Empty);

        [Test]
        public void TheDownloadsAskForAllTexts() =>
            Assert.That(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "portable.props")),
                Does.Contain("<RequireAllTexts>true</RequireAllTexts>"));

        [TestCase("public static partial string PlaySong();", "ORT001")]
        [TestCase(Note + "public static partial string PlaySong(double rating);", "ORT002")]
        [TestCase(Note + "public static partial string PlaySong();\n" + Note + "public static partial string PlaySong(int times);", "ORT002")]
        public void ADeclarationThatCannotBeATextIsRefused(string methods, string id) =>
            Assert.That(Generate(methods, null, release: false), Has.Some.StartsWith(id));

        [Test]
        public void ANoteThatIsNotXmlIsSaidSo() =>
            Assert.That(Generate("/// <summary>Where: a & b</summary>\npublic static partial string PlaySong();", null, release: false),
                Has.Some.StartsWith("ORT001").And.Contains("valid XML (write & as &amp;)"));

        [Test]
        public void ANoteKeepsTheNamesItsTagsPointAt()
        {
            var diagnostics = Generate(
                "/// <summary>\n/// Where: under <see cref=\"PlaySong\"/>, <c>here</c>\n/// Means: b\n/// Room: c\n/// </summary>\n" +
                "public static partial string PlaySong();", null, release: false);

            Assert.That(diagnostics, Is.Empty);
            Assert.That(written, Does.Contain("Where: under PlaySong, here"));
        }

        [Test]
        public void TheNotesCommandChangesOnlyTheNotes()
        {
            var texts = new[]
            {
                new TextEntry("settings", "settings-menu-rail", null, "menu rail", [], "Where: here\nMeans: this\nRoom: little"),
                new TextEntry("settings", "settings-menu-rail", "description", "menu rail description", [], "Where: below\nMeans: that\nRoom: free"),
                new TextEntry("settings", "settings-volume", null, "volume", [("level", "such as 40")], "Where: there\nMeans: loud\nRoom: 3")
            };
            const string Before = "## Sound\r\n\r\n# Where: stale\r\nsettings-volume = { $level }\r\n\r\n" +
                "settings-menu-rail = Rail\r\n    .description = About it\r\n\r\nsettings-other = Kept\r\n";
            const string After = "## Sound\r\n\r\n# Where: there\r\n# Means: loud\r\n# Room: 3\r\n# $level: such as 40\r\nsettings-volume = { $level }\r\n\r\n" +
                "# Where: here\r\n# Means: this\r\n# Room: little\r\n# .description\r\n# Where: below\r\n# Means: that\r\n# Room: free\r\n" +
                "settings-menu-rail = Rail\r\n    .description = About it\r\n\r\nsettings-other = Kept\r\n";

            string applied = TextNotes.Apply(Before, texts);

            Assert.That(applied, Is.EqualTo(After));
            Assert.That(TextNotes.Apply(applied, texts), Is.EqualTo(After));
        }

        [Test]
        public void TheCommandsWorkOnTheFilesOfTheCheckout()
        {
            using var checkout = new TextFolder();
            File.WriteAllText(Path.Combine(checkout.Path, "OpenRT.slnx"), "<Solution />");
            string english = Path.Combine(checkout.Path, "OpenRT", "Resources", "Texts", "en");
            Directory.CreateDirectory(english);
            File.WriteAllText(Path.Combine(english, "common.ftl"), "common-song-title = Words\n", new UTF8Encoding(false));
            var log = new List<string>();

            int listed = TextCommand.Run([TextCommand.ListFlag], checkout.Path, log.Add);
            int noted = TextCommand.Run([TextCommand.NotesFlag], checkout.Path, log.Add);

            Assert.Multiple(() =>
            {
                Assert.That(listed, Is.EqualTo(TextCommand.ExitOpenTexts));
                Assert.That(log, Has.Member("common-song-count   (common.ftl)").And.Member("  Values: $songs (such as 1 or 312)")
                    .And.Member("  Means: a number of songs"));
                Assert.That(log, Has.None.StartsWith("common-song-title "));
                Assert.That(noted, Is.Zero);
                Assert.That(File.ReadAllText(Path.Combine(english, "common.ftl")), Does.StartWith("# Where: sort button")
                    .And.EndsWith("\ncommon-song-title = Words\n"));
                Assert.That(TextCommand.Run([TextCommand.ListFlag, "more"], checkout.Path, log.Add), Is.EqualTo(TextCommand.ExitUsage));
            });
        }

        private sealed class EnglishFile(string path, string content) : AdditionalText
        {
            public override string Path => path;

            public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(content, Encoding.UTF8);
        }

        private sealed class Properties(bool release) : AnalyzerConfigOptionsProvider
        {
            public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(release);

            public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

            public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;

            private sealed class Options(bool release) : AnalyzerConfigOptions
            {
                public override bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? value)
                {
                    value = release && key == "build_property.RequireAllTexts" ? "true" : null;
                    return value != null;
                }
            }
        }
    }
}
