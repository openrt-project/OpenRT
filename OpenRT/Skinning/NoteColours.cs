using System;
using OpenRT.Framework.Graphics;

namespace OpenRT.Skinning
{
    /// <summary>How a key is drawn: fill, border (width in pixels at 1080p), and label colour and size in pixels.</summary>
    public readonly record struct KeyLook(Colour4 Fill, Colour4 Border, float BorderWidth, Colour4 Label, float LabelSize);

    /// <summary>A key press glow: its colour and the game's blur radius in pixels at 1080p.</summary>
    public readonly record struct KeyGlow(Colour4 Colour, float BlurPx);

    /// <summary>
    /// Which colour each part of a note and key takes, in Rhythm Typer's order: a simultaneous-note colour first, then the
    /// beat-snap colour, then the skin's own colours, then a default. Callers pass the simultaneous and snap colours only
    /// when that colouring is on and applies to the note; hold fills never take either.
    /// </summary>
    public static class NoteColours
    {
        /// <summary>
        /// The key look of a skin with Rhythm Typer's custom-skin colours (<see cref="SkinColors.UsesCustomColours"/>), or
        /// null for a skin with per-key colours. A pressed key keeps the normal look when the pressed colour is fully
        /// transparent, which is how the game's custom skin turns the pressed state off. <paramref name="labelSize"/> replaces
        /// the skin's own label size (the player's setting draws every look); a pressed label is 2 px larger either way.
        /// </summary>
        public static KeyLook? CustomKey(SkinColors c, bool pressed, float? labelSize = null)
        {
            if (!c.UsesCustomColours) return null;
            var border = Colour4.FromObject(c.KeyBorderColor, new Colour4((byte)71, (byte)71, (byte)91));
            float size = labelSize ?? c.KeyLabelSize ?? CustomSkinDefaults.LabelSize;
            if (pressed && HasPressedLook(c))
            {
                return new KeyLook(
                    Colour4.FromObject(c.KeyPressedColor, new Colour4((byte)59, (byte)130, (byte)246)),
                    border,
                    c.KeyBorderThickness,
                    Colour4.FromObject(c.KeyLabelPressedColor, Colour4.White),
                    size + 2f);
            }
            return new KeyLook(
                Colour4.FromObject(c.KeyColor, new Colour4((byte)31, (byte)31, (byte)51)),
                border,
                c.KeyBorderThickness,
                Colour4.FromObject(c.KeyLabelColor, new Colour4((byte)226, (byte)232, (byte)240)),
                size);
        }

        /// <summary>The label size setting's starting value, and the size of a built-in skin whose labelSize is zero, in pixels at 1080p.</summary>
        public const float BuiltInLabelSize = 32f;

        /// <summary>
        /// The label size the file of <paramref name="skin"/> sets for the key look the skin draws with: the field its look
        /// reads, or that look's default. Choosing a skin copies it into the player's label size setting.
        /// </summary>
        public static float LabelSizeOf(SkinData skin)
        {
            var c = skin.Colors;
            if (!skin.IsBuiltIn && c.UsesOrtsKeyLook) return c.LabelSize;
            if (!skin.IsBuiltIn && c.UsesCustomColours) return c.KeyLabelSize ?? CustomSkinDefaults.LabelSize;
            if (c.LabelSize > 0f) return c.LabelSize;
            return skin.IsBuiltIn ? BuiltInLabelSize : LegacyLabelSize;
        }

        /// <summary>The fill of a legacy key with no colour of its own (Rhythm Typer's hard-coded default).</summary>
        public static readonly Colour4 LegacyKeyFill = new((byte)0x2a, (byte)0x2a, (byte)0x3e);

        /// <summary>The fill of a pressed legacy key with no colour of its own.</summary>
        public static readonly Colour4 LegacyKeyPressed = new((byte)0x63, (byte)0x66, (byte)0xf1);

        /// <summary>The border of a legacy key with no colour of its own.</summary>
        public static readonly Colour4 LegacyKeyBorder = new((byte)0x44, (byte)0x44, (byte)0x44);

        /// <summary>The label size of a legacy skin that sets none (or zero), in pixels at 1080p.</summary>
        public const float LegacyLabelSize = 18f;

