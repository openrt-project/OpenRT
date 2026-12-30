using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;

namespace OpenRT.Rating.Official
{
    /// <summary>
    /// A note as the game hands it to the official formulas. Times are in seconds, as the game's chart
    /// parser produces them; the formulas convert to milliseconds themselves.
    /// </summary>
    /// <param name="Key">The key, compared exactly against the formulas' keyboard layout.</param>
    /// <param name="Type">The note type string, compared exactly: only "tap" and "hold" are rated.</param>
    /// <param name="StartTime">Seconds from the start of the audio, after any speed change.</param>
    /// <param name="EndTime">Seconds, after any speed change; null when the chart gives none.</param>
    public readonly record struct OfficialFormulaNote(string Key, string Type, double StartTime, double? EndTime);

    /// <summary>A typing section as the game hands it to the official formulas, times in seconds.</summary>
    public readonly record struct OfficialFormulaTypingSection(string Text, double StartTime, double EndTime);

    /// <summary>
    /// The chart data the official formulas read: the <c>scoreData</c> the game passes to
    /// <c>calculate</c>, reduced to the fields the formulas use.
    /// </summary>
    public sealed class OfficialFormulaInput
    {
        public IReadOnlyList<OfficialFormulaNote> Notes { get; }
        public IReadOnlyList<OfficialFormulaTypingSection> TypingSections { get; }

        /// <summary>The overall difficulty after clamping and any speed or rate change.</summary>
        public double OverallDifficulty { get; }

        public OfficialFormulaInput(
            IReadOnlyList<OfficialFormulaNote> notes,
            IReadOnlyList<OfficialFormulaTypingSection> typingSections,
            double overallDifficulty)
        {
            Notes = notes ?? throw new ArgumentNullException(nameof(notes), "ERR_OFFICIAL_INPUT_INVALID: notes is null");
            TypingSections = typingSections ?? throw new ArgumentNullException(nameof(typingSections), "ERR_OFFICIAL_INPUT_INVALID: typingSections is null");
            OverallDifficulty = overallDifficulty;
        }

        /// <summary>
        /// Builds the input for a chart played with <paramref name="mods"/>: note and typing-section times
        /// divided by the speed multiplier and the overall difficulty shifted for the speed.
        /// </summary>
        /// <exception cref="ArgumentNullException"><c>ERR_OFFICIAL_DIFFICULTY_NULL</c>: no difficulty.</exception>
        /// <exception cref="InvalidOperationException"><c>ERR_OFFICIAL_DIFFICULTY_NOT_LOADED</c>: the notes have not been read from the archive.</exception>
        public static OfficialFormulaInput FromDifficulty(BeatmapDifficulty difficulty, OfficialMods mods)
        {
            RequireLoaded(difficulty);
            return FromDifficulty(difficulty, mods, difficulty.OverallDifficulty);
        }

        /// <summary>
        /// Like <see cref="FromDifficulty(BeatmapDifficulty, OfficialMods)"/>, with <paramref name="overallDifficulty"/> (an OD
        /// override) in place of the chart's own. A speed mod transforms it as it transforms the chart's.
        /// </summary>
        /// <exception cref="ArgumentNullException"><c>ERR_OFFICIAL_DIFFICULTY_NULL</c>: no difficulty.</exception>
        /// <exception cref="InvalidOperationException"><c>ERR_OFFICIAL_DIFFICULTY_NOT_LOADED</c>: the notes have not been read from the archive.</exception>
        public static OfficialFormulaInput FromDifficulty(BeatmapDifficulty difficulty, OfficialMods mods, double overallDifficulty)
        {
            RequireLoaded(difficulty);
            double speed = OfficialModTransforms.SpeedMultiplier(mods);
            return Build(
                difficulty,
                noteSpeed: speed,
                typingSpeed: speed,
                OfficialModTransforms.TransformOverallDifficulty(overallDifficulty, mods));
        }

