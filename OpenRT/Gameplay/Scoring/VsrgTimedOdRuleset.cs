using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Timing;

namespace OpenRT.Gameplay.Scoring
{
    /// <summary>What one judgment or mine hit adds to the running totals of a session that times releases.</summary>
    internal readonly record struct VsrgCredit(long Accuracy, long Score, bool Counted);

    /// <summary>
    /// What may differ between rulesets that judge holds by their press and their release: which note a press counts for,
    /// how often letting go ends the combo, until when a dropped hold can be taken up, whether a later hit ends it, the
    /// limit on a release after a break or a missed press, what a judgment is worth, and how the totals become accuracy and
    /// score.
    /// </summary>
    internal abstract class VsrgHoldScoring
    {
        /// <summary>Whether releases enter the mean error and the unstable rate.</summary>
        public virtual bool TimesReleases => true;

        /// <summary>Where a press passes to the newer of two notes, or null to give it to the oldest within reach.</summary>
        public virtual NoteSwitchPoint? SwitchPoint => null;

        /// <summary>Whether a hold let go early ends the combo every time, or only the first time.</summary>
        public virtual bool EveryDropEndsCombo => true;

        /// <summary>Whether hitting a note misses the release of every dropped hold of its column that ended before it.</summary>
        public virtual bool HitsPassDroppedHolds => false;

        /// <summary>
        /// Whether a press judged at <paramref name="pressTicks"/> takes up a dropped hold that ends at
        /// <paramref name="endTicks"/>. The next note of its column starts at <paramref name="nextStartTicks"/>.
        /// </summary>
        public virtual bool TakesUp(long pressTicks, long endTicks, long nextStartTicks, long releaseBadTicks) =>
            pressTicks < endTicks;

        /// <summary>The judgment of a release after a break or a missed press, from the one its timing gives.</summary>
        public abstract HitResult CapRescue(HitResult release);

        public abstract VsrgCredit Judged(HitResult result, long errorTicks, bool isRelease, bool isRescue);

        public abstract VsrgCredit Mine { get; }

        public abstract (long AccuracyE5, double Percent) Accuracy(long earned, long counted, int mineHits);

        public abstract int Score(long accuracyEarned, long scoreEarned, long scorableObjects, int mineHits);
    }

    /// <summary>
    /// Deterministic 100 ns tick VSRG timed-OD ruleset (ruleset 3, version 1).
    /// Uses OD 0..10 discrete hit windows with 1.5x hold release windows, dropped-hold
    /// take-up and capped rescue, weighted discrete accuracy (305/300/200/100/50/0),
    /// and rate-scaled mine penalties.
    /// </summary>
    public sealed class VsrgTimedOdRuleset : IVsrgRuleset
    {
        /// <summary>
        /// The dated version of OD judging for Mania (<c>docs/versions/od-judging-mania.md</c>), or <c>draft</c> while it
        /// can still change.
        /// </summary>
        public const string Version = "2026-12-31";

        public const long WeightMarvelous = 305L;
        public const long WeightPerfect = 300L;
        public const long WeightGreat = 200L;
        public const long WeightGood = 100L;
        public const long WeightBad = 50L;
        public const long WeightMiss = 0L;
        public const double ReleaseWindowMultiplier = 1.5;

        public ulong RulesetId => OrtrReplay.RulesetVsrgTimedOd;
        public string RulesVersion => Version;
        public string Name => "VSRG Timed OD";

        /// <summary>Computes floored 100 ns tap/head windows for OD 0..10, rate, and window scale.</summary>
        public static TickJudgeWindows ComputeWindows(VsrgJudgeConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            config.Validate();
            return ComputeScaledWindows(config, multiplier: 1.0);
        }

        /// <summary>Computes floored 100 ns hold release windows (1.5x tap windows).</summary>
        public static TickJudgeWindows ComputeReleaseWindows(VsrgJudgeConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            config.Validate();
            return ComputeScaledWindows(config, multiplier: ReleaseWindowMultiplier);
        }

        private static TickJudgeWindows ComputeScaledWindows(VsrgJudgeConfig config, double multiplier)
        {
            double od = config.EffectiveOverallDifficulty;
            double ws = config.EffectiveWindowScale;
            double rate = config.RatePermille / (double)InputTiming.RatePermilleScale;

            // Preserve the full Miss window when WindowScale < 1.0; expand Miss if WindowScale > 1.0 so Bad <= Miss.
            double missMs = (188.0 - 3.0 * od) * Math.Max(1.0, ws);
            double marvMs = Math.Min(Math.Max(1.0, 16.0 * ws), missMs);
            double perfMs = Math.Clamp((64.0 - 3.0 * od) * ws, marvMs, missMs);
            double greatMs = Math.Clamp((97.0 - 3.0 * od) * ws, perfMs, missMs);
            double goodMs = Math.Clamp((127.0 - 3.0 * od) * ws, greatMs, missMs);
            double badMs = Math.Clamp((151.0 - 3.0 * od) * ws, goodMs, missMs);

            double factor = rate * multiplier;
            return TickJudgeWindows.FromMilliseconds(
                marvMs * factor,
                perfMs * factor,
                greatMs * factor,
                goodMs * factor,
                badMs * factor,
                missMs * factor);
        }

        public TickJudgeWindows WindowsFor(VsrgJudgeConfig config) => ComputeWindows(config);

        public TickJudgeWindows ReleaseWindowsFor(VsrgJudgeConfig config) => ComputeReleaseWindows(config);

        public IVsrgJudgeSession CreateSession(IReadOnlyList<VsrgNoteEntry> notes, VsrgJudgeConfig config)
        {
            ArgumentNullException.ThrowIfNull(notes);
            ArgumentNullException.ThrowIfNull(config);
            config.Validate();
            return new TimedOdSession(notes, config, ComputeWindows(config), ComputeReleaseWindows(config), OdScoring.Instance);
        }

