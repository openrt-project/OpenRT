using System;
using System.Collections.Generic;

namespace OpenRT.Tests.Borders
{
    internal enum TargetProject
    {
        Rulesets,
        Framework,
        Library,
        Online,
        Gameplay,
        OpenRT
    }

    internal enum ModeKind
    {
        None,
        RhythmTyper,
        Mania
    }

    internal enum FeatureArea
    {
        None,
        SongSelect,
        Results,
        GetMaps,
        Music,
        Profile,
        Settings,
        Rulesets,
        Skins,
        Mods,
        Playing,
        Importing
    }

    /// <summary>
    /// Maps every compiled top-level type of <c>OpenRT</c> to its planned project, mode partition,
    /// and screen/feature area so border tests check real compiled references before files move.
    /// </summary>
    internal static class ArchitectureMap
    {
        private static readonly HashSet<string> RulesetBeatmapTypes = new(StringComparer.Ordinal)
        {
            "BeatmapMeta", "BeatmapDiffRef", "TimingPoint", "BeatmapDifficulty", "RtmSongKeys",
            "NoteType", "NoteTypes", "HitNote", "NoteHitsound", "HitsoundSample", "HitsoundSounds",
            "HoldLoopSound", "TypingSection", "BeatmapSet", "GameMode", "LaneRole", "KeymodeKey",
            "ScrollVelocityPoint", "BeatAnchor", "LaneLayouts", "ChartTime",
            "ChartMillisecondsConverter", "NoteDensity", "NoteDensityCache",
            "TypingVariation", "TypingVariations",
            "BackgroundSound", "ChartSound", "NoteSound", "DifficultySong"
        };

        private static readonly HashSet<string> RulesetFormatTypes = new(StringComparer.Ordinal)
        {
            "NotesIdentity", "JudgedNote", "JudgedChart", "OrtrDiagnostic", "OrtrOrigin",
            "OrtrRuleset", "OrtrEventKind", "OrtrTypingKind", "OrtrEvent", "OrtrTypingInput",
            "OrtrPause", "OrtrLaneLayout", "OrtrResults", "OrtrReplay", "OrtrReadResult",
            "OrtrRejudgeResult"
        };

        private static readonly HashSet<string> LibraryRatingTypes = new(StringComparer.Ordinal)
        {
            "RatingCache", "RatingPriority", "RatingSlot", "CalcInfo", "RatingCatalog",
            "MainBlobState", "MainBlobData", "SkillBlobData", "RatingBlobCodec",
            "OdOverrideRatings"
        };

        private static readonly HashSet<string> OpenRtAudioTypes = new(StringComparer.Ordinal)
        {
            "AudioVolumeLevels", "LikeWrites", "ListenCounter", "MusicFade", "TrackFader", "MusicOwner", "MusicDeck",
            "MusicSource", "MusicPlayerEnvironment", "MusicPlayer", "RepeatMode", "MusicQueue",
            "PreviousAction", "MusicTiming", "ShuffleHistory", "SongSelectMusic",
            "VolumeMeter", "IVolumeLevels", "VolumeControlSnapshot", "VolumeControlState"
        };

        private static readonly HashSet<string> FrameworkConfigTypes = new(StringComparer.Ordinal)
        {
            "WindowMode", "WindowModes", "FrameLimit", "FilePickerResult", "WindowsDialogHResults",
            "WindowsDialogShowOutcome", "WindowsOleInitOutcome", "WindowsFolderDialogAttempt", "FilePicker"
        };

        private static readonly HashSet<string> FrameworkInputTypes = new(StringComparer.Ordinal)
        {
            "BoundKeyTextGuard", "ClipboardText", "DragPhase", "DragOutcome",
            "DragScroller", "FocusCommand", "FocusNavigator", "FocusVisibility", "HoldAction",
            "HoldToAct", "IKeyBindPolicy", "TimestampedKeyEvent", "TimestampedTextEvent",
            "MouseEventKind", "TimestampedMouseEvent", "TimestampedScrollEvent", "InputEventQueue",
            "InputLayer", "InputStack", "MenuClick", "TextKeys", "TextRepeat", "WindowModifiers"
        };

        private static readonly HashSet<string> FrameworkUiKitTypes = new(StringComparer.Ordinal)
        {
            "BudgetedCache", "UploadBudget", "ArtLoadQueue", "TextFit"
        };

        private static readonly HashSet<string> GameplayInputTypes = new(StringComparer.Ordinal)
        {
            "FreeTypingKeys", "FreeTypingKeyBindPolicy", "VsrgLaneKeyBindPolicy",
            "ScratchSide", "VsrgLaneBinding", "VsrgKeybindMap"
        };

