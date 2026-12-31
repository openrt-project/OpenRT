using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.MapDownloads;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Tests.MapDownloads;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>Which presses on the game's own screens click: keys and pointer through the queues the window fills.</summary>
    [TestFixture]
    public class MenuClickScreenTests
    {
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
            canvas?.Dispose();
            canvas = null;
        }

        private static int Clicks(ScreenRig rig) => rig.MenuSounds.Count("buttonsound");

        // How many clicks an input gives.
        private static int ClicksOf(ScreenRig rig, Action input)
        {
            int before = Clicks(rig);
            input();
            return Clicks(rig) - before;
        }

        [Test]
        public void TheClickIsTheButtonSoundAtTheButtonsVolume()
        {
            using var rig = new ScreenRig();

            rig.Press(Key.F1);

            Assert.That(rig.MenuSounds.Played, Is.EqualTo(new[] { ("buttonsound", 1.0f) }));
        }

        [Test]
        public void TypingAndMovingOverTheSongListGiveNoClicks()
        {
            using var rig = new ScreenRig();

            Assert.Multiple(() =>
            {
                Assert.That(ClicksOf(rig, () => rig.Type("al ha")), Is.Zero, "typing a search, spaces included");
                Assert.That(ClicksOf(rig, () => rig.Press(Key.Down)), Is.Zero);
                Assert.That(ClicksOf(rig, () => rig.Press(Key.Up)), Is.Zero);
                Assert.That(ClicksOf(rig, () => rig.Press(Key.Tab)), Is.Zero);
                Assert.That(ClicksOf(rig, () => rig.Press(Key.Escape)), Is.EqualTo(1), "Esc clears the search");
                Assert.That(ClicksOf(rig, () => rig.Press(Key.Escape)), Is.Zero, "with no search Esc does nothing");
            });
        }

        [Test]
        public void AButtonOfSongSelectClicksOnceForThePointer()
        {
            using var rig = new ScreenRig();
            var button = new RectangleF(1600f, 20f, 100f, 40f);
            rig.ShowSongSelectControls(new[] { new SongSelectHit(SongSelectHit.ModsAction, 0, button) }, Array.Empty<OpenRT.Beatmaps.ChartListItem>());

            int clicks = ClicksOf(rig, () => rig.Click(button));

            Assert.That((rig.Mods.IsOpen, clicks), Is.EqualTo((true, 1)));
        }

        [Test]
        public void TheModSelectClicksForItsKeysAndForClosingIt()
        {
            using var rig = new ScreenRig();

            Assert.Multiple(() =>
            {
                Assert.That(ClicksOf(rig, () => rig.Press(Key.F1)), Is.EqualTo(1), "F1 opens it");
                Assert.That(ClicksOf(rig, () => rig.Press(Key.Down)), Is.Zero, "moving the focus");
                Assert.That(ClicksOf(rig, () => rig.Press(Key.Up)), Is.Zero, "moving back to a toggle mod");
                Assert.That(ClicksOf(rig, () => rig.Press(Key.Enter)), Is.EqualTo(1), "a mod is switched");
                Assert.That(ClicksOf(rig, () => rig.Press(Key.Escape)), Is.EqualTo(1), "Esc closes it");
                Assert.That(rig.Mods.IsOpen, Is.False);
                rig.Press(Key.F1);
                Assert.That(ClicksOf(rig, () => rig.Click(new System.Numerics.Vector2(5f, 1070f))), Is.EqualTo(1), "a press beside it closes it");
                Assert.That(rig.Mods.IsOpen, Is.False);
            });
        }

        [Test]
        public void EnterClicksOnSongSelectOnlyWithASongToStart()
        {
            using var rig = new ScreenRig();
            Assert.That(ClicksOf(rig, () => rig.Press(Key.Enter)), Is.Zero, "an empty list");

            rig.Charts.PopulateBeatmaps(rig.Sets);

            Assert.That(ClicksOf(rig, () => rig.Press(Key.Enter)), Is.EqualTo(1));
        }

        // Presses of the pointer that a screen's own code answers.
        private static IEnumerable<TestCaseData> ScreenPresses()
        {
            static TestCaseData Case(string name, Action<ScreenRig> open, Action<ScreenRig> press) =>
                new TestCaseData(open, press).SetName($"{{m}}({name})");

            yield return Case("music, the profile", Music, rig => rig.Click(MusicHits(rig).First(hit => hit.Kind == MusicHitKind.UserPill).Rect));
            yield return Case("music, a set", Music, rig => rig.Click(MusicHits(rig).Last(hit => hit.Kind == MusicHitKind.Set).Rect));
            yield return Case("rulesets", Rulesets, rig => rig.Click(RulesetHits(rig).FilterTabs[1]));
            yield return Case("skin editor", SkinEditor, rig => rig.Click(ScreenRig.Drawn<EditorHits>(rig.SkinEditor, "Hits").Tabs[1]));
            yield return Case("skin editor, back", SkinEditor, rig =>
            {
                rig.Click(ScreenRig.Drawn<EditorHits>(rig.SkinEditor, "Hits").Back);
                Assert.That(rig.Get<bool>("skinEditorOpen"), Is.False);
            });
            yield return Case("settings, a color", rig =>
            {
                Settings(rig);
                rig.Page.SelectSection("Appearance");
                rig.Draw(canvas!);
            }, rig =>
            {
                rig.Click(ScreenRig.Drawn<IReadOnlyList<KitControls.RowHit>>(rig.Page, "Hits")
                    .First(hit => hit.Part == KitControls.HitPart.ColourSwatch).Rect);
                Assert.That(rig.Page.HasColourPicker, Is.True);
            });
        }

        private static void Music(ScreenRig rig)
        {
            rig.Call("OpenMusic");
            rig.Draw(canvas!);
        }

        private static void Rulesets(ScreenRig rig)
        {
            rig.Call("OpenRulesetManager");
            rig.Draw(canvas!);
        }

        private static void Settings(ScreenRig rig)
        {
            rig.Call("OpenSettings");
            rig.Draw(canvas!);
        }

        private static void SkinEditor(ScreenRig rig)
        {
            rig.Call("OpenSettings");
            rig.Call("OpenSkinEditor");
            rig.Draw(canvas!);
        }

        private static IReadOnlyList<MusicHit> MusicHits(ScreenRig rig) =>
            ScreenRig.Drawn<IReadOnlyList<MusicHit>>(rig.Get<MusicScreen>("musicScreen"), "Hits");

        private static RulesetManagerHits RulesetHits(ScreenRig rig) => ScreenRig.Drawn<RulesetManagerHits>(rig.Manager, "Hits");

        [TestCaseSource(nameof(ScreenPresses))]
        public void EveryScreenClicksOnceForItsOwnControls(Delegate open, Delegate press)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var rig = new ScreenRig();
            ((Action<ScreenRig>)open)(rig);

            Assert.That(ClicksOf(rig, () => ((Action<ScreenRig>)press)(rig)), Is.EqualTo(1));
        }

        [Test]
        public void TheSettingsPageClicksForItsButtonsAndNotForMovingOrTyping()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var rig = new ScreenRig();
            rig.Call("OpenSettings");
            rig.Draw(canvas!);
            var tabs = ScreenRig.Drawn<IReadOnlyList<RectangleF>>(rig.Page, "Tabs");

            Assert.Multiple(() =>
            {
                Assert.That(ClicksOf(rig, () => rig.Click(tabs[1])), Is.EqualTo(1), "a section");
                Assert.That(ClicksOf(rig, () => rig.Press(Key.Down)), Is.Zero);
                Assert.That(ClicksOf(rig, () => rig.Press(Key.Right)), Is.Zero, "stepping a value");
                Assert.That(ClicksOf(rig, () => rig.Type("volume")), Is.Zero, "typing a search");
                Assert.That(ClicksOf(rig, () => rig.Press(Key.Escape)), Is.EqualTo(1), "Esc clears the search");
                Assert.That(ClicksOf(rig, () => rig.Press(Key.Escape)), Is.EqualTo(1), "Esc leaves the page");
                Assert.That(rig.PageOpen, Is.False);
            });
        }

        [Test]
        public void ChoosingWhatIsAlreadyChosenGivesNoClick()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var rig = new ScreenRig();
            Settings(rig);
            Assert.That(ClicksOf(rig, () => rig.Click(ScreenRig.Drawn<IReadOnlyList<RectangleF>>(rig.Page, "Tabs")[0])), Is.Zero, "the section on show");
            rig.Press(Key.Escape);

            Rulesets(rig);
            rig.Click(RulesetHits(rig).FilterTabs[1]);
            rig.Draw(canvas!);

            Assert.That(ClicksOf(rig, () => rig.Click(RulesetHits(rig).FilterTabs[1])), Is.Zero);
        }

        [Test]
        public void DraggingASliderGivesNoClick()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var rig = new ScreenRig();
            Settings(rig);
            int sections = ScreenRig.Drawn<IReadOnlyList<RectangleF>>(rig.Page, "Tabs").Count;
            IEnumerable<KitControls.RowHit> Sliders() => ScreenRig.Drawn<IReadOnlyList<KitControls.RowHit>>(rig.Page, "Hits")
                .Where(hit => hit.Part == KitControls.HitPart.Slider);
            for (int i = 0; i < sections && !Sliders().Any(); i++)
            {
                rig.Press(Key.Tab, ModifierKeys.Control);
                rig.Draw(canvas!);
            }
            var track = Sliders().First().Track;
            var start = ScreenRig.Centre(track);

            Assert.That(ClicksOf(rig, () =>
            {
                rig.Down(start);
                rig.Move(start with { X = track.X + 1f });
                rig.Release(start with { X = track.X + 1f });
            }), Is.Zero);
        }

        // The list waits for the release, because the press can become a drag.
        [TestCase(false, 1)]
        [TestCase(true, 0)]
        public void ASongClicksWhenThePointerLetsItGoAndNotForADrag(bool dragged, int heard)
        {
            using var rig = new ScreenRig();
            rig.Charts.PopulateBeatmaps(rig.Sets);
            var other = rig.Charts.Items.First(item => !ReferenceEquals(item.Difficulty, rig.Charts.SelectedDifficulty));
            var row = new RectangleF(900f, 400f, 800f, 72f);
            rig.ShowSongSelectControls(new[] { new SongSelectHit(SongSelectHit.RowAction, 0, row) }, new[] { other });
            var at = ScreenRig.Centre(row);

            Assert.That(ClicksOf(rig, () => rig.Down(at)), Is.Zero);
            if (dragged) rig.Move(at with { Y = at.Y + 200f });

            Assert.That(ClicksOf(rig, () => rig.Release(dragged ? at with { Y = at.Y + 200f } : at)), Is.EqualTo(heard));
        }

        [Test]
        public void ARefusedPressGivesNoClick()
        {
            using var rig = new ScreenRig();
            rig.Call("OpenRulesetManager");
            Assert.That(ClicksOf(rig, () => rig.Press(Key.Delete)), Is.Zero, "rules that came with the game stay");
            Assert.That(rig.Manager.NoticeText, Is.Not.Null.And.Not.Empty);
            rig.Press(Key.Escape);

            rig.Call("OpenSettings");
            rig.Page.SelectSection(Texts.Settings.SectionDuringPlay());
            rig.Page.BeginKeyCapture(Texts.Settings.FreeTypingKey());
            Assert.That(ClicksOf(rig, () => rig.Press(Key.A)), Is.Zero, "a key that plays use");
            Assert.That(rig.Page.IsCapturingKey, Is.True);
            Assert.That(ClicksOf(rig, () => rig.Press(Key.F2)), Is.EqualTo(1));
        }

        [Test]
        public void AScreenThatClosesForAnotherClicksOnce()
        {
            using var rig = new ScreenRig();
            rig.Call("OpenMusic");

            Assert.That(ClicksOf(rig, () => rig.Press(Key.P, ModifierKeys.Control)), Is.EqualTo(1));
            Assert.That((rig.Get<MusicScreen>("musicScreen").IsOpen, rig.Get<ProfileScreen>("profileScreen").IsOpen), Is.EqualTo((false, true)));
            Assert.That(ClicksOf(rig, () => rig.Press(Key.O, ModifierKeys.Control)), Is.EqualTo(1));
            Assert.That(rig.PanelOpen, Is.True);
        }

        [Test]
        public void WhatTheGameDoesByItselfGivesNoClick()
        {
            using var rig = new ScreenRig();
            rig.Charts.PopulateBeatmaps(rig.Sets);
            rig.Set("currentBeatmapSet", rig.Charts.SelectedSet);
            rig.Set("currentDifficulty", rig.Charts.SelectedDifficulty);
            string playing = rig.Charts.SelectedDifficulty!.ChartHash;

            Assert.That(ClicksOf(rig, () => rig.Call("PlayerNext")), Is.Zero, "the song changes");
            Assert.That(rig.Charts.SelectedDifficulty!.ChartHash, Is.Not.EqualTo(playing));
            Assert.That(ClicksOf(rig, () => rig.Call("OpenProfile")), Is.Zero, "a screen comes up");
        }

        [Test]
        public void TheVolumeKeysGiveNoClick()
        {
            using var rig = new ScreenRig();

            Assert.That(ClicksOf(rig, () =>
            {
                foreach (var key in new[] { Key.Up, Key.Down, Key.Right }) rig.Press(key, ModifierKeys.Alt);
            }), Is.Zero);
            Assert.That(rig.Get<OpenRT.Audio.VolumeControlState>("volumeControl").Visible, Is.True);
        }

        [Test]
        public void RightClickOnAKeyBindingClicksOnlyWhenItClears()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var rig = new ScreenRig();
            Settings(rig);
            rig.Page.SelectSection(Texts.Settings.SectionDuringPlay());
            Assert.That(rig.Page.BeginKeyCapture(Texts.Settings.FreeTypingKey()), Is.True);
            rig.Press(Key.F2);
            rig.Draw(canvas!);
            var rows = ScreenRig.Drawn<IReadOnlyList<SettingRow?>>(rig.Page, "Rows");
            var button = ScreenRig.Drawn<IReadOnlyList<KitControls.RowHit>>(rig.Page, "Hits")
                .First(hit => hit.Part == KitControls.HitPart.Button && hit.Index >= 0 && rows[hit.Index]?.Label == Texts.Settings.FreeTypingKey()).Rect;

            Assert.That(ClicksOf(rig, () => rig.RightClick(button)), Is.EqualTo(1));
            Assert.That(ClicksOf(rig, () => rig.RightClick(button)), Is.Zero, "already unbound");
        }

        private sealed class EmptyLayer : InputLayer
        {
            public override bool IsOpen => true;
        }

        private sealed class GetMapsOnlyLayer : InputLayer
        {
            private readonly GetMapsScreen screen;
            public GetMapsOnlyLayer(GetMapsScreen screen) => this.screen = screen;
            public override bool IsOpen => screen.IsOpen;
            public override bool IsModal => true;
            public override bool IsClosable => true;
            public override bool Contains(System.Numerics.Vector2 point) => true;
            public override void Close() => screen.Close();
            public override bool HandleKeyDown(in TimestampedKeyEvent e) => screen.HandleKey(e.Key, e.Modifiers);
            public override bool HandlePointerDown(System.Numerics.Vector2 point, double timestampMs) { screen.PointerDown(point); return true; }
            public override bool HandleText(char character) { screen.HandleText(character); return true; }
        }

        [Test]
        public void GetMapsClicksForControlsAndNotForTypingOrMoving()
        {
            // Sign-in card: typing and an empty submit give none; Reveal and Stay signed in click.
            using (var card = new GetMapsWorld(signedIn: false))
            {
                card.Screen.Open();
                int cardClicks = 0;
                var cardStack = new InputStack(new EmptyLayer(), menuClick: () => cardClicks++);
                cardStack.Push(new GetMapsOnlyLayer(card.Screen));
                int PressCard(Key key, ModifierKeys mod = ModifierKeys.None)
                {
                    int before = cardClicks;
                    cardStack.KeyDown(new TimestampedKeyEvent(key, true, mod, 0.0, false));
                    card.Step();
                    return cardClicks - before;
                }
                Assert.That(PressCard(Key.Enter), Is.Zero, "refused empty submit");
                card.Focus(GetMapsFocus.SignInReveal);
                Assert.That(PressCard(Key.Enter), Is.EqualTo(1), "reveal toggle");
            }

            // Maps page: search typing gives none; sorts, filters, account panel and downloads click.
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var maps = new GetMapsWorld();
            try
            {
                maps.World.Server.Hold = (0, release.Task);
                var map1 = DownloadWorld.RhythmTyper(1, mapsetId: "set-1", noteAt: 1000);
                var map2 = DownloadWorld.RhythmTyper(2, mapsetId: "set-2", noteAt: 1001);
                maps.OpenWith(map1, map2);
                maps.World.Service.Downloads.Add(maps.World.Listed(map1));
                maps.World.Service.Downloads.Add(maps.World.Listed(map2));
                maps.Until(() => maps.Model.Queue.Count == 2 && maps.Model.Queue.All(j => j.Item.State is DownloadState.Downloading), "downloads to start");

                int clicks = 0;
                var stack = new InputStack(new EmptyLayer(), menuClick: () => clicks++);
                stack.Push(new GetMapsOnlyLayer(maps.Screen));
                int PressKey(Key key, ModifierKeys mod = ModifierKeys.None)
                {
                    int before = clicks;
                    stack.KeyDown(new TimestampedKeyEvent(key, true, mod, 0.0, false));
                    maps.Step();
                    return clicks - before;
                }

                // Typing a search gives no click; Esc clears filters and clicks once.
                int beforeType = clicks;
                foreach (char c in "alpha")
                {
                    stack.KeyDown(new TimestampedKeyEvent(Key.A, true, ModifierKeys.None, 0.0, false));
                    stack.Text(c);
                }
                maps.Step(400.0);
                Assert.That(clicks - beforeType, Is.Zero, "typing a search");
                Assert.That(PressKey(Key.Escape), Is.EqualTo(1), "clearing search");

                // Sorts: Newest again gives none; another sort clicks.
                maps.Focus(GetMapsFocus.Sort);
                Assert.That(PressKey(Key.Enter), Is.Zero, "already on Newest");
                Assert.That(PressKey(Key.Right), Is.Zero, "moving focus across sorts");
                Assert.That(PressKey(Key.Enter), Is.EqualTo(1), "choosing another sort");

                // Filters panel: open clicks, Left/Right steps silently, Enter clicks, Esc closes and clicks.
                maps.Focus(GetMapsFocus.Filters);
                Assert.That(PressKey(Key.Enter), Is.EqualTo(1), "opening filters");
                Assert.That(PressKey(Key.Right), Is.Zero, "stepping filter with arrow");
                Assert.That(PressKey(Key.Enter), Is.EqualTo(1), "stepping filter with Enter");
                Assert.That(PressKey(Key.Escape), Is.EqualTo(1), "closing filters");

                // Account panel: open clicks, Esc closes and clicks.
                maps.Focus(GetMapsFocus.Account);
                Assert.That(PressKey(Key.Enter), Is.EqualTo(1), "opening account panel");
                Assert.That(PressKey(Key.Escape), Is.EqualTo(1), "closing account panel");

                // Downloads tab: Map again gives none; switching to Downloads clicks; Pause all and Cancel all question click; cancelling a row clicks.
                maps.Focus(GetMapsFocus.SideTabs);
                Assert.That(PressKey(Key.Enter), Is.Zero, "already on Map tab");
                Assert.That(PressKey(Key.Right), Is.Zero, "moving to Downloads tab");
                Assert.That(PressKey(Key.Enter), Is.EqualTo(1), "switching to Downloads tab");
                maps.Focus(GetMapsFocus.QueueHeader);
                Assert.That(PressKey(Key.Enter), Is.EqualTo(1), "Pause all");
                Assert.That(PressKey(Key.Right), Is.Zero, "moving to Cancel all");
                Assert.That(PressKey(Key.Enter), Is.EqualTo(1), "asking Cancel all");
                Assert.That(PressKey(Key.Escape), Is.EqualTo(1), "keeping downloads");
                maps.Focus(GetMapsFocus.Queue);
                Assert.That(PressKey(Key.Right), Is.Zero, "moving to Cancel button");
                Assert.That(PressKey(Key.Enter), Is.EqualTo(1), "cancelling a download row");
            }
            finally
            {
                release.TrySetResult();
            }
        }

        [Test]
        public void ClearFinishedGivesNoClickWhenNoFinishedDownloads()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var maps = new GetMapsWorld();
            var map1 = DownloadWorld.RhythmTyper(1, mapsetId: "set-1", noteAt: 1000);
            maps.OpenWith(map1);
            maps.World.Service.Downloads.Add(maps.World.Listed(map1));
            maps.Until(() => maps.Model.Summary.Finished == 1, "download to finish");

            int clicks = 0;
            var stack = new InputStack(new EmptyLayer(), menuClick: () => clicks++);
            stack.Push(new GetMapsOnlyLayer(maps.Screen));
            maps.Focus(GetMapsFocus.SideTabs);
            stack.KeyDown(new TimestampedKeyEvent(Key.Right, true, ModifierKeys.None, 0.0, false));
            stack.KeyDown(new TimestampedKeyEvent(Key.Enter, true, ModifierKeys.None, 0.0, false));
            maps.Step();

            var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            var chart = UiCapture.BuildVsrgSampleCharts()[0];
            canvas.Renderer.Begin(canvas.Target.Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
            maps.Screen.Draw(canvas.Renderer, theme, canvas.Images, chart);
            canvas.Renderer.End(present: false);
            var clear = ScreenRig.Centre(maps.Screen.Hits.First(h => h.Kind == GetMapsHitKind.Button && h.Index == (int)GetMapsButton.ClearFinished).Rect);

            int ClickAt(System.Numerics.Vector2 point)
            {
                int before = clicks;
                stack.PointerDown(point, 0.0);
                maps.Step();
                return clicks - before;
            }

            Assert.That(ClickAt(clear), Is.EqualTo(1), "clearing a finished download");
            Assert.That(maps.Model.Summary.Finished, Is.Zero);
            Assert.That(ClickAt(clear), Is.Zero, "Clear finished with no finished downloads");
        }

        [Test]
        public void UndoShortcutClicksInsideSettingsAndSidebar()
        {
            using var rig = new ScreenRig();
            int undone = 0;

            rig.Call("OpenSettings");
            rig.Toasts.PostAction("Changed", "Detail", "Undo", "Ctrl+Z", () => undone++);
            Assert.That(ClicksOf(rig, () => rig.Press(Key.Z, ModifierKeys.Control)), Is.EqualTo(1), "settings page undo");
            Assert.That(undone, Is.EqualTo(1));
            Assert.That(ClicksOf(rig, () => rig.Press(Key.Z, ModifierKeys.Control)), Is.Zero, "no toast left on page");
            rig.Press(Key.Escape);

            rig.Press(Key.O, ModifierKeys.Control);
            Assert.That(rig.PanelOpen, Is.True);
            rig.Toasts.PostAction("Changed", "Detail", "Undo", "Ctrl+Z", () => undone++);
            Assert.That(ClicksOf(rig, () => rig.Press(Key.Z, ModifierKeys.Control)), Is.EqualTo(1), "settings sidebar undo");
            Assert.That(undone, Is.EqualTo(2));
            Assert.That(ClicksOf(rig, () => rig.Press(Key.Z, ModifierKeys.Control)), Is.Zero, "no toast left in sidebar");
        }

        [Test]
        public void HeaderNextGivesNoClickWhenListeningWithNothingNext()
        {
            using var rig = new ScreenRig();
            var player = rig.Get<OpenRT.Audio.MusicPlayer>("musicPlayer");
            string key = player.Library!.Songs[0].Key;
            player.Queue.Repeat = OpenRT.Audio.RepeatMode.Off;
            player.Play(key, new[] { key }, OpenRT.Audio.MusicSource.All);
            Assert.That(player.IsListening, Is.True);

            var nextButton = new RectangleF(1500f, 20f, 40f, 40f);
            rig.ShowSongSelectControls(new[] { new SongSelectHit(SongSelectHit.NextSongAction, 0, nextButton) }, Array.Empty<OpenRT.Beatmaps.ChartListItem>());

            Assert.That(ClicksOf(rig, () => rig.Click(nextButton)), Is.Zero);
        }

        [Test]
        public void MusicPreviousGivesNoClickWithOnlyQueuedSongs()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var rig = new ScreenRig();
            var player = rig.Get<OpenRT.Audio.MusicPlayer>("musicPlayer");
            player.Queue.Add(player.Library!.Songs[0].Key);
            Assert.That(player.CurrentSong, Is.Null);
            Assert.That(player.Queue.UpNext.Count, Is.EqualTo(1));

            Music(rig);
            var previous = MusicHits(rig).First(hit => hit.Kind == MusicHitKind.Previous).Rect;

            Assert.That(ClicksOf(rig, () => rig.Click(previous)), Is.Zero);
        }

        [Test]
        public void ScoreSpeedScopeClicksOnlyWhenScopeChanges()
        {
            using var rig = new ScreenRig();
            var speedRect = new RectangleF(1000f, 300f, 100f, 32f);
            var allRect = new RectangleF(1108f, 300f, 100f, 32f);
            rig.SongSelect.SyncScores(Array.Empty<ScoreRow>(), ScoreListState.Empty, r7Mode: false, chartKey: "c1",
                viewportHeight: 260f, hasLibrary: true, allSpeeds: false, showSpeedScope: true, ratePermille: 1250);
            rig.ShowSongSelectControls(new[]
            {
                new SongSelectHit(SongSelectHit.ScoreScopeSpeedAction, -1, speedRect),
                new SongSelectHit(SongSelectHit.ScoreScopeAllAction, -1, allRect)
            }, Array.Empty<OpenRT.Beatmaps.ChartListItem>());

            Assert.Multiple(() =>
            {
                Assert.That(ClicksOf(rig, () => rig.Click(speedRect)), Is.Zero, "already on current speed");
                Assert.That(ClicksOf(rig, () => rig.Click(allRect)), Is.EqualTo(1), "switching to all speeds");
                Assert.That(ClicksOf(rig, () => rig.Click(allRect)), Is.Zero, "already on all speeds");
                Assert.That(ClicksOf(rig, () => rig.Click(speedRect)), Is.EqualTo(1), "switching back to current speed");
            });
        }

        [Test]
        public void LocalOffsetResetClicksOnlyWhenOffsetChanges()
        {
            using var rig = new ScreenRig();
            var set = rig.Sets[0];
            var diff = set.Difficulties[0];
            diff.HasNoIdentity = false;
            diff.ChartHash = new string('a', 64);

            rig.Charts.PopulateBeatmaps(rig.Sets);
            rig.Charts.Select(set, diff);
            rig.Set("highlighted", new OpenRT.Beatmaps.ChartListItem(set, diff));
            rig.Set("currentBeatmapSet", set);
            rig.Set("currentDifficulty", diff);

            var incRect = new RectangleF(936f, 426f, 32f, 34f);
            var resetRect = new RectangleF(810f, 426f, 120f, 34f);
            rig.SongSelect.SyncLocalOffset(available: true);
            rig.ShowSongSelectControls(new[]
            {
                new SongSelectHit(SongSelectHit.OffsetIncreaseAction, -1, incRect),
                new SongSelectHit(SongSelectHit.OffsetResetAction, -1, resetRect)
            }, rig.Charts.Items);

            Assert.Multiple(() =>
            {
                Assert.That(ClicksOf(rig, () => rig.Click(resetRect)), Is.Zero, "song select offset already zero");
                Assert.That(ClicksOf(rig, () => rig.Click(incRect)), Is.Zero, "stepping song select offset is silent");
                Assert.That(ClicksOf(rig, () => rig.Click(resetRect)), Is.EqualTo(1), "resetting non-zero song select offset");
                Assert.That(ClicksOf(rig, () => rig.Click(resetRect)), Is.Zero, "resetting again is a no-op");
            });

            // Pause menu local offset reset via keyboard 0.
            rig.Screen = ScreenState.Gameplay;
            rig.Set("paused", true);
            var pauseMenu = rig.Get<PauseMenu>("pauseMenu");
            pauseMenu.Reset(PauseCause.Player, nowMs: 0.0, showLocalOffset: true, localOffsetMs: 0);

            Assert.Multiple(() =>
            {
                Assert.That(ClicksOf(rig, () => rig.Press(Key.Number0)), Is.Zero, "pause offset already zero");
                Assert.That(ClicksOf(rig, () => rig.Press(Key.Plus)), Is.Zero, "stepping pause offset is silent");
                Assert.That(ClicksOf(rig, () => rig.Press(Key.Number0)), Is.EqualTo(1), "resetting non-zero pause offset");
                Assert.That(ClicksOf(rig, () => rig.Press(Key.Number0)), Is.Zero, "resetting pause offset again is a no-op");
            });
        }
    }
}
