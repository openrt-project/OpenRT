using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenRT.Beatmaps;

namespace OpenRT.Gameplay.Scoring
{
    /// <summary>Asymmetric inclusive timing window bounds in real milliseconds (<c>EarlyMs &lt;= 0 &lt;= LateMs</c>).</summary>
    public readonly record struct TimingWindowBounds(double EarlyMs, double LateMs)
    {
        public const double MinMs = -500.0;
        public const double MaxMs = 500.0;

        /// <summary>Creates a symmetric timing window <c>[-halfWidthMs, +halfWidthMs]</c>.</summary>
        public static TimingWindowBounds Symmetric(double halfWidthMs) =>
            new(-Math.Abs(halfWidthMs), Math.Abs(halfWidthMs));
    }

    /// <summary>One judgement tier inside a <see cref="CustomRulesetDefinition"/>.</summary>
    public sealed class CustomJudgementTier
    {
        public string Name { get; set; } = "";
        public string ColorHex { get; set; } = "#FFFFFF";
        public bool BreaksCombo { get; set; }
        public TimingWindowBounds? TimingWindow { get; set; }

        public CustomJudgementTier Clone() => new()
        {
            Name = Name,
            ColorHex = ColorHex,
            BreaksCombo = BreaksCombo,
            TimingWindow = TimingWindow
        };
    }

    /// <summary>Accuracy calculation family for a custom ruleset.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum CustomAccuracyKind
    {
        DiscretePoints = 0,
        ContinuousCurve = 1
    }

    /// <summary>Accuracy model settings for a <see cref="CustomRulesetDefinition"/>.</summary>
    public sealed class CustomAccuracyModel
    {
        public CustomAccuracyKind Kind { get; set; } = CustomAccuracyKind.DiscretePoints;
        public double[] PointsPerJudgement { get; set; } = Array.Empty<double>();
        public int JudgeLevel { get; set; } = JudgeLevels.Standard;

        public CustomAccuracyModel Clone() => new()
        {
            Kind = Kind,
            PointsPerJudgement = PointsPerJudgement is null ? Array.Empty<double>() : (double[])PointsPerJudgement.Clone(),
            JudgeLevel = JudgeLevel
        };
    }

    /// <summary>Note targeting rule when multiple notes in the same column lie inside the hit window.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum CustomNotePriority
    {
        EarliestWithLock = 0,
        Nearest = 1
    }

    /// <summary>Note-targeting and ghost-tap rules for a <see cref="CustomRulesetDefinition"/>.</summary>
    public sealed class CustomHitMechanics
    {
        public CustomNotePriority NotePriority { get; set; } = CustomNotePriority.EarliestWithLock;
        public int? GhostTapJudgement { get; set; }

        public CustomHitMechanics Clone() => new()
        {
            NotePriority = NotePriority,
            GhostTapJudgement = GhostTapJudgement
        };
    }

    /// <summary>Hold-note release evaluation mode for a custom ruleset.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum CustomHoldKind
    {
        OnlyRequireHold = 0,
        JudgeReleasesSeparately = 1,
        HeadOrDropPenalty = 2
    }

    /// <summary>Hold-note mechanics for a <see cref="CustomRulesetDefinition"/>.</summary>
    public sealed class CustomHoldMechanics
    {
        public CustomHoldKind Kind { get; set; } = CustomHoldKind.OnlyRequireHold;
        public double ReleaseGraceMs { get; set; } = JudgeLevels.BadWindowMs;
        public TimingWindowBounds?[]? ReleaseWindows { get; set; }
        public int OverheldJudgement { get; set; }
        public int DroppedJudgement { get; set; }

        public CustomHoldMechanics Clone() => new()
        {
            Kind = Kind,
            ReleaseGraceMs = ReleaseGraceMs,
            ReleaseWindows = ReleaseWindows is null ? null : (TimingWindowBounds?[])ReleaseWindows.Clone(),
            OverheldJudgement = OverheldJudgement,
            DroppedJudgement = DroppedJudgement
        };
    }

    /// <summary>Mine hit window, penalty, and combo-break behavior for a <see cref="CustomRulesetDefinition"/>.</summary>
    public sealed class CustomMineMechanics
    {
        public bool Enabled { get; set; } = true;
        public double HitWindowMs { get; set; } = 90.0;
        public double PenaltyPoints { get; set; } = VsrgContinuousRuleset.MinePenaltyPoints;
        public bool BreaksCombo { get; set; } = true;

        public CustomMineMechanics Clone() => new()
        {
            Enabled = Enabled,
            HitWindowMs = HitWindowMs,
            PenaltyPoints = PenaltyPoints,
            BreaksCombo = BreaksCombo
        };
    }

    /// <summary>Minimum accuracy threshold for a grade badge.</summary>
    public sealed class CustomGradeThreshold
    {
        public double MinAccuracy { get; set; }
        public string Name { get; set; } = "";
        public string ColorHex { get; set; } = "#FFFFFF";

        public CustomGradeThreshold Clone() => new()
        {
            MinAccuracy = MinAccuracy,
            Name = Name,
            ColorHex = ColorHex
        };
    }

    /// <summary>Condition family evaluated by a <see cref="CustomLampRule"/>.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum LampRuleKind
    {
        ComboBreaksAtMost = 0,
        JudgementAtMost = 1
    }

    /// <summary>Clear-lamp criterion evaluated against combo breaks or judgement counts at or worse than a tier.</summary>
    public sealed class CustomLampRule
    {
        public string Name { get; set; } = "";
        public string ColorHex { get; set; } = "#FFFFFF";
        public LampRuleKind Kind { get; set; } = LampRuleKind.ComboBreaksAtMost;
        public int Threshold { get; set; }
        public int JudgementIndex { get; set; }

        public CustomLampRule Clone() => new()
        {
            Name = Name,
            ColorHex = ColorHex,
            Kind = Kind,
            Threshold = Threshold,
            JudgementIndex = JudgementIndex
        };
    }

    /// <summary>One selectable strictness level inside a <see cref="CustomRulesetDefinition"/>.</summary>
    public sealed record CustomRulesetLevel(string Label, double WindowScale);

    /// <summary>One validation diagnostic returned by <see cref="CustomRulesetDefinition.Validate"/>.</summary>
    public sealed record RulesetValidationError(string Code, string Field, string Message);

