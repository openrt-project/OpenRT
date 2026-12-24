using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Skinning;

namespace OpenRT.Configuration
{
    /// <summary>
    /// The ranges of the OpenRT keyboard settings a Rhythm Typer import can exceed. They mirror the bounds of the
    /// matching <c>SkinManager</c> settings (a test keeps them equal), so an import can report a clamp without a running game.
    /// </summary>
    public static class RtImportLimits
    {
        /// <summary>Key size, key spacing and row spacing (Rhythm Typer allows 0.1 to 2).</summary>
        public const float KeyScaleMin = 0.2f;
        public const float KeyScaleMax = 3.0f;

        /// <summary>Keyboard offsets in pixels (Rhythm Typer allows -4 to 4 key pitches).</summary>
        public const float OffsetMin = -500f;
        public const float OffsetMax = 500f;

        public const float SplitMin = 0f;
        public const float SplitMax = 200f;
    }

    /// <summary>
    /// What an import knows about the settings of a Rhythm Typer export: where the game keeps each one now, why the ones it
    /// does not map are left out, and what a player calls them. Keys are "group.key" (and "skin.customColors.key" for the
    /// player's custom colours).
    /// </summary>
    public static class RtSettingsSchema
    {
        public readonly record struct Skipped(IgnoreReason Reason, ImportNote Note);

        public static readonly string[] ShapeTypes = { "circle", "square", "rounded_square", "heart", "star", "hexagon", "diamond", "triangle" };

        public static readonly string[] ApproachEasings =
        {
            "linear", "cubicIn", "cubicOut", "cubicInOut", "expoIn", "expoOut", "expoInOut", "bounceOut", "backOut", "stepped",
        };

        public static readonly string[] SkinTypes = { "default", "custom", "rts" };

        /// <summary>The groups of an export whose entries are plain settings; "layouts" and "skin" are read on their own.</summary>
        public static readonly IReadOnlySet<string> SettingGroups = new HashSet<string>(StringComparer.Ordinal)
        {
            "audio", "timing", "keyboard", "visual", "game", "mods", "ui", "performance", "online", "background", "keybinds", "editor",
        };

        // Settings the game has moved, from their older place to the one it keeps them in now.
        private static readonly Dictionary<string, string> Moved = new(StringComparer.Ordinal)
        {
            ["audio.enableBeatmapHitsounds"] = "audio.enableMapHitsounds",
            ["visual.blurBeatmapBackgrounds"] = "visual.blurMapBackgrounds",
            ["game.audioOffset"] = "timing.audioOffset",
            ["game.visualOffset"] = "timing.visualOffset",
            ["game.releaseOffset"] = "timing.releaseOffset",
            ["audio.onlineOffsets"] = "timing.onlineOffsets",
            ["game.anchorExtendedLayouts"] = "keyboard.anchorExtendedLayouts",
            ["game.approachEasing"] = "visual.approachEasing",
            ["game.approachCircleStartScale"] = "visual.approachCircleStartScale",
            ["game.mixedApproach"] = "visual.mixedApproach",
            ["game.combinedApproach"] = "visual.combinedApproach",
            ["game.hiddenApproach"] = "visual.hiddenApproach",
            ["game.hiddenFadePoint"] = "visual.hiddenFadePoint",
            ["game.noteFadeInDuration"] = "visual.noteFadeInDuration",
            ["game.noteFadeDuration"] = "visual.noteFadeDuration",
            ["game.typingFadeDuration"] = "visual.typingFadeDuration",
            ["game.hidePerfectJudgments"] = "visual.hidePerfectJudgments",
            ["game.customPlaybackRate"] = "mods.customPlaybackRate",
            ["game.preservePitch"] = "mods.preservePitch",
            ["game.customOD"] = "mods.customOD",
            ["game.showCapsLockIndicator"] = "ui.showCapsLockIndicator",
            ["keyboard.urBarScale"] = "ui.urBarScale",
            ["game.livePP"] = "ui.livePP",
            ["game.scoreV2"] = "ui.scoreV2",
            ["game.inGameLeaderboard"] = "ui.inGameLeaderboard",
            ["game.showResultsScreenStats"] = "ui.showResultsScreenStats",
            ["game.showPPInTopBar"] = "ui.showPPInTopBar",
            ["game.alertForUpdates"] = "ui.alertForUpdates",
            ["game.frameRateCap"] = "performance.frameRateCap",
            ["game.desynchronizedCanvas"] = "performance.desynchronizedCanvas",
            ["game.disablePresence"] = "online.disablePresence",
        };