        /// <summary>Releases are judged with the windows <paramref name="config"/> gives, whatever the press windows are.</summary>
        public IVsrgJudgeSession CreateSession(
            IReadOnlyList<VsrgNoteEntry> notes,
            VsrgJudgeConfig config,
            TickJudgeWindows windows) =>
            CreateSession(notes, config, windows, ComputeReleaseWindows(config));

        public IVsrgJudgeSession CreateSession(
            IReadOnlyList<VsrgNoteEntry> notes,
            VsrgJudgeConfig config,
            TickJudgeWindows tapWindowsOverride,
            TickJudgeWindows releaseWindowsOverride) =>
            CreateScoredSession(notes, config, tapWindowsOverride, releaseWindowsOverride, OdScoring.Instance);

        /// <summary>
        /// A session with this ruleset's handling of presses, holds and pauses, judging with the given windows and worth.
        /// </summary>
        internal static IVsrgJudgeSession CreateScoredSession(
            IReadOnlyList<VsrgNoteEntry> notes,
            VsrgJudgeConfig config,
            TickJudgeWindows tapWindows,
            TickJudgeWindows releaseWindows,
            VsrgHoldScoring scoring)
        {
            ArgumentNullException.ThrowIfNull(notes);
            ArgumentNullException.ThrowIfNull(config);
            config.Validate();
            ArgumentNullException.ThrowIfNull(scoring);
            tapWindows.Validate();
            releaseWindows.Validate();
            return new TimedOdSession(notes, config, tapWindows, releaseWindows, scoring);
        }

        /// <summary>Ruleset 3's worth: a fixed weight per judgment, and a release after a break shows Good at best.</summary>
        private sealed class OdScoring : VsrgHoldScoring
        {
            public static readonly OdScoring Instance = new();

            public override HitResult CapRescue(HitResult release) => release switch
            {
                HitResult.Marvelous or HitResult.Perfect or HitResult.Great => HitResult.Good,
                _ => release
            };

            public override VsrgCredit Judged(HitResult result, long errorTicks, bool isRelease, bool isRescue)
            {
                long weight = result switch
                {
                    HitResult.Marvelous => WeightMarvelous,
                    HitResult.Perfect => WeightPerfect,
                    HitResult.Great => WeightGreat,
                    HitResult.Good => WeightGood,
                    HitResult.Bad => WeightBad,
                    _ => WeightMiss
                };
                return new VsrgCredit(weight, 0L, Counted: true);
            }

            // A mine hit counts as an object that earned nothing.
            public override VsrgCredit Mine => new(WeightMiss, 0L, Counted: true);

            public override (long AccuracyE5, double Percent) Accuracy(long earned, long counted, int mineHits)
            {
                if (counted <= 0)
                    return (TimingAccuracy.MaxAccuracyE5, 100.0);

                Int128 maxWeight = (Int128)WeightMarvelous * counted;
                Int128 roundedE5 = ((Int128)2 * earned * TimingAccuracy.MaxAccuracyE5 + maxWeight) / ((Int128)2 * maxWeight);
                return (Math.Clamp((long)roundedE5, 0L, TimingAccuracy.MaxAccuracyE5),
                    Math.Clamp((earned / (double)maxWeight) * 100.0, 0.0, 100.0));
            }

            public override int Score(long accuracyEarned, long scoreEarned, long scorableObjects, int mineHits)
            {
                long denomObjects = scorableObjects + mineHits;
                if (scorableObjects <= 0 || denomObjects <= 0)
                    return 0;

                Int128 maxScoreWeight = (Int128)WeightMarvelous * denomObjects;
                Int128 roundedScore = ((Int128)2 * accuracyEarned * 1_000_000L + maxScoreWeight) / ((Int128)2 * maxScoreWeight);
                return (int)Math.Clamp((long)roundedScore, 0L, 1_000_000L);
            }
        }

        private sealed class TimedOdSession : IVsrgJudgeSession, IVsrgResultSource
        {
            private readonly record struct SuspendedHold(int Slot, long PausedAtJudgedTicks, bool WasRelit);

            // Every value a summary is built from that can change during a play. Events are only appended, so their count
            // stands for their content; a hold let go early ends the combo without adding one.
            private readonly record struct SummaryState(
                int EventCount,
                int Combo,
                int MaxCombo,
                int Marvelous,
                int Perfect,
                int Great,
                int Good,
                int Bad,
                int Miss,
                int MineHits,
                int HoldDrops,
                long AccuracyEarned,
                long ScoreEarned,
                long CountedObjects);

            private readonly VsrgNoteEntry[] notes;
            private readonly int[] places;
            private readonly Dictionary<int, int>? noteIndexToSlot;
            private readonly bool[] noteJudged;
            private readonly bool[] holdTailJudged;
            private readonly bool[] holdWasDropped;
            // Holds let go early. A missed press marks a hold as dropped and leaves this unset.
            private readonly bool[] holdWasLetGo;
            private readonly VsrgHoldVisualState[] holdStates;
            private readonly int[] noteOrderByStart;
            private readonly int[][] notesByColumn;
            // By slot, the start of the note that follows in the same column, or long.MaxValue for the last.
            private readonly long[] nextNoteStarts;
            // By column, the latest time of a note that was hit: its start for a press, its end for a release.
            private readonly long[] latestHit;
            private readonly int[][] minesByColumn;
            private readonly int[] firstPendingByColumn;
            private readonly int[] firstMineByColumn;
            private readonly bool[] keyDown;
            private readonly List<int> activeHolds = new();
            private readonly List<int> relitHolds = new();
            private readonly List<int> droppedHolds = new();
            private readonly List<SuspendedHold> suspendedHolds = new();
            private readonly AppendOnlyLog<VsrgJudgeEvent> events = new();
            private readonly LiveRolls rolls;

