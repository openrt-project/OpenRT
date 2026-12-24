using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Localization;
using OpenRT.Tests.Localization;
using OpenRT.UI.Preview;

namespace OpenRT.Tests
{
    /// <summary>The words of a running play: a frame and a judged note must not build them again.</summary>
    [TestFixture]
    public class PlayTextsTests
    {
        private static readonly HitResult[] Results =
        {
            HitResult.Marvelous, HitResult.Perfect, HitResult.Great, HitResult.Good, HitResult.Bad, HitResult.Miss
        };

        [Test]
        public void AFrameOfAPlayAllocatesNothingForItsWords()
        {
            var countdown = new KeptText(Texts.Play.JumpToNotes);
            var speed = new KeptText(Texts.Play.TypingSpeed);
            int length = 0;
            void Frame()
            {
                for (int i = 0; i < Results.Length; i++) length += JudgmentIndicator.Text(Results[i]).Length;
                length += Texts.Play.MinePopup().Length + Texts.Play.AutomaticPlayBadge().Length + Texts.Play.SpaceBar().Length;
                length += CapsLockIndicator.Text.Length;
                length += countdown.Of(12).Length + speed.Of(84).Length;
            }
            Frame();

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) Frame();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.Zero);
            Assert.That(length, Is.Positive);
        }

        [Test]
        public void AKeptTextIsBuiltAgainOnlyForANewNumberOrNewWords()
        {
            int built = 0;
            var kept = new KeptText(seconds =>
            {
                built++;
                return Texts.Play.RestCountdown(seconds);
            });

            Assert.That(kept.Of(8), Is.EqualTo(Texts.Play.RestCountdown(8)));
            kept.Of(8);
            Assert.That(built, Is.EqualTo(1));
            Assert.That(kept.Of(7), Is.EqualTo(Texts.Play.RestCountdown(7)));
            Assert.That(built, Is.EqualTo(2));

            using var folder = new TextFolder();
            folder.Write("en", "play", "play-rest-countdown = { $seconds } to go\n");
            using (TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { })))
                Assert.That(kept.Of(7), Is.EqualTo("7 to go"));
            Assert.That(built, Is.EqualTo(3));
        }

        [Test]
        public void AJudgedNoteBuildsOnlyTheCountLine()
        {
            var line = new CountLine();
            string text = line.Of(100, 0, 0, 0, 0, 0);

            long limit = 2 * text.Length + 32, least = long.MaxValue;
            // Code the runtime has not compiled fully yet also boxes the numbers, so the leanest round counts.
            for (int round = 0; round < 2000 && least > limit; round++)
            {
                if (round > 0) Thread.Sleep(10);
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 1; i <= 300; i++) text = line.Of(100 + i, 0, 0, 0, 0, 0);
                least = Math.Min(least, (GC.GetAllocatedBytesForCurrentThread() - before) / 300);
            }

            // One string of the line's length: two bytes a letter and the header of a string.
            Assert.That(least, Is.LessThanOrEqualTo(limit));
        }

        [Test]
        public void TheCountLineHoldsTheSixTextsWithTheirNumbers()
        {
            var line = new CountLine();

            Assert.That(line.Of(1807, 214, 31, 8, 2, 1), Is.EqualTo(string.Join("   ",
                Texts.Play.FirstTierCount("1807"), Texts.Play.SecondTierCount("214"), Texts.Play.ThirdTierCount("31"),
                Texts.Play.FourthTierCount("8"), Texts.Play.FifthTierCount("2"), Texts.Play.SixthTierCount("1"))));

            using var folder = new TextFolder();
            folder.Write("en", "play", "play-first-tier-count = { $count } best\n");
            using (TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }, FluentFiles.ReadBuiltIn())))
                Assert.That(line.Of(5, 0, 0, 0, 0, 0), Does.StartWith("5 best   "));
        }
    }
}
