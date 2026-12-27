using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;
using OpenRT.Storage;
using OpenRT.UI.Preview;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// A RhythmTyper play with typing sections, judged again by a ruleset of the player's own: the letters of a section and of
    /// the free typing box are no hits and no stray presses, and a section counts as the game's judge judges it.
    /// </summary>
    [TestFixture]
    public class OwnRulesetTypingSectionTests
    {
        private static long Ms(double ms) => (long)Math.Round(ms * 10_000.0);

        private static byte KeyOf(char letter) => FormatKeys.FromRhythmTyper(letter.ToString());

        /// <summary>A chart and what was pressed and typed in a play of it.</summary>
        private sealed class Play
        {
            public readonly BeatmapDifficulty Chart = new()
            {
                Name = "Invented", Mode = GameMode.Typing, KeyCount = FormatKeys.KeyCount, IsLoaded = true, Notes = new List<HitNote>()
            };

            public readonly OrtrReplay Replay = new()
            {
                Ruleset = OrtrReplay.RulesetOpenRt, RulesVersion = 1, RatePermille = 1000,
                Events = new List<OrtrEvent>(), Typing = new List<OrtrTypingInput>(), Pauses = new List<OrtrPause>()
            };

            public Play Note(char key, double ms, string type = "tap")
            {
                Chart.Notes.Add(new HitNote { Key = key.ToString(), TypeString = type, StartTime = TimeSpan.FromMilliseconds(ms) });
                return this;
            }

            public Play Section(double start, double end, string text)
            {
                Chart.TypingSections.Add(new TypingSection
                {
                    StartTime = TimeSpan.FromMilliseconds(start), EndTime = TimeSpan.FromMilliseconds(end), Text = text
                });
                return this;
            }

            public Play Press(char key, double ms)
            {
                Replay.Events!.Add(new OrtrEvent(Ms(ms), KeyOf(key), OrtrEventKind.Press));
                Replay.Events.Add(new OrtrEvent(Ms(ms + 20), KeyOf(key), OrtrEventKind.Release));
                return this;
            }

            // A typed letter is stored twice: as the key that went down and, one tick later, as the character it gave.
            public Play Type(string text, double from, double every)
            {
                for (int i = 0; i < text.Length; i++)
                {
                    Replay.Typing!.Add(new OrtrTypingInput(Ms(from + i * every) + 1, OrtrTypingKind.Char, text[i]));
                    Press(text[i], from + i * every);
                }
                return this;
            }

            public Play ToggleBox(double ms)
            {
                Replay.Typing!.Add(new OrtrTypingInput(Ms(ms), OrtrTypingKind.FreeToggle));
                return this;
            }

            public PlayResultRescoreView Under(CustomRulesetDefinition rules) => ResultsLiveRescoreSession.RescoreToView(
                Replay, ResultsLiveRescoreSession.BuildNoteEntries(Chart), new RulesetEntry("own", IsBuiltIn: false, FilePath: null, "", rules), Chart);

            /// <summary>The play as RhythmTyper's rules at J4 judge it in the game.</summary>
            public TickJudgeSummary AsTheGameJudges() => TickJudge.Rejudge(
                PlayEvaluator.ConvertNotes(Chart), PlayEvaluator.ConvertTypingSections(Chart),
                TickJudgeWindows.FromMilliseconds(JudgeLevels.WindowsOf(JudgeLevels.Standard)), (int)Replay.RatePermille,
                (int)Replay.AudioOffsetMs, (int)Replay.ReleaseOffsetMs, PlayEvaluator.BuildKeyEvents(Replay, 0), PlayEvaluator.BuildTypingEvents(Replay));
        }

        // RhythmTyper's rules with a penalty for stray presses, and with a Bad that keeps the combo as in the game.
        private static CustomRulesetDefinition OwnCurve(int? strayTier = 5)
        {
            var rules = CustomRulesetPresets.TypingStandard().Clone("Own");
            rules.HitMechanics.GhostTapJudgement = strayTier;
            rules.Judgements[4].BreaksCombo = false;
            return rules;
        }

        private static CustomRulesetDefinition OwnPoints()
        {
            var rules = OwnCurve();
            rules.Accuracy = new CustomAccuracyModel
            {
                Kind = CustomAccuracyKind.DiscretePoints, PointsPerJudgement = new[] { 100.0, 90.0, 60.0, 40.0, 10.0, 0.0 }
            };
            return rules;
        }

        private static int[] CountsOf(PlayResultRescoreView view) => view.Judgements.Select(j => j.Count).ToArray();

        [Test]
        public void ASectionTypedInFullIsOneBestJudgmentAndItsLettersAreNothingElse([Values] bool curve)
        {
            // The last note lies inside the section's time, after its last letter.
            var view = new Play().Note('q', 500).Section(1000, 4000, "hello").Note('k', 3000)
                .Press('q', 500).Type("hello", 1100, 100).Press('k', 3000)
                .Under(curve ? OwnCurve() : OwnPoints());

            Assert.Multiple(() =>
            {
                Assert.That(CountsOf(view), Is.EqualTo(new[] { 3, 0, 0, 0, 0, 0 }));
                Assert.That((view.Score, view.Accuracy, view.MaxCombo, view.Lamp), Is.EqualTo((1_000_000, 100.0, 3, "MFC")));
                Assert.That(view.HitErrors, Has.Count.EqualTo(2), "a section has no timing error");
            });
        }

        [Test]
        public void ALetterDoesNotHitANoteOfItsKey()
        {
            var view = new Play().Section(1000, 2000, "hello").Note('l', 1300).Type("hello", 1100, 100).Under(OwnCurve());

            Assert.That(CountsOf(view), Is.EqualTo(new[] { 1, 0, 0, 0, 0, 1 }));
        }

        // Three quarters typed is Good and half is Bad, as in the game; a section nobody typed is a miss.
        [TestCase("hell", 3)]
        [TestCase("hel", 4)]
        [TestCase("he", 5)]
        [TestCase("", 5)]
        public void ASectionThatRunsOutCountsForThePartTyped(string typed, int tier)
        {
            var play = new Play().Note('q', 500).Section(1000, 2000, "hello").Press('q', 500).Type(typed, 1100, 100);
            var expected = new int[6];
            expected[0] = 1;
            expected[tier] = 1;

            var curve = play.Under(OwnCurve());
            var points = play.Under(OwnPoints());

            Assert.Multiple(() =>
            {
                Assert.That(CountsOf(curve), Is.EqualTo(expected));
                Assert.That(curve.Accuracy, Is.EqualTo(play.AsTheGameJudges().AccuracyE5 / 100_000.0));
                Assert.That(CountsOf(points), Is.EqualTo(expected));
                Assert.That(points.Score, Is.EqualTo(new[] { 0, 0, 0, 700_000, 550_000, 500_000 }[tier]), "the points the ruleset gives that judgment");
                Assert.That(points.MaxCombo, Is.EqualTo(tier == 5 ? 1 : 2));
            });
        }

        [Test]
        public void ARulesetOfTwoTiersCountsAPartTypedAsAHit()
        {
            var rules = OwnCurve(strayTier: 1);
            rules.Judgements.RemoveRange(1, 4);
            rules.HoldMechanics.DroppedJudgement = rules.HoldMechanics.OverheldJudgement = 1;
            rules.Lamps.Clear();
            var play = new Play().Section(1000, 2000, "hello").Section(3000, 4000, "world").Type("hell", 1100, 100);

            Assert.That(CountsOf(play.Under(rules)), Is.EqualTo(new[] { 1, 1 }));
        }

        [Test]
        public void LettersOfTheFreeTypingBoxAreNoHitsAndNoStrayPresses()
        {
            var play = new Play().Note('q', 500).Note('i', 2100).Note('k', 3000)
                .Press('q', 500).ToggleBox(1000).Type("hi", 2000, 100).ToggleBox(2500).Press('k', 3000);

            Assert.That(CountsOf(play.Under(OwnCurve())), Is.EqualTo(new[] { 2, 0, 0, 0, 0, 1 }), "the note under the box is missed");
        }

        [Test]
        public void ASectionGoesOnAfterAPause()
        {
            var play = new Play().Section(1000, 4000, "hello").Type("he", 1100, 100);
            // The l went down just before the pause and came up in it.
            play.Replay.Typing!.Add(new OrtrTypingInput(Ms(1300) + 1, OrtrTypingKind.Char, 'l'));
            play.Replay.Events!.Add(new OrtrEvent(Ms(1300), KeyOf('l'), OrtrEventKind.Press));
            play.Replay.Pauses!.Add(new OrtrPause(Ms(1310), DurationMs: 800, play.Replay.Events.Count, play.Replay.Events.Count + 1));
            play.Replay.Events.Add(new OrtrEvent(Ms(1310), KeyOf('l'), OrtrEventKind.Release));
            play.Type("lo", 1500, 100);

            Assert.That(CountsOf(play.Under(OwnCurve())), Is.EqualTo(new[] { 1, 0, 0, 0, 0, 0 }));
        }

        [Test]
        public void ANoteThatIsJudgedButNotDrawnCountsAsATap()
        {
            var play = new Play().Note('q', 500).Note('w', 1000, "typing").Press('q', 500).Press('w', 1000);

            Assert.That(CountsOf(play.Under(OwnCurve())), Is.EqualTo(new[] { 2, 0, 0, 0, 0, 0 }));
            Assert.That(play.AsTheGameJudges().Marvelous, Is.EqualTo(2));
        }

        [Test]
        public void APlayWhoseTypedTextIsNotRecordedIsNotJudgedAgain()
        {
            var play = new Play().Note('q', 500).Section(1000, 2000, "hello").Press('q', 500);
            play.Replay.Ruleset = OrtrReplay.RulesetRhythmTyper;
            play.Replay.Origin = OrtrReplay.OriginRhythmTyper;
            var entries = new[] { "one", "two" }.Select(id => new RulesetEntry(id, IsBuiltIn: false, FilePath: null, "", OwnCurve().Clone(id))).ToList();
            var session = new ResultsLiveRescoreSession();

            session.Configure(play.Replay, ResultsLiveRescoreSession.BuildNoteEntries(play.Chart), entries, sourceDifficulty: play.Chart);
            Assert.That(session.IsAvailable, Is.False);

            play.Chart.TypingSections.Clear();
            session.Configure(play.Replay, ResultsLiveRescoreSession.BuildNoteEntries(play.Chart), entries, sourceDifficulty: play.Chart);
            Assert.That(session.IsAvailable, Is.True, "without sections nothing is missing");
        }

        [Test]
        public void RhythmTypersRulesGiveARandomPlayWhatTheGameGivesIt()
        {
            for (int seed = 0; seed < 300; seed++)
            {
                var play = RandomPlay(seed);
                var game = play.AsTheGameJudges();
                var own = play.Under(OwnCurve(strayTier: null));

                Assert.That(CountsOf(own).Select(c => (long)c),
                    Is.EqualTo(new[] { game.Marvelous, game.Perfect, game.Great, game.Good, game.Bad, game.Miss }), $"counts, seed {seed}");
                Assert.That((own.Accuracy, (long)own.MaxCombo), Is.EqualTo((game.AccuracyE5 / 100_000.0, game.MaxCombo)), $"seed {seed}");
            }
        }

        // Taps on a few keys, sections between and over them, and a player who types, presses, slips and opens the box.
        private static Play RandomPlay(int seed)
        {
            const string keys = "asdf";
            var rng = new Random(seed);
            var play = new Play();
            double time = 500;
            for (int i = 0; i < 30; i++)
            {
                time += rng.Next(60, 400);
                play.Note(keys[rng.Next(keys.Length)], time);
            }
            for (double at = rng.Next(500, 2500); at < time; at += rng.Next(700, 3000))
                play.Section(at, at + rng.Next(0, 1500), string.Concat(Enumerable.Range(0, rng.Next(0, 6)).Select(_ => keys[rng.Next(keys.Length)])));

            var down = new HashSet<char>();
            for (double at = 400; at < time + 500; at += rng.Next(10, 90))
            {
                char key = keys[rng.Next(keys.Length)];
                var open = play.Chart.TypingSections.FirstOrDefault(s => s.StartTime.TotalMilliseconds <= at && at < s.EndTime.TotalMilliseconds);
                if (open is { Text.Length: > 0 } && rng.Next(4) != 0) key = open.Text[rng.Next(open.Text.Length)];
                if (rng.Next(25) == 0) play.ToggleBox(at);
                if (rng.Next(12) == 0) play.Replay.Typing!.Add(new OrtrTypingInput(Ms(at), OrtrTypingKind.Backspace));
                bool press = down.Add(key);
                if (!press) down.Remove(key);
                if (press) play.Replay.Typing!.Add(new OrtrTypingInput(Ms(at) + rng.Next(2), OrtrTypingKind.Char, key));
                play.Replay.Events!.Add(new OrtrEvent(Ms(at), KeyOf(key), press ? OrtrEventKind.Press : OrtrEventKind.Release));
            }
            return play;
        }
    }
}
