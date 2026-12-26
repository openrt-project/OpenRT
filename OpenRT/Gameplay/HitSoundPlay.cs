using System;

namespace OpenRT.Gameplay
{
    /// <summary>Where a play's hit sounds are heard.</summary>
    public interface IHitSoundOutput
    {
        /// <summary>Whether the sound is loaded.</summary>
        bool Has(int soundId);

        /// <param name="volume">The note's volume, 0 to 1, below the player's volume settings.</param>
        void Play(int soundId, float volume);

        /// <summary>Starts a sound that goes round until <see cref="StopLoop"/>; 0 when nothing started.</summary>
        int StartLoop(int soundId, float volume);

        void StopLoop(int loop);

        /// <summary>Plays the game's own hit sound, which stands in for a sound that has no file.</summary>
        void PlayDefault(float volume);
    }

    /// <summary>
    /// The hit sounds of one play: what the notes of a <see cref="HitSoundPlan"/> sound like as they are hit, held and let
    /// go. It only listens to the judging and never changes it. A note is named by its place in the chart.
    /// </summary>
    /// <remarks>It runs inside the judging on the update thread, so only the constructor allocates.</remarks>
    public sealed class HitSoundPlay
    {
        // More holds than can be down at once on 41 keys.
        private const int MaxHeld = 64;

        private readonly HitSoundPlan plan;
        private readonly IHitSoundOutput output;
        private readonly int[] held = new int[MaxHeld];
        private readonly int[] loops = new int[MaxHeld];
        // A loop that has run out is not started again after a pause.
        private readonly bool[] ranOut = new bool[MaxHeld];
        private int heldCount;
        private bool paused;

        public HitSoundPlay(HitSoundPlan plan, IHitSoundOutput output)
        {
            this.plan = plan ?? throw new ArgumentNullException(nameof(plan));
            this.output = output ?? throw new ArgumentNullException(nameof(output));
        }

        /// <summary>A tap, or the start of a hold, was hit.</summary>
        public void Hit(int note)
        {
            if ((uint)note >= (uint)plan.Notes.Count) return;
            Sound(plan.Notes[note].Start);
            Hold(note);
        }

        /// <summary>A hold was taken up again, which is heard as its loop alone.</summary>
        public void Resume(int note)
        {
            if ((uint)note < (uint)plan.Notes.Count) Hold(note);
        }

        /// <summary>A hold was let go as it should be.</summary>
        public void Complete(int note)
        {
            int at = IndexOf(note);
            if (at < 0) return;
            Remove(at);
            Sound(plan.Notes[note].End);
        }

        /// <summary>A hold was let go too early or missed: its end is not heard.</summary>
        public void Lose(int note)
        {
            int at = IndexOf(note);
            if (at >= 0) Remove(at);
        }

        /// <summary>Stops the loops of holds still held that long after their end.</summary>
        /// <param name="judgedTicks">The chart time the judging has reached.</param>
        /// <param name="graceTicks">How long after a hold's end it may still be let go.</param>
        public void Update(long judgedTicks, long graceTicks)
        {
            for (int i = 0; i < heldCount; i++)
            {
                if (ranOut[i] || judgedTicks <= plan.Notes[held[i]].EndTicks + graceTicks) continue;
                ranOut[i] = true;
                Stop(i);
            }
        }

        /// <summary>Silences the loops until <see cref="Continue"/>, for a pause.</summary>
        public void Pause()
        {
            paused = true;
            for (int i = 0; i < heldCount; i++) Stop(i);
        }

        public void Continue()
        {
            if (!paused) return;
            paused = false;
            for (int i = 0; i < heldCount; i++)
            {
                if (!ranOut[i]) Start(i);
            }
        }

        /// <summary>Stops everything that goes round and forgets the holds, for a play that starts or ends.</summary>
        public void Reset()
        {
            for (int i = 0; i < heldCount; i++) Stop(i);
            heldCount = 0;
            paused = false;
        }

        // Only a hold has a loop or an end to come.
        private void Hold(int note)
        {
            HitSoundPlan.Note sounds = plan.Notes[note];
            if (sounds.Loop < 0 && !sounds.End.Default && sounds.End.Count == 0) return;
            if (IndexOf(note) >= 0 || heldCount == MaxHeld) return;
            int at = heldCount++;
            held[at] = note;
            loops[at] = 0;
            ranOut[at] = false;
            if (!paused) Start(at);
        }

        private void Start(int at)
        {
            HitSoundPlan.Note sounds = plan.Notes[held[at]];
            if (sounds.Loop < 0) return;
            int id = Find(sounds.Loop);
            if (id > 0) loops[at] = output.StartLoop(id, sounds.LoopVolume);
        }

        private void Stop(int at)
        {
            if (loops[at] == 0) return;
            output.StopLoop(loops[at]);
            loops[at] = 0;
        }

        private void Remove(int at)
        {
            Stop(at);
            heldCount--;
            held[at] = held[heldCount];
            loops[at] = loops[heldCount];
            ranOut[at] = ranOut[heldCount];
        }

        private int IndexOf(int note)
        {
            for (int i = 0; i < heldCount; i++)
            {
                if (held[i] == note) return i;
            }
            return -1;
        }

        private int Find(int slot)
        {
            int id = HitSoundPlan.SoundId(slot);
            return output.Has(id) ? id : 0;
        }

        private void Sound(in HitSoundPlan.Moment moment)
        {
            if (moment.Default)
            {
                output.PlayDefault(1f);
                return;
            }
            if (moment.Count == 0 || !(moment.Volume > 0f)) return;

            bool heard = false;
            bool hitNormalMissing = false;
            for (int i = moment.First; i < moment.First + moment.Count; i++)
            {
                HitSoundPlan.Choice choice = plan.Choices[i];
                // A numbered variant without a file is the plain sound of its set.
                int id = choice.Numbered >= 0 ? Find(choice.Numbered) : 0;
                if (id == 0) id = Find(choice.Plain);
                if (id > 0)
                {
                    output.Play(id, moment.Volume);
                    heard = true;
                }
                else if (choice.IsHitNormal)
                {
                    hitNormalMissing = true;
                }
            }
            // A note that was meant to sound is never silent for want of files.
            if (hitNormalMissing || !heard) output.PlayDefault(moment.Volume);
        }
    }
}
