using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.Timing;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// A play screen stepped and drawn 2,400 times a second of game time shows and judges what it does at 240: nothing on
    /// it may count steps. Ten times the steps, each well under a millisecond, set the two plays apart as soon as one does.
    /// The drawing needs a graphics device, so these are skipped where none can be created.
    /// </summary>
    [TestFixture]
    public class PlayScreenPacingTests
    {
        private const uint Width = 480;
        private const uint Height = 270;
        private const int SlowRate = 240;
        private const int FastRate = 2400;
        private const int PlayMs = 3000;
        // Both rates step on every 25 ms, so a picture taken here is taken at the same game time. Each is well after the
        // keys pressed before it, whose own short animations start at the step before the press.
        private static readonly int[] PictureTimesMs = { 500, 1500, 2500 };

        private sealed class SilentSamples : ISamplePlayer
        {
            public void PlaySample(string name, float volume = 1f)
            {
            }
        }

        private sealed record Input(double TimeMs, int Lane, bool Down);

        private sealed record Run(List<(HitResult Result, double TimeOffset, double Time)> Judgments, List<RgbaPixel[]> Pictures, int Steps);

        private string folder = "";
        private GraphicsDevice? device;
        private OffscreenTarget? target;
        // Where the frames between the pictures go. Each is drawn in full by the play screen, but nobody reads its pixels,
        // and painting them would be most of the work of the fast play.
        private OffscreenTarget? unread;
        private VeldridRenderer? renderer;

        [OneTimeSetUp]
        public void CreateDevice()
        {
            UiCapture.EnsureVulkanLoader();
            if (!HeadlessVulkanGuard.CanCreateDevice()) Assert.Ignore("No graphics device can be created here.");

            device = GraphicsDevice.CreateVulkan(new GraphicsDeviceOptions
            {
                PreferStandardClipSpaceYDirection = true,
                PreferDepthRangeZeroToOne = true
            });
            target = new OffscreenTarget(device, Width, Height);
            unread = new OffscreenTarget(device, Width / 30, Height / 30);
            renderer = new VeldridRenderer(device, (int)Width, (int)Height, target.Framebuffer.OutputDescription);
        }

        [OneTimeTearDown]
        public void DisposeDevice()
        {
            renderer?.Dispose();
            unread?.Dispose();
            target?.Dispose();
            device?.Dispose();
        }

        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(Path.GetTempPath(), "openrt-play-pacing-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }

        // Keys go down and up at their own times, as a player's do; some are early, some late, and some never come.
        private static readonly Input[] Inputs =
        {
            new(403, 0, true), new(430, 0, false), new(611, 1, true), new(640, 1, false),
            new(1188, 2, true), new(1330, 2, false), new(1797, 3, true), new(1822, 3, false),
            new(2231, 0, true), new(2260, 0, false), new(2733, 1, true), new(2760, 1, false)
        };

        // Plays the inputs as the game does: each step hands over what has happened since the one before, then updates, then draws.
        private Run Play(int stepsPerSecond, Action<Input> input, Action<double, double> update, Action<double> draw, ScoreProcessor scores, GameMode mode)
        {
            var judgments = new List<(HitResult, double, double)>();
            scores.Listen(mode, e => judgments.Add((e.Result, e.TimeOffset, e.Time)));
            var pictures = new List<RgbaPixel[]>();
            int next = 0;
            int steps = PlayMs * stepsPerSecond / 1000;
            for (int i = 0; i <= steps; i++)
            {
                double now = i * 1000.0 / stepsPerSecond;
                while (next < Inputs.Length && Inputs[next].TimeMs <= now) input(Inputs[next++]);
                update(now, 1000.0 / stepsPerSecond);

                bool pictured = Array.IndexOf(PictureTimesMs, (int)now) >= 0 && now == (int)now;
                renderer!.Begin((pictured ? target : unread)!.Framebuffer);
                draw(now);
                renderer.End(present: false);

                if (pictured)
                {
                    device!.WaitForIdle();
                    pictures.Add(target!.ReadPixels());
                }
            }
            device!.WaitForIdle();
            return new Run(judgments, pictures, steps);
        }

        private static void AssertTheSamePlay(Run fast, Run slow)
        {
            Assert.That(slow.Judgments, Has.Count.GreaterThanOrEqualTo(6), "the play judges hits and misses");
            Assert.That(slow.Judgments.Any(j => j.Result == HitResult.Miss), Is.True);
            Assert.That(slow.Judgments.Any(j => j.Result != HitResult.Miss), Is.True);
            Assert.That(fast.Judgments, Is.EqualTo(slow.Judgments));

            Assert.That(slow.Pictures, Has.Count.EqualTo(PictureTimesMs.Length));
            Assert.That(fast.Pictures, Has.Count.EqualTo(PictureTimesMs.Length));
            for (int i = 0; i < PictureTimesMs.Length; i++)
            {
                // Two levels of 255: fades summed over more steps round differently in the last bit.
                int differing = ScreenshotDiff.CountDifferent(slow.Pictures[i], fast.Pictures[i], (int)Width, (int)Height, tolerance: 2);
                Assert.That(differing, Is.Zero, $"picture at {PictureTimesMs[i]} ms");
            }
            Assert.That(slow.Pictures[0], Is.Not.EqualTo(slow.Pictures[1]), "the pictures show a play that moves");
        }

        private static BeatmapDifficulty LaneChart()
        {
            var chart = new BeatmapDifficulty { Name = "Pacing", KeyCount = 4, OverallDifficulty = 8 };
            foreach (var (time, column, endTime) in new[]
                     {
                         (400, 0, 0), (600, 1, 0), (900, 2, 0), (1200, 2, 1350), (1800, 3, 0), (2200, 0, 0),
                         (2650, 2, 0), (2750, 1, 0), (3400, 3, 0)
                     })
            {
                var note = new HitNote
                {
                    Column = (byte)column,
                    TypeString = endTime > 0 ? "hold" : "tap",
                    StartTime = TimeSpan.FromMilliseconds(time)
                };
                if (endTime > 0) note.EndTime = TimeSpan.FromMilliseconds(endTime);
                chart.Notes.Add(note);
            }
            return chart;
        }

        private Run PlayLanes(int stepsPerSecond)
        {
            var skins = new SkinManager(Path.Combine(folder, $"lanes-{stepsPerSecond}"));
            var scores = new ScoreProcessor();
            var mode = new VsrgGameMode(skins, new SilentSamples(), scores);
            var chart = LaneChart();
            var set = new BeatmapSet();
            set.Difficulties.Add(chart);
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = chart,
                PlaybackRate = 1.0,
                JudgeLevel = JudgeLevels.Standard,
                VsrgRulesetId = OrtrReplay.RulesetVsrgContinuous
            });

            return Play(stepsPerSecond,
                e =>
                {
                    long ticks = InputTiming.MillisecondsToTicks(e.TimeMs);
                    if (e.Down) mode.HandleColumnPress((byte)e.Lane, ticks);
                    else mode.HandleColumnRelease((byte)e.Lane, ticks);
                },
                (now, elapsed) =>
                {
                    mode.Update(now, elapsed);
                    mode.VsrgPlayfield.UpdateLayout((int)Width, (int)Height);
                },
                now => mode.Draw(renderer!, now),
                scores,
                GameMode.Vsrg);
        }

        private Run PlayTyping(int stepsPerSecond)
        {
            var skins = new SkinManager(Path.Combine(folder, $"typing-{stepsPerSecond}"));
            // Particles fly off at random, so two plays never show the same ones; their flight is tested on its own.
            skins.ParticlesEnabled.Value = false;
            var scores = new ScoreProcessor();
            using var playfield = new PlayfieldDrawable(skins, new SilentSamples(), scores)
            {
                RelativeSizeAxes = OpenRT.Framework.Graphics.Axes.Both,
                Size = System.Numerics.Vector2.One
            };
            string[] keys = { "A", "S", "D", "F" };
            var chart = new BeatmapDifficulty { Name = "Pacing" };
            foreach (var (time, key) in new[] { (400, "A"), (600, "S"), (900, "D"), (1200, "D"), (1800, "F"), (2200, "A"), (2650, "D"), (2750, "S"), (3400, "F") })
                chart.Notes.Add(new HitNote { Key = key, StartTime = ChartTime.FromMilliseconds(time), TypeString = "tap" });
            playfield.LoadDifficulty(chart);

            return Play(stepsPerSecond,
                e =>
                {
                    if (e.Down) playfield.HandleKeyDown(keys[e.Lane], e.TimeMs);
                    else playfield.HandleKeyUp(keys[e.Lane], e.TimeMs);
                },
                (now, elapsed) =>
                {
                    playfield.CurrentTrackTime = now;
                    playfield.Update(now, elapsed);
                    playfield.UpdateLayout(new System.Numerics.Vector2(Width, Height), System.Numerics.Vector2.Zero);
                },
                _ => playfield.Draw(renderer!),
                scores,
                GameMode.Typing);
        }

        [Test]
        public void ALanePlayIsTheSameAtEveryStepRate()
        {
            var fast = PlayLanes(FastRate);
            var slow = PlayLanes(SlowRate);

            Assert.That(fast.Steps, Is.EqualTo(PlayMs * FastRate / 1000));
            AssertTheSamePlay(fast, slow);
        }

        [Test]
        public void ATypingKeyboardPlayIsTheSameAtEveryStepRate()
        {
            AssertTheSamePlay(PlayTyping(FastRate), PlayTyping(SlowRate));
        }
    }
}
