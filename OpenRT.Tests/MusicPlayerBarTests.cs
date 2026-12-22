using System.Numerics;
using OpenRT.Graphics;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    /// <summary>Where the music player sits and what can be clicked in each of its states; none of it needs a renderer.</summary>
    [TestFixture]
    public class MusicPlayerBarTests
    {
        private static readonly RectangleF Box = new(400f, 20f, 620f, 56f);

        private static NowPlaying Song(MusicPlayerState state, bool canPrevious = true, bool canNext = true, double lengthMs = 225_000) =>
            new("Paper Satellites", "The Lantern Club", 13_000, lengthMs, state, canPrevious, canNext);

        private static RectangleF? RegionOf(IReadOnlyList<MusicPlayerHit> hits, MusicPlayerAction action) =>
            hits.Cast<MusicPlayerHit?>().FirstOrDefault(h => h!.Value.Action == action)?.Rect;

        private static Vector2 Centre(RectangleF r) => new(r.X + r.Width / 2f, r.Y + r.Height / 2f);

        [Test]
        public void ThePlayerIsCenteredInTheGapAndAtMostSixHundredTwentyWide()
        {
            var bar = new RectangleF(0f, 30f, 1920f, 48f);

            var placed = MusicPlayerBar.PlaceIn(bar, 190f, 1500f);

            Assert.That(placed.Width, Is.EqualTo(620f));
            Assert.That(placed.Height, Is.EqualTo(56f));
            Assert.That(placed.X + placed.Width / 2f, Is.EqualTo((190f + 1500f) / 2f).Within(0.01f));
            Assert.That(placed.Y + placed.Height / 2f, Is.EqualTo(30f + 24f).Within(0.01f));
        }

        [Test]
        public void ANarrowGapShrinksThePlayerButKeepsItClearOfTheControlsBesideIt()
        {
            var bar = new RectangleF(0f, 0f, 1920f, 48f);

            var placed = MusicPlayerBar.PlaceIn(bar, 300f, 300f + 64f + 400f);

            Assert.That(placed.Width, Is.EqualTo(400f));
            Assert.That(placed.X, Is.EqualTo(332f));
            Assert.That(placed.Right, Is.EqualTo(732f));
        }

        [Test]
        public void AGapUnderTwoHundredSixtyPixelsOfRoomLeavesNoPlayer()
        {
            var bar = new RectangleF(0f, 0f, 1920f, 48f);

            Assert.That(MusicPlayerBar.PlaceIn(bar, 0f, 64f + 259f).Width, Is.Zero);
            Assert.That(MusicPlayerBar.PlaceIn(bar, 0f, 64f + 260f).Width, Is.EqualTo(260f));
        }

        [Test]
        public void ACoverPushesTheButtonsRightOfItAndKeepsTheSeekBarInside()
        {
            var plain = MusicPlayerBar.HitRegions(Box, Song(MusicPlayerState.Playing));
            var covered = MusicPlayerBar.HitRegions(Box, Song(MusicPlayerState.Playing) with { Cover = new PlayerCover(null, false, 1u) });

            var previous = RegionOf(covered, MusicPlayerAction.Previous)!.Value;
            Assert.That(previous.X, Is.GreaterThanOrEqualTo(Box.X + 6f + 40f), "clear of the cover");
            Assert.That(previous.X, Is.GreaterThan(RegionOf(plain, MusicPlayerAction.Previous)!.Value.X));
            var seek = RegionOf(covered, MusicPlayerAction.Seek)!.Value;
            Assert.That(seek.X, Is.GreaterThan(RegionOf(covered, MusicPlayerAction.Next)!.Value.Right));
            Assert.That(seek.Right, Is.LessThanOrEqualTo(Box.Right));
        }

        [Test]
        public void APlayingSongHasThreeButtonsAndASeekBar()
        {
            var hits = MusicPlayerBar.HitRegions(Box, Song(MusicPlayerState.Playing));

            Assert.That(hits.Select(h => h.Action), Is.EquivalentTo(new[]
            {
                MusicPlayerAction.Previous, MusicPlayerAction.PlayPause, MusicPlayerAction.Next, MusicPlayerAction.Seek
            }));
        }

        [Test]
        public void APausedSongClicksTheSameAsAPlayingOne()
        {
            var playing = MusicPlayerBar.HitRegions(Box, Song(MusicPlayerState.Playing));
            var paused = MusicPlayerBar.HitRegions(Box, Song(MusicPlayerState.Paused));

            Assert.That(paused, Is.EqualTo(playing));
        }

        [Test]
        public void ALoadingSongOffersNeitherPlayNorSeek()
        {
            var hits = MusicPlayerBar.HitRegions(Box, Song(MusicPlayerState.Loading));

            Assert.That(hits.Select(h => h.Action), Is.EquivalentTo(new[] { MusicPlayerAction.Previous, MusicPlayerAction.Next }));
        }

        [Test]
        public void NothingToPlayOffersNoPlayAndNoSeekAndOnlyTheButtonsTheModelEnables()
        {
            Assert.That(MusicPlayerBar.HitRegions(Box, Song(MusicPlayerState.NothingToPlay, false, false, 0)), Is.Empty);

            var skipOnly = MusicPlayerBar.HitRegions(Box, Song(MusicPlayerState.NothingToPlay, true, true, 0));
            Assert.That(skipOnly.Select(h => h.Action), Is.EquivalentTo(new[] { MusicPlayerAction.Previous, MusicPlayerAction.Next }));
        }

        [Test]
        public void ADisabledButtonIsNotClickable()
        {
            var hits = MusicPlayerBar.HitRegions(Box, Song(MusicPlayerState.Playing, canPrevious: false, canNext: false));

            Assert.That(hits.Select(h => h.Action), Is.EquivalentTo(new[] { MusicPlayerAction.PlayPause, MusicPlayerAction.Seek }));
        }

        [Test]
        public void ASongOfUnknownLengthHasNoSeekBar()
        {
            var hits = MusicPlayerBar.HitRegions(Box, Song(MusicPlayerState.Playing, lengthMs: 0));

            Assert.That(hits.Select(h => h.Action), Has.No.Member(MusicPlayerAction.Seek));
        }

        [Test]
        public void TheRegionsSitInOrderAcrossThePlayerAndDoNotOverlap()
        {
            var hits = MusicPlayerBar.HitRegions(Box, Song(MusicPlayerState.Playing));
            var previous = RegionOf(hits, MusicPlayerAction.Previous)!.Value;
            var play = RegionOf(hits, MusicPlayerAction.PlayPause)!.Value;
            var next = RegionOf(hits, MusicPlayerAction.Next)!.Value;
            var seek = RegionOf(hits, MusicPlayerAction.Seek)!.Value;

            Assert.That(previous.Right, Is.LessThanOrEqualTo(play.X));
            Assert.That(play.Right, Is.LessThanOrEqualTo(next.X));
            Assert.That(next.Right, Is.LessThan(seek.X));
            Assert.That(seek.Right, Is.LessThanOrEqualTo(Box.Right));
            Assert.That(play.Width, Is.GreaterThan(previous.Width), "the play button is the larger one");
            foreach (var hit in hits) Assert.That(Box.Intersect(hit.Rect).Width, Is.EqualTo(hit.Rect.Width), $"{hit.Action} lies inside the player");
        }

        [Test]
        public void HitTestingFindsTheButtonUnderThePointer()
        {
            var model = Song(MusicPlayerState.Playing);
            var hits = MusicPlayerBar.HitRegions(Box, model);

            foreach (var hit in hits)
                Assert.That(MusicPlayerBar.HitTest(Box, model, Centre(hit.Rect)), Is.EqualTo(hit.Action));
            Assert.That(MusicPlayerBar.HitTest(Box, model, new Vector2(Box.X + 2f, Box.Y + 2f)), Is.Null);
            Assert.That(MusicPlayerBar.HitTest(Box, model, new Vector2(Box.Right + 5f, Box.Y + 28f)), Is.Null);
        }

        [Test]
        public void HitTestingFindsNothingOnADisabledButton()
        {
            var model = Song(MusicPlayerState.Loading);
            var enabledLayout = MusicPlayerBar.HitRegions(Box, Song(MusicPlayerState.Playing));
            var playCentre = Centre(RegionOf(enabledLayout, MusicPlayerAction.PlayPause)!.Value);

            Assert.That(MusicPlayerBar.HitTest(Box, model, playCentre), Is.Null);
        }

        [Test]
        public void TheSeekFractionRunsFromTheBarsFirstPixelToItsLast()
        {
            var seek = RegionOf(MusicPlayerBar.HitRegions(Box, Song(MusicPlayerState.Playing)), MusicPlayerAction.Seek)!.Value;
            float first = seek.X + 8f, last = seek.Right - 8f;

            Assert.That(MusicPlayerBar.SeekFraction(seek, first), Is.Zero);
            Assert.That(MusicPlayerBar.SeekFraction(seek, last), Is.EqualTo(1.0).Within(1e-6));
            Assert.That(MusicPlayerBar.SeekFraction(seek, (first + last) / 2f), Is.EqualTo(0.5).Within(1e-6));
            Assert.That(MusicPlayerBar.SeekFraction(seek, seek.X - 50f), Is.Zero, "a drag past the left end holds at the start");
            Assert.That(MusicPlayerBar.SeekFraction(seek, seek.Right + 500f), Is.EqualTo(1.0), "a drag past the right end holds at the end");
        }

        [Test]
        public void AnEmptyRectangleHasNothingToClick()
        {
            Assert.That(MusicPlayerBar.HitRegions(new RectangleF(0f, 0f, 0f, 0f), Song(MusicPlayerState.Playing)), Is.Empty);
        }

        [Test]
        public void ALongSongKeepsItsHoursInsideTheTimeSlots()
        {
            var hits = MusicPlayerBar.HitRegions(Box, Song(MusicPlayerState.Playing, lengthMs: 3_723_000));
            var short_ = MusicPlayerBar.HitRegions(Box, Song(MusicPlayerState.Playing));

            Assert.That(RegionOf(hits, MusicPlayerAction.Seek)!.Value.Width, Is.LessThan(RegionOf(short_, MusicPlayerAction.Seek)!.Value.Width));
        }
    }
}
