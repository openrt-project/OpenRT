using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Formats
{
    /// <summary>
    /// The identity of a chart made only from what is judged: the SHA-256 of a plain text that lists the lanes, the notes
    /// and the typing sections. <c>docs/formats/notes-identity.md</c> gives the text, and
    /// <c>OpenRT.Tests/Fixtures/NotesIdentity</c> holds examples for other programs.
    /// </summary>
    /// <param name="Hash">The SHA-256, as 64 lowercase hexadecimal characters.</param>
    /// <param name="FirstTicks">
    /// When the first judged note or typing section of the chart starts, in chart ticks, or 0 when it has none. The text
    /// counts its times from there, so two charts with one identity are this far apart.
    /// </param>
    /// <remarks>
    /// The text never writes a property that has its default. A kind of note or a property that is added later is therefore
    /// written only for the charts that use it, and every other chart keeps its identity. Whatever changes the text of a
    /// chart that already has one needs a new <see cref="Version"/>.
    /// </remarks>
    public sealed record NotesIdentity(string Hash, long FirstTicks)
    {
        /// <summary>
        /// The version of the calculation: the UTC date it was settled on, or <c>draft</c> while it can still change. It is
        /// part of the text, so identities of two versions never match.
        /// </summary>
        public const string Version = "draft";

        /// <summary>
        /// Works out the identity of <paramref name="chart"/>. Returns false with the reason, for logs and tests, when the
        /// chart holds something that no text can stand for.
        /// </summary>
        public static bool TryCompute(
            JudgedChart chart,
            [NotNullWhen(true)] out NotesIdentity? identity,
            [NotNullWhen(false)] out string? fault)
        {
            if (!TryWriteText(chart, out string? text, out long firstTicks, out fault))
            {
                identity = null;
                return false;
            }

            identity = new NotesIdentity(HashOf(text), firstTicks);
            return true;
        }

        /// <summary>The identity that <paramref name="text"/> stands for, so a text that was kept can be checked against its identity.</summary>
        internal static string HashOf(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

        /// <summary>The text whose SHA-256 is the identity. It is ASCII, and every line ends with a line feed.</summary>
        internal static bool TryWriteText(
            JudgedChart chart,
            [NotNullWhen(true)] out string? text,
            out long firstTicks,
            [NotNullWhen(false)] out string? fault)
        {
            ArgumentNullException.ThrowIfNull(chart);
            text = null;
            firstTicks = 0;

            KeymodeKey keymode = chart.Keymode;
            if (!keymode.IsValid)
            {
                fault = $"ERR_NOTES_IDENTITY_KEYMODE_INVALID: a chart cannot have {keymode.KeyCount} lanes in mode {(byte)keymode.Mode} with scratch mask 0x{keymode.ScratchMask:X}.";
                return false;
            }

            var notes = new JudgedNote[chart.Notes.Count];
            for (int i = 0; i < notes.Length; i++)
            {
                fault = FaultOf(chart.Notes[i], keymode);
                if (fault != null)
                {
                    fault = string.Create(CultureInfo.InvariantCulture, $"{fault} (note {i})");
                    return false;
                }
                notes[i] = AsJudged(chart.Notes[i], keymode.Mode);
            }
            Array.Sort(notes, CompareLines);

            // Only the keyboard is typed on. A section is here with the text and the end it is played with, and one that
            // cannot be typed is not here at all.
            IReadOnlyList<TickJudgePreparedTypingSection> sections = keymode.Mode == GameMode.Typing
                ? TickJudge.PrepareTypingSections(chart.TypingSections)
                : Array.Empty<TickJudgePreparedTypingSection>();
            foreach (TickJudgePreparedTypingSection section in sections)
            {
                if (IsChartTime(section.StartTicks) && IsChartTime(section.DeadlineTicks)) continue;
                fault = string.Create(CultureInfo.InvariantCulture,
                    $"ERR_NOTES_IDENTITY_TIME_OUT_OF_RANGE: a time is beyond {ChartTime.MaxMagnitudeTicks} ticks (typing section {section.SourceIndex})");
                return false;
            }

            firstTicks = (notes.Length, sections.Count) switch
            {
                (0, 0) => 0,
                (_, 0) => notes[0].StartTicks,
                (0, _) => sections[0].StartTicks,
                _ => Math.Min(notes[0].StartTicks, sections[0].StartTicks)
            };

            var lines = new StringBuilder(64 + 24 * notes.Length);
            lines.Append("openrt notes ").Append(Version).Append('\n');
            AppendLanes(lines, keymode);

            int nextSection = 0;
            foreach (JudgedNote note in notes)
            {
                // At one time the notes come first.
                while (nextSection < sections.Count && sections[nextSection].StartTicks < note.StartTicks)
                    AppendSection(lines, sections[nextSection++], firstTicks);
                AppendNote(lines, note, firstTicks);
            }
            while (nextSection < sections.Count)
                AppendSection(lines, sections[nextSection++], firstTicks);

            text = lines.ToString();
            fault = null;
            return true;
        }

        // A hold of no length is judged like any other: a press and a release, both at one time.
        private static string? FaultOf(in JudgedNote note, KeymodeKey keymode)
        {
            if ((uint)note.Lane >= (uint)keymode.KeyCount)
                return $"ERR_NOTES_IDENTITY_KEY_INVALID: {keymode.Label} has no such key";
            if (note.Kind > OrtmNoteKind.Mine)
                return $"ERR_NOTES_IDENTITY_KIND_UNKNOWN: {(byte)note.Kind} is no kind of note";
            if (!IsChartTime(note.StartTicks))
                return $"ERR_NOTES_IDENTITY_TIME_OUT_OF_RANGE: a time is beyond {ChartTime.MaxMagnitudeTicks} ticks";
            if (note.Kind != OrtmNoteKind.Hold)
                return null;
            if ((note.HoldFlags & ~(OrtmHoldFlags.CatchStart | OrtmHoldFlags.CatchEnd)) != 0)
                return $"ERR_NOTES_IDENTITY_KIND_UNKNOWN: {(byte)note.HoldFlags} is no kind of hold";
            if (!IsChartTime(note.EndTicks))
                return $"ERR_NOTES_IDENTITY_TIME_OUT_OF_RANGE: a time is beyond {ChartTime.MaxMagnitudeTicks} ticks";
            // The keyboard's judge measures the release from that end and Mania's from the start, so no one text fits it.
            return note.EndTicks < note.StartTicks
                ? "ERR_NOTES_IDENTITY_HOLD_ENDS_EARLY: a hold ends before it starts"
                : null;
        }

        private static bool IsChartTime(long ticks) => ticks is >= -ChartTime.MaxMagnitudeTicks and <= ChartTime.MaxMagnitudeTicks;

        // The keyboard has no mines: its judge takes one as a tap, and so does the import of a Rhythm Typer map.
        private static JudgedNote AsJudged(in JudgedNote note, GameMode mode) =>
            note.Kind == OrtmNoteKind.Mine && mode == GameMode.Typing ? note with { Kind = OrtmNoteKind.Tap } : note;

        // By start, lane, name of the kind and then property by property as they are written, by name and then by value: a
        // hold without catchEnd has a later name in that place, so it comes after one with it. Notes other than holds can
        // differ here in what is not written; their lines are equal, so any order of them gives one text.
        private static int CompareLines(JudgedNote a, JudgedNote b)
        {
            int order = a.StartTicks.CompareTo(b.StartTicks);
            if (order == 0) order = a.Lane.CompareTo(b.Lane);
            if (order == 0) order = string.CompareOrdinal(NameOf(a.Kind), NameOf(b.Kind));
            if (order == 0) order = b.HoldFlags.HasFlag(OrtmHoldFlags.CatchEnd).CompareTo(a.HoldFlags.HasFlag(OrtmHoldFlags.CatchEnd));
            if (order == 0) order = b.HoldFlags.HasFlag(OrtmHoldFlags.CatchStart).CompareTo(a.HoldFlags.HasFlag(OrtmHoldFlags.CatchStart));
            if (order == 0) order = a.EndTicks.CompareTo(b.EndTicks);
            return order;
        }

        private static string NameOf(OrtmNoteKind kind) => kind switch
        {
            OrtmNoteKind.Tap => "tap",
            OrtmNoteKind.Hold => "hold",
            OrtmNoteKind.Catch => "catch",
            OrtmNoteKind.Typing => "typed-tap",
            OrtmNoteKind.Mine => "mine",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "ERR_NOTES_IDENTITY_KIND_UNKNOWN: the kind has no name.")
        };

        private static void AppendLanes(StringBuilder lines, KeymodeKey keymode)
        {
            if (keymode.Mode == GameMode.Typing)
            {
                lines.Append("keyboard\n");
                return;
            }

            lines.Append("lanes");
            for (int lane = 0; lane < keymode.KeyCount; lane++)
                lines.Append(keymode.RoleOf(lane) == LaneRole.Scratch ? " scratch" : " key");
            lines.Append('\n');
        }

        private static void AppendNote(StringBuilder lines, in JudgedNote note, long firstTicks)
        {
            AppendNumber(lines, note.StartTicks - firstTicks);
            lines.Append(' ');
            AppendNumber(lines, note.Lane);
            lines.Append(' ').Append(NameOf(note.Kind));
            if (note.Kind == OrtmNoteKind.Hold)
            {
                if (note.HoldFlags.HasFlag(OrtmHoldFlags.CatchEnd)) lines.Append(" catchEnd=true");
                if (note.HoldFlags.HasFlag(OrtmHoldFlags.CatchStart)) lines.Append(" catchStart=true");
                lines.Append(" end=");
                AppendNumber(lines, note.EndTicks - firstTicks);
            }
            lines.Append('\n');
        }

        // The length stands before the text, because the text can hold anything a line is made of but a line feed.
        private static void AppendSection(StringBuilder lines, in TickJudgePreparedTypingSection section, long firstTicks)
        {
            AppendNumber(lines, section.StartTicks - firstTicks);
            lines.Append(" typing end=");
            AppendNumber(lines, section.DeadlineTicks - firstTicks);
            lines.Append(" text=");
            AppendNumber(lines, section.Text.Length);
            lines.Append(':').Append(section.Text).Append('\n');
        }

        private static void AppendNumber(StringBuilder lines, long number) => lines.Append(CultureInfo.InvariantCulture, $"{number}");
    }
}
