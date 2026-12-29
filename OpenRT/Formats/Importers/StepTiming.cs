using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Beatmaps;

namespace OpenRT.Formats.Importers
{
    /// <summary>
    /// What a <c>.sm</c> or <c>.ssc</c> file says about the times of a song or of one of its charts. The rules are those of
    /// Etterna's loaders. Etterna plays whole rows only, 48 to a beat: it moves a tempo, a pause, a scroll change or a note
    /// that is written between two rows to the nearest one. So a note is on the beat of a stop however many digits the file
    /// gives it.
    /// </summary>
    internal sealed class StepTiming
    {
        public const int RowsPerBeat = 48;

        // The end of a warp that never ends: far behind every row a file can have.
        private const long Never = 1L << 60;

        // In a .sm file a faster tempo takes no time at all.
        private static readonly Int128 FastestTempo = 9_999_999 * ChartNumber.One;

        // Etterna takes two values for the same one when they are no further apart than a millionth: of a beat in a second for
        // tempos, of a second for pauses. The numbers here are trillionths.
        private readonly StepChanges
            tempos = new(lasts: true, 60_000_000),
            scrolls = new(lasts: true, 1_000_000),
            stops = new(lasts: false, 1_000_000),
            delays = new(lasts: false, 1_000_000),
            warps = new(lasts: false, 0),
            fakes = new(lasts: false, 0);

        // The tempos and stops of a .sm file as they are written. What they do depends on all of them.
        private readonly List<(ChartNumber Beat, ChartNumber Value)> writtenTempos = new(), writtenStops = new();
        private Int128 offset;
        private bool hasOtherChanges;
        private StepTimeline? timeline;

        /// <summary>What a chart of a <c>.ssc</c> file starts from: only the offset of its song.</summary>
        public StepTiming ForChart() => new() { offset = offset };

        public bool HasTempos => tempos.Any;

        /// <summary>
        /// The timing a chart of this song is played by. With one change of its own of any kind it takes nothing from the song.
        /// </summary>
        public StepTiming Of(StepTiming chart)
        {
            StepChanges[] ofChart = { chart.tempos, chart.scrolls, chart.stops, chart.delays, chart.warps, chart.fakes };
            if (!chart.hasOtherChanges && !ofChart.Any(changes => changes.Any)) return this;

            // Etterna adds the changes once more to the chart, in the order of their rows.
            var own = new StepTiming { offset = chart.offset };
            StepChanges[] ofOwn = { own.tempos, own.scrolls, own.stops, own.delays, own.warps, own.fakes };
            foreach (var (from, to) in ofChart.Zip(ofOwn))
                foreach (var (row, value) in from.ToArray()) to.Add(row, value);
            return own;
        }

        /// <summary>
        /// Takes a tag of a <c>.sm</c> file that says something about times. The tempos and the stops of a tag that comes again
        /// replace the earlier ones; its delays join them.
        /// </summary>
        public void ReadSm(string tag, string value)
        {
            switch (tag)
            {
                case "OFFSET": offset = StepText.Number(value).Exact; break;
                case "BPMS": Replace(writtenTempos); break;
                case "STOPS" or "FREEZES": Replace(writtenStops); break;
                case "DELAYS": ReadDelays(value); break;
            }

            void Replace(List<(ChartNumber, ChartNumber)> written)
            {
                written.Clear();
                written.AddRange(Pairs(value, BeatOrRow).Where(pair => pair.Value.Exact != 0));
            }
        }

