using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    [TestFixture]
    public class WatchReplayTests
    {
        private const int PropertyCases = 1000;
        private const int TimeoutMs = HangGuard.LimitMs;
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-watch-replay-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private sealed class SilentSamplePlayer : ISamplePlayer
        {
            public void PlaySample(string name, float volume = 1f) { }
        }

        private static string SampleChartHash(byte fill = 0x3C) =>
            Convert.ToHexStringLower(Enumerable.Repeat(fill, NotesIdentity.DigestByteLength).ToArray());

        private static OrtrReplay CreateReplay(
            byte fillHash = 0x3C,
            ulong ratePermille = 1500,
            string player = "Mira",
            params string[] mods) => new()
            {
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Enumerable.Repeat(fillHash, NotesIdentity.DigestByteLength).ToArray(),
                ChartName = "Orbit",
                Player = player,
                PlayedAtUnixSeconds = 1_784_116_800UL,
                GameVersion = "0.1.0",
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                Mods = mods.ToList(),
                RatePermille = ratePermille,
                AudioOffsetMs = 12,
                ReleaseOffsetMs = -8,
                WindowsTicks = new long[] { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 },
                Events = new List<OrtrEvent>()
            };

        [Test]
        public void PreviewSamplesResultEnablesWatchReplayAndExport()
        {
            var sample = PreviewSamples.Result();

            Assert.That(sample.CanWatchReplay, Is.True);
            Assert.That(sample.CanExportReplay, Is.True);
            Assert.That(sample.HasReplay, Is.True);
        }

        [Test]
        public void BuildPastPlayResultEnablesWatchReplayOnlyForOpenRtRulesetWithPresentPackage()
        {
            var now = new DateTimeOffset(2026, 7, 20, 12, 0, 0, TimeSpan.Zero);
            var openRtRecord = new PlayRecord
            {
                ReplayPath = "Replays/2026-07/openrt.ortr",
                PlayedAtUtc = "2026-07-20T11:55:00Z",
                Origin = OrtrReplay.OriginOpenRt,
                Ruleset = (int)OrtrReplay.RulesetOpenRt,
                Grade = "S",
                Score = 9_100_000,
                Accuracy = 99.10,
                MaxCombo = 420,
                Marvelous = 350, Perfect = 60, Great = 8, Good = 2, Bad = 0, Miss = 0,
                JudgeLevel = 7,
                PlaybackRate = 1.5,
                Mods = "double-time"
            };

            var watchable = Game.BuildPastPlayResult(openRtRecord, preferR7: false, canExport: true, now);
            Assert.That(watchable.CanWatchReplay, Is.True);
            Assert.That(watchable.CanExportReplay, Is.True);
            Assert.That(watchable.PrimaryActionLabel, Is.EqualTo(PlayResult.PlayAction));

            var convertedOrigin1 = openRtRecord with { Origin = OrtrReplay.OriginRhythmTyper };
            Assert.That(Game.BuildPastPlayResult(convertedOrigin1, preferR7: false, canExport: true, now).CanWatchReplay, Is.True);

            var missingFile = Game.BuildPastPlayResult(openRtRecord, preferR7: false, canExport: false, now);
            Assert.That(missingFile.CanWatchReplay, Is.False);
            Assert.That(missingFile.CanExportReplay, Is.False);

            var rhythmTyperRuleset = openRtRecord with { Ruleset = (int)OrtrReplay.RulesetRhythmTyper };
            var rtResult = Game.BuildPastPlayResult(rhythmTyperRuleset, preferR7: false, canExport: true, now);
            Assert.That(rtResult.CanWatchReplay, Is.False);
            Assert.That(rtResult.CanExportReplay, Is.True);

            var unknownRuleset = openRtRecord with { Ruleset = 2 };
            Assert.That(Game.BuildPastPlayResult(unknownRuleset, preferR7: false, canExport: true, now).CanWatchReplay, Is.False);
        }

        [Test]
        public void TryLoadReplayForPlaybackAcceptsValidOpenRtReplayAndNormalizesRelativePath()
        {
            var replay = CreateReplay(fillHash: 0x5E, ratePermille: 1500, player: "Sora", "nightcore", "hidden");
            var written = ReplayPath.WriteAtomic(root, replay, "Velvet Static");
            string backslashPath = written.RelativePath.Replace('/', '\\');

            var loaded = Game.TryLoadReplayForPlayback(root, backslashPath, SampleChartHash(0x5E).ToUpperInvariant());

            Assert.That(loaded.Succeeded, Is.True, loaded.UserMessage);
            Assert.That(loaded.ErrorCode, Is.Null);
            Assert.That(loaded.NormalizedRelativePath, Is.EqualTo(written.RelativePath));
            Assert.That(loaded.Player, Is.Not.Null);
            Assert.That(loaded.Player!.PlaybackRate, Is.EqualTo(1.5));
            Assert.That(loaded.Player.PreservesPitch, Is.False);
            Assert.That(loaded.Player.HasHiddenMod, Is.True);
            Assert.That(loaded.Player.BadgeText, Is.EqualTo(Texts.Play.ReplayBadgePlayer("Sora")));

            // Empty expectedChartHash or Origin==1 null replay ChartHash also succeeds.
            Assert.That(Game.TryLoadReplayForPlayback(root, written.RelativePath, "").Succeeded, Is.True);
            var origin1 = CreateReplay(ratePermille: 1000, player: "");
            origin1.Origin = OrtrReplay.OriginRhythmTyper;
            origin1.ChartHash = null;
            origin1.Import = new OrtrImport();
            var writtenOrigin1 = ReplayPath.WriteAtomic(root, origin1, "Legacy Import");
            Assert.That(Game.TryLoadReplayForPlayback(root, writtenOrigin1.RelativePath, SampleChartHash(0x99)).Succeeded, Is.True);
        }

        [Test]
        public void TryLoadReplayForPlaybackRejectsChartMismatchRuleset1CorruptTraversalRootedAndSymlinkEscapes()
        {
            string dataDir = Path.Combine(root, "data");
            string outsideDir = Path.Combine(root, "outside");
            Directory.CreateDirectory(dataDir);
            Directory.CreateDirectory(outsideDir);

            var validWritten = ReplayPath.WriteAtomic(dataDir, CreateReplay(fillHash: 0x11), "Paper Satellites");
            string outsideOrtr = Path.Combine(outsideDir, "outside.ortr");
            File.Copy(validWritten.FullPath, outsideOrtr);

            // Chart hash mismatch when both replay and chart hash are non-empty.
            var mismatch = Game.TryLoadReplayForPlayback(dataDir, validWritten.RelativePath, SampleChartHash(0x22));
            Assert.That(mismatch.Succeeded, Is.False);
            Assert.That(mismatch.ErrorCode, Is.EqualTo("ERR_REPLAY_CHART_MISMATCH"));
            Assert.That(mismatch.UserMessage, Is.Not.Empty);

            // Ruleset 1 (.rtr import) is rejected for live playback.
            var ruleset1 = OrtrConverter.ImportRtr("""{"mapsetId":"m1","difficultyId":"d1","inputs":[]}""");
            var writtenRt = ReplayPath.WriteAtomic(dataDir, ruleset1, "Imported");
            var unsupported = Game.TryLoadReplayForPlayback(dataDir, writtenRt.RelativePath, null);
            Assert.That(unsupported.Succeeded, Is.False);
            Assert.That(unsupported.ErrorCode, Is.EqualTo("ERR_ORTR_RULESET_UNSUPPORTED"));

            // Corrupt .ortr file on disk.
            string corruptRel = "Replays/2026-07/corrupt.ortr";
            string corruptFull = Path.Combine(dataDir, "Replays", "2026-07", "corrupt.ortr");
            Directory.CreateDirectory(Path.GetDirectoryName(corruptFull)!);
            File.WriteAllBytes(corruptFull, new byte[] { 0x50, 0x4B, 0x00, 0xFF, 0x13 });
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, corruptRel, null).Succeeded, Is.False);

            // Null, empty, missing, rooted, and .. traversal escapes.
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, null, null).Succeeded, Is.False);
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, "   ", null).Succeeded, Is.False);
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, "Replays/2026-07/missing.ortr", null).Succeeded, Is.False);
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, validWritten.FullPath, null).Succeeded, Is.False);
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, outsideOrtr, null).Succeeded, Is.False);
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, "../outside/outside.ortr", null).Succeeded, Is.False);
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, "Replays/../../outside/outside.ortr", null).Succeeded, Is.False);

            // Symlinks: escaping link rejected, internal link inside dataRoot accepted.
            string monthDir = Path.GetDirectoryName(validWritten.FullPath)!;
            string escapeLink = Path.Combine(monthDir, "escape-link.ortr");
            string internalLink = Path.Combine(monthDir, "internal-link.ortr");
            try
            {
                File.CreateSymbolicLink(escapeLink, outsideOrtr);
                File.CreateSymbolicLink(internalLink, validWritten.FullPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                return;
            }

            Assert.That(Game.TryLoadReplayForPlayback(dataDir, ReplayPath.NormalizeRelativePath(dataDir, escapeLink), null).Succeeded, Is.False);
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, ReplayPath.NormalizeRelativePath(dataDir, internalLink), SampleChartHash(0x11)).Succeeded, Is.True);
        }

        private static void SetField(object target, string fieldName, object? value) =>
            target.GetType().GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(target, value);

        private static T GetField<T>(object target, string fieldName) =>
            (T)target.GetType().GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target)!;

        [Test]
        public void GameFailureToastInputIsolationAndShowResultsDrainPreserveSettingsWithoutSavingDuplicate()
        {
            using var game = new Game(new OpenRT.Configuration.StorageLocation(root, OpenRT.Configuration.StorageKind.Temporary));
            var skinMgr = new SkinManager(Path.Combine(root, "Skins"));
            skinMgr.RhythmJudgeLevel.Value = 6;
            skinMgr.HiddenApproach.Value = false;
            skinMgr.FreeTypingKey.Value = Key.Tab;
            var scores = new ScoreProcessor { JudgeLevel = 6, SpeedMultiplier = 1.0 };
            var mods = new ModManager();
            var pf = new PlayfieldDrawable(skinMgr, new SilentSamplePlayer(), scores);
            var auto = new AutoplayEngine(pf, null!, scores) { IsEnabled = false };
            var toasts = new NotificationOverlay(_ => UiSkin.CreateDefault());

            var diff = new BeatmapDifficulty
            {
                Name = "Orbit",
                OverallDifficulty = 7.0,
                IsLoaded = true,
                ChartHash = SampleChartHash(0x44),
                Notes = new List<HitNote>
                {
                    new() { Key = "F", StartTime = ChartTime.FromMilliseconds(3000), TypeString = "tap" },
                    new() { Key = "J", StartTime = ChartTime.FromMilliseconds(4000), TypeString = "tap" }
                }
            };
            diff.Summarize();
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Paper Satellites", ArtistName = "Club" }, Difficulties = new List<BeatmapDifficulty> { diff } };
            diff.ParentSet = set;

            SetField(game, "skinManager", skinMgr);
            SetField(game, "scoreProcessor", scores);
            SetField(game, "modManager", mods);
            SetField(game, "playfield", pf);
            SetField(game, "autoplay", auto);
            SetField(game, "notificationOverlay", toasts);
            SetField(game, "currentBeatmapSet", set);
            SetField(game, "currentDifficulty", diff);
            SetField(game, "currentScreen", ScreenState.Results);
            SetField(game, "playResult", Game.BuildPastPlayResult(
                new PlayRecord { ReplayPath = "Replays/2026-07/missing.ortr", Ruleset = 0, JudgeLevel = 7, Score = 100, Accuracy = 100.0 },
                preferR7: false, canExport: true, DateTimeOffset.UtcNow));

            // 1. Missing/invalid replay from Results posts a warning toast and leaves Results + settings untouched.
            typeof(Game).GetMethod("PerformResultsAction", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(game, new object[] { PlayResult.WatchReplayAction });
            Assert.That(game.IsWatchingReplay, Is.False);
            Assert.That(GetField<ScreenState>(game, "currentScreen"), Is.EqualTo(ScreenState.Results));
            Assert.That(scores.HasReplayOverride, Is.False);
            Assert.That(skinMgr.RhythmJudgeLevel.Value, Is.EqualTo(6));
            var activeToasts = GetField<List<NotificationToast>>(toasts, "activeToasts");
            Assert.That(activeToasts, Has.Count.EqualTo(1));
            Assert.That(activeToasts[0].Type, Is.EqualTo(ToastType.Warning));

            // 2. Active replay blocks human playfield keys/text/free-typing/KeyUp via InputHost.IsAutoplay.
            var replay = CreateReplay(fillHash: 0x44, ratePermille: 1500, player: "Lyra", "double-time", "hidden");
            replay.AudioOffsetMs = 0;
            replay.ReleaseOffsetMs = 0;
            replay.Events.Add(new OrtrEvent(3000L * InputTiming.TicksPerMillisecond, FormatKeys.FromPlayfield("F"), OrtrEventKind.Press));
            replay.Events.Add(new OrtrEvent(3050L * InputTiming.TicksPerMillisecond, FormatKeys.FromPlayfield("F"), OrtrEventKind.Release));
            var written = ReplayPath.WriteAtomic(root, replay, "Paper Satellites");
            var loaded = Game.TryLoadReplayForPlayback(root, written.RelativePath, diff.ChartHash);
            Assert.That(loaded.Succeeded, Is.True);

            SetField(game, "activeReplayPlayer", loaded.Player);
            SetField(game, "activeReplayPath", loaded.NormalizedRelativePath);
            SetField(game, "activeReplayPrimaryActionLabel", PlayResult.PlayAction);
            scores.SetReplayOverride(loaded.Player!.Windows, loaded.Player.RatePermille);
            pf.ReplayHiddenOverride = loaded.Player.HasHiddenMod;
            pf.ScoreHUD.ReplayBadgeText = loaded.Player.BadgeText;
            pf.LoadDifficulty(diff);
            SetField(game, "currentScreen", ScreenState.Gameplay);

            var hostType = typeof(Game).GetNestedType("InputHost", BindingFlags.NonPublic)!;
            var host = (IGameInputHost)Activator.CreateInstance(hostType, game)!;
            Assert.That(host.IsAutoplay, Is.True);
            Assert.That(host.IsFreeTypingOpen, Is.False);

            var stack = new InputStack(new RootShortcutsLayer(host));
            stack.Push(new GameplayInputLayer(host));
            stack.KeyDown(new TimestampedKeyEvent(Key.F, true, ModifierKeys.None, 0));
            stack.KeyDown(new TimestampedKeyEvent(Key.Tab, true, ModifierKeys.None, 0));
            stack.Text('f');
            Assert.That(stack.KeyUp(new TimestampedKeyEvent(Key.F, false, ModifierKeys.None, 0)), Is.False);
            Assert.That(scores.Judgments, Is.Empty);
            Assert.That(pf.Typing.Free.IsOpen, Is.False);

            // 3. ShowResults drains remaining replay steps, keeps the look of the replay for the fade, and writes no duplicate .ortr.
            typeof(Game).GetMethod("ShowResults", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, null);
            Assert.That(loaded.Player.IsFinished, Is.True);
            Assert.That((scores.CountMarvelous, scores.CountMiss), Is.EqualTo((1, 1)));
            Assert.That(game.IsWatchingReplay, Is.False);
            Assert.That((scores.HasReplayOverride, pf.ReplayHiddenOverride), Is.EqualTo((true, (bool?)true)));
            Assert.That(pf.ScoreHUD.ReplayBadgeText, Is.EqualTo(loaded.Player.BadgeText));
            Assert.That((skinMgr.RhythmJudgeLevel.Value, skinMgr.HiddenApproach.Value), Is.EqualTo((6, false)));

            var finishedResult = GetField<PlayResult>(game, "playResult");
            Assert.That((finishedResult.CanWatchReplay, finishedResult.CanExport, finishedResult.HasReplay), Is.EqualTo((true, true, true)));
            Assert.That(finishedResult.ReplayPath, Is.EqualTo(written.RelativePath));
            Assert.That(finishedResult.PrimaryActionLabel, Is.EqualTo(PlayResult.PlayAction));
            Assert.That(Directory.GetFiles(ChartLibrary.ReplaysDirectory(root), "*.ortr", SearchOption.AllDirectories), Has.Length.EqualTo(1));
        }

        [Test, CancelAfter(TimeoutMs)]
        public void PropertyTryLoadReplayForPlaybackRejects1000RandomEscapeMalformedAndMismatchInputsWithShrink()
        {
            string dataDir = Path.Combine(root, "prop-data");
            string outsideDir = Path.Combine(root, "prop-outside");
            string siblingDir = Path.Combine(root, "prop-data-evil");
            Directory.CreateDirectory(dataDir);
            Directory.CreateDirectory(outsideDir);
            Directory.CreateDirectory(siblingDir);

            var validWritten = ReplayPath.WriteAtomic(dataDir, CreateReplay(fillHash: 0x7A), "Copper Weather");
            string outsideOrtr = Path.Combine(outsideDir, "outside.ortr");
            string siblingOrtr = Path.Combine(siblingDir, "sibling.ortr");
            File.Copy(validWritten.FullPath, outsideOrtr);
            File.Copy(validWritten.FullPath, siblingOrtr);

            var rng = new Random(2026_1128);
            var watch = Stopwatch.StartNew();
            for (int run = 0; run < PropertyCases; run++)
            {
                Assert.That(watch.ElapsedMilliseconds, Is.LessThan(TimeoutMs), HangGuard.Message($"the property to finish; it stopped at run {run}"));
                (string? candidatePath, string? expectedHash) = rng.Next(7) switch
                {
                    0 => ("Replays/" + string.Join("/", Enumerable.Repeat("..", rng.Next(1, 6))) + "/prop-outside/outside.ortr", null),
                    1 => ("../prop-data-evil/sibling.ortr", null),
                    2 => (outsideOrtr, null),
                    3 => (validWritten.FullPath, null),
                    4 => ("Replays/2026-07/bad" + (char)rng.Next(0, 32) + "\0" + rng.Next(50) + ".ortr", null),
                    5 => ("Replays/2026-07/file" + rng.Next(500) + ".txt", null),
                    _ => (validWritten.RelativePath, SampleChartHash((byte)(0x7B + rng.Next(0, 50))))
                };

                var outcome = Game.TryLoadReplayForPlayback(dataDir, candidatePath, expectedHash);
                if (outcome.Succeeded || outcome.Player != null)
                {
                    string shrunk = ShrinkPath(dataDir, candidatePath, expectedHash);
                    Assert.Fail($"Run {run} unexpectedly succeeded; minimal counterexample path=\"{shrunk}\" hash=\"{expectedHash}\".");
                }
                Assert.That(outcome.ErrorCode, Is.Not.Null.And.StartsWith("ERR_"));
                Assert.That(outcome.UserMessage, Is.Not.Null.And.Not.Empty);
            }
        }

        private static string ShrinkPath(string dataDir, string? path, string? expectedHash)
        {
            if (string.IsNullOrEmpty(path)) return path ?? "<null>";
            string current = path;
            for (int step = 0; step < 32 && current.Length > 1; step++)
            {
                string half = current[..(current.Length / 2)];
                var res = Game.TryLoadReplayForPlayback(dataDir, half, expectedHash);
                if (res.Succeeded) current = half;
                else break;
            }
            return current;
        }
    }
}
