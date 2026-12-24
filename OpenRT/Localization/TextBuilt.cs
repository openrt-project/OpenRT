using System;

namespace OpenRT.Localization
{
    /// <summary>
    /// A list made from texts, such as the choices of a dropdown or a line of key hints: built once from the words in use and
    /// again when those change, so that drawing it every frame builds nothing. Safe to read from any thread.
    /// </summary>
    internal sealed class TextBuilt<T> where T : class
    {
        // One record, so that a reader never takes the value of one set of words for that of another.
        private sealed record Built(TextSet From, T Value);

        private readonly Func<T> build;
        private volatile Built? last;

        public TextBuilt(Func<T> build) => this.build = build;

        public T Value
        {
            get
            {
                var texts = TextStore.Current;
                var built = last;
                if (built == null || !ReferenceEquals(built.From, texts)) last = built = new Built(texts, build());
                return built.Value;
            }
        }
    }
}
