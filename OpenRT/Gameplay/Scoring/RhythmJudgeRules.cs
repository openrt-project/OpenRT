using System;

namespace OpenRT.Gameplay.Scoring
{
    /// <summary>
    /// The numbers of Rhythm Judge, OpenRT's own timing levels: R1 (easiest) to R13 (strictest), R7 the default. Holds the hit
    /// windows for presses and releases, what one hit is worth, which note a press counts for, the limit on a release after
    /// a break and how long a dropped hold can be taken up.
    /// </summary>
    /// <remarks>
    /// Judging with these numbers gives the same result on every system and in every build, so they are written out as
    /// tables and read with whole-number arithmetic only. <c>docs/formats/ortr.md</c> says how each table is made.
    /// </remarks>
    public static class RhythmJudgeRules
    {
        public const int MinLevel = 1;
        public const int MaxLevel = 13;
        public const int DefaultLevel = 7;

        /// <summary>What a hit with no error is worth: 100 %, in hundred-thousandths of a percent.</summary>
        public const long FullPoints = TimingAccuracy.MaxAccuracyE5;

        /// <summary>
        /// How far behind the clock a live play judges what is overdue, in real milliseconds. An input stamped before a frame can
        /// still be handled after it. Every input first settles what was overdue at its own time, so this changes no result,
        /// only when a miss shows.
        /// </summary>
        public const double LateInputMs = 50.0;

        /// <summary>
        /// Where a press stops counting for the older of two open notes of its lane or key and counts for the newer one:
        /// seven tenths of the gap between them.
        /// </summary>
        public static readonly NoteSwitchPoint NoteSwitch = new(7, 10);

        // The curve is written for R7, one value every half millisecond from 0 to the edge of its Bad window.
        private const long CurveStepTicks = 5_000;

        // A release is measured on the press curve shrunk by 124.5 / 204.75, so that it ends at its own window.
        private const long ReleaseToPressNumerator = 166;
        private const long ReleaseToPressDenominator = 273;

        private const long FactorUnit = 1_000_000_000;

        // 2^((level - 7) / 6) in billionths, R1 first: how much a level stretches the distance from the note.
        private static readonly long[] CurveFactors =
        {
            500_000_000, 561_231_024, 629_960_525, 707_106_781, 793_700_526, 890_898_718,
            1_000_000_000,
            1_122_462_048, 1_259_921_050, 1_414_213_562, 1_587_401_052, 1_781_797_436, 2_000_000_000
        };

        // Half-widths at normal speed in ticks, R1 first: Marvelous, Perfect, Great, Good, Bad. A miss starts past Bad.
        private static readonly long[][] PressWindowTable =
        {
            new long[] { 310_000, 750_000, 1_410_000, 1_800_000, 1_800_000 },
            new long[] { 276_178, 668_174, 1_256_167, 1_790_706, 1_800_000 },
            new long[] { 246_047, 595_275, 1_119_117, 1_595_338, 1_800_000 },
            new long[] { 219_203, 530_330, 997_020, 1_421_284, 1_760_695 },
            new long[] { 195_287, 472_470, 888_244, 1_266_220, 1_568_601 },
            new long[] { 173_981, 420_923, 791_335, 1_128_074, 1_397_465 },
            new long[] { 155_000, 375_000, 705_000, 1_005_000, 1_245_000 },
            new long[] { 138_089, 334_087, 628_083, 895_353, 1_245_000 },
            new long[] { 123_023, 297_637, 559_558, 797_669, 1_245_000 },
            new long[] { 109_601, 265_165, 498_510, 710_642, 1_245_000 },
            new long[] { 97_643, 236_235, 444_122, 633_110, 1_245_000 },
            new long[] { 86_990, 210_461, 395_667, 564_037, 1_245_000 },
            new long[] { 77_500, 187_500, 352_500, 502_500, 1_245_000 }
        };

