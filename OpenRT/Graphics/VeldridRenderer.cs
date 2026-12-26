using System;
using System.Collections.Generic;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics.Batches;
using OpenRT.Graphics.Fonts;
using OpenRT.Graphics.Shaders;
using OpenRT.Graphics.Textures;
using OpenRT.Threading;
using Veldrid;

namespace OpenRT.Graphics
{
    public class VeldridRenderer : IDisposable
    {
        public GraphicsDevice GraphicsDevice { get; }
        public CommandList CommandList { get; }
        public TextureManager TextureManager { get; }
        public FontAtlas FontAtlas { get; }

        // The fragment shader's shape type for a rounded rectangle crossed by a sweeping band (see ShaderSources).
        private const float SweepBandShape = 11f;

        // One for each fragment shader, at the place of its number.
        private readonly Pipeline[] pipelines = new Pipeline[Enum.GetValues<FragmentShaderKind>().Length];
        // The shaders the pipelines are made of. A pipeline does not release its shaders.
        private readonly List<Shader> shaders = new();
        // A bit for each fragment shader that has drawn a run since Begin.
        private int shadersDrawn;
        // A bit for each that has drawn a run at all, and how many that are.
        private int shadersEver;
        private long shadersFirstDrawn;
        private DeviceBuffer projBuffer = null!;
        private ResourceSet projResourceSet = null!;
        private ResourceLayout projLayout = null!;
        private ResourceLayout textureLayout = null!;
        private Sampler linearSampler = null!;
        private QuadBatch quadBatch = null!;

        private readonly Stack<RectangleF> scissorStack = new();
        private readonly Stack<Matrix3x2> transformStack = new();
        private readonly OutputDescription outputDescription;
        private float logicalWidth;
        private float logicalHeight;
        private bool disposed;
        private float framebufferWidth;
        private float framebufferHeight;
        private float scissorScale = 1f;
        private float scissorOffsetX;
        private float scissorOffsetY;
        // The clip now in force, in framebuffer pixels: the whole framebuffer where none is.
        private PixelArea clip;
        // The clips that paint around a hidden middle, between BeginAround and EndAround.
        private readonly PixelArea[] around = new PixelArea[4];
        private bool paintingAround;

        // Four draws in place of one are worth it only for a middle of this many pixels.
        private const long SmallestSaving = 1024;

        private readonly record struct PixelArea(uint X, uint Y, uint Width, uint Height);

        private PixelArea FullClip => new(0, 0, (uint)framebufferWidth, (uint)framebufferHeight);
        // Where SetPlacement puts the picture: its size against the window, and how far it is moved in window units.
        private float placementScale = 1f;
        private Vector2 placementOffset;

        /// <summary>Size of the canvas being drawn on: window pixels, or a virtual canvas after <see cref="SetVirtualViewport"/>.</summary>
        public float ViewportWidth { get; private set; }
        public float ViewportHeight { get; private set; }

        /// <summary>
        /// Everything the framebuffer shows, in the units being drawn in: the canvas together with the margins that
        /// <see cref="SetVirtualViewport"/> leaves beside it where the window has another shape.
        /// </summary>
        public RectangleF VisibleArea => IsPlaced
            ? new(-scissorOffsetX, -scissorOffsetY, framebufferWidth / scissorScale, framebufferHeight / scissorScale)
            : new(-scissorOffsetX, -scissorOffsetY, ViewportWidth + scissorOffsetX * 2f, ViewportHeight + scissorOffsetY * 2f);

        /// <summary>The window's size in window units, whatever canvas is being drawn on.</summary>
        public Vector2 WindowSize => new(logicalWidth, logicalHeight);

        private bool IsPlaced => placementScale != 1f || placementOffset != Vector2.Zero;

        /// <summary>
        /// A factor from 0 to 1 on the alpha of everything drawn while it is set, for fading a whole overlay. Each shape is scaled
        /// on its own, so overlapping translucent pieces (a panel's edge under its face) show through each other slightly;
        /// set it back to 1 after the overlay.
        /// </summary>
        public float Opacity
        {
            get => quadBatch.Opacity;
            set => quadBatch.Opacity = Math.Clamp(value, 0f, 1f);
        }

