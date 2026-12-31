using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace OpenRT.Beatmaps
{
    /// <summary>
    /// Reads the JSON of a Rhythm Typer map so that a map read in place and its converted copy hold the same notes: a name
    /// counts only in its own spelling, and of a name that stands twice the last counts. <see cref="RtmTextConverter"/> and
    /// <see cref="RtmSwitchConverter"/> say what counts as a text and as a switch.
    /// </summary>
    internal static class RtmJson
    {
        private static readonly JsonSerializerSettings Settings = new()
        {
            // A property a file sets to null keeps its default, as one the file leaves out does. What decides about a note
            // says otherwise itself, because there a null takes back an earlier value of the same name.
            NullValueHandling = NullValueHandling.Ignore,
            // Otherwise a second list of the same name is added to the first.
            ObjectCreationHandling = ObjectCreationHandling.Replace,
            // Otherwise a text that looks like a date is one.
            DateParseHandling = DateParseHandling.None,
            // Otherwise a file that goes on after its end is read up to there, while the converter refuses it.
            CheckAdditionalContent = true
        };

        public static T? Read<T>(TextReader text)
        {
            var serializer = JsonSerializer.CreateDefault(Settings);
            using var json = new ExactNamesReader(text, NamesOf(serializer.ContractResolver, typeof(T)));
            return serializer.Deserialize<T>(json);
        }

        // Every name the type and the types in it state for JSON.
        private static HashSet<string> NamesOf(IContractResolver contracts, Type type)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<Type>();
            var open = new Stack<Type>();
            open.Push(type);
            // A difficulty file can carry its own timingPoints array as a raw JToken; keep TimingPoint's exact keys intact.
            if (type == typeof(BeatmapDifficulty)) open.Push(typeof(TimingPoint));
            while (open.TryPop(out Type? next))
            {
                if (!seen.Add(next)) continue;
                switch (contracts.ResolveContract(next))
                {
                    case JsonArrayContract { CollectionItemType: { } item }:
                        open.Push(item);
                        break;
                    case JsonObjectContract contract:
                        foreach (JsonProperty property in contract.Properties)
                        {
                            if (!property.HasMemberAttribute || property.PropertyName is null) continue;
                            names.Add(property.PropertyName);
                            if (property.PropertyType != null) open.Push(property.PropertyType);
                        }
                        break;
                }
            }
            return names;
        }

        // The serializer falls back to a property whose name differs only in case. A name it must not match gets a
        // character that no property has. It also hands a comment before a value to the converter of the property, which
        // takes it for the value.
        private sealed class ExactNamesReader : JsonTextReader
        {
            private readonly HashSet<string> names;

            public ExactNamesReader(TextReader text, HashSet<string> names)
                : base(text) => this.names = names;

            public override bool Read()
            {
                do
                {
                    if (!base.Read()) return false;
                }
                while (TokenType == JsonToken.Comment);
                if (TokenType == JsonToken.PropertyName && Value is string name && !names.Contains(name))
                    SetToken(JsonToken.PropertyName, "\0" + name);
                return true;
            }
        }
    }

    /// <summary>Reads a text. Any other value is an empty text, not the text of the value.</summary>
    internal sealed class RtmTextConverter : JsonConverter
    {
        public override bool CanWrite => false;

        public override bool CanConvert(Type objectType) => objectType == typeof(string);

        public override object ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.String && reader.Value is string text) return text;
            reader.Skip();
            return "";
        }

        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer) => throw new NotSupportedException();
    }

    /// <summary>
    /// Reads a time of a typing section, 0 where it is null. Maps have empty sections with null for a time, which are never
    /// typed and must not cost the chart.
    /// </summary>
    internal sealed class RtmSectionTimeConverter : JsonConverter
    {
        private static readonly ChartMillisecondsConverter Times = new();

        public override bool CanConvert(Type objectType) => objectType == typeof(TimeSpan);

        public override object? ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer) =>
            reader.TokenType == JsonToken.Null ? TimeSpan.Zero : Times.ReadJson(reader, objectType, existingValue, serializer);

        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer) =>
            Times.WriteJson(writer, value, serializer);
    }

    /// <summary>
    /// Reads a switch as Rhythm Typer does, by the rules of JavaScript: everything sets it but false, null, 0 and an empty text.
    /// </summary>
    internal sealed class RtmSwitchConverter : JsonConverter
    {
        public override bool CanWrite => false;

        public override bool CanConvert(Type objectType) => objectType == typeof(bool);

        public override object ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer)
        {
            bool isSet = reader.Value switch
            {
                bool value => value,
                long number => number != 0,
                BigInteger number => !number.IsZero,
                double number => number != 0.0,
                string text => text.Length > 0,
                _ => reader.TokenType is JsonToken.StartObject or JsonToken.StartArray
            };
            reader.Skip();
            return isSet;
        }

        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer) => throw new NotSupportedException();
    }
}
