using System;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.UI.Kit;

namespace OpenRT.Gameplay.Drawables
{
    public class ScoreHUDDrawable : Drawable
    {
        private readonly ScoreProcessor scoreProcessor;
        private readonly Func<SkinData> colourSkin;
        private volatile VsrgJudgeSummary? vsrgOverride;

        private const float ScoreSize = 28f;
        private const float SmallScoreSize = 20f;
        private const float AccuracySize = 18f;
        private const float ComboSize = 38f;
        private const float SmallComboSize = 28f;
        private const float CountsSize = 13f;

        private readonly NumberText scoreText = new(ScoreSize, true);
        private readonly NumberText accuracyText = new(AccuracySize, true);
        private readonly NumberText comboText = new(ComboSize, true);
        private readonly NumberText countsText = new(CountsSize, false);
        private readonly CountLine countLine = new();
        // The words the count line was last built from.
        private TextSet? countWords;
        // The words the combo was last built from; a combo of zero is not drawn, so it keeps its own.
        private TextSet? comboWords;
        // The words the accuracy was last built from.
        private TextSet? accuracyWords;
        // The last values shown, so a readout is laid out again only when its number changes. A value no score can have makes the
        // first frame lay every readout out.
        private long shownScore = -1;
        private double shownAccuracy = double.NaN;
        private int shownCombo = -1;
        private JudgmentCounts shownCounts = new(-1, -1, -1, -1, -1, -1);
        private bool shownOfficialRt;

        // Where the lanes leave too little room beside them, the header goes on two lines, the numbers are smaller and the
        // judgment counts take several lines.
        // Below this width beside the lanes, the corner texts move closer to the window's edges.
        private const float TightSides = 220f;
        private const float TightEdge = 14f;
        private const float ClearOfLanes = 8f;
        private const float NarrowestRoom = 60f;
        private const float CountLineHeight = 18f;
        private const float CountGap = 12f;

        private readonly NumberText smallScoreText = new(SmallScoreSize, true);
        private readonly NumberText smallComboText = new(SmallComboSize, true);
        private readonly NumberText[] countItems =
        {
            new(CountsSize, false), new(CountsSize, false), new(CountsSize, false),
            new(CountsSize, false), new(CountsSize, false), new(CountsSize, false)
        };
        // What the six parts were last built from.
        private (JudgmentCounts Counts, TextSet? Words, bool OfficialRt) partsFrom;
        // What the header was last fitted from, and what came of it.
        private (string Title, string Difficulty, string? Badge, float Room) headerFrom;
        private Header header;

        private readonly record struct Header(
            bool Stacked,
            string Title,
            string? TitleRest,
            float TitleSize,
            string Difficulty,
            float DifficultySize,
            string? Badge,
            float BadgeSize);

        /// <summary>
        /// How many pixels of the window are free on each side of the playfield, or null where the corners are free.
        /// The title, the badge and the counts are fitted to it; the score and the combo have one smaller size.
        /// </summary>
        public float? SideRoom { get; set; }

        private bool Tight => SideRoom < TightSides;
        private float LeftEdge => Tight ? TightEdge : 30f;
        private float BottomLeftEdge => Tight ? TightEdge : 35f;
        private float RightEdge => Tight ? TightEdge : 30f;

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

        /// <summary>The first line of the song title as last drawn.</summary>
        internal string TitleShown => header.Title;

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

