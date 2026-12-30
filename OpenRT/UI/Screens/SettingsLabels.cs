using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Gameplay;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.Threading;

namespace OpenRT.UI.Screens
{
    /// <summary>
    /// The text the settings screen shows for a value, and the options its dropdowns list. Values are formatted with the
    /// invariant culture so the decimal separator does not change with the system's region. Timings are whole
    /// milliseconds; delays that are whole tenths of a second read in seconds.
    /// </summary>
    public static class SettingsLabels
    {
        /// <summary>The key shapes in the order the Key shape dropdown lists them.</summary>
        public static IReadOnlyList<string> ShapeIds { get; } =
            new[] { "circle", "rounded_square", "heart", "star", "hexagon", "diamond", "triangle", "triangle_flipped", "square" };

        private static string Number(double value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

        /// <summary>"1300 ms".</summary>
        public static string Milliseconds(double milliseconds) => Texts.Common.TimeMilliseconds(Number(Math.Round(milliseconds), "0"));

        /// <summary>A time that can be switched off by setting it to zero: "Off", otherwise as <see cref="Milliseconds"/>.</summary>
        public static string MillisecondsOrOff(double milliseconds) => milliseconds <= 0.0 ? Texts.Common.SwitchOff() : Milliseconds(milliseconds);

        /// <summary>A delay in whole tenths of a second: "1.5 s".</summary>
        public static string Seconds(double milliseconds) => Texts.Settings.TimeSeconds(Number(milliseconds / 1000.0, "0.0"));

        /// <summary>A value on a 0 to 100 scale: "50%".</summary>
        public static string Percent(double value) => Texts.Common.PercentValue(Number(Math.Round(value), "0"));

        /// <summary>A factor with <paramref name="decimals"/> decimals: "1.00×".</summary>
        public static string Multiplier(double value, int decimals) => Texts.Common.FactorTimes(Number(value, "F" + decimals));

        /// <summary>"32 px".</summary>
        public static string Pixels(double value) => Texts.Common.LengthPixels(Number(Math.Round(value), "0"));

        /// <summary>"900 px/s".</summary>
        public static string PixelsPerSecond(double value) => Texts.Settings.SpeedPixels(Number(Math.Round(value), "0"));

        /// <summary>A whole number without a unit: "30".</summary>
        public static string Whole(double value) => Number(Math.Round(value), "0");

        /// <summary>
        /// A volume slider's position from 0% to 100%: "50%". The slider moves the level evenly in decibels
        /// (<see cref="AudioManager.SliderDb"/>), but a percentage reads more naturally. Only silence shows "0%": an audible
        /// level shows at least "1%".
        /// </summary>
        public static string Volume(double sliderPercent) =>
            Texts.Common.PercentValue(sliderPercent <= 0.0 ? "0" : Number(Math.Max(1.0, Math.Round(sliderPercent)), "0"));

        /// <summary>The label of an approach easing, as Rhythm Typer names it ("Cubic in-out"; "Metronome" for the stepped curve).</summary>
        public static string Easing(ApproachEasing easing) => easing switch
        {
            ApproachEasing.Linear => Texts.Settings.RingCurveLinear(),
            ApproachEasing.CubicIn => Texts.Settings.RingCurveCubicIn(),
            ApproachEasing.CubicOut => Texts.Settings.RingCurveCubicOut(),
            ApproachEasing.CubicInOut => Texts.Settings.RingCurveCubicInout(),
            ApproachEasing.ExpoIn => Texts.Settings.RingCurveExpoIn(),
            ApproachEasing.ExpoOut => Texts.Settings.RingCurveExpoOut(),
            ApproachEasing.ExpoInOut => Texts.Settings.RingCurveExpoInout(),
            ApproachEasing.BounceOut => Texts.Settings.RingCurveBounceOut(),
            ApproachEasing.BackOut => Texts.Settings.RingCurveOvershoot(),
            ApproachEasing.Stepped => Texts.Settings.RingCurveStepped(),
            _ => throw new ArgumentOutOfRangeException(nameof(easing), easing, "ERR_SETTINGS_LABEL_UNKNOWN_EASING")
        };

        public static string SnapMode(RelativeSnapMode mode) => mode switch
        {
            RelativeSnapMode.Nearest => Texts.Common.BeatRoundingClosest(),
            RelativeSnapMode.Forward => Texts.Common.BeatRoundingFollowing(),
            RelativeSnapMode.Global => Texts.Common.BeatRoundingSongGrid(),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "ERR_SETTINGS_LABEL_UNKNOWN_SNAP_MODE")
        };

