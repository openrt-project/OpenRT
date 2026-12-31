using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Timing;

namespace OpenRT.Gameplay.Scoring
{
    /// <summary>
    /// Deterministic 100 ns tick VSRG continuous-accuracy ruleset (ruleset 2, version 1).
    /// Uses rate-scaled <see cref="JudgeLevels"/> (J4..J9) windows with <see cref="TimingAccuracy"/>
    /// continuous Gaussian accuracy, hold drop and take-up without release timing windows,
    /// and rate-scaled mine hit detection with continuous penalty.
    /// </summary>
    public sealed class VsrgContinuousRuleset : IVsrgRuleset
    {
        /// <summary>
        /// The dated version of Etterna J4 to J9 judging (<c>docs/versions/etterna-judging.md</c>), or <c>draft</c> while
        /// it can still change.
        /// </summary>
        public const string Version = "2026-12-31";

        public const double MinePenaltyPoints = -7.0;

        public ulong RulesetId => OrtrReplay.RulesetVsrgContinuous;
        public string RulesVersion => Version;
        public string Name => "VSRG Continuous";

        /// <summary>Computes floored 100 ns tick windows from <paramref name="config"/>.</summary>
        public static TickJudgeWindows ComputeWindows(VsrgJudgeConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            config.Validate();

            int judgeLevel = config.EffectiveJudgeLevel;
            double ws = config.EffectiveWindowScale;
            double rate = config.RatePermille / (double)InputTiming.RatePermilleScale;
            var baseW = JudgeLevels.WindowsOf(judgeLevel);

            double missMs = JudgeLevels.BadWindowMs * Math.Max(1.0, ws);
            double marvMs = Math.Min(baseW.Marvelous * ws, missMs);
            double perfMs = Math.Clamp(baseW.Perfect * ws, marvMs, missMs);
            double greatMs = Math.Clamp(baseW.Great * ws, perfMs, missMs);
            double goodMs = Math.Clamp(baseW.Good * ws, greatMs, missMs);
            double badMs = Math.Clamp(JudgeLevels.BadWindowMs * ws, goodMs, missMs);

            return TickJudgeWindows.FromMilliseconds(
                marvMs * rate,
                perfMs * rate,
                greatMs * rate,
                goodMs * rate,
                badMs * rate,
                missMs * rate);
        }

        public TickJudgeWindows WindowsFor(VsrgJudgeConfig config) => ComputeWindows(config);

        public TickJudgeWindows ReleaseWindowsFor(VsrgJudgeConfig config) => ComputeWindows(config);

        public IVsrgJudgeSession CreateSession(IReadOnlyList<VsrgNoteEntry> notes, VsrgJudgeConfig config)
        {
            ArgumentNullException.ThrowIfNull(notes);
            ArgumentNullException.ThrowIfNull(config);
            config.Validate();
            TickJudgeWindows windows = ComputeWindows(config);
            return new ContinuousSession(notes, config, windows, windows);
        }

        public IVsrgJudgeSession CreateSession(
            IReadOnlyList<VsrgNoteEntry> notes,
            VsrgJudgeConfig config,
            TickJudgeWindows windows) =>
            CreateSession(notes, config, windows, windows);

        public IVsrgJudgeSession CreateSession(
            IReadOnlyList<VsrgNoteEntry> notes,
            VsrgJudgeConfig config,
            TickJudgeWindows windows,
            TickJudgeWindows releaseWindows)
        {
            ArgumentNullException.ThrowIfNull(notes);
            ArgumentNullException.ThrowIfNull(config);
            config.Validate();
            windows.Validate();
            releaseWindows.Validate();
            return new ContinuousSession(notes, config, windows, releaseWindows);
        }

        private sealed class ContinuousSession : IVsrgJudgeSession
        {
            private readonly record struct SuspendedHold(int Slot, long PausedAtJudgedTicks);

            // Every value a summary is built from that can change during a play. Events are only appended, so their count
            // stands for their content.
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
                long JudgedCount,
                double EarnedPoints,
                double ScoreEarned);