        /// <param name="outputs">Format of the framebuffers drawn into; the window's swapchain when null.
        /// A device without a window (offscreen capture) must pass its target's description.</param>
        public VeldridRenderer(GraphicsDevice graphicsDevice, float width, float height, OutputDescription? outputs = null)
        {
            GraphicsDevice = graphicsDevice;
            ViewportWidth = logicalWidth = framebufferWidth = width;
            ViewportHeight = logicalHeight = framebufferHeight = height;
            outputDescription = outputs ?? graphicsDevice.SwapchainFramebuffer.OutputDescription;

            var factory = graphicsDevice.ResourceFactory;
            CommandList = factory.CreateCommandList();
            TextureManager = new TextureManager(graphicsDevice);
            FontAtlas = new FontAtlas(TextureManager);

            CreateResources();
        }

        private void CreateResources()
        {
            var factory = GraphicsDevice.ResourceFactory;

            // Projection Uniform Buffer
            projBuffer = factory.CreateBuffer(new BufferDescription(64, BufferUsage.UniformBuffer | BufferUsage.Dynamic));
            UpdateProjection(ViewportWidth, ViewportHeight);

            projLayout = factory.CreateResourceLayout(new ResourceLayoutDescription(
                new ResourceLayoutElementDescription("ProjectionBuffer", ResourceKind.UniformBuffer, ShaderStages.Vertex)));

            projResourceSet = factory.CreateResourceSet(new ResourceSetDescription(projLayout, projBuffer));

            // Texture & Sampler Layout
            textureLayout = factory.CreateResourceLayout(new ResourceLayoutDescription(
                new ResourceLayoutElementDescription("MainTexture", ResourceKind.TextureReadOnly, ShaderStages.Fragment),
                new ResourceLayoutElementDescription("MainSampler", ResourceKind.Sampler, ShaderStages.Fragment)));

            linearSampler = factory.CreateSampler(new SamplerDescription(
                SamplerAddressMode.Clamp, SamplerAddressMode.Clamp, SamplerAddressMode.Clamp,
                SamplerFilter.MinLinear_MagLinear_MipLinear, null, 0, 0, 0, 0, SamplerBorderColor.TransparentBlack));

            // Eagerly bind ResourceSet for default 1x1 WhitePixel texture
            TextureManager.WhitePixel.ResourceSet = factory.CreateResourceSet(new ResourceSetDescription(textureLayout, TextureManager.WhitePixel.TextureView, linearSampler));

            // The pipelines differ in their fragment shader only. All have the same layouts, so a run binds its texture the
            // same way whether its shader samples it or not.
            var layouts = new[] { projLayout, textureLayout };
            foreach (var kind in Enum.GetValues<FragmentShaderKind>())
            {
                Shader[] pair = TranslatedShaders.Create(factory, kind);
                shaders.AddRange(pair);
                pipelines[(int)kind] = factory.CreateGraphicsPipeline(DescribePipeline(layouts, pair, outputDescription));
            }

            quadBatch = new QuadBatch(GraphicsDevice, (shader, tex, indexCount, indexOffset) =>
            {
                if (tex.IsDisposed || tex.DeviceTexture == null || tex.TextureView == null || tex.TextureView.IsDisposed)
                {
                    tex = TextureManager.WhitePixel;
                }

                if (tex.ResourceSet == null || tex.ResourceSet.IsDisposed)
                {
                    tex.ResourceSet = factory.CreateResourceSet(new ResourceSetDescription(textureLayout, tex.TextureView, linearSampler));
                }

                shadersDrawn |= 1 << (int)shader;
                CommandList.SetPipeline(pipelines[(int)shader]);
                CommandList.SetGraphicsResourceSet(0, projResourceSet);
                CommandList.SetGraphicsResourceSet(1, tex.ResourceSet);
                if (!paintingAround)
                {
                    Draw(indexCount, indexOffset, clip);
                    return;
                }
                foreach (var part in around)
                {
                    if (part.Width == 0 || part.Height == 0) continue;
                    CommandList.SetScissorRect(0, part.X, part.Y, part.Width, part.Height);
                    Draw(indexCount, indexOffset, part);
                }
            });
        }

        private void Draw(uint indexCount, uint indexOffset, in PixelArea area)
        {
            CommandList.DrawIndexed(indexCount, 1, indexOffset, 0, 0);
            RunDrawn?.Invoke(indexOffset / 6, indexCount / 6, new RectangleF(area.X, area.Y, area.Width, area.Height),
                scissorScale, new Vector2(scissorOffsetX, scissorOffsetY));
        }

