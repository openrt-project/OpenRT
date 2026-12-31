using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Gameplay.Mods
{
    /// <summary>Configuration for <see cref="VsrgChartTransforms.Apply"/>.</summary>
    public sealed record VsrgTransformOptions
    {
        public bool Mirror { get; init; }
        public bool Random { get; init; }
        public int RandomSeed { get; init; }
        public bool ShuffleScratch { get; init; }
        public bool NoLongNotes { get; init; }
        public bool NoMines { get; init; }

        /// <summary>Creates transform options from active <see cref="VsrgModFlags"/>.</summary>
        public static VsrgTransformOptions FromFlags(VsrgModFlags flags, int randomSeed = 0, bool shuffleScratch = false) =>
            new()
            {
                Mirror = (flags & VsrgModFlags.Mirror) != 0,
                Random = (flags & VsrgModFlags.Random) != 0,
                RandomSeed = randomSeed,
                ShuffleScratch = shuffleScratch,
                NoLongNotes = (flags & VsrgModFlags.NoLongNotes) != 0,
                NoMines = (flags & VsrgModFlags.NoMines) != 0
            };
    }

    /// <summary>
    /// Pure chart-level VSRG transformations (Mirror, seeded Random, No Long Notes, No Mines) with scratch-lane isolation.
    /// Every note keeps its sound.
    /// Never mutates the source <see cref="BeatmapDifficulty"/> or any of its notes.
    /// </summary>
    public static class VsrgChartTransforms
    {
        /// <summary>
        /// The dated version of Mania Random lane ordering from seed (<c>docs/versions/lane-randomization.md</c>), or
        /// <c>draft</c> while it can still change.
        /// </summary>
        public const string RandomVersion = "2026-12-31";

        private const string RandomSeedPrefix = VsrgModIds.Random + "=";

        /// <summary>Formats a seeded random mod identifier (for example <c>"random=42"</c>).</summary>
        public static string FormatRandomModId(int seed) =>
            string.Create(CultureInfo.InvariantCulture, $"{RandomSeedPrefix}{seed}");

        /// <summary>
        /// Parses VSRG chart-transforming mod identifiers (<c>mirror</c>, <c>no-ln</c>, <c>no-mines</c>,
        /// <c>random</c>, and <c>random=&lt;seed&gt;</c>) into <see cref="VsrgTransformOptions"/>.
        /// Returns true when at least one VSRG transform mod was recognized.
        /// </summary>
        public static bool TryParseFromMods(IReadOnlyList<string>? modIds, out VsrgTransformOptions options)
        {
            if (modIds == null || modIds.Count == 0)
            {
                options = new VsrgTransformOptions();
                return false;
            }

            bool mirror = false;
            bool random = false;
            int randomSeed = 0;
            bool noLongNotes = false;
            bool noMines = false;
            bool found = false;

            for (int i = 0; i < modIds.Count; i++)
            {
                string? raw = modIds[i];
                if (string.IsNullOrWhiteSpace(raw))
                    continue;

                string id = raw.Trim();
                if (id.Equals(VsrgModIds.Mirror, StringComparison.OrdinalIgnoreCase))
                {
                    mirror = true;
                    found = true;
                }
                else if (id.Equals(VsrgModIds.NoLongNotes, StringComparison.OrdinalIgnoreCase))
                {
                    noLongNotes = true;
                    found = true;
                }
                else if (id.Equals(VsrgModIds.NoMines, StringComparison.OrdinalIgnoreCase))
                {
                    noMines = true;
                    found = true;
                }
                else if (id.Equals(VsrgModIds.Random, StringComparison.OrdinalIgnoreCase))
                {
                    random = true;
                    found = true;
                }
                else if (id.StartsWith(RandomSeedPrefix, StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(id.AsSpan(RandomSeedPrefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedSeed))
                {
                    random = true;
                    randomSeed = parsedSeed;
                    found = true;
                }
            }

            options = found
                ? new VsrgTransformOptions
                {
                    Mirror = mirror,
                    Random = random,
                    RandomSeed = randomSeed,
                    NoLongNotes = noLongNotes,
                    NoMines = noMines
                }
                : new VsrgTransformOptions();
            return found;
        }

        /// <summary>
        /// Transforms a list of <see cref="VsrgNoteEntry"/> values using the same column mapping, hold flattening,
        /// and mine removal as <see cref="Apply"/>, preserving sorted order and sequential <c>NoteIndex</c> (<c>0..n-1</c>).
        /// </summary>
        public static IReadOnlyList<VsrgNoteEntry> ApplyToNoteEntries(
            IReadOnlyList<VsrgNoteEntry> source,
            int keyCount,
            ulong scratchMask,
            VsrgTransformOptions options)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(options);

            byte[] columnMap = BuildColumnMap(keyCount, scratchMask, options);
            var result = new List<VsrgNoteEntry>(source.Count);

            for (int i = 0; i < source.Count; i++)
            {
                VsrgNoteEntry entry = source[i];
                if (options.NoMines && entry.Type == NoteType.Mine)
                    continue;

                byte mappedColumn = entry.Column < columnMap.Length ? columnMap[entry.Column] : entry.Column;
                bool flattenHold = options.NoLongNotes && entry.Type.HasLength();
                NoteType newType = flattenHold ? NoteType.Tap : entry.Type;
                long newEndTicks = flattenHold ? entry.StartTicks : entry.EndTicks;

                result.Add(new VsrgNoteEntry(result.Count, mappedColumn, newType, entry.StartTicks, newEndTicks, entry.Rank));
            }

            return result;
        }
        /// <summary>
        /// Builds the logical column mapping <c>oldColumn -> newColumn</c> for <paramref name="keyCount"/> lanes.
        /// Scratch lanes (bits set in <paramref name="scratchMask"/>) are never moved by Mirror, and are excluded from
        /// Random unless <see cref="VsrgTransformOptions.ShuffleScratch"/> is true.
        /// </summary>
        public static byte[] BuildColumnMap(int keyCount, ulong scratchMask, VsrgTransformOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            if (keyCount < 0 || keyCount > 64)
                throw new ArgumentOutOfRangeException(nameof(keyCount), keyCount, $"ERR_VSRG_TRANSFORM_KEYCOUNT: keyCount must be 0..64, got {keyCount}.");

            var map = new byte[keyCount];
            for (int i = 0; i < keyCount; i++)
                map[i] = (byte)i;

            if (keyCount <= 1)
                return map;

            if (options.Mirror)
            {
                var nonScratch = new List<int>(keyCount);
                for (int col = 0; col < keyCount; col++)
                {
                    if ((scratchMask & (1UL << col)) == 0UL)
                        nonScratch.Add(col);
                }

                int count = nonScratch.Count;
                for (int i = 0; i < count; i++)
                    map[nonScratch[i]] = (byte)nonScratch[count - 1 - i];
            }

            if (options.Random)
            {
                var eligible = new List<int>(keyCount);
                for (int col = 0; col < keyCount; col++)
                {
                    if (options.ShuffleScratch || (scratchMask & (1UL << col)) == 0UL)
                        eligible.Add(col);
                }

                if (eligible.Count > 1)
                {
                    var targets = new int[eligible.Count];
                    for (int i = 0; i < eligible.Count; i++)
                        targets[i] = map[eligible[i]];

                    ulong state = unchecked((ulong)(uint)options.RandomSeed) ^ 0x9E3779B97F4A7C15UL;
                    for (int i = targets.Length - 1; i > 0; i--)
                    {
                        int j = (int)(NextUInt64(ref state) % (ulong)(i + 1));
                        (targets[i], targets[j]) = (targets[j], targets[i]);
                    }

                    for (int i = 0; i < eligible.Count; i++)
                        map[eligible[i]] = (byte)targets[i];
                }
            }

            return map;
        }

        /// <summary>
        /// Returns a new <see cref="BeatmapDifficulty"/> with <paramref name="options"/> applied and counts/length
        /// recomputed via <see cref="BeatmapDifficulty.Summarize"/>. The <paramref name="source"/> chart is untouched.
        /// </summary>
        /// <param name="playedScratchMask">
        /// The scratches of the keymode the chart is played in, which mirror and random leave in place; null for those of
        /// its own layout.
        /// </param>
        public static BeatmapDifficulty Apply(BeatmapDifficulty source, VsrgTransformOptions options, ulong? playedScratchMask = null)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(options);

            byte[] columnMap = BuildColumnMap(source.KeyCount, playedScratchMask ?? source.Keymode.ScratchMask, options);
            var transformedNotes = new List<HitNote>(source.Notes.Count);
            var endsWithoutRelease = new List<BackgroundSound>();

            for (int i = 0; i < source.Notes.Count; i++)
            {
                HitNote note = source.Notes[i];
                if (options.NoMines && note.Type == NoteType.Mine)
                    continue;

                byte mappedColumn = note.Column < columnMap.Length ? columnMap[note.Column] : note.Column;
                transformedNotes.Add(CloneNote(note, mappedColumn, options.NoLongNotes));

                // A hold turned into a tap has no release left to play its end sound, which is still part of the song.
                if (options.NoLongNotes && note.Type == NoteType.Hold && note.Sound is { EndSoundId: > 0 } sound)
                    endsWithoutRelease.Add(new BackgroundSound(note.EffectiveEndTime.Ticks, sound.EndSoundId, sound.EndVolume));
            }

            var result = new BeatmapDifficulty
            {
                DiffId = source.DiffId,
                Name = source.Name,
                OverallDifficulty = source.OverallDifficulty,
                StarRating = source.StarRating,
                StarRatingNC = source.StarRatingNC,
                StarRatingHT = source.StarRatingHT,
                BgFile = source.BgFile,
                CustomKeysEnabled = source.CustomKeysEnabled,
                NumberRowEnabled = source.NumberRowEnabled,
                SpacebarEnabled = source.SpacebarEnabled,
                Mode = source.Mode,
                KeyCount = source.KeyCount,
                ScratchMask = source.ScratchMask,
                TwoHalves = source.TwoHalves,
                HasUnknownPlayData = source.HasUnknownPlayData,
                ScrollVelocities = new List<ScrollVelocityPoint>(source.ScrollVelocities),
                BeatAnchors = source.BeatAnchors,
                ChartTimingPoints = source.ChartTimingPoints != null ? new List<TimingPoint>(source.ChartTimingPoints) : null,
                TimingPoints = new List<TimingPoint>(source.TimingPoints),
                Notes = transformedNotes,
                TypingSections = new List<TypingSection>(source.TypingSections),
                Sounds = source.Sounds,
                PlaysNoMusic = source.PlaysNoMusic,
                BackgroundSounds = endsWithoutRelease.Count == 0
                    ? source.BackgroundSounds
                    : source.BackgroundSounds.Concat(endsWithoutRelease).OrderBy(s => s.TimeTicks).ToList(),
                BackgroundFilePath = source.BackgroundFilePath,
                Song = source.Song,
                EntryName = source.EntryName,
                BackgroundEntryName = source.BackgroundEntryName,
                ChartHash = source.ChartHash,
                FirstTicks = source.FirstTicks,
                RatingHash = source.RatingHash,
                HasNoIdentity = source.HasNoIdentity,
                IsLoaded = source.IsLoaded,
                ParentSet = source.ParentSet
            };

            result.Summarize();
            return result;
        }

        private static HitNote CloneNote(HitNote note, byte mappedColumn, bool convertHoldToTap)
        {
            bool flattenHold = convertHoldToTap && note.Type.HasLength();
            NoteSound? sound = note.Sound;
            if (flattenHold && sound is { EndSoundId: > 0 })
                sound = sound.SoundId > 0 ? sound with { EndSoundId = 0, EndVolume = 0f } : null;
            return new HitNote
            {
                Key = note.Key,
                Column = mappedColumn,
                JudgingRank = note.JudgingRank,
                Time = note.Time,
                RawStartTime = note.RawStartTime,
                EndTime = flattenHold ? note.StartTime : note.EndTime,
                Duration = flattenHold ? TimeSpan.Zero : note.Duration,
                TypeString = flattenHold ? "tap" : note.TypeString,
                CatchStart = !flattenHold && note.CatchStart,
                CatchEnd = !flattenHold && note.CatchEnd,
                Hitsound = note.Hitsound,
                Layer = note.Layer,
                Sound = sound
            };
        }

        // SplitMix64 step: deterministic across runtimes and platforms.
        private static ulong NextUInt64(ref ulong state)
        {
            state += 0x9E3779B97F4A7C15UL;
            ulong z = state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }
}
