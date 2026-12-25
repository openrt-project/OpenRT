using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Skinning;

namespace OpenRT.Gameplay
{
    /// <summary>What gives a Mania note its color.</summary>
    public enum ManiaNoteColouring
    {
        /// <summary>The lane it falls in.</summary>
        ByLane,

        /// <summary>Its place in the beat (see <see cref="BeatDivision"/>). Scratch lanes keep their color.</summary>
        ByBeat,
    }

    /// <summary>Mania's note coloring in effect: the player's setting after the lane skin's own choice.</summary>
    public sealed record ManiaNoteColouringOptions(bool ByBeat, SnapPalette Palette)
    {
        /// <summary>
        /// A skin that sets its snap switch (<c>noteColoring.snap</c>) chooses by beat or by lane, whatever
        /// <paramref name="player"/> says, and its colors replace the default of each division it names. The snap mode
        /// and the hold rule of that switch are RhythmTyper's and have no meaning here.
        /// </summary>
        public static ManiaNoteColouringOptions Resolve(SkinData skin, ManiaNoteColouring player)
        {
            ArgumentNullException.ThrowIfNull(skin);
            var colours = DefaultColours.Beats.ToDictionary(beat => beat.Division, beat => Colour4.FromHex(beat.Hex));
            if (skin.SnapColoringEnabled is bool own && skin.SnapColors is { } table)
            {
                foreach (var (division, fallback) in DefaultColours.Beats)
                {
                    if (!skin.SnapColorsUnnamed.Contains(division) && table.TryGetValue(division, out var colour))
                        colours[division] = Colour4.FromObject(colour, Colour4.FromHex(fallback));
                }
            }
            return new ManiaNoteColouringOptions(skin.SnapColoringEnabled ?? player == ManiaNoteColouring.ByBeat, SnapPalette.FromTable(colours));
        }
    }

    /// <summary>
    /// The beat colors of one chart's notes, worked out once when the chart loads or the coloring changes, so that a frame
    /// only reads them. Indices match the chart's note list.
    /// </summary>
    public sealed class ManiaNoteColours
    {
        private readonly Colour4?[] notes;

        private ManiaNoteColours(bool byBeat, Colour4?[] notes)
        {
            ByBeat = byBeat;
            this.notes = notes;
        }

        /// <summary>Notes and receptors take their lane's color.</summary>
        public static ManiaNoteColours ByLane { get; } = new(false, Array.Empty<Colour4?>());

        public bool ByBeat { get; }

        /// <summary>
        /// The color of note <paramref name="index"/>, which a long note keeps from head to tail, or null where the lane's
        /// color applies: by lane, or in a chart without a tempo.
        /// </summary>
        public Colour4? Of(int index) => (uint)index < (uint)notes.Length ? notes[index] : null;

        public static ManiaNoteColours For(BeatmapDifficulty difficulty, ManiaNoteColouringOptions options)
        {
            ArgumentNullException.ThrowIfNull(difficulty);
            ArgumentNullException.ThrowIfNull(options);
            if (!options.ByBeat) return ByLane;

            var grid = BeatGrid.Of(difficulty);
            var colours = new Colour4?[difficulty.Notes.Count];
            for (int i = 0; i < colours.Length; i++)
            {
                if (grid.DivisionAt(difficulty.Notes[i].StartTime) is int division)
                    colours[i] = options.Palette.ColourFor(division);
            }
            return new ManiaNoteColours(true, colours);
        }
    }
}
