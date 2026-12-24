using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenRT.Configuration
{
    /// <summary>What an import did with one setting of a Rhythm Typer export.</summary>
    public enum ImportOutcome
    {
        /// <summary>The value was taken as it is.</summary>
        Applied,

        /// <summary>The value was taken in another unit or form; the entry's detail shows both (for example "0.42 s -> 420 ms").</summary>
        Converted,

        /// <summary>The setting is not imported; <see cref="ImportReportEntry.Reason"/> says why.</summary>
        Ignored,

        /// <summary>
        /// The value is out of the game's own range or of the wrong type. The game's import drops such a value without
        /// clamping it, and so does this one: the player's current setting stays.
        /// </summary>
        Invalid,

        /// <summary>The setting names something this installation does not have (a skin or a layout), so it is not applied.</summary>
        Missing,

        /// <summary>The setting is valid but could not be applied (for example the skin folder could not be written).</summary>
        Failed,
    }

    /// <summary>Why an <see cref="ImportOutcome.Ignored"/> setting is not imported.</summary>
    public enum IgnoreReason
    {
        /// <summary>It only matters to the online service (leaderboards, presence, shared offsets).</summary>
        OnlineOnly,

        /// <summary>The live game never reads it, so it changes nothing there either.</summary>
        NoEffectInGame,

        /// <summary>A key the live game has removed; an older export can still carry it.</summary>
        OlderGameVersion,

        /// <summary>The game uses it but OpenRT has no matching feature yet.</summary>
        NotSupportedYet,

        /// <summary>It belongs to the web app, the editor or the interface and has no counterpart here.</summary>
        NotApplicable,

        /// <summary>The key is not part of the game's settings; the game's own import drops it too.</summary>
        Unknown,
    }

    /// <summary>
    /// One line of an import report. <see cref="Path"/> is the setting's place in the export ("game.approachRate");
    /// <see cref="Reason"/> is set only for <see cref="ImportOutcome.Ignored"/>; <see cref="Detail"/> says what happened or
    /// shows the value before and after, and may be <see cref="ImportDetail.None"/> for a plainly applied value.
    /// </summary>
    public sealed record ImportReportEntry(string Path, ImportOutcome Outcome, IgnoreReason? Reason, ImportDetail Detail);

    /// <summary>
    /// A per-setting account of an import, in the order the export lists its settings. Immutable: <c>With</c> returns a
    /// changed copy.
    /// </summary>
    public sealed class ImportReport
    {
        public static ImportReport Empty { get; } = new(Array.Empty<ImportReportEntry>());

        public IReadOnlyList<ImportReportEntry> Entries { get; }

        public ImportReport(IReadOnlyList<ImportReportEntry> entries)
        {
            Entries = entries;
        }

        /// <summary>How many entries have <paramref name="outcome"/>.</summary>
        public int Count(ImportOutcome outcome) => Entries.Count(e => e.Outcome == outcome);

        /// <summary>The entry for <paramref name="path"/>, or null when the export did not mention it.</summary>
        public ImportReportEntry? Find(string path) => Entries.FirstOrDefault(e => string.Equals(e.Path, path, StringComparison.Ordinal));

        /// <summary>The entries with <paramref name="outcome"/>, in report order.</summary>
        public IEnumerable<ImportReportEntry> Where(ImportOutcome outcome) => Entries.Where(e => e.Outcome == outcome);

        /// <summary>A copy in which the entry with the same path as <paramref name="entry"/> is replaced, or which ends with it when there is none.</summary>
        public ImportReport With(ImportReportEntry entry)
        {
            var list = Entries.ToList();
            int index = list.FindIndex(e => string.Equals(e.Path, entry.Path, StringComparison.Ordinal));
            if (index >= 0) list[index] = entry;
            else list.Add(entry);
            return new ImportReport(list);
        }
    }
}