        /// <summary>
        /// Measures the digits and words of the HUD's numbers at every size it draws them, so that no frame of a play lays one
        /// out. Call it while a play loads, on any thread; after the first time with the same font and words it only looks up.
        /// </summary>
        public static void PrepareNumbers(IGlyphSource glyphs)
        {
            var words = new CountLine();
            NumberText.Prepare(glyphs, ScoreSize, true, "0");
            NumberText.Prepare(glyphs, SmallScoreSize, true, "0");
            NumberText.Prepare(glyphs, AccuracySize, true, words.Accuracy(0.0));
            NumberText.Prepare(glyphs, ComboSize, true, words.Combo(1));
            NumberText.Prepare(glyphs, SmallComboSize, true, words.Combo(1));
            NumberText.Prepare(glyphs, CountsSize, false, words.Of(0, 0, 0, 0, 0, 0));
            NumberText.Prepare(glyphs, CountsSize, false, words.OfOfficial(0, 0, 0, 0));
            for (int tier = 0; tier < 6; tier++)
                NumberText.Prepare(glyphs, CountsSize, false, words.Item(tier, 0));
            for (int tier = 0; tier < 4; tier++)
                NumberText.Prepare(glyphs, CountsSize, false, words.OfficialItem(tier, 0));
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
            // Autoplay / Replay Badge
            string? badgeText = IsAutoplay ? Texts.Play.AutomaticPlayBadge()
                : !string.IsNullOrWhiteSpace(ReplayBadgeText) ? ReplayBadgeText
                : null;
            float room = Room(LeftEdge);
            var from = (SongTitle, DifficultyName, badgeText, room);
            if (from != headerFrom)
            {
                header = Fit(renderer.FontAtlas, badgeText, room);
                headerFrom = from;
            }

            var titleGlyph = renderer.FontAtlas.GetOrCreateText(header.Title, header.TitleSize, true);
            var titlePos = new Vector2(LeftEdge, 56);
            renderer.DrawTexturedQuad(titleGlyph.Texture, Quad.FromRectangle(titlePos.X, titlePos.Y, titleGlyph.Width, titleGlyph.Height), Colour4.White);

            float titleBottom = titlePos.Y + titleGlyph.Height;
            if (header.TitleRest != null)
            {
                var restGlyph = renderer.FontAtlas.GetOrCreateText(header.TitleRest, header.TitleSize, true);
                renderer.DrawTexturedQuad(restGlyph.Texture, Quad.FromRectangle(LeftEdge, titleBottom, restGlyph.Width, restGlyph.Height), Colour4.White);
                titleBottom += restGlyph.Height;
            }

            var diffGlyph = renderer.FontAtlas.GetOrCreateText(header.Difficulty, header.DifficultySize, false);
            var diffPos = header.Stacked
                ? new Vector2(LeftEdge, titleBottom + 2f)
                : new Vector2(LeftEdge + titleGlyph.Width + 10, 59);
            renderer.DrawTexturedQuad(diffGlyph.Texture, Quad.FromRectangle(diffPos.X, diffPos.Y, diffGlyph.Width, diffGlyph.Height), skin.Colors.Accent);

            if (header.Badge != null)
            {
                var badgeGlyph = renderer.FontAtlas.GetOrCreateText(header.Badge, header.BadgeSize, true);
                var badgePos = new Vector2(LeftEdge, header.Stacked ? diffPos.Y + diffGlyph.Height + 6f : 88f);
                Quad bgBadge = Quad.FromRectangle(badgePos.X - 4, badgePos.Y - 2, badgeGlyph.Width + 8, badgeGlyph.Height + 4);
                renderer.DrawShape(bgBadge, skin.Colors.Accent.MultiplyAlpha(0.35f), 2f);
                renderer.DrawTexturedQuad(badgeGlyph.Texture, Quad.FromRectangle(badgePos.X, badgePos.Y, badgeGlyph.Width, badgeGlyph.Height), Colour4.White);
            }

            // The numbers below change with every judged note, so each is composed from cached digit textures (NumberText) and its
            // characters are written into a buffer only when its value changes: rasterising a new score or count inside the frame
            // costs milliseconds, and a string or a layout per hit is garbage the frames after it pay for.
            var atlas = renderer.FontAtlas;
            VsrgJudgeSummary? vsrg = vsrgOverride;

            // 2. Top Right: Score & Accuracy
            long score = vsrg is not null ? vsrg.Score : scoreProcessor.Score;
            if (score != shownScore)
            {
                shownScore = score;
                Span<char> digits = stackalloc char[24];
                score.TryFormat(digits, out int length, "D8");
                scoreText.Set(atlas, digits[..length]);
            }
            NumberText shownScoreText = scoreText;
            if (scoreText.Width > room)
            {
                smallScoreText.Set(atlas, scoreText.Characters);
                shownScoreText = smallScoreText;
            }
            shownScoreText.Draw(renderer, renderer.ViewportWidth - shownScoreText.Width - RightEdge, 56, Colour4.White);

            double accuracy = vsrg is not null ? vsrg.AccuracyPercent : scoreProcessor.Accuracy;
            if (accuracy != shownAccuracy || !ReferenceEquals(accuracyWords, TextStore.Current))
            {
                shownAccuracy = accuracy;
                accuracyWords = TextStore.Current;
                accuracyText.Set(atlas, countLine.Accuracy(accuracy));
            }
            accuracyText.Draw(renderer, renderer.ViewportWidth - accuracyText.Width - RightEdge, 90, skin.Colors.Accent);

            // 3. Judgment Counters (6 tiers normally; 4 Official RT tiers without Marvelous) at the bottom left
            float hudBottomY = renderer.ViewportHeight - 45;
            bool officialRt = vsrg is null && scoreProcessor.ActiveOfficialRtMode;
            var counts = vsrg is not null
                ? new JudgmentCounts(vsrg.Marvelous, vsrg.Perfect, vsrg.Great, vsrg.Good, vsrg.Bad, vsrg.Miss)
                : new JudgmentCounts(scoreProcessor.CountMarvelous, scoreProcessor.CountPerfect, scoreProcessor.CountGreat,
                    scoreProcessor.CountGood, scoreProcessor.CountBad, scoreProcessor.CountMiss);
            if (counts != shownCounts || officialRt != shownOfficialRt || !ReferenceEquals(countWords, TextStore.Current))
            {
                shownCounts = counts;
                shownOfficialRt = officialRt;
                countWords = TextStore.Current;
                countsText.Set(atlas, officialRt
                    ? countLine.OfOfficial(counts.Perfect, counts.Good, counts.Bad, counts.Miss)
                    : countLine.Of(counts.Marvelous, counts.Perfect, counts.Great, counts.Good, counts.Bad, counts.Miss));
            }

            var countColour = new Colour4(0.75f, 0.75f, 0.85f, 0.8f);
            float countRoom = Room(BottomLeftEdge);
            int countLines = 1;
            int itemCount = officialRt ? 4 : countItems.Length;
            if (countsText.Width <= countRoom)
            {
                countsText.Draw(renderer, BottomLeftEdge, hudBottomY, countColour);
            }
            else
            {
                if (partsFrom != (counts, countWords, officialRt))
                {
                    partsFrom = (counts, countWords, officialRt);
                    if (officialRt)
                    {
                        ReadOnlySpan<int> tiers = stackalloc int[] { counts.Perfect, counts.Good, counts.Bad, counts.Miss };
                        for (int i = 0; i < 4; i++)
                            countItems[i].Set(atlas, countLine.OfficialItem(i, tiers[i]));
                    }
                    else
                    {
                        ReadOnlySpan<int> tiers = stackalloc int[]
                        {
                            counts.Marvelous, counts.Perfect, counts.Great, counts.Good, counts.Bad, counts.Miss
                        };
                        for (int i = 0; i < countItems.Length; i++)
                            countItems[i].Set(atlas, countLine.Item(i, tiers[i]));
                    }
                }
                countLines = DrawCountsOverLines(renderer, hudBottomY, countRoom, countColour, itemCount);
            }

            // 4. Combo, above the counts
            int combo = vsrg is not null ? vsrg.Combo : scoreProcessor.Combo;
            if (combo > 0)
            {
                if (combo != shownCombo || !ReferenceEquals(comboWords, TextStore.Current))
                {
                    shownCombo = combo;
                    comboWords = TextStore.Current;
                    comboText.Set(atlas, countLine.Combo(combo));
                }
                NumberText shownComboText = comboText;
                if (comboText.Width > countRoom)
                {
                    smallComboText.Set(atlas, comboText.Characters);
                    shownComboText = smallComboText;
                }
                float comboY = renderer.ViewportHeight - 110 - (countLines - 1) * CountLineHeight;
                shownComboText.Draw(renderer, BottomLeftEdge, comboY, skin.Colors.Accent);
            }
        }

