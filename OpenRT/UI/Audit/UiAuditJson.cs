using System;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenRT.Graphics;

namespace OpenRT.UI.Audit
{
    /// <summary>
    /// The machine-readable result of an audit run (<c>audit.json</c>). Each threshold's source is written once, with the rules; a
    /// finding names its rule. Text that could not be checked is counted per shot and reason, not listed.
    /// </summary>
    public static class UiAuditJson
    {
        public const int Version = 1;

        /// <summary>The run as JSON: the rules, the scores of the run, and for every shot its scores, tallies and findings.</summary>
        public static string Render(UiRunAudit run, DateTime generatedUtc)
        {
            var root = new JObject
            {
                ["version"] = Version,
                ["generated"] = generatedUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
                ["canvas"] = "1920x1080",
                ["rules"] = new JArray(run.Rules.Audits.Select(audit => new JObject
                {
                    ["id"] = audit.Id,
                    ["title"] = audit.Title,
                    ["category"] = audit.Category,
                    ["impact"] = audit.Impact,
                    ["weight"] = run.Rules.Weight(audit),
                    ["scoredSeverities"] = new JArray(audit.ScoredSeverities.Select(Severity)),
                    ["thresholds"] = new JArray(run.Rules.Describe().Where(l => l.AuditId == audit.Id).Select(l => new JObject
                    {
                        ["name"] = l.Name,
                        ["value"] = l.Value,
                        ["source"] = l.Source
                    }))
                })),
                ["run"] = new JObject
                {
                    ["shots"] = run.Shots.Count,
                    ["scores"] = Scores(UiAudits.RunScores(run)),
                    ["audits"] = new JArray(UiAudits.Totals(run).Select(Tally))
                },
                ["shots"] = new JArray(run.Shots.Select(Shot))
            };
            return root.ToString(Formatting.Indented);
        }

        private static JObject Shot(UiShotAudit shot) => new()
        {
            ["shot"] = shot.Shot,
            ["texts"] = shot.TextCount,
            ["unattributed"] = shot.Unattributed,
            ["scores"] = Scores(shot.Scores),
            ["audits"] = new JArray(shot.Audits.Select(Tally)),
            ["notChecked"] = new JArray(shot.Findings
                .Where(f => f.Severity == UiSeverity.NotChecked)
                .GroupBy(f => (f.AuditId, f.Group))
                .Select(g => new JObject { ["audit"] = g.Key.AuditId, ["reason"] = g.Key.Group, ["count"] = g.Count() })),
            ["findings"] = new JArray(shot.Findings.Where(f => f.Severity != UiSeverity.NotChecked).Select(Finding))
        };

        private static JObject Scores(System.Collections.Generic.IEnumerable<UiCategoryScore> scores)
        {
            var result = new JObject();
            foreach (var score in scores) result[score.Category] = score.Score is { } value ? Math.Round(value, 1) : null;
            return result;
        }

        private static JObject Tally(UiAuditTally tally) => new()
        {
            ["audit"] = tally.AuditId,
            ["checked"] = tally.Checked,
            ["fail"] = tally.Fail,
            ["warn"] = tally.Warn,
            ["info"] = tally.Info,
            ["notChecked"] = tally.NotChecked
        };

        private static JObject Finding(UiFinding finding) => new()
        {
            ["audit"] = finding.AuditId,
            ["severity"] = Severity(finding.Severity),
            ["text"] = finding.Text,
            ["box"] = Box(finding.Box),
            ["measured"] = Math.Round(finding.Measured, 2),
            ["threshold"] = finding.Threshold,
            ["unit"] = finding.Unit,
            ["group"] = finding.Group,
            ["detail"] = finding.Detail,
            ["rule"] = finding.Rule
        };

        private static JObject Box(RectangleF box) => new()
        {
            ["x"] = Math.Round(box.X, 1),
            ["y"] = Math.Round(box.Y, 1),
            ["w"] = Math.Round(box.Width, 1),
            ["h"] = Math.Round(box.Height, 1)
        };

        /// <summary>The severity as it is written in the rules file and the report: lower case.</summary>
        public static string Severity(UiSeverity severity) => severity switch
        {
            UiSeverity.Fail => "fail",
            UiSeverity.Warn => "warn",
            UiSeverity.Info => "info",
            _ => "notChecked"
        };
    }
}
