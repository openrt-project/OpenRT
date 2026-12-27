using OpenRT.Skinning;

namespace OpenRT.Configuration
{
    /// <summary>
    /// Where Mania's hit line stands. This is the only place that decides between the settings and the lane skin, the most
    /// particular first: the keymode's own position (Custom receptor position), the Receptor position setting once it is
    /// moved from its default, and the lane skin's. A position is the share of the screen's height between the edge the notes
    /// come in from and the line, so it reads the same whichever way the notes travel. The line does not change how fast the
    /// notes travel or when they are hit.
    /// </summary>
    public static class VsrgHitLine
    {
        /// <summary>
        /// The player's own position, or null to leave the line to the lane skin. <paramref name="keymodeOwn"/> is the
        /// keymode's, <paramref name="shared"/> the setting for every keymode, which at its default asks for nothing.
        /// </summary>
        public static double? PlayersPosition(double? keymodeOwn, double shared)
        {
            if (keymodeOwn is double own) return VsrgSettings.ClampReceptorPosition(own);
            double all = VsrgSettings.ClampReceptorPosition(shared);
            return all == VsrgSettings.DefaultReceptorPosition ? null : all;
        }

        /// <summary>The position in use: the player's, or that of <paramref name="skin"/> where the player has none.</summary>
        public static double Position(double? players, VsrgSkinData skin) =>
            players ?? (skin.IsUpscroll ? 1f - skin.SafeReceptorPosition : skin.SafeReceptorPosition);

        /// <summary>The line's place as a share of the screen's height from its top, for notes that rise or fall.</summary>
        public static float FromTop(double? players, VsrgSkinData skin, bool upscroll)
        {
            if (players is double position) return (float)(upscroll ? 1.0 - position : position);
            // A skin states the line for its own direction; the other direction mirrors it.
            return upscroll != skin.IsUpscroll ? 1f - skin.SafeReceptorPosition : skin.SafeReceptorPosition;
        }
    }
}
