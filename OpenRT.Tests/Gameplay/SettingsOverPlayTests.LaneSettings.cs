using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Skinning;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Gameplay
{
    // The lane settings: where Mania's hit line stands in a play, a watched replay and a paused play, and which rows
    // each mode is offered.
    public partial class SettingsOverPlayTests
    {
        // The height of the play's window in which the hit line is read.
        private const int LaneHeight = 1080;

        private VsrgSkinData LaneSkin => skins.CurrentVsrgSkin.Value.Vsrg!;

        // The line's distance from the top of the play, as the lanes are laid out now.
        private float HitLine()
        {
            Lanes.VsrgPlayfield.UpdateLayout(1920, LaneHeight);
            return Lanes.VsrgPlayfield.Layout.ReceptorY;
        }

        [TestCase(null, null, 0.85f, false, 918f)]
        [TestCase(null, null, 0.70f, false, 756f, Description = "the lane skin's place while the setting is at its default")]
        [TestCase(0.60, null, 0.70f, false, 648f, Description = "the setting over the lane skin")]
        [TestCase(0.60, 0.75, 0.70f, false, 810f, Description = "the keymode's own over the setting")]
        [TestCase(null, 0.85, 0.70f, false, 918f, Description = "the keymode's own at the default still counts")]
        [TestCase(0.60, null, 0.85f, true, 432f)]
        [TestCase(null, null, 0.70f, true, 324f)]
        public void APlayDrawsTheHitLineWhereTheSettingsSay(double? shared, double? own, float skin, bool upscroll, float line)
        {
            LaneSkin.ReceptorPosition = skin;
            Settings.Upscroll.Value = upscroll;
            if (shared is double all) Settings.ReceptorPosition.Value = all;
            if (own is double mine) Settings.SetProfileReceptorPosition(KeymodeKey.Vsrg(4), mine);

            Start(ChartOf(GameMode.Vsrg));

            Assert.That(HitLine(), Is.EqualTo(line));
        }

        [Test]
        public void AWatchedReplayDrawsTheHitLineWhereTheSettingsSay()
        {
            Start(ChartOf(GameMode.Vsrg));
            RunTo(1000);
            clock.CurrentTime = 20_000;
            Call("ShowResults");
            HangGuard.Until(() => Get<PlayResult>("playResult") is { ReplayPath: not null }, "the replay to be saved");
            Settings.ReceptorPosition.Value = 0.6;

            Call("StartReplayPlayback", Get<PlayResult>("playResult").ReplayPath);
            OnTestClock();

            Assert.That((Lanes.IsWatchingReplay, HitLine()), Is.EqualTo((true, 648f)));
        }

        [Test]
        public void AHitLineMovedUnderTheSettingsShowsAtOnce()
        {
            Start(ChartOf(GameMode.Vsrg));
            RunTo(800);
            Assert.That(HitLine(), Is.EqualTo(918f));
            double speed = Lanes.VsrgPlayfield.ScrollPixelsPerSecond;
            CtrlO();

            Settings.ReceptorPosition.Value = 0.6;
            Tick();

            // Read before anything lays the lanes out again, so that the tick alone has moved the line.
            Assert.That((Lanes.VsrgPlayfield.Layout.ReceptorY, Lanes.VsrgPlayfield.ScrollPixelsPerSecond),
                Is.EqualTo((MathF.Round(Lanes.VsrgPlayfield.Layout.ViewportHeight * 0.6f), speed)));
        }

        [Test]
        public void ANoteReachesAMovedHitLineAtItsTimeAtTheSpeedSet()
        {
            Settings.ReceptorPosition.Value = 0.6;
            Start(ChartOf(GameMode.Vsrg));
            HitLine();
            var layout = Lanes.VsrgPlayfield.Layout;
            var curve = VsrgScrollCurve.FromDifficulty(Lanes.ActiveDifficulty!);
            long due = TimeSpan.FromMilliseconds(1000).Ticks;
            long halfSecondBefore = TimeSpan.FromMilliseconds(500).Ticks;

            Assert.Multiple(() =>
            {
                Assert.That(layout.ComputeNoteY(curve, due, due), Is.EqualTo(layout.ReceptorY));
                Assert.That(layout.ComputeNoteY(curve, due, halfSecondBefore),
                    Is.EqualTo(layout.ReceptorY - (float)(layout.ScrollPixelsPerSecond * 0.5)).Within(0.01f));
            });
        }

        // The space between the middle lanes that no other two lanes have, as the lanes are laid out now.
        private float GapBetweenTheHands()
        {
            Lanes.VsrgPlayfield.UpdateLayout(1920, LaneHeight);
            return LaidOutGap();
        }

        private float LaidOutGap()
        {
            var lanes = Lanes.VsrgPlayfield.Layout.VisualColumns;
            int middle = lanes.Count / 2;
            return lanes[middle].X - lanes[middle - 1].Right - (lanes[1].X - lanes[0].Right);
        }

        private static readonly KeymodeKey TwelveK = KeymodeKey.Vsrg(12);

        [TestCase(true, null, true)]
        [TestCase(false, null, false)]
        [TestCase(true, false, false, Description = "the keymode's own over the setting")]
        [TestCase(false, true, true, Description = "the keymode's own over the setting")]
        public void AChartOfTwoHalvesIsSplitWhereTheSettingsSay(bool shared, bool? own, bool split)
        {
            Settings.SplitPlayfield.Value = shared;
            Settings.SetProfileSplitPlayfield(TwelveK, own);

            Start(ChartOf(GameMode.Vsrg, 12));

            Assert.That(Lanes.Keymode, Is.EqualTo(TwelveK), "a keymode of one block, so the chart alone asks for the gap");
            Assert.That(GapBetweenTheHands(), split ? Is.EqualTo(24f) : Is.Zero);
        }

        [Test]
        public void APlayfieldIsSplitUntilThePlayerSaysOtherwise()
        {
            Start(ChartOf(GameMode.Vsrg, 12));
            Assert.That(GapBetweenTheHands(), Is.EqualTo(24f));

            Start(ChartOf(GameMode.Vsrg, 10));
            Assert.That(GapBetweenTheHands(), Is.Zero, "a chart of one block");
        }

        [Test]
        public void OneKeymodeKeptAsOneBlockLeavesTheOthersSplit()
        {
            Settings.SetProfileSplitPlayfield(TwelveK, false);

            Start(ChartOf(GameMode.Vsrg, 12));
            Assert.That(GapBetweenTheHands(), Is.Zero);

            Start(ChartOf(GameMode.Vsrg, 14));
            Assert.That(GapBetweenTheHands(), Is.EqualTo(24f));
        }

        [Test]
        public void SplittingThePlayfieldUnderTheSettingsShowsAtOnceAndChangesOnlyTheLook()
        {
            Start(ChartOf(GameMode.Vsrg, 12));
            RunTo(800);
            var (keymode, keys, judged) = (Lanes.Keymode, Lanes.KeybindMap, Scores.Judgments.Count);
            CtrlO();
            Assert.That(GapBetweenTheHands(), Is.EqualTo(24f));
            var block = RowsFor(GameMode.Vsrg).Single(row => row.Label == OpenRT.Texts.Settings.SplitPlayfield());

            block.Activate();
            Tick();

            // Read before anything lays the lanes out again, so that the tick alone has closed the gap.
            Assert.That(LaidOutGap(), Is.Zero);
            Assert.That((Lanes.Keymode, Lanes.KeybindMap, Scores.Judgments.Count), Is.EqualTo((keymode, keys, judged)));

            block.Activate();
            Tick();
            Assert.That(LaidOutGap(), Is.Positive);
        }

        [Test]
        public void AWatchedReplayIsSplitByTheSettingOfTheOneWhoWatchesIt()
        {
            Start(ChartOf(GameMode.Vsrg, 12));
            RunTo(1000);
            clock.CurrentTime = 20_000;
            Call("ShowResults");
            HangGuard.Until(() => Get<PlayResult>("playResult") is { ReplayPath: not null }, "the replay to be saved");
            Settings.SplitPlayfield.Value = false;

            Call("StartReplayPlayback", Get<PlayResult>("playResult").ReplayPath);
            OnTestClock();

            Assert.That((Lanes.IsWatchingReplay, GapBetweenTheHands()), Is.EqualTo((true, 0f)));
        }

        [TestCase("4K", false)]
        [TestCase("7K+1", false)]
        [TestCase("8K", true)]
        [TestCase("12K", true)]
        [TestCase("14K+2", true)]
        [TestCase("3K Double", true, Description = "made by a chart file alone; the game names no such layout")]
        public void OnlyAKeymodeWithSuchChartsIsOfferedASplitOfItsOwn(string name, bool offered)
        {
            Assert.That(KeymodeKey.TryParse(name, out var keymode), Is.True);
            var rows = SettingsCatalog.Build(
                    new SettingsEnvironment(skins, audio, () => new[] { "default" }, () => "default", _ => { },
                        () => true, () => { }, () => { }, Vsrg: Settings, ActiveKeymode: () => keymode), GameMode.Vsrg, keymode)
                .SelectMany(section => section.Rows)
                .Where(row => row.Label == OpenRT.Texts.Settings.KeymodeSplitPlayfield()).ToList();

            Assert.That(rows, Has.Count.EqualTo(offered ? 1 : 0));
        }

        // The rows the settings offer while a mode is the current one.
        private List<SettingRow> RowsFor(GameMode mode) => SettingsCatalog.Build(
                new SettingsEnvironment(skins, audio, () => new[] { "default" }, () => "default", _ => { },
                    () => true, () => { }, () => { }, Vsrg: Settings), mode)
            .SelectMany(section => section.Rows)
            .ToList();

        [TestCase(GameMode.Typing, true)]
        [TestCase(GameMode.Vsrg, false)]
        public void StoryboardVisualsIsOfferedOnlyWhereAStoryboardIsShown(GameMode mode, bool offered)
        {
            bool found = RowsFor(mode).Any(row => row.Label == OpenRT.Texts.Settings.StoryboardEffects());

            Assert.That(found, Is.EqualTo(offered));
        }

        [Test]
        public void TheKeymodesOwnHitLineStartsWhereTheLineStands()
        {
            LaneSkin.ReceptorPosition = 0.7f;
            var own = RowsFor(GameMode.Vsrg).Single(row => row.Label == OpenRT.Texts.Settings.OwnHitLine());

            own.Activate();

            Assert.That(Settings.GetProfile(KeymodeKey.Vsrg(4))?.ReceptorPosition, Is.EqualTo(0.7).Within(0.001));
        }

        [TestCase(GameMode.Typing)]
        [TestCase(GameMode.Vsrg)]
        public void EachModeIsOfferedTheOneMarvelousSwitch(GameMode mode)
        {
            var rows = RowsFor(mode).Where(row => row.Label == OpenRT.Texts.Settings.TopJudgmentShown()).ToList();

            Assert.That(rows, Has.Count.EqualTo(1));
        }

        [Test]
        public void AnOffSavedWhileItWasTheDefaultIsNotReadAndAChoiceMadeNowIsKept()
        {
            string file = Path.Combine(root, "settings.json");
            File.WriteAllText(file, "{ \"gameplay.showMarvelous\": false }");
            var fresh = new SkinManager(Path.Combine(root, "Skins"));
            Set("skinManager", fresh);

            Call("BindSettings");
            Assert.That(fresh.ShowMarvelousJudgments.Value, Is.True);

            fresh.ShowMarvelousJudgments.Value = false;
            Get<SettingsStore>("settings").Flush();
            var later = new SkinManager(Path.Combine(root, "Skins"));
            Set("skinManager", later);
            Call("BindSettings");
            Assert.That(later.ShowMarvelousJudgments.Value, Is.False);
        }

        [Test]
        public void ShowMarvelousIsGrayedOutWhileHidePerfectJudgmentsIsOn()
        {
            bool Enabled() => RowsFor(GameMode.Vsrg).Single(row => row.Label == OpenRT.Texts.Settings.TopJudgmentShown()).Enabled;
            Assert.That(Enabled(), Is.True);

            skins.HidePerfectJudgments.Value = true;

            Assert.That(Enabled(), Is.False);
        }
    }
}
