using System;
using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;
using OpenRT.Input;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The input stack's routing rules, against layers that only record what reached them.</summary>
    [TestFixture]
    public class InputStackTests
    {
        private sealed class FakeLayer : InputLayer
        {
            private readonly List<string> log;
            private readonly string name;

            public FakeLayer(string name, List<string> log)
            {
                this.name = name;
                this.log = log;
            }

            public bool Open { get; set; } = true;
            public bool Modal { get; set; }
            public bool Closable { get; set; }
            public bool Dismisses { get; set; }

            /// <summary>The panel as x, y, width, height; null when the layer has none.</summary>
            public (float X, float Y, float Width, float Height)? Panel { get; set; }

            /// <summary>Keys this layer uses; every other key passes.</summary>
            public HashSet<Key> UsedKeys { get; } = new();

            public bool UsesKeyUp { get; set; }

            /// <summary>Runs while the layer handles a key press, to change the stack mid-walk.</summary>
            public Action? OnKeyDown { get; set; }

            public bool UsesPointer { get; set; }
            public bool UsesWheel { get; set; }
            public bool UsesText { get; set; }

            public override bool IsOpen => Open;
            public override bool IsModal => Modal;
            public override bool IsClosable => Closable;
            public override bool LightDismiss => Dismisses;

            public override bool Contains(Vector2 point) =>
                Panel is { } p && point.X >= p.X && point.X < p.X + p.Width && point.Y >= p.Y && point.Y < p.Y + p.Height;

            public override void Close()
            {
                log.Add($"{name}:close");
                Open = false;
            }

            public override bool HandleKeyDown(in TimestampedKeyEvent e)
            {
                log.Add($"{name}:down:{e.Key}");
                OnKeyDown?.Invoke();
                return UsedKeys.Contains(e.Key);
            }

            public override bool HandleKeyUp(in TimestampedKeyEvent e)
            {
                log.Add($"{name}:up:{e.Key}");
                return UsesKeyUp;
            }

            public override bool HandleText(char character)
            {
                log.Add($"{name}:text:{character}");
                return UsesText;
            }

            public override bool HandlePointerDown(Vector2 point, double timestampMs)
            {
                log.Add($"{name}:press");
                return UsesPointer;
            }

            public override bool HandlePointerMove(Vector2 point, double timestampMs)
            {
                log.Add($"{name}:move");
                return UsesPointer;
            }

            public override void HandlePointerUp(Vector2 point, double timestampMs) => log.Add($"{name}:release");

            public bool UsesSecondaryPress { get; set; }

            public override bool HandleSecondaryPointerDown(Vector2 point, double timestampMs)
            {
                log.Add($"{name}:secondary");
                return UsesSecondaryPress;
            }

            public override bool HandleWheel(float notches, Vector2 point)
            {
                log.Add($"{name}:wheel");
                return UsesWheel;
            }

            public bool UsesRootWheel { get; set; }

            /// <summary>Whether a root wheel turn is written to the log; the layers' own wheel tests leave it out.</summary>
            public bool RecordsRootWheel { get; set; }

            public override bool HandleRootWheel(float notches, Vector2 point, ModifierKeys modifiers, double timestampMs)
            {
                if (RecordsRootWheel) log.Add($"{name}:rootwheel:{notches}:{modifiers}:{timestampMs}");
                return UsesRootWheel;
            }
        }

        private List<string> log = null!;
        private FakeLayer root = null!;
        private InputStack stack = null!;

        [SetUp]
        public void SetUp()
        {
            log = new List<string>();
            root = new FakeLayer("root", log);
            stack = new InputStack(root);
        }

        private FakeLayer Push(string name)
        {
            var layer = new FakeLayer(name, log);
            stack.Push(layer);
            return layer;
        }

        private static TimestampedKeyEvent Down(Key key, ModifierKeys modifiers = ModifierKeys.None, bool repeat = false) =>
            new(key, true, modifiers, 0.0, repeat);

        private static TimestampedKeyEvent Up(Key key) => new(key, false, ModifierKeys.None, 0.0);

        [Test]
        public void TheRootSeesEveryKeyPressBeforeTheLayers()
        {
            var screen = Push("screen");
            screen.UsedKeys.Add(Key.F12);
            root.UsedKeys.Add(Key.F12);

            Assert.That(stack.KeyDown(Down(Key.F12)), Is.True);

            Assert.That(log, Is.EqualTo(new[] { "root:down:F12" }));
        }

        [Test]
        public void TheTopLayerGetsTheKeyFirstAndTheOneUnderItOnlyWhenItPasses()
        {
            var lower = Push("lower");
            var upper = Push("upper");
            lower.UsedKeys.Add(Key.Down);

            Assert.That(stack.KeyDown(Down(Key.Down)), Is.True);

            Assert.That(log, Is.EqualTo(new[] { "root:down:Down", "upper:down:Down", "lower:down:Down" }));
            Assert.That(upper.IsOpen, Is.True);
        }

        [Test]
        public void SettingsOpenAndModSelectClosedSendUpToSettingsAndNothingBelow()
        {
            var songSelect = Push("songSelect");
            var modSelect = Push("modSelect");
            var settings = Push("settings");
            modSelect.Open = false;
            settings.Modal = true;
            settings.UsedKeys.Add(Key.Up);

            Assert.That(stack.KeyDown(Down(Key.Up)), Is.True);

            Assert.That(log, Is.EqualTo(new[] { "root:down:Up", "settings:down:Up" }));
            Assert.That(songSelect.IsOpen, Is.True);
        }

        [Test]
        public void ModSelectCloseOnF1AndTheRootStillGetsF11()
        {
            Push("songSelect");
            var modSelect = Push("modSelect");
            modSelect.Modal = true;
            modSelect.UsedKeys.Add(Key.F1);
            root.UsedKeys.Add(Key.F11);

            Assert.That(stack.KeyDown(Down(Key.F11)), Is.True);
            Assert.That(log, Is.EqualTo(new[] { "root:down:F11" }));

            log.Clear();
            Assert.That(stack.KeyDown(Down(Key.F1)), Is.True);
            Assert.That(log, Is.EqualTo(new[] { "root:down:F1", "modSelect:down:F1" }));
        }

        [Test]
        public void RootShortcutsWorkWhileATopLayerTakesEveryOtherKey()
        {
            Push("songSelect");
            var gallery = new FakeLayer("gallery", log) { Closable = true };
            stack.Push(gallery);
            foreach (var key in new[] { Key.F11, Key.Enter, Key.A }) gallery.UsedKeys.Add(key);
            root.UsedKeys.Add(Key.F11);
            root.UsedKeys.Add(Key.F12);

            Assert.That(stack.KeyDown(Down(Key.F11)), Is.True);
            Assert.That(stack.KeyDown(Down(Key.F12)), Is.True);
            Assert.That(log, Is.EqualTo(new[] { "root:down:F11", "root:down:F12" }));

            log.Clear();
            Assert.That(stack.KeyDown(Down(Key.A)), Is.True);
            Assert.That(log, Is.EqualTo(new[] { "root:down:A", "gallery:down:A" }));
        }

        [Test]
        public void AModalLayerGetsKeysAndNothingBelowDoes()
        {
            var lower = Push("lower");
            lower.Panel = (0f, 0f, 100f, 100f);
            lower.UsesWheel = true;
            var modal = Push("modal");
            modal.Modal = true;

            Assert.That(stack.KeyDown(Down(Key.X)), Is.False);
            Assert.That(stack.Text('x'), Is.False);
            Assert.That(stack.PointerDown(new Vector2(5f, 5f)), Is.False);
            Assert.That(stack.PointerMove(new Vector2(5f, 5f)), Is.False);
            Assert.That(stack.Wheel(1f, new Vector2(5f, 5f)), Is.False);

            Assert.That(log, Is.EqualTo(new[]
            {
                "root:down:X", "modal:down:X", "modal:text:x", "modal:press", "modal:move", "modal:wheel"
            }));
            Assert.That(lower.IsOpen, Is.True);
        }

        [Test]
        public void ALayerThatPassesLetsTheEventReachTheOneBelow()
        {
            Push("lower");
            Push("upper");

            stack.Text('a');
            stack.PointerDown(Vector2.Zero);

            Assert.That(log, Is.EqualTo(new[] { "upper:text:a", "lower:text:a", "upper:press", "lower:press" }));
        }

        [Test]
        public void EscClosesOnlyTheTopLayerOfTwoClosableOnes()
        {
            var lower = Push("lower");
            var upper = Push("upper");
            lower.Closable = true;
            upper.Closable = true;

            Assert.That(stack.KeyDown(Down(Key.Escape)), Is.True);

            Assert.That(upper.IsOpen, Is.False);
            Assert.That(lower.IsOpen, Is.True);
            Assert.That(log, Is.EqualTo(new[] { "root:down:Escape", "upper:down:Escape", "upper:close" }));
        }

        [Test]
        public void ALayerThatUsesEscIsNotClosed()
        {
            var layer = Push("layer");
            layer.Closable = true;
            layer.UsedKeys.Add(Key.Escape);

            stack.KeyDown(Down(Key.Escape));

            Assert.That(layer.IsOpen, Is.True);
            Assert.That(log, Does.Not.Contain("layer:close"));
        }

        [Test]
        public void EscPassesPastALayerThatIsNeitherClosableNorModal()
        {
            var lower = Push("lower");
            Push("upper");
            lower.Closable = true;

            stack.KeyDown(Down(Key.Escape));

            Assert.That(log, Is.EqualTo(new[] { "root:down:Escape", "upper:down:Escape", "lower:down:Escape", "lower:close" }));
        }

        [Test]
        public void EscStopsAtAModalLayerThatIsNotClosable()
        {
            var lower = Push("lower");
            var modal = Push("modal");
            lower.Closable = true;
            modal.Modal = true;

            Assert.That(stack.KeyDown(Down(Key.Escape)), Is.False);

            Assert.That(lower.IsOpen, Is.True);
        }

        [Test]
        public void EscRepeatsCloseOneLayerEach()
        {
            var lower = Push("lower");
            var upper = Push("upper");
            lower.Closable = true;
            upper.Closable = true;

            stack.KeyDown(Down(Key.Escape, repeat: true));
            stack.KeyDown(Down(Key.Escape, repeat: true));

            Assert.That(upper.IsOpen, Is.False);
            Assert.That(lower.IsOpen, Is.False);
        }

        [Test]
        public void AKeyReleaseNeverClosesALayer()
        {
            var layer = Push("layer");
            layer.Closable = true;

            stack.KeyUp(Up(Key.Escape));

            Assert.That(layer.IsOpen, Is.True);
        }

        [Test]
        public void APressOutsideALightDismissLayerClosesItAndIsConsumed()
        {
            var lower = Push("lower");
            var popover = Push("popover");
            popover.Modal = true;
            popover.Dismisses = true;
            popover.Panel = (100f, 100f, 200f, 200f);

            Assert.That(stack.PointerDown(new Vector2(50f, 50f)), Is.True);

            Assert.That(popover.IsOpen, Is.False);
            Assert.That(log, Is.EqualTo(new[] { "popover:close" }));
            Assert.That(lower.IsOpen, Is.True);
        }

        [Test]
        public void ANonModalLightDismissLayerStillConsumesTheOutsidePress()
        {
            Push("lower");
            var popover = Push("popover");
            popover.Dismisses = true;
            popover.Panel = (100f, 100f, 200f, 200f);

            Assert.That(stack.PointerDown(new Vector2(5f, 5f)), Is.True);

            Assert.That(log, Is.EqualTo(new[] { "popover:close" }));
        }

        [Test]
        public void APressInsideALightDismissLayerReachesIt()
        {
            var popover = Push("popover");
            popover.Modal = true;
            popover.Dismisses = true;
            popover.Panel = (100f, 100f, 200f, 200f);
            popover.UsesPointer = true;

            Assert.That(stack.PointerDown(new Vector2(150f, 150f)), Is.True);

            Assert.That(popover.IsOpen, Is.True);
            Assert.That(log, Is.EqualTo(new[] { "popover:press" }));
        }

        [Test]
        public void ALightDismissLayerUnderAModalOneDoesNotSeeThePress()
        {
            var popover = Push("popover");
            popover.Dismisses = true;
            popover.Panel = (100f, 100f, 200f, 200f);
            var modal = Push("modal");
            modal.Modal = true;

            stack.PointerDown(new Vector2(5f, 5f));

            Assert.That(popover.IsOpen, Is.True);
            Assert.That(log, Is.EqualTo(new[] { "modal:press" }));
        }

        [Test]
        public void ARightButtonPressGoesDownTheOpenLayersUntilOneUsesIt()
        {
            Push("lower").UsesSecondaryPress = true;
            Push("closed").Open = false;
            Push("upper");

            Assert.That(stack.SecondaryPointerDown(new Vector2(5f, 5f)), Is.True);

            Assert.That(log, Is.EqualTo(new[] { "upper:secondary", "lower:secondary" }));
        }

        [Test]
        public void ARightButtonPressStopsAtAModalLayerAndNeverDismissesALayer()
        {
            var lower = Push("lower");
            lower.UsesSecondaryPress = true;
            var popover = Push("popover");
            popover.Modal = true;
            popover.Dismisses = true;
            popover.Panel = (100f, 100f, 200f, 200f);

            Assert.That(stack.SecondaryPointerDown(new Vector2(5f, 5f)), Is.False);

            Assert.That(popover.IsOpen, Is.True);
            Assert.That(log, Is.EqualTo(new[] { "popover:secondary" }));
        }

        [Test]
        public void ALayerThatSaysNothingOfTheRightButtonLeavesItUnused()
        {
            Push("layer");

            Assert.That(stack.SecondaryPointerDown(new Vector2(5f, 5f)), Is.False);
        }

        [Test]
        public void TheRootSeesTheWheelFirstWithItsModifiersAndTime()
        {
            var layer = Push("layer");
            layer.Panel = (0f, 0f, 500f, 500f);
            layer.UsesWheel = true;
            root.RecordsRootWheel = true;

            Assert.That(stack.Wheel(-2f, new Vector2(10f, 10f), ModifierKeys.Alt, 1234.0), Is.True);

            Assert.That(log, Is.EqualTo(new[] { "root:rootwheel:-2:Alt:1234", "layer:wheel" }));
        }

        [Test]
        public void ATurnTheRootUsesReachesNoLayerAndModalLayersDoNotStopTheRoot()
        {
            var modal = Push("modal");
            modal.Modal = true;
            modal.UsesWheel = true;
            root.UsesRootWheel = true;
            root.RecordsRootWheel = true;

            Assert.That(stack.Wheel(1f, new Vector2(10f, 10f), ModifierKeys.Alt), Is.True);

            Assert.That(log, Is.EqualTo(new[] { "root:rootwheel:1:Alt:0" }));
        }

        [Test]
        public void TheWheelReachesALowerNonModalLayerWhoseBoundsHoldThePointer()
        {
            var lower = Push("lower");
            var upper = Push("upper");
            lower.Panel = (0f, 0f, 500f, 500f);
            upper.Panel = (600f, 0f, 100f, 100f);
            lower.UsesWheel = true;

            Assert.That(stack.Wheel(1f, new Vector2(10f, 10f)), Is.True);

            Assert.That(log, Is.EqualTo(new[] { "lower:wheel" }));
        }

        [Test]
        public void TheWheelGoesToTheTopmostLayerWhoseBoundsHoldThePointer()
        {
            var lower = Push("lower");
            var upper = Push("upper");
            lower.Panel = (0f, 0f, 500f, 500f);
            upper.Panel = (0f, 0f, 100f, 100f);
            lower.UsesWheel = true;
            upper.UsesWheel = true;

            stack.Wheel(1f, new Vector2(10f, 10f));

            Assert.That(log, Is.EqualTo(new[] { "upper:wheel" }));
        }

        [Test]
        public void TheWheelGoesToTheTopModalLayerWhereverThePointerIs()
        {
            var lower = Push("lower");
            var modal = Push("modal");
            lower.Panel = (0f, 0f, 500f, 500f);
            lower.UsesWheel = true;
            modal.Modal = true;
            modal.UsesWheel = true;

            Assert.That(stack.Wheel(1f, new Vector2(10f, 10f)), Is.True);

            Assert.That(log, Is.EqualTo(new[] { "modal:wheel" }));
        }

        [Test]
        public void AKeyReleaseReachesLayersBelowAModalOne()
        {
            Push("playfield");
            var overlay = Push("overlay");
            overlay.Modal = true;
            overlay.UsesKeyUp = true;

            Assert.That(stack.KeyUp(Up(Key.A)), Is.True);

            Assert.That(log, Is.EqualTo(new[] { "root:up:A", "overlay:up:A", "playfield:up:A" }));
        }

        [Test]
        public void AKeyReleaseUsedByTheRootStillReachesTheLayers()
        {
            Push("playfield");
            root.UsesKeyUp = true;

            Assert.That(stack.KeyUp(Up(Key.A)), Is.True);

            Assert.That(log, Is.EqualTo(new[] { "root:up:A", "playfield:up:A" }));
        }

        [Test]
        public void TheWheelFindsNoLayerWhenNoneHoldsThePointerAndNoneIsModal()
        {
            var layer = Push("layer");
            layer.Panel = (0f, 0f, 10f, 10f);
            layer.UsesWheel = true;

            Assert.That(stack.Wheel(1f, new Vector2(500f, 500f)), Is.False);

            Assert.That(log, Is.Empty);
        }

        [Test]
        public void EscWithNothingClosableOrModalClosesNothing()
        {
            var lower = Push("lower");
            var upper = Push("upper");

            Assert.That(stack.KeyDown(Down(Key.Escape)), Is.False);

            Assert.That(lower.IsOpen && upper.IsOpen, Is.True);
            Assert.That(log, Does.Not.Contain("lower:close").And.Not.Contain("upper:close"));
        }

        [Test]
        public void APressInsideAHigherNonModalLayerThatPassesStillClosesTheLightDismissLayerBelow()
        {
            var popover = Push("popover");
            popover.Dismisses = true;
            popover.Modal = true;
            popover.Panel = (0f, 0f, 100f, 100f);
            var banner = Push("banner");
            banner.Panel = (500f, 500f, 100f, 100f);

            Assert.That(stack.PointerDown(new Vector2(550f, 550f)), Is.True);

            Assert.That(popover.IsOpen, Is.False);
            Assert.That(log, Is.EqualTo(new[] { "banner:press", "popover:close" }));
        }

        [Test]
        public void ALayerRemovedByAHandlerStillSeesTheKeyOfTheWalkInProgress()
        {
            var a = Push("a");
            Push("b");
            var c = Push("c");
            c.OnKeyDown = () => stack.Remove(a);

            stack.KeyDown(Down(Key.X));

            Assert.That(log, Is.EqualTo(new[] { "root:down:X", "c:down:X", "b:down:X", "a:down:X" }));
            Assert.That(stack.Layers, Has.Count.EqualTo(2));
        }

        [Test]
        public void ALayerOpenedByAHandlerDoesNotSeeTheSameKey()
        {
            Push("lower");
            var upper = Push("upper");
            upper.Open = false;
            var middle = Push("middle");
            // The walk goes top-down, so the layer above the handler has already been passed.
            var top = Push("top");
            top.Open = false;
            middle.OnKeyDown = () => top.Open = true;

            stack.KeyDown(Down(Key.X));

            Assert.That(log, Is.EqualTo(new[] { "root:down:X", "middle:down:X", "lower:down:X" }));
            Assert.That(top.IsOpen, Is.True);
        }

        [Test]
        public void ALayerClosedByAHandlerIsSkippedForTheRestOfTheWalk()
        {
            var lower = Push("lower");
            Push("middle");
            var top = Push("top");
            top.OnKeyDown = () => lower.Open = false;

            stack.KeyDown(Down(Key.X));

            Assert.That(log, Is.EqualTo(new[] { "root:down:X", "top:down:X", "middle:down:X" }));
        }

        [Test]
        public void TheRootCannotBePushedAsALayer()
        {
            var ex = Assert.Throws<InvalidOperationException>(() => stack.Push(root));

            Assert.That(ex!.Message, Does.StartWith("ERR_INPUT_LAYER_REGISTERED"));
        }

        [Test]
        public void APointerReleaseReachesEveryOpenLayer()
        {
            Push("lower");
            var modal = Push("modal");
            modal.Modal = true;
            var closed = Push("closed");
            closed.Open = false;

            stack.PointerUp(Vector2.Zero);

            Assert.That(log, Is.EqualTo(new[] { "modal:release", "lower:release" }));
        }

        [Test]
        public void ALayerOpenedByOneEventReceivesTheNext()
        {
            var screen = Push("screen");
            var overlay = Push("overlay");
            overlay.Open = false;
            overlay.Modal = true;
            overlay.UsedKeys.Add(Key.Up);

            stack.KeyDown(Down(Key.Up));
            overlay.Open = true;
            stack.KeyDown(Down(Key.Up));

            Assert.That(log, Is.EqualTo(new[] { "root:down:Up", "screen:down:Up", "root:down:Up", "overlay:down:Up" }));
            Assert.That(screen.IsOpen, Is.True);
        }

        [Test]
        public void ARemovedLayerReceivesNothing()
        {
            var layer = Push("layer");

            Assert.That(stack.Remove(layer), Is.True);
            Assert.That(stack.Remove(layer), Is.False);
            stack.Text('a');

            Assert.That(log, Is.Empty);
        }

        [Test]
        public void ALayerCanCloseItselfFromAHandlerWithoutDisturbingTheWalk()
        {
            var lower = Push("lower");
            var upper = Push("upper");
            upper.Closable = true;

            stack.KeyDown(Down(Key.Escape));
            stack.KeyDown(Down(Key.X));

            Assert.That(upper.IsOpen, Is.False);
            Assert.That(log, Does.Contain("lower:down:X"));
            Assert.That(lower.IsOpen, Is.True);
        }

        [Test]
        public void PushingTheSameLayerTwiceIsRejected()
        {
            var layer = Push("layer");

            var ex = Assert.Throws<InvalidOperationException>(() => stack.Push(layer));

            Assert.That(ex!.Message, Does.StartWith("ERR_INPUT_LAYER_REGISTERED"));
        }

        // ---------------------------------------------------------------- focus ring and pointer times

        [Test]
        public void ANavigationKeyShowsTheRingEvenWhenNoLayerUsesIt()
        {
            var visibility = new FocusVisibility();
            var withRing = new InputStack(root, visibility);
            withRing.Push(new FakeLayer("screen", log));

            withRing.KeyDown(Down(Key.Tab));

            Assert.That(visibility.Visible, Is.True);
        }

        [Test]
        public void APressHidesTheRingEvenWhenALightDismissConsumesIt()
        {
            var visibility = new FocusVisibility();
            var withRing = new InputStack(root, visibility);
            var overlay = new FakeLayer("overlay", log) { Dismisses = true, Panel = (0f, 0f, 10f, 10f) };
            withRing.Push(overlay);
            withRing.KeyDown(Down(Key.Down));
            Assert.That(visibility.Visible, Is.True);

            withRing.PointerDown(new Vector2(500f, 500f));

            Assert.That(visibility.Visible, Is.False);
        }

        [Test]
        public void TypingAndMovingThePointerLeaveTheRingAsItIs()
        {
            var visibility = new FocusVisibility();
            var withRing = new InputStack(root, visibility);
            withRing.Push(new FakeLayer("screen", log));
            withRing.KeyDown(Down(Key.Tab));

            withRing.KeyDown(Down(Key.A));
            withRing.PointerMove(new Vector2(5f, 5f));

            Assert.That(visibility.Visible, Is.True);
        }

        [Test]
        public void ARootShortcutLikeAltEnterLeavesTheRingAsItIs()
        {
            var visibility = new FocusVisibility();
            root.UsedKeys.Add(Key.Enter);
            var withRing = new InputStack(root, visibility);
            withRing.Push(new FakeLayer("screen", log));

            Assert.That(withRing.KeyDown(Down(Key.Enter, ModifierKeys.Alt)), Is.True);

            Assert.That(visibility.Visible, Is.False);
        }

        [Test]
        public void AStackWithoutAVisibilityStillRoutes()
        {
            var screen = Push("screen");
            screen.UsedKeys.Add(Key.Tab);

            Assert.That(stack.KeyDown(Down(Key.Tab)), Is.True);
        }

        private sealed class TimeLayer : InputLayer
        {
            public List<(string Event, double Time)> Seen { get; } = new();

            public override bool HandlePointerDown(Vector2 point, double timestampMs)
            {
                Seen.Add(("down", timestampMs));
                return false;
            }

            public override bool HandlePointerMove(Vector2 point, double timestampMs)
            {
                Seen.Add(("move", timestampMs));
                return false;
            }

            public override void HandlePointerUp(Vector2 point, double timestampMs) => Seen.Add(("up", timestampMs));
        }

        [Test]
        public void EachPointerEventReachesTheLayerWithItsOwnTime()
        {
            var layer = new TimeLayer();
            stack.Push(layer);

            stack.PointerDown(Vector2.Zero, 10.0);
            stack.PointerMove(new Vector2(0f, 20f), 25.0);
            stack.PointerUp(new Vector2(0f, 20f), 40.0);

            Assert.That(layer.Seen, Is.EqualTo(new[] { ("down", 10.0), ("move", 25.0), ("up", 40.0) }));
        }

        [Test]
        public void APointerMoveStopsAtALayerThatUsesIt()
        {
            var lower = Push("lower");
            var upper = Push("upper");
            upper.UsesPointer = true;

            Assert.That(stack.PointerMove(new Vector2(1f, 1f)), Is.True);

            Assert.That(log, Is.EqualTo(new[] { "upper:move" }));
            Assert.That(lower.IsOpen, Is.True);
        }

        [Test]
        public void APointerMoveStopsAtAModalLayer()
        {
            var lower = Push("lower");
            var modal = Push("modal");
            modal.Modal = true;

            stack.PointerMove(new Vector2(1f, 1f));

            Assert.That(log, Is.EqualTo(new[] { "modal:move" }));
            Assert.That(lower.IsOpen, Is.True);
        }
    }
}
