using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;
using OpenRT.Timing;

namespace OpenRT.Gameplay.Scoring
{
    public enum HitResult
    {
        None,
        Miss,
        Bad,
        Good,
        Great,
        Perfect,
        Marvelous
    }

    public class JudgmentEvent
    {
        public HitResult Result { get; set; }
        public double TimeOffset { get; set; } // Milliseconds error (- = early, + = late)
        public long? ExactErrorTicks { get; set; }
        public double Time { get; set; }
        public string Key { get; set; } = "";
        public object? Note { get; set; }

        /// <summary>Whether this judges the release of a hold, which only Rhythm Judge does.</summary>
        public bool IsRelease { get; set; }

        /// <summary>
        /// Whether this judges a typing section (<see cref="Note"/> is the section). It is a fixed result with no timing offset,
        /// so it is no timing error: hit error lists and the UR bar leave its offset out.
        /// </summary>
        public bool IsTyping => Note is TypingSection;

        /// <summary>Whether <see cref="TimeOffset"/> is a real press offset: the judgment is a hit (not a miss) of a note, not of a typing section or a release.</summary>
        public bool HasPressOffset => Result != HitResult.Miss && Result != HitResult.None && !IsTyping && !IsRelease;
    }

    public class ScoreProcessor
    {
        private double earnedPoints;
        private long judgedCount;

        // A play judged by Rhythm Judge keeps whole points instead, and stays a Rhythm Judge play until the next Reset.
        private long rhythmJudgePoints;
        private bool rhythmJudgeScored;
        private bool officialRtScored;

        public long Score { get; private set; }
        public int Combo { get; private set; }
        public int MaxCombo { get; private set; }
        public double Accuracy { get; private set; } = 100.0;

        /// <summary>Exact integer accuracy in hundred-thousandths of a percent (10,000,000 = 100%).</summary>
        public long AccuracyE5
        {
            get
            {
                // Read once: another thread can load a chart, which starts the count again.
                long judged = judgedCount;
                if (rhythmJudgeScored && judged > 0)
                    return rhythmJudgePoints / judged;
                if (officialRtScored)
                    return OfficialRtRules.ComputeAccuracyE5(CountPerfect, CountGood, CountBad, CountMiss);
                return TimingAccuracy.AccuracyE5FromPoints(earnedPoints, judged);
            }
        }

        public int CountMarvelous { get; private set; }
        public int CountPerfect { get; private set; }
        public int CountGreat { get; private set; }
        public int CountGood { get; private set; }
        public int CountBad { get; private set; }
        public int CountMiss { get; private set; }

        /// <summary>The overall difficulty (the chart's, or the OD override's), which sets the windows while <see cref="JudgeLevel"/> is null.</summary>
        public double OverallDifficulty { get; set; } = 5.0;

        /// <summary>
        /// The playback rate. The window tables are in real milliseconds; notes, offsets and the Window properties are in chart
        /// time, which runs this many times faster, so each Window property is its table value times this rate.
        /// </summary>
        public double SpeedMultiplier { get; set; } = 1.0;

        private int? judgeLevel;
        private int? rhythmJudgeLevel;
        private int? replayRhythmJudgeLevel;
        private TickJudgeWindows? replayWindowsOverride;
        private TickJudgeWindows? replayReleaseWindowsOverride;
        private int? replayRatePermilleOverride;

        /// <summary>The highest overall difficulty a chart has; its windows stop tightening there.</summary>
        public const double ChartMaxOverallDifficulty = 10.0;

        /// <summary>
        /// The highest overall difficulty <see cref="OverallDifficulty"/> is taken at: a chart's own limit, or higher while the player
        /// chose the OD (the OD override).
        /// </summary>
        public double MaxOverallDifficulty { get; set; } = ChartMaxOverallDifficulty;

        /// <summary>
        /// A judge level (<see cref="JudgeLevels.Min"/> to <see cref="JudgeLevels.Max"/>; other values are clamped) whose fixed
        /// window table replaces the overall difficulty, or null for the overall difficulty's windows. A press is never
        /// judged a miss at a judge level: the Miss window is the Bad window.
        /// </summary>
        public int? JudgeLevel
        {
            get => judgeLevel;
            set => judgeLevel = value is int level ? JudgeLevels.Clamp(level) : null;
        }

