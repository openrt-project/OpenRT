using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;
using OpenRT.Beatmaps;
using OpenRT.Rating.Official;

namespace OpenRT.Rating
{
    /// <summary>One named difficulty slot emitted by a calculator, in packed blob order.</summary>
    public sealed record RatingSlot(
        string Key,
        IReadOnlyList<string> Aliases,
        string Unit = "rating",
        bool Filterable = true);

    /// <summary>Immutable metadata describing one chart rating calculator registered in <c>rating_calculators</c>.</summary>
    public sealed record CalcInfo(
        string Id,
        string Version,
        int Revision,
        string Engine,
        string Scale,
        int Decimals,
        IReadOnlyList<RatingSlot> Slots,
        string ModelSha256 = "");

    /// <summary>
    /// Per-layout calculator identifiers, shared comparability scales, and slot definitions.
    /// Every layout has its own calculator ID so individual keymodes can evolve independently,
    /// while interchangeable layouts with the same lane count share one comparability scale.
    /// </summary>
    public static class RatingCatalog
    {
        public const string TypingCalcId = "rhythm-typer";
        public const string TypingStarsCalcId = "rhythm-typer-stars";

        public const string TypingScale = "rhythm-typer";
        public const string TypingStarsScale = "rhythm-typer-stars";

        public const string TypingEngine = "rhythm-rating-csharp";
        public const string TypingStarsEngine = "official-stars-csharp";
        public const string ManiaMultiKeyEngine = "vsrg-multikey-csharp";
        public const string ManiaBaselineEngine = "vsrg-baseline-csharp";

        public const int DefaultDecimals = 2;

        /// <summary>Eight raw skill slots of RhythmTyper's RR calculator, not yet filterable on the rating scale.</summary>
        public static IReadOnlyList<RatingSlot> TypingSlots { get; } = Array.AsReadOnly(new[]
        {
            new RatingSlot("stream", Array.Empty<string>(), Unit: "strain", Filterable: false),
            new RatingSlot("jackspeed", new[] { "jack" }, Unit: "strain", Filterable: false),
            new RatingSlot("chordstream", new[] { "chord" }, Unit: "strain", Filterable: false),
            new RatingSlot("precision", new[] { "prec" }, Unit: "strain", Filterable: false),
            new RatingSlot("ergonomics", new[] { "ergo" }, Unit: "strain", Filterable: false),
            new RatingSlot("displacement", new[] { "disp" }, Unit: "strain", Filterable: false),
            new RatingSlot("stamina", new[] { "stam" }, Unit: "strain", Filterable: false),
            new RatingSlot("typing", new[] { "type" }, Unit: "strain", Filterable: false)
        });

        /// <summary>Seven skillset slots for non-scratch Mania layouts served by today's C# multi-key engine.</summary>
        public static IReadOnlyList<RatingSlot> ManiaNonScratchSlots { get; } = Array.AsReadOnly(new[]
        {
            new RatingSlot("stream", Array.Empty<string>()),
            new RatingSlot("jumpstream", new[] { "js" }),
            new RatingSlot("handstream", new[] { "hs" }),
            new RatingSlot("stamina", Array.Empty<string>()),
            new RatingSlot("jackspeed", new[] { "jack" }),
            new RatingSlot("chordjack", new[] { "cj" }),
            new RatingSlot("technical", new[] { "tech" })
        });

        /// <summary>Eight skillset slots for scratch Mania layouts served by today's C# multi-key engine.</summary>
        public static IReadOnlyList<RatingSlot> ManiaScratchSlots { get; } = Array.AsReadOnly(new[]
        {
            new RatingSlot("stream", Array.Empty<string>()),
            new RatingSlot("jumpstream", new[] { "js" }),
            new RatingSlot("handstream", new[] { "hs" }),
            new RatingSlot("stamina", Array.Empty<string>()),
            new RatingSlot("jackspeed", new[] { "jack" }),
            new RatingSlot("chordjack", new[] { "cj" }),
            new RatingSlot("technical", new[] { "tech" }),
            new RatingSlot("scratch", Array.Empty<string>())
        });

        /// <summary>Well-known Mania layouts registered by default for pre-cut-over rating storage.</summary>
        public static IReadOnlyList<KeymodeKey> KnownManiaLayouts { get; } = Array.AsReadOnly(new[]
        {
            KeymodeKey.Vsrg(4),
            KeymodeKey.Vsrg(5),
            KeymodeKey.Vsrg(6),
            KeymodeKey.Vsrg(6, 1UL),
            KeymodeKey.Vsrg(7),
            KeymodeKey.Vsrg(8, 1UL),
            KeymodeKey.Vsrg(8),
            KeymodeKey.Double(8),
            KeymodeKey.Vsrg(9),
            KeymodeKey.Vsrg(10),
            KeymodeKey.Vsrg(12, KeymodeKey.EdgeScratches(12)),
            KeymodeKey.Vsrg(16, KeymodeKey.EdgeScratches(16))
        });

