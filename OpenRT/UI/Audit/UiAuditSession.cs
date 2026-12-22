using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using OpenRT.UI.Kit;

namespace OpenRT.UI.Audit
{
    /// <summary>
    /// The interface audit of a visual snapshot run: records the text of each snapshot frame as it is drawn, audits it, and writes
    /// <c>audit.json</c> and <c>audit.html</c> into the snapshot folder when the run ends.
    /// </summary>
    public sealed class UiAuditSession
    {
        public const string JsonFile = "audit.json";
        public const string HtmlFile = "audit.html";

        private readonly string directory;
        private readonly UiAuditRules rules;
        private readonly UiTextRecorder recorder = new();
        private readonly List<UiShotAudit> shots = new();
        private readonly object sync = new();
        private long workTicks;

        private UiAuditSession(string directory, UiAuditRules rules)
        {
            this.directory = directory;
            this.rules = rules;
        }

        /// <summary>
        /// A session writing into <paramref name="directory"/>, or null, with ERR_UI_AUDIT_RULES_INVALID logged, when the rules
        /// cannot be read: the snapshots are still taken, without an audit.
        /// </summary>
        public static UiAuditSession? TryStart(string directory)
        {
            try
            {
                return new UiAuditSession(directory, UiAuditRules.Default);
            }
            catch (InvalidDataException ex)
            {
                Console.WriteLine($"[ERROR] {ex.Message}");
                return null;
            }
        }

        /// <summary>A session that audits against <paramref name="rules"/> (already validated by <see cref="UiAuditRules.Parse"/>).</summary>
        public static UiAuditSession Create(string directory, UiAuditRules rules) => new(directory, rules);

        /// <summary>Whether the audit failed and stopped: snapshots go on, without further recording or a report.</summary>
        public bool Disabled => recorder.Faulted;

        /// <summary>Starts recording; the draw thread calls it just before it draws the frame that is saved.</summary>
        public void BeginFrame()
        {
            if (Disabled) return;
            recorder.Begin();
            UiPainter.Audit = recorder;
        }

        /// <summary>
        /// Stops recording and audits the frame as the snapshot <paramref name="shot"/>. An error in the audit is logged as
        /// ERR_UI_AUDIT_FAILED and disables the audit; it never reaches the draw thread that saves the snapshot.
        /// </summary>
        public void EndFrame(string shot)
        {
            UiPainter.Audit = null;
            if (Disabled) return;
            long start = Stopwatch.GetTimestamp();
            try
            {
                var audit = UiAudits.Run(shot, recorder.End(), rules, recorder.Unattributed);
                lock (sync)
                {
                    shots.Add(audit);
                    workTicks += Stopwatch.GetTimestamp() - start;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                recorder.Fault("ERR_UI_AUDIT_FAILED", ex);
            }
        }

        /// <summary>
        /// Writes the report files and logs the run's scores. A file that cannot be written is logged as ERR_UI_AUDIT_UNWRITABLE and
        /// any other error as ERR_UI_AUDIT_FAILED; neither stops the run. A disabled audit writes nothing.
        /// </summary>
        public void Write()
        {
            if (Disabled)
            {
                Console.WriteLine("[WARN] ERR_UI_AUDIT_DISABLED: the audit stopped after an error, so no report is written");
                return;
            }

            try
            {
                long writeStart = Stopwatch.GetTimestamp();
                UiRunAudit run;
                // Shots are added in capture order, which is the order of their numbers; sorting the names would put 100 before 11.
                lock (sync) run = new UiRunAudit(rules, shots.ToList());
                var now = DateTime.UtcNow;
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, JsonFile), UiAuditJson.Render(run, now), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(directory, HtmlFile), UiAuditHtml.Render(run, now), new UTF8Encoding(false));

                string scores = string.Join(", ", UiAudits.RunScores(run).Select(s => $"{s.Category} {(s.Score is { } v ? v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : "n/a")}"));
                double workMs;
                lock (sync) workMs = (workTicks + Stopwatch.GetTimestamp() - writeStart) * 1000.0 / Stopwatch.Frequency;
                Console.WriteLine($"[INFO] ui audit: {run.Shots.Count} shots, {scores}, {workMs:0} ms of audit work outside drawing; {Path.Combine(directory, HtmlFile)}");
            }
            // Keep "||": an "or" pattern here can leave the lock held (docs/testing.md).
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[ERROR] ERR_UI_AUDIT_UNWRITABLE: {directory}: {ex.Message}");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[ERROR] ERR_UI_AUDIT_FAILED: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}