        /// <summary>Where the game keeps the setting at <paramref name="path"/> now; a setting that never moved keeps its path.</summary>
        public static string Canonical(string path) => Moved.TryGetValue(path, out string? now) ? now : path;

        /// <summary>The accent the game's interface has until a player picks another.</summary>
        public const string DefaultThemeAccent = "#6366F1";

        /// <summary>The accent of each theme an older file can name.</summary>
        public static readonly IReadOnlyDictionary<string, string> ThemeAccents = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["default"] = DefaultThemeAccent,
            ["sakura"] = "#EC4899",
            ["ocean"] = "#06B6D4",
            ["sunset"] = "#F97316",
            ["neon"] = "#F0ABFC",
            ["crimson"] = "#DC2626",
            ["ice"] = "#38BDF8",
            ["lavender"] = "#A78BFA",
            ["mint"] = "#10B981",
            ["carbon"] = "#737373",
        };

        /// <summary>
        /// The values the game's settings hold for the typing box until a player changes them. The game never draws the box from
        /// them, yet an export always carries them, so an import leaves a key at its default to OpenRT's theme.
        /// </summary>
        public static readonly IReadOnlyDictionary<string, double> TypingDefaultNumbers = new Dictionary<string, double>
        {
            [TypingSkinKeys.TextSize] = 54,
            [TypingSkinKeys.Padding] = 36,
        };

        /// <summary>The colors of <see cref="TypingDefaultNumbers"/>' kind, as an import writes a color: "#RRGGBB", or "#RRGGBBAA" when translucent.</summary>
        public static readonly IReadOnlyDictionary<string, string> TypingDefaultColours = new Dictionary<string, string>
        {
            [TypingSkinKeys.BackgroundColor] = "#171726F2",
            [TypingSkinKeys.BorderColor] = "#3B82F680",
            [TypingSkinKeys.CorrectCharColor] = "#34D399",
            [TypingSkinKeys.IncorrectCharColor] = "#FB7185",
            [TypingSkinKeys.CurrentCharColor] = "#FBBF24",
            [TypingSkinKeys.PendingCharColor] = "#94A3B8",
            [TypingSkinKeys.TimeBarColor] = "#3B82F6",
            [TypingSkinKeys.TimeBarTrackColor] = "#FFFFFF26",
        };

        /// <summary>The beat divisors the game gives a snap colour.</summary>
        public static readonly string[] SnapDivisors = { "1", "2", "3", "4", "6", "8", "12", "16" };