        /// <summary>Returns the canonical per-layout calculator ID for <paramref name="keymode"/>.</summary>
        public static string CalcIdFor(KeymodeKey keymode)
        {
            if (keymode.Mode == GameMode.Typing)
                return TypingCalcId;

            if (keymode.Mode != GameMode.Vsrg || keymode.KeyCount <= 0)
                return string.Create(CultureInfo.InvariantCulture, $"mode-{(byte)keymode.Mode}-{keymode.KeyCount}k");

            if (keymode.HasScratch)
            {
                int keys = Math.Max(0, keymode.KeyCount - keymode.ScratchCount);
                return string.Create(CultureInfo.InvariantCulture, $"mania-{keys}k{keymode.ScratchCount}");
            }

            if (keymode.IsDouble && keymode.KeyCount % 2 == 0)
                return string.Create(CultureInfo.InvariantCulture, $"mania-{keymode.KeyCount / 2}k-double");

            return string.Create(CultureInfo.InvariantCulture, $"mania-{keymode.KeyCount}k");
        }

        /// <summary>
        /// Returns the comparability scale for <paramref name="keymode"/>. Layouts with the same total lane count
        /// (such as <c>7K+1</c>, <c>8K</c>, and <c>4K Double</c>) share one scale; different lane counts do not.
        /// </summary>
        public static string ScaleFor(KeymodeKey keymode, bool officialStars = false)
        {
            if (keymode.Mode == GameMode.Typing)
                return officialStars ? TypingStarsScale : TypingScale;

            if (keymode.Mode == GameMode.Vsrg && keymode.KeyCount > 0)
                return string.Create(CultureInfo.InvariantCulture, $"mania-{keymode.KeyCount}k");

            return string.Create(CultureInfo.InvariantCulture, $"mode-{(byte)keymode.Mode}-{keymode.KeyCount}k");
        }

        /// <summary>Returns the comparability scale for <paramref name="difficulty"/>.</summary>
        public static string ScaleFor(BeatmapDifficulty difficulty, bool officialStars = false)
        {
            ArgumentNullException.ThrowIfNull(difficulty);
            return ScaleFor(difficulty.Keymode, officialStars);
        }

        /// <summary>
        /// Total order over calculator scales for grouping mixed libraries: RhythmTyper first, then Mania scales in
        /// ascending numeric lane count, then any unknown scale ordinally.
        /// </summary>
        public static int CompareScales(string? left, string? right)
        {
            string a = left ?? "";
            string b = right ?? "";
            if (string.Equals(a, b, StringComparison.Ordinal))
                return 0;

            var (groupA, lanesA) = ScaleRank(a);
            var (groupB, lanesB) = ScaleRank(b);
            int cmp = groupA.CompareTo(groupB);
            if (cmp != 0) return cmp;
            cmp = lanesA.CompareTo(lanesB);
            return cmp != 0 ? cmp : string.CompareOrdinal(a, b);
        }

        private static (int Group, int Lanes) ScaleRank(string scale)
        {
            if (string.Equals(scale, TypingScale, StringComparison.Ordinal))
                return (0, 0);
            if (string.Equals(scale, TypingStarsScale, StringComparison.Ordinal))
                return (1, 0);
            if (scale.StartsWith("mania-", StringComparison.Ordinal) && scale.EndsWith('k'))
            {
                ReadOnlySpan<char> middle = scale.AsSpan(6, scale.Length - 7);
                if (int.TryParse(middle, NumberStyles.None, CultureInfo.InvariantCulture, out int lanes))
                    return (2, lanes);
            }
            return (3, 0);
        }

        /// <summary>Returns the slot list for <paramref name="keymode"/> under today's C# calculators.</summary>
        public static IReadOnlyList<RatingSlot> SlotsFor(KeymodeKey keymode)
        {
            if (keymode.Mode == GameMode.Typing)
                return TypingSlots;

            return keymode.HasScratch ? ManiaScratchSlots : ManiaNonScratchSlots;
        }

        /// <summary>Metadata for the RhythmTyper Rhythm Rating calculator.</summary>
        public static CalcInfo ForTyping(string modelSha256 = "", string? version = null, int revision = 0) =>
            new(
                TypingCalcId,
                version ?? RhythmRating.Version,
                revision,
                TypingEngine,
                TypingScale,
                DefaultDecimals,
                TypingSlots,
                modelSha256 ?? "");

