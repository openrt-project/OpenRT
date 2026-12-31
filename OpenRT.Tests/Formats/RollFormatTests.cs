using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Formats;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Storage;

namespace OpenRT.Tests.Formats
{
    /// <summary>A roll as a kind of its own in maps, in the library and under the chart mods.</summary>
    [TestFixture]
    public class RollFormatTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-roll-fmt-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static OrtmMap Map(GameMode mode, params OrtmNote[] notes) => new()
        {
            Title = "Roll",
            Artist = "Roll",
            Mapper = "Roll",
            Audio = "audio.ogg",
            TimingPoints = { new OrtmTimingPoint { TimeTicks = 0, Bpm = 120 } },
            Charts =
            {
                new OrtmChart
                {
                    Name = "chart",
                    Play = new OrtmPlay
                    {
                        OverallDifficulty = 8,
                        Notes = notes.ToList(),
                        Mode = mode,
                        KeyCount = mode == GameMode.Vsrg ? 4 : FormatKeys.KeyCount
                    }
                }
            }
        };

        private string Saved(OrtmMap map, string? folder = null)
        {
            string path = Path.Combine(folder ?? root, Guid.NewGuid().ToString("N") + ".ortm");
            using (var package = PackageArchive.Create())
            {
                package.SetEntry(OrtmPackage.MapEntryName, OrtmPackage.EncodeMapCbor(map), CompressionLevel.NoCompression);
                package.SetEntry(map.Audio, new byte[] { 1 }, CompressionLevel.NoCompression);
                package.Save(path);
            }
            return path;
        }

        private OrtmReadResult Written(OrtmMap map) => OrtmPackage.Read(Saved(map));

        private static OrtmMap TwoRollsAndAHold() => Map(
            GameMode.Vsrg,
            new OrtmNote(0, 0, OrtmNoteKind.Roll, 500),
            new OrtmNote(0, 1, OrtmNoteKind.Roll, 500),
            new OrtmNote(1000, 2, OrtmNoteKind.Hold, 500));

        [Test]
        public void ARollKeepsItsKindAndLengthThroughAPackage()
        {
            var map = Map(
                GameMode.Vsrg,
                new OrtmNote(0, 0, OrtmNoteKind.Hold, 500),
                new OrtmNote(1000, 1, OrtmNoteKind.Roll, 2000),
                new OrtmNote(4000, 2, OrtmNoteKind.Hold, 700));

            OrtmChart read = Written(map).Map.Charts.Single();

            Assert.That(
                read.Notes.Select(note => (note.Kind, note.StartTicks, note.EndTicks)),
                Is.EqualTo(new[]
                {
                    (OrtmNoteKind.Hold, 0L, 500L),
                    (OrtmNoteKind.Roll, 1000L, 3000L),
                    (OrtmNoteKind.Hold, 4000L, 4700L)
                }));
            Assert.That((byte)OrtmNoteKind.Roll, Is.EqualTo(5));
        }

        [Test]
        public void ARollGivesAnotherChartIdentityThanAHold()
        {
            string hold = Written(Map(GameMode.Vsrg, new OrtmNote(0, 0, OrtmNoteKind.Hold, 500))).Map.Charts[0].ChartHash;
            string roll = Written(Map(GameMode.Vsrg, new OrtmNote(0, 0, OrtmNoteKind.Roll, 500))).Map.Charts[0].ChartHash;

            Assert.That(roll, Is.Not.EqualTo(hold));
        }

        // Note kind 5 is new, so a map says with its minor version that it may hold one; a map without rolls stays as it was.
        [Test]
        public void OnlyAMapWithARollWritesTheMinorVersionOfRolls()
        {
            OrtmMap with = Written(Map(GameMode.Vsrg, new OrtmNote(0, 0, OrtmNoteKind.Roll, 500))).Map;
            OrtmMap without = Written(Map(GameMode.Vsrg, new OrtmNote(0, 0, OrtmNoteKind.Hold, 500))).Map;

            Assert.That((with.FormatMajorVersion, with.FormatMinorVersion), Is.EqualTo((2, 3)));
            Assert.That((without.FormatMajorVersion, without.FormatMinorVersion), Is.EqualTo((2, 0)));
        }

