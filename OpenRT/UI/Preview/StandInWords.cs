using System;

namespace OpenRT.UI.Preview
{
    /// <summary>
    /// The words an invented screen puts where the running game puts words of its text files: status lines, key hints, labels,
    /// ages. A test of those files replaces <see cref="Say"/>, so that what a screen writes by itself stands out from what it
    /// was handed. Names of songs and people are data and do not pass through it.
    /// </summary>
    internal static class StandInWords
    {
        /// <summary>Gives the words to hand to a screen for <c>words</c>; the words themselves unless a test says otherwise.</summary>
        internal static Func<string, string> Say { get; set; } = static words => words;
    }
}
