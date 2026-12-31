using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Accounts;
using OpenRT.Configuration;
using OpenRT.Graphics;
using OpenRT.Localization;
using OpenRT.Tests.Localization;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    /// <summary>The profile page drawn by the real renderer: every state readable and whole, in both themes.</summary>
    [TestFixture]
    public class ProfilePageUiTests
    {
        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            UiPainter.Audit = null;
            canvas?.Dispose();
            canvas = null;
        }

        private static PreviewChart Chart => UiCapture.BuildVsrgSampleCharts()[0];

        private static IEnumerable<TestCaseData> Cases() =>
            from state in ProfileScenes.All().Select(s => s.Name)
            from mode in new[] { ThemeMode.Light, ThemeMode.Dark }
            select new TestCaseData(state, mode);

        // One sample title is cut to its column by design, standing for long titles.
        private static bool IsLongSample(string text) => text.Contains("Extraordinarily", StringComparison.Ordinal);

        [TestCaseSource(nameof(Cases))]
        public void EveryStateIsReadableInEveryAccent(string state, ThemeMode mode)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var scene = ProfileScenes.All().Single(s => s.Name == state).Scene;
            var view = new ProfileView();

            foreach (var (accent, theme) in canvas.ThemesFor(mode))
            {
                var (audit, texts) = canvas.DrawAndRecord($"profile-{state}-{mode}-{accent}", r =>
                {
                    r.SetVirtualViewport(ProfileView.Width, ProfileView.Height);
                    view.Draw(new UiPainter(r, theme(Chart), canvas.Images), scene);
                });
                var cut = audit.Findings.Where(f => f.AuditId == "cut-text" && f.Severity == UiSeverity.Warn && !IsLongSample(f.Text)).ToList();
                var failed = audit.Findings.Where(f => f.Severity == UiSeverity.Fail && f.AuditId != "cut-text").ToList();
                string Format(IEnumerable<UiFinding> items) =>
                    string.Join("\n", items.Select(f => $"  [{f.AuditId}] \"{f.Text}\" ({f.Detail}; {f.Measured:0.##} of {f.Threshold:0.##})"));

                Assert.Multiple(() =>
                {
                    Assert.That(audit.TextCount, Is.GreaterThan(0), audit.Shot);
                    Assert.That(audit.Unattributed, Is.Zero, audit.Shot);
                    Assert.That(failed, Is.Empty, $"{audit.Shot}:\n{Format(failed)}");
                    Assert.That(cut, Is.Empty, $"{audit.Shot}: cut text:\n{Format(cut)}");
                    Assert.That(texts.Any(t => t.Text.Contains("ERR_", StringComparison.Ordinal)), Is.False, audit.Shot);
                    Assert.That(texts.Any(t => t.Text == Texts.Common.PatternScratch()), Is.EqualTo(state == "overview-scratch"), audit.Shot);
                });
            }
        }

        [Test]
        public void TheWordsAreChosenAsTheyAreDrawn()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var sample = ProfileScenes.All().Single(s => s.Name == "overview").Scene;
            // A play without a song name, loaded before the words change.
            var top = sample.Insights!.Top.ToList();
            top[0] = top[0] with { Title = "", Level = "" };
            var scene = sample with { Insights = sample.Insights with { Top = top } };
            var view = new ProfileView();
            var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            List<string> Draw() => canvas.DrawAndRecord("profile-words", r =>
            {
                r.SetVirtualViewport(ProfileView.Width, ProfileView.Height);
                view.Draw(new UiPainter(r, theme(Chart), canvas.Images), scene);
            }).Texts.Select(t => t.Text).ToList();
            Assert.That(Draw(), Has.Member(Texts.Common.PatternStream()).And.Member(Texts.Common.TypingMode())
                .And.Member(Texts.Profile.ShowPastYear(12)).And.Member(Texts.Profile.ShowAccuracyGraph())
                .And.Member(Texts.Profile.ChartNameless()));

            using var folder = new TextFolder();
            folder.Write("en", "common", "common-pattern-stream = Rivers\ncommon-typing-mode = Letters\n");
            folder.Write("en", "profile",
                "profile-show-past-year = A year\nprofile-show-accuracy-graph = Exactness\nprofile-chart-nameless = No name\n");
            using var used = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }));

            // The same view, which has drawn this scene before.
            Assert.That(Draw(), Has.Member("Rivers").And.Member("Letters").And.Member("A year").And.Member("Exactness")
                .And.Member("No name"));
        }

        [Test]
        public void TheControlsStayOnTheCanvasAndApartFromOneAnother()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Light });

            foreach (var (state, scene) in ProfileScenes.All())
            {
                List<ProfileHit> hits = new();
                canvas.DrawAndRecord($"profile-hits-{state}", r =>
                {
                    r.SetVirtualViewport(ProfileView.Width, ProfileView.Height);
                    hits = new ProfileView().Draw(new UiPainter(r, theme(Chart), canvas.Images), scene);
                });

                Assert.Multiple(() =>
                {
                    for (int i = 0; i < hits.Count; i++)
                    {
                        var a = hits[i];
                        Assert.That(a.Rect.X >= 0f && a.Rect.Right <= ProfileView.Width && a.Rect.Y >= 0f && a.Rect.Bottom <= ProfileView.Height,
                            $"{state}: {a.Kind} leaves the canvas");
                        for (int j = i + 1; j < hits.Count; j++)
                        {
                            var b = hits[j];
                            // The player's own parts share its panel.
                            if (a.Kind == ProfileHitKind.Player && b.Kind == ProfileHitKind.Player) continue;
                            bool apart = a.Rect.Right <= b.Rect.X || b.Rect.Right <= a.Rect.X || a.Rect.Bottom <= b.Rect.Y || b.Rect.Bottom <= a.Rect.Y;
                            Assert.That(apart, $"{state}: {a.Kind} {a.Index} overlaps {b.Kind} {b.Index}");
                        }
                    }
                });
            }
        }

        [TestCase(true, "", "Nova", true, null, TestName = "ProfileIdentity_SignedIn_BlankLocal")]
        [TestCase(true, "Practice", "Nova", true, "Practice", TestName = "ProfileIdentity_SignedIn_DistinctLocal")]
        [TestCase(true, "nOvA", "Nova", true, null, TestName = "ProfileIdentity_SignedIn_CaseInsensitiveMatch")]
        [TestCase(false, "", null, false, null, TestName = "ProfileIdentity_SignedOut_BlankLocal")]
        [TestCase(false, "Practice", "Practice", false, null, TestName = "ProfileIdentity_SignedOut_CustomLocal")]
        public void ProfileIdentityShowsSignedInBadgeAndDistinctLocalProfileWithoutInternalIds(
            bool signedIn,
            string localName,
            string? expectedPrimary,
            bool expectSignedInBadge,
            string? expectedLocalTag)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            AccountState state = signedIn
                ? new AccountState.SignedIn("Nova")
                : new AccountState.SignedOut(SignOutCause.ByPlayer);
            var player = ProfilePlayerIdentity.Build(state, localName);
            var scene = ProfileScenes.Overview() with { Player = player };
            var view = new ProfileView();
            string expectedName = expectedPrimary ?? Texts.Common.PlayerUnnamed();

            foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark })
            {
                var (_, theme) = canvas.ThemesFor(mode).First();
                var (audit, texts) = canvas.DrawAndRecord($"profile-identity-{mode}", r =>
                {
                    r.SetVirtualViewport(ProfileView.Width, ProfileView.Height);
                    view.Draw(new UiPainter(r, theme(Chart), canvas.Images), scene);
                });

                var drawn = texts.Select(t => t.Text).ToList();
                var failed = audit.Findings.Where(f => f.Severity == UiSeverity.Fail && f.AuditId != "cut-text").ToList();

                Assert.Multiple(() =>
                {
                    Assert.That(failed, Is.Empty, string.Join("\n", failed.Select(f => $"{f.AuditId}: {f.Text} ({f.Detail})")));
                    Assert.That(drawn, Does.Contain(expectedName));
                    Assert.That(drawn.Contains(Texts.Account.SignedIn()), Is.EqualTo(expectSignedInBadge));
                    if (expectedLocalTag != null)
                        Assert.That(drawn, Does.Contain(Texts.Profile.LocalProfileTag(expectedLocalTag)));
                    else
                        Assert.That(drawn.Any(t => t.StartsWith(Texts.Profile.LocalProfileTag("").TrimEnd(), StringComparison.Ordinal)), Is.False);
                    Assert.That(drawn.Any(t => t.Contains("profile_id", StringComparison.OrdinalIgnoreCase)), Is.False);
                });
            }
        }
    }
}
