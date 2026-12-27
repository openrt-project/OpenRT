using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Input;
using OpenRT.Skinning;

namespace OpenRT.Tests.Gameplay
{
    [TestFixture]
    public class VsrgFrameReuseTests
    {
        private string root = "";
        private SkinManager skins = null!;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-vsrg-frame-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            skins = new SkinManager(Path.Combine(root, "Skins"));
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        [TestCase(1280, 720)]
        [TestCase(200, 100)]
        public void AnUpdateWithNothingChangedKeepsTheLayoutAndAllocatesNothing(int width, int height)
        {
            var playfield = new VsrgPlayfieldDrawable(skins, new ScoreProcessor());
            playfield.UpdateLayout(width, height);
            var first = playfield.Layout;
            playfield.UpdateLayout(width, height);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
                playfield.UpdateLayout(width, height);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.Zero);
            Assert.That(playfield.Layout, Is.SameAs(first));
        }

        private static IEnumerable<TestCaseData> LayoutInputChanges()
        {
            static TestCaseData Change(string name, Action<VsrgPlayfieldDrawable, VsrgSkinData> change) =>
                new TestCaseData(change).SetName($"{{m}}({name})");

            yield return Change("split playfield", (playfield, _) => playfield.SplitPlayfield = false);
            yield return Change("note height", (_, skin) => skin.NoteHeight += 4f);
            yield return Change("note height, barely", (_, skin) => skin.NoteHeight += 0.005f);
            yield return Change("column width", (_, skin) => skin.ColumnWidth = 100f);
            yield return Change("column spacing", (_, skin) => skin.ColumnSpacing += 4f);
            yield return Change("receptor position", (_, skin) => skin.ReceptorPosition -= 0.1f);
            yield return Change("scratch width", (_, skin) => skin.ScratchWidthMultiplier += 0.2f);
            yield return Change("note shape", (_, skin) => skin.NoteShape = "circle");
            yield return Change("skin scroll direction", (_, skin) => skin.ScrollDirection = skin.IsUpscroll ? "down" : "up");
            yield return Change("player scroll direction", (playfield, _) => playfield.Upscroll = true);
            yield return Change("scratch side", (playfield, _) => playfield.ScratchSide = ScratchSide.Right);
            yield return Change("scroll speed", (playfield, _) => playfield.ScrollPixelsPerSecond += 100.0);
            yield return Change("scroll speed, barely", (playfield, _) => playfield.ScrollPixelsPerSecond += 0.005);
        }

        [TestCaseSource(nameof(LayoutInputChanges))]
        public void AnUpdateAfterAnInputChangedInPlaceReplacesTheLayout(Action<VsrgPlayfieldDrawable, VsrgSkinData> change)
        {
            var playfield = new VsrgPlayfieldDrawable(skins, new ScoreProcessor());
            // A height the skin names, for the changes to it to start from.
            skins.CurrentVsrgSkin.Value.Vsrg!.NoteHeight = 28f;
            playfield.UpdateLayout(1280, 720);
            var first = playfield.Layout;

            change(playfield, skins.CurrentVsrgSkin.Value.Vsrg!);
            playfield.UpdateLayout(1280, 720);
            var second = playfield.Layout;

            Assert.That(second, Is.Not.SameAs(first));
            playfield.UpdateLayout(1280, 720);
            Assert.That(playfield.Layout, Is.SameAs(second));
        }

        [Test]
        public void LoadingAChartLaysOutAgain()
        {
            var playfield = new VsrgPlayfieldDrawable(skins, new ScoreProcessor());
            playfield.UpdateLayout(1280, 720);
            var first = playfield.Layout;

            playfield.LoadDifficulty(new BeatmapDifficulty { Name = "Seven", KeyCount = 7 });

            Assert.That(playfield.Layout, Is.Not.SameAs(first));
            Assert.That(playfield.Layout.KeyCount, Is.EqualTo(7));
        }

        [Test]
        public void TheCentreComboIsLaidOutOnlyForANewValueOrGlyphSource()
        {
            var playfield = new VsrgPlayfieldDrawable(skins, new ScoreProcessor());
            var glyphs = new RecordingGlyphSource();

            var text = playfield.ComposeCombo(glyphs, 128);
            Assert.That(text.Text, Is.EqualTo("128"));
            int laidOut = glyphs.CharacterAdvanceCalls;
            Assert.That(laidOut, Is.Positive);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
                playfield.ComposeCombo(glyphs, 128);
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
            Assert.That(glyphs.CharacterAdvanceCalls, Is.EqualTo(laidOut));

            // Every digit once, then any combo: no layout and, the pieces' glyphs being kept, no memory.
            playfield.ComposeCombo(glyphs, 3456790);
            laidOut = glyphs.CharacterAdvanceCalls;
            long least = long.MaxValue;
            // The runtime allocates once or twice while it is still compiling the calls, so the leanest round counts.
            for (int round = 0; round < 40 && least > 0; round++)
            {
                if (round > 0) Thread.Sleep(50);
                before = GC.GetAllocatedBytesForCurrentThread();
                for (int combo = 1000; combo < 2000; combo++)
                    playfield.ComposeCombo(glyphs, combo);
                least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            }
            Assert.That(least, Is.Zero);
            Assert.That(glyphs.CharacterAdvanceCalls, Is.EqualTo(laidOut));
            Assert.That(playfield.ComposeCombo(glyphs, 129).Text, Is.EqualTo("129"));

            var other = new RecordingGlyphSource();
            playfield.ComposeCombo(other, 129);
            Assert.That(other.CharacterAdvanceCalls, Is.Positive);
            Assert.That(glyphs.TextRequests, Is.Empty, "no texture is drawn for a whole combo value");
        }

