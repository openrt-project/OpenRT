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
    /// <param name="EndTicks">When a hold or a roll ends. It has no meaning on another kind.</param>
    /// <param name="HoldFlags">What a hold asks of its press and its release. It has no meaning on another kind.</param>
    public readonly record struct JudgedNote(
        long StartTicks,
        int Lane,
        OrtmNoteKind Kind = OrtmNoteKind.Tap,
        long EndTicks = 0,
        OrtmHoldFlags HoldFlags = OrtmHoldFlags.None);

    /// <summary>
    /// What is judged of a chart, whichever model or importer it comes from. <see cref="NotesIdentity"/> is made from this
    /// alone. The notes may be in any order; the typing sections are in the order of the chart, because of several with one
    /// start only the last is played.
    /// </summary>
    /// <param name="Mode">Whether the chart is played on the keyboard or in lanes.</param>
    /// <param name="KeyCount">
    /// How many keys or lanes the chart has. Which lanes are scratch lanes is missing on purpose: no judge reads it.
    /// </param>
    /// <param name="Notes">The notes.</param>
    /// <param name="TypingSections">The typing sections as the chart has them, also those that are never played.</param>
    /// <param name="HasUnknownPlayData">Whether the chart's file says more about how it is played than this version knows.</param>
    public sealed record JudgedChart(
        GameMode Mode,
        int KeyCount,
        IReadOnlyList<JudgedNote> Notes,
        IReadOnlyList<TickJudgeTypingSection> TypingSections,
        bool HasUnknownPlayData = false)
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
                notes[i] = new JudgedNote(note.StartTicks, note.Key, note.Kind, EndOf(note.StartTicks, note.HoldLengthTicks), note.HoldFlags);
            }

            var sections = new TickJudgeTypingSection[play.TypingSections.Count];
            for (int i = 0; i < sections.Length; i++)
            {
                OrtmTypingSection section = play.TypingSections[i];
                sections[i] = new TickJudgeTypingSection(section.StartTicks, EndOf(section.StartTicks, section.LengthTicks), section.Text);
            }

            return new JudgedChart(play.Mode, play.KeyCount, notes, sections, play.HasUnknownKeys);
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
                notes[i] = new JudgedNote(note.StartTime.Ticks, lane, KindOf(note.Type), note.Type.HasLength() ? EndOf(note) : 0, flags);
            }

            var sections = new TickJudgeTypingSection[difficulty.TypingSections.Count];
            for (int i = 0; i < sections.Length; i++)
            {
                TypingSection section = difficulty.TypingSections[i];
                sections[i] = new TickJudgeTypingSection(section.StartTime.Ticks, section.EndTime.Ticks, section.Text);
            }

            return new JudgedChart(difficulty.Mode, difficulty.KeyCount, notes, sections, difficulty.HasUnknownPlayData);
        }

        // A sum that does not fit stops at the end of the range, which is no chart time, so it cannot come out as a valid one.
        private static long EndOf(long start, long length) =>
            (long)Int128.Clamp((Int128)start + length, long.MinValue, long.MaxValue);

        // A stated end is taken as it is. An end that is worked out stops at the last chart time, as it does when the map is
        // converted to a package, so that both have one identity. It never moves up to the first chart time: that would make
        // a hold of no length out of one that ends before it starts.
        private static long EndOf(HitNote longNote) => longNote.EndTime is { } end
            ? end.Ticks
            : Math.Min(EndOf(longNote.StartTime.Ticks, (longNote.Duration ?? TimeSpan.Zero).Ticks), ChartTime.MaxMagnitudeTicks);

        // A type without a kind of its own becomes one that has no identity: taken for a tap, it would keep a wrong one.
        internal static OrtmNoteKind KindOf(NoteType type) => type switch
        {
            NoteType.Tap => OrtmNoteKind.Tap,
            NoteType.Hold => OrtmNoteKind.Hold,
            NoteType.Catch => OrtmNoteKind.Catch,
            NoteType.Typing => OrtmNoteKind.Typing,
            NoteType.Mine => OrtmNoteKind.Mine,
            NoteType.Roll => OrtmNoteKind.Roll,
            _ => (OrtmNoteKind)byte.MaxValue
        };
    }
}
