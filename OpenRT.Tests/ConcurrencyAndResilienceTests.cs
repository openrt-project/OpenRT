using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Input;
using OpenRT.Skinning;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ConcurrencyAndResilienceTests
    {
        [TestCase(null)]
        [TestCase(7)]
        public void TestPlayfieldConcurrentJudgmentAndEnumerationChaos(int? rhythmJudgeLevel)
        {
            var skinManager = new SkinManager("TestSkins");
            var audioManager = new AudioManager();
            var scoreProcessor = new ScoreProcessor { RhythmJudgeLevel = rhythmJudgeLevel };
            var playfield = new PlayfieldDrawable(skinManager, audioManager, scoreProcessor);

            var diff = new BeatmapDifficulty { Name = "ChaosTest", OverallDifficulty = 8.0 };
            for (int i = 0; i < 50; i++)
            {
                diff.Notes.Add(new HitNote { Key = "A", StartTime = ChartTime.FromMilliseconds(i * 100), TypeString = "tap" });
            }
            playfield.LoadDifficulty(diff);

            using var cts = new CancellationTokenSource();
            var token = cts.Token;

            // Dedicated threads prevent ThreadPool starvation on 2-vCPU runners, and passing
            // CancellationToken.None to StartNew ensures workers exit their loops cleanly instead
            // of transitioning to Canceled before starting when the timer fires.
            var task1 = Task.Factory.StartNew(() =>
            {
                int step = 0;
                while (!token.IsCancellationRequested)
                {
                    double time = step * 10.0;
                    scoreProcessor.ApplyJudgment((HitResult)((step % 6) + 1), 5.0, time, "A");
                    playfield.HandleKeyDown("A", time);
                    playfield.HandleKeyUp("A", time);
                    playfield.Update(time, 1.0);
                    step++;
                    Thread.SpinWait(50);
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

            // Worker 2: Rapidly simulate state resets and beatmap loads
            var task2 = Task.Factory.StartNew(() =>
            {
                while (!token.IsCancellationRequested)
                {
                    playfield.LoadDifficulty(diff);
                    Thread.Sleep(5);
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

            // Worker 3: High-frequency input enqueueing/dequeuing
            var inputQueue = new InputEventQueue();
            var task3 = Task.Factory.StartNew(() =>
            {
                var keys = new List<TimestampedKeyEvent>();
                var mouse = new List<TimestampedMouseEvent>();
                var scroll = new List<TimestampedScrollEvent>();

                while (!token.IsCancellationRequested)
                {
                    inputQueue.EnqueueKey(Key.A, true, ModifierKeys.None, 100.0);
                    inputQueue.EnqueueMouse(MouseButton.Left, true, System.Numerics.Vector2.Zero, 100.0);
                    inputQueue.DequeueAll(keys, mouse, scroll);
                    Thread.Yield();
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

            cts.CancelAfter(TimeSpan.FromSeconds(2));

            Assert.DoesNotThrowAsync(async () =>
            {
                await Task.WhenAll(task1, task2, task3);
            });
        }
    }
}
