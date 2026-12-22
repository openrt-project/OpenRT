using System;
using System.Numerics;

namespace OpenRT.Framework.Graphics
{
    [Flags]
    public enum Anchor
    {
        TopLeft = 0,
        TopCentre = 1,
        TopRight = 2,

        CentreLeft = 4,
        Centre = 5,
        CentreRight = 6,

        BottomLeft = 8,
        BottomCentre = 9,
        BottomRight = 10,

        Custom = 16
    }

    [Flags]
    public enum Axes
    {
        None = 0,
        X = 1,
        Y = 2,
        Both = X | Y
    }

    public readonly struct MarginPadding : IEquatable<MarginPadding>
    {
        public readonly float Top;
        public readonly float Left;
        public readonly float Bottom;
        public readonly float Right;

        public MarginPadding(float all)
        {
            Top = Left = Bottom = Right = all;
        }

        public MarginPadding(float vertical, float horizontal)
        {
            Top = Bottom = vertical;
            Left = Right = horizontal;
        }

        public MarginPadding(float top, float right, float bottom, float left)
        {
            Top = top;
            Right = right;
            Bottom = bottom;
            Left = left;
        }

        public float TotalHorizontal => Left + Right;
        public float TotalVertical => Top + Bottom;

        public bool Equals(MarginPadding other) =>
            Top.Equals(other.Top) && Left.Equals(other.Left) && Bottom.Equals(other.Bottom) && Right.Equals(other.Right);

        public override bool Equals(object? obj) => obj is MarginPadding other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Top, Left, Bottom, Right);
    }

    public readonly struct Colour4 : IEquatable<Colour4>
    {
        public readonly float R;
        public readonly float G;
        public readonly float B;
        public readonly float A;

        public Colour4(float r, float g, float b, float a = 1.0f)
        {
            R = r;
            G = g;
            B = b;
            A = a;
        }

        public Colour4(byte r, byte g, byte b, byte a = 255)
        {
            R = r / 255f;
            G = g / 255f;
            B = b / 255f;
            A = a / 255f;
        }

        public static readonly Colour4 White = new(1f, 1f, 1f, 1f);
        public static readonly Colour4 Black = new(0f, 0f, 0f, 1f);
        public static readonly Colour4 Transparent = new(0f, 0f, 0f, 0f);
        public static readonly Colour4 Red = new(1f, 0.2f, 0.2f, 1f);
        public static readonly Colour4 Green = new(0.2f, 0.9f, 0.3f, 1f);
        public static readonly Colour4 Blue = new(0.2f, 0.5f, 1f, 1f);
        public static readonly Colour4 Yellow = new(1f, 0.9f, 0.2f, 1f);
        public static readonly Colour4 Purple = new(0.55f, 0.36f, 0.96f, 1f); // #8B5CF6

        public Colour4 MultiplyAlpha(float alpha) => new(R, G, B, A * alpha);

        /// <summary>
        /// Reads "#RRGGBB", "#RRGGBBAA", "#RGB" or a CSS "rgb(r, g, b)" / "rgba(r, g, b, a)" colour (channels 0-255, alpha
        /// 0-1), the forms Rhythm Typer skins use. Anything else is white.
        /// </summary>
        public static Colour4 FromHex(string hex)
        {
            hex = hex.Trim();
            if (hex.StartsWith("rgb", StringComparison.OrdinalIgnoreCase)) return FromCss(hex);
            hex = hex.TrimStart('#');
            // A word such as "orange" or a snap table's "global" is six letters long; only hex digits are parsed.
            foreach (char ch in hex)
                if (!Uri.IsHexDigit(ch)) return White;
            if (hex.Length == 3) hex = new string(new[] { hex[0], hex[0], hex[1], hex[1], hex[2], hex[2] });
            if (hex.Length is not (6 or 8)) return White;
            byte r = Convert.ToByte(hex.Substring(0, 2), 16);
            byte g = Convert.ToByte(hex.Substring(2, 2), 16);
            byte b = Convert.ToByte(hex.Substring(4, 2), 16);
            byte a = hex.Length == 8 ? Convert.ToByte(hex.Substring(6, 2), 16) : (byte)255;
            return new Colour4(r, g, b, a);
        }

        private static Colour4 FromCss(string css)
        {
            int open = css.IndexOf('('), close = css.LastIndexOf(')');
            if (open < 0 || close <= open) return White;
            var parts = css.Substring(open + 1, close - open - 1).Split(',');
            if (parts.Length is not (3 or 4)) return White;
            var channels = new float[4] { 0f, 0f, 0f, 1f };
            for (int i = 0; i < parts.Length; i++)
            {
                if (!float.TryParse(parts[i].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out channels[i]))
                    return White;
            }
            return new Colour4(
                Math.Clamp(channels[0] / 255f, 0f, 1f),
                Math.Clamp(channels[1] / 255f, 0f, 1f),
                Math.Clamp(channels[2] / 255f, 0f, 1f),
                Math.Clamp(channels[3], 0f, 1f));
        }

        /// <summary>
        /// Reads a skin colour: a string (see <see cref="FromHex"/>) or an object {r, g, b, a} with channels 0-255 and alpha
        /// 0-1, as Rhythm Typer writes them. Anything else, an object with a channel that is no number among it, gives
        /// <paramref name="fallback"/>.
        /// </summary>
        public static Colour4 FromObject(object? obj, Colour4 fallback)
        {
            if (obj == null) return fallback;
            if (obj is string str) return FromHex(str);
            if (obj is Newtonsoft.Json.Linq.JObject jobj)
            {
                // Channels are always 0-255: a near-black {r:1, g:1, b:1} must not read as white.
                if (!TryChannel(jobj["r"], 255f, out float red) || !TryChannel(jobj["g"], 255f, out float green)
                    || !TryChannel(jobj["b"], 255f, out float blue) || !TryChannel(jobj["a"], 1f, out float a))
                    return fallback;
                float r = red / 255f, g = green / 255f, b = blue / 255f;
                return new Colour4(Math.Clamp(r, 0f, 1f), Math.Clamp(g, 0f, 1f), Math.Clamp(b, 0f, 1f), Math.Clamp(a, 0f, 1f));
            }
            if (obj is System.Text.Json.JsonElement elem)
            {
                if (elem.ValueKind == System.Text.Json.JsonValueKind.String)
                {
                    return FromHex(elem.GetString() ?? "");
                }
                if (elem.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    if (!TryChannel(elem, "r", 255f, out float red) || !TryChannel(elem, "g", 255f, out float green)
                        || !TryChannel(elem, "b", 255f, out float blue) || !TryChannel(elem, "a", 1f, out float a))
                        return fallback;
                    float r = red / 255f, g = green / 255f, b = blue / 255f;
                    return new Colour4(Math.Clamp(r, 0f, 1f), Math.Clamp(g, 0f, 1f), Math.Clamp(b, 0f, 1f), Math.Clamp(a, 0f, 1f));
                }
            }
            return fallback;
        }

        // A channel that is left out takes its default; one that is no number is refused.
        private static bool TryChannel(Newtonsoft.Json.Linq.JToken? token, float missing, out float value)
        {
            value = missing;
            if (token == null) return true;
            if (token.Type is not (Newtonsoft.Json.Linq.JTokenType.Integer or Newtonsoft.Json.Linq.JTokenType.Float)) return false;
            value = (float)token;
            return true;
        }

        private static bool TryChannel(System.Text.Json.JsonElement color, string name, float missing, out float value)
        {
            value = missing;
            if (!color.TryGetProperty(name, out var channel)) return true;
            return channel.ValueKind == System.Text.Json.JsonValueKind.Number && channel.TryGetSingle(out value);
        }

        public static Colour4 Lerp(Colour4 a, Colour4 b, float t)
        {
            t = Math.Clamp(t, 0f, 1f);
            return new Colour4(
                a.R + (b.R - a.R) * t,
                a.G + (b.G - a.G) * t,
                a.B + (b.B - a.B) * t,
                a.A + (b.A - a.A) * t
            );
        }

        public static Colour4 FromRgbaUInt(uint rgba) => new(
            (byte)((rgba >> 24) & 0xFF),
            (byte)((rgba >> 16) & 0xFF),
            (byte)((rgba >> 8) & 0xFF),
            (byte)(rgba & 0xFF));

        public Vector4 ToVector4() => new(R, G, B, A);

        public bool Equals(Colour4 other) => R == other.R && G == other.G && B == other.B && A == other.A;
        public override bool Equals(object? obj) => obj is Colour4 other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(R, G, B, A);

        public static bool operator ==(Colour4 left, Colour4 right) => left.Equals(right);
        public static bool operator !=(Colour4 left, Colour4 right) => !left.Equals(right);
    }

    public readonly struct Quad
    {
        public readonly Vector2 TopLeft;
        public readonly Vector2 TopRight;
        public readonly Vector2 BottomLeft;
        public readonly Vector2 BottomRight;

        public Quad(Vector2 tl, Vector2 tr, Vector2 bl, Vector2 br)
        {
            TopLeft = tl;
            TopRight = tr;
            BottomLeft = bl;
            BottomRight = br;
        }

        public static Quad FromRectangle(float x, float y, float width, float height)
        {
            return new Quad(
                new Vector2(x, y),
                new Vector2(x + width, y),
                new Vector2(x, y + height),
                new Vector2(x + width, y + height)
            );
        }

        public Quad Transform(Matrix3x2 matrix) => new(
            Vector2.Transform(TopLeft, matrix),
            Vector2.Transform(TopRight, matrix),
            Vector2.Transform(BottomLeft, matrix),
            Vector2.Transform(BottomRight, matrix));

        public float Width => Math.Abs(TopRight.X - TopLeft.X);
        public float Height => Math.Abs(BottomLeft.Y - TopLeft.Y);
    }
}
