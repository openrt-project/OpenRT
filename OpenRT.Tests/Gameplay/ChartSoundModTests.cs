using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Mods;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>What the mods do with a chart's own sounds: every note keeps its own, and none of the song is lost.</summary>
    [TestFixture]
    public class ChartSoundModTests
    {
        private static TimeSpan Ms(int milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

        private static HitNote Tap(byte column, int at, NoteSound? sound) =>
            new() { Column = column, TypeString = "tap", Time = Ms(at), Sound = sound };

        private static HitNote Hold(byte column, int from, int to, NoteSound? sound) =>
            new() { Column = column, TypeString = "hold", RawStartTime = Ms(from), EndTime = Ms(to), Sound = sound };

        private static BeatmapDifficulty Chart(params HitNote[] notes) => new()
        {
            Mode = GameMode.Vsrg,
            KeyCount = 8,
            ScratchMask = 1UL,
            Notes = notes.ToList(),
            Sounds = Enumerable.Range(1, 24).Select(id => new ChartSound(id, $"sound{id}.wav")).ToArray(),
            BackgroundSounds = new[] { new BackgroundSound(Ms(2000).Ticks, 1, 1f) },
            PlaysNoMusic = true
        };

        // Every lane with its own sounds at two times, so that a sound moved to another note would show.
        private static BeatmapDifficulty EveryLane()
        {
            var notes = new List<HitNote>();
            for (byte lane = 0; lane < 8; lane++)
            {
                notes.Add(Tap(lane, 0, new NoteSound(1 + lane, 1f)));
                notes.Add(Hold(lane, 1000, 1500, new NoteSound(9 + lane, 0.5f, 17 + lane, 0.25f)));
            }
            return Chart(notes.ToArray());
        }

        [TestCase(true, false, TestName = "mirror keeps each sound on its note")]
        [TestCase(false, true, TestName = "random keeps each sound on its note")]
        public void AModThatMovesLanesKeepsEachSoundOnItsNote(bool mirror, bool random)
        {
            var source = EveryLane();
            var options = new VsrgTransformOptions { Mirror = mirror, Random = random, RandomSeed = 7 };
            byte[] columns = VsrgChartTransforms.BuildColumnMap(source.KeyCount, source.ScratchMask, options);
            Assert.That(columns, Is.Not.EqualTo(Enumerable.Range(0, 8).Select(i => (byte)i)));

            var moved = VsrgChartTransforms.Apply(source, options);

            var expected = source.Notes.Select(n => (n.StartTime, Column: columns[n.Column], n.Sound));
            Assert.That(moved.Notes.Select(n => (n.StartTime, Column: n.Column, n.Sound)), Is.EquivalentTo(expected));
            Assert.That(moved.Sounds, Is.EqualTo(source.Sounds));
            Assert.That(moved.BackgroundSounds, Is.EqualTo(source.BackgroundSounds));
            Assert.That(moved.PlaysNoMusic, Is.True);
        }

        [Test]
        public void WithoutLongNotesAHoldWithOnlyAnEndSoundBecomesASilentTap()
        {
            var source = Chart(Hold(2, 0, 1000, new NoteSound(0, 0f, 3, 0.5f)));

            var taps = VsrgChartTransforms.Apply(source, new VsrgTransformOptions { NoLongNotes = true });

            Assert.That(taps.Notes.Single().Sound, Is.Null);
            Assert.That(taps.BackgroundSounds, Is.EqualTo(new[]
            {
                new BackgroundSound(Ms(1000).Ticks, 3, 0.5f), new BackgroundSound(Ms(2000).Ticks, 1, 1f)
            }));
        }

        [Test]
        public void WithoutLongNotesAnEndSoundStillPlaysAtItsTime()
        {
            var source = Chart(
                Hold(1, 0, 500, new NoteSound(2, 1f, 3, 0.5f)),
                Hold(2, 0, 2500, new NoteSound(4, 1f)),
                Tap(3, 1000, new NoteSound(5, 1f)),
                new HitNote { Column = 4, TypeString = "mine", Time = Ms(1500) });

            var taps = VsrgChartTransforms.Apply(source, new VsrgTransformOptions { NoLongNotes = true, NoMines = true });

            Assert.Multiple(() =>
            {
                Assert.That(taps.Notes.Select(n => n.Sound),
                    Is.EqualTo(new[] { new NoteSound(2, 1f), new NoteSound(4, 1f), new NoteSound(5, 1f) }));
                Assert.That(taps.BackgroundSounds, Is.EqualTo(new[]
                {
                    new BackgroundSound(Ms(500).Ticks, 3, 0.5f), new BackgroundSound(Ms(2000).Ticks, 1, 1f)
                }));
                Assert.That(source.BackgroundSounds, Has.Count.EqualTo(1));
                Assert.That(source.Notes[0].Sound, Is.EqualTo(new NoteSound(2, 1f, 3, 0.5f)));
            });
        }
    }
}
