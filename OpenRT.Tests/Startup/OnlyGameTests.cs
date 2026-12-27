using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Configuration;
using OpenRT.Startup;

namespace OpenRT.Tests.Startup
{
    /// <summary>One running game for each data folder: who gets it, what a second start does, and what a game that ended leaves behind.</summary>
    [TestFixture]
    [NonParallelizable]
    public class OnlyGameTests
    {
        private string root = null!;
        private string folder = null!;
        private List<string> log = null!;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-once-" + Guid.NewGuid().ToString("N"));
            folder = Directory.CreateDirectory(Path.Combine(root, "data")).FullName;
            log = new List<string>();
        }

        [TearDown]
        public void TearDown() => Directory.Delete(root, recursive: true);

        // ---------------------------------------------------------------- the lock

        [Test]
        public void ASecondHolderIsRefusedUntilTheFirstIsGone()
        {
            using var first = new DataFolderLock(folder);
            using var second = new DataFolderLock(folder);

            Assert.That(first.TryTake(), Is.EqualTo(LockResult.Taken));
            Assert.That(second.TryTake(), Is.EqualTo(LockResult.Held));
            Assert.That(first.TryTake(), Is.EqualTo(LockResult.Taken), "a refused holder must not take the lock from the first");
            first.Dispose();
            Assert.That(second.TryTake(), Is.EqualTo(LockResult.Taken));
        }

        [Test]
        public void GamesWithFoldersOfTheirOwnRunSideBySide()
        {
            string other = Directory.CreateDirectory(Path.Combine(root, "other")).FullName;
            using var first = OnlyGame.Enter(folder, new ShowRequests(), log.Add);
            using var second = OnlyGame.Enter(other, new ShowRequests(), log.Add);

            Assert.That(first.Result, Is.EqualTo(StartResult.Open));
            Assert.That(second.Result, Is.EqualTo(StartResult.Open));
            Assert.That(ShowChannel.NameOf(other), Is.Not.EqualTo(ShowChannel.NameOf(folder)));
            Assert.That(log, Is.Empty);
        }

        [Test]
        public void AFolderReachedThroughALinkIsTheSameFolder()
        {
            // The link stands above the data folder, so the folder's own entry is no link.
            string link = Path.Combine(Path.GetTempPath(), "openrt-once-link-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateSymbolicLink(link, root);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                Assert.Ignore($"links cannot be made here: {ex.Message}");
            }
            try
            {
                AssertTheSameFolder(Path.Combine(link, "data"));
            }
            finally
            {
                Directory.Delete(link);
            }
        }

        [Test]
        public void AnotherSpellingIsTheSameFolder()
        {
            AssertTheSameFolder(Path.Combine(root, "data", "..", "data") + Path.DirectorySeparatorChar);
            if (OperatingSystem.IsWindows()) AssertTheSameFolder(folder.ToUpperInvariant());
        }

        private void AssertTheSameFolder(string spelling)
        {
            using var first = new DataFolderLock(folder);
            using var second = new DataFolderLock(spelling);
            Assert.That(first.TryTake(), Is.EqualTo(LockResult.Taken));
            Assert.That(second.TryTake(), Is.EqualTo(LockResult.Held));
            Assert.That(ShowChannel.NameOf(spelling), Is.EqualTo(ShowChannel.NameOf(folder)));
        }

        [Test]
        public void OfManyStartsAtTheSameMomentExactlyOneWins()
        {
            const int Starts = 8, Rounds = 100;
            for (int round = 0; round < Rounds; round++)
            {
                using var together = new Barrier(Starts);
                var locks = Enumerable.Range(0, Starts).Select(_ => new DataFolderLock(folder)).ToArray();
                var results = new LockResult[Starts];
                var starts = Enumerable.Range(0, Starts).Select(i => new Thread(() =>
                {
                    together.SignalAndWait();
                    results[i] = locks[i].TryTake();
                })).ToList();
                starts.ForEach(start => start.Start());
                starts.ForEach(start => start.Join());

                Assert.That(results.Count(r => r == LockResult.Taken), Is.EqualTo(1), $"round {round}");
                Assert.That(results.Count(r => r == LockResult.Held), Is.EqualTo(Starts - 1), $"round {round}");
                foreach (var held in locks) held.Dispose();
            }
        }

