using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Judge.CaseMaking
{
    /// <summary>A play made by hand to show rules of <c>docs/formats/ortr.md</c>.</summary>
    /// <param name="Rules">The rules the case shows, each with the heading it stands under.</param>
    /// <param name="Expect">
    /// What the play judged by its own rule gives, worked out from the document: one token for each result in order, then
    /// totals after <c>|</c>. A token is the place of the note or section in the chart, then <c>+</c> for a
    /// press, <c>-</c> for a release, <c>&gt;</c> for the end of a roll, <c>=</c> for a section or <c>*</c> for a mine, the
    /// judgment, and where the case turns on it <c>:worth</c> or <c>@tick</c>. The totals are <c>combo</c>, <c>score</c>, <c>accuracy</c>, <c>mines</c> and
    /// <c>grade</c>.
    /// </param>
    internal sealed record RuleCase(string Id, IReadOnlyList<(string Heading, string Rule)> Rules, string Expect, CaseBuilder Play)
    {
        public CaseFiles Build() => Play.Build(Id, "rule", string.Join("; ", Rules.Select(rule => rule.Rule)));
    }

    /// <summary>
    /// The cases made by hand. Every rule of the re-judging of a Rhythm Judge replay that the document states in a sentence of
    /// its own has one; the shared rules have one in each mode, because each mode has a judge of its own. Times are written for
    /// R7 at normal speed unless a case says otherwise: presses are Marvelous to 155,000 ticks, Perfect to 375,000, Great to
    /// 705,000, Good to 1,005,000 and Bad to 1,245,000; releases to 292,500, 742,500, 1,237,500, 1,687,500 and 2,047,500.
    /// </summary>
    internal static class RuleCases
    {
        private const string Order = "The judging order";
        private const string Typing = "Re-judging a Typing replay";
        private const string Lanes = "Re-judging a VSRG replay";
        private const string Worth = "What one hit is worth";
        private const string NoteChoice = "The note a press counts for";
        private const string TakingUp = "Taking up a dropped hold";
        private const string Passed = "A dropped hold that a later note passes";
        private const string AfterBreak = "A release after a break";
        private const string Grade = "Grade";
        private const string Rolls = "Rolls";

        // The rules no file can reach, and why.
        public static readonly IReadOnlyList<(string Heading, string Rule, string Why)> Unreachable = new[]
        {
            (Lanes, "A hold that ends before it starts ends at its start.",
                "A chart states the length of a hold, which is more than 0."),
            (Lanes, "After note.end + R.Miss the release of a hold set aside by a pause is a miss.",
                "Under rules version 1 a hold that late has missed its release before the pause begins.")
        };

        public static IEnumerable<RuleCase> All() =>
            Shared("typing", () => CaseBuilder.RhythmTyper(12, 13, 14, 15))
                .Concat(Shared("mania", () => CaseBuilder.Mania(4)))
                .Concat(TypingOnly())
                .Concat(ManiaOnly())
                .Concat(EveryWindowEdge())
                .Concat(ManiaRolls());

        private static long Ms(long milliseconds) => milliseconds * 10_000;

        private static RuleCase Case(string id, CaseBuilder play, string expect, params (string, string)[] rules) =>
            new(id, rules, expect, play);

        // Rules both judges follow, each case once for every mode.
        private static IEnumerable<RuleCase> Shared(string mode, Func<CaseBuilder> make)
        {
            CaseBuilder c = make();
            c.Tap(0, Ms(1000));
            c.Tap(0, Ms(2000));
            c.Press(0, Ms(1000));
            c.Release(0, Ms(1030));
            c.Press(0, Ms(2000) + 1);
            c.Release(0, Ms(2030));
            yield return Case($"{mode}-worth-full", c, "0+marvelous:10000000@10000000 1+marvelous:9999999@20000001",
                (Worth, "Only a hit with no error at all is worth 10000000."),
                (Worth, "Between two entries of the table the worth is rounded down."));

            c = make();
            c.Hold(0, Ms(1000), Ms(2000));
            c.Press(0, Ms(1000));
            c.Release(0, Ms(2100));
            yield return Case($"{mode}-worth-release", c, "0+marvelous:10000000@10000000 0-great:5898214@21000000",
                (Worth, "A release is measured on the press curve shrunk by 166 / 273."),
                (Worth, "The distance on the curve is rounded up to a real tick."),
                (Worth, "The products of the distance can pass 64 bits."));

            c = make();
            c.Level = 13;
            c.Tap(0, Ms(1000));
            c.Press(0, Ms(1070));
            yield return Case($"{mode}-worth-bad-zero", c, "0+bad:0@10700000",
                (Worth, "The windows decide the judgment and the curve the worth, each on its own: a Bad hit can be worth 0."),
                (Worth, "A distance of 1245000 or more on the curve is worth 0."));

            c = make();
            c.RatePermille = 1500;
            c.AudioOffsetMs = 30;
            c.Tap(0, Ms(1000));
            c.Tap(0, Ms(3000));
            c.Press(0, Ms(1000) + 450_000 + 150_000);
            c.Release(0, Ms(1100));
            c.Press(0, Ms(3000) + 450_000);
            yield return Case($"{mode}-speed", c, "0+marvelous:9950713@10150000 1+marvelous:10000000@30000000",
                (Worth, "The distance on the curve is in real ticks, so the speed scales it."),
                (mode == "typing" ? Typing : Lanes, "The offsets in ticks are the milliseconds times ratePermille times 10."));

            c = make();
            c.Tap(0, Ms(1000));
            c.Tap(0, Ms(1100));
            c.Press(0, Ms(1000) + 699_999);
            c.Release(0, Ms(1071));
            c.Press(0, Ms(1100));
            yield return Case($"{mode}-choice-older", c, "0+great:4278170@10699999 1+marvelous:10000000@11000000",
                (NoteChoice, "Between two notes the older one keeps the press while (s - a.start) x 10 < (b.start - a.start) x 7."));

            c = make();
            c.Tap(0, Ms(1000));
            c.Tap(0, Ms(1100));
            c.Press(0, Ms(1000) + 700_000);
            c.Release(0, Ms(1071));
            c.Press(0, Ms(1000) + 1_245_000);
            yield return Case($"{mode}-choice-newer", c, "1+perfect:9456015@10700000 0+bad:0@11245000",
                (NoteChoice, "At seven tenths of the gap the press counts for the newer note."),
                (NoteChoice, "A note passed over stays open for a later press until its window ends."));

            c = make();
            c.Tap(0, Ms(1000));
            c.Tap(0, Ms(1000));
            c.Press(0, Ms(1000));
            c.Release(0, Ms(1005));
            c.Press(0, Ms(1010));
            yield return Case($"{mode}-choice-equal-starts", c, "0+marvelous:10000000@10000000 1+marvelous:9950713@10100000",
                (NoteChoice, "Of equal starts the first in the judging order is taken."),
                (NoteChoice, "With only one candidate the press takes it."));

            c = make();
            c.Tap(0, Ms(1000));
            c.Tap(0, Ms(3000));
            c.Press(0, Ms(1000) - 1_245_000);
            c.Release(0, Ms(900));
            c.Press(0, Ms(3000) - 1_245_001);
            yield return Case($"{mode}-choice-window", c, "0+bad:0@8755000 1+miss:0@31245000",
                (NoteChoice, "The candidates are the notes of the key not yet judged and within W.Miss of the press."));

            c = make();
            c.Tap(0, Ms(1000));
            c.Tap(0, Ms(1500));
            c.Press(0, Ms(1000));
            c.Press(0, Ms(1500));
            c.Release(0, Ms(1600));
            yield return Case($"{mode}-press-down", c, "0+marvelous:10000000@10000000 1+miss:0@16245000",
                (mode == "typing" ? Typing : Lanes, "A press is ignored when the key is already down."));

            c = make();
            c.Hold(0, Ms(1000), Ms(2000));
            c.Release(0, Ms(900));
            c.Press(0, Ms(1000));
            c.Release(0, Ms(2000));
            c.Release(0, Ms(2010));
            yield return Case($"{mode}-release-up", c, "0+marvelous:10000000@10000000 0-marvelous:10000000@20000000",
                (mode == "typing" ? Typing : Lanes, "A release is ignored when the key is up, as every key is at the start."));

            c = make();
            c.Tap(0, Ms(1000));
            c.Hold(1, Ms(1500), Ms(2500));
            c.Press(0, Ms(1000));
            c.Release(0, Ms(1030));
            c.Press(1, Ms(1500));
            c.Release(1, Ms(2500));
            yield return Case($"{mode}-results", c, "0+marvelous:10000000@10000000 1+marvelous:10000000@15000000 1-marvelous:10000000@25000000 | combo=3",
                (mode == "typing" ? Typing : Lanes, "A tap is one result and a hold two, its press and its release."));

            c = make();
            c.Tap(0, Ms(1000));
            c.Tap(1, Ms(2000));
            c.Press(0, Ms(1000) + 1_245_000);
            c.Press(1, Ms(2000) + 1_245_001);
            yield return Case($"{mode}-expiry-press", c, "0+bad:0@11245000 1+miss:0@21245000",
                (mode == "typing" ? Typing : Lanes, "A note not pressed is a miss once note.start + W.Miss has passed; at that tick it can still be hit."));

            c = make();
            c.Hold(0, Ms(1000), Ms(2000));
            c.Hold(1, Ms(3000), Ms(4000));
            c.Press(0, Ms(1000));
            c.Release(0, Ms(2000) + 2_047_500);
            c.Press(1, Ms(3000));
            c.Release(1, Ms(4000) + 2_047_501);
            yield return Case($"{mode}-expiry-release", c, "0+marvelous:10000000@10000000 0-bad:0@22047500 1+marvelous:10000000@30000000 1-miss:0@42047500",
                (mode == "typing" ? Typing : Lanes, "A held hold misses its release once note.end + R.Miss has passed on the release clock."),
                (mode == "typing" ? Typing : Lanes, "Each window is inclusive."));

            c = make();
            c.Hold(0, Ms(1000), Ms(2000));
            c.Hold(1, Ms(3000), Ms(4000));
            c.Press(0, Ms(1000));
            c.Release(0, Ms(2000) - 2_047_500);
            c.Press(1, Ms(3000));
            c.Release(1, Ms(4000) - 2_047_501);
            yield return Case($"{mode}-release-early", c, "0+marvelous:10000000@10000000 0-bad:0@17952500 1+marvelous:10000000@30000000 1-miss:0@42047500 | combo=3",
                (mode == "typing" ? Typing : Lanes, "A release before note.end - R.Miss lets the hold go early and judges nothing."));

            c = make();
            c.Hold(0, Ms(1000), Ms(6000));
            c.Tap(1, Ms(1500));
            c.Tap(1, Ms(2000));
            c.Tap(1, Ms(3000));
            c.Press(0, Ms(1000));
            c.Release(0, Ms(1200));
            c.Press(1, Ms(1500));
            c.Release(1, Ms(1530));
            c.Press(1, Ms(2000));
            c.Release(1, Ms(2030));
            c.Press(0, Ms(2500));
            c.Release(0, Ms(2800));
            c.Press(1, Ms(3000));
            c.Release(1, Ms(3030));
            c.Press(0, Ms(3500));
            c.Release(0, Ms(6000));
            yield return Case($"{mode}-first-break", c, "0+marvelous:10000000@10000000 1+marvelous:10000000@15000000 2+marvelous:10000000@20000000 3+marvelous:10000000@30000000 0-bad:591958@60000000 | combo=4",
                (mode == "typing" ? Typing : Lanes, "Only the first time a hold is let go early sets the combo to 0."),
                (AfterBreak, "After a break the release is judged Bad at best and worth at most 591958 above level 1."));

            c = make();
            c.Hold(0, Ms(1000), Ms(6000));
            c.Tap(1, Ms(1500));
            c.Tap(1, Ms(2000));
            c.Tap(1, Ms(3000));
            c.Press(1, Ms(1500));
            c.Release(1, Ms(1530));
            c.Press(1, Ms(2000));
            c.Release(1, Ms(2030));
            c.Press(0, Ms(2500));
            c.Release(0, Ms(2800));
            c.Press(1, Ms(3000));
            c.Release(1, Ms(3030));
            c.Press(0, Ms(3500));
            c.Release(0, Ms(6000));
            yield return Case($"{mode}-missed-press", c, "0+miss:0@11245000 1+marvelous:10000000@15000000 2+marvelous:10000000@20000000 3+marvelous:10000000@30000000 0-bad:591958@60000000 | combo=2",
                (mode == "typing" ? Typing : Lanes, "A missed press is not a time the hold was let go early."),
                (AfterBreak, "A hold whose press missed has its release judged as after a break."));

            c = make();
            c.Level = 1;
            c.Hold(0, Ms(1000), Ms(2000));
            c.Press(0, Ms(1000));
            c.Release(0, Ms(1300));
            c.Press(0, Ms(1400));
            c.Release(0, Ms(2000));
            yield return Case($"{mode}-break-level-1", c, "0+marvelous:10000000@10000000 0-bad:1404900@20000000",
                (AfterBreak, "At level 1 a release after a break is worth at most 1404900."));

            c = make();
            c.Hold(0, Ms(1000), Ms(2000));
            c.Hold(1, Ms(4000), Ms(5000));
            c.Press(0, Ms(1000));
            c.Release(0, Ms(1300));
            c.Press(0, Ms(2000) + 1_365_000);
            c.Release(0, Ms(2000) + 1_375_000);
            c.Press(1, Ms(4000));
            c.Release(1, Ms(4300));
            c.Press(1, Ms(5000) + 1_365_001);
            c.Release(1, Ms(5000) + 1_375_000);
            yield return Case($"{mode}-takeup-end", c, "0+marvelous:10000000@10000000 0-bad:591958@21375000 1+marvelous:10000000@40000000 1-miss:0@52047500",
                (TakingUp, "A press takes a dropped hold up while 3 x s <= 3 x note.end + 2 x Bad of the release windows."),
                (TakingUp, "A hold waits to be pressed until its release is judged."),
                (TakingUp, "A hold with no next note on its key has no other limit."));

            c = make();
            c.Hold(0, Ms(1000), Ms(3000));
            c.Tap(0, Ms(1500));
            c.Hold(1, Ms(4000), Ms(6000));
            c.Tap(1, Ms(4500));
            c.Press(0, Ms(1000));
            c.Release(0, Ms(1100));
            c.Press(0, Ms(1450));
            c.Release(0, Ms(1460));
            c.Press(0, Ms(1500) - 1);
            c.Release(0, Ms(3000));
            c.Press(1, Ms(4000));
            c.Release(1, Ms(4100));
            c.Press(1, Ms(4450));
            c.Release(1, Ms(4460));
            c.Press(1, Ms(4500));
            c.Release(1, Ms(4510));
            yield return Case($"{mode}-takeup-next", c, "0+marvelous:10000000@10000000 1+great:7604292@14500000 0-bad:591958@30000000 2+marvelous:10000000@40000000 3+great:7604292@44500000 2-miss:0@62047500",
                (TakingUp, "A dropped hold can be taken up only while s < next.start."),
                (TakingUp, "The next note is the one after the hold on its key in order of start; it may start inside the hold."));

            c = make();
            c.Hold(0, Ms(1000), Ms(2000));
            c.Tap(0, Ms(2200));
            c.Tap(1, Ms(2500));
            c.Hold(0, Ms(4000), Ms(5000));
            c.Tap(0, Ms(5200));
            c.Press(0, Ms(1000));
            c.Release(0, Ms(1200));
            c.Press(0, Ms(2200));
            c.Release(0, Ms(2230));
            c.Press(1, Ms(2500));
            c.Release(1, Ms(2530));
            c.Press(0, Ms(4000));
            c.Release(0, Ms(4200));
            c.Press(0, Ms(5080));
            c.Release(0, Ms(5085));
            c.Press(0, Ms(5100));
            c.Release(0, Ms(5110));
            yield return Case($"{mode}-passed-press", c,
                "0+marvelous:10000000@10000000 1+marvelous:10000000@22000000 0-miss:0@22000000 2+marvelous:10000000@25000000 3+marvelous:10000000@40000000 4+bad:36656@50800000 3-miss:0@50800000 | combo=2",
                (Passed, "A waiting hold misses its release at once when a note that starts after its end is pressed."),
                (Passed, "The hit is counted first and the hold's miss right after it, so the miss ends the combo."),
                (Passed, "A hold that was passed cannot be taken up."));

            c = make();
            c.Hold(0, Ms(1000), Ms(2000));
            c.Hold(0, Ms(1500), Ms(2150));
            c.Hold(1, Ms(3000), Ms(4000));
            c.Hold(1, Ms(3200), Ms(3600));
            c.Press(0, Ms(1000));
            c.Release(0, Ms(1100));
            c.Press(0, Ms(1500));
            c.Release(0, Ms(2150));
            c.Press(1, Ms(3000));
            c.Release(1, Ms(3100));
            c.Press(1, Ms(3200));
            c.Release(1, Ms(3600));
            c.Press(1, Ms(3700));
            yield return Case($"{mode}-passed-release", c,
                "0+marvelous:10000000@10000000 1+marvelous:10000000@15000000 1-marvelous:10000000@21500000 0-miss:0@21500000 2+marvelous:10000000@30000000 3+marvelous:10000000@32000000 3-marvelous:10000000@36000000 2-miss:0@42047500",
                (Passed, "A waiting hold misses its release at once when a hold that ends after it is released."));

            c = make();
            c.Hold(0, Ms(1000), Ms(2000));
            c.Tap(0, Ms(2050));
            c.Press(0, Ms(1000));
            c.Release(0, Ms(1100));
            yield return Case($"{mode}-passed-missed", c, "0+marvelous:10000000@10000000 1+miss:0@21745000 0-miss:0@22047500",
                (Passed, "Only a hit judged other than a miss passes a hold."),
                (Passed, "A missed note ends no hold: the hold misses its release when its window ends."));

            c = make();
            c.Hold(0, Ms(1000), Ms(1010));
            c.Tap(0, Ms(1050));
            c.Press(0, Ms(1040));
            yield return Case($"{mode}-passed-later", c, "1+marvelous:9950713@10400000 0+miss:0@11245000 0-miss:0@11245000",
                (Passed, "A hold that comes to wait after such a hit misses its release at that moment."));

            // A release offset large enough to put the tick a hold comes to wait before the hit that passes it.
            c = make();
            c.ReleaseOffsetMs = 210;
            c.Hold(0, Ms(1000), Ms(1100));
            c.Tap(0, Ms(1110));
            c.Press(0, Ms(1090));
            c.Release(0, Ms(1092));
            c.Press(0, Ms(1095));
            c.Pause(Ms(1097), () => c.Release(0, Ms(1097)));
            yield return Case($"{mode}-passed-before", c,
                mode == "typing"
                    ? "1+perfect:9806098@10900000 0+good:957572@10950000 0-miss:0@8870000"
                    : "1+perfect:9806098@10900000 0+good:957572@10950000 0-miss:0@12215000",
                (Passed, "A hold that comes to wait after the hit that passes it misses at the tick it came to wait, even before that hit."));

            c = make();
            c.Tap(0, Ms(1000));
            c.Tap(0, Ms(3000));
            c.Press(0, Ms(1000));
            c.Release(0, Ms(1030));
            c.Press(0, Ms(3000) + 371_486);
            yield return Case($"{mode}-grade-border", c,
                "0+marvelous:10000000@10000000 1+perfect:8999497@30371486 | accuracy=9499748 grade=SS",
                (Grade, "S starts at an accuracy of 9499500."));

            c = make();
            c.Hold(0, Ms(1000), Ms(2100));
            c.Hold(0, Ms(1200), Ms(2150));
            c.Tap(0, Ms(2180));
            c.Press(0, Ms(1000));
            c.Release(0, Ms(1050));
            c.Press(0, Ms(1200));
            c.Release(0, Ms(1300));
            c.Press(0, Ms(2180));
            // Two holds with one start, the first of the chart let go after the second.
            c.Hold(1, Ms(4000), Ms(5000));
            c.Hold(1, Ms(4000), Ms(5100));
            c.Tap(1, Ms(5200));
            c.Press(1, Ms(3900));
            c.Release(1, Ms(3910));
            c.Press(1, Ms(3920));
            c.Release(1, Ms(3930));
            c.Press(1, Ms(3940));
            c.Release(1, Ms(3950));
            c.Press(1, Ms(5200));
            yield return Case($"{mode}-passed-order", c,
                "0+marvelous:10000000@10000000 1+marvelous:10000000@12000000 2+marvelous:10000000@21800000 0-miss:0@21800000 1-miss:0@21800000 3+good:620183@39000000 4+good:2649442@39200000 5+marvelous:10000000@52000000 3-miss:0@52000000 4-miss:0@52000000",
                (Passed, "Of several passed holds the earlier start misses first, then the judging order."));

            c = make();
            c.Hold(0, Ms(1000), Ms(3000));
            c.Hold(0, Ms(1200), Ms(3000));
            c.Press(0, Ms(1000));
            c.Release(0, Ms(1050));
            c.Press(0, Ms(1100));
            c.Release(0, Ms(1150));
            c.Press(0, Ms(1170));
            c.Release(0, Ms(3000));
            yield return Case($"{mode}-takeup-earliest", c, "0+marvelous:10000000@10000000 1+good:620183@11000000 0-bad:591958@30000000 1-miss:0@32047500",
                (mode == "typing" ? Typing : Lanes, "Of several holds that can be taken up, the earliest start is taken."));

            // Equal starts: RhythmTyper then takes the judging order, Mania the hold waiting longest.
            c = make();
            c.Hold(0, Ms(1000), Ms(3000));
            c.Hold(0, Ms(1000), Ms(3000));
            c.Press(0, Ms(900));
            c.Release(0, Ms(910));
            c.Press(0, Ms(920));
            c.Release(0, Ms(930));
            c.Press(0, Ms(940));
            c.Release(0, Ms(950));
            c.Press(0, Ms(960));
            c.Release(0, Ms(3000));
            yield return Case($"{mode}-takeup-equal-starts", c,
                mode == "typing"
                    ? "0+good:620183@9000000 1+good:2649442@9200000 0-bad:591958@30000000 1-miss:0@32047500"
                    : "0+good:620183@9000000 1+good:2649442@9200000 1-bad:591958@30000000 0-miss:0@32047500",
                mode == "typing"
                    ? (Typing, "Of equal starts the hold first in the judging order is taken up.")
                    : (Lanes, "Of equal starts the hold waiting longest is taken up."));

            c = make();
            c.Tap(0, Ms(1000));
            c.Hold(1, Ms(1000), Ms(5000));
            c.Hold(2, Ms(1000), Ms(1500));
            c.Press(1, Ms(1000));
            c.Press(2, Ms(1000));
            c.Release(2, Ms(1010));
            yield return Case($"{mode}-end", c, "1+marvelous:10000000@10000000 2+marvelous:10000000@10000000 0+miss:0@11245000 2-miss:0@17047500 1-miss:0@52047500",
                (mode == "typing" ? Typing : Lanes, "After the last event everything still open is settled by the rules of expiry."),
                (mode == "typing" ? Typing : Lanes, "What is overdue is settled earliest deadline first."));

            c = make();
            for (int i = 0; i < 21; i++) c.Tap(0, Ms(1000 + (500 * i)));
            for (int i = 0; i < 21; i++)
            {
                long at = Ms(1000 + (500 * i)) + (i == 20 ? 500_000 : 0);
                c.Press(0, at);
                c.Release(0, at + 10_000);
            }
            yield return Case($"{mode}-grade", c,
                string.Join(" ", Enumerable.Range(0, 20).Select(i => $"{i}+marvelous:10000000@{Ms(1000 + (500 * i))}"))
                    + " 20+great:7604292@110500000 | grade=S",
                (Grade, "From 95 % the grade is S, and SS only with no Great or worse and no mine hit."));

            c = make();
            c.Tap(3, Ms(900));
            c.Tap(0, Ms(1000));
            c.Tap(1, Ms(1000));
            c.Hold(0, Ms(2000), Ms(3000));
            c.Hold(1, Ms(2000), Ms(3000));
            c.Press(1, Ms(2000));
            c.Press(0, Ms(2000));
            yield return Case($"{mode}-expiry-order", c, "0+miss:0@10245000 1+miss:0@11245000 2+miss:0@11245000 4+marvelous:10000000@20000000 3+marvelous:10000000@20000000 3-miss:0@32047500 4-miss:0@32047500",
                (mode == "typing" ? Typing : Lanes, "Of notes not pressed with one deadline, the earlier start and then the judging order goes first."),
                (mode == "typing" ? Typing : Lanes, "Of held holds with one release deadline, the judging order decides."));

            c = make();
            c.Tap(1, Ms(1000));
            c.Tap(0, Ms(1000));
            c.Tap(2, Ms(3000));
            c.Hold(2, Ms(3000), Ms(4000));
            c.Press(2, Ms(3000));
            c.Release(2, Ms(4000));
            yield return Case($"{mode}-judging-order", c,
                "1+miss:0@11245000 0+miss:0@11245000 3+marvelous:10000000@30000000 2+miss:0@31245000 3-marvelous:10000000@40000000",
                (Order, "The judging order is that of the identity's text, not that of the chart."));

            c = make();
            c.Hold(0, Ms(1000), Ms(1700));
            c.Hold(1, Ms(1000), Ms(1700));
            c.Hold(2, Ms(3000), Ms(3700));
            c.Hold(3, Ms(3000), Ms(3700));
            c.Press(0, Ms(1000));
            c.Press(1, Ms(1000));
            c.Pause(Ms(1500), () =>
            {
                c.Release(1, Ms(1500));
                c.Release(0, Ms(1500));
            });
            c.Press(2, Ms(3000));
            c.Press(3, Ms(3000));
            c.Pause(Ms(3500), () => c.Release(3, Ms(3500)));
            c.Pause(Ms(3600), () => c.Release(2, Ms(3600)));
            yield return Case($"{mode}-aside-order", c,
                mode == "typing"
                    ? "0+marvelous:10000000@10000000 1+marvelous:10000000@10000000 1-bad:21435@15000000 0-bad:21435@15000000 "
                        + "2+marvelous:10000000@30000000 3+marvelous:10000000@30000000 3-bad:21435@35000000 2-great:5898214@36000000"
                    : "0+marvelous:10000000@10000000 1+marvelous:10000000@10000000 0-bad:21435@15000000 1-bad:21435@15000000 "
                        + "2+marvelous:10000000@30000000 3+marvelous:10000000@30000000 3-bad:21435@35000000 2-great:5898214@36000000",
                mode == "typing"
                    ? (Typing, "Holds set aside go by the earlier pause, then in the order they were set aside.")
                    : (Lanes, "Holds set aside with one deadline go by the judging order, after the earlier pause."));

            c = make();
            c.Hold(0, Ms(1000), Ms(3000));
            c.Tap(1, Ms(2000));
            c.Press(0, Ms(1000));
            c.Pause(Ms(1500), () => c.Release(0, Ms(1500)));
            c.Press(1, Ms(2000));
            yield return Case($"{mode}-aside-early", c, "0+marvelous:10000000@10000000 1+marvelous:10000000@20000000 0-miss:0@32047500 | combo=1",
                (mode == "typing" ? Typing : Lanes, "A release in a pause sets the hold aside at the pause's judged tick and judges nothing."),
                (mode == "typing" ? Typing : Lanes, "A hold set aside before note.end - R.Miss and not pressed again is let go early."));

            c = make();
            c.ReleaseOffsetMs = 50;
            c.Hold(0, Ms(1000), Ms(1600));
            c.Press(0, Ms(1000));
            c.Pause(Ms(1500), () => c.Release(0, Ms(1500)));
            yield return Case($"{mode}-aside-release", c, "0+marvelous:10000000@10000000 0-good:1286253@14500000",
                (mode == "typing" ? Typing : Lanes, "A hold set aside is settled after q + W.Miss as a release at q less the release offset."));

            c = make();
            c.Hold(0, Ms(1000), Ms(3000));
            c.Hold(1, Ms(4000), Ms(6000));
            c.Press(0, Ms(1000));
            c.Pause(Ms(1500), () => c.Release(0, Ms(1500)));
            c.Press(0, Ms(1500) + 1_245_000);
            c.Release(0, Ms(3000));
            c.Press(1, Ms(4000));
            c.Pause(Ms(4500), () => c.Release(1, Ms(4500)));
            c.Press(1, Ms(4500) + 1_245_001);
            c.Release(1, Ms(6000));
            yield return Case($"{mode}-aside-resume", c, "0+marvelous:10000000@10000000 0-marvelous:10000000@30000000 1+marvelous:10000000@40000000 1-bad:591958@60000000 | combo=3",
                (mode == "typing" ? Typing : Lanes, "A hold set aside is held again by a press judged no later than q + W.Miss."));

            c = make();
            c.Hold(0, Ms(500), Ms(3000));
            c.Tap(0, Ms(1100));
            c.Press(0, Ms(500));
            c.Pause(Ms(1000), () => c.Release(0, Ms(1000)));
            c.Press(0, Ms(1050));
            c.Release(0, Ms(3000));
            yield return Case($"{mode}-aside-first", c, "0+marvelous:10000000@5000000 1+miss:0@12245000 0-marvelous:10000000@30000000",
                (mode == "typing" ? Typing : Lanes, "A press that holds a hold set aside again does nothing else."));

            c = make();
            c.AudioOffsetMs = 30;
            c.Hold(0, Ms(1000), Ms(3000));
            c.Press(0, Ms(1030));
            c.Pause(Ms(1530), () => c.Release(0, Ms(1530)));
            c.Press(0, Ms(1530) + 1_245_000);
            c.Release(0, Ms(3030));
            yield return Case($"{mode}-pause-offset", c, "0+marvelous:10000000@10000000 0-marvelous:10000000@30000000",
                (mode == "typing" ? Typing : Lanes, "A pause is judged at its tick less the press offset."));

            c = make();
            c.AudioOffsetMs = 30;
            c.ReleaseOffsetMs = 20;
            c.Hold(0, Ms(1000), Ms(2000));
            c.Hold(1, Ms(3000), Ms(4000));
            c.Hold(2, Ms(5000), Ms(6000));
            c.Press(0, Ms(1030));
            c.Release(0, Ms(2050));
            c.Press(1, Ms(3030));
            c.Release(1, Ms(4050) + 2_047_500);
            c.Press(2, Ms(5030));
            c.Release(2, Ms(6050) + 2_047_501);
            yield return Case($"{mode}-offsets", c,
                "0+marvelous:10000000@10000000 0-marvelous:10000000@20000000 1+marvelous:10000000@30000000 1-bad:0@42047500 2+marvelous:10000000@50000000 2-miss:0@62047500",
                (mode == "typing" ? Typing : Lanes, "A press is judged less the audio offset, a release less the audio and release offsets."),
                (mode == "typing" ? Typing : Lanes, "The release window of a held hold passes on the release clock."));

            c = make();
            yield return Case($"{mode}-empty", c, "| accuracy=10000000 score=0 combo=0 grade=SS",
                (mode == "typing" ? Typing : Lanes, "With no result and no mine hit the accuracy is 10000000."));
        }

        private static IEnumerable<RuleCase> TypingOnly()
        {
            CaseBuilder Make() => CaseBuilder.RhythmTyper(12, 13, 14, 15);

            var c = Make();
            c.Note(0, Ms(1000));
            c.Note(1, Ms(1500), OrtmNoteKind.Catch);
            c.Note(2, Ms(2000), OrtmNoteKind.Typing);
            for (int i = 0; i < 3; i++)
            {
                c.Press(i, Ms(1000 + (500 * i)));
                c.Release(i, Ms(1030 + (500 * i)));
            }
            yield return Case("typing-kinds", c,
                "0+marvelous:10000000@10000000 1+marvelous:10000000@15000000 2+marvelous:10000000@20000000",
                (Typing, "Tap, catch and typing notes are judged as taps."));

            c = Make();
            c.Section(Ms(1000), Ms(3000), "a");
            c.Tap(0, Ms(2000));
            c.Char(Ms(2000), 'a');
            c.Press(0, Ms(2000));
            yield return Case("typing-tie", c, "0=marvelous:10000000@20000000 0+marvelous:10000000@20000000",
                (Typing, "Typing inputs and events are merged by raw tick, typing first on a tie."),
                (Typing, "A section typed in full is Marvelous at once."),
                (Typing, "A typing section is worth 10000000 when Marvelous."));

            c = Make();
            c.Tap(0, Ms(1000));
            c.Tap(1, Ms(1500));
            c.Press(1, Ms(1500));
            yield return Case("typing-overdue-first", c, "0+miss:0@11245000 1+marvelous:10000000@15000000",
                (Typing, "Before an item is processed, what is overdue at its judged tick is settled."));

            c = Make();
            c.Section(Ms(1000), Ms(2000), "ab");
            c.Section(Ms(3000), Ms(4000), "cd");
            c.Char(Ms(1500), 'a');
            c.Char(Ms(2000), 'b');
            c.Char(Ms(3500), 'c');
            c.Char(Ms(4000) - 1, 'd');
            yield return Case("typing-deadline", c, "0=bad:0@20000000 1=marvelous:10000000@39999999",
                (Typing, "A section whose deadline is at or before s is judged at its deadline."));

            c = Make();
            for (int i = 0; i < 4; i++) c.Section(Ms(1000 + (2000 * i)), Ms(2000 + (2000 * i)), "abcd");
            c.Char(Ms(1100), 'a');
            c.Char(Ms(1200), 'b');
            c.Char(Ms(1300), 'c');
            c.Char(Ms(3100), 'a');
            c.Char(Ms(3200), 'b');
            c.Char(Ms(5100), 'a');
            yield return Case("typing-grades", c, "0=good:5000000@20000000 1=bad:0@40000000 2=miss:0@60000000 3=miss:0@80000000 | accuracy=1250000",
                (Typing, "An unfinished section is Good from three quarters typed, else Bad from half, else a miss."),
                (Typing, "A section is worth 5000000 when Good and 0 when Bad."),
                (Typing, "A miss is worth 0."));

            c = Make();
            c.Section(Ms(1000), Ms(2000), "a\u00e9\tb");
            c.Section(Ms(3000), Ms(4000), "cd");
            c.Char(Ms(1100), 'a');
            c.Char(Ms(1200), 'b');
            c.Char(Ms(3100), 'c');
            c.Char(Ms(3200), '\t');
            c.Char(Ms(3300), 'd');
            yield return Case("typing-characters", c, "0=marvelous:10000000@12000000 1=marvelous:10000000@33000000",
                (Typing, "Every character outside printable ASCII is taken out of a section's text."),
                (Typing, "A typed control character does nothing."));

            c = Make();
            c.Section(Ms(1000), Ms(1500), "\u00e9");
            c.Section(Ms(2000), Ms(4000), "ab");
            c.Section(Ms(3000), Ms(3500), "\u00e9");
            c.Char(Ms(2500), 'a');
            c.Char(Ms(3600), 'b');
            yield return Case("typing-empty-section", c, "1=marvelous:10000000@36000000",
                (Typing, "A section whose prepared text is empty is dropped, and shortens no other."));

            c = Make();
            c.Section(Ms(1000), Ms(3000), "ab");
            c.Section(Ms(2000), Ms(3000), "b");
            c.Char(Ms(1500), 'a');
            c.Char(Ms(2000), 'b');
            yield return Case("typing-next-section", c, "0=bad:0@20000000 1=marvelous:10000000@20000000",
                (Typing, "A section ends at its end or at the next section's start, whichever comes first."));

            c = Make();
            c.Section(Ms(1000), Ms(3000), "ab");
            c.Section(Ms(2000), Ms(2000), "q");
            c.Char(Ms(1500), 'a');
            c.Char(Ms(2500), 'b');
            yield return Case("typing-empty-time", c, "0=bad:0@20000000",
                (Typing, "A section of no length is dropped but still shortens the one before it."));

            c = Make();
            c.Section(Ms(1000), Ms(3000), "x");
            c.Section(Ms(1000), Ms(3000), "y");
            c.Char(Ms(1500), 'y');
            yield return Case("typing-same-start", c, "1=marvelous:10000000@15000000",
                (Typing, "A section is kept only if its deadline is after its start; equal starts keep chart order."));

            c = Make();
            string[] texts = { "abc", "de", "gh", "ij", "kl" };
            for (int i = 0; i < texts.Length; i++) c.Section(Ms(1000 + (2000 * i)), Ms(2000 + (2000 * i)), texts[i]);
            foreach (var (at, typed) in new[] { (1100, 'x'), (1200, 'a'), (1300, 'b'), (1400, 'c'), (3100, 'd'), (3200, 'x'), (3300, 'e'), (5100, 'g'), (5200, 'x') })
                c.Char(Ms(at), typed);
            c.Backspace(Ms(5300));
            c.Char(Ms(5400), 'h');
            c.Char(Ms(7100), 'i');
            c.Backspace(Ms(7200));
            c.Char(Ms(7300), 'i');
            c.Char(Ms(7400), 'j');
            c.Char(Ms(9100), 'k');
            c.Backspace(Ms(9200));
            c.Char(Ms(9300), 'l');
            yield return Case("typing-editing", c, "0=marvelous:10000000@14000000 1=bad:0@40000000 2=marvelous:10000000@54000000 3=marvelous:10000000@74000000 4=miss:0@100000000",
                (Typing, "A wrong character with nothing typed is ignored."),
                (Typing, "A wrong character after progress blocks the section until it is removed."),
                (Typing, "Backspace removes a wrong character first, else the last typed one."));

            c = Make();
            c.Section(Ms(1000), Ms(2000), "a");
            c.Char(Ms(500), 'a');
            yield return Case("typing-char-outside", c, "0=miss:0@20000000",
                (Typing, "A character typed outside an active section changes no judgment."));

            c = Make();
            c.Section(Ms(1000), Ms(1500), "a");
            c.Tap(0, Ms(1300));
            c.Toggle(Ms(500));
            c.Char(Ms(1100), 'a');
            c.Press(0, Ms(1300));
            yield return Case("typing-free-closes", c, "0=marvelous:10000000@11000000 0+marvelous:10000000@13000000",
                (Typing, "Free typing closes when a kept section has started."));

            c = Make();
            c.Tap(0, Ms(1000));
            c.Tap(1, Ms(2000));
            c.Toggle(Ms(500));
            c.Press(0, Ms(1000));
            c.Toggle(Ms(1500));
            c.Press(1, Ms(2000));
            yield return Case("typing-free-press", c, "0+miss:0@11245000 1+marvelous:10000000@20000000",
                (Typing, "While free typing is open a press judges nothing."),
                (Typing, "A free-typing toggle closes free typing when it is open."));

            c = Make();
            c.Section(Ms(1000), Ms(3000), "a");
            c.Tap(0, Ms(1700));
            c.Section(Ms(3000), Ms(4000), "b");
            c.Tap(1, Ms(3700));
            c.Section(Ms(5000), Ms(6000), "cd");
            c.Tap(2, Ms(6600));
            c.Char(Ms(1100), 'a');
            c.Toggle(Ms(1600) - 1);
            c.Press(0, Ms(1700));
            c.Char(Ms(3100), 'b');
            c.Toggle(Ms(3600));
            c.Press(1, Ms(3700));
            c.Toggle(Ms(6500) - 1);
            c.Press(2, Ms(6600));
            yield return Case("typing-quiet", c, "0=marvelous:10000000@11000000 0+marvelous:10000000@17000000 1=marvelous:10000000@31000000 1+miss:0@38245000 2=miss:0@60000000 2+marvelous:10000000@66000000",
                (Typing, "Free typing opens only from the quiet window after every started section was judged."));

            c = Make();
            c.RatePermille = 1500;
            c.Section(Ms(1000), Ms(3000), "a");
            c.Tap(0, Ms(2000));
            c.Section(Ms(3000), Ms(4000), "b");
            c.Tap(1, Ms(4000));
            c.Char(Ms(1100), 'a');
            c.Toggle(Ms(1850) - 1);
            c.Press(0, Ms(2000));
            c.Char(Ms(3100), 'b');
            c.Toggle(Ms(3850));
            c.Press(1, Ms(4000));
            yield return Case("typing-quiet-speed", c, "0=marvelous:10000000@11000000 0+marvelous:10000000@20000000 1=marvelous:10000000@31000000 1+miss:0@41867500",
                (Typing, "The quiet window is 500 x ratePermille x 10 ticks."));

            c = Make();
            c.Section(Ms(1000), Ms(2000), "a");
            c.Tap(0, Ms(2500));
            c.Toggle(Ms(1500));
            c.Press(0, Ms(2500));
            yield return Case("typing-toggle-inside", c, "0=miss:0@20000000 0+marvelous:10000000@25000000",
                (Typing, "Free typing does not open while a started section is not yet judged."));

            c = Make();
            c.Section(Ms(1000), Ms(2000), "abc");
            c.Tap(0, Ms(1500));
            c.Press(0, Ms(1500));
            yield return Case("typing-section-press", c, "0+miss:0@16245000 0=miss:0@20000000",
                (Typing, "While a typing section is active a press judges nothing."));

            c = Make();
            c.Hold(0, Ms(500), Ms(2500));
            c.Section(Ms(1000), Ms(2000), "a");
            c.Press(0, Ms(500));
            c.Pause(Ms(1050), () => c.Release(0, Ms(1050)));
            c.Press(0, Ms(1150));
            c.Release(0, Ms(2500));
            yield return Case("typing-section-resume", c, "0+marvelous:10000000@5000000 0=miss:0@20000000 0-marvelous:10000000@25000000",
                (Typing, "A hold set aside is held again even while a typing section is active."));

            c = Make();
            c.Hold(0, Ms(1000), Ms(3000));
            c.Press(0, Ms(1000));
            c.Pause(Ms(1500), () => c.Release(0, Ms(1500)));
            c.Toggle(Ms(1510));
            c.Press(0, Ms(1520));
            yield return Case("typing-free-resume", c, "0+marvelous:10000000@10000000 0-miss:0@32047500",
                (Typing, "While free typing is open no hold set aside is held again."));

            c = Make();
            c.Hold(0, Ms(1000), Ms(3000));
            c.Press(0, Ms(1000));
            c.Pause(Ms(1500), () =>
            {
                c.Release(0, Ms(1500));
                c.Press(0, Ms(1500));
            });
            c.Release(0, Ms(3000));
            yield return Case("typing-pause-press", c, "0+marvelous:10000000@10000000 0-marvelous:10000000@30000000",
                (Typing, "A press in a pause's slice is a press like any other."));

            // Sections, notes, holds set aside and held holds that all end at one tick.
            long end = Ms(5000);
            c = Make();
            c.Hold(2, Ms(3000), Ms(4900));
            c.Hold(3, Ms(3000), end - 2_047_500);
            c.Section(Ms(4000), end, "a");
            c.Tap(1, end - 1_245_000);
            c.Press(2, Ms(3000));
            c.Press(3, Ms(3000));
            c.Pause(end - 1_245_000, () => c.Release(2, end - 1_245_000));
            c.Press(0, Ms(7000));
            yield return Case("typing-equal-deadline", c, "0+marvelous:10000000@30000000 1+marvelous:10000000@30000000 0=miss:0@50000000 2+miss:0@50000000 0-marvelous:9897379@48755000 1-miss:0@50000000",
                (Typing, "Of equal expiry ticks the order is: typing section, note, hold set aside, release."));

            c = Make();
            c.Hold(0, Ms(1000), Ms(2000));
            c.Press(0, Ms(1000));
            c.Pause(Ms(5000), () => c.Release(0, Ms(1500)));
            yield return Case("typing-aside-late", c, "0+marvelous:10000000@10000000 0-miss:0@50000000",
                (Typing, "A release judged beyond R.Miss is a miss."));

            c = Make();
            for (int i = 0; i < 25; i++) c.Tap(0, Ms(1000 + (500 * i)));
            for (int i = 25; i < 29; i++) c.Tap(0, Ms(1000 + (500 * i)));
            c.Tap(0, Ms(15500));
            c.Tap(0, Ms(16000));
            long[] errors = { 200_000, 500_000, 900_000, 1_100_000 };
            for (int i = 0; i < 29; i++)
            {
                long at = Ms(1000 + (500 * i)) + (i < 25 ? 0 : errors[i - 25]);
                c.Press(0, at);
                c.Release(0, at + 10_000);
            }
            c.Press(0, Ms(16000));
            yield return Case("typing-totals", c,
                string.Join(" ", Enumerable.Range(0, 25).Select(i => $"{i}+marvelous:10000000@{Ms(1000 + (500 * i))}"))
                    + " 25+perfect:9806098@135200000 26+great:7604292@140500000 27+good:1404900@145900000 28+bad:211916@151100000"
                    + " 29+miss:0@156245000 30+marvelous:10000000@160000000 | score=14610 combo=29",
                (Typing, "Combo and score are those of step 6: base + floor(base x (combo - 1) / 20), and a miss ends the combo."),
                (Typing, "The accuracy is the sum of what the results are worth divided by their number, rounded down."));
        }

        private static IEnumerable<RuleCase> ManiaOnly()
        {
            CaseBuilder Make() => CaseBuilder.Mania(4);

            var c = Make();
            c.Mine(0, Ms(1000));
            c.Tap(1, Ms(2000));
            c.Mods.Add("no-mines");
            c.Press(0, Ms(1000));
            c.Press(1, Ms(2000));
            yield return Case("mania-no-mines", c, "1+marvelous:10000000@20000000",
                (Lanes, "no-mines drops every mine."));

            c = Make();
            c.Hold(0, Ms(1000), Ms(2000));
            c.Mods.Add("no-ln");
            c.Press(0, Ms(1000));
            c.Release(0, Ms(1010));
            yield return Case("mania-no-ln", c, "0+marvelous:10000000@10000000",
                (Lanes, "no-ln turns every hold into a tap at its start."));

            c = Make();
            c.Mods.Add("mirror");
            c.Tap(3, Ms(1000));
            c.Tap(0, Ms(1000));
            yield return Case("mania-judging-order-mirror", c, "1+miss:0@11245000 0+miss:0@11245000",
                (Order, "A note keeps the place it had before the chart mods."));

            // Where the notes of each lane end up, by the document: the press of lane i's note goes to the lane at place i.
            foreach (var (id, mods, lanes, rule) in new[]
            {
                ("mania-mirror", new[] { "MiRRoR" }, new[] { 3, 2, 1, 0 }, "mirror turns the lanes round, and the ids are read ignoring case."),
                ("mania-mod-spaces", new[] { " mirror " }, new[] { 3, 2, 1, 0 }, "White space around an id is ignored."),
                ("mania-random-bad", new[] { "random=x", "random=2147483648" }, new[] { 0, 1, 2, 3 }, "An id with anything but a signed 32-bit number in digits after `random=` is no chart mod."),
                ("mania-random-signed", new[] { "random= +42" }, new[] { 1, 2, 0, 3 }, "A sign and white space around the digits of a seed are allowed."),
                ("mania-random", new[] { "random=42" }, new[] { 1, 2, 0, 3 }, "`random=<seed>` shuffles the lanes with SplitMix64."),
                ("mania-random-negative", new[] { "random=-1" }, new[] { 1, 0, 2, 3 }, "The seed is read as an unsigned 32-bit number."),
                ("mania-random-bare", new[] { "random" }, new[] { 2, 3, 1, 0 }, "random alone, with no `random=<seed>`, is seed 0."),
                ("mania-random-last", new[] { "random=3", "random=42" }, new[] { 1, 2, 0, 3 }, "Of several seeds the last counts."),
                ("mania-random-after", new[] { "random=42", "random" }, new[] { 1, 2, 0, 3 }, "random alone does not replace a seed."),
                ("mania-random-mirror", new[] { "random=42", "mirror" }, new[] { 2, 1, 3, 0 }, "mirror is applied first and the shuffle after it, in whatever order the ids stand.")
            })
            {
                c = Make();
                c.Mods.AddRange(mods);
                for (int lane = 0; lane < 4; lane++) c.Tap(lane, Ms(1000 * (lane + 1)));
                for (int lane = 0; lane < 4; lane++)
                {
                    c.Press(lanes[lane], Ms(1000 * (lane + 1)));
                    c.Release(lanes[lane], Ms((1000 * (lane + 1)) + 30));
                }
                yield return Case(id, c,
                    "0+marvelous:10000000@10000000 1+marvelous:10000000@20000000 2+marvelous:10000000@30000000 3+marvelous:10000000@40000000",
                    (Lanes, rule));
            }

            c = CaseBuilder.Mania(8, scratchMask: 1);
            c.Mods.Add("mirror");
            c.Tap(0, Ms(1000));
            c.Tap(1, Ms(2000));
            c.Press(0, Ms(1000));
            c.Press(7, Ms(2000));
            yield return Case("mania-scratch", c, "0+marvelous:10000000@10000000 1+marvelous:10000000@20000000",
                (Lanes, "Scratch lanes never move."));

            c = Make();
            c.Note(0, Ms(1000), OrtmNoteKind.Catch);
            c.Note(1, Ms(1500), OrtmNoteKind.Typing);
            c.Press(0, Ms(1000));
            c.Press(1, Ms(1500));
            yield return Case("mania-kinds", c, "0+marvelous:10000000@10000000 1+marvelous:10000000@15000000",
                (Lanes, "Kinds 0, 2 and 3 are taps."));

            c = CaseBuilder.Mania(7);
            c.ReplayKeyCount = 4;
            c.Tap(5, Ms(1000));
            c.Tap(0, Ms(2000));
            c.Press(0, Ms(2000));
            yield return Case("mania-outside-lanes", c, "1+marvelous:10000000@20000000 | score=1000000",
                (Lanes, "A note on a column outside keyCount is left out."));

            c = Make();
            c.Mine(0, Ms(1000));
            c.Mine(1, Ms(2000));
            c.Press(0, Ms(1000) + 900_000);
            c.Press(1, Ms(2000) + 900_001);
            yield return Case("mania-mine-window", c, "0*@10900000 | mines=1 accuracy=0 score=0 grade=D",
                (Lanes, "A mine is hit by a press within 90 ms."),
                (Lanes, "With no result and a mine hit the accuracy is 0."),
                (Lanes, "The score is 0 when the chart holds no result."),
                (Lanes, "A mine is no result."));

            c = Make();
            c.RatePermille = 1500;
            c.Mine(0, Ms(1000));
            c.Mine(1, Ms(2000));
            c.Press(0, Ms(1000) - 1_350_000);
            c.Press(1, Ms(2000) - 1_350_001);
            yield return Case("mania-mine-speed", c, "0*@8650000 | mines=1",
                (Lanes, "The 90 ms of a mine are scaled by the speed."));

            c = Make();
            c.Mine(0, Ms(1000));
            c.Mine(0, Ms(1050));
            c.Press(0, Ms(1040));
            c.Release(0, Ms(1042));
            c.Press(0, Ms(1045));
            yield return Case("mania-mine-earliest", c, "0*@10400000 1*@10450000 | mines=2",
                (Lanes, "With no note to take, the earliest mine within reach is hit."),
                (Lanes, "A mine already hit is not hit again."));

            c = Make();
            c.Mine(0, Ms(1000));
            c.Tap(0, Ms(1080));
            c.Press(0, Ms(990));
            c.Release(0, Ms(995));
            c.Press(0, Ms(1080));
            yield return Case("mania-mine-before-note", c, "0*@9900000 1+marvelous:10000000@10800000 | mines=1",
                (Lanes, "A mine not before the press and before the note is taken instead of the note."));

            c = Make();
            c.Mine(0, Ms(1000));
            c.Tap(0, Ms(1080));
            c.Press(0, Ms(1040));
            yield return Case("mania-mine-passed", c, "1+great:8756756@10400000 | mines=0",
                (Lanes, "A mine before the press takes no press from a note."),
                (NoteChoice, "Mines are not candidates."));

            c = Make();
            c.Mine(0, Ms(1000));
            c.Tap(0, Ms(1000));
            c.Tap(1, Ms(2000));
            c.Mine(1, Ms(2050));
            c.Press(0, Ms(1000));
            c.Press(1, Ms(2010));
            yield return Case("mania-mine-behind-note", c, "1+marvelous:10000000@10000000 2+marvelous:9950713@20100000 | mines=0",
                (Lanes, "A mine that does not lie before the note takes no press from it."));

            c = Make();
            for (int i = 0; i < 5; i++) c.Tap(0, Ms(i == 0 ? 1000 : 1500 + (500 * i)));
            c.Mine(0, Ms(1500));
            foreach (int at in new[] { 1000, 1500, 2000, 2500, 3000, 3500 })
            {
                c.Press(0, Ms(at));
                c.Release(0, Ms(at + 30));
            }
            yield return Case("mania-mine-totals", c,
                "0+marvelous:10000000@10000000 1*@15000000 2+marvelous:10000000@20000000 3+marvelous:10000000@25000000 4+marvelous:10000000@30000000 5+marvelous:10000000@35000000 | combo=4 mines=1 accuracy=3000000 score=900000 grade=D",
                (Lanes, "A mine hit sets the combo to 0."),
                (Lanes, "Each mine hit takes 35000000 from the sum the accuracy comes from."),
                (Lanes, "Each mine hit takes 10000000 from the sum the score comes from."));

            c = Make();
            c.Tap(0, Ms(1000));
            c.Mine(1, Ms(2000));
            c.Press(0, Ms(1000));
            yield return Case("mania-mine-unpressed", c, "0+marvelous:10000000@10000000 | mines=0 accuracy=10000000 score=1000000 grade=SS",
                (Lanes, "A mine not pressed counts for nothing."));

            c = Make();
            c.Tap(0, Ms(1000));
            c.Mine(1, Ms(2000));
            c.Mine(2, Ms(2000));
            c.Mine(3, Ms(2000));
            c.Press(0, Ms(1000));
            c.Press(1, Ms(2000));
            c.Press(2, Ms(2000));
            c.Press(3, Ms(2000));
            yield return Case("mania-below-zero", c, "0+marvelous:10000000@10000000 1*@20000000 2*@20000000 3*@20000000 | accuracy=0 score=0",
                (Lanes, "The sums of the accuracy and of the score do not go below 0."));

            c = Make();
            long[] errors = { 0, 200_000, 500_000, 900_000, 1_100_000 };
            for (int i = 0; i < 6; i++) c.Tap(0, Ms(1000 * (i + 1)));
            for (int i = 0; i < errors.Length; i++)
            {
                c.Press(0, Ms(1000 * (i + 1)) + errors[i]);
                c.Release(0, Ms(1000 * (i + 1)) + errors[i] + 10_000);
            }
            yield return Case("mania-totals", c,
                "0+marvelous:10000000@10000000 1+perfect:9806098@20200000 2+great:7604292@30500000 3+good:1404900@40900000 4+bad:211916@51100000 5+miss:0@61245000 | accuracy=4837867 score=500227 combo=5",
                (Lanes, "A miss sets the combo to 0 and any other result adds 1."),
                (Lanes, "The accuracy is the sum of what the results are worth divided by their number, rounded down."),
                (Lanes, "The score is half the judgments' shares and half their worth, rounded to a millionth of the whole."));

            c = Make();
            c.Hold(0, Ms(1000), Ms(3000));
            c.Mine(0, Ms(1500));
            c.Press(0, Ms(1000));
            c.Release(0, Ms(1100));
            c.Press(0, Ms(1500));
            c.Release(0, Ms(1510));
            c.Press(0, Ms(1700));
            c.Release(0, Ms(3000));
            yield return Case("mania-mine-hold", c, "0+marvelous:10000000@10000000 1*@15000000 0-bad:591958@30000000",
                (Lanes, "A press takes a mine before it takes a dropped hold up."),
                (TakingUp, "Mines are left out when the next note of a hold is looked for."));

            c = Make();
            c.Hold(0, Ms(1000), Ms(3000));
            c.Press(0, Ms(1000));
            c.Pause(Ms(1500), () =>
            {
                c.Release(0, Ms(1500));
                c.Press(0, Ms(1500));
            });
            c.Release(0, Ms(3000));
            yield return Case("mania-pause-press", c, "0+marvelous:10000000@10000000 0-miss:0@32047500",
                (Lanes, "A press in a pause's slice only marks the key down."));

            c = Make();
            c.Tap(1, Ms(1400));
            c.Hold(0, Ms(1000), Ms(1700));
            c.Press(0, Ms(1000));
            c.Pause(Ms(1600), () => c.Release(0, Ms(2500)));
            yield return Case("mania-pause-clock", c, "0+marvelous:10000000@10000000 1+miss:0@15245000 0-great:5898214@16000000",
                (Lanes, "What is overdue at a pause's tick is settled before its first event."),
                (Lanes, "The events of a pause happen at the pause's tick, whatever their own stored ticks say."));

            // Notes, held holds and holds set aside that all end at one tick.
            long end = Ms(5000);
            c = Make();
            c.Hold(2, Ms(3000), Ms(4900));
            c.Hold(3, Ms(3000), end - 2_047_500);
            c.Tap(1, end - 1_245_000);
            c.Press(2, Ms(3000));
            c.Press(3, Ms(3000));
            c.Pause(end - 1_245_000, () => c.Release(2, end - 1_245_000));
            c.Press(0, Ms(7000));
            yield return Case("mania-equal-deadline", c, "0+marvelous:10000000@30000000 1+marvelous:10000000@30000000 2+miss:0@50000000 1-miss:0@50000000 0-marvelous:9897379@48755000",
                (Lanes, "Of equal deadlines the order is: the note not yet pressed, the holds, the holds set aside."));
        }

        // Rolls stand only in Mania charts. One press keeps a roll alive for 500 ms at normal speed, and a note takes a press
        // from it from 135 ms away.
        private static IEnumerable<RuleCase> ManiaRolls()
        {
            CaseBuilder Make() => CaseBuilder.Mania(4);

            // A press and its release, the key let go 10 ms later.
            void Tapped(CaseBuilder play, int column, long raw)
            {
                play.Press(column, raw);
                play.Release(column, raw + Ms(10));
            }

            var c = Make();
            c.Roll(0, Ms(1000), Ms(2000));
            Tapped(c, 0, Ms(1000));
            Tapped(c, 0, Ms(1400));
            Tapped(c, 0, Ms(1800));
            yield return Case("mania-roll-kept", c, "0+marvelous:10000000@10000000 0>marvelous:10000000@20000000 | combo=2 score=1000000",
                (Rolls, "Every later press of its lane at s makes the deadline max(deadline, s + L)."),
                (Rolls, "With deadline >= end the roll is kept, and is settled at the tick end once end < s."));

            c = Make();
            c.Roll(0, Ms(1000), Ms(2000));
            Tapped(c, 0, Ms(1000) + 1);
            Tapped(c, 0, Ms(1400));
            Tapped(c, 0, Ms(1800));
            yield return Case("mania-roll-worth", c, "0+marvelous:9999999@10000001 0>marvelous:9999999@20000000",
                (Rolls, "A kept roll's end has the judgment and the worth of its head."),
                (Rolls, "The head is judged by its press as a tap is."));

            c = Make();
            c.Roll(0, Ms(1000), Ms(3000));
            c.Tap(1, Ms(2600));
            Tapped(c, 0, Ms(1000));
            Tapped(c, 0, Ms(1200));
            Tapped(c, 0, Ms(2000));
            Tapped(c, 1, Ms(2600));
            yield return Case("mania-roll-dropped", c, "0+marvelous:10000000@10000000 0>miss:0@17000000 1+marvelous:10000000@26000000 | combo=1",
                (Rolls, "With deadline < end it is dropped, and is settled at the tick deadline once deadline < s."),
                (Rolls, "A dropped roll cannot be pressed up again."),
                (Rolls, "The combo ends at the drop, not at the end of the roll."));

            c = Make();
            c.Roll(0, Ms(1000), Ms(2000));
            c.Roll(1, Ms(3000), Ms(4000));
            Tapped(c, 0, Ms(1000));
            Tapped(c, 0, Ms(1500));
            Tapped(c, 1, Ms(3000));
            Tapped(c, 1, Ms(3500) + 1);
            yield return Case("mania-roll-deadline", c, "0+marvelous:10000000@10000000 0>marvelous:10000000@20000000 1+marvelous:10000000@30000000 1>miss:0@35000000",
                (Rolls, "A press judged at the deadline itself still counts."));

            c = Make();
            c.Roll(0, Ms(1000), Ms(1520));
            c.Roll(1, Ms(3000), Ms(3600));
            c.Roll(2, Ms(5000), Ms(5500));
            Tapped(c, 0, Ms(900));
            Tapped(c, 1, Ms(3100));
            Tapped(c, 2, Ms(4900));
            Tapped(c, 2, Ms(4920));
            yield return Case("mania-roll-start", c,
                "0+good:620183@9000000 0>miss:0@15000000 1+good:620183@31000000 1>good:620183@36000000 "
                    + "2+good:620183@49000000 2>good:620183@55000000",
                (Rolls, "A head hit at s makes the roll alive, with the deadline max(start, s) + L."),
                (Rolls, "A press before the roll's start does not shorten its life."));

            c = Make();
            c.Roll(0, Ms(1000), Ms(2000));
            c.Press(0, Ms(1000));
            c.Press(0, Ms(1200));
            c.Release(0, Ms(1900));
            yield return Case("mania-roll-held", c, "0+marvelous:10000000@10000000 0>miss:0@15000000",
                (Rolls, "A release does nothing to a roll, and neither does holding the key."),
                (Rolls, "A press while the key is down is ignored."));

            c = Make();
            c.Roll(0, Ms(1000), Ms(3000));
            c.Tap(0, Ms(4000));
            Tapped(c, 0, Ms(2000));
            Tapped(c, 0, Ms(4000));
            yield return Case("mania-roll-missed-head", c,
                "0+miss:0@11245000 0>miss:0@11245000 1+marvelous:10000000@40000000 | combo=1",
                (Rolls, "A head that is missed ends the roll in a miss at that moment, and the roll is never alive."));

            // At R1 the press windows are wider than the reach of a note, so the reach decides.
            c = Make();
            c.Level = 1;
            c.Roll(0, Ms(1000), Ms(2000));
            c.Tap(0, Ms(2000));
            c.Roll(1, Ms(3000), Ms(4000));
            c.Tap(1, Ms(4000));
            Tapped(c, 0, Ms(1000));
            Tapped(c, 0, Ms(1400));
            Tapped(c, 0, Ms(2000) - 1_350_000);
            Tapped(c, 1, Ms(3000));
            Tapped(c, 1, Ms(3400));
            Tapped(c, 1, Ms(4000) - 1_350_001);
            Tapped(c, 1, Ms(4000));
            yield return Case("mania-roll-reach", c,
                "0+marvelous:10000000@10000000 1+great:4718383@18650000 0>marvelous:10000000@20000000 "
                    + "2+marvelous:10000000@30000000 3+marvelous:10000000@40000000 2>marvelous:10000000@40000000",
                (Rolls, "While a roll of a lane is alive, a note of that lane is a candidate of a press only when s and note.start are at most G apart."),
                (Rolls, "A press with no candidate only keeps the roll alive: it is no result."),
                (Rolls, "A press that takes a note fills the roll up as well."));

            c = Make();
            c.Level = 1;
            c.RatePermille = 1500;
            c.Roll(0, Ms(1000), Ms(2000));
            c.Tap(0, Ms(2000));
            c.Roll(1, Ms(3000), Ms(4500));
            Tapped(c, 0, Ms(1000));
            Tapped(c, 0, Ms(1500));
            Tapped(c, 0, Ms(2000) - 2_025_000);
            Tapped(c, 1, Ms(3000));
            Tapped(c, 1, Ms(3750));
            yield return Case("mania-roll-speed", c,
                "0+marvelous:10000000@10000000 1+great:4718383@17975000 0>marvelous:10000000@20000000 "
                    + "2+marvelous:10000000@30000000 2>marvelous:10000000@45000000",
                (Rolls, "L = 5000 x ratePermille ticks and G = 1350 x ratePermille ticks: both are real time."));

            c = Make();
            c.Roll(0, Ms(1000), Ms(1900));
            c.Mine(0, Ms(1450));
            Tapped(c, 0, Ms(1000));
            Tapped(c, 0, Ms(1450));
            yield return Case("mania-roll-mine", c, "0+marvelous:10000000@10000000 1*@14500000 0>marvelous:10000000@19000000 | combo=1 mines=1",
                (Rolls, "A press fills a roll up whatever else it does, such as hitting a mine."));

            c = Make();
            c.Roll(1, Ms(3000), Ms(4000));
            Tapped(c, 1, Ms(3000));
            c.Pause(Ms(3200), () => c.Press(1, Ms(3200)));
            c.Release(1, Ms(3600));
            // The press in the pause would otherwise keep the roll alive past 3500 ms.
            yield return Case("mania-roll-pause", c, "0+marvelous:10000000@30000000 0>miss:0@35000000",
                (Rolls, "A press in a pause's slice only marks the key down."));

            // A tap whose miss falls between the roll's end on the press clock and on the release clock.
            c = Make();
            c.AudioOffsetMs = 30;
            c.ReleaseOffsetMs = 100;
            c.Roll(0, Ms(1000), Ms(2000));
            c.Tap(1, Ms(2050) - 1_245_000);
            c.Tap(2, Ms(5000));
            Tapped(c, 0, Ms(1030));
            Tapped(c, 0, Ms(1530));
            Tapped(c, 2, Ms(5030));
            yield return Case("mania-roll-offsets", c,
                "0+marvelous:10000000@10000000 0>marvelous:10000000@20000000 1+miss:0@20500000 2+marvelous:10000000@50000000 | combo=2",
                (Rolls, "The release offset plays no part, as nothing the player does judges a roll's end."));

            // Two rolls kept to one tick at which a note's window passes as well.
            c = Make();
            c.Roll(2, Ms(1000), Ms(2000));
            c.Roll(3, Ms(1000), Ms(2000));
            c.Tap(1, Ms(2000) - 1_245_000);
            c.Press(2, Ms(1000));
            c.Press(3, Ms(1000));
            c.Release(2, Ms(1010));
            c.Release(3, Ms(1010));
            c.Press(2, Ms(1500));
            c.Press(3, Ms(1500));
            yield return Case("mania-roll-order", c,
                "0+marvelous:10000000@10000000 1+marvelous:10000000@10000000 2+miss:0@20000000 "
                    + "0>marvelous:10000000@20000000 1>marvelous:10000000@20000000 | combo=2",
                (Rolls, "Of everything overdue on one raw tick, rolls are settled last, and among themselves in the judging order."));

            // A hold inside a roll of its lane, which the roll's presses leave alone.
            c = Make();
            c.Roll(0, Ms(1000), Ms(3000));
            c.Hold(0, Ms(1300), Ms(2500));
            foreach (long at in new long[] { 1000, 1440, 1900, 2350, 2600 }) Tapped(c, 0, Ms(at));
            yield return Case("mania-roll-dropped-hold", c,
                "0+marvelous:10000000@10000000 1+miss:0@14245000 1-miss:0@27047500 0>marvelous:10000000@30000000",
                (Rolls, "A press that only keeps a roll alive takes up no dropped hold."));

            c = Make();
            c.Hold(0, Ms(500), Ms(800));
            c.Roll(0, Ms(900), Ms(1300));
            Tapped(c, 0, Ms(900));
            yield return Case("mania-roll-passes", c,
                "0+miss:0@6245000 1+marvelous:10000000@9000000 0-miss:0@9000000 1>marvelous:10000000@13000000",
                (Rolls, "A roll's head is a hit like any other for a dropped hold that a later note passes."));

            c = Make();
            c.Roll(0, Ms(1000), Ms(2000));
            c.Hold(0, Ms(1200), Ms(1900));
            foreach (long at in new long[] { 1000, 1450, 1800 }) Tapped(c, 0, Ms(at));
            yield return Case("mania-roll-end-passes", c,
                "0+marvelous:10000000@10000000 1+miss:0@13245000 0>marvelous:10000000@20000000 1-miss:0@21047500",
                (Rolls, "A roll's end passes no dropped hold."));

            c = Make();
            c.Roll(0, Ms(1000), Ms(3000));
            c.Mods.Add("no-ln");
            Tapped(c, 0, Ms(1000));
            yield return Case("mania-roll-no-ln", c, "0+marvelous:10000000@10000000",
                (Lanes, "no-ln turns every hold and roll into a tap at its start."));
        }

        // Every window edge of every level, one tick before, on and after it, early and late, for presses and releases.
        private static IEnumerable<RuleCase> EveryWindowEdge()
        {
            foreach (string mode in new[] { "typing", "mania" })
            {
                for (int level = RhythmJudgeRules.MinLevel; level <= RhythmJudgeRules.MaxLevel; level++)
                {
                    var c = mode == "typing" ? CaseBuilder.RhythmTyper(12, 13, 14, 15) : CaseBuilder.Mania(4);
                    c.Level = level;
                    yield return Edges($"{mode}-edges-r{level:00}", mode == "typing" ? Typing : Lanes, c);
                }
            }
        }

        private static RuleCase Edges(string id, string heading, CaseBuilder c)
        {
            var press = RhythmJudgeRules.PressWindows(c.Level, c.RatePermille);
            var release = RhythmJudgeRules.ReleaseWindows(c.Level, c.RatePermille);
            long[] presses = { press.Marvelous, press.Perfect, press.Great, press.Good, press.Bad };
            long[] releases = { release.Marvelous, release.Perfect, release.Great, release.Good, release.Bad };
            string[] names = { "marvelous", "perfect", "great", "good", "bad" };
            string Tier(long error, long[] windows)
            {
                for (int tier = 0; tier < windows.Length; tier++)
                {
                    if (error <= windows[tier]) return names[tier];
                }
                return "miss";
            }

            var errors = new List<(int Edge, int Sign, long Past)>();
            foreach (int sign in new[] { -1, 1 })
            {
                for (int edge = 0; edge < 5; edge++)
                {
                    for (long past = -1; past <= 1; past++) errors.Add((edge, sign, past));
                }
            }

            var expect = new List<string>();
            long at = Ms(1000);
            int note = 0;
            foreach (var (edge, sign, past) in errors)
            {
                long error = presses[edge] + past;
                c.Tap(0, at);
                c.Press(0, at + (sign * error));
                c.Release(0, at + (sign * error) + 10_000);
                string tier = Tier(error, presses);
                expect.Add($"{note}+{tier}@{(tier == "miss" ? at + press.Miss : at + (sign * error))}");
                note++;
                at += Ms(800);
            }
            foreach (var (edge, sign, past) in errors)
            {
                long error = releases[edge] + past;
                c.Hold(1, at, at + Ms(600));
                c.Press(1, at);
                c.Release(1, at + Ms(600) + (sign * error));
                string tier = Tier(error, releases);
                expect.Add($"{note}+marvelous@{at}");
                expect.Add($"{note}-{tier}@{at + Ms(600) + (tier == "miss" ? release.Miss : sign * error)}");
                note++;
                at += Ms(1200);
            }

            return Case(id, c, string.Join(" ", expect), (heading, "Each window is inclusive, at every level."));
        }
    }
}
