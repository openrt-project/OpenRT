using System;
using System.Collections.Generic;
using OpenRT.Formats;

namespace OpenRT.Gameplay.Scoring
{
    /// <summary>
    /// Rhythm Judge in lane modes (ruleset 5, version 1): OpenRT's own timing levels, R1 to R13. A tap is one result and a hold
    /// two, its press and its release, each judged by the windows of <see cref="RhythmJudgeRules"/> and worth what its distance
    /// gives. Presses, holds and pauses are handled as under <see cref="VsrgTimedOdRuleset"/>, except that a press counts
    /// for the older of the notes around it for seven tenths of the gap between them (<see cref="RhythmJudgeRules.NoteSwitch"/>),
    /// that only the first time a hold is let go early ends the combo, that hitting a note after a dropped hold's end
    /// misses its release, and that a dropped hold can be taken up until shortly after its end,
    /// and only before the next note of its column (<see cref="RhythmJudgeRules.TakesUpHold"/>); mines follow
    /// <see cref="VsrgContinuousRuleset"/>, except that a mine already passed takes no press from a note.
    /// <c>docs/formats/ortr.md</c> gives the full procedure.
    /// </summary>
    /// <remarks>
    /// The level is <see cref="VsrgJudgeConfig.RhythmJudgeLevel"/>. The judge level, the overall difficulty and the window
    /// scale of the configuration have no effect.
    /// </remarks>
    public sealed class VsrgRhythmJudgeRuleset : IVsrgRuleset
    {
        /// <summary>
        /// The dated version of Rhythm Judge for Mania (<c>docs/versions/rhythm-judge-mania.md</c>), or <c>draft</c> while
        /// it can still change.
        /// </summary>
        public const string Version = "2026-12-31";

        public ulong RulesetId => OrtrReplay.RulesetRhythmJudgeLanes;
        public string RulesVersion => Version;
        public string Name => "VSRG Rhythm Judge";

        public TickJudgeWindows WindowsFor(VsrgJudgeConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            config.Validate();
            return RhythmJudgeRules.PressWindows(config.RhythmJudgeLevel, config.RatePermille);
        }

        public TickJudgeWindows ReleaseWindowsFor(VsrgJudgeConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            config.Validate();
            return RhythmJudgeRules.ReleaseWindows(config.RhythmJudgeLevel, config.RatePermille);
        }

        public IVsrgJudgeSession CreateSession(IReadOnlyList<VsrgNoteEntry> notes, VsrgJudgeConfig config) =>
            CreateSession(notes, config, WindowsFor(config), ReleaseWindowsFor(config));

        /// <summary>Releases are judged with the windows of the configured level, whatever the press windows are.</summary>
        public IVsrgJudgeSession CreateSession(
            IReadOnlyList<VsrgNoteEntry> notes,
            VsrgJudgeConfig config,
            TickJudgeWindows windows) =>
            CreateSession(notes, config, windows, ReleaseWindowsFor(config));

        public IVsrgJudgeSession CreateSession(
            IReadOnlyList<VsrgNoteEntry> notes,
            VsrgJudgeConfig config,
            TickJudgeWindows windows,
            TickJudgeWindows releaseWindows) =>
            CreateSession(notes, config, windows, releaseWindows, RhythmJudgeRules.NoteSwitch);

        internal IVsrgJudgeSession CreateSession(
            IReadOnlyList<VsrgNoteEntry> notes,
            VsrgJudgeConfig config,
            TickJudgeWindows windows,
            NoteSwitchPoint switchPoint) =>
            CreateSession(notes, config, windows, ReleaseWindowsFor(config), switchPoint);

        internal IVsrgJudgeSession CreateSession(
            IReadOnlyList<VsrgNoteEntry> notes,
            VsrgJudgeConfig config,
            TickJudgeWindows windows,
            TickJudgeWindows releaseWindows,
            NoteSwitchPoint switchPoint)
        {
            ArgumentNullException.ThrowIfNull(config);
            config.Validate();
            return VsrgTimedOdRuleset.CreateScoredSession(
                notes,
                config,
                windows,
                releaseWindows,
                new RhythmJudgeScoring(config.RhythmJudgeLevel, config.RatePermille, switchPoint));
        }

        /// <summary>
        /// Accuracy is the mean worth of the results, rounded down as in <see cref="TickJudge"/>. The score is Etterna's mix over the chart's results, half by
        /// judgment and half by worth. The totals are whole numbers, so every system gets the same ones.
        /// </summary>
        private sealed class RhythmJudgeScoring : VsrgHoldScoring
        {
            // VsrgContinuousRuleset.MinePenaltyPoints is 7 of the 2 points a hit is worth there: three and a half hits.
            private const long MinePenalty = 7 * RhythmJudgeRules.FullPoints / 2;

            private const long OnePercent = RhythmJudgeRules.FullPoints / 100;

            private readonly int level;
            private readonly int ratePermille;

            public RhythmJudgeScoring(int level, int ratePermille, NoteSwitchPoint switchPoint)
            {
                this.level = level;
                this.ratePermille = ratePermille;
                SwitchPoint = switchPoint;
            }

            public override NoteSwitchPoint? SwitchPoint { get; }

            public override bool TimesReleases => false;

            public override bool EveryDropEndsCombo => false;

            public override bool HitsPassDroppedHolds => true;

            public override bool TakesUp(long pressTicks, long endTicks, long nextStartTicks, long releaseBadTicks) =>
                RhythmJudgeRules.TakesUpHold(pressTicks, endTicks, nextStartTicks, releaseBadTicks);

            public override HitResult CapRescue(HitResult release) => RhythmJudgeRules.JudgmentAfterBreak(release);

            public override VsrgCredit Judged(HitResult result, long errorTicks, bool isRelease, bool isRescue)
            {
                long worth = TickJudge.RhythmJudgePointsOf(result, errorTicks, level, ratePermille, isRelease, afterBreak: isRescue);
                long tierPercent = result switch
                {
                    HitResult.Marvelous => 100L,
                    HitResult.Perfect => 95L,
                    HitResult.Great => 65L,
                    HitResult.Good => 35L,
                    HitResult.Bad => 15L,
                    _ => 0L
                };

                // One result counts for twice FullPoints in the score: its judgment's share and its worth.
                return new VsrgCredit(worth, tierPercent * OnePercent + worth, Counted: true);
            }

            // A mine is no result of the chart, so it takes worth away without adding to what is averaged over.
            public override VsrgCredit Mine => new(-MinePenalty, -RhythmJudgeRules.FullPoints, Counted: false);

            public override (long AccuracyE5, double Percent) Accuracy(long earned, long counted, int mineHits)
            {
                long accuracy;
                if (counted <= 0)
                    accuracy = mineHits > 0 ? 0L : RhythmJudgeRules.FullPoints;
                else
                    accuracy = Math.Max(0L, earned) / counted;
                return (accuracy, accuracy / 100_000.0);
            }

            public override int Score(long accuracyEarned, long scoreEarned, long scorableObjects, int mineHits)
            {
                if (scorableObjects <= 0)
                    return 0;

                Int128 full = (Int128)scorableObjects * 2 * RhythmJudgeRules.FullPoints;
                Int128 score = ((Int128)2 * Math.Max(0L, scoreEarned) * 1_000_000 + full) / (2 * full);
                return (int)Int128.Min(score, 1_000_000);
            }
        }
    }
}
