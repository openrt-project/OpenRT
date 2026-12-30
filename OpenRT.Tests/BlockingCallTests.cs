using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace OpenRT.Tests
{
    /// <summary>
    /// Nothing that the update or draw thread runs may read a disk or a database, or wait, apart from the calls listed
    /// here with why they are still there. A new one fails: move the work off the thread. An entry that no longer occurs
    /// fails too, so that the list only shrinks.
    /// </summary>
    [TestFixture]
    public class BlockingCallTests
    {
        // Snapshot and performance runs do their slow work inside the ticks on purpose; no player runs them.
        private const string Snapshots = "Game.AdvanceVisualSnapshots";

        private static readonly (string Why, string[] Calls)[] Listed =
        {
            ("The result is taken only once the task has finished, so nothing is waited for.", new[]
            {
                "AccountService.TakeLoaded -> Task`1.get_Result",
                "AccountService.Update -> Task`1.get_Result",
                "ChartSoundLoader.Update -> Task`1.get_Result",
                "Game.TakeOsuLazerFolder -> Task`1.get_Result",
                "Game.UpdateDroppedFiles -> Task`1.get_Result",
                "Game.UpdateSettingsImport -> Task`1.get_Result",
                "MapPreviewPlayer.Play -> Task`1.get_Result",
                "MapPreviewPlayer.Take -> Task`1.get_Result",
                "MapSearch.Update -> Task`1.get_Result",
                "MusicScreen.UpdateDensity -> Task`1.get_Result",
                "OwnedMaps.Look -> Task`1.get_Result",
                "UpdateChecker.TakeAnswer -> Task`1.get_Result"
            }),
            ("One file or folder of the game, once, when the player asks for it: adding a song folder, importing or saving "
                + "a skin or a rule set, exporting a replay, reloading the words or the looks. None grows with the library.", new[]
            {
                "ChartLibrary.ChangeSettings -> File.Copy",
                "ChartLibrary.ChangeSettings -> File.Delete",
                "ChartLibrary.ChangeSettings -> File.WriteAllText",
                "FileReplacement.Move -> Thread.Sleep",
                "FluentFiles.Read -> Directory.GetFiles",
                "FluentFiles.Read -> File.ReadAllText",
                "OrtsPackage.ExtractEntriesSafely -> File.WriteAllBytes",
                "PackageArchive.ReopenSource -> FileStream.new",
                "PackageArchive.Save -> File.Delete",
                "PackageArchive.Save -> FileStream.new",
                "PngFile.Write -> File.Create",
                "ReplayExporter.ExportOrtr -> FileStream.new",
                "ReplayExporter.TryDeleteQuietly -> File.Delete",
                "RhythmRatingModel.Load -> File.ReadAllText",
                "RtSettingsImport.ApplyNewSkin -> File.WriteAllText",
                "RulesetLibrary.DeleteCustom -> File.Delete",
                "RulesetLibrary.TryDeleteQuietly -> File.Delete",
                "RulesetLibrary.TryImportFile -> FileStream.new",
                "RulesetLibrary.WriteCustomAtomically -> FileStream.new",
                "RulesetLibrary.WritePinnedAtomicallyUnlocked -> FileStream.new",
                "SkinArchive.FolderNameFromSkin -> ZipFile.OpenRead",
                "SkinArchive.Remove -> Directory.Delete",
                "SkinArchive.Unpack -> ZipFile.OpenRead",
                "SkinBackups.Create -> File.Copy",
                "SkinBackups.List -> Directory.GetFiles",
                "SkinBackups.Prune -> File.Delete",
                "SkinEditSession.CopyIntoFolder -> File.Copy",
                "SkinEditSession.EnsureDocument -> File.ReadAllText",
                "SkinEditSession.ExportOrts -> File.ReadAllBytes",
                "SkinEditSession.Restore -> File.ReadAllText",
                "SkinEditSession.SameContent -> File.ReadAllBytes",
                "SkinFile.ReadDocument -> File.ReadAllText",
                "SkinFile.WriteArchive -> File.Create",
                "SkinFile.WriteArchive -> File.Delete",
                "SkinFile.WriteText -> File.Delete",
                "SkinFile.WriteText -> FileStream.new",
                "SkinManager.LoadSkinFromDirectory -> File.ReadAllText",
                "SkinManager.TryImportOrtsSkin -> File.Copy",
                "SkinManager.TryImportOrtsSkin -> File.Delete",
                "UiSkinLoader.LoadAll -> Directory.GetFiles",
                "UiSkinLoader.LoadAll -> File.ReadAllText"
            }),
            ("A hitch that is still to be moved off these threads: scores and avatars read when the chart changes, rule "
                + "sets listed, ratings saved after a play, a chart's storyboard and files read when it starts.", new[]
            {
                "ArtImageLoader.Load -> SongFiles.OpenShared",
                "AudioManager.OpenFileStream -> SongFiles.OpenShared",
                "AvatarStore.TryResolveContainedEntry -> File.ResolveLinkTarget",
                "AvatarStore.TryResolveContainedEntry -> FileStream.new",
                "ChartFolderIndex..ctor -> DirectoryInfo.EnumerateFileSystemInfos",
                "DateAddedProvider.Read -> Directory.GetLastWriteTimeUtc",
                "DirectoryOrtbFileSource.TryReadAllBytes -> File.ReadAllBytes",
                "DiskFile.get_Length -> File.OpenHandle",
                "DiskFile.OpenSeekable -> SongFiles.OpenShared",
                "EntryFile.OpenSeekable -> File.Delete",
                "EntryFile.OpenSeekable -> FileStream.new",
                "Game.StoryboardFiles -> Directory.GetFiles",
                "ImageDecoding.ReadShared -> SongFiles.OpenShared",
                "ManiaChartImporter.CanImportDirectory -> Directory.EnumerateFiles",
                "MeasureChartImporter.CanImportDirectory -> Directory.EnumerateFiles",
                "OrtbPackage.WriteFileAtomic -> File.Delete",
                "OrtbPackage.WriteFileAtomic -> FileStream.new",
                "PackageArchive.Open -> SongFiles.OpenShared",
                "PlayStore.GetTopPlaysForChart -> SqliteCommand.ExecuteReader",
                "RatingCache.Write -> File.Delete",
                "RatingCache.Write -> FileStream.new",
                "RatingStore.ExecuteWrite -> TaskAwaiter.GetResult",
                "RulesetLibrary.EnsurePinnedLoadedUnlocked -> FileStream.new",
                "RulesetLibrary.ListAll -> Directory.EnumerateFiles",
                "RtmParser.DeleteUnfinished -> Directory.GetFiles",
                "RtmParser.DeleteUnfinished -> File.Delete",
                "RtmParser.ExtractMediaLocked -> File.ReadAllText",
                "RtmParser.ExtractMediaLocked -> File.WriteAllText",
                "RulesetLibrary.TryLoadContainedEntry -> FileStream.new",
                "SongFiles.Extract -> File.Delete",
                "SongFiles.Extract -> FileStream.new",
                "SongFiles.Open -> SongFiles.OpenShared",
                "StepChartImporter.CanImportDirectory -> Directory.EnumerateFiles",
                "StoryboardCache.TryRead -> File.ReadAllBytes"
            }),
            ("Only in a visual snapshot run, which draws and rates inside the ticks.", new[]
            {
                "RatingCache.Stamp -> DirectoryInfo.EnumerateFiles",
                "RatingCache.WaitForLoad -> Task.Wait",
                "SongArtLoader.Drain -> Thread.Sleep"
            })
        };

        private static MethodBase Method(string name) =>
            typeof(Game).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new MissingMethodException(name);

        [Test]
        public void TheUpdateAndDrawThreadsMakeNoNewBlockingCall()
        {
            var found = new BlockingCallScan(typeof(Game).Assembly).Find(new[] { Method("UpdateStep"), Method("Draw") }, Snapshots);
            var listed = Listed.SelectMany(group => group.Calls).ToHashSet(StringComparer.Ordinal);
            var seen = found.Select(f => $"{f.Method} -> {f.Call}").ToHashSet(StringComparer.Ordinal);

            var added = found.Where(f => !listed.Contains($"{f.Method} -> {f.Call}")).Select(f => $"{f.Method} -> {f.Call}   via {f.Path}");
            var gone = listed.Where(call => !seen.Contains(call)).OrderBy(call => call, StringComparer.Ordinal);

            Assert.Multiple(() =>
            {
                Assert.That(added, Is.Empty,
                    "Work that reads a disk or a database, or waits, is now run by the update or draw thread. Move it to another "
                    + "thread and take its result at a later tick:\n" + string.Join("\n", added));
                Assert.That(gone, Is.Empty, "No longer called there, so remove these from the list:\n" + string.Join("\n", gone));
            });
        }

        // ---------------------------------------------------------------- the scan itself

        private static void Reads() => File.ReadAllText("x");

        private static void ThroughAnother() => Reads();

        private static void InADelegate()
        {
            Action later = () => Thread.Sleep(1);
            later();
        }

        private static void ThroughAnInterface(ISlow slow) => slow.Work();

        private static async Task AfterAnAwait()
        {
            await Task.Run(() => 1);
            File.Delete("x");
        }

        private static Task OnAnotherThread() => Task.Run(() => Directory.GetFiles("x"));

        private interface ISlow
        {
            void Work();
        }

        private sealed class Slow : ISlow
        {
            public void Work() => File.OpenRead("x").Dispose();
        }

        [TestCase(nameof(ThroughAnother), "BlockingCallTests.Reads -> File.ReadAllText")]
        [TestCase(nameof(InADelegate), "BlockingCallTests.InADelegate -> Thread.Sleep")]
        [TestCase(nameof(ThroughAnInterface), "Slow.Work -> File.OpenRead")]
        [TestCase(nameof(AfterAnAwait), "BlockingCallTests.AfterAnAwait -> File.Delete")]
        [TestCase(nameof(OnAnotherThread), null)]
        public void TheScanFollowsWhatTheThreadRunsAndNothingItHandsOff(string start, string? expected)
        {
            var root = typeof(BlockingCallTests).GetMethod(start, BindingFlags.NonPublic | BindingFlags.Static)!;

            var found = new BlockingCallScan(typeof(BlockingCallTests).Assembly).Find(new[] { root });

            Assert.That(found.Select(f => $"{f.Method} -> {f.Call}"), Is.EqualTo(expected == null ? Array.Empty<string>() : new[] { expected }));
        }
    }
}
