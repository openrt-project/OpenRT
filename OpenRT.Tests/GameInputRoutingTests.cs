using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Mods;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Tests.MapDownloads;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// Which layer a key, character, click or wheel turn reaches in the game's own stack, with the real settings, skin
    /// editor and mod select screens and a host that only records what it was asked to do.
    /// </summary>
    [TestFixture]
    public class GameInputRoutingTests
    {
        private sealed class FakeHost : IGameInputHost
        {
            public List<string> Calls { get; } = new();
            public ScreenState CurrentScreen { get; set; } = ScreenState.SongSelect;
            public SkinEditorScreen SkinEditor { get; set; } = null!;
            public bool HasGallery { get; set; } = true;
            public bool GalleryOpen { get; set; }
            public bool SettingsOpen { get; set; }
            public bool SkinEditorOpen { get; set; }
            public string Search { get; set; } = "";
            public bool IsAutoplay { get; set; }
            public bool SkipOnOffer { get; set; }
            public Vector2 SkipButton { get; set; } = new(500f, 200f);

            public Vector2 ToCanvas(Vector2 windowPoint, float canvasWidth, float canvasHeight) => windowPoint;

            public bool IsSongSelectHeaderPopupOpen => IsSongSelectRulesetMenuOpen || IsModeMenuOpen;
            public Vector2 HeaderPoint { get; } = new(1500f, 30f);
            public bool IsForSongSelectHeader(Vector2 windowPoint) => IsSongSelectHeaderPopupOpen || windowPoint == HeaderPoint;

            public bool PressSongSelectHeader(Vector2 windowPoint, double timestampMs)
            {
                if (!IsForSongSelectHeader(windowPoint)) return false;
                Calls.Add("PressSongSelectHeader");
                return true;
            }

            public VolumeControlState Volume { get; set; } = null!;
            public Vector2 VolumeCardPoint { get; } = new(40f, 500f);
            public Vector2 VolumeMusicPoint { get; } = new(50f, 600f);
            public Vector2 VolumeMutePoint { get; } = new(60f, 700f);

            public VolumeHit VolumeHitAt(Vector2 windowPoint)
            {
                if (windowPoint == VolumeMutePoint) return new VolumeHit(VolumeHitKind.Mute);
                if (windowPoint == VolumeMusicPoint) return new VolumeHit(VolumeHitKind.Meter, VolumeMeter.Music);
                return windowPoint == VolumeCardPoint ? new VolumeHit(VolumeHitKind.Card) : VolumeHit.Outside;
            }

            public void RequestScreenshot() => Calls.Add("Screenshot");
            public void CycleWindowMode() => Calls.Add("WindowMode");

            public bool ToggleGallery()
            {
                if (!HasGallery) return false;
                GalleryOpen = !GalleryOpen;
                Calls.Add("ToggleGallery");
                return true;
            }

            public void CloseGallery()
            {
                GalleryOpen = false;
                Calls.Add("CloseGallery");
            }

            public void HandleGalleryKey(Key key) => Calls.Add($"GalleryKey:{key}");

            public void OpenSettings()
            {
                SettingsOpen = true;
                Calls.Add("OpenSettings");
            }

            public void CloseSettings()
            {
                SettingsOpen = false;
                SkinEditorOpen = false;
                Calls.Add("CloseSettings");
            }

            public bool SettingsSidebarOpen { get; set; }

            public void OpenSettingsSidebar()
            {
                SettingsSidebarOpen = true;
                Calls.Add("OpenSettingsSidebar");
            }

            public void CloseSettingsSidebar()
            {
                SettingsSidebarOpen = false;
                Calls.Add("CloseSettingsSidebar");
            }

            public bool HasSearchQuery => Search.Length > 0;

            public bool IsSearchFocused { get; set; }

            public void TypeSearch(char character)
            {
                IsSearchFocused = true;
                Search += character;
                Calls.Add($"TypeSearch:{character}");
            }

            public void EraseSearch(bool wholeQuery)
            {
                Search = wholeQuery ? "" : Search[..^1];
                IsSearchFocused = Search.Length > 0;
                Calls.Add($"EraseSearch:{wholeQuery}");
            }

            public void ClearSearch()
            {
                Search = "";
                IsSearchFocused = false;
                Calls.Add("ClearSearch");
            }

            public void CycleSort() => Calls.Add("CycleSort");
            public void RefreshLibrary() => Calls.Add("RefreshLibrary");
            public void OpenMods() => Calls.Add("OpenMods");
            public void MoveSelection(int direction, bool repeat)
            {
                IsSearchFocused = false;
                Calls.Add($"MoveSelection:{direction}:{repeat}");
            }
            public void ConfirmSelection()
            {
                IsSearchFocused = false;
                Calls.Add("ConfirmSelection");
            }
            public bool FocusOnButton { get; set; }
            public void MoveSongSelectFocus(int direction) => Calls.Add($"MoveSongSelectFocus:{direction}");

            public bool ActivateSongSelectButton()
            {
                Calls.Add("ActivateSongSelectButton");
                return FocusOnButton;
            }

            public bool FocusOnDifficulty { get; set; }

            public bool MoveSongSelectDifficulty(int direction)
            {
                Calls.Add($"MoveSongSelectDifficulty:{direction}");
                return FocusOnDifficulty;
            }

            public bool CanCycleKeymode { get; set; }
            public bool CycleSongSelectKeymode(int direction)
            {
                if (!CanCycleKeymode) return false;
                Calls.Add($"CycleSongSelectKeymode:{direction}");
                return true;
            }

            public bool IsSongSelectRulesetMenuOpen { get; set; }
            public bool HandleSongSelectRulesetMenuKey(Key key)
            {
                if (!IsSongSelectRulesetMenuOpen) return false;
                Calls.Add($"RulesetMenuKey:{key}");
                if (key == Key.Escape) IsSongSelectRulesetMenuOpen = false;
                return key is Key.Up or Key.Down or Key.Enter or Key.KeypadEnter or Key.Space or Key.Escape;
            }

            public void CloseSongSelectRulesetMenu()
            {
                IsSongSelectRulesetMenuOpen = false;
                Calls.Add("CloseSongSelectRulesetMenu");
            }

            // Where a button of song select's menu rail is, beside whatever panel is open; nowhere until a test says so.
            public Vector2 RailButton { get; set; } = new(-1f, -1f);
            public bool IsOnMenuRail(Vector2 windowPoint) => windowPoint == RailButton;

            public void MoveMenuRailPointer(Vector2 windowPoint, double timestampMs) => Calls.Add($"MoveMenuRailPointer:{timestampMs}");
            public void MovePointerBesidePanel(Vector2 windowPoint, double timestampMs) => Calls.Add($"MovePointerBesidePanel:{timestampMs}");

            public bool PressMenuRail(Vector2 windowPoint)
            {
                if (windowPoint != RailButton) return false;
                Calls.Add("PressMenuRail");
                return true;
            }

            public bool IsModeMenuOpen { get; set; }
            public bool HandleSongSelectModeMenuKey(Key key)
            {
                if (!IsModeMenuOpen) return false;
                Calls.Add($"ModeMenuKey:{key}");
                if (key is Key.Enter or Key.KeypadEnter or Key.Space) IsModeMenuOpen = false;
                return true;
            }

            public bool CanMoveTopControl { get; set; }
            public bool MoveSongSelectTopControl(int direction)
            {
                if (!CanMoveTopControl) return false;
                Calls.Add($"MoveSongSelectTopControl:{direction}");
                return true;
            }

            public bool CanCycleResultsRuleset { get; set; }
            public bool CycleResultsRuleset(int direction)
            {
                if (!CanCycleResultsRuleset) return false;
                Calls.Add($"CycleResultsRuleset:{direction}");
                return true;
            }

            public void MoveResultsFocus(int direction) => Calls.Add($"MoveResultsFocus:{direction}");
            public void ActivateResultsFocus() => Calls.Add("ActivateResultsFocus");
            public void MoveResultsPointer(Vector2 windowPoint) => Calls.Add("MoveResultsPointer");

            public void PressSongSelect(Vector2 windowPoint, double timestampMs) => Calls.Add($"PressSongSelect:{timestampMs}");
            public void MoveSongSelectPointer(Vector2 windowPoint, double timestampMs) => Calls.Add($"MoveSongSelectPointer:{timestampMs}");
            public void ReleaseSongSelect(Vector2 windowPoint, double timestampMs) => Calls.Add($"ReleaseSongSelect:{timestampMs}");
            public void ScrollSongList(float notches) => Calls.Add($"ScrollSongList:{notches}");
            public Vector2 SpeedChipPoint { get; set; } = new(1480f, 32f);
            public bool TryStepSongSelectSpeedWheel(float notches, Vector2 windowPoint, ModifierKeys modifiers)
            {
                if (windowPoint != SpeedChipPoint) return false;
                Calls.Add($"SpeedWheel:{notches}:{modifiers}");
                return true;
            }
            public void StepSongSelectSpeed(int deltaSteps) => Calls.Add($"StepSpeed:{deltaSteps}");
            public void ResetSongSelectSpeed() => Calls.Add("ResetSpeed");
            public void ReturnToSongSelect() => Calls.Add("ReturnToSongSelect");
            public void RetryPlay() => Calls.Add("RetryPlay");
            public void ClickResults(Vector2 windowPoint) => Calls.Add("ClickResults");

            public bool TrySkipIntro()
            {
                Calls.Add("TrySkipIntro");
                return SkipOnOffer;
            }

            public bool IsOverSkipButton(Vector2 windowPoint) => windowPoint == SkipButton;
            public void PlayfieldText(char character) => Calls.Add($"PlayfieldText:{character}");
            public void PlayfieldKeyDown(in TimestampedKeyEvent e) => Calls.Add($"PlayfieldDown:{e.Key}");
            public void PlayfieldKeyUp(in TimestampedKeyEvent e) => Calls.Add($"PlayfieldUp:{e.Key}");

            public Key? FreeTypingKey { get; set; }

            public bool IsFreeTypingOpen { get; set; }

            // Stands for the playfield's own rules (a section open or just ended): the box stays shut while this is false.
            public bool FreeTypingMayOpen { get; set; } = true;

            public bool ToggleFreeTyping(in TimestampedKeyEvent e)
            {
                Calls.Add($"ToggleFreeTyping:{e.Key}");
                return FreeTypingMayOpen && !IsAutoplay;
            }

            // The game's own guard, so a test that strikes a key and types its character sees what the game's input loop would route.
            public BoundKeyTextGuard TextGuard { get; } = new();

            public void DropTextOfKey(in TimestampedKeyEvent e) => TextGuard.Taken(e.Key, e.Modifiers, e.TimestampMs);

            public bool HasPendingSearchText(double timestampMs) => TextGuard.HasPriorPendingText(timestampMs);

            // The hold meters are the real ones; a test advances time with Tick, as the game's update does.
            public HoldToAct Holds { get; } = new();
            public int HoldMs { get; set; } = 3000;
            public bool IsPaused { get; set; }
            public PauseMenu PauseMenu { get; } = new();

            public void HoldKeyDown(HoldAction action, bool repeat, double timestampMs)
            {
                Calls.Add($"HoldDown:{action}:{repeat}");
                if (Holds.Press(action, repeat, (long)timestampMs, HoldMs)) Perform(action);
            }

            public void HoldKeyUp(HoldAction action, double timestampMs)
            {
                Calls.Add($"HoldUp:{action}");
                if (Holds.Release(action, (long)timestampMs)) Perform(action);
            }

            public void Tick(long nowMs)
            {
                if (Holds.Tick(nowMs) is { } action) Perform(action);
            }

            private void Perform(HoldAction action)
            {
                if (action == HoldAction.Pause)
                {
                    IsPaused = true;
                    PauseMenu.Reset();
                    Calls.Add("Pause");
                }
                else
                {
                    Calls.Add("QuickRetry");
                }
            }

            public void ResumePlay()
            {
                IsPaused = false;
                Calls.Add("ResumePlay");
            }
        }

        private string dir = "";

        // The callbacks of the file picks the skin editor asked for; calling one gives the editor that file.
        private readonly List<Action<string>> pickedFiles = new();
        private string chosenSkin = "default";
        private SkinManager skins = null!;
        private AudioManager audio = null!;
        private FakeHost host = null!;
        private SettingsScreen settings = null!;
        private SettingsSidebar sidebar = null!;
        private SkinEditorScreen editor = null!;
        private ModSelectScreen modSelect = null!;
        private InputStack stack = null!;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-input-routing-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            audio = new AudioManager();
            host = new FakeHost { Volume = new VolumeControlState(new AudioVolumeLevels(audio)) };
            pickedFiles.Clear();
            chosenSkin = "default";
            toasts = new NotificationOverlay(_ => null!);
            var environment = new SettingsEnvironment(
                skins, audio, () => new[] { "default", "other" }, () => chosenSkin, name => chosenSkin = name, () => true, () => { }, () => { }, Toasts: toasts);
            settings = new SettingsScreen(environment, () => host.CloseSettings());
            sidebar = new SettingsSidebar(environment, () => host.CloseSettingsSidebar(), (query, bySpace) =>
            {
                host.Calls.Add($"OpenPageFromSidebar:{sidebar.Place.Section}:{query}");
                host.CloseSettingsSidebar();
                host.OpenSettings();
                // As the game does: the page opens on the search, and the Space that opened it is no part of it.
                if (query.Length > 0) settings.SetQuery(query);
                if (bySpace) settings.IgnoreNextSpace();
            });
            editor = new SkinEditorScreen(new SkinEditorEnvironment(
                skins, Path.Combine(dir, "Exports"), () => true, (_, chosen) => pickedFiles.Add(chosen), toasts), () =>
            {
                host.SkinEditorOpen = false;
                host.Calls.Add("LeaveSkinEditor");
            });
            modManager = new ModManager();
            modRhythmJudgeLevel = new OpenRT.Framework.Bindables.BindableInt(
                OpenRT.Gameplay.Scoring.RhythmJudgeRules.DefaultLevel, OpenRT.Gameplay.Scoring.RhythmJudgeRules.MinLevel, OpenRT.Gameplay.Scoring.RhythmJudgeRules.MaxLevel, 1);
            modSelect = new ModSelectScreen(modManager, modRhythmJudgeLevel);
            host.SkinEditor = editor;
            visibility = new FocusVisibility();
            settings.Visibility = visibility;
            sidebar.Visibility = visibility;
            editor.Visibility = visibility;
            modSelect.Visibility = visibility;
            stack = GameInputLayout.Create(host, settings, sidebar, modSelect, visibility, toasts, () => new Vector2(1920f, 1080f));
        }

        private NotificationOverlay toasts = null!;
        private FocusVisibility visibility = null!;
        private ModManager modManager = null!;
        private OpenRT.Framework.Bindables.BindableInt modRhythmJudgeLevel = null!;

        [TearDown]
        public void TearDown()
        {
            editor.Dispose();
            toasts.Dispose();
            audio.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private bool Press(Key key, ModifierKeys modifiers = ModifierKeys.None, bool repeat = false) =>
            stack.KeyDown(new TimestampedKeyEvent(key, true, modifiers, 0.0, repeat));

        private bool Release(Key key) => stack.KeyUp(new TimestampedKeyEvent(key, false, ModifierKeys.None, 0.0));

        private void Type(string text)
        {
            foreach (char character in text) stack.Text(character);
        }

        private void OpenSettings()
        {
            settings.Open();
            host.SettingsOpen = true;
        }

        private void OpenSkinEditor()
        {
            OpenSettings();
            Assert.That(editor.Open(), Is.True);
            host.SkinEditorOpen = true;
            FocusKeyColour();
        }

        // The editor opens on Key shape, then Key size and Key spacing; the tests start on the first row of the skin's own colors.
        private void FocusKeyColour()
        {
            for (int i = 0; i < 3; i++) Press(Key.Down);
            Assert.That(editor.FocusedControl, Is.EqualTo(Texts.Skins.KeyColour()));
        }

        private void OpenModSelect() => modSelect.Open();

        private void SetScreen(ScreenState screen) => host.CurrentScreen = screen;

        // ---------------------------------------------------------------- the shortcuts that work whatever is open

        [TestCase("song select")]
        [TestCase("results")]
        [TestCase("gameplay")]
        [TestCase("settings")]
        [TestCase("skin editor")]
        [TestCase("mod select")]
        [TestCase("gallery")]
        public void TheWindowModeKeysWorkOnEveryScreenAndOverlay(string state)
        {
            switch (state)
            {
                case "results": SetScreen(ScreenState.Results); break;
                case "gameplay": SetScreen(ScreenState.Gameplay); break;
                case "settings": OpenSettings(); break;
                case "skin editor": OpenSkinEditor(); break;
                case "mod select": OpenModSelect(); break;
                case "gallery": host.GalleryOpen = true; break;
            }

            Assert.That(Press(Key.F11), Is.True);
            Assert.That(Press(Key.Enter, ModifierKeys.Alt), Is.True);
            Assert.That(host.Calls, Is.EqualTo(new[] { "WindowMode", "WindowMode" }));
        }

        [Test]
        public void AScreenshotIsTakenOnceForAHeldF12()
        {
            OpenSettings();

            Press(Key.F12);
            Press(Key.F12, repeat: true);

            Assert.That(host.Calls, Is.EqualTo(new[] { "Screenshot" }));
        }

        [TestCase(Key.O, ModifierKeys.Control, "OpenSettingsSidebar")]
        [TestCase(Key.F11, ModifierKeys.None, "WindowMode")]
        [TestCase(Key.Enter, ModifierKeys.Alt, "WindowMode")]
        public void AHeldShortcutActsOnce(Key key, ModifierKeys modifiers, string does)
        {
            Press(key, modifiers);
            Press(key, modifiers, repeat: true);
            Press(key, modifiers, repeat: true);

            Assert.That(host.Calls, Is.EqualTo(new[] { does }));
        }

        [Test]
        public void AHeldF1LeavesTheModsOpen()
        {
            OpenModSelect();

            Press(Key.F1, repeat: true);
            Assert.That(modSelect.IsOpen, Is.True);

            Press(Key.F1);
            Assert.That(modSelect.IsOpen, Is.False);
        }

        [Test]
        public void ControlShiftGTogglesTheGalleryOverTheSettingsAndTheModSelect()
        {
            OpenSettings();
            OpenModSelect();

            Press(Key.G, ModifierKeys.Control | ModifierKeys.Shift);

            Assert.That(host.GalleryOpen, Is.True);
            Assert.That(host.Calls, Is.EqualTo(new[] { "ToggleGallery" }));
        }

        // ---------------------------------------------------------------- the volume control

        private bool AltKey(Key key, double timestampMs) =>
            stack.KeyDown(new TimestampedKeyEvent(key, true, ModifierKeys.Alt, timestampMs));

        // Shows the control at 0 ms with the master volume at 50; the first press only shows it.
        private void ShowVolumeControl()
        {
            audio.MasterVolume.Value = 50;
            AltKey(Key.Up, 0.0);
            Assert.That(host.Volume.Visible, Is.True);
        }

        [Test]
        public void AltAndTheWheelReachTheVolumeControlBeforeTheSongList()
        {
            audio.MasterVolume.Value = 50;

            Assert.That(stack.Wheel(1f, new Vector2(900f, 500f), ModifierKeys.Alt, 1000.0), Is.True);
            Assert.That(host.Volume.Visible, Is.True);
            Assert.That(audio.MasterVolume.Value, Is.EqualTo(50.0), "the first notch only shows the control");

            Assert.That(stack.Wheel(1f, new Vector2(900f, 500f), ModifierKeys.Alt, 1400.0), Is.True);
            Assert.That(audio.MasterVolume.Value, Is.EqualTo(51.0));
            Assert.That(stack.Wheel(-1f, new Vector2(900f, 500f), ModifierKeys.Alt, 1800.0), Is.True);
            Assert.That(audio.MasterVolume.Value, Is.EqualTo(50.0));
            Assert.That(host.Calls, Is.Empty, "the song list was not scrolled");
        }

        [Test]
        public void AWheelTurnWithoutAltStillScrollsTheSongListAndLeavesTheControlHidden()
        {
            stack.Wheel(1f, new Vector2(900f, 500f), ModifierKeys.None, 1000.0);
            stack.Wheel(1f, new Vector2(900f, 500f), ModifierKeys.Control, 1100.0);

            Assert.That(host.Calls, Is.EqualTo(new[] { "ScrollSongList:1", "ScrollSongList:1" }));
            Assert.That(host.Volume.Visible, Is.False);
        }

        [Test]
        public void SeveralNotchesInOneTurnEachCountAndSpeedUp()
        {
            ShowVolumeControl();

            stack.Wheel(3f, new Vector2(900f, 500f), ModifierKeys.Alt, 500.0);

            Assert.That(audio.MasterVolume.Value, Is.EqualTo(50.0 + 1 + 2 + 3));
        }

        [Test]
        public void AltUpAndAltDownChangeTheSelectedVolumeAndTheFirstPressOnlyShowsTheControl()
        {
            audio.MasterVolume.Value = 50;

            Assert.That(AltKey(Key.Up, 1000.0), Is.True);
            Assert.That(audio.MasterVolume.Value, Is.EqualTo(50.0));
            AltKey(Key.Up, 1400.0);
            Assert.That(audio.MasterVolume.Value, Is.EqualTo(51.0));
            AltKey(Key.Down, 1800.0);
            Assert.That(audio.MasterVolume.Value, Is.EqualTo(50.0));
            Assert.That(host.Calls, Is.Empty, "the song list did not move");
        }

        [Test]
        public void AHeldAltUpRepeatsAndSpeedsUp()
        {
            ShowVolumeControl();

            stack.KeyDown(new TimestampedKeyEvent(Key.Up, true, ModifierKeys.Alt, 500.0));
            stack.KeyDown(new TimestampedKeyEvent(Key.Up, true, ModifierKeys.Alt, 530.0, repeat: true));
            stack.KeyDown(new TimestampedKeyEvent(Key.Up, true, ModifierKeys.Alt, 560.0, repeat: true));

            Assert.That(audio.MasterVolume.Value, Is.EqualTo(50.0 + 1 + 2 + 3));
        }

        [Test]
        public void AltUpAndAltDownNeverReachThePlayfield()
        {
            SetScreen(ScreenState.Gameplay);

            AltKey(Key.Up, 1000.0);
            AltKey(Key.Down, 1100.0);
            AltKey(Key.Up, 1200.0);

            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void KeysWithoutAltStillReachThePlayfieldWhileTheVolumeControlIsShown()
        {
            SetScreen(ScreenState.Gameplay);
            ShowVolumeControl();

            Press(Key.A);
            Press(Key.Up);

            Assert.That(host.Calls, Is.EqualTo(new[] { "PlayfieldDown:A", "PlayfieldDown:Up" }));
        }

        [Test]
        public void PlainUpAndDownStillMoveTheSongListWhileTheVolumeControlIsShown()
        {
            ShowVolumeControl();

            Press(Key.Up);
            Press(Key.Down);

            Assert.That(host.Calls, Is.EqualTo(new[] { "MoveSelection:-1:False", "MoveSelection:1:False" }));
            Assert.That(audio.MasterVolume.Value, Is.EqualTo(50.0));
        }

        [Test]
        public void AltLeftAndAltRightChooseTheMeterOnlyWhileTheControlIsShown()
        {
            host.FocusOnDifficulty = true;
            AltKey(Key.Left, 100.0);
            AltKey(Key.Right, 200.0);
            Assert.That(host.Calls, Is.EqualTo(new[] { "MoveSongSelectDifficulty:-1", "MoveSongSelectDifficulty:1" }), "hidden: the keys go on to the screen");
            Assert.That(host.Volume.Visible, Is.False);

            host.Calls.Clear();
            ShowVolumeControl();
            Assert.That(AltKey(Key.Right, 300.0), Is.True);
            Assert.That(host.Volume.Selected, Is.EqualTo(VolumeMeter.Music));
            Assert.That(AltKey(Key.Left, 400.0), Is.True);
            Assert.That(host.Volume.Selected, Is.EqualTo(VolumeMeter.Master));
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void EscapeIsNotTakenByTheVolumeControl()
        {
            ShowVolumeControl();
            host.Search = "abc";

            Assert.That(Press(Key.Escape), Is.True);

            Assert.That(host.Calls, Is.EqualTo(new[] { "ClearSearch" }));
            Assert.That(host.Volume.Visible, Is.True);
        }

        [Test]
        public void EscapeStillReachesThePlayWhileTheVolumeControlIsShown()
        {
            SetScreen(ScreenState.Gameplay);
            ShowVolumeControl();

            Press(Key.Escape);

            // Esc starts the play's pause hold; the volume control never takes it.
            Assert.That(host.Calls, Is.EqualTo(new[] { "HoldDown:Pause:False" }));
        }

        [Test]
        public void AltEnterStillChangesTheWindowModeWhileTheVolumeControlIsShown()
        {
            ShowVolumeControl();

            Assert.That(Press(Key.Enter, ModifierKeys.Alt), Is.True);

            Assert.That(host.Calls, Is.EqualTo(new[] { "WindowMode" }));
        }

        [Test]
        public void TheWheelOverTheShownCardChangesTheMeterUnderThePointerWithoutAlt()
        {
            ShowVolumeControl();
            stack.PointerMove(host.VolumeMusicPoint, 100.0);
            audio.MusicVolume.Value = 40;

            Assert.That(stack.Wheel(1f, host.VolumeMusicPoint, ModifierKeys.None, 500.0), Is.True);

            Assert.That(audio.MusicVolume.Value, Is.EqualTo(41.0));
            Assert.That(audio.MasterVolume.Value, Is.EqualTo(50.0));
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void ATurnOverACardThatAppearedUnderAStillPointerCountsAsPointingAtIt()
        {
            ShowVolumeControl();
            audio.MusicVolume.Value = 40;

            stack.Wheel(1f, host.VolumeMusicPoint, ModifierKeys.None, 500.0);

            Assert.That(host.Volume.Selected, Is.EqualTo(VolumeMeter.Music));
            Assert.That(host.Volume.PointerOverCard, Is.True);
            Assert.That(audio.MusicVolume.Value, Is.EqualTo(41.0));
            Assert.That(audio.MasterVolume.Value, Is.EqualTo(50.0));
            host.Volume.Update(5000);
            Assert.That(host.Volume.Visible, Is.True, "the pointer over the card keeps it shown");
        }

        [Test]
        public void AltAloneIsNotATypingKeyDuringAPlay()
        {
            SetScreen(ScreenState.Gameplay);

            Assert.That(Press(Key.AltLeft, ModifierKeys.Alt), Is.True);
            Assert.That(Press(Key.AltRight, ModifierKeys.Alt), Is.True);

            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void TheWheelOverTheCardDoesNothingWhileTheControlIsHidden()
        {
            stack.Wheel(1f, host.VolumeCardPoint, ModifierKeys.None, 500.0);

            Assert.That(host.Calls, Is.EqualTo(new[] { "ScrollSongList:1" }));
            Assert.That(host.Volume.Visible, Is.False);
        }

        [Test]
        public void PointingAtAMeterSelectsItAndMovesOutsideTheCardReachTheScreen()
        {
            ShowVolumeControl();

            Assert.That(stack.PointerMove(host.VolumeMusicPoint, 100.0), Is.True);
            Assert.That(host.Volume.Selected, Is.EqualTo(VolumeMeter.Music));
            Assert.That(host.Volume.PointerOverCard, Is.True);
            Assert.That(host.Calls, Is.Empty, "the card keeps the move from the screen under it");

            stack.PointerMove(new Vector2(900f, 500f), 200.0);
            Assert.That(host.Volume.PointerOverCard, Is.False);
            Assert.That(host.Calls, Is.EqualTo(new[] { "MoveSongSelectPointer:200" }));
        }

        [Test]
        public void PointerMovesDoNothingToAHiddenControl()
        {
            stack.PointerMove(host.VolumeMusicPoint, 100.0);

            Assert.That(host.Volume.Visible, Is.False);
            Assert.That(host.Volume.Selected, Is.EqualTo(VolumeMeter.Master));
            Assert.That(host.Calls, Is.EqualTo(new[] { "MoveSongSelectPointer:100" }));
        }

        [Test]
        public void ClickingTheMuteButtonTogglesTheMuteAndNothingBeneathIsPressed()
        {
            ShowVolumeControl();

            Assert.That(stack.PointerDown(host.VolumeMutePoint, 300.0), Is.True);
            Assert.That(audio.Muted.Value, Is.True);
            stack.PointerUp(host.VolumeMutePoint, 320.0);
            stack.PointerDown(host.VolumeMutePoint, 600.0);
            Assert.That(audio.Muted.Value, Is.False);
            Assert.That(host.Calls.Where(call => call.StartsWith("PressSongSelect")), Is.Empty);
        }

        [Test]
        public void APressOnTheCardOutsideTheMuteButtonLeavesTheMuteAloneAndIsKeptFromTheScreen()
        {
            ShowVolumeControl();

            Assert.That(stack.PointerDown(host.VolumeCardPoint, 300.0), Is.True);

            Assert.That(audio.Muted.Value, Is.False);
            Assert.That(host.Calls.Where(call => call.StartsWith("PressSongSelect")), Is.Empty);
        }

        [Test]
        public void APressOutsideTheCardReachesTheScreenAndTheHiddenCardTakesNoPress()
        {
            stack.PointerDown(host.VolumeMutePoint, 100.0);
            Assert.That(audio.Muted.Value, Is.False, "hidden: the press goes to the screen");
            Assert.That(host.Calls, Is.EqualTo(new[] { "PressSongSelect:100" }));

            host.Calls.Clear();
            ShowVolumeControl();
            stack.PointerDown(new Vector2(900f, 500f), 200.0);
            Assert.That(host.Calls, Is.EqualTo(new[] { "PressSongSelect:200" }));
        }

        [Test]
        public void TheVolumeControlStaysAboveAnOpenSettingsPage()
        {
            OpenSettings();
            ShowVolumeControl();

            stack.PointerDown(host.VolumeMutePoint, 300.0);
            AltKey(Key.Up, 400.0);

            Assert.That(audio.Muted.Value, Is.True);
            Assert.That(audio.MasterVolume.Value, Is.EqualTo(51.0));
            Assert.That(host.SettingsOpen, Is.True);
        }

        // ---------------------------------------------------------------- the gallery

        [Test]
        public void TheGalleryTakesEveryKeyExceptTheRootShortcuts()
        {
            host.GalleryOpen = true;
            host.Search = "ab";

            Press(Key.A);
            Press(Key.Up);
            Press(Key.F5);
            Press(Key.F11);
            Press(Key.Enter, ModifierKeys.Alt);
            Press(Key.F12);

            Assert.That(host.Calls, Is.EqualTo(new[]
            {
                "GalleryKey:A", "GalleryKey:Up", "GalleryKey:F5", "WindowMode", "WindowMode", "Screenshot"
            }));
        }

        [Test]
        public void EscClosesTheGalleryAndTheKeyToggleClosesItToo()
        {
            host.GalleryOpen = true;
            Press(Key.Escape);
            Assert.That(host.GalleryOpen, Is.False);

            host.GalleryOpen = true;
            Press(Key.G, ModifierKeys.Control | ModifierKeys.Shift);
            Assert.That(host.GalleryOpen, Is.False);
        }

        [Test]
        public void TheGalleryKeepsTypedCharactersOutOfTheSearch()
        {
            host.GalleryOpen = true;

            Type("abc");

            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void TheSettingsSearchStillReceivesTypedCharactersUnderTheGallery()
        {
            OpenSettings();
            host.GalleryOpen = true;

            Type("vol");

            Assert.That(settings.Query, Is.EqualTo("vol"));
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void ThePointerStillReachesTheScreenUnderTheGallery()
        {
            host.GalleryOpen = true;

            stack.PointerDown(new Vector2(10f, 10f));

            Assert.That(host.Calls, Is.EqualTo(new[] { "PressSongSelect:0" }));
        }

        [Test]
        public void ControlShiftGDoesNothingWithoutAGallery()
        {
            host.HasGallery = false;

            Assert.That(Press(Key.G, ModifierKeys.Control | ModifierKeys.Shift), Is.False);
        }

        // ---------------------------------------------------------------- song select

        [Test]
        public void SongSelectKeysDoTheirJobs()
        {
            Press(Key.Up);
            Press(Key.Down, repeat: true);
            Press(Key.Enter);
            Press(Key.KeypadEnter);
            Press(Key.F1);
            Press(Key.F3);
            Press(Key.F5);

            Assert.That(host.Calls, Is.EqualTo(new[]
            {
                "MoveSelection:-1:False", "MoveSelection:1:True", "ActivateSongSelectButton", "ConfirmSelection", "ActivateSongSelectButton", "ConfirmSelection",
                "OpenMods", "CycleSort", "RefreshLibrary"
            }));
        }

        [Test]
        public void AHeldEnterAndAHeldF1DoNothingInSongSelect()
        {
            Press(Key.Enter, repeat: true);
            Press(Key.F1, repeat: true);

            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void TypedCharactersGoToTheSearchAndControlCharactersDoNot()
        {
            Type("ab\r\t");

            Assert.That(host.Calls, Is.EqualTo(new[] { "TypeSearch:a", "TypeSearch:b" }));
        }

        [Test]
        public void BackspaceErasesAndControlBackspaceClearsOnlyWhenThereIsASearch()
        {
            Press(Key.BackSpace);
            Assert.That(host.Calls, Is.Empty);

            host.Search = "abc";
            Press(Key.BackSpace);
            Press(Key.BackSpace, ModifierKeys.Control);

            Assert.That(host.Calls, Is.EqualTo(new[] { "EraseSearch:False", "EraseSearch:True" }));
        }

        [Test]
        public void EscInSongSelectOnlyClearsTheSearch()
        {
            Press(Key.Escape);
            Assert.That(host.Calls, Is.Empty);

            host.Search = "abc";
            Assert.That(Press(Key.Escape), Is.True);

            Assert.That(host.Calls, Is.EqualTo(new[] { "ClearSearch" }));
        }

        [Test]
        public void ClicksAndTheWheelGoToTheSongList()
        {
            stack.PointerDown(new Vector2(100f, 100f));
            stack.Wheel(1f, new Vector2(100f, 100f));

            Assert.That(host.Calls, Is.EqualTo(new[] { "PressSongSelect:0", "ScrollSongList:1" }));
        }

        [Test]
        public void ControlOOpensTheSettingsFromEveryScreen()
        {
            foreach (var screen in Enum.GetValues<ScreenState>())
            {
                host.Calls.Clear();
                host.SettingsOpen = false;
                host.SettingsSidebarOpen = false;
                SetScreen(screen);

                Press(Key.O, ModifierKeys.Control);

                // Song select and a play have the sidebar, which leaves them in view; the results open the full page.
                string opened = screen == ScreenState.Results ? "OpenSettings" : "OpenSettingsSidebar";
                Assert.That(host.Calls, Is.EqualTo(new[] { opened }), screen.ToString());
            }
        }

        [Test]
        public void SongSelectKeysAreIgnoredOnTheOtherScreens()
        {
            SetScreen(ScreenState.Results);
            Press(Key.F3);
            Press(Key.F5);
            Press(Key.F1);
            Press(Key.Up);
            Type("abc");
            stack.Wheel(1f, new Vector2(10f, 10f));

            Assert.That(host.Calls, Is.Empty);
        }

        // ---------------------------------------------------------------- results

        [Test]
        public void ResultsKeysReturnOrRetry()
        {
            SetScreen(ScreenState.Results);

            Press(Key.Enter);
            Press(Key.KeypadEnter);
            Press(Key.R);
            Press(Key.Tilde);
            Press(Key.Escape);

            Assert.That(host.Calls, Is.EqualTo(new[] { "ActivateResultsFocus", "ActivateResultsFocus", "RetryPlay", "RetryPlay", "ReturnToSongSelect" }));
        }

        [Test]
        public void TabMovesTheResultsFocusAndSpaceActivatesIt()
        {
            SetScreen(ScreenState.Results);

            Press(Key.Tab);
            Press(Key.Tab, ModifierKeys.Shift);
            Press(Key.Space);

            Assert.That(host.Calls, Is.EqualTo(new[] { "MoveResultsFocus:1", "MoveResultsFocus:-1", "ActivateResultsFocus" }));
        }

        [Test]
        public void ControlTabIsLeftAloneOnTheResults()
        {
            SetScreen(ScreenState.Results);

            Assert.That(Press(Key.Tab, ModifierKeys.Control), Is.False);

            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void ThePointerMovingOverTheResultsIsHandedToThem()
        {
            SetScreen(ScreenState.Results);

            stack.PointerMove(new Vector2(10f, 10f));

            Assert.That(host.Calls, Is.EqualTo(new[] { "MoveResultsPointer" }));
        }

        [Test]
        public void LeftAndRightMoveTheDifficultyFocusOnlyWhileItHasTheFocus()
        {
            Assert.That(Press(Key.Right), Is.False);

            host.FocusOnDifficulty = true;
            Assert.That(Press(Key.Left), Is.True);

            Assert.That(host.Calls, Is.EqualTo(new[] { "MoveSongSelectDifficulty:1", "MoveSongSelectDifficulty:-1" }));
        }

        [Test]
        public void ARepeatOfAKeyHeldFromGameplayIsNotAFreshPressOnTheResults()
        {
            SetScreen(ScreenState.Results);

            Press(Key.Enter, repeat: true);
            Press(Key.R, repeat: true);
            Press(Key.Escape, repeat: true);

            Assert.That(host.Calls, Is.Empty, "an Esc held into the results does not leave them");

            Press(Key.Escape);
            Assert.That(host.Calls, Is.EqualTo(new[] { "ReturnToSongSelect" }), "a fresh Esc does");
        }

        [Test]
        public void AClickOnTheResultsIsHandedToThem()
        {
            SetScreen(ScreenState.Results);

            stack.PointerDown(new Vector2(10f, 10f));

            Assert.That(host.Calls, Is.EqualTo(new[] { "ClickResults" }));
        }

        // ---------------------------------------------------------------- gameplay

        [Test]
        public void GameplayKeysGoToThePlayfieldIncludingKeysSongSelectUses()
        {
            SetScreen(ScreenState.Gameplay);

            Press(Key.A);
            Press(Key.F1);
            Press(Key.BackSpace);
            Release(Key.A);

            Assert.That(host.Calls, Is.EqualTo(new[] { "PlayfieldDown:A", "PlayfieldDown:F1", "PlayfieldDown:BackSpace", "PlayfieldUp:A" }));
        }

        [Test]
        public void SpaceSkipsTheIntroWhenOnOfferAndOtherwiseReachesThePlayfield()
        {
            SetScreen(ScreenState.Gameplay);
            host.SkipOnOffer = true;
            Press(Key.Space);
            host.SkipOnOffer = false;
            Press(Key.Space);

            Assert.That(host.Calls, Is.EqualTo(new[] { "TrySkipIntro", "TrySkipIntro", "PlayfieldDown:Space" }));
        }

        [Test]
        public void AnEscTapDuringAPlayDoesNotLeaveItAndNeverReachesThePlayfield()
        {
            SetScreen(ScreenState.Gameplay);

            Press(Key.Escape);
            Release(Key.Escape);

            Assert.That(host.Calls, Is.EqualTo(new[] { "HoldDown:Pause:False", "HoldUp:Pause" }));
            Assert.That(host.IsPaused, Is.False);
        }

        [Test]
        public void EscHeldForTheHoldTimePausesAndAnAutoRepeatDoesNotExtendTheHold()
        {
            SetScreen(ScreenState.Gameplay);

            Press(Key.Escape);
            host.Tick(2900);
            Press(Key.Escape, repeat: true);
            host.Tick(2999);
            Assert.That(host.IsPaused, Is.False, "the repeat did not restart the hold, and 3 s have not passed");

            host.Tick(3000);

            Assert.That(host.IsPaused, Is.True);
            Assert.That(host.Calls, Is.EqualTo(new[] { "HoldDown:Pause:False", "HoldDown:Pause:True", "Pause" }));
        }

        [Test]
        public void TheTildeKeyStartsTheRetryHoldAndIsNeverPlayedOrTyped()
        {
            SetScreen(ScreenState.Gameplay);

            Press(Key.Tilde);
            Type("`~a");
            Release(Key.Tilde);

            Assert.That(host.Calls, Is.EqualTo(new[] { "HoldDown:Retry:False", "PlayfieldText:a", "HoldUp:Retry" }),
                "the retry key's characters (` and ~) never reach a typing section; other characters still do");
        }

        [Test]
        public void AHoldTimeOfZeroActsOnThePress()
        {
            SetScreen(ScreenState.Gameplay);
            host.HoldMs = 0;

            Press(Key.Tilde);

            Assert.That(host.Calls, Is.EqualTo(new[] { "HoldDown:Retry:False", "QuickRetry" }));
        }

        [Test]
        public void AKeyRepeatNeverPlaysANote()
        {
            SetScreen(ScreenState.Gameplay);

            Press(Key.A);
            Press(Key.A, repeat: true);

            Assert.That(host.Calls, Is.EqualTo(new[] { "PlayfieldDown:A" }));
        }

        [Test]
        public void ControlOStillOpensTheSettingsOverAPlay()
        {
            SetScreen(ScreenState.Gameplay);

            Press(Key.O, ModifierKeys.Control);

            Assert.That(host.Calls, Is.EqualTo(new[] { "OpenSettingsSidebar" }));
        }

        // ---------------------------------------------------------------- the pause menu

        private void PauseThePlay()
        {
            SetScreen(ScreenState.Gameplay);
            host.IsPaused = true;
            host.PauseMenu.Reset();
        }

        [Test]
        public void ThePauseMenuTakesEveryKeyCharacterAndClickSoThePlayGetsNone()
        {
            PauseThePlay();

            Press(Key.A);
            Press(Key.BackSpace);
            Press(Key.F5);
            Type("abc");
            stack.PointerDown(host.SkipButton);
            stack.Wheel(1f, new Vector2(10f, 10f));

            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void UpAndDownMoveThePauseMenuFocusAndWrap()
        {
            PauseThePlay();
            Assert.That(host.PauseMenu.FocusedAction, Is.EqualTo(PauseAction.Resume), "Resume is focused first");

            Press(Key.Up);
            Assert.That(host.PauseMenu.FocusedAction, Is.EqualTo(PauseAction.BackToSongSelect), "Up from the first wraps to the last");
            Press(Key.Down);
            Assert.That(host.PauseMenu.FocusedAction, Is.EqualTo(PauseAction.Resume), "Down from the last wraps to the first");
            Press(Key.Down);
            Assert.That(host.PauseMenu.FocusedAction, Is.EqualTo(PauseAction.Retry));
            Press(Key.Tab, ModifierKeys.Shift);
            Assert.That(host.PauseMenu.FocusedAction, Is.EqualTo(PauseAction.Resume));
        }

        [Test]
        public void EnterPressesTheFocusedPauseMenuButton()
        {
            PauseThePlay();
            Press(Key.Enter);
            Assert.That(host.Calls, Is.EqualTo(new[] { "ResumePlay" }));

            host.Calls.Clear();
            PauseThePlay();
            Press(Key.Down);
            Press(Key.Enter);
            Assert.That(host.Calls, Is.EqualTo(new[] { "RetryPlay" }));

            host.Calls.Clear();
            PauseThePlay();
            Press(Key.Up);
            Press(Key.Enter);
            Assert.That(host.Calls, Is.EqualTo(new[] { "ReturnToSongSelect" }));
        }

        [Test]
        public void EscResumesFromThePauseMenuButItsAutoRepeatsDoNot()
        {
            PauseThePlay();

            Press(Key.Escape, repeat: true);
            Press(Key.Enter, repeat: true);
            Assert.That(host.Calls, Is.Empty, "the Esc that opened the menu is still down and repeats into it");

            Press(Key.Escape);

            Assert.That(host.Calls, Is.EqualTo(new[] { "ResumePlay" }));
        }

        [Test]
        public void ControlOOpensTheSettingsOverThePauseMenuAndRootShortcutsStillWork()
        {
            PauseThePlay();

            Press(Key.O, ModifierKeys.Control);
            Press(Key.F12);

            Assert.That(host.Calls, Is.EqualTo(new[] { "OpenSettingsSidebar", "Screenshot" }));
        }

        [Test]
        public void AClickOnAPauseMenuButtonPressesItAndAClickElsewhereDoesNothing()
        {
            PauseThePlay();
            var retry = Vector2.Zero;
            for (float y = 300f; y < 800f; y += 4f)
            {
                if (PauseMenu.ActionAt(new Vector2(960f, y)) == PauseAction.Retry)
                {
                    retry = new Vector2(960f, y);
                    break;
                }
            }
            Assert.That(retry, Is.Not.EqualTo(Vector2.Zero), "the Retry button is on the card");

            stack.PointerDown(new Vector2(20f, 20f));
            Assert.That(host.Calls, Is.Empty, "the menu must be answered: a press outside the card closes nothing");

            stack.PointerDown(retry);
            Assert.That(host.Calls, Is.EqualTo(new[] { "RetryPlay" }));
        }

        [Test]
        public void AKeyLiftedWhilePausedStillReachesThePlayfield()
        {
            SetScreen(ScreenState.Gameplay);
            Press(Key.A);
            host.IsPaused = true;
            host.Calls.Clear();

            Release(Key.A);

            Assert.That(host.Calls, Is.EqualTo(new[] { "PlayfieldUp:A" }));
        }

        [Test]
        public void AutoplayTakesNoKeysButStillOffersTheSkip()
        {
            SetScreen(ScreenState.Gameplay);
            host.IsAutoplay = true;
            host.SkipOnOffer = true;

            Press(Key.A);
            Release(Key.A);
            Press(Key.Space);

            Assert.That(host.Calls, Is.EqualTo(new[] { "TrySkipIntro" }));
        }

        [Test]
        public void TypedCharactersGoToThePlayfieldAndNoFurther()
        {
            SetScreen(ScreenState.Gameplay);

            Type("hi!");

            Assert.That(host.Calls, Is.EqualTo(new[] { "PlayfieldText:h", "PlayfieldText:i", "PlayfieldText:!" }));
            Assert.That(host.Search, Is.EqualTo(""));
        }

        [Test]
        public void AutoplayTypesItsOwnSectionsSoTypedCharactersGoNowhere()
        {
            SetScreen(ScreenState.Gameplay);
            host.IsAutoplay = true;

            Type("hi");

            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void BackspaceReachesThePlayfieldAndEscOnlyStartsAHold()
        {
            SetScreen(ScreenState.Gameplay);

            Press(Key.BackSpace);
            Press(Key.Escape);

            Assert.That(host.Calls, Is.EqualTo(new[] { "PlayfieldDown:BackSpace", "HoldDown:Pause:False" }));
        }

        [Test]
        public void ASettingsOverlayKeepsKeysAwayFromThePlayfieldButNotTheirReleases()
        {
            SetScreen(ScreenState.Gameplay);
            Press(Key.A);
            Press(Key.O, ModifierKeys.Control);
            host.Calls.Clear();

            Press(Key.B);
            Release(Key.A);

            Assert.That(host.Calls, Is.EqualTo(new[] { "PlayfieldUp:A" }));
        }

        // ---------------------------------------------------------------- the free typing key

        [Test]
        public void TheFreeTypingKeyTogglesTheBoxAndIsNotPlayedAsAKey()
        {
            SetScreen(ScreenState.Gameplay);
            host.FreeTypingKey = Key.F2;

            Press(Key.F2);
            Release(Key.F2);

            Assert.That(host.Calls, Is.EqualTo(new[] { "ToggleFreeTyping:F2", "PlayfieldUp:F2" }));
        }

        [Test]
        public void TheFreeTypingKeyDoesNothingWhileNoneIsSet()
        {
            SetScreen(ScreenState.Gameplay);

            Press(Key.F2);

            Assert.That(host.Calls, Is.EqualTo(new[] { "PlayfieldDown:F2" }));
        }

        [Test]
        public void AnAutoRepeatOfTheFreeTypingKeyNeverTogglesTheBox()
        {
            SetScreen(ScreenState.Gameplay);
            host.FreeTypingKey = Key.F2;

            Press(Key.F2);
            Press(Key.F2, repeat: true);
            Press(Key.F2, repeat: true);

            Assert.That(host.Calls, Is.EqualTo(new[] { "ToggleFreeTyping:F2" }));
        }

        [Test]
        public void AFreeTypingKeyThatCannotOpenTheBoxIsAnOrdinaryKey()
        {
            SetScreen(ScreenState.Gameplay);
            host.FreeTypingKey = Key.F2;
            host.FreeTypingMayOpen = false;

            Press(Key.F2);

            Assert.That(host.Calls, Is.EqualTo(new[] { "ToggleFreeTyping:F2", "PlayfieldDown:F2" }));
        }

        [Test]
        public void UnderAutoplayTheFreeTypingKeyOpensNothing()
        {
            SetScreen(ScreenState.Gameplay);
            host.FreeTypingKey = Key.F2;
            host.IsAutoplay = true;

            Press(Key.F2);

            Assert.That(host.Calls, Is.EqualTo(new[] { "ToggleFreeTyping:F2" }));
            Assert.That(host.Calls, Has.None.StartsWith("Playfield"));
        }

        [Test]
        public void ThePauseMenuKeepsTheFreeTypingKeyFromTheBox()
        {
            PauseThePlay();
            host.FreeTypingKey = Key.F2;

            Press(Key.F2);

            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void TheResultsScreenKeepsTheFreeTypingKeyFromTheBox()
        {
            SetScreen(ScreenState.Results);
            host.FreeTypingKey = Key.F2;

            Press(Key.F2);

            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void SpaceIsACharacterForTheOpenBoxAndDoesNotSkipTheIntro()
        {
            SetScreen(ScreenState.Gameplay);
            host.IsFreeTypingOpen = true;
            host.SkipOnOffer = true;

            Press(Key.Space);

            Assert.That(host.Calls, Is.EqualTo(new[] { "PlayfieldDown:Space" }), "the skip is not even asked for");
        }

        [Test]
        public void TheFreeTypingKeyCanBeSpaceAndTheIntroSkipComesFirst()
        {
            SetScreen(ScreenState.Gameplay);
            host.FreeTypingKey = Key.Space;
            host.SkipOnOffer = true;

            Press(Key.Space);
            host.SkipOnOffer = false;
            Press(Key.Space);

            Assert.That(host.Calls, Is.EqualTo(new[] { "TrySkipIntro", "TrySkipIntro", "ToggleFreeTyping:Space" }));
        }

        [Test]
        public void ClickingTheSkipButtonSkipsAndOtherClicksDoNothing()
        {
            SetScreen(ScreenState.Gameplay);

            stack.PointerDown(new Vector2(1f, 1f));
            stack.PointerDown(host.SkipButton);

            Assert.That(host.Calls, Is.EqualTo(new[] { "TrySkipIntro" }));
        }

        // ---------------------------------------------------------------- mod select

        [Test]
        public void ModSelectTakesEveryKeyAndSongSelectGetsNone()
        {
            OpenModSelect();

            Press(Key.Up);
            Press(Key.F5);
            Press(Key.O, ModifierKeys.Control);
            Type("abc");
            stack.Wheel(1f, new Vector2(10f, 10f));

            Assert.That(host.Calls, Is.Empty);
            Assert.That(modSelect.IsOpen, Is.True);
        }

        [Test]
        public void F1AndEscCloseTheModSelect()
        {
            OpenModSelect();
            Press(Key.F1);
            Assert.That(modSelect.IsOpen, Is.False);

            OpenModSelect();
            Press(Key.Escape);
            Assert.That(modSelect.IsOpen, Is.False);
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void APressOutsideTheModSelectPanelClosesItAndReachesNothingElse()
        {
            OpenModSelect();

            Assert.That(stack.PointerDown(new Vector2(5f, 5f)), Is.True);

            Assert.That(modSelect.IsOpen, Is.False);
            Assert.That(host.Calls, Is.Empty);
        }

        // Opens the mod select in official mode with the OD override on and its number field typed in with a "9" over its value (Right on the row).
        private void OpenModSelectTypingInTheOdField()
        {
            modManager.OfficialMode = true;
            modManager.ToggleMod(OdOverrideMod.Id);
            OpenModSelect();
            while (modSelect.FocusedModId != null && modSelect.FocusedModId != OdOverrideMod.Id) Press(Key.Down);
            Press(Key.Right);
            Type("9");
        }

        private void SetModSelectDrawn(RectangleF panel, RectangleF odField, RectangleF list = default)
        {
            var field = typeof(ModSelectScreen).GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var frame = Activator.CreateInstance(field.FieldType, Array.Empty<RectangleF>(), default(RectangleF), default(RectangleF), panel)!;
            field.FieldType.GetProperty("OdField")!.SetValue(frame, odField);
            // Six options of the Rhythm Judge list, first option at the top.
            if (list.Width > 0f)
                field.FieldType.GetProperty("DropdownList")!.SetValue(frame, Activator.CreateInstance(KitType("DropdownGeometry"), list, 0, 6));
            field.SetValue(modSelect, frame);
        }

        // Rhythm Rating mode (the default): move focus to the Rhythm Judge row.
        private void OpenModSelectOnTheRhythmJudgeRow()
        {
            OpenModSelect();
            while (modSelect.FocusedModId != null && modSelect.FocusedModId != ModSelectScreen.RhythmJudgeId) Press(Key.Down);
            Assert.That(modSelect.FocusedModId, Is.EqualTo(ModSelectScreen.RhythmJudgeId));
        }

        [Test]
        public void EnterOnTheRhythmJudgeRowOpensItsListAndEscClosesTheListBeforeTheScreen()
        {
            OpenModSelectOnTheRhythmJudgeRow();

            Assert.That(Press(Key.Enter), Is.True);
            Assert.That(modSelect.HasOpenDropdown, Is.True);

            Assert.That(Press(Key.Escape), Is.True);
            Assert.That(modSelect.HasOpenDropdown, Is.False, "the first Esc closes the list");
            Assert.That(modSelect.IsOpen, Is.True);
            Assert.That(modRhythmJudgeLevel.Value, Is.EqualTo(7));

            Assert.That(Press(Key.Escape), Is.True);
            Assert.That(modSelect.IsOpen, Is.False, "the second Esc closes the screen");
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void TheOpenRhythmJudgeListOwnsTheKeyboardUntilItIsClosed()
        {
            OpenModSelectOnTheRhythmJudgeRow();
            Press(Key.Enter);

            Press(Key.Down);
            Press(Key.Down);
            Press(Key.F5);
            Type("abc");
            Assert.That(modSelect.DropdownHighlight, Is.EqualTo(8), "two down from R7");
            Assert.That(modSelect.FocusedModId, Is.EqualTo(ModSelectScreen.RhythmJudgeId), "the screen under the list did not move");
            Assert.That(host.Calls, Is.Empty);

            Press(Key.Enter);

            Assert.That(modRhythmJudgeLevel.Value, Is.EqualTo(9));
            Assert.That(modSelect.HasOpenDropdown, Is.False);
            Assert.That(modSelect.IsOpen, Is.True);
        }

        [Test]
        public void APressOutsideTheRhythmJudgeListClosesItWithoutPickingAndGoesNoFurther()
        {
            OpenModSelectOnTheRhythmJudgeRow();
            SetModSelectDrawn(new RectangleF(100f, 100f, 800f, 600f), default, new RectangleF(500f, 300f, 300f, 250f));
            Press(Key.Enter);
            Press(Key.Down);

            Assert.That(stack.PointerDown(new Vector2(200f, 150f)), Is.True, "inside the panel, outside the list");

            Assert.That(modSelect.HasOpenDropdown, Is.False);
            Assert.That(modSelect.IsOpen, Is.True, "the press went no further than the list");
            Assert.That(modRhythmJudgeLevel.Value, Is.EqualTo(7));
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void APressOnAnOptionOfTheRhythmJudgeListPicksItAndClosesTheList()
        {
            OpenModSelectOnTheRhythmJudgeRow();
            // The options start 8 px inside the list and are 38 px high: the fourth is at y = 300 + 8 + 3 * 38 .. + 38.
            SetModSelectDrawn(new RectangleF(100f, 100f, 800f, 600f), default, new RectangleF(500f, 300f, 300f, 250f));
            Press(Key.Enter);

            Assert.That(stack.PointerDown(new Vector2(600f, 300f + 8f + 3 * 38f + 10f)), Is.True);

            Assert.That(modRhythmJudgeLevel.Value, Is.EqualTo(4));
            Assert.That(modSelect.HasOpenDropdown, Is.False);
            Assert.That(modSelect.IsOpen, Is.True);
        }

        [Test]
        public void ThePointerOverAnOptionMovesTheJudgeListsHighlight()
        {
            OpenModSelectOnTheRhythmJudgeRow();
            SetModSelectDrawn(new RectangleF(100f, 100f, 800f, 600f), default, new RectangleF(500f, 300f, 300f, 250f));
            Press(Key.Enter);

            stack.PointerMove(new Vector2(600f, 300f + 8f + 4 * 38f + 10f));

            Assert.That(modSelect.DropdownHighlight, Is.EqualTo(4));
        }

        [Test]
        public void F1WithTheJudgeListOpenClosesTheScreenAndTheList()
        {
            OpenModSelectOnTheRhythmJudgeRow();
            Press(Key.Enter);

            Press(Key.F1);

            Assert.That(modSelect.IsOpen, Is.False);
            Assert.That(modSelect.HasOpenDropdown, Is.False);
        }

        [Test]
        public void TextTypedInTheModSelectGoesToItsNumberFieldAndNotToSongSelect()
        {
            OpenModSelectTypingInTheOdField();

            Assert.That(modSelect.IsEditingNumber, Is.True);
            Assert.That(modSelect.NumberDraft, Is.EqualTo("9"));
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void EscInTheModSelectRevertsAFieldBeingTypedInAndOnlyThenCloses()
        {
            OpenModSelectTypingInTheOdField();

            Assert.That(Press(Key.Escape), Is.True);
            Assert.That(modSelect.IsOpen, Is.True, "the first Esc reverts the field");
            Assert.That(modSelect.IsEditingNumber, Is.False);
            Assert.That(modManager.OdValue, Is.EqualTo(OdOverrideMod.DefaultValue), "the typed 9 was dropped");

            Assert.That(Press(Key.Escape), Is.True);
            Assert.That(modSelect.IsOpen, Is.False, "the second Esc closes the screen");
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void F1AndAPressOutsideThePanelKeepWhatWasTypedInTheModSelectField()
        {
            OpenModSelectTypingInTheOdField();
            Press(Key.F1);
            Assert.That(modSelect.IsOpen, Is.False);
            Assert.That(modManager.OdOverride, Is.EqualTo(9.0));

            modManager.SetOd(4.0);
            OpenModSelect();
            SetModSelectDrawn(new RectangleF(100f, 100f, 800f, 600f), new RectangleF(600f, 300f, 130f, 38f));
            while (modSelect.FocusedModId != null && modSelect.FocusedModId != OdOverrideMod.Id) Press(Key.Down);
            Press(Key.Right);
            Type("6");
            stack.PointerDown(new Vector2(5f, 5f));

            Assert.That(modSelect.IsOpen, Is.False);
            Assert.That(modManager.OdOverride, Is.EqualTo(6.0));
        }

        [Test]
        public void APressOnTheOdFieldStartsItAndAPressElsewhereOnThePanelKeepsItsText()
        {
            modManager.OfficialMode = true;
            modManager.ToggleMod(OdOverrideMod.Id);
            OpenModSelect();
            SetModSelectDrawn(new RectangleF(100f, 100f, 800f, 600f), new RectangleF(600f, 300f, 130f, 38f));

            Assert.That(stack.PointerDown(new Vector2(650f, 320f)), Is.True);
            Assert.That(modSelect.IsEditingNumber, Is.True);
            Assert.That(modSelect.FocusedModId, Is.EqualTo(OdOverrideMod.Id));
            Assert.That(modManager.IsModActive(OdOverrideMod.Id), Is.True, "a press on the field does not toggle the mod");

            Type("7");
            Assert.That(stack.PointerDown(new Vector2(300f, 500f)), Is.True);

            Assert.That(modSelect.IsEditingNumber, Is.False);
            Assert.That(modManager.OdOverride, Is.EqualTo(7.0));
            Assert.That(modSelect.IsOpen, Is.True);
        }

        // ---------------------------------------------------------------- settings

        [Test]
        public void SettingsOpenSendsKeysToTheSettingsAndNothingToSongSelectOrTheModSelect()
        {
            OpenSettings();

            Press(Key.Down);
            Press(Key.F5);
            Type("vol");
            stack.Wheel(1f, new Vector2(10f, 10f));

            Assert.That(settings.Query, Is.EqualTo("vol"));
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void ControlOClosesTheSettingsEvenWithADropdownOpen()
        {
            OpenSettings();
            settings.OpenDropdown(Texts.Settings.MenuSkin(), 0);

            Press(Key.O, ModifierKeys.Control);

            Assert.That(host.SettingsOpen, Is.False);
            Assert.That(host.Calls, Is.EqualTo(new[] { "CloseSettings" }));
        }

        [Test]
        public void EscInTheSettingsClosesTheDropdownThenClearsTheSearchThenLeaves()
        {
            OpenSettings();
            Type("skin");
            Assert.That(settings.Query, Is.EqualTo("skin"));
            settings.OpenDropdown(Texts.Settings.MenuSkin(), 0);

            Press(Key.Escape);
            Assert.That(settings.HasOpenDropdown, Is.False);
            Assert.That(settings.Query, Is.EqualTo("skin"));
            Assert.That(host.SettingsOpen, Is.True);

            Press(Key.Escape);
            Assert.That(settings.Query, Is.Empty);
            Assert.That(host.SettingsOpen, Is.True);

            Press(Key.Escape);
            Assert.That(host.SettingsOpen, Is.False);
            Assert.That(host.Calls, Is.EqualTo(new[] { "CloseSettings" }));
        }

        [Test]
        public void APressOutsideASettingsDropdownClosesTheListAndNothingMore()
        {
            OpenSettings();
            settings.OpenDropdown(Texts.Settings.MenuSkin(), 0);

            Assert.That(stack.PointerDown(new Vector2(5f, 5f)), Is.True);

            Assert.That(settings.HasOpenDropdown, Is.False);
            Assert.That(host.SettingsOpen, Is.True);
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void ASettingsKeyTheScreenDoesNotUseIsReportedAsUnused()
        {
            OpenSettings();

            Assert.That(Press(Key.F5), Is.False);
            Assert.That(Press(Key.Down), Is.True);
            Assert.That(host.Calls, Is.Empty);
        }

        // ---------------------------------------------------------------- number fields

        private void OpenApproachTimeField()
        {
            OpenSettings();
            settings.SelectSection(Texts.Settings.SectionDuringPlay());
            // The section opens on Instant pause; Hold to pause and Hold to retry come before Approach time.
            Press(Key.Down);
            Press(Key.Down);
            Press(Key.Down);
            Assert.That(settings.FocusedRow, Is.EqualTo(Texts.Settings.NoteLeadTime()));
            Press(Key.Enter);
            Assert.That(settings.IsEditingNumber, Is.True);
        }

        // The window sends a key press for a character key, then the character it types.
        // As the game's input loop routes them: the key, then the character unless a binding took the key.
        private void Strike(Key key, char character)
        {
            host.TextGuard.KeyPressed(key, ModifierKeys.None, 0.0);
            Press(key);
            if (!host.TextGuard.TakesCharacter(0.0)) stack.Text(character);
        }

        // The key stays down: the window repeats its press and its character, at the moments of later pumps.
        private void RepeatHeldKey(Key key, char character, int times)
        {
            for (int i = 1; i <= times; i++)
            {
                host.TextGuard.KeyPressed(key, ModifierKeys.None, i, repeat: true);
                Press(key, repeat: true);
                if (!host.TextGuard.TakesCharacter(i, repeat: true)) stack.Text(character);
            }
        }

        [Test]
        public void HoldingAKeyJustBoundOnThePageDoesNotRepeatItsCharacterIntoTheSearch()
        {
            OpenSettings();
            settings.SetQuery("abc");
            settings.BeginKeyCapture(Texts.Settings.FreeTypingKey());
            Strike(Key.Number5, '5');

            RepeatHeldKey(Key.Number5, '5', 5);

            Assert.That(settings.Query, Is.EqualTo("abc"));
            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(Key.Number5));

            host.TextGuard.KeyReleased(Key.Number5);
            Strike(Key.X, 'x');
            Assert.That(settings.Query, Is.EqualTo("abcx"), "after the release the keys type as usual");
        }

        [Test]
        public void HoldingAKeyJustBoundInTheSidebarDoesNotRepeatItsCharacterIntoTheSearch()
        {
            OpenSidebar();
            sidebar.SetQuery("abc");
            sidebar.BeginKeyCapture(Texts.Settings.FreeTypingKey());
            Strike(Key.Minus, '-');

            RepeatHeldKey(Key.Minus, '-', 5);

            Assert.That(sidebar.Query, Is.EqualTo("abc"));
            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(Key.Minus));

            host.TextGuard.KeyReleased(Key.Minus);
            Strike(Key.X, 'x');
            Assert.That(sidebar.Query, Is.EqualTo("abcx"));
        }

        [TestCase(Key.Number5, '5')]
        [TestCase(Key.Minus, '-')]
        [TestCase(Key.Space, ' ')]
        [TestCase(Key.Number0, '0')]
        public void TheCharacterOfAKeyBoundOnThePageIsNotSearchText(Key key, char character)
        {
            OpenSettings();
            settings.SetQuery("abc");
            settings.BeginKeyCapture(Texts.Settings.FreeTypingKey());

            Strike(key, character);

            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(key));
            Assert.That(settings.Query, Is.EqualTo("abc"));
            Strike(Key.X, 'x');
            Assert.That(settings.Query, Is.EqualTo("abcx"), "the next key types as usual");
        }

        [TestCase(Key.Number5, '5')]
        [TestCase(Key.Minus, '-')]
        [TestCase(Key.Space, ' ')]
        public void TheCharacterOfAKeyBoundInTheSidebarIsNotSearchText(Key key, char character)
        {
            OpenSidebar();
            sidebar.SetQuery("abc");
            sidebar.BeginKeyCapture(Texts.Settings.FreeTypingKey());

            Strike(key, character);

            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(key));
            Assert.That(sidebar.Query, Is.EqualTo("abc"));
        }

        [Test]
        public void ACharacterOfARefusedKeyWhileARowWaitsIsSwallowedAndNeverReachesTheSearch()
        {
            OpenSettings();
            settings.BeginKeyCapture(Texts.Settings.FreeTypingKey());

            Strike(Key.A, 'a');

            Assert.That(settings.IsCapturingKey, Is.True);
            Assert.That(settings.Query, Is.Empty);
        }

        [Test]
        public void EnterOnASettingsSliderRowOpensItsField()
        {
            OpenSettings();
            settings.SelectSection(Texts.Settings.SectionDuringPlay());
            Press(Key.Down);

            Assert.That(Press(Key.Enter), Is.True);

            Assert.That(settings.IsEditingNumber, Is.True);
            Assert.That(settings.NumberDraft, Is.EqualTo("0.5"));
        }

        [Test]
        public void ThePauseHoldRowFollowsInstantPauseAndEditsInSeconds()
        {
            OpenSettings();
            settings.SelectSection(Texts.Settings.SectionDuringPlay());
            Assert.That(settings.FocusedRow, Is.EqualTo(Texts.Settings.PauseWithoutHolding()));
            Press(Key.Down);
            Assert.That(settings.FocusedRow, Is.EqualTo(Texts.Settings.PauseHoldTime()));

            Press(Key.Enter);

            Assert.That(settings.NumberDraft, Is.EqualTo("0.5"), "shown in seconds, as the delays are");
            Type("1.5");
            Press(Key.Enter);
            Assert.That(skins.PauseHoldMs.Value, Is.EqualTo(1500));
        }

        // ---------------------------------------------------------------- the key-binding row's capture

        private void WaitForTheFreeTypingKeyOnThePage()
        {
            OpenSettings();
            settings.SelectSection(Texts.Settings.SectionDuringPlay());
            for (int i = 0; i < 40 && settings.FocusedRow != Texts.Settings.FreeTypingKey(); i++) Press(Key.Down);
            Assert.That(settings.FocusedRow, Is.EqualTo(Texts.Settings.FreeTypingKey()));
            Press(Key.Enter);
            Assert.That(settings.IsCapturingKey, Is.True);
            host.Calls.Clear();
        }

        [Test]
        public void EnterOnTheFreeTypingKeyRowMakesItWaitAndTheNextKeyIsBound()
        {
            WaitForTheFreeTypingKeyOnThePage();

            Assert.That(Press(Key.F2), Is.True);

            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(Key.F2));
            Assert.That(settings.IsCapturingKey, Is.False);
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void WhileARowWaitsNoKeyMovesTheFocusLeavesTheScreenOrReachesAnotherRow()
        {
            WaitForTheFreeTypingKeyOnThePage();

            // Esc, Ctrl+O, Tab, the arrows and Enter would each do something to the page; a refused key leaves the row waiting.
            Press(Key.A);
            Press(Key.O, ModifierKeys.Control);
            Press(Key.Tilde);
            Assert.That(settings.IsCapturingKey, Is.True, "refused keys leave the row waiting");
            Assert.That(host.SettingsOpen, Is.True);
            Assert.That(settings.FocusedRow, Is.EqualTo(Texts.Settings.FreeTypingKey()));
            Assert.That(host.Calls, Is.Empty);
        }

        [TestCase(Key.Tab)]
        [TestCase(Key.Up)]
        [TestCase(Key.Down)]
        [TestCase(Key.Left)]
        [TestCase(Key.Right)]
        [TestCase(Key.Enter)]
        [TestCase(Key.Space)]
        public void KeysThatMoveTheFocusAreBoundInsteadWhileARowWaits(Key key)
        {
            WaitForTheFreeTypingKeyOnThePage();

            Press(key);

            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(key));
            Assert.That(settings.FocusedRow, Is.EqualTo(Texts.Settings.FreeTypingKey()));
            Assert.That(settings.ShownSection, Is.EqualTo(Texts.Settings.SectionDuringPlay()));
        }

        [Test]
        public void EscWhileARowWaitsOnlyCancelsTheWaitAndTheNextEscLeavesTheScreen()
        {
            WaitForTheFreeTypingKeyOnThePage();

            Assert.That(Press(Key.Escape), Is.True);

            Assert.That(settings.IsCapturingKey, Is.False);
            Assert.That(host.SettingsOpen, Is.True);
            Assert.That(skins.FreeTypingKey.Value, Is.Null);

            Press(Key.Escape);
            Assert.That(host.SettingsOpen, Is.False);
        }

        [Test]
        public void BackspaceWhileARowWaitsClearsTheKeyAndLeavesTheSearchAlone()
        {
            skins.FreeTypingKey.Value = Key.F2;
            WaitForTheFreeTypingKeyOnThePage();

            Press(Key.BackSpace);

            Assert.That(skins.FreeTypingKey.Value, Is.Null);
            Assert.That(settings.KeyBindingText(Texts.Settings.FreeTypingKey()), Is.EqualTo(Texts.Settings.KeyUnbound()));
        }

        [Test]
        public void TheEnterThatStartedTheWaitIsNotTheKeyWhenItRepeats()
        {
            WaitForTheFreeTypingKeyOnThePage();

            Press(Key.Enter, repeat: true);
            Press(Key.Enter, repeat: true);

            Assert.That(settings.IsCapturingKey, Is.True);
            Assert.That(skins.FreeTypingKey.Value, Is.Null);
        }

        [Test]
        public void CharactersTypedWhileARowWaitsGoToNeitherTheSearchNorARow()
        {
            WaitForTheFreeTypingKeyOnThePage();

            Type("abc ");

            Assert.That(settings.Query, Is.Empty);
            Assert.That(settings.IsCapturingKey, Is.True);
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void APressWhileARowWaitsIsPassedToTheScreenWhichEndsTheWait()
        {
            WaitForTheFreeTypingKeyOnThePage();

            // The page has drawn no frame, so the press is on no button: the player changed their mind.
            Assert.That(stack.PointerDown(new Vector2(500f, 500f)), Is.True);

            Assert.That(settings.IsCapturingKey, Is.False);
            Assert.That(host.SettingsOpen, Is.True);
        }

        [Test]
        public void ARightClickOnTheSettingsPageIsTakenByIt()
        {
            skins.FreeTypingKey.Value = Key.F2;
            OpenSettings();

            Assert.That(stack.SecondaryPointerDown(new Vector2(500f, 500f)), Is.True, "a modal page takes it whether or not a button is under it");

            Assert.That(host.Calls, Is.Empty);
            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(Key.F2), "no frame has been drawn, so no button was hit");
        }

        [Test]
        public void ARightClickOverTheSongSelectDoesNothing()
        {
            Assert.That(stack.SecondaryPointerDown(new Vector2(500f, 500f)), Is.False);
            Assert.That(host.Calls, Is.Empty);
        }

        private void WaitForTheFreeTypingKeyInTheSidebar()
        {
            OpenSidebar();
            sidebar.SelectSection(Texts.Settings.SectionDuringPlay());
            for (int i = 0; i < 40 && sidebar.FocusedRow != Texts.Settings.FreeTypingKey(); i++) Press(Key.Down);
            Assert.That(sidebar.FocusedRow, Is.EqualTo(Texts.Settings.FreeTypingKey()));
            Press(Key.Enter);
            Assert.That(sidebar.IsCapturingKey, Is.True);
            host.Calls.Clear();
        }

        [Test]
        public void TheSidebarRowBindsTheNextKeyAndKeepsTheSidebarOpen()
        {
            WaitForTheFreeTypingKeyInTheSidebar();

            Press(Key.F4);

            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(Key.F4));
            Assert.That(sidebar.IsCapturingKey, Is.False);
            Assert.That(host.SettingsSidebarOpen, Is.True);
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void WhileASidebarRowWaitsEscControlOAndTextDoNotCloseTheSidebarOrSearch()
        {
            WaitForTheFreeTypingKeyInTheSidebar();

            Press(Key.O, ModifierKeys.Control);
            Type("abc");
            Press(Key.Tab);

            Assert.That(host.SettingsSidebarOpen, Is.True);
            Assert.That(sidebar.Query, Is.Empty);
            Assert.That(sidebar.FocusedRow, Is.EqualTo(Texts.Settings.FreeTypingKey()));
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void EscWhileASidebarRowWaitsOnlyCancelsTheWait()
        {
            WaitForTheFreeTypingKeyInTheSidebar();

            Press(Key.Escape);

            Assert.That(sidebar.IsCapturingKey, Is.False);
            Assert.That(host.SettingsSidebarOpen, Is.True);
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void APressOutsideTheSidebarWhileARowWaitsEndsTheWaitAndKeepsTheSidebar()
        {
            WaitForTheFreeTypingKeyInTheSidebar();

            Assert.That(stack.PointerDown(OutsidePanel), Is.True);

            Assert.That(sidebar.IsCapturingKey, Is.False);
            Assert.That(host.SettingsSidebarOpen, Is.True);
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void ARightClickInTheSidebarIsTakenByItAndNeverReachesTheSongSelect()
        {
            OpenSidebar();

            Assert.That(stack.SecondaryPointerDown(OutsidePanel), Is.True);

            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void ACharacterKeyAndItsTextReachTheFieldAndNotTheSettingsSearch()
        {
            OpenApproachTimeField();

            Strike(Key.Number2, '2');
            Strike(Key.Number5, '5');

            Assert.That(settings.NumberDraft, Is.EqualTo("25"));
            Assert.That(settings.Query, Is.Empty);
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void UpAndDownStepTheValueWhileAFieldIsEdited()
        {
            OpenApproachTimeField();

            Press(Key.Up);
            Press(Key.Up, ModifierKeys.Shift);

            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(1410));
            Assert.That(settings.FocusedRow, Is.EqualTo(Texts.Settings.NoteLeadTime()));
        }

        [Test]
        public void EscRevertsTheFieldFirstAndLeavesTheSettingsOnTheSecondPress()
        {
            OpenApproachTimeField();
            Strike(Key.Number9, '9');

            Press(Key.Escape);
            Assert.That(settings.IsEditingNumber, Is.False);
            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(1300));
            Assert.That(host.SettingsOpen, Is.True);

            Press(Key.Escape);
            Assert.That(host.SettingsOpen, Is.False);
        }

        [Test]
        public void APressOutsideTheFieldCommitsIt()
        {
            OpenApproachTimeField();
            Type("2000");

            stack.PointerDown(new Vector2(5f, 5f));

            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(2000));
            Assert.That(settings.IsEditingNumber, Is.False);
            Assert.That(host.SettingsOpen, Is.True);
        }

        [Test]
        public void ControlOCommitsTheFieldBeforeTheSettingsClose()
        {
            OpenApproachTimeField();
            Type("2000");

            Press(Key.O, ModifierKeys.Control);

            Assert.That(host.SettingsOpen, Is.False);
            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(2000));
            Assert.That(settings.IsEditingNumber, Is.False);
        }

        [Test]
        public void TheSkinEditorTakesACharacterKeyAndItsTextIntoANumberField()
        {
            OpenSkinEditor();
            editor.SelectPage(Texts.Skins.KeysPage());
            // Key shape, Key size, Key spacing, Key color, Key opacity, Border color, then Border thickness.
            for (int i = 0; i < 6; i++) Press(Key.Down);
            Assert.That(editor.FocusedControl, Is.EqualTo(Texts.Skins.BorderThickness()));

            Press(Key.Enter);
            Strike(Key.Number7, '7');
            Assert.That(editor.NumberDraft, Is.EqualTo("7"));
            Assert.That(editor.IsEditingHex, Is.False);

            Press(Key.Enter);
            Assert.That(skins.CurrentSkin.Value.Colors.KeyBorderThickness, Is.EqualTo(7f));
        }

        [Test]
        public void EscRevertsASkinEditorFieldFirstAndLeavesTheEditorOnTheSecondPress()
        {
            OpenSkinEditor();
            Assert.That(editor.EditNumber(Texts.Skins.KeyOpacity()), Is.True);
            Strike(Key.Number3, '3');

            Press(Key.Escape);
            Assert.That(editor.IsEditingNumber, Is.False);
            Assert.That(host.SkinEditorOpen, Is.True);

            Press(Key.Escape);
            Assert.That(host.SkinEditorOpen, Is.False);
            Assert.That(host.Calls, Is.EqualTo(new[] { "LeaveSkinEditor" }));
        }

        [Test]
        public void ControlOCommitsASkinEditorFieldBeforeTheSettingsClose()
        {
            OpenSkinEditor();
            editor.SelectPage(Texts.Skins.KeysPage());
            Assert.That(editor.EditNumber(Texts.Skins.BorderThickness()), Is.True);
            Type("5");

            Press(Key.O, ModifierKeys.Control);

            Assert.That(host.SettingsOpen, Is.False);
            Assert.That(skins.CurrentSkin.Value.Colors.KeyBorderThickness, Is.EqualTo(5f));
            Assert.That(editor.IsEditingNumber, Is.False);
        }

        [Test]
        public void ATypedHexColourSurvivesTheKeyPressOfEachOfItsCharacters()
        {
            OpenSkinEditor();
            editor.SelectPage(Texts.Skins.KeysPage());
            FocusKeyColour();
            Assert.That(KeyColourHex(), Is.Not.EqualTo("#EE88CC"));

            // As a keyboard sends "#E8C": Shift is held for the '#', and each character follows its own key press.
            Press(Key.ShiftLeft, ModifierKeys.Shift);
            Press(Key.Number3, ModifierKeys.Shift);
            stack.Text('#');
            Press(Key.ShiftLeft, ModifierKeys.None);
            Assert.That(editor.IsEditingHex, Is.True);
            Strike(Key.E, 'E');
            Strike(Key.Number8, '8');
            Strike(Key.C, 'C');

            Assert.That(editor.IsEditingHex, Is.True);
            Assert.That(KeyColourHex(), Is.EqualTo("#EE88CC"));
            Press(Key.Enter);
            Assert.That(editor.IsEditingHex, Is.False);
            Assert.That(KeyColourHex(), Is.EqualTo("#EE88CC"));
        }

        // Gives the first judgement row an image and returns the row's label, the focus on its file list.
        private string ChooseJudgementImage()
        {
            OpenSkinEditor();
            editor.SelectPage(Texts.Common.JudgmentsHeading());
            string row = editor.FocusedControl!;
            string image = Path.Combine(dir, "great.png");
            File.WriteAllBytes(image, new byte[] { 7 });
            Press(Key.Enter);
            Press(Key.Down);
            Press(Key.Enter);
            pickedFiles[0](image);
            Assert.That(editor.HasOpenDropdown, Is.False);
            Assert.That(editor.FocusedControl, Is.EqualTo(row));
            Assert.That(skins.CurrentSkin.Value.Judgments.Keys, Does.Contain(row));
            return row;
        }

        // A judgement kept at its default scale is stored as the bare file name.
        private double JudgementScale(string row) =>
            skins.CurrentSkin.Value.Judgments[row] is Newtonsoft.Json.Linq.JObject entry ? entry.Value<double>("scale") : 1.0;

        [Test]
        public void TabGoesFromAFileRowsListToItsScaleFieldAndEnterThereTypesTheScale()
        {
            string row = ChooseJudgementImage();

            Press(Key.Tab);
            Assert.That(editor.FocusOnScaleField, Is.True);
            Press(Key.Enter);
            Assert.That(editor.IsEditingNumber, Is.True);
            Strike(Key.Number2, '2');
            Strike(Key.Period, '.');
            Strike(Key.Number5, '5');
            Press(Key.Enter);

            Assert.That(editor.IsEditingNumber, Is.False);
            Assert.That(JudgementScale(row), Is.EqualTo(2.5).Within(0.001));
        }

        [Test]
        public void ShiftTabGoesBackFromTheScaleFieldToTheFileList()
        {
            ChooseJudgementImage();
            Press(Key.Tab);

            Press(Key.Tab, ModifierKeys.Shift);
            Assert.That(editor.FocusOnScaleField, Is.False);

            Press(Key.Enter);
            Assert.That(editor.HasOpenDropdown, Is.True);
            Assert.That(editor.IsEditingNumber, Is.False);
        }

        [Test]
        public void EscRevertsTheScaleFieldFirstAndLeavesTheEditorOnTheSecondPress()
        {
            string row = ChooseJudgementImage();
            Press(Key.Tab);
            Press(Key.Enter);
            Strike(Key.Number3, '3');

            Press(Key.Escape);
            Assert.That(editor.IsEditingNumber, Is.False);
            Assert.That(JudgementScale(row), Is.EqualTo(1.0).Within(0.001));
            Assert.That(host.SkinEditorOpen, Is.True);

            Press(Key.Escape);
            Assert.That(host.SkinEditorOpen, Is.False);
        }

        [Test]
        public void AnArrowKeyKeepsTheTypedColourAndMovesOn()
        {
            OpenSkinEditor();
            editor.SelectPage(Texts.Skins.KeysPage());
            FocusKeyColour();
            Type("#E8C");
            Assert.That(editor.IsEditingHex, Is.True);

            Press(Key.Down);
            Assert.That(editor.IsEditingHex, Is.False);
            Assert.That(editor.FocusedControl, Is.EqualTo(Texts.Skins.KeyOpacity()));
            Assert.That(KeyColourHex(), Is.EqualTo("#EE88CC"));
        }

        // ---------------------------------------------------------------- skin editor

        [Test]
        public void TheSkinEditorTakesTheKeysFromTheSettingsUnderIt()
        {
            OpenSkinEditor();

            Press(Key.Down);
            Press(Key.F5);

            Assert.That(host.Calls, Is.Empty);
            Assert.That(settings.Query, Is.Empty);
        }

        [Test]
        public void ControlOClosesTheSettingsAndTheEditorFromTheEditor()
        {
            OpenSkinEditor();

            Press(Key.O, ModifierKeys.Control);

            Assert.That(host.SettingsOpen, Is.False);
            Assert.That(host.SkinEditorOpen, Is.False);
        }

        [Test]
        public void EscClosesTheEditorsDialogBeforeLeavingTheEditor()
        {
            OpenSkinEditor();
            editor.AskReset();
            Assert.That(editor.HasDialog, Is.True);

            Press(Key.Escape);
            Assert.That(editor.HasDialog, Is.False);
            Assert.That(host.SkinEditorOpen, Is.True);

            Press(Key.Escape);
            Assert.That(host.SkinEditorOpen, Is.False);
            Assert.That(host.SettingsOpen, Is.True);
            Assert.That(host.Calls, Is.EqualTo(new[] { "LeaveSkinEditor" }));
        }

        [Test]
        public void APressOutsideTheEditorsDialogDoesNotCloseIt()
        {
            OpenSkinEditor();
            editor.AskReset();

            stack.PointerDown(new Vector2(5f, 5f));

            Assert.That(editor.HasDialog, Is.True);
        }

        [Test]
        public void EscPutsTheOldColourBackBeforeLeavingTheEditor()
        {
            OpenSkinEditor();
            Type("#00FF00");
            Assert.That(editor.IsEditingHex, Is.True);

            Press(Key.Escape);
            Assert.That(editor.IsEditingHex, Is.False);
            Assert.That(host.SkinEditorOpen, Is.True);

            Press(Key.Escape);
            Assert.That(host.SkinEditorOpen, Is.False);
        }

        [Test]
        public void AKeyWhileTypingAColourKeepsItAndThenDoesItsUsualJob()
        {
            OpenSkinEditor();
            Type("#00FF00");

            Press(Key.Down);

            Assert.That(editor.IsEditingHex, Is.False);
            Assert.That(host.SkinEditorOpen, Is.True);
        }

        [Test]
        public void EnterWhileTypingAColourEndsTheTypingWithoutLeaving()
        {
            OpenSkinEditor();
            Type("#00FF00");

            Press(Key.Enter);

            Assert.That(editor.IsEditingHex, Is.False);
            Assert.That(editor.HasColourPicker, Is.False, "the Enter that ended the typing did not also open the picker");
            Assert.That(host.SkinEditorOpen, Is.True);
        }

        [Test]
        public void ControlOWhileTypingAColourLeavesTheSettings()
        {
            OpenSkinEditor();
            Type("#00FF00");

            Press(Key.O, ModifierKeys.Control);

            Assert.That(host.SettingsOpen, Is.False);
        }

        [Test]
        public void ThePointerReachesTheEditorWhileAColourIsBeingTyped()
        {
            OpenSkinEditor();
            Type("#00FF00");

            // The click lands on nothing the page offers, so it only ends the typing.
            stack.PointerDown(new Vector2(5f, 5f));

            Assert.That(editor.IsEditingHex, Is.False);
            Assert.That(host.SkinEditorOpen, Is.True);
        }

        // ---------------------------------------------------------------- bounds, pointer and wheel

        // A frame cannot be drawn without a GPU, so the hit regions a drawn frame records are put into the screens through
        // their private "drawn" field. The types involved are internal to the game, hence reflection.
        private static readonly Assembly GameAssembly = typeof(SettingsScreen).Assembly;

        private static Type KitType(string name) => GameAssembly.GetType("OpenRT.UI.Kit.KitControls+" + name, throwOnError: true)!;

        private static object RowHit(string part, int index, int sub, RectangleF rect, RectangleF track = default) =>
            Activator.CreateInstance(KitType("RowHit"), Enum.Parse(KitType("HitPart"), part), index, sub, rect, track)!;

        private static Array Typed(Type element, params object[] items)
        {
            var array = Array.CreateInstance(element, items.Length);
            for (int i = 0; i < items.Length; i++) array.SetValue(items[i], i);
            return array;
        }

        private static void SetDrawn(object screen, params object[] frameArguments)
        {
            var field = screen.GetType().GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!;
            field.SetValue(screen, Activator.CreateInstance(field.FieldType, frameArguments));
        }

        private void DrawSettingsHits(object[] hits, object[] rows, RectangleF list = default, RectangleF[]? tabs = null) =>
            SetDrawn(settings, Typed(KitType("RowHit"), hits), Typed(GameAssembly.GetType("OpenRT.UI.Screens.SettingRow", true)!, rows),
                tabs ?? Array.Empty<RectangleF>(), default(RectangleF), default(RectangleF), list);

        private void OpenSettingsDropdownWithOptionsDrawn()
        {
            OpenSettings();
            settings.OpenDropdown(Texts.Settings.MenuSkin(), 0);
            DrawSettingsHits(new[]
            {
                RowHit("DropdownList", 0, 0, new RectangleF(100f, 100f, 300f, 100f)),
                RowHit("Option", 0, 0, new RectangleF(100f, 100f, 300f, 30f)),
                RowHit("Option", 0, 1, new RectangleF(100f, 130f, 300f, 30f))
            }, Array.Empty<object>());
        }

        [Test]
        public void APressInsideTheModSelectPanelDoesNotCloseItButOneOutsideDoes()
        {
            OpenModSelect();
            SetDrawn(modSelect, Array.Empty<RectangleF>(), default(RectangleF), default(RectangleF), new RectangleF(100f, 100f, 800f, 600f));

            Assert.That(stack.PointerDown(new Vector2(500f, 400f)), Is.True);
            Assert.That(modSelect.IsOpen, Is.True);

            Assert.That(stack.PointerDown(new Vector2(5f, 5f)), Is.True);
            Assert.That(modSelect.IsOpen, Is.False);
        }

        [Test]
        public void APressOnADropdownOptionPicksItInsteadOfDismissingTheList()
        {
            OpenSettingsDropdownWithOptionsDrawn();

            stack.PointerDown(new Vector2(200f, 140f));

            Assert.That(chosenSkin, Is.EqualTo("other"));
            Assert.That(settings.HasOpenDropdown, Is.False);
            Assert.That(host.SettingsOpen, Is.True);
        }

        [Test]
        public void APressInsideTheListButOffEveryOptionKeepsTheListOpen()
        {
            OpenSettingsDropdownWithOptionsDrawn();

            Assert.That(stack.PointerDown(new Vector2(200f, 190f)), Is.True);

            Assert.That(settings.HasOpenDropdown, Is.True);
            Assert.That(chosenSkin, Is.EqualTo("default"));
        }

        [Test]
        public void ThePointerMovingOverAnOptionHighlightsItForTheNextEnter()
        {
            OpenSettingsDropdownWithOptionsDrawn();

            stack.PointerMove(new Vector2(200f, 140f));
            Press(Key.Enter);

            Assert.That(chosenSkin, Is.EqualTo("other"));
        }

        [Test]
        public void TheWheelMovesAnOpenSettingsDropdownsHighlight()
        {
            OpenSettings();
            settings.OpenDropdown(Texts.Settings.MenuSkin(), 0);

            Assert.That(stack.Wheel(-1f, new Vector2(10f, 10f)), Is.True);
            Press(Key.Enter);

            Assert.That(chosenSkin, Is.EqualTo("other"));
        }

        [Test]
        public void ASliderDragFollowsThePointerUntilTheButtonGoesUp()
        {
            OpenSettings();
            var row = typeof(SettingsScreen).GetMethod("FindRow", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(settings, new object[] { Texts.Settings.PlayBackgroundDarkening() })!;
            var track = new RectangleF(100f, 0f, 800f, 40f);
            DrawSettingsHits(new[] { RowHit("Slider", 0, 0, track, track) }, new[] { row });

            stack.PointerDown(new Vector2(100f, 10f));
            Assert.That(skins.BackgroundDim.Value, Is.EqualTo(0.0));

            stack.PointerMove(new Vector2(900f, 10f));
            Assert.That(skins.BackgroundDim.Value, Is.EqualTo(100.0));

            stack.PointerUp(new Vector2(900f, 10f));
            stack.PointerMove(new Vector2(100f, 10f));
            Assert.That(skins.BackgroundDim.Value, Is.EqualTo(100.0));
        }

        // ---------------------------------------------------------------- focus and dragging

        [Test]
        public void TabAndShiftTabMoveTheSongSelectFocusAndControlTabIsLeftAlone()
        {
            Assert.That(Press(Key.Tab), Is.True);
            Assert.That(Press(Key.Tab, ModifierKeys.Shift), Is.True);
            Assert.That(Press(Key.Tab, ModifierKeys.Control), Is.False);

            Assert.That(host.Calls, Is.EqualTo(new[] { "MoveSongSelectFocus:1", "MoveSongSelectFocus:-1" }));
        }

        [Test]
        public void EnterPressesAFocusedSongSelectButtonInsteadOfPlaying()
        {
            host.FocusOnButton = true;

            Press(Key.Enter);

            Assert.That(host.Calls, Is.EqualTo(new[] { "ActivateSongSelectButton" }));
        }

        [Test]
        public void SpacePressesAFocusedSongSelectButtonAndTheSpaceItTypesIsDropped()
        {
            host.FocusOnButton = true;

            Assert.That(Press(Key.Space), Is.True);
            Type(" ");

            Assert.That(host.Calls, Is.EqualTo(new[] { "ActivateSongSelectButton" }));
        }

        [Test]
        public void SpaceIsSearchTextOnceTheSearchHoldsText()
        {
            host.FocusOnButton = true;
            host.Search = "ab";

            Assert.That(Press(Key.Space), Is.False);
            Type(" ");

            Assert.That(host.Calls, Is.EqualTo(new[] { "TypeSearch: " }));
        }

        [Test]
        public void ASpaceDoesNotStartASongSearch()
        {
            Press(Key.Space);
            Type(" ");

            Assert.That(host.Calls, Is.EqualTo(new[] { "ActivateSongSelectButton" }));
            Assert.That(host.Search, Is.EqualTo(""));
        }

        [Test]
        public void TheRingShowsAfterANavigationKeyAndGoesWithAPress()
        {
            Assert.That(visibility.Visible, Is.False);

            Press(Key.Tab);
            Assert.That(visibility.Visible, Is.True);

            stack.PointerDown(new Vector2(10f, 10f));
            Assert.That(visibility.Visible, Is.False);

            Press(Key.A);
            Assert.That(visibility.Visible, Is.False);

            Press(Key.Down);
            Assert.That(visibility.Visible, Is.True);
        }

        [Test]
        public void ThePressAlsoHidesTheRingOnTheSettingsAndTheKeysShowItThere()
        {
            OpenSettings();

            Press(Key.Down);
            Assert.That(visibility.Visible, Is.True);

            stack.PointerDown(new Vector2(5f, 5f));
            Assert.That(visibility.Visible, Is.False);

            Press(Key.Tab);
            Assert.That(visibility.Visible, Is.True);
        }

        [Test]
        public void PointerMovesAndReleasesReachSongSelectWithTheirTimes()
        {
            stack.PointerDown(new Vector2(10f, 10f), 5.0);
            stack.PointerMove(new Vector2(10f, 40f), 15.0);
            stack.PointerUp(new Vector2(10f, 40f), 25.0);

            Assert.That(host.Calls, Is.EqualTo(new[] { "PressSongSelect:5", "MoveSongSelectPointer:15", "ReleaseSongSelect:25" }));
        }

        [Test]
        public void ASettingsRowPressedAndReleasedInPlaceIsPressedOnRelease()
        {
            OpenSettings();
            ShowRatingsSection();
            var row = FindSettingsRow(Texts.Settings.RhythmTyperNumbers());
            DrawSettingsHits(new[] { RowHit("Toggle", 0, 0, new RectangleF(100f, 100f, 100f, 40f)) }, new[] { row }, new RectangleF(0f, 0f, 1000f, 600f));

            stack.PointerDown(new Vector2(120f, 120f), 0.0);
            Assert.That(skins.ShowOfficialRatings.Value, Is.False, "the press waits, as it may become a drag");

            stack.PointerUp(new Vector2(120f, 120f), 30.0);
            Assert.That(skins.ShowOfficialRatings.Value, Is.True);
        }

        [Test]
        public void ASettingsPressThatDragsFartherThanTenScrollsTheListAndPressesNothing()
        {
            OpenSettings();
            ShowRatingsSection();
            var row = FindSettingsRow(Texts.Settings.RhythmTyperNumbers());
            DrawSettingsHits(new[] { RowHit("Toggle", 0, 0, new RectangleF(100f, 100f, 100f, 40f)) }, new[] { row }, new RectangleF(0f, 0f, 1000f, 600f));
            typeof(SettingsScreen).GetField("maxScroll", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(settings, 1000f);

            stack.PointerDown(new Vector2(120f, 300f), 0.0);
            stack.PointerMove(new Vector2(120f, 295f), 10.0);
            Assert.That(settings.ScrollPosition, Is.EqualTo(0f), "five pixels is still a click");

            stack.PointerMove(new Vector2(120f, 250f), 20.0);
            // The drag starts 10 past the press, so the list follows the 40 pixels that remain.
            Assert.That(settings.ScrollPosition, Is.EqualTo(40f).Within(0.01f));

            stack.PointerUp(new Vector2(120f, 250f), 700.0);
            Assert.That(skins.ShowOfficialRatings.Value, Is.False, "a drag never clicks");
        }

        [Test]
        public void ASettingsSliderPressStaysASliderDragWhateverTheVerticalTravel()
        {
            OpenSettings();
            var row = FindSettingsRow(Texts.Settings.PlayBackgroundDarkening());
            var track = new RectangleF(100f, 100f, 800f, 40f);
            DrawSettingsHits(new[] { RowHit("Slider", 0, 0, track, track) }, new[] { row }, new RectangleF(0f, 0f, 1000f, 600f));

            stack.PointerDown(new Vector2(100f, 120f), 0.0);
            stack.PointerMove(new Vector2(900f, 400f), 20.0);

            Assert.That(skins.BackgroundDim.Value, Is.EqualTo(100.0));
            Assert.That(settings.ScrollPosition, Is.EqualTo(0f));
        }

        [Test]
        public void AHeldEnterOrSpaceDoesNotRepeatIntoTheModSelect()
        {
            OpenModSelect();

            Press(Key.Enter, repeat: true);
            Press(Key.Space, repeat: true);
            Assert.That(modManager.GetActiveMods(), Is.Empty);

            Press(Key.Enter);
            Assert.That(modManager.GetActiveMods(), Has.Count.EqualTo(1));
        }

        [Test]
        public void AHeldEnterOrSpaceDoesNotRepeatIntoTheSettings()
        {
            OpenSettings();
            ShowRatingsSection();

            Assert.That(Press(Key.Enter, repeat: true), Is.True, "the repeat is taken, so nothing under the overlay sees it");
            Press(Key.Space, repeat: true);
            Assert.That(skins.ShowOfficialRatings.Value, Is.False);

            Press(Key.Enter);
            Assert.That(skins.ShowOfficialRatings.Value, Is.True);
        }

        [Test]
        public void AHeldEnterOrSpaceDoesNotRepeatIntoTheSkinEditor()
        {
            OpenSkinEditor();
            editor.SelectPage(Texts.Skins.LabelsPage());
            var before = skins.CurrentSkin.Value.Colors.KeyLabelEnabled;

            Press(Key.Enter, repeat: true);

            Assert.That(skins.CurrentSkin.Value.Colors.KeyLabelEnabled, Is.EqualTo(before));
        }

        [Test]
        public void AClickOnASectionTabLeavesTheFocusOnTheSectionsFirstRow()
        {
            OpenSettings();
            Press(Key.Tab, ModifierKeys.Shift);
            Assert.That(settings.FocusedControl, Is.EqualTo(SettingsFocus.Sections));
            DrawSettingsHits(Array.Empty<object>(), Array.Empty<object>(), default, new[] { new RectangleF(0f, 0f, 300f, 46f), new RectangleF(0f, 60f, 300f, 46f) });

            stack.PointerDown(new Vector2(100f, 80f), 0.0);

            Assert.That(settings.ShownSection, Is.EqualTo(Texts.Settings.SectionSkin()));
            Assert.That(settings.FocusedControl, Is.EqualTo(SettingsFocus.Rows));
        }

        private DragScroller SettingsDrag() =>
            (DragScroller)typeof(SettingsScreen).GetField("listDrag", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(settings)!;

        [Test]
        public void AKeyDuringASettingsGlideEndsTheGlide()
        {
            OpenSettings();
            DrawSettingsHits(Array.Empty<object>(), Array.Empty<object>(), new RectangleF(0f, 0f, 1000f, 600f));
            typeof(SettingsScreen).GetField("maxScroll", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(settings, 5000f);
            stack.PointerDown(new Vector2(100f, 300f), 0.0);
            for (int step = 1; step <= 4; step++) stack.PointerMove(new Vector2(100f, 300f - step * 20f), step * 10.0);
            stack.PointerUp(new Vector2(100f, 220f), 40.0);
            Assert.That(SettingsDrag().Phase, Is.EqualTo(DragPhase.Gliding));

            Press(Key.Down);

            Assert.That(SettingsDrag().Phase, Is.EqualTo(DragPhase.Idle));
        }

        [Test]
        public void APressHeldOnTheSettingsListIsDroppedWhenTheWindowLosesFocus()
        {
            OpenSettings();
            ShowRatingsSection();
            var row = FindSettingsRow(Texts.Settings.RhythmTyperNumbers());
            DrawSettingsHits(new[] { RowHit("Toggle", 0, 0, new RectangleF(100f, 100f, 100f, 40f)) }, new[] { row }, new RectangleF(0f, 0f, 1000f, 600f));
            stack.PointerDown(new Vector2(120f, 120f), 0.0);

            settings.CancelPointer();
            stack.PointerUp(new Vector2(120f, 120f), 30.0);

            Assert.That(skins.ShowOfficialRatings.Value, Is.False);
        }

        private void ShowRatingsSection() => settings.SelectSection(Texts.Settings.SectionDifficultyNumbers());

        private object FindSettingsRow(string label) =>
            typeof(SettingsScreen).GetMethod("FindRow", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(settings, new object[] { label })!;

        // ---------------------------------------------------------------- skin editor lists and history

        [Test]
        public void APressOutsideTheEditorsDropdownClosesTheListAndLeavesTheEditorOpen()
        {
            OpenSkinEditor();
            editor.SelectPage(Texts.Common.JudgmentsHeading());
            Press(Key.Enter);
            Assert.That(editor.HasOpenDropdown, Is.True);

            Assert.That(stack.PointerDown(new Vector2(5f, 5f)), Is.True);

            Assert.That(editor.HasOpenDropdown, Is.False);
            Assert.That(host.SkinEditorOpen, Is.True);
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void EscClosesTheEditorsDropdownAndLeavesTheEditorOpen()
        {
            OpenSkinEditor();
            editor.SelectPage(Texts.Common.JudgmentsHeading());
            Press(Key.Enter);
            Assert.That(editor.HasOpenDropdown, Is.True);

            Press(Key.Escape);

            Assert.That(editor.HasOpenDropdown, Is.False);
            Assert.That(host.SkinEditorOpen, Is.True);
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void ControlZAndControlYReachTheEditorsHistory()
        {
            OpenSkinEditor();
            string original = KeyColourHex();
            Press(Key.Enter);
            Type("#00FF00");
            Press(Key.Enter);
            Assert.That(KeyColourHex(), Is.EqualTo("#00FF00"));

            Press(Key.Z, ModifierKeys.Control);
            Assert.That(KeyColourHex(), Is.EqualTo(original));

            Press(Key.Y, ModifierKeys.Control);
            Assert.That(KeyColourHex(), Is.EqualTo("#00FF00"));
        }

        [Test]
        public void TheEditorLayersFollowTheHostsCurrentEditor()
        {
            OpenSkinEditor();
            using var replacement = new SkinEditorScreen(new SkinEditorEnvironment(
                skins, Path.Combine(dir, "Exports"), () => true, (_, _) => { }), () => host.Calls.Add("LeaveReplacement"));
            Assert.That(replacement.Open(), Is.True);
            replacement.AskReset();
            host.SkinEditor = replacement;

            Press(Key.Escape);

            Assert.That(replacement.HasDialog, Is.False);
            Assert.That(host.Calls, Is.Empty);
        }

        private string KeyColourHex() => HexColour.Format(Colour4.FromObject(skins.CurrentSkin.Value.Colors.KeyColor, Colour4.Black));

        // ---------------------------------------------------------------- the settings sidebar

        // The sidebar has drawn no frame, so its panel is empty: every point of the window is outside it.
        private static readonly Vector2 OutsidePanel = new(900f, 500f);

        [Test]
        public void APressOnTheMenuRailBesideTheSidebarGoesThereInsteadOfOnlyClosingIt()
        {
            OpenSidebar();
            host.RailButton = new Vector2(42f, 200f);

            stack.PointerDown(host.RailButton);

            Assert.That(host.Calls, Is.EqualTo(new[] { "PressMenuRail" }));
            Assert.That(host.SettingsSidebarOpen, Is.True, "the press is not taken as one that dismisses the sidebar");
        }

        [Test]
        public void TheModeListTakesSongSelectsKeysBeforeTheyMoveAnything()
        {
            host.IsModeMenuOpen = true;

            stack.KeyDown(new TimestampedKeyEvent(Key.Down, true, ModifierKeys.None, 0));

            Assert.That(host.Calls, Is.EqualTo(new[] { "ModeMenuKey:Down" }));
        }

        [Test]
        public void TheSpaceThatPicksAModeIsNotAlsoTypedIntoTheSearch()
        {
            host.IsModeMenuOpen = true;
            host.Search = "abc";

            host.TextGuard.KeyPressed(Key.Space, ModifierKeys.None, 0.0);
            stack.KeyDown(new TimestampedKeyEvent(Key.Space, true, ModifierKeys.None, 0));
            if (!host.TextGuard.TakesCharacter(0.0)) stack.Text(' ');

            Assert.That(host.Calls, Is.EqualTo(new[] { "ModeMenuKey:Space" }));
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        public void WheelDoesNotScrollSongSelectWhileAHeaderPopupIsOpen(bool modeMenuOpen, bool rulesetMenuOpen)
        {
            host.IsModeMenuOpen = modeMenuOpen;
            host.IsSongSelectRulesetMenuOpen = rulesetMenuOpen;

            Assert.That(stack.Wheel(1f, new Vector2(900f, 500f)), Is.True);
            if (rulesetMenuOpen)
            {
                Assert.That(host.IsSongSelectRulesetMenuOpen, Is.False);
                Assert.That(host.Calls, Is.EqualTo(new[] { "CloseSongSelectRulesetMenu" }));
            }
            else
            {
                Assert.That(host.Calls, Is.Empty);
            }
        }

        [Test]
        public void ThePointerOverAPanelReachesSongSelectsRail()
        {
            OpenSidebar();

            stack.PointerMove(new Vector2(42f, 200f), 5);

            Assert.That(host.Calls, Does.Contain("MovePointerBesidePanel:5"));
        }

        [Test]
        public void APressOnTheHeaderBesideThePanelGoesToTheHeader()
        {
            OpenSidebar();
            sidebar.SelectSection(Texts.Settings.SectionTiming());
            Press(Key.Enter);
            Type("25");

            stack.PointerDown(host.HeaderPoint);

            Assert.That(host.Calls, Is.EqualTo(new[] { "PressSongSelectHeader" }));
            Assert.That(host.SettingsSidebarOpen, Is.True, "the header's controls work while the panel is up");
            Assert.That(skins.AudioOffset.Value, Is.EqualTo(25), "what the header does may hide the panel");
        }

        [Test]
        public void AListTheHeaderOpenedTakesTheKeysTheTextAndTheNextPress()
        {
            OpenSidebar();
            host.IsSongSelectRulesetMenuOpen = true;

            Press(Key.Down);
            Type("a");
            stack.PointerDown(OutsidePanel);
            Press(Key.Escape);

            Assert.That(host.Calls, Is.EqualTo(new[] { "RulesetMenuKey:Down", "PressSongSelectHeader", "RulesetMenuKey:Escape" }));
            Assert.That(host.SettingsSidebarOpen, Is.True);
            Assert.That(sidebar.Query, Is.Empty);
        }

        [Test]
        public void TheSpaceThatPicksAModeOverThePanelIsNotTypedIntoItsSearch()
        {
            OpenSidebar();
            sidebar.SetQuery("offset");
            host.IsModeMenuOpen = true;

            host.TextGuard.KeyPressed(Key.Space, ModifierKeys.None, 0.0);
            Press(Key.Space);
            if (!host.TextGuard.TakesCharacter(0.0)) stack.Text(' ');

            Assert.That(host.Calls, Is.EqualTo(new[] { "ModeMenuKey:Space" }));
            Assert.That(sidebar.Query, Is.EqualTo("offset"));
        }

        [Test]
        public void ThePanelTakesNoPointerWhileAHeaderListIsOpenExceptOnTheRail()
        {
            OpenSidebar();
            host.RailButton = new Vector2(42f, 200f);
            Vector2? PanelPointer() =>
                (Vector2?)typeof(SettingsSidebar).GetField("hover", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(sidebar);
            stack.PointerMove(OutsidePanel, 1.0);
            host.IsModeMenuOpen = true;

            stack.PointerMove(OutsidePanel, 2.0);
            Assert.That(PanelPointer(), Is.Null);

            stack.PointerMove(host.RailButton, 3.0);
            Assert.That(PanelPointer(), Is.EqualTo(host.RailButton));
        }

        [Test]
        public void ThePointerBesideThePanelStillReachesSongSelectForItsHeader()
        {
            OpenSidebar();

            stack.PointerMove(host.HeaderPoint, 7.0);

            Assert.That(host.Calls, Is.EqualTo(new[] { "MovePointerBesidePanel:7" }));
        }

        [Test]
        public void TheModSelectOpenedOverThePanelTakesTheInputAndLeavesThePanelUp()
        {
            OpenSidebar();
            OpenModSelect();

            Press(Key.Escape);

            Assert.That(modSelect.IsOpen, Is.False, "Esc closes what lies on top");
            Assert.That(host.SettingsSidebarOpen, Is.True);
        }

        private void OpenSidebar()
        {
            host.OpenSettingsSidebar();
            sidebar.Open();
            host.Calls.Clear();
        }

        [Test]
        public void ControlOOnSongSelectOpensTheSidebarAndNotThePage()
        {
            Press(Key.O, ModifierKeys.Control);

            Assert.That(host.Calls, Is.EqualTo(new[] { "OpenSettingsSidebar" }));
            Assert.That(host.SettingsOpen, Is.False);
        }

        [Test]
        public void ControlOClosesTheSidebar()
        {
            OpenSidebar();

            Press(Key.O, ModifierKeys.Control);

            Assert.That(host.Calls, Is.EqualTo(new[] { "CloseSettingsSidebar" }));
            Assert.That(host.SettingsSidebarOpen, Is.False);
        }

        [Test]
        public void SongSelectGetsNothingWhileTheSidebarIsOpen()
        {
            OpenSidebar();

            Press(Key.Up);
            Press(Key.Down);
            Press(Key.Enter);
            Press(Key.Escape);
            Press(Key.F1);
            Press(Key.F3);
            Press(Key.F5);
            Press(Key.Tab);
            Press(Key.BackSpace);
            Type("abc");
            stack.PointerMove(OutsidePanel, 1.0);
            stack.Wheel(1f, OutsidePanel);
            stack.Wheel(-1f, new Vector2(10f, 10f));

            Assert.That(host.Calls.Where(call => call.StartsWith("MoveSelection") || call.StartsWith("ConfirmSelection") || call.StartsWith("TypeSearch")
                || call.StartsWith("EraseSearch") || call.StartsWith("ClearSearch") || call.StartsWith("OpenMods") || call.StartsWith("CycleSort")
                || call.StartsWith("RefreshLibrary") || (call.StartsWith("MoveSongSelect") && !call.StartsWith("MoveSongSelectPointer"))
                || call.StartsWith("ScrollSongList") || call.StartsWith("ActivateSongSelectButton")),
                Is.Empty);
        }

        [Test]
        public void TheSidebarTakesTheCharactersTypedOverSongSelect()
        {
            OpenSidebar();

            Type("offset");

            Assert.That(sidebar.Query, Is.EqualTo("offset"));
            Assert.That(host.Search, Is.Empty);
        }

        [Test]
        public void APressOutsideTheSidebarClosesItAndGoesNoFurther()
        {
            OpenSidebar();

            bool used = stack.PointerDown(OutsidePanel, 5.0);

            Assert.That(used, Is.True);
            Assert.That(host.Calls, Is.EqualTo(new[] { "CloseSettingsSidebar" }));
            Assert.That(host.SettingsSidebarOpen, Is.False);
        }

        [Test]
        public void ClosingWithAPressOutsideKeepsATypedNumber()
        {
            OpenSidebar();
            sidebar.SelectSection(Texts.Settings.SectionTiming());
            Press(Key.Enter);
            Type("25");

            stack.PointerDown(OutsidePanel, 5.0);

            Assert.That(skins.AudioOffset.Value, Is.EqualTo(25));
            Assert.That(sidebar.IsEditingNumber, Is.False);
        }

        [Test]
        public void ClosingWithControlOKeepsATypedNumber()
        {
            OpenSidebar();
            sidebar.SelectSection(Texts.Settings.SectionTiming());
            Press(Key.Enter);
            Type("25");

            Press(Key.O, ModifierKeys.Control);

            Assert.That(skins.AudioOffset.Value, Is.EqualTo(25));
            Assert.That(host.SettingsSidebarOpen, Is.False);
        }

        [Test]
        public void EscRevertsTheFieldThenClearsTheSearchThenClosesTheSidebar()
        {
            OpenSidebar();
            Type("audio offset");
            Assert.That(sidebar.EditNumber(Texts.Settings.MusicTimingShift()), Is.True);
            Type("25");

            Press(Key.Escape);
            Assert.That(sidebar.IsEditingNumber, Is.False);
            Assert.That(skins.AudioOffset.Value, Is.EqualTo(0));
            Assert.That(sidebar.Query, Is.EqualTo("audio offset"));
            Assert.That(host.SettingsSidebarOpen, Is.True);

            Press(Key.Escape);
            Assert.That(sidebar.Query, Is.Empty);
            Assert.That(host.SettingsSidebarOpen, Is.True);

            Press(Key.Escape);
            Assert.That(host.SettingsSidebarOpen, Is.False);
            Assert.That(host.Calls, Is.EqualTo(new[] { "CloseSettingsSidebar" }));
        }

        [Test]
        public void EscClosesAnOpenDropdownBeforeTheSidebar()
        {
            OpenSidebar();
            Press(Key.Enter);
            Assert.That(sidebar.HasOpenDropdown, Is.True);

            Press(Key.Escape);
            Assert.That(sidebar.HasOpenDropdown, Is.False);
            Assert.That(host.SettingsSidebarOpen, Is.True);

            Press(Key.Escape);
            Assert.That(host.SettingsSidebarOpen, Is.False);
        }

        [Test]
        public void APressOutsideAnOpenDropdownClosesTheListOnly()
        {
            OpenSidebar();
            Press(Key.Enter);
            Assert.That(sidebar.HasOpenDropdown, Is.True);

            bool used = stack.PointerDown(OutsidePanel, 5.0);

            Assert.That(used, Is.True);
            Assert.That(sidebar.HasOpenDropdown, Is.False);
            Assert.That(host.SettingsSidebarOpen, Is.True);
            Assert.That(host.Calls, Is.Empty);
        }

        [Test]
        public void TheOpenSettingsPageButtonClosesTheSidebarAndOpensThePageOnTheOpenSection()
        {
            OpenSidebar();
            sidebar.SelectSection(Texts.Settings.SectionSound());
            Press(Key.Tab);
            Assert.That(sidebar.FocusedControl, Is.EqualTo(SidebarFocus.OpenPage));

            Press(Key.Enter);

            Assert.That(host.Calls, Is.EqualTo(new[] { "OpenPageFromSidebar:Sound:", "CloseSettingsSidebar", "OpenSettings" }));
            Assert.That(host.SettingsSidebarOpen, Is.False);
            Assert.That(host.SettingsOpen, Is.True);
        }

        [Test]
        public void SpaceOnTheOpenSettingsPageButtonAddsNoSpaceToThePagesSearch()
        {
            OpenSidebar();
            Type("offset");
            Press(Key.Tab);
            Assert.That(sidebar.FocusedControl, Is.EqualTo(SidebarFocus.OpenPage));

            Press(Key.Space);
            Type(" ");

            Assert.That(host.SettingsOpen, Is.True);
            Assert.That(settings.Query, Is.EqualTo("offset"));
        }

        [Test]
        public void ASpaceTypedAfterThePageOpenedStillExtendsItsSearch()
        {
            OpenSidebar();
            Type("offset");
            Press(Key.Tab);
            Press(Key.Space);
            Type(" ");

            Type(" x");

            Assert.That(settings.Query, Is.EqualTo("offset x"));
        }

        [Test]
        public void SongSelectGetsItsKeysBackWhenTheSidebarCloses()
        {
            OpenSidebar();
            Press(Key.Escape);
            host.Calls.Clear();

            Press(Key.Down);
            Press(Key.F3);

            Assert.That(host.Calls, Is.EqualTo(new[] { "MoveSelection:1:False", "CycleSort" }));
        }

        [Test]
        public void TheFullPageStillOpensOverTheOtherScreens()
        {
            SetScreen(ScreenState.Results);

            Press(Key.O, ModifierKeys.Control);

            Assert.That(host.Calls, Is.EqualTo(new[] { "OpenSettings" }));
            Assert.That(host.SettingsSidebarOpen, Is.False);
        }

        // ---------------------------------------------------------------- the layers come and go with their state

        [Test]
        public void ALayerOpenedByOneKeyReceivesTheNextKeyOfTheSameTick()
        {
            SetScreen(ScreenState.Results);
            Press(Key.O, ModifierKeys.Control);
            Press(Key.Down);

            Assert.That(host.Calls, Is.EqualTo(new[] { "OpenSettings" }));
        }

        [Test]
        public void TheStackHoldsEachLayerOnce()
        {
            Assert.That(stack.Layers.Distinct().Count(), Is.EqualTo(stack.Layers.Count));
        }

        // ---------------------------------------------------------------- the colour picker and its undo toast

        private static string BackgroundRow => Texts.Settings.BackdropColour();

        private ActionToast? ShownToast() =>
            (ActionToast?)typeof(NotificationOverlay).GetMethod("FindActionToast", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(toasts, null);

        private void FocusBackgroundRow()
        {
            OpenSettings();
            settings.SelectSection(Texts.Settings.SectionMenuLook());
            for (int i = 0; i < 10 && settings.FocusedRow != BackgroundRow; i++) Press(Key.Down);
            Assert.That(settings.FocusedRow, Is.EqualTo(BackgroundRow));
        }

        // A point a quarter in from the square's top left: a colour that is neither black nor gray.
        private static Vector2 OnTheSquare(ColourPickerSnapshot look, float fraction = 0.25f)
        {
            var square = ColourPickerLayout.Square(look.Origin);
            return new Vector2(square.X + square.Width * fraction, square.Y + square.Height * fraction);
        }

        private void Click(Vector2 point)
        {
            stack.PointerDown(point, 0.0);
            stack.PointerUp(point, 30.0);
        }

        // Opens the page's picker with Enter, moves the colour by a click on its square and keeps it with Enter.
        private void ChangeBackgroundWithThePicker()
        {
            FocusBackgroundRow();
            Press(Key.Enter);
            Assert.That(settings.HasColourPicker, Is.True);
            Click(OnTheSquare(settings.ColourPickerLook!));
            Assert.That(skins.BackgroundColour.Value, Is.Not.EqualTo("#000000"));
            Press(Key.Enter);
            Assert.That(settings.HasColourPicker, Is.False);
        }

        [Test]
        public void AClickOnTheSwatchOpensThePickerAndAClickOnTheHexTypesInPlace()
        {
            OpenSettings();
            var row = FindSettingsRow(BackgroundRow);
            DrawSettingsHits(new[]
            {
                RowHit("Colour", 0, 0, new RectangleF(100f, 100f, 200f, 38f)),
                RowHit("ColourSwatch", 0, 0, new RectangleF(100f, 100f, 32f, 38f))
            }, new[] { row }, new RectangleF(0f, 0f, 1000f, 600f));

            Click(new Vector2(110f, 120f));
            Assert.That(settings.HasColourPicker, Is.True, "a click on the swatch opens the picker");
            Assert.That(settings.IsEditingColour, Is.False);

            settings.CloseColourPicker();
            Click(new Vector2(250f, 120f));
            Assert.That(settings.HasColourPicker, Is.False);
            Assert.That(settings.IsEditingColour, Is.True, "a click on the hex text types in place");
        }

        [Test]
        public void ThePickerOpensBesideTheControlOnTheSideWithMoreRoom()
        {
            OpenSettings();
            var row = FindSettingsRow(BackgroundRow);
            var anchor = new RectangleF(1500f, 400f, 200f, 38f);
            DrawSettingsHits(new[] { RowHit("Colour", 0, 0, anchor), RowHit("ColourSwatch", 0, 0, new RectangleF(1500f, 400f, 32f, 38f)) },
                new[] { row }, new RectangleF(0f, 0f, 1920f, 1000f));

            Click(new Vector2(1510f, 410f));

            Assert.That(settings.ColourPickerLook!.Origin.X + ColourPickerLayout.Width, Is.LessThan(anchor.X), "the page opens it on the left");
        }

        [Test]
        public void EnterOpensThePickerAndEscapeAfterADragRevertsAndClosesItWithoutAToast()
        {
            FocusBackgroundRow();
            Press(Key.Enter);
            var look = settings.ColourPickerLook!;
            // The button stays down: Esc comes in the middle of the drag.
            stack.PointerDown(OnTheSquare(look), 0.0);
            stack.PointerMove(OnTheSquare(look, 0.75f), 10.0);
            settings.ApplyPendingColour();
            Assert.That(skins.BackgroundColour.Value, Is.Not.EqualTo("#000000"));

            Press(Key.Escape);

            Assert.That(settings.HasColourPicker, Is.False);
            Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#000000"));
            Assert.That(ShownToast(), Is.Null);
            Assert.That(host.SettingsOpen, Is.True, "the Esc that closed the picker did not leave the page");
        }

        [Test]
        public void APressOutsideThePickerKeepsTheColourAndPostsTheToast()
        {
            FocusBackgroundRow();
            Press(Key.Enter);
            Click(OnTheSquare(settings.ColourPickerLook!));
            string kept = skins.BackgroundColour.Value;

            stack.PointerDown(new Vector2(5f, 5f), 0.0);

            Assert.That(settings.HasColourPicker, Is.False);
            Assert.That(skins.BackgroundColour.Value, Is.EqualTo(kept));
            Assert.That(ShownToast(), Is.Not.Null);
        }

        [Test]
        public void AKeptChangePostsTheUndoToastWithTheOldAndTheNewColour()
        {
            ChangeBackgroundWithThePicker();

            var toast = ShownToast()!;
            Assert.That(toast.Title, Is.EqualTo(Texts.Messages.ColourChanged()));
            Assert.That(toast.Description, Is.EqualTo(Texts.Messages.ColourChangeDetail(BackgroundRow, "#000000", skins.BackgroundColour.Value)));
            Assert.That(toast.ButtonLabel, Is.EqualTo(Texts.Common.TakeBackChange()));
            Assert.That(toast.KeyHint, Is.EqualTo("Ctrl+Z"));
        }

        [Test]
        public void KeepingTheOpeningColourPostsNoToast()
        {
            FocusBackgroundRow();
            Press(Key.Enter);

            Press(Key.Enter);

            Assert.That(settings.HasColourPicker, Is.False);
            Assert.That(ShownToast(), Is.Null);
        }

        [Test]
        public void ControlZOnThePagePutsTheOldColourBackWhileTheToastShowsAndDoesNothingAfter()
        {
            ChangeBackgroundWithThePicker();

            Assert.That(Press(Key.Z, ModifierKeys.Control), Is.True);
            Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#000000"));
            Assert.That(ShownToast(), Is.Null);

            skins.BackgroundColour.Value = "#336699";
            Assert.That(Press(Key.Z, ModifierKeys.Control), Is.False, "no toast: nothing to take back");
            Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#336699"));
        }

        [Test]
        public void TheToastsUndoPutsTheColourBackOnlyWhileTheRowStillShowsTheKeptColour()
        {
            ChangeBackgroundWithThePicker();
            skins.BackgroundColour.Value = "#123456";

            Assert.That(toasts.InvokeAction(), Is.True);

            Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#123456"), "a colour set since is not overwritten");
            Assert.That(ShownToast(), Is.Null);
        }

        [Test]
        public void TheToastsButtonUndoesAPickerSession()
        {
            ChangeBackgroundWithThePicker();

            Assert.That(toasts.InvokeAction(), Is.True);

            Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#000000"));
        }

        [Test]
        public void OpeningAPickerDismissesTheUndoToast()
        {
            ChangeBackgroundWithThePicker();
            Assert.That(ShownToast(), Is.Not.Null);

            Press(Key.Enter);

            Assert.That(settings.HasColourPicker, Is.True);
            Assert.That(ShownToast(), Is.Null);
        }

        [Test]
        public void ControlZAndControlYAreSwallowedWhileThePickerIsOpen()
        {
            ChangeBackgroundWithThePicker();
            Press(Key.Enter);
            Click(OnTheSquare(settings.ColourPickerLook!, 0.5f));
            string shown = skins.BackgroundColour.Value;

            Assert.That(Press(Key.Z, ModifierKeys.Control), Is.True);
            Assert.That(Press(Key.Y, ModifierKeys.Control), Is.True);
            Assert.That(Press(Key.Z, ModifierKeys.Control | ModifierKeys.Shift), Is.True);

            Assert.That(settings.HasColourPicker, Is.True);
            Assert.That(skins.BackgroundColour.Value, Is.EqualTo(shown));
        }

        [Test]
        public void TheChannelModeIsSavedWhenChangedAndRestoredWhenAPickerOpens()
        {
            FocusBackgroundRow();
            Press(Key.Enter);
            Assert.That(settings.ColourPickerLook!.Mode, Is.EqualTo(ColourPickerMode.Rgb));

            // Hex has the focus: Tab goes to the mode dropdown, Enter opens its list, two Downs reach HSB and Enter picks it.
            Press(Key.Tab);
            Press(Key.Enter);
            Press(Key.Down);
            Press(Key.Down);
            Press(Key.Enter);
            Assert.That(skins.ColourPickerMode.Value, Is.EqualTo(ColourPickerMode.Hsb));

            Press(Key.Escape);
            Assert.That(settings.HasColourPicker, Is.False);
            Press(Key.Enter);
            Assert.That(settings.ColourPickerLook!.Mode, Is.EqualTo(ColourPickerMode.Hsb));
        }

        [Test]
        public void AHexTypedInPlaceAndKeptPostsTheToastButOneThatIsCancelledDoesNot()
        {
            FocusBackgroundRow();
            settings.EditColour(BackgroundRow);
            Type("#FF0000");
            Press(Key.Escape);
            Assert.That(ShownToast(), Is.Null);

            settings.EditColour(BackgroundRow);
            Type("#FF0000");
            Press(Key.Enter);

            Assert.That(ShownToast()!.Description, Is.EqualTo(Texts.Messages.ColourChangeDetail(BackgroundRow, "#000000", "#FF0000")));
            Assert.That(Press(Key.Z, ModifierKeys.Control), Is.True);
            Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#000000"));
        }

        [Test]
        public void TheWindowLosingFocusEndsADragInThePicker()
        {
            FocusBackgroundRow();
            Press(Key.Enter);
            var look = settings.ColourPickerLook!;
            stack.PointerDown(OnTheSquare(look), 0.0);
            string pressed = skins.BackgroundColour.Value;

            stack.PointerMove(OnTheSquare(look, 0.75f), 10.0);
            settings.ApplyPendingColour();
            Assert.That(skins.BackgroundColour.Value, Is.Not.EqualTo(pressed), "the drag follows the pointer");
            pressed = skins.BackgroundColour.Value;

            settings.CancelPointer();
            stack.PointerMove(OnTheSquare(look, 0.5f), 20.0);
            settings.ApplyPendingColour();

            Assert.That(skins.BackgroundColour.Value, Is.EqualTo(pressed), "the button's release never arrived, and the drag is over");
        }

        [Test]
        public void TheSidebarsPickerOpensToTheRightOfThePanel()
        {
            OpenSidebar();
            sidebar.SelectSection(Texts.Settings.SectionMenuLook());
            var row = typeof(SettingsSidebar).GetMethod("FindRow", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(sidebar, new object[] { BackgroundRow })!;
            var control = new RectangleF(480f, 400f, 200f, 38f);
            SetDrawn(sidebar, Typed(KitType("RowHit"), new[] { RowHit("Colour", 0, 0, control), RowHit("ColourSwatch", 0, 0, new RectangleF(480f, 400f, 32f, 38f)) }),
                Typed(GameAssembly.GetType("OpenRT.UI.Screens.SettingRow", true)!, new[] { row }),
                new RectangleF(24f, 24f, 680f, 1000f), default(RectangleF), default(RectangleF), new RectangleF(24f, 150f, 680f, 800f));

            Click(new Vector2(490f, 410f));

            Assert.That(sidebar.HasColourPicker, Is.True);
            Assert.That(sidebar.ColourPickerLook!.Origin.X, Is.GreaterThan(control.Right));
        }

        [Test]
        public void ControlZOnTheSidebarTakesBackAKeptColourWhileTheToastShows()
        {
            OpenSidebar();
            sidebar.SelectSection(Texts.Settings.SectionMenuLook());
            Assert.That(sidebar.OpenColourPicker(BackgroundRow, editHex: true), Is.True);
            Type("FF0000");
            Press(Key.Enter);
            Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#FF0000"));
            Assert.That(ShownToast(), Is.Not.Null);

            Assert.That(Press(Key.Z, ModifierKeys.Control), Is.True);

            Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#000000"));
            Assert.That(Press(Key.Z, ModifierKeys.Control), Is.False);
        }

        [Test]
        public void EscapeInTheSidebarsPickerRevertsItWithoutClosingTheSidebar()
        {
            OpenSidebar();
            sidebar.SelectSection(Texts.Settings.SectionMenuLook());
            sidebar.OpenColourPicker(BackgroundRow);
            Click(OnTheSquare(sidebar.ColourPickerLook!));
            Assert.That(skins.BackgroundColour.Value, Is.Not.EqualTo("#000000"));

            Press(Key.Escape);

            Assert.That(sidebar.HasColourPicker, Is.False);
            Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#000000"));
            Assert.That(host.SettingsSidebarOpen, Is.True);
        }

        [Test]
        public void EveryColourPickerLayerSitsAboveItsScreensLayersAndTheToastLayerIsOnTop()
        {
            var layers = stack.Layers.ToList();
            int IndexOf<T>() where T : InputLayer => layers.FindIndex(l => l is T);

            Assert.That(IndexOf<SettingsColourPickerInputLayer>(), Is.GreaterThan(IndexOf<SettingsKeyCaptureInputLayer>()));
            Assert.That(IndexOf<SettingsSidebarColourPickerInputLayer>(), Is.GreaterThan(IndexOf<SettingsSidebarKeyCaptureInputLayer>()));
            Assert.That(IndexOf<SkinEditorColourPickerInputLayer>(), Is.GreaterThan(IndexOf<SkinEditorDialogInputLayer>()));
            Assert.That(layers[^1], Is.TypeOf<UndoToastInputLayer>());
            Assert.That(IndexOf<UndoToastInputLayer>(), Is.GreaterThan(IndexOf<VolumeControlInputLayer>()));
            Assert.That(IndexOf<NoticeToastInputLayer>(), Is.GreaterThan(IndexOf<VolumeControlInputLayer>()));
        }

        // ---------------------------------------------------------------- the notice toast

        private void PostNotice(Action open, Action dismiss) => toasts.PostNotice(new NoticeToast
        {
            ButtonLabel = "Open",
            KeyHint = "Ctrl+U",
            OnAction = open,
            DismissLabel = "Dismiss",
            DismissKeyHint = "Ctrl+D",
            OnDismiss = dismiss
        });

        [Test]
        public void OverSongSelectTheNoticeTakesItsKeysAndLeavesEverythingElse()
        {
            int opened = 0, dismissed = 0;
            PostNotice(() => opened++, () => dismissed++);

            Press(Key.Down);
            stack.Text('a');
            Assert.That(host.Calls, Has.Some.StartsWith("MoveSelection"));
            Assert.That(host.Search, Is.EqualTo("a"));

            Press(Key.U, ModifierKeys.Control);
            Assert.That((opened, dismissed), Is.EqualTo((1, 0)));
            PostNotice(() => opened++, () => dismissed++);
            Press(Key.D, ModifierKeys.Control);
            Assert.That((opened, dismissed, toasts.HasNotice), Is.EqualTo((1, 1, false)));
        }

        [Test]
        public void TheNoticesButtonsTakeTheMouseAndTheSongListTheRest()
        {
            int opened = 0, dismissed = 0;
            var rects = new NoticeToastRects(new RectangleF(1100f, 900f, 800f, 100f),
                new RectangleF(1450f, 920f, 120f, 38f), new RectangleF(1700f, 920f, 120f, 38f));
            PostNotice(() => opened++, () => dismissed++);
            toasts.NoticeRects = rects;

            stack.PointerDown(new Vector2(500f, 500f), 1.0);
            Assert.That(host.Calls, Is.EqualTo(new[] { "PressSongSelect:1" }));

            Click(new Vector2(1500f, 930f));
            PostNotice(() => opened++, () => dismissed++);
            toasts.NoticeRects = rects;
            Click(new Vector2(1750f, 930f));

            Assert.That((opened, dismissed), Is.EqualTo((1, 1)));
            Assert.That(host.Calls.Where(c => c.StartsWith("PressSongSelect")), Has.Exactly(1).Items);
        }

        // ---------------------------------------------------------------- the colour picker in the skin editor

        [Test]
        public void AnEditorPickerSessionIsOneUndoStepWhateverItChanged()
        {
            OpenSkinEditor();
            string original = KeyColourHex();
            Press(Key.Enter);
            Assert.That(editor.HasColourPicker, Is.True);
            Type("#FF0000");
            Click(OnTheSquare(editor.ColourPickerLook!));
            string kept = KeyColourHex();
            Assert.That(kept, Is.Not.EqualTo(original));
            Assert.That(kept, Is.Not.EqualTo("#FF0000"));
            Press(Key.Enter);
            Assert.That(editor.HasColourPicker, Is.False);

            Press(Key.Z, ModifierKeys.Control);
            Assert.That(KeyColourHex(), Is.EqualTo(original), "one Ctrl+Z takes back the whole session");

            Press(Key.Y, ModifierKeys.Control);
            Assert.That(KeyColourHex(), Is.EqualTo(kept));
        }

        [Test]
        public void TheEditorsToastUndoTakesTheSessionsStepBackOnlyWhileItIsOnTop()
        {
            OpenSkinEditor();
            string original = KeyColourHex();
            Press(Key.Enter);
            Type("#FF0000");
            Press(Key.Enter);
            Assert.That(ShownToast()!.Description, Is.EqualTo(Texts.Messages.ColourChangeDetail("Key color", original, "#FF0000")));

            Assert.That(toasts.InvokeAction(), Is.True);
            Assert.That(KeyColourHex(), Is.EqualTo(original));

            // A later edit sits on top of the next session's step, so the toast of that session undoes nothing.
            Press(Key.Enter);
            Type("#00FF00");
            Press(Key.Enter);
            Press(Key.Down);
            Press(Key.Left);
            Assert.That(ShownToast(), Is.Not.Null);

            Assert.That(toasts.InvokeAction(), Is.True);
            Assert.That(KeyColourHex(), Is.EqualTo("#00FF00"), "the step on top is not the session's");
        }

        [Test]
        public void ControlZInTheEditorKeepsItsHistoryMeaningAndDismissesTheToast()
        {
            OpenSkinEditor();
            string original = KeyColourHex();
            Press(Key.Enter);
            Type("#FF0000");
            Press(Key.Enter);
            Assert.That(ShownToast(), Is.Not.Null);

            Press(Key.Z, ModifierKeys.Control);

            Assert.That(KeyColourHex(), Is.EqualTo(original));
            Assert.That(ShownToast(), Is.Null);
        }

        [Test]
        public void AnEditorPickerThatIsRevertedLeavesNoStepInTheHistory()
        {
            OpenSkinEditor();
            string original = KeyColourHex();
            Type("#00FF00");
            Press(Key.Enter);
            Press(Key.Enter);
            Click(OnTheSquare(editor.ColourPickerLook!));
            Press(Key.Escape);
            Assert.That(editor.HasColourPicker, Is.False);
            Assert.That(KeyColourHex(), Is.EqualTo("#00FF00"));
            Assert.That(ShownToast(), Is.Null);

            Press(Key.Z, ModifierKeys.Control);

            Assert.That(KeyColourHex(), Is.EqualTo(original), "the one step is the typed colour; the reverted session made none");
        }

        [Test]
        public void ControlZAndControlYAreSwallowedByTheEditorsOpenPicker()
        {
            OpenSkinEditor();
            string original = KeyColourHex();
            Press(Key.Enter);
            Click(OnTheSquare(editor.ColourPickerLook!));
            string shown = KeyColourHex();
            Assert.That(shown, Is.Not.EqualTo(original));

            Assert.That(Press(Key.Z, ModifierKeys.Control), Is.True);
            Assert.That(Press(Key.Y, ModifierKeys.Control), Is.True);
            Assert.That(Press(Key.Z, ModifierKeys.Control | ModifierKeys.Shift), Is.True);

            Assert.That(editor.HasColourPicker, Is.True);
            Assert.That(KeyColourHex(), Is.EqualTo(shown));
        }

        [Test]
        public void AHexTypedInPlaceInTheEditorIsOneStepAndPostsTheToast()
        {
            OpenSkinEditor();
            string original = KeyColourHex();
            Type("#FF0000");
            Press(Key.BackSpace);
            Type("1");
            Press(Key.Enter);
            Assert.That(KeyColourHex(), Is.EqualTo("#FF0001"));
            Assert.That(ShownToast()!.Description, Is.EqualTo(Texts.Messages.ColourChangeDetail("Key color", original, "#FF0001")));

            Press(Key.Z, ModifierKeys.Control);

            Assert.That(KeyColourHex(), Is.EqualTo(original), "both applied colours were one step");
        }

        [Test]
        public void TheEditorsPickerOpensWithEnterOnTheSnapColoursRowForTheChosenSwatch()
        {
            FocusSnapColoursRow();
            Press(Key.Right);
            string chosen = skins.SnapColours.Value["2"];

            Press(Key.Enter);

            Assert.That(editor.HasColourPicker, Is.True);
            Assert.That(HexColour.Format(editor.ColourPickerLook!.Original), Is.EqualTo(chosen).IgnoreCase);

            Type("#00FF00");
            Press(Key.Enter);

            // The toast names the chosen division as its swatch shows it, and the colours as the snap table writes them.
            Assert.That(ShownToast()!.Description, Is.EqualTo(Texts.Messages.ColourChangeDetail("Snap colors 1/2", chosen.ToLowerInvariant(), "#00ff00")));
        }

        // The snap colours are off until the switch above the row is on: the focus goes to Texts.Skins.BeatColouringSwitch(), Enter turns it on, and
        // the focus goes on to the "Snap colors" row.
        private void FocusSnapColoursRow()
        {
            OpenSkinEditor();
            editor.SelectPage(Texts.Skins.NoteColouringPage());
            for (int i = 0; i < 12 && editor.FocusedControl != Texts.Skins.BeatColouringSwitch(); i++) Press(Key.Down);
            Assert.That(editor.FocusedControl, Is.EqualTo(Texts.Skins.BeatColouringSwitch()));
            Press(Key.Enter);
            for (int i = 0; i < 12 && editor.FocusedControl != Texts.Skins.BeatColourList(); i++) Press(Key.Down);
            Assert.That(editor.FocusedControl, Is.EqualTo(Texts.Skins.BeatColourList()));
        }

        [Test]
        public void AClickOnAnotherSnapSwatchWhileAHexIsTypedKeepsTheTypedColourOnTheFirstSwatchAndOpensTheSecond()
        {
            FocusSnapColoursRow();
            string second = skins.SnapColours.Value["2"];
            Type("#00FF00");
            Assert.That(editor.IsEditingHex, Is.True);

            // A frame that offers the row's two first swatches; the typed hex belongs to the first.
            var hits = Activator.CreateInstance(GameAssembly.GetType("OpenRT.UI.Kit.EditorHits", true)!)!;
            var rows = (System.Collections.IList)hits.GetType().GetProperty("Rows")!.GetValue(hits)!;
            rows.Add(RowHit("Swatch", 0, 0, new RectangleF(100f, 100f, 60f, 100f)));
            rows.Add(RowHit("Swatch", 0, 1, new RectangleF(200f, 100f, 60f, 100f)));
            SetDrawn(editor, hits, Typed(GameAssembly.GetType("OpenRT.UI.Screens.SettingRow", true)!, new[] { FindEditorRow(Texts.Skins.BeatColourList()) }),
                Enum.Parse(GameAssembly.GetType("OpenRT.UI.Kit.EditorPage", true)!, "ExtraNoteColoring"));

            stack.PointerDown(new Vector2(230f, 150f), 0.0);

            Assert.That(editor.HasColourPicker, Is.True);
            Assert.That(HexColour.Format(editor.ColourPickerLook!.Original), Is.EqualTo(second).IgnoreCase, "the picker opens on the swatch clicked");
            editor.CloseColourPicker();
            // The editor writes the skin's own table; the player's setting is not it.
            var table = skins.CurrentSkin.Value.SnapColors!;
            Assert.That(table["1"], Is.EqualTo("#00ff00").IgnoreCase, "the typed colour stays on the first swatch");
            Assert.That(table["2"], Is.EqualTo(second).IgnoreCase, "the second swatch was not written");
        }

        private object FindEditorRow(string label) =>
            typeof(SkinEditorScreen).GetMethod("FindRow", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(editor, new object[] { label })!;

        [Test]
        public void TheToastsUndoStillRestoresTheOldColourWhenThePageHasTheHexOpenInPlace()
        {
            FocusBackgroundRow();
            Press(Key.Enter);
            Type("FF0000");
            Press(Key.Enter);
            Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#FF0000"));
            settings.EditColour(BackgroundRow);

            Assert.That(toasts.InvokeAction(), Is.True);
            Press(Key.Enter);

            Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#000000"), "the field that was still open did not write the new colour back");
        }

        [Test]
        public void TheToastsUndoStillRestoresTheOldColourWhenTheSidebarHasTheHexOpenInPlace()
        {
            OpenSidebar();
            sidebar.SelectSection(Texts.Settings.SectionMenuLook());
            sidebar.OpenColourPicker(BackgroundRow, editHex: true);
            Type("FF0000");
            Press(Key.Enter);
            Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#FF0000"));
            sidebar.EditColour(BackgroundRow);

            Assert.That(toasts.InvokeAction(), Is.True);
            Press(Key.Escape);

            Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#000000"));
        }

        [Test]
        public void ManyPointerMovesBetweenTwoUpdatesChangeThePickersColourOnce()
        {
            FocusBackgroundRow();
            Press(Key.Enter);
            var look = settings.ColourPickerLook!;
            stack.PointerDown(OnTheSquare(look, 0.1f), 0.0);
            int changes = 0;
            skins.BackgroundColour.ValueChanged += _ => changes++;

            for (int i = 1; i <= 20; i++) stack.PointerMove(OnTheSquare(look, 0.1f + 0.04f * i), i);
            Assert.That(changes, Is.EqualTo(0), "the moves wait for the update");

            settings.ApplyPendingColour();
            settings.ApplyPendingColour();
            Assert.That(changes, Is.EqualTo(1));

            // Esc in the middle of the drag puts the opening colour back at once, without waiting for an update.
            Press(Key.Escape);
            Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#000000"));
        }

        [Test]
        public void TheEditorsPickerLeavesTheSkinAloneUntilTheUpdateWhileTheColourIsDragged()
        {
            OpenSkinEditor();
            string original = KeyColourHex();
            Press(Key.Enter);
            var look = editor.ColourPickerLook!;
            stack.PointerDown(OnTheSquare(look, 0.1f), 0.0);
            string pressed = KeyColourHex();

            for (int i = 1; i <= 20; i++) stack.PointerMove(OnTheSquare(look, 0.1f + 0.04f * i), i);
            Assert.That(KeyColourHex(), Is.EqualTo(pressed), "the moves wait for the update");

            editor.ApplyPendingColour();
            Assert.That(KeyColourHex(), Is.Not.EqualTo(pressed));
            Assert.That(KeyColourHex(), Is.Not.EqualTo(original));
        }

        [Test]
        public void ControlTabAndControlShiftTabCycleSongSelectKeymodeTabsWhenAvailable()
        {
            host.CanCycleKeymode = true;

            Assert.That(Press(Key.Tab, ModifierKeys.Control), Is.True);
            Assert.That(Press(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift), Is.True);

            Assert.That(host.Calls, Is.EqualTo(new[] { "CycleSongSelectKeymode:1", "CycleSongSelectKeymode:-1" }));
        }

        [Test]
        public void ControlTabAndControlShiftTabCycleResultsRulesetPreviewWhenAvailable()
        {
            SetScreen(ScreenState.Results);
            host.CanCycleResultsRuleset = true;

            Assert.That(Press(Key.Tab, ModifierKeys.Control), Is.True);
            Assert.That(Press(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift), Is.True);

            Assert.That(host.Calls, Is.EqualTo(new[] { "CycleResultsRuleset:1", "CycleResultsRuleset:-1" }));
        }

        [Test]
        public void SongSelectRulesetMenuConsumesNavigationAndSuppressesSearchText()
        {
            host.IsSongSelectRulesetMenuOpen = true;

            Assert.That(Press(Key.Down), Is.True);
            Type("abc");
            Assert.That(Press(Key.Escape), Is.True);

            Assert.That(host.Search, Is.Empty);
            Assert.That(host.IsSongSelectRulesetMenuOpen, Is.False);
            Assert.That(host.Calls, Is.EqualTo(new[] { "RulesetMenuKey:Down", "RulesetMenuKey:Escape" }));
        }

        [Test]
        public void SongSelectScoringPopoverConsumesEnterAndDoesNotLaunchSelectedChart()
        {
            host.IsSongSelectRulesetMenuOpen = true;

            Assert.That(Press(Key.Enter), Is.True);
            Assert.That(Press(Key.Space), Is.True);

            Assert.That(host.Calls, Does.Not.Contain("ConfirmSelection"));
            Assert.That(host.Calls, Is.EqualTo(new[] { "RulesetMenuKey:Enter", "RulesetMenuKey:Space" }));
        }

        [Test]
        public void LeftAndRightMoveSongSelectTopControlWhenFocused()
        {
            host.CanMoveTopControl = true;

            Assert.That(Press(Key.Right), Is.True);
            Assert.That(Press(Key.Left), Is.True);

            Assert.That(host.Calls, Is.EqualTo(new[] { "MoveSongSelectTopControl:1", "MoveSongSelectTopControl:-1" }));
        }

        [Test]
        public void RulesetManagerOverlayIsModalAndEscapeClosesDeleteDialogBeforeManager()
        {
            var lib = new RulesetLibrary(dir);
            var custom = lib.Clone(RulesetLibrary.IdVsrgContinuousJ4, "Routing Custom");
            var compare = new RulesetCompareScreen(lib, () => host.Calls.Add("CloseCompare"));
            var rulesetEd = new RulesetEditorScreen(new RulesetEditorEnvironment(lib, skins.ColourPickerMode, toasts), () => host.Calls.Add("CloseRulesetEditor"));
            var manager = new RulesetManagerScreen(new RulesetManagerEnvironment(
                lib, () => GameMode.Vsrg, _ => RulesetLibrary.IdVsrgContinuousJ4, (_, _) => { }, () => false, (_, _) => { }),
                () => host.Calls.Add("CloseManager"));
            var fullStack = GameInputLayout.Create(host, settings, sidebar, modSelect, visibility, toasts, () => new Vector2(1920f, 1080f),
                manager, compare, rulesetEd);

            manager.Open(RulesetModeFilter.All);
            Assert.That(manager.SelectById(custom.Id), Is.True);

            // Text and song-select keys stay inside the modal manager instead of leaking into search.
            fullStack.Text('a');
            Assert.That(host.Search, Is.Empty);
            Assert.That(manager.SearchQuery, Is.EqualTo("a"), "it is the manager's filter that takes it");
            Assert.That(fullStack.KeyDown(new TimestampedKeyEvent(Key.Escape, true, ModifierKeys.None, 0.0)), Is.True);
            Assert.That((manager.IsOpen, manager.SearchQuery), Is.EqualTo((true, "")));

            // Delete confirmation dialog closes on first Esc, leaving the manager open until the second Esc.
            Assert.That(manager.RequestDeleteSelected(), Is.True);
            Assert.That(manager.HasDialog, Is.True);
            Assert.That(fullStack.KeyDown(new TimestampedKeyEvent(Key.Escape, true, ModifierKeys.None, 0.0)), Is.True);
            Assert.That(manager.HasDialog, Is.False);
            Assert.That(manager.IsOpen, Is.True);

            Assert.That(fullStack.KeyDown(new TimestampedKeyEvent(Key.Escape, true, ModifierKeys.None, 10.0)), Is.True);
            Assert.That(manager.IsOpen, Is.False);
            Assert.That(host.Calls, Does.Contain("CloseManager"));
        }

        [Test]
        public void AHeldKeyCancelsOneDownloadAndChangesTheTabOnce()
        {
            using var maps = new GetMapsWorld();
            var hold = new System.Threading.Tasks.TaskCompletionSource();
            maps.World.Server.Hold = (0, hold.Task);
            var listed = Enumerable.Range(1, 5).Select(i => DownloadWorld.RhythmTyper(i, mapsetId: "set-" + i)).ToArray();
            maps.OpenWith(listed);
            foreach (var map in listed) maps.World.Service.Downloads.Add(maps.World.Listed(map));
            maps.Until(() => maps.Model.Queue.Count == 5, "the downloads");
            var stack = GameInputLayout.Create(host, settings, sidebar, modSelect, visibility, maps: maps.Screen);
            void Hold(Key key, ModifierKeys modifiers)
            {
                for (int i = 0; i < 6; i++)
                {
                    Assert.That(stack.KeyDown(new TimestampedKeyEvent(key, true, modifiers, i * 30.0, repeat: i > 0)), Is.True);
                    maps.Step();
                }
            }

            Hold(Key.J, ModifierKeys.Control);
            Assert.That((maps.Model.Side, maps.Model.Focus), Is.EqualTo((GetMapsSide.Downloads, (GetMapsFocus?)GetMapsFocus.Queue)));
            Hold(Key.Delete, ModifierKeys.None);

            Assert.That(maps.World.Service.Downloads.Items.Select(i => i.Number), Is.EqualTo(new long[] { 2, 3, 4, 5 }));
            hold.SetResult();
        }

        [Test]
        public void RulesetCompareAndEditorSitAboveManagerWhileRootVolumeRemainsReachable()
        {
            var lib = new RulesetLibrary(dir);
            var custom = lib.Clone(RulesetLibrary.IdVsrgContinuousJ4, "Layered Custom");
            var compare = new RulesetCompareScreen(lib, () => host.Calls.Add("CloseCompare"));
            var rulesetEd = new RulesetEditorScreen(new RulesetEditorEnvironment(lib, skins.ColourPickerMode, toasts), () => host.Calls.Add("CloseRulesetEditor"));
            var manager = new RulesetManagerScreen(new RulesetManagerEnvironment(
                lib, () => GameMode.Vsrg, _ => RulesetLibrary.IdVsrgContinuousJ4, (_, _) => { }, () => false, (_, _) => { }),
                () => host.Calls.Add("CloseManager"));
            var fullStack = GameInputLayout.Create(host, settings, sidebar, modSelect, visibility, toasts, () => new Vector2(1920f, 1080f),
                manager, compare, rulesetEd);

            manager.Open(RulesetModeFilter.All);
            compare.Open(RulesetLibrary.IdVsrgContinuousJ4, RulesetLibrary.IdVsrgTimedOd9);
            rulesetEd.Open(custom.Id);

            // Root Alt+Up volume shortcut stays active above the modal ruleset editor.
            Assert.That(fullStack.KeyDown(new TimestampedKeyEvent(Key.Up, true, ModifierKeys.Alt, 0.0)), Is.True);
            Assert.That(host.Volume.Visible, Is.True);

            // Dirty editor opens its discard dialog on first Esc and dismisses that dialog on second Esc.
            rulesetEd.SetName("Edited Name");
            Assert.That(fullStack.KeyDown(new TimestampedKeyEvent(Key.Escape, true, ModifierKeys.None, 10.0)), Is.True);
            Assert.That(rulesetEd.HasDialog, Is.True);
            Assert.That(fullStack.KeyDown(new TimestampedKeyEvent(Key.Escape, true, ModifierKeys.None, 20.0)), Is.True);
            Assert.That(rulesetEd.HasDialog, Is.False);
            Assert.That(rulesetEd.IsOpen, Is.True);

            // Reverting lets Esc close Editor -> Compare -> Manager in strict top-to-bottom order.
            rulesetEd.Revert();
            Assert.That(fullStack.KeyDown(new TimestampedKeyEvent(Key.Escape, true, ModifierKeys.None, 30.0)), Is.True);
            Assert.That(rulesetEd.IsOpen, Is.False);
            Assert.That(compare.IsOpen, Is.True);
            Assert.That(manager.IsOpen, Is.True);

            Assert.That(fullStack.KeyDown(new TimestampedKeyEvent(Key.Escape, true, ModifierKeys.None, 40.0)), Is.True);
            Assert.That(compare.IsOpen, Is.False);
            Assert.That(manager.IsOpen, Is.True);

            Assert.That(fullStack.KeyDown(new TimestampedKeyEvent(Key.Escape, true, ModifierKeys.None, 50.0)), Is.True);
            Assert.That(manager.IsOpen, Is.False);
        }

        [Test]
        public void SongSelectSpeedShortcutsStepWithPlainShiftCtrlKeypadAndDropTypedCharacters()
        {
            void Strike(Key key, ModifierKeys modifiers, char? text, double stampMs, bool repeat = false)
            {
                host.TextGuard.KeyPressed(key, modifiers, stampMs, repeat);
                Assert.That(stack.KeyDown(new TimestampedKeyEvent(key, true, modifiers, stampMs, repeat)), Is.True);
                if (text is char ch && !host.TextGuard.TakesCharacter(stampMs, repeat))
                    stack.Text(ch);
            }

            Strike(Key.Minus, ModifierKeys.None, '-', 1000.0);
            Strike(Key.Plus, ModifierKeys.None, '=', 1200.0);
            Strike(Key.KeypadSubtract, ModifierKeys.None, '-', 1400.0);
            Strike(Key.KeypadAdd, ModifierKeys.None, '+', 1600.0);
            Strike(Key.Minus, ModifierKeys.Shift, '_', 1800.0);
            Strike(Key.Plus, ModifierKeys.Shift, '+', 2000.0);
            Strike(Key.Plus, ModifierKeys.None, '=', 2030.0, repeat: true);
            Strike(Key.Number0, ModifierKeys.Control, null, 2200.0);
            Strike(Key.Keypad0, ModifierKeys.Control, null, 2400.0);

            Assert.That(host.Search, Is.Empty, "speed shortcut characters never leak into the search query");
            Assert.That(host.Calls, Is.EqualTo(new[]
            {
                "StepSpeed:-1", "StepSpeed:1", "StepSpeed:-1", "StepSpeed:1",
                "StepSpeed:-2", "StepSpeed:2", "StepSpeed:1",
                "ResetSpeed", "ResetSpeed"
            }));
        }

        [Test]
        public void SongSelectMinusAndEqualsChordWithinFiftyMillisecondsResetsSpeed()
        {
            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.Minus, true, ModifierKeys.None, 1000.0)), Is.True);
            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.None, 1040.0)), Is.True);
            // Outside the 50 ms chord window, both keys step normally.
            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.Minus, true, ModifierKeys.None, 1200.0)), Is.True);
            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.None, 1260.0)), Is.True);

            Assert.That(host.Calls, Is.EqualTo(new[]
            {
                "StepSpeed:-1", "ResetSpeed", "StepSpeed:-1", "StepSpeed:1"
            }));
        }

        [Test]
        public void SongSelectSearchSafetyKeepsPlainMinusAndEqualsAsSearchTextWhileCtrlStillStepsSpeed()
        {
            // Type "stars>=5" with non-empty search: plain '=' and '-' stay search text.
            stack.Text('s');
            stack.Text('t');
            stack.Text('a');
            stack.Text('r');
            stack.Text('s');
            stack.Text('>');
            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.None, 1000.0)), Is.False);
            stack.Text('=');
            stack.Text('5');
            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.Minus, true, ModifierKeys.None, 1200.0)), Is.False);
            stack.Text('-');
            stack.Text('1');

            Assert.That(host.Search, Is.EqualTo("stars>=5-1"));
            Assert.That(host.Calls.Where(c => c.StartsWith("StepSpeed") || c == "ResetSpeed"), Is.Empty);

            // Ctrl+- / Ctrl+= / Ctrl+Shift+= / Ctrl+0 still control speed while search is non-empty.
            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.Minus, true, ModifierKeys.Control, 1400.0)), Is.True);
            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.Control | ModifierKeys.Shift, 1600.0)), Is.True);
            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.Number0, true, ModifierKeys.Control, 1800.0)), Is.True);

            Assert.That(host.Search, Is.EqualTo("stars>=5-1"), "Ctrl speed shortcuts never alter search text");
            Assert.That(host.Calls.Where(c => c.StartsWith("StepSpeed") || c == "ResetSpeed").ToArray(), Is.EqualTo(new[]
            {
                "StepSpeed:-1", "StepSpeed:2", "ResetSpeed"
            }));
        }

        [Test]
        public void SongSelectLayoutShiftedTextCharactersStepSpeedOnlyWhenSearchIsEmpty()
        {
            Assert.That(stack.Text('-'), Is.True);
            Assert.That(stack.Text('_'), Is.True);
            Assert.That(stack.Text('='), Is.True);
            Assert.That(stack.Text('+'), Is.True);
            Assert.That(host.Search, Is.Empty);
            Assert.That(host.Calls, Is.EqualTo(new[]
            {
                "StepSpeed:-1", "StepSpeed:-2", "StepSpeed:1", "StepSpeed:1"
            }));
        }

        [Test]
        public void SongSelectSpeedWheelConsumesEventWithoutScrollingList()
        {
            Assert.That(stack.Wheel(1f, host.SpeedChipPoint, ModifierKeys.None), Is.True);
            Assert.That(stack.Wheel(-1f, host.SpeedChipPoint, ModifierKeys.Shift), Is.True);
            Assert.That(stack.Wheel(1f, new Vector2(1200f, 500f), ModifierKeys.None), Is.True);

            Assert.That(host.Calls, Is.EqualTo(new[]
            {
                "SpeedWheel:1:None", "SpeedWheel:-1:Shift", "ScrollSongList:1"
            }));
        }

        [TestCase("mods")]
        [TestCase("settings")]
        [TestCase("sidebar")]
        [TestCase("skin-editor")]
        [TestCase("rulesets")]
        [TestCase("pause")]
        public void SpeedShortcutsAreNotInterceptedWhileModalsOrOverlaysAreOpen(string overlay)
        {
            var lib = new RulesetLibrary(dir);
            var compare = new RulesetCompareScreen(lib, () => { });
            var rulesetEd = new RulesetEditorScreen(new RulesetEditorEnvironment(lib, skins.ColourPickerMode, toasts), () => { });
            var manager = new RulesetManagerScreen(new RulesetManagerEnvironment(
                lib, () => GameMode.Vsrg, _ => RulesetLibrary.IdVsrgContinuousJ4, (_, _) => { }, () => false, (_, _) => { }), () => { });
            var fullStack = GameInputLayout.Create(host, settings, sidebar, modSelect, visibility, toasts, () => new Vector2(1920f, 1080f),
                manager, compare, rulesetEd);

            switch (overlay)
            {
                case "mods":
                    modSelect.Open();
                    break;
                case "settings":
                    host.SettingsOpen = true;
                    break;
                case "sidebar":
                    host.SettingsSidebarOpen = true;
                    break;
                case "skin-editor":
                    host.SettingsOpen = true;
                    host.SkinEditorOpen = true;
                    break;
                case "rulesets":
                    manager.Open(RulesetModeFilter.All);
                    break;
                case "pause":
                    host.CurrentScreen = ScreenState.Gameplay;
                    host.IsPaused = true;
                    break;
            }

            fullStack.KeyDown(new TimestampedKeyEvent(Key.Minus, true, ModifierKeys.None, 1000.0));
            fullStack.KeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.None, 1200.0));
            fullStack.KeyDown(new TimestampedKeyEvent(Key.Minus, true, ModifierKeys.Control, 1400.0));
            fullStack.KeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.Control, 1600.0));
            fullStack.KeyDown(new TimestampedKeyEvent(Key.Number0, true, ModifierKeys.Control, 1800.0));
            fullStack.Text('-');
            fullStack.Text('=');

            Assert.That(host.Calls.Where(c => c.StartsWith("StepSpeed") || c == "ResetSpeed"), Is.Empty);
        }

        [Test]
        public void SongSelectSpeedWheelIsBlockedByPausedGameplaySidebarSubPopupsAndScoringPopover()
        {
            // Open ScoringPopover on Song Select blocks speed wheel.
            host.IsSongSelectRulesetMenuOpen = true;
            stack.Wheel(1f, host.SpeedChipPoint, ModifierKeys.None);
            Assert.That(host.Calls.Where(c => c.StartsWith("SpeedWheel:")), Is.Empty);
            host.IsSongSelectRulesetMenuOpen = false;
            host.Calls.Clear();

            // Sidebar open over paused Gameplay blocks speed wheel.
            SetScreen(ScreenState.Gameplay);
            host.IsPaused = true;
            OpenSidebar();
            stack.Wheel(1f, host.SpeedChipPoint, ModifierKeys.None);
            Assert.That(host.Calls.Where(c => c.StartsWith("SpeedWheel:")), Is.Empty);
            host.CloseSettingsSidebar();
            host.IsPaused = false;
            SetScreen(ScreenState.SongSelect);
            host.Calls.Clear();

            // Open sidebar dropdown on Song Select blocks speed wheel.
            OpenSidebar();
            Press(Key.Enter);
            Assert.That(sidebar.HasOpenDropdown, Is.True);
            stack.Wheel(1f, host.SpeedChipPoint, ModifierKeys.None);
            Assert.That(host.Calls.Where(c => c.StartsWith("SpeedWheel:")), Is.Empty);
            Press(Key.Escape);
            Assert.That(sidebar.HasOpenDropdown, Is.False);

            // Open sidebar colour picker on Song Select blocks speed wheel.
            sidebar.SelectSection(Texts.Settings.SectionMenuLook());
            sidebar.OpenColourPicker(BackgroundRow);
            Assert.That(sidebar.HasColourPicker, Is.True);
            stack.Wheel(1f, host.SpeedChipPoint, ModifierKeys.None);
            Assert.That(host.Calls.Where(c => c.StartsWith("SpeedWheel:")), Is.Empty);
            sidebar.CloseColourPicker();

            // Plain sidebar over Song Select with no popup open still lets speed wheel through.
            stack.Wheel(1f, host.SpeedChipPoint, ModifierKeys.None);
            Assert.That(host.Calls, Does.Contain("SpeedWheel:1:None"));
        }

        [Test]
        public void SongSelectSamePumpRolloverTypingKeepsSearchCharactersAndDoesNotStepSpeed()
        {
            void Pump(double stampMs, (Key Key, char Text)[] strokes)
            {
                foreach (var (key, _) in strokes)
                {
                    host.TextGuard.KeyPressed(key, ModifierKeys.None, stampMs);
                    stack.KeyDown(new TimestampedKeyEvent(key, true, ModifierKeys.None, stampMs));
                }
                foreach (var (_, ch) in strokes)
                {
                    if (!host.TextGuard.TakesCharacter(stampMs))
                        stack.Text(ch);
                }
            }

            Pump(1000.0, new[] { (Key.K, 'k'), (Key.Minus, '-') });
            Assert.That(host.Search, Is.EqualTo("k-"));
            Assert.That(host.Calls.Where(c => c.StartsWith("StepSpeed") || c == "ResetSpeed"), Is.Empty);

            host.ClearSearch();
            Pump(1200.0, new[] { (Key.A, 'a'), (Key.Plus, '=') });
            Assert.That(host.Search, Is.EqualTo("a="));
            Assert.That(host.Calls.Where(c => c.StartsWith("StepSpeed") || c == "ResetSpeed"), Is.Empty);

            // A same-pump '-' + '=' chord with no prior text still resets speed and drops both characters.
            host.ClearSearch();
            host.Calls.Clear();
            Pump(1400.0, new[] { (Key.Minus, '-'), (Key.Plus, '=') });
            Assert.That(host.Search, Is.Empty);
            Assert.That(host.Calls, Is.EqualTo(new[] { "StepSpeed:-1", "ResetSpeed" }));
        }

        [Test]
        public void SongSelectPassiveSearchQueryStillAllowsSpeedShortcutsAfterLeavingSearch()
        {
            stack.Text('f');
            stack.Text('r');
            Assert.That(host.IsSearchFocused, Is.True);
            Assert.That(host.Search, Is.EqualTo("fr"));

            // Moving selection leaves Search focus while keeping the filter text.
            Assert.That(Press(Key.Down), Is.True);
            Assert.That(host.IsSearchFocused, Is.False);
            host.Calls.Clear();

            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.Minus, true, ModifierKeys.None, 2000.0)), Is.True);
            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.None, 2200.0)), Is.True);
            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.KeypadMinus, true, ModifierKeys.None, 2400.0)), Is.True);
            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.KeypadPlus, true, ModifierKeys.None, 2600.0)), Is.True);
            Assert.That(stack.Text('-'), Is.True);
            Assert.That(stack.Text('='), Is.True);

            Assert.That(host.Search, Is.EqualTo("fr"));
            Assert.That(host.IsSearchFocused, Is.False);
            Assert.That(host.Calls, Is.EqualTo(new[]
            {
                "StepSpeed:-1", "StepSpeed:1", "StepSpeed:-1", "StepSpeed:1", "StepSpeed:-1", "StepSpeed:1"
            }));
        }

        [Test]
        public void SongSelectFocusedEmptySearchTakesMinusAndEqualsWhileCtrlStillControlsSpeed()
        {
            host.IsSearchFocused = true;
            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.Minus, true, ModifierKeys.None, 1000.0)), Is.False);
            Assert.That(stack.Text('-'), Is.True);
            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.None, 1200.0)), Is.False);
            Assert.That(stack.Text('='), Is.True);

            Assert.That(host.Search, Is.EqualTo("-="));
            Assert.That(host.Calls.Where(c => c.StartsWith("StepSpeed") || c == "ResetSpeed"), Is.Empty);

            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.Minus, true, ModifierKeys.Control, 1400.0)), Is.True);
            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.Control, 1600.0)), Is.True);
            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.Number0, true, ModifierKeys.Control, 1800.0)), Is.True);

            Assert.That(host.Search, Is.EqualTo("-="));
            Assert.That(host.Calls.Where(c => c.StartsWith("StepSpeed") || c == "ResetSpeed").ToArray(), Is.EqualTo(new[]
            {
                "StepSpeed:-1", "StepSpeed:1", "ResetSpeed"
            }));
        }

        [Test]
        public void EscapeUnfocusesEmptyFocusedSearchSoSpeedKeysStepAgain()
        {
            host.IsSearchFocused = true;
            Assert.That(host.HasSearchQuery, Is.False);

            Assert.That(Press(Key.Escape), Is.True);
            Assert.That(host.IsSearchFocused, Is.False);
            Assert.That(host.Calls, Is.EqualTo(new[] { "ClearSearch" }));

            host.Calls.Clear();
            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.Minus, true, ModifierKeys.None, 1000.0)), Is.True);
            Assert.That(stack.KeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.None, 1200.0)), Is.True);
            Assert.That(host.Calls, Is.EqualTo(new[] { "StepSpeed:-1", "StepSpeed:1" }));
            Assert.That(host.Search, Is.Empty);
        }
    }
}