        internal static GraphicsPipelineDescription DescribePipeline(ResourceLayout[] layouts, Shader[] shaders, OutputDescription outputs) => new()
        {
            BlendState = BlendStateDescription.SingleAlphaBlend,
            DepthStencilState = DepthStencilStateDescription.Disabled,
            RasterizerState = new RasterizerStateDescription(
                FaceCullMode.None,
                PolygonFillMode.Solid,
                FrontFace.Clockwise,
                true, // Depth clip enabled
                true  // Scissor test enabled
            ),
            PrimitiveTopology = PrimitiveTopology.TriangleList,
            ResourceLayouts = layouts,
            // Metal numbers vertex and uniform buffers together, and the translated shaders count uniform buffers from 0. Only this
            // model puts the vertex buffer after them; with the default one the shader reads vertices as its projection and nothing
            // appears. The other backends ignore it.
            ResourceBindingModel = ResourceBindingModel.Improved,
            ShaderSet = new ShaderSetDescription(new[] { Vertex2D.VertexLayout }, shaders),
            Outputs = outputs
        };

        public void Resize(float width, float height)
        {
            logicalWidth = width;
            logicalHeight = height;
            ViewportWidth = width;
            ViewportHeight = height;
            UpdateProjection(width, height);
        }

        private void UpdateProjection(float width, float height)
        {
            Matrix4x4 ortho = Matrix4x4.CreateOrthographicOffCenter(0, width, height, 0, -1f, 1f);
            GraphicsDevice.UpdateBuffer(projBuffer, 0, ortho);
        }

        /// <summary>
        /// The uniform scale and the margins (in virtual units) that fit a <paramref name="virtualWidth"/>
        /// by <paramref name="virtualHeight"/> canvas inside a framebuffer, centred, keeping its shape.
        /// </summary>
        public static (float Scale, float OffsetX, float OffsetY) Letterbox(float framebufferWidth, float framebufferHeight, float virtualWidth, float virtualHeight)
        {
            float scale = Math.Min(framebufferWidth / virtualWidth, framebufferHeight / virtualHeight);
            return (scale, (framebufferWidth / scale - virtualWidth) / 2f, (framebufferHeight / scale - virtualHeight) / 2f);
        }

        /// <summary>
        /// Draws the rest of this frame on a <paramref name="width"/>×<paramref name="height"/> canvas fitted
        /// into the framebuffer (letterboxed), so a screen laid out for 1920×1080 keeps its proportions in any
        /// window. The next <see cref="Begin"/> returns to window pixels.
        /// </summary>
        public void SetVirtualViewport(float width, float height)
        {
            quadBatch.Flush();
            var (scale, offsetX, offsetY) = Letterbox(framebufferWidth, framebufferHeight, width, height);
            ViewportWidth = width;
            ViewportHeight = height;
            scissorScale = scale;
            scissorOffsetX = offsetX;
            scissorOffsetY = offsetY;
            // Recorded in the command list, so only the draws after this call use the new projection.
            if (IsPlaced) ProjectPlaced();
            else CommandList.UpdateBuffer(projBuffer, 0, Matrix4x4.CreateOrthographicOffCenter(-offsetX, width + offsetX, height + offsetY, -offsetY, -1f, 1f));
        }

        /// <summary>Returns the rest of this frame to window units after <see cref="SetVirtualViewport"/> (overlays drawn over a canvas screen).</summary>
        public void ResetViewport()
        {
            quadBatch.Flush();
            ViewportWidth = logicalWidth;
            ViewportHeight = logicalHeight;
            scissorScale = logicalWidth > 0 ? framebufferWidth / logicalWidth : 1f;
            scissorOffsetX = 0f;
            scissorOffsetY = 0f;
            if (IsPlaced) ProjectPlaced();
            else CommandList.UpdateBuffer(projBuffer, 0, Matrix4x4.CreateOrthographicOffCenter(0, logicalWidth, logicalHeight, 0, -1f, 1f));
        }

        /// <summary>
        /// Draws what follows, up to <see cref="ResetPlacement"/>, as a picture of the whole window made
        /// <paramref name="scale"/> times as large and moved by <paramref name="offset"/> window units. Canvases, their
        /// letterboxing and clipping all apply inside the picture, and <see cref="ViewportWidth"/> and
        /// <see cref="ViewportHeight"/> stay what they were, so a screen lays itself out as it does without. Set it on the
        /// window's own units, outside any clip.
        /// </summary>
        public void SetPlacement(float scale, Vector2 offset)
        {
            placementScale = scale;
            placementOffset = offset;
            ResetViewport();
        }

