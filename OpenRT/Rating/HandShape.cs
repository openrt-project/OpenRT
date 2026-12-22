using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenRT.Rating
{
    /// <summary>A finger of a hand posture with the columns it covers (its home columns).</summary>
    internal sealed class ShapeFinger
    {
        public KeyLayout.FingerKind Kind { get; }
        public int[] Columns { get; }

        public ShapeFinger(KeyLayout.FingerKind kind, int[] columns)
        {
            Kind = kind;
            Columns = columns;
        }
    }

    /// <summary>
    /// Chord shapes: what one hand does to press several keys at once.
    ///
    /// On a staggered keyboard a column runs down and to the right, which follows the left hand's
    /// natural angle and runs against the right hand's. A hand pressing a vertical shape (two keys in
    /// one column, or a line over all three rows) must align with it, so its key pairs are priced by
    /// their slant relative to the hand: cheapest along the hand's angle (half a key per row down-right
    /// for the left hand, down-left for the right), dearer straight down, dearest against it
    /// ("inverted"). Any other multi-row hand shape is pressed by reaching: fingers take the keys in
    /// left-to-right order, and each pays its sideways stretch from its home column plus the comfort of
    /// its row (a thumb on the top row or a middle finger curled to the bottom row is awkward). Keys on
    /// one row, or a single key, cost nothing.
    /// </summary>
    internal static class HandShape
    {
        private const double NaturalSlant = 0.5;
        private const double SlantCostNatural = 1.0;
        private const double SlantCostStraight = 3.0;
        private const double SlantCostMax = 9.0;

        // Per key of slant beyond the natural angle: a stretch.
        private const double WideSlantCost = 0.5;

        // A pair spanning the top and bottom rows.
        private const double TwoRowPairFactor = 1.5;

        // Below the natural angle the slant cost rises linearly through straight down and past it.
        private const double SlantCostSlope = (SlantCostStraight - SlantCostNatural) / NaturalSlant;

        // Per column a finger reaches sideways from its home column.
        private const double ReachStretchLinear = 1.0;
        private const double ReachStretchQuadratic = 0.5;

        // The thumb tucks under the fingers more easily than a finger stretches sideways: one column
        // costs 1, two 3, three 6.
        private const double TuckStretchLinear = 0.5;
        private const double TuckStretchQuadratic = 0.5;

        // Comfort cost of pressing a row with a finger kind: [kind][row + 1] for bottom, home, top.
        private static readonly double[][] RowComfort =
        {
            new[] { 0.5, 0.0, 1.0 },   // pinky
            new[] { 1.0, 0.0, 0.25 },  // ring
            new[] { 2.5, 0.0, 0.0 },   // middle
            new[] { 0.5, 0.0, 0.5 },   // index
            new[] { 0.0, 1.5, 4.0 },   // thumb
        };

        private static double Comfort(KeyLayout.FingerKind kind, int row) => RowComfort[(int)kind][row + 1];

        /// <summary>Cost of one key pair on different rows of one hand; slant is in keys per row, positive along the hand's angle.</summary>
        private static double PairCost(double slant, int rowsApart)
        {
            double perRow = slant >= NaturalSlant
                ? SlantCostNatural + WideSlantCost * (slant - NaturalSlant)
                : Math.Min(SlantCostMax, SlantCostStraight - SlantCostSlope * slant);
            return rowsApart >= 2 ? perRow * TwoRowPairFactor : perRow;
        }

        /// <summary>Slant cost of keys one hand presses together: every pair on different rows, by its slant.</summary>
        public static double SlantShapeCost(IReadOnlyList<int> keys, int hand)
        {
            double cost = 0;
            for (int i = 0; i < keys.Count; i++)
            {
                for (int j = i + 1; j < keys.Count; j++)
                {
                    int upper = KeyLayout.Row(keys[i]) > KeyLayout.Row(keys[j]) ? keys[i] : keys[j];
                    int lower = KeyLayout.Row(keys[i]) > KeyLayout.Row(keys[j]) ? keys[j] : keys[i];
                    int rowsApart = KeyLayout.Row(upper) - KeyLayout.Row(lower);
                    if (rowsApart == 0) continue;
                    double rightward = (KeyLayout.X(lower) - KeyLayout.X(upper)) / rowsApart;
                    cost += PairCost(hand == KeyLayout.LeftHand ? rightward : -rightward, rowsApart);
                }
            }
            return cost;
        }

        private static double StretchCost(int columns) => ReachStretchLinear * columns + ReachStretchQuadratic * columns * columns;

        /// <summary>
        /// Reach cost of keys one hand presses together: the cheapest assignment of the hand's fingers in
        /// left-to-right order. <paramref name="fingers"/> are sorted left to right.
        /// </summary>
        private static double ReachShapeCost(IReadOnlyList<int> keys, IReadOnlyList<ShapeFinger> fingers)
        {
            var ordered = keys.OrderBy(KeyLayout.X).ToArray();
            if (ordered.Length > fingers.Count) return double.PositiveInfinity;

            double best = double.PositiveInfinity;
            Assign(ordered, fingers, 0, 0, 0, ref best);
            return best;
        }

        private static void Assign(int[] ordered, IReadOnlyList<ShapeFinger> fingers, int keyIndex, int firstFinger, double cost, ref double best)
        {
            if (cost >= best) return;
            if (keyIndex == ordered.Length)
            {
                best = cost;
                return;
            }

            int key = ordered[keyIndex];
            for (int f = firstFinger; f <= fingers.Count - (ordered.Length - keyIndex); f++)
            {
                int reach = int.MaxValue;
                foreach (int column in fingers[f].Columns) reach = Math.Min(reach, Math.Abs(KeyLayout.Column(key) - column));
                Assign(ordered, fingers, keyIndex + 1, f + 1, cost + StretchCost(reach) + Comfort(fingers[f].Kind, KeyLayout.Row(key)), ref best);
            }
        }

        /// <summary>
        /// Whether keys one hand presses together form a vertical shape (two keys in one column, or a line
        /// over all three rows), which the hand plays rotated, several fingers stacked along it.
        /// </summary>
        public static bool IsVerticalShape(IReadOnlyList<int> keys)
        {
            if (keys.Count < 2) return false;
            return keys.Select(KeyLayout.Row).Distinct().Count() == 3
                || keys.Select(KeyLayout.Column).Distinct().Count() < keys.Count;
        }

        /// <summary>Shape cost of keys pressed without a tucked thumb: slant if vertical, 0 on one row, else reach.</summary>
        private static double PlainShapeCost(IReadOnlyList<int> keys, int hand, IReadOnlyList<ShapeFinger> fingers)
        {
            if (keys.Count < 2) return 0;
            if (IsVerticalShape(keys)) return SlantShapeCost(keys, hand);
            if (keys.Select(KeyLayout.Row).Distinct().Count() == 1) return 0;
            return ReachShapeCost(keys, fingers);
        }

        /// <summary>
        /// Shape cost of keys one hand presses together: slant for a vertical shape, reach for other
        /// multi-row shapes, 0 on one row, or cheaper with the thumb tucked under. The thumb may tuck under
        /// the fingers to take a key on the hand's lowest row, wherever it is ([qwerd]: thumb on d), when
        /// the remaining keys form no vertical shape themselves; [ujm] stays a rotated column, since u and
        /// j still share one. <paramref name="fingers"/> are sorted left to right.
        /// </summary>
        public static double HandShapeCost(IReadOnlyList<int> keys, int hand, IReadOnlyList<ShapeFinger> fingers)
        {
            if (keys.Count < 2) return 0;
            double best = PlainShapeCost(keys, hand, fingers);

            ShapeFinger? thumb = fingers.FirstOrDefault(f => f.Kind == KeyLayout.FingerKind.Thumb);
            if (thumb == null) return best;

            var others = fingers.Where(f => !ReferenceEquals(f, thumb)).ToList();
            int lowestRow = keys.Min(KeyLayout.Row);
            for (int i = 0; i < keys.Count; i++)
            {
                int tucked = keys[i];
                if (KeyLayout.Row(tucked) != lowestRow) continue;

                var rest = new List<int>(keys.Count - 1);
                for (int j = 0; j < keys.Count; j++)
                {
                    if (j != i) rest.Add(keys[j]);
                }
                if (IsVerticalShape(rest)) continue;

                int columns = int.MaxValue;
                foreach (int column in thumb.Columns) columns = Math.Min(columns, Math.Abs(KeyLayout.Column(tucked) - column));
                double tuck = TuckStretchLinear * columns + TuckStretchQuadratic * columns * columns + Comfort(KeyLayout.FingerKind.Thumb, KeyLayout.Row(tucked));
                best = Math.Min(best, tuck + PlainShapeCost(rest, hand, others));
            }
            return best;
        }
    }
}