        [Test]
        public void OfTwoProcessesThatStartAtTheSameMomentExactlyOneWins()
        {
            using var one = HelperProcess.ToHold(folder);
            using var other = HelperProcess.ToHold(folder);
            Assert.That(one.ReadLine(), Is.EqualTo("ready"));
            Assert.That(other.ReadLine(), Is.EqualTo("ready"));

            one.WriteLine();
            other.WriteLine();
            var results = new[] { one.ReadLine(), other.ReadLine() };

            Assert.That(results.Count(r => r == nameof(StartResult.Open)), Is.EqualTo(1), string.Join(", ", results));
            foreach (var start in new[] { one, other })
            {
                start.WriteLine();
                Assert.That(start.ReadToEnd().ExitCode, Is.Zero);
            }
        }

        [Test]
        public void AKilledGameLeavesNothingInTheWay()
        {
            using var killed = HelperProcess.ToHold(folder);
            killed.ReadLine();
            killed.WriteLine();
            Assert.That(killed.ReadLine(), Is.EqualTo(nameof(StartResult.Open)));
            using (var refused = new DataFolderLock(folder)) Assert.That(refused.TryTake(), Is.EqualTo(LockResult.Held));

            killed.Kill();

            var requests = new ShowRequests();
            using var next = OnlyGame.Enter(folder, requests, log.Add);
            Assert.That(next.Result, Is.EqualTo(StartResult.Open));
            // Windows takes back the files and pipes of a process a moment after its end. The game waits for them and logs it.
            if (!OperatingSystem.IsWindows())
                Assert.That(log, Is.Empty, "neither the file nor the channel of the killed game may be in the way");
            // The channel is this game's now, not what the killed one left of it.
            var asked = AskUntilReached();
            HangGuard.Wait("an answer", asked);
            Assert.That(asked.Result, Is.EqualTo(ShowAnswer.Starting));
        }

        // A power cut leaves the file, and so does copying the folder to another computer.
        [Test]
        public void AFileThatNobodyHoldsSaysNothing()
        {
            File.WriteAllText(Path.Combine(folder, DataFolderLock.FileName), "left by another computer");
            using var game = OnlyGame.Enter(folder, new ShowRequests(), log.Add);

            Assert.That(game.Result, Is.EqualTo(StartResult.Open));
            Assert.That(log, Is.Empty);
        }

        [Test]
        public void AFolderThatTakesNoLockFileOpensTheGameAndSaysWhy()
        {
            // A folder of that name refuses the file as a folder without the right to write does, on every system.
            Directory.CreateDirectory(Path.Combine(folder, DataFolderLock.FileName));

            for (int start = 1; start <= 2; start++)
            {
                using var game = OnlyGame.Enter(folder, new ShowRequests(), log.Add);
                Assert.That(game.Result, Is.EqualTo(StartResult.Open));
                Assert.That(log, Has.Count.EqualTo(start));
                Assert.That(log[^1], Does.Contain("ERR_GAME_LOCK_UNAVAILABLE").And.Contain(folder));
            }
        }

        // On Linux and Macs a lock needs only the right to read, so a file that others may read lets them keep the game from starting.
        [Test]
        public void OtherUsersCannotOpenTheLockFile([Values] bool thereAlready)
        {
            if (OperatingSystem.IsWindows())
            {
                Assert.Ignore("Windows takes the rights from the folder.");
                return;
            }
            string file = Path.Combine(folder, DataFolderLock.FileName);
            if (thereAlready)
            {
                File.WriteAllText(file, "");
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            }
            using var game = new DataFolderLock(folder);
            Assert.That(game.TryTake(), Is.EqualTo(LockResult.Taken));

            Assert.That(File.GetUnixFileMode(file), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
        }

        [Test]
        public void AFileSystemWithoutLocksIsNoticed()
        {
            // Two that share the file stand for one whose locks do nothing: both get it.
            using var game = new DataFolderLock(folder,
                path => new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite));

            Assert.That(game.TryTake(), Is.EqualTo(LockResult.Unavailable));
            Assert.That(game.Problem, Does.Contain("no locks"));
        }

        // ---------------------------------------------------------------- what a second start does

        // A clock that only the pauses of the second start move, with something to happen at a pause.
        private sealed class Script
        {
            private readonly Dictionary<int, Action> at = new();
            public TimeSpan Now { get; private set; }
            public int Pauses { get; private set; }
            public LockResult Folder { get; set; } = LockResult.Held;
            public Func<Task<ShowAnswer>> Answer { get; set; } = () => Task.FromResult(ShowAnswer.NotReached);

            public Script At(int pause, Action happens)
            {
                at[pause] = happens;
                return this;
            }

