using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    /// <summary>Nothing of one play or chart may show in the next: the playfield starts every chart from a flushed state.</summary>
    [TestFixture]
    public class GameplayFlushTests
    {
        private static BeatmapDifficulty Chart(params string[] keys)
        {
            var diff = new BeatmapDifficulty { Name = "Flush" };
            for (int i = 0; i < keys.Length; i++)
                diff.Notes.Add(new HitNote { Key = keys[i], StartTime = ChartTime.FromMilliseconds(1000 + i * 500), TypeString = "tap" });
            return diff;
        }

        private static (PlayfieldDrawable Playfield, ScoreProcessor Scores, SkinManager Skins) Playfield()
        {
            var skins = new SkinManager("TestSkins");
            // These tests count popups, which only the per-note position makes.
            skins.JudgmentPosition.Value = OpenRT.Gameplay.JudgmentPosition.OnEachNote;
            skins.HitGlowIntensity.Value = 80f;
            skins.ParticlesEnabled.Value = true;
            var scores = new ScoreProcessor();
            return (new PlayfieldDrawable(skins, new AudioManager(), scores), scores, skins);
        }

        [Test]
        public void TheUrBarIsEmptyAfterAChartLoads()
        {
            var (playfield, scores, _) = Playfield();
            playfield.LoadDifficulty(Chart("A", "S"));
            scores.ApplyJudgment(HitResult.Great, 12.0, 180_000.0, "A");
            scores.ApplyJudgment(HitResult.Good, -20.0, 180_100.0, "S");
            Assert.That(playfield.URBar.TickCount, Is.EqualTo(2));

            playfield.LoadDifficulty(Chart("D"));

            Assert.That(playfield.URBar.TickCount, Is.EqualTo(0));
        }

        [Test]
        public void TheUrBarDropsTicksAheadOfAClockThatRestartedBelowThem()
        {
            var scores = new ScoreProcessor();
            var bar = new URBarDrawable(scores, new SkinManager("TestSkins"));
            scores.ApplyJudgment(HitResult.Great, 12.0, 180_000.0, "A");

            // A new play starts its clock at the negative initial delay, far below the old tick's time.
            bar.Update(-1500.0, 16.0);

            Assert.That(bar.TickCount, Is.EqualTo(0));
        }

        [Test]
        public void TheUrBarKeepsATickJudgedAheadOfTheClockByTheAudioOffset()
        {
            var scores = new ScoreProcessor();
            var bar = new URBarDrawable(scores, new SkinManager("TestSkins"));

            // With an audio offset of -1000 ms a judgement is stamped a second ahead of the update clock.
            scores.ApplyJudgment(HitResult.Great, 12.0, 2000.0, "A");
            bar.Update(1000.0, 16.0);
            Assert.That(bar.TickCount, Is.EqualTo(1));

            bar.Update(2000.0 + URBarDrawable.TickLifetimeMs, 16.0);
            Assert.That(bar.TickCount, Is.EqualTo(1), "a tick lasts its whole lifetime");
            bar.Update(2000.0 + URBarDrawable.TickLifetimeMs + 1.0, 16.0);
            Assert.That(bar.TickCount, Is.EqualTo(0));
        }

        [Test]
        public void PopupsAndParticlesAreClearedWhenAChartLoads()
        {
            var (playfield, scores, _) = Playfield();
            var first = Chart("A", "S");
            playfield.LoadDifficulty(first);
            scores.ApplyJudgment(HitResult.Great, 5.0, 1000.0, "A", first.Notes[0]);
            Assert.That(playfield.PopupCount, Is.EqualTo(1));
            Assert.That(playfield.ParticleCount, Is.GreaterThan(0));

            playfield.LoadDifficulty(Chart("D"));

            Assert.That(playfield.PopupCount, Is.EqualTo(0));
            Assert.That(playfield.ParticleCount, Is.EqualTo(0));
        }

        [Test]
        public void PopupsAndParticlesAheadOfARestartedClockExpire()
        {
            var (playfield, scores, _) = Playfield();
            var diff = Chart("A");
            playfield.LoadDifficulty(diff);
            scores.ApplyJudgment(HitResult.Great, 5.0, 180_000.0, "A", diff.Notes[0]);
            Assert.That(playfield.PopupCount, Is.EqualTo(1));
            Assert.That(playfield.ParticleCount, Is.GreaterThan(0));

            playfield.Update(-1500.0, 16.0);

            Assert.That(playfield.PopupCount, Is.EqualTo(0));
            Assert.That(playfield.ParticleCount, Is.EqualTo(0));
        }

        [Test]
        public void HeldKeysAndHoldsInProgressDoNotCarryOverToTheNextChart()
        {
            var (playfield, _, _) = Playfield();
            var hold = new BeatmapDifficulty { Name = "Hold" };
            hold.Notes.Add(new HitNote { Key = "A", StartTime = ChartTime.FromMilliseconds(1000), EndTime = ChartTime.FromMilliseconds(2000), TypeString = "hold" });
            playfield.LoadDifficulty(hold);
            playfield.HandleKeyDown("A", 1000.0);
            Assert.That(hold.Notes[0].Holding, Is.True);
            Assert.That(playfield.Keyboard.Keys["A"].IsPressed, Is.True);

            var next = Chart("A");
            playfield.LoadDifficulty(next);

            Assert.That(hold.Notes[0].Holding, Is.False, "the left chart is no longer mid-hold");
            Assert.That(hold.Notes[0].Hit, Is.False);
            Assert.That(playfield.Keyboard.Keys["A"].IsPressed, Is.False);
            // The key is down no longer as far as the playfield knows, so a press is not taken for an auto-repeat.
            playfield.HandleKeyDown("A", 1000.0);
            Assert.That(next.Notes[0].Hit, Is.True);
        }

        [Test]
        public void KeyAnimationAndGlowsAreAtRestAfterAChartLoads()
        {
            var (playfield, _, _) = Playfield();
            playfield.LoadDifficulty(Chart("A"));
            playfield.Keyboard.Update(5000.0, 16.0);
            // The autoplay presses keys without going through the playfield's held-key set.
            playfield.Keyboard.PressKey("Q");
            playfield.Keyboard.SetKeyApproachAlpha("Q", 1f);
            playfield.Keyboard.ShowHitGlow("Q", new OpenRT.Framework.Graphics.Colour4(1f, 0f, 0f, 1f), 150.0);
            playfield.Keyboard.Update(5016.0, 16.0);
            Assert.That(playfield.Keyboard.Keys["Q"].PressScale, Is.LessThan(1f));

            playfield.LoadDifficulty(Chart("A"));
            playfield.Keyboard.Update(-1500.0, 16.0);

            foreach (var key in playfield.Keyboard.Keys.Values)
            {
                Assert.That(key.IsPressed, Is.False, key.Key);
                Assert.That(key.PressAlpha, Is.EqualTo(0f), key.Key);
                Assert.That(key.GlowIntensity, Is.EqualTo(0f), key.Key);
                Assert.That(key.ApproachAlpha, Is.EqualTo(0f), key.Key);
                Assert.That(key.PressScale, Is.EqualTo(1f), key.Key);
                Assert.That(key.HitGlow, Is.Null, key.Key);
                Assert.That(key.HitGlowBlur, Is.EqualTo(0f), key.Key);
            }
        }

        [Test]
        public void TheScoreStartsAtZeroWhenAChartLoads()
        {
            var (playfield, scores, _) = Playfield();
            var first = Chart("A", "S");
            playfield.LoadDifficulty(first);
            scores.ApplyJudgment(HitResult.Marvelous, 0.0, 1000.0, "A", first.Notes[0]);
            scores.ApplyJudgment(HitResult.Miss, 173.0, 1500.0, "S", first.Notes[1]);
            Assert.That(scores.Score, Is.GreaterThan(0));

            playfield.LoadDifficulty(Chart("D"));

            Assert.That(scores.Score, Is.EqualTo(0));
            Assert.That(scores.Combo, Is.EqualTo(0));
            Assert.That(scores.MaxCombo, Is.EqualTo(0));
            Assert.That(scores.Accuracy, Is.EqualTo(100.0));
            Assert.That(scores.CountMarvelous + scores.CountPerfect + scores.CountGreat + scores.CountGood + scores.CountBad + scores.CountMiss, Is.EqualTo(0));
            Assert.That(scores.Judgments, Is.Empty);
        }

        [Test]
        public void FlushingEndsAPlayMidwayAndKeepsTheChart()
        {
            var (playfield, scores, _) = Playfield();
            var diff = Chart("A", "S");
            playfield.LoadDifficulty(diff);
            // 70 ms late is a Great, which shows a popup (Marvelous and Perfect can be hidden).
            playfield.HandleKeyDown("A", 1070.0);
            playfield.Keyboard.PressKey("S");
            Assert.That(scores.Score, Is.GreaterThan(0));
            Assert.That(playfield.URBar.TickCount, Is.EqualTo(1));
            Assert.That(playfield.PopupCount, Is.GreaterThan(0));

            playfield.Flush();

            Assert.That(scores.Score, Is.EqualTo(0));
            Assert.That(playfield.URBar.TickCount, Is.EqualTo(0));
            Assert.That(playfield.PopupCount, Is.EqualTo(0));
            Assert.That(playfield.ParticleCount, Is.EqualTo(0));
            Assert.That(playfield.Keyboard.Keys.Values.Any(k => k.IsPressed), Is.False);
            Assert.That(diff.Notes.Any(n => n.Hit), Is.False);
            playfield.HandleKeyDown("A", 1070.0);
            Assert.That(diff.Notes[0].Hit, Is.True, "the same chart plays again");
        }

        [Test]
        public void ANormalChartDropsTheNumberRowOfThePreviousChart()
        {
            var (playfield, _, _) = Playfield();
            var viewport = new Vector2(1920f, 1080f);

            playfield.LoadDifficulty(Chart("1", "2", "Q"));
            playfield.Keyboard.UpdateLayout(viewport, Vector2.Zero);
            Assert.That(playfield.Keyboard.Keys.ContainsKey("1"), Is.True);
            float numberRowQ = playfield.Keyboard.Keys["Q"].Position.Y;

            playfield.LoadDifficulty(Chart("Q", "W"));
            playfield.Keyboard.UpdateLayout(viewport, Vector2.Zero);

            Assert.That(playfield.Keyboard.Keys.Keys.Any(k => char.IsDigit(k[0])), Is.False);
            Assert.That(playfield.Keyboard.Keys.Count, Is.EqualTo(30));
            Assert.That(playfield.Keyboard.Keys["Q"].Position.Y, Is.Not.EqualTo(numberRowQ), "the letter rows moved back up");

            var (fresh, _, _) = Playfield();
            fresh.LoadDifficulty(Chart("Q", "W"));
            fresh.Keyboard.UpdateLayout(viewport, Vector2.Zero);
            foreach (var (name, state) in playfield.Keyboard.Keys)
            {
                Assert.That(state.Position, Is.EqualTo(fresh.Keyboard.Keys[name].Position), name);
                Assert.That(state.Size, Is.EqualTo(fresh.Keyboard.Keys[name].Size), name);
            }
        }

        [Test]
        public void ANormalChartDropsTheSpaceBarOfThePreviousChart()
        {
            var (playfield, _, _) = Playfield();

            playfield.LoadDifficulty(Chart("SPACE", "Q"));
            Assert.That(playfield.Keyboard.Keys.ContainsKey("SPACE"), Is.True);

            playfield.LoadDifficulty(Chart("Q"));

            Assert.That(playfield.Keyboard.Keys.ContainsKey("SPACE"), Is.False);
        }

        [Test]
        public void AKeyboardWithNoChartShowsOnlyTheLetterKeys()
        {
            var keyboard = new VirtualKeyboardDrawable(new SkinManager("TestSkins"));
            keyboard.ConfigureKeysForBeatmap(Chart("1", "SPACE").Notes);
            Assert.That(keyboard.Keys.Count, Is.EqualTo(41));

            keyboard.ConfigureKeysForBeatmap(null);

            Assert.That(keyboard.Keys.Count, Is.EqualTo(30));
        }
    }
}
