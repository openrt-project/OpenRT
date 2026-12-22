namespace OpenRT.UI.Screens
{
    /// <summary>
    /// Tells a held key or a spinning wheel from single presses: a selection that moves again within <c>fastWithinMs</c> of its
    /// last move is moving fast, until that long passes without a move. The details of a selection that changes this fast cannot
    /// be cut and drawn within a frame each, so a screen leaves them to background workers while the pace lasts. Draw thread only.
    /// </summary>
    public sealed class SelectionPace
    {
        private readonly double fastWithinMs;
        private int lastRow = -2;
        private double lastMoveMs = double.NegativeInfinity;
        private bool fast;

        public SelectionPace(double fastWithinMs)
        {
            this.fastWithinMs = fastWithinMs;
        }

        /// <summary>Whether the selection is moving fast, given the row selected at <paramref name="nowMs"/>; call it once per frame.</summary>
        public bool IsFast(int selectedRow, double nowMs)
        {
            if (selectedRow != lastRow)
            {
                fast = nowMs - lastMoveMs < fastWithinMs;
                lastRow = selectedRow;
                lastMoveMs = nowMs;
            }
            else if (nowMs - lastMoveMs >= fastWithinMs)
            {
                fast = false;
            }
            return fast;
        }
    }
}
