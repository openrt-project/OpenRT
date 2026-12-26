using System.IO;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    /// <summary>Recorded plays of lane charts, for tests of what becomes of a play later.</summary>
    internal static class LaneReplays
    {
        /// <summary>
        /// A play of the first chart of <paramref name="set"/>, loaded with its notes and without long notes: every note is
        /// pressed <paramref name="lateMs"/> late, under osu!mania rules at the chart's own OD.
        /// </summary>
        public static OrtrReplay Late(BeatmapSet set, string skinsDirectory, double lateMs)
        {
            var recorder = new ReplayRecorder();
            var mode = new VsrgGameMode(new SkinManager(Path.Combine(skinsDirectory, "Skins")), new RecordingSamplePlayer(), new ScoreProcessor());
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = set.Difficulties[0],
                ReplayRecorder = recorder,
                RecordReplay = true,
                VsrgRulesetId = OrtrReplay.RulesetVsrgTimedOd
            });
            foreach (var note in set.Difficulties[0].Notes)
            {
                long press = note.StartTime.Ticks + ChartTime.FromMilliseconds(lateMs).Ticks;
                mode.HandleColumnPress(note.Column, press);
                mode.HandleColumnRelease(note.Column, press + ChartTime.FromMilliseconds(20).Ticks);
            }
            OrtrReplay? replay = mode.Finish(20_000, 20_000);
            Assert.That(replay, Is.Not.Null, "the play was recorded");
            return replay!;
        }
    }
}
