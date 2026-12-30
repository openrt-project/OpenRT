using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;
using OpenRT.Localization;
using OpenRT.Tests.Localization;
using OpenRT.Storage;
using OpenRT.UI.Preview;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ResultsLiveRescoreTests
    {
        private static long Ms(double ms) => (long)Math.Round(ms * 10_000.0);

        private static BeatmapDifficulty MakeVsrg4KChart() => new()
        {
            Name = "4K Test",
            Mode = GameMode.Vsrg,
            KeyCount = 4,
            OverallDifficulty = 8.0,
            Notes = new List<HitNote>
            {
                new() { Column = 0, TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(1000) },
                new() { Column = 1, TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(1500) },
                new() { Column = 2, TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(2000) },
                new() { Column = 3, TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(2500) }
            }
        };

        private static OrtrReplay MakeVsrg4KReplay(IReadOnlyList<string>? mods = null) => new()
        {
            Ruleset = OrtrReplay.RulesetVsrgContinuous,
            RulesVersion = VsrgContinuousRuleset.Version,
            KeyCount = 4,
            RatePermille = 1000,
            Mods = mods is null ? new List<string>() : mods.ToList(),
            Events = new List<OrtrEvent>
            {
                new(Ms(1003), 0, OrtrEventKind.Press),
                new(Ms(1050), 0, OrtrEventKind.Release),
                new(Ms(1515), 1, OrtrEventKind.Press),
                new(Ms(1560), 1, OrtrEventKind.Release),
                new(Ms(2032), 2, OrtrEventKind.Press),
                new(Ms(2080), 2, OrtrEventKind.Release),
                new(Ms(2555), 3, OrtrEventKind.Press),
                new(Ms(2600), 3, OrtrEventKind.Release)
            }
        };

        [Test]
        public void CyclingRulesetsRescoresInMemoryShowsBannerAndRevertsOnResetAndClear()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "openrt-live-rescore-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var library = new RulesetLibrary(tempDir);
                var vsrgRulesets = library.ListAll().Where(r => r.Definition.TargetMode == GameMode.Vsrg && r.Definition.RhythmJudgeLevel == null).ToList();
                var chart = MakeVsrg4KChart();
                var replay = MakeVsrg4KReplay();
                var notes = ResultsLiveRescoreSession.BuildNoteEntries(chart, replay.Mods);

                var session = new ResultsLiveRescoreSession();
                session.Configure(replay, notes, vsrgRulesets, RulesetLibrary.IdVsrgContinuousJ4, "J4");

                Assert.That(session.IsAvailable, Is.True);
                Assert.That(session.IsPreviewing, Is.False);
                Assert.That(session.CurrentPreview, Is.Null);
                Assert.That(session.AvailableNames!.Count, Is.EqualTo(vsrgRulesets.Count));

                // Step forward from J4 to J5 -> strict preview active with exact non-destructive banner.
                Assert.That(session.TryCycle(1, out var j5Preview, out var activeName), Is.True);
                Assert.That(j5Preview, Is.Not.Null);
                Assert.That(j5Preview!.RulesetId, Is.EqualTo(RulesetLibrary.IdVsrgContinuousJ5));
                Assert.That(j5Preview.BannerText, Is.EqualTo(Texts.Results.TemporaryViewNotice(j5Preview.RulesetName)));
                Assert.That(activeName, Is.EqualTo(j5Preview.RulesetName));
                Assert.That(j5Preview.Judgements.Count, Is.EqualTo(6));

                // Step forward to J9 -> noticeably stricter accuracy than J4/J5.
                PlayResultRescoreView? j9Preview = null;
                for (int i = 0; i < 4; i++)
                    Assert.That(session.TryCycle(1, out j9Preview, out _), Is.True);
                Assert.That(j9Preview!.RulesetId, Is.EqualTo(RulesetLibrary.IdVsrgContinuousJ9));
                Assert.That(j9Preview.Accuracy, Is.LessThan(j5Preview.Accuracy));

                // Reset reverts cleanly to played state.
                Assert.That(session.TryReset(out string? resetName), Is.True);
                Assert.That(session.IsPreviewing, Is.False);
                Assert.That(session.CurrentPreview, Is.Null);
                Assert.That(resetName, Is.EqualTo(vsrgRulesets[0].Definition.Name));

                // Clear (on exit) discards session completely.
                Assert.That(session.TryCycle(1, out _, out _), Is.True);
                session.Clear();
                Assert.That(session.IsAvailable, Is.False);
                Assert.That(session.IsPreviewing, Is.False);
                Assert.That(session.AvailableNames, Is.Null);
                Assert.That(session.CurrentPreview, Is.Null);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Test]
        public void SingleRulesetTypingKeepsSwitcherHiddenAndCustomTypingRulesetEnablesRescore()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "openrt-typing-rescore-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var library = new RulesetLibrary(tempDir);
                var typingOnlyBuiltIn = library.ListAll().Where(r => r.Definition.TargetMode == GameMode.Typing).ToList();
                // Rhythm Judge is not offered without the chart its judge reads, which leaves Rhythm Typer's rules alone.
                Assert.That(typingOnlyBuiltIn.Count, Is.EqualTo(2));

                var typingChart = new BeatmapDifficulty
                {
                    Name = "Typing Test",
                    Mode = GameMode.Typing,
                    KeyCount = FormatKeys.KeyCount,
                    Notes = new List<HitNote>
                    {
                        new() { Key = "q", TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(500) },
                        new() { Key = " ", TypeString = "hold", StartTime = TimeSpan.FromMilliseconds(1000), EndTime = TimeSpan.FromMilliseconds(1500) }
                    }
                };
                var typingReplay = new OrtrReplay
                {
                    Ruleset = OrtrReplay.RulesetOpenRt,
                    RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                    RatePermille = 1000,
                    Events = new List<OrtrEvent>
                    {
                        new(Ms(512), FormatKeys.FromRhythmTyper("q"), OrtrEventKind.Press),
                        new(Ms(550), FormatKeys.FromRhythmTyper("q"), OrtrEventKind.Release),
                        new(Ms(1005), FormatKeys.SpaceKey, OrtrEventKind.Press),
                        new(Ms(1500), FormatKeys.SpaceKey, OrtrEventKind.Release)
                    }
                };
                var notes = ResultsLiveRescoreSession.BuildNoteEntries(typingChart);

                // Single built-in Typing ruleset -> switcher hidden so Typing Results stays pixel-identical.
                var session = new ResultsLiveRescoreSession();
                session.Configure(typingReplay, notes, typingOnlyBuiltIn, RulesetLibrary.IdTypingStandardJ4, "J4");
                Assert.That(session.IsAvailable, Is.False);
                Assert.That(session.AvailableNames, Is.Null);
                Assert.That(session.CurrentPreview, Is.Null);

                // Adding a custom strict Typing ruleset enables live rescoring.
                var strictDef = CustomRulesetPresets.TypingStandard(9);
                strictDef.Name = "Typing Strict J9";
                library.SaveCustom("typing-strict-j9", strictDef);
                var expanded = library.ListAll().Where(r => r.Definition.TargetMode == GameMode.Typing).ToList();

                session.Configure(typingReplay, notes, expanded, RulesetLibrary.IdTypingStandardJ4, "J4");
                Assert.That(session.IsAvailable, Is.True);
                Assert.That(session.TryCycle(1, out var preview, out _), Is.True);
                Assert.That(preview!.RulesetName, Is.EqualTo("Typing Strict J9"));
                Assert.That(preview.BannerText, Is.EqualTo(Texts.Results.TemporaryViewNotice("Typing Strict J9")));
                Assert.That(preview.HitErrors.Count, Is.EqualTo(2));
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Test]
        public void AnOpenPreviewFollowsTheWordsInUse()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "openrt-preview-words-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var rulesets = new RulesetLibrary(tempDir).ListAll()
                    .Where(r => r.Definition.TargetMode == GameMode.Vsrg && r.Definition.RhythmJudgeLevel == null).ToList();
                var replay = MakeVsrg4KReplay();
                var session = new ResultsLiveRescoreSession();
                session.Configure(replay, ResultsLiveRescoreSession.BuildNoteEntries(MakeVsrg4KChart(), replay.Mods), rulesets,
                    RulesetLibrary.IdVsrgContinuousJ4, "J4");
                Assert.That(session.TryCycle(1, out var preview, out _), Is.True);
                // The name of the ruleset in use, as the results screen holds it from one frame to the next.
                var held = session.ActiveRuleset;
                Assert.That((preview!.RulesetName, preview.Judgements[0].Name, preview.Lamp),
                    Is.EqualTo((Texts.Rulesets.NameEtterna(Texts.Common.JudgeLevel(5)), Texts.Common.FirstTier(), Texts.Common.AwardTopThree())));

                using var folder = new TextFolder();
                folder.Write("en", "rulesets", "rulesets-name-etterna = Strictness { $level }\n");
                folder.Write("en", "common", "common-first-tier = Spotless\ncommon-award-top-three = Clean\n");
                using var words = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }, FluentFiles.ReadBuiltIn()));

                Assert.That((preview.RulesetName, preview.Judgements[0].Name, preview.Lamp),
                    Is.EqualTo((Texts.Rulesets.NameEtterna(Texts.Common.JudgeLevel(5)), Texts.Common.FirstTier(), Texts.Common.AwardTopThree())));
                Assert.That((preview.Judgements[0].Name, preview.Lamp), Is.EqualTo(("Spotless", "Clean")), "the new words are in use");
                Assert.That(held!.Value, Is.EqualTo(preview.RulesetName));
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        private static (BeatmapDifficulty Chart, OrtrReplay Replay, GameMode Mode) PlayOf(GameMode mode)
        {
            if (mode == GameMode.Vsrg)
            {
                var lanes = MakeVsrg4KChart();
                lanes.IsLoaded = true;
                return (lanes, MakeVsrg4KReplay(), mode);
            }
            var typing = new BeatmapDifficulty
            {
                Name = "Typing Test", Mode = GameMode.Typing, KeyCount = FormatKeys.KeyCount, IsLoaded = true,
                Notes = new List<HitNote> { new() { Key = "q", TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(500) } }
            };
            var replay = new OrtrReplay
            {
                Ruleset = OrtrReplay.RulesetOpenRt, RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion, RatePermille = 1000,
                Events = new List<OrtrEvent>
                {
                    new(Ms(560), FormatKeys.FromRhythmTyper("q"), OrtrEventKind.Press),
                    new(Ms(600), FormatKeys.FromRhythmTyper("q"), OrtrEventKind.Release)
                }
            };
            return (typing, replay, mode);
        }

        [TestCase(GameMode.Vsrg, RulesetLibrary.IdVsrgRhythmJudge, RulesetLibrary.IdVsrgContinuousJ4)]
        [TestCase(GameMode.Typing, RulesetLibrary.IdTypingRhythmJudge, RulesetLibrary.IdTypingStandardJ4)]
        public void APlayIsShownAgainUnderRhythmJudgeAndARhythmJudgePlayUnderOtherRules(GameMode mode, string rhythmJudgeId, string judgeId)
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "openrt-rhythm-judge-live-rescore-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var rulesets = new RulesetLibrary(tempDir).ListAll().Where(r => r.Definition.TargetMode == mode).ToList();
                var (chart, replay, _) = PlayOf(mode);
                var notes = ResultsLiveRescoreSession.BuildNoteEntries(chart);
                var session = new ResultsLiveRescoreSession();

                // From judge levels to Rhythm Judge: the entry stands at R7 and judges as the R7 score does.
                session.Configure(replay, notes, rulesets, judgeId, "J4", chart);
                Assert.That(session.TryCycle(-1, out var shown, out _), Is.True);
                var atR7 = R7Evaluator.Judge(replay, chart)!;
                Assert.That(shown!.RulesetId, Is.EqualTo(rhythmJudgeId));
                Assert.That(shown.RulesetName, Does.Contain(Texts.Common.RhythmJudgeLevel(7)));
                Assert.That((shown.Score, shown.Accuracy, shown.Grade), Is.EqualTo((atR7.Score, atR7.AccuracyE5 / 100_000.0, atR7.Grade)));
                Assert.That(shown.Judgements.Take(5).Select(j => j.Count),
                    Is.EqualTo(new[] { atR7.Marvelous, atR7.Perfect, atR7.Great, atR7.Good, atR7.Bad }));
                Assert.That(shown.HitErrors, Is.Not.Empty);

                // From a Rhythm Judge play at R9: it is the played entry, and the judge levels are shown from it.
                session.Configure(R7Evaluator.AsRhythmJudge(replay, 9), notes, rulesets, rhythmJudgeId, "R9", chart);
                Assert.That(session.ActiveRulesetName, Does.Contain(Texts.Common.RhythmJudgeLevel(9)));
                Assert.That(session.TryCycle(1, out var other, out _), Is.True);
                Assert.That(other!.RulesetId, Is.EqualTo(judgeId));
                Assert.That(session.TryCycle(-1, out var back, out _), Is.True);
                Assert.That(back, Is.Null);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Test]
        public void RescoringAppliesVsrgMirrorTransformsAndNeverMutatesStoredReplayOrSqlite()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "openrt-rescore-immut-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var chart = MakeVsrg4KChart();
                var j4Win = VsrgContinuousRuleset.ComputeWindows(new VsrgJudgeConfig(4, 0UL, 1000));
                long[] j4WinArr = new[] { j4Win.Marvelous, j4Win.Perfect, j4Win.Great, j4Win.Good, j4Win.Bad, j4Win.Miss };
                // Mirror reverses 4K columns 0..3 -> 3..0; player presses mirrored columns on-time.
                var mirroredReplay = new OrtrReplay
                {
                    ChartHash = new byte[NotesIdentity.DigestByteLength],
                    GameVersion = "0.4.0",
                    Ruleset = OrtrReplay.RulesetVsrgContinuous,
                    RulesVersion = VsrgContinuousRuleset.Version,
                    KeyCount = 4,
                    RatePermille = 1000,
                    WindowsTicks = j4WinArr,
                    ReleaseWindowsTicks = j4WinArr.ToArray(),
                    Mods = new List<string> { "mirror" },
                    Events = new List<OrtrEvent>
                    {
                        new(Ms(1002), 3, OrtrEventKind.Press),
                        new(Ms(1040), 3, OrtrEventKind.Release),
                        new(Ms(1502), 2, OrtrEventKind.Press),
                        new(Ms(1540), 2, OrtrEventKind.Release),
                        new(Ms(2002), 1, OrtrEventKind.Press),
                        new(Ms(2040), 1, OrtrEventKind.Release),
                        new(Ms(2502), 0, OrtrEventKind.Press),
                        new(Ms(2540), 0, OrtrEventKind.Release)
                    }
                };

                var written = ReplayPath.WriteAtomic(tempDir, mirroredReplay, "MirrorTest");
                string replayFullPath = ReplayPath.ResolveFullPath(tempDir, written.RelativePath);
                byte[] hashBefore = SHA256.HashData(File.ReadAllBytes(replayFullPath));

                using var db = OpenRtDatabase.Open(tempDir, writable: true);
                var playStore = new PlayStore(db);
                var record = new PlayRecord
                {
                    ChartHash = "abcd1234",
                    ReplayPath = written.RelativePath,
                    ReplaySha256 = written.ReplaySha256,
                    Score = 990_000,
                    Accuracy = 99.50,
                    Grade = "S",
                    MaxCombo = 4,
                    PlayedAtUtc = "2026-01-01T00:00:00Z"
                };
                playStore.UpsertAsync(record).GetAwaiter().GetResult();

                var library = new RulesetLibrary(tempDir);
                var vsrgRulesets = library.ListAll().Where(r => r.Definition.TargetMode == GameMode.Vsrg && r.Definition.RhythmJudgeLevel == null).ToList();
                var notes = ResultsLiveRescoreSession.BuildNoteEntries(chart, mirroredReplay.Mods);

                var session = new ResultsLiveRescoreSession();
                session.Configure(mirroredReplay, notes, vsrgRulesets, RulesetLibrary.IdVsrgContinuousJ4, "J4");
                Assert.That(session.TryCycle(1, out var preview, out _), Is.True);
                Assert.That(preview!.MaxCombo, Is.EqualTo(4), "mirrored columns must match mirrored notes");
                Assert.That(preview.Accuracy, Is.GreaterThan(99.0));

                // Verify disk .ortr bytes and SQLite row are untouched.
                byte[] hashAfter = SHA256.HashData(File.ReadAllBytes(replayFullPath));
                Assert.That(hashAfter, Is.EqualTo(hashBefore));
                var stored = playStore.GetTopPlaysForChart("abcd1234", limit: 5, orderByR7: false);
                Assert.That(stored.Count, Is.EqualTo(1));
                Assert.That(stored[0].Score, Is.EqualTo(990_000));
                Assert.That(stored[0].Accuracy, Is.EqualTo(99.50));
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }
    }
}
