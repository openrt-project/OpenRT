using System;
using System.Collections.Generic;
using System.Numerics;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Graphics.Textures;

namespace OpenRT.Storyboards
{
    /// <summary>
    /// Effective static typing-section text style merged from <see cref="OrtbStoryboard.TypingStyles"/>.
    /// Any <see langword="null"/> field falls back to the game's default styling.
    /// </summary>
    public readonly record struct ResolvedTypingStyle(
        int? FontAssetIndex = null,
        int? FontSize = null,
        bool? Bold = null,
        OrtbTextAlign? Align = null)
    {
        public bool HasAnyOverride =>
            FontAssetIndex.HasValue || FontSize.HasValue || Bold.HasValue || Align.HasValue;
    }

    /// <summary>
    /// Runtime storyboard coordinator owning the decoded storyboard, evaluator, input log, reusable frame
    /// state, and preloaded asset store. Evaluates channels and renders layers 0..3 in 1920x1080 canvas
    /// coordinates with zero per-frame heap allocations (<c>docs/formats/ortb.md</c>).
    /// </summary>
    public sealed class StoryboardRenderer : IDisposable
    {
        public const float CanvasWidth = 1920f;
        public const float CanvasHeight = 1080f;
        public const int LayerCount = 4;

        // Inner radius ratio passed to the shader of FragmentShaderKind.Single for shape 8 (donut) annular cutout mode.
        public const float DonutInnerCutout = 0.5f;

        private const float DegreesToRadians = MathF.PI / 180f;

        private readonly int[][] layerObjectIndices;
        private bool disposed;

        public OrtbStoryboard Storyboard { get; }
        public StoryboardEvaluator Evaluator { get; }
        public StoryboardInputLog InputLog { get; }
        public StoryboardFrameState State { get; }
        public StoryboardAssetStore Assets { get; }
        public long LastEvaluatedTicks { get; private set; } = long.MinValue;

        public StoryboardRenderer(
            OrtbStoryboard storyboard,
            IOrtbFileSource? fileSource = null,
            TextureManager? textureManager = null,
            StoryboardInputLog? inputLog = null,
            int? typingSectionCount = null,
            OrtbLimits? limits = null,
            TextLayout? textLayout = null)
        {
            ArgumentNullException.ThrowIfNull(storyboard);

            Storyboard = storyboard;
            Evaluator = new StoryboardEvaluator(storyboard, typingSectionCount);
            InputLog = inputLog ?? new StoryboardInputLog();
            State = Evaluator.CreateFrameState();
            Assets = new StoryboardAssetStore(storyboard, fileSource, textureManager, limits, textLayout);
            layerObjectIndices = BuildSortedLayers(storyboard);
        }

        /// <summary>
        /// Evaluates every channel and object visibility at <paramref name="songTimeTicks"/> into
        /// <see cref="State"/> with zero heap allocations.
        /// </summary>
        public void Evaluate(long songTimeTicks)
        {
            Evaluator.Evaluate(songTimeTicks, InputLog, State);
            LastEvaluatedTicks = songTimeTicks;
        }

        /// <summary>Returns the pre-sorted object indices for <paramref name="layer"/> (0..3), ordered by (Z, CreationIndex).</summary>
        public ReadOnlySpan<int> GetLayerOrder(int layer) =>
            (uint)layer < LayerCount ? layerObjectIndices[layer] : ReadOnlySpan<int>.Empty;

        /// <summary>Returns the unscaled canvas width and height of object <paramref name="objectIndex"/>.</summary>
        public bool TryGetObjectDimensions(int objectIndex, out float width, out float height)
        {
            if (Storyboard.Objects == null || (uint)objectIndex >= (uint)Storyboard.Objects.Count)
            {
                width = 0f;
                height = 0f;
                return false;
            }

            OrtbObject obj = Storyboard.Objects[objectIndex];
            if (obj.IsUnknown)
            {
                width = 0f;
                height = 0f;
                return false;
            }

            switch (obj.Kind)
            {
                case OrtbObjectKind.Sprite:
                    if (obj.AssetIndex is int assetIdx && Assets.TryGetSprite(assetIdx, out StoryboardSpriteAsset? sprite))
                    {
                        width = sprite.Width;
                        height = sprite.Height;
                        return width > 0f && height > 0f;
                    }
                    break;
                case OrtbObjectKind.Text:
                    if (Assets.TryGetText(objectIndex, out StoryboardTextAsset? text))
                    {
                        width = text.Width;
                        height = text.Height;
                        return width > 0f && height > 0f;
                    }
                    break;
                case OrtbObjectKind.Shape:
                    width = obj.Width;
                    height = obj.Height;
                    return width > 0f && height > 0f;
            }

            width = 0f;
            height = 0f;
            return false;
        }

