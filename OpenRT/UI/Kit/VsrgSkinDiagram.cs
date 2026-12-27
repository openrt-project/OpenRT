using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Input;
using OpenRT.Localization;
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
        Colour4 NoteColor,
        Colour4 ReceptorColor,
        VsrgNoteForm Form);

    /// <summary>
    /// Interactive VSRG lane and scratch color diagram plus live playfield preview card used on VSRG skin editor pages
    /// in place of the Typing keyboard preview.
    /// </summary>
    public static class VsrgSkinDiagram
    {
        // Lanes of round, diamond and arrow notes stay this narrow, so that the shapes leave room for one another.
        private const float WidestShapedLane = 68f;

        // What a lane keeps free for its number, at the receptors' end.
        private const float LabelSpace = 30f;

        private const float DiagramHalfGap = 16f;

        // The beats of the sample notes, in lane order: the coarse grids a player meets most often come first.
        private static readonly int[] SampleDivisions = { 1, 2, 3, 4, 6, 8, 12, 16 };

        /// <summary>
        /// Computes centered lane, note, and receptor rectangles inside <paramref name="stageArea"/>, in the lanes' colors,
        /// or as play colors them by beat when <paramref name="colouring"/> says so: each sample note then stands for
        /// another division of the beat.
        /// </summary>
        /// <param name="split">Whether the lanes stand as two halves with a gap; null where the keymode has them.</param>
        public static IReadOnlyList<VsrgDiagramLane> ComputeInteractiveLanes(
            VsrgSkinData? vsrg,
            KeymodeKey keymode,
            RectangleF stageArea,
            ScratchSide scratchSide = ScratchSide.Left,
            ManiaNoteColouringOptions? colouring = null,
            bool? split = null)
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
            bool halved = split ?? km.IsDouble;
            float halfGap = halved ? DiagramHalfGap : 0f;
            float availLaneW = MathF.Max(40f, innerW - gap * Math.Max(0, km.KeyCount - 1) - halfGap);
            bool shaped = VsrgNoteShapes.IsShape(data.SafeNoteShape);
            float maxNormalW = MathF.Min(shaped ? WidestShapedLane : 96f, availLaneW / MathF.Max(1f, totalUnits));
            float normalW = MathF.Max(22f, MathF.Min(data.ColumnWidthFor(km), maxNormalW));
            float scratchW = MathF.Round(normalW * scratchMul);
            normalW = MathF.Round(normalW);

            float totalW = normalCount * normalW + scratchCount * scratchW + Math.Max(0, km.KeyCount - 1) * gap + halfGap;
            if (totalW > innerW && totalW > 0f)
            {
                float shrink = (innerW - Math.Max(0, km.KeyCount - 1) * gap - halfGap) / (normalCount * normalW + scratchCount * scratchW);
                normalW = MathF.Max(16f, MathF.Floor(normalW * shrink));
                scratchW = MathF.Max(20f, MathF.Round(normalW * scratchMul));
                totalW = normalCount * normalW + scratchCount * scratchW + Math.Max(0, km.KeyCount - 1) * gap + halfGap;
            }

            float startX = MathF.Round(stageArea.X + (stageArea.Width - totalW) * 0.5f);
            float laneTop = stageArea.Y + padY;
            float laneH = innerH;
            bool upscroll = data.IsUpscroll;
            float barHeight = data.NoteHeightFor(km);
            float recH = Math.Clamp(barHeight * 0.72f, 14f, 24f);
            float noteH = Math.Clamp(barHeight * 0.72f, 12f, 24f);
            float recY = upscroll ? laneTop + 34f : laneTop + laneH - 34f - recH;
            // Shapes share one line of receptors, placed for the largest of them.
            float tallest = shaped
                ? VsrgNoteShapes.Diameter(data.SafeNoteShape, scratchCount > 0 ? MathF.Max(normalW, scratchW) : normalW, normalW, data.ShapeNoteHeight)
                : 0f;
            float shapeLine = upscroll ? laneTop + LabelSpace + tallest * 0.5f : laneTop + laneH - LabelSpace - tallest * 0.5f;

            var lanes = new List<VsrgDiagramLane>(km.KeyCount);
            float cursorX = startX;
            int position = 0;
            int normalIdx = 0;
            int scratchIdx = 0;

            for (int v = 0; v < km.KeyCount; v++)
            {
                int logical = visualOrder[v];
                bool isScratch = km.RoleOf(logical) == LaneRole.Scratch;
                if (halved && v == km.KeyCount / 2)
                    cursorX += halfGap;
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
                if (shaped)
                {
                    float size = VsrgNoteShapes.Diameter(data.SafeNoteShape, colW, normalW, data.ShapeNoteHeight);
                    float centreX = cursorX + colW * 0.5f;
                    // Notes stand between the lane's far end and the receptor, at three heights; the sample long note's
                    // head stands next to the receptor, which leaves its body the lane above.
                    float far = upscroll ? laneTop + laneH - size * 0.5f - 6f : laneTop + size * 0.5f + 6f;
                    float near = shapeLine + (upscroll ? 1f : -1f) * (size + 6f);
                    if (upscroll ? near > far : near < far) near = far;
                    float along = v == Math.Max(0, km.KeyCount - 2) ? 1f : (v % 3) * 0.5f;
                    float centreY = far + (near - far) * along;
                    noteRect = new RectangleF(centreX - size * 0.5f, centreY - size * 0.5f, size, size);
                    receptorRect = new RectangleF(centreX - size * 0.5f, shapeLine - size * 0.5f, size, size);
                }
                Colour4 color = data.ResolveColumnColor(km, logical);
                Colour4 receptor = color;
                if (colouring is { ByBeat: true } && !isScratch)
                {
                    color = colouring.Palette.ColourFor(SampleDivisions[position % SampleDivisions.Length]);
                    receptor = Colour4.FromHex(DefaultColours.BeatReceptor);
                }

                var form = VsrgNoteShapes.FormOf(data.SafeNoteShape, isScratch, isScratch ? 0 : position++, normalCount, halved);

                lanes.Add(new VsrgDiagramLane(logical, v, isScratch, label, laneRect, noteRect, receptorRect, color, receptor, form));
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
            var lanes = ComputeInteractiveLanes(vsrg, km, stageRect, split: session.PreviewsHalves);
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
            var lanes = ComputeInteractiveLanes(vsrg, km, inner, colouring: session.ManiaColouring, split: session.PreviewsHalves);
            DrawStageLanes(p, vsrg, lanes, selectedColumn: -1, pressedColumn: lanes.Count > 1 ? lanes[1].LogicalColumn : 0, p.Skin.Colours.Accent, showMine: true, showHold: true);

            string caption = $"{TextNames.Mode(km)} · {(vsrg.IsUpscroll ? Texts.Common.ScrollUp() : Texts.Common.ScrollDown())}";
            p.TextMiddle(caption, card.X + card.Width * 0.5f, card.Bottom - 18f, 15f, p.Skin.Colours.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
        }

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

                bool shaped = VsrgNoteShapes.IsShape(noteShape);
                if (shaped)
                    DrawShapedReceptor(p, vsrg, lane, isPressed);

                // Sample hold note in the penultimate lane so hold body/tail colors preview clearly.
                if (showHold && i == Math.Max(0, lanes.Count - 2))
                {
                    Colour4 bodyCol = (holdBodyOverride ?? lane.NoteColor).MultiplyAlpha(0.72f);
                    Colour4 tailCol = holdTailOverride ?? holdBodyOverride ?? lane.NoteColor;
                    if (shaped)
                    {
                        DrawShapedHold(p, lane, upscroll, holdBodyOverride ?? lane.NoteColor, tailCol);
                    }
                    else
                    {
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
                }

                // Sample mine on the last lane of the preview card.
                if (showMine && i == lanes.Count - 1 && lanes.Count >= 3)
                {
                    var centre = new Vector2(lane.NoteRect.X + lane.NoteRect.Width * 0.5f, lane.NoteRect.Y + lane.NoteRect.Height * 0.5f);
                    float size = shaped
                        ? VsrgNoteShapes.MineSize(lane.NoteRect.Width)
                        : MathF.Min(lane.NoteRect.Width * 0.72f, 24f);
                    VsrgNoteShapes.Mine(p.Renderer, centre, size, mineCol, 1f);
                }
                else
                {
                    DrawPreviewNote(p, lane, shaped);
                }

                if (!shaped)
                {
                    // Receptor bar + optional hit lighting glow on pressed lane.
                    Colour4 recFill = isPressed ? recPressed : recIdle;
                    p.Renderer.DrawCard(
                        Quad.FromRectangle(lane.ReceptorRect.X, lane.ReceptorRect.Y, lane.ReceptorRect.Width, lane.ReceptorRect.Height),
                        recFill,
                        isPressed ? Colour4.White : lane.ReceptorColor.MultiplyAlpha(0.75f),
                        cornerRadius: 4f,
                        borderThickness: isPressed ? 2f : 1.5f);

                    if (isPressed && vsrg.HitLightingEnabled && vsrg.SafeHitLightingIntensity > 0.01f)
                    {
                        float glowAlpha = Math.Clamp(0.45f * vsrg.SafeHitLightingIntensity, 0f, 0.9f);
                        var glowRect = UiPainter.Inset(lane.ReceptorRect, -5f);
                        p.Renderer.DrawRoundedRectangle(Quad.FromRectangle(glowRect.X, glowRect.Y, glowRect.Width, glowRect.Height), lane.ReceptorColor.MultiplyAlpha(glowAlpha), 6f);
                    }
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

        private static void DrawShapedReceptor(UiPainter p, VsrgSkinData vsrg, in VsrgDiagramLane lane, bool isPressed)
        {
            float size = lane.ReceptorRect.Width;
            var centre = new Vector2(lane.ReceptorRect.X + size * 0.5f, lane.ReceptorRect.Y + size * 0.5f);

            VsrgNoteShapes.Receptor(
                p.Renderer, lane.Form, centre, size, isPressed, lane.IsScratch, lane.ReceptorColor,
                vsrg.ResolveReceptorColor(), vsrg.ResolveReceptorPressedColor(), vsrg.ResolveScratchColor(), 1f);

            if (isPressed && vsrg.HitLightingEnabled && vsrg.SafeHitLightingIntensity > 0.01f)
            {
                float glowAlpha = Math.Clamp(0.45f * vsrg.SafeHitLightingIntensity, 0f, 0.9f);
                VsrgNoteShapes.Fill(p.Renderer, lane.Form, centre, size + 10f, lane.ReceptorColor.MultiplyAlpha(glowAlpha));
            }
        }

        // A long note on its way: the head in the lane's note place, the far end at the lane's far end.
        private static void DrawShapedHold(UiPainter p, in VsrgDiagramLane lane, bool upscroll, Colour4 body, Colour4 tail)
        {
            float width = VsrgNoteShapes.BodyWidth(lane.NoteRect.Width);
            float centreX = lane.NoteRect.X + lane.NoteRect.Width * 0.5f;
            float headY = lane.NoteRect.Y + lane.NoteRect.Height * 0.5f;
            float tailY = upscroll ? lane.LaneRect.Bottom - width * 0.5f - 6f : lane.LaneRect.Y + width * 0.5f + 6f;
            if (MathF.Abs(headY - tailY) < 8f)
                return;

            static Colour4 Quiet(Colour4 colour, float strength) => new(colour.R * strength, colour.G * strength, colour.B * strength, colour.A);
            VsrgNoteShapes.LongNoteBody(
                p.Renderer, lane.Form, centreX, headY, tailY, upscroll ? 1f : -1f, width,
                Quiet(body, 0.46f), Quiet(body, 0.85f), Quiet(tail, 0.46f));
        }

        private static void DrawPreviewNote(UiPainter p, in VsrgDiagramLane lane, bool shaped)
        {
            RectangleF rect = lane.NoteRect;
            if (shaped)
            {
                var centre = new Vector2(rect.X + rect.Width * 0.5f, rect.Y + rect.Height * 0.5f);
                VsrgNoteShapes.Note(p.Renderer, lane.Form, centre, rect.Width, lane.NoteColor, 1f);
                return;
            }

            p.Fill(rect, lane.NoteColor, 4f);
            float coreH = MathF.Max(2f, rect.Height * 0.24f);
            p.Fill(new RectangleF(rect.X + 3f, rect.Y + 2f, MathF.Max(2f, rect.Width - 6f), coreH), Colour4.White.MultiplyAlpha(0.40f), 2f);
        }
    }
}
