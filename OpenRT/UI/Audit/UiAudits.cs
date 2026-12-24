using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRT.Localization;
using OpenRT.UI.Kit;

namespace OpenRT.UI.Audit
{
    /// <summary>
    /// The audits of the texts drawn in one frame, and the scores they add up to. Every function here works on recorded texts
    /// only, so none needs a window.
    /// </summary>
    public static class UiAudits
    {
        /// <summary>The reason given for text a modal's dim layer was drawn over.</summary>
        public const string NotCheckedBehindOverlay = "behind an overlay";

        /// <summary>
        /// Audits the texts of one shot against <paramref name="rules"/>. Text behind a full-canvas overlay is audited on the
        /// screen where nothing covers it, so no audit judges it here; contrast lists it as not checked.
        /// </summary>
        public static UiShotAudit Run(string shot, IReadOnlyList<UiTextRecord> texts, UiAuditRules rules, int unattributed = 0)
        {
            var findings = new List<UiFinding>();
            var uncovered = texts.Where(t => t.Background.Kind != UiBackgroundKind.BehindOverlay).ToList();
            var tallies = new List<UiAuditTally>
            {
                TextSize(uncovered, rules.TextSize, findings),
                TextContrast(texts, rules.TextContrast, findings),
                CutText(uncovered, rules.CutText, findings)
            };
            return new UiShotAudit(shot, texts.Count, unattributed, findings, tallies, Score(rules, tallies));
        }

        /// <summary>
        /// A font under the failing size fails; a font that passes but whose letters are shorter than the recommended body height
        /// warns. The body height comes from the face's glyph outlines, so it differs by face and weight.
        /// </summary>
        public static UiAuditTally TextSize(IReadOnlyList<UiTextRecord> texts, UiTextSizeRule rule, List<UiFinding> findings)
        {
            int fail = 0, warn = 0;
            foreach (var text in texts)
            {
                string group = $"font {Number(text.FontSize)} px, body height {Number(text.BodyHeight)} px";
                string detail = $"{text.Face} {text.Weight}";
                if (text.FontSize < rule.FailBelowFontSize.Value)
                {
                    fail++;
                    findings.Add(new UiFinding(rule.Audit.Id, UiSeverity.Fail, text.Text, text.Box, text.FontSize, rule.FailBelowFontSize.Value,
                        rule.FailBelowFontSize.Unit, UiAuditRules.FailBelowFontSizeRule, group, detail));
                }
                else if (text.BodyHeight < rule.WarnBelowBodyHeight.Value)
                {
                    warn++;
                    findings.Add(new UiFinding(rule.Audit.Id, UiSeverity.Warn, text.Text, text.Box, text.BodyHeight, rule.WarnBelowBodyHeight.Value,
                        rule.WarnBelowBodyHeight.Unit, UiAuditRules.WarnBelowBodyHeightRule, group, detail));
                }
            }
            return new UiAuditTally(rule.Audit.Id, texts.Count, fail, warn, 0, 0);
        }

        /// <summary>
        /// Text on a flat background needs 4.5:1, or 3:1 when it is large or dimmed in place. Text over a picture or a gradient, on
        /// a background the painter did not draw, or behind a full-canvas dim layer is listed as not checked, with the reason as
        /// the finding's group.
        /// </summary>
        public static UiAuditTally TextContrast(IReadOnlyList<UiTextRecord> texts, UiTextContrastRule rule, List<UiFinding> findings)
        {
            int checkedCount = 0, fail = 0, notChecked = 0;
            foreach (var text in texts)
            {
                if (!text.Background.IsFlat)
                {
                    notChecked++;
                    string reason = text.Background.Kind == UiBackgroundKind.BehindOverlay
                        ? NotCheckedBehindOverlay
                        : $"background: {text.Background.Kind.ToString().ToLowerInvariant()}";
                    findings.Add(new UiFinding(rule.Audit.Id, UiSeverity.NotChecked, text.Text, text.Box, 0, 0, rule.NormalText.Unit,
                        UiAuditRules.NormalTextRule, reason, string.Empty));
                    continue;
                }

                checkedCount++;
                var (minimum, kind, name) = text.Inactive ? (rule.InactiveText, "inactive text", UiAuditRules.InactiveTextRule)
                    : text.BodyHeight >= rule.LargeTextBodyHeight.Value ? (rule.LargeText, "large text", UiAuditRules.LargeTextRule)
                    : (rule.NormalText, "normal text", UiAuditRules.NormalTextRule);
                double ratio = UiColourMath.ContrastRatio(text.Colour, text.Background.Colour);
                if (ratio >= minimum.Value) continue;

                fail++;
                findings.Add(new UiFinding(rule.Audit.Id, UiSeverity.Fail, text.Text, text.Box, ratio, minimum.Value, minimum.Unit, name,
                    $"{kind}, {Hex(text.Colour)} on {Hex(text.Background.Colour)}", $"{text.Face} {text.Weight}, font {Number(text.FontSize)} px"));
            }
            return new UiAuditTally(rule.Audit.Id, checkedCount, fail, 0, 0, notChecked);
        }

