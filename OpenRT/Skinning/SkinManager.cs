using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Framework.Bindables;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics.Textures;
using OpenRT.Input;
using OpenRT.Storage;

namespace OpenRT.Skinning
{
    public class SkinManager
    {
        public const string DefaultVsrgSkinName = "OpenRT VSRG";
        public const string ClassicSkinName = "Classic";

        public Bindable<SkinData> CurrentSkin { get; } = new(new SkinData());
        /// <summary>Alias for <see cref="CurrentSkin"/> representing the active Typing skin.</summary>
        public Bindable<SkinData> CurrentTypingSkin => CurrentSkin;

        /// <summary>Active VSRG skin (always carries a non-null <see cref="SkinData.Vsrg"/> section).</summary>
        public Bindable<SkinData> CurrentVsrgSkin { get; } = new(new SkinData
        {
            Name = DefaultVsrgSkinName,
            Author = "OpenRT",
            IsBuiltIn = true,
            Vsrg = VsrgSkinData.CreateDefault()
        });

        public List<string> AvailableSkinNames { get; } = new();
        private readonly List<string> availableVsrgSkinNames = new();

        /// <summary>Skin names available for Typing gameplay.</summary>
        public IReadOnlyList<string> AvailableTypingSkinNames
        {
            get
            {
                lock (skinSync) return AvailableSkinNames.ToList();
            }
        }

        /// <summary>Skin names available for VSRG gameplay (built-in VSRG preset plus any skin with a VSRG section).</summary>
        public IReadOnlyList<string> AvailableVsrgSkinNames
        {
            get
            {
                lock (skinSync) return availableVsrgSkinNames.ToList();
            }
        }

        // Reactive Bindables for Live Modification
        public BindableFloat KeySize { get; } = new(1.0f, 0.2f, 3.0f, 0.05f);
        public BindableFloat KeySpacing { get; } = new(1.0f, 0.2f, 3.0f, 0.05f);
        public BindableFloat RowSpacing { get; } = new(1.0f, 0.2f, 3.0f, 0.05f);
        public BindableFloat OffsetX { get; } = new(0.0f, -500f, 500f, 1f);
        public BindableFloat OffsetY { get; } = new(0.0f, -500f, 500f, 1f);
        public BindableFloat Split { get; } = new(0.0f, 0f, 200f, 1f);
        /// <summary>
        /// The size of the letters on keys, drawn for every skin. Choosing a skin copies the label size its key look reads
        /// into it. The top is the original game's own cap, so a skin file's or a saved larger size is clamped to it.
        /// </summary>
        public BindableFloat KeyLabelSize { get; } = new(NoteColours.BuiltInLabelSize, MinLabelSize, MaxLabelSize, 1.0f);

        /// <summary>The smallest label size, in pixels at 1080p.</summary>
        public const float MinLabelSize = 10.0f;

        /// <summary>The largest label size, in pixels at 1080p: the original game's cap.</summary>
        public const float MaxLabelSize = 50.0f;
        public Bindable<string> Layout { get; } = new("qwerty");

        /// <summary>The player's own keyboard layouts by id (see <see cref="KeyboardLayouts"/>). Replace the dictionary to change it; it is not watched for edits.</summary>
        public Bindable<Dictionary<string, CustomKeyboardLayout>> CustomLayouts { get; } = new(new Dictionary<string, CustomKeyboardLayout>());

        public Bindable<string> ShapeType { get; } = new("circle");
        public BindableFloat NoteOpacity { get; } = new(100.0f, 0.0f, 100.0f, 5.0f);
        public BindableBool ParticlesEnabled { get; } = new(true);
        public BindableBool KeyPressAnimation { get; } = new(true);
        /// <summary>What colors Mania notes, unless the lane skin chooses (see <see cref="OpenRT.Gameplay.ManiaNoteColouringOptions"/>).</summary>
        public Bindable<OpenRT.Gameplay.ManiaNoteColouring> ManiaNoteColours { get; } = new(OpenRT.Gameplay.ManiaNoteColouring.ByLane);

        /// <summary>How a Mania long note looks while it is held again after it was let go.</summary>
        public Bindable<OpenRT.Gameplay.ManiaHeldAgainLook> ManiaHeldAgain { get; } = new(OpenRT.Gameplay.ManiaHeldAgainLook.LightsUp);

        /// <summary>The "#RRGGBB" color of a Mania long note that was let go.</summary>
        public Bindable<string> ManiaLetGoColour { get; } = new(DefaultColours.LetGoHold);

        /// <summary>The "#RRGGBB" color of a long note held again, for <see cref="OpenRT.Gameplay.ManiaHeldAgainLook.OwnColour"/>.</summary>
        public Bindable<string> ManiaHeldAgainColour { get; } = new(DefaultColours.HeldAgainHold);

        /// <summary><see cref="ManiaLetGoColour"/> as a colour, parsed when it changes: the draw thread reads it every frame.</summary>
        public Colour4 ManiaLetGoColourValue { get; private set; } = Colour4.FromHex(DefaultColours.LetGoHold);

        /// <summary><see cref="ManiaHeldAgainColour"/> as a colour, parsed when it changes.</summary>
        public Colour4 ManiaHeldAgainColourValue { get; private set; } = Colour4.FromHex(DefaultColours.HeldAgainHold);

        // A hand-edited settings file can hold any text.
        private static Colour4 ParseHoldColour(string text, string fallback)
        {
            if (HexColour.TryParse(text, out var colour)) return colour;
            Console.WriteLine($"[WARN] ERR_SKIN_HOLD_COLOUR_INVALID: '{text}' is no \"#RRGGBB\" colour; using {fallback}");
            return Colour4.FromHex(fallback);
        }

