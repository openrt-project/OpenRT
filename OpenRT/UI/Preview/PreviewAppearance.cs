using System;
using System.Linq;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Kit;

namespace OpenRT.UI.Preview
{
    /// <summary>Applies the player's appearance choices to a skin, per song.</summary>
    public static class PreviewTheme
    {
        /// <summary>
        /// A theme function for the preview screens: the skin's song tint if it has one, otherwise the
        /// preferred mode with the preferred accent (or <paramref name="accentOverride"/>, the colour an
        /// <see cref="AccentTransition"/> is currently showing).
        /// </summary>
        public static Func<PreviewChart, UiSkin> For(UiSkin skin, UiPreferences? preferences, Colour4? accentOverride = null)
        {
            return chart =>
            {
                var tinted = skin.ForSong(chart.ArtColour);
                if (preferences == null) return tinted;
                if (accentOverride is { } shown) return tinted.Themed(preferences.Mode, shown);
                var dark = new UiPreferences { Mode = ThemeMode.Dark, Accent = preferences.Accent, Preset = preferences.Preset, Custom = preferences.Custom };
                return tinted.Themed(preferences.Mode, tinted.AccentFor(preferences, chart.VibrantColour), tinted.AccentFor(dark, chart.VibrantColour));
            };
        }
    }

