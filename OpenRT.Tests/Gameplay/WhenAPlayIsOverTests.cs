using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.UI.Preview;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// Whether a play that is left before its results is over: it is once no input could change what it scored, by its own
    /// rules and offsets, however long the results still wait. The charts end with a hold from 2750 to 3250 ms, a second later
    /// in RhythmTyper.
    /// </summary>
    [TestFixture]
    public class WhenAPlayIsOverTests
    {
        private const string Osu = "builtin:vsrg-timed-od8";
        private const string Etterna = "builtin:vsrg-continuous-j4";
        private const string RhythmJudge = "builtin:vsrg-rhythm-judge-r7";
        private const string RhythmTyper = "RhythmTyper";

        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        private string root = "";
        private AudioManager audio = null!;
        private PlayToTheEnd? open;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            canvas?.Dispose();
            canvas = null;
        }

        [SetUp]
        public void SetUp()
        {
            if (canvas == null) Assert.Ignore("no Vulkan device to draw with");
            root = Path.Combine(Path.GetTempPath(), "openrt-over-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            audio = new AudioManager(AudioManager.NoSoundDevice);
        }

        [TearDown]
        public void TearDown()
        {
            open?.Dispose();
            open = null;
            audio?.Dispose();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        // A game with the chart of the rules' mode; those of RhythmTyper itself are chosen by its official ratings.
        private (PlayToTheEnd Game, BeatmapSet Set) NewGame(string rules)
        {
            var game = open = new PlayToTheEnd(root, audio, canvas!);
            if (rules == RhythmTyper) game.Rig.Skins.ShowOfficialRatings.Value = true;
            else game.Rig.Get<VsrgSettings>("vsrgSettings").ActiveRulesetId.Value = rules;
            return (game, game.Chart(rules == RhythmTyper ? GameMode.Typing : GameMode.Vsrg));
        }

        private static double EndOf(BeatmapSet set) => set.Difficulties[0].Notes[^1].EffectiveEndTime.TotalMilliseconds;

        private static int KeptAfterLeaving(PlayToTheEnd game)
        {
            game.Rig.Host.ReturnToSongSelect();
            game.Saved();
            return game.ReplayFiles.Count;
        }

        private static int KeptAfterClosing(PlayToTheEnd game)
        {
            game.Close();
            game.Saved();
            return game.ReplayFiles.Count;
        }

        // ---------------------------------------------------------------- not over

        [TestCase(Osu)]
        [TestCase(RhythmTyper)]
        public void AHoldThatCanStillBeLetGoInTimeKeepsThePlayOpen(string rules)
        {
            var (game, set) = NewGame(rules);
            game.Play(set, without: 1);
            // Later than the window of a press, and still within the release window.
            game.MoveTo(EndOf(set) + 170);

            Assert.That(KeptAfterLeaving(game), Is.Zero);
        }

        [TestCase(Osu)]
        [TestCase(Etterna)]
        [TestCase(RhythmJudge)]
        [TestCase(RhythmTyper)]
        public void WithAnAudioOffsetThePlayIsOverThatMuchLater(string rules)
        {
            var (game, set) = NewGame(rules);
            game.Rig.Skins.AudioOffset.Value = 600;
            game.Play(set, without: 1, lateMs: 600);
            // The song is past the hold, which for the player still lasts 400 ms.
            game.MoveTo(EndOf(set) + 200);

            Assert.That(KeptAfterLeaving(game), Is.Zero);
        }

        [TestCase(Osu)]
        [TestCase(Etterna)]
        [TestCase(RhythmJudge)]
        [TestCase(RhythmTyper)]
        public void AGameThatClosesKeepsNoPlayThatIsStillOpen(string rules)
        {
            var (game, set) = NewGame(rules);
            game.Play(set, without: 1);
            // The rules that judge a release leave it open past the end; under the others a hold let go here breaks.
            game.MoveTo(EndOf(set) + (rules is Osu or RhythmJudge or RhythmTyper ? 170 : -250));

            Assert.That(KeptAfterClosing(game), Is.Zero);
        }

        [TestCase(Osu)]
        [TestCase(RhythmTyper)]
        public void ThePlayStandsStillWhileTheGameCloses(string rules)
        {
            var (game, set) = NewGame(rules);
            game.Play(set, without: 2);
            // The window has gone; hiding it takes a while, and the song would run past the last note meanwhile.
            game.Rig.Set("isRunning", false);
            game.SongAt(60_000);
            for (int i = 0; i < 3; i++) game.Rig.Tick();

            Assert.That(KeptAfterClosing(game), Is.Zero);
        }

        // ---------------------------------------------------------------- over

        [Test]
        public void AHoldLetGoSoEarlyThatItIsMissedEndsThePlay()
        {
            var (game, set) = NewGame(Osu);
            game.Play(set, without: 1);
            game.LetGoOfTheLast(set, EndOf(set) - 200);
            game.MoveTo(EndOf(set) - 150);

            Assert.That(KeptAfterLeaving(game), Is.EqualTo(1));
        }

        [TestCase(Osu)]
        [TestCase(Etterna)]
        [TestCase(RhythmJudge)]
        public void AnAvoidedMineEndsThePlayOnceItsTimeIsOver(string rules)
        {
            var (game, set) = NewGame(rules);
            double mine = EndOf(set) + 400;
            set.Difficulties[0].Notes.Add(new HitNote { TypeString = "mine", Column = 0, StartTime = TimeSpan.FromMilliseconds(mine) });
            game.Play(set);
            game.MoveTo(mine + 95);

            Assert.That(KeptAfterLeaving(game), Is.EqualTo(1));
        }

        [TestCase(Etterna)]
        public void AKeyStillDownWhenThePlayIsLeftCountsAsLetGoThere(string rules)
        {
            (long, long, int, int) Kept(bool letGo)
            {
                open?.Dispose();
                var (game, set) = NewGame(rules);
                game.Play(set, without: 1);
                if (letGo) game.LetGoOfTheLast(set, EndOf(set) + 10);
                else game.MoveTo(EndOf(set) + 10);
                Assert.That(KeptAfterLeaving(game), Is.EqualTo(1));
                var play = game.Plays(set).Single();
                return (play.Score, play.R7Score, play.Miss, play.R7Miss);
            }

            var expected = Kept(letGo: true);
            Assert.That(expected.Item4, Is.Zero, "at R7, which times releases, it is in time");

            Assert.That(Kept(letGo: false), Is.EqualTo(expected));
        }

        [Test]
        public void AKeyHeldUntilTheResultsStaysHeldInTheReplay()
        {
            var (game, set) = NewGame(Etterna);
            game.Play(set, without: 1);

            game.ShowResults();
            game.Saved();

            var events = OrtrPackage.Read(game.ReplayFiles.Single()).Replay.Events;
            Assert.That(events[^1].Kind, Is.EqualTo(OrtrEventKind.Press), "nobody let go of it");
        }

        [TestCase(Etterna)]
        public void AHoldHeldPastItsEndEndsThePlayWhereReleasesAreNotTimed(string rules)
        {
            var (game, set) = NewGame(rules);
            game.Play(set, without: 1);
            game.MoveTo(EndOf(set) + 10);

            Assert.That(KeptAfterLeaving(game), Is.EqualTo(1));
        }
    }
}