        private static readonly HashSet<string> OpenRtSkinTypes = new(StringComparer.Ordinal)
        {
            "SkinArchive", "SkinBackup", "SkinBackups", "SkinColourField", "TypingColourField",
            "KeyMap", "KeyScope", "UndoGroupToken", "SkinFileKind", "KeyStyle",
            "NineKeyColourSet", "SkinEditSession", "SkinExportResult", "SkinFile", "SkinManager"
        };

        public static bool CanDependOn(TargetProject source, TargetProject target) => source switch
        {
            TargetProject.Rulesets => target == TargetProject.Rulesets,
            TargetProject.Framework => target == TargetProject.Framework,
            TargetProject.Library => target is TargetProject.Library or TargetProject.Rulesets,
            TargetProject.Online => target is TargetProject.Online or TargetProject.Library or TargetProject.Rulesets,
            TargetProject.Gameplay => target is TargetProject.Gameplay or TargetProject.Rulesets or TargetProject.Framework,
            TargetProject.OpenRT => true,
            _ => false
        };

        public static TargetProject ProjectOf(Type topLevelType)
        {
            string ns = topLevelType.Namespace ?? string.Empty;
            string name = BaseTypeName(topLevelType.Name);

            if (ns == "OpenRT.Framework" || ns.StartsWith("OpenRT.Framework.", StringComparison.Ordinal))
                return TargetProject.Framework;
            if (ns == "OpenRT.Graphics" || ns.StartsWith("OpenRT.Graphics.", StringComparison.Ordinal))
                return TargetProject.Framework;
            if (ns == "OpenRT.Threading")
                return TargetProject.Framework;
            if (ns == "OpenRT.Timing")
                return name switch
                {
                    "InputTiming" => TargetProject.Rulesets,
                    "LeadInClock" => TargetProject.Gameplay,
                    _ => TargetProject.Framework
                };
            if (ns == "OpenRT.Audio")
                return OpenRtAudioTypes.Contains(name) ? TargetProject.OpenRT : TargetProject.Framework;
            if (ns == "OpenRT.Localization")
                return name is "TextNames" or "TextCommand" ? TargetProject.OpenRT : TargetProject.Framework;
            if (ns == "OpenRT.Configuration")
            {
                if (FrameworkConfigTypes.Contains(name)) return TargetProject.Framework;
                if (name == "VsrgHitLine") return TargetProject.Gameplay;
                return TargetProject.OpenRT;
            }
            if (ns == "OpenRT.Input")
            {
                if (FrameworkInputTypes.Contains(name)) return TargetProject.Framework;
                if (GameplayInputTypes.Contains(name)) return TargetProject.Gameplay;
                return TargetProject.OpenRT;
            }
            if (ns == "OpenRT.Rating" || ns.StartsWith("OpenRT.Rating.", StringComparison.Ordinal))
            {
                if (name == "MapRatingsCommand") return TargetProject.OpenRT;
                return LibraryRatingTypes.Contains(name) ? TargetProject.Library : TargetProject.Rulesets;
            }
            if (ns is "OpenRT.Gameplay.Scoring" or "OpenRT.Gameplay.Mods")
                return TargetProject.Rulesets;
            if (ns == "OpenRT.Gameplay.Typing" && name is "TypingText" or "TypingKeyResult")
                return TargetProject.Rulesets;
            if (ns == "OpenRT.Gameplay" || ns.StartsWith("OpenRT.Gameplay.", StringComparison.Ordinal))
                return name is "ChartSoundLoader" or "ChartSoundRequest" ? TargetProject.OpenRT : TargetProject.Gameplay;
            if (ns == "OpenRT.UI.Kit" && FrameworkUiKitTypes.Contains(name))
                return TargetProject.Framework;
            if (ns == "OpenRT.Skinning")
                return OpenRtSkinTypes.Contains(name) ? TargetProject.OpenRT : TargetProject.Gameplay;
            if (ns == "OpenRT.Beatmaps" || ns.StartsWith("OpenRT.Beatmaps.", StringComparison.Ordinal))
            {
                if (RulesetBeatmapTypes.Contains(name)) return TargetProject.Rulesets;
                if (OpenRtBeatmapTypes.Contains(name)) return TargetProject.OpenRT;
                return TargetProject.Library;
            }
            if (ns == "OpenRT.Formats" || ns.StartsWith("OpenRT.Formats.", StringComparison.Ordinal))
                return RulesetFormatTypes.Contains(name) ? TargetProject.Rulesets : TargetProject.Library;
            if (ns == "OpenRT.Library" || ns.StartsWith("OpenRT.Library.", StringComparison.Ordinal) || ns == "OpenRT.Storage")
                return TargetProject.Library;
            if (ns == "OpenRT.Startup")
                return name == "RealPath" ? TargetProject.Library : TargetProject.OpenRT;
            if (ns == "OpenRT.Accounts")
                return name == "PlayerDisplayIdentity" ? TargetProject.OpenRT : TargetProject.Online;
            if (ns == "OpenRT.MapDownloads")
                return TargetProject.Online;
            if (ns == "OpenRT.Updates")
                return name == "UpdateChecker" ? TargetProject.OpenRT : TargetProject.Online;

            return TargetProject.OpenRT;
        }

