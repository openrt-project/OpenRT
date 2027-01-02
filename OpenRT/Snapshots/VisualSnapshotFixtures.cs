using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Framework.Bindables;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;

namespace OpenRT
{
    /// <summary>Pixels captured from an offscreen frame for settle verification.</summary>
    internal sealed record VisualSnapshotCapturedFrame(RgbaPixel[] Pixels, int Width, int Height);

    /// <summary>A chart candidate selected for the dense-chart gameplay performance run.</summary>
    internal readonly record struct VisualSnapshotDenseChart(
        BeatmapSet Set,
        BeatmapDifficulty Difficulty,
        double NotesPerSecond,
        double FirstNoteMs);

    /// <summary>Isolated ruleset library and screens built for ruleset visual snapshots.</summary>
    internal sealed record VisualSnapshotRulesetScreens(
        RulesetLibrary Library,
        RulesetEntry CustomRuleset,
        RulesetManagerScreen Manager,
        RulesetCompareScreen Compare,
        RulesetEditorScreen Editor);

    /// <summary>
    /// Pure static fixture builders and stateless helpers used by visual snapshot and performance runs.
    /// </summary>
    internal static class VisualSnapshotFixtures
    {
        // An invented export in the shape the game writes, for the settings screen's snapshot of an import result: values the
        // import applies, converts, ignores and drops, and a skin this installation does not have.
        public const string SnapshotSettingsExport = """
{
  "version": 1,
  "exportDate": "2030-01-02T03:04:05.000Z",
  "audio": { "masterVolume": 40, "musicVolume": 50, "hitsoundVolume": 500, "onlineOffsets": true },
  "keyboard": { "size": 1.2, "spacing": 1.1, "offsetX": 0.5 },
  "visual": { "particlesEnabled": true, "approachRate": 0.42, "shapeType": "hexagon", "appearingKeysOpacity": 0.75 },
  "game": { "initialDelay": 1.25, "audioOffset": -24.5, "mixedApproach": true, "hiddenFadePoint": 0.6, "approachEasing": "cubicOut", "disablePresence": true, "madeUpSetting": 1 },
  "skin": { "activeSkinType": "rts", "activeSkinName": "Invented Skin" }
}
""";

        /// <summary>
        /// A skin editor over its own skins folder in <paramref name="root"/>, holding an invented skin that colors each key one
        /// by one and a few dated backups of it; it never picks a file.
        /// </summary>
        public static SkinEditorScreen BuildSkinSafetySnapshot(string root)
        {
            var manager = new SkinManager(Path.Combine(root, "Skins"));
            string folder = Path.Combine(manager.SkinsDirectory, "Neon per-key");
            Directory.CreateDirectory(folder);

            var keys = SkinEditSession.KeyRows.SelectMany(row => row.Select(ch => ch.ToString())).ToList();
            string Table(Func<int, string> colour) => string.Join(", ", keys.Select((key, i) => $"\"{key}\": \"{colour(i)}\""));
            string fills = Table(i => $"#{20 + i * 3:X2}{24 + i * 2:X2}{60 + i * 5:X2}");
            string pressed = Table(i => $"#{200 - i * 3:X2}{70 + i * 2:X2}{140 + i * 3:X2}");
            File.WriteAllText(Path.Combine(folder, SkinFile.FileName), $$"""
                {
                  "name": "Neon per-key",
                  "author": "Invented",
                  "colors": {
                    "keyColors": { {{fills}} },
                    "keyPressedColors": { {{pressed}} },
                    "border": "#7A6FF0",
                    "label": "#FFF3C4",
                    "labelSize": 24,
                    "keyBorderThickness": 3,
                    "approachCircle": "#FFD166"
                  }
                }
                """);
            if (!manager.LoadSkinFromDirectory(folder)) throw new InvalidOperationException("ERR_SNAPSHOT_SKIN_EDITOR: the invented skin could not be loaded");

            foreach (var taken in new[]
                     {
                         new DateTime(2026, 10, 14, 10, 30, 0, DateTimeKind.Utc), new DateTime(2026, 10, 18, 17, 45, 52, DateTimeKind.Utc),
                         new DateTime(2026, 10, 19, 21, 3, 10, DateTimeKind.Utc), new DateTime(2026, 10, 20, 8, 12, 44, DateTimeKind.Utc)
                     })
            {
                SkinBackups.Create(folder, taken);
            }

            manager.SelectSkin("Neon per-key");
            var session = SkinEditSession.Open(manager)
                          ?? throw new InvalidOperationException("ERR_SNAPSHOT_SKIN_EDITOR: the invented skin could not be opened");
            var screen = new SkinEditorScreen(new SkinEditorEnvironment(manager, Path.Combine(root, "Exports"), () => false, (_, _) => { }), () => { });
            screen.Begin(session);
            return screen;
        }