        /// <summary>
        /// Takes a tag of a <c>.ssc</c> file that says something about times. The changes of a tag that comes again join the
        /// earlier ones.
        /// </summary>
        /// <param name="tag">The name of the tag.</param>
        /// <param name="value">Its value.</param>
        /// <param name="warpsStateTheirEnd">Whether a warp may state the beat of its end, as in old files, and not its length.</param>
        public void ReadSsc(string tag, string value, bool warpsStateTheirEnd)
        {
            switch (tag)
            {
                case "OFFSET": offset = StepText.Number(value).Exact; break;
                case "DELAYS": ReadDelays(value); break;
                case "BPMS":
                case "STOPS":
                    foreach (var (beat, number) in Pairs(value, StepText.Number))
                        if (beat.Exact >= 0 && number.Exact > 0) (tag == "BPMS" ? tempos : stops).Add(RowOf(beat.Exact), number);
                    break;
                case "WARPS":
                    foreach (var (beat, number) in Pairs(value, StepText.Number))
                    {
                        Int128 length = warpsStateTheirEnd && number.Exact > beat.Exact ? number.Exact - beat.Exact : number.Exact;
                        if (length > 0) warps.AddLength(RowOf(beat.Exact), RowOf(length));
                    }
                    break;
                case "FAKES":
                    foreach (var (beat, length) in Pairs(value, BeatOrRow))
                        if (length.Exact > 0) fakes.AddLength(RowOf(beat.Exact), RowOf(length.Exact));
                    break;
                case "SCROLLS":
                    foreach (string[] entry in StepText.Entries(value).Where(entry => entry.Length >= 2))
                        if (StepText.Number(entry[0]) is { Exact: var beat } && beat >= 0) scrolls.Add(RowOf(beat), StepText.Number(entry[1]));
                    break;
                // These change no time, but in Etterna a chart that has one has a timing of its own.
                case "TIMESIGNATURES":
                    hasOtherChanges |= StepText.Entries(value).Any(entry =>
                        entry.Length >= 3 && BeatOrRow(entry[0]).Exact >= 0 && StepText.StartsWithACount(entry[1]) && StepText.StartsWithACount(entry[2]));
                    break;
                case "SPEEDS":
                    hasOtherChanges |= StepText.Entries(value).Any(entry =>
                        entry.Length >= 3 && BeatOrRow(entry[0]).Exact >= 0 && StepText.Number(entry[2]).Exact >= 0);
                    break;
                case "LABELS": hasOtherChanges |= Pairs(value, StepText.Number).Any(label => label.Beat.Exact >= 0); break;
                case "TICKCOUNTS": hasOtherChanges |= StepText.Entries(value).Any(entry => entry.Length == 2); break;
                case "COMBOS": hasOtherChanges |= StepText.Entries(value).Any(entry => entry.Length >= 2); break;
            }
        }

        private void ReadDelays(string value)
        {
            foreach (var (beat, length) in Pairs(value, BeatOrRow))
                if (length.Exact > 0) delays.Add(RowOf(beat.Exact), length);
        }

        private static IEnumerable<(ChartNumber Beat, ChartNumber Value)> Pairs(string value, Func<string, ChartNumber> beat) =>
            StepText.Entries(value).Where(entry => entry.Length == 2).Select(entry => (beat(entry[0]), StepText.Number(entry[1])));

        // In some lists an r at either end of a number is meant to say that it counts rows. Etterna divides such a number by the
        // rows of a beat, but its loaders hand over -1 of them.
        private static ChartNumber BeatOrRow(string text)
        {
            string number = text.Trim('r').Trim('R');
            ChartNumber read = StepText.Number(number);
            return number.Length == text.Length ? read : new(-read.Exact, -read.Value);
        }

        /// <summary>The nearest row to a beat, halves away from the first beat.</summary>
        private static long RowOf(Int128 beat) => beat < 0
            ? -RowOf(-beat)
            : (long)Int128.Min(Never, ChartNumber.HalfUp(2 * RowsPerBeat * beat, ChartNumber.One));

        public static BeatPlace PlaceOf(long row) => BeatPlace.InMeasure(0, ChartNumber.One, row, RowsPerBeat);

        /// <summary>The times of the charts that are played by this. They share one, as a file can hold very many charts.</summary>
        public StepTimeline Timeline => timeline ??= Build();