        /// <summary>
        /// The key look of a skin with per-key colours, Rhythm Typer's legacy path (its .rts folder skins). The fill is the
        /// key's entry in keyColors, the border its entry in keyBorderColors then the skin's border, and the label its entry
        /// in keyLabelColors then the skin's label. A pressed key takes keyPressedColors, then keyPressedColor, and keeps
        /// every other part of the normal look: the game has no separate pressed border, label colour or label size here.
        /// <paramref name="labelSize"/> replaces the skin's own label size.
        /// </summary>
        public static KeyLook LegacyKey(SkinColors c, string key, bool pressed, float? labelSize = null)
        {
            Colour4 fill = Colour4.FromObject(Lookup(c.KeyColors, key), LegacyKeyFill);
            if (pressed)
            {
                object? pressedColour = Lookup(c.KeyPressedColors, key) ?? c.KeyPressedColor;
                fill = Colour4.FromObject(pressedColour, LegacyKeyPressed);
            }

            Colour4 border = Colour4.FromObject(Lookup(c.KeyBorderColors, key) ?? c.Border, LegacyKeyBorder);
            Colour4 label = Colour4.FromObject(Lookup(c.KeyLabelColors, key) ?? c.Label, Colour4.White);
            return new KeyLook(fill, border, c.KeyBorderThickness, label, labelSize ?? (c.LabelSize > 0f ? c.LabelSize : LegacyLabelSize));
        }

        /// <summary>
        /// The key look of an <c>.orts</c> skin (<c>docs/formats/orts.md</c>): per-key overrides take precedence over base
        /// colours; a fully transparent <see cref="SkinColors.KeyPressedColor"/> suppresses the pressed look completely; a
        /// per-key label colour applies both at rest and pressed, else <see cref="SkinColors.Label"/> at rest and
        /// <see cref="SkinColors.KeyLabelPressedColor"/> when pressed; pressed label size uses
        /// <see cref="SkinColors.KeyLabelPressedSize"/> when set, else rest size + 2 px.
        /// </summary>
        public static KeyLook OrtsKey(SkinColors c, string key, bool pressed, float? labelSize = null)
        {
            bool showPressed = pressed && HasPressedLook(c);
            Colour4 fill = showPressed
                ? Colour4.FromObject(Lookup(c.KeyPressedColors, key) ?? c.KeyPressedColor, c.KeyPressed)
                : Colour4.FromObject(Lookup(c.KeyColors, key) ?? c.KeyColor, c.KeyDefault);
            Colour4 border = Colour4.FromObject(Lookup(c.KeyBorderColors, key) ?? c.Border ?? c.KeyBorderColor, LegacyKeyBorder);
            Colour4 label = Lookup(c.KeyLabelColors, key) is { } perKeyLabel
                ? Colour4.FromObject(perKeyLabel, Colour4.White)
                : showPressed
                    ? Colour4.FromObject(c.KeyLabelPressedColor ?? c.Label ?? c.KeyLabelColor, Colour4.White)
                    : Colour4.FromObject(c.Label ?? c.KeyLabelColor, Colour4.White);
            float restSize = labelSize ?? c.LabelSize;
            float pressedDelta = c.KeyLabelPressedSize is float explicitPressed ? explicitPressed - c.LabelSize : 2f;
            float size = showPressed ? Math.Max(0f, restSize + pressedDelta) : restSize;
            return new KeyLook(fill, border, c.KeyBorderThickness, label, size);
        }

        /// <summary>
        /// The key look a skin draws with, or null for one of OpenRT's built-in skins, whose keys keep their own look. An
        /// <c>.orts</c> skin draws as <see cref="OrtsKey"/>; a skin with the game's custom-skin colours draws as
        /// <see cref="CustomKey"/>; any other skin from a folder or archive draws as <see cref="LegacyKey"/>.
        /// <paramref name="labelSize"/> is the player's label size setting, which replaces the skin's own size.
        /// </summary>
        public static KeyLook? KeyFor(SkinData skin, string key, bool pressed, float? labelSize = null)
        {
            if (skin.IsBuiltIn) return null;
            if (skin.Colors.UsesOrtsKeyLook) return OrtsKey(skin.Colors, key, pressed, labelSize);
            return CustomKey(skin.Colors, pressed, labelSize) ?? LegacyKey(skin.Colors, key, pressed, labelSize);
        }

        /// <summary>The glow of the game's default skin.</summary>
        public static readonly Colour4 DefaultGlowColour = new((byte)0x3b, (byte)0x82, (byte)0xf6);

        /// <summary>
        /// The glow of a pressed key at the player's key press glow setting (<paramref name="pressGlowPercent"/>, 0-100), or
        /// null for none. An <c>.orts</c> or custom-colour skin glows in its pressed colour, with a blur that follows that
        /// colour's alpha; a built-in skin glows in the accent when it follows the player's (<see cref="SkinData.FollowsAccent"/>)
        /// and as the game's default skin does otherwise; a legacy per-key skin has no press glow.
        /// </summary>
        public static KeyGlow? PressGlow(SkinData skin, float pressGlowPercent)
        {
            float setting = Math.Clamp(pressGlowPercent, 0f, 100f) / 100f;
            KeyGlow glow;
            if (skin.Colors.UsesOrtsKeyLook || skin.Colors.UsesCustomColours)
            {
                Colour4 pressed = Colour4.FromObject(skin.Colors.KeyPressedColor, new Colour4((byte)59, (byte)130, (byte)246));
                glow = new KeyGlow(pressed, 75f * pressed.A * setting);
            }
            else if (skin.IsBuiltIn)
            {
                glow = new KeyGlow(skin.FollowsAccent ? skin.Colors.Accent : DefaultGlowColour, 75f * setting);
            }
            else
            {
                return null;
            }
            return glow.BlurPx > 0f ? glow : null;
        }

