using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using OpenRT.Beatmaps;

namespace OpenRT.Formats.Importers
{
    /// <summary>
    /// What a <c>.sm</c> or <c>.ssc</c> file says about the times of a song or of one of its charts. The rules are those of
    /// Etterna's loaders. Etterna plays whole rows only, 48 to a beat: it moves a tempo, a pause, a scroll change or a note
    /// that is written between two rows to the nearest one. So a note is on the beat of a stop however many digits the file
    /// gives it.
    /// </summary>
    internal sealed partial class StepTiming
    {
        public const int RowsPerBeat = 48;

        // The end of a warp that never ends: far behind every row a file can have.
        private const long Never = 1L << 60;

        // In a .sm file a faster tempo takes no time at all.
        private static readonly Int128 FastestTempo = 9_999_999 * ChartNumber.One;

        // From this version of .ssc on, charts have a timing of their own and a warp states its length instead of its end.
        private static readonly Int128 OwnTimingVersion = 7 * ChartNumber.One / 10;

        private readonly bool isSsc;
        private ChartNumber offset, version = ChartNumber.Whole(1);
        private bool statesMoreThanOffset;
        private List<(ChartNumber Beat, ChartNumber Value)> tempos = new(), stops = new(), delays = new(), warps = new(), fakes = new(), scrolls = new();

        public StepTiming(bool isSsc) => this.isSsc = isSsc;

        /// <summary>What a chart of this song starts from: only the offset.</summary>
        public StepTiming ForChart() => new(isSsc) { offset = offset, version = version };

        /// <summary>
        /// The timing a chart of this song is played by. With one entry of its own beside the offset it takes nothing else from
        /// the song.
        /// </summary>
        public StepTiming Of(StepTiming chart) => chart.statesMoreThanOffset && version.Exact >= OwnTimingVersion ? chart : this;

        /// <summary>A song without a tempo gets those of its first chart that has some.</summary>
        public void TakeTemposFrom(StepTiming chart)
        {
            if (tempos.Count == 0) tempos = chart.tempos;
        }

        /// <summary>Takes a tag of the file that says something about times. A tag that comes again replaces the earlier one.</summary>
        public void Read(string tag, string value)
        {
            switch (tag)
            {
                case "VERSION" when TryRead(value, out ChartNumber read): version = read; break;
                case "OFFSET" when TryRead(value, out ChartNumber read): offset = read; break;
                case "BPMS": tempos = Entries((beat, tempo) => isSsc ? beat >= 0 && tempo > 0 : tempo != 0); break;
                case "STOPS" or "FREEZES" when tag == "STOPS" || !isSsc: stops = Entries((beat, length) => isSsc ? beat >= 0 && length > 0 : length != 0); break;
                case "DELAYS": delays = Entries((_, length) => length > 0); break;
                case "WARPS" when isSsc: warps = Entries((beat, length) => length > 0 || EndsOn(beat, length)); break;
                case "FAKES" when isSsc: fakes = Entries((_, length) => length > 0); break;
                case "SCROLLS": scrolls = Entries((beat, _) => beat >= 0); break;
                // They change no time, but in Etterna a chart that has one has a timing of its own.
                case "TIMESIGNATURES" or "TICKCOUNTS" or "COMBOS" or "SPEEDS" or "LABELS": statesMoreThanOffset |= value.Contains('='); break;
            }

            List<(ChartNumber, ChartNumber)> Entries(Func<Int128, Int128, bool> counts)
            {
                var entries = new List<(ChartNumber, ChartNumber)>();
                foreach (string entry in value.Split(','))
                {
                    string[] sides = entry.Split('=');
                    if (sides.Length == 2 && TryRead(sides[0], out ChartNumber beat) && TryRead(sides[1], out ChartNumber number)
                        && counts(beat.Exact, number.Exact))
                        entries.Add((beat, number));
                }
                statesMoreThanOffset |= entries.Count > 0;
                return entries;
            }
        }

        // Etterna takes the number an entry starts with, whatever follows it, and some files write a warp as an endless tempo.
        private static bool TryRead(string text, out ChartNumber number)
        {
            Match start = NumberAtStart().Match(text);
            return ChartNumber.TryRead(start.Groups["endless"].Success ? "1e12" : start.Value, out number);
        }

