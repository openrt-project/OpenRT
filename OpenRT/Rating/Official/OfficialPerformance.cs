using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRT.Beatmaps;

// A port of Rhythm Typer's official pp formula, version 10.0.0, as served by the game's formula API.
// Downloaded 2026-10-19. The structure and the constant names follow the original so a later version
// can be compared against it; do not "clean up" the arithmetic, the result must stay equal to what the
// game computes. The original embeds its own copy of the star rating computation, and the two formulas
// are versioned independently, so that copy is ported here rather than shared with OfficialStarRating.
namespace OpenRT.Rating.Official
{
    /// <summary>
    /// The judgement counts of a play, as the game's scoring keeps them. The pp formula reads
    /// <see cref="Perfect"/>, <see cref="Good"/>, <see cref="Ok"/> and <see cref="Miss"/>; the catch counts
    /// only enter the accuracy.
    /// </summary>
    public readonly record struct OfficialJudgments(int Perfect, int Good, int Ok, int Miss, int Caught = 0, int CatchMiss = 0)
    {
        /// <summary>
        /// The accuracy in percent (0 to 100) the game derives from these counts. A hit is worth 100 points:
        /// perfect earns all of them, good a third, ok a sixth and miss none. A catch is worth a third of a
        /// hit, earned only by a caught note. Returns 0 when there are no judgements.
        /// </summary>
        public double CalculateAccuracy()
        {
            double hits = (double)Perfect + Good + Ok + Miss;
            if (hits == 0 && Caught == 0 && CatchMiss == 0) return 0;

            double catchWeight = 100.0 / 3;
            double possible = 100 * hits + ((double)Caught + CatchMiss) * catchWeight;
            if (possible == 0) return 0;
            return (100 * (double)Perfect + Good * (100.0 / 3) + Ok * (100.0 / 6) + 0 * (double)Miss + Caught * catchWeight + 0 * (double)CatchMiss) / possible * 100;
        }
    }

    /// <summary>The official pp.</summary>
    public static class OfficialPerformance
    {
        // Keyboard layout used as a reference for key positions, except for space.
        private static readonly string[] KEYBOARDLAYOUT =
        {
            "1", "2", "3", "4", "5", "6", "7", "8", "9", "0",
            "q", "w", "e", "r", "t", "y", "u", "i", "o", "p",
            "a", "s", "d", "f", "g", "h", "j", "k", "l", ";",
            "z", "x", "c", "v", "b", "n", "m", ",", ".", "/",
            " ",
        };

        private static readonly Dictionary<string, int> KeyboardIndex = BuildKeyboardIndex();

        private const int SpaceIndex = 40;

        private static Dictionary<string, int> BuildKeyboardIndex()
        {
            var index = new Dictionary<string, int>(KEYBOARDLAYOUT.Length, StringComparer.Ordinal);
            for (int i = 0; i < KEYBOARDLAYOUT.Length; i++) index[KEYBOARDLAYOUT[i]] = i;
            return index;
        }

        private sealed class FormulaNote
        {
            public int KeyIndex;
            public bool IsHold;
            public double StartTime;

            // NaN when the chart gives no end time, matching the missing value the original multiplies.
            public double EndTime = double.NaN;
        }

        private sealed class FormulaTypingSection
        {
            public double StartTime;
            public double EndTime;
            public string Text = "";
        }

        /// <summary>
        /// The pp of a play on <paramref name="difficulty"/> with <paramref name="mods"/>, rounded to four
        /// decimals as the game reports it. Returns 0 when the formula yields no finite value.
        /// </summary>
        /// <param name="difficulty">A loaded difficulty with its original, unscaled notes.</param>
        /// <param name="accuracy">The play's accuracy in percent, 0 to 100.</param>
        /// <param name="judgments">The play's judgement counts.</param>
        /// <param name="mods">The active mods; only speed mods change the result.</param>
        /// <exception cref="ArgumentNullException"><c>ERR_OFFICIAL_DIFFICULTY_NULL</c>: no difficulty.</exception>
        /// <exception cref="InvalidOperationException"><c>ERR_OFFICIAL_DIFFICULTY_NOT_LOADED</c>: the notes have not been read from the archive.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><c>ERR_OFFICIAL_JUDGMENTS_INVALID</c>: a judgement count is negative.</exception>
        public static double Calculate(BeatmapDifficulty difficulty, double accuracy, OfficialJudgments judgments, OfficialMods mods) =>
            Calculate(OfficialFormulaInput.FromDifficulty(difficulty, mods), accuracy, judgments);

