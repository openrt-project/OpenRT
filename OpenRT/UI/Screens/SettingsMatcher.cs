using System.Collections.Generic;
using System.Linq;
using OpenRT.Localization;

namespace OpenRT.UI.Screens
{
    /// <summary>
    /// The rows of a catalog that match a search, per section. Keywords and section names widen what a query touches and every
    /// frame of a search needs the answer, so the rows are matched once per query and the result is reused until the query or the
    /// words in use change. Both the update and the draw thread read it; a result is immutable.
    /// </summary>
    internal sealed class SettingsMatcher
    {
        private sealed record Result(string Text, TextSet Words, IReadOnlyList<IReadOnlyList<SettingRow>> PerSection);

        private readonly IReadOnlyList<SettingsSection> sections;
        private volatile Result? last;

        public SettingsMatcher(IReadOnlyList<SettingsSection> sections)
        {
            this.sections = sections;
        }

        /// <summary>
        /// For each section, the rows that match <paramref name="text"/> (a normalized, non-empty query): first the rows whose label
        /// holds the whole query, then the others, each in catalog order. A query matches word by word, so "hidden fade" also finds
        /// a row that only mentions fading; the row named for it comes first and takes the focus.
        /// </summary>
        public IReadOnlyList<IReadOnlyList<SettingRow>> PerSection(string text)
        {
            var known = last;
            var words = TextStore.Current;
            if (known != null && known.Text == text && ReferenceEquals(known.Words, words)) return known.PerSection;
            var perSection = sections
                .Select(section => (IReadOnlyList<SettingRow>)section.Rows
                    .Where(r => SettingsSearch.Matches(r.Label, r.Description, section.Name, r.Keywords, text))
                    .OrderBy(r => r.Label.Contains(text, System.StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                    .ToList())
                .ToList();
            last = new Result(text, words, perSection);
            return perSection;
        }
    }
}