        [GeneratedRegex(@"^\s*\+?(?<endless>inf)|^\s*[+-]?(\d+\.?\d*|\.\d+)(e[+-]?\d+)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex NumberAtStart();

        private bool EndsOn(Int128 beat, Int128 warp) => version.Exact < OwnTimingVersion && warp > beat;

        /// <summary>The nearest row to a beat, halves up.</summary>
        private static long RowOf(Int128 beat) =>
            (long)Int128.Min(Never, ChartNumber.HalfUp(2 * RowsPerBeat * beat, ChartNumber.One));

        public static BeatPlace PlaceOf(long row) => BeatPlace.InMeasure(0, ChartNumber.One, row, RowsPerBeat);

        // What stands on the rows. A row has one of each kind: of several, the last one that is set.
        private sealed class Rows
        {
            // Trillionths of a second are picoseconds.
            public Int128 Start;
            public readonly SortedDictionary<long, ChartNumber> Tempos = new(), Scrolls = new();
            public readonly SortedDictionary<long, Int128> Delays = new(), Stops = new();
            public readonly SortedDictionary<long, long> Warps = new(), Fakes = new();
        }

        public StepTimeline Build()
        {
            // Beat 0 is at minus the offset.
            var rows = new Rows { Start = -offset.Exact };
            foreach (var (beat, length) in delays) rows.Delays[RowOf(beat.Exact)] = length.Exact;
            foreach (var (beat, multiplier) in scrolls) rows.Scrolls[RowOf(beat.Exact)] = multiplier;
            foreach (var (beat, length) in fakes) rows.Fakes[RowOf(beat.Exact)] = RowOf(length.Exact);
            foreach (var (beat, length) in warps)
                rows.Warps[RowOf(beat.Exact)] = RowOf(EndsOn(beat.Exact, length.Exact) ? length.Exact - beat.Exact : length.Exact);
            if (isSsc)
            {
                foreach (var (beat, tempo) in tempos) rows.Tempos[RowOf(beat.Exact)] = tempo;
                foreach (var (beat, length) in stops) rows.Stops[RowOf(beat.Exact)] = length.Exact;
            }
            else
            {
                PlaceTemposAndStopsOfSm(rows);
            }
            // The first tempo also runs before its beat.
            if (rows.Tempos.Count == 0) rows.Tempos[0] = ChartNumber.Whole(60);
            (long first, ChartNumber firstTempo) = rows.Tempos.First();
            rows.Tempos.Remove(first);
            rows.Tempos[0] = firstTempo;

            var changes = rows.Tempos.Select(tempo => new BeatChange(PlaceOf(tempo.Key), BeatChangeKind.Tempo, tempo.Value))
                .Concat(rows.Delays.Select(delay => new BeatChange(PlaceOf(delay.Key), BeatChangeKind.Delay, Length: delay.Value)))
                .Concat(rows.Stops.Select(stop => new BeatChange(PlaceOf(stop.Key), BeatChangeKind.Stop, Length: stop.Value)))
                .ToList();
            KeyValuePair<long, long>[] warpRows = LongerThanNothing(rows.Warps);
            foreach (var (row, length) in warpRows)
            {
                changes.Add(new BeatChange(PlaceOf(row), BeatChangeKind.Warp));
                if (length < Never) changes.Add(new BeatChange(PlaceOf(Math.Max(0, row + length)), BeatChangeKind.WarpEnd));
            }
            var clock = new BeatClock(rows.Start, changes.OrderBy(change => change.Beat).ThenBy(change => change.Kind).ToList());

            return new StepTimeline(
                clock,
                rows.Scrolls.Select(scroll => (PlaceOf(scroll.Key), scroll.Value.Value)).ToList(),
                warpRows,
                LongerThanNothing(rows.Fakes),
                rows.Stops.Keys.Concat(rows.Delays.Keys).ToHashSet());
        }

        // A stretch that is shorter than half a row is none.
        private static KeyValuePair<long, long>[] LongerThanNothing(SortedDictionary<long, long> lengths) =>
            lengths.Where(stretch => stretch.Value > 0).ToArray();

        // A tempo or a stop below 0 takes time back, and a tempo above the fastest takes none. From there on Etterna leaves out
        // the beats until the time that is missing is made up for: a warp. ProcessBPMsAndStops in NotesLoaderSM.cpp does it.
        private void PlaceTemposAndStopsOfSm(Rows rows)
        {
            static bool TakesNoTime(ChartNumber tempo) => tempo.Exact < 0 || tempo.Exact > FastestTempo;

            // A stop before the first beat only moves the song.
            foreach (var (beat, length) in stops)
                if (beat.Exact < 0) rows.Start += length.Exact;

            var byBeat = tempos.OrderBy(tempo => tempo.Beat.Exact).ToList();
            int early = byBeat.Count(tempo => tempo.Beat.Exact <= 0);
            // Where no tempo stands on the first beat or before it, Etterna passes over the first one and starts with the second.
            if (early == 0 && byBeat.Count > 1) byBeat.RemoveAt(0);
            ChartNumber running = byBeat.Count > 0 ? byBeat[Math.Max(0, early - 1)].Value : ChartNumber.Whole(60);
            if (!TakesNoTime(running)) rows.Tempos[0] = running;

            Int128? warp = null;
            Int128 last = 0, missing = 0;
            void EndWarp(Int128 beat)
            {
                rows.Warps[RowOf(warp!.Value)] = RowOf(beat - warp.Value);
                // A tempo that changed in the warp counts from its start.
                if (!TakesNoTime(running)) rows.Tempos[RowOf(warp.Value)] = running;
                warp = null;
            }

            // The beat on which the running tempo has made up for what is missing.
            Int128 MadeUp()
            {
                (Int128 minutes, Int128 rest) = Int128.DivRem(missing, BeatClock.PicosecondsPerMinute);
                return last + minutes * running.Exact + ChartNumber.HalfUp(2 * rest * running.Exact, BeatClock.PicosecondsPerMinute);
            }

            var changes = byBeat.Skip(early).Select(tempo => (tempo.Beat, tempo.Value, IsTempo: true))
                .Concat(stops.Where(stop => stop.Beat.Exact >= 0).Select(stop => (stop.Beat, stop.Value, IsTempo: false)))
                .OrderBy(change => change.Beat.Exact);
            foreach (var (beat, value, isTempo) in changes)
            {
                if (warp != null && running.Exact <= FastestTempo)
                {
                    Int128 twice = 2 * (beat.Exact - last) * BeatClock.PicosecondsPerMinute;
                    Int128 gained = running.Exact > 0 ? ChartNumber.HalfUp(twice, running.Exact) : ChartNumber.HalfUp(-twice, -running.Exact);
                    if (gained > missing) EndWarp(MadeUp());
                    else missing = Int128.Min(ChartNumber.Largest, missing - gained);
                }
                last = beat.Exact;

                if (isTempo)
                {
                    running = value;
                    if (warp != null) continue;
                    if (TakesNoTime(value)) (warp, missing) = (last, 0);
                    else rows.Tempos[RowOf(last)] = value;
                }
                else if (warp == null)
                {
                    if (value.Exact < 0) (warp, missing) = (last, -value.Exact);
                    else rows.Stops[RowOf(last)] = value.Exact;
                }
                else if (value.Exact > missing)
                {
                    // The stop makes up for all of it, and what is left of it is a stop.
                    EndWarp(last);
                    rows.Stops[RowOf(last)] = value.Exact - missing;
                    if (TakesNoTime(running)) (warp, missing) = (last, 0);
                }
                else
                {
                    missing = Int128.Min(ChartNumber.Largest, missing - value.Exact);
                }
            }
            if (warp == null) return;
            if (TakesNoTime(running)) rows.Warps[RowOf(warp.Value)] = Never;
            else EndWarp(MadeUp());
        }
    }

    /// <summary>When each row of a step chart is played, which rows are judged, and what to draw between the notes.</summary>
    internal sealed class StepTimeline
    {
        private readonly BeatClock clock;
        private readonly KeyValuePair<long, long>[] warps, fakes;
        private readonly HashSet<long> pauses;

        /// <param name="clock">The times of the chart.</param>
        /// <param name="scrolls">The changes of the scroll speed by beat.</param>
        /// <param name="warps">The warps by row, each with its length in rows.</param>
        /// <param name="fakes">The stretches without judged notes by row, each with its length in rows.</param>
        /// <param name="pauses">The rows with a stop or a delay.</param>
        public StepTimeline(
            BeatClock clock,
            IReadOnlyList<(BeatPlace Beat, double Multiplier)> scrolls,
            KeyValuePair<long, long>[] warps,
            KeyValuePair<long, long>[] fakes,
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
        private static bool Covers(KeyValuePair<long, long>[] stretches, long row)
        {
            int low = 0, high = stretches.Length;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (stretches[middle].Key <= row) low = middle + 1;
                else high = middle;
            }
            return low > 0 && row < stretches[low - 1].Key + stretches[low - 1].Value;
        }
    }
}
