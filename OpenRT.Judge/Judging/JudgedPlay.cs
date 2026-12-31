using OpenRT.Gameplay.Scoring;

namespace OpenRT.Judge.Judging
{
    /// <summary>One line of the input: a chart package, which of its charts, and a replay.</summary>
    internal sealed record JudgeJob(string? Id, string Chart, int Index, string Replay);

    /// <summary>What a <see cref="JudgedResult"/> was made on.</summary>
    internal enum ResultKind
    {
        Press,
        Release,
        Section,

        /// <summary>A mine that was hit. It is no result of the chart, but it ends the combo where it stands.</summary>
        Mine,

        /// <summary>The end of a roll, which no press or release judged.</summary>
        End
    }

    /// <summary>One result of a play, or one mine hit, in the order the judge made it.</summary>
    /// <param name="Note">The note's place in the chart, or the typing section's for <see cref="ResultKind.Section"/>.</param>
    /// <param name="Judgment">Null for a mine.</param>
    /// <param name="Ticks">The signed distance, negative when early; null for a miss, a typing section and a roll's end.</param>
    /// <param name="Worth">What the result is worth; null for a mine.</param>
    /// <param name="At">The tick the result was settled at.</param>
    internal readonly record struct JudgedResult(int Note, ResultKind Kind, HitResult? Judgment, long? Ticks, long? Worth, long At);

    /// <summary>A play judged once: every result, then the totals.</summary>
    internal sealed record JudgedPlay(IReadOnlyList<JudgedResult> Results, TickJudgeSummary Totals, int MineHits, string Grade);

    /// <summary>A job that was judged.</summary>
    /// <param name="ChartMatches">Whether the replay names this chart; null when it names none.</param>
    /// <param name="AtR7">Null for a converted replay of a chart with typing sections, which R7 cannot judge.</param>
    internal sealed record JudgedJob(
        string ChartHash,
        bool? ChartMatches,
        ulong Ruleset,
        string RulesVersion,
        int Level,
        JudgedPlay Own,
        JudgedPlay? AtR7);
}
