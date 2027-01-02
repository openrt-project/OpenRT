using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace OpenRT.Tests.Borders
{
    /// <summary>
    /// Compiled-code guards for planned project, mode, purity, network, and feature borders.
    /// Every allowlist is a shrinking baseline: a new violation fails, and a resolved entry fails
    /// until it is removed from the list.
    /// </summary>
    [TestFixture]
    public class ArchitectureBorderTests
    {
        private static readonly Assembly GameAssembly = typeof(Game).Assembly;
        private static readonly Assembly JudgeAssembly = typeof(OpenRT.Judge.Program).Assembly;

        [Test]
        public void ProjectBorderViolationsOnlyShrink()
        {
            var actual = new List<string>();
            foreach (var source in ArchitectureBorderScan.TopLevelTypes(GameAssembly))
            {
                var sourceProject = ArchitectureMap.ProjectOf(source);
                if (sourceProject == TargetProject.OpenRT) continue;

                foreach (var target in ArchitectureBorderScan.ReferencedTypesIn(source, GameAssembly))
                {
                    var targetProject = ArchitectureMap.ProjectOf(target);
                    if (!ArchitectureMap.CanDependOn(sourceProject, targetProject))
                    {
                        actual.Add($"{ArchitectureBorderScan.DisplayName(source)} -> {ArchitectureBorderScan.DisplayName(target)} ({sourceProject} -> {targetProject})");
                    }
                }
            }

            ArchitectureBorderScan.AssertMatchesShrinkingBaseline("project border", actual, ArchitectureBorderBaselines.ProjectBorder);
        }

        [Test]
        public void JudgeAssemblyUsesOnlyRulesetsAndLibrary()
        {
            var actual = new List<string>();
            foreach (var source in ArchitectureBorderScan.TopLevelTypes(JudgeAssembly))
            {
                foreach (var target in ArchitectureBorderScan.ReferencedTypesIn(source, GameAssembly))
                {
                    var targetProject = ArchitectureMap.ProjectOf(target);
                    if (targetProject is not (TargetProject.Rulesets or TargetProject.Library))
                    {
                        actual.Add($"{ArchitectureBorderScan.DisplayName(source)} -> {ArchitectureBorderScan.DisplayName(target)} ({targetProject})");
                    }
                }
            }

            Assert.That(actual, Is.Empty,
                "OpenRT.Judge may only reference Rulesets and Library types:\n" + string.Join("\n", actual.OrderBy(x => x, StringComparer.Ordinal)));
        }

        [Test]
        public void SharedGameplayAndModesStayIsolated()
        {
            var actual = new List<string>();
            foreach (var source in ArchitectureBorderScan.TopLevelTypes(GameAssembly))
            {
                var sourceProject = ArchitectureMap.ProjectOf(source);
                if (sourceProject is not (TargetProject.Gameplay or TargetProject.Rulesets)) continue;
                var sourceMode = ArchitectureMap.ModeOf(source);

                foreach (var target in ArchitectureBorderScan.ReferencedTypesIn(source, GameAssembly))
                {
                    var targetMode = ArchitectureMap.ModeOf(target);
                    if (targetMode == ModeKind.None) continue;

                    if (sourceMode == ModeKind.None)
                    {
                        if (sourceProject == TargetProject.Gameplay)
                        {
                            actual.Add($"{ArchitectureBorderScan.DisplayName(source)} -> {ArchitectureBorderScan.DisplayName(target)} (shared -> {targetMode})");
                        }
                    }
                    else if (sourceMode != targetMode)
                    {
                        actual.Add($"{ArchitectureBorderScan.DisplayName(source)} -> {ArchitectureBorderScan.DisplayName(target)} ({sourceMode} -> {targetMode})");
                    }
                }
            }

            ArchitectureBorderScan.AssertMatchesShrinkingBaseline("mode isolation", actual, ArchitectureBorderBaselines.ModeIsolation);
        }

        [Test]
        public void ModeJudgingInternalRulesetReferencesOnlyShrink()
        {
            var modeJudgingTypes = ArchitectureBorderScan.TopLevelTypes(GameAssembly)
                .Where(ArchitectureMap.IsModeJudgingType)
                .ToList();

            var actual = ArchitectureBorderScan.FindInternalMemberReferences(
                modeJudgingTypes,
                GameAssembly,
                target => ArchitectureMap.ProjectOf(target) == TargetProject.Rulesets,
                (source, target) => ArchitectureMap.ModeOf(source) == ArchitectureMap.ModeOf(target));

            ArchitectureBorderScan.AssertMatchesShrinkingBaseline("mode judging internal Rulesets", actual, ArchitectureBorderBaselines.ModeJudgingInternal);
        }

        [Test]
        public void RulesetsPurityViolationsOnlyShrink()
        {
            var rulesetTypes = ArchitectureBorderScan.TopLevelTypes(GameAssembly)
                .Where(t => ArchitectureMap.ProjectOf(t) == TargetProject.Rulesets)
                .ToList();

            var actual = ArchitectureBorderScan.FindForbiddenCalls(rulesetTypes, ArchitectureBorderScan.ClassifyRulesetPurityCall);
            ArchitectureBorderScan.AssertMatchesShrinkingBaseline("Rulesets purity", actual, ArchitectureBorderBaselines.RulesetsPurity);
        }

        [Test]
        public void OnlyOnlineOpensNetworkConnections()
        {
            var nonOnlineTypes = ArchitectureBorderScan.TopLevelTypes(GameAssembly)
                .Where(t => ArchitectureMap.ProjectOf(t) != TargetProject.Online)
                .ToList();

            var actual = ArchitectureBorderScan.FindNetworkReferences(nonOnlineTypes);
            Assert.That(actual, Is.Empty,
                "Only Online types may reference network connection types:\n" + string.Join("\n", actual));
        }

        [Test]
        public void CrossFeatureTypeReferencesOnlyShrink()
        {
            var actual = new List<string>();
            foreach (var source in ArchitectureBorderScan.TopLevelTypes(GameAssembly))
            {
                var sourceFeature = ArchitectureMap.FeatureOf(source);
                if (sourceFeature == FeatureArea.None) continue;

                foreach (var target in ArchitectureBorderScan.ReferencedTypesIn(source, GameAssembly))
                {
                    var targetFeature = ArchitectureMap.FeatureOf(target);
                    if (targetFeature != FeatureArea.None && targetFeature != sourceFeature)
                    {
                        actual.Add($"{ArchitectureBorderScan.DisplayName(source)} -> {ArchitectureBorderScan.DisplayName(target)} ({sourceFeature} -> {targetFeature})");
                    }
                }
            }

            ArchitectureBorderScan.AssertMatchesShrinkingBaseline("cross-feature reference", actual, ArchitectureBorderBaselines.CrossFeature);
        }
    }
}
