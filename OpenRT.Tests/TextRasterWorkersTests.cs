using System.Collections.Concurrent;
using NUnit.Framework;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class TextRasterWorkersTests
    {
        private static int WaitMs => (int)HangGuard.Limit.TotalMilliseconds;

        private readonly List<TextRasterWorkers> created = new();
        private readonly ConcurrentQueue<string> logged = new();

        [SetUp]
        public void ForgetLoggedLines() => logged.Clear();

        [TearDown]
        public void DisposeWorkers()
        {
            foreach (var workers in created) workers.Dispose();
            created.Clear();
        }

        private static TextJob Spec(string text) => new(new TextLineSpec(text, 16f, FontFace.Text, FontWeight.Regular, false));

        private static RasterisedLine Line(int width = 10, int height = 4) =>
            new(new byte[width * height * 4], width, height, new TextMetrics(width, height, height - 1, height - 2), "line");

        private TextRasterWorkers Workers(Func<TextJob, RasterisedLine> rasterise, int threads = 1, int maxPending = 64, int maxReady = 16)
        {
            var workers = new TextRasterWorkers(rasterise, threads, maxPending, maxReady, logged.Enqueue);
            created.Add(workers);
            return workers;
        }

        private static UploadBudget FrameBudget(out int share, int queued, long frame = 1)
        {
            var budget = new UploadBudget();
            share = budget.Join(frame, queued);
            return budget;
        }

        private static bool WaitFor(Func<bool> condition)
        {
            HangGuard.Until(condition, "the text workers");
            return true;
        }

        [Test]
        public void ARequestedLineIsRasterisedOnAWorkerAndHandedOverOnce()
        {
            var calls = new List<string>();
            var workers = Workers(spec => { lock (calls) calls.Add(spec.Spec.Text); return Line(); });
            workers.BeginFrame();

            Assert.That(workers.Request(Spec("title").Key, Spec("title")), Is.True);
            Assert.That(WaitFor(() => workers.ReadyCount == 1), Is.True);

            var accepted = new List<string>();
            var budget = FrameBudget(out int share, workers.ReadyCount);
            int handed = workers.Upload(budget, share, (key, line) => accepted.Add(key));

            Assert.That(handed, Is.EqualTo(1));
            Assert.That(accepted, Is.EqualTo(new[] { Spec("title").Key }));
            Assert.That(workers.Pending, Is.EqualTo(0), "handing a line over completes its request");
            Assert.That(calls, Is.EqualTo(new[] { "title" }));
        }

        [Test]
        public void ALineAskedForOnEveryFrameIsRasterisedOnce()
        {
            int calls = 0;
            var gate = new ManualResetEventSlim(false);
            var workers = Workers(spec => { Interlocked.Increment(ref calls); gate.Wait(WaitMs); return Line(); });

            for (int frame = 0; frame < 20; frame++)
            {
                workers.BeginFrame();
                workers.Request(Spec("same").Key, Spec("same"));
                workers.Request(Spec("same").Key, Spec("same"));
            }
            gate.Set();
            Assert.That(WaitFor(() => workers.ReadyCount == 1), Is.True);

            Assert.That(Volatile.Read(ref calls), Is.EqualTo(1));
            Assert.That(workers.Pending, Is.EqualTo(1));
        }

        [Test]
        public void ALineThatScrolledAwayIsDroppedBeforeAWorkerStartsIt()
        {
            var calls = new ConcurrentQueue<string>();
            var started = new ManualResetEventSlim(false);
            var release = new ManualResetEventSlim(false);
            var workers = Workers(spec =>
            {
                calls.Enqueue(spec.Spec.Text);
                if (spec.Spec.Text == "busy")
                {
                    started.Set();
                    release.Wait(WaitMs);
                }
                return Line();
            });
            workers.BeginFrame();
            workers.Request(Spec("busy").Key, Spec("busy"));
            HangGuard.Wait(started, "a worker to take a line");

            workers.Request(Spec("scrolled away").Key, Spec("scrolled away"));
            workers.Request(Spec("kept").Key, Spec("kept"));
            workers.BeginFrame();
            workers.Request(Spec("kept").Key, Spec("kept"));
            workers.BeginFrame();
            workers.Request(Spec("kept").Key, Spec("kept"));
            release.Set();

            Assert.That(WaitFor(() => workers.ReadyCount == 2), Is.True);
            Assert.That(calls, Is.EquivalentTo(new[] { "busy", "kept" }), "the dropped line never reached a worker");
            Assert.That(workers.Pending, Is.EqualTo(2));
        }

        [Test]
        public void TheNewestLineGoesFirst()
        {
            var calls = new ConcurrentQueue<string>();
            var started = new ManualResetEventSlim(false);
            var release = new ManualResetEventSlim(false);
            var workers = Workers(spec =>
            {
                calls.Enqueue(spec.Spec.Text);
                if (spec.Spec.Text == "busy")
                {
                    started.Set();
                    release.Wait(WaitMs);
                }
                return Line();
            });
            workers.BeginFrame();
            workers.Request(Spec("busy").Key, Spec("busy"));
            HangGuard.Wait(started, "a worker to take a line");

            workers.Request(Spec("older").Key, Spec("older"));
            workers.Request(Spec("newer").Key, Spec("newer"));
            release.Set();

            Assert.That(WaitFor(() => workers.ReadyCount == 3), Is.True);
            Assert.That(calls.ToArray(), Is.EqualTo(new[] { "busy", "newer", "older" }), "the rows that just came into view are drawn first");
        }

        [Test]
        public void ALineOfHigherRankGoesBeforeANewerOne()
        {
            var calls = new ConcurrentQueue<string>();
            var started = new ManualResetEventSlim(false);
            var release = new ManualResetEventSlim(false);
            var workers = Workers(spec =>
            {
                calls.Enqueue(spec.Spec.Text);
                if (spec.Spec.Text == "busy")
                {
                    started.Set();
                    release.Wait(WaitMs);
                }
                return Line();
            });
            workers.BeginFrame();
            workers.Request(Spec("busy").Key, Spec("busy"));
            HangGuard.Wait(started, "a worker to take a line");

            workers.Request(Spec("top row").Key, Spec("top row"), rank: 0);
            workers.Request(Spec("lower row").Key, Spec("lower row"), rank: -5);
            workers.Request(Spec("selected").Key, Spec("selected"), rank: 1000);
            release.Set();

            Assert.That(WaitFor(() => workers.ReadyCount == 4), Is.True);
            Assert.That(calls.ToArray(), Is.EqualTo(new[] { "busy", "selected", "top row", "lower row" }));
        }

        [Test]
        public void ACutLineIsRequestedUnderItsOwnKeyAndAskedForOnce()
        {
            var jobs = new ConcurrentQueue<TextJob>();
            var workers = Workers(job => { jobs.Enqueue(job); return Line(); });
            var cut = new TextJob(Spec("A long title").Spec, MaxWidth: 120f);
            workers.BeginFrame();

            Assert.That(cut.IsFitted, Is.True);
            Assert.That(cut.Key, Is.Not.EqualTo(Spec("A long title").Key));
            Assert.That(cut.Key, Is.Not.EqualTo(new TextJob(Spec("A long title").Spec, MaxWidth: 90f).Key));
            Assert.That(cut.Key, Is.Not.EqualTo(new TextJob(Spec("A long title").Spec, MaxWidth: 120f, KeepEnd: true).Key));
            workers.Request(cut.Key, cut);
            workers.Request(cut.Key, cut);
            Assert.That(WaitFor(() => workers.ReadyCount == 1), Is.True);

            Assert.That(jobs.Single(), Is.EqualTo(cut), "the worker gets the width to cut to");
        }

        [Test]
        public void ANewLineIsRefusedWhileTheQueueIsFull()
        {
            var started = new ManualResetEventSlim(false);
            var release = new ManualResetEventSlim(false);
            var workers = Workers(spec =>
            {
                started.Set();
                release.Wait(WaitMs);
                return Line();
            }, maxPending: 3);
            workers.BeginFrame();

            Assert.That(workers.Request(Spec("a").Key, Spec("a")), Is.True);
            HangGuard.Wait(started, "a worker to take a line");
            Assert.That(workers.Request(Spec("b").Key, Spec("b")), Is.True);
            Assert.That(workers.Request(Spec("c").Key, Spec("c")), Is.True);
            Assert.That(workers.Request(Spec("d").Key, Spec("d")), Is.False, "the line being drawn counts towards the bound");
            Assert.That(workers.Request(Spec("b").Key, Spec("b")), Is.True, "a line already pending is still accepted");
            Assert.That(workers.Pending, Is.EqualTo(3));
            release.Set();
        }

        [Test]
        public void WorkersPauseWhileTooManyFinishedLinesWaitForTheirUpload()
        {
            int calls = 0;
            var workers = Workers(spec => { Interlocked.Increment(ref calls); return Line(); }, maxReady: 2);
            workers.BeginFrame();
            for (int i = 0; i < 6; i++) workers.Request(Spec($"line {i}").Key, Spec($"line {i}"));

            Assert.That(WaitFor(() => workers.ReadyCount == 2), Is.True);
            Thread.Sleep(150);

            Assert.That(Volatile.Read(ref calls), Is.EqualTo(2), "no pixels pile up beyond the bound");

            var budget = FrameBudget(out int share, workers.ReadyCount);
            workers.Upload(budget, share, (key, line) => { });
            Assert.That(WaitFor(() => Volatile.Read(ref calls) > 2), Is.True, "uploading lets the workers go on");
        }

        [Test]
        public void AnUploadStopsAtItsLimitAndTheBudget()
        {
            var workers = Workers(spec => Line(width: 100, height: 100), threads: 2);
            workers.BeginFrame();
            for (int i = 0; i < 5; i++) workers.Request(Spec($"line {i}").Key, Spec($"line {i}"));
            Assert.That(WaitFor(() => workers.ReadyCount == 5), Is.True);

            var limited = FrameBudget(out _, 5);
            Assert.That(workers.Upload(limited, 2, (key, line) => { }), Is.EqualTo(2), "the caller's share limits the frame");

            var budget = new UploadBudget(maxCount: 32, maxPixels: 15_000);
            budget.Join(2, 3);
            Assert.That(workers.Upload(budget, 10, (key, line) => { }), Is.EqualTo(1), "10,000 pixels each against a 15,000 pixel cap: the first always goes up, the second does not fit");
            Assert.That(workers.ReadyCount, Is.EqualTo(2));
        }

        [Test]
        public void ALineThatFailsIsLoggedOnceAndNotRequestedAgain()
        {
            int calls = 0;
            var workers = Workers(spec =>
            {
                Interlocked.Increment(ref calls);
                throw new InvalidOperationException("broken glyph");
            });
            workers.BeginFrame();
            var spec = Spec("broken");

            Assert.That(workers.Request(spec.Key, spec), Is.True);
            // Completing the request is the worker's last step, after it has remembered and logged the failure.
            Assert.That(WaitFor(() => workers.Pending == 0), Is.True);
            Assert.That(workers.HasFailed(spec.Key), Is.True);
            for (int frame = 0; frame < 10; frame++)
            {
                workers.BeginFrame();
                Assert.That(workers.Request(spec.Key, spec), Is.False, "a failed line is not queued again");
            }
            Thread.Sleep(100);

            Assert.That(Volatile.Read(ref calls), Is.EqualTo(1));
            Assert.That(logged, Has.Count.EqualTo(1));
            Assert.That(logged.Single(), Does.StartWith("[ERROR] ERR_UI_TEXT_RASTER_FAILED:").And.Contain("broken glyph"));
            Assert.That(workers.Pending, Is.EqualTo(0));
        }

        [Test]
        public void AFailureTheDrawThreadReportsIsLoggedOnceAndRefusesTheLine()
        {
            var workers = Workers(spec => Line());
            var spec = Spec("too wide");

            workers.ReportFailure(spec.Key, "ERR_UI_TEXT_RASTER_FAILED", new InvalidOperationException("texture too large"));
            workers.ReportFailure(spec.Key, "ERR_UI_TEXT_RASTER_FAILED", new InvalidOperationException("texture too large"));

            Assert.That(workers.HasFailed(spec.Key), Is.True);
            Assert.That(workers.Request(spec.Key, spec), Is.False);
            Assert.That(logged.Single(), Does.StartWith("[ERROR] ERR_UI_TEXT_RASTER_FAILED:").And.Contain("texture too large"));
        }

        [Test]
        public void ALineThatFailedWhileQueuedIsNotTriedByAWorker()
        {
            int attempts = 0;
            var started = new ManualResetEventSlim(false);
            var release = new ManualResetEventSlim(false);
            var workers = Workers(spec =>
            {
                if (spec.Spec.Text == "busy")
                {
                    started.Set();
                    release.Wait(WaitMs);
                    return Line();
                }
                Interlocked.Increment(ref attempts);
                return Line();
            });
            workers.BeginFrame();
            workers.Request(Spec("busy").Key, Spec("busy"));
            HangGuard.Wait(started, "a worker to take a line");
            workers.Request(Spec("doomed").Key, Spec("doomed"));

            workers.ReportFailure(Spec("doomed").Key, "ERR_UI_TEXT_RASTER_FAILED", new InvalidOperationException("x"));
            release.Set();

            Assert.That(WaitFor(() => workers.ReadyCount == 1 && workers.Pending == 1), Is.True, "the doomed request was completed without being drawn");
            Assert.That(Volatile.Read(ref attempts), Is.EqualTo(0));
        }

        [Test]
        public void AFailureOfOneLineLeavesTheWorkerGoingForTheOthers()
        {
            var workers = Workers(spec => spec.Spec.Text == "broken" ? throw new InvalidOperationException("x") : Line());
            workers.BeginFrame();
            workers.Request(Spec("broken").Key, Spec("broken"));
            workers.Request(Spec("fine").Key, Spec("fine"));

            Assert.That(WaitFor(() => workers.ReadyCount == 1 && workers.HasFailed(Spec("broken").Key)), Is.True);
        }

        [Test]
        public void ALineThatCannotBeUploadedIsLoggedOnceAndLeftUndrawn()
        {
            var workers = Workers(spec => Line());
            workers.BeginFrame();
            var spec = Spec("rejected");
            workers.Request(spec.Key, spec);
            Assert.That(WaitFor(() => workers.ReadyCount == 1), Is.True);

            var budget = FrameBudget(out int share, 1);
            workers.Upload(budget, share, (key, line) => throw new InvalidOperationException("device lost"));

            Assert.That(logged.Single(), Does.StartWith("[ERROR] ERR_UI_TEXT_UPLOAD_FAILED:").And.Contain("device lost"));
            Assert.That(workers.HasFailed(spec.Key), Is.True);
            Assert.That(workers.Request(spec.Key, spec), Is.False);
            Assert.That(workers.Pending, Is.EqualTo(0));
        }

        [Test]
        public void ALogLineNamesTheLineWithoutCarryingAWholeTitle()
        {
            var workers = Workers(spec => throw new InvalidOperationException("x"));
            workers.BeginFrame();
            var spec = Spec(new string('a', 300));
            workers.Request(spec.Key, spec);

            Assert.That(WaitFor(() => !logged.IsEmpty), Is.True);

            Assert.That(logged.Single().Length, Is.LessThan(150));
        }

        [Test]
        public void NothingIsAcceptedAfterDispose()
        {
            var workers = Workers(spec => Line());
            workers.Dispose();

            Assert.That(workers.Request(Spec("late").Key, Spec("late")), Is.False);
            Assert.That(workers.ReadyCount, Is.EqualTo(0));
        }

        [Test]
        public void DisposeStopsAWorkerThatIsStillDrawing()
        {
            var started = new ManualResetEventSlim(false);
            var release = new ManualResetEventSlim(false);
            var workers = Workers(spec =>
            {
                started.Set();
                release.Wait(WaitMs);
                return Line();
            });
            workers.BeginFrame();
            workers.Request(Spec("slow").Key, Spec("slow"));
            HangGuard.Wait(started, "a worker to take a line");

            release.Set();
            workers.Dispose();

            Assert.That(WaitFor(() => workers.ReadyCount == 0), Is.True, "a line finished after Dispose is not kept");
        }
    }
}
