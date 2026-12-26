using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;

namespace OpenRT.Formats.Importers
{
    /// <summary>
    /// The length of a slider's path as osu!lazer measures it. Ported from <c>SliderPath</c> and
    /// <c>ConvertHitObjectParser</c> of osu! (https://github.com/ppy/osu) and <c>PathApproximator</c> and
    /// <c>CircularArcProperties</c> of osu!framework (https://github.com/ppy/osu-framework), Copyright (c) ppy Pty Ltd,
    /// MIT license (CREDITS.md). The single precision arithmetic is theirs, so that the lengths come out the same.
    /// </summary>
    internal static class ManiaSliderPath
    {
        // Files osu!lazer writes itself keep fractions of positions and follow its own rules for curves.
        internal const int FirstLazerVersion = 128;

        internal const float MaxCoordinate = 131072;

        // The work of measuring a curve grows with the square of its points, and a file can hold any number of them, so a
        // made-up one could keep the library reading for hours or fill the memory. The paths of real maps have a few dozen
        // points, and all of a chart's together take under a million steps.

        /// <summary>The most points and curve letters of one path.</summary>
        internal const int MaxPathParts = 1000;

        /// <summary>The most steps that measuring the paths of one chart may take; a step is about one point worked out.</summary>
        internal const long MaxSteps = 50_000_000;

        private const float BezierTolerance = 0.25f;
        private const float CircularArcTolerance = 0.1f;
        private const float AlmostZero = 1e-3f;
        private const int CatmullDetail = 50;
        private const int MaxArcPoints = 1000;

        private enum Curve { Linear, PerfectCurve, Catmull, BSpline }

        private readonly record struct CurveType(Curve Curve, int? Degree = null);

        private record struct ControlPoint(Vector2 Position, CurveType? Type);

        /// <summary>
        /// The length of the path written as <paramref name="path"/> (<c>B|x:y|x:y</c>) from the object at
        /// <paramref name="head"/>, cut or stretched to <paramref name="writtenLength"/> where the file writes one.
        /// Null where osu! cannot read the path. <paramref name="stepsLeft"/> is what is left of the chart's
        /// <see cref="MaxSteps"/>, and the steps of this path are taken from it.
        /// </summary>
        /// <exception cref="InvalidDataException">The path has too many points, or no steps are left for it.</exception>
        public static double? Length(string path, Vector2 head, double? writtenLength, int version, ref long stepsLeft)
        {
            var points = ControlPoints(path, head, version);
            return points == null ? null : MeasuredLength(Flatten(points, ref stepsLeft), writtenLength);
        }

        private static void Spend(ref long stepsLeft, long steps)
        {
            stepsLeft -= steps;
            if (stepsLeft < 0)
                throw new InvalidDataException("ERR_IMPORT_CHART_TOO_LARGE: the slider paths take too many steps to measure.");
        }

        private static List<ControlPoint>? ControlPoints(string path, Vector2 head, int version)
        {
            // Counted before the path is taken apart, which alone would take a long path's size many times over.
            if (path.AsSpan().Count('|') >= MaxPathParts)
                throw new InvalidDataException($"ERR_IMPORT_CHART_TOO_LARGE: a slider path has more than {MaxPathParts} points.");

            var positions = new List<Vector2>();
            var segments = new List<(CurveType Type, int Start)>();
            foreach (string token in path.Split('|'))
            {
                if (token.Length == 0) return null;
                if (char.IsLetter(token[0]))
                {
                    segments.Add((TypeOf(token), positions.Count));
                    // The head itself opens the first curve.
                    if (positions.Count == 0) positions.Add(Vector2.Zero);
                }
                else
                {
                    string[] xy = token.Split(':', 3);
                    if (xy.Length < 2 || Coordinate(xy[0]) is not { } x || Coordinate(xy[1]) is not { } y) return null;
                    var position = version >= FirstLazerVersion ? new Vector2(x, y) : new Vector2((int)x, (int)y);
                    positions.Add(position - head);
                }
            }

            var points = new List<ControlPoint>(positions.Count);
            for (int i = 0; i < segments.Count; i++)
            {
                int start = segments[i].Start;
                bool last = i == segments.Count - 1;
                int end = last ? positions.Count : segments[i + 1].Start;
                Vector2? next = last || end >= positions.Count ? null : positions[end];
                if (end <= start) return null;
                AddCurve(points, segments[i].Type, positions, start, end - start, next, version);
            }
            return points;
        }