        /// <summary>Metadata for the RhythmTyper official star rating calculator.</summary>
        public static CalcInfo ForOfficialStars(string? formulaVersion = null, string? version = null, int revision = 0) =>
            new(
                TypingStarsCalcId,
                version ?? OfficialFormulas.Version,
                revision,
                TypingStarsEngine,
                TypingStarsScale,
                DefaultDecimals,
                Array.Empty<RatingSlot>(),
                formulaVersion ?? OfficialFormulas.CacheVersion);

        /// <summary>Metadata for the primary calculator serving <paramref name="keymode"/>.</summary>
        public static CalcInfo ForKeymode(
            KeymodeKey keymode,
            string modelSha256 = "",
            IRatingCalculator? engineOverride = null,
            string? versionOverride = null,
            int revision = 0)
        {
            if (keymode.Mode == GameMode.Typing)
                return ForTyping(modelSha256, versionOverride, revision);

            string calcId = CalcIdFor(keymode);
            string scale = ScaleFor(keymode);
            if (engineOverride == null || engineOverride is MultiKeyRatingCalculator)
            {
                return new CalcInfo(
                    calcId,
                    versionOverride ?? engineOverride?.CalcVersion ?? MultiKeyRatingCalculator.DefaultCalcVersion,
                    revision,
                    ManiaMultiKeyEngine,
                    scale,
                    DefaultDecimals,
                    SlotsFor(keymode),
                    modelSha256 ?? "");
            }

            bool isBaseline = engineOverride is VsrgBaselineRatingCalculator
                || string.Equals(engineOverride.CalcId, VsrgBaselineRatingCalculator.DefaultCalcId, StringComparison.Ordinal);
            string resolvedId = isBaseline ? $"{calcId}-baseline" : $"{calcId}-{engineOverride.CalcId}";
            string engine = isBaseline ? ManiaBaselineEngine : engineOverride.CalcId;
            IReadOnlyList<RatingSlot> slots = engineOverride is ISkillsetRatingCalculator
                ? SlotsFor(keymode)
                : Array.Empty<RatingSlot>();

            return new CalcInfo(
                resolvedId,
                versionOverride ?? engineOverride.CalcVersion,
                revision,
                engine,
                scale,
                DefaultDecimals,
                slots,
                modelSha256 ?? "");
        }

        /// <summary>Serializes <paramref name="slots"/> as a compact JSON array of slot keys in blob order.</summary>
        public static string SerializeSlotsJson(IReadOnlyList<RatingSlot>? slots)
        {
            if (slots == null || slots.Count == 0)
                return "[]";

            var sb = new StringBuilder(slots.Count * 14 + 2);
            sb.Append('[');
            for (int i = 0; i < slots.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(JsonSerializer.Serialize(slots[i].Key));
            }
            sb.Append(']');
            return sb.ToString();
        }

        /// <summary>Parses a JSON array of slot keys stored in <c>rating_calculators.slots</c>.</summary>
        public static bool TryParseSlotsJson(string? json, out string[] slotKeys)
        {
            slotKeys = Array.Empty<string>();
            if (string.IsNullOrWhiteSpace(json))
                return false;

            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array)
                    return false;

                int count = doc.RootElement.GetArrayLength();
                if (count > RatingBlobCodec.MaxSlotCount)
                    return false;

                if (count == 0)
                    return true;

                var keys = new string[count];
                int i = 0;
                foreach (JsonElement element in doc.RootElement.EnumerateArray())
                {
                    if (element.ValueKind != JsonValueKind.String)
                        return false;
                    string? key = element.GetString();
                    if (string.IsNullOrWhiteSpace(key))
                        return false;
                    keys[i++] = key;
                }

                slotKeys = keys;
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        /// <summary>Extracts values from <paramref name="skillsets"/> in <paramref name="slots"/> order.</summary>
        public static void ExtractManiaSlotValues(IReadOnlyList<RatingSlot> slots, SkillsetRatings skillsets, Span<double> destination)
        {
            for (int i = 0; i < slots.Count; i++)
                destination[i] = ReadManiaSlot(slots[i].Key, skillsets);
        }

        /// <summary>Extracts raw skill values from <paramref name="skills"/> in <paramref name="slots"/> order.</summary>
        public static void ExtractTypingSlotValues(IReadOnlyList<RatingSlot> slots, SkillValues skills, Span<double> destination)
        {
            for (int i = 0; i < slots.Count; i++)
                destination[i] = ReadTypingSlot(slots[i].Key, skills);
        }

