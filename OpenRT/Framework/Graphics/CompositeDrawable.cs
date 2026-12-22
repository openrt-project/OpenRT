using System;
using System.Collections.Generic;
using System.Numerics;
using OpenRT.Graphics;

namespace OpenRT.Framework.Graphics
{
    public class CompositeDrawable : Drawable
    {
        private readonly List<Drawable> children = new();
        public IReadOnlyList<Drawable> Children => children;
        public bool Masking { get; set; } = false;
        public float CornerRadius { get; set; } = 0f;

        public virtual void Add(Drawable drawable)
        {
            if (drawable == null) throw new ArgumentNullException(nameof(drawable));
            drawable.Parent = this;
            children.Add(drawable);
        }

        public virtual void AddRange(IEnumerable<Drawable> drawables)
        {
            foreach (var d in drawables)
                Add(d);
        }

        public virtual bool Remove(Drawable drawable)
        {
            if (children.Remove(drawable))
            {
                drawable.Parent = null;
                return true;
            }
            return false;
        }

        public virtual void Clear()
        {
            foreach (var child in children)
                child.Parent = null;
            children.Clear();
        }

        public override void Update(double currentTime, double elapsedFrameTime)
        {
            base.Update(currentTime, elapsedFrameTime);
            for (int i = 0; i < children.Count; i++)
            {
                if (children[i].IsPresent)
                    children[i].Update(currentTime, elapsedFrameTime);
            }
        }

        public override void UpdateLayout(Vector2 parentSize, Vector2 parentDrawPosition)
        {
            base.UpdateLayout(parentSize, parentDrawPosition);

            Vector2 innerSize = DrawSize - new Vector2(Padding.TotalHorizontal, Padding.TotalVertical);
            Vector2 innerPos = DrawPosition + new Vector2(Padding.Left, Padding.Top);

            for (int i = 0; i < children.Count; i++)
            {
                children[i].UpdateLayout(innerSize, innerPos);
            }
        }

        public override void Draw(VeldridRenderer renderer)
        {
            if (!IsPresent) return;

            bool applyScissor = Masking;
            if (applyScissor)
            {
                renderer.PushScissor(new RectangleF(DrawPosition.X, DrawPosition.Y, DrawSize.X, DrawSize.Y));
            }

            for (int i = 0; i < children.Count; i++)
            {
                if (children[i].IsPresent)
                    children[i].Draw(renderer);
            }

            if (applyScissor)
            {
                renderer.PopScissor();
            }
        }

        public override void Dispose()
        {
            base.Dispose();
            foreach (var child in children)
                child.Dispose();
            children.Clear();
        }
    }

    public class Container : CompositeDrawable
    {
    }

    public class Box : Drawable
    {
        public override void Draw(VeldridRenderer renderer)
        {
            if (!IsPresent) return;
            renderer.DrawQuad(ScreenSpaceDrawQuad, Colour.MultiplyAlpha(Alpha));
        }
    }
}
