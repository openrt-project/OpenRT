using System;

namespace OpenRT.UI.Screens
{
    /// <summary>
    /// The song list's scroll position in pixels from the top of the first row, eased towards a target. The target
    /// follows the selection (centring it) whenever the selection changes; the mouse wheel moves the target freely until
    /// the next change, and a list rebuilt around the same selection leaves it alone. Rows are treated as one pitch apart,
    /// which is exact for every list style but spotlight (whose selected row is taller, so later rows sit a little lower
    /// than computed).
    /// </summary>
    public sealed class SongListScroll
    {
        // Fraction of the remaining distance left after one second: half of it is covered in about 60 ms.
        private const double EasePerSecond = 1e-5;

        private bool hasFollowed;
        private object? followedKey;
        private int followedGeneration;
        // Kept in double: a long list is hundreds of thousands of pixels, where a float cannot hold the thousandth of a pixel
        // an ease or a glide moves in one frame at a few thousand frames a second, and the list would stop short.
        private double position;
        private double target;

        /// <summary>Whether a selection has been followed since the last <see cref="Reset"/>.</summary>
        public bool IsFollowing => hasFollowed;

        /// <summary>Where the list is drawn from now.</summary>
        public float Position => (float)position;

        /// <summary>Where <see cref="Position"/> is heading.</summary>
        public float Target => (float)target;

        /// <summary>Whether the list is still easing: <see cref="Update"/> ends the ease by setting the position exactly on the target.</summary>
        public bool IsEasing => position != target;

        /// <summary>
        /// <see cref="Follow(object?, int, int, int, float, float)"/> for a list whose selection is known by its row: the
        /// selection changes when the row does.
        /// </summary>
        public void Follow(int selected, int totalRows, float pitch, float listHeight) =>
            Follow(selected, 0, selected, totalRows, pitch, listHeight);

        /// <summary>
        /// Centres row <paramref name="selectedRow"/> when the selection changed from the last call: <paramref name="selectedKey"/>
        /// (the selected item's identity, null when it is not listed) differs, or <paramref name="generation"/> (counting the
        /// list rebuilds that should bring the selection into view again) differs. A rebuild that keeps both leaves the view
        /// where it is, so a list refreshed under a free scroll does not jump back to the selection. The target is kept inside
        /// the list. Call every frame before <see cref="Update"/>.
        /// </summary>
        public void Follow(object? selectedKey, int generation, int selectedRow, int totalRows, float pitch, float listHeight)
        {
            if (!hasFollowed || !Equals(selectedKey, followedKey) || generation != followedGeneration)
            {
                // Until a selection is listed there is nothing to centre, and the first one listed is jumped to.
                bool jump = !hasFollowed && selectedRow >= 0;
                hasFollowed |= selectedRow >= 0;
                followedKey = selectedKey;
                followedGeneration = generation;
                if (selectedRow >= 0) target = selectedRow * pitch - (listHeight - pitch) / 2f;
                if (jump) position = Clamp(target, totalRows, pitch, listHeight);
            }
            target = Clamp(target, totalRows, pitch, listHeight);
            // A list that shrank under the view would otherwise ease back from past its end, drawing no rows on the way.
            position = Clamp(position, totalRows, pitch, listHeight);
            // A list with nothing in it, such as one whose rows are still being made, has no place to ease from.
            if (totalRows == 0) hasFollowed = false;
        }

        /// <summary>
        /// Moves the view by <paramref name="rows"/> rows, both where it is drawn and where it is heading, so the rows on screen
        /// stay put when rows are inserted or removed above them.
        /// </summary>
        public void ShiftRows(int rows, float pitch)
        {
            position += rows * pitch;
            target += rows * pitch;
        }

        /// <summary>Moves the target by <paramref name="rows"/> rows (the mouse wheel; positive scrolls down).</summary>
        public void ScrollBy(float rows, int totalRows, float pitch, float listHeight) =>
            target = Clamp(target + rows * pitch, totalRows, pitch, listHeight);

        /// <summary>
        /// Moves the list from where it is drawn by <paramref name="pixels"/> at once, with no easing, so a dragged list stays
        /// under the pointer (positive scrolls down); any easing in progress ends there. Returns false when the list was
        /// already at the end it moved towards.
        /// </summary>
        public bool DragBy(float pixels, int totalRows, float pitch, float listHeight)
        {
            double before = position;
            position = Clamp(position + pixels, totalRows, pitch, listHeight);
            target = position;
            return position != before;
        }

        /// <summary>Eases <see cref="Position"/> towards <see cref="Target"/> over <paramref name="elapsedMs"/>.</summary>
        public void Update(double elapsedMs)
        {
            double keep = Math.Pow(EasePerSecond, Math.Clamp(elapsedMs, 0.0, 250.0) / 1000.0);
            position = target + (position - target) * keep;
            if (Math.Abs(position - target) < 0.25) position = target;
        }

        /// <summary>The first row drawn and how far it is scrolled up, for a list whose rows are <paramref name="pitch"/> apart.</summary>
        public (int FirstRow, float Offset) Window(float pitch)
        {
            if (pitch <= 0f) return (0, 0f);
            int first = Math.Max(0, (int)Math.Floor(Position / pitch));
            return (first, Position - first * pitch);
        }

        /// <summary>Forgets the followed row, so the next <see cref="Follow"/> jumps straight to the selection (a new library).</summary>
        public void Reset()
        {
            hasFollowed = false;
            followedKey = null;
            followedGeneration = 0;
            position = target = 0.0;
        }

        private static double Clamp(double value, int totalRows, float pitch, float listHeight) =>
            Math.Clamp(value, 0.0, Math.Max(0f, totalRows * pitch - listHeight));
    }
}
