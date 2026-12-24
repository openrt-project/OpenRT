namespace OpenRT.Configuration
{
    /// <summary>What a line of an import report says happened to a setting. The screen words it.</summary>
    public enum ImportNote
    {
        /// <summary>Nothing to add.</summary>
        None,
        SettingRemoved,
        SettingInert,
        SettingUnknown,
        FeatureAbsent,
        InternetOnly,
        WebsiteOnly,
        EditorOnly,
        UnusedSkinValue,
        SoundsetsAbsent,
        TickerAbsent,
        PressSounds,
        SharedDelays,
        CornersAbsent,
        BlurAbsent,
        LinksAbsent,
        SpikesAbsent,
        BurstsAbsent,
        RangesOpen,
        SpeedAbsent,
        ReverseAbsent,
        RandomAbsent,
        MirrorAbsent,
        ScalingAbsent,
        LightDark,
        OwnLimit,
        RebindingAbsent,
        VideoAbsent,
        OutdatedSkinValue,
        PointerAbsent,
        ChordglowAbsent,
        PerkeyLongs,
        FileInformation,
        NewerUsed,
        KeyUnits,
        PercentChange,
        SecondsChange,
        RoundedMilliseconds,
        DimChange,
        DefaultHighlight,
        HighlightTaken,
        SchemeSuperseded,
        SchemeUnknown,
        DefaultScheme,
        SchemeTaken,
        OpaqueBackdrop,
        VolumeSilent,
        VolumeCapped,
        VolumeMatched,
        RaisedMinimum,
        RowsIncomplete,
        SkinStored,
        StrictnessLimited,
        StrictnessStepped,
        TypingkeyUnset,
        TypingkeyUnrecognized,
        TypingkeyTaken,
        TypingkeyErasing,
        ArrangementUnusable,
        BlankLabels,
        NumberrowDropped,
        SkinChosen,
        SkinUnnamed,
        SkinnameIrrelevant,
        ColorUnknown,
        PixelsLimited,
        DefaultTypebox,
        RangeLimited,
        MethodSubstituted,
        FractionUnused,
        FractionUnknown,
        StylesExclusive,

        /// <summary>The value holds until the game restarts; <see cref="ImportDetail.Also"/> is how it was changed, if it was.</summary>
        SessionOnly,
        OffsetConverted,
        OffsetLimited,
        ArrangementAbsent,
        ArrangementUnsupported,
        SkinRebuilt,
        DefaultSkinRebuilt,
        OutOfRange,
        ChoiceUnknown,
        ValueDamaged,
        ColorDamaged,
        SkinfilesAbsent,
        SkinUninstalled,
        SkinUnsaved
    }

    /// <summary>
    /// The explanation of a report line: what happened and the values its words name, already written as the report shows
    /// them. A note alone converts to a detail without values.
    /// </summary>
    public sealed record ImportDetail(ImportNote Note)
    {
        public static ImportDetail None { get; } = new(ImportNote.None);

        /// <summary>The one value the words name: a key, a color, a skin, a choice, a number.</summary>
        public string Value { get; init; } = "";

        /// <summary>The value in the file, where the words show it before and after.</summary>
        public string From { get; init; } = "";

        /// <summary>The value used here.</summary>
        public string To { get; init; } = "";

        /// <summary>The lowest allowed number.</summary>
        public string Min { get; init; } = "";

        /// <summary>The highest allowed number.</summary>
        public string Max { get; init; } = "";

        /// <summary>How many keys had no writing.</summary>
        public int Count { get; init; }

        /// <summary>
        /// A second thing about the same line: what else was changed, or for <see cref="ImportNote.SessionOnly"/> the change
        /// that holds for this session.
        /// </summary>
        public ImportDetail? Also { get; init; }

        public static implicit operator ImportDetail(ImportNote note) => new(note);
    }
}