        private static readonly long[][] ReleaseWindowTable =
        {
            new long[] { 585_000, 1_485_000, 2_475_000, 2_700_000, 2_700_000 },
            new long[] { 521_175, 1_322_984, 2_204_974, 2_700_000, 2_700_000 },
            new long[] { 464_314, 1_178_645, 1_964_408, 2_678_739, 2_700_000 },
            new long[] { 413_657, 1_050_053, 1_750_089, 2_386_485, 2_700_000 },
            new long[] { 368_526, 935_491, 1_559_152, 2_126_116, 2_579_688 },
            new long[] { 328_320, 833_428, 1_389_046, 1_894_154, 2_298_241 },
            new long[] { 292_500, 742_500, 1_237_500, 1_687_500, 2_047_500 },
            new long[] { 260_587, 661_492, 1_102_487, 1_503_391, 2_047_500 },
            new long[] { 232_157, 589_322, 982_204, 1_339_369, 2_047_500 },
            new long[] { 206_828, 525_026, 875_044, 1_193_242, 2_047_500 },
            new long[] { 184_263, 467_745, 779_576, 1_063_058, 2_047_500 },
            new long[] { 164_160, 416_714, 694_523, 947_077, 2_047_500 },
            new long[] { 146_250, 371_250, 618_750, 843_750, 2_047_500 }
        };

        // v(x) = (erf((66 - x) / 32) - erf((66 - 124.5) / 32)) / (erf(66 / 32) - erf((66 - 124.5) / 32)), x in ms.
        private static readonly int[] Curve =
        {
            10_000_000, 9_998_698, 9_997_309, 9_995_830, 9_994_254, 9_992_577, 9_990_793, 9_988_895, 9_986_878, 9_984_735,
            9_982_460, 9_980_044, 9_977_482, 9_974_765, 9_971_886, 9_968_836, 9_965_606, 9_962_189, 9_958_574, 9_954_752,
            9_950_713, 9_946_447, 9_941_944, 9_937_192, 9_932_180, 9_926_897, 9_921_331, 9_915_469, 9_909_298, 9_902_807,
            9_895_980, 9_888_805, 9_881_267, 9_873_352, 9_865_045, 9_856_330, 9_847_194, 9_837_618, 9_827_588, 9_817_087,
            9_806_098, 9_794_605, 9_782_589, 9_770_033, 9_756_919, 9_743_230, 9_728_947, 9_714_052, 9_698_525, 9_682_348,
            9_665_502, 9_647_968, 9_629_726, 9_610_758, 9_591_044, 9_570_565, 9_549_301, 9_527_233, 9_504_342, 9_480_609,
            9_456_015, 9_430_540, 9_404_168, 9_376_878, 9_348_653, 9_319_475, 9_289_327, 9_258_192, 9_226_052, 9_192_893,
            9_158_697, 9_123_451, 9_087_139, 9_049_748, 9_011_263, 8_971_674, 8_930_967, 8_889_131, 8_846_157, 8_802_035,
            8_756_756, 8_710_313, 8_662_699, 8_613_908, 8_563_935, 8_512_778, 8_460_433, 8_406_899, 8_352_176, 8_296_265,
            8_239_167, 8_180_886, 8_121_427, 8_060_795, 7_998_998, 7_936_043, 7_871_940, 7_806_701, 7_740_337, 7_672_863,
            7_604_292, 7_534_642, 7_463_929, 7_392_173, 7_319_394, 7_245_613, 7_170_853, 7_095_138, 7_018_492, 6_940_944,
            6_862_519, 6_783_248, 6_703_160, 6_622_286, 6_540_658, 6_458_309, 6_375_274, 6_291_588, 6_207_287, 6_122_407,
            6_036_987, 5_951_065, 5_864_680, 5_777_873, 5_690_683, 5_603_152, 5_515_321, 5_427_233, 5_338_929, 5_250_453,
            5_161_846, 5_073_154, 4_984_418, 4_895_682, 4_806_989, 4_718_383, 4_629_907, 4_541_603, 4_453_515, 4_365_684,
            4_278_153, 4_190_963, 4_104_156, 4_017_771, 3_931_849, 3_846_429, 3_761_549, 3_677_248, 3_593_562, 3_510_527,
            3_428_178, 3_346_550, 3_265_676, 3_185_588, 3_106_316, 3_027_892, 2_950_343, 2_873_698, 2_797_983, 2_723_223,
            2_649_442, 2_576_662, 2_504_906, 2_434_194, 2_364_543, 2_295_973, 2_228_498, 2_162_135, 2_096_896, 2_032_793,
            1_969_838, 1_908_041, 1_847_409, 1_787_950, 1_729_669, 1_672_571, 1_616_660, 1_561_936, 1_508_403, 1_456_058,
            1_404_900, 1_354_928, 1_306_137, 1_258_523, 1_212_080, 1_166_801, 1_122_679, 1_079_704, 1_037_869, 997_162,
            957_572, 919_088, 881_697, 845_385, 810_138, 775_943, 742_783, 710_644, 679_509, 649_361,
            620_183, 591_958, 564_668, 538_295, 512_821, 488_227, 464_494, 441_603, 419_535, 398_271,
            377_792, 358_078, 339_110, 320_868, 303_334, 286_488, 270_311, 254_784, 239_889, 225_605,
            211_916, 198_803, 186_247, 174_231, 162_737, 151_749, 141_248, 131_218, 121_642, 112_505,
            103_791, 95_484, 87_569, 80_031, 72_856, 66_029, 59_537, 53_367, 47_505, 41_939,
            36_656, 31_644, 26_892, 22_389, 18_123, 14_084, 10_262, 6_647, 3_229, 0
        };

