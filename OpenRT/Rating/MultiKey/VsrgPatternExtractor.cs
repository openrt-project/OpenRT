using System;
using System.Collections.Generic;
using System.Numerics;
using OpenRT.Beatmaps;

namespace OpenRT.Rating
{
    /// <summary>Flat value-type playable note extracted from a <see cref="BeatmapDifficulty"/>.</summary>
    public readonly struct NoteEvent : IComparable<NoteEvent>
    {
        public readonly double StartTimeMs;
        public readonly double EndTimeMs;
        public readonly byte Column;
        public readonly bool IsHold;
        public readonly bool IsScratch;
        public readonly HandSide Hand;

        public NoteEvent(double startTimeMs, double endTimeMs, byte column, bool isHold, bool isScratch, HandSide hand)
        {
            StartTimeMs = startTimeMs;
            EndTimeMs = endTimeMs;
            Column = column;
            IsHold = isHold;
            IsScratch = isScratch;
            Hand = hand;
        }

        public int CompareTo(NoteEvent other)
        {
            int cmp = StartTimeMs.CompareTo(other.StartTimeMs);
            if (cmp != 0) return cmp;

            cmp = Column.CompareTo(other.Column);
            if (cmp != 0) return cmp;

            cmp = IsHold.CompareTo(other.IsHold);
            if (cmp != 0) return cmp;

            return EndTimeMs.CompareTo(other.EndTimeMs);
        }
    }

    /// <summary>Flat value-type mine timestamp and lane used for technical proximity scoring.</summary>
    public readonly struct MineEvent : IComparable<MineEvent>
    {
        public readonly double TimeMs;
        public readonly byte Column;

        public MineEvent(double timeMs, byte column)
        {
            TimeMs = timeMs;
            Column = column;
        }

        public int CompareTo(MineEvent other)
        {
            int cmp = TimeMs.CompareTo(other.TimeMs);
            return cmp != 0 ? cmp : Column.CompareTo(other.Column);
        }
    }

    /// <summary>Simultaneous notes grouped within <see cref="VsrgPatternExtractor.ChordToleranceMs"/>.</summary>
    public readonly struct ChordRow
    {
        public readonly double TimeMs;
        public readonly int StartIndex;
        public readonly int NoteCount;
        public readonly uint ColumnMask;
        public readonly uint ScratchColumnMask;
        public readonly uint LeftNormalMask;
        public readonly uint RightNormalMask;
        public readonly uint CenterNormalMask;
        public readonly uint LeftScratchMask;
        public readonly uint RightScratchMask;
        public readonly uint CenterScratchMask;
        public readonly byte ChordSize;
        public readonly byte ScratchCount;
        public readonly byte LeftCount;
        public readonly byte RightCount;
        public readonly byte CenterCount;
        public readonly byte LeftNormalCount;
        public readonly byte RightNormalCount;
        public readonly byte CenterNormalCount;
        public readonly byte ActiveHoldOverlapCount;
        public readonly byte NearbyHoldReleaseCount;
        public readonly byte NearbyMineCount;
        public readonly bool HasHoldStart;
        public readonly double AverageErgonomicWeight;

        public bool HasScratch => ScratchCount > 0;

        public ChordRow(
            double timeMs,
            int startIndex,
            int noteCount,
            uint columnMask,
            uint scratchColumnMask,
            uint leftNormalMask,
            uint rightNormalMask,
            uint centerNormalMask,
            uint leftScratchMask,
            uint rightScratchMask,
            uint centerScratchMask,
            byte activeHoldOverlapCount,
            byte nearbyHoldReleaseCount,
            byte nearbyMineCount,
            bool hasHoldStart,
            double averageErgonomicWeight)
        {
            TimeMs = timeMs;
            StartIndex = startIndex;
            NoteCount = noteCount;
            ColumnMask = columnMask;
            ScratchColumnMask = scratchColumnMask;
            LeftNormalMask = leftNormalMask;
            RightNormalMask = rightNormalMask;
            CenterNormalMask = centerNormalMask;
            LeftScratchMask = leftScratchMask;
            RightScratchMask = rightScratchMask;
            CenterScratchMask = centerScratchMask;
            ChordSize = (byte)BitOperations.PopCount(columnMask);
            ScratchCount = (byte)BitOperations.PopCount(scratchColumnMask);
            LeftNormalCount = (byte)BitOperations.PopCount(leftNormalMask);
            RightNormalCount = (byte)BitOperations.PopCount(rightNormalMask);
            CenterNormalCount = (byte)BitOperations.PopCount(centerNormalMask);
            LeftCount = (byte)(LeftNormalCount + BitOperations.PopCount(leftScratchMask));
            RightCount = (byte)(RightNormalCount + BitOperations.PopCount(rightScratchMask));
            CenterCount = (byte)(CenterNormalCount + BitOperations.PopCount(centerScratchMask));
            ActiveHoldOverlapCount = activeHoldOverlapCount;
            NearbyHoldReleaseCount = nearbyHoldReleaseCount;
            NearbyMineCount = nearbyMineCount;
            HasHoldStart = hasHoldStart;
            AverageErgonomicWeight = averageErgonomicWeight;
        }
    }