        /// <summary>
        /// Builds the input for a chart played at playback <paramref name="rate"/>: note times,
        /// typing-section times, and overall difficulty are all scaled consistently for the speed.
        /// </summary>
        /// <exception cref="ArgumentNullException"><c>ERR_OFFICIAL_DIFFICULTY_NULL</c>: no difficulty.</exception>
        /// <exception cref="InvalidOperationException"><c>ERR_OFFICIAL_DIFFICULTY_NOT_LOADED</c>: the notes have not been read from the archive.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><c>ERR_OFFICIAL_RATE_INVALID</c>: the rate is not a positive finite number.</exception>
        public static OfficialFormulaInput FromDifficulty(BeatmapDifficulty difficulty, double rate)
        {
            RequireLoaded(difficulty);
            return FromDifficulty(difficulty, rate, difficulty.OverallDifficulty);
        }

        /// <summary>
        /// Like <see cref="FromDifficulty(BeatmapDifficulty, double)"/>, with <paramref name="overallDifficulty"/>
        /// (an OD override) in place of the chart's own.
        /// </summary>
        /// <exception cref="ArgumentNullException"><c>ERR_OFFICIAL_DIFFICULTY_NULL</c>: no difficulty.</exception>
        /// <exception cref="InvalidOperationException"><c>ERR_OFFICIAL_DIFFICULTY_NOT_LOADED</c>: the notes have not been read from the archive.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><c>ERR_OFFICIAL_RATE_INVALID</c>: the rate is not a positive finite number.</exception>
        public static OfficialFormulaInput FromDifficulty(BeatmapDifficulty difficulty, double rate, double overallDifficulty)
        {
            RequireLoaded(difficulty);
            if (!double.IsFinite(rate) || rate <= 0)
                throw new ArgumentOutOfRangeException(nameof(rate), rate, "ERR_OFFICIAL_RATE_INVALID: the rate must be a positive finite number");

            return Build(
                difficulty,
                noteSpeed: rate,
                typingSpeed: rate,
                OfficialModTransforms.TransformOverallDifficultyAtRate(overallDifficulty, rate));
        }

        private static void RequireLoaded(BeatmapDifficulty difficulty)
        {
            if (difficulty == null)
                throw new ArgumentNullException(nameof(difficulty), "ERR_OFFICIAL_DIFFICULTY_NULL: no difficulty to rate");
            if (!difficulty.IsLoaded)
                throw new InvalidOperationException("ERR_OFFICIAL_DIFFICULTY_NOT_LOADED: load the difficulty's notes before rating it");
        }

        private static OfficialFormulaInput Build(BeatmapDifficulty difficulty, double noteSpeed, double typingSpeed, double overallDifficulty)
        {
            var notes = new List<OfficialFormulaNote>(difficulty.Notes.Count);
            foreach (var note in difficulty.Notes)
            {
                if (note == null) continue;
                double start = OfficialModTransforms.ScaleTime(StartSeconds(note), noteSpeed);
                double? end = note.EndTime is TimeSpan endTime ? OfficialModTransforms.ScaleTime(ChartTime.ToSeconds(endTime), noteSpeed) : null;
                notes.Add(new OfficialFormulaNote(note.Key ?? "", note.TypeString ?? "", start, end));
            }

            var sections = new List<OfficialFormulaTypingSection>(difficulty.TypingSections.Count);
            foreach (var section in difficulty.TypingSections)
            {
                if (section == null) continue;
                sections.Add(new OfficialFormulaTypingSection(
                    section.Text ?? "",
                    OfficialModTransforms.ScaleTime(ChartTime.ToSeconds(section.StartTime), typingSpeed),
                    OfficialModTransforms.ScaleTime(ChartTime.ToSeconds(section.EndTime), typingSpeed)));
            }

            return new OfficialFormulaInput(notes, sections, overallDifficulty);
        }

        // The game reads startTime, falls back to time when startTime is absent, and later prefers any
        // non-zero value of the two over a zero startTime.
        private static double StartSeconds(HitNote note)
        {
            double? time = note.Time is TimeSpan t ? ChartTime.ToSeconds(t) : null;
            double? start = note.RawStartTime is TimeSpan s ? ChartTime.ToSeconds(s) : time;
            if (IsTruthy(start)) return start!.Value;
            if (IsTruthy(time)) return time!.Value;
            return 0;
        }

        private static bool IsTruthy(double? value) => value is double d && d != 0 && !double.IsNaN(d);
    }
}
