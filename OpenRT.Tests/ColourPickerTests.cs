using System.Numerics;
using NUnit.Framework;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using static OpenRT.Tests.ColourPickerTestKit;

namespace OpenRT.Tests
{
    /// <summary>The colour a picker holds, how the pointer changes it, and what the surface is told about it.</summary>
    [TestFixture]
    public class ColourPickerTests
    {
        [Test]
        public void ItOpensOnTheColourItIsGiven()
        {
            var picker = Open("#FF6A3D");

            Assert.That(picker.Hex, Is.EqualTo("#FF6A3D"));
            Assert.That(picker.Colour, Is.EqualTo(Colour4.FromHex("#FF6A3D")));
            Assert.That(picker.Opening, Is.EqualTo(Colour4.FromHex("#FF6A3D")));
            Assert.That(picker.DiffersFromOpening, Is.False);
            Assert.That(picker.IsOpen, Is.True);
            Assert.That(picker.RowLabel, Is.EqualTo("Test colour"));
        }

        [Test]
        public void TheOpeningAlphaIsIgnored()
        {
            var picker = new ColourPicker(new Colour4(1f, 0f, 0f, 0.25f), ColourPickerMode.Rgb, Control, Limits, "Test colour");

            Assert.That(picker.Colour.A, Is.EqualTo(1f));
            Assert.That(picker.Opening.A, Is.EqualTo(1f));
            Assert.That(picker.Hex, Is.EqualTo("#FF0000"));
        }

        [TestCase(ColourPickerMode.Rgb, "R", "G", "B", "255", "106", "61")]
        [TestCase(ColourPickerMode.Hsb, "H", "S", "B", "14°", "76%", "100%")]
        [TestCase(ColourPickerMode.Hsl, "H", "S", "L", "14°", "100%", "62%")]
        public void ItShowsTheColourInTheModeTheFieldsAreIn(ColourPickerMode mode, string l1, string l2, string l3, string v1, string v2, string v3)
        {
            var snapshot = Open("#FF6A3D", mode).Snapshot;

            Assert.That(snapshot.Labels, Is.EqualTo(new[] { l1, l2, l3 }));
            Assert.That(snapshot.Values, Is.EqualTo(new[] { v1, v2, v3 }));
            Assert.That(snapshot.ModeName, Is.EqualTo(mode.ToString().ToUpperInvariant()));
        }

        [Test]
        public void AGrayOpensWithHueZero()
        {
            var snapshot = Open("#808080", ColourPickerMode.Hsb).Snapshot;

            Assert.That(snapshot.Values, Is.EqualTo(new[] { "0°", "0%", "50%" }));
        }

        // ---------------------------------------------------------------- the square and the hue strip

        [Test]
        public void PressingTheSquareSetsSaturationAndBrightnessFromThePoint()
        {
            var picker = Open("#FF0000");

            picker.PointerDown(SquarePoint(picker, 0.25f, 0.75f));

            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(0.25f).Within(1e-4f));
            Assert.That(picker.Snapshot.Brightness, Is.EqualTo(0.75f).Within(1e-4f));
            Assert.That(picker.Snapshot.Hue, Is.EqualTo(0f));
        }

        [Test]
        public void ADragFollowsThePointerUntilItIsReleased()
        {
            var picker = Open("#FF0000");
            picker.PointerDown(SquarePoint(picker, 1f, 1f));

            picker.PointerMoved(SquarePoint(picker, 0.5f, 0.5f));
            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(0.5f).Within(1e-4f));