            public StartResult Run() => OnlyGame.Decide(() => Folder, _ => Answer(), () => Now, pause =>
            {
                Now += pause;
                if (at.TryGetValue(++Pauses, out var happens)) happens();
            });
        }

        private static Func<Task<ShowAnswer>> Always(ShowAnswer answer) => () => Task.FromResult(answer);

        private static readonly Func<Task<ShowAnswer>> Never = () => new TaskCompletionSource<ShowAnswer>().Task;

        [Test]
        public void AStartInAFreeFolderAsksNobodyAndDoesNotWait()
        {
            var script = new Script { Folder = LockResult.Taken, Answer = () => throw new InvalidOperationException("asked") };

            Assert.That(script.Run(), Is.EqualTo(StartResult.Open));
            Assert.That(script.Pauses, Is.Zero);
        }

        [Test]
        public void AGameThatShowsItsWindowEndsTheSecondStart()
        {
            var script = new Script { Answer = Always(ShowAnswer.Shown) };

            Assert.That(script.Run(), Is.EqualTo(StartResult.ShownInstead));
            Assert.That(script.Pauses, Is.EqualTo(1));
        }

        [Test]
        public void AGameThatClosesIsWaitedForAndTheNextOneOpens()
        {
            var script = new Script { Answer = Always(ShowAnswer.Closing) };
            // Longer than a game may leave the wish unanswered.
            int last = (int)(TimeSpan.FromMinutes(1) / OnlyGame.LookEvery);
            script.At(last, () => script.Folder = LockResult.Taken);

            Assert.That(script.Run(), Is.EqualTo(StartResult.Open));
            Assert.That(script.Pauses, Is.EqualTo(last));
        }

        [Test]
        public void AGameThatIsStillStartingIsAskedUntilItHasItsWindow()
        {
            var script = new Script { Answer = Always(ShowAnswer.Starting) };
            script.At((int)(TimeSpan.FromMinutes(1) / OnlyGame.LookEvery), () => script.Answer = Always(ShowAnswer.Shown));

            Assert.That(script.Run(), Is.EqualTo(StartResult.ShownInstead));
        }

        [Test]
        public void AGameThatOpenedWhileTheSecondStartWaitedIsTheOneToShow()
        {
            var script = new Script { Answer = Always(ShowAnswer.Closing) };
            int opened = (int)(TimeSpan.FromMinutes(1) / OnlyGame.LookEvery);
            var answer = new TaskCompletionSource<ShowAnswer>();
            script.At(opened, () => script.Answer = () => answer.Task)
                .At(opened + 20, () => answer.SetResult(ShowAnswer.Shown));

            Assert.That(script.Run(), Is.EqualTo(StartResult.ShownInstead));
        }

        [Test]
        public void AGameThatHangsIsReportedSoon()
        {
            var script = new Script { Answer = Never };

            Assert.That(script.Run(), Is.EqualTo(StartResult.NotAnswering));
            Assert.That(script.Now, Is.EqualTo(OnlyGame.AnswerLimit));
        }

        // It runs in another Windows session or on another computer, or its channel is blocked.
        [Test]
        public void AGameThatCannotBeReachedIsReportedAsSoon()
        {
            var script = new Script { Answer = Always(ShowAnswer.NotReached) };

            Assert.That(script.Run(), Is.EqualTo(StartResult.NotAnswering));
            Assert.That(script.Now, Is.EqualTo(OnlyGame.AnswerLimit));
        }

        [Test]
        public void AClosingGameThatIsNotReachedForAMomentIsStillWaitedFor()
        {
            int asked = 0;
            var script = new Script { Answer = () => Task.FromResult(++asked % 100 == 0 ? ShowAnswer.Closing : ShowAnswer.NotReached) };
            script.At((int)(TimeSpan.FromMinutes(1) / OnlyGame.LookEvery), () => script.Folder = LockResult.Taken);

            Assert.That(script.Run(), Is.EqualTo(StartResult.Open));
        }

        [TestCase(nameof(ShowAnswer.Closing))]
        [TestCase(nameof(ShowAnswer.Starting))]
        public void AGameThatNeverEndsIsReportedOnceAClosingGameWouldHaveEnded(string answer)
        {
            var script = new Script { Answer = Always(Enum.Parse<ShowAnswer>(answer)) };

            Assert.That(script.Run(), Is.EqualTo(StartResult.NotAnswering));
            Assert.That(script.Now, Is.EqualTo(OnlyGame.WaitLimit));
        }

