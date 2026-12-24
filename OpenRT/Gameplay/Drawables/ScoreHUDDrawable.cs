using System;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Localization;
using OpenRT.Skinning;

namespace OpenRT.Gameplay.Drawables
{
    public class ScoreHUDDrawable : Drawable
    {
        private readonly ScoreProcessor scoreProcessor;
        private readonly Func<SkinData> colourSkin;
        private volatile VsrgJudgeSummary? vsrgOverride;

        // The last values shown, so a readout is laid out again only when its number changes. A value no score can have makes the
        // first frame lay every readout out.
        private readonly NumberText scoreText = new(28f, true);
        private readonly NumberText accuracyText = new(18f, true);
        private readonly NumberText comboText = new(38f, true);
        private readonly NumberText countsText = new(13f, false);
        private readonly CountLine countLine = new();
        // The words the count line was last built from.
        private TextSet? countWords;
        // The words the combo was last built from; a combo of zero is not drawn, so it keeps its own.
        private TextSet? comboWords;
        // The words the accuracy was last built from.
        private TextSet? accuracyWords;
        private long shownScore = -1;
        private double shownAccuracy = double.NaN;
        private int shownCombo = -1;
        private JudgmentCounts shownCounts = new(-1, -1, -1, -1, -1, -1);

        public string SongTitle { get; set; } = "OpenRT";
        public string DifficultyName { get; set; } = "Normal";
        /// <summary>
        /// Leaves the HUD undrawn, as while the settings are open over a paused play: its corners would lie under them
        /// (draw thread).
        /// </summary>
        public bool Hidden { get; set; }

        /// <summary>Shows the autoplay badge; set when gameplay starts from the autoplay mod.</summary>
        public bool IsAutoplay { get; set; }
        /// <summary>The replay badge drawn below the song header when it has words and <see cref="IsAutoplay"/> is false.</summary>
        public TextBuilt<string>? ReplayBadge { get; set; }

        /// <summary>What <see cref="ReplayBadge"/> says in the words in use.</summary>
        public string? ReplayBadgeText
        {
            get => ReplayBadge?.Value;
            set => ReplayBadge = value;
        }

        /// <summary>The line of judgment counts as last drawn.</summary>
        internal string CountsShown => countsText.Text;

        /// <summary>The accuracy as last drawn.</summary>
        internal string AccuracyShown => accuracyText.Text;

        /// <summary>The combo as last drawn.</summary>
        internal string ComboShown => comboText.Text;

        /// <param name="colourSkin">The skin whose accent the HUD draws with; the current typing skin when null.</param>
        public ScoreHUDDrawable(ScoreProcessor scoreProcessor, SkinManager skinManager, Func<SkinData>? colourSkin = null)
        {
            this.scoreProcessor = scoreProcessor;
            this.colourSkin = colourSkin ?? (() => skinManager.CurrentSkin.Value);
        }

        /// <summary>The accent the HUD draws with now.</summary>
        public Colour4 AccentColour => colourSkin().Colors.Accent;

        /// <summary>
        /// Sets an optional authoritative VSRG summary override for live HUD rendering, or <c>null</c> to read
        /// directly from <see cref="ScoreProcessor"/> (Typing mode).
        /// </summary>
        public void SetVsrgOverride(VsrgJudgeSummary? summary) => vsrgOverride = summary;

        /// <summary>Score value currently displayed by the HUD.</summary>
        public long DisplayedScore => vsrgOverride is { } v ? v.Score : scoreProcessor.Score;

        /// <summary>Accuracy percentage currently displayed by the HUD.</summary>
        public double DisplayedAccuracy => vsrgOverride is { } v ? v.AccuracyPercent : scoreProcessor.Accuracy;

        /// <summary>Combo count currently displayed by the HUD.</summary>
        public int DisplayedCombo => vsrgOverride is { } v ? v.Combo : scoreProcessor.Combo;

        /// <summary>Judgment counts currently displayed by the HUD.</summary>
        public (int Marvelous, int Perfect, int Great, int Good, int Bad, int Miss) DisplayedCounts =>
            vsrgOverride is { } v
                ? (v.Marvelous, v.Perfect, v.Great, v.Good, v.Bad, v.Miss)
                : (scoreProcessor.CountMarvelous, scoreProcessor.CountPerfect, scoreProcessor.CountGreat,
                    scoreProcessor.CountGood, scoreProcessor.CountBad, scoreProcessor.CountMiss);