        /// <summary>Settings of the main groups that have no counterpart in OpenRT, by the place the game keeps them now.</summary>
        public static readonly IReadOnlyDictionary<string, Skipped> Ignored = new Dictionary<string, Skipped>
        {
            ["audio.autoplayMusic"] = new(IgnoreReason.NotSupportedYet, ImportNote.FeatureAbsent),
            ["audio.muteWhenInactive"] = new(IgnoreReason.NotSupportedYet, ImportNote.FeatureAbsent),
            ["audio.hitsoundSet"] = new(IgnoreReason.NotSupportedYet, ImportNote.SoundsetsAbsent),
            ["audio.metronomeEnabled"] = new(IgnoreReason.NotSupportedYet, ImportNote.TickerAbsent),
            ["audio.metronomeVolume"] = new(IgnoreReason.NotSupportedYet, ImportNote.TickerAbsent),
            ["audio.downbeatEnabled"] = new(IgnoreReason.NotSupportedYet, ImportNote.TickerAbsent),
            ["audio.enableMapHitsounds"] = new(IgnoreReason.NotSupportedYet, ImportNote.FeatureAbsent),
            ["audio.hitsoundsOnTime"] = new(IgnoreReason.NotSupportedYet, ImportNote.PressSounds),
            ["timing.onlineOffsets"] = new(IgnoreReason.OnlineOnly, ImportNote.SharedDelays),

            ["keyboard.anchorExtendedLayouts"] = new(IgnoreReason.NotSupportedYet, ImportNote.FeatureAbsent),

            ["visual.glowHitEffects"] = new(IgnoreReason.NoEffectInGame, ImportNote.SettingInert),
            ["visual.cornerRadius"] = new(IgnoreReason.NotSupportedYet, ImportNote.CornersAbsent),
            ["visual.blurMapBackgrounds"] = new(IgnoreReason.NotSupportedYet, ImportNote.BlurAbsent),
            ["visual.showTimelineWaveform"] = new(IgnoreReason.NotApplicable, ImportNote.EditorOnly),
            ["visual.blockBridgeThickness"] = new(IgnoreReason.NotSupportedYet, ImportNote.LinksAbsent),
            ["visual.mineSpikeLength"] = new(IgnoreReason.NotSupportedYet, ImportNote.SpikesAbsent),
            ["visual.burstFadeDuration"] = new(IgnoreReason.NotSupportedYet, ImportNote.BurstsAbsent),

            ["game.approachCircleFadeIn"] = new(IgnoreReason.OlderGameVersion, ImportNote.SettingRemoved),
            ["game.snapColoring"] = new(IgnoreReason.NoEffectInGame, ImportNote.SettingInert),
            ["game.extendedLimits"] = new(IgnoreReason.NotApplicable, ImportNote.RangesOpen),
            ["game.rateChangeEnabled"] = new(IgnoreReason.NotSupportedYet, ImportNote.SpeedAbsent),
            ["game.touchscreenInput"] = new(IgnoreReason.NotSupportedYet, ImportNote.FeatureAbsent),
            ["game.reverseMod"] = new(IgnoreReason.NotSupportedYet, ImportNote.ReverseAbsent),
            ["game.randomNotePlacement"] = new(IgnoreReason.NotSupportedYet, ImportNote.RandomAbsent),
            ["game.horizontalMirror"] = new(IgnoreReason.NotSupportedYet, ImportNote.MirrorAbsent),
            ["game.verticalMirror"] = new(IgnoreReason.NotSupportedYet, ImportNote.MirrorAbsent),

            ["mods.customPlaybackRate"] = new(IgnoreReason.NotSupportedYet, ImportNote.SpeedAbsent),
            ["mods.preservePitch"] = new(IgnoreReason.NotSupportedYet, ImportNote.SpeedAbsent),

            ["ui.scale"] = new(IgnoreReason.NotSupportedYet, ImportNote.ScalingAbsent),
            ["ui.themeBackground"] = new(IgnoreReason.NotSupportedYet, ImportNote.LightDark),
            ["ui.solidScoreBarColors"] = new(IgnoreReason.NotApplicable, ImportNote.WebsiteOnly),
            ["ui.hideGameplayUI"] = new(IgnoreReason.NotSupportedYet, ImportNote.FeatureAbsent),
            ["ui.livePP"] = new(IgnoreReason.NotSupportedYet, ImportNote.FeatureAbsent),
            ["ui.scoreV2"] = new(IgnoreReason.NotSupportedYet, ImportNote.FeatureAbsent),
            ["ui.inGameLeaderboard"] = new(IgnoreReason.OnlineOnly, ImportNote.InternetOnly),
            ["ui.showResultsScreenStats"] = new(IgnoreReason.NotSupportedYet, ImportNote.FeatureAbsent),
            ["ui.showPPInTopBar"] = new(IgnoreReason.NotSupportedYet, ImportNote.FeatureAbsent),
            ["ui.alertForUpdates"] = new(IgnoreReason.NotApplicable, ImportNote.WebsiteOnly),

            ["performance.frameRateCap"] = new(IgnoreReason.NotSupportedYet, ImportNote.OwnLimit),
            ["performance.desynchronizedCanvas"] = new(IgnoreReason.NotApplicable, ImportNote.WebsiteOnly),

            ["online.disablePresence"] = new(IgnoreReason.OnlineOnly, ImportNote.InternetOnly),

            ["keybinds.escape"] = new(IgnoreReason.NotSupportedYet, ImportNote.RebindingAbsent),
            ["keybinds.retry"] = new(IgnoreReason.NotSupportedYet, ImportNote.RebindingAbsent),
            ["keybinds.pause"] = new(IgnoreReason.NotSupportedYet, ImportNote.RebindingAbsent),
            ["keybinds.fullscreen"] = new(IgnoreReason.NotSupportedYet, ImportNote.RebindingAbsent),
            ["keybinds.select"] = new(IgnoreReason.NotSupportedYet, ImportNote.RebindingAbsent),
            ["keybinds.randomSelection"] = new(IgnoreReason.NotSupportedYet, ImportNote.RebindingAbsent),
            ["keybinds.leaderboard"] = new(IgnoreReason.NotSupportedYet, ImportNote.RebindingAbsent),

            ["background.backgroundVideoOpacity"] = new(IgnoreReason.NotSupportedYet, ImportNote.VideoAbsent),
            ["background.backgroundVideoEnabled"] = new(IgnoreReason.NotSupportedYet, ImportNote.VideoAbsent),

            ["editor.musicVolume"] = new(IgnoreReason.NotApplicable, ImportNote.EditorOnly),
            ["editor.hitsoundVolume"] = new(IgnoreReason.NotApplicable, ImportNote.EditorOnly),
            ["editor.backgroundOpacity"] = new(IgnoreReason.NotApplicable, ImportNote.EditorOnly),
            ["editor.classicTimeline"] = new(IgnoreReason.NotApplicable, ImportNote.EditorOnly),
            ["editor.advanceOnPlace"] = new(IgnoreReason.NotApplicable, ImportNote.EditorOnly),
        };

