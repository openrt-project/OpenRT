using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Screens;

namespace OpenRT.UI.Kit
{
    /// <summary>Where an entry of the menu rail leads.</summary>
    public enum RailDestination
    {
        Play,
        Profile,
        Import,
        Rulesets,
        Skins,
        Settings,
        Music,
        GetMaps
    }

    /// <summary>The screens the menu rail opens, as the game provides them.</summary>
    public interface IMenuRailTargets
    {
        /// <summary>Puts away whatever lies over song select.</summary>
        void ShowSongSelect();

        void ShowProfile();

        void ShowMusic();

        /// <summary>Opens the screen that searches and downloads maps.</summary>
        void ShowGetMaps() { }

        /// <summary>
        /// Opens the settings panel for the rail entry <paramref name="opener"/>, on <paramref name="section"/>, or on the
        /// section it had open when null.
        /// </summary>
        void ShowSettingsPanel(RailDestination opener, SettingsSectionId? section);

        void ShowRulesets();
    }

    /// <summary>An arc of a rail icon, on the icon's 24 by 24 grid; angles as <see cref="UiPainter.Arc"/> takes them.</summary>
    public readonly record struct MenuRailArc(float X, float Y, float Radius, float Start = 0f, float Sweep = 360f);

    /// <summary>A rail icon as strokes on a 24 by 24 grid: connected lines, arcs and filled dots.</summary>
    public sealed record MenuRailGlyph(Vector2[][] Lines, MenuRailArc[] Arcs, Vector2[] Dots);

    /// <summary>One entry of the menu rail: its icon and the screen it opens.</summary>
    /// <param name="AtBottom">Whether the entry sits at the foot of the rail instead of under the logo.</param>
    public sealed record MenuRailEntry(RailDestination Destination, MenuRailGlyph Glyph, Action<IMenuRailTargets> Open, bool AtBottom = false)
    {
        /// <summary>The entry's name, in the words in use.</summary>
        public string Label => Destination switch
        {
            RailDestination.Play => Texts.Sidebar.ChooseSong(),
            RailDestination.Music => Texts.Sidebar.OpenMusic(),
            RailDestination.GetMaps => Texts.Sidebar.OpenMaps(),
            RailDestination.Profile => Texts.Sidebar.OpenProfile(),
            RailDestination.Import => Texts.Sidebar.AddFiles(),
            RailDestination.Rulesets => Texts.Sidebar.OpenRulesets(),
            RailDestination.Skins => Texts.Sidebar.OpenSkins(),
            _ => Texts.Sidebar.OpenSettings()
        };
    }

    /// <summary>
    /// The menu rail at the left of song select: the logo and one button per screen. Its layout depends on nothing but the
    /// setting and the canvas height, so hit testing, the keyboard and the tooltip need no drawn frame.
    /// </summary>
    public static class MenuRail
    {
        public const float Width = 84f;

        private const float LogoHeight = 64f;
        private const float LogoSize = 44f;
        private const float Gap = 8f;
        private const float BelowLogo = 10f + Gap;
        private const float BottomPad = 18f;
        private const float LabelledWidth = 68f, LabelledHeight = 62f;
        private const float BareSize = 52f;
        private const float IconSize = 25f;
        private const float LabelSize = 14f;
        private const float TooltipHeight = 28f;
        private const float TooltipPad = 11f;
        private const float BadgeSize = 22f;

        private static readonly MenuRailEntry[] WithoutMaps = new[]
        {
            new MenuRailEntry(RailDestination.Play, MenuRailGlyphs.Play, t => t.ShowSongSelect()),
            new MenuRailEntry(RailDestination.Music, MenuRailGlyphs.Music, t => t.ShowMusic()),
            new MenuRailEntry(RailDestination.Profile, MenuRailGlyphs.Profile, t => t.ShowProfile()),
            new MenuRailEntry(RailDestination.Import, MenuRailGlyphs.Import, t => t.ShowSettingsPanel(RailDestination.Import, SettingsSectionId.BringOver)),
            new MenuRailEntry(RailDestination.Rulesets, MenuRailGlyphs.Rulesets, t => t.ShowRulesets()),
            new MenuRailEntry(RailDestination.Skins, MenuRailGlyphs.Skins, t => t.ShowSettingsPanel(RailDestination.Skins, SettingsSectionId.Skin)),
            new MenuRailEntry(RailDestination.Settings, MenuRailGlyphs.Settings, t => t.ShowSettingsPanel(RailDestination.Settings, null), AtBottom: true)
        };

