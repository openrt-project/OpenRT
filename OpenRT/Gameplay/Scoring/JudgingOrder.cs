using System;
using System.Collections.Generic;

namespace OpenRT.Gameplay.Scoring
{
    /// <summary>
    /// Which of two notes a judge takes first when their times do not say it: the note with the lower rank, and of equal
    /// ranks the one that comes first in the list the judge was given. The rank is a note's place in the text of the chart's
    /// identity (<see cref="Formats.NotesIdentity.RanksOf"/>), so the order in which a file lists its notes changes no result.
    /// </summary>
    internal static class JudgingOrder
    {
        /// <summary>The place of each note in the order, by its position in <paramref name="notes"/>.</summary>
        public static int[] PlacesOf(IReadOnlyList<VsrgNoteEntry> notes) => PlacesOf(notes.Count, (a, b) =>
        {
            int order = notes[a].Rank.CompareTo(notes[b].Rank);
            return order != 0 ? order : notes[a].NoteIndex.CompareTo(notes[b].NoteIndex);
        });

        /// <inheritdoc cref="PlacesOf(IReadOnlyList{VsrgNoteEntry})"/>
        public static int[] PlacesOf(TickJudgeNote[] notes) =>
            PlacesOf(notes.Length, (a, b) => notes[a].Rank.CompareTo(notes[b].Rank));

        private static int[] PlacesOf(int count, Comparison<int> compare)
        {
            var order = new int[count];
            for (int i = 0; i < count; i++) order[i] = i;
            Array.Sort(order, (a, b) => compare(a, b) is int first && first != 0 ? first : a.CompareTo(b));
            var places = new int[count];
            for (int i = 0; i < count; i++) places[order[i]] = i;
            return places;
        }
    }
}