        // The width a corner text may have when it starts this far from the window's edge.
        private float Room(float edge) =>
            SideRoom is float side ? MathF.Max(NarrowestRoom, side - edge - ClearOfLanes) : float.PositiveInfinity;

        // The active counts in lines of as many as all fit, the last line where the single line would be. Returns the lines.
        private int DrawCountsOverLines(VeldridRenderer renderer, float bottom, float room, Colour4 colour, int itemCount)
        {
            int perLine = Math.Min(3, itemCount);
            while (perLine > 1 && !LinesFit(perLine, room, itemCount))
                perLine--;

            int lines = (itemCount + perLine - 1) / perLine;
            float y = bottom - (lines - 1) * CountLineHeight;
            float x = BottomLeftEdge;
            for (int i = 0; i < itemCount; i++)
            {
                if (i > 0 && i % perLine == 0)
                {
                    x = BottomLeftEdge;
                    y += CountLineHeight;
                }
                countItems[i].Draw(renderer, x, y, colour);
                x += countItems[i].Width + CountGap;
            }
            return lines;
        }

        private bool LinesFit(int perLine, float room, int itemCount)
        {
            float used = 0f;
            for (int i = 0; i < itemCount; i++)
            {
                used = i % perLine == 0 ? countItems[i].Width : used + CountGap + countItems[i].Width;
                if (used > room) return false;
            }
            return true;
        }