        // RhythmTyper's note colouring. Rhythm Typer keeps these with the player's custom colours, so they apply whichever
        // skin is active unless the skin sets its own (see NoteColouringOptions.Resolve).

        /// <summary>Approach rings take the colour of the beat division their note falls on.</summary>
        public BindableBool SnapColoringEnabled { get; } = new(false);

        public Bindable<OpenRT.Gameplay.RelativeSnapMode> SnapMode { get; } = new(OpenRT.Gameplay.RelativeSnapMode.Nearest);

        /// <summary>Hold rings take snap colours too (their fills never do).</summary>
        public BindableBool HoldSnapColoring { get; } = new(true);

        /// <summary>Snap colours by divisor ("1", "2", "3", "4", "6", "8", "12", "16"), as hex colours.</summary>
        public Bindable<Dictionary<string, string>> SnapColours { get; } = new(DefaultSnapColours());

        /// <summary>Notes on two or more keys at the same moment take <see cref="SimultaneousNoteColour"/>.</summary>
        public BindableBool SimultaneousNotes { get; } = new(false);

        public BindableBool IgnoreSimultaneousHolds { get; } = new(false);

        public Bindable<string> SimultaneousNoteColour { get; } = new("#FFD700");
        public BindableFloat KeyPressGlowIntensity { get; } = new(30f, 0f, 100f, 1f);
        public BindableFloat HitGlowIntensity { get; } = new(80f, 0f, 100f, 1f);

        /// <summary>How far the map background is dimmed during play and on the results, 0 to 100 percent; the image fades toward <see cref="BackgroundColour"/>.</summary>
        public BindableDouble BackgroundDim { get; } = new(80.0, 0.0, 100.0, 1.0);

        /// <summary>
        /// How far the song's picture is dimmed on the song select, 0 to 100 percent; null, until the player sets a number,
        /// is as far as the menu skin dims it.
        /// </summary>
        public Bindable<double?> SongSelectDim { get; } = new(null);

        /// <summary>
        /// The opaque "#RRGGBB" colour behind the map background image: dimming fades the image toward it, and a map without
        /// an image shows it alone. Text that is no complete hex colour (a hand-edited settings file) shows as black.
        /// </summary>
        public Bindable<string> BackgroundColour { get; } = new("#000000");

        /// <summary>
        /// <see cref="BackgroundColour"/> as a colour, read by the draw thread every frame; it is parsed when the setting
        /// changes, so a frame costs no text work. Black when the text is no complete hex colour.
        /// </summary>
        public Colour4 BackgroundColourValue { get; private set; } = Colour4.Black;

        /// <summary>
        /// <paramref name="text"/> as an opaque colour. Text that is no complete hex colour (a hand-edited settings file) draws
        /// as black, and the log says so.
        /// </summary>
        public static Colour4 ParseBackgroundColour(string text)
        {
            if (HexColour.TryParse(text, out var colour)) return colour;
            Console.WriteLine($"[WARN] ERR_SKIN_BACKGROUND_COLOUR_INVALID: '{text}' is no \"#RRGGBB\" colour; drawing black");
            return Colour4.Black;
        }

        // Approach indicators, as Rhythm Typer's gameplay settings define them (see ApproachGeometry). Durations are
        // milliseconds at normal speed; the playfield scales them by the playback rate.

        /// <summary>How long a note's indicator takes to reach its key (Rhythm Typer's approach rate, 0.2 to 10 s).</summary>
        public BindableInt ApproachTimeMs { get; } = new(1300, 200, 10000, 10);

        /// <summary>Indicators grow from the key's centre to its edge instead of shrinking onto it.</summary>
        public BindableBool ReverseApproachCircles { get; } = new(false);

        /// <summary>Hold notes approach in the opposite direction to taps. Turning it on turns <see cref="CombinedApproach"/> off.</summary>
        public BindableBool MixedApproach { get; } = new(false);

        /// <summary>Every note shows both a shrinking and a growing indicator. Turning it on turns <see cref="MixedApproach"/> off.</summary>
        public BindableBool CombinedApproach { get; } = new(false);

        /// <summary>The size an indicator starts at, in key sizes, when it shrinks onto its key.</summary>
        public BindableFloat ApproachStartScale { get; } = new(3.0f, 1.0f, 30.0f, 0.1f);

        public Bindable<OpenRT.Gameplay.ApproachEasing> ApproachEasing { get; } = new(OpenRT.Gameplay.ApproachEasing.Linear);

        /// <summary>How long an indicator takes to fade in once its approach starts.</summary>
        public BindableInt NoteFadeInMs { get; } = new(300, 0, 10000, 10);

        /// <summary>How long an indicator takes to fade out after its note is hit or passes.</summary>
        public BindableInt NoteFadeOutMs { get; } = new(150, 0, 1000, 10);

        /// <summary>How long typing sections fade in and out (0 to 2 s; 0 turns fading off); used by <c>TypingBoxView</c>.</summary>
        public BindableInt TypingFadeMs { get; } = new(200, 0, 2000, 10);

        /// <summary>A "Caps Lock is on" pill shows above a typing box while Caps Lock is on.</summary>
        public BindableBool ShowCapsLockIndicator { get; } = new(false);

        /// <summary>
        /// The key that opens and closes the unscored free typing box during a play; null (shown as "None") leaves the box off. Only
        /// a key <see cref="OpenRT.Input.FreeTypingKeys.IsBindable"/> accepts is ever stored by the settings screens.
        /// </summary>
        public Bindable<Veldrid.Key?> FreeTypingKey { get; } = new(null);

        /// <summary>Indicators fade out on their way in, gone by <see cref="HiddenFadePoint"/> of the approach.</summary>
        public BindableBool HiddenApproach { get; } = new(false);

        public BindableFloat HiddenFadePoint { get; } = new(0.7f, 0.1f, 1.0f, 0.05f);