        private static readonly HashSet<string> OpenRtBeatmapTypes = new(StringComparer.Ordinal)
        {
            "ChartList", "ChartListItem",
            "MusicSongList", "MusicActivity", "MusicSet", "MusicSong", "MusicSort",
            "FileDropImport", "DropFault", "DropKind", "DropOutcome", "DropReason", "DroppedFile"
        };

        private static readonly HashSet<string> RhythmTyperGameplayTypes = new(StringComparer.Ordinal)
        {
            "TypingGameMode", "TypingPlayfieldAdapter", "PlayfieldDrawable", "ActiveJudgmentPopup", "HitParticle",
            "VirtualKeyboardDrawable", "KeyHitGlow", "KeycapState",
            "ApproachEasing", "ApproachStep", "ApproachTiming", "ApproachGeometry",
            "TapApproach", "HoldApproach", "HoldApproachPhase", "HoldState",
            "KeyGeometry", "AutoplayEngine",
            "FreeTypingKeys", "FreeTypingKeyBindPolicy", "KeyboardLayout", "KeyboardLayouts",
            "KeyboardRows", "CustomKeyboardLayout", "TypingSkinKeys", "SkinKeyboard",
            "KeyLookSamples", "KeyLook", "KeyGlow", "NoteColours"
        };

        private static readonly HashSet<string> ManiaGameplayTypes = new(StringComparer.Ordinal)
        {
            "VsrgGameMode", "VsrgScrollCurve", "VsrgAutoplayEngine", "VsrgAutoplayAction", "VsrgPlayfieldDrawable",
            "VsrgColumnRect", "VsrgHoldBodyGeometry", "VsrgPlayfieldLayout", "VsrgResolvedSkinStyle",
            "VsrgNoteShapes", "VsrgNoteForm", "VsrgPreparedNotes", "VsrgPreparedNote",
            "VsrgHoldOverride", "VsrgNotePlacement", "VsrgSkinStyleCache", "VsrgLetGoColours",
            "ManiaHeldAgainLook", "ManiaNoteColouring", "ManiaNoteColouringOptions", "ManiaNoteColours", "VsrgHitLine", "VsrgKeybindMap",
            "VsrgLaneBinding", "ScratchSide", "VsrgLaneKeyBindPolicy", "VsrgSkinData", "VsrgSkinImage"
        };

        private static readonly HashSet<string> RhythmTyperRulesetTypes = new(StringComparer.Ordinal)
        {
            "OfficialRtRules", "TickJudgeWindows", "TickJudgeNote", "TickJudgeTypingSection",
            "TickJudgeKeyEvent", "TickJudgeTypingEvent", "TickJudgeSummary", "RhythmJudgeTickRules",
            "TickJudgeJudgmentKind", "TickJudgeJudgment", "TickJudgePressStatus", "TickJudgePressOutcome",
            "TickJudgeReleaseOutcome", "TickJudgeTypingCharOutcome", "TickJudgeTypingBackspaceOutcome",
            "TickJudgePreparedTypingSection", "TickJudge", "TypingSectionTrack", "RhythmRating",
            "RhythmRatingModel", "RhythmScore", "StrainCalculator", "StrainResult", "SkillValues",
            "RatingChart", "RatingNote", "RatingSection", "RowNote", "Row", "ChartLimits",
            "Posture", "Fingering", "Playstyle", "FingerState", "HandShape", "ShapeFinger",
            "KeyLayout", "PatternAnalyzer", "Snaps",
            "Typing", "Normalization", "ModUtils", "TypingVariation", "TypingVariations"
        };