        /// <summary>Draws all visible storyboard objects belonging to <paramref name="layer"/> (0..3) in sorted order.</summary>
        public void DrawLayer(VeldridRenderer renderer, OrtbLayer layer) => DrawLayer(renderer, (int)layer);

        /// <summary>Draws all visible storyboard objects belonging to <paramref name="layer"/> (0..3) in sorted order with zero allocations.</summary>
        public void DrawLayer(VeldridRenderer renderer, int layer)
        {
            ArgumentNullException.ThrowIfNull(renderer);
            if ((uint)layer >= LayerCount || Storyboard.Objects == null)
                return;

            int[] order = layerObjectIndices[layer];
            if (order.Length == 0)
                return;

            List<OrtbObject> objects = Storyboard.Objects;
            OrtbObjectState[] states = State.Objects;

            for (int i = 0; i < order.Length; i++)
            {
                int objIndex = order[i];
                if ((uint)objIndex >= (uint)states.Length)
                    continue;

                ref readonly OrtbObjectState objState = ref states[objIndex];
                if (!objState.Visible || objState.Alpha <= 0f)
                    continue;

                Colour4 tint = objState.Color.ResolveTint();
                Colour4 finalColor = tint.MultiplyAlpha(Math.Clamp(objState.Alpha, 0f, 1f));
                if (finalColor.A <= 0f)
                    continue;

                if (objState.Scale * objState.ScaleX == 0f || objState.Scale * objState.ScaleY == 0f)
                    continue;

                OrtbObject obj = objects[objIndex];
                DrawObject(renderer, objIndex, obj, in objState, finalColor);
            }
        }

        /// <summary>
        /// Merges every entry in <see cref="OrtbStoryboard.TypingStyles"/> that applies to
        /// <paramref name="sectionIndex"/> (wildcard or exact section match); later entries win per set field.
        /// </summary>
        public ResolvedTypingStyle ResolveTypingStyle(int sectionIndex)
        {
            if (sectionIndex < 0 || Storyboard.TypingStyles == null || Storyboard.TypingStyles.Count == 0)
                return default;

            int? font = null;
            int? size = null;
            bool? bold = null;
            OrtbTextAlign? align = null;

            List<OrtbTypingStyle> styles = Storyboard.TypingStyles;
            for (int i = 0; i < styles.Count; i++)
            {
                OrtbTypingStyle style = styles[i];
                if (style.Section.HasValue && style.Section.Value != sectionIndex)
                    continue;

                if (style.FontAssetIndex.HasValue) font = style.FontAssetIndex.Value;
                if (style.FontSize.HasValue) size = style.FontSize.Value;
                if (style.Bold.HasValue) bold = style.Bold.Value;
                if (style.Align.HasValue) align = style.Align.Value;
            }

            return new ResolvedTypingStyle(font, size, bold, align);
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            Assets.Dispose();
        }

        /// <summary>
        /// Builds the camera view transform in canvas coordinates: centers on <c>(cx + X, cy + Y)</c> (so positive
        /// X/Y shift the scene left/up), rotates clockwise about the screen center, and magnifies by <c>Zoom</c>.
        /// </summary>
        public static Matrix3x2 BuildCameraMatrix(in OrtbCameraState camera, float canvasWidth = CanvasWidth, float canvasHeight = CanvasHeight)
        {
            if (camera.X == 0f && camera.Y == 0f && camera.Rotation == 0f && camera.Zoom == 1f)
                return Matrix3x2.Identity;

            float cx = canvasWidth * 0.5f;
            float cy = canvasHeight * 0.5f;
            return Matrix3x2.CreateTranslation(-(cx + camera.X), -(cy + camera.Y))
                 * Matrix3x2.CreateRotation(camera.Rotation * DegreesToRadians)
                 * Matrix3x2.CreateScale(camera.Zoom)
                 * Matrix3x2.CreateTranslation(cx, cy);
        }

