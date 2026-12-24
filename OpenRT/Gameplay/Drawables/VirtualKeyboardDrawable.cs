using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Skinning;
using OpenRT.Storyboards;

namespace OpenRT.Gameplay.Drawables
{
    /// <summary>
    /// The glow a hit leaves on its key: when it began on the keyboard's update clock (chart milliseconds), how long it
    /// lasts in chart time, and its colour. Immutable, so a reader on another thread always sees a whole glow.
    /// </summary>
    public sealed record KeyHitGlow(double StartMs, double DurationMs, Colour4 Colour);

    public class KeycapState
    {
        private KeyHitGlow? hitGlow;

        public string Key { get; set; } = "";
        public int KeyNumber { get; set; } = -1;
        public Vector2 Position { get; set; }
        public Vector2 Size { get; set; }
        public bool IsSpacebar { get; set; }
        public bool IsPressed { get; set; }

        /// <summary>The text drawn on the key; empty or blank draws none. Set by the keyboard's layout pass.</summary>
        public string Label { get; set; } = "";

        /// <summary>The radius of the drawn key shape in pixels (half the box's shorter side for the space bar). Set by the layout pass.</summary>
        public float Radius { get; set; }

        public float PressAlpha { get; set; } // For smooth fadeout
        public float ApproachAlpha { get; set; } // For incoming note illumination
        public float GlowIntensity { get; set; }

        /// <summary>Chart time of the key's last press or release; negative infinity for a key never touched, which rests at full size.</summary>
        public double StateChangedAt { get; set; } = double.NegativeInfinity;

        /// <summary>The key press animation's scale about the key's centre (1 when the animation is off or finished).</summary>
        public float PressScale { get; set; } = 1f;

        /// <summary>
        /// The key's latest hit glow, or null for none. Written by whichever thread judges a note and read by the update
        /// and draw threads.
        /// </summary>
        public KeyHitGlow? HitGlow
        {
            get => Volatile.Read(ref hitGlow);
            set => Volatile.Write(ref hitGlow, value);
        }

        /// <summary>The blur radius in pixels at 1080p of the hit glow now, 0 for none. Set by the keyboard's update pass.</summary>
        public float HitGlowBlur { get; set; }
    }

    public class VirtualKeyboardDrawable : Drawable
    {
        private static string SpaceLabel => Texts.Play.SpaceBar();

        private readonly SkinManager skinManager;
        private readonly ConcurrentDictionary<string, KeycapState> keyStates = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyDictionary<string, KeycapState> Keys => keyStates;

        private bool hasNumberRow = false;
        private bool hasSpacebar = false;

        // The canvas scale of the last layout pass; key sizes, border widths and label sizes are 1080p pixels times it.
        private float canvasScale = 1f;

        // The middle of the laid-out keys' bounding box and the top edge of the topmost row, from the last layout pass. The
        // layout writes both floats before the flag, so a reader never sees the flag without a first pair; a reader can pair
        // the floats of two consecutive passes, which shows only for the frame in which the layout changes, as with the keys.
        private volatile float topCentreX;
        private volatile float topCentreY;
        private volatile bool hasTopCentre;
        // The keyboard's left and right edges, written before the same flag.
        private volatile float leftReach;
        private volatile float rightReach;

        // The top of the keyboard's drawing on the 1080p canvas, from the last layout pass; written before its flag, like the pair above.
        private volatile float canvasReachTop;
        private volatile bool hasCanvasReachTop;

        // Chart time of the last Update, which stamps presses and releases that arrive between frames.
        private double lastUpdateTime;

        private static readonly string[] numberRow = new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" };
        private static readonly string[][] letterRows = BuildLetterRows();
        private static readonly string[] spaceRow = new[] { "SPACE" };

        // The cache key is the layout id and the custom layouts it was looked up in, so a changed setting is noticed
        // by the next layout pass without the drawable subscribing to the settings.
        private sealed record ResolvedLayout(string? Id, Dictionary<string, CustomKeyboardLayout>? Source, KeyboardLayout Layout);
        private volatile ResolvedLayout? resolvedLayout;

        public VirtualKeyboardDrawable(SkinManager skinManager)
        {
            this.skinManager = skinManager;
            BuildKeyMap();
        }

        /// <summary>
        /// The selected layout. Keys stay named by chart key (QWERTY position); the layout decides only each key's label.
        /// </summary>
        public KeyboardLayout Layout
        {
            get
            {
                string? id = skinManager.Layout.Value;
                var source = skinManager.CustomLayouts.Value;
                var cached = resolvedLayout;
                if (cached != null && cached.Id == id && ReferenceEquals(cached.Source, source)) return cached.Layout;

                var layout = KeyboardLayouts.Resolve(id, source);
                resolvedLayout = new ResolvedLayout(id, source, layout);
                return layout;
            }
        }