        // A reader opens a map with a note kind it does not know and leaves out only the charts that use it.
        [Test]
        public void AChartWithAKindOfALaterVersionIsLeftOutAndTheOthersOpen()
        {
            OrtmMap map = TwoRollsAndAHold();
            map.Charts.Add(new OrtmChart { Name = "plain", Mode = GameMode.Vsrg, KeyCount = 4, Notes = { new OrtmNote(0, 0) } });
            byte[] cbor = OrtmPackage.EncodeMapCbor(map);
            // The kinds of the first chart: two rolls and a hold, as a string of three bytes.
            int kinds = cbor.AsSpan().IndexOf(new byte[] { 0x43, 5, 5, 1 });
            Assert.That(kinds, Is.Positive);
            cbor[kinds + 1] = 6;
            string path = Path.Combine(root, "later.ortm");
            using (var package = PackageArchive.Create())
            {
                package.SetEntry(OrtmPackage.MapEntryName, cbor, CompressionLevel.NoCompression);
                package.SetEntry(map.Audio, new byte[] { 1 }, CompressionLevel.NoCompression);
                package.Save(path);
            }

            Assert.That(OrtmPackage.Read(path).Map.Charts.Select(chart => chart.Name), Is.EqualTo(new[] { "plain" }));
        }

        // A library lists charts without making their notes.
        [Test]
        public void AListedChartCountsItsRollsAsALoadedOneDoes()
        {
            OrtmReadResult read = Written(TwoRollsAndAHold());

            foreach (bool loadNotes in new[] { false, true })
            {
                BeatmapDifficulty diff = OrtmPackage.ToBeatmapSet(read, Path.Combine(root, "set.ortm"), loadNotes).Difficulties.Single();
                Assert.That((diff.RollCount, diff.HoldCount, diff.TapCount, diff.NoteCount, diff.Length.Ticks), Is.EqualTo((2, 1, 0, 3, 1500L)), $"{loadNotes}");
            }
        }

        [Test]
        public void TheLibraryKeepsTheRollCountOfAChart()
        {
            string folder = ChartLibrary.ImportDirectory(root);
            Directory.CreateDirectory(folder);
            Saved(TwoRollsAndAHold(), folder);
            using (var database = OpenRtDatabase.Open(root))
                ChartLibrary.LoadAll(root, new LibraryStore(database));

            using var reopened = OpenRtDatabase.Open(root);
            BeatmapDifficulty diff = ChartLibrary.LoadAll(root, new LibraryStore(reopened)).Single().Difficulties.Single();

            Assert.That(diff.IsLoaded, Is.False, "the counts come from the database, not from the file");
            Assert.That((diff.RollCount, diff.HoldCount, diff.NoteCount), Is.EqualTo((2, 1, 3)));
        }

        [Test]
        public void AnExportToRtmWritesRollsAsHoldsAndSaysHowMany()
        {
            string rtm = Path.Combine(root, "out.rtm");

            OrtmConvertResult exported = OrtmConverter.ExportOrtmToRtm(Saved(TwoRollsAndAHold()), rtm);

            Assert.That(exported.Succeeded, Is.True);
            OrtmDiagnostic warning = exported.Warnings.Single(w => w.Code == "ERR_ORTM_EXPORT_ROLL_AS_HOLD");
            Assert.That(warning.Message, Does.StartWith("2 rolls"));
            OrtmConvertResult back = OrtmConverter.ConvertRtmToOrtm(rtm, Path.Combine(root, "back.ortm"));
            Assert.That(back.Succeeded, Is.True);
            Assert.That(
                back.Map!.Charts.Single().Notes.Select(note => (note.Kind, note.EndTicks - note.StartTicks)),
                Is.EqualTo(Enumerable.Repeat((OrtmNoteKind.Hold, 500L), 3)));
        }

        [Test]
        public void ATypingChartCannotHoldARoll()
        {
            var map = Map(GameMode.Typing, new OrtmNote(0, 0, OrtmNoteKind.Roll, 500));

            Assert.That(() => OrtmPackage.EncodeMapCbor(map),
                Throws.TypeOf<InvalidDataException>().With.Message.Contains("ERR_ORTM_CHART_INVALID"));
        }

