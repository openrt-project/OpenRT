using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Graphics;
using OpenRT.Storyboards;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;

namespace OpenRT
{
    // The game's side of the settings over a paused play: the playfield makes room for them and follows what they change.
    public partial class Game
    {
        // How dark the play goes under the settings: light enough to judge the playfield by, unlike under the pause menu.
        private const float SettingsOverPlayDimming = 0.12f;

        // The room left on both sides of the playfield, on the 1080p canvas; the settings' soft shadow fits in it.
        private const float SettingsOverPlayGap = 26f;

        private sealed record WindowShape(uint Width, uint Height);

        // The window shape a visual snapshot is taken in, for shots of another shape than the window's; null for its own.
        private volatile WindowShape? snapshotShape;

        /// <summary>The window's size in window units, which a play is laid out in.</summary>
        private Vector2 PlayWindow => snapshotShape is { } shape ? new Vector2(shape.Width, shape.Height) : renderer.WindowSize;

        /// <summary>Draws the frame of a capture, in its own window shape where it has one (draw thread).</summary>
        private void DrawCapture(OffscreenTarget target)
        {
            var window = renderer.WindowSize;
            if (snapshotShape != null) renderer.Resize(target.Width, target.Height);
            try
            {
                DrawFrame(target.Framebuffer);
            }
            finally
            {
                if (renderer.WindowSize != window) renderer.Resize(window.X, window.Y);
            }
        }

        /// <summary>
        /// Stands a play that has had no tick yet at <paramref name="atMs"/> of its chart, so that a visual snapshot shows that
        /// moment; nothing is judged (update thread).
        /// </summary>
        private void StandPlayAt(double atMs)
        {
            leadIn?.StartAt(atMs);
            Volatile.Write(ref gameplayTimeMs, atMs);
            playfield.ShowAt(atMs);
        }

        /// <summary>
        /// Hands the paused lanes what the settings now say about their look (update thread). A play is otherwise drawn as
        /// the lane settings stood when it started.
        /// </summary>
        private void ShowLaneSettings(VsrgGameMode lanes)
        {
            if (currentDifficulty == null) return;
            var keymode = lanes.Keymode;
            var chosen = vsrgSettings.Resolve(keymode);
            lanes.ShowWith(chosen.ScrollSpeedPxPerSec, chosen.Upscroll, chosen.ScratchSide, chosen.PlayerReceptorPosition,
                chosen.SplitPlayfield, skinManager.VisualOffset.Value, () => vsrgSettings.GetKeybindMap(keymode));
        }

        /// <summary>
        /// The paused play with the settings open over it (draw thread): the song's background, the playfield in the part the
        /// settings leave free, and the panel or the page at the window's left edge. The pause menu, the HUD in the corners
        /// and what a play lays over its middle are left out.
        /// </summary>
        private void DrawSettingsOverPlay(StoryboardRenderer? sbRenderer, StoryboardFrameState? sbState)
        {
            var gallery = skinGallery!;
            // Read once: the update thread can switch between page and panel while the frame is drawn.
            bool page = settingsOpen;
            // The storyboard's background layer is part of the song's background. What it does with the playfield, and its
            // layers over it, would move or hide what the settings are about.
            if (sbRenderer != null && sbState != null) PlayfieldDrawable.DrawStoryboardBackdrop(renderer, sbRenderer, sbState);

            float width = renderer.ViewportWidth, height = renderer.ViewportHeight;
            float canvasScale = VeldridRenderer.Letterbox(width, height, SettingsSidebar.CanvasWidth, SettingsSidebar.CanvasHeight).Scale;
            var mode = activeGameMode as VsrgGameMode;
            PlayExtent extent;
            if (mode != null)
            {
                extent = mode.VsrgPlayfield.ExtentFor((int)MathF.Round(width), (int)MathF.Round(height));
            }
            else
            {
                extent = playfield.ExtentFor(renderer);
                float half = typingBoxes.WidestDrawn * canvasScale / 2f;
                if (half > 0f) extent = extent.Including(width / 2f - half, width / 2f + half);
            }
            var placement = PlayPlacement.Beside(new Vector2(width, height),
                (page ? SettingsScreen.PageWidth : SettingsSidebar.PanelWidth) * canvasScale, SettingsOverPlayGap * canvasScale, extent);

            var hud = mode != null ? mode.VsrgPlayfield.ScoreHUD : playfield.ScoreHUD;
            renderer.SetPlacement(placement.Scale, placement.Offset);
            // A shrunk picture ends inside the window, and what the playfield draws past its top and bottom must end there too.
            renderer.PushScissor(new RectangleF(-3f * width, 0f, 7f * width, height));
            hud.Hidden = true;
            try
            {
                if (mode != null)
                {
                    mode.Draw(renderer, Volatile.Read(ref gameplayTimeMs));
                }
                else
                {
                    playfield.Draw(renderer);
                    DrawTypingSections();
                }
            }
            finally
            {
                hud.Hidden = false;
                renderer.PopScissor();
                renderer.ResetPlacement();
            }
            renderer.DrawQuad(Quad.FromRectangle(0f, 0f, width, height), new Colour4(0f, 0f, 0f, SettingsOverPlayDimming));

            // A play started again that waits for its sounds is black behind the settings too, and the card that says so stands
            // with the playfield, in the part the settings leave free.
            // Once the sounds are there the paused play shows, though the retry's black waits for the play to resume.
            if (awaitingSounds && RetryLook.Of(retry.Peek(HoldClockMs(NowMs()))) is { UnderOverlays: true } waiting)
            {
                DrawDarkening(waiting.Black);
                renderer.SetPlacement(placement.Scale, placement.Offset);
                DrawSoundWait(skinManager.CurrentSkin.Value);
                renderer.ResetPlacement();
            }

            var images = gallery.Images(renderer);
            var backdrop = songSelectScreen.ThemeChart(currentBeatmapSet, currentDifficulty, images);
            if (page) settingsScreen.Draw(renderer, gallery.Theme(), images, backdrop, overPlay: true);
            else settingsSidebar.Draw(renderer, gallery.Theme(), images, backdrop, overPlay: true);
            renderer.ResetViewport();
        }