            private readonly int keyCount;
            private readonly int ratePermille;
            private long pressOffsetTicks;
            private readonly long releaseOffsetTicks;
            private long releaseOffsetTotalTicks;
            private readonly TickJudgeWindows tapWindows;
            private readonly TickJudgeWindows releaseWindows;
            private readonly long mineWindowTicks;
            private readonly long totalScorableObjects;
            private readonly VsrgHoldScoring scoring;

            private int nextExpiringNotePos;
            private bool isPaused;
            private long pausedAtJudgedTicks;
            private bool finished;

            private int combo;
            private int maxCombo;
            private int countMarvelous;
            private int countPerfect;
            private int countGreat;
            private int countGood;
            private int countBad;
            private int countMiss;
            private int mineHits;
            private int holdDrops;
            private long accuracyEarned;
            private long scoreEarned;
            private long countedObjects;

            private VsrgJudgeSummary? summary;
            private SummaryState summaryState;
            private int timedEventCount;
            private double meanErrorMs;
            private double unstableRate;

            public Action<VsrgJudgeEvent, long>? OnResult { private get; set; }

            public void SetPressOffsetTicks(long newPressOffsetTicks)
            {
                pressOffsetTicks = newPressOffsetTicks;
                releaseOffsetTotalTicks = checked(newPressOffsetTicks + releaseOffsetTicks);
            }

            public TimedOdSession(
                IReadOnlyList<VsrgNoteEntry> sourceNotes,
                VsrgJudgeConfig config,
                TickJudgeWindows tapWindows,
                TickJudgeWindows releaseWindows,
                VsrgHoldScoring scoring)
            {
                this.scoring = scoring;
                keyCount = config.KeyCount;
                ratePermille = config.RatePermille;
                pressOffsetTicks = config.PressOffsetTicks;
                releaseOffsetTicks = config.ReleaseOffsetTicks;
                releaseOffsetTotalTicks = checked(config.PressOffsetTicks + config.ReleaseOffsetTicks);
                this.tapWindows = tapWindows;
                this.releaseWindows = releaseWindows;
                mineWindowTicks = VsrgRulesetRegistry.MineWindowTicks(ratePermille);

                notes = new VsrgNoteEntry[sourceNotes.Count];
                noteJudged = new bool[sourceNotes.Count];
                holdTailJudged = new bool[sourceNotes.Count];
                holdWasDropped = new bool[sourceNotes.Count];
                holdWasLetGo = new bool[sourceNotes.Count];
                holdStates = new VsrgHoldVisualState[sourceNotes.Count];
                keyDown = new bool[keyCount];
                firstPendingByColumn = new int[keyCount];
                firstMineByColumn = new int[keyCount];
                latestHit = new long[keyCount];
                Array.Fill(latestHit, long.MinValue);

                bool contiguous = true;
                long scorable = 0L;
                var nonMines = new List<int>(sourceNotes.Count);
                var perColNotes = new List<int>[keyCount];
                var perColMines = new List<int>[keyCount];
                for (int c = 0; c < keyCount; c++)
                {
                    perColNotes[c] = new List<int>();
                    perColMines[c] = new List<int>();
                }

                for (int i = 0; i < sourceNotes.Count; i++)
                {
                    var n = sourceNotes[i];
                    long endTicks = n.Type.HasLength() ? Math.Max(n.StartTicks, n.EndTicks) : n.StartTicks;
                    notes[i] = new VsrgNoteEntry(n.NoteIndex, n.Column, n.Type, n.StartTicks, endTicks, n.Rank);
                    if (n.NoteIndex != i) contiguous = false;

                    if (n.Column >= keyCount) continue;
                    if (n.Type == NoteType.Mine)
                    {
                        perColMines[n.Column].Add(i);
                    }
                    else
                    {
                        nonMines.Add(i);
                        perColNotes[n.Column].Add(i);
                        scorable += n.Type.HasLength() ? 2L : 1L;
                    }
                }

                totalScorableObjects = scorable;
                places = JudgingOrder.PlacesOf(notes);
                rolls = new LiveRolls(notes, places, ratePermille);
                if (!contiguous)
                {
                    noteIndexToSlot = new Dictionary<int, int>(notes.Length);
                    for (int i = 0; i < notes.Length; i++)
                        noteIndexToSlot[notes[i].NoteIndex] = i;
                }
                Comparison<int> byStart = (a, b) =>
                {
                    int cmp = notes[a].StartTicks.CompareTo(notes[b].StartTicks);
                    if (cmp != 0) return cmp;
                    return places[a].CompareTo(places[b]);
                };

                nonMines.Sort(byStart);
                noteOrderByStart = nonMines.ToArray();

                notesByColumn = new int[keyCount][];
                minesByColumn = new int[keyCount][];
                for (int c = 0; c < keyCount; c++)
                {
                    perColNotes[c].Sort(byStart);
                    perColMines[c].Sort(byStart);
                    notesByColumn[c] = perColNotes[c].ToArray();
                    minesByColumn[c] = perColMines[c].ToArray();
                }

                nextNoteStarts = new long[notes.Length];
                foreach (int[] column in notesByColumn)
                {
                    for (int i = 0; i < column.Length; i++)
                        nextNoteStarts[column[i]] = i + 1 < column.Length ? notes[column[i + 1]].StartTicks : long.MaxValue;
                }
            }

            public void AdvanceTo(long chartTicks)
            {
                if (finished || isPaused) return;
                ExpireUpTo(chartTicks, drainAll: false);
            }

            public void Pause(long chartTicks)
            {
                if (finished) return;
                long judged = checked(chartTicks - pressOffsetTicks);
                if (!isPaused)
                    ExpireUpTo(chartTicks, drainAll: false);
                isPaused = true;
                pausedAtJudgedTicks = judged;
            }

            public void Resume(long chartTicks)
            {
                if (finished) return;
                isPaused = false;
            }

