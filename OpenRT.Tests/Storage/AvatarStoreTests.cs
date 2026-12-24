using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Tests.Localization;
using OpenRT.UI.Kit;

namespace OpenRT.Tests.Storage
{
    [TestFixture]
    public class AvatarStoreTests
    {
        private static readonly byte[] MinimalPng =
        {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
            0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52
        };

        private static readonly byte[] MinimalJpeg =
        {
            0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01
        };

        private static readonly byte[] MinimalWebp =
        {
            (byte)'R', (byte)'I', (byte)'F', (byte)'F',
            0x18, 0x00, 0x00, 0x00,
            (byte)'W', (byte)'E', (byte)'B', (byte)'P',
            (byte)'V', (byte)'P', (byte)'8', (byte)' '
        };

        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-avatar-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        [Test]
        public void ImportListResolveAndOverwriteAdvanceWriteTicksAndRefreshStampedCacheKey()
        {
            var store = new AvatarStore(root);
            Assert.That(Directory.Exists(store.AvatarsDirectory), Is.False);
            Assert.That(store.ListAvatars(), Is.Empty);
            Assert.That(store.ResolveAvatar(null), Is.Null);
            Assert.That(store.ResolveAvatar(""), Is.Null);

            string srcDir = Path.Combine(root, "incoming");
            Directory.CreateDirectory(srcDir);
            string pngSrc = Path.Combine(srcDir, "  Mira Lin  .PNG");
            string jpgSrc = Path.Combine(srcDir, "beta.jpg");
            string jpegSrc = Path.Combine(srcDir, "alpha.jpeg");
            string webpSrc = Path.Combine(srcDir, "charlie.webp");
            File.WriteAllBytes(pngSrc, MinimalPng);
            File.WriteAllBytes(jpgSrc, MinimalJpeg);
            File.WriteAllBytes(jpegSrc, MinimalJpeg);
            File.WriteAllBytes(webpSrc, MinimalWebp);

            var importedPng = store.ImportAvatar(pngSrc);
            var importedJpg = store.ImportAvatar(jpgSrc);
            var importedJpeg = store.ImportAvatar(jpegSrc);
            var importedWebp = store.ImportAvatar(webpSrc);

            Assert.That(importedPng.FileName, Is.EqualTo("Mira_Lin.png"));
            Assert.That(importedJpg.FileName, Is.EqualTo("beta.jpg"));
            Assert.That(importedJpeg.FileName, Is.EqualTo("alpha.jpeg"));
            Assert.That(importedWebp.FileName, Is.EqualTo("charlie.webp"));
            Assert.That(Directory.GetFiles(store.AvatarsDirectory, "*.part"), Is.Empty);

            var listed = store.ListAvatars();
            Assert.That(listed.Select(a => a.FileName), Is.EqualTo(new[] { "alpha.jpeg", "beta.jpg", "charlie.webp", "Mira_Lin.png" }));

            var resolved = store.ResolveAvatar("Mira_Lin.png");
            Assert.That(resolved, Is.EqualTo(importedPng));

            string keyBefore = UiImageCache.AvatarKey(importedPng.FullPath, importedPng.WriteTicks, 42);
            Assert.That(keyBefore, Is.EqualTo($"{importedPng.FullPath}@{importedPng.WriteTicks}|42|42|0"));

            byte[] updatedPng = MinimalPng.Concat(new byte[] { 1, 2, 3, 4 }).ToArray();
            File.WriteAllBytes(pngSrc, updatedPng);
            var overwritten = store.ImportAvatar(pngSrc);
            Assert.That(overwritten.FileName, Is.EqualTo("Mira_Lin.png"));
            Assert.That(overwritten.WriteTicks, Is.GreaterThan(importedPng.WriteTicks));
            Assert.That(UiImageCache.AvatarKey(overwritten.FullPath, overwritten.WriteTicks, 42), Is.Not.EqualTo(keyBefore));
        }

