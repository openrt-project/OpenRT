using System;
using System.Collections.Generic;
using OpenRT.Graphics;
using OpenRT.UI.Preview;
using static OpenRT.UI.Kit.KitControls;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// Turns what each screen drew (the hit rectangles of its frame) into the controls the focus ring and the hover wash
    /// mark, with the corner radius and keycap lip each control is drawn with.
    /// </summary>
    internal static class FocusTargets
    {
        /// <summary>The corner radius of a setting's, a mod's or an editor row's wash.</summary>
        private const float RowRadius = 10f;
        private const float RowWashInset = 3f;
        private const float ToggleRadius = 14f;
        private const float SliderRadius = 12f;

        // How far the song list's clip reaches past its area: the sides leave room for the ring, the ends match the list's own.
        private const float ListClipSide = 12f;
        private const float ListClipEnd = 4f;

        /// <summary>The ring key of the song select's search box.</summary>
        internal const string Search = "search";

        /// <summary>The ring key of the song select's speed control chip.</summary>
        internal const string Speed = "speed";

        /// <summary>The ring key of the song select's Mods button.</summary>
        internal const string Mods = "mods";

        /// <summary>The ring key of the song select's Settings button.</summary>
        internal const string Settings = "settings";

        /// <summary>The ring key of the song select's list: the selected row.</summary>
        internal const string List = "list";

        /// <summary>The ring key of the "Scores" chosen-speed scope segment.</summary>
        internal const string ScoreScopeSpeed = "score-scope:speed";

        /// <summary>The ring key of the "Scores" all-speeds scope segment.</summary>
        internal const string ScoreScopeAll = "score-scope:all";

        /// <summary>The ring key of the empty-state "Show all speeds" button.</summary>
        internal const string ScoreShowAllSpeeds = "score-scope:show-all";

        /// <summary>The ring key of the "Your best" Played mode segment.</summary>
        internal const string ScoreModePlayed = "score-mode:played";

        /// <summary>The ring key of the "Your best" R7 mode segment.</summary>
        internal const string ScoreModeR7 = "score-mode:r7";

        /// <summary>The ring key of the "Your best" selected score row when tracked as a single stop.</summary>
        internal const string Scores = "scores";

        /// <summary>The ring key of the Song Select per-difficulty local offset stepper tile.</summary>
        internal const string LocalOffset = "local-offset";

        /// <summary>The ring key of a menu rail entry, by its position in the rail.</summary>
        internal static string Rail(int index) => $"rail:{index}";

        /// <summary>The ring key of a song select difficulty button, by its position in the set.</summary>
        internal static string Pill(int index) => $"pill:{index}";

        /// <summary>The ring key of a score row in "Your best", by its score index.</summary>
        internal static string Score(int index) => $"score:{index}";

        /// <summary>
        /// Song select: the search box, the Mods and Settings buttons, the difficulty buttons, the score mode segments,
        /// the score rows, and the chart rows on screen. Every row, segment and button is a hover control.
        /// </summary>
        internal static LookTargets SongSelect(UiPainter p, IReadOnlyList<SongSelectHit> hits, int selectedRow, int activePill, int selectedScore = -1)
        {
            float radius = p.Skin.Shape.Radius;
            var targets = new LookTargets();
            // The list draws its rows a little beyond its area (see the song select), and the ring reaches farther than a row.
            RectangleF? listClip = null;
            RectangleF? scoresClip = null;
            foreach (var hit in hits)
            {
                if (hit.Action == SongSelectHit.ListAction)
                    listClip = new RectangleF(hit.Rect.X - ListClipSide, hit.Rect.Y - ListClipEnd, hit.Rect.Width + ListClipSide * 2f, hit.Rect.Height + ListClipEnd * 2f);
                else if (hit.Action == SongSelectHit.ScoresAreaAction)
                    scoresClip = hit.Rect;
            }
            foreach (var hit in hits)
            {
                switch (hit.Action)
                {
                    case SongSelectHit.SearchAction:
                        targets.AddFocus(Search, new FocusTarget(hit.Rect, radius, p.PanelDepth(true)));
                        break;
                    case SongSelectHit.ModsAction:
                        var mods = new FocusTarget(hit.Rect, radius, p.PanelDepth(true));
                        targets.AddFocus(Mods, mods);
                        targets.AddHover(mods);
                        break;
                    case SongSelectHit.SettingsAction:
                        var settings = new FocusTarget(hit.Rect, radius, p.PanelDepth(true));
                        targets.AddFocus(Settings, settings);
                        targets.AddHover(settings);
                        break;
                    case SongSelectHit.PillAction:
                        // A difficulty button is a raised panel, lower while it is the one in use.
                        var pill = new FocusTarget(hit.Rect, radius, p.PanelDepth(hit.Index == activePill));
                        targets.AddFocus(Pill(hit.Index), pill);
                        targets.AddHover(pill);
                        break;
                    case SongSelectHit.RowAction:
                        var row = new FocusTarget(hit.Rect, radius, p.PanelDepth(hit.Index == selectedRow), listClip);
                        if (hit.Index == selectedRow) targets.AddFocus(List, row);
                        targets.AddHover(row);
                        break;
                    case SongSelectHit.ScoreScopeSpeedAction:
                        Segment(p, targets, ScoreScopeSpeed, hit.Rect);
                        break;
                    case SongSelectHit.ScoreScopeAllAction:
                        Segment(p, targets, ScoreScopeAll, hit.Rect);
                        break;
                    case SongSelectHit.ScoreShowAllSpeedsAction:
                        Button(p, targets, ScoreShowAllSpeeds, hit.Rect);
                        break;
                    case SongSelectHit.ScoreModePlayedAction:
                        Segment(p, targets, ScoreModePlayed, hit.Rect);
                        break;
                    case SongSelectHit.ScoreModeR7Action:
                        Segment(p, targets, ScoreModeR7, hit.Rect);
                        break;
                    case SongSelectHit.OffsetAreaAction:
                        targets.AddFocus(LocalOffset, new FocusTarget(hit.Rect, radius, p.PanelDepth()));
                        break;
                    case SongSelectHit.OffsetDecreaseAction:
                    case SongSelectHit.OffsetResetAction:
                    case SongSelectHit.OffsetIncreaseAction:
                        targets.AddHover(new FocusTarget(hit.Rect, radius, p.PanelDepth(true)));
                        break;
                    case SongSelectHit.ScoreAction:
                        var scoreRect = new RectangleF(hit.Rect.X, hit.Rect.Y + RowWashInset, hit.Rect.Width, Math.Max(0f, hit.Rect.Height - RowWashInset * 2f));
                        if (scoreRect.Height > 0f)
                        {
                            var scoreRow = new FocusTarget(scoreRect, Math.Min(RowRadius, radius), 0f, scoresClip);
                            targets.AddFocus(Score(hit.Index), scoreRow);
                            if (hit.Index == selectedScore) targets.AddFocus(Scores, scoreRow);
                            targets.AddHover(scoreRow);
                        }
                        break;
                }
            }
            return targets;
        }

        /// <summary>
        /// The rows of a settings list (the settings screen and the skin editor): the ring marks a row's control, or the row
        /// when it has none that can be pressed (a disabled row), under the row's label; every row is a hover control.
        /// <paramref name="labelOf"/> names the row at an item index; <paramref name="listArea"/> is where the list shows its rows.
        /// </summary>
        internal static void Rows(UiPainter p, LookTargets targets, IEnumerable<RowHit> hits, Func<int, string?> labelOf, RectangleF listArea)
        {
            float radius = p.Skin.Shape.Radius;
            var rowRects = new Dictionary<int, FocusTarget>();
            var controls = new Dictionary<int, (HitPart Part, RectangleF Rect)>();
            var scaleFields = new Dictionary<int, RectangleF>();
            foreach (var hit in hits)
            {
                switch (hit.Part)
                {
                    case HitPart.Row:
                        var rect = hit.Rect;
                        var row = new FocusTarget(new RectangleF(rect.X, rect.Y + RowWashInset, rect.Width, Math.Max(0f, rect.Height - RowWashInset * 2f)), RowRadius, 0f, listArea);
                        rowRects[hit.Index] = row;
                        targets.AddHover(row);
                        break;
                    case HitPart.Toggle or HitPart.Slider or HitPart.Field or HitPart.Dropdown or HitPart.Button or HitPart.Colour or HitPart.Swatch or HitPart.TextField:
                        // The first control of a row stands for it; the rest of a swatch strip, or a slider's number field and the other sliders of its row, join it.
                        if (!controls.TryGetValue(hit.Index, out var first)) controls[hit.Index] = (hit.Part, hit.Rect);
                        else if (first.Part == hit.Part && hit.Part is HitPart.Swatch or HitPart.Slider
                                 || first.Part == HitPart.Slider && hit.Part == HitPart.Field)
                            controls[hit.Index] = (first.Part, Union(first.Rect, hit.Rect));
                        // A number field beside a dropdown (a file row's scale) is a control of its own, which Tab reaches.
                        else if (first.Part == HitPart.Dropdown && hit.Part == HitPart.Field)
                            scaleFields[hit.Index] = hit.Rect;
                        break;
                }
            }

            foreach (var (index, row) in rowRects)
            {
                if (labelOf(index) is not { } label) continue;
                if (!controls.TryGetValue(index, out var control))
                {
                    targets.AddFocus(label, row);
                    continue;
                }
                targets.AddFocus(label, control.Part switch
                {
                    HitPart.Toggle => new FocusTarget(control.Rect, ToggleRadius, 0f, listArea),
                    HitPart.Slider => new FocusTarget(control.Rect, SliderRadius, 0f, listArea),
                    HitPart.Dropdown or HitPart.Button or HitPart.TextField => new FocusTarget(control.Rect, radius, p.PanelDepth(true), listArea),
                    HitPart.Colour => new FocusTarget(control.Rect, radius, 0f, listArea),
                    _ => new FocusTarget(control.Rect, RowRadius, 0f, listArea)
                });
                if (scaleFields.TryGetValue(index, out var field))
                    targets.AddFocus(FieldKey(label), new FocusTarget(field, radius, p.PanelDepth(true), listArea));
            }
        }

        /// <summary>The ring key of the number field beside the control of the row named <paramref name="label"/>.</summary>
        internal static string FieldKey(string label) => label + "#field";

        /// <summary>The cells of the skin editor's hitsound table: no row is drawn around a cell, so each cell is the hover control and the ring's.</summary>
        internal static void Cells(UiPainter p, LookTargets targets, IEnumerable<RowHit> hits, Func<int, string?> labelOf)
        {
            foreach (var hit in hits)
            {
                if (hit.Part != HitPart.Dropdown || labelOf(hit.Index) is not { } label) continue;
                var cell = new FocusTarget(hit.Rect, p.Skin.Shape.Radius, p.PanelDepth(true));
                // A hitsound table is not a scrolling list, so a cell has no clip.
                targets.AddFocus(label, cell);
                targets.AddHover(cell);
            }
        }

        /// <summary>The tabs of a rail, as drawn by <see cref="Rail"/>: the active one is a raised key, so it hangs lower. Each is offered under <c>keyOf(i)</c>.</summary>
        internal static void Tabs(UiPainter p, LookTargets targets, IReadOnlyList<RectangleF> rects, Func<int, string> keyOf, int active)
        {
            for (int i = 0; i < rects.Count; i++)
            {
                var tab = new FocusTarget(rects[i], p.Skin.Shape.Radius, p.PanelDepth(i == active));
                targets.AddFocus(keyOf(i), tab);
                targets.AddHover(tab);
            }
        }

        /// <summary>A raised button, as <see cref="UiPainter.Button"/> draws it; the primary one has the shorter lip.</summary>
        internal static void Button(UiPainter p, LookTargets targets, string key, RectangleF rect, bool primary = false)
        {
            float lip = primary ? (p.Skin.Shape.Style == SurfaceStyle.Keycap ? 4f : 0f) : p.PanelDepth(true);
            var button = new FocusTarget(rect, p.Skin.Shape.Radius, lip);
            targets.AddFocus(key, button);
            targets.AddHover(button);
        }

        /// <summary>A compact flat segment inside a segmented toggle, with no keycap lip.</summary>
        internal static void Segment(UiPainter p, LookTargets targets, string key, RectangleF rect)
        {
            float segRadius = p.Skin.Shape.Style == SurfaceStyle.Hairline ? Math.Min(3f, p.Skin.Shape.Radius) : 7f;
            var segment = new FocusTarget(rect, segRadius);
            targets.AddFocus(key, segment);
            targets.AddHover(segment);
        }

        /// <summary>The mod select: a row for every mod (the ring and the hover), and the Deselect all and Close buttons.</summary>
        internal static LookTargets ModSelect(UiPainter p, IReadOnlyList<RectangleF> rows, Func<int, string> keyOf, string deselectKey, RectangleF deselectAll, string closeKey, RectangleF close)
        {
            var targets = new LookTargets();
            for (int i = 0; i < rows.Count; i++)
            {
                var rect = rows[i];
                var row = new FocusTarget(new RectangleF(rect.X, rect.Y + RowWashInset, rect.Width, rect.Height - RowWashInset * 2f), RowRadius);
                targets.AddFocus(keyOf(i), row);
                targets.AddHover(row);
            }
            Button(p, targets, deselectKey, deselectAll);
            Button(p, targets, closeKey, close, primary: true);
            return targets;
        }

        private static RectangleF Union(RectangleF a, RectangleF b)
        {
            float left = Math.Min(a.X, b.X), top = Math.Min(a.Y, b.Y);
            return new RectangleF(left, top, Math.Max(a.Right, b.Right) - left, Math.Max(a.Bottom, b.Bottom) - top);
        }
    }
}