        [Test]
        public void TheCentreComboIsAsWideAsTheWholeTextWithinAPixel()
        {
            var playfield = new VsrgPlayfieldDrawable(skins, new ScoreProcessor());
            var glyphs = new RecordingGlyphSource();

            foreach (int combo in Enumerable.Range(1, 30).Concat(new[] { 99, 100, 111, 142, 777, 1000, 1111, 4096, 9999 }))
            {
                var text = playfield.ComposeCombo(glyphs, combo);
                Assert.That(
                    text.Width,
                    Is.EqualTo(RecordingGlyphSource.WholeTextureWidth(combo.ToString(), 36f, true)).Within(1.0),
                    $"combo {combo}");
            }
        }

        private static void AssertMatchesFreshResolve(VsrgSkinStyleCache cache, SkinData? skin, KeymodeKey keymode, string after)
        {
            var kept = cache.Resolve(skin, keymode);
            var fresh = VsrgPlayfieldDrawable.ResolveSkinStyle(skin, keymode);
            Assert.That(kept with { ColumnColors = fresh.ColumnColors }, Is.EqualTo(fresh), after);
            Assert.That(kept.ColumnColors, Is.EqualTo(fresh.ColumnColors), after);
        }

        private static object ChangedValue(Type type, object? current)
        {
            if (type == typeof(float)) return (float)current! + 0.5f;
            if (type == typeof(bool)) return !(bool)current!;
            if (type == typeof(string)) return string.Equals(current as string, "#102030") ? "#405060" : "#102030";
            throw new InvalidOperationException($"ERR_TEST_UNHANDLED_SKIN_PROPERTY: {type.Name}");
        }

        // Walks the skin's properties, so a value added to the skin and read by the style is covered without naming it here.
        [Test]
        public void AStyleFollowsEveryValueOfTheSkinEditedInPlace()
        {
            var skin = new SkinData { Vsrg = VsrgSkinData.CreateDefault() };
            var keymode = KeymodeKey.Vsrg(4);
            var cache = new VsrgSkinStyleCache();
            AssertMatchesFreshResolve(cache, skin, keymode, "at first");

            var properties = typeof(VsrgSkinData).GetProperties()
                .Where(p => p.CanWrite && (p.PropertyType == typeof(float) || p.PropertyType == typeof(bool) || p.PropertyType == typeof(string)))
                .ToList();
            Assert.That(properties, Has.Count.GreaterThan(15));
            foreach (var property in properties)
            {
                property.SetValue(skin.Vsrg, ChangedValue(property.PropertyType, property.GetValue(skin.Vsrg)));
                AssertMatchesFreshResolve(cache, skin, keymode, property.Name);
            }

            skin.Vsrg!.NoteShape = "diamond";
            AssertMatchesFreshResolve(cache, skin, keymode, "note shape");
            Assert.That(cache.Resolve(skin, keymode).NoteShape, Is.EqualTo("diamond"));
        }

        [Test]
        public void AStyleFollowsThePaletteTheKeymodeAndTheSkin()
        {
            var skin = new SkinData { Vsrg = VsrgSkinData.CreateDefault() };
            var four = KeymodeKey.Vsrg(4);
            var cache = new VsrgSkinStyleCache();
            AssertMatchesFreshResolve(cache, skin, four, "at first");

            skin.Vsrg!.ColumnColors["4K"][2] = "#010203";
            AssertMatchesFreshResolve(cache, skin, four, "an entry written in place");
            Assert.That(cache.Resolve(skin, four).ColumnColors[2], Is.EqualTo(Colour4.FromHex("#010203")));

            skin.Vsrg.ColumnColors["4K"].RemoveRange(2, 2);
            AssertMatchesFreshResolve(cache, skin, four, "a palette cut short");

            skin.Vsrg.ColumnColors = new Dictionary<string, List<string>> { ["4K"] = new() { "#111111", "#222222" } };
            AssertMatchesFreshResolve(cache, skin, four, "a new palette map");

            skin.Vsrg.ColumnColors.Clear();
            AssertMatchesFreshResolve(cache, skin, four, "no palette");

            AssertMatchesFreshResolve(cache, skin, KeymodeKey.Vsrg(7), "seven keys");
            AssertMatchesFreshResolve(cache, skin, KeymodeKey.Vsrg(8, 1UL), "a scratch lane");
            AssertMatchesFreshResolve(cache, skin, KeymodeKey.Vsrg(8), "the same lane count without one");

            var other = new SkinData { Vsrg = VsrgSkinData.CreateDefault() };
            other.Vsrg!.MineColor = "#ABCDEF";
            AssertMatchesFreshResolve(cache, other, four, "another skin");
            skin.Vsrg = null;
            AssertMatchesFreshResolve(cache, skin, four, "a skin without a lane section");
            AssertMatchesFreshResolve(cache, null, four, "no skin");
        }

        [Test]
        public void AnUnchangedStyleIsHandedBackWithoutAllocating()
        {
            var skin = new SkinData { Vsrg = VsrgSkinData.CreateDefault() };
            var keymode = KeymodeKey.Vsrg(8, 1UL);
            var cache = new VsrgSkinStyleCache();
            var first = cache.Resolve(skin, keymode);
            cache.Resolve(skin, keymode);

            long before = GC.GetAllocatedBytesForCurrentThread();
            VsrgResolvedSkinStyle last = first;
            for (int i = 0; i < 1000; i++)
                last = cache.Resolve(skin, keymode);
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
            Assert.That(last.ColumnColors, Is.SameAs(first.ColumnColors));
        }
    }
}
