using System;
using System.Collections.Generic;
using System.Linq;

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
            public bool[] ChordHands { get; init; } = new bool[2];
            public double Shape { get; init; }
            public double Spread { get; init; }
            public double Uncovered { get; init; }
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

            var away = states.Select(s => (double)(Math.Abs(s[KeyLayout.LeftHand].Shift) + Math.Abs(s[KeyLayout.RightHand].Shift))).ToArray();
            return new PlaystyleModel { States = states.ToArray(), Moves = moves, Away = away };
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
            for (int i = 0; i < keys.Length; i++)
            {
                int column = KeyLayout.Column(keys[i]);
                var (hand, finger, covered) = PlaceKey(column, state);
                placed[i] = new PlacedKey { Key = keys[i], Column = column, Hand = hand, Finger = finger, Covered = covered };
            }

            double uncovered = 0;
            double shape = 0;
            double spread = 0;

            // A hand playing a vertical shape rotates, so its column's finger is not literally the thumb;
            // the slant cost prices that hand instead.
            int lowestRow = placed.Min(p => KeyLayout.Row(p.Key));
            var keysOfHand = new List<int>[2];
            var rotated = new bool[2];
            for (int hand = 0; hand < 2; hand++)
            {
                keysOfHand[hand] = placed.Where(p => p.Hand == hand).Select(p => p.Key).ToList();
                rotated[hand] = HandShape.IsVerticalShape(keysOfHand[hand]);
            }
            foreach (var p in placed)
            {
                if (KeyLayout.KindOf(p.Finger) != KeyLayout.FingerKind.Thumb || rotated[p.Hand]) continue;
                shape += ThumbAboveCostPerRow * (KeyLayout.Row(p.Key) - lowestRow);
            }

            for (int hand = 0; hand < 2; hand++)
            {
                shape += HandShape.HandShapeCost(keysOfHand[hand], hand, state[hand].ShapeFingers);
                var columnsByFinger = new Dictionary<int, HashSet<int>>();
                foreach (var p in placed.Where(p => p.Hand == hand))
                {
                    if (!columnsByFinger.TryGetValue(p.Finger, out var set)) columnsByFinger[p.Finger] = set = new HashSet<int>();
                    set.Add(p.Column);
                }
                foreach (var set in columnsByFinger.Values) spread += SpreadCost * (set.Count - 1);
            }
            foreach (var p in placed)
            {
                if (!p.Covered) uncovered += UncoveredCost;
            }

            // Fingers counted once each for travel: a column chord on one finger is one press.
            var travelling = new List<PlacedKey>();
            int seen = 0;
            foreach (var p in placed)
            {
                if ((seen & (1 << p.Finger)) != 0) continue;
                seen |= 1 << p.Finger;
                travelling.Add(p);
            }

            var chordHands = new bool[2];
            for (int hand = 0; hand < 2; hand++) chordHands[hand] = keysOfHand[hand].Count >= 2;

            return new Placement
            {
                Placed = placed,
                Travelling = travelling.ToArray(),
                ChordHands = chordHands,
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
                Array.Fill(LastKey, (short)-1);
                LastTime = new double[count * Columns];
                Array.Fill(LastTime, double.NegativeInfinity);
                HandLast = new double[count * 2];
                Array.Fill(HandLast, double.NegativeInfinity);
                HandChord = new byte[count * 2];
            }
        }

        /// <summary>Copies state <paramref name="from"/>'s history slot to slot <paramref name="to"/> of <paramref name="target"/>, then records the row's presses.</summary>
        private static void AdvanceHistory(History source, int from, History target, int to, Placement placement, double time)
        {
            Array.Copy(source.LastKey, from * Columns, target.LastKey, to * Columns, Columns);
            Array.Copy(source.LastTime, from * Columns, target.LastTime, to * Columns, Columns);
            for (int hand = 0; hand < 2; hand++)
            {
                target.HandLast[to * 2 + hand] = source.HandLast[from * 2 + hand];
                target.HandChord[to * 2 + hand] = source.HandChord[from * 2 + hand];
            }
            foreach (var p in placement.Placed)
            {
                target.LastKey[to * Columns + p.Finger] = (short)p.Key;
                target.LastTime[to * Columns + p.Finger] = time;
                target.HandLast[to * 2 + p.Hand] = time;
                target.HandChord[to * 2 + p.Hand] = placement.ChordHands[p.Hand] ? (byte)1 : (byte)0;
            }
        }

        /// <summary>Travel and hand-repeat cost of a row's placement against the presses in history slot <paramref name="slot"/>.</summary>
        private static double HistoryCost(Placement placement, double time, History history, int slot)
        {
            double cost = 0;
            int baseIndex = slot * Columns;
            foreach (var p in placement.Travelling)
            {
                int lastKey = history.LastKey[baseIndex + p.Finger];
                if (lastKey < 0 || lastKey == p.Key) continue;
                double dt = time - history.LastTime[baseIndex + p.Finger];
                if (dt < TravelMs) cost += TravelCost * TravelMs / Math.Max(MinTravelMs, dt);
            }
            for (int hand = 0; hand < 2; hand++)
            {
                if (!placement.ChordHands[hand]) continue;
                if (history.HandChord[slot * 2 + hand] == 0) continue;
                double dt = time - history.HandLast[slot * 2 + hand];
                if (dt < HandRepeatMs) cost += HandRepeatCost * HandRepeatMs / Math.Max(MinTravelMs, dt);
            }
            return cost;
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
            var states = model.States;
            var moves = model.Moves;
            var away = model.Away;
            int count = states.Length;
            int n = rows.Count;
            var back = new short[n][];
            var placements = new Placement[n][];

            // Row-local costs depend only on the row's key set and the state, so repeated chords reuse them.
            var placementCache = new Dictionary<string, Placement[]>();
            var cost = new double[count];
            var nextCost = new double[count];
            var history = new History(count);
            var nextHistory = new History(count);
            var urgency = new double[count * 2];
            var candidates = new List<int>(count);

            for (int i = 0; i < n; i++)
            {
                var row = rows[i];
                int[] keys = row.Notes.Select(note => note.KeyIndex).Distinct().OrderBy(KeyLayout.CharOf).ToArray();
                string signature = new string(keys.Select(KeyLayout.CharOf).ToArray());
                if (!placementCache.TryGetValue(signature, out var local))
                {
                    local = states.Select(state => RowPlacement(keys, state)).ToArray();
                    placementCache[signature] = local;
                }
                placements[i] = local;

                double gap = i > 0 ? Math.Max(1, row.Time - rows[i - 1].Time) : double.PositiveInfinity;
                double speed = Math.Min(MaxShapeSpeedFactor, Math.Max(1.0, Math.Pow(1000 / gap / 4, 0.6)));

                double LocalCost(int s) => local[s].Shape * speed + local[s].Spread + local[s].Uncovered;

                if (i == 0)
                {
                    for (int s = 0; s < count; s++)
                    {
                        cost[s] = LocalCost(s);
                        AdvanceHistory(history, s, nextHistory, s, local[s], row.Time);
                    }
                    (history, nextHistory) = (nextHistory, history);
                    back[i] = new short[count];
                    Array.Fill(back[i], (short)-1);
                    continue;
                }

                // Predecessors within PruneMargin of the cheapest, cheapest first (ties by state order).
                double minCost = double.PositiveInfinity;
                for (int p = 0; p < count; p++) minCost = Math.Min(minCost, cost[p]);
                candidates.Clear();
                for (int p = 0; p < count; p++)
                {
                    if (cost[p] <= minCost + PruneMargin) candidates.Add(p);
                }
                var costRef = cost;
                candidates.Sort((a, b) =>
                {
                    int c = costRef[a].CompareTo(costRef[b]);
                    return c != 0 ? c : a.CompareTo(b);
                });
                foreach (int p in candidates)
                {
                    urgency[p * 2] = ShiftCostPerColumn * ShiftUrgency(row.Time - history.HandLast[p * 2 + KeyLayout.LeftHand]);
                    urgency[p * 2 + 1] = ShiftCostPerColumn * ShiftUrgency(row.Time - history.HandLast[p * 2 + KeyLayout.RightHand]);
                }

                double seconds = gap / 1000;
                var pointers = new short[count];
                for (int s = 0; s < count; s++)
                {
                    double best = double.PositiveInfinity;
                    int bestFrom = candidates[0];
                    foreach (int p in candidates)
                    {
                        if (cost[p] >= best) break;
                        int m = (p * count + s) * 2;
                        double total = cost[p] + moves[m] * urgency[p * 2] + moves[m + 1] * urgency[p * 2 + 1] + HistoryCost(local[s], row.Time, history, p);
                        if (total < best)
                        {
                            best = total;
                            bestFrom = p;
                        }
                    }
                    nextCost[s] = best + HoldCostPerColumnSecond * away[s] * seconds + LocalCost(s);
                    pointers[s] = (short)bestFrom;
                    AdvanceHistory(history, bestFrom, nextHistory, s, local[s], row.Time);
                }
                (cost, nextCost) = (nextCost, cost);
                (history, nextHistory) = (nextHistory, history);
                back[i] = pointers;
            }

            // Trace the cheapest path back and read its fingering.
            var chosen = new int[n];
            int last = 0;
            for (int s = 1; s < count; s++)
            {
                if (cost[s] < cost[last]) last = s;
            }
            double totalCost = double.PositiveInfinity;
            foreach (double c in cost) totalCost = Math.Min(totalCost, c);
            for (int i = n - 1; i >= 0; i--)
            {
                chosen[i] = last;
                last = back[i][last];
            }

            var fingers = new int[n][];
            var shape = new double[n];
            var shift = new double[n];
            var handLast = new[] { double.NegativeInfinity, double.NegativeInfinity };
            for (int i = 0; i < n; i++)
            {
                var placement = placements[i][chosen[i]];
                var rowFingers = new int[KeyLayout.KeyCount];
                Array.Fill(rowFingers, -1);
                foreach (var p in placement.Placed) rowFingers[p.Key] = p.Finger;
                fingers[i] = rowFingers;
                shape[i] = placement.Shape + placement.Spread;
                if (i > 0)
                {
                    int m = (chosen[i - 1] * count + chosen[i]) * 2;
                    shift[i] = ShiftCostPerColumn * (moves[m] * ShiftUrgency(rows[i].Time - handLast[KeyLayout.LeftHand])
                        + moves[m + 1] * ShiftUrgency(rows[i].Time - handLast[KeyLayout.RightHand]));
                }
                foreach (var p in placement.Placed) handLast[p.Hand] = rows[i].Time;
            }
            return new Fingering(fingers, shape, shift, n > 0 ? totalCost : 0);
        }
    }
}