        public static string JudgmentPosition(Gameplay.JudgmentPosition position) => position switch
        {
            Gameplay.JudgmentPosition.TopOfPlayfield => Texts.Settings.JudgmentPositionPlayfield(),
            Gameplay.JudgmentPosition.OnEachNote => Texts.Settings.JudgmentPositionNote(),
            _ => throw new ArgumentOutOfRangeException(nameof(position), position, "ERR_SETTINGS_LABEL_UNKNOWN_JUDGMENT_POSITION")
        };

        public static string Window(WindowMode mode) => mode switch
        {
            WindowMode.Windowed => Texts.Settings.WindowModeWindowed(),
            WindowMode.Fullscreen => Texts.Settings.WindowModeFullscreen(),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "ERR_SETTINGS_LABEL_UNKNOWN_WINDOW_MODE")
        };

        /// <summary>
        /// A frame limit on a screen of <paramref name="refreshHz"/> (0 when unknown), with the frames it allows where it is
        /// a multiple of that rate: "4x (960 FPS)".
        /// </summary>
        public static string FrameLimit(FrameLimit limit, double refreshHz) => limit switch
        {
            Configuration.FrameLimit.VSync => Texts.Settings.FrameLimitScreenMatch(),
            Configuration.FrameLimit.Refresh2x => Texts.Settings.FrameLimitMultiple(2, FramesAt(limit, refreshHz)),
            Configuration.FrameLimit.Refresh4x => Texts.Settings.FrameLimitMultiple(4, FramesAt(limit, refreshHz)),
            Configuration.FrameLimit.Refresh8x => Texts.Settings.FrameLimitMultiple(8, FramesAt(limit, refreshHz)),
            Configuration.FrameLimit.Unlimited => Texts.Settings.FrameLimitUncapped(),
            _ => throw new ArgumentOutOfRangeException(nameof(limit), limit, "ERR_SETTINGS_LABEL_UNKNOWN_FRAME_LIMIT")
        };

        public static string MenuRail(OpenRT.Configuration.MenuRailStyle style) => style switch
        {
            OpenRT.Configuration.MenuRailStyle.IconsAndLabels => Texts.Settings.SideMenuNamed(),
            OpenRT.Configuration.MenuRailStyle.IconsOnly => Texts.Settings.SideMenuPictures(),
            _ => throw new ArgumentOutOfRangeException(nameof(style), style, "ERR_SETTINGS_LABEL_UNKNOWN_MENU_RAIL")
        };

        /// <summary>What a frame limit does on a screen of <paramref name="refreshHz"/>, in one sentence.</summary>
        public static string FrameLimitDescription(FrameLimit limit, double refreshHz) => limit switch
        {
            Configuration.FrameLimit.Refresh2x or Configuration.FrameLimit.Refresh4x or Configuration.FrameLimit.Refresh8x =>
                Texts.Settings.FrameLimitMultipleDescription(FramesAt(limit, refreshHz)),
            Configuration.FrameLimit.Unlimited => Texts.Settings.FrameLimitUncappedDescription(),
            _ => Texts.Settings.FrameLimitScreenMatchDescription()
        };

        private static string FramesAt(FrameLimit limit, double refreshHz) =>
            Whole(DrawPacing.Resolve(limit, refreshHz, focused: true, minimized: false).TargetHz);