        internal static float? Coordinate(string text) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && Math.Abs(value) <= MaxCoordinate
                ? value
                : null;

        private static CurveType TypeOf(string token) => token[0] switch
        {
            'B' => token.Length > 1 && int.TryParse(token.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int degree) && degree > 0
                ? new CurveType(Curve.BSpline, degree)
                : new CurveType(Curve.BSpline),
            'L' => new CurveType(Curve.Linear),
            'P' => new CurveType(Curve.PerfectCurve),
            _ => new CurveType(Curve.Catmull)
        };

        // One typed curve as control points: a point written twice in a row ends a curve and starts another of the type.
        private static void AddCurve(
            List<ControlPoint> into,
            CurveType type,
            List<Vector2> positions,
            int first,
            int count,
            Vector2? next,
            int version)
        {
            var vertices = new ControlPoint[count];
            for (int i = 0; i < count; i++) vertices[i] = new ControlPoint(positions[first + i], null);

            if (type.Curve == Curve.PerfectCurve)
            {
                int length = count + (next == null ? 0 : 1);
                if (version < FirstLazerVersion)
                {
                    if (length != 3)
                        type = new CurveType(Curve.BSpline);
                    else if (InOneLine(vertices[0].Position, vertices[1].Position, next ?? vertices[2].Position))
                        type = new CurveType(Curve.Linear);
                }
                else if (length > 3)
                {
                    type = new CurveType(Curve.BSpline);
                }
            }
            vertices[0].Type = type;

            int start = 0, end = 0;
            while (++end < count)
            {
                if (vertices[end].Position != vertices[end - 1].Position) continue;
                if (type.Curve == Curve.Catmull && end > 1 && version < FirstLazerVersion) continue;
                if (end == count - 1) continue;

                vertices[end - 1].Type = type;
                into.AddRange(vertices.AsSpan(start, end - start));
                start = end + 1;
            }
            if (start < end) into.AddRange(vertices.AsSpan(start, end - start));
        }

        private static bool InOneLine(Vector2 a, Vector2 b, Vector2 c) =>
            Math.Abs((b.Y - a.Y) * (c.X - a.X) - (b.X - a.X) * (c.Y - a.Y)) <= AlmostZero;

        private static List<Vector2> Flatten(List<ControlPoint> points, ref long stepsLeft)
        {
            var path = new List<Vector2>();
            var vertices = new Vector2[points.Count];
            for (int i = 0; i < points.Count; i++) vertices[i] = points[i].Position;

            int start = 0;
            for (int i = 0; i < points.Count; i++)
            {
                if (points[i].Type == null && i < points.Count - 1) continue;

                var segment = vertices.AsSpan(start, i - start + 1);
                if (segment.Length == 1)
                {
                    path.Add(segment[0]);
                }
                else
                {
                    var part = FlattenCurve(segment, points[start].Type ?? new CurveType(Curve.Linear), ref stepsLeft);
                    bool repeated = path.Count > 0 && part.Count > 0 && path[^1] == part[0];
                    for (int j = repeated ? 1 : 0; j < part.Count; j++) path.Add(part[j]);
                }
                start = i;
            }
            return path;
        }

        private static List<Vector2> FlattenCurve(ReadOnlySpan<Vector2> points, CurveType type, ref long stepsLeft)
        {
            switch (type.Curve)
            {
                case Curve.Linear:
                    return new List<Vector2>(points.ToArray());

                case Curve.PerfectCurve when points.Length == 3 && Arc(points) is { } arc:
                    Spend(ref stepsLeft, arc.Count);
                    return arc;

                case Curve.Catmull:
                    Spend(ref stepsLeft, points.Length * CatmullDetail * 2L);
                    return Catmull(points);
            }
            return BSpline(points, type.Degree ?? points.Length, ref stepsLeft);
        }

