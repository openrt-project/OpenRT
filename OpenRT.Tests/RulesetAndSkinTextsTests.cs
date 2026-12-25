using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Tests.Localization;
using OpenRT.UI;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// The screens of rulesets and skins choose their words as they are drawn, those for loaded data too: the shipped names,
    /// the rows of the editors and the channels of the colour picker.
    /// </summary>
    [TestFixture]
    public class RulesetAndSkinTextsTests
    {
        private string root = "";
        private RulesetLibrary library = null!;
        private Stage3UiAuditTests.HeadlessCanvas? canvas;
        private Func<PreviewChart, UiSkin> theme = null!;
        private PreviewChart chart = null!;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-ruleset-texts-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            library = new RulesetLibrary(Path.Combine(root, "Rulesets"));
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            chart = UiCapture.BuildVsrgSampleCharts()[0];
        }

        [TearDown]
        public void TearDown()
        {
            canvas?.Dispose();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private List<string> Drawn(Action<Graphics.VeldridRenderer> draw) =>
            canvas!.DrawAndRecord("ruleset-and-skin-words", draw).Texts.Select(t => t.Text).ToList();

        private static IDisposable Words(TextFolder folder, string screen, string content)
        {
            folder.Write("en", screen, content);
            return TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }));
        }

        [Test]
        public void TheRulesetListAsksForItsWordsAsItIsDrawn()
        {
            var screen = new RulesetManagerScreen(
                new RulesetManagerEnvironment(
                    library,
                    () => GameMode.Vsrg,
                    _ => RulesetLibrary.IdVsrgRhythmJudge,
                    (_, _) => { },
                    () => false,
                    (_, _) => { },
                    _ => { },
                    _ => { },
                    (_, _) => { }),
                () => { });
            screen.Open();
            Assert.That(screen.SelectById(RulesetLibrary.IdVsrgRhythmJudge), Is.True);
            Assert.That(screen.RequestImport(), Is.False, "no file window, so the list says so");
            List<string> Draw() => Drawn(r => screen.Draw(r, theme, canvas!.Images, chart));
            Assert.That(Draw(), Has.Member(Texts.Rulesets.ScreenTitle()).And.Member(Texts.Rulesets.NameRhythmJudgeLanes(Texts.Common.RhythmJudgeLevel(7))));

            using var folder = new TextFolder();
            folder.Write("en", "common", "common-rhythm-judge-level = Stage { $level }\n");
            using var used = Words(folder, "rulesets",
                "rulesets-screen-title = Rules\nrulesets-name-rhythm-judge-lanes = Beat { $level }\nrulesets-file-window-missing = No window\n");
            folder.Write("en", "common", "common-leave-screen = Away\ncommon-rhythm-judge-level = Stage { $level }\n");
            using var shared = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }, FluentFiles.ReadBuiltIn()));

            // The button that leaves the screen is drawn by the bar at the top, which every such screen shares.
            var shown = Draw();
            Assert.That(shown, Has.Member("Rules").And.Member("Beat Stage 7").And.Member("No window").And.Member("Away"));
            Assert.That(shown, Has.None.EqualTo("Back"), "the button and the key hint both leave");
            Assert.That(screen.NoticeText, Is.EqualTo("No window"));
        }

        [Test]
        public void TheComparisonAsksForItsWordsAsItIsDrawn()
        {
            var screen = new RulesetCompareScreen(library, () => { });
            screen.Open(RulesetLibrary.IdVsrgRhythmJudge, RulesetLibrary.IdVsrgContinuousJ4);
            List<string> Draw() => Drawn(r => screen.Draw(r, theme, canvas!.Images, chart));
            Assert.That(Draw(), Has.Member(Texts.Rulesets.MinesLabel()).And.Member(Texts.Rulesets.NameRhythmJudgeLanes(Texts.Common.RhythmJudgeLevel(7))));

            using var folder = new TextFolder();
            folder.Write("en", "common", "common-rhythm-judge-level = Stage { $level }\n");
            using var used = Words(folder, "rulesets",
                "rulesets-mines-label = Bombs\nrulesets-name-rhythm-judge-lanes = Beat { $level }\nrulesets-mines-on-summary = Live { $ms }\n");

            Assert.That(Draw(), Has.Member("Bombs").And.Member("Beat Stage 7").And.Member("Live 90"));
        }

        // The chart of the comparison names both rulesets again, above its curves.
        [Test]
        public void TheCurveLegendNamesShippedRulesetsInTheWordsInUse()
        {
            using var folder = new TextFolder();
            folder.Write("en", "common", "common-rhythm-judge-level = Stage { $level }\ncommon-judge-level = Step { $level }\n");
            using var used = Words(folder, "rulesets", "rulesets-name-rhythm-judge-lanes = Beat { $level }\nrulesets-name-etterna = Judge { $level }\n");

            var shown = Drawn(r => RulesetEditorView.DrawAccuracyCurvePlot(
                new UiPainter(r, theme(chart), canvas!.Images), new RectangleF(100f, 100f, 1200f, 600f),
                CustomRulesetPresets.RhythmJudge(7, GameMode.Vsrg), CustomRulesetPresets.VsrgContinuous(4), Colour4.White, Colour4.White));

            Assert.That(shown, Has.Member("Beat Stage 7").And.Member("Judge Step 4"));
        }

        [Test]
        public void TheRulesetEditorMakesItsRowsAgainInTheWordsInUse()
        {
            var screen = new RulesetEditorScreen(new RulesetEditorEnvironment(library), () => { });
            Assert.That(screen.OpenCloneOf(RulesetLibrary.IdVsrgTimedOd9, "Own rules"), Is.Not.Null);
            List<string> Draw() => Drawn(r => screen.Draw(r, theme, canvas!.Images, chart));
            Assert.That(Draw(), Has.Member(Texts.Rulesets.RulesetName()).And.Member(Texts.Rulesets.SummarySection()));
            screen.HandleKey(Key.Down, ModifierKeys.None);
            Assert.That(screen.FocusedControl, Is.EqualTo(Texts.Rulesets.ShortBadge()));

            using var folder = new TextFolder();
            using var used = Words(folder, "rulesets",
                "rulesets-ruleset-name = Title\nrulesets-summary-section = Start\nrulesets-short-badge = Tag\n");

            Assert.That(Draw(), Has.Member("Title").And.Member("Start").And.Member("Tag"));
            Assert.That(screen.FocusedControl, Is.EqualTo("Tag"), "the focus follows its row to the row's new words");
        }

        // Ending the edit makes the rows again, in the new words, whether a frame or a key ends it.
        [TestCase(false)]
        [TestCase(true)]
        public void TheRulesetEditorKeepsTheFocusOfAnOpenFieldWhenTheWordsChange(bool keyEndsTheEdit)
        {
            var screen = new RulesetEditorScreen(new RulesetEditorEnvironment(library), () => { });
            Assert.That(screen.OpenCloneOf(RulesetLibrary.IdVsrgTimedOd9, "Own rules"), Is.Not.Null);
            List<string> Draw() => Drawn(r => screen.Draw(r, theme, canvas!.Images, chart));
            Draw();
            screen.HandleKey(Key.Down, ModifierKeys.None);
            screen.HandleText('x');
            Assert.That(screen.IsEditingField, Is.True);

            using var folder = new TextFolder();
            using var used = Words(folder, "rulesets", "rulesets-short-badge = Tag\n");
            if (keyEndsTheEdit) screen.HandleKey(Key.Enter, ModifierKeys.None);
            else Draw();

            Assert.That(screen.IsEditingField, Is.False);
            Assert.That(screen.GetWorkingClone()!.Abbreviation, Is.EqualTo("X"));
            Assert.That(screen.FocusedControl, Is.EqualTo("Tag"));
        }

        [Test]
        public void TheSkinEditorMakesItsRowsAgainInTheWordsInUse()
        {
            var skins = new SkinManager(Path.Combine(root, "Skins"));
            using var screen = new SkinEditorScreen(
                new SkinEditorEnvironment(skins, Path.Combine(root, "Exports"), () => false, (_, _) => { }), () => { });
            Assert.That(screen.Open(), Is.True);
            List<string> Draw() => Drawn(r => screen.Draw(r, theme, canvas!.Images, chart));
            Assert.That(Draw(), Has.Member(Texts.Skins.KeyColour()).And.Member(Texts.Skins.KeysPage()));
            Assert.That(screen.EditNumber(Texts.Skins.BorderThickness()), Is.True);
            screen.HandleText('7');

            using var folder = new TextFolder();
            using var used = Words(folder, "skins",
                "skins-key-colour = Tint\nskins-keys-page = Caps\nskins-own-name-typing = Mine\nskins-border-thickness = Edge\n");

            Assert.That(Draw(), Has.Member("Tint").And.Member("Caps").And.Member("Mine"));
            Assert.That(screen.SettingsOf("Caps").Select(row => row.Label), Has.Member("Tint"));
            Assert.That(screen.IsEditingNumber, Is.False);
            Assert.That(skins.CurrentSkin.Value.Colors.KeyBorderThickness, Is.EqualTo(7f));
            Assert.That(screen.FocusedControl, Is.EqualTo("Edge"), "the focus follows its row to the row's new words");
        }

        // A player's own skin that carries a shipped name stands in the list in place of the shipped one, under its own name.
        [TestCase(SkinManager.ClassicSkinName)]
        [TestCase(SkinManager.DefaultVsrgSkinName)]
        public void APlayersSkinKeepsAShippedName(string name)
        {
            string skins = Path.Combine(root, "Skins");
            using var folder = new TextFolder();
            using var used = Words(folder, "skins", "skins-shipped-name-second = Second\nskins-shipped-name-lanes = Lanes\n");
            Assert.That(ShippedNames.SkinName(new SkinManager(skins), name), Is.Not.EqualTo(name));

            string own = Directory.CreateDirectory(Path.Combine(skins, "own")).FullName;
            File.WriteAllText(Path.Combine(own, "skin.json"), $"{{\"name\":\"{name}\"}}");

            Assert.That(ShippedNames.SkinName(new SkinManager(skins), name), Is.EqualTo(name));
        }

        [Test]
        public void ACopyIsStoredUnderTheWordsInUse()
        {
            var screen = new RulesetManagerScreen(
                new RulesetManagerEnvironment(
                    library,
                    () => GameMode.Vsrg,
                    _ => RulesetLibrary.IdVsrgRhythmJudge,
                    (_, _) => { },
                    () => false,
                    (_, _) => { },
                    _ => { },
                    _ => { },
                    (_, _) => { }),
                () => { });
            screen.Open();
            Assert.That(screen.SelectById(RulesetLibrary.IdVsrgContinuousJ4), Is.True);
            var editor = new RulesetEditorScreen(new RulesetEditorEnvironment(library), () => { });

            using var folder = new TextFolder();
            folder.Write("en", "common", "common-etterna-scoring-summary = Timing by judge\ncommon-judge-level = Step { $level }\n");
            using var used = Words(folder, "rulesets",
                "rulesets-name-etterna = Judge { $level }\nrulesets-copied-name = Twin of { $name }\n"
                + "rulesets-copied-unnamed-tier = Nameless twin\n");

            var copy = screen.CloneSelected();
            Assert.That(copy, Is.Not.Null);
            Assert.That(copy!.Definition.Name, Is.EqualTo(Texts.Rulesets.CopiedName(Texts.Rulesets.NameEtterna(Texts.Common.JudgeLevel(4)))));
            Assert.That(copy.Definition.Description, Is.EqualTo(Texts.Common.EtternaScoringSummary()), "as the name is");

            var second = editor.OpenCloneOf(RulesetLibrary.IdVsrgContinuousJ4);
            Assert.That(second!.Definition.Description, Is.EqualTo(Texts.Common.EtternaScoringSummary()));

            string tier = editor.GetWorkingClone()!.Judgements[0].Name;
            Assert.That(editor.DuplicateSelectedTier(), Is.True);
            Assert.That(editor.GetWorkingClone()!.Judgements[1].Name, Is.EqualTo(Texts.Rulesets.CopiedName(tier)));

            editor.SetTierName(1, "");
            Assert.That(editor.DuplicateSelectedTier(), Is.True);
            Assert.That(editor.GetWorkingClone()!.Judgements[2].Name, Is.EqualTo(Texts.Rulesets.CopiedUnnamedTier()));
        }

        [Test]
        public void TheColourPickerHoldsNoWords()
        {
            var picker = ColourPickerTestKit.Open();
            var snapshot = picker.Snapshot;

            using var folder = new TextFolder();
            using var used = Words(folder, "common", "common-channel-red = Warm\ncommon-colour-model-rgb = Light\n");

            Assert.That((snapshot.Labels[0], snapshot.ModeName), Is.EqualTo(("Warm", "Light")));
        }
    }
}
