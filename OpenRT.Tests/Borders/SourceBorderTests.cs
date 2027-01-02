using System;
using System.Collections.Generic;
using System.Reflection;
using OpenRT.Snapshots;

namespace OpenRT.Tests.Borders
{
    /// <summary>
    /// Source-level guards for class <c>Game</c> size, mode-branching lines outside mode code,
    /// non-public <c>Game</c> reflection in tests, locks in <c>UI/Screens</c>, and clean-room
    /// rules for <c>Screens</c>. Every allowlist is a shrinking baseline.
    /// </summary>
    [TestFixture]
    public class SourceBorderTests
    {
        private static readonly Lazy<string> RepoRoot = new(() =>
            SourceCheckout.FindRoot(AppContext.BaseDirectory)
            ?? throw new InvalidOperationException("ERR_TEST_NO_CHECKOUT"));

        private static readonly Lazy<List<SourceFile>> OpenRtFiles = new(() =>
            SourceBorderScan.ReadCSharpFiles(RepoRoot.Value, "OpenRT"));

        private static readonly Lazy<List<SourceFile>> UiScreensFiles = new(() =>
            SourceBorderScan.ReadCSharpFiles(RepoRoot.Value, "OpenRT/UI/Screens"));

        private static readonly Lazy<List<SourceFile>> ScreensFiles = new(() =>
            SourceBorderScan.ReadCSharpFiles(RepoRoot.Value, "OpenRT/Screens"));

        private static readonly Lazy<List<SourceFile>> TestFiles = new(() =>
            SourceBorderScan.ReadCSharpFiles(RepoRoot.Value, "OpenRT.Tests"));

        private static readonly Lazy<Dictionary<string, ModeKind>> CompiledModes = new(() =>
            SourceBorderScan.BuildCompiledModeMap(typeof(Game).Assembly));

        private static readonly Lazy<HashSet<string>> NonPublicGameMembers = new(
            SourceBorderScan.NonPublicGameMemberNames);

        [Test]
        public void GameClassLineCountOnlyShrinks()
        {
            var (totalLines, _) = SourceBorderScan.CountGameClassLines(OpenRtFiles.Value);
            SourceBorderScan.AssertMatchesShrinkingTotal("Game class line count", totalLines, SourceBorderBaselines.GameClassLines);
        }

        [Test]
        public void ModeBranchingLinesOutsideModesOnlyShrink()
        {
            var actual = SourceBorderScan.FindModeBranchingLines(OpenRtFiles.Value, CompiledModes.Value);
            SourceBorderScan.AssertMatchesShrinkingCounts("mode-branching lines", actual, SourceBorderBaselines.ModeBranchingLines);
        }

        [Test]
        public void PrivateGameReflectionInTestsOnlyShrinks()
        {
            var actual = SourceBorderScan.FindPrivateGameReflectionInTests(TestFiles.Value, NonPublicGameMembers.Value);
            SourceBorderScan.AssertMatchesShrinkingCounts("private Game reflection in tests", actual, SourceBorderBaselines.PrivateGameReflectionInTests);
        }

        [Test]
        public void UiScreensLocksOnlyShrink()
        {
            var actual = SourceBorderScan.FindLockSites(UiScreensFiles.Value);
            SourceBorderScan.AssertMatchesShrinkingCounts("UI/Screens lock sites", actual, SourceBorderBaselines.UiScreensLocks);
        }

        [Test]
        public void ScreensFolderHasNoLocksOrHandPaintedDrawing()
        {
            var actual = SourceBorderScan.FindScreensCleanRoomViolations(ScreensFiles.Value);
            Assert.That(actual, Is.Empty,
                "OpenRT/Screens/ may not take locks, and outside Hosting/ may not call hand-painted drawing:\n"
                + string.Join("\n", actual));
        }
    }
}
