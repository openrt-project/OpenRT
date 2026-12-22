using System;
using System.Globalization;
using System.Numerics;
using Newtonsoft.Json;

namespace OpenRT.Beatmaps
{
    /// <summary>
    /// Chart times are <see cref="TimeSpan"/>s: whole ticks of 100 ns. Charts store milliseconds (or seconds) as
    /// integers or fractions, so every time is rounded exactly once, to the nearest tick, when the chart is read,
    /// and the rest of the client works on exact values.
    /// </summary>
    public static class ChartTime
    {
        /// <summary>
        /// Largest magnitude of a chart time in ticks (about 7,300 years). A quarter of the range of <see cref="TimeSpan"/>,
        /// so a sum or difference of up to four chart times, such as a start plus a duration plus two offsets, cannot overflow.
        /// Rhythm Typer loads charts with times far beyond this, and they are clamped to it rather than rejected.
        /// </summary>
        public const long MaxMagnitudeTicks = long.MaxValue / 4;

        /// <summary>Largest magnitude of a chart time.</summary>
        public static readonly TimeSpan MaxMagnitude = TimeSpan.FromTicks(MaxMagnitudeTicks);

        // The cap as a double rounds up to 2^61, so a rounded double at or above it is outside the cap.
        private const double MaxMagnitudeTicksAsDouble = MaxMagnitudeTicks;

        private const long MaxMagnitudeMilliseconds = MaxMagnitudeTicks / TimeSpan.TicksPerMillisecond;

        /// <summary>
        /// Milliseconds converted to the nearest tick, halves away from zero. A magnitude above <see cref="MaxMagnitude"/>,
        /// including infinity, is clamped to it.
        /// </summary>
        /// <exception cref="OverflowException">The value is NaN.</exception>
        public static TimeSpan FromMilliseconds(double milliseconds)
        {
            if (double.IsNaN(milliseconds)) throw new OverflowException("ERR_CHART_TIME_NAN: a chart time cannot be NaN.");

            // Whole milliseconds convert in integer arithmetic: a double product loses ticks beyond 2^53.
            if (Math.Abs(milliseconds) <= MaxMagnitudeMilliseconds && milliseconds == Math.Floor(milliseconds))
                return TimeSpan.FromTicks((long)milliseconds * TimeSpan.TicksPerMillisecond);

            return FromTicks(milliseconds * TimeSpan.TicksPerMillisecond);
        }

        /// <summary>A whole number of milliseconds, clamped to <see cref="MaxMagnitude"/>.</summary>
        public static TimeSpan FromMilliseconds(long milliseconds)
        {
            if (milliseconds > MaxMagnitudeMilliseconds) return MaxMagnitude;
            if (milliseconds < -MaxMagnitudeMilliseconds) return -MaxMagnitude;
            return TimeSpan.FromTicks(milliseconds * TimeSpan.TicksPerMillisecond);
        }

        /// <summary>
        /// Seconds converted to the nearest tick, halves away from zero. A magnitude above <see cref="MaxMagnitude"/>,
        /// including infinity, is clamped to it.
        /// </summary>
        /// <exception cref="OverflowException">The value is NaN.</exception>
        public static TimeSpan FromSeconds(double seconds)
        {
            if (double.IsNaN(seconds)) throw new OverflowException("ERR_CHART_TIME_NAN: a chart time cannot be NaN.");
            return FromTicks(seconds * TimeSpan.TicksPerSecond);
        }

        /// <summary>An integer literal beyond a long, clamped to <see cref="MaxMagnitude"/> by its sign.</summary>
        public static TimeSpan FromMilliseconds(BigInteger milliseconds)
        {
            if (milliseconds > MaxMagnitudeMilliseconds) return MaxMagnitude;
            if (milliseconds < -MaxMagnitudeMilliseconds) return -MaxMagnitude;
            return FromMilliseconds((long)milliseconds);
        }

        private static TimeSpan FromTicks(double ticks)
        {
            double rounded = Math.Round(ticks, MidpointRounding.AwayFromZero);
            if (rounded >= MaxMagnitudeTicksAsDouble) return MaxMagnitude;
            if (rounded <= -MaxMagnitudeTicksAsDouble) return -MaxMagnitude;
            return TimeSpan.FromTicks((long)rounded);
        }

