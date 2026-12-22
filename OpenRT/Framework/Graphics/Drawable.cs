using System;
using System.Numerics;
using OpenRT.Graphics;

namespace OpenRT.Framework.Graphics
{
    public abstract class Drawable : IDisposable
    {
        public Vector2 Position { get; set; } = Vector2.Zero;
        public float X { get => Position.X; set => Position = new Vector2(value, Position.Y); }
        public float Y { get => Position.Y; set => Position = new Vector2(Position.X, value); }

        public Vector2 Size { get; set; } = Vector2.Zero;
        public float Width { get => Size.X; set => Size = new Vector2(value, Size.Y); }
        public float Height { get => Size.Y; set => Size = new Vector2(Size.X, value); }

        public Vector2 Scale { get; set; } = Vector2.One;
        public float Rotation { get; set; } = 0f;
        public float Alpha { get; set; } = 1.0f;
        public Colour4 Colour { get; set; } = Colour4.White;

        public Anchor Anchor { get; set; } = Anchor.TopLeft;
        public Anchor Origin { get; set; } = Anchor.TopLeft;
        public Axes RelativeSizeAxes { get; set; } = Axes.None;
        public Axes RelativePositionAxes { get; set; } = Axes.None;
        public MarginPadding Margin { get; set; }
        public MarginPadding Padding { get; set; }

        public CompositeDrawable? Parent { get; internal set; }
        public bool IsPresent => Alpha > 0.001f && Scale.X != 0 && Scale.Y != 0;

        public virtual Vector2 DrawPosition { get; protected set; }
        public virtual Vector2 DrawSize { get; protected set; }
        public virtual Quad ScreenSpaceDrawQuad { get; protected set; }

        public virtual void Update(double currentTime, double elapsedFrameTime)
        {
        }

        public virtual void UpdateLayout(Vector2 parentSize, Vector2 parentDrawPosition)
        {
            Vector2 actualSize = Size;
            if ((RelativeSizeAxes & Axes.X) != 0) actualSize.X *= parentSize.X;
            if ((RelativeSizeAxes & Axes.Y) != 0) actualSize.Y *= parentSize.Y;
            DrawSize = actualSize;

            Vector2 anchorOffset = GetAnchorOffset(Anchor, parentSize);
            Vector2 originOffset = GetAnchorOffset(Origin, DrawSize);

            Vector2 actualPos = Position;
            if ((RelativePositionAxes & Axes.X) != 0) actualPos.X *= parentSize.X;
            if ((RelativePositionAxes & Axes.Y) != 0) actualPos.Y *= parentSize.Y;

            DrawPosition = parentDrawPosition + anchorOffset + actualPos - originOffset + new Vector2(Margin.Left, Margin.Top);
            ScreenSpaceDrawQuad = Quad.FromRectangle(DrawPosition.X, DrawPosition.Y, DrawSize.X, DrawSize.Y);
        }

        public static Vector2 GetAnchorOffset(Anchor anchor, Vector2 size)
        {
            float x = anchor switch
            {
                Anchor.TopLeft or Anchor.CentreLeft or Anchor.BottomLeft => 0f,
                Anchor.TopCentre or Anchor.Centre or Anchor.BottomCentre => size.X * 0.5f,
                Anchor.TopRight or Anchor.CentreRight or Anchor.BottomRight => size.X,
                _ => 0f
            };

            float y = anchor switch
            {
                Anchor.TopLeft or Anchor.TopCentre or Anchor.TopRight => 0f,
                Anchor.CentreLeft or Anchor.Centre or Anchor.CentreRight => size.Y * 0.5f,
                Anchor.BottomLeft or Anchor.BottomCentre or Anchor.BottomRight => size.Y,
                _ => 0f
            };

            return new Vector2(x, y);
        }

        public abstract void Draw(VeldridRenderer renderer);

        public virtual void Dispose()
        {
        }
    }
}
