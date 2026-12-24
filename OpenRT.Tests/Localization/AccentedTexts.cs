using System.Runtime.InteropServices;
using System.Text;
using Linguini.Syntax.Ast;
using Linguini.Syntax.Parser;
using OpenRT.Localization;

namespace OpenRT.Tests.Localization
{
    /// <summary>
    /// The English words of the game with an accent on every letter (Settings becomes Šéţţîñĝš), so that a letter without one
    /// on a screen did not come from the text files. Keys, value names and plural forms stay as they are, and so do the values
    /// the code passes in.
    /// </summary>
    internal static class AccentedTexts
    {
        private const string Plain = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
        private const string Marked = "ÅƁÇÐÉƑĜĤÎĴĶĻḾÑÖÞǪŔŠŢÛṼŴẌÝŽåƀçðéƒĝĥîĵķļɱñöþɋŕšţûṽŵẍýž";

        /// <summary><paramref name="words"/> with each of the letters A to Z replaced by a look-alike that carries a mark.</summary>
        public static string Mark(string words) => string.Create(words.Length, words, (marked, source) =>
        {
            for (int i = 0; i < source.Length; i++)
            {
                int letter = Plain.IndexOf(source[i]);
                marked[i] = letter < 0 ? source[i] : Marked[letter];
            }
        });

        /// <summary>
        /// The accented words as the game would read them from files. Nothing stands behind them, so an entry that could not be
        /// marked shows as an open text and not in plain English.
        /// </summary>
        public static TextSet Read()
        {
            using var folder = new TextFolder();
            foreach (string path in Directory.GetFiles(Path.Combine(TextFilesTests.Folder, TextSet.English), "*.ftl"))
                folder.Write(TextSet.English, Path.GetFileNameWithoutExtension(path), MarkFile(File.ReadAllText(path, Encoding.UTF8)));
            var mistakes = new List<string>();
            var texts = TextSet.Read(folder.Path, TextSet.English, mistakes.Add);
            Assert.That(mistakes, Is.Empty, "the accented files read as the English ones do");
            return texts;
        }

        // Only the words between the syntax are marked. The parser hands them out as slices of the file, so each is changed
        // where it stands and everything else keeps its place.
        private static string MarkFile(string content)
        {
            var resource = LinguiniParser.FromFragment(content, "words.ftl").Parse();
            var marked = content.ToCharArray();

            void Slice(ReadOnlyMemory<char> words)
            {
                Assert.That(MemoryMarshal.TryGetString(words, out string? source, out int start, out int length)
                    && ReferenceEquals(source, content), "the parser reads words out of the file's own text");
                Mark(content.Substring(start, length)).CopyTo(0, marked, start, length);
            }

            void Words(Pattern pattern)
            {
                foreach (var element in pattern.Elements)
                {
                    if (element is TextLiteral literal) Slice(literal.Value);
                    else if (element is Placeable placeable) Inside(placeable.Expression);
                }
            }

            void Inside(IExpression expression)
            {
                if (expression is Placeable inner) Inside(inner.Expression);
                else if (expression is TextLiteral quoted) Slice(quoted.Value);
                else if (expression is SelectExpression select)
                {
                    foreach (var variant in select.Variants) Words(variant.Value);
                }
            }

            foreach (var entry in resource.Entries)
            {
                if (entry is AstMessage message)
                {
                    if (message.Value != null) Words(message.Value);
                    foreach (var attribute in message.Attributes) Words(attribute.Value);
                }
                else if (entry is AstTerm term)
                {
                    Words(term.Value);
                    foreach (var attribute in term.Attributes) Words(attribute.Value);
                }
            }
            return new string(marked);
        }
    }
}
