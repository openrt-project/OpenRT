using System;
using System.Globalization;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Storage;

namespace OpenRT.Tests.Storage
{
    /// <summary>What a database of any version is to a game with tables of its own version.</summary>
    [TestFixture]
    public class DatabaseSchemaTests
    {
        private const int Draft = OpenRtDatabase.DraftSchemaVersion;

        private static readonly DatabaseSchema Settled = new(2026030101, "", [new UpgradeStep(2026010101, "first"), new UpgradeStep(2026020101, "second")]);

        private static readonly DatabaseSchema OfDraft = Settled with { Version = Draft };

        [TestCase(2026030101, "Current")]
        [TestCase(2026020101, "Upgradable")]
        [TestCase(2026010101, "Upgradable")]
        [TestCase(0, "Nothing")]
        [TestCase(1, "Outdated")]
        [TestCase(8, "Outdated")]
        [TestCase(Draft, "Outdated")]
        [TestCase(9, "Outdated")]
        [TestCase(2026010102, "Outdated")]
        [TestCase(-2, "Unknown")]
        [TestCase(2026030102, "Unknown")]
        public void ASettledVersionTellsWhatItCanRead(int stored, string expected) =>
            Assert.That(Settled.Judge(stored).ToString(), Is.EqualTo(expected));

        [TestCase(Draft, "Current")]
        [TestCase(2026020101, "Upgradable")]
        [TestCase(8, "Outdated")]
        [TestCase(0, "Nothing")]
        [TestCase(2026030101, "Unknown")]
        public void ADraftIsComparedWithNothing(int stored, string expected) =>
            Assert.That(OfDraft.Judge(stored).ToString(), Is.EqualTo(expected));

        [Test]
        public void AnUpgradeRunsEveryStepFromTheStoredVersionOn()
        {
            Assert.That(Settled.StepsFrom(2026010101), Is.EqualTo(new[] { "first", "second" }));
            Assert.That(Settled.StepsFrom(2026020101), Is.EqualTo(new[] { "second" }));
        }

        [Test]
        public void TheVersionOfThisGameIsADraftOrADayWithItsNumber()
        {
            int version = OpenRtDatabase.CurrentSchemaVersion;
            if (version == Draft) return;
            Assert.That(DateTime.TryParseExact((version / 100).ToString(CultureInfo.InvariantCulture), "yyyyMMdd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _), Is.True, $"{version} begins with no day");
            Assert.That(version % 100, Is.GreaterThan(0));
        }

        // Some languages have a minus sign of their own.
        [Test]
        public void ANewDatabaseOpensAgainInEveryLanguage([Values("en-US", "sv-SE", "fa-IR", "he-IL")] string language)
        {
            string root = Directory.CreateTempSubdirectory("openrt-language-").FullName;
            CultureInfo before = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo(language);
                OpenRtDatabase.Open(root, writable: true, OfDraft with { Tables = DatabaseSchema.Current.Tables }).Dispose();

                Assert.That(() => OpenRtDatabase.Open(root, writable: true, OfDraft).Dispose(), Throws.Nothing);
                Assert.That(OpenRtDatabase.BackupPathOf("a.db", Draft), Is.EqualTo("a.db.before-schema--1.bak"));
            }
            finally
            {
                CultureInfo.CurrentCulture = before;
                Directory.Delete(root, recursive: true);
            }
        }

        [TestCase(8)]
        [TestCase(1)]
        [TestCase(Draft)]
        public void AnOutdatedDatabaseIsNeitherUpgradedNorTakenForANewOne(int version)
        {
            string root = Directory.CreateTempSubdirectory("openrt-outdated-").FullName;
            try
            {
                DatabaseSchema settled = TestSchemas.Earlier;
                OpenRtDatabase.Open(root, writable: true, settled).Dispose();
                string path = OpenRtDatabase.PathIn(root);
                TestSchemas.SetVersion(path, version);
                byte[] before = File.ReadAllBytes(path);
                string? told = null;

                Assert.That(() => Game.OpenDatabase(root, writable: true, (_, message) => told = message, settled),
                    Throws.InvalidOperationException.With.Message.StartsWith("ERR_DB_SCHEMA_VERSION_OUTDATED"));

                Assert.That(told, Is.EqualTo(Texts.Messages.DatabaseUnreadable()));
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
                Assert.That(Directory.GetFiles(root).Select(Path.GetFileName), Is.EqualTo(new[] { OpenRtDatabase.DatabaseFileName }));
                using var shown = OpenRtDatabase.Open(root, writable: false, settled);
                Assert.That(new PlayStore(shown).CountPlays(), Is.Zero, "a run that only reads shows an empty library");
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
