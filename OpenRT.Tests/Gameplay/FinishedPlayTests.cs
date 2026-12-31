using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Storage;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// A play with nothing left to judge is finished: it is saved whatever the player does before the results come up, as if
    /// they had been shown. One left before that is not saved.
    /// </summary>
    [TestFixture]
    public class FinishedPlayTests
    {
        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        private string root = "";
        private AudioManager audio = null!;
        private readonly List<PlayToTheEnd> games = new();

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
            root = Path.Combine(Path.GetTempPath(), "openrt-finished-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            audio = new AudioManager(AudioManager.NoSoundDevice);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var game in games) game.Dispose();
            games.Clear();
            audio?.Dispose();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private PlayToTheEnd NewGame()
        {
            var game = new PlayToTheEnd(root, audio, canvas!);
            games.Add(game);
            return game;
        }

        public enum Next { Retry, LeaveFromPause, Leave }

        private static void Go(PlayToTheEnd game, Next next)
        {
            switch (next)
            {
                case Next.Retry:
                    game.Rig.RetryNow();
                    Assert.That(game.Rig.Screen, Is.EqualTo(ScreenState.Gameplay));
                    return;
                case Next.LeaveFromPause:
                    game.Rig.Skins.InstantPause.Value = true;
                    game.Rig.Tap(Key.Escape);
                    Assert.That(game.Rig.Get<bool>("paused"), Is.True);
                    break;
            }
            game.Rig.Host.ReturnToSongSelect();
            Assert.That(game.Rig.Screen, Is.EqualTo(ScreenState.SongSelect));
        }

        [Test]
        public void AFinishedPlayIsSavedWhateverComesNext([Values(GameMode.Typing, GameMode.Vsrg)] GameMode mode, [Values] Next next)
        {
            var shown = NewGame();
            var set = shown.Chart(mode);
            shown.Play(set);
            shown.ShowResults();
            shown.Saved();
            var expected = shown.Plays(set).Single();
            Assert.That((expected.Miss, expected.MaxCombo), Is.EqualTo((0, expected.MaxCombo)), "every note was hit");

            // The last input has only just been given: the window of the last note is still open.
            var game = NewGame();
            game.Rig.Skins.PlayerProfileId.Value = shown.Rig.Skins.PlayerProfileId.Value;
            game.Play(set);
            Assert.That(game.Rig.Get<double>("resultsDueMs"), Is.NaN);
            Go(game, next);
            game.Saved();

            var kept = game.Plays(set);
            Assert.That(kept, Has.Count.EqualTo(1));
            Assert.Multiple(() =>
            {
                Assert.That((kept[0].Score, kept[0].AccuracyE5, kept[0].MaxCombo, kept[0].Miss, kept[0].R7Score, kept[0].RhythmScore),
                    Is.EqualTo((expected.Score, expected.AccuracyE5, expected.MaxCombo, expected.Miss, expected.R7Score, expected.RhythmScore)));
                Assert.That(game.ReplayFiles, Has.Count.EqualTo(1));
                // A pause is a part of the replay.
                if (next != Next.LeaveFromPause) Assert.That(game.OnlyReplay(), Is.EqualTo(shown.OnlyReplay()));
            });
        }

        [Test]
        public void APlayWhoseLastNotesWereMissedIsSavedOnceTheirTimeIsOver([Values(GameMode.Typing, GameMode.Vsrg)] GameMode mode)
        {
            var game = NewGame();
            var set = game.Chart(mode);
            game.Play(set, without: 2);
            game.MoveTo(60_000);
            Assert.That(game.Rig.Screen, Is.EqualTo(ScreenState.Gameplay), "the results have not come up yet");

            Go(game, Next.Leave);
            game.Saved();

            Assert.That(game.Plays(set).Select(play => play.Miss > 0), Is.EqualTo(new[] { true }));
        }

        [Test]
        public void APlayLeftBeforeItsLastNoteIsJudgedIsNotSaved(
            [Values(GameMode.Typing, GameMode.Vsrg)] GameMode mode, [Values] Next next, [Values(1, 2)] int without)
        {
            var game = NewGame();
            var set = game.Chart(mode);
            // Without its last input the hold at the end is still held; without two it was never pressed.
            game.Play(set, without);

            Go(game, next);
            game.Saved();

            Assert.That((game.Plays(set).Count, game.ReplayFiles.Count), Is.EqualTo((0, 0)));
        }

        [Test]
        public void AFinishedPlayIsSavedWhenTheGameCloses([Values(GameMode.Typing, GameMode.Vsrg)] GameMode mode)
        {
            var game = NewGame();
            game.Play(game.Chart(mode));

            game.Close();
            // Closing waits for the save for a while only, so on a slow machine it can end a little later.
            game.Saved();

            Assert.That(game.ReplayFiles, Has.Count.EqualTo(1));
        }

        [Test]
        public void APlayIsSavedOnceAlsoWhenItsResultsWereShown([Values] Next next)
        {
            if (next == Next.LeaveFromPause) Assert.Pass("the results have no pause");
            var game = NewGame();
            var set = game.Chart(GameMode.Vsrg);
            game.Play(set);
            game.ShowResults();
            if (next == Next.Retry) game.Rig.Tap(Key.R);
            else game.Rig.Host.ReturnToSongSelect();
            for (int i = 0; i < 40 && game.Rig.Screen == ScreenState.Results; i++) game.Rig.Advance(10);
            game.Saved();

            Assert.That((game.Plays(set).Count, game.ReplayFiles.Count), Is.EqualTo((1, 1)));
        }

        [Test]
        public void AWatchedReplayIsNotSavedAgain()
        {
            var game = NewGame();
            var set = game.Chart(GameMode.Vsrg);
            game.Play(set);
            game.ShowResults();
            game.Saved();
            game.Rig.Call("PerformResultsAction", PlayResult.WatchReplayAction);
            Assert.That(game.Rig.Game.IsWatchingReplay, Is.True);
            game.MoveTo(60_000);

            Go(game, Next.Leave);
            game.Saved();

            Assert.That((game.Plays(set).Count, game.ReplayFiles.Count), Is.EqualTo((1, 1)));
        }
    }
}
