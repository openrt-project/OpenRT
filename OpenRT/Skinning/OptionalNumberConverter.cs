using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace OpenRT.Skinning
{
    /// <summary>
    /// Reads an optional number of a skin file. A value that is not a finite number (text, a list, an object) is dropped with a
    /// warning and leaves the field unset, so one bad value does not make the whole skin unreadable and the field falls back to
    /// its default.
    /// </summary>
    public sealed class OptionalNumberConverter : JsonConverter<float?>
    {
        public override float? ReadJson(JsonReader reader, Type objectType, float? existingValue, bool hasExistingValue, JsonSerializer serializer)
        {
            // Loading the whole token also skips a list or object value, so the reader stays in step with the rest of the file.
            var token = JToken.Load(reader);
            if (token.Type is JTokenType.Integer or JTokenType.Float)
            {
                double value = token.Value<double>();
                if (!double.IsNaN(value) && !double.IsInfinity(value)) return (float)value;
            }

            if (token.Type != JTokenType.Null)
                Console.WriteLine($"[WARN] ERR_SKIN_NUMBER_IGNORED: {token.Path} is {token.Type.ToString().ToLowerInvariant()}, not a number; the field keeps its default");
            return null;
        }

        public override void WriteJson(JsonWriter writer, float? value, JsonSerializer serializer)
        {
            if (value is float number) writer.WriteValue(number);
            else writer.WriteNull();
        }
    }
}