        public static bool IsValidLevel(int level) => level is >= MinLevel and <= MaxLevel;

        /// <summary>The short name of <paramref name="level"/>: "R1" to "R13".</summary>
        /// <exception cref="ArgumentOutOfRangeException">The level is not one of the thirteen.</exception>
        public static string LabelOf(int level)
        {
            RequireLevel(level);
            return "R" + level;
        }

        /// <summary>
        /// The press windows of <paramref name="level"/> in chart ticks at a playback speed of
        /// <paramref name="ratePermille"/> thousandths, rounded down to whole ticks. Miss is the same as Bad.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">The level is not one of the thirteen, or the speed is not positive.</exception>
        public static TickJudgeWindows PressWindows(int level, int ratePermille) => Windows(PressWindowTable, level, ratePermille);

        /// <summary>The release windows of a hold, on the same terms as <see cref="PressWindows"/>.</summary>
        public static TickJudgeWindows ReleaseWindows(int level, int ratePermille) => Windows(ReleaseWindowTable, level, ratePermille);

        /// <summary>
        /// What a press <paramref name="errorTicks"/> chart ticks early or late is worth, from <see cref="FullPoints"/> for
        /// no error down to 0. The press windows decide whether it is a miss; a miss is worth 0 whatever this returns.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">The level is not one of the thirteen, or the speed is not positive.</exception>
        public static long PressPoints(long errorTicks, int level, int ratePermille) =>
            Points(errorTicks, level, ratePermille, 1, 1);

        /// <summary>What a release is worth, on the same terms as <see cref="PressPoints"/>.</summary>
        public static long ReleasePoints(long errorTicks, int level, int ratePermille) =>
            Points(errorTicks, level, ratePermille, ReleaseToPressNumerator, ReleaseToPressDenominator);

        /// <summary>
        /// What a release is worth when its hold was broken, or its press missed: no more than a press at the edge of
        /// <paramref name="level"/>'s Good window at normal speed.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">The level is not one of the thirteen, or the speed is not positive.</exception>
        public static long ReleasePointsAfterBreak(long errorTicks, int level, int ratePermille)
        {
            long points = ReleasePoints(errorTicks, level, ratePermille);
            // Taken at normal speed: a Good edge rounded down at another speed would let a stricter level earn more.
            long limit = PressPoints(PressWindowTable[level - MinLevel][3], level, 1000);
            return Math.Min(points, limit);
        }