        /// <summary>
        /// What a player calls the setting an export keeps at <paramref name="path"/>. Most are the labels of the game's
        /// settings screen, some shortened or reworded; a setting the screen does not show has a few plain words. A setting
        /// nothing is known about keeps its path, which is all that identifies it.
        /// </summary>
        public static string NameOf(string path)
        {
            const string snap = "skin.customColors.snapColors.";
            const string layouts = "layouts.customLayouts.";
            string now = Canonical(path);
            // Settings the game's settings screen words otherwise, so that the report has texts of its own for them.
            if (now == "visual.approachRate") return Texts.Import.DetailLeadSetting();
            if (now == "visual.noteFadeInDuration") return Texts.Import.DetailAppearingSetting();
            if (now == "visual.noteFadeDuration") return Texts.Import.DetailVanishingSetting();
            if (KnownName(now) is { } name) return name;
            if (path.StartsWith(snap, StringComparison.Ordinal) && SnapDivisors.Contains(path[snap.Length..]))
                return Texts.Settings.ImportedBeatColour(path[snap.Length..]);
            return path.StartsWith(layouts, StringComparison.Ordinal) ? Texts.Settings.ImportedOwnLayout() : path;
        }

        private static string? KnownName(string path) => path switch
        {
            "version" => Texts.Settings.ImportedFileVersion(),
            "exportDate" => Texts.Settings.ImportedFileDate(),

            "audio.masterVolume" => Texts.Settings.ImportedOverallVolume(),
            "audio.musicVolume" => Texts.Settings.ImportedMusicVolume(),
            "audio.hitsoundVolume" => Texts.Settings.ImportedHitSoundVolume(),
            "audio.buttonVolume" => Texts.Settings.ImportedMenuClickVolume(),
            "audio.metronomeVolume" => Texts.Settings.ImportedBeatClickVolume(),
            "audio.metronomeEnabled" => Texts.Settings.ImportedBeatClickSwitch(),
            "audio.downbeatEnabled" => Texts.Settings.ImportedFirstBeatAccent(),
            "audio.autoplayMusic" => Texts.Settings.ImportedMusicAutostart(),
            "audio.muteWhenInactive" => Texts.Settings.ImportedSilenceInBackground(),
            "audio.enableMapHitsounds" => Texts.Settings.ImportedSongHitSounds(),
            "audio.hitsoundsOnTime" => Texts.Settings.ImportedHitSoundTiming(),
            "audio.hitsoundSet" => Texts.Settings.ImportedHitSoundPack(),

            "timing.audioOffset" => Texts.Settings.MusicTimingShift(),
            "timing.visualOffset" => Texts.Settings.VisualTimingShift(),
            "timing.releaseOffset" => Texts.Settings.ImportedReleaseTimingShift(),
            "timing.onlineOffsets" => Texts.Settings.ImportedSharedTimingCorrections(),

            "keyboard.size" => Texts.Settings.KeySize(),
            "keyboard.spacing" => Texts.Settings.KeySpacing(),
            "keyboard.rowSpacing" => Texts.Settings.RowSpacing(),
            "keyboard.offsetX" => Texts.Settings.ImportedKeyboardSidewaysPosition(),
            "keyboard.offsetY" => Texts.Settings.ImportedKeyboardHeightPosition(),
            "keyboard.rowOffsets" => Texts.Settings.ImportedRowShifts(),
            "keyboard.split" => Texts.Settings.ImportedKeyboardHalvesGap(),
            "keyboard.layout" => Texts.Settings.ImportedKeyboardLayout(),
            "keyboard.anchorExtendedLayouts" => Texts.Settings.ImportedExtraKeyPlacing(),

            "visual.approachRate" => Texts.Settings.ImportedNoteLeadTime(),
            "visual.approachEasing" => Texts.Settings.RingCurve(),
            "visual.approachCircleStartScale" => Texts.Settings.ImportedRingStartingSize(),
            "visual.reverseApproachCircles" => Texts.Settings.ImportedBackwardTimingRing(),
            "visual.mixedApproach" => Texts.Settings.BackwardHoldRings(),
            "visual.combinedApproach" => Texts.Settings.BothTimingRings(),
            "visual.hiddenApproach" => Texts.Settings.ImportedRingVanishingEarly(),
            "visual.hiddenFadePoint" => Texts.Settings.ImportedRingVanishPoint(),
            "visual.noteFadeInDuration" => Texts.Settings.NoteAppearTime(),
            "visual.noteFadeDuration" => Texts.Settings.NoteVanishTime(),
            "visual.typingFadeDuration" => Texts.Settings.TypingFadeTime(),
            "visual.shapeType" => Texts.Settings.KeyShape(),
            "visual.cornerRadius" => Texts.Settings.ImportedCornerRounding(),
            "visual.appearingKeysOpacity" => Texts.Settings.ImportedIdleKeyOpacity(),
            "visual.particlesEnabled" => Texts.Settings.HitParticles(),
            "visual.keyPressGlowIntensity" => Texts.Settings.PressedKeyLight(),
            "visual.hitGlowIntensity" => Texts.Settings.NoteHitLight(),
            "visual.keyPressAnimation" => Texts.Settings.KeyPressMotion(),
            "visual.hidePerfectJudgments" => Texts.Settings.BestJudgmentsOff(),
            "visual.blurMapBackgrounds" => Texts.Settings.ImportedSoftFocusBackgrounds(),
            "visual.showTimelineWaveform" => Texts.Settings.ImportedEditorSoundGraph(),
            "visual.blockBridgeThickness" => Texts.Settings.ImportedNoteLinkThickness(),
            "visual.mineSpikeLength" => Texts.Settings.ImportedMineSpikeLength(),
            "visual.burstFadeDuration" => Texts.Settings.ImportedBurstNoteVanishing(),
            "visual.glowHitEffects" => Texts.Settings.ImportedHitLightEffects(),

            "game.initialDelay" => Texts.Settings.StartWaitTime(),
            "game.retryDelay" => Texts.Settings.RetryWaitTime(),
            "game.extendedLimits" => Texts.Settings.ImportedWiderValueRanges(),
            "game.customODEnabled" => Texts.Settings.ImportedForcedDifficultySwitch(),
            "game.approachCircleFadeIn" => Texts.Settings.ImportedRingAppearTime(),
            "game.snapColoring" => Texts.Settings.ImportedOldBeatColouring(),
            "game.rateChangeEnabled" => Texts.Settings.ImportedSpeedChange(),
            "game.touchscreenInput" => Texts.Settings.ImportedTouchScreenPlay(),
            "game.reverseMod" => Texts.Settings.ImportedReverseModifier(),
            "game.randomNotePlacement" => Texts.Settings.ImportedRandomNoteModifier(),
            "game.horizontalMirror" => Texts.Settings.ImportedMirrorSideways(),
            "game.verticalMirror" => Texts.Settings.ImportedMirrorUpsideDown(),

            "mods.customPlaybackRate" => Texts.Settings.ImportedChosenSongSpeed(),
            "mods.preservePitch" => Texts.Settings.ImportedToneUnchanged(),
            "mods.customOD" => Texts.Settings.ImportedChosenDifficultyValue(),

            "ui.scale" => Texts.Settings.ImportedMenuZoom(),
            "ui.theme" => Texts.Settings.ImportedMenuTheme(),
            "ui.themeBackground" => Texts.Settings.ImportedThemeBackdrop(),
            "ui.themeAccent" => Texts.Settings.ImportedThemeHighlightColour(),
            "ui.solidScoreBarColors" => Texts.Settings.ImportedPlainScoreBars(),
            "ui.hideGameplayUI" => Texts.Settings.ImportedHiddenPlayOverlay(),
            "ui.showCapsLockIndicator" => Texts.Settings.CapsLockWarning(),
            "ui.urBarScale" => Texts.Settings.ImportedTimingMeterSize(),
            "ui.livePP" => Texts.Settings.ImportedRunningPointsCounter(),
            "ui.scoreV2" => Texts.Settings.ImportedSecondScoreSystem(),
            "ui.inGameLeaderboard" => Texts.Settings.ImportedPlayScoreBoard(),
            "ui.showResultsScreenStats" => Texts.Settings.ImportedResultStatistics(),
            "ui.showPPInTopBar" => Texts.Settings.ImportedTopBarPoints(),
            "ui.alertForUpdates" => Texts.Settings.ImportedUpdateNotices(),

            "performance.frameRateCap" => Texts.Settings.ImportedFrameLimit(),
            "performance.desynchronizedCanvas" => Texts.Settings.ImportedLowDelayDrawing(),
            "online.disablePresence" => Texts.Settings.ImportedOnlineHiding(),

            "keybinds.escape" => Texts.Settings.ImportedLeaveKey(),
            "keybinds.retry" => Texts.Settings.ImportedRetryKey(),
            "keybinds.pause" => Texts.Settings.ImportedPauseKey(),
            "keybinds.fullscreen" => Texts.Settings.ImportedFullscreenKey(),
            "keybinds.select" => Texts.Settings.ImportedConfirmChoiceKey(),
            "keybinds.randomSelection" => Texts.Settings.ImportedRandomSongKey(),
            "keybinds.freeTyping" => Texts.Settings.FreeTypingKey(),
            "keybinds.leaderboard" => Texts.Settings.ImportedScoreBoardKey(),

            "background.backgroundImageOpacity" => Texts.Settings.ImportedSongPictureVisibility(),
            "background.backgroundVideoEnabled" => Texts.Settings.ImportedVideoSwitch(),
            "background.backgroundVideoOpacity" => Texts.Settings.ImportedVideoVisibility(),
            "background.color" => Texts.Settings.BackdropColour(),

            "editor.musicVolume" => Texts.Settings.ImportedEditorMusicVolume(),
            "editor.hitsoundVolume" => Texts.Settings.ImportedEditorHitVolume(),
            "editor.backgroundOpacity" => Texts.Settings.ImportedEditorPictureVisibility(),
            "editor.classicTimeline" => Texts.Settings.ImportedEditorOldTimeline(),
            "editor.advanceOnPlace" => Texts.Settings.ImportedEditorAutoAdvance(),

            "skin.activeSkinType" => Texts.Settings.ImportedSkinKind(),
            "skin.activeSkinName" => Texts.Settings.ImportedSkinName(),

            "skin.customColors.keyColor" => Texts.Settings.ImportedKeyColour(),
            "skin.customColors.keyBorderColor" => Texts.Settings.ImportedKeyEdgeColour(),
            "skin.customColors.keyBorderThickness" => Texts.Settings.ImportedKeyEdgeWidth(),
            "skin.customColors.keyPressedColor" => Texts.Settings.ImportedPressedKeyColour(),
            "skin.customColors.keyPressedBorderColor" => Texts.Settings.ImportedPressedEdgeColour(),
            "skin.customColors.keyHoverColor" => Texts.Settings.ImportedPointedKeyColour(),
            "skin.customColors.keyHoverBorderColor" => Texts.Settings.ImportedPointedEdgeColour(),
            "skin.customColors.keyLabelEnabled" => Texts.Settings.ImportedKeyLettersSwitch(),
            "skin.customColors.keyLabelColor" => Texts.Settings.ImportedLetterColour(),
            "skin.customColors.keyLabelSize" => Texts.Settings.KeyLetterSize(),
            "skin.customColors.keyLabelPressedColor" => Texts.Settings.ImportedPressedLetterColour(),
            "skin.customColors.keyLabelHoverColor" => Texts.Settings.ImportedPointedLetterColour(),
            "skin.customColors.approachCircleColor" => Texts.Settings.ImportedRingColour(),
            "skin.customColors.approachCircleThickness" => Texts.Settings.ImportedRingLineWidth(),
            "skin.customColors.approachCircleGlowColor" => Texts.Settings.ImportedRingLightColour(),
            "skin.customColors.approachCircleSelectedColor" => Texts.Settings.ImportedRingSelectedColour(),
            "skin.customColors.holdNoteColor" => Texts.Settings.ImportedHoldNoteColour(),
            "skin.customColors.holdNoteBorderColor" => Texts.Settings.ImportedHoldEdgeColour(),
            "skin.customColors.holdNoteActiveColor" => Texts.Settings.ImportedHeldNoteColour(),
            "skin.customColors.holdNoteOpacity" => Texts.Settings.ImportedHoldNoteOpacity(),
            "skin.customColors.holdNoteThickness" => Texts.Settings.ImportedHoldNoteWidth(),
            "skin.customColors.simultaneousNotesEnabled" => Texts.Settings.ImportedTogetherNoteSwitch(),
            "skin.customColors.ignoreSimultaneousForHoldNotes" => Texts.Settings.ImportedTogetherWithoutHolds(),
            "skin.customColors.simultaneousNoteColor" => Texts.Settings.ImportedTogetherNoteColour(),
            "skin.customColors.simultaneousNoteGlowColor" => Texts.Settings.ImportedTogetherNoteLight(),
            "skin.customColors.snapColoringEnabled" => Texts.Settings.BeatColouring(),
            "skin.customColors.snapColors.relativeSnapMode" => Texts.Settings.ImportedBeatRounding(),
            "skin.customColors.snapColors.holdNoteSnapColoringEnabled" => Texts.Settings.ImportedHoldBeatColouring(),
            "skin.customColors.snapColors.holdContinuous" => Texts.Settings.ImportedFormerHoldShade(),
            "skin.customColors.snapColors.holdContinuousActive" => Texts.Settings.ImportedFormerHeldShade(),
            "skin.customColors.snapColors.holdContinuousOpacity" => Texts.Settings.ImportedFormerHoldOpacity(),

            // The custom colours older files carry.
            "skin.customColors.border" => Texts.Settings.ImportedOldEdgeColour(),
            "skin.customColors.label" => Texts.Settings.ImportedOldLetterColour(),
            "skin.customColors.labelSize" => Texts.Settings.ImportedOldLetterSize(),
            "skin.customColors.background" => Texts.Settings.ImportedOldBackdropColour(),
            "skin.customColors.keyBackground" => Texts.Settings.ImportedOldKeyColour(),
            "skin.customColors.keyActive" => Texts.Settings.ImportedOldPressedColour(),
            "skin.customColors.keyHover" => Texts.Settings.ImportedOldPointedColour(),
            "skin.customColors.approachCircle" => Texts.Settings.ImportedOldRingColour(),
            "skin.customColors.holdNote" => Texts.Settings.ImportedOldHoldColour(),
            "skin.customColors.holdNoteActive" => Texts.Settings.ImportedOldHeldColour(),
            "skin.customColors.keyColors" => Texts.Settings.ImportedPerKeyColours(),
            "skin.customColors.keyPressedColors" => Texts.Settings.ImportedPerKeyPressed(),
            "skin.customColors.keyBorderColors" => Texts.Settings.ImportedPerKeyEdges(),
            "skin.customColors.keyLabelColors" => Texts.Settings.ImportedPerKeyLetters(),
            "skin.customColors.keyHoverColors" => Texts.Settings.ImportedPerKeyPointed(),
            "skin.customColors.keyApproachCircles" => Texts.Settings.ImportedPerKeyRings(),
            "skin.customColors.keyHoldNotes" => Texts.Settings.ImportedPerKeyHolds(),
            "skin.customColors.keyHoldNotesActive" => Texts.Settings.ImportedPerKeyHeld(),
            "skin.customColors.keyPressedLightColor" => Texts.Settings.ImportedOldPressedLight(),
            "skin.customColors.holdContinuous" => Texts.Settings.ImportedOutdatedHoldColour(),
            "skin.customColors.holdContinuousActive" => Texts.Settings.ImportedOutdatedHeldColour(),
            "skin.customColors.holdContinuousOpacity" => Texts.Settings.ImportedOutdatedHoldOpacity(),
            "skin.customColors." + TypingSkinKeys.TextSize => Texts.Settings.ImportedTypedTextSize(),
            "skin.customColors." + TypingSkinKeys.Padding => Texts.Settings.ImportedTextBoxPadding(),
            "skin.customColors." + TypingSkinKeys.BackgroundColor => Texts.Settings.ImportedTextBoxColour(),
            "skin.customColors." + TypingSkinKeys.BorderColor => Texts.Settings.ImportedTextBoxEdge(),
            "skin.customColors." + TypingSkinKeys.CorrectCharColor => Texts.Settings.ImportedRightLetterColour(),
            "skin.customColors." + TypingSkinKeys.IncorrectCharColor => Texts.Settings.ImportedMistypedLetterColour(),
            "skin.customColors." + TypingSkinKeys.CurrentCharColor => Texts.Settings.ImportedPresentLetterColour(),
            "skin.customColors." + TypingSkinKeys.PendingCharColor => Texts.Settings.ImportedLaterLetterColour(),
            "skin.customColors." + TypingSkinKeys.TimeBarColor => Texts.Settings.ImportedCountdownBarColour(),
            "skin.customColors." + TypingSkinKeys.TimeBarTrackColor => Texts.Settings.ImportedCountdownTrackColour(),
            _ => null
        };

