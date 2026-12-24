using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Linguini.Bundle;
using Linguini.Bundle.Builder;
using Linguini.Bundle.Errors;
using Linguini.Shared.Types.Bundle;
using Linguini.Syntax.Ast;
using Linguini.Syntax.Parser;

namespace OpenRT.Localization
{
    /// <summary>One thing a file can show: an entry's own words, or one of its attributes.</summary>
    /// <param name="Screen">The file's name without <c>.ftl</c>.</param>
    /// <param name="Variables">The values its words ask for.</param>
    public sealed record FluentText(string Screen, string Key, string? Part, IReadOnlySet<string> Variables);

    /// <summary>
    /// The Fluent files (https://projectfluent.org) of one language, one per screen. This is the only class that knows the
    /// library which reads them (Linguini), so it can be replaced without touching the rest. A file or an entry with a mistake
    /// is left out and told in <see cref="Mistakes"/>; reading never throws.
    /// </summary>
    public sealed class FluentFiles
    {
        private readonly FluentBundle bundle;
        private readonly List<FluentText> texts = new();
        private readonly List<string> mistakes = new();

        private FluentFiles(string language) => bundle = Bundle(language);

        /// <summary>Everything the files can show.</summary>
        public IReadOnlyList<FluentText> Texts => texts;

        /// <summary>What could not be read, each with the file it is in.</summary>
        public IReadOnlyList<string> Mistakes => mistakes;

        /// <summary>Reads the files of <paramref name="language"/> in <paramref name="folder"/><c>/language</c>.</summary>
        public static FluentFiles Read(string folder, string language)
        {
            var files = new FluentFiles(language);
            string directory = Path.Combine(folder, language);
            string[] paths;
            try
            {
                paths = Directory.GetFiles(directory, "*.ftl").OrderBy(p => p, StringComparer.Ordinal).ToArray();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                files.mistakes.Add($"ERR_TEXTS_FOLDER_UNREADABLE: {directory}: {ex.Message}");
                return files;
            }

            foreach (string path in paths)
                files.Add(Path.GetFileNameWithoutExtension(path), path, () => File.ReadAllText(path, Encoding.UTF8));
            return files;
        }

        /// <summary>The English files as they were when the program was built, which it carries inside itself.</summary>
        public static FluentFiles ReadBuiltIn()
        {
            // The names OpenRT.csproj gives the embedded files.
            const string prefix = "Texts.en.";
            var files = new FluentFiles(TextSet.English);
            var program = typeof(FluentFiles).Assembly;
            foreach (string name in program.GetManifestResourceNames()
                         .Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal))
            {
                files.Add(Path.GetFileNameWithoutExtension(name.Substring(prefix.Length)), name, () =>
                {
                    using var reader = new StreamReader(program.GetManifestResourceStream(name)!, Encoding.UTF8);
                    return reader.ReadToEnd();
                });
            }
            return files;
        }

        private static FluentBundle Bundle(string language)
        {
            // The language decides the plural forms; a folder that names no known one gets the English forms.
            try
            {
                return Build(language);
            }
            catch (CultureNotFoundException)
            {
                return Build("en");
            }

            static FluentBundle Build(string language) =>
                LinguiniBuilder.Builder().Locale(language).SkipResources().SetUseIsolating(false).UncheckedBuild();
        }