            picker.PointerUp(SquarePoint(picker, 0.2f, 0.3f));
            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(0.2f).Within(1e-4f));
            Assert.That(picker.Snapshot.Brightness, Is.EqualTo(0.3f).Within(1e-4f));

            picker.PointerMoved(SquarePoint(picker, 0.9f, 0.9f));
            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(0.2f).Within(1e-4f), "a released pointer drags nothing");
        }

        [Test]
        public void ADragOutsideTheSquareIsClampedToItsEdges()
        {
            var picker = Open("#FF6A3D");
            picker.PointerDown(SquarePoint(picker, 0.5f, 0.5f));

            picker.PointerMoved(new Vector2(-500f, 5000f));
            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(0f));
            Assert.That(picker.Snapshot.Brightness, Is.EqualTo(0f));

            picker.PointerMoved(new Vector2(5000f, -500f));
            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(1f));
            Assert.That(picker.Snapshot.Brightness, Is.EqualTo(1f));
        }

        [Test]
        public void PressingTheHueStripSetsTheHueAndClampsToItsEnds()
        {
            var picker = Open("#FF0000");
            var strip = ColourPickerLayout.HueStrip(picker.Origin);

            picker.PointerDown(Centre(strip));
            Assert.That(picker.Snapshot.Hue, Is.EqualTo(180f).Within(0.01f));

            picker.PointerMoved(new Vector2(-1000f, strip.Y));
            Assert.That(picker.Snapshot.Hue, Is.EqualTo(0f));

            picker.PointerMoved(new Vector2(5000f, strip.Y));
            Assert.That(picker.Snapshot.Hue, Is.EqualTo(360f));
        }

        [Test]
        public void TheHueIsKeptWhenASquareDragReachesZeroSaturation()
        {
            var picker = Open("#FF6A3D");
            float hue = picker.Snapshot.Hue;
            var start = SquarePoint(picker, picker.Snapshot.Saturation, picker.Snapshot.Brightness);

            picker.PointerDown(start);
            picker.PointerMoved(new Vector2(-500f, start.Y));

            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(0f));
            Assert.That(picker.Hex, Is.EqualTo(HexColour.Format(UiColourMath.FromHsv(0f, 0f, picker.Snapshot.Brightness))));
            Assert.That(picker.Snapshot.Hue, Is.EqualTo(hue));

            picker.PointerMoved(start);
            picker.PointerUp(start);
            Assert.That(picker.Hex, Is.EqualTo("#FF6A3D"), "dragging back brings the same colour back");
        }

        [Test]
        public void TheHueIsKeptWhenASquareDragReachesZeroBrightness()
        {
            var picker = Open("#3D7BFF");
            float hue = picker.Snapshot.Hue;
            float saturation = picker.Snapshot.Saturation;
            var start = SquarePoint(picker, saturation, picker.Snapshot.Brightness);

            picker.PointerDown(start);
            picker.PointerMoved(new Vector2(start.X, 5000f));

            Assert.That(picker.Hex, Is.EqualTo("#000000"));
            Assert.That(picker.Snapshot.Hue, Is.EqualTo(hue));
            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(saturation).Within(1e-4f), "saturation is not reset");

            picker.PointerMoved(start);
            Assert.That(picker.Hex, Is.EqualTo("#3D7BFF"));
        }

        [Test]
        public void TheHueIsKeptWhenAHexEditGivesAGray()
        {
            var picker = Open("#3D7BFF", editHex: true);
            float hue = picker.Snapshot.Hue;

            Type(picker, "808080");

            Assert.That(picker.Hex, Is.EqualTo("#808080"));
            Assert.That(picker.Snapshot.Hue, Is.EqualTo(hue));
            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(0f));
        }

        [Test]
        public void TheHueIsKeptWhenARedGreenBlueEditGivesAGray()
        {
            var picker = Open("#8080FF");
            float hue = picker.Snapshot.Hue;

            Click(picker, ChannelCentre(picker, 2));
            Type(picker, "128");
            Tab(picker);

            Assert.That(picker.Hex, Is.EqualTo("#808080"));
            Assert.That(picker.Snapshot.Hue, Is.EqualTo(hue));
        }

        [Test]
        public void EveryFifteenthLevelOfEachChannelTypedAsHexComesBackAsTheSameHex()
        {
            int mismatches = 0;
            for (int r = 0; r < 256; r += 15)
            {
                for (int g = 0; g < 256; g += 15)
                {
                    for (int b = 0; b < 256; b += 15)
                    {
                        string hex = $"#{r:X2}{g:X2}{b:X2}";
                        var picker = Open("#336699", editHex: true);
                        Type(picker, hex);
                        if (picker.Hex != hex) mismatches++;
                    }
                }
            }

            Assert.That(mismatches, Is.Zero);
        }

        // ---------------------------------------------------------------- hover

        [Test]
        public void ThePointerOverAHandleGrowsIt()
        {
            var picker = Open("#FF6A3D");
            Assert.That(picker.Snapshot.SquareHandleHovered, Is.False);
            Assert.That(picker.Snapshot.HueHandleHovered, Is.False);

            picker.PointerMoved(SquarePoint(picker, picker.Snapshot.Saturation, picker.Snapshot.Brightness));
            Assert.That(picker.Snapshot.SquareHandleHovered, Is.True);
            Assert.That(picker.Snapshot.HueHandleHovered, Is.False);

            picker.PointerMoved(ColourPickerLayout.HueHandle(picker.Origin, picker.Snapshot.Hue));
            Assert.That(picker.Snapshot.SquareHandleHovered, Is.False);
            Assert.That(picker.Snapshot.HueHandleHovered, Is.True);
        }

        [Test]
        public void ADraggedHandleStaysGrownWhereverThePointerGoes()
        {
            var picker = Open("#FF6A3D");
            picker.PointerDown(SquarePoint(picker, 0.5f, 0.5f));

            picker.PointerMoved(new Vector2(0f, 0f));

            Assert.That(picker.Snapshot.SquareHandleHovered, Is.True);
            picker.PointerUp(new Vector2(0f, 0f));
        }

        [Test]
        public void CancellingThePointerDropsTheDragAndTheHover()
        {
            var picker = Open("#FF6A3D");
            picker.PointerDown(SquarePoint(picker, 0.5f, 0.5f));

            picker.CancelPointer();
            picker.PointerMoved(SquarePoint(picker, 0.1f, 0.1f));

            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(0.5f).Within(1e-4f));
        }

        // ---------------------------------------------------------------- the panel

        [Test]
        public void ThePanelContainsItsPartsAndNotThePointsOutsideIt()
        {
            var picker = Open();
            var panel = ColourPickerLayout.Panel(picker.Origin, noted: false);

            Assert.That(picker.Contains(Centre(panel)), Is.True);
            Assert.That(picker.Contains(new Vector2(panel.X - 1f, panel.Y + 5f)), Is.False);
            Assert.That(picker.Contains(new Vector2(panel.Right + 1f, panel.Y + 5f)), Is.False);
            Assert.That(picker.Contains(new Vector2(panel.X + 5f, panel.Bottom + 1f)), Is.False);
            Assert.That(picker.PointerDown(new Vector2(panel.Right + 20f, panel.Y + 5f)), Is.False, "a press outside is left to the surface");
        }

        [Test]
        public void TheOpenListIsPartOfThePanel()
        {
            var picker = Open();
            var mode = ColourPickerLayout.Mode(picker.Origin);
            var list = ColourPickerLayout.ModeList(picker.Origin, Limits);
            // The list's last row reaches below the panel's bottom edge, so only the open list covers this point.
            var belowThePanel = new Vector2(list.X + 10f, list.Bottom - 4f);
            Assert.That(ColourPickerLayout.Panel(picker.Origin, noted: true).Contains(belowThePanel), Is.False);

            Assert.That(picker.Contains(belowThePanel), Is.False, "the closed picker has no list");
            Click(picker, Centre(mode));

            Assert.That(picker.Snapshot.ModeListOpen, Is.True);
            Assert.That(picker.Contains(belowThePanel), Is.True);
            Assert.That(picker.Contains(new Vector2(list.X + 10f, list.Bottom + 4f)), Is.False);
        }

        [Test]
        public void ThePanelGrowsByTheNoteRow()
        {
            var picker = Open();
            var panel = ColourPickerLayout.Panel(picker.Origin, noted: false);
            var belowThePanel = new Vector2(panel.X + 5f, panel.Bottom + 5f);
            Assert.That(picker.Contains(belowThePanel), Is.False);

            Click(picker, ChannelCentre(picker, 0));
            Type(picker, "999");
            Tab(picker);

            Assert.That(picker.Snapshot.Note, Is.Not.Null);
            Assert.That(picker.Snapshot.Height, Is.EqualTo(ColourPickerLayout.BaseHeight + ColourPickerLayout.NoteHeight));
            Assert.That(picker.Contains(belowThePanel), Is.True);
        }

        [Test]
        public void PressingAPartFocusesIt()
        {
            var picker = Open();
            var origin = picker.Origin;

            Click(picker, Centre(ColourPickerLayout.HueStrip(origin)));
            Assert.That(picker.Snapshot.Focus, Is.EqualTo(ColourPickerPart.Hue));

            Click(picker, Centre(ColourPickerLayout.Hex(origin)));
            Assert.That(picker.Snapshot.Focus, Is.EqualTo(ColourPickerPart.Hex));

            Click(picker, ChannelCentre(picker, 1));
            Assert.That(picker.Snapshot.Focus, Is.EqualTo(ColourPickerPart.Field2));

            Click(picker, SquarePoint(picker, 0.5f, 0.5f));
            Assert.That(picker.Snapshot.Focus, Is.EqualTo(ColourPickerPart.Square));
        }

        [Test]
        public void PressingTheHexFieldTypesInItWithTheTextSelected()
        {
            var picker = Open("#FF6A3D");

            Click(picker, Centre(ColourPickerLayout.Hex(picker.Origin)));

            Assert.That(picker.Snapshot.HexEditing, Is.True);
            Assert.That(picker.Snapshot.HexSelected, Is.True);
            Assert.That(picker.Snapshot.Hex, Is.EqualTo("#FF6A3D"));
        }

        [Test]
        public void PressingANumberFieldTypesInItWithTheValueSelected()
        {
            var picker = Open("#FF6A3D");

            Click(picker, ChannelCentre(picker, 1));

            Assert.That(picker.Snapshot.DraftOf(1), Is.EqualTo("106"));
            Assert.That(picker.Snapshot.DraftSelected(1), Is.True);
            Assert.That(picker.Snapshot.DraftOf(0), Is.Null);
        }

        [Test]
        public void PressingAnotherPartCommitsTheFieldBeingTypedIn()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 1));
            Type(picker, "200");

            Click(picker, SquarePoint(picker, 0.5f, 0.5f));

            Assert.That(picker.Snapshot.DraftOf(1), Is.Null);
            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(0.5f).Within(1e-4f), "the square press came after the commit");
        }

        [Test]
        public void PressingTheModeDropdownOpensItsListAndAnOptionPicksIt()
        {
            var picker = Open("#FF6A3D");
            Click(picker, Centre(ColourPickerLayout.Mode(picker.Origin)));
            Assert.That(picker.Snapshot.ModeListOpen, Is.True);
            Assert.That(picker.Snapshot.ModeHighlight, Is.EqualTo((int)ColourPickerMode.Rgb));

            var list = picker.Snapshot.ModeListRect;
            picker.PointerMoved(Centre(ColourPickerLayout.ModeOption(list, 2)));
            Assert.That(picker.Snapshot.ModeHighlight, Is.EqualTo(2));
            picker.PointerDown(Centre(ColourPickerLayout.ModeOption(list, 2)));

            Assert.That(picker.Snapshot.ModeListOpen, Is.False);
            Assert.That(picker.Mode, Is.EqualTo(ColourPickerMode.Hsb));
            Assert.That(picker.Snapshot.Labels, Is.EqualTo(new[] { "H", "S", "B" }));
        }

        [Test]
        public void APressOutsideTheOpenListClosesItWithoutPickingOrDragging()
        {
            var picker = Open("#FF6A3D");
            Click(picker, Centre(ColourPickerLayout.Mode(picker.Origin)));

            Click(picker, SquarePoint(picker, 0.1f, 0.1f));

            Assert.That(picker.Snapshot.ModeListOpen, Is.False);
            Assert.That(picker.Mode, Is.EqualTo(ColourPickerMode.Rgb));
            Assert.That(picker.Hex, Is.EqualTo("#FF6A3D"));
        }

        [Test]
        public void ChangingTheModeKeepsTheColour()
        {
            var picker = Open("#1F9E8E");
            var before = picker.Snapshot;

            foreach (var mode in new[] { ColourPickerMode.Hsl, ColourPickerMode.Hsb, ColourPickerMode.Rgb })
            {
                Click(picker, Centre(ColourPickerLayout.Mode(picker.Origin)));
                Click(picker, Centre(ColourPickerLayout.ModeOption(picker.Snapshot.ModeListRect, (int)mode)));
                Assert.That(picker.Mode, Is.EqualTo(mode));
                Assert.That(picker.Hex, Is.EqualTo("#1F9E8E"));
                Assert.That(picker.Snapshot.Hue, Is.EqualTo(before.Hue));
                Assert.That(picker.Snapshot.Saturation, Is.EqualTo(before.Saturation));
                Assert.That(picker.Snapshot.Brightness, Is.EqualTo(before.Brightness));
            }
        }

        [Test]
        public void TheModeListOpensAboveWhenThereIsNoRoomBelow()
        {
            var low = new RectangleF(1400f, 900f, 220f, 40f);
            var limits = new ColourPickerLimits(1920f, 1080f, 40f, BottomLimit: 1070f, Lip: 0f);
            var picker = new ColourPicker(Colour4.FromHex("#FF6A3D"), ColourPickerMode.Rgb, low, limits, "Test colour");
            var mode = ColourPickerLayout.Mode(picker.Origin);

            Click(picker, Centre(mode));

            Assert.That(picker.Snapshot.ModeListOpen, Is.True);
            Assert.That(picker.Snapshot.ModeListRect.Bottom, Is.LessThanOrEqualTo(mode.Y));
        }

        [TestCase(0f)]
        [TestCase(6f)]
        public void TheModeListStaysAboveTheKeyHintStrip(float lip)
        {
            var limits = ColourPickerLimits.ForStandardCanvas(margin: 40f, lip: lip);
            var low = new RectangleF(1400f, 1000f, 220f, 40f);
            var picker = new ColourPicker(Colour4.FromHex("#FF6A3D"), ColourPickerMode.Rgb, low, limits, "Test colour");

            Click(picker, Centre(ColourPickerLayout.Mode(picker.Origin)));

            Assert.That(picker.Snapshot.ModeListOpen, Is.True);
            Assert.That(picker.Snapshot.ModeListRect.Bottom + lip, Is.LessThanOrEqualTo(limits.BottomLimit));
        }

        // ---------------------------------------------------------------- what the surface is told

        [Test]
        public void ANewPickerHasNothingToReport()
        {
            var picker = Open();

            Assert.That(picker.Poll(), Is.EqualTo(new ColourPickerUpdate(ColourPickerResult.None, false)));
        }

        [Test]
        public void AColourChangeIsReportedOnceNoMatterHowManyStepsItTook()
        {
            var picker = Open("#FF0000");
            picker.PointerDown(SquarePoint(picker, 1f, 0.5f));
            picker.PointerMoved(SquarePoint(picker, 0.5f, 0.5f));
            picker.PointerMoved(SquarePoint(picker, 0.2f, 0.9f));

            Assert.That(picker.Poll().Result, Is.EqualTo(ColourPickerResult.Changed));
            Assert.That(picker.Poll().Result, Is.EqualTo(ColourPickerResult.None));
            Assert.That(picker.DiffersFromOpening, Is.True);
        }

        [Test]
        public void AMoveThatLeavesTheColourAsItWasReportsNothing()
        {
            var picker = Open("#808080");
            picker.PointerDown(Centre(ColourPickerLayout.HueStrip(picker.Origin)));

            Assert.That(picker.Snapshot.Hue, Is.EqualTo(180f).Within(0.01f));
            Assert.That(picker.Poll().Result, Is.EqualTo(ColourPickerResult.None), "a gray has no hue to show, so the colour did not change");
        }

        [Test]
        public void ReturningToTheOpeningColourIsStillAChangeFromTheLastReport()
        {
            var picker = Open("#FF0000");
            picker.PointerDown(SquarePoint(picker, 0.5f, 0.5f));
            picker.PointerUp(SquarePoint(picker, 0.5f, 0.5f));
            picker.Poll();

            picker.PointerDown(SquarePoint(picker, 1f, 1f));
            picker.PointerUp(SquarePoint(picker, 1f, 1f));

            Assert.That(picker.Poll().Result, Is.EqualTo(ColourPickerResult.Changed));
            Assert.That(picker.DiffersFromOpening, Is.False);
        }

        [Test]
        public void ChangingTheModeIsReportedOnce()
        {
            var picker = Open("#FF6A3D");
            Click(picker, Centre(ColourPickerLayout.Mode(picker.Origin)));
            Click(picker, Centre(ColourPickerLayout.ModeOption(picker.Snapshot.ModeListRect, 1)));

            var first = picker.Poll();
            var second = picker.Poll();

            Assert.That(first, Is.EqualTo(new ColourPickerUpdate(ColourPickerResult.None, true)));
            Assert.That(second.ModeChanged, Is.False);
        }

        [Test]
        public void PickingTheModeAlreadyShownReportsNoModeChange()
        {
            var picker = Open("#FF6A3D");
            Click(picker, Centre(ColourPickerLayout.Mode(picker.Origin)));
            Click(picker, Centre(ColourPickerLayout.ModeOption(picker.Snapshot.ModeListRect, 0)));

            Assert.That(picker.Poll().ModeChanged, Is.False);
        }

        [Test]
        public void LightDismissKeepsTheColourAndCommitsAFieldBeingTypedIn()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 0));
            Type(picker, "10");

            picker.LightDismiss();

            Assert.That(picker.IsOpen, Is.False);
            Assert.That(picker.Hex, Is.EqualTo("#0A6A3D"));
            Assert.That(picker.Poll().Result, Is.EqualTo(ColourPickerResult.ClosedKeep));
            Assert.That(picker.Poll().Result, Is.EqualTo(ColourPickerResult.None), "the close is reported once");
        }

        [Test]
        public void AClosedPickerUsesNoMoreInput()
        {
            var picker = Open("#FF6A3D");
            picker.LightDismiss();
            var snapshot = picker.Snapshot;

            Assert.That(picker.PointerDown(SquarePoint(picker, 0.1f, 0.1f)), Is.False);
            Assert.That(picker.HandleKey(Veldrid.Key.Left, Veldrid.ModifierKeys.None), Is.False);
            picker.HandleText('1');
            picker.PointerMoved(SquarePoint(picker, 0.1f, 0.1f));

            Assert.That(picker.Contains(SquarePoint(picker, 0.5f, 0.5f)), Is.False);
            Assert.That(picker.Hex, Is.EqualTo("#FF6A3D"));
            Assert.That(picker.Snapshot, Is.SameAs(snapshot));
        }

        // ---------------------------------------------------------------- the snapshot

        [Test]
        public void TheSnapshotIsTheSameInstanceWhileNothingVisibleChanges()
        {
            var picker = Open("#FF6A3D");
            var snapshot = picker.Snapshot;

            picker.PointerMoved(new Vector2(5f, 5f));
            picker.PointerMoved(new Vector2(6f, 6f));
            picker.CancelPointer();
            picker.Poll();
            picker.HandleKey(Veldrid.Key.F5, Veldrid.ModifierKeys.None);
            picker.HandleText('x');
            Assert.That(picker.Snapshot, Is.SameAs(snapshot));

            picker.PointerMoved(SquarePoint(picker, picker.Snapshot.Saturation, picker.Snapshot.Brightness));
            var hovered = picker.Snapshot;
            Assert.That(hovered, Is.Not.SameAs(snapshot));

            picker.PointerMoved(SquarePoint(picker, picker.Snapshot.Saturation, picker.Snapshot.Brightness) + new Vector2(1f, 1f));
            Assert.That(picker.Snapshot, Is.SameAs(hovered), "moving within the handle changes nothing visible");
        }

        [Test]
        public void TheSnapshotIsReplacedWhenTheColourChanges()
        {
            var picker = Open("#FF6A3D");
            var snapshot = picker.Snapshot;

            picker.PointerDown(SquarePoint(picker, 0.3f, 0.3f));

            Assert.That(picker.Snapshot, Is.Not.SameAs(snapshot));
            Assert.That(snapshot.Saturation, Is.EqualTo(UiColourMath.ToHsv(Colour4.FromHex("#FF6A3D")).S), "the old snapshot is not changed");
        }

        [Test]
        public void TheSnapshotCarriesTheOriginalAndTheCurrentColour()
        {
            var picker = Open("#FF6A3D");
            picker.PointerDown(SquarePoint(picker, 1f, 1f));
            picker.PointerUp(SquarePoint(picker, 1f, 1f));

            Assert.That(picker.Snapshot.Original, Is.EqualTo(Colour4.FromHex("#FF6A3D")));
            Assert.That(picker.Snapshot.Colour, Is.EqualTo(picker.Colour));
            Assert.That(picker.Snapshot.HueColour, Is.EqualTo(UiColourMath.FromHsv(picker.Snapshot.Hue, 1f, 1f)));
            Assert.That(picker.Snapshot.Origin, Is.EqualTo(picker.Origin));
        }

        [Test]
        public void ThePanelOpensBesideTheControlOnTheSideWithMoreRoom()
        {
            var left = Open();
            var right = new ColourPicker(Colour4.White, ColourPickerMode.Rgb, new RectangleF(60f, 500f, 220f, 40f), Limits, "Sidebar colour");

            Assert.That(left.Origin.X + ColourPickerLayout.Width, Is.LessThan(Control.X));
            Assert.That(right.Origin.X, Is.GreaterThan(280f));
        }
    }
}
