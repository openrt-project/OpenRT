using System;
using System.Diagnostics.CodeAnalysis;

namespace OpenRT.Localization
{
    /// <summary>
    /// What is made from texts: a list such as the choices of a dropdown or a line of key hints, or a line that data which
    /// outlives a frame holds, such as a play result. It is built from the words in use when first read and again only when
    /// those change, so that drawing it every frame builds nothing. What builds it asks for the words itself, from ids and
    /// numbers. A value given instead stays as it is, for a name that is data. Safe to read from any thread.
    /// </summary>
    public sealed class TextBuilt<T> where T : class
    {
        // One record, so that a reader never takes the value of one set of words for that of another.
        private sealed record Built(TextSet From, T Value);

        private readonly Func<T> build;
        private volatile Built? last;

        public TextBuilt(Func<T> build) => this.build = build;

        [return: NotNullIfNotNull(nameof(value))]
        public static implicit operator TextBuilt<T>?(T? value) => value == null ? null : new TextBuilt<T>(() => value);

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

    public static class TextBuilt
    {
        /// <summary>A line from <paramref name="ask"/>, or null when it has none to give now.</summary>
        public static TextBuilt<string>? IfAny(Func<string?> ask) =>
            ask() == null ? null : new TextBuilt<string>(() => ask() ?? "");
    }
}
