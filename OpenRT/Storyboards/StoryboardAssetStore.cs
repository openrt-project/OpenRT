using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using OpenRT.Formats;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Graphics.Textures;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OpenRT.Storyboards
{
    /// <summary>Decoded storyboard image asset with its natural canvas dimensions and optional GPU texture.</summary>
    public sealed class StoryboardSpriteAsset
    {
        public int AssetIndex { get; }
        public string Path { get; }
        public int Width { get; }
        public int Height { get; }
        public Texture2D? Texture { get; }

        internal StoryboardSpriteAsset(int assetIndex, string path, int width, int height, Texture2D? texture)
        {
            AssetIndex = assetIndex;
            Path = path;
            Width = width;
            Height = height;
            Texture = texture;
        }
    }

    /// <summary>Loaded storyboard TrueType/OpenType font family with game and platform fallback faces.</summary>
    public sealed class StoryboardFontAsset
    {
        public int AssetIndex { get; }
        public string Path { get; }
        public FontFamily Family { get; }
        public FontStyle DefaultStyle { get; }
        public FontFamily[] Fallbacks { get; }

        internal StoryboardFontAsset(int assetIndex, string path, FontFamily family, FontStyle defaultStyle, FontFamily[] fallbacks)
        {
            AssetIndex = assetIndex;
            Path = path;
            Family = family;
            DefaultStyle = defaultStyle;
            Fallbacks = fallbacks;
        }

        /// <summary>Creates a font at <paramref name="fontSize"/> pixels, falling back to the face's available style if bold/regular is absent.</summary>
        public Font CreateFont(float fontSize, bool bold) =>
            StoryboardAssetStore.CreateFontWithFallbackStyle(Family, fontSize, bold, DefaultStyle);
    }

    /// <summary>Pre-rasterized static text for one <see cref="OrtbObjectKind.Text"/> storyboard object.</summary>
    public sealed class StoryboardTextAsset
    {
        public int ObjectIndex { get; }
        public int Width { get; }
        public int Height { get; }
        public Texture2D? Texture { get; }

        internal StoryboardTextAsset(int objectIndex, int width, int height, Texture2D? texture)
        {
            ObjectIndex = objectIndex;
            Width = width;
            Height = height;
            Texture = texture;
        }
    }

    /// <summary>
    /// Decodes <c>.ortb</c> image assets (PNG/JPEG), loads font assets (TTF/OTF) with game font fallbacks,
    /// and pre-rasterizes static text objects once at load time (<c>docs/formats/ortb.md</c>). Supports
    /// headless construction (<c>textureManager == null</c>) for unit tests without a graphics device.
    /// </summary>
    public sealed class StoryboardAssetStore : IDisposable
    {
        private const float TextPadding = TextLayout.LinePadding;

        private static readonly Lazy<TextLayout> SharedTextLayout = new(() => new TextLayout());

        private readonly TextureManager? textureManager;
        private readonly TextLayout textLayout;
        private readonly int maxImageDimension;
        private readonly StoryboardSpriteAsset?[] sprites;
        private readonly StoryboardFontAsset?[] fonts;
        private readonly StoryboardTextAsset?[] textObjects;
        private readonly List<Texture2D> ownedTextures = new();
        private bool disposed;

        public bool IsHeadless => textureManager == null;
        public int ImageAssetCount { get; private set; }
        public int FontAssetCount { get; private set; }
        public int PreRasterizedTextCount { get; private set; }

        public StoryboardAssetStore(
            OrtbStoryboard storyboard,
            IOrtbFileSource? fileSource = null,
            TextureManager? textureManager = null,
            OrtbLimits? limits = null,
            TextLayout? textLayout = null)
        {
            ArgumentNullException.ThrowIfNull(storyboard);

            this.textureManager = textureManager;
            this.textLayout = textLayout ?? SharedTextLayout.Value;
            OrtbLimits effectiveLimits = (limits ?? OrtbLimits.Default).ClampToDefaults();
            maxImageDimension = effectiveLimits.MaxImageDimension;

            int assetCount = storyboard.Assets?.Count ?? 0;
            int objectCount = storyboard.Objects?.Count ?? 0;
            sprites = assetCount == 0 ? Array.Empty<StoryboardSpriteAsset?>() : new StoryboardSpriteAsset?[assetCount];
            fonts = assetCount == 0 ? Array.Empty<StoryboardFontAsset?>() : new StoryboardFontAsset?[assetCount];
            textObjects = objectCount == 0 ? Array.Empty<StoryboardTextAsset?>() : new StoryboardTextAsset?[objectCount];

            try
            {
                LoadAssets(storyboard, fileSource, effectiveLimits);
                PreRasterizeTextObjects(storyboard);
            }
            catch
            {
                // Release any GPU textures uploaded before the failure so partial loads never leak VRAM.
                Dispose();
                throw;
            }
        }

        public bool TryGetSprite(int assetIndex, [NotNullWhen(true)] out StoryboardSpriteAsset? sprite)
        {
            if ((uint)assetIndex < (uint)sprites.Length && sprites[assetIndex] is StoryboardSpriteAsset found)
            {
                sprite = found;
                return true;
            }
            sprite = null;
            return false;
        }

        public bool TryGetFont(int assetIndex, [NotNullWhen(true)] out StoryboardFontAsset? font)
        {
            if ((uint)assetIndex < (uint)fonts.Length && fonts[assetIndex] is StoryboardFontAsset found)
            {
                font = found;
                return true;
            }
            font = null;
            return false;
        }

        public bool TryGetText(int objectIndex, [NotNullWhen(true)] out StoryboardTextAsset? text)
        {
            if ((uint)objectIndex < (uint)textObjects.Length && textObjects[objectIndex] is StoryboardTextAsset found)
            {
                text = found;
                return true;
            }
            text = null;
            return false;
        }

        /// <summary>
        /// Resolves a storyboard font asset (or the game's primary font when <paramref name="fontAssetIndex"/> is null)
        /// together with its fallback chain.
        /// </summary>
        public Font CreateFont(int? fontAssetIndex, float fontSize, bool bold, out FontFamily[] fallbacks)
        {
            float clampedSize = Math.Max(1f, fontSize);
            if (fontAssetIndex is int idx)
            {
                if (!TryGetFont(idx, out StoryboardFontAsset? customFont))
                    throw new InvalidDataException($"ERR_ORTB_FONT_ASSET_MISSING: font asset index {idx} is not loaded.");

                fallbacks = customFont.Fallbacks;
                return customFont.CreateFont(clampedSize, bold);
            }

            fallbacks = textLayout.BuildFallbacksFor(textLayout.PrimaryFamily);
            return CreateFontWithFallbackStyle(textLayout.PrimaryFamily, clampedSize, bold, FontStyle.Regular);
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;

            if (textureManager != null)
            {
                for (int i = 0; i < ownedTextures.Count; i++)
                    textureManager.Release(ownedTextures[i]);
            }
            ownedTextures.Clear();
        }

        private void LoadAssets(OrtbStoryboard storyboard, IOrtbFileSource? fileSource, OrtbLimits effectiveLimits)
        {
            if (storyboard.Assets == null || storyboard.Assets.Count == 0)
                return;

            int loadedFonts = 0;
            for (int i = 0; i < storyboard.Assets.Count; i++)
            {
                OrtbAsset asset = storyboard.Assets[i];
                switch (asset.Kind)
                {
                    case OrtbAssetKind.Image:
                    {
                        byte[] data = ReadRequiredAssetBytes(fileSource, asset.Path);
                        sprites[i] = LoadImageAsset(i, asset.Path, data);
                        ImageAssetCount++;
                        break;
                    }
                    case OrtbAssetKind.Font:
                    {
                        loadedFonts++;
                        if (loadedFonts > effectiveLimits.MaxFonts)
                            throw new InvalidDataException($"ERR_ORTB_LIMIT_EXCEEDED: font count exceeds limit {effectiveLimits.MaxFonts}.");

                        byte[] data = ReadRequiredAssetBytes(fileSource, asset.Path);
                        fonts[i] = LoadFontAsset(i, asset.Path, data);
                        FontAssetCount++;
                        break;
                    }
                    case OrtbAssetKind.Shader:
                        // Shader source assets (kind 2) are reserved and skipped without error per docs/formats/ortb.md.
                        break;
                }
            }
        }

        private static byte[] ReadRequiredAssetBytes(IOrtbFileSource? fileSource, string path)
        {
            if (fileSource == null || string.IsNullOrEmpty(path) || !fileSource.TryReadAllBytes(path, out byte[] data))
                throw new FileNotFoundException($"ERR_ORTB_ASSET_MISSING: storyboard asset '{path}' was not found.", path);
            return data;
        }

        private StoryboardSpriteAsset LoadImageAsset(int assetIndex, string path, byte[] data)
        {
            if (!ImageDecoding.TryDetectFormat(data, out ImageFileFormat format) || format is not (ImageFileFormat.Png or ImageFileFormat.Jpeg))
                throw new InvalidDataException($"ERR_ORTB_IMAGE_FORMAT_UNSUPPORTED: image asset '{path}' must be PNG or JPEG.");

            // A header that declares too large a side is reported as such, also when the file has no pixel data and no decoder would
            // identify it.
            if (ImageDecoding.TryReadDeclaredSize(data, out ImageHeader declared) && (declared.Width > maxImageDimension || declared.Height > maxImageDimension))
                throw new InvalidDataException($"ERR_ORTB_IMAGE_DIMENSION_EXCEEDED: image '{path}' dimensions {declared.Width}x{declared.Height} exceed {maxImageDimension}x{maxImageDimension}.");

            // Inspect dimensions before decoding pixel buffers to reject oversized images cheaply.
            ImageReadStatus identified = ImageDecoding.Identify(data, out ImageHeader header);
            if (identified != ImageReadStatus.Ok)
                throw new InvalidDataException($"ERR_ORTB_IMAGE_DECODE_FAILED: failed to identify image '{path}': {identified}.");

            if (header.Width > maxImageDimension || header.Height > maxImageDimension)
                throw new InvalidDataException($"ERR_ORTB_IMAGE_DIMENSION_EXCEEDED: image '{path}' dimensions {header.Width}x{header.Height} exceed {maxImageDimension}x{maxImageDimension}.");

            ImageReadStatus decoded = ImageDecoding.Decode(data, out RgbaImage? image, maxSide: maxImageDimension);
            if (decoded == ImageReadStatus.TooLarge)
                throw new InvalidDataException($"ERR_ORTB_IMAGE_DIMENSION_EXCEEDED: image '{path}' dimensions {header.Width}x{header.Height} exceed {maxImageDimension}x{maxImageDimension}.");
            if (decoded != ImageReadStatus.Ok || image == null)
                throw new InvalidDataException($"ERR_ORTB_IMAGE_DECODE_FAILED: failed to decode image '{path}': {decoded}.");

            if (image.Width > maxImageDimension || image.Height > maxImageDimension)
                throw new InvalidDataException($"ERR_ORTB_IMAGE_DIMENSION_EXCEEDED: image '{path}' dimensions {image.Width}x{image.Height} exceed {maxImageDimension}x{maxImageDimension}.");

            Texture2D? texture = null;
            if (textureManager != null)
            {
                texture = textureManager.CreateFromImage(image);
                ownedTextures.Add(texture);
            }

            return new StoryboardSpriteAsset(assetIndex, path, image.Width, image.Height, texture);
        }

        private StoryboardFontAsset LoadFontAsset(int assetIndex, string path, byte[] data)
        {
            try
            {
                // Isolate each font asset in its own collection so distinct assets with matching internal family names do not collide.
                var collection = new FontCollection();
                using var stream = new MemoryStream(data, writable: false);
                FontFamily family = collection.Add(stream, out FontDescription description);
                FontFamily[] fallbacks = textLayout.BuildFallbacksFor(family);
                return new StoryboardFontAsset(assetIndex, path, family, description.Style, fallbacks);
            }
            catch (Exception ex) when (ex is InvalidFontFileException or FontException or IOException)
            {
                throw new InvalidDataException($"ERR_ORTB_FONT_LOAD_FAILED: failed to load font '{path}': {ex.Message}", ex);
            }
        }

        private void PreRasterizeTextObjects(OrtbStoryboard storyboard)
        {
            if (storyboard.Objects == null || storyboard.Objects.Count == 0)
                return;

            for (int i = 0; i < storyboard.Objects.Count; i++)
            {
                OrtbObject obj = storyboard.Objects[i];
                if (obj.IsUnknown || obj.Kind != OrtbObjectKind.Text)
                    continue;

                textObjects[i] = RasterizeTextObject(i, obj);
                PreRasterizedTextCount++;
            }
        }

        private StoryboardTextAsset RasterizeTextObject(int objectIndex, OrtbObject obj)
        {
            string? text = obj.Text;
            if (string.IsNullOrEmpty(text))
                return new StoryboardTextAsset(objectIndex, 0, 0, null);

            text = TextSanitiser.Sanitise(text, OrtbLimits.DefaultMaxTextLength);
            if (text.Length == 0)
                return new StoryboardTextAsset(objectIndex, 0, 0, null);

            Font font = CreateFont(obj.AssetIndex, obj.FontSize, obj.Bold, out FontFamily[] fallbacks);

            // At 72 DPI, SixLabors.Fonts maps font size 1:1 to canvas pixels (docs/formats/ortb.md).
            var measureOptions = new RichTextOptions(font)
            {
                Origin = PointF.Empty,
                Dpi = 72,
                KerningMode = KerningMode.Standard,
                HorizontalAlignment = HorizontalAlignment.Left,
                TextAlignment = TextAlignment.Start,
                FallbackFontFamilies = fallbacks
            };

            FontRectangle bounds = TextMeasurer.MeasureBounds(text, measureOptions);
            FontRectangle advance = TextMeasurer.MeasureAdvance(text, measureOptions);

            float minLeft = MathF.Min(0f, bounds.Left);
            float minTop = MathF.Min(0f, bounds.Top);
            float contentWidth = MathF.Max(bounds.Right, advance.Width) - minLeft;
            float contentHeight = MathF.Max(bounds.Bottom, advance.Height) - minTop;

            int pixelWidth = ClampDimension(contentWidth + TextPadding * 2f, maxImageDimension);
            int pixelHeight = ClampDimension(contentHeight + TextPadding * 2f, maxImageDimension);

            var (hAlign, tAlign, originX) = obj.Align switch
            {
                OrtbTextAlign.Center => (HorizontalAlignment.Center, TextAlignment.Center, pixelWidth * 0.5f),
                OrtbTextAlign.Right => (HorizontalAlignment.Right, TextAlignment.End, pixelWidth - TextPadding),
                _ => (HorizontalAlignment.Left, TextAlignment.Start, TextPadding - minLeft)
            };

            var drawOptions = new RichTextOptions(font)
            {
                Origin = new PointF(originX, TextPadding - minTop),
                Dpi = 72,
                KerningMode = KerningMode.Standard,
                HorizontalAlignment = hAlign,
                TextAlignment = tAlign,
                FallbackFontFamilies = fallbacks
            };

            using var image = new Image<Rgba32>(pixelWidth, pixelHeight);
            image.Mutate(ctx => ctx.DrawText(drawOptions, text, Color.White));

            Texture2D? texture = null;
            if (textureManager != null)
            {
                texture = textureManager.CreateFromImage(image);
                ownedTextures.Add(texture);
            }

            return new StoryboardTextAsset(objectIndex, pixelWidth, pixelHeight, texture);
        }

        private static int ClampDimension(float pixels, int max)
        {
            if (!float.IsFinite(pixels) || pixels <= 1f) return 1;
            return pixels >= max ? max : (int)MathF.Ceiling(pixels);
        }

        internal static Font CreateFontWithFallbackStyle(FontFamily family, float fontSize, bool bold, FontStyle fallbackStyle)
        {
            FontStyle requested = bold ? FontStyle.Bold : FontStyle.Regular;
            FontStyle firstAvailable = fallbackStyle;
            bool hasAny = false;
            foreach (FontStyle available in family.GetAvailableStyles())
            {
                if (!hasAny) { firstAvailable = available; hasAny = true; }
                if (available == requested)
                    return family.CreateFont(fontSize, requested);
            }
            return family.CreateFont(fontSize, hasAny ? firstAvailable : fallbackStyle);
        }
    }
}
