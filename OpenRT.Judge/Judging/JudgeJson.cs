using System.Buffers;
using System.Text.Json;
using OpenRT.Gameplay.Scoring;
using OpenRT.Storage;

namespace OpenRT.Judge.Judging
{
    /// <summary>
    /// Reads jobs and writes result lines (README.md). A line is UTF-8 without a line end, its numbers are whole numbers and
    /// it holds nothing that differs between systems, so the same input gives the same bytes everywhere.
    /// </summary>
    internal static class JudgeJson
    {
        /// <exception cref="InvalidJobException">The line is not a job.</exception>
        public static JudgeJob ReadJob(string line)
        {
            string? id = null;
            try
            {
                using var document = JsonDocument.Parse(line);
                JsonElement job = document.RootElement;
                if (job.ValueKind != JsonValueKind.Object)
                    throw new InvalidJobException(null, "a job is a JSON object");
                if (job.TryGetProperty("id", out JsonElement named) && named.ValueKind == JsonValueKind.String)
                    id = named.GetString();

                int index = 0;
                if (job.TryGetProperty("index", out JsonElement place)
                    && (place.ValueKind != JsonValueKind.Number || !place.TryGetInt32(out index) || index < 0))
                {
                    throw new InvalidJobException(id, "index is a whole number from 0");
                }

                return new JudgeJob(id, Text(job, "chart", id), index, Text(job, "replay", id));
            }
            // A string that escapes half of a surrogate pair parses, and fails when it is read.
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                throw new InvalidJobException(id, ex.Message);
            }
        }

        /// <summary>A line that is not a job; <see cref="Id"/> is what it names itself, where it can be read.</summary>
        internal sealed class InvalidJobException : Exception
        {
            public InvalidJobException(string? id, string message) : base($"ERR_JUDGE_JOB_INVALID: {message}") => Id = id;

            public string? Id { get; }
        }

        public static byte[] Result(string? id, JudgedJob judged) => Line(id, json =>
        {
            json.WriteString("chart", judged.ChartHash);
            if (judged.ChartMatches is bool matches) json.WriteBoolean("chartMatches", matches);
            else json.WriteNull("chartMatches");
            json.WriteNumber("ruleset", judged.Ruleset);
            json.WriteString("rulesVersion", judged.RulesVersion);
            json.WriteNumber("level", judged.Level);

            json.WriteStartObject("own");
            Play(json, judged.Own);
            json.WriteEndObject();

            if (judged.AtR7 is { } atR7)
            {
                json.WriteStartObject("r7");
                json.WriteString("version", R7Evaluator.Version);
                Play(json, atR7);
                json.WriteEndObject();
            }
            else
            {
                json.WriteNull("r7");
            }
        });

        public static byte[] Error(string? id, string code) => Line(id, json => json.WriteString("error", code));

        private static byte[] Line(string? id, Action<Utf8JsonWriter> write)
        {
            var buffer = new ArrayBufferWriter<byte>();
            using (var json = new Utf8JsonWriter(buffer))
            {
                json.WriteStartObject();
                json.WriteString("id", id);
                json.WriteNumber("program", ReplayJudge.ProgramVersion);
                write(json);
                json.WriteEndObject();
            }
            return buffer.WrittenSpan.ToArray();
        }

        private static void Play(Utf8JsonWriter json, JudgedPlay play)
        {
            json.WriteStartArray("results");
            foreach (JudgedResult result in play.Results)
            {
                json.WriteStartArray();
                json.WriteNumberValue(result.Note);
                json.WriteStringValue(NameOf(result.Kind));
                if (result.Judgment is HitResult judgment) json.WriteStringValue(NameOf(judgment));
                else json.WriteNullValue();
                Number(json, result.Ticks);
                Number(json, result.Worth);
                json.WriteNumberValue(result.At);
                json.WriteEndArray();
            }
            json.WriteEndArray();

            TickJudgeSummary totals = play.Totals;
            json.WriteStartArray("counts");
            json.WriteNumberValue(totals.Marvelous);
            json.WriteNumberValue(totals.Perfect);
            json.WriteNumberValue(totals.Great);
            json.WriteNumberValue(totals.Good);
            json.WriteNumberValue(totals.Bad);
            json.WriteNumberValue(totals.Miss);
            json.WriteEndArray();
            json.WriteNumber("score", totals.Score);
            json.WriteNumber("maxCombo", totals.MaxCombo);
            json.WriteNumber("accuracy", totals.AccuracyE5);
            json.WriteNumber("mineHits", play.MineHits);
            json.WriteString("grade", play.Grade);
        }

        private static void Number(Utf8JsonWriter json, long? value)
        {
            if (value is long number) json.WriteNumberValue(number);
            else json.WriteNullValue();
        }

        private static string NameOf(ResultKind kind) => kind switch
        {
            ResultKind.Press => "press",
            ResultKind.Release => "release",
            ResultKind.Section => "section",
            ResultKind.Mine => "mine",
            ResultKind.End => "end",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "ERR_JUDGE_INTERNAL: unknown kind of result")
        };

        private static string NameOf(HitResult judgment) => judgment switch
        {
            HitResult.Marvelous => "marvelous",
            HitResult.Perfect => "perfect",
            HitResult.Great => "great",
            HitResult.Good => "good",
            HitResult.Bad => "bad",
            HitResult.Miss => "miss",
            _ => throw new ArgumentOutOfRangeException(nameof(judgment), judgment, "ERR_JUDGE_INTERNAL: not a judgment")
        };

        private static string Text(JsonElement job, string name, string? id) =>
            job.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                && value.GetString() is { Length: > 0 } text
                ? text
                : throw new InvalidJobException(id, $"{name} is a path");
    }
}