        /// <summary>Marvelous and perfect judgments show no text in either judgment position, so only the judgments that need attention do.</summary>
        public BindableBool HidePerfectJudgments { get; } = new(false);

        /// <summary>Whether a judgment shows once, above the keyboard or in the middle of Mania's lanes, or over each note.</summary>
        public Bindable<OpenRT.Gameplay.JudgmentPosition> JudgmentPosition { get; } = new(OpenRT.Gameplay.JudgmentPosition.TopOfPlayfield);

        /// <summary>Size of the judgment text as a percentage of its normal size, in either position.</summary>
        public BindableFloat JudgmentSize { get; } = new(100f, 50f, 200f, 5f);

        /// <summary>Moves the single judgment sideways from its usual place in either mode, in 1080p pixels.</summary>
        public BindableFloat JudgmentOffsetX { get; } = new(0f, -500f, 500f, 1f);

        /// <summary>Moves the single judgment up (negative) or down from its usual place in either mode, in 1080p pixels.</summary>
        public BindableFloat JudgmentOffsetY { get; } = new(0f, -500f, 500f, 1f);

        public BindableInt AudioOffset { get; } = new(0, -1000, 1000, 1);
        public BindableInt VisualOffset { get; } = new(0, -1000, 1000, 1);

        /// <summary>Added to the audio offset when judging hold releases (Rhythm Typer's release offset, 0 to 100 ms).</summary>
        public BindableInt ReleaseOffsetMs { get; } = new(0, 0, 100, 1);

        /// <summary>Wall-clock time before chart time 0 when a map starts (Rhythm Typer's "initial delay", 0 to 3 s).</summary>
        public BindableInt InitialDelayMs { get; } = new(1500, 0, 3000, 100);

        /// <summary>Wall-clock time before chart time 0 when a chart is played again (Rhythm Typer's retry delay, 0 to 3 s).</summary>
        public BindableInt RetryDelayMs { get; } = new(1500, 0, 3000, 100);

        /// <summary>Whether Esc pauses a play on the press; <see cref="PauseHoldMs"/> then does not apply.</summary>
        public BindableBool InstantPause { get; } = new(false);

        /// <summary>How long Esc must be held during a play before it pauses, 0 to 5 s; 0 acts on the press.</summary>
        public BindableInt PauseHoldMs { get; } = new(500, 0, 5000, 100);

        /// <summary>How long the ` key must be held during a play before it plays the chart again, 0 to 5 s; 0 acts on the press.</summary>
        public BindableInt RetryHoldMs { get; } = new(500, 0, 5000, 100);

        /// <summary>The hold time <paramref name="action"/> needs now, in whole milliseconds; 0 acts on the press.</summary>
        public int HoldMs(HoldAction action) => action switch
        {
            HoldAction.Pause => InstantPause.Value ? 0 : PauseHoldMs.Value,
            _ => RetryHoldMs.Value
        };

        /// <summary>
        /// The typing mode's setting: how strict hit timing is in Rhythm Rating mode, as a Rhythm Judge level (7 is the standard).
        /// Official mode takes its windows from the chart's overall difficulty and ignores it. The lane modes are judged by the
        /// ruleset chosen in song select.
        /// </summary>
        public BindableInt RhythmJudgeLevel { get; } = new(OpenRT.Gameplay.Scoring.RhythmJudgeRules.DefaultLevel, OpenRT.Gameplay.Scoring.RhythmJudgeRules.MinLevel, OpenRT.Gameplay.Scoring.RhythmJudgeRules.MaxLevel, 1);
        /// <summary>Whether a play says the word of its best judgment, in both modes.</summary>
        public BindableBool ShowMarvelousJudgments { get; } = new(true);
        public BindableBool ShowFps { get; } = new(true);
        public BindableBool ShowThreadMetrics { get; } = new(false);

        /// <summary>
        /// Show Rhythm Typer's official star rating and pp instead of Rhythm Rating (RR) and Rhythm Score (RS), which are
        /// the default.
        /// </summary>
        public BindableBool ShowOfficialRatings { get; } = new(false);

        /// <summary>
        /// Whether playback speed scales hit windows / effective OD under Official RT rules (on by default, matching Rhythm Typer).
        /// </summary>
        public BindableBool OfficialRtSpeedScalesOd { get; } = new(true);

        /// <summary>
        /// A developer aid: lists UI skin contrast (WCAG) and text size findings in the skin gallery. Off by default, so
        /// skins can use any colours without warnings.
        /// </summary>
        public BindableBool ShowDebugChecks { get; } = new(false);

        /// <summary>Light or dark menus: the screens drawn with the UI kit (results, and song select and settings as they move to it).</summary>
        public Bindable<OpenRT.UI.Kit.ThemeMode> InterfaceMode { get; } = new(OpenRT.UI.Kit.ThemeMode.Light);

        /// <summary>Selected UI skin name; falls back to <see cref="OpenRT.UI.Kit.UiSkinLoader.DefaultName"/> when missing.</summary>
        public Bindable<string> UiSkin { get; } = new(OpenRT.UI.Kit.UiSkinLoader.DefaultName);

        /// <summary>Whether the menu rail of song select names its buttons or shows their icons alone.</summary>
        public Bindable<OpenRT.Configuration.MenuRailStyle> MenuRail { get; } = new(OpenRT.Configuration.MenuRailStyle.IconsAndLabels);

        /// <summary>Whether the page of maps lists the maps marked explicit.</summary>
        public BindableBool ShowExplicitMaps { get; } = new(true);

        /// <summary>The accent colour of the menus and the built-in OpenRT skins.</summary>
        public OpenRT.Configuration.AccentSettings Accent { get; } = new();

        /// <summary>The check for newer versions: the player's choice and what the last check found.</summary>
        public OpenRT.Configuration.UpdateSettings Updates { get; } = new();

