using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Graphics;
using OpenRT.Library.OsuLazer;
using OpenRT.Localization;
using OpenRT.Tests.Library;
using OpenRT.Tests.Localization;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests.OsuLazer
{
    /// <summary>
    /// The row of the osu!lazer library in the settings: what it says of each state, and what a press does, through the game's own
    /// input.
    /// </summary>
    [TestFixture]
    public class LazerSettingsTests
    {
        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        private LazerTestLibrary osu = null!;
        private ScreenRig rig = null!;
        private bool there;
        private int readings;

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

        [SetUp]
        public void SetUp()
        {
            osu = new LazerTestLibrary();
            osu.Save(LazerTestLibrary.Example(1), LazerTestLibrary.Example(2));
            there = true;
            readings = 0;
            rig = new ScreenRig(songFolders: true, osuLazer: root => new LazerLibrary(root,
                new LazerReader(osu.WorkFolder, LazerStandIn.TheGame, HangGuard.Limit),
                choice => choice.Folder is { } folder ? LazerLocation.In(folder, choice.Found != null)
                    : there ? LazerLocation.In(osu.Folder, choice.Found != null) : new LazerLocation(LazerPresence.None, null))
            {
                ReadDone = _ => readings++
            });
        }

        [TearDown]
        public void TearDown()
        {
            rig?.Dispose();
            osu.Dispose();
        }

        private LazerLibrary Lazer => rig.Get<LazerLibrary>("osuLazer");

        private static string Row => Texts.Settings.OsuLazerLibrary();

        private List<string> Told => ((IEnumerable<NotificationToast>)ScreenRig.Peek(rig.Toasts, "activeToasts")!).Select(toast => toast.Description).ToList();

        // The settings as they open once the watch has looked for the library.
        private void Open()
        {
            Lazer.Look();
            rig.Call("UpdateOsuLazer");
            rig.Call("OpenSettings");
            rig.Page.SetModeFilter(null);
        }

        private void Focus()
        {
            rig.Page.SelectSection(Texts.Settings.SectionBringOver());
            for (int i = 0; i < 40 && rig.Page.FocusedRow != Row; i++) rig.Press(Key.Down);
            Assert.That(rig.Page.FocusedRow, Is.EqualTo(Row));
        }

        private string Description => rig.Page.Settings.Single(setting => setting.Label == Row).Description;

        [TestCase("enter")]
        [TestCase("space")]
        [TestCase("click")]
        public void ThePlayerSwitchesTheSongsOnAndOff(string press)
        {
            Open();
            Focus();
            foreach (bool on in new[] { true, false })
            {
                rig.Set("osuLazerDue", false);
                if (press == "enter") rig.Press(Key.Enter);
                else if (press == "space") rig.Press(Key.Space, ModifierKeys.None, ' ');
                else ClickControl(KitControls.HitPart.Toggle);

                Assert.That(ChartLibrary.OsuLazer(rig.Root, null).On, Is.EqualTo(on));
                Assert.That(rig.Get<bool>("osuLazerDue"), Is.True, "the songs are read again");
            }
        }

        private void ClickControl(KitControls.HitPart part)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            rig.Draw(canvas!);
            var rows = ScreenRig.Drawn<IReadOnlyList<SettingRow?>>(rig.Page, "Rows");
            rig.Click(ScreenRig.Drawn<IReadOnlyList<KitControls.RowHit>>(rig.Page, "Hits")
                .First(hit => hit.Part == part && rows[hit.Index]?.Label == Row).Rect);
        }

        [Test]
        public void TheRowIsFoundBySearch()
        {
            Open();
            foreach (string word in new[] { "lazer", "osu" })
            {
                rig.Page.SetQuery(word);
                Assert.That(rig.Page.FocusedRow, Is.EqualTo(Row), word);
            }
        }

        [Test]
        public void TheDatabaseIsLeftAloneUntilThePlayerSeesTheRow()
        {
            var now = TimeSpan.FromHours(1);
            using var watch = new LazerWatch(rig.Get<OpenRT.Library.SongLibrary>("songLibrary"), Lazer, () => false, () => now);
            void Look(bool drawn = false)
            {
                for (int second = 0; second < 5; second++)
                {
                    if (drawn) rig.Draw(canvas!);
                    now += LazerWatch.Every;
                    watch.Step();
                }
            }

            Look();
            rig.Page.RefreshCatalog();
            rig.Panel.RefreshCatalog();
            Look();
            Assert.That(readings, Is.Zero, "the settings are closed");

            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            Open();
            rig.Page.SelectSection(Texts.Settings.SectionScreen());
            Look(drawn: true);
            rig.Page.RefreshCatalog();
            Look(drawn: true);
            Assert.That(readings, Is.Zero, "another part of the settings is open");

            rig.Page.SelectSection(Texts.Settings.SectionBringOver());
            Assert.That(Description, Is.EqualTo(Texts.Settings.OsuLazerLibraryDescription()));
            Look(drawn: true);
            Assert.That(readings, Is.EqualTo(1));
            Assert.That(Description, Is.EqualTo(Texts.Settings.OsuLazerSongs(2)));
        }

        [Test]
        public void WithoutALibraryTheRowIsAButtonThatAsksForTheFolder()
        {
            there = false;
            Open();
            Assert.That(Description, Is.EqualTo(Texts.Settings.OsuLazerNoPicker()), "the rig has no folder window");

            rig.Set("osuLazerPick", Task.FromResult(new OpenRT.Configuration.FilePickerResult(rig.Root)));
            TakeTheFolder();
            Assert.That(Told, Is.EqualTo(new[] { Texts.Import.OsuLazerNotInFolder() }));
            Assert.That(ChartLibrary.OsuLazer(rig.Root, null), Is.EqualTo(LazerChoice.None));

            rig.Set("osuLazerPick", Task.FromResult(new OpenRT.Configuration.FilePickerResult(osu.Folder)));
            TakeTheFolder();
            Assert.That(ChartLibrary.OsuLazer(rig.Root, null), Is.EqualTo(new LazerChoice(true, osu.Folder, osu.Folder)));
            Assert.That(rig.Get<bool>("osuLazerDue"), Is.True);
            Focus();
            rig.Press(Key.Enter);
            Assert.That(ChartLibrary.OsuLazer(rig.Root, null).On, Is.False, "the row is a switch now");
        }

        private void TakeTheFolder() => HangGuard.Until(() =>
        {
            rig.Call("UpdateOsuLazer");
            return rig.Get<object?>("osuLazerPick") == null && rig.Get<object?>("osuLazerChoice") == null;
        }, "the folder to be looked at");

        [Test]
        public void ALibraryThatGoesAwayIsToldOnceEachTime()
        {
            Lazer.Look();
            Lazer.Switch(true);
            for (int time = 1; time <= 2; time++)
            {
                Directory.Move(osu.Folder, osu.Folder + "-unplugged");
                for (int look = 1; look <= 3; look++)
                {
                    Lazer.Look();
                    rig.Call("UpdateOsuLazer");
                    if (look == 1) Assert.That(Told, Has.Count.EqualTo(time - 1), "osu! can be moving it at this moment");
                }
                Assert.That(Told, Is.EqualTo(Enumerable.Repeat(Texts.Import.OsuLazerAway(), time)));
                Directory.Move(osu.Folder + "-unplugged", osu.Folder);
                Lazer.Look();
                rig.Call("UpdateOsuLazer");
            }
        }

        [Test]
        public void AChoiceThatCannotBeSavedIsToldAndTheSwitchStaysOff()
        {
            Open();
            Focus();
            // A folder in the place of the file cannot be read or replaced.
            Directory.CreateDirectory(Path.Combine(rig.Root, ChartLibrary.SettingsFileName));

            rig.Press(Key.Enter);

            if (Lazer.Status.Choice.On) Assert.Fail("the switch says on, and nothing was saved");
            Assert.That(Told, Is.EqualTo(new[] { Texts.Import.OsuLazerUnsaved() }));
        }

        // ---------------------------------------------------------------- the words of each state

        private static IEnumerable<TestCaseData> States()
        {
            var on = new LazerChoice(true, null, "/songs/osu");
            var found = new LazerLocation(LazerPresence.Found, "/songs/osu");
            var away = new LazerLocation(LazerPresence.Away, "/songs/osu");
            TestCaseData Case(LazerStatus status, Func<string> says, string name) => new TestCaseData(status, says).SetArgDisplayNames(name);

            yield return Case(new(LazerChoice.None, null, null, null), Texts.Settings.OsuLazerLibraryDescription, "not looked for yet");
            yield return Case(new(LazerChoice.None, new(LazerPresence.None, null), null, null), Texts.Settings.OsuLazerMissing, "not found");
            yield return Case(new(LazerChoice.None, found, 12, null), () => Texts.Settings.OsuLazerSongs(12), "found and off");
            yield return Case(new(on, found, 12, null), () => Texts.Settings.OsuLazerSongs(12), "on");
            yield return Case(new(on, away, 12, null), Texts.Settings.OsuLazerAway, "away");
            yield return Case(new(on, found, 12, LazerOutcome.OtherLayout), Texts.Settings.OsuLazerOtherVersion, "another version");
            yield return Case(new(on, found, 12, LazerOutcome.Unreadable), Texts.Settings.OsuLazerDamaged, "damaged");
            yield return Case(new(on, found, 12, LazerOutcome.Busy), () => Texts.Settings.OsuLazerSongs(12), "busy for a moment");
        }

        [TestCaseSource(nameof(States))]
        public void TheRowSaysHowTheLibraryIs(object status, Func<string> says)
        {
            var state = (LazerStatus)status;
            var screen = new SettingsScreen(rig.Environment with
            {
                CanPickFiles = () => true,
                OsuLazer = () => state,
                SwitchOsuLazer = () => { },
                ChooseOsuLazerFolder = () => { }
            }, () => { });

            Assert.That(screen.Settings.Single(setting => setting.Label == Row).Description, Is.EqualTo(says()));
        }

        [Test]
        public void WhileTheSongsAreReadTheRowSaysHowFar()
        {
            var state = new LazerStatus(new LazerChoice(true, null, "/songs/osu"), new LazerLocation(LazerPresence.Found, "/songs/osu"), 12, null);
            var screen = new SettingsScreen(rig.Environment with { OsuLazer = () => state, FolderNote = folder => "note of " + folder }, () => { });

            Assert.That(screen.Settings.Single(setting => setting.Label == Row).Description, Is.EqualTo("note of /songs/osu"));
        }

        // ---------------------------------------------------------------- how it looks

        // The room docs/texts.md gives these words, filled: a language with long words must fit as English does.
        private static TextSet LongWords()
        {
            string English(string screen) => File.ReadAllText(Path.Combine(TextFilesTests.Folder, TextSet.English, screen + ".ftl"));
            string Filled(string what, int letters) => string.Concat(Enumerable.Repeat(what + " ", letters))[..letters].Trim();

            using var folder = new TextFolder();
            foreach (string file in Directory.GetFiles(Path.Combine(TextFilesTests.Folder, TextSet.English), "*.ftl"))
            {
                string screen = Path.GetFileNameWithoutExtension(file);
                bool ours = false;
                folder.Write(TextSet.English, screen, string.Join('\n', English(screen).Split('\n').Select(line =>
                {
                    if (line.StartsWith("settings-choose-osu-lazer-folder = ", StringComparison.Ordinal)) return "settings-choose-osu-lazer-folder = Selected songfolder";
                    if (line.StartsWith("settings-osu-lazer-library = ", StringComparison.Ordinal))
                    {
                        ours = true;
                        return "settings-osu-lazer-library = " + Filled("osu!lazer songlibrary", 36);
                    }
                    ours &= line.StartsWith(' ');
                    if (!ours || line.Contains(".search")) return line;
                    if (line.Contains("{ $count } ")) return line[..(line.IndexOf("{ $count } ", StringComparison.Ordinal) + 11)] + Filled("uncopied songs of osu!mania", 110);
                    return line.Contains(" = ") && !line.Contains("->") ? line[..(line.IndexOf(" = ", StringComparison.Ordinal) + 3)] + Filled("Understandable explanation", 118) : line;
                })));
            }
            var mistakes = new List<string>();
            var words = TextSet.Read(folder.Path, TextSet.English, mistakes.Add);
            Assert.That(mistakes, Is.Empty);
            return words;
        }

        [Test]
        public void EveryStateFitsInASmallWindow([Values] bool longWords, [Values] bool page, [Values] ThemeMode mode)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            const uint Width = 1280, Height = 720;
            using var target = Stage3UiAuditTests.HeadlessCanvas.ReducedTarget(canvas.Device, Width, Height);
            using var renderer = new VeldridRenderer(canvas.Device, Width, Height, target.Framebuffer.OutputDescription);
            using var images = new UiImageCache(renderer.TextureManager);
            using var words = longWords ? TextStore.Use(LongWords()) : null;
            rig.Skins.InterfaceMode.Value = mode;
            var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = mode });
            var chart = UiCapture.BuildVsrgSampleCharts()[0];

            foreach (var (state, library, canPickFiles) in SettingsScenes.OsuLazerStates())
            {
                var environment = SettingsScenes.WithOsuLazer(rig.Environment, library, canPickFiles);
                var recorder = new UiTextRecorder();
                recorder.Begin();
                UiPainter.Audit = recorder;
                try
                {
                    renderer.Begin(target.Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
                    if (page)
                    {
                        var screen = new SettingsScreen(environment, () => { });
                        screen.SetQuery("lazer");
                        screen.Draw(renderer, theme, images, chart);
                    }
                    else
                    {
                        var panel = new SettingsSidebar(environment, () => { }, (_, _) => { });
                        panel.SetQuery("lazer");
                        panel.Draw(renderer, theme, images, chart);
                    }
                    renderer.End(present: false);
                }
                finally
                {
                    UiPainter.Audit = null;
                }
                var texts = recorder.End();
                Assert.That(texts.Select(text => text.Text), Has.Some.EqualTo(Row), state);
                Assert.That(texts.Where(text => text.Cut).Select(text => text.Original), Is.Empty, state + ": cut text");
                // A button that does nothing for now is dimmed below what the audit asks of a text that is off.
                Stage3UiAuditTests.AssertAuditClean(UiAudits.Run($"osu-lazer-{state}", texts, UiAuditRules.Default, recorder.Unattributed),
                    finding => finding.Rule == UiAuditRules.InactiveTextRule);
            }
        }
    }
}
