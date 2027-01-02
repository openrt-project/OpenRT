using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace OpenRT.Tests.Borders
{
    /// <summary>
    /// Self-tests proving each compiled-code architecture guard catches planted violations
    /// and rejects stale shrinking-baseline entries.
    /// </summary>
    [TestFixture]
    public class ArchitectureBorderSelfTests
    {
        private static readonly Assembly TestsAssembly = typeof(ArchitectureBorderSelfTests).Assembly;

        [Test]
        public void AllExplicitNamesInArchitectureMapExistInGameAssembly()
        {
            var topLevelNames = new HashSet<string>(
                ArchitectureBorderScan.TopLevelTypes(typeof(Game).Assembly)
                    .Select(t =>
                    {
                        int tick = t.Name.IndexOf('`');
                        return tick >= 0 ? t.Name[..tick] : t.Name;
                    }),
                StringComparer.Ordinal);

            var missing = ArchitectureMap.AllExplicitTypeNames()
                .Where(name => !topLevelNames.Contains(name))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList();

            Assert.That(missing, Is.Empty,
                "ArchitectureMap names types that do not exist in OpenRT:\n" + string.Join("\n", missing));
        }

        [Test]
        public void FeatureAreasBelongOnlyToOpenRtProject()
        {
            var misplaced = ArchitectureBorderScan.TopLevelTypes(typeof(Game).Assembly)
                .Where(t => ArchitectureMap.ProjectOf(t) != TargetProject.OpenRT
                    && ArchitectureMap.FeatureOf(t) != FeatureArea.None)
                .Select(t => $"{ArchitectureBorderScan.DisplayName(t)} ({ArchitectureMap.ProjectOf(t)}, {ArchitectureMap.FeatureOf(t)})")
                .ToList();

            Assert.That(misplaced, Is.Empty,
                "FeatureOf must return None for every type outside TargetProject.OpenRT:\n" + string.Join("\n", misplaced));
        }

        [Test]
        public void TypeReferenceScanDetectsFieldMethodLocalGenericAsyncCatchAndAttributeReferences()
        {
            var refs = ArchitectureBorderScan.ReferencedTypesIn(typeof(SyntheticCaller), TestsAssembly);

            Assert.Multiple(() =>
            {
                Assert.That(refs, Does.Contain(typeof(SyntheticFieldTarget)));
                Assert.That(refs, Does.Contain(typeof(SyntheticMethodTarget)));
                Assert.That(refs, Does.Contain(typeof(SyntheticGenericTarget)));
                Assert.That(refs, Does.Contain(typeof(SyntheticClosureTarget)));
                Assert.That(refs, Does.Contain(typeof(SyntheticAsyncTarget)));
                Assert.That(refs, Does.Contain(typeof(SyntheticCatchTarget)));
                Assert.That(refs, Does.Contain(typeof(SyntheticCustomAttribute)));
                Assert.That(refs, Does.Contain(typeof(SyntheticAttributeTarget)));
                Assert.That(refs, Does.Contain(typeof(SyntheticAttributeEnum)));
            });
        }

        [Test]
        public void RulesetPurityScanDetectsIoConsoleThreadClockAndUnseededRandom()
        {
            var hits = ArchitectureBorderScan.FindForbiddenCalls(
                new[] { typeof(SyntheticImpureRuleset) },
                ArchitectureBorderScan.ClassifyRulesetPurityCall);

            Assert.Multiple(() =>
            {
                Assert.That(hits, Does.Contain("Tests.Borders.SyntheticImpureRuleset -> File.ReadAllText"));
                Assert.That(hits, Does.Contain("Tests.Borders.SyntheticImpureRuleset -> Console.WriteLine"));
                Assert.That(hits, Does.Contain("Tests.Borders.SyntheticImpureRuleset -> Task.Run"));
                Assert.That(hits, Does.Contain("Tests.Borders.SyntheticImpureRuleset -> DateTime.get_UtcNow"));
                Assert.That(hits, Does.Contain("Tests.Borders.SyntheticImpureRuleset -> Random.new"));
                Assert.That(hits, Does.Contain("Tests.Borders.SyntheticImpureRuleset -> Random.get_Shared"));
            });
        }

        [Test]
        public void RulesetPurityScanAllowsSeededRandom()
        {
            var hits = ArchitectureBorderScan.FindForbiddenCalls(
                new[] { typeof(SyntheticPureRuleset) },
                ArchitectureBorderScan.ClassifyRulesetPurityCall);

            Assert.That(hits, Is.Empty);
        }

        [Test]
        public void NetworkScanDetectsHttpClientAndSocketReferences()
        {
            var hits = ArchitectureBorderScan.FindNetworkReferences(new[] { typeof(SyntheticNetworkCaller) });

            Assert.Multiple(() =>
            {
                Assert.That(hits, Does.Contain("Tests.Borders.SyntheticNetworkCaller -> HttpClient"));
                Assert.That(hits, Does.Contain("Tests.Borders.SyntheticNetworkCaller -> TcpClient"));
            });
        }

        [Test]
        public void InternalMemberScanDetectsNonPublicHelperOutsidePartition()
        {
            var hits = ArchitectureBorderScan.FindInternalMemberReferences(
                new[] { typeof(SyntheticInternalCaller), typeof(SyntheticDerivedCaller) },
                TestsAssembly,
                target => target == typeof(SyntheticInternalHelper) || target == typeof(SyntheticPublicHelper),
                (source, target) => source == target);

            Assert.Multiple(() =>
            {
                Assert.That(hits, Does.Contain("Tests.Borders.SyntheticInternalCaller -> Tests.Borders.SyntheticInternalHelper (internal type)"));
                Assert.That(hits, Does.Contain("Tests.Borders.SyntheticInternalCaller -> Tests.Borders.SyntheticPublicHelper.InternalStep"));
                Assert.That(hits, Does.Contain("Tests.Borders.SyntheticInternalCaller -> Tests.Borders.SyntheticPublicHelper.ProtectedInternalStep"));
                Assert.That(hits, Does.Contain("Tests.Borders.SyntheticInternalCaller -> Tests.Borders.SyntheticPublicHelper+ProtectedInternalNested (internal type)"));
                Assert.That(hits, Does.Contain("Tests.Borders.SyntheticInternalCaller -> Tests.Borders.SyntheticPublicHelper+ProtectedInternalNested.Value"));
                Assert.That(hits, Does.Not.Contain("Tests.Borders.SyntheticInternalCaller -> Tests.Borders.SyntheticPublicHelper.PublicStep"));
                Assert.That(hits, Does.Not.Contain("Tests.Borders.SyntheticDerivedCaller -> Tests.Borders.SyntheticPublicHelper+ProtectedInternalNested (internal type)"));
                Assert.That(hits, Does.Not.Contain("Tests.Borders.SyntheticDerivedCaller -> Tests.Borders.SyntheticPublicHelper.ProtectedInternalStep"));
                Assert.That(hits, Does.Not.Contain("Tests.Borders.SyntheticDerivedCaller -> Tests.Borders.SyntheticPublicHelper+ProtectedInternalNested.Value"));
            });
        }

        [Test]
        public void ShrinkingBaselineFailsOnAddedViolationAndOnStaleEntry()
        {
            Assert.Throws<MultipleAssertException>(() =>
                ArchitectureBorderScan.AssertMatchesShrinkingBaseline("test", new[] { "A -> B", "C -> D" }, new[] { "A -> B" }));

            Assert.Throws<MultipleAssertException>(() =>
                ArchitectureBorderScan.AssertMatchesShrinkingBaseline("test", new[] { "A -> B" }, new[] { "A -> B", "Old -> Gone" }));
        }
    }

    internal sealed class SyntheticFieldTarget { }
    internal sealed class SyntheticMethodTarget { public static void Ping() { } }
    internal sealed class SyntheticGenericTarget { }
    internal sealed class SyntheticClosureTarget { public static int Value() => 1; }
    internal sealed class SyntheticAsyncTarget { public static int Value() => 2; }
    internal sealed class SyntheticCatchTarget : Exception { }
    internal sealed class SyntheticAttributeTarget { }
    internal enum SyntheticAttributeEnum { Alpha }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    internal sealed class SyntheticCustomAttribute : Attribute
    {
        public SyntheticCustomAttribute(Type target, object tag)
        {
            Target = target;
            Tag = tag;
        }

        public Type Target { get; }
        public object Tag { get; }
    }

    [SyntheticCustom(typeof(SyntheticAttributeTarget), SyntheticAttributeEnum.Alpha)]
    internal sealed class SyntheticCaller
    {
        private readonly SyntheticFieldTarget field = new();

        public object Run()
        {
            SyntheticMethodTarget.Ping();
            var list = new List<SyntheticGenericTarget>();
            Func<int> fn = () => SyntheticClosureTarget.Value();
            try
            {
                return (field, list.Count, fn());
            }
            catch (SyntheticCatchTarget)
            {
                return 0;
            }
        }

        public async Task<int> RunAsync()
        {
            await Task.Yield();
            return SyntheticAsyncTarget.Value();
        }
    }

    internal sealed class SyntheticImpureRuleset
    {
        public void Run()
        {
            _ = File.ReadAllText("x");
            Console.WriteLine("x");
            _ = Task.Run(() => 1);
            _ = DateTime.UtcNow;
            _ = new Random().Next();
            _ = Random.Shared.Next();
        }
    }

    internal sealed class SyntheticPureRuleset
    {
        public int Run(int seed) => new Random(seed).Next();
    }

    internal sealed class SyntheticNetworkCaller
    {
        public HttpClient MakeHttp() => new();
        public TcpClient MakeSocket() => new();
    }

    internal static class SyntheticInternalHelper { internal static int Compute() => 1; }

    public class SyntheticPublicHelper
    {
        protected internal sealed class ProtectedInternalNested
        {
            public static int Value() => 4;
        }

        internal static int InternalStep() => 2;
        protected internal static int ProtectedInternalStep() => ProtectedInternalNested.Value();
        public static int PublicStep() => 3;
    }

    internal sealed class SyntheticInternalCaller
    {
        public int Run() =>
            SyntheticInternalHelper.Compute()
            + SyntheticPublicHelper.InternalStep()
            + SyntheticPublicHelper.ProtectedInternalStep()
            + SyntheticPublicHelper.ProtectedInternalNested.Value()
            + SyntheticPublicHelper.PublicStep();
    }

    internal sealed class SyntheticDerivedCaller : SyntheticPublicHelper
    {
        public int Run() => ProtectedInternalStep() + ProtectedInternalNested.Value();
    }
}
