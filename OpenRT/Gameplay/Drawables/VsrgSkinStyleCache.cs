using System.Collections.Generic;
using OpenRT.Beatmaps;
using OpenRT.Skinning;

namespace OpenRT.Gameplay.Drawables
{
    /// <summary>
    /// <see cref="VsrgPlayfieldDrawable.ResolveSkinStyle"/>, resolved again only when a value it reads differs from the
    /// last call's. The values are compared rather than watched for, because a skin is edited in place by more than one
    /// writer and none of them announces it to the playfield. A call that finds nothing changed allocates nothing.
    /// Draw thread only.
    /// </summary>
    public sealed class VsrgSkinStyleCache
    {
        // Everything ResolveSkinStyle reads apart from the column palette. A value added there belongs here too.
        private readonly record struct Inputs(
            KeymodeKey Keymode,
            string? NoteShape,
            float? ColumnWidth,
            float ColumnSpacing,
            float? NoteHeight,
            float ReceptorPosition,
            float LaneDividerWidth,
            float ScratchWidthMultiplier,
            bool HitLightingEnabled,
            float HitLightingIntensity,
            string? LaneBackground,
            string? LaneDividerColor,
            string? ReceptorColor,
            string? ReceptorPressedColor,
            string? MineColor,
            string? ScratchColor,
            string? HoldBodyColor,
            string? HoldTailColor);

        private static readonly VsrgSkinData Fallback = VsrgSkinData.CreateDefault();

        private readonly string?[] columnHexes = new string?[KeymodeKey.MaxVsrgKeyCount];
        private KeymodeKey labelledKeymode;
        private string label = "";
        private Inputs inputs;
        private bool resolved;
        private VsrgResolvedSkinStyle style;

        /// <summary>The style of <paramref name="skin"/> for <paramref name="keymode"/> as it stands now.</summary>
        public VsrgResolvedSkinStyle Resolve(SkinData? skin, KeymodeKey keymode)
        {
            var vsrg = skin?.Vsrg ?? Fallback;
            var shown = keymode.Mode == GameMode.Vsrg && keymode.IsValid ? keymode : KeymodeKey.Vsrg(4);
            if (shown != labelledKeymode)
            {
                labelledKeymode = shown;
                label = shown.Label;
            }

            var now = new Inputs(
                keymode,
                vsrg.NoteShape,
                vsrg.ColumnWidth,
                vsrg.ColumnSpacing,
                vsrg.NoteHeight,
                vsrg.ReceptorPosition,
                vsrg.LaneDividerWidth,
                vsrg.ScratchWidthMultiplier,
                vsrg.HitLightingEnabled,
                vsrg.HitLightingIntensity,
                vsrg.LaneBackground,
                vsrg.LaneDividerColor,
                vsrg.ReceptorColor,
                vsrg.ReceptorPressedColor,
                vsrg.MineColor,
                vsrg.ScratchColor,
                vsrg.HoldBodyColor,
                vsrg.HoldTailColor);

            bool changed = !resolved || now != inputs;

            List<string>? palette = null;
            vsrg.ColumnColors?.TryGetValue(label, out palette);
            for (int c = 0; c < shown.KeyCount; c++)
            {
                string? hex = palette != null && c < palette.Count ? palette[c] : null;
                if (!string.Equals(columnHexes[c], hex))
                {
                    columnHexes[c] = hex;
                    changed = true;
                }
            }

            if (changed)
            {
                style = VsrgPlayfieldDrawable.ResolveSkinStyle(skin, keymode);
                inputs = now;
                resolved = true;
            }

            return style;
        }
    }
}
