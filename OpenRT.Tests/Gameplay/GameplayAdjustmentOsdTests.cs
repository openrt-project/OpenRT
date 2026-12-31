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
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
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
    public class GameplayAdjustmentOsdTests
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
            public Key? FreeTypingKey { get; set; }
            public bool AllowScrollSpeed { get; set; } = true;
            public bool AllowOffsetAdjust { get; set; } = true;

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
            public bool ToggleFreeTyping(in TimestampedKeyEvent e) { Calls.Add($"ToggleFree:{e.Key}"); return true; }
            public void PlayfieldText(char character) => Calls.Add($"Text:{character}");
            public void DropTextOfKey(in TimestampedKeyEvent e) => Calls.Add($"DropText:{e.Key}");
            public void PlayfieldKeyDown(in TimestampedKeyEvent e) => Calls.Add($"KeyDown:{e.Key}");
            public void PlayfieldKeyUp(in TimestampedKeyEvent e) => Calls.Add($"KeyUp:{e.Key}");
            public void HoldKeyDown(HoldAction action, bool repeat, double timestampMs) { }
            public void HoldKeyUp(HoldAction action, double timestampMs) { }
            public bool IsPaused => false;
            public PauseMenu PauseMenu { get; } = new();
            public void ResumePlay() { }

            public bool TryAdjustGameplayScrollSpeed(int direction, bool fine)
            {
                if (!AllowScrollSpeed) return false;
                Calls.Add($"Speed:{direction}:{(fine ? "fine" : "coarse")}");
                return true;
            }

            public bool TryAdjustGameplayBeatmapOffset(int deltaMs)
            {
                if (!AllowOffsetAdjust) return false;
                Calls.Add($"Offset:{deltaMs}");
                return true;
            }

            public bool TryResetGameplayBeatmapOffset()
            {
                if (!AllowOffsetAdjust) return false;
                Calls.Add("OffsetReset");
                return true;
            }
        }

        [Test]
        public void OsdStateStartsHiddenThenFadesInHoldsFadesOutAndExpires()
        {
            var osd = new GameplayAdjustmentOsdState();
            Assert.That(osd.IsActive, Is.False);
            Assert.That(osd.IsDrawn(0.0), Is.False);
            Assert.That(osd.Opacity(0.0), Is.EqualTo(0f));
            Assert.That(osd.Snapshot(0.0), Is.Null);

            const double start = 1000.0;
            osd.Show(GameplayAdjustmentKind.ScrollSpeed, 925.0, GameplayAdjustmentNotice.None, start);

            Assert.That(osd.IsActive, Is.True);
            Assert.That(osd.IsDrawn(start), Is.True);
            Assert.That(osd.Opacity(start), Is.EqualTo(0f));
            Assert.That(osd.Opacity(start + GameplayAdjustmentOsdState.FadeInMs * 0.5), Is.GreaterThan(0.5f).And.LessThan(1f));
            Assert.That(osd.Opacity(start + GameplayAdjustmentOsdState.FadeInMs), Is.EqualTo(1f).Within(0.001f));

            // Full hold period stays completely opaque with zero slide offset.
            double holdEnd = start + GameplayAdjustmentOsdState.HoldMs;
            var duringHold = osd.Snapshot(holdEnd - 1.0)!;
            Assert.That(duringHold.Opacity, Is.EqualTo(1f));
            Assert.That(duringHold.SlideOffset, Is.EqualTo(0f));
            Assert.That(duringHold.Kind, Is.EqualTo(GameplayAdjustmentKind.ScrollSpeed));
            Assert.That(duringHold.Value, Is.EqualTo(925.0));

            // Fade-out runs smoothly from 1 to 0 over FadeOutMs.
            float midFadeOut = osd.Opacity(holdEnd + GameplayAdjustmentOsdState.FadeOutMs * 0.5);
            Assert.That(midFadeOut, Is.GreaterThan(0.5f).And.LessThan(1f));
            Assert.That(osd.IsDrawn(holdEnd + GameplayAdjustmentOsdState.FadeOutMs - 1.0), Is.True);

            double expired = holdEnd + GameplayAdjustmentOsdState.FadeOutMs;
            Assert.That(osd.IsDrawn(expired), Is.False);
            Assert.That(osd.Snapshot(expired), Is.Null);
            osd.Update(expired);
            Assert.That(osd.IsActive, Is.False);
        }

        [Test]
        public void RapidUpdatesReplaceInPlaceResetHoldTimerAndRecoverSmoothlyDuringFadeOut()
        {
            var osd = new GameplayAdjustmentOsdState();
            osd.Show(GameplayAdjustmentKind.ScrollSpeed, 900.0, GameplayAdjustmentNotice.None, 100.0);

            // Tap again while fully opaque: replaces in-place without flashing or dipping opacity, and extends hold timer.
            osd.Show(GameplayAdjustmentKind.LocalOffset, 15.0, GameplayAdjustmentNotice.None, 900.0, totalOffsetMs: 35);
            var replaced = osd.Snapshot(900.0)!;
            Assert.That(replaced.Opacity, Is.EqualTo(1f));
            Assert.That(replaced.Kind, Is.EqualTo(GameplayAdjustmentKind.LocalOffset));
            Assert.That(replaced.Value, Is.EqualTo(15.0));
            Assert.That(replaced.SecondaryOffsetMs, Is.EqualTo(35));

            // Still opaque past original 100 + HoldMs because hold restarted at 900 ms.
            Assert.That(osd.Opacity(900.0 + GameplayAdjustmentOsdState.HoldMs - 10.0), Is.EqualTo(1f));

            // Enter fade-out and trigger another update mid-fade: opacity rises smoothly from current level (never drops to 0).
            double midFade = 900.0 + GameplayAdjustmentOsdState.HoldMs + GameplayAdjustmentOsdState.FadeOutMs * 0.6;
            float beforeTap = osd.Opacity(midFade);
            Assert.That(beforeTap, Is.GreaterThan(0.2f).And.LessThan(0.8f));

            osd.Show(GameplayAdjustmentKind.ApproachTime, 1200.0, GameplayAdjustmentNotice.None, midFade);
            Assert.That(osd.Opacity(midFade), Is.EqualTo(beforeTap).Within(0.001f));
            Assert.That(osd.Opacity(midFade + GameplayAdjustmentOsdState.FadeInMs), Is.EqualTo(1f).Within(0.001f));
            Assert.That(osd.Snapshot(midFade + GameplayAdjustmentOsdState.FadeInMs)!.Kind, Is.EqualTo(GameplayAdjustmentKind.ApproachTime));

            osd.Clear();
            Assert.That(osd.IsActive, Is.False);
            Assert.That(osd.Snapshot(midFade + GameplayAdjustmentOsdState.FadeInMs), Is.Null);
        }

        [TestCase(Key.F3, ModifierKeys.None, -1)]
        [TestCase(Key.F4, ModifierKeys.None, 1)]
        [TestCase(Key.F3, ModifierKeys.Shift, -1)]
        [TestCase(Key.F4, ModifierKeys.Shift, 1)]
        [TestCase(Key.F3, ModifierKeys.Alt, null)]
        [TestCase(Key.F4, ModifierKeys.Alt, null)]
        [TestCase(Key.F3, ModifierKeys.Control, null)]
        [TestCase(Key.F4, ModifierKeys.Control, null)]
        [TestCase(Key.F4, ModifierKeys.Gui, null)]
        [TestCase(Key.F5, ModifierKeys.None, null)]
        public void ScrollSpeedDirectionOfMapsF3AndF4AndNeverInterceptsAltF4(Key key, ModifierKeys modifiers, int? expected)
        {
            var e = new TimestampedKeyEvent(key, down: true, modifiers, timestampMs: 100.0);
            Assert.That(GameplayInputLayer.ScrollSpeedDirectionOf(e), Is.EqualTo(expected));
        }

        [TestCase(Key.Number0, ModifierKeys.Alt, true)]
        [TestCase(Key.Number0, ModifierKeys.Control, true)]
        [TestCase(Key.Keypad0, ModifierKeys.Alt, true)]
        [TestCase(Key.Keypad0, ModifierKeys.Control, true)]
        [TestCase(Key.Number0, ModifierKeys.None, false)]
        [TestCase(Key.Number0, ModifierKeys.Shift, false)]
        [TestCase(Key.Number0, ModifierKeys.Gui, false)]
        [TestCase(Key.Number1, ModifierKeys.Alt, false)]
        public void IsOffsetResetMatchesAltOrControlZeroOnly(Key key, ModifierKeys modifiers, bool expected)
        {
            var e = new TimestampedKeyEvent(key, down: true, modifiers, timestampMs: 100.0);
            Assert.That(GameplayInputLayer.IsOffsetReset(e), Is.EqualTo(expected));
        }

        [Test]
        public void GameplayInputLayerRoutesScrollSpeedAndOffsetResetAndRespectsFreeTyping()
        {
            var host = new StubGameplayHost();
            var layer = new GameplayInputLayer(host);

            Assert.That(layer.HandleKeyDown(new TimestampedKeyEvent(Key.F3, true, ModifierKeys.None, 10.0)), Is.True);
            Assert.That(layer.HandleKeyDown(new TimestampedKeyEvent(Key.F4, true, ModifierKeys.Shift, 20.0)), Is.True);
            Assert.That(layer.HandleKeyDown(new TimestampedKeyEvent(Key.Number0, true, ModifierKeys.Alt, 30.0)), Is.True);
            Assert.That(layer.HandleKeyDown(new TimestampedKeyEvent(Key.Number0, true, ModifierKeys.Alt, 40.0, repeat: true)), Is.True);
            Assert.That(host.Calls, Is.EqualTo(new[]
            {
                "Speed:-1:coarse", "DropText:F3",
                "Speed:1:fine", "DropText:F4",
                "OffsetReset", "DropText:Number0"
            }));

            // Works under autoplay too (visual adjustment allowed).
            host.Calls.Clear();
            host.IsAutoplay = true;
            Assert.That(layer.HandleKeyDown(new TimestampedKeyEvent(Key.F4, true, ModifierKeys.None, 50.0)), Is.True);
            Assert.That(host.Calls, Is.EqualTo(new[] { "Speed:1:coarse", "DropText:F4" }));

            // Yields to explicit FreeTypingKey binding on F3.
            host.Calls.Clear();
            host.IsAutoplay = false;
            host.FreeTypingKey = Key.F3;
            Assert.That(layer.HandleKeyDown(new TimestampedKeyEvent(Key.F3, true, ModifierKeys.None, 60.0)), Is.True);
            Assert.That(host.Calls, Is.EqualTo(new[] { "ToggleFree:F3" }));

            // Yields while the free typing box is open.
            host.Calls.Clear();
            host.FreeTypingKey = null;
            host.IsFreeTypingOpen = true;
            Assert.That(layer.HandleKeyDown(new TimestampedKeyEvent(Key.F4, true, ModifierKeys.None, 70.0)), Is.True);
            Assert.That(layer.HandleKeyDown(new TimestampedKeyEvent(Key.Number0, true, ModifierKeys.Control, 80.0)), Is.True);
            Assert.That(host.Calls, Is.EqualTo(new[] { "KeyDown:F4", "KeyDown:Number0" }));
        }

        [Test]
        public void ManiaScrollSpeedAdjustsDefaultAndProfileOverridesAndTriggersOsdInLiveReplayAndAutoplay()
        {
            using var rig = new ScreenRig();
            var game = (Game)typeof(ScreenRig).GetField("game", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(rig)!;
            var gameType = typeof(Game);
            const BindingFlags members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            var vsrgSettings = (VsrgSettings)gameType.GetField("vsrgSettings", members)!.GetValue(game)!;
            var audio = (AudioManager)gameType.GetField("audioManager", members)!.GetValue(game)!;
            var scores = (ScoreProcessor)gameType.GetField("scoreProcessor", members)!.GetValue(game)!;
            var stack = (InputStack)gameType.GetField("inputStack", members)!.GetValue(game)!;

            var mode = new VsrgGameMode(rig.Skins, audio, scores);
            var diff = new BeatmapDifficulty
            {
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                Name = "4K Speed Test",
                OverallDifficulty = 8.0,
                Notes = new List<HitNote>
                {
                    new() { Column = 0, TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(3000), EndTime = TimeSpan.FromMilliseconds(3000) }
                }
            };
            diff.ChartHash = NotesIdentity.Resolve(diff)!;
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Speed Song", ArtistName = "Artist" } };
            diff.ParentSet = set;

            vsrgSettings.ScrollSpeed.Value = 900.0;
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = diff,
                Keymode = KeymodeKey.Vsrg(4),
                PlaybackRate = 1.0,
                VsrgRulesetId = OrtrReplay.RulesetVsrgTimedOd,
                VsrgScrollPixelsPerSecond = 900.0,
                KeybindMap = VsrgKeybindMap.CreateDefault(KeymodeKey.Vsrg(4))
            });

            gameType.GetField("currentScreen", members)!.SetValue(game, ScreenState.Gameplay);
            gameType.GetField("activeGameMode", members)!.SetValue(game, mode);
            gameType.GetField("currentDifficulty", members)!.SetValue(game, diff);

            // Live play: F4 (+25 px/s), Shift+F3 (-5 px/s) -> 920 px/s.
            stack.KeyDown(new TimestampedKeyEvent(Key.F4, true, ModifierKeys.None, 100.0));
            Assert.That(vsrgSettings.ScrollSpeed.Value, Is.EqualTo(925.0).Within(1e-6));
            Assert.That(mode.VsrgPlayfield.ScrollPixelsPerSecond, Is.EqualTo(925.0).Within(1e-6));
            Assert.That(game.CurrentGameplayAdjustmentSnapshot!.Kind, Is.EqualTo(GameplayAdjustmentKind.ScrollSpeed));
            Assert.That(game.CurrentGameplayAdjustmentSnapshot.Value, Is.EqualTo(925.0).Within(1e-6));
            Assert.That(GameplayAdjustmentOsdView.TitleOf(game.CurrentGameplayAdjustmentSnapshot.Kind), Is.EqualTo(Texts.Play.OsdScrollSpeed()));
            Assert.That(GameplayAdjustmentOsdView.ValueOf(game.CurrentGameplayAdjustmentSnapshot), Is.EqualTo(SettingsLabels.PixelsPerSecond(925.0)));

            stack.KeyDown(new TimestampedKeyEvent(Key.F3, true, ModifierKeys.Shift, 120.0));
            Assert.That(vsrgSettings.ScrollSpeed.Value, Is.EqualTo(920.0).Within(1e-6));
            Assert.That(mode.VsrgPlayfield.ScrollPixelsPerSecond, Is.EqualTo(920.0).Within(1e-6));

            // Per-keymode override: mutates only 4K profile, leaving shared default untouched.
            vsrgSettings.SetProfileScrollSpeed(KeymodeKey.Vsrg(4), 1100.0);
            stack.KeyDown(new TimestampedKeyEvent(Key.F4, true, ModifierKeys.None, 140.0));
            Assert.That(vsrgSettings.Resolve(KeymodeKey.Vsrg(4)).ScrollSpeedPxPerSec, Is.EqualTo(1125.0).Within(1e-6));
            Assert.That(vsrgSettings.ScrollSpeed.Value, Is.EqualTo(920.0).Within(1e-6));
            Assert.That(mode.VsrgPlayfield.ScrollPixelsPerSecond, Is.EqualTo(1125.0).Within(1e-6));

            // Autoplay & replay: scroll speed adjustment still works and updates the OSD.
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = diff,
                Keymode = KeymodeKey.Vsrg(4),
                PlaybackRate = 1.0,
                IsAutoplay = true,
                VsrgRulesetId = OrtrReplay.RulesetVsrgTimedOd,
                VsrgScrollPixelsPerSecond = 1125.0,
                KeybindMap = VsrgKeybindMap.CreateDefault(KeymodeKey.Vsrg(4))
            });
            stack.KeyDown(new TimestampedKeyEvent(Key.F3, true, ModifierKeys.None, 160.0));
            Assert.That(mode.VsrgPlayfield.ScrollPixelsPerSecond, Is.EqualTo(1100.0).Within(1e-6));
            Assert.That(game.CurrentGameplayAdjustmentSnapshot!.Value, Is.EqualTo(1100.0).Within(1e-6));

            // Replay playback: scroll speed remains adjustable and clamps cleanly at bounds.
            var replay = new OrtrReplay
            {
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(diff.ChartHash),
                PlayedAtUnixSeconds = 1_784_116_800UL,
                GameVersion = GameVersion.Current,
                Ruleset = OrtrReplay.RulesetVsrgTimedOd,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                RatePermille = 1000,
                KeyCount = 4,
                WindowsTicks = new long[] { 165_000, 345_000, 675_000, 975_000, 1_215_000, 1_585_000 },
                ReleaseWindowsTicks = new long[] { 165_000, 345_000, 675_000, 975_000, 1_215_000, 1_585_000 },
                Events = new List<OrtrEvent>()
            };
            gameType.GetField("activeReplayPlayer", members)!.SetValue(game, new ReplayPlayer(replay));
            vsrgSettings.SetProfileScrollSpeed(KeymodeKey.Vsrg(4), VsrgSettings.MaxScrollSpeedPxPerSec);
            stack.KeyDown(new TimestampedKeyEvent(Key.F4, true, ModifierKeys.None, 180.0));
            Assert.That(mode.VsrgPlayfield.ScrollPixelsPerSecond, Is.EqualTo(VsrgSettings.MaxScrollSpeedPxPerSec).Within(1e-6));
            Assert.That(game.CurrentGameplayAdjustmentSnapshot!.Value, Is.EqualTo(VsrgSettings.MaxScrollSpeedPxPerSec).Within(1e-6));

            vsrgSettings.SetProfileScrollSpeed(KeymodeKey.Vsrg(4), VsrgSettings.MinScrollSpeedPxPerSec);
            stack.KeyDown(new TimestampedKeyEvent(Key.F3, true, ModifierKeys.None, 200.0));
            Assert.That(mode.VsrgPlayfield.ScrollPixelsPerSecond, Is.EqualTo(VsrgSettings.MinScrollSpeedPxPerSec).Within(1e-6));
            Assert.That(game.CurrentGameplayAdjustmentSnapshot!.Value, Is.EqualTo(VsrgSettings.MinScrollSpeedPxPerSec).Within(1e-6));
            gameType.GetField("activeReplayPlayer", members)!.SetValue(game, null);

            // Mania post-cutoff: a bound lane key on '-' does not pop up the locked-offset OSD.
            var customBinds = VsrgKeybindMap.CreateDefault(KeymodeKey.Vsrg(4));
            Assert.That(customBinds.TrySetPrimary(0, Key.Minus, out _), Is.True);
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = diff,
                Keymode = KeymodeKey.Vsrg(4),
                PlaybackRate = 1.0,
                VsrgRulesetId = OrtrReplay.RulesetVsrgTimedOd,
                VsrgScrollPixelsPerSecond = 900.0,
                KeybindMap = customBinds
            });
            gameType.GetField("playFirstObjectMs", members)!.SetValue(game, 0.0);
            gameType.GetMethod("ClearGameplayAdjustmentOsd", members)!.Invoke(game, null);
            Assert.That(game.TryAdjustGameplayBeatmapOffset(-5, Key.Minus), Is.False);
            Assert.That(game.CurrentGameplayAdjustmentSnapshot, Is.Null);
        }

        [Test]
        public void RhythmTyperApproachTimeAndLocalOffsetShareUnifiedOsdAcrossPreAndPostCutoff()
        {
            using var rig = new ScreenRig();
            var game = (Game)typeof(ScreenRig).GetField("game", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(rig)!;
            var gameType = typeof(Game);
            const BindingFlags members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            var set = rig.Sets[0];
            var diff = set.Difficulties[0];
            diff.Notes = new List<HitNote>
            {
                new() { Key = "a", TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(3000), EndTime = TimeSpan.FromMilliseconds(3000) }
            };
            diff.TypingSections = new List<TypingSection>
            {
                new() { StartTime = TimeSpan.FromMilliseconds(4000), EndTime = TimeSpan.FromMilliseconds(6000), Text = "test-word" }
            };
            diff.IsLoaded = true;
            diff.HasNoIdentity = false;
            diff.ChartHash = "";
            diff.ChartHash = NotesIdentity.Resolve(diff)!;

            var clock = new FixedClock { CurrentTime = 500.0 };
            var masterClock = (InterpolatingFramedClock)gameType.GetField("masterClock", members)!.GetValue(game)!;
            masterClock.ChangeSource(clock);
            masterClock.ProcessFrame();

            var playfield = (PlayfieldDrawable)gameType.GetField("playfield", members)!.GetValue(game)!;
            playfield.LoadDifficulty(diff);

            rig.Skins.ApproachTimeMs.Value = 1300;
            rig.Skins.AudioOffset.Value = 20;
            game.SetLocalBeatmapOffsetMs(diff, 10);

            gameType.GetField("currentScreen", members)!.SetValue(game, ScreenState.Gameplay);
            gameType.GetField("currentBeatmapSet", members)!.SetValue(game, set);
            gameType.GetField("currentDifficulty", members)!.SetValue(game, diff);
            gameType.GetField("playGlobalAudioOffsetMs", members)!.SetValue(game, 20);
            gameType.GetField("playLocalAudioOffsetMs", members)!.SetValue(game, 10);
            gameType.GetField("playAudioOffsetMs", members)!.SetValue(game, 30);
            gameType.GetField("playOffsetsLocked", members)!.SetValue(game, true);
            gameType.GetField("playFirstObjectMs", members)!.SetValue(game, 3000.0);

            var stack = (InputStack)gameType.GetField("inputStack", members)!.GetValue(game)!;

            // RhythmTyper approach time: F4 faster (-50 ms -> 1250 ms), Shift+F3 slower (+10 ms -> 1260 ms).
            stack.KeyDown(new TimestampedKeyEvent(Key.F4, true, ModifierKeys.None, 100.0));
            Assert.That(rig.Skins.ApproachTimeMs.Value, Is.EqualTo(1250));
            Assert.That(game.CurrentGameplayAdjustmentSnapshot!.Kind, Is.EqualTo(GameplayAdjustmentKind.ApproachTime));
            Assert.That(GameplayAdjustmentOsdView.TitleOf(game.CurrentGameplayAdjustmentSnapshot.Kind), Is.EqualTo(Texts.Play.OsdApproachTime()));
            Assert.That(GameplayAdjustmentOsdView.ValueOf(game.CurrentGameplayAdjustmentSnapshot), Is.EqualTo(SettingsLabels.Milliseconds(1250)));

            stack.KeyDown(new TimestampedKeyEvent(Key.F3, true, ModifierKeys.Shift, 120.0));
            Assert.That(rig.Skins.ApproachTimeMs.Value, Is.EqualTo(1260));
            Assert.That(game.CurrentGameplayAdjustmentSnapshot!.Value, Is.EqualTo(1260.0));

            // Immediately switching to local offset replaces the same OSD in-place and shows Total when global != 0.
            stack.KeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.None, 140.0));
            Assert.That(game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(15));
            var offsetSnap = game.CurrentGameplayAdjustmentSnapshot!;
            Assert.That(offsetSnap.Kind, Is.EqualTo(GameplayAdjustmentKind.LocalOffset));
            Assert.That(offsetSnap.Value, Is.EqualTo(15.0));
            Assert.That(offsetSnap.Notice, Is.EqualTo(GameplayAdjustmentNotice.None));
            Assert.That(offsetSnap.SecondaryOffsetMs, Is.EqualTo(35));
            Assert.That(GameplayAdjustmentOsdView.SublineOf(offsetSnap), Is.EqualTo(Texts.Play.OsdTotalOffset(ChartStateStore.FormatSignedMilliseconds(35))));

            // Alt+0 resets local offset to 0 ms pre-cutoff.
            stack.KeyDown(new TimestampedKeyEvent(Key.Number0, true, ModifierKeys.Alt, 160.0));
            Assert.That(game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(0));
            Assert.That(game.CurrentGameplayAdjustmentSnapshot!.Value, Is.EqualTo(0.0));

            // Past the cutoff (3100 ms, outside the 4000..6000 ms typing section): does NOT mutate offset, shows PauseToAdjust.
            clock.CurrentTime = 3100.0;
            masterClock.ProcessFrame();
            game.GameplayAdjustmentOsd.Clear();
            stack.KeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.None, 200.0));
            Assert.That(game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(0));
            Assert.That(game.CurrentGameplayAdjustmentSnapshot, Is.Not.Null);
            Assert.That(game.CurrentGameplayAdjustmentSnapshot!.Kind, Is.EqualTo(GameplayAdjustmentKind.LocalOffset));
            Assert.That(game.CurrentGameplayAdjustmentSnapshot.Notice, Is.EqualTo(GameplayAdjustmentNotice.PauseToAdjust));
            Assert.That(GameplayAdjustmentOsdView.SublineOf(game.CurrentGameplayAdjustmentSnapshot), Is.EqualTo(Texts.Play.OsdPauseToAdjust()));

            // Inside an active typing section (4500 ms): pressing '-' does NOT pop up the OSD.
            clock.CurrentTime = 4500.0;
            masterClock.ProcessFrame();
            gameType.GetMethod("ClearGameplayAdjustmentOsd", members)!.Invoke(game, null);
            stack.KeyDown(new TimestampedKeyEvent(Key.Minus, true, ModifierKeys.None, 220.0));
            Assert.That(game.CurrentGameplayAdjustmentSnapshot, Is.Null);

            // Replay playback in RhythmTyper: approach time remains adjustable and clamps at bounds, while offset stays ignored.
            var replay = new OrtrReplay
            {
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(diff.ChartHash),
                PlayedAtUnixSeconds = 1_784_116_800UL,
                GameVersion = GameVersion.Current,
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                RatePermille = 1000,
                AudioOffsetMs = 0,
                WindowsTicks = new long[] { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 },
                ReleaseWindowsTicks = new long[] { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 },
                Events = new List<OrtrEvent>()
            };
            gameType.GetField("activeReplayPlayer", members)!.SetValue(game, new ReplayPlayer(replay));
            rig.Skins.ApproachTimeMs.Value = rig.Skins.ApproachTimeMs.MinValue;
            stack.KeyDown(new TimestampedKeyEvent(Key.F4, true, ModifierKeys.None, 240.0));
            Assert.That(rig.Skins.ApproachTimeMs.Value, Is.EqualTo(rig.Skins.ApproachTimeMs.MinValue));
            Assert.That(game.CurrentGameplayAdjustmentSnapshot!.Kind, Is.EqualTo(GameplayAdjustmentKind.ApproachTime));
            Assert.That(game.CurrentGameplayAdjustmentSnapshot.Value, Is.EqualTo(rig.Skins.ApproachTimeMs.MinValue));

            gameType.GetMethod("ClearGameplayAdjustmentOsd", members)!.Invoke(game, null);
            Assert.That(game.TryAdjustGameplayBeatmapOffset(5), Is.False);
            Assert.That(game.CurrentGameplayAdjustmentSnapshot, Is.Null);
        }
    }
}