        /// <summary>Returns to drawing over the whole window after <see cref="SetPlacement"/>.</summary>
        public void ResetPlacement() => SetPlacement(1f, Vector2.Zero);

        // Folds the placement into the canvas's scale and margins, which the projection and the clip rectangles both use.
        private void ProjectPlaced()
        {
            float pixelsPerUnit = logicalWidth > 0 ? framebufferWidth / logicalWidth : 1f;
            scissorScale *= placementScale;
            scissorOffsetX += placementOffset.X * pixelsPerUnit / scissorScale;
            scissorOffsetY += placementOffset.Y * pixelsPerUnit / scissorScale;
            CommandList.UpdateBuffer(projBuffer, 0, Matrix4x4.CreateOrthographicOffCenter(
                -scissorOffsetX, framebufferWidth / scissorScale - scissorOffsetX,
                framebufferHeight / scissorScale - scissorOffsetY, -scissorOffsetY, -1f, 1f));
        }

        /// <summary>Where <paramref name="point"/> of the current viewport lies in window units.</summary>
        public Vector2 ToWindow(Vector2 point) => framebufferWidth > 0f && framebufferHeight > 0f
            ? new Vector2((point.X + scissorOffsetX) * scissorScale * logicalWidth / framebufferWidth,
                (point.Y + scissorOffsetY) * scissorScale * logicalHeight / framebufferHeight)
            : point;

        /// <summary>Starts a frame drawn into <paramref name="target"/> (the window's swapchain when null).</summary>
        public void Begin(Framebuffer? target = null, RgbaFloat? clearColor = null)
        {
            var framebuffer = target ?? GraphicsDevice.SwapchainFramebuffer;
            framebufferWidth = framebuffer.Width;
            framebufferHeight = framebuffer.Height;
            placementScale = 1f;
            placementOffset = Vector2.Zero;
            ViewportWidth = logicalWidth;
            ViewportHeight = logicalHeight;
            scissorScale = logicalWidth > 0 ? framebufferWidth / logicalWidth : 1f;
            scissorOffsetX = 0f;
            scissorOffsetY = 0f;
            TextureManager.BeginFrame();

            CommandList.Begin();
            // A previous frame may have switched to a virtual canvas; every frame starts in window units.
            CommandList.UpdateBuffer(projBuffer, 0, Matrix4x4.CreateOrthographicOffCenter(0, logicalWidth, logicalHeight, 0, -1f, 1f));
            CommandList.SetFramebuffer(framebuffer);
            CommandList.ClearColorTarget(0, clearColor ?? new RgbaFloat(0.08f, 0.08f, 0.12f, 1f));
            CommandList.SetFullViewports();
            CommandList.SetFullScissorRects();
            clip = FullClip;
            paintingAround = false;

            CommandList.SetPipeline(pipelines[(int)FragmentShaderKind.Single]);
            CommandList.SetGraphicsResourceSet(0, projResourceSet);
            quadBatch.ResetFrame();
            quadBatch.BindBuffers(CommandList);
            shadersDrawn = 0;
            scissorStack.Clear();
            transformStack.Clear();
        }

        /// <summary>Whether a run of the frame begun last has been drawn with <paramref name="shader"/>.</summary>
        internal bool DrewWith(FragmentShaderKind shader) => (shadersDrawn & (1 << (int)shader)) != 0;

        private void ApplyScissor(RectangleF effective)
        {
            // Scissor rectangles are in framebuffer pixels; drawing units may be a scaled virtual canvas.
            float minX = Math.Max(0, (effective.X + scissorOffsetX) * scissorScale);
            float minY = Math.Max(0, (effective.Y + scissorOffsetY) * scissorScale);
            float maxX = Math.Min(framebufferWidth, (effective.Right + scissorOffsetX) * scissorScale);
            float maxY = Math.Min(framebufferHeight, (effective.Bottom + scissorOffsetY) * scissorScale);

            clip = maxX <= minX || maxY <= minY
                ? default
                : new PixelArea((uint)minX, (uint)minY, Math.Max(1, (uint)(maxX - minX)), Math.Max(1, (uint)(maxY - minY)));
            CommandList.SetScissorRect(0, clip.X, clip.Y, clip.Width, clip.Height);
        }

