using System.Collections.Generic;
using System.Linq;

namespace OpenRT.UI.Kit
{
    /// <summary>A colour pair whose contrast is below the WCAG 2.2 minimum for what it draws.</summary>
    public sealed record ContrastIssue(string Foreground, string Background, double Ratio, double Minimum)
    {
        public override string ToString() => $"{Foreground} on {Background}: {Ratio:0.00}:1, needs {Minimum:0.#}:1";
    }

    /// <summary>
    /// WCAG 2.2 contrast checks of a skin's colours (success criteria 1.4.3 contrast for text and 1.4.11 for UI shapes):
    /// the text colours (text, muted, faint) against every surface they are drawn on need 4.5:1, accent text on the
    /// accent and on each accent preset 4.5:1, and judgement colours, which mark large numbers and shapes, 3:1.
    /// Translucent colours are composited over the surface first. Text drawn over the backdrop sits on map art, so it
    /// cannot be checked from the skin's colours.
    /// </summary>
    public static class UiContrastCheck
    {
        /// <summary>The minimum for body text (WCAG 2.2 level AA).</summary>
        public const double NormalText = 4.5;

        /// <summary>The minimum for large text (24 px, or 18.66 px bold) and for shapes such as judgement marks.</summary>
        public const double LargeTextAndShapes = 3.0;

        /// <summary>The issues of <paramref name="skin"/> in <paramref name="mode"/>; empty when every pair passes.</summary>
        public static List<ContrastIssue> Check(UiSkin skin, ThemeMode mode)
        {
            var c = skin.ModeColours(mode);
            var issues = new List<ContrastIssue>();
            void Pair(string foreground, Colour4Pair pair, double minimum)
            {
                double ratio = UiColourMath.ContrastRatio(pair.Foreground, pair.Background);
                if (ratio < minimum) issues.Add(new ContrastIssue(foreground, pair.BackgroundName, ratio, minimum));
            }

            var surfaces = new[] { ("background", c.Background), ("surface", c.Surface), ("raised", c.Raised) };
            foreach (var (name, colour) in new[] { ("text", c.Text), ("muted", c.Muted), ("faint", c.Faint) })
            {
                foreach (var (surfaceName, surface) in surfaces)
                    Pair(name, new Colour4Pair(colour, surface, surfaceName), NormalText);
            }

            Pair("onAccent", new Colour4Pair(c.OnAccent, c.Accent, "accent"), NormalText);
            foreach (var (preset, accent) in skin.AccentPresets)
                Pair($"text on the '{preset}' accent", new Colour4Pair(UiColourMath.ContrastText(accent), accent, preset), NormalText);

            var j = skin.ModeJudgements(mode);
            foreach (var (name, colour) in new[] { ("marvelous", j.Marvelous), ("perfect", j.Perfect), ("great", j.Great), ("good", j.Good), ("bad", j.Bad), ("miss", j.Miss) })
                Pair($"judgment '{name}'", new Colour4Pair(colour, c.Surface, "surface"), LargeTextAndShapes);

            return issues;
        }

        /// <summary>The issues of <paramref name="skin"/> in both modes, each prefixed with its mode, for reports.</summary>
        public static List<string> Report(UiSkin skin) =>
            new[] { ThemeMode.Light, ThemeMode.Dark }
                .Where(mode => mode == ThemeMode.Light || skin.Dark != null)
                .SelectMany(mode => Check(skin, mode).Select(issue => $"[WARN] ERR_UI_SKIN_CONTRAST: '{skin.Name}' {mode.ToString().ToLowerInvariant()}: {issue}"))
                .ToList();

        private readonly record struct Colour4Pair(OpenRT.Framework.Graphics.Colour4 Foreground, OpenRT.Framework.Graphics.Colour4 Background, string BackgroundName);
    }
}