        private void Add(string screen, string path, Func<string> read)
        {
            try
            {
                string content = read();
                var resource = LinguiniParser.FromFragment(content, path).Parse();
                foreach (var error in resource.Errors)
                    mistakes.Add($"ERR_TEXTS_FILE_INVALID: {path}, line {error.Row}: {error.Message}");

                foreach (var message in resource.Entries.OfType<AstMessage>())
                {
                    string key = message.Id.ToString();
                    if (bundle.HasMessage(key))
                    {
                        mistakes.Add($"ERR_TEXTS_FILE_INVALID: {path}: '{key}' is written twice; the first one counts");
                        continue;
                    }
                    bundle.AddResourceOverriding(new Resource(new List<IEntry> { message }, new()));
                    if (message.Value != null) texts.Add(new FluentText(screen, key, null, Variables(message.Value)));
                    foreach (var attribute in message.Attributes)
                        texts.Add(new FluentText(screen, key, attribute.Id.ToString(), Variables(attribute.Value)));
                }
                // Terms are words the entries of any file may refer to.
                var terms = resource.Entries.Where(e => e is AstTerm).ToList();
                if (terms.Count > 0) bundle.AddResourceOverriding(new Resource(terms, new()));
            }
            // A file the reader cannot cope with must not stop the game, whatever the library throws.
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                mistakes.Add($"ERR_TEXTS_FILE_UNREADABLE: {path}: {ex.Message}");
            }
        }

        /// <summary>Whether the files have words for <paramref name="key"/>, or for its attribute <paramref name="part"/>.</summary>
        public bool Has(string key, string? part) => PatternOf(key, part) != null;

        /// <summary>
        /// The words of <paramref name="key"/> with <paramref name="values"/> put in. False when the files have none, or when they
        /// ask for something that is not there, with <paramref name="mistake"/> saying what.
        /// </summary>
        public bool TryFormat(string key, string? part, IReadOnlyList<TextValue> values, out string text, out string? mistake)
        {
            text = "";
            mistake = null;
            if (PatternOf(key, part) is not { } pattern) return false;

            var arguments = new Dictionary<string, IFluentType>(values.Count);
            foreach (var value in values)
            {
                arguments[value.Name] = value.Words is { } words ? (FluentString)words : new WrittenNumber(value.Number, value.Written);
            }

            try
            {
                if (bundle.TryGetPattern(pattern, arguments, out string? result, out IList<FluentError>? errors))
                {
                    text = result;
                    return true;
                }
                mistake = $"ERR_TEXTS_ENTRY_INVALID: '{key}': {string.Join("; ", errors.Select(e => e.ToString()))}";
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                mistake = $"ERR_TEXTS_ENTRY_INVALID: '{key}': {ex.Message}";
            }
            return false;
        }

        private Pattern? PatternOf(string key, string? part)
        {
            if (!bundle.TryGetAstMessage(key, out var message)) return null;
            if (part == null) return message.Value;
            foreach (var attribute in message.Attributes)
            {
                if (attribute.Id.ToString() == part) return attribute.Value;
            }
            return null;
        }

        private static IReadOnlySet<string> Variables(Pattern pattern)
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            Collect(pattern, found);
            return found;
        }

        private static void Collect(Pattern pattern, HashSet<string> found)
        {
            foreach (var element in pattern.Elements)
            {
                if (element is Placeable placeable) Collect(placeable.Expression, found);
            }
        }

        private static void Collect(IExpression expression, HashSet<string> found)
        {
            switch (expression)
            {
                case VariableReference variable:
                    found.Add(variable.Id.ToString());
                    break;
                case Placeable inner:
                    Collect(inner.Expression, found);
                    break;
                case SelectExpression select:
                    Collect(select.Selector, found);
                    foreach (var variant in select.Variants) Collect(variant.Value, found);
                    break;
                case FunctionReference function:
                    foreach (var argument in function.Arguments.PositionalArgs) Collect(argument, found);
                    break;
            }
        }

        // A number that chooses its plural form as a number and is written as the game writes numbers, which the library would
        // otherwise do without thousands separators. It counts as a plain number to the library, so that a variant such as
        // [0] still matches it.
        private sealed record WrittenNumber : FluentNumber, IFluentType
        {
            private readonly string written;

            public WrittenNumber(long number, string written)
                : base((FluentNumber)(double)number) => this.written = written;

            protected override Type EqualityContract => typeof(FluentNumber);

            string IFluentType.AsString() => written;

            IFluentType IFluentType.Copy() => this;
        }
    }
}