        private static string[][] BuildLetterRows()
        {
            var rows = new string[KeyboardLayout.RowCount][];
            for (int r = 0; r < rows.Length; r++)
            {
                rows[r] = new string[KeyboardLayout.ColumnCount];
                for (int c = 0; c < rows[r].Length; c++) rows[r][c] = KeyboardLayout.ChartKeyAt(r, c).ToUpperInvariant();
            }
            return rows;
        }

        /// <summary>
        /// Shows the number row and the space bar exactly when <paramref name="notes"/> use them, and the 30 letter keys
        /// always; <c>null</c> shows the letter keys alone. A row the notes no longer need is dropped, not just left out of
        /// the layout, so a later chart cannot inherit the previous chart's rows.
        /// </summary>
        public void ConfigureKeysForBeatmap(IEnumerable<HitNote>? notes)
        {
            var noteKeys = new HashSet<string>(notes?.Select(n => n.Key.ToUpperInvariant()) ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            hasNumberRow = numberRow.Any(k => noteKeys.Contains(k));
            hasSpacebar = noteKeys.Contains("SPACE") || noteKeys.Contains(" ");

            BuildKeyMap();
        }

        private void BuildKeyMap()
        {
            if (hasNumberRow)
            {
                foreach (var k in numberRow) keyStates.TryAdd(k, CreateKeyState(k, isSpacebar: false));
            }
            else
            {
                // The layout pass positions only the active rows, so a leftover key would be drawn where the last chart put it.
                foreach (var k in numberRow) keyStates.TryRemove(k, out _);
            }

            foreach (var row in letterRows)
            {
                foreach (var k in row) keyStates.TryAdd(k, CreateKeyState(k, isSpacebar: false));
            }

            if (hasSpacebar)
            {
                keyStates.TryAdd("SPACE", CreateKeyState("SPACE", isSpacebar: true));
            }
            else
            {
                keyStates.TryRemove("SPACE", out _);
            }
        }

        private static KeycapState CreateKeyState(string key, bool isSpacebar) => new()
        {
            Key = key,
            KeyNumber = FormatKeys.TryFromPlayfield(key, out byte num) ? num : -1,
            IsSpacebar = isSpacebar
        };

        public void PressKey(string key)
        {
            if (key.Equals(" ", StringComparison.Ordinal)) key = "SPACE";
            if (keyStates.TryGetValue(key, out var state))
            {
                if (!state.IsPressed) state.StateChangedAt = lastUpdateTime;
                state.IsPressed = true;
                state.PressAlpha = 1.0f;
                state.GlowIntensity = 1.0f;
            }
        }

        public void ReleaseKey(string key)
        {
            if (key.Equals(" ", StringComparison.Ordinal)) key = "SPACE";
            if (keyStates.TryGetValue(key, out var state))
            {
                if (state.IsPressed) state.StateChangedAt = lastUpdateTime;
                state.IsPressed = false;
            }
        }

        public void ResetApproachAlphas()
        {
            foreach (var kvp in keyStates)
            {
                kvp.Value.ApproachAlpha = 0f;
            }
        }

        /// <summary>
        /// Puts every key back at rest: released, unlit, at full size, with no hit glow. Keys are held by the player or the
        /// autoplay and animated against a clock that restarts with the next play, so none of it may carry over.
        /// </summary>
        public void ResetKeys()
        {
            foreach (var kvp in keyStates)
            {
                var state = kvp.Value;
                state.IsPressed = false;
                state.PressAlpha = 0f;
                state.GlowIntensity = 0f;
                state.ApproachAlpha = 0f;
                state.PressScale = 1f;
                state.StateChangedAt = double.NegativeInfinity;
            }
            ClearHitGlows();
        }

        /// <summary>Ends every key's hit glow, for a chart that starts over: its clock restarts, which would replay old glows.</summary>
        public void ClearHitGlows()
        {
            foreach (var kvp in keyStates)
            {
                kvp.Value.HitGlow = null;
                kvp.Value.HitGlowBlur = 0f;
            }
        }

        /// <summary>
        /// Starts the hit glow on <paramref name="key"/>, replacing the one it has, from the keyboard's latest update time.
        /// Draws nothing when the player's hit glow setting is 0, as the game creates no glow then. Safe to call from any
        /// thread.
        /// </summary>
        /// <param name="durationMs">Chart milliseconds the glow lasts.</param>
        public void ShowHitGlow(string key, Colour4 colour, double durationMs)
        {
            if (skinManager.HitGlowIntensity.Value <= 0f) return;
            if (key.Equals(" ", StringComparison.Ordinal)) key = "SPACE";
            if (keyStates.TryGetValue(key, out var state))
            {
                state.HitGlow = new KeyHitGlow(lastUpdateTime, durationMs, colour);
            }
        }

        public void SetKeyApproachAlpha(string key, float alpha)
        {
            if (key.Equals(" ", StringComparison.Ordinal)) key = "SPACE";
            if (keyStates.TryGetValue(key, out var state))
            {
                state.ApproachAlpha = Math.Max(state.ApproachAlpha, alpha);
            }
        }

        public Vector2 GetKeyCenter(string key)
        {
            if (key.Equals(" ", StringComparison.Ordinal)) key = "SPACE";
            if (keyStates.TryGetValue(key, out var state))
            {
                return state.Position + state.Size * 0.5f;
            }
            return DrawPosition;
        }

        public Vector2 GetKeySize(string key)
        {
            if (key.Equals(" ", StringComparison.Ordinal)) key = "SPACE";
            if (keyStates.TryGetValue(key, out var state))
            {
                return state.Size;
            }
            return new Vector2(48, 48);
        }

        /// <summary>
        /// The radius of the shape drawn for <paramref name="key"/> in pixels, which the game sets at half the key's size less
        /// 1 px. The key's approach rings meet its edge at this radius.
        /// </summary>
        public float GetKeyRadius(string key)
        {
            if (key.Equals(" ", StringComparison.Ordinal)) key = "SPACE";
            return keyStates.TryGetValue(key, out var state) && state.Radius > 0f ? state.Radius : 24f;
        }

        public override void Update(double currentTime, double elapsedFrameTime)
        {
            base.Update(currentTime, elapsedFrameTime);
            lastUpdateTime = currentTime;

            bool animate = skinManager.KeyPressAnimation.Value;
            float hitGlowPercent = skinManager.HitGlowIntensity.Value;
            float dt = (float)(elapsedFrameTime / 1000.0);
            foreach (var kvp in keyStates)
            {
                var state = kvp.Value;
                state.PressScale = animate ? KeyGeometry.PressScale(state.IsPressed, currentTime - state.StateChangedAt) : 1f;
                var hitGlow = state.HitGlow;
                // A glow stamped ahead of the clock was started before this pass caught up with a restarted clock (a hit
                // judged in a play's first tick carries the previous play's update time); it starts over from now rather
                // than holding at full strength until the clock reaches the stale stamp.
                if (hitGlow != null && hitGlow.StartMs > currentTime)
                {
                    hitGlow = hitGlow with { StartMs = currentTime };
                    state.HitGlow = hitGlow;
                }
                state.HitGlowBlur = hitGlow == null ? 0f : KeyGeometry.HitGlowBlur(currentTime - hitGlow.StartMs, hitGlow.DurationMs, hitGlowPercent);
                if (!state.IsPressed)
                {
                    state.PressAlpha = Math.Max(0f, state.PressAlpha - dt * 6.0f);
                    state.GlowIntensity = Math.Max(0f, state.GlowIntensity - dt * 5.0f);
                }
            }
        }

        public override void UpdateLayout(Vector2 parentSize, Vector2 parentDrawPosition)
        {
            // 1. Uniform 1080p Aspect-Ratio Preserved Scaling
            float scale = Math.Min(parentSize.X / 1920f, parentSize.Y / 1080f);
            if (scale <= 0.001f) scale = 1.0f;
            canvasScale = scale;

            // Rhythm Typer's 1080p canvas: key size 130, key pitch 145, row pitch 160, base position (-80, 450). The three
            // letter rows' offsets come from the skin; the number row and the space bar have fixed ones (KeyboardRows).
            float sizeMult = skinManager.KeySize.Value;
            float spacingMult = skinManager.KeySpacing.Value;
            float rowSpacingMult = skinManager.RowSpacing.Value;

            float keySize = 130f * sizeMult * scale;
            float keySpacing = 145f * spacingMult * scale;
            float rowSpacing = 160f * rowSpacingMult * scale;

            float userOffsetX = skinManager.OffsetX.Value * scale;
            float userOffsetY = skinManager.OffsetY.Value * scale;
            float split = skinManager.Split.Value;

            // 2. Uniform Canvas Center
            float canvasX = (parentSize.X - 1920f * scale) * 0.5f;
            float canvasY = (parentSize.Y - 1080f * scale) * 0.5f;

            // Exact RhythmTyper base offset formulas
            float d_offsetX = hasNumberRow ? 0.25f : 0.05f;
            float d_offsetY = (hasNumberRow || hasSpacebar) ? 0.1f : 0.0f;
            float effectiveBaseX = canvasX + (-80f * scale) + (d_offsetX * keySpacing);
            float effectiveBaseY = canvasY + (450f * scale) + (d_offsetY * keySpacing) + userOffsetY;

            var layout = Layout;
            var configuredOffsets = skinManager.CurrentSkin.Value.Keyboard.RowOffsets;

            // letterRow is the layout row a row draws labels from, or -1 for the number row and the space bar.
            var activeRows = new List<(string[] row, float rowOffset, bool isSpace, int letterRow)>();

            if (hasNumberRow)
                activeRows.Add((numberRow, KeyboardRows.NumberRowOffset, false, -1));

            for (int letterRow = 0; letterRow < letterRows.Length; letterRow++)
                activeRows.Add((letterRows[letterRow], KeyboardRows.LetterRowOffset(configuredOffsets, letterRow), false, letterRow));

            if (hasSpacebar)
                activeRows.Add((spaceRow, KeyboardRows.SpaceBarAnchorOffset + KeyboardRows.SpaceBarOffset, true, -1));

            int totalRows = activeRows.Count;

            float boundsLeft = float.PositiveInfinity, boundsRight = float.NegativeInfinity, boundsTop = float.PositiveInfinity;

            for (int r = 0; r < totalRows; r++)
            {
                var (row, rowOffset, isSpace, letterRow) = activeRows[r];
                float curY = effectiveBaseY + r * rowSpacing;

                for (int c = 0; c < row.Length; c++)
                {
                    string keyName = row[c];
                    float keyW = isSpace ? 3.0f * keySpacing + keySize : keySize;
                    float keyH = isSpace ? 0.6f * keySize : keySize;

                    // The split opens the gap between the two hands of a letter row; the space bar spans both. The setting is in
                    // key pitches, and keySpacing is already in canvas pixels.
                    float splitAdj = isSpace ? 0f : KeyGeometry.SplitShift(split, keySpacing, c);
                    float curX = effectiveBaseX + keySpacing * rowOffset + userOffsetX + c * keySpacing + splitAdj;

                    if (keyStates.TryGetValue(keyName, out var state))
                    {
                        state.Position = new Vector2(curX, curY);
                        state.Size = new Vector2(keyW, keyH);
                        state.Radius = isSpace ? Math.Min(keyW, keyH) * 0.5f : KeyGeometry.DrawnRadius(keySize, scale);
                        state.IsSpacebar = isSpace;
                        state.Label = isSpace ? SpaceLabel : letterRow >= 0 ? layout.LabelAt(letterRow, c) : keyName;
                        boundsLeft = Math.Min(boundsLeft, curX);
                        boundsRight = Math.Max(boundsRight, curX + keyW);
                        boundsTop = Math.Min(boundsTop, curY);
                    }
                }
            }

            if (boundsLeft <= boundsRight)
            {
                topCentreX = (boundsLeft + boundsRight) * 0.5f;
                topCentreY = boundsTop;
                leftReach = boundsLeft - KeyGeometry.PressHaloPad(keySize, 1f);
                rightReach = boundsRight + KeyGeometry.PressHaloPad(keySize, 1f);
                hasTopCentre = true;
                canvasReachTop = (boundsTop - KeyGeometry.PressHaloPad(keySize, 1f) - canvasY) / scale;
                hasCanvasReachTop = true;
            }
            else
            {
                hasTopCentre = false;
                hasCanvasReachTop = false;
            }

            base.UpdateLayout(parentSize, parentDrawPosition);
        }

        /// <summary>
        /// The keyboard's left and right edges as the last layout pass left them, in the pixels of the keys' positions, the
        /// reach of a pressed key's glow included. False before the first layout pass.
        /// </summary>
        public bool TryGetSides(out float left, out float right)
        {
            left = leftReach;
            right = rightReach;
            return hasTopCentre;
        }

        /// <summary>
        /// The keyboard's highest point on the 1080p canvas: the top edge of the topmost row less the reach of a pressed key's
        /// glow. It follows the keyboard's offset, key size and extra rows (a number row or space bar). False before the first
        /// layout pass.
        /// </summary>
        public bool TryGetCanvasReachTop(out float top)
        {
            if (!hasCanvasReachTop)
            {
                top = 0f;
                return false;
            }
            top = canvasReachTop;
            return true;
        }

        /// <summary>
        /// The keyboard's top centre as the last layout pass left it, in the same pixels as the keys' positions: the middle of
        /// the drawn keys sideways (a split keyboard's middle lies between its halves) and the top edge of the topmost row.
        /// False before the first layout pass.
        /// </summary>
        public bool TryGetTopCentre(out Vector2 centre)
        {
            if (!hasTopCentre)
            {
                centre = default;
                return false;
            }
            centre = new Vector2(topCentreX, topCentreY);
            return true;
        }

        /// <summary>
        /// Draws every key as Rhythm Typer does: its fill, border and label come from the skin (<see cref="NoteColours.KeyFor"/>),
        /// its shape has the radius <see cref="GetKeyRadius"/> reports, and its opacity follows the unpressed key opacity setting and its label size the label size setting, whatever skin is active.
        /// <para>
        /// The key's glow takes its colour and strength from the game's rules but is a flat halo whose width and opacity
        /// follow the blur radius: the shape shader cannot blur, so the game's soft shadow falloff is not drawn. The glow
        /// is the press glow (<see cref="NoteColours.PressGlow"/>) until a hit glow (<see cref="ShowHitGlow"/>) is above its
        /// threshold; then the halo takes the hit glow's colour and the larger of the two blur radii, as the game does.
        /// The game clips both glows to the outside of the key's shape, and the halo is a band outside it too.
        /// </para>
        /// </summary>
        public override void Draw(VeldridRenderer renderer)
        {
            if (!IsPresent) return;

            var skin = skinManager.CurrentSkin.Value;
            float shapeIdx = skin.Visual.GetShapeTypeIndex();
            float unpressedOpacity = skinManager.NoteOpacity.Value / 100.0f;
            float labelSize = skinManager.KeyLabelSize.Value;
            float scale = canvasScale;
            var glow = NoteColours.PressGlow(skin, skinManager.KeyPressGlowIntensity.Value);

            // Rhythm Typer paints each key as glow, fill, a stroke centred on the shape's edge, then the label, all in the
            // key's own skin shape (the space bar is always a rounded box).
            foreach (var kvp in keyStates)
            {
                var state = kvp.Value;
                Vector2 sz = state.Size;
                if (sz.X <= 0 || sz.Y <= 0) continue;

                Vector2 centre = state.Position + sz * 0.5f;
                float keyShapeIdx = state.IsSpacebar ? 2f : shapeIdx;
                float alpha = KeyGeometry.KeyAlpha(state.IsPressed, unpressedOpacity, state.ApproachAlpha) * Alpha;

                KeyLook? skinLook = NoteColours.KeyFor(skin, state.Key, state.IsPressed, labelSize);
                bool builtIn = skinLook == null;
                KeyLook look = skinLook ?? BuiltInLook(skin, state, scale);

                // The press animation scales the whole key, border and label with it, about the key's centre.
                float pressScale = state.PressScale;
                float radius = state.Radius * pressScale;
                float borderPx = look.BorderWidth * scale * pressScale;
                // A built-in skin's border sits inside the shape's edge; the game's stroke is centred on it.
                float borderCentre = Math.Max(0f, builtIn ? radius - borderPx * 0.5f : radius);

                // 1. Glow, a halo of the same shape just outside the border. The shape shader has no blur, so the
                // game's blur radius sets the halo's width and opacity instead of a soft falloff. The glow and its blur are
                // each read once; the blur is the last update pass's, so a glow replaced since then draws for at most one
                // frame in its new colour at the old blur.
                float pressBlur = glow is { } pressGlow && state.GlowIntensity > 0.05f ? pressGlow.BlurPx * state.GlowIntensity : 0f;
                float hitBlur = state.HitGlowBlur;
                KeyHitGlow? hit = hitBlur > 0f ? state.HitGlow : null;
                float haloBlur = hit != null ? Math.Max(pressBlur, hitBlur) : pressBlur;
                if (haloBlur > 0f)
                {
                    // A hit glow can exceed the press glow's 75 px, so its halo grows past a press glow's width. It is drawn
                    // at the key's own opacity, as the game draws it. The press glow keeps the keyboard's opacity: the game
                    // draws it only on a pressed, fully opaque key, and OpenRT's fade after release keeps that opacity.
                    float strength = haloBlur / KeyGeometry.FullHaloBlurPx;
                    float pad = KeyGeometry.PressHaloPad(Math.Min(sz.X, sz.Y), strength);
                    Colour4 glowCol = hit != null
                        ? hit.Colour.MultiplyAlpha(alpha * 0.5f * strength)
                        : glow!.Value.Colour.MultiplyAlpha(Alpha * 0.5f * strength);
                    if (pad >= 0.5f)
                    {
                        float borderReach = builtIn ? 0f : borderPx * 0.5f;
                        if (state.IsSpacebar)
                            DrawBoxStroke(renderer, centre, sz * pressScale, borderReach + pad, pad, glowCol);
                        else
                            DrawShapeStroke(renderer, centre, radius + borderReach + pad * 0.5f, pad, glowCol, keyShapeIdx);
                    }
                }

                // 2. Fill
                Colour4 fillCol = look.Fill.MultiplyAlpha(alpha);
                if (state.IsSpacebar)
                {
                    Vector2 box = sz * pressScale;
                    renderer.DrawRoundedRectangle(Quad.FromRectangle(centre.X - box.X * 0.5f, centre.Y - box.Y * 0.5f, box.X, box.Y), fillCol, Math.Max(1f, 0.4f * box.Y));
                }
                else if (radius > 0f)
                {
                    float side = KeyGeometry.FillQuadSide(radius, keyShapeIdx);
                    renderer.DrawShape(Quad.FromRectangle(centre.X - side * 0.5f, centre.Y - side * 0.5f, side, side), fillCol, keyShapeIdx);
                }

                // 3. Border
                if (borderPx > 0.01f)
                {
                    Colour4 borderCol = look.Border.MultiplyAlpha(alpha);
                    if (state.IsSpacebar)
                        DrawBoxStroke(renderer, centre, sz * pressScale, builtIn ? 0f : borderPx * 0.5f, borderPx, borderCol);
                    else
                        DrawShapeStroke(renderer, centre, borderCentre, borderPx, borderCol, keyShapeIdx);
                }

                // 4. Label
                if (skin.Colors.KeyLabelEnabled && !string.IsNullOrWhiteSpace(state.Label))
                {
                    var placed = PlaceKeyLabel(renderer.FontAtlas, state.Label, keyShapeIdx, state.IsSpacebar, centre, state.Radius, look.LabelSize * scale, pressScale, bold: true);
                    renderer.DrawTexturedQuad(placed.Glyph.Texture, placed.Rect, look.Label.MultiplyAlpha(alpha));
                }
            }
        }

        /// <summary>
        /// Draws every key with optional <paramref name="storyboardState"/> overrides. When <paramref name="storyboardState"/>
        /// is <see langword="null"/>, delegates directly to <see cref="Draw(VeldridRenderer)"/> with zero overhead.
        /// </summary>
        public void Draw(VeldridRenderer renderer, StoryboardFrameState? storyboardState)
        {
            if (storyboardState == null)
            {
                Draw(renderer);
                return;
            }
            if (!IsPresent) return;

            var skin = skinManager.CurrentSkin.Value;
            float shapeIdx = skin.Visual.GetShapeTypeIndex();
            float unpressedOpacity = skinManager.NoteOpacity.Value / 100.0f;
            float labelSize = skinManager.KeyLabelSize.Value;
            float scale = canvasScale;
            var glow = NoteColours.PressGlow(skin, skinManager.KeyPressGlowIntensity.Value);
            OrtbKeyState[] sbKeys = storyboardState.Keys;

            foreach (var kvp in keyStates)
            {
                var state = kvp.Value;
                Vector2 sz = state.Size;
                if (sz.X <= 0 || sz.Y <= 0) continue;

                int keyNum = state.KeyNumber;
                OrtbKeyState sbKey = (uint)keyNum < (uint)sbKeys.Length ? sbKeys[keyNum] : OrtbKeyState.Default;
                DrawKeyWithStoryboard(renderer, skin, state, sz, shapeIdx, unpressedOpacity, labelSize, scale, glow, in sbKey);
            }
        }

        private void DrawKeyWithStoryboard(
            VeldridRenderer renderer,
            SkinData skin,
            KeycapState state,
            Vector2 sz,
            float shapeIdx,
            float unpressedOpacity,
            float labelSize,
            float scale,
            KeyGlow? glow,
            in OrtbKeyState sbKey)
        {
            float sbAlpha = Math.Clamp(sbKey.Alpha, 0f, 1f);
            if (sbAlpha <= 0f || sbKey.Scale == 0f) return;

            Vector2 centre = state.Position + sz * 0.5f;
            float keyShapeIdx = state.IsSpacebar ? 2f : shapeIdx;
            float alpha = KeyGeometry.KeyAlpha(state.IsPressed, unpressedOpacity, state.ApproachAlpha) * Alpha * sbAlpha;

            KeyLook? skinLook = NoteColours.KeyFor(skin, state.Key, state.IsPressed, labelSize);
            bool builtIn = skinLook == null;
            KeyLook look = skinLook ?? BuiltInLook(skin, state, scale);

            // Press animation scales the key about its centre on top of the storyboard's key scale (docs/formats/ortb.md).
            float pressScale = state.PressScale;
            float radius = state.Radius * pressScale;
            float borderPx = look.BorderWidth * scale * pressScale;
            float borderCentre = Math.Max(0f, builtIn ? radius - borderPx * 0.5f : radius);

            bool pushedTransform = false;
            if (sbKey.X != 0f || sbKey.Y != 0f || sbKey.Rotation != 0f || sbKey.Scale != 1f)
            {
                Matrix3x2 keyMatrix =
                    Matrix3x2.CreateTranslation(-centre.X, -centre.Y)
                    * Matrix3x2.CreateScale(sbKey.Scale)
                    * Matrix3x2.CreateRotation(sbKey.Rotation * (MathF.PI / 180f))
                    * Matrix3x2.CreateTranslation(centre.X + sbKey.X * scale, centre.Y + sbKey.Y * scale);
                renderer.PushTransform(keyMatrix);
                pushedTransform = true;
            }

            try
            {
                float pressBlur = glow is { } pressGlow && state.GlowIntensity > 0.05f ? pressGlow.BlurPx * state.GlowIntensity : 0f;
                float hitBlur = state.HitGlowBlur;
                KeyHitGlow? hit = hitBlur > 0f ? state.HitGlow : null;
                float haloBlur = hit != null ? Math.Max(pressBlur, hitBlur) : pressBlur;
                if (haloBlur > 0f)
                {
                    float strength = haloBlur / KeyGeometry.FullHaloBlurPx;
                    float pad = KeyGeometry.PressHaloPad(Math.Min(sz.X, sz.Y), strength);
                    Colour4 glowBase = hit != null
                        ? hit.Colour.MultiplyAlpha(alpha * 0.5f * strength)
                        : glow!.Value.Colour.MultiplyAlpha(Alpha * sbAlpha * 0.5f * strength);
                    Colour4 glowCol = sbKey.Glow.ResolveOverride(glowBase);
                    if (pad >= 0.5f && glowCol.A > 0f)
                    {
                        float borderReach = builtIn ? 0f : borderPx * 0.5f;
                        if (state.IsSpacebar)
                            DrawBoxStroke(renderer, centre, sz * pressScale, borderReach + pad, pad, glowCol);
                        else
                            DrawShapeStroke(renderer, centre, radius + borderReach + pad * 0.5f, pad, glowCol, keyShapeIdx);
                    }
                }

                Colour4 fillCol = sbKey.Fill.ResolveOverride(look.Fill.MultiplyAlpha(alpha));
                if (fillCol.A > 0f)
                {
                    if (state.IsSpacebar)
                    {
                        Vector2 box = sz * pressScale;
                        renderer.DrawRoundedRectangle(Quad.FromRectangle(centre.X - box.X * 0.5f, centre.Y - box.Y * 0.5f, box.X, box.Y), fillCol, Math.Max(1f, 0.4f * box.Y));
                    }
                    else if (radius > 0f)
                    {
                        float side = KeyGeometry.FillQuadSide(radius, keyShapeIdx);
                        renderer.DrawShape(Quad.FromRectangle(centre.X - side * 0.5f, centre.Y - side * 0.5f, side, side), fillCol, keyShapeIdx);
                    }
                }

                if (borderPx > 0.01f)
                {
                    Colour4 borderCol = sbKey.Border.ResolveOverride(look.Border.MultiplyAlpha(alpha));
                    if (borderCol.A > 0f)
                    {
                        if (state.IsSpacebar)
                            DrawBoxStroke(renderer, centre, sz * pressScale, builtIn ? 0f : borderPx * 0.5f, borderPx, borderCol);
                        else
                            DrawShapeStroke(renderer, centre, borderCentre, borderPx, borderCol, keyShapeIdx);
                    }
                }

                if (skin.Colors.KeyLabelEnabled && !string.IsNullOrWhiteSpace(state.Label))
                {
                    Colour4 labelCol = sbKey.Label.ResolveOverride(look.Label.MultiplyAlpha(alpha));
                    if (labelCol.A > 0f)
                    {
                        var placed = PlaceKeyLabel(renderer.FontAtlas, state.Label, keyShapeIdx, state.IsSpacebar, centre, state.Radius, look.LabelSize * scale, pressScale, bold: true);
                        renderer.DrawTexturedQuad(placed.Glyph.Texture, placed.Rect, labelCol);
                    }
                }
            }
            finally
            {
                if (pushedTransform)
                    renderer.PopTransform();
            }
        }

        /// <summary>
        /// Draws a key's label on its shape, whose centre is <paramref name="centre"/> and whose drawn radius is
        /// <paramref name="radius"/> (already scaled by the press animation). The label's ink is centred on the shape's
        /// label spot (<see cref="KeyGeometry.LabelCentre"/>) and shrunk to fit its label circle
        /// (<see cref="KeyGeometry.LabelFitScale"/>). <paramref name="isBox"/> marks the space bar's rounded box, whose label
        /// is centred on the box itself and never shrunk. <paramref name="fontSize"/> is in the units of
        /// <see cref="OpenRT.Graphics.Fonts.FontAtlas.GetOrCreateText"/>.
        /// </summary>
        public static void DrawLabel(VeldridRenderer renderer, string label, float shapeIdx, bool isBox, Vector2 centre, float radius, float fontSize, Colour4 colour, bool bold = true)
        {
            var placed = PlaceLabel(renderer.FontAtlas, label, shapeIdx, isBox, centre, radius, fontSize, bold, drawScale: 1f);
            renderer.DrawTexturedQuad(placed.Glyph.Texture, placed.Rect, colour);
        }

        /// <summary>The texture of a key's label and the quad that draws it.</summary>
        public readonly record struct LabelPlacement(FontGlyph Glyph, Quad Rect);

        /// <summary>
        /// A key's label at the key's press animation scale <paramref name="pressScale"/>. The label is rasterised at one of the two
        /// sizes a key rests at, whichever the animation is nearer to (<see cref="KeyGeometry.LabelRaster"/>), and drawn scaled
        /// about the label's own centre for the rest of the way, so the animation's frames all ask for the same texture and
        /// none is rasterised inside a frame. A key at rest draws the unscaled texture, as <see cref="DrawLabel"/> does.
        /// </summary>
        /// <param name="restRadius">The shape's drawn radius at scale 1, in pixels.</param>
        /// <param name="labelPixels">The label size in the units of <see cref="OpenRT.Graphics.Fonts.FontAtlas.GetOrCreateText"/> at scale 1, before the space bar's reduction.</param>
        public static LabelPlacement PlaceKeyLabel(IGlyphSource glyphs, string label, float shapeIdx, bool isBox, Vector2 centre, float restRadius, float labelPixels, float pressScale, bool bold)
        {
            var (rasterScale, drawScale) = KeyGeometry.LabelRaster(pressScale);
            float fontSize = labelPixels * rasterScale * (isBox ? 0.55f : 1f);
            return PlaceLabel(glyphs, label, shapeIdx, isBox, centre, restRadius * rasterScale, fontSize, bold, drawScale);
        }

        /// <summary>
        /// <see cref="DrawLabel"/>'s placement, with <paramref name="radius"/> and <paramref name="fontSize"/> the ones the label is
        /// rasterised at and the texture drawn <paramref name="drawScale"/> times as large about the key's centre
        /// <paramref name="centre"/>: the label's target moves with the key's drawn radius, <c>radius * drawScale</c>, and the
        /// texture scales about the label's own centre, so a label keeps its place on the shrinking shape.
        /// </summary>
        public static LabelPlacement PlaceLabel(IGlyphSource glyphs, string label, float shapeIdx, bool isBox, Vector2 centre, float radius, float fontSize, bool bold, float drawScale)
        {
            var glyph = glyphs.GetOrCreateText(label, Math.Max(8f, fontSize), bold);
            if (!isBox)
            {
                var fitBox = KeyGeometry.LabelBox(label, glyph.Ink, glyph.Capital);
                float fit = KeyGeometry.LabelFitScale(fitBox.Width, fitBox.Height, radius, shapeIdx);
                // A smaller size is drawn from its own rasterisation, which stays sharp where scaling the larger one would blur.
                if (fit < 1f) glyph = glyphs.GetOrCreateText(label, Math.Max(8f, fontSize * fit), bold);
            }

            Vector2 target = isBox ? centre : KeyGeometry.LabelCentre(centre, radius * drawScale, shapeIdx);
            Vector2 origin = target - KeyGeometry.LabelCentreInTexture(KeyGeometry.LabelBox(label, glyph.Ink, glyph.Capital)) * drawScale;
            return new LabelPlacement(glyph, Quad.FromRectangle(origin.X, origin.Y, glyph.Width * drawScale, glyph.Height * drawScale));
        }

        /// <summary>
        /// A built-in skin's key look: its fill fades to the pressed colour with the key's press fade and stays a little
        /// translucent, the border's width is a fraction of the key's size, and the label takes the player's label size.
        /// </summary>
        private KeyLook BuiltInLook(SkinData skin, KeycapState state, float scale)
        {
            var colors = skin.Colors;
            Colour4 fill = Colour4.Lerp(colors.GetKeyColor(state.Key), colors.GetKeyPressedColor(state.Key), state.PressAlpha).MultiplyAlpha(0.9f);
            float keySize1080 = Math.Min(state.Size.X, state.Size.Y) / scale;
            float borderWidth = (colors.KeyBorderThickness > 0 ? 0.03f * colors.KeyBorderThickness : 0.07f) * keySize1080;
            return new KeyLook(fill, colors.GetKeyBorderColor(state.Key), borderWidth, colors.GetKeyLabelColor(state.Key, state.PressAlpha > 0.3f), skinManager.KeyLabelSize.Value);
        }

        /// <summary>Strokes the key's shape with a band <paramref name="width"/> wide whose centre line is at <paramref name="radius"/>.</summary>
        private static void DrawShapeStroke(VeldridRenderer renderer, Vector2 centre, float radius, float width, Colour4 colour, float shapeIdx)
        {
            if (width <= 0f || colour.A <= 0f) return;
            var (side, thickness) = KeyGeometry.StrokeQuad(radius, width, shapeIdx);
            renderer.DrawShape(Quad.FromRectangle(centre.X - side * 0.5f, centre.Y - side * 0.5f, side, side), colour, shapeIdx, -thickness);
        }

        /// <summary>
        /// Strokes the space bar's rounded box (corner radius 0.4 of its height) with a band <paramref name="width"/> wide
        /// whose outer edge is <paramref name="outerOffset"/> outside the box's edge.
        /// </summary>
        private static void DrawBoxStroke(VeldridRenderer renderer, Vector2 centre, Vector2 box, float outerOffset, float width, Colour4 colour)
        {
            if (width <= 0f || colour.A <= 0f) return;
            // The shader strokes a band inside its quad's edge, so the quad is the box grown to the band's outer edge.
            Vector2 outer = box + new Vector2(2f * outerOffset);
            float corner = 0.4f * box.Y + outerOffset;
            renderer.DrawRoundedBorder(Quad.FromRectangle(centre.X - outer.X * 0.5f, centre.Y - outer.Y * 0.5f, outer.X, outer.Y), colour, corner, width);
        }
    }
}