        // The same with the entry of the maps after the music, for a game that has a map server.
        private static readonly MenuRailEntry[] WithMaps = WithoutMaps.Take(2)
            .Append(new MenuRailEntry(RailDestination.GetMaps, MenuRailGlyphs.GetMaps, t => t.ShowGetMaps()))
            .Concat(WithoutMaps.Skip(2))
            .ToArray();

        private static volatile bool offersMaps;
        private static volatile string waitingLabel = "";
        private static int waiting;

        /// <summary>The entries from the top down, which is also the order the keyboard walks them in.</summary>
        public static IReadOnlyList<MenuRailEntry> Entries => offersMaps ? WithMaps : WithoutMaps;

        /// <summary>Whether the rail has the entry of the maps, which only a game with a map server has. Set once at its start.</summary>
        public static bool OffersMaps
        {
            get => offersMaps;
            set => offersMaps = value;
        }

        /// <summary>How many downloads are not finished, shown on the entry of the maps (update thread).</summary>
        public static int MapsWaiting
        {
            get => waiting;
            set
            {
                if (value == waiting) return;
                waiting = value;
                // Formatted here, once for each number, so that drawing the rail builds nothing.
                waitingLabel = value > 99 ? "99+" : value > 0 ? value.ToString(CultureInfo.InvariantCulture) : "";
            }
        }

        /// <summary>The position of <paramref name="destination"/> in <see cref="Entries"/>, or -1.</summary>
        public static int IndexOf(RailDestination destination)
        {
            for (int i = 0; i < Entries.Count; i++)
            {
                if (Entries[i].Destination == destination) return i;
            }
            return -1;
        }

        /// <summary>
        /// The entry to highlight: the one whose screen is up. The settings panel counts as Import or Skins only while it was
        /// opened by that entry and still shows its section.
        /// </summary>
        public static RailDestination ActiveFor(bool profileOpen, bool settingsPanelOpen, RailDestination panelOpener, SettingsSectionId? openSection)
        {
            if (profileOpen) return RailDestination.Profile;
            if (!settingsPanelOpen) return RailDestination.Play;
            if (panelOpener == RailDestination.Import && openSection == SettingsSectionId.BringOver) return RailDestination.Import;
            if (panelOpener == RailDestination.Skins && openSection == SettingsSectionId.Skin) return RailDestination.Skins;
            return RailDestination.Settings;
        }

        /// <summary>The button of the entry at <paramref name="index"/> on a canvas <paramref name="height"/> tall.</summary>
        public static RectangleF EntryRect(int index, MenuRailStyle style, float height)
        {
            bool bare = style == MenuRailStyle.IconsOnly;
            float w = bare ? BareSize : LabelledWidth;
            float h = bare ? BareSize : LabelledHeight;
            bool bottom = Entries[index].AtBottom;
            // Entries are counted from the end of the rail they are attached to.
            int before = 0;
            for (int i = bottom ? index + 1 : 0; i < (bottom ? Entries.Count : index); i++)
            {
                if (Entries[i].AtBottom == bottom) before++;
            }
            float y = bottom ? height - BottomPad - h - before * (h + Gap) : LogoHeight + BelowLogo + before * (h + Gap);
            return new RectangleF((Width - w) / 2f, y, w, h);
        }

        /// <summary>The entry at <paramref name="point"/> on the canvas, or -1.</summary>
        public static int IndexAt(Vector2 point, MenuRailStyle style, float height)
        {
            for (int i = 0; i < Entries.Count; i++)
            {
                if (EntryRect(i, style, height).Contains(point)) return i;
            }
            return -1;
        }