        /// <summary>
        /// Leaves <paramref name="hidden"/> unpainted in what is drawn up to <see cref="EndAround"/>, for layers that something
        /// opaque drawn next covers there, or that are empty there. The quads are drawn four times, clipped to the four parts
        /// around that middle, so each pixel outside it gets the value it gets without. A small middle, and one inside a
        /// transform, is painted as everything else. The four parts are taken from the clip, canvas and transform in force
        /// here: the caller changes none of them before <see cref="EndAround"/>, and does not call this again before it.
        /// </summary>
        public void BeginAround(RectangleF hidden)
        {
            if (hidden.Width <= 0f || hidden.Height <= 0f || transformStack.Count > 0) return;

            // Only pixels whose centre lies inside the middle may be left out, so its edges move inward to whole pixels.
            long left = (long)MathF.Ceiling((hidden.X + scissorOffsetX) * scissorScale);
            long top = (long)MathF.Ceiling((hidden.Y + scissorOffsetY) * scissorScale);
            long right = (long)MathF.Floor((hidden.Right + scissorOffsetX) * scissorScale);
            long bottom = (long)MathF.Floor((hidden.Bottom + scissorOffsetY) * scissorScale);
            long clipRight = clip.X + clip.Width, clipBottom = clip.Y + clip.Height;
            left = Math.Clamp(left, clip.X, clipRight);
            right = Math.Clamp(right, left, clipRight);
            top = Math.Clamp(top, clip.Y, clipBottom);
            bottom = Math.Clamp(bottom, top, clipBottom);
            if ((right - left) * (bottom - top) < SmallestSaving) return;

            quadBatch.Flush();
            around[0] = new PixelArea(clip.X, clip.Y, clip.Width, (uint)(top - clip.Y));
            around[1] = new PixelArea(clip.X, (uint)bottom, clip.Width, (uint)(clipBottom - bottom));
            around[2] = new PixelArea(clip.X, (uint)top, (uint)(left - clip.X), (uint)(bottom - top));
            around[3] = new PixelArea((uint)right, (uint)top, (uint)(clipRight - right), (uint)(bottom - top));
            paintingAround = true;
        }

        /// <summary>Returns to painting all of what is drawn after <see cref="BeginAround"/>.</summary>
        public void EndAround()
        {
            if (!paintingAround) return;
            quadBatch.Flush();
            paintingAround = false;
            CommandList.SetScissorRect(0, clip.X, clip.Y, clip.Width, clip.Height);
        }

        /// <summary>
        /// How far inside the edge of a rounded rectangle an upright rectangle lies wholly within its corners and past its
        /// antialiased edge and <paramref name="stroke"/>, with the radius and the stroke in framebuffer pixels, as the shader
        /// takes them. The corner reaches 0.293 of the radius in along the diagonal.
        /// </summary>
        internal float InsideInset(float cornerRadius, float stroke = 0f) => (Math.Max(0f, cornerRadius) * 0.3f + stroke + 1f) / scissorScale;

        /// <summary>The active scissor clip rectangle in virtual canvas coordinates, or null when unclipped.</summary>
        public RectangleF? ActiveScissor => scissorStack.Count > 0 ? scissorStack.Peek() : null;

        public void PushScissor(RectangleF rect)
        {
            quadBatch.Flush();

            RectangleF effective = scissorStack.Count > 0 ? scissorStack.Peek().Intersect(rect) : rect;
            scissorStack.Push(effective);
            ApplyScissor(effective);
        }

        public void PopScissor()
        {
            quadBatch.Flush();
            if (scissorStack.Count > 0)
                scissorStack.Pop();

            if (scissorStack.Count > 0)
            {
                ApplyScissor(scissorStack.Peek());
            }
            else
            {
                CommandList.SetFullScissorRects();
                clip = FullClip;
            }
        }

        /// <summary>Composite 2D transform at the top of the transform stack, or <see cref="Matrix3x2.Identity"/> when empty.</summary>
        public Matrix3x2 CurrentTransform => transformStack.Count > 0 ? transformStack.Peek() : Matrix3x2.Identity;

        /// <summary>Whether at least one transform is active on the transform stack.</summary>
        public bool HasActiveTransform => transformStack.Count > 0;

        /// <summary>
        /// Pushes a local 2D transform onto the stack so subsequent draws apply it before enclosing transforms
        /// (<c>transform * CurrentTransform</c> in row-vector convention).
        /// </summary>
        public void PushTransform(Matrix3x2 transform)
        {
            Matrix3x2 combined = transformStack.Count > 0 ? transform * transformStack.Peek() : transform;
            transformStack.Push(combined);
            quadBatch.SetTransform(combined, true);
        }