        /// <summary>
        /// A skin editor over its own skins folder in <paramref name="root"/>, holding the "Custom skin" the editor makes for a
        /// built-in skin, changed to invented values with the editor's edits; it can export and import, but never picks a file.
        /// </summary>
        public static SkinEditorScreen BuildSkinEditorSnapshot(string root)
        {
            var manager = new SkinManager(Path.Combine(root, "Skins"));
            var session = SkinEditSession.Open(manager)
                          ?? throw new InvalidOperationException("ERR_SNAPSHOT_SKIN_EDITOR: the invented skin could not be made");

            string files = Path.Combine(root, "Files");
            Directory.CreateDirectory(files);
            string Make(string name)
            {
                string path = Path.Combine(files, name);
                File.WriteAllBytes(path, new byte[] { 0 });
                return path;
            }

            session.SetColour(SkinColourField.Key, Colour4.FromHex("#2B2D42"));
            session.SetOpacity(SkinColourField.Key, 0.9f);
            session.SetColour(SkinColourField.Border, Colour4.FromHex("#8D99AE"));
            session.SetBorderThickness(4);
            session.SetColour(SkinColourField.Pressed, Colour4.FromHex("#EF233C"));
            session.SetColour(SkinColourField.Label, Colour4.FromHex("#EDF2F4"));
            session.SetLabelSize(30);
            manager.KeyLabelSize.Value = 30f;
            session.SetNoteThickness(6);
            session.SetColour(SkinColourField.Approach, Colour4.FromHex("#4CC9F0"));
            session.SetColour(SkinColourField.HoldNote, Colour4.FromHex("#F72585"));
            session.SetColour(SkinColourField.HoldNoteActive, Colour4.FromHex("#FFBE0B"));
            session.SetSimultaneousNotes(true);
            session.SetColour(SkinColourField.Simultaneous, Colour4.FromHex("#FFD60A"));
            session.SetSnapColouring(true);
            session.SetSnapMode("forward");

            session.SetScope(KeyScope.Row);
            session.SelectKey("a");
            session.SetKeyColour(KeyMap.Key, Colour4.FromHex("#3A0CA3"));
            session.SetKeyColour(KeyMap.Border, Colour4.FromHex("#7209B7"));
            session.SetScope(KeyScope.Key);
            session.SelectKey("j");
            session.SetKeyColour(KeyMap.Key, Colour4.FromHex("#F72585"));
            session.SetKeyColour(KeyMap.Pressed, Colour4.FromHex("#4CC9F0"));
            session.SetKeyColour(KeyMap.Approach, Colour4.FromHex("#B5179E"));
            session.SelectKey("q");

            session.ChooseFile(SkinFileKind.Judgement, "perfect", Make("perfect.png"));
            session.SetJudgementScale("perfect", 1.2f);
            session.ChooseFile(SkinFileKind.Judgement, "miss", Make("miss.png"));
            session.ChooseFile(SkinFileKind.Sound, "hitsound", Make("tick.wav"));
            session.ChooseFile(SkinFileKind.Sound, "applause", Make("cheer.ogg"));
            session.ChooseFile(SkinFileKind.Hitsound, "soft-hitclap", Make("clap.ogg"));
            session.ChooseFile(SkinFileKind.Hitsound, "drum-hitnormal", Make("kick.wav"));

            var screen = new SkinEditorScreen(new SkinEditorEnvironment(manager, Path.Combine(root, "Exports"), () => false, (_, _) => { }), () => { });
            screen.Begin(session);
            return screen;
        }

