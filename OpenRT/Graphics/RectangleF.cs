using System;
using System.Numerics;

namespace OpenRT.Graphics
{
    public readonly struct RectangleF : IEquatable<RectangleF>
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Width;
        public readonly float Height;

        public float Left => X;
        public float Top => Y;
        public float Right => X + Width;
        public float Bottom => Y + Height;

        public Vector2 Position => new(X, Y);
        public Vector2 Size => new(Width, Height);

        public RectangleF(float x, float y, float width, float height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public bool Contains(Vector2 point) =>
            point.X >= X && point.X <= Right && point.Y >= Y && point.Y <= Bottom;

        public RectangleF Intersect(RectangleF other)
        {
            float newX = Math.Max(X, other.X);
            float newY = Math.Max(Y, other.Y);
            float newRight = Math.Min(Right, other.Right);
            float newBottom = Math.Min(Bottom, other.Bottom);

            return new RectangleF(newX, newY, Math.Max(0, newRight - newX), Math.Max(0, newBottom - newY));
        }

        public bool Equals(RectangleF other) =>
            X.Equals(other.X) && Y.Equals(other.Y) && Width.Equals(other.Width) && Height.Equals(other.Height);

        public override bool Equals(object? obj) => obj is RectangleF other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(X, Y, Width, Height);
    }
}
