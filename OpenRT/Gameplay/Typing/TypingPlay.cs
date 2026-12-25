using System;
using System.Collections.Generic;
using System.Text;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;
using OpenRT.Timing;

namespace OpenRT.Gameplay.Typing
{
    /// <summary>
    /// Plays the typing sections of one chart: routes typed characters to the section that is open, times sections out, and
    /// judges each section once through <see cref="TickJudge"/> and the score processor. All times are chart milliseconds on the
    /// clock notes are judged on (the audio offset applied), and every method runs on the update thread; the draw thread only
    /// reads <see cref="Sections"/> and their progress.
    /// </summary>
    public sealed class TypingPlay
    {
        public const string TypeSample = "typesound";
        public const string CorrectSample = "correctsound";

        /// <summary>
        /// How long after a typing section ends the free typing box still cannot be opened, in real milliseconds (so the last characters
        /// of the section never open it): it lasts this long at any playback rate, <see cref="PlaybackRate"/> times as many chart milliseconds.
        /// </summary>
        public const double FreeTypingQuietMs = InputTiming.FreeTypingQuietMs;

        private readonly ScoreProcessor scores;
        private readonly ISamplePlayer samples;
        private TickJudge judge;
        private Action? beforeJudgeStep;
        private double? finishDisplayTimeOverrideMs;
        private double playbackRate = 1.0;
        private volatile TypingSectionPlay[] sections = Array.Empty<TypingSectionPlay>();

        public TypingPlay(ScoreProcessor scores, ISamplePlayer samples)
        {
            this.scores = scores;
            this.samples = samples;
            judge = new TickJudge(
                Array.Empty<TickJudgeNote>(),
                Array.Empty<TickJudgeTypingSection>(),
                default,
                InputTiming.RatePermilleScale,
                onJudgment: j => HandleJudgeJudgment(j, finishDisplayTimeOverrideMs),
                onFreeTypingClosed: HandleFreeTypingClosed);
        }

        private int EffectiveRatePermille =>
            scores.HasReplayOverride ? scores.RatePermille : InputTiming.RateToPermille(playbackRate);

        /// <summary>The clock's playback rate, which turns a section's chart time into the real time its typing speed is measured in.</summary>
        public double PlaybackRate
        {
            get => playbackRate;
            set
            {
                playbackRate = value;
                judge.RatePermille = EffectiveRatePermille;
            }
        }

        /// <summary>The sections that have text to type, in the order they start.</summary>
        public IReadOnlyList<TypingSectionPlay> Sections => sections;

        /// <summary>The unscored text box of the free typing key; it is closed whenever a section is open.</summary>
        public FreeTypingPlay Free { get; } = new();

        /// <summary>
        /// Takes the sections of a chart, dropping any whose text has no printable ASCII character: such a section is never shown
        /// or judged, and so is one with no time to type in (it ends at or before it starts, counting the next section's start as
        /// its end when that comes first).
        /// </summary>
        public void Load(IEnumerable<TypingSection> chartSections)
        {
            var sourceList = chartSections as IReadOnlyList<TypingSection> ?? new List<TypingSection>(chartSections);
            var rawTickSections = new TickJudgeTypingSection[sourceList.Count];
            for (int i = 0; i < sourceList.Count; i++)
            {
                var s = sourceList[i];
                rawTickSections[i] = new TickJudgeTypingSection(s.StartTime.Ticks, s.EndTime.Ticks, s.Text);
            }

            var prepared = judge.ReplaceTypingSections(rawTickSections);
            SetPreparedSections(sourceList, prepared);
            Free.Reset();
        }

        internal void AttachJudge(
            TickJudge sharedJudge,
            IReadOnlyList<TypingSection> sourceSections,
            IReadOnlyList<TickJudgePreparedTypingSection> prepared,
            Action? beforeStep)
        {
            judge = sharedJudge;
            beforeJudgeStep = beforeStep;
            judge.RatePermille = EffectiveRatePermille;
            SetPreparedSections(sourceSections, prepared);
            Free.Reset();
        }

        private void SetPreparedSections(IReadOnlyList<TypingSection> sourceSections, IReadOnlyList<TickJudgePreparedTypingSection> prepared)
        {
            var plays = new TypingSectionPlay[prepared.Count];
            for (int i = 0; i < prepared.Count; i++)
            {
                var p = prepared[i];
                plays[i] = new TypingSectionPlay(sourceSections[p.SourceIndex], p.Text, p.DeadlineTicks);
            }
            sections = plays;
        }