        [Test]
        public void AClosingGameHasEndedBeforeTheSecondStartGivesUp()
        {
            using var game = new Game(new StorageLocation(folder, StorageKind.Temporary));

            Assert.That(OnlyGame.WaitLimit, Is.GreaterThan(game.HideLimit + game.ClosingLimit));
        }

        // ---------------------------------------------------------------- the way to the running game

        [Test]
        public void AWishIsGrantedOnTheThreadThatTakesIt()
        {
            var requests = new ShowRequests();
            requests.Take(() => Assert.Fail("nobody has asked"));
            using var channel = new ShowChannel(folder, requests, log.Add);
            var first = ShowChannel.Ask(folder, CancellationToken.None);
            var second = ShowChannel.Ask(folder, CancellationToken.None);

            var shownOn = new List<Thread>();
            HangGuard.Until(() =>
            {
                requests.Take(() => shownOn.Add(Thread.CurrentThread));
                return first.IsCompleted && second.IsCompleted;
            }, "both to be answered");

            Assert.That(first.Result, Is.EqualTo(ShowAnswer.Shown));
            Assert.That(second.Result, Is.EqualTo(ShowAnswer.Shown));
            Assert.That(shownOn, Is.Not.Empty.And.All.SameAs(Thread.CurrentThread));
            Assert.That(shownOn, Has.Count.LessThanOrEqualTo(2));
        }

        [Test]
        public void AGameThatBeginsToCloseAnswersThoseWhoWaitAndThoseWhoComeLater()
        {
            var requests = new ShowRequests();
            requests.Take(() => { });
            using var channel = new ShowChannel(folder, requests, log.Add);
            var waiting = requests.Ask();
            Assert.That(waiting.IsCompleted, Is.False);

            requests.Close();
            var later = ShowChannel.Ask(folder, CancellationToken.None);
            HangGuard.Wait("the answers", waiting, later);

            Assert.That(waiting.Result, Is.EqualTo(ShowAnswer.Closing));
            Assert.That(later.Result, Is.EqualTo(ShowAnswer.Closing));
        }

        [Test]
        public void AStartThatGivesUpWaitingDoesNotCloseTheChannelForOthers()
        {
            var requests = new ShowRequests();
            requests.Take(() => { });
            using var channel = new ShowChannel(folder, requests, log.Add);
            using (var leaving = new CancellationTokenSource())
            {
                var gone = ShowChannel.Ask(folder, leaving.Token);
                Assert.That(gone.IsCompleted, Is.False);
                leaving.Cancel();
                HangGuard.Wait("the start to give up", gone);
                Assert.That(gone.Result, Is.EqualTo(ShowAnswer.NotReached));
            }

            var other = ShowChannel.Ask(folder, CancellationToken.None);
            HangGuard.Until(() =>
            {
                requests.Take(() => { });
                return other.IsCompleted;
            }, "the other start to be answered");
            Assert.That(other.Result, Is.EqualTo(ShowAnswer.Shown));
        }

        [Test]
        public void MoreStartsThanTheGameAnswersAtOnceDoNotCloseTheChannel()
        {
            var requests = new ShowRequests();
            requests.Take(() => { });
            using var channel = new ShowChannel(folder, requests, log.Add);
            using (var leaving = new CancellationTokenSource())
            {
                // The window's thread hangs meanwhile, so none is answered.
                var gone = Enumerable.Range(0, 5 * ShowChannel.AnswersAtOnce).Select(_ => ShowChannel.Ask(folder, leaving.Token)).ToArray();
                HangGuard.Wait("the game to be asked", Task.Run(async () =>
                {
                    while (!requests.IsAsked) await Task.Delay(5);
                }));
                leaving.Cancel();
                HangGuard.Wait("the starts to give up", gone);
            }

            Task<ShowAnswer> next = AskUntilReached();
            HangGuard.Until(() =>
            {
                requests.Take(() => { });
                return next.IsCompleted;
            }, "the next start to be answered");
            Assert.That(next.Result, Is.EqualTo(ShowAnswer.Shown));
        }

