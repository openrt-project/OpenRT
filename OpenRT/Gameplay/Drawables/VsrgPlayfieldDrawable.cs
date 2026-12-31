using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.Timing;

namespace OpenRT.Gameplay.Drawables
{
    /// <summary>Screen-space horizontal geometry for one visual VSRG lane.</summary>
    public readonly record struct VsrgColumnRect(
        int LogicalColumn,
        int VisualIndex,
        float X,
        float Width,
        bool IsScratch)
    {
        public float Right => X + Width;
        public float CenterX => X + Width * 0.5f;
    }

    /// <summary>Pure vertical geometry and visual flags for rendering one VSRG long note.</summary>
    public readonly record struct VsrgHoldBodyGeometry(
        float BodyTopY,
        float BodyBottomY,
        float HeadY,
        float TailY,
        bool DrawHead,
        bool DrawBody,
        bool DrawTail,
        bool IsClampedToReceptor,
        bool IsDimmed)
    {
        public float BodyHeight => MathF.Max(0f, BodyBottomY - BodyTopY);
    }

    /// <summary>
    /// GPU-free layout and scroll-projection helper for <see cref="VsrgPlayfieldDrawable"/>.
    /// Computes centered column rectangles, scratch lane ordering and width, upscroll/downscroll receptor Y,
    /// visible time windows, and long-note body clamping so geometry can be verified directly in unit tests.
    /// </summary>
    public sealed class VsrgPlayfieldLayout
    {
        public const float DefaultScrollPixelsPerSecond = 900.0f;
        public const float ScratchWidthMultiplier = 1.45f;
        public const float UpscrollReceptorRatio = 0.14f;
        public const float DownscrollReceptorRatio = 0.86f;

        // Between two halves, on the 1080p canvas, besides the lane spacing.
        private const float HalfGap = 24f;

        private readonly VsrgColumnRect[] visualColumns;
        private readonly VsrgColumnRect[] logicalColumns;
        private readonly VsrgNoteForm[] forms;
        private readonly IReadOnlyList<VsrgColumnRect> visualColumnsView;

        private VsrgPlayfieldLayout(
            int viewportWidth,
            int viewportHeight,
            int keyCount,
            ulong scratchMask,
            ScratchSide scratchSide,
            bool upscroll,
            double scrollPixelsPerSecond,
            float playfieldX,
            float playfieldWidth,
            float receptorY,
            float noteHeight,
            float receptorHeight,
            float columnGap,
            float normalColumnWidth,
            float noteExtent,
            VsrgColumnRect[] visualColumns,
            VsrgColumnRect[] logicalColumns,
            VsrgNoteForm[] forms)
        {
            ViewportWidth = viewportWidth;
            ViewportHeight = viewportHeight;
            KeyCount = keyCount;
            ScratchMask = scratchMask;
            ScratchSide = scratchSide;
            Upscroll = upscroll;
            ScrollPixelsPerSecond = scrollPixelsPerSecond;
            PlayfieldX = playfieldX;
            PlayfieldWidth = playfieldWidth;
            ReceptorY = receptorY;
            NoteHeight = noteHeight;
            ReceptorHeight = receptorHeight;
            ColumnGap = columnGap;
            NormalColumnWidth = normalColumnWidth;
            NoteExtent = noteExtent;
            this.visualColumns = visualColumns;
            this.logicalColumns = logicalColumns;
            this.forms = forms;
            visualColumnsView = Array.AsReadOnly(visualColumns);
        }

        public int ViewportWidth { get; }
        public int ViewportHeight { get; }
        public int KeyCount { get; }
        public ulong ScratchMask { get; }

        /// <summary>The keymode the lanes are laid out for.</summary>
        public KeymodeKey Keymode => new(GameMode.Vsrg, KeyCount, ScratchMask, TwoHalves);

        private bool TwoHalves { get; init; }
        public ScratchSide ScratchSide { get; }
        public bool Upscroll { get; }
        public double ScrollPixelsPerSecond { get; }
        public float PlayfieldX { get; }
        public float PlayfieldWidth { get; }
        public float PlayfieldRight => PlayfieldX + PlayfieldWidth;
        public float ReceptorY { get; }
        public float NoteHeight { get; }
        public float ReceptorHeight { get; }
        public float ColumnGap { get; }

        /// <summary>The width of a lane that is not a scratch lane.</summary>
        public float NormalColumnWidth { get; }

        /// <summary>The height of the tallest note head: <see cref="NoteHeight"/> for bars, more for the other shapes.</summary>
        public float NoteExtent { get; }

        /// <summary>
        /// The form of the notes of <paramref name="column"/> when they are not bars. It belongs to the lane's place on
        /// screen.
        /// </summary>
        public VsrgNoteForm FormOf(in VsrgColumnRect column) => forms[column.VisualIndex];

        /// <summary>Columns in left-to-right visual rendering order.</summary>
        public IReadOnlyList<VsrgColumnRect> VisualColumns => visualColumnsView;

