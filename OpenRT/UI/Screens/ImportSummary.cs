using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Notifications;

namespace OpenRT.UI.Screens
{
    /// <summary>One line of an import report as the settings screen lists it. Its words are those in use when it is read.</summary>
    public sealed record ImportEntryView(string Path, ImportOutcome Kind, ImportDetail Explanation)
    {
        /// <summary>The setting in a player's words; the line shows this instead of <see cref="Path"/>.</summary>
        public string Name => ImportWords.Name(Path);

        /// <summary>The outcome in a word or two.</summary>
        public string Outcome => ImportWords.Outcome(Kind);

        public string Detail => ImportWords.Detail(Explanation);
    }

    /// <summary>What the Import section shows after a file was chosen: a headline, a count per outcome and the report's lines.</summary>
    public sealed record ImportSummaryView(bool Failed, IReadOnlyList<(ImportOutcome Kind, int Count)> Tallies, IReadOnlyList<ImportEntryView> Entries)
    {
        public string Headline => Failed ? Texts.Import.SettingsFileUnrecognized() : Texts.Import.SettingsReadFinished();

        public IReadOnlyList<(string Label, int Count)> Counts => Tallies.Select(t => (ImportWords.Outcome(t.Kind), t.Count)).ToList();
    }

    /// <summary>
    /// What a Rhythm Typer skin sets that OpenRT does not show or play, told to the player who adds it. The skin's files
    /// keep all of it, so an export gives it back.
    /// </summary>
    public static class SkinImportSummary
    {
        // Long enough to read a few sentences.
        private const double ShownMs = 9000.0;

        private static readonly string[] SingleKeyColourTables = { "keyColors", "keyPressedColors", "keyBorderColors", "keyLabelColors" };

        private static readonly string[] ColourTables =
            SingleKeyColourTables.Concat(new[] { "keyApproachCircles", "keyHoldNotes", "keyHoldNotesActive" }).ToArray();

        /// <summary>One sentence per thing left out of <paramref name="skin"/>, a skin file's document; empty when nothing is.</summary>
        public static IReadOnlyList<string> Notes(JObject skin)
        {
            ArgumentNullException.ThrowIfNull(skin);
            var notes = new List<string>();

            var unused = new List<string>();
            if (HasEntries(skin["keys"])) unused.Add(Texts.Import.SkinPartKeys());
            if (HasEntries(skin["judgments"])) unused.Add(Texts.Import.SkinPartJudgments());
            if (HasEntries(skin["sounds"]) || HasEntries(skin["hitsounds"])) unused.Add(Texts.Import.SkinPartAudio());
            if (unused.Count > 0) notes.Add(Texts.Import.SkinFilesUnused(Listed(unused)));

            if (skin["colors"] is not JObject colours) return notes;

            if (HasEntries(colours["keyHoverColors"]) || colours["keyHoverColor"] != null || colours["keyLabelHoverColor"] != null)
                notes.Add(Texts.Import.SkinHoverUnused());
            if (colours["keyColor"] is { Type: not JTokenType.Null } && HasSingleKeyColours(colours))
                notes.Add(Texts.Import.SkinSingleColorsUnused());
            if (colours["simultaneousNoteGlowColor"] is { Type: not JTokenType.Null } glow && IsReadableColour(glow)
                && !SameColour(glow, colours["simultaneousNoteColor"]))
                notes.Add(Texts.Import.SkinChordGlowUnused());
            if (HasUnreadableColour(colours))
                notes.Add(Texts.Import.SkinColorsUnreadable());
            return notes;
        }

        /// <summary>
        /// Posts what the skin in <paramref name="folder"/> has that is not used. Nothing is posted for a skin that is used
        /// whole, or for one that is no folder with a readable skin file.
        /// </summary>
        public static void Post(NotificationOverlay toasts, string? folder)
        {
            ArgumentNullException.ThrowIfNull(toasts);
            if (folder == null || !Directory.Exists(folder)) return;
            IReadOnlyList<string> notes;
            try
            {
                notes = Notes(SkinFile.ReadDocument(folder));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Console.WriteLine($"[WARN] ERR_SKIN_IMPORT_SUMMARY_UNREADABLE: {folder}: {ex.Message}");
                return;
            }
            if (notes.Count > 0) toasts.Post(Texts.Import.SkinLeftoversTitle(), string.Join(" ", notes), ToastType.Info, ShownMs);
        }

        private static bool HasEntries(JToken? token) => token is JObject { Count: > 0 };

