using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Timing;

namespace OpenRT.Gameplay.Scoring
{
    /// <summary>One chronological custom-ruleset judgment event including exact custom tier index.</summary>
    /// <param name="HasTiming">Whether <paramref name="ErrorTicks"/> is how early or late a key was; a note that was not hit, a release that never came, the end of a roll and a typing section have none.</param>
    public readonly record struct CustomJudgeEvent(
        int NoteIndex,
        byte Column,
        int TierIndex,
        long ErrorTicks,
        bool IsRelease,
        bool IsMineHit,
        bool IsGhostTap,
        long ChartTicks,
        bool HasTiming = true);

    /// <summary>Full custom-ruleset summary combining the standard <see cref="VsrgJudgeSummary"/> with custom tier counts, grade, lamp, and behavioral hash.</summary>
    public sealed record CustomRulesetSummary(
        VsrgJudgeSummary BaseSummary,
        int[] TierCounts,
        string? AchievedGrade,
        string? AchievedLamp,
        string FunctionalHash,
        int ComboBreaks,
        int GhostTaps,
        IReadOnlyList<CustomJudgeEvent> CustomEvents);

    /// <summary>
    /// Deterministic 100 ns tick judging session driven by a <see cref="CustomRulesetDefinition"/>.
    /// Supports both live VSRG/Typing play and offline rescoring of raw-tick <c>.ortr</c> replays.
    /// </summary>
    /// <remarks>
    /// The last tier counts the notes that were not hit. Such a note is a miss whatever that tier says of a hit: it ends the
    /// combo and is never worth more than nothing. A stray press and a hold let go too early or too late count on the tier the
    /// ruleset names for them, but they are penalties: they can lower the score and never raise it. A ruleset has no rule for
    /// typing sections, so the game's own judge says how well a section was typed, and it counts as that judgment.
    /// </remarks>
    public sealed class CustomRulesetSession : IVsrgJudgeSession
    {
        private readonly record struct TickWindowBounds(long EarlyTicks, long LateTicks);
        private readonly record struct SuspendedHold(int Slot, long PausedAtJudgedTicks, bool WasRelit);

        // What a judgment stands for, which decides how much of its tier's rules applies to it.
        private enum Standing
        {
            // A key at its time: the tier's points and combo rule.
            Hit,
            // A hold dropped or held too long: it can break the combo and cost points, and never adds to either.
            Penalty,
            // Nothing was hit, or a hold that only has to be held was let go.
            Missed
        }

        // Every value the standard summary is built from that can change during a play. Events are only appended, so their
        // counts stand for their content, and a tier count only rises together with JudgedCount.
        private readonly record struct SummaryState(
            int EventCount,
            int CustomEventCount,
            int Combo,
            int MaxCombo,
            int MineHits,
            int HoldDrops,
            long JudgedCount,
            double EarnedPoints);

        private readonly CustomRulesetDefinition definition;
        private readonly string functionalHash;
        private readonly VsrgNoteEntry[] notes;
        private readonly int[] places;
        private readonly Dictionary<int, int>? noteIndexToSlot;
        private readonly bool[] noteJudged;
        private readonly bool[] holdTailJudged;
        private readonly bool[] holdWasDropped;
        // Holds whose release side has ended the combo once. Letting go early ends it at once and the release is judged later,
        // and both together are one combo break.
        private readonly bool[] releaseBreakCounted;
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
        private readonly AppendOnlyLog<CustomJudgeEvent> customEvents = new();
        private readonly LiveRolls rolls;

        private readonly int keyCount;
        private readonly int ratePermille;
        private long pressOffsetTicks;
        private readonly long releaseOffsetTicks;
        private long releaseOffsetTotalTicks;
        private readonly int tierCount;
        private readonly int missTierIndex;
        private readonly TickWindowBounds?[] tapWindows;
        private readonly long widestTapEarlyTicks;
        private readonly long widestTapLateTicks;
        private readonly TickWindowBounds?[]? releaseWindows;
        private readonly long widestRelEarlyTicks;
        private readonly long widestRelLateTicks;
        private readonly long holdGraceTicks;
        private readonly long mineWindowTicks;
        private readonly double timingScale;
        private readonly double maxDiscretePoints;
        private readonly long totalScorableObjects;
        private readonly int[] tierCounts;
        private readonly TypingSectionTrack? typing;

        private int nextExpiringNotePos;
        private bool isPaused;
        private long pausedAtJudgedTicks;
        private bool finished;

        private int combo;
        private int maxCombo;
        private int comboBreaks;
        private int mineHits;
        private int holdDrops;
        private int ghostTaps;
        private long judgedCount;
        private double earnedPoints;

        private VsrgJudgeSummary? summary;
        private SummaryState summaryState;
        private int timedEventCount;
        private double meanErrorMs;
        private double unstableRate;

        public CustomRulesetDefinition Definition => definition;

        public void SetPressOffsetTicks(long newPressOffsetTicks)
        {
            pressOffsetTicks = newPressOffsetTicks;
            releaseOffsetTotalTicks = checked(newPressOffsetTicks + releaseOffsetTicks);
        }
        public string FunctionalHash => functionalHash;

        /// <param name="typingSections">The typing sections of a RhythmTyper chart, or null where nothing can be typed.</param>
        public CustomRulesetSession(
            IReadOnlyList<VsrgNoteEntry> sourceNotes,
            CustomRulesetDefinition rulesetDefinition,
            VsrgJudgeConfig config,
            IReadOnlyList<TickJudgeTypingSection>? typingSections = null)
        {
            ArgumentNullException.ThrowIfNull(sourceNotes);
            ArgumentNullException.ThrowIfNull(rulesetDefinition);
            ArgumentNullException.ThrowIfNull(config);

            if (rulesetDefinition.RhythmJudgeLevel != null)
                throw new ArgumentException("ERR_CUSTOM_RULESET_RHYTHM_JUDGE_PRESET: Rhythm Judge is judged by RhythmJudgeRules.", nameof(rulesetDefinition));

            var validation = rulesetDefinition.Validate();
            if (!validation.IsValid)
            {
                string detail = string.Join("; ", validation.Errors.Select(e => $"{e.Code}: {e.Message}"));
                throw new ArgumentException($"ERR_CUSTOM_RULESET_INVALID: {detail}", nameof(rulesetDefinition));
            }

            ValidateSessionConfig(config);

            definition = rulesetDefinition.Clone();
            functionalHash = definition.CalculateFunctionalHash();

            keyCount = config.KeyCount;
            ratePermille = config.RatePermille;
            pressOffsetTicks = config.PressOffsetTicks;
            releaseOffsetTicks = config.ReleaseOffsetTicks;
            releaseOffsetTotalTicks = checked(config.PressOffsetTicks + config.ReleaseOffsetTicks);

            double ws = config.EffectiveWindowScale;
            double rate = ratePermille / (double)InputTiming.RatePermilleScale;
            double scaleFactor = ws * rate;

            tierCount = definition.Judgements.Count;
            missTierIndex = tierCount - 1;
            tierCounts = new int[tierCount];

            tapWindows = ConvertWindows(definition.Judgements.Select(j => j.TimingWindow).ToArray(), scaleFactor,
                out widestTapEarlyTicks, out widestTapLateTicks);

            if (definition.HoldMechanics.Kind == CustomHoldKind.JudgeReleasesSeparately)
            {
                releaseWindows = ConvertWindows(definition.HoldMechanics.ReleaseWindows!, scaleFactor,
                    out widestRelEarlyTicks, out widestRelLateTicks);
            }
            else
            {
                holdGraceTicks = FloorMsToTicks(definition.HoldMechanics.ReleaseGraceMs * scaleFactor);
            }

            mineWindowTicks = definition.MineMechanics.Enabled
                ? FloorMsToTicks(definition.MineMechanics.HitWindowMs * rate)
                : 0L;

            if (definition.Accuracy.Kind == CustomAccuracyKind.DiscretePoints)
            {
                maxDiscretePoints = definition.Accuracy.PointsPerJudgement.Max();
            }
            else
            {
                double rawScale = JudgeLevels.ScaleOf(definition.Accuracy.JudgeLevel) * ws;
                timingScale = Math.Clamp(rawScale, TimingAccuracy.MinTimingScale, TimingAccuracy.MaxTimingScale);
            }

            notes = new VsrgNoteEntry[sourceNotes.Count];
            noteJudged = new bool[sourceNotes.Count];
            holdTailJudged = new bool[sourceNotes.Count];
            holdWasDropped = new bool[sourceNotes.Count];
            releaseBreakCounted = new bool[sourceNotes.Count];
            holdStates = new VsrgHoldVisualState[sourceNotes.Count];
            keyDown = new bool[keyCount];
            firstPendingByColumn = new int[keyCount];
            firstMineByColumn = new int[keyCount];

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

                if (n.Column >= keyCount || n.Type == NoteType.Typing) continue;
                if (n.Type == NoteType.Mine)
                {
                    if (definition.MineMechanics.Enabled)
                        perColMines[n.Column].Add(i);
                }
                else
                {
                    nonMines.Add(i);
                    perColNotes[n.Column].Add(i);
                    scorable += n.Type.HasLength() && definition.HoldMechanics.Kind == CustomHoldKind.JudgeReleasesSeparately ? 2L : 1L;
                }
            }

