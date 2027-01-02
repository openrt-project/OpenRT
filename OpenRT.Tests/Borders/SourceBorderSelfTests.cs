using System;
using System.Collections.Generic;

namespace OpenRT.Tests.Borders
{
    /// <summary>
    /// Self-tests proving each source-level guard catches planted violations,
    /// ignores comments/strings/exempt paths, and rejects stale baselines.
    /// </summary>
    [TestFixture]
    public class SourceBorderSelfTests
    {
        [Test]
        public void GameLineCounterCountsOnlyTopLevelOpenRtGamePartials()
        {
            var files = new[]
            {
                new SourceFile("OpenRT/Game.cs", "namespace OpenRT\n{\n    public partial class Game { }\n}\n"),
                new SourceFile("OpenRT/UI/Screens/GamePart.cs", "namespace OpenRT;\npublic partial class Game\n{\n    // extra\n}\n"),
                new SourceFile("OpenRT/Other.cs", "namespace OpenRT;\n// partial class Game\npublic class Other { string s = \"partial class Game\"; }\n"),
                new SourceFile("OpenRT/NestedNs.cs", "namespace Outer { namespace OpenRT { public partial class Game { } } }\n"),
                new SourceFile("OpenRT/Generic.cs", "namespace OpenRT;\npublic class Game<T> { }\n")
            };

            var (total, matched) = SourceBorderScan.CountGameClassLines(files);

            Assert.Multiple(() =>
            {
                Assert.That(total, Is.EqualTo(9));
                Assert.That(matched, Is.EqualTo(new[] { "OpenRT/Game.cs", "OpenRT/UI/Screens/GamePart.cs" }));
            });
        }

        [Test]
        public void ModeBranchingScanCatchesBranchesAndSkipsModeFilesAndComments()
        {
            var compiledModes = new Dictionary<string, ModeKind>(StringComparer.Ordinal)
            {
                ["OpenRT.Gameplay.VsrgHelper"] = ModeKind.Mania
            };
            var files = new[]
            {
                new SourceFile("OpenRT/Shared.cs",
                    "namespace OpenRT;\nclass Shared {\n"
                    + "  // GameMode.Vsrg IsTyping\n"
                    + "  string s = \"GameMode.Typing\";\n"
                    + "  bool A(GameMode m) => m == GameMode.Typing || m == GameMode.Vsrg;\n"
                    + "  bool B(dynamic k) => k.IsTyping || IsVsrg;\n"
                    + "}\n"),
                new SourceFile("OpenRT/Gameplay/VsrgHelper.cs",
                    "namespace OpenRT.Gameplay;\nclass VsrgHelper { bool X(GameMode m) => m == GameMode.Vsrg; }\n"),
                new SourceFile("OpenRT/Modes/Mania/ManiaOnly.cs",
                    "namespace OpenRT.Modes.Mania;\nclass ManiaOnly { bool X(GameMode m) => m == GameMode.Vsrg; }\n")
            };

            var actual = SourceBorderScan.FindModeBranchingLines(files, compiledModes);

            Assert.That(actual, Is.EqualTo(new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["OpenRT/Shared.cs"] = 2
            }));
        }