        [Test]
        public void ImportRejectsMissingEmptyOversizedInvalidHeaderAndSymlinkInputs()
        {
            var store = new AvatarStore(root);
            string srcDir = Path.Combine(root, "bad-src");
            Directory.CreateDirectory(srcDir);

            var missingEx = Assert.Throws<FileNotFoundException>(() => store.ImportAvatar(Path.Combine(srcDir, "missing.png")));
            Assert.That(missingEx!.Message, Does.Contain("ERR_AVATAR_SOURCE_MISSING"));

            string emptyPath = Path.Combine(srcDir, "empty.png");
            File.WriteAllBytes(emptyPath, Array.Empty<byte>());
            var emptyEx = Assert.Throws<InvalidDataException>(() => store.ImportAvatar(emptyPath));
            Assert.That(emptyEx!.Message, Does.Contain("ERR_AVATAR_SIZE_INVALID"));

            string hugePath = Path.Combine(srcDir, "huge.png");
            using (var fs = new FileStream(hugePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(MinimalPng, 0, MinimalPng.Length);
                fs.SetLength(AvatarStore.MaxAvatarBytes + 1);
            }
            var hugeEx = Assert.Throws<InvalidDataException>(() => store.ImportAvatar(hugePath));
            Assert.That(hugeEx!.Message, Does.Contain("ERR_AVATAR_SIZE_INVALID"));

            string textPath = Path.Combine(srcDir, "fake.png");
            File.WriteAllBytes(textPath, new byte[] { (byte)'N', (byte)'O', (byte)'T', (byte)'P', (byte)'N', (byte)'G' });
            var badHeaderEx = Assert.Throws<InvalidDataException>(() => store.ImportAvatar(textPath));
            Assert.That(badHeaderEx!.Message, Does.Contain("ERR_AVATAR_FORMAT_INVALID"));

            string realPng = Path.Combine(srcDir, "real.png");
            File.WriteAllBytes(realPng, MinimalPng);
            string linkPng = Path.Combine(srcDir, "link.png");
            if (TryCreateFileSymlink(linkPng, realPng))
            {
                var symlinkEx = Assert.Throws<InvalidDataException>(() => store.ImportAvatar(linkPng));
                Assert.That(symlinkEx!.Message, Does.Contain("ERR_AVATAR_SYMLINK_REJECTED"));
            }
        }

        [Test]
        public void ResolveAndListRejectTraversalDotfilesUnsupportedExtensionsAndSymlinkEscapes()
        {
            var store = new AvatarStore(root);
            store.EnsureDirectory();
            File.WriteAllBytes(Path.Combine(store.AvatarsDirectory, "valid.png"), MinimalPng);
            File.WriteAllBytes(Path.Combine(store.AvatarsDirectory, ".hidden.png"), MinimalPng);
            File.WriteAllBytes(Path.Combine(store.AvatarsDirectory, "script.exe"), MinimalPng);

            string outsidePng = Path.Combine(root, "outside.png");
            File.WriteAllBytes(outsidePng, MinimalPng);
            string escapeLink = Path.Combine(store.AvatarsDirectory, "escape.png");
            bool createdFileLink = TryCreateFileSymlink(escapeLink, outsidePng);

            Assert.That(store.ResolveAvatar("../outside.png"), Is.Null);
            Assert.That(store.ResolveAvatar("sub/valid.png"), Is.Null);
            Assert.That(store.ResolveAvatar("sub\\valid.png"), Is.Null);
            Assert.That(store.ResolveAvatar(".hidden.png"), Is.Null);
            Assert.That(store.ResolveAvatar("script.exe"), Is.Null);
            if (createdFileLink)
                Assert.That(store.ResolveAvatar("escape.png"), Is.Null);

            Assert.That(store.ListAvatars().Select(a => a.FileName), Is.EqualTo(new[] { "valid.png" }));

            string symlinkRoot = Path.Combine(root, "symlink-data-root");
            Directory.CreateDirectory(symlinkRoot);
            string outsideDir = Path.Combine(root, "outside-dir");
            Directory.CreateDirectory(outsideDir);
            File.WriteAllBytes(Path.Combine(outsideDir, "leaked.png"), MinimalPng);
            if (TryCreateDirectorySymlink(Path.Combine(symlinkRoot, AvatarStore.AvatarsFolderName), outsideDir))
            {
                var escapedStore = new AvatarStore(symlinkRoot);
                Assert.That(escapedStore.ListAvatars(), Is.Empty);
                Assert.That(escapedStore.ResolveAvatar("leaked.png"), Is.Null);
                var dirLinkEx = Assert.Throws<IOException>(() => escapedStore.ImportAvatar(outsidePng));
                Assert.That(dirLinkEx!.Message, Does.Contain("ERR_AVATAR_SYMLINK_REJECTED"));
            }
        }

        [Test]
        public void SkinManagerBindablesSanitizeAvatarFileNameAndRoundTripWithStandardizeJ4Scores()
        {
            string skinsDir = Path.Combine(root, "Skins");
            using (var settings = new SettingsStore(root))
            {
                var skins = new SkinManager(skinsDir);
                settings.Bind("player.avatar", skins.PlayerAvatar);
                settings.Bind("scores.standardizeJ4", skins.StandardizeP7Scores);

                Assert.That(skins.PlayerAvatar.Value, Is.EqualTo(""));
                Assert.That(skins.StandardizeP7Scores.Value, Is.False);

                skins.PlayerAvatar.Value = "  ../escape.png  ";
                Assert.That(skins.PlayerAvatar.Value, Is.EqualTo(""));

                skins.PlayerAvatar.Value = "  mira_avatar.webp  ";
                skins.StandardizeP7Scores.Value = true;
                Assert.That(skins.PlayerAvatar.Value, Is.EqualTo("mira_avatar.webp"));
            }

            using var reopened = new SettingsStore(root);
            var reloaded = new SkinManager(skinsDir);
            reopened.Bind("player.avatar", reloaded.PlayerAvatar);
            reopened.Bind("scores.standardizeJ4", reloaded.StandardizeP7Scores);
            Assert.That(reloaded.PlayerAvatar.Value, Is.EqualTo("mira_avatar.webp"));
            Assert.That(reloaded.StandardizeP7Scores.Value, Is.True);
        }

        [Test]
        public void AnUnnamedPlayerKeepsTheirColourInEveryWording()
        {
            uint colour = UiPainter.AvatarSeed(null);

            using var folder = new TextFolder();
            folder.Write("en", "common", "common-player-unnamed = Somebody\n");
            using var used = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }, FluentFiles.ReadBuiltIn()));