    /// <summary>Validation outcome returned by <see cref="CustomRulesetDefinition.Validate"/>.</summary>
    public sealed record RulesetValidationResult(IReadOnlyList<RulesetValidationError> Errors)
    {
        public bool IsValid => Errors.Count == 0;
    }

    /// <summary>Which of the game's presets a ruleset is.</summary>
    public enum ShippedRulesetKind
    {
        RhythmJudgeLanes,
        RhythmJudgeTyping,
        RhythmTyper,
        Etterna,
        OsuMania,
        OfficialRhythmTyper
    }

    /// <summary>The id of a ruleset of the game and the values its name holds; the screens find its words by these.</summary>
    /// <param name="Level">"R7" for Rhythm Judge, "J4" for Etterna and RhythmTyper, the OD such as "8.5" for osu!mania.</param>
    /// <param name="Scale">The factor on every window of an osu!mania preset, or null when there is none.</param>
    public sealed record ShippedRuleset(ShippedRulesetKind Kind, string Level, string? Scale = null);

    /// <summary>
    /// JSON-serializable, data-driven custom ruleset supporting both VSRG and Typing scoring,
    /// deterministic behavioral hashing, reactive validation, and safe tier editing mutators.
    /// </summary>
    public sealed class CustomRulesetDefinition
    {
        public const int MinDecimalPlaces = 2;
        public const int MaxDecimalPlaces = 4;
        public const int MinJudgementTiers = 2;
        public const int ShortFunctionalHashLength = 12;
        public const int MinAbbreviationLength = 1;
        public const int MaxAbbreviationLength = 6;
        public const int MaxLevelLabelLength = 16;
        public const double MinLevelWindowScale = 0.05;
        public const double MaxLevelWindowScale = 5.0;

        private static readonly byte[] HashDomainTag = Encoding.UTF8.GetBytes("openrt-custom-ruleset-v1");
        private string? abbreviation;
        private IReadOnlyList<CustomRulesetLevel>? levels;
        private string name = "";
        private ShippedRuleset? shipped;

        public static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            Converters = { new JsonStringEnumConverter() }
        };

        /// <summary>
        /// The Rhythm Judge level a built-in Rhythm Judge preset shows, or null. A ruleset of the player's own cannot express Rhythm Judge, so
        /// these presets are for showing and comparing: a play is judged by <see cref="RhythmJudgeRules"/>.
        /// </summary>
        [JsonIgnore]
        public int? RhythmJudgeLevel { get; init; }

        /// <summary>
        /// Which preset of the game this is, or null. A ruleset read from a file is none, and renaming a preset makes it none.
        /// </summary>
        [JsonIgnore]
        public ShippedRuleset? Shipped
        {
            get => shipped;
            init => shipped = value;
        }

        /// <summary>
        /// Whether this ruleset computes its timing windows from overall difficulty (OD): true for Official Rhythm Typer
        /// and osu!mania presets, false for Rhythm Judge, Etterna, and fixed-window custom rulesets.
        /// </summary>
        [JsonIgnore]
        public bool UsesOverallDifficulty =>
            Shipped?.Kind is ShippedRulesetKind.OsuMania or ShippedRulesetKind.OfficialRhythmTyper;

        /// <summary>The stored name. A screen shows a preset of the game under words of its own.</summary>
        public string Name
        {
            get => name;
            set
            {
                name = value;
                shipped = null;
            }
        }

        public string Description { get; set; } = "";
        public GameMode? TargetMode { get; set; }
        public int DecimalPlaces { get; set; } = MinDecimalPlaces;
        public List<CustomJudgementTier> Judgements { get; set; } = new();
        public CustomAccuracyModel Accuracy { get; set; } = new();
        public CustomHitMechanics HitMechanics { get; set; } = new();
        public CustomHoldMechanics HoldMechanics { get; set; } = new();
        public CustomMineMechanics MineMechanics { get; set; } = new();
        public List<CustomGradeThreshold> Grades { get; set; } = new();
        public List<CustomLampRule> Lamps { get; set; } = new();

        /// <summary>Optional short badge abbreviation (1–6 characters). Omitted from JSON when null or empty.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Abbreviation
        {
            get => string.IsNullOrEmpty(abbreviation) ? null : abbreviation;
            set => abbreviation = string.IsNullOrEmpty(value) ? null : value;
        }

        /// <summary>Optional selectable strictness levels scaling timing windows. Omitted from JSON when null or empty.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyList<CustomRulesetLevel>? Levels
        {
            get => levels is { Count: > 0 } ? levels : null;
            set => levels = value is { Count: > 0 } ? value : null;
        }

        public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

