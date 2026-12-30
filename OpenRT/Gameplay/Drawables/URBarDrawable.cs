using System;
using System.Collections.Generic;
using System.Numerics;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Skinning;

namespace OpenRT.Gameplay.Drawables
{
    public class URErrorTick
    {
        public double OffsetMs { get; set; }
        public double SpawnTime { get; set; }
        public HitResult Result { get; set; }
    }

    public class URBarDrawable : Drawable
    {
        /// <summary>The bar's size at a scale of 1, in pixels. The bar is not scaled with the 1080p keyboard canvas.</summary>
        public static readonly Vector2 BaseSize = new(340f, 16f);

        /// <summary>The largest <see cref="SkinKeyboard.UrBarScale"/> Rhythm Typer allows; the smallest is 0, which hides the bar.</summary>
        public const float MaxScale = 2f;

        private readonly ScoreProcessor scoreProcessor;
        private readonly SkinManager skinManager;
        private readonly GameMode mode;
        private readonly List<URErrorTick> ticks = new();
        private readonly object tickLock = new();
        private CustomRulesetDefinition? activeRuleset;
        private readonly Func<SkinData> colourSkin;
        private readonly Colour4[] tierColours = new Colour4[6];
        private readonly string?[] tierHexes = new string?[6];

        /// <param name="mode">The mode whose plays the bar shows.</param>
        /// <param name="colourSkin">The skin whose judgment colours the bar draws with; the current typing skin when null.</param>
        public URBarDrawable(ScoreProcessor scoreProcessor, SkinManager skinManager, GameMode mode = GameMode.Typing, Func<SkinData>? colourSkin = null)
        {
            this.scoreProcessor = scoreProcessor;
            this.skinManager = skinManager;
            this.mode = mode;
            this.colourSkin = colourSkin ?? (() => skinManager.CurrentSkin.Value);
            scoreProcessor.Listen(mode, HandleJudgment);

            Size = BaseSize;
        }

        /// <summary>The scale to draw at: <paramref name="urBarScale"/> limited to 0 to <see cref="MaxScale"/>, or 1 when it is not a number.</summary>
        public static float EffectiveScale(float urBarScale) => float.IsNaN(urBarScale) ? 1f : Math.Clamp(urBarScale, 0f, MaxScale);

        /// <summary><paramref name="play"/>, grown to hold the bar where the last layout pass left it.</summary>
        public PlayExtent Including(PlayExtent play)
        {
            float scale = EffectiveScale(skinManager.CurrentSkin.Value.Keyboard.UrBarScale);
            // As in Draw, a bar that is hidden or not laid out yet shows nothing.
            if (!IsPresent || scale <= 0f || DrawSize.X <= 8f) return play;
            // The error ticks at either end reach a unit past the bar.
            return play.Including(DrawPosition.X - scale, DrawPosition.X + DrawSize.X + scale);
        }

        public override void UpdateLayout(Vector2 parentSize, Vector2 parentDrawPosition)
        {
            // The scale changes the size before the base layout so the bottom-centre anchor keeps the bar centred and on its baseline.
            Size = BaseSize * EffectiveScale(skinManager.CurrentSkin.Value.Keyboard.UrBarScale);
            base.UpdateLayout(parentSize, parentDrawPosition);
        }

        private void HandleJudgment(JudgmentEvent evt)
        {
            // A typing judgment has no timing offset, so it has no place on the bar. Nor has a release: its windows are wider
            // than the ones the bar shows.
            if (evt.Result == HitResult.None || evt.IsTyping || evt.IsRelease) return;

            HitResult effectiveResult = scoreProcessor.ActiveOfficialRtMode
                ? OfficialRtRules.NormalizeResult(evt.Result)
                : evt.Result;
            lock (tickLock)
            {
                ticks.Add(new URErrorTick
                {
                    OffsetMs = evt.TimeOffset,
                    SpawnTime = evt.Time,
                    Result = effectiveResult
                });

                if (ticks.Count > 50)
                    ticks.RemoveAt(0);
            }
        }

        /// <summary>How long a tick stays on the bar, in chart milliseconds.</summary>
        public const double TickLifetimeMs = 1500.0;

        /// <summary>The number of ticks on the bar now.</summary>
        public int TickCount
        {
            get
            {
                lock (tickLock) return ticks.Count;
            }
        }

        /// <summary>The active custom timing ruleset shown by this bar, or null when using <see cref="ScoreProcessor"/> windows.</summary>
        public CustomRulesetDefinition? ActiveRuleset
        {
            get
            {
                lock (tickLock) return activeRuleset?.Clone();
            }
        }

        /// <summary>Whether an explicit ruleset override is currently active on this bar.</summary>
        internal bool HasActiveRuleset
        {
            get
            {
                lock (tickLock) return activeRuleset != null;
            }
        }

        /// <summary>
        /// Sets the active timing ruleset so the live gameplay UR bar dynamically resizes to its timing windows,
        /// or clears it (<c>null</c>) to fall back to <see cref="ScoreProcessor"/> windows. Only built-in rules judge a play,
        /// and their tiers are the standard judgments, so the bands take the skin's judgment colours.
        /// </summary>
        public void SetActiveRuleset(CustomRulesetDefinition? ruleset)
        {
            lock (tickLock) activeRuleset = ruleset?.Clone();
        }

