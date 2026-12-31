using System.Collections.Generic;

namespace OpenRT.Beatmaps.Filtering
{
    /// <summary>A numeric property a search keyword can constrain.</summary>
    public enum NumericField
    {
        /// <summary>The rating the caller shows for a difficulty (<c>rr</c>); see <see cref="SearchContext.RatingOf"/>.</summary>
        Rating,

        /// <summary>
        /// The same shown rating (<c>stars</c>, <c>star</c>, <c>sr</c>), or the star rating stored with the difficulty when
        /// the caller supplies no rating source.
        /// </summary>
        Stars,

        /// <summary>The BPM of the set (<c>bpm</c>).</summary>
        Bpm,

        /// <summary>The length of a difficulty in milliseconds (<c>length</c>).</summary>
        Length,

        /// <summary>The overall difficulty (<c>od</c>).</summary>
        OverallDifficulty,

        /// <summary>The number of notes in a difficulty (<c>notes</c>).</summary>
        Notes,

        /// <summary>The number of hold notes in a difficulty (<c>holds</c>).</summary>
        Holds,

        /// <summary>The number of typing sections in a difficulty (<c>typing</c>).</summary>
        Typing,

        /// <summary>The number of keys or lanes in a difficulty (<c>key</c>, <c>keys</c>, <c>k</c>).</summary>
        Keys,

        /// <summary>The number of rolls in a difficulty (<c>rolls</c>).</summary>
        Rolls
    }

    /// <summary>A text property a search keyword can constrain.</summary>
    public enum TextField
    {
        Artist,
        Title,
        Mapper,

        /// <summary>The difficulty name (<c>diff</c>, or a bracketed <c>[Insane]</c>).</summary>
        Difficulty,

        /// <summary>The set's tags; the filter is tested against each tag separately.</summary>
        Tag,

        Language
    }

    public readonly record struct NumericCriterion(NumericField Field, OptionalRange<double> Range);

    public readonly record struct TextCriterion(TextField Field, OptionalTextFilter Filter);

    /// <summary>
    /// A parsed search query: keyword conditions that must all hold for a difficulty, plus free-text terms
    /// that must each match one of its text fields. Produced by <see cref="FilterQueryParser"/> and
    /// consumed by <see cref="FilterMatcher"/>.
    /// </summary>
    /// <remarks>
    /// Conditions are kept as lists, not one slot per keyword, so <c>bpm&gt;120 bpm&lt;180</c> and
    /// <c>tag=a tag=b</c> both apply. A new keyword is a new <see cref="NumericField"/> or
    /// <see cref="TextField"/> value, a case in the matcher and one entry in the parser's keyword table.
    /// </remarks>
    public sealed class FilterCriteria
    {
        private readonly List<NumericCriterion> numeric = new();
        private readonly List<TextCriterion> text = new();
        private readonly List<OptionalTextFilter> searchTerms = new();

        public IReadOnlyList<NumericCriterion> Numeric => numeric;

        public IReadOnlyList<TextCriterion> Text => text;

        /// <summary>Free-text terms; every one must match at least one of the text fields of a difficulty.</summary>
        public IReadOnlyList<OptionalTextFilter> SearchTerms => searchTerms;

        /// <summary>Optional gameplay mode filter (e.g. from <c>mode=typing</c>, <c>mode=vsrg</c>, or <c>4k</c>).</summary>
        public GameMode? ModeFilter { get; set; }

        /// <summary>Optional scratch-lane filter (<c>true</c> requires scratch lanes, <c>false</c> forbids them).</summary>
        public bool? ScratchOnly { get; set; }

        /// <summary>Optional exact scratch-lane count required by shorthand such as <c>7k+1</c> or <c>5k+1</c>.</summary>
        public int? RequiredScratchCount { get; set; }

        /// <summary>
        /// Optional active keymode partition applied before sorting so rating sorts never mix Typing and VSRG scales.
        /// </summary>
        public KeymodeKey? ActiveKeymode { get; set; }

        /// <summary>What <see cref="ActiveKeymode"/> lists besides the charts made for it.</summary>
        public LaneLayouts Layouts { get; set; } = LaneLayouts.Default;

        /// <summary>Whether only layouts of two halves match, as shorthand such as <c>4k double</c> asks.</summary>
        public bool RequiresHalves { get; set; }

        /// <summary>True when conflicting mode or scratch conditions make no difficulty able to match.</summary>
        public bool IsUnsatisfiable { get; internal set; }

        /// <summary>The query with every recognised keyword and bracketed difficulty removed.</summary>
        public string SearchText { get; set; } = "";

        /// <summary>True when the query constrains nothing, so every difficulty matches.</summary>
        public bool IsEmpty =>
            !IsUnsatisfiable
            && ModeFilter == null
            && ScratchOnly == null
            && RequiredScratchCount == null
            && !RequiresHalves
            && ActiveKeymode == null
            && numeric.Count == 0
            && text.Count == 0
            && searchTerms.Count == 0;

        internal void RequireMode(GameMode mode)
        {
            if (ModeFilter.HasValue && ModeFilter.Value != mode)
                IsUnsatisfiable = true;
            else
                ModeFilter = mode;
        }

        internal void ExcludeMode(GameMode mode) =>
            RequireMode(mode == GameMode.Typing ? GameMode.Vsrg : GameMode.Typing);

        internal void RequireScratch(bool hasScratch)
        {
            if (ScratchOnly.HasValue && ScratchOnly.Value != hasScratch)
                IsUnsatisfiable = true;
            else
                ScratchOnly = hasScratch;
        }

        internal void RequireScratchCount(int count)
        {
            if (RequiredScratchCount.HasValue && RequiredScratchCount.Value != count)
                IsUnsatisfiable = true;
            else
                RequiredScratchCount = count;
        }

        public void Add(NumericCriterion criterion) => numeric.Add(criterion);

        public void Add(TextCriterion criterion)
        {
            if (criterion.Filter.HasFilter)
                text.Add(criterion);
        }

        public void AddSearchTerm(OptionalTextFilter term)
        {
            if (term.HasFilter)
                searchTerms.Add(term);
        }
    }
}