    /// <summary>Rate-independent prepared chart representation reused across multi-rate sweeps.</summary>
    public sealed class PreparedVsrgChart
    {
        public PreparedVsrgChart(
            HandFingerProfile profile,
            NoteEvent[] notes,
            ChordRow[] rows,
            MineEvent[] mines,
            int holdNoteCount,
            int mineCount,
            int scratchNoteCount,
            int notesInChordsCount)
        {
            Profile = profile;
            Notes = notes;
            Rows = rows;
            Mines = mines;
            HoldNoteCount = holdNoteCount;
            MineCount = mineCount;
            ScratchNoteCount = scratchNoteCount;
            NotesInChordsCount = notesInChordsCount;

            int playable = notes.Length;
            int total = playable + mineCount;
            MineRatio = total > 0 ? (double)mineCount / total : 0.0;
            HoldRatio = playable > 0 ? (double)holdNoteCount / playable : 0.0;
            ChordRatio = playable > 0 ? (double)notesInChordsCount / playable : 0.0;
            ScratchRatio = playable > 0 ? (double)scratchNoteCount / playable : 0.0;
            RawSpanSeconds = playable >= 2 ? Math.Max(0.0, (notes[playable - 1].StartTimeMs - notes[0].StartTimeMs) / 1000.0) : 0.0;
        }

        public HandFingerProfile Profile { get; }
        public KeymodeKey Keymode => Profile.Keymode;
        public NoteEvent[] Notes { get; }
        public ChordRow[] Rows { get; }
        public MineEvent[] Mines { get; }
        public int PlayableNoteCount => Notes.Length;
        public int HoldNoteCount { get; }
        public int MineCount { get; }
        public int ScratchNoteCount { get; }
        public int NotesInChordsCount { get; }
        public double RawSpanSeconds { get; }
        public double HoldRatio { get; }
        public double MineRatio { get; }
        public double ChordRatio { get; }
        public double ScratchRatio { get; }
    }

    /// <summary>
    /// Extracts sanitized, sorted value-type note events and simultaneous <see cref="ChordRow"/> groups from a
    /// <see cref="BeatmapDifficulty"/> in <c>O(N log N)</c> time.
    /// </summary>
    public static class VsrgPatternExtractor
    {
        public const double ChordToleranceMs = 1.0;
        public const double MaxSpanMs = 10_000_000_000.0;
        public const double HoldReleaseProximityMs = 80.0;
        public const double MineProximityMs = 150.0;

