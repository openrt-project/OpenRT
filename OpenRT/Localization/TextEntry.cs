using System;
using System.Globalization;

namespace OpenRT.Localization
{
    /// <summary>
    /// A text of the game as the code declares it. The build makes one for each method of <see cref="Texts"/>
    /// (<see cref="TextCatalog.All"/>).
    /// </summary>
    /// <param name="Screen">The screen it belongs to, which names its file: <c>song-select</c>.</param>
    /// <param name="Key">The name of its entry in that file.</param>
    /// <param name="Part">The attribute of the entry that holds it, or null for the entry's own words.</param>
    /// <param name="Words">The method's name as plain words, which stands in for words that are not written.</param>
    /// <param name="Values">The values the code passes, each with what it can look like.</param>
    /// <param name="Note">What a writer has to know, from the method's doc comment.</param>
    public sealed record TextEntry(string Screen, string Key, string? Part, string Words, (string Name, string Note)[] Values, string Note)
    {
        /// <summary>The key, with the part after a dot where there is one.</summary>
        public string FullKey => Part == null ? Key : $"{Key}.{Part}";
    }

    /// <summary>
    /// Makes a text method a part of another entry: <c>[TextPart(nameof(MenuRail), "description")]</c> puts its words in the
    /// attribute <c>.description</c> below the entry of <c>MenuRail</c>, so that what belongs together is written together.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class TextPartAttribute : Attribute
    {
        public TextPartAttribute(string of, string part) => (Of, Part) = (of, part);

        /// <summary>The method whose entry holds this text.</summary>
        public string Of { get; }

        /// <summary>The name of the attribute in that entry.</summary>
        public string Part { get; }
    }

    /// <summary>A value the code passes into a text: a whole number or words.</summary>
    public readonly struct TextValue
    {
        public TextValue(string name, long number) => (Name, Number, Words) = (name, number, null);

        public TextValue(string name, string words) => (Name, Number, Words) = (name, 0, words ?? "");

        public string Name { get; }
        public long Number { get; }

        /// <summary>Null for a number.</summary>
        public string? Words { get; }

        /// <summary>The value as players read it: a number with thousands separators, the same on every computer (1,807).</summary>
        public string Written => Words ?? Number.ToString("N0", CultureInfo.InvariantCulture);
    }
}