        /// <summary>False for a custom-colour or <c>.orts</c> skin whose pressed colour is fully transparent.</summary>
        public static bool HasPressedLook(SkinColors c) =>
            (!c.UsesCustomColours && !c.UsesOrtsKeyLook)
            || c.KeyPressedColor == null
            || Colour4.FromObject(c.KeyPressedColor, Colour4.White).A > 0f;

        /// <summary>A tap or catch note's approach ring.</summary>
        public static Colour4 TapRing(SkinColors c, string key, Colour4? simultaneous, Colour4? snap) =>
            simultaneous ?? snap ?? SkinApproach(c, key);

        /// <summary>
        /// A hold's start or end ring: the skin's hold colour, falling back to its approach colour. Rings never take the
        /// held colour; only the fill changes while the key is held, as in the game.
        /// </summary>
        public static Colour4 HoldRing(SkinColors c, string key, Colour4? simultaneous, Colour4? snap) =>
            simultaneous ?? snap ?? SkinHold(c, key, active: false) ?? SkinApproach(c, key);

        /// <summary>
        /// The glow a hit leaves on its key. The game's order is the simultaneous glow colour (only when its alpha is above
        /// zero), then the snap colour, then the note's ring colour: a hold's ring for a <paramref name="hold"/>, else the
        /// tap ring.
        /// </summary>
        /// <remarks>
        /// OpenRT keeps one simultaneous colour, so <paramref name="simultaneous"/> is the simultaneous note colour (player
        /// setting or skin override) where the game reads a separate simultaneous glow colour; a note colour with no alpha
        /// is skipped for the glow just as the game skips a transparent glow colour.
        /// </remarks>
        public static Colour4 HitGlow(SkinColors c, string key, bool hold, Colour4? simultaneous, Colour4? snap)
        {
            if (simultaneous is { A: > 0f } glow) return glow;
            return hold ? HoldRing(c, key, null, snap) : TapRing(c, key, null, snap);
        }

        /// <summary>
        /// A hold's fill, before the skin's hold opacity: the simultaneous colour when both its ends are simultaneous
        /// notes (<paramref name="bothEndsSimultaneous"/>), otherwise the skin's hold colour, falling back to its accent at
        /// the game's default fill opacity (60%, or 80% while held).
        /// </summary>
        public static Colour4 HoldFill(SkinColors c, string key, bool active, Colour4? bothEndsSimultaneous) =>
            bothEndsSimultaneous ?? SkinHold(c, key, active) ?? c.Accent.MultiplyAlpha(active ? 0.8f : 0.6f);

        /// <summary>
        /// The skin's approach colour for <paramref name="key"/>: its per-key colour, the legacy approachCircle, the
        /// custom-skin approachCircleColor, then the skin's accent.
        /// </summary>
        public static Colour4 SkinApproach(SkinColors c, string key)
        {
            if (Lookup(c.KeyApproachCircles, key) is { } perKey) return Colour4.FromObject(perKey, c.Accent);
            return Colour4.FromObject(c.ApproachCircle ?? c.ApproachCircleColor, c.Accent);
        }

        /// <summary>The skin's hold colour for <paramref name="key"/>, or null when the skin defines none.</summary>
        public static Colour4? SkinHold(SkinColors c, string key, bool active)
        {
            // The game reads a key's held colour only beside that key's own hold colour.
            object? colour = Lookup(c.KeyHoldNotes, key) is { } perKey
                ? (active ? Lookup(c.KeyHoldNotesActive, key) : null) ?? perKey
                : Lookup(c.KeyApproachCircles, key)
                    ?? (active ? c.HoldNoteActive ?? c.HoldNoteActiveColor : null)
                    ?? c.HoldNote ?? c.HoldNoteColor ?? c.HoldNoteBorderColor;
            return colour == null ? null : Colour4.FromObject(colour, c.Accent);
        }

        private static object? Lookup(System.Collections.Generic.Dictionary<string, object> map, string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (map.TryGetValue(key, out var value)) return value;
            if (key == " " && map.TryGetValue("space", out var spaceValue)) return spaceValue;
            return null;
        }
    }
}
