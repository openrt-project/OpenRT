using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// Unit and drawn headless UI coverage for <see cref="UiPainter.TryChip"/> width capping and the
    /// Song Select Hero card chip row layout under long CJK/ASCII mappers, languages, and narrow viewports.
    /// </summary>
    [TestFixture]
    public class SongSelectHeroChipTests
    {
        private const string LongCjkMapper = "SAMBA MASTER 佐藤 -SATOH- / obj:epics-";
        private const string ExtremeLanguage = "Japanese / Instrumental / Multilingual Extended Credit Tag Name";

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

        [SetUp]
        public void SetUp() => UiPainter.Audit = null;

        [TearDown]
        public void TearDown() => UiPainter.Audit = null;

        // ---------------------------------------------------------------- pure hero chip row planner

        [Test]
        public void PlanHeroChipRowReservesCountAndKeepsLanguageOnlyWhenMapperHasComfortableRoom()
        {
            var roomy = PreviewScreens.PlanHeroChipRow(
                availableWidth: 490f,
                countNaturalWidth: 115f,
                languageNaturalWidth: 98f,
                hasLanguage: true);

            var medium = PreviewScreens.PlanHeroChipRow(
                availableWidth: 310f,
                countNaturalWidth: 115f,
                languageNaturalWidth: 98f,
                hasLanguage: true);

            var shortMapperFitsUncut = PreviewScreens.PlanHeroChipRow(
                availableWidth: 330f,
                countNaturalWidth: 115f,
                languageNaturalWidth: 98f,
                hasLanguage: true,
                mapperNaturalWidth: 95f);

            var mediumMapperDropsLangToAvoidCut = PreviewScreens.PlanHeroChipRow(
                availableWidth: 492f,
                countNaturalWidth: 122f,
                languageNaturalWidth: 120f,
                hasLanguage: true,
                mapperNaturalWidth: 234f);

            Assert.Multiple(() =>
            {
                Assert.That(roomy.ShowMapper, Is.True);
                Assert.That(roomy.ShowCount, Is.True);
                Assert.That(roomy.ShowLanguage, Is.True);
                Assert.That(roomy.MapperMaxWidth, Is.EqualTo(490f - 10f - 115f - 10f - 98f).Within(0.01f));
                Assert.That(roomy.CountMaxWidth, Is.EqualTo(115f));
                Assert.That(roomy.LanguageMaxWidth, Is.EqualTo(98f));

                // 310 - 10 - 115 - 10 - 98 = 77 < 140 -> drop language so mapper gets 185 px.
                Assert.That(medium.ShowMapper, Is.True);
                Assert.That(medium.ShowCount, Is.True);
                Assert.That(medium.ShowLanguage, Is.False);
                Assert.That(medium.MapperMaxWidth, Is.EqualTo(310f - 10f - 115f).Within(0.01f));

                // 330 - 10 - 115 - 10 - 98 = 97 >= 95 (mapper fits uncut) -> keep language.
                Assert.That(shortMapperFitsUncut.ShowMapper, Is.True);
                Assert.That(shortMapperFitsUncut.ShowLanguage, Is.True);
                Assert.That(shortMapperFitsUncut.MapperMaxWidth, Is.EqualTo(97f).Within(0.01f));

                // 492 - 10 - 122 - 10 - 120 = 230 < 234, but 492 - 10 - 122 = 360 >= 234 -> drop language so mapper stays uncut.
                Assert.That(mediumMapperDropsLangToAvoidCut.ShowMapper, Is.True);
                Assert.That(mediumMapperDropsLangToAvoidCut.ShowCount, Is.True);
                Assert.That(mediumMapperDropsLangToAvoidCut.ShowLanguage, Is.False);
                Assert.That(mediumMapperDropsLangToAvoidCut.MapperMaxWidth, Is.EqualTo(360f).Within(0.01f));
            });
        }

        [Test]
        public void PlanHeroChipRowHandlesNarrowExtremeAndInvalidWidthsWithoutOverflow()
        {
            var narrow = PreviewScreens.PlanHeroChipRow(
                availableWidth: 134f,
                countNaturalWidth: 115f,
                languageNaturalWidth: 98f,
                hasLanguage: true);

            var ultraNarrow = PreviewScreens.PlanHeroChipRow(
                availableWidth: 80f,
                countNaturalWidth: 115f,
                languageNaturalWidth: 98f,
                hasLanguage: true);

            var extremeLang = PreviewScreens.PlanHeroChipRow(
                availableWidth: 490f,
                countNaturalWidth: 115f,
                languageNaturalWidth: 420f,
                hasLanguage: true);

            Assert.Multiple(() =>
            {
                Assert.That(narrow.ShowMapper, Is.False);
                Assert.That(narrow.ShowCount, Is.True);
                Assert.That(narrow.CountMaxWidth, Is.EqualTo(115f));
                Assert.That(narrow.ShowLanguage, Is.False);

                Assert.That(ultraNarrow.ShowMapper, Is.False);
                Assert.That(ultraNarrow.ShowCount, Is.True);
                Assert.That(ultraNarrow.CountMaxWidth, Is.EqualTo(80f));

                Assert.That(extremeLang.ShowMapper, Is.True);
                Assert.That(extremeLang.ShowCount, Is.True);
                Assert.That(extremeLang.ShowLanguage, Is.False);
                Assert.That(extremeLang.MapperMaxWidth, Is.EqualTo(490f - 10f - 115f).Within(0.01f));

                foreach (float bad in new[] { 0f, -10f, float.NaN, float.NegativeInfinity })
                {
                    var plan = PreviewScreens.PlanHeroChipRow(bad, 115f, 98f, hasLanguage: true);
                    Assert.That(plan.ShowMapper || plan.ShowCount || plan.ShowLanguage, Is.False, $"width={bad}");
                }
            });

            // Sweep across width/count/language combinations: planned sum must never exceed availableWidth.
            foreach (float available in new[] { 40f, 90f, 134f, 190f, 260f, 320f, 400f, 550f })
            foreach (float countW in new[] { 90f, 120f, 160f })
            foreach (float langW in new[] { 0f, 80f, 140f, 320f })
            foreach (bool hasLang in new[] { false, true })
            {
                var plan = PreviewScreens.PlanHeroChipRow(available, countW, langW, hasLang);
                float sum = 0f;
                int shown = 0;
                if (plan.ShowMapper) { sum += plan.MapperMaxWidth; shown++; }
                if (plan.ShowCount) { sum += plan.CountMaxWidth; shown++; }
                if (plan.ShowLanguage) { sum += plan.LanguageMaxWidth; shown++; }
                if (shown > 1) sum += PreviewScreens.HeroChipGap * (shown - 1);
                Assert.That(sum, Is.LessThanOrEqualTo(available + 0.001f),
                    $"available={available}, countW={countW}, langW={langW}, hasLang={hasLang}");
            }
        }

        // ---------------------------------------------------------------- UiPainter.TryChip maxWidth

        [Test]
        public void TryChipRespectsMaxWidthTruncatesWithEllipsisAndSkipsImpossibleWidths()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var (_, theme) = canvas.ThemesFor(ThemeMode.Dark).First();
            var skin = theme(UiCapture.BuildVsrgSampleCharts()[0]);
            var c = skin.Colours;
            const float chipHeight = 32f;
            float pad = chipHeight * 0.9f;
            string longLabel = Texts.Common.ChartAuthor(LongCjkMapper);

            float? uncappedW = null;
            float? generousW = null;
            float? cappedW = null;
            float? tinyW = null;
            float? padExactW = null;
            float? zeroW = null;
            float? negativeW = null;
            float? nanW = null;
            float? tabFitW = null;
            float? tabCutW = null;

            var (audit, texts) = canvas.DrawAndRecord("try-chip-max-width", r =>
            {
                var p = new UiPainter(r, skin, canvas.Images);
                p.FillScreen(c.Background);
                var bg = UiPainter.Over(c.Text.MultiplyAlpha(0.08f), c.Surface);

                uncappedW = p.TryChip("4K", 40f, 40f, chipHeight, c.OnAccent, c.Accent, FontWeight.Bold);
                generousW = p.TryChip("4K", 40f, 90f, chipHeight, c.OnAccent, c.Accent, FontWeight.Bold, maxWidth: 200f);
                cappedW = p.TryChip(longLabel, 40f, 140f, chipHeight, c.Text, bg, FontWeight.Medium, maxWidth: 220f);
                tinyW = p.TryChip(longLabel, 40f, 190f, chipHeight, c.Text, bg, FontWeight.Medium, maxWidth: pad + 10f);
                padExactW = p.TryChip(longLabel, 40f, 240f, chipHeight, c.Text, bg, FontWeight.Medium, maxWidth: pad);
                zeroW = p.TryChip(longLabel, 40f, 290f, chipHeight, c.Text, bg, FontWeight.Medium, maxWidth: 0f);
                negativeW = p.TryChip(longLabel, 40f, 340f, chipHeight, c.Text, bg, FontWeight.Medium, maxWidth: -5f);
                nanW = p.TryChip(longLabel, 40f, 390f, chipHeight, c.Text, bg, FontWeight.Medium, maxWidth: float.NaN);
                tabFitW = p.TryChip("123.45", 40f, 440f, chipHeight, c.Text, bg, FontWeight.Medium, FontFace.Mono, tabular: true, maxWidth: 160f);
                tabCutW = p.TryChip("12345678901234567890", 40f, 490f, chipHeight, c.Text, bg, FontWeight.Medium, FontFace.Mono, tabular: true, maxWidth: 100f);
            });

            Stage3UiAuditTests.AssertAuditClean(audit);

            var cappedRecord = texts.Single(t => t.Original == longLabel && MathF.Abs(t.Box.Y - 140f) < 24f);
            var tabFitRecord = texts.Single(t => t.Text == "123.45");
            var tabCutRecord = texts.Single(t => t.Original == "12345678901234567890");

            Assert.Multiple(() =>
            {
                Assert.That(uncappedW, Is.Not.Null);
                Assert.That(generousW, Is.EqualTo(uncappedW).Within(0.01f));

                Assert.That(cappedW, Is.Not.Null);
                Assert.That(cappedW!.Value, Is.LessThanOrEqualTo(220f));
                Assert.That(cappedRecord.Cut, Is.True);
                Assert.That(cappedRecord.Text, Does.EndWith("…"));
                Assert.That(cappedRecord.Box.X, Is.GreaterThanOrEqualTo(40f));
                Assert.That(cappedRecord.Box.Right, Is.LessThanOrEqualTo(40f + cappedW.Value));
                Assert.That(cappedRecord.Background.IsFlat, Is.True);

                if (tinyW is { } tw)
                {
                    Assert.That(tw, Is.LessThanOrEqualTo(pad + 10f));
                    var tinyRec = texts.Single(t => MathF.Abs(t.Box.Y - 190f) < 24f);
                    Assert.That(tinyRec.Box.Right, Is.LessThanOrEqualTo(40f + tw));
                }

                Assert.That(padExactW, Is.Null);
                Assert.That(zeroW, Is.Null);
                Assert.That(negativeW, Is.Null);
                Assert.That(nanW, Is.Null);

                Assert.That(tabFitW, Is.Not.Null.And.LessThanOrEqualTo(160f));
                Assert.That(tabFitRecord.Cut, Is.False);
                Assert.That(tabCutW, Is.Not.Null.And.LessThanOrEqualTo(100f));
                Assert.That(tabCutRecord.Cut, Is.True);
                Assert.That(tabCutRecord.Box.Right, Is.LessThanOrEqualTo(40f + tabCutW!.Value));
            });
        }

        // ---------------------------------------------------------------- drawn Song Select hero chip row

        private static (RectangleF HeroRect, RectangleF InnerRect, float ChipRowLeft, float ChipY) ComputeHeroGeometry(
            UiSkin skin, bool showPersistentHeader, float width, float height)
        {
            float railRoom = showPersistentHeader ? MenuRail.Width : 0f;
            float margin = skin.Shape.Margin;
            float gap = skin.Shape.Gap;
            float pad = Math.Max(20f, gap * 1.4f);
            var content = new RectangleF(railRoom + margin, margin, width - railRoom - margin * 2f, height - margin * 2f);
            float topHeight = showPersistentHeader ? PreviewScreens.PersistentHeaderHeight : 48f;
            float middleTop = (showPersistentHeader ? 0f : content.Y) + topHeight + gap * 1.5f;
            var layout = skin.Layout("songSelect");
            float leftWidth = (content.Width - gap * 2f) * Math.Clamp(layout.Split, 0.1f, 0.9f);
            var heroRect = new RectangleF(content.X, middleTop, leftWidth, 236f);
            var inner = UiPainter.Inset(heroRect, pad);
            float artWidth = inner.Height * 16f / 9f;
            float tx = inner.X + artWidth + 32f;
            float chipY = inner.Bottom - 34f;
            return (heroRect, inner, tx, chipY);
        }

        private static (SongSelectView View, IReadOnlyList<PreviewChart> Charts) BuildLongMapperView(
            string mapper,
            string language,
            int difficultiesInSet = 3,
            KeymodeKey? keymode = null)
        {
            var baseCharts = UiCapture.BuildVsrgSampleCharts();
            var km = keymode ?? KeymodeKey.Vsrg(4);
            var modified = baseCharts[0] with
            {
                Mapper = mapper,
                Language = language,
                DifficultiesInSet = difficultiesInSet,
                Keymode = km
            };
            var charts = new List<PreviewChart>(baseCharts) { [0] = modified };
            var setCharts = Enumerable.Range(0, difficultiesInSet)
                .Select(i => modified with { Difficulty = $"Difficulty {i + 1}" })
                .ToList();
            var view = MenuRailScenes.Build(charts, MenuRailScenes.FourModes);
            return (view with
            {
                Selected = modified,
                Theme = modified,
                SetCharts = setCharts
            }, charts);
        }

        private static List<UiTextRecord> HeroChipRowTexts(
            IReadOnlyList<UiTextRecord> texts, PreviewChart chart, float chipRowLeft, float heroRight, float chipY)
        {
            // Only hero-unique labels are matched past heroRight+24 (the song list on the right column also draws "4K").
            var heroOnlyExpected = new HashSet<string>(StringComparer.Ordinal)
            {
                Texts.Common.ChartAuthor(chart.Mapper),
                Texts.SongSelect.DifficultyCount(chart.DifficultiesInSet)
            };
            if (!string.IsNullOrEmpty(chart.Language)) heroOnlyExpected.Add(chart.Language);

            return texts
                .Where(t => t.Box.Y >= chipY - 8f
                    && t.Box.Y <= chipY + PreviewScreens.HeroChipHeight + 8f
                    && t.Box.X >= chipRowLeft - 1f
                    && (t.Box.X < heroRight + 24f || heroOnlyExpected.Contains(t.Original ?? t.Text)))
                .OrderBy(t => t.Box.X)
                .ToList();
        }

        [TestCase(ThemeMode.Dark, "Japanese")]
        [TestCase(ThemeMode.Light, "Japanese")]
        [TestCase(ThemeMode.Dark, "")]
        [TestCase(ThemeMode.Light, "")]
        public void HeroChipRowTruncatesLongMapperAndKeepsDifficultiesAndLanguageInsideCardAt1080p(ThemeMode mode, string language)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var (view, charts) = BuildLongMapperView(LongCjkMapper, language, difficultiesInSet: 3);
            var ratingChips = new HashSet<string>(charts.Select(c => PreviewScreens.RatingChip(c.Rating)), StringComparer.Ordinal);
            var (_, theme) = canvas.ThemesFor(mode).First();
            var skin = theme(view.Theme);
            var (heroRect, inner, tx, chipY) = ComputeHeroGeometry(skin, view.ShowPersistentHeader, UiCapture.Width, UiCapture.Height);

            IReadOnlyList<SongSelectHit> hits = Array.Empty<SongSelectHit>();
            var (audit, texts) = canvas.DrawAndRecord($"hero-chip-1080p-{mode}-{(language.Length > 0 ? "lang" : "nolang")}", r =>
                hits = PreviewScreens.SongSelect(r, theme, view, canvas.Images, UiCapture.Width, UiCapture.Height));

            Stage3UiAuditTests.AssertAuditClean(audit, ignoreContrast: f => ratingChips.Contains(f.Text));

            var scoresArea = hits.Single(h => h.Action == SongSelectHit.ScoresAreaAction).Rect;
            Assert.That(scoresArea.Right, Is.EqualTo(heroRect.Right).Within(0.5f), "geometry sanity check");

            var chipTexts = HeroChipRowTexts(texts, view.Selected!, tx, heroRect.Right, chipY);
            string expectedAuthor = Texts.Common.ChartAuthor(LongCjkMapper);
            string expectedCount = Texts.SongSelect.DifficultyCount(3);
            float halfPad = PreviewScreens.HeroChipHeight * 0.45f;

            Assert.Multiple(() =>
            {
                Assert.That(chipTexts.Count, Is.EqualTo(language.Length > 0 ? 4 : 3));

                var keymodeRec = chipTexts[0];
                var mapperRec = chipTexts[1];
                var countRec = chipTexts[2];

                Assert.That(keymodeRec.Text, Is.EqualTo(TextNames.Mode(KeymodeKey.Vsrg(4))));
                Assert.That(keymodeRec.Cut, Is.False);

                Assert.That(mapperRec.Cut, Is.True, "long mapper name should truncate with ellipsis");
                Assert.That(mapperRec.Original, Is.EqualTo(expectedAuthor));
                Assert.That(mapperRec.Text, Does.EndWith("…"));

                Assert.That(countRec.Text, Is.EqualTo(expectedCount));
                Assert.That(countRec.Cut, Is.False, "difficulty count must render intact");

                if (language.Length > 0)
                {
                    var langRec = chipTexts[3];
                    Assert.That(langRec.Text, Is.EqualTo(language));
                    Assert.That(langRec.Cut, Is.False, "language chip must render intact when it fits");
                }

                // Every chip pill (text + horizontal padding) stays strictly inside [tx, inner.Right] without overlap.
                float prevRight = tx - 0.5f;
                foreach (var rec in chipTexts)
                {
                    float pillLeft = rec.Box.X - halfPad;
                    float pillRight = rec.Box.Right + halfPad;
                    Assert.That(pillLeft, Is.GreaterThanOrEqualTo(prevRight), $"chip '{rec.Text}' overlapped previous chip");
                    Assert.That(pillRight, Is.LessThanOrEqualTo(inner.Right + 0.05f), $"chip '{rec.Text}' overflowed inner.Right");
                    prevRight = pillRight;
                }
            });
        }

        [TestCase(ThemeMode.Dark, "Japanese")]
        [TestCase(ThemeMode.Light, "Japanese")]
        [TestCase(ThemeMode.Dark, "")]
        [TestCase(ThemeMode.Light, "")]
        public void HeroChipRowStaysWithinCardAt1280x720DirectAndVirtualViewport(ThemeMode mode, string language)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var (view, charts) = BuildLongMapperView(LongCjkMapper, language, difficultiesInSet: 3);
            var ratingChips = new HashSet<string>(charts.Select(c => PreviewScreens.RatingChip(c.Rating)), StringComparer.Ordinal);
            var (_, theme) = canvas.ThemesFor(mode).First();
            var skin = theme(view.Theme);
            string expectedCount = Texts.SongSelect.DifficultyCount(3);
            float halfPad = PreviewScreens.HeroChipHeight * 0.45f;

            using var target = Stage3UiAuditTests.HeadlessCanvas.ReducedTarget(canvas.Device, 1280, 720);
            using var renderer = new VeldridRenderer(canvas.Device, 1280, 720, target.Framebuffer.OutputDescription);
            using var images = new UiImageCache(renderer.TextureManager);

            // 1. Direct 1280x720 narrow layout (tight hero width): "3 difficulties" stays intact and inside inner.Right.
            var (narrowHero, narrowInner, narrowTx, narrowChipY) = ComputeHeroGeometry(skin, view.ShowPersistentHeader, 1280f, 720f);
            IReadOnlyList<SongSelectHit> narrowHits = Array.Empty<SongSelectHit>();
            var narrowRecorder = new UiTextRecorder();
            narrowRecorder.Begin();
            UiPainter.Audit = narrowRecorder;
            try
            {
                renderer.Begin(target.Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
                narrowHits = PreviewScreens.SongSelect(renderer, theme, view, images, 1280f, 720f);
                renderer.End(present: false);
            }
            finally
            {
                UiPainter.Audit = null;
            }
            var narrowTexts = narrowRecorder.End();
            var narrowScores = narrowHits.Single(h => h.Action == SongSelectHit.ScoresAreaAction).Rect;
            Assert.That(narrowScores.Right, Is.EqualTo(narrowHero.Right).Within(0.5f));

            var narrowChips = HeroChipRowTexts(narrowTexts, view.Selected!, narrowTx, narrowHero.Right, narrowChipY);
            Assert.Multiple(() =>
            {
                Assert.That(narrowChips, Is.Not.Empty);
                var countRec = narrowChips.Single(t => t.Text == expectedCount);
                Assert.That(countRec.Cut, Is.False, "difficulty count must remain intact at 1280x720");

                float prevRight = narrowTx - 0.5f;
                foreach (var rec in narrowChips)
                {
                    float pillLeft = rec.Box.X - halfPad;
                    float pillRight = rec.Box.Right + halfPad;
                    Assert.That(pillLeft, Is.GreaterThanOrEqualTo(prevRight), $"narrow chip '{rec.Text}' overlapped previous chip");
                    Assert.That(pillRight, Is.LessThanOrEqualTo(narrowInner.Right + 0.05f), $"narrow chip '{rec.Text}' overflowed inner.Right");
                    prevRight = pillRight;
                }
            });

            // 2. Production 1280x720 window scaling (virtual 1920x1080 viewport onto a 1280x720 framebuffer).
            var (scaledHero, scaledInner, scaledTx, scaledChipY) = ComputeHeroGeometry(skin, view.ShowPersistentHeader, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight);
            var scaledRecorder = new UiTextRecorder();
            scaledRecorder.Begin();
            UiPainter.Audit = scaledRecorder;
            try
            {
                renderer.Begin(target.Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
                renderer.SetVirtualViewport(SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight);
                PreviewScreens.SongSelect(renderer, theme, view, images, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight);
                renderer.End(present: false);
            }
            finally
            {
                UiPainter.Audit = null;
            }
            var scaledTexts = scaledRecorder.End();
            var scaledAudit = UiAudits.Run($"hero-chip-1280x720-{mode}-{(language.Length > 0 ? "lang" : "nolang")}", scaledTexts, UiAuditRules.Default, scaledRecorder.Unattributed);
            Stage3UiAuditTests.AssertAuditClean(scaledAudit, ignoreContrast: f => ratingChips.Contains(f.Text));

            var scaledChips = HeroChipRowTexts(scaledTexts, view.Selected!, scaledTx, scaledHero.Right, scaledChipY);
            Assert.Multiple(() =>
            {
                Assert.That(scaledChips.Any(t => t.Text == expectedCount && !t.Cut), Is.True);
                foreach (var rec in scaledChips)
                {
                    Assert.That(rec.Box.Right + halfPad, Is.LessThanOrEqualTo(scaledInner.Right + 0.05f),
                        $"scaled 1280x720 chip '{rec.Text}' overflowed inner.Right");
                }
            });
        }

        [TestCase(ThemeMode.Dark)]
        [TestCase(ThemeMode.Light)]
        public void HeroChipRowOmitsOverlongLanguageAndNeverOverflowsInTypingOrNarrowSplit(ThemeMode mode)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var (_, baseTheme) = canvas.ThemesFor(mode).First();
            string expectedCount = Texts.SongSelect.DifficultyCount(3);
            float halfPad = PreviewScreens.HeroChipHeight * 0.45f;

            // 1. Extreme language string at 1920x1080: language is omitted so mapper and count stay clean inside inner.Right.
            var (extremeView, extremeCharts) = BuildLongMapperView(LongCjkMapper + " / extra collaborator credit", ExtremeLanguage, difficultiesInSet: 3);
            var ratingChips = new HashSet<string>(extremeCharts.Select(c => PreviewScreens.RatingChip(c.Rating)), StringComparer.Ordinal);
            var skin = baseTheme(extremeView.Theme);
            var (extremeHero, inner, tx, chipY) = ComputeHeroGeometry(skin, extremeView.ShowPersistentHeader, UiCapture.Width, UiCapture.Height);

            var (audit, texts) = canvas.DrawAndRecord($"hero-chip-extreme-lang-{mode}", r =>
                PreviewScreens.SongSelect(r, baseTheme, extremeView, canvas.Images, UiCapture.Width, UiCapture.Height));

            Stage3UiAuditTests.AssertAuditClean(audit, ignoreContrast: f => ratingChips.Contains(f.Text));

            var extremeChips = HeroChipRowTexts(texts, extremeView.Selected!, tx, extremeHero.Right, chipY);
            Assert.Multiple(() =>
            {
                Assert.That(extremeChips.Any(t => t.Text == ExtremeLanguage || t.Original == ExtremeLanguage), Is.False,
                    "overlong language should be omitted rather than crushing mapper or overflowing");
                Assert.That(extremeChips.Any(t => t.Text == expectedCount && !t.Cut), Is.True);
                Assert.That(extremeChips.Any(t => t.Cut && t.Text.EndsWith("…", StringComparison.Ordinal)), Is.True);
                foreach (var rec in extremeChips)
                    Assert.That(rec.Box.Right + halfPad, Is.LessThanOrEqualTo(inner.Right + 0.05f));
            });

            // 2. RhythmTyper mode (no keymode chip) at narrow 1280x720 with split 0.42: mapper truncates, count intact, zero overflow.
            var (typingView, _) = BuildLongMapperView(LongCjkMapper, "Japanese", difficultiesInSet: 3, keymode: KeymodeKey.Typing);
            Func<PreviewChart, UiSkin> narrowSplitTheme = chart =>
            {
                var s = baseTheme(chart);
                var layout = s.Layout("songSelect").Clone();
                layout.Split = 0.42f;
                s.Layouts = new Dictionary<string, ScreenLayout>(s.Layouts) { ["songSelect"] = layout };
                return s;
            };
            var narrowSkin = narrowSplitTheme(typingView.Theme);
            var (narrowSplitHero, narrowInner, narrowTx, narrowChipY) = ComputeHeroGeometry(narrowSkin, typingView.ShowPersistentHeader, 1280f, 720f);

            using var target = Stage3UiAuditTests.HeadlessCanvas.ReducedTarget(canvas.Device, 1280, 720);
            using var renderer = new VeldridRenderer(canvas.Device, 1280, 720, target.Framebuffer.OutputDescription);
            using var images = new UiImageCache(renderer.TextureManager);

            var recorder = new UiTextRecorder();
            recorder.Begin();
            UiPainter.Audit = recorder;
            try
            {
                renderer.Begin(target.Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
                PreviewScreens.SongSelect(renderer, narrowSplitTheme, typingView, images, 1280f, 720f);
                renderer.End(present: false);
            }
            finally
            {
                UiPainter.Audit = null;
            }
            var narrowTexts = recorder.End();
            var narrowChips = HeroChipRowTexts(narrowTexts, typingView.Selected!, narrowTx, narrowSplitHero.Right, narrowChipY);
            foreach (var rec in narrowChips)
            {
                Assert.That(rec.Box.X, Is.GreaterThanOrEqualTo(narrowTx - 0.5f));
                Assert.That(rec.Box.Right, Is.LessThanOrEqualTo(narrowInner.Right + 0.05f),
                    $"narrow-split chip '{rec.Text}' overflowed inner.Right");
            }
        }
    }
}
