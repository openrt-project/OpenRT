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
                new SourceFile("OpenRT/Nested.cs", "namespace OpenRT.Other;\npublic partial class Game { }\n")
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
        public void PrivateGameReflectionScanCatchesDirectAndHelperCalls()
        {
            var nonPublic = new HashSet<string>(StringComparer.Ordinal) { "secretField", "SecretMethod" };
            var files = new[]
            {
                new SourceFile("OpenRT.Tests/ExampleTests.cs",
                    "using System.Reflection;\nnamespace OpenRT.Tests;\nclass ExampleTests {\n"
                    + "  void Run(Game g) {\n"
                    + "    _ = typeof(Game).GetField(\"any\", BindingFlags.NonPublic | BindingFlags.Instance);\n"
                    + "    _ = Get<int>(g, \"secretField\");\n"
                    + "    Call(g, \"SecretMethod\");\n"
                    + "    _ = typeof(Game).GetMethod(\"Run\", BindingFlags.Public | BindingFlags.Instance);\n"
                    + "    _ = Get<int>(g, \"PublicThing\");\n"
                    + "  }\n}\n"),
                new SourceFile("OpenRT.Tests/CustomRig.cs",
                    "namespace OpenRT.Tests;\nclass CustomRig { public T Get<T>(string name) => default!; private Game? g; }\n"),
                new SourceFile("OpenRT.Tests/RigCallerTests.cs",
                    "namespace OpenRT.Tests;\nclass RigCallerTests { void X(CustomRig r) => r.Get<int>(\"secretField\"); }\n"),
                new SourceFile("OpenRT.Tests/UnrelatedTests.cs",
                    "namespace OpenRT.Tests;\nclass UnrelatedTests { void X() => Get<int>(\"secretField\"); }\n")
            };

            var actual = SourceBorderScan.FindPrivateGameReflectionInTests(files, nonPublic);

            Assert.That(actual, Is.EqualTo(new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["OpenRT.Tests/ExampleTests.cs"] = 3,
                ["OpenRT.Tests/RigCallerTests.cs"] = 1
            }));
        }

        [Test]
        public void LockScanCatchesLocksAndSyncPrimitivesWhileIgnoringCommentsAndStrings()
        {
            var files = new[]
            {
                new SourceFile("OpenRT/UI/Screens/Sample.cs",
                    "using System.Threading;\nnamespace OpenRT.UI.Screens;\nclass Sample {\n"
                    + "  // lock (gate) Monitor.Enter(gate)\n"
                    + "  private readonly object gate = new();\n"
                    + "  private readonly SemaphoreSlim sem = new(1, 1);\n"
                    + "  private readonly ReaderWriterLockSlim rwl = new ReaderWriterLockSlim();\n"
                    + "  string s = \"lock (gate)\";\n"
                    + "  void Run() { lock (gate) { Monitor.Pulse(gate); } }\n"
                    + "}\n")
            };

            var actual = SourceBorderScan.FindLockSites(files);

            Assert.That(actual, Is.EqualTo(new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["OpenRT/UI/Screens/Sample.cs"] = 4
            }));
        }

        [Test]
        public void ScreensCleanRoomScanForbidsLocksEverywhereAndLegacyDrawingOutsideHosting()
        {
            var files = new[]
            {
                new SourceFile("OpenRT/Screens/SongSelect/View.cs",
                    "using OpenRT.Graphics;\nnamespace OpenRT.Screens.SongSelect;\nclass View {\n"
                    + "  void Draw(UiRenderer r) { lock (this) { _ = r; } }\n"
                    + "}\n"),
                new SourceFile("OpenRT/Screens/Hosting/Bridge.cs",
                    "using OpenRT.Graphics;\nnamespace OpenRT.Screens.Hosting;\nclass Bridge {\n"
                    + "  void Draw(UiRenderer r) { _ = r; }\n"
                    + "}\n"),
                new SourceFile("OpenRT/Screens/Hosting/LockedBridge.cs",
                    "namespace OpenRT.Screens.Hosting;\nclass LockedBridge { void Run() { lock (this) { } } }\n")
            };

            var hits = SourceBorderScan.FindScreensCleanRoomViolations(files);

            Assert.Multiple(() =>
            {
                Assert.That(hits, Has.Some.Contains("OpenRT/Screens/SongSelect/View.cs: 1 lock/sync site(s)"));
                Assert.That(hits, Has.Some.Contains("OpenRT/Screens/SongSelect/View.cs:1: legacy drawing using 'OpenRT.Graphics'"));
                Assert.That(hits, Has.Some.Contains("OpenRT/Screens/SongSelect/View.cs:4: legacy drawing type 'UiRenderer'"));
                Assert.That(hits, Has.Some.Contains("OpenRT/Screens/Hosting/LockedBridge.cs: 1 lock/sync site(s)"));
                Assert.That(hits, Has.None.Contains("OpenRT/Screens/Hosting/Bridge.cs"));
            });
        }

        [Test]
        public void ShrinkingCountAndTotalBaselinesFailOnGrowthAndOnStaleSlack()
        {
            var baseline = new Dictionary<string, int>(StringComparer.Ordinal) { ["A.cs"] = 2 };

            Assert.Multiple(() =>
            {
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
                Assert.Throws<MultipleAssertException>(() =>
                    SourceBorderScan.AssertMatchesShrinkingTotal("total", 11, 10));
                Assert.Throws<MultipleAssertException>(() =>
                    SourceBorderScan.AssertMatchesShrinkingTotal("total", 9, 10));
            });
        }
    }
}