        [Test]
        public void StartsThatWaitForTheirTurnAreAllAnsweredWithoutAskingAgain()
        {
            if (OperatingSystem.IsWindows())
            {
                Assert.Ignore("On Windows a start waits in no line: it finds no free pipe and asks again.");
                return;
            }
            var requests = new ShowRequests();
            requests.Take(() => { });
            using var channel = new ShowChannel(folder, requests, log.Add);
            for (int round = 1; round <= 50; round++)
            {
                var asked = Enumerable.Range(0, 5 * ShowChannel.AnswersAtOnce).Select(_ => ShowChannel.Ask(folder, CancellationToken.None)).ToArray();
                HangGuard.Until(() =>
                {
                    requests.Take(() => { });
                    return asked.All(start => start.IsCompleted);
                }, "every start to be answered");
                Assert.That(asked.Select(start => start.Result), Is.All.EqualTo(ShowAnswer.Shown), $"round {round}");
            }
        }

        // As a second start does: every pipe of the game can be taken for a moment.
        private async Task<ShowAnswer> AskUntilReached()
        {
            ShowAnswer answer;
            while ((answer = await ShowChannel.Ask(folder, CancellationToken.None)) == ShowAnswer.NotReached) await Task.Delay(5);
            return answer;
        }

        [Test]
        public void TheSocketLiesInTheRuntimeFolderOnlyWhereThatIsThePlayersAlone()
        {
            if (!OperatingSystem.IsLinux())
            {
                Assert.Ignore("Only a Linux desktop has the folder.");
                return;
            }
            const UnixFileMode Mine = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            // Not below the test's own folder, whose long name leaves a socket little room.
            string runtime = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "rt-" + Guid.NewGuid().ToString("N")[..8])).FullName;
            string plainFile = Path.Combine(root, "file");
            File.WriteAllText(plainFile, "");
            string deep = Directory.CreateDirectory(Path.Combine(root, new string('d', 80))).FullName;
            string usual = ShowChannel.NameOf(folder, null);

            try
            {
                File.SetUnixFileMode(runtime, Mine);
                Assert.That(ShowChannel.NameOf(folder, runtime), Is.EqualTo(Path.Combine(runtime, usual)));
                File.SetUnixFileMode(runtime, Mine | UnixFileMode.OtherExecute);
                Assert.That(ShowChannel.NameOf(folder, runtime), Is.EqualTo(usual), "others can enter it");
            }
            finally
            {
                Directory.Delete(runtime);
            }
            File.SetUnixFileMode(plainFile, Mine);
            Assert.That(ShowChannel.NameOf(folder, plainFile), Is.EqualTo(usual), "it is no folder");
            File.SetUnixFileMode(deep, Mine);
            Assert.That(ShowChannel.NameOf(folder, deep), Is.EqualTo(usual), "too long for a socket");
            Assert.That(ShowChannel.NameOf(folder, Path.Combine(root, "missing")), Is.EqualTo(usual));
            Assert.That(ShowChannel.NameOf(folder, "relative"), Is.EqualTo(usual));
        }

        [Test]
        public void WhereNoGameListensNoneIsReached()
        {
            var before = ShowChannel.Ask(folder, CancellationToken.None);
            HangGuard.Wait("the first answer", before);
            new ShowChannel(folder, new ShowRequests(), log.Add).Dispose();
            var after = ShowChannel.Ask(folder, CancellationToken.None);
            HangGuard.Wait("the second answer", after);

            Assert.That(before.Result, Is.EqualTo(ShowAnswer.NotReached));
            Assert.That(after.Result, Is.EqualTo(ShowAnswer.NotReached));
        }

        // The game itself as the second start, which needs no display: it ends before it would open a window.
        [Test]
        public void ASecondStartOfTheGameShowsTheFirstAndTouchesNothing()
        {
            string logs = Directory.CreateDirectory(Path.Combine(folder, "Logs")).FullName;
            string logFile = Path.Combine(logs, LogFile.FileName);
            File.WriteAllText(logFile, "the log of the running game");
            var requests = new ShowRequests();
            using var running = OnlyGame.Enter(folder, requests, log.Add);
            Assert.That(running.Result, Is.EqualTo(StartResult.Open));
            int shown = 0;
            requests.Take(() => { });
            string[] before = Files();

            using var second = HelperProcess.Game(folder);
            var ended = Task.Run(second.ReadToEnd);
            HangGuard.Until(() =>
            {
                requests.Take(() => shown++);
                return ended.IsCompleted;
            }, "the second start to end");

            Assert.That(ended.Result.ExitCode, Is.Zero, ended.Result.Output);
            Assert.That(shown, Is.EqualTo(1), ended.Result.Output);
            Assert.That(File.ReadAllText(logFile), Is.EqualTo("the log of the running game"));
            Assert.That(Files(), Is.EqualTo(before));
        }

        private string[] Files() => Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Order().ToArray();
    }
}