        [Test]
        public void ARollNeedsALengthAndHasNoFlags()
        {
            Assert.That(() => OrtmPackage.EncodeMapCbor(Map(GameMode.Vsrg, new OrtmNote(0, 0, OrtmNoteKind.Roll))),
                Throws.TypeOf<InvalidDataException>());
            Assert.That(
                () => OrtmPackage.EncodeMapCbor(Map(GameMode.Vsrg,
                    new OrtmNote(0, 0, OrtmNoteKind.Roll, 500, OrtmHoldFlags.CatchEnd))),
                Throws.TypeOf<InvalidDataException>());
        }

        [Test]
        public void ALoadedChartCountsItsRollsAndTheSearchFindsThem()
        {
            var map = Map(
                GameMode.Vsrg,
                new OrtmNote(0, 0, OrtmNoteKind.Roll, 500),
                new OrtmNote(0, 1, OrtmNoteKind.Roll, 500),
                new OrtmNote(1000, 2, OrtmNoteKind.Hold, 500),
                new OrtmNote(2000, 3));

            BeatmapSet set = OrtmPackage.ToBeatmapSet(Written(map), Path.Combine(root, "set.ortm"), loadNotes: true);
            BeatmapDifficulty diff = set.Difficulties.Single();

            Assert.That((diff.NoteCount, diff.TapCount, diff.HoldCount, diff.RollCount), Is.EqualTo((4, 1, 1, 2)));
            Assert.That(diff.Notes[0].Type, Is.EqualTo(NoteType.Roll));
            Assert.That(diff.Notes[0].EffectiveEndTime, Is.EqualTo(TimeSpan.FromTicks(500)));
            Assert.That(FilterMatcher.Matches(FilterQueryParser.Parse("rolls=2"), set, diff), Is.True);
            Assert.That(FilterMatcher.Matches(FilterQueryParser.Parse("rolls>2"), set, diff), Is.False);
            Assert.That(FilterMatcher.Matches(FilterQueryParser.Parse("holds=1"), set, diff), Is.True);

            // A row of the library's index, whose chart is not loaded.
            var row = new DifficultySummary { Mode = GameMode.Vsrg, KeyCount = 4, NoteCount = 4, TapCount = 1, HoldCount = 1, RollCount = 2 };
            Assert.That(FilterMatcher.Matches(FilterQueryParser.Parse("rolls=2"), set.Meta, row), Is.True);
            Assert.That(FilterMatcher.Matches(FilterQueryParser.Parse("rolls=1"), set.Meta, row), Is.False);
        }

        [Test]
        public void MirrorMovesARollAndNoLongNotesMakesItATap()
        {
            var entries = new[] { new VsrgNoteEntry(0, 0, NoteType.Roll, 100, 900) };

            var mirrored = VsrgChartTransforms.ApplyToNoteEntries(entries, 4, 0UL, new VsrgTransformOptions { Mirror = true });
            var flat = VsrgChartTransforms.ApplyToNoteEntries(entries, 4, 0UL, new VsrgTransformOptions { NoLongNotes = true });

            Assert.That((mirrored[0].Column, mirrored[0].Type, mirrored[0].EndTicks), Is.EqualTo(((byte)3, NoteType.Roll, 900L)));
            Assert.That((flat[0].Type, flat[0].EndTicks), Is.EqualTo((NoteType.Tap, 100L)));

            var chart = new BeatmapDifficulty
            {
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                Notes = new List<HitNote>
                {
                    new() { Column = 0, TypeString = "roll", RawStartTime = TimeSpan.FromTicks(100), EndTime = TimeSpan.FromTicks(900) }
                }
            };
            HitNote tapped = VsrgChartTransforms.Apply(chart, new VsrgTransformOptions { NoLongNotes = true }).Notes.Single();
            Assert.That((tapped.Type, tapped.EffectiveEndTime), Is.EqualTo((NoteType.Tap, TimeSpan.FromTicks(100))));
        }
    }
}
