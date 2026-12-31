using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using OpenRT.Gameplay.Typing;
using OpenRT.Timing;

namespace OpenRT.Gameplay.Scoring
{
    /// <summary>Half-width hit windows in 100 ns ticks, non-negative and non-decreasing from Marvelous to Miss.</summary>
    public readonly record struct TickJudgeWindows(
        long Marvelous,
        long Perfect,
        long Great,
        long Good,
        long Bad,
        long Miss)
    {
        /// <summary>Validates that all six windows are non-negative and non-decreasing.</summary>
        public void Validate()
        {
            if (Marvelous < 0 || Perfect < Marvelous || Great < Perfect || Good < Great || Bad < Good || Miss < Bad)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(Marvelous),
                    $"ERR_TICK_JUDGE_INVALID_WINDOWS: windows must be non-negative and non-decreasing, got [{Marvelous}, {Perfect}, {Great}, {Good}, {Bad}, {Miss}].");
            }
        }

        /// <summary>
        /// Converts millisecond half-width windows to whole 100 ns ticks by flooring each value times 10,000,
        /// preserving exact boundary decisions against integer tick errors.
        /// </summary>
        public static TickJudgeWindows FromMilliseconds(
            double marvelousMs,
            double perfectMs,
            double greatMs,
            double goodMs,
            double badMs,
            double missMs)
        {
            var windows = new TickJudgeWindows(
                FloorMsToTicks(marvelousMs, nameof(marvelousMs)),
                FloorMsToTicks(perfectMs, nameof(perfectMs)),
                FloorMsToTicks(greatMs, nameof(greatMs)),
                FloorMsToTicks(goodMs, nameof(goodMs)),
                FloorMsToTicks(badMs, nameof(badMs)),
                FloorMsToTicks(missMs, nameof(missMs)));
            windows.Validate();
            return windows;
        }

        /// <summary>Converts a five-tier <see cref="JudgeWindows"/> set (and optional miss window) to tick windows.</summary>
        public static TickJudgeWindows FromMilliseconds(JudgeWindows windows, double? missMs = null) =>
            FromMilliseconds(windows.Marvelous, windows.Perfect, windows.Great, windows.Good, windows.Bad, missMs ?? windows.Bad);

        /// <summary>Reads the active windows of <paramref name="scoreProcessor"/> as floored tick windows.</summary>
        public static TickJudgeWindows FromScoreProcessor(ScoreProcessor scoreProcessor)
        {
            ArgumentNullException.ThrowIfNull(scoreProcessor);
            return FromMilliseconds(
                scoreProcessor.WindowMarvelous,
                scoreProcessor.WindowPerfect,
                scoreProcessor.WindowGreat,
                scoreProcessor.WindowGood,
                scoreProcessor.WindowBad,
                scoreProcessor.WindowMiss);
        }

        /// <summary>Judges a non-negative error magnitude in ticks against the inclusive windows.</summary>
        public HitResult JudgeAbsoluteError(long absErrorTicks)
        {
            if ((Marvelous > 0 || Perfect == 0) && absErrorTicks <= Marvelous) return HitResult.Marvelous;
            if (absErrorTicks <= Perfect) return HitResult.Perfect;
            if (absErrorTicks <= Great) return HitResult.Great;
            if (absErrorTicks <= Good) return HitResult.Good;
            if (absErrorTicks <= Bad) return HitResult.Bad;
            return HitResult.Miss;
        }

        /// <summary>Judges a signed error in ticks against the inclusive windows.</summary>
        public HitResult JudgeOffset(long offsetTicks) =>
            JudgeAbsoluteError(offsetTicks == long.MinValue ? long.MaxValue : Math.Abs(offsetTicks));

        private static long FloorMsToTicks(double ms, string paramName)
        {
            if (!double.IsFinite(ms) || ms < 0.0)
                throw new ArgumentOutOfRangeException(paramName, ms, "ERR_TICK_JUDGE_INVALID_WINDOWS: window must be finite and non-negative.");
            double ticks = Math.Floor(ms * InputTiming.TicksPerMillisecond);
            if (ticks > long.MaxValue)
                throw new OverflowException($"ERR_TICK_JUDGE_INVALID_WINDOWS: window {ms} ms exceeds Int64 tick range.");
            return (long)ticks;
        }
    }

    /// <summary>One chart note in exact 100 ns ticks for <see cref="TickJudge"/>.</summary>
    /// <param name="Rank">Which of two notes comes first where their times do not say it (<see cref="JudgingOrder"/>).</param>
    public readonly record struct TickJudgeNote(long StartTicks, long EndTicks, byte Key, bool IsHold, int Rank = 0);

    /// <summary>One chart typing section in exact 100 ns ticks for <see cref="TickJudge"/>.</summary>
    public readonly record struct TickJudgeTypingSection(long StartTicks, long EndTicks, string Text);

    /// <summary>One key press or release event in raw chart ticks, with optional pause context.</summary>
    public readonly record struct TickJudgeKeyEvent(
        long RawTicks,
        byte Key,
        bool IsRelease,
        bool IsPaused = false,
        long PausedAtJudgedTicks = 0);

    /// <summary>One typing input in raw chart ticks (<c>0</c> = char, <c>1</c> = backspace, <c>2</c> = freeToggle).</summary>
    public readonly record struct TickJudgeTypingEvent(long RawTicks, byte Kind, int Codepoint);

    /// <summary>Exact integer judgment totals, score, accuracy in hundred-thousandths of a percent, and max combo.</summary>
    public sealed record TickJudgeSummary(
        long Marvelous,
        long Perfect,
        long Great,
        long Good,
        long Bad,
        long Miss,
        long Score,
        long AccuracyE5,
        long MaxCombo);

    /// <summary>
    /// What Rhythm Judge (ruleset 4) adds to the typing judge: the timing level a hit's worth comes from, and the windows the
    /// release of a hold is judged with.
    /// </summary>
    /// <param name="SwitchPoint">Where a press passes to the newer of two notes; null is <see cref="RhythmJudgeRules.NoteSwitch"/>.</param>
    public readonly record struct RhythmJudgeTickRules(int Level, TickJudgeWindows ReleaseWindows, NoteSwitchPoint? SwitchPoint = null);

    /// <summary>Category of a judgment emitted by <see cref="TickJudge"/>.</summary>
    public enum TickJudgeJudgmentKind
    {
        NoteHit,
        NoteMiss,
        HoldEarlyRelease,
        SuspendedHoldMiss,
        TypingComplete,
        TypingTimeout,

        /// <summary>Rhythm Judge only: the second result of a hold, at its release, or a miss when no release can follow.</summary>
        HoldRelease,

        /// <summary>
        /// Rhythm Judge only: a hold let go too early. It is no result (<see cref="HitResult.None"/>): the hold waits to be pressed
        /// again. The first time for a hold, it ends the combo.
        /// </summary>
        HoldBreak
    }

    /// <summary>One judgment emitted by <see cref="TickJudge"/> in exact chronological order.</summary>
    /// <param name="Points">Under Rhythm Judge, what the result is worth, up to <see cref="RhythmJudgeRules.FullPoints"/>; otherwise 0.</param>
    /// <param name="EndsCombo">
    /// Set on a <see cref="TickJudgeJudgmentKind.HoldBreak"/> that ends the combo; a miss ends it by its result.
    /// </param>
    public readonly record struct TickJudgeJudgment(
        TickJudgeJudgmentKind Kind,
        HitResult Result,
        long ErrorTicks,
        long JudgedAtTicks,
        int TargetIndex,
        long Points = 0,
        bool EndsCombo = false)
    {
        /// <summary>Whether this judges the release of a hold under Rhythm Judge.</summary>
        public bool IsRelease => Kind is TickJudgeJudgmentKind.HoldRelease or TickJudgeJudgmentKind.HoldBreak;
    }

    /// <summary>Outcome category of a key press processed by <see cref="TickJudge.ProcessPress"/>.</summary>
    public enum TickJudgePressStatus
    {
        IgnoredAlreadyDown,
        ResumedHold,
        SuppressedByTyping,
        NoTarget,
        Hit
    }

    /// <summary>Result of processing one key press.</summary>
    public readonly record struct TickJudgePressOutcome(
        TickJudgePressStatus Status,
        int NoteIndex,
        HitResult Result,
        long ErrorTicks);

    /// <summary>Outcome for one hold released or settled from suspension.</summary>
    /// <param name="Broken">Rhythm Judge only: let go too early, so the hold is not over and may be taken up again.</param>
    public readonly record struct TickJudgeReleaseOutcome(
        int NoteIndex,
        bool Suspended,
        bool ReleasedWithMiss,
        long ReleaseTicks,
        bool Broken = false);

    /// <summary>Result of processing one typed Unicode scalar.</summary>
    public readonly record struct TickJudgeTypingCharOutcome(
        bool HandledBySection,
        int SectionIndex,
        TypingKeyResult KeyResult,
        long JudgedAtTicks);

    /// <summary>Result of processing one backspace input.</summary>
    public readonly record struct TickJudgeTypingBackspaceOutcome(
        bool HandledBySection,
        int SectionIndex,
        bool Changed);

    /// <summary>Prepared typing section kept after printable-ASCII filtering and deadline clamping.</summary>
    public readonly record struct TickJudgePreparedTypingSection(
        int SourceIndex,
        long StartTicks,
        long EndTicks,
        long DeadlineTicks,
        string Text);

    /// <summary>
    /// Shared 100 ns integer-tick judging engine implementing OpenRT ruleset 0, version 1 (see <c>docs/formats/ortr.md</c>).
    /// Live gameplay drives an instance incrementally; replay re-judging runs the exact same state machine via <see cref="Rejudge"/>.
    /// </summary>
    /// <remarks>
    /// With <see cref="RhythmJudge"/> set it judges by Rhythm Judge instead (ruleset 4, rules version 1):
    /// <list type="bullet">
    /// <item>A hold is two results, one at its press and one at its release.</item>
    /// <item>A press counts for the older of the open notes around it for seven tenths of the gap between them
    /// (<see cref="RhythmJudgeRules.NoteSwitch"/>), and for the newer one from there on. The other stays open.</item>
    /// <item>A release before the release window breaks the hold, and a press of the key takes it up again until shortly
    /// after the hold's end, and only before the next note of the key (<see cref="RhythmJudgeRules.TakesUpHold"/>). So does a
    /// press of a hold whose own press was missed. A press takes, in this order: a hold let go during a pause, a typing
    /// section, a note, a broken hold.</item>
    /// <item>Only the first break of a hold ends the combo. A missed press is no break.</item>
    /// <item>A broken hold misses its release as soon as a note of its key that lies after its end is hit.</item>
    /// <item>A release inside the window is judged; after a break or a missed press it is Bad at best.</item>
    /// <item>A hold still held, or still broken, when the release window has passed on the release clock is a miss.</item>
    /// <item>A hold let go during a pause and not pressed again in time is released at the pause.</item>
    /// <item>The accuracy is the mean of what each result is worth (<see cref="RhythmJudgePointsOf"/>), rounded down.</item>
    /// </list>
    /// </remarks>
    public sealed class TickJudge
    {
        /// <summary>
        /// The dated version of OD judging for RhythmTyper (<c>docs/versions/od-judging-rhythmtyper.md</c>), or
        /// <c>draft</c> while it can still change.
        /// </summary>
        public const string OpenRtRulesVersion = "2026-12-31";

        public const byte TypingKindChar = 0;
        public const byte TypingKindBackspace = 1;
        public const byte TypingKindFreeToggle = 2;

        private struct TypingSectionState
        {
            public long StartTicks;
            public long EndTicks;
            public long DeadlineTicks;
            public string Text;
            public int Correct;
            public bool HasWrong;
            public bool IsJudged;
            public long JudgedAtTicks;
        }

        private readonly record struct SuspendedHold(int NoteIndex, long PausedAtJudgedTicks);

        private readonly TickJudgeNote[] notes;
        private readonly int[] places;
        private readonly Comparer<int> byPlace;
        private readonly bool[] noteHit;
        private readonly bool[] noteMissed;
        private readonly bool[] noteHolding;
        private readonly int[] noteOrderByStart;
        private readonly int[][] notesByKey;
        // By note, the start of the note that follows on the same key, or long.MaxValue for the last.
        private readonly long[] nextStartByNote;
        private readonly int[] firstPendingByKey;
        private readonly List<int> activeHeldNotes = new();
        private readonly bool[] keyDown = new bool[256];
        private readonly List<SuspendedHold> suspendedHolds = new();

        // Rhythm Judge only. A hold marked here was broken or had its press missed; it stays marked once taken up again.
        private readonly bool[] holdBroken;
        // Rhythm Judge only: holds let go early at least once, which a missed press alone does not make them.
        private readonly bool[] holdLetGo;
        // Marked holds that are up now: they wait to be pressed again, for a later note to be hit, or for their release
        // window to pass.
        private readonly List<int> brokenHolds = new();
        // Rhythm Judge only. By key, the latest time of a note that was hit: its start for a press, its end for a release.
        private readonly long[] latestHit = new long[256];
        private RhythmJudgeTickRules? rhythmJudge;
        private long rhythmJudgePoints;
        private bool officialRtMode;
        private readonly List<int> officialMissedStartHolds = new();

        private TypingSectionState[] typingSections = Array.Empty<TypingSectionState>();
        private int nextUnjudgedTypingIndex;
        private int nextExpiringNotePos;
        private bool freeTypingOpen;

        private TickJudgeWindows windows;
        private TickJudgeWindows? releaseWindows;
        private int ratePermille;
        private long freeTypingQuietTicks;

        private long countMarvelous;
        private long countPerfect;
        private long countGreat;
        private long countGood;
        private long countBad;
        private long countMiss;
        private long score;
        private long combo;
        private long maxCombo;
        private double earnedPoints;
        private long judgedCount;

        private readonly Action<TickJudgeJudgment>? onJudgment;
        private readonly Action<TickJudgeReleaseOutcome>? onSuspendedHoldSettled;
        private readonly Action? onFreeTypingClosed;

        public TickJudge(
            IReadOnlyList<TickJudgeNote> notes,
            IReadOnlyList<TickJudgeTypingSection> typingSections,
            TickJudgeWindows windows,
            int ratePermille,
            Action<TickJudgeJudgment>? onJudgment = null,
            Action<TickJudgeReleaseOutcome>? onSuspendedHoldSettled = null,
            Action? onFreeTypingClosed = null)
        {
            ArgumentNullException.ThrowIfNull(notes);
            ArgumentNullException.ThrowIfNull(typingSections);
            windows.Validate();
            if (ratePermille <= 0)
                throw new ArgumentOutOfRangeException(nameof(ratePermille), ratePermille, "ERR_TICK_JUDGE_INVALID_RATE: ratePermille must be greater than 0.");

            this.windows = windows;
            this.ratePermille = ratePermille;
            freeTypingQuietTicks = InputTiming.FreeTypingQuietTicks(ratePermille);
            this.onJudgment = onJudgment;
            this.onSuspendedHoldSettled = onSuspendedHoldSettled;
            this.onFreeTypingClosed = onFreeTypingClosed;

            this.notes = new TickJudgeNote[notes.Count];
            for (int i = 0; i < notes.Count; i++) this.notes[i] = notes[i];
            noteHit = new bool[notes.Count];
            noteMissed = new bool[notes.Count];
            noteHolding = new bool[notes.Count];
            holdBroken = new bool[notes.Count];
            holdLetGo = new bool[notes.Count];

            places = JudgingOrder.PlacesOf(this.notes);
            byPlace = Comparer<int>.Create((a, b) => places[a].CompareTo(places[b]));
            noteOrderByStart = BuildNoteOrderByStart(this.notes, places);
            notesByKey = BuildNotesByKey(this.notes, noteOrderByStart);
            nextStartByNote = BuildNextStarts(this.notes, notesByKey);
            firstPendingByKey = new int[256];
            Array.Fill(latestHit, long.MinValue);
            ReplaceTypingSections(typingSections);
        }

        public TickJudgeWindows Windows
        {
            get => windows;
            set
            {
                value.Validate();
                windows = value;
            }
        }

        /// <summary>Hold release windows for ruleset 0; when null, <see cref="Windows"/> applies (scaled 1.5x under <see cref="OfficialRtMode"/>).</summary>
        public TickJudgeWindows? ReleaseWindows
        {
            get => releaseWindows;
            set
            {
                value?.Validate();
                releaseWindows = value;
            }
        }

        public int RatePermille
        {
            get => ratePermille;
            set
            {
                if (value <= 0)
                    throw new ArgumentOutOfRangeException(nameof(value), value, "ERR_TICK_JUDGE_INVALID_RATE: ratePermille must be greater than 0.");
                ratePermille = value;
                freeTypingQuietTicks = InputTiming.FreeTypingQuietTicks(value);
            }
        }

        /// <summary>
        /// Null judges by ruleset 0; a value judges by Rhythm Judge, with <see cref="Windows"/> as the press windows. Set it before
        /// the first input. Its windows may follow the playback speed during a play.
        /// </summary>
        public RhythmJudgeTickRules? RhythmJudge
        {
            get => rhythmJudge;
            set
            {
                if (value is { } rules)
                {
                    if (!RhythmJudgeRules.IsValidLevel(rules.Level))
                        throw new ArgumentOutOfRangeException(nameof(value), rules.Level, "ERR_TICK_JUDGE_INVALID_LEVEL: the Rhythm Judge level is out of range.");
                    rules.ReleaseWindows.Validate();
                }
                rhythmJudge = value;
            }
        }

        /// <summary>
        /// When true (and <see cref="RhythmJudge"/> is null), judges under Official Rhythm Typer 4-tier rules
        /// (Perfect / Good / OK / Miss, 1.5x hold releases, discrete 100/50/25/0 accuracy, and combo-scaled score).
        /// </summary>
        public bool OfficialRtMode
        {
            get => officialRtMode && rhythmJudge == null;
            set => officialRtMode = value;
        }

        private TickJudgeWindows OfficialReleaseWindows => releaseWindows ?? OfficialRtRules.ScaleReleaseWindows(windows);

        /// <summary>
        /// Under Rhythm Judge or Official RT, the chart ticks by which the release clock runs behind the press clock: a release
        /// at press-clock tick <c>t</c> is judged at <c>t - ReleaseOffsetTicks</c>. It moves when a hold that is never released runs out.
        /// </summary>
        public long ReleaseOffsetTicks { get; set; }

        public bool FreeTypingOpen => freeTypingOpen;
        public int KeptTypingSectionCount => typingSections.Length;
        public long Score => score;
        public long Combo => combo;
        public long MaxCombo => maxCombo;
        public long CountMarvelous => countMarvelous;
        public long CountPerfect => countPerfect;
        public long CountGreat => countGreat;
        public long CountGood => countGood;
        public long CountBad => countBad;
        public long CountMiss => countMiss;
        public double Accuracy => (rhythmJudge != null || OfficialRtMode) ? AccuracyE5 / 100_000.0 : TimingAccuracy.PercentFromPoints(earnedPoints, judgedCount);

        // Rounded down under Rhythm Judge, so that 100 % means that every result was worth everything.
        public long AccuracyE5
        {
            get
            {
                // Read once: another thread can load a chart, which starts the count again.
                long judged = judgedCount;
                if (rhythmJudge != null)
                    return judged == 0 ? RhythmJudgeRules.FullPoints : rhythmJudgePoints / judged;
                if (OfficialRtMode)
                    return OfficialRtRules.ComputeAccuracyE5(countPerfect, countGood, countBad, countMiss);
                return TimingAccuracy.AccuracyE5FromPoints(earnedPoints, judged);
            }
        }

        public TickJudgeSummary GetSummary() =>
            new(countMarvelous, countPerfect, countGreat, countGood, countBad, countMiss, score, AccuracyE5, maxCombo);

        /// <summary>Resets all note, typing, key, hold, and score state while retaining the loaded chart.</summary>
        public void Reset()
        {
            Array.Clear(noteHit);
            Array.Clear(noteMissed);
            Array.Clear(noteHolding);
            Array.Clear(keyDown);
            Array.Clear(firstPendingByKey);
            activeHeldNotes.Clear();
            suspendedHolds.Clear();
            Array.Clear(holdBroken);
            Array.Clear(holdLetGo);
            brokenHolds.Clear();
            officialMissedStartHolds.Clear();
            Array.Fill(latestHit, long.MinValue);
            rhythmJudgePoints = 0L;
            nextExpiringNotePos = 0;
            ResetTypingState();

            countMarvelous = 0;
            countPerfect = 0;
            countGreat = 0;
            countGood = 0;
            countBad = 0;
            countMiss = 0;
            score = 0;
            combo = 0;
            maxCombo = 0;
            earnedPoints = 0.0;
            judgedCount = 0L;
        }

        /// <summary>Resets all kept typing sections and closes free typing without affecting notes or keys.</summary>
        public void ResetTypingState()
        {
            for (int i = 0; i < typingSections.Length; i++)
            {
                typingSections[i].Correct = 0;
                typingSections[i].HasWrong = false;
                typingSections[i].IsJudged = false;
                typingSections[i].JudgedAtTicks = 0;
            }
            nextUnjudgedTypingIndex = 0;
            freeTypingOpen = false;
        }

        /// <summary>Replaces the loaded typing sections using the ruleset's printable-ASCII filter and deadline clamp.</summary>
        public IReadOnlyList<TickJudgePreparedTypingSection> ReplaceTypingSections(IReadOnlyList<TickJudgeTypingSection> rawSections)
        {
            ArgumentNullException.ThrowIfNull(rawSections);
            var prepared = PrepareTypingSections(rawSections);
            typingSections = new TypingSectionState[prepared.Count];
            for (int i = 0; i < prepared.Count; i++)
            {
                var p = prepared[i];
                typingSections[i] = new TypingSectionState
                {
                    StartTicks = p.StartTicks,
                    EndTicks = p.EndTicks,
                    DeadlineTicks = p.DeadlineTicks,
                    Text = p.Text
                };
            }
            nextUnjudgedTypingIndex = 0;
            freeTypingOpen = false;
            return prepared;
        }

        /// <summary>Marks note <paramref name="noteIndex"/> as already settled outside this judge (such as by autoplay).</summary>
        public void MarkNoteExternallySettled(int noteIndex)
        {
            if ((uint)noteIndex >= (uint)notes.Length) return;
            noteHit[noteIndex] = true;
            if (noteHolding[noteIndex])
            {
                noteHolding[noteIndex] = false;
                activeHeldNotes.Remove(noteIndex);
            }
            brokenHolds.Remove(noteIndex);
        }

        /// <summary>Returns the index of the kept typing section active at <paramref name="judgedTicks"/>, or <c>-1</c>.</summary>
        public int ActiveTypingSectionIndexAt(long judgedTicks)
        {
            for (int i = nextUnjudgedTypingIndex; i < typingSections.Length; i++)
            {
                ref readonly var s = ref typingSections[i];
                if (s.StartTicks > judgedTicks) break;
                if (!s.IsJudged && judgedTicks < s.DeadlineTicks) return i;
            }
            return -1;
        }

        /// <summary>Whether free typing may open at <paramref name="judgedTicks"/> without mutating state.</summary>
        public bool CanOpenFreeTyping(long judgedTicks)
        {
            for (int i = 0; i < typingSections.Length; i++)
            {
                ref readonly var s = ref typingSections[i];
                if (s.StartTicks > judgedTicks) break;
                if (!s.IsJudged && judgedTicks < s.DeadlineTicks) return false;
                long endedTicks = s.IsJudged ? s.JudgedAtTicks : s.DeadlineTicks;
                if ((Int128)judgedTicks < (Int128)endedTicks + freeTypingQuietTicks) return false;
            }
            return true;
        }

        /// <summary>
        /// Whether no input at <paramref name="judgedTicks"/> on the press clock or later can change the result any more, so that
        /// <see cref="DrainRemaining"/> gives the same whatever the player still does. Ask it after <see cref="AdvanceTo"/> the
        /// same time.
        /// </summary>
        public bool EverythingJudged(long judgedTicks)
        {
            for (int i = 0; i < typingSections.Length; i++)
            {
                if (!typingSections[i].IsJudged) return false;
            }

            long releaseTicks = checked(judgedTicks - ReleaseOffsetTicks);
            // Where releases are not judged, a key let go breaks its hold until shortly before the end. A pause tells the time
            // by the press clock.
            long earliestRelease = Math.Min(judgedTicks, releaseTicks);
            for (int i = 0; i < notes.Length; i++)
            {
                if (noteHit[i] || noteMissed[i]) continue;
                // A later press only misses the note, as no press does, but what follows in a hold can still count.
                if ((Int128)judgedTicks <= (Int128)notes[i].StartTicks + windows.Bad) return false;
                if (!notes[i].IsHold) continue;
                if (rhythmJudge is { } held ? ReleaseCounts(i, releaseTicks, held.ReleaseWindows.Bad)
                    : OfficialRtMode ? ReleaseCounts(i, releaseTicks, OfficialReleaseWindows.Bad)
                    : LetGoBreaks(i, earliestRelease)) return false;
            }

            if (rhythmJudge is not { } rules)
            {
                if (OfficialRtMode)
                {
                    long offBad = OfficialReleaseWindows.Bad;
                    foreach (int index in activeHeldNotes)
                    {
                        if (ReleaseCounts(index, releaseTicks, offBad)) return false;
                    }
                    foreach (int index in officialMissedStartHolds)
                    {
                        if (ReleaseCounts(index, releaseTicks, offBad)) return false;
                    }
                    foreach (SuspendedHold hold in suspendedHolds)
                    {
                        if (ReleaseCounts(hold.NoteIndex, checked(hold.PausedAtJudgedTicks - ReleaseOffsetTicks), offBad)) return false;
                    }
                    return true;
                }
                foreach (int index in activeHeldNotes)
                {
                    if (LetGoBreaks(index, earliestRelease)) return false;
                }
                foreach (SuspendedHold hold in suspendedHolds)
                {
                    if (LetGoBreaks(hold.NoteIndex, Math.Min(hold.PausedAtJudgedTicks, earliestRelease))) return false;
                }
                return true;
            }

            long bad = rules.ReleaseWindows.Bad;
            foreach (int index in activeHeldNotes)
            {
                if (ReleaseCounts(index, releaseTicks, bad)) return false;
            }
            foreach (SuspendedHold hold in suspendedHolds)
            {
                if (ReleaseCounts(hold.NoteIndex, checked(hold.PausedAtJudgedTicks - ReleaseOffsetTicks), bad)) return false;
            }
            foreach (int index in brokenHolds)
            {
                if (ReleaseCounts(index, releaseTicks, bad)
                    && RhythmJudgeRules.TakesUpHold(judgedTicks, notes[index].EndTicks, nextStartByNote[index], bad))
                    return false;
            }
            return true;
        }

        private bool LetGoBreaks(int noteIndex, long releaseTicks) => (Int128)releaseTicks < (Int128)notes[noteIndex].EndTicks - (releaseWindows ?? windows).Miss;

        // Under Rhythm Judge, a release from here on can be more than a miss. Later than that it is one, as the hold becomes
        // without a release.
        private bool ReleaseCounts(int noteIndex, long releaseTicks, long badTicks) =>
            (Int128)releaseTicks <= (Int128)notes[noteIndex].EndTicks + badTicks;

        /// <summary>Applies all chronological expirations up to <paramref name="judgedTicks"/>.</summary>
        public void AdvanceTo(long judgedTicks) => ExpireUpTo(judgedTicks, drainAll: false);

        /// <summary>Drains all remaining unjudged typing sections, notes, and suspended holds chronologically.</summary>
        public void DrainRemaining() => ExpireUpTo(long.MaxValue, drainAll: true);

        private void ExpireUpTo(long judgedTicks, bool drainAll)
        {
            while (nextUnjudgedTypingIndex < typingSections.Length && typingSections[nextUnjudgedTypingIndex].IsJudged)
                nextUnjudgedTypingIndex++;

            if (freeTypingOpen
                && nextUnjudgedTypingIndex < typingSections.Length
                && (drainAll || typingSections[nextUnjudgedTypingIndex].StartTicks <= judgedTicks))
            {
                freeTypingOpen = false;
                onFreeTypingClosed?.Invoke();
            }

            while (true)
            {
                while (nextUnjudgedTypingIndex < typingSections.Length && typingSections[nextUnjudgedTypingIndex].IsJudged)
                    nextUnjudgedTypingIndex++;
                while (nextExpiringNotePos < noteOrderByStart.Length
                    && (noteHit[noteOrderByStart[nextExpiringNotePos]] || noteMissed[noteOrderByStart[nextExpiringNotePos]]))
                    nextExpiringNotePos++;

                int bestKind = -1;
                Int128 bestExpiry = Int128.MaxValue;

                if (nextUnjudgedTypingIndex < typingSections.Length)
                {
                    long deadline = typingSections[nextUnjudgedTypingIndex].DeadlineTicks;
                    if (drainAll || deadline <= judgedTicks)
                    {
                        bestKind = 0;
                        bestExpiry = deadline;
                    }
                }

                int candidateNoteIndex = -1;
                if (nextExpiringNotePos < noteOrderByStart.Length)
                {
                    int idx = noteOrderByStart[nextExpiringNotePos];
                    Int128 noteExpiry = (Int128)notes[idx].StartTicks + windows.Miss;
                    if ((drainAll || noteExpiry < judgedTicks) && (bestKind < 0 || noteExpiry < bestExpiry))
                    {
                        bestKind = 1;
                        bestExpiry = noteExpiry;
                        candidateNoteIndex = idx;
                    }
                }

                int candidateHoldPos = -1;
                if (suspendedHolds.Count > 0)
                {
                    int minPos = 0;
                    long minPausedAt = suspendedHolds[0].PausedAtJudgedTicks;
                    for (int i = 1; i < suspendedHolds.Count; i++)
                    {
                        if (suspendedHolds[i].PausedAtJudgedTicks < minPausedAt)
                        {
                            minPausedAt = suspendedHolds[i].PausedAtJudgedTicks;
                            minPos = i;
                        }
                    }

                    Int128 holdExpiry = (Int128)minPausedAt + windows.Miss;
                    if ((drainAll || holdExpiry < judgedTicks) && (bestKind < 0 || holdExpiry < bestExpiry))
                    {
                        bestKind = 2;
                        bestExpiry = holdExpiry;
                        candidateHoldPos = minPos;
                    }
                }

                int releaseNoteIndex = -1;
                if (rhythmJudge is { } releaseRules && NextRelease(releaseRules, out int releasing, out Int128 releaseExpiry)
                    && (drainAll || releaseExpiry < judgedTicks) && (bestKind < 0 || releaseExpiry < bestExpiry))
                {
                    bestKind = 3;
                    bestExpiry = releaseExpiry;
                    releaseNoteIndex = releasing;
                }
                else if (OfficialRtMode && NextOfficialRelease(out int officialReleasing, out Int128 officialReleaseExpiry)
                    && (drainAll || officialReleaseExpiry < judgedTicks) && (bestKind < 0 || officialReleaseExpiry < bestExpiry))
                {
                    bestKind = 4;
                    bestExpiry = officialReleaseExpiry;
                    releaseNoteIndex = officialReleasing;
                }

                if (bestKind < 0) break;

                if (bestKind == 0)
                {
                    int secIdx = nextUnjudgedTypingIndex++;
                    ref var sec = ref typingSections[secIdx];
                    sec.IsJudged = true;
                    sec.JudgedAtTicks = sec.DeadlineTicks;
                    var grade = TypingText.Grade(sec.Correct, sec.Text.Length);
                    RecordJudgment(TickJudgeJudgmentKind.TypingTimeout, grade, 0L, sec.DeadlineTicks, secIdx);
                }
                else if (bestKind == 1)
                {
                    noteMissed[candidateNoteIndex] = true;
                    nextExpiringNotePos++;
                    if (rhythmJudge != null && notes[candidateNoteIndex].IsHold)
                    {
                        holdBroken[candidateNoteIndex] = true;
                        brokenHolds.Add(candidateNoteIndex);
                    }
                    else if (OfficialRtMode && notes[candidateNoteIndex].IsHold)
                    {
                        officialMissedStartHolds.Add(candidateNoteIndex);
                    }
                    RecordJudgment(TickJudgeJudgmentKind.NoteMiss, HitResult.Miss, windows.Miss, ClampInt128ToLong(bestExpiry), candidateNoteIndex);
                    // A later note may have been hit while this one was still open.
                    MissPassedHolds(notes[candidateNoteIndex].Key, ClampInt128ToLong(bestExpiry));
                }
                else if (bestKind == 3)
                {
                    // On the release clock the window closed at the note's end plus the release window.
                    var rules = rhythmJudge!.Value;
                    activeHeldNotes.Remove(releaseNoteIndex);
                    brokenHolds.Remove(releaseNoteIndex);
                    noteHolding[releaseNoteIndex] = false;
                    RecordJudgment(
                        TickJudgeJudgmentKind.HoldRelease,
                        HitResult.Miss,
                        rules.ReleaseWindows.Miss,
                        ClampInt128ToLong((Int128)notes[releaseNoteIndex].EndTicks + rules.ReleaseWindows.Miss),
                        releaseNoteIndex);
                }
                else if (bestKind == 4)
                {
                    var rel = OfficialReleaseWindows;
                    activeHeldNotes.Remove(releaseNoteIndex);
                    officialMissedStartHolds.Remove(releaseNoteIndex);
                    noteHolding[releaseNoteIndex] = false;
                    RecordJudgment(
                        TickJudgeJudgmentKind.HoldRelease,
                        HitResult.Miss,
                        rel.Miss,
                        ClampInt128ToLong((Int128)notes[releaseNoteIndex].EndTicks + rel.Miss),
                        releaseNoteIndex);
                }
                else if (rhythmJudge is { } rules)
                {
                    var hold = suspendedHolds[candidateHoldPos];
                    suspendedHolds.RemoveAt(candidateHoldPos);
                    ReleaseRhythmJudgeHold(rules, hold.NoteIndex, ClampInt128ToLong((Int128)hold.PausedAtJudgedTicks - ReleaseOffsetTicks));
                }
                else if (OfficialRtMode)
                {
                    var hold = suspendedHolds[candidateHoldPos];
                    suspendedHolds.RemoveAt(candidateHoldPos);
                    var outcome = ReleaseOfficialRtHold(hold.NoteIndex, ClampInt128ToLong((Int128)hold.PausedAtJudgedTicks - ReleaseOffsetTicks));
                    onSuspendedHoldSettled?.Invoke(outcome);
                }
                else
                {
                    var hold = suspendedHolds[candidateHoldPos];
                    suspendedHolds.RemoveAt(candidateHoldPos);
                    long holdMissWindow = (releaseWindows ?? windows).Miss;
                    bool missed = (Int128)hold.PausedAtJudgedTicks < (Int128)notes[hold.NoteIndex].EndTicks - holdMissWindow;
                    onSuspendedHoldSettled?.Invoke(new TickJudgeReleaseOutcome(hold.NoteIndex, Suspended: false, missed, hold.PausedAtJudgedTicks));
                    if (missed)
                        RecordJudgment(TickJudgeJudgmentKind.SuspendedHoldMiss, HitResult.Miss, holdMissWindow, hold.PausedAtJudgedTicks, hold.NoteIndex);
                }
            }
        }

        // The held or broken hold whose release window closes first, with the press-clock tick it closes at; the first in the
        // judging order on a tie.
        private bool NextRelease(RhythmJudgeTickRules rules, out int noteIndex, out Int128 expiry)
        {
            noteIndex = -1;
            expiry = Int128.MaxValue;
            // A span reads the size once: another thread can load a chart, which empties the lists.
            foreach (int index in CollectionsMarshal.AsSpan(activeHeldNotes)) Consider(index, ref noteIndex, ref expiry);
            foreach (int index in CollectionsMarshal.AsSpan(brokenHolds)) Consider(index, ref noteIndex, ref expiry);
            return noteIndex >= 0;

            void Consider(int index, ref int best, ref Int128 bestExpiry)
            {
                Int128 closes = (Int128)notes[index].EndTicks + rules.ReleaseWindows.Miss + ReleaseOffsetTicks;
                if (closes < bestExpiry || (closes == bestExpiry && places[index] < places[best]))
                {
                    best = index;
                    bestExpiry = closes;
                }
            }
        }

        // A Rhythm Judge hold that stopped being held at releaseTicks on the release clock.
        private TickJudgeReleaseOutcome ReleaseRhythmJudgeHold(RhythmJudgeTickRules rules, int noteIndex, long releaseTicks)
        {
            Int128 error = (Int128)releaseTicks - notes[noteIndex].EndTicks;
            if (error < -(Int128)rules.ReleaseWindows.Miss)
            {
                holdBroken[noteIndex] = true;
                brokenHolds.Add(noteIndex);
                bool endsCombo = !holdLetGo[noteIndex];
                holdLetGo[noteIndex] = true;
                if (endsCombo) combo = 0;
                onJudgment?.Invoke(new TickJudgeJudgment(
                    TickJudgeJudgmentKind.HoldBreak, HitResult.None, ClampInt128ToLong(error), releaseTicks, noteIndex, EndsCombo: endsCombo));
                MissPassedHolds(notes[noteIndex].Key, releaseTicks);
                return new TickJudgeReleaseOutcome(noteIndex, Suspended: false, ReleasedWithMiss: false, releaseTicks, Broken: true);
            }

            var result = rules.ReleaseWindows.JudgeAbsoluteError(ClampInt128ToLong(Int128.Abs(error)));
            if (holdBroken[noteIndex]) result = RhythmJudgeRules.JudgmentAfterBreak(result);
            RecordJudgment(TickJudgeJudgmentKind.HoldRelease, result, ClampInt128ToLong(error), releaseTicks, noteIndex);
            if (result != HitResult.Miss) RememberHit(noteIndex, notes[noteIndex].EndTicks, releaseTicks);
            return new TickJudgeReleaseOutcome(noteIndex, Suspended: false, result == HitResult.Miss, releaseTicks);
        }

        // Called after a hit is counted, so that the hit's miss of an earlier hold comes after it, as in osu!lazer.
        private void RememberHit(int noteIndex, long objectTicks, long judgedTicks)
        {
            byte key = notes[noteIndex].Key;
            if (objectTicks > latestHit[key]) latestHit[key] = objectTicks;
            MissPassedHolds(key, judgedTicks);
        }

        // Misses the release of every broken hold of the key that ended before a note that was hit, earliest start first
        // and then in the judging order.
        private void MissPassedHolds(byte key, long judgedTicks)
        {
            if (rhythmJudge is not { } rules) return;

            while (true)
            {
                int passed = -1;
                foreach (int index in CollectionsMarshal.AsSpan(brokenHolds))
                {
                    if (notes[index].Key != key || notes[index].EndTicks >= latestHit[key]) continue;
                    if (passed < 0 || notes[index].StartTicks < notes[passed].StartTicks
                        || (notes[index].StartTicks == notes[passed].StartTicks && places[index] < places[passed]))
                        passed = index;
                }

                if (passed < 0) return;
                brokenHolds.Remove(passed);
                RecordJudgment(TickJudgeJudgmentKind.HoldRelease, HitResult.Miss, rules.ReleaseWindows.Miss, judgedTicks, passed);
            }
        }

        // Takes up the earliest broken hold on the key that can still be taken up.
        private int ResumeBrokenHold(RhythmJudgeTickRules rules, long judgedTicks, byte key)
        {
            int chosen = -1;
            foreach (int index in CollectionsMarshal.AsSpan(brokenHolds))
            {
                if (notes[index].Key != key
                    || !RhythmJudgeRules.TakesUpHold(judgedTicks, notes[index].EndTicks, nextStartByNote[index], rules.ReleaseWindows.Bad))
                    continue;
                if (chosen < 0 || notes[index].StartTicks < notes[chosen].StartTicks
                    || (notes[index].StartTicks == notes[chosen].StartTicks && places[index] < places[chosen]))
                    chosen = index;
            }

            if (chosen >= 0)
            {
                brokenHolds.Remove(chosen);
                noteHolding[chosen] = true;
                InsertActiveHoldSorted(chosen);
            }
            return chosen;
        }

        private bool NextOfficialRelease(out int noteIndex, out Int128 expiry)
        {
            noteIndex = -1;
            expiry = Int128.MaxValue;
            long relMiss = OfficialReleaseWindows.Miss;
            foreach (int index in CollectionsMarshal.AsSpan(activeHeldNotes)) Consider(index, ref noteIndex, ref expiry);
            foreach (int index in CollectionsMarshal.AsSpan(officialMissedStartHolds)) Consider(index, ref noteIndex, ref expiry);
            return noteIndex >= 0;

            void Consider(int index, ref int best, ref Int128 bestExpiry)
            {
                Int128 closes = (Int128)notes[index].EndTicks + relMiss + ReleaseOffsetTicks;
                if (closes < bestExpiry || (closes == bestExpiry && index < best))
                {
                    best = index;
                    bestExpiry = closes;
                }
            }
        }

        private TickJudgeReleaseOutcome ReleaseOfficialRtHold(int noteIndex, long releaseTicks)
        {
            var rel = OfficialReleaseWindows;
            Int128 error = (Int128)releaseTicks - notes[noteIndex].EndTicks;
            if (error < -(Int128)rel.Bad)
            {
                RecordJudgment(TickJudgeJudgmentKind.HoldEarlyRelease, HitResult.Miss, rel.Miss, releaseTicks, noteIndex);
                return new TickJudgeReleaseOutcome(noteIndex, Suspended: false, ReleasedWithMiss: true, releaseTicks);
            }

            long absErr = ClampInt128ToLong(Int128.Abs(error));
            HitResult result = absErr <= rel.Bad ? rel.JudgeAbsoluteError(absErr) : HitResult.Miss;
            RecordJudgment(TickJudgeJudgmentKind.HoldRelease, result, ClampInt128ToLong(error), releaseTicks, noteIndex);
            return new TickJudgeReleaseOutcome(noteIndex, Suspended: false, ReleasedWithMiss: result == HitResult.Miss, releaseTicks);
        }

        // Null outside Rhythm Judge and Official RT: Official RT picks the nearest note (1/2); legacy ruleset 0 picks the oldest.
        private NoteSwitchPoint? SwitchPoint => rhythmJudge is { } rules
            ? rules.SwitchPoint ?? RhythmJudgeRules.NoteSwitch
            : OfficialRtMode ? new NoteSwitchPoint(1, 2) : null;

        /// <summary>Processes a key press at <paramref name="judgedTicks"/>, expiring overdue objects first.</summary>
        public TickJudgePressOutcome ProcessPress(long judgedTicks, byte key)
        {
            AdvanceTo(judgedTicks);

            if (keyDown[key])
                return new TickJudgePressOutcome(TickJudgePressStatus.IgnoredAlreadyDown, -1, HitResult.None, 0L);

            keyDown[key] = true;

            if (!freeTypingOpen)
            {
                for (int i = 0; i < suspendedHolds.Count; i++)
                {
                    var hold = suspendedHolds[i];
                    if (notes[hold.NoteIndex].Key != key) continue;
                    if ((Int128)judgedTicks > (Int128)hold.PausedAtJudgedTicks + windows.Miss) continue;

                    suspendedHolds.RemoveAt(i);
                    noteHolding[hold.NoteIndex] = true;
                    InsertActiveHoldSorted(hold.NoteIndex);
                    return new TickJudgePressOutcome(TickJudgePressStatus.ResumedHold, hold.NoteIndex, HitResult.None, 0L);
                }
            }

            if (freeTypingOpen || ActiveTypingSectionIndexAt(judgedTicks) >= 0)
                return new TickJudgePressOutcome(TickJudgePressStatus.SuppressedByTyping, -1, HitResult.None, 0L);

            int[] keyNotes = notesByKey[key];
            ref int cursor = ref firstPendingByKey[key];
            while (cursor < keyNotes.Length && (noteHit[keyNotes[cursor]] || noteMissed[keyNotes[cursor]]))
                cursor++;

            var choice = new NoteChoice(judgedTicks, SwitchPoint);
            for (int i = cursor; i < keyNotes.Length; i++)
            {
                int idx = keyNotes[i];
                if (noteHit[idx] || noteMissed[idx]) continue;

                Int128 diff = (Int128)judgedTicks - notes[idx].StartTicks;
                if (diff < -(Int128)windows.Miss) break;
                if (diff <= windows.Miss && !choice.Offer(idx, notes[idx].StartTicks)) break;
            }
            int targetIndex = choice.Note;

            if (targetIndex < 0)
            {
                int resumed = rhythmJudge is { } rules ? ResumeBrokenHold(rules, judgedTicks, key) : -1;
                return resumed >= 0
                    ? new TickJudgePressOutcome(TickJudgePressStatus.ResumedHold, resumed, HitResult.None, 0L)
                    : new TickJudgePressOutcome(TickJudgePressStatus.NoTarget, -1, HitResult.None, 0L);
            }

            noteHit[targetIndex] = true;
            long targetError = judgedTicks - notes[targetIndex].StartTicks;
            var result = windows.JudgeAbsoluteError(Math.Abs(targetError));
            if (notes[targetIndex].IsHold)
            {
                noteHolding[targetIndex] = true;
                InsertActiveHoldSorted(targetIndex);
            }
            RecordJudgment(TickJudgeJudgmentKind.NoteHit, result, targetError, judgedTicks, targetIndex);
            if (result != HitResult.Miss) RememberHit(targetIndex, notes[targetIndex].StartTicks, judgedTicks);
            return new TickJudgePressOutcome(TickJudgePressStatus.Hit, targetIndex, result, targetError);
        }

        /// <summary>Processes a key release with separate press-clock expiration tick and release-clock judged tick.</summary>
        public IReadOnlyList<TickJudgeReleaseOutcome> ProcessRelease(
            long judgedPressTicks,
            long judgedReleaseTicks,
            byte key,
            bool isPaused = false,
            long pausedAtJudgedTicks = 0)
        {
            AdvanceTo(judgedPressTicks);

            if (!keyDown[key]) return Array.Empty<TickJudgeReleaseOutcome>();
            keyDown[key] = false;

            if (activeHeldNotes.Count == 0) return Array.Empty<TickJudgeReleaseOutcome>();

            List<TickJudgeReleaseOutcome>? outcomes = null;
            for (int i = 0; i < activeHeldNotes.Count; )
            {
                int idx = activeHeldNotes[i];
                if (notes[idx].Key != key)
                {
                    i++;
                    continue;
                }

                activeHeldNotes.RemoveAt(i);
                noteHolding[idx] = false;
                outcomes ??= new List<TickJudgeReleaseOutcome>(1);

                if (isPaused)
                {
                    suspendedHolds.Add(new SuspendedHold(idx, pausedAtJudgedTicks));
                    outcomes.Add(new TickJudgeReleaseOutcome(idx, Suspended: true, ReleasedWithMiss: false, pausedAtJudgedTicks));
                }
                else if (rhythmJudge is { } rules)
                {
                    outcomes.Add(ReleaseRhythmJudgeHold(rules, idx, judgedReleaseTicks));
                }
                else if (OfficialRtMode)
                {
                    outcomes.Add(ReleaseOfficialRtHold(idx, judgedReleaseTicks));
                }
                else
                {
                    long holdMissWindow = (releaseWindows ?? windows).Miss;
                    bool missed = (Int128)judgedReleaseTicks < (Int128)notes[idx].EndTicks - holdMissWindow;
                    outcomes.Add(new TickJudgeReleaseOutcome(idx, Suspended: false, missed, judgedReleaseTicks));
                    if (missed)
                        RecordJudgment(TickJudgeJudgmentKind.HoldEarlyRelease, HitResult.Miss, holdMissWindow, judgedReleaseTicks, idx);
                }
            }

            return (IReadOnlyList<TickJudgeReleaseOutcome>?)outcomes ?? Array.Empty<TickJudgeReleaseOutcome>();
        }

        /// <summary>Processes a key release when the press and release judged ticks coincide.</summary>
        public IReadOnlyList<TickJudgeReleaseOutcome> ProcessRelease(
            long judgedReleaseTicks,
            byte key,
            bool isPaused = false,
            long pausedAtJudgedTicks = 0) =>
            ProcessRelease(judgedReleaseTicks, judgedReleaseTicks, key, isPaused, pausedAtJudgedTicks);

        /// <summary>Processes a typed Unicode scalar at <paramref name="judgedTicks"/>, expiring overdue objects first.</summary>
        public TickJudgeTypingCharOutcome ProcessTypingChar(long judgedTicks, int codepoint)
        {
            AdvanceTo(judgedTicks);

            int idx = ActiveTypingSectionIndexAt(judgedTicks);
            if (idx < 0)
                return new TickJudgeTypingCharOutcome(false, -1, TypingKeyResult.Ignored, judgedTicks);

            ref var sec = ref typingSections[idx];
            if (IsControlCodepoint(codepoint) || sec.HasWrong)
                return new TickJudgeTypingCharOutcome(true, idx, TypingKeyResult.Ignored, judgedTicks);

            if (codepoint == sec.Text[sec.Correct])
            {
                sec.Correct++;
                if (sec.Correct == sec.Text.Length)
                {
                    sec.IsJudged = true;
                    sec.JudgedAtTicks = judgedTicks;
                    RecordJudgment(
                        TickJudgeJudgmentKind.TypingComplete,
                        OfficialRtMode ? HitResult.Perfect : HitResult.Marvelous,
                        0L,
                        judgedTicks,
                        idx);
                    return new TickJudgeTypingCharOutcome(true, idx, TypingKeyResult.Completed, judgedTicks);
                }
                return new TickJudgeTypingCharOutcome(true, idx, TypingKeyResult.Correct, judgedTicks);
            }

            if (sec.Correct > 0)
            {
                sec.HasWrong = true;
                return new TickJudgeTypingCharOutcome(true, idx, TypingKeyResult.Wrong, judgedTicks);
            }

            return new TickJudgeTypingCharOutcome(true, idx, TypingKeyResult.Ignored, judgedTicks);
        }

        /// <summary>Processes a Backspace/Delete at <paramref name="judgedTicks"/>, expiring overdue objects first.</summary>
        public TickJudgeTypingBackspaceOutcome ProcessTypingBackspace(long judgedTicks)
        {
            AdvanceTo(judgedTicks);

            int idx = ActiveTypingSectionIndexAt(judgedTicks);
            if (idx < 0)
                return new TickJudgeTypingBackspaceOutcome(false, -1, false);

            ref var sec = ref typingSections[idx];
            if (sec.HasWrong)
            {
                sec.HasWrong = false;
                return new TickJudgeTypingBackspaceOutcome(true, idx, true);
            }
            if (sec.Correct > 0)
            {
                sec.Correct--;
                return new TickJudgeTypingBackspaceOutcome(true, idx, true);
            }
            return new TickJudgeTypingBackspaceOutcome(true, idx, false);
        }

        /// <summary>Processes a free-typing toggle at <paramref name="judgedTicks"/>; returns whether the open state changed.</summary>
        public bool ProcessFreeTypingToggle(long judgedTicks)
        {
            AdvanceTo(judgedTicks);

            if (freeTypingOpen)
            {
                freeTypingOpen = false;
                return true;
            }

            if (!CanOpenFreeTyping(judgedTicks)) return false;
            freeTypingOpen = true;
            return true;
        }

        /// <summary>
        /// Re-judges a complete replay under OpenRT ruleset 0, version 1 using exact integer tick judging
        /// and continuous millisecond accuracy (steps 1 through 6 of <c>docs/formats/ortr.md</c>), or under Rhythm Judge when
        /// <paramref name="rhythmJudge"/> is given. <paramref name="onJudgment"/> is told each judgment as it is made.
        /// </summary>
        public static TickJudgeSummary Rejudge(
            IReadOnlyList<TickJudgeNote> notes,
            IReadOnlyList<TickJudgeTypingSection> typingSections,
            TickJudgeWindows windows,
            int ratePermille,
            int audioOffsetMs,
            int releaseOffsetMs,
            IReadOnlyList<TickJudgeKeyEvent> keyEvents,
            IReadOnlyList<TickJudgeTypingEvent>? typingEvents = null,
            RhythmJudgeTickRules? rhythmJudge = null,
            Action<TickJudgeJudgment>? onJudgment = null,
            TickJudgeWindows? releaseWindows = null)
        {
            ArgumentNullException.ThrowIfNull(notes);
            ArgumentNullException.ThrowIfNull(typingSections);
            ArgumentNullException.ThrowIfNull(keyEvents);

            windows.Validate();
            releaseWindows?.Validate();
            long pressOffset = InputTiming.PressOffsetTicks(audioOffsetMs, ratePermille);
            long releaseOffsetTotal = InputTiming.ReleaseOffsetTotalTicks(audioOffsetMs, releaseOffsetMs, ratePermille);

            var judge = new TickJudge(notes, typingSections, windows, ratePermille, onJudgment)
            {
                ReleaseWindows = releaseWindows,
                RhythmJudge = rhythmJudge,
                OfficialRtMode = rhythmJudge == null && OfficialRtRules.IsOfficialRtWindows(windows),
                ReleaseOffsetTicks = checked(releaseOffsetTotal - pressOffset)
            };

            int ti = 0;
            int ki = 0;
            int tCount = typingEvents?.Count ?? 0;
            int kCount = keyEvents.Count;

            while (ti < tCount || ki < kCount)
            {
                bool takeTyping = ti < tCount && (ki >= kCount || typingEvents![ti].RawTicks <= keyEvents[ki].RawTicks);
                if (takeTyping)
                {
                    var te = typingEvents![ti++];
                    long s = InputTiming.JudgedPressTicks(te.RawTicks, pressOffset);
                    switch (te.Kind)
                    {
                        case TypingKindChar:
                            judge.ProcessTypingChar(s, te.Codepoint);
                            break;
                        case TypingKindBackspace:
                            judge.ProcessTypingBackspace(s);
                            break;
                        case TypingKindFreeToggle:
                            judge.ProcessFreeTypingToggle(s);
                            break;
                        default:
                            throw new ArgumentOutOfRangeException(
                                nameof(typingEvents),
                                te.Kind,
                                $"ERR_TICK_JUDGE_INVALID_TYPING_KIND: unknown typing event kind {te.Kind}.");
                    }
                }
                else
                {
                    var ke = keyEvents[ki++];
                    long s = InputTiming.JudgedPressTicks(ke.RawTicks, pressOffset);
                    if (ke.IsRelease)
                    {
                        long releaseJudged = InputTiming.JudgedReleaseTicks(ke.RawTicks, releaseOffsetTotal);
                        judge.ProcessRelease(s, releaseJudged, ke.Key, ke.IsPaused, ke.PausedAtJudgedTicks);
                    }
                    else
                    {
                        judge.ProcessPress(s, ke.Key);
                    }
                }
            }

            judge.DrainRemaining();
            return judge.GetSummary();
        }

        /// <summary>Base score points for one judgment tier before combo bonus.</summary>
        public static long BaseScoreOf(HitResult result) => result switch
        {
            HitResult.Marvelous => 320L,
            HitResult.Perfect => 300L,
            HitResult.Great => 200L,
            HitResult.Good => 100L,
            HitResult.Bad => 50L,
            _ => 0L
        };

        /// <summary>
        /// Exact integer score increment for a non-miss judgment at <paramref name="newCombo"/>:
        /// <c>base + floor(base * (newCombo - 1) / 20)</c>.
        /// </summary>
        public static long ScoreDelta(HitResult result, long newCombo)
        {
            long baseScore = BaseScoreOf(result);
            if (baseScore == 0L || newCombo <= 0L) return 0L;
            return checked(baseScore + checked(baseScore * (newCombo - 1L)) / 20L);
        }

        /// <summary>
        /// What a Rhythm Judge typing section is worth, in the shares its fixed points have under ruleset 0: everything when typed in
        /// full, half for Good, nothing for Bad or a miss.
        /// </summary>
        public static long RhythmJudgeTypingPoints(HitResult result) => result switch
        {
            HitResult.Marvelous => RhythmJudgeRules.FullPoints,
            HitResult.Good => RhythmJudgeRules.FullPoints / 2,
            _ => 0L
        };

        /// <summary>
        /// What one Rhythm Judge result is worth, from <see cref="RhythmJudgeRules.FullPoints"/> down to 0: a typing section by its
        /// judgment, a press or a release by its error on the curve, and a miss nothing.
        /// </summary>
        public static long RhythmJudgePointsOf(
            HitResult result,
            long errorTicks,
            int level,
            int ratePermille,
            bool isRelease,
            bool isTyping = false,
            bool afterBreak = false)
        {
            if (result is HitResult.Miss or HitResult.None) return 0L;
            if (isTyping) return RhythmJudgeTypingPoints(result);
            if (!isRelease) return RhythmJudgeRules.PressPoints(errorTicks, level, ratePermille);
            return afterBreak
                ? RhythmJudgeRules.ReleasePointsAfterBreak(errorTicks, level, ratePermille)
                : RhythmJudgeRules.ReleasePoints(errorTicks, level, ratePermille);
        }

        /// <summary>
        /// Count-only tier accuracy fallback for ruleset 1 imports in hundred-thousandths of a percent (<c>10_000_000</c> = 100%):
        /// <c>floor((200_000 * points + 3 * total) / (6 * total))</c>, or <c>10_000_000</c> when <c>total == 0</c>.
        /// </summary>
        public static long ComputeTierAccuracyE5(long marvelous, long perfect, long great, long good, long bad, long miss)
        {
            Int128 total = (Int128)marvelous + perfect + great + good + bad + miss;
            if (total <= 0) return 10_000_000L;
            Int128 points = (Int128)300 * ((Int128)marvelous + perfect)
                + (Int128)200 * great
                + (Int128)100 * good
                + (Int128)50 * bad;
            Int128 numerator = (Int128)200_000 * points + (Int128)3 * total;
            Int128 denominator = (Int128)6 * total;
            return (long)(numerator / denominator);
        }

        /// <summary>
        /// Prepares typing sections per step 3 of <c>docs/formats/ortr.md</c>: strips non-printable-ASCII characters,
        /// drops empty texts, orders stably by start tick, clamps each deadline to the next start, and keeps sections with
        /// <c>deadline &gt; start</c>.
        /// </summary>
        public static IReadOnlyList<TickJudgePreparedTypingSection> PrepareTypingSections(IReadOnlyList<TickJudgeTypingSection> rawSections)
        {
            ArgumentNullException.ThrowIfNull(rawSections);
            var filtered = new List<(int SourceIndex, long StartTicks, long EndTicks, string Text)>(rawSections.Count);
            for (int i = 0; i < rawSections.Count; i++)
            {
                string text = TypingText.Prepare(rawSections[i].Text);
                if (text.Length > 0)
                    filtered.Add((i, rawSections[i].StartTicks, rawSections[i].EndTicks, text));
            }

            filtered.Sort((a, b) =>
            {
                int cmp = a.StartTicks.CompareTo(b.StartTicks);
                return cmp != 0 ? cmp : a.SourceIndex.CompareTo(b.SourceIndex);
            });

            var kept = new List<TickJudgePreparedTypingSection>(filtered.Count);
            for (int i = 0; i < filtered.Count; i++)
            {
                var item = filtered[i];
                long deadline = i + 1 < filtered.Count
                    ? Math.Min(item.EndTicks, filtered[i + 1].StartTicks)
                    : item.EndTicks;
                if (deadline > item.StartTicks)
                    kept.Add(new TickJudgePreparedTypingSection(item.SourceIndex, item.StartTicks, item.EndTicks, deadline, item.Text));
            }
            return kept;
        }

        private void RecordJudgment(TickJudgeJudgmentKind kind, HitResult result, long errorTicks, long judgedAtTicks, int targetIndex)
        {
            bool officialRt = OfficialRtMode;
            if (officialRt)
                result = OfficialRtRules.NormalizeResult(result);

            long comboBefore = combo;
            switch (result)
            {
                case HitResult.Marvelous:
                    countMarvelous++;
                    combo++;
                    score = checked(score + ScoreDelta(HitResult.Marvelous, combo));
                    break;
                case HitResult.Perfect:
                    countPerfect++;
                    combo++;
                    score = checked(score + (officialRt
                        ? OfficialRtRules.ScoreDelta(HitResult.Perfect, comboBefore)
                        : ScoreDelta(HitResult.Perfect, combo)));
                    break;
                case HitResult.Great:
                    countGreat++;
                    combo++;
                    score = checked(score + ScoreDelta(HitResult.Great, combo));
                    break;
                case HitResult.Good:
                    countGood++;
                    combo++;
                    score = checked(score + (officialRt
                        ? OfficialRtRules.ScoreDelta(HitResult.Good, comboBefore)
                        : ScoreDelta(HitResult.Good, combo)));
                    break;
                case HitResult.Bad:
                    countBad++;
                    combo++;
                    score = checked(score + (officialRt
                        ? OfficialRtRules.ScoreDelta(HitResult.Bad, comboBefore)
                        : ScoreDelta(HitResult.Bad, combo)));
                    break;
                case HitResult.Miss:
                    countMiss++;
                    combo = 0;
                    break;
            }

            long points = 0L;
            if (result != HitResult.None)
            {
                judgedCount++;
                if (rhythmJudge is { } rules)
                {
                    bool isRelease = kind == TickJudgeJudgmentKind.HoldRelease;
                    points = RhythmJudgePointsOf(
                        result,
                        errorTicks,
                        rules.Level,
                        ratePermille,
                        isRelease,
                        isTyping: kind is TickJudgeJudgmentKind.TypingComplete or TickJudgeJudgmentKind.TypingTimeout,
                        afterBreak: isRelease && holdBroken[targetIndex]);
                    rhythmJudgePoints += points;
                }
                else if (officialRt)
                {
                    // Official RT uses discrete tier weights computed directly from judgment counts.
                }
                else if (result == HitResult.Miss)
                {
                    earnedPoints += TimingAccuracy.MissPoints;
                }
                else if (kind is TickJudgeJudgmentKind.TypingComplete or TickJudgeJudgmentKind.TypingTimeout)
                {
                    earnedPoints += TimingAccuracy.TypingPoints(result);
                }
                else
                {
                    double timingScale = TimingAccuracy.ScaleOf(windows, ratePermille);
                    earnedPoints += TimingAccuracy.HitPointsFromTicks(errorTicks, ratePermille, timingScale);
                }
            }

            if (combo > maxCombo) maxCombo = combo;
            onJudgment?.Invoke(new TickJudgeJudgment(kind, result, errorTicks, judgedAtTicks, targetIndex, points));
        }

        private void InsertActiveHoldSorted(int noteIndex)
        {
            int pos = activeHeldNotes.BinarySearch(noteIndex, byPlace);
            if (pos < 0) activeHeldNotes.Insert(~pos, noteIndex);
        }

        private static int[] BuildNoteOrderByStart(TickJudgeNote[] notes, int[] places)
        {
            var order = new int[notes.Length];
            for (int i = 0; i < notes.Length; i++) order[i] = i;
            Array.Sort(order, (a, b) =>
            {
                int cmp = notes[a].StartTicks.CompareTo(notes[b].StartTicks);
                return cmp != 0 ? cmp : places[a].CompareTo(places[b]);
            });
            return order;
        }

        private static int[][] BuildNotesByKey(TickJudgeNote[] notes, int[] orderByStart)
        {
            var counts = new int[256];
            for (int i = 0; i < notes.Length; i++) counts[notes[i].Key]++;

            var result = new int[256][];
            for (int k = 0; k < 256; k++)
                result[k] = counts[k] == 0 ? Array.Empty<int>() : new int[counts[k]];

            var writePos = new int[256];
            for (int i = 0; i < orderByStart.Length; i++)
            {
                int idx = orderByStart[i];
                byte key = notes[idx].Key;
                result[key][writePos[key]++] = idx;
            }
            return result;
        }

        private static long[] BuildNextStarts(TickJudgeNote[] notes, int[][] notesByKey)
        {
            var next = new long[notes.Length];
            foreach (int[] keyNotes in notesByKey)
            {
                for (int i = 0; i < keyNotes.Length; i++)
                    next[keyNotes[i]] = i + 1 < keyNotes.Length ? notes[keyNotes[i + 1]].StartTicks : long.MaxValue;
            }
            return next;
        }

        private static bool IsControlCodepoint(int codepoint) =>
            (codepoint >= 0x0000 && codepoint <= 0x001F) || (codepoint >= 0x007F && codepoint <= 0x009F);

        private static long ClampInt128ToLong(Int128 value)
        {
            if (value > long.MaxValue) return long.MaxValue;
            if (value < long.MinValue) return long.MinValue;
            return (long)value;
        }
    }
}
