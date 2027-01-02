using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Mods;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using OpenRT.Updates;
using Veldrid;

namespace OpenRT
{
    public partial class Game
    {
        private void AddGalleryAndSkinShots(VisualSnapshotContext ctx)
        {
            var gallery = ctx.Gallery;

            // The first draw loads the gallery's charts and art, so the first shot waits longer.
            ctx.Step(0, () =>
            {
                gallery.Accent = AccentSource.Song;
                gallery.IsOpen = true;
            });
            foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark })
            {
                string m = mode.ToString().ToLowerInvariant();
                // Waits cover the accent's cooldown and blend after a song change.
                ctx.StillShot($"{m}-song-select", ctx.NextShotNumber == 1 ? 3000 : 1500, () =>
                {
                    gallery.Mode = mode;
                    gallery.Screen = 0;
                    gallery.Chart = gallery.FirstChartOfSet(0);
                });
                ctx.StillShot($"{m}-song-select-another-song", 1500, () => gallery.Chart = gallery.FirstChartOfSet(1));
                for (int screen = 1; screen < SkinGallery.FirstSettingsScreen; screen++)
                {
                    int target = screen;
                    ctx.StillShot($"{m}-{VisualSnapshotFixtures.Slug(SkinGallery.Screens[screen])}", 1200, () =>
                    {
                        gallery.Screen = target;
                        gallery.Chart = gallery.FirstChartOfSet(2);
                    });
                }
            }

            // The settings screen mocks: light mode in every state, dark mode for the first. Each step sets the skin, mode and
            // accent itself, so the shots do not depend on the steps before them.
            // The charts load on the gallery's first draw, and the steps below pick a chart by set, so a run that filtered out
            // every earlier shot waits for them here, then lets the accent blend to the chosen chart's colour. An unfiltered run has
            // shown the gallery's screens above, so nothing is left to load.
            ctx.Step(ctx.Filter == null ? 0 : 2500, () => { });
            ctx.Step(2000, () => gallery.Chart = gallery.FirstChartOfSet(2));
            foreach (var (settingsIdx, mode) in new[]
            {
                (0, ThemeMode.Light), (0, ThemeMode.Dark), (1, ThemeMode.Light), (2, ThemeMode.Light), (3, ThemeMode.Light),
                (4, ThemeMode.Light), (5, ThemeMode.Light), (6, ThemeMode.Light)
            })
            {
                int target = SkinGallery.FirstSettingsScreen + settingsIdx;
                string m = mode.ToString().ToLowerInvariant();
                ctx.StillShot($"{m}-{VisualSnapshotFixtures.Slug(SkinGallery.Screens[target])}", 1500, () =>
                {
                    gallery.SkinName = UiSkinLoader.DefaultName;
                    gallery.Mode = mode;
                    gallery.Accent = AccentSource.Song;
                    gallery.Screen = target;
                    gallery.Chart = gallery.FirstChartOfSet(2);
                });
            }

            // Every choice of every setting the shipped skin offers (such as its song rows), on song select in light mode.
            foreach (var (settingKey, setting) in gallery.SettingsOf(UiSkinLoader.DefaultName))
            {
                foreach (var choiceKey in setting.Choices.Keys)
                {
                    string key = settingKey, choice = choiceKey;
                    ctx.StillShot($"default-{VisualSnapshotFixtures.Slug(key)}-{VisualSnapshotFixtures.Slug(choice)}", 1500, () =>
                    {
                        gallery.SkinName = UiSkinLoader.DefaultName;
                        gallery.Mode = ThemeMode.Light;
                        gallery.Accent = AccentSource.Song;
                        gallery.SetSkinSetting(key, choice);
                        gallery.Screen = 0;
                        gallery.Chart = gallery.FirstChartOfSet(0);
                    });
                }
                string resetKey = settingKey, resetChoice = setting.Default;
                ctx.Step(0, () => gallery.SetSkinSetting(resetKey, resetChoice));
            }

