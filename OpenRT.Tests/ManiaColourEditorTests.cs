using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>Mania's note colors by beat and the 9K lane color sets in the skin editor.</summary>
    [TestFixture]
    public class ManiaColourEditorTests
    {
        private string dir = "";
        private SkinManager skins = null!;
        private SkinEditorScreen screen = null!;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-mania-editor-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            screen = new SkinEditorScreen(new SkinEditorEnvironment(skins, Path.Combine(dir, "Exports"), () => true, (_, _) => { }), () => { });
            Assert.That(screen.OpenVsrg(), Is.True);
        }

        [TearDown]
        public void TearDown()
        {
            screen.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private SkinData Skin => skins.CurrentVsrgSkin.Value;

        private void Press(Key key, ModifierKeys modifiers = ModifierKeys.None) => screen.HandleKey(key, modifiers);

        private void Type(string text)
        {
            foreach (char character in text) screen.HandleText(character);
        }

        private void MoveDownTo(string row)
        {
            for (int i = 0; i < 40 && screen.FocusedControl != row; i++) Press(Key.Down);
            Assert.That(screen.FocusedControl, Is.EqualTo(row));
        }

        private static string Lane(SkinData skin, int lane) => skin.Vsrg!.ResolveColumnHex(KeymodeKey.Vsrg(9), lane);

        // ---------------------------------------------------------------- by mouse, on drawn frames

        private static T Part<T>(object frame, string name) => (T)frame.GetType().GetProperty(name)!.GetValue(frame)!;

        private object Drawn() => typeof(SkinEditorScreen).GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(screen)!;

        private static Vector2 Centre(RectangleF rect) => new(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);

        private void Click(RectangleF rect)
        {
            screen.PointerDown(Centre(rect));
            screen.PointerUp(Centre(rect));
        }

        // Clicks the list of the row called label, draws, and clicks its option.
        private void ChooseByMouse(Action draw, string label, int option)
        {
            draw();
            var frame = Drawn();
            var rows = ((System.Collections.IEnumerable)frame.GetType().GetProperty("Rows")!.GetValue(frame)!).Cast<object?>().ToList();
            var list = Part<EditorHits>(frame, "Hits").Rows.First(hit => hit.Part == KitControls.HitPart.Dropdown
                && (string)rows[hit.Index]!.GetType().GetProperty("Label")!.GetValue(rows[hit.Index])! == label);
            Click(list.Rect);
            draw();
            Click(Part<EditorHits>(Drawn(), "Hits").Rows.First(hit => hit.Part == KitControls.HitPart.Option && hit.Sub == option).Rect);
        }

        [Test]
        public void TheTwoListsAreChosenByMouse()
        {
            UiCapture.EnsureVulkanLoader();
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences());
            var song = UiCapture.BuildVsrgSampleCharts()[0];
            void Draw() => canvas.DrawAndRecord("skin-editor", r => screen.Draw(r, theme, canvas.Images, song));

            screen.SelectPage(Texts.Skins.LaneColoursPage());
            Draw();
            Click(Part<EditorHits>(Drawn(), "Hits").VsrgKeymodes[SkinEditSession.VsrgKeymodes.ToList().IndexOf("9K")]);
            ChooseByMouse(Draw, Texts.Skins.NineKeyColours(), 1);
            Assert.That(Lane(Skin, 1), Is.EqualTo(VsrgSkinData.DefaultInnerLaneHex));

            screen.SelectPage(Texts.Skins.NotesPage());
            ChooseByMouse(Draw, Texts.Skins.ManiaNoteColours(), 2);
            Assert.That(Skin.SnapColoringEnabled, Is.True);
        }

        // ---------------------------------------------------------------- note colors by beat

        // The list's choices are the player's setting, by lane and by beat.
        private void ChooseByBeat()
        {
            MoveDownTo(Texts.Skins.ManiaNoteColours());
            Press(Key.Enter);
            Press(Key.Down);
            Press(Key.Down);
            Press(Key.Enter);
        }

        [Test]
        public void TheFirstChoiceFollowsThePlayersSettingAgainAndDimsTheBeatColors()
        {
            skins.ManiaNoteColours.Value = ManiaNoteColouring.ByBeat;
            screen.SelectPage(Texts.Skins.NotesPage());
            ChooseByBeat();

            Press(Key.Enter);
            Press(Key.Up);
            Press(Key.Up);
            Press(Key.Enter);

            Assert.That(Skin.SnapColoringEnabled, Is.Null);
            Assert.That(Skin.SnapColors, Is.Null);

            MoveDownTo(Texts.Skins.ManiaBeatColourList());
            Press(Key.Enter);
            Type("#0A0B0C");
            Press(Key.Enter);
            Assert.That(Skin.SnapColoringEnabled, Is.Null, "a dimmed row takes no color");
            Assert.That(Skin.SnapColors, Is.Null);
        }

        [Test]
        public void TheNotesPageChoosesByBeatForTheSkinAndUndoTakesItBack()
        {
            screen.SelectPage(Texts.Skins.NotesPage());

            ChooseByBeat();

            Assert.That(Skin.SnapColoringEnabled, Is.True);
            Assert.That(ManiaNoteColouringOptions.Resolve(Skin, ManiaNoteColouring.ByLane).ByBeat, Is.True);
            Assert.That(skins.ManiaNoteColours.Value, Is.EqualTo(ManiaNoteColouring.ByLane), "the player's setting is left alone");

            Press(Key.Z, ModifierKeys.Control);
            Assert.That(Skin.SnapColoringEnabled, Is.Null);
        }

        [Test]
        public void ABeatColorIsTypedIntoItsSwatchAndTheOthersKeepTheirs()
        {
            screen.SelectPage(Texts.Skins.NotesPage());
            ChooseByBeat();
            MoveDownTo(Texts.Skins.ManiaBeatColourList());

            Press(Key.Right);
            Press(Key.Enter);
            Type("#0A0B0C");
            Press(Key.Enter);

            var palette = ManiaNoteColouringOptions.Resolve(Skin, ManiaNoteColouring.ByLane).Palette;
            Assert.Multiple(() =>
            {
                Assert.That(Skin.SnapColoringEnabled, Is.True);
                Assert.That(palette.ColourFor(2), Is.EqualTo(Colour4.FromHex("#0A0B0C")));
                Assert.That(palette.ColourFor(1), Is.EqualTo(Colour4.FromHex("#FF4040")));
                Assert.That(palette.ColourFor(16), Is.EqualTo(Colour4.FromHex("#A8A8A8")));
            });

            Press(Key.Z, ModifierKeys.Control);
            Assert.That(ManiaNoteColouringOptions.Resolve(Skin, ManiaNoteColouring.ByLane).Palette.ColourFor(2),
                Is.EqualTo(Colour4.FromHex("#4D7CFF")));
            Press(Key.Z, ModifierKeys.Control);
            Assert.That(Skin.SnapColoringEnabled, Is.Null);
        }

        [Test]
        public void TheSkinsBeatColorsAreSavedAndReadBack()
        {
            skins.SnapMode.Value = RelativeSnapMode.Nearest;
            using (var session = SkinEditSession.OpenVsrg(skins)!)
            {
                session.SetManiaNoteColouring(ManiaNoteColouring.ByBeat);
                session.SetManiaBeatColour("3", Colour4.FromHex("#112233"));
                session.Flush();
            }

            var read = new SkinManager(Path.Combine(dir, "Skins"));
            read.DiscoverSkins();
            read.SelectVsrgSkin(SkinEditSession.CustomVsrgSkinName);

            var options = ManiaNoteColouringOptions.Resolve(read.CurrentVsrgSkin.Value, ManiaNoteColouring.ByLane);
            Assert.Multiple(() =>
            {
                Assert.That(options.ByBeat, Is.True);
                Assert.That(options.Palette.ColourFor(3), Is.EqualTo(Colour4.FromHex("#112233")));
                Assert.That(read.CurrentNoteColouringFor(read.CurrentVsrgSkin.Value).Mode, Is.EqualTo(RelativeSnapMode.Nearest),
                    "RhythmTyper's mode stays the one that applied");
            });
        }

        [Test]
        public void TheEditorsPictureShowsTheChoice()
        {
            using var session = SkinEditSession.OpenVsrg(skins)!;
            var area = new RectangleF(0f, 0f, 400f, 280f);
            var scratch = VsrgSkinData.ParseKeymodeLabel("7K+1");

            var byLane = VsrgSkinDiagram.ComputeInteractiveLanes(session.Skin.Vsrg, scratch, area, colouring: session.ManiaColouring);
            session.SetManiaNoteColouring(ManiaNoteColouring.ByBeat);
            var byBeat = VsrgSkinDiagram.ComputeInteractiveLanes(session.Skin.Vsrg, scratch, area, colouring: session.ManiaColouring);

            Assert.Multiple(() =>
            {
                Assert.That(byLane.Select(l => l.ReceptorColor), Is.EqualTo(byLane.Select(l => l.NoteColor)));
                Assert.That(byBeat[0].NoteColor, Is.EqualTo(byLane[0].NoteColor), "the scratch lane");
                Assert.That(byBeat[0].ReceptorColor, Is.EqualTo(byLane[0].ReceptorColor));
                Assert.That(byBeat[1].NoteColor, Is.EqualTo(Colour4.FromHex("#FF4040")));
                Assert.That(byBeat[2].NoteColor, Is.EqualTo(Colour4.FromHex("#4D7CFF")));
                Assert.That(byBeat.Skip(1).Select(l => l.ReceptorColor), Is.All.EqualTo(Colour4.FromHex("#9A9AA2")));
            });
        }

        [Test]
        public void TheEditorsPictureIsSplitAsThePlayerHasIt()
        {
            using var session = SkinEditSession.OpenVsrg(skins)!;
            session.SelectVsrgKeymode("4K Double");
            Assert.That(session.PreviewsHalves, Is.True);
            Assert.That(Gap(), Is.Positive);

            session.SplitsPlayfield = keymode => keymode != KeymodeKey.Double(8);

            Assert.That(session.PreviewsHalves, Is.False);
            Assert.That(Gap(), Is.Zero.Within(0.01f));

            float Gap()
            {
                var lanes = VsrgSkinDiagram.ComputeInteractiveLanes(session.Skin.Vsrg, session.VsrgActiveKeymodeKey,
                    new RectangleF(0f, 0f, 1200f, 280f), split: session.PreviewsHalves);
                return lanes[4].LaneRect.X - lanes[3].LaneRect.Right - (lanes[1].LaneRect.X - lanes[0].LaneRect.Right);
            }
        }

        // ---------------------------------------------------------------- 9K lane colors

        [Test]
        public void TheLanesPageOffersTheNineKeySetsByKey()
        {
            screen.SelectPage(Texts.Skins.LaneColoursPage());
            // The keymode chips hold the focus first; 9K is the last of them.
            for (int i = 0; i < SkinEditSession.VsrgKeymodes.Count; i++) Press(Key.Right);
            MoveDownTo(Texts.Skins.NineKeyColours());

            Press(Key.Enter);
            Press(Key.Down);
            Press(Key.Enter);

            Assert.That(Enumerable.Range(0, 9).Select(lane => Lane(Skin, lane)), Is.EqualTo(VsrgSkinData.AlternatingNineKeyHexes));
            Press(Key.Z, ModifierKeys.Control);
            Assert.That(Enumerable.Range(0, 9).Select(lane => Lane(Skin, lane)), Is.EqualTo(VsrgSkinData.PmsLaneHexes));
        }

        [Test]
        public void TheSetIsNoneOfTheTwoOnceALaneHasItsOwnColor()
        {
            using var session = SkinEditSession.OpenVsrg(skins)!;
            session.SelectVsrgKeymode("9K");
            Assert.That(session.VsrgNineKeyColours, Is.EqualTo(NineKeyColourSet.Pms));

            session.SetVsrgColumnColor("9K", 3, Colour4.FromHex("#010203"));
            Assert.That(session.VsrgNineKeyColours, Is.Null);

            session.SetVsrgNineKeyColours(NineKeyColourSet.Alternating);
            Assert.That(session.VsrgNineKeyColours, Is.EqualTo(NineKeyColourSet.Alternating));

            session.ResetVsrgPalette();
            Assert.That(session.VsrgNineKeyColours, Is.EqualTo(NineKeyColourSet.Pms));
        }
    }
}