        private StepTimeline Build()
        {
            // Beat 0 is at minus the offset.
            Int128 start = -offset;
            if (writtenTempos.Count + writtenStops.Count > 0) PlaceTemposAndStopsOfSm(ref start);
            if (!HasTempos) tempos.Add(0, ChartNumber.Whole(60));
            // The first tempo also runs before its beat.
            StepChange[] tempoRows = tempos.ToArray(), delayRows = delays.ToArray(), stopRows = stops.ToArray(), warpRows = warps.ToArray();
            tempoRows[0] = tempoRows[0] with { Row = 0 };

            var changes = tempoRows.Select(tempo => new BeatChange(PlaceOf(tempo.Row), BeatChangeKind.Tempo, tempo.Value))
                .Concat(delayRows.Select(delay => new BeatChange(PlaceOf(delay.Row), BeatChangeKind.Delay, Length: delay.Value.Exact)))
                .Concat(stopRows.Select(stop => new BeatChange(PlaceOf(stop.Row), BeatChangeKind.Stop, Length: stop.Value.Exact)))
                .ToList();
            // A warp of no rows takes nothing away, it only hides an earlier one from the notes behind it. But every warp that
            // starts before the first beat ends there at the earliest.
            foreach (var (row, (length, _)) in warpRows.Where(warp => warp.Value.Exact > 0 || warp.Row < 0))
            {
                changes.Add(new BeatChange(PlaceOf(row), BeatChangeKind.Warp));
                if (length < Never) changes.Add(new BeatChange(PlaceOf(Math.Max(0, row + (long)length)), BeatChangeKind.WarpEnd));
            }
            var clock = new BeatClock(start, changes.OrderBy(change => change.Beat).ThenBy(change => change.Kind).ToList());

            return new StepTimeline(
                clock,
                scrolls.ToArray().Select(scroll => (PlaceOf(scroll.Row), scroll.Value.Value)).ToList(),
                warpRows,
                fakes.ToArray(),
                stopRows.Concat(delayRows).Select(pause => pause.Row).ToHashSet());
        }

        // A tempo or a stop below 0 takes time back, and a tempo above the fastest takes none. From there on Etterna leaves out
        // the beats until the time that is missing is made up for: a warp. ProcessBPMsAndStops in NotesLoaderSM.cpp does it.
        private void PlaceTemposAndStopsOfSm(ref Int128 start)
        {
            static bool TakesNoTime(ChartNumber tempo) => tempo.Exact < 0 || tempo.Exact > FastestTempo;

            // A stop before the first beat only moves the song.
            foreach (var (beat, length) in writtenStops)
                if (beat.Exact < 0) start += length.Exact;

            var byBeat = writtenTempos.OrderBy(tempo => tempo.Beat.Exact).ToList();
            int early = byBeat.Count(tempo => tempo.Beat.Exact <= 0);
            // Where no tempo stands on the first beat or before it, Etterna passes over the first one and starts with the second.
            if (early == 0 && byBeat.Count > 1) byBeat.RemoveAt(0);
            if (byBeat.Count == 0) byBeat.Add((default, ChartNumber.Whole(60)));
            ChartNumber running = byBeat[Math.Max(0, early - 1)].Value;
            if (!TakesNoTime(running)) tempos.Add(0, running);

            // Where a warp has started, the tempo before it, and the time that was missing on the last change of tempo in it.
            Int128? warp = null;
            ChartNumber before = default;
            Int128 last = 0, missing = 0;
            void StartWarp(Int128 beat, Int128 time) => (warp, last, missing) = (beat, beat, time);
            void EndWarp(long rows)
            {
                long row = RowOf(warp!.Value);
                warps.AddLength(row, rows);
                // A tempo that changed in the warp counts from its start.
                if (!TakesNoTime(running) && running.Exact != before.Exact) tempos.Add(row, running);
                warp = null;
            }

            // The rows from the start of the warp to where the running tempo has made up for what is missing, rounded once.
            long RowsToMakeUp()
            {
                (Int128 minutes, Int128 rest) = Int128.DivRem(missing, BeatClock.PicosecondsPerMinute);
                (Int128 rows, Int128 left) = Int128.DivRem((last - warp!.Value + minutes * running.Exact) * RowsPerBeat, ChartNumber.One);
                Int128 parts = left * BeatClock.PicosecondsPerMinute + rest * running.Exact * RowsPerBeat;
                return (long)Int128.Min(Never, rows + ChartNumber.HalfUp(2 * parts, ChartNumber.One * BeatClock.PicosecondsPerMinute));
            }

            var changes = byBeat.Skip(early).Select(tempo => (tempo.Beat, tempo.Value, IsTempo: true))
                .Concat(writtenStops.Where(stop => stop.Beat.Exact >= 0).Select(stop => (stop.Beat, stop.Value, IsTempo: false)))
                .OrderBy(change => change.Beat.Exact);
            foreach (var ((beat, _), value, isTempo) in changes)
            {
                Int128 left = missing;
                if (warp != null && running.Exact <= FastestTempo)
                {
                    Int128 twice = 2 * (beat - last) * BeatClock.PicosecondsPerMinute;
                    left -= running.Exact > 0 ? ChartNumber.HalfUp(twice, running.Exact) : ChartNumber.HalfUp(-twice, -running.Exact);
                    if (left < 0) EndWarp(RowsToMakeUp());
                }

                if (isTempo)
                {
                    if (warp != null) (last, missing) = (beat, Int128.Min(ChartNumber.Largest, left));
                    else if (TakesNoTime(value))
                    {
                        before = running;
                        StartWarp(beat, 0);
                    }
                    else tempos.Add(RowOf(beat), value);
                    running = value;
                }
                else if (warp == null)
                {
                    if (value.Exact > 0) stops.Add(RowOf(beat), value);
                    else
                    {
                        before = running;
                        StartWarp(beat, -value.Exact);
                    }
                }
                else if (value.Exact > left)
                {
                    // The stop makes up for all of it, and what is left of it is a stop. The warp goes on in a tempo that takes
                    // no time.
                    EndWarp(RowOf(beat - warp.Value));
                    stops.Add(RowOf(beat), new ChartNumber(value.Exact - left, default));
                    if (TakesNoTime(running)) StartWarp(beat, 0);
                }
                else
                {
                    missing = Int128.Min(ChartNumber.Largest, missing - value.Exact);
                }
            }
            if (warp != null) EndWarp(TakesNoTime(running) ? Never : RowsToMakeUp());
        }
    }