            // Every other skin in the library with the skin's own accent: song select in light and dark mode,
            // results and HUD in light mode.
            foreach (var name in gallery.SkinNames.Where(n => n != UiSkinLoader.DefaultName))
            {
                string skin = name;
                foreach (var (screen, label, mode) in new[] { (0, "song-select", ThemeMode.Light), (0, "dark-song-select", ThemeMode.Dark), (4, "results", ThemeMode.Light), (5, "hud", ThemeMode.Light) })
                {
                    int target = screen;
                    ctx.StillShot($"{VisualSnapshotFixtures.Slug(skin)}-{label}", 1200, () =>
                    {
                        gallery.SkinName = skin;
                        gallery.Mode = mode;
                        gallery.Accent = AccentSource.Preset;
                        gallery.Preset = "";
                        gallery.Screen = target;
                        gallery.Chart = gallery.FirstChartOfSet(target == 0 ? 0 : 2);
                    });
                }
            }
        }

        private void AddSongSelectAndSearchShots(VisualSnapshotContext ctx)
        {
            var gallery = ctx.Gallery;

            // The game's own song select, in the shipped skin as players first see it (the gallery steps leave the last
            // test skin and dark mode selected).
            ctx.StillShot("game-screen", 1500, () =>
            {
                gallery.IsOpen = false;
                gallery.SkinName = UiSkinLoader.DefaultName;
                gallery.Mode = ThemeMode.Light;
            });

            // The song select search: a filtered list, then a search with no matches.
            ctx.StillShot("game-search", 900, () =>
            {
                searchQuery = "stars>4 bpm>150";
                SearchChanged(immediately: true);
            });
            ctx.StillShot("game-search-empty", 900, () =>
            {
                searchQuery = "zzqqxx";
                SearchChanged(immediately: true);
            });
            ctx.Step(600, () =>
            {
                searchQuery = "";
                SearchChanged(immediately: true);
            });
        }

        private void AddToastAndNoticeShots(VisualSnapshotContext ctx)
        {
            // Toasts over the song select, from an empty stack each time; captures include them only for these shots. The
            // paths and file names are invented.
            void ToastShot(string name, ThemeMode mode, Action post) => ctx.Shot($"game-toasts-{name}", 900, () =>
            {
                captureToasts = true;
                skinManager.InterfaceMode.Value = mode;
                notificationOverlay.DismissAll();
                post();
            });
            void LongPath() => notificationOverlay.Post(Texts.Messages.ScreenshotSaved(), "/home/player/.local/share/OpenRT/Screenshots/2026/October/openrt-20261020-153012-123.png");
            void Stacked()
            {
                notificationOverlay.Post(Texts.Messages.WindowModeTitle(), Texts.Messages.WindowModeChanged("fullscreen"));
                notificationOverlay.Post(Texts.Messages.LibraryReloadedTitle(), Texts.Messages.LibrarySize(12, 48), ToastType.Success);
                notificationOverlay.Post(Texts.Import.FailureTitle(), "OpenRT imports Rhythm Typer charts (.rtm) and skins (.rts)", ToastType.Warning);
            }
            ToastShot("light-screenshot-long-path", ThemeMode.Light, LongPath);
            ToastShot("light-stacked", ThemeMode.Light, Stacked);
            ToastShot("dark-screenshot-long-path", ThemeMode.Dark, LongPath);
            ToastShot("dark-stacked", ThemeMode.Dark, Stacked);
            // The notice of a newer version, in a narrow and in a wide window. The version is invented.
            void NoticeShot(string name, ThemeMode mode, WindowShape shape) => ctx.Shot($"game-notice-new-version-{name}", 900, () =>
            {
                captureToasts = true;
                skinManager.InterfaceMode.Value = mode;
                notificationOverlay.DismissAll();
                snapshotShape = shape;
                if (SemanticVersion.TryParse("0.1.0-alpha.2", out var newer))
                    notificationOverlay.PostNotice(UpdateChecker.Notice(newer, () => { }, () => { }, () => { }));
            });
            NoticeShot("narrow", ThemeMode.Dark, new WindowShape(960, 1080));
            NoticeShot("wide", ThemeMode.Light, new WindowShape(2560, 1080));
            ctx.Step(0, () =>
            {
                snapshotShape = null;
                captureToasts = false;
                notificationOverlay.DismissAll();
                skinManager.InterfaceMode.Value = ctx.SavedMode;
            });
        }

        private void AddModSelectShots(VisualSnapshotContext ctx)
        {
            // The mod select over the song select, in light and dark mode, then with two compatible mods chosen.
            void ModsShot(string name, ThemeMode mode, Action choose) => ctx.StillShot($"game-mods-{name}", 900, () =>
            {
                skinManager.InterfaceMode.Value = mode;
                choose();
                modSelect.Open();
            });
            ModsShot("light", ThemeMode.Light, () => { });
            ModsShot("dark", ThemeMode.Dark, () => { });
            ModsShot("light-selected", ThemeMode.Light, () => modManager.ToggleMod("autoplay"));
            ctx.Step(0, () =>
            {
                modSelect.Close();
                modManager.ClearMods();
                skinManager.InterfaceMode.Value = ctx.SavedMode;
            });
        }

        private void AddLabelShapesShot(VisualSnapshotContext ctx)
        {
            // The labels on every key shape, at rest and pressed, drawn by the keyboard's own label code.
            ctx.StillShot("game-label-shapes", 600, () => labelSheet = new KeyLabelSheet(skinManager.CurrentSkin.Value, skinManager.KeyLabelSize.Value));
            ctx.Step(0, () => labelSheet = null);
        }

        private void AddSongSelectPerfAndArtShots(VisualSnapshotContext ctx)
        {
            var gallery = ctx.Gallery;

            // The song select where the fast-scroll run (--perf-runs, see AdvanceFastScroll) leaves the selection: the same row, reached
            // by one jump instead of 300 timed steps. The wait lets the list settle on it.
            const string fastScrollShot = "game-song-select-fast-scroll";
            bool fastScrollWanted = ctx.Filter == null || fastScrollShot.Contains(ctx.Filter, StringComparison.OrdinalIgnoreCase);
            ctx.Shot(fastScrollShot, 2000.0, () =>
            {
                if (!fastScrollWanted || chartList.Items.Count == 0) return;
                var start = Math.Min(FastScrollStartRow, chartList.Items.Count - 1);
                var stop = chartList.Items[(start + FastScrollRows) % chartList.Items.Count];
                chartList.Select(stop.Set, stop.Difficulty);
            });

            // The search results of the first query the search run (--perf-runs, see AdvanceSearchRun) applies, through the same search
            // path a typing player uses; the steps after the shot put the full list and the selection back.
            const string searchRunShot = "game-song-select-search";
            bool searchRunWanted = ctx.Filter == null || searchRunShot.Contains(ctx.Filter, StringComparison.OrdinalIgnoreCase);
            ctx.Shot(searchRunShot, 2000.0, () =>
            {
                if (!searchRunWanted || chartList.Items.Count == 0) return;
                searchRunSavedSet = chartList.SelectedSet;
                searchRunSavedDifficulty = chartList.SelectedDifficulty;
                searchQuery = SearchRunQueries[0];
                SearchChanged(immediately: true);
            });
            ctx.Step(600, () =>
            {
                if (searchRunSavedSet == null) return;
                searchQuery = "";
                SearchChanged(immediately: true);
            });
            ctx.Step(0, () =>
            {
                if (searchRunSavedSet != null && searchRunSavedDifficulty != null) chartList.Select(searchRunSavedSet, searchRunSavedDifficulty);
                searchRunSavedSet = null;
                searchRunSavedDifficulty = null;
            });

            // The live song select with art held back, at a fixed animation time: half of the rows and the large cover show the
            // placeholder while their art loads (tint, drifting hues and a band mid-sweep), or the still tint of a song without
            // art. The art cache reports the held state itself, so the shots do not depend on how fast a worker decodes.
            const double artPlaceholderSeconds = 0.8;
            void ArtShot(string name, ThemeMode mode, ArtState held) => ctx.StillShot($"game-song-select-art-{name}", 1200, () =>
            {
                gallery.IsOpen = false;
                gallery.SkinName = UiSkinLoader.DefaultName;
                skinManager.InterfaceMode.Value = mode;
                Volatile.Write(ref snapshotArtSeconds, artPlaceholderSeconds);
                gallery.Images(renderer).ForcedState = (path, large) => large || VisualSnapshotFixtures.IsHeldArtRow(path) ? held : null;
            });
            ArtShot("loading-light", ThemeMode.Light, ArtState.Loading);
            ArtShot("loading-dark", ThemeMode.Dark, ArtState.Loading);
            ArtShot("none-light", ThemeMode.Light, ArtState.Missing);
            ctx.Step(0, () =>
            {
                gallery.Images(renderer).ForcedState = null;
                Volatile.Write(ref snapshotArtSeconds, double.NaN);
                skinManager.InterfaceMode.Value = ctx.SavedMode;
            });
        }

        private void AddFocusHoverAndGlideShots(VisualSnapshotContext ctx)
        {
            // The keyboard focus ring, the hover wash and a glide, on the live screens, last so the shots above keep their names
            // and numbers. Keys go through the input stack as a player's do, so the ring shows by the same rule. Every shot starts
            // from the song select with nothing focused by keyboard, so it does not depend on the shot before it.
            string? focusEditorRoot = null;
            SkinEditorScreen? focusEditor = null;
            SkinEditorScreen FocusEditor()
            {
                if (focusEditor != null) return focusEditor;
                focusEditorRoot = Path.Combine(Path.GetTempPath(), "openrt-skin-focus-snapshot-" + Guid.NewGuid().ToString("N"));
                focusEditor = VisualSnapshotFixtures.BuildSkinEditorSnapshot(focusEditorRoot);
                return focusEditor;
            }
            void FocusShot(string name, Action enter) => ctx.StillShot($"game-focus-{name}", 1200, () =>
            {
                ResetSnapshotFocusScene(ctx);
                enter();
            });
            ctx.Step(1500, () => ResetSnapshotFocusScene(ctx));
            FocusShot("song-select-row", () => SendSnapshotKey(Key.Tab, times: 4));
            FocusShot("song-select-difficulty", () => SendSnapshotKey(Key.Tab, times: 3));
            FocusShot("song-select-search", () => SendSnapshotKey(Key.Tab, times: 4));
            FocusShot("song-select-mods-button", () => SendSnapshotKey(Key.Tab));
            FocusShot("settings-switch", () =>
            {
                OpenSettings();
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                // Down to Reverse approach, past the pause and retry rows and Approach time.
                SendSnapshotKey(Key.Down, times: 4);
            });
            FocusShot("settings-section", () =>
            {
                OpenSettings();
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                SendSnapshotKey(Key.Tab, ModifierKeys.Shift);
                SendSnapshotKey(Key.Up);
            });
            FocusShot("mods-row", () =>
            {
                modManager.ToggleMod("autoplay");
                modSelect.Open();
                SendSnapshotKey(Key.Down, times: 1);
            });
            FocusShot("mods-close-button", () =>
            {
                modSelect.Open();
                SendSnapshotKey(Key.Tab, ModifierKeys.Shift);
            });
            FocusShot("skin-editor-page-tab", () =>
            {
                var editor = FocusEditor();
                OpenSettings();
                skinEditor = editor;
                skinEditorOpen = true;
                editor.SelectPage(Texts.Skins.KeysPage());
                // Reset, Restore a backup, Import, Export and Back come before the rail.
                SendSnapshotKey(Key.Tab, times: 6);
                SendSnapshotKey(Key.Down);
            });
            FocusShot("skin-editor-scale-field", () =>
            {
                var editor = FocusEditor();
                OpenSettings();
                skinEditor = editor;
                skinEditorOpen = true;
                editor.SelectPage(Texts.Common.JudgmentsHeading());
                // The first judgement has an image, so Tab goes from its file list to its scale field.
                SendSnapshotKey(Key.Tab);
            });

            // Hover and glide act on the song list, whose rows move with the selection, so a point is taken from the last frame.
            Vector2 CentreOf(string action, int index = -1)
            {
                var rect = songSelectScreen.RectOf(action, index) ?? new RectangleF(0f, 0f, 1f, 1f);
                return new Vector2(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);
            }
            ctx.StillShot("game-hover-song-select-row", 1200, () =>
            {
                ResetSnapshotFocusScene(ctx);
                songSelectScreen.PointerMoved(CentreOf(SongSelectHit.RowAction, chartList.SelectedIndex + 2), NowMs());
            });
            ctx.StillShot("game-hover-song-select-button", 1200, () =>
            {
                ResetSnapshotFocusScene(ctx);
                songSelectScreen.PointerMoved(CentreOf(SongSelectHit.RailAction, MenuRail.IndexOf(RailDestination.Settings)), NowMs());
            });
            // A drag of the list upward, released fast: the list is where the drag left it and still has speed. Visual snapshots
            // hold a glide where the release left it, so the shot is the same every run.
            ctx.Step(1200, () =>
            {
                ResetSnapshotFocusScene(ctx);
                if (chartList.Items.Count > 12) chartList.Select(chartList.Items[10].Set, chartList.Items[10].Difficulty);
            });
            ctx.Shot("game-focus-song-select-glide", 800, () =>
            {
                var start = CentreOf(SongSelectHit.RowAction, chartList.SelectedIndex);
                double t = 0.0;
                songSelectScreen.PressList(start, t);
                for (int step = 1; step <= 10; step++)
                {
                    t += 16.0;
                    songSelectScreen.PointerMoved(new Vector2(start.X, start.Y - step * 30f), t);
                }
                songSelectScreen.ReleaseList(new Vector2(start.X, start.Y - 300f), t, out _);
                songSelectScreen.ClearHover();
            });
            // The results screen after a play, with Tab moved from Done (where the focus starts) to Retry.
            var (endSet, endDiff) = ctx.EndChart;
            if (endSet != null && endDiff != null && GameplayTimeline.EndOf(endDiff.Notes, endDiff.TypingSections) is TimeSpan focusEndTime)
            {
                ctx.Step(2000 + 200 + ResultsDelayMs + ResultsFadeOutMs + ResultsFadeInMs + 800, () =>
                {
                    ResetSnapshotFocusScene(ctx);
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    StartGameplay(endSet, endDiff);
                    leadIn?.StartAt(focusEndTime.TotalMilliseconds - 2000);
                });
                ctx.Shot("game-focus-results-retry", 400, () => SendSnapshotKey(Key.Tab));
                ctx.Step(300, () =>
                {
                    if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                    if (modManager.IsModActive("autoplay") != ctx.AutoplayWasOn) modManager.ToggleMod("autoplay");
                });
            }
            ctx.Step(0, () =>
            {
                ResetSnapshotFocusScene(ctx);
                skinManager.InterfaceMode.Value = ctx.SavedMode;
                focusEditor?.Dispose();
                VisualSnapshotFixtures.TryDeleteTempDirectory(focusEditorRoot);
            });
        }

        private void AddRatingAndJudgeShots(VisualSnapshotContext ctx)
        {
            // The rating on the live song select: Rhythm Rating at normal speed (the default), with double time chosen, in dark
            // mode, and the official star rating; then the two states a row can have before it is rated, forced because every
            // chart of a snapshot run is rated before the first shot. Last, so the shots above keep their names and numbers.
            void RatingShot(string name, Action enter) => ctx.StillShot($"game-ratings-{name}", 1200, () =>
            {
                ResetSnapshotFocusScene(ctx);
                skinManager.ShowOfficialRatings.Value = false;
                enter();
            });
            RatingShot("rr", () => { });
            RatingShot("rr-double-time", () => SetPlaybackRatePermille(1500));
            RatingShot("rr-half-time-dark", () =>
            {
                skinManager.InterfaceMode.Value = ThemeMode.Dark;
                SetPlaybackRatePermille(750);
            });
            RatingShot("official", () => skinManager.ShowOfficialRatings.Value = true);
            RatingShot("official-double-time", () =>
            {
                skinManager.ShowOfficialRatings.Value = true;
                SetPlaybackRatePermille(1500);
            });
            RatingShot("pending", () => songSelectScreen.RatingOf = d => ShownRating.Pending(shownRatings.Kind));
            RatingShot("official-pending", () =>
            {
                skinManager.ShowOfficialRatings.Value = true;
                songSelectScreen.RatingOf = d => ShownRating.Pending(shownRatings.Kind);
            });
            RatingShot("unrated", () => songSelectScreen.RatingOf = d => ShownRating.Unrated(shownRatings.Kind));
            ctx.Step(0, () =>
            {
                songSelectScreen.RatingOf = shownRatings.Of;
                skinManager.ShowOfficialRatings.Value = false;
                ResetSnapshotFocusScene(ctx);
                skinManager.InterfaceMode.Value = ctx.SavedMode;
            });

            // The Rhythm Judge level: its row in Settings > Timing, and its chip on the results screen of a play at R9. Last, so the
            // shots above keep their names and numbers.
            AddSettingsShot(ctx, "timing-judge", ThemeMode.Light, () =>
            {
                skinManager.ShowOfficialRatings.Value = false;
                settingsScreen.SelectSection(Texts.Settings.SectionTiming());
            });
            ctx.Step(0, () =>
            {
                ResetSnapshotFocusScene(ctx);
                skinManager.InterfaceMode.Value = ctx.SavedMode;
            });
            var (endSet, endDiff) = ctx.EndChart;
            if (endSet != null && endDiff != null && GameplayTimeline.EndOf(endDiff.Notes, endDiff.TypingSections) is TimeSpan judgeEndTime)
            {
                int savedRhythmJudgeLevel = skinManager.RhythmJudgeLevel.Value;
                ctx.Shot("game-results-judge", 2000 + 200 + ResultsDelayMs + ResultsFadeOutMs + ResultsFadeInMs + 800, () =>
                {
                    ResetSnapshotFocusScene(ctx);
                    skinManager.ShowOfficialRatings.Value = false;
                    skinManager.RhythmJudgeLevel.Value = 9;
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    StartGameplay(endSet, endDiff);
                    leadIn?.StartAt(judgeEndTime.TotalMilliseconds - 2000);
                });
                ctx.Step(300, () =>
                {
                    if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                    if (modManager.IsModActive("autoplay") != ctx.AutoplayWasOn) modManager.ToggleMod("autoplay");
                    skinManager.RhythmJudgeLevel.Value = savedRhythmJudgeLevel;
                });
            }
        }

        private void AddKitShapesShot(VisualSnapshotContext ctx)
        {
            // The antialiased shapes and icons of the UI kit on a light and a dark half. After the shots above, so they keep their
            // names and numbers.
            ctx.StillShot("kit-shapes", 600, () => kitShapesSheet = new KitShapesSheet());
            ctx.Step(0, () => kitShapesSheet = null);
        }

        private void AddVolumeControlShots(VisualSnapshotContext ctx)
        {
            // The volume control over the song select (master selected, in light and dark mode), with the music selected, muted, and
            // over a play. It opens the way a player opens it, with Alt+Up through the input stack, and each shot is taken within
            // the second the control stays up. The levels are set to different values so every dial reads differently.
            var savedLevels = (audioManager.MasterVolume.Value, audioManager.MusicVolume.Value, audioManager.HitsoundVolume.Value, audioManager.ButtonVolume.Value);
            void SetLevels(double master, double music, double hitsounds, double buttons)
            {
                audioManager.MasterVolume.Value = master;
                audioManager.MusicVolume.Value = music;
                audioManager.HitsoundVolume.Value = hitsounds;
                audioManager.ButtonVolume.Value = buttons;
            }
            void OpenVolumeControl(params Key[] thenAlt)
            {
                captureVolume = true;
                audioManager.Muted.Value = false;
                inputStack.KeyDown(new TimestampedKeyEvent(Key.Up, true, ModifierKeys.Alt, NowMs()));
                foreach (var key in thenAlt) inputStack.KeyDown(new TimestampedKeyEvent(key, true, ModifierKeys.Alt, NowMs()));
            }
            void VolumeShot(string name, ThemeMode mode, Action? change = null, params Key[] thenAlt)
            {
                // The control from the step before has hidden by now, so the first Alt+Up shows this one instead of changing a level.
                ctx.Step(1150, () => { });
                ctx.Shot($"game-volume-{name}", 500, () =>
                {
                    ResetSnapshotFocusScene(ctx);
                    skinManager.InterfaceMode.Value = mode;
                    SetLevels(70, 60, 80, 50);
                    OpenVolumeControl(thenAlt);
                    change?.Invoke();
                });
            }
            VolumeShot("song-select-light", ThemeMode.Light);
            VolumeShot("song-select-dark", ThemeMode.Dark);
            VolumeShot("music-selected", ThemeMode.Light, thenAlt: Key.Right);
            VolumeShot("muted", ThemeMode.Light, () => audioManager.Muted.Value = true);
            var (volumePlaySet, volumePlayDiff) = ctx.BreakChart.Set != null ? ctx.BreakChart : ctx.PlayChart;
            if (volumePlaySet != null && volumePlayDiff != null)
            {
                double volumePlayAt = VisualSnapshotFixtures.FindLongBreak(volumePlayDiff)?.Start.TotalMilliseconds + 200 ?? 0.0;
                ctx.Step(700, () =>
                {
                    ResetSnapshotFocusScene(ctx);
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    StartGameplay(volumePlaySet, volumePlayDiff);
                    leadIn?.StartAt(volumePlayAt);
                });
                ctx.Step(1150, () => { });
                ctx.Shot("game-volume-gameplay", 500, () =>
                {
                    SetLevels(70, 60, 0, 100);
                    OpenVolumeControl();
                });
                ctx.Step(300, () =>
                {
                    if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                    if (modManager.IsModActive("autoplay") != ctx.AutoplayWasOn) modManager.ToggleMod("autoplay");
                });
            }
            ctx.Step(0, () =>
            {
                captureVolume = false;
                audioManager.Muted.Value = false;
                SetLevels(savedLevels.Item1, savedLevels.Item2, savedLevels.Item3, savedLevels.Item4);
                skinManager.InterfaceMode.Value = ctx.SavedMode;
            });
        }

        private void AddMusicPlayerShots(VisualSnapshotContext ctx)
        {
            // The music player in the top bar of the game's own song select: playing and paused with the real music, loading,
            // and with nothing to play (the last two are fixed models, since the loading state lasts a few frames), and the seek
            // bar held at 60%. Last, so the shots above keep their names and numbers.
            void PlayerShot(string name, Action enter) => ctx.StillShot($"game-player-{name}", 1200, () =>
            {
                ResetSnapshotFocusScene(ctx);
                enter();
            });
            PlayerShot("playing", () => { });
            PlayerShot("paused", TogglePlayerPause);
            ctx.Step(0, () =>
            {
                if (currentTrack is { } track && songMusic.Paused) songMusic.Resume(track);
            });
            PlayerShot("loading", () =>
            {
                var shown = highlighted?.Set ?? currentBeatmapSet;
                var chart = highlighted?.Difficulty ?? currentDifficulty;
                snapshotPlayer = new NowPlaying(shown?.TitleOf(chart) ?? "", shown?.ArtistOf(chart) ?? "", 0, 0, MusicPlayerState.Loading, CanPrevious: true, CanNext: true);
            });
            PlayerShot("nothing", () => snapshotPlayer = new NowPlaying("", "", 0, 0, MusicPlayerState.NothingToPlay, CanPrevious: false, CanNext: false));
            // The seeking shot reads the seek bar of the last frame, so a frame with the real model is drawn first.
            ctx.Step(300, () => snapshotPlayer = null);
            PlayerShot("seeking", () =>
            {
                if (songSelectScreen.RectOf(SongSelectHit.SeekAction) is not { } bar) return;
                var at = new Vector2(bar.X + 8f + (bar.Width - 16f) * 0.6f, bar.Y + bar.Height / 2f);
                songSelectScreen.PointerMoved(at, NowMs());
                songSelectScreen.PressSeek(at);
            });
            ctx.Step(0, () =>
            {
                songSelectScreen.CancelPointer();
                ResetSnapshotFocusScene(ctx);
            });
        }

        private void AddOdOverrideAndJudgeShots(VisualSnapshotContext ctx)
        {
            // The OD override: its row in the mod menu with the mod off, on and being typed in, and the row's absence in Rhythm Rating
            // mode; then song select and the results of a short play with it active. Last, so the shots above keep their names and
            // numbers. Each group ends by putting the rating mode, the mods and the override back.
            bool savedOfficial = skinManager.ShowOfficialRatings.Value;
            void RestoreOdOverride()
            {
                if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                ResetSnapshotFocusScene(ctx);
                modManager.SetOd(OdOverrideMod.DefaultValue);
                skinManager.ShowOfficialRatings.Value = savedOfficial;
                skinManager.InterfaceMode.Value = ctx.SavedMode;
            }
            void OdModsShot(string name, bool official, Action choose) => ctx.Shot($"game-mods-od-{name}", 900, () =>
            {
                ResetSnapshotFocusScene(ctx);
                skinManager.ShowOfficialRatings.Value = official;
                choose();
                modSelect.Open();
            });
            OdModsShot("off", official: true, () => { });
            // 10.5 gives the widest chip the row can show; the row is focused, so the hint strip offers "→ Edit OD".
            ctx.Shot("game-mods-od-on", 900, () =>
            {
                ResetSnapshotFocusScene(ctx);
                skinManager.ShowOfficialRatings.Value = true;
                modManager.SetOd(10.5);
                modManager.ToggleMod(OdOverrideMod.Id);
                modSelect.Open();
                SendSnapshotKey(Key.Down, times: 5);
            });
            // Down past the five mods above the row, then Right starts the field with its value selected, and a value is typed over it.
            ctx.Step(200, () =>
            {
                ResetSnapshotFocusScene(ctx);
                skinManager.ShowOfficialRatings.Value = true;
                modManager.SetOd(10.5);
                modManager.ToggleMod(OdOverrideMod.Id);
                modSelect.Open();
                SendSnapshotKey(Key.Down, times: 5);
                SendSnapshotKey(Key.Right);
            });
            ctx.Step(200, () =>
            {
                foreach (char c in "8.7") inputQueue.EnqueueText(c, NowMs());
            });
            ctx.Shot("game-mods-od-typing", 600, () => { });
            OdModsShot("rr", official: false, () => modManager.ToggleMod(OdOverrideMod.Id));
            ctx.Step(0, RestoreOdOverride);

            // Song select with the override at 8.5: every chart is rated at it (the stars, the details tile's OD).
            ctx.Shot("game-od-song-select", 1500, () =>
            {
                ResetSnapshotFocusScene(ctx);
                skinManager.ShowOfficialRatings.Value = true;
                modManager.SetOd(8.5);
                modManager.ToggleMod(OdOverrideMod.Id);
                // Visual snapshots rate everything here instead of in the background, so no shot depends on how far the background got.
                foreach (var set in loadedBeatmaps)
                {
                    foreach (var difficulty in set.Difficulties) odRatings.RateNow(difficulty);
                }
            });
            ctx.Step(0, RestoreOdOverride);

            // The results of a short autoplay play, from the start to the last note, judged at OD 10.5: the chip and the pp.
            var (odPlaySet, odPlayDiff) = FirstChart(d => d.Notes.Count >= 20 && GameplayTimeline.EndOf(d.Notes, d.TypingSections) <= TimeSpan.FromSeconds(14));
            if (odPlaySet != null && odPlayDiff != null && GameplayTimeline.EndOf(odPlayDiff.Notes, odPlayDiff.TypingSections) is TimeSpan odPlayEnd)
            {
                ctx.Shot("game-od-results", ctx.LeadInMs + odPlayEnd.TotalMilliseconds + 600 + ResultsDelayMs + ResultsFadeOutMs + ResultsFadeInMs + 800, () =>
                {
                    ResetSnapshotFocusScene(ctx);
                    skinManager.ShowOfficialRatings.Value = true;
                    modManager.SetOd(10.5);
                    modManager.ToggleMod(OdOverrideMod.Id);
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    StartGameplay(odPlaySet, odPlayDiff);
                });
                ctx.Step(300, () =>
                {
                    RestoreOdOverride();
                    if (modManager.IsModActive("autoplay") != ctx.AutoplayWasOn) modManager.ToggleMod("autoplay");
                });
            }

            // Rhythm Judge and OD override in both places: Settings > Timing in Rhythm Rating mode (the OD rows dimmed) and in official mode
            // (the Rhythm Judge row dimmed, and the value row while the override is off), then the mod menu in Rhythm Rating mode with its
            // Rhythm Judge row focused. Last, so the shots above keep their names and numbers.
            AddSettingsShot(ctx, "timing-od-rr", ThemeMode.Light, () =>
            {
                skinManager.ShowOfficialRatings.Value = false;
                settingsScreen.SelectSection(Texts.Settings.SectionTiming());
            });
            AddSettingsShot(ctx, "timing-od-official", ThemeMode.Light, () =>
            {
                skinManager.ShowOfficialRatings.Value = true;
                settingsScreen.SelectSection(Texts.Settings.SectionTiming());
            });
            ctx.Step(0, RestoreOdOverride);
            ctx.Shot("game-mods-judge-focused", 900, () =>
            {
                ResetSnapshotFocusScene(ctx);
                skinManager.ShowOfficialRatings.Value = false;
                modSelect.Open();
                // Down past the five mods above the row.
                SendSnapshotKey(Key.Down, times: 5);
            });
            // The same row with its list open, Enter having opened it on the current level.
            ctx.Shot("game-mods-judge-list-open", 900, () =>
            {
                ResetSnapshotFocusScene(ctx);
                skinManager.ShowOfficialRatings.Value = false;
                modSelect.Open();
                SendSnapshotKey(Key.Down, times: 5);
                SendSnapshotKey(Key.Enter);
            });
            ctx.Step(0, RestoreOdOverride);
        }

        private void AddVsrgAndRulesetShots(VisualSnapshotContext ctx)
        {
            var gallery = ctx.Gallery;

            // VSRG and ruleset shots, appended last so every earlier Typing shot keeps its name, number, and pixels.
            List<BeatmapSet>? savedLibrary = null;
            BeatmapSet? savedSet = null;
            BeatmapDifficulty? savedDiff = null;
            string? vsrgEditorRoot = null;
            SkinEditorScreen? vsrgEditor = null;
            string? rulesetRoot = null;
            var gameRulesetManager = rulesetManager;
            var gameRulesetCompare = rulesetCompare;
            var gameRulesetEditor = rulesetEditor;
            RulesetEntry? customRuleset = null;
            var set4k = VisualSnapshotFixtures.BuildSyntheticVsrgSnapshotSet("Midnight Pulse", "4K Hyper", keyCount: 4, scratchMask: 0UL);
            var set7k = VisualSnapshotFixtures.BuildSyntheticVsrgSnapshotSet("Skyline Cascade", "7K Another", keyCount: 7, scratchMask: 0UL);
            var set8k = VisualSnapshotFixtures.BuildSyntheticVsrgSnapshotSet("Turntable Horizon", "7K+1 Another", keyCount: 8, scratchMask: 1UL << 0);

            ctx.StillShot("vsrg-4k-song-select", 1200, () =>
            {
                ResetSnapshotFocusScene(ctx);
                CloseRulesetScreens();
                savedLibrary ??= loadedBeatmaps.ToList();
                savedSet ??= chartList.SelectedSet;
                savedDiff ??= chartList.SelectedDifficulty;
                loadedBeatmaps = savedLibrary.Concat(new[] { set4k, set7k, set8k }).ToList();
                keymodeTabs.Rebuild(loadedBeatmaps);
                keymodeTabs.SelectKeymode(KeymodeKey.Vsrg(4));
                ApplyActiveKeymodeSwitch();
                chartList.Select(set4k, set4k.Difficulties[0]);
                songSelectScreen.Reset();
            });
            ctx.Step(0, () =>
            {
                if (savedLibrary == null) return;
                loadedBeatmaps = savedLibrary;
                savedLibrary = null;
                keymodeTabs.Rebuild(loadedBeatmaps, savedDiff == null ? null : PlayKeymodeOf(savedDiff));
                PublishKeymodeTabSnapshot();
                modManager.ActiveMode = keymodeTabs.ActiveMode;
                RefreshSongSelectRulesetSnapshot();
                if (keymodeTabs.ActiveKeymode is KeymodeKey restoredKm)
                {
                    var context = new SearchContext { DateAddedOf = dateAdded.Get, RatingOf = d => shownRatings.Of(d).SearchValue };
                    var found = ChartSearch.Run("", searchSort, loadedBeatmaps, context, restoredKm, keymodeTabs.Choices);
                    chartList.PopulateFiltered(found.Select(f => (f.Set, f.Difficulties)), chooses: true);
                    searchMatches = found.Sum(f => f.Difficulties.Count);
                    listedBySearch = true;
                    if (savedSet != null && savedDiff != null && keymodeTabs.Choices.Shows(restoredKm, savedDiff))
                        chartList.Select(savedSet, savedDiff);
                }
                else
                {
                    chartList.PopulateBeatmaps(loadedBeatmaps, savedDiff);
                }
                songSelectScreen.Reset();
            });

            ctx.Shot("vsrg-7k-playfield", 600, () =>
            {
                ResetSnapshotFocusScene(ctx);
                CloseRulesetScreens();
                if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                StartGameplay(set7k, set7k.Difficulties[0]);
                leadIn?.StartAt(1850.0);
            });
            ctx.Shot("vsrg-8k-playfield", 600, () =>
            {
                ResetSnapshotFocusScene(ctx);
                CloseRulesetScreens();
                if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                StartGameplay(set8k, set8k.Difficulties[0]);
                leadIn?.StartAt(1850.0);
            });
            ctx.Step(300, () =>
            {
                if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                if (modManager.IsModActive("autoplay") != ctx.AutoplayWasOn) modManager.ToggleMod("autoplay");
            });

            ctx.StillShot("vsrg-skin-editor", 1200, () =>
            {
                ResetSnapshotFocusScene(ctx);
                CloseRulesetScreens();
                ctx.GalleryMode ??= gallery.Mode;
                ctx.GalleryAccent ??= gallery.Accent;
                gallery.IsOpen = false;
                gallery.SkinName = UiSkinLoader.DefaultName;
                gallery.Accent = AccentSource.Preset;
                skinManager.InterfaceMode.Value = ThemeMode.Light;
                if (vsrgEditor == null)
                {
                    vsrgEditorRoot = Path.Combine(Path.GetTempPath(), "openrt-vsrg-skin-snapshot-" + Guid.NewGuid().ToString("N"));
                    vsrgEditor = VisualSnapshotFixtures.BuildVsrgSkinEditorSnapshot(vsrgEditorRoot);
                }
                OpenSettings();
                skinEditor = vsrgEditor;
                skinEditorOpen = true;
                vsrgEditor.SelectPage(Texts.Skins.LaneColoursPage());
            });

            void EnsureRulesetScreens()
            {
                if (rulesetRoot != null) return;
                rulesetRoot = Path.Combine(Path.GetTempPath(), "openrt-ruleset-snapshot-" + Guid.NewGuid().ToString("N"));
                var bundle = VisualSnapshotFixtures.CreateRulesetSnapshotScreens(rulesetRoot, focusVisibility, skinManager.ColourPickerMode);
                customRuleset = bundle.CustomRuleset;
                rulesetCompare = bundle.Compare;
                rulesetEditor = bundle.Editor;
                rulesetManager = bundle.Manager;
            }
            ctx.StillShot("ruleset-manager", 1200, () =>
            {
                ResetSnapshotFocusScene(ctx);
                skinManager.InterfaceMode.Value = ThemeMode.Light;
                EnsureRulesetScreens();
                rulesetEditor.Close();
                rulesetCompare.Close();
                rulesetManager.Open(RulesetModeFilter.All);
            });
            ctx.StillShot("ruleset-editor", 1200, () =>
            {
                ResetSnapshotFocusScene(ctx);
                skinManager.InterfaceMode.Value = ThemeMode.Light;
                EnsureRulesetScreens();
                rulesetCompare.Close();
                rulesetManager.Close();
                if (customRuleset != null)
                {
                    rulesetEditor.Open(customRuleset.Id);
                    rulesetEditor.SelectSpoke(RulesetEditorSpoke.TimingWindows);
                }
            });
            ctx.StillShot("ruleset-compare", 1200, () =>
            {
                ResetSnapshotFocusScene(ctx);
                skinManager.InterfaceMode.Value = ThemeMode.Light;
                EnsureRulesetScreens();
                rulesetEditor.Close();
                rulesetManager.Close();
                rulesetCompare.Open(RulesetLibrary.IdVsrgContinuousJ4, RulesetLibrary.IdVsrgTimedOd9);
            });
            ctx.Step(0, () =>
            {
                CloseRulesetScreens();
                rulesetManager = gameRulesetManager;
                rulesetCompare = gameRulesetCompare;
                rulesetEditor = gameRulesetEditor;
                CloseSettings();
                skinEditor = ctx.GameEditor;
                skinManager.InterfaceMode.Value = ctx.SavedMode;
                if (ctx.GalleryMode is { } restoredMode) gallery.Mode = restoredMode;
                if (ctx.GalleryAccent is { } restoredAccent) gallery.Accent = restoredAccent;
                vsrgEditor?.Dispose();
                VisualSnapshotFixtures.TryDeleteTempDirectory(vsrgEditorRoot);
                VisualSnapshotFixtures.TryDeleteTempDirectory(rulesetRoot);
            });
        }
    }
}