        /// <summary>Returns the visual column rectangle for zero-based logical lane <paramref name="logicalColumn"/>.</summary>
        public VsrgColumnRect GetColumnByLogicalIndex(int logicalColumn)
        {
            if ((uint)logicalColumn >= (uint)logicalColumns.Length)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(logicalColumn),
                    logicalColumn,
                    $"ERR_VSRG_LAYOUT_COLUMN: logical column must be 0..{logicalColumns.Length - 1}, got {logicalColumn}.");
            }
            return logicalColumns[logicalColumn];
        }

        /// <summary>Computes a centered VSRG playfield layout for the given viewport and keymode parameters.</summary>
        /// <param name="twoHalves">Whether the keymode has two halves.</param>
        /// <param name="split">Whether the lanes stand as two halves with a gap; null where the keymode has them.</param>
        public static VsrgPlayfieldLayout Compute(
            int viewportWidth,
            int viewportHeight,
            int keyCount,
            ulong scratchMask = 0UL,
            ScratchSide scratchSide = ScratchSide.Left,
            bool upscroll = false,
            double scrollPixelsPerSecond = DefaultScrollPixelsPerSecond,
            float? baseNoteHeight = 24f,
            float baseLaneGap = 2f,
            float? baseColumnWidth = null,
            float? receptorPosition = null,
            float scratchWidthMultiplier = ScratchWidthMultiplier,
            string noteShape = OrtsDefaults.VsrgNoteShape,
            bool twoHalves = false,
            bool? split = null)
        {
            if (!FormatKeys.IsValidVsrgKeyCount(keyCount))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(keyCount),
                    keyCount,
                    $"ERR_VSRG_LAYOUT_KEYCOUNT: keyCount must be {KeymodeKey.MinVsrgKeyCount}..{KeymodeKey.MaxVsrgKeyCount}, got {keyCount}.");
            }

            ulong validMask = (1UL << keyCount) - 1UL;
            if ((scratchMask & ~validMask) != 0UL)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(scratchMask),
                    scratchMask,
                    $"ERR_VSRG_LAYOUT_SCRATCH_MASK: scratchMask 0x{scratchMask:X} has bits outside 0..{keyCount - 1}.");
            }

            int safeW = Math.Max(320, viewportWidth);
            int safeH = Math.Max(240, viewportHeight);
            double safeSpeed = double.IsFinite(scrollPixelsPerSecond) && scrollPixelsPerSecond > 1.0
                ? scrollPixelsPerSecond
                : DefaultScrollPixelsPerSecond;

            float scale = Math.Clamp(safeH / 1080f, 0.4f, 2.5f);
            float safeBaseGap = float.IsFinite(baseLaneGap) ? Math.Clamp(baseLaneGap, 0f, VsrgSkinData.MaxColumnSpacing) : 2f;
            float laneGap = safeBaseGap <= 0f ? 0f : MathF.Max(1f, MathF.Round(safeBaseGap * scale));
            float safeScratchMul = float.IsFinite(scratchWidthMultiplier)
                ? Math.Clamp(scratchWidthMultiplier, VsrgSkinData.MinScratchWidthMultiplier, VsrgSkinData.MaxScratchWidthMultiplier)
                : ScratchWidthMultiplier;

            int[] visualOrder = VsrgKeybindMap.GetVisualColumnOrder(keyCount, scratchMask, scratchSide);
            int scratchCount = 0;
            for (int i = 0; i < visualOrder.Length; i++)
            {
                if (((scratchMask >> visualOrder[i]) & 1UL) != 0UL)
                    scratchCount++;
            }
            int normalCount = keyCount - scratchCount;

            float baseNormalWidth = baseColumnWidth is float cw && float.IsFinite(cw)
                ? Math.Clamp(cw, VsrgSkinData.MinColumnWidth, VsrgSkinData.MaxColumnWidth)
                : VsrgSkinData.BuiltInColumnWidth(normalCount);
            float normalWidth = MathF.Round(baseNormalWidth * scale);
            float scratchWidth = MathF.Round(normalWidth * safeScratchMul);

            // With no note height named, bars grow with the built-in lane widths and shapes take the default.
            float growth = baseNoteHeight is null ? VsrgSkinData.BuiltInBarGrowth(normalCount) : 1f;
            float shapeNoteHeight = baseNoteHeight is not float named ? (float)OrtsDefaults.VsrgNoteHeight
                : float.IsFinite(named) ? Math.Clamp(named, VsrgSkinData.MinNoteHeight, VsrgSkinData.MaxNoteHeight)
                : 24f;
            float noteHeight = MathF.Max(8f, MathF.Round(shapeNoteHeight * growth * scale));
            float receptorHeight = MathF.Max(12f, MathF.Round((shapeNoteHeight + 4f) * growth * scale));

            bool halved = split ?? new KeymodeKey(GameMode.Vsrg, keyCount, scratchMask, twoHalves).IsDouble;
            float halfGap = halved ? MathF.Round(HalfGap * scale) : 0f;
            float totalGaps = Math.Max(0, keyCount - 1) * laneGap + halfGap;
            float rawWidth = normalCount * normalWidth + scratchCount * scratchWidth + totalGaps;
            float maxPlayfieldWidth = safeW * 0.72f;
            if (rawWidth > maxPlayfieldWidth && rawWidth > totalGaps)
            {
                float shrink = (maxPlayfieldWidth - totalGaps) / (rawWidth - totalGaps);
                normalWidth = MathF.Max(18f, MathF.Floor(normalWidth * shrink));
                scratchWidth = MathF.Max(24f, MathF.Round(normalWidth * safeScratchMul));
                rawWidth = normalCount * normalWidth + scratchCount * scratchWidth + totalGaps;
            }

            float noteExtent = noteHeight;
            if (VsrgNoteShapes.IsShape(noteShape))
            {
                float widest = scratchCount > 0 ? MathF.Max(normalWidth, scratchWidth) : normalWidth;
                noteExtent = MathF.Max(noteHeight, VsrgNoteShapes.Diameter(noteShape, widest, normalWidth, shapeNoteHeight));
            }

            float playfieldX = MathF.Round((safeW - rawWidth) * 0.5f);
            var visual = new VsrgColumnRect[keyCount];
            var logical = new VsrgColumnRect[keyCount];

            var forms = new VsrgNoteForm[keyCount];
            float cursorX = playfieldX;
            int position = 0;
            for (int v = 0; v < keyCount; v++)
            {
                int logicalCol = visualOrder[v];
                bool isScratch = ((scratchMask >> logicalCol) & 1UL) != 0UL;
                forms[v] = VsrgNoteShapes.FormOf(noteShape, isScratch, isScratch ? 0 : position++, normalCount, halved);
                if (halved && v == keyCount / 2)
                    cursorX += halfGap;
                float colWidth = isScratch ? scratchWidth : normalWidth;
                var rect = new VsrgColumnRect(logicalCol, v, cursorX, colWidth, isScratch);
                visual[v] = rect;
                logical[logicalCol] = rect;
                cursorX += colWidth + laneGap;
            }

            float receptorRatio = receptorPosition is float rp && float.IsFinite(rp)
                ? Math.Clamp(rp, VsrgSkinData.MinReceptorPosition, VsrgSkinData.MaxReceptorPosition)
                : (upscroll ? UpscrollReceptorRatio : DownscrollReceptorRatio);
            float receptorY = MathF.Round(safeH * receptorRatio);

            return new VsrgPlayfieldLayout(
                safeW,
                safeH,
                keyCount,
                scratchMask,
                scratchSide,
                upscroll,
                safeSpeed,
                playfieldX,
                rawWidth,
                receptorY,
                noteHeight,
                receptorHeight,
                laneGap,
                normalWidth,
                noteExtent,
                visual,
                logical,
                forms)
            { TwoHalves = twoHalves };
        }

        /// <summary>Maximum chart milliseconds ahead of the receptor visible on screen at constant 1.0x SV.</summary>
        public double VisibleAheadMs(double playbackRate = 1.0)
        {
            double rate = double.IsFinite(playbackRate) && playbackRate > 0.0 ? playbackRate : 1.0;
            double spanPx = (Upscroll ? ViewportHeight - ReceptorY : ReceptorY) + NoteHeight * 2.0;
            return (spanPx / ScrollPixelsPerSecond) * rate * 1000.0;
        }

        /// <summary>Maximum chart milliseconds past the receptor visible on screen at constant 1.0x SV.</summary>
        public double VisibleBehindMs(double playbackRate = 1.0)
        {
            double rate = double.IsFinite(playbackRate) && playbackRate > 0.0 ? playbackRate : 1.0;
            double spanPx = (Upscroll ? ReceptorY : ViewportHeight - ReceptorY) + NoteHeight * 2.0;
            return (spanPx / ScrollPixelsPerSecond) * rate * 1000.0;
        }

        /// <summary>Projects a note timestamp onto a screen-space Y coordinate via <see cref="VsrgScrollCurve"/>.</summary>
        public float ComputeNoteY(VsrgScrollCurve scrollCurve, long noteTicks, long currentTicks, double playbackRate = 1.0)
        {
            ArgumentNullException.ThrowIfNull(scrollCurve);
            double distance = scrollCurve.GetDistancePixels(noteTicks, currentTicks, ScrollPixelsPerSecond, playbackRate);
            return (float)VsrgScrollCurve.GetNoteY(ReceptorY, distance, Upscroll);
        }

        /// <summary>
        /// <see cref="ComputeNoteY"/> from the visual seconds of the note and of the play clock
        /// (<see cref="VsrgScrollCurve.GetVisualTimeSeconds(long)"/>), to the same float.
        /// </summary>
        public float ProjectNoteY(double noteVisualSeconds, double currentVisualSeconds, double playbackRate = 1.0)
        {
            double distance = VsrgScrollCurve.DistanceBetween(
                noteVisualSeconds, currentVisualSeconds, ScrollPixelsPerSecond, playbackRate);
            return (float)VsrgScrollCurve.GetNoteY(ReceptorY, distance, Upscroll);
        }

        /// <summary>
        /// Computes vertical long-note body, head, and tail geometry for <paramref name="holdState"/>.
        /// While <see cref="VsrgHoldVisualState.Active"/> or <see cref="VsrgHoldVisualState.DroppedRelit"/>, the
        /// active end clamps cleanly to <see cref="ReceptorY"/>; when <paramref name="brokenHeadY"/> is supplied for a
        /// dropped hold, the broken head never un-shrinks toward the original start. <see cref="VsrgHoldVisualState.DroppedRelit"/>
        /// is dimmed and headless; where a hold held again lights up, it is placed as <see cref="VsrgHoldVisualState.Active"/>.
        /// </summary>
        public VsrgHoldBodyGeometry ComputeHoldGeometry(
            float headY,
            float tailY,
            VsrgHoldVisualState holdState,
            float? brokenHeadY = null)
        {
            if (holdState == VsrgHoldVisualState.Completed)
                return new VsrgHoldBodyGeometry(ReceptorY, ReceptorY, headY, tailY, false, false, false, false, false);

            // Prevent a broken/dropped hold from un-shrinking back past its last consumed head position.
            float effectiveStartY = headY;
            if (brokenHeadY is float brokenY && float.IsFinite(brokenY))
            {
                float minSpan = MathF.Min(headY, tailY);
                float maxSpan = MathF.Max(headY, tailY);
                effectiveStartY = Math.Clamp(brokenY, minSpan, maxSpan);
            }

            bool isActive = holdState == VsrgHoldVisualState.Active;
            bool isDropped = holdState == VsrgHoldVisualState.Dropped;
            bool isTakenAgain = holdState == VsrgHoldVisualState.DroppedRelit;

            if (isActive || isTakenAgain)
            {
                bool tailPastReceptor = Upscroll ? tailY < ReceptorY : tailY > ReceptorY;
                if (tailPastReceptor)
                {
                    return new VsrgHoldBodyGeometry(
                        ReceptorY,
                        ReceptorY,
                        ReceptorY,
                        tailY,
                        DrawHead: false,
                        DrawBody: false,
                        DrawTail: false,
                        IsClampedToReceptor: true,
                        IsDimmed: isTakenAgain);
                }

                float clampedHeadY = ReceptorY;
                float topY = MathF.Min(clampedHeadY, tailY);
                float bottomY = MathF.Max(clampedHeadY, tailY);
                return new VsrgHoldBodyGeometry(
                    topY,
                    bottomY,
                    clampedHeadY,
                    tailY,
                    DrawHead: isActive,
                    DrawBody: bottomY > topY + 0.5f,
                    DrawTail: true,
                    IsClampedToReceptor: true,
                    IsDimmed: isTakenAgain);
            }

            float bodyTop = MathF.Min(effectiveStartY, tailY);
            float bodyBottom = MathF.Max(effectiveStartY, tailY);
            return new VsrgHoldBodyGeometry(
                bodyTop,
                bodyBottom,
                effectiveStartY,
                tailY,
                DrawHead: !isDropped,
                DrawBody: bodyBottom > bodyTop + 0.5f,
                DrawTail: true,
                IsClampedToReceptor: false,
                IsDimmed: isDropped);
        }
    }

    /// <summary>Resolved GPU-free VSRG skin styling snapshot for one frame or unit test verification.</summary>
    public readonly record struct VsrgResolvedSkinStyle(
        string NoteShape,
        float ColumnWidth,
        float ColumnSpacing,
        float NoteHeight,
        float ReceptorPosition,
        float LaneDividerWidth,
        float ScratchWidthMultiplier,
        bool HitLightingEnabled,
        float HitLightingIntensity,
        Colour4 LaneBackground,
        Colour4 LaneDividerColor,
        Colour4 ReceptorColor,
        Colour4 ReceptorPressedColor,
        Colour4 MineColor,
        Colour4 ScratchColor,
        Colour4? HoldBodyColor,
        Colour4? HoldTailColor,
        IReadOnlyList<Colour4> ColumnColors);

    /// <summary>
    /// Vertical-scrolling VSRG playfield drawable supporting 1K..18K layouts, distinct scratch lanes,
    /// upscroll and downscroll, tap notes, long notes and rolls (pending, active, and dropped), mines,
    /// pressed lane illumination, receptor hit lighting, and OpenRT's HUD/UR bar children.
    /// </summary>
    public sealed class VsrgPlayfieldDrawable : CompositeDrawable, IPlayfield
    {
        private const double ReceptorFlashLifetimeMs = 180.0;
        private const double JudgmentDisplayLifetimeMs = 650.0;
        // The size of the judgment in the middle of the lanes, in points, at a Judgment size of 100%.
        private const float CentreJudgmentSize = 30f;
        // The popup over one lane, as long and as far as RhythmTyper's popup over a key.
        private const double LanePopupLifetimeMs = 700.0;
        private const float LanePopupGap = 20f;
        private const float LanePopupRise = 35f;

        private sealed record ReceptorFlash(double SpawnTimeMs, Colour4 Colour);

        // What a long note is beyond where it lies: a roll is cut into rungs and fades as its life runs out, from 1 to 0.
        private readonly record struct LongNoteKind(bool Roll, float Life);

        private readonly record struct ShapedHead(
            NoteType Type,
            VsrgColumnRect Column,
            VsrgNotePlacement Placement,
            Colour4 Colour,
            float Size,
            VsrgNoteForm Form,
            LongNoteKind Long);

        private sealed record ShownJudgment(HitResult Result, bool IsMineHit, double SpawnTimeMs);

        private static readonly VsrgSkinData FallbackVsrgSkin = VsrgSkinData.CreateDefault();

        // The player's looks for a long note that was let go, as one frame reads them.
        private readonly record struct HoldLooks(ManiaHeldAgainLook HeldAgain, VsrgLetGoColours LetGo, VsrgLetGoColours Own)
        {
            public bool LightsTakenAgain => HeldAgain is not (ManiaHeldAgainLook.AsLetGo or ManiaHeldAgainLook.OwnColour);
        }

        // The share of its colours a live roll keeps when its life has all but run out, as in Etterna's noteskins.
        private const float RollDarkestShare = 0.25f;

        private readonly SkinManager skinManager;
        private readonly ScoreProcessor scoreProcessor;
        private readonly object stateLock = new();
        private double? playerReceptorPosition;

        private BeatmapDifficulty? currentDifficulty;
        private VsrgPreparedNotes? preparedNotes;
        private IVsrgJudgeSession? judgeSession;
        private VsrgJudgeSummary? latestSummary;
        private KeymodeKey shownKeymode;
        private bool[] columnPressed = new bool[KeymodeKey.MaxVsrgKeyCount];
        private ReceptorFlash?[] receptorFlashes = new ReceptorFlash?[KeymodeKey.MaxVsrgKeyCount];
        private long[] holdConsumedTicks = Array.Empty<long>();
        private Dictionary<int, VsrgHoldOverride>? visualHoldOverrides;
        private HashSet<int>? visualHiddenNotes;
        private volatile ShownJudgment? centerJudgment;
        // The last judgment of each lane, for the popups of Judgment position "On each note"; under stateLock.
        private readonly ShownJudgment?[] laneJudgments = new ShownJudgment?[KeymodeKey.MaxVsrgKeyCount];
        private ManiaNoteColours noteColouring = ManiaNoteColours.ByLane;
        // Set when something the colouring was built from changes; the next frame builds it again.
        private volatile bool colouringChanged;
        // What the colouring read from the lane skin, under stateLock with it. An edit changes the skin in place, which
        // raises no event, so each frame holds these against the skin's own.
        private bool? colouredChoice;
        private object? colouredTable;
        private double lastUpdateChartMs;
        private bool hasLastUpdateChartMs;
        // What Layout was last computed from, written under stateLock together with it.
        private int lastViewportWidth;
        private int lastViewportHeight;
        private bool lastUpscroll;
        private ScratchSide lastScratchSide;
        private bool lastSplitPlayfield;
        private double lastScrollPixelsPerSecond;
        private float? lastSkinColumnWidth;
        private float lastSkinColumnSpacing;
        private float? lastSkinNoteHeight;
        private float lastSkinReceptorPos;
        private float lastSkinScratchMul;
        private string lastSkinNoteShape = "";

        // Draw thread only: copies of the state the other threads write, refilled each frame, and what a frame would
        // otherwise build again from unchanged values.
        private readonly bool[] drawPressed = new bool[KeymodeKey.MaxVsrgKeyCount];
        private readonly ReceptorFlash?[] drawFlashes = new ReceptorFlash?[KeymodeKey.MaxVsrgKeyCount];
        private readonly ShownJudgment?[] drawLaneJudgments = new ShownJudgment?[KeymodeKey.MaxVsrgKeyCount];
        private readonly Dictionary<int, VsrgHoldOverride> drawHoldOverrides = new();
        private readonly HashSet<int> drawHiddenNotes = new();
        private readonly VsrgSkinStyleCache styleCache = new();
        // The heads, taps and mines of shaped lanes, placed by the pass over the notes and drawn after it.
        private readonly List<ShapedHead> shapedHeads = new(256);
        private const float CentreComboSize = 36f;
        private readonly NumberText comboText = new(CentreComboSize, true);
        private IGlyphSource? comboGlyphs;
        private int comboShown;
        // The colour of each judgment as last parsed, and the skin's text it was parsed from.
        private readonly string?[] judgmentColourHex = new string?[(int)HitResult.Marvelous + 1];
        private readonly Colour4[] judgmentColourShown = new Colour4[(int)HitResult.Marvelous + 1];

        /// <summary>Resolves all active VSRG skin styling values for <paramref name="keymode"/> with safe fallbacks.</summary>
        public static VsrgResolvedSkinStyle ResolveSkinStyle(SkinData? skin, KeymodeKey keymode)
        {
            var vsrg = skin?.Vsrg ?? VsrgSkinData.CreateDefault();
            int count = keymode.Mode == GameMode.Vsrg && keymode.IsValid ? keymode.KeyCount : 4;
            var safeKeymode = keymode.Mode == GameMode.Vsrg && keymode.IsValid ? keymode : KeymodeKey.Vsrg(4);
            var cols = new Colour4[count];
            for (int c = 0; c < count; c++)
                cols[c] = vsrg.ResolveColumnColor(safeKeymode, c);

            return new VsrgResolvedSkinStyle(
                vsrg.SafeNoteShape,
                vsrg.ColumnWidthFor(safeKeymode),
                vsrg.SafeColumnSpacing,
                vsrg.ShapeNoteHeight,
                vsrg.SafeReceptorPosition,
                vsrg.SafeLaneDividerWidth,
                vsrg.SafeScratchWidthMultiplier,
                vsrg.HitLightingEnabled,
                vsrg.SafeHitLightingIntensity,
                vsrg.ResolveLaneBackground(),
                vsrg.ResolveLaneDividerColor(),
                vsrg.ResolveReceptorColor(),
                vsrg.ResolveReceptorPressedColor(),
                vsrg.ResolveMineColor(),
                vsrg.ResolveScratchColor(),
                vsrg.ResolveHoldBodyColor(),
                vsrg.ResolveHoldTailColor(),
                cols);
        }

        public URBarDrawable URBar { get; }
        public ScoreHUDDrawable ScoreHUD { get; }

        public double CurrentTrackTime { get; set; }
        public double JudgementOffsetMs { get; set; }
        public double RenderOffsetMs { get; set; }
        public double PlaybackRate { get; set; } = 1.0;
        public bool Upscroll { get; set; }
        public ScratchSide ScratchSide { get; set; } = ScratchSide.Left;
        public double ScrollPixelsPerSecond { get; set; } = VsrgPlayfieldLayout.DefaultScrollPixelsPerSecond;
        /// <summary>The player's own hit line position, or null to draw it where the lane skin says (<see cref="VsrgHitLine"/>).</summary>
        public double? PlayerReceptorPosition
        {
            // Two words wide, so a read during a write could mix an old and a new half.
            get { lock (stateLock) return playerReceptorPosition; }
            set { lock (stateLock) playerReceptorPosition = value; }
        }
        /// <summary>Whether two halves stand apart; false draws every chart as one block.</summary>
        public bool SplitPlayfield { get; set; } = true;
        public bool ShowHud { get; set; } = true;

        /// <summary>Most recently computed playfield layout for the active viewport and chart keymode.</summary>
        public VsrgPlayfieldLayout Layout { get; private set; } =
            VsrgPlayfieldLayout.Compute(1280, 720, 4, 0UL, ScratchSide.Left, upscroll: false);

        public VsrgPlayfieldDrawable(SkinManager skinManager, ScoreProcessor scoreProcessor)
        {
            this.skinManager = skinManager ?? throw new ArgumentNullException(nameof(skinManager));
            this.scoreProcessor = scoreProcessor ?? throw new ArgumentNullException(nameof(scoreProcessor));
            skinManager.ManiaNoteColours.ValueChanged += _ => colouringChanged = true;
            skinManager.CurrentVsrgSkin.ValueChanged += _ => colouringChanged = true;
            RelativeSizeAxes = Axes.Both;
            Size = Vector2.One;

            URBar = new URBarDrawable(scoreProcessor, skinManager, GameMode.Vsrg, () => skinManager.CurrentVsrgSkin.Value)
            {
                Anchor = Anchor.BottomCentre,
                Origin = Anchor.BottomCentre,
                Position = new Vector2(0, -18)
            };

            // The lane skin's accent where its file names one, otherwise the typing skin's.
            ScoreHUD = new ScoreHUDDrawable(scoreProcessor, skinManager, () =>
                skinManager.CurrentVsrgSkin.Value is { Colors.StatesAccent: true } lanes ? lanes : skinManager.CurrentSkin.Value);

            Add(URBar);
            Add(ScoreHUD);
        }

        /// <summary>Loads <paramref name="difficulty"/> and rebuilds the scroll curve and per-note tracking buffers.</summary>
        public void LoadDifficulty(BeatmapDifficulty difficulty) => LoadDifficulty(difficulty, null);

        /// <summary>Loads <paramref name="difficulty"/> as <see cref="LoadDifficulty(BeatmapDifficulty)"/> does.</summary>
        /// <param name="keymode">The keymode the chart is shown in; null for its own layout.</param>
        public void LoadDifficulty(BeatmapDifficulty difficulty, KeymodeKey? keymode)
        {
            ArgumentNullException.ThrowIfNull(difficulty);
            lock (stateLock)
            {
                currentDifficulty = difficulty;
                shownKeymode = keymode ?? difficulty.Keymode;
                preparedNotes = VsrgPreparedNotes.From(difficulty.Notes, VsrgScrollCurve.FromDifficulty(difficulty));
                holdConsumedTicks = new long[difficulty.Notes.Count];
                for (int i = 0; i < difficulty.Notes.Count; i++)
                    holdConsumedTicks[i] = difficulty.Notes[i].StartTime.Ticks;
                Array.Clear(columnPressed);
                Array.Clear(receptorFlashes);
                visualHoldOverrides = null;
                visualHiddenNotes = null;
                centerJudgment = null;
                Array.Clear(laneJudgments);
                latestSummary = null;
                hasLastUpdateChartMs = false;

                colouringChanged = false;
                noteColouring = ColouringOf(difficulty);
            }

            if (difficulty.ParentSet != null)
            {
                ScoreHUD.SongTitle = $"{difficulty.ParentSet.ArtistOf(difficulty)} - {difficulty.ParentSet.TitleOf(difficulty)}";
                ScoreHUD.DifficultyName = difficulty.Name;
            }
            else if (!string.IsNullOrEmpty(difficulty.Name))
            {
                ScoreHUD.DifficultyName = difficulty.Name;
            }

            URBar.Clear();
            RecomputeLayout(Layout.ViewportWidth, Layout.ViewportHeight);
        }

        private ManiaNoteColours ColouringOf(BeatmapDifficulty difficulty)
        {
            var skin = skinManager.CurrentVsrgSkin.Value;
            // Noted before the skin is read, so that an edit in between is seen by the next frame.
            colouredChoice = skin.SnapColoringEnabled;
            colouredTable = skin.SnapColors;
            return ManiaNoteColours.For(difficulty, ManiaNoteColouringOptions.Resolve(skin, skinManager.ManiaNoteColours.Value));
        }

        /// <summary>Attaches the live or replay <see cref="IVsrgJudgeSession"/> queried for note/hold visual states.</summary>
        public void AttachSession(IVsrgJudgeSession? session)
        {
            lock (stateLock)
            {
                judgeSession = session;
            }
        }

        /// <summary>Updates the latest authoritative summary displayed by the HUD and center combo readout.</summary>
        public void UpdateSummary(VsrgJudgeSummary? summary)
        {
            lock (stateLock)
            {
                latestSummary = summary;
            }
            ScoreHUD.SetVsrgOverride(summary);
        }

        /// <summary>Sets the visual pressed illumination state for logical column <paramref name="column"/>.</summary>
        public void SetColumnPressed(byte column, bool pressed)
        {
            lock (stateLock)
            {
                if (column < columnPressed.Length)
                    columnPressed[column] = pressed;
            }
        }

        /// <summary>Clears all column pressed states (for pause/focus-loss/reset).</summary>
        public void ClearPressedColumns()
        {
            lock (stateLock)
            {
                Array.Clear(columnPressed);
            }
        }

        /// <summary>
        /// Overrides the visual hold state for <paramref name="noteIndex"/> (used by headless preview capture scenes).
        /// </summary>
        public void SetVisualHoldState(int noteIndex, VsrgHoldVisualState state, long? consumedTicks = null)
        {
            lock (stateLock)
            {
                visualHoldOverrides ??= new Dictionary<int, VsrgHoldOverride>();
                visualHoldOverrides[noteIndex] = new VsrgHoldOverride(state, consumedTicks);
                if (consumedTicks is long ct && (uint)noteIndex < (uint)holdConsumedTicks.Length)
                    holdConsumedTicks[noteIndex] = Math.Max(holdConsumedTicks[noteIndex], ct);
            }
        }

        /// <summary>Marks <paramref name="noteIndex"/> as visually hidden (e.g. already hit in a preview scene).</summary>
        public void SetVisualNoteHidden(int noteIndex, bool hidden = true)
        {
            lock (stateLock)
            {
                if (hidden)
                {
                    visualHiddenNotes ??= new HashSet<int>();
                    visualHiddenNotes.Add(noteIndex);
                }
                else
                {
                    visualHiddenNotes?.Remove(noteIndex);
                }
            }
        }

        /// <summary>Triggers receptor hit lighting and center judgment display for <paramref name="evt"/>.</summary>
        public void NotifyJudgment(in VsrgJudgeEvent evt, double eventTimeMs)
        {
            var skin = skinManager.CurrentVsrgSkin.Value;
            var vsrg = skin.Vsrg;
            Colour4 mineCol = vsrg != null ? vsrg.ResolveMineColor() : new Colour4(1f, 0.22f, 0.25f, 1f);
            Colour4 colour = evt.IsMineHit ? mineCol : JudgmentColour(skin, evt.Judgement);
            var shown = new ShownJudgment(evt.Judgement, evt.IsMineHit, eventTimeMs);
            lock (stateLock)
            {
                if (!evt.IsMineHit && evt.Judgement != HitResult.Miss && evt.Judgement != HitResult.None
                    && evt.Column < receptorFlashes.Length)
                    receptorFlashes[evt.Column] = new ReceptorFlash(eventTimeMs, colour);
                if (evt.Column < laneJudgments.Length)
                    laneJudgments[evt.Column] = shown;
            }

            centerJudgment = shown;
        }

        /// <summary>Triggers a receptor hit flash and center judgment directly (used by preview capture scenes).</summary>
        public void TriggerPreviewFeedback(byte column, HitResult result, double timeMs, int? previewCombo = null)
        {
            var skin = skinManager.CurrentVsrgSkin.Value;
            var shown = new ShownJudgment(result, IsMineHit: false, timeMs);
            lock (stateLock)
            {
                if (column < receptorFlashes.Length)
                    receptorFlashes[column] = new ReceptorFlash(timeMs, JudgmentColour(skin, result));
                if (column < laneJudgments.Length)
                    laneJudgments[column] = shown;
                if (previewCombo is int combo)
                {
                    latestSummary = new VsrgJudgeSummary(
                        Score: 984250,
                        AccuracyE5: 9_924_000,
                        AccuracyPercent: 99.24,
                        Combo: combo,
                        MaxCombo: combo,
                        Marvelous: combo,
                        Perfect: 8,
                        Great: 2,
                        Good: 0,
                        Bad: 0,
                        Miss: 0,
                        MineHits: 0,
                        HoldDrops: 0,
                        TotalJudged: combo + 10,
                        MeanErrorMs: -1.4,
                        UnstableRate: 62.5,
                        Events: Array.Empty<VsrgJudgeEvent>());
                    ScoreHUD.SetVsrgOverride(latestSummary);
                }
            }
            centerJudgment = shown;
        }

        /// <summary>Clears transient visual effects and held lane states.</summary>
        public void Flush()
        {
            lock (stateLock)
            {
                Array.Clear(columnPressed);
                Array.Clear(receptorFlashes);
                centerJudgment = null;
                Array.Clear(laneJudgments);
                judgeSession = null;
                latestSummary = null;
                hasLastUpdateChartMs = false;
            }
            URBar.Clear();
            ScoreHUD.SetVsrgOverride(null);
        }

        void IPlayfield.Update(double chartTimeMs)
        {
            double elapsed = hasLastUpdateChartMs ? Math.Max(0.0, chartTimeMs - lastUpdateChartMs) : 0.0;
            lastUpdateChartMs = chartTimeMs;
            hasLastUpdateChartMs = true;
            CurrentTrackTime = chartTimeMs;
            Update(chartTimeMs, elapsed);
        }

        public override void Update(double currentTime, double elapsedFrameTime)
        {
            base.Update(currentTime, elapsedFrameTime);
            CurrentTrackTime = currentTime;
            long renderTicks = InputTiming.MillisecondsToTicks(currentTime - RenderOffsetMs);

            lock (stateLock)
            {
                if (preparedNotes != null && judgeSession != null)
                    preparedNotes.AdvanceConsumed(judgeSession, renderTicks, holdConsumedTicks);
            }
        }

        public void UpdateLayout(int viewportWidth, int viewportHeight)
        {
            RefreshLayout(viewportWidth, viewportHeight);
            UpdateLayout(new Vector2(viewportWidth, viewportHeight), Vector2.Zero);
        }

        public void Draw(VeldridRenderer renderer, double chartTimeMs)
        {
            CurrentTrackTime = chartTimeMs;
            Draw(renderer);
        }

        public override void Draw(VeldridRenderer renderer)
        {
            if (!IsPresent) return;

            var skin = skinManager.CurrentVsrgSkin.Value;

            int vpW = Math.Max(1, (int)MathF.Round(renderer.ViewportWidth));
            int vpH = Math.Max(1, (int)MathF.Round(renderer.ViewportHeight));
            RefreshLayout(vpW, vpH);

            VsrgPreparedNotes? notes;
            IVsrgJudgeSession? session;
            VsrgJudgeSummary? summary;
            ManiaNoteColours colouring;
            long[] consumed;
            Dictionary<int, VsrgHoldOverride>? holdOverrides = null;
            HashSet<int>? hiddenNotes = null;

            lock (stateLock)
            {
                notes = preparedNotes;
                session = judgeSession;
                summary = latestSummary;
                if (currentDifficulty != null
                    && (colouringChanged || skin.SnapColoringEnabled != colouredChoice || !ReferenceEquals(skin.SnapColors, colouredTable)))
                {
                    colouringChanged = false;
                    noteColouring = ColouringOf(currentDifficulty);
                }
                colouring = noteColouring;
                // Not copied: the array is as long as the chart, its entries only rise and each is read atomically, and a
                // new chart brings a new array.
                consumed = holdConsumedTicks;
                columnPressed.AsSpan().CopyTo(drawPressed);
                receptorFlashes.AsSpan().CopyTo(drawFlashes);
                laneJudgments.AsSpan().CopyTo(drawLaneJudgments);

                if (visualHoldOverrides != null)
                {
                    drawHoldOverrides.Clear();
                    foreach (var (index, forced) in visualHoldOverrides)
                        drawHoldOverrides[index] = forced;
                    holdOverrides = drawHoldOverrides;
                }

                if (visualHiddenNotes != null)
                {
                    drawHiddenNotes.Clear();
                    foreach (int index in visualHiddenNotes)
                        drawHiddenNotes.Add(index);
                    hiddenNotes = drawHiddenNotes;
                }
            }

            var layout = Layout;
            var style = styleCache.Resolve(skin, layout.Keymode);
            var looks = new HoldLooks(
                skinManager.ManiaHeldAgain.Value,
                VsrgLetGoColours.From(skinManager.ManiaLetGoColourValue),
                VsrgLetGoColours.From(skinManager.ManiaHeldAgainColourValue));
            double renderTimeMs = CurrentTrackTime - RenderOffsetMs;
            // A play is on screen before its clock has given a first time; until then the time is infinite and the lanes stay empty.
            bool clockStarted = double.IsFinite(renderTimeMs);
            long renderTicks = clockStarted ? InputTiming.MillisecondsToTicks(renderTimeMs) : 0L;
            double rate = PlaybackRate > 0.0 && double.IsFinite(PlaybackRate) ? PlaybackRate : 1.0;

            DrawStageAndLanes(renderer, layout, skin, style, colouring.ByBeat, drawPressed);
            if (notes != null && clockStarted)
            {
                DrawDroppedLongNotes(
                    renderer, layout, notes, session, colouring, consumed, holdOverrides, hiddenNotes, renderTicks, rate, style, looks);
            }
            DrawReceptors(renderer, layout, style, colouring.ByBeat, drawPressed, drawFlashes, renderTimeMs, rate);

            if (notes != null && clockStarted)
            {
                DrawNotes(
                    renderer,
                    layout,
                    notes,
                    session,
                    colouring,
                    consumed,
                    holdOverrides,
                    hiddenNotes,
                    renderTicks,
                    // The judge's clock, which no visual offset moves: how long a roll still lives is counted on it.
                    InputTiming.MillisecondsToTicks(CurrentTrackTime),
                    rate,
                    style,
                    looks);
            }

            DrawCenterFeedback(renderer, layout, skin, summary, renderTimeMs, rate);

            if (ShowHud)
            {
                ScoreHUD.SideRoom = layout.PlayfieldX - StageBorder;
                base.Draw(renderer);
            }
        }

        // Half the width of the judgment word and the combo, which stand in the middle of the lanes and, over one or two
        // lanes, reach past them. Their size does not follow the lanes'. The word also grows with Judgment size and moves
        // with Judgment offset.
        private const float FeedbackHalfWidth = 130f;

        // The stage is drawn this much wider than its lanes on each side.
        private const float StageBorder = 8f;

        /// <summary>How far across a viewport of this size the lanes and what stands on them reach.</summary>
        public PlayExtent ExtentFor(int viewportWidth, int viewportHeight)
        {
            RefreshLayout(viewportWidth, viewportHeight);
            var layout = Layout;
            float middle = layout.PlayfieldX + layout.PlayfieldWidth * 0.5f;
            var lanes = new PlayExtent(layout.PlayfieldX - StageBorder, layout.PlayfieldRight + StageBorder, middle)
                .Including(middle - FeedbackHalfWidth, middle + FeedbackHalfWidth);
            if (skinManager.JudgmentPosition.Value == JudgmentPosition.TopOfPlayfield)
            {
                float word = middle + skinManager.JudgmentOffsetX.Value * CanvasScale(layout);
                float half = FeedbackHalfWidth * MathF.Max(1f, JudgmentIndicator.SizeFactor(skinManager.JudgmentSize.Value));
                lanes = lanes.Including(word - half, word + half);
            }
            else
            {
                // An enlarged popup may be wider than its lane, so in the outer lanes it reaches past them.
                float past = (MathF.Max(1f, JudgmentIndicator.SizeFactor(skinManager.JudgmentSize.Value)) - 1f) * 0.5f;
                var columns = layout.VisualColumns;
                lanes = lanes.Including(
                    layout.PlayfieldX - columns[0].Width * past,
                    layout.PlayfieldRight + columns[columns.Count - 1].Width * past);
            }
            return URBar.Including(lanes);
        }

        // The judgment offsets are pixels of the 1080p canvas, as they are in RhythmTyper.
        private static float CanvasScale(VsrgPlayfieldLayout layout) =>
            Math.Min(layout.ViewportWidth / 1920f, layout.ViewportHeight / 1080f);

        // The update thread and the draw thread both call this: the check and the layout it leads to are one step.
        private void RefreshLayout(int viewportWidth, int viewportHeight)
        {
            lock (stateLock)
            {
                var vsrg = skinManager.CurrentVsrgSkin.Value.Vsrg ?? FallbackVsrgSkin;
                if (IsLayoutStale(viewportWidth, viewportHeight, vsrg))
                    RecomputeLayout(viewportWidth, viewportHeight);
            }
        }

        // Compared exactly: a layout is kept until an input differs, so a difference left unnoticed here would stay on
        // screen. The key count comes from the chart, the scratch lanes from the keymode it is shown in and the halves from
        // both, and loading a chart always lays out again.
        private bool IsLayoutStale(int viewportWidth, int viewportHeight, VsrgSkinData vsrg) =>
            viewportWidth != lastViewportWidth
            || viewportHeight != lastViewportHeight
            || Upscroll != lastUpscroll
            || ScratchSide != lastScratchSide
            || SplitPlayfield != lastSplitPlayfield
            || !ScrollPixelsPerSecond.Equals(lastScrollPixelsPerSecond)
            || !Nullable.Equals(vsrg.SafeColumnWidth, lastSkinColumnWidth)
            || !vsrg.SafeColumnSpacing.Equals(lastSkinColumnSpacing)
            || !Nullable.Equals(vsrg.SafeNoteHeight, lastSkinNoteHeight)
            || !ReceptorPositionFor(vsrg).Equals(lastSkinReceptorPos)
            || !vsrg.SafeScratchWidthMultiplier.Equals(lastSkinScratchMul)
            || vsrg.SafeNoteShape != lastSkinNoteShape;

        private float ReceptorPositionFor(VsrgSkinData vsrg) => VsrgHitLine.FromTop(PlayerReceptorPosition, vsrg, Upscroll);

        private void RecomputeLayout(int viewportWidth, int viewportHeight)
        {
            lock (stateLock)
            {
                int keyCount = 4;
                ulong scratchMask = 0UL;
                if (currentDifficulty != null && FormatKeys.IsValidVsrgKeyCount(currentDifficulty.KeyCount))
                {
                    keyCount = currentDifficulty.KeyCount;
                    ulong validMask = (1UL << keyCount) - 1UL;
                    scratchMask = shownKeymode.ScratchMask & validMask;
                }

                var vsrg = skinManager.CurrentVsrgSkin.Value.Vsrg ?? FallbackVsrgSkin;
                lastViewportWidth = viewportWidth;
                lastViewportHeight = viewportHeight;
                lastUpscroll = Upscroll;
                lastScratchSide = ScratchSide;
                lastSplitPlayfield = SplitPlayfield;
                lastScrollPixelsPerSecond = ScrollPixelsPerSecond;
                lastSkinColumnWidth = vsrg.SafeColumnWidth;
                lastSkinColumnSpacing = vsrg.SafeColumnSpacing;
                lastSkinNoteHeight = vsrg.SafeNoteHeight;
                lastSkinReceptorPos = ReceptorPositionFor(vsrg);
                lastSkinScratchMul = vsrg.SafeScratchWidthMultiplier;
                lastSkinNoteShape = vsrg.SafeNoteShape;

                Layout = VsrgPlayfieldLayout.Compute(
                    viewportWidth,
                    viewportHeight,
                    keyCount,
                    scratchMask,
                    lastScratchSide,
                    lastUpscroll,
                    lastScrollPixelsPerSecond,
                    lastSkinNoteHeight,
                    lastSkinColumnSpacing,
                    lastSkinColumnWidth,
                    lastSkinReceptorPos,
                    lastSkinScratchMul,
                    lastSkinNoteShape,
                    twoHalves: currentDifficulty != null && shownKeymode.IsDouble,
                    // A chart made for two halves shows them in a keymode of one block too. One scratch at the edge of all
                    // lanes leaves no middle between the hands.
                    split: lastSplitPlayfield && new KeymodeKey(GameMode.Vsrg, keyCount, scratchMask,
                        halves: currentDifficulty != null && (shownKeymode.IsDouble || currentDifficulty.Keymode.IsDouble)).IsDouble);
            }
        }

        private void DrawStageAndLanes(
            VeldridRenderer renderer,
            VsrgPlayfieldLayout layout,
            SkinData skin,
            in VsrgResolvedSkinStyle style,
            bool byBeat,
            bool[] pressed)
        {
            float borderPad = StageBorder;
            float stageX = layout.PlayfieldX - borderPad;
            float stageW = layout.PlayfieldWidth + borderPad * 2f;
            float stageH = layout.ViewportHeight;

            Colour4 baseBg = style.LaneBackground;
            Colour4 stageBacking = new Colour4(baseBg.R * 0.65f, baseBg.G * 0.65f, baseBg.B * 0.65f, Math.Clamp(baseBg.A + 0.06f, 0f, 1f) * Alpha);
            renderer.DrawQuad(Quad.FromRectangle(stageX, 0f, stageW, stageH), stageBacking);

            Colour4 railCol = skin.Colors.Accent.MultiplyAlpha(0.75f * Alpha);
            renderer.DrawQuad(Quad.FromRectangle(stageX, 0f, 3f, stageH), railCol);
            renderer.DrawQuad(Quad.FromRectangle(stageX + stageW - 3f, 0f, 3f, stageH), railCol);

            var cols = layout.VisualColumns;
            float beamHeight = MathF.Min(280f, layout.ViewportHeight * 0.32f);
            Colour4 scratchTint = new Colour4(
                Math.Clamp(baseBg.R * 0.80f + style.ScratchColor.R * 0.16f, 0f, 1f),
                Math.Clamp(baseBg.G * 0.80f + style.ScratchColor.G * 0.16f, 0f, 1f),
                Math.Clamp(baseBg.B * 0.80f + style.ScratchColor.B * 0.16f, 0f, 1f),
                baseBg.A * Alpha);
            Colour4 evenBg = baseBg.MultiplyAlpha(Alpha);
            Colour4 oddBg = new Colour4(baseBg.R * 0.85f, baseBg.G * 0.85f, baseBg.B * 0.85f, baseBg.A * Alpha);

            for (int v = 0; v < cols.Count; v++)
            {
                VsrgColumnRect col = cols[v];
                Colour4 laneBg = col.IsScratch ? scratchTint : (v % 2 == 0 ? evenBg : oddBg);
                renderer.DrawQuad(Quad.FromRectangle(col.X, 0f, col.Width, stageH), laneBg);

                if (v > 0 && style.LaneDividerWidth > 0.01f)
                {
                    float divW = MathF.Max(1f, style.LaneDividerWidth);
                    float dividerX = col.X - (layout.ColumnGap + divW) * 0.5f;
                    renderer.DrawQuad(
                        Quad.FromRectangle(dividerX, 0f, divW, stageH),
                        style.LaneDividerColor.MultiplyAlpha(Alpha));
                }

                if (col.LogicalColumn < pressed.Length && pressed[col.LogicalColumn])
                {
                    // By beat a lane has no color of its own, so its light is white. A scratch lane keeps its color.
                    Colour4 baseBeam = byBeat && !col.IsScratch ? Colour4.White : ColumnAccentColor(col, style);
                    Colour4 nearCol = baseBeam.MultiplyAlpha(0.36f * Alpha);
                    Colour4 farCol = baseBeam.MultiplyAlpha(0f);
                    if (layout.Upscroll)
                    {
                        Quad beamQuad = Quad.FromRectangle(col.X, layout.ReceptorY, col.Width, beamHeight);
                        renderer.DrawVerticalGradient(beamQuad, nearCol, farCol);
                    }
                    else
                    {
                        Quad beamQuad = Quad.FromRectangle(col.X, layout.ReceptorY - beamHeight, col.Width, beamHeight);
                        renderer.DrawVerticalGradient(beamQuad, farCol, nearCol);
                    }
                }
            }
        }

        private void DrawReceptors(
            VeldridRenderer renderer,
            VsrgPlayfieldLayout layout,
            in VsrgResolvedSkinStyle style,
            bool byBeat,
            bool[] pressed,
            ReceptorFlash?[] flashes,
            double renderTimeMs,
            double rate)
        {
            if (VsrgNoteShapes.IsShape(style.NoteShape))
            {
                DrawShapedReceptors(renderer, layout, style, byBeat, pressed, flashes, renderTimeMs, rate);
                return;
            }

            renderer.DrawQuad(
                Quad.FromRectangle(layout.PlayfieldX, layout.ReceptorY - 1.5f, layout.PlayfieldWidth, 3f),
                style.ReceptorColor.MultiplyAlpha(0.65f * Alpha));

            var cols = layout.VisualColumns;
            float recH = layout.ReceptorHeight;
            float recY = layout.ReceptorY - recH * 0.5f;

            for (int v = 0; v < cols.Count; v++)
            {
                VsrgColumnRect col = cols[v];
                bool isPressed = col.LogicalColumn < pressed.Length && pressed[col.LogicalColumn];
                Colour4 accent = ReceptorAccent(col, style, byBeat);

                float padX = 2f;
                Quad recQuad = Quad.FromRectangle(col.X + padX, recY, MathF.Max(4f, col.Width - padX * 2f), recH);
                Colour4 fill = isPressed
                    ? style.ReceptorPressedColor.MultiplyAlpha(0.85f * Alpha)
                    : (col.IsScratch
                        ? new Colour4(
                            style.ScratchColor.R * 0.35f,
                            style.ScratchColor.G * 0.35f,
                            style.ScratchColor.B * 0.35f,
                            0.90f * Alpha)
                        : style.ReceptorColor.MultiplyAlpha(0.55f * Alpha));
                Colour4 border = isPressed
                    ? Colour4.White.MultiplyAlpha(0.95f * Alpha)
                    : accent.MultiplyAlpha(col.IsScratch ? 0.90f * Alpha : 0.70f * Alpha);

                renderer.DrawCard(recQuad, fill, border, cornerRadius: 5f, borderThickness: isPressed ? 2.5f : 1.8f);

                if (TryGetFlash(style, col, flashes, renderTimeMs, rate, out ReceptorFlash flash, out float t))
                {
                    float glowExpand = 6f + (1f - t) * 8f * style.HitLightingIntensity;
                    float glowAlpha = Math.Clamp(0.55f * style.HitLightingIntensity, 0f, 1f) * t * Alpha;
                    Quad flashQuad = Quad.FromRectangle(
                        col.X - glowExpand * 0.35f,
                        recY - glowExpand * 0.5f,
                        col.Width + glowExpand * 0.7f,
                        recH + glowExpand);
                    renderer.DrawRoundedRectangle(flashQuad, flash.Colour.MultiplyAlpha(glowAlpha), cornerRadius: 8f);
                    renderer.DrawRoundedBorder(recQuad, Colour4.White.MultiplyAlpha(0.85f * t * Alpha), cornerRadius: 5f, thickness: 2.5f);
                }
            }
        }

        // The hit lighting of a lane while it lasts; strength runs from 1 at the hit to 0.
        private static bool TryGetFlash(
            in VsrgResolvedSkinStyle style,
            VsrgColumnRect col,
            ReceptorFlash?[] flashes,
            double renderTimeMs,
            double rate,
            out ReceptorFlash flash,
            out float strength)
        {
            flash = null!;
            strength = 0f;
            if (!style.HitLightingEnabled || style.HitLightingIntensity <= 0.001f
                || col.LogicalColumn >= flashes.Length || flashes[col.LogicalColumn] is not { } shown)
                return false;

            double elapsedRealMs = (renderTimeMs - shown.SpawnTimeMs) / rate;
            if (!(elapsedRealMs >= 0.0 && elapsedRealMs < ReceptorFlashLifetimeMs))
                return false;

            flash = shown;
            strength = 1f - (float)(elapsedRealMs / ReceptorFlashLifetimeMs);
            return true;
        }

        // A ring of the note's shape and size in each lane. The line runs between the rings, not through them.
        private void DrawShapedReceptors(
            VeldridRenderer renderer,
            VsrgPlayfieldLayout layout,
            in VsrgResolvedSkinStyle style,
            bool byBeat,
            bool[] pressed,
            ReceptorFlash?[] flashes,
            double renderTimeMs,
            double rate)
        {
            var cols = layout.VisualColumns;
            string shape = style.NoteShape;
            Colour4 line = style.ReceptorColor.MultiplyAlpha(0.45f * Alpha);
            float lineStart = layout.PlayfieldX;
            for (int v = 0; v <= cols.Count; v++)
            {
                float lineEnd = layout.PlayfieldRight;
                float nextStart = lineEnd;
                if (v < cols.Count)
                {
                    float size = ShapeSize(shape, cols[v], layout, style);
                    // Ends inside the ring, so that no gap shows between them.
                    float half = MathF.Max(0f, size * 0.5f - 1f);
                    lineEnd = cols[v].CenterX - half;
                    nextStart = cols[v].CenterX + half;
                }
                if (lineEnd > lineStart)
                    renderer.DrawQuad(Quad.FromRectangle(lineStart, layout.ReceptorY - 1f, lineEnd - lineStart, 2f), line);
                lineStart = nextStart;
            }

            for (int v = 0; v < cols.Count; v++)
            {
                VsrgColumnRect col = cols[v];
                bool isPressed = col.LogicalColumn < pressed.Length && pressed[col.LogicalColumn];
                Colour4 accent = ReceptorAccent(col, style, byBeat);
                float size = ShapeSize(shape, col, layout, style);
                var centre = new Vector2(col.CenterX, layout.ReceptorY);

                VsrgNoteForm form = layout.FormOf(col);

                VsrgNoteShapes.Receptor(
                    renderer, form, centre, size, isPressed, col.IsScratch, accent,
                    style.ReceptorColor, style.ReceptorPressedColor, style.ScratchColor, Alpha);

                if (TryGetFlash(style, col, flashes, renderTimeMs, rate, out ReceptorFlash flash, out float t))
                {
                    float glowExpand = 6f + (1f - t) * 8f * style.HitLightingIntensity;
                    float glowAlpha = Math.Clamp(0.55f * style.HitLightingIntensity, 0f, 1f) * t * Alpha;
                    VsrgNoteShapes.Fill(renderer, form, centre, size + glowExpand, flash.Colour.MultiplyAlpha(glowAlpha));
                    float ring = VsrgNoteShapes.RingWidth(size) * 1.3f;
                    VsrgNoteShapes.Outlined(renderer, form, centre, size, default, Colour4.White.MultiplyAlpha(0.85f * t * Alpha), ring);
                }
            }
        }

        private static float ShapeSize(string shape, VsrgColumnRect col, VsrgPlayfieldLayout layout, in VsrgResolvedSkinStyle style) =>
            VsrgNoteShapes.Diameter(shape, col.Width, layout.NormalColumnWidth, style.NoteHeight);

        // A long note is dropped at the earliest where its head is judged, at most this long before the note starts.
        private static readonly long DroppedBeforeStartTicks = TimeSpan.FromSeconds(2).Ticks;

        // A long note drawn as let go lies under the receptors, held again or not: they still have to show where the next
        // note lands and, with no head over them, which keys are held.
        private void DrawDroppedLongNotes(
            VeldridRenderer renderer,
            VsrgPlayfieldLayout layout,
            VsrgPreparedNotes notes,
            IVsrgJudgeSession? session,
            ManiaNoteColours colouring,
            long[] consumedTicks,
            Dictionary<int, VsrgHoldOverride>? holdOverrides,
            HashSet<int>? hiddenNotes,
            long renderTicks,
            double rate,
            in VsrgResolvedSkinStyle style,
            in HoldLooks looks)
        {
            float noteH = layout.NoteHeight;
            bool shaped = VsrgNoteShapes.IsShape(style.NoteShape);
            bool lightTakenAgain = looks.LightsTakenAgain;
            double currentVisualSeconds = notes.VisualSecondsAt(renderTicks);

            foreach (ref readonly VsrgPreparedNote hold in notes.HoldsByStart)
            {
                if (hold.StartTicks > renderTicks + DroppedBeforeStartTicks)
                    break;

                VsrgHoldVisualState state = holdOverrides != null && holdOverrides.TryGetValue(hold.Index, out VsrgHoldOverride forced)
                    ? forced.State
                    : (session?.GetHoldState(hold.Index) ?? VsrgHoldVisualState.Pending);
                bool takenAgain = state == VsrgHoldVisualState.DroppedRelit;
                if ((state != VsrgHoldVisualState.Dropped && (!takenAgain || lightTakenAgain))
                    || !notes.TryPlace(
                        in hold, layout, currentVisualSeconds, renderTicks, rate, session, consumedTicks,
                        holdOverrides, hiddenNotes, lightTakenAgain, out VsrgNotePlacement placement))
                    continue;

                VsrgColumnRect col = layout.GetColumnByLogicalIndex(hold.Column);
                DrawLongNote(
                    renderer, col, placement.Hold, ResolveNoteColor(col, style, hold.Index, colouring), noteH,
                    shaped ? ShapeSize(style.NoteShape, col, layout, style) : 0f, layout.FormOf(col), layout.Upscroll, style,
                    takenAgain && looks.HeldAgain == ManiaHeldAgainLook.OwnColour ? looks.Own : looks.LetGo,
                    new LongNoteKind(hold.Type == NoteType.Roll, 1f));
            }
        }

        private void DrawNotes(
            VeldridRenderer renderer,
            VsrgPlayfieldLayout layout,
            VsrgPreparedNotes notes,
            IVsrgJudgeSession? session,
            ManiaNoteColours colouring,
            long[] consumedTicks,
            Dictionary<int, VsrgHoldOverride>? holdOverrides,
            HashSet<int>? hiddenNotes,
            long renderTicks,
            long clockTicks,
            double rate,
            in VsrgResolvedSkinStyle style,
            in HoldLooks looks)
        {
            float noteH = layout.NoteHeight;
            bool shaped = VsrgNoteShapes.IsShape(style.NoteShape);
            bool lightTakenAgain = looks.LightsTakenAgain;
            double currentVisualSeconds = notes.VisualSecondsAt(renderTicks);

            // Shapes overlap in a fast lane, so the note that arrives first is drawn last, on top, and every long note's
            // body lies under every head, tap and mine. Bars keep chart order.
            shapedHeads.Clear();
            ReadOnlySpan<VsrgPreparedNote> all = notes.Notes;
            for (int i = 0; i < all.Length; i++)
            {
                ref readonly VsrgPreparedNote note = ref all[shaped ? all.Length - 1 - i : i];
                if (!notes.TryPlace(
                        in note, layout, currentVisualSeconds, renderTicks, rate, session, consumedTicks,
                        holdOverrides, hiddenNotes, lightTakenAgain, out VsrgNotePlacement placement))
                    continue;

                // Drawn before the receptors.
                if (placement.Hold.IsDimmed && note.StartTicks <= renderTicks + DroppedBeforeStartTicks)
                    continue;

                VsrgColumnRect col = layout.GetColumnByLogicalIndex(note.Column);
                Colour4 baseColor = ResolveNoteColor(col, style, note.Index, colouring);

                float shapeSize = shaped ? ShapeSize(style.NoteShape, col, layout, style) : 0f;
                VsrgNoteForm form = layout.FormOf(col);

                LongNoteKind kind = default;
                if (note.Type == NoteType.Roll)
                {
                    // Only a live roll rests at the receptor in its own color.
                    bool alive = placement.Hold.IsClampedToReceptor && !placement.Hold.IsDimmed && session != null;
                    kind = new LongNoteKind(true, alive ? (float)session!.RollLifeLeft(note.Index, clockTicks) : 1f);
                }

                if (shaped)
                {
                    if (note.Type.HasLength())
                        DrawShapedLongNote(renderer, col, placement.Hold, baseColor, noteH, shapeSize, form, layout.Upscroll, style, looks.LetGo, kind, body: true, head: false);
                    shapedHeads.Add(new ShapedHead(note.Type, col, placement, baseColor, shapeSize, form, kind));
                }
                else if (note.Type.HasLength())
                    DrawLongNote(renderer, col, placement.Hold, baseColor, noteH, shapeSize, form, layout.Upscroll, style, looks.LetGo, kind);
                else if (note.Type == NoteType.Mine)
                    DrawMine(renderer, col, placement.NoteY, noteH, shapeSize, style.MineColor);
                else
                    DrawTapNote(renderer, col, placement.NoteY, noteH, shapeSize, form, baseColor);
            }

            foreach (ShapedHead note in shapedHeads)
            {
                if (note.Type.HasLength())
                    DrawShapedLongNote(renderer, note.Column, note.Placement.Hold, note.Colour, noteH, note.Size, note.Form, layout.Upscroll, style, looks.LetGo, note.Long, body: false, head: true);
                else if (note.Type == NoteType.Mine)
                    DrawMine(renderer, note.Column, note.Placement.NoteY, noteH, note.Size, style.MineColor);
                else
                    DrawTapNote(renderer, note.Column, note.Placement.NoteY, noteH, note.Size, note.Form, note.Colour);
            }
        }

        // A shape size of 0 draws a bar.
        // share darkens the whole note, its rim and highlight too.
        private void DrawTapNote(
            VeldridRenderer renderer, VsrgColumnRect col, float centerY, float noteHeight, float shapeSize, VsrgNoteForm form,
            Colour4 color, float share = 1f)
        {
            if (shapeSize > 0f)
            {
                var centre = new Vector2(col.CenterX, centerY);
                VsrgNoteShapes.Note(renderer, form, centre, shapeSize, color, Alpha);
                // The shader's rim is always white, so a shaped note is darkened by black laid over it.
                if (share < 1f)
                    VsrgNoteShapes.Cover(renderer, form, centre, shapeSize, Colour4.Black.MultiplyAlpha((1f - share) * Alpha));
                return;
            }

            float padX = 3f;
            float w = MathF.Max(6f, col.Width - padX * 2f);
            float y = centerY - noteHeight * 0.5f;
            Quad noteQuad = Quad.FromRectangle(col.X + padX, y, w, noteHeight);
            renderer.DrawRoundedRectangle(noteQuad, Darkened(color, share).MultiplyAlpha(Alpha), cornerRadius: 5f);

            // Crisp top specular highlight band for readability at high scroll speeds
            float coreH = MathF.Max(3f, noteHeight * 0.24f);
            Quad coreQuad = Quad.FromRectangle(col.X + padX + 4f, y + 3f, MathF.Max(2f, w - 8f), coreH);
            Colour4 white = Darkened(Colour4.White, share);
            renderer.DrawRoundedRectangle(coreQuad, white.MultiplyAlpha(0.42f * Alpha), cornerRadius: 2f);
            renderer.DrawRoundedBorder(noteQuad, white.MultiplyAlpha(0.32f * Alpha), cornerRadius: 5f, thickness: 1.2f);
        }

        private void DrawLongNote(
            VeldridRenderer renderer,
            VsrgColumnRect col,
            in VsrgHoldBodyGeometry geom,
            Colour4 baseColor,
            float noteHeight,
            float shapeSize,
            VsrgNoteForm form,
            bool upscroll,
            in VsrgResolvedSkinStyle style,
            in VsrgLetGoColours dimmed,
            LongNoteKind kind)
        {
            if (shapeSize > 0f)
            {
                DrawShapedLongNote(renderer, col, geom, baseColor, noteHeight, shapeSize, form, upscroll, style, dimmed, kind, body: true, head: true);
                return;
            }

            float bodyInset = col.Width * 0.14f;
            float bodyX = col.X + bodyInset;
            float bodyW = MathF.Max(6f, col.Width - bodyInset * 2f);
            Colour4 bodySource = style.HoldBodyColor ?? baseColor;
            Colour4 tailSource = style.HoldTailColor ?? bodySource;
            float share = ColourShare(kind);

            Colour4 bodyFill;
            Colour4 bodyEdge;
            if (geom.IsDimmed)
            {
                bodyFill = dimmed.Body.MultiplyAlpha(Alpha);
                bodyEdge = dimmed.Edge.MultiplyAlpha(Alpha);
            }
            else
            {
                bodyFill = Darkened(bodySource, share).MultiplyAlpha((geom.IsClampedToReceptor ? 0.80f : 0.66f) * Alpha);
                bodyEdge = Darkened(BlendTowardWhite(bodySource, 0.40f), share).MultiplyAlpha(0.82f * Alpha);
            }

            if (geom.DrawBody && geom.BodyHeight > 0.5f)
            {
                Quad bodyQuad = Quad.FromRectangle(bodyX, geom.BodyTopY, bodyW, geom.BodyHeight);
                renderer.DrawQuad(bodyQuad, bodyFill);

                const float edgeW = 2.2f;
                renderer.DrawQuad(Quad.FromRectangle(bodyX, geom.BodyTopY, edgeW, geom.BodyHeight), bodyEdge);
                renderer.DrawQuad(Quad.FromRectangle(bodyX + bodyW - edgeW, geom.BodyTopY, edgeW, geom.BodyHeight), bodyEdge);
                if (kind.Roll)
                    DrawRollRungs(renderer, col.CenterX, bodyW, geom, noteHeight, style);
            }

            if (geom.DrawTail)
            {
                float capH = MathF.Max(8f, noteHeight * 0.48f);
                Quad tailQuad = Quad.FromRectangle(bodyX - 1f, geom.TailY - capH * 0.5f, bodyW + 2f, capH);
                Colour4 tailColor = geom.IsDimmed
                    ? dimmed.BarEnd.MultiplyAlpha(Alpha)
                    : Darkened(tailSource, share).MultiplyAlpha(0.92f * Alpha);
                renderer.DrawRoundedRectangle(tailQuad, tailColor, cornerRadius: 4f);
                renderer.DrawRoundedBorder(tailQuad, bodyEdge, cornerRadius: 4f, thickness: 1.4f);
            }

            if (geom.DrawHead)
            {
                Colour4 headColor = geom.IsClampedToReceptor ? BlendTowardWhite(baseColor, 0.25f) : baseColor;
                DrawTapNote(renderer, col, geom.HeadY, noteHeight, 0f, form, headColor, share);
                if (kind.Roll)
                    DrawRollMark(renderer, col.CenterX, geom.HeadY, col.Width * 0.5f, MathF.Max(3f, noteHeight * 0.2f), style);
            }
        }

        // What a note keeps of its colours: all of them, and a live roll less as its life runs out, down to the darkest
        // share. Head, body and tail are darkened alike, rim and highlight included, and keep their opacity.
        private static float ColourShare(LongNoteKind kind) =>
            kind.Roll ? RollDarkestShare + (1f - RollDarkestShare) * Math.Clamp(kind.Life, 0f, 1f) : 1f;

        private static Colour4 Darkened(Colour4 colour, float share) =>
            new(colour.R * share, colour.G * share, colour.B * share, colour.A);

        // What cuts a roll: the lane's own dark, so that the body shows as rungs and the head as split.
        private Colour4 RollGap(in VsrgResolvedSkinStyle style) =>
            new(style.LaneBackground.R, style.LaneBackground.G, style.LaneBackground.B, 0.92f * Alpha);

        private void DrawRollMark(
            VeldridRenderer renderer, float centreX, float centreY, float width, float height, in VsrgResolvedSkinStyle style) =>
            renderer.DrawQuad(Quad.FromRectangle(centreX - width * 0.5f, centreY - height * 0.5f, width, height), RollGap(style));

        // Gaps across a roll's body, which tell it from a long note long before it arrives. They are counted from the tail, so
        // they travel with the note also while its head rests at the receptor.
        private void DrawRollRungs(
            VeldridRenderer renderer,
            float centreX,
            float width,
            in VsrgHoldBodyGeometry geom,
            float noteHeight,
            in VsrgResolvedSkinStyle style)
        {
            // A scroll speed can put an end infinitely far away, and nothing can be counted from there.
            if (!float.IsFinite(geom.HeadY) || !float.IsFinite(geom.TailY)) return;

            float spacing = MathF.Max(14f, noteHeight * 0.8f);
            float gap = spacing * 0.4f;
            float towardHead = geom.HeadY >= geom.TailY ? 1f : -1f;

            // A very long roll reaches far past the screen: only the gaps on it are drawn. They are placed in double and
            // counted, because far from zero a float cannot tell one gap from the next.
            double tail = geom.TailY;
            double onScreenA = (-gap - tail) * towardHead;
            double onScreenB = (renderer.ViewportHeight + gap - tail) * towardHead;
            double from = Math.Max(spacing * 0.75f, Math.Min(onScreenA, onScreenB));
            double to = Math.Min(Math.Abs(geom.HeadY - tail) - gap, Math.Max(onScreenA, onScreenB));
            double first = Math.Ceiling(from / spacing - 0.75);
            int most = (int)(renderer.ViewportHeight / spacing) + 3;

            Colour4 colour = RollGap(style);
            for (int i = 0; i < most; i++)
            {
                double at = (first + i + 0.75) * spacing;
                if (at > to) break;
                float y = (float)(tail + towardHead * at);
                renderer.DrawQuad(Quad.FromRectangle(centreX - width * 0.5f, y - gap * 0.5f, width, gap), colour);
            }
        }

        // A long note of a shaped skin: a quieter body than its head, with the head over it. Either can be drawn alone.
        private void DrawShapedLongNote(
            VeldridRenderer renderer,
            VsrgColumnRect col,
            in VsrgHoldBodyGeometry geom,
            Colour4 baseColor,
            float noteHeight,
            float shapeSize,
            VsrgNoteForm form,
            bool upscroll,
            in VsrgResolvedSkinStyle style,
            in VsrgLetGoColours dimmed,
            LongNoteKind kind,
            bool body,
            bool head)
        {
            float width = VsrgNoteShapes.BodyWidth(shapeSize);
            Colour4 bodySource = style.HoldBodyColor ?? baseColor;
            Colour4 tailSource = style.HoldTailColor ?? bodySource;
            float share = ColourShare(kind);

            if (body && (geom.DrawBody || geom.DrawTail))
            {
                Colour4 fill, edge, end;
                if (geom.IsDimmed)
                {
                    fill = dimmed.Body.MultiplyAlpha(Alpha);
                    edge = dimmed.Edge.MultiplyAlpha(Alpha);
                    end = fill;
                }
                else
                {
                    float strength = geom.IsClampedToReceptor ? 0.62f : 0.46f;
                    fill = Quiet(bodySource, strength * share);
                    edge = Quiet(bodySource, 0.85f * share);
                    end = Quiet(tailSource, strength * share);
                }

                float away = upscroll ? 1f : -1f;
                // A tail that is not to be drawn has its end past the receptor already.
                float tailY = geom.DrawTail ? geom.TailY : geom.HeadY;
                VsrgNoteShapes.LongNoteBody(renderer, form, col.CenterX, geom.HeadY, tailY, away, width, fill, edge, end);
                if (kind.Roll && geom.DrawBody)
                    DrawRollRungs(renderer, col.CenterX, width, geom, noteHeight, style);
            }

            if (head && geom.DrawHead)
            {
                Colour4 headColor = geom.IsClampedToReceptor ? BlendTowardWhite(baseColor, 0.25f) : baseColor;
                DrawTapNote(renderer, col, geom.HeadY, noteHeight, shapeSize, form, headColor, share);
                if (kind.Roll)
                    DrawRollMark(renderer, col.CenterX, geom.HeadY, shapeSize * 0.46f, MathF.Max(3f, shapeSize * 0.13f), style);
            }
        }

        // A colour darkened to this share of its light, opaque as far as the colour itself is.
        private Colour4 Quiet(Colour4 colour, float strength) =>
            new(colour.R * strength, colour.G * strength, colour.B * strength, colour.A * Alpha);

        private void DrawMine(VeldridRenderer renderer, VsrgColumnRect col, float centerY, float noteHeight, float shapeSize, Colour4 mineColor)
        {
            float size = shapeSize > 0f
                ? VsrgNoteShapes.MineSize(shapeSize)
                : MathF.Min(col.Width * 0.68f, noteHeight * 1.45f);
            VsrgNoteShapes.Mine(renderer, new Vector2(col.CenterX, centerY), size, mineColor, Alpha);
        }

        private void DrawCenterFeedback(
            VeldridRenderer renderer,
            VsrgPlayfieldLayout layout,
            SkinData skin,
            VsrgJudgeSummary? summary,
            double renderTimeMs,
            double rate)
        {
            float centerX = layout.PlayfieldX + layout.PlayfieldWidth * 0.5f;
            float feedbackY = layout.ViewportHeight * (layout.Upscroll ? 0.56f : 0.40f);

            if (skinManager.JudgmentPosition.Value == JudgmentPosition.OnEachNote)
                DrawLaneJudgments(renderer, layout, skin, renderTimeMs, rate);
            else
                DrawCentreJudgment(renderer, layout, skin, centerX, feedbackY, renderTimeMs, rate);

            int combo = summary?.Combo ?? scoreProcessor.Combo;
            if (combo > 0)
            {
                NumberText text = ComposeCombo(renderer.FontAtlas, combo);
                float cy = feedbackY + 26f;
                text.Draw(renderer, centerX - text.Width * 0.5f, cy, Colour4.White.MultiplyAlpha(0.92f * Alpha));
            }
        }

        // One word in the middle of the lanes, which each new judgment replaces; a hidden one takes its place too.
        private void DrawCentreJudgment(
            VeldridRenderer renderer,
            VsrgPlayfieldLayout layout,
            SkinData skin,
            float centerX,
            float feedbackY,
            double renderTimeMs,
            double rate)
        {
            if (centerJudgment is not { } shown) return;
            double elapsedRealMs = (renderTimeMs - shown.SpawnTimeMs) / rate;
            if (!(elapsedRealMs >= 0.0 && elapsedRealMs < JudgmentDisplayLifetimeMs)) return;

            float progress = (float)(elapsedRealMs / JudgmentDisplayLifetimeMs);
            float opacity = Math.Clamp(1f - progress * progress, 0f, 1f) * Alpha;
            string label = LabelOf(shown);
            if (label.Length == 0 || opacity <= 0.01f) return;

            float size = JudgmentIndicator.SizeFactor(skinManager.JudgmentSize.Value);
            float popScale = elapsedRealMs < 70.0 ? 1.12f - 0.12f * (float)(elapsedRealMs / 70.0) : 1f;
            var glyph = renderer.FontAtlas.GetPinnedText(label, CentreJudgmentSize * size, true);
            float w = glyph.Width * popScale;
            float h = glyph.Height * popScale;
            // A larger word grows upwards, off the combo under it.
            float grown = size > 1f ? glyph.Height * (1f - 1f / size) * 0.5f : 0f;
            float scale = CanvasScale(layout);
            float x = centerX + skinManager.JudgmentOffsetX.Value * scale;
            float y = feedbackY - grown + skinManager.JudgmentOffsetY.Value * scale;
            renderer.DrawTexturedQuad(
                glyph.Texture,
                Quad.FromRectangle(x - w * 0.5f, y - h * 0.5f, w, h),
                ColourOf(skin, shown, opacity));
        }

        // A popup in each judged lane, on the side of the hit line the notes come from.
        private void DrawLaneJudgments(
            VeldridRenderer renderer,
            VsrgPlayfieldLayout layout,
            SkinData skin,
            double renderTimeMs,
            double rate)
        {
            float size = JudgmentIndicator.SizeFactor(skinManager.JudgmentSize.Value);
            float points = JudgmentIndicator.PopupFontSize(skinManager.JudgmentSize.Value);
            var cols = layout.VisualColumns;
            for (int v = 0; v < cols.Count; v++)
            {
                VsrgColumnRect col = cols[v];
                if (drawLaneJudgments[col.LogicalColumn] is not { } shown) continue;
                double elapsedRealMs = (renderTimeMs - shown.SpawnTimeMs) / rate;
                if (!(elapsedRealMs >= 0.0 && elapsedRealMs < LanePopupLifetimeMs)) continue;

                float progress = (float)(elapsedRealMs / LanePopupLifetimeMs);
                float opacity = (1f - progress * progress) * Alpha;
                string label = LabelOf(shown);
                if (label.Length == 0 || opacity <= 0.01f) continue;

                var glyph = renderer.FontAtlas.GetPinnedText(label, points, true);
                // At 100% no wider than its lane, so that the words of a chord stay apart; a larger Judgment size may reach past it.
                float fit = MathF.Min(1f, col.Width * MathF.Max(1f, size) / Math.Max(1f, glyph.Width));
                float w = glyph.Width * fit;
                float h = glyph.Height * fit;
                float away = layout.NoteExtent * 0.5f + h * 0.5f + LanePopupGap * size + progress * LanePopupRise;
                float y = layout.Upscroll ? layout.ReceptorY + away : layout.ReceptorY - away;
                renderer.DrawTexturedQuad(
                    glyph.Texture,
                    Quad.FromRectangle(col.CenterX - w * 0.5f, y - h * 0.5f, w, h),
                    ColourOf(skin, shown, opacity));
            }
        }

        // What the judgment says; empty where the settings hide it. A mine hit is always said.
        private string LabelOf(ShownJudgment shown)
        {
            if (shown.IsMineHit) return Texts.Play.MinePopup();
            return JudgmentIndicator.IsHiddenBySettings(
                shown.Result, skinManager.ShowMarvelousJudgments.Value, skinManager.HidePerfectJudgments.Value)
                ? ""
                : JudgmentIndicator.Text(shown.Result);
        }

        private Colour4 ColourOf(SkinData skin, ShownJudgment shown, float opacity) => shown.IsMineHit
            ? new Colour4(1.0f, 0.24f, 0.28f, opacity)
            : ShownJudgmentColour(skin, shown.Result).MultiplyAlpha(opacity);

        /// <summary>
        /// <see cref="ScoreHUDDrawable.PrepareNumbers"/> for every number of a Mania play, the centre combo's digits included.
        /// </summary>
        public static void PrepareNumbers(IGlyphSource glyphs)
        {
            ScoreHUDDrawable.PrepareNumbers(glyphs);
            NumberText.Prepare(glyphs, CentreComboSize, true, "1");
        }

        /// <summary>
        /// The centre combo readout for <paramref name="combo"/>, laid out again only when the value or
        /// <paramref name="glyphs"/> differs from the last call's. Draw thread only.
        /// </summary>
        public NumberText ComposeCombo(IGlyphSource glyphs, int combo)
        {
            ArgumentNullException.ThrowIfNull(glyphs);
            if (combo != comboShown || !ReferenceEquals(glyphs, comboGlyphs))
            {
                Span<char> digits = stackalloc char[11];
                combo.TryFormat(digits, out int length);
                comboText.Set(glyphs, digits[..length]);
                comboShown = combo;
                comboGlyphs = glyphs;
            }
            return comboText;
        }

        // Parsing a hex colour allocates, so a judgment's colour is parsed again only when the skin's text for it
        // is another string, which covers a skin edited while the judgment shows.
        private Colour4 ShownJudgmentColour(SkinData skin, HitResult result)
        {
            string? hex = JudgmentHex(skin, result);
            if (hex == null)
                return Colour4.White;

            int at = (int)result;
            if (!ReferenceEquals(hex, judgmentColourHex[at]))
            {
                judgmentColourShown[at] = Colour4.FromHex(hex);
                judgmentColourHex[at] = hex;
            }
            return judgmentColourShown[at];
        }

        private static Colour4 ResolveNoteColor(
            VsrgColumnRect col,
            in VsrgResolvedSkinStyle style,
            int noteIndex,
            ManiaNoteColours colouring)
        {
            if (!col.IsScratch && colouring.Of(noteIndex) is Colour4 beat)
                return beat;

            return ColumnAccentColor(col, style);
        }

        private static readonly Colour4 BeatReceptorColour = Colour4.FromHex(DefaultColours.BeatReceptor);

        // By beat a lane has no color of its own to show, so its receptor is gray. A scratch lane keeps its color.
        private static Colour4 ReceptorAccent(VsrgColumnRect col, in VsrgResolvedSkinStyle style, bool byBeat) =>
            byBeat && !col.IsScratch ? BeatReceptorColour : ColumnAccentColor(col, style);

        private static Colour4 ColumnAccentColor(VsrgColumnRect col, in VsrgResolvedSkinStyle style)
        {
            if ((uint)col.LogicalColumn < (uint)style.ColumnColors.Count)
                return style.ColumnColors[col.LogicalColumn];
            return col.IsScratch ? style.ScratchColor : Colour4.FromHex(VsrgSkinData.DefaultOuterLaneHex);
        }

        private static Colour4 BlendTowardWhite(Colour4 c, float amount)
        {
            float t = Math.Clamp(amount, 0f, 1f);
            return new Colour4(
                c.R + (1f - c.R) * t,
                c.G + (1f - c.G) * t,
                c.B + (1f - c.B) * t,
                c.A);
        }

        private static Colour4 JudgmentColour(SkinData skin, HitResult result) =>
            JudgmentHex(skin, result) is { } hex ? Colour4.FromHex(hex) : Colour4.White;

        private static string? JudgmentHex(SkinData skin, HitResult result) => result switch
        {
            HitResult.Marvelous => skin.Colors.JudgmentMarvelousHex,
            HitResult.Perfect => skin.Colors.Judgment300Hex,
            HitResult.Great => skin.Colors.Judgment200Hex,
            HitResult.Good => skin.Colors.Judgment100Hex,
            HitResult.Bad => skin.Colors.Judgment50Hex,
            HitResult.Miss => skin.Colors.JudgmentMissHex,
            _ => null
        };
    }
}
