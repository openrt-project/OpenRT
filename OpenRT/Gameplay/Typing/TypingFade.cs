using System;
using System.Collections.Generic;

namespace OpenRT.Gameplay.Typing
{
    /// <summary>What shows of one typing section at a moment: its box (0 is hidden) and whether its judgment popup shows.</summary>
    public readonly record struct TypingVisibility(float BoxAlpha, bool JudgmentShows)
    {
        public bool IsHidden => BoxAlpha <= 0f && !JudgmentShows;
    }

    /// <summary>What a judgment popup of a typing section is made of: the judgment word, and the typing speed line.</summary>
    public readonly record struct TypingPopupParts(bool Word, bool Speed)
    {
        public bool IsEmpty => !Word && !Speed;
    }

    /// <summary>When a typing box shows and how much of its time bar is left. All times are chart milliseconds on the render clock.</summary>
    public static class TypingFade
    {
        /// <summary>
        /// The box's opacity: it ramps up over <paramref name="fadeMs"/> to <paramref name="startMs"/>, and down over the same time
        /// from <paramref name="endedMs"/>, the moment the section was judged or ended. A fade of zero is a hard cut: full opacity
        /// from the start up to, not including, the end. This is a box with no neighbour to make room for (see <see cref="Visibility"/>).
        /// </summary>
        public static float BoxAlpha(double timeMs, double startMs, double endedMs, double fadeMs) =>
            BoxAlpha(timeMs, startMs - Math.Max(fadeMs, 0.0), startMs, endedMs, double.PositiveInfinity, fadeMs);

        /// <summary>
        /// The box's opacity when its fade-in runs from <paramref name="showsFromMs"/> (up to <paramref name="fadeMs"/> before
        /// <paramref name="startMs"/>, or none when it is not before it) and it is cut off at once from <paramref name="hidesAtMs"/>.
        /// It ramps down over <paramref name="fadeMs"/> from <paramref name="endedMs"/>, the moment the section was judged or ended.
        /// </summary>
        public static float BoxAlpha(double timeMs, double showsFromMs, double startMs, double endedMs, double hidesAtMs, double fadeMs)
        {
            if (timeMs >= hidesAtMs) return 0f;
            double rising = startMs > showsFromMs
                ? Math.Clamp((timeMs - showsFromMs) / (startMs - showsFromMs), 0.0, 1.0)
                : timeMs >= startMs ? 1.0 : 0.0;
            double falling = fadeMs > 0.0
                ? Math.Clamp(1.0 - (timeMs - endedMs) / fadeMs, 0.0, 1.0)
                : timeMs < endedMs ? 1.0 : 0.0;
            return (float)Math.Min(rising, falling);
        }

        /// <summary>
        /// The moment a section's box begins to show: <paramref name="fadeMs"/> before <paramref name="startMs"/>, but never before
        /// <paramref name="previousEndedMs"/>, when the section before it was judged or timed out, and never after the start. The
        /// section before it stays whole until then, and a fade that has less room than <paramref name="fadeMs"/> is shortened
        /// (to nothing when there is none) so the box is fully shown at its start.
        /// </summary>
        public static double ShowsFrom(double startMs, double fadeMs, double previousEndedMs) =>
            Math.Min(startMs, Math.Max(startMs - Math.Max(fadeMs, 0.0), previousEndedMs));