        private static readonly HashSet<string> ManiaRulesetTypes = new(StringComparer.Ordinal)
        {
            "VsrgHoldVisualState", "VsrgJudgeConfig", "VsrgNoteEntry", "VsrgJudgeEvent",
            "VsrgJudgeSummary", "VsrgPressKind", "VsrgPress", "IVsrgJudgeSession",
            "IVsrgResultSource", "IVsrgRuleset", "VsrgRulesetRegistry", "VsrgContinuousRuleset",
            "VsrgRhythmJudgeRuleset", "VsrgTimedOdRuleset", "VsrgCredit", "VsrgHoldScoring",
            "VsrgChartTransforms", "VsrgModFlags", "VsrgModIds", "VsrgTransformOptions",
            "RollPresses", "VsrgBaselineRatingCalculator", "MultiKeyRatingCalculator",
            "HandSide", "FingerRole", "LaneTopology", "HandFingerProfile",
            "SkillsetId", "SkillsetRatings", "VsrgDifficultyBreakdown", "VsrgPerformanceRating",
            "VsrgRateSweepEntry", "VsrgRateSweepResult", "NoteEvent", "MineEvent",
            "ChordRow", "PreparedVsrgChart", "VsrgPatternExtractor",
            "VsrgPerformanceCalculator", "VsrgStrainEngine",
            "LaneLayouts", "LaneRole", "KeymodeKey", "ScrollVelocityPoint"
        };

        public static bool IsModeJudgingType(Type topLevelType) =>
            topLevelType.Namespace == "OpenRT.Gameplay.Scoring" && ModeOf(topLevelType) != ModeKind.None;

        public static ModeKind ModeOf(Type topLevelType)
        {
            string ns = topLevelType.Namespace ?? string.Empty;
            string name = BaseTypeName(topLevelType.Name);

            if (ns == "OpenRT.Gameplay.Typing" || ns.StartsWith("OpenRT.Rating.Official", StringComparison.Ordinal)
                || ns.StartsWith("OpenRT.Rating.Skills", StringComparison.Ordinal))
                return ModeKind.RhythmTyper;
            if (RhythmTyperGameplayTypes.Contains(name) || RhythmTyperRulesetTypes.Contains(name))
                return ModeKind.RhythmTyper;
            if (ManiaGameplayTypes.Contains(name) || ManiaRulesetTypes.Contains(name))
                return ModeKind.Mania;
            return ModeKind.None;
        }

        private static readonly HashSet<string> SongSelectFeatureTypes = new(StringComparer.Ordinal)
        {
            "SongListScroll", "ChartList", "ChartListItem", "KeymodeTabOverflow", "KeymodeTabSplit",
            "KeymodeResets", "LayoutSwitch", "TypingVariationCount", "TypingVariationSwitch",
            "ScoringPopoverTab", "ScoringPopoverView", "ScoreListState", "IScoreRowWords", "ScoreRow"
        };

        private static readonly HashSet<string> GetMapsFeatureTypes = new(StringComparer.Ordinal)
        {
            "DownloadGroup", "DownloadButton", "DownloadRow", "DownloadList", "DownloadSummary",
            "DownloadPace", "DownloadsLayout", "DownloadLimitLine",
            "SignInStage", "SignInNotice", "SignInCard", "AccountPanel",
            "MapChip", "MapModeSet", "MapCard", "MapJob", "MapModeChoice",
            "MapPreviewPlayer", "IPreviewMusic"
        };

        private static readonly HashSet<string> MusicFeatureTypes = new(StringComparer.Ordinal)
        {
            "TrackFader", "RepeatMode", "PreviousAction", "ShuffleHistory", "LikeWrites", "ListenCounter"
        };

        private static readonly HashSet<string> ProfileFeatureTypes = new(StringComparer.Ordinal)
        {
            "IProfileSkillsetProvider", "RatingStoreSkillsetProvider"
        };

        private static readonly HashSet<string> SkinFeatureTypes = new(StringComparer.Ordinal)
        {
            "PreviewSkinEditor", "VsrgSkinEditorState", "SkinGallery", "SkinGalleryInputLayer",
            "SkinImportSummary", "FilePickRequest", "StateToggleRow", "ColourFieldRow",
            "DescribedSliderRow", "SwitchRow", "SnapColoursRow", "FileRow",
            "JudgementScaleSource", "RewordedRows"
        };

        private static readonly HashSet<string> ModFeatureTypes = new(StringComparer.Ordinal)
        {
            "ModSelectScreen", "ModSelectInputLayer", "ModSelectDropdownInputLayer"
        };

        private static readonly HashSet<string> PlayingFeatureTypes = new(StringComparer.Ordinal)
        {
            "GameplayInputLayer", "ChartSoundLoader", "ChartSoundRequest",
            "TypingBoxView", "TypingStyle", "CapsLockIndicator"
        };

