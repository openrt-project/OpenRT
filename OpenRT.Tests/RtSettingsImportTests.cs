using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using OpenRT.Audio;
using OpenRT.Configuration;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Mods;
using OpenRT.Skinning;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public class RtSettingsImportTests
    {
        // An invented export in the shape the game writes: every group, with made-up values.
        private const string ExportJson = """
{
  "version": 1,
  "exportDate": "2030-01-02T03:04:05.000Z",
  "audio": {
    "masterVolume": 40, "hitsoundVolume": 75, "musicVolume": 50, "buttonVolume": 0,
    "autoplayMusic": true, "muteWhenInactive": false, "hitsoundSet": "soft", "metronomeEnabled": true,
    "metronomeVolume": 80, "downbeatEnabled": false, "enableBeatmapHitsounds": false, "onlineOffsets": false
  },
  "keyboard": {
    "size": 1.2, "spacing": 1.1, "rowSpacing": 0.8, "offsetX": 0.5, "offsetY": -1,
    "rowOffsets": [1.5, 2.25, 2.75], "split": 1.5, "layout": "custom_test", "urBarScale": 0.5
  },
  "visual": {
    "particlesEnabled": true, "glowHitEffects": true, "keyPressGlowIntensity": 55, "hitGlowIntensity": 65,
    "keyPressAnimation": true, "approachRate": 0.42, "reverseApproachCircles": true, "shapeType": "hexagon",
    "cornerRadius": 10, "appearingKeysOpacity": 0.75, "blurBeatmapBackgrounds": 1, "showTimelineWaveform": true
  },
  "game": {
    "initialDelay": 1.25, "retryDelay": 0.5, "audioOffset": -24.5, "visualOffset": 24.5, "releaseOffset": 30,
    "typingFadeDuration": 0.3, "noteFadeDuration": 0.0125, "noteFadeInDuration": 0.45, "approachCircleStartScale": 2.5,
    "frameRateCap": 144, "extendedLimits": true, "rateChangeEnabled": true, "customPlaybackRate": 1.5, "preservePitch": false,
    "customODEnabled": true, "customOD": 6, "alertForUpdates": true, "snapColoring": true, "desynchronizedCanvas": true,
    "showCapsLockIndicator": true, "showPPInTopBar": true, "touchscreenInput": false, "reverseMod": true,
    "randomNotePlacement": true, "horizontalMirror": true, "verticalMirror": true, "showResultsScreenStats": true,
    "inGameLeaderboard": true, "scoreV2": true, "hidePerfectJudgments": true, "mixedApproach": false, "combinedApproach": true,
    "hiddenApproach": true, "livePP": true, "anchorExtendedLayouts": true, "hiddenFadePoint": 0.6, "approachEasing": "cubicOut",
    "disablePresence": true, "approachCircleFadeIn": 0.2
  },
  "keybinds": { "escape": "Escape", "retry": "r", "pause": "p", "fullscreen": "f", "select": "Enter", "randomSelection": "Tab", "freeTyping": "Enter", "leaderboard": "Tab" },
  "background": { "backgroundImageOpacity": 0.4, "backgroundVideoOpacity": 0.5, "backgroundVideoEnabled": false, "color": "#102030" },
  "editor": { "musicVolume": 0.5, "hitsoundVolume": 0.25, "backgroundOpacity": 0.1 },
  "ui": { "scale": 1.25, "theme": "ocean", "solidScoreBarColors": true, "hideGameplayUI": true },
  "skin": {
    "activeSkinType": "custom",
    "activeSkinName": "",
    "customColors": {
      "border": "#888888", "label": "#FFFFFF", "labelSize": 16, "background": "#1a1a1a", "keyBackground": "#2a2a2a",
      "keyActive": "#444444", "keyHover": "#333333",
      "keyColor": { "r": 10, "g": 20, "b": 30, "a": 1 },
      "keyBorderColor": { "r": 40, "g": 50, "b": 60, "a": 0.5 },
      "keyBorderThickness": 4,
      "keyPressedColor": "#ff8800",
      "keyPressedBorderColor": { "r": 1, "g": 2, "b": 3, "a": 1 },
      "keyHoverColor": { "r": 4, "g": 5, "b": 6, "a": 1 },
      "keyHoverBorderColor": { "r": 7, "g": 8, "b": 9, "a": 1 },
      "keyLabelEnabled": false,
      "keyLabelColor": { "r": 70, "g": 80, "b": 90, "a": 1 },
      "keyLabelSize": 20,
      "keyLabelPressedColor": { "r": 250, "g": 250, "b": 250, "a": 1 },
      "keyLabelHoverColor": { "r": 3, "g": 3, "b": 3, "a": 1 },
      "approachCircleColor": { "r": 255, "g": 0, "b": 0, "a": 1 },
      "approachCircleThickness": 3,
      "approachCircleGlowColor": { "r": 0, "g": 217, "b": 255, "a": 0.4 },
      "holdNoteColor": { "r": 0, "g": 255, "b": 0, "a": 1 },
      "holdNoteBorderColor": { "r": 0, "g": 200, "b": 0, "a": 1 },
      "holdNoteActiveColor": { "r": 0, "g": 100, "b": 0, "a": 1 },
      "holdNoteThickness": 2,
      "holdNoteOpacity": 0.5,
      "typingTextSize": 60,
      "typingBackgroundColor": { "r": 17, "g": 34, "b": 51, "a": 0.9 },
      "typingBorderColor": "#ff8800",
      "typingPadding": 30,
      "correctCharColor": { "r": 10, "g": 200, "b": 120, "a": 1 },
      "incorrectCharColor": "#f43f5e",
      "currentCharColor": { "r": 200, "g": 100, "b": 50, "a": 1 },
      "pendingCharColor": "#9ca3af",
      "progressBarColor": { "r": 40, "g": 90, "b": 200, "a": 1 },
      "progressBarBackgroundColor": { "r": 59, "g": 130, "b": 246, "a": 0.25 },
      "simultaneousNotesEnabled": true,
      "ignoreSimultaneousForHoldNotes": true,
      "simultaneousNoteColor": { "r": 200, "g": 100, "b": 50, "a": 0.8 },
      "simultaneousNoteGlowColor": { "r": 1, "g": 1, "b": 1, "a": 1 },
      "snapColoringEnabled": true,
      "snapColors": {
        "1": "#ff0000", "2": "#0000ff", "3": "#00ff00", "4": "#ffff00", "6": "#ff00ff", "8": "#00ffff", "12": "#808080", "16": "#ffffff",
        "holdNoteSnapColoringEnabled": false, "relativeSnapMode": "global", "holdContinuous": "#123456", "holdContinuousActive": "#654321", "holdContinuousOpacity": 0.8
      },
      "keyPressedLightColor": { "r": 255, "g": 255, "b": 255, "a": 0.7 }
    }
  },
  "layouts": {
    "customLayouts": {
      "custom_test": {
        "name": "Test layout",
        "description": "A made-up layout",
        "rows": [["a","b","c","d","e","f","g","h","i","j"], ["k","l","m","n","o","p","q","r","s","t"], ["u","v","w","x","y","z",",",".",";","/"]],
        "displayRows": [["A","B","C","D","E","F","G","H","I","J"], ["K","L","M","N","O","P","Q","R","S","T"], ["U","V","W","X","Y","Z"," "," "," "," "]],
        "created": 1700000000000,
        "isCustom": true
      }
    }
  }
}
""";

        private string dir = "";
        private string skinsDir = "";
        private SkinManager skins = null!;
        private AudioManager audio = null!;
        private ModManager mods = null!;

        [SetUp]
        public void SetUp()
        {
            mods = new ModManager { OfficialMode = true };
            dir = Path.Combine(Path.GetTempPath(), "openrt-rt-import-" + Guid.NewGuid().ToString("N"));
            skinsDir = Path.Combine(dir, "Skins");
            Directory.CreateDirectory(dir);
            skins = new SkinManager(skinsDir);
            audio = new AudioManager();
        }

        [TearDown]
        public void TearDown()
        {
            audio.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        /// <summary>The fixture with edits: a dotted path to a value, or null to remove the key.</summary>
        private static string Export(params (string Path, object? Value)[] edits)
        {
            var root = JObject.Parse(ExportJson);
            foreach (var (path, value) in edits)
            {
                string[] parts = path.Split('.');
                JObject parent = root;
                for (int i = 0; i < parts.Length - 1; i++)
                {
                    if (parent[parts[i]] is not JObject next) parent[parts[i]] = next = new JObject();
                    parent = next;
                }
                if (value == null) parent.Remove(parts[^1]);
                else parent[parts[^1]] = JToken.FromObject(value);
            }
            return root.ToString();
        }

        private RtSettingsImportPlan Parse(params (string Path, object? Value)[] edits) => RtSettingsImport.Parse(Export(edits));

        private ImportReport Apply(RtSettingsImportPlan plan) => RtSettingsImport.Apply(plan, skins, audio, skinsDir, mods);

        private static ImportReportEntry Entry(ImportReport report, string path)
        {
            var entry = report.Find(path);
            Assert.That(entry, Is.Not.Null, $"the report has no entry for {path}");
            return entry!;
        }

        private static ImportDetail Change(ImportNote note, string from, string to) => new(note) { From = from, To = to };

        private static double Db(double gain) => 20.0 * Math.Log10(gain);

        // ---- volumes ----------------------------------------------------------------------------------------------

        [Test]
        public void VolumesKeepTheirLoudnessOnTheDecibelSliders()
        {
            double master = RtSettingsImport.MasterSliderFor(12, out double shortfall);
            double music = RtSettingsImport.ChannelSliderFor(68);

            Assert.That(master, Is.EqualTo(68.96).Within(0.01));
            Assert.That(music, Is.EqualTo(91.63).Within(0.01));
            Assert.That(shortfall, Is.EqualTo(0.0));
            Assert.That(Db(AudioManager.Gain(master, music)), Is.EqualTo(-21.77).Within(0.01));
            Assert.That(Db(AudioManager.Gain(master, music)), Is.EqualTo(Db(0.12 * 0.68)).Within(1e-4));
        }

        [TestCase(2.0, 3.0)]
        [TestCase(5.0, 33.0)]
        [TestCase(25.0, 68.0)]
        [TestCase(50.0, 100.0)]
        [TestCase(37.5, 9.5)]
        public void TheResultingGainEqualsRhythmTypersGainBelowTheMasterCap(double master, double channel)
        {
            double openRt = Db(AudioManager.Gain(RtSettingsImport.MasterSliderFor(master, out _), RtSettingsImport.ChannelSliderFor(channel)));
            Assert.That(openRt, Is.EqualTo(Db(master / 100.0 * channel / 100.0)).Within(1e-3));
        }

        [Test]
        public void ZeroStaysZeroAndTheQuietestVolumesFloorAtZero()
        {
            Assert.That(RtSettingsImport.ChannelSliderFor(0), Is.EqualTo(0.0));
            Assert.That(RtSettingsImport.MasterSliderFor(0, out _), Is.EqualTo(0.0));
            Assert.That(RtSettingsImport.ChannelSliderFor(0.5), Is.EqualTo(0.0), "under -40 dB there is no slider position");
            Assert.That(RtSettingsImport.ChannelSliderFor(100), Is.EqualTo(100.0).Within(1e-9));
        }

        [Test]
        public void AVolumeAtOrBelowTheBottomOfTheSlidersIsReportedAsSilent()
        {
            var plan = Parse(("audio.musicVolume", 1), ("audio.hitsoundVolume", 0));

            Assert.That(plan.MusicVolume, Is.EqualTo(0.0));
            var entry = Entry(plan.Report, "audio.musicVolume");
            Assert.That(entry.Outcome, Is.EqualTo(ImportOutcome.Converted));
            Assert.That(entry.Detail, Is.EqualTo(Change(ImportNote.VolumeSilent, "1", "0%")));
            Assert.That(Entry(plan.Report, "audio.hitsoundVolume").Outcome, Is.EqualTo(ImportOutcome.Applied), "0 stays 0");
        }

        [Test]
        public void TheReportListsSkinSettingsInTheExportsOrder()
        {
            var paths = Parse().Report.Entries.Select(e => e.Path).ToList();

            Assert.That(paths.IndexOf("skin.activeSkinType"), Is.LessThan(paths.IndexOf("skin.customColors.keyColor")));
            Assert.That(paths.IndexOf("skin.activeSkinName"), Is.LessThan(paths.IndexOf("skin.customColors.keyColor")));
            Assert.That(paths.IndexOf("audio.masterVolume"), Is.LessThan(paths.IndexOf("keyboard.size")));
        }

        [Test]
        public void AMasterAboveHalfIsCappedAndReported()
        {
            double slider = RtSettingsImport.MasterSliderFor(100, out double shortfall);
            Assert.That(slider, Is.EqualTo(100.0));
            Assert.That(shortfall, Is.EqualTo(6.0).Within(1e-9), "OpenRT keeps 6 dB of headroom that cannot be cancelled at full volume");

            var report = Parse(("audio.masterVolume", 100)).Report;
            var entry = Entry(report, "audio.masterVolume");
            Assert.That(entry.Outcome, Is.EqualTo(ImportOutcome.Converted));
            Assert.That(entry.Detail, Is.EqualTo(Change(ImportNote.VolumeCapped, "100", "100%") with { Value = "6" }));
        }

        [Test]
        public void AMasterJustAboveHalfIsNeverReportedAsZeroDecibelsQuieter()
        {
            RtSettingsImport.MasterSliderFor(50.3, out double shortfall);
            Assert.That(shortfall, Is.GreaterThan(0.0).And.LessThan(0.05));

            var entry = Entry(Parse(("audio.masterVolume", 50.3)).Report, "audio.masterVolume");
            Assert.That((entry.Detail.Note, entry.Detail.Value), Is.EqualTo((ImportNote.VolumeCapped, "0.1")));
        }

        [Test]
        public void AMasterBelowTheCapIsNotReportedAsCapped()
        {
            var plan = Parse();
            var entry = Entry(plan.Report, "audio.masterVolume");
            Assert.That(entry.Outcome, Is.EqualTo(ImportOutcome.Converted));
            Assert.That(entry.Detail, Is.EqualTo(Change(ImportNote.VolumeMatched, "40", "95%")));
        }

        [TestCase(1.0)]
        [TestCase(30.0)]
        [TestCase(68.0)]
        [TestCase(99.0)]
        public void AConvertedVolumeIsNamedAsTheAudioSettingsLabelTheSlider(double rtVolume)
        {
            var plan = Parse(("audio.musicVolume", rtVolume));
            string label = OpenRT.UI.Screens.SettingsLabels.Volume(plan.MusicVolume!.Value);

            var detail = Entry(plan.Report, "audio.musicVolume").Detail;
            Assert.That((detail.From, detail.To), Is.EqualTo(($"{rtVolume}", label)));
        }

        [Test]
        public void ApplyingSetsTheFourVolumes()
        {
            Apply(Parse());

            Assert.That(Db(AudioManager.Gain(audio.MasterVolume.Value, audio.MusicVolume.Value)), Is.EqualTo(Db(0.4 * 0.5)).Within(1e-3));
            Assert.That(Db(AudioManager.Gain(audio.MasterVolume.Value, audio.HitsoundVolume.Value)), Is.EqualTo(Db(0.4 * 0.75)).Within(1e-3));
            Assert.That(audio.ButtonVolume.Value, Is.EqualTo(0.0));
            Assert.That(AudioManager.Gain(audio.MasterVolume.Value, audio.ButtonVolume.Value), Is.EqualTo(0f));
        }

        // ---- timing -----------------------------------------------------------------------------------------------

        [Test]
        public void SecondsBecomeWholeMillisecondsRoundedAwayFromZero()
        {
            var plan = Parse();

            Assert.That(plan.ApproachTimeMs, Is.EqualTo(420));
            Assert.That(plan.InitialDelayMs, Is.EqualTo(1250));
            Assert.That(plan.RetryDelayMs, Is.EqualTo(500));
            Assert.That(plan.TypingFadeMs, Is.EqualTo(300));
            Assert.That(plan.NoteFadeOutMs, Is.EqualTo(13), "12.5 ms rounds up");
            Assert.That(plan.NoteFadeInMs, Is.EqualTo(450));
            Assert.That(plan.AudioOffsetMs, Is.EqualTo(-25), "-24.5 ms rounds away from zero");
            Assert.That(plan.VisualOffsetMs, Is.EqualTo(25));
            Assert.That(plan.ReleaseOffsetMs, Is.EqualTo(30));
        }

        [Test]
        public void ConvertedTimingsShowBothValues()
        {
            var report = Parse().Report;

            Assert.That(Entry(report, "visual.approachRate"), Is.EqualTo(new ImportReportEntry("visual.approachRate", ImportOutcome.Converted, null, Change(ImportNote.SecondsChange, "0.42", "420"))));
            Assert.That(Entry(report, "game.audioOffset").Detail, Is.EqualTo(Change(ImportNote.RoundedMilliseconds, "-24.5", "-25")));
            Assert.That(Entry(report, "game.releaseOffset").Outcome, Is.EqualTo(ImportOutcome.Applied), "a whole millisecond count needs no conversion");
        }

        [Test]
        public void ApplyingSetsTheTimingSettings()
        {
            Apply(Parse());

            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(420));
            Assert.That(skins.InitialDelayMs.Value, Is.EqualTo(1250));
            Assert.That(skins.RetryDelayMs.Value, Is.EqualTo(500));
            Assert.That(skins.TypingFadeMs.Value, Is.EqualTo(300));
            Assert.That(skins.NoteFadeOutMs.Value, Is.EqualTo(13));
            Assert.That(skins.NoteFadeInMs.Value, Is.EqualTo(450));
            Assert.That(skins.AudioOffset.Value, Is.EqualTo(-25));
            Assert.That(skins.VisualOffset.Value, Is.EqualTo(25));
            Assert.That(skins.ReleaseOffsetMs.Value, Is.EqualTo(30));
        }

        // ---- keyboard ---------------------------------------------------------------------------------------------

        [Test]
        public void KeyboardOffsetsBecomePixelsAtTheKeySpacing()
        {
            var plan = Parse();

            Assert.That(plan.OffsetX, Is.EqualTo(0.5 * 145.0 * 1.1).Within(1e-3));
            Assert.That(plan.OffsetY, Is.EqualTo(-1.0 * 145.0 * 1.1).Within(1e-3));
            Assert.That(Entry(plan.Report, "keyboard.offsetX").Detail, Is.EqualTo(Change(ImportNote.OffsetConverted, "0.5", "79.75")));
        }

        [Test]
        public void OffsetsUseTheGamesDefaultSpacingWhenTheExportHasNone()
        {
            var plan = Parse(("keyboard.spacing", null), ("keyboard.offsetX", 2));
            Assert.That(plan.OffsetX, Is.EqualTo(290f));
        }

        [Test]
        public void OffsetsBeyondOpenRtsRangeAreClampedAndReported()
        {
            var plan = Parse(("keyboard.spacing", 2), ("keyboard.offsetX", 4), ("keyboard.offsetY", -4));

            Assert.That(plan.OffsetX, Is.EqualTo(RtImportLimits.OffsetMax));
            Assert.That(plan.OffsetY, Is.EqualTo(RtImportLimits.OffsetMin));
            var detail = Entry(plan.Report, "keyboard.offsetX").Detail;
            Assert.That((detail.Note, detail.Min, detail.Max), Is.EqualTo((ImportNote.OffsetLimited, "-500", "500")));
        }

        [Test]
        public void SizeSpacingAndRowSpacingClampToOpenRtsSmallestAndSayWhen()
        {
            var plan = Parse(("keyboard.size", 0.1), ("keyboard.rowSpacing", 0.15));

            Assert.That(plan.KeySize, Is.EqualTo(RtImportLimits.KeyScaleMin));
            Assert.That(plan.RowSpacing, Is.EqualTo(RtImportLimits.KeyScaleMin));
            Assert.That(plan.KeySpacing, Is.EqualTo(1.1f));
            Assert.That(Entry(plan.Report, "keyboard.size").Outcome, Is.EqualTo(ImportOutcome.Converted));
            Assert.That(Entry(plan.Report, "keyboard.size").Detail, Is.EqualTo(Change(ImportNote.RaisedMinimum, "0.1", "0.2")));
            Assert.That(Entry(plan.Report, "keyboard.spacing").Outcome, Is.EqualTo(ImportOutcome.Applied));
        }

        [Test]
        public void TheLimitsMatchTheSkinManagersBindables()
        {
            Assert.That(skins.KeySize.MinValue, Is.EqualTo(RtImportLimits.KeyScaleMin));
            Assert.That(skins.KeySize.MaxValue, Is.EqualTo(RtImportLimits.KeyScaleMax));
            Assert.That(skins.KeySpacing.MinValue, Is.EqualTo(RtImportLimits.KeyScaleMin));
            Assert.That(skins.KeySpacing.MaxValue, Is.EqualTo(RtImportLimits.KeyScaleMax));
            Assert.That(skins.RowSpacing.MinValue, Is.EqualTo(RtImportLimits.KeyScaleMin));
            Assert.That(skins.RowSpacing.MaxValue, Is.EqualTo(RtImportLimits.KeyScaleMax));
            Assert.That(skins.OffsetX.MinValue, Is.EqualTo(RtImportLimits.OffsetMin));
            Assert.That(skins.OffsetX.MaxValue, Is.EqualTo(RtImportLimits.OffsetMax));
            Assert.That(skins.OffsetY.MinValue, Is.EqualTo(RtImportLimits.OffsetMin));
            Assert.That(skins.OffsetY.MaxValue, Is.EqualTo(RtImportLimits.OffsetMax));
            Assert.That(skins.Split.MinValue, Is.EqualTo(RtImportLimits.SplitMin));
            Assert.That(skins.Split.MaxValue, Is.EqualTo(RtImportLimits.SplitMax));
        }

        [Test]
        public void ApplyingSetsTheKeyboard()
        {
            Apply(Parse());

            Assert.That(skins.KeySize.Value, Is.EqualTo(1.2f));
            Assert.That(skins.KeySpacing.Value, Is.EqualTo(1.1f));
            Assert.That(skins.RowSpacing.Value, Is.EqualTo(0.8f));
            Assert.That(skins.OffsetX.Value, Is.EqualTo(79.75f).Within(1e-3));
            Assert.That(skins.OffsetY.Value, Is.EqualTo(-159.5f).Within(1e-3));
            Assert.That(skins.Split.Value, Is.EqualTo(1.5f), "split stays in key pitches");
            Assert.That(skins.Layout.Value, Is.EqualTo("custom_test"));
            Assert.That(skins.CurrentSkin.Value.Keyboard.RowOffsets, Is.EqualTo(new[] { 1.5f, 2.25f, 2.75f }));
            Assert.That(skins.CurrentSkin.Value.Keyboard.UrBarScale, Is.EqualTo(0.5f));
        }

        [Test]
        public void SplitIsReportedWithItsUnit()
        {
            var entry = Entry(Parse().Report, "keyboard.split");
            Assert.That(entry.Outcome, Is.EqualTo(ImportOutcome.Applied));
            Assert.That(entry.Detail.Note, Is.EqualTo(ImportNote.KeyUnits));
        }

        [Test]
        public void RowOffsetsNeedThreeNumbers()
        {
            var plan = Parse(("keyboard.rowOffsets", new[] { 1.0, 2.0 }));

            Assert.That(plan.RowOffsets, Is.Null);
            Assert.That(Entry(plan.Report, "keyboard.rowOffsets").Outcome, Is.EqualTo(ImportOutcome.Invalid));
        }

        [Test]
        public void RowOffsetsAndUrBarScaleOutsideACreatedSkinAreHeldByTheCurrentSkin()
        {
            var plan = Parse(("skin.activeSkinType", "rts"), ("skin.activeSkinName", "Classic"));
            Apply(plan);

            Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo("Classic"));
            Assert.That(skins.CurrentSkin.Value.Keyboard.RowOffsets, Is.EqualTo(new[] { 1.5f, 2.25f, 2.75f }));
            Assert.That(Entry(plan.Report, "keyboard.rowOffsets").Detail.Note, Is.EqualTo(ImportNote.SessionOnly));
            Assert.That(Entry(plan.Report, "keyboard.urBarScale").Detail.Note, Is.EqualTo(ImportNote.SessionOnly));
        }

        // ---- layouts ----------------------------------------------------------------------------------------------

        [Test]
        public void ACustomLayoutIsImportedAndSelected()
        {
            var plan = Parse();
            Apply(plan);

            Assert.That(plan.CustomLayouts.Keys, Is.EquivalentTo(new[] { "custom_test" }));
            Assert.That(Entry(plan.Report, "layouts.customLayouts.custom_test").Outcome, Is.EqualTo(ImportOutcome.Applied));
            Assert.That(skins.CustomLayouts.Value, Does.ContainKey("custom_test"));
            var layout = KeyboardLayouts.Resolve(skins.Layout.Value, skins.CustomLayouts.Value);
            Assert.That(layout.Id, Is.EqualTo("custom_test"));
            Assert.That(layout.InputKeyAt(0, 0), Is.EqualTo("a"));
            Assert.That(layout.LabelAt(2, 9), Is.EqualTo(" "));
        }

        [Test]
        public void ImportedLayoutsAreAddedToThePlayersOwn()
        {
            skins.CustomLayouts.Value = new System.Collections.Generic.Dictionary<string, CustomKeyboardLayout>
            {
                ["custom_mine"] = new() { Name = "Mine" },
            };

            Apply(Parse());

            Assert.That(skins.CustomLayouts.Value.Keys, Is.EquivalentTo(new[] { "custom_mine", "custom_test" }));
        }

        [Test]
        public void EmptyLabelsReadAsBlankKeys()
        {
            var layout = JObject.Parse(ExportJson)["layouts"]!["customLayouts"]!["custom_test"]!.DeepClone();
            layout["displayRows"]![2]![9] = "";

            var plan = Parse(("layouts.customLayouts.custom_test", layout));

            var entry = Entry(plan.Report, "layouts.customLayouts.custom_test");
            Assert.That(entry.Outcome, Is.EqualTo(ImportOutcome.Converted));
            Assert.That((entry.Detail.Note, entry.Detail.Count), Is.EqualTo((ImportNote.BlankLabels, 1)));
            Assert.That(plan.CustomLayouts, Does.ContainKey("custom_test"));
        }

        [Test]
        public void AnInvalidCustomLayoutIsDroppedAndTheLayoutStays()
        {
            var layout = JObject.Parse(ExportJson)["layouts"]!["customLayouts"]!["custom_test"]!.DeepClone();
            layout["rows"]![0]![1] = "a";

            var plan = Parse(("layouts.customLayouts.custom_test", layout));
            Apply(plan);

            Assert.That(Entry(plan.Report, "layouts.customLayouts.custom_test").Outcome, Is.EqualTo(ImportOutcome.Invalid));
            Assert.That(plan.CustomLayouts, Is.Empty);
            Assert.That(Entry(plan.Report, "keyboard.layout").Outcome, Is.EqualTo(ImportOutcome.Missing));
            Assert.That(skins.Layout.Value, Is.EqualTo("qwerty"));
        }

        [Test]
        public void ACustomLayoutIdMustStartWithCustom()
        {
            var layout = JObject.Parse(ExportJson)["layouts"]!["customLayouts"]!["custom_test"]!.DeepClone();
            var plan = Parse(("layouts.customLayouts", new JObject { ["mine"] = layout }));

            Assert.That(Entry(plan.Report, "layouts.customLayouts.mine").Outcome, Is.EqualTo(ImportOutcome.Invalid));
        }

        [Test]
        public void ABuiltInLayoutOpenRtLacksIsReportedAndTheLayoutStays()
        {
            var plan = Parse(("keyboard.layout", "colemak"));
            Apply(plan);

            var entry = Entry(plan.Report, "keyboard.layout");
            Assert.That(entry.Outcome, Is.EqualTo(ImportOutcome.Ignored));
            Assert.That(entry.Reason, Is.EqualTo(IgnoreReason.NotSupportedYet));
            Assert.That(skins.Layout.Value, Is.EqualTo("qwerty"));
        }

        [Test]
        public void QwertyIsApplied()
        {
            var plan = Parse(("keyboard.layout", "qwerty"));
            Assert.That(plan.Layout, Is.EqualTo("qwerty"));
            Assert.That(Entry(plan.Report, "keyboard.layout").Outcome, Is.EqualTo(ImportOutcome.Applied));
        }

        // ---- visual and gameplay ----------------------------------------------------------------------------------

        [Test]
        public void VisualSettingsAreMapped()
        {
            var plan = Parse();
            Apply(plan);

            Assert.That(skins.ParticlesEnabled.Value, Is.True);
            Assert.That(skins.KeyPressAnimation.Value, Is.True);
            Assert.That(skins.ReverseApproachCircles.Value, Is.True);
            Assert.That(skins.KeyPressGlowIntensity.Value, Is.EqualTo(55f));
            Assert.That(skins.HitGlowIntensity.Value, Is.EqualTo(65f));
            Assert.That(skins.ShapeType.Value, Is.EqualTo("hexagon"));
            Assert.That(skins.NoteOpacity.Value, Is.EqualTo(75f).Within(1e-3));
            Assert.That(Entry(plan.Report, "visual.appearingKeysOpacity").Detail, Is.EqualTo(Change(ImportNote.PercentChange, "0.75", "75")));
        }

        [TestCase("circle")]
        [TestCase("square")]
        [TestCase("rounded_square")]
        [TestCase("heart")]
        [TestCase("star")]
        [TestCase("hexagon")]
        [TestCase("diamond")]
        [TestCase("triangle")]
        public void EveryShapeNameMapsToItself(string shape)
        {
            Assert.That(Parse(("visual.shapeType", shape)).ShapeType, Is.EqualTo(shape));
        }

        [Test]
        public void TheUpsideDownTriangleIsNotARhythmTyperShape()
        {
            Assert.That(Parse(("visual.shapeType", "triangle_flipped")).ShapeType, Is.Null);
        }

        [Test]
        public void GameplaySettingsAreMapped()
        {
            var plan = Parse(("game.mixedApproach", false), ("game.combinedApproach", true));
            Apply(plan);

            Assert.That(skins.ApproachStartScale.Value, Is.EqualTo(2.5f));
            Assert.That(skins.CombinedApproach.Value, Is.True);
            Assert.That(skins.MixedApproach.Value, Is.False);
            Assert.That(skins.HiddenApproach.Value, Is.True);
            Assert.That(skins.HiddenFadePoint.Value, Is.EqualTo(0.6f));
            Assert.That(skins.ApproachEasing.Value, Is.EqualTo(ApproachEasing.CubicOut));
            Assert.That(skins.HidePerfectJudgments.Value, Is.True);
        }

        [Test]
        public void MixedAndCombinedBothOnKeepsMixedAndSaysSo()
        {
            var plan = Parse(("game.mixedApproach", true), ("game.combinedApproach", true));
            Apply(plan);

            Assert.That(plan.MixedApproach, Is.True);
            Assert.That(plan.CombinedApproach, Is.False);
            Assert.That(skins.MixedApproach.Value, Is.True);
            Assert.That(skins.CombinedApproach.Value, Is.False);
            Assert.That(Entry(plan.Report, "game.mixedApproach").Outcome, Is.EqualTo(ImportOutcome.Applied));
            var combined = Entry(plan.Report, "game.combinedApproach");
            Assert.That(combined.Outcome, Is.EqualTo(ImportOutcome.Converted));
            Assert.That(combined.Detail.Note, Is.EqualTo(ImportNote.StylesExclusive));
        }

        [Test]
        public void MixedAndCombinedAreOverwrittenWhateverTheyWereBefore()
        {
            skins.CombinedApproach.Value = true;
            Apply(Parse(("game.mixedApproach", true), ("game.combinedApproach", false)));
            Assert.That(skins.MixedApproach.Value, Is.True);
            Assert.That(skins.CombinedApproach.Value, Is.False);

            Apply(Parse(("game.mixedApproach", false), ("game.combinedApproach", true)));
            Assert.That(skins.MixedApproach.Value, Is.False);
            Assert.That(skins.CombinedApproach.Value, Is.True);
        }

        [Test]
        public void TheBackgroundDimIsTheOpacityTurnedAround()
        {
            var plan = Parse();
            Apply(plan);

            Assert.That(skins.BackgroundDim.Value, Is.EqualTo(60.0).Within(1e-9));
            Assert.That(Entry(plan.Report, "background.backgroundImageOpacity").Detail, Is.EqualTo(Change(ImportNote.DimChange, "40", "60")));
        }

        [Test]
        public void TheBackgroundColourIsTheGamesHexColour()
        {
            var plan = Parse();
            Apply(plan);

            Assert.That(plan.BackgroundColour, Is.EqualTo("#102030"));
            Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#102030"));
            Assert.That(Entry(plan.Report, "background.color").Outcome, Is.EqualTo(ImportOutcome.Applied));
        }

        [TestCase("#abc", "#AABBCC")]
        [TestCase("1a1a2e", "#1A1A2E")]
        public void ABackgroundColourInAnotherHexFormIsWrittenAsRrggbb(string given, string expected)
        {
            var plan = Parse(("background.color", given));
            Apply(plan);

            Assert.That(skins.BackgroundColour.Value, Is.EqualTo(expected));
        }

        [Test]
        public void ABackgroundColourWithAnOpacityPartKeepsItsRedGreenAndBlue()
        {
            var plan = Parse(("background.color", "#10203080"));
            Apply(plan);

            Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#102030"));
            Assert.That(Entry(plan.Report, "background.color").Outcome, Is.EqualTo(ImportOutcome.Converted));
        }

        [TestCase("blue")]
        [TestCase("#12345")]
        [TestCase("#gg0000")]
        public void AnInvalidBackgroundColourIsReportedAndTheColourStays(string given)
        {
            skins.BackgroundColour.Value = "#445566";
            var plan = Parse(("background.color", given));
            Apply(plan);

            Assert.That(plan.BackgroundColour, Is.Null);
            Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#445566"));
            Assert.That(Entry(plan.Report, "background.color").Outcome, Is.EqualTo(ImportOutcome.Invalid));
        }

        [Test]
        public void AMissingBackgroundColourLeavesTheColourAlone()
        {
            skins.BackgroundColour.Value = "#445566";
            var plan = Parse(("background.color", null));
            Apply(plan);

            Assert.That(plan.BackgroundColour, Is.Null);
            Assert.That(skins.BackgroundColour.Value, Is.EqualTo("#445566"));
        }

        [Test]
        public void EveryRangeEndIsKeptWithoutAHiddenClamp()
        {
            var ends = new (string Path, object Low, object High)[]
            {
                ("visual.approachRate", 0.2, 10),
                ("visual.keyPressGlowIntensity", 0, 100),
                ("visual.hitGlowIntensity", 0, 100),
                ("visual.appearingKeysOpacity", 0, 1),
                ("game.initialDelay", 0, 3),
                ("game.retryDelay", 0, 3),
                ("game.audioOffset", -1000, 1000),
                ("game.visualOffset", -1000, 1000),
                ("game.releaseOffset", 0, 100),
                ("game.typingFadeDuration", 0, 2),
                ("game.noteFadeDuration", 0, 1),
                ("game.noteFadeInDuration", 0, 10),
                ("game.approachCircleStartScale", 1, 30),
                ("game.hiddenFadePoint", 0.1, 1),
                ("keyboard.split", 0, 5),
                ("keyboard.urBarScale", 0, 2),
                ("background.backgroundImageOpacity", 0, 1),
                ("keyboard.size", 0.2, 2),
                ("keyboard.spacing", 0.2, 2),
                ("keyboard.rowSpacing", 0.2, 2),
            };

            foreach (bool high in new[] { false, true })
            {
                var edits = ends.Select(e => (e.Path, (object?)(high ? e.High : e.Low))).ToArray();
                var plan = Parse(edits);
                Apply(plan);

                Assert.That(plan.Report.Count(ImportOutcome.Invalid), Is.EqualTo(0), "no range end is rejected");
                Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(plan.ApproachTimeMs));
                Assert.That(skins.InitialDelayMs.Value, Is.EqualTo(plan.InitialDelayMs));
                Assert.That(skins.RetryDelayMs.Value, Is.EqualTo(plan.RetryDelayMs));
                Assert.That(skins.AudioOffset.Value, Is.EqualTo(plan.AudioOffsetMs));
                Assert.That(skins.VisualOffset.Value, Is.EqualTo(plan.VisualOffsetMs));
                Assert.That(skins.ReleaseOffsetMs.Value, Is.EqualTo(plan.ReleaseOffsetMs));
                Assert.That(skins.TypingFadeMs.Value, Is.EqualTo(plan.TypingFadeMs));
                Assert.That(skins.NoteFadeOutMs.Value, Is.EqualTo(plan.NoteFadeOutMs));
                Assert.That(skins.NoteFadeInMs.Value, Is.EqualTo(plan.NoteFadeInMs));
                Assert.That(skins.ApproachStartScale.Value, Is.EqualTo(plan.ApproachStartScale));
                Assert.That(skins.HiddenFadePoint.Value, Is.EqualTo(plan.HiddenFadePoint));
                Assert.That(skins.KeyPressGlowIntensity.Value, Is.EqualTo(plan.KeyPressGlowIntensity));
                Assert.That(skins.HitGlowIntensity.Value, Is.EqualTo(plan.HitGlowIntensity));
                Assert.That(skins.NoteOpacity.Value, Is.EqualTo(plan.NoteOpacity));
                Assert.That(skins.Split.Value, Is.EqualTo(plan.Split));
                Assert.That(skins.BackgroundDim.Value, Is.EqualTo(plan.BackgroundDim));
                Assert.That(skins.KeySize.Value, Is.EqualTo(plan.KeySize));
                Assert.That(skins.KeySpacing.Value, Is.EqualTo(plan.KeySpacing));
                Assert.That(skins.RowSpacing.Value, Is.EqualTo(plan.RowSpacing));
            }
        }

        // ---- invalid values ---------------------------------------------------------------------------------------

        [Test]
        public void AnOutOfRangeValueIsDroppedNotClamped()
        {
            skins.ApproachTimeMs.Value = 777;
            var plan = Parse(("visual.approachRate", 11), ("game.hiddenFadePoint", 0.05), ("audio.musicVolume", 101), ("keyboard.size", 2.5));
            Apply(plan);

            Assert.That(plan.ApproachTimeMs, Is.Null);
            Assert.That(plan.HiddenFadePoint, Is.Null);
            Assert.That(plan.MusicVolume, Is.Null);
            Assert.That(plan.KeySize, Is.Null);
            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(777), "the player's setting stays");
            Assert.That(audio.MusicVolume.Value, Is.EqualTo(100.0));
            foreach (string path in new[] { "visual.approachRate", "game.hiddenFadePoint", "audio.musicVolume", "keyboard.size" })
                Assert.That(Entry(plan.Report, path).Outcome, Is.EqualTo(ImportOutcome.Invalid), path);
            var detail = Entry(plan.Report, "visual.approachRate").Detail;
            Assert.That((detail.Note, detail.Min, detail.Max), Is.EqualTo((ImportNote.OutOfRange, "0.2", "10")));
        }

        // ---- custom overall difficulty ----------------------------------------------------------------------------

        [Test]
        public void TheCustomOdSwitchAndValueTurnTheOdOverrideOn()
        {
            var plan = Parse();
            Apply(plan);

            Assert.That(plan.OdOverrideEnabled, Is.True);
            Assert.That(plan.OdOverride, Is.EqualTo(6.0));
            Assert.That(Entry(plan.Report, "game.customODEnabled").Outcome, Is.EqualTo(ImportOutcome.Applied));
            Assert.That(Entry(plan.Report, "game.customOD").Outcome, Is.EqualTo(ImportOutcome.Applied));
            Assert.That(mods.IsModActive(OdOverrideMod.Id), Is.True);
            Assert.That(mods.OdOverride, Is.EqualTo(6.0));
        }

        [Test]
        public void TheImportedValueIsNotReplacedByTheSelectedChartsOd()
        {
            mods.ChartOd = () => 9.0;

            Apply(Parse());

            Assert.That(mods.OdOverride, Is.EqualTo(6.0));
        }

        [Test]
        public void ASwitchThatIsOffTurnsTheOverrideOffAndKeepsTheValue()
        {
            mods.ToggleMod(OdOverrideMod.Id);
            var plan = Parse(("game.customODEnabled", false), ("game.customOD", 7.5));
            Apply(plan);

            Assert.That(mods.IsModActive(OdOverrideMod.Id), Is.False);
            Assert.That(mods.OdValue, Is.EqualTo(7.5));
        }

        [TestCase(11.0, 11.0, ImportOutcome.Applied)]
        [TestCase(0.0, 0.0, ImportOutcome.Applied)]
        [TestCase(12.0, 11.0, ImportOutcome.Converted)]
        [TestCase(300.0, 11.0, ImportOutcome.Converted)]
        [TestCase(-1.0, 0.0, ImportOutcome.Converted)]
        [TestCase(8.25, 8.3, ImportOutcome.Converted)]
        [TestCase(8.5, 8.5, ImportOutcome.Applied)]
        public void ACustomOdIsHeldToTheOverridesRangeAndStep(double exported, double expected, ImportOutcome outcome)
        {
            var plan = Parse(("game.customOD", exported));
            Apply(plan);

            Assert.That(plan.OdOverride, Is.EqualTo(expected));
            Assert.That(mods.OdValue, Is.EqualTo(expected));
            Assert.That(Entry(plan.Report, "game.customOD").Outcome, Is.EqualTo(outcome));
        }

        [Test]
        public void AnOutOfRangeCustomOdSaysItWasHeldToTheLimit()
        {
            var plan = Parse(("game.customOD", 12));

            Assert.That(Entry(plan.Report, "game.customOD").Detail,
                Is.EqualTo(Change(ImportNote.StrictnessLimited, "12", "11") with { Min = "0", Max = "11" }));
        }

        [Test]
        public void ACustomOdThatIsNotANumberIsInvalidAndLeavesTheValue()
        {
            mods.SetOd(3.0);
            var plan = Parse(("game.customOD", "high"), ("game.customODEnabled", "yes"));
            Apply(plan);

            Assert.That(Entry(plan.Report, "game.customOD").Outcome, Is.EqualTo(ImportOutcome.Invalid));
            Assert.That(Entry(plan.Report, "game.customODEnabled").Outcome, Is.EqualTo(ImportOutcome.Invalid));
            Assert.That(plan.OdOverride, Is.Null);
            Assert.That(plan.OdOverrideEnabled, Is.Null);
            Assert.That(mods.OdValue, Is.EqualTo(3.0));
            Assert.That(mods.IsModActive(OdOverrideMod.Id), Is.False);
        }

        [Test]
        public void AnExportWithoutTheOdKeysLeavesTheOverrideAlone()
        {
            mods.SetOd(4.0);
            var plan = Parse(("game.customODEnabled", null), ("game.customOD", null));
            Apply(plan);

            Assert.That(plan.OdOverrideEnabled, Is.Null);
            Assert.That(plan.OdOverride, Is.Null);
            Assert.That(mods.OdValue, Is.EqualTo(4.0));
            Assert.That(mods.IsModActive(OdOverrideMod.Id), Is.False);
        }

        [Test]
        public void AnImportInRhythmRatingModeKeepsTheOverrideForWhenOfficialModeComesBack()
        {
            mods.OfficialMode = false;
            Apply(Parse());

            Assert.That(mods.OdOverride, Is.Null);

            mods.OfficialMode = true;

            Assert.That(mods.OdOverride, Is.EqualTo(6.0));
        }

        [Test]
        public void AWrongTypeIsInvalid()
        {
            var plan = Parse(
                ("visual.approachRate", "0.5"),
                ("visual.particlesEnabled", 1),
                ("game.approachEasing", "wobble"),
                ("visual.shapeType", "pentagon"),
                ("keyboard.layout", 5),
                ("skin.activeSkinType", "legacy"));

            Assert.That(Entry(plan.Report, "visual.approachRate").Outcome, Is.EqualTo(ImportOutcome.Invalid));
            Assert.That(Entry(plan.Report, "visual.particlesEnabled").Outcome, Is.EqualTo(ImportOutcome.Invalid));
            Assert.That(Entry(plan.Report, "visual.shapeType").Outcome, Is.EqualTo(ImportOutcome.Invalid));
            Assert.That(Entry(plan.Report, "game.approachEasing").Outcome, Is.EqualTo(ImportOutcome.Invalid), "an unknown option is not silently linear");
            Assert.That(Entry(plan.Report, "keyboard.layout").Outcome, Is.EqualTo(ImportOutcome.Invalid));
            Assert.That(Entry(plan.Report, "skin.activeSkinType").Outcome, Is.EqualTo(ImportOutcome.Invalid));
            Assert.That(plan.ApproachEasing, Is.Null);
            Assert.That(plan.ShapeType, Is.Null);
            Assert.That(plan.NewSkin, Is.Null);
        }

        [Test]
        public void AnInvalidColourIsDropped()
        {
            var plan = Parse(
                ("skin.customColors.keyColor", new { r = 300, g = 0, b = 0, a = 1 }),
                ("skin.customColors.keyBorderColor", "not a colour"),
                ("skin.customColors.snapColors.2", new { r = 0, g = 0 }));

            Assert.That(Entry(plan.Report, "skin.customColors.keyColor").Outcome, Is.EqualTo(ImportOutcome.Invalid));
            Assert.That(Entry(plan.Report, "skin.customColors.keyBorderColor").Outcome, Is.EqualTo(ImportOutcome.Invalid));
            Assert.That(Entry(plan.Report, "skin.customColors.snapColors.2").Outcome, Is.EqualTo(ImportOutcome.Invalid));
            Assert.That(plan.SnapColours, Does.Not.ContainKey("2"), "a missing divisor draws white, as in the game");
            Assert.That(plan.NewSkin!.Document["colors"]!["keyColor"]!.Value<string>(), Is.EqualTo("#1F1F33"), "the game's default fills the gap");
        }

        [Test]
        public void ATextThatIsNotAnExportIsRefusedWithACode()
        {
            var notJson = Assert.Throws<RtSettingsImportException>(() => RtSettingsImport.Parse("{ nope"));
            Assert.That(notJson!.Code, Is.EqualTo("ERR_RT_IMPORT_NOT_JSON"));
            Assert.That(notJson.Message, Does.StartWith("ERR_RT_IMPORT_NOT_JSON"));

            var notObject = Assert.Throws<RtSettingsImportException>(() => RtSettingsImport.Parse("[1, 2]"));
            Assert.That(notObject!.Code, Is.EqualTo("ERR_RT_IMPORT_NOT_AN_EXPORT"));

            Assert.Throws<RtSettingsImportException>(() => RtSettingsImport.Parse(""));
        }

        [Test]
        public void AGroupThatIsNotAnObjectIsInvalid()
        {
            var plan = Parse(("audio", 5));
            Assert.That(Entry(plan.Report, "audio").Outcome, Is.EqualTo(ImportOutcome.Invalid));
            Assert.That(plan.MasterVolume, Is.Null);
        }

        // ---- ignored settings -------------------------------------------------------------------------------------

        [TestCase("audio.onlineOffsets", IgnoreReason.OnlineOnly)]
        [TestCase("game.disablePresence", IgnoreReason.OnlineOnly)]
        [TestCase("game.inGameLeaderboard", IgnoreReason.OnlineOnly)]
        [TestCase("visual.glowHitEffects", IgnoreReason.NoEffectInGame)]
        [TestCase("game.snapColoring", IgnoreReason.NoEffectInGame)]
        [TestCase("game.approachCircleFadeIn", IgnoreReason.OlderGameVersion)]
        [TestCase("skin.customColors.keyPressedLightColor", IgnoreReason.OlderGameVersion)]
        [TestCase("skin.customColors.snapColors.holdContinuous", IgnoreReason.OlderGameVersion)]
        [TestCase("skin.customColors.snapColors.holdContinuousActive", IgnoreReason.OlderGameVersion)]
        [TestCase("skin.customColors.snapColors.holdContinuousOpacity", IgnoreReason.OlderGameVersion)]
        [TestCase("game.frameRateCap", IgnoreReason.NotSupportedYet)]
        [TestCase("game.rateChangeEnabled", IgnoreReason.NotSupportedYet)]
        [TestCase("game.reverseMod", IgnoreReason.NotSupportedYet)]
        [TestCase("game.horizontalMirror", IgnoreReason.NotSupportedYet)]
        [TestCase("game.randomNotePlacement", IgnoreReason.NotSupportedYet)]
        [TestCase("audio.metronomeEnabled", IgnoreReason.NotSupportedYet)]
        [TestCase("audio.hitsoundSet", IgnoreReason.NotSupportedYet)]
        [TestCase("keybinds.retry", IgnoreReason.NotSupportedYet)]
        [TestCase("background.backgroundVideoEnabled", IgnoreReason.NotSupportedYet)]
        [TestCase("visual.cornerRadius", IgnoreReason.NotSupportedYet)]
        [TestCase("ui.scale", IgnoreReason.NotSupportedYet)]
        [TestCase("game.anchorExtendedLayouts", IgnoreReason.NotSupportedYet)]
        [TestCase("skin.customColors.keyHoverColor", IgnoreReason.NotSupportedYet)]
        [TestCase("editor.musicVolume", IgnoreReason.NotApplicable)]
        [TestCase("visual.showTimelineWaveform", IgnoreReason.NotApplicable)]
        [TestCase("game.extendedLimits", IgnoreReason.NotApplicable)]
        [TestCase("version", IgnoreReason.NotApplicable)]
        [TestCase("exportDate", IgnoreReason.NotApplicable)]
        [TestCase("skin.customColors.keyPressedBorderColor", IgnoreReason.NoEffectInGame)]
        [TestCase("skin.customColors.border", IgnoreReason.NoEffectInGame)]
        public void IgnoredSettingsCarryTheirReason(string path, IgnoreReason reason)
        {
            var entry = Entry(Parse().Report, path);
            Assert.That(entry.Outcome, Is.EqualTo(ImportOutcome.Ignored));
            Assert.That(entry.Reason, Is.EqualTo(reason));
            Assert.That(entry.Detail, Is.Not.EqualTo(ImportDetail.None));
        }

        [Test]
        public void UnknownKeysAndGroupsAreReportedAsUnknown()
        {
            var plan = Parse(
                ("audio.surroundSound", true),
                ("mystery.thing", 1),
                ("skin.customColors.sparkleColor", "#fff"),
                ("skin.customColors.snapColors.default", "#ffffff"),
                ("skin.customColors.snapColors.99", "#ffffff"),
                ("skin.customColors.snapColors.shape", "#ffffff"));

            Assert.That(Entry(plan.Report, "audio.surroundSound").Reason, Is.EqualTo(IgnoreReason.Unknown));
            Assert.That(Entry(plan.Report, "mystery").Reason, Is.EqualTo(IgnoreReason.Unknown));
            Assert.That(Entry(plan.Report, "skin.customColors.sparkleColor").Reason, Is.EqualTo(IgnoreReason.Unknown));
            Assert.That(Entry(plan.Report, "skin.customColors.snapColors.shape").Reason, Is.EqualTo(IgnoreReason.Unknown));
            Assert.That(Entry(plan.Report, "skin.customColors.snapColors.default").Reason, Is.EqualTo(IgnoreReason.NoEffectInGame));
            Assert.That(Entry(plan.Report, "skin.customColors.snapColors.99").Reason, Is.EqualTo(IgnoreReason.NoEffectInGame), "a divisor the game never colours");
        }

        [Test]
        public void TheFixtureLeavesNoSettingUnaccountedFor()
        {
            var report = Parse().Report;
            var mapped = new[] { ImportOutcome.Applied, ImportOutcome.Converted, ImportOutcome.Ignored };

            Assert.That(report.Entries.All(e => mapped.Contains(e.Outcome)), Is.True, "every setting of the fixture is valid");
            Assert.That(report.Entries.Where(e => e.Outcome == ImportOutcome.Ignored).All(e => e.Reason != null), Is.True);
            Assert.That(report.Entries.Where(e => e.Outcome != ImportOutcome.Ignored).All(e => e.Reason == null), Is.True);
            Assert.That(report.Entries.Select(e => e.Path).Distinct().Count(), Is.EqualTo(report.Entries.Count), "one entry per setting");
            Assert.That(report.Count(ImportOutcome.Ignored), Is.GreaterThan(60));
            Assert.That(report.Entries.Where(e => RtSettingsSchema.NameOf(e.Path) == e.Path).Select(e => e.Path), Is.Empty,
                "every setting of an older file has a name a player reads");
        }

        // ---- the current layout -----------------------------------------------------------------------------------

        // Every setting the game has now, with invented values.
        private const string CurrentExportJson = """
{
  "version": 1,
  "exportDate": "2030-05-06T07:08:09.000Z",
  "audio": {
    "masterVolume": 30, "hitsoundVolume": 60, "musicVolume": 45, "buttonVolume": 20, "metronomeVolume": 70,
    "autoplayMusic": true, "muteWhenInactive": false, "metronomeEnabled": true, "downbeatEnabled": false,
    "enableMapHitsounds": false, "hitsoundsOnTime": true
  },
  "timing": { "audioOffset": -18, "visualOffset": 12, "releaseOffset": 35, "onlineOffsets": false },
  "keyboard": {
    "size": 1.3, "spacing": 0.9, "rowSpacing": 1.2, "offsetX": 0.25, "offsetY": -0.5, "rowOffsets": [1.6, 2.1, 2.6],
    "split": 2, "layout": "custom_made", "anchorExtendedLayouts": true
  },
  "visual": {
    "approachRate": 0.85, "approachEasing": "expoOut", "approachCircleStartScale": 4, "reverseApproachCircles": true,
    "mixedApproach": true, "combinedApproach": false, "hiddenApproach": true, "hiddenFadePoint": 0.5,
    "noteFadeInDuration": 0.2, "noteFadeDuration": 0.1, "typingFadeDuration": 0.4, "shapeType": "diamond",
    "cornerRadius": 30, "appearingKeysOpacity": 0.6, "particlesEnabled": true, "keyPressGlowIntensity": 45,
    "hitGlowIntensity": 70, "keyPressAnimation": true, "hidePerfectJudgments": true, "blurMapBackgrounds": 2,
    "showTimelineWaveform": false, "blockBridgeThickness": 0.7, "mineSpikeLength": 1.5, "burstFadeDuration": 0.5
  },
  "game": { "initialDelay": 2, "retryDelay": 0.75, "extendedLimits": true },
  "mods": { "customPlaybackRate": 1.2, "preservePitch": false, "customOD": 7 },
  "ui": {
    "scale": 1.5, "themeBackground": "#101018", "themeAccent": "#22aa66", "solidScoreBarColors": true, "hideGameplayUI": true,
    "showCapsLockIndicator": true, "urBarScale": 1.5, "livePP": true, "scoreV2": true, "inGameLeaderboard": true,
    "showResultsScreenStats": true, "showPPInTopBar": true, "alertForUpdates": true
  },
  "performance": { "frameRateCap": 120, "desynchronizedCanvas": true },
  "online": { "disablePresence": true },
  "keybinds": {
    "escape": "Escape", "retry": "`", "pause": "t", "fullscreen": "f", "select": "Enter", "randomSelection": "Tab",
    "freeTyping": "F2", "leaderboard": ""
  },
  "background": { "backgroundImageOpacity": 0.6, "backgroundVideoOpacity": 0.2, "backgroundVideoEnabled": false, "color": "#202840" },
  "editor": { "musicVolume": 0.4, "hitsoundVolume": 0.6, "backgroundOpacity": 0.7, "classicTimeline": true, "advanceOnPlace": true },
  "skin": {
    "activeSkinType": "custom",
    "activeSkinName": "",
    "customColors": {
      "keyColor": { "r": 11, "g": 22, "b": 33, "a": 1 }, "keyBorderColor": { "r": 44, "g": 55, "b": 66, "a": 1 },
      "keyBorderThickness": 3, "keyPressedColor": { "r": 77, "g": 88, "b": 99, "a": 1 },
      "keyHoverColor": { "r": 1, "g": 2, "b": 3, "a": 1 }, "keyLabelEnabled": true,
      "keyLabelColor": { "r": 201, "g": 202, "b": 203, "a": 1 }, "keyLabelSize": 24,
      "keyLabelPressedColor": { "r": 204, "g": 205, "b": 206, "a": 1 }, "keyLabelHoverColor": { "r": 4, "g": 5, "b": 6, "a": 1 },
      "approachCircleColor": { "r": 207, "g": 0, "b": 0, "a": 1 }, "approachCircleThickness": 4,
      "holdNoteColor": { "r": 0, "g": 208, "b": 0, "a": 1 }, "holdNoteBorderColor": { "r": 0, "g": 209, "b": 0, "a": 1 },
      "holdNoteActiveColor": { "r": 0, "g": 210, "b": 0, "a": 1 }, "holdNoteOpacity": 0.4, "holdNoteThickness": 4,
      "simultaneousNotesEnabled": false, "ignoreSimultaneousForHoldNotes": true,
      "simultaneousNoteColor": { "r": 211, "g": 212, "b": 213, "a": 1 },
      "simultaneousNoteGlowColor": { "r": 214, "g": 215, "b": 216, "a": 1 },
      "snapColoringEnabled": false,
      "snapColors": {
        "1": "#111111", "2": "#222222", "3": "#333333", "4": "#444444", "6": "#666666", "8": "#888888",
        "12": "#121212", "16": "#161616", "holdNoteSnapColoringEnabled": false, "relativeSnapMode": "forward"
      }
    }
  },
  "layouts": {
    "customLayouts": {
      "custom_made": {
        "name": "Made up", "description": "An invented layout",
        "rows": [["a","b","c","d","e","f","g","h","i","j"], ["k","l","m","n","o","p","q","r","s","t"], ["u","v","w","x","y","z",",",".",";","/"]],
        "displayRows": [["A","B","C","D","E","F","G","H","I","J"], ["K","L","M","N","O","P","Q","R","S","T"], ["U","V","W","X","Y","Z",",",".",";","/"]],
        "numberRow": ["+","=","1","2","3","4","5","6","7","8"], "numberDisplayRow": ["+","=","1","2","3","4","5","6","7","8"],
        "created": 1800000000000, "isCustom": true
      }
    }
  }
}
""";

        // The settings of the game's groups that an import gives OpenRT, by the place the game keeps them now.
        private static readonly string[] MappedSettings =
        {
            "audio.masterVolume", "audio.hitsoundVolume", "audio.musicVolume", "audio.buttonVolume",
            "timing.audioOffset", "timing.visualOffset", "timing.releaseOffset",
            "keyboard.size", "keyboard.spacing", "keyboard.rowSpacing", "keyboard.offsetX", "keyboard.offsetY",
            "keyboard.rowOffsets", "keyboard.split", "keyboard.layout",
            "visual.approachRate", "visual.approachEasing", "visual.approachCircleStartScale", "visual.reverseApproachCircles",
            "visual.mixedApproach", "visual.combinedApproach", "visual.hiddenApproach", "visual.hiddenFadePoint",
            "visual.noteFadeInDuration", "visual.noteFadeDuration", "visual.typingFadeDuration", "visual.shapeType",
            "visual.appearingKeysOpacity", "visual.particlesEnabled", "visual.keyPressGlowIntensity", "visual.hitGlowIntensity",
            "visual.keyPressAnimation", "visual.hidePerfectJudgments",
            "game.initialDelay", "game.retryDelay", "mods.customOD", "mods.preservePitch",
            "ui.themeAccent", "ui.showCapsLockIndicator", "ui.urBarScale",
            "keybinds.freeTyping", "background.backgroundImageOpacity", "background.color",
        };

        private static System.Collections.Generic.IEnumerable<string> PlainSettings(string json) =>
            JObject.Parse(json).Properties()
                .Where(group => RtSettingsSchema.SettingGroups.Contains(group.Name))
                .SelectMany(group => ((JObject)group.Value).Properties().Select(p => $"{group.Name}.{p.Name}"));

        [Test]
        public void EverySettingOfACompleteExportIsMappedOrNamedAsHavingNoCounterpart()
        {
            var report = RtSettingsImport.Parse(CurrentExportJson).Report;

            foreach (string path in PlainSettings(CurrentExportJson))
            {
                var entry = Entry(report, path);
                if (MappedSettings.Contains(path))
                {
                    Assert.That(entry.Outcome, Is.EqualTo(ImportOutcome.Applied).Or.EqualTo(ImportOutcome.Converted), path);
                    Assert.That(RtSettingsSchema.Ignored.ContainsKey(path), Is.False, path);
                }
                else
                {
                    Assert.That(RtSettingsSchema.Ignored.ContainsKey(path), Is.True, $"{path} is on neither list");
                    Assert.That(entry.Outcome, Is.EqualTo(ImportOutcome.Ignored), path);
                }
                Assert.That(RtSettingsSchema.NameOf(path), Is.Not.EqualTo(path), $"{path} has no name a player reads");
            }

            Assert.That(report.Entries.Where(e => e.Reason == IgnoreReason.Unknown), Is.Empty);
            Assert.That(report.Count(ImportOutcome.Invalid) + report.Count(ImportOutcome.Missing), Is.EqualTo(0));
            Assert.That(report.Entries.Where(e => e.Path.StartsWith("skin.", StringComparison.Ordinal)).Select(e => RtSettingsSchema.NameOf(e.Path)),
                Has.None.StartsWith("skin."), "every custom color has a name a player reads");
        }

        [Test]
        public void TheCurrentLayoutSetsWhatItNames()
        {
            var report = Apply(RtSettingsImport.Parse(CurrentExportJson));

            Assert.That((skins.AudioOffset.Value, skins.VisualOffset.Value, skins.ReleaseOffsetMs.Value), Is.EqualTo((-18, 12, 35)));
            Assert.That((skins.ApproachTimeMs.Value, skins.ApproachStartScale.Value), Is.EqualTo((850, 4f)));
            Assert.That(skins.ApproachEasing.Value, Is.EqualTo(ApproachEasing.ExpoOut));
            Assert.That((skins.NoteFadeInMs.Value, skins.NoteFadeOutMs.Value, skins.TypingFadeMs.Value), Is.EqualTo((200, 100, 400)));
            Assert.That((skins.MixedApproach.Value, skins.HiddenApproach.Value, skins.HiddenFadePoint.Value, skins.HidePerfectJudgments.Value),
                Is.EqualTo((true, true, 0.5f, true)));
            Assert.That(skins.ShowCapsLockIndicator.Value, Is.True);
            Assert.That(skins.CurrentSkin.Value.Keyboard.UrBarScale, Is.EqualTo(1.5f));
            Assert.That(mods.IsModActive(OdOverrideMod.Id), Is.False, "the game no longer saves its custom OD switch");
            Assert.That(mods.SetOd(7.0), Is.EqualTo(7.0));
            Assert.That(audio.PreservePitch.Value, Is.False);
            Assert.That(skins.Accent.Source.Value, Is.EqualTo(OpenRT.UI.Kit.AccentSource.Custom));
            Assert.That(skins.Accent.Own.Value, Is.EqualTo("#22AA66"));
            Assert.That(Entry(report, "layouts.customLayouts.custom_made").Detail.Note, Is.EqualTo(ImportNote.NumberrowDropped));
        }

        [Test]
        public void TheNewerPlaceOfASettingWinsOverTheOlderOne()
        {
            var plan = Parse(("timing.audioOffset", 40), ("ui.urBarScale", 1.25), ("visual.hiddenFadePoint", 0.9));

            Assert.That(plan.AudioOffsetMs, Is.EqualTo(40));
            Assert.That(plan.UrBarScale, Is.EqualTo(1.25f));
            Assert.That(plan.HiddenFadePoint, Is.EqualTo(0.9f));
            foreach (string older in new[] { "game.audioOffset", "keyboard.urBarScale", "game.hiddenFadePoint" })
            {
                Assert.That(Entry(plan.Report, older).Outcome, Is.EqualTo(ImportOutcome.Ignored), older);
                Assert.That(Entry(plan.Report, older).Detail.Note, Is.EqualTo(ImportNote.NewerUsed), older);
            }
        }

        [Test]
        public void TheReleaseOffsetEndsAtFiftyInItsNewerPlace()
        {
            var older = Parse(("game.releaseOffset", 80));
            var newer = Parse(("game.releaseOffset", null), ("timing.releaseOffset", 80));

            Assert.That(older.ReleaseOffsetMs, Is.EqualTo(80));
            Assert.That(newer.ReleaseOffsetMs, Is.Null);
            Assert.That(Entry(newer.Report, "timing.releaseOffset").Outcome, Is.EqualTo(ImportOutcome.Invalid));
        }

        [Test]
        public void PreservePitchIsImportedFromCurrentAndLegacyPlaces()
        {
            // Legacy game.preservePitch is applied when mods.preservePitch is absent.
            var legacy = Parse(("game.preservePitch", false));
            Assert.That(legacy.PreservePitch, Is.False);
            Assert.That(Entry(legacy.Report, "game.preservePitch").Outcome, Is.EqualTo(ImportOutcome.Applied));
            Apply(legacy);
            Assert.That(audio.PreservePitch.Value, Is.False);

            // Current mods.preservePitch wins when both are present.
            var both = Parse(("game.preservePitch", false), ("mods.preservePitch", true));
            Assert.That(both.PreservePitch, Is.True);
            Assert.That(Entry(both.Report, "mods.preservePitch").Outcome, Is.EqualTo(ImportOutcome.Applied));
            Assert.That(Entry(both.Report, "game.preservePitch").Outcome, Is.EqualTo(ImportOutcome.Ignored));
            Assert.That(Entry(both.Report, "game.preservePitch").Detail.Note, Is.EqualTo(ImportNote.NewerUsed));
            Apply(both);
            Assert.That(audio.PreservePitch.Value, Is.True);

            // Non-boolean value is rejected as invalid and leaves the setting untouched.
            var invalid = Parse(("game.preservePitch", null), ("mods.preservePitch", "yes"));
            Assert.That(invalid.PreservePitch, Is.Null);
            Assert.That(Entry(invalid.Report, "mods.preservePitch").Outcome, Is.EqualTo(ImportOutcome.Invalid));
        }

        [Test]
        public void TheGamesStandardAccentLeavesThePlayersAccent()
        {
            var plan = Parse(("ui.theme", null), ("ui.themeAccent", "#6366f1"));
            Apply(plan);

            Assert.That(plan.AccentColour, Is.Null);
            Assert.That(skins.Accent.Source.Value, Is.EqualTo(OpenRT.UI.Kit.AccentSource.Preset));
            Assert.That(Entry(plan.Report, "ui.themeAccent").Outcome, Is.EqualTo(ImportOutcome.Ignored));
        }

        [Test]
        public void AnOlderThemeNameGivesItsAccent()
        {
            var named = Parse(("ui.theme", "sunset"));
            var standard = Parse(("ui.theme", "default"));
            var both = Parse(("ui.theme", "sunset"), ("ui.themeAccent", "#123456"));

            Assert.That(named.AccentColour, Is.EqualTo("#F97316"));
            Assert.That(Entry(named.Report, "ui.theme").Outcome, Is.EqualTo(ImportOutcome.Converted));
            Assert.That(standard.AccentColour, Is.Null);
            Assert.That(both.AccentColour, Is.EqualTo("#123456"));
            Assert.That(Entry(both.Report, "ui.theme").Outcome, Is.EqualTo(ImportOutcome.Ignored));
        }

        [Test]
        public void NoReasonInTheReportUsesTheFilesOwnWords()
        {
            var report = Parse(
                ("audio.masterVolume", "loud"), ("visual.shapeType", "blob"), ("skin.customColors.keyColor", 5),
                ("keyboard.rowOffsets", 4), ("mystery.thing", 1), ("ui.scale", 1.25)).Report;

            foreach (var entry in report.Entries)
            {
                foreach (string technical in new[] { "ERR_", "expected", "integer", "object", "array", "string", "the game", "web app", "pitches" })
                    Assert.That(OpenRT.UI.Screens.ImportWords.Detail(entry.Detail), Does.Not.Contain(technical), entry.Path);
            }
        }

        [TestCase("keyBorderThickness", 40, 10)]
        [TestCase("keyLabelSize", 4, 10)]
        [TestCase("keyLabelSize", 90, 50)]
        [TestCase("approachCircleThickness", 0.5, 1)]
        [TestCase("holdNoteOpacity", 3, 1)]
        public void ACustomSkinNumberOpenRtCannotDrawIsMovedIntoItsRange(string key, double given, double used)
        {
            var plan = Parse(($"skin.customColors.{key}", given));
            var entry = Entry(plan.Report, $"skin.customColors.{key}");

            Assert.That(plan.NewSkin!.Document["colors"]![key]!.Value<double>(), Is.EqualTo(used));
            Assert.That(entry.Outcome, Is.EqualTo(ImportOutcome.Converted));
            Assert.That(entry.Detail.Note, Is.EqualTo(ImportNote.RangeLimited));
        }

        // ---- note colouring ---------------------------------------------------------------------------------------

        [Test]
        public void SnapColouringSettingsAreApplied()
        {
            var plan = Parse();
            Apply(plan);

            Assert.That(skins.SnapColoringEnabled.Value, Is.True);
            Assert.That(skins.SnapMode.Value, Is.EqualTo(RelativeSnapMode.Global));
            Assert.That(skins.HoldSnapColoring.Value, Is.False);
            Assert.That(skins.SnapColours.Value, Has.Count.EqualTo(8));
            Assert.That(skins.SnapColours.Value["1"], Is.EqualTo("#FF0000"));
            Assert.That(skins.SnapColours.Value["12"], Is.EqualTo("#808080"));
            Assert.That(skins.SnapColours.Value.Keys, Does.Not.Contain("holdContinuous"));
            Assert.That(skins.CurrentNoteColouring().Snap, Is.True);
        }

        [Test]
        public void SimultaneousNoteSettingsAreApplied()
        {
            Apply(Parse());

            Assert.That(skins.SimultaneousNotes.Value, Is.True);
            Assert.That(skins.IgnoreSimultaneousHolds.Value, Is.True);
            Assert.That(skins.SimultaneousNoteColour.Value, Is.EqualTo("#C86432CC"));
        }

        [Test]
        public void NoteColouringAppliesWhateverTheSkinType()
        {
            var plan = Parse(("skin.activeSkinType", "default"));
            Apply(plan);

            Assert.That(skins.SnapColoringEnabled.Value, Is.True);
            Assert.That(skins.SimultaneousNotes.Value, Is.True);
            Assert.That(Entry(plan.Report, "skin.customColors.snapColoringEnabled").Outcome, Is.EqualTo(ImportOutcome.Applied));
        }

        [Test]
        public void AnUnknownSnapModeReadsAsGlobalAndSaysSo()
        {
            var plan = Parse(("skin.customColors.snapColors.relativeSnapMode", "sideways"));

            Assert.That(plan.SnapMode, Is.EqualTo(RelativeSnapMode.Global));
            var entry = Entry(plan.Report, "skin.customColors.snapColors.relativeSnapMode");
            Assert.That(entry.Outcome, Is.EqualTo(ImportOutcome.Converted));
            Assert.That((entry.Detail.Note, entry.Detail.To), Is.EqualTo((ImportNote.MethodSubstituted, "global")));
        }

        [Test]
        public void ASnapTableReplacesThePlayersWholeSoAMissingDivisorDrawsWhite()
        {
            var table = new JObject { ["1"] = "#112233" };
            var plan = Parse(("skin.customColors.snapColors", table));
            Apply(plan);
            Assert.That(skins.SnapColours.Value, Is.EqualTo(new System.Collections.Generic.Dictionary<string, string> { ["1"] = "#112233" }));
            Assert.That(skins.CurrentNoteColouring().Palette.ColourFor(2), Is.EqualTo(OpenRT.Framework.Graphics.Colour4.White));
        }

        // ---- skins ------------------------------------------------------------------------------------------------

        [Test]
        public void ACustomSkinIsWrittenToTheSkinsFolderAndSelected()
        {
            var plan = Parse();
            var report = Apply(plan);

            string file = Path.Combine(skinsDir, RtSettingsImport.CustomSkinName, "skin.json");
            Assert.That(File.Exists(file), Is.True);
            Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo("Imported custom skin"));
            Assert.That(skins.AvailableSkinNames, Does.Contain("Imported custom skin"));
            Assert.That(skins.FolderSkins.Any(s => s.Folder == Path.Combine(skinsDir, RtSettingsImport.CustomSkinName)), Is.True);
            Assert.That(Entry(report, "skin.activeSkinType").Outcome, Is.EqualTo(ImportOutcome.Converted));
            Assert.That(File.ReadAllText(file), Does.Not.Contain("Accent"), "only the keys the game reads are written");

            var colours = skins.CurrentSkin.Value.Colors;
            Assert.That(colours.UsesCustomColours, Is.True);
            var normal = NoteColours.CustomKey(colours, pressed: false)!.Value;
            var pressed = NoteColours.CustomKey(colours, pressed: true)!.Value;
            Assert.That(normal.Fill, Is.EqualTo(new OpenRT.Framework.Graphics.Colour4((byte)10, (byte)20, (byte)30)));
            Assert.That(normal.Border, Is.EqualTo(new OpenRT.Framework.Graphics.Colour4((byte)40, (byte)50, (byte)60, (byte)128)));
            Assert.That(normal.BorderWidth, Is.EqualTo(4f));
            Assert.That(normal.LabelSize, Is.EqualTo(20f));
            Assert.That(pressed.Fill, Is.EqualTo(OpenRT.Framework.Graphics.Colour4.FromHex("#FF8800")));
            Assert.That(colours.KeyLabelEnabled, Is.False);
            Assert.That(colours.ApproachCircleThickness, Is.EqualTo(3f));
            Assert.That(colours.HoldNoteOpacity, Is.EqualTo(0.5f));
            Assert.That(NoteColours.SkinApproach(colours, "q"), Is.EqualTo(new OpenRT.Framework.Graphics.Colour4((byte)255, (byte)0, (byte)0)));
            Assert.That(NoteColours.SkinHold(colours, "q", active: false), Is.EqualTo(new OpenRT.Framework.Graphics.Colour4((byte)0, (byte)255, (byte)0)));
            Assert.That(NoteColours.SkinHold(colours, "q", active: true), Is.EqualTo(new OpenRT.Framework.Graphics.Colour4((byte)0, (byte)100, (byte)0)));
            Assert.That(skins.CurrentSkin.Value.Keyboard.RowOffsets, Is.EqualTo(new[] { 1.5f, 2.25f, 2.75f }));
        }

        [Test]
        public void TheCustomSkinSurvivesARestart()
        {
            Apply(Parse());

            var reopened = new SkinManager(skinsDir);

            Assert.That(reopened.AvailableSkinNames, Does.Contain("Imported custom skin"));
            reopened.SelectSkin("Imported custom skin");
            Assert.That(reopened.CurrentSkin.Value.Colors.UsesCustomColours, Is.True);
            Assert.That(reopened.CurrentSkin.Value.Keyboard.UrBarScale, Is.EqualTo(0.5f));
        }

        [Test]
        public void ImportingAgainReplacesTheImportedSkin()
        {
            Apply(Parse());
            Apply(Parse(("skin.customColors.keyBorderThickness", 9)));

            Assert.That(skins.AvailableSkinNames.Count(n => n == "Imported custom skin"), Is.EqualTo(1));
            Assert.That(skins.CurrentSkin.Value.Colors.KeyBorderThickness, Is.EqualTo(9f));
        }

        [Test]
        public void KeysACustomSkinLeavesOutTakeTheGamesDefaults()
        {
            var plan = Parse(("skin.customColors", new JObject { ["keyColor"] = "#abcdef" }));
            var colours = plan.NewSkin!.Document["colors"]!;

            Assert.That(colours["keyColor"]!.Value<string>(), Is.EqualTo("#ABCDEF"));
            Assert.That(colours["keyPressedColor"]!.Value<string>(), Is.EqualTo("#3B82F6"));
            Assert.That(colours["keyLabelSize"]!.Value<int>(), Is.EqualTo(28));
            Assert.That(colours["holdNoteColor"]!.Value<string>(), Is.EqualTo("#FFFFFF"));
            Assert.That(colours["holdNoteActiveColor"]!.Value<string>(), Is.EqualTo("#94BDFF"));
            Assert.That(colours["holdNoteOpacity"]!.Value<double>(), Is.EqualTo(0.5));
        }

        [Test]
        public void TheGamesDefaultSkinBecomesASkinBuiltFromItsKeyColours()
        {
            var plan = Parse(("skin.activeSkinType", "default"));
            var report = Apply(plan);

            Assert.That(plan.NewSkin!.Name, Is.EqualTo("Imported default skin"));
            Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo("Imported default skin"));
            var colours = skins.CurrentSkin.Value.Colors;
            Assert.That(NoteColours.CustomKey(colours, pressed: false)!.Value.Fill, Is.EqualTo(OpenRT.Framework.Graphics.Colour4.FromHex("#2A2A3E")));
            Assert.That(NoteColours.CustomKey(colours, pressed: true)!.Value.Fill, Is.EqualTo(OpenRT.Framework.Graphics.Colour4.FromHex("#6366F1")));
            Assert.That(NoteColours.CustomKey(colours, pressed: false)!.Value.LabelSize, Is.EqualTo(18f));
            Assert.That(colours.KeyLabelEnabled, Is.True);
            var entry = Entry(report, "skin.activeSkinType");
            Assert.That(entry.Outcome, Is.EqualTo(ImportOutcome.Converted));
            Assert.That(entry.Detail.Note, Is.EqualTo(ImportNote.DefaultSkinRebuilt));
            Assert.That(Entry(report, "skin.customColors.keyColor").Outcome, Is.EqualTo(ImportOutcome.Ignored), "a default skin does not read the custom colours");
        }

        [Test]
        public void AnInstalledSkinFileIsSelectedByName()
        {
            var plan = Parse(("skin.activeSkinType", "rts"), ("skin.activeSkinName", "classic"));
            var report = Apply(plan);

            Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo("Classic"));
            Assert.That(Entry(report, "skin.activeSkinName").Outcome, Is.EqualTo(ImportOutcome.Applied));
            Assert.That(Directory.GetDirectories(skinsDir), Is.Empty, "nothing is written for an installed skin");
        }

        [Test]
        public void ASkinFileThatIsNotInstalledIsReportedMissingAndTheSkinStays()
        {
            string before = skins.CurrentSkin.Value.Name;
            var plan = Parse(("skin.activeSkinType", "rts"), ("skin.activeSkinName", "Some Uploaded Skin"));
            var report = Apply(plan);

            Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo(before));
            Assert.That(Entry(plan.Report, "skin.activeSkinName").Outcome, Is.EqualTo(ImportOutcome.Applied), "the plan alone cannot know");
            Assert.That(Entry(report, "skin.activeSkinName").Outcome, Is.EqualTo(ImportOutcome.Missing));
            Assert.That(Entry(report, "skin.activeSkinName").Detail,
                Is.EqualTo(new ImportDetail(ImportNote.SkinUninstalled) { Value = "Some Uploaded Skin" }));
            Assert.That(Entry(report, "skin.activeSkinType").Outcome, Is.EqualTo(ImportOutcome.Missing));
            Assert.That(skins.SnapColoringEnabled.Value, Is.True, "the other settings still apply");
        }

        [Test]
        public void ASkinFolderThatCannotBeWrittenIsReportedFailed()
        {
            File.WriteAllText(Path.Combine(skinsDir, RtSettingsImport.CustomSkinName), "a file where the folder should go");
            string before = skins.CurrentSkin.Value.Name;

            var report = Apply(Parse());

            var entry = Entry(report, "skin.activeSkinType");
            Assert.That(entry.Outcome, Is.EqualTo(ImportOutcome.Failed));
            Assert.That(entry.Detail, Is.EqualTo(new ImportDetail(ImportNote.SkinUnsaved)), "the code and the system's message go to the log");
            Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo(before));
            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(420), "the rest of the import still applies");
        }

        [Test]
        public void TheSkinsNameDoesNotComeFromTheExport()
        {
            var plan = Parse(("skin.activeSkinName", "Somebody's Skin"));
            Assert.That(plan.NewSkin!.Name, Is.EqualTo("Imported custom skin"));
            Assert.That(Entry(plan.Report, "skin.activeSkinName").Reason, Is.EqualTo(IgnoreReason.NoEffectInGame));
        }

        [Test]
        public void SettingsTheExportLeavesOutAreLeftAlone()
        {
            skins.ApproachTimeMs.Value = 777;
            skins.KeySize.Value = 1.5f;
            audio.MasterVolume.Value = 33;

            var plan = RtSettingsImport.Parse("""{ "game": { "hiddenApproach": true } }""");
            Apply(plan);

            Assert.That(skins.HiddenApproach.Value, Is.True);
            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(777));
            Assert.That(skins.KeySize.Value, Is.EqualTo(1.5f));
            Assert.That(audio.MasterVolume.Value, Is.EqualTo(33.0));
            Assert.That(plan.NewSkin, Is.Null);
            Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo("OpenRT"));
        }

        [Test]
        public void SettingsTheSelectedSkinCarriesStayWhenTheImportDropsThem()
        {
            // Selecting the imported skin resets keyboard and look settings to the skin's values; the ones the import
            // drops (an unsupported layout, an out-of-range size) must still keep the player's own.
            skins.Layout.Value = "custom_test";
            skins.KeySize.Value = 1.5f;

            var plan = Parse(("keyboard.layout", "colemak"), ("keyboard.size", 2.5));
            Assert.That(plan.NewSkin, Is.Not.Null, "the invented export selects a custom skin");
            Apply(plan);

            Assert.That(skins.Layout.Value, Is.EqualTo("custom_test"));
            Assert.That(skins.KeySize.Value, Is.EqualTo(1.5f));
        }

        [Test]
        public void ParsingChangesNothing()
        {
            skins.ApproachTimeMs.Value = 777;
            Parse();
            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(777));
            Assert.That(Directory.GetDirectories(skinsDir), Is.Empty);
        }

        // ---- typing box ---------------------------------------------------------------------------------------------

        private static string TypingPath(string key) => $"skin.customColors.{key}";

        [Test]
        public void TheTenTypingKeysBecomeTheImportedSkinsTypingLook()
        {
            var plan = Parse();
            var report = Apply(plan);

            var colours = skins.CurrentSkin.Value.Colors;
            Assert.That(colours.TypingTextSize, Is.EqualTo(60f));
            Assert.That(colours.TypingPadding, Is.EqualTo(30f));
            Assert.That(OpenRT.Framework.Graphics.Colour4.FromObject(colours.TypingBackgroundColor, OpenRT.Framework.Graphics.Colour4.White),
                Is.EqualTo(new OpenRT.Framework.Graphics.Colour4((byte)17, (byte)34, (byte)51, (byte)230)));
            Assert.That(OpenRT.Framework.Graphics.Colour4.FromObject(colours.TypingBorderColor, OpenRT.Framework.Graphics.Colour4.White), Is.EqualTo(OpenRT.Framework.Graphics.Colour4.FromHex("#FF8800")));
            Assert.That(OpenRT.Framework.Graphics.Colour4.FromObject(colours.CorrectCharColor, OpenRT.Framework.Graphics.Colour4.Black), Is.EqualTo(new OpenRT.Framework.Graphics.Colour4((byte)10, (byte)200, (byte)120)));
            Assert.That(OpenRT.Framework.Graphics.Colour4.FromObject(colours.IncorrectCharColor, OpenRT.Framework.Graphics.Colour4.White), Is.EqualTo(OpenRT.Framework.Graphics.Colour4.FromHex("#F43F5E")));
            Assert.That(OpenRT.Framework.Graphics.Colour4.FromObject(colours.TypingCurrentCharColor, OpenRT.Framework.Graphics.Colour4.Black), Is.EqualTo(new OpenRT.Framework.Graphics.Colour4((byte)200, (byte)100, (byte)50)));
            Assert.That(OpenRT.Framework.Graphics.Colour4.FromObject(colours.TypingPendingCharColor, OpenRT.Framework.Graphics.Colour4.Black), Is.EqualTo(OpenRT.Framework.Graphics.Colour4.FromHex("#9CA3AF")));
            Assert.That(OpenRT.Framework.Graphics.Colour4.FromObject(colours.TypingTimeBarColor, OpenRT.Framework.Graphics.Colour4.Black), Is.EqualTo(new OpenRT.Framework.Graphics.Colour4((byte)40, (byte)90, (byte)200)));
            Assert.That(OpenRT.Framework.Graphics.Colour4.FromObject(colours.TypingTimeBarTrackColor, OpenRT.Framework.Graphics.Colour4.Black).A, Is.EqualTo(64 / 255f).Within(0.001f));
            foreach (string key in TypingSkinKeys.GameKeys)
                Assert.That(Entry(report, TypingPath(key)).Outcome, Is.EqualTo(ImportOutcome.Applied), key);
        }

        [Test]
        public void ImportedTypingKeysLeaveTheOpenRtOnlyGlowUnset()
        {
            Apply(Parse());

            Assert.That(skins.CurrentSkin.Value.Colors.TypingGlowColor, Is.Null);
        }

        [Test]
        public void TheTypingKeysSurviveARestart()
        {
            Apply(Parse());

            var reopened = new SkinManager(skinsDir);
            reopened.SelectSkin(RtSettingsImport.CustomSkinName);

            var colours = reopened.CurrentSkin.Value.Colors;
            Assert.That(colours.TypingTextSize, Is.EqualTo(60f));
            Assert.That(colours.TypingPadding, Is.EqualTo(30f));
            Assert.That(OpenRT.Framework.Graphics.Colour4.FromObject(colours.TypingBackgroundColor, OpenRT.Framework.Graphics.Colour4.White).A, Is.EqualTo(230 / 255f).Within(0.001f));
        }

        [Test]
        public void TheDefaultSkinTypeCarriesTheTypingKeysToo()
        {
            var plan = Parse(("skin.activeSkinType", "default"));
            Apply(plan);

            Assert.That(plan.NewSkin!.Document["colors"]![TypingSkinKeys.TextSize]!.Value<int>(), Is.EqualTo(60));
            Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo(RtSettingsImport.DefaultSkinName));
            Assert.That(skins.CurrentSkin.Value.Colors.TypingPadding, Is.EqualTo(30f));
        }

        [Test]
        public void WithoutASkinToWriteTheTypingKeysAreHeldByTheCurrentSkin()
        {
            var plan = Parse(("skin.activeSkinType", "rts"), ("skin.activeSkinName", "Classic"));
            var report = Apply(plan);

            Assert.That(plan.NewSkin, Is.Null);
            Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo("Classic"));
            Assert.That(skins.CurrentSkin.Value.Colors.TypingTextSize, Is.EqualTo(60f));
            Assert.That(Entry(report, TypingPath(TypingSkinKeys.TextSize)).Detail.Note, Is.EqualTo(ImportNote.SessionOnly));
        }

        [Test]
        public void KeysTheExportLeavesOutStayUnset()
        {
            var plan = Parse(("skin.customColors", new JObject { ["keyColor"] = "#abcdef" }));
            Apply(plan);

            Assert.That(plan.TypingLook.HasValues, Is.False);
            var colours = skins.CurrentSkin.Value.Colors;
            Assert.That(colours.TypingTextSize, Is.Null);
            Assert.That(colours.TypingBackgroundColor, Is.Null);
            Assert.That(File.ReadAllText(Path.Combine(skinsDir, RtSettingsImport.CustomSkinName, "skin.json")), Does.Not.Contain("typing"));
        }

        [TestCase(500, 120)]
        [TestCase(5, 12)]
        [TestCase(40.4, 40)]
        public void ATypingTextSizeIsKeptAsWholePixelsInsideOpenRtsRange(double given, double kept)
        {
            var plan = Parse((TypingPath(TypingSkinKeys.TextSize), given));

            Assert.That(plan.TypingLook[TypingSkinKeys.TextSize]!.Value<double>(), Is.EqualTo(kept));
            var entry = Entry(plan.Report, TypingPath(TypingSkinKeys.TextSize));
            Assert.That(entry.Outcome, Is.EqualTo(ImportOutcome.Converted));
            Assert.That(entry.Detail.Note, Is.EqualTo(ImportNote.PixelsLimited));
        }

        [Test]
        public void AZeroPaddingIsKeptAndANegativeOneIsRaisedToIt()
        {
            Assert.That(Parse((TypingPath(TypingSkinKeys.Padding), 0)).TypingLook[TypingSkinKeys.Padding]!.Value<double>(), Is.EqualTo(0));
            var plan = Parse((TypingPath(TypingSkinKeys.Padding), -8));
            Assert.That(plan.TypingLook[TypingSkinKeys.Padding]!.Value<double>(), Is.EqualTo(0));
            Assert.That(Entry(plan.Report, TypingPath(TypingSkinKeys.Padding)).Outcome, Is.EqualTo(ImportOutcome.Converted));
        }

        [TestCase(TypingSkinKeys.TextSize, "big")]
        [TestCase(TypingSkinKeys.Padding, true)]
        [TestCase(TypingSkinKeys.BackgroundColor, 12)]
        [TestCase(TypingSkinKeys.BorderColor, "orange")]
        [TestCase(TypingSkinKeys.CorrectCharColor, "#12")]
        public void ATypingKeyOfTheWrongTypeIsInvalidAndDropped(string key, object value)
        {
            var plan = Parse((TypingPath(key), value));

            Assert.That(Entry(plan.Report, TypingPath(key)).Outcome, Is.EqualTo(ImportOutcome.Invalid));
            Assert.That(plan.TypingLook.ContainsKey(key), Is.False);
        }

        [Test]
        public void AClampedSizeHeldByTheCurrentSkinSaysSoAndKeepsItsConversionNote()
        {
            var plan = Parse(("skin.activeSkinType", "rts"), ("skin.activeSkinName", "Classic"), (TypingPath(TypingSkinKeys.TextSize), 500));
            var report = Apply(plan);

            var entry = Entry(report, TypingPath(TypingSkinKeys.TextSize));
            Assert.That(entry.Outcome, Is.EqualTo(ImportOutcome.Converted));
            Assert.That(entry.Detail.Note, Is.EqualTo(ImportNote.SessionOnly));
            var change = entry.Detail.Also!;
            Assert.That((change.Note, change.From, change.To), Is.EqualTo((ImportNote.PixelsLimited, "500", "120")));
            Assert.That(skins.CurrentSkin.Value.Colors.TypingTextSize, Is.EqualTo(120f));
        }

        [Test]
        public void TheTypingKeysSurviveAnImportExportImportRoundTrip()
        {
            var first = Parse();
            Apply(first);
            var skin = skins.CurrentSkin.Value;
            var document = new JObject { ["name"] = skin.Name };
            SkinFile.Patch(document, skin);

            var exported = (JObject)SkinFile.ExportDocument(document, skin, Array.Empty<string>())["colors"]!;
            var typingOnly = new JObject();
            foreach (string key in TypingSkinKeys.GameKeys) typingOnly[key] = exported[key];
            var second = Parse(("skin.customColors", typingOnly));

            Assert.That(first.TypingLook.Count, Is.EqualTo(TypingSkinKeys.GameKeys.Count));
            Assert.That(JToken.DeepEquals(first.TypingLook, second.TypingLook), Is.True, second.TypingLook.ToString());
        }

        [Test]
        public void EveryKeyAtTheGamesStoredDefaultIsLeftToTheTheme()
        {
            // The values the game's settings hold until a player changes them, in the shapes it writes them.
            var plan = Parse(
                (TypingPath(TypingSkinKeys.TextSize), 54),
                (TypingPath(TypingSkinKeys.Padding), 36),
                (TypingPath(TypingSkinKeys.BackgroundColor), new JObject { ["r"] = 23, ["g"] = 23, ["b"] = 38, ["a"] = 0.95 }),
                (TypingPath(TypingSkinKeys.BorderColor), new JObject { ["r"] = 59, ["g"] = 130, ["b"] = 246, ["a"] = 0.5 }),
                (TypingPath(TypingSkinKeys.CorrectCharColor), new JObject { ["r"] = 52, ["g"] = 211, ["b"] = 153, ["a"] = 1 }),
                (TypingPath(TypingSkinKeys.IncorrectCharColor), new JObject { ["r"] = 251, ["g"] = 113, ["b"] = 133, ["a"] = 1 }),
                (TypingPath(TypingSkinKeys.CurrentCharColor), new JObject { ["r"] = 251, ["g"] = 191, ["b"] = 36, ["a"] = 1 }),
                (TypingPath(TypingSkinKeys.PendingCharColor), new JObject { ["r"] = 148, ["g"] = 163, ["b"] = 184, ["a"] = 1 }),
                (TypingPath(TypingSkinKeys.TimeBarColor), new JObject { ["r"] = 59, ["g"] = 130, ["b"] = 246, ["a"] = 1 }),
                (TypingPath(TypingSkinKeys.TimeBarTrackColor), new JObject { ["r"] = 255, ["g"] = 255, ["b"] = 255, ["a"] = 0.15 }));
            Apply(plan);

            Assert.That(plan.TypingLook.HasValues, Is.False);
            foreach (string key in TypingSkinKeys.GameKeys)
            {
                var entry = Entry(plan.Report, TypingPath(key));
                Assert.That(entry.Outcome, Is.EqualTo(ImportOutcome.Ignored), key);
                Assert.That(entry.Reason, Is.EqualTo(IgnoreReason.NoEffectInGame), key);
                Assert.That(entry.Detail.Note, Is.EqualTo(ImportNote.DefaultTypebox), key);
            }
            var colours = skins.CurrentSkin.Value.Colors;
            Assert.That(colours.TypingTextSize, Is.Null);
            Assert.That(colours.TypingBackgroundColor, Is.Null);
            Assert.That(colours.TypingTimeBarTrackColor, Is.Null);
        }

        [Test]
        public void AKeyJustOffTheGamesDefaultIsStillImported()
        {
            var plan = Parse(
                (TypingPath(TypingSkinKeys.TextSize), 55),
                (TypingPath(TypingSkinKeys.TimeBarColor), new JObject { ["r"] = 59, ["g"] = 130, ["b"] = 246, ["a"] = 0.9 }));

            Assert.That(plan.TypingLook[TypingSkinKeys.TextSize]!.Value<double>(), Is.EqualTo(55));
            Assert.That(plan.TypingLook[TypingSkinKeys.TimeBarColor]!.Value<string>(), Is.EqualTo("#3B82F6E6"));
        }

        [Test]
        public void TheCapsLockIndicatorIsImported()
        {
            var plan = Parse();
            Assert.That(plan.ShowCapsLockIndicator, Is.True);
            Assert.That(Entry(plan.Report, "game.showCapsLockIndicator").Outcome, Is.EqualTo(ImportOutcome.Applied));

            Apply(plan);
            Assert.That(skins.ShowCapsLockIndicator.Value, Is.True);

            Apply(Parse(("game.showCapsLockIndicator", false)));
            Assert.That(skins.ShowCapsLockIndicator.Value, Is.False);
        }

        [Test]
        public void AnExportWithoutTheCapsLockIndicatorLeavesTheSettingAlone()
        {
            skins.ShowCapsLockIndicator.Value = true;

            Apply(Parse(("game.showCapsLockIndicator", null)));

            Assert.That(skins.ShowCapsLockIndicator.Value, Is.True);
        }

        // ---------------------------------------------------------------- the free typing key

        [Test]
        public void TheFreeTypingKeyIsImportedFromTheKeybinds()
        {
            var plan = Parse();
            Assert.That(plan.FreeTypingKey, Is.EqualTo(Key.Enter));
            Assert.That(Entry(plan.Report, "keybinds.freeTyping").Outcome, Is.EqualTo(ImportOutcome.Applied));

            Apply(plan);
            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(Key.Enter));

            Apply(Parse(("keybinds.freeTyping", "F2")));
            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(Key.F2));
        }

        [Test]
        public void AFreeTypingKeyThePlayUsesIsSkippedAndTheSettingStaysNone()
        {
            foreach (string used in new[] { "a", "A", ";", "/", "Escape", "`", "~", "F11", "F12" })
            {
                var plan = Parse(("keybinds.freeTyping", used));
                var entry = Entry(plan.Report, "keybinds.freeTyping");

                Assert.That(plan.FreeTypingKey, Is.Null, used);
                Assert.That(entry.Outcome, Is.EqualTo(ImportOutcome.Ignored), used);
                Assert.That(entry.Reason, Is.EqualTo(IgnoreReason.NotSupportedYet), used);
                Assert.That(entry.Detail, Is.Not.EqualTo(ImportDetail.None), used);

                Apply(plan);
                Assert.That(skins.FreeTypingKey.Value, Is.Null, used);
            }
        }

        [Test]
        public void AFreeTypingKeyThatErasesTextIsSkippedToo()
        {
            var plan = Parse(("keybinds.freeTyping", "Backspace"));

            Assert.That(plan.FreeTypingKey, Is.Null);
            Assert.That(Entry(plan.Report, "keybinds.freeTyping").Detail.Note, Is.EqualTo(ImportNote.TypingkeyErasing));
        }

        [TestCase("Shift")]
        [TestCase("Dead")]
        [TestCase("!")]
        [TestCase("F99")]
        [TestCase("")]
        public void AFreeTypingKeyOpenRTCannotMapIsSkippedAndReported(string name)
        {
            skins.FreeTypingKey.Value = Key.F4;

            var plan = Parse(("keybinds.freeTyping", name));
            var entry = Entry(plan.Report, "keybinds.freeTyping");

            Assert.That(plan.FreeTypingKey, Is.Null);
            Assert.That(entry.Outcome, Is.EqualTo(ImportOutcome.Ignored));
            Assert.That(entry.Reason, Is.EqualTo(IgnoreReason.NotSupportedYet));

            Apply(plan);
            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(Key.F4), "a key that cannot be mapped leaves the player's own binding");
        }

        [Test]
        public void AFreeTypingKeyThatIsNotATextIsInvalid()
        {
            var plan = Parse(("keybinds.freeTyping", 5));

            Assert.That(plan.FreeTypingKey, Is.Null);
            Assert.That(Entry(plan.Report, "keybinds.freeTyping").Outcome, Is.EqualTo(ImportOutcome.Invalid));
        }

        [Test]
        public void AnExportWithoutAFreeTypingKeyLeavesTheSettingAlone()
        {
            skins.FreeTypingKey.Value = Key.F4;

            Apply(Parse(("keybinds.freeTyping", null)));

            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(Key.F4));
        }

        [Test]
        public void TheOtherKeybindsAreStillSkippedWithTheirReasons()
        {
            var report = Parse().Report;

            Assert.That(Entry(report, "keybinds.retry").Reason, Is.EqualTo(IgnoreReason.NotSupportedYet));
            Assert.That(Entry(report, "keybinds.escape").Reason, Is.EqualTo(IgnoreReason.NotSupportedYet));
            Assert.That(Entry(Parse(("keybinds.mystery", "x")).Report, "keybinds.mystery").Reason, Is.EqualTo(IgnoreReason.Unknown));
        }
    }
}
