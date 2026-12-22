using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;
using OpenRT.Timing;

namespace OpenRT.Gameplay.Typing
{
    /// <summary>
    /// What the player has typed of one section and how it was judged. The update thread replaces the whole record on every
    /// change and the draw thread reads one snapshot of it, so a frame never sees a half-applied keystroke.
    /// </summary>
    /// <param name="Typed">The correct characters typed so far, then the wrong character that follows them, if any.</param>
    /// <param name="Correct">How many characters of the section's text are typed correctly (the cursor's place).</param>
    /// <param name="Result">The section's judgment, or null while it is still open.</param>
    /// <param name="JudgedAtMs">The chart time of the judgment; meaningless while <paramref name="Result"/> is null.</param>
    /// <param name="Wpm">
    /// The typing speed of a section typed in full (see <see cref="TypingText.WordsPerMinute"/>), or null: a section that timed out
    /// has none, and neither has one typed in under <see cref="TypingText.MinimumSpeedRealMs"/> of real time.
    /// </param>
    public sealed record TypingProgress(string Typed, int Correct, HitResult? Result, double JudgedAtMs, int? Wpm)
    {
        public static readonly TypingProgress Empty = new("", 0, null, 0.0, null);

        /// <summary>Whether a wrong character is typed after the correct ones; it blocks every further character until Backspace.</summary>
        public bool HasWrong => Typed.Length > Correct;

        public bool IsJudged => Result != null;
    }

    /// <summary>What one typed character did to a section.</summary>
    public enum TypingKeyResult
    {
        /// <summary>Nothing: the character was dropped.</summary>
        Ignored,

        /// <summary>The character matched and the cursor moved on.</summary>
        Correct,

        /// <summary>The character matched and it was the last: the section is complete.</summary>
        Completed,

        /// <summary>The character did not match and was added to the typed text as a wrong character.</summary>
        Wrong
    }

    /// <summary>One typing section of the loaded chart as it is played: its prepared text, its window and the player's progress.</summary>
    public sealed class TypingSectionPlay
    {
        private volatile TypingProgress progress = TypingProgress.Empty;

        public TypingSectionPlay(TypingSection section, string text, double deadlineMs)
            : this(section, text, InputTiming.MillisecondsToTicks(deadlineMs))
        {
        }

        public TypingSectionPlay(TypingSection section, string text, long deadlineTicks)
        {
            Section = section;
            Text = text;
            StartTicks = section.StartTime.Ticks;
            EndTicks = section.EndTime.Ticks;
            DeadlineTicks = deadlineTicks;
            StartMs = InputTiming.TicksToMilliseconds(StartTicks);
            EndMs = InputTiming.TicksToMilliseconds(EndTicks);
            DeadlineMs = InputTiming.TicksToMilliseconds(DeadlineTicks);
        }

        public TypingSection Section { get; }

        /// <summary>The text to type (<see cref="TypingText.Prepare"/>), never empty.</summary>
        public string Text { get; }

        /// <summary>The first chart tick (100 ns) the section takes characters.</summary>
        public long StartTicks { get; }

        /// <summary>The section's end tick (100 ns) as the chart gives it.</summary>
        public long EndTicks { get; }

        /// <summary>The exclusive chart tick (100 ns) at which the section stops taking characters and times out.</summary>
        public long DeadlineTicks { get; }

        /// <summary>The first chart millisecond the section takes characters.</summary>
        public double StartMs { get; }

        /// <summary>The section's end as the chart gives it; the time bar runs down to it.</summary>
        public double EndMs { get; }

        /// <summary>
        /// The chart millisecond the section stops taking characters and times out: <see cref="EndMs"/>, or the start of the next
        /// section when that comes first.
        /// </summary>
        public double DeadlineMs { get; }

        public TypingProgress Progress => progress;

        /// <summary>
        /// Applies one typed character. A printable character that matches the text at the cursor moves the cursor on; a
        /// mismatch is dropped at the very first position and otherwise added as a wrong character that blocks everything until
        /// <see cref="Backspace"/>. Control characters and characters typed after the judgment are dropped.
        /// </summary>
        public TypingKeyResult Type(char character)
        {
            var now = progress;
            if (now.IsJudged || char.IsControl(character) || now.HasWrong) return TypingKeyResult.Ignored;

            if (character == Text[now.Correct])
            {
                progress = now with { Typed = now.Typed + character, Correct = now.Correct + 1 };
                return now.Correct + 1 == Text.Length ? TypingKeyResult.Completed : TypingKeyResult.Correct;
            }

            if (now.Typed.Length == 0) return TypingKeyResult.Ignored;
            progress = now with { Typed = now.Typed + character };
            return TypingKeyResult.Wrong;
        }

        /// <summary>Removes the last typed character, wrong or correct (a correct one moves the cursor back); false when nothing is typed or the section is judged.</summary>
        public bool Backspace()
        {
            var now = progress;
            if (now.IsJudged || now.Typed.Length == 0) return false;
            progress = now with { Typed = now.Typed[..^1], Correct = now.HasWrong ? now.Correct : now.Correct - 1 };
            return true;
        }

        internal void ApplyChar(char character, TypingKeyResult result)
        {
            var now = progress;
            switch (result)
            {
                case TypingKeyResult.Correct:
                    progress = now with { Typed = now.Typed + character, Correct = now.Correct + 1 };
                    break;
                case TypingKeyResult.Wrong:
                    progress = now with { Typed = now.Typed + character };
                    break;
            }
        }

        internal void Judge(HitResult result, double atMs, int? wpm)
        {
            var now = progress;
            progress = result == HitResult.Marvelous
                ? new TypingProgress(Text, Text.Length, result, atMs, wpm)
                : now with { Result = result, JudgedAtMs = atMs, Wpm = wpm };
        }

        internal void Reset() => progress = TypingProgress.Empty;
    }
}