        /// <summary>A VSRG skin editor over an isolated temporary skins folder for visual snapshots.</summary>
        public static SkinEditorScreen BuildVsrgSkinEditorSnapshot(string root)
        {
            var manager = new SkinManager(Path.Combine(root, "Skins"));
            var session = SkinEditSession.OpenVsrg(manager)
                          ?? throw new InvalidOperationException("ERR_SNAPSHOT_SKIN_EDITOR: the VSRG skin could not be opened");
            var screen = new SkinEditorScreen(new SkinEditorEnvironment(manager, Path.Combine(root, "Exports"), () => false, (_, _) => { }), () => { });
            screen.Begin(session);
            return screen;
        }

        /// <summary>Builds a deterministic in-memory VSRG chart set with taps, holds, and mines for visual snapshots.</summary>
        public static BeatmapSet BuildSyntheticVsrgSnapshotSet(string title, string diffName, int keyCount, ulong scratchMask)
        {
            var notes = new List<HitNote>();
            for (int i = 0; i < 40; i++)
            {
                double t = 1400.0 + i * 120.0;
                byte col = (byte)(i % keyCount);
                if (i % 7 == 2)
                {
                    notes.Add(new HitNote
                    {
                        Column = col,
                        StartTime = ChartTime.FromMilliseconds(t),
                        EndTime = ChartTime.FromMilliseconds(t + 360.0),
                        Duration = TimeSpan.FromMilliseconds(360.0),
                        TypeString = "hold"
                    });
                }
                else if (i % 9 == 5)
                {
                    notes.Add(new HitNote
                    {
                        Column = col,
                        StartTime = ChartTime.FromMilliseconds(t),
                        EndTime = ChartTime.FromMilliseconds(t),
                        TypeString = "mine"
                    });
                }
                else
                {
                    notes.Add(new HitNote
                    {
                        Column = col,
                        StartTime = ChartTime.FromMilliseconds(t),
                        EndTime = ChartTime.FromMilliseconds(t),
                        TypeString = "tap"
                    });
                }
            }

            var diff = new BeatmapDifficulty
            {
                Name = diffName,
                Mode = GameMode.Vsrg,
                KeyCount = keyCount,
                ScratchMask = scratchMask,
                OverallDifficulty = 8.0,
                StarRating = 4.2 + keyCount * 0.3,
                IsLoaded = true,
                TimingPoints = new List<TimingPoint> { new() { Time = ChartTime.FromMilliseconds(0), Bpm = 160.0 } },
                Notes = notes
            };
            var set = new BeatmapSet
            {
                Meta = new BeatmapMeta { ArtistName = "OpenRT", SongName = title, Mapper = "OpenRT", Bpm = 160.0, Language = "instrumental" },
                Difficulties = new List<BeatmapDifficulty> { diff }
            };
            diff.ParentSet = set;
            diff.Summarize();
            return set;
        }