        /// <summary>Pops the top 2D transform and restores the enclosing transform, or disables transforms when the stack empties.</summary>
        public void PopTransform()
        {
            if (transformStack.Count > 0)
                transformStack.Pop();

            if (transformStack.Count > 0)
                quadBatch.SetTransform(transformStack.Peek(), true);
            else
                quadBatch.SetTransform(Matrix3x2.Identity, false);
        }

        public void DrawQuad(Quad quad, Colour4 color)
        {
            quadBatch.AddQuad(TextureManager.WhitePixel, quad, color, 0f, 0f);
        }

        public void DrawRectangle(Quad quad, Colour4 color) => DrawQuad(quad, color);

        /// <summary>
        /// Fills everything the window shows. An opaque colour hides all the frame has drawn so far, so none of that is painted
        /// and the window is cleared to the colour, which costs less than painting it. A translucent colour or a fade paints a
        /// quad over what is there. So does a fill inside a clip or a transform, which may cover only a part, and one inside
        /// a placed picture.
        /// </summary>
        public void FillWindow(Colour4 colour)
        {
            if (colour.A * Opacity < 1f || IsPlaced || scissorStack.Count > 0 || transformStack.Count > 0)
            {
                var area = VisibleArea;
                DrawQuad(Quad.FromRectangle(area.X, area.Y, area.Width, area.Height), colour);
                return;
            }
            quadBatch.EmptyQuads();
            CommandList.ClearColorTarget(0, new RgbaFloat(colour.R, colour.G, colour.B, 1f));
            // Vulkan and Metal carry a clear out with the draw that follows it, and lose it where none does and the frame
            // has drawn before. A quad of no area is that draw, and paints nothing.
            quadBatch.AddQuad(TextureManager.WhitePixel, default, colour);
        }

        /// <summary>The frame's quads as added so far, four vertices each, in the units each was drawn in.</summary>
        internal ReadOnlySpan<Vertex2D> FrameVertices => quadBatch.FrameVertices;

        /// <summary>
        /// Told of every run of quads as it is drawn, for counting what a frame paints: its first quad, how many, the clip in
        /// framebuffer pixels, and the scale and shift that take the quads' units to those pixels. Null in the game.
        /// </summary>
        internal Action<uint, uint, RectangleF, float, Vector2>? RunDrawn { get; set; }

        public void DrawRoundedRectangle(Quad quad, Colour4 color, float cornerRadius = 6f)
        {
            quadBatch.AddQuad(TextureManager.WhitePixel, quad, color, 2f, cornerRadius);
        }

        /// <summary>The outline of a rounded rectangle, <paramref name="thickness"/> pixels wide inside its edge (radius in pixels).</summary>
        public void DrawRoundedBorder(Quad quad, Colour4 color, float cornerRadius = 6f, float thickness = 1.5f)
        {
            quadBatch.AddQuad(TextureManager.WhitePixel, quad, color, 2f, Math.Max(1f, cornerRadius), Math.Max(0.5f, Math.Abs(thickness)));
        }
        public void DrawCard(Quad quad, Colour4 bgColor, Colour4? borderColor = null, float cornerRadius = 6f, float borderThickness = 1.5f)
        {
            DrawRoundedRectangle(quad, bgColor, cornerRadius);
            if (borderColor.HasValue)
            {
                DrawRoundedBorder(quad, borderColor.Value, cornerRadius, borderThickness);
            }
        }

        public void DrawPill(Quad quad, Colour4 color, float? borderThickness = null)
        {
            float r = Math.Min(quad.Width, quad.Height) * 0.5f;
            if (borderThickness.HasValue)
                DrawRoundedBorder(quad, color, r, borderThickness.Value);
            else
                DrawRoundedRectangle(quad, color, r);
        }

        public void DrawTexturedQuad(Texture2D texture, Quad quad, Colour4 color)
        {
            quadBatch.AddQuad(texture, quad, color, 0f, 0f);
        }

        /// <summary>A left-to-right gradient, optionally clipped to a rounded rectangle (radius in pixels).</summary>
        public void DrawHorizontalGradient(Quad quad, Colour4 left, Colour4 right, float cornerRadius = 0f)
        {
            if (cornerRadius >= 1f)
                quadBatch.AddQuad(TextureManager.WhitePixel, quad, left, right, left, right, 2f, cornerRadius);
            else
                quadBatch.AddQuad(TextureManager.WhitePixel, quad, left, right, left, right);
        }