        /// <summary>
        /// A Rhythm Judge level (<see cref="RhythmJudgeRules.MinLevel"/> to <see cref="RhythmJudgeRules.MaxLevel"/>; other values are clamped)
        /// that judges the play by Rhythm Judge, or null for the rules above. It takes the place of <see cref="JudgeLevel"/> and the
        /// overall difficulty.
        /// </summary>
        public int? RhythmJudgeLevel
        {
            get => rhythmJudgeLevel;
            set => rhythmJudgeLevel = value is int level ? Math.Clamp(level, RhythmJudgeRules.MinLevel, RhythmJudgeRules.MaxLevel) : null;
        }

        /// <summary>The Rhythm Judge level that judges now: the replay's while a replay override is active, else <see cref="RhythmJudgeLevel"/>.</summary>
        public int? ActiveRhythmJudgeLevel => HasReplayOverride ? replayRhythmJudgeLevel : rhythmJudgeLevel;

        /// <summary>What <see cref="TickJudge"/> needs to judge by Rhythm Judge, or null when the play is not judged by it.</summary>
        public RhythmJudgeTickRules? RhythmJudgeTickRules => ActiveRhythmJudgeLevel is int level
            ? new RhythmJudgeTickRules(level, replayReleaseWindowsOverride ?? RhythmJudgeRules.ReleaseWindows(level, RatePermille))
            : null;

        /// <summary>Whether Official Rhythm Typer 4-tier OD rules judge plays when neither Rhythm Judge nor a judge level is active.</summary>
        public bool OfficialRtMode { get; set; }

        /// <summary>Whether playback speed scales hit windows under Official RT rules (true by default, matching Rhythm Typer).</summary>
        public bool SpeedScalesOd { get; set; } = true;

        /// <summary>Whether the active play or replay is judged under Official Rhythm Typer rules.</summary>
        public bool ActiveOfficialRtMode => HasReplayOverride
            ? (replayRhythmJudgeLevel == null && OfficialRtRules.IsOfficialRtWindows(replayWindowsOverride!.Value))
            : (OfficialRtMode && RhythmJudgeLevel == null && JudgeLevel == null);

        /// <summary>Hold release windows override active during replay playback, or null when none is set.</summary>
        public TickJudgeWindows? ReplayReleaseWindowsOverride => replayReleaseWindowsOverride;

        /// <summary>Whether non-mutating replay window and playback-rate overrides are active.</summary>
        public bool HasReplayOverride => replayWindowsOverride.HasValue;

        /// <summary>
        /// Active playback rate in integer permille (<c>1000</c> = 1.0x): returns the exact replay override while active,
        /// otherwise converts <see cref="SpeedMultiplier"/> via <see cref="InputTiming.RateToPermille"/>.
        /// </summary>
        public int RatePermille => replayRatePermilleOverride ?? InputTiming.RateToPermille(SpeedMultiplier);

        /// <summary>
        /// Overrides active hit windows and playback rate for replay playback without mutating
        /// <see cref="JudgeLevel"/>, <see cref="OverallDifficulty"/>, <see cref="MaxOverallDifficulty"/>, or <see cref="SpeedMultiplier"/>.
        /// A Rhythm Judge replay also gives its <paramref name="rhythmJudgeLevel"/>; any other replay is not judged by Rhythm Judge, whatever
        /// <see cref="RhythmJudgeLevel"/> says.
        /// </summary>
        public void SetReplayOverride(TickJudgeWindows windows, int ratePermille, int? rhythmJudgeLevel = null, TickJudgeWindows? releaseWindows = null)
        {
            windows.Validate();
            releaseWindows?.Validate();
            if (ratePermille <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(ratePermille),
                    ratePermille,
                    "ERR_SCORE_PROCESSOR_INVALID_RATE: ratePermille must be greater than 0.");
            }

