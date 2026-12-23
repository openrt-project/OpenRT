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
        public static string Milliseconds(double milliseconds) => $"{Number(Math.Round(milliseconds), "0")} ms";

        /// <summary>A time that can be switched off by setting it to zero: "Off", otherwise as <see cref="Milliseconds"/>.</summary>
        public static string MillisecondsOrOff(double milliseconds) => milliseconds <= 0.0 ? "Off" : Milliseconds(milliseconds);

        /// <summary>A delay in whole tenths of a second: "1.5 s".</summary>
        public static string Seconds(double milliseconds) => $"{Number(milliseconds / 1000.0, "0.0")} s";

        /// <summary>A value on a 0 to 100 scale: "50%".</summary>
        public static string Percent(double value) => $"{Number(Math.Round(value), "0")}%";

        /// <summary>A factor with <paramref name="decimals"/> decimals: "1.00×".</summary>
        public static string Multiplier(double value, int decimals) => $"{Number(value, "F" + decimals)}×";

        /// <summary>"32 px".</summary>
        public static string Pixels(double value) => $"{Number(Math.Round(value), "0")} px";

        /// <summary>"900 px/s".</summary>
        public static string PixelsPerSecond(double value) => $"{Number(Math.Round(value), "0")} px/s";

        /// <summary>A whole number without a unit: "30".</summary>
        public static string Whole(double value) => Number(Math.Round(value), "0");

        /// <summary>
        /// A volume slider's position from 0% to 100%: "50%". The slider moves the level evenly in decibels
        /// (<see cref="AudioManager.SliderDb"/>), but a percentage reads more naturally. Only silence shows "0%": an audible
        /// level shows at least "1%".
        /// </summary>
        public static string Volume(double sliderPercent) =>
            sliderPercent <= 0.0 ? "0%" : $"{Number(Math.Max(1.0, Math.Round(sliderPercent)), "0")}%";

        /// <summary>The label of an approach easing, as Rhythm Typer names it ("Cubic in-out"; "Metronome" for the stepped curve).</summary>
        public static string Easing(ApproachEasing easing) => easing switch
        {
            ApproachEasing.Linear => "Linear",
            ApproachEasing.CubicIn => "Cubic in",
            ApproachEasing.CubicOut => "Cubic out",
            ApproachEasing.CubicInOut => "Cubic in-out",
            ApproachEasing.ExpoIn => "Expo in",
            ApproachEasing.ExpoOut => "Expo out",
            ApproachEasing.ExpoInOut => "Expo in-out",
            ApproachEasing.BounceOut => "Bounce out",
            ApproachEasing.BackOut => "Back out",
            ApproachEasing.Stepped => "Metronome",
            _ => throw new ArgumentOutOfRangeException(nameof(easing), easing, "ERR_SETTINGS_LABEL_UNKNOWN_EASING")
        };

        public static string SnapMode(RelativeSnapMode mode) => mode switch
        {
            RelativeSnapMode.Nearest => "Nearest",
            RelativeSnapMode.Forward => "Forward",
            RelativeSnapMode.Global => "Global",
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "ERR_SETTINGS_LABEL_UNKNOWN_SNAP_MODE")
        };

        public static string JudgmentPosition(Gameplay.JudgmentPosition position) => position switch
        {
            Gameplay.JudgmentPosition.TopOfPlayfield => "Top of playfield",
            Gameplay.JudgmentPosition.OnEachNote => "On each note",
            _ => throw new ArgumentOutOfRangeException(nameof(position), position, "ERR_SETTINGS_LABEL_UNKNOWN_JUDGMENT_POSITION")
        };

        public static string Window(WindowMode mode) => mode switch
        {
            WindowMode.Windowed => "Windowed",
            WindowMode.Fullscreen => "Fullscreen",
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "ERR_SETTINGS_LABEL_UNKNOWN_WINDOW_MODE")
        };

        /// <summary>
        /// A frame limit on a screen of <paramref name="refreshHz"/> (0 when unknown), with the frames it allows where it is
        /// a multiple of that rate: "4x (960 FPS)".
        /// </summary>
        public static string FrameLimit(FrameLimit limit, double refreshHz) => limit switch
        {
            Configuration.FrameLimit.VSync => "VSync",
            Configuration.FrameLimit.Refresh2x => $"2x ({FramesAt(limit, refreshHz)} FPS)",
            Configuration.FrameLimit.Refresh4x => $"4x ({FramesAt(limit, refreshHz)} FPS)",
            Configuration.FrameLimit.Refresh8x => $"8x ({FramesAt(limit, refreshHz)} FPS)",
            Configuration.FrameLimit.Unlimited => "Unlimited",
            _ => throw new ArgumentOutOfRangeException(nameof(limit), limit, "ERR_SETTINGS_LABEL_UNKNOWN_FRAME_LIMIT")
        };

        public static string MenuRail(OpenRT.Configuration.MenuRailStyle style) => style switch
        {
            OpenRT.Configuration.MenuRailStyle.IconsAndLabels => "Icons and labels",
            OpenRT.Configuration.MenuRailStyle.IconsOnly => "Icons only",
            _ => throw new ArgumentOutOfRangeException(nameof(style), style, "ERR_SETTINGS_LABEL_UNKNOWN_MENU_RAIL")
        };

        /// <summary>What a frame limit does on a screen of <paramref name="refreshHz"/>, in one sentence.</summary>
        public static string FrameLimitDescription(FrameLimit limit, double refreshHz) => limit switch
        {
            Configuration.FrameLimit.Refresh2x or Configuration.FrameLimit.Refresh4x or Configuration.FrameLimit.Refresh8x =>
                $"Draws up to {FramesAt(limit, refreshHz)} frames a second.",
            Configuration.FrameLimit.Unlimited => "Draws as many frames as it can; uses more power.",
            _ => "Draws one frame for each screen refresh."
        };

        private static string FramesAt(FrameLimit limit, double refreshHz) =>
            Whole(DrawPacing.Resolve(limit, refreshHz, focused: true, minimized: false).TargetHz);

        public static string Theme(OpenRT.UI.Kit.ThemeMode mode) => mode switch
        {
            OpenRT.UI.Kit.ThemeMode.Light => "Light",
            OpenRT.UI.Kit.ThemeMode.Dark => "Dark",
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "ERR_SETTINGS_LABEL_UNKNOWN_THEME")
        };

        public static string ScratchSide(ScratchSide side) => side switch
        {
            Input.ScratchSide.Left => "Left",
            Input.ScratchSide.Right => "Right",
            _ => throw new ArgumentOutOfRangeException(nameof(side), side, "ERR_SETTINGS_LABEL_UNKNOWN_SCRATCH_SIDE")
        };

        public static IReadOnlyList<string> ScrollDirectionOverrideOptions { get; } = new[] { "Use default", "Downscroll", "Upscroll" };

        public static IReadOnlyList<string> ScratchSideOverrideOptions { get; } = new[] { "Use default", "Left", "Right" };

        public static string ModeFilterLabel(GameMode? mode) => mode switch
        {
            GameMode.Typing => $"Mode: {SongSelectKeymodeTabs.RhythmTyperLabel}",
            GameMode.Vsrg => "Mode: VSRG",
            _ => "Mode: All"
        };

        public static string ModeShortName(GameMode mode) => mode switch
        {
            GameMode.Typing => SongSelectKeymodeTabs.RhythmTyperLabel,
            GameMode.Vsrg => "VSRG",
            _ => "All"
        };

        public static string FolderDisplayName(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return "Folder";
            string trimmed = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string name = Path.GetFileName(trimmed);
            return string.IsNullOrWhiteSpace(name) ? trimmed : name;
        }

        /// <summary>The options of the Pulse dropdown, strictest last: option <c>i</c> is level <c>PulseRules.MinLevel + i</c>.</summary>
        public static IReadOnlyList<string> PulseOptions { get; } = Enumerable.Range(Gameplay.Scoring.PulseRules.MinLevel, Gameplay.Scoring.PulseRules.MaxLevel - Gameplay.Scoring.PulseRules.MinLevel + 1)
            .Select(level => Gameplay.Scoring.PulseRules.LabelOf(level) + level switch
            {
                Gameplay.Scoring.PulseRules.MinLevel => " (easiest)",
                Gameplay.Scoring.PulseRules.DefaultLevel => " (standard)",
                Gameplay.Scoring.PulseRules.MaxLevel => " (strictest)",
                _ => ""
            })
            .ToList();

        /// <summary>The labels of every value of an enum, in declaration order, as <paramref name="label"/> names them.</summary>
        public static IReadOnlyList<string> EnumOptions<T>(Func<T, string> label) where T : struct, Enum =>
            Enum.GetValues<T>().Select(label).ToList();

        /// <summary>A ready accent colour's name in a UI skin as the dropdown shows it: "purple" reads "Purple".</summary>
        public static string AccentName(string name) =>
            name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];

        /// <summary>A shape id as the dropdown shows it: "rounded_square" reads "Rounded square", "triangle_flipped" "Upside-down triangle".</summary>
        public static string Shape(string id)
        {
            if (id == "triangle_flipped") return "Upside-down triangle";
            string text = id.Replace('_', ' ');
            return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
        }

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