        /// <summary>The channel set (RGB, HSL or HSB) the colour picker's number fields show when it opens: the last one the player chose.</summary>
        public Bindable<OpenRT.UI.Kit.ColourPickerMode> ColourPickerMode { get; } = new(OpenRT.UI.Kit.ColourPickerMode.Rgb);
        /// <summary>Whether storyboard visuals draw during play; turning it off leaves judging unchanged.</summary>
        public BindableBool StoryboardVisuals { get; } = new(true);

        /// <summary>Maximum character length stored for <see cref="PlayerName"/>.</summary>
        public const int MaxPlayerNameLength = 32;

        /// <summary>Length of a local profile identifier (128 random bits as 32 lowercase hexadecimal characters).</summary>
        public const int ProfileIdHexLength = 32;

        /// <summary>Settings key storing <see cref="PlayerProfileId"/>.</summary>
        public const string ProfileIdSettingKey = "player.profileId";

        /// <summary>Display name shown for the local player's own plays; never written into <c>.ortr</c> replays.</summary>
        public Bindable<string> PlayerName { get; } = new NormalizedStringBindable("", v => NormalizePlayerName(v));

        /// <summary>
        /// Random 128-bit local profile identifier persisted in <c>settings.json</c> and written into <c>.ortr</c> replays
        /// so local plays are distinguished from imported replays without storing a player name.
        /// </summary>
        public Bindable<string> PlayerProfileId { get; } = new NormalizedStringBindable(GenerateProfileId(), NormalizeProfileId);

        /// <summary>Selected profile image filename inside <c>Avatars/</c>, or <c>""</c> to render initials.</summary>
        public Bindable<string> PlayerAvatar { get; } = new NormalizedStringBindable("", NormalizeAvatarFileName);

        /// <summary>Whether Song Select and Results show R7 values by default.</summary>
        public BindableBool StandardizeR7Scores { get; } = new(false);

        /// <summary>Generates a new random 128-bit lowercase hexadecimal profile identifier.</summary>
        public static string GenerateProfileId() =>
            Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

        /// <summary>Whether <paramref name="value"/> is a valid 32-character lowercase hexadecimal profile identifier.</summary>
        public static bool IsValidProfileId([NotNullWhen(true)] string? value) =>
            value is { Length: ProfileIdHexLength } && !value.AsSpan().ContainsAnyExcept("0123456789abcdef");

        /// <summary>Normalizes a profile identifier to 32 lowercase hexadecimal characters, or <c>""</c> when invalid.</summary>
        public static string NormalizeProfileId(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            string trimmed = value.Trim().ToLowerInvariant();
            return IsValidProfileId(trimmed) ? trimmed : "";
        }

        /// <summary>
        /// Binds <see cref="PlayerProfileId"/> to <paramref name="settings"/> and generates one if none is saved yet,
        /// keeping the identifier stable across restarts.
        /// </summary>
        public string BindProfileId(SettingsStore settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            string fallback = IsValidProfileId(PlayerProfileId.Value) ? PlayerProfileId.Value : GenerateProfileId();
            PlayerProfileId.Value = "";
            settings.Bind(ProfileIdSettingKey, PlayerProfileId);
            if (!IsValidProfileId(PlayerProfileId.Value))
                PlayerProfileId.Value = fallback;
            return PlayerProfileId.Value;
        }

        /// <summary>Normalizes a stored avatar setting to a bare supported image filename, or <c>""</c> for initials.</summary>
        public static string NormalizeAvatarFileName(string? value) =>
            OpenRT.Storage.AvatarStore.NormalizeSelectionFileName(value);

        /// <summary>Strips control characters, trims surrounding whitespace, and clamps to <paramref name="maxLength"/> characters.</summary>
        public static string NormalizePlayerName(string? value, int maxLength = MaxPlayerNameLength)
        {
            if (string.IsNullOrEmpty(value) || maxLength <= 0) return "";
            var buffer = new char[value.Length];
            int count = 0;
            foreach (char ch in value)
            {
                if (!char.IsControl(ch)) buffer[count++] = ch;
            }
            string trimmed = new string(buffer, 0, count).Trim();
            if (trimmed.Length > maxLength)
            {
                int end = maxLength;
                if (char.IsHighSurrogate(trimmed[end - 1])) end--;
                trimmed = trimmed[..end].TrimEnd();
            }
            return trimmed;
        }

        // A settings file edited by hand can hold a number that names no choice; it reads as the default, and is saved as that.
        private sealed class FrameLimitBindable : Bindable<OpenRT.Configuration.FrameLimit>
        {
            public FrameLimitBindable() : base(OpenRT.Configuration.FrameLimit.VSync) { }

            public override OpenRT.Configuration.FrameLimit Value
            {
                get => base.Value;
                set => base.Value = Enum.IsDefined(value) ? value : Default;
            }
        }

        // A number in a settings file that names no mode reads as the default.
        private sealed class WindowModeBindable : Bindable<OpenRT.Configuration.WindowMode>
        {
            public WindowModeBindable() : base(OpenRT.Configuration.WindowModes.Default(OperatingSystem.IsMacOS())) { }
            public override OpenRT.Configuration.WindowMode Value
            {
                get => base.Value;
                set => base.Value = Enum.IsDefined(value) ? value : Default;
            }
        }

        private sealed class NormalizedStringBindable : Bindable<string>
        {
            private readonly Func<string?, string> normalize;
            public NormalizedStringBindable(string defaultValue, Func<string?, string> normalize) : base(defaultValue) => this.normalize = normalize;
            public override string Value { get => base.Value; set => base.Value = normalize(value); }
        }