    /// <summary>What a step chart changes on a row: a tempo, the length of a pause, or the rows a stretch is long.</summary>
    internal sealed record StepChange(long Row, ChartNumber Value);

    /// <summary>
    /// The changes of one kind by row. Each is added as Etterna does it (<c>TimingData::AddSegment</c>), and what is there
    /// already decides what becomes of it, so their order in the file matters.
    /// </summary>
    /// <param name="lasts">
    /// Whether a value runs on to the next change, as a tempo does, and does not belong to its row alone, as a pause does.
    /// </param>
    /// <param name="same">How far apart two values are at most that count as one, in trillionths.</param>
    internal sealed class StepChanges(bool lasts, long same)
    {
        private static readonly Comparer<StepChange> ByRow = Comparer<StepChange>.Create((a, b) => a.Row.CompareTo(b.Row));

        private readonly SortedSet<StepChange> rows = new(ByRow);

        public bool Any => rows.Count > 0;

        public StepChange[] ToArray() => rows.ToArray();

        /// <summary>Adds a change with a length in rows.</summary>
        public void AddLength(long row, long length) => Add(row, new ChartNumber(length, length));

        public void Add(long row, ChartNumber value)
        {
            StepChange change = new(row, value);
            if (!Any)
            {
                rows.Add(change);
                return;
            }

            StepChange? LastFrom(long last) => rows.GetViewBetween(new(long.MinValue, default), new(last, default)).Max;
            bool Repeats(StepChange other) => Int128.Abs(other.Value.Exact - value.Exact) <= same;

            // In front of all others, the first of them is the one to compare with.
            StepChange near = LastFrom(row) ?? rows.Min!;
            bool replaces = near.Row == row;
            if (lasts)
            {
                // A value that runs already is not added, and one that the next change brings is that change, only earlier.
                StepChange before = replaces ? LastFrom(row - 1) ?? near : near;
                StepChange? next = rows.GetViewBetween(new(near.Row + 1, default), new(long.MaxValue, default)).Min;
                bool runs = Repeats(before), comes = next != null && Repeats(next);
                if (runs || comes)
                {
                    if (comes) rows.Remove(next!);
                    if (replaces && (before != near || !runs)) rows.Remove(near);
                    if (!runs) rows.Add(next! with { Row = row });
                    return;
                }
            }
            else if (value.Exact == 0)
            {
                // Only the very first change may be one of nothing. A later one takes away what is on its row.
                if (replaces) rows.Remove(near);
                return;
            }

            if (replaces && Repeats(near)) return;
            if (replaces) rows.Remove(near);
            rows.Add(change);
        }
    }

    /// <summary>When each row of a step chart is played, which rows are judged, and what to draw between the notes.</summary>
    internal sealed class StepTimeline
    {
        private readonly BeatClock clock;
        private readonly StepChange[] warps, fakes;
        private readonly HashSet<long> pauses;