        /// <summary>
        /// Builds a <see cref="PreparedVsrgChart"/> from <paramref name="diff"/>. It serves every playback speed, unless the
        /// chart has rolls: they are read as the presses <paramref name="rate"/> asks for (<see cref="RollPresses"/>).
        /// </summary>
        public static PreparedVsrgChart Prepare(BeatmapDifficulty diff, double rate = 1.0)
        {
            ArgumentNullException.ThrowIfNull(diff);

            var profile = HandFingerProfile.Create(diff.KeyCount, diff.Keymode.ScratchMask);
            List<HitNote>? rawNotes = RollPresses.AsTaps(diff.Notes, rate);
            if (rawNotes == null || rawNotes.Count == 0)
            {
                return new PreparedVsrgChart(
                    profile,
                    Array.Empty<NoteEvent>(),
                    Array.Empty<ChordRow>(),
                    Array.Empty<MineEvent>(),
                    0, 0, 0, 0);
            }

            int keyCount = profile.KeyCount;
            var playableBuffer = new NoteEvent[rawNotes.Count];
            var mineBuffer = new List<MineEvent>();
            int playableCount = 0;
            int holdCount = 0;
            int scratchCount = 0;

            for (int i = 0; i < rawNotes.Count; i++)
            {
                HitNote? note = rawNotes[i];
                if (note == null)
                    continue;

                NoteType type = note.Type;
                byte column = (byte)(note.Column % keyCount);
                double startMs = SanitizeTimestampMs(note.StartTime.TotalMilliseconds);

                if (type == NoteType.Mine)
                {
                    mineBuffer.Add(new MineEvent(startMs, column));
                    continue;
                }

                if (type == NoteType.Typing)
                    continue;

                bool isHold = type == NoteType.Hold;
                double endMs = startMs;
                if (isHold)
                {
                    holdCount++;
                    endMs = SanitizeHoldEndMs(note, startMs);
                }

                LaneTopology lane = profile[column];
                if (lane.IsScratch)
                    scratchCount++;

                playableBuffer[playableCount++] = new NoteEvent(
                    startMs,
                    endMs,
                    column,
                    isHold,
                    lane.IsScratch,
                    lane.Hand);
            }

            MineEvent[] mines = mineBuffer.Count > 0 ? mineBuffer.ToArray() : Array.Empty<MineEvent>();
            if (mines.Length > 1)
                Array.Sort(mines);

            if (playableCount == 0)
            {
                return new PreparedVsrgChart(
                    profile,
                    Array.Empty<NoteEvent>(),
                    Array.Empty<ChordRow>(),
                    mines,
                    0,
                    mines.Length,
                    0,
                    0);
            }

            NoteEvent[] notes;
            if (playableCount == playableBuffer.Length)
            {
                notes = playableBuffer;
            }
            else
            {
                notes = new NoteEvent[playableCount];
                Array.Copy(playableBuffer, notes, playableCount);
            }

            if (notes.Length > 1)
                Array.Sort(notes);

            ChordRow[] rows = BuildRows(notes, mines, profile, out int notesInChordsCount);
            return new PreparedVsrgChart(
                profile,
                notes,
                rows,
                mines,
                holdCount,
                mines.Length,
                scratchCount,
                notesInChordsCount);
        }