        public Bindable<OpenRT.Configuration.WindowMode> WindowMode { get; } = new WindowModeBindable();
        public Bindable<OpenRT.Configuration.FrameLimit> FrameLimit { get; } = new FrameLimitBindable();

        private readonly object skinSync = new();
        private readonly Dictionary<string, SkinData> loadedSkins = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<(string Folder, SkinData Skin)> folderSkins = new();

        /// <summary>The skins read from the skins folder (not the built-in presets), with the folder each came from.</summary>
        public IReadOnlyList<(string Folder, SkinData Skin)> FolderSkins => folderSkins;
        private readonly string skinsDirectory;
        private SkinData[] accentFollowers = Array.Empty<SkinData>();

        /// <summary>The folder skins are read from and written to.</summary>
        public string SkinsDirectory => skinsDirectory;

        /// <param name="skinsDirectory">The player's skins folder, normally <c>Skins/</c> in the data folder (see UserStorage).</param>
        public SkinManager(string skinsDirectory)
        {
            this.skinsDirectory = skinsDirectory;
            Directory.CreateDirectory(skinsDirectory);

            RegisterPresetSkins();
            DiscoverSkins();

            // Hook up two-way sync with CurrentSkin
            SyncBindablesFromSkin(CurrentSkin.Value);

            KeySize.ValueChanged += e => CurrentSkin.Value.Keyboard.Size = e.NewValue;
            KeySpacing.ValueChanged += e => CurrentSkin.Value.Keyboard.Spacing = e.NewValue;
            RowSpacing.ValueChanged += e => CurrentSkin.Value.Keyboard.RowSpacing = e.NewValue;
            OffsetX.ValueChanged += e => CurrentSkin.Value.Keyboard.OffsetX = e.NewValue;
            OffsetY.ValueChanged += e => CurrentSkin.Value.Keyboard.OffsetY = e.NewValue;
            Split.ValueChanged += e => CurrentSkin.Value.Keyboard.Split = e.NewValue;
            Layout.ValueChanged += e => CurrentSkin.Value.Keyboard.Layout = e.NewValue;
            ShapeType.ValueChanged += e => CurrentSkin.Value.Visual.ShapeType = e.NewValue;
            ParticlesEnabled.ValueChanged += e => CurrentSkin.Value.Visual.ParticlesEnabled = e.NewValue;
            KeyPressAnimation.ValueChanged += e => CurrentSkin.Value.Visual.KeyPressAnimation = e.NewValue;
            KeyPressGlowIntensity.ValueChanged += e => CurrentSkin.Value.Visual.KeyPressGlowIntensity = e.NewValue;
            HitGlowIntensity.ValueChanged += e => CurrentSkin.Value.Visual.HitGlowIntensity = e.NewValue;
            // A value loaded from the settings file arrives as a change too, so it is parsed (and a bad one reported) here.
            BackgroundColour.ValueChanged += e => BackgroundColourValue = ParseBackgroundColour(e.NewValue);
            ManiaLetGoColour.ValueChanged += e => ManiaLetGoColourValue = ParseHoldColour(e.NewValue, DefaultColours.LetGoHold);
            ManiaHeldAgainColour.ValueChanged += e => ManiaHeldAgainColourValue = ParseHoldColour(e.NewValue, DefaultColours.HeldAgainHold);
            // The settings file can name a choice by a number that stands for none.
            ManiaHeldAgain.ValueChanged += e => { if (!Enum.IsDefined(e.NewValue)) ManiaHeldAgain.Value = ManiaHeldAgain.Default; };

            // Mixed reverses only holds and combined draws both directions, so at most one of them is on.
            MixedApproach.ValueChanged += e => { if (e.NewValue) CombinedApproach.Value = false; };
            CombinedApproach.ValueChanged += e => { if (e.NewValue) MixedApproach.Value = false; };
        }

