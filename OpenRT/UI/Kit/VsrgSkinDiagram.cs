using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Input;
using OpenRT.Skinning;

namespace OpenRT.UI.Kit
{
    /// <summary>Screen-space layout of one lane inside <see cref="VsrgSkinDiagram"/>, testable without a GPU.</summary>
    public readonly record struct VsrgDiagramLane(
        int LogicalColumn,
        int VisualIndex,
        bool IsScratch,
        string Label,
        RectangleF LaneRect,
        RectangleF NoteRect,
        RectangleF ReceptorRect,
        Colour4 NoteColor);

    /// <summary>
    /// Interactive VSRG lane and scratch color diagram plus live playfield preview card used on VSRG skin editor pages
    /// in place of the Typing keyboard preview.
    /// </summary>
    public static class VsrgSkinDiagram
    {
        private const float CircleShape = 1f;
        private const float DiamondShape = 6f;
        private const float TriangleUpShape = 7f;
        private const float TriangleDownShape = 10f;

        /// <summary>Computes centered lane, note, and receptor rectangles inside <paramref name="stageArea"/>.</summary>
        public static IReadOnlyList<VsrgDiagramLane> ComputeInteractiveLanes(
            VsrgSkinData? vsrg,
            KeymodeKey keymode,
            RectangleF stageArea,
            ScratchSide scratchSide = ScratchSide.Left)
        {
            var data = vsrg ?? VsrgSkinData.CreateDefault();
            var km = keymode.Mode == GameMode.Vsrg && keymode.IsValid ? keymode : KeymodeKey.Vsrg(4);

            int[] visualOrder = VsrgKeybindMap.GetVisualColumnOrder(km.KeyCount, km.ScratchMask, scratchSide);
            float scratchMul = data.SafeScratchWidthMultiplier;
            float baseGap = Math.Clamp(data.SafeColumnSpacing, 0f, 16f);

            int scratchCount = 0;
            for (int i = 0; i < visualOrder.Length; i++)
            {
                if (km.RoleOf(visualOrder[i]) == LaneRole.Scratch) scratchCount++;
            }
            int normalCount = km.KeyCount - scratchCount;

            float padX = 16f;
            float padY = 12f;
            float innerW = MathF.Max(80f, stageArea.Width - padX * 2f);
            float innerH = MathF.Max(80f, stageArea.Height - padY * 2f);

            float totalUnits = normalCount + scratchCount * scratchMul;
            float gap = km.KeyCount > 1 ? MathF.Min(baseGap, innerW * 0.08f / (km.KeyCount - 1)) : 0f;
            float availLaneW = MathF.Max(40f, innerW - gap * Math.Max(0, km.KeyCount - 1));
            float maxNormalW = MathF.Min(96f, availLaneW / MathF.Max(1f, totalUnits));
            float normalW = MathF.Max(22f, MathF.Min(data.SafeColumnWidth, maxNormalW));
            float scratchW = MathF.Round(normalW * scratchMul);
            normalW = MathF.Round(normalW);

            float totalW = normalCount * normalW + scratchCount * scratchW + Math.Max(0, km.KeyCount - 1) * gap;
            if (totalW > innerW && totalW > 0f)
            {
                float shrink = (innerW - Math.Max(0, km.KeyCount - 1) * gap) / (normalCount * normalW + scratchCount * scratchW);
                normalW = MathF.Max(16f, MathF.Floor(normalW * shrink));
                scratchW = MathF.Max(20f, MathF.Round(normalW * scratchMul));
                totalW = normalCount * normalW + scratchCount * scratchW + Math.Max(0, km.KeyCount - 1) * gap;
            }

            float startX = MathF.Round(stageArea.X + (stageArea.Width - totalW) * 0.5f);
            float laneTop = stageArea.Y + padY;
            float laneH = innerH;
            bool upscroll = data.IsUpscroll;
            float recH = Math.Clamp(data.SafeNoteHeight * 0.72f, 14f, 24f);
            float noteH = Math.Clamp(data.SafeNoteHeight * 0.72f, 12f, 24f);
            float recY = upscroll ? laneTop + 34f : laneTop + laneH - 34f - recH;

            var lanes = new List<VsrgDiagramLane>(km.KeyCount);
            float cursorX = startX;
            int normalIdx = 0;
            int scratchIdx = 0;

            for (int v = 0; v < km.KeyCount; v++)
            {
                int logical = visualOrder[v];
                bool isScratch = km.RoleOf(logical) == LaneRole.Scratch;
                float colW = isScratch ? scratchW : normalW;
                string label = isScratch
                    ? (scratchCount > 1 ? Texts.Skins.ScratchMarkNumbered(++scratchIdx) : Texts.Skins.ScratchMark())
                    : (++normalIdx).ToString(CultureInfo.InvariantCulture);

                float stagger = ((v % 3) * 0.14f) + 0.28f;
                float noteY = upscroll
                    ? recY + recH + (laneTop + laneH - (recY + recH) - noteH) * stagger
                    : laneTop + (recY - laneTop - noteH) * (1f - stagger);

                var laneRect = new RectangleF(cursorX, laneTop, colW, laneH);
                var noteRect = new RectangleF(cursorX + 4f, noteY, MathF.Max(8f, colW - 8f), noteH);
                var receptorRect = new RectangleF(cursorX + 3f, recY, MathF.Max(8f, colW - 6f), recH);
                Colour4 color = data.ResolveColumnColor(km, logical);

                lanes.Add(new VsrgDiagramLane(logical, v, isScratch, label, laneRect, noteRect, receptorRect, color));
                cursorX += colW + gap;
            }
            return lanes;
        }

