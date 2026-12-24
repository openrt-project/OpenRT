using System;
using System.IO;
using OpenRT.Graphics;
using OpenRT.Library;

namespace OpenRT.UI.Kit
{
    /// <summary>Reads map art for the UI at the size it is shown, not the size it was made.</summary>
    public static class ArtImageLoader
    {
        /// <summary>
        /// The image at <paramref name="path"/>, decoded to cover <paramref name="minWidth"/>×<paramref name="minHeight"/> (both
        /// sides at least that long): the smallest picture of the file's own shape that does, never enlarged. A JPEG is decoded
        /// straight to a fraction of its size (a 4K background to at most an eighth per side), which costs a fraction of a full
        /// decode and never allocates the full pixel buffer; other formats are decoded whole and then shrunk to the same size, so
        /// the caller still resizes to the exact size it needs. Only the first frame of an animated image is read. Null when
        /// the file is missing, cannot be read, is not an image, is in a format the app does not read, is corrupt, or is larger
        /// than <see cref="ImageDecoding.MaxSide"/> or <see cref="ImageDecoding.MaxPixels"/> allow; all but a missing file are logged.
        /// </summary>
        public static RgbaImage? Load(string path, int minWidth, int minHeight)
        {
            if (!File.Exists(path)) return null;
            try
            {
                // A file that starts like no allowed image is refused from its first bytes, before the whole file is read.
                Span<byte> start = stackalloc byte[12];
                int read;
                using (FileStream stream = SongFiles.OpenShared(path)) read = stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
                if (!ImageDecoding.TryDetectFormat(start[..read], out _))
                {
                    Console.WriteLine($"[WARN] ERR_UI_IMAGE_UNREADABLE: {path}: {ImageDecoding.Identify(start[..read], out _)}");
                    return null;
                }

                // A box side below 1 asks for the smallest picture; DecodeFile would read a side of 0 as "no box" and decode whole.
                ImageReadStatus status = ImageDecoding.DecodeFile(path, out RgbaImage? image, Math.Max(1, minWidth), Math.Max(1, minHeight));
                if (status == ImageReadStatus.Ok) return image;

                Console.WriteLine($"[WARN] ERR_UI_IMAGE_UNREADABLE: {path}: {status}");
                return null;
            }
            // DecodeFile reports bad content as a status and lets file access faults through. An exception that escapes would
            // end the draw thread (inline decode) or fail a worker task unobserved.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_UI_IMAGE_UNREADABLE: {path}: {ex.Message}");
                return null;
            }
        }
    }
}