        private static string Listed(IReadOnlyList<string> items) =>
            items.Count == 1 ? items[0] : Texts.Import.ListLastPair(string.Join(", ", items.Take(items.Count - 1)), items[^1]);

        // An entry that repeats keyColor is what an export writes for a key without a color of its own.
        private static bool HasSingleKeyColours(JObject colours) =>
            SingleKeyColourTables.Any(table => colours[table] is JObject entries && entries.Properties().Any(entry =>
                table != "keyColors" || !SameColour(entry.Value, colours["keyColor"])));

        private static bool SameColour(JToken colour, JToken? other) =>
            other != null && IsReadableColour(colour) && IsReadableColour(other)
            && HexColour.SameShade(Colour4.FromObject(Plain(colour), Colour4.White), Colour4.FromObject(Plain(other), Colour4.White));

        // The casts keep a text a string: JToken converts from string, which would turn it back into a token.
        private static object? Plain(JToken token) => token.Type == JTokenType.String ? (object?)token.Value<string>() : (object)token;

        private static bool HasUnreadableColour(JObject colours)
        {
            foreach (var property in colours.Properties())
            {
                if (ColourTables.Contains(property.Name))
                {
                    if (property.Value is JObject entries && entries.Properties().Any(entry => !IsReadableColour(entry.Value))) return true;
                }
                else if (property.Name.EndsWith("Color", StringComparison.Ordinal) || property.Name is "border" or "label" or "approachCircle" or "holdNote" or "holdNoteActive")
                {
                    if (!IsReadableColour(property.Value)) return true;
                }
            }
            return false;
        }

        // The forms Colour4.FromObject reads; anything else draws as white.
        private static bool IsReadableColour(JToken token)
        {
            if (token.Type == JTokenType.Null) return true;
            if (token is JObject channels)
                return new[] { "r", "g", "b", "a" }.All(name => channels[name] is not { } value || value.Type is JTokenType.Integer or JTokenType.Float);
            if (token.Type != JTokenType.String) return false;
            string text = token.Value<string>()!.Trim();
            if (text.StartsWith("rgb", StringComparison.OrdinalIgnoreCase)) return true;
            string digits = text.TrimStart('#');
            return digits.Length is 3 or 6 or 8 && digits.All(Uri.IsHexDigit);
        }
    }

    /// <summary>Turns the result of reading a Rhythm Typer settings file into what the Import section shows.</summary>
    public static class ImportSummary
    {
        /// <summary>The summary of a report: every outcome counted (zero included), in the order of <see cref="ImportOutcome"/>, and every entry in report order.</summary>
        public static ImportSummaryView Of(ImportReport report)
        {
            var tallies = System.Enum.GetValues<ImportOutcome>().Select(o => (o, report.Count(o))).ToList();
            var entries = report.Entries.Select(e => new ImportEntryView(e.Path, e.Outcome, e.Detail)).ToList();
            return new ImportSummaryView(false, tallies, entries);
        }

        /// <summary>The summary of a file that is not a settings export: a failed card without counts or entries.</summary>
        public static ImportSummaryView NotAnExport() =>
            new(true, new List<(ImportOutcome, int)>(), new List<ImportEntryView>());
    }

    /// <summary>The words of an import report.</summary>
    public static class ImportWords
    {
        /// <summary>What a player calls the setting an export keeps at <paramref name="path"/>.</summary>
        public static string Name(string path) => RtSettingsSchema.Canonical(path) switch
        {
            // The game's settings screen words these otherwise, so the report has texts of its own for them.
            "visual.approachRate" => Texts.Import.DetailLeadSetting(),
            "visual.noteFadeInDuration" => Texts.Import.DetailAppearingSetting(),
            "visual.noteFadeDuration" => Texts.Import.DetailVanishingSetting(),
            _ => RtSettingsSchema.NameOf(path)
        };

        public static string Outcome(ImportOutcome outcome) => outcome switch
        {
            ImportOutcome.Applied => Texts.Import.ResultTaken(),
            ImportOutcome.Converted => Texts.Import.ResultReshaped(),
            ImportOutcome.Ignored => Texts.Import.ResultSkipped(),
            ImportOutcome.Invalid => Texts.Import.ResultRejected(),
            ImportOutcome.Missing => Texts.Import.ResultAbsent(),
            ImportOutcome.Failed => Texts.Import.ResultUnsaved(),
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "ERR_IMPORT_OUTCOME_UNWORDED")
        };