        /// <param name="clock">The times of the chart.</param>
        /// <param name="scrolls">The changes of the scroll speed by beat.</param>
        /// <param name="warps">The warps by row, each with its length in rows.</param>
        /// <param name="fakes">The stretches without judged notes by row, each with its length in rows.</param>
        /// <param name="pauses">The rows with a stop or a delay.</param>
        public StepTimeline(
            BeatClock clock,
            IReadOnlyList<(BeatPlace Beat, double Multiplier)> scrolls,
            StepChange[] warps,
            StepChange[] fakes,
            HashSet<long> pauses)
        {
            this.clock = clock;
            this.warps = warps;
            this.fakes = fakes;
            this.pauses = pauses;

            int next = 0;
            double speed = 1.0;
            void ScrollTo(BeatPlace? beat)
            {
                for (; next < scrolls.Count && (beat is not BeatPlace end || scrolls[next].Beat.CompareTo(end) <= 0); next++)
                {
                    speed = scrolls[next].Multiplier;
                    ScrollVelocities.Add(new OrtmScrollVelocity(clock.TicksAt(scrolls[next].Beat), speed));
                }
            }

            foreach (BeatStep step in clock.Steps)
            {
                ScrollTo(step.Beat);
                double beats = step.Beat.Beats, beatLength = 60000.0 / step.Bpm;
                switch (step.Kind)
                {
                    // Of several tempos at one time, as a warp has them, only the last one is ever seen.
                    case BeatChangeKind.Tempo:
                        if (TimingPoints.Count > 0 && TimingPoints[^1].TimeTicks == step.EndTicks) TimingPoints.RemoveAt(TimingPoints.Count - 1);
                        TimingPoints.Add(new OrtmTimingPoint { TimeTicks = step.EndTicks, Bpm = step.Bpm, MeterNumerator = 4, MeterDenominator = 4 });
                        break;
                    // The notes stand still during a pause.
                    case BeatChangeKind.Delay or BeatChangeKind.Stop when step.EndTicks > step.StartTicks:
                        ScrollVelocities.Add(new OrtmScrollVelocity(step.StartTicks, 0.0));
                        ScrollVelocities.Add(new OrtmScrollVelocity(step.EndTicks, speed));
                        break;
                }
                // No time leads from the start of a warp to a stop in it, so the beat of the stop is stated too.
                if (step.Warped && step.Kind == BeatChangeKind.Stop) BeatAnchors.Add(new BeatAnchor(step.StartTicks, beats, beatLength));
                if (step.Kind != BeatChangeKind.Warp) BeatAnchors.Add(new BeatAnchor(step.EndTicks, beats, beatLength));
            }
            ScrollTo(null);

            // Stable, so that of two at one time the later beat stands last.
            ScrollVelocities = ScrollVelocities.OrderBy(change => change.TimeTicks).ToList();
            BeatAnchors = BeatAnchors.OrderBy(anchor => anchor.TimeTicks).ThenBy(anchor => anchor.Beat).ToList();
        }

        public List<OrtmTimingPoint> TimingPoints { get; } = new();

        public List<OrtmScrollVelocity> ScrollVelocities { get; } = new();

        /// <summary>Where the chart's beats stand: one for each change of tempo and one where each pause and each warp ends.</summary>
        public List<BeatAnchor> BeatAnchors { get; } = new();

        public long TicksAt(long row) => clock.TicksAt(StepTiming.PlaceOf(row));

        /// <summary>
        /// Whether Etterna judges what is on <paramref name="row"/>: not in a warp, unless a stop or a delay is on that very row,
        /// and not in a stretch of fakes.
        /// </summary>
        public bool IsJudged(long row) => (!Covers(warps, row) || pauses.Contains(row)) && !Covers(fakes, row);

        // Only the last stretch that starts by then is asked, as in Etterna, also when an earlier one is longer.
        private static bool Covers(StepChange[] stretches, long row)
        {
            int low = 0, high = stretches.Length;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (stretches[middle].Row <= row) low = middle + 1;
                else high = middle;
            }
            return low > 0 && row < stretches[low - 1].Row + stretches[low - 1].Value.Exact;
        }
    }
}