        /// <summary>A text cut with an ellipsis warns in the roles the rules list and is information everywhere else.</summary>
        public static UiAuditTally CutText(IReadOnlyList<UiTextRecord> texts, UiCutTextRule rule, List<UiFinding> findings)
        {
            int warn = 0, info = 0;
            foreach (var text in texts)
            {
                if (!text.Cut) continue;
                // A text without words shows its name, which may be longer than the words will be.
                bool warns = rule.WarnRoles.Contains(text.Role) && text.Original?.Contains(TextSet.OpenMark) != true;
                if (warns) warn++;
                else info++;
                findings.Add(new UiFinding(rule.Audit.Id, warns ? UiSeverity.Warn : UiSeverity.Info, text.Text, text.Box, 0, 0, string.Empty, UiAuditRules.WarnRolesRule,
                    $"cut text, role {text.Role}", $"cut from \"{text.Original}\""));
            }
            return new UiAuditTally(rule.Audit.Id, texts.Count, 0, warn, info, 0);
        }

        /// <summary>Whether <paramref name="tally"/> holds a finding of a severity that counts as the audit failing.</summary>
        public static bool Failed(UiAuditInfo audit, UiAuditTally tally) =>
            audit.ScoredSeverities.Any(severity => severity switch
            {
                UiSeverity.Fail => tally.Fail > 0,
                UiSeverity.Warn => tally.Warn > 0,
                UiSeverity.Info => tally.Info > 0,
                _ => tally.NotChecked > 0
            });

        /// <summary>
        /// The category scores of one shot: each audit that checked something passes or fails as a whole (one failing element
        /// fails it), and a category is the weight-averaged share of passing audits, 0 to 100. A category with no audit that
        /// checked anything, or one the rules mark as not measured, has no score.
        /// </summary>
        public static IReadOnlyList<UiCategoryScore> Score(UiAuditRules rules, IReadOnlyList<UiAuditTally> tallies)
        {
            var scores = new List<UiCategoryScore>();
            foreach (var category in rules.Categories)
            {
                double total = 0, passing = 0;
                if (category.Measured)
                {
                    foreach (var audit in rules.Audits.Where(a => a.Category == category.Id))
                    {
                        var tally = tallies.FirstOrDefault(t => t.AuditId == audit.Id);
                        if (tally == null || !tally.Applies) continue;
                        double weight = rules.Weight(audit);
                        total += weight;
                        if (!Failed(audit, tally)) passing += weight;
                    }
                }
                scores.Add(new UiCategoryScore(category.Id, total > 0 ? 100.0 * passing / total : null));
            }
            return scores;
        }

        /// <summary>The score of each category over a run: the mean of the shots that have one.</summary>
        public static IReadOnlyList<UiCategoryScore> RunScores(UiRunAudit run) =>
            run.Rules.Categories.Select(category =>
            {
                var scored = run.Shots
                    .Select(shot => shot.Scores.FirstOrDefault(s => s.Category == category.Id)?.Score)
                    .Where(score => score.HasValue)
                    .Select(score => score!.Value)
                    .ToList();
                return new UiCategoryScore(category.Id, scored.Count > 0 ? scored.Average() : null);
            }).ToList();

        /// <summary>The tallies of every shot added up, one per audit, in the order of the rules.</summary>
        public static IReadOnlyList<UiAuditTally> Totals(UiRunAudit run) =>
            run.Rules.Audits.Select(audit =>
            {
                var tallies = run.Shots.SelectMany(shot => shot.Audits).Where(t => t.AuditId == audit.Id).ToList();
                return new UiAuditTally(audit.Id, tallies.Sum(t => t.Checked), tallies.Sum(t => t.Fail), tallies.Sum(t => t.Warn),
                    tallies.Sum(t => t.Info), tallies.Sum(t => t.NotChecked));
            }).ToList();

        /// <summary>
        /// The findings furthest from their threshold, worst first: fails before warnings, then by how far the value falls short
        /// as a share of the threshold. Findings of one kind (same audit, severity and group) are listed once, as the worst of them
        /// with the shot that has it, so the list names distinct problems.
        /// </summary>
        public static IReadOnlyList<(string Shot, UiFinding Finding)> Worst(UiRunAudit run, int count)
        {
            static double Shortfall(UiFinding f) => (f.Threshold - f.Measured) / f.Threshold;
            return run.Shots
                .SelectMany(shot => shot.Findings.Where(f => f.Severity is UiSeverity.Fail or UiSeverity.Warn && f.Threshold > 0).Select(f => (shot.Shot, Finding: f)))
                .GroupBy(x => (x.Finding.AuditId, x.Finding.Severity, x.Finding.Group))
                .Select(g => g.OrderByDescending(x => Shortfall(x.Finding)).First())
                .OrderBy(x => x.Finding.Severity)
                .ThenByDescending(x => Shortfall(x.Finding))
                .Take(count)
                .ToList();
        }

        /// <summary>A colour as "#RRGGBB", ignoring its transparency.</summary>
        public static string Hex(OpenRT.Framework.Graphics.Colour4 colour)
        {
            static int Byte(float channel) => (int)MathF.Round(Math.Clamp(channel, 0f, 1f) * 255f);
            return string.Create(CultureInfo.InvariantCulture, $"#{Byte(colour.R):X2}{Byte(colour.G):X2}{Byte(colour.B):X2}");
        }

        private static string Number(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
    }
}
