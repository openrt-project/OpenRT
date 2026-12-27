using System.Numerics;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Storage;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// A finished play that cannot be saved: the results say what is lost and save it again when asked, and what can be kept
    /// is kept.
    /// </summary>
    [TestFixture]
    public class UnsavedPlayTests
    {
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
            UiPainter.Audit = null;
            canvas?.Dispose();
            canvas = null;
        }

        [SetUp]
        public void SetUp()
        {
            if (canvas == null) Assert.Ignore("no Vulkan device to draw with");
            root = Path.Combine(Path.GetTempPath(), "openrt-unsaved-" + Guid.NewGuid().ToString("N"));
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

        private PlayToTheEnd NewGame() => open = new PlayToTheEnd(root, audio, canvas!);

        // Presses the button of the results with the mouse, or reaches it with Tab and presses Enter.
        private static void Press(PlayToTheEnd game, string action, bool withTheMouse)
        {
            var rig = game.Rig;
            rig.Frame();
            var buttons = rig.Get<IReadOnlyList<(string Action, RectangleF Rect)>>("resultsButtons");
            Assert.That(buttons.Select(button => button.Action), Has.Member(action));
            if (withTheMouse)
            {
                var rect = buttons.Single(button => button.Action == action).Rect;
                var middle = new Vector2(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);
                var queue = rig.Get<InputEventQueue>("inputQueue");
                queue.EnqueueMouse(MouseButton.Left, true, middle, rig.Clock);
                queue.EnqueueMouse(MouseButton.Left, false, middle, rig.Clock);
                rig.Tick();
                return;
            }
            var controls = rig.Get<ResultsControls>("resultsControls");
            for (int i = 0; i < buttons.Count && controls.FocusedAction != action; i++) rig.Tap(Key.Tab);
            Assert.That(controls.FocusedAction, Is.EqualTo(action));
            rig.Tap(Key.Enter);
        }

        [Test]
        public void AScoreIsKeptWithoutItsReplayAndTheReplayIsSavedOnRequest(
            [Values(GameMode.Typing, GameMode.Vsrg)] GameMode mode, [Values] bool withTheMouse)
        {
            var game = NewGame();
            var set = game.Chart(mode);
            game.TakeReplaysAway();
            game.Play(set);
            game.ShowResults();
            game.Saved();

            var shown = game.Result!;
            Assert.Multiple(() =>
            {
                Assert.That(shown.SaveNotice, Is.EqualTo(PlaySaveNotice.ReplayUnsaved));
                Assert.That((shown.CanWatchReplay, shown.CanExportReplay), Is.EqualTo((false, false)), "there is no file to watch");
                Assert.That(game.Plays(set).Select(play => (play.Score, play.MaxCombo)), Is.EqualTo(new[] { (shown.Score, shown.MaxCombo) }));
            });

            // The drive is still away: the same is said again, and the button is still there.
            Press(game, PlayResult.SaveAgainAction, withTheMouse);
            game.Saved();
            Assert.That((game.Result!.SaveNotice, game.Plays(set).Count), Is.EqualTo((PlaySaveNotice.ReplayUnsaved, 1)));

            game.BringReplaysBack();
            Press(game, PlayResult.SaveAgainAction, withTheMouse);
            game.Saved();

            Assert.Multiple(() =>
            {
                Assert.That(game.Result!.SaveNotice, Is.EqualTo(PlaySaveNotice.None));
                Assert.That((game.Result!.CanWatchReplay, game.Result!.CanExportReplay), Is.EqualTo((true, true)));
                Assert.That(game.ReplayFiles, Has.Count.EqualTo(1));
                Assert.That(game.Plays(set).Select(play => play.ReplayPath), Is.EqualTo(new[] { game.Result!.ReplayPath }), "one play, with its replay");
                Assert.That(game.Rig.Get<ResultsControls>("resultsControls").FocusedAction, Is.Not.EqualTo(PlayResult.SaveAgainAction));
            });
        }

        [Test]
        public void APlayOfWhichNothingCouldBeSavedIsSavedInFullOnRequest()
        {
            var game = NewGame();
            var set = game.Chart(GameMode.Vsrg);
            game.TakeReplaysAway();
            game.FillDatabase();
            game.Play(set);
            game.ShowResults();
            game.Saved();
            Assert.That((game.Result!.SaveNotice, game.Plays(set).Count), Is.EqualTo((PlaySaveNotice.PlayUnsaved, 0)));

            game.EmptyDatabase();
            game.BringReplaysBack();
            Press(game, PlayResult.SaveAgainAction, withTheMouse: false);
            game.Saved();

            Assert.That((game.Result!.SaveNotice, game.Plays(set).Count, game.ReplayFiles.Count), Is.EqualTo((PlaySaveNotice.None, 1, 1)));
        }

        [Test]
        public void AReplayIsKeptWithoutItsScoreAndTheScoreIsSavedOnRequest()
        {
            var game = NewGame();
            var set = game.Chart(GameMode.Vsrg);
            game.FillDatabase();
            game.Play(set);
            game.ShowResults();
            game.Saved();

            Assert.Multiple(() =>
            {
                Assert.That((game.Result!.SaveNotice, game.Plays(set).Count), Is.EqualTo((PlaySaveNotice.ScoreUnsaved, 0)));
                Assert.That((game.Result!.CanWatchReplay, game.Result!.CanExportReplay), Is.EqualTo((true, true)));
            });

            game.EmptyDatabase();
            Press(game, PlayResult.SaveAgainAction, withTheMouse: true);
            game.Saved();

            Assert.That((game.Result!.SaveNotice, game.Plays(set).Count, game.ReplayFiles.Count), Is.EqualTo((PlaySaveNotice.None, 1, 1)));
            Assert.That(game.Plays(set)[0].ReplayPath, Is.EqualTo(game.Result!.ReplayPath));
        }

        [Test]
        public void AReplayThatIsGoneWhenSavingAgainIsNoLongerOffered()
        {
            var game = NewGame();
            var set = game.Chart(GameMode.Vsrg);
            game.FillDatabase();
            game.Play(set);
            game.ShowResults();
            game.Saved();
            Assert.That((game.Result!.SaveNotice, game.Result!.CanWatchReplay), Is.EqualTo((PlaySaveNotice.ScoreUnsaved, true)));

            // The drive goes, with the replay on it, while the database has room again.
            Directory.Delete(Path.Combine(game.Data, "Replays"), recursive: true);
            game.TakeReplaysAway();
            game.EmptyDatabase();
            Press(game, PlayResult.SaveAgainAction, withTheMouse: false);
            game.Saved();

            Assert.Multiple(() =>
            {
                Assert.That((game.Result!.SaveNotice, game.Plays(set).Count), Is.EqualTo((PlaySaveNotice.ReplayUnsaved, 1)));
                Assert.That((game.Result!.CanWatchReplay, game.Result!.CanExportReplay), Is.EqualTo((false, false)));
            });
        }

        [Test]
        public void AScoreThatIsSavedStaysSavedWhenSavingAgainFailsEverywhere()
        {
            var game = NewGame();
            var set = game.Chart(GameMode.Vsrg);
            game.TakeReplaysAway();
            game.Play(set);
            game.ShowResults();
            game.Saved();
            game.FillDatabase();

            Press(game, PlayResult.SaveAgainAction, withTheMouse: false);
            game.Saved();

            Assert.That((game.Result!.SaveNotice, game.Plays(set).Count), Is.EqualTo((PlaySaveNotice.ReplayUnsaved, 1)));
        }

        [Test]
        public void ASavedScoreFollowsItsReplayToAnotherName()
        {
            var game = NewGame();
            var set = game.Chart(GameMode.Vsrg);
            game.TakeReplaysAway();
            game.Play(set);
            game.ShowResults();
            game.Saved();
            string expected = game.Plays(set).Single().ReplayPath;

            // The drive comes back with a file under the name the score was given.
            game.BringReplaysBack();
            string taken = ReplayPath.ResolveFullPath(game.Data, expected);
            Directory.CreateDirectory(Path.GetDirectoryName(taken)!);
            File.WriteAllText(taken, "another file");
            Press(game, PlayResult.SaveAgainAction, withTheMouse: false);
            game.Saved();

            var row = game.Plays(set).Single();
            Assert.Multiple(() =>
            {
                Assert.That(row.ReplayPath, Is.EqualTo(game.Result!.ReplayPath).And.Not.EqualTo(expected));
                Assert.That(new FileInfo(ReplayPath.ResolveFullPath(game.Data, row.ReplayPath)).Length, Is.EqualTo(row.FileLength));
                Assert.That(game.Result!.SaveNotice, Is.EqualTo(PlaySaveNotice.None));
            });
        }

        [Test]
        public void APlayThatIsSavedSaysNothing()
        {
            var game = NewGame();
            var set = game.Chart(GameMode.Typing);
            game.Play(set);
            game.ShowResults();
            game.Saved();

            Assert.That((game.Result!.SaveNotice, game.Plays(set).Count, game.ReplayFiles.Count), Is.EqualTo((PlaySaveNotice.None, 1, 1)));
            Assert.That(game.Notices(), Is.Empty);
        }

        [Test]
        public void AFailureAfterTheResultsWereLeftIsToldInANotice(
            [Values(PlaySaveOutcome.ReplayUnsaved, PlaySaveOutcome.ScoreUnsaved, PlaySaveOutcome.NothingSaved)] PlaySaveOutcome outcome)
        {
            var game = NewGame();
            var set = game.Chart(GameMode.Vsrg);
            if (outcome != PlaySaveOutcome.ScoreUnsaved) game.TakeReplaysAway();
            if (outcome != PlaySaveOutcome.ReplayUnsaved) game.FillDatabase();
            using var writing = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            try
            {
                // The database is busy, so the save is still under way when the player goes on.
                game.Rig.Get<DatabaseWriteQueue>("dbWriteQueue").TryEnqueue((_, _) =>
                {
                    writing.Set();
                    release.Wait();
                });
                HangGuard.Wait(writing, "the writer to start");
                game.Play(set);
                game.ShowResults();
                game.Rig.Host.ReturnToSongSelect();
            }
            finally
            {
                release.Set();
            }
            game.Saved();

            Assert.That(game.Notices(), Is.EqualTo(new[]
            {
                (Texts.Results.LastPlayTitle(), outcome switch
                {
                    PlaySaveOutcome.ReplayUnsaved => Texts.Results.LastReplayLost(),
                    PlaySaveOutcome.ScoreUnsaved => Texts.Results.LastScoreLater(),
                    _ => Texts.Results.LastPlayLost()
                })
            }));
            Assert.That((game.Plays(set).Count, game.ReplayFiles.Count), Is.EqualTo(
                (outcome == PlaySaveOutcome.ReplayUnsaved ? 1 : 0, outcome == PlaySaveOutcome.ScoreUnsaved ? 1 : 0)));
        }

        [Test]
        public void TheStripShowsItsWholeSentenceInEveryLook()
        {
            var notices = Enum.GetValues<PlaySaveNotice>().Where(notice => notice != PlaySaveNotice.None).ToList();
            var chart = PreviewData.Samples().Charts[0];
            foreach (var mode in Enum.GetValues<ThemeMode>())
            {
                var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = mode });
                foreach (var notice in notices)
                {
                    var result = PreviewSamples.Result() with { SaveNotice = notice };
                    var recorder = new UiTextRecorder();
                    recorder.Begin();
                    UiPainter.Audit = recorder;
                    canvas.Renderer.Begin(canvas.Target.Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
                    PreviewScreens.Results(canvas.Renderer, theme, chart, result, canvas.Images, UiCapture.Width, UiCapture.Height);
                    canvas.Renderer.End(present: false);
                    UiPainter.Audit = null;

                    var texts = recorder.End().Select(text => text.Text).ToList();
                    Assert.That(texts, Has.Member(result.SaveNoticeText), $"{notice} in {mode}");
                    Assert.That(texts.Contains(Texts.Results.SavePlayAgain()), Is.EqualTo(result.CanSaveAgain), $"{notice} in {mode}");
                }
            }
        }
    }
}
