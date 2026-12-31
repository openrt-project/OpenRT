using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Skinning;

namespace OpenRT.Gameplay
{
    /// <summary>The note colouring in effect: the player's choices after the active skin's overrides.</summary>
    public sealed record NoteColouringOptions(
        bool Snap,
        RelativeSnapMode Mode,
        bool HoldSnap,
        SnapPalette Palette,
        bool Simultaneous,
        bool IgnoreSimultaneousHolds,
        Colour4 SimultaneousColour)
    {
        /// <summary>
        /// Resolves the options as Rhythm Typer does. Snap colouring follows the player unless the skin sets its own
        /// switch, in which case the skin's table, mode (forward when unset) and hold rule (on when unset) apply too.
        /// Simultaneous-note colouring takes each value from the skin when it sets one, else from the player.
        /// </summary>
        public static NoteColouringOptions Resolve(SkinData skin, NoteColouringOptions player)
        {
            bool snap = player.Snap;
            var mode = player.Mode;
            bool holdSnap = player.HoldSnap;
            var palette = player.Palette;
            if (skin.SnapColoringEnabled is bool skinSnap)
            {
                snap = skinSnap;
                var table = skin.SnapColors;
                mode = RelativeSnapModes.Parse(table != null && table.TryGetValue("relativeSnapMode", out var m) ? m?.ToString() : null);
                holdSnap = table == null || !table.TryGetValue("holdNoteSnapColoringEnabled", out var h) || BoolOf(h) != false;
                palette = table == null ? SnapPalette.Default : PaletteOf(table);
            }

            var c = skin.Colors;
            return new NoteColouringOptions(
                snap,
                mode,
                holdSnap,
                palette,
                c.SimultaneousNotesEnabled ?? player.Simultaneous,
                // The game reads this one from the player's custom colours only, never from a skin.
                player.IgnoreSimultaneousHolds,
                c.SimultaneousNoteColor != null ? Colour4.FromObject(c.SimultaneousNoteColor, player.SimultaneousColour) : player.SimultaneousColour);
        }

        /// <summary>A palette from a snap table's divisor entries (colours as hex/CSS strings or {r,g,b,a} objects); other entries are ignored.</summary>
        public static SnapPalette PaletteOf(IReadOnlyDictionary<string, object> table) =>
            SnapPalette.FromTable(table
                .Where(e => int.TryParse(e.Key, NumberStyles.None, CultureInfo.InvariantCulture, out int divisor) && divisor > 0)
                .ToDictionary(e => e.Key, e => Colour4.FromObject(e.Value, Colour4.White)));

        private static bool? BoolOf(object? value) => value switch
        {
            bool b => b,
            JValue { Type: JTokenType.Boolean } j => (bool)j,
            _ => null
        };
    }

    /// <summary>
    /// The beat-snap and simultaneous-note colours of one chart's notes (Rhythm Typer's snap colouring and simultaneous
    /// note colouring), worked out once when the chart loads. Indices match the chart's note list. A colour is null where
    /// that colouring is off or does not apply, so callers fall through to the skin's colours (see NoteColours).
    /// </summary>
    public sealed class NoteColouring
    {
        private readonly Colour4?[] startSnap, endSnap;
        private readonly bool[] startSimultaneous, endSimultaneous;

        public NoteColouringOptions Options { get; }

        public NoteColouring(IReadOnlyList<HitNote> notes, IReadOnlyList<SnapTimingPoint> points, NoteColouringOptions options)
        {
            Options = options;
            startSnap = new Colour4?[notes.Count];
            endSnap = new Colour4?[notes.Count];
            startSimultaneous = new bool[notes.Count];
            endSimultaneous = new bool[notes.Count];

            // Typing notes take part in neither colouring: the game's note list holds only taps, catches and holds.
            var playable = Enumerable.Range(0, notes.Count).Where(i => notes[i].Type != NoteType.Typing).ToList();
            var neighbours = new SnapNeighbourIndex(playable.Select(i => notes[i].StartTime));
            var simultaneity = options.Simultaneous
                ? new SimultaneousNotes(playable.SelectMany(i => Events(notes[i])), options.IgnoreSimultaneousHolds)
                : null;

            foreach (int i in playable)
            {
                var note = notes[i];
                bool hold = note.Type == NoteType.Hold;
                if (options.Snap && (!hold || options.HoldSnap))
                {
                    startSnap[i] = SnapColour(note.StartTime, neighbours, points, options);
                    if (hold) endSnap[i] = SnapColour(note.EffectiveEndTime, neighbours, points, options);
                }
                if (simultaneity != null)
                {
                    startSimultaneous[i] = simultaneity.IsSimultaneous(note.StartTime);
                    endSimultaneous[i] = hold && simultaneity.IsSimultaneous(note.EffectiveEndTime);
                }
            }
        }

        /// <summary>The snap colour of note <paramref name="index"/>'s start, or of a hold's end when <paramref name="end"/> is set.</summary>
        public Colour4? Snap(int index, bool end = false) => (end ? endSnap : startSnap)[index];

        /// <summary>The simultaneous-note colour for note <paramref name="index"/>'s start (or a hold's end), when that moment is simultaneous.</summary>
        public Colour4? Simultaneous(int index, bool end = false) =>
            (end ? endSimultaneous : startSimultaneous)[index] ? Options.SimultaneousColour : null;

        /// <summary>The simultaneous colour for a hold's fill, which takes it only when both ends are simultaneous.</summary>
        public Colour4? SimultaneousFill(int index) =>
            startSimultaneous[index] && endSimultaneous[index] ? Options.SimultaneousColour : null;

        /// <summary>
        /// The chart's timing points as snap grid points, sorted; a chart without timing points uses its set's BPM and
        /// beat-grid offset.
        /// </summary>
        public static IReadOnlyList<SnapTimingPoint> PointsOf(BeatmapDifficulty difficulty)
        {
            if (difficulty.TimingPoints.Count > 0)
            {
                return difficulty.TimingPoints
                    .OrderBy(p => p.Time)
                    .Select(p => new SnapTimingPoint(p.Time, p.Bpm, p.TimeSignature is { Length: > 1 } ts ? ts[1] : 4))
                    .ToList();
            }
            var set = difficulty.ParentSet;
            return set == null ? Array.Empty<SnapTimingPoint>() : new[] { new SnapTimingPoint(set.Meta.Offset, set.BpmOf(difficulty), 4) };
        }

        private static Colour4? SnapColour(TimeSpan time, SnapNeighbourIndex neighbours, IReadOnlyList<SnapTimingPoint> points, NoteColouringOptions options) =>
            SnapColouring.Divisor(time, options.Mode, neighbours, points) is int divisor ? options.Palette.ColourFor(divisor) : null;

        private static IEnumerable<SimultaneityEvent> Events(HitNote note)
        {
            if (note.Type == NoteType.Hold)
            {
                yield return new SimultaneityEvent(note.Key, note.StartTime, true);
                yield return new SimultaneityEvent(note.Key, note.EffectiveEndTime, true);
            }
            else
            {
                yield return new SimultaneityEvent(note.Key, note.StartTime, false);
            }
        }
    }
}