        /// <summary>
        /// The letter grade of a Rhythm Judge play, with osu!lazer's limits for osu!mania: accuracy rounded to two decimals; S
        /// from 95%, and SS instead of S when <paramref name="belowPerfect"/> is 0; A from 90%, B from 80%, C from 70%,
        /// and D below.
        /// </summary>
        /// <param name="accuracyPercent">The accuracy of the play, 0 to 100.</param>
        /// <param name="belowPerfect">How many results were Great, Good, Bad or Miss, plus the mines hit.</param>
        public static string GradeOf(double accuracyPercent, long belowPerfect)
        {
            if (!double.IsFinite(accuracyPercent)) return "D";
            double rounded = Math.Round(accuracyPercent, 2, MidpointRounding.AwayFromZero);
            if (rounded >= 95) return belowPerfect == 0 ? "SS" : "S";
            if (rounded >= 90) return "A";
            if (rounded >= 80) return "B";
            if (rounded >= 70) return "C";
            return "D";
        }

        /// <summary>
        /// Whether a press at <paramref name="pressTicks"/> takes up a dropped hold that ends at <paramref name="endTicks"/>:
        /// one up to two thirds of <paramref name="releaseBadTicks"/> after the end, inclusive, while the next note of the
        /// hold's lane or key, at <paramref name="nextStartTicks"/>, has not reached its time. That note may lie inside the
        /// hold.
        /// </summary>
        // As in osu!lazer: a note is out of reach once the next one's time has come, and a hold can be started until the
        // tail's window without the half it adds for releases, hence two thirds of the Bad release window. Both sides are
        // multiplied by three, so that nothing is rounded.
        public static bool TakesUpHold(long pressTicks, long endTicks, long nextStartTicks, long releaseBadTicks) =>
            pressTicks < nextStartTicks
            && (Int128)pressTicks * 3 <= (Int128)endTicks * 3 + (Int128)releaseBadTicks * 2;

        /// <summary>The judgment of a release after a break or a missed press: Bad at best.</summary>
        public static HitResult JudgmentAfterBreak(HitResult release) =>
            release is HitResult.Marvelous or HitResult.Perfect or HitResult.Great or HitResult.Good ? HitResult.Bad : release;

        private static TickJudgeWindows Windows(long[][] table, int level, int ratePermille)
        {
            RequireLevel(level);
            RequireRate(ratePermille);
            long[] row = table[level - MinLevel];
            long At(int tier) => row[tier] * ratePermille / 1000;
            long bad = At(4);
            return new TickJudgeWindows(At(0), At(1), At(2), At(3), bad, bad);
        }

        private static long Points(long errorTicks, int level, int ratePermille, long numerator, long denominator)
        {
            RequireLevel(level);
            RequireRate(ratePermille);

            // The distance on R7's curve, in real ticks. Rounded up, so that only no error at all is worth everything.
            Int128 top = Int128.Abs(errorTicks) * CurveFactors[level - MinLevel] * 1000 * numerator;
            Int128 bottom = (Int128)ratePermille * FactorUnit * denominator;
            Int128 distance = (top + bottom - 1) / bottom;

            Int128 step = distance / CurveStepTicks;
            if (step >= Curve.Length - 1) return 0L;

            int index = (int)step;
            long past = (long)(distance - step * CurveStepTicks);
            long drop = Curve[index] - Curve[index + 1];
            return Curve[index] - (drop * past + CurveStepTicks - 1) / CurveStepTicks;
        }

        private static void RequireLevel(int level)
        {
            if (!IsValidLevel(level))
                throw new ArgumentOutOfRangeException(nameof(level), level, $"ERR_RHYTHM_JUDGE_INVALID_LEVEL: the level must be {MinLevel}..{MaxLevel}.");
        }

        private static void RequireRate(int ratePermille)
        {
            if (ratePermille <= 0)
                throw new ArgumentOutOfRangeException(nameof(ratePermille), ratePermille, "ERR_RHYTHM_JUDGE_INVALID_RATE: ratePermille must be greater than 0.");
        }
    }
}
