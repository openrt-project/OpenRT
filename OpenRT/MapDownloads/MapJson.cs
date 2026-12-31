using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace OpenRT.MapDownloads
{
    /// <summary>
    /// Reads the answers of the map server. Members it does not know are ignored and kinds it does not know are kept as they are
    /// written, as <c>docs/versions/map-server.md</c> says. A missing or wrong member that the game needs throws
    /// <see cref="InvalidDataException"/> or <see cref="JsonException"/>.
    /// </summary>
    internal static class MapJson
    {
        private const int MaxDepth = 32;

        // Longer texts of a map are cut, so that no name, file or row has to hold what an answer chose to send.
        public const int MaxTitleChars = 500;
        private const int MaxNameChars = 200;
        private const int MaxWordChars = 64;
        private const int MaxLinkChars = 2048;
        private const int MaxCursorChars = 4096;
        private const int MaxCodeChars = 64;

        // No map is near it; a larger figure would run sums over.
        public const long MaxListedBytes = 1L << 40;

        public static MapPage Page(byte[] body)
        {
            var root = Root(body);
            // A cursor goes back into an address as it is, so one too long is not cut but refused.
            string? next = OptionalText(root, "next") is { Length: > MaxCursorChars } ? throw Wrong("next") : OptionalText(root, "next");
            return new MapPage(Maps(root, "maps"), next, Maps(root, "close_matches"));
        }

        public static ListedMap Map(byte[] body) => Map(Root(body));

        public static MapCounts Counts(byte[] body)
        {
            var root = Root(body);
            return new MapCounts(
                Objects(root, "modes").Select(o => new ModeCount(Text(o, "mode", MaxWordChars), Whole(o, "maps"))).ToList(),
                Objects(root, "games").Select(o => new GameCount(Text(o, "game", MaxWordChars), Whole(o, "maps"))).ToList());
        }

        /// <param name="answered">The server's time of the answer; null when it named none.</param>
        public static MapFileList Files(byte[] body, DateTimeOffset? answered)
        {
            var root = Root(body);
            var expires = Moment(root, "expires");
            var files = Objects(root, "files").Select(File).ToList();
            bool packs = (root["packs"] is JArray held && held.Count > 0) || files.Any(f => f.Pack != null);
            return new MapFileList(Whole(root, "map"), Whole(root, "version"), Text(root, "game", MaxWordChars), expires,
                answered is { } at ? expires - at : null, files, packs);
        }

        /// <summary>
        /// The <c>code</c> of a problem document (RFC 9457); null when the body is none. Only what has the form of a code is
        /// taken, because it is written to the log and an answer can repeat what was sent.
        /// </summary>
        public static string? ProblemCode(byte[] body)
        {
            try
            {
                return OptionalText(Root(body), "code") is { Length: > 0 and <= MaxCodeChars } code
                    && code.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_')
                        ? code
                        : null;
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                return null;
            }
        }

        private static MapFile File(JObject o)
        {
            string? pack = OptionalText(o, "pack");
            string? url = OptionalText(o, "url");
            Uri? address = null;
            if (url != null && !Uri.TryCreate(url, UriKind.Absolute, out address)) throw Wrong("url");
            if (pack == null && address == null) throw Wrong("url");
            return new MapFile(Text(o, "name"), Whole(o, "bytes"), Hash(o, "sha256"), address, pack);
        }

        private static List<ListedMap> Maps(JObject root, string name) => Objects(root, name).Select(Map).ToList();

        private static ListedMap Map(JObject o)
        {
            DateOnly? added = DateOnly.TryParseExact(OptionalText(o, "added"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                ? day
                : null;
            return new ListedMap(
                Whole(o, "number"),
                Whole(o, "version"),
                Text(o, "game", MaxWordChars),
                Array(o, "modes").Select(t => t is JValue { Value: string mode } ? Cut(mode, MaxWordChars) : throw Wrong("modes")).ToList(),
                Text(o, "title", MaxTitleChars),
                Text(o, "artist", MaxTitleChars),
                Text(o, "author", MaxNameChars),
                Objects(o, "credits").Select(c => new MapCredit(Text(c, "name", MaxNameChars),
                    OptionalText(c, "link") is { Length: <= MaxLinkChars } link ? link : null)).ToList(),
                Cut(OptionalText(o, "source") ?? "", MaxNameChars),
                Cut(OptionalText(o, "language") ?? "", MaxWordChars),
                o["explicit"] is JValue { Value: true },
                OptionalHash(o, "cover"),
                OptionalHash(o, "music"),
                Number(o, "preview_ms"),
                Whole(o, "length"),
                added,
                Math.Min(Whole(o, "total_bytes"), MaxListedBytes),
                Objects(o, "difficulties").Select(Difficulty).ToList());
        }

        private static ListedDifficulty Difficulty(JObject o) => new(
            Whole(o, "chart"),
            Text(o, "hash", MaxNameChars),
            Text(o, "name", MaxNameChars),
            Text(o, "mode", MaxWordChars),
            Whole(o, "notes"),
            Whole(o, "length"),
            Number(o, "overall_difficulty") ?? throw Wrong("overall_difficulty"),
            Number(o, "rating"));

        private static JObject Root(byte[] body)
        {
            using var reader = new JsonTextReader(new StreamReader(new MemoryStream(body), Encoding.UTF8))
            {
                DateParseHandling = DateParseHandling.None,
                MaxDepth = MaxDepth
            };
            return JToken.ReadFrom(reader) as JObject ?? throw new InvalidDataException("ERR_MAPS_ANSWER_INVALID: the answer is not an object");
        }

        private static InvalidDataException Wrong(string name) => new($"ERR_MAPS_ANSWER_INVALID: '{name}' is missing or of another kind");

        private static JArray Array(JObject o, string name) => o[name] as JArray ?? throw Wrong(name);

        private static IEnumerable<JObject> Objects(JObject o, string name) => Array(o, name).Select(t => t as JObject ?? throw Wrong(name));

        private static string Text(JObject o, string name) => OptionalText(o, name) ?? throw Wrong(name);

        private static string Text(JObject o, string name, int chars) => Cut(Text(o, name), chars);

        // Cut between two characters, never inside a pair of UTF-16.
        private static string Cut(string text, int chars) =>
            text.Length <= chars ? text : text[..(char.IsHighSurrogate(text[chars - 1]) ? chars - 1 : chars)];

        private static string? OptionalText(JObject o, string name) => o[name] switch
        {
            null or JValue { Type: JTokenType.Null } => null,
            JValue { Value: string text } => text,
            _ => throw Wrong(name)
        };

        // Sizes, counts and numbers of maps: none is below zero.
        private static long Whole(JObject o, string name) => o[name] is JValue { Value: long value } && value >= 0 ? value : throw Wrong(name);

        private static double? Number(JObject o, string name) => o[name] switch
        {
            null or JValue { Type: JTokenType.Null } => null,
            JValue { Value: long whole } => whole,
            JValue { Value: double number } when double.IsFinite(number) => number,
            _ => throw Wrong(name)
        };

        private static string Hash(JObject o, string name)
        {
            string hash = Text(o, name);
            return IsHash(hash) ? hash : throw Wrong(name);
        }

        private static string? OptionalHash(JObject o, string name) => o[name] is null or JValue { Type: JTokenType.Null } ? null : Hash(o, name);

        /// <summary>Whether <paramref name="text"/> is a SHA-256 as 64 lowercase hexadecimal digits.</summary>
        public static bool IsHash(string? text) => text is { Length: 64 } && text.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

        private static DateTimeOffset Moment(JObject o, string name) =>
            DateTimeOffset.TryParse(Text(o, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var moment)
                ? moment
                : throw Wrong(name);
    }
}
