using System;
using System.Numerics;
using System.Runtime.InteropServices;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics.Shaders;
using OpenRT.Graphics.Textures;
using OpenRT.Threading;
using Veldrid;

namespace OpenRT.Graphics.Batches
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct Vertex2D
    {
        public Vector2 Position;
        public Vector2 TexCoords;
        public Vector4 Color;
        public float ShapeType;
        public float ExtraParam;

        /// <summary>
        /// Outline width in pixels of a pixel rounded rectangle (shape 2 with a pixel radius), inside its edge; 0 fills it.
        /// For the sweeping band (shape 11) it is instead how far the band has crossed the quad, 0 to 1.
        /// Shapes 12 to 14 carry their own data in TexCoords, ExtraParam and Stroke (see <see cref="SdfShapes"/>), and so do
        /// the layered shapes, which have a numbering and a fragment shader of their own (see <see cref="LayeredShapes"/>).
        /// </summary>
        public float Stroke;

        public static VertexLayoutDescription VertexLayout = new(
            new VertexElementDescription("Position", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float2),
            new VertexElementDescription("TexCoords", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float2),
            new VertexElementDescription("Color", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float4),
            new VertexElementDescription("ShapeType", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float1),
            new VertexElementDescription("ExtraParam", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float1),
            new VertexElementDescription("Stroke", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float1)
        );

        public Vertex2D(Vector2 pos, Vector2 uv, Vector4 color, float shapeType = 0f, float extraParam = 0f, float stroke = 0f)
        {
            Position = pos;
            TexCoords = uv;
            Color = color;
            ShapeType = shapeType;
            ExtraParam = extraParam;
            Stroke = stroke;
        }
    }

    /// <summary>
    /// Collects a frame's quads and draws them, in the order they were added, in runs that share a texture and a fragment
    /// shader. The quads are gathered in memory and uploaded once, by <see cref="Upload"/>, just before the frame is
    /// submitted.
    /// <para>
    /// The graphics card reads the vertices after the frame was submitted, while the next frame is already being built, and a
    /// dynamic buffer is written in place on some backends. Each frame in flight therefore has a buffer of its own, which is
    /// written again only once the fence of the frame that used it last is signalled.
    /// </para>
    /// </summary>
    public class QuadBatch : IDisposable
    {
        /// <summary>
        /// How many frames have a vertex buffer of their own. On Vulkan this also limits the frames submitted and not yet finished:
        /// two keep the graphics card busy while the next is built; more would only delay the picture that shows a key press.
        /// Direct3D 11 and OpenGL signal the fence on submission and order the upload themselves, so there it limits nothing.
        /// </summary>
        public const int FramesInFlight = 2;

        public const uint MaxQuads = 16384;
        public const uint MaxVertices = MaxQuads * 4;
        public const uint MaxIndices = MaxQuads * 6;

        private static readonly uint VertexSize = (uint)Marshal.SizeOf<Vertex2D>();

        private readonly GraphicsDevice graphicsDevice;
        private readonly DeviceBuffer[] vertexBuffers = new DeviceBuffer[FramesInFlight];
        private readonly Fence[] frameFences = new Fence[FramesInFlight];
        private readonly DeviceBuffer indexBuffer;
        private readonly Vertex2D[] vertices = new Vertex2D[MaxVertices];

        private int frameSlot;
        private uint totalVerticesThisFrame = 0;
        private uint currentBatchVertexCount = 0;

        /// <summary>
        /// A factor from 0 to 1 on the alpha of every quad added from now on, for fading a group of drawings in or out. Set
        /// and restore it around that group; the batch holds colours, not draw calls, so a change takes effect on the next add.
        /// </summary>
        public float Opacity { get; set; } = 1f;

        private Matrix3x2 transform = Matrix3x2.Identity;
        private bool hasTransform;

        private Texture2D? currentTexture;
        private FragmentShaderKind currentShader;
        private readonly Action<FragmentShaderKind, Texture2D, uint, uint> onFlush;

        /// <param name="graphicsDevice">The device that holds the buffers.</param>
        /// <param name="onFlush">Draws a run: its shader, its texture, the number of its indices and the first of them.</param>
        public QuadBatch(GraphicsDevice graphicsDevice, Action<FragmentShaderKind, Texture2D, uint, uint> onFlush)
        {
            this.graphicsDevice = graphicsDevice;
            this.onFlush = onFlush;

            var factory = graphicsDevice.ResourceFactory;
            for (int i = 0; i < FramesInFlight; i++)
            {
                vertexBuffers[i] = factory.CreateBuffer(new BufferDescription(MaxVertices * VertexSize, BufferUsage.VertexBuffer | BufferUsage.Dynamic));
                // Signalled from the start: no frame has used the buffer yet, so the first wait for it returns at once.
                frameFences[i] = factory.CreateFence(signaled: true);
            }

            // 32-bit indices are required because MaxVertices (65536) and MaxIndices (98304) exceed 16-bit range.
            uint[] indices = new uint[MaxIndices];
            for (uint i = 0, v = 0; i < MaxIndices; i += 6, v += 4)
            {
                indices[i + 0] = v + 0;
                indices[i + 1] = v + 1;
                indices[i + 2] = v + 2;
                indices[i + 3] = v + 2;
                indices[i + 4] = v + 3;
                indices[i + 5] = v + 0;
            }

            indexBuffer = factory.CreateBuffer(new BufferDescription(MaxIndices * sizeof(uint), BufferUsage.IndexBuffer));
            graphicsDevice.UpdateBuffer(indexBuffer, 0, indices);
        }

        /// <summary>
        /// Sets the 2D vertex transform applied to subsequent quads. When <paramref name="active"/> is false,
        /// vertex positions bypass matrix math completely.
        /// </summary>
        public void SetTransform(Matrix3x2 transform, bool active)
        {
            this.transform = active ? transform : Matrix3x2.Identity;
            hasTransform = active;
        }

        /// <summary>Starts a frame: moves on to the next vertex buffer, waiting until the graphics card has finished with it.</summary>
        public void ResetFrame()
        {
            frameSlot = (frameSlot + 1) % FramesInFlight;
            using (TickWatch.Within("wait for the graphics card"))
                graphicsDevice.WaitForFence(frameFences[frameSlot]);
            totalVerticesThisFrame = 0;
            currentBatchVertexCount = 0;
            currentTexture = null;
            transform = Matrix3x2.Identity;
            hasTransform = false;
        }

        /// <summary>The frame's quads as added so far, four vertices each.</summary>
        internal ReadOnlySpan<Vertex2D> FrameVertices => vertices.AsSpan(0, (int)totalVerticesThisFrame);

        /// <summary>
        /// Takes the area from every quad added this frame, for something opaque that hides them all. A run already flushed
        /// reads the same vertices, which are uploaded with the frame's end, so it paints nothing either.
        /// </summary>
        public void EmptyQuads()
        {
            for (int i = 0; i < totalVerticesThisFrame; i++) vertices[i].Position = default;
        }

        public void BindBuffers(CommandList cl)
        {
            cl.SetVertexBuffer(0, vertexBuffers[frameSlot]);
            cl.SetIndexBuffer(indexBuffer, IndexFormat.UInt32);
        }

        public void AddQuad(Texture2D texture, Quad quad, Colour4 color, float shapeType = 0f, float extraParam = 0f, float stroke = 0f)
        {
            AddQuad(texture, quad, color, color, color, color, shapeType, extraParam, stroke);
        }

        /// <summary>
        /// Four ready-made vertices as one quad (top left, top right, bottom right, bottom left), for shapes whose vertices
        /// carry their own data (see <see cref="SdfShapes"/>). They are drawn with <see cref="FragmentShaderKind.Single"/>,
        /// as every quad of <see cref="AddQuad(Texture2D, Quad, Colour4, float, float, float)"/> is.
        /// </summary>
        public void AddVertices(Texture2D texture, ReadOnlySpan<Vertex2D> quadVertices)
        {
            if (quadVertices.Length != 4) throw new ArgumentException("A quad has four vertices.", nameof(quadVertices));

            uint v = Reserve(texture, FragmentShaderKind.Single);
            quadVertices.CopyTo(vertices.AsSpan((int)v, 4));
            Place(v);
        }

        /// <summary>A shape of several layers, drawn with <see cref="FragmentShaderKind.Layered"/>.</summary>
        /// <param name="texture">Bound for the run. That shader samples none, so this is the one white pixel.</param>
        /// <param name="quad">The shape, from <see cref="LayeredShapes"/>.</param>
        public void AddLayered(Texture2D texture, in LayeredQuad quad)
        {
            uint v = Reserve(texture, FragmentShaderKind.Layered);
            quad.CopyTo(vertices.AsSpan((int)v, 4));
            Place(v);
        }

        // Takes the four ready-made vertices at v into the running batch, moved and faded as every quad is.
        private void Place(uint v)
        {
            if (hasTransform)
            {
                for (uint i = v; i < v + 4; i++)
                    vertices[i].Position = Vector2.Transform(vertices[i].Position, transform);
            }
            if (Opacity != 1f)
            {
                for (uint i = v; i < v + 4; i++) vertices[i].Color.W *= Opacity;
            }
            totalVerticesThisFrame += 4;
            currentBatchVertexCount += 4;
        }

        /// <summary>
        /// The first vertex of the next quad of <paramref name="texture"/> and <paramref name="shader"/>; flushes first when
        /// the running batch holds another texture or is drawn with another shader, so quads are drawn in the order they
        /// were added. A frame holds at most <see cref="MaxQuads"/> quads: flushing does not free room in the frame's buffer,
        /// so the quad after that throws.
        /// </summary>
        private uint Reserve(Texture2D texture, FragmentShaderKind shader)
        {
            if (currentTexture != null && (currentTexture != texture || currentShader != shader)
                || totalVerticesThisFrame + 4 > MaxVertices)
            {
                Flush();
            }

            if (totalVerticesThisFrame + 4 > MaxVertices)
                throw new InvalidOperationException($"ERR_QUADBATCH_CAPACITY: frame exceeded MaxQuads ({MaxQuads}).");

            currentTexture = texture;
            currentShader = shader;
            return totalVerticesThisFrame;
        }

        private Vector4 Faded(Colour4 colour)
        {
            var v = colour.ToVector4();
            v.W *= Opacity;
            return v;
        }

        /// <summary>A quad with a colour per corner; the shader blends them across the quad (gradients).</summary>
        public void AddQuad(Texture2D texture, Quad quad, Colour4 topLeft, Colour4 topRight, Colour4 bottomLeft, Colour4 bottomRight, float shapeType = 0f, float extraParam = 0f, float stroke = 0f)
        {
            uint v = Reserve(texture, FragmentShaderKind.Single);
            if (hasTransform)
                quad = quad.Transform(transform);

            vertices[v + 0] = new Vertex2D(quad.TopLeft, new Vector2(0, 0), Faded(topLeft), shapeType, extraParam, stroke);
            vertices[v + 1] = new Vertex2D(quad.TopRight, new Vector2(1, 0), Faded(topRight), shapeType, extraParam, stroke);
            vertices[v + 2] = new Vertex2D(quad.BottomRight, new Vector2(1, 1), Faded(bottomRight), shapeType, extraParam, stroke);
            vertices[v + 3] = new Vertex2D(quad.BottomLeft, new Vector2(0, 1), Faded(bottomLeft), shapeType, extraParam, stroke);

            totalVerticesThisFrame += 4;
            currentBatchVertexCount += 4;
        }

        public void Flush()
        {
            if (currentBatchVertexCount == 0 || currentTexture == null) return;

            uint startVertex = totalVerticesThisFrame - currentBatchVertexCount;
            uint startIndex = (startVertex / 4) * 6;
            uint indexCount = (currentBatchVertexCount / 4) * 6;

            onFlush(currentShader, currentTexture, indexCount, startIndex);

            currentBatchVertexCount = 0;
            currentTexture = null;
        }

        /// <summary>
        /// Uploads the frame's quads and returns the fence to submit the frame with. Call it after the last <see cref="Flush"/>
        /// and submit right after: the fence is no longer signalled, and the next wait for this buffer lasts until it is.
        /// </summary>
        public Fence Upload()
        {
            if (totalVerticesThisFrame > 0)
            {
                // Rounded up because some backends keep a staging buffer for every new largest size. The buffer's own size is a power
                // of two, so the rounded count never passes its end.
                int count = (int)BitOperations.RoundUpToPowerOf2(totalVerticesThisFrame);
                graphicsDevice.UpdateBuffer(vertexBuffers[frameSlot], 0, vertices.AsSpan(0, count));
            }

            var fence = frameFences[frameSlot];
            graphicsDevice.ResetFence(fence);
            return fence;
        }

        /// <summary>
        /// Waits until the device is idle, then releases the buffers and fences. The frames' own fences are not enough: until a frame
        /// has been drawn, none of them covers the upload of the indices, which may still be queued. On Direct3D 11 and OpenGL
        /// this does not wait for the graphics card; there the driver keeps what it still uses.
        /// </summary>
        public void Dispose()
        {
            graphicsDevice.WaitForIdle();
            foreach (var buffer in vertexBuffers) buffer.Dispose();
            foreach (var fence in frameFences) fence.Dispose();
            indexBuffer.Dispose();
        }
    }
}