            public VsrgPress Press(byte column, long chartTicks)
            {
                if (finished) return VsrgPress.Other;
                if (isPaused)
                {
                    if (column < keyCount) keyDown[column] = true;
                    return VsrgPress.Other;
                }

                ExpireUpTo(chartTicks, drainAll: false);
                long judgedTicks = checked(chartTicks - pressOffsetTicks);

                if (column >= keyCount || keyDown[column]) return VsrgPress.Other;
                keyDown[column] = true;

                // Every new press fills a live roll up again, whatever else it does.
                bool fedRoll = rolls.Press(column, judgedTicks);

                // Resume a suspended hold before targeting any new note or mine.
                for (int i = 0; i < suspendedHolds.Count; i++)
                {
                    var hold = suspendedHolds[i];
                    if (notes[hold.Slot].Column != column) continue;
                    if ((Int128)judgedTicks > (Int128)hold.PausedAtJudgedTicks + tapWindows.Miss) continue;

                    suspendedHolds.RemoveAt(i);
                    if (hold.WasRelit)
                    {
                        holdStates[hold.Slot] = VsrgHoldVisualState.DroppedRelit;
                        relitHolds.Add(hold.Slot);
                    }
                    else
                    {
                        holdStates[hold.Slot] = VsrgHoldVisualState.Active;
                        activeHolds.Add(hold.Slot);
                    }
                    return VsrgPress.Other;
                }

                FindTargetNote(column, judgedTicks, out int noteSlot, out long noteErr, out long noteAbsErr);
                // As in Etterna, a mine already passed takes no press from a note.
                FindTargetMine(column, judgedTicks, aheadOnly: noteSlot >= 0 && scoring.SwitchPoint != null,
                    out int mineSlot, out long mineErr, out long mineAbsErr);

                if (noteSlot >= 0 && (mineSlot < 0
                    || notes[noteSlot].StartTicks <= notes[mineSlot].StartTicks
                    || noteAbsErr <= mineAbsErr))
                {
                    HitNoteSlot(noteSlot, noteErr, noteAbsErr, judgedTicks);
                    return VsrgPress.Note(notes[noteSlot].NoteIndex);
                }

                if (mineSlot >= 0)
                {
                    HitMineSlot(mineSlot, mineErr, judgedTicks);
                    return VsrgPress.Other;
                }

                if (fedRoll) return VsrgPress.Other;
                return TryRelightDroppedHold(column, judgedTicks) ? VsrgPress.Other : VsrgPress.Nothing;
            }

            public void Release(byte column, long chartTicks)
            {
                if (finished) return;
                if (isPaused)
                {
                    if (column >= keyCount || !keyDown[column]) return;
                    keyDown[column] = false;
                    SuspendHoldsOnColumn(column, pausedAtJudgedTicks);
                    return;
                }

                ExpireUpTo(chartTicks, drainAll: false);
                long judgedReleaseTicks = checked(chartTicks - releaseOffsetTotalTicks);

                if (column >= keyCount || !keyDown[column]) return;
                keyDown[column] = false;

                ReleaseHoldsFromList(activeHolds, column, judgedReleaseTicks);
                ReleaseHoldsFromList(relitHolds, column, judgedReleaseTicks);
            }

            public VsrgJudgeSummary Finish()
            {
                if (!finished)
                {
                    isPaused = false;
                    ExpireUpTo(long.MaxValue, drainAll: true);
                    finished = true;
                }
                return GetCurrentSummary();
            }

            /// <summary>Returns the same instance, without allocating, until the play changes something the summary shows.</summary>
            public VsrgJudgeSummary GetCurrentSummary()
            {
                var state = new SummaryState(
                    events.Count,
                    combo,
                    maxCombo,
                    countMarvelous,
                    countPerfect,
                    countGreat,
                    countGood,
                    countBad,
                    countMiss,
                    mineHits,
                    holdDrops,
                    accuracyEarned,
                    scoreEarned,
                    countedObjects);
                if (summary == null || state != summaryState)
                {
                    summary = BuildSummary();
                    summaryState = state;
                }
                return summary;
            }

            private VsrgJudgeSummary BuildSummary()
            {
                (long accE5, double accPct) = scoring.Accuracy(accuracyEarned, countedObjects, mineHits);
                int score = scoring.Score(accuracyEarned, scoreEarned, totalScorableObjects, mineHits);

                if (timedEventCount != events.Count)
                {
                    (meanErrorMs, unstableRate) =
                        VsrgRulesetRegistry.ComputeTimingStats(events.AsSpan(), ratePermille, scoring.TimesReleases);
                    timedEventCount = events.Count;
                }
                int totalJudged = countMarvelous + countPerfect + countGreat + countGood + countBad + countMiss + mineHits;

                return new VsrgJudgeSummary(
                    score,
                    accE5,
                    accPct,
                    combo,
                    maxCombo,
                    countMarvelous,
                    countPerfect,
                    countGreat,
                    countGood,
                    countBad,
                    countMiss,
                    mineHits,
                    holdDrops,
                    totalJudged,
                    meanErrorMs,
                    unstableRate,
                    events.Snapshot());
            }

            public VsrgHoldVisualState GetHoldState(int noteIndex)
            {
                int slot = ResolveSlot(noteIndex);
                return slot >= 0 ? holdStates[slot] : VsrgHoldVisualState.Pending;
            }

            public bool IsNoteJudged(int noteIndex)
            {
                int slot = ResolveSlot(noteIndex);
                return slot >= 0 && noteJudged[slot];
            }

            public double RollLifeLeft(int noteIndex, long chartTicks) =>
                rolls.LifeLeft(ResolveSlot(noteIndex), chartTicks - pressOffsetTicks);

