using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Rating
{
    /// <summary>
    /// One value for everything a rating can read of a chart and the chart's identity leaves out: the overall difficulty, the
    /// tempo, the times in the song, the order of the notes and typing sections, the scratch lanes and the halves. Charts with
    /// one identity can have different ratings; charts with one identity and one of these values have the same.
    /// <c>docs/formats/README.md</c> gives the bytes it is made of.
    /// </summary>
    public static class RatingHash
    {
        /// <summary>How long the value is as text: the first 16 bytes of a SHA-256.</summary>
        public const int HexLength = 32;

        private const int ChartBytes = 17;
        private const int CountBytes = 4;
        private const int PointBytes = 20;
        private const int NoteBytes = 19;
        private const int SectionBytes = 20;

        // Stands for the end of a hold whose file gives its length instead. No chart time is this early.
        private const long NoStatedEnd = long.MinValue;

        /// <summary>The value for a loaded chart, whose timing is its own override when present else <paramref name="meta"/>; empty for a chart without an identity.</summary>
        public static string Of(BeatmapDifficulty difficulty, BeatmapMeta meta)
        {
            ArgumentNullException.ThrowIfNull(difficulty);
            ArgumentNullException.ThrowIfNull(meta);
            if (!NotesIdentity.IsValidHex(difficulty.ChartHash)) return "";
            List<SnapTimingPoint> timing = difficulty.ChartTimingPoints is { Count: > 0 } own
                ? Snaps.TimingFromPoints(own)
                : Snaps.TimingFromMeta(meta);
            return Of(AsRated(difficulty), difficulty.OverallDifficulty, timing, difficulty.ScratchMask, difficulty.TwoHalves);
        }

        /// <summary>
        /// Compact 32-character lowercase hex hash of the chart's timing points (<see cref="Snaps.TimingFromMeta"/>),
        /// used to detect tempo or timing-point changes on cached chart ratings. Returns empty when <paramref name="meta"/>
        /// is null or any timing value is non-finite.
        /// </summary>
        public static string TimingOf(BeatmapMeta? meta)
        {
            Span<byte> digest = stackalloc byte[HexLength / 2];
            return TryWriteTimingDigest(meta, digest) ? Convert.ToHexStringLower(digest) : "";
        }

        /// <summary>
        /// Compact 32-character lowercase hex hash of an explicit timing-point list (<see cref="Snaps.TimingFromPoints"/>).
        /// Returns empty when <paramref name="points"/> is null or any timing value is non-finite.
        /// </summary>
        public static string TimingOf(IReadOnlyList<TimingPoint>? points)
        {
            Span<byte> digest = stackalloc byte[HexLength / 2];
            return TryWriteTimingDigest(points, digest) ? Convert.ToHexStringLower(digest) : "";
        }

        /// <summary>
        /// Writes the 16-byte timing digest of <paramref name="meta"/> into <paramref name="destination16"/> without
        /// allocating a hex string. Returns false when <paramref name="meta"/> is null or contains non-finite values.
        /// </summary>
        internal static bool TryWriteTimingDigest(BeatmapMeta? meta, Span<byte> destination16)
        {
            if (meta == null || !double.IsFinite(meta.Bpm) || destination16.Length < HexLength / 2)
                return false;
            return TryWriteTimingDigest(Snaps.TimingFromMeta(meta), destination16);
        }

        /// <summary>
        /// Writes the 16-byte timing digest of <paramref name="points"/> into <paramref name="destination16"/> without
        /// allocating a hex string. Returns false when <paramref name="points"/> is null or contains non-finite values.
        /// </summary>
        internal static bool TryWriteTimingDigest(IReadOnlyList<TimingPoint>? points, Span<byte> destination16)
        {
            if (points == null || destination16.Length < HexLength / 2)
                return false;
            return TryWriteTimingDigest(Snaps.TimingFromPoints(points), destination16);
        }

        private static bool TryWriteTimingDigest(List<SnapTimingPoint> timing, Span<byte> destination16)
        {
            for (int i = 0; i < timing.Count; i++)
            {
                if (!double.IsFinite(timing[i].TimeSeconds) || !double.IsFinite(timing[i].Bpm))
                    return false;
            }

            int length = CountBytes + (timing.Count * PointBytes);
            byte[]? rented = length > 512 ? ArrayPool<byte>.Shared.Rent(length) : null;
            Span<byte> buffer = rented != null ? rented.AsSpan(0, length) : stackalloc byte[length];
            try
            {
                Span<byte> rest = buffer;
                BinaryPrimitives.WriteInt32BigEndian(rest, timing.Count);
                rest = rest[CountBytes..];
                foreach (SnapTimingPoint point in timing)
                {
                    BinaryPrimitives.WriteDoubleBigEndian(rest, NormalizeZero(point.TimeSeconds));
                    BinaryPrimitives.WriteDoubleBigEndian(rest[8..], NormalizeZero(point.Bpm));
                    BinaryPrimitives.WriteInt32BigEndian(rest[16..], point.BeatUnit);
                    rest = rest[PointBytes..];
                }

                Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
                SHA256.HashData(buffer, digest);
                digest[..(HexLength / 2)].CopyTo(destination16);
                return true;
            }
            finally
            {
                if (rented != null)
                    ArrayPool<byte>.Shared.Return(rented);
            }
        }

        // RhythmTyper's formulas read the end that a file states and work none out from a length, so the same hold written the
        // other way can have another rating.
        private static JudgedChart AsRated(BeatmapDifficulty difficulty)
        {
            JudgedChart chart = JudgedChart.From(difficulty);
            if (difficulty.Mode != GameMode.Typing || !difficulty.Notes.Exists(note => note.Type == NoteType.Hold && note.EndTime == null)) return chart;
            return chart with { Notes = chart.Notes.Select((note, i) => difficulty.Notes[i].EndTime == null ? note with { EndTicks = NoStatedEnd } : note).ToList() };
        }

        /// <summary>The value for a chart of a package or an importer, whose timing is its own override when present else <paramref name="meta"/>.</summary>
        public static string Of(OrtmChart chart, BeatmapMeta meta)
        {
            ArgumentNullException.ThrowIfNull(chart);
            ArgumentNullException.ThrowIfNull(meta);
            if (!NotesIdentity.IsValidHex(chart.ChartHash)) return "";
            bool isLanes = chart.Mode == GameMode.Vsrg;
            List<SnapTimingPoint> timing = chart.TimingPoints is { Count: > 0 } own
                ? Snaps.TimingFromPoints(OrtmPackage.BuildBeatmapTimingPoints(own))
                : Snaps.TimingFromMeta(meta);
            return Of(JudgedChart.From(chart.Play), chart.OverallDifficulty, timing, isLanes ? chart.ScratchMask | chart.LayoutScratchMask : 0UL, isLanes && chart.TwoHalves);
        }

        private static string Of(JudgedChart chart, double overallDifficulty, List<SnapTimingPoint> timing, ulong scratchMask, bool twoHalves)
        {
            ArgumentNullException.ThrowIfNull(timing);
            int length = ChartBytes + (3 * CountBytes) + (timing.Count * PointBytes) + (chart.Notes.Count * NoteBytes);
            foreach (TickJudgeTypingSection section in chart.TypingSections)
                length = checked(length + SectionBytes + Encoding.UTF8.GetByteCount(section.Text ?? ""));

            // One buffer for the whole chart: a library is listed chart by chart, and a call for each note would cost more
            // than the hash.
            byte[] buffer = ArrayPool<byte>.Shared.Rent(length);
            try
            {
                Span<byte> rest = buffer;
                BinaryPrimitives.WriteDoubleBigEndian(rest, overallDifficulty);
                BinaryPrimitives.WriteUInt64BigEndian(rest[8..], scratchMask);
                rest[16] = twoHalves ? (byte)2 : (byte)1;
                rest = rest[ChartBytes..];

                BinaryPrimitives.WriteInt32BigEndian(rest, timing.Count);
                rest = rest[CountBytes..];
                foreach (SnapTimingPoint point in timing)
                {
                    BinaryPrimitives.WriteDoubleBigEndian(rest, NormalizeZero(point.TimeSeconds));
                    BinaryPrimitives.WriteDoubleBigEndian(rest[8..], NormalizeZero(point.Bpm));
                    BinaryPrimitives.WriteInt32BigEndian(rest[16..], point.BeatUnit);
                    rest = rest[PointBytes..];
                }

                BinaryPrimitives.WriteInt32BigEndian(rest, chart.Notes.Count);
                rest = rest[CountBytes..];
                foreach (JudgedNote note in ByStart(chart.Notes))
                {
                    bool hasLength = note.Kind.HasLength();
                    bool isHold = note.Kind == OrtmNoteKind.Hold;
                    BinaryPrimitives.WriteInt64BigEndian(rest, note.StartTicks);
                    BinaryPrimitives.WriteInt64BigEndian(rest[8..], hasLength ? note.EndTicks : note.StartTicks);
                    rest[16] = (byte)note.Lane;
                    rest[17] = (byte)note.Kind;
                    rest[18] = isHold ? (byte)note.HoldFlags : (byte)0;
                    rest = rest[NoteBytes..];
                }

                BinaryPrimitives.WriteInt32BigEndian(rest, chart.TypingSections.Count);
                rest = rest[CountBytes..];
                foreach (TickJudgeTypingSection section in chart.TypingSections)
                {
                    int textBytes = Encoding.UTF8.GetBytes(section.Text ?? "", rest[SectionBytes..]);
                    BinaryPrimitives.WriteInt64BigEndian(rest, section.StartTicks);
                    BinaryPrimitives.WriteInt64BigEndian(rest[8..], section.EndTicks);
                    BinaryPrimitives.WriteInt32BigEndian(rest[16..], textBytes);
                    rest = rest[(SectionBytes + textBytes)..];
                }

                Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
                SHA256.HashData(buffer.AsSpan(0, length), digest);
                return Convert.ToHexStringLower(digest[..(HexLength / 2)]);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        private static double NormalizeZero(double value) => value == 0.0 ? 0.0 : value;

        // A chart is rated with its notes by start, and those at one time in the order of its file.
        private static IEnumerable<JudgedNote> ByStart(IReadOnlyList<JudgedNote> notes)
        {
            for (int i = 1; i < notes.Count; i++)
            {
                if (notes[i].StartTicks < notes[i - 1].StartTicks) return notes.OrderBy(note => note.StartTicks);
            }
            return notes;
        }
    }
}