        // Null where three points make no arc worth drawing, which leaves them to a Bezier curve.
        private static List<Vector2>? Arc(ReadOnlySpan<Vector2> points)
        {
            Vector2 a = points[0], b = points[1], c = points[2];
            if (InOneLine(a, b, c)) return null;

            float d = 2 * (a.X * (b - c).Y + b.X * (c - a).Y + c.X * (a - b).Y);
            float aSq = a.LengthSquared(), bSq = b.LengthSquared(), cSq = c.LengthSquared();
            var centre = new Vector2(
                aSq * (b - c).Y + bSq * (c - a).Y + cSq * (a - b).Y,
                aSq * (c - b).X + bSq * (a - c).X + cSq * (b - a).X) / d;

            Vector2 fromA = a - centre, fromC = c - centre;
            float radius = fromA.Length();
            double thetaStart = Math.Atan2(fromA.Y, fromA.X);
            double thetaEnd = Math.Atan2(fromC.Y, fromC.X);
            while (thetaEnd < thetaStart) thetaEnd += 2 * Math.PI;

            double direction = 1;
            double thetaRange = thetaEnd - thetaStart;
            Vector2 across = c - a;
            across = new Vector2(across.Y, -across.X);
            if (Vector2.Dot(across, b - a) < 0)
            {
                direction = -direction;
                thetaRange = 2 * Math.PI - thetaRange;
            }

            int count = 2 * radius <= CircularArcTolerance
                ? 2
                : Math.Max(2, (int)Math.Ceiling(thetaRange / (2 * Math.Acos(1 - CircularArcTolerance / radius))));
            if (count >= MaxArcPoints) return null;

            var output = new List<Vector2>(count);
            for (int i = 0; i < count; i++)
            {
                double theta = thetaStart + direction * ((double)i / (count - 1)) * thetaRange;
                output.Add(centre + new Vector2((float)Math.Cos(theta), (float)Math.Sin(theta)) * radius);
            }
            return output;
        }

        private static List<Vector2> Catmull(ReadOnlySpan<Vector2> points)
        {
            var output = new List<Vector2>((points.Length - 1) * CatmullDetail * 2);
            for (int i = 0; i < points.Length - 1; i++)
            {
                Vector2 v1 = i > 0 ? points[i - 1] : points[i];
                Vector2 v2 = points[i];
                Vector2 v3 = points[i + 1];
                Vector2 v4 = i < points.Length - 2 ? points[i + 2] : v3 + v3 - v2;
                for (int c = 0; c < CatmullDetail; c++)
                {
                    output.Add(CatmullPoint(v1, v2, v3, v4, (float)c / CatmullDetail));
                    output.Add(CatmullPoint(v1, v2, v3, v4, (float)(c + 1) / CatmullDetail));
                }
            }
            return output;
        }

        private static Vector2 CatmullPoint(Vector2 v1, Vector2 v2, Vector2 v3, Vector2 v4, float t)
        {
            float t2 = t * t;
            float t3 = t * t2;
            return new Vector2(
                0.5f * (2f * v2.X + (-v1.X + v3.X) * t + (2f * v1.X - 5f * v2.X + 4f * v3.X - v4.X) * t2 + (-v1.X + 3f * v2.X - 3f * v3.X + v4.X) * t3),
                0.5f * (2f * v2.Y + (-v1.Y + v3.Y) * t + (2f * v1.Y - 5f * v2.Y + 4f * v3.Y - v4.Y) * t2 + (-v1.Y + 3f * v2.Y - 3f * v3.Y + v4.Y) * t3));
        }

        // A B-spline of the given degree, split into Bezier curves that are halved until each is flat enough.
        private static List<Vector2> BSpline(ReadOnlySpan<Vector2> controlPoints, int degree, ref long stepsLeft)
        {
            int pointCount = controlPoints.Length - 1;
            degree = Math.Min(degree, pointCount);
            // What taking the spline apart costs, spent before it is done.
            Spend(ref stepsLeft, (long)(pointCount - degree) * degree * degree);
            var toFlatten = BezierCurves(controlPoints, degree);
            var freeBuffers = new Stack<Vector2[]>();
            var output = new List<Vector2>();
            var buffer1 = new Vector2[degree + 1];
            var buffer2 = new Vector2[degree * 2 + 1];

            while (toFlatten.Count > 0)
            {
                Vector2[] parent = toFlatten.Pop();
                // Halving a curve, or writing out a flat one, takes a step for every pair of its points.
                Spend(ref stepsLeft, (degree + 1L) * (degree + 1));
                if (IsFlat(parent))
                {
                    Approximate(parent, output, buffer1, buffer2, degree + 1);
                    freeBuffers.Push(parent);
                    continue;
                }

                Vector2[] right = freeBuffers.Count > 0 ? freeBuffers.Pop() : new Vector2[degree + 1];
                Subdivide(parent, buffer2, right, buffer1, degree + 1);
                Array.Copy(buffer2, parent, degree + 1);
                toFlatten.Push(right);
                toFlatten.Push(parent);
            }

            output.Add(controlPoints[pointCount]);
            return output;
        }