        /// <summary>Draws the interactive lane/scratch diagram for the Lane &amp; scratch colors page; returns the Y below it.</summary>
        internal static float DrawInteractive(UiPainter p, SkinEditSession session, float x, float y, float width, EditorHits? hits)
        {
            const float stageHeight = 232f;
            var stageRect = new RectangleF(x, y, MathF.Max(240f, width), stageHeight);
            var vsrg = session.Skin.Vsrg ?? VsrgSkinData.CreateDefault();
            var km = session.VsrgActiveKeymodeKey;
            var lanes = ComputeInteractiveLanes(vsrg, km, stageRect);
            var accent = p.Skin.Colours.Accent;

            p.Panel(stageRect, raised: true);
            DrawStageLanes(p, vsrg, lanes, selectedColumn: session.VsrgSelectedColumn, pressedColumn: session.VsrgSelectedColumn, accent, showMine: false, showHold: true);

            if (hits != null)
            {
                hits.VsrgDiagram = stageRect;
                for (int i = 0; i < lanes.Count; i++)
                    hits.VsrgLanes.Add((lanes[i].LogicalColumn, lanes[i].LaneRect));
            }

            return stageRect.Bottom;
        }

        /// <summary>Draws a compact live VSRG playfield preview card beside the Playfield &amp; scroll / Notes &amp; receptors rows.</summary>
        internal static void DrawPreviewCard(UiPainter p, RectangleF card, SkinEditSession session)
        {
            p.Panel(card, raised: true);
            var vsrg = session.Skin.Vsrg ?? VsrgSkinData.CreateDefault();
            var km = session.VsrgActiveKeymodeKey;
            var inner = new RectangleF(card.X + 12f, card.Y + 12f, MathF.Max(80f, card.Width - 24f), MathF.Max(80f, card.Height - 46f));
            var lanes = ComputeInteractiveLanes(vsrg, km, inner);
            DrawStageLanes(p, vsrg, lanes, selectedColumn: -1, pressedColumn: lanes.Count > 1 ? lanes[1].LogicalColumn : 0, p.Skin.Colours.Accent, showMine: true, showHold: true);

            string caption = $"{ModeName(km)} · {(vsrg.IsUpscroll ? Texts.Common.ScrollUp() : Texts.Common.ScrollDown())}";
            p.TextMiddle(caption, card.X + card.Width * 0.5f, card.Bottom - 18f, 15f, p.Skin.Colours.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
        }

        /// <summary>The name a lane layout is shown under, such as 7K+1.</summary>
        internal static string ModeName(KeymodeKey mode) =>
            mode.HasScratch ? Texts.Common.ModeKeysScratch(mode.KeyCount - mode.ScratchCount, mode.ScratchCount)
            : Texts.Common.ModeKeys(mode.KeyCount);

        private static void DrawStageLanes(
            UiPainter p,
            VsrgSkinData vsrg,
            IReadOnlyList<VsrgDiagramLane> lanes,
            int selectedColumn,
            int pressedColumn,
            Colour4 accent,
            bool showMine,
            bool showHold)
        {
            if (lanes.Count == 0) return;

            Colour4 laneBg = vsrg.ResolveLaneBackground();
            Colour4 dividerCol = vsrg.ResolveLaneDividerColor();
            float dividerW = vsrg.SafeLaneDividerWidth;
            Colour4 recIdle = vsrg.ResolveReceptorColor();
            Colour4 recPressed = vsrg.ResolveReceptorPressedColor();
            Colour4 scratchCol = vsrg.ResolveScratchColor();
            Colour4 mineCol = vsrg.ResolveMineColor();
            string noteShape = vsrg.SafeNoteShape;
            bool upscroll = vsrg.IsUpscroll;
            Colour4? holdBodyOverride = vsrg.ResolveHoldBodyColor();
            Colour4? holdTailOverride = vsrg.ResolveHoldTailColor();

            Colour4 scratchBg = new Colour4(
                Math.Clamp(laneBg.R * 0.80f + scratchCol.R * 0.16f, 0f, 1f),
                Math.Clamp(laneBg.G * 0.80f + scratchCol.G * 0.16f, 0f, 1f),
                Math.Clamp(laneBg.B * 0.80f + scratchCol.B * 0.16f, 0f, 1f),
                Math.Clamp(laneBg.A, 0.35f, 1f));
            Colour4 oddBg = new Colour4(laneBg.R * 0.85f, laneBg.G * 0.85f, laneBg.B * 0.85f, Math.Clamp(laneBg.A, 0.35f, 1f));
            Colour4 evenBg = new Colour4(laneBg.R, laneBg.G, laneBg.B, Math.Clamp(laneBg.A, 0.35f, 1f));

            for (int i = 0; i < lanes.Count; i++)
            {
                var lane = lanes[i];
                bool isSelected = lane.LogicalColumn == selectedColumn;
                bool isPressed = lane.LogicalColumn == pressedColumn;

                Colour4 laneFill = lane.IsScratch ? scratchBg : (i % 2 == 0 ? evenBg : oddBg);
                p.Fill(lane.LaneRect, laneFill, 4f);

                if (i > 0 && dividerW > 0.01f)
                {
                    float prevRight = lanes[i - 1].LaneRect.Right;
                    float divX = (prevRight + lane.LaneRect.X) * 0.5f - dividerW * 0.5f;
                    p.Fill(new RectangleF(divX, lane.LaneRect.Y, MathF.Max(1f, dividerW), lane.LaneRect.Height), dividerCol);
                }

                // Sample hold note in the penultimate lane so hold body/tail colors preview clearly.
                if (showHold && i == Math.Max(0, lanes.Count - 2))
                {
                    Colour4 bodyCol = (holdBodyOverride ?? lane.NoteColor).MultiplyAlpha(0.72f);
                    Colour4 tailCol = holdTailOverride ?? holdBodyOverride ?? lane.NoteColor;
                    float bodyInset = lane.LaneRect.Width * 0.18f;
                    float bodyW = MathF.Max(6f, lane.LaneRect.Width - bodyInset * 2f);
                    float bodyTop = MathF.Min(lane.NoteRect.Y, lane.ReceptorRect.Y) + 10f;
                    float bodyBottom = MathF.Max(lane.NoteRect.Bottom, lane.ReceptorRect.Y) - 10f;
                    if (bodyBottom > bodyTop + 12f)
                    {
                        float tailY = upscroll ? bodyBottom - 6f : bodyTop;
                        p.Fill(new RectangleF(lane.LaneRect.X + bodyInset, bodyTop, bodyW, bodyBottom - bodyTop), bodyCol);
                        p.Fill(new RectangleF(lane.LaneRect.X + bodyInset - 1f, tailY, bodyW + 2f, 8f), tailCol, 3f);
                    }
                }

                // Sample mine on the last lane of the preview card.
                if (showMine && i == lanes.Count - 1 && lanes.Count >= 3)
                {
                    float cx = lane.NoteRect.X + lane.NoteRect.Width * 0.5f;
                    float cy = lane.NoteRect.Y + lane.NoteRect.Height * 0.5f;
                    float size = MathF.Min(lane.NoteRect.Width * 0.72f, 24f);
                    var mineQuad = Quad.FromRectangle(cx - size * 0.5f, cy - size * 0.5f, size, size);
                    p.Renderer.DrawShape(mineQuad, new Colour4(mineCol.R * 0.24f, mineCol.G * 0.20f, mineCol.B * 0.22f, 0.95f), DiamondShape);
                    p.Renderer.DrawShape(mineQuad, mineCol, DiamondShape, -0.09f);
                }
                else
                {
                    DrawPreviewNote(p, lane.NoteRect, lane.NoteColor, noteShape, upscroll);
                }

                // Receptor bar + optional hit lighting glow on pressed lane.
                Colour4 recFill = isPressed ? recPressed : recIdle;
                p.Renderer.DrawCard(
                    Quad.FromRectangle(lane.ReceptorRect.X, lane.ReceptorRect.Y, lane.ReceptorRect.Width, lane.ReceptorRect.Height),
                    recFill,
                    isPressed ? Colour4.White : lane.NoteColor.MultiplyAlpha(0.75f),
                    cornerRadius: 4f,
                    borderThickness: isPressed ? 2f : 1.5f);

                if (isPressed && vsrg.HitLightingEnabled && vsrg.SafeHitLightingIntensity > 0.01f)
                {
                    float glowAlpha = Math.Clamp(0.45f * vsrg.SafeHitLightingIntensity, 0f, 0.9f);
                    var glowRect = UiPainter.Inset(lane.ReceptorRect, -5f);
                    p.Renderer.DrawRoundedRectangle(Quad.FromRectangle(glowRect.X, glowRect.Y, glowRect.Width, glowRect.Height), lane.NoteColor.MultiplyAlpha(glowAlpha), 6f);
                }

                float labelY = upscroll ? lane.LaneRect.Y + 16f : lane.LaneRect.Bottom - 16f;
                // The label sits on the lane, which is dark in a light theme too; the ring below sits on the card around it.
                var labelColour = isSelected
                    ? p.Skin.Colours.AccentOn(UiPainter.Over(laneFill, p.PanelFace(raised: true).Fill), UiContrastCheck.NormalText)
                    : Colour4.White.MultiplyAlpha(0.88f);
                p.TextMiddle(lane.Label, lane.LaneRect.X + lane.LaneRect.Width * 0.5f, labelY, 15f, labelColour,FontFace.Text, isSelected ? FontWeight.Bold : FontWeight.SemiBold, TextAlign.Centre);

                if (isSelected)
                {
                    var ring = UiPainter.Inset(lane.LaneRect, -3f);
                    p.Renderer.DrawRoundedBorder(Quad.FromRectangle(ring.X, ring.Y, ring.Width, ring.Height), accent, 6f, 2.5f);
                }
            }
        }

        private static void DrawPreviewNote(UiPainter p, RectangleF rect, Colour4 color, string shape, bool upscroll)
        {
            if (shape is "circle" or "diamond" or "arrow")
            {
                float size = MathF.Max(10f, MathF.Min(rect.Width, rect.Height * 1.45f));
                float qSize = size / 0.92f;
                float cx = rect.X + rect.Width * 0.5f;
                float cy = rect.Y + rect.Height * 0.5f;
                float sdf = shape switch
                {
                    "circle" => CircleShape,
                    "diamond" => DiamondShape,
                    _ => upscroll ? TriangleUpShape : TriangleDownShape
                };
                var quad = Quad.FromRectangle(cx - qSize * 0.5f, cy - qSize * 0.5f, qSize, qSize);
                p.Renderer.DrawShape(quad, color, sdf);
                p.Renderer.DrawShape(quad, Colour4.White.MultiplyAlpha(0.35f), sdf, -0.04f);
                return;
            }

            p.Fill(rect, color, 4f);
            float coreH = MathF.Max(2f, rect.Height * 0.24f);
            p.Fill(new RectangleF(rect.X + 3f, rect.Y + 2f, MathF.Max(2f, rect.Width - 6f), coreH), Colour4.White.MultiplyAlpha(0.40f), 2f);
        }
    }
}
