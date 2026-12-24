using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The top-of-playfield judgment hangs from the keyboard's top centre; its size and offset are settings.</summary>
    [TestFixture]
    public class JudgmentAnchorTests
    {
        private static readonly Vector2 Stage = new(1920f, 1080f);

        private static BeatmapDifficulty Chart(params string[] keys)
        {
            var diff = new BeatmapDifficulty { Name = "Anchor" };
            for (int i = 0; i < keys.Length; i++)
                diff.Notes.Add(new HitNote { Key = keys[i], StartTime = ChartTime.FromMilliseconds(100_000 + i * 500), TypeString = "tap" });
            return diff;
        }

        private static (PlayfieldDrawable Playfield, SkinManager Skins) Playfield(params string[] keys)
        {
            var skins = new SkinManager("TestSkins");
            var playfield = new PlayfieldDrawable(skins, new AudioManager(), new ScoreProcessor());
            playfield.LoadDifficulty(Chart(keys.Length == 0 ? new[] { "A" } : keys));
            return (playfield, skins);
        }

        private static Vector2 CentreAt(PlayfieldDrawable playfield, Vector2 viewport)
        {
            playfield.Keyboard.UpdateLayout(viewport, Vector2.Zero);
            return playfield.TopJudgmentPlacement(viewport.X, viewport.Y).Centre;
        }

        // The anchor worked out from the key boxes alone: the middle of their bounding box and the top of the highest one.
        private static (float MiddleX, float TopY) BoxesOf(PlayfieldDrawable playfield)
        {
            var keys = playfield.Keyboard.Keys.Values.Where(k => k.Size.X > 0f).ToList();
            float left = keys.Min(k => k.Position.X);
            float right = keys.Max(k => k.Position.X + k.Size.X);
            return ((left + right) * 0.5f, keys.Min(k => k.Position.Y));
        }

        [Test]
        public void WithTheDefaultKeyboardTheJudgmentLandsWhereItAlwaysDid()
        {
            var (playfield, _) = Playfield();

            Assert.That(CentreAt(playfield, Stage).X, Is.EqualTo(960f).Within(1e-3f));
            Assert.That(CentreAt(playfield, Stage).Y, Is.EqualTo(240f).Within(1e-3f));
            var small = CentreAt(playfield, new Vector2(1280f, 720f));
            Assert.That(small.X, Is.EqualTo(640f).Within(1e-3f));
            Assert.That(small.Y, Is.EqualTo(160f).Within(1e-3f));
            var wide = CentreAt(playfield, new Vector2(2560f, 1080f));
            Assert.That(wide.X, Is.EqualTo(1280f).Within(1e-3f));
            Assert.That(wide.Y, Is.EqualTo(240f).Within(1e-3f));
        }

        [Test]
        public void TheJudgmentFallsBackToTheCanvasPointBeforeTheKeyboardIsLaidOut()
        {
            var (playfield, _) = Playfield();

            Assert.That(playfield.Keyboard.TryGetTopCentre(out _), Is.False);
            Assert.That(playfield.TopJudgmentPlacement(1920f, 1080f).Centre, Is.EqualTo(new Vector2(960f, 240f)));
        }

        [Test]
        public void TheJudgmentFollowsTheKeyboardsOffset()
        {
            var (playfield, skins) = Playfield();
            skins.OffsetX.Value = 40f;
            skins.OffsetY.Value = -30f;

            var centre = CentreAt(playfield, Stage);

            Assert.That(centre.X, Is.EqualTo(1000f).Within(1e-3f));
            Assert.That(centre.Y, Is.EqualTo(210f).Within(1e-3f));
        }

        [Test]
        public void TheJudgmentFollowsKeySizeButKeepsItsGapAboveTheTopRow()
        {
            var (playfield, skins) = Playfield();
            skins.KeySize.Value = 2f;

            var centre = CentreAt(playfield, Stage);
            var (middleX, topY) = BoxesOf(playfield);

            Assert.That(centre.X, Is.EqualTo(middleX + JudgmentIndicator.SidewaysTrim).Within(1e-3f));
            Assert.That(centre.X, Is.Not.EqualTo(960f).Within(1f), "bigger keys move the keyboard's middle");
            Assert.That(centre.Y, Is.EqualTo(topY - JudgmentIndicator.RiseAboveKeyboard).Within(1e-3f));
            Assert.That(centre.Y, Is.EqualTo(240f).Within(1e-3f), "the gap does not grow with the keys");
        }

        [Test]
        public void TheJudgmentFollowsKeySpacing()
        {
            var (playfield, skins) = Playfield();
            skins.KeySpacing.Value = 1.5f;

            var centre = CentreAt(playfield, Stage);
            var (middleX, topY) = BoxesOf(playfield);

            Assert.That(centre.X, Is.EqualTo(middleX + JudgmentIndicator.SidewaysTrim).Within(1e-3f));
            Assert.That(centre.X, Is.Not.EqualTo(960f).Within(1f));
            Assert.That(centre.Y, Is.EqualTo(topY - JudgmentIndicator.RiseAboveKeyboard).Within(1e-3f));
        }

        [Test]
        public void ASplitKeyboardKeepsTheJudgmentBetweenItsHalves()
        {
            var (playfield, skins) = Playfield();
            skins.Split.Value = 2f;

            var centre = CentreAt(playfield, Stage);
            var halves = playfield.Keyboard.Keys;

            Assert.That(centre.X, Is.EqualTo(960f).Within(1e-3f), "the halves move apart evenly");
            Assert.That(halves["T"].Position.X + halves["T"].Size.X, Is.LessThan(centre.X), "the left half ends left of the judgment");
            Assert.That(halves["Y"].Position.X, Is.GreaterThan(centre.X), "the right half starts right of it");
            Assert.That(halves["Y"].Position.X - (halves["T"].Position.X + halves["T"].Size.X), Is.GreaterThan(290f), "the gap is open");
        }

        [Test]
        public void ANumberRowMovesTheTopEdgeTheJudgmentHangsFrom()
        {
            var (plain, _) = Playfield("Q", "W");
            var plainCentre = CentreAt(plain, Stage);
            var (withNumbers, _) = Playfield("1", "2", "Q");

            var centre = CentreAt(withNumbers, Stage);
            var (middleX, topY) = BoxesOf(withNumbers);

            Assert.That(withNumbers.Keyboard.Keys.ContainsKey("1"), Is.True);
            Assert.That(topY, Is.EqualTo(withNumbers.Keyboard.Keys["1"].Position.Y).Within(1e-3f), "the number row is the topmost");
            Assert.That(centre.Y, Is.EqualTo(topY - JudgmentIndicator.RiseAboveKeyboard).Within(1e-3f));
            Assert.That(centre.X, Is.EqualTo(middleX + JudgmentIndicator.SidewaysTrim).Within(1e-3f));
            Assert.That(centre, Is.Not.EqualTo(plainCentre), "the extra row changed the layout");
        }

        [Test]
        public void TheJudgmentOffsetMovesItInStagePixelsWhateverTheKeySize()
        {
            var (playfield, skins) = Playfield();
            skins.KeySize.Value = 2f;
            var before = CentreAt(playfield, Stage);

            skins.JudgmentOffsetX.Value = 100f;
            skins.JudgmentOffsetY.Value = -50f;
            var after = CentreAt(playfield, Stage);

            Assert.That(after.X - before.X, Is.EqualTo(100f).Within(1e-3f));
            Assert.That(after.Y - before.Y, Is.EqualTo(-50f).Within(1e-3f));

            // At two thirds of the stage size the same offset is two thirds as many pixels.
            var smallBefore = CentreAt(playfield, new Vector2(1280f, 720f));
            skins.JudgmentOffsetX.Value = 0f;
            skins.JudgmentOffsetY.Value = 0f;
            var smallZero = CentreAt(playfield, new Vector2(1280f, 720f));
            Assert.That(smallBefore.X - smallZero.X, Is.EqualTo(100f * 2f / 3f).Within(1e-3f));
            Assert.That(smallBefore.Y - smallZero.Y, Is.EqualTo(-50f * 2f / 3f).Within(1e-3f));
        }

        [Test]
        public void SizeScalesTheTopTextAndThePopupText()
        {
            Assert.That(JudgmentIndicator.FontPoints(HitResult.Perfect, 100f, 1f), Is.EqualTo(62f * 0.75f).Within(1e-4f));
            Assert.That(JudgmentIndicator.FontPoints(HitResult.Perfect, 200f, 1f), Is.EqualTo(124f * 0.75f).Within(1e-4f));
            Assert.That(JudgmentIndicator.FontPoints(HitResult.Miss, 50f, 2f), Is.EqualTo(50f * 0.5f * 2f * 0.75f).Within(1e-4f));
            Assert.That(JudgmentIndicator.PopupFontSize(100f), Is.EqualTo(12f));
            Assert.That(JudgmentIndicator.PopupFontSize(50f), Is.EqualTo(6f));
            Assert.That(JudgmentIndicator.PopupFontSize(200f), Is.EqualTo(24f));
        }

        [Test]
        public void TheNewSettingsStartAtTheirDefaults()
        {
            var skins = new SkinManager("TestSkins");

            Assert.That(skins.JudgmentSize.Value, Is.EqualTo(100f));
            Assert.That(skins.JudgmentOffsetX.Value, Is.EqualTo(0f));
            Assert.That(skins.JudgmentOffsetY.Value, Is.EqualTo(0f));
            Assert.That(skins.JudgmentSize.MinValue, Is.EqualTo(50f));
            Assert.That(skins.JudgmentSize.MaxValue, Is.EqualTo(200f));
            Assert.That(skins.JudgmentOffsetX.MinValue, Is.EqualTo(skins.OffsetX.MinValue), "the keyboard offset's range");
            Assert.That(skins.JudgmentOffsetY.MaxValue, Is.EqualTo(skins.OffsetY.MaxValue));
        }

        [Test]
        public void TheNewSettingsAreSavedAndRestoredNextTime()
        {
            string dir = Path.Combine(Path.GetTempPath(), "openrt-judgment-anchor-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var reports = new List<string>();
                using (var store = new SettingsStore(dir, reports.Add))
                {
                    var skins = new SkinManager("TestSkins");
                    store.Bind("gameplay.judgmentSize", skins.JudgmentSize);
                    store.Bind("gameplay.judgmentOffsetX", skins.JudgmentOffsetX);
                    store.Bind("gameplay.judgmentOffsetY", skins.JudgmentOffsetY);
                    skins.JudgmentSize.Value = 150f;
                    skins.JudgmentOffsetX.Value = -25f;
                    skins.JudgmentOffsetY.Value = 40f;
                    store.Flush();
                }

                using var next = new SettingsStore(dir, reports.Add);
                var restored = new SkinManager("TestSkins");
                next.Bind("gameplay.judgmentSize", restored.JudgmentSize);
                next.Bind("gameplay.judgmentOffsetX", restored.JudgmentOffsetX);
                next.Bind("gameplay.judgmentOffsetY", restored.JudgmentOffsetY);

                Assert.That(restored.JudgmentSize.Value, Is.EqualTo(150f));
                Assert.That(restored.JudgmentOffsetX.Value, Is.EqualTo(-25f));
                Assert.That(restored.JudgmentOffsetY.Value, Is.EqualTo(40f));
                Assert.That(reports, Is.Empty);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>The settings screen over a real SkinManager, for the rows and their number fields.</summary>
        private sealed class Screen : IDisposable
        {
            private readonly string dir = Path.Combine(Path.GetTempPath(), "openrt-judgment-rows-" + Guid.NewGuid().ToString("N"));
            private readonly AudioManager audio = new();
            public SkinManager Skins { get; }
            public SettingsScreen Settings { get; }

            public Screen()
            {
                Directory.CreateDirectory(dir);
                Skins = new SkinManager(Path.Combine(dir, "Skins"));
                Settings = new SettingsScreen(new SettingsEnvironment(
                    Skins, audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { }), () => { });
            }

            public void Press(Key key) => Settings.HandleKey(key, ModifierKeys.None);

            public void Type(string text)
            {
                foreach (char c in text) Settings.HandleText(c);
            }

            public void Dispose()
            {
                audio.Dispose();
                Directory.Delete(dir, true);
            }
        }

        [Test]
        public void TheRowsSitInOrderBetweenThePositionAndHidePerfect()
        {
            using var screen = new Screen();
            screen.Settings.SelectSection(Texts.Settings.SectionDuringPlay());
            screen.Settings.OpenDropdown(Texts.Settings.JudgmentPosition(), 0);
            screen.Press(Key.Escape);

            var order = new List<string?> { screen.Settings.FocusedRow };
            for (int i = 0; i < 3; i++)
            {
                screen.Press(Key.Down);
                order.Add(screen.Settings.FocusedRow);
            }

            Assert.That(order, Is.EqualTo(new[] { Texts.Settings.JudgmentPosition(), Texts.Settings.JudgmentSize(), Texts.Settings.JudgmentNudge(), Texts.Settings.BestJudgmentsOff() }));
        }

        [Test]
        public void TheOffsetRowNeedsTheTopOfThePlayfield()
        {
            using var screen = new Screen();
            Assert.That(screen.Settings.EditNumber(Texts.Settings.JudgmentNudge()), Is.True);
            screen.Press(Key.Escape);

            screen.Skins.JudgmentPosition.Value = JudgmentPosition.OnEachNote;

            Assert.That(screen.Settings.EditNumber(Texts.Settings.JudgmentNudge()), Is.False, "the row is dimmed and ignores input");
            Assert.That(screen.Settings.EditNumber(Texts.Settings.JudgmentSize()), Is.True, "size applies to both positions");
        }

        [Test]
        public void TheSizeFieldReadsAPercentageAndLimitsToItsRange()
        {
            using var screen = new Screen();
            Assert.That(screen.Settings.EditNumber(Texts.Settings.JudgmentSize()), Is.True);
            Assert.That(screen.Settings.NumberDraft, Is.EqualTo("100"));

            screen.Type("150%");
            screen.Press(Key.Enter);
            Assert.That(screen.Skins.JudgmentSize.Value, Is.EqualTo(150f));

            Assert.That(screen.Settings.EditNumber(Texts.Settings.JudgmentSize()), Is.True);
            screen.Type("500");
            screen.Press(Key.Enter);
            Assert.That(screen.Skins.JudgmentSize.Value, Is.EqualTo(200f));
            Assert.That(screen.Settings.NumberNote(Texts.Settings.JudgmentSize()), Is.EqualTo("Limited to 200%"));

            Assert.That(screen.Settings.EditNumber(Texts.Settings.JudgmentSize()), Is.True);
            screen.Type("10");
            screen.Press(Key.Enter);
            Assert.That(screen.Skins.JudgmentSize.Value, Is.EqualTo(50f));
            Assert.That(screen.Settings.NumberNote(Texts.Settings.JudgmentSize()), Is.EqualTo("Limited to 50%"));
        }

        [Test]
        public void TheOffsetFieldsReadPixelsAndLimitToTheKeyboardOffsetRange()
        {
            using var screen = new Screen();
            Assert.That(screen.Settings.EditNumber(Texts.Settings.JudgmentNudge()), Is.True);
            screen.Type("-30");
            screen.Press(Key.Tab);
            Assert.That(screen.Skins.JudgmentOffsetX.Value, Is.EqualTo(-30f));

            screen.Type("900");
            screen.Press(Key.Enter);
            Assert.That(screen.Skins.JudgmentOffsetY.Value, Is.EqualTo(500f));
            Assert.That(screen.Settings.NumberNote(Texts.Settings.JudgmentNudge()), Is.EqualTo("Limited to 500 px"));
        }
    }
}