        /// <summary>A top-to-bottom gradient, optionally clipped to a rounded rectangle (radius in pixels).</summary>
        public void DrawVerticalGradient(Quad quad, Colour4 top, Colour4 bottom, float cornerRadius = 0f)
        {
            if (cornerRadius >= 1f)
                quadBatch.AddQuad(TextureManager.WhitePixel, quad, top, top, bottom, bottom, 2f, cornerRadius);
            else
                quadBatch.AddQuad(TextureManager.WhitePixel, quad, top, top, bottom, bottom);
        }

        /// <summary>
        /// A quad with a colour at each corner, blended across it, optionally clipped to a rounded rectangle (radius in pixels).
        /// Two gradient directions at once take one quad instead of two. The quad is two triangles split from top left to
        /// bottom right, each blended on its own, so corner colours that do not lie on one plane show a faint crease there.
        /// </summary>
        public void DrawCornerGradient(Quad quad, Colour4 topLeft, Colour4 topRight, Colour4 bottomLeft, Colour4 bottomRight, float cornerRadius = 0f)
        {
            if (cornerRadius >= 1f)
                quadBatch.AddQuad(TextureManager.WhitePixel, quad, topLeft, topRight, bottomLeft, bottomRight, 2f, cornerRadius);
            else
                quadBatch.AddQuad(TextureManager.WhitePixel, quad, topLeft, topRight, bottomLeft, bottomRight);
        }

        /// <summary>
        /// A soft band of <paramref name="colour"/> leaning like "/" across an axis-aligned quad, clipped to a rounded rectangle
        /// (radius in pixels) by the same distance field as <see cref="DrawRoundedRectangle"/>, so the band follows the rounded
        /// corners with no scissor. <paramref name="phase"/> is how far it has crossed: 0 just outside the left edge, 1 just
        /// outside the right. The colour's alpha is the band's peak opacity. The quad must be the whole rectangle, because the
        /// shader derives the rectangle's pixel size from the quad's texture coordinates.
        /// </summary>
        public void DrawSweepBand(Quad quad, Colour4 colour, float phase, float cornerRadius = 0f)
        {
            quadBatch.AddQuad(TextureManager.WhitePixel, quad, colour, SweepBandShape, Math.Max(0f, cornerRadius), phase);
        }

        /// <summary>A texture clipped to a rounded rectangle with a corner radius in pixels.</summary>
        public void DrawTexturedRoundedQuad(Texture2D texture, Quad quad, Colour4 color, float cornerRadius)
        {
            quadBatch.AddQuad(texture, quad, color, 2f, Math.Max(1f, cornerRadius));
        }

        public void DrawShape(Quad quad, Colour4 color, float shapeType, float extraParam = 0f)
        {
            quadBatch.AddQuad(TextureManager.WhitePixel, quad, color, shapeType, extraParam);
        }

        /// <summary>A form with a white rim and a black edge, in one quad (see <see cref="LayeredShapes.TryNote"/>).</summary>
        public void DrawNoteShape(
            LayeredForm form, int quarterTurns, Vector2 centre, float size, Colour4 fill, float rimWidth, float edgeWidth,
            float opacity)
        {
            if (LayeredShapes.TryNote(centre, size, form, quarterTurns, fill.ToVector4(), rimWidth, edgeWidth, opacity * Opacity, out var quad))
                quadBatch.AddLayered(TextureManager.WhitePixel, quad);
        }

        /// <summary>A form filled and outlined, in one quad (see <see cref="LayeredShapes.TryRinged"/>).</summary>
        public void DrawRingedShape(
            LayeredForm form, int quarterTurns, Vector2 centre, float size, Colour4 fill, Colour4 outline, float outlineWidth)
        {
            // The batch fades the vertex colour itself; a colour packed beside it is faded here.
            var faded = outline.MultiplyAlpha(Opacity).ToVector4();
            if (LayeredShapes.TryRinged(centre, size, form, quarterTurns, fill.ToVector4(), faded, outlineWidth, out var quad))
                quadBatch.AddLayered(TextureManager.WhitePixel, quad);
        }

