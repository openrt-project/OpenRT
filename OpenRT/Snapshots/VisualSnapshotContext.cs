using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT
{
    /// <summary>
    /// Shared step registration and saved baseline state carried across visual snapshot group builders.
    /// </summary>
    internal sealed class VisualSnapshotContext
    {
        private readonly List<(string? Shot, double WaitMs, Action Enter)> steps;
        private readonly HashSet<int> settleSteps;
        private int number = 1;

        public VisualSnapshotContext(
            List<(string? Shot, double WaitMs, Action Enter)> steps,
            HashSet<int> settleSteps,
            string? filter,
            SkinGallery gallery,
            ThemeMode savedMode,
            SkinEditorScreen gameEditor,
            string savedShape,
            bool autoplayWasOn,
            double leadInMs,
            bool savedShowMarvelous,
            string savedBackgroundColour,
            double savedBackgroundDim,
            string backgroundColourRow,
            int savedAudioOffset)
        {
            this.steps = steps;
            this.settleSteps = settleSteps;
            Filter = filter;
            Gallery = gallery;
            SavedMode = savedMode;
            GameEditor = gameEditor;
            SavedShape = savedShape;
            AutoplayWasOn = autoplayWasOn;
            LeadInMs = leadInMs;
            SavedShowMarvelous = savedShowMarvelous;
            SavedBackgroundColour = savedBackgroundColour;
            SavedBackgroundDim = savedBackgroundDim;
            BackgroundColourRow = backgroundColourRow;
            SavedAudioOffset = savedAudioOffset;
        }

        public string? Filter { get; }
        public SkinGallery Gallery { get; }
        public ThemeMode SavedMode { get; }
        public ThemeMode? GalleryMode { get; set; }
        public AccentSource? GalleryAccent { get; set; }
        public SkinEditorScreen GameEditor { get; }
        public string SavedShape { get; }
        public bool AutoplayWasOn { get; }
        public double LeadInMs { get; }
        public bool SavedShowMarvelous { get; }
        public string SavedBackgroundColour { get; }
        public double SavedBackgroundDim { get; }
        public string BackgroundColourRow { get; }
        public int SavedAudioOffset { get; }

        public (BeatmapSet? Set, BeatmapDifficulty? Difficulty) PlayChart { get; set; }
        public (BeatmapSet? Set, BeatmapDifficulty? Difficulty) JudgmentChart { get; set; }
        public (BeatmapSet? Set, BeatmapDifficulty? Difficulty) BreakChart { get; set; }
        public (BeatmapSet? Set, BeatmapDifficulty? Difficulty) EndChart { get; set; }

        public int NextShotNumber => number;

        public void Step(double waitMs, Action enter) => steps.Add((null, waitMs, enter));

        // A filtered-out shot still runs its step, so later steps start from the same state and keep their numbers.
        public void Shot(string name, double waitMs, Action enter, bool settles = false)
        {
            string shot = $"{number++:00}-{name}";
            bool wanted = Filter == null || shot.Contains(Filter, StringComparison.OrdinalIgnoreCase);
            if (wanted && settles) settleSteps.Add(steps.Count);
            steps.Add((wanted ? shot : null, wanted ? waitMs : 0, enter));
        }

        // A shot of a screen that stands still: taken once the screen is idle, with the wait as its upper limit. Shots of motion
        // or of a timed moment (gameplay, results, toasts, the volume card, hold meters, typing, a glide) use Shot and wait out their time.
        public void StillShot(string name, double waitMs, Action enter) => Shot(name, waitMs, enter, settles: true);
    }
}