    /// <summary>Mock of the appearance settings: mode, accent source, presets, a colour picker and the song-accent timing.</summary>
    public static class PreviewAppearance
    {
        public static void Draw(VeldridRenderer renderer, UiSkin baseSkin, UiPreferences preferences, PreviewData data, UiImageCache? images, int selected, float width, float height)
        {
            var chart = data.Charts[Math.Clamp(selected, 0, data.Charts.Count - 1)];
            var skin = PreviewTheme.For(baseSkin, preferences)(chart);
            var p = new UiPainter(renderer, skin, images);
            var c = skin.Colours;

            p.Fill(new RectangleF(0, 0, width, height), c.Background);
            p.Backdrop(chart.BackgroundPath, width, height);

            var card = new RectangleF((width - 1240f) / 2f, 70f, 1240f, height - 140f);
            p.Panel(card);
            float pad = 40f;
            float x = card.X + pad;
            float y = card.Y + pad;
            float contentWidth = card.Width - pad * 2;

            p.Text("Appearance", x, y, 34f, c.Text, skin.Type.TitleFace, FontWeight.Bold);
            p.KeyHint(card.Right - pad - 110f, y + 20f, "Esc", "Close");
            y += 76f;

            // Mode, accent source and the settings the skin offers (such as its song rows) as segmented keycaps.
            y = Segmented(p, x, y, "Mode", new[] { "Light", "Dark" }, preferences.Mode == ThemeMode.Light ? 0 : 1);
            y = Segmented(p, x, y, "Accent colour", new[] { "Preset", "Custom", "From the song" }, (int)preferences.Accent);
            foreach (var (key, setting) in baseSkin.Settings)
            {
                var keys = setting.Choices.Keys.ToList();
                string chosen = setting.ChoiceOrDefault(preferences.ChoicesFor(baseSkin.Name).GetValueOrDefault(key));
                y = Segmented(p, x, y, setting.Label, setting.Choices.Values.Select(choice => choice.Label).ToArray(), keys.IndexOf(chosen));
            }

            float columnGap = 48f;
            float columnWidth = (contentWidth - columnGap) / 2f;

            // Left column: presets and the picker.
            float ly = y + 8f;
            p.Label("Presets", x, ly);
            ly += 30f;
            var presets = baseSkin.AccentPresets.ToList();
            float swatch = 64f, swatchGap = 16f;
            for (int i = 0; i < presets.Count; i++)
            {
                int col = i % 4, row = i / 4;
                var r = new RectangleF(x + col * (swatch + swatchGap), ly + row * (swatch + 40f), swatch, swatch);
                bool chosen = presets[i].Value == c.Accent;
                if (skin.Shape.Style == SurfaceStyle.Keycap)
                    p.Fill(new RectangleF(r.X, r.Y + 5f, r.Width, r.Height), UiPainter.Over(new Colour4(0f, 0f, 0f, 0.3f), presets[i].Value), skin.Shape.Radius);
                p.Fill(r, presets[i].Value, skin.Shape.Radius);
                if (chosen) p.Ring(r.X + r.Width / 2f, r.Y + r.Height / 2f, 13f, 3.5f, UiColourMath.ContrastText(presets[i].Value));
                p.Text(presets[i].Key, r.X + r.Width / 2f, r.Bottom + 10f, 14f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
            }
            ly += 2 * (swatch + 40f) + 16f;

            p.Label("Custom", x, ly);
            ly += 30f;
            var (hue, sat, light) = UiColourMath.ToHsl(preferences.Custom);
            var square = new RectangleF(x, ly, columnWidth - 140f, 190f);
            // Saturation runs left to right from white to the pure hue; darkness runs top to bottom.
            p.HorizontalGradient(square, Colour4.White, UiColourMath.FromHsl(hue, 1f, 0.5f), skin.Shape.Radius * 0.6f);
            p.VerticalGradient(square, Colour4.Transparent, Colour4.Black, skin.Shape.Radius * 0.6f);
            float value = light + sat * Math.Min(light, 1f - light);
            float hsvSat = value <= 0f ? 0f : 2f * (1f - light / value);
            var handle = new Vector2(square.X + square.Width * hsvSat, square.Y + square.Height * (1f - value));
            p.Ring(handle.X, handle.Y, 9f, 3f, Colour4.White);
            p.Ring(handle.X, handle.Y, 10.5f, 1.5f, new Colour4(0f, 0f, 0f, 0.35f));

            var hueBar = new RectangleF(x, square.Bottom + 18f, square.Width, 16f);
            string[] hues = { "#FF0000", "#FFFF00", "#00FF00", "#00FFFF", "#0000FF", "#FF00FF", "#FF0000" };
            float segment = hueBar.Width / (hues.Length - 1);
            for (int i = 0; i < hues.Length - 1; i++)
                p.HorizontalGradient(new RectangleF(hueBar.X + i * segment, hueBar.Y, segment + 0.5f, hueBar.Height), Colour4.FromHex(hues[i]), Colour4.FromHex(hues[i + 1]));
            p.Ring(hueBar.X + hueBar.Width * hue / 360f, hueBar.Y + hueBar.Height / 2f, 11f, 3f, Colour4.White);

            var hex = new RectangleF(square.Right + 20f, square.Y, 120f, 48f);
            p.Panel(hex, raised: true);
            p.TextMiddle(Hex(preferences.Custom), hex.X + hex.Width / 2f, hex.Y + hex.Height / 2f - 2f, 16f, c.Text, FontFace.Mono, FontWeight.Medium, TextAlign.Centre);
            var chip = new RectangleF(square.Right + 20f, hex.Bottom + 18f, 120f, 120f);
            p.Fill(chip, preferences.Custom, skin.Shape.Radius);
            p.TextMiddle("Aa", chip.X + chip.Width / 2f, chip.Y + chip.Height / 2f, 34f, UiColourMath.ContrastText(preferences.Custom), FontFace.Display, FontWeight.Bold, TextAlign.Centre);

            // Right column: the song-accent behaviour, with the colours three songs would give.
            float rx = x + columnWidth + columnGap;
            float ry = y + 8f;
            p.Label("From the song: the colour waits, then blends", rx, ry);
            ry += 30f;
            var firsts = data.Charts.GroupBy(ch => (ch.Title, ch.Artist)).Select(g => g.First()).Take(2).ToList();
            foreach (var song in firsts)
            {
                var row = new RectangleF(rx, ry, columnWidth, 64f);
                p.Panel(row);
                p.Image(new RectangleF(row.X + 10f, row.Y + 10f, 78f, 44f), song.BackgroundPath, 6f, song.ArtColour);
                p.Text(p.Fit(song.Title, columnWidth - 250f, 16f, FontFace.Text, FontWeight.SemiBold), row.X + 104f, row.Y + 21f, 16f, c.Text, FontFace.Text, FontWeight.SemiBold);
                var accent = UiColourMath.AsAccent(song.VibrantColour);
                p.Chip(Hex(accent), row.Right - 130f, row.Y + 17f, 30f, UiColourMath.ContrastText(accent), accent, FontWeight.SemiBold, FontFace.Mono);
                ry += 64f + 12f + p.PanelDepth();
            }
            ry += 14f;
            ry = Slider(p, rx, ry, columnWidth, "Wait before changing", $"{preferences.AccentCooldownMs:0} ms", (float)(preferences.AccentCooldownMs / 1000.0));
            ry = Slider(p, rx, ry, columnWidth, "Blend time", $"{preferences.AccentTransitionMs:0} ms", (float)(preferences.AccentTransitionMs / 1500.0));

            // Ratings: the game's own RR and RS unless the official values are switched on (shown off, the default).
            p.Label("Ratings", rx, ry + 4f);
            ry += 34f;
            p.Text("Official star rating & pp", rx, ry, 16f, c.Text, FontFace.Text, FontWeight.Medium);
            p.Switch(new RectangleF(rx + columnWidth - 52f, ry - 2f, 52f, 28f), on: false);
            p.Text("Off: Rhythm Rating (RR) and Rhythm Score (RS).", rx, ry + 28f, 14f, c.Muted);
        }

        private static string Hex(Colour4 colour)
        {
            static int Byte(float v) => (int)Math.Round(Math.Clamp(v, 0f, 1f) * 255f);
            return $"#{Byte(colour.R):X2}{Byte(colour.G):X2}{Byte(colour.B):X2}";
        }

        private static float Segmented(UiPainter p, float x, float y, string label, string[] options, int selected)
        {
            var c = p.Skin.Colours;
            p.Label(label, x, y + 14f);
            float ox = x + 220f;
            float h = 44f;
            for (int i = 0; i < options.Length; i++)
            {
                float w = p.Measure(options[i], 16f, FontFace.Text, FontWeight.SemiBold) + 48f;
                var r = new RectangleF(ox, y, w, h);
                bool active = i == selected;
                p.Panel(r, raised: true, highlighted: active);
                p.TextMiddle(options[i], r.X + w / 2f, r.Y + h / 2f, 16f, active ? p.PanelText(true) : c.Text, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                ox += w + 12f;
            }
            return y + h + 16f + p.PanelDepth(true);
        }

        private static float Slider(UiPainter p, float x, float y, float width, string label, string value, float fraction)
        {
            var c = p.Skin.Colours;
            p.Text(label, x, y, 16f, c.Text, FontFace.Text, FontWeight.Medium);
            p.Text(value, x + width, y, 16f, c.Muted, p.Skin.Type.NumberFace, FontWeight.Medium, TextAlign.Right, true);
            var track = new RectangleF(x, y + 34f, width, 6f);
            p.Bar(track, fraction, c.Accent);
            float hx = track.X + track.Width * Math.Clamp(fraction, 0f, 1f);
            p.Circle(hx, track.Y + 3f, 11f, c.Raised);
            p.Ring(hx, track.Y + 3f, 11f, 3f, c.Accent);
            return y + 70f;
        }
    }
}