        private static readonly HashSet<string> ImportingFeatureTypes = new(StringComparer.Ordinal)
        {
            "FileDropImport", "DropFault", "DropKind", "DropOutcome", "DropReason", "DroppedFile",
            "DropImportWords", "ImportSummary", "ImportSummaryView", "ImportEntryView", "ImportWords",
            "ImportOutcome", "ImportReportEntry", "ImportReport", "ImportNote", "ImportDetail",
            "IgnoreReason", "PlannedSkin", "RtImportLimits", "SongFolderChanges"
        };

        private static readonly HashSet<string> InlineExplicitTypeNames = new(StringComparer.Ordinal)
        {
            "InputTiming", "LeadInClock", "TextNames", "TextCommand", "VsrgHitLine",
            "MapRatingsCommand", "TypingText", "TypingKeyResult", "ChartSoundLoader",
            "ChartSoundRequest", "RealPath", "PlayerDisplayIdentity", "UpdateChecker",
            "Game", "PlaySaveNotice", "SettingsStore", "SettingsMigrations",
            "SettingAliases", "SettingInfo", "SettingNumber", "SidebarFocus"
        };

        public static FeatureArea FeatureOf(Type topLevelType)
        {
            if (ProjectOf(topLevelType) != TargetProject.OpenRT) return FeatureArea.None;

            string ns = topLevelType.Namespace ?? string.Empty;
            string name = BaseTypeName(topLevelType.Name);
            if (name == "Game" || ns == "OpenRT.UI.Kit") return FeatureArea.None;

            if (name.StartsWith("SongSelect", StringComparison.Ordinal) || SongSelectFeatureTypes.Contains(name))
                return FeatureArea.SongSelect;
            if (name.StartsWith("Results", StringComparison.Ordinal) || name.StartsWith("PlayResult", StringComparison.Ordinal) || name == "PlaySaveNotice")
                return FeatureArea.Results;
            if (name.StartsWith("GetMaps", StringComparison.Ordinal) || GetMapsFeatureTypes.Contains(name))
                return FeatureArea.GetMaps;
            if (name.StartsWith("Music", StringComparison.Ordinal) || MusicFeatureTypes.Contains(name))
                return FeatureArea.Music;
            if (name.StartsWith("Profile", StringComparison.Ordinal) || ProfileFeatureTypes.Contains(name))
                return FeatureArea.Profile;
            if ((name.StartsWith("Settings", StringComparison.Ordinal) && name is not "SettingsStore" and not "SettingsMigrations")
                || name is "SettingAliases" or "SettingInfo" or "SettingNumber" or "SidebarFocus")
                return FeatureArea.Settings;
            if (name.StartsWith("Ruleset", StringComparison.Ordinal))
                return FeatureArea.Rulesets;
            if (name.StartsWith("SkinEditor", StringComparison.Ordinal) || SkinFeatureTypes.Contains(name) || OpenRtSkinTypes.Contains(name))
                return FeatureArea.Skins;
            if (ModFeatureTypes.Contains(name))
                return FeatureArea.Mods;
            if (name.StartsWith("Pause", StringComparison.Ordinal) || name.StartsWith("Retry", StringComparison.Ordinal) || PlayingFeatureTypes.Contains(name))
                return FeatureArea.Playing;
            if (name.StartsWith("RtSettings", StringComparison.Ordinal) || ImportingFeatureTypes.Contains(name))
                return FeatureArea.Importing;

            return FeatureArea.None;
        }

        public static IEnumerable<string> AllExplicitTypeNames()
        {
            HashSet<string>[] sets =
            {
                RulesetBeatmapTypes, RulesetFormatTypes, LibraryRatingTypes, OpenRtAudioTypes,
                FrameworkConfigTypes, FrameworkInputTypes, FrameworkUiKitTypes, GameplayInputTypes,
                OpenRtSkinTypes, OpenRtBeatmapTypes, RhythmTyperGameplayTypes, ManiaGameplayTypes,
                RhythmTyperRulesetTypes, ManiaRulesetTypes, SongSelectFeatureTypes, GetMapsFeatureTypes,
                MusicFeatureTypes, ProfileFeatureTypes, SkinFeatureTypes, ModFeatureTypes,
                PlayingFeatureTypes, ImportingFeatureTypes, InlineExplicitTypeNames
            };
            foreach (var set in sets)
            {
                foreach (var name in set) yield return name;
            }
        }

        private static string BaseTypeName(string name)
        {
            int tick = name.IndexOf('`');
            return tick >= 0 ? name[..tick] : name;
        }
    }
}