        /// <summary>
        /// The pp of a play with <paramref name="mods"/> at <paramref name="overallDifficulty"/> in place of the chart's own (an OD
        /// override); a speed mod transforms it as it transforms the chart's.
        /// </summary>
        /// <exception cref="ArgumentNullException"><c>ERR_OFFICIAL_DIFFICULTY_NULL</c>: no difficulty.</exception>
        /// <exception cref="InvalidOperationException"><c>ERR_OFFICIAL_DIFFICULTY_NOT_LOADED</c>: the notes have not been read from the archive.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><c>ERR_OFFICIAL_JUDGMENTS_INVALID</c>: a judgement count is negative.</exception>
        public static double Calculate(BeatmapDifficulty difficulty, double accuracy, OfficialJudgments judgments, OfficialMods mods, double overallDifficulty) =>
            Calculate(OfficialFormulaInput.FromDifficulty(difficulty, mods, overallDifficulty), accuracy, judgments);

        /// <summary>
        /// The pp of a play at playback <paramref name="rate"/> (1 is normal speed); note times, typing
        /// sections, and overall difficulty are scaled consistently for the speed.
        /// </summary>
        /// <exception cref="ArgumentNullException"><c>ERR_OFFICIAL_DIFFICULTY_NULL</c>: no difficulty.</exception>
        /// <exception cref="InvalidOperationException"><c>ERR_OFFICIAL_DIFFICULTY_NOT_LOADED</c>: the notes have not been read from the archive.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><c>ERR_OFFICIAL_RATE_INVALID</c> or <c>ERR_OFFICIAL_JUDGMENTS_INVALID</c>.</exception>
        public static double Calculate(BeatmapDifficulty difficulty, double accuracy, OfficialJudgments judgments, double rate) =>
            Calculate(OfficialFormulaInput.FromDifficulty(difficulty, rate), accuracy, judgments);

        /// <summary>
        /// The pp of a play at playback <paramref name="rate"/> with <paramref name="overallDifficulty"/>
        /// in place of the chart's own (an OD override).
        /// </summary>
        /// <exception cref="ArgumentNullException"><c>ERR_OFFICIAL_DIFFICULTY_NULL</c>: no difficulty.</exception>
        /// <exception cref="InvalidOperationException"><c>ERR_OFFICIAL_DIFFICULTY_NOT_LOADED</c>: the notes have not been read from the archive.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><c>ERR_OFFICIAL_RATE_INVALID</c> or <c>ERR_OFFICIAL_JUDGMENTS_INVALID</c>.</exception>
        public static double Calculate(BeatmapDifficulty difficulty, double accuracy, OfficialJudgments judgments, double rate, double overallDifficulty) =>
            Calculate(OfficialFormulaInput.FromDifficulty(difficulty, rate, overallDifficulty), accuracy, judgments);

        /// <summary>
        /// The formula's <c>calculate(scoreData)</c> on an input that already carries the speed change,
        /// rounded to four decimals. Returns 0 when the result is not a finite number.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException"><c>ERR_OFFICIAL_JUDGMENTS_INVALID</c>: a judgement count is negative.</exception>
        public static double Calculate(OfficialFormulaInput scoreData, double accuracy, OfficialJudgments judgments)
        {
            if (scoreData == null)
                throw new ArgumentNullException(nameof(scoreData), "ERR_OFFICIAL_INPUT_INVALID: no input to rate");
            if (judgments.Perfect < 0 || judgments.Good < 0 || judgments.Ok < 0 || judgments.Miss < 0)
                throw new ArgumentOutOfRangeException(nameof(judgments), "ERR_OFFICIAL_JUDGMENTS_INVALID: judgement counts cannot be negative");

            double result = CalculatePerformance(scoreData, accuracy, judgments);
            if (!double.IsFinite(result)) return 0;
            return RoundToFourDecimals(result);
        }