        /// <summary>Draws the rail with the entry of <paramref name="active"/> highlighted.</summary>
        public static void Draw(UiPainter p, float height, MenuRailStyle style, RailDestination active)
        {
            var c = p.Skin.Colours;
            var rail = p.ToScreenEdges(new RectangleF(0f, 0f, Width, height));
            p.Fill(rail, c.Surface);
            p.Fill(new RectangleF(Width - 1f, rail.Y, 1f, rail.Height), c.Edge);
            p.Logo(Width / 2f, LogoHeight / 2f, LogoSize);
            p.Fill(new RectangleF(rail.X, LogoHeight - 1f, rail.Width, 1f), c.Edge);

            for (int i = 0; i < Entries.Count; i++)
            {
                var entry = Entries[i];
                var r = EntryRect(i, style, height);
                bool on = entry.Destination == active;
                if (on) p.Panel(r, highlighted: true);
                var colour = on ? p.PanelText(true) : c.Muted;
                float cx = r.X + r.Width / 2f;
                if (style == MenuRailStyle.IconsOnly)
                {
                    DrawGlyph(p, entry.Glyph, cx, r.Y + r.Height / 2f, colour);
                    continue;
                }
                DrawGlyph(p, entry.Glyph, cx, r.Y + 22f, colour);
                p.TextMiddle(entry.Label, cx, r.Y + 47f, LabelSize, colour, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
            }
            DrawWaiting(p, height, style);
        }

        // The number of unfinished downloads, on the corner of the maps' button.
        private static void DrawWaiting(UiPainter p, float height, MenuRailStyle style)
        {
            string label = waitingLabel;
            int index = IndexOf(RailDestination.GetMaps);
            if (index < 0 || label.Length == 0) return;
            var c = p.Skin.Colours;
            var button = EntryRect(index, style, height);
            float width = Math.Max(BadgeSize, p.Measure(label, LabelSize, FontFace.Text, FontWeight.Bold) + 10f);
            var badge = new RectangleF(button.Right + 5f - width, button.Y - 4f, width, BadgeSize);
            p.Fill(new RectangleF(badge.X - 2f, badge.Y - 2f, badge.Width + 4f, badge.Height + 4f), c.Surface, BadgeSize / 2f + 2f);
            p.Fill(badge, c.Text, BadgeSize / 2f);
            p.TextMiddle(label, badge.X + badge.Width / 2f, badge.Y + badge.Height / 2f, LabelSize, c.Surface, FontFace.Text, FontWeight.Bold, TextAlign.Centre);
        }

        /// <summary>The name of the entry at <paramref name="index"/> beside its button, for the rail without labels.</summary>
        public static void DrawTooltip(UiPainter p, int index, float height)
        {
            if (index < 0 || index >= Entries.Count) return;
            var c = p.Skin.Colours;
            var button = EntryRect(index, MenuRailStyle.IconsOnly, height);
            string label = Entries[index].Label;
            float width = p.Measure(label, LabelSize, FontFace.Text, FontWeight.SemiBold) + TooltipPad * 2f;
            var tip = new RectangleF(button.Right + 10f, button.Y + (button.Height - TooltipHeight) / 2f, width, TooltipHeight);
            KitControls.TooltipBox(p, tip);
            p.TextMiddle(label, tip.X + TooltipPad, tip.Y + tip.Height / 2f, LabelSize, c.Surface, FontFace.Text, FontWeight.SemiBold);
        }

        /// <summary>Draws <paramref name="glyph"/> centred on (<paramref name="cx"/>, <paramref name="cy"/>) in a square of <paramref name="size"/>.</summary>
        internal static void DrawGlyph(UiPainter p, MenuRailGlyph glyph, float cx, float cy, Colour4 colour, float size = IconSize)
        {
            float scale = size / 24f;
            float thickness = 2f * scale;
            var origin = new Vector2(cx - 12f * scale, cy - 12f * scale);
            foreach (var line in glyph.Lines)
            {
                for (int i = 1; i < line.Length; i++)
                    p.Capsule(origin + line[i - 1] * scale, origin + line[i] * scale, thickness, colour);
            }
            foreach (var arc in glyph.Arcs)
                p.Arc(origin.X + arc.X * scale, origin.Y + arc.Y * scale, arc.Radius * scale, thickness, arc.Start, arc.Sweep, colour);
            foreach (var dot in glyph.Dots)
                p.Circle(origin.X + dot.X * scale, origin.Y + dot.Y * scale, 1.2f * scale, colour);
        }
    }

    /// <summary>The icons of the menu rail, built once so that drawing them allocates nothing.</summary>
    internal static class MenuRailGlyphs
    {
        private static readonly MenuRailArc[] NoArcs = Array.Empty<MenuRailArc>();
        private static readonly Vector2[] NoDots = Array.Empty<Vector2>();

        // Two lane bars and two receptor strokes.
        public static readonly MenuRailGlyph Play = new(new[]
        {
            Points(3, 5, 7, 5, 7, 19, 3, 19, 3, 5),
            Points(10, 5, 14, 5, 14, 19, 10, 19, 10, 5),
            Points(18, 5, 18, 19),
            Points(21, 9, 21, 15)
        }, NoArcs, NoDots);

        // Two joined notes.
        public static readonly MenuRailGlyph Music = new(new[] { Points(9, 18, 9, 5, 21, 3, 21, 16) },
            new[] { new MenuRailArc(6f, 18f, 3f), new MenuRailArc(18f, 16f, 3f) }, NoDots);

        // A head over shoulders.
        public static readonly MenuRailGlyph Profile = new(Array.Empty<Vector2[]>(), new[]
        {
            new MenuRailArc(12f, 8f, 4f),
            new MenuRailArc(12f, 20f, 7.5f, 270f, 180f)
        }, NoDots);