            private readonly VsrgNoteEntry[] notes;
            private readonly int[] places;
            private readonly Dictionary<int, int>? noteIndexToSlot;
            private readonly bool[] noteJudged;
            private readonly VsrgHoldVisualState[] holdStates;
            private readonly int[] noteOrderByStart;
            private readonly int[][] notesByColumn;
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
            private readonly TickJudgeWindows windows;
            private readonly TickJudgeWindows releaseWindows;
            private readonly long mineWindowTicks;
            private readonly double timingScale;
            private readonly int totalScorable;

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
            private long judgedCount;
            private double earnedPoints;
            private double scoreEarned;

            private VsrgJudgeSummary? summary;
            private SummaryState summaryState;
            private int timedEventCount;
            private double meanErrorMs;
            private double unstableRate;

            public void SetPressOffsetTicks(long newPressOffsetTicks)
            {
                pressOffsetTicks = newPressOffsetTicks;
                releaseOffsetTotalTicks = checked(newPressOffsetTicks + releaseOffsetTicks);
            }

            public ContinuousSession(
                IReadOnlyList<VsrgNoteEntry> sourceNotes,
                VsrgJudgeConfig config,
                TickJudgeWindows windows,
                TickJudgeWindows releaseWindows)
            {
                keyCount = config.KeyCount;
                ratePermille = config.RatePermille;
                pressOffsetTicks = config.PressOffsetTicks;
                releaseOffsetTicks = config.ReleaseOffsetTicks;
                releaseOffsetTotalTicks = checked(config.PressOffsetTicks + config.ReleaseOffsetTicks);
                this.windows = windows;
                this.releaseWindows = releaseWindows;
                mineWindowTicks = VsrgRulesetRegistry.MineWindowTicks(ratePermille);
                timingScale = TimingAccuracy.ScaleOf(windows, ratePermille);

                notes = new VsrgNoteEntry[sourceNotes.Count];
                noteJudged = new bool[sourceNotes.Count];
                holdStates = new VsrgHoldVisualState[sourceNotes.Count];
                keyDown = new bool[keyCount];
                firstPendingByColumn = new int[keyCount];
                firstMineByColumn = new int[keyCount];

                bool contiguous = true;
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
                    }
                }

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
                totalScorable = noteOrderByStart.Length;

