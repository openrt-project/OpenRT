using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace OpenRT.Rating
{
    /// <summary>The fingering of a chart for one playstyle: the finger of each key of each row, and the costs along the cheapest path.</summary>
    internal sealed class Fingering
    {
        /// <summary>Per row, the finger of each key index (-1 for keys the row does not press).</summary>
        public int[][] Fingers { get; }

        /// <summary>Per row, the chord shape cost under the chosen postures.</summary>
        public double[] Shape { get; }

        /// <summary>Per row, the cost of the hand movement into the chosen postures.</summary>
        public double[] Shift { get; }

        /// <summary>Total cost of the cheapest path.</summary>
        public double Cost { get; }

        public Fingering(int[][] fingers, double[] shape, double[] shift, double cost)
        {
            Fingers = fingers;
            Shape = shape;
            Shift = shift;
            Cost = cost;
        }
    }

    /// <summary>The playstyles the calculator prices; each chart is rated under the cheapest one.</summary>
    internal enum Playstyle
    {
        Index,
        Thumb,
    }

    /// <summary>
    /// Fingering by hand posture: the cheapest sequence of hand
    /// positions through a chart, and the finger that presses each note along it.
    ///
    /// Each hand has a posture: a form (which finger covers each of its neighbouring columns) placed at a
    /// sideways shift. The thumb playstyle's form puts five fingers on five columns, thumb innermost. The
    /// index playstyle has two forms: the index finger covering both inner columns (its home), or four
    /// fingers on four columns, which an 8-finger player slides along the row (qwertyui: the right hand
    /// moves left so its index takes t). Hands never overlap; a hand may hang past the keyboard's edge.
    /// The path minimises, summed over rows:
    ///   - shape: chord shapes per hand, grown with the row's speed;
    ///   - thumb: a thumb above other notes of its chord, per row, also grown with the row's speed;
    ///   - spread: one finger flat on keys of two columns at once;
    ///   - travel: a finger pressing a different key soon after its last press;
    ///   - hand repeat: a hand pressing a chord soon after its previous chord;
    ///   - shift: moving a hand sideways or changing its form, dearer when the hand pressed moments ago;
    ///   - hold: keeping a hand away from home, per column per second.
    /// A key no hand covers costs <see cref="UncoveredCost"/> and goes to the nearest finger, so every
    /// chart has a path. The search is a minimum-cost path over rows (Viterbi). Each state carries its
    /// best path's last press per finger and per hand, so travel and shift costs read real history;
    /// keeping only the best path per state makes the result near-optimal rather than exact.
    /// </summary>
    internal static class Posture
    {
        private enum Form
        {
            Thumb5,
            Index2,
            Four,
        }

        private sealed class HandPosture
        {
            public int Hand { get; init; }
            public Form Form { get; init; }
            public int Shift { get; init; }
            public int First { get; init; }
            public int Last { get; init; }
            public int[] FingerAt { get; init; } = Array.Empty<int>();
            public ShapeFinger[] ShapeFingers { get; init; } = Array.Empty<ShapeFinger>();
        }

        private sealed class PlaystyleModel
        {
            public HandPosture[][] States { get; init; } = Array.Empty<HandPosture[]>();

            // Moves[(from * count + to) * 2 + hand]: columns that hand moves going from one state to another.
            public double[] Moves { get; init; } = Array.Empty<double>();

            public double[] Away { get; init; } = Array.Empty<double>();

            // Precomputed placements for every single-key row, indexed by KeyLayout key index.
            public Placement[][] SingleKeyPlacements { get; init; } = Array.Empty<Placement[]>();
        }

        private readonly struct PlacedKey
        {
            public int Key { get; init; }
            public int Column { get; init; }
            public int Hand { get; init; }
            public int Finger { get; init; }
            public bool Covered { get; init; }
        }

        private sealed class Placement
        {
            public PlacedKey[] Placed { get; init; } = Array.Empty<PlacedKey>();
            public PlacedKey[] Travelling { get; init; } = Array.Empty<PlacedKey>();
            public bool LeftChord { get; init; }
            public bool RightChord { get; init; }
            public double Shape { get; init; }
            public double Spread { get; init; }
            public double Uncovered { get; init; }
        }

        /// <summary>
        /// Reusable per-chart fingering workspace kept across playback speeds so hand placements for distinct
        /// chords and Viterbi search buffers are computed and allocated once per chart instead of once per speed.
        /// Not thread-safe: one workspace belongs to one rating call or sweep.
        /// </summary>
        internal sealed class PostureWorkspace
        {
            private PlaystyleScratch? indexScratch;
            private PlaystyleScratch? thumbScratch;

            internal Fingering Solve(IReadOnlyList<Row> rows, Playstyle playstyle)
            {
                var model = playstyle == Playstyle.Thumb ? ThumbModel.Value : IndexModel.Value;
                var scratch = playstyle == Playstyle.Thumb
                    ? (thumbScratch ??= new PlaystyleScratch(model.States.Length))
                    : (indexScratch ??= new PlaystyleScratch(model.States.Length));
                return SolveFingeringCore(rows, model, scratch, copyResultArrays: false);
            }
        }

        private sealed class PlaystyleScratch
        {
            public readonly Dictionary<ulong, Placement[]> PlacementCache = new();
            public readonly double[] Cost;
            public readonly double[] NextCost;
            public readonly History History;
            public readonly History NextHistory;
            public readonly double[] Urgency;
            public readonly int[] Candidates;

            public short[] BackFlat = Array.Empty<short>();
            public Placement[][] Placements = Array.Empty<Placement[]>();
            public int[] Chosen = Array.Empty<int>();
            public int[][] Fingers = Array.Empty<int[]>();
            public double[] Shape = Array.Empty<double>();
            public double[] Shift = Array.Empty<double>();

            public PlaystyleScratch(int stateCount)
            {
                Cost = new double[stateCount];
                NextCost = new double[stateCount];
                History = new History(stateCount);
                NextHistory = new History(stateCount);
                Urgency = new double[stateCount * 2];
                Candidates = new int[stateCount];
            }

            public void EnsureRowCapacity(int rowCount, int stateCount)
            {
                int neededBack = rowCount * stateCount;
                if (BackFlat.Length < neededBack)
                    BackFlat = new short[neededBack];
                if (Placements.Length < rowCount)
                    Placements = new Placement[rowCount][];
                if (Chosen.Length < rowCount)
                    Chosen = new int[rowCount];
                if (Shape.Length < rowCount)
                    Shape = new double[rowCount];
                if (Shift.Length < rowCount)
                    Shift = new double[rowCount];
                if (Fingers.Length < rowCount)
                {
                    int oldLen = Fingers.Length;
                    Array.Resize(ref Fingers, rowCount);
                    for (int i = oldLen; i < rowCount; i++)
                        Fingers[i] = new int[KeyLayout.KeyCount];
                }
            }
        }

        private const int Columns = 10;

        private static readonly int[] ShiftSteps = { 0, -1, 1, -2, 2 };

        // Finger of each of a form's neighbouring columns, per hand.
        private static int[] FormFingers(Form form, int hand) => (form, hand) switch
        {
            (Form.Thumb5, KeyLayout.LeftHand) => new[] { 0, 1, 2, 3, 4 },
            (Form.Thumb5, _) => new[] { 5, 6, 7, 8, 9 },
            (Form.Index2, KeyLayout.LeftHand) => new[] { 0, 1, 2, 3, 3 },
            (Form.Index2, _) => new[] { 6, 6, 7, 8, 9 },
            (Form.Four, KeyLayout.LeftHand) => new[] { 0, 1, 2, 3 },
            _ => new[] { 6, 7, 8, 9 },
        };

        // Column of each form's leftmost finger at home (no shift).
        private static int FormHomeColumn(Form form, int hand) => (form, hand) switch
        {
            (Form.Four, KeyLayout.RightHand) => 6,
            (_, KeyLayout.RightHand) => 5,
            _ => 0,
        };

        // The first form of each playstyle is its home form.
        private static Form[] PlaystyleForms(Playstyle playstyle) =>
            playstyle == Playstyle.Thumb ? new[] { Form.Thumb5 } : new[] { Form.Index2, Form.Four };

        private const double UncoveredCost = 20.0;
        private const double SpreadCost = 3.0;

        // The thumb sits lowest on the hand: it is uncomfortable above the chord's lower notes (the right
        // thumb up on t while the left hand plays f and c), not on a row the whole chord shares ([qwert])
        // or on the lowest one ([asdfb]).
        private const double ThumbAboveCostPerRow = 7.0;
        private const double TravelCost = 2.0;
        private const double TravelMs = 250.0;
        private const double MinTravelMs = 40.0;

        // A hand pressing a chord soon after its previous chord: each chord sets the whole hand.
        private const double HandRepeatCost = 8.0;
        private const double HandRepeatMs = 200.0;
        private const double ShiftCostPerColumn = 4.0;
        private const int FormChangeColumns = 1;

        // A hand idle this long shifts at the base cost; sooner costs proportionally more, up to the cap,
        // and a hand resting longer repositions more cheaply, down to the floor.
        private const double ShiftSettleMs = 500.0;
        private const double MaxShiftUrgency = 4.0;
        private const double MinShiftUrgency = 0.25;
        private const double HoldCostPerColumnSecond = 0.5;
        private const double MaxShapeSpeedFactor = 3.0;

        // Paths costing more than this above the row's cheapest are dropped as predecessors. At 20 the
        // path's cost stays within half a percent of a margin of 40 on dense charts, at half the time.
        private const double PruneMargin = 20.0;

        private static readonly Lazy<PlaystyleModel> IndexModel = new(() => BuildModel(Playstyle.Index));
        private static readonly Lazy<PlaystyleModel> ThumbModel = new(() => BuildModel(Playstyle.Thumb));

        private static HandPosture MakePosture(int hand, Form form, int shift)
        {
            int[] fingers = FormFingers(form, hand);
            int first = FormHomeColumn(form, hand) + shift;
            var fingerAt = new int[Columns];
            Array.Fill(fingerAt, -1);

            // Columns per finger in order of first appearance; columns past the keyboard's edge still count for reach.
            var fingerOrder = new List<int>();
            var columnsOf = new Dictionary<int, List<int>>();
            for (int i = 0; i < fingers.Length; i++)
            {
                int column = first + i;
                if (column >= 0 && column < Columns) fingerAt[column] = fingers[i];
                if (!columnsOf.TryGetValue(fingers[i], out var list))
                {
                    list = new List<int>();
                    columnsOf[fingers[i]] = list;
                    fingerOrder.Add(fingers[i]);
                }
                list.Add(column);
            }

            var shapeFingers = fingerOrder
                .Select(f => new ShapeFinger(KeyLayout.KindOf(f), columnsOf[f].ToArray()))
                .OrderBy(f => f.Columns.Min())
                .ToArray();

            return new HandPosture
            {
                Hand = hand,
                Form = form,
                Shift = shift,
                First = first,
                Last = first + fingers.Length - 1,
                FingerAt = fingerAt,
                ShapeFingers = shapeFingers,
            };
        }

        /// <summary>
        /// A playstyle's states (every pair of non-overlapping postures, the home pair first) with the
        /// columns each hand moves between any two states, and the held-away columns of each state.
        /// </summary>
        private static PlaystyleModel BuildModel(Playstyle playstyle)
        {
            var forms = PlaystyleForms(playstyle);
            List<HandPosture> Postures(int hand) => forms.SelectMany(form => ShiftSteps.Select(shift => MakePosture(hand, form, shift))).ToList();

            var states = new List<HandPosture[]>();
            foreach (var left in Postures(KeyLayout.LeftHand))
            {
                foreach (var right in Postures(KeyLayout.RightHand))
                {
                    if (left.Last < right.First) states.Add(new[] { left, right });
                }
            }

            int count = states.Count;
            static double Moved(HandPosture a, HandPosture b) =>
                a.Form == b.Form && a.Shift == b.Shift ? 0 : Math.Abs(a.Shift - b.Shift) + (a.Form == b.Form ? 0 : FormChangeColumns);

            var moves = new double[count * count * 2];
            for (int a = 0; a < count; a++)
            {
                for (int b = 0; b < count; b++)
                {
                    moves[(a * count + b) * 2] = Moved(states[a][KeyLayout.LeftHand], states[b][KeyLayout.LeftHand]);
                    moves[(a * count + b) * 2 + 1] = Moved(states[a][KeyLayout.RightHand], states[b][KeyLayout.RightHand]);
                }
            }

            var stateArray = states.ToArray();
            var away = states.Select(s => (double)(Math.Abs(s[KeyLayout.LeftHand].Shift) + Math.Abs(s[KeyLayout.RightHand].Shift))).ToArray();
            var singleKeyPlacements = new Placement[KeyLayout.KeyCount][];
            var singleKey = new int[1];
            for (int k = 0; k < KeyLayout.KeyCount; k++)
            {
                singleKey[0] = k;
                var rowPlacements = new Placement[count];
                for (int s = 0; s < count; s++)
                    rowPlacements[s] = RowPlacement(singleKey, stateArray[s]);
                singleKeyPlacements[k] = rowPlacements;
            }
            return new PlaystyleModel { States = stateArray, Moves = moves, Away = away, SingleKeyPlacements = singleKeyPlacements };
        }

        private static double ShiftUrgency(double idle) =>
            Math.Min(MaxShiftUrgency, Math.Max(MinShiftUrgency, ShiftSettleMs / Math.Max(1, idle)));

        /// <summary>Finger and hand for a key under a state; uncovered keys go to the nearest finger of the nearer hand.</summary>
        private static (int Hand, int Finger, bool Covered) PlaceKey(int column, HandPosture[] state)
        {
            var left = state[KeyLayout.LeftHand];
            var right = state[KeyLayout.RightHand];

            // A column left of the keyboard's first (the '1' key) is covered by no finger.
            if (column >= left.First && column <= left.Last && column >= 0 && left.FingerAt[column] >= 0)
                return (KeyLayout.LeftHand, left.FingerAt[column], true);
            if (column >= right.First && column <= right.Last && column >= 0 && right.FingerAt[column] >= 0)
                return (KeyLayout.RightHand, right.FingerAt[column], true);

            int hand = column <= left.Last
                ? KeyLayout.LeftHand
                : column >= right.First
                    ? KeyLayout.RightHand
                    : column - left.Last <= right.First - column ? KeyLayout.LeftHand : KeyLayout.RightHand;
            var posture = state[hand];
            int nearest = -1;
            int distance = int.MaxValue;
            for (int c = 0; c < Columns; c++)
            {
                if (posture.FingerAt[c] >= 0 && Math.Abs(c - column) < distance)
                {
                    nearest = posture.FingerAt[c];
                    distance = Math.Abs(c - column);
                }
            }
            return (hand, nearest, false);
        }

        /// <summary>
        /// Row-local costs of a state, independent of history and timing: chord shape and thumb placement
        /// (to be grown by the row's speed), spread and uncovered keys, with each key's hand and finger.
        /// </summary>
        private static Placement RowPlacement(int[] keys, HandPosture[] state)
        {
            var placed = new PlacedKey[keys.Length];
            int lowestRow = int.MaxValue;
            int leftCount = 0;
            int rightCount = 0;
            for (int i = 0; i < keys.Length; i++)
            {
                int key = keys[i];
                int column = KeyLayout.Column(key);
                var (hand, finger, covered) = PlaceKey(column, state);
                placed[i] = new PlacedKey { Key = key, Column = column, Hand = hand, Finger = finger, Covered = covered };
                int row = KeyLayout.Row(key);
                if (row < lowestRow) lowestRow = row;
                if (hand == KeyLayout.LeftHand) leftCount++;
                else rightCount++;
            }

            double uncovered = 0;
            double shape = 0;
            double spread = 0;

            var leftKeys = leftCount > 0 ? new List<int>(leftCount) : new List<int>(0);
            var rightKeys = rightCount > 0 ? new List<int>(rightCount) : new List<int>(0);
            for (int i = 0; i < placed.Length; i++)
            {
                if (placed[i].Hand == KeyLayout.LeftHand) leftKeys.Add(placed[i].Key);
                else rightKeys.Add(placed[i].Key);
            }

            // A hand playing a vertical shape rotates, so its column's finger is not literally the thumb;
            // the slant cost prices that hand instead.
            bool leftRotated = HandShape.IsVerticalShape(leftKeys);
            bool rightRotated = HandShape.IsVerticalShape(rightKeys);

            Span<int> leftColMasks = stackalloc int[KeyLayout.FingerCount];
            Span<int> rightColMasks = stackalloc int[KeyLayout.FingerCount];
            leftColMasks.Clear();
            rightColMasks.Clear();

            for (int i = 0; i < placed.Length; i++)
            {
                PlacedKey p = placed[i];
                bool rotated = p.Hand == KeyLayout.LeftHand ? leftRotated : rightRotated;
                if (KeyLayout.KindOf(p.Finger) == KeyLayout.FingerKind.Thumb && !rotated)
                    shape += ThumbAboveCostPerRow * (KeyLayout.Row(p.Key) - lowestRow);

                if (p.Hand == KeyLayout.LeftHand) leftColMasks[p.Finger] |= 1 << (p.Column + 1);
                else rightColMasks[p.Finger] |= 1 << (p.Column + 1);

                if (!p.Covered) uncovered += UncoveredCost;
            }

            shape += HandShape.HandShapeCost(leftKeys, KeyLayout.LeftHand, state[KeyLayout.LeftHand].ShapeFingers);
            shape += HandShape.HandShapeCost(rightKeys, KeyLayout.RightHand, state[KeyLayout.RightHand].ShapeFingers);
            for (int f = 0; f < KeyLayout.FingerCount; f++)
            {
                int lm = leftColMasks[f];
                if (lm != 0) spread += SpreadCost * (BitOperations.PopCount((uint)lm) - 1);
                int rm = rightColMasks[f];
                if (rm != 0) spread += SpreadCost * (BitOperations.PopCount((uint)rm) - 1);
            }

            // Fingers counted once each for travel: a column chord on one finger is one press.
            int seen = 0;
            int travellingCount = 0;
            for (int i = 0; i < placed.Length; i++)
            {
                int bit = 1 << placed[i].Finger;
                if ((seen & bit) != 0) continue;
                seen |= bit;
                travellingCount++;
            }
            var travelling = new PlacedKey[travellingCount];
            seen = 0;
            int tIdx = 0;
            for (int i = 0; i < placed.Length; i++)
            {
                int bit = 1 << placed[i].Finger;
                if ((seen & bit) != 0) continue;
                seen |= bit;
                travelling[tIdx++] = placed[i];
            }

            return new Placement
            {
                Placed = placed,
                Travelling = travelling,
                LeftChord = leftCount >= 2,
                RightChord = rightCount >= 2,
                Shape = shape,
                Spread = spread,
                Uncovered = uncovered,
            };
        }

        /// <summary>
        /// Each state's path history lives in flat arrays, one slot per state: the last key and time of
        /// every finger, and the last press of each hand and whether it was a chord. Two sets swap between
        /// rows, so the search allocates nothing per row.
        /// </summary>
        private sealed class History
        {
            public short[] LastKey { get; }
            public double[] LastTime { get; }
            public double[] HandLast { get; }
            public byte[] HandChord { get; }

            public History(int count)
            {
                LastKey = new short[count * Columns];
                LastTime = new double[count * Columns];
                HandLast = new double[count * 2];
                HandChord = new byte[count * 2];
                Reset();
            }

            public void Reset()
            {
                Array.Fill(LastKey, (short)-1);
                Array.Fill(LastTime, double.NegativeInfinity);
                Array.Fill(HandLast, double.NegativeInfinity);
                Array.Clear(HandChord);
            }
        }

        /// <summary>Copies state <paramref name="from"/>'s history slot to slot <paramref name="to"/> of <paramref name="target"/>, then records the row's presses.</summary>
        private static void AdvanceHistory(History source, int from, History target, int to, Placement placement, double time)
        {
            Array.Copy(source.LastKey, from * Columns, target.LastKey, to * Columns, Columns);
            Array.Copy(source.LastTime, from * Columns, target.LastTime, to * Columns, Columns);
            int srcHand = from * 2;
            int dstHand = to * 2;
            target.HandLast[dstHand] = source.HandLast[srcHand];
            target.HandLast[dstHand + 1] = source.HandLast[srcHand + 1];
            target.HandChord[dstHand] = source.HandChord[srcHand];
            target.HandChord[dstHand + 1] = source.HandChord[srcHand + 1];

            int dstFingerBase = to * Columns;
            PlacedKey[] placed = placement.Placed;
            for (int i = 0; i < placed.Length; i++)
            {
                PlacedKey p = placed[i];
                target.LastKey[dstFingerBase + p.Finger] = (short)p.Key;
                target.LastTime[dstFingerBase + p.Finger] = time;
                target.HandLast[dstHand + p.Hand] = time;
                target.HandChord[dstHand + p.Hand] = (p.Hand == KeyLayout.LeftHand ? placement.LeftChord : placement.RightChord) ? (byte)1 : (byte)0;
            }
        }

        /// <summary>Travel and hand-repeat cost of a row's placement against the presses in history slot <paramref name="slot"/>.</summary>
        private static double HistoryCost(Placement placement, double time, History history, int slot)
        {
            double cost = 0;
            int baseIndex = slot * Columns;
            short[] lastKeys = history.LastKey;
            double[] lastTimes = history.LastTime;
            PlacedKey[] travelling = placement.Travelling;
            for (int i = 0; i < travelling.Length; i++)
            {
                PlacedKey p = travelling[i];
                int idx = baseIndex + p.Finger;
                int lastKey = lastKeys[idx];
                if (lastKey < 0 || lastKey == p.Key) continue;
                double dt = time - lastTimes[idx];
                if (dt < TravelMs) cost += TravelCost * TravelMs / Math.Max(MinTravelMs, dt);
            }
            int handBase = slot * 2;
            if (placement.LeftChord && history.HandChord[handBase] != 0)
            {
                double dt = time - history.HandLast[handBase];
                if (dt < HandRepeatMs) cost += HandRepeatCost * HandRepeatMs / Math.Max(MinTravelMs, dt);
            }
            if (placement.RightChord && history.HandChord[handBase + 1] != 0)
            {
                double dt = time - history.HandLast[handBase + 1];
                if (dt < HandRepeatMs) cost += HandRepeatCost * HandRepeatMs / Math.Max(MinTravelMs, dt);
            }
            return cost;
        }

        private static Placement[] ResolveRowPlacements(Row row, PlaystyleModel model, Dictionary<ulong, Placement[]> placementCache)
        {
            ulong keyMask = 0UL;
            List<RowNote> notes = row.Notes;
            for (int i = 0; i < notes.Count; i++)
                keyMask |= 1UL << notes[i].KeyIndex;

            if ((keyMask & (keyMask - 1UL)) == 0UL && keyMask != 0UL)
                return model.SingleKeyPlacements[BitOperations.TrailingZeroCount(keyMask)];

            if (placementCache.TryGetValue(keyMask, out Placement[]? cached))
                return cached;

            int keyCount = BitOperations.PopCount(keyMask);
            var keys = new int[keyCount];
            ulong remaining = keyMask;
            int idx = 0;
            while (remaining != 0UL)
            {
                keys[idx++] = BitOperations.TrailingZeroCount(remaining);
                remaining &= remaining - 1UL;
            }

            // Sort keys by character code to match OrderBy(KeyLayout.CharOf).
            for (int i = 1; i < keys.Length; i++)
            {
                int key = keys[i];
                char keyChar = KeyLayout.CharOf(key);
                int j = i - 1;
                while (j >= 0 && KeyLayout.CharOf(keys[j]) > keyChar)
                {
                    keys[j + 1] = keys[j];
                    j--;
                }
                keys[j + 1] = key;
            }

            HandPosture[][] states = model.States;
            var local = new Placement[states.Length];
            for (int s = 0; s < states.Length; s++)
                local[s] = RowPlacement(keys, states[s]);

            placementCache[keyMask] = local;
            return local;
        }

        /// <summary>
        /// The cheapest fingering of a chart's rows (as built by <see cref="Normalization"/>, every note on
        /// a key of the layout) for a playstyle. Returns, per row, the finger of each key, the chord shape
        /// cost under the chosen postures, and the cost of the hand movement into them, plus the path's
        /// total cost.
        /// </summary>
        public static Fingering SolveFingering(IReadOnlyList<Row> rows, Playstyle playstyle)
        {
            var model = playstyle == Playstyle.Thumb ? ThumbModel.Value : IndexModel.Value;
            var scratch = new PlaystyleScratch(model.States.Length);
            return SolveFingeringCore(rows, model, scratch, copyResultArrays: true);
        }

        /// <summary>
        /// Like <see cref="SolveFingering(IReadOnlyList{Row}, Playstyle)"/>, reusing <paramref name="workspace"/>
        /// hand-placement caches and Viterbi buffers across playback speeds. The returned arrays belong to
        /// <paramref name="workspace"/> and stay valid until the same playstyle is solved again.
        /// </summary>
        internal static Fingering SolveFingering(IReadOnlyList<Row> rows, Playstyle playstyle, PostureWorkspace workspace) =>
            workspace.Solve(rows, playstyle);

        private static Fingering SolveFingeringCore(
            IReadOnlyList<Row> rows,
            PlaystyleModel model,
            PlaystyleScratch scratch,
            bool copyResultArrays)
        {
            int n = rows.Count;
            if (n == 0)
                return new Fingering(Array.Empty<int[]>(), Array.Empty<double>(), Array.Empty<double>(), 0);

            HandPosture[][] states = model.States;
            double[] moves = model.Moves;
            double[] away = model.Away;
            int count = states.Length;

            scratch.EnsureRowCapacity(n, count);
            Dictionary<ulong, Placement[]> placementCache = scratch.PlacementCache;
            double[] cost = scratch.Cost;
            double[] nextCost = scratch.NextCost;
            History history = scratch.History;
            History nextHistory = scratch.NextHistory;
            history.Reset();
            double[] urgency = scratch.Urgency;
            int[] candidates = scratch.Candidates;
            short[] backFlat = scratch.BackFlat;
            Placement[][] placements = scratch.Placements;

            for (int i = 0; i < n; i++)
            {
                Row row = rows[i];
                Placement[] local = ResolveRowPlacements(row, model, placementCache);
                placements[i] = local;

                double gap = i > 0 ? Math.Max(1, row.Time - rows[i - 1].Time) : double.PositiveInfinity;
                double speed = Math.Min(MaxShapeSpeedFactor, Math.Max(1.0, Math.Pow(1000 / gap / 4, 0.6)));

                int backOffset = i * count;
                if (i == 0)
                {
                    for (int s = 0; s < count; s++)
                    {
                        Placement lp = local[s];
                        cost[s] = lp.Shape * speed + lp.Spread + lp.Uncovered;
                        AdvanceHistory(history, s, nextHistory, s, lp, row.Time);
                        backFlat[backOffset + s] = -1;
                    }
                    (history, nextHistory) = (nextHistory, history);
                    continue;
                }

                // Predecessors within PruneMargin of the cheapest, cheapest first (ties by state order).
                double minCost = double.PositiveInfinity;
                for (int p = 0; p < count; p++)
                {
                    if (cost[p] < minCost) minCost = cost[p];
                }
                double threshold = minCost + PruneMargin;
                int candidateCount = 0;
                for (int p = 0; p < count; p++)
                {
                    if (cost[p] <= threshold) candidates[candidateCount++] = p;
                }
                for (int a = 1; a < candidateCount; a++)
                {
                    int key = candidates[a];
                    double keyCost = cost[key];
                    int b = a - 1;
                    while (b >= 0 && (cost[candidates[b]] > keyCost || (cost[candidates[b]] == keyCost && candidates[b] > key)))
                    {
                        candidates[b + 1] = candidates[b];
                        b--;
                    }
                    candidates[b + 1] = key;
                }

                double rowTime = row.Time;
                double[] histHandLast = history.HandLast;
                for (int ci = 0; ci < candidateCount; ci++)
                {
                    int p = candidates[ci];
                    int p2 = p * 2;
                    urgency[p2] = ShiftCostPerColumn * ShiftUrgency(rowTime - histHandLast[p2 + KeyLayout.LeftHand]);
                    urgency[p2 + 1] = ShiftCostPerColumn * ShiftUrgency(rowTime - histHandLast[p2 + KeyLayout.RightHand]);
                }

                double seconds = gap / 1000;
                for (int s = 0; s < count; s++)
                {
                    Placement lp = local[s];
                    double best = double.PositiveInfinity;
                    int bestFrom = candidates[0];
                    for (int ci = 0; ci < candidateCount; ci++)
                    {
                        int p = candidates[ci];
                        if (cost[p] >= best) break;
                        int m = (p * count + s) * 2;
                        double total = cost[p] + moves[m] * urgency[p * 2] + moves[m + 1] * urgency[p * 2 + 1] + HistoryCost(lp, rowTime, history, p);
                        if (total < best)
                        {
                            best = total;
                            bestFrom = p;
                        }
                    }
                    nextCost[s] = best + HoldCostPerColumnSecond * away[s] * seconds + (lp.Shape * speed + lp.Spread + lp.Uncovered);
                    backFlat[backOffset + s] = (short)bestFrom;
                    AdvanceHistory(history, bestFrom, nextHistory, s, lp, rowTime);
                }
                (cost, nextCost) = (nextCost, cost);
                (history, nextHistory) = (nextHistory, history);
            }

            // Trace the cheapest path back and read its fingering.
            int[] chosen = scratch.Chosen;
            int last = 0;
            for (int s = 1; s < count; s++)
            {
                if (cost[s] < cost[last]) last = s;
            }
            double totalCost = double.PositiveInfinity;
            for (int s = 0; s < count; s++)
            {
                if (cost[s] < totalCost) totalCost = cost[s];
            }
            for (int i = n - 1; i >= 0; i--)
            {
                chosen[i] = last;
                last = backFlat[i * count + last];
            }

            int[][] fingers = copyResultArrays ? new int[n][] : scratch.Fingers;
            double[] shape = copyResultArrays ? new double[n] : scratch.Shape;
            double[] shift = copyResultArrays ? new double[n] : scratch.Shift;
            double handLastLeft = double.NegativeInfinity;
            double handLastRight = double.NegativeInfinity;
            shift[0] = 0.0;

            for (int i = 0; i < n; i++)
            {
                Placement placement = placements[i][chosen[i]];
                int[] rowFingers = copyResultArrays ? new int[KeyLayout.KeyCount] : fingers[i];
                Array.Fill(rowFingers, -1);
                PlacedKey[] placed = placement.Placed;
                for (int k = 0; k < placed.Length; k++) rowFingers[placed[k].Key] = placed[k].Finger;
                if (copyResultArrays) fingers[i] = rowFingers;
                shape[i] = placement.Shape + placement.Spread;
                if (i > 0)
                {
                    int m = (chosen[i - 1] * count + chosen[i]) * 2;
                    double rowTime = rows[i].Time;
                    shift[i] = ShiftCostPerColumn * (moves[m] * ShiftUrgency(rowTime - handLastLeft)
                        + moves[m + 1] * ShiftUrgency(rowTime - handLastRight));
                }
                double t = rows[i].Time;
                for (int k = 0; k < placed.Length; k++)
                {
                    if (placed[k].Hand == KeyLayout.LeftHand) handLastLeft = t;
                    else handLastRight = t;
                }
            }
            return new Fingering(fingers, shape, shift, totalCost);
        }
    }
}