        public static CustomRulesetDefinition FromJson(string json)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(json);
            var parsed = JsonSerializer.Deserialize<CustomRulesetDefinition>(json, JsonOptions);
            return parsed ?? throw new JsonException("ERR_RULESET_JSON_NULL: ruleset JSON deserialized to null.");
        }

        /// <summary>Returns a deep copy of this definition, optionally replacing <see cref="Name"/>.</summary>
        public CustomRulesetDefinition Clone(string? newName = null) => new()
        {
            RhythmJudgeLevel = RhythmJudgeLevel,
            Name = newName ?? Name,
            Shipped = newName == null ? Shipped : null,
            Description = Description,
            TargetMode = TargetMode,
            DecimalPlaces = DecimalPlaces,
            Judgements = Judgements is null ? new List<CustomJudgementTier>() : Judgements.Select(j => j.Clone()).ToList(),
            Accuracy = Accuracy is null ? new CustomAccuracyModel() : Accuracy.Clone(),
            HitMechanics = HitMechanics is null ? new CustomHitMechanics() : HitMechanics.Clone(),
            HoldMechanics = HoldMechanics is null ? new CustomHoldMechanics() : HoldMechanics.Clone(),
            MineMechanics = MineMechanics is null ? new CustomMineMechanics() : MineMechanics.Clone(),
            Grades = Grades is null ? new List<CustomGradeThreshold>() : Grades.Select(g => g.Clone()).ToList(),
            Lamps = Lamps is null ? new List<CustomLampRule>() : Lamps.Select(l => l.Clone()).ToList(),
            Abbreviation = Abbreviation,
            Levels = Levels is null ? null : Levels.Select(l => l is null ? null! : l with { }).ToList()
        };

        /// <summary>
        /// Returns the normalized uppercase abbreviation when present, or a deterministic 1–4 character
        /// fallback derived from <see cref="Name"/>.
        /// </summary>
        public string EffectiveAbbreviation() => DerivedAbbreviation() ?? "CR";

        /// <summary>
        /// <see cref="EffectiveAbbreviation"/> without the stand-in: null when there is neither an abbreviation nor a letter or
        /// digit in the name to make one of.
        /// </summary>
        public string? DerivedAbbreviation()
        {
            if (!string.IsNullOrWhiteSpace(Abbreviation)) return AsBadge(Abbreviation);

            if (!string.IsNullOrWhiteSpace(Name))
            {
                var tokens = new List<string>();
                var current = new StringBuilder();
                for (int i = 0; i < Name.Length; i++)
                {
                    char ch = Name[i];
                    if (char.IsLetterOrDigit(ch))
                    {
                        current.Append(char.ToUpperInvariant(ch));
                    }
                    else if (current.Length > 0)
                    {
                        tokens.Add(current.ToString());
                        current.Clear();
                    }
                }
                if (current.Length > 0) tokens.Add(current.ToString());

                if (tokens.Count >= 2)
                {
                    var initials = new StringBuilder(Math.Min(4, tokens.Count));
                    for (int i = 0; i < tokens.Count && initials.Length < 4; i++)
                        initials.Append(tokens[i][0]);
                    return initials.ToString();
                }

                if (tokens.Count == 1)
                {
                    string single = tokens[0];
                    return single.Length <= 3 ? single : single[..3];
                }
            }

            return null;
        }

        /// <summary><paramref name="text"/> as a badge: trimmed, in capitals and no longer than a badge may be.</summary>
        public static string AsBadge(string text)
        {
            string trimmed = text.Trim().ToUpperInvariant();
            return trimmed.Length <= MaxAbbreviationLength ? trimmed : trimmed[..MaxAbbreviationLength];
        }

        /// <summary>Formats a compact player-facing badge string (<c>ABBR</c> or <c>ABBR · Level</c>).</summary>
        public string FormatBadge(string? levelLabel = null)
        {
            string abbr = EffectiveAbbreviation();
            return string.IsNullOrWhiteSpace(levelLabel) ? abbr : $"{abbr} · {levelLabel.Trim()}";
        }

        /// <summary>
        /// Returns a cloned definition with timing and release windows scaled by the matching entry in
        /// <see cref="Levels"/>, or an unscaled clone when <paramref name="levelLabel"/> is null or not found.
        /// </summary>
        public CustomRulesetDefinition ApplyLevel(string? levelLabel)
        {
            // A Rhythm Judge level is a table of its own, not a scaling of another level's windows.
            if (RhythmJudgeLevel != null)
            {
                return TargetMode is GameMode mode
                    && levelLabel?.Trim() is ['R' or 'r', .. var digits] && int.TryParse(digits, out int level)
                    && RhythmJudgeRules.IsValidLevel(level)
                        ? CustomRulesetPresets.RhythmJudge(level, mode)
                        : Clone();
            }
            var copy = Clone();
            if (string.IsNullOrWhiteSpace(levelLabel) || Levels is null || Levels.Count == 0)
                return copy;

            string target = levelLabel.Trim();
            CustomRulesetLevel? match = null;
            for (int i = 0; i < Levels.Count; i++)
            {
                var lvl = Levels[i];
                if (lvl is not null && string.Equals(lvl.Label?.Trim(), target, StringComparison.OrdinalIgnoreCase))
                {
                    match = lvl;
                    break;
                }
            }

            if (match is null || !double.IsFinite(match.WindowScale) || match.WindowScale <= 0.0)
                return copy;

            double scale = match.WindowScale;
            for (int i = 0; i < copy.Judgements.Count; i++)
            {
                if (copy.Judgements[i]?.TimingWindow is TimingWindowBounds w)
                    copy.Judgements[i].TimingWindow = ScaleWindow(w, scale);
            }

            if (copy.HoldMechanics?.ReleaseWindows is { Length: > 0 } rels)
            {
                for (int i = 0; i < rels.Length; i++)
                {
                    if (rels[i] is TimingWindowBounds rw)
                        rels[i] = ScaleWindow(rw, scale);
                }
            }

            return copy;
        }

        private static TimingWindowBounds ScaleWindow(TimingWindowBounds w, double scale) => new(
            Math.Clamp(Math.Round(w.EarlyMs * scale, 2), TimingWindowBounds.MinMs, 0.0),
            Math.Clamp(Math.Round(w.LateMs * scale, 2), 0.0, TimingWindowBounds.MaxMs));

        /// <summary>
        /// Returns a cloned definition with judgement tier <paramref name="index"/> duplicated at <c>index + 1</c> under
        /// <paramref name="copyName"/>, keeping points, release windows, ghost-tap, hold, and lamp tier references aligned.
        /// </summary>
        public CustomRulesetDefinition WithDuplicatedJudgement(int index, string copyName)
        {
            if (Judgements is null || (uint)index >= (uint)Judgements.Count)
                throw new ArgumentOutOfRangeException(nameof(index), index, "ERR_RULESET_TIER_INDEX_OUT_OF_RANGE: judgement index out of range.");

            var copy = Clone();
            var duplicated = copy.Judgements[index].Clone();
            duplicated.Name = copyName;
            copy.Judgements.Insert(index + 1, duplicated);

            if (copy.Accuracy.PointsPerJudgement is { Length: > 0 } pts && index < pts.Length)
            {
                var expanded = new double[pts.Length + 1];
                Array.Copy(pts, 0, expanded, 0, index + 1);
                expanded[index + 1] = pts[index];
                Array.Copy(pts, index + 1, expanded, index + 2, pts.Length - index - 1);
                copy.Accuracy.PointsPerJudgement = expanded;
            }

            if (copy.HoldMechanics.ReleaseWindows is { Length: > 0 } rw && index < rw.Length)
            {
                var expanded = new TimingWindowBounds?[rw.Length + 1];
                Array.Copy(rw, 0, expanded, 0, index + 1);
                expanded[index + 1] = rw[index];
                Array.Copy(rw, index + 1, expanded, index + 2, rw.Length - index - 1);
                copy.HoldMechanics.ReleaseWindows = expanded;
            }

            if (copy.HitMechanics.GhostTapJudgement is int ghost && ghost > index)
                copy.HitMechanics.GhostTapJudgement = ghost + 1;
            if (copy.HoldMechanics.OverheldJudgement > index)
                copy.HoldMechanics.OverheldJudgement++;
            if (copy.HoldMechanics.DroppedJudgement > index)
                copy.HoldMechanics.DroppedJudgement++;

            for (int i = 0; i < copy.Lamps.Count; i++)
            {
                if (copy.Lamps[i].Kind == LampRuleKind.JudgementAtMost && copy.Lamps[i].JudgementIndex > index)
                    copy.Lamps[i].JudgementIndex++;
            }

            return copy;
        }

        /// <summary>
        /// Whether tier <paramref name="index"/> may be taken out of the list: not the last one, which counts the notes that
        /// were not hit, and none when that would leave fewer than <see cref="MinJudgementTiers"/>.
        /// </summary>
        public bool CanRemoveJudgement(int index) =>
            Judgements is { Count: > MinJudgementTiers } && index >= 0 && index < Judgements.Count - 1;

        /// <summary>
        /// Returns a cloned definition with judgement tier <paramref name="index"/> removed, automatically
        /// re-indexing points, release windows, ghost-tap, hold, and lamp tier references.
        /// </summary>
        public CustomRulesetDefinition WithoutJudgement(int index)
        {
            if (Judgements is null || (uint)index >= (uint)Judgements.Count)
                throw new ArgumentOutOfRangeException(nameof(index), index, "ERR_RULESET_TIER_INDEX_OUT_OF_RANGE: judgement index out of range.");
            if (Judgements.Count <= MinJudgementTiers)
                throw new InvalidOperationException($"ERR_RULESET_MIN_TIERS: a ruleset requires at least {MinJudgementTiers} judgement tiers.");

            var copy = Clone();
            copy.Judgements.RemoveAt(index);
            int newCount = copy.Judgements.Count;

            if (copy.Accuracy.PointsPerJudgement is { Length: > 0 } pts && index < pts.Length)
            {
                var shrunk = new double[pts.Length - 1];
                Array.Copy(pts, 0, shrunk, 0, index);
                Array.Copy(pts, index + 1, shrunk, index, pts.Length - index - 1);
                copy.Accuracy.PointsPerJudgement = shrunk;
            }

            if (copy.HoldMechanics.ReleaseWindows is { Length: > 0 } rw && index < rw.Length)
            {
                var shrunk = new TimingWindowBounds?[rw.Length - 1];
                Array.Copy(rw, 0, shrunk, 0, index);
                Array.Copy(rw, index + 1, shrunk, index, rw.Length - index - 1);
                copy.HoldMechanics.ReleaseWindows = shrunk;
            }

            if (copy.HitMechanics.GhostTapJudgement is int ghost)
            {
                if (ghost == index) copy.HitMechanics.GhostTapJudgement = null;
                else if (ghost > index) copy.HitMechanics.GhostTapJudgement = ghost - 1;
            }

            copy.HoldMechanics.OverheldJudgement = ReindexAfterRemoval(copy.HoldMechanics.OverheldJudgement, index, newCount);
            copy.HoldMechanics.DroppedJudgement = ReindexAfterRemoval(copy.HoldMechanics.DroppedJudgement, index, newCount);

            for (int i = 0; i < copy.Lamps.Count; i++)
            {
                if (copy.Lamps[i].Kind == LampRuleKind.JudgementAtMost)
                    copy.Lamps[i].JudgementIndex = ReindexAfterRemoval(copy.Lamps[i].JudgementIndex, index, newCount);
            }

            return copy;
        }

        /// <summary>Returns a cloned definition with grades sorted ascending by minimum accuracy and lamps sorted from loosest to strictest.</summary>
        public CustomRulesetDefinition WithSortedGradesAndLamps()
        {
            var copy = Clone();
            copy.Grades.Sort((a, b) =>
            {
                int cmp = a.MinAccuracy.CompareTo(b.MinAccuracy);
                return cmp != 0 ? cmp : string.Compare(a.Name, b.Name, StringComparison.Ordinal);
            });

            int firstBreakTier = copy.FirstComboBreakTierIndex();
            copy.Lamps.Sort((a, b) => CompareLampStrictness(a, b, firstBreakTier));
            return copy;
        }

        internal int FirstComboBreakTierIndex()
        {
            if (Judgements is null || Judgements.Count == 0)
                return 0;
            for (int i = 0; i < Judgements.Count; i++)
            {
                if (Judgements[i] is { BreaksCombo: true })
                    return i;
            }
            return Judgements.Count - 1;
        }

        internal static int CompareLampStrictness(CustomLampRule a, CustomLampRule b, int firstComboBreakTier)
        {
            int tierA = a.Kind == LampRuleKind.ComboBreaksAtMost ? firstComboBreakTier : a.JudgementIndex;
            int tierB = b.Kind == LampRuleKind.ComboBreaksAtMost ? firstComboBreakTier : b.JudgementIndex;
            // Higher tier index = worse judgement = looser lamp, so descending puts loosest first and strictest last.
            int cmp = tierB.CompareTo(tierA);
            if (cmp != 0) return cmp;

            int kindA = a.Kind == LampRuleKind.ComboBreaksAtMost ? 0 : 1;
            int kindB = b.Kind == LampRuleKind.ComboBreaksAtMost ? 0 : 1;
            cmp = kindA.CompareTo(kindB);
            if (cmp != 0) return cmp;

            // Higher threshold = looser lamp, so descending puts strictest (0) last.
            cmp = b.Threshold.CompareTo(a.Threshold);
            if (cmp != 0) return cmp;

            return string.Compare(a.Name, b.Name, StringComparison.Ordinal);
        }

        /// <summary>Validates all ruleset fields, timing window monotonicity, and index references.</summary>
        public RulesetValidationResult Validate()
        {
            var errors = new List<RulesetValidationError>();

            if (string.IsNullOrWhiteSpace(Name))
                errors.Add(new("ERR_RULESET_NAME_EMPTY", nameof(Name), "Ruleset name cannot be empty."));

            if (DecimalPlaces < MinDecimalPlaces || DecimalPlaces > MaxDecimalPlaces)
                errors.Add(new("ERR_RULESET_DECIMAL_PLACES_RANGE", nameof(DecimalPlaces),
                    $"Decimal places must be between {MinDecimalPlaces} and {MaxDecimalPlaces}."));

            if (TargetMode.HasValue && !Enum.IsDefined(TargetMode.Value))
                errors.Add(new("ERR_RULESET_TARGET_MODE_INVALID", nameof(TargetMode), "Target mode is not a valid game mode."));

            int tierCount = Judgements?.Count ?? 0;
            if (tierCount < MinJudgementTiers)
            {
                errors.Add(new("ERR_RULESET_MIN_TIERS", nameof(Judgements),
                    $"A ruleset must define at least {MinJudgementTiers} judgement tiers."));
            }
            else
            {
                ValidateJudgementTiers(errors);
            }

            ValidateAccuracy(errors, tierCount);
            ValidateHitMechanics(errors, tierCount);
            ValidateHoldMechanics(errors, tierCount);
            ValidateMineMechanics(errors);
            ValidateGrades(errors);
            ValidateLamps(errors, tierCount);
            ValidateAbbreviation(errors);
            ValidateLevels(errors);

            return new RulesetValidationResult(errors);
        }

        private void ValidateAbbreviation(List<RulesetValidationError> errors)
        {
            if (Abbreviation is null) return;

            string trimmed = Abbreviation.Trim();
            if (trimmed.Length < MinAbbreviationLength || trimmed.Length > MaxAbbreviationLength)
            {
                errors.Add(new("ERR_RULESET_ABBREVIATION_INVALID", nameof(Abbreviation),
                    $"Abbreviation must be between {MinAbbreviationLength} and {MaxAbbreviationLength} characters."));
                return;
            }

            for (int i = 0; i < trimmed.Length; i++)
            {
                if (char.IsControl(trimmed[i]))
                {
                    errors.Add(new("ERR_RULESET_ABBREVIATION_INVALID", nameof(Abbreviation),
                        "Abbreviation cannot contain control characters."));
                    return;
                }
            }
        }

        private void ValidateLevels(List<RulesetValidationError> errors)
        {
            if (Levels is null) return;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < Levels.Count; i++)
            {
                var lvl = Levels[i];
                string prefix = $"Levels[{i}]";
                if (lvl is null)
                {
                    errors.Add(new("ERR_RULESET_LEVEL_LABEL_INVALID", prefix, $"Level {i} cannot be null."));
                    continue;
                }

                string label = lvl.Label?.Trim() ?? "";
                bool hasControl = false;
                for (int c = 0; c < label.Length; c++)
                {
                    if (char.IsControl(label[c])) { hasControl = true; break; }
                }

                if (label.Length == 0 || label.Length > MaxLevelLabelLength || hasControl)
                {
                    errors.Add(new("ERR_RULESET_LEVEL_LABEL_INVALID", $"{prefix}.Label",
                        $"Level {i} label must be 1 to {MaxLevelLabelLength} printable characters."));
                }
                else if (!seen.Add(label))
                {
                    errors.Add(new("ERR_RULESET_LEVEL_DUPLICATE", $"{prefix}.Label",
                        $"Level label '{label}' is duplicated."));
                }

                if (!double.IsFinite(lvl.WindowScale) || lvl.WindowScale < MinLevelWindowScale || lvl.WindowScale > MaxLevelWindowScale)
                {
                    errors.Add(new("ERR_RULESET_LEVEL_SCALE_INVALID", $"{prefix}.WindowScale",
                        $"Level {i} window scale must be within [{MinLevelWindowScale}, {MaxLevelWindowScale}]."));
                }
            }
        }

        private void ValidateJudgementTiers(List<RulesetValidationError> errors)
        {
            TimingWindowBounds? prevWindow = null;
            int hittableCount = 0;

            for (int i = 0; i < Judgements.Count; i++)
            {
                var tier = Judgements[i];
                string prefix = $"Judgements[{i}]";
                if (tier is null)
                {
                    errors.Add(new("ERR_RULESET_TIER_NULL", prefix, $"Judgement tier {i} cannot be null."));
                    continue;
                }

                if (string.IsNullOrWhiteSpace(tier.Name))
                    errors.Add(new("ERR_RULESET_TIER_NAME_EMPTY", $"{prefix}.Name", $"Judgement tier {i} must have a non-empty name."));

                if (!IsValidColorHex(tier.ColorHex))
                    errors.Add(new("ERR_RULESET_COLOR_INVALID", $"{prefix}.ColorHex", $"Judgement tier {i} color '{tier.ColorHex}' must be #RRGGBB or #RRGGBBAA."));

                if (tier.TimingWindow is TimingWindowBounds w)
                {
                    hittableCount++;
                    if (!IsValidTimingWindow(w))
                    {
                        errors.Add(new("ERR_RULESET_WINDOW_BOUNDS", $"{prefix}.TimingWindow",
                            $"Judgement tier {i} timing window [{w.EarlyMs}, {w.LateMs}] must have EarlyMs in [-500, 0] and LateMs in [0, 500]."));
                    }
                    else if (prevWindow is TimingWindowBounds prev && (w.EarlyMs > prev.EarlyMs || w.LateMs < prev.LateMs))
                    {
                        errors.Add(new("ERR_RULESET_WINDOW_NON_MONOTONIC", $"{prefix}.TimingWindow",
                            $"Judgement tier {i} timing window [{w.EarlyMs}, {w.LateMs}] must enclose previous tier window [{prev.EarlyMs}, {prev.LateMs}]."));
                    }
                    else
                    {
                        prevWindow = w;
                    }
                }
            }

            if (hittableCount == 0)
                errors.Add(new("ERR_RULESET_NO_HITTABLE_TIER", nameof(Judgements), "At least one judgement tier must define a timing window."));
        }

        private void ValidateAccuracy(List<RulesetValidationError> errors, int tierCount)
        {
            if (Accuracy is null)
            {
                errors.Add(new("ERR_RULESET_ACCURACY_MISSING", nameof(Accuracy), "Accuracy model cannot be null."));
                return;
            }

            switch (Accuracy.Kind)
            {
                case CustomAccuracyKind.DiscretePoints:
                    if (Accuracy.PointsPerJudgement is null || Accuracy.PointsPerJudgement.Length != tierCount)
                    {
                        errors.Add(new("ERR_RULESET_POINTS_LENGTH_MISMATCH", "Accuracy.PointsPerJudgement",
                            $"PointsPerJudgement length ({Accuracy.PointsPerJudgement?.Length ?? 0}) must match Judgements count ({tierCount})."));
                    }
                    else
                    {
                        bool hasPositive = false;
                        for (int i = 0; i < Accuracy.PointsPerJudgement.Length; i++)
                        {
                            double p = Accuracy.PointsPerJudgement[i];
                            if (!double.IsFinite(p))
                                errors.Add(new("ERR_RULESET_POINTS_NON_FINITE", $"Accuracy.PointsPerJudgement[{i}]", $"Accuracy point value at index {i} must be finite."));
                            else if (p > 0.0)
                                hasPositive = true;
                        }
                        if (!hasPositive)
                            errors.Add(new("ERR_RULESET_POINTS_NO_POSITIVE", "Accuracy.PointsPerJudgement", "Discrete accuracy requires at least one positive point value."));
                    }
                    break;

                case CustomAccuracyKind.ContinuousCurve:
                    if (Accuracy.JudgeLevel < JudgeLevels.Min || Accuracy.JudgeLevel > JudgeLevels.Max)
                        errors.Add(new("ERR_RULESET_JUDGE_LEVEL_RANGE", "Accuracy.JudgeLevel",
                            $"Continuous curve judge level must be between {JudgeLevels.Min} and {JudgeLevels.Max}."));
                    break;

                default:
                    errors.Add(new("ERR_RULESET_ACCURACY_KIND_INVALID", "Accuracy.Kind", "Accuracy model kind is invalid."));
                    break;
            }
        }

        private void ValidateHitMechanics(List<RulesetValidationError> errors, int tierCount)
        {
            if (HitMechanics is null)
            {
                errors.Add(new("ERR_RULESET_HIT_MECHANICS_MISSING", nameof(HitMechanics), "Hit mechanics cannot be null."));
                return;
            }

            if (!Enum.IsDefined(HitMechanics.NotePriority))
                errors.Add(new("ERR_RULESET_NOTE_PRIORITY_INVALID", "HitMechanics.NotePriority", "Note priority is invalid."));

            if (HitMechanics.GhostTapJudgement is int ghost && (ghost < 0 || ghost >= tierCount))
                errors.Add(new("ERR_RULESET_GHOST_TAP_INDEX_INVALID", "HitMechanics.GhostTapJudgement",
                    $"Ghost tap judgement index {ghost} is outside 0..{Math.Max(0, tierCount - 1)}."));
        }

        private void ValidateHoldMechanics(List<RulesetValidationError> errors, int tierCount)
        {
            if (HoldMechanics is null)
            {
                errors.Add(new("ERR_RULESET_HOLD_MECHANICS_MISSING", nameof(HoldMechanics), "Hold mechanics cannot be null."));
                return;
            }

            switch (HoldMechanics.Kind)
            {
                case CustomHoldKind.OnlyRequireHold:
                    if (!double.IsFinite(HoldMechanics.ReleaseGraceMs) || HoldMechanics.ReleaseGraceMs < 0.0 || HoldMechanics.ReleaseGraceMs > TimingWindowBounds.MaxMs)
                        errors.Add(new("ERR_RULESET_HOLD_GRACE_RANGE", "HoldMechanics.ReleaseGraceMs", "Hold release grace must be within [0, 500] ms."));
                    break;

                case CustomHoldKind.HeadOrDropPenalty:
                    if (!double.IsFinite(HoldMechanics.ReleaseGraceMs) || HoldMechanics.ReleaseGraceMs < 0.0 || HoldMechanics.ReleaseGraceMs > TimingWindowBounds.MaxMs)
                        errors.Add(new("ERR_RULESET_HOLD_GRACE_RANGE", "HoldMechanics.ReleaseGraceMs", "Hold release grace must be within [0, 500] ms."));
                    ValidateHoldJudgementIndices(errors, tierCount);
                    break;

                case CustomHoldKind.JudgeReleasesSeparately:
                    ValidateHoldJudgementIndices(errors, tierCount);
                    if (HoldMechanics.ReleaseWindows is null || HoldMechanics.ReleaseWindows.Length != tierCount)
                    {
                        errors.Add(new("ERR_RULESET_RELEASE_WINDOWS_LENGTH_MISMATCH", "HoldMechanics.ReleaseWindows",
                            $"ReleaseWindows length ({HoldMechanics.ReleaseWindows?.Length ?? 0}) must match Judgements count ({tierCount})."));
                    }
                    else
                    {
                        TimingWindowBounds? prev = null;
                        int hittable = 0;
                        for (int i = 0; i < HoldMechanics.ReleaseWindows.Length; i++)
                        {
                            if (HoldMechanics.ReleaseWindows[i] is not TimingWindowBounds rw) continue;
                            hittable++;
                            if (!IsValidTimingWindow(rw))
                            {
                                errors.Add(new("ERR_RULESET_RELEASE_WINDOW_BOUNDS", $"HoldMechanics.ReleaseWindows[{i}]",
                                    $"Release window {i} [{rw.EarlyMs}, {rw.LateMs}] must have EarlyMs in [-500, 0] and LateMs in [0, 500]."));
                            }
                            else if (prev is TimingWindowBounds p && (rw.EarlyMs > p.EarlyMs || rw.LateMs < p.LateMs))
                            {
                                errors.Add(new("ERR_RULESET_RELEASE_WINDOW_NON_MONOTONIC", $"HoldMechanics.ReleaseWindows[{i}]",
                                    $"Release window {i} [{rw.EarlyMs}, {rw.LateMs}] must enclose previous release window [{p.EarlyMs}, {p.LateMs}]."));
                            }
                            else
                            {
                                prev = rw;
                            }
                        }
                        if (hittable == 0)
                            errors.Add(new("ERR_RULESET_NO_HITTABLE_RELEASE_WINDOW", "HoldMechanics.ReleaseWindows",
                                "At least one release window must be defined when judging hold releases separately."));
                    }
                    break;

                default:
                    errors.Add(new("ERR_RULESET_HOLD_KIND_INVALID", "HoldMechanics.Kind", "Hold mechanics kind is invalid."));
                    break;
            }
        }

        private void ValidateHoldJudgementIndices(List<RulesetValidationError> errors, int tierCount)
        {
            if (HoldMechanics.DroppedJudgement < 0 || HoldMechanics.DroppedJudgement >= tierCount)
                errors.Add(new("ERR_RULESET_HOLD_DROPPED_INDEX_INVALID", "HoldMechanics.DroppedJudgement",
                    $"Dropped hold judgement index {HoldMechanics.DroppedJudgement} is outside 0..{Math.Max(0, tierCount - 1)}."));

            if (HoldMechanics.OverheldJudgement < 0 || HoldMechanics.OverheldJudgement >= tierCount)
                errors.Add(new("ERR_RULESET_HOLD_OVERHELD_INDEX_INVALID", "HoldMechanics.OverheldJudgement",
                    $"Overheld judgement index {HoldMechanics.OverheldJudgement} is outside 0..{Math.Max(0, tierCount - 1)}."));
        }

        private void ValidateMineMechanics(List<RulesetValidationError> errors)
        {
            if (MineMechanics is null)
            {
                errors.Add(new("ERR_RULESET_MINE_MECHANICS_MISSING", nameof(MineMechanics), "Mine mechanics cannot be null."));
                return;
            }

            if (!double.IsFinite(MineMechanics.HitWindowMs) || MineMechanics.HitWindowMs < 0.0 || MineMechanics.HitWindowMs > TimingWindowBounds.MaxMs)
                errors.Add(new("ERR_RULESET_MINE_WINDOW_RANGE", "MineMechanics.HitWindowMs", "Mine hit window must be within [0, 500] ms."));

            if (!double.IsFinite(MineMechanics.PenaltyPoints) || MineMechanics.PenaltyPoints > 0.0)
                errors.Add(new("ERR_RULESET_MINE_PENALTY_INVALID", "MineMechanics.PenaltyPoints", "Mine penalty points must be finite and less than or equal to 0."));
        }

        private void ValidateGrades(List<RulesetValidationError> errors)
        {
            if (Grades is null)
            {
                errors.Add(new("ERR_RULESET_GRADES_MISSING", nameof(Grades), "Grades list cannot be null."));
                return;
            }

            for (int i = 0; i < Grades.Count; i++)
            {
                var g = Grades[i];
                string prefix = $"Grades[{i}]";
                if (g is null)
                {
                    errors.Add(new("ERR_RULESET_GRADE_NULL", prefix, $"Grade {i} cannot be null."));
                    continue;
                }
                if (string.IsNullOrWhiteSpace(g.Name))
                    errors.Add(new("ERR_RULESET_GRADE_NAME_EMPTY", $"{prefix}.Name", $"Grade {i} must have a non-empty name."));
                if (!IsValidColorHex(g.ColorHex))
                    errors.Add(new("ERR_RULESET_COLOR_INVALID", $"{prefix}.ColorHex", $"Grade {i} color '{g.ColorHex}' must be #RRGGBB or #RRGGBBAA."));
                if (!double.IsFinite(g.MinAccuracy) || g.MinAccuracy < 0.0 || g.MinAccuracy > 100.0)
                    errors.Add(new("ERR_RULESET_GRADE_ACCURACY_RANGE", $"{prefix}.MinAccuracy", $"Grade {i} minimum accuracy must be within [0, 100]."));
            }
        }

        private void ValidateLamps(List<RulesetValidationError> errors, int tierCount)
        {
            if (Lamps is null)
            {
                errors.Add(new("ERR_RULESET_LAMPS_MISSING", nameof(Lamps), "Lamps list cannot be null."));
                return;
            }

            for (int i = 0; i < Lamps.Count; i++)
            {
                var l = Lamps[i];
                string prefix = $"Lamps[{i}]";
                if (l is null)
                {
                    errors.Add(new("ERR_RULESET_LAMP_NULL", prefix, $"Lamp {i} cannot be null."));
                    continue;
                }
                if (string.IsNullOrWhiteSpace(l.Name))
                    errors.Add(new("ERR_RULESET_LAMP_NAME_EMPTY", $"{prefix}.Name", $"Lamp {i} must have a non-empty name."));
                if (!IsValidColorHex(l.ColorHex))
                    errors.Add(new("ERR_RULESET_COLOR_INVALID", $"{prefix}.ColorHex", $"Lamp {i} color '{l.ColorHex}' must be #RRGGBB or #RRGGBBAA."));
                if (!Enum.IsDefined(l.Kind))
                    errors.Add(new("ERR_RULESET_LAMP_KIND_INVALID", $"{prefix}.Kind", $"Lamp {i} kind is invalid."));
                if (l.Threshold < 0)
                    errors.Add(new("ERR_RULESET_LAMP_THRESHOLD_NEGATIVE", $"{prefix}.Threshold", $"Lamp {i} threshold must be non-negative."));
                if (l.Kind == LampRuleKind.JudgementAtMost && (l.JudgementIndex < 0 || l.JudgementIndex >= tierCount))
                    errors.Add(new("ERR_RULESET_LAMP_INDEX_INVALID", $"{prefix}.JudgementIndex",
                        $"Lamp {i} judgement index {l.JudgementIndex} is outside 0..{Math.Max(0, tierCount - 1)}."));
            }
        }

        /// <summary>
        /// Computes a deterministic lowercase 64-character SHA-256 hex digest over behavioral fields only.
        /// Cosmetic edits (names, descriptions, colors, decimal places) do not change this hash.
        /// </summary>
        public string CalculateFunctionalHash()
        {
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Span<byte> buf8 = stackalloc byte[8];
            Span<byte> buf4 = stackalloc byte[4];
            Span<byte> buf1 = stackalloc byte[1];

            hasher.AppendData(HashDomainTag);

            // TargetMode: -1 for null, else (int)GameMode.
            WriteInt32(hasher, buf4, TargetMode.HasValue ? (int)TargetMode.Value : -1);

            // Judgements: behavioral fields only (BreaksCombo + TimingWindow).
            int tierCount = Judgements?.Count ?? 0;
            WriteInt32(hasher, buf4, tierCount);
            for (int i = 0; i < tierCount; i++)
            {
                var tier = Judgements![i];
                WriteBool(hasher, buf1, tier?.BreaksCombo ?? false);
                WriteOptionalWindow(hasher, buf1, buf8, tier?.TimingWindow);
            }

            // Accuracy model.
            var acc = Accuracy ?? new CustomAccuracyModel();
            WriteInt32(hasher, buf4, (int)acc.Kind);
            if (acc.Kind == CustomAccuracyKind.DiscretePoints)
            {
                var pts = acc.PointsPerJudgement ?? Array.Empty<double>();
                WriteInt32(hasher, buf4, pts.Length);
                for (int i = 0; i < pts.Length; i++)
                    WriteDouble(hasher, buf8, pts[i]);
            }
            else
            {
                WriteInt32(hasher, buf4, acc.JudgeLevel);
            }

            // Hit mechanics.
            var hit = HitMechanics ?? new CustomHitMechanics();
            WriteInt32(hasher, buf4, (int)hit.NotePriority);
            WriteBool(hasher, buf1, hit.GhostTapJudgement.HasValue);
            WriteInt32(hasher, buf4, hit.GhostTapJudgement ?? -1);

            // Hold mechanics (only active fields for the selected kind).
            var hold = HoldMechanics ?? new CustomHoldMechanics();
            WriteInt32(hasher, buf4, (int)hold.Kind);
            switch (hold.Kind)
            {
                case CustomHoldKind.OnlyRequireHold:
                    WriteDouble(hasher, buf8, hold.ReleaseGraceMs);
                    break;
                case CustomHoldKind.HeadOrDropPenalty:
                    WriteDouble(hasher, buf8, hold.ReleaseGraceMs);
                    WriteInt32(hasher, buf4, hold.DroppedJudgement);
                    WriteInt32(hasher, buf4, hold.OverheldJudgement);
                    break;
                case CustomHoldKind.JudgeReleasesSeparately:
                    WriteInt32(hasher, buf4, hold.DroppedJudgement);
                    WriteInt32(hasher, buf4, hold.OverheldJudgement);
                    var rws = hold.ReleaseWindows ?? Array.Empty<TimingWindowBounds?>();
                    WriteInt32(hasher, buf4, rws.Length);
                    for (int i = 0; i < rws.Length; i++)
                        WriteOptionalWindow(hasher, buf1, buf8, rws[i]);
                    break;
            }

            // Mine mechanics.
            var mine = MineMechanics ?? new CustomMineMechanics();
            WriteBool(hasher, buf1, mine.Enabled);
            if (mine.Enabled)
            {
                WriteDouble(hasher, buf8, mine.HitWindowMs);
                WriteDouble(hasher, buf8, mine.PenaltyPoints);
                WriteBool(hasher, buf1, mine.BreaksCombo);
            }

            // Grade thresholds (MinAccuracy only, sorted ascending).
            var gradeMins = Grades is null
                ? Array.Empty<double>()
                : Grades.Where(g => g is not null).Select(g => NormalizeZero(g.MinAccuracy)).OrderBy(x => x).ToArray();
            WriteInt32(hasher, buf4, gradeMins.Length);
            for (int i = 0; i < gradeMins.Length; i++)
                WriteDouble(hasher, buf8, gradeMins[i]);

            // Lamp rules (Kind, Threshold, active JudgementIndex only, sorted canonically).
            var lampKeys = Lamps is null
                ? Array.Empty<(int Kind, int Threshold, int JudgementIndex)>()
                : Lamps.Where(l => l is not null)
                    .Select(l => (Kind: (int)l.Kind, Threshold: l.Threshold, JudgementIndex: l.Kind == LampRuleKind.JudgementAtMost ? l.JudgementIndex : 0))
                    .OrderBy(k => k.Kind).ThenBy(k => k.JudgementIndex).ThenBy(k => k.Threshold)
                    .ToArray();
            WriteInt32(hasher, buf4, lampKeys.Length);
            for (int i = 0; i < lampKeys.Length; i++)
            {
                WriteInt32(hasher, buf4, lampKeys[i].Kind);
                WriteInt32(hasher, buf4, lampKeys[i].Threshold);
                WriteInt32(hasher, buf4, lampKeys[i].JudgementIndex);
            }

            return Convert.ToHexStringLower(hasher.GetHashAndReset());
        }

        /// <summary>Returns the canonical 12-character lowercase prefix of <see cref="CalculateFunctionalHash"/>.</summary>
        public string CalculateShortFunctionalHash() => CalculateFunctionalHash()[..ShortFunctionalHashLength];

        private static int ReindexAfterRemoval(int current, int removedIndex, int newCount)
        {
            if (current > removedIndex) return current - 1;
            if (current == removedIndex) return Math.Min(removedIndex, newCount - 1);
            return current;
        }

        private static bool IsValidTimingWindow(TimingWindowBounds w) =>
            double.IsFinite(w.EarlyMs)
            && double.IsFinite(w.LateMs)
            && w.EarlyMs >= TimingWindowBounds.MinMs
            && w.EarlyMs <= 0.0
            && w.LateMs >= 0.0
            && w.LateMs <= TimingWindowBounds.MaxMs;

        private static bool IsValidColorHex(string? hex)
        {
            if (string.IsNullOrEmpty(hex) || hex[0] != '#')
                return false;
            if (hex.Length != 7 && hex.Length != 9)
                return false;
            for (int i = 1; i < hex.Length; i++)
            {
                char c = hex[i];
                bool isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!isHex) return false;
            }
            return true;
        }

        private static double NormalizeZero(double value) => value == 0.0 ? 0.0 : value;

        private static void WriteBool(IncrementalHash hasher, Span<byte> buf1, bool value)
        {
            buf1[0] = value ? (byte)1 : (byte)0;
            hasher.AppendData(buf1);
        }

        private static void WriteInt32(IncrementalHash hasher, Span<byte> buf4, int value)
        {
            BinaryPrimitives.WriteInt32LittleEndian(buf4, value);
            hasher.AppendData(buf4);
        }

        private static void WriteDouble(IncrementalHash hasher, Span<byte> buf8, double value)
        {
            long bits = BitConverter.DoubleToInt64Bits(NormalizeZero(value));
            BinaryPrimitives.WriteInt64LittleEndian(buf8, bits);
            hasher.AppendData(buf8);
        }

        private static void WriteOptionalWindow(IncrementalHash hasher, Span<byte> buf1, Span<byte> buf8, TimingWindowBounds? window)
        {
            if (window is TimingWindowBounds w)
            {
                WriteBool(hasher, buf1, true);
                WriteDouble(hasher, buf8, w.EarlyMs);
                WriteDouble(hasher, buf8, w.LateMs);
            }
            else
            {
                WriteBool(hasher, buf1, false);
            }
        }
    }
}