                notesByColumn = new int[keyCount][];
                minesByColumn = new int[keyCount][];
                for (int c = 0; c < keyCount; c++)
                {
                    perColNotes[c].Sort(byStart);
                    perColMines[c].Sort(byStart);
                    notesByColumn[c] = perColNotes[c].ToArray();
                    minesByColumn[c] = perColMines[c].ToArray();
                }
            }

            public void AdvanceTo(long chartTicks)
            {
                if (finished || isPaused) return;
                ExpireUpTo(checked(chartTicks - pressOffsetTicks), drainAll: false);
            }

            public void Pause(long chartTicks)
            {
                if (finished) return;
                long judged = checked(chartTicks - pressOffsetTicks);
                if (!isPaused)
                    ExpireUpTo(judged, drainAll: false);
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

                long judgedTicks = checked(chartTicks - pressOffsetTicks);
                ExpireUpTo(judgedTicks, drainAll: false);

                if (column >= keyCount || keyDown[column]) return VsrgPress.Other;
                keyDown[column] = true;

                // Every new press fills a live roll up again, whatever else it does.
                bool fedRoll = rolls.Press(column, judgedTicks);

                // Resume a suspended hold before targeting any new note or mine.
                for (int i = 0; i < suspendedHolds.Count; i++)
                {
                    var hold = suspendedHolds[i];
                    if (notes[hold.Slot].Column != column) continue;
                    if ((Int128)judgedTicks > (Int128)hold.PausedAtJudgedTicks + windows.Miss) continue;

                    suspendedHolds.RemoveAt(i);
                    if (judgedTicks >= notes[hold.Slot].EndTicks)
                    {
                        holdStates[hold.Slot] = VsrgHoldVisualState.Completed;
                    }
                    else
                    {
                        holdStates[hold.Slot] = VsrgHoldVisualState.Active;
                        activeHolds.Add(hold.Slot);
                    }
                    return VsrgPress.Other;
                }

                FindTargetNote(column, judgedTicks, out int noteSlot, out long noteErr, out long noteAbsErr);
                FindTargetMine(column, judgedTicks, out int mineSlot, out long mineErr, out long mineAbsErr);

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
                    SuspendActiveHoldsOnColumn(column, pausedAtJudgedTicks);
                    UnrelightHoldsOnColumn(column, pausedAtJudgedTicks);
                    return;
                }

                long judgedPressTicks = checked(chartTicks - pressOffsetTicks);
                long judgedReleaseTicks = checked(chartTicks - releaseOffsetTotalTicks);
                ExpireUpTo(judgedPressTicks, drainAll: false);

                if (column >= keyCount || !keyDown[column]) return;
                keyDown[column] = false;

                UnrelightHoldsOnColumn(column, judgedPressTicks);

                for (int i = 0; i < activeHolds.Count; )
                {
                    int slot = activeHolds[i];
                    if (notes[slot].Column != column)
                    {
                        i++;
                        continue;
                    }

                    activeHolds.RemoveAt(i);
                    bool earlyDrop = (Int128)judgedReleaseTicks < (Int128)notes[slot].EndTicks - releaseWindows.Miss;
                    if (earlyDrop)
                    {
                        holdStates[slot] = VsrgHoldVisualState.Dropped;
                        holdDrops++;
                        if (judgedPressTicks < notes[slot].EndTicks)
                            AddDroppedHold(slot);
                        RecordHoldDrop(slot, judgedReleaseTicks);
                    }
                    else
                    {
                        holdStates[slot] = VsrgHoldVisualState.Completed;
                    }
                }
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
                    judgedCount,
                    earnedPoints,
                    scoreEarned);
                if (summary == null || state != summaryState)
                {
                    summary = BuildSummary();
                    summaryState = state;
                }
                return summary;
            }

            private VsrgJudgeSummary BuildSummary()
            {
                double accPct;
                long accE5;
                if (judgedCount == 0 && mineHits > 0)
                {
                    accPct = 0.0;
                    accE5 = 0L;
                }
                else
                {
                    accPct = TimingAccuracy.PercentFromPoints(earnedPoints, judgedCount);
                    accE5 = TimingAccuracy.AccuracyE5FromPoints(earnedPoints, judgedCount);
                }

                int score = totalScorable <= 0
                    ? 0
                    : Math.Clamp((int)Math.Floor((Math.Max(0.0, scoreEarned) / totalScorable) * 1_000_000.0 + 0.5), 0, 1_000_000);

                if (timedEventCount != events.Count)
                {
                    (meanErrorMs, unstableRate) = VsrgRulesetRegistry.ComputeTimingStats(events.AsSpan(), ratePermille);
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
                foreach (int slot in noteOrderByStart)
                {
                    // A later press only misses the note, as no press does.
                    if (!noteJudged[slot] && (Int128)pressTicks <= (Int128)notes[slot].StartTicks + windows.Bad) return false;
                }

                foreach (int[] mines in minesByColumn)
                {
                    foreach (int slot in mines)
                    {
                        if (!noteJudged[slot] && (Int128)notes[slot].StartTicks + mineWindowTicks >= pressTicks) return false;
                    }
                }

                // A key let go breaks its hold until shortly before the end. A pause tells the time by the press clock.
                long earliestRelease = Math.Min(pressTicks, checked(chartTicks - releaseOffsetTotalTicks));
                foreach (int slot in activeHolds)
                {
                    if (LetGoBreaks(slot, earliestRelease)) return false;
                }
                foreach (SuspendedHold hold in suspendedHolds)
                {
                    // Pressed again after its end, it is complete.
                    if (LetGoBreaks(hold.Slot, hold.PausedAtJudgedTicks)
                        || (pressTicks < notes[hold.Slot].EndTicks && LetGoBreaks(hold.Slot, earliestRelease)))
                        return false;
                }
                // A dropped hold is only drawn as taken up again, and the end of a roll that is kept adds nothing.
                return !rolls.AnyNeedsAPress;
            }

            private bool LetGoBreaks(int slot, long releaseTicks) => (Int128)releaseTicks < (Int128)notes[slot].EndTicks - releaseWindows.Miss;

            public bool IsHeldToEnd(int noteIndex, long chartTicks)
            {
                int slot = ResolveSlot(noteIndex);
                return slot >= 0 && (Int128)chartTicks - pressOffsetTicks >= notes[slot].EndTicks && activeHolds.Contains(slot);
            }

            private int ResolveSlot(int noteIndex)
            {
                if (noteIndexToSlot is null)
                    return (uint)noteIndex < (uint)notes.Length ? noteIndex : -1;
                return noteIndexToSlot.TryGetValue(noteIndex, out int slot) ? slot : -1;
            }

            private void ExpireUpTo(long judgedTicks, bool drainAll)
            {
                // Prune relit and dropped holds whose bodies have passed the receptor.
                for (int i = relitHolds.Count - 1; i >= 0; i--)
                {
                    int slot = relitHolds[i];
                    if (drainAll || notes[slot].EndTicks <= judgedTicks)
                    {
                        relitHolds.RemoveAt(i);
                        holdStates[slot] = VsrgHoldVisualState.Dropped;
                    }
                }
                for (int i = droppedHolds.Count - 1; i >= 0; i--)
                {
                    if (drainAll || notes[droppedHolds[i]].EndTicks <= judgedTicks)
                        droppedHolds.RemoveAt(i);
                }

                while (true)
                {
                    while (nextExpiringNotePos < noteOrderByStart.Length && noteJudged[noteOrderByStart[nextExpiringNotePos]])
                        nextExpiringNotePos++;

                    int bestKind = -1; // 0 = active hold completion, 1 = note head miss, 2 = suspended hold expiry, 3 = roll
                    bool bestRollKept = false;
                    Int128 bestExpiry = Int128.MaxValue;
                    int bestPos = -1;

                    for (int i = 0; i < activeHolds.Count; i++)
                    {
                        long endTicks = notes[activeHolds[i]].EndTicks;
                        if (drainAll || endTicks <= judgedTicks)
                        {
                            Int128 exp = endTicks;
                            if (bestKind < 0 || exp < bestExpiry || (exp == bestExpiry && bestKind == 0 && places[activeHolds[i]] < places[activeHolds[bestPos]]))
                            {
                                bestKind = 0;
                                bestExpiry = exp;
                                bestPos = i;
                            }
                        }
                    }

                    if (nextExpiringNotePos < noteOrderByStart.Length)
                    {
                        int slot = noteOrderByStart[nextExpiringNotePos];
                        Int128 exp = (Int128)notes[slot].StartTicks + windows.Miss;
                        if ((drainAll || exp < judgedTicks) && (bestKind < 0 || exp < bestExpiry))
                        {
                            bestKind = 1;
                            bestExpiry = exp;
                            bestPos = slot;
                        }
                    }

                    for (int i = 0; i < suspendedHolds.Count; i++)
                    {
                        Int128 exp = (Int128)suspendedHolds[i].PausedAtJudgedTicks + windows.Miss;
                        if ((drainAll || exp < judgedTicks) && (bestKind < 0 || exp < bestExpiry))
                        {
                            bestKind = 2;
                            bestExpiry = exp;
                            bestPos = i;
                        }
                    }

                    // On equal ticks a roll comes after everything else.
                    if (rolls.TryNextDue(judgedTicks, 0L, drainAll, out int roll, out long rollTicks, out bool kept)
                        && (bestKind < 0 || rollTicks < bestExpiry))
                    {
                        bestKind = 3;
                        bestExpiry = rollTicks;
                        bestPos = roll;
                        bestRollKept = kept;
                    }

                    if (bestKind < 0) break;

                    if (bestKind == 0)
                    {
                        int slot = activeHolds[bestPos];
                        activeHolds.RemoveAt(bestPos);
                        holdStates[slot] = VsrgHoldVisualState.Completed;
                    }
                    else if (bestKind == 1)
                    {
                        int slot = bestPos;
                        noteJudged[slot] = true;
                        nextExpiringNotePos++;
                        long expLong = VsrgRulesetRegistry.ClampInt128ToLong(bestExpiry);
                        if (notes[slot].Type == NoteType.Hold)
                        {
                            holdStates[slot] = VsrgHoldVisualState.Dropped;
                            if (!drainAll && expLong < notes[slot].EndTicks && judgedTicks < notes[slot].EndTicks)
                                AddDroppedHold(slot);
                        }
                        RecordMiss(slot, expLong);
                        if (notes[slot].Type == NoteType.Roll)
                        {
                            holdStates[slot] = VsrgHoldVisualState.Dropped;
                            RecordHoldDrop(slot, expLong, isRollEnd: true);
                        }
                    }
                    else if (bestKind == 3)
                    {
                        // As in Etterna, a kept roll adds nothing and a dropped one costs what a dropped hold does.
                        int slot = rolls.Remove(bestPos);
                        holdStates[slot] = bestRollKept ? VsrgHoldVisualState.Completed : VsrgHoldVisualState.Dropped;
                        if (!bestRollKept)
                        {
                            holdDrops++;
                            RecordHoldDrop(slot, VsrgRulesetRegistry.ClampInt128ToLong(bestExpiry), isRollEnd: true);
                        }
                    }
                    else
                    {
                        var hold = suspendedHolds[bestPos];
                        suspendedHolds.RemoveAt(bestPos);
                        bool earlyDrop = (Int128)hold.PausedAtJudgedTicks < (Int128)notes[hold.Slot].EndTicks - releaseWindows.Miss;
                        if (earlyDrop)
                        {
                            holdStates[hold.Slot] = VsrgHoldVisualState.Dropped;
                            holdDrops++;
                            if (!drainAll && judgedTicks < notes[hold.Slot].EndTicks)
                                AddDroppedHold(hold.Slot);
                            RecordHoldDrop(hold.Slot, hold.PausedAtJudgedTicks);
                        }
                        else
                        {
                            holdStates[hold.Slot] = VsrgHoldVisualState.Completed;
                        }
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

                for (int i = cursor; i < colNotes.Length; i++)
                {
                    int slot = colNotes[i];
                    if (noteJudged[slot]) continue;

                    Int128 diff = (Int128)judgedTicks - notes[slot].StartTicks;
                    if (diff < -(Int128)windows.Miss) break;
                    // While a roll of the lane is alive, a note farther than its reach leaves the press to the roll.
                    if (rolls.KeepsFrom(column, notes[slot].StartTicks, judgedTicks)) continue;

                    Int128 absDiff = diff < 0 ? -diff : diff;
                    if (absDiff <= windows.Miss)
                    {
                        targetSlot = slot;
                        errorTicks = (long)diff;
                        absErrorTicks = (long)absDiff;
                        return;
                    }
                }
            }

            private void FindTargetMine(byte column, long judgedTicks, out int targetSlot, out long errorTicks, out long absErrorTicks)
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
                    if (noteJudged[slot]) continue;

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
                var result = windows.JudgeAbsoluteError(absErrorTicks);
                RecordNoteHit(slot, result, errorTicks, judgedTicks);

                if (notes[slot].Type == NoteType.Roll)
                {
                    // As in Etterna, a roll whose head is missed costs a drop on top of the head's miss.
                    if (result == HitResult.Miss)
                    {
                        holdStates[slot] = VsrgHoldVisualState.Dropped;
                        RecordHoldDrop(slot, judgedTicks, isRollEnd: true);
                    }
                    else
                    {
                        rolls.Start(slot, judgedTicks, (int)result, errorTicks);
                        holdStates[slot] = VsrgHoldVisualState.Active;
                    }
                }

                if (notes[slot].Type == NoteType.Hold)
                {
                    if (result == HitResult.Miss)
                    {
                        // The key is down: the hold is judged no further, and shown as one taken up again until the key is
                        // let go.
                        bool stillRuns = judgedTicks < notes[slot].EndTicks;
                        holdStates[slot] = stillRuns ? VsrgHoldVisualState.DroppedRelit : VsrgHoldVisualState.Dropped;
                        if (stillRuns)
                            relitHolds.Add(slot);
                    }
                    else if (judgedTicks >= notes[slot].EndTicks)
                    {
                        holdStates[slot] = VsrgHoldVisualState.Completed;
                    }
                    else
                    {
                        holdStates[slot] = VsrgHoldVisualState.Active;
                        activeHolds.Add(slot);
                    }
                }
            }

            private void HitMineSlot(int slot, long errorTicks, long judgedTicks)
            {
                noteJudged[slot] = true;
                mineHits++;
                combo = 0;
                earnedPoints += MinePenaltyPoints;
                scoreEarned -= 0.5;
                events.Add(new VsrgJudgeEvent(
                    notes[slot].NoteIndex,
                    notes[slot].Column,
                    HitResult.Miss,
                    errorTicks,
                    IsRelease: false,
                    IsMineHit: true,
                    judgedTicks));
            }

            private bool TryRelightDroppedHold(byte column, long judgedTicks)
            {
                int bestPos = -1;
                long bestStart = long.MaxValue;
                for (int i = 0; i < droppedHolds.Count; i++)
                {
                    int slot = droppedHolds[i];
                    if (notes[slot].Column != column) continue;
                    if (judgedTicks >= notes[slot].EndTicks) continue;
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

            private void SuspendActiveHoldsOnColumn(byte column, long pausedTicks)
            {
                for (int i = 0; i < activeHolds.Count; )
                {
                    int slot = activeHolds[i];
                    if (notes[slot].Column != column)
                    {
                        i++;
                        continue;
                    }
                    activeHolds.RemoveAt(i);
                    suspendedHolds.Add(new SuspendedHold(slot, pausedTicks));
                }
            }

            private void UnrelightHoldsOnColumn(byte column, long judgedTicks)
            {
                for (int i = 0; i < relitHolds.Count; )
                {
                    int slot = relitHolds[i];
                    if (notes[slot].Column != column)
                    {
                        i++;
                        continue;
                    }
                    relitHolds.RemoveAt(i);
                    holdStates[slot] = VsrgHoldVisualState.Dropped;
                    if (judgedTicks < notes[slot].EndTicks)
                        AddDroppedHold(slot);
                }
            }

            private void AddDroppedHold(int slot)
            {
                if (!droppedHolds.Contains(slot))
                    droppedHolds.Add(slot);
            }

            private void RecordNoteHit(int slot, HitResult result, long errorTicks, long judgedTicks)
            {
                if (result == HitResult.Miss)
                {
                    RecordMiss(slot, judgedTicks);
                    return;
                }

                switch (result)
                {
                    case HitResult.Marvelous: countMarvelous++; break;
                    case HitResult.Perfect: countPerfect++; break;
                    case HitResult.Great: countGreat++; break;
                    case HitResult.Good: countGood++; break;
                    case HitResult.Bad: countBad++; break;
                }

                combo++;
                if (combo > maxCombo) maxCombo = combo;

                double hitPts = TimingAccuracy.HitPointsFromTicks(errorTicks, ratePermille, timingScale);
                earnedPoints += hitPts;
                judgedCount++;

                double tierRatio = result switch
                {
                    HitResult.Marvelous => 1.0,
                    HitResult.Perfect => 0.95,
                    HitResult.Great => 0.65,
                    HitResult.Good => 0.35,
                    HitResult.Bad => 0.15,
                    _ => 0.0
                };
                double contRatio = Math.Clamp(hitPts / TimingAccuracy.MaxPointsPerJudgment, 0.0, 1.0);
                scoreEarned += 0.5 * tierRatio + 0.5 * contRatio;

                events.Add(new VsrgJudgeEvent(
                    notes[slot].NoteIndex,
                    notes[slot].Column,
                    result,
                    errorTicks,
                    IsRelease: false,
                    IsMineHit: false,
                    judgedTicks));
            }

            private void RecordMiss(int slot, long judgedTicks)
            {
                countMiss++;
                combo = 0;
                earnedPoints += TimingAccuracy.MissPoints;
                judgedCount++;
                events.Add(new VsrgJudgeEvent(
                    notes[slot].NoteIndex,
                    notes[slot].Column,
                    HitResult.Miss,
                    windows.Miss,
                    IsRelease: false,
                    IsMineHit: false,
                    judgedTicks));
            }

            private void RecordHoldDrop(int slot, long judgedTicks, bool isRollEnd = false)
            {
                countMiss++;
                combo = 0;
                earnedPoints += TimingAccuracy.MissPoints;
                judgedCount++;
                scoreEarned -= 0.5;
                events.Add(new VsrgJudgeEvent(
                    notes[slot].NoteIndex,
                    notes[slot].Column,
                    HitResult.Miss,
                    isRollEnd ? windows.Miss : releaseWindows.Miss,
                    IsRelease: true,
                    IsMineHit: false,
                    judgedTicks,
                    isRollEnd));
            }
        }
    }
}
