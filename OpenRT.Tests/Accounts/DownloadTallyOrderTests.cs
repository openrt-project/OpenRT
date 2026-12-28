using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenRT.Accounts;

namespace OpenRT.Tests.Accounts
{
    /// <summary>
    /// The downloads of the day in every order in which the server's answers can arrive, against a model of the server that
    /// knows how many are left.
    /// </summary>
    [TestFixture]
    public class DownloadTallyOrderTests
    {
        private const int Seed = 4_711;
        private const int Cases = 400;
        private const int LongestCase = 16;

        private static readonly DateTimeOffset Noon = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

        private static readonly SessionToken Token = SessionToken.From("an-invented-token")!;

        private enum Event
        {
            GameAsksForFiles,
            ServerCountsADownload,
            ItsAnswerArrives,
            TheLatestAnswerArrivesFirst,
            ItsAnswerIsLost,
            GameAsksForTheNumber,
            ServerMakesTheNumber,
            TheNumberArrives,
            AnotherComputerDownloads,
            TheLimitIsLowered,
            TheLimitIsRaised
        }

        /// <summary>The server and the game with the line between them. What cannot happen at a moment is passed over.</summary>
        private sealed class World
        {
            private const long Usual = 20;

            private readonly ServerSession session = new(() => Noon);
            // Whether each question for the files of a map was granted, as its answer says that is on its way.
            private readonly List<bool> onTheWay = new();
            // Questions for files that have not reached the server.
            private int unseen;
            private long taken = 10, allowance = Usual;
            // What this computer was given and refused, as the server has it.
            private long own, refused;
            private bool asked;
            private (long Taken, long Allowance, long Own, long Refused)? made;
            private (long Taken, long Allowance, long Own, long Refused)? last;

            public World(bool known)
            {
                session.Begin(Token);
                if (known) AskAndHear();
                Story.Clear();
            }

            public List<string> Story { get; } = new();

            public long? Shown => session.Downloads?.Left;

            /// <summary>What is left by the server's last word and what it has granted here since; null before its first.</summary>
            public long? Left => last is not { } word ? null
                : refused > word.Refused ? 0
                : Math.Max(0, word.Allowance - word.Taken - (own - word.Own));

            public bool IsWrong => Shown != Left;

            public void Do(Event what)
            {
                switch (what)
                {
                    case Event.GameAsksForFiles when unseen + onTheWay.Count < 3:
                        session.FilesAsked(Token);
                        unseen++;
                        break;
                    case Event.ServerCountsADownload when unseen > 0:
                        unseen--;
                        bool granted = taken < allowance;
                        if (granted)
                        {
                            taken++;
                            own++;
                        }
                        else refused++;
                        onTheWay.Add(granted);
                        break;
                    case Event.ItsAnswerArrives when onTheWay.Count > 0:
                        Arrive(0);
                        break;
                    case Event.TheLatestAnswerArrivesFirst when onTheWay.Count > 1:
                        Arrive(onTheWay.Count - 1);
                        break;
                    case Event.ItsAnswerIsLost when onTheWay.Count > 0:
                        onTheWay.RemoveAt(0);
                        session.FilesAnswered(Token, FilesAnswer.Lost);
                        break;
                    case Event.GameAsksForTheNumber when !asked:
                        session.DownloadsAsked();
                        asked = true;
                        break;
                    case Event.ServerMakesTheNumber when asked && made == null:
                        made = (taken, allowance, own, refused);
                        break;
                    case Event.TheNumberArrives when made is { } answer:
                        session.DownloadsTold(Token, DailyDownloads.Of(answer.Taken, answer.Allowance), Noon);
                        last = answer;
                        made = null;
                        asked = false;
                        break;
                    case Event.AnotherComputerDownloads when taken < allowance:
                        taken++;
                        break;
                    case Event.TheLimitIsLowered when allowance == Usual:
                        allowance = 5;
                        break;
                    case Event.TheLimitIsRaised when allowance == Usual:
                        allowance = 40;
                        break;
                    default:
                        return;
                }
                Story.Add(what.ToString());
            }

            /// <summary>Lets everything arrive that is on its way, and has the game ask for what it finds due.</summary>
            public void End()
            {
                for (int round = 0; round < 5; round++)
                {
                    while (unseen > 0) Do(Event.ServerCountsADownload);
                    while (onTheWay.Count > 0) Do(Event.ItsAnswerArrives);
                    if (!asked && !session.DownloadsDue) return;
                    AskAndHear();
                }
            }

            /// <summary>Asks for the number and hears it at once.</summary>
            public void AskAndHear()
            {
                Do(Event.GameAsksForTheNumber);
                Do(Event.ServerMakesTheNumber);
                Do(Event.TheNumberArrives);
            }

