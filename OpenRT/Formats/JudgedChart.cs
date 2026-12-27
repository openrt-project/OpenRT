using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Formats
{
    /// <summary>
    /// One note, with nothing but what a judge reads: no sound, no scroll speed and no place in the file.
    /// </summary>
    /// <param name="StartTicks">When the note starts, in chart ticks.</param>
    /// <param name="Lane">The lane from 0, or the key number (0 to 40) on the keyboard. Any other number is a key the chart does not have.</param>
    /// <param name="Kind">What the player does.</param>
    /// <param name="EndTicks">When a hold ends. It has no meaning on another kind.</param>
    /// <param name="HoldFlags">What a hold asks of its press and its release. It has no meaning on another kind.</param>
    public readonly record struct JudgedNote(
        long StartTicks,
        int Lane,
        OrtmNoteKind Kind = OrtmNoteKind.Tap,
        long EndTicks = 0,
        OrtmHoldFlags HoldFlags = OrtmHoldFlags.None);

    /// <summary>
    /// What is judged of a chart, whichever model or importer it comes from. <see cref="NotesIdentity"/> is made from this
    /// alone. The notes and typing sections may be in any order, except that of typing sections with one start only the
    /// last is played.
    /// </summary>
    public sealed record JudgedChart(
        KeymodeKey Keymode,
        IReadOnlyList<JudgedNote> Notes,
        IReadOnlyList<TickJudgeTypingSection> TypingSections)
    {
        private const int NoLane = -1;

        /// <summary>What is judged of a chart of a package or an importer.</summary>
        public static JudgedChart From(OrtmPlay play)
        {
            ArgumentNullException.ThrowIfNull(play);

            var notes = new JudgedNote[play.Notes.Count];
            for (int i = 0; i < notes.Length; i++)
            {
                OrtmNote note = play.Notes[i];
                notes[i] = new JudgedNote(note.StartTicks, note.Key, note.Kind, note.EndTicks, note.HoldFlags);
            }

            var sections = new TickJudgeTypingSection[play.TypingSections.Count];
            for (int i = 0; i < sections.Length; i++)
            {
                OrtmTypingSection section = play.TypingSections[i];
                sections[i] = new TickJudgeTypingSection(section.StartTicks, section.EndTicks, section.Text);
            }

            return new JudgedChart(play.Keymode, notes, sections);
        }

        /// <summary>What is judged of a chart as it is played.</summary>
        /// <exception cref="ArgumentException">The chart is a summary without its notes, which would look like an empty chart.</exception>
        public static JudgedChart From(BeatmapDifficulty difficulty)
        {
            ArgumentNullException.ThrowIfNull(difficulty);
            if (!difficulty.IsLoaded)
                throw new ArgumentException("ERR_NOTES_IDENTITY_NOT_LOADED: the chart's notes are not loaded.", nameof(difficulty));

            var notes = new JudgedNote[difficulty.Notes.Count];
            for (int i = 0; i < notes.Length; i++)
            {
                HitNote note = difficulty.Notes[i];
                int lane = difficulty.Mode == GameMode.Vsrg ? note.Column
                    : FormatKeys.TryFromPlayfield(note.Key, out byte key) ? key
                    : NoLane;
                var flags = (note.CatchStart ? OrtmHoldFlags.CatchStart : OrtmHoldFlags.None)
                    | (note.CatchEnd ? OrtmHoldFlags.CatchEnd : OrtmHoldFlags.None);
                // A start plus a duration can pass the latest chart time; the converter to a package stops there too.
                long end = ChartTime.Min(note.EffectiveEndTime, ChartTime.MaxMagnitude).Ticks;
                notes[i] = new JudgedNote(note.StartTime.Ticks, lane, KindOf(note.Type), end, flags);
            }

            var sections = new TickJudgeTypingSection[difficulty.TypingSections.Count];
            for (int i = 0; i < sections.Length; i++)
            {
                TypingSection section = difficulty.TypingSections[i];
                sections[i] = new TickJudgeTypingSection(section.StartTime.Ticks, section.EndTime.Ticks, section.Text);
            }

            return new JudgedChart(difficulty.Keymode, notes, sections);
        }

        private static OrtmNoteKind KindOf(NoteType type) => type switch
        {
            NoteType.Hold => OrtmNoteKind.Hold,
            NoteType.Catch => OrtmNoteKind.Catch,
            NoteType.Typing => OrtmNoteKind.Typing,
            NoteType.Mine => OrtmNoteKind.Mine,
            _ => OrtmNoteKind.Tap
        };
    }
}