            if (typingSections != null)
            {
                typing = new TypingSectionTrack(typingSections, ratePermille, RecordTypingSection);
                scorable += typing.Count;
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
        }

        /// <summary>
        /// Rescores any raw-tick <c>.ortr</c> replay (VSRG or Typing) against <paramref name="notes"/> under
        /// <paramref name="ruleset"/> at <paramref name="ratePermille"/>.
        /// </summary>
        /// <param name="typingSections">The typing sections of the chart, for a RhythmTyper replay.</param>
        public static CustomRulesetSummary RescoreReplay(
            OrtrReplay replay,
            IReadOnlyList<VsrgNoteEntry> notes,
            CustomRulesetDefinition ruleset,
            int ratePermille,
            IReadOnlyList<TickJudgeTypingSection>? typingSections = null)
        {
            ArgumentNullException.ThrowIfNull(replay);
            ArgumentNullException.ThrowIfNull(notes);
            ArgumentNullException.ThrowIfNull(ruleset);
            if (ratePermille <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(ratePermille),
                    ratePermille,
                    "ERR_CUSTOM_RULESET_INVALID_RATE: ratePermille must be greater than 0.");
            }

            if (replay.AudioOffsetMs < int.MinValue || replay.AudioOffsetMs > int.MaxValue ||
                replay.ReleaseOffsetMs < int.MinValue || replay.ReleaseOffsetMs > int.MaxValue)
            {
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: audioOffset/releaseOffset exceeds Int32 range.");
            }

            int keyCount = replay.IsVsrgRuleset && replay.KeyCount is int kc && FormatKeys.IsValidVsrgKeyCount(kc)
                ? kc
                : FormatKeys.KeyCount;
            ulong scratchMask = replay.IsVsrgRuleset ? (replay.ScratchMask ?? 0UL) : 0UL;

            var events = replay.Events ?? new List<OrtrEvent>();
            var pauses = replay.Pauses ?? new List<OrtrPause>();
            ValidateReplayEventsAndPauses(events, pauses, keyCount);

            long pressOffset = InputTiming.PressOffsetTicks((int)replay.AudioOffsetMs, ratePermille);
            long releaseOffset = checked((long)(int)replay.ReleaseOffsetMs * ratePermille * 10L);

            var config = new VsrgJudgeConfig(
                keyCount: keyCount,
                scratchMask: scratchMask,
                ratePermille: ratePermille,
                overallDifficulty: 5.0,
                judgeLevel: ruleset.Accuracy.JudgeLevel,
                windowScale: 1.0,
                pressOffsetTicks: pressOffset,
                releaseOffsetTicks: releaseOffset);

            bool typed = !replay.IsVsrgRuleset;
            var session = new CustomRulesetSession(notes, ruleset, config, typed ? typingSections ?? Array.Empty<TickJudgeTypingSection>() : null);
            DriveSession(session, events, pauses, typed && replay.Typing != null ? replay.Typing : new List<OrtrTypingInput>());
            return session.FinishCustom();
        }