        /// <summary>
        /// The visual snapshots of the settings over a paused play: a typing chart and lane charts of 4, 7 and the most keys
        /// under the panel, in the window's own shape and in a 4:3 one, and one under the page. The charts are made up, so
        /// every computer has them, and each play stands at the same moment; a library song gives the picture behind them.
        /// </summary>
        private void AddSettingsOverPlayShots(Action<string, double, Action> stillShot, Action resetScene)
        {
            const double at = 2000.0;
            var tall = new WindowShape(1440, 1080);
            var (pictureSet, _) = FirstChart(_ => true);
            // A set the library only lists has its picture still packed.
            if (pictureSet != null) RtmParser.ExtractMedia(pictureSet, ChartLibrary.MediaDirectory(dataRoot));
            var savedMode = skinManager.InterfaceMode.Value;

            void Leave()
            {
                if (settingsSidebarOpen) CloseSettingsSidebar();
                if (settingsOpen) CloseSettings();
                if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                snapshotShape = null;
                skinManager.InterfaceMode.Value = savedMode;
            }

            void Over(string name, GameMode gameMode, int keys, WindowShape? shape, bool page)
            {
                stillShot(name, 1500, () =>
                {
                    resetScene();
                    skinManager.InterfaceMode.Value = ThemeMode.Dark;
                    var (set, difficulty) = MadeUpChart(pictureSet, gameMode, keys, at);
                    StartGameplay(set, difficulty);
                    // The play stops before its first tick, so it is told the moment it stands at.
                    StandPlayAt(at);
                    snapshotShape = shape;
                    var section = gameMode == GameMode.Vsrg ? SettingsSectionId.LaneModes : SettingsSectionId.TypingKeyboard;
                    if (page)
                    {
                        OpenSettings();
                        settingsScreen.SelectSection(section);
                    }
                    else
                    {
                        OpenSettingsSidebar();
                        settingsSidebar.SelectSection(section);
                    }
                    focusVisibility.NotePointerPress();
                });
                snapshotSteps.Add((null, 300, Leave));
            }

            foreach (var (suffix, shape) in new (string, WindowShape?)[] { ("", null), ("-4x3", tall) })
            {
                Over($"game-settings-over-typing{suffix}", GameMode.Typing, KeymodeKey.Typing.KeyCount, shape, page: false);
                foreach (int keys in new[] { 4, 7, KeymodeKey.MaxVsrgKeyCount })
                    Over($"game-settings-over-{keys}k{suffix}", GameMode.Vsrg, keys, shape, page: false);
            }
            Over("game-settings-page-over-4k", GameMode.Vsrg, 4, null, page: true);
        }

        // A short chart whose notes surround atMs: taps coming up and one hold under way.
        private static (BeatmapSet Set, BeatmapDifficulty Difficulty) MadeUpChart(BeatmapSet? picture, GameMode mode, int keys, double atMs)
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
    }
}
