using System;
using OpenRT.Framework.Graphics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// Reads a colour the way skin.json writes them ("#RRGGBB", "#RRGGBBAA" or {r, g, b, a}) and
    /// writes "#RRGGBBAA".
    /// </summary>
    public class Colour4JsonConverter : JsonConverter<Colour4>
    {
        public override Colour4 ReadJson(JsonReader reader, Type objectType, Colour4 existingValue, bool hasExistingValue, JsonSerializer serializer)
        {
            var token = JToken.Load(reader);
            return token.Type switch
            {
                JTokenType.String => Colour4.FromHex(token.Value<string>() ?? ""),
                JTokenType.Object => Colour4.FromObject(token, existingValue),
                _ => throw new JsonSerializationException($"ERR_UI_SKIN_COLOUR_INVALID: expected a hex string or {{r, g, b, a}} at {token.Path}")
            };
        }

        public override void WriteJson(JsonWriter writer, Colour4 value, JsonSerializer serializer)
        {
            static int Byte(float channel) => (int)Math.Round(Math.Clamp(channel, 0f, 1f) * 255f);
            writer.WriteValue($"#{Byte(value.R):X2}{Byte(value.G):X2}{Byte(value.B):X2}{Byte(value.A):X2}");
        }
    }
}
