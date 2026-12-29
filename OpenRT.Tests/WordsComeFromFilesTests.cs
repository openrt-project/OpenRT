using System.Text.RegularExpressions;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Tests.Localization;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// The screens drawn with accented words in place of the English ones (<see cref="AccentedTexts"/>): a plain letter in a
    /// drawn text did not come from the text files. Pictures cannot show such a word, since it reads the same.
    /// </summary>
    [TestFixture]
    public class WordsComeFromFilesTests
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
            UiPainter.Audit = null;
            canvas?.Dispose();
            canvas = null;
        }

        // What a screen may write in plain letters, wherever it stands. Data of the invented screens is in DataOf.
        private static readonly (string What, Regex Allowed)[] Everywhere =
        {
            ("the name of the game", new Regex(@"(?<![\p{L}\d])OpenRT(?![\p{L}\d])")),
            ("a key's name alone on its cap, or the one letter that stands for a missing picture",
                new Regex(@"^(?:(?:Ctrl|Shift|Alt)\+)*(?:Esc|Enter|Space|Tab|Del|Home|F\d{1,2}|[A-Z])$")),
            ("a colour written as its code", new Regex("^#[0-9A-F]{6}$")),
            ("the ending of a file the game reads", new Regex(@"(?<![\p{L}\d])\.(?:osz|ortm|rtm)(?![\p{L}\d])")),
            ("a date, whose month is English in every language (TextNames)", new Regex(
                @"(?<![\p{L}\d])(?:January|February|March|April|May|June|July|August|September|October|November|December|" +
                @"Jan|Feb|Mar|Apr|Jun|Jul|Aug|Sep|Oct|Nov|Dec) (?:\d{4}|\d{1,2}(?:, \d{4})?)(?!\d)")),
            ("a time of day, whose half is written the same in every language (TextNames)", new Regex(@"(?<!\d)\d{1,2}:\d{2} [AP]M(?!\p{L})"))
        };

        // Drawings that no player reaches: the mock-ups of the developer's skin gallery (Ctrl+Shift+G), whose words stay in
        // the code as texts for developers do.
        private static bool IsMockUp(string scene) =>
            scene.Contains("-appearance-") || scene.EndsWith("-hud", StringComparison.Ordinal) || scene == "vsrg-skin-editor";

        // The invented songs, people and rulesets, asked of the objects the scenes draw them from, so that data added to a
        // scene needs no line here. Sample charts, score players and playfield songs count for every scene; the skin name and
        // the data of the profile, music and ruleset scenes count only there.
        private static IReadOnlyList<string> DataOf(string scene)
        {
            var charts = PreviewData.Samples().Charts.Concat(UiCapture.BuildVsrgSampleCharts()).ToList();
            var data = charts.SelectMany(c => new[] { c.Title, c.Artist, c.Mapper, c.Difficulty, c.Language })
                .Append(MenuRailScenes.LongTitle)
                // Players of the invented scores and plays.
                .Concat(PreviewSamples.LocalScores.Select(s => s.PlayerName!))
                .Append(PreviewSamples.Result().PlayerName!)
                .Concat(UiCapture.SyntheticPlayfields.SelectMany(p => new[] { p.Title, p.Difficulty }));
            // The skin folder that the settings list.
            if (scene.Contains("settings")) data = data.Append(UiSkinLoader.DefaultName);
            if (scene.Contains("profile"))
            {
                data = data.Concat(ProfileScenes.History().SelectMany(p => new[] { p.Title, p.Level }))
                    .Concat(ProfileScenes.All().SelectMany(s => new[] { s.Scene.Player.DisplayName, s.Scene.Player.DistinctLocalProfileName ?? "" }));
            }
            if (scene.Contains("music"))
                data = data.Concat(MusicScenes.Sets().SelectMany(s => new[] { s.Meta.SongName, s.Meta.ArtistName }));
            // What the server of the maps writes about them.
            if (scene.Contains("get-maps"))
            {
                data = data.Concat(GetMapsScenes.Maps().SelectMany(m => m.Difficulties.Select(d => d.Name)
                    .Concat(m.Credits.Select(c => c.Name))
                    .Concat(new[] { m.Title, m.Artist, m.Author, m.Source, m.Language })))
                    .Concat(GetMapsDownloadScenes.Words());
            }
            if (scene.Contains("ruleset"))
            {
                // What the player who made the ruleset typed into it.
                var ruleset = UiCapture.BuildSampleLeveledCustomRuleset();
                data = data.Concat(new[] { ruleset.Name, ruleset.Abbreviation!, ruleset.Description })
                    .Concat(ruleset.Levels!.Select(level => level.Label));
            }
            // Longest first, so that a name inside a longer one does not break it up.
            return data.Distinct().OrderByDescending(value => value.Length).ToList();
        }

        /// <summary>Whether <paramref name="text"/> has a plain letter outside its data and what may always stand.</summary>
        private static bool HasStrayLetters(string text, IReadOnlyList<string> data)
        {
            // A text without words yet shows its own name; it is checked once it has some.
            if (text.Contains(TextSet.OpenMark)) return false;
            foreach (string value in data)
            {
                if (value.Length > 0 && text.Contains(value, StringComparison.Ordinal))
                    text = Regex.Replace(text, $@"(?<![\p{{L}}\d]){Regex.Escape(value)}(?![\p{{L}}\d])", " ");
            }
            foreach (var (_, allowed) in Everywhere) text = allowed.Replace(text, " ");
            return text.Any(char.IsAsciiLetter);
        }

        [Test]
        public void EveryWordOnAScreenComesFromTheTextFiles()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            string root = Path.Combine(Path.GetTempPath(), "openrt-words-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var say = StandInWords.Say;
            try
            {
                // Built in English and drawn after the words changed, as a result is that stays open over a change of words:
                // a line the result kept as a string then shows in plain letters.
                var underAnotherRuleset = ResultsUnderAnotherRuleset(root);

                using var words = TextStore.Use(AccentedTexts.Read());
                StandInWords.Say = AccentedTexts.Mark;
                using var audio = new AudioManager(AudioManager.NoSoundDevice);
                var scenes = UiCapture.Scenes(PreviewData.Samples(), canvas.Images, audio, root)
                    .Where(scene => !IsMockUp(scene.Name))
                    .Append(underAnotherRuleset)
                    .Concat(ResultsOfUnsavedPlays())
                    .Append(PlayHud(root));

                var strays = new List<string>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                int drawn = 0, checkedTexts = 0, listsOfGrades = 0;
                foreach (var scene in scenes)
                {
                    drawn++;
                    var data = DataOf(scene.Name);
                    var texts = TextsOf(scene);
                    // One capital alone passes as a key's name, so the lists of grades are asked for theirs.
                    if (scene.Name is "default-light-songselect-loaded" or "profile-light-plays")
                    {
                        Assert.That(texts.Select(t => t.Text), Has.Some.EqualTo(TextNames.Grade("S")), scene.Name);
                        listsOfGrades++;
                    }
                    foreach (var (text, place) in texts)
                    {
                        checkedTexts++;
                        if (HasStrayLetters(text, data) && seen.Add(text)) strays.Add($"{scene.Name}: \"{text}\" {place}");
                    }
                }

                TestContext.Out.WriteLine($"{checkedTexts} texts in {drawn} scenes, {clock.Elapsed.TotalSeconds:0.0} s");
                Assert.That(listsOfGrades, Is.EqualTo(2), "both scenes with a list of grades are drawn");
                Assert.That(strays.Count, Is.Zero,
                    "Draw each of these from OpenRT/Texts (a record keeps a TextBuilt<string>, never the words), or declare it " +
                    "as data in this test (docs/texts.md).\n" + string.Join("\n", strays));
            }
            finally
            {
                StandInWords.Say = say;
                Directory.Delete(root, recursive: true);
            }
        }

        [Test]
        public void DataAndKeysLetNoWordBesideThemThrough()
        {
            var data = new[] { "Orbit", "Copper Rain" };

            Assert.Multiple(() =>
            {
                Assert.That(HasStrayLetters("Copper Rain · Orbit", data), Is.False);
                Assert.That(HasStrayLetters("Ctrl+O", data), Is.False);
                Assert.That(HasStrayLetters("šîñçé January 2026", data), Is.False);
                Assert.That(HasStrayLetters("Orbital", data), Is.True);
                Assert.That(HasStrayLetters("Copper Rain plays", data), Is.True);
                Assert.That(HasStrayLetters("Press Ctrl+O", data), Is.True);
                Assert.That(HasStrayLetters("May play", data), Is.True);
                Assert.That(HasStrayLetters("180 ms", data), Is.True);
                Assert.That(HasStrayLetters(AccentedTexts.Mark("The quick brown fox jumps over the lazy dog"), data), Is.False);
            });
        }

        [Test]
        public void ATextWithoutWordsYetIsLetPass()
        {
            // No files at all: every text is then as one that was declared and has no words yet.
            using var folder = new TextFolder();
            using var used = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }));

            string open = Texts.Common.RhythmJudgeLevel(7);

            Assert.That(open.Any(char.IsAsciiLetter), Is.True, "it names itself in plain letters");
            Assert.That(HasStrayLetters(open, Array.Empty<string>()), Is.False);
        }

        // Every text a scene draws: what goes through a painter with its place, and what gameplay draws from the glyphs.
        private static List<(string Text, string Place)> TextsOf(PreviewScene scene)
        {
            bool sized = scene.Width != UiCapture.Width || scene.Height != UiCapture.Height;
            using var ownTarget = sized ? Stage3UiAuditTests.HeadlessCanvas.ReducedTarget(canvas!.Device, scene.Width, scene.Height) : null;
            var target = ownTarget ?? canvas!.Target;
            // One renderer for the windows of every size: a renderer of its own would make every glyph of the scene again.
            var renderer = canvas!.Renderer;
            renderer.Resize(scene.Width, scene.Height);

            var recorder = new UiTextRecorder();
            var fromGameplay = new List<string>();
            recorder.Begin();
            UiPainter.Audit = recorder;
            renderer.FontAtlas.TextAsked = fromGameplay.Add;
            try
            {
                renderer.Begin(target.Framebuffer, scene.Clear);
                scene.Draw(renderer);
                renderer.End(present: false);
            }
            finally
            {
                UiPainter.Audit = null;
                renderer.FontAtlas.TextAsked = null;
                renderer.Resize(UiCapture.Width, UiCapture.Height);
                // The driver may still paint the frame, and the target of another window's size is freed on return.
                if (sized) canvas.Device.WaitForIdle();
            }
            var records = recorder.End();
            Assert.That(recorder.Unattributed, Is.Zero, $"{scene.Name}: a line was drawn that the recorder could not name");

            // The whole text of a cut line, so that the letters cut off are checked too.
            return records
                .Select(r => (r.Original ?? r.Text, $"at {r.Box.X:0},{r.Box.Y:0}, {r.Box.Width:0} by {r.Box.Height:0}"))
                .Concat(fromGameplay.Select(text => (text, "drawn by gameplay, which records no place")))
                .ToList();
        }

        // The results of a play with another ruleset chosen for preview: its name, its judgments and its award.
        private static PreviewScene ResultsUnderAnotherRuleset(string root)
        {
            var library = new RulesetLibrary(Path.Combine(root, "results-preview"));
            var rulesets = library.ListAll()
                .Where(r => r.Definition.TargetMode == GameMode.Vsrg && r.Definition.RhythmJudgeLevel == null).ToList();
            var difficulty = new BeatmapDifficulty
            {
                Name = "4K",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                Notes = Enumerable.Range(0, 4).Select(column => new HitNote
                {
                    Column = (byte)column,
                    TypeString = "tap",
                    StartTime = TimeSpan.FromSeconds(column + 1)
                }).ToList()
            };
            // Each note is pressed on time, so that the play earns an award.
            var replay = new OrtrReplay
            {
                Ruleset = OrtrReplay.RulesetVsrgContinuous,
                RulesVersion = VsrgContinuousRuleset.Version,
                KeyCount = 4,
                RatePermille = 1000,
                Events = Enumerable.Range(0, 4).SelectMany(column => new[]
                {
                    new OrtrEvent(TimeSpan.FromSeconds(column + 1).Ticks, (byte)column, OrtrEventKind.Press),
                    new OrtrEvent(TimeSpan.FromSeconds(column + 1.05).Ticks, (byte)column, OrtrEventKind.Release)
                }).ToList()
            };
            var session = new ResultsLiveRescoreSession();
            session.Configure(replay, ResultsLiveRescoreSession.BuildNoteEntries(difficulty), rulesets,
                RulesetLibrary.IdVsrgContinuousJ4, new TextBuilt<string>(() => Texts.Common.JudgeLevel(4)));
            Assert.That(session.TryCycle(1, out var preview, out _) && preview is { Lamp: not null }, Is.True,
                "the play can be shown under another ruleset, which gives it an award");

            var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            var chart = UiCapture.BuildVsrgSampleCharts()[0];
            return new PreviewScene("results-under-another-ruleset", new RgbaFloat(0f, 0f, 0f, 1f), renderer =>
            {
                var result = PreviewSamples.Result() with
                {
                    TemporaryRescore = preview,
                    ActiveRulesetWords = session.ActiveRuleset,
                    AvailableRulesetNames = session.AvailableNames
                };
                PreviewScreens.Results(renderer, theme, chart, result, canvas!.Images, UiCapture.Width, UiCapture.Height);
            });
        }

        // The results of a play that is not saved, with each thing they can say about it.
        private static IEnumerable<PreviewScene> ResultsOfUnsavedPlays()
        {
            var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            var chart = PreviewData.Samples().Charts[0];
            return Enum.GetValues<PlaySaveNotice>().Where(notice => notice != PlaySaveNotice.None).Select(notice =>
                new PreviewScene($"results-{notice}", new RgbaFloat(0f, 0f, 0f, 1f), renderer =>
                    PreviewScreens.Results(renderer, theme, chart, PreviewSamples.Result() with { SaveNotice = notice }, canvas!.Images,
                        UiCapture.Width, UiCapture.Height)));
        }

        // The numbers and badges over a running play, which no captured scene draws.
        private static PreviewScene PlayHud(string root)
        {
            var chart = UiCapture.BuildVsrgSampleCharts()[0];
            return new PreviewScene("play-score", new RgbaFloat(0f, 0f, 0f, 1f), renderer =>
                new ScoreHUDDrawable(new ScoreProcessor(), new SkinManager(Path.Combine(root, "Skins")))
                {
                    SongTitle = chart.Title,
                    DifficultyName = chart.Difficulty,
                    IsAutoplay = true
                }.Draw(renderer));
        }
    }
}
