using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Formats;
using OpenRT.Storage;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>Watching a replay while the folder Replays is a link to another place, such as a second drive.</summary>
    [TestFixture]
    public class WatchLinkedReplaysTests
    {
        private string root = "";
        private string data = "";
        private string drive = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-linked-replays-" + Guid.NewGuid().ToString("N"));
            data = Path.Combine(root, "data");
            drive = Path.Combine(root, "drive", "my replays");
            Directory.CreateDirectory(data);
            Directory.CreateDirectory(drive);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private static OrtrReplay Replay() => new()
        {
            Origin = OrtrReplay.OriginOpenRt,
            ChartHash = Enumerable.Repeat((byte)0x5E, NotesIdentity.DigestByteLength).ToArray(),
            PlayedAtUnixSeconds = 1_767_225_600UL,
            GameVersion = "0.1.0",
            Ruleset = OrtrReplay.RulesetOpenRt,
            RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
            RatePermille = 1000,
            WindowsTicks = new long[] { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 },
            ReleaseWindowsTicks = new long[] { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 }
        };

        // Windows lets only some accounts make links.
        private static void Link(Action make)
        {
            try
            {
                make();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                Assert.Ignore("this account cannot make links: " + ex.Message);
            }
        }

        [Test]
        public void AReplayInALinkedReplaysFolderCanBeWatched()
        {
            Link(() => Directory.CreateSymbolicLink(Path.Combine(data, "Replays"), drive));
            var written = ReplayPath.WriteAtomic(data, Replay(), "Paper Satellites");
            Assert.That(Directory.GetFiles(drive, "*.ortr", SearchOption.AllDirectories), Has.Length.EqualTo(1), "it lies on the other drive");

            var loaded = Game.TryLoadReplayForPlayback(data, written.RelativePath, null);

            Assert.That((loaded.Succeeded, loaded.ErrorCode), Is.EqualTo((true, (string?)null)));
            Assert.That(loaded.NormalizedRelativePath, Is.EqualTo(written.RelativePath));
        }

        [Test]
        public void ALinkOutOfTheReplaysFolderIsStillRefused([Values] bool folderIsALink)
        {
            string replays = Path.Combine(data, "Replays");
            if (folderIsALink) Link(() => Directory.CreateSymbolicLink(replays, drive));
            var written = ReplayPath.WriteAtomic(data, Replay(), "Paper Satellites");
            // One place beside the linked folder on the other drive, and one in the data folder but not among the replays.
            string besideTheFolder = Path.Combine(root, "drive", "other.ortr");
            string inTheDataFolder = Path.Combine(data, "other.ortr");
            File.Copy(written.FullPath, besideTheFolder);
            File.Copy(written.FullPath, inTheDataFolder);
            Link(() =>
            {
                File.CreateSymbolicLink(Path.Combine(replays, "one.ortr"), besideTheFolder);
                File.CreateSymbolicLink(Path.Combine(replays, "two.ortr"), inTheDataFolder);
            });

            Assert.Multiple(() =>
            {
                foreach (string path in new[] { "Replays/one.ortr", "Replays/two.ortr", "other.ortr" })
                    Assert.That(Game.TryLoadReplayForPlayback(data, path, null).ErrorCode, Is.EqualTo("ERR_REPLAY_PATH_ESCAPE"), path);
            });
        }
    }
}