        private void RegisterPresetSkins()
        {
            // The default: flat rounded squares built for reading the keys at speed. No lip, glow or particles, which
            // blur the key edges; dark fills at 80% opacity (with the keyboard's 0.9 fill factor) so the song art barely
            // shows through; light labels, a dark label on the pressed accent, and a bright approach indicator.
            var openRtSkin = new SkinData
            {
                Name = "OpenRT",
                Author = "OpenRT",
                Colors = new SkinColors
                {
                    BackgroundHex = "#0E0E10",
                    KeyboardBackgroundHex = "#0E0E10",
                    KeyDefaultHex = "#1B1A18E3",
                    JudgmentMarvelousHex = DefaultColours.Marvelous,
                    Judgment300Hex = DefaultColours.Perfect,
                    Judgment200Hex = DefaultColours.Great,
                    Judgment100Hex = DefaultColours.Good,
                    Judgment50Hex = DefaultColours.Bad,
                    JudgmentMissHex = DefaultColours.Miss,
                    Label = "#F3EFE8",
                    Border = "#FFFFFF2E",
                    KeyBorderThickness = 2.0f,
                    ApproachCircleThickness = 5.0f
                },
                Visual = new SkinVisual
                {
                    ShapeType = "rounded_square",
                    ParticlesEnabled = false,
                    KeyPressGlowIntensity = 0f,
                    HitGlowIntensity = 0f
                }
            };
            // The built-in skin carries the standard palette without counting as an explicit override, so RhythmTyper follows official vs Rhythm Judge colours.
            openRtSkin.Colors.StatedJudgments = 0;
            loadedSkins[openRtSkin.Name] = openRtSkin;

            var classicSkin = new SkinData
            {
                Name = ClassicSkinName,
                Author = "OpenRT",
                Colors = new SkinColors
                {
                    AccentHex = "#00D9FF",
                    BackgroundHex = "#1A1A2E",
                    KeyboardBackgroundHex = "#1A1A2E",
                    KeyDefaultHex = "#2A2A3E",
                    KeyPressedHex = "#6366F1",
                    NoteDefaultHex = "#00D9FF",
                    Border = "#444444",
                    KeyBorderThickness = 2.0f,
                    Label = "#FFFFFF",
                    LabelSize = 18.0f,
                    KeyLabelPressedColor = "#FFFFFF",
                    ApproachCircle = "#00D9FF",
                    ApproachCircleThickness = 5.0f,
                    HoldNote = "#FF00FF99",
                    HoldNoteActive = "#FF00FFCC",
                    HoldNoteBorderColor = "#FF00FF",
                    HoldNoteOpacity = 0.6f,
                    JudgmentMarvelousHex = "#7FD7FF",
                    Judgment300Hex = "#4ADE80",
                    Judgment200Hex = "#38BDF8",
                    Judgment100Hex = "#FACC15",
                    Judgment50Hex = "#FB923C",
                    JudgmentMissHex = "#EF4444"
                },
                Visual = new SkinVisual
                {
                    ShapeType = "circle",
                    ParticlesEnabled = false,
                    KeyPressAnimation = false,
                    KeyPressGlowIntensity = 30f,
                    HitGlowIntensity = 80f
                }
            };
            loadedSkins[classicSkin.Name] = classicSkin;

            foreach (var preset in loadedSkins.Values) preset.IsBuiltIn = true;

            AvailableSkinNames.AddRange(loadedSkins.Keys);

            var openRtVsrgSkin = new SkinData
            {
                Name = DefaultVsrgSkinName,
                Author = "OpenRT",
                IsBuiltIn = true,
                Colors = new SkinColors
                {
                    BackgroundHex = openRtSkin.Colors.BackgroundHex,
                    KeyboardBackgroundHex = openRtSkin.Colors.KeyboardBackgroundHex,
                    KeyDefaultHex = openRtSkin.Colors.KeyDefaultHex,
                    JudgmentMarvelousHex = openRtSkin.Colors.JudgmentMarvelousHex,
                    Judgment300Hex = openRtSkin.Colors.Judgment300Hex,
                    Judgment200Hex = openRtSkin.Colors.Judgment200Hex,
                    Judgment100Hex = openRtSkin.Colors.Judgment100Hex,
                    Judgment50Hex = openRtSkin.Colors.Judgment50Hex,
                    JudgmentMissHex = openRtSkin.Colors.JudgmentMissHex,
                    Label = openRtSkin.Colors.Label,
                    Border = openRtSkin.Colors.Border,
                    KeyBorderThickness = openRtSkin.Colors.KeyBorderThickness,
                    ApproachCircleThickness = openRtSkin.Colors.ApproachCircleThickness
                },
                Visual = new SkinVisual
                {
                    ShapeType = openRtSkin.Visual.ShapeType,
                    ParticlesEnabled = openRtSkin.Visual.ParticlesEnabled,
                    KeyPressGlowIntensity = openRtSkin.Visual.KeyPressGlowIntensity,
                    HitGlowIntensity = openRtSkin.Visual.HitGlowIntensity
                },
                Vsrg = VsrgSkinData.CreateDefault()
            };
            openRtVsrgSkin.Colors.StatedJudgments = 0;
            loadedSkins[openRtVsrgSkin.Name] = openRtVsrgSkin;
            availableVsrgSkinNames.Add(openRtVsrgSkin.Name);

            // Held by reference: a folder skin of the same name replaces the entry in loadedSkins, and keeps its own colours.
            accentFollowers = new[] { openRtSkin, openRtVsrgSkin };
            foreach (var follower in accentFollowers) follower.FollowsAccent = true;
            ApplyAccent(Colour4.FromHex(DefaultColours.AccentDark));

            // Selecting (not just assigning) syncs the shape, label size and effects the skin carries into the settings.
            SelectSkin(openRtSkin.Name);
            SelectVsrgSkin(openRtVsrgSkin.Name);
        }

        /// <summary>The accent the built-in OpenRT skins for typing and lanes draw with now.</summary>
        public Colour4 BuiltInAccent { get; private set; }

        /// <summary>
        /// Gives the built-in OpenRT skins for typing and lanes <paramref name="accent"/> on their accent, pressed keys and
        /// receptors and approach indicator. Every other skin keeps its own colours.
        /// </summary>
        public void ApplyAccent(Colour4 accent)
        {
            BuiltInAccent = accent;
            string hex = HexColour.Format(accent);
            // The approach indicator is a lighter tint of the accent, so it stands out against a pressed key.
            string tint = HexColour.Format(Colour4.Lerp(accent, Colour4.White, 0.35f));
            string onAccent = HexColour.Format(OpenRT.UI.Kit.UiColourMath.ContrastText(accent));
            foreach (var skin in accentFollowers)
            {
                skin.Colors.AccentHex = hex;
                skin.Colors.KeyPressedHex = hex;
                skin.Colors.NoteDefaultHex = tint;
                skin.Colors.ApproachCircle = tint;
                skin.Colors.KeyLabelPressedColor = onAccent;
                if (skin.Vsrg is { } lanes) lanes.ReceptorPressedColor = hex;
            }
        }

