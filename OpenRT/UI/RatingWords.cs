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

        /// <summary>What the tile shows for a play with no rating.</summary>
        public static string Unrated() => Texts.Common.RatingMissing();
    }
}