        /// <summary>Custom colours the skin import does not map, whatever the skin type.</summary>
        public static readonly IReadOnlyDictionary<string, Skipped> IgnoredCustomColours = BuildIgnoredCustomColours();

        /// <summary>Custom colours a custom skin draws from; for any other skin type the game does not read them.</summary>
        public static readonly IReadOnlySet<string> CustomSkinColourKeys = new HashSet<string>
        {
            "keyColor", "keyBorderColor", "keyBorderThickness", "keyPressedColor", "keyLabelEnabled", "keyLabelColor", "keyLabelSize",
            "keyLabelPressedColor", "approachCircleColor", "approachCircleThickness", "holdNoteColor", "holdNoteActiveColor",
            "holdNoteBorderColor", "holdNoteOpacity",
        };

        private static Dictionary<string, Skipped> BuildIgnoredCustomColours()
        {
            var table = new Dictionary<string, Skipped>();

            foreach (string key in new[]
            {
                "keyPressedBorderColor", "keyHoverBorderColor", "approachCircleGlowColor", "approachCircleSelectedColor", "holdNoteThickness",
            })
                table[key] = new Skipped(IgnoreReason.NoEffectInGame, ImportNote.SettingInert);

            // The game's custom skin draws its keys and notes from the keys above only; these belong to its older per-key skins.
            foreach (string key in new[]
            {
                "border", "label", "labelSize", "background", "keyBackground", "keyActive", "keyHover", "approachCircle", "holdNote",
                "holdNoteActive", "keyColors", "keyPressedColors", "keyBorderColors", "keyLabelColors", "keyHoverColors", "keyApproachCircles",
            })
                table[key] = new Skipped(IgnoreReason.NoEffectInGame, ImportNote.OutdatedSkinValue);

            foreach (string key in new[] { "keyHoverColor", "keyLabelHoverColor" })
                table[key] = new Skipped(IgnoreReason.NotSupportedYet, ImportNote.PointerAbsent);

            table["simultaneousNoteGlowColor"] = new Skipped(IgnoreReason.NotSupportedYet, ImportNote.ChordglowAbsent);
            table["keyHoldNotes"] = new Skipped(IgnoreReason.NotSupportedYet, ImportNote.PerkeyLongs);
            table["keyHoldNotesActive"] = new Skipped(IgnoreReason.NotSupportedYet, ImportNote.PerkeyLongs);

            foreach (string key in new[] { "keyPressedLightColor", "holdContinuous", "holdContinuousActive", "holdContinuousOpacity" })
                table[key] = new Skipped(IgnoreReason.OlderGameVersion, ImportNote.SettingRemoved);

            return table;
        }
    }
}