        // Number(value.toFixed(4)): the decimal expansion of the double is rounded half up, which the
        // "F4" format reproduces exactly; scaling by 10^4 and rounding would not.
        private static double RoundToFourDecimals(double value) =>
            double.Parse(value.ToString("F4", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);

        private static double CalculatePerformance(OfficialFormulaInput scoreData, double accuracy, OfficialJudgments judgmentCounts)
        {
            var filteredNotes = new List<FormulaNote>();

            // Catch notes and notes whose key is not on the layout are dropped here.
            // startTime and endTime are multiplied by 1000: the formula works in milliseconds.
            foreach (var note in scoreData.Notes)
            {
                if (!KeyboardIndex.TryGetValue(note.Key, out int keyIndex)) continue;
                if (note.Type == "tap")
                {
                    filteredNotes.Add(new FormulaNote
                    {
                        KeyIndex = keyIndex,
                        StartTime = note.StartTime * 1000,
                    });
                }
                else if (note.Type == "hold")
                {
                    filteredNotes.Add(new FormulaNote
                    {
                        KeyIndex = keyIndex,
                        StartTime = note.StartTime * 1000,
                        EndTime = note.EndTime is double endTime ? endTime * 1000 : double.NaN,
                        IsHold = true,
                    });
                }
            }

            var filteredTypingSections = new List<FormulaTypingSection>();
            foreach (var section in scoreData.TypingSections)
            {
                // A typing section with no text is skipped.
                if (string.IsNullOrEmpty(section.Text)) continue;
                filteredTypingSections.Add(new FormulaTypingSection
                {
                    EndTime = section.EndTime * 1000,
                    StartTime = section.StartTime * 1000,
                    Text = section.Text,
                });
            }

            // The sort must be stable: notes with equal start times keep their chart order, and the
            // formula treats the first of them differently from the rest.
            var notes = filteredNotes.OrderBy(n => n.StartTime).ToList();
            var typingSections = filteredTypingSections.OrderBy(t => t.StartTime).ToList();
            double overallDifficulty = scoreData.OverallDifficulty;

            const double OBJECTTIMEDIFFERENCE = 500;
            const double REWARDTIMEDIFFERENCE = OBJECTTIMEDIFFERENCE / 2;
            static int getKeyboardRow(FormulaNote x) => x.KeyIndex / 10;
            static int getKeyboardColumn(FormulaNote x) => x.KeyIndex % 10;
            static double getStartTime(FormulaNote x) => x.StartTime;

            // A missing or zero end time falls back to the start time.
            static double getEndTime(FormulaNote x) => double.IsNaN(x.EndTime) || x.EndTime == 0 ? x.StartTime : x.EndTime;

            double sum = 0;
            for (int i = 1; i < notes.Count; ++i)
            {
                sum += Math.Max(Math.Min(getStartTime(notes[i]) - getStartTime(notes[i - 1]), 1500), 0);
            }
            for (int i = 0; i < typingSections.Count; ++i)
            {
                sum += typingSections[i].EndTime - typingSections[i].StartTime;
            }

            double drainTime = Math.Max(sum, 1000);

            var typingSectionDifficulties = new double[typingSections.Count];
            Array.Fill(typingSectionDifficulties, 100.0);

            const int noteFewNerfLimit = 100;
            const int noteLotBuffLimit = 1000;
            const double noteDefaultDiff = 1000;

            var noteDifficulties = new List<double>(notes.Count);
            var heldNoteCounts = new int[notes.Count];
            var alreadyUsedForChord = new bool[notes.Count];
            var chordBuffForNote = new double[notes.Count];
            Array.Fill(chordBuffForNote, 1.0);

            // Nerf/buff for having fewer or more notes in the map.
            for (int i = 0; i < notes.Count; ++i)
            {
                if (i <= noteFewNerfLimit)
                {
                    noteDifficulties.Add(noteDefaultDiff * Math.Pow((i + 1) / (double)noteFewNerfLimit, 0.1));
                }
                else if (i >= noteLotBuffLimit)
                {
                    noteDifficulties.Add(noteDefaultDiff * Math.Pow((i + 1) / (double)noteLotBuffLimit, 0.05));
                }
                else
                {
                    noteDifficulties.Add(noteDefaultDiff);
                }
            }

            double PERFECTHITWINOWMS = 80 - 6 * overallDifficulty;

            // Create chords.
            var chords = new List<List<int>>();
            for (int i = 0; i < notes.Count - 1; ++i)
            {
                // A note appears in one chord only, and space never joins a chord.
                if (alreadyUsedForChord[i] || notes[i].KeyIndex == SpaceIndex)
                    continue;
                double currentNoteTime = getStartTime(notes[i]);
                bool addedCurrentNote = false;
                var usedLetters = new List<int> { notes[i].KeyIndex };
                for (int j = i + 1; j < notes.Count; ++j)
                {
                    if (alreadyUsedForChord[j] || notes[j].KeyIndex == SpaceIndex || usedLetters.Contains(notes[j].KeyIndex))
                        continue;
                    double selectedNoteTime = getStartTime(notes[j]);
                    // Notes offset by up to half the perfect hit window still count as one chord.
                    if (selectedNoteTime < currentNoteTime + PERFECTHITWINOWMS / 2)
                    {
                        if (!addedCurrentNote)
                        {
                            alreadyUsedForChord[i] = true;
                            chords.Add(new List<int>());
                            addedCurrentNote = true;
                            chords[chords.Count - 1].Add(i);
                        }
                        chords[chords.Count - 1].Add(j);
                        alreadyUsedForChord[j] = true;
                        usedLetters.Add(notes[j].KeyIndex);
                    }
                    else
                        break;
                }
            }

            // Evaluate chord difficulty.
            for (int i = 0; i < chords.Count; ++i)
            {
                var columnPlacement = new int[10][];
                for (int j = 0; j < columnPlacement.Length; ++j)
                {
                    columnPlacement[j] = new int[4];
                    Array.Fill(columnPlacement[j], -1);
                }
                for (int j = 0; j < chords[i].Count; ++j)
                {
                    columnPlacement[getKeyboardColumn(notes[chords[i][j]])][getKeyboardRow(notes[chords[i][j]])] = chords[i][j];
                }
                double chordDifficulty = 0.98;
                int lastColumnPos = -1;
                int lastMaxRowPos = -1;
                int lastMinRowPos = int.MaxValue;
                for (int j = 0; j < columnPlacement.Length; ++j)
                {
                    int lastRowPos = -1;
                    for (int k = 0; k < columnPlacement[j].Length; ++k)
                    {
                        if (columnPlacement[j][k] == -1)
                            continue;
                        if (lastRowPos != -1)
                        {
                            if (Math.Abs(lastColumnPos - j) == 0)
                            {
                                // The vertical chord buff. Raising it over-rates vertical chords.
                                chordDifficulty += 0.5;
                            }
                        }
                        if (lastMaxRowPos != -1)
                        {
                            // Buffs chords wider than one column but narrower than five, which two hands can split.
                            if (Math.Abs(lastColumnPos - j) <= 4 && (lastMinRowPos != k || lastMaxRowPos != k))
                            {
                                chordDifficulty += 0.02 * (4 - Math.Abs(lastColumnPos - j));
                            }
                        }
                        if (k > lastMaxRowPos)
                            lastMaxRowPos = k;
                        if (k < lastMinRowPos)
                            lastMinRowPos = k;
                        lastColumnPos = j;
                        lastRowPos = k;
                    }
                }
                for (int j = 0; j < chords[i].Count; ++j)
                {
                    // Kept for the held-note bonus below.
                    chordBuffForNote[chords[i][j]] = Math.Max(chordDifficulty, 1);
                    // A large chord must not produce an enormous number.
                    if (chordDifficulty > 9)
                        chordDifficulty = Math.Pow(chordDifficulty - 8, 0.01) + 8;
                    noteDifficulties[chords[i][j]] *= Math.Max(chordDifficulty, 1);
                }
            }

            // Each note stored under its own key, which makes stacks easy to find.
            var keyboardNotes = new List<FormulaNote>[KEYBOARDLAYOUT.Length];
            var keyboardSortedIds = new List<int>[KEYBOARDLAYOUT.Length];
            for (int i = 0; i < KEYBOARDLAYOUT.Length; ++i)
            {
                keyboardNotes[i] = new List<FormulaNote>();
                keyboardSortedIds[i] = new List<int>();
            }
            for (int i = 0; i < notes.Count; ++i)
            {
                int keyboardIndex = notes[i].KeyIndex;
                keyboardNotes[keyboardIndex].Add(notes[i]);
                keyboardSortedIds[keyboardIndex].Add(i);
            }

            for (int i = 0; i < keyboardNotes.Length; ++i)
            {
                double stackStrength = 0;
                var stackNotes = new List<double>();
                var stackNotesIds = new List<int>();
                for (int j = keyboardNotes[i].Count - 1; j > 0; --j)
                {
                    var laterNote = keyboardNotes[i][j];
                    var earlierNote = keyboardNotes[i][j - 1];
                    double laterStartTime = getStartTime(laterNote);
                    double earlierEndTime = getEndTime(earlierNote);
                    double distance = laterStartTime - earlierEndTime;
                    // A note inside a hold (possible in a hand-edited chart) is skipped.
                    if (distance <= 0)
                        continue;
                    // Distances are recorded for the stack calculation.
                    if (stackStrength == 0 && distance < 250)
                    {
                        stackNotes.Add(distance);
                        stackNotesIds.Add(j);
                        stackStrength = distance;
                    }
                    else
                    {
                        if (250 > distance)
                        {
                            stackNotes.Add(Math.Max(distance, 1));
                            stackNotesIds.Add(j);
                        }
                        else
                        {
                            stackNotes.Add(distance);
                            stackNotesIds.Add(j);
                            for (int k = 0; k < stackNotesIds.Count; ++k)
                            {
                                // The shorter the distance, the faster the key must be pressed.
                                double stackBonus = 40 / stackNotes[k] + 1;
                                // A bonus above 3 only grows slightly.
                                if (stackBonus > 3)
                                    stackBonus = Math.Pow(stackBonus - 2, 0.01) + 2;
                                noteDifficulties[keyboardSortedIds[i][stackNotesIds[k]]] *= stackBonus;
                            }
                            stackNotes = new List<double>();
                            stackNotesIds = new List<int>();
                            stackStrength = 1;
                        }
                    }
                }
            }

            // Rhythm nerf v0.5: repeated distances between presses of a key are nerfed.
            for (int i = 0; i < keyboardNotes.Length; ++i)
            {
                for (int j = keyboardNotes[i].Count - 1; j > -1; --j)
                {
                    var distances = new List<double>();
                    var distanceCount = new List<int>();
                    for (int k = j - 1; k > -1; --k)
                    {
                        var laterNote = keyboardNotes[i][k + 1];
                        var earlierNote = keyboardNotes[i][k];
                        double laterStartTime = getStartTime(laterNote);
                        double earlierEndTime = getEndTime(earlierNote);
                        double distance = laterStartTime - earlierEndTime;
                        if (distance < 0)
                            continue;
                        bool containsDistance = false;
                        for (int l = 0; l < distances.Count; ++l)
                        {
                            if (distances[l] - 50 < distance && distances[l] + 50 > distance)
                            {
                                distanceCount[l]++;
                                containsDistance = true;
                            }
                        }
                        if (!containsDistance)
                        {
                            distances.Add(distance);
                            distanceCount.Add(1);
                        }
                    }
                    int maxCount = 0;
                    double maxCountDistance = 0;
                    for (int k = 0; k < distances.Count; ++k)
                    {
                        if (distanceCount[k] > maxCount)
                        {
                            maxCount = distanceCount[k];
                            maxCountDistance = distances[k];
                        }
                    }
                    double distanceFactor = Math.Min(Math.Pow((100 + maxCountDistance / 2) / 200, 1.5), 1);
                    double calculatedDistanceFactor = Math.Pow(Math.Min(3 / (maxCount + 1.0), 1), distanceFactor);
                    double applyNerfToDistance = 1;
                    const double appliedNerfDistance = 0.3;
                    const double appliedBuffDistance = 1;
                    if (calculatedDistanceFactor < 1)
                    {
                        applyNerfToDistance = Math.Pow(calculatedDistanceFactor, appliedNerfDistance);
                    }
                    else if (calculatedDistanceFactor > 1)
                    {
                        applyNerfToDistance = Math.Pow(calculatedDistanceFactor - 1, appliedBuffDistance) + 1;
                    }
                    noteDifficulties[keyboardSortedIds[i][j]] *= applyNerfToDistance;
                }
            }

            double odnerf = 1 / (Math.Pow(Math.Max(9 - overallDifficulty, 0), 1.5) / 100 + 1);
            double odbonus = Math.Pow(Math.Max(overallDifficulty - 6, 0), 2) / 100 + 1;
            odbonus = odbonus * odnerf;
            if (odbonus > 1)
                odbonus = Math.Pow(odbonus, 1.1);

            const double lengthBonusStart = 60000;
            const double lengthBonusStrength = 400000;
            double lengthBonus = Math.Max(1, (drainTime - lengthBonusStart + lengthBonusStrength) / lengthBonusStrength);
            if (drainTime < lengthBonusStart)
                lengthBonus = Math.Pow(drainTime / lengthBonusStart, 1.20) / (drainTime / lengthBonusStart);
            double objectDifficultySum = 0;
            for (int i = 1; i < notes.Count; ++i)
            {
                int selectedNoteIndex = i;
                int previousNoteIndex = i - 1;

                for (int j = i + 1; j < notes.Count; ++j)
                {
                    if (!notes[i].IsHold)
                        break;
                    int nextNoteIndex = j;
                    double selectedEndTime = getEndTime(notes[selectedNoteIndex]);
                    double nextStartTime = getStartTime(notes[nextNoteIndex]);
                    if (selectedEndTime > nextStartTime)
                        heldNoteCounts[nextNoteIndex]++;
                    else if (selectedEndTime < nextStartTime)
                        break;
                }

                double timeDurationBonus = 1;
                double previousEndTime = getEndTime(notes[previousNoteIndex]);
                double selectedStartTime = getStartTime(notes[selectedNoteIndex]);
                if (selectedStartTime > previousEndTime)
                    timeDurationBonus = Math.Min(Math.Max(OBJECTTIMEDIFFERENCE / (selectedStartTime - previousEndTime + REWARDTIMEDIFFERENCE), 1.3), 1.5);
                double heldNoteBonus = Math.Pow(heldNoteCounts[selectedNoteIndex] + 1, 0.52 / Math.Pow(chordBuffForNote[selectedNoteIndex], 2));

                if (timeDurationBonus > 2)
                {
                    timeDurationBonus = Math.Pow(timeDurationBonus - 1, 0.1) + 1;
                }
                double trueODBonus = odbonus;
                if (alreadyUsedForChord[selectedNoteIndex] && overallDifficulty > 9.8)
                {
                    trueODBonus = Math.Pow(odbonus, 0.4);
                }
                objectDifficultySum += noteDifficulties[selectedNoteIndex] * timeDurationBonus * heldNoteBonus * lengthBonus * trueODBonus;
            }
            for (int i = 0; i < typingSectionDifficulties.Length; ++i)
            {
                double uniqueLetters = CountUniqueCodePoints(typingSections[i].Text);
                double letterLackNerf = Math.Min((uniqueLetters / typingSections[i].Text.Length) + 0.5, 1);
                objectDifficultySum += typingSectionDifficulties[i] * letterLackNerf * 7;
            }
            double difficultyDensity = objectDifficultySum / drainTime;

            double acc = accuracy / 100;
            difficultyDensity = Math.Pow(difficultyDensity * 12.27, 1.02);
            long judgmentSum = (long)judgmentCounts.Perfect + judgmentCounts.Good + judgmentCounts.Ok + judgmentCounts.Miss;
            double misspenalty = 0;
            if (judgmentSum > 0)
            {
                for (int i = 0; i < judgmentCounts.Miss; ++i)
                {
                    misspenalty += 1 / (64 * (i + 0.1)) + 0.001;
                }
                double maxmisspenalty = 0;
                for (long i = 0; i < judgmentSum; ++i)
                {
                    maxmisspenalty += 1 / (64 * (i + 0.1)) + 0.001;
                }
                misspenalty = 1 - misspenalty / maxmisspenalty;
                double objectCountMissNerf = 30 / (judgmentSum + 1 / 0.02) + 0.13;
                return difficultyDensity * Math.Pow(acc, 5) * Math.Pow(misspenalty, objectCountMissNerf);
            }

            return difficultyDensity * Math.Pow(acc, 5);
        }

        // The original counts distinct code points but divides by the length in UTF-16 units, so a
        // character outside the basic plane counts once above and twice below.
        private static int CountUniqueCodePoints(string text)
        {
            var seen = new HashSet<int>();
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    seen.Add(char.ConvertToUtf32(text[i], text[i + 1]));
                    i++;
                }
                else
                {
                    seen.Add(text[i]);
                }
            }
            return seen.Count;
        }
    }
}
