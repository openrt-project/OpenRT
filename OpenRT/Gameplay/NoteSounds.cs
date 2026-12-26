using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Gameplay
{
    /// <summary>Plays one of the current chart's own sounds at once.</summary>
    public interface INoteSoundOutput
    {
        /// <param name="soundId">The <see cref="ChartSound.Id"/> of the sound.</param>
        /// <param name="volume">Times the loudness of the sound's file.</param>
        void Play(int soundId, float volume);
    }

    /// <summary>
    /// Which sound each press of one live play makes. A press that judges a note plays that note's sound. A press that hits
    /// nothing plays the lane's next note that can still be hit, when it is at most twice the miss window away, and else the
    /// last note that passed. The end of a hold plays only when it names another sound than its start, once the hold has been
    /// kept to its end. A sound that the chart places twice at one moment plays once.
    /// </summary>
    /// <remarks>
    /// It runs inside the judging of a press on the update thread, so only the constructor allocates.
    /// </remarks>
    public sealed class NoteSounds
    {
        // Two empty presses this close that reach for one moment's sound play it once.
        private const long EmptyRepeatMs = 50;

        private const long NeverStarted = long.MinValue;

        private readonly IReadOnlyList<HitNote> notes;
        private readonly int[][] lanes;
        private readonly int[] nextInLane;
        // One moment is one sound at one chart time, however many notes name it there.
        private readonly int[] startMoment;
        private readonly int[] endMoment;
        private readonly bool[] sounded;
        private readonly long[] startedTicks;
        private readonly long emptyRepeatTicks;
        private readonly int[] heldEnds;
        private int heldCount;

        /// <summary>
        /// Whether a play of <paramref name="chart"/> is heard through its note sounds. BMS and PMS charts, and osu!mania
        /// charts without a music file, always are.
        /// </summary>
        // TODO(#28): for an osu!mania chart with a music file, the player's choice of Auto, On or Off is asked here.
        public static bool PlaysNoteSounds(BeatmapDifficulty chart) => chart.PlaysNoMusic && chart.Sounds.Count > 0;

        /// <param name="chart">The chart as it is played, with its mods applied; note indices are into its notes.</param>
        /// <param name="ratePermille">The speed of the play, 1000 for 1.0x.</param>
        public NoteSounds(BeatmapDifficulty chart, int keyCount, int ratePermille)
        {
            ArgumentNullException.ThrowIfNull(chart);
            notes = chart.Notes;
            emptyRepeatTicks = EmptyRepeatMs * ratePermille * 10L;
            heldEnds = new int[keyCount * 4];
            nextInLane = new int[keyCount];

            var byLane = new List<int>[keyCount];
            for (int c = 0; c < keyCount; c++) byLane[c] = new List<int>();

            var moments = new Dictionary<(long Ticks, int SoundId), int>();
            int Moment(long ticks, int soundId)
            {
                if (!moments.TryGetValue((ticks, soundId), out int moment))
                {
                    moment = moments.Count;
                    moments.Add((ticks, soundId), moment);
                }
                return moment;
            }

            startMoment = new int[notes.Count];
            endMoment = new int[notes.Count];
            for (int i = 0; i < notes.Count; i++)
            {
                HitNote note = notes[i];
                startMoment[i] = endMoment[i] = -1;
                if (note.Type is NoteType.Mine or NoteType.Typing || note.Column >= keyCount) continue;

                byLane[note.Column].Add(i);
                if (note.Sound is not { } sound) continue;
                if (sound.SoundId > 0) startMoment[i] = Moment(note.StartTime.Ticks, sound.SoundId);
                if (HasOwnEndSound(note)) endMoment[i] = Moment(note.EffectiveEndTime.Ticks, sound.EndSoundId);
            }

            lanes = new int[keyCount][];
            for (int c = 0; c < keyCount; c++)
                lanes[c] = byLane[c].OrderBy(i => notes[i].StartTime.Ticks).ToArray();

            sounded = new bool[moments.Count];
            startedTicks = new long[moments.Count];
            Array.Fill(startedTicks, NeverStarted);
            // A background sound of the same moment is already in the music, so a hit must not add it again.
            foreach (var background in chart.BackgroundSounds)
            {
                if (moments.TryGetValue((background.TimeTicks, background.SoundId), out int moment)) sounded[moment] = true;
            }
        }

        private static bool HasOwnEndSound(HitNote note) =>
            note.Type == NoteType.Hold && note.Sound is { } sound && sound.EndSoundId > 0 && sound.EndSoundId != sound.SoundId;

        /// <summary>Plays what a press is heard as, and the end of any hold it completed.</summary>
        /// <param name="judgedTicks">The chart time the press was judged at.</param>
        /// <param name="missWindowTicks">The miss window of the play in chart ticks.</param>
        public void Press(byte column, VsrgPress press, long judgedTicks, long missWindowTicks, IVsrgJudgeSession session, INoteSoundOutput output)
        {
            if (press.Kind == VsrgPressKind.Note)
                Hit(press.NoteIndex, judgedTicks, output);
            else if (press.Kind == VsrgPressKind.Nothing && column < lanes.Length)
                Empty(column, judgedTicks, missWindowTicks, session, output);
            SettleHolds(session, output);
        }

        /// <summary>
        /// Plays the end of every hold that has been kept to it since the last call, and forgets the holds that were dropped.
        /// Call it after whatever can complete a hold: a release, or time passing. A live session judges what time decides a
        /// moment behind the clock, so <paramref name="clockTicks"/>, the chart time the clock shows, lets the end of a hold
        /// still held there be heard on time.
        /// </summary>
        public void SettleHolds(IVsrgJudgeSession session, INoteSoundOutput output, long clockTicks = long.MinValue)
        {
            for (int i = heldCount - 1; i >= 0; i--)
            {
                int index = heldEnds[i];
                VsrgHoldVisualState state = session.GetHoldState(index);
                if (state is not (VsrgHoldVisualState.Completed or VsrgHoldVisualState.Dropped)
                    && !session.IsHeldToEnd(index, clockTicks)) continue;

                heldEnds[i] = heldEnds[--heldCount];
                int moment = endMoment[index];
                if (state == VsrgHoldVisualState.Dropped || sounded[moment]) continue;
                sounded[moment] = true;
                NoteSound sound = notes[index].Sound!;
                output.Play(sound.EndSoundId, sound.EndVolume);
            }
        }

        /// <summary>Lets go of every hold without its end being heard, as when the keys are released for the player.</summary>
        public void ForgetHolds() => heldCount = 0;

        private void Hit(int index, long judgedTicks, INoteSoundOutput output)
        {
            if ((uint)index >= (uint)notes.Count) return;
            if (endMoment[index] >= 0 && heldCount < heldEnds.Length) heldEnds[heldCount++] = index;

            int moment = startMoment[index];
            if (moment < 0 || sounded[moment]) return;
            sounded[moment] = true;
            Start(index, moment, judgedTicks, output);
        }

        private void Empty(byte column, long judgedTicks, long missWindowTicks, IVsrgJudgeSession session, INoteSoundOutput output)
        {
            int[] lane = lanes[column];
            int next = nextInLane[column];
            while (next < lane.Length
                && (session.IsNoteJudged(lane[next]) || notes[lane[next]].StartTime.Ticks + missWindowTicks < judgedTicks))
            {
                next++;
            }
            nextInLane[column] = next;

            int index = next < lane.Length && notes[lane[next]].StartTime.Ticks - judgedTicks <= 2 * missWindowTicks ? lane[next]
                : next > 0 ? lane[next - 1]
                : -1;
            if (index < 0) return;

            int moment = startMoment[index];
            if (moment < 0) return;
            long last = startedTicks[moment];
            if (last != NeverStarted && Math.Abs(judgedTicks - last) < emptyRepeatTicks) return;
            Start(index, moment, judgedTicks, output);
        }

        private void Start(int index, int moment, long judgedTicks, INoteSoundOutput output)
        {
            startedTicks[moment] = judgedTicks;
            NoteSound sound = notes[index].Sound!;
            output.Play(sound.SoundId, sound.Volume);
        }
    }
}
