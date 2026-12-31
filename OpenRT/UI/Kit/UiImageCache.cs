using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Textures;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// Map art prepared for the UI: cropped to fill a box (centre crop), scaled down to the box's pixels,
    /// optionally blurred, and uploaded once per size. Blurring happens on the CPU at the requested
    /// (small) size, so a backdrop blurred at 480×270 and stretched to the screen costs one upload.
    /// <para>
    /// With <see cref="LazyLoading"/> on, a missing image is requested from background workers and the caller draws its
    /// placeholder meanwhile; only the texture upload runs on the draw thread, a few images per frame
    /// (<see cref="UploadBudget"/>). Without it, a missing image is decoded inside the call.
    /// </para>
    /// </summary>
    public sealed class UiImageCache : IDisposable
    {
        /// <summary>Uploaded art is kept until it passes this size; the least recently drawn goes first.</summary>
        public const long DefaultBudgetBytes = 256L * 1024 * 1024;

        /// <summary>
        /// Art with more pixels than this is large: a cover this big (the selected song's picture, the backdrop) waits
        /// <see cref="SelectionDebouncer.DefaultDelayMs"/> before it is loaded, while thumbnails load at once. The backdrop
        /// and cover slots keep showing the previous ready picture during a brief grace window while the next one loads.
        /// </summary>
        public const int LargeArtPixels = 20_000;

        /// <summary>
        /// How long a cover slot keeps showing the previous ready texture while the newly selected song's cover unpacks or
        /// decodes off-thread, avoiding a brief placeholder shimmer flash. Covers the selection settle delay plus fast decodes.
        /// </summary>
        public const double CoverGraceSeconds = 0.25;

        // Worker threads decode with JPEG scaling, so two keep up with a fast scroll without taking the cores the
        // update and draw threads need.
        private const int DecodeThreads = 2;

        // Decoded images waiting for their upload; workers pause beyond this so a long scroll does not pile up pixels.
        private const int MaxReadyImages = 16;

        // Colours are measured on a thumbnail-sized decode: 24×24 is the largest size they are averaged at.
        private const int MeasureSize = 64;

        private enum ArtKind { Cover, Row, Wallpaper }

        private readonly record struct ArtJob(ArtKind Kind, string Path, int Width, int Height, float Blur, UiRowArt? Style, Colour4? Tone);

        // The worker gives the image away when it enqueues it and never touches it again, so the draw thread uploads the
        // image's own pixel array without a copy. Every image queued here is a fresh result, never a reused buffer.
        private readonly record struct ReadyArt(string Key, RgbaImage? Image);

        private readonly TextureManager textures;
        private readonly BudgetedCache<Texture2D> covers;
        private readonly Dictionary<string, (Colour4? Average, Colour4? Vibrant)> measured = new();
        // The key of the last texture shown in each large-art slot, drawn while the next one loads. It is read through the
        // cache, so the picture counts as used and an evicted one is never drawn.
        private readonly Dictionary<string, string> lastShown = new();
        private readonly Dictionary<string, SlotTransition> slotTransitions = new();
        private readonly ArtHandOver handOver = new();

        private struct SlotTransition
        {
            public string? PendingKey;
            public double WaitingSinceSeconds;
            public string? FadeFromKey;
            public double ArrivedSeconds;
            public long LastFrame;
        }
        private readonly ArtLoadQueue<string, ArtJob> queue = new();
        private readonly ConcurrentQueue<ReadyArt> ready = new();
        private readonly SemaphoreSlim wake = new(0);
        private readonly List<Thread> workers = new();
        private readonly object sync = new();
        private long lastFrame = -1;
        private volatile bool disposed;

        public UiImageCache(TextureManager textures, long budgetBytes = DefaultBudgetBytes)
        {
            this.textures = textures;
            // An evicted texture may have been drawn earlier this frame, so it is released (disposed a few frames
            // later) rather than disposed now.
            covers = new BudgetedCache<Texture2D>(budgetBytes, t => (long)t.DeviceTexture.Width * t.DeviceTexture.Height * 4, textures.Release);
        }

        /// <summary>
        /// Whether a missing image is requested from background workers (true) or decoded inside the call (false, the default).
        /// A screen that draws every frame turns it on; a one-off capture that must show every image leaves it off.
        /// </summary>
        public bool LazyLoading { get; set; }

        /// <summary>
        /// The UI clock in seconds, set by the owner of the frame before drawing. Placeholders animate from it and the hand-over
        /// from placeholder to art is timed on it, so a fixed value gives a repeatable frame.
        /// </summary>
        public double ClockSeconds { get; set; }

        /// <summary>
        /// A hook that reports art as still loading or missing whatever the cache holds: given the art's file and whether it is a
        /// large cover, it returns the state to show, or null for the real one. Visual snapshots use it to capture those states
        /// without depending on worker timing; it is null in play.
        /// </summary>
        public Func<string, bool, ArtState?>? ForcedState { get; set; }

        /// <summary>
        /// Starts a frame (draw thread, before drawing): requests that were not repeated since the last frame have scrolled away and are
        /// dropped, and decoded images are uploaded within the frame's budget. Calling it again within the same frame does nothing.
        /// </summary>
        public void BeginFrame()
        {
            long frame = textures.Frame;
            lock (sync)
            {
                if (frame == lastFrame) return;
                lastFrame = frame;
                queue.BeginFrame();
                handOver.Prune(frame);
                PruneSlotTransitions(frame);
                UploadReady(frame);
                if (UiBusy.IsTracking && (queue.Count > 0 || !ready.IsEmpty)) UiBusy.Report(BusySource.ArtLoad);
            }
        }

        private static string CoverKey(string path, int width, int height, float blur) => $"{path}|{width}|{height}|{blur}";

        /// <summary>The image cropped to fill <paramref name="width"/>×<paramref name="height"/> pixels; null when the file is missing or unreadable, or not loaded yet. While a large cover loads or unpacks, the slot's previous picture stands in, so a backdrop changes from one song's to the next's without a gap.</summary>
        public Texture2D? Cover(string? path, int width, int height, float blur = 0f, bool pending = false)
        {
            if (width <= 0 || height <= 0) return null;
            bool large = (long)width * height > LargeArtPixels;
            string? slot = large ? $"cover|{width}|{height}|{blur}" : null;
            if (string.IsNullOrEmpty(path))
            {
                if (slot == null) return null;
                lock (sync)
                {
                    if (!pending)
                    {
                        lastShown.Remove(slot);
                        return null;
                    }
                    return lastShown.TryGetValue(slot, out var previousKey) && covers.Contains(previousKey)
                        ? covers.Get(previousKey, () => null)
                        : null;
                }
            }
            return Resolve(CoverKey(path, width, height, blur), slot, large,
                new ArtJob(ArtKind.Cover, path, width, height, blur, null, null)).Texture;
        }

        /// <summary>
        /// The image cropped to fill <paramref name="width"/>×<paramref name="height"/> pixels, with what a screen needs to draw
        /// its placeholder or transition from a shared slot's previous ready cover: when the caller passes an explicit non-null
        /// <paramref name="slot"/>, the slot keeps its previous ready texture while the next cover unpacks or decodes within
        /// <see cref="CoverGraceSeconds"/> instead of flashing the placeholder shimmer, then crossfades smoothly into the new
        /// texture once uploaded. Multi-card views leave <paramref name="slot"/> null so sibling cards never share state. Falls
        /// back to the placeholder when the song has no art or loading exceeds the grace window. Draw thread; with
        /// <see cref="LazyLoading"/> on it never blocks on a decode.
        /// </summary>
        public ArtView CoverArt(string? path, int width, int height, bool pending = false, string? slot = null)
        {
            if (width <= 0 || height <= 0) return new ArtView(null, ArtState.Missing, 1f);
            bool large = (long)width * height > LargeArtPixels;
            string? effectiveSlot = slot;
            if (string.IsNullOrEmpty(path))
            {
                lock (sync)
                {
                    long frame = textures.Frame;
                    if (!pending)
                    {
                        if (effectiveSlot != null)
                        {
                            lastShown.Remove(effectiveSlot);
                            slotTransitions.Remove(effectiveSlot);
                        }
                        return new ArtView(null, ArtState.Missing, 1f);
                    }
                    UiBusy.Report(BusySource.ArtLoad);
                    if (effectiveSlot != null && TryHoldSlotPrevious(effectiveSlot, "", frame, out var held))
                        return new ArtView(held, ArtState.Loading, 0f);
                    return new ArtView(null, ArtState.Loading, 1f);
                }
            }
            // A forced state can only hide art: Ready always comes with a texture.
            if (ForcedState?.Invoke(path, large) is { } forced && forced != ArtState.Ready) return new ArtView(null, forced, 1f);

            string key = CoverKey(path, width, height, 0f);
            lock (sync)
            {
                var (texture, state) = Resolve(key, null, large, new ArtJob(ArtKind.Cover, path, width, height, 0f, null, null));
                long frame = textures.Frame;
                switch (state)
                {
                    case ArtState.Loading:
                        UiBusy.Report(BusySource.ArtLoad);
                        if (effectiveSlot != null && TryHoldSlotPrevious(effectiveSlot, key, frame, out var held))
                            return new ArtView(held, ArtState.Loading, 0f);
                        handOver.Waiting(key, frame);
                        return new ArtView(null, ArtState.Loading, 1f);
                    case ArtState.Missing:
                        handOver.Forget(key);
                        if (effectiveSlot != null)
                        {
                            lastShown.Remove(effectiveSlot);
                            slotTransitions.Remove(effectiveSlot);
                        }
                        return new ArtView(null, ArtState.Missing, 1f);
                    default:
                        float cover = handOver.Arrived(key, ClockSeconds, frame);
                        Texture2D? prevTex = null;
                        float prevOpacity = 0f;
                        if (effectiveSlot != null)
                            ResolveSlotReady(effectiveSlot, key, cover, frame, out prevTex, out prevOpacity);
                        if (cover > 0f) UiBusy.Report(BusySource.ArtFade);
                        return new ArtView(texture, ArtState.Ready, cover, prevTex, prevOpacity);
                }
            }
        }

        private bool TryHoldSlotPrevious(string slot, string targetKey, long frame, out Texture2D? held)
        {
            held = null;
            if (!lastShown.TryGetValue(slot, out var prevKey) || !covers.Contains(prevKey))
                return false;

            bool hasEntry = slotTransitions.TryGetValue(slot, out var tr);
            bool continuingFromUnpack = hasEntry && tr.PendingKey == "" && targetKey.Length > 0;
            if (!hasEntry
                || (!string.Equals(tr.PendingKey, targetKey, StringComparison.Ordinal) && !continuingFromUnpack)
                || ClockSeconds < tr.WaitingSinceSeconds)
            {
                tr = new SlotTransition
                {
                    PendingKey = targetKey,
                    WaitingSinceSeconds = ClockSeconds,
                    FadeFromKey = null,
                    LastFrame = frame
                };
            }
            else
            {
                tr.PendingKey = targetKey;
                tr.FadeFromKey = null;
                tr.LastFrame = frame;
            }

            double elapsed = ClockSeconds - tr.WaitingSinceSeconds;
            slotTransitions[slot] = tr;
            if (elapsed >= CoverGraceSeconds) return false;

            held = covers.Get(prevKey, () => null);
            return held != null;
        }

        private void ResolveSlotReady(string slot, string key, float placeholderCover, long frame, out Texture2D? prevTex, out float prevOpacity)
        {
            prevTex = null;
            prevOpacity = 0f;
            bool changed = lastShown.TryGetValue(slot, out var prevKey) && !string.Equals(prevKey, key, StringComparison.Ordinal);
            if (changed)
            {
                if (LazyLoading && placeholderCover <= 0f && covers.Contains(prevKey!))
                {
                    slotTransitions[slot] = new SlotTransition
                    {
                        PendingKey = null,
                        FadeFromKey = prevKey,
                        ArrivedSeconds = ClockSeconds,
                        LastFrame = frame
                    };
                }
                else
                {
                    slotTransitions.Remove(slot);
                }
            }
            lastShown[slot] = key;

            if (!slotTransitions.TryGetValue(slot, out var tr)) return;
            if (tr.FadeFromKey == null || string.Equals(tr.FadeFromKey, key, StringComparison.Ordinal) || !covers.Contains(tr.FadeFromKey))
            {
                slotTransitions.Remove(slot);
                return;
            }

            double arrived = tr.ArrivedSeconds > ClockSeconds ? ClockSeconds : tr.ArrivedSeconds;
            float op = ArtPlaceholder.HandOverOpacity(ClockSeconds - arrived);
            if (op <= 0f)
            {
                slotTransitions.Remove(slot);
                return;
            }

            prevTex = covers.Get(tr.FadeFromKey, () => null);
            if (prevTex == null)
            {
                slotTransitions.Remove(slot);
                return;
            }

            prevOpacity = op;
            slotTransitions[slot] = new SlotTransition
            {
                PendingKey = null,
                FadeFromKey = tr.FadeFromKey,
                ArrivedSeconds = arrived,
                LastFrame = frame
            };
            UiBusy.Report(BusySource.ArtFade);
        }

        private void PruneSlotTransitions(long frame)
        {
            if (slotTransitions.Count == 0) return;
            List<string>? stale = null;
            foreach (var (key, entry) in slotTransitions)
            {
                if (entry.LastFrame < frame - 1) (stale ??= new List<string>()).Add(key);
            }
            if (stale == null) return;
            foreach (var key in stale) slotTransitions.Remove(key);
        }

        /// <summary>Builds the stamped cache key used by <see cref="Avatar"/>.</summary>
        public static string AvatarKey(string fullPath, long writeTicks, int size) =>
            $"{fullPath}@{writeTicks}|{size}|{size}|0";

        /// <summary>
        /// Profile picture at <paramref name="fullPath"/> stamped with <paramref name="writeTicks"/>, centre-cropped to
        /// <paramref name="size"/>×<paramref name="size"/> pixels so overwriting the file refreshes immediately.
        /// </summary>
        public ArtView Avatar(string fullPath, long writeTicks, int size)
        {
            if (string.IsNullOrEmpty(fullPath) || size <= 0) return new ArtView(null, ArtState.Missing, 1f);
            bool large = (long)size * size > LargeArtPixels;
            if (ForcedState?.Invoke(fullPath, large) is { } forced && forced != ArtState.Ready) return new ArtView(null, forced, 1f);

            string key = AvatarKey(fullPath, writeTicks, size);
            lock (sync)
            {
                var (texture, state) = Resolve(key, null, settle: false, new ArtJob(ArtKind.Cover, fullPath, size, size, 0f, null, null));
                long frame = textures.Frame;
                switch (state)
                {
                    case ArtState.Loading:
                        handOver.Waiting(key, frame);
                        UiBusy.Report(BusySource.ArtLoad);
                        return new ArtView(null, ArtState.Loading, 1f);
                    case ArtState.Missing:
                        handOver.Forget(key);
                        return new ArtView(null, ArtState.Missing, 1f);
                    default:
                        float cover = handOver.Arrived(key, ClockSeconds, frame);
                        if (cover > 0f) UiBusy.Report(BusySource.ArtFade);
                        return new ArtView(texture, ArtState.Ready, cover);
                }
            }
        }

        /// <summary>
        /// The image scaled down to cover <paramref name="width"/>×<paramref name="height"/> pixels and no further (never enlarged),
        /// for a picture stretched over the whole window; its aspect ratio is kept. While it loads, the previous wallpaper stays.
        /// </summary>
        /// <param name="settle">Whether to wait for the request to be stable first (browsing a list) or load at once (starting a play).</param>
        public Texture2D? Wallpaper(string? path, int width, int height, bool settle)
        {
            if (string.IsNullOrEmpty(path) || width <= 0 || height <= 0) return null;
            return Resolve($"wallpaper|{path}|{width}|{height}", "wallpaper", settle,
                new ArtJob(ArtKind.Wallpaper, path, width, height, 0f, null, null)).Texture;
        }

        /// <summary>
        /// Map art laid into a song row of <paramref name="width"/>×<paramref name="height"/> pixels as
        /// <paramref name="style"/> asks: cropped around its focus, blurred under the shade when the style blurs,
        /// and dithered against banding. With a <paramref name="tone"/> the shade is mixed from it into one opaque
        /// texture; without one the shade is transparency, so whatever is drawn under the art (a panel face whose
        /// colour animates) shows through without a new texture per frame. Null when the file is missing or unreadable, or not loaded yet.
        /// </summary>
        public Texture2D? RowArt(string? path, int width, int height, UiRowArt style, Colour4? tone)
        {
            if (string.IsNullOrEmpty(path) || width <= 0 || height <= 0) return null;
            string shade = string.Join(";", style.Shade.Select(s => string.Join(",", s)));
            string toneKey = tone is { } t ? $"{t.R},{t.G},{t.B}" : "under";
            string key = $"row|{path}|{width}|{height}|{shade}|{style.Slant}|{style.Blur}|{style.Focus}|{toneKey}";
            return Resolve(key, null, false, new ArtJob(ArtKind.Row, path, width, height, 0f, style, tone)).Texture;
        }

        /// <summary>
        /// The texture for <paramref name="key"/> and how its art stands: stored (ready, or stored as missing), decoded here when
        /// loading is not lazy, or requested from the workers (loading). A request is repeated on every frame the art is drawn,
        /// so the queue knows what is still on screen. A texture of a <paramref name="slot"/> that is not ready yet is replaced
        /// by the slot's previous texture, so a picture drawn behind the screen changes from one song's to the next's without
        /// a gap; the state stays <see cref="ArtState.Loading"/> then.
        /// </summary>
        private (Texture2D? Texture, ArtState State) Resolve(string key, string? slot, bool settle, ArtJob job)
        {
            lock (sync)
            {
                if (covers.Contains(key))
                {
                    var stored = covers.Get(key, () => null);
                    if (stored != null && slot != null) lastShown[slot] = key;
                    return (stored, stored != null ? ArtState.Ready : ArtState.Missing);
                }

                if (!LazyLoading)
                {
                    var made = covers.Get(key, () =>
                    {
                        var image = Render(job);
                        return image == null ? null : textures.CreateFromImage(image);
                    });
                    if (made != null && slot != null) lastShown[slot] = key;
                    return (made, made != null ? ArtState.Ready : ArtState.Missing);
                }

                // Only a new request wakes a worker; the same request is repeated every frame.
                bool isNew = !queue.Contains(key);
                queue.Want(key, job, NowMs(), settle ? SelectionDebouncer.DefaultDelayMs : 0.0);
                EnsureWorkers();
                if (isNew) wake.Release();
                var standIn = slot != null && lastShown.TryGetValue(slot, out var previousKey) && covers.Contains(previousKey) ? covers.Get(previousKey, () => null) : null;
                return (standIn, ArtState.Loading);
            }
        }

        private static double NowMs() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

        private void EnsureWorkers()
        {
            if (workers.Count > 0 || disposed) return;
            for (int i = 0; i < DecodeThreads; i++)
            {
                var worker = new Thread(DecodeLoop) { Name = $"OpenRT art decoder {i + 1}", IsBackground = true, Priority = ThreadPriority.BelowNormal };
                workers.Add(worker);
                worker.Start();
            }
        }

        private void DecodeLoop()
        {
            while (!disposed)
            {
                if (ready.Count >= MaxReadyImages || !queue.TryTake(NowMs(), out var key, out var job))
                {
                    // Polled, because a request may become ready by the clock alone once its settle time has passed.
                    wake.Wait(20);
                    continue;
                }

                RgbaImage? image = null;
                try
                {
                    image = Render(job);
                }
                catch (Exception ex)
                {
                    // A decoder fault must not end the worker; the art is cached as missing instead of being retried every frame.
                    Console.WriteLine($"[WARN] ERR_UI_ART_RENDER_FAILED: {job.Path}: {ex.Message}");
                }
                ready.Enqueue(new ReadyArt(key, image));
                // A worker still decoding when Dispose gave up waiting for it enqueues after Dispose drained the queue. Dispose
                // sets the flag before it drains, so either this check sees the flag or Dispose's drain sees the image.
                if (disposed) DrainReady();
            }
        }

        private void DrainReady()
        {
            ready.Clear();
        }

        /// <summary>Uploads decoded images within the frame's budget, shared with the other sources of uploads (draw thread, under the lock).</summary>
        private void UploadReady(long frame)
        {
            var budget = textures.Uploads;
            budget.Join(frame, ready.Count);
            while (ready.TryPeek(out var next))
            {
                long pixels = next.Image == null ? 0 : (long)next.Image.Width * next.Image.Height;
                if (!budget.TryClaim(pixels)) break;
                ready.TryDequeue(out next);

                // A failed upload must still release the key, or that art could never be requested again.
                try
                {
                    // Art decoded inline for the same key in the meantime wins; its twin is dropped.
                    if (!covers.Contains(next.Key))
                    {
                        var image = next.Image;
                        covers.Get(next.Key, () => image == null ? null : textures.CreateFromImage(image));
                    }
                }
                finally
                {
                    queue.Complete(next.Key);
                }
            }
        }

        private static RgbaImage? Render(ArtJob job)
        {
            switch (job.Kind)
            {
                case ArtKind.Cover:
                {
                    var image = ArtImageLoader.Load(job.Path, job.Width, job.Height);
                    if (image == null) return null;
                    // The loader's result is already the box's size when the file has the box's shape; it is a fresh picture
                    // nobody else holds, so it is used as it is instead of copied (an inline decode runs on the draw thread).
                    var covered = image.Width == job.Width && image.Height == job.Height ? image : ImageProcessing.ResizeToCover(image, job.Width, job.Height);
                    return job.Blur > 0f ? ImageProcessing.GaussianBlur(covered, job.Blur) : covered;
                }
                case ArtKind.Row:
                {
                    var image = ArtImageLoader.Load(job.Path, job.Width, job.Height);
                    return image == null ? null : ComposeRow(image, job.Width, job.Height, job.Style!, job.Tone);
                }
                default:
                {
                    var image = ArtImageLoader.Load(job.Path, job.Width, job.Height);
                    if (image == null) return null;
                    float scale = Math.Min(1f, Math.Max((float)job.Width / image.Width, (float)job.Height / image.Height));
                    return scale < 1f
                        ? ImageProcessing.Resize(image, Math.Max(1, (int)MathF.Round(image.Width * scale)), Math.Max(1, (int)MathF.Round(image.Height * scale)))
                        : image;
                }
            }
        }

        // A 4×4 ordered-dither matrix: a sub-step offset per pixel turns 8-bit gradient bands into fine noise.
        private static readonly int[] Bayer = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

        /// <summary>The row image <see cref="RowArt"/> uploads.</summary>
        public static RgbaImage ComposeRow(RgbaImage source, int width, int height, UiRowArt style, Colour4? tone)
        {
            var art = CropAround(source, width, height, style.Focus);
            var soft = style.Blur > 0f ? ImageProcessing.GaussianBlur(art, style.Blur) : null;

            // Both pictures are width×height, so one index addresses the same pixel in each.
            var sharpPixels = art.Pixels;
            var softPixels = soft?.Pixels;

            float strongest = 0f;
            foreach (var stop in style.Shade) strongest = Math.Max(strongest, stop[1]);
            var output = new RgbaPixel[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    // A slant shifts each line's shade sideways: the top leans right, the bottom left.
                    float position = (x + style.Slant * (y - height / 2f)) / width;
                    float shade = Math.Clamp(style.ShadeAt(position), 0f, 1f);
                    var p = sharpPixels[y * width + x];
                    float pr = p.R / 255f, pg = p.G / 255f, pb = p.B / 255f;
                    if (softPixels != null && strongest > 0f)
                    {
                        // The blur follows the shade: full where the shade is strongest, gone where it is clear.
                        float mix = shade / strongest;
                        var q = softPixels[y * width + x];
                        pr += (q.R / 255f - pr) * mix;
                        pg += (q.G / 255f - pg) * mix;
                        pb += (q.B / 255f - pb) * mix;
                    }
                    float dither = (Bayer[(y & 3) * 4 + (x & 3)] + 0.5f) / 16f - 0.5f;
                    output[y * width + x] = tone is { } t
                        ? new RgbaPixel(Quantise(pr + (t.R - pr) * shade, dither), Quantise(pg + (t.G - pg) * shade, dither), Quantise(pb + (t.B - pb) * shade, dither), 255)
                        : new RgbaPixel(Quantise(pr, dither), Quantise(pg, dither), Quantise(pb, dither), Quantise(1f - shade, dither));
                }
            }
            return new RgbaImage(output, width, height);
        }

        private static byte Quantise(float channel, float dither) => (byte)Math.Clamp((int)MathF.Round(channel * 255f + dither), 0, 255);

        /// <summary>
        /// <paramref name="source"/> scaled to cover <paramref name="width"/>×<paramref name="height"/>, centred
        /// across and centred on <paramref name="focus"/> (a fraction of the height) down, kept inside the image.
        /// </summary>
        public static RgbaImage CropAround(RgbaImage source, int width, int height, float focus)
        {
            float scale = Math.Max((float)width / source.Width, (float)height / source.Height);
            int cropWidth = Math.Clamp((int)MathF.Round(width / scale), 1, source.Width);
            int cropHeight = Math.Clamp((int)MathF.Round(height / scale), 1, source.Height);
            int x = (source.Width - cropWidth) / 2;
            int y = Math.Clamp((int)MathF.Round(source.Height * Math.Clamp(focus, 0f, 1f) - cropHeight / 2f), 0, source.Height - cropHeight);
            return ImageProcessing.Resize(ImageProcessing.Crop(source, x, y, cropWidth, cropHeight), width, height);
        }

        /// <summary>
        /// The image's average colour, brightened so its strongest channel reaches 0.85 (a photo's raw
        /// average is a muddy grey-brown); null when the file is missing or unreadable.
        /// </summary>
        public Colour4? AverageColour(string? path) => string.IsNullOrEmpty(path) ? null : Measure(path).Average;

        /// <summary>
        /// The image's most colourful tone: an average of its pixels weighted by how saturated and bright
        /// each is, so a few vivid areas outweigh large dull ones; null when the file is missing or unreadable.
        /// </summary>
        public Colour4? VibrantColour(string? path) => string.IsNullOrEmpty(path) ? null : Measure(path).Vibrant;

        /// <summary>
        /// Both colours of the image at <paramref name="path"/> from one small decode, cached. The decode runs outside the lock, so a
        /// worker measuring a song's colours never holds up the draw thread's thumbnails.
        /// </summary>
        private (Colour4? Average, Colour4? Vibrant) Measure(string path)
        {
            lock (sync)
            {
                if (measured.TryGetValue(path, out var cached)) return cached;
            }

            (Colour4?, Colour4?) value = (null, null);
            var image = ArtImageLoader.Load(path, MeasureSize, MeasureSize);
            if (image != null) value = (Average(image), Vibrant(image));
            lock (sync) measured[path] = value;
            return value;
        }

        private static Colour4 Average(RgbaImage source)
        {
            var image = ImageProcessing.Resize(source, 16, 16);
            double r = 0, g = 0, b = 0;
            int count = 0;
            foreach (var pixel in image.Pixels)
            {
                r += pixel.R; g += pixel.G; b += pixel.B;
                count++;
            }
            float rf = (float)(r / count / 255.0), gf = (float)(g / count / 255.0), bf = (float)(b / count / 255.0);
            float scale = 0.85f / Math.Max(0.05f, Math.Max(rf, Math.Max(gf, bf)));
            return new Colour4(Math.Min(1f, rf * scale), Math.Min(1f, gf * scale), Math.Min(1f, bf * scale), 1f);
        }

        private static Colour4 Vibrant(RgbaImage source)
        {
            var image = ImageProcessing.Resize(source, 24, 24);
            double r = 0, g = 0, b = 0, total = 0;
            foreach (var pixel in image.Pixels)
            {
                var colour = new Colour4(pixel.R / 255f, pixel.G / 255f, pixel.B / 255f, 1f);
                var (_, s, l) = UiColourMath.ToHsl(colour);
                double weight = s * s * (1.0 - Math.Abs(l - 0.5) * 2.0) + 1e-4;
                r += colour.R * weight; g += colour.G * weight; b += colour.B * weight;
                total += weight;
            }
            return new Colour4((float)(r / total), (float)(g / total), (float)(b / total), 1f);
        }

        public void Dispose()
        {
            disposed = true;
            wake.Release(DecodeThreads);
            foreach (var worker in workers) worker.Join(2000);
            lock (sync)
            {
                DrainReady();
                queue.Clear();
                lastShown.Clear();
                slotTransitions.Clear();
                covers.Clear();
                measured.Clear();
            }
        }
    }
}