        /// <summary>The explanation of a report line; empty when there is nothing to add.</summary>
        public static string Detail(ImportDetail detail)
        {
            ArgumentNullException.ThrowIfNull(detail);
            return detail.Note switch
            {
                ImportNote.None => "",
                ImportNote.SettingRemoved => Texts.Import.DetailSettingRemoved(),
                ImportNote.SettingInert => Texts.Import.DetailSettingInert(),
                ImportNote.SettingUnknown => Texts.Import.DetailSettingUnknown(),
                ImportNote.FeatureAbsent => Texts.Import.DetailFeatureAbsent(),
                ImportNote.InternetOnly => Texts.Import.DetailInternetOnly(),
                ImportNote.WebsiteOnly => Texts.Import.DetailWebsiteOnly(),
                ImportNote.EditorOnly => Texts.Import.DetailEditorOnly(),
                ImportNote.UnusedSkinValue => Texts.Import.DetailUnusedSkinValue(),
                ImportNote.SoundsetsAbsent => Texts.Import.DetailSoundsetsAbsent(),
                ImportNote.TickerAbsent => Texts.Import.DetailTickerAbsent(),
                ImportNote.PressSounds => Texts.Import.DetailPressSounds(),
                ImportNote.SharedDelays => Texts.Import.DetailSharedDelays(),
                ImportNote.CornersAbsent => Texts.Import.DetailCornersAbsent(),
                ImportNote.BlurAbsent => Texts.Import.DetailBlurAbsent(),
                ImportNote.LinksAbsent => Texts.Import.DetailLinksAbsent(),
                ImportNote.SpikesAbsent => Texts.Import.DetailSpikesAbsent(),
                ImportNote.BurstsAbsent => Texts.Import.DetailBurstsAbsent(),
                ImportNote.RangesOpen => Texts.Import.DetailRangesOpen(),
                ImportNote.SpeedAbsent => Texts.Import.DetailSpeedAbsent(),
                ImportNote.ReverseAbsent => Texts.Import.DetailReverseAbsent(),
                ImportNote.RandomAbsent => Texts.Import.DetailRandomAbsent(),
                ImportNote.MirrorAbsent => Texts.Import.DetailMirrorAbsent(),
                ImportNote.ScalingAbsent => Texts.Import.DetailScalingAbsent(),
                ImportNote.LightDark => Texts.Import.DetailLightDark(),
                ImportNote.OwnLimit => Texts.Import.DetailOwnLimit(),
                ImportNote.RebindingAbsent => Texts.Import.DetailRebindingAbsent(),
                ImportNote.VideoAbsent => Texts.Import.DetailVideoAbsent(),
                ImportNote.OutdatedSkinValue => Texts.Import.DetailOutdatedSkinValue(),
                ImportNote.PointerAbsent => Texts.Import.DetailPointerAbsent(),
                ImportNote.ChordglowAbsent => Texts.Import.DetailChordglowAbsent(),
                ImportNote.PerkeyLongs => Texts.Import.DetailPerkeyLongs(),
                ImportNote.FileInformation => Texts.Import.DetailFileInformation(),
                ImportNote.NewerUsed => Texts.Import.DetailNewerUsed(),
                ImportNote.KeyUnits => Texts.Import.DetailKeyUnits(),
                ImportNote.PercentChange => Texts.Import.DetailPercentChange(detail.From, detail.To),
                ImportNote.SecondsChange => Texts.Import.DetailSecondsChange(detail.From, detail.To),
                ImportNote.RoundedMilliseconds => Texts.Import.DetailRoundedMilliseconds(detail.From, detail.To),
                ImportNote.DimChange => Texts.Import.DetailDimChange(detail.From, detail.To),
                ImportNote.DefaultHighlight => Texts.Import.DetailDefaultHighlight(),
                ImportNote.HighlightTaken => Texts.Import.DetailHighlightTaken(detail.Value),
                ImportNote.SchemeSuperseded => Texts.Import.DetailSchemeSuperseded(),
                ImportNote.SchemeUnknown => Texts.Import.DetailSchemeUnknown(),
                ImportNote.DefaultScheme => Texts.Import.DetailDefaultScheme(),
                ImportNote.SchemeTaken => Texts.Import.DetailSchemeTaken(detail.From, detail.To),
                ImportNote.OpaqueBackdrop => Texts.Import.DetailOpaqueBackdrop(detail.From, detail.To),
                ImportNote.VolumeSilent => Texts.Import.DetailVolumeSilent(detail.To, detail.From),
                ImportNote.VolumeCapped => Texts.Import.DetailVolumeCapped(detail.To, detail.Value, detail.From),
                ImportNote.VolumeMatched => Texts.Import.DetailVolumeMatched(detail.To, detail.From),
                ImportNote.RaisedMinimum => Texts.Import.DetailRaisedMinimum(detail.From, detail.To),
                ImportNote.RowsIncomplete => Texts.Import.DetailRowsIncomplete(),
                ImportNote.SkinStored => Texts.Import.DetailSkinStored(),
                ImportNote.StrictnessLimited => Texts.Import.DetailStrictnessLimited(detail.From, detail.Min, detail.Max, detail.To),
                ImportNote.StrictnessStepped => Texts.Import.DetailStrictnessStepped(detail.From, detail.To, detail.Value),
                ImportNote.TypingkeyUnset => Texts.Import.DetailTypingkeyUnset(),
                ImportNote.TypingkeyUnrecognized => Texts.Import.DetailTypingkeyUnrecognized(detail.Value),
                ImportNote.TypingkeyTaken => Texts.Import.DetailTypingkeyTaken(detail.Value),
                ImportNote.TypingkeyErasing => Texts.Import.DetailTypingkeyErasing(detail.Value),
                ImportNote.ArrangementUnusable => Texts.Import.DetailArrangementUnusable(),
                ImportNote.BlankLabels => Joined(Texts.Import.DetailBlankLabels(detail.Count), detail.Also),
                ImportNote.NumberrowDropped => Texts.Import.DetailNumberrowDropped(),
                ImportNote.SkinChosen => Texts.Import.DetailSkinChosen(),
                ImportNote.SkinUnnamed => Texts.Import.DetailSkinUnnamed(),
                ImportNote.SkinnameIrrelevant => Texts.Import.DetailSkinnameIrrelevant(),
                ImportNote.ColorUnknown => Texts.Import.DetailColorUnknown(),
                ImportNote.PixelsLimited => Texts.Import.DetailPixelsLimited(detail.From, detail.To, detail.Min, detail.Max),
                ImportNote.DefaultTypebox => Texts.Import.DetailDefaultTypebox(),
                ImportNote.RangeLimited => Texts.Import.DetailRangeLimited(detail.From, detail.To, detail.Min, detail.Max),
                ImportNote.MethodSubstituted => Texts.Import.DetailMethodSubstituted(detail.From, detail.To),
                ImportNote.FractionUnused => Texts.Import.DetailFractionUnused(),
                ImportNote.FractionUnknown => Texts.Import.DetailFractionUnknown(),
                ImportNote.StylesExclusive => Texts.Import.DetailStylesExclusive(),
                ImportNote.SessionOnly => detail.Also is { } change
                    ? Texts.Import.DetailSessionAfterChange(Detail(change))
                    : Texts.Import.DetailSessionOnly(),
                ImportNote.OffsetConverted => Texts.Import.DetailOffsetConverted(detail.From, detail.To),
                ImportNote.OffsetLimited => Texts.Import.DetailOffsetLimited(detail.From, detail.To, detail.Min, detail.Max),
                ImportNote.ArrangementAbsent => Texts.Import.DetailArrangementAbsent(),
                ImportNote.ArrangementUnsupported => Texts.Import.DetailArrangementUnsupported(),
                ImportNote.SkinRebuilt => Texts.Import.DetailSkinRebuilt(detail.Value),
                ImportNote.DefaultSkinRebuilt => Texts.Import.DetailDefaultSkinRebuilt(detail.Value),
                ImportNote.OutOfRange => Texts.Import.DetailOutOfRange(detail.Value, detail.Min, detail.Max),
                ImportNote.ChoiceUnknown => Texts.Import.DetailChoiceUnknown(detail.Value),
                ImportNote.ValueDamaged => Texts.Import.DetailValueDamaged(),
                ImportNote.ColorDamaged => Texts.Import.DetailColorDamaged(),
                ImportNote.SkinfilesAbsent => Texts.Import.DetailSkinfilesAbsent(),
                ImportNote.SkinUninstalled => Texts.Import.DetailSkinUninstalled(detail.Value),
                ImportNote.SkinUnsaved => Texts.Import.DetailSkinUnsaved(),
                _ => throw new ArgumentOutOfRangeException(nameof(detail), detail.Note, "ERR_IMPORT_NOTE_UNWORDED")
            };
        }

        private static string Joined(string first, ImportDetail? also) => also == null ? first : $"{first}; {Detail(also)}";
    }
}
