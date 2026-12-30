using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using OpenRT.Gameplay;
using OpenRT.Skinning;

namespace OpenRT.Configuration
{
    /// <summary>
    /// A skin folder an import creates. <see cref="Document"/> is the <c>skin.json</c> written to
    /// <c>&lt;skins folder&gt;/&lt;FolderName&gt;</c>; <see cref="Name"/> is the name the skin is selected by.
    /// </summary>
    public sealed record PlannedSkin(string Name, string FolderName, JObject Document);

    /// <summary>
    /// What importing a Rhythm Typer settings export changes, worked out without touching anything. A null value means
    /// "leave the player's current setting"; every other value is already in OpenRT's unit and inside OpenRT's range, so
    /// <see cref="RtSettingsImport.Apply"/> only assigns it. Volumes are slider percentages (see <see cref="OpenRT.Audio.AudioManager.SliderDb"/>),
    /// timings whole milliseconds, keyboard offsets pixels on the 1920x1080 canvas.
    /// </summary>
    public sealed class RtSettingsImportPlan
    {
        /// <summary>One entry per setting of the export. <see cref="RtSettingsImport.Apply"/> returns it amended with what only the install can tell.</summary>
        public ImportReport Report { get; internal set; } = ImportReport.Empty;

        public double? MasterVolume { get; internal set; }
        public double? MusicVolume { get; internal set; }
        public double? HitsoundVolume { get; internal set; }
        public double? ButtonVolume { get; internal set; }
        public bool? PreservePitch { get; internal set; }

        public float? KeySize { get; internal set; }
        public float? KeySpacing { get; internal set; }
        public float? RowSpacing { get; internal set; }
        public float? OffsetX { get; internal set; }
        public float? OffsetY { get; internal set; }

        /// <summary>Kept in key pitches, which is the unit the keyboard draws it in (see <see cref="OpenRT.Skinning.SkinManager.Split"/>).</summary>
        public float? Split { get; internal set; }

        /// <summary>"qwerty" or the id of one of <see cref="CustomLayouts"/>.</summary>
        public string? Layout { get; internal set; }

        /// <summary>The export's valid custom layouts by id. They are added to the player's own; an id the player already has is replaced.</summary>
        public IReadOnlyDictionary<string, CustomKeyboardLayout> CustomLayouts { get; internal set; } = new Dictionary<string, CustomKeyboardLayout>();

        /// <summary>The three letter rows' offsets in key pitches; set on the skin the import ends up with.</summary>
        public float[]? RowOffsets { get; internal set; }

        public float? UrBarScale { get; internal set; }

        /// <summary>"#RRGGBB", the accent of the export's interface theme when the player changed it; it becomes OpenRT's accent color.</summary>
        public string? AccentColour { get; internal set; }

        public string? ShapeType { get; internal set; }
        public bool? ParticlesEnabled { get; internal set; }
        public bool? KeyPressAnimation { get; internal set; }
        public bool? ReverseApproachCircles { get; internal set; }
        public float? KeyPressGlowIntensity { get; internal set; }
        public float? HitGlowIntensity { get; internal set; }

        /// <summary>0 to 100.</summary>
        public float? NoteOpacity { get; internal set; }

        /// <summary>0 to 100, the share of the background the dim hides.</summary>
        public double? BackgroundDim { get; internal set; }

        /// <summary>"#RRGGBB", the colour behind the map background.</summary>
        public string? BackgroundColour { get; internal set; }

        public int? ApproachTimeMs { get; internal set; }
        public int? InitialDelayMs { get; internal set; }
        public int? RetryDelayMs { get; internal set; }
        public int? AudioOffsetMs { get; internal set; }
        public int? VisualOffsetMs { get; internal set; }
        public int? ReleaseOffsetMs { get; internal set; }
        public int? NoteFadeOutMs { get; internal set; }
        public int? NoteFadeInMs { get; internal set; }
        public int? TypingFadeMs { get; internal set; }
        public bool? ShowCapsLockIndicator { get; internal set; }

        /// <summary>The key the export binds to free typing, when it is one OpenRT can bind (<see cref="OpenRT.Input.FreeTypingKeys.IsBindable"/>).</summary>
        public Veldrid.Key? FreeTypingKey { get; internal set; }
        public float? ApproachStartScale { get; internal set; }
        public float? HiddenFadePoint { get; internal set; }
        public ApproachEasing? ApproachEasing { get; internal set; }

        /// <summary>At most one of <see cref="MixedApproach"/> and <see cref="CombinedApproach"/> is true.</summary>
        public bool? MixedApproach { get; internal set; }
        public bool? CombinedApproach { get; internal set; }
        public bool? HiddenApproach { get; internal set; }
        public bool? HidePerfectJudgments { get; internal set; }

        public bool? SnapColoringEnabled { get; internal set; }
        public RelativeSnapMode? SnapMode { get; internal set; }
        public bool? HoldSnapColoring { get; internal set; }

        /// <summary>The valid divisor entries of the export's snap table, replacing the player's table whole; a divisor it lacks draws white, as in the game.</summary>
        public IReadOnlyDictionary<string, string>? SnapColours { get; internal set; }

        /// <summary>Whether the OD override mod is on (the game's custom OD switch).</summary>
        public bool? OdOverrideEnabled { get; internal set; }

        /// <summary>The OD override's value, already inside 0 to 11 and on a step of 0.1 (the game's custom OD).</summary>
        public double? OdOverride { get; internal set; }

        public bool? SimultaneousNotes { get; internal set; }
        public bool? IgnoreSimultaneousHolds { get; internal set; }

        /// <summary>"#RRGGBB", or "#RRGGBBAA" when translucent.</summary>
        public string? SimultaneousNoteColour { get; internal set; }

        /// <summary>
        /// The typing box keys of the export (see <see cref="TypingSkinKeys.GameKeys"/>) that held a usable value, written as a
        /// <c>colors</c> object of a skin file: colors as "#RRGGBB" or "#RRGGBBAA", sizes as numbers in OpenRT's range. It goes
        /// into the skin the import writes, or onto the current skin when no skin is written. Empty when the export had none.
        /// </summary>
        public JObject TypingLook { get; internal set; } = new();

        /// <summary>The skin folder to write and select, for an export whose skin is custom or the game's default.</summary>
        public PlannedSkin? NewSkin { get; internal set; }

        /// <summary>The name of an installed skin to select, for an export whose skin is a Rhythm Typer skin file ("rts").</summary>
        public string? InstalledSkinName { get; internal set; }
    }
}
