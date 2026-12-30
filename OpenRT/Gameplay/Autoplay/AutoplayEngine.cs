using System;
using System.Collections.Generic;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Gameplay.Typing;

namespace OpenRT.Gameplay.Autoplay
{
    public class AutoplayEngine
    {
        private readonly PlayfieldDrawable playfield;
        private readonly AudioManager audioManager;
        private readonly ScoreProcessor scoreProcessor;

        private BeatmapDifficulty? activeDifficulty;
        private readonly HashSet<HitNote> activeHolds = new();

        public bool IsEnabled { get; set; } = true;

        public AutoplayEngine(PlayfieldDrawable playfield, AudioManager audioManager, ScoreProcessor scoreProcessor)
        {
            this.playfield = playfield;
            this.audioManager = audioManager;
            this.scoreProcessor = scoreProcessor;
        }

        public void SetDifficulty(BeatmapDifficulty difficulty)
        {
            activeDifficulty = difficulty;
            activeHolds.Clear();
            foreach (var n in difficulty.Notes)
            {
                n.ResetPlayState();
            }
        }

        /// <summary>
        /// Types every character of each open typing section that is due at <paramref name="currentTime"/>, in order, at the
        /// moment its schedule puts it (<see cref="TypingText.AutoplayCharTimeMs"/>), so a section is complete before its end.
        /// Call it before the playfield's own update: that update times out a section whose end the clock has passed, and a
        /// frame that spans a section's last characters and its end must still type them.
        /// </summary>
        public void UpdateTyping(double currentTime)
        {
            if (!IsEnabled) return;

            foreach (var section in playfield.Typing.Sections)
            {
                // Paced to the deadline, which is the next section's start when that comes before the end.
                double charsPerSecond = TypingText.AutoplayCharsPerSecond(section.Text.Length, section.DeadlineMs - section.StartMs);
                while (section.Progress is { IsJudged: false } progress && progress.Correct < section.Text.Length)
                {
                    double due = TypingText.AutoplayCharTimeMs(section.StartMs, progress.Correct, charsPerSecond);
                    if (due > currentTime) break;
                    playfield.Typing.Type(section.Text[progress.Correct], due);
                    // A character the section did not take (its window was over) must not be offered again and again.
                    if (section.Progress.Correct == progress.Correct) break;
                }
            }
        }

        public void Update(double currentTime)
        {
            if (!IsEnabled || activeDifficulty == null) return;

            for (int i = 0; i < activeDifficulty.Notes.Count; i++)
            {
                var note = activeDifficulty.Notes[i];

                // 1. Note Hit Trigger (Tap / Hold Start / Typing)
                if (!note.Hit && currentTime >= note.StartTime.TotalMilliseconds)
                {
                    note.Hit = true;
                    note.HitTimeMs = note.StartTime.TotalMilliseconds;
                    playfield.Keyboard.PressKey(note.Key);

                    // Apply Marvelous Judgment (0.0ms error) - triggers hitsound in PlayfieldDrawable
                    scoreProcessor.ApplyJudgment(HitResult.Marvelous, 0.0, currentTime, note.Key, note);

                    if (note.Type == NoteType.Hold)
                    {
                        note.Holding = true;
                        activeHolds.Add(note);
                    }
                }

                // 2. Tap release after 80ms
                if (note.Hit && note.Type != NoteType.Hold && currentTime >= note.StartTime.TotalMilliseconds + 80.0)
                {
                    playfield.Keyboard.ReleaseKey(note.Key);
                }
            }

            // 3. Process active holds
            var holdsCopy = new List<HitNote>(activeHolds);
            foreach (var hold in holdsCopy)
            {
                if (currentTime >= hold.EffectiveEndTime.TotalMilliseconds)
                {
                    hold.Holding = false;
                    hold.ReleaseTimeMs = hold.EffectiveEndTime.TotalMilliseconds;
                    activeHolds.Remove(hold);
                    playfield.Keyboard.ReleaseKey(hold.Key);
                    playfield.SettleHoldSound(hold);

                    // Rhythm Judge and Official RT judge the release too.
                    if (scoreProcessor.ActiveRhythmJudgeLevel != null || scoreProcessor.ActiveOfficialRtMode)
                        scoreProcessor.ApplyJudgment(
                            scoreProcessor.ActiveOfficialRtMode ? HitResult.Perfect : HitResult.Marvelous,
                            0.0,
                            currentTime,
                            hold.Key,
                            hold,
                            isRelease: true);
                }
            }
        }
    }
}
