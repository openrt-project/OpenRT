using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

namespace OpenRT.UI.Audit
{
    /// <summary>
    /// The human-readable result of an audit run (<c>audit.html</c>): one self-contained page with inline style, no scripts and no
    /// network requests, that reads the same with scripting off and prints cleanly.
    /// </summary>
    public static class UiAuditHtml
    {
        private const int WorstCount = 10;
        private const int ExampleCount = 4;
        private const int ExampleLength = 48;

        private const string Style = @"
:root { color-scheme: light dark; --bg: #ffffff; --fg: #1c1e21; --muted: #5a5f66; --line: #d8dbe0; --card: #f4f5f7; --good: #17692f; --mid: #8a5a00; --poor: #a8201a; --none: #5a5f66; }
@media (prefers-color-scheme: dark) { :root { --bg: #14161a; --fg: #e8eaed; --muted: #a2a8b0; --line: #343840; --card: #1d2026; --good: #6fd08a; --mid: #e3b34d; --poor: #ff8a80; --none: #a2a8b0; } }
* { box-sizing: border-box; }
body { margin: 0 auto; max-width: 78rem; padding: 1.5rem 1rem 4rem; background: var(--bg); color: var(--fg); font: 15px/1.5 system-ui, -apple-system, 'Segoe UI', Roboto, 'Helvetica Neue', Arial, sans-serif; }
h1 { font-size: 1.6rem; margin: 0 0 .25rem; }
h2 { font-size: 1.2rem; margin: 2.2rem 0 .6rem; border-bottom: 1px solid var(--line); padding-bottom: .25rem; }
p, li { max-width: 60rem; }
.muted { color: var(--muted); }
code, .mono { font-family: ui-monospace, 'Cascadia Code', 'SF Mono', Consolas, 'Liberation Mono', monospace; font-size: .92em; }
.scores { display: flex; flex-wrap: wrap; gap: .8rem; margin: 1rem 0; }
.card { background: var(--card); border: 1px solid var(--line); border-radius: 8px; padding: .7rem 1rem; min-width: 11rem; }
.card .value { font-size: 2rem; font-weight: 600; line-height: 1.2; }
.card .label { color: var(--muted); }
.good { color: var(--good); } .mid { color: var(--mid); } .poor { color: var(--poor); } .none { color: var(--none); }
.table-wrap { overflow-x: auto; }
table { border-collapse: collapse; width: 100%; margin: .5rem 0 1rem; }
th, td { text-align: left; padding: .3rem .6rem; border-bottom: 1px solid var(--line); vertical-align: top; }
th { color: var(--muted); font-weight: 600; white-space: nowrap; }
td.num, th.num { text-align: right; font-variant-numeric: tabular-nums; }
.badge { display: inline-block; padding: 0 .45rem; border: 1px solid currentColor; border-radius: 4px; font-size: .85em; white-space: nowrap; }
.sev-fail { color: var(--poor); } .sev-warn { color: var(--mid); } .sev-info { color: var(--muted); } .sev-notChecked { color: var(--muted); }
details { border: 1px solid var(--line); border-radius: 8px; margin: .5rem 0; padding: 0 .8rem; }
details[open] { padding-bottom: .4rem; }
summary { cursor: pointer; padding: .5rem 0; font-weight: 600; }
summary .meta { font-weight: 400; color: var(--muted); margin-left: .6rem; }
a { color: inherit; }
@media print {
  :root { color-scheme: light; --bg: #ffffff; --fg: #000000; --muted: #444444; --line: #bbbbbb; --card: #ffffff; --good: #000000; --mid: #000000; --poor: #000000; --none: #000000; }
  body { max-width: none; padding: 0; font-size: 11px; }
  .table-wrap { overflow: visible; }
  table, tr, .card { break-inside: avoid; }
  details { break-inside: auto; }
  a[href] { text-decoration: none; }
}
";

        /// <summary>The run as one HTML page.</summary>
        public static string Render(UiRunAudit run, DateTime generatedUtc)
        {
            var rules = run.Rules;
            var runScores = UiAudits.RunScores(run);
            var totals = UiAudits.Totals(run);
            var sb = new StringBuilder(1 << 20);

            sb.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n");
            sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
            sb.Append("<title>OpenRT interface audit</title>\n<style>").Append(Style).Append("</style>\n</head>\n<body>\n");

            sb.Append("<h1>OpenRT interface audit</h1>\n");
            sb.Append("<p class=\"muted\">Run ").Append(generatedUtc.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture))
                .Append(", ").Append(run.Shots.Count).Append(" snapshots on the 1920x1080 canvas. Phase 1 audits the text drawn through the UI kit.</p>\n");
            sb.Append("<p>Each audit passes or fails as a whole in a snapshot: one failing element fails it. A category score is the weighted share of its audits that passed, 0 to 100, and a run score is the mean over the snapshots that have one. Information and not-checked items never change a score.</p>\n");

            AppendRunScores(sb, rules, runScores);
            AppendTotals(sb, rules, totals);
            AppendRules(sb, rules);
            AppendWorst(sb, run);
            AppendOverview(sb, run);
            AppendShots(sb, run);

            sb.Append("</body>\n</html>\n");
            return sb.ToString();
        }

        private static void AppendRunScores(StringBuilder sb, UiAuditRules rules, IReadOnlyList<UiCategoryScore> scores)
        {
            sb.Append("<h2>Run scores</h2>\n<div class=\"scores\">\n");
            foreach (var category in rules.Categories)
            {
                var score = scores.FirstOrDefault(s => s.Category == category.Id)?.Score;
                sb.Append("<div class=\"card\"><div class=\"value ").Append(ScoreClass(score)).Append("\">").Append(ScoreText(score)).Append("</div><div class=\"label\">")
                    .Append(Encode(category.Title)).Append(category.Measured ? string.Empty : " (not measured yet)").Append("</div></div>\n");
            }
            sb.Append("</div>\n");
        }

        private static void AppendTotals(StringBuilder sb, UiAuditRules rules, IReadOnlyList<UiAuditTally> totals)
        {
            sb.Append("<h2>Audits</h2>\n<div class=\"table-wrap\"><table>\n<thead><tr><th>Audit</th><th>Category</th><th class=\"num\">Weight</th><th class=\"num\">Checked</th><th class=\"num\">Fail</th><th class=\"num\">Warn</th><th class=\"num\">Info</th><th class=\"num\">Not checked</th></tr></thead>\n<tbody>\n");
            foreach (var audit in rules.Audits)
            {
                var tally = totals.First(t => t.AuditId == audit.Id);
                sb.Append("<tr><td>").Append(Encode(audit.Title)).Append(" <span class=\"muted mono\">").Append(Encode(audit.Id)).Append("</span></td><td>")
                    .Append(Encode(audit.Category)).Append("</td><td class=\"num\">").Append(rules.Weight(audit).ToString("0.##", CultureInfo.InvariantCulture))
                    .Append("</td><td class=\"num\">").Append(tally.Checked).Append("</td><td class=\"num\">").Append(tally.Fail)
                    .Append("</td><td class=\"num\">").Append(tally.Warn).Append("</td><td class=\"num\">").Append(tally.Info)
                    .Append("</td><td class=\"num\">").Append(tally.NotChecked).Append("</td></tr>\n");
            }
            sb.Append("</tbody></table></div>\n");
        }

        private static void AppendRules(StringBuilder sb, UiAuditRules rules)
        {
            sb.Append("<h2>Thresholds</h2>\n<div class=\"table-wrap\"><table>\n<thead><tr><th>Audit</th><th>Rule</th><th>Value</th><th>Source</th></tr></thead>\n<tbody>\n");
            foreach (var line in rules.Describe())
            {
                sb.Append("<tr><td class=\"mono\">").Append(Encode(line.AuditId)).Append("</td><td>").Append(Encode(line.Name)).Append("</td><td>")
                    .Append(Encode(line.Value)).Append("</td><td class=\"muted\">").Append(Encode(line.Source)).Append("</td></tr>\n");
            }
            sb.Append("</tbody></table></div>\n");
        }

        private static void AppendWorst(StringBuilder sb, UiRunAudit run)
        {
            var worst = UiAudits.Worst(run, WorstCount);
            sb.Append("<h2>Worst findings</h2>\n");
            if (worst.Count == 0)
            {
                sb.Append("<p class=\"muted\">No failures or warnings.</p>\n");
                return;
            }
            sb.Append("<div class=\"table-wrap\"><table>\n<thead><tr><th>Severity</th><th>Audit</th><th>Text</th><th>Kind</th><th class=\"num\">Value</th><th class=\"num\">Needs</th><th>First seen in</th></tr></thead>\n<tbody>\n");
            foreach (var (shot, finding) in worst)
            {
                sb.Append("<tr><td>").Append(Badge(finding.Severity)).Append("</td><td class=\"mono\">").Append(Encode(finding.AuditId)).Append("</td><td>")
                    .Append(Encode(Shorten(finding.Text, ExampleLength))).Append("</td><td>").Append(Encode(finding.Group)).Append("</td><td class=\"num\">")
                    .Append(Value(finding.Measured, finding.Unit)).Append("</td><td class=\"num\">").Append(Value(finding.Threshold, finding.Unit))
                    .Append("</td><td><a href=\"#").Append(Anchor(shot)).Append("\">").Append(Encode(shot)).Append("</a></td></tr>\n");
            }
            sb.Append("</tbody></table></div>\n");
        }

        private static void AppendOverview(StringBuilder sb, UiRunAudit run)
        {
            sb.Append("<h2>Snapshots</h2>\n<div class=\"table-wrap\"><table>\n<thead><tr><th>Snapshot</th>");
            foreach (var category in run.Rules.Categories) sb.Append("<th class=\"num\">").Append(Encode(category.Title)).Append("</th>");
            sb.Append("<th class=\"num\">Fail</th><th class=\"num\">Warn</th><th class=\"num\">Info</th><th class=\"num\">Not checked</th><th class=\"num\">Texts</th></tr></thead>\n<tbody>\n");
            foreach (var shot in run.Shots)
            {
                sb.Append("<tr><td><a href=\"#").Append(Anchor(shot.Shot)).Append("\">").Append(Encode(shot.Shot)).Append("</a></td>");
                foreach (var category in run.Rules.Categories)
                {
                    var score = shot.Scores.FirstOrDefault(s => s.Category == category.Id)?.Score;
                    sb.Append("<td class=\"num ").Append(ScoreClass(score)).Append("\">").Append(ScoreText(score)).Append("</td>");
                }
                sb.Append("<td class=\"num\">").Append(shot.Audits.Sum(t => t.Fail)).Append("</td><td class=\"num\">").Append(shot.Audits.Sum(t => t.Warn))
                    .Append("</td><td class=\"num\">").Append(shot.Audits.Sum(t => t.Info)).Append("</td><td class=\"num\">").Append(shot.Audits.Sum(t => t.NotChecked))
                    .Append("</td><td class=\"num\">").Append(shot.TextCount).Append("</td></tr>\n");
            }
            sb.Append("</tbody></table></div>\n");
        }

        private static void AppendShots(StringBuilder sb, UiRunAudit run)
        {
            // A closed <details> stays closed when printed, so every snapshot that has something to show is open and a printout
            // carries every finding.
            sb.Append("<h2>Findings by snapshot</h2>\n<p class=\"muted\">Findings of the same kind are folded into one line with a count and a few examples.</p>\n");
            foreach (var shot in run.Shots)
            {
                int fail = shot.Audits.Sum(t => t.Fail), warn = shot.Audits.Sum(t => t.Warn);
                var listed = shot.Findings.Where(f => f.Severity != UiSeverity.NotChecked).ToList();
                var notChecked = shot.Findings.Where(f => f.Severity == UiSeverity.NotChecked).GroupBy(f => f.Group).OrderByDescending(g => g.Count()).ToList();

                sb.Append("<details id=\"").Append(Anchor(shot.Shot)).Append('"').Append(listed.Count > 0 || notChecked.Count > 0 ? " open" : string.Empty)
                    .Append("><summary>").Append(Encode(shot.Shot))
                    .Append("<span class=\"meta\">").Append(fail).Append(" fail, ").Append(warn).Append(" warn, ").Append(shot.TextCount).Append(" texts");
                if (shot.Unattributed > 0) sb.Append(", ").Append(shot.Unattributed).Append(" not attributed");
                sb.Append("</span></summary>\n");

                if (listed.Count == 0) sb.Append("<p class=\"muted\">Nothing to report.</p>\n");
                else AppendGroups(sb, run.Rules, listed);

                if (notChecked.Count > 0)
                {
                    sb.Append("<p class=\"muted\">Not checked for contrast: ")
                        .Append(string.Join("; ", notChecked.Select(g => $"{Encode(g.Key)} ({g.Count()})"))).Append(".</p>\n");
                }
                sb.Append("</details>\n");
            }
        }

        private static void AppendGroups(StringBuilder sb, UiAuditRules rules, List<UiFinding> findings)
        {
            sb.Append("<div class=\"table-wrap\"><table>\n<thead><tr><th>Severity</th><th>Audit</th><th>Kind</th><th class=\"num\">Value</th><th class=\"num\">Needs</th><th class=\"num\">Count</th><th>Examples</th></tr></thead>\n<tbody>\n");
            var groups = findings
                .GroupBy(f => (f.AuditId, f.Severity, f.Group))
                .OrderBy(g => g.Key.Severity)
                .ThenBy(g => rules.Audits.Select(a => a.Id).ToList().IndexOf(g.Key.AuditId))
                .ThenByDescending(g => g.Count());
            foreach (var group in groups)
            {
                var first = group.First();
                var examples = group.Select(f => f.Text).Distinct().Take(ExampleCount).Select(t => "“" + Encode(Shorten(t, ExampleLength)) + "”");
                sb.Append("<tr><td>").Append(Badge(first.Severity)).Append("</td><td class=\"mono\">").Append(Encode(first.AuditId)).Append("</td><td>")
                    .Append(Encode(first.Group)).Append("</td><td class=\"num\">").Append(first.Threshold > 0 ? Value(first.Measured, first.Unit) : string.Empty)
                    .Append("</td><td class=\"num\">").Append(first.Threshold > 0 ? Value(first.Threshold, first.Unit) : string.Empty)
                    .Append("</td><td class=\"num\">").Append(group.Count()).Append("</td><td>").Append(string.Join(", ", examples)).Append("</td></tr>\n");
            }
            sb.Append("</tbody></table></div>\n");
        }

        private static string Badge(UiSeverity severity) =>
            $"<span class=\"badge sev-{UiAuditJson.Severity(severity)}\">{UiAuditJson.Severity(severity)}</span>";

        private static string ScoreText(double? score) => score is { } value ? Math.Round(value, 0).ToString("0", CultureInfo.InvariantCulture) : "n/a";

        private static string ScoreClass(double? score) => score switch
        {
            null => "none",
            >= 90 => "good",
            >= 50 => "mid",
            _ => "poor"
        };

        private static string Value(double value, string unit) =>
            value.ToString("0.##", CultureInfo.InvariantCulture) + (unit == ":1" ? ":1" : unit.Length > 0 ? " " + unit : string.Empty);

        private static string Shorten(string text, int length) => text.Length <= length ? text : text[..(length - 1)] + "…";

        // Snapshot names are digits, lower-case letters and hyphens, so they are valid ids as they are.
        private static string Anchor(string shot) => "shot-" + Encode(shot);

        private static string Encode(string text) => WebUtility.HtmlEncode(text);
    }
}