        public static string Theme(OpenRT.UI.Kit.ThemeMode mode) => mode switch
        {
            OpenRT.UI.Kit.ThemeMode.Light => Texts.Settings.MenuThemeLight(),
            OpenRT.UI.Kit.ThemeMode.Dark => Texts.Settings.MenuThemeDark(),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "ERR_SETTINGS_LABEL_UNKNOWN_THEME")
        };

        public static string ScratchSide(ScratchSide side) => side switch
        {
            Input.ScratchSide.Left => Texts.Settings.ScratchSideLeft(),
            Input.ScratchSide.Right => Texts.Settings.ScratchSideRight(),
            _ => throw new ArgumentOutOfRangeException(nameof(side), side, "ERR_SETTINGS_LABEL_UNKNOWN_SCRATCH_SIDE")
        };

        public static string ManiaNoteColouring(ManiaNoteColouring colouring) => colouring switch
        {
            OpenRT.Gameplay.ManiaNoteColouring.ByLane => Texts.Common.NoteColoursByLane(),
            OpenRT.Gameplay.ManiaNoteColouring.ByBeat => Texts.Common.NoteColoursByBeat(),
            _ => throw new ArgumentOutOfRangeException(nameof(colouring), colouring, "ERR_SETTINGS_LABEL_UNKNOWN_NOTE_COLOURING")
        };

        public static string ManiaHeldAgain(ManiaHeldAgainLook look) => look switch
        {
            ManiaHeldAgainLook.LightsUp => Texts.Settings.HeldAgainLightsUp(),
            ManiaHeldAgainLook.AsLetGo => Texts.Settings.HeldAgainAsLetGo(),
            ManiaHeldAgainLook.OwnColour => Texts.Settings.HeldAgainOwnColour(),
            _ => throw new ArgumentOutOfRangeException(nameof(look), look, "ERR_SETTINGS_LABEL_UNKNOWN_HELD_AGAIN_LOOK")
        };

        private static readonly TextBuilt<IReadOnlyList<string>> ScrollDirectionChoices = new(() => new[]
        {
            Texts.Settings.KeymodeNoteDirectionInherited(), Texts.Common.ScrollDown(), Texts.Common.ScrollUp()
        });

        private static readonly TextBuilt<IReadOnlyList<string>> ScratchSideChoices = new(() => new[]
        {
            Texts.Settings.KeymodeScratchSideInherited(), Texts.Settings.KeymodeScratchSideLeft(), Texts.Settings.KeymodeScratchSideRight()
        });

        private static readonly TextBuilt<IReadOnlyList<string>> SplitPlayfieldChoices = new(() => new[]
        {
            Texts.Settings.KeymodeSplitPlayfieldInherited(), Texts.Settings.KeymodeSplitPlayfieldHalves(), Texts.Settings.KeymodeSplitPlayfieldBlock()
        });

        public static IReadOnlyList<string> SplitPlayfieldOverrideOptions => SplitPlayfieldChoices.Value;

        public static IReadOnlyList<string> ScrollDirectionOverrideOptions => ScrollDirectionChoices.Value;

        public static IReadOnlyList<string> ScratchSideOverrideOptions => ScratchSideChoices.Value;

        public static string ModeFilterLabel(GameMode? mode) => Texts.Settings.SwitchListedMode(mode switch
        {
            GameMode.Typing => Texts.Common.TypingMode(),
            GameMode.Vsrg => Texts.Common.LaneMode(),
            _ => Texts.Settings.ListedModeAll()
        });

        public static string ModeShortName(GameMode mode) =>
            mode is GameMode.Typing or GameMode.Vsrg ? TextNames.Mode(mode) : Texts.Settings.ListedModeAll();

        public static string FolderDisplayName(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return Texts.Settings.SongFolderUnnamed();
            string trimmed = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string name = Path.GetFileName(trimmed);
            return string.IsNullOrWhiteSpace(name) ? trimmed : name;
        }

        private static readonly TextBuilt<IReadOnlyList<string>> RhythmJudgeChoices = new(() => Enumerable
            .Range(Gameplay.Scoring.RhythmJudgeRules.MinLevel, Gameplay.Scoring.RhythmJudgeRules.MaxLevel - Gameplay.Scoring.RhythmJudgeRules.MinLevel + 1)
            .Select(level => level switch
            {
                Gameplay.Scoring.RhythmJudgeRules.MinLevel => Texts.Settings.JudgingStrictnessLoosest(Texts.Common.RhythmJudgeLevel(level)),
                Gameplay.Scoring.RhythmJudgeRules.DefaultLevel => Texts.Settings.JudgingStrictnessDefault(Texts.Common.RhythmJudgeLevel(level)),
                Gameplay.Scoring.RhythmJudgeRules.MaxLevel => Texts.Settings.JudgingStrictnessTightest(Texts.Common.RhythmJudgeLevel(level)),
                _ => Texts.Common.RhythmJudgeLevel(level)
            })
            .ToList());

        /// <summary>The options of the Rhythm Judge dropdown, strictest last: option <c>i</c> is level <c>RhythmJudgeRules.MinLevel + i</c>.</summary>
        public static IReadOnlyList<string> RhythmJudgeOptions => RhythmJudgeChoices.Value;

        /// <summary>The labels of every value of an enum, in declaration order, as <paramref name="label"/> names them.</summary>
        public static IReadOnlyList<string> EnumOptions<T>(Func<T, string> label) where T : struct, Enum =>
            Enum.GetValues<T>().Select(label).ToList();

        /// <summary>
        /// A ready accent colour's name in a UI skin as the dropdown shows it: "purple" reads "Purple". A colour the game has no
        /// word for, from another UI skin, shows its own name.
        /// </summary>
        public static string AccentName(string name) => name switch
        {
            "purple" => Texts.Settings.HighlightColourPurple(),
            "blue" => Texts.Settings.HighlightColourBlue(),
            "teal" => Texts.Settings.HighlightColourTeal(),
            "orange" => Texts.Settings.HighlightColourOrange(),
            "magenta" => Texts.Settings.HighlightColourMagenta(),
            _ => Capitalized(name)
        };

        /// <summary>A shape id as the dropdown shows it: "rounded_square" reads "Rounded square". An unknown id shows itself.</summary>
        public static string Shape(string id) => id switch
        {
            "circle" => Texts.Settings.KeyShapeCircle(),
            "rounded_square" => Texts.Settings.KeyShapeRoundedSquare(),
            "heart" => Texts.Settings.KeyShapeHeart(),
            "star" => Texts.Settings.KeyShapeStar(),
            "hexagon" => Texts.Settings.KeyShapeHexagon(),
            "diamond" => Texts.Settings.KeyShapeDiamond(),
            "triangle" => Texts.Settings.KeyShapeTriangle(),
            "triangle_flipped" => Texts.Settings.KeyShapeFlippedTriangle(),
            "square" => Texts.Settings.KeyShapeSquare(),
            _ => Capitalized(id.Replace('_', ' '))
        };

        private static string Capitalized(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];

        /// <summary>The player's snap colours in beat-division order, labelled as fractions ("1/4"); a key that is not a number is skipped.</summary>
        public static IReadOnlyList<(string Label, string Hex)> SnapSwatches(IReadOnlyDictionary<string, string> colours) =>
            colours
                .Where(e => int.TryParse(e.Key, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                .OrderBy(e => int.Parse(e.Key, CultureInfo.InvariantCulture))
                .Select(e => ($"1/{e.Key}", e.Value))
                .ToList();

        /// <summary>
        /// The keyboard layouts a player can choose: the built-in QWERTY, then the player's own valid layouts by creation time
        /// and name. A stored layout that fails <see cref="KeyboardLayouts.TryCreate"/> plays as QWERTY, so it is not offered.
        /// </summary>
        public static IReadOnlyList<(string Id, string Name)> LayoutChoices(IReadOnlyDictionary<string, CustomKeyboardLayout> custom)
        {
            var choices = new List<(string Id, string Name)> { (KeyboardLayouts.QwertyId, KeyboardLayout.Qwerty.Name) };
            var valid = new List<(string Id, string Name, double Created)>();
            foreach (var (id, record) in custom)
            {
                if (KeyboardLayouts.TryCreate(id, record, out var layout)) valid.Add((id, layout.Name, record.Created));
            }
            choices.AddRange(valid
                .OrderBy(l => l.Created)
                .ThenBy(l => l.Name, StringComparer.Ordinal)
                .ThenBy(l => l.Id, StringComparer.Ordinal)
                .Select(l => (l.Id, l.Name)));
            return choices;
        }
    }
}
