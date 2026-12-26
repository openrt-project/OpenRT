using NUnit.Framework;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    [TestFixture]
    public class SongListScrollTests
    {
        private const float Pitch = 100f;
        private const float ListHeight = 500f;

        [Test]
        public void TheFirstSelectionIsCentredAtOnce()
        {
            var scroll = new SongListScroll();

            scroll.Follow(selected: 20, totalRows: 100, Pitch, ListHeight);

            Assert.That(scroll.Position, Is.EqualTo(20 * Pitch - (ListHeight - Pitch) / 2f));
            Assert.That(scroll.Window(Pitch), Is.EqualTo((18, 0f)), "two rows above the selected one");
        }

        [Test]
        public void ALaterSelectionIsEasedTowards()
        {
            var scroll = new SongListScroll();
            scroll.Follow(20, 100, Pitch, ListHeight);
            float start = scroll.Position;

            scroll.Follow(21, 100, Pitch, ListHeight);
            scroll.Update(16.0);

            Assert.That(scroll.Position, Is.GreaterThan(start).And.LessThan(scroll.Target));
            // One step covers at most 250 ms, so a stalled frame does not make the list jump.
            for (int frame = 0; frame < 8; frame++) scroll.Update(250.0);
            Assert.That(scroll.Position, Is.EqualTo(scroll.Target));
        }

        [Test]
        public void TheListIsEasingFromASelectionChangeUntilItReachesTheTarget()
        {
            var scroll = new SongListScroll();
            scroll.Follow(20, 100, Pitch, ListHeight);
            Assert.That(scroll.IsEasing, Is.False, "the first selection is jumped to");

            scroll.Follow(21, 100, Pitch, ListHeight);
            Assert.That(scroll.IsEasing, Is.True);
            for (int frame = 0; frame < 8; frame++) scroll.Update(250.0);

            Assert.That(scroll.IsEasing, Is.False);
        }

        [Test]
        public void ADragEndsTheEase()
        {
            var scroll = new SongListScroll();
            scroll.Follow(20, 100, Pitch, ListHeight);
            scroll.Follow(30, 100, Pitch, ListHeight);

            scroll.DragBy(10f, 100, Pitch, ListHeight);

            Assert.That(scroll.IsEasing, Is.False);
        }

        [Test]
        public void TheListNeverScrollsPastItsEnds()
        {
            var scroll = new SongListScroll();
            scroll.Follow(0, 100, Pitch, ListHeight);
            Assert.That(scroll.Target, Is.EqualTo(0f), "the first row cannot be centred, so the top stays at the top");

            scroll.Follow(99, 100, Pitch, ListHeight);
            Assert.That(scroll.Target, Is.EqualTo(100 * Pitch - ListHeight), "the last row sits at the bottom");

            scroll.ScrollBy(50, 100, Pitch, ListHeight);
            Assert.That(scroll.Target, Is.EqualTo(100 * Pitch - ListHeight));
        }

        [Test]
        public void TheWheelMovesTheListUntilTheSelectionChanges()
        {
            var scroll = new SongListScroll();
            scroll.Follow(50, 100, Pitch, ListHeight);
            float centred = scroll.Target;

            scroll.ScrollBy(3, 100, Pitch, ListHeight);
            scroll.Follow(50, 100, Pitch, ListHeight);
            Assert.That(scroll.Target, Is.EqualTo(centred + 3 * Pitch), "the same selection does not pull the list back");

            scroll.Follow(51, 100, Pitch, ListHeight);
            Assert.That(scroll.Target, Is.EqualTo(centred + Pitch), "a new selection is centred again");
        }

        [Test]
        public void ADragMovesTheListAtOnceFromWhereItIsDrawn()
        {
            var scroll = new SongListScroll();
            scroll.Follow(20, 100, Pitch, ListHeight);
            float start = scroll.Position;

            bool moved = scroll.DragBy(-37f, 100, Pitch, ListHeight);

            Assert.That(moved, Is.True);
            Assert.That(scroll.Position, Is.EqualTo(start - 37f));
            Assert.That(scroll.Target, Is.EqualTo(scroll.Position), "no easing is left to pull the list back");
        }

        [Test]
        public void ADragDuringEasingStartsFromTheDrawnPosition()
        {
            var scroll = new SongListScroll();
            scroll.Follow(20, 100, Pitch, ListHeight);
            scroll.Follow(30, 100, Pitch, ListHeight);
            scroll.Update(16.0);
            float drawn = scroll.Position;
            Assert.That(drawn, Is.Not.EqualTo(scroll.Target));

            scroll.DragBy(10f, 100, Pitch, ListHeight);

            Assert.That(scroll.Position, Is.EqualTo(drawn + 10f));
            Assert.That(scroll.Target, Is.EqualTo(scroll.Position));
        }

        [Test]
        public void ADragStopsAtTheEndsAndSaysSo()
        {
            var scroll = new SongListScroll();
            scroll.Follow(0, 100, Pitch, ListHeight);

            Assert.That(scroll.DragBy(-50f, 100, Pitch, ListHeight), Is.False, "already at the top");
            Assert.That(scroll.Position, Is.EqualTo(0f));

            scroll.DragBy(1e6f, 100, Pitch, ListHeight);
            Assert.That(scroll.Position, Is.EqualTo(100 * Pitch - ListHeight));
            Assert.That(scroll.DragBy(50f, 100, Pitch, ListHeight), Is.False, "already at the bottom");
        }

        [Test]
        public void AListRebuiltAroundTheSameSelectionDoesNotPullAFreeScrollBack()
        {
            var scroll = new SongListScroll();
            object selected = new();
            scroll.Follow(selected, 1, 50, 100, Pitch, ListHeight);
            scroll.ScrollBy(-20, 100, Pitch, ListHeight);
            scroll.Update(16.0);
            float target = scroll.Target, drawn = scroll.Position;

            // The same selection now sits at another row, and the list has gained rows.
            scroll.Follow(selected, 1, 12, 110, Pitch, ListHeight);

            Assert.That(scroll.Target, Is.EqualTo(target));
            Assert.That(scroll.Position, Is.EqualTo(drawn));
        }

        [Test]
        public void ARebuiltListIsKeptInsideItsNewLength()
        {
            var scroll = new SongListScroll();
            object selected = new();
            scroll.Follow(selected, 1, 90, 100, Pitch, ListHeight);
            scroll.ScrollBy(100, 100, Pitch, ListHeight);

            scroll.Follow(selected, 1, 10, 30, Pitch, ListHeight);

            Assert.That(scroll.Target, Is.EqualTo(30 * Pitch - ListHeight));
        }

        [Test]
        public void ANewSelectionOrANewListGenerationCentresAgain()
        {
            var scroll = new SongListScroll();
            object first = new(), second = new();
            scroll.Follow(first, 1, 50, 100, Pitch, ListHeight);
            float centred = scroll.Target;
            scroll.ScrollBy(10, 100, Pitch, ListHeight);

            scroll.Follow(second, 1, 51, 100, Pitch, ListHeight);
            Assert.That(scroll.Target, Is.EqualTo(centred + Pitch), "another difficulty is selected");

            scroll.ScrollBy(10, 100, Pitch, ListHeight);
            scroll.Follow(second, 2, 40, 100, Pitch, ListHeight);
            Assert.That(scroll.Target, Is.EqualTo(40 * Pitch - (ListHeight - Pitch) / 2f), "a search or sort rebuilt the list: the selection is brought into view");
        }

        [Test]
        public void ShiftingRowsMovesTheDrawnPositionAndTheTargetTogether()
        {
            var scroll = new SongListScroll();
            scroll.Follow(50, 100, Pitch, ListHeight);
            float position = scroll.Position, target = scroll.Target;

            scroll.ShiftRows(-3, Pitch);

            Assert.That(scroll.Position, Is.EqualTo(position - 3 * Pitch));
            Assert.That(scroll.Target, Is.EqualTo(target - 3 * Pitch));
        }

        [Test]
        public void AShortListDoesNotScroll()
        {
            var scroll = new SongListScroll();

            scroll.Follow(3, 4, Pitch, ListHeight);

            Assert.That(scroll.Position, Is.EqualTo(0f));
            Assert.That(scroll.Window(Pitch), Is.EqualTo((0, 0f)));
        }

        [Test]
        public void AListThatComesBackAfterAnEmptyOneIsJumpedTo()
        {
            var scroll = new SongListScroll();
            scroll.Follow("before", 0, 20, 100, Pitch, ListHeight);

            scroll.Follow(null, 1, -1, 0, Pitch, ListHeight);
            scroll.Follow("after", 2, 40, 100, Pitch, ListHeight);

            Assert.That(scroll.Position, Is.EqualTo(40 * Pitch - (ListHeight - Pitch) / 2f));
        }

        // A list of thousands of songs is hundreds of thousands of pixels long, and drawing can run thousands of times a
        // second, so one frame moves it by a tiny part of its position.
        private const float LongPitch = 64f;
        private const float LongHeight = 700f;

        [TestCase(240)]
        [TestCase(2000)]
        [TestCase(5000)]
        public void ALongListReachesTheSelectionAtAnyStepLength(int stepsPerSecond)
        {
            var scroll = new SongListScroll();
            scroll.Follow(5000, 10_000, LongPitch, LongHeight);
            scroll.Follow(5010, 10_000, LongPitch, LongHeight);

            for (int i = 0; i < 3 * stepsPerSecond; i++) scroll.Update(1000.0 / stepsPerSecond);

            Assert.That(scroll.IsEasing, Is.False);
            Assert.That(scroll.Position, Is.EqualTo(5010 * LongPitch - (LongHeight - LongPitch) / 2f));
        }

        [Test]
        public void ASlowDragStillMovesALongListInShortSteps()
        {
            var scroll = new SongListScroll();
            scroll.Follow(5000, 10_000, LongPitch, LongHeight);
            float from = scroll.Position;

            bool moved = true;
            for (int i = 0; i < 2000; i++) moved &= scroll.DragBy(0.01f, 10_000, LongPitch, LongHeight);

            Assert.That(moved, Is.True, "a list that does not move reads as having reached its end");
            Assert.That(scroll.Position - from, Is.EqualTo(20f).Within(0.1f));
        }
    }
}