            Assert.That(UiPainter.AvatarInitial(""), Is.EqualTo("S"), "the letter follows the word");
            Assert.That(UiPainter.AvatarSeed(Texts.Common.PlayerUnnamed()), Is.EqualTo(colour), "the colour does not");
            Assert.That(UiPainter.AvatarSeed("  "), Is.EqualTo(colour));
        }

        [Test]
        public void PropertyAvatarNormalizationInitialsAndContrastHoldAcross1000Runs()
        {
            Assert.That(UiPainter.AvatarInitial(""), Is.EqualTo("P"));
            Assert.That(UiPainter.AvatarInitial("   "), Is.EqualTo("P"));
            Assert.That(UiPainter.AvatarInitial("mira"), Is.EqualTo("M"));
            Assert.That(UiPainter.AvatarInitial("[TAG] sora"), Is.EqualTo("T"));
            Assert.That(UiPainter.AvatarInitial("--- sora"), Is.EqualTo("S"));

            const int numRuns = 1000;
            var sw = Stopwatch.StartNew();
            var rng = new Random(0x27A7A202);
            const string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._-/\\:\0\n éü𐐷";

            for (int run = 0; run < numRuns; run++)
            {
                Assert.That(sw.Elapsed, Is.LessThan(HangGuard.Limit), HangGuard.Message($"the property to finish; it stopped at run {run}"));
                int len = rng.Next(0, 48);
                var chars = new char[len];
                for (int i = 0; i < len; i++) chars[i] = alphabet[rng.Next(alphabet.Length)];
                string raw = new string(chars) + (rng.Next(2) == 0 ? ".png" : "");

                string norm = SkinManager.NormalizeAvatarFileName(raw);
                Assert.That(SkinManager.NormalizeAvatarFileName(norm), Is.EqualTo(norm), $"non-idempotent counterexample: {raw}");
                Assert.That(norm.IndexOfAny(new[] { '/', '\\', ':' }), Is.EqualTo(-1));

                string initial = UiPainter.AvatarInitial(raw);
                Assert.That(initial, Is.Not.Empty);
                uint seed = UiPainter.AvatarSeed(raw);
                var tint = ArtPlaceholder.TintOf(seed, 0.0, light: false);
                Assert.That(UiColourMath.ContrastRatio(Colour4.White, tint.TopLeft), Is.GreaterThanOrEqualTo(4.5f), $"TopLeft contrast failed for seed={seed}");
                Assert.That(UiColourMath.ContrastRatio(Colour4.White, tint.TopRight), Is.GreaterThanOrEqualTo(4.5f), $"TopRight contrast failed for seed={seed}");
                Assert.That(UiColourMath.ContrastRatio(Colour4.White, tint.BottomLeft), Is.GreaterThanOrEqualTo(4.5f), $"BottomLeft contrast failed for seed={seed}");
                Assert.That(UiColourMath.ContrastRatio(Colour4.White, tint.BottomRight), Is.GreaterThanOrEqualTo(4.5f), $"BottomRight contrast failed for seed={seed}");
            }
        }

        private static bool TryCreateFileSymlink(string linkPath, string targetPath)
        {
            try { File.CreateSymbolicLink(linkPath, targetPath); return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { return false; }
        }

        private static bool TryCreateDirectorySymlink(string linkPath, string targetPath)
        {
            try { Directory.CreateSymbolicLink(linkPath, targetPath); return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { return false; }
        }
    }
}
