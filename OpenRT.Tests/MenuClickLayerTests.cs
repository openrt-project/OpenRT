using System.Net.Http;
using System.Numerics;
using System.Reflection;
using OpenRT.Audio;
using OpenRT.Input;
using OpenRT.MapDownloads;
using OpenRT.Rating;
using OpenRT.Storage;
using OpenRT.Tests.MapDownloads;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// Every part of the game that takes input, each with one press on it that clicks. A new input layer fails here until it
    /// has such a press, so no menu is forgotten.
    /// </summary>
    [TestFixture]
    public class MenuClickLayerTests
    {
        private sealed record Case(Action<ScreenRig> Open, Action<ScreenRig> Press, int Clicks = 1);

        // The layers of which no press clicks, with the reason.
        private static readonly Dictionary<Type, string> Silent = new()
        {
            [typeof(GameplayInputLayer)] = "it is on top only while a play runs, which never clicks"
        };

        private static readonly Dictionary<Type, Case> Menus = new()
        {
            [typeof(RootShortcutsLayer)] = new(rig => ShowGallery(rig, open: false), rig => rig.Press(Key.G, ModifierKeys.Control | ModifierKeys.Shift)),
            [typeof(SkinGalleryInputLayer)] = new(rig => ShowGallery(rig, open: true), rig => rig.Press(Key.Escape)),
            [typeof(SongSelectInputLayer)] = new(_ => { }, rig => rig.Press(Key.F1)),
            [typeof(ResultsInputLayer)] = new(rig => rig.Screen = ScreenState.Results, OpenTheSettings),
            [typeof(PauseInputLayer)] = new(rig =>
            {
                rig.Screen = ScreenState.Gameplay;
                rig.Set("paused", true);
            }, OpenTheSettings),
            [typeof(MusicInputLayer)] = new(rig => rig.Call("OpenMusic"), NextSection),
            [typeof(GetMapsInputLayer)] = new(rig =>
            {
                rig.Call("OpenGetMaps");
                var maps = rig.Get<GetMapsScreen>("getMapsScreen");
                maps.Update();
                for (int i = 0; i < 20 && !Equals(ScreenRig.Peek(maps, "focus"), GetMapsFocus.Layout); i++) rig.Press(Key.Tab);
                Assert.That(ScreenRig.Peek(maps, "focus"), Is.EqualTo(GetMapsFocus.Layout));
            }, Enter),
            [typeof(ProfileInputLayer)] = new(rig =>
            {
                rig.Call("OpenProfile");
                var profile = rig.Get<ProfileScreen>("profileScreen");
                for (int i = 0; i < 10 && !Equals(ScreenRig.Peek(profile, "focus"), ProfileFocus.Picture); i++) rig.Press(Key.Tab);
                Assert.That(ScreenRig.Peek(profile, "focus"), Is.EqualTo(ProfileFocus.Picture));
            }, Enter),
            [typeof(SettingsSidebarInputLayer)] = new(OpenTheSettings, NextSection),
            [typeof(SettingsSidebarDropdownInputLayer)] = new(rig =>
            {
                OpenTheSettings(rig);
                rig.Panel.SelectSection("Appearance");
                rig.Panel.OpenDropdown(Texts.Settings.MenuSkin(), 0);
            }, Enter),
            [typeof(SettingsSidebarKeyCaptureInputLayer)] = new(rig =>
            {
                OpenTheSettings(rig);
                rig.Panel.SelectSection(Texts.Settings.SectionDuringPlay());
                Assert.That(rig.Panel.BeginKeyCapture(Texts.Settings.FreeTypingKey()), Is.True);
            }, BindAKey),
            [typeof(SettingsSidebarColourPickerInputLayer)] = new(rig =>
            {
                OpenTheSettings(rig);
                rig.Panel.SelectSection("Appearance");
                Assert.That(rig.Panel.OpenColourPicker(Texts.Settings.BackdropColour()), Is.True);
            }, Escape),
            [typeof(ModSelectInputLayer)] = new(rig => rig.Press(Key.F1), Enter),
            [typeof(ModSelectDropdownInputLayer)] = new(rig =>
            {
                rig.Press(Key.F1);
                for (int i = 0; i < 10 && rig.Mods.FocusedModId != ModSelectScreen.RhythmJudgeId; i++) rig.Press(Key.Down);
                rig.Press(Key.Enter);
            }, Enter),
            [typeof(SettingsInputLayer)] = new(OpenThePage, NextSection),
            [typeof(SettingsDropdownInputLayer)] = new(rig =>
            {
                OpenThePage(rig);
                rig.Page.SelectSection("Appearance");
                rig.Page.OpenDropdown(Texts.Settings.MenuSkin(), 0);
            }, Enter),
            [typeof(SettingsKeyCaptureInputLayer)] = new(rig =>
            {
                OpenThePage(rig);
                rig.Page.SelectSection(Texts.Settings.SectionDuringPlay());
                Assert.That(rig.Page.BeginKeyCapture(Texts.Settings.FreeTypingKey()), Is.True);
            }, BindAKey),
            [typeof(SettingsColourPickerInputLayer)] = new(rig =>
            {
                OpenThePage(rig);
                rig.Page.SelectSection("Appearance");
                Assert.That(rig.Page.OpenColourPicker(Texts.Settings.BackdropColour()), Is.True);
            }, Escape),
            [typeof(SkinEditorInputLayer)] = new(OpenTheSkinEditor, NextSection),
            [typeof(SkinEditorDialogInputLayer)] = new(rig =>
            {
                OpenTheSkinEditor(rig);
                rig.SkinEditor.AskReset();
            }, Enter),
            [typeof(SkinEditorDropdownInputLayer)] = new(rig =>
            {
                OpenTheSkinEditor(rig);
                rig.SkinEditor.SelectPage(Texts.Common.JudgmentsHeading());
                rig.Press(Key.Enter);
            }, Enter),
            [typeof(SkinEditorColourPickerInputLayer)] = new(rig =>
            {
                OpenTheSkinEditor(rig);
                Assert.That(rig.SkinEditor.OpenColourPicker(Texts.Skins.KeyColour()), Is.True);
            }, Escape),
            // The color is typed, and keeping what was typed is part of typing.
            [typeof(SkinEditorHexEditInputLayer)] = new(rig =>
            {
                OpenTheSkinEditor(rig);
                for (int i = 0; i < 10 && rig.SkinEditor.FocusedControl != Texts.Skins.KeyColour(); i++) rig.Press(Key.Down);
                rig.Press(Key.Number3, ModifierKeys.Shift, '#');
            }, Enter, Clicks: 0),
            [typeof(RulesetManagerInputLayer)] = new(OpenTheRulesets, NextSection),
            [typeof(RulesetManagerDialogInputLayer)] = new(rig =>
            {
                OpenTheRulesets(rig);
                Assert.That(rig.Manager.CloneSelected("Mine"), Is.Not.Null);
                Assert.That(rig.Manager.RequestDeleteSelected(), Is.True);
            }, Enter),
            [typeof(RulesetCompareInputLayer)] = new(OpenTheComparison, rig => rig.Press(Key.S)),
            [typeof(RulesetCompareDropdownInputLayer)] = new(rig =>
            {
                OpenTheComparison(rig);
                rig.Press(Key.Enter);
            }, Enter),
            [typeof(RulesetEditorInputLayer)] = new(EditARuleset, NextSection),
            [typeof(RulesetEditorDropdownInputLayer)] = new(rig =>
            {
                EditARuleset(rig);
                Focus(rig, Texts.Rulesets.ModeTarget());
                rig.Press(Key.Enter);
            }, Enter),
            [typeof(RulesetEditorDialogInputLayer)] = new(rig =>
            {
                EditARuleset(rig);
                rig.Editor.SetName("Another name");
                rig.Press(Key.Escape);
            }, Enter),
            [typeof(RulesetEditorColourPickerInputLayer)] = new(rig =>
            {
                EditARuleset(rig);
                rig.Editor.SelectSpoke(RulesetEditorSpoke.Judgments);
                Focus(rig, Texts.Rulesets.TierColour());
                rig.Press(Key.Enter);
            }, Escape),
            [typeof(VolumeControlInputLayer)] = new(rig => rig.Get<VolumeControlState>("volumeControl").Step(1, 1_000),
                rig => rig.Click(VolumeControlLayout.MuteButtonCentre(1080f, VolumeControlLayout.CardLeft(1920f, menuRailShown: true)))),
            [typeof(NoticeToastInputLayer)] = new(rig => rig.Toasts.PostNotice(new NoticeToast { Title = "News", Description = "Detail" }),
                rig => rig.Press(Key.D, ModifierKeys.Control)),
            [typeof(UndoToastInputLayer)] = new(rig => rig.Toasts.PostAction("Changed", "Detail", "Undo", "Ctrl+Z", () => { }),
                rig => rig.Press(Key.Z, ModifierKeys.Control))
        };

        private static void Enter(ScreenRig rig) => rig.Press(Key.Enter);
        private static void Escape(ScreenRig rig) => rig.Press(Key.Escape);
        private static void NextSection(ScreenRig rig) => rig.Press(Key.Tab, ModifierKeys.Control);
        private static void BindAKey(ScreenRig rig) => rig.Press(Key.F2);
        private static void OpenTheSettings(ScreenRig rig) => rig.Press(Key.O, ModifierKeys.Control);
        private static void OpenThePage(ScreenRig rig) => rig.Call("OpenSettings");
        private static void OpenTheRulesets(ScreenRig rig) => rig.Call("OpenRulesetManager");

        private static void OpenTheSkinEditor(ScreenRig rig)
        {
            OpenThePage(rig);
            rig.Call("OpenSkinEditor");
        }

        private static void OpenTheComparison(ScreenRig rig)
        {
            OpenTheRulesets(rig);
            Assert.That(rig.Manager.OpenCompareSelected(), Is.True);
        }

        private static void EditARuleset(ScreenRig rig)
        {
            OpenTheRulesets(rig);
            Assert.That(rig.Editor.Open(rig.Rulesets.Clone(RulesetLibrary.IdVsrgContinuousJ4, "Mine").Id), Is.True);
        }

        // The editor's row of that name, by the arrow keys.
        private static void Focus(ScreenRig rig, string row)
        {
            for (int i = 0; i < 40 && rig.Editor.FocusedControl != row; i++) rig.Press(Key.Down);
            Assert.That(rig.Editor.FocusedControl, Is.EqualTo(row));
        }

        private static void ShowGallery(ScreenRig rig, bool open) =>
            rig.Set("skinGallery", new SkinGallery(new UiSkinLibrary(UiSkinLoader.DefaultDirectory, watch: false), _ => PreviewData.Samples(), rig.Skins)
            {
                IsOpen = open
            });

        private static IEnumerable<Type> Layers => typeof(InputLayer).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(InputLayer)) && !type.IsAbstract);

        [Test]
        public void EveryInputLayerHasAPressThatClicksOrAReasonForNone() =>
            Assert.That(Menus.Keys.Concat(Silent.Keys), Is.EquivalentTo(Layers));

        private static IEnumerable<TestCaseData> EachMenu() => Menus.Keys.Select(layer => new TestCaseData(layer).SetName($"{{m}}({layer.Name})"));

        private readonly string root = Path.Combine(Path.GetTempPath(), "openrt-menu-clicks-" + Guid.NewGuid().ToString("N"));

        [OneTimeSetUp]
        public void OneTimeSetUp() => Directory.CreateDirectory(root);

        [OneTimeTearDown]
        public void OneTimeTearDown() => WindowsFileLock.Retry(() => Directory.Delete(root, recursive: true));

        [TestCaseSource(nameof(EachMenu))]
        public void OnePressOnEveryMenuClicksOnce(Type layer)
        {
            var menu = Menus[layer];
            using var server = new FakeMapServer();
            using var rig = Rig(layer == typeof(GetMapsInputLayer) ? server : null);
            menu.Open(rig);
            if (layer != typeof(RootShortcutsLayer))
            {
                Assert.That(rig.Get<InputStack>("inputStack").Layers.Last(l => l.IsOpen).GetType(), Is.EqualTo(layer), "the menu is on top");
            }
            rig.MenuSounds.Played.Clear();

            menu.Press(rig);

            Assert.That(rig.MenuSounds.Count("buttonsound"), Is.EqualTo(menu.Clicks));
        }

        private ScreenRig Rig(HttpMessageHandler? server)
        {
            if (server == null) return new ScreenRig();
            var client = new MapServerClient(new Uri(FakeMapServer.Address), "1.2.3", allowHttp: false, () => server,
                timeLimit: TimeSpan.FromMinutes(10), networkAvailable: () => true);
            var environment = new DownloadEnvironment(() => DateTimeOffset.UtcNow, (_, cancel) => Task.Delay(1, cancel),
                TimeSpan.FromMinutes(5), () => true, Windows: false);
            return new ScreenRig(maps: new MapDownloadService(client, root, new TestDisk(), environment, _ => { }, null));
        }
    }
}
