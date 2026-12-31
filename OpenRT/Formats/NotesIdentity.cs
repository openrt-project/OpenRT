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
    /// The identity of a chart made only from what is judged: the SHA-256 of a plain text that lists the number of lanes, the
    /// notes and the typing sections. <c>docs/formats/notes-identity.md</c> gives the text, and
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
        public const string Version = "2026-12-31";

        /// <summary>How long the hash is in bytes.</summary>
        public const int DigestByteLength = SHA256.HashSizeInBytes;

        /// <summary>How long the hash is as text.</summary>
        public const int HexLength = 2 * DigestByteLength;

        /// <summary>Whether <paramref name="hex"/> is written as the hash of an identity: 64 lowercase hexadecimal characters.</summary>
        public static bool IsValidHex([NotNullWhen(true)] string? hex) =>
            hex is { Length: HexLength } && !hex.AsSpan().ContainsAnyExcept("0123456789abcdef");

        /// <summary>
        /// Gives a chart of a package or an importer the identity of its notes, or none (an empty
        /// <see cref="OrtmChart.ChartHash"/>) when no text can stand for them.
        /// </summary>
        public static void Give(OrtmChart chart)
        {
            ArgumentNullException.ThrowIfNull(chart);
            TryCompute(JudgedChart.From(chart.Play), out NotesIdentity? identity, out _);
            chart.ChartHash = identity?.Hash ?? "";
            chart.FirstTicks = identity?.FirstTicks ?? 0;
        }

        /// <summary>
        /// Gives a chart whose notes were just read the identity of these notes and the order they are judged in, or none
        /// (<see cref="BeatmapDifficulty.HasNoIdentity"/>), whatever identity it had before.
        /// </summary>
        public static void Give(BeatmapDifficulty difficulty)
        {
            ArgumentNullException.ThrowIfNull(difficulty);
            var chart = JudgedChart.From(difficulty);
            TryCompute(chart, out NotesIdentity? identity, out _);
            difficulty.ChartHash = identity?.Hash ?? "";
            difficulty.FirstTicks = identity?.FirstTicks ?? 0;
            difficulty.HasNoIdentity = identity == null;
            int[]? ranks = RanksOf(chart);
            for (int i = 0; i < difficulty.Notes.Count; i++)
                difficulty.Notes[i].JudgingRank = ranks?[i] ?? 0;
        }

        /// <summary>
        /// The hash that <paramref name="difficulty"/> has, or null when it has none. A loaded chart that was never given an
        /// identity gets it here; a copy of a chart with mods keeps the identity of the chart, and so does one without any.
        /// </summary>
        public static string? Resolve(BeatmapDifficulty difficulty)
        {
            ArgumentNullException.ThrowIfNull(difficulty);
            if (!IsValidHex(difficulty.ChartHash) && difficulty.IsLoaded && !difficulty.HasNoIdentity) Give(difficulty);
            return IsValidHex(difficulty.ChartHash) ? difficulty.ChartHash : null;
        }

        /// <summary>
        /// Works out the identity of <paramref name="chart"/>. Returns false with the reason, for logs and tests, when the
        /// chart holds something that no text can stand for.
        /// </summary>
        public static bool TryCompute(
            JudgedChart chart,
            [NotNullWhen(true)] out NotesIdentity? identity,
            [NotNullWhen(false)] out string? fault)
        {
            if (!TryWriteLines(chart, out StringBuilder? lines, out long firstTicks, out fault))
            {
                identity = null;
                return false;
            }

            identity = new NotesIdentity(HashOf(lines), firstTicks);
            return true;
        }

        /// <summary>
        /// The place of each note in the text, by its position in the chart: the order in which a judge takes notes that their
        /// times do not tell apart (<see cref="JudgingOrder"/>). Notes with equal lines keep the order of the chart. Null when
        /// the chart lists its notes in this order already, or when it has no identity: it then keeps its order throughout.
        /// </summary>
        internal static int[]? RanksOf(JudgedChart chart)
        {
            ArgumentNullException.ThrowIfNull(chart);
            if (FaultOf(chart) != null) return null;
            IReadOnlyList<JudgedNote> notes = chart.Notes;
            bool isInOrder = true;
            for (int i = 1; i < notes.Count && isInOrder; i++) isInOrder = CompareLines(notes[i - 1], notes[i]) <= 0;
            if (isInOrder) return null;

            var order = new int[notes.Count];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, (a, b) => CompareLines(notes[a], notes[b]) is int line && line != 0 ? line : a.CompareTo(b));
            var ranks = new int[order.Length];
            for (int i = 0; i < order.Length; i++) ranks[order[i]] = i;
            return ranks;
        }

        /// <summary>The text whose SHA-256 is the identity. It is ASCII, and every line ends with a line feed.</summary>
        internal static bool TryWriteText(
            JudgedChart chart,
            [NotNullWhen(true)] out string? text,
            out long firstTicks,
            [NotNullWhen(false)] out string? fault)
        {
            if (!TryWriteLines(chart, out StringBuilder? lines, out firstTicks, out fault))
            {
                text = null;
                return false;
            }

            text = lines.ToString();
            return true;
        }

        /// <summary>The identity that <paramref name="text"/> stands for, so a text that was kept can be checked against its identity.</summary>
        internal static string HashOf(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

        // Piece by piece, because the whole text of a large chart takes tens of megabytes.
        private static string HashOf(StringBuilder lines)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Span<byte> bytes = stackalloc byte[1024];
            foreach (ReadOnlyMemory<char> chunk in lines.GetChunks())
            {
                for (ReadOnlySpan<char> rest = chunk.Span; !rest.IsEmpty; rest = rest[Math.Min(rest.Length, bytes.Length)..])
                    hash.AppendData(bytes[..Encoding.ASCII.GetBytes(rest[..Math.Min(rest.Length, bytes.Length)], bytes)]);
            }
            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }

        private static bool TryWriteLines(
            JudgedChart chart,
            [NotNullWhen(true)] out StringBuilder? lines,
            out long firstTicks,
            [NotNullWhen(false)] out string? fault)
        {
            ArgumentNullException.ThrowIfNull(chart);
            lines = null;
            firstTicks = 0;
            fault = FaultOf(chart);
            if (fault != null) return false;

            var notes = new JudgedNote[chart.Notes.Count];
            for (int i = 0; i < notes.Length; i++) notes[i] = chart.Notes[i];
            Array.Sort(notes, CompareLines);

            // Only the keyboard is typed on. A section is here with the text and the end it is played with, and one that
            // cannot be typed is not here at all.
            bool isKeyboard = chart.Mode == GameMode.Typing;
            IReadOnlyList<TickJudgePreparedTypingSection> sections = isKeyboard
                ? TickJudge.PrepareTypingSections(chart.TypingSections)
                : Array.Empty<TickJudgePreparedTypingSection>();

            firstTicks = (notes.Length, sections.Count) switch
            {
                (0, 0) => 0,
                (_, 0) => notes[0].StartTicks,
                (0, _) => sections[0].StartTicks,
                _ => Math.Min(notes[0].StartTicks, sections[0].StartTicks)
            };

            lines = new StringBuilder();
            lines.Append("openrt notes ").Append(Version).Append('\n');
            if (isKeyboard) lines.Append("keyboard\n");
            else lines.Append(CultureInfo.InvariantCulture, $"lanes {chart.KeyCount}\n");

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

            fault = null;
            return true;
        }

        private static string TimeOutOfRange =>
            string.Create(CultureInfo.InvariantCulture, $"ERR_NOTES_IDENTITY_TIME_OUT_OF_RANGE: a time is beyond {ChartTime.MaxMagnitudeTicks} ticks");

        // Why no text can stand for the chart, or null: a chart has an identity exactly when nothing is wrong here.
        private static string? FaultOf(JudgedChart chart)
        {
            bool isKeyboard = chart.Mode == GameMode.Typing;
            if (isKeyboard ? chart.KeyCount != FormatKeys.KeyCount : chart.Mode != GameMode.Vsrg || !FormatKeys.IsValidVsrgKeyCount(chart.KeyCount))
                return $"ERR_NOTES_IDENTITY_KEYMODE_INVALID: mode {(byte)chart.Mode} has no charts of {chart.KeyCount} keys.";
            if (chart.HasUnknownPlayData)
                return "ERR_NOTES_IDENTITY_PLAY_DATA_UNKNOWN: the play data of the chart has a key this version does not know.";

            for (int i = 0; i < chart.Notes.Count; i++)
            {
                if (FaultOf(chart.Notes[i], chart) is { } fault) return string.Create(CultureInfo.InvariantCulture, $"{fault} (note {i})");
            }

            // All of them, also those that are never played: one with a broken time would still end the section before it.
            for (int i = 0; isKeyboard && i < chart.TypingSections.Count; i++)
            {
                if (!IsChartTime(chart.TypingSections[i].StartTicks) || !IsChartTime(chart.TypingSections[i].EndTicks))
                    return string.Create(CultureInfo.InvariantCulture, $"{TimeOutOfRange} (typing section {i})");
            }
            return null;
        }

        // The end of a note without a length and the flags of a note that is no hold mean nothing, so they are not looked at.
        // A hold or a roll of no length is judged like any other: its start and its end, both at one time.
        private static string? FaultOf(in JudgedNote note, JudgedChart chart)
        {
            if ((uint)note.Lane >= (uint)chart.KeyCount)
                return $"ERR_NOTES_IDENTITY_KEY_INVALID: {new KeymodeKey(chart.Mode, chart.KeyCount).Label} has no such key";
            // The keyboard has no mines, and its rulesets do not agree on one: some take it as a tap, others as a mine. It has
            // no rolls either.
            if (note.Kind > OrtmNoteKind.Roll || (note.Kind is OrtmNoteKind.Mine or OrtmNoteKind.Roll && chart.Mode == GameMode.Typing))
                return $"ERR_NOTES_IDENTITY_KIND_UNKNOWN: {new KeymodeKey(chart.Mode, chart.KeyCount).Label} has no note of kind {(byte)note.Kind}";
            if (!IsChartTime(note.StartTicks))
                return TimeOutOfRange;
            if (!HasEnd(note.Kind))
                return null;
            if (note.Kind == OrtmNoteKind.Hold && (note.HoldFlags & ~(OrtmHoldFlags.CatchStart | OrtmHoldFlags.CatchEnd)) != 0)
                return $"ERR_NOTES_IDENTITY_KIND_UNKNOWN: {(byte)note.HoldFlags} is no kind of hold";
            if (!IsChartTime(note.EndTicks))
                return TimeOutOfRange;
            // No text holds an end before its start.
            return note.EndTicks < note.StartTicks
                ? $"ERR_NOTES_IDENTITY_HOLD_ENDS_EARLY: a {NameOf(note.Kind)} ends before it starts"
                : null;
        }

        private static bool IsChartTime(long ticks) => ticks is >= -ChartTime.MaxMagnitudeTicks and <= ChartTime.MaxMagnitudeTicks;

        // By start, lane, name of the kind and then property by property as they are written, by name and then by value: a
        // hold without catchEnd has a later name in that place, so it comes after one with it. What is not written is not
        // compared (the flags of a roll, the end of a note without one): notes whose lines are equal are equal here, and keep
        // the order of the chart.
        private static int CompareLines(JudgedNote a, JudgedNote b)
        {
            int order = a.StartTicks.CompareTo(b.StartTicks);
            if (order == 0) order = a.Lane.CompareTo(b.Lane);
            if (order == 0) order = string.CompareOrdinal(NameOf(a.Kind), NameOf(b.Kind));
            if (order != 0 || !HasEnd(a.Kind)) return order;
            if (a.Kind == OrtmNoteKind.Hold)
            {
                order = b.HoldFlags.HasFlag(OrtmHoldFlags.CatchEnd).CompareTo(a.HoldFlags.HasFlag(OrtmHoldFlags.CatchEnd));
                if (order == 0) order = b.HoldFlags.HasFlag(OrtmHoldFlags.CatchStart).CompareTo(a.HoldFlags.HasFlag(OrtmHoldFlags.CatchStart));
            }
            if (order == 0) order = a.EndTicks.CompareTo(b.EndTicks);
            return order;
        }

        // Whether a note of this kind has an end in its line. The check, the order and the text all ask here, and a kind
        // that is not in the list fails instead of losing its end.
        private static bool HasEnd(OrtmNoteKind kind) => kind switch
        {
            OrtmNoteKind.Hold or OrtmNoteKind.Roll => true,
            OrtmNoteKind.Tap or OrtmNoteKind.Catch or OrtmNoteKind.Typing or OrtmNoteKind.Mine => false,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "ERR_NOTES_IDENTITY_KIND_UNKNOWN: it is not said whether the kind has an end.")
        };

        private static string NameOf(OrtmNoteKind kind) => kind switch
        {
            OrtmNoteKind.Tap => "tap",
            OrtmNoteKind.Hold => "hold",
            OrtmNoteKind.Catch => "catch",
            OrtmNoteKind.Typing => "typed-tap",
            OrtmNoteKind.Mine => "mine",
            OrtmNoteKind.Roll => "roll",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "ERR_NOTES_IDENTITY_KIND_UNKNOWN: the kind has no name.")
        };

        private static void AppendNote(StringBuilder lines, in JudgedNote note, long firstTicks)
        {
            AppendNumber(lines, note.StartTicks - firstTicks);
            lines.Append(' ');
            AppendNumber(lines, note.Lane);
            lines.Append(' ').Append(NameOf(note.Kind));
            if (HasEnd(note.Kind))
            {
                bool hold = note.Kind == OrtmNoteKind.Hold;
                if (hold && note.HoldFlags.HasFlag(OrtmHoldFlags.CatchEnd)) lines.Append(" catchEnd=true");
                if (hold && note.HoldFlags.HasFlag(OrtmHoldFlags.CatchStart)) lines.Append(" catchStart=true");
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