        public override void Draw(VeldridRenderer renderer)
        {
            if (!IsPresent || Hidden) return;

            var skin = colourSkin();

            // 1. Top Header: Song Title & Difficulty
            var titleGlyph = renderer.FontAtlas.GetOrCreateText(SongTitle, 20f, true);
            var titlePos = new Vector2(30, 56);
            renderer.DrawTexturedQuad(titleGlyph.Texture, Quad.FromRectangle(titlePos.X, titlePos.Y, titleGlyph.Width, titleGlyph.Height), Colour4.White);

            var diffGlyph = renderer.FontAtlas.GetOrCreateText($"[{DifficultyName}]", 15f, false);
            var diffPos = new Vector2(30 + titleGlyph.Width + 10, 59);
            renderer.DrawTexturedQuad(diffGlyph.Texture, Quad.FromRectangle(diffPos.X, diffPos.Y, diffGlyph.Width, diffGlyph.Height), skin.Colors.Accent);

            // Autoplay / Replay Badge
            string? badgeText = IsAutoplay ? Texts.Play.AutomaticPlayBadge()
                : !string.IsNullOrWhiteSpace(ReplayBadgeText) ? ReplayBadgeText
                : null;
            if (badgeText != null)
            {
                var badgeGlyph = renderer.FontAtlas.GetOrCreateText(badgeText, 13f, true);
                var badgePos = new Vector2(30, 88);
                Quad bgBadge = Quad.FromRectangle(badgePos.X - 4, badgePos.Y - 2, badgeGlyph.Width + 8, badgeGlyph.Height + 4);
                renderer.DrawShape(bgBadge, skin.Colors.Accent.MultiplyAlpha(0.35f), 2f);
                renderer.DrawTexturedQuad(badgeGlyph.Texture, Quad.FromRectangle(badgePos.X, badgePos.Y, badgeGlyph.Width, badgeGlyph.Height), Colour4.White);
            }

            // The numbers below change with every judged note, so each is composed from cached digit textures (NumberText) and its
            // string is built only when its value changes: rasterising a new score or count inside the frame costs milliseconds.
            var atlas = renderer.FontAtlas;
            VsrgJudgeSummary? vsrg = vsrgOverride;

            // 2. Top Right: Score & Accuracy
            long score = vsrg is not null ? vsrg.Score : scoreProcessor.Score;
            if (score != shownScore)
            {
                shownScore = score;
                scoreText.Set(atlas, score.ToString("D8"));
            }
            scoreText.Draw(renderer, renderer.ViewportWidth - scoreText.Width - 30, 56, Colour4.White);

            double accuracy = vsrg is not null ? vsrg.AccuracyPercent : scoreProcessor.Accuracy;
            if (accuracy != shownAccuracy || !ReferenceEquals(accuracyWords, TextStore.Current))
            {
                shownAccuracy = accuracy;
                accuracyWords = TextStore.Current;
                accuracyText.Set(atlas, countLine.Accuracy(accuracy));
            }
            accuracyText.Draw(renderer, renderer.ViewportWidth - accuracyText.Width - 30, 90, skin.Colors.Accent);

            // 3. Bottom Left: Combo Display
            int combo = vsrg is not null ? vsrg.Combo : scoreProcessor.Combo;
            if (combo > 0)
            {
                if (combo != shownCombo || !ReferenceEquals(comboWords, TextStore.Current))
                {
                    shownCombo = combo;
                    comboWords = TextStore.Current;
                    comboText.Set(atlas, countLine.Combo(combo));
                }
                comboText.Draw(renderer, 35, renderer.ViewportHeight - 110, skin.Colors.Accent);
            }

            // 4. Judgment Counters (Marv, Perf, Great, Good, Bad, Miss)
            float hudBottomY = renderer.ViewportHeight - 45;
            var counts = vsrg is not null
                ? new JudgmentCounts(vsrg.Marvelous, vsrg.Perfect, vsrg.Great, vsrg.Good, vsrg.Bad, vsrg.Miss)
                : new JudgmentCounts(scoreProcessor.CountMarvelous, scoreProcessor.CountPerfect, scoreProcessor.CountGreat,
                    scoreProcessor.CountGood, scoreProcessor.CountBad, scoreProcessor.CountMiss);
            if (counts != shownCounts || !ReferenceEquals(countWords, TextStore.Current))
            {
                shownCounts = counts;
                countWords = TextStore.Current;
                countsText.Set(atlas, countLine.Of(counts.Marvelous, counts.Perfect, counts.Great, counts.Good, counts.Bad, counts.Miss));
            }
            countsText.Draw(renderer, 35, hudBottomY, new Colour4(0.75f, 0.75f, 0.85f, 0.8f));
        }

        private readonly record struct JudgmentCounts(int Marvelous, int Perfect, int Great, int Good, int Bad, int Miss);
    }
}
