using OpenRT.Formats;

namespace OpenRT
{
    /// <summary>
    /// The words of the results' rating tile. The rating code hands over numbers (<see cref="Rating.PlayRating"/>); they are
    /// worded here, beside the screens.
    /// </summary>
    public static class RatingWords
    {
        /// <summary>The heading of the tile: the Rhythm Score, or with the official ratings on, the official performance points.</summary>
        public static string Heading(bool official) =>
            official ? Texts.Results.RhythmTyperPoints() : Texts.Results.PlayRating();

        /// <summary>
        /// The heading of the tile of a lane play just ended, where it names the rules the play was judged by. An id that
        /// names no other rules reads as those of <see cref="OrtrReplay.RulesetVsrgContinuous"/>.
        /// </summary>
        public static string LaneHeading(ulong rulesetId) => rulesetId switch
        {
            OrtrReplay.RulesetPulseLanes => Texts.Results.LanePulseHeading(),
            OrtrReplay.RulesetVsrgTimedOd => Texts.Results.LaneTimedHeading(),
            _ => Texts.Results.LaneContinuousHeading()
        };

        /// <summary>What the tile shows for a play with no rating.</summary>
        public static string Unrated() => Texts.Common.RatingMissing();
    }
}
