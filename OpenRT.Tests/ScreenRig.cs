using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Library;
using OpenRT.Library.OsuLazer;
using OpenRT.MapDownloads;
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// The game's own screens and input stack without a window: keys, characters, the pointer and dropped files go in through
    /// the queues the window fills, and the screens are wired to each other by the game's own methods. The window has the
    /// canvas's size, so a point of the window is the same point of the canvas.
    /// </summary>
    internal sealed class ScreenRig : IDisposable
    {
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        private readonly MusicTestLibrary library = new();
        private readonly Game game;
        private double time = 1_000.0;

        public readonly List<BeatmapSet> Sets;
        public readonly string Root;
        public readonly SkinManager Skins;
        public readonly RulesetLibrary Rulesets;
        public readonly NotificationOverlay Toasts;
        public readonly ChartList Charts = new();
        public readonly SongSelectScreen SongSelect;
        public readonly SettingsEnvironment Environment;
        public readonly SettingsScreen Page;
        public readonly SettingsSidebar Panel;
        public readonly ModSelectScreen Mods;
        public readonly SkinEditorScreen SkinEditor;
        public readonly RulesetManagerScreen Manager;
        public readonly RulesetCompareScreen Compare;
        public readonly RulesetEditorScreen Editor;
        /// <summary>What the menus asked to be played.</summary>
        public readonly RecordingSamplePlayer MenuSounds = new();

        /// <param name="laneModes">
        /// Gives the settings the rows of the lane modes, so that they follow the mode tab of song select as in the game.
        /// </param>
        /// <param name="maps">A map server's side of the game, which gives the rail its entry and the game its page of maps.</param>
        /// <param name="songFolders">Gives the settings the rows of the song folders, with the game's own way to add and remove one.</param>
        /// <param name="osuLazer">Makes the library of osu!lazer for the rig's data folder, and gives the settings its row; needs <paramref name="songFolders"/>.</param>
        public ScreenRig(bool laneModes = false, MapDownloadService? maps = null, bool songFolders = false, Func<string, LazerLibrary>? osuLazer = null)
        {
            Sets = library.Songs("Alpha", "Bravo");
            Root = Path.Combine(library.Root, "data");
            Directory.CreateDirectory(Root);
            Skins = new SkinManager(Path.Combine(Root, "Skins"));
            var mods = new ModManager();
            var scores = new ScoreProcessor();
            var database = OpenRtDatabase.Open(Root);
            var writes = new DatabaseWriteQueue(database);
            var playfield = new PlayfieldDrawable(Skins, library.Audio, scores);
            var ratings = new RatingCache(Path.Combine(Root, "ratings.json"), persist: false, rater: _ => new ChartRatings());
            Rulesets = new RulesetLibrary(Root);
            Toasts = new NotificationOverlay(_ => UiSkin.CreateDefault());

            game = new Game(new StorageLocation(Root, StorageKind.Temporary));
            var visibility = Get<FocusVisibility>("focusVisibility");
            Mods = new ModSelectScreen(mods, Skins.RhythmJudgeLevel) { Visibility = visibility };
            SongSelect = new SongSelectScreen(Root) { Visibility = visibility };
            var environment = new SettingsEnvironment(Skins, library.Audio, () => new[] { "default" }, () => "default", _ => { }, () => false,
                () => { }, () => { }, () => Call("OpenSkinEditor"), mods, Toasts, OpenRulesets: () => Call("OpenRulesetManager"));
            if (laneModes)
            {
                environment = environment with
                {
                    Vsrg = Get<VsrgSettings>("vsrgSettings"),
                    ActiveMode = () => (GameMode)Call("ActiveSettingsMode")!,
                    ActiveKeymode = () => (KeymodeKey)Call("ActiveSettingsKeymode")!
                };
            }
            if (songFolders)
            {
                var lazer = osuLazer?.Invoke(Root);
                Set("osuLazer", lazer);
                Set("songLibrary", new SongLibrary(Root, new LibraryStore(database, writes)) { OsuLazer = lazer });
                environment = environment with
                {
                    ExternalFolders = () => ChartLibrary.ExternalFolders(Root),
                    AddExternalFolder = () => Call("AddExternalFolderWithPicker"),
                    RemoveExternalFolder = folder => Call("RemoveExternalFolderByPath", folder),
                    IsExternalFolderAway = folder => Get<SongLibrary>("songLibrary").IsAway(folder),
                    OsuLazer = lazer == null ? null : () => lazer.Status,
                    OsuLazerShown = () => lazer?.WantCount(),
                    SwitchOsuLazer = () => Call("SwitchOsuLazer"),
                    ChooseOsuLazerFolder = () => Call("ChooseOsuLazerFolder")
                };
            }

            Environment = environment;
            Page = new SettingsScreen(environment, () => Call("CloseSettings"),
                (query, bySpace) => Call("OpenSettingsPanelFromPage", query, bySpace)) { Visibility = visibility };
            Panel = new SettingsSidebar(environment, () => Call("CloseSettingsSidebar"),
                (query, bySpace) => Call("OpenSettingsPageFromSidebar", query, bySpace)) { Visibility = visibility };
            SkinEditor = new SkinEditorScreen(
                new SkinEditorEnvironment(Skins, Path.Combine(Root, "Exports"), () => false, (_, _) => { }, Toasts), () => Call("CloseSkinEditor"));
            Compare = new RulesetCompareScreen(Rulesets, () => Call("CloseRulesetCompare")) { Visibility = visibility };
            Editor = new RulesetEditorScreen(new RulesetEditorEnvironment(Rulesets, Skins.ColourPickerMode, Toasts),
                () => Call("CloseRulesetEditor")) { Visibility = visibility };
            string active = RulesetLibrary.IdVsrgContinuousJ4;
            Manager = new RulesetManagerScreen(new RulesetManagerEnvironment(
                Rulesets, () => GameMode.Vsrg, _ => active, (_, id) => active = id, () => false, (_, _) => { }, _ => { },
                entry => Call("OpenRulesetEditor", entry), (left, right) => Call("OpenRulesetCompare", left, right)),
                () => Call("CloseRulesetManager")) { Visibility = visibility };

            Set("skinManager", Skins);
            Set("audioManager", library.Audio);
            Set("modManager", mods);
            Set("modSelect", Mods);
            Set("songSelectScreen", SongSelect);
            Set("chartList", Charts);
            Set("scoreProcessor", scores);
            Set("playfield", playfield);
            Set("autoplay", new AutoplayEngine(playfield, null!, scores) { IsEnabled = false });
            Set("notificationOverlay", Toasts);
            Set("volumeControl", new VolumeControlState(new AudioVolumeLevels(library.Audio)));
            Set("database", database);
            Set("dbWriteQueue", writes);
            Set("playStore", new PlayStore(database, writes));
            Set("avatarStore", new AvatarStore(Root));
            Set("chartStateStore", new ChartStateStore(database, writes));
            Set("ratingStore", new RatingStore(database, writes));
            Set("ratingCache", ratings);
            Set("shownRatings", new ShownRatings(ratings));
            Set("rulesetLibrary", Rulesets);
            Set("loadedBeatmaps", Sets);
            Set("libraryApplied", true);
            Set("settingsScreen", Page);
            Set("settingsSidebar", Panel);
            Set("currentSkinEditor", SkinEditor);
            Set("rulesetManager", Manager);
            Set("rulesetCompare", Compare);
            Set("rulesetEditor", Editor);
            Set("canvasWindowSize", (Func<(int Width, int Height)>)(() => (1920, 1080)));
            Call("WireSongSelectScoreEvents");
            Call("CreateMusic");
            Call("CreateProfile");
            if (maps != null)
            {
                Set("mapDownloads", maps);
                Call("CreateGetMaps");
            }
            var musicPlayer = Get<MusicPlayer>("musicPlayer");
            musicPlayer.LibraryLoaded(Sets, everyFolderPresent: true);
            HangGuard.Until(() =>
            {
                musicPlayer.Update(1_000);
                return musicPlayer.Library != null;
            }, "the music library to be listed");

            var hostType = typeof(Game).GetNestedType("InputHost", BindingFlags.NonPublic)!;
            var host = (IGameInputHost)Activator.CreateInstance(hostType, game)!;
            Set("inputStack", GameInputLayout.Create(host, Page, Panel, Mods, visibility, Toasts, () => new Vector2(1920f, 1080f),
                Manager, Compare, Editor, Get<ProfileScreen>("profileScreen"), Get<MusicScreen>("musicScreen"), Get<GetMapsScreen?>("getMapsScreen"),
                MenuSounds));
        }

        public void Dispose()
        {
            game.Dispose();
            Toasts.Dispose();
            try
            {
                library.Dispose();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A read begun for a page can outlast the test, and Windows deletes no open file.
                HangGuard.Until(TryDelete, "the game to let go of its files");
            }
        }

        private bool TryDelete()
        {
            try
            {
                if (Directory.Exists(library.Root)) Directory.Delete(library.Root, recursive: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        // ---------------------------------------------------------------- the game's insides

        private static FieldInfo Field(string name) => typeof(Game).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;

        public void Set(string name, object? value) => Field(name).SetValue(game, value);

        public T Get<T>(string name) => (T)Field(name).GetValue(game)!;

        public object? Call(string method, params object?[] arguments) =>
            typeof(Game).GetMethod(method, Members)!.Invoke(game, arguments);

        /// <summary>A private field of a screen.</summary>
        public static object? Peek(object target, string field) =>
            target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target);

        /// <summary>A rectangle or list the last frame of <paramref name="screen"/> drew.</summary>
        public static T Drawn<T>(object screen, string part)
        {
            object frame = Peek(screen, "drawn")!;
            const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var property = frame.GetType().GetProperty(part, any);
            return (T)(property != null ? property.GetValue(frame) : frame.GetType().GetField(part, any)!.GetValue(frame))!;
        }

        public bool PageOpen => Get<bool>("settingsOpen");

        public bool PanelOpen => Get<bool>("settingsSidebarOpen");

        public ScreenState Screen
        {
            get => Get<ScreenState>("currentScreen");
            set => Set("currentScreen", value);
        }

        // ---------------------------------------------------------------- input, as the window reports it

        private void Process()
        {
            Call("ProcessQueuedInput", time);
            time += 100.0;
        }

        public void Press(Key key, ModifierKeys modifiers = ModifierKeys.None, char? text = null, bool repeat = false, double? atMs = null)
        {
            double stamp = atMs ?? time;
            var queue = Get<InputEventQueue>("inputQueue");
            queue.EnqueueKey(key, true, modifiers, stamp, repeat);
            if (text is { } character) queue.EnqueueText(character, stamp, repeat);
            queue.EnqueueKey(key, false, modifiers, stamp);
            Call("ProcessQueuedInput", stamp);
            time = Math.Max(time, stamp) + 100.0;
        }

        /// <summary>Types lower-case letters, digits and spaces: each key with the character it produces.</summary>
        public void Type(string text)
        {
            foreach (char character in text)
            {
                Key key = character == ' ' ? Key.Space
                    : char.IsAsciiDigit(character) ? Key.Number0 + (character - '0')
                    : Enum.Parse<Key>(char.ToUpper(character, CultureInfo.InvariantCulture).ToString());
                Press(key, ModifierKeys.None, character);
            }
        }

        public void Move(Vector2 point)
        {
            Get<InputEventQueue>("inputQueue").EnqueueMove(point, time);
            Process();
        }

        public void Down(Vector2 point, ModifierKeys modifiers = ModifierKeys.None)
        {
            var queue = Get<InputEventQueue>("inputQueue");
            queue.EnqueueMove(point, time);
            queue.EnqueueMouse(MouseButton.Left, true, point, time, modifiers);
            Process();
        }

        public void Click(Vector2 point, ModifierKeys modifiers = ModifierKeys.None)
        {
            Down(point, modifiers);
            Release(point, modifiers);
        }

        /// <summary>Lets the left button go.</summary>
        public void Release(Vector2 point, ModifierKeys modifiers = ModifierKeys.None)
        {
            Get<InputEventQueue>("inputQueue").EnqueueMouse(MouseButton.Left, false, point, time, modifiers);
            Process();
        }

        public void Click(RectangleF rect, ModifierKeys modifiers = ModifierKeys.None)
        {
            Assert.That(rect.Width, Is.GreaterThan(0f), "the control is drawn");
            Click(Centre(rect), modifiers);
        }

        public void RightClick(Vector2 point)
        {
            var queue = Get<InputEventQueue>("inputQueue");
            queue.EnqueueMove(point, time);
            queue.EnqueueMouse(MouseButton.Right, true, point, time);
            queue.EnqueueMouse(MouseButton.Right, false, point, time);
            Process();
        }

        public void RightClick(RectangleF rect)
        {
            Assert.That(rect.Width, Is.GreaterThan(0f), "the control is drawn");
            RightClick(Centre(rect));
        }

        public static Vector2 Centre(RectangleF rect) => new(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);

        public void Wheel(float notches, Vector2 point, ModifierKeys modifiers = ModifierKeys.None)
        {
            Get<InputEventQueue>("inputQueue").EnqueueScroll(notches, point, time, modifiers);
            Process();
        }

        /// <summary>Drops a file on the window and waits until the game has dealt with it.</summary>
        public void Drop(string path)
        {
            Get<System.Collections.Concurrent.ConcurrentQueue<string>>("droppedPaths").Enqueue(path);
            Settle();
        }

        /// <summary>Runs the game's handling of dropped files until it waits for nothing but the player.</summary>
        public void Settle()
        {
            var waiting = Get<Queue<string>>("settingsFiles");
            HangGuard.Until(() =>
            {
                Call("UpdateDroppedFiles");
                return Field("settingsRead").GetValue(game) == null && waiting.Count == 0;
            }, "the dropped file to be dealt with");
        }

        // ---------------------------------------------------------------- frames

        /// <summary>Draws the screens that are open, so that input resolves against what is on them.</summary>
        public void Draw(Stage3UiAuditTests.HeadlessCanvas canvas)
        {
            var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            var chart = UiCapture.BuildVsrgSampleCharts()[0];
            canvas.DrawAndRecord("screen-rig", renderer =>
            {
                if (PanelOpen) Panel.Draw(renderer, theme, canvas.Images, chart);
                if (PageOpen) Page.Draw(renderer, theme, canvas.Images, chart);
                Manager.Draw(renderer, theme, canvas.Images, chart);
                Compare.Draw(renderer, theme, canvas.Images, chart);
                Editor.Draw(renderer, theme, canvas.Images, chart);
                var music = Get<MusicScreen>("musicScreen");
                if (music.IsOpen) music.Draw(renderer, theme, canvas.Images, chart, null);
                if (Get<bool>("skinEditorOpen")) SkinEditor.Draw(renderer, theme, canvas.Images, chart);
            });
        }

        /// <summary>
        /// Puts controls where song select's last frame would have them, for a press to land on: a frame drawn by the screen
        /// itself needs the whole library and its pictures.
        /// </summary>
        public void ShowSongSelectControls(IReadOnlyList<SongSelectHit> hits, IReadOnlyList<ChartListItem> items)
        {
            var drawn = typeof(SongSelectScreen).GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!;
            drawn.SetValue(SongSelect, Activator.CreateInstance(drawn.FieldType, new object?[] { hits, items, null }));
        }
    }
}
