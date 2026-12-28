using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using OpenRT.Snapshots;

namespace OpenRT.Tests
{
    /// <summary>
    /// Every download carries Packaging/THIRD-PARTY-NOTICES.txt. These tests hold it to what the game is built from: the packages
    /// in OpenRT.deps.json, the packages OpenRT.csproj takes files from by hand, and the fonts. Versions are not compared, so
    /// that an update does not fail by itself. The package that brings FFmpeg is the exception, because its notice must link
    /// the source of exactly the version in it.
    /// </summary>
    [TestFixture]
    public class ThirdPartyNoticesTests
    {
        private const string OsuNativeLibraries = "ppy.osu.Framework.NativeLibs";
        private const string FontLicenses = "OFL-";

        private static readonly string[] SkiaLibraries =
            ["SkiaSharp.NativeAssets.Linux", "SkiaSharp.NativeAssets.Win32", "SkiaSharp.NativeAssets.macOS"];

        /// <summary>Libraries of other authors that arrive inside a package, whose own license does not cover them.</summary>
        private static readonly (string Title, string[] Packages)[] Inside =
        [
            ("BASS", [OsuNativeLibraries]),
            ("BASS_FX", [OsuNativeLibraries]),
            ("libogg and libvorbis", [OsuNativeLibraries]),
            ("FFmpeg", [OsuNativeLibraries]),
            ("Skia", SkiaLibraries),
            ("Realm Core", ["Realm"]),
            ("OpenSSL", ["Realm"]),
            ("SQLite", ["SQLitePCLRaw.lib.e_sqlite3"]),
            ("SDL", ["Ultz.Native.SDL", "Veldrid.SDL2"])
        ];

        [Test]
        public void EveryPackageInADownloadHasANotice()
        {
            Assert.That(UsedPackages().Except(NamedPackages()), Is.Empty,
                "Add each to OpenRT/Packaging/THIRD-PARTY-NOTICES.txt, with the license text from the package or its project.");
        }

        [Test]
        public void NoNoticeIsForAPackageThatIsGone()
        {
            Assert.That(NamedPackages().Except(UsedPackages()), Is.Empty,
                "The game no longer uses these. Take them out of OpenRT/Packaging/THIRD-PARTY-NOTICES.txt.");
        }

        [Test]
        public void LibrariesInsideAPackageHaveSectionsOfTheirOwn()
        {
            List<Section> sections = Sections();

            Assert.That(sections.Select(s => s.Title), Has.Some.EqualTo(".NET runtime"), "the downloads bring the runtime");
            foreach ((string title, string[] packages) in Inside)
            {
                Section? section = sections.SingleOrDefault(s => s.Title == title);
                Assert.That(section, Is.Not.Null, $"{title} has no section");
                Assert.That(section!.Packages, Is.EquivalentTo(packages), $"the packages that bring {title}");
            }
        }

        [Test]
        public void EveryLibraryOfTheOsuPackageIsNamed()
        {
            List<Section> sections = Sections().Where(s => s.Packages.Contains(OsuNativeLibraries)).ToList();
            string ffmpeg = sections.Single(s => s.Title == "FFmpeg").Text;
            List<string> files = NativeFiles(OsuNativeLibraries);

            Assert.That(files, Has.Some.Contains("bass").And.Some.Contains("avcodec"), "the list of files is read");
            Assert.That(Sections().Single(s => s.Title == OsuNativeLibraries).Fields["Version"], Is.EqualTo(VersionOf(OsuNativeLibraries)),
                "The package changed. Check FFmpeg's version, source and build scripts, then update both sections.");
            foreach (string file in files)
            {
                string name = Regex.Match(file, "^(?:lib)?([a-z_]+)").Groups[1].Value;
                if (Regex.IsMatch(name, "^(avcodec|avdevice|avfilter|avformat|avutil|postproc|swresample|swscale)$"))
                    Assert.That(ffmpeg, Does.Contain(file), "Check the FFmpeg section: version, source link, build scripts and file names.");
                else
                    Assert.That(sections.Any(s => Regex.IsMatch(s.Text, $@"\b{name}\b", RegexOptions.IgnoreCase)), Is.True,
                        $"No section of {OsuNativeLibraries} names {name} ({file}). Add its license.");
            }
        }

        [Test]
        public void EverySectionIsComplete()
        {
            List<Section> sections = Sections();

            Assert.That(sections.Select(s => s.Title), Is.Unique);
            foreach (Section section in sections)
            {
                Assert.That(section.Fields, Does.ContainKey("Version").And.ContainKey("License").And.ContainKey("Project"), section.Title);
                Assert.That(section.Fields["Project"], Does.StartWith("https://"), section.Title);
                Assert.That(section.Text, Is.Not.Empty, section.Title);
            }
        }

