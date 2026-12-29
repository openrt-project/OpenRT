using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Storage;
using OpenRT.UI.Notifications;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// The list of song folders in library.json as a player may have written it by hand: whatever it holds, the game starts
    /// with what can be read of it.
    /// </summary>
    [TestFixture]
    public class SongFolderListTests
    {
        private TestLibraryFolder folder = null!;

        [SetUp]
        public void SetUp() => folder = new TestLibraryFolder();

        [TearDown]
        public void TearDown() => folder.Dispose();

        private string ListPath => Path.Combine(folder.Root, ChartLibrary.SettingsFileName);

        private void WriteList(string text) => File.WriteAllText(ListPath, text, new UTF8Encoding(false));

        // The list as text; "external" stands for the folder that is there.
        private static readonly string[] PartlyRead =
        {
            "{ \"externalFolders\": [ 5, \"external\", { \"path\": \"external\" }, [ \"external\" ], true ] }",
            "{ \"externalFolders\": [ \"a\\u0000b\", \"external\" ] }",
            "{ \"externalFolders\": [ \"written before\" ], \"externalFolders\": [ \"external\" ] }",
            "{ \"chartFolders\": 7, \"externalFolders\": \"external\" }",
            "{ \"chartFolders\": { \"a\": \"b\" }, \"externalFolders\": [ \"external\" ] }"
        };

        private static readonly string[] Unread =
        {
            "",
            "[ \"external\" ]",
            "\"external\"",
            "{ \"externalFolders\": [ \"external\"",
            "{ \"externalFolders\": 5 }",
            "{ \"externalFolders\": true }",
            "{ \"externalFolders\": { \"path\": \"external\" } }",
            "{ \"externalFolders\": [ [ \"external\" ] ] }",
            "{ \"externalFolders\": \"a\\u0000b\" }"
        };

        private static readonly string[] Whole =
        {
            "{ \"externalFolders\": \"external\" }",
            "{ \"externalFolders\": [ \"external\", null, \"\" ] }"
        };

        private static IEnumerable<TestCaseData> Lists()
        {
            foreach (string text in Whole) yield return new TestCaseData(text, true, false);
            foreach (string text in PartlyRead) yield return new TestCaseData(text, true, true);
            foreach (string text in Unread) yield return new TestCaseData(text, false, true);
        }

        [TestCaseSource(nameof(Lists))]
        public void AnyListLetsTheGameStartWithWhatCanBeReadAndThePlayerIsToldOnce(string list, bool named, bool told)
        {
            folder.OsuFolder("song", "Song");
            WriteList(list);
            using var rig = new LibraryGameRig(folder.Root);

            // The settings ask for the folders while the game starts, and the library reads them, here twice.
            Assert.That(ChartLibrary.ExternalFolders(folder.Root), Is.EqualTo(named ? new[] { folder.External } : Array.Empty<string>()));
            for (int read = 0; read < 2; read++)
            {
                rig.Set("libraryApplied", false);
                rig.Call("DiscoverBeatmaps");
                HangGuard.Until(() =>
                {
                    rig.Tick();
                    return rig.Get<bool>("libraryApplied");
                }, "the library to be taken");
            }

            Assert.That(rig.Get<List<BeatmapSet>>("loadedBeatmaps"), Has.Count.EqualTo(named ? 1 : 0));
            var toasts = (IEnumerable<NotificationToast>)ScreenRig.Peek(rig.Get<NotificationOverlay>("notificationOverlay"), "activeToasts")!;
            Assert.That(toasts.Count(toast => toast.Description == Texts.Import.SongFoldersUnreadable()), Is.EqualTo(told ? 1 : 0));
            Assert.That(File.ReadAllText(ListPath), Is.EqualTo(list), "reading leaves the file alone");
        }

        [Test]
        public void ThePlayerIsToldOfAnUnreadListOnceTheSongsAreShown()
        {
            WriteList("");
            using var rig = new LibraryGameRig(folder.Root);
            bool Told() => ((IEnumerable<NotificationToast>)ScreenRig.Peek(rig.Get<NotificationOverlay>("notificationOverlay"), "activeToasts")!)
                .Any(toast => toast.Description == Texts.Import.SongFoldersUnreadable());
            rig.Call("DiscoverBeatmaps");
            HangGuard.Until(() => rig.Get<object?>("pendingLibrary") != null, "the library to be made ready");

            // Another order is asked for, so the library is made ready once more.
            rig.Set("searchSort", SortMode.Mapper);
            rig.Tick();
            Assert.That((rig.Get<bool>("libraryApplied"), Told()), Is.EqualTo((false, false)));
            HangGuard.Until(() =>
            {
                rig.Tick();
                return rig.Get<bool>("libraryApplied");
            }, "the library to be taken");

            Assert.That(Told(), Is.True);
        }

        [TestCaseSource(nameof(PartlyRead))]
        [TestCaseSource(nameof(Unread))]
        public void AddingAFolderKeepsACopyOfWhatCouldNotBeRead(string list)
        {
            WriteList(list);
            string added = Directory.CreateDirectory(Path.Combine(folder.Root, "added")).FullName;
            var before = ChartLibrary.ExternalFolders(folder.Root);

            Assert.That(ChartLibrary.AddExternalFolder(folder.Root, added), Is.True);

            Assert.That(ChartLibrary.ExternalFolders(folder.Root), Is.EqualTo(before.Append(added)));
            bool kept = File.Exists(ListPath + ".bad")
                ? File.ReadAllText(ListPath + ".bad") == list
                : JToken.DeepEquals(JObject.Parse(File.ReadAllText(ListPath))["chartFolders"], JObject.Parse(list)["chartFolders"]);
            Assert.That(kept, Is.True, "what was not read is in the copy, or still in the file");
        }

        [Test]
        public void AListThatCannotBeCopiedIsNotReplaced()
        {
            const string list = "{ \"externalFolders\": [ \"external\"";
            WriteList(list);
            // A folder in the place of the copy keeps it from being made.
            Directory.CreateDirectory(ListPath + ".bad");
            string added = Directory.CreateDirectory(Path.Combine(folder.Root, "added")).FullName;

            Assert.That(() => ChartLibrary.AddExternalFolder(folder.Root, added),
                Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());

            Assert.That(File.ReadAllText(ListPath), Is.EqualTo(list));
        }
    }
}
