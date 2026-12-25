using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    /// <summary>
    /// A skin archive is unpacked into a folder of its own inside Skins/ and only within limits of number and size, and an
    /// export takes only files of the skin's folder. The skins are invented and live in temporary folders.
    /// </summary>
    [TestFixture]
    public class SkinFolderTests
    {
        private const string SkinName = "Invented Skin";

        private string root = "";
        private string data = "";
        private string skins = "";
        private string drops = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-skin-folder-" + Guid.NewGuid().ToString("N"));
            data = Path.Combine(root, "data");
            skins = Path.Combine(data, "Skins");
            drops = Path.Combine(root, "drops");
            Directory.CreateDirectory(skins);
            Directory.CreateDirectory(drops);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        [TestCase("  .rts", SkinName)]
        [TestCase("CON.rts", "CON")]
        [TestCase("My Skin.rts", "My Skin")]
        [TestCase("Ünïcode スキン.zip", "Ünïcode スキン")]
        public void AnArchiveGetsAFolderOfItsOwnInsideSkins(string fileName, string folderName)
        {
            if (OperatingSystem.IsWindows() && fileName == "CON.rts") Assert.Ignore("Windows has no file of this name");
            var manager = new SkinManager(skins);
            string archive = SkinNamed(Path.Combine(drops, fileName), SkinName);

            Assert.That(manager.TryImportSkin(archive, replace: true, out string? folder), Is.True);

            Assert.That(folder, Is.EqualTo(Path.Combine(skins, folderName)));
            Assert.That(File.Exists(Path.Combine(folder!, "skin.json")), Is.True);
            AssertOnlySkinFolders();
        }

        [TestCase("Left: Right / Up", "Left_ Right _ Up")]
        [TestCase("   ", "skin")]
        [TestCase("", "skin")]
        public void AnArchiveWithABlankNameTakesTheSkinsName(string skinName, string folderName)
        {
            var manager = new SkinManager(skins);

            Assert.That(manager.TryImportSkin(SkinNamed(Path.Combine(drops, "  .rts"), skinName), replace: true, out string? folder), Is.True);

            Assert.That(folder, Is.EqualTo(Path.Combine(skins, folderName)));
            AssertOnlySkinFolders();
        }

        [TestCase("  .rts")]
        public void AnArchiveLyingInSkinsAtTheStartGetsAFolderOfItsOwn(string fileName)
        {
            SkinNamed(Path.Combine(skins, fileName), SkinName);

            var manager = new SkinManager(skins);

            Assert.That(manager.FolderSkins.Select(s => s.Folder), Is.EqualTo(new[] { Path.Combine(skins, SkinName) }));
            Assert.That(File.Exists(Path.Combine(skins, "skin.json")), Is.False);
        }

        [TestCase("  .rts")]
        public void ADroppedArchiveGetsAFolderOfItsOwn(string fileName)
        {
            var manager = new SkinManager(skins);
            string source = SkinNamed(Path.Combine(drops, fileName), SkinName);

            var dropped = FileDropImport.Import(new[] { source }, Path.Combine(data, "Beatmaps"), skins).Single();
            Assert.That(dropped.Outcome, Is.EqualTo(DropOutcome.Added));
            Assert.That(dropped.Destination, Is.EqualTo(Path.GetFullPath(Path.Combine(skins, fileName))));
            Assert.That(manager.TryImportSkin(dropped.Destination!, replace: true, out string? folder), Is.True);

            Assert.That(folder, Is.EqualTo(Path.Combine(skins, SkinName)));
            Assert.That(File.Exists(Path.Combine(skins, "skin.json")), Is.False);
        }

        [Test]
        public void ImportingASkinAgainReplacesItsFolder()
        {
            var manager = new SkinManager(skins);
            string archive = Path.Combine(drops, "My Skin.rts");
            Assert.That(manager.ImportSkin(SkinNamed(archive, "First"), replace: true), Is.True);
            File.WriteAllText(Path.Combine(skins, "My Skin", "mine.txt"), "kept");
            File.Delete(archive);

            Assert.That(manager.ImportSkin(SkinNamed(archive, "Second"), replace: true), Is.True);

            Assert.That(Directory.GetDirectories(skins), Is.EqualTo(new[] { Path.Combine(skins, "My Skin") }));
            Assert.That(manager.FolderSkins.Select(s => s.Skin.Name), Is.EqualTo(new[] { "Second" }));
            Assert.That(File.Exists(Path.Combine(skins, "My Skin", "mine.txt")), Is.True);
        }

        [Test]
        public void AnArchiveWithTooManyFilesWritesNothing()
        {
            var manager = new SkinManager(skins);
            string archive = Path.Combine(drops, "Crowded.rts");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                Write(zip, "skin.json", "{ }");
                for (int i = 0; i < 10_000; i++) zip.CreateEntry($"{i}.txt");
            }

            Assert.That(manager.ImportSkin(archive, replace: true), Is.False);

            Assert.That(Directory.GetFileSystemEntries(skins), Is.Empty);
        }

        [Test]
        public void AnArchiveThatUnpacksToTooMuchWritesNothing()
        {
            var manager = new SkinManager(skins);
            string archive = TooLarge(Path.Combine(drops, "Heavy.rts"));

            Assert.That(manager.ImportSkin(archive, replace: true), Is.False);

            Assert.That(Directory.GetFileSystemEntries(skins), Is.Empty);
        }

        [Test]
        public void ARefusedArchiveLeavesTheSkinItWouldReplace()
        {
            var manager = new SkinManager(skins);
            string archive = Path.Combine(drops, "Heavy.rts");
            Assert.That(manager.ImportSkin(SkinNamed(archive, "First"), replace: true), Is.True);
            string before = File.ReadAllText(Path.Combine(skins, "Heavy", "skin.json"));
            File.Delete(archive);

            Assert.That(manager.ImportSkin(TooLarge(archive), replace: true), Is.False);

            Assert.That(File.ReadAllText(Path.Combine(skins, "Heavy", "skin.json")), Is.EqualTo(before));
            Assert.That(Directory.GetFiles(Path.Combine(skins, "Heavy")), Has.Length.EqualTo(1));
        }

        [Test]
        public void ASkinFileOverItsLimitGivesNoName()
        {
            string archive = Path.Combine(drops, "  .rts");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(zip.CreateEntry("skin.json", CompressionLevel.NoCompression).Open()))
                writer.Write($$"""{ "name": "{{SkinName}}", "notes": "{{new string('a', 1_100_000)}}" }""");

            Assert.That(SkinArchive.FolderName(archive), Is.EqualTo("skin"));
        }

        [Test]
        public void ASkinFolderWithASkinFileOverItsLimitIsNotLoaded()
        {
            foreach (var (name, notes) in new[] { ("Heavy", new string('a', 1_100_000)), ("Light", "") })
            {
                Directory.CreateDirectory(Path.Combine(skins, name));
                File.WriteAllText(Path.Combine(skins, name, "skin.json"), $$"""{ "name": "{{name}}", "notes": "{{notes}}" }""");
            }

            var manager = new SkinManager(skins);

            Assert.That(manager.FolderSkins.Select(s => s.Skin.Name), Is.EqualTo(new[] { "Light" }));
        }

        [Test]
        public void TheFoldersOfAnArchiveCountAsFilesDo()
        {
            var manager = new SkinManager(skins);
            string archive = Path.Combine(drops, "Deep.rts");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                Write(zip, "skin.json", "{ }");
                string below = string.Concat(Enumerable.Repeat("d/", 60));
                for (int i = 0; i < 200; i++) zip.CreateEntry($"{i}/{below}x.txt");
            }

            Assert.That(manager.ImportSkin(archive, replace: true), Is.False);

            Assert.That(Directory.GetFileSystemEntries(skins), Is.Empty);
        }

        [TestCase("C:other.png")]
        [TestCase("\\other.png")]
        public void ImportingASecondArchiveKeepsTheFirstSkin(string entry)
        {
            var manager = new SkinManager(skins);
            string archive = Path.Combine(drops, "My Skin.rts");
            Assert.That(manager.ImportSkin(SkinNamed(archive, "First"), replace: true), Is.True);
            string json = Path.Combine(skins, "My Skin", "skin.json");
            string before = File.ReadAllText(json);
            File.Delete(archive);
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                Write(zip, "skin.json", """{ "name": "Second" }""");
                Write(zip, entry, "x");
            }

            Assert.That(manager.ImportSkin(archive, replace: true), Is.False);

            Assert.That(File.ReadAllText(json), Is.EqualTo(before));
            Assert.That(Directory.GetFileSystemEntries(Path.Combine(skins, "My Skin")), Has.Length.EqualTo(1));
        }

        [TestCase("C:other.png")]
        [TestCase("a\0b.png")]
        public void AnRtsExportTakesOnlyTheSkinsOwnFiles(string name)
        {
            string folder = SkinFolderNaming(name);
            var skin = new SkinData { Name = "Exported", Sounds = { ["kept"] = "kept.png", ["other"] = name } };

            var result = SkinFile.WriteArchive(folder, skin, new JObject(), Path.Combine(root, "exports"));

            Assert.That(result.Error, Is.Null);
            using var zip = ZipFile.OpenRead(result.Path!);
            Assert.That(zip.Entries.Select(e => e.FullName), Is.EquivalentTo(new[] { "skin.json", "kept.png" }));
        }

        [TestCase("C:other.png")]
        [TestCase("a\0b.png")]
        public void AnOrtsExportTakesOnlyTheSkinsOwnFiles(string name)
        {
            string folder = SkinFolderNaming(name);
            var skin = new SkinData { Name = "Exported", Sounds = { ["kept"] = "kept.png" }, Hitsounds = { ["other"] = name } };
            using var session = new SkinEditSession(skin, folder);

            var result = session.ExportOrts(Path.Combine(root, "exports"));

            Assert.That(result.Error, Is.Null);
            using var package = PackageArchive.Open(result.Path!);
            Assert.That(package.EntryNames, Is.EquivalentTo(new[] { "skin.json", "kept.png" }));
        }

        [Test]
        public void ADroppedArchiveOverALimitIsNotCopied()
        {
            string archive = TooLarge(Path.Combine(drops, "Heavy.rts"));

            var dropped = FileDropImport.Import(new[] { archive }, Path.Combine(data, "Beatmaps"), skins).Single();

            Assert.That(dropped.Outcome, Is.EqualTo(DropOutcome.Unreadable));
            Assert.That(dropped.Error!.Fault, Is.EqualTo(DropFault.RtsUnreadable));
            Assert.That(dropped.Error.Detail, Does.Not.Contain("ERR_"));
            Assert.That(Directory.GetFileSystemEntries(skins), Is.Empty);
        }

        [Test]
        public void AnArchiveThatFailsWhileUnpackingLeavesNoFolder()
        {
            var manager = new SkinManager(skins);
            string archive = Path.Combine(drops, "Broken.rts");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                Write(zip, "skin.json", "{ }");
                Write(zip, "a", "a file");
                Write(zip, "a/b", "a file below that file");
            }

            Assert.That(manager.ImportSkin(archive, replace: true), Is.False);

            Assert.That(Directory.GetFileSystemEntries(skins), Is.Empty);
        }

        // A skin folder with one sound file, and with a file called as the skin names another where the system can have one.
        private string SkinFolderNaming(string name)
        {
            string folder = Path.Combine(skins, "Exported");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "kept.png"), "not really an image");
            if (!OperatingSystem.IsWindows() && !name.Contains('\0')) File.WriteAllText(Path.Combine(folder, name), "another file");
            return folder;
        }

        private void AssertOnlySkinFolders()
        {
            Assert.That(Directory.GetFiles(skins), Is.Empty);
        }

        private static string SkinNamed(string path, string name)
        {
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            Write(zip, "skin.json", $$"""{ "name": "{{name}}" }""");
            return path;
        }

        private static string TooLarge(string path)
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                Write(zip, "skin.json", "{ }");
                Write(zip, "image.png", "not really an image");
            }
            StateSize(path, "image.png", 3_000_000_000);
            return path;
        }

        private static void Write(ZipArchive zip, string entry, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
            writer.Write(content);
        }

        /// <summary>Rewrites the unpacked size the archive's central directory states for <paramref name="entry"/>.</summary>
        private static void StateSize(string archive, string entry, uint size)
        {
            byte[] bytes = File.ReadAllBytes(archive);
            byte[] name = Encoding.UTF8.GetBytes(entry);
            for (int i = 0; i + 46 + name.Length <= bytes.Length; i++)
            {
                if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i)) != 0x02014b50u) continue;
                if (BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(i + 28)) != name.Length) continue;
                if (!bytes.AsSpan(i + 46, name.Length).SequenceEqual(name)) continue;
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i + 24), size);
                File.WriteAllBytes(archive, bytes);
                return;
            }
            Assert.Fail($"the archive lists no entry '{entry}'");
        }
    }
}