        private static ChordRow[] BuildRows(
            NoteEvent[] notes,
            MineEvent[] mines,
            HandFingerProfile profile,
            out int notesInChordsCount)
        {
            int keyCount = profile.KeyCount;
            var rowList = new List<ChordRow>(notes.Length);
            notesInChordsCount = 0;

            Span<double> activeHoldStart = stackalloc double[KeymodeKey.MaxVsrgKeyCount];
            Span<double> activeHoldEnd = stackalloc double[KeymodeKey.MaxVsrgKeyCount];
            activeHoldStart.Fill(-1.0);
            activeHoldEnd.Fill(-1.0);

            int mineLeft = 0;
            int mineRight = 0;
            int i = 0;

            while (i < notes.Length)
            {
                double rowTime = notes[i].StartTimeMs;
                int j = i + 1;
                while (j < notes.Length && notes[j].StartTimeMs - rowTime <= ChordToleranceMs)
                    j++;

                uint colMask = 0U;
                uint scratchMask = 0U;
                uint leftNormal = 0U;
                uint rightNormal = 0U;
                uint centerNormal = 0U;
                uint leftScratch = 0U;
                uint rightScratch = 0U;
                uint centerScratch = 0U;
                bool hasHoldStart = false;

                for (int k = i; k < j; k++)
                {
                    NoteEvent n = notes[k];
                    uint bit = 1U << n.Column;
                    colMask |= bit;
                    if (n.IsHold) hasHoldStart = true;

                    if (n.IsScratch)
                    {
                        scratchMask |= bit;
                        if (n.Hand == HandSide.Left) leftScratch |= bit;
                        else if (n.Hand == HandSide.Right) rightScratch |= bit;
                        else centerScratch |= bit;
                    }
                    else
                    {
                        if (n.Hand == HandSide.Left) leftNormal |= bit;
                        else if (n.Hand == HandSide.Right) rightNormal |= bit;
                        else centerNormal |= bit;
                    }
                }

                int overlapHolds = 0;
                int releaseHolds = 0;
                for (int c = 0; c < keyCount; c++)
                {
                    if (activeHoldEnd[c] <= activeHoldStart[c] + ChordToleranceMs)
                        continue;

                    if (activeHoldStart[c] >= rowTime - ChordToleranceMs)
                        continue;

                    if (((colMask >> c) & 1U) != 0U)
                        continue;

                    if (activeHoldEnd[c] > rowTime + ChordToleranceMs)
                        overlapHolds++;
                    else if (Math.Abs(activeHoldEnd[c] - rowTime) <= HoldReleaseProximityMs)
                        releaseHolds++;
                }

                for (int k = i; k < j; k++)
                {
                    NoteEvent n = notes[k];
                    if (!n.IsHold || n.EndTimeMs <= n.StartTimeMs + ChordToleranceMs)
                        continue;

                    int c = n.Column;
                    if (n.StartTimeMs > activeHoldStart[c] || n.EndTimeMs > activeHoldEnd[c])
                    {
                        activeHoldStart[c] = n.StartTimeMs;
                        activeHoldEnd[c] = Math.Max(activeHoldEnd[c], n.EndTimeMs);
                    }
                }

                while (mineLeft < mines.Length && mines[mineLeft].TimeMs < rowTime - MineProximityMs)
                    mineLeft++;
                while (mineRight < mines.Length && mines[mineRight].TimeMs <= rowTime + MineProximityMs)
                    mineRight++;
                int nearbyMines = Math.Min(byte.MaxValue, Math.Max(0, mineRight - mineLeft));

                double avgErg = ComputeSymmetricAverageErgonomicWeight(colMask, profile);
                int rowNoteCount = j - i;
                if (BitOperations.PopCount(colMask) >= 2)
                    notesInChordsCount += rowNoteCount;

                rowList.Add(new ChordRow(
                    rowTime,
                    i,
                    rowNoteCount,
                    colMask,
                    scratchMask,
                    leftNormal,
                    rightNormal,
                    centerNormal,
                    leftScratch,
                    rightScratch,
                    centerScratch,
                    (byte)Math.Min(byte.MaxValue, overlapHolds),
                    (byte)Math.Min(byte.MaxValue, releaseHolds),
                    (byte)nearbyMines,
                    hasHoldStart,
                    avgErg));

                i = j;
            }

            return rowList.ToArray();
        }

        private static double ComputeSymmetricAverageErgonomicWeight(uint colMask, HandFingerProfile profile)
        {
            int keyCount = profile.KeyCount;
            int count = BitOperations.PopCount(colMask);
            if (count == 0)
                return 1.0;

            // Pair columns outside-in so mirrored masks sum in identical floating-point order.
            double sum = 0.0;
            int half = keyCount / 2;
            for (int c = 0; c < half; c++)
            {
                int mirror = keyCount - 1 - c;
                double leftW = ((colMask >> c) & 1U) != 0U ? profile[c].ErgonomicWeight : 0.0;
                double rightW = ((colMask >> mirror) & 1U) != 0U ? profile[mirror].ErgonomicWeight : 0.0;
                sum += leftW + rightW;
            }
            if ((keyCount & 1) == 1)
            {
                int mid = half;
                if (((colMask >> mid) & 1U) != 0U)
                    sum += profile[mid].ErgonomicWeight;
            }
            return sum / count;
        }

        private static double SanitizeTimestampMs(double rawMs)
        {
            if (!double.IsFinite(rawMs) || rawMs <= 0.0)
                return 0.0;
            return rawMs > MaxSpanMs ? MaxSpanMs : rawMs;
        }

        private static double SanitizeHoldEndMs(HitNote note, double startMs)
        {
            if (note.EndTime.HasValue)
            {
                double rawEnd = SanitizeTimestampMs(note.EndTime.Value.TotalMilliseconds);
                return rawEnd > startMs ? rawEnd : startMs;
            }

            if (note.Duration.HasValue)
            {
                double durationMs = note.Duration.Value.TotalMilliseconds;
                if (double.IsFinite(durationMs) && durationMs > 0.0)
                    return Math.Min(MaxSpanMs, startMs + durationMs);
            }

            return startMs;
        }
    }
}
