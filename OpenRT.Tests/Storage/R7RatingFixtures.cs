using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Timing;

namespace OpenRT.Tests.Storage
{
    /// <summary>Made-up charts and replays for the tests of R7 ratings. The same seed always gives the same play.</summary>
    internal static class R7RatingFixtures
    {
        private const long Ms = 10_000;

        public static (BeatmapSet Set, BeatmapDifficulty Chart) TypingChart(int seed, int notes = 60, bool typingSections = false)
        {
            var random = new Random(seed);
            var list = new List<HitNote>();
            string[] keys = { "F", "J", "D", "K", "A", "S" };
            double time = 1000;
            for (int i = 0; i < notes; i++)
            {
                time += 90 + random.Next(200);
                bool hold = random.Next(100) < 25;
                double length = hold ? 60 + random.Next(300) : 0;
                list.Add(new HitNote
                {
                    Key = keys[random.Next(keys.Length)],
                    TypeString = hold ? "hold" : "tap",
                    StartTime = TimeSpan.FromMilliseconds(time),
                    EndTime = hold ? TimeSpan.FromMilliseconds(time + length) : null
                });
                time += length;
            }
            var sections = new List<TypingSection>();
            if (typingSections)
            {
                sections.Add(new TypingSection
                {
                    Text = "made up words",
                    StartTime = TimeSpan.FromMilliseconds(time + 1000),
                    EndTime = TimeSpan.FromMilliseconds(time + 5000)
                });
            }
            return InSet(new BeatmapDifficulty { Mode = GameMode.Typing, Notes = list, TypingSections = sections }, seed);
        }

        public static (BeatmapSet Set, BeatmapDifficulty Chart) LaneChart(int seed, int notes = 60)
        {
            var random = new Random(seed);
            var list = new List<HitNote>();
            double time = 1000;
            for (int i = 0; i < notes; i++)
            {
                time += 90 + random.Next(200);
                int pick = random.Next(100);
                bool hold = pick < 25;
                double length = hold ? 60 + random.Next(300) : 0;
                list.Add(new HitNote
                {
                    Column = (byte)random.Next(4),
                    TypeString = hold ? "hold" : pick < 30 ? "mine" : "tap",
                    StartTime = ChartTime.FromMilliseconds(time),
                    EndTime = ChartTime.FromMilliseconds(time + length),
                    Duration = TimeSpan.FromMilliseconds(length)
                });
                time += length;
            }
            return InSet(new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4, Notes = list }, seed);
        }

        private static (BeatmapSet, BeatmapDifficulty) InSet(BeatmapDifficulty chart, int seed)
        {
            chart.DiffId = "diff-" + seed;
            chart.Name = "Hard";
            chart.OverallDifficulty = 7.0;
            chart.IsLoaded = true;
            chart.ChartHash = seed.ToString("x64");
            var timing = new List<TimingPoint>
            {
                new() { TimeSeconds = 0.0, Time = TimeSpan.Zero, Bpm = 150.0, TimeSignature = new[] { 4, 4 } }
            };
            chart.TimingPoints = timing;
            var set = new BeatmapSet
            {
                SetKey = "set-" + seed,
                Meta = new BeatmapMeta { MapsetId = "set-" + seed, SongName = "Made Up " + seed, ArtistName = "OpenRT", Bpm = 150.0 },
                TimingPoints = timing,
                Difficulties = new List<BeatmapDifficulty> { chart }
            };
            chart.ParentSet = set;
            chart.Summarize();
            return (set, chart);
        }

