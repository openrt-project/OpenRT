using System.Buffers.Binary;
using System.Reflection;
using System.Reflection.Emit;
using OpenRT.Localization;

namespace OpenRT.Tests.Localization
{
    /// <summary>
    /// Words of a text that nothing reads never show: either the code still writes words of its own in that place, or the
    /// text is left over. Asked of the compiled game, which names every method it calls.
    /// </summary>
    [TestFixture]
    public class TextsAreReadTests
    {
        private const BindingFlags Declared =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        [Test]
        public void EveryDeclaredTextIsReadByTheGame()
        {
            var texts = typeof(Texts).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
                .SelectMany(screen => screen.GetMethods(Declared))
                .ToList();
            Assert.That(texts, Has.Count.EqualTo(TextCatalog.All.Length), "each method of a screen's class is one text");

            var unread = Unread(typeof(Texts).Module, texts).Select(text => $"Texts.{text.DeclaringType!.Name}.{text.Name}").ToList();

            Assert.That(unread, Is.Empty,
                "Nothing in the game reads these texts, so their words never show. Draw each where the code writes words of " +
                "its own, or remove its declaration from OpenRT/Texts and its entry from the .ftl file:\n" + string.Join("\n", unread));
        }

        [Test]
        public void TheScanTellsAMethodThatIsReadFromOneThatIsOnlyNamed()
        {
            var methods = new[] { nameof(Called), nameof(HandedOver), nameof(OnlyNamed) }
                .Select(name => typeof(TextsAreReadTests).GetMethod(name, Declared)!)
                .ToList();

            Assert.That(Unread(typeof(TextsAreReadTests).Module, methods).Select(m => m.Name), Is.EqualTo(new[] { nameof(OnlyNamed) }));
        }

        // What the second test looks for. Nothing calls Reads.
        private static string Called() => "";

        private static string HandedOver() => "";

        private static string OnlyNamed() => "";

        internal static string Reads() => Called() + new Func<string>(HandedOver)() + nameof(OnlyNamed);

        /// <summary>
        /// Those of <paramref name="methods"/>, all of <paramref name="module"/>, that no method of it calls or hands over as a
        /// delegate.
        /// </summary>
        private static IEnumerable<MethodInfo> Unread(Module module, IReadOnlyList<MethodInfo> methods)
        {
            var wanted = methods.Select(m => m.MetadataToken).ToHashSet();
            var read = new HashSet<int>();
            // The second byte of ldftn, which takes a method as a delegate does.
            byte ldftn = unchecked((byte)OpCodes.Ldftn.Value);
            foreach (Type type in module.GetTypes())
            {
                foreach (MethodBase method in type.GetMethods(Declared).Concat<MethodBase>(type.GetConstructors(Declared)))
                {
                    byte[] code = method.GetMethodBody()?.GetILAsByteArray() ?? [];
                    for (int i = 0; i + sizeof(int) < code.Length; i++)
                    {
                        if (code[i] != OpCodes.Call.Value && !(i > 0 && code[i - 1] == 0xFE && code[i] == ldftn)) continue;
                        int token = BinaryPrimitives.ReadInt32LittleEndian(code.AsSpan(i + 1));
                        if (wanted.Contains(token)) read.Add(token);
                    }
                }
            }
            return methods.Where(m => !read.Contains(m.MetadataToken));
        }
    }
}