        /// <summary>Builds a short synthetic chart whose notes surround <paramref name="atMs"/>: upcoming taps and one active hold.</summary>
        public static (BeatmapSet Set, BeatmapDifficulty Difficulty) BuildSettingsOverPlayChart(BeatmapSet? picture, GameMode mode, int keys, double atMs)
        {
            HitNote Note(string key, int column, double start, double? end = null) => new()
            {
                Key = key,
                Column = (byte)column,
                TypeString = end == null ? "tap" : "hold",
                StartTime = ChartTime.FromMilliseconds(start),
                // A tap has no end: an end of zero would count it as long past.
                EndTime = end is double until ? ChartTime.FromMilliseconds(until) : null
            };

            var notes = new List<HitNote>();
            if (mode == GameMode.Vsrg)
            {
                for (int lane = 0; lane < keys; lane++)
                    notes.Add(Note("", lane, atMs + 100.0 + 110.0 * (lane * 3 % keys)));
                notes.Add(Note("", keys / 3, atMs - 300.0, atMs + 500.0));
            }
            else
            {
                string[] taps = { "Q", "P", "Z", "M", "E", "J", "T" };
                notes.AddRange(taps.Select((key, i) => Note(key, 0, atMs + 80.0 + 90.0 * i)));
                notes.Add(Note("F", 0, atMs - 300.0, atMs + 900.0));
            }

            var difficulty = new BeatmapDifficulty
            {
                Name = mode == GameMode.Vsrg ? $"{keys}K" : "Typing",
                Mode = mode,
                KeyCount = keys,
                IsLoaded = true,
                ChartHash = new string(mode == GameMode.Vsrg ? 'b' : 'c', 62) + keys.ToString("D2"),
                Notes = notes.OrderBy(n => n.StartTime).ToList()
            };
            var set = new BeatmapSet
            {
                Meta = new BeatmapMeta { SongName = "Settings over a play", ArtistName = "OpenRT" },
                BackgroundFilePath = picture?.BackgroundFilePath
            };
            difficulty.ParentSet = set;
            set.Difficulties.Add(difficulty);
            return (set, difficulty);
        }

        /// <summary>Creates an isolated ruleset library and screen triple under <paramref name="root"/> for ruleset snapshots.</summary>
        public static VisualSnapshotRulesetScreens CreateRulesetSnapshotScreens(
            string root,
            FocusVisibility focusVisibility,
            Bindable<ColourPickerMode> colourPickerMode)
        {
            Directory.CreateDirectory(root);
            var library = new RulesetLibrary(root);
            var custom = library.Clone(RulesetLibrary.IdVsrgContinuousJ4, "VSRG Custom J4");
            var compare = new RulesetCompareScreen(library, () => { }) { Visibility = focusVisibility };
            var editor = new RulesetEditorScreen(new RulesetEditorEnvironment(library, colourPickerMode), () => { }) { Visibility = focusVisibility };
            var manager = new RulesetManagerScreen(new RulesetManagerEnvironment(
                library,
                () => GameMode.Vsrg,
                mode => mode == GameMode.Vsrg ? RulesetLibrary.IdVsrgRhythmJudge : RulesetLibrary.IdTypingRhythmJudge,
                (_, _) => { },
                () => false,
                (_, _) => { }), () => { })
            {
                Visibility = focusVisibility
            };
            return new VisualSnapshotRulesetScreens(library, custom, manager, compare, editor);
        }

        /// <summary>
        /// Finds the densest chart in <paramref name="loadedBeatmaps"/> (most notes per second between its first and last note,
        /// among charts that last longer than <paramref name="minSpanMs"/>) and its first note's time; null, with a warning,
        /// when no chart lasts that long.
        /// </summary>
        public static VisualSnapshotDenseChart? FindDenseChart(IEnumerable<BeatmapSet> loadedBeatmaps, double minSpanMs)
        {
            BeatmapSet? bestSet = null;
            BeatmapDifficulty? best = null;
            double bestRate = 0.0, bestFirstMs = 0.0;
            foreach (var set in loadedBeatmaps)
            {
                foreach (var diff in set.Difficulties)
                {
                    // A detached read keeps no chart's notes on the library: the steps after this one, the song select runs
                    // among them, must find it as a player's session has it, with notes read only when a chart is selected.
                    var full = RtmParser.ReadDetached(diff);
                    if (full == null || full.Notes.Count == 0) continue;
                    double first = double.MaxValue, last = double.MinValue;
                    foreach (var note in full.Notes)
                    {
                        first = Math.Min(first, note.StartTime.TotalMilliseconds);
                        last = Math.Max(last, note.StartTime.TotalMilliseconds);
                    }
                    if (last - first < minSpanMs) continue;
                    double rate = full.Notes.Count * 1000.0 / (last - first);
                    if (rate <= bestRate) continue;
                    (bestSet, best, bestRate, bestFirstMs) = (set, diff, rate, first);
                }
            }
            if (bestSet == null || best == null)
            {
                Console.WriteLine("[WARN] ERR_SNAPSHOT_DENSE_RUN_NO_CHART: no loaded chart lasts longer than the measured window");
                return null;
            }
            return new VisualSnapshotDenseChart(bestSet, best, bestRate, bestFirstMs);
        }