            public bool EverythingJudged(long chartTicks)
            {
                if (finished) return true;
                long pressTicks = checked(chartTicks - pressOffsetTicks);
                long releaseTicks = checked(chartTicks - releaseOffsetTotalTicks);
                foreach (int slot in noteOrderByStart)
                {
                    // A later press only misses the note, as no press does, but the end of a hold can still count.
                    if (!noteJudged[slot]
                        && ((Int128)pressTicks <= (Int128)notes[slot].StartTicks + tapWindows.Bad
                            || (notes[slot].Type == NoteType.Hold && ReleaseCounts(slot, releaseTicks)
                                && (pressTicks < notes[slot].EndTicks || CanBeTakenUp(slot, pressTicks)))))
                        return false;
                }

                foreach (int[] mines in minesByColumn)
                {
                    foreach (int slot in mines)
                    {
                        if (!noteJudged[slot] && (Int128)notes[slot].StartTicks + mineWindowTicks >= pressTicks) return false;
                    }
                }

                foreach (int slot in activeHolds)
                {
                    if (ReleaseCounts(slot, releaseTicks)) return false;
                }
                foreach (int slot in relitHolds)
                {
                    if (ReleaseCounts(slot, releaseTicks)) return false;
                }
                foreach (SuspendedHold hold in suspendedHolds)
                {
                    if (ReleaseCounts(hold.Slot, checked(hold.PausedAtJudgedTicks - releaseOffsetTicks))) return false;
                }
                foreach (int slot in droppedHolds)
                {
                    if (ReleaseCounts(slot, releaseTicks) && CanBeTakenUp(slot, pressTicks)) return false;
                }

                if (!rolls.AnyIsAlive) return true;
                if (rolls.AnyNeedsAPress) return false;
                // Whatever else is left is a miss, now or later. While a roll that is kept has not ended, a miss now can end a combo
                // that the end of the roll would still make longer.
                return activeHolds.Count + relitHolds.Count + suspendedHolds.Count + droppedHolds.Count == 0
                    && Array.TrueForAll(noteOrderByStart, slot => noteJudged[slot]);
            }

            // A release from here on can be more than a miss. Later than that it is one, as the hold becomes without a release.
            private bool ReleaseCounts(int slot, long releaseTicks) =>
                (Int128)releaseTicks <= (Int128)notes[slot].EndTicks + releaseWindows.Bad;

            private bool CanBeTakenUp(int slot, long pressTicks) =>
                scoring.TakesUp(pressTicks, notes[slot].EndTicks, nextNoteStarts[slot], releaseWindows.Bad);

            private int ResolveSlot(int noteIndex)
            {
                if (noteIndexToSlot is null)
                    return (uint)noteIndex < (uint)notes.Length ? noteIndex : -1;
                return noteIndexToSlot.TryGetValue(noteIndex, out int slot) ? slot : -1;
            }

