using System;
using System.Collections.Generic;
using OpenRT.Formats;

namespace OpenRT.Gameplay.Scoring
{
    /// <summary>
    /// The typing sections and the free typing box of a RhythmTyper play for a judge that has no rules for them: which presses
    /// they take, and how each section is judged. A <see cref="TickJudge"/> without notes decides both, so they are what they
    /// are in the game. Times are judged ticks.
    /// </summary>
    internal sealed class TypingSectionTrack
    {
        private static readonly TickJudgeWindows NoNotes = default;

        private readonly TickJudge judge;
        private readonly IReadOnlyList<TickJudgePreparedTypingSection> sections;
        private readonly bool[] judged;
        private int next;

        /// <param name="onSection">Told the judgment of each section and when it was made, in order.</param>
        public TypingSectionTrack(IReadOnlyList<TickJudgeTypingSection> sections, int ratePermille, Action<HitResult, long> onSection)
        {
            ArgumentNullException.ThrowIfNull(onSection);
            this.sections = TickJudge.PrepareTypingSections(sections);
            judged = new bool[this.sections.Count];
            judge = new TickJudge(Array.Empty<TickJudgeNote>(), sections, NoNotes, ratePermille, judgment =>
            {
                judged[judgment.TargetIndex] = true;
                onSection(judgment.Result, judgment.JudgedAtTicks);
            });
        }

        /// <summary>How many sections are judged; a section without a character that can be typed is not.</summary>
        public int Count => sections.Count;

        /// <summary>When the first section that is not judged yet runs out, or null when all are.</summary>
        public long? NextDeadline
        {
            get
            {
                while (next < judged.Length && judged[next]) next++;
                return next < judged.Length ? sections[next].DeadlineTicks : null;
            }
        }

        /// <summary>Whether the free typing box is open.</summary>
        public bool BoxIsOpen => judge.FreeTypingOpen;

        /// <summary>Whether a press at <paramref name="judgedTicks"/> is typing: it is no hit and no stray press.</summary>
        public bool Takes(long judgedTicks) => judge.FreeTypingOpen || judge.ActiveTypingSectionIndexAt(judgedTicks) >= 0;

        /// <summary>Judges every section that has run out by <paramref name="judgedTicks"/>.</summary>
        public void AdvanceTo(long judgedTicks) => judge.AdvanceTo(judgedTicks);

        /// <summary>One character, deletion or opening or closing of the box, at <paramref name="judgedTicks"/>.</summary>
        public void Enter(OrtrTypingKind kind, int codepoint, long judgedTicks)
        {
            switch (kind)
            {
                case OrtrTypingKind.Char:
                    judge.ProcessTypingChar(judgedTicks, codepoint);
                    break;
                case OrtrTypingKind.Backspace:
                    judge.ProcessTypingBackspace(judgedTicks);
                    break;
                case OrtrTypingKind.FreeToggle:
                    judge.ProcessFreeTypingToggle(judgedTicks);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind), kind, $"ERR_ORTR_TYPING_INVALID: unknown typing kind {(byte)kind}.");
            }
        }

        /// <summary>
        /// The tier of a ruleset that <paramref name="result"/> counts on: the first one <paramref name="resultOf"/> calls that
        /// or worse. The last tier is only for a missed section, so a ruleset with fewer tiers gives a part typed its worst hit.
        /// </summary>
        public static int TierOf(HitResult result, int tierCount, Func<int, int, HitResult> resultOf)
        {
            int last = tierCount - 1;
            if (result == HitResult.Miss) return last;
            for (int i = 0; i < last; i++)
            {
                if (resultOf(i, tierCount) <= result) return i;
            }
            return Math.Max(0, last - 1);
        }
    }
}