        // A folder with a plus.
        public static readonly MenuRailGlyph Import = new(new[]
        {
            Points(4, 7, 4.6f, 5.6f, 6, 5, 10, 5, 12, 8, 18, 8, 19.4f, 8.6f, 20, 10, 20, 17, 19.4f, 18.4f, 18, 19, 6, 19, 4.6f, 18.4f, 4, 17, 4, 7),
            Points(12, 11, 12, 16),
            Points(9.5f, 13.5f, 14.5f, 13.5f)
        }, NoArcs, NoDots);

        // Three sliders.
        public static readonly MenuRailGlyph Rulesets = new(new[]
        {
            Points(4, 7, 14, 7), Points(18, 7, 20, 7),
            Points(4, 12, 7, 12), Points(11, 12, 20, 12),
            Points(4, 17, 12, 17), Points(16, 17, 20, 17)
        }, new[] { new MenuRailArc(16f, 7f, 2f), new MenuRailArc(9f, 12f, 2f), new MenuRailArc(14f, 17f, 2f) }, NoDots);

        // An arrow down onto a line.
        public static readonly MenuRailGlyph GetMaps = new(new[]
        {
            Points(12, 4, 12, 15),
            Points(7.5f, 10.5f, 12, 15, 16.5f, 10.5f),
            Points(5, 20, 19, 20)
        }, NoArcs, NoDots);

        // A painter's palette.
        public static readonly MenuRailGlyph Skins = new(new[] { Palette() }, NoArcs,
            new[] { new Vector2(8f, 10f), new Vector2(12f, 7.5f), new Vector2(16f, 10f) });

        // A six-tooth geometric gear: outer body ring with six chunky stub teeth and a center bore.
        public static readonly MenuRailGlyph Settings = new(GearTeeth(), new[]
        {
            new MenuRailArc(12f, 12f, 6.8f),
            new MenuRailArc(12f, 12f, 2.8f)
        }, NoDots);

        /// <summary>A connected line of a glyph, from x and y pairs on the 24 by 24 grid.</summary>
        internal static Vector2[] Points(params float[] coordinates)
        {
            var points = new Vector2[coordinates.Length / 2];
            for (int i = 0; i < points.Length; i++)
                points[i] = new Vector2(coordinates[i * 2], coordinates[i * 2 + 1]);
            return points;
        }

        // Six short chunky stub teeth anchored directly on the r = 6.8 gear ring at 60-degree intervals.
        private static Vector2[][] GearTeeth()
        {
            var center = new Vector2(12f, 12f);
            var teeth = new Vector2[6][];
            for (int i = 0; i < 6; i++)
            {
                float angle = i * MathF.PI / 3f;
                var radial = new Vector2(MathF.Sin(angle), -MathF.Cos(angle));
                var tangent = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                teeth[i] = new[]
                {
                    center + radial * 6.8f - tangent * 1.1f,
                    center + radial * 9.3f - tangent * 0.75f,
                    center + radial * 9.3f + tangent * 0.75f,
                    center + radial * 6.8f + tangent * 1.1f
                };
            }
            return teeth;
        }

        private static Vector2[] Palette()
        {
            var points = new List<Vector2>();
            // The left half of the board, from the top round to the bottom.
            for (int step = 0; step <= 12; step++)
            {
                float angle = step * MathF.PI / 12f;
                points.Add(new Vector2(12f - 9f * MathF.Sin(angle), 12f - 9f * MathF.Cos(angle)));
            }
            Curve(points, new Vector2(13.5f, 21f), new Vector2(14f, 20f), new Vector2(13.6f, 18.9f));
            Curve(points, new Vector2(13.1f, 17.5f), new Vector2(14f, 16f), new Vector2(15.6f, 16f));
            points.Add(new Vector2(18f, 16f));
            for (int step = 1; step <= 6; step++)
            {
                float angle = step * MathF.PI / 12f;
                points.Add(new Vector2(18f + 3f * MathF.Sin(angle), 13f + 3f * MathF.Cos(angle)));
            }
            Curve(points, new Vector2(21f, 7.5f), new Vector2(17f, 3f), new Vector2(12f, 3f));
            return points.ToArray();
        }

        private static void Curve(List<Vector2> points, Vector2 first, Vector2 second, Vector2 end)
        {
            var start = points[^1];
            for (int step = 1; step <= 8; step++)
            {
                float t = step / 8f, u = 1f - t;
                points.Add(start * (u * u * u) + first * (3f * u * u * t) + second * (3f * u * t * t) + end * (t * t * t));
            }
        }
    }
}