        /// <summary>
        /// Builds the playfield transform about pivot <c>(cx + PivotX, cy + PivotY)</c>: scales by
        /// <c>(Scale * ScaleX, Scale * ScaleY)</c>, rotates clockwise, and translates by <c>(X, Y)</c>.
        /// </summary>
        public static Matrix3x2 BuildPlayfieldMatrix(in OrtbPlayfieldState playfield, float canvasWidth = CanvasWidth, float canvasHeight = CanvasHeight)
        {
            float sx = playfield.Scale * playfield.ScaleX;
            float sy = playfield.Scale * playfield.ScaleY;
            if (playfield.X == 0f && playfield.Y == 0f && playfield.Rotation == 0f && sx == 1f && sy == 1f)
                return Matrix3x2.Identity;

            float px = canvasWidth * 0.5f + playfield.PivotX;
            float py = canvasHeight * 0.5f + playfield.PivotY;
            return Matrix3x2.CreateTranslation(-px, -py)
                 * Matrix3x2.CreateScale(sx, sy)
                 * Matrix3x2.CreateRotation(playfield.Rotation * DegreesToRadians)
                 * Matrix3x2.CreateTranslation(px + playfield.X, py + playfield.Y);
        }

        /// <summary>Builds the map background image transform about the screen center.</summary>
        public static Matrix3x2 BuildBackgroundMatrix(in OrtbBackgroundState background, float canvasWidth = CanvasWidth, float canvasHeight = CanvasHeight)
        {
            if (background.X == 0f && background.Y == 0f && background.Rotation == 0f && background.Scale == 1f)
                return Matrix3x2.Identity;

            float cx = canvasWidth * 0.5f;
            float cy = canvasHeight * 0.5f;
            return Matrix3x2.CreateTranslation(-cx, -cy)
                 * Matrix3x2.CreateScale(background.Scale)
                 * Matrix3x2.CreateRotation(background.Rotation * DegreesToRadians)
                 * Matrix3x2.CreateTranslation(cx + background.X, cy + background.Y);
        }

        /// <summary>Builds the HUD transform about the screen center.</summary>
        public static Matrix3x2 BuildHudMatrix(in OrtbHudState hud, float canvasWidth = CanvasWidth, float canvasHeight = CanvasHeight)
        {
            float sx = hud.Scale * hud.ScaleX;
            float sy = hud.Scale * hud.ScaleY;
            if (hud.X == 0f && hud.Y == 0f && hud.Rotation == 0f && sx == 1f && sy == 1f)
                return Matrix3x2.Identity;

            float cx = canvasWidth * 0.5f;
            float cy = canvasHeight * 0.5f;
            return Matrix3x2.CreateTranslation(-cx, -cy)
                 * Matrix3x2.CreateScale(sx, sy)
                 * Matrix3x2.CreateRotation(hud.Rotation * DegreesToRadians)
                 * Matrix3x2.CreateTranslation(cx + hud.X, cy + hud.Y);
        }

        /// <summary>
        /// Builds the local-to-canvas transform for an object of size <paramref name="width"/>x<paramref name="height"/>
        /// whose local <paramref name="origin"/> sits on canvas <paramref name="anchor"/> offset by <c>(X, Y)</c>.
        /// </summary>
        public static Matrix3x2 BuildObjectMatrix(
            OrtbAnchor anchor,
            OrtbAnchor origin,
            float width,
            float height,
            in OrtbObjectState state,
            float canvasWidth = CanvasWidth,
            float canvasHeight = CanvasHeight)
        {
            var (au, av) = AnchorToNormalized(anchor);
            var (ou, ov) = AnchorToNormalized(origin);

            float ax = au * canvasWidth;
            float ay = av * canvasHeight;
            float ox = ou * width;
            float oy = ov * height;
            float sx = state.Scale * state.ScaleX;
            float sy = state.Scale * state.ScaleY;

            return Matrix3x2.CreateTranslation(-ox, -oy)
                 * Matrix3x2.CreateScale(sx, sy)
                 * Matrix3x2.CreateRotation(state.Rotation * DegreesToRadians)
                 * Matrix3x2.CreateTranslation(ax + state.X, ay + state.Y);
        }

        public static Matrix3x2 BuildObjectMatrix(
            OrtbObject obj,
            float width,
            float height,
            in OrtbObjectState state,
            float canvasWidth = CanvasWidth,
            float canvasHeight = CanvasHeight)
        {
            ArgumentNullException.ThrowIfNull(obj);
            return BuildObjectMatrix(obj.Anchor, obj.Origin, width, height, in state, canvasWidth, canvasHeight);
        }

