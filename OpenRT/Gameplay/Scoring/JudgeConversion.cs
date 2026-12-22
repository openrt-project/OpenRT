using System;
using System.Collections.Generic;

namespace OpenRT.Gameplay.Scoring
{
    /// <summary>A play's judgment counts and the accuracy they give.</summary>
    public readonly record struct JudgedPlay(int Marvelous, int Perfect, int Great, int Good, int Bad, int Miss, double Accuracy);

    /// <summary>
    /// Judgments that do not come from a press offset, so no judge level changes them: the hits among a play's typing sections.
    /// Misses are not here; they are counted with the play's other misses.
    /// </summary>
    public readonly record struct FixedResults(int Marvelous, int Good, int Bad)
    {
        /// <summary>The typing judgments among <paramref name="judgments"/>, by result.</summary>
        public static FixedResults Of(IEnumerable<JudgmentEvent> judgments)
        {
            int marvelous = 0, good = 0, bad = 0;
            foreach (var judgment in judgments)
            {
                if (!judgment.IsTyping) continue;
                switch (judgment.Result)
                {
                    case HitResult.Marvelous: marvelous++; break;
                    case HitResult.Good: good++; break;
                    case HitResult.Bad: bad++; break;
                }
            }
            return new FixedResults(marvelous, good, bad);
        }
    }

    /// <summary>Re-judges a play at another judge level from its press offsets.</summary>
    public static class JudgeConversion
    {
        /// <summary>
        /// The play as it would have been judged at <see cref="JudgeLevels.Standard"/>. Every level accepts a press within
        /// <see cref="JudgeLevels.BadWindowMs"/> and ignores one beyond it, so the same notes were hit and missed at the level
        /// that was played, and each hit is evaluated on the standard window table and continuous accuracy scale (<c>1.0</c>).
        /// </summary>
        /// <param name="pressOffsetsMs">
        /// The offset of every press that hit a note, in real milliseconds (chart time divided by the playback rate). A hold is
        /// one press; its release only ever adds a miss. Typing sections have no offset and are not listed here.
        /// </param>
        /// <param name="misses">
        /// The count of miss judgments: notes that passed unhit, holds released early and typing sections that missed. They are
        /// the same at every level.
        /// </param>
        /// <param name="fixedResults">The typing sections' hits, which keep their result at every level.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="misses"/> is negative (ERR_JUDGE_NEGATIVE_MISSES).</exception>
        public static JudgedPlay ToJudge4(IEnumerable<double> pressOffsetsMs, int misses, FixedResults fixedResults = default)
        {
            ArgumentNullException.ThrowIfNull(pressOffsetsMs);
            if (misses < 0)
                throw new ArgumentOutOfRangeException(nameof(misses), misses, "ERR_JUDGE_NEGATIVE_MISSES");
            if (fixedResults.Marvelous < 0 || fixedResults.Good < 0 || fixedResults.Bad < 0)
                throw new ArgumentOutOfRangeException(nameof(fixedResults), fixedResults, "ERR_JUDGE_NEGATIVE_FIXED_RESULTS");

            var windows = JudgeLevels.WindowsOf(JudgeLevels.Standard);
            int marvelous = fixedResults.Marvelous, perfect = 0, great = 0, good = fixedResults.Good, bad = fixedResults.Bad;
            double earnedPoints = 0.0;
            long judgedCount = 0L;
            foreach (double offset in pressOffsetsMs)
            {
                double abs = Math.Abs(offset);
                if (abs <= windows.Marvelous) marvelous++;
                else if (abs <= windows.Perfect) perfect++;
                else if (abs <= windows.Great) great++;
                else if (abs <= windows.Good) good++;
                // A press that hit a note is at worst Bad, even when dividing its chart-time offset by the rate rounds it a
                // hair past the window.
                else bad++;

                earnedPoints += TimingAccuracy.HitPoints(abs, 1.0);
                judgedCount++;
            }

            if (fixedResults.Marvelous > 0) { earnedPoints += fixedResults.Marvelous * TimingAccuracy.TypingPoints(HitResult.Marvelous); judgedCount += fixedResults.Marvelous; }
            if (fixedResults.Good > 0) { earnedPoints += fixedResults.Good * TimingAccuracy.TypingPoints(HitResult.Good); judgedCount += fixedResults.Good; }
            if (fixedResults.Bad > 0) { earnedPoints += fixedResults.Bad * TimingAccuracy.TypingPoints(HitResult.Bad); judgedCount += fixedResults.Bad; }

            if (misses <= 4096) { for (int i = 0; i < misses; i++) earnedPoints += TimingAccuracy.MissPoints; }
            else { earnedPoints += misses * TimingAccuracy.MissPoints; }
            judgedCount += misses;

            return new JudgedPlay(marvelous, perfect, great, good, bad, misses,
                TimingAccuracy.PercentFromPoints(earnedPoints, judgedCount));
        }
    }
}