        [Test]
        public void PrivateGameReflectionScanCatchesDirectNestedPluralConstAndRigCalls()
        {
            var nonPublic = new HashSet<string>(StringComparer.Ordinal) { "secretField", "SecretMethod" };
            var files = new[]
            {
                new SourceFile("OpenRT.Tests/ExampleTests.cs",
                    "using System.Reflection;\nnamespace OpenRT.Tests;\nclass ExampleTests {\n"
                    + "  private const BindingFlags Members = BindingFlags.NonPublic | BindingFlags.Instance;\n"
                    + "  void Run(Game g) {\n"
                    + "    _ = typeof(Game).GetField(\"any\", BindingFlags.NonPublic | BindingFlags.Instance);\n"
                    + "    _ = typeof(Game).GetNestedType(\"Inner\", BindingFlags.NonPublic);\n"
                    + "    _ = typeof(Game).GetFields(Members);\n"
                    + "    _ = Get<int>(g, \"secretField\");\n"
                    + "    Call(g, \"SecretMethod\");\n"
                    + "    _ = typeof(Game).GetMethod(\"Run\", BindingFlags.Public | BindingFlags.Instance);\n"
                    + "    _ = typeof(OtherType).GetField(\"secretField\", BindingFlags.NonPublic | BindingFlags.Instance);\n"
                    + "    _ = Get<int>(g, \"PublicThing\");\n"
                    + "  }\n}\n"),
                new SourceFile("OpenRT.Tests/CustomRig.cs",
                    "namespace OpenRT.Tests;\nclass CustomRig { public T Get<T>(string name) => default!; private Game? g; }\n"),
                new SourceFile("OpenRT.Tests/SubRig.cs",
                    "namespace OpenRT.Tests;\nclass SubRig : CustomRig { }\n"),
                new SourceFile("OpenRT.Tests/RigCallerTests.cs",
                    "namespace OpenRT.Tests;\nclass RigCallerTests { void X(SubRig r) => r.Get<int>(\"secretField\"); }\n"),
                new SourceFile("OpenRT.Tests/UnrelatedTests.cs",
                    "namespace OpenRT.Tests;\nclass UnrelatedTests { void X() => Get<int>(\"secretField\"); }\n")
            };

            var actual = SourceBorderScan.FindPrivateGameReflectionInTests(files, nonPublic);

            Assert.That(actual, Is.EqualTo(new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["OpenRT.Tests/ExampleTests.cs"] = 5,
                ["OpenRT.Tests/RigCallerTests.cs"] = 1
            }));
        }

        [Test]
        public void LockScanCatchesLocksSyncPrimitivesAndNet10LockWithoutEnumFalsePositives()
        {
            var files = new[]
            {
                new SourceFile("OpenRT/UI/Screens/Sample.cs",
                    "using System.Threading;\nnamespace OpenRT.UI.Screens;\nclass Sample {\n"
                    + "  // lock (gate) Monitor.Enter(gate)\n"
                    + "  private readonly object gate = new();\n"
                    + "  private readonly SemaphoreSlim? sem = new(1, 1);\n"
                    + "  private SemaphoreSlim PropSem { get; } = new(1, 1);\n"
                    + "  private readonly ReaderWriterLockSlim rwl = new ReaderWriterLockSlim();\n"
                    + "  private SpinLock spin;\n"
                    + "  private readonly Lock netLock = new();\n"
                    + "  string s = \"lock (gate)\";\n"
                    + "  void Run(FormIcon icon) {\n"
                    + "    _ = FormIcon.Lock;\n"
                    + "    lock (gate) { Monitor.Pulse(gate); }\n"
                    + "  }\n"
                    + "}\n")
            };

            var actual = SourceBorderScan.FindLockSites(files);

            Assert.That(actual, Is.EqualTo(new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["OpenRT/UI/Screens/Sample.cs"] = 7
            }));
        }

        [Test]
        public void ScreensCleanRoomScanForbidsLocksAndRealLegacyDrawingIncludingQualifiedCalls()
        {
            var files = new[]
            {
                new SourceFile("OpenRT/Screens/SongSelect/View.cs",
                    "using global::OpenRT.Graphics;\nnamespace OpenRT.Screens.SongSelect;\nclass View {\n"
                    + "  void Draw(UiPainter p, VeldridRenderer r) { lock (this) { _ = (p, r); } }\n"
                    + "}\n"),
                new SourceFile("OpenRT/Screens/Results/Qualified.cs",
                    "namespace OpenRT.Screens.Results;\nclass Qualified {\n"
                    + "  void Paint() {\n"
                    + "    OpenRT.Graphics.SdfShapes.FillRect();\n"
                    + "    OpenRT.UI.Kit.UiPainter.Over();\n"
                    + "    _ = global::Veldrid.RgbaFloat.White;\n"
                    + "  }\n}\n"),
                new SourceFile("OpenRT/Screens/Hosting/Bridge.cs",
                    "using OpenRT.Graphics;\nnamespace OpenRT.Screens.Hosting;\nclass Bridge {\n"
                    + "  void Draw(UiPainter p, VeldridRenderer r) { _ = (p, r); }\n"
                    + "}\n"),
                new SourceFile("OpenRT/Screens/Hosting/LockedBridge.cs",
                    "namespace OpenRT.Screens.Hosting;\nclass LockedBridge { void Run() { lock (this) { } } }\n")
            };

            var hits = SourceBorderScan.FindScreensCleanRoomViolations(files);

            Assert.Multiple(() =>
            {
                Assert.That(hits, Has.Some.Contains("OpenRT/Screens/SongSelect/View.cs: 1 lock/sync site(s)"));
                Assert.That(hits, Has.Some.Contains("OpenRT/Screens/SongSelect/View.cs:1: legacy drawing using 'OpenRT.Graphics'"));
                Assert.That(hits, Has.Some.Contains("OpenRT/Screens/SongSelect/View.cs:4: legacy drawing type 'UiPainter'"));
                Assert.That(hits, Has.Some.Contains("OpenRT/Screens/SongSelect/View.cs:4: legacy drawing type 'VeldridRenderer'"));
                Assert.That(hits, Has.Some.Contains("OpenRT/Screens/Results/Qualified.cs:4: legacy drawing reference 'OpenRT.Graphics.SdfShapes.FillRect'"));
                Assert.That(hits, Has.Some.Contains("OpenRT/Screens/Results/Qualified.cs:5: legacy drawing reference 'OpenRT.UI.Kit.UiPainter.Over'"));
                Assert.That(hits, Has.Some.Contains("OpenRT/Screens/Results/Qualified.cs:6: legacy drawing reference 'Veldrid.RgbaFloat.White'"));
                Assert.That(hits, Has.Some.Contains("OpenRT/Screens/Hosting/LockedBridge.cs: 1 lock/sync site(s)"));
                Assert.That(hits, Has.None.Contains("OpenRT/Screens/Hosting/Bridge.cs"));
            });
        }

        [Test]
        public void ShrinkingCountAndTotalBaselinesFailOnGrowthAndOnStaleSlack()
        {
            var baseline = new Dictionary<string, int>(StringComparer.Ordinal) { ["A.cs"] = 2 };

            var grew = Assert.Throws<MultipleAssertException>(() =>
                SourceBorderScan.AssertMatchesShrinkingTotal("total", 11, 10))!;
            var shrank = Assert.Throws<MultipleAssertException>(() =>
                SourceBorderScan.AssertMatchesShrinkingTotal("total", 9, 10))!;

            Assert.Multiple(() =>
            {
                Assert.That(grew.Message, Does.Contain("grew").And.Not.Contain("shrank"));
                Assert.That(shrank.Message, Does.Contain("shrank").And.Not.Contain("grew"));
                Assert.Throws<MultipleAssertException>(() =>
                    SourceBorderScan.AssertMatchesShrinkingCounts("test",
                        new Dictionary<string, int>(StringComparer.Ordinal) { ["A.cs"] = 3 }, baseline));
                Assert.Throws<MultipleAssertException>(() =>
                    SourceBorderScan.AssertMatchesShrinkingCounts("test",
                        new Dictionary<string, int>(StringComparer.Ordinal) { ["A.cs"] = 2, ["B.cs"] = 1 }, baseline));
                Assert.Throws<MultipleAssertException>(() =>
                    SourceBorderScan.AssertMatchesShrinkingCounts("test",
                        new Dictionary<string, int>(StringComparer.Ordinal) { ["A.cs"] = 1 }, baseline));
                Assert.Throws<MultipleAssertException>(() =>
                    SourceBorderScan.AssertMatchesShrinkingCounts("test",
                        new Dictionary<string, int>(StringComparer.Ordinal), baseline));
            });
        }
    }
}