            private void ExpireUpTo(long rawChartTicks, bool drainAll)
            {
                while (true)
                {
                    while (nextExpiringNotePos < noteOrderByStart.Length && noteJudged[noteOrderByStart[nextExpiringNotePos]])
                        nextExpiringNotePos++;

                    int bestKind = -1; // 0 = note head miss, 1 = hold tail miss, 2 = suspended hold expiry, 3 = roll
                    bool bestRollKept = false;
                    Int128 bestRawExpiry = Int128.MaxValue;
                    Int128 bestJudgedExpiry = 0;
                    int bestPos = -1;
                    int bestTailList = -1;
                    int bestPlace = int.MaxValue;

                    if (nextExpiringNotePos < noteOrderByStart.Length)
                    {
                        int slot = noteOrderByStart[nextExpiringNotePos];
                        Int128 expJudged = (Int128)notes[slot].StartTicks + tapWindows.Miss;
                        Int128 expRaw = expJudged + pressOffsetTicks;
                        if (drainAll || expRaw < rawChartTicks)
                        {
                            bestKind = 0;
                            bestRawExpiry = expRaw;
                            bestJudgedExpiry = expJudged;
                            bestPos = slot;
                            bestPlace = places[slot];
                        }
                    }

                    ConsiderHoldTailList(activeHolds, 0, rawChartTicks, drainAll,
                        ref bestKind, ref bestRawExpiry, ref bestJudgedExpiry, ref bestPos, ref bestTailList, ref bestPlace);
                    ConsiderHoldTailList(relitHolds, 1, rawChartTicks, drainAll,
                        ref bestKind, ref bestRawExpiry, ref bestJudgedExpiry, ref bestPos, ref bestTailList, ref bestPlace);
                    ConsiderHoldTailList(droppedHolds, 2, rawChartTicks, drainAll,
                        ref bestKind, ref bestRawExpiry, ref bestJudgedExpiry, ref bestPos, ref bestTailList, ref bestPlace);

                    for (int i = 0; i < suspendedHolds.Count; i++)
                    {
                        var hold = suspendedHolds[i];
                        Int128 expJudged = (Int128)hold.PausedAtJudgedTicks + tapWindows.Miss;
                        Int128 expRaw = expJudged + pressOffsetTicks;
                        if ((drainAll || expRaw < rawChartTicks)
                            && (bestKind < 0
                                || expRaw < bestRawExpiry
                                || (expRaw == bestRawExpiry && bestKind == 2 && places[hold.Slot] < bestPlace)))
                        {
                            bestKind = 2;
                            bestRawExpiry = expRaw;
                            bestJudgedExpiry = expJudged;
                            bestPos = i;
                            bestPlace = places[hold.Slot];
                        }
                    }

                    // On equal ticks a roll comes after everything else.
                    if (rolls.TryNextDue(rawChartTicks, pressOffsetTicks, drainAll, out int roll, out long rollTicks, out bool kept)
                        && (bestKind < 0 || (Int128)rollTicks + pressOffsetTicks < bestRawExpiry))
                    {
                        bestKind = 3;
                        bestRawExpiry = (Int128)rollTicks + pressOffsetTicks;
                        bestJudgedExpiry = rollTicks;
                        bestPos = roll;
                        bestRollKept = kept;
                    }

                    if (bestKind < 0) break;

                    if (bestKind == 0)
                    {
                        int slot = bestPos;
                        noteJudged[slot] = true;
                        nextExpiringNotePos++;
                        long expLong = VsrgRulesetRegistry.ClampInt128ToLong(bestJudgedExpiry);
                        if (notes[slot].Type == NoteType.Hold)
                        {
                            holdStates[slot] = VsrgHoldVisualState.Dropped;
                            holdWasDropped[slot] = true;
                            AddDroppedHold(slot);
                        }
                        if (notes[slot].Type == NoteType.Roll)
                            RecordMissedRollHead(slot, expLong);
                        else
                            RecordJudgment(slot, HitResult.Miss, tapWindows.Miss, isRelease: false, expLong);
                        // A later note may have been hit while this one was still open.
                        MissPassedHolds(notes[slot].Column, expLong);
                    }
                    else if (bestKind == 1)
                    {
                        var list = bestTailList == 0 ? activeHolds : bestTailList == 1 ? relitHolds : droppedHolds;
                        int slot = list[bestPos];
                        list.RemoveAt(bestPos);
                        if (bestTailList == 0 && !holdWasDropped[slot])
                        {
                            holdWasDropped[slot] = true;
                            holdDrops++;
                        }
                        holdStates[slot] = VsrgHoldVisualState.Dropped;
                        holdTailJudged[slot] = true;
                        long expLong = VsrgRulesetRegistry.ClampInt128ToLong(bestJudgedExpiry);
                        RecordJudgment(slot, HitResult.Miss, releaseWindows.Miss, isRelease: true, expLong);
                    }
                    else if (bestKind == 3)
                    {
                        int slot = rolls.Remove(bestPos);
                        if (!bestRollKept) holdDrops++;
                        SettleRoll(slot, bestRollKept, VsrgRulesetRegistry.ClampInt128ToLong(bestJudgedExpiry));
                    }
                    else
                    {
                        var hold = suspendedHolds[bestPos];
                        suspendedHolds.RemoveAt(bestPos);
                        long pausedRel = checked(hold.PausedAtJudgedTicks - releaseOffsetTicks);
                        long endTicks = notes[hold.Slot].EndTicks;
                        if ((Int128)pausedRel < (Int128)endTicks - releaseWindows.Miss)
                        {
                            holdStates[hold.Slot] = VsrgHoldVisualState.Dropped;
                            if (!holdWasDropped[hold.Slot])
                            {
                                holdWasDropped[hold.Slot] = true;
                                holdDrops++;
                            }
                            BreakComboForDrop(hold.Slot);
                            AddDroppedHold(hold.Slot);
                            MissPassedHolds(notes[hold.Slot].Column, VsrgRulesetRegistry.ClampInt128ToLong(bestJudgedExpiry));
                        }
                        else if ((Int128)pausedRel <= (Int128)endTicks + releaseWindows.Miss)
                        {
                            SettleHoldRelease(hold.Slot, pausedRel, isRescue: hold.WasRelit || holdWasDropped[hold.Slot]);
                        }
                        else
                        {
                            if (!holdWasDropped[hold.Slot])
                            {
                                holdWasDropped[hold.Slot] = true;
                                holdDrops++;
                            }
                            holdStates[hold.Slot] = VsrgHoldVisualState.Dropped;
                            holdTailJudged[hold.Slot] = true;
                            RecordJudgment(hold.Slot, HitResult.Miss, releaseWindows.Miss, isRelease: true, pausedRel);
                        }
                    }
                }
            }

            private void ConsiderHoldTailList(
                List<int> list,
                int listId,
                long rawChartTicks,
                bool drainAll,
                ref int bestKind,
                ref Int128 bestRawExpiry,
                ref Int128 bestJudgedExpiry,
                ref int bestPos,
                ref int bestTailList,
                ref int bestPlace)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    int slot = list[i];
                    Int128 expJudged = (Int128)notes[slot].EndTicks + releaseWindows.Miss;
                    Int128 expRaw = expJudged + releaseOffsetTotalTicks;
                    if (!drainAll && expRaw >= rawChartTicks) continue;

                    bool better = bestKind < 0
                        || expRaw < bestRawExpiry
                        || (expRaw == bestRawExpiry && bestKind == 1 && places[slot] < bestPlace);
                    if (better)
                    {
                        bestKind = 1;
                        bestRawExpiry = expRaw;
                        bestJudgedExpiry = expJudged;
                        bestPos = i;
                        bestTailList = listId;
                        bestPlace = places[slot];
                    }
                }
            }

            private void FindTargetNote(byte column, long judgedTicks, out int targetSlot, out long errorTicks, out long absErrorTicks)
            {
                targetSlot = -1;
                errorTicks = 0L;
                absErrorTicks = 0L;

                int[] colNotes = notesByColumn[column];
                ref int cursor = ref firstPendingByColumn[column];
                while (cursor < colNotes.Length && noteJudged[colNotes[cursor]])
                    cursor++;

                var choice = new NoteChoice(judgedTicks, scoring.SwitchPoint);
                for (int i = cursor; i < colNotes.Length; i++)
                {
                    int slot = colNotes[i];
                    if (noteJudged[slot]) continue;

                    Int128 diff = (Int128)judgedTicks - notes[slot].StartTicks;
                    if (diff < -(Int128)tapWindows.Miss) break;
                    // While a roll of the lane is alive, a note farther than its reach leaves the press to the roll.
                    if (rolls.KeepsFrom(column, notes[slot].StartTicks, judgedTicks)) continue;
                    if (diff <= tapWindows.Miss && !choice.Offer(slot, notes[slot].StartTicks)) break;
                }

                if (choice.Note < 0) return;
                targetSlot = choice.Note;
                errorTicks = judgedTicks - notes[targetSlot].StartTicks;
                absErrorTicks = Math.Abs(errorTicks);
            }

