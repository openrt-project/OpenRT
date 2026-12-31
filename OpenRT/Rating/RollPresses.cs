using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Rating
{
    /// <summary>
    /// A roll as the lane calculators read it: the fewest presses that keep it alive, as taps. They have no model of a roll,
    /// and this is what one asks of a player at the least: a press at its head and one each time
    /// <see cref="LiveRolls.LifeMs"/> of real time would run out before its end.
    /// </summary>
    public static class RollPresses
    {
        /// <summary>Whether any note is a roll, which makes what a chart asks for depend on the playback speed.</summary>
        public static bool In(IReadOnlyList<HitNote>? notes)
        {
            if (notes == null) return false;
            for (int i = 0; i < notes.Count; i++)
            {
                if (notes[i] is { Type: NoteType.Roll }) return true;
            }
            return false;
        }

        /// <summary>
        /// <paramref name="notes"/> with each roll replaced by its presses at <paramref name="rate"/>, or the list itself
        /// when it has no roll. A chart is read as no more notes than a map may hold, however long its rolls are.
        /// </summary>
        public static List<HitNote>? AsTaps(List<HitNote>? notes, double rate)
        {
            if (notes == null || !In(notes)) return notes;

            long apartTicks = Math.Max(1L, (long)Math.Round(LiveRolls.LifeMs * rate * TimeSpan.TicksPerMillisecond));
            long more = Math.Max(0L, OrtmPackage.MaxNotesPerChart - (long)notes.Count);
            var result = new List<HitNote>(notes.Count);
            for (int i = 0; i < notes.Count; i++)
            {
                HitNote note = notes[i];
                if (note is null || note.Type != NoteType.Roll)
                {
                    result.Add(note!);
                    continue;
                }

                long start = note.StartTime.Ticks;
                long length = Math.Max(0L, note.EffectiveEndTime.Ticks - start);
                long further = Math.Min(more, length > 0 ? (length - 1) / apartTicks : 0L);
                more -= further;
                for (long press = 0; press <= further; press++)
                {
                    result.Add(new HitNote
                    {
                        Column = note.Column,
                        Key = note.Key,
                        Time = TimeSpan.FromTicks(start + press * apartTicks)
                    });
                }
            }
            return result;
        }
    }
}