            if (rhythmJudgeLevel is int level && !RhythmJudgeRules.IsValidLevel(level))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(rhythmJudgeLevel),
                    level,
                    "ERR_SCORE_PROCESSOR_INVALID_LEVEL: the Rhythm Judge level is out of range.");
            }

            replayWindowsOverride = windows;
            replayReleaseWindowsOverride = releaseWindows;
            replayRatePermilleOverride = ratePermille;
            replayRhythmJudgeLevel = rhythmJudgeLevel;
        }

        /// <summary>Clears any active replay window and playback-rate overrides.</summary>
        public void ClearReplayOverride()
        {
            replayWindowsOverride = null;
            replayReleaseWindowsOverride = null;
            replayRatePermilleOverride = null;
            replayRhythmJudgeLevel = null;
        }

        public readonly List<JudgmentEvent> Judgments = new();

        // One list of listeners for each GameMode, by its value.
        private readonly Action<JudgmentEvent>?[] listeners = new Action<JudgmentEvent>?[Enum.GetValues<GameMode>().Length];

        /// <summary>
        /// Announces every judgment of the plays of <paramref name="mode"/> to <paramref name="listener"/>. The modes share this
        /// score processor and their playfields listen for as long as the game runs, so a listener names its mode here and hears
        /// nothing of the other's plays.
        /// </summary>
        public void Listen(GameMode mode, Action<JudgmentEvent> listener) => listeners[(int)mode] += listener;

        /// <summary>
        /// The overall difficulty path's dynamic hit windows (OD 0 -> OD 5 -> OD 10), used when no judge level is set:
        /// Marvelous: 22.4ms -> 19.4ms -> 13.9ms
        /// Perfect:   64.0ms -> 49.0ms -> 34.0ms
        /// Great:     97.0ms -> 82.0ms -> 67.0ms
        /// Good:      127.0ms -> 112.0ms -> 97.0ms
        /// Bad:       151.0ms -> 136.0ms -> 121.0ms
        /// Miss:      188.0ms -> 173.0ms -> 158.0ms
        /// <para>
        /// A chart's own OD stops at <see cref="ChartMaxOverallDifficulty"/>, as in the original game. A caller that lets a player
        /// choose the OD (the OD override) passes a higher <paramref name="maxOd"/>, and the windows keep tightening along the 5 to 10
        /// segment up to it. The line is continuous at 10 because it is the same line.
        /// </para>
        /// </summary>
        public static double CalculateDifficultyRange(double od, double easy, double mid, double hard, double maxOd = ChartMaxOverallDifficulty)
        {
            od = Math.Clamp(od, 0.0, maxOd);
            if (od > 5.0)
                return mid + (hard - mid) * ((od - 5.0) / 5.0);
            if (od < 5.0)
                return easy + (mid - easy) * (od / 5.0);
            return mid;
        }

        private double RangeAtOd(double easy, double mid, double hard) => CalculateDifficultyRange(OverallDifficulty, easy, mid, hard, MaxOverallDifficulty);

        // The windows that are exact in ticks: a replay's, a Rhythm Judge level's, or Official RT's OD windows.
        private TickJudgeWindows? ExactWindows => replayWindowsOverride
            ?? (rhythmJudgeLevel is int level ? RhythmJudgeRules.PressWindows(level, RatePermille)
                : ActiveOfficialRtMode ? OfficialRtRules.PressWindows(OverallDifficulty, RatePermille, SpeedScalesOd) : null);

        // The windows below are in chart time: real milliseconds times the playback rate, or the exact tick windows
        // converted to milliseconds.
        public double WindowMarvelous => ExactWindows is { } w ? InputTiming.TicksToMilliseconds(w.Marvelous)
            : JudgeLevel is int level ? JudgeLevels.WindowsOf(level).Marvelous * SpeedMultiplier
            : Math.Floor(RangeAtOd(22.4, 19.4, 13.9) * SpeedMultiplier) + 0.5;
        public double WindowPerfect => ExactWindows is { } w ? InputTiming.TicksToMilliseconds(w.Perfect)
            : JudgeLevel is int level ? JudgeLevels.WindowsOf(level).Perfect * SpeedMultiplier
            : Math.Floor(RangeAtOd(64.0, 49.0, 34.0) * SpeedMultiplier) + 0.5;
        public double WindowGreat => ExactWindows is { } w ? InputTiming.TicksToMilliseconds(w.Great)
            : JudgeLevel is int level ? JudgeLevels.WindowsOf(level).Great * SpeedMultiplier
            : Math.Floor(RangeAtOd(97.0, 82.0, 67.0) * SpeedMultiplier) + 0.5;
        public double WindowGood => ExactWindows is { } w ? InputTiming.TicksToMilliseconds(w.Good)
            : JudgeLevel is int level ? JudgeLevels.WindowsOf(level).Good * SpeedMultiplier
            : Math.Floor(RangeAtOd(127.0, 112.0, 97.0) * SpeedMultiplier) + 0.5;
        public double WindowBad => ExactWindows is { } w ? InputTiming.TicksToMilliseconds(w.Bad)
            : JudgeLevel is int level ? JudgeLevels.WindowsOf(level).Bad * SpeedMultiplier
            : Math.Floor(RangeAtOd(151.0, 136.0, 121.0) * SpeedMultiplier) + 0.5;

        /// <summary>
        /// Where a note that was not pressed counts as missed, and the farthest a press can be and still take the note. At a
        /// judge level it is the Bad window, so no press that takes a note is judged a miss. It is also how early a hold may be
        /// released before it counts as a miss.
        /// </summary>
        public double WindowMiss => ExactWindows is { } w ? InputTiming.TicksToMilliseconds(w.Miss)
            : JudgeLevel is not null ? WindowBad
            : Math.Floor(RangeAtOd(188.0, 173.0, 158.0) * SpeedMultiplier) + 0.5;

        /// <summary>
        /// The active hit windows in whole 100 ns ticks for <see cref="TickJudge"/>, returning a replay override or a Rhythm Judge
        /// level's ticks verbatim: a trip through milliseconds could lose a tick.
        /// </summary>
        public TickJudgeWindows TickWindows => ExactWindows ?? TickJudgeWindows.FromScoreProcessor(this);

        /// <summary>Judges a signed press error in 100 ns ticks against <see cref="TickWindows"/>.</summary>
        public HitResult JudgeOffsetTicks(long offsetTicks) => TickWindows.JudgeOffset(offsetTicks);

        public HitResult JudgeOffset(double offsetMs)
        {
            if (!double.IsFinite(offsetMs)) return HitResult.Miss;
            return JudgeOffsetTicks(InputTiming.MillisecondsToTicks(offsetMs));
        }

        /// <summary>Takes one result into the score, combo and accuracy, and announces it.</summary>
        /// <param name="isRelease">The result is for the release of a hold (Rhythm Judge).</param>
        /// <param name="points">
        /// Under Rhythm Judge, what the judge found the result to be worth; null works it out from the offset, which cannot know of a
        /// broken hold. Ignored by all other rules.
        /// </param>
        /// <param name="mode">The mode of the play, whose listeners alone hear of the result (<see cref="Listen"/>).</param>
        public void ApplyJudgment(
            HitResult result,
            double offsetMs,
            double time,
            string key,
            object? note = null,
            long? exactErrorTicks = null,
            bool isRelease = false,
            long? points = null,
            GameMode mode = GameMode.Typing)
        {
            bool officialRt = ActiveOfficialRtMode;
            if (officialRt)
                result = OfficialRtRules.NormalizeResult(result);

            var evt = new JudgmentEvent
            {
                Result = result,
                TimeOffset = offsetMs,
                ExactErrorTicks = exactErrorTicks,
                Time = time,
                Key = key,
                Note = note,
                IsRelease = isRelease
            };
            Judgments.Add(evt);

            long comboBefore = Combo;
            switch (result)
            {
                case HitResult.Marvelous:
                    CountMarvelous++;
                    Combo++;
                    Score = checked(Score + TickJudge.ScoreDelta(HitResult.Marvelous, Combo));
                    break;
                case HitResult.Perfect:
                    CountPerfect++;
                    Combo++;
                    Score = checked(Score + (officialRt
                        ? OfficialRtRules.ScoreDelta(HitResult.Perfect, comboBefore)
                        : TickJudge.ScoreDelta(HitResult.Perfect, Combo)));
                    break;
                case HitResult.Great:
                    CountGreat++;
                    Combo++;
                    Score = checked(Score + TickJudge.ScoreDelta(HitResult.Great, Combo));
                    break;
                case HitResult.Good:
                    CountGood++;
                    Combo++;
                    Score = checked(Score + (officialRt
                        ? OfficialRtRules.ScoreDelta(HitResult.Good, comboBefore)
                        : TickJudge.ScoreDelta(HitResult.Good, Combo)));
                    break;
                case HitResult.Bad:
                    CountBad++;
                    Combo++;
                    Score = checked(Score + (officialRt
                        ? OfficialRtRules.ScoreDelta(HitResult.Bad, comboBefore)
                        : TickJudge.ScoreDelta(HitResult.Bad, Combo)));
                    break;
                case HitResult.Miss:
                    CountMiss++;
                    Combo = 0;
                    break;
            }

            if (Combo > MaxCombo) MaxCombo = Combo;

            if (result != HitResult.None)
            {
                judgedCount++;
                if (ActiveRhythmJudgeLevel is int level)
                {
                    rhythmJudgeScored = true;
                    rhythmJudgePoints += points ?? TickJudge.RhythmJudgePointsOf(
                        result,
                        exactErrorTicks ?? InputTiming.MillisecondsToTicks(offsetMs),
                        level,
                        RatePermille,
                        isRelease,
                        evt.IsTyping);
                }
                else if (officialRt)
                {
                    officialRtScored = true;
                }
                else if (result == HitResult.Miss)
                {
                    earnedPoints += TimingAccuracy.MissPoints;
                }
                else if (evt.IsTyping)
                {
                    earnedPoints += TimingAccuracy.TypingPoints(result);
                }
                else
                {
                    int ratePermille = RatePermille;
                    double timingScale = TimingAccuracy.ScaleOf(TickWindows, ratePermille);
                    if (exactErrorTicks is long errorTicks)
                    {
                        earnedPoints += TimingAccuracy.HitPointsFromTicks(errorTicks, ratePermille, timingScale);
                    }
                    else
                    {
                        double rate = replayRatePermilleOverride is int rp
                            ? rp / (double)InputTiming.RatePermilleScale
                            : (SpeedMultiplier > 0.0 && double.IsFinite(SpeedMultiplier) ? SpeedMultiplier : 1.0);
                        earnedPoints += TimingAccuracy.HitPoints(Math.Abs(offsetMs) / rate, timingScale);
                    }
                }
            }

            RecalculateAccuracy();
            listeners[(int)mode]?.Invoke(evt);
        }

        /// <summary>Ends the combo without a result: a Rhythm Judge hold was let go too early for the first time.</summary>
        public void BreakCombo() => Combo = 0;

        private void RecalculateAccuracy() =>
            Accuracy = (rhythmJudgeScored || officialRtScored) ? AccuracyE5 / 100_000.0 : TimingAccuracy.PercentFromPoints(earnedPoints, judgedCount);

        /// <summary>
        /// Count-only tier accuracy fallback in percent for ruleset 1 imports (100 for zero judgments): marvelous and perfect
        /// earn 300 points of a possible 300, great 200, good 100, bad 50, miss 0.
        /// </summary>
        public static double EstimateTierAccuracy(int marvelous, int perfect, int great, int good, int bad, int miss)
        {
            int totalHits = marvelous + perfect + great + good + bad + miss;
            if (totalHits == 0) return 100.0;

            double pointsEarned = marvelous * 300.0 + perfect * 300.0 + great * 200.0 + good * 100.0 + bad * 50.0;
            double totalPointsPossible = totalHits * 300.0;
            return (pointsEarned / totalPointsPossible) * 100.0;
        }

        public void Reset()
        {
            Score = 0;
            Combo = 0;
            MaxCombo = 0;
            earnedPoints = 0.0;
            judgedCount = 0L;
            rhythmJudgePoints = 0L;
            rhythmJudgeScored = false;
            officialRtScored = false;
            Accuracy = 100.0;
            CountMarvelous = 0;
            CountPerfect = 0;
            CountGreat = 0;
            CountGood = 0;
            CountBad = 0;
            CountMiss = 0;
            Judgments.Clear();
        }
    }
}