        /// <summary>
        /// The time in milliseconds as a double: its ticks divided by the ticks in a millisecond, the same double a JSON
        /// parser reads for the number of milliseconds the tick count stands for. Rating code reads chart times through this.
        /// </summary>
        public static double ToMilliseconds(TimeSpan time) => time.Ticks / (double)TimeSpan.TicksPerMillisecond;

        /// <summary>The time in seconds as a double: <see cref="ToMilliseconds"/> divided by 1000, as the reference rating tools convert.</summary>
        public static double ToSeconds(TimeSpan time) => ToMilliseconds(time) / 1000.0;

        /// <summary>The time in whole seconds, rounded to the nearest (ties to even) and limited to the range of an int.</summary>
        public static int ToWholeSeconds(TimeSpan time) =>
            (int)Math.Clamp(Math.Round(time.TotalSeconds), int.MinValue, int.MaxValue);

        /// <summary>The earlier of two times.</summary>
        public static TimeSpan Min(TimeSpan a, TimeSpan b) => a <= b ? a : b;

        /// <summary>The later of two times.</summary>
        public static TimeSpan Max(TimeSpan a, TimeSpan b) => a >= b ? a : b;

        /// <summary>The time as JSON text in milliseconds: exact, with a fraction of at most four digits.</summary>
        internal static string FormatMilliseconds(TimeSpan time)
        {
            long ticks = time.Ticks;
            long whole = Math.DivRem(Math.Abs(ticks), TimeSpan.TicksPerMillisecond, out long fraction);
            string sign = ticks < 0 ? "-" : "";
            return fraction == 0
                ? sign + whole.ToString(CultureInfo.InvariantCulture)
                : sign + whole.ToString(CultureInfo.InvariantCulture) + "." + fraction.ToString("D4", CultureInfo.InvariantCulture).TrimEnd('0');
        }
    }

    /// <summary>
    /// Reads a chart time written as a JSON number (integer, fractional or beyond a long) or numeric string, in
    /// milliseconds, into a <see cref="TimeSpan"/> with <see cref="ChartTime"/>: magnitudes beyond
    /// <see cref="ChartTime.MaxMagnitude"/> are clamped. Applies to <see cref="TimeSpan"/> and <see cref="Nullable{TimeSpan}"/>.
    /// Writes exact decimal milliseconds. Whole milliseconds read back exactly at any magnitude; a fractional time reads
    /// back to the same tick below 2^50 ticks (about 3.5 years), because the reader parses through a double.
    /// </summary>
    public sealed class ChartMillisecondsConverter : JsonConverter
    {
        public override bool CanConvert(Type objectType) => objectType == typeof(TimeSpan) || objectType == typeof(TimeSpan?);

        public override object? ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null)
            {
                if (objectType == typeof(TimeSpan?)) return null;
                throw new JsonSerializationException($"ERR_CHART_TIME_NULL: a chart time cannot be null (path '{reader.Path}').");
            }

            try
            {
                switch (reader.TokenType)
                {
                    case JsonToken.Integer when reader.Value is long whole:
                        return ChartTime.FromMilliseconds(whole);
                    case JsonToken.Integer when reader.Value is BigInteger big:
                        return ChartTime.FromMilliseconds(big);
                    case JsonToken.Integer:
                    case JsonToken.Float:
                        return ChartTime.FromMilliseconds(Convert.ToDouble(reader.Value, CultureInfo.InvariantCulture));
                    case JsonToken.String when double.TryParse((string?)reader.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed):
                        return ChartTime.FromMilliseconds(parsed);
                    default:
                        throw new JsonSerializationException($"ERR_CHART_TIME_INVALID: expected a number of milliseconds, found {reader.TokenType} (path '{reader.Path}').");
                }
            }
            catch (OverflowException)
            {
                throw new JsonSerializationException($"ERR_CHART_TIME_NAN: a chart time cannot be NaN (path '{reader.Path}').");
            }
        }

        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer)
        {
            if (value is TimeSpan time) writer.WriteRawValue(ChartTime.FormatMilliseconds(time));
            else writer.WriteNull();
        }
    }
}
