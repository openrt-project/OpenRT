using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using OpenRT.Storage;

namespace OpenRT.Tests
{
    /// <summary>
    /// No catch filter may write to a local that a finally block inside the same <c>try</c> still reads. In Release builds the C#
    /// compiler can give the temporary of an <c>or</c> pattern in a filter the local in which <c>lock</c> remembers that it holds
    /// the lock. A filter runs before that finally, so one that says no leaves the lock held for good. Compilers without the fix
    /// for https://github.com/dotnet/roslyn/issues/86658 do this.
    /// </summary>
    [TestFixture]
    public class CatchFilterSlotTests
    {
        [Test]
        public void NoCatchFilterInTheGameOverwritesWhatAFinallyStillReads()
        {
            var game = typeof(ReplayExporter).Assembly;
            if (game.GetCustomAttribute<DebuggableAttribute>() is { IsJITOptimizerDisabled: true })
                Assert.Ignore("A Debug build keeps each temporary in a local of its own, so only a Release build can show the fault.");

            var found = Scan(game);

            Assert.That(found, Is.Empty,
                "A catch filter overwrites a value that a finally block still reads, so a lock can stay held after an error. "
                + "In the filters of these methods write `ex is A || ex is B` instead of `ex is A or B`, or move the locked part "
                + "into a method of its own: " + string.Join(", ", found));
        }

        [Test]
        public void TheScanTellsAFilterThatWritesWhatAFinallyReadsFromOneThatDoesNot()
        {
            var found = Scan(typeof(CatchFilterSlotTests).Assembly);

            Assert.That(found, Does.Contain($"{typeof(CatchFilterSlotTests).FullName}.{nameof(FilterWritesWhatTheFinallyReads)}"));
            Assert.That(found, Does.Not.Contain($"{typeof(CatchFilterSlotTests).FullName}.{nameof(FilterOnlyReads)}"));
        }

        // What the compiler makes of the fault, written out by hand so that every compiler and build keeps it. Nothing calls it.
        internal static int FilterWritesWhatTheFinallyReads(int input)
        {
            bool held = false;
            try
            {
                try
                {
                    held = input > 0;
                    return 100 / input;
                }
                finally
                {
                    if (held) Console.Write("");
                }
            }
            catch (Exception) when (!(held = false))
            {
                return 0;
            }
        }

        internal static int FilterOnlyReads(int input)
        {
            bool held = false;
            try
            {
                try
                {
                    held = input > 0;
                    return 100 / input;
                }
                finally
                {
                    if (held) Console.Write("");
                }
            }
            catch (Exception) when (!held)
            {
                return 0;
            }
        }

        /// <summary>The methods of <paramref name="assembly"/> with the fault.</summary>
        private static List<string> Scan(Assembly assembly)
        {
            var found = new List<string>();
            using var image = new PEReader(File.OpenRead(assembly.Location));
            MetadataReader metadata = image.GetMetadataReader();
            foreach (var handle in metadata.MethodDefinitions)
            {
                var method = metadata.GetMethodDefinition(handle);
                if (method.RelativeVirtualAddress == 0) continue;
                if (HasSharedLocal(image.GetMethodBody(method.RelativeVirtualAddress)))
                    found.Add($"{TypeName(metadata, method.GetDeclaringType())}.{metadata.GetString(method.Name)}");
            }
            return found;
        }

        private static string TypeName(MetadataReader metadata, TypeDefinitionHandle handle)
        {
            var type = metadata.GetTypeDefinition(handle);
            string name = metadata.GetString(type.Name);
            return type.IsNested
                ? $"{TypeName(metadata, type.GetDeclaringType())}+{name}"
                : $"{metadata.GetString(type.Namespace)}.{name}";
        }

        private static bool HasSharedLocal(MethodBodyBlock body)
        {
            var filters = body.ExceptionRegions.Where(r => r.Kind == ExceptionRegionKind.Filter).ToArray();
            if (filters.Length == 0) return false;

            var accesses = LocalAccesses(body.GetILReader());
            foreach (var filter in filters)
            {
                // A filter's code ends where its handler begins. An address taken there may be an out argument, so it counts as a write.
                var written = accesses
                    .Where(a => a.Offset >= filter.FilterOffset && a.Offset < filter.HandlerOffset && a.Kind != Access.Load)
                    .Select(a => a.Local)
                    .ToHashSet();

                var inside = body.ExceptionRegions.Where(r => r.Kind is ExceptionRegionKind.Finally or ExceptionRegionKind.Fault
                    && r.TryOffset >= filter.TryOffset && r.HandlerOffset < filter.TryOffset + filter.TryLength);
                foreach (var cleanup in inside)
                {
                    var stored = new HashSet<int>();
                    foreach (var access in accesses.Where(a => a.Offset >= cleanup.HandlerOffset && a.Offset < cleanup.HandlerOffset + cleanup.HandlerLength))
                    {
                        if (access.Kind == Access.Store) stored.Add(access.Local);
                        else if (!stored.Contains(access.Local) && written.Contains(access.Local)) return true;
                    }
                }
            }
            return false;
        }

        private enum Access { Load, Address, Store }

        private static readonly Dictionary<short, OpCode> Instructions = typeof(OpCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (OpCode)f.GetValue(null)!)
            .ToDictionary(o => o.Value);

        private static List<(int Offset, int Local, Access Kind)> LocalAccesses(BlobReader code)
        {
            var accesses = new List<(int, int, Access)>();
            while (code.RemainingBytes > 0)
            {
                int offset = code.Offset;
                int value = code.ReadByte();
                if (value == 0xFE) value = 0xFE00 | code.ReadByte();
                OpCode instruction = Instructions[unchecked((short)value)];

                int operand = 0;
                switch (instruction.OperandType)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineVar: operand = code.ReadByte(); break;
                    case OperandType.InlineVar: operand = code.ReadUInt16(); break;
                    case OperandType.ShortInlineBrTarget or OperandType.ShortInlineI: code.ReadByte(); break;
                    case OperandType.InlineI8 or OperandType.InlineR: code.ReadInt64(); break;
                    case OperandType.InlineSwitch:
                        for (int targets = code.ReadInt32(); targets > 0; targets--) code.ReadInt32();
                        break;
                    default: code.ReadInt32(); break;
                }

                // The short forms ldloc.0 to stloc.3 carry the local's number in the opcode itself.
                if (instruction == OpCodes.Ldloc_0 || instruction == OpCodes.Ldloc_1 || instruction == OpCodes.Ldloc_2 || instruction == OpCodes.Ldloc_3)
                    accesses.Add((offset, value - OpCodes.Ldloc_0.Value, Access.Load));
                else if (instruction == OpCodes.Stloc_0 || instruction == OpCodes.Stloc_1 || instruction == OpCodes.Stloc_2 || instruction == OpCodes.Stloc_3)
                    accesses.Add((offset, value - OpCodes.Stloc_0.Value, Access.Store));
                else if (instruction == OpCodes.Ldloc_S || instruction == OpCodes.Ldloc)
                    accesses.Add((offset, operand, Access.Load));
                else if (instruction == OpCodes.Ldloca_S || instruction == OpCodes.Ldloca)
                    accesses.Add((offset, operand, Access.Address));
                else if (instruction == OpCodes.Stloc_S || instruction == OpCodes.Stloc)
                    accesses.Add((offset, operand, Access.Store));
            }
            return accesses;
        }
    }
}
