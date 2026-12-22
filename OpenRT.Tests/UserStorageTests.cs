using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using OpenRT.Configuration;

namespace OpenRT.Tests
{
    [TestFixture]
    public class UserStorageTests
    {
        private string root = "";
        private string program = "";
        private string home = "";
        private readonly List<string> reports = new();

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-storage-" + Guid.NewGuid().ToString("N"));
            program = Path.Combine(root, "app", "bin");
            home = Path.Combine(root, "home");
            Directory.CreateDirectory(program);
            Directory.CreateDirectory(home);
            reports.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        private StorageLocation Resolve(Dictionary<string, string>? environment = null, bool windows = false, bool macOS = false) =>
            UserStorage.Resolve(program, name => environment != null && environment.TryGetValue(name, out var v) ? v : null, windows, macOS, home, reports.Add);

        [Test]
        public void ReleasesUseTheXdgDataHome()
        {
            string xdg = Path.Combine(root, "xdg");

            var location = Resolve(new() { ["XDG_DATA_HOME"] = xdg });

            Assert.That(location, Is.EqualTo(new StorageLocation(Path.Combine(xdg, "openrt"), StorageKind.User)));
            Assert.That(Directory.Exists(location.Root), Is.True, "the chosen folder is created");
        }

        [Test]
        public void AnUnsetOrRelativeXdgDataHomeFallsBackToLocalShare()
        {
            string expected = Path.Combine(home, ".local", "share", "openrt");

            Assert.That(Resolve().Root, Is.EqualTo(expected));
            Assert.That(Resolve(new() { ["XDG_DATA_HOME"] = "relative/data" }).Root, Is.EqualTo(expected), "the XDG spec says relative paths are invalid");
        }

        [Test]
        public void WindowsAndMacOSUseTheirPerUserFolders()
        {
            string local = Path.Combine(root, "Local");

            Assert.That(Resolve(new() { ["LOCALAPPDATA"] = local }, windows: true).Root, Is.EqualTo(Path.Combine(local, "OpenRT")));
            Assert.That(Resolve(macOS: true).Root, Is.EqualTo(Path.Combine(home, "Library", "Application Support", "OpenRT")));
        }

        [Test]
        public void ASourceCheckoutUsesTheRepositoryRoot()
        {
            File.WriteAllText(Path.Combine(root, UserStorage.SolutionFile), "");

            Assert.That(Resolve(), Is.EqualTo(new StorageLocation(Path.GetFullPath(root), StorageKind.Development)));
        }

        [Test]
        public void APortableMarkerKeepsTheDataNextToTheProgram()
        {
            File.WriteAllText(Path.Combine(root, UserStorage.SolutionFile), "");
            File.WriteAllText(Path.Combine(program, UserStorage.PortableMarker), "");

            Assert.That(Resolve(), Is.EqualTo(new StorageLocation(Path.GetFullPath(program), StorageKind.Portable)), "portable wins over a checkout");
        }

        [Test]
        public void TheEnvironmentOverrideWinsAndMustBeAbsolute()
        {
            File.WriteAllText(Path.Combine(program, UserStorage.PortableMarker), "");
            string chosen = Path.Combine(root, "chosen");

            Assert.That(Resolve(new() { [UserStorage.OverrideVariable] = chosen }), Is.EqualTo(new StorageLocation(chosen, StorageKind.Override)));

            var relative = Resolve(new() { [UserStorage.OverrideVariable] = "data" });
            Assert.That(relative.Kind, Is.EqualTo(StorageKind.Portable));
            Assert.That(reports, Has.Some.Contains("ERR_STORAGE_OVERRIDE_RELATIVE"));
        }

        [Test]
        public void AFolderThatCannotBeCreatedIsSkipped()
        {
            // A file where the folder should be makes creating it fail, as a read-only mount would.
            string blocked = Path.Combine(root, "blocked");
            File.WriteAllText(blocked, "");

            var location = Resolve(new() { [UserStorage.OverrideVariable] = Path.Combine(blocked, "data") });

            Assert.That(location.Kind, Is.EqualTo(StorageKind.User));
            Assert.That(reports, Has.Some.Contains("ERR_STORAGE_UNWRITABLE"));
        }
    }
}