        /// <summary>The first chart (of the first 40 sets) that <paramref name="wanted"/> accepts with its notes loaded, for gameplay snapshots.</summary>
        public static (BeatmapSet? Set, BeatmapDifficulty? Difficulty) FirstChart(IEnumerable<BeatmapSet> loadedBeatmaps, Func<BeatmapDifficulty, bool> wanted)
        {
            foreach (var set in loadedBeatmaps.Take(40))
            {
                foreach (var diff in set.Difficulties)
                {
                    if (RtmParser.LoadDifficulty(diff) && diff.Notes.Count > 0 && wanted(diff)) return (set, diff);
                }
            }
            return (null, null);
        }

        public static double FirstNoteMs(BeatmapDifficulty difficulty) =>
            difficulty.Notes.Count == 0 ? 0 : difficulty.Notes.Min(n => n.StartTime).TotalMilliseconds;

        // File names keep letters and digits only, so they are valid on every system (screen names can hold ":").
        public static string Slug(string name) => Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');

        // Which rows are held follows the art's set folder and file name, not the data folder it sits in, so the same library
        // gives the same shot wherever it is stored.
        public static bool IsHeldArtRow(string path) =>
            (ArtPlaceholder.SeedOf(Path.GetFileName(Path.GetDirectoryName(path)) ?? "", Path.GetFileName(path)) & 1u) == 0;

        public static bool IsLongHold(HitNote note) =>
            note.Type == NoteType.Hold && note.StartTime >= TimeSpan.FromMilliseconds(2000) && note.EffectiveEndTime - note.StartTime >= TimeSpan.FromMilliseconds(1500);

        public static TimeRange? FindLongBreak(BeatmapDifficulty difficulty) =>
            GameplayTimeline.Breaks(difficulty.Notes, difficulty.TypingSections, 1.0)
                .Where(b => b.End - b.Start >= TimeSpan.FromMilliseconds(3000))
                .Select(b => (TimeRange?)b)
                .FirstOrDefault();

        // The pointer over the square's handle, so the shot shows the handle's hover look.
        public static Vector2 ColourPickerHandle(ColourPickerSnapshot look) =>
            ColourPickerLayout.SquareHandle(look.Origin, look.Saturation, look.Brightness);

        public static void ApplyTypingSnapshotLook(SkinColors colours)
        {
            colours.TypingTextSize = 64f;
            colours.TypingPadding = 36f;
            colours.TypingBackgroundColor = "#2B1B3FF5";
            colours.TypingBorderColor = "#F2A65A";
            colours.CorrectCharColor = "#7CE0A2";
            colours.IncorrectCharColor = "#FF6B8A";
            colours.TypingCurrentCharColor = "#FFE08A";
            colours.TypingPendingCharColor = "#8A7FA8";
            colours.TypingGlowColor = "#F2A65A";
            colours.TypingTimeBarColor = "#F2A65A";
            colours.TypingTimeBarTrackColor = "#F2A65A40";
        }

        public static void TypeInto(SettingsScreen screen, string text)
        {
            foreach (char character in text) screen.HandleText(character);
        }

        public static void TryDeleteTempDirectory(string? path)
        {
            if (path == null || !Directory.Exists(path)) return;
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_SNAPSHOT_CLEANUP_FAILED: {path}: {ex.Message}");
            }
        }
    }
}
