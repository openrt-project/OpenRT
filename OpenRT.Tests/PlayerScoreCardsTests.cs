using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public sealed class PlayerScoreCardsTests
    {
        private static readonly byte[] MinimalPng =
        {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
            0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52
        };

        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-player-cards-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private const string LocalProfileId = "0123456789abcdef0123456789abcdef";
        private const string ForeignProfileId = "fedcba9876543210fedcba9876543210";

        [Test]
        public void ResolvePlayIdentityMatchesByProfileIdAndNeverMisattributesForeignOrMissingProfileId()
        {
            string emptyRoot = Path.Combine(root, "readonly-root");
            Directory.CreateDirectory(emptyRoot);
            var readOnlyStore = new AvatarStore(emptyRoot);

            var blankBoth = Game.ResolvePlayIdentity("", "", "", readOnlyStore, "missing.png");
            Assert.That((blankBoth.PlayerName, blankBoth.IsOwnPlay, blankBoth.AvatarPath, blankBoth.AvatarWriteTicks),
                Is.EqualTo((Texts.Common.OtherPlayer(), false, (string?)null, 0L)));
            Assert.That(Directory.Exists(readOnlyStore.AvatarsDirectory), Is.False, "read-only resolution never creates Avatars/");

            string srcPng = Path.Combine(root, "nova.png");
            File.WriteAllBytes(srcPng, MinimalPng);
            var avatarStore = new AvatarStore(Path.Combine(root, "profile-root"));
            var imported = avatarStore.ImportAvatar(srcPng);

            var missingStoredProfileId = Game.ResolvePlayIdentity("", LocalProfileId, "Nova", avatarStore, imported.FileName);
            Assert.That((missingStoredProfileId.PlayerName, missingStoredProfileId.IsOwnPlay, missingStoredProfileId.AvatarPath, missingStoredProfileId.AvatarWriteTicks),
                Is.EqualTo((Texts.Common.OtherPlayer(), false, (string?)null, 0L)));

            var ownPlayNamed = Game.ResolvePlayIdentity(LocalProfileId, LocalProfileId, "Nova", avatarStore, imported.FileName);
            Assert.That((ownPlayNamed.PlayerName, ownPlayNamed.IsOwnPlay, ownPlayNamed.AvatarPath, ownPlayNamed.AvatarWriteTicks),
                Is.EqualTo(("Nova", true, imported.FullPath, imported.WriteTicks)));

            var ownPlayBlankName = Game.ResolvePlayIdentity(LocalProfileId, LocalProfileId, "", avatarStore, imported.FileName);
            Assert.That((ownPlayBlankName.PlayerName, ownPlayBlankName.IsOwnPlay, ownPlayBlankName.AvatarPath, ownPlayBlankName.AvatarWriteTicks),
                Is.EqualTo((Texts.Common.PlayerUnnamed(), true, imported.FullPath, imported.WriteTicks)));

            var otherPlayer = Game.ResolvePlayIdentity(ForeignProfileId, LocalProfileId, "Nova", avatarStore, imported.FileName);
            Assert.That((otherPlayer.PlayerName, otherPlayer.IsOwnPlay, otherPlayer.AvatarPath, otherPlayer.AvatarWriteTicks),
                Is.EqualTo((Texts.Common.OtherPlayer(), false, (string?)null, 0L)));
        }

        [Test]
        public void ProjectScoreRowAndBuildPastPlayResultProjectIdentityAndPlayedVsJ4Modes()
        {
            var defaultRow = new ScoreRow("S", 9_000_000, 99.2, 500, "", "just now");
            Assert.That((defaultRow.PlayerName, defaultRow.IsOwnPlay, defaultRow.AvatarPath, defaultRow.AvatarWriteTicks),
                Is.EqualTo(("", true, (string?)null, 0L)));

            var personas = PreviewSamples.LocalScores.Select(s => s.PlayerName).Distinct().ToArray();
            Assert.That(personas, Is.EquivalentTo(new[] { "Nova", "Mira", "Sora" }));
            Assert.That(PreviewSamples.LocalScores.Any(s => s.IsOwnPlay), Is.True);
            Assert.That(PreviewSamples.LocalScores.Any(s => !s.IsOwnPlay), Is.True);

            string srcPng = Path.Combine(root, "nova_pic.png");
            File.WriteAllBytes(srcPng, MinimalPng);
            var avatarStore = new AvatarStore(Path.Combine(root, "proj-root"));
            var entry = avatarStore.ImportAvatar(srcPng);
            var now = new DateTimeOffset(2026, 7, 20, 15, 0, 0, TimeSpan.Zero);

            var baseRecord = new PlayRecord
            {
                ReplayPath = "Replays/2026-07/play.ortr",
                PlayedAtUtc = "2026-07-20T14:55:00Z",
                ProfileId = LocalProfileId,
                Ruleset = (int)OrtrReplay.RulesetOpenRt,
                Grade = "A",
                Score = 7_600_000,
                Accuracy = 93.45,
                MaxCombo = 420,
                Marvelous = 300, Perfect = 80, Great = 30, Good = 8, Bad = 1, Miss = 1,
                JudgeLevel = 7,
                PlaybackRate = 1.25,
                Mods = "double-time",
                RhythmScore = 26.8,
                R7Grade = "S",
                R7Score = 8_510_000,
                R7Accuracy = 97.90,
                R7Marvelous = 370, R7Perfect = 38, R7Great = 9, R7Good = 2, R7Bad = 0, R7Miss = 1
            };

            var ownPlayed = Game.ProjectScoreRow(baseRecord, isR7: false, now, LocalProfileId, "Nova", avatarStore, entry.FileName);
            var ownJ4 = Game.ProjectScoreRow(baseRecord, isR7: true, now, LocalProfileId, "Nova", avatarStore, entry.FileName);
            Assert.That((ownPlayed.Grade, ownPlayed.Score, ownPlayed.Accuracy, ownPlayed.PlayerName, ownPlayed.IsOwnPlay, ownPlayed.AvatarPath, ownPlayed.AvatarWriteTicks),
                Is.EqualTo(("A", 7_600_000L, 93.45, "Nova", true, entry.FullPath, entry.WriteTicks)));
            Assert.That((ownJ4.Grade, ownJ4.Score, ownJ4.Accuracy, ownJ4.JudgeLabel, ownJ4.IsOwnPlay),
                Is.EqualTo(("S", 8_510_000L, 97.90, "J7", true)));

            var guestRecord = baseRecord with { ProfileId = ForeignProfileId };
            var guestRow = Game.ProjectScoreRow(guestRecord, isR7: true, now, LocalProfileId, "Nova", avatarStore, entry.FileName);
            Assert.That((guestRow.PlayerName, guestRow.IsOwnPlay, guestRow.AvatarPath, guestRow.AvatarWriteTicks),
                Is.EqualTo((Texts.Common.OtherPlayer(), false, (string?)null, 0L)));

            var ownPast = Game.BuildPastPlayResult(baseRecord, preferR7: true, canExport: true, now, LocalProfileId, "Nova", avatarStore, entry.FileName);
            Assert.That((ownPast.PlayerName, ownPast.AvatarPath, ownPast.AvatarWriteTicks, ownPast.IsR7Selected),
                Is.EqualTo(("Nova", entry.FullPath, entry.WriteTicks, true)));

            var guestPast = Game.BuildPastPlayResult(guestRecord, preferR7: false, canExport: true, now, LocalProfileId, "Nova", avatarStore, entry.FileName);
            Assert.That((guestPast.PlayerName, guestPast.AvatarPath, guestPast.AvatarWriteTicks, guestPast.IsR7Selected),
                Is.EqualTo((Texts.Common.OtherPlayer(), (string?)null, 0L, false)));
        }

        [Test]
        public void SettingsCatalogWiresProfilePictureDropdownActionsAndStandardizeJ4Toggle()
        {
            var skins = new SkinManager(Path.Combine(root, "Skins"));
            using var audio = new AudioManager();
            var uiNames = new[] { "default" };
            bool canPick = true;
            int imported = 0;
            int openedFolder = 0;
            var files = new List<string> { "mira.png", "nova.webp" };

            var env = new SettingsEnvironment(
                skins, audio, () => uiNames, () => "default", _ => { }, () => canPick, () => { }, () => { },
                AvatarFileNames: () => files,
                ImportAvatar: () => imported++,
                OpenAvatarsFolder: () => openedFolder++);
            var screen = new SettingsScreen(env, () => { });

            var gameplayLabels = screen.Settings.Where(s => s.Section == Texts.Settings.SectionDuringPlay()).Select(s => s.Label).ToList();
            Assert.That(gameplayLabels.TakeLast(5), Is.EqualTo(new[]
            {
                Texts.Settings.PlayerName(), Texts.Settings.ProfilePicture(), Texts.Settings.PictureFile(), Texts.Settings.PictureFolder(), Texts.Settings.ComparisonLevelScores()
            }));

            foreach (var row in screen.Settings)
            {
                Assert.That(row.Keywords, Is.Not.Empty, row.Label);
                Assert.That(row.Keywords.Count, Is.LessThanOrEqualTo(SettingsSearch.MaxKeywords), row.Label);
            }

            void FocusGameplay(string label)
            {
                screen.SelectSection(Texts.Settings.SectionDuringPlay());
                for (int i = 0; i < 40 && screen.FocusedRow != label; i++)
                    screen.HandleKey(Key.Down, ModifierKeys.None);
                Assert.That(screen.FocusedRow, Is.EqualTo(label));
            }

            FocusGameplay(Texts.Settings.ProfilePicture());
            screen.HandleKey(Key.Right, ModifierKeys.None);
            Assert.That(skins.PlayerAvatar.Value, Is.EqualTo("mira.png"));
            screen.HandleKey(Key.Right, ModifierKeys.None);
            Assert.That(skins.PlayerAvatar.Value, Is.EqualTo("nova.webp"));
            screen.HandleKey(Key.Left, ModifierKeys.None);
            screen.HandleKey(Key.Left, ModifierKeys.None);
            Assert.That(skins.PlayerAvatar.Value, Is.EqualTo(""), "stepping back to index 0 selects Use initials");

            skins.PlayerAvatar.Value = "deleted.png";
            screen.HandleKey(Key.Right, ModifierKeys.None);
            Assert.That(skins.PlayerAvatar.Value, Is.EqualTo("mira.png"), "missing avatar falls back to index 0 before stepping");

            FocusGameplay(Texts.Settings.PictureFile());
            Assert.That(screen.Settings.Single(s => s.Label == Texts.Settings.PictureFile()).Description,
                Does.Contain("Copy a PNG, JPEG or WebP"));
            canPick = false;
            Assert.That(screen.Settings.Single(s => s.Label == Texts.Settings.PictureFile()).Description,
                Does.Contain("Put PNG, JPEG or WebP"));
            screen.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(imported, Is.EqualTo(1));

            FocusGameplay(Texts.Settings.PictureFolder());
            screen.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(openedFolder, Is.EqualTo(1));

            FocusGameplay(Texts.Settings.ComparisonLevelScores());
            Assert.That(skins.StandardizeR7Scores.Value, Is.False);
            screen.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(skins.StandardizeR7Scores.Value, Is.True);
        }

        [Test]
        public void ScoreRowHeightPitchClampsWheelScrollAndKeyboardSelectionBounds()
        {
            Assert.That(PreviewScreens.ScoreRowHeight, Is.EqualTo(56f));
            var songSelect = new SongSelectScreen(root);
            var rows = Enumerable.Range(0, 6)
                .Select(i => new ScoreRow("S", 9_000_000 - i * 10_000, 99.0 - i * 0.1, 500 - i, "", "just now", PlayerName: "Nova"))
                .ToArray();

            // 6 * 56 = 336 px content, 160 px viewport => maxScroll = 176 px.
            songSelect.SyncScores(rows, ScoreListState.Ready, r7Mode: false, chartKey: "k1", viewportHeight: 160f);
            songSelect.ScrollScores(-1f);
            Assert.That(songSelect.ScoreScrollOffset, Is.EqualTo(112f).Within(0.01f));
            songSelect.ScrollScores(-10f);
            Assert.That(songSelect.ScoreScrollOffset, Is.EqualTo(176f).Within(0.01f));
            songSelect.ScrollScores(10f);
            Assert.That(songSelect.ScoreScrollOffset, Is.EqualTo(0f));
        }

        private sealed record IdentityCase(string? StoredProfileId, string? CurrentProfileId, string? CurrentName, bool SelectImportedAvatar)
        {
            public override string ToString() =>
                $"IdentityCase(StoredId:{StoredProfileId}, CurrentId:{CurrentProfileId}, " +
                $"CurrentName:{(CurrentName == null ? "null" : $"\"{CurrentName.Replace("\0", "\\0")}\"")}, SelectAvatar:{SelectImportedAvatar})";
        }

        [Test, CancelAfter(HangGuard.LimitMs)]
        public void PropertyResolvePlayIdentityOwnershipSanitizationAndAvatarIsolationHoldAcross1000Runs()
        {
            string srcPng = Path.Combine(root, "prop.png");
            File.WriteAllBytes(srcPng, MinimalPng);
            var populatedStore = new AvatarStore(Path.Combine(root, "prop-populated"));
            var entry = populatedStore.ImportAvatar(srcPng);
            var uninitializedStore = new AvatarStore(Path.Combine(root, "prop-uninitialized"));
            const string alphabet = "abCD09 _-é太\0\n\t";

            static string? PickProfileId(Random rng) => rng.Next(5) switch
            {
                0 => null,
                1 => "",
                2 => LocalProfileId,
                3 => ForeignProfileId,
                _ => "not-valid-hex"
            };

            static string? PickName(Random rng) => rng.Next(6) switch
            {
                0 => null,
                1 => "",
                2 => "   \t\n ",
                3 => rng.Next(2) == 0 ? "Nova" : "nova",
                4 => "Mira",
                _ => new string(Enumerable.Range(0, rng.Next(1, 42)).Select(_ => alphabet[rng.Next(alphabet.Length)]).ToArray())
            };

            ColourPickerPropertyKit.ForAll(
                "ResolvePlayIdentity enforces ownership, sanitization, avatar isolation, and directory non-creation",
                91_2026,
                rng => new IdentityCase(PickProfileId(rng), PickProfileId(rng), PickName(rng), rng.Next(2) == 1),
                tc =>
                {
                    var store = tc.SelectImportedAvatar ? populatedStore : uninitializedStore;
                    string? selected = tc.SelectImportedAvatar ? entry.FileName : "missing.png";
                    var resolved = Game.ResolvePlayIdentity(tc.StoredProfileId, tc.CurrentProfileId, tc.CurrentName, store, selected);

                    string normStored = SkinManager.NormalizeProfileId(tc.StoredProfileId);
                    string normCurrent = SkinManager.NormalizeProfileId(tc.CurrentProfileId);
                    bool expectedOwn = normStored.Length > 0 && string.Equals(normStored, normCurrent, StringComparison.OrdinalIgnoreCase);

                    if (resolved.IsOwnPlay != expectedOwn)
                        return new PropertyFailure("ownership mismatch", $"got {resolved.IsOwnPlay}, expected {expectedOwn} for {tc}");
                    if (string.IsNullOrWhiteSpace(resolved.PlayerName) || resolved.PlayerName.Length > SkinManager.MaxPlayerNameLength || resolved.PlayerName.Any(char.IsControl))
                        return new PropertyFailure("unsanitized PlayerName", $"got '{resolved.PlayerName}'");
                    if (!resolved.IsOwnPlay && (resolved.AvatarPath != null || resolved.AvatarWriteTicks != 0L))
                        return new PropertyFailure("other-player avatar leak", $"got AvatarPath='{resolved.AvatarPath}'");
                    if (resolved.IsOwnPlay && tc.SelectImportedAvatar && (resolved.AvatarPath != entry.FullPath || resolved.AvatarWriteTicks != entry.WriteTicks))
                        return new PropertyFailure("own-play avatar missing", $"got '{resolved.AvatarPath}'@{resolved.AvatarWriteTicks}");
                    if (!tc.SelectImportedAvatar && Directory.Exists(uninitializedStore.AvatarsDirectory))
                        return new PropertyFailure("created Avatars/ on read-only lookup", uninitializedStore.AvatarsDirectory);
                    return null;
                },
                ShrinkIdentity);

            static IEnumerable<IdentityCase> ShrinkIdentity(IdentityCase tc)
            {
                if (tc.CurrentName is { Length: > 1 } c) yield return tc with { CurrentName = c[..(c.Length / 2)] };
                if (tc.SelectImportedAvatar) yield return tc with { SelectImportedAvatar = false };
            }
        }
    }
}
