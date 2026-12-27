using System;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Framework.Bindables;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    /// <summary>The ruleset editor is drawn on one thread while another one changes the ruleset.</summary>
    [TestFixture]
    public class RulesetEditorDrawingTests
    {
        private static readonly (string Name, Action<RulesetEditorScreen> Do)[] Removals =
        {
            ("grades", e => { while (e.GetWorkingClone()!.Grades.Count > 0) e.DeleteSelectedGrade(); }),
            ("lamps", e => { while (e.GetWorkingClone()!.Lamps.Count > 0) e.DeleteSelectedLamp(); })
        };

        [OneTimeSetUp]
        public void OneTimeSetUp() => UiCapture.EnsureVulkanLoader();

        [TestCase(0)]
        [TestCase(1)]
        public void TheLastEntryCanGoWhileAFrameIsDrawn(int removal)
        {
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            string root = Path.Combine(Path.GetTempPath(), "openrt-ruleset-draw-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var editor = new RulesetEditorScreen(new RulesetEditorEnvironment(
                    new RulesetLibrary(root), new Bindable<ColourPickerMode>(ColourPickerMode.Rgb)), () => { });
                editor.OpenCloneOf(RulesetLibrary.IdVsrgContinuousJ4, "Own");
                editor.SelectSpoke(RulesetEditorSpoke.GradesAndLamps);
                var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Light });
                var (name, remove) = Removals[removal];
                bool removed = false;

                // A frame asks for its theme once it has taken what it draws and before it draws the first row. The removal
                // comes from another thread and is waited for, so a lock held over the drawing would end the test as well.
                void Frame() => canvas.DrawAndRecord("ruleset-editor", renderer => editor.Draw(renderer, song =>
                {
                    if (!removed)
                    {
                        removed = true;
                        HangGuard.Wait($"the {name} to go during a frame", Task.Run(() => remove(editor)));
                    }
                    return theme(song);
                }, canvas.Images, UiCapture.BuildVsrgSampleCharts()[0]));

                Assert.DoesNotThrow(Frame);
                Assert.That(removed, Is.True);
                var hits = ScreenRig.Drawn<RulesetEditorHits>(editor, "Hits");
                Assert.That((hits.GradeChips.Count, hits.LampChips.Count), Is.Not.EqualTo((0, 0)), "that frame shows what it had taken");

                Assert.DoesNotThrow(Frame);
                hits = ScreenRig.Drawn<RulesetEditorHits>(editor, "Hits");
                Assert.That(removal == 0 ? hits.GradeChips.Count : hits.LampChips.Count, Is.EqualTo(0), "the next frame shows it gone");
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
