using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace OpenRT.UI.Audit
{
    /// <summary>A number an audit holds elements against, with where the number comes from.</summary>
    public sealed record UiThreshold(double Value, string Unit, string Source);

    /// <summary>A score category such as Accessibility. A category the rules mark <paramref name="NotMeasured"/> shows no score yet.</summary>
    public sealed record UiCategoryRule(string Id, string Title, bool NotMeasured = false)
    {
        public bool Measured => !NotMeasured;
    }

    /// <summary>
    /// What every audit declares: its category, its impact (a name from the rules' impact scale, whose number is the audit's
    /// weight in the category score), and the severities that count as the audit failing in a shot.
    /// </summary>
    public sealed record UiAuditInfo(string Id, string Category, string Impact, string Title, IReadOnlyList<UiSeverity> ScoredSeverities);

    public sealed record UiTextSizeRule(UiAuditInfo Audit, UiThreshold FailBelowFontSize, UiThreshold WarnBelowBodyHeight);

    public sealed record UiTextContrastRule(UiAuditInfo Audit, UiThreshold NormalText, UiThreshold LargeText, UiThreshold LargeTextBodyHeight, UiThreshold InactiveText);

    /// <summary>A cut text is a warning in the roles listed and information in every other.</summary>
    public sealed record UiCutTextRule(UiAuditInfo Audit, IReadOnlyList<UiTextRole> WarnRoles, string Source);

    /// <summary>
    /// The thresholds, weights and categories of the interface audit, read from <c>Resources/UiAudit/rules.json</c> so that a
    /// threshold changes in that file only, together with its source.
    /// </summary>
    public sealed record UiAuditRules(
        int Version,
        IReadOnlyDictionary<string, double> ImpactScale,
        IReadOnlyList<UiCategoryRule> Categories,
        UiTextSizeRule TextSize,
        UiTextContrastRule TextContrast,
        UiCutTextRule CutText)
    {
        public const string InvalidCode = "ERR_UI_AUDIT_RULES_INVALID";

        private static readonly JsonSerializerSettings Settings = new()
        {
            MissingMemberHandling = MissingMemberHandling.Error,
            Converters = { new StringEnumConverter() }
        };

        private static readonly object DefaultLock = new();
        private static UiAuditRules? defaultRules;

        /// <summary>Where the game ships the rules: next to the executable.</summary>
        public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "Resources", "UiAudit", "rules.json");

        /// <summary>The shipped rules, read once. Throws <see cref="InvalidDataException"/> (ERR_UI_AUDIT_RULES_INVALID) while they cannot be read.</summary>
        public static UiAuditRules Default
        {
            get
            {
                lock (DefaultLock) return defaultRules ??= Load(DefaultPath);
            }
        }

        /// <summary>Reads a rules file. Throws <see cref="InvalidDataException"/> when it is missing or malformed.</summary>
        public static UiAuditRules Load(string path)
        {
            try
            {
                return Parse(File.ReadAllText(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new InvalidDataException($"{InvalidCode}: cannot read {path}: {ex.Message}", ex);
            }
        }

        /// <summary>Parses rules JSON. Throws <see cref="InvalidDataException"/> when it is malformed or names something it does not define.</summary>
        public static UiAuditRules Parse(string json)
        {
            UiAuditRules? rules;
            try
            {
                rules = JsonConvert.DeserializeObject<UiAuditRules>(json, Settings);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"{InvalidCode}: {ex.Message}", ex);
            }
            if (rules == null) throw new InvalidDataException($"{InvalidCode}: the rules are empty");
            rules.Validate();
            return rules;
        }

        /// <summary>Every audit, in the order a report lists them.</summary>
        public IReadOnlyList<UiAuditInfo> Audits => new[] { TextSize.Audit, TextContrast.Audit, CutText.Audit };

        /// <summary>The weight of <paramref name="audit"/> in its category: the number its impact name stands for.</summary>
        public double Weight(UiAuditInfo audit) => ImpactScale[audit.Impact];

        /// <summary>One threshold of an audit, written for a report: its name, value with unit, and source.</summary>
        public sealed record Line(string AuditId, string Name, string Value, string Source);

        /// <summary>Every threshold the audits use, for the report to print beside its results.</summary>
        public IReadOnlyList<Line> Describe()
        {
            static string Show(UiThreshold t)
            {
                string value = t.Value.ToString("0.##", CultureInfo.InvariantCulture);
                return t.Unit == ":1" ? value + ":1" : $"{value} {t.Unit}";
            }
            return new[]
            {
                new Line(TextSize.Audit.Id, FailBelowFontSizeRule, Show(TextSize.FailBelowFontSize), TextSize.FailBelowFontSize.Source),
                new Line(TextSize.Audit.Id, WarnBelowBodyHeightRule, Show(TextSize.WarnBelowBodyHeight), TextSize.WarnBelowBodyHeight.Source),
                new Line(TextContrast.Audit.Id, NormalTextRule, Show(TextContrast.NormalText), TextContrast.NormalText.Source),
                new Line(TextContrast.Audit.Id, LargeTextRule, Show(TextContrast.LargeText), TextContrast.LargeText.Source),
                new Line(TextContrast.Audit.Id, LargeTextBodyHeightRule, Show(TextContrast.LargeTextBodyHeight), TextContrast.LargeTextBodyHeight.Source),
                new Line(TextContrast.Audit.Id, InactiveTextRule, Show(TextContrast.InactiveText), TextContrast.InactiveText.Source),
                new Line(CutText.Audit.Id, WarnRolesRule, string.Join(", ", CutText.WarnRoles), CutText.Source)
            };
        }

        // The names of the thresholds as <see cref="Describe"/> prints them; a finding names the rule it was held to.
        public const string FailBelowFontSizeRule = "fail below font size";
        public const string WarnBelowBodyHeightRule = "warn below body height";
        public const string NormalTextRule = "normal text";
        public const string LargeTextRule = "large text";
        public const string LargeTextBodyHeightRule = "large text from body height";
        public const string InactiveTextRule = "inactive text";
        public const string WarnRolesRule = "warns in roles";

        // The deserializer leaves anything the file left out as null or zero, and rejects only names it does not know, so every
        // object, string and number the audits read is checked here: a rule that is missing must stop the run at load, not fail
        // later inside a frame.
        private void Validate()
        {
            static InvalidDataException Invalid(string what) => new($"{InvalidCode}: {what}");
            static void Text(string? value, string what)
            {
                if (string.IsNullOrWhiteSpace(value)) throw Invalid($"{what} is missing");
            }
            static void Threshold(UiThreshold? threshold, string what)
            {
                if (threshold == null) throw Invalid($"{what} is missing");
                if (!(threshold.Value > 0) || double.IsInfinity(threshold.Value)) throw Invalid($"{what} needs a value above zero");
                Text(threshold.Unit, $"{what} unit");
                Text(threshold.Source, $"{what} source");
            }

            if (Version < 1) throw Invalid("version is missing");
            if (ImpactScale == null || ImpactScale.Count == 0) throw Invalid("impactScale is missing");
            foreach (var (name, weight) in ImpactScale)
            {
                if (!(weight > 0)) throw Invalid($"impactScale '{name}' needs a weight above zero");
            }
            if (Categories == null || Categories.Count == 0) throw Invalid("categories is missing");
            foreach (var category in Categories)
            {
                if (category == null) throw Invalid("categories holds an empty entry");
                Text(category.Id, "a category id");
                Text(category.Title, $"category '{category.Id}' title");
            }
            if (Categories.Select(c => c.Id).Distinct().Count() != Categories.Count) throw Invalid("two categories share an id");

            if (TextSize == null) throw Invalid("textSize is missing");
            if (TextContrast == null) throw Invalid("textContrast is missing");
            if (CutText == null) throw Invalid("cutText is missing");
            foreach (var audit in new[] { TextSize.Audit, TextContrast.Audit, CutText.Audit })
            {
                if (audit == null) throw Invalid("an audit block is missing");
                Text(audit.Id, "an audit id");
                Text(audit.Title, $"audit '{audit.Id}' title");
                Text(audit.Impact, $"audit '{audit.Id}' impact");
                Text(audit.Category, $"audit '{audit.Id}' category");
                if (audit.ScoredSeverities == null || audit.ScoredSeverities.Count == 0)
                    throw Invalid($"audit '{audit.Id}' scoredSeverities is missing or empty");
                if (!ImpactScale.ContainsKey(audit.Impact))
                    throw Invalid($"audit '{audit.Id}' has impact '{audit.Impact}', which the impact scale does not define");
                if (Categories.All(c => c.Id != audit.Category))
                    throw Invalid($"audit '{audit.Id}' is in category '{audit.Category}', which is not declared");
            }
            if (Audits.Select(a => a.Id).Distinct().Count() != Audits.Count) throw Invalid("two audits share an id");

            Threshold(TextSize.FailBelowFontSize, "textSize.failBelowFontSize");
            Threshold(TextSize.WarnBelowBodyHeight, "textSize.warnBelowBodyHeight");
            Threshold(TextContrast.NormalText, "textContrast.normalText");
            Threshold(TextContrast.LargeText, "textContrast.largeText");
            Threshold(TextContrast.LargeTextBodyHeight, "textContrast.largeTextBodyHeight");
            Threshold(TextContrast.InactiveText, "textContrast.inactiveText");
            if (CutText.WarnRoles == null) throw Invalid("cutText.warnRoles is missing");
            Text(CutText.Source, "cutText.source");
        }
    }
}