        /// <summary>Returns the current ordered timing bands rendered by this bar.</summary>
        public IReadOnlyList<TimingWindowBand> GetActiveBands()
        {
            CustomRulesetDefinition? rulesetSnapshot;
            lock (tickLock) rulesetSnapshot = activeRuleset;
            return rulesetSnapshot == null
                ? TimingWindowBarRenderer.BuildBands(scoreProcessor, TierColours())
                : TimingWindowBarRenderer.BuildBands(rulesetSnapshot, tierColours: TierColours());
        }

        /// <summary>The colour of an error tick judged <paramref name="result"/>.</summary>
        public Colour4 TickColour(HitResult result)
        {
            HitResult effective = scoreProcessor.ActiveOfficialRtMode ? OfficialRtRules.NormalizeResult(result) : result;
            return TierColours()[TierOf(effective)];
        }

        private static int TierOf(HitResult result) => result switch
        {
            HitResult.Marvelous => 0,
            HitResult.Perfect => 1,
            HitResult.Great => 2,
            HitResult.Good => 3,
            HitResult.Bad => 4,
            _ => 5
        };

        /// <summary>
        /// The six judgment colours the bar draws with, Marvelous first: the whole set of a skin that names any of them, and
        /// the mode's default set for one that names none (official Rhythm Typer colours in official Typing mode, Mania's
        /// 6-tier palette otherwise), so two sets never mix. A colour is parsed only when its text changes, so drawing a frame
        /// allocates nothing for it.
        /// </summary>
        private Colour4[] TierColours()
        {
            var colors = colourSkin().Colors;
            bool official = mode == GameMode.Typing
                && PlayfieldDrawable.UseOfficialJudgmentColours(scoreProcessor, skinManager, HasActiveRuleset);
            for (int tier = 0; tier < tierColours.Length; tier++)
            {
                string hex = DefaultColours.TypingJudgmentHex(colors, tier, official);
                if (ReferenceEquals(tierHexes[tier], hex)) continue;
                tierColours[tier] = Colour4.FromHex(hex);
                tierHexes[tier] = hex;
            }
            return tierColours;
        }

        /// <summary>Returns the current millisecond half-axis used to project bands and error ticks.</summary>
        public double GetActiveAxisMaxMs(IReadOnlyList<TimingWindowBand>? bands = null)
        {
            var resolved = bands ?? GetActiveBands();
            double maxWindowMs = TimingWindowBarRenderer.ComputeMaxWindowMs(resolved);
            if (maxWindowMs <= 0.0)
                maxWindowMs = Math.Max(TimingWindowBarRenderer.MinAxisMs, scoreProcessor.WindowBad);
            return maxWindowMs * TimingWindowBarRenderer.GameplayAxisHeadroomFactor;
        }

        /// <summary>Removes every tick, for a play or a chart that starts over on a clock unrelated to the ticks' times.</summary>
        public void Clear()
        {
            lock (tickLock) ticks.Clear();
        }

        public override void Update(double currentTime, double elapsedFrameTime)
        {
            base.Update(currentTime, elapsedFrameTime);

            lock (tickLock)
            {
                for (int i = ticks.Count - 1; i >= 0; i--)
                {
                    if (EffectLifetime.IsExpired(currentTime, ticks[i].SpawnTime, TickLifetimeMs))
                        ticks.RemoveAt(i);
                }
            }
        }

        public override void Draw(VeldridRenderer renderer)
        {
            if (!IsPresent) return;

            var skin = skinManager.CurrentSkin.Value;
            Vector2 pos = DrawPosition;
            Vector2 sz = DrawSize;

            // Insets, overhangs and line widths are authored for the base size and grow with the bar.
            float scale = EffectiveScale(skin.Keyboard.UrBarScale);
            if (scale <= 0f) return;

            // The draw thread can reach a freshly shown bar before the update thread has laid it out;
            // with no width there is nothing to draw (and the tick clamp below would have min > max).
            if (sz.X <= 8f || sz.Y <= 0f) return;

            var bands = GetActiveBands();
            double maxRangeMs = GetActiveAxisMaxMs(bands);
            var barRect = new RectangleF(pos.X, pos.Y, sz.X, sz.Y);
            TimingWindowBarRenderer.DrawBar(renderer, barRect, bands, maxRangeMs, alpha: 0.72f * Alpha, scale: scale, drawCenterLine: true);

            var innerTrack = TimingWindowBarRenderer.ComputeInnerTrack(barRect, scale);
            if (innerTrack.Width <= 0f) return;

            // Snapshot error ticks under lock to prevent collection modification race
            URErrorTick[] tickSnapshot;
            lock (tickLock)
            {
                tickSnapshot = ticks.ToArray();
            }

            // Render error ticks aligned with the inner track so tick X matches band edges identically.
            float minTickX = innerTrack.X + scale;
            float maxTickX = innerTrack.Right - scale;
            if (minTickX > maxTickX)
            {
                minTickX = innerTrack.X;
                maxTickX = innerTrack.Right;
            }

            bool officialRt = scoreProcessor.ActiveOfficialRtMode;
            var colours = TierColours();
            foreach (var t in tickSnapshot)
            {
                float tickX = TimingWindowBarRenderer.ProjectOffsetX(innerTrack, t.OffsetMs, maxRangeMs);
                tickX = Math.Clamp(tickX, minTickX, maxTickX);

                HitResult effective = officialRt ? OfficialRtRules.NormalizeResult(t.Result) : t.Result;
                Colour4 tickCol = colours[TierOf(effective)];
                Quad tickQuad = Quad.FromRectangle(tickX - scale, pos.Y - scale, 2 * scale, sz.Y + 2 * scale);
                renderer.DrawQuad(tickQuad, tickCol.MultiplyAlpha(0.9f * Alpha));
            }
        }
    }
}
