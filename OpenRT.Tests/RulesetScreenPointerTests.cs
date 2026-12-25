using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// The buttons of the Rulesets, Compare and editor screens under the mouse: a press in window coordinates goes through the
    /// input stack and the game's own window-to-canvas mapping onto a drawn frame, and does what the button's key does.
    /// </summary>
    [TestFixture]
    public class RulesetScreenPointerTests
    {
        private const string Own = "Mine";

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

        /// <summary>The three screens over a library of their own, as the game layers them.</summary>
        private sealed class Screens : IDisposable
        {
            private readonly string root = Path.Combine(Path.GetTempPath(), "openrt-ruleset-pointer-" + Guid.NewGuid().ToString("N"));
            private readonly Game game;
            private readonly Vector2 window;
            private double time;

            public readonly RulesetLibrary Library;
            public readonly RulesetManagerScreen Manager;
            public readonly RulesetCompareScreen Compare;
            public readonly RulesetEditorScreen Editor;
            public readonly InputStack Stack;
            public readonly string OwnId;
            private readonly List<string> calls = new();

            public Screens(Vector2 window)
            {
                this.window = window;
                Directory.CreateDirectory(root);
                Library = new RulesetLibrary(root);
                OwnId = Library.Clone(RulesetLibrary.IdVsrgContinuousJ4, Own).Id;
                string active = RulesetLibrary.IdVsrgContinuousJ4;
                Manager = new RulesetManagerScreen(new RulesetManagerEnvironment(
                    Library,
                    () => GameMode.Vsrg,
                    _ => active,
                    (mode, id) => { active = id; calls.Add($"active {mode} {id}"); },
                    () => true,
                    (_, _) => calls.Add("pick a file"),
                    _ => calls.Add("open folder"),
                    entry => calls.Add($"edit {entry.Definition.Name}"),
                    (left, right) => calls.Add($"compare {left.Id} {right?.Id}")), () => calls.Add("close manager"));
                Compare = new RulesetCompareScreen(Library, () => calls.Add("close compare"));
                Editor = new RulesetEditorScreen(
                    new RulesetEditorEnvironment(Library, new SkinManager(Path.Combine(root, "Skins")).ColourPickerMode),
                    () => calls.Add("close editor"));

                game = new Game(new StorageLocation(root, StorageKind.Temporary));
                Func<(int Width, int Height)> size = () => ((int)window.X, (int)window.Y);
                typeof(Game).GetField("canvasWindowSize", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(game, size);
                var hostType = typeof(Game).GetNestedType("InputHost", BindingFlags.NonPublic)!;
                var host = (IGameInputHost)Activator.CreateInstance(hostType, game)!;
                Stack = new InputStack(new RootShortcutsLayer(host));
                RulesetInputLayers.PushAll(Stack, host, Manager, Compare, Editor);
            }

            public void Dispose()
            {
                game.Dispose();
                Directory.Delete(root, recursive: true);
            }

            public void Key(Key key, ModifierKeys modifiers = ModifierKeys.None) =>
                Stack.KeyDown(new TimestampedKeyEvent(key, true, modifiers, time += 100.0));

            /// <summary>Tabs the focus to <paramref name="control"/> of the screen on top and presses Enter.</summary>
            public void Activate(string control, Func<string?> focused)
            {
                for (int i = 0; i < 40 && focused() != control; i++) Key(Veldrid.Key.Tab);
                Assert.That(focused(), Is.EqualTo(control));
                Key(Veldrid.Key.Enter);
            }

            public void Draw()
            {
                var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Light });
                var chart = UiCapture.BuildVsrgSampleCharts()[0];
                canvas.DrawAndRecord("ruleset-pointer", r =>
                {
                    Manager.Draw(r, theme, canvas.Images, chart);
                    Compare.Draw(r, theme, canvas.Images, chart);
                    Editor.Draw(r, theme, canvas.Images, chart);
                });
            }

            /// <summary>Presses the middle of <paramref name="rect"/>, a rectangle of the drawn frame's canvas, in the window.</summary>
            public void Press(RectangleF rect)
            {
                Assert.That(rect.Width, Is.GreaterThan(0f), "the button is drawn");
                var (scale, offsetX, offsetY) = VeldridRenderer.Letterbox((int)window.X, (int)window.Y, 1920f, 1080f);
                var middle = new Vector2(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);
                Stack.PointerDown((middle + new Vector2(offsetX, offsetY)) * scale, time += 100.0);
            }

            private static T Hits<T>(object screen)
            {
                object frame = screen.GetType().GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(screen)!;
                return (T)frame.GetType().GetProperty("Hits")!.GetValue(frame)!;
            }

            public RulesetManagerHits ManagerHits => Hits<RulesetManagerHits>(Manager);
            public RulesetCompareHits CompareHits => Hits<RulesetCompareHits>(Compare);
            public RulesetEditorHits EditorHits => Hits<RulesetEditorHits>(Editor);

            /// <summary>Everything a button of the three screens can change.</summary>
            public string State => string.Join(" | ",
                $"manager open {Manager.IsOpen}, dialog {Manager.HasDialog}, {Manager.ModeFilter}, on {Manager.SelectedEntry?.Id}",
                $"compare open {Compare.IsOpen}, {Compare.LeftEntry?.Id} against {Compare.RightEntry?.Id}, list {Compare.HasOpenDropdown}",
                $"editor open {Editor.IsOpen}, dialog {Editor.HasDialog}, unsaved {Editor.IsDirty}, tab {Editor.Spoke}",
                $"rulesets {string.Join(",", Library.ListAll().Select(e => e.Definition.Name))}",
                $"pinned {string.Join(",", Library.PinnedIds.OrderBy(id => id, StringComparer.Ordinal))}",
                $"asked for {string.Join(",", calls)}");
        }

        /// <summary>A button: how to get to it, the keys that do what it does, and where the frame drew it.</summary>
        public sealed class Button
        {
            private readonly string name;
            internal readonly Action<object> Arrange;
            internal readonly Action<object> Keys;
            internal readonly Func<object, RectangleF> Rect;
            // Keys that follow the key and the press alike, to tell apart two results that look the same until then.
            internal readonly Action<object>? Then;

            internal Button(string name, Action<object> arrange, Action<object> keys, Func<object, RectangleF> rect, Action<object>? then) =>
                (this.name, Arrange, Keys, Rect, Then) = (name, arrange, keys, rect, then);

            public override string ToString() => name;
        }

        private static Button Of(
            string name, Action<Screens> arrange, Action<Screens> keys, Func<Screens, RectangleF> rect, Action<Screens>? then = null) =>
            new(name, s => arrange((Screens)s), s => keys((Screens)s), s => rect((Screens)s), then == null ? null : s => then((Screens)s));

        private static IEnumerable<Button> Buttons()
        {
            // The manager, opened on a built-in row that is not the active one.
            static void Manager(Screens s)
            {
                s.Manager.Open(RulesetModeFilter.All);
                Assert.That(s.Manager.SelectById(RulesetLibrary.IdVsrgContinuousJ5), Is.True);
            }
            static void ManagerOnOwn(Screens s)
            {
                Manager(s);
                Assert.That(s.Manager.SelectById(s.OwnId), Is.True);
            }
            static void Deleting(Screens s)
            {
                ManagerOnOwn(s);
                Assert.That(s.Manager.RequestDeleteSelected(), Is.True);
            }
            static void ManagerStop(Screens s, string control) => s.Activate(control, () => s.Manager.FocusedControl);
            static int Row(Screens s) => s.Manager.VisibleEntries.ToList().FindIndex(e => e.Id == s.Manager.SelectedEntry!.Id);

            yield return Of("Rulesets: Back", Manager, s => s.Key(Key.Escape), s => s.ManagerHits.Back);
            yield return Of("Rulesets: Import", Manager, s => ManagerStop(s, "@import"), s => s.ManagerHits.Actions[0]);
            yield return Of("Rulesets: Open folder", Manager, s => ManagerStop(s, "@folder"), s => s.ManagerHits.Actions[1]);
            yield return Of("Rulesets: Compare at the top", Manager, s => ManagerStop(s, "@top-compare"), s => s.ManagerHits.Actions[2]);
            yield return Of("Rulesets: pin", Manager, s => s.Key(Key.P), s => s.ManagerHits.PinButtons[Row(s)]);
            yield return Of("Rulesets: Set active", Manager, s => s.Key(Key.Enter), s => s.ManagerHits.SelectButton);
            yield return Of("Rulesets: Clone to edit", Manager, s => s.Key(Key.E), s => s.ManagerHits.EditOrCloneButton);
            yield return Of("Rulesets: Clone", Manager, s => ManagerStop(s, "@clone"), s => s.ManagerHits.CloneButton);
            yield return Of("Rulesets: Compare", Manager, s => s.Key(Key.C), s => s.ManagerHits.CompareButton);
            yield return Of("Rulesets: Delete", ManagerOnOwn, s => s.Key(Key.Delete), s => s.ManagerHits.DeleteButton);
            yield return Of("Rulesets: a filter tab", Manager, s => s.Key(Key.Tab, ModifierKeys.Control), s => s.ManagerHits.FilterTabs[1]);
            yield return Of("Rulesets: a row of the list", Manager, s => s.Key(Key.Down), s => s.ManagerHits.EntryRows[Row(s) + 1]);
            yield return Of("Rulesets: keep it", Deleting, s => s.Key(Key.Enter), s => s.ManagerHits.DialogButtons[0]);
            yield return Of("Rulesets: confirm Delete", Deleting, s => { s.Key(Key.Tab); s.Key(Key.Enter); }, s => s.ManagerHits.DialogButtons[1]);

            static void ManagerOnRhythmJudge(Screens s)
            {
                Manager(s);
                Assert.That(s.Manager.SelectById(RulesetLibrary.IdVsrgRhythmJudge), Is.True);
            }
            yield return Of("Rulesets: a Rhythm Judge level", ManagerOnRhythmJudge, s => s.Key(Key.Right), s => s.ManagerHits.LevelChips[7].Rect, then: s => s.Key(Key.Enter));
            yield return Of("Rulesets: Set Rhythm Judge active", ManagerOnRhythmJudge, s => s.Key(Key.Enter), s => s.ManagerHits.SelectButton);

            static void Comparing(Screens s) => s.Compare.Open(RulesetLibrary.IdVsrgContinuousJ4, RulesetLibrary.IdVsrgTimedOd9);
            // The compare screen's focus starts on the left picker, and Tab moves it to the right one.
            static void OpenLeft(Screens s) => s.Key(Key.Enter);
            static void OpenRight(Screens s)
            {
                s.Key(Key.Tab);
                s.Key(Key.Enter);
            }
            static void PickNext(Screens s)
            {
                s.Key(Key.Down);
                s.Key(Key.Enter);
            }
            static void ComparingWithTheListOpen(Screens s)
            {
                Comparing(s);
                OpenLeft(s);
            }
            // The option after the one the left picker shows.
            static RectangleF NextOption(Screens s)
            {
                int shown = s.Library.ListAll().ToList().FindIndex(e => e.Id == s.Compare.LeftEntry!.Id);
                return s.CompareHits.DropdownOptions.Single(o => o.Index == shown + 1).Rect;
            }

            yield return Of("Compare: Back", Comparing, s => s.Key(Key.Escape), s => s.CompareHits.Back);
            yield return Of("Compare: Swap", Comparing, s => s.Key(Key.S), s => s.CompareHits.Swap);
            yield return Of("Compare: left picker", Comparing, OpenLeft, s => s.CompareHits.LeftDropdown, then: PickNext);
            yield return Of("Compare: right picker", Comparing, OpenRight, s => s.CompareHits.RightDropdown, then: PickNext);
            yield return Of("Compare: an option of the list", ComparingWithTheListOpen, PickNext, NextOption);

            static void Editing(Screens s) => Assert.That(s.Editor.Open(s.OwnId), Is.True);
            static void Changed(Screens s)
            {
                Editing(s);
                s.Editor.SetName("Renamed");
            }
            static void Leaving(Screens s)
            {
                Changed(s);
                s.Key(Key.Escape);
                Assert.That(s.Editor.HasDialog, Is.True);
            }
            static void EditorStop(Screens s, string control) => s.Activate(control, () => s.Editor.FocusedControl);

            yield return Of("Editor: a tab", Editing, s => s.Key(Key.Tab, ModifierKeys.Control), s => s.EditorHits.Tabs[1]);
            yield return Of("Editor: Back", Editing, s => s.Key(Key.Escape), s => s.EditorHits.Back);
            yield return Of("Editor: Back with changes", Changed, s => s.Key(Key.Escape), s => s.EditorHits.Back);
            yield return Of("Editor: Revert", Changed, s => EditorStop(s, "@revert"), s => s.EditorHits.Revert);
            yield return Of("Editor: Save", Changed, s => s.Key(Key.S, ModifierKeys.Control), s => s.EditorHits.Save);
            yield return Of("Editor: keep editing", Leaving, s => s.Key(Key.Enter), s => s.EditorHits.DialogButtons[0]);
            yield return Of("Editor: discard", Leaving, s => { s.Key(Key.Tab); s.Key(Key.Enter); }, s => s.EditorHits.DialogButtons[1]);
        }

        // A window of the canvas's own shape, and one with bars above and below it.
        [Test]
        public void AButtonDoesWhatItsKeyDoes(
            [ValueSource(nameof(Buttons))] Button button,
            [Values("1920x1080", "1600x1200")] string size)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var parts = size.Split('x');
            var window = new Vector2(int.Parse(parts[0]), int.Parse(parts[1]));

            string byKey;
            using (var keyboard = new Screens(window))
            {
                button.Arrange(keyboard);
                keyboard.Draw();
                string untouched = keyboard.State;
                button.Keys(keyboard);
                button.Then?.Invoke(keyboard);
                byKey = keyboard.State;
                Assert.That(byKey, Is.Not.EqualTo(untouched), "the key does something to compare with");
            }

            using var mouse = new Screens(window);
            button.Arrange(mouse);
            mouse.Draw();
            mouse.Press(button.Rect(mouse));
            button.Then?.Invoke(mouse);

            Assert.That(mouse.State, Is.EqualTo(byKey));
        }
    }
}
