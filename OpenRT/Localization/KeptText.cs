using System;

namespace OpenRT.Localization
{
    /// <summary>
    /// One text with a number that a running play draws every frame. The words last built are kept, so that a frame neither
    /// looks a text up nor builds one until the number or the words in use change. Use it from one thread.
    /// </summary>
    internal sealed class KeptText
    {
        private readonly Func<int, string> words;
        private TextSet? from;
        private int number;
        private string text = "";

        /// <param name="words">The method of <see cref="Texts"/> that puts the number into its words.</param>
        public KeptText(Func<int, string> words) => this.words = words;

        public string Of(int value)
        {
            var current = TextStore.Current;
            if (!ReferenceEquals(current, from) || value != number)
            {
                text = words(value);
                number = value;
                from = current;
            }
            return text;
        }
    }
}
