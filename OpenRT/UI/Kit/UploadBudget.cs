using System;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// How much decoded art and rasterised text a frame may upload to the graphics device. Both the number of textures and
    /// their pixels are capped, because many tiny uploads and one huge one each stall a frame in their own way; a long queue
    /// is worked off over several frames instead of in one. Every source of uploads shares one budget per frame
    /// (<see cref="Join"/>), so art and text together stay within the caps, except that each source gets at least one image
    /// up per frame: a single image larger than the pixel cap still arrives, whichever source uploaded before it. Draw thread only.
    /// </summary>
    public sealed class UploadBudget
    {
        /// <summary>A queue this short is uploaded whole; a longer one only up to half a frame at a time.</summary>
        private const int ShortQueue = 4;

        private readonly int maxCount;
        private readonly long maxPixels;
        private long frame = -1;
        private int allowed;
        private int count;
        private int sinceJoin;
        private long pixels;

        public UploadBudget(int maxCount = 32, long maxPixels = 2_000_000)
        {
            this.maxCount = maxCount;
            this.maxPixels = maxPixels;
        }

        /// <summary>Starts a frame with <paramref name="queued"/> images waiting.</summary>
        public void Begin(int queued)
        {
            frame = -1;
            allowed = Math.Min(maxCount, Share(queued));
            count = 0;
            sinceJoin = 0;
            pixels = 0;
        }

        /// <summary>
        /// Takes part in the budget of frame <paramref name="frame"/> with <paramref name="queued"/> images waiting: the first source
        /// of a frame starts it, and each later source adds the share its own queue earns. Returns that share, which a source that
        /// uploads before the others stays within so a long queue of its own cannot use up the frame's count for the rest.
        /// </summary>
        public int Join(long frame, int queued)
        {
            int share = Share(queued);
            sinceJoin = 0;
            if (frame != this.frame)
            {
                this.frame = frame;
                allowed = Math.Min(maxCount, share);
                count = 0;
                pixels = 0;
                return share;
            }
            allowed = Math.Min(maxCount, allowed + share);
            return share;
        }

        private static int Share(int queued) => queued <= ShortQueue ? Math.Max(1, queued) : Math.Max(1, queued / 2);

        /// <summary>Whether an image of <paramref name="imagePixels"/> may be uploaded now; true counts it against the frame.</summary>
        public bool TryClaim(long imagePixels)
        {
            // The guard counts claims since the last Join, not since the frame began: a source that joins after another has
            // used the caps still gets its first image up.
            if (sinceJoin > 0 && (count >= allowed || pixels + imagePixels > maxPixels)) return false;
            sinceJoin++;
            count++;
            pixels += imagePixels;
            return true;
        }
    }
}