            private void Arrive(int which)
            {
                bool granted = onTheWay[which];
                onTheWay.RemoveAt(which);
                session.FilesAnswered(Token, granted ? FilesAnswer.Given : FilesAnswer.UsedUp);
            }
        }

        private static World Played(IEnumerable<Event> events, bool known)
        {
            var world = new World(known);
            foreach (var what in events) world.Do(what);
            world.End();
            return world;
        }

        // Leaves out one event after the other for as long as the end stays wrong.
        private static List<Event> Shrunk(List<Event> events, bool known)
        {
            int at = 0;
            while (at < events.Count)
            {
                var fewer = events.Where((_, i) => i != at).ToList();
                if (Played(fewer, known).IsWrong)
                {
                    events = fewer;
                    at = 0;
                }
                else at++;
            }
            return events;
        }

        private static string Told(World world, bool known) =>
            $"  {(known ? "10 of 20 known" : "nothing known yet")}: {string.Join(", ", world.Story)}\n    -> shows {world.Shown} left, {world.Left} are left";

        // Random orders of up to sixteen events, the same in every run.
        private static IEnumerable<(List<Event> Events, bool Known)> Generated()
        {
            var random = new Random(Seed);
            var kinds = Enum.GetValues<Event>();
            for (int i = 0; i < Cases; i++)
            {
                bool known = random.Next(2) == 0;
                int length = random.Next(3, LongestCase + 1);
                var events = new List<Event>();
                for (int at = 0; at < length; at++) events.Add(kinds[random.Next(kinds.Length)]);
                yield return (events, known);
            }
        }

        // The question for the files of one map and the one for the number, each with its answer, in all twenty orders.
        private static IEnumerable<List<Event>> OrdersOfOneDownloadAndOneQuestion()
        {
            for (int places = 0; places < 64; places++)
            {
                if (BitOperations.PopCount((uint)places) != 3) continue;
                var download = new Queue<Event>(new[] { Event.GameAsksForFiles, Event.ServerCountsADownload, Event.ItsAnswerArrives });
                var question = new Queue<Event>(new[] { Event.GameAsksForTheNumber, Event.ServerMakesTheNumber, Event.TheNumberArrives });
                var events = new List<Event>();
                for (int at = 0; at < 6; at++) events.Add((places >> at & 1) == 1 ? download.Dequeue() : question.Dequeue());
                yield return events;
            }
        }

        [TestCase(true, Description = "the number was known before")]
        [TestCase(false, Description = "the first number after a sign-in or at the start of a day")]
        public void OneDownloadAndOneQuestionEndRightInEveryOrder(bool known)
        {
            var worlds = OrdersOfOneDownloadAndOneQuestion().Select(events => Played(events, known)).ToList();

            Assert.That(worlds, Has.Count.EqualTo(20));
            var wrong = worlds.Where(world => world.IsWrong).ToList();
            if (wrong.Count > 0)
                Assert.Fail($"{wrong.Count} of {worlds.Count} orders end wrong:\n{string.Join("\n", wrong.Select(world => Told(world, known)))}");
        }

        [Test]
        public void ADownloadOnAnotherComputerNeverLeavesMoreShownThanThereAre()
        {
            var worlds = new List<World>();
            foreach (var order in OrdersOfOneDownloadAndOneQuestion())
            {
                for (int at = 0; at <= order.Count; at++)
                {
                    var events = order.ToList();
                    events.Insert(at, Event.AnotherComputerDownloads);
                    worlds.Add(Played(events, known: true));
                }
            }

            Assert.That(worlds, Has.Count.EqualTo(140));
            var tooMany = worlds.Where(world => world.Shown > world.Left).ToList();
            if (tooMany.Count > 0)
                Assert.Fail($"{tooMany.Count} of {worlds.Count} orders show too many:\n{string.Join("\n", tooMany.Select(world => Told(world, known: true)))}");
        }

        [Test]
        public void TheNumberEndsRightHoweverTheAnswersCross()
        {
            var wrong = new HashSet<string>(StringComparer.Ordinal);
            int failed = 0, tooMany = 0;
            foreach (var (events, known) in Generated())
            {
                var played = Played(events, known);
                if (!played.IsWrong) continue;
                failed++;
                if (played.Shown > played.Left) tooMany++;
                wrong.Add(Told(Played(Shrunk(events, known), known), known));
            }

            if (failed > 0)
                Assert.Fail($"{failed} of {Cases} cases end wrong, {tooMany} of them with more shown than are left. Each kind at its shortest:\n"
                    + string.Join("\n", wrong.OrderBy(story => story.Length).ThenBy(story => story, StringComparer.Ordinal).Take(14)));
        }
    }
}