        // The Bezier curves of a B-spline, the first one on top.
        private static Stack<Vector2[]> BezierCurves(ReadOnlySpan<Vector2> controlPoints, int degree)
        {
            var curves = new Stack<Vector2[]>();
            int pointCount = controlPoints.Length - 1;
            var points = controlPoints.ToArray();
            if (degree == pointCount)
            {
                curves.Push(points);
                return curves;
            }

            for (int i = 0; i < pointCount - degree; i++)
            {
                var curve = new Vector2[degree + 1];
                curve[0] = points[i];
                // Boehm's algorithm, which inserts the knot degree - 1 times.
                for (int j = 0; j < degree - 1; j++)
                {
                    curve[j + 1] = points[i + 1];
                    for (int k = 1; k < degree - j; k++)
                    {
                        int l = Math.Min(k, pointCount - degree - i);
                        points[i + k] = (l * points[i + k] + points[i + k + 1]) / (l + 1);
                    }
                }
                curve[degree] = points[i + 1];
                curves.Push(curve);
            }
            curves.Push(points[(pointCount - degree)..]);
            return new Stack<Vector2[]>(curves);
        }

        private static bool IsFlat(Vector2[] points)
        {
            for (int i = 1; i < points.Length - 1; i++)
            {
                if ((points[i - 1] - 2 * points[i] + points[i + 1]).LengthSquared() > BezierTolerance * BezierTolerance * 4)
                    return false;
            }
            return true;
        }

        // De Casteljau's algorithm: the two halves of a Bezier curve, each with as many control points as the whole.
        private static void Subdivide(Vector2[] points, Vector2[] left, Vector2[] right, Vector2[] midpoints, int count)
        {
            for (int i = 0; i < count; i++) midpoints[i] = points[i];
            for (int i = 0; i < count; i++)
            {
                left[i] = midpoints[0];
                right[count - i - 1] = midpoints[count - i - 1];
                for (int j = 0; j < count - i - 1; j++) midpoints[j] = (midpoints[j] + midpoints[j + 1]) * 0.5f;
            }
        }

        private static void Approximate(Vector2[] points, List<Vector2> output, Vector2[] right, Vector2[] left, int count)
        {
            Subdivide(points, left, right, right, count);
            for (int i = 0; i < count - 1; ++i) left[count + i] = right[i + 1];
            output.Add(points[0]);
            for (int i = 1; i < count - 1; ++i)
            {
                int index = 2 * i;
                output.Add(0.25f * (left[index - 1] + 2 * left[index] + left[index + 1]));
            }
        }

        private static double MeasuredLength(List<Vector2> path, double? writtenLength)
        {
            double calculated = 0;
            var cumulative = new List<double> { 0 };
            for (int i = 0; i < path.Count - 1; i++)
            {
                calculated += (path[i + 1] - path[i]).Length();
                cumulative.Add(calculated);
            }
            if (writtenLength is not { } written || calculated == written) return calculated;

            // As in osu!, a path that ends on a doubled point is not stretched.
            if (path.Count >= 2 && path[^1] == path[^2] && written > calculated) return calculated;

            cumulative.RemoveAt(cumulative.Count - 1);
            int end = path.Count - 1;
            if (calculated > written)
            {
                while (cumulative.Count > 0 && cumulative[^1] >= written)
                {
                    cumulative.RemoveAt(cumulative.Count - 1);
                    end--;
                }
            }
            return end <= 0 ? 0 : written;
        }
    }
}
