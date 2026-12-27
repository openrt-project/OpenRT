using System;
using System.IO;
using System.Numerics;
using System.Reflection;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Input;
using OpenRT.Library;
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// A game with what reading the library and ticking need, without a window, over the database of one data folder.
    /// </summary>
    internal sealed class LibraryGameRig : IDisposable
    {
        private readonly AudioManager audio = new();

        public LibraryGameRig(string dir)
        {
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            var mods = new ModManager();
            var database = OpenRtDatabase.Open(dir);
            var writes = new DatabaseWriteQueue(database);
            Store = new LibraryStore(database, writes);
            var plays = new PlayStore(database, writes);
            var ratings = new RatingCache(Path.Combine(dir, "ratings.json"), persist: false, rater: _ => new ChartRatings());
            var od = new OdOverrideRatings();
            var toasts = new NotificationOverlay(_ => UiSkin.CreateDefault());
            var focus = new FocusVisibility();
            var environment = new SettingsEnvironment(skins, audio, () => new[] { "default" }, () => "default", _ => { }, () => false, () => { }, () => { });
            Settings = environment;
            var settings = new SettingsScreen(environment, () => { }, (_, _) => { });
            var sidebar = new SettingsSidebar(environment, () => { }, (_, _) => { });
            var modSelect = new ModSelectScreen(mods, skins.RhythmJudgeLevel);
            var rulesets = new RulesetLibrary(dir);
            var scores = new ScoreProcessor();
            var playfield = new PlayfieldDrawable(skins, audio, scores);

            Game = new Game(new StorageLocation(dir, StorageKind.Temporary));
            Set("skinManager", skins);
            Set("audioManager", audio);
            Set("modManager", mods);
            Set("modSelect", modSelect);
            Set("songSelectScreen", new SongSelectScreen(dir));
            Set("settingsScreen", settings);
            Set("settingsSidebar", sidebar);
            Set("currentSkinEditor", new SkinEditorScreen(new SkinEditorEnvironment(skins, Path.Combine(dir, "Exports"), () => false, (_, _) => { }, toasts), () => { }));
            Set("rulesetLibrary", rulesets);
            Set("rulesetEditor", new RulesetEditorScreen(new RulesetEditorEnvironment(rulesets, skins.ColourPickerMode), () => { }));
            Set("scoreProcessor", scores);
            Set("playfield", playfield);
            Set("autoplay", new AutoplayEngine(playfield, null!, scores) { IsEnabled = false });
            Set("notificationOverlay", toasts);
            Set("volumeControl", new VolumeControlState(new AudioVolumeLevels(audio)));
            Set("database", database);
            Set("dbWriteQueue", writes);
            Set("libraryStore", Store);
            Set("songLibrary", new SongLibrary(dir, Store));
            Set("playStore", plays);
            Set("ratingStore", new RatingStore(database, writes));
            Set("ratingCache", ratings);
            Set("odRatings", od);
            Set("shownRatings", new ShownRatings(ratings, od));
            Set("ortmConversionWorker", new OrtmConversionWorker(dir, Store, persist: false));
            Set("replayRepairScanner", new ReplayRepairScanner(dir, plays, persist: false));
            Set("canvasWindowSize", (Func<(int Width, int Height)>)(() => (1920, 1080)));
            // The shape a play is laid out in, which the game otherwise asks its renderer for.
            var shape = typeof(Game).GetNestedType("WindowShape", BindingFlags.NonPublic)!;
            Set("snapshotShape", Activator.CreateInstance(shape, 1920u, 1080u)!);
            Call("CreateChartList");
            Call("CreateMusic");
            Call("CreateProfile");

            var hostType = typeof(Game).GetNestedType("InputHost", BindingFlags.NonPublic)!;
            var host = (IGameInputHost)Activator.CreateInstance(hostType, Game)!;
            Set("inputStack", GameInputLayout.Create(host, settings, sidebar, modSelect, focus, toasts, () => new Vector2(1920f, 1080f)));
        }

        public Game Game { get; }

        /// <summary>The library's store on the game's own database connection.</summary>
        public LibraryStore Store { get; }

        /// <summary>What the settings of the game were made with, for a screen that needs more of it.</summary>
        public SettingsEnvironment Settings { get; }

        public void Dispose()
        {
            Game.Dispose();
            audio.Dispose();
        }

        private static FieldInfo Field(string name) => typeof(Game).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new MissingFieldException(name);

        public void Set(string name, object? value) => Field(name).SetValue(Game, value);

        public T Get<T>(string name) => (T)Field(name).GetValue(Game)!;

        public object? Call(string method, params object?[] arguments) =>
            typeof(Game).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(Game, arguments);

        public void Tick() => Call("UpdateStep", 1.0);
    }
}
