using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace OpenRT.Tests
{
    /// <summary>
    /// Follows the compiled code from the methods a thread starts at through everything they call in the same assembly,
    /// and reports each direct call that reads a disk or a database or waits. A method handed to another thread is not
    /// followed. A call through an interface or a virtual method leads to every implementation in the assembly, and a
    /// delegate is taken to run where it was made, so it can report more than really runs on the thread, never less for
    /// what it follows.
    /// </summary>
    internal sealed class BlockingCallScan
    {
        private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
            | BindingFlags.Static | BindingFlags.DeclaredOnly;

        private static readonly Dictionary<short, OpCode> Instructions = typeof(OpCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (OpCode)f.GetValue(null)!)
            .ToDictionary(o => o.Value);

        private readonly Assembly assembly;
        private readonly Lazy<Type[]> types;

        public BlockingCallScan(Assembly assembly)
        {
            this.assembly = assembly;
            types = new Lazy<Type[]>(assembly.GetTypes);
        }

        /// <summary>One blocking call, and the chain of methods that leads to it from a root.</summary>
        public readonly record struct Finding(string Method, string Call, string Path);

        /// <param name="roots">The methods the thread starts at.</param>
        /// <param name="left">Methods, by <see cref="Name"/>, that are not followed.</param>
        public List<Finding> Find(IEnumerable<MethodBase> roots, params string[] left)
        {
            var from = new Dictionary<MethodBase, MethodBase?>();
            var next = new Queue<MethodBase>();
            var found = new Dictionary<(string, string), Finding>();

            void Reach(MethodBase method, MethodBase? caller)
            {
                if (method.DeclaringType?.Assembly != assembly || left.Contains(Name(method)) || !from.TryAdd(method, caller)) return;
                next.Enqueue(method);
            }

            foreach (var root in roots) Reach(root, null);
            while (next.Count > 0)
            {
                var method = next.Dequeue();
                if (method.GetCustomAttribute<StateMachineAttribute>() is { } machine
                    && machine.StateMachineType.GetMethod("MoveNext", Declared) is { } step)
                    Reach(step, method);

                // After an await the result is taken from a task that has finished, so it waits for nothing.
                bool resumes = method.Name == "MoveNext" && typeof(IAsyncStateMachine).IsAssignableFrom(method.DeclaringType);
                foreach (var (target, handedOff) in Targets(method))
                {
                    if (handedOff || (resumes && target.Name == "GetResult")) continue;
                    if (Blocking(target) is { } call)
                    {
                        var key = (Name(method), call);
                        if (!found.ContainsKey(key)) found[key] = new Finding(key.Item1, call, Path(from, method));
                        continue;
                    }
                    Reach(target, method);
                    if (target is MethodInfo { IsVirtual: true } virtualTarget && target.DeclaringType?.Assembly == assembly)
                    {
                        foreach (var other in Implementations(virtualTarget)) Reach(other, method);
                    }
                    if (target.DeclaringType is { IsInterface: false } declared && target is ConstructorInfo && declared.TypeInitializer is { } initializer)
                        Reach(initializer, method);
                }
            }
            return found.Values.OrderBy(f => f.Method, StringComparer.Ordinal).ThenBy(f => f.Call, StringComparer.Ordinal).ToList();
        }

        private IEnumerable<MethodBase> Implementations(MethodInfo target)
        {
            var declared = target.DeclaringType!;
            var definition = declared.IsGenericType ? declared.GetGenericTypeDefinition() : declared;
            foreach (var type in types.Value)
            {
                if (type.IsInterface || type == definition) continue;
                if (definition.IsInterface)
                {
                    var implemented = type.GetInterfaces().FirstOrDefault(i => (i.IsGenericType ? i.GetGenericTypeDefinition() : i) == definition);
                    if (implemented == null || implemented.ContainsGenericParameters) continue;
                    var map = type.GetInterfaceMap(implemented);
                    for (int i = 0; i < map.InterfaceMethods.Length; i++)
                    {
                        if (map.InterfaceMethods[i].MetadataToken == target.MetadataToken) yield return map.TargetMethods[i];
                    }
                }
                else if (type.IsSubclassOf(definition))
                {
                    foreach (var method in type.GetMethods(Declared))
                    {
                        if (method.IsVirtual && method.GetBaseDefinition().MetadataToken == target.GetBaseDefinition().MetadataToken)
                            yield return method;
                    }
                }
            }
        }

        /// <summary>One decoded IL instruction with any resolved metadata target it carries.</summary>
        internal readonly record struct IlInstruction(
            OpCode Code,
            MethodBase? Method,
            FieldInfo? Field,
            Type? Type,
            MemberInfo? Member);

        /// <summary>
        /// Decodes the IL stream of a method and resolves method, field, type, and token operands.
        /// Shared by <see cref="BlockingCallScan"/> and the architecture border tests.
        /// </summary>
        internal static List<IlInstruction> ReadInstructions(MethodBase method)
        {
            var instructions = new List<IlInstruction>();
            byte[]? code = method.GetMethodBody()?.GetILAsByteArray();
            if (code == null) return instructions;

            var typeArguments = method.DeclaringType is { IsGenericType: true } type ? type.GetGenericArguments() : null;
            var methodArguments = method is MethodInfo { IsGenericMethod: true } generic ? generic.GetGenericArguments() : null;
            for (int at = 0; at < code.Length;)
            {
                int value = code[at++];
                if (value == 0xFE) value = 0xFE00 | code[at++];
                var instruction = Instructions[unchecked((short)value)];
                MethodBase? namedMethod = null;
                FieldInfo? namedField = null;
                Type? namedType = null;
                MemberInfo? namedMember = null;
                switch (instruction.OperandType)
                {
                    case OperandType.InlineMethod:
                        namedMethod = method.Module.ResolveMethod(BitConverter.ToInt32(code, at), typeArguments, methodArguments);
                        break;
                    case OperandType.InlineField:
                        namedField = method.Module.ResolveField(BitConverter.ToInt32(code, at), typeArguments, methodArguments);
                        break;
                    case OperandType.InlineType:
                        namedType = method.Module.ResolveType(BitConverter.ToInt32(code, at), typeArguments, methodArguments);
                        break;
                    case OperandType.InlineTok:
                        namedMember = method.Module.ResolveMember(BitConverter.ToInt32(code, at), typeArguments, methodArguments);
                        break;
                }
                at += instruction.OperandType switch
                {
                    OperandType.InlineNone => 0,
                    OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                    OperandType.InlineVar => 2,
                    OperandType.InlineI8 or OperandType.InlineR => 8,
                    OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(code, at),
                    _ => 4
                };
                instructions.Add(new IlInstruction(instruction, namedMethod, namedField, namedType, namedMember));
            }
            return instructions;
        }

        // The methods a method calls or makes a delegate of; handed off when the delegate goes straight to another thread.
        private static List<(MethodBase Target, bool HandedOff)> Targets(MethodBase method)
        {
            var result = new List<(MethodBase, bool)>();
            var instructions = ReadInstructions(method);
            for (int i = 0; i < instructions.Count; i++)
            {
                var (instruction, target, _, _, _) = instructions[i];
                if (target == null) continue;
                bool isDelegate = instruction == OpCodes.Ldftn || instruction == OpCodes.Ldvirtftn;
                result.Add((target, isDelegate && GoesElsewhere(instructions, i)));
            }
            return result;
        }

        // Whether the delegate made at an instruction is what the next call hands to another thread.
        private static bool GoesElsewhere(List<IlInstruction> instructions, int made)
        {
            for (int i = made + 1; i < Math.Min(instructions.Count, made + 12); i++)
            {
                var target = instructions[i].Method;
                if (target?.DeclaringType is not { } type) continue;
                // The delegate itself, and arguments that are read after it.
                if (type.IsSubclassOf(typeof(Delegate)) || target.Name.StartsWith("get_", StringComparison.Ordinal)) continue;
                return type == typeof(System.Threading.Thread) || type == typeof(System.Threading.ThreadPool)
                    || type == typeof(System.Threading.Tasks.TaskFactory)
                    || type == typeof(OpenRT.MapDownloads.DiskWorker)
                    || (type == typeof(System.Threading.Tasks.Task) && target.Name == "Run")
                    || (typeof(System.Threading.Tasks.Task).IsAssignableFrom(type) && target.Name == "ContinueWith");
            }
            return false;
        }

        private static string? Blocking(MethodBase target)
        {
            if (target.DeclaringType is not { } type) return null;
            string owner = type.IsGenericType ? type.GetGenericTypeDefinition().FullName! : type.FullName ?? type.Name;
            string name = target.Name;
            bool blocks = owner switch
            {
                // The game's own way of opening a file to read: each caller of it is reported, not the open inside it.
                "OpenRT.Library.SongFiles" => name == "OpenShared",
                "System.IO.File" => name != "Exists" && !name.StartsWith("Get", StringComparison.Ordinal) && !name.StartsWith("Set", StringComparison.Ordinal),
                "System.IO.Directory" => name.StartsWith("Get", StringComparison.Ordinal) && name != "GetParent" && name != "GetCurrentDirectory"
                    || name.StartsWith("Enumerate", StringComparison.Ordinal) || name is "Delete" or "Move",
                "System.IO.DirectoryInfo" => name is "GetFiles" or "GetDirectories" or "GetFileSystemInfos"
                    || name.StartsWith("Enumerate", StringComparison.Ordinal),
                "System.IO.FileStream" or "System.IO.StreamReader" or "System.IO.StreamWriter" =>
                    name == ".ctor" && target.GetParameters() is [{ ParameterType: var first }, ..] && first == typeof(string),
                "System.IO.Compression.ZipFile" => true,
                "Microsoft.Data.Sqlite.SqliteConnection" => name == "Open",
                "Microsoft.Data.Sqlite.SqliteCommand" => name.StartsWith("Execute", StringComparison.Ordinal),
                "System.Threading.Tasks.Task" => name is "Wait" or "WaitAll" or "WaitAny",
                "System.Threading.Tasks.Task`1" => name == "get_Result",
                "System.Runtime.CompilerServices.TaskAwaiter" or "System.Runtime.CompilerServices.TaskAwaiter`1" => name == "GetResult",
                "System.Threading.Thread" => name is "Sleep" or "Join",
                "System.Threading.Monitor" => name == "Wait",
                "System.Threading.WaitHandle" => name.StartsWith("Wait", StringComparison.Ordinal),
                "System.Threading.ManualResetEventSlim" or "System.Threading.SemaphoreSlim" or "System.Threading.CountdownEvent" => name == "Wait",
                _ => false
            };
            return blocks ? $"{type.Name}.{(name == ".ctor" ? "new" : name)}" : null;
        }

        /// <summary>A method as the lists name it: its type without the namespace, and its name; a lambda by the method it is in.</summary>
        public static string Name(MethodBase method)
        {
            string name = method.Name;
            var type = method.DeclaringType!;
            // Lambdas, local functions and state machines carry the name of the method they are written in.
            while (type.Name.StartsWith('<') && type.DeclaringType != null)
            {
                if (type.Name.IndexOf('>') > 1) name = type.Name;
                type = type.DeclaringType;
            }
            if (name.StartsWith('<')) name = name[1..name.IndexOf('>')];
            return $"{type.Name}.{name}";
        }

        private static string Path(Dictionary<MethodBase, MethodBase?> from, MethodBase method)
        {
            var chain = new List<string>();
            for (MethodBase? at = method; at != null; at = from[at]) chain.Add(Name(at));
            chain.Reverse();
            return string.Join(" > ", chain);
        }
    }
}
