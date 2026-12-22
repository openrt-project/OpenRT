using System.Numerics;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Gameplay.Typing;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    /// <summary>The keyboard's highest point on the 1080p canvas, which the typing boxes keep their time bars clear of.</summary>
    [TestFixture]
    public class KeyboardReachTopTests
    {
        private static BeatmapDifficulty Chart(params string[] keys)
        {
            var diff = new BeatmapDifficulty { Name = "Reach" };
            for (int i = 0; i < keys.Length; i++)
                diff.Notes.Add(new HitNote { Key = keys[i], StartTime = ChartTime.FromMilliseconds(100_000 + i * 500), TypeString = "tap" });
            return diff;
        }

        private static (PlayfieldDrawable Playfield, SkinManager Skins) Playfield(params string[] keys)
        {
            var skins = new SkinManager("TestSkins");
            var playfield = new PlayfieldDrawable(skins, new AudioManager(), new ScoreProcessor());
            playfield.LoadDifficulty(Chart(keys.Length == 0 ? new[] { "A" } : keys));
            return (playfield, skins);
        }

        private static float ReachTop(PlayfieldDrawable playfield, float width = 1920f, float height = 1080f)
        {
            playfield.Keyboard.UpdateLayout(new Vector2(width, height), Vector2.Zero);
            Assert.That(playfield.Keyboard.TryGetCanvasReachTop(out float top), Is.True);
            return top;
        }

        [Test]
        public void TheReachIsNotKnownBeforeTheFirstLayoutPass()
        {
            var (playfield, _) = Playfield();

            Assert.That(playfield.Keyboard.TryGetCanvasReachTop(out _), Is.False);
        }

        [TestCase(1920f, 1080f)]
        [TestCase(1280f, 720f)]
        [TestCase(2560f, 1080f)]
        public void TheDefaultKeyboardReachesTheDefaultTopAtEveryWindowSize(float width, float height)
        {
            var (playfield, _) = Playfield();

            Assert.That(ReachTop(playfield, width, height), Is.EqualTo(TypingBoxLayout.DefaultKeyboardTop).Within(0.01f));
        }

        [Test]
        public void TheReachIsTheTopRowLessAPressedKeysGlow()
        {
            Assert.That(450f - KeyGeometry.PressHaloPad(130f, 1f), Is.EqualTo(434.4f).Within(0.001f));
            Assert.That(KeyGeometry.PressHaloPad(130f, 0.5f), Is.EqualTo(7.8f).Within(0.001f));
        }

        [Test]
        public void TheOffsetMovesTheReach()
        {
            var (playfield, skins) = Playfield();
            skins.OffsetY.Value = -30f;

            Assert.That(ReachTop(playfield), Is.EqualTo(404.4f).Within(0.01f));
        }

        [Test]
        public void ALargerKeySizeReachesFartherUpBecauseItsGlowIsWider()
        {
            var (playfield, skins) = Playfield();
            skins.KeySize.Value = 2f;

            Assert.That(ReachTop(playfield), Is.EqualTo(418.8f).Within(0.01f));
        }

        [TestCase("SPACE")]
        [TestCase("1")]
        public void AnExtraRowShiftsTheReachBecauseTheLayoutIsLive(string key)
        {
            var (playfield, _) = Playfield(key, "Q");

            // Rhythm Typer's layout moves the whole keyboard down by a tenth of the key pitch when a number row or a space bar is shown.
            Assert.That(ReachTop(playfield), Is.EqualTo(434.4f + 0.1f * 145f).Within(0.01f));
        }
    }
}
