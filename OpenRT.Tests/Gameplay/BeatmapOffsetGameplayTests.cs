using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    [TestFixture]
    public class BeatmapOffsetGameplayTests
    {
        private sealed class FixedClock : IClock
        {
            public double CurrentTime { get; set; }
            public double Rate { get; set; } = 1.0;
            public bool IsRunning => true;
        }

        private sealed class StubGameplayHost : IGameInputHost
        {
            public List<string> Calls { get; } = new();
            public ScreenState CurrentScreen => ScreenState.Gameplay;
            public bool IsAutoplay { get; set; }
            public bool IsFreeTypingOpen { get; set; }
            public bool AllowOffsetAdjust { get; set; } = true;
            public int TotalOffsetDelta { get; private set; }

            public Vector2 ToCanvas(Vector2 windowPoint, float canvasWidth, float canvasHeight) => windowPoint;
            public VolumeControlState Volume { get; } = new(new AudioVolumeLevels(new AudioManager(AudioManager.NoSoundDevice)));
            public VolumeHit VolumeHitAt(Vector2 windowPoint) => VolumeHit.Outside;
            public bool GalleryOpen => false;
            public bool SettingsOpen => false;
            public bool SkinEditorOpen => false;
            public SkinEditorScreen SkinEditor => null!;
            public void RequestScreenshot() { }
            public void CycleWindowMode() { }
            public bool ToggleGallery() => false;
            public void CloseGallery() { }
            public void HandleGalleryKey(Key key) { }
            public void OpenSettings() { }
            public void CloseSettings() { }
            public bool SettingsSidebarOpen => false;
            public void OpenSettingsSidebar() { }
            public void CloseSettingsSidebar() { }
            public bool HasSearchQuery => false;
            public void TypeSearch(char character) { }
            public void EraseSearch(bool wholeQuery) { }
            public void ClearSearch() { }
            public void CycleSort() { }
            public void RefreshLibrary() { }
            public void OpenMods() { }
            public void MoveSelection(int direction, bool repeat) { }
            public void ConfirmSelection() { }
            public void MoveSongSelectFocus(int direction) { }
            public bool ActivateSongSelectButton() => false;
            public bool MoveSongSelectDifficulty(int direction) => false;
            public void PressSongSelect(Vector2 windowPoint, double timestampMs) { }
            public void MoveSongSelectPointer(Vector2 windowPoint, double timestampMs) { }
            public void ReleaseSongSelect(Vector2 windowPoint, double timestampMs) { }
            public void ScrollSongList(float notches) { }
            public void ReturnToSongSelect() { }
            public void MoveResultsFocus(int direction) { }
            public void ActivateResultsFocus() { }
            public void MoveResultsPointer(Vector2 windowPoint) { }
            public void RetryPlay() { }
            public void ClickResults(Vector2 windowPoint) { }
            public bool TrySkipIntro() => false;
            public bool IsOverSkipButton(Vector2 windowPoint) => false;
            public Key? FreeTypingKey => null;
            public bool ToggleFreeTyping(in TimestampedKeyEvent e) => false;
            public void PlayfieldText(char character) => Calls.Add($"Text:{character}");
            public void DropTextOfKey(in TimestampedKeyEvent e) => Calls.Add($"DropText:{e.Key}");
            public void PlayfieldKeyDown(in TimestampedKeyEvent e) => Calls.Add($"KeyDown:{e.Key}");
            public void PlayfieldKeyUp(in TimestampedKeyEvent e) => Calls.Add($"KeyUp:{e.Key}");
            public void HoldKeyDown(HoldAction action, bool repeat, double timestampMs) { }
            public void HoldKeyUp(HoldAction action, double timestampMs) { }
            public bool IsPaused => false;
            public PauseMenu PauseMenu { get; } = new();
            public void ResumePlay() { }

            public bool TryAdjustGameplayBeatmapOffset(int deltaMs)
            {
                if (!AllowOffsetAdjust) return false;
                TotalOffsetDelta += deltaMs;
                Calls.Add($"Offset:{deltaMs}");
                return true;
            }
        }

        [Test]
        public void FirstObjectTimeReturnsEarliestNoteOrTypingSection()
        {
            Assert.That(GameplayTimeline.FirstObjectTime(Array.Empty<HitNote>(), Array.Empty<TypingSection>()), Is.Null);

            var notes = new[]
            {
                new HitNote { StartTime = TimeSpan.FromMilliseconds(3500), TypeString = "tap" },
                new HitNote { StartTime = TimeSpan.FromMilliseconds(1200), TypeString = "mine" }
            };
            var sections = new[]
            {
                new TypingSection { StartTime = TimeSpan.FromMilliseconds(900), EndTime = TimeSpan.FromMilliseconds(2000), Text = "hello" }
            };

            Assert.That(GameplayTimeline.FirstObjectTime(notes, Array.Empty<TypingSection>()), Is.EqualTo(TimeSpan.FromMilliseconds(1200)));
            Assert.That(GameplayTimeline.FirstObjectTime(notes, sections), Is.EqualTo(TimeSpan.FromMilliseconds(900)));
        }

        [TestCase(Key.Minus, ModifierKeys.None, -5)]
        [TestCase(Key.Plus, ModifierKeys.None, 5)]
        [TestCase(Key.Plus, ModifierKeys.Shift, 5)]
        [TestCase(Key.KeypadMinus, ModifierKeys.None, -5)]
        [TestCase(Key.KeypadPlus, ModifierKeys.None, 5)]
        [TestCase(Key.Minus, ModifierKeys.Alt, -1)]
        [TestCase(Key.Plus, ModifierKeys.Alt, 1)]
        [TestCase(Key.KeypadMinus, ModifierKeys.Alt, -1)]
        [TestCase(Key.KeypadPlus, ModifierKeys.Alt, 1)]
        [TestCase(Key.Minus, ModifierKeys.Control, null)]
        [TestCase(Key.Plus, ModifierKeys.Control, null)]
        [TestCase(Key.A, ModifierKeys.None, null)]
        public void OffsetDeltaOfMapsKeysAndModifiers(Key key, ModifierKeys modifiers, int? expected)
        {
            var e = new TimestampedKeyEvent(key, down: true, modifiers, timestampMs: 100.0);
            Assert.That(GameplayInputLayer.OffsetDeltaOf(e), Is.EqualTo(expected));
        }

        [Test]
        public void GameplayInputLayerAdjustsBeforeFirstNoteAndPassesThroughAfter()
        {
            var host = new StubGameplayHost { AllowOffsetAdjust = true };
            var layer = new GameplayInputLayer(host);

            Assert.That(layer.HandleKeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.None, 10.0)), Is.True);
            Assert.That(layer.HandleKeyDown(new TimestampedKeyEvent(Key.Minus, true, ModifierKeys.Alt, 20.0)), Is.True);
            Assert.That(host.TotalOffsetDelta, Is.EqualTo(4));
            Assert.That(host.Calls, Is.EqualTo(new[] { "Offset:5", "DropText:Plus", "Offset:-1", "DropText:Minus" }));

            // Once notes start (AllowOffsetAdjust = false), '-' and '=' pass straight to the playfield.
            host.Calls.Clear();
            host.AllowOffsetAdjust = false;
            Assert.That(layer.HandleKeyDown(new TimestampedKeyEvent(Key.Minus, true, ModifierKeys.None, 30.0)), Is.True);
            Assert.That(layer.HandleText('-'), Is.True);
            Assert.That(host.Calls, Is.EqualTo(new[] { "KeyDown:Minus", "Text:-" }));

            // While the free typing box is open, '-' is never intercepted as an offset key.
            host.Calls.Clear();
            host.AllowOffsetAdjust = true;
            host.IsFreeTypingOpen = true;
            Assert.That(layer.HandleKeyDown(new TimestampedKeyEvent(Key.Minus, true, ModifierKeys.None, 40.0)), Is.True);
            Assert.That(host.TotalOffsetDelta, Is.EqualTo(4));
            Assert.That(host.Calls, Is.EqualTo(new[] { "KeyDown:Minus" }));
        }

        [Test]
        public void VsrgGameModeLiveOffsetUpdateShiftsJudgingAndReplayHeader()
        {
            string root = Path.Combine(Path.GetTempPath(), "openrt-vsrg-offset-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                using var audio = new AudioManager(AudioManager.NoSoundDevice);
                var skins = new SkinManager(Path.Combine(root, "Skins"));
                var scores = new ScoreProcessor();
                var recorder = new ReplayRecorder();
                var mode = new VsrgGameMode(skins, audio, scores);

                var diff = new BeatmapDifficulty
                {
                    Mode = GameMode.Vsrg,
                    KeyCount = 4,
                    Name = "4K Test",
                    OverallDifficulty = 8.0,
                    Notes = new List<HitNote>
                    {
                        new() { Column = 0, TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(2000), EndTime = TimeSpan.FromMilliseconds(2000) }
                    }
                };
                diff.ChartHash = NotesIdentity.Resolve(diff)!;
                var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Offset Song", ArtistName = "Artist" } };
                diff.ParentSet = set;

                var config = new GameModeSessionConfig
                {
                    Set = set,
                    Difficulty = diff,
                    Keymode = KeymodeKey.Vsrg(4),
                    PlaybackRate = 1.0,
                    AudioOffsetMs = 10,
                    VisualOffsetMs = 0,
                    ReleaseOffsetMs = 0,
                    VsrgRulesetId = OrtrReplay.RulesetVsrgTimedOd,
                    KeybindMap = VsrgKeybindMap.CreateDefault(KeymodeKey.Vsrg(4)),
                    ReplayRecorder = recorder,
                    RecordReplay = true
                };

                mode.BeginSession(config);
                Assert.That(mode.VsrgPlayfield.JudgementOffsetMs, Is.EqualTo(10.0).Within(1e-6));
                Assert.That(recorder.AudioOffsetMs, Is.EqualTo(10));

                // Update audio offset live before the first note to +40 ms.
                mode.UpdateSessionAudioOffset(40, 0);
                recorder.UpdateAudioOffset(40);
                Assert.That(mode.VsrgPlayfield.JudgementOffsetMs, Is.EqualTo(40.0).Within(1e-6));
                Assert.That(mode.VsrgPlayfield.RenderOffsetMs, Is.EqualTo(40.0).Within(1e-6));
                Assert.That(recorder.AudioOffsetMs, Is.EqualTo(40));

                // Press at raw 2040 ms -> judged at 2040 - 40 = 2000 ms (exact 0 ms error -> Marvelous).
                Key lane0 = config.KeybindMap.GetBinding(0).PrimaryKey;
                mode.HandleKeyDown(lane0, repeat: false, InputTiming.MillisecondsToTicks(2040.0), judgedTimeMs: 2000.0);
                mode.Update(2040.0, 16.0);

                var summary = mode.JudgeSession!.GetCurrentSummary();
                Assert.That(summary.Marvelous, Is.EqualTo(1));
                Assert.That(summary.MeanErrorMs, Is.EqualTo(0.0).Within(0.01));
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
        }

        [Test]
        public async Task GameCombinesGlobalAndLocalOffsetsAdjustsBeforeFirstNoteAndIgnoresDuringReplay()
        {
            using var rig = new ScreenRig();
            var game = typeof(ScreenRig).GetField("game", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(rig)!;
            var gameType = typeof(Game);
            const BindingFlags members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            var set = rig.Sets[0];
            var diff = set.Difficulties[0];
            diff.Notes = new List<HitNote>
            {
                new() { Key = "a", TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(3000), EndTime = TimeSpan.FromMilliseconds(3000) }
            };
            diff.IsLoaded = true;
            diff.HasNoIdentity = false;
            diff.ChartHash = "";
            diff.ChartHash = NotesIdentity.Resolve(diff)!;
            Assert.That(diff.ChartHash, Is.Not.Null.And.Not.Empty);

            // Global +20 ms and stored local +15 ms -> effective 35 ms.
            rig.Skins.AudioOffset.Value = 20;
            ((Game)game).SetLocalBeatmapOffsetMs(diff, 15);
            Assert.That(((Game)game).GetLocalBeatmapOffsetMs(diff), Is.EqualTo(15));

            var clock = new FixedClock { CurrentTime = 500.0 };
            var masterClock = (InterpolatingFramedClock)gameType.GetField("masterClock", members)!.GetValue(game)!;
            masterClock.ChangeSource(clock);
            masterClock.ProcessFrame();

            gameType.GetField("currentScreen", members)!.SetValue(game, ScreenState.Gameplay);
            gameType.GetField("currentBeatmapSet", members)!.SetValue(game, set);
            gameType.GetField("currentDifficulty", members)!.SetValue(game, diff);
            gameType.GetField("playGlobalAudioOffsetMs", members)!.SetValue(game, rig.Skins.AudioOffset.Value);
            gameType.GetField("playLocalAudioOffsetMs", members)!.SetValue(game, ((Game)game).GetLocalBeatmapOffsetMs(diff));
            gameType.GetField("playAudioOffsetMs", members)!.SetValue(game, rig.Skins.AudioOffset.Value + ((Game)game).GetLocalBeatmapOffsetMs(diff));
            gameType.GetField("playOffsetsLocked", members)!.SetValue(game, true);
            gameType.GetField("playFirstObjectMs", members)!.SetValue(game, 3000.0);

            Assert.That(gameType.GetField("playAudioOffsetMs", members)!.GetValue(game), Is.EqualTo(35));

            // Before first note (500 ms < 3000 ms): '=' adds +5 ms, Alt+'-' subtracts 1 ms -> local +19 ms, effective 39 ms.
            var stack = (InputStack)gameType.GetField("inputStack", members)!.GetValue(game)!;
            stack.KeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.None, 100.0));
            stack.KeyDown(new TimestampedKeyEvent(Key.Minus, true, ModifierKeys.Alt, 120.0));

            Assert.That(((Game)game).GetLocalBeatmapOffsetMs(diff), Is.EqualTo(19));
            Assert.That(gameType.GetField("playAudioOffsetMs", members)!.GetValue(game), Is.EqualTo(39));

            // Verify async write queue persisted +19 ms to chart_state.
            var writeQueue = (DatabaseWriteQueue)gameType.GetField("dbWriteQueue", members)!.GetValue(game)!;
            await writeQueue.FlushAsync();
            var db = (OpenRtDatabase)gameType.GetField("database", members)!.GetValue(game)!;
            Assert.That(new ChartStateStore(db).GetAudioOffset(diff.ChartHash), Is.EqualTo(19));

            // Once clock reaches the first note (3000 ms), '-'/'=' no longer adjusts local offset.
            clock.CurrentTime = 3000.0;
            masterClock.ProcessFrame();
            stack.KeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.None, 200.0));
            Assert.That(((Game)game).GetLocalBeatmapOffsetMs(diff), Is.EqualTo(19));

            // During replay playback (even before the first note), offset hotkeys are ignored and replay offset is preserved.
            clock.CurrentTime = 500.0;
            masterClock.ProcessFrame();
            var replay = new OrtrReplay
            {
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(diff.ChartHash),
                PlayedAtUnixSeconds = 1_784_116_800UL,
                GameVersion = GameVersion.Current,
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                RatePermille = 1000,
                AudioOffsetMs = 12,
                WindowsTicks = new long[] { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 },
                ReleaseWindowsTicks = new long[] { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 },
                Events = new List<OrtrEvent>()
            };
            gameType.GetField("activeReplayPlayer", members)!.SetValue(game, new ReplayPlayer(replay));
            gameType.GetField("playAudioOffsetMs", members)!.SetValue(game, (int)replay.AudioOffsetMs);

            Assert.That(((Game)game).TryAdjustGameplayBeatmapOffset(5), Is.False);
            Assert.That(gameType.GetField("playAudioOffsetMs", members)!.GetValue(game), Is.EqualTo(12));
            Assert.That(((Game)game).GetLocalBeatmapOffsetMs(diff), Is.EqualTo(19));
        }

        [Test]
        public async Task MidPlayPauseOffsetPersistsWithoutMutatingActivePlayOrReplay()
        {
            using var rig = new ScreenRig();
            var game = (Game)typeof(ScreenRig).GetField("game", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(rig)!;
            var gameType = typeof(Game);
            const BindingFlags members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            var set = rig.Sets[0];
            var diff = set.Difficulties[0];
            diff.Notes = new List<HitNote>
            {
                new() { Key = "a", TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(3000), EndTime = TimeSpan.FromMilliseconds(3000) },
                new() { Key = "s", TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(6000), EndTime = TimeSpan.FromMilliseconds(6000) }
            };
            diff.IsLoaded = true;
            diff.HasNoIdentity = false;
            diff.ChartHash = "";
            diff.ChartHash = NotesIdentity.Resolve(diff)!;

            rig.Skins.AudioOffset.Value = 20;
            game.SetLocalBeatmapOffsetMs(diff, 10);

            var clock = new FixedClock { CurrentTime = 4200.0 };
            var masterClock = (InterpolatingFramedClock)gameType.GetField("masterClock", members)!.GetValue(game)!;
            masterClock.ChangeSource(clock);
            masterClock.ProcessFrame();

            var scoreProcessor = (ScoreProcessor)gameType.GetField("scoreProcessor", members)!.GetValue(game)!;
            var recorder = (ReplayRecorder)gameType.GetField("replayRecorder", members)!.GetValue(game)!;
            Assert.That(recorder.Start(set, diff, scoreProcessor.TickWindows, 1.0, 30, 0, 0), Is.True);
            recorder.RecordKeyDown("a", InputTiming.MillisecondsToTicks(3030.0));
            scoreProcessor.ApplyJudgment(HitResult.Marvelous, 0.0, 3000.0, "a");

            gameType.GetField("currentScreen", members)!.SetValue(game, ScreenState.Gameplay);
            gameType.GetField("currentBeatmapSet", members)!.SetValue(game, set);
            gameType.GetField("currentDifficulty", members)!.SetValue(game, diff);
            gameType.GetField("playGlobalAudioOffsetMs", members)!.SetValue(game, 20);
            gameType.GetField("playLocalAudioOffsetMs", members)!.SetValue(game, 10);
            gameType.GetField("playAudioOffsetMs", members)!.SetValue(game, 30);
            gameType.GetField("playOffsetsLocked", members)!.SetValue(game, true);
            gameType.GetField("playFirstObjectMs", members)!.SetValue(game, 3000.0);
            gameType.GetField("leadIn", members)!.SetValue(game, new LeadInClock(clock, _ => { }, 0.0));
            game.GameplayAdjustmentOsd.Show(GameplayAdjustmentKind.LocalOffset, 10, GameplayAdjustmentNotice.None, 0.0);

            // Pause mid-play: HUD clears and pauseMenu opens with persisted local offset (+10 ms).
            gameType.GetMethod("HoldPlay", members)!.Invoke(game, new object[] { PauseCause.Player });
            var pauseMenu = (PauseMenu)gameType.GetField("pauseMenu", members)!.GetValue(game)!;
            Assert.That(game.GameplayAdjustmentOsd.IsActive, Is.False);
            Assert.That(game.CurrentGameplayAdjustmentSnapshot, Is.Null);
            Assert.That(pauseMenu.ShowLocalOffset, Is.True);
            Assert.That(pauseMenu.LocalOffsetMs, Is.EqualTo(10));

            // Adjust mid-play in pause menu: saves to chart_state and updates pauseMenu WITHOUT mutating active play or replay.
            game.AdjustPauseBeatmapOffset(15);
            game.AdjustPauseBeatmapOffset(5);
            Assert.That(game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(30));
            Assert.That(pauseMenu.LocalOffsetMs, Is.EqualTo(30));
            Assert.That(gameType.GetField("playLocalAudioOffsetMs", members)!.GetValue(game), Is.EqualTo(10));
            Assert.That(gameType.GetField("playAudioOffsetMs", members)!.GetValue(game), Is.EqualTo(30));
            Assert.That(recorder.AudioOffsetMs, Is.EqualTo(30));
            Assert.That(scoreProcessor.Judgments.Count, Is.EqualTo(1));

            var writeQueue = (DatabaseWriteQueue)gameType.GetField("dbWriteQueue", members)!.GetValue(game)!;
            await writeQueue.FlushAsync();
            var db = (OpenRtDatabase)gameType.GetField("database", members)!.GetValue(game)!;
            Assert.That(new ChartStateStore(db).GetAudioOffset(diff.ChartHash), Is.EqualTo(30));

            // Unpause and pause again: pauseMenu re-initializes from saved offset (+30 ms), not frozen playLocalAudioOffsetMs (+10 ms).
            gameType.GetField("paused", members)!.SetValue(game, false);
            gameType.GetMethod("HoldPlay", members)!.Invoke(game, new object[] { PauseCause.Player });
            Assert.That(pauseMenu.LocalOffsetMs, Is.EqualTo(30));

            // Reset from pause menu persists 0 and leaves active play frozen at +30 ms effective.
            game.ResetPauseBeatmapOffset();
            Assert.That(game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(0));
            Assert.That(pauseMenu.LocalOffsetMs, Is.EqualTo(0));
            Assert.That(gameType.GetField("playAudioOffsetMs", members)!.GetValue(game), Is.EqualTo(30));
            Assert.That(recorder.AudioOffsetMs, Is.EqualTo(30));

            // Setting +25 ms before retry persists so the next play reads +25 ms (+45 ms effective).
            game.AdjustPauseBeatmapOffset(25);
            Assert.That(game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(25));
            Assert.That(rig.Skins.AudioOffset.Value + game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(45));
        }

        [Test]
        public void PreFirstNoteGateRejectsInsideHitWindowAfterEarlyHitOrNegativeOffsetAndRefreshesPlayEnd()
        {
            using var rig = new ScreenRig();
            var game = (Game)typeof(ScreenRig).GetField("game", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(rig)!;
            var gameType = typeof(Game);
            const BindingFlags members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            var set = rig.Sets[0];
            var diff = set.Difficulties[0];
            diff.Notes = new List<HitNote>
            {
                new() { Key = "a", TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(3000), EndTime = TimeSpan.FromMilliseconds(3000) },
                new() { Key = "s", TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(10000), EndTime = TimeSpan.FromMilliseconds(10000) }
            };
            diff.IsLoaded = true;
            diff.HasNoIdentity = false;
            diff.ChartHash = "";
            diff.ChartHash = NotesIdentity.Resolve(diff)!;

            var clock = new FixedClock { CurrentTime = 500.0 };
            var masterClock = (InterpolatingFramedClock)gameType.GetField("masterClock", members)!.GetValue(game)!;
            masterClock.ChangeSource(clock);
            masterClock.ProcessFrame();

            var scoreProcessor = (ScoreProcessor)gameType.GetField("scoreProcessor", members)!.GetValue(game)!;
            var recorder = (ReplayRecorder)gameType.GetField("replayRecorder", members)!.GetValue(game)!;
            Assert.That(recorder.Start(set, diff, scoreProcessor.TickWindows, 1.0, 0, 0, 0), Is.True);

            gameType.GetField("currentScreen", members)!.SetValue(game, ScreenState.Gameplay);
            gameType.GetField("currentBeatmapSet", members)!.SetValue(game, set);
            gameType.GetField("currentDifficulty", members)!.SetValue(game, diff);
            gameType.GetField("playGlobalAudioOffsetMs", members)!.SetValue(game, 0);
            gameType.GetField("playLocalAudioOffsetMs", members)!.SetValue(game, 0);
            gameType.GetField("playAudioOffsetMs", members)!.SetValue(game, 0);
            gameType.GetField("playOffsetsLocked", members)!.SetValue(game, true);
            gameType.GetField("playFirstObjectMs", members)!.SetValue(game, 3000.0);
            gameType.GetMethod("ResetPlayEnd", members)!.Invoke(game, new object?[] { diff });

            double initialPlayEndMs = (double)gameType.GetField("playEndMs", members)!.GetValue(game)!;

            // Well before first note (500 ms < 2500 ms cutoff): adjustment mutates active play AND refreshes playEndMs.
            Assert.That(game.TryAdjustGameplayBeatmapOffset(100), Is.True);
            double updatedPlayEndMs = (double)gameType.GetField("playEndMs", members)!.GetValue(game)!;
            Assert.That(updatedPlayEndMs, Is.EqualTo(initialPlayEndMs + 100.0).Within(1e-6));
            Assert.That(recorder.AudioOffsetMs, Is.EqualTo(100));

            // Inside the first note's pre-window buffer (judgedMs = 2600 - 100 = 2500 >= cutoff 2500): rejected.
            clock.CurrentTime = 2600.0;
            masterClock.ProcessFrame();
            Assert.That(game.CanAdjustGameplayBeatmapOffsetNow(), Is.False);
            Assert.That(game.TryAdjustGameplayBeatmapOffset(5), Is.False);

            // Under negative audio offset (-200 ms), clock 2350 ms has judgedMs 2550 >= cutoff 2500: rejected.
            gameType.GetField("playAudioOffsetMs", members)!.SetValue(game, -200);
            clock.CurrentTime = 2350.0;
            masterClock.ProcessFrame();
            Assert.That(game.CanAdjustGameplayBeatmapOffsetNow(), Is.False);
            Assert.That(game.TryAdjustGameplayBeatmapOffset(5), Is.False);

            // Back at 500 ms with 0 offset, recording an early key press blocks active play mutation.
            gameType.GetField("playAudioOffsetMs", members)!.SetValue(game, 0);
            clock.CurrentTime = 500.0;
            masterClock.ProcessFrame();
            Assert.That(game.CanAdjustGameplayBeatmapOffsetNow(), Is.True);
            recorder.RecordKeyDown("a", InputTiming.MillisecondsToTicks(500.0));
            Assert.That(game.CanAdjustGameplayBeatmapOffsetNow(), Is.False);
            Assert.That(game.TryAdjustGameplayBeatmapOffset(5), Is.False);

            // Malformed/short chart hash disables adjustment altogether.
            diff.ChartHash = "aabbccdd";
            Assert.That(game.CanAdjustCurrentChartOffset, Is.False);
        }

        [Test]
        public void TypingModeLiveOffsetUpdatePreservesNonUnityRateScaling()
        {
            using var rig = new ScreenRig();
            var game = (Game)typeof(ScreenRig).GetField("game", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(rig)!;
            var gameType = typeof(Game);
            const BindingFlags members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            var set = rig.Sets[0];
            var diff = set.Difficulties[0];
            diff.Notes = new List<HitNote>
            {
                new() { Key = "a", TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(4000), EndTime = TimeSpan.FromMilliseconds(4000) }
            };
            diff.IsLoaded = true;
            diff.HasNoIdentity = false;
            diff.ChartHash = "";
            diff.ChartHash = NotesIdentity.Resolve(diff)!;

            var clock = new FixedClock { CurrentTime = 500.0, Rate = 1.5 };
            var masterClock = (InterpolatingFramedClock)gameType.GetField("masterClock", members)!.GetValue(game)!;
            masterClock.ChangeSource(clock);
            masterClock.ProcessFrame();

            var scoreProcessor = (ScoreProcessor)gameType.GetField("scoreProcessor", members)!.GetValue(game)!;
            scoreProcessor.SpeedMultiplier = 1.5;

            rig.Skins.AudioOffset.Value = 20;
            rig.Skins.ReleaseOffsetMs.Value = 10;
            rig.Skins.VisualOffset.Value = 6;

            gameType.GetField("currentScreen", members)!.SetValue(game, ScreenState.Gameplay);
            gameType.GetField("currentBeatmapSet", members)!.SetValue(game, set);
            gameType.GetField("currentDifficulty", members)!.SetValue(game, diff);
            gameType.GetField("playGlobalAudioOffsetMs", members)!.SetValue(game, 20);
            gameType.GetField("playLocalAudioOffsetMs", members)!.SetValue(game, 0);
            gameType.GetField("playAudioOffsetMs", members)!.SetValue(game, 20);
            gameType.GetField("playReleaseOffsetMs", members)!.SetValue(game, 10);
            gameType.GetField("playOffsetsLocked", members)!.SetValue(game, true);
            gameType.GetField("playFirstObjectMs", members)!.SetValue(game, 4000.0);

            var playfield = (PlayfieldDrawable)gameType.GetField("playfield", members)!.GetValue(game)!;
            var autoplay = (AutoplayEngine)gameType.GetField("autoplay", members)!.GetValue(game)!;
            var recorder = (ReplayRecorder)gameType.GetField("replayRecorder", members)!.GetValue(game)!;
            var typingMode = new TypingGameMode(playfield, autoplay, scoreProcessor, recorder);
            gameType.GetField("typingGameMode", members)!.SetValue(game, typingMode);
            gameType.GetField("activeGameMode", members)!.SetValue(game, typingMode);

            // Live local offset +20 ms -> total 40 ms audio, 10 ms release, 6 ms visual at 1.5x.
            Assert.That(game.ApplyLocalBeatmapOffsetChange(20, showGameplayHud: false), Is.EqualTo(20));
            Assert.That(playfield.JudgementOffsetMs, Is.EqualTo(60.0).Within(1e-6));
            Assert.That(playfield.ReleaseOffsetMs, Is.EqualTo(15.0).Within(1e-6));
            Assert.That(playfield.RenderOffsetMs, Is.EqualTo(69.0).Within(1e-6));
            Assert.That((double)gameType.GetField("releaseJudgementOffsetMs", members)!.GetValue(game)!, Is.EqualTo(75.0).Within(1e-6));
            Assert.That(typeof(TypingGameMode).GetField("pressOffsetTicks", members)!.GetValue(typingMode),
                Is.EqualTo(InputTiming.PressOffsetTicks(40, 1500)));
            Assert.That(typeof(TypingGameMode).GetField("releaseOffsetTotalTicks", members)!.GetValue(typingMode),
                Is.EqualTo(InputTiming.ReleaseOffsetTotalTicks(40, 10, 1500)));

            // Calling UpdateSessionAudioOffset directly without ApplyPlayOffsets also preserves 1.5x scaling.
            typingMode.UpdateSessionAudioOffset(30, 12, 8);
            Assert.That(playfield.JudgementOffsetMs, Is.EqualTo(45.0).Within(1e-6));
            Assert.That(playfield.ReleaseOffsetMs, Is.EqualTo(18.0).Within(1e-6));
            Assert.That(playfield.RenderOffsetMs, Is.EqualTo(57.0).Within(1e-6));
        }

        [Test]
        public async Task LargeNegativeOffsetJumpCrossingCutoffPersistsWithoutMutatingActivePlay()
        {
            using var rig = new ScreenRig();
            var game = (Game)typeof(ScreenRig).GetField("game", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(rig)!;
            var gameType = typeof(Game);
            const BindingFlags members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            var set = rig.Sets[0];
            var diff = set.Difficulties[0];
            diff.Notes = new List<HitNote>
            {
                new() { Key = "a", TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(3000), EndTime = TimeSpan.FromMilliseconds(3000) },
                new() { Key = "s", TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(10000), EndTime = TimeSpan.FromMilliseconds(10000) }
            };
            diff.IsLoaded = true;
            diff.HasNoIdentity = false;
            diff.ChartHash = "";
            diff.ChartHash = NotesIdentity.Resolve(diff)!;

            var clock = new FixedClock { CurrentTime = 2700.0 };
            var masterClock = (InterpolatingFramedClock)gameType.GetField("masterClock", members)!.GetValue(game)!;
            masterClock.ChangeSource(clock);
            masterClock.ProcessFrame();

            var scoreProcessor = (ScoreProcessor)gameType.GetField("scoreProcessor", members)!.GetValue(game)!;
            var recorder = (ReplayRecorder)gameType.GetField("replayRecorder", members)!.GetValue(game)!;
            Assert.That(recorder.Start(set, diff, scoreProcessor.TickWindows, 1.0, 500, 0, 0), Is.True);

            rig.Skins.AudioOffset.Value = 0;
            game.SetLocalBeatmapOffsetMs(diff, 500);
            gameType.GetField("currentScreen", members)!.SetValue(game, ScreenState.Gameplay);
            gameType.GetField("currentBeatmapSet", members)!.SetValue(game, set);
            gameType.GetField("currentDifficulty", members)!.SetValue(game, diff);
            gameType.GetField("playGlobalAudioOffsetMs", members)!.SetValue(game, 0);
            gameType.GetField("playLocalAudioOffsetMs", members)!.SetValue(game, 500);
            gameType.GetField("playAudioOffsetMs", members)!.SetValue(game, 500);
            gameType.GetField("playOffsetsLocked", members)!.SetValue(game, true);
            gameType.GetField("playFirstObjectMs", members)!.SetValue(game, 3000.0);
            gameType.GetMethod("ApplyPlayOffsets", members)!.Invoke(game, null);
            gameType.GetMethod("ResetPlayEnd", members)!.Invoke(game, new object?[] { diff });

            var playfield = (PlayfieldDrawable)gameType.GetField("playfield", members)!.GetValue(game)!;
            double initialPlayEndMs = (double)gameType.GetField("playEndMs", members)!.GetValue(game)!;
            var writeQueue = (DatabaseWriteQueue)gameType.GetField("dbWriteQueue", members)!.GetValue(game)!;
            var db = (OpenRtDatabase)gameType.GetField("database", members)!.GetValue(game)!;

            // Current judgedMs = 2700 - 500 = 2200 < 2500 cutoff, so active play is still mutable.
            Assert.That(game.CanMutateActivePlayOffsetNow(), Is.True);

            // Jumping +500 -> 0 puts proposedJudgedMs = 2700 >= 2500: persist 0, do not mutate active play.
            Assert.That(game.ApplyLocalBeatmapOffsetChange(0, showGameplayHud: true), Is.EqualTo(0));
            Assert.That(game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(0));
            await writeQueue.FlushAsync();
            Assert.That(new ChartStateStore(db).GetAudioOffset(diff.ChartHash), Is.EqualTo(0));
            Assert.That(gameType.GetField("playLocalAudioOffsetMs", members)!.GetValue(game), Is.EqualTo(500));
            Assert.That(gameType.GetField("playAudioOffsetMs", members)!.GetValue(game), Is.EqualTo(500));
            Assert.That(playfield.JudgementOffsetMs, Is.EqualTo(500.0).Within(1e-6));
            Assert.That(recorder.AudioOffsetMs, Is.EqualTo(500));
            Assert.That((double)gameType.GetField("playEndMs", members)!.GetValue(game)!, Is.EqualTo(initialPlayEndMs).Within(1e-6));
            Assert.That(game.CurrentGameplayAdjustmentSnapshot, Is.Not.Null);
            Assert.That(game.CurrentGameplayAdjustmentSnapshot!.Kind, Is.EqualTo(GameplayAdjustmentKind.LocalOffset));
            Assert.That(game.CurrentGameplayAdjustmentSnapshot.Value, Is.EqualTo(0.0));
            Assert.That(game.CurrentGameplayAdjustmentSnapshot.Notice, Is.EqualTo(GameplayAdjustmentNotice.AppliesNextPlay));

            // Jumping +500 -> -500 also crosses the cutoff: persists -500 without mutating active play.
            Assert.That(game.ApplyLocalBeatmapOffsetChange(-500, showGameplayHud: false), Is.EqualTo(-500));
            await writeQueue.FlushAsync();
            Assert.That(new ChartStateStore(db).GetAudioOffset(diff.ChartHash), Is.EqualTo(-500));
            Assert.That(gameType.GetField("playAudioOffsetMs", members)!.GetValue(game), Is.EqualTo(500));

            // A smaller move (+500 -> +400, proposedJudgedMs = 2300 < 2500) still mutates active play.
            Assert.That(game.ApplyLocalBeatmapOffsetChange(400, showGameplayHud: false), Is.EqualTo(400));
            Assert.That(gameType.GetField("playLocalAudioOffsetMs", members)!.GetValue(game), Is.EqualTo(400));
            Assert.That(gameType.GetField("playAudioOffsetMs", members)!.GetValue(game), Is.EqualTo(400));
            Assert.That(playfield.JudgementOffsetMs, Is.EqualTo(400.0).Within(1e-6));
            Assert.That(recorder.AudioOffsetMs, Is.EqualTo(400));
        }
    }
}