            // With aheadOnly, a mine before the press is not looked at; it keeps its place for a press with no note.
            private void FindTargetMine(
                byte column, long judgedTicks, bool aheadOnly, out int targetSlot, out long errorTicks, out long absErrorTicks)
            {
                targetSlot = -1;
                errorTicks = 0L;
                absErrorTicks = 0L;

                int[] colMines = minesByColumn[column];
                ref int cursor = ref firstMineByColumn[column];
                while (cursor < colMines.Length)
                {
                    int slot = colMines[cursor];
                    if (noteJudged[slot] || (Int128)notes[slot].StartTicks + mineWindowTicks < judgedTicks)
                        cursor++;
                    else
                        break;
                }

                for (int i = cursor; i < colMines.Length; i++)
                {
                    int slot = colMines[i];
                    if (noteJudged[slot] || (aheadOnly && notes[slot].StartTicks < judgedTicks)) continue;

                    Int128 diff = (Int128)judgedTicks - notes[slot].StartTicks;
                    if (diff < -(Int128)mineWindowTicks) break;

                    Int128 absDiff = diff < 0 ? -diff : diff;
                    if (absDiff <= mineWindowTicks)
                    {
                        targetSlot = slot;
                        errorTicks = (long)diff;
                        absErrorTicks = (long)absDiff;
                        return;
                    }
                }
            }

            private void HitNoteSlot(int slot, long errorTicks, long absErrorTicks, long judgedTicks)
            {
                noteJudged[slot] = true;
                var result = tapWindows.JudgeAbsoluteError(absErrorTicks);
                if (notes[slot].Type == NoteType.Roll)
                {
                    HitRollHead(slot, result, errorTicks, judgedTicks);
                    return;
                }
                RecordJudgment(slot, result, errorTicks, isRelease: false, judgedTicks);

                if (notes[slot].Type == NoteType.Hold)
                {
                    if (result == HitResult.Miss)
                    {
                        holdWasDropped[slot] = true;
                        if (judgedTicks < notes[slot].EndTicks)
                        {
                            holdStates[slot] = VsrgHoldVisualState.DroppedRelit;
                            relitHolds.Add(slot);
                        }
                        else
                        {
                            holdStates[slot] = VsrgHoldVisualState.Dropped;
                            AddDroppedHold(slot);
                        }
                    }
                    else
                    {
                        holdStates[slot] = VsrgHoldVisualState.Active;
                        activeHolds.Add(slot);
                    }
                }

                if (result != HitResult.Miss) RememberHit(notes[slot].Column, notes[slot].StartTicks, judgedTicks);
            }

            private void HitRollHead(int slot, HitResult result, long errorTicks, long judgedTicks)
            {
                if (result == HitResult.Miss)
                {
                    RecordMissedRollHead(slot, judgedTicks);
                    return;
                }

                RecordJudgment(slot, result, errorTicks, isRelease: false, judgedTicks);
                rolls.Start(slot, judgedTicks, (int)result, errorTicks);
                holdStates[slot] = VsrgHoldVisualState.Active;
                RememberHit(notes[slot].Column, notes[slot].StartTicks, judgedTicks);
            }

            // A missed head ends the roll in a miss at once: such a roll is never alive.
            private void RecordMissedRollHead(int slot, long judgedTicks)
            {
                RecordJudgment(slot, HitResult.Miss, tapWindows.Miss, isRelease: false, judgedTicks);
                SettleRoll(slot, kept: false, judgedTicks);
            }

            // Nothing the player does judges the end of a roll: a kept one has its head's judgment, a dropped one a miss.
            // A dropped roll is settled where it is dropped, so that the combo ends there.
            private void SettleRoll(int slot, bool kept, long judgedTicks)
            {
                holdStates[slot] = kept ? VsrgHoldVisualState.Completed : VsrgHoldVisualState.Dropped;
                HitResult result = kept ? (HitResult)rolls.HeadGrade(slot) : HitResult.Miss;
                long headErrorTicks = kept ? rolls.HeadErrorTicks(slot) : 0L;
                RecordJudgment(slot, result, headErrorTicks, isRelease: true, judgedTicks, isRollEnd: true);
            }

            private void HitMineSlot(int slot, long errorTicks, long judgedTicks)
            {
                noteJudged[slot] = true;
                mineHits++;
                combo = 0;
                VsrgCredit credit = scoring.Mine;
                AddCredit(credit);
                var made = new VsrgJudgeEvent(
                    notes[slot].NoteIndex,
                    notes[slot].Column,
                    HitResult.Miss,
                    errorTicks,
                    IsRelease: false,
                    IsMineHit: true,
                    judgedTicks);
                events.Add(made);
                OnResult?.Invoke(made, credit.Accuracy);
            }

            private bool TryRelightDroppedHold(byte column, long judgedTicks)
            {
                int bestPos = -1;
                long bestStart = long.MaxValue;
                for (int i = 0; i < droppedHolds.Count; i++)
                {
                    int slot = droppedHolds[i];
                    if (notes[slot].Column != column || holdTailJudged[slot]) continue;
                    if (!CanBeTakenUp(slot, judgedTicks)) continue;
                    if (notes[slot].StartTicks < bestStart)
                    {
                        bestStart = notes[slot].StartTicks;
                        bestPos = i;
                    }
                }

                if (bestPos < 0) return false;
                int chosen = droppedHolds[bestPos];
                droppedHolds.RemoveAt(bestPos);
                holdStates[chosen] = VsrgHoldVisualState.DroppedRelit;
                relitHolds.Add(chosen);
                return true;
            }

