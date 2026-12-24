using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace OpenRT.TextGenerator
{
    /// <summary>
    /// Writes the body of every <c>static partial string</c> method without one in the classes nested in <c>OpenRT.Texts</c>,
    /// and the list of all of them (<c>OpenRT.Localization.TextCatalog</c>). With the build property <c>RequireAllTexts</c> it
    /// also fails on a text that the English files have no words for.
    /// </summary>
    [Generator(LanguageNames.CSharp)]
    public sealed class TextGenerator : IIncrementalGenerator
    {
        private const string Category = "Texts";

        public static readonly DiagnosticDescriptor BadNote = new("ORT001", "A text needs a note",
            "The text '{0}' needs a note in a <summary> doc comment that is valid XML (write & as &amp;)", Category,
            DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor BadShape = new("ORT002", "A text cannot be made",
            "The text '{0}' cannot be made: {1}", Category, DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor OpenText = new("ORT003", "A release needs all English texts",
            "The text '{0}' has no words in Resources/Texts/en/{1}.ftl, and a release needs all English texts", Category,
            DiagnosticSeverity.Error, true);

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var texts = context.SyntaxProvider.CreateSyntaxProvider(
                    static (node, _) => node is MethodDeclarationSyntax { Body: null, ExpressionBody: null, Parent: ClassDeclarationSyntax } method
                        && method.Modifiers.Any(SyntaxKind.PartialKeyword),
                    static (syntax, cancel) => Read(syntax, cancel))
                .Where(static text => text != null)
                .Select(static (text, _) => text!)
                .Collect();

            var requireAll = context.AnalyzerConfigOptionsProvider.Select(static (options, _) =>
                options.GlobalOptions.TryGetValue("build_property.RequireAllTexts", out var value)
                && string.Equals(value, "true", StringComparison.OrdinalIgnoreCase));

            var english = context.AdditionalTextsProvider
                .Where(static file => IsEnglishFile(file.Path))
                .Select(static (file, cancel) => new EnglishFile(Path.GetFileNameWithoutExtension(file.Path), file.GetText(cancel)?.ToString() ?? ""))
                .Collect();

            context.RegisterSourceOutput(texts.Combine(requireAll).Combine(english),
                static (output, input) => Write(output, input.Left.Left, input.Left.Right, input.Right));
        }

        private static bool IsEnglishFile(string path) =>
            path.EndsWith(".ftl", StringComparison.OrdinalIgnoreCase)
            && Path.GetFileName(Path.GetDirectoryName(path)) == "en";

        // ---------------------------------------------------------------- reading a declaration

        private static TextMethod? Read(GeneratorSyntaxContext context, CancellationToken cancel)
        {
            var declaration = (MethodDeclarationSyntax)context.Node;
            if (context.SemanticModel.GetDeclaredSymbol(declaration, cancel) is not { } method) return null;
            var screen = method.ContainingType;
            if (screen.ContainingType is not { Name: "Texts", ContainingType: null } texts
                || texts.ContainingNamespace.ToDisplayString() != "OpenRT")
                return null;

            string? problem = null;
            if (!method.IsStatic) problem = "it must be static";
            else if (method.ReturnType.SpecialType != SpecialType.System_String) problem = "it must return a string";
            else if (method.TypeParameters.Length > 0) problem = "it must not have type parameters";

            var values = new List<TextValueShape>();
            foreach (var parameter in method.Parameters)
            {
                string? type = parameter.Type.SpecialType switch
                {
                    SpecialType.System_Int32 => "int",
                    SpecialType.System_Int64 => "long",
                    SpecialType.System_String => "string",
                    _ => null
                };
                if (type == null || parameter.RefKind != RefKind.None)
                    problem ??= $"the value '{parameter.Name}' must be an int, a long or a string";
                values.Add(new TextValueShape(parameter.Name, type ?? "string"));
            }

            string screenKey = Hyphenate(screen.Name);
            string name = Hyphenate(method.Name);
            string key = $"{screenKey}-{name}";
            string? part = null;
            foreach (var attribute in method.GetAttributes())
            {
                if (attribute.AttributeClass?.ToDisplayString() != "OpenRT.Localization.TextPartAttribute") continue;
                var arguments = attribute.ConstructorArguments;
                if (arguments.Length == 2 && arguments[0].Value is string of && arguments[1].Value is string named)
                {
                    key = $"{screenKey}-{Hyphenate(of)}";
                    part = named;
                }
            }

            string note = "";
            var valueNotes = new Dictionary<string, string>();
            bool noted = TryReadNote(declaration, out note, valueNotes);

            var location = declaration.Identifier.GetLocation();
            var span = location.GetLineSpan();
            return new TextMethod(
                screen.Name, screenKey, method.Name, method.DeclaredAccessibility == Accessibility.Public ? "public" : "internal",
                key, part, name.Replace('-', ' '), values.ToImmutableArray(),
                values.Select(v => valueNotes.TryGetValue(v.Name, out var about) ? about : "").ToImmutableArray(),
                noted ? note : "", problem, span.Path, location.SourceSpan, span.Span);
        }

        // The doc comment is read from its own lines, so that it is found whether or not the build writes a documentation file.
        private static bool TryReadNote(MethodDeclarationSyntax declaration, out string note, Dictionary<string, string> values)
        {
            note = "";
            var xml = new StringBuilder("<note>");
            foreach (string raw in declaration.GetLeadingTrivia().ToFullString().Split('\n'))
            {
                string line = raw.Trim();
                if (!line.StartsWith("///", StringComparison.Ordinal)) continue;
                xml.Append(line.Substring(3).Trim()).Append('\n');
            }
            xml.Append("</note>");

            XElement root;
            try
            {
                root = XElement.Parse(xml.ToString(), LoadOptions.PreserveWhitespace);
            }
            catch (XmlException)
            {
                return false;
            }

            note = root.Element("summary") is { } summary ? string.Join("\n", Lines(summary)) : "";
            foreach (var parameter in root.Elements("param"))
            {
                if (parameter.Attribute("name")?.Value is { } name) values[name] = string.Join(" ", Lines(parameter));
            }
            return note.Length > 0;
        }

        private static IEnumerable<string> Lines(XElement element) =>
            WordsOf(element).Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0);

        // An empty tag such as <see cref="..."/> stands for the name it points at, which would otherwise be lost from the note.
        private static string WordsOf(XElement element) => string.Concat(element.Nodes().Select(node => node switch
        {
            XText text => text.Value,
            XElement { IsEmpty: true } tag =>
                (tag.Attribute("cref") ?? tag.Attribute("langword") ?? tag.Attribute("name"))?.Value ?? "",
            XElement tag => WordsOf(tag),
            _ => ""
        }));

        /// <summary><c>SongSelect</c> becomes <c>song-select</c>, the form of screen and key names in the files.</summary>
        public static string Hyphenate(string name)
        {
            var result = new StringBuilder(name.Length + 8);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (char.IsUpper(c) && i > 0
                    && (!char.IsUpper(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]))))
                    result.Append('-');
                result.Append(char.ToLowerInvariant(c));
            }
            return result.ToString();
        }

        // ---------------------------------------------------------------- writing

        private static void Write(SourceProductionContext output, ImmutableArray<TextMethod> found, bool requireAll,
            ImmutableArray<EnglishFile> english)
        {
            var texts = found.OrderBy(t => t.Key, StringComparer.Ordinal).ThenBy(t => t.Part ?? "", StringComparer.Ordinal).ToList();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var text in texts)
            {
                string entry = text.Part == null ? text.Key : $"{text.Key}.{text.Part}";
                string? problem = text.Problem ?? (seen.Add(entry) ? null : $"another text already has the key '{entry}'");
                if (problem != null) output.ReportDiagnostic(Diagnostic.Create(BadShape, text.Location, entry, problem));
                if (text.Note.Length == 0) output.ReportDiagnostic(Diagnostic.Create(BadNote, text.Location, entry));
                if (requireAll && !english.Any(file => file.Screen == text.ScreenKey && HasWords(file.Text, text.Key, text.Part)))
                    output.ReportDiagnostic(Diagnostic.Create(OpenText, text.Location, entry, text.ScreenKey));
            }

            var numbered = texts.Select((text, number) => (Text: text, Number: number)).ToList();
            foreach (var screen in numbered.GroupBy(x => x.Text.ScreenClass).OrderBy(g => g.Key, StringComparer.Ordinal))
                output.AddSource($"Texts.{screen.Key}.g.cs", SourceText.From(Screen(screen.Key, screen.ToList()), Encoding.UTF8));
            output.AddSource("TextCatalog.g.cs", SourceText.From(Catalog(texts), Encoding.UTF8));
        }

        private static string Screen(string screen, List<(TextMethod Text, int Number)> texts)
        {
            var code = new StringBuilder();
            code.AppendLine("// <auto-generated/>");
            code.AppendLine("#nullable enable");
            code.AppendLine("namespace OpenRT");
            code.AppendLine("{");
            code.AppendLine("    public static partial class Texts");
            code.AppendLine("    {");
            code.AppendLine($"        public static partial class {screen}");
            code.AppendLine("        {");
            foreach (var (text, number) in texts)
            {
                string parameters = string.Join(", ", text.Values.Select(v => $"{v.Type} @{v.Name}"));
                string signature = $"            {text.Accessibility} static partial string {text.Method}({parameters})";
                if (text.Values.Length == 0)
                {
                    code.AppendLine($"{signature} => global::OpenRT.Localization.TextStore.Fixed({number});");
                    continue;
                }
                bool one = text.Values.Length == 1;
                string keyType = one ? text.Values[0].Type : $"({string.Join(", ", text.Values.Select(v => v.Type))})";
                string key = one ? $"@{text.Values[0].Name}" : $"({string.Join(", ", text.Values.Select(v => "@" + v.Name))})";
                string values = string.Join(", ", text.Values.Select(v => $"new global::OpenRT.Localization.TextValue(\"{v.Name}\", @{v.Name})"));
                string cache = $"cached{text.Method}{number}";
                code.AppendLine($"            private static readonly global::OpenRT.Localization.TextCache<{keyType}> {cache} = new({number});");
                code.AppendLine($"{signature} =>");
                code.AppendLine($"                {cache}.Find({key}) ?? {cache}.Build({key}, {values});");
            }
            code.AppendLine("        }");
            code.AppendLine("    }");
            code.AppendLine("}");
            return code.ToString();
        }

        private static string Catalog(List<TextMethod> texts)
        {
            var code = new StringBuilder();
            code.AppendLine("// <auto-generated/>");
            code.AppendLine("#nullable enable");
            code.AppendLine("namespace OpenRT.Localization");
            code.AppendLine("{");
            code.AppendLine("    internal static partial class TextCatalog");
            code.AppendLine("    {");
            code.AppendLine("        /// <summary>Every text of the game; a text's number is its place here.</summary>");
            code.AppendLine("        public static readonly TextEntry[] All =");
            code.AppendLine("        {");
            foreach (var text in texts)
            {
                string part = text.Part == null ? "null" : Literal(text.Part);
                string values = string.Join(", ", text.Values.Select((v, i) => $"({Literal(v.Name)}, {Literal(text.ValueNotes[i])})"));
                string array = text.Values.Length == 0
                    ? "global::System.Array.Empty<(string, string)>()"
                    : $"new (string, string)[] {{ {values} }}";
                code.AppendLine($"            new({Literal(text.ScreenKey)}, {Literal(text.Key)}, {part}, {Literal(text.Words)}, {array}, {Literal(text.Note)}),");
            }
            code.AppendLine("        };");
            code.AppendLine("    }");
            code.AppendLine("}");
            return code.ToString();
        }

        private static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);

        // ---------------------------------------------------------------- the release rule

        // Whether the file has words for a key, or for a part of it. Only where an entry starts is looked at; that the file is
        // well formed is for the tests, which read it with the game's own reader.
        private static bool HasWords(string file, string key, string? part)
        {
            string[] lines = file.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (!StartsEntry(lines[i], key, out string rest)) continue;
                if (part == null) return rest.Length > 0 || Continues(lines, i + 1);
                for (int j = i + 1; j < lines.Length; j++)
                {
                    string line = lines[j];
                    // The next entry, a comment or a term ends this one; a closing brace may stand in the first column.
                    if (line.Length > 0 && (char.IsLetter(line[0]) || line[0] == '#' || line[0] == '-')) break;
                    if (StartsEntry(line.TrimStart(), "." + part, out string words))
                        return words.Length > 0 || Continues(lines, j + 1);
                }
                return false;
            }
            return false;
        }

        private static bool StartsEntry(string line, string name, out string rest)
        {
            rest = "";
            if (!line.StartsWith(name, StringComparison.Ordinal)) return false;
            string after = line.Substring(name.Length).TrimStart();
            if (!after.StartsWith("=", StringComparison.Ordinal)) return false;
            rest = after.Substring(1).Trim();
            return true;
        }

        // Whether the words of an entry start on a later, indented line.
        private static bool Continues(string[] lines, int from)
        {
            for (int i = from; i < lines.Length; i++)
            {
                if (lines[i].Trim().Length == 0) continue;
                return char.IsWhiteSpace(lines[i][0]) && !lines[i].TrimStart().StartsWith(".", StringComparison.Ordinal);
            }
            return false;
        }

        // ---------------------------------------------------------------- what is remembered between builds

        private readonly struct TextValueShape : IEquatable<TextValueShape>
        {
            public TextValueShape(string name, string type) => (Name, Type) = (name, type);

            public string Name { get; }
            public string Type { get; }

            public bool Equals(TextValueShape other) => Name == other.Name && Type == other.Type;

            public override bool Equals(object? obj) => obj is TextValueShape other && Equals(other);

            public override int GetHashCode() => Name.GetHashCode() ^ Type.GetHashCode();
        }

        private readonly struct EnglishFile : IEquatable<EnglishFile>
        {
            public EnglishFile(string screen, string text) => (Screen, Text) = (screen, text);

            public string Screen { get; }
            public string Text { get; }

            public bool Equals(EnglishFile other) => Screen == other.Screen && Text == other.Text;

            public override bool Equals(object? obj) => obj is EnglishFile other && Equals(other);

            public override int GetHashCode() => Screen.GetHashCode() ^ Text.GetHashCode();
        }

        private sealed class TextMethod : IEquatable<TextMethod>
        {
            private readonly string path;
            private readonly TextSpan span;
            private readonly LinePositionSpan lines;

            public TextMethod(string screenClass, string screenKey, string method, string accessibility, string key, string? part,
                string words, ImmutableArray<TextValueShape> values, ImmutableArray<string> valueNotes, string note, string? problem,
                string path, TextSpan span, LinePositionSpan lines)
            {
                ScreenClass = screenClass;
                ScreenKey = screenKey;
                Method = method;
                Accessibility = accessibility;
                Key = key;
                Part = part;
                Words = words;
                Values = values;
                ValueNotes = valueNotes;
                Note = note;
                Problem = problem;
                this.path = path;
                this.span = span;
                this.lines = lines;
            }

            public string ScreenClass { get; }
            public string ScreenKey { get; }
            public string Method { get; }
            public string Accessibility { get; }
            public string Key { get; }
            public string? Part { get; }
            public string Words { get; }
            public ImmutableArray<TextValueShape> Values { get; }
            public ImmutableArray<string> ValueNotes { get; }
            public string Note { get; }
            public string? Problem { get; }

            public Location Location => Location.Create(path, span, lines);

            public bool Equals(TextMethod? other) => other != null
                && ScreenClass == other.ScreenClass && Method == other.Method && Accessibility == other.Accessibility
                && Key == other.Key && Part == other.Part && Note == other.Note && Problem == other.Problem
                && path == other.path && span.Equals(other.span)
                && Values.SequenceEqual(other.Values) && ValueNotes.SequenceEqual(other.ValueNotes);

            public override bool Equals(object? obj) => Equals(obj as TextMethod);

            public override int GetHashCode() => Key.GetHashCode() ^ span.GetHashCode();
        }
    }
}