        // Where the title and the difficulty fit side by side they stay so. Otherwise the difficulty goes below, and what
        // is still too wide is set smaller, the title over two lines, and cut only then.
        private Header Fit(FontAtlas atlas, string? badge, float room)
        {
            float Width(string text, float size, bool bold)
            {
                float sum = 4f;
                foreach (float advance in atlas.CharacterAdvances(text, size, bold)) sum += advance;
                return sum;
            }

            string songTitle = TextSanitiser.CapForFit(SongTitle, keepEnd: false);
            string difficulty = TextSanitiser.CapForFit($"[{DifficultyName}]", keepEnd: false);
            if (Width(songTitle, 20f, true) + 10f + Width(difficulty, 15f, false) <= room)
                return new Header(false, songTitle, null, 20f, difficulty, 15f, badge, 13f);

            string title = songTitle;
            string? rest = null;
            float titleSize = 20f;
            if (Width(title, titleSize, true) > room)
            {
                titleSize = 16f;
                if (Width(title, titleSize, true) > room)
                {
                    titleSize = 14f;
                    // Between the artist and the song where both halves fit, otherwise after the last word that fits.
                    int at = title.IndexOf(" - ", StringComparison.Ordinal);
                    if (at < 0 || Width(title[..at], titleSize, true) > room || Width(title[(at + 3)..], titleSize, true) > room)
                    {
                        at = title.LastIndexOf(' ');
                        while (at > 0 && Width(title[..at], titleSize, true) > room)
                            at = title.LastIndexOf(' ', at - 1);
                        // A line does not end in the dash between artist and song.
                        if (at > 1 && title[at - 1] == '-' && title[at - 2] == ' ')
                            at -= 2;
                    }
                    if (at > 0)
                    {
                        rest = title[(at + (string.CompareOrdinal(title, at, " - ", 0, 3) == 0 ? 3 : 1))..];
                        title = title[..at];
                    }
                    title = TextFit.End(title, room, text => Width(text, titleSize, true));
                    if (rest != null)
                        rest = TextFit.End(rest, room, text => Width(text, titleSize, true));
                }
            }

            float difficultySize = Width(difficulty, 15f, false) <= room ? 15f : 12f;
            float badgeSize = badge == null || Width(badge, 13f, true) <= room ? 13f : Width(badge, 11f, true) <= room ? 11f : 10f;
            return new Header(
                true,
                title,
                rest,
                titleSize,
                TextFit.End(difficulty, room, text => Width(text, difficultySize, false)),
                difficultySize,
                badge == null ? null : TextFit.End(badge, room, text => Width(text, badgeSize, true)),
                badgeSize);
        }

        private readonly record struct JudgmentCounts(int Marvelous, int Perfect, int Great, int Good, int Bad, int Miss);
    }
}