        /// <summary>Forgets everything typed and judged, keeping the loaded sections, and closes the free typing box.</summary>
        public void Reset()
        {
            judge.ResetTypingState();
            foreach (var play in sections) play.Reset();
            Free.Reset();
        }

        /// <summary>The open section at <paramref name="timeMs"/>: started (inclusive), not judged and not yet timed out (the deadline is exclusive).</summary>
        public TypingSectionPlay? ActiveAt(double timeMs)
        {
            int idx = judge.ActiveTypingSectionIndexAt(InputTiming.MillisecondsToTicks(timeMs));
            var all = sections;
            return idx >= 0 && idx < all.Length ? all[idx] : null;
        }

        /// <summary>
        /// The newest chart time a section was judged at that is not after <paramref name="renderTimeMs"/> (the render clock), or
        /// <see cref="JudgmentStream.None"/>: what a note's indicator is measured against (see <see cref="JudgmentStream"/>).
        /// Draw thread; allocates nothing.
        /// </summary>
        public double LatestJudgmentAtOrBefore(double renderTimeMs)
        {
            double latest = JudgmentStream.None;
            var all = sections;
            for (int i = 0; i < all.Length; i++)
            {
                var progress = all[i].Progress;
                if (progress.IsJudged && progress.JudgedAtMs <= renderTimeMs && progress.JudgedAtMs > latest) latest = progress.JudgedAtMs;
            }
            return latest;
        }

        /// <summary>Whether a section takes the characters typed at <paramref name="timeMs"/>.</summary>
        public bool IsActive(double timeMs) => ActiveAt(timeMs) != null;

        /// <summary>
        /// The free typing key pressed at <paramref name="timeMs"/>: an open box closes and loses its text; a closed one opens unless
        /// a section is open or ended less than <see cref="FreeTypingQuietMs"/> ago. Returns whether the box changed.
        /// </summary>
        public bool ToggleFree(double timeMs)
        {
            beforeJudgeStep?.Invoke();
            bool changed = judge.ProcessFreeTypingToggle(InputTiming.MillisecondsToTicks(timeMs));
            if (changed)
            {
                if (judge.FreeTypingOpen) Free.Open();
                else Free.Close();
            }
            return changed;
        }

        /// <summary>
        /// Whether no section is open at <paramref name="timeMs"/> and none that started ended within <see cref="FreeTypingQuietMs"/>
        /// before it. A section ends when it is judged (typed in full, or timed out at its deadline).
        /// </summary>
        public bool CanOpenFree(double timeMs) =>
            judge.CanOpenFreeTyping(InputTiming.MillisecondsToTicks(timeMs));

        /// <summary>
        /// A character typed at <paramref name="timeMs"/>: it goes to the open section, if any, else to the open free typing box,
        /// and nowhere else. Returns whether it typed the last letter of a section.
        /// </summary>
        public bool Type(char character, double timeMs)
        {
            beforeJudgeStep?.Invoke();
            var outcome = judge.ProcessTypingChar(InputTiming.MillisecondsToTicks(timeMs), character);
            if (!outcome.HandledBySection)
            {
                if (Free.Type(character)) samples.PlaySample(TypeSample);
                return false;
            }

            var play = sections[outcome.SectionIndex];
            switch (outcome.KeyResult)
            {
                case TypingKeyResult.Correct:
                    play.ApplyChar(character, TypingKeyResult.Correct);
                    samples.PlaySample(TypeSample);
                    break;
                case TypingKeyResult.Wrong:
                    play.ApplyChar(character, TypingKeyResult.Wrong);
                    break;
                case TypingKeyResult.Completed:
                    samples.PlaySample(TypeSample);
                    samples.PlaySample(CorrectSample);
                    break;
            }
            return outcome.KeyResult == TypingKeyResult.Completed;
        }

        /// <summary>Backspace or Delete pressed at <paramref name="timeMs"/>: removes the last typed character of the open section, else of the free typing box, silently.</summary>
        public void Backspace(double timeMs)
        {
            beforeJudgeStep?.Invoke();
            var outcome = judge.ProcessTypingBackspace(InputTiming.MillisecondsToTicks(timeMs));
            if (outcome.HandledBySection)
            {
                if (outcome.Changed) sections[outcome.SectionIndex].Backspace();
            }
            else
            {
                Free.Backspace();
            }
        }

