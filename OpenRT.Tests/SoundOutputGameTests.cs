using System.Numerics;
using ManagedBass;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using OpenRT.Input;
using OpenRT.Tests.Gameplay;
using OpenRT.Timing;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// A game whose sound output goes away and comes back, or is not there when it starts. The "No sound" device stands for the
    /// output: it is paused, as BASS pauses a device that is unplugged, and does not start again until the test lets it.
    /// </summary>
    [TestFixture, NonParallelizable]
    public class SoundOutputGameTests
    {
        // Long after the menu opened, on the clock of the key presses.
        private const double Later = 1e12;

        // No computer has as many devices.
        private const int NoSuchDevice = 99;

        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        private string root = "";
        private AudioManager audio = null!;
        private PlayToTheEnd? game;
        private SlowOutput? slow;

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
            root = Path.Combine(Path.GetTempPath(), "openrt-output-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS is not available in this test environment");
            game = null;
            slow = null;
        }

        [TearDown]
        public void TearDown()
        {
            slow?.Dispose();
            SlowOutput.WaitForTheEnd(audio);
            AudioManager.DefaultDevice = AudioManager.NoSoundDevice;
            if (audio.IsInitialized)
            {
                Bass.CurrentDevice = AudioManager.NoSoundDevice;
                Bass.Start();
            }
            // A device that is not there leaves BASS's own buffer behind.
            Bass.Configure(ManagedBass.Configuration.DeviceBufferLength, AudioOutput.BufferMs);
            game?.Dispose();
            audio.Dispose();
            Directory.Delete(root, recursive: true);
        }

        private RetryTests.Rig Rig => game!.Rig;
        private PauseMenu Menu => Rig.Get<PauseMenu>("pauseMenu");
        private bool Paused => Rig.Get<bool>("paused");
        private double Position => Rig.LeadIn.CurrentTime;

        private BeatmapSet NewGame(GameMode mode = GameMode.Vsrg)
        {
            if (canvas == null) Assert.Ignore("no Vulkan device to draw with");
            game = new PlayToTheEnd(root, audio, canvas);
            Rig.Skins.InitialDelayMs.Value = 0;
            Rig.Skins.RetryDelayMs.Value = 0;
            return game.Chart(mode);
        }

        // A game that found no output when it started.
        private BeatmapSet NewGameWithoutOutput(GameMode mode = GameMode.Vsrg)
        {
            if (canvas == null) Assert.Ignore("no Vulkan device to draw with");
            audio.Dispose();
            AudioManager.DefaultDevice = NoSuchDevice;
            audio = new AudioManager();
            Assert.That((audio.IsInitialized, audio.HasOutput), Is.EqualTo((false, false)));
            return NewGame(mode);
        }

        private void TakeTheOutputAway()
        {
            audio.RestartDevice = _ => false;
            Bass.CurrentDevice = audio.Device;
            Assert.That(Bass.Pause(), Is.True);
        }

        private void BringTheOutputBack() => audio.RestartDevice = device => AudioOutput.Restart(device);

        // The output stops, and the driver holds up every attempt to start it again.
        private SlowOutput TakeTheOutputAwaySlowly()
        {
            TakeTheOutputAway();
            return slow = new SlowOutput(audio);
        }

        private static double Now => System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        // Ticks as if an hour had passed since the last attempt.
        private void TickMuchLater()
        {
            for (int hour = 1; hour <= 3; hour++)
            {
                Rig.Tick();
                Rig.Call("WatchSoundOutput", Now + hour * 3_600_000.0);
            }
        }

        private void TickUntil(Func<bool> condition, string what) => HangGuard.Until(() =>
        {
            Rig.Tick();
            return condition();
        }, what);

        private void StartPlaying(BeatmapSet set)
        {
            Rig.Start(set);
            TickUntil(() => Rig.Track?.CurrentTime > 100.0, "the song to play");
        }

        private void LoseTheOutput()
        {
            TakeTheOutputAway();
            TickUntil(() => Paused, "the play to be paused");
        }

        // Longer than the half second after which a stopped output is tried again.
        private void PlayOn(double chartMs = 700.0)
        {
            double from = Position;
            TickUntil(() =>
            {
                Assert.That(Paused, Is.False, "nothing pauses the play again");
                return Position > from + chartMs;
            }, "the play to go on");
        }

        private void Press(Key key, double atMs = Later)
        {
            Rig.Get<InputEventQueue>("inputQueue").EnqueueKey(key, true, ModifierKeys.None, atMs);
            Rig.Get<InputEventQueue>("inputQueue").EnqueueKey(key, false, ModifierKeys.None, atMs);
            Rig.Tick();
        }

        private void Click(PauseAction action)
        {
            var at = Enumerable.Range(0, 1080).Select(y => new Vector2(960, y)).First(point => PauseMenu.ActionAt(point) == action);
            Rig.Get<InputEventQueue>("inputQueue").EnqueueMouse(MouseButton.Left, true, at, Later);
            Rig.Get<InputEventQueue>("inputQueue").EnqueueMouse(MouseButton.Left, false, at, Later);
            Rig.Tick();
        }

        // ---------------------------------------------------------------- an output that goes away during a play

        [TestCase(GameMode.Vsrg)]
        [TestCase(GameMode.Typing)]
        public void APlayWhoseOutputGoesAwayPausesAtOnceAndSaysWhy(GameMode mode)
        {
            StartPlaying(NewGame(mode));
            TakeTheOutputAway();

            Rig.Tick();

            Assert.That((Paused, Menu.Cause, Menu.NoOutput), Is.EqualTo((true, PauseCause.SoundStopped, true)),
                "keys pressed for a song that stands still must not be judged");
            Assert.That(Menu.FocusedAction, Is.EqualTo(PauseAction.Resume));
        }

        [Test]
        public void AKeyMeantForTheSongDoesNotResumeIt([Values(Key.Escape, Key.Enter, Key.Space)] Key key)
        {
            StartPlaying(NewGame());
            LoseTheOutput();

            Press(key, atMs: 0);

            Assert.That(Paused, Is.True);
        }

        [Test]
        public void ResumedWithoutAnOutputThePlayGoesOnToItsResults([Values(GameMode.Vsrg, GameMode.Typing)] GameMode mode, [Values] bool byMouse)
        {
            var set = NewGame(mode);
            StartPlaying(set);
            LoseTheOutput();
            double held = Position;

            if (byMouse) Click(PauseAction.Resume);
            else Press(Key.Escape);

            Assert.That((Paused, Rig.Track!.IsPlaying), Is.EqualTo((false, false)));
            Assert.That(Position, Is.GreaterThanOrEqualTo(held));
            PlayOn();
            TickUntil(() =>
            {
                Assert.That(Paused, Is.False);
                return Rig.Screen == ScreenState.Results;
            }, "the results");
            game!.Saved();
            Assert.That((game.ReplayFiles.Count, game.Plays(set).Count), Is.EqualTo((1, 1)), "the play keeps its result");
        }

        [Test]
        public void AnOutputThatIsBackBeforeResumeBringsTheMusicBackWhereItStopped()
        {
            StartPlaying(NewGame());
            LoseTheOutput();
            double held = Position;

            BringTheOutputBack();
            TickUntil(() => !Menu.NoOutput, "the menu to say that the output is back");
            Assert.That((Paused, Menu.Cause, Rig.Track!.IsPlaying, Position), Is.EqualTo((true, PauseCause.SoundStopped, false, held)));
            Press(Key.Escape);

            Assert.That((Paused, Rig.Track!.IsPlaying), Is.EqualTo((false, true)));
            PlayOn();
        }

        [Test]
        public void AnOutputThatComesBackDuringASilentPlayIsHeardAfterTheNextPause()
        {
            StartPlaying(NewGame());
            LoseTheOutput();
            Press(Key.Escape);
            PlayOn();
            Rig.Call("PausePlay");
            double held = Position;

            BringTheOutputBack();
            TickUntil(() => !Menu.NoOutput, "the menu to say that the output is back");
            Press(Key.Escape);

            Assert.That(Rig.Track!.IsPlaying, Is.True);
            Assert.That(Rig.Track.CurrentTime, Is.GreaterThan(held - 1.0), "the music is where the notes are");
            PlayOn(300);
        }

        [Test]
        public void AnOutputThatStartsAgainAtOncePausesThePlayWithTheReason()
        {
            StartPlaying(NewGame());
            Bass.CurrentDevice = audio.Device;
            Assert.That(Bass.Pause(), Is.True);

            Rig.Tick();

            Assert.That((Paused, Menu.Cause), Is.EqualTo((true, PauseCause.SoundStopped)));
            TickUntil(() => !Menu.NoOutput, "the menu to say that the output is back");
            Assert.That((Paused, Rig.Track!.IsPlaying), Is.EqualTo((true, false)), "it waits for the player");
            Press(Key.Escape);
            Assert.That(Rig.Track!.IsPlaying, Is.True);
        }

        [Test]
        public void AnOutputThatGoesAwayDuringAPauseIsNamedInTheOpenMenu()
        {
            StartPlaying(NewGame());
            Rig.Call("PausePlay");
            Rig.Tick();
            Assert.That((Menu.Cause, Menu.NoOutput), Is.EqualTo((PauseCause.Player, false)));

            TakeTheOutputAway();
            Rig.Tick();

            Assert.That((Menu.Cause, Menu.NoOutput), Is.EqualTo((PauseCause.SoundStopped, true)));
            Press(Key.Escape);
            PlayOn();
        }

        [Test]
        public void APlayerWhoWentOnWithoutSoundIsNotAskedAgainInTheNextPlay()
        {
            var set = NewGame();
            StartPlaying(set);
            LoseTheOutput();
            Press(Key.Escape);

            Rig.Call("ReturnToSongSelect");
            Rig.Tick();
            Rig.Start(set);

            PlayOn();
            Assert.That(game!.Notices(), Is.Empty);
        }

        [Test]
        public void AnOutputThatGoesAwayDuringARetryPausesTheNewPlay()
        {
            StartPlaying(NewGame());
            var old = Rig.LeadIn;
            Rig.Call("RequestRetry", false);
            TakeTheOutputAway();

            HangGuard.Until(() =>
            {
                Rig.Advance(10);
                return !ReferenceEquals(Rig.LeadIn, old);
            }, "the play to start again");
            Rig.Tick();

            Assert.That((Paused, Menu.Cause), Is.EqualTo((true, PauseCause.SoundStopped)));
        }

        [Test]
        public void MusicThatDoesNotOpenWithoutAnOutputIsNotBlamedOnItsFile()
        {
            StartPlaying(NewGame());
            LoseTheOutput();
            // BASS makes no stream on a device that it could not open again.
            audio.OpenSong = _ => throw new IOException("no stream");

            Rig.Call("RetryPlay");

            Assert.That((Rig.Track, Paused, Menu.MusicLost), Is.EqualTo(((AudioTrack?)null, false, false)));
            PlayOn();
        }

        [Test]
        public void APlayThatOnlyWaitsForItsResultsIsNotPaused()
        {
            var set = NewGame();
            StartPlaying(set);
            TickUntil(() => !double.IsNaN(Rig.Get<double>("resultsDueMs")), "the end of the play to be noticed");

            TakeTheOutputAway();
            TickUntil(() =>
            {
                Assert.That(Paused, Is.False);
                return Rig.Screen == ScreenState.Results;
            }, "the results");

            game!.Saved();
            Assert.That(game.Plays(set), Has.Count.EqualTo(1));
        }

        // ---------------------------------------------------------------- a driver that takes its time

        [Test]
        public void ADriverThatHangsHoldsUpNeitherThePauseNorTheSilentPlay()
        {
            StartPlaying(NewGame());
            var output = TakeTheOutputAwaySlowly();

            Rig.Tick();

            Assert.That((Paused, Menu.Cause, Menu.NoOutput), Is.EqualTo((true, PauseCause.SoundStopped, true)), "paused in the tick that saw it");
            output.WaitForAttempt();
            double held = Position;
            TickMuchLater();
            Assert.That((output.Begun, Position), Is.EqualTo((1, held)), "a second attempt beside the first");

            Press(Key.Escape);
            PlayOn();
            Assert.That(output.Begun, Is.EqualTo(1));
        }

        [Test]
        public void AnOutputThatIsStartedDuringASilentPlayWaitsForTheNextPause()
        {
            StartPlaying(NewGame());
            var output = TakeTheOutputAwaySlowly();
            Rig.Tick();
            output.WaitForAttempt();
            Press(Key.Escape);
            PlayOn(300);

            output.LetGo();
            PlayOn(300);
            Assert.That((audio.HasOutput, Rig.Track!.IsPlaying), Is.EqualTo((false, false)), "no sound sets in under the play");
            Rig.Call("PausePlay");
            double held = Position;
            TickMuchLater();
            Assert.That((Menu.NoOutput, Rig.Track!.IsPlaying, output.Begun), Is.EqualTo((false, false, 1)));
            Press(Key.Escape);

            Assert.That(Rig.Track!.IsPlaying, Is.True);
            Assert.That(Rig.Track.CurrentTime, Is.GreaterThan(held - 1.0), "the music is where the notes are");
        }

        [Test]
        public void ARetryDuringAnAttemptPlaysInSilenceAndGetsItsMusicAfterAPause()
        {
            StartPlaying(NewGame());
            var output = TakeTheOutputAwaySlowly();
            Rig.Tick();
            output.WaitForAttempt();

            Rig.Call("RetryPlay");
            Assert.That((Paused, Rig.Track), Is.EqualTo((false, (AudioTrack?)null)));
            PlayOn(300);
            Rig.Call("PausePlay");
            output.LetGo();
            Rig.Tick();
            Press(Key.Escape);

            Assert.That(Rig.Track?.IsPlaying, Is.True);
        }

        [Test]
        public void TheMenusGoOnWhileADriverHangs()
        {
            var set = NewGame();
            Rig.Call("SwitchBeatmap", set, set.Difficulties[0], false, PlayStart.First);
            TickUntil(() => Rig.Track is { IsPlaying: true }, "the song to play");
            var output = TakeTheOutputAwaySlowly();

            Rig.Tick();
            output.WaitForAttempt();
            Assert.That(game!.Notices(), Is.Empty, "it can be back in a moment");
            TickMuchLater();
            Assert.That((output.Begun, Rig.Track!.IsPlaying, game.Notices().Count), Is.EqualTo((1, false, 1)));
            Rig.Call("TogglePlayerPause");
            Rig.Call("TogglePlayerPause");

            output.LetGo();
            Rig.Tick();
            Rig.Tick();

            Assert.That((audio.HasOutput, Rig.Track!.IsPlaying), Is.EqualTo((true, true)), "the song goes on");
        }

        [Test]
        public void ASongThatThePlayerPausedDuringAnAttemptStaysPaused()
        {
            var set = NewGame();
            Rig.Call("SwitchBeatmap", set, set.Difficulties[0], false, PlayStart.First);
            TickUntil(() => Rig.Track is { IsPlaying: true }, "the song to play");
            var output = TakeTheOutputAwaySlowly();
            Rig.Tick();
            output.WaitForAttempt();

            Rig.Call("TogglePlayerPause");
            output.LetGo();
            for (int i = 0; i < 5; i++) Rig.Tick();

            Assert.That((audio.HasOutput, Rig.Track!.IsPlaying), Is.EqualTo((true, false)));
        }

        [Test]
        public void AnOutputThatIsBackAtOnceIsNoNoticeInTheMenus()
        {
            NewGame();
            Rig.Tick();
            Bass.CurrentDevice = audio.Device;
            Assert.That(Bass.Pause(), Is.True);
            double lost = Now;

            Rig.Call("WatchSoundOutput", lost);
            SlowOutput.WaitForTheEnd(audio);
            Rig.Call("WatchSoundOutput", lost + 499.0);
            Rig.Call("WatchSoundOutput", lost + 10_000.0);

            Assert.That((audio.HasOutput, game!.Notices().Count), Is.EqualTo((true, 0)));
        }

        // ---------------------------------------------------------------- in the menus

        [Test]
        public void InSongSelectANoticeSaysItOnceAndTheMusicComesBackWithTheOutput()
        {
            var set = NewGame();
            Rig.Call("SwitchBeatmap", set, set.Difficulties[0], false, PlayStart.First);
            TickUntil(() => Rig.Track is { IsPlaying: true }, "the song to play");

            TakeTheOutputAway();
            TickUntil(() => game!.Notices().Count > 0, "the notice");
            for (int i = 0; i < 5; i++) Rig.Tick();

            Assert.That(game!.Notices(), Is.EqualTo(new[] { (Texts.Messages.SoundNoticeTitle(), Texts.Messages.SoundOutputMissing()) }));
            BringTheOutputBack();
            TickUntil(() => Rig.Track is { IsPlaying: true }, "the song to play again");
        }

        // ---------------------------------------------------------------- a game that starts without an output

        [Test]
        public void AGameWithoutAnOutputSaysSoOnce()
        {
            NewGameWithoutOutput();

            for (int i = 0; i < 5; i++) Rig.Tick();

            Assert.That(game!.Notices(), Is.EqualTo(new[] { (Texts.Messages.SoundNoticeTitle(), Texts.Messages.SoundOutputMissing()) }));
        }

        [Test]
        public void AnOutputThatAppearsLaterPlaysTheSelectedSong()
        {
            var set = NewGameWithoutOutput();
            Rig.Call("SwitchBeatmap", set, set.Difficulties[0], false, PlayStart.First);
            Rig.Tick();
            Assert.That(Rig.Track, Is.Null);

            AudioManager.DefaultDevice = AudioManager.NoSoundDevice;

            TickUntil(() => Rig.Track is { IsPlaying: true }, "the song to play");
        }

        [TestCase(GameMode.Vsrg)]
        [TestCase(GameMode.Typing)]
        public void APlayThatBeganWithoutAnOutputGetsItsMusicAfterAPause(GameMode mode)
        {
            var set = NewGameWithoutOutput(mode);
            Rig.Tick();
            Rig.Start(set);
            PlayOn();
            Assert.That(Rig.Track, Is.Null);
            Rig.Call("PausePlay");
            Assert.That(Menu.NoOutput, Is.True);
            double held = Position;

            AudioManager.DefaultDevice = AudioManager.NoSoundDevice;
            TickUntil(() => !Menu.NoOutput, "the output to be found");
            Assert.That(Position, Is.EqualTo(held));
            Press(Key.Escape);

            Assert.That(Rig.Track, Is.Not.Null);
            Assert.That((Paused, Rig.Track!.IsPlaying), Is.EqualTo((false, true)));
            Assert.That(Rig.Track.CurrentTime, Is.GreaterThan(held - 1.0), "the music is where the notes are");
            TickUntil(() => Rig.Screen == ScreenState.Results, "the results");
        }

        [Test]
        public void ADriverThatHangsOverTheFirstOutputHoldsUpNoTick()
        {
            var set = NewGameWithoutOutput();
            AudioManager.DefaultDevice = AudioManager.NoSoundDevice;
            slow = new SlowOutput(audio);

            Rig.Tick();
            slow.WaitForAttempt();
            TickMuchLater();
            Assert.That((slow.Begun, audio.IsInitialized), Is.EqualTo((1, false)));
            Rig.Start(set);
            PlayOn(300);
            slow.LetGo();
            PlayOn(300);
            Assert.That(audio.HasOutput, Is.False, "the play goes on in silence");
            Rig.Call("PausePlay");
            Rig.Tick();
            Press(Key.Escape);

            Assert.That(Rig.Track?.IsPlaying, Is.True);
        }

        // The song's load ends without music while there is no output, and is taken over once there is one.
        [Test]
        public void ASongLoadedWithoutAnOutputIsOpenedAgainWhenOneCameDuringTheLoad()
        {
            var set = NewGameWithoutOutput();
            Rig.Tick();
            SlowOutput.WaitForTheEnd(audio);
            Rig.Call("RequestPreview", set, set.Difficulties[0]);
            Rig.Call("UpdatePreview", Now + 10_000.0);
            HangGuard.Until(() => Rig.Get<object?>("loadedPreview") != null, "the load to end");

            AudioManager.DefaultDevice = AudioManager.NoSoundDevice;
            for (int i = 1; !audio.HasOutput && i < 10; i++)
            {
                Rig.Call("WatchSoundOutput", Now + i * 3_600_000.0);
                SlowOutput.WaitForTheEnd(audio);
            }
            Assert.That(audio.HasOutput, Is.True);
            Rig.Call("UpdatePreview", Now);

            Assert.That(Rig.Get<object?>("previewWanted"), Is.Not.Null, "its music is asked for again");
            TickUntil(() => Rig.Track is { IsPlaying: true }, "the song to play");
        }

        [Test]
        public void AnOutputThatComesAndGoesLoadsNoDefaultSoundAgain()
        {
            NewGame();
            string sound = Path.Combine(root, "sound.wav");
            File.WriteAllBytes(sound, PcmAudio.NewWave(100, 1, 44100));
            foreach (string key in new[] { "hitsound", "typesound", "correctsound", "combobreak", "buttonsound" })
                Assert.That(audio.LoadSample(key, sound), Is.Not.Null);
            Rig.Tick();

            string[] lines = ConsoleLog.LinesWith("default sounds", () =>
            {
                for (int i = 1; i <= 3; i++)
                {
                    Bass.CurrentDevice = audio.Device;
                    Assert.That(Bass.Pause(), Is.True);
                    Rig.Call("WatchSoundOutput", Now + i * 3_600_000.0);
                    Assert.That(audio.HasOutput, Is.False);
                    SlowOutput.WaitForTheEnd(audio);
                    Rig.Call("WatchSoundOutput", Now + i * 3_600_000.0);
                    Assert.That(audio.HasOutput, Is.True);
                }
            });

            Assert.That(lines, Is.Empty);
        }

        // ---------------------------------------------------------------- the menu

        [Test]
        public void TheMenuSaysThatTheSoundStoppedAndWhatResumeDoes([Values] bool present)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var menu = new PauseMenu();
            menu.Reset(PauseCause.SoundStopped);
            menu.ShowOutput(present);
            var (audit, texts) = canvas.DrawAndRecord("play-sound-stopped", r =>
            {
                r.SetVirtualViewport(PauseMenu.CanvasWidth, PauseMenu.CanvasHeight);
                var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Dark });
                menu.Paint(new UiPainter(r, theme(UiCapture.BuildVsrgSampleCharts()[0]), canvas.Images), ringVisible: true);
            });

            string[] said = present
                ? [Texts.Pause.HaltedHeading(), Texts.Pause.SoundReturned(), Texts.Pause.ContinueSong()]
                : [Texts.Pause.SoundGoneHeading(), Texts.Pause.SoundGoneCause(), Texts.Pause.ContinueSilently()];
            Assert.That(texts.Select(text => text.Text), Is.EquivalentTo(said.Concat(
            [
                Texts.Common.PlayAgain(), Texts.Pause.LeaveSong(), "Esc", Texts.Pause.ContinueSong(), "Enter", Texts.Common.PickHighlighted()
            ])));
            // The card is 460 wide with 44 of padding, in the middle of the canvas.
            Assert.That(texts, Has.All.Matches<OpenRT.UI.Audit.UiTextRecord>(text => text.Box.X >= 774 && text.Box.Right <= 1146));
            Stage3UiAuditTests.AssertAuditClean(audit);
        }
    }
}