        /// <summary>Reconstructs <see cref="SkillsetRatings"/> from decoded slot values and slot keys.</summary>
        public static SkillsetRatings ToSkillsetRatings(IReadOnlyList<string> slotKeys, ReadOnlySpan<double> values)
        {
            double stream = 0.0, jumpstream = 0.0, handstream = 0.0, stamina = 0.0;
            double jackSpeed = 0.0, chordjack = 0.0, technical = 0.0, scratch = 0.0;

            int count = Math.Min(slotKeys.Count, values.Length);
            for (int i = 0; i < count; i++)
            {
                double v = double.IsFinite(values[i]) && values[i] > 0.0 ? values[i] : 0.0;
                switch (slotKeys[i])
                {
                    case "stream": stream = v; break;
                    case "jumpstream": jumpstream = v; break;
                    case "handstream": handstream = v; break;
                    case "stamina": stamina = v; break;
                    case "jackspeed":
                    case "jack": jackSpeed = v; break;
                    case "chordjack": chordjack = v; break;
                    case "technical": technical = v; break;
                    case "scratch": scratch = v; break;
                }
            }

            return new SkillsetRatings(stream, jumpstream, handstream, stamina, jackSpeed, chordjack, technical, scratch);
        }

        /// <summary>Reconstructs <see cref="SkillsetRatings"/> from decoded slot values and <see cref="RatingSlot"/> metadata.</summary>
        public static SkillsetRatings ToSkillsetRatings(IReadOnlyList<RatingSlot> slots, ReadOnlySpan<double> values)
        {
            double stream = 0.0, jumpstream = 0.0, handstream = 0.0, stamina = 0.0;
            double jackSpeed = 0.0, chordjack = 0.0, technical = 0.0, scratch = 0.0;

            int count = Math.Min(slots.Count, values.Length);
            for (int i = 0; i < count; i++)
            {
                double v = double.IsFinite(values[i]) && values[i] > 0.0 ? values[i] : 0.0;
                switch (slots[i].Key)
                {
                    case "stream": stream = v; break;
                    case "jumpstream": jumpstream = v; break;
                    case "handstream": handstream = v; break;
                    case "stamina": stamina = v; break;
                    case "jackspeed":
                    case "jack": jackSpeed = v; break;
                    case "chordjack": chordjack = v; break;
                    case "technical": technical = v; break;
                    case "scratch": scratch = v; break;
                }
            }

            return new SkillsetRatings(stream, jumpstream, handstream, stamina, jackSpeed, chordjack, technical, scratch);
        }

        /// <summary>Returns whether <paramref name="slotKey"/> resolves to a slot of <paramref name="calc"/> (by key or alias).</summary>
        public static bool TryResolveSlotIndex(CalcInfo calc, string slotKey, out int index)
        {
            ArgumentNullException.ThrowIfNull(calc);
            index = -1;
            if (string.IsNullOrWhiteSpace(slotKey))
                return false;

            string trimmed = slotKey.Trim();
            for (int i = 0; i < calc.Slots.Count; i++)
            {
                var slot = calc.Slots[i];
                if (string.Equals(slot.Key, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    index = i;
                    return true;
                }
                for (int a = 0; a < slot.Aliases.Count; a++)
                {
                    if (string.Equals(slot.Aliases[a], trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        index = i;
                        return true;
                    }
                }
            }
            return false;
        }

        private static double ReadManiaSlot(string key, SkillsetRatings s) => key switch
        {
            "stream" => Sanitize(s.Stream),
            "jumpstream" => Sanitize(s.Jumpstream),
            "handstream" => Sanitize(s.Handstream),
            "stamina" => Sanitize(s.Stamina),
            "jackspeed" or "jack" => Sanitize(s.JackSpeed),
            "chordjack" => Sanitize(s.Chordjack),
            "technical" => Sanitize(s.Technical),
            "scratch" => Sanitize(s.Scratch),
            _ => 0.0
        };

        private static double ReadTypingSlot(string key, SkillValues s) => key switch
        {
            "stream" => Sanitize(s.Stream),
            "jackspeed" or "jack" => Sanitize(s.Jack),
            "chordstream" or "chord" => Sanitize(s.Chord),
            "precision" or "prec" => Sanitize(s.Prec),
            "ergonomics" or "ergo" => Sanitize(s.Ergo),
            "displacement" or "disp" => Sanitize(s.Disp),
            "stamina" or "stam" => Sanitize(s.Stam),
            "typing" or "type" => Sanitize(s.Type),
            _ => 0.0
        };

        private static double Sanitize(double v) => double.IsFinite(v) && v > 0.0 ? v : 0.0;
    }
}
