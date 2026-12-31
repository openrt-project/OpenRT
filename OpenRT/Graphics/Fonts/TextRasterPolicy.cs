namespace OpenRT.Graphics.Fonts
{
    /// <summary>How urgently a drawn line needs its texture.</summary>
    public enum TextPriority
    {
        /// <summary>Rasterised inside the draw call: the line is drawn in the frame that asks for it.</summary>
        Immediate,

        /// <summary>Rasterised inside the draw call while the frame's synchronous budget lasts, then left to the workers.</summary>
        Budgeted,

        /// <summary>Always left to the workers: the line is not drawn until a later frame.</summary>
        Deferred
    }

    /// <summary>
    /// Decides, per drawn line, whether the draw thread rasterises it now or a worker does. Rasterising a line costs more than
    /// drawing it, and a list scrolling fast brings in dozens of new lines a second; lines of rows that may appear a frame or two
    /// late go to the workers. Once a frame has spent <see cref="SyncBudgetMs"/> rasterising inside draw calls (Immediate lines
    /// count and are never refused) it starts no further Budgeted line there; the line that crosses the budget still finishes.
    /// With <see cref="Deferral"/> off (visual snapshots, which must show every line) every line is rasterised in the call.
    /// Draw thread only.
    /// </summary>
    public sealed class TextRasterPolicy
    {
        private double spentMs;
        private int budgetedLines;

        /// <param name="syncBudgetMs">How long a frame may spend rasterising <see cref="TextPriority.Budgeted"/> lines inside draw calls.</param>
        /// <param name="minBudgetedLines">
        /// Minimum number of <see cref="TextPriority.Budgeted"/> lines allowed to rasterise synchronously per frame when
        /// <see cref="SyncBudgetMs"/> is positive, so a single foreground UI update does not split across frames on slower CPUs
        /// while fast-scroll frames (<see cref="SyncBudgetMs"/> = 0) and <see cref="TextPriority.Deferred"/> rows still stay off the draw thread.
        /// </param>
        public TextRasterPolicy(double syncBudgetMs, int minBudgetedLines = 0)
        {
            SyncBudgetMs = syncBudgetMs;
            MinBudgetedLines = Math.Max(0, minBudgetedLines);
        }

        /// <summary>
        /// How long a frame may spend on <see cref="TextPriority.Budgeted"/> lines inside draw calls. A screen whose lines change faster
        /// than a frame can pay for sets it to zero for that time, which leaves every such line to the workers.
        /// </summary>

        public double SyncBudgetMs { get; set; }

        /// <summary>
        /// Guaranteed minimum <see cref="TextPriority.Budgeted"/> lines rasterised synchronously per frame when
        /// <see cref="SyncBudgetMs"/> is positive; ignored when <see cref="SyncBudgetMs"/> is zero or negative.
        /// </summary>
        public int MinBudgetedLines { get; set; }

        /// <summary>Whether lines may be left to the workers at all; false rasterises every line inside its draw call.</summary>
        public bool Deferral { get; set; }

        /// <summary>Starts a frame with nothing spent.</summary>
        public void BeginFrame()
        {
            spentMs = 0.0;
            budgetedLines = 0;
        }

        /// <summary>Whether a line of <paramref name="priority"/> that is not cached is rasterised inside this call.</summary>
        public bool RasteriseNow(TextPriority priority)
        {
            if (!Deferral) return true;
            return priority switch
            {
                TextPriority.Immediate => true,
                TextPriority.Budgeted => SyncBudgetMs > 0.0 && (spentMs < SyncBudgetMs || budgetedLines < MinBudgetedLines),
                _ => false
            };
        }

        /// <summary>Counts <paramref name="elapsedMs"/> of rasterising inside a draw call against the frame's budget, whatever the line's priority.</summary>
        public void Charge(double elapsedMs) => spentMs += elapsedMs;

        /// <summary>Counts a completed <see cref="TextPriority.Budgeted"/> line rasterisation against both time and line budgets.</summary>
        public void ChargeBudgetedLine(double elapsedMs)
        {
            spentMs += elapsedMs;
            budgetedLines++;
        }
    }
}