            private void SuspendHoldsOnColumn(byte column, long pausedTicks)
            {
                for (int i = 0; i < activeHolds.Count; )
                {
                    int slot = activeHolds[i];
                    if (notes[slot].Column != column) { i++; continue; }
                    activeHolds.RemoveAt(i);
                    suspendedHolds.Add(new SuspendedHold(slot, pausedTicks, WasRelit: false));
                }
                for (int i = 0; i < relitHolds.Count; )
                {
                    int slot = relitHolds[i];
                    if (notes[slot].Column != column) { i++; continue; }
                    relitHolds.RemoveAt(i);
                    suspendedHolds.Add(new SuspendedHold(slot, pausedTicks, WasRelit: true));
                }
            }

            private void ReleaseHoldsFromList(List<int> list, byte column, long judgedReleaseTicks)
            {
                for (int i = 0; i < list.Count; )
                {
                    int slot = list[i];
                    if (notes[slot].Column != column)
                    {
                        i++;
                        continue;
                    }

                    list.RemoveAt(i);
                    long endTicks = notes[slot].EndTicks;
                    if ((Int128)judgedReleaseTicks < (Int128)endTicks - releaseWindows.Miss)
                    {
                        holdStates[slot] = VsrgHoldVisualState.Dropped;
                        if (!holdWasDropped[slot])
                        {
                            holdWasDropped[slot] = true;
                            holdDrops++;
                        }
                        BreakComboForDrop(slot);
                        AddDroppedHold(slot);
                        MissPassedHolds(column, judgedReleaseTicks);
                    }
                    else
                    {
                        SettleHoldRelease(slot, judgedReleaseTicks, isRescue: holdWasDropped[slot]);
                    }
                }
            }

            // A hold let go early ends the combo, as often as the ruleset counts it.
            private void BreakComboForDrop(int slot)
            {
                if (scoring.EveryDropEndsCombo || !holdWasLetGo[slot]) combo = 0;
                holdWasLetGo[slot] = true;
            }

            private void SettleHoldRelease(int slot, long judgedReleaseTicks, bool isRescue)
            {
                Int128 diff = (Int128)judgedReleaseTicks - notes[slot].EndTicks;
                Int128 absDiff = diff < 0 ? -diff : diff;
                HitResult raw = releaseWindows.JudgeAbsoluteError(VsrgRulesetRegistry.ClampInt128ToLong(absDiff));
                HitResult finalResult = isRescue ? scoring.CapRescue(raw) : raw;

                holdTailJudged[slot] = true;
                if (finalResult == HitResult.Miss)
                {
                    holdStates[slot] = VsrgHoldVisualState.Dropped;
                    if (!holdWasDropped[slot])
                    {
                        holdWasDropped[slot] = true;
                        holdDrops++;
                    }
                }
                else
                {
                    holdStates[slot] = VsrgHoldVisualState.Completed;
                }

                RecordJudgment(
                    slot, finalResult, VsrgRulesetRegistry.ClampInt128ToLong(diff), isRelease: true, judgedReleaseTicks, isRescue);
                if (finalResult != HitResult.Miss) RememberHit(notes[slot].Column, notes[slot].EndTicks, judgedReleaseTicks);
            }

            // Called after a hit is counted, so that the hit's miss of an earlier hold comes after it, as in osu!lazer.
            private void RememberHit(int column, long objectTicks, long judgedTicks)
            {
                if (objectTicks > latestHit[column]) latestHit[column] = objectTicks;
                MissPassedHolds(column, judgedTicks);
            }

            // Misses the release of every dropped hold of the column that ended before a note that was hit, earliest start
            // first and then in the judging order.
            private void MissPassedHolds(int column, long judgedTicks)
            {
                if (!scoring.HitsPassDroppedHolds) return;

                while (true)
                {
                    int passed = -1;
                    foreach (int slot in droppedHolds)
                    {
                        if (notes[slot].Column != column || holdTailJudged[slot] || notes[slot].EndTicks >= latestHit[column]) continue;
                        if (passed < 0 || notes[slot].StartTicks < notes[passed].StartTicks
                            || (notes[slot].StartTicks == notes[passed].StartTicks && places[slot] < places[passed]))
                            passed = slot;
                    }

                    if (passed < 0) return;
                    droppedHolds.Remove(passed);
                    holdStates[passed] = VsrgHoldVisualState.Dropped;
                    holdTailJudged[passed] = true;
                    RecordJudgment(passed, HitResult.Miss, releaseWindows.Miss, isRelease: true, judgedTicks);
                }
            }

            private void AddCredit(VsrgCredit credit)
            {
                accuracyEarned += credit.Accuracy;
                scoreEarned += credit.Score;
                if (credit.Counted) countedObjects++;
            }

            private void AddDroppedHold(int slot)
            {
                if (!droppedHolds.Contains(slot))
                    droppedHolds.Add(slot);
            }

            private void RecordJudgment(
                int slot,
                HitResult result,
                long errorTicks,
                bool isRelease,
                long judgedTicks,
                bool isRescue = false,
                bool isRollEnd = false)
            {
                switch (result)
                {
                    case HitResult.Marvelous: countMarvelous++; combo++; break;
                    case HitResult.Perfect: countPerfect++; combo++; break;
                    case HitResult.Great: countGreat++; combo++; break;
                    case HitResult.Good: countGood++; combo++; break;
                    case HitResult.Bad: countBad++; combo++; break;
                    case HitResult.Miss: countMiss++; combo = 0; break;
                }

                if (combo > maxCombo) maxCombo = combo;
                // The end of a roll is worth what its head is worth, and has no distance of its own.
                VsrgCredit credit = scoring.Judged(result, errorTicks, isRelease && !isRollEnd, isRescue);
                AddCredit(credit);

                var made = new VsrgJudgeEvent(
                    notes[slot].NoteIndex,
                    notes[slot].Column,
                    result,
                    isRollEnd ? 0L : errorTicks,
                    isRelease,
                    IsMineHit: false,
                    judgedTicks,
                    isRollEnd);
                events.Add(made);
                OnResult?.Invoke(made, credit.Accuracy);
            }
        }
    }
}
