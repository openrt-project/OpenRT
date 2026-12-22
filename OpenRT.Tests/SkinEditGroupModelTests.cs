using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenRT.Framework.Graphics;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    /// <summary>
    /// Edit groups of the skin editor's session against a reference model of its undo history. Seeded random sequences of
    /// colour edits, groups, undo, redo, flushes and restores run on an in-memory session, and after every operation the
    /// session must agree with the model on the skin's values, the skin.json text, CanUndo and CanRedo, the number of undo
    /// and redo steps, and IsTopUndoStep for every token handed out. A failing sequence is shrunk to the shortest one found
    /// that still fails the same check. Targeted cases cover saves inside a group, the step cap, and a group that comes back
    /// to its start. The skins are invented.
    /// </summary>
    [TestFixture]
    public class SkinEditGroupModelTests
    {
        // Same-key edits this close always merge; a window of zero stands for a pause past the window before an edit.
        private const int QuickWindowMs = 3_600_000;

        private const int SequencesPerBlock = 500;

        private const int SequencesPerCapBlock = 50;

        // A failure is shrunk for at most this long; it changes how small the reported case is, never whether the block fails.
        private const int ShrinkBudgetMs = 3000;

        // skin.json's text and the step lists have no public reader, so the model reads these private fields.
        private static readonly FieldInfo? DocumentTextField = typeof(SkinEditSession).GetField("documentText", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo? UndoStepsField = typeof(SkinEditSession).GetField("undoSteps", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo? RedoStepsField = typeof(SkinEditSession).GetField("redoSteps", BindingFlags.NonPublic | BindingFlags.Instance);

        /// <summary>The fields the model follows. In a per-key skin each setter writes exactly one key of the colors object.</summary>
        private enum Field
        {
            Border,
            Label,
            HoldNote,
            TypingBackground,
            TypingGlow,
            Simultaneous
        }

        private static readonly Field[] Fields = Enum.GetValues<Field>();

        // Small palettes, so edits often set the value a field already has or bring a run or a group back to its start.
        private static readonly string[] BorderHex = { "#102030", "#405060", "#708090" };
        private static readonly string[] LabelHex = { "#A0B0C0", "#D0E0F0" };
        private static readonly string[] HoldHex = { "#AA0000", "#00AA00" };
        private static readonly Colour4[] TypingBackgrounds = { WithAlpha("#123456", 1f), WithAlpha("#123456", 0.5f), WithAlpha("#654321", 1f) };
        private static readonly Colour4[] TypingGlows = { WithAlpha("#0F0F0F", 1f), WithAlpha("#F0F0F0", 0.25f) };

        // The skins the restore operations bring back: the starting one, so a restore can change nothing, and three others.
        private static readonly State[] BackupStates =
        {
            new(0, 0, 0, 0, 0, 0),
            new(1, 1, 0, 0, 0, 0),
            new(0, 0, 1, 2, 0, 1),
            new(2, 1, 1, 1, 1, 1)
        };

        private const string FolderSkinName = "Invented group save skin";

        // A per-key skin as compact JSON, so any rewrite of the file shows as a different text.
        private static readonly string CompactOriginal = $$$"""{"name":"{{{FolderSkinName}}}","colors":{"border":"#102030","label":"#A0B0C0"}}""";

        private string dir = "";
        private readonly List<SkinEditSession> sessions = new();
        private string? benchDir;
        private Bench? cachedBench;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-skin-group-model-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var session in sessions) session.Dispose();
            sessions.Clear();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        [OneTimeTearDown]
        public void RemoveBench()
        {
            if (benchDir != null && Directory.Exists(benchDir)) Directory.Delete(benchDir, true);
        }

        // ---------------------------------------------------------------- random sequences against the model

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        [TestCase(7)]
        [TestCase(8)]
        [TestCase(9)]
        [CancelAfter(HangGuard.LimitMs)]
        public void RandomSequencesAgreeWithTheModelAfterEveryOperation(int block)
        {
            RunBlock(block * SequencesPerBlock, SequencesPerBlock, atCap: false);
        }

        [TestCase(0)]
        [TestCase(1)]
        [CancelAfter(HangGuard.LimitMs)]
        public void RandomSequencesPastTheStepCapAgreeWithTheModel(int block)
        {
            RunBlock(1_000_000 + block * SequencesPerCapBlock, SequencesPerCapBlock, atCap: true);
        }

        private void RunBlock(int firstSeed, int count, bool atCap)
        {
            var bench = GetBench();
            var cancel = TestContext.CurrentContext.CancellationToken;
            var clock = Stopwatch.StartNew();
            var tally = new Tally();
            long operations = 0;
            for (int seed = firstSeed; seed < firstSeed + count; seed++)
            {
                if (cancel.IsCancellationRequested) Assert.Fail(HangGuard.Message($"the block to finish; it stopped before seed {seed}"));
                var ops = Generate(seed, atCap);
                var outcome = Execute(bench, ops, trace: false, tally);
                operations += outcome.Operations;
                if (outcome.Failed) Assert.Fail(Report(bench, seed, ops, outcome));
            }
            TestContext.Out.WriteLine($"[INFO] seeds {firstSeed}-{firstSeed + count - 1}: {count} sequences, {operations} operations checked in {clock.ElapsedMilliseconds} ms; {tally}");
        }

        /// <summary>
        /// The starting document every run shares, and the backups the restore operations use, written once per fixture: each
        /// backup is the starting document with the backup's values, so it differs from a session's document only where the
        /// values differ. Half are compact, so a restore's exact text differs from any text the session writes itself.
        /// </summary>
        private Bench GetBench()
        {
            if (cachedBench != null) return cachedBench;
            Assert.That(new[] { DocumentTextField, UndoStepsField, RedoStepsField }, Has.None.Null,
                "SkinEditSession's documentText, undoSteps and redoSteps fields, which the model reads, were not found");

            benchDir = Path.Combine(Path.GetTempPath(), "openrt-skin-group-bench-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(benchDir);
            using var probe = new SkinEditSession(ModelSkin(), null, null, _ => { });
            probe.SetColour(SkinColourField.Key, Colour4.White);
            string basisText = TextOf(probe)!;
            var basis = JObject.Parse(basisText);
            Assert.That(JToken.DeepEquals(basis, DocumentOf(basis, default)), Is.True,
                $"the starting document holds every followed field in the form its setter writes:\n{basisText}");

            var backups = new List<Backup>();
            for (int i = 0; i < BackupStates.Length; i++)
            {
                string text = DocumentOf(basis, BackupStates[i]).ToString(i % 2 == 0 ? Formatting.None : Formatting.Indented);
                string path = Path.Combine(benchDir, $"skin-backup-{i}.json");
                File.WriteAllText(path, text);
                backups.Add(new Backup(new SkinBackup(path, DateTime.UtcNow), BackupStates[i], text));
            }
            string broken = Path.Combine(benchDir, "skin-backup-broken.json");
            File.WriteAllText(broken, "this is not a skin");
            return cachedBench = new Bench(basis, basisText, backups, new SkinBackup(broken, DateTime.UtcNow));
        }

        private static List<Op> Generate(int seed, bool atCap)
        {
            var random = new Random(seed);
            var ops = new List<Op>();
            // Close enough to the cap that the sequence's own steps push the oldest ones out.
            if (atCap) ops.Add(new Op(OpKind.Fill, Value: SkinEditSession.MaxUndoSteps - 3 + random.Next(4)));
            int length = 4 + random.Next(37);
            var field = Fields[random.Next(Fields.Length)];
            // The group depth follows from the operations alone, so the generator tracks it and gives an open group edits and an end.
            int depth = 0;
            for (int i = 0; i < length; i++)
            {
                // Half the edits stay on the field edited last, so same-key runs that coalesce are common.
                if (random.Next(2) == 0) field = Fields[random.Next(Fields.Length)];
                bool pause = random.Next(10) < 4;
                int value = random.Next(PaletteSize(field));
                int backup = random.Next(BackupStates.Length);
                int roll = random.Next(100);
                var op = depth == 0
                    ? roll switch
                    {
                        < 42 => new Op(OpKind.Edit, field, value, pause),
                        < 47 => new Op(OpKind.EditShown, field, 0, pause),
                        < 50 => new Op(OpKind.EditDead, Pause: pause),
                        < 66 => new Op(OpKind.Begin),
                        < 69 => new Op(OpKind.End),
                        < 80 => new Op(OpKind.Undo),
                        < 88 => new Op(OpKind.Redo),
                        < 91 => new Op(OpKind.Flush),
                        < 98 => new Op(OpKind.Restore, Value: backup),
                        _ => new Op(OpKind.RestoreBroken)
                    }
                    : roll switch
                    {
                        < 55 => new Op(OpKind.Edit, field, value, pause),
                        < 60 => new Op(OpKind.EditShown, field, 0, pause),
                        < 63 => new Op(OpKind.EditDead, Pause: pause),
                        < 69 => new Op(OpKind.Begin),
                        < 85 => new Op(OpKind.End),
                        < 90 => new Op(OpKind.Undo),
                        < 93 => new Op(OpKind.Redo),
                        < 95 => new Op(OpKind.Flush),
                        < 98 => new Op(OpKind.Restore, Value: backup),
                        _ => new Op(OpKind.RestoreBroken)
                    };
                depth = op.Kind switch
                {
                    OpKind.Begin => depth + 1,
                    OpKind.End => Math.Max(0, depth - 1),
                    OpKind.Undo or OpKind.Redo or OpKind.Flush or OpKind.Restore or OpKind.RestoreBroken => 0,
                    _ => depth
                };
                ops.Add(op);
            }
            return ops;
        }

        /// <summary>
        /// Runs <paramref name="ops"/> on a fresh session and the model, checking after each, then ends any open group with a
        /// Flush, undoes every step and one more, and redoes every step and one more, checking after each of those too.
        /// </summary>
        private static Outcome Execute(Bench bench, IReadOnlyList<Op> ops, bool trace, Tally? tally = null)
        {
            var trail = trace ? new List<string>() : null;
            var model = new Model { Tally = tally };
            var tokens = new List<(UndoGroupToken Token, long Step)>
            {
                // Tokens no group handed out, which never name the top step.
                (default, -1),
                (new UndoGroupToken(long.MaxValue), -2)
            };
            int changed = 0;
            int index = -1;
            using var session = new SkinEditSession(ModelSkin(), null, null, _ => { });
            session.Changed += () => changed++;

            void Run(Op op)
            {
                index++;
                trail?.Add($"{index + 1,3}. {Describe(op)}");
                string result = Apply(bench, session, model, tokens, op);
                if (trail != null && result.Length > 0) trail[^1] += $"  -> {result}";
                Check(bench, session, model, tokens, changed);
            }

            try
            {
                // An edit that changes nothing makes the session read its starting document, so the text of every step is known.
                session.SetColour(SkinColourField.Key, Colour4.White);
                string? start = TextOf(session);
                if (start != bench.BasisText) throw new Mismatch("start", $"the starting skin.json text is not the bench's:\n{start}");
                model.CurrentText = start;

                foreach (var op in ops) Run(op);
                Run(new Op(OpKind.Flush));
                for (int k = model.UndoSteps.Count; k >= 0; k--) Run(new Op(OpKind.Undo));
                for (int k = model.RedoSteps.Count; k >= 0; k--) Run(new Op(OpKind.Redo));
            }
            catch (Mismatch mismatch)
            {
                return new Outcome(true, index, mismatch.Kind, mismatch.Message + "\n" + Snapshot(session, model), index + 1, trail);
            }
            catch (Exception ex)
            {
                return new Outcome(true, index, "exception " + ex.GetType().Name, ex + "\n" + Snapshot(session, model), index + 1, trail);
            }
            return new Outcome(false, -1, "", "", index + 1, trail);
        }

        private static string Apply(Bench bench, SkinEditSession session, Model model, List<(UndoGroupToken Token, long Step)> tokens, Op op)
        {
            switch (op.Kind)
            {
                case OpKind.Edit:
                    session.CoalesceWindowMs = op.Pause ? 0 : QuickWindowMs;
                    Set(session, op.Field, op.Value);
                    model.Edit(model.Current.With(op.Field, op.Value), KeyOf(op.Field), op.Pause);
                    return "";
                case OpKind.EditShown:
                    session.CoalesceWindowMs = op.Pause ? 0 : QuickWindowMs;
                    SetShown(session, op.Field);
                    model.Edit(model.Current, KeyOf(op.Field), op.Pause);
                    return "";
                case OpKind.EditDead:
                    session.CoalesceWindowMs = op.Pause ? 0 : QuickWindowMs;
                    session.SetColour(SkinColourField.Key, Colour4.FromHex("#FFFFFF"));
                    return "";
                case OpKind.Begin:
                    session.BeginGroup();
                    model.Begin();
                    return "";
                case OpKind.End:
                {
                    var token = session.EndGroup();
                    long? step = model.EndGroup();
                    if (token.HasValue != step.HasValue)
                        throw new Mismatch("EndGroup result", $"EndGroup returned {Show(token)}; the model expects {(step.HasValue ? "a token" : "null")}");
                    if (token is { } held)
                    {
                        if (tokens.Any(t => t.Token == held)) throw new Mismatch("token reuse", $"EndGroup returned {held}, a token handed out before");
                        tokens.Add((held, step!.Value));
                    }
                    return Show(token);
                }
                case OpKind.Undo:
                    return Same("Undo result", session.Undo(), model.Undo());
                case OpKind.Redo:
                    return Same("Redo result", session.Redo(), model.Redo());
                case OpKind.Flush:
                    session.Flush();
                    model.Flush();
                    return "";
                case OpKind.Restore:
                {
                    var backup = bench.Backups[op.Value];
                    return Same("Restore result", session.Restore(backup.File), model.Restore(backup.State, backup.Text));
                }
                case OpKind.RestoreBroken:
                    return Same("Restore result", session.Restore(bench.Broken), model.RestoreBroken());
                default:
                    session.CoalesceWindowMs = 0;
                    for (int i = 0; i < op.Value; i++)
                    {
                        int value = model.Current.Border == 1 ? 2 : 1;
                        Set(session, Field.Border, value);
                        model.Edit(model.Current.With(Field.Border, value), KeyOf(Field.Border), pause: true);
                    }
                    return "";
            }
        }

        private static string Same(string what, bool actual, bool expected)
        {
            if (actual != expected) throw new Mismatch(what, $"{what.Split(' ')[0]} returned {actual}; the model expects {expected}");
            return actual ? "true" : "false";
        }

        private static string Show(UndoGroupToken? token) => token is { } t ? $"token {t.StepId}" : "null";

        private static void Check(Bench bench, SkinEditSession session, Model model, List<(UndoGroupToken Token, long Step)> tokens, int changed)
        {
            foreach (var field in Fields)
            {
                string shown = Shown(session, field), expected = Expected(field, model.Current[field]);
                if (shown != expected) throw new Mismatch("skin values", $"{field} shows {shown}; the model has {expected}");
            }

            string? text = TextOf(session);
            if (text == null) throw new Mismatch("document", "the session holds no skin.json text");
            JObject document;
            try
            {
                document = JObject.Parse(text);
            }
            catch (JsonException ex)
            {
                throw new Mismatch("document", $"the skin.json text does not parse ({ex.Message}):\n{text}");
            }
            var expectedDocument = DocumentOf(bench.Basis, model.Current);
            if (!JToken.DeepEquals(document, expectedDocument))
                throw new Mismatch("document", $"skin.json is not the model's document.\nSession:\n{text}\nModel:\n{expectedDocument}");
            // An edit writes a text the model cannot predict, so it takes the text; every other change brings back a text it knows exactly.
            if (model.CurrentText == null) model.CurrentText = text;
            else if (text != model.CurrentText)
                throw new Mismatch("document text", $"skin.json is not the exact text the model expects.\nSession:\n{text}\nModel:\n{model.CurrentText}");

            if (session.CanUndo != model.UndoSteps.Count > 0) throw new Mismatch("CanUndo", $"CanUndo is {session.CanUndo}; the model has {model.UndoSteps.Count} undo steps");
            if (session.CanRedo != model.RedoSteps.Count > 0) throw new Mismatch("CanRedo", $"CanRedo is {session.CanRedo}; the model has {model.RedoSteps.Count} redo steps");
            int undo = CountOf(UndoStepsField!, session), redo = CountOf(RedoStepsField!, session);
            if (undo != model.UndoSteps.Count) throw new Mismatch("undo step count", $"the session has {undo} undo steps; the model has {model.UndoSteps.Count}");
            if (redo != model.RedoSteps.Count) throw new Mismatch("redo step count", $"the session has {redo} redo steps; the model has {model.RedoSteps.Count}");

            foreach (var (token, step) in tokens)
            {
                bool top = model.UndoSteps.Count > 0 && model.UndoSteps[^1].Id == step;
                if (session.IsTopUndoStep(token) != top) throw new Mismatch("IsTopUndoStep", $"IsTopUndoStep({Show(token)}) is {!top}; the model expects {top}");
            }

            if (changed != model.Changes) throw new Mismatch("Changed events", $"Changed was raised {changed} times; the model expects {model.Changes}");
        }

        private static string Snapshot(SkinEditSession session, Model model)
        {
            string counts;
            try
            {
                counts = $"Session: {CountOf(UndoStepsField!, session)} undo steps, {CountOf(RedoStepsField!, session)} redo steps.";
            }
            catch (Exception ex) when (ex is InvalidCastException or NullReferenceException or ArgumentException or TargetException)
            {
                counts = $"Session: step lists unreadable ({ex.GetType().Name}).";
            }
            return counts + "\n" + model.Dump();
        }

        private static (List<Op> Ops, Outcome Outcome) Shrink(Bench bench, List<Op> ops, Outcome failure)
        {
            var clock = Stopwatch.StartNew();
            bool Fails(List<Op> candidate) => Execute(bench, candidate, trace: false) is { Failed: true } outcome && outcome.Kind == failure.Kind;

            // The failure needs nothing after its operation; one in the closing undo and redo needs every operation.
            var best = ops.Take(Math.Min(ops.Count, failure.Index + 1)).ToList();
            if (!Fails(best)) best = ops;

            bool progress = true;
            while (progress && clock.ElapsedMilliseconds < ShrinkBudgetMs)
            {
                progress = false;
                for (int chunk = Math.Max(1, best.Count / 2); chunk >= 1; chunk /= 2)
                {
                    for (int start = 0; start + chunk <= best.Count && clock.ElapsedMilliseconds < ShrinkBudgetMs;)
                    {
                        var candidate = best.Take(start).Concat(best.Skip(start + chunk)).ToList();
                        if (Fails(candidate))
                        {
                            best = candidate;
                            progress = true;
                        }
                        else
                        {
                            start += chunk;
                        }
                    }
                }
            }

            // A fill shrinks to the fewest steps that still fail.
            for (int i = 0; i < best.Count && clock.ElapsedMilliseconds < ShrinkBudgetMs; i++)
            {
                if (best[i].Kind != OpKind.Fill) continue;
                int low = 0, high = best[i].Value;
                while (low < high && clock.ElapsedMilliseconds < ShrinkBudgetMs)
                {
                    int middle = (low + high) / 2;
                    var candidate = new List<Op>(best) { [i] = best[i] with { Value = middle } };
                    if (Fails(candidate)) high = middle;
                    else low = middle + 1;
                }
                best[i] = best[i] with { Value = high };
            }
            return (best, Execute(bench, best, trace: true));
        }

        private static string Report(Bench bench, int seed, List<Op> ops, Outcome first)
        {
            var (shortest, outcome) = Shrink(bench, ops, first);
            var text = new StringBuilder();
            text.AppendLine($"Seed {seed}: the session disagreed with the model ({first.Kind}) at operation {first.Index + 1}, counting the {ops.Count} generated operations and then the closing Flush, Undo and Redo.");
            text.AppendLine($"Shortest failing sequence found: {shortest.Count} operations, then a Flush and Undo and Redo to both ends of the history.");
            text.AppendLine("Every operation runs on new SkinEditSession(skin) for a per-key skin whose followed fields hold their first palette value:");
            foreach (string line in outcome.Trace ?? new List<string>()) text.AppendLine(line);
            text.AppendLine($"Failing check ({outcome.Kind}) at operation {outcome.Index + 1}: {outcome.Detail}");
            return text.ToString();
        }

        // ---------------------------------------------------------------- targeted cases

        [Test]
        [CancelAfter(HangGuard.LimitMs)]
        public void ASaveInsideAGroupWritesTheGroupsStateAndTheGroupStaysOneStep()
        {
            var log = new List<string>();
            var session = OpenFolderSession(log);
            string path = Path.Combine(session.Folder!, SkinFile.FileName);

            session.BeginGroup();
            session.SetColour(SkinColourField.Border, Colour4.FromHex("#405060"));
            // Export writes pending edits through the method the save timer calls, which must leave the group open.
            Assert.That(session.Export(Path.Combine(dir, "Exports")).Error, Is.Null);
            Assert.That(SkinFile.ReadDocument(session.Folder!)["colors"]!["border"]!.Value<string>(), Is.EqualTo("#405060"), "the group's state reached skin.json");
            session.SetColour(SkinColourField.Label, Colour4.FromHex("#D0E0F0"));
            session.SetColour(SkinColourField.Border, Colour4.FromHex("#708090"));
            var token = session.EndGroup();

            Assert.That(token, Is.Not.Null, "the save did not end the group");
            Assert.That(session.IsTopUndoStep(token!.Value), Is.True);
            Assert.That(session.Undo(), Is.True);
            Assert.That(session.CanUndo, Is.False, "the group, saved halfway, is one step");
            session.Flush();
            Assert.That(File.ReadAllText(path), Is.EqualTo(CompactOriginal), "the undo wrote back the exact original text");
            Assert.That(log, Is.Empty);
        }

        [Test]
        [CancelAfter(HangGuard.LimitMs)]
        public void TheSaveTimerFiringInsideAGroupNeitherEndsNorSplitsIt()
        {
            var log = new List<string>();
            var session = OpenFolderSession(log);
            string path = Path.Combine(session.Folder!, SkinFile.FileName);

            session.BeginGroup();
            session.SetColour(SkinColourField.Border, Colour4.FromHex("#405060"));
            WaitForFile(path, text => text.Contains("#405060"), "the timer saves the group's first edit");
            session.SetColour(SkinColourField.Label, Colour4.FromHex("#D0E0F0"));
            WaitForFile(path, text => text.Contains("#D0E0F0"), "the timer saves the group's second edit");
            session.SetColour(SkinColourField.Border, Colour4.FromHex("#708090"));
            var token = session.EndGroup();

            Assert.That(token, Is.Not.Null, "the timer did not end the group");
            Assert.That(session.IsTopUndoStep(token!.Value), Is.True);
            Assert.That(session.Undo(), Is.True);
            Assert.That(session.CanUndo, Is.False, "the group the timer saved twice is one step");
            WaitForFile(path, text => text == CompactOriginal, "the timer writes back the exact original text after the undo");
            Assert.That(log, Is.Empty);
        }

        [Test]
        [CancelAfter(HangGuard.LimitMs)]
        public void AGroupBackAtItsStartAfterTheTimerSavedItsMiddleWritesBackTheExactOriginal()
        {
            var log = new List<string>();
            var session = OpenFolderSession(log);
            string path = Path.Combine(session.Folder!, SkinFile.FileName);

            session.BeginGroup();
            session.SetColour(SkinColourField.Border, Colour4.FromHex("#405060"));
            WaitForFile(path, text => text.Contains("#405060"), "the timer saves the group's first edit");
            session.SetColour(SkinColourField.Border, Colour4.FromHex("#102030"));

            Assert.That(session.EndGroup(), Is.Null);
            Assert.That(session.CanUndo, Is.False);
            WaitForFile(path, text => text == CompactOriginal, "the timer writes back the exact original text without a flush");
        }

        [Test]
        [CancelAfter(HangGuard.LimitMs)]
        public void ASaveThatFailsInsideAGroupLeavesTheGroupWhole()
        {
            var log = new List<string>();
            var session = OpenFolderSession(log);
            string path = Path.Combine(session.Folder!, SkinFile.FileName);
            // A folder where the save's temporary file goes makes every save fail.
            Directory.CreateDirectory(path + ".tmp");

            session.BeginGroup();
            session.SetColour(SkinColourField.Border, Colour4.FromHex("#405060"));
            session.Export(Path.Combine(dir, "Exports"));
            Assert.That(log, Has.Some.Contains("ERR_SKIN_SAVE_FAILED"));
            session.SetColour(SkinColourField.Label, Colour4.FromHex("#D0E0F0"));
            var token = session.EndGroup();

            Assert.That(token, Is.Not.Null, "the failed save did not end the group");
            Assert.That(session.IsTopUndoStep(token!.Value), Is.True);
            Directory.Delete(path + ".tmp");
            Assert.That(session.Undo(), Is.True);
            Assert.That(session.CanUndo, Is.False);
            session.Flush();
            Assert.That(File.ReadAllText(path), Is.EqualTo(CompactOriginal));
        }

        [Test]
        [CancelAfter(HangGuard.LimitMs)]
        public void GroupsPastTheStepCapPushOutTheOldestAndOnlyTheTopGroupsTokenIsValid()
        {
            using var session = new SkinEditSession(ModelSkin(), null, null, _ => { }) { CoalesceWindowMs = 0 };
            int groups = SkinEditSession.MaxUndoSteps + 5;
            int pushedOut = groups - SkinEditSession.MaxUndoSteps;
            var tokens = new List<UndoGroupToken>();
            for (int i = 0; i < groups; i++)
            {
                // The groups end at two states in turn, each unlike the one before, after passing through others.
                bool even = i % 2 == 0;
                session.BeginGroup();
                Set(session, Field.Border, 0);
                Set(session, Field.Label, even ? 1 : 0);
                Set(session, Field.TypingGlow, 1);
                Set(session, Field.TypingGlow, 0);
                Set(session, Field.Border, even ? 1 : 2);
                var token = session.EndGroup();
                Assert.That(token, Is.Not.Null, $"group {i} changed the skin");
                tokens.Add(token!.Value);
                AssertTopToken(session, tokens, i);
            }

            for (int k = 1; k <= SkinEditSession.MaxUndoSteps; k++)
            {
                Assert.That(session.Undo(), Is.True, $"undo {k}");
                AssertTopToken(session, tokens, k < SkinEditSession.MaxUndoSteps ? groups - 1 - k : -1);
            }
            Assert.That(session.Undo(), Is.False, "the groups pushed out cannot be undone");
            Assert.That(Shown(session, Field.Border), Is.EqualTo(BorderHex[(pushedOut - 1) % 2 == 0 ? 1 : 2]), "the oldest step left starts where the last group pushed out ended");
            Assert.That(Shown(session, Field.Label), Is.EqualTo(LabelHex[(pushedOut - 1) % 2 == 0 ? 1 : 0]));

            for (int k = 1; k <= SkinEditSession.MaxUndoSteps; k++)
            {
                Assert.That(session.Redo(), Is.True, $"redo {k}");
                AssertTopToken(session, tokens, pushedOut - 1 + k);
            }
            Assert.That(session.Redo(), Is.False);
        }

        [Test]
        public void AGroupThatEndsAtItsStartAfterChangingSeveralFieldsLeavesNoStepAndTheExactText()
        {
            var log = new List<string>();
            var session = OpenFolderSession(log);
            string path = Path.Combine(session.Folder!, SkinFile.FileName);
            var background = WithAlpha("#123456", 0.5f);
            session.SetColour(SkinColourField.Border, Colour4.FromHex("#405060"));
            session.Flush();
            string afterFirst = File.ReadAllText(path);
            session.SetTypingColour(TypingColourField.Background, background);
            session.Flush();
            string beforeGroup = File.ReadAllText(path);

            session.BeginGroup();
            session.SetColour(SkinColourField.Label, Colour4.FromHex("#D0E0F0"));
            session.SetColour(SkinColourField.Border, Colour4.FromHex("#708090"));
            session.SetTypingColour(TypingColourField.Background, WithAlpha("#654321", 1f));
            session.SetColour(SkinColourField.Label, Colour4.FromHex("#A0B0C0"));
            session.SetTypingColour(TypingColourField.Background, background);
            session.SetColour(SkinColourField.Border, Colour4.FromHex("#405060"));

            Assert.That(session.EndGroup(), Is.Null);
            Assert.That(session.CanRedo, Is.False);
            session.Flush();
            Assert.That(File.ReadAllText(path), Is.EqualTo(beforeGroup), "the text before the group, exactly");
            Assert.That(session.Undo(), Is.True, "the steps before the group are kept");
            session.Flush();
            Assert.That(File.ReadAllText(path), Is.EqualTo(afterFirst));
            Assert.That(session.Undo(), Is.True);
            session.Flush();
            Assert.That(File.ReadAllText(path), Is.EqualTo(CompactOriginal));
            Assert.That(session.CanUndo, Is.False);
        }

        [Test]
        public void AGroupThatPassesThroughItsStartIsStillOneStep()
        {
            var log = new List<string>();
            var session = OpenFolderSession(log);
            string path = Path.Combine(session.Folder!, SkinFile.FileName);
            session.SetColour(SkinColourField.Border, Colour4.FromHex("#405060"));
            session.Flush();
            string beforeGroup = File.ReadAllText(path);

            session.BeginGroup();
            session.SetColour(SkinColourField.Border, Colour4.FromHex("#708090"));
            session.SetColour(SkinColourField.Border, Colour4.FromHex("#405060"));
            session.SetColour(SkinColourField.Label, Colour4.FromHex("#D0E0F0"));
            var token = session.EndGroup();

            Assert.That(token, Is.Not.Null);
            Assert.That(session.IsTopUndoStep(token!.Value), Is.True);
            Assert.That(session.Undo(), Is.True);
            session.Flush();
            Assert.That(File.ReadAllText(path), Is.EqualTo(beforeGroup));
            Assert.That(session.Undo(), Is.True, "only the step before the group is left");
            session.Flush();
            Assert.That(File.ReadAllText(path), Is.EqualTo(CompactOriginal));
            Assert.That(session.CanUndo, Is.False);
        }

        [Test]
        public void DisposeEndsAnOpenGroupAndSavesItsState()
        {
            var log = new List<string>();
            var session = OpenFolderSession(log);

            session.BeginGroup();
            session.SetColour(SkinColourField.Border, Colour4.FromHex("#405060"));
            session.SetColour(SkinColourField.Label, Colour4.FromHex("#D0E0F0"));
            session.Dispose();

            var colors = SkinFile.ReadDocument(session.Folder!)["colors"]!;
            Assert.That(colors["border"]!.Value<string>(), Is.EqualTo("#405060"));
            Assert.That(colors["label"]!.Value<string>(), Is.EqualTo("#D0E0F0"));
            Assert.That(session.EndGroup(), Is.Null, "Dispose ended the group");
            Assert.That(session.Undo(), Is.True);
            Assert.That(session.CanUndo, Is.False, "the group is one step");
            Assert.That(HexColour.Format(session.Colour(SkinColourField.Border)), Is.EqualTo("#102030"));
        }

        [Test]
        public void ARestoreOfACopyThatIsNotASkinEndsTheOpenGroupFirst()
        {
            var log = new List<string>();
            using var session = new SkinEditSession(ModelSkin(), null, null, log.Add) { CoalesceWindowMs = 0 };
            string broken = Path.Combine(dir, "skin-broken.json");
            File.WriteAllText(broken, "this is not a skin");
            session.BeginGroup();
            Set(session, Field.Border, 1);

            Assert.That(session.Restore(new SkinBackup(broken, DateTime.UtcNow)), Is.False);

            Assert.That(log, Has.Some.Contains("ERR_SKIN_RESTORE_FAILED"));
            Assert.That(session.EndGroup(), Is.Null, "the restore ended the group");
            Set(session, Field.Border, 2);
            Assert.That(session.Undo(), Is.True);
            Assert.That(Shown(session, Field.Border), Is.EqualTo(BorderHex[1]), "the edit after the restore is a step of its own");
        }

        [Test]
        public void ARestoreOfACopyThatCannotBeReadEndsTheOpenGroupFirst()
        {
            var log = new List<string>();
            using var session = new SkinEditSession(ModelSkin(), null, null, log.Add) { CoalesceWindowMs = 0 };
            session.BeginGroup();
            Set(session, Field.Border, 1);

            Assert.That(session.Restore(new SkinBackup(Path.Combine(dir, "missing.json"), DateTime.UtcNow)), Is.False);

            Assert.That(log, Has.Some.Contains("ERR_SKIN_RESTORE_FAILED"));
            Assert.That(session.EndGroup(), Is.Null, "the restore ended the group, as it does for a copy that is not a skin");
        }

        private SkinEditSession OpenFolderSession(List<string> log)
        {
            string folder = Path.Combine(dir, FolderSkinName);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, SkinFile.FileName), CompactOriginal);
            var skin = JsonConvert.DeserializeObject<SkinData>(CompactOriginal)!;
            var session = new SkinEditSession(skin, folder, null, log.Add) { CoalesceWindowMs = 0 };
            sessions.Add(session);
            return session;
        }

        // Polls skin.json until it passes the check: the save timer runs on its own thread, SaveDelayMs after the last change.
        private static void WaitForFile(string path, Func<string, bool> check, string what)
        {
            var clock = Stopwatch.StartNew();
            string text = "";
            while (clock.Elapsed < HangGuard.Limit)
            {
                try
                {
                    text = File.ReadAllText(path);
                    if (check(text)) return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The save replaces the file through a temporary one; the next poll reads the result.
                }
                Thread.Sleep(20);
            }
            Assert.Fail($"{HangGuard.Message(what)} skin.json holds:\n{text}");
        }

        private static void AssertTopToken(SkinEditSession session, List<UndoGroupToken> tokens, int top)
        {
            for (int i = 0; i < tokens.Count; i++)
            {
                if (session.IsTopUndoStep(tokens[i]) != (i == top)) Assert.Fail($"IsTopUndoStep(token of group {i}) is {i != top} while the top step is group {top}'s (-1: none)");
            }
        }

        // ---------------------------------------------------------------- the followed fields

        private static Colour4 WithAlpha(string hex, float alpha) => Colour4.FromHex(hex).MultiplyAlpha(alpha);

        private static int PaletteSize(Field field) => field switch
        {
            Field.Border => BorderHex.Length,
            Field.Label => LabelHex.Length,
            Field.HoldNote => HoldHex.Length,
            Field.TypingBackground => TypingBackgrounds.Length,
            Field.TypingGlow => TypingGlows.Length,
            _ => 2
        };

        // Each setter has a coalesce key of its own, and the simultaneous-note switch has none. Only equality matters to the model.
        private static string? KeyOf(Field field) => field == Field.Simultaneous ? null : field.ToString();

        /// <summary>
        /// A per-key skin whose followed fields were set through their own setters, so the starting document already holds each
        /// key in the form an edit writes and a value back at its start is the same document again.
        /// </summary>
        private static SkinData ModelSkin()
        {
            var skin = new SkinData { Name = "Invented model skin" };
            using var setup = new SkinEditSession(skin, null, null, _ => { });
            foreach (var field in Fields) Set(setup, field, 0);
            return skin;
        }

        private static void Set(SkinEditSession session, Field field, int value)
        {
            switch (field)
            {
                case Field.Border: session.SetColour(SkinColourField.Border, Colour4.FromHex(BorderHex[value])); break;
                case Field.Label: session.SetColour(SkinColourField.Label, Colour4.FromHex(LabelHex[value])); break;
                case Field.HoldNote: session.SetColour(SkinColourField.HoldNote, Colour4.FromHex(HoldHex[value])); break;
                case Field.TypingBackground: session.SetTypingColour(TypingColourField.Background, TypingBackgrounds[value]); break;
                case Field.TypingGlow: session.SetTypingColour(TypingColourField.Glow, TypingGlows[value]); break;
                default: session.SetSimultaneousNotes(value == 1); break;
            }
        }

        // The editor applying the value it shows, as a colour picker does when it opens on the current colour.
        private static void SetShown(SkinEditSession session, Field field)
        {
            switch (field)
            {
                case Field.Border: session.SetColour(SkinColourField.Border, session.Colour(SkinColourField.Border)); break;
                case Field.Label: session.SetColour(SkinColourField.Label, session.Colour(SkinColourField.Label)); break;
                case Field.HoldNote: session.SetColour(SkinColourField.HoldNote, session.Colour(SkinColourField.HoldNote)); break;
                case Field.TypingBackground: session.SetTypingColour(TypingColourField.Background, session.TypingColour(TypingColourField.Background) ?? Colour4.White); break;
                case Field.TypingGlow: session.SetTypingColour(TypingColourField.Glow, session.TypingColour(TypingColourField.Glow) ?? Colour4.White); break;
                default: session.SetSimultaneousNotes(session.SimultaneousNotes); break;
            }
        }

        private static string Shown(SkinEditSession session, Field field) => field switch
        {
            Field.Border => HexColour.Format(session.Colour(SkinColourField.Border)),
            Field.Label => HexColour.Format(session.Colour(SkinColourField.Label)),
            Field.HoldNote => HexColour.Format(session.Colour(SkinColourField.HoldNote)),
            Field.TypingBackground => Describe(session.TypingColour(TypingColourField.Background)),
            Field.TypingGlow => Describe(session.TypingColour(TypingColourField.Glow)),
            _ => session.SimultaneousNotes ? "on" : "off"
        };

        private static string Expected(Field field, int value) => field switch
        {
            Field.Border => BorderHex[value],
            Field.Label => LabelHex[value],
            Field.HoldNote => HoldHex[value],
            Field.TypingBackground => Describe(TypingBackgrounds[value]),
            Field.TypingGlow => Describe(TypingGlows[value]),
            _ => value == 1 ? "on" : "off"
        };

        private static string Describe(Colour4? colour) =>
            colour is { } c ? $"{HexColour.Format(c)} a={c.A.ToString("0.###", CultureInfo.InvariantCulture)}" : "unset";

        private static string DocumentKey(Field field) => field switch
        {
            Field.Border => "border",
            Field.Label => "label",
            Field.HoldNote => "holdNote",
            Field.TypingBackground => TypingSkinKeys.BackgroundColor,
            Field.TypingGlow => TypingSkinKeys.GlowColor,
            _ => "simultaneousNotesEnabled"
        };

        // The form each setter writes: plain hex for a per-key skin's colours, the channel object for the typing box.
        private static JToken DocumentValue(Field field, int value) => field switch
        {
            Field.Border => new JValue(BorderHex[value]),
            Field.Label => new JValue(LabelHex[value]),
            Field.HoldNote => new JValue(HoldHex[value]),
            Field.TypingBackground => CustomSkinDefaults.Rgba(TypingBackgrounds[value]),
            Field.TypingGlow => CustomSkinDefaults.Rgba(TypingGlows[value]),
            _ => new JValue(value == 1)
        };

        private static JObject DocumentOf(JObject basis, State state)
        {
            var document = (JObject)basis.DeepClone();
            var colors = (JObject)document["colors"]!;
            foreach (var field in Fields) colors[DocumentKey(field)] = DocumentValue(field, state[field]);
            return document;
        }

        private static string StateText(State state) => string.Join(", ", Fields.Select(f => $"{f} {Expected(f, state[f])}"));

        private static string? TextOf(SkinEditSession session) => (string?)DocumentTextField!.GetValue(session);

        private static int CountOf(FieldInfo field, SkinEditSession session) => ((ICollection)field.GetValue(session)!).Count;

        private static string Describe(Op op) => op.Kind switch
        {
            OpKind.Edit => $"CoalesceWindowMs = {(op.Pause ? 0 : QuickWindowMs)}; {SetterText(op.Field, op.Value)}",
            OpKind.EditShown => $"CoalesceWindowMs = {(op.Pause ? 0 : QuickWindowMs)}; set {op.Field} to the value it shows",
            OpKind.EditDead => $"CoalesceWindowMs = {(op.Pause ? 0 : QuickWindowMs)}; SetColour(Key, #FFFFFF), which a per-key skin has no field for",
            OpKind.Begin => "BeginGroup()",
            OpKind.End => "EndGroup()",
            OpKind.Undo => "Undo()",
            OpKind.Redo => "Redo()",
            OpKind.Flush => "Flush()",
            OpKind.Restore => $"Restore(backup {op.Value}: {StateText(BackupStates[op.Value])})",
            OpKind.RestoreBroken => "Restore(a backup that is not JSON)",
            _ => $"CoalesceWindowMs = 0; {op.Value} edits of Border, each its own step"
        };

        private static string SetterText(Field field, int value) => field switch
        {
            Field.Border => $"SetColour(Border, {BorderHex[value]})",
            Field.Label => $"SetColour(Label, {LabelHex[value]})",
            Field.HoldNote => $"SetColour(HoldNote, {HoldHex[value]})",
            Field.TypingBackground => $"SetTypingColour(Background, {Describe(TypingBackgrounds[value])})",
            Field.TypingGlow => $"SetTypingColour(Glow, {Describe(TypingGlows[value])})",
            _ => $"SetSimultaneousNotes({(value == 1 ? "true" : "false")})"
        };

        // ---------------------------------------------------------------- the model

        /// <summary>The skin as the model sees it: the palette index of every followed field.</summary>
        private readonly record struct State(int Border, int Label, int HoldNote, int TypingBackground, int TypingGlow, int Simultaneous)
        {
            public int this[Field field] => field switch
            {
                Field.Border => Border,
                Field.Label => Label,
                Field.HoldNote => HoldNote,
                Field.TypingBackground => TypingBackground,
                Field.TypingGlow => TypingGlow,
                _ => Simultaneous
            };

            public State With(Field field, int value) => field switch
            {
                Field.Border => this with { Border = value },
                Field.Label => this with { Label = value },
                Field.HoldNote => this with { HoldNote = value },
                Field.TypingBackground => this with { TypingBackground = value },
                Field.TypingGlow => this with { TypingGlow = value },
                _ => this with { Simultaneous = value }
            };
        }

        /// <summary>
        /// The undo history as the contract describes it, on <see cref="State"/> values instead of skin.json texts. A step holds
        /// the state before its change, the exact text the model saw for that state, and an id that follows it between the
        /// two lists. Where the contract is silent the model follows the session's choices: an edit that changes nothing
        /// leaves a coalescing run as it was, the end of a group that made a step breaks a run, and a group's step is pushed at
        /// its first change, clearing the redo list and pushing out the oldest step at the cap. A group that later ends at its
        /// start takes its step back and gives back the redo steps and the oldest step, so the history is as before the group.
        /// </summary>
        private sealed class Model
        {
            public sealed record Entry(State State, string? Text, long Id);

            public State Current;
            public string? CurrentText;
            public readonly List<Entry> UndoSteps = new();
            public readonly List<Entry> RedoSteps = new();
            private string? lastKey;
            private int depth;
            private long groupStep;
            private List<Entry>? groupClearedRedo;
            private Entry? groupEvicted;
            public int Changes;
            public Tally? Tally;
            private long lastId;
            private readonly HashSet<long> handedOut = new();

            public void Edit(State next, string? key, bool pause)
            {
                if (next == Current) return;
                bool grouped = depth > 0;
                bool merge = grouped ? groupStep != 0 : key != null && key == lastKey && UndoSteps.Count > 0 && !pause;
                if (!merge)
                {
                    if (grouped)
                    {
                        groupClearedRedo = new List<Entry>(RedoSteps);
                        groupEvicted = UndoSteps.Count >= SkinEditSession.MaxUndoSteps ? UndoSteps[0] : null;
                    }
                    long id = Push(Current, CurrentText);
                    if (grouped) groupStep = id;
                }
                else if (!grouped && Tally != null)
                {
                    Tally.Merges++;
                }
                Current = next;
                CurrentText = null;
                lastKey = grouped ? null : key;
                Changes++;
                if (!grouped && merge && UndoSteps[^1].State == Current)
                {
                    CurrentText = UndoSteps[^1].Text;
                    UndoSteps.RemoveAt(UndoSteps.Count - 1);
                    lastKey = null;
                    if (Tally != null) Tally.RunsBackAtStart++;
                }
            }

            public void Begin()
            {
                if (depth > 0 && Tally != null) Tally.NestedBegins++;
                depth++;
            }

            public long? EndGroup()
            {
                if (depth > 1)
                {
                    depth--;
                    return null;
                }
                long? step = FinishGroup(forced: false);
                if (step is { } id)
                {
                    handedOut.Add(id);
                    if (Tally != null) Tally.Tokens++;
                }
                return step;
            }

            public void Flush() => FinishGroup(forced: true);

            public bool Undo() => Move(UndoSteps, RedoSteps);

            public bool Redo() => Move(RedoSteps, UndoSteps);

            public bool Restore(State state, string text)
            {
                FinishGroup(forced: true);
                if (state == Current)
                {
                    if (Tally != null) Tally.RestoresOfTheSameSkin++;
                    return true;
                }
                Push(Current, CurrentText);
                Current = state;
                CurrentText = text;
                lastKey = null;
                Changes++;
                return true;
            }

            public bool RestoreBroken()
            {
                FinishGroup(forced: true);
                return false;
            }

            private long? FinishGroup(bool forced)
            {
                if (depth == 0) return null;
                if (forced && Tally != null) Tally.ForcedEnds++;
                long step = groupStep;
                var clearedRedo = groupClearedRedo;
                var evicted = groupEvicted;
                depth = 0;
                groupStep = 0;
                groupClearedRedo = null;
                groupEvicted = null;
                if (step == 0)
                {
                    if (Tally != null) Tally.EmptyGroups++;
                    return null;
                }
                lastKey = null;
                if (UndoSteps[^1].State == Current)
                {
                    CurrentText = UndoSteps[^1].Text;
                    UndoSteps.RemoveAt(UndoSteps.Count - 1);
                    if (evicted != null) UndoSteps.Insert(0, evicted);
                    if (clearedRedo != null) RedoSteps.AddRange(clearedRedo);
                    if (Tally != null) Tally.GroupsBackAtStart++;
                    return null;
                }
                return step;
            }

            public string Dump() =>
                $"Model: {StateText(Current)}; undo step ids [{string.Join(", ", UndoSteps.Select(s => s.Id))}]; redo step ids [{string.Join(", ", RedoSteps.Select(s => s.Id))}]; " +
                $"group depth {depth}{(groupStep != 0 ? $" with step {groupStep}" : "")}; last coalesce key {lastKey ?? "none"}.";

            private bool Move(List<Entry> from, List<Entry> to)
            {
                FinishGroup(forced: true);
                if (from.Count == 0) return false;
                var entry = from[^1];
                from.RemoveAt(from.Count - 1);
                to.Add(new Entry(Current, CurrentText, entry.Id));
                Current = entry.State;
                CurrentText = entry.Text;
                lastKey = null;
                Changes++;
                if (UndoSteps.Count > 0 && handedOut.Contains(UndoSteps[^1].Id) && Tally != null) Tally.TokensOnTopAgain++;
                return true;
            }

            private long Push(State state, string? text)
            {
                long id = ++lastId;
                UndoSteps.Add(new Entry(state, text, id));
                if (UndoSteps.Count > SkinEditSession.MaxUndoSteps)
                {
                    UndoSteps.RemoveAt(0);
                    if (Tally != null) Tally.StepsPushedOut++;
                }
                RedoSteps.Clear();
                return id;
            }
        }

        /// <summary>How often the generated sequences reached each case of the contract, so a run shows what it exercised.</summary>
        private sealed class Tally
        {
            public int Tokens, NestedBegins, EmptyGroups, GroupsBackAtStart, ForcedEnds, TokensOnTopAgain, Merges, RunsBackAtStart, StepsPushedOut, RestoresOfTheSameSkin;

            public override string ToString() =>
                $"{Tokens} group tokens, {NestedBegins} nested begins, {EmptyGroups} groups without a change, {GroupsBackAtStart} groups back at their start, " +
                $"{ForcedEnds} groups ended by undo, redo, flush or restore, {TokensOnTopAgain} token steps back on top, {Merges} merged edits, " +
                $"{RunsBackAtStart} merged runs back at their start, {StepsPushedOut} steps pushed out by the cap, {RestoresOfTheSameSkin} restores of the same skin";
        }

        private enum OpKind
        {
            Edit,
            EditShown,
            EditDead,
            Begin,
            End,
            Undo,
            Redo,
            Flush,
            Restore,
            RestoreBroken,
            Fill
        }

        /// <param name="Value">The palette index of an edit, the backup of a restore, or the number of steps of a fill.</param>
        /// <param name="Pause">Whether an edit follows the last one after a pause past the coalesce window.</param>
        private readonly record struct Op(OpKind Kind, Field Field = Field.Border, int Value = 0, bool Pause = false);

        private sealed record Backup(SkinBackup File, State State, string Text);

        private sealed record Bench(JObject Basis, string BasisText, IReadOnlyList<Backup> Backups, SkinBackup Broken);

        /// <param name="Index">The operation that failed, counted from 0 over the sequence and the closing flush, undo and redo.</param>
        private sealed record Outcome(bool Failed, int Index, string Kind, string Detail, int Operations, List<string>? Trace);

        private sealed class Mismatch : Exception
        {
            public Mismatch(string kind, string detail) : base(detail) => Kind = kind;

            public string Kind { get; }
        }
    }
}
