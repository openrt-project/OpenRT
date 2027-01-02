using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace OpenRT.Tests.Borders
{
    /// <summary>
    /// Inspects compiled IL and reflection metadata using <see cref="BlockingCallScan.ReadInstructions"/>
    /// to detect cross-project, mode, feature, purity, and network boundary violations.
    /// </summary>
    internal static class ArchitectureBorderScan
    {
        private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        private static readonly HashSet<string> NetworkTypes = new(StringComparer.Ordinal)
        {
            "System.Net.Http.HttpClient",
            "System.Net.Http.HttpClientHandler",
            "System.Net.Http.HttpMessageInvoker",
            "System.Net.Http.SocketsHttpHandler",
            "System.Net.Sockets.Socket",
            "System.Net.Sockets.TcpClient",
            "System.Net.Sockets.TcpListener",
            "System.Net.Sockets.UdpClient",
            "System.Net.Sockets.NetworkStream",
            "System.Net.WebSockets.WebSocket",
            "System.Net.WebSockets.ClientWebSocket",
            "System.Net.HttpListener",
            "System.Net.Dns",
            "System.Net.WebClient",
            "System.Net.WebRequest",
            "System.Net.HttpWebRequest",
            "System.Net.Security.SslStream",
            "System.Net.NetworkInformation.Ping"
        };

        /// <summary>Returns all non-compiler-generated top-level types in <paramref name="assembly"/>.</summary>
        public static List<Type> TopLevelTypes(Assembly assembly) =>
            assembly.GetTypes()
                .Where(t => t.DeclaringType == null && !IsCompilerSynthesizedRoot(t))
                .OrderBy(t => FullName(t), StringComparer.Ordinal)
                .ToList();

        /// <summary>Stable full name of a type, stripping generic arity suffix only when absent.</summary>
        public static string FullName(Type type)
        {
            var root = Unwrap(type);
            return root.FullName ?? root.Name;
        }

        /// <summary>Short readable name: Namespace.TopLevelType (without assembly qualification).</summary>
        public static string DisplayName(Type type) => DisplayExactName(TopLevel(type));

        private static string DisplayExactName(Type type)
        {
            string full = FullName(type);
            return full.StartsWith("OpenRT.", StringComparison.Ordinal) ? full["OpenRT.".Length..] : full;
        }

        /// <summary>Walks out of nested types and constructed generics to the owning top-level definition.</summary>
        public static Type TopLevel(Type type)
        {
            var current = Unwrap(type);
            while (current.DeclaringType != null)
                current = Unwrap(current.DeclaringType);
            return current;
        }

        /// <summary>Collects every top-level type in <paramref name="targetAssembly"/> referenced by <paramref name="sourceTopLevel"/>.</summary>
        public static HashSet<Type> ReferencedTypesIn(Type sourceTopLevel, Assembly targetAssembly)
        {
            var found = new HashSet<Type>();
            foreach (var type in SelfAndNested(sourceTopLevel))
            {
                CollectTypeReferences(type, targetAssembly, found);
            }
            found.Remove(sourceTopLevel);
            return found;
        }

        /// <summary>Finds all calls inside <paramref name="sourceTopLevel"/> (and nested types) matched by <paramref name="classifyCall"/>.</summary>
        public static List<string> FindForbiddenCalls(IEnumerable<Type> sourceTypes, Func<MethodBase, string?> classifyCall)
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            foreach (var root in sourceTypes)
            {
                string owner = DisplayName(root);
                foreach (var type in SelfAndNested(root))
                {
                    foreach (var method in DeclaredBodies(type))
                    {
                        foreach (var ins in BlockingCallScan.ReadInstructions(method))
                        {
                            var target = ins.Method ?? ins.Member as MethodBase;
                            if (target == null) continue;
                            if (classifyCall(target) is { } label)
                                found.Add($"{owner} -> {label}");
                        }
                    }
                }
            }
            return found.OrderBy(x => x, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// Finds references from <paramref name="sourceTypes"/> to non-public types or internal members
        /// inside <paramref name="targetAssembly"/> that belong to <paramref name="isTargetScope"/>
        /// and do not satisfy <paramref name="isSamePartition"/>.
        /// </summary>
        public static List<string> FindInternalMemberReferences(
            IEnumerable<Type> sourceTypes,
            Assembly targetAssembly,
            Func<Type, bool> isTargetScope,
            Func<Type, Type, bool> isSamePartition)
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            foreach (var root in sourceTypes)
            {
                string owner = DisplayName(root);
                foreach (var type in SelfAndNested(root))
                {
                    foreach (var refType in DirectReferencedTypes(type, targetAssembly))
                    {
                        var refTop = TopLevel(refType);
                        if (refTop == root || !isTargetScope(refTop) || isSamePartition(root, refTop)) continue;
                        if (!IsExternallyAccessible(refType, type))
                            found.Add($"{owner} -> {DisplayExactName(refType)} (internal type)");
                    }

                    foreach (var method in DeclaredBodies(type))
                    {
                        foreach (var ins in BlockingCallScan.ReadInstructions(method))
                        {
                            CheckMember(root, type, owner, ins.Method, targetAssembly, isTargetScope, isSamePartition, found);
                            CheckMember(root, type, owner, ins.Field, targetAssembly, isTargetScope, isSamePartition, found);
                            if (ins.Member is MethodBase or FieldInfo)
                                CheckMember(root, type, owner, ins.Member, targetAssembly, isTargetScope, isSamePartition, found);
                        }
                    }
                }
            }
            return found.OrderBy(x => x, StringComparer.Ordinal).ToList();
        }

        /// <summary>Finds all references to forbidden network client/socket types in <paramref name="sourceTypes"/>.</summary>
        public static List<string> FindNetworkReferences(IEnumerable<Type> sourceTypes)
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            foreach (var root in sourceTypes)
            {
                string owner = DisplayName(root);
                foreach (var type in SelfAndNested(root))
                {
                    foreach (var refType in DirectReferencedTypes(type, targetAssembly: null))
                    {
                        string full = FullName(refType);
                        if (NetworkTypes.Contains(full))
                            found.Add($"{owner} -> {refType.Name}");
                    }
                }
            }
            return found.OrderBy(x => x, StringComparer.Ordinal).ToList();
        }

        /// <summary>Classifies forbidden I/O, thread, clock, console, or unseeded Random calls for Rulesets purity.</summary>
        public static string? ClassifyRulesetPurityCall(MethodBase target)
        {
            if (target.DeclaringType is not { } type) return null;
            string owner = type.IsGenericType ? type.GetGenericTypeDefinition().FullName! : type.FullName ?? type.Name;
            string name = target.Name;
            bool forbidden = owner switch
            {
                "OpenRT.Library.SongFiles" => name == "OpenShared" || name == "Open",
                "System.IO.File" => true,
                "System.IO.Directory" => true,
                "System.IO.DirectoryInfo" => true,
                "System.IO.FileInfo" => true,
                "System.IO.FileStream" or "System.IO.StreamReader" or "System.IO.StreamWriter" =>
                    name == ".ctor" && target.GetParameters() is [{ ParameterType: var first }, ..] && first == typeof(string),
                "System.IO.Compression.ZipFile" => true,
                "System.IO.RandomAccess" => true,
                "System.IO.FileSystemWatcher" => true,
                "System.Console" => true,
                "System.Threading.Thread" => name is ".ctor" or "Start" or "Sleep" or "Join",
                "System.Threading.ThreadPool" => true,
                "System.Threading.Timer" => true,
                "System.Threading.PeriodicTimer" => true,
                "System.Timers.Timer" => true,
                "System.Threading.Tasks.Parallel" => true,
                "System.Threading.Tasks.Task" => name is "Run" or "Delay" or ".ctor" or "Start",
                "System.Threading.Tasks.Task`1" => name is ".ctor" or "Start",
                "System.Threading.Tasks.TaskFactory" or "System.Threading.Tasks.TaskFactory`1" => name == "StartNew",
                "System.DateTime" => name is "get_Now" or "get_UtcNow" or "get_Today",
                "System.DateTimeOffset" => name is "get_Now" or "get_UtcNow",
                "System.TimeProvider" => name == "get_System",
                "System.Diagnostics.Stopwatch" => name is "GetTimestamp" or "StartNew" or "Start",
                "System.Environment" => name is "get_TickCount" or "get_TickCount64",
                "System.Random" => (name == ".ctor" && target.GetParameters().Length == 0) || name == "get_Shared",
                "System.Security.Cryptography.RandomNumberGenerator" => true,
                _ => false
            };
            return forbidden ? $"{type.Name}.{(name == ".ctor" ? "new" : name)}" : null;
        }

        /// <summary>
        /// Asserts that <paramref name="actual"/> matches <paramref name="baseline"/> exactly:
        /// any new entry fails, and any baseline entry that no longer occurs fails so lists only shrink.
        /// </summary>
        public static void AssertMatchesShrinkingBaseline(
            string description,
            IEnumerable<string> actual,
            IEnumerable<string> baseline)
        {
            var actualSet = actual.ToHashSet(StringComparer.Ordinal);
            var baselineSet = baseline.ToHashSet(StringComparer.Ordinal);

            var added = actualSet.Except(baselineSet).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var gone = baselineSet.Except(actualSet).OrderBy(x => x, StringComparer.Ordinal).ToList();

            Assert.Multiple(() =>
            {
                Assert.That(added, Is.Empty,
                    $"New {description} violation(s) found ({added.Count}):\n" + string.Join("\n", added));
                Assert.That(gone, Is.Empty,
                    $"Resolved {description} baseline entry/entries -- remove from the shrinking list ({gone.Count}):\n" + string.Join("\n", gone));
            });
        }

        private static void CollectTypeReferences(Type type, Assembly targetAssembly, HashSet<Type> found)
        {
            foreach (var referenced in DirectReferencedTypes(type, targetAssembly))
            {
                var top = TopLevel(referenced);
                if (!IsCompilerSynthesizedRoot(top))
                    found.Add(top);
            }
        }

        private static List<Type> DirectReferencedTypes(Type type, Assembly? targetAssembly)
        {
            var collected = new List<Type>();
            void Add(Type? candidate)
            {
                if (candidate == null || candidate.IsGenericParameter) return;
                if (candidate.HasElementType)
                {
                    Add(candidate.GetElementType());
                    return;
                }
                if (candidate.IsGenericType)
                {
                    foreach (var arg in candidate.GetGenericArguments())
                        Add(arg);
                    candidate = candidate.GetGenericTypeDefinition();
                }
                if (targetAssembly == null || candidate.Assembly == targetAssembly)
                    collected.Add(candidate);
            }

            void AddAttributeArgument(CustomAttributeTypedArgument arg)
            {
                Add(arg.ArgumentType);
                if (arg.Value is Type t) Add(t);
                else if (arg.Value is IEnumerable<CustomAttributeTypedArgument> arr)
                {
                    foreach (var item in arr) AddAttributeArgument(item);
                }
            }

            void AddAttributeList(IEnumerable<CustomAttributeData> attrs)
            {
                foreach (var attr in attrs)
                {
                    Add(attr.AttributeType);
                    foreach (var arg in attr.ConstructorArguments) AddAttributeArgument(arg);
                    foreach (var named in attr.NamedArguments) AddAttributeArgument(named.TypedValue);
                }
            }

            void AddAttributes(MemberInfo member) => AddAttributeList(member.GetCustomAttributesData());

            void AddMethod(MethodBase m)
            {
                Add(m.DeclaringType);
                if (m.IsGenericMethod)
                {
                    foreach (var arg in m.GetGenericArguments()) Add(arg);
                }
                if (m is MethodInfo calledInfo) Add(calledInfo.ReturnType);
                foreach (var p in m.GetParameters()) Add(p.ParameterType);
            }

            AddAttributes(type);
            Add(type.BaseType);
            foreach (var iface in type.GetInterfaces()) Add(iface);
            foreach (var gp in type.GetGenericArguments())
            {
                if (!gp.IsGenericParameter) continue;
                foreach (var constraint in gp.GetGenericParameterConstraints()) Add(constraint);
            }
            foreach (var field in type.GetFields(Declared)) { AddAttributes(field); Add(field.FieldType); }
            foreach (var prop in type.GetProperties(Declared))
            {
                AddAttributes(prop);
                Add(prop.PropertyType);
                foreach (var idx in prop.GetIndexParameters()) Add(idx.ParameterType);
            }
            foreach (var ev in type.GetEvents(Declared)) { AddAttributes(ev); Add(ev.EventHandlerType); }

            foreach (var method in DeclaredBodies(type))
            {
                AddAttributes(method);
                if (method is MethodInfo mi)
                {
                    Add(mi.ReturnType);
                    AddAttributeList(mi.ReturnParameter.GetCustomAttributesData());
                    if (mi.IsGenericMethod)
                    {
                        foreach (var gp in mi.GetGenericArguments())
                        {
                            if (!gp.IsGenericParameter) continue;
                            foreach (var constraint in gp.GetGenericParameterConstraints()) Add(constraint);
                        }
                    }
                }
                foreach (var p in method.GetParameters())
                {
                    Add(p.ParameterType);
                    AddAttributeList(p.GetCustomAttributesData());
                }
                if (method.GetMethodBody() is { } body)
                {
                    foreach (var local in body.LocalVariables) Add(local.LocalType);
                    foreach (var clause in body.ExceptionHandlingClauses)
                    {
                        if (clause.Flags == ExceptionHandlingClauseOptions.Clause) Add(clause.CatchType);
                    }
                }
                foreach (var ins in BlockingCallScan.ReadInstructions(method))
                {
                    Add(ins.Type);
                    if (ins.Field is { } f)
                    {
                        Add(f.DeclaringType);
                        Add(f.FieldType);
                    }
                    if (ins.Method is { } m) AddMethod(m);
                    if (ins.Member is Type tokType) Add(tokType);
                    else if (ins.Member is FieldInfo tokField) { Add(tokField.DeclaringType); Add(tokField.FieldType); }
                    else if (ins.Member is MethodBase tokMethod) AddMethod(tokMethod);
                }
            }
            return collected;
        }

        private static void CheckMember(
            Type sourceRoot,
            Type callerType,
            string owner,
            MemberInfo? member,
            Assembly targetAssembly,
            Func<Type, bool> isTargetScope,
            Func<Type, Type, bool> isSamePartition,
            HashSet<string> found)
        {
            if (member?.DeclaringType is not { } decl || decl.Assembly != targetAssembly) return;
            var targetTop = TopLevel(decl);
            if (targetTop == sourceRoot || !isTargetScope(targetTop) || isSamePartition(sourceRoot, targetTop)) return;

            var declDef = Unwrap(decl);
            bool accessible = IsExternallyAccessible(decl, callerType) && member switch
            {
                MethodBase mb => mb.IsPublic || ((mb.IsFamily || mb.IsFamilyOrAssembly) && DerivesFrom(callerType, declDef)),
                FieldInfo fi => fi.IsPublic || ((fi.IsFamily || fi.IsFamilyOrAssembly) && DerivesFrom(callerType, declDef)),
                _ => true
            };
            if (!accessible)
            {
                string memberName = member.Name == ".ctor" ? "new" : member.Name;
                found.Add($"{owner} -> {DisplayExactName(decl)}.{memberName}");
            }
        }

        private static bool IsExternallyAccessible(Type targetType, Type callerType)
        {
            var current = Unwrap(targetType);
            while (current != null)
            {
                if (current.DeclaringType == null)
                    return current.IsPublic;
                if (current.IsNestedPublic)
                {
                    current = Unwrap(current.DeclaringType);
                    continue;
                }
                if ((current.IsNestedFamily || current.IsNestedFamORAssem)
                    && DerivesFrom(callerType, Unwrap(current.DeclaringType)))
                {
                    current = Unwrap(current.DeclaringType);
                    continue;
                }
                return false;
            }
            return true;
        }

        private static bool DerivesFrom(Type callerType, Type baseDefinition)
        {
            for (Type? enclosing = Unwrap(callerType);
                 enclosing != null;
                 enclosing = enclosing.DeclaringType is { } d ? Unwrap(d) : null)
            {
                for (Type? cursor = enclosing.BaseType; cursor != null; cursor = cursor.BaseType)
                {
                    if (Unwrap(cursor) == baseDefinition) return true;
                }
            }
            return false;
        }

        private static IEnumerable<Type> SelfAndNested(Type root)
        {
            var stack = new Stack<Type>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                yield return current;
                foreach (var nested in current.GetNestedTypes(Declared))
                    stack.Push(nested);
            }
        }

        private static IEnumerable<MethodBase> DeclaredBodies(Type type)
        {
            foreach (var ctor in type.GetConstructors(Declared)) yield return ctor;
            foreach (var method in type.GetMethods(Declared)) yield return method;
        }

        private static Type Unwrap(Type type)
        {
            while (type.HasElementType && type.GetElementType() is { } elem)
                type = elem;
            return type.IsGenericType ? type.GetGenericTypeDefinition() : type;
        }

        private static bool IsCompilerSynthesizedRoot(Type type)
        {
            if (type.Name == "<Module>" || type.Name.StartsWith("<>", StringComparison.Ordinal)) return true;
            if (type.GetCustomAttribute<CompilerGeneratedAttribute>() != null) return true;
            if (type.Namespace == "Microsoft.CodeAnalysis") return true;
            return type.Namespace != null && type.Namespace.StartsWith("System.", StringComparison.Ordinal);
        }
    }
}