        /// <summary>
        /// Replays one typed Unicode scalar value (<paramref name="charScalar"/>) at exact judged <paramref name="ticks"/> without
        /// millisecond rounding. Supplementary-plane scalars map to a single BMP replacement character in section/free-typing UI
        /// buffers so UTF-16 <see cref="TypingSectionPlay.Backspace"/> stays one-to-one with <see cref="TickJudge"/>.
        /// </summary>
        public void ReplayType(int charScalar, long ticks)
        {
            beforeJudgeStep?.Invoke();
            var outcome = judge.ProcessTypingChar(ticks, charScalar);
            bool validRune = Rune.TryCreate(charScalar, out Rune rune);
            char uiChar = validRune ? (rune.IsBmp ? (char)rune.Value : '\uFFFD') : '\uFFFD';

            if (!outcome.HandledBySection)
            {
                if (validRune && Free.Type(uiChar)) samples.PlaySample(TypeSample);
                return;
            }

            var play = sections[outcome.SectionIndex];
            switch (outcome.KeyResult)
            {
                case TypingKeyResult.Correct:
                    play.ApplyChar((char)charScalar, TypingKeyResult.Correct);
                    samples.PlaySample(TypeSample);
                    break;
                case TypingKeyResult.Wrong:
                    play.ApplyChar(uiChar, TypingKeyResult.Wrong);
                    break;
                case TypingKeyResult.Completed:
                    samples.PlaySample(TypeSample);
                    samples.PlaySample(CorrectSample);
                    break;
            }
        }

        /// <summary>Replays a Backspace or Delete input at exact judged <paramref name="ticks"/> without millisecond rounding.</summary>
        public void ReplayBackspace(long ticks)
        {
            beforeJudgeStep?.Invoke();
            var outcome = judge.ProcessTypingBackspace(ticks);
            if (outcome.HandledBySection)
            {
                if (outcome.Changed) sections[outcome.SectionIndex].Backspace();
            }
            else
            {
                Free.Backspace();
            }
        }

        /// <summary>Replays a free-typing toggle at exact judged <paramref name="ticks"/> without millisecond rounding.</summary>
        public bool ReplayToggleFreeTyping(long ticks)
        {
            beforeJudgeStep?.Invoke();
            bool changed = judge.ProcessFreeTypingToggle(ticks);
            if (changed)
            {
                if (judge.FreeTypingOpen) Free.Open();
                else Free.Close();
            }
            return changed;
        }

        /// <summary>
        /// Times out every open section whose deadline is at or before <paramref name="timeMs"/>, each at its own deadline, and closes
        /// the free typing box when a section is open at that time (the box and its text are lost as the section starts).
        /// </summary>
        public void Advance(double timeMs)
        {
            beforeJudgeStep?.Invoke();
            judge.AdvanceTo(InputTiming.MillisecondsToTicks(timeMs));
        }

        /// <summary>Times out every section still open at <paramref name="timeMs"/>, started or not, when the play ends.</summary>
        public void FinishAll(double timeMs)
        {
            beforeJudgeStep?.Invoke();
            finishDisplayTimeOverrideMs = timeMs;
            try
            {
                judge.DrainRemaining();
            }
            finally
            {
                finishDisplayTimeOverrideMs = null;
            }
        }

        internal double? FinishDisplayTimeOverrideMs => finishDisplayTimeOverrideMs;

        internal void HandleFreeTypingClosed() => Free.Close();

        // The section carries its result before the score processor announces it, so a handler of the event sees a judged section.
        // The judgment has no offset: a typing judgment is never a timing error.
        internal void HandleJudgeJudgment(TickJudgeJudgment judgment, double? displayTimeOverrideMs = null)
        {
            if (judgment.Kind is not (TickJudgeJudgmentKind.TypingComplete or TickJudgeJudgmentKind.TypingTimeout))
                return;
            var all = sections;
            if ((uint)judgment.TargetIndex >= (uint)all.Length) return;

            var play = all[judgment.TargetIndex];
            double atMs = displayTimeOverrideMs ?? InputTiming.TicksToMilliseconds(judgment.JudgedAtTicks);
            double effectiveRate = scores.HasReplayOverride
                ? scores.RatePermille / (double)InputTiming.RatePermilleScale
                : playbackRate;
            int? wpm = judgment.Kind == TickJudgeJudgmentKind.TypingComplete
                ? TypingText.WordsPerMinute(play.Text, atMs - play.StartMs, effectiveRate)
                : null;
            play.Judge(judgment.Result, atMs, wpm);
            scores.ApplyJudgment(judgment.Result, 0.0, atMs, "", play.Section);
        }
    }
}