        public void DiscoverSkins()
        {
            if (!Directory.Exists(skinsDirectory)) return;

            // 1. Scan subdirectories in Skins/
            foreach (var dir in Directory.GetDirectories(skinsDirectory))
            {
                string skinJson = Path.Combine(dir, "skin.json");
                if (File.Exists(skinJson))
                {
                    LoadSkinFromDirectory(dir);
                }
            }

            // 2. Scan and extract archives (.rts, .zip)
            foreach (var file in Directory.GetFiles(skinsDirectory, "*.rts"))
            {
                ImportSkin(file);
            }
            foreach (var file in Directory.GetFiles(skinsDirectory, "*.zip"))
            {
                ImportSkin(file);
            }

            // 3. Scan OpenRT skin packages (.orts)
            foreach (var file in Directory.EnumerateFiles(skinsDirectory)
                .Where(f => string.Equals(Path.GetExtension(f), SkinFile.OrtsExtension, StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                ImportSkin(file);
            }
        }

        /// <summary>
        /// Loads a skin folder, an <c>.orts</c> package, or unpacks an <c>.rts</c>/<c>.zip</c> archive into a folder of its
        /// own inside Skins/ (see <see cref="SkinArchive"/>) and loads it. An existing target is overwritten only with
        /// <paramref name="replace"/>.
        /// When <paramref name="select"/> is true, the imported skin becomes active.
        /// </summary>
        public bool ImportSkin(string archiveOrFolderPath, bool replace = false, bool select = false) =>
            TryImportSkin(archiveOrFolderPath, replace, out _, select);

        /// <summary>
        /// As <see cref="ImportSkin"/>, and reports the folder (or stored <c>.orts</c> path) the skin was loaded from in
        /// <paramref name="folder"/> (null when nothing was imported), so the caller can find the skin that was added.
        /// </summary>
        public bool TryImportSkin(string archiveOrFolderPath, bool replace, out string? folder, bool select = false)
        {
            folder = null;
            if (Directory.Exists(archiveOrFolderPath))
            {
                if (!LoadSkinFromDirectory(archiveOrFolderPath)) return false;
                folder = archiveOrFolderPath;
                if (select && FindFolderSkin(archiveOrFolderPath) is { } dirSkin) SelectImportedSkin(dirSkin);
                return true;
            }

            if (!File.Exists(archiveOrFolderPath)) return false;

            if (string.Equals(Path.GetExtension(archiveOrFolderPath), SkinFile.OrtsExtension, StringComparison.OrdinalIgnoreCase))
                return TryImportOrtsSkin(archiveOrFolderPath, replace, out folder, select);

            try
            {
                string targetDir = Path.Combine(skinsDirectory, SkinArchive.FolderName(archiveOrFolderPath));
                if ((replace || !Directory.Exists(targetDir)) && SkinArchive.Unpack(archiveOrFolderPath, targetDir) is { } refusal)
                {
                    Console.WriteLine($"[WARN] ERR_SKIN_ARCHIVE_REFUSED: {archiveOrFolderPath}: {refusal}");
                    return false;
                }

                if (!LoadSkinFromDirectory(targetDir)) return false;
                folder = targetDir;
                if (select && FindFolderSkin(targetDir) is { } zipSkin) SelectImportedSkin(zipSkin);
                return true;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Console.WriteLine($"[ERROR] ERR_SKIN_ARCHIVE_UNREADABLE: failed to import skin archive {archiveOrFolderPath}: {ex.Message}");
                return false;
            }
        }

        private SkinData? FindFolderSkin(string directoryPath)
        {
            for (int i = folderSkins.Count - 1; i >= 0; i--)
            {
                if (string.Equals(folderSkins[i].Folder, directoryPath, StringComparison.Ordinal))
                    return folderSkins[i].Skin;
            }
            return null;
        }

        private bool TryImportOrtsSkin(string archivePath, bool replace, out string? storedPath, bool select)
        {
            storedPath = null;
            string? temporary = null;
            try
            {
                var read = OrtsPackage.Read(archivePath);
                Directory.CreateDirectory(skinsDirectory);

                var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                string sourceFull = Path.GetFullPath(archivePath);
                string skinsRoot = Path.GetFullPath(skinsDirectory);
                string skinsPrefix = skinsRoot.EndsWith(Path.DirectorySeparatorChar) ? skinsRoot : skinsRoot + Path.DirectorySeparatorChar;
                string targetPath = Path.GetFullPath(Path.Combine(skinsRoot, Path.GetFileName(sourceFull)));
                if (!targetPath.StartsWith(skinsPrefix, pathComparison))
                {
                    Console.WriteLine($"[WARN] ERR_ORTS_LOAD_FAILED: {archivePath}: target path escapes skins directory");
                    return false;
                }

                string loadedPath = targetPath;
                SkinData importedSkin;
                lock (skinSync)
                {
                    if (!string.Equals(sourceFull, targetPath, pathComparison))
                    {
                        if (replace || !File.Exists(targetPath))
                        {
                            temporary = $"{targetPath}.{Guid.NewGuid():N}.part";
                            File.Copy(sourceFull, temporary, overwrite: true);
                            FileReplacement.Move(temporary, targetPath, overwrite: true);
                            temporary = null;
                        }
                        else
                        {
                            read = OrtsPackage.Read(targetPath);
                        }
                    }

                    foreach (var warning in read.Warnings)
                        Console.WriteLine($"[WARN] {warning.Code}: {loadedPath}: {warning.Message}");

                    var skinData = OrtsPackage.ToSkinData(read.Skin);
                    if (string.IsNullOrEmpty(skinData.Name))
                        skinData.Name = Path.GetFileNameWithoutExtension(loadedPath);

                    RegisterLoadedSkinLocked(skinData);
                    importedSkin = skinData;
                }

                if (select) SelectImportedSkin(importedSkin);
                storedPath = loadedPath;
                return true;
            }
            // Keep "||": an "or" pattern here can leave the lock held (docs/testing.md).
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                if (temporary != null)
                {
                    try { if (File.Exists(temporary)) File.Delete(temporary); }
                    catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
                }
                Console.WriteLine($"[WARN] ERR_ORTS_LOAD_FAILED: {archivePath}: {ex.Message}");
                return false;
            }
        }

        private static bool IsVsrgOnlySkin(SkinData skin) =>
            skin.Vsrg != null
            && (string.Equals(skin.Name, DefaultVsrgSkinName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(skin.Name, SkinEditSession.CustomVsrgSkinName, StringComparison.OrdinalIgnoreCase));

        private void SelectImportedSkin(SkinData skin)
        {
            if (skin.Vsrg != null) SelectVsrgSkin(skin.Name);
            else SelectSkin(skin.Name);
        }

        private void RegisterLoadedSkinLocked(SkinData skinData)
        {
            loadedSkins[skinData.Name] = skinData;

            if (!IsVsrgOnlySkin(skinData)
                && !AvailableSkinNames.Any(n => string.Equals(n, skinData.Name, StringComparison.OrdinalIgnoreCase)))
            {
                AvailableSkinNames.Add(skinData.Name);
            }

            if (skinData.Vsrg != null
                && !availableVsrgSkinNames.Any(n => string.Equals(n, skinData.Name, StringComparison.OrdinalIgnoreCase)))
            {
                availableVsrgSkinNames.Add(skinData.Name);
            }
        }

        public bool LoadSkinFromDirectory(string directoryPath)
        {
            try
            {
                string skinJsonPath = Path.Combine(directoryPath, "skin.json");
                if (!File.Exists(skinJsonPath)) return false;
                // The file is read whole, and again at every start, so it has the limit an .orts skin file has.
                if (new FileInfo(skinJsonPath).Length > OrtsPackage.MaxSkinJsonBytes)
                {
                    Console.WriteLine($"[WARN] ERR_SKIN_FILE_TOO_LARGE: {skinJsonPath}");
                    return false;
                }

                string json = File.ReadAllText(skinJsonPath);
                var skinData = JsonConvert.DeserializeObject<SkinData>(json);
                if (skinData != null)
                {
                    if (string.IsNullOrEmpty(skinData.Name))
                        skinData.Name = Path.GetFileName(directoryPath);

                    lock (skinSync)
                    {
                        RegisterLoadedSkinLocked(skinData);
                        folderSkins.RemoveAll(s => string.Equals(s.Folder, directoryPath, StringComparison.Ordinal));
                        folderSkins.Add((directoryPath, skinData));
                    }

                    return true;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERROR] Failed to load skin directory {directoryPath}: {ex.Message}");
            }
            return false;
        }

        /// <summary>Whether the skin loaded under <paramref name="name"/> is one the game ships.</summary>
        public bool IsShipped(string name)
        {
            lock (skinSync) return loadedSkins.TryGetValue(name, out var skin) && skin.IsBuiltIn;
        }

        public void SelectSkin(string skinName)
        {
            SkinData? skin;
            lock (skinSync)
            {
                loadedSkins.TryGetValue(skinName, out skin);
            }
            if (skin != null && !IsVsrgOnlySkin(skin))
            {
                CurrentSkin.Value = skin;
                SyncBindablesFromSkin(skin);
            }
        }

        /// <summary>Selects a VSRG-capable skin into <see cref="CurrentVsrgSkin"/> without modifying Typing skin state.</summary>
        public void SelectVsrgSkin(string skinName)
        {
            if (string.IsNullOrWhiteSpace(skinName)) return;
            SkinData? skin;
            lock (skinSync)
            {
                loadedSkins.TryGetValue(skinName, out skin);
            }
            if (skin?.Vsrg != null)
            {
                CurrentVsrgSkin.Value = skin;
            }
        }

        /// <summary>The note colouring in effect now: the player's settings after the current skin's overrides.</summary>
        public OpenRT.Gameplay.NoteColouringOptions CurrentNoteColouring() => CurrentNoteColouringFor(CurrentSkin.Value);

        /// <summary>RhythmTyper's note colouring resolved against <paramref name="skin"/>.</summary>
        public OpenRT.Gameplay.NoteColouringOptions CurrentNoteColouringFor(SkinData skin)
        {
            var player = new OpenRT.Gameplay.NoteColouringOptions(
                SnapColoringEnabled.Value,
                SnapMode.Value,
                HoldSnapColoring.Value,
                OpenRT.Gameplay.NoteColouringOptions.PaletteOf(SnapColours.Value.ToDictionary(e => e.Key, e => (object)e.Value)),
                SimultaneousNotes.Value,
                IgnoreSimultaneousHolds.Value,
                Colour4.FromHex(SimultaneousNoteColour.Value));
            return OpenRT.Gameplay.NoteColouringOptions.Resolve(skin, player);
        }

        /// <summary>Rhythm Typer's default snap colours.</summary>
        public static Dictionary<string, string> DefaultSnapColours() => new()
        {
            ["1"] = "#ff4444",
            ["2"] = "#6666ff",
            ["3"] = "#cc44cc",
            ["4"] = "#ffff44",
            ["6"] = "#cc44cc",
            ["8"] = "#ff8844",
            ["12"] = "#44ffff",
            ["16"] = "#44ff44",
        };

        private void SyncBindablesFromSkin(SkinData skin)
        {
            KeySize.Value = skin.Keyboard.Size;
            KeySpacing.Value = skin.Keyboard.Spacing;
            RowSpacing.Value = skin.Keyboard.RowSpacing;
            OffsetX.Value = skin.Keyboard.OffsetX;
            OffsetY.Value = skin.Keyboard.OffsetY;
            Split.Value = skin.Keyboard.Split;
            KeyLabelSize.Value = NoteColours.LabelSizeOf(skin);
            Layout.Value = skin.Keyboard.Layout;
            ShapeType.Value = skin.Visual.ShapeType;
            ParticlesEnabled.Value = skin.Visual.ParticlesEnabled;
            KeyPressAnimation.Value = skin.Visual.KeyPressAnimation;
            KeyPressGlowIntensity.Value = skin.Visual.KeyPressGlowIntensity;
            HitGlowIntensity.Value = skin.Visual.HitGlowIntensity;
        }
    }
}