        /// <summary>Maps an <see cref="OrtbAnchor"/> value (0..8) to normalized <c>[0, 1] x [0, 1]</c> coordinates.</summary>
        public static (float U, float V) AnchorToNormalized(OrtbAnchor anchor) => anchor switch
        {
            OrtbAnchor.Top => (0.5f, 0f),
            OrtbAnchor.Bottom => (0.5f, 1f),
            OrtbAnchor.Left => (0f, 0.5f),
            OrtbAnchor.Right => (1f, 0.5f),
            OrtbAnchor.TopLeft => (0f, 0f),
            OrtbAnchor.TopRight => (1f, 0f),
            OrtbAnchor.BottomLeft => (0f, 1f),
            OrtbAnchor.BottomRight => (1f, 1f),
            _ => (0.5f, 0.5f)
        };

        private void DrawObject(VeldridRenderer renderer, int objIndex, OrtbObject obj, in OrtbObjectState objState, Colour4 color)
        {
            switch (obj.Kind)
            {
                case OrtbObjectKind.Sprite:
                {
                    if (obj.AssetIndex is not int assetIdx || !Assets.TryGetSprite(assetIdx, out StoryboardSpriteAsset? sprite))
                        return;
                    if (sprite.Texture == null || sprite.Width <= 0 || sprite.Height <= 0)
                        return;

                    Quad quad = BuildTransformedQuad(obj, sprite.Width, sprite.Height, in objState);
                    renderer.DrawTexturedQuad(sprite.Texture, quad, color);
                    break;
                }
                case OrtbObjectKind.Text:
                {
                    if (!Assets.TryGetText(objIndex, out StoryboardTextAsset? text))
                        return;
                    if (text.Texture == null || text.Width <= 0 || text.Height <= 0)
                        return;

                    Quad quad = BuildTransformedQuad(obj, text.Width, text.Height, in objState);
                    renderer.DrawTexturedQuad(text.Texture, quad, color);
                    break;
                }
                case OrtbObjectKind.Shape:
                {
                    if (obj.Width <= 0 || obj.Height <= 0 || (byte)obj.Shape < 1 || (byte)obj.Shape > 9)
                        return;

                    Quad quad = BuildTransformedQuad(obj, obj.Width, obj.Height, in objState);
                    float extraParam = obj.Shape == OrtbShapeKind.Donut ? DonutInnerCutout : 0f;
                    renderer.DrawShape(quad, color, (float)obj.Shape, extraParam);
                    break;
                }
            }
        }

        private static Quad BuildTransformedQuad(OrtbObject obj, float width, float height, in OrtbObjectState objState)
        {
            Matrix3x2 matrix = BuildObjectMatrix(obj.Anchor, obj.Origin, width, height, in objState, CanvasWidth, CanvasHeight);
            return Quad.FromRectangle(0f, 0f, width, height).Transform(matrix);
        }

        private static int[][] BuildSortedLayers(OrtbStoryboard storyboard)
        {
            var layers = new int[LayerCount][];
            if (storyboard.Objects == null || storyboard.Objects.Count == 0)
            {
                for (int l = 0; l < LayerCount; l++)
                    layers[l] = Array.Empty<int>();
                return layers;
            }

            var buckets = new List<int>[LayerCount];
            for (int l = 0; l < LayerCount; l++)
                buckets[l] = new List<int>();

            List<OrtbObject> objects = storyboard.Objects;
            for (int i = 0; i < objects.Count; i++)
            {
                OrtbObject obj = objects[i];
                if (obj.IsUnknown)
                    continue;

                int layerIdx = (int)obj.Layer;
                if ((uint)layerIdx < LayerCount)
                    buckets[layerIdx].Add(i);
            }

            for (int l = 0; l < LayerCount; l++)
            {
                List<int> bucket = buckets[l];
                if (bucket.Count == 0)
                {
                    layers[l] = Array.Empty<int>();
                    continue;
                }

                // Inside one layer, lower Z draws first; equal Z preserves creation index order (docs/formats/ortb.md).
                bucket.Sort((a, b) =>
                {
                    int zCmp = objects[a].Z.CompareTo(objects[b].Z);
                    return zCmp != 0 ? zCmp : a.CompareTo(b);
                });
                layers[l] = bucket.ToArray();
            }

            return layers;
        }
    }
}