        /// <summary>
        /// What shows of section <paramref name="index"/> of <paramref name="sections"/> (in start order) at <paramref name="timeMs"/>:
        /// at most one section's box and one section's judgment popup show at any moment. A section that is still open stays fully
        /// shown until it is judged or reaches its deadline, and the next section's box fades in only after that. When the next
        /// section's box begins to show (<see cref="ShowsFrom"/>), this section's box, even one still fading out, disappears at once.
        /// The popup is not tied to the box: it lasts <see cref="JudgmentIndicator.LifetimeMs"/> real milliseconds
        /// (<paramref name="playbackRate"/> sets how many chart milliseconds that is), and only a newer judgment replaces it at once.
        /// Of sections judged at one instant (the play ended with several open), the last one's popup is the one that shows.
        /// A note judgment newer than the popup's, the newest one made by <paramref name="latestNoteJudgedMs"/> on the render
        /// clock (<see cref="JudgmentStream.None"/> for none), replaces it at once (<see cref="JudgmentStream.NoteReplacesTyping"/>).
        /// </summary>
        public static TypingVisibility Visibility(IReadOnlyList<TypingSectionPlay> sections, int index, double timeMs, double fadeMs, double playbackRate, double latestNoteJudgedMs = JudgmentStream.None)
        {
            var section = sections[index];
            var progress = section.Progress;
            double endedAt = progress.IsJudged ? progress.JudgedAtMs : section.DeadlineMs;
            double showsFrom = ShowsFrom(section.StartMs, fadeMs, index > 0 ? EndedAt(sections[index - 1]) : double.NegativeInfinity);
            double hidesAt = index + 1 < sections.Count ? ShowsFrom(sections[index + 1].StartMs, fadeMs, endedAt) : double.PositiveInfinity;

            float alpha = BoxAlpha(timeMs, showsFrom, section.StartMs, endedAt, hidesAt, fadeMs);
            bool judgmentShows = progress.IsJudged
                && JudgmentIndicator.IsVisible(JudgmentIndicator.ElapsedRealMs(timeMs, progress.JudgedAtMs, playbackRate))
                && !JudgmentStream.NoteReplacesTyping(latestNoteJudgedMs, progress.JudgedAtMs)
                && !IsReplacedByNewerJudgment(sections, index, timeMs);
            return new TypingVisibility(alpha, judgmentShows);
        }

        // Sections are judged in order (a section takes no characters while the one before it is open, and a deadline is never
        // after the next start), so the judged ones are a prefix and every judgment after this one is newer or simultaneous.
        private static bool IsReplacedByNewerJudgment(IReadOnlyList<TypingSectionPlay> sections, int index, double timeMs)
        {
            for (int later = index + 1; later < sections.Count; later++)
            {
                var progress = sections[later].Progress;
                if (!progress.IsJudged) return false;
                if (progress.JudgedAtMs <= timeMs) return true;
            }
            return false;
        }

        /// <summary>
        /// The share of a section's time still left at <paramref name="timeMs"/>, from 1 at its start to 0 at its end; the bar stops
        /// where it was at <paramref name="endedMs"/>.
        /// </summary>
        public static float TimeLeft(double timeMs, double startMs, double endMs, double endedMs)
        {
            double length = endMs - startMs;
            if (length <= 0.0) return 0f;
            double elapsed = Math.Min(timeMs, endedMs) - startMs;
            return (float)Math.Clamp(1.0 - elapsed / length, 0.0, 1.0);
        }

        /// <summary>
        /// What the popup of a judged section shows: the judgment word follows the settings like a note's
        /// (<see cref="JudgmentIndicator.IsHiddenBySettings"/>), and the speed line shows whenever the section has one, alone when
        /// the word is hidden. Nothing for a section not judged yet.
        /// </summary>
        public static TypingPopupParts PopupParts(TypingProgress progress, bool showMarvelous, bool hidePerfect) =>
            progress.Result is { } result
                ? new TypingPopupParts(!JudgmentIndicator.IsHiddenBySettings(result, showMarvelous, hidePerfect), progress.Wpm != null)
                : new TypingPopupParts(false, false);

        /// <summary>The chart millisecond a section was judged, or its deadline while it is still open.</summary>
        public static double EndedAt(TypingSectionPlay section)
        {
            var progress = section.Progress;
            return progress.IsJudged ? progress.JudgedAtMs : section.DeadlineMs;
        }
    }
}
