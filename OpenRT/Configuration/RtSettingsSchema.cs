using System.Collections.Generic;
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
    /// What an import does with the Rhythm Typer settings it does not map: why each is left out. Keys are
    /// "group.key" (and "skin.customColors.key" for the player's custom colours).
    /// </summary>
    internal static class RtSettingsSchema
    {
        public readonly record struct Skipped(IgnoreReason Reason, string Note);

        public static readonly string[] ShapeTypes = { "circle", "square", "rounded_square", "heart", "star", "hexagon", "diamond", "triangle" };

        public static readonly string[] ApproachEasings =
        {
            "linear", "cubicIn", "cubicOut", "cubicInOut", "expoIn", "expoOut", "expoInOut", "bounceOut", "backOut", "stepped",
        };

        public static readonly string[] SkinTypes = { "default", "custom", "rts" };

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

        public const string RemovedFromGame = "the live game no longer has this setting";
        public const string NeverRead = "the game stores this setting but never reads it";
        private const string NotInOpenRt = "OpenRT has no matching feature yet";
        private const string OnlineService = "only matters to the online service";
        private const string WebAppOnly = "belongs to the web app and has no counterpart in OpenRT";
        public const string CustomSkinOnly = "only the game's custom skin reads this, and the export's skin is not custom";

        /// <summary>Settings of the main groups that are not mapped.</summary>
        public static readonly IReadOnlyDictionary<string, Skipped> Ignored = new Dictionary<string, Skipped>
        {
            ["audio.autoplayMusic"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),
            ["audio.muteWhenInactive"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),
            ["audio.hitsoundSet"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no hitsound sets yet"),
            ["audio.metronomeEnabled"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no metronome yet"),
            ["audio.metronomeVolume"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no metronome yet"),
            ["audio.downbeatEnabled"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no metronome yet"),
            ["audio.enableBeatmapHitsounds"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),
            ["audio.onlineOffsets"] = new(IgnoreReason.OnlineOnly, "shared audio offsets come from the online service"),

            ["visual.glowHitEffects"] = new(IgnoreReason.NoEffectInGame, NeverRead),
            ["visual.cornerRadius"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no corner radius setting for rounded keys"),
            ["visual.blurBeatmapBackgrounds"] = new(IgnoreReason.NotSupportedYet, "OpenRT does not blur song select backgrounds yet"),
            ["visual.showTimelineWaveform"] = new(IgnoreReason.NotApplicable, "belongs to the beatmap editor"),

            ["game.approachCircleFadeIn"] = new(IgnoreReason.OlderGameVersion, RemovedFromGame),
            ["game.snapColoring"] = new(IgnoreReason.NoEffectInGame, "the game reads the snap colouring switch from the custom colours instead"),
            ["game.frameRateCap"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no frame rate cap setting yet"),
            ["game.extendedLimits"] = new(IgnoreReason.NotApplicable, "OpenRT always allows the wide ranges"),
            ["game.rateChangeEnabled"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no rate change setting yet"),
            ["game.customPlaybackRate"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no rate change setting yet"),
            ["game.preservePitch"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no rate change setting yet"),
            ["game.alertForUpdates"] = new(IgnoreReason.NotApplicable, WebAppOnly),
            ["game.desynchronizedCanvas"] = new(IgnoreReason.NotApplicable, WebAppOnly),
            ["game.showPPInTopBar"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),
            ["game.touchscreenInput"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),
            ["game.reverseMod"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no reverse mod yet"),
            ["game.randomNotePlacement"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no random placement mod yet"),
            ["game.horizontalMirror"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no mirror mod yet"),
            ["game.verticalMirror"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no mirror mod yet"),
            ["game.showResultsScreenStats"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),
            ["game.inGameLeaderboard"] = new(IgnoreReason.OnlineOnly, OnlineService),
            ["game.scoreV2"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),
            ["game.livePP"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),
            ["game.anchorExtendedLayouts"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),
            ["game.disablePresence"] = new(IgnoreReason.OnlineOnly, OnlineService),

            ["keybinds.escape"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no key bindings setting yet"),
            ["keybinds.retry"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no key bindings setting yet"),
            ["keybinds.pause"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no key bindings setting yet"),
            ["keybinds.fullscreen"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no key bindings setting yet"),
            ["keybinds.select"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no key bindings setting yet"),
            ["keybinds.randomSelection"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no key bindings setting yet"),
            ["keybinds.leaderboard"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no key bindings setting yet"),

            ["background.backgroundVideoOpacity"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no background video yet"),
            ["background.backgroundVideoEnabled"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no background video yet"),

            ["editor.musicVolume"] = new(IgnoreReason.NotApplicable, "belongs to the beatmap editor"),
            ["editor.hitsoundVolume"] = new(IgnoreReason.NotApplicable, "belongs to the beatmap editor"),
            ["editor.backgroundOpacity"] = new(IgnoreReason.NotApplicable, "belongs to the beatmap editor"),

            ["ui.scale"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no interface scale setting yet"),
            ["ui.theme"] = new(IgnoreReason.NotSupportedYet, "OpenRT has no interface themes of this kind yet"),
            ["ui.solidScoreBarColors"] = new(IgnoreReason.NotApplicable, WebAppOnly),
            ["ui.hideGameplayUI"] = new(IgnoreReason.NotSupportedYet, NotInOpenRt),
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
                table[key] = new Skipped(IgnoreReason.NoEffectInGame, NeverRead);

            // The game's custom skin draws its keys and notes from the keys above only; these belong to its older per-key skins.
            foreach (string key in new[]
            {
                "border", "label", "labelSize", "background", "keyBackground", "keyActive", "keyHover", "approachCircle", "holdNote",
                "holdNoteActive", "keyColors", "keyPressedColors", "keyBorderColors", "keyLabelColors", "keyHoverColors", "keyApproachCircles",
            })
                table[key] = new Skipped(IgnoreReason.NoEffectInGame, "the game's custom skin does not read this older per-key setting");

            foreach (string key in new[] { "keyHoverColor", "keyLabelHoverColor" })
                table[key] = new Skipped(IgnoreReason.NotSupportedYet, "OpenRT keys have no hover look");

            table["simultaneousNoteGlowColor"] = new Skipped(IgnoreReason.NotSupportedYet, "OpenRT has no separate glow colour for simultaneous notes");
            table["keyHoldNotes"] = new Skipped(IgnoreReason.NotSupportedYet, "per-key hold colours are not imported");
            table["keyHoldNotesActive"] = new Skipped(IgnoreReason.NotSupportedYet, "per-key hold colours are not imported");

            foreach (string key in new[] { "keyPressedLightColor", "holdContinuous", "holdContinuousActive", "holdContinuousOpacity" })
                table[key] = new Skipped(IgnoreReason.OlderGameVersion, RemovedFromGame);

            return table;
        }
    }
}
