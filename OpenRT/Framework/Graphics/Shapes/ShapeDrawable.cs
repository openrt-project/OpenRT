using System;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;

namespace OpenRT.Framework.Graphics.Shapes
{
    public enum ShapeKind
    {
        Box = 0,
        Circle = 1,
        RoundedBox = 2,
        Heart = 3,
        Star = 4,
        Hexagon = 5,
        Diamond = 6,
        Triangle = 7
    }

    public abstract class ShapeDrawable : Drawable
    {
        public ShapeKind Kind { get; protected set; } = ShapeKind.Box;
        public float ExtraParameter { get; set; } = 0f;

        public override void Draw(VeldridRenderer renderer)
        {
            if (!IsPresent) return;
            renderer.DrawShape(ScreenSpaceDrawQuad, Colour.MultiplyAlpha(Alpha), (float)Kind, ExtraParameter);
        }
    }

    public class Circle : ShapeDrawable
    {
        public Circle()
        {
            Kind = ShapeKind.Circle;
        }
    }

    public class FastCircle : ShapeDrawable
    {
        public FastCircle()
        {
            Kind = ShapeKind.Circle;
        }
    }

    public class RoundedBox : ShapeDrawable
    {
        public float CornerRadius
        {
            get => ExtraParameter;
            set => ExtraParameter = value;
        }

        public RoundedBox(float cornerRadius = 0.15f)
        {
            Kind = ShapeKind.RoundedBox;
            ExtraParameter = cornerRadius;
        }
    }

    public class Triangle : ShapeDrawable
    {
        public Triangle()
        {
            Kind = ShapeKind.Triangle;
        }
    }

    public class Star : ShapeDrawable
    {
        public Star()
        {
            Kind = ShapeKind.Star;
        }
    }

    public class Heart : ShapeDrawable
    {
        public Heart()
        {
            Kind = ShapeKind.Heart;
        }
    }

    public class Hexagon : ShapeDrawable
    {
        public Hexagon()
        {
            Kind = ShapeKind.Hexagon;
        }
    }

    public class Diamond : ShapeDrawable
    {
        public Diamond()
        {
            Kind = ShapeKind.Diamond;
        }
    }
}