        /// <summary>A play of <paramref name="chart"/> with hits early and late, under ruleset 0 with Judge 4 windows.</summary>
        /// <remarks>
        /// A play of a chart with a typing section types it. With <paramref name="mirrored"/> the lane play was made with
        /// Mirror. With <paramref name="paused"/> the game was paused over one tap, which was pressed and released then.
        /// </remarks>
        public static OrtrReplay Play(
            BeatmapDifficulty chart, int seed, int ratePermille = 1000, bool mirrored = false, bool paused = false)
        {
            var random = new Random(seed * 31 + 5);
            bool lanes = chart.Mode == GameMode.Vsrg;
            long audio = 12, release = 40;
            var events = new List<OrtrEvent>();
            foreach (HitNote note in chart.Notes)
            {
                if (note.Type == NoteType.Mine ? random.Next(100) < 92 : random.Next(100) < 3) continue;
                byte key = !lanes ? FormatKeys.FromPlayfield(note.Key)
                    : mirrored ? (byte)(chart.KeyCount - 1 - note.Column)
                    : note.Column;
                long Error() => (random.Next(100) < 80 ? random.Next(-22, 23) : random.Next(-130, 131)) * Ms;
                long press = note.StartTime.Ticks + audio * ratePermille * 10 + (note.Type == NoteType.Mine ? 0 : Error());
                long up = note.Type == NoteType.Hold
                    ? note.EffectiveEndTime.Ticks + (audio + release) * ratePermille * 10 + Error()
                    : press + 40 * Ms;
                events.Add(new OrtrEvent(press, key, OrtrEventKind.Press));
                events.Add(new OrtrEvent(Math.Max(press + 1, up), key, OrtrEventKind.Release));
            }

            var replay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(chart.ChartHash!),
                GameVersion = "0.1.0",
                Ruleset = lanes ? OrtrReplay.RulesetVsrgContinuous : OrtrReplay.RulesetOpenRt,
                RulesVersion = lanes ? VsrgContinuousRuleset.Version : OrtrPackage.SupportedOpenRtRulesVersion,
                RatePermille = (ulong)ratePermille,
                AudioOffsetMs = audio,
                ReleaseOffsetMs = release,
                PlayedAtUnixSeconds = (ulong)(1_790_000_000 + seed),
                Events = events.OrderBy(e => e.TimeTicks).ToList(),
                KeyCount = lanes ? chart.KeyCount : null
            };
            foreach (TypingSection section in chart.TypingSections)
            {
                long typed = section.StartTime.Ticks + audio * ratePermille * 10;
                foreach (char letter in section.Text)
                    replay.Typing.Add(new OrtrTypingInput(typed += 100 * Ms, OrtrTypingKind.Char, letter));
            }
            if (mirrored) replay.Mods.Add(VsrgModIds.Mirror);
            if (paused) PauseOverOneTap(replay);
            double rate = ratePermille / 1000.0;
            var j4 = JudgeLevels.WindowsOf(4);
            replay.WindowsTicks = Ticks(TickJudgeWindows.FromMilliseconds(
                j4.Marvelous * rate, j4.Perfect * rate, j4.Great * rate, j4.Good * rate, j4.Bad * rate, j4.Bad * rate));
            replay.ReleaseWindowsTicks = replay.WindowsTicks.ToArray();
            return replay;
        }

        // Presses made while the game is paused hit nothing, so a judge that leaves the pauses out counts one hit more.
        private static void PauseOverOneTap(OrtrReplay replay)
        {
            for (int i = replay.Events.Count / 2; i + 1 < replay.Events.Count; i++)
            {
                OrtrEvent press = replay.Events[i], release = replay.Events[i + 1];
                if (press.Kind != OrtrEventKind.Press || release.Kind != OrtrEventKind.Release || release.Key != press.Key
                    || release.TimeTicks - press.TimeTicks != 40 * Ms)
                {
                    continue;
                }
                replay.Pauses.Add(new OrtrPause(press.TimeTicks - 1, 500, i, i + 2));
                return;
            }
            throw new InvalidOperationException("The made-up play holds no tap to pause over.");
        }

        public static long[] Ticks(TickJudgeWindows w) => new[] { w.Marvelous, w.Perfect, w.Great, w.Good, w.Bad, w.Miss };
    }
}
