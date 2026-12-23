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
        public readonly record struct Skipped(IgnoreReason Reason, string Note);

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

        public const string RemovedFromGame = "Rhythm Typer no longer has this setting";
        public const string NeverRead = "does nothing in Rhythm Typer";
        public const string UnknownName = "Rhythm Typer has no setting of this name";
        private const string NotInOpenRt = "OpenRT has no matching feature yet";
        private const string OnlineService = "only matters for online play";
        private const string WebAppOnly = "only for the Rhythm Typer website";
        private const string EditorOnly = "only for Rhythm Typer's map editor";
        public const string CustomSkinOnly = "only used by Rhythm Typer's custom skin, which this file does not use";

        /// <summary>Settings of the main groups that have no counterpart in OpenRT, by the place the game keeps them now.</summary>
        public static readonly IReadOnlyDictionary<string, Skipped> Ignored = new Dictionary<string, Skipped>
        {
            ["audio.autoplayMusic"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),
            ["audio.muteWhenInactive"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),
            ["audio.hitsoundSet"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no hitsound sets yet"),
            ["audio.metronomeEnabled"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no metronome yet"),
            ["audio.metronomeVolume"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no metronome yet"),
            ["audio.downbeatEnabled"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no metronome yet"),
            ["audio.enableMapHitsounds"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),
            ["audio.hitsoundsOnTime"] = new(IgnoreReason.NotSupportedYet, "OpenRT plays hit sounds when you press"),
            ["timing.onlineOffsets"] = new(IgnoreReason.OnlineOnly, "shared offsets come from Rhythm Typer's servers"),

            ["keyboard.anchorExtendedLayouts"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),

            ["visual.glowHitEffects"] = new(IgnoreReason.NoEffectInGame, NeverRead),
            ["visual.cornerRadius"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no corner radius setting for rounded keys"),
            ["visual.blurMapBackgrounds"] = new(IgnoreReason.NotSupportedYet, "OpenRT does not blur song select backgrounds yet"),
            ["visual.showTimelineWaveform"] = new(IgnoreReason.NotApplicable, EditorOnly),
            ["visual.blockBridgeThickness"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no setting for how thick linked notes are"),
            ["visual.mineSpikeLength"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no setting for the spikes of mines"),
            ["visual.burstFadeDuration"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no setting for how burst notes fade"),

            ["game.approachCircleFadeIn"] = new(IgnoreReason.OlderGameVersion, RemovedFromGame),
            ["game.snapColoring"] = new(IgnoreReason.NoEffectInGame, NeverRead),
            ["game.extendedLimits"] = new(IgnoreReason.NotApplicable, "OpenRT always allows the wide ranges"),
            ["game.rateChangeEnabled"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no rate change setting yet"),
            ["game.touchscreenInput"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),
            ["game.reverseMod"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no reverse mod yet"),
            ["game.randomNotePlacement"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no random placement mod yet"),
            ["game.horizontalMirror"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no mirror mod for typing yet"),
            ["game.verticalMirror"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no mirror mod for typing yet"),

            ["mods.customPlaybackRate"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no rate change setting yet"),
            ["mods.preservePitch"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no rate change setting yet"),

            ["ui.scale"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no interface scale setting yet"),
            ["ui.themeBackground"] = new(IgnoreReason.NotSupportedYet, "OpenRT's menus are light or dark instead of a background color"),
            ["ui.solidScoreBarColors"] = new(IgnoreReason.NotApplicable, WebAppOnly),
            ["ui.hideGameplayUI"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),
            ["ui.livePP"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),
            ["ui.scoreV2"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),
            ["ui.inGameLeaderboard"] = new(IgnoreReason.OnlineOnly, OnlineService),
            ["ui.showResultsScreenStats"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),
            ["ui.showPPInTopBar"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),
            ["ui.alertForUpdates"] = new(IgnoreReason.NotApplicable, WebAppOnly),

            ["performance.frameRateCap"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no frame rate cap setting yet"),
            ["performance.desynchronizedCanvas"] = new(IgnoreReason.NotApplicable, WebAppOnly),

            ["online.disablePresence"] = new(IgnoreReason.OnlineOnly, OnlineService),

            ["keybinds.escape"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no key bindings setting yet"),
            ["keybinds.retry"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no key bindings setting yet"),
            ["keybinds.pause"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no key bindings setting yet"),
            ["keybinds.fullscreen"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no key bindings setting yet"),
            ["keybinds.select"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no key bindings setting yet"),
            ["keybinds.randomSelection"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no key bindings setting yet"),
            ["keybinds.leaderboard"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no key bindings setting yet"),

            ["background.backgroundVideoOpacity"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no background video yet"),
            ["background.backgroundVideoEnabled"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no background video yet"),

            ["editor.musicVolume"] = new(IgnoreReason.NotApplicable, EditorOnly),
            ["editor.hitsoundVolume"] = new(IgnoreReason.NotApplicable, EditorOnly),
            ["editor.backgroundOpacity"] = new(IgnoreReason.NotApplicable, EditorOnly),
            ["editor.classicTimeline"] = new(IgnoreReason.NotApplicable, EditorOnly),
            ["editor.advanceOnPlace"] = new(IgnoreReason.NotApplicable, EditorOnly),
        };

        // What a player calls each setting. Most are the labels of the game's settings screen, some shortened or reworded; a
        // setting the screen does not show has a few plain words.
        private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
        {
            ["version"] = "File version",
            ["exportDate"] = "Export date",

            ["audio.masterVolume"] = "Master volume",
            ["audio.musicVolume"] = "Music volume",
            ["audio.hitsoundVolume"] = "Hitsound volume",
            ["audio.buttonVolume"] = "Button volume",
            ["audio.metronomeVolume"] = "Metronome volume",
            ["audio.metronomeEnabled"] = "Metronome",
            ["audio.downbeatEnabled"] = "Metronome downbeat",
            ["audio.autoplayMusic"] = "Autoplay music",
            ["audio.muteWhenInactive"] = "Mute when inactive",
            ["audio.enableMapHitsounds"] = "Map hitsounds",
            ["audio.hitsoundsOnTime"] = "Hitsounds on note time",
            ["audio.hitsoundSet"] = "Hitsound set",

            ["timing.audioOffset"] = "Audio offset",
            ["timing.visualOffset"] = "Visual offset",
            ["timing.releaseOffset"] = "Hold release offset",
            ["timing.onlineOffsets"] = "Online offsets",

            ["keyboard.size"] = "Key size",
            ["keyboard.spacing"] = "Key spacing",
            ["keyboard.rowSpacing"] = "Row spacing",
            ["keyboard.offsetX"] = "Keyboard position, sideways",
            ["keyboard.offsetY"] = "Keyboard position, up and down",
            ["keyboard.rowOffsets"] = "Row stagger",
            ["keyboard.split"] = "Keyboard split",
            ["keyboard.layout"] = "Keyboard layout",
            ["keyboard.anchorExtendedLayouts"] = "Anchor extra keys to 30k",

            ["visual.approachRate"] = "Approach rate",
            ["visual.approachEasing"] = "Approach easing",
            ["visual.approachCircleStartScale"] = "Approach circle start scale",
            ["visual.reverseApproachCircles"] = "Reverse approach circles",
            ["visual.mixedApproach"] = "Mixed approach",
            ["visual.combinedApproach"] = "Combined approach",
            ["visual.hiddenApproach"] = "Hidden",
            ["visual.hiddenFadePoint"] = "Fade threshold",
            ["visual.noteFadeInDuration"] = "Note fade in",
            ["visual.noteFadeDuration"] = "Note fade out",
            ["visual.typingFadeDuration"] = "Typing section fade",
            ["visual.shapeType"] = "Key shape",
            ["visual.cornerRadius"] = "Corner radius",
            ["visual.appearingKeysOpacity"] = "Appearing keys opacity",
            ["visual.particlesEnabled"] = "Particles",
            ["visual.keyPressGlowIntensity"] = "Key press glow",
            ["visual.hitGlowIntensity"] = "Hit glow",
            ["visual.keyPressAnimation"] = "Key press animation",
            ["visual.hidePerfectJudgments"] = "Hide perfect judgments",
            ["visual.blurMapBackgrounds"] = "Blur backgrounds",
            ["visual.showTimelineWaveform"] = "Timeline waveform",
            ["visual.blockBridgeThickness"] = "Bridge thickness",
            ["visual.mineSpikeLength"] = "Mine spike length",
            ["visual.burstFadeDuration"] = "Burst note fade",
            ["visual.glowHitEffects"] = "Glow hit effects",

            ["game.initialDelay"] = "Initial delay",
            ["game.retryDelay"] = "Retry delay",
            ["game.extendedLimits"] = "Extended limits",
            ["game.customODEnabled"] = "Custom OD switch",
            ["game.approachCircleFadeIn"] = "Approach circle fade in",
            ["game.snapColoring"] = "Snap coloring (old switch)",
            ["game.rateChangeEnabled"] = "Rate change",
            ["game.touchscreenInput"] = "Touchscreen input",
            ["game.reverseMod"] = "Reverse mod",
            ["game.randomNotePlacement"] = "Random note placement",
            ["game.horizontalMirror"] = "Mirror left to right",
            ["game.verticalMirror"] = "Mirror top to bottom",

            ["mods.customPlaybackRate"] = "Custom rate",
            ["mods.preservePitch"] = "Keep pitch",
            ["mods.customOD"] = "Custom OD",

            ["ui.scale"] = "UI scale",
            ["ui.theme"] = "Theme",
            ["ui.themeBackground"] = "Theme background",
            ["ui.themeAccent"] = "Theme accent",
            ["ui.solidScoreBarColors"] = "Solid score bar colors",
            ["ui.hideGameplayUI"] = "Hide gameplay UI",
            ["ui.showCapsLockIndicator"] = "Caps lock indicator",
            ["ui.urBarScale"] = "Timing bar size",
            ["ui.livePP"] = "Live PP counter",
            ["ui.scoreV2"] = "ScoreV2 display",
            ["ui.inGameLeaderboard"] = "In-game leaderboard",
            ["ui.showResultsScreenStats"] = "Results screen stats",
            ["ui.showPPInTopBar"] = "PP in top bar",
            ["ui.alertForUpdates"] = "Update alerts",

            ["performance.frameRateCap"] = "Frame rate cap",
            ["performance.desynchronizedCanvas"] = "Desynchronized canvas",
            ["online.disablePresence"] = "Hide from online players",

            ["keybinds.escape"] = "Back key",
            ["keybinds.retry"] = "Retry key",
            ["keybinds.pause"] = "Pause key",
            ["keybinds.fullscreen"] = "Fullscreen key",
            ["keybinds.select"] = "Select key",
            ["keybinds.randomSelection"] = "Random song key",
            ["keybinds.freeTyping"] = "Free typing key",
            ["keybinds.leaderboard"] = "Leaderboard key",

            ["background.backgroundImageOpacity"] = "Background image",
            ["background.backgroundVideoEnabled"] = "Video backgrounds",
            ["background.backgroundVideoOpacity"] = "Background video",
            ["background.color"] = "Background color",

            ["editor.musicVolume"] = "Editor music volume",
            ["editor.hitsoundVolume"] = "Editor hitsound volume",
            ["editor.backgroundOpacity"] = "Editor background",
            ["editor.classicTimeline"] = "Editor classic timeline",
            ["editor.advanceOnPlace"] = "Editor move on after placing",

            ["skin.activeSkinType"] = "Skin",
            ["skin.activeSkinName"] = "Skin name",

            ["skin.customColors.keyColor"] = "Key color",
            ["skin.customColors.keyBorderColor"] = "Key border color",
            ["skin.customColors.keyBorderThickness"] = "Key border thickness",
            ["skin.customColors.keyPressedColor"] = "Pressed key color",
            ["skin.customColors.keyPressedBorderColor"] = "Pressed key border color",
            ["skin.customColors.keyHoverColor"] = "Hovered key color",
            ["skin.customColors.keyHoverBorderColor"] = "Hovered key border color",
            ["skin.customColors.keyLabelEnabled"] = "Key labels",
            ["skin.customColors.keyLabelColor"] = "Label color",
            ["skin.customColors.keyLabelSize"] = "Label size",
            ["skin.customColors.keyLabelPressedColor"] = "Pressed label color",
            ["skin.customColors.keyLabelHoverColor"] = "Hovered label color",
            ["skin.customColors.approachCircleColor"] = "Approach circle color",
            ["skin.customColors.approachCircleThickness"] = "Approach circle thickness",
            ["skin.customColors.approachCircleGlowColor"] = "Approach circle glow",
            ["skin.customColors.approachCircleSelectedColor"] = "Selected approach circle",
            ["skin.customColors.holdNoteColor"] = "Hold note color",
            ["skin.customColors.holdNoteBorderColor"] = "Hold note border color",
            ["skin.customColors.holdNoteActiveColor"] = "Held note color",
            ["skin.customColors.holdNoteOpacity"] = "Hold note opacity",
            ["skin.customColors.holdNoteThickness"] = "Hold note thickness",
            ["skin.customColors.simultaneousNotesEnabled"] = "Color notes hit together",
            ["skin.customColors.ignoreSimultaneousForHoldNotes"] = "Leave holds out of notes hit together",
            ["skin.customColors.simultaneousNoteColor"] = "Color of notes hit together",
            ["skin.customColors.simultaneousNoteGlowColor"] = "Glow of notes hit together",
            ["skin.customColors.snapColoringEnabled"] = "Snap coloring",
            ["skin.customColors.snapColors.relativeSnapMode"] = "Snap coloring mode",
            ["skin.customColors.snapColors.holdNoteSnapColoringEnabled"] = "Snap coloring on holds",
            ["skin.customColors.snapColors.holdContinuous"] = "Old snap hold color",
            ["skin.customColors.snapColors.holdContinuousActive"] = "Old snap held color",
            ["skin.customColors.snapColors.holdContinuousOpacity"] = "Old snap hold opacity",

            // The custom colours older files carry.
            ["skin.customColors.border"] = "Old key border color",
            ["skin.customColors.label"] = "Old label color",
            ["skin.customColors.labelSize"] = "Old label size",
            ["skin.customColors.background"] = "Old background color",
            ["skin.customColors.keyBackground"] = "Old key color",
            ["skin.customColors.keyActive"] = "Old pressed key color",
            ["skin.customColors.keyHover"] = "Old hovered key color",
            ["skin.customColors.approachCircle"] = "Old approach circle color",
            ["skin.customColors.holdNote"] = "Old hold note color",
            ["skin.customColors.holdNoteActive"] = "Old held note color",
            ["skin.customColors.keyColors"] = "Single key colors",
            ["skin.customColors.keyPressedColors"] = "Single pressed key colors",
            ["skin.customColors.keyBorderColors"] = "Single key border colors",
            ["skin.customColors.keyLabelColors"] = "Single key label colors",
            ["skin.customColors.keyHoverColors"] = "Single hovered key colors",
            ["skin.customColors.keyApproachCircles"] = "Single key approach colors",
            ["skin.customColors.keyHoldNotes"] = "Single key hold colors",
            ["skin.customColors.keyHoldNotesActive"] = "Single key held colors",
            ["skin.customColors.keyPressedLightColor"] = "Old pressed key light",
            ["skin.customColors.holdContinuous"] = "Old continuous hold color",
            ["skin.customColors.holdContinuousActive"] = "Old continuous held color",
            ["skin.customColors.holdContinuousOpacity"] = "Old continuous hold opacity",
            ["skin.customColors." + TypingSkinKeys.TextSize] = "Typing text size",
            ["skin.customColors." + TypingSkinKeys.Padding] = "Typing box padding",
            ["skin.customColors." + TypingSkinKeys.BackgroundColor] = "Typing box color",
            ["skin.customColors." + TypingSkinKeys.BorderColor] = "Typing box border",
            ["skin.customColors." + TypingSkinKeys.CorrectCharColor] = "Typed letter color",
            ["skin.customColors." + TypingSkinKeys.IncorrectCharColor] = "Wrong letter color",
            ["skin.customColors." + TypingSkinKeys.CurrentCharColor] = "Current letter color",
            ["skin.customColors." + TypingSkinKeys.PendingCharColor] = "Upcoming letter color",
            ["skin.customColors." + TypingSkinKeys.TimeBarColor] = "Time bar color",
            ["skin.customColors." + TypingSkinKeys.TimeBarTrackColor] = "Empty time bar color",
        };

        /// <summary>
        /// What a player calls the setting an export keeps at <paramref name="path"/>. A setting nothing is known about keeps
        /// its path, which is all that identifies it.
        /// </summary>
        public static string NameOf(string path)
        {
            const string snap = "skin.customColors.snapColors.";
            const string layouts = "layouts.customLayouts.";
            if (Names.TryGetValue(Canonical(path), out string? name)) return name;
            if (path.StartsWith(snap, StringComparison.Ordinal) && SnapDivisors.Contains(path[snap.Length..]))
                return $"Snap color 1/{path[snap.Length..]}";
            return path.StartsWith(layouts, StringComparison.Ordinal) ? "Custom keyboard layout" : path;
        }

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
                table[key] = new Skipped(IgnoreReason.NoEffectInGame, NeverRead);

            // The game's custom skin draws its keys and notes from the keys above only; these belong to its older per-key skins.
            foreach (string key in new[]
            {
                "border", "label", "labelSize", "background", "keyBackground", "keyActive", "keyHover", "approachCircle", "holdNote",
                "holdNoteActive", "keyColors", "keyPressedColors", "keyBorderColors", "keyLabelColors", "keyHoverColors", "keyApproachCircles",
            })
                table[key] = new Skipped(IgnoreReason.NoEffectInGame, "an old setting that Rhythm Typer's custom skin ignores");

            foreach (string key in new[] { "keyHoverColor", "keyLabelHoverColor" })
                table[key] = new Skipped(IgnoreReason.NotSupportedYet, "OpenRT keys have no hover look");

            table["simultaneousNoteGlowColor"] = new Skipped(IgnoreReason.NotSupportedYet, "OpenRT has no separate glow for notes hit together");
            table["keyHoldNotes"] = new Skipped(IgnoreReason.NotSupportedYet, "OpenRT does not bring over hold colors for single keys");
            table["keyHoldNotesActive"] = new Skipped(IgnoreReason.NotSupportedYet, "OpenRT does not bring over hold colors for single keys");

            foreach (string key in new[] { "keyPressedLightColor", "holdContinuous", "holdContinuousActive", "holdContinuousOpacity" })
                table[key] = new Skipped(IgnoreReason.OlderGameVersion, RemovedFromGame);

            return table;
        }
    }
}
