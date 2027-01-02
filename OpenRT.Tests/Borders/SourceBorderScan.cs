using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace OpenRT.Tests.Borders
{
    internal readonly record struct SourceFile(string RelativePath, string Content);

    /// <summary>
    /// Roslyn syntax-tree scanners for source-level structural guards: class <c>Game</c> size,
    /// mode-branching lines outside mode code, non-public <c>Game</c> reflection in tests,
    /// locks in <c>UI/Screens</c>, and clean-room rules for <c>Screens</c>.
    /// </summary>
    internal static class SourceBorderScan
    {
        private static readonly HashSet<string> SyncTypeNames = new(StringComparer.Ordinal)
        {
            "Monitor", "SemaphoreSlim", "ReaderWriterLockSlim", "Mutex", "SpinLock", "Lock"
        };

        private static readonly HashSet<string> LegacyDrawingNamespaces = new(StringComparer.Ordinal)
        {
            "OpenRT.Graphics", "Veldrid"
        };

        private static readonly HashSet<string> LegacyDrawingTypes = new(StringComparer.Ordinal)
        {
            "UiPainter", "KitControls", "VeldridRenderer", "SdfShapes", "LayeredShapes",
            "QuadBatch", "FontAtlas", "TextLayout", "TextRasteriser", "OffscreenTarget",
            "TextureManager"
        };

        private static readonly HashSet<string> DirectReflectionMethodNames = new(StringComparer.Ordinal)
        {
            "GetField", "GetFields", "GetProperty", "GetProperties",
            "GetMethod", "GetMethods", "GetEvent", "GetEvents",
            "GetMember", "GetMembers", "GetNestedType", "GetNestedTypes",
            "GetConstructor", "GetConstructors", "InvokeMember"
        };

        private static readonly HashSet<string> ReflectionMethodNames = new(DirectReflectionMethodNames, StringComparer.Ordinal)
        {
            "Get", "Set", "Call", "Invoke", "Field", "Prop",
            "ReadField", "WriteField", "SetField", "GetFieldValue", "SetFieldValue",
            "GetPrivate", "SetPrivate", "ReadPrivate", "WritePrivate",
            "InvokePrivate", "CallPrivate", "InvokeNonPublic"
        };

        public static List<SourceFile> ReadCSharpFiles(string repoRoot, string relativeFolder, bool allowMissing = false)
        {
            string folder = Path.Combine(repoRoot, relativeFolder);
            if (!Directory.Exists(folder))
            {
                if (allowMissing) return new List<SourceFile>();
                throw new DirectoryNotFoundException($"Required source folder not found: {folder}");
            }

            var files = new List<SourceFile>();
            foreach (string path in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(repoRoot, path).Replace('\\', '/');
                if (IsBuildOutput(rel)) continue;
                files.Add(new SourceFile(rel, File.ReadAllText(path)));
            }
            files.Sort((a, b) => StringComparer.Ordinal.Compare(a.RelativePath, b.RelativePath));
            return files;
        }

        public static int CountLines(string content)
        {
            if (string.IsNullOrEmpty(content)) return 0;
            int lines = 1;
            for (int i = 0; i < content.Length; i++)
            {
                if (content[i] == '\n') lines++;
            }
            return content[^1] == '\n' ? lines - 1 : lines;
        }

        public static (int TotalLines, List<string> Files) CountGameClassLines(IEnumerable<SourceFile> openRtFiles)
        {
            int total = 0;
            var matched = new List<string>();
            foreach (var file in openRtFiles)
            {
                var root = CSharpSyntaxTree.ParseText(file.Content).GetCompilationUnitRoot();
                if (!DeclaresTopLevelGameClass(root)) continue;
                total += CountLines(file.Content);
                matched.Add(file.RelativePath);
            }
            matched.Sort(StringComparer.Ordinal);
            return (total, matched);
        }

        public static Dictionary<string, ModeKind> BuildCompiledModeMap(Assembly gameAssembly)
        {
            var map = new Dictionary<string, ModeKind>(StringComparer.Ordinal);
            foreach (var type in ArchitectureBorderScan.TopLevelTypes(gameAssembly))
            {
                var mode = ArchitectureMap.ModeOf(type);
                if (mode != ModeKind.None)
                    map[StripGenericArity(type.FullName ?? type.Name)] = mode;
            }
            return map;
        }

        public static Dictionary<string, int> FindModeBranchingLines(
            IEnumerable<SourceFile> openRtFiles,
            IReadOnlyDictionary<string, ModeKind> compiledModes)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var file in openRtFiles)
            {
                var tree = CSharpSyntaxTree.ParseText(file.Content);
                var root = tree.GetCompilationUnitRoot();
                if (IsModeSpecificFile(file.RelativePath, root, compiledModes)) continue;

                var lines = new HashSet<int>();
                foreach (var node in root.DescendantNodes())
                {
                    if (node is MemberAccessExpressionSyntax ma)
                    {
                        string member = ma.Name.Identifier.ValueText;
                        if (member is "IsTyping" or "IsVsrg")
                            lines.Add(LineNumber(tree, ma));
                        else if (member is "Typing" or "Vsrg" && EndsWithIdentifier(ma.Expression, "GameMode"))
                            lines.Add(LineNumber(tree, ma));
                    }
                    else if (node is IdentifierNameSyntax id && id.Identifier.ValueText is "IsTyping" or "IsVsrg")
                    {
                        if (id.Parent is not MemberAccessExpressionSyntax parentMa || parentMa.Name != id)
                            lines.Add(LineNumber(tree, id));
                    }
                }
                if (lines.Count > 0)
                    counts[file.RelativePath] = lines.Count;
            }
            return counts;
        }

        public static HashSet<string> NonPublicGameMemberNames()
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance
                | BindingFlags.Static | BindingFlags.DeclaredOnly;
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var member in typeof(Game).GetMembers(flags))
            {
                string name = member.Name;
                if (name.StartsWith('<') || name is ".ctor" or ".cctor") continue;
                if (name.StartsWith("get_", StringComparison.Ordinal) || name.StartsWith("set_", StringComparison.Ordinal)) continue;
                names.Add(name);
            }
            return names;
        }

        public static Dictionary<string, int> FindPrivateGameReflectionInTests(
            IEnumerable<SourceFile> testFiles,
            IReadOnlySet<string> nonPublicGameMembers)
        {
            var parsed = new List<(string RelativePath, CompilationUnitSyntax Root)>();
            var gameRigNames = new HashSet<string>(StringComparer.Ordinal) { "Game" };

            foreach (var file in testFiles)
            {
                if (file.RelativePath.StartsWith("OpenRT.Tests/Borders/", StringComparison.Ordinal)) continue;
                var root = CSharpSyntaxTree.ParseText(file.Content).GetCompilationUnitRoot();
                parsed.Add((file.RelativePath, root));
            }

            bool added;
            do
            {
                added = false;
                foreach (var (_, root) in parsed)
                    added |= CollectGameRigTypes(root, gameRigNames);
            }
            while (added);

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var (relativePath, root) in parsed)
            {
                if (!MentionsAnyType(root, gameRigNames)) continue;
                var nonPublicFlagVars = CollectNonPublicFlagNames(root);

                int hits = 0;
                foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
                {
                    if (IsPrivateGameReflectionCall(invocation, nonPublicGameMembers, nonPublicFlagVars))
                        hits++;
                }
                if (hits > 0)
                    counts[relativePath] = hits;
            }
            return counts;
        }

        public static Dictionary<string, int> FindLockSites(IEnumerable<SourceFile> files)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var file in files)
            {
                var root = CSharpSyntaxTree.ParseText(file.Content).GetCompilationUnitRoot();
                int hits = CountLockSitesInTree(root);
                if (hits > 0)
                    counts[file.RelativePath] = hits;
            }
            return counts;
        }

        public static List<string> FindScreensCleanRoomViolations(IEnumerable<SourceFile> screensFiles)
        {
            var found = new List<string>();
            foreach (var file in screensFiles)
            {
                var tree = CSharpSyntaxTree.ParseText(file.Content);
                var root = tree.GetCompilationUnitRoot();

                int locks = CountLockSitesInTree(root);
                if (locks > 0)
                    found.Add($"{file.RelativePath}: {locks} lock/sync site(s) forbidden in OpenRT/Screens/");

                if (IsHostingPath(file.RelativePath)) continue;

                foreach (var u in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
                {
                    string? raw = u.Name?.ToString();
                    if (raw == null) continue;
                    string ns = NormalizeQualifiedName(raw);
                    if (IsLegacyDrawingNamespace(ns) || HasLegacyDrawingTypeSegment(ns))
                        found.Add($"{file.RelativePath}:{LineNumber(tree, u)}: legacy drawing using '{ns}'");
                }

                foreach (var node in root.DescendantNodes())
                {
                    if (node is QualifiedNameSyntax qn && qn.Parent is not UsingDirectiveSyntax and not QualifiedNameSyntax)
                    {
                        string text = NormalizeQualifiedName(qn.ToString());
                        if (IsLegacyDrawingNamespace(text) || HasLegacyDrawingTypeSegment(text))
                            found.Add($"{file.RelativePath}:{LineNumber(tree, qn)}: legacy drawing reference '{text}'");
                    }
                    else if (node is MemberAccessExpressionSyntax ma && ma.Parent is not MemberAccessExpressionSyntax)
                    {
                        string? chain = FlattenMemberAccessChain(ma);
                        if (chain != null && (IsLegacyDrawingNamespace(chain) || HasLegacyDrawingTypeSegment(chain)))
                            found.Add($"{file.RelativePath}:{LineNumber(tree, ma)}: legacy drawing reference '{chain}'");
                    }
                    else if (node is IdentifierNameSyntax id && LegacyDrawingTypes.Contains(id.Identifier.ValueText))
                    {
                        if (id.Parent is QualifiedNameSyntax or MemberAccessExpressionSyntax) continue;
                        found.Add($"{file.RelativePath}:{LineNumber(tree, id)}: legacy drawing type '{id.Identifier.ValueText}'");
                    }
                }
            }
            found.Sort(StringComparer.Ordinal);
            return found;
        }

        public static void AssertMatchesShrinkingCounts(
            string description,
            IReadOnlyDictionary<string, int> actual,
            IReadOnlyDictionary<string, int> baseline)
        {
            var addedOrGrown = new List<string>();
            var shrunkOrGone = new List<string>();

            foreach (var (file, count) in actual.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (!baseline.TryGetValue(file, out int cap))
                    addedOrGrown.Add($"{file}: {count} (new file; baseline has none)");
                else if (count > cap)
                    addedOrGrown.Add($"{file}: {count} > baseline {cap}");
                else if (count < cap)
                    shrunkOrGone.Add($"{file}: {count} < baseline {cap} -- tighten baseline");
            }

            foreach (var (file, cap) in baseline.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (!actual.ContainsKey(file))
                    shrunkOrGone.Add($"{file}: 0 < baseline {cap} -- remove from baseline");
            }

            Assert.Multiple(() =>
            {
                Assert.That(addedOrGrown, Is.Empty,
                    $"New or increased {description} violation(s) ({addedOrGrown.Count}):\n" + string.Join("\n", addedOrGrown));
                Assert.That(shrunkOrGone, Is.Empty,
                    $"Resolved or reduced {description} baseline entry/entries ({shrunkOrGone.Count}):\n" + string.Join("\n", shrunkOrGone));
            });
        }

        public static void AssertMatchesShrinkingTotal(string description, int actual, int baseline)
        {
            Assert.Multiple(() =>
            {
                Assert.That(actual, Is.LessThanOrEqualTo(baseline),
                    $"{description} grew ({actual} > baseline {baseline}).");
                Assert.That(actual, Is.GreaterThanOrEqualTo(baseline),
                    $"{description} shrank ({actual} < baseline {baseline}) -- tighten the baseline.");
            });
        }

        private static int CountLockSitesInTree(CompilationUnitSyntax root)
        {
            int hits = 0;
            foreach (var node in root.DescendantNodes())
            {
                if (node is LockStatementSyntax)
                {
                    hits++;
                    continue;
                }
                if (node is ObjectCreationExpressionSyntax creation && SyncTypeNames.Contains(SimpleTypeName(creation.Type)))
                {
                    hits++;
                    continue;
                }
                if (node is VariableDeclarationSyntax vd && SyncTypeNames.Contains(SimpleTypeName(vd.Type)))
                {
                    foreach (var v in vd.Variables)
                    {
                        if (v.Initializer?.Value is not ObjectCreationExpressionSyntax) hits++;
                    }
                    continue;
                }
                if (node is PropertyDeclarationSyntax pd && SyncTypeNames.Contains(SimpleTypeName(pd.Type)))
                {
                    if (pd.Initializer?.Value is not ObjectCreationExpressionSyntax
                        && pd.ExpressionBody?.Expression is not ObjectCreationExpressionSyntax)
                        hits++;
                    continue;
                }
                if (node is ParameterSyntax p && p.Type != null && SyncTypeNames.Contains(SimpleTypeName(p.Type)))
                {
                    hits++;
                    continue;
                }
                if (node is MemberAccessExpressionSyntax ma && EndsWithAnyIdentifier(ma.Expression, SyncTypeNames))
                {
                    if (ma.Parent is InvocationExpressionSyntax) hits++;
                }
            }
            return hits;
        }

        private static HashSet<string> CollectNonPublicFlagNames(CompilationUnitSyntax root)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var v in root.DescendantNodes().OfType<VariableDeclaratorSyntax>())
            {
                if (v.Initializer != null && ContainsIdentifier(v.Initializer, "NonPublic"))
                    names.Add(v.Identifier.ValueText);
            }
            foreach (var pd in root.DescendantNodes().OfType<PropertyDeclarationSyntax>())
            {
                if ((pd.Initializer != null && ContainsIdentifier(pd.Initializer, "NonPublic"))
                    || (pd.ExpressionBody != null && ContainsIdentifier(pd.ExpressionBody, "NonPublic")))
                    names.Add(pd.Identifier.ValueText);
            }
            return names;
        }

        private static bool IsPrivateGameReflectionCall(
            InvocationExpressionSyntax invocation,
            IReadOnlySet<string> nonPublicGameMembers,
            IReadOnlySet<string> nonPublicFlagVars)
        {
            string? methodName = invocation.Expression switch
            {
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                IdentifierNameSyntax id => id.Identifier.ValueText,
                GenericNameSyntax gn => gn.Identifier.ValueText,
                _ => null
            };
            if (methodName == null || !ReflectionMethodNames.Contains(methodName)) return false;

            if (invocation.Expression is MemberAccessExpressionSyntax directMa
                && directMa.Expression is TypeOfExpressionSyntax typeOfExpr
                && DirectReflectionMethodNames.Contains(methodName))
            {
                if (SimpleTypeName(typeOfExpr.Type) != "Game") return false;
                bool asksNonPublic = invocation.ArgumentList.Arguments
                    .SelectMany(a => a.DescendantNodes().OfType<IdentifierNameSyntax>())
                    .Any(id => id.Identifier.ValueText == "NonPublic" || nonPublicFlagVars.Contains(id.Identifier.ValueText));
                if (asksNonPublic) return true;
            }

            foreach (var arg in invocation.ArgumentList.Arguments)
            {
                if (arg.Expression is LiteralExpressionSyntax lit
                    && lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && nonPublicGameMembers.Contains(lit.Token.ValueText))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool DeclaresTopLevelGameClass(CompilationUnitSyntax root)
        {
            foreach (var cls in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                if (cls.Identifier.ValueText != "Game" || cls.TypeParameterList != null) continue;
                if (HasEnclosingType(cls)) continue;
                if (EnclosingNamespace(cls) == "OpenRT")
                    return true;
            }
            return false;
        }

        private static bool HasEnclosingType(SyntaxNode node)
        {
            for (var cursor = node.Parent; cursor != null; cursor = cursor.Parent)
            {
                if (cursor is BaseTypeDeclarationSyntax) return true;
            }
            return false;
        }

        private static string EnclosingNamespace(SyntaxNode node)
        {
            var parts = new List<string>();
            for (var cursor = node.Parent; cursor != null; cursor = cursor.Parent)
            {
                if (cursor is BaseNamespaceDeclarationSyntax ns)
                    parts.Add(ns.Name.ToString());
            }
            parts.Reverse();
            return string.Join(".", parts);
        }

        private static bool IsModeSpecificFile(
            string relativePath,
            CompilationUnitSyntax root,
            IReadOnlyDictionary<string, ModeKind> compiledModes)
        {
            if (relativePath.Contains("/Modes/", StringComparison.Ordinal)
                || relativePath.StartsWith("OpenRT/Gameplay/Typing/", StringComparison.Ordinal)
                || relativePath.StartsWith("OpenRT/Rating/Official/", StringComparison.Ordinal)
                || relativePath.StartsWith("OpenRT/Rating/Skills/", StringComparison.Ordinal)
                || relativePath.StartsWith("OpenRT/Rating/MultiKey/", StringComparison.Ordinal))
            {
                return true;
            }

            var topDecls = root.DescendantNodes()
                .OfType<BaseTypeDeclarationSyntax>()
                .Where(t => !HasEnclosingType(t))
                .ToList();
            if (topDecls.Count == 0) return false;

            ModeKind fileMode = ModeKind.None;
            foreach (var decl in topDecls)
            {
                string ns = EnclosingNamespace(decl);
                string full = string.IsNullOrEmpty(ns) ? decl.Identifier.ValueText : $"{ns}.{decl.Identifier.ValueText}";
                if (!compiledModes.TryGetValue(full, out var mode) || mode == ModeKind.None)
                    return false;
                if (fileMode == ModeKind.None) fileMode = mode;
                else if (fileMode != mode) return false;
            }
            return fileMode != ModeKind.None;
        }

        private static bool CollectGameRigTypes(CompilationUnitSyntax root, HashSet<string> rigNames)
        {
            bool added = false;
            foreach (var typeDecl in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                if (HasEnclosingType(typeDecl) && typeDecl.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)))
                    continue;
                if (!MentionsAnyType(typeDecl, rigNames)) continue;

                bool hasReflectionHelper = typeDecl.Members.OfType<MethodDeclarationSyntax>()
                    .Any(m => ReflectionMethodNames.Contains(m.Identifier.ValueText));
                bool inheritsRig = typeDecl.BaseList?.Types.Any(bt => rigNames.Contains(SimpleTypeName(bt.Type))) == true;
                bool exposesRig = typeDecl.Members.OfType<PropertyDeclarationSyntax>()
                        .Any(p => !p.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)) && rigNames.Contains(SimpleTypeName(p.Type)))
                    || typeDecl.Members.OfType<FieldDeclarationSyntax>()
                        .Any(f => !f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)) && rigNames.Contains(SimpleTypeName(f.Declaration.Type)));

                if (hasReflectionHelper || inheritsRig || exposesRig)
                    added |= rigNames.Add(typeDecl.Identifier.ValueText);
            }
            return added;
        }

        private static bool MentionsAnyType(SyntaxNode node, HashSet<string> typeNames) =>
            node.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id => typeNames.Contains(id.Identifier.ValueText));

        private static bool ContainsIdentifier(SyntaxNode node, string name) =>
            node.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id => id.Identifier.ValueText == name);

        private static bool IsBuildOutput(string relativePath) =>
            relativePath.Contains("/bin/", StringComparison.Ordinal)
            || relativePath.Contains("/obj/", StringComparison.Ordinal);

        private static bool IsHostingPath(string relativePath) =>
            relativePath.StartsWith("OpenRT/Screens/Hosting/", StringComparison.Ordinal);

        private static string NormalizeQualifiedName(string raw) =>
            raw.StartsWith("global::", StringComparison.Ordinal) ? raw["global::".Length..] : raw;

        private static bool IsLegacyDrawingNamespace(string raw)
        {
            string ns = NormalizeQualifiedName(raw);
            return LegacyDrawingNamespaces.Any(prefix =>
                ns == prefix || ns.StartsWith(prefix + ".", StringComparison.Ordinal));
        }

        private static bool HasLegacyDrawingTypeSegment(string dotted)
        {
            foreach (string segment in dotted.Split('.'))
            {
                if (LegacyDrawingTypes.Contains(segment)) return true;
            }
            return false;
        }

        private static string? FlattenMemberAccessChain(MemberAccessExpressionSyntax ma)
        {
            var parts = new List<string>();
            ExpressionSyntax current = ma;
            while (current is MemberAccessExpressionSyntax access)
            {
                parts.Add(access.Name.Identifier.ValueText);
                current = access.Expression;
            }

            switch (current)
            {
                case IdentifierNameSyntax id:
                    parts.Add(id.Identifier.ValueText);
                    break;
                case GenericNameSyntax gn:
                    parts.Add(gn.Identifier.ValueText);
                    break;
                case AliasQualifiedNameSyntax aq:
                    parts.Add(aq.Name.Identifier.ValueText);
                    break;
                default:
                    return null;
            }

            parts.Reverse();
            return string.Join(".", parts);
        }

        private static bool EndsWithIdentifier(ExpressionSyntax expr, string name) => expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText == name,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText == name,
            _ => false
        };

        private static bool EndsWithAnyIdentifier(ExpressionSyntax expr, HashSet<string> names) => expr switch
        {
            IdentifierNameSyntax id => names.Contains(id.Identifier.ValueText),
            MemberAccessExpressionSyntax ma => names.Contains(ma.Name.Identifier.ValueText),
            _ => false
        };

        private static string SimpleTypeName(TypeSyntax type) => type switch
        {
            NullableTypeSyntax nt => SimpleTypeName(nt.ElementType),
            IdentifierNameSyntax id => id.Identifier.ValueText,
            GenericNameSyntax gn => gn.Identifier.ValueText,
            QualifiedNameSyntax qn => SimpleTypeName(qn.Right),
            AliasQualifiedNameSyntax aq => SimpleTypeName(aq.Name),
            _ => type.ToString()
        };

        private static int LineNumber(SyntaxTree tree, SyntaxNode node) =>
            tree.GetLineSpan(node.Span).StartLinePosition.Line + 1;

        private static string StripGenericArity(string name)
        {
            int tick = name.IndexOf('`');
            return tick >= 0 ? name[..tick] : name;
        }
    }
}
