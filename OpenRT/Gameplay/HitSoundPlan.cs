using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Gameplay
{
    /// <summary>
    /// The hit sounds the notes of a RhythmTyper chart choose, as Rhythm Typer reads the choice: which named sounds each
    /// note plays and how loud. Making one reads no file.
    /// </summary>
    public sealed class HitSoundPlan
    {
        /// <summary>One named sound a note chooses. <see cref="Numbered"/> and <see cref="Plain"/> are places in <see cref="Names"/>.</summary>
        /// <param name="Numbered">The map's numbered variant, or -1 when the note asks for none.</param>
        /// <param name="IsHitNormal">Whether the game's hit sound stands in for it when there is no file.</param>
        public readonly record struct Choice(int Numbered, int Plain, bool IsHitNormal);

        /// <summary>
        /// What a note sounds like at one moment. <see cref="Default"/> is a note that chooses nothing: it sounds as every
        /// note does without hit sounds. Otherwise the sounds are <see cref="Count"/> entries of <see cref="Choices"/> from
        /// <see cref="First"/>, and no entry is silence.
        /// </summary>
        public readonly record struct Moment(bool Default, int First, int Count, float Volume);

        /// <summary>What one note sounds like: a tap or a hold's start, a hold's loop and a hold's end.</summary>
        public readonly record struct Note(Moment Start, int Loop, float LoopVolume, Moment End, long EndTicks);

        private static readonly Moment Silence = new(false, 0, 0, 0f);
        private static readonly Moment Unchosen = new(true, 0, 0, 1f);

        private readonly List<string> names = new();
        private readonly Dictionary<string, int> slots = new(StringComparer.Ordinal);
        private readonly List<Choice> choices = new();
        private readonly Note[] notes;

        private HitSoundPlan(int count, bool hasMapFiles)
        {
            notes = new Note[count];
            HasMapFiles = hasMapFiles;
        }

        /// <summary>The number of the sound of <see cref="Names"/> at <paramref name="slot"/> in a sound bank.</summary>
        public static int SoundId(int slot) => slot + 1;

        /// <summary>The names of the sounds the chart can ask for, such as <c>soft-hitclap</c>.</summary>
        public IReadOnlyList<string> Names => names;

        public IReadOnlyList<Choice> Choices => choices;

        /// <summary>By the place of the note in the chart.</summary>
        public IReadOnlyList<Note> Notes => notes;

        /// <summary>Whether the map counts as one that brings hit sound files (<see cref="BeatmapMeta.HasCustomHitsounds"/>).</summary>
        public bool HasMapFiles { get; }

        /// <summary>
        /// The plan of <paramref name="chart"/>, or null when it needs none: it is no RhythmTyper chart, or the map brings no
        /// files and every note chooses at most the plain hit sound, so it sounds as a chart without hit sounds.
        /// </summary>
        public static HitSoundPlan? Of(BeatmapDifficulty chart, bool hasMapFiles)
        {
            ArgumentNullException.ThrowIfNull(chart);
            if (chart.Mode != GameMode.Typing || chart.Notes.Count == 0) return null;
            if (!hasMapFiles && chart.Notes.TrueForAll(IsPlain)) return null;

            var plan = new HitSoundPlan(chart.Notes.Count, hasMapFiles);
            for (int i = 0; i < chart.Notes.Count; i++) plan.notes[i] = plan.Read(chart.Notes[i]);
            return plan;
        }

        private static bool IsPlain(HitNote note)
        {
            if (note.Type is NoteType.Mine or NoteType.Typing || note.Hitsound is not { } hitsound) return true;
            string set = hitsound.SampleSet ?? "normal";
            if (set != "normal") return false;
            if (note.Type != NoteType.Hold) return IsPlain(hitsound.Volume, hitsound.Sounds);
            return IsPlain(hitsound.Start?.Volume ?? hitsound.Volume, hitsound.Start?.Sounds ?? hitsound.Sounds)
                && IsPlain(hitsound.End?.Volume, hitsound.End?.Sounds)
                && hitsound.Hold?.Loop is null or "normal" or "silent";
        }

        // A part that says nothing is taken for the plain one, so that an incomplete hit sound changes nothing.
        private static bool IsPlain(double? volume, HitsoundSounds? sounds) =>
            volume is null or 100.0 && (sounds == null || sounds is { HitNormal: true, HitClap: false, HitWhistle: false, HitFinish: false });

        private Note Read(HitNote note)
        {
            if (note.Type is NoteType.Mine or NoteType.Typing) return new Note(Silence, -1, 0f, Silence, 0);
            long end = note.EffectiveEndTime.Ticks;
            bool hold = note.Type == NoteType.Hold;
            if (note.Hitsound is not { } hitsound)
            {
                // Rhythm Typer's editor gives a hold without a hit sound the normal loop.
                return hold
                    ? new Note(Unchosen, Slot(HitSoundFiles.NameOf("normal", HitSoundFiles.Loop)), 1f, Unchosen, end)
                    : new Note(Unchosen, -1, 0f, Silence, end);
            }

            string? set = hitsound.SampleSet;
            if (!hold)
            {
                Moment tap = hitsound.Volume is { } volume ? Read(set, hitsound.Sounds, volume, hitsound.Index) : Silence;
                return new Note(tap, -1, 0f, Silence, end);
            }

            Moment start = hitsound.Start is { } first
                ? Read(set, first.Sounds, first.Volume ?? 100.0, first.Index ?? hitsound.Index)
                : Silence;
            Moment last = hitsound.End is { } final
                ? Read(set, final.Sounds, final.Volume ?? 100.0, final.Index ?? hitsound.Index)
                : Silence;
            int loop = -1;
            float loopVolume = 0f;
            if (hitsound.Hold is { Volume: { } level, Loop: { } type } && Contains(HitSoundFiles.Sets, type))
            {
                loop = Slot(HitSoundFiles.NameOf(type, HitSoundFiles.Loop));
                loopVolume = Level(level);
            }
            return new Note(start, loop, loopVolume, last, end);
        }

        private Moment Read(string? set, HitsoundSounds? sounds, double volume, object? index)
        {
            if (set == null || sounds == null || !Contains(HitSoundFiles.Sets, set)) return Silence;
            int first = choices.Count;
            int number = NumberOf(index);
            Add(sounds.HitNormal, 0);
            Add(sounds.HitClap, 1);
            Add(sounds.HitWhistle, 2);
            Add(sounds.HitFinish, 3);
            return new Moment(false, first, choices.Count - first, Level(volume));

            void Add(bool chosen, int sound)
            {
                if (!chosen) return;
                string name = HitSoundFiles.Sounds[sound];
                // Past the number of files a map may bring, no further variant can have one.
                int numbered = number > 0 && names.Count < HitSoundFiles.MaxFiles ? Slot(HitSoundFiles.NameOf(set, name, number)) : -1;
                choices.Add(new Choice(numbered, Slot(HitSoundFiles.NameOf(set, name)), sound == 0));
            }
        }

        private static bool Contains(IReadOnlyList<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == value) return true;
            }
            return false;
        }

        /// <summary>A note's volume from 0 to 100 as a factor from 0 to 1.</summary>
        private static float Level(double volume) => volume > 0 ? (float)(Math.Min(volume, 100.0) / 100.0) : 0f;

        // Rhythm Typer takes a positive whole number and nothing else for a variant.
        private static int NumberOf(object? index) => index switch
        {
            long whole when whole is > 0 and <= 999_999_999 => (int)whole,
            int whole when whole is > 0 and <= 999_999_999 => whole,
            double number when number is > 0 and <= 999_999_999 && number == Math.Floor(number) => (int)number,
            _ => 0
        };

        private int Slot(string name)
        {
            if (slots.TryGetValue(name, out int slot)) return slot;
            slot = names.Count;
            names.Add(name);
            slots.Add(name, slot);
            return slot;
        }
    }
}
