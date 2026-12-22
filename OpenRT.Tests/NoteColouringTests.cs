using System;
using System.Collections.Generic;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    [TestFixture]
    public class NoteColouringTests
    {
        private static readonly Colour4 Gold = Colour4.FromHex("#FFD700");
        private static readonly Colour4 Violet = Colour4.FromHex("#BCB9FF");

        // 120 bpm in 4/4: a beat every 500 ms from 0.
        private static readonly IReadOnlyList<SnapTimingPoint> Grid = new[] { new SnapTimingPoint(TimeSpan.Zero, 120.0, 4) };

        private static NoteColouringOptions Player(bool snap = true, RelativeSnapMode mode = RelativeSnapMode.Global, bool holdSnap = true, bool simultaneous = false) =>
            new(snap, mode, holdSnap, SnapPalette.Default, simultaneous, false, Gold);

        private static TimeSpan Ms(double milliseconds) => ChartTime.FromMilliseconds(milliseconds);

        private static HitNote Tap(string key, int time) => new() { Key = key, StartTime = Ms(time), TypeString = "tap" };

        private static HitNote Hold(string key, int start, int end) => new() { Key = key, StartTime = Ms(start), EndTime = Ms(end), TypeString = "hold" };

        [Test]
        public void NotesTakeTheColourOfTheirBeatDivision()
        {
            var notes = new List<HitNote> { Tap("q", 0), Tap("w", 250), Tap("e", 125), Hold("r", 500, 750) };
            var colouring = new NoteColouring(notes, Grid, Player());

            Assert.That(colouring.Snap(0), Is.EqualTo(SnapPalette.Default.ColourFor(1)));
            Assert.That(colouring.Snap(1), Is.EqualTo(SnapPalette.Default.ColourFor(2)));
            Assert.That(colouring.Snap(2), Is.EqualTo(SnapPalette.Default.ColourFor(4)));
            Assert.That(colouring.Snap(3), Is.EqualTo(SnapPalette.Default.ColourFor(1)));
            Assert.That(colouring.Snap(3, end: true), Is.EqualTo(SnapPalette.Default.ColourFor(2)), "a hold's end ring takes its own division");
        }

        [Test]
        public void HoldsStayUncolouredWhenHoldSnapIsOff()
        {
            var notes = new List<HitNote> { Hold("r", 500, 750) };
            var colouring = new NoteColouring(notes, Grid, Player(holdSnap: false));
            Assert.That(colouring.Snap(0), Is.Null);
            Assert.That(colouring.Snap(0, end: true), Is.Null);
        }

        [Test]
        public void NothingIsColouredWithoutTimingPointsOrWithSnapOff()
        {
            var notes = new List<HitNote> { Tap("q", 0) };
            Assert.That(new NoteColouring(notes, new SnapTimingPoint[0], Player()).Snap(0), Is.Null);
            Assert.That(new NoteColouring(notes, Grid, Player(snap: false)).Snap(0), Is.Null);
        }

        [Test]
        public void TypingNotesTakeNoColourAndAreNoNeighbour()
        {
            // Forward mode measures to the next playable note: without the typing note in between, the gap is one beat.
            var notes = new List<HitNote> { Tap("q", 0), new() { Key = "w", StartTime = Ms(250), TypeString = "typing" }, Tap("e", 500) };
            var colouring = new NoteColouring(notes, Grid, Player(mode: RelativeSnapMode.Forward));
            Assert.That(colouring.Snap(0), Is.EqualTo(SnapPalette.Default.ColourFor(1)));
            Assert.That(colouring.Snap(1), Is.Null);
        }

        [Test]
        public void SimultaneousNotesAndHoldFills()
        {
            var notes = new List<HitNote> { Tap("q", 1000), Tap("w", 1000), Hold("e", 2000, 3000), Hold("r", 2000, 3000), Tap("t", 4000) };
            var colouring = new NoteColouring(notes, Grid, Player(simultaneous: true));
            Assert.That(colouring.Simultaneous(0), Is.EqualTo(Gold));
            Assert.That(colouring.Simultaneous(4), Is.Null);
            Assert.That(colouring.SimultaneousFill(2), Is.EqualTo(Gold), "both ends of the hold are shared with another hold");
            Assert.That(new NoteColouring(notes, Grid, Player(simultaneous: false)).Simultaneous(0), Is.Null);
        }

        [Test]
        public void ASnapTablesModeAndWordColoursDoNotBreakThePalette()
        {
            var skin = new SkinData
            {
                SnapColoringEnabled = true,
                SnapColors = new Dictionary<string, object> { ["1"] = "orange", ["relativeSnapMode"] = "global" }
            };
            var resolved = NoteColouringOptions.Resolve(skin, Player());
            Assert.That(resolved.Mode, Is.EqualTo(RelativeSnapMode.Global));
            Assert.That(resolved.Palette.ColourFor(1), Is.EqualTo(Colour4.White));
        }

        [Test]
        public void ASkinsSnapSwitchBringsItsOwnTableAndMode()
        {
            var skin = new SkinData
            {
                SnapColoringEnabled = true,
                SnapColors = new Dictionary<string, object> { ["1"] = "#b1ebfe", ["relativeSnapMode"] = "forward", ["holdNoteSnapColoringEnabled"] = false }
            };
            var resolved = NoteColouringOptions.Resolve(skin, Player(snap: false, mode: RelativeSnapMode.Global));
            Assert.That(resolved.Snap, Is.True);
            Assert.That(resolved.Mode, Is.EqualTo(RelativeSnapMode.Forward));
            Assert.That(resolved.HoldSnap, Is.False);
            Assert.That(resolved.Palette.ColourFor(1), Is.EqualTo(Colour4.FromHex("#b1ebfe")));
            Assert.That(resolved.Palette.ColourFor(2), Is.EqualTo(Colour4.White), "the skin's table is used as it is");
        }

        [Test]
        public void WithoutASkinSwitchThePlayersSnapSettingsApply()
        {
            var skin = new SkinData { SnapColors = new Dictionary<string, object> { ["1"] = "#000000" } };
            var resolved = NoteColouringOptions.Resolve(skin, Player(mode: RelativeSnapMode.Nearest));
            Assert.That(resolved.Mode, Is.EqualTo(RelativeSnapMode.Nearest));
            Assert.That(resolved.Palette.ColourFor(1), Is.EqualTo(SnapPalette.Default.ColourFor(1)));
        }

        [Test]
        public void ASkinsSimultaneousColoursOverrideThePlayers()
        {
            var skin = new SkinData();
            skin.Colors.SimultaneousNotesEnabled = true;
            skin.Colors.SimultaneousNoteColor = "#BCB9FF";
            var resolved = NoteColouringOptions.Resolve(skin, Player(simultaneous: false));
            Assert.That(resolved.Simultaneous, Is.True);
            Assert.That(resolved.SimultaneousColour, Is.EqualTo(Violet));
        }
    }
}