        /// <summary>A mine in one quad (see <see cref="LayeredShapes.TryMine"/>).</summary>
        public void DrawMineShape(Vector2 centre, float size, Colour4 colour, float strokeWidth, float opacity)
        {
            if (LayeredShapes.TryMine(centre, size, colour.ToVector4(), strokeWidth, opacity * Opacity, out var quad))
                quadBatch.AddLayered(TextureManager.WhitePixel, quad);
        }

        /// <summary>A rectangle with a border on its left and right, in one quad (see <see cref="LayeredShapes.TryBordered"/>).</summary>
        public void DrawBorderedRectangle(RectangleF area, Colour4 fill, Colour4 borderColour, float border)
        {
            var faded = borderColour.MultiplyAlpha(Opacity).ToVector4();
            if (LayeredShapes.TryBordered(area, fill.ToVector4(), faded, border, out var quad))
                quadBatch.AddLayered(TextureManager.WhitePixel, quad);
        }

        /// <summary>
        /// An antialiased ring segment (see <see cref="SdfShapes.TryArc"/>): clock-face angles in degrees, 0 up and growing
        /// clockwise, with round ends. A sweep of 0 draws nothing and 360 or more is a full ring.
        /// </summary>
        public void DrawArc(Vector2 centre, float radius, float thickness, float startDegrees, float sweepDegrees, Colour4 color)
        {
            Span<Vertex2D> vertices = stackalloc Vertex2D[4];
            if (SdfShapes.TryArc(centre, radius, thickness, startDegrees, sweepDegrees, color.ToVector4(), vertices))
                quadBatch.AddVertices(TextureManager.WhitePixel, vertices);
        }

        /// <summary>An antialiased filled triangle with optionally rounded corners (see <see cref="SdfShapes.TryTriangle"/>).</summary>
        public void DrawTriangle(Vector2 a, Vector2 b, Vector2 c, Colour4 color, float cornerRadius = 0f)
        {
            Span<Vertex2D> vertices = stackalloc Vertex2D[4];
            if (SdfShapes.TryTriangle(a, b, c, cornerRadius, color.ToVector4(), vertices))
                quadBatch.AddVertices(TextureManager.WhitePixel, vertices);
        }

        /// <summary>An antialiased straight line with round ends (see <see cref="SdfShapes.TryCapsule"/>).</summary>
        public void DrawCapsule(Vector2 from, Vector2 to, float thickness, Colour4 color)
        {
            Span<Vertex2D> vertices = stackalloc Vertex2D[4];
            if (SdfShapes.TryCapsule(from, to, thickness, color.ToVector4(), vertices))
                quadBatch.AddVertices(TextureManager.WhitePixel, vertices);
        }

        /// <summary>The watch of the drawing thread, told of the steps that end a frame; null watches nothing.</summary>
        internal TickWatch? Watch { get; set; }

        /// <summary>What the graphics driver has been given to make so far (<see cref="DriverWork"/>).</summary>
        internal DriverWork Work => new(TextureManager.Created, TextureManager.CreatedBytes, shadersFirstDrawn);

        /// <summary>Submits the frame; <paramref name="present"/> shows it in the window (false for offscreen targets).</summary>
        public void End(bool present = true)
        {
            quadBatch.Flush();
            int first = shadersDrawn & ~shadersEver;
            if (first != 0)
            {
                shadersEver |= first;
                shadersFirstDrawn += BitOperations.PopCount((uint)first);
            }
            Watch?.Step("submit");
            CommandList.End();
            GraphicsDevice.SubmitCommands(CommandList, quadBatch.Upload());
            if (present)
            {
                // Waits for the screen under vertical sync. Under OpenGL it also waits for the driver to do all it was given,
                // textures and shaders included, and for the swap of the frame before.
                Watch?.Step("present: the driver's work and the display");
                GraphicsDevice.SwapBuffers();
            }
        }

        /// <summary>
        /// Waits until the device is idle, then releases what the renderer made. A second call does nothing.
        /// </summary>
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;

            // First, because it waits for the device, and nothing below may go while a frame still uses it.
            quadBatch.Dispose();
            foreach (var pipeline in pipelines) pipeline.Dispose();
            foreach (var shader in shaders) shader.Dispose();
            projBuffer.Dispose();
            projResourceSet.Dispose();
            projLayout.Dispose();
            textureLayout.Dispose();
            linearSampler.Dispose();
            FontAtlas.Dispose();
            TextureManager.Dispose();
            CommandList.Dispose();
        }
    }
}