        [Test]
        public void EveryFontHasItsLicenseBesideItAndASection()
        {
            string folder = Path.Combine(Root(), "OpenRT", "Resources", "Fonts");
            List<string> licenses = Directory.GetFiles(folder, $"{FontLicenses}*.txt").Select(f => Path.GetFileName(f)).ToList();

            foreach (string font in Directory.GetFiles(folder, "*.ttf").Select(f => Path.GetFileName(f)))
            {
                Assert.That(licenses.Any(l => font.StartsWith(Path.GetFileNameWithoutExtension(l)[FontLicenses.Length..], StringComparison.Ordinal)),
                    Is.True, $"{font} has no license file");
            }

            // A section without packages is a font's, so one for anything else that is gone or made up fails here.
            List<Section> fonts = Sections().Where(s => s.Packages.Length == 0).ToList();
            Assert.That(fonts.Select(s => licenses.SingleOrDefault(l => s.Text.Contains($"Resources/Fonts/{l}", StringComparison.Ordinal))),
                Is.EquivalentTo(licenses), "one section for each font license, and no other section without packages");
        }

        private sealed record Section(string Title, Dictionary<string, string> Fields, string Text)
        {
            public string[] Packages => Fields.TryGetValue("Packages", out string? names) ? names.Split(", ") : [];
        }

        private static string Root() => SourceCheckout.FindRoot(AppContext.BaseDirectory)
            ?? throw new DirectoryNotFoundException("The tests run from a source checkout.");

        /// <summary>A section is a title between two lines of equals signs, then "Name: value" lines, then the notice.</summary>
        private static List<Section> Sections()
        {
            string[] lines = File.ReadAllLines(Path.Combine(Root(), "OpenRT", "Packaging", "THIRD-PARTY-NOTICES.txt"));
            string rule = new('=', 80);
            List<int> starts = Enumerable.Range(0, lines.Length - 2).Where(i => lines[i] == rule && lines[i + 2] == rule).ToList();
            var sections = new List<Section>();
            for (int n = 0; n < starts.Count; n++)
            {
                int end = n + 1 < starts.Count ? starts[n + 1] : lines.Length;
                string[] body = lines[(starts[n] + 3)..end];
                Dictionary<string, string> fields = body.TakeWhile(l => l.Length > 0)
                    .Select(l => l.Split(": ", 2))
                    .ToDictionary(p => p[0], p => p.Length > 1 ? p[1] : "");
                sections.Add(new Section(lines[starts[n] + 1], fields, string.Join('\n', body.SkipWhile(l => l.Length > 0)).Trim()));
            }
            return sections;
        }

        private static IEnumerable<string> NamedPackages() => Sections().SelectMany(s => s.Packages).Distinct();

        private static string VersionOf(string package)
        {
            using JsonDocument dependencies = Dependencies();
            return dependencies.RootElement.GetProperty("libraries").EnumerateObject()
                .Select(l => l.Name.Split('/')).Single(n => n[0] == package)[1];
        }

        /// <summary>The build copies OpenRT.deps.json beside the tests; it lists direct and indirect packages of every system.</summary>
        private static JsonDocument Dependencies() =>
            JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "OpenRT.deps.json")));

        private static List<string> UsedPackages()
        {
            using JsonDocument dependencies = Dependencies();
            IEnumerable<string> listed = dependencies.RootElement.GetProperty("libraries").EnumerateObject()
                .Where(l => l.Value.GetProperty("type").GetString() == "package")
                .Select(l => l.Name.Split('/')[0]);
            // A reference with a path property and no assets of its own is missing from that list; the project copies its files itself.
            IEnumerable<string> byHand = XDocument.Load(Path.Combine(Root(), "OpenRT", "OpenRT.csproj")).Descendants("PackageReference")
                .Where(r => (string?)r.Attribute("GeneratePathProperty") == "true")
                .Select(r => (string)r.Attribute("Include")!);
            return listed.Union(byHand).ToList();
        }

        private static List<string> NativeFiles(string package)
        {
            using JsonDocument dependencies = Dependencies();
            return dependencies.RootElement.GetProperty("targets").EnumerateObject()
                .SelectMany(target => target.Value.EnumerateObject())
                .Where(library => library.Name.StartsWith(package + "/", StringComparison.Ordinal))
                .SelectMany(library => library.Value.EnumerateObject())
                .Where(group => group.Name is "native" or "runtimeTargets")
                .SelectMany(group => group.Value.EnumerateObject())
                .Select(file => Path.GetFileName(file.Name))
                .Distinct()
                .ToList();
        }
    }
}