        /// <summary>Rescores <paramref name="replay"/> using its stored <see cref="OrtrReplay.RatePermille"/>.</summary>
        public static CustomRulesetSummary RescoreReplay(
            OrtrReplay replay,
            IReadOnlyList<VsrgNoteEntry> notes,
            CustomRulesetDefinition ruleset,
            IReadOnlyList<TickJudgeTypingSection>? typingSections = null)
        {
            ArgumentNullException.ThrowIfNull(replay);
            int ratePermille = replay.RatePermille > 0 && replay.RatePermille <= int.MaxValue
                ? (int)replay.RatePermille
                : InputTiming.RatePermilleScale;
            return RescoreReplay(replay, notes, ruleset, ratePermille, typingSections);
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

            // Resume a suspended hold before targeting a new note, mine, or ghost tap. The free typing box takes even that press.
            for (int i = 0; i < suspendedHolds.Count && typing?.BoxIsOpen != true; i++)
            {
                var hold = suspendedHolds[i];
                if (notes[hold.Slot].Column != column) continue;
                if ((Int128)judgedTicks > (Int128)hold.PausedAtJudgedTicks + widestTapLateTicks) continue;

                suspendedHolds.RemoveAt(i);
                if (definition.HoldMechanics.Kind == CustomHoldKind.OnlyRequireHold && judgedTicks >= notes[hold.Slot].EndTicks)
                {
                    holdStates[hold.Slot] = VsrgHoldVisualState.Completed;
                }
                else if (hold.WasRelit)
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

            if (typing?.Takes(judgedTicks) == true) return VsrgPress.Other;

            FindTargetNote(column, judgedTicks, out int noteSlot, out long noteErr, out long noteAbsErr);
            FindTargetMine(column, judgedTicks, out int mineSlot, out long mineErr, out long mineAbsErr);

            if (noteSlot >= 0 && (mineSlot < 0
                || notes[noteSlot].StartTicks <= notes[mineSlot].StartTicks
                || noteAbsErr <= mineAbsErr))
            {
                HitNoteSlot(noteSlot, noteErr, judgedTicks);
                return VsrgPress.Note(notes[noteSlot].NoteIndex);
            }

            if (mineSlot >= 0)
            {
                HitMineSlot(mineSlot, mineErr, judgedTicks);
                return VsrgPress.Other;
            }

            // A press that only keeps a roll alive is no empty press.
            if (fedRoll || TryRelightDroppedHold(column, judgedTicks))
                return VsrgPress.Other;

            if (definition.HitMechanics.GhostTapJudgement is int ghostTier)
                RecordGhostTap(column, ghostTier, judgedTicks);
            return VsrgPress.Nothing;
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
            long judgedPressTicks = checked(chartTicks - pressOffsetTicks);
            long judgedReleaseTicks = checked(chartTicks - releaseOffsetTotalTicks);

            if (column >= keyCount || !keyDown[column]) return;
            keyDown[column] = false;

            if (definition.HoldMechanics.Kind == CustomHoldKind.JudgeReleasesSeparately)
            {
                ReleaseSeparateHoldsFromList(activeHolds, column, judgedReleaseTicks);
                ReleaseSeparateHoldsFromList(relitHolds, column, judgedReleaseTicks);
            }
            else
            {
                UnrelightVisualHoldsOnColumn(column, judgedPressTicks);
                ReleaseGraceHoldsOnColumn(column, judgedPressTicks, judgedReleaseTicks);
            }
        }

        /// <summary>One character, deletion or opening or closing of the free typing box, in the order it happened with the keys.</summary>
        public void EnterText(in OrtrTypingInput input)
        {
            if (finished || typing == null) return;
            if (!isPaused) ExpireUpTo(input.TimeTicks, drainAll: false);
            typing.Enter(input.Kind, input.CharScalar, checked(input.TimeTicks - pressOffsetTicks));
        }

        public VsrgJudgeSummary Finish() => FinishCustom().BaseSummary;

        public CustomRulesetSummary FinishCustom()
        {
            if (!finished)
            {
                isPaused = false;
                ExpireUpTo(long.MaxValue, drainAll: true);
                finished = true;
            }
            return GetCustomSummary();
        }

        /// <summary>Returns the same instance, without allocating, until the play changes something the summary shows.</summary>
        public VsrgJudgeSummary GetCurrentSummary()
        {
            var state = new SummaryState(
                events.Count,
                customEvents.Count,
                combo,
                maxCombo,
                mineHits,
                holdDrops,
                judgedCount,
                earnedPoints);
            if (summary == null || state != summaryState)
            {
                summary = BuildSummary();
                summaryState = state;
            }
            return summary;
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

        /// <summary>
        /// A custom ruleset scores finished plays only, and one that counts empty presses would never be done with a play that
        /// goes on.
        /// </summary>
        public bool EverythingJudged(long chartTicks) => finished;

        public CustomRulesetSummary GetCustomSummary()
        {
            var baseSummary = GetCurrentSummary();
            return new CustomRulesetSummary(
                baseSummary,
                (int[])tierCounts.Clone(),
                EvaluateAchievedGrade(baseSummary.AccuracyPercent),
                EvaluateAchievedLamp(baseSummary.TotalJudged),
                functionalHash,
                comboBreaks,
                ghostTaps,
                customEvents.Snapshot());
        }

        private VsrgJudgeSummary BuildSummary()
        {
            double accPct;
            long accE5;
            int score;

            if (definition.Accuracy.Kind == CustomAccuracyKind.DiscretePoints)
            {
                if (judgedCount <= 0)
                {
                    accPct = mineHits > 0 ? 0.0 : 100.0;
                    accE5 = mineHits > 0 ? 0L : TimingAccuracy.MaxAccuracyE5;
                }
                else
                {
                    double denom = maxDiscretePoints * judgedCount;
                    accPct = denom > 0.0 ? Math.Clamp((earnedPoints / denom) * 100.0, 0.0, 100.0) : 0.0;
                    accE5 = Math.Clamp((long)Math.Floor(accPct * 100_000.0 + 0.5), 0L, TimingAccuracy.MaxAccuracyE5);
                }

                double scoreDenom = maxDiscretePoints * totalScorableObjects;
                score = totalScorableObjects <= 0 || scoreDenom <= 0.0
                    ? 0
                    : Math.Clamp((int)Math.Floor((Math.Max(0.0, earnedPoints) / scoreDenom) * 1_000_000.0 + 0.5), 0, 1_000_000);
            }
            else
            {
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

                double scoreDenom = TimingAccuracy.MaxPointsPerJudgment * totalScorableObjects;
                score = totalScorableObjects <= 0 || scoreDenom <= 0.0
                    ? 0
                    : Math.Clamp((int)Math.Floor((Math.Max(0.0, earnedPoints) / scoreDenom) * 1_000_000.0 + 0.5), 0, 1_000_000);
            }

            if (timedEventCount != customEvents.Count)
            {
                (meanErrorMs, unstableRate) = ComputeTimingStats();
                timedEventCount = customEvents.Count;
            }

            int marv = 0, perf = 0, great = 0, good = 0, bad = 0, miss = 0;
            for (int t = 0; t < tierCount; t++)
            {
                switch (MapTierToHitResult(t, tierCount))
                {
                    case HitResult.Marvelous: marv += tierCounts[t]; break;
                    case HitResult.Perfect: perf += tierCounts[t]; break;
                    case HitResult.Great: great += tierCounts[t]; break;
                    case HitResult.Good: good += tierCounts[t]; break;
                    case HitResult.Bad: bad += tierCounts[t]; break;
                    case HitResult.Miss: miss += tierCounts[t]; break;
                }
            }

            int totalJudged = marv + perf + great + good + bad + miss + mineHits;
            return new VsrgJudgeSummary(
                score,
                accE5,
                accPct,
                combo,
                maxCombo,
                marv,
                perf,
                great,
                good,
                bad,
                miss,
                mineHits,
                holdDrops,
                totalJudged,
                meanErrorMs,
                unstableRate,
                events.Snapshot());
        }

        private (double MeanErrorMs, double UnstableRate) ComputeTimingStats()
        {
            double divisor = 10.0 * ratePermille;
            int count = 0;
            double sum = 0.0;
            for (int i = 0; i < customEvents.Count; i++)
            {
                var ev = customEvents[i];
                if (ev.IsMineHit || ev.IsGhostTap || ev.IsRelease || !ev.HasTiming || IsMissTier(ev.TierIndex))
                    continue;
                sum += ev.ErrorTicks / divisor;
                count++;
            }

            if (count == 0)
                return (0.0, 0.0);

            double mean = sum / count;
            double varianceSum = 0.0;
            for (int i = 0; i < customEvents.Count; i++)
            {
                var ev = customEvents[i];
                if (ev.IsMineHit || ev.IsGhostTap || ev.IsRelease || !ev.HasTiming || IsMissTier(ev.TierIndex))
                    continue;
                double delta = (ev.ErrorTicks / divisor) - mean;
                varianceSum += delta * delta;
            }

            return (mean, Math.Sqrt(varianceSum / count) * 10.0);
        }

        private bool IsMissTier(int tierIndex) =>
            tierIndex == missTierIndex && definition.Judgements[tierIndex].BreaksCombo;

        private string? EvaluateAchievedGrade(double accuracyPercent)
        {
            if (definition.Grades.Count == 0)
                return null;

            CustomGradeThreshold? best = null;
            for (int i = 0; i < definition.Grades.Count; i++)
            {
                var g = definition.Grades[i];
                if (accuracyPercent >= g.MinAccuracy && (best is null || g.MinAccuracy >= best.MinAccuracy))
                    best = g;
            }
            return best?.Name;
        }

        private string? EvaluateAchievedLamp(int totalJudged)
        {
            if (totalJudged <= 0 || definition.Lamps.Count == 0)
                return null;

            int firstBreakTier = definition.FirstComboBreakTierIndex();
            CustomLampRule? best = null;
            for (int i = 0; i < definition.Lamps.Count; i++)
            {
                var lamp = definition.Lamps[i];
                if (!IsLampSatisfied(lamp)) continue;
                if (best is null || CustomRulesetDefinition.CompareLampStrictness(best, lamp, firstBreakTier) < 0)
                    best = lamp;
            }
            return best?.Name;
        }

        private bool IsLampSatisfied(CustomLampRule lamp)
        {
            if (lamp.Kind == LampRuleKind.ComboBreaksAtMost)
                return comboBreaks <= lamp.Threshold;

            int worseOrEqual = 0;
            for (int t = Math.Max(0, lamp.JudgementIndex); t < tierCount; t++)
                worseOrEqual += tierCounts[t];
            return worseOrEqual <= lamp.Threshold;
        }

        private int ResolveSlot(int noteIndex)
        {
            if (noteIndexToSlot is null)
                return (uint)noteIndex < (uint)notes.Length ? noteIndex : -1;
            return noteIndexToSlot.TryGetValue(noteIndex, out int slot) ? slot : -1;
        }

        private void ExpireUpTo(long rawChartTicks, bool drainAll)
        {
            long judgedPressTicks = drainAll ? long.MaxValue : checked(rawChartTicks - pressOffsetTicks);

            // Prune visual-only relit/dropped holds once their tails pass for non-separate hold modes.
            if (definition.HoldMechanics.Kind != CustomHoldKind.JudgeReleasesSeparately)
            {
                for (int i = relitHolds.Count - 1; i >= 0; i--)
                {
                    int slot = relitHolds[i];
                    if (drainAll || notes[slot].EndTicks <= judgedPressTicks)
                    {
                        relitHolds.RemoveAt(i);
                        holdStates[slot] = VsrgHoldVisualState.Dropped;
                    }
                }
                for (int i = droppedHolds.Count - 1; i >= 0; i--)
                {
                    if (drainAll || notes[droppedHolds[i]].EndTicks <= judgedPressTicks)
                        droppedHolds.RemoveAt(i);
                }
            }

            while (true)
            {
                while (nextExpiringNotePos < noteOrderByStart.Length && noteJudged[noteOrderByStart[nextExpiringNotePos]])
                    nextExpiringNotePos++;

                // bestKind: 0 = note head miss, 1 = active hold complete/overhold, 2 = separate hold tail miss, 3 = suspended hold expiry,
                // 4 = typing section out of time, which goes first on a tie as in the game, 5 = roll, which goes last
                int bestKind = -1;
                bool bestRollKept = false;
                Int128 bestRawExpiry = Int128.MaxValue;
                Int128 bestJudgedExpiry = 0;
                int bestPos = -1;
                int bestTailList = -1;
                int bestPlace = int.MaxValue;

                if (typing?.NextDeadline is long deadline && (drainAll || (Int128)deadline + pressOffsetTicks <= rawChartTicks))
                {
                    bestKind = 4;
                    bestRawExpiry = (Int128)deadline + pressOffsetTicks;
                    bestJudgedExpiry = deadline;
                }

                if (nextExpiringNotePos < noteOrderByStart.Length)
                {
                    int slot = noteOrderByStart[nextExpiringNotePos];
                    Int128 expJudged = (Int128)notes[slot].StartTicks + widestTapLateTicks;
                    Int128 expRaw = expJudged + pressOffsetTicks;
                    if ((drainAll || expRaw < rawChartTicks) && (bestKind < 0 || expRaw < bestRawExpiry))
                    {
                        bestKind = 0;
                        bestRawExpiry = expRaw;
                        bestJudgedExpiry = expJudged;
                        bestPos = slot;
                        bestPlace = places[slot];
                    }
                }

                if (definition.HoldMechanics.Kind == CustomHoldKind.OnlyRequireHold)
                {
                    for (int i = 0; i < activeHolds.Count; i++)
                    {
                        int slot = activeHolds[i];
                        Int128 expJudged = notes[slot].EndTicks;
                        Int128 expRaw = expJudged + pressOffsetTicks;
                        if (drainAll || expRaw <= rawChartTicks)
                        {
                            if (bestKind < 0 || expRaw < bestRawExpiry
                                || (expRaw == bestRawExpiry && bestKind == 1 && places[slot] < bestPlace))
                            {
                                bestKind = 1;
                                bestRawExpiry = expRaw;
                                bestJudgedExpiry = expJudged;
                                bestPos = i;
                                bestPlace = places[slot];
                            }
                        }
                    }
                }
                else if (definition.HoldMechanics.Kind == CustomHoldKind.HeadOrDropPenalty)
                {
                    for (int i = 0; i < activeHolds.Count; i++)
                    {
                        int slot = activeHolds[i];
                        Int128 expJudged = (Int128)notes[slot].EndTicks + holdGraceTicks;
                        Int128 expRaw = expJudged + releaseOffsetTotalTicks;
                        if (drainAll || expRaw < rawChartTicks)
                        {
                            if (bestKind < 0 || expRaw < bestRawExpiry
                                || (expRaw == bestRawExpiry && bestKind == 1 && places[slot] < bestPlace))
                            {
                                bestKind = 1;
                                bestRawExpiry = expRaw;
                                bestJudgedExpiry = expJudged;
                                bestPos = i;
                                bestPlace = places[slot];
                            }
                        }
                    }
                }
                else
                {
                    ConsiderSeparateHoldList(activeHolds, 0, rawChartTicks, drainAll,
                        ref bestKind, ref bestRawExpiry, ref bestJudgedExpiry, ref bestPos, ref bestTailList, ref bestPlace);
                    ConsiderSeparateHoldList(relitHolds, 1, rawChartTicks, drainAll,
                        ref bestKind, ref bestRawExpiry, ref bestJudgedExpiry, ref bestPos, ref bestTailList, ref bestPlace);
                    ConsiderSeparateHoldList(droppedHolds, 2, rawChartTicks, drainAll,
                        ref bestKind, ref bestRawExpiry, ref bestJudgedExpiry, ref bestPos, ref bestTailList, ref bestPlace);
                }

                for (int i = 0; i < suspendedHolds.Count; i++)
                {
                    var hold = suspendedHolds[i];
                    Int128 expJudged = (Int128)hold.PausedAtJudgedTicks + widestTapLateTicks;
                    Int128 expRaw = expJudged + pressOffsetTicks;
                    if ((drainAll || expRaw < rawChartTicks)
                        && (bestKind < 0 || expRaw < bestRawExpiry
                            || (expRaw == bestRawExpiry && bestKind == 3 && places[hold.Slot] < bestPlace)))
                    {
                        bestKind = 3;
                        bestRawExpiry = expRaw;
                        bestJudgedExpiry = expJudged;
                        bestPos = i;
                        bestPlace = places[hold.Slot];
                    }
                }

                if (rolls.TryNextDue(rawChartTicks, pressOffsetTicks, drainAll, out int roll, out long rollTicks, out bool kept)
                    && (bestKind < 0 || (Int128)rollTicks + pressOffsetTicks < bestRawExpiry))
                {
                    bestKind = 5;
                    bestRawExpiry = (Int128)rollTicks + pressOffsetTicks;
                    bestJudgedExpiry = rollTicks;
                    bestPos = roll;
                    bestRollKept = kept;
                }

                if (bestKind < 0) break;

                if (bestKind == 5)
                {
                    int slot = rolls.Remove(bestPos);
                    if (!bestRollKept) holdDrops++;
                    SettleRoll(slot, bestRollKept, VsrgRulesetRegistry.ClampInt128ToLong(bestJudgedExpiry));
                }
                else
                {
                    ApplyExpiration(bestKind, bestPos, bestTailList, bestJudgedExpiry, judgedPressTicks, drainAll);
                }
            }

            // Closes the free typing box once a section has begun; every section that is due is judged by now.
            if (!drainAll) typing?.AdvanceTo(judgedPressTicks);
        }

        private void ApplyExpiration(int kind, int pos, int tailList, Int128 judgedExpiry, long judgedPressTicks, bool drainAll)
        {
            long expLong = VsrgRulesetRegistry.ClampInt128ToLong(judgedExpiry);
            if (kind == 0)
            {
                int slot = pos;
                noteJudged[slot] = true;
                nextExpiringNotePos++;
                if (notes[slot].Type == NoteType.Roll)
                {
                    MissRollHead(slot, missTierIndex, widestTapLateTicks, expLong, Standing.Missed);
                    return;
                }
                if (notes[slot].Type == NoteType.Hold)
                {
                    holdStates[slot] = VsrgHoldVisualState.Dropped;
                    holdWasDropped[slot] = true;
                    if (definition.HoldMechanics.Kind == CustomHoldKind.JudgeReleasesSeparately)
                        AddDroppedHold(slot);
                    else if (!drainAll && expLong < notes[slot].EndTicks && judgedPressTicks < notes[slot].EndTicks)
                        AddDroppedHold(slot);
                }
                RecordTierJudgment(slot, missTierIndex, widestTapLateTicks, isRelease: false, expLong, Standing.Missed);
            }
            else if (kind == 1)
            {
                int slot = activeHolds[pos];
                activeHolds.RemoveAt(pos);
                if (definition.HoldMechanics.Kind == CustomHoldKind.OnlyRequireHold)
                {
                    holdStates[slot] = VsrgHoldVisualState.Completed;
                }
                else
                {
                    // HeadOrDropPenalty: active hold was held past EndTicks + ReleaseGraceMs.
                    holdStates[slot] = VsrgHoldVisualState.Dropped;
                    holdDrops++;
                    RecordTierJudgment(slot, definition.HoldMechanics.OverheldJudgement, holdGraceTicks, isRelease: true, expLong, Standing.Penalty, hasTiming: false);
                }
            }
            else if (kind == 2)
            {
                var list = tailList == 0 ? activeHolds : tailList == 1 ? relitHolds : droppedHolds;
                int slot = list[pos];
                list.RemoveAt(pos);
                holdTailJudged[slot] = true;
                holdStates[slot] = VsrgHoldVisualState.Dropped;
                if (tailList == 0 || tailList == 1)
                {
                    if (!holdWasDropped[slot])
                    {
                        holdWasDropped[slot] = true;
                        holdDrops++;
                    }
                    RecordTierJudgment(slot, definition.HoldMechanics.OverheldJudgement, widestRelLateTicks, isRelease: true, expLong, Standing.Penalty, hasTiming: false);
                }
                else
                {
                    RecordTierJudgment(slot, definition.HoldMechanics.DroppedJudgement, widestRelEarlyTicks, isRelease: true, expLong, Standing.Penalty, hasTiming: false);
                }
            }
            else if (kind == 4)
            {
                typing!.AdvanceTo(expLong);
            }
            else
            {
                var hold = suspendedHolds[pos];
                suspendedHolds.RemoveAt(pos);
                SettleSuspendedHold(hold, judgedPressTicks, drainAll);
            }
        }

        private void SettleSuspendedHold(SuspendedHold hold, long judgedPressTicks, bool drainAll)
        {
            int slot = hold.Slot;
            long pausedRel = checked(hold.PausedAtJudgedTicks - releaseOffsetTicks);
            long endTicks = notes[slot].EndTicks;

            if (definition.HoldMechanics.Kind == CustomHoldKind.OnlyRequireHold)
            {
                if ((Int128)pausedRel < (Int128)endTicks - holdGraceTicks)
                {
                    holdStates[slot] = VsrgHoldVisualState.Dropped;
                    holdDrops++;
                    if (!drainAll && judgedPressTicks < endTicks) AddDroppedHold(slot);
                    RecordTierJudgment(slot, missTierIndex, pausedRel - endTicks, isRelease: true, pausedRel, Standing.Missed);
                }
                else
                {
                    holdStates[slot] = VsrgHoldVisualState.Completed;
                }
            }
            else if (definition.HoldMechanics.Kind == CustomHoldKind.HeadOrDropPenalty)
            {
                if ((Int128)pausedRel < (Int128)endTicks - holdGraceTicks)
                {
                    holdStates[slot] = VsrgHoldVisualState.Dropped;
                    holdDrops++;
                    if (!drainAll && judgedPressTicks < endTicks) AddDroppedHold(slot);
                    RecordTierJudgment(slot, definition.HoldMechanics.DroppedJudgement, pausedRel - endTicks, isRelease: true, pausedRel, Standing.Penalty);
                }
                else if ((Int128)pausedRel <= (Int128)endTicks + holdGraceTicks)
                {
                    holdStates[slot] = VsrgHoldVisualState.Completed;
                }
                else
                {
                    holdStates[slot] = VsrgHoldVisualState.Dropped;
                    holdDrops++;
                    RecordTierJudgment(slot, definition.HoldMechanics.OverheldJudgement, pausedRel - endTicks, isRelease: true, pausedRel, Standing.Penalty);
                }
            }
            else
            {
                Int128 diff = (Int128)pausedRel - endTicks;
                if (diff < widestRelEarlyTicks)
                {
                    holdStates[slot] = VsrgHoldVisualState.Dropped;
                    if (!holdWasDropped[slot]) { holdWasDropped[slot] = true; holdDrops++; }
                    BreakComboByRelease(slot);
                    AddDroppedHold(slot);
                }
                else if (diff <= widestRelLateTicks)
                {
                    SettleSeparateHoldRelease(slot, pausedRel);
                }
                else
                {
                    if (!holdWasDropped[slot]) { holdWasDropped[slot] = true; holdDrops++; }
                    holdStates[slot] = VsrgHoldVisualState.Dropped;
                    holdTailJudged[slot] = true;
                    RecordTierJudgment(slot, definition.HoldMechanics.OverheldJudgement, widestRelLateTicks, isRelease: true, pausedRel, Standing.Penalty);
                }
            }
        }

        private void ConsiderSeparateHoldList(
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
                Int128 expJudged = (Int128)notes[slot].EndTicks + widestRelLateTicks;
                Int128 expRaw = expJudged + releaseOffsetTotalTicks;
                if (!drainAll && expRaw >= rawChartTicks) continue;

                bool better = bestKind < 0
                    || expRaw < bestRawExpiry
                    || (expRaw == bestRawExpiry && bestKind == 2 && places[slot] < bestPlace);
                if (better)
                {
                    bestKind = 2;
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
            absErrorTicks = long.MaxValue;

            int[] colNotes = notesByColumn[column];
            ref int cursor = ref firstPendingByColumn[column];
            while (cursor < colNotes.Length && noteJudged[colNotes[cursor]])
                cursor++;

            bool nearest = definition.HitMechanics.NotePriority == CustomNotePriority.Nearest;

            for (int i = cursor; i < colNotes.Length; i++)
            {
                int slot = colNotes[i];
                if (noteJudged[slot]) continue;

                Int128 diff = (Int128)judgedTicks - notes[slot].StartTicks;
                if (diff < widestTapEarlyTicks) break;
                if (diff > widestTapLateTicks) continue;
                // While a roll of the lane is alive, a note farther than its reach leaves the press to the roll.
                if (rolls.KeepsFrom(column, notes[slot].StartTicks, judgedTicks)) continue;

                Int128 absDiff = diff < 0 ? -diff : diff;
                long diffLong = VsrgRulesetRegistry.ClampInt128ToLong(diff);
                long absLong = VsrgRulesetRegistry.ClampInt128ToLong(absDiff);

                if (!nearest)
                {
                    targetSlot = slot;
                    errorTicks = diffLong;
                    absErrorTicks = absLong;
                    return;
                }

                if (targetSlot < 0 || absLong < absErrorTicks)
                {
                    targetSlot = slot;
                    errorTicks = diffLong;
                    absErrorTicks = absLong;
                }
            }

            if (targetSlot < 0) absErrorTicks = 0L;
        }

        private void FindTargetMine(byte column, long judgedTicks, out int targetSlot, out long errorTicks, out long absErrorTicks)
        {
            targetSlot = -1;
            errorTicks = 0L;
            absErrorTicks = 0L;
            if (!definition.MineMechanics.Enabled) return;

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

        private void HitNoteSlot(int slot, long errorTicks, long judgedTicks)
        {
            noteJudged[slot] = true;
            int tier = JudgeSignedError(tapWindows, errorTicks, missTierIndex);
            if (notes[slot].Type == NoteType.Roll)
            {
                HitRollHead(slot, tier, errorTicks, judgedTicks);
                return;
            }
            RecordTierJudgment(slot, tier, errorTicks, isRelease: false, judgedTicks);

            if (notes[slot].Type != NoteType.Hold) return;

            bool headMissed = tier == missTierIndex && definition.Judgements[tier].BreaksCombo;
            if (definition.HoldMechanics.Kind == CustomHoldKind.JudgeReleasesSeparately)
            {
                if (headMissed)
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
            else if (definition.HoldMechanics.Kind == CustomHoldKind.HeadOrDropPenalty)
            {
                if (headMissed)
                {
                    ShowHeldAfterMissedHead(slot, judgedTicks);
                }
                else
                {
                    holdStates[slot] = VsrgHoldVisualState.Active;
                    activeHolds.Add(slot);
                }
            }
            else
            {
                if (headMissed)
                {
                    ShowHeldAfterMissedHead(slot, judgedTicks);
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

        // The press counted the head as missed and the key is down. The hold is judged no further, so it is shown as one
        // taken up again until the key is let go.
        private void ShowHeldAfterMissedHead(int slot, long judgedTicks)
        {
            if (judgedTicks >= notes[slot].EndTicks)
            {
                holdStates[slot] = VsrgHoldVisualState.Dropped;
                return;
            }

            holdStates[slot] = VsrgHoldVisualState.DroppedRelit;
            relitHolds.Add(slot);
        }

        // Rules that time releases judge a roll's head and its end. The others add nothing for a kept roll.
        private bool RollEndsAreResults => definition.HoldMechanics.Kind == CustomHoldKind.JudgeReleasesSeparately;

        private void HitRollHead(int slot, int tier, long errorTicks, long judgedTicks)
        {
            if (tier == missTierIndex && definition.Judgements[tier].BreaksCombo)
            {
                MissRollHead(slot, tier, errorTicks, judgedTicks, Standing.Hit);
                return;
            }

            RecordTierJudgment(slot, tier, errorTicks, isRelease: false, judgedTicks);
            rolls.Start(slot, judgedTicks, tier, errorTicks);
            holdStates[slot] = VsrgHoldVisualState.Active;
        }

        // A missed head ends the roll in a miss at once: such a roll is never alive.
        private void MissRollHead(int slot, int tier, long errorTicks, long judgedTicks, Standing standing)
        {
            RecordTierJudgment(slot, tier, errorTicks, isRelease: false, judgedTicks, standing);
            SettleRoll(slot, kept: false, judgedTicks);
        }

        // A kept roll is worth at its end what its head is worth. A dropped one counts as a dropped hold does under these rules.
        private void SettleRoll(int slot, bool kept, long judgedTicks)
        {
            holdStates[slot] = kept ? VsrgHoldVisualState.Completed : VsrgHoldVisualState.Dropped;
            if (kept)
            {
                if (RollEndsAreResults)
                    RecordTierJudgment(slot, rolls.HeadGrade(slot), rolls.HeadErrorTicks(slot), isRelease: true, judgedTicks, isRollEnd: true);
                return;
            }

            // As letting go of a hold does where releases are timed, whatever the tier of a dropped one says of the combo.
            if (RollEndsAreResults) BreakComboByRelease(slot);
            bool onlyHeld = definition.HoldMechanics.Kind == CustomHoldKind.OnlyRequireHold;
            RecordTierJudgment(
                slot, onlyHeld ? missTierIndex : definition.HoldMechanics.DroppedJudgement, DroppedRollError(slot, judgedTicks),
                isRelease: true, judgedTicks, onlyHeld ? Standing.Missed : Standing.Penalty, isRollEnd: true);
        }

        // A curve prices a dropped hold by a distance: where releases are timed always by the edge of their windows, else by how
        // long before its end it was let go, which is never less than the grace.
        private long DroppedRollError(int slot, long judgedTicks) =>
            RollEndsAreResults ? widestRelEarlyTicks : Math.Min(judgedTicks - notes[slot].EndTicks, -holdGraceTicks);

        private void HitMineSlot(int slot, long errorTicks, long judgedTicks)
        {
            noteJudged[slot] = true;
            mineHits++;
            if (definition.MineMechanics.BreaksCombo)
            {
                combo = 0;
                comboBreaks++;
            }
            earnedPoints += definition.MineMechanics.PenaltyPoints;

            events.Add(new VsrgJudgeEvent(
                notes[slot].NoteIndex,
                notes[slot].Column,
                HitResult.Miss,
                errorTicks,
                IsRelease: false,
                IsMineHit: true,
                judgedTicks));

            customEvents.Add(new CustomJudgeEvent(
                notes[slot].NoteIndex,
                notes[slot].Column,
                missTierIndex,
                errorTicks,
                IsRelease: false,
                IsMineHit: true,
                IsGhostTap: false,
                judgedTicks));
        }

        private bool TryRelightDroppedHold(byte column, long judgedTicks)
        {
            int bestPos = -1;
            long bestStart = long.MaxValue;
            for (int i = 0; i < droppedHolds.Count; i++)
            {
                int slot = droppedHolds[i];
                if (notes[slot].Column != column || holdTailJudged[slot]) continue;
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
                if (definition.HoldMechanics.Kind == CustomHoldKind.JudgeReleasesSeparately)
                {
                    suspendedHolds.Add(new SuspendedHold(slot, pausedTicks, WasRelit: true));
                }
                else
                {
                    holdStates[slot] = VsrgHoldVisualState.Dropped;
                    if (pausedTicks < notes[slot].EndTicks) AddDroppedHold(slot);
                }
            }
        }

        private void UnrelightVisualHoldsOnColumn(byte column, long judgedPressTicks)
        {
            for (int i = 0; i < relitHolds.Count; )
            {
                int slot = relitHolds[i];
                if (notes[slot].Column != column) { i++; continue; }
                relitHolds.RemoveAt(i);
                holdStates[slot] = VsrgHoldVisualState.Dropped;
                if (judgedPressTicks < notes[slot].EndTicks) AddDroppedHold(slot);
            }
        }

        private void ReleaseGraceHoldsOnColumn(byte column, long judgedPressTicks, long judgedReleaseTicks)
        {
            bool headOrDrop = definition.HoldMechanics.Kind == CustomHoldKind.HeadOrDropPenalty;
            for (int i = 0; i < activeHolds.Count; )
            {
                int slot = activeHolds[i];
                if (notes[slot].Column != column) { i++; continue; }

                activeHolds.RemoveAt(i);
                long endTicks = notes[slot].EndTicks;
                Int128 diff = (Int128)judgedReleaseTicks - endTicks;
                if (diff < -(Int128)holdGraceTicks)
                {
                    holdStates[slot] = VsrgHoldVisualState.Dropped;
                    holdDrops++;
                    if (judgedPressTicks < endTicks) AddDroppedHold(slot);
                    int dropTier = headOrDrop ? definition.HoldMechanics.DroppedJudgement : missTierIndex;
                    RecordTierJudgment(slot, dropTier, VsrgRulesetRegistry.ClampInt128ToLong(diff), isRelease: true, judgedReleaseTicks,
                        headOrDrop ? Standing.Penalty : Standing.Missed);
                }
                else if (headOrDrop && diff > holdGraceTicks)
                {
                    holdStates[slot] = VsrgHoldVisualState.Dropped;
                    holdDrops++;
                    RecordTierJudgment(slot, definition.HoldMechanics.OverheldJudgement, VsrgRulesetRegistry.ClampInt128ToLong(diff), isRelease: true, judgedReleaseTicks,
                        Standing.Penalty);
                }
                else
                {
                    holdStates[slot] = VsrgHoldVisualState.Completed;
                }
            }
        }

        private void ReleaseSeparateHoldsFromList(List<int> list, byte column, long judgedReleaseTicks)
        {
            for (int i = 0; i < list.Count; )
            {
                int slot = list[i];
                if (notes[slot].Column != column) { i++; continue; }

                list.RemoveAt(i);
                long endTicks = notes[slot].EndTicks;
                Int128 diff = (Int128)judgedReleaseTicks - endTicks;
                if (diff < widestRelEarlyTicks)
                {
                    holdStates[slot] = VsrgHoldVisualState.Dropped;
                    if (!holdWasDropped[slot])
                    {
                        holdWasDropped[slot] = true;
                        holdDrops++;
                    }
                    BreakComboByRelease(slot);
                    AddDroppedHold(slot);
                }
                else
                {
                    SettleSeparateHoldRelease(slot, judgedReleaseTicks);
                }
            }
        }

        private void SettleSeparateHoldRelease(int slot, long judgedReleaseTicks)
        {
            Int128 diff = (Int128)judgedReleaseTicks - notes[slot].EndTicks;
            long diffLong = VsrgRulesetRegistry.ClampInt128ToLong(diff);
            int fallback = diffLong < 0L ? definition.HoldMechanics.DroppedJudgement : definition.HoldMechanics.OverheldJudgement;
            int finalTier = JudgeSignedError(releaseWindows!, diffLong, fallback);

            holdTailJudged[slot] = true;
            bool failedRelease = finalTier == missTierIndex && definition.Judgements[finalTier].BreaksCombo;
            if (failedRelease)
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

            RecordTierJudgment(slot, finalTier, diffLong, isRelease: true, judgedReleaseTicks);
        }

        private void BreakComboByRelease(int slot)
        {
            combo = 0;
            if (releaseBreakCounted[slot]) return;
            releaseBreakCounted[slot] = true;
            comboBreaks++;
        }

        private void AddDroppedHold(int slot)
        {
            if (!droppedHolds.Contains(slot))
                droppedHolds.Add(slot);
        }

        // Without timing for a judgment made because time ran out: no key came up, so its error only says when that was.
        private void RecordTierJudgment(
            int slot, int tierIndex, long errorTicks, bool isRelease, long judgedTicks, Standing standing = Standing.Hit, bool hasTiming = true,
            bool isRollEnd = false)
        {
            tierCounts[tierIndex]++;
            judgedCount++;

            bool breaksCombo = standing == Standing.Missed || definition.Judgements[tierIndex].BreaksCombo;
            if (breaksCombo && isRelease)
            {
                BreakComboByRelease(slot);
            }
            else if (breaksCombo)
            {
                combo = 0;
                comboBreaks++;
            }
            else if (standing == Standing.Hit)
            {
                combo++;
                if (combo > maxCombo) maxCombo = combo;
            }

            earnedPoints += PointsOf(tierIndex, errorTicks, standing);

            // The end of a roll has no distance of its own; its head's only gives it its worth.
            if (isRollEnd) (errorTicks, hasTiming) = (0L, false);

            HitResult mapped = MapTierToHitResult(tierIndex, tierCount);
            events.Add(new VsrgJudgeEvent(
                notes[slot].NoteIndex,
                notes[slot].Column,
                mapped,
                errorTicks,
                isRelease,
                IsMineHit: false,
                judgedTicks,
                isRollEnd));

            customEvents.Add(new CustomJudgeEvent(
                notes[slot].NoteIndex,
                notes[slot].Column,
                tierIndex,
                errorTicks,
                isRelease,
                IsMineHit: false,
                IsGhostTap: false,
                judgedTicks,
                HasTiming: hasTiming && standing != Standing.Missed));
        }

        private void RecordTypingSection(HitResult result, long judgedTicks)
        {
            int tierIndex = TypingSectionTrack.TierOf(result, tierCount, MapTierToHitResult);
            bool missed = result == HitResult.Miss;
            tierCounts[tierIndex]++;
            judgedCount++;

            if (missed || definition.Judgements[tierIndex].BreaksCombo)
            {
                combo = 0;
                comboBreaks++;
            }
            else
            {
                combo++;
                if (combo > maxCombo) maxCombo = combo;
            }

            // A curve gives points for a timing error, which a section has not, so it gives what the game's curve gives a section.
            earnedPoints += definition.Accuracy.Kind == CustomAccuracyKind.DiscretePoints
                ? PointsOf(tierIndex, 0L, missed ? Standing.Missed : Standing.Hit)
                : TimingAccuracy.TypingPoints(result);

            events.Add(new VsrgJudgeEvent(
                NoteIndex: -1, Column: 0, MapTierToHitResult(tierIndex, tierCount), ErrorTicks: 0L, IsRelease: false, IsMineHit: false, judgedTicks));
            customEvents.Add(new CustomJudgeEvent(
                NoteIndex: -1, Column: 0, tierIndex, ErrorTicks: 0L, IsRelease: false, IsMineHit: false, IsGhostTap: false, judgedTicks, HasTiming: false));
        }

        private double PointsOf(int tierIndex, long errorTicks, Standing standing)
        {
            var tier = definition.Judgements[tierIndex];
            double points = definition.Accuracy.Kind == CustomAccuracyKind.DiscretePoints
                ? definition.Accuracy.PointsPerJudgement[tierIndex]
                : standing == Standing.Missed || tier.TimingWindow is null || (tierIndex == missTierIndex && tier.BreaksCombo)
                    ? TimingAccuracy.MissPoints
                    : TimingAccuracy.HitPointsFromTicks(errorTicks, ratePermille, timingScale);
            return standing == Standing.Hit ? points : Math.Min(0.0, points);
        }

        private void RecordGhostTap(byte column, int tierIndex, long judgedTicks)
        {
            tierCounts[tierIndex]++;
            ghostTaps++;
            judgedCount++;

            var tier = definition.Judgements[tierIndex];
            if (tier.BreaksCombo)
            {
                combo = 0;
                comboBreaks++;
            }

            double points = definition.Accuracy.Kind == CustomAccuracyKind.DiscretePoints
                ? definition.Accuracy.PointsPerJudgement[tierIndex]
                : tier.BreaksCombo || tier.TimingWindow is null
                    ? TimingAccuracy.MissPoints
                    : TimingAccuracy.HitPoints(Math.Max(Math.Abs(tier.TimingWindow.Value.EarlyMs), tier.TimingWindow.Value.LateMs), timingScale);
            earnedPoints += Math.Min(0.0, points);

            HitResult mapped = MapTierToHitResult(tierIndex, tierCount);
            events.Add(new VsrgJudgeEvent(
                NoteIndex: -1,
                column,
                mapped,
                ErrorTicks: 0L,
                IsRelease: false,
                IsMineHit: false,
                judgedTicks));

            customEvents.Add(new CustomJudgeEvent(
                NoteIndex: -1,
                column,
                tierIndex,
                ErrorTicks: 0L,
                IsRelease: false,
                IsMineHit: false,
                IsGhostTap: true,
                judgedTicks));
        }

        private static int JudgeSignedError(TickWindowBounds?[] windows, long signedErrorTicks, int fallbackTier)
        {
            for (int i = 0; i < windows.Length; i++)
            {
                if (windows[i] is TickWindowBounds w
                    && signedErrorTicks >= w.EarlyTicks
                    && signedErrorTicks <= w.LateTicks)
                {
                    return i;
                }
            }
            return fallbackTier;
        }

        private static TickWindowBounds?[] ConvertWindows(
            TimingWindowBounds?[] source,
            double scaleFactor,
            out long widestEarlyTicks,
            out long widestLateTicks)
        {
            var result = new TickWindowBounds?[source.Length];
            widestEarlyTicks = 0L;
            widestLateTicks = 0L;
            for (int i = 0; i < source.Length; i++)
            {
                if (source[i] is not TimingWindowBounds w) continue;
                long early = -FloorMsToTicks(Math.Abs(w.EarlyMs) * scaleFactor);
                long late = FloorMsToTicks(w.LateMs * scaleFactor);
                result[i] = new TickWindowBounds(early, late);
                if (early < widestEarlyTicks) widestEarlyTicks = early;
                if (late > widestLateTicks) widestLateTicks = late;
            }
            return result;
        }

        private static long FloorMsToTicks(double nonNegativeMs)
        {
            double ticks = Math.Floor(Math.Max(0.0, nonNegativeMs) * InputTiming.TicksPerMillisecond);
            return ticks >= long.MaxValue ? long.MaxValue : (long)ticks;
        }

        private static void ValidateSessionConfig(VsrgJudgeConfig config)
        {
            bool validKeyCount = FormatKeys.IsValidVsrgKeyCount(config.KeyCount) || config.KeyCount == FormatKeys.KeyCount;
            if (!validKeyCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(config.KeyCount),
                    config.KeyCount,
                    $"ERR_CUSTOM_RULESET_INVALID_KEYCOUNT: KeyCount must be 1..{KeymodeKey.MaxVsrgKeyCount} or {FormatKeys.KeyCount}, got {config.KeyCount}.");
            }

            if (FormatKeys.IsValidVsrgKeyCount(config.KeyCount))
            {
                ulong validMask = (1UL << config.KeyCount) - 1UL;
                if ((config.ScratchMask & ~validMask) != 0UL)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(config.ScratchMask),
                        config.ScratchMask,
                        $"ERR_CUSTOM_RULESET_INVALID_SCRATCH_MASK: ScratchMask 0x{config.ScratchMask:X} has bits outside 0..{config.KeyCount - 1}.");
                }
            }

            if (config.RatePermille <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(config.RatePermille),
                    config.RatePermille,
                    $"ERR_CUSTOM_RULESET_INVALID_RATE: RatePermille must be greater than 0, got {config.RatePermille}.");
            }
        }

        private static void ValidateReplayEventsAndPauses(List<OrtrEvent> events, List<OrtrPause> pauses, int keyCount)
        {
            int prevEnd = 0;
            for (int p = 0; p < pauses.Count; p++)
            {
                var pause = pauses[p];
                if (pause.StartEventIndex < 0 || pause.EndEventIndex < pause.StartEventIndex || pause.EndEventIndex > events.Count)
                    throw new InvalidDataException($"ERR_ORTR_PAUSES_INVALID: pauses[{p}] event slice [{pause.StartEventIndex}, {pause.EndEventIndex}) is outside [0, {events.Count}].");
                if (p > 0 && pause.StartEventIndex < prevEnd)
                    throw new InvalidDataException($"ERR_ORTR_PAUSES_INVALID: pauses[{p}] overlaps previous pause.");
                prevEnd = pause.EndEventIndex;
            }

            for (int i = 0; i < events.Count; i++)
            {
                if (events[i].Key >= keyCount)
                    throw new InvalidDataException($"ERR_ORTR_EVENTS_INVALID: events[{i}].key {events[i].Key} must be 0..{keyCount - 1}.");
            }
        }

        // On equal times what was typed goes before the keys, as the replay format says.
        private static void DriveSession(CustomRulesetSession session, List<OrtrEvent> events, List<OrtrPause> pauses, List<OrtrTypingInput> typed)
        {
            int pauseIndex = 0;
            int typedIndex = 0;
            bool pauseOpen = false;
            for (int i = 0; i < events.Count; i++)
            {
                while (pauseIndex < pauses.Count && i >= pauses[pauseIndex].EndEventIndex)
                {
                    if (pauseOpen)
                    {
                        session.Resume(pauses[pauseIndex].TimeTicks);
                        pauseOpen = false;
                    }
                    pauseIndex++;
                }

                while (typedIndex < typed.Count && typed[typedIndex].TimeTicks <= events[i].TimeTicks)
                    session.EnterText(typed[typedIndex++]);

                if (!pauseOpen && pauseIndex < pauses.Count
                    && i >= pauses[pauseIndex].StartEventIndex
                    && i < pauses[pauseIndex].EndEventIndex)
                {
                    session.Pause(pauses[pauseIndex].TimeTicks);
                    pauseOpen = true;
                }

                var ev = events[i];
                if (ev.Kind == OrtrEventKind.Press)
                    session.Press(ev.Key, ev.TimeTicks);
                else
                    session.Release(ev.Key, ev.TimeTicks);
            }

            if (pauseOpen && pauseIndex < pauses.Count)
                session.Resume(pauses[pauseIndex].TimeTicks);
            while (typedIndex < typed.Count)
                session.EnterText(typed[typedIndex++]);
        }

        private static HitResult MapTierToHitResult(int tierIndex, int tierCount)
        {
            if (tierCount == 6)
            {
                return tierIndex switch
                {
                    0 => HitResult.Marvelous,
                    1 => HitResult.Perfect,
                    2 => HitResult.Great,
                    3 => HitResult.Good,
                    4 => HitResult.Bad,
                    _ => HitResult.Miss
                };
            }

            if (tierIndex == 0) return HitResult.Marvelous;
            if (tierIndex >= tierCount - 1) return HitResult.Miss;

            double ratio = tierIndex / (double)(tierCount - 1);
            if (ratio <= 0.25) return HitResult.Perfect;
            if (ratio <= 0.50) return HitResult.Great;
            if (ratio <= 0.75) return HitResult.Good;
            return HitResult.Bad;
        }
    }
}
