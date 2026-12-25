using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;

namespace OpenRT.Skinning
{
    /// <summary>The colours of Rhythm Typer's "Custom skin" editor.</summary>
    public enum SkinColourField
    {
        Key,
        Border,
        Pressed,
        Label,
        LabelPressed,
        Approach,
        HoldNote,
        HoldNoteActive,
        Simultaneous
    }

    /// <summary>The colors of a typing section's box, in the order the skin editor lists them.</summary>
    public enum TypingColourField
    {
        Background,
        Border,
        Correct,
        Incorrect,
        Current,
        Pending,
        Glow,
        TimeBar,
        TimeBarTrack
    }

    /// <summary>The per-key colour maps of a skin, in the order the skin editor lists them.</summary>
    public enum KeyMap
    {
        Key,
        Pressed,
        Border,
        Label,
        Approach,
        HoldNote,
        HoldNoteHeld
    }

    /// <summary>Which keys a per-key edit reaches: the chosen key, its row, or every key.</summary>
    public enum KeyScope
    {
        Key,
        Row,
        All
    }

    /// <summary>
    /// Names the undo step one edit group made (see <see cref="SkinEditSession.EndGroup"/>). It stays comparable with the
    /// session's top undo step through <see cref="SkinEditSession.IsTopUndoStep"/>, which is true only while that step is on top
    /// of the undo stack, and again after a Redo puts it back there.
    /// </summary>
    public readonly record struct UndoGroupToken(long StepId);

    /// <summary>The files a skin refers to by name.</summary>
    public enum SkinFileKind
    {
        Judgement,
        Sound,
        Hitsound
    }

    /// <summary>
    /// How a skin draws its keys, as <see cref="NoteColours.KeyFor"/> decides: from one set of custom colors when the skin
    /// sets <c>keyColor</c>, otherwise from each key's own entry in the per-key colour tables.
    /// </summary>
    public enum KeyStyle
    {
        Custom,
        PerKey
    }

    /// <summary>The sets of 9K lane colors the skin editor offers, in the order it lists them.</summary>
    public enum NineKeyColourSet
    {
        /// <summary>The colors PMS players know (<see cref="VsrgSkinData.PmsLaneHexes"/>).</summary>
        Pms,

        /// <summary>White and cyan in turns (<see cref="VsrgSkinData.AlternatingNineKeyHexes"/>).</summary>
        Alternating,
    }

    /// <summary>
    /// An edit of one skin: every read gives the value the skin editor shows for the skin's <see cref="Style"/> and every
    /// change applies to the skin at once, then reaches its <c>skin.json</c> shortly after through a temporary file. A
    /// control edits only the fields its style reads, so no edit changes how the skin looks beyond the field edited;
    /// <see cref="SwitchKeyStyle"/> is the one way to change the style. Every change is one undo step, and the file as it
    /// was before the session's first change is copied into the skin's history folder. Edits come from the update thread;
    /// the draw thread only reads, so per-key and file tables are replaced whole instead of changed in place.
    /// </summary>
    public sealed class SkinEditSession : IDisposable
    {
        /// <summary>Name of the editable folder skin created when editing a built-in VSRG preset.</summary>
        public const string CustomVsrgSkinName = "Custom VSRG skin";

        /// <summary>Keymodes offered in the VSRG lane color editor.</summary>
        public static readonly IReadOnlyList<string> VsrgKeymodes = new[] { "4K", "5K", "6K", "7K", "7K+1", "9K" };

        /// <summary>Changes are gathered for this long before skin.json is written.</summary>
        public const int SaveDelayMs = 500;

        /// <summary>The keys the per-key page shows, one string per row of the keyboard.</summary>
        public static readonly IReadOnlyList<string> KeyRows = new[] { "qwertyuiop", "asdfghjkl;", "zxcvbnm,./" };

        public static readonly IReadOnlyList<string> JudgementNames = new[] { "perfect", "good", "ok", "miss", "catch_miss", "caught" };

        public static readonly IReadOnlyList<string> SoundNames = new[] { "hitsound", "typesound", "correctsound", "combobreak", "applause", "failsound", "buttonsound" };

        public static readonly IReadOnlyList<string> HitsoundSets = new[] { "normal", "soft", "drum" };

        public static readonly IReadOnlyList<string> HitsoundParts = new[] { "hitnormal", "hitclap", "hitwhistle", "hitfinish", "sliderslide" };

        public const float MinJudgementScale = 0.1f;
        public const float MaxJudgementScale = 3f;
        public const float JudgementScaleStep = 0.1f;

        /// <summary>The colours an .rts skin's keys take where the skin gives none (Rhythm Typer's hard-coded key look).</summary>
        public static readonly Colour4 FallbackKey = Colour4.FromHex("#2A2A3E");
        public static readonly Colour4 FallbackPressed = Colour4.FromHex("#6366F1");
        public static readonly Colour4 FallbackBorder = Colour4.FromHex("#444444");

        /// <summary>The key of a hitsound in a skin's table: its set and part, such as "soft-hitclap".</summary>
        public static string HitsoundKey(string set, string part) => $"{set}-{part}";

        /// <summary>How many undo steps a session keeps.</summary>
        public const int MaxUndoSteps = 200;

        /// <summary>
        /// Repeated edits of one control that follow each other closer than this many milliseconds are one undo step, so a
        /// slider drag or a held arrow key can be undone in one go.
        /// </summary>
        public int CoalesceWindowMs { get; set; } = 800;

        private readonly SkinData skin;
        private readonly string? folder;
        private readonly SkinManager? player;
        private readonly Action<string> report;
        private readonly object sync = new();
        // Created by the first edit of a skin with a folder, so a session that only reads (the editor mock draws one per frame) holds none.
        private Timer? saveTimer;
        private bool savePending;
        private bool disposed;

        // The skin.json of the skin as it stands now, parsed and as text, read when the session first needs it. Each undo step
        // is the text of the state before a change, so undoing writes back exactly what the file held.
        private JObject? document;
        private string? documentText;
        private string? unreadable;
        private readonly List<UndoStep> undoSteps = new();
        private readonly List<UndoStep> redoSteps = new();
        private long lastStepId;
        private bool backedUp;
        private string? lastKey;
        private long lastEditTick;
        // How many BeginGroup calls are open, and the id of the step the open group made (0 until its first change).
        private int groupDepth;
        private long groupStepId;
        // What the group's step took off the history when it was pushed, so a group that ends where it began gives it back.
        private List<UndoStep>? groupClearedRedo;
        private UndoStep? groupEvicted;
        // The custom key colour of a skin switched to per-key colours, so switching back in the same session brings it back.
        private object? keyColorStash;

        /// <param name="skin">The skin edited in place.</param>
        /// <param name="folder">The skin's folder, or null for an in-memory edit that is never written (the editor mock).</param>
        /// <param name="player">Supplies the player's snap and simultaneous-note settings that apply where the skin sets none.</param>
        /// <param name="report">Receives log lines; the console when null.</param>
        public SkinEditSession(SkinData skin, string? folder = null, SkinManager? player = null, Action<string>? report = null)
        {
            this.skin = skin;
            this.folder = folder;
            this.player = player;
            this.report = report ?? Console.WriteLine;
        }

        /// <summary>Raised after every edit of the skin (not of the key selection), on the thread that edited.</summary>
        public event Action? Changed;

        public SkinData Skin => skin;

        public bool IsVsrg => skin.Vsrg != null;

        public string SkinName => skin.Name;

        public string? Folder => folder;

        // ---------------------------------------------------------------- opening

        /// <summary>
        /// The session for the skin in use: a skin read from a folder is edited as it is; with a built-in skin selected, the
        /// folder skin named "Custom skin" is edited (made from the game's custom-skin defaults when it does not exist) and
        /// selected, as the game switches to its custom skin, with the player's key, shape and effect settings unchanged. A
        /// built-in skin is never changed. Returns null, after logging <c>ERR_SKIN_CUSTOM_CREATE_FAILED</c>, when that skin
        /// cannot be written.
        /// </summary>
        public static SkinEditSession? Open(SkinManager skins, Action<string>? report = null)
        {
            var current = skins.CurrentSkin.Value;
            var entry = FindEntry(skins, s => ReferenceEquals(s.Skin, current));
            if (entry == null)
            {
                entry = FindEntry(skins, s => string.Equals(s.Skin.Name, CustomSkinDefaults.SkinName, StringComparison.OrdinalIgnoreCase))
                        ?? CreateCustomSkin(skins, report ?? Console.WriteLine);
                if (entry == null) return null;
                SelectKeepingSettings(skins, entry.Value.Skin.Name);
                entry = FindEntry(skins, s => ReferenceEquals(s.Skin, skins.CurrentSkin.Value)) ?? entry;
            }
            return new SkinEditSession(entry.Value.Skin, entry.Value.Folder, skins, report);
        }

        // Selecting a skin resets the player's key size, spacing, offsets, layout, shape, effects and label size to the skin's own
        // values. The editor's skin is chosen as the game switches to its custom skin, which leaves all of them as the player set them.
        private static void SelectKeepingSettings(SkinManager skins, string name)
        {
            var kept = (Size: skins.KeySize.Value, Spacing: skins.KeySpacing.Value, RowSpacing: skins.RowSpacing.Value,
                OffsetX: skins.OffsetX.Value, OffsetY: skins.OffsetY.Value, Split: skins.Split.Value, Layout: skins.Layout.Value,
                LabelSize: skins.KeyLabelSize.Value, Shape: skins.ShapeType.Value, Particles: skins.ParticlesEnabled.Value,
                PressAnimation: skins.KeyPressAnimation.Value, PressGlow: skins.KeyPressGlowIntensity.Value, HitGlow: skins.HitGlowIntensity.Value);

            skins.SelectSkin(name);

            skins.KeySize.Value = kept.Size;
            skins.KeySpacing.Value = kept.Spacing;
            skins.RowSpacing.Value = kept.RowSpacing;
            skins.OffsetX.Value = kept.OffsetX;
            skins.OffsetY.Value = kept.OffsetY;
            skins.Split.Value = kept.Split;
            skins.Layout.Value = kept.Layout;
            skins.KeyLabelSize.Value = kept.LabelSize;
            skins.ShapeType.Value = kept.Shape;
            skins.ParticlesEnabled.Value = kept.Particles;
            skins.KeyPressAnimation.Value = kept.PressAnimation;
            skins.KeyPressGlowIntensity.Value = kept.PressGlow;
            skins.HitGlowIntensity.Value = kept.HitGlow;
        }

        /// <summary>The session for the skin loaded from <paramref name="folder"/>, which is selected with the player's key, shape and effect settings unchanged; null when no skin was loaded from it.</summary>
        public static SkinEditSession? OpenFolder(SkinManager skins, string folder, Action<string>? report = null)
        {
            var entry = FindEntry(skins, s => SamePath(s.Folder, folder));
            if (entry == null) return null;
            if (entry.Value.Skin.Vsrg != null)
            {
                skins.SelectVsrgSkin(entry.Value.Skin.Name);
                entry = FindEntry(skins, s => ReferenceEquals(s.Skin, skins.CurrentVsrgSkin.Value)) ?? entry;
            }
            else
            {
                SelectKeepingSettings(skins, entry.Value.Skin.Name);
                entry = FindEntry(skins, s => ReferenceEquals(s.Skin, skins.CurrentSkin.Value)) ?? entry;
            }
            return new SkinEditSession(entry.Value.Skin, entry.Value.Folder, skins, report);
        }

        private static (string Folder, SkinData Skin)? FindEntry(SkinManager skins, Func<(string Folder, SkinData Skin), bool> match)
        {
            foreach (var entry in skins.FolderSkins)
            {
                if (match(entry)) return entry;
            }
            return null;
        }

        private static bool SamePath(string a, string b) =>
            string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar), StringComparison.Ordinal);

        private static (string Folder, SkinData Skin)? CreateCustomSkin(SkinManager skins, Action<string> report)
        {
            string folder = Path.Combine(skins.SkinsDirectory, CustomSkinDefaults.SkinName);
            try
            {
                // A folder that already holds a skin.json is that skin, whatever name it carries.
                if (!File.Exists(Path.Combine(folder, SkinFile.FileName)))
                {
                    var created = new SkinData { Name = CustomSkinDefaults.SkinName, Author = "OpenRT", Description = "" };
                    CustomSkinDefaults.Apply(created.Colors);
                    UseAccentForPressedKey(created.Colors, skins.BuiltInAccent);
                    // Patch writes the legacy labelSize too; the custom size keeps a later switch to per-key colors at the size this skin had.
                    created.Colors.LabelSize = CustomSkinDefaults.LabelSize;
                    var document = new JObject
                    {
                        ["name"] = created.Name,
                        ["author"] = created.Author,
                        ["version"] = created.Version,
                        ["description"] = created.Description
                    };
                    SkinFile.Patch(document, created);
                    WriteNewSkinColours(document, skins.BuiltInAccent);
                    SkinFile.WriteDocument(folder, document);
                }
                if (!skins.LoadSkinFromDirectory(folder))
                {
                    report($"[ERROR] ERR_SKIN_CUSTOM_CREATE_FAILED: {folder}: the skin could not be loaded");
                    return null;
                }
                return FindEntry(skins, s => SamePath(s.Folder, folder));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                report($"[ERROR] ERR_SKIN_CUSTOM_CREATE_FAILED: {folder}: {ex.Message}");
                return null;
            }
        }

        // A new skin's pressed key is the player's accent, with the label colour that reads on it.
        private static void UseAccentForPressedKey(SkinColors colors, Colour4 accent)
        {
            colors.KeyPressedColor = CustomSkinDefaults.Rgba(accent);
            colors.KeyLabelPressedColor = CustomSkinDefaults.Rgba(OpenRT.UI.Kit.UiColourMath.ContrastText(accent));
        }

        // SkinFile.Patch writes only the fields the editor owns, so a new skin states its accent and judgment colours beside
        // them. It keeps them: a skin from a folder does not follow the player's accent.
        private static void WriteNewSkinColours(JObject document, Colour4 accent)
        {
            var colors = (JObject)document["colors"]!;
            colors["accent"] = HexColour.Format(accent);
            colors["judgmentMarvelous"] = DefaultColours.Marvelous;
            colors["judgment300"] = DefaultColours.Perfect;
            colors["judgment200"] = DefaultColours.Great;
            colors["judgment100"] = DefaultColours.Good;
            colors["judgment50"] = DefaultColours.Bad;
            colors["judgmentMiss"] = DefaultColours.Miss;
        }

        /// <summary>
        /// Opens an edit session for the active VSRG skin: a folder-backed VSRG skin is edited in place; with a built-in
        /// VSRG preset selected, creates or opens <see cref="CustomVsrgSkinName"/> and selects it into
        /// <see cref="SkinManager.CurrentVsrgSkin"/> without disturbing the active Typing skin.
        /// </summary>
        public static SkinEditSession? OpenVsrg(SkinManager skins, Action<string>? report = null)
        {
            var log = report ?? Console.WriteLine;
            var current = skins.CurrentVsrgSkin.Value;
            var entry = FindEntry(skins, s => ReferenceEquals(s.Skin, current) && s.Skin.Vsrg != null);
            if (entry == null)
            {
                entry = FindEntry(skins, s => string.Equals(s.Skin.Name, CustomVsrgSkinName, StringComparison.OrdinalIgnoreCase) && s.Skin.Vsrg != null)
                        ?? CreateCustomVsrgSkin(skins, log);
                if (entry == null) return null;
                skins.SelectVsrgSkin(entry.Value.Skin.Name);
                entry = FindEntry(skins, s => ReferenceEquals(s.Skin, skins.CurrentVsrgSkin.Value)) ?? entry;
            }
            return new SkinEditSession(entry.Value.Skin, entry.Value.Folder, skins, log);
        }

        private static (string Folder, SkinData Skin)? CreateCustomVsrgSkin(SkinManager skins, Action<string> report)
        {
            string folder = Path.Combine(skins.SkinsDirectory, CustomVsrgSkinName);
            try
            {
                if (!File.Exists(Path.Combine(folder, SkinFile.FileName)))
                {
                    var created = new SkinData
                    {
                        Name = CustomVsrgSkinName,
                        Author = "OpenRT",
                        Description = "",
                        Vsrg = VsrgSkinData.CreateDefault()
                    };
                    CustomSkinDefaults.Apply(created.Colors);
                    UseAccentForPressedKey(created.Colors, skins.BuiltInAccent);
                    created.Colors.LabelSize = CustomSkinDefaults.LabelSize;
                    created.Vsrg.ReceptorPressedColor = HexColour.Format(skins.BuiltInAccent);
                    var doc = new JObject
                    {
                        ["name"] = created.Name,
                        ["author"] = created.Author,
                        ["version"] = created.Version,
                        ["description"] = created.Description
                    };
                    SkinFile.Patch(doc, created);
                    WriteNewSkinColours(doc, skins.BuiltInAccent);
                    doc["vsrg"] = JObject.FromObject(created.Vsrg);
                    SkinFile.WriteDocument(folder, doc);
                }
                if (!skins.LoadSkinFromDirectory(folder))
                {
                    report($"[ERROR] ERR_SKIN_CUSTOM_CREATE_FAILED: {folder}: the VSRG skin could not be loaded");
                    return null;
                }
                var loaded = FindEntry(skins, s => SamePath(s.Folder, folder));
                if (loaded is { } found && found.Skin.Vsrg == null)
                    found.Skin.Vsrg = VsrgSkinData.CreateDefault();
                return loaded;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                report($"[ERROR] ERR_SKIN_CUSTOM_CREATE_FAILED: {folder}: {ex.Message}");
                return null;
            }
        }

        // ---------------------------------------------------------------- colours

        /// <summary>How the skin draws its keys now.</summary>
        public KeyStyle Style => skin.Colors.UsesCustomColours ? KeyStyle.Custom : KeyStyle.PerKey;

        /// <summary>
        /// The colour the editor shows for <paramref name="field"/>: the one the skin's <see cref="Style"/> draws with, or the
        /// game's default for it where the skin sets none. The key fill has no value of its own in the per-key style, where
        /// each key has its own fill.
        /// </summary>
        public Colour4 Colour(SkinColourField field)
        {
            var c = skin.Colors;
            bool custom = Style == KeyStyle.Custom;
            return field switch
            {
                SkinColourField.Key => custom ? Colour4.FromObject(c.KeyColor, CustomSkinDefaults.Key) : NoteColours.LegacyKeyFill,
                SkinColourField.Border => custom ? Colour4.FromObject(c.KeyBorderColor, CustomSkinDefaults.Border) : Colour4.FromObject(c.Border, NoteColours.LegacyKeyBorder),
                SkinColourField.Pressed => Colour4.FromObject(c.KeyPressedColor, custom ? CustomSkinDefaults.Pressed : NoteColours.LegacyKeyPressed),
                SkinColourField.Label => custom ? Colour4.FromObject(c.KeyLabelColor, CustomSkinDefaults.Label) : Colour4.FromObject(c.Label, Colour4.White),
                SkinColourField.LabelPressed => custom ? Colour4.FromObject(c.KeyLabelPressedColor, CustomSkinDefaults.LabelPressed) : Colour(SkinColourField.Label),
                // A note reads the legacy form first (see NoteColours.SkinApproach and SkinHold), so that is the value in effect.
                SkinColourField.Approach => Colour4.FromObject(c.ApproachCircle ?? c.ApproachCircleColor, custom ? CustomSkinDefaults.Approach : c.Accent),
                SkinColourField.HoldNote => Colour4.FromObject(c.HoldNote ?? c.HoldNoteColor ?? c.HoldNoteBorderColor, custom ? CustomSkinDefaults.HoldFill : c.Accent.MultiplyAlpha(0.6f)),
                SkinColourField.HoldNoteActive => Colour4.FromObject(c.HoldNoteActive ?? c.HoldNoteActiveColor, custom ? CustomSkinDefaults.HoldActive : c.Accent.MultiplyAlpha(0.8f)),
                _ => Colour4.FromObject(c.SimultaneousNoteColor, player != null ? Colour4.FromHex(player.SimultaneousNoteColour.Value) : CustomSkinDefaults.Simultaneous)
            };
        }

        /// <summary>
        /// Sets <paramref name="field"/>'s red, green and blue to those of <paramref name="rgb"/>, in the field the skin's
        /// <see cref="Style"/> reads (for example the label colour is <c>keyLabelColor</c> for custom colors and <c>label</c>
        /// for per-key colors). The key fill has no field in the per-key style, and the pressed label colour none in either
        /// style but the custom one; those calls change nothing. The key, pressed key and simultaneous note colours keep
        /// their opacity (see <see cref="SetOpacity"/>); the others are opaque. In the custom style the hold note fill also
        /// sets the hold note border colour, as the game's editor does, and a ring or hold colour clears the legacy field
        /// that would override it.
        /// </summary>
        public void SetColour(SkinColourField field, Colour4 rgb) => Edit(() =>
        {
            var c = skin.Colors;
            bool custom = Style == KeyStyle.Custom;
            var opaque = new Colour4(rgb.R, rgb.G, rgb.B, 1f);
            var kept = new Colour4(rgb.R, rgb.G, rgb.B, Colour(field).A);
            switch (field)
            {
                case SkinColourField.Key:
                    if (custom)
                    {
                        DropSharedKeyColours(c);
                        c.KeyColor = CustomSkinDefaults.Rgba(kept);
                    }
                    break;
                case SkinColourField.Border:
                    if (custom) c.KeyBorderColor = CustomSkinDefaults.Rgba(opaque);
                    else c.Border = LegacyColour(opaque);
                    break;
                case SkinColourField.Pressed:
                    if (custom) c.KeyPressedColor = CustomSkinDefaults.Rgba(kept);
                    else c.KeyPressedColor = LegacyColour(kept);
                    break;
                case SkinColourField.Label:
                    if (custom) c.KeyLabelColor = CustomSkinDefaults.Rgba(opaque);
                    else c.Label = LegacyColour(opaque);
                    break;
                case SkinColourField.LabelPressed:
                    if (custom) c.KeyLabelPressedColor = CustomSkinDefaults.Rgba(opaque);
                    break;
                case SkinColourField.Approach:
                    if (custom)
                    {
                        c.ApproachCircleColor = CustomSkinDefaults.Rgba(opaque);
                        c.ApproachCircle = null;
                    }
                    else
                    {
                        c.ApproachCircle = LegacyColour(opaque);
                    }
                    break;
                case SkinColourField.HoldNote:
                    if (custom)
                    {
                        c.HoldNoteColor = CustomSkinDefaults.Rgba(opaque);
                        c.HoldNoteBorderColor = CustomSkinDefaults.Rgba(opaque);
                        c.HoldNote = null;
                    }
                    else
                    {
                        c.HoldNote = LegacyColour(opaque);
                    }
                    break;
                case SkinColourField.HoldNoteActive:
                    if (custom)
                    {
                        c.HoldNoteActiveColor = CustomSkinDefaults.Rgba(opaque);
                        c.HoldNoteActive = null;
                    }
                    else
                    {
                        c.HoldNoteActive = LegacyColour(opaque);
                    }
                    break;
                default:
                    c.SimultaneousNoteColor = CustomSkinDefaults.Rgba(kept);
                    c.SimultaneousNoteGlowColor = CustomSkinDefaults.Rgba(kept);
                    break;
            }
        }, $"colour:{field}");

        /// <summary>
        /// Sets the opacity (0-1) of the key, pressed key or simultaneous note colour; other fields have none and are left
        /// alone, and so is the key colour of a skin that draws each key from its own entry.
        /// </summary>
        public void SetOpacity(SkinColourField field, float opacity)
        {
            if (field is not (SkinColourField.Key or SkinColourField.Pressed or SkinColourField.Simultaneous)) return;
            Edit(() =>
            {
                var current = Colour(field);
                var withOpacity = new Colour4(current.R, current.G, current.B, (float)Math.Round(Math.Clamp(opacity, 0f, 1f), 2));
                var c = skin.Colors;
                switch (field)
                {
                    case SkinColourField.Key:
                        if (Style != KeyStyle.Custom) break;
                        DropSharedKeyColours(c);
                        c.KeyColor = CustomSkinDefaults.Rgba(withOpacity);
                        break;
                    case SkinColourField.Pressed:
                        c.KeyPressedColor = Style == KeyStyle.Custom ? CustomSkinDefaults.Rgba(withOpacity) : LegacyColour(withOpacity);
                        break;
                    default:
                        var token = CustomSkinDefaults.Rgba(withOpacity);
                        c.SimultaneousNoteColor = token;
                        c.SimultaneousNoteGlowColor = token.DeepClone();
                        break;
                }
            }, $"opacity:{field}");
        }

        // An export writes the shared colour into keyColors for every key without its own. Before the shared colour changes,
        // those entries go: left behind, they would read as colours of their own.
        private static void DropSharedKeyColours(SkinColors c)
        {
            var shared = Colour4.FromObject(c.KeyColor, CustomSkinDefaults.Key);
            c.KeyColors = new Dictionary<string, object>(
                c.KeyColors.Where(e => !HexColour.SameShade(Colour4.FromObject(e.Value, Colour4.White), shared)),
                StringComparer.OrdinalIgnoreCase);
        }

        // A colour as a per-key skin stores one: plain hex while opaque, as the game's own skins do, else the channel object.
        private static object LegacyColour(Colour4 colour) =>
            colour.A >= 0.999f ? HexColour.Format(colour) : CustomSkinDefaults.Rgba(colour);

        // ---------------------------------------------------------------- numbers and switches

        public float BorderThickness => skin.Colors.KeyBorderThickness;

        /// <summary>The label size the skin's file sets for its <see cref="Style"/>, in pixels at 1080p; keys are drawn at <see cref="DrawnLabelSize"/>.</summary>
        public float LabelSize => Style == KeyStyle.Custom
            ? skin.Colors.KeyLabelSize ?? CustomSkinDefaults.LabelSize
            : skin.Colors.LabelSize > 0f ? skin.Colors.LabelSize : NoteColours.LegacyLabelSize;

        /// <summary>
        /// The label size keys are drawn with: the player's label size setting when the session knows the player, which is what
        /// play draws for every skin, else <see cref="LabelSize"/>.
        /// </summary>
        public float DrawnLabelSize => player?.KeyLabelSize.Value ?? LabelSize;

        public bool LabelsShown => skin.Colors.KeyLabelEnabled;

        public float NoteThickness => skin.Colors.ApproachCircleThickness;

        public float HoldOpacity => skin.Colors.HoldNoteOpacity;

        // The border thickness and the label switch are read by every key look.
        public void SetBorderThickness(float value) => Edit(() => skin.Colors.KeyBorderThickness = (float)Math.Round(Math.Clamp(value, 0f, 10f)), "border-thickness");

        public void SetLabelsShown(bool shown) => Edit(() => skin.Colors.KeyLabelEnabled = shown);

        /// <summary>Sets the label size in the field the skin's <see cref="Style"/> reads: <c>keyLabelSize</c> or <c>labelSize</c>.</summary>
        public void SetLabelSize(float value) => Edit(() =>
        {
            float size = (float)Math.Round(Math.Clamp(value, SkinManager.MinLabelSize, SkinManager.MaxLabelSize));
            if (Style == KeyStyle.Custom) skin.Colors.KeyLabelSize = size;
            else skin.Colors.LabelSize = size;
        }, "label-size");

        /// <summary>Sets the note thickness: the approach circle's and the hold note's outline width.</summary>
        public void SetNoteThickness(float value) => Edit(() =>
        {
            float thickness = (float)Math.Round(Math.Clamp(value, 1f, 20f));
            skin.Colors.ApproachCircleThickness = thickness;
            skin.Colors.HoldNoteThickness = thickness;
        }, "note-thickness");

        public void SetHoldOpacity(float value) => Edit(() => skin.Colors.HoldNoteOpacity = (float)Math.Round(Math.Clamp(value, 0f, 1f), 2), "hold-opacity");

        // ---------------------------------------------------------------- typing box

        /// <summary>The color the skin sets for <paramref name="field"/>, or null where it sets none and the box follows the UI theme.</summary>
        public Colour4? TypingColour(TypingColourField field) => TypingColourOf(skin.Colors, field) is { } value ? Colour4.FromObject(value, Colour4.White) : null;

        /// <summary>Sets <paramref name="field"/> to <paramref name="colour"/>, opacity included,, as the object the game stores colors in.</summary>
        public void SetTypingColour(TypingColourField field, Colour4 colour) => Edit(() =>
        {
            var token = CustomSkinDefaults.Rgba(colour);
            var c = skin.Colors;
            switch (field)
            {
                case TypingColourField.Background: c.TypingBackgroundColor = token; break;
                case TypingColourField.Border: c.TypingBorderColor = token; break;
                case TypingColourField.Correct: c.CorrectCharColor = token; break;
                case TypingColourField.Incorrect: c.IncorrectCharColor = token; break;
                case TypingColourField.Current: c.TypingCurrentCharColor = token; break;
                case TypingColourField.Pending: c.TypingPendingCharColor = token; break;
                case TypingColourField.Glow: c.TypingGlowColor = token; break;
                case TypingColourField.TimeBar: c.TypingTimeBarColor = token; break;
                default: c.TypingTimeBarTrackColor = token; break;
            }
        }, $"typing-colour:{field}");

        /// <summary>The text size the skin sets, in pixels at 1080p, or null where the box uses the theme's size.</summary>
        public float? TypingTextSize => skin.Colors.TypingTextSize;

        /// <summary>The padding the skin sets, in pixels at 1080p, or null where the box uses the theme's padding.</summary>
        public float? TypingPadding => skin.Colors.TypingPadding;

        public void SetTypingTextSize(float value) => Edit(() =>
            skin.Colors.TypingTextSize = (float)Math.Round(Math.Clamp(value, TypingSkinKeys.MinTextSize, TypingSkinKeys.MaxTextSize)), "typing-text-size");

        public void SetTypingPadding(float value) => Edit(() =>
            skin.Colors.TypingPadding = (float)Math.Round(Math.Clamp(value, TypingSkinKeys.MinPadding, TypingSkinKeys.MaxPadding)), "typing-padding");

        private static object? TypingColourOf(SkinColors c, TypingColourField field) => field switch
        {
            TypingColourField.Background => c.TypingBackgroundColor,
            TypingColourField.Border => c.TypingBorderColor,
            TypingColourField.Correct => c.CorrectCharColor,
            TypingColourField.Incorrect => c.IncorrectCharColor,
            TypingColourField.Current => c.TypingCurrentCharColor,
            TypingColourField.Pending => c.TypingPendingCharColor,
            TypingColourField.Glow => c.TypingGlowColor,
            TypingColourField.TimeBar => c.TypingTimeBarColor,
            _ => c.TypingTimeBarTrackColor
        };

        // ---------------------------------------------------------------- key style

        /// <summary>
        /// Switches the skin to the other <see cref="Style"/>. This is the only edit that does; it keeps every field of the style
        /// it leaves except the custom key colour, which a skin must not have to draw per key (the session keeps it for
        /// switching back). A switch to custom colors starts the fields it needs from what the skin draws now (its
        /// border, label and label size), so only the way keys are filled changes.
        /// </summary>
        public void SwitchKeyStyle() => Edit(() =>
        {
            var c = skin.Colors;
            if (Style == KeyStyle.Custom)
            {
                keyColorStash = c.KeyColor;
                c.KeyColor = null;
                c.Border ??= Copy(c.KeyBorderColor);
                c.Label ??= Copy(c.KeyLabelColor);
                if (document?["colors"]?["labelSize"] == null) c.LabelSize = c.KeyLabelSize ?? CustomSkinDefaults.LabelSize;
                return;
            }
            c.KeyColor = keyColorStash ?? CustomSkinDefaults.Rgba(CustomSkinDefaults.Key);
            keyColorStash = null;
            c.KeyBorderColor ??= Copy(c.Border) ?? CustomSkinDefaults.Rgba(CustomSkinDefaults.Border);
            c.KeyLabelColor ??= Copy(c.Label) ?? CustomSkinDefaults.Rgba(CustomSkinDefaults.Label);
            c.KeyPressedColor ??= CustomSkinDefaults.Rgba(CustomSkinDefaults.Pressed);
            c.KeyLabelPressedColor ??= CustomSkinDefaults.Rgba(CustomSkinDefaults.LabelPressed);
            c.KeyLabelSize ??= c.LabelSize > 0f ? c.LabelSize : CustomSkinDefaults.LabelSize;
        });

        private static object? Copy(object? colour) => colour is JToken token ? token.DeepClone() : colour;

        // ---------------------------------------------------------------- extra note colouring

        public bool SimultaneousNotes => skin.Colors.SimultaneousNotesEnabled ?? player?.SimultaneousNotes.Value ?? false;

        public bool IgnoreSimultaneousForHolds => skin.Colors.IgnoreSimultaneousForHoldNotes ?? player?.IgnoreSimultaneousHolds.Value ?? false;

        public void SetSimultaneousNotes(bool on) => Edit(() => skin.Colors.SimultaneousNotesEnabled = on);

        public void SetIgnoreSimultaneousForHolds(bool on) => Edit(() => skin.Colors.IgnoreSimultaneousForHoldNotes = on);

        /// <summary>The snap colouring switch: the skin's when it sets one, else the player's setting.</summary>
        public bool SnapColouring => skin.SnapColoringEnabled ?? player?.SnapColoringEnabled.Value ?? false;

        /// <summary>How a note's beat is chosen, as a skin stores it ("nearest", "forward" or "global").</summary>
        public string SnapMode => skin.SnapColoringEnabled != null
            ? RelativeSnapModes.Format(RelativeSnapModes.Parse(TableString(skin.SnapColors, "relativeSnapMode")))
            : RelativeSnapModes.Format(player?.SnapMode.Value ?? RelativeSnapMode.Nearest);

        public bool HoldSnapColouring => skin.SnapColoringEnabled != null
            ? skin.SnapColors == null || !skin.SnapColors.TryGetValue("holdNoteSnapColoringEnabled", out var on) || BoolOf(on) != false
            : player?.HoldSnapColoring.Value ?? true;

        /// <summary>The snap colours by divisor ("1", "2", ...), as hex text, in the game's order.</summary>
        public IReadOnlyList<(string Divisor, string Hex)> SnapColours()
        {
            var defaults = SkinManager.DefaultSnapColours();
            // A skin that sets its snap switch brings its own table (the game's defaults without one), as NoteColouringOptions.Resolve reads it.
            bool skinOwns = skin.SnapColoringEnabled != null;
            return defaults.Keys.Select(divisor =>
            {
                if (skinOwns)
                {
                    return skin.SnapColors != null && skin.SnapColors.TryGetValue(divisor, out var value) && value is string text ? (divisor, text) : (divisor, defaults[divisor]);
                }
                return player != null && player.SnapColours.Value.TryGetValue(divisor, out var own) ? (divisor, own) : (divisor, defaults[divisor]);
            }).ToList();
        }

        public void SetSnapColouring(bool on) => Edit(() =>
        {
            OwnSnapColouring();
            skin.SnapColoringEnabled = on;
        });

        public void SetSnapMode(string mode) => Edit(() =>
        {
            OwnSnapColouring();
            ReplaceSnapEntry("relativeSnapMode", RelativeSnapModes.Format(RelativeSnapModes.Parse(mode)));
        });

        public void SetHoldSnapColouring(bool on) => Edit(() =>
        {
            OwnSnapColouring();
            ReplaceSnapEntry("holdNoteSnapColoringEnabled", on);
        });

        /// <summary>Sets the colour of beat division <paramref name="divisor"/> ("1", "2", ...).</summary>
        public void SetSnapColour(string divisor, Colour4 rgb) => Edit(() =>
        {
            OwnSnapColouring();
            ReplaceSnapEntry(divisor, HexColour.FormatLower(rgb));
        }, $"snap-colour:{divisor}");

        // The skin's snap fields apply only together, so the first edit of one writes the others from what applies now.
        private void OwnSnapColouring()
        {
            if (skin.SnapColoringEnabled != null) return;
            var table = new Dictionary<string, object>();
            foreach (var (divisor, hex) in SnapColours()) table[divisor] = hex;
            table["relativeSnapMode"] = SnapMode;
            table["holdNoteSnapColoringEnabled"] = HoldSnapColouring;
            skin.SnapColors = table;
            skin.SnapColoringEnabled = SnapColouring;
        }

        private void ReplaceSnapEntry(string key, object value)
        {
            var copy = skin.SnapColors == null ? new Dictionary<string, object>() : new Dictionary<string, object>(skin.SnapColors);
            copy[key] = value;
            skin.SnapColors = copy;
            if (skin.SnapColorsUnnamed.Contains(key)) skin.SnapColorsUnnamed = skin.SnapColorsUnnamed.Where(other => other != key).ToArray();
        }

        private static string? TableString(IReadOnlyDictionary<string, object>? table, string key) =>
            table != null && table.TryGetValue(key, out var value) ? value?.ToString() : null;

        private static bool? BoolOf(object? value) => value switch
        {
            bool b => b,
            JValue { Type: JTokenType.Boolean } j => (bool)j,
            _ => null
        };

        // ---------------------------------------------------------------- per-key colours

        /// <summary>The key the per-key page has chosen.</summary>
        public string PrimaryKey { get; private set; } = "q";

        public KeyScope Scope { get; private set; } = KeyScope.Key;

        /// <summary>The keys an edit reaches, in keyboard order.</summary>
        public IReadOnlyList<string> SelectedKeys
        {
            get
            {
                var all = KeyRows.SelectMany(row => row.Select(ch => ch.ToString())).ToList();
                return Scope switch
                {
                    KeyScope.All => all,
                    KeyScope.Row => KeyRows[RowOf(PrimaryKey)].Select(ch => ch.ToString()).ToList(),
                    _ => new[] { PrimaryKey }
                };
            }
        }

        /// <summary>The row of the keyboard diagram that holds <paramref name="key"/>, or 0 for a key the diagram does not have.</summary>
        public static int RowOf(string key)
        {
            for (int row = 0; row < KeyRows.Count; row++)
            {
                if (key.Length == 1 && KeyRows[row].Contains(key[0])) return row;
            }
            return 0;
        }

        public void SelectKey(string key)
        {
            key = key.ToLowerInvariant();
            if (key.Length == 1 && KeyRows.Any(row => row.Contains(key[0]))) PrimaryKey = key;
        }

        public void SetScope(KeyScope scope) => Scope = scope;

        /// <summary>The colour of <paramref name="map"/> for the chosen key: its own entry, else what the game falls back to.</summary>
        public Colour4 KeyColour(KeyMap map)
        {
            var c = skin.Colors;
            string key = PrimaryKey;
            var own = Lookup(MapOf(map), key);
            if (own != null) return Colour4.FromObject(own, FallbackKey);
            // A ring the skin does not colour takes Rhythm Typer's default ring colour, not the skin's accent.
            var approach = Colour4.FromObject(c.ApproachCircle ?? c.ApproachCircleColor, CustomSkinDefaults.Approach);
            return map switch
            {
                KeyMap.Key => FallbackKey,
                KeyMap.Pressed => Colour4.FromObject(c.KeyPressedColor, FallbackPressed),
                KeyMap.Border => Colour4.FromObject(c.Border, FallbackBorder),
                KeyMap.Label => Colour4.FromObject(c.Label, Colour4.White),
                KeyMap.Approach => approach,
                KeyMap.HoldNote => NoteColours.SkinHold(c, key, active: false) ?? approach,
                _ => NoteColours.SkinHold(c, key, active: true) ?? approach
            };
        }

        /// <summary>Gives every selected key <paramref name="rgb"/> in <paramref name="map"/>, each keeping the opacity its entry had.</summary>
        public void SetKeyColour(KeyMap map, Colour4 rgb) => Edit(() =>
        {
            var copy = new Dictionary<string, object>(MapOf(map), StringComparer.OrdinalIgnoreCase);
            foreach (string key in SelectedKeys)
            {
                float alpha = copy.TryGetValue(key, out var existing) ? Colour4.FromObject(existing, rgb).A : 1f;
                copy[key] = LegacyColour(new Colour4(rgb.R, rgb.G, rgb.B, alpha));
            }
            Replace(map, copy);
        }, $"key-colour:{map}:{Scope}:{PrimaryKey}");

        /// <summary>Whether <paramref name="key"/> has an entry of its own in any per-key map.</summary>
        public bool HasOwnColour(string key)
        {
            var c = skin.Colors;
            return c.KeyColors.ContainsKey(key) || c.KeyPressedColors.ContainsKey(key) || c.KeyBorderColors.ContainsKey(key)
                   || c.KeyLabelColors.ContainsKey(key) || c.KeyApproachCircles.ContainsKey(key)
                   || c.KeyHoldNotes.ContainsKey(key) || c.KeyHoldNotesActive.ContainsKey(key);
        }

        private Dictionary<string, object> MapOf(KeyMap map)
        {
            var c = skin.Colors;
            return map switch
            {
                KeyMap.Key => c.KeyColors,
                KeyMap.Pressed => c.KeyPressedColors,
                KeyMap.Border => c.KeyBorderColors,
                KeyMap.Label => c.KeyLabelColors,
                KeyMap.Approach => c.KeyApproachCircles,
                KeyMap.HoldNote => c.KeyHoldNotes,
                _ => c.KeyHoldNotesActive
            };
        }

        private void Replace(KeyMap map, Dictionary<string, object> value)
        {
            var c = skin.Colors;
            switch (map)
            {
                case KeyMap.Key: c.KeyColors = value; break;
                case KeyMap.Pressed: c.KeyPressedColors = value; break;
                case KeyMap.Border: c.KeyBorderColors = value; break;
                case KeyMap.Label: c.KeyLabelColors = value; break;
                case KeyMap.Approach: c.KeyApproachCircles = value; break;
                case KeyMap.HoldNote: c.KeyHoldNotes = value; break;
                default: c.KeyHoldNotesActive = value; break;
            }
        }

        private static object? Lookup(Dictionary<string, object> map, string key) => map.TryGetValue(key, out var value) ? value : null;

        // ---------------------------------------------------------------- files

        /// <summary>The file the skin gives <paramref name="name"/>, or null for the game's default.</summary>
        public string? FileOf(SkinFileKind kind, string name)
        {
            switch (kind)
            {
                case SkinFileKind.Sound:
                    return skin.Sounds.GetValueOrDefault(name);
                case SkinFileKind.Hitsound:
                    return skin.Hitsounds.GetValueOrDefault(name);
                default:
                    if (!skin.Judgments.TryGetValue(name, out var entry)) return null;
                    return entry is JObject obj ? obj.Value<string>("image") : entry?.ToString();
            }
        }

        /// <summary>The scale a judgement image is drawn at (1 unless the skin gives one).</summary>
        public float JudgementScale(string name) =>
            skin.Judgments.TryGetValue(name, out var entry) && entry is JObject obj && obj.Value<float?>("scale") is { } scale ? scale : 1f;

        /// <summary>
        /// Copies <paramref name="sourcePath"/> into the skin's folder and makes it the file of <paramref name="name"/>. Returns false,
        /// after logging <c>ERR_SKIN_FILE_COPY_FAILED</c>, when the file cannot be copied (the skin is then unchanged), and
        /// for a session that has no folder.
        /// </summary>
        public bool ChooseFile(SkinFileKind kind, string name, string sourcePath)
        {
            if (folder == null) return false;
            string? stored = CopyIntoFolder(sourcePath);
            if (stored == null) return false;
            Edit(() => SetFile(kind, name, stored));
            return true;
        }

        /// <summary>Removes the entry of <paramref name="name"/>, so the game's default applies; the copied file stays in the folder.</summary>
        public void ClearFile(SkinFileKind kind, string name) => Edit(() => SetFile(kind, name, null));

        public void SetJudgementScale(string name, float scale) => Edit(() =>
        {
            if (!skin.Judgments.TryGetValue(name, out var entry)) return;
            string? image = entry is JObject obj ? obj.Value<string>("image") : entry?.ToString();
            if (image == null) return;
            SetFile(SkinFileKind.Judgement, name, image, (float)Math.Round(Math.Clamp(scale, MinJudgementScale, MaxJudgementScale), 1));
        }, $"judgement-scale:{name}");

        private void SetFile(SkinFileKind kind, string name, string? file, float? scale = null)
        {
            switch (kind)
            {
                case SkinFileKind.Sound:
                    skin.Sounds = WithEntry(skin.Sounds, name, file);
                    break;
                case SkinFileKind.Hitsound:
                    skin.Hitsounds = WithEntry(skin.Hitsounds, name, file);
                    break;
                default:
                    var copy = new Dictionary<string, object>(skin.Judgments);
                    if (file == null)
                    {
                        copy.Remove(name);
                    }
                    else
                    {
                        float kept = scale ?? JudgementScale(name);
                        copy[name] = Math.Abs(kept - 1f) < 0.001f ? file : new JObject { ["image"] = file, ["scale"] = Math.Round(kept, 1) };
                    }
                    skin.Judgments = copy;
                    break;
            }
        }

        private static Dictionary<string, string> WithEntry(Dictionary<string, string> table, string name, string? file)
        {
            var copy = new Dictionary<string, string>(table);
            if (file == null) copy.Remove(name);
            else copy[name] = file;
            return copy;
        }

        // Skin.json itself and a file already in the folder under another content must not be overwritten by a chosen file.
        private string? CopyIntoFolder(string sourcePath)
        {
            try
            {
                Directory.CreateDirectory(folder!);
                string source = Path.GetFullPath(sourcePath);
                string name = Path.GetFileName(source);
                string target = Path.Combine(folder!, name);
                if (string.Equals(Path.GetFullPath(target), source, StringComparison.Ordinal)) return name;

                if (File.Exists(target) && (string.Equals(name, SkinFile.FileName, StringComparison.OrdinalIgnoreCase) || !SameContent(source, target)))
                {
                    string stem = Path.GetFileNameWithoutExtension(name), extension = Path.GetExtension(name);
                    for (int n = 2; ; n++)
                    {
                        name = $"{stem} ({n}){extension}";
                        target = Path.Combine(folder!, name);
                        if (!File.Exists(target) || SameContent(source, target)) break;
                    }
                }
                if (!File.Exists(target)) File.Copy(source, target);
                return name;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                report($"[ERROR] ERR_SKIN_FILE_COPY_FAILED: {sourcePath}: {ex.Message}");
                return null;
            }
        }

        private static bool SameContent(string a, string b)
        {
            var infoA = new FileInfo(a);
            var infoB = new FileInfo(b);
            return infoA.Length == infoB.Length && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
        }

        // ---------------------------------------------------------------- vsrg skinning

        /// <summary>Keymode label currently previewed and edited on the VSRG lane colors page.</summary>
        public string VsrgKeymode { get; private set; } = "4K";

        /// <summary>Zero-based logical column selected on the VSRG lane colors diagram.</summary>
        public int VsrgSelectedColumn { get; private set; }

        /// <summary>Parsed keymode for <see cref="VsrgKeymode"/>.</summary>
        public KeymodeKey VsrgActiveKeymodeKey => VsrgSkinData.ParseKeymodeLabel(VsrgKeymode);

        public void SelectVsrgKeymode(string label)
        {
            if (string.IsNullOrWhiteSpace(label)) return;
            var parsed = VsrgSkinData.ParseKeymodeLabel(label);
            VsrgKeymode = parsed.Label;
            VsrgSelectedColumn = Math.Clamp(VsrgSelectedColumn, 0, parsed.KeyCount - 1);
        }

        public void SelectVsrgColumn(int logicalColumn)
        {
            int count = VsrgActiveKeymodeKey.KeyCount;
            VsrgSelectedColumn = Math.Clamp(logicalColumn, 0, count - 1);
        }

        /// <summary>Mania's note coloring in effect: the skin's choice when it sets one, else the player's setting.</summary>
        public ManiaNoteColouringOptions ManiaColouring =>
            ManiaNoteColouringOptions.Resolve(skin, player?.ManiaNoteColours.Value ?? ManiaNoteColouring.ByLane);

        public bool ManiaColoursByBeat => skin.SnapColoringEnabled ?? player?.ManiaNoteColours.Value == ManiaNoteColouring.ByBeat;

        /// <summary>The colors Mania draws by beat, one for each divisor ("1", "2", ...), as hex text.</summary>
        public IReadOnlyList<(string Divisor, string Hex)> ManiaBeatColours()
        {
            var palette = ManiaColouring.Palette;
            return DefaultColours.Beats
                .Select(beat => (beat.Division, HexColour.FormatLower(palette.ColourFor(int.Parse(beat.Division, CultureInfo.InvariantCulture)))))
                .ToList();
        }

        /// <summary>The coloring the skin chooses for itself, or null when it follows the player's setting.</summary>
        public ManiaNoteColouring? ManiaOwnColouring => skin.SnapColoringEnabled switch
        {
            true => ManiaNoteColouring.ByBeat,
            false => ManiaNoteColouring.ByLane,
            null => null,
        };

        /// <summary>
        /// Sets the skin's own coloring, or with null takes the skin's choice and its colors away, so that the player's
        /// setting applies. They are the skin's one snap override, so in a skin used by both modes this also clears
        /// RhythmTyper's snap choice and colors.
        /// </summary>
        public void SetManiaNoteColouring(ManiaNoteColouring? choice) => Edit(() =>
        {
            if (choice == null)
            {
                skin.SnapColoringEnabled = null;
                skin.SnapColors = null;
                skin.SnapColorsUnnamed = Array.Empty<string>();
                return;
            }
            OwnManiaColouring();
            skin.SnapColoringEnabled = choice == ManiaNoteColouring.ByBeat;
        });

        /// <summary>Sets the color Mania draws for beat division <paramref name="divisor"/> ("1", "2", ...).</summary>
        public void SetManiaBeatColour(string divisor, Colour4 rgb) => Edit(() =>
        {
            OwnManiaColouring();
            ReplaceSnapEntry(divisor, HexColour.FormatLower(rgb));
        }, $"mania-beat-colour:{divisor}");

        // The skin's choice and colors are the snap fields RhythmTyper reads too, which apply only together: the first edit
        // of one writes Mania's colors in effect, and leaves RhythmTyper's mode and hold rule as they apply now.
        private void OwnManiaColouring()
        {
            if (skin.SnapColoringEnabled != null) return;
            var table = new Dictionary<string, object>();
            foreach (var (divisor, hex) in ManiaBeatColours()) table[divisor] = hex;
            table["relativeSnapMode"] = SnapMode;
            table["holdNoteSnapColoringEnabled"] = HoldSnapColouring;
            bool byBeat = ManiaColoursByBeat;
            skin.SnapColors = table;
            skin.SnapColorsUnnamed = Array.Empty<string>();
            skin.SnapColoringEnabled = byBeat;
        }

        private VsrgSkinData EnsureVsrg() => skin.Vsrg ??= VsrgSkinData.CreateDefault();
        private VsrgSkinData ReadVsrg() => skin.Vsrg ?? VsrgSkinData.CreateDefault();

        public string VsrgScrollDirection => ReadVsrg().SafeScrollDirection;
        public float VsrgReceptorPosition => ReadVsrg().SafeReceptorPosition;
        public float VsrgColumnWidth => ReadVsrg().ColumnWidthFor(VsrgActiveKeymodeKey);
        public float VsrgColumnSpacing => ReadVsrg().SafeColumnSpacing;
        public float VsrgScratchWidthMultiplier => ReadVsrg().SafeScratchWidthMultiplier;
        public Colour4 VsrgLaneBackground => ReadVsrg().ResolveLaneBackground();
        public Colour4 VsrgLaneDividerColor => ReadVsrg().ResolveLaneDividerColor();
        public float VsrgLaneDividerWidth => ReadVsrg().SafeLaneDividerWidth;
        public string VsrgNoteShape => ReadVsrg().SafeNoteShape;
        public float VsrgNoteHeight => ReadVsrg().NoteHeightFor(VsrgActiveKeymodeKey);
        public Colour4 VsrgReceptorColor => ReadVsrg().ResolveReceptorColor();
        public Colour4 VsrgReceptorPressedColor => ReadVsrg().ResolveReceptorPressedColor();
        public Colour4 VsrgMineColor => ReadVsrg().ResolveMineColor();
        public Colour4 VsrgScratchColor => ReadVsrg().ResolveScratchColor();
        public bool VsrgHitLightingEnabled => ReadVsrg().HitLightingEnabled;
        public float VsrgHitLightingIntensity => ReadVsrg().SafeHitLightingIntensity;

        public Colour4 VsrgHoldBodyColor => ReadVsrg().ResolveHoldBodyColor() ?? VsrgSelectedColumnColor;
        public Colour4 VsrgHoldTailColor => ReadVsrg().ResolveHoldTailColor() ?? VsrgHoldBodyColor;
        public bool HasCustomVsrgHoldBodyColor => skin.Vsrg?.ResolveHoldBodyColor() != null;
        public bool HasCustomVsrgHoldTailColor => skin.Vsrg?.ResolveHoldTailColor() != null;

        public Colour4 VsrgSelectedColumnColor => VsrgColumnColor(VsrgKeymode, VsrgSelectedColumn);

        public Colour4 VsrgColumnColor(string keymodeLabel, int logicalColumn)
        {
            var km = VsrgSkinData.ParseKeymodeLabel(keymodeLabel);
            return ReadVsrg().ResolveColumnColor(km, Math.Clamp(logicalColumn, 0, km.KeyCount - 1));
        }

        public void SetVsrgScrollDirection(string direction) => Edit(() =>
        {
            var v = EnsureVsrg();
            string next = string.Equals(direction, "up", StringComparison.OrdinalIgnoreCase) ? "up" : OrtsDefaults.VsrgScrollDirection;
            if (!string.Equals(v.SafeScrollDirection, next, StringComparison.Ordinal))
            {
                v.ScrollDirection = next;
                v.ReceptorPosition = (float)Math.Round(Math.Clamp(1f - v.SafeReceptorPosition, VsrgSkinData.MinReceptorPosition, VsrgSkinData.MaxReceptorPosition), 2);
            }
        });

        public void SetVsrgReceptorPosition(float fraction) => Edit(() =>
            EnsureVsrg().ReceptorPosition = (float)Math.Round(Math.Clamp(fraction, VsrgSkinData.MinReceptorPosition, VsrgSkinData.MaxReceptorPosition), 2), "vsrg:receptor-position");

        public void SetVsrgColumnWidth(float width) => Edit(() =>
            EnsureVsrg().ColumnWidth = (float)Math.Round(Math.Clamp(width, VsrgSkinData.MinColumnWidth, VsrgSkinData.MaxColumnWidth)), "vsrg:column-width");

        public void SetVsrgColumnSpacing(float spacing) => Edit(() =>
            EnsureVsrg().ColumnSpacing = (float)Math.Round(Math.Clamp(spacing, VsrgSkinData.MinColumnSpacing, VsrgSkinData.MaxColumnSpacing)), "vsrg:column-spacing");

        public void SetVsrgScratchWidthMultiplier(float multiplier) => Edit(() =>
            EnsureVsrg().ScratchWidthMultiplier = (float)Math.Round(Math.Clamp(multiplier, VsrgSkinData.MinScratchWidthMultiplier, VsrgSkinData.MaxScratchWidthMultiplier), 2), "vsrg:scratch-width");

        public void SetVsrgLaneBackground(Colour4 rgb) => Edit(() =>
        {
            var v = EnsureVsrg();
            var cur = v.ResolveLaneBackground();
            v.LaneBackground = VsrgSkinData.FormatHex(new Colour4(rgb.R, rgb.G, rgb.B, cur.A));
        }, "vsrg:lane-bg");

        public void SetVsrgLaneBackgroundOpacity(float opacity) => Edit(() =>
        {
            var v = EnsureVsrg();
            var cur = v.ResolveLaneBackground();
            v.LaneBackground = VsrgSkinData.FormatHex(new Colour4(cur.R, cur.G, cur.B, (float)Math.Round(Math.Clamp(opacity, 0f, 1f), 2)));
        }, "vsrg:lane-bg-opacity");

        public void SetVsrgLaneDividerColor(Colour4 rgb) => Edit(() =>
        {
            var v = EnsureVsrg();
            var cur = v.ResolveLaneDividerColor();
            v.LaneDividerColor = VsrgSkinData.FormatHex(new Colour4(rgb.R, rgb.G, rgb.B, cur.A));
        }, "vsrg:lane-divider");

        public void SetVsrgLaneDividerWidth(float width) => Edit(() =>
            EnsureVsrg().LaneDividerWidth = (float)Math.Round(Math.Clamp(width, VsrgSkinData.MinLaneDividerWidth, VsrgSkinData.MaxLaneDividerWidth)), "vsrg:lane-divider-width");

        public void SetVsrgNoteShape(string shape) => Edit(() =>
            EnsureVsrg().NoteShape = OrtsDefaults.ValidVsrgNoteShapes.Contains(shape) ? shape : OrtsDefaults.VsrgNoteShape);

        public void SetVsrgNoteHeight(float height) => Edit(() =>
            EnsureVsrg().NoteHeight = (float)Math.Round(Math.Clamp(height, VsrgSkinData.MinNoteHeight, VsrgSkinData.MaxNoteHeight)), "vsrg:note-height");

        public void SetVsrgReceptorColor(Colour4 rgb) => Edit(() =>
        {
            var v = EnsureVsrg();
            var cur = v.ResolveReceptorColor();
            v.ReceptorColor = VsrgSkinData.FormatHex(new Colour4(rgb.R, rgb.G, rgb.B, cur.A));
        }, "vsrg:receptor-color");

        public void SetVsrgReceptorPressedColor(Colour4 rgb) => Edit(() =>
            EnsureVsrg().ReceptorPressedColor = VsrgSkinData.FormatHex(new Colour4(rgb.R, rgb.G, rgb.B, 1f)), "vsrg:receptor-pressed");

        public void SetVsrgHoldBodyColor(Colour4? rgb) => Edit(() =>
            EnsureVsrg().HoldBodyColor = rgb is { } c ? VsrgSkinData.FormatHex(new Colour4(c.R, c.G, c.B, 1f)) : null, "vsrg:hold-body");

        public void SetVsrgHoldTailColor(Colour4? rgb) => Edit(() =>
            EnsureVsrg().HoldTailColor = rgb is { } c ? VsrgSkinData.FormatHex(new Colour4(c.R, c.G, c.B, 1f)) : null, "vsrg:hold-tail");

        public void SetVsrgMineColor(Colour4 rgb) => Edit(() =>
            EnsureVsrg().MineColor = VsrgSkinData.FormatHex(new Colour4(rgb.R, rgb.G, rgb.B, 1f)), "vsrg:mine-color");

        public void SetVsrgHitLightingEnabled(bool enabled) => Edit(() => EnsureVsrg().HitLightingEnabled = enabled);

        public void SetVsrgHitLightingIntensity(float intensity) => Edit(() =>
            EnsureVsrg().HitLightingIntensity = (float)Math.Round(Math.Clamp(intensity, VsrgSkinData.MinHitLightingIntensity, VsrgSkinData.MaxHitLightingIntensity), 2), "vsrg:hit-lighting");

        public void SetVsrgScratchColor(Colour4 rgb) => Edit(() =>
        {
            var v = EnsureVsrg();
            string hex = VsrgSkinData.FormatHex(new Colour4(rgb.R, rgb.G, rgb.B, 1f));
            v.ScratchColor = hex;
            var updated = new Dictionary<string, List<string>>(v.ColumnColors, StringComparer.Ordinal);
            foreach (var (label, colors) in v.ColumnColors)
            {
                var km = VsrgSkinData.ParseKeymodeLabel(label);
                if (!km.HasScratch || colors == null || colors.Count < km.KeyCount) continue;
                var copy = new List<string>(colors);
                for (int c = 0; c < km.KeyCount; c++)
                {
                    if (km.RoleOf(c) == LaneRole.Scratch) copy[c] = hex;
                }
                updated[label] = copy;
            }
            v.ColumnColors = updated;
        }, "vsrg:scratch-color");

        public void SetVsrgSelectedColumnColor(Colour4 rgb) => SetVsrgColumnColor(VsrgKeymode, VsrgSelectedColumn, rgb);

        public void SetVsrgColumnColor(string keymodeLabel, int logicalColumn, Colour4 rgb) => Edit(() =>
        {
            var v = EnsureVsrg();
            var km = VsrgSkinData.ParseKeymodeLabel(keymodeLabel);
            int col = Math.Clamp(logicalColumn, 0, km.KeyCount - 1);
            string hex = VsrgSkinData.FormatHex(new Colour4(rgb.R, rgb.G, rgb.B, 1f));

            var copyMap = new Dictionary<string, List<string>>(v.ColumnColors, StringComparer.Ordinal);
            var palette = copyMap.TryGetValue(km.Label, out var existing) && existing is { Count: > 0 }
                ? new List<string>(existing)
                : VsrgSkinData.DefaultPaletteForKeymode(km);
            while (palette.Count < km.KeyCount)
                palette.Add(v.ResolveColumnHex(km, palette.Count));
            palette[col] = hex;
            copyMap[km.Label] = palette;
            v.ColumnColors = copyMap;

            if (km.RoleOf(col) == LaneRole.Scratch)
                v.ScratchColor = hex;
        }, $"vsrg:col:{keymodeLabel}:{logicalColumn}");

        /// <summary>The set of 9K lane colors the skin draws, or null when its colors are its own.</summary>
        public NineKeyColourSet? VsrgNineKeyColours
        {
            get
            {
                var vsrg = ReadVsrg();
                var nine = VsrgSkinData.ParseKeymodeLabel("9K");
                foreach (var set in Enum.GetValues<NineKeyColourSet>())
                {
                    var colours = NineKeyHexes(set);
                    if (Enumerable.Range(0, nine.KeyCount).All(lane =>
                            string.Equals(vsrg.ResolveColumnHex(nine, lane), colours[lane], StringComparison.OrdinalIgnoreCase)))
                        return set;
                }
                return null;
            }
        }

        public void SetVsrgNineKeyColours(NineKeyColourSet set) => Edit(() =>
        {
            var v = EnsureVsrg();
            v.ColumnColors = new Dictionary<string, List<string>>(v.ColumnColors, StringComparer.Ordinal)
            {
                [VsrgSkinData.ParseKeymodeLabel("9K").Label] = NineKeyHexes(set).ToList()
            };
        });

        private static IReadOnlyList<string> NineKeyHexes(NineKeyColourSet set) =>
            set == NineKeyColourSet.Pms ? VsrgSkinData.PmsLaneHexes : VsrgSkinData.AlternatingNineKeyHexes;

        public void ResetVsrgPalette() => Edit(() =>
        {
            var v = EnsureVsrg();
            var km = VsrgActiveKeymodeKey;
            var copyMap = new Dictionary<string, List<string>>(v.ColumnColors, StringComparer.Ordinal)
            {
                [km.Label] = VsrgSkinData.DefaultPaletteForKeymode(km)
            };
            v.ColumnColors = copyMap;
            if (km.HasScratch)
                v.ScratchColor = DefaultColours.ScratchLane;
        });

        // ---------------------------------------------------------------- reset, export

        /// <summary>
        /// Restores Rhythm Typer's defaults for the key, label and game element fields of the skin's <see cref="Style"/>, and
        /// lets the player's own snap and simultaneous-note settings apply again. The style does not change: a skin that
        /// draws each key from its own entry loses its skin-wide border, label and note colours, not its custom key colours
        /// (which it does not use) or its per-key tables. The typing box goes back to following the UI theme. Per-key colours,
        /// judgements, sounds and hitsounds are kept.
        /// </summary>
        public void ResetToDefaults()
        {
            Edit(ResetColours);
            // The Label size row is the player's setting, so a reset shows the look's default size there too.
            if (player != null) player.KeyLabelSize.Value = LabelSize;
        }

        private void ResetColours()
        {
            var c = skin.Colors;
            if (Style == KeyStyle.Custom)
            {
                CustomSkinDefaults.Apply(c);
            }
            else
            {
                var defaults = new SkinColors();
                c.Border = null;
                c.Label = null;
                c.KeyPressedColor = null;
                c.ApproachCircle = null;
                c.ApproachCircleColor = null;
                c.HoldNote = null;
                c.HoldNoteColor = null;
                c.HoldNoteBorderColor = null;
                c.HoldNoteActive = null;
                c.HoldNoteActiveColor = null;
                c.KeyBorderThickness = defaults.KeyBorderThickness;
                c.KeyLabelEnabled = defaults.KeyLabelEnabled;
                c.ApproachCircleThickness = defaults.ApproachCircleThickness;
                c.HoldNoteThickness = null;
                c.HoldNoteOpacity = defaults.HoldNoteOpacity;
                // Rhythm Typer's per-key default, so both games draw the same size after a reset.
                c.LabelSize = NoteColours.LegacyLabelSize;
            }
            c.SimultaneousNotesEnabled = null;
            c.IgnoreSimultaneousForHoldNotes = null;
            c.SimultaneousNoteColor = null;
            c.SimultaneousNoteGlowColor = null;
            c.ClearTypingLook();
            skin.SnapColoringEnabled = null;
            skin.SnapColors = null;
            if (skin.Vsrg != null)
                skin.Vsrg = VsrgSkinData.CreateDefault();
        }

        /// <summary>
        /// Writes the skin as an <c>.orts</c> package in <paramref name="exportsDirectory"/>: version <c>[1, 0]</c> with
        /// no <c>vsrg</c> block for pure Typing skins, or <c>[1, 1]</c> with the <c>vsrg</c> block when VSRG styling is present
        /// (<c>[1, 3]</c> when a size goes by the keymode).
        /// Bundles referenced files from the skin's folder when available.
        /// </summary>
        public SkinExportResult ExportOrts(string exportsDirectory)
        {
            if (string.IsNullOrWhiteSpace(exportsDirectory)) return new SkinExportResult(null, "exports directory is empty");
            FlushPending();
            OrtsSkin orts;
            lock (sync)
            {
                orts = OrtsPackage.FromSkinData(skin);
            }

            if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
            {
                string root = Path.GetFullPath(folder);
                string rootPrefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
                IEnumerable<string> assetPaths;
                lock (sync)
                {
                    assetPaths = CollectOrtsAssetFiles(skin);
                }
                foreach (string relative in assetPaths)
                {
                    string full = Path.GetFullPath(Path.Combine(root, relative));
                    if (!full.StartsWith(rootPrefix, StringComparison.Ordinal) || !File.Exists(full)) continue;
                    string entryName = Path.GetRelativePath(root, full).Replace('\\', '/');
                    if (string.Equals(entryName, OrtsPackage.SkinEntryName, StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        orts.ExtraEntries[entryName] = File.ReadAllBytes(full);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        report($"[WARN] ERR_SKIN_EXPORT_FILE_MISSING: {relative}: {ex.Message}");
                    }
                }
            }

            string targetPath = Path.Combine(exportsDirectory, SkinFile.OrtsArchiveName(skin.Name));
            try
            {
                Directory.CreateDirectory(exportsDirectory);
                OrtsPackage.Write(orts, targetPath);
                return new SkinExportResult(targetPath, null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                report($"[ERROR] ERR_SKIN_EXPORT_FAILED: {targetPath}: {ex.Message}");
                return new SkinExportResult(null, ex.Message);
            }
        }

        private static List<string> CollectOrtsAssetFiles(SkinData data)
        {
            var files = new HashSet<string>(SkinFile.ReferencedFiles(data), StringComparer.Ordinal);
            if (data.Vsrg is { } v)
            {
                VsrgSkinImage?[] refs =
                {
                    v.NoteImage, v.HoldBodyImage, v.HoldTailImage,
                    v.MineImage, v.ReceptorImage, v.ReceptorPressedImage
                };
                foreach (var img in refs)
                {
                    if (img is { Hidden: false } && !string.IsNullOrWhiteSpace(img.File))
                        files.Add(img.File);
                }
            }
            return files.ToList();
        }

        /// <summary>
        /// Writes the skin as an .rts archive in <paramref name="exportsDirectory"/>: skin.json at the root, readable by Rhythm
        /// Typer, and every file the skin refers to. Pending edits are written to the skin's folder first.
        /// </summary>
        public SkinExportResult Export(string exportsDirectory)
        {
            if (folder == null) return new SkinExportResult(null, "the skin has no folder");
            FlushPending();
            JObject current;
            lock (sync)
            {
                EnsureDocument();
                current = Render(document!, minimal: false);
            }
            // Every key, the number row and space bar with them: the game draws a key without an entry in a colour of its own.
            var export = SkinFile.ExportDocument(current, skin, Enumerable.Range(0, FormatKeys.KeyCount).Select(FormatKeys.ToRtmKey));
            return SkinFile.WriteArchive(folder, skin, export, exportsDirectory);
        }

        // ---------------------------------------------------------------- undo, redo, backups

        public bool CanUndo
        {
            get
            {
                lock (sync) return undoSteps.Count > 0;
            }
        }

        public bool CanRedo
        {
            get
            {
                lock (sync) return redoSteps.Count > 0;
            }
        }

        /// <summary>
        /// Starts an edit group: until the matching <see cref="EndGroup"/>, every edit, of any field and at any pace, belongs
        /// to one undo step, made by the group's first change. Nested calls join the outermost group.
        /// </summary>
        public void BeginGroup()
        {
            lock (sync) groupDepth++;
        }

        /// <summary>
        /// Ends the group <see cref="BeginGroup"/> opened. Returns the token of the group's undo step, or null when the group
        /// is still open (an inner call of nested groups), was already ended (by <see cref="Undo"/>, <see cref="Redo"/>,
        /// <see cref="Restore"/> or <see cref="Flush"/>), made no change, or ended with the skin as it began, which leaves
        /// no step.
        /// </summary>
        public UndoGroupToken? EndGroup()
        {
            lock (sync)
            {
                if (groupDepth > 1)
                {
                    groupDepth--;
                    return null;
                }
                return FinishGroup();
            }
        }

        /// <summary>
        /// Whether the top of the undo stack is still the step <paramref name="token"/> names, so that <see cref="Undo"/> would
        /// take back exactly that group. False after a later edit, after the step was undone, and after it fell off the end
        /// of the <see cref="MaxUndoSteps"/> steps kept.
        /// </summary>
        public bool IsTopUndoStep(UndoGroupToken token)
        {
            lock (sync) return undoSteps.Count > 0 && undoSteps[^1].Id == token.StepId;
        }

        // Closes the open group whatever its depth, for the calls that must see the skin and its undo stack settled. A group
        // that ended where it began leaves the history as it was before the group: its step is dropped, the redo steps it
        // cleared and the oldest step it pushed out come back, and the text is put back as it was. A picker session reverted
        // with Esc is then a no-op for the user.
        private UndoGroupToken? FinishGroup()
        {
            if (groupDepth == 0) return null;
            long stepId = groupStepId;
            var clearedRedo = groupClearedRedo;
            var evicted = groupEvicted;
            groupDepth = 0;
            groupStepId = 0;
            groupClearedRedo = null;
            groupEvicted = null;
            // An empty group changed nothing, so a coalescing run before it goes on.
            if (stepId == 0) return null;
            // The next edit must start a step of its own, not merge into the group's.
            lastKey = null;

            var step = undoSteps[^1];
            if (JToken.DeepEquals(ParseOrNull(step.Text), document))
            {
                documentText = step.Text;
                document = JObject.Parse(step.Text);
                undoSteps.RemoveAt(undoSteps.Count - 1);
                if (evicted is { } oldest) undoSteps.Insert(0, oldest);
                if (clearedRedo != null) redoSteps.AddRange(clearedRedo);
                ScheduleSave();
                return null;
            }
            return new UndoGroupToken(stepId);
        }

        /// <summary>Takes back the last change, restoring the skin and its skin.json exactly as they were. Returns false when there is nothing to undo.</summary>
        public bool Undo() => Step(undoSteps, redoSteps);

        /// <summary>Applies the change <see cref="Undo"/> took back. Returns false when there is nothing to redo.</summary>
        public bool Redo() => Step(redoSteps, undoSteps);

        private bool Step(List<UndoStep> from, List<UndoStep> to)
        {
            float labelSizeBefore;
            lock (sync)
            {
                FinishGroup();
                if (from.Count == 0) return false;
                EnsureDocument();
                labelSizeBefore = LabelSize;
                string current = documentText!;
                var step = from[^1];
                if (!ApplyText(step.Text)) return false;
                from.RemoveAt(from.Count - 1);
                to.Add(new UndoStep(current, step.Id));
            }
            FollowLabelSize(labelSizeBefore);
            Changed?.Invoke();
            ScheduleSave();
            return true;
        }

        // Keys are drawn at the player's label size setting, so a change to the size the skin's look reads (undo, redo, a restored
        // backup, a reset) moves the setting with it; otherwise the change would not show and an export would carry another size.
        // The bindable is written outside the lock so its handlers never run under it.
        private void FollowLabelSize(float before)
        {
            float after;
            lock (sync) after = LabelSize;
            if (player != null && after != before) player.KeyLabelSize.Value = after;
        }

        /// <summary>The copies of skin.json kept for this skin, newest first; empty for a session with no folder.</summary>
        public IReadOnlyList<SkinBackup> Backups() => folder == null ? Array.Empty<SkinBackup>() : SkinBackups.List(folder);

        /// <summary>
        /// Makes the skin the one in <paramref name="backup"/>, as one undo step. Returns false, after logging
        /// <c>ERR_SKIN_RESTORE_FAILED</c>, when the copy cannot be read or is not a skin; the skin is then unchanged.
        /// </summary>
        public bool Restore(SkinBackup backup)
        {
            // Settled before the file is read: a copy that cannot be read ends the call, and the group must be closed by then.
            lock (sync) FinishGroup();

            string text;
            try
            {
                text = File.ReadAllText(backup.Path, Utf8);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                report($"[ERROR] ERR_SKIN_RESTORE_FAILED: {backup.Path}: {ex.Message}");
                return false;
            }

            float labelSizeBefore;
            lock (sync)
            {
                EnsureDocument();
                labelSizeBefore = LabelSize;
                string current = documentText!;
                if (JToken.DeepEquals(document, ParseOrNull(text))) return true;
                BackupOnce();
                if (!ApplyText(text)) return false;
                PushUndo(current);
            }
            FollowLabelSize(labelSizeBefore);
            Changed?.Invoke();
            ScheduleSave();
            return true;
        }

        private static JObject? ParseOrNull(string text)
        {
            try
            {
                return JObject.Parse(text);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        // Makes the skin in memory match skin.json text. Only the fields the editor owns are replaced: the keyboard and visual
        // settings follow the player's settings and stay as they are.
        private bool ApplyText(string text)
        {
            JObject parsed;
            SkinData? data;
            try
            {
                parsed = JObject.Parse(text);
                data = JsonConvert.DeserializeObject<SkinData>(text);
            }
            catch (JsonException ex)
            {
                report($"[ERROR] ERR_SKIN_RESTORE_FAILED: skin.json text is not a skin: {ex.Message}");
                return false;
            }
            if (data == null)
            {
                report("[ERROR] ERR_SKIN_RESTORE_FAILED: skin.json text is empty");
                return false;
            }

            skin.Colors = data.Colors;
            skin.Judgments = data.Judgments;
            skin.Sounds = data.Sounds;
            skin.Hitsounds = data.Hitsounds;
            skin.SnapColoringEnabled = data.SnapColoringEnabled;
            skin.SnapColors = data.SnapColors;
            skin.SnapColorsUnnamed = data.SnapColorsUnnamed;
            skin.Vsrg = data.Vsrg;

            document = parsed;
            documentText = text;
            keyColorStash = null;
            lastKey = null;
            return true;
        }

        private long PushUndo(string text)
        {
            long id = ++lastStepId;
            undoSteps.Add(new UndoStep(text, id));
            if (undoSteps.Count > MaxUndoSteps) undoSteps.RemoveAt(0);
            redoSteps.Clear();
            return id;
        }

        // The skin.json text before a change. The id follows the step between the undo and redo stacks, so a step that is
        // redone is the one an earlier token named.
        private readonly record struct UndoStep(string Text, long Id);

        // The first change of a session keeps the file as it was, once: a second copy would only crowd older ones out of the history.
        private void BackupOnce()
        {
            if (backedUp || folder == null) return;
            try
            {
                SkinBackups.Create(folder, DateTime.UtcNow);
                backedUp = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                report($"[ERROR] ERR_SKIN_BACKUP_FAILED: {SkinBackups.FolderOf(folder)}: {ex.Message}");
            }
        }

        // ---------------------------------------------------------------- editing and saving

        private static readonly System.Text.UTF8Encoding Utf8 = new(false);

        // The state before the session's first change: the file as it is, or what the skin in memory would write.
        private void EnsureDocument()
        {
            if (document != null) return;
            if (folder != null)
            {
                string path = Path.Combine(folder, SkinFile.FileName);
                try
                {
                    if (File.Exists(path))
                    {
                        string text = File.ReadAllText(path, Utf8);
                        document = JObject.Parse(text);
                        documentText = text;
                        return;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                {
                    unreadable = ex.Message;
                }
            }
            document = Render(new JObject { ["name"] = skin.Name }, minimal: true);
            documentText = document.ToString(Formatting.Indented);
        }

        // The document with every field the editor owns taken from the skin in memory.
        private JObject Render(JObject basis, bool minimal)
        {
            var rendered = (JObject)basis.DeepClone();
            SkinFile.Patch(rendered, skin, minimal);
            if (skin.Vsrg != null)
                rendered["vsrg"] = JObject.FromObject(skin.Vsrg);
            else
                rendered.Remove("vsrg");
            return rendered;
        }

        /// <summary>
        /// Applies <paramref name="change"/> to the skin as one undo step. An edit that leaves skin.json as it was is not a
        /// step. Edits with the same <paramref name="coalesceKey"/> within <see cref="CoalesceWindowMs"/> of each other are one
        /// step, and a run that ends where it began leaves no step. Inside a group (<see cref="BeginGroup"/>) the group's first
        /// change makes the step, whatever the keys and times of its edits.
        /// </summary>
        private void Edit(Action change, string? coalesceKey = null)
        {
            lock (sync)
            {
                EnsureDocument();
                change();
                var next = Render(document!, minimal: true);
                if (JToken.DeepEquals(document, next)) return;
                Commit(next, coalesceKey);
            }
            Changed?.Invoke();
            ScheduleSave();
        }

        private void Commit(JObject next, string? coalesceKey)
        {
            long now = Environment.TickCount64;
            bool grouped = groupDepth > 0;
            bool merge = grouped
                ? groupStepId != 0
                : coalesceKey != null && coalesceKey == lastKey && undoSteps.Count > 0 && now - lastEditTick < CoalesceWindowMs;
            if (!merge)
            {
                BackupOnce();
                if (grouped)
                {
                    groupClearedRedo = new List<UndoStep>(redoSteps);
                    groupEvicted = undoSteps.Count >= MaxUndoSteps ? undoSteps[0] : null;
                }
                long id = PushUndo(documentText!);
                if (grouped) groupStepId = id;
            }
            document = next;
            documentText = next.ToString(Formatting.Indented);
            // A group's edits never seed a later merge; FinishGroup also clears the key.
            lastKey = grouped ? null : coalesceKey;
            lastEditTick = now;

            // A group that comes back to its start is checked once, when it ends, so edits that pass through the start
            // do not split it into two steps.
            if (!grouped && merge && JToken.DeepEquals(ParseOrNull(undoSteps[^1].Text), document))
            {
                documentText = undoSteps[^1].Text;
                document = JObject.Parse(documentText);
                undoSteps.RemoveAt(undoSteps.Count - 1);
                lastKey = null;
            }
        }

        private void ScheduleSave()
        {
            if (folder == null) return;
            lock (sync)
            {
                if (disposed) return;
                savePending = true;
                // A timer that fires after an explicit flush (or after the folder is gone) finds nothing to write.
                // FlushPending, not Flush: the delay can pass in the middle of an open group, which the timer must not end.
                saveTimer ??= new Timer(_ => FlushPending(), null, Timeout.Infinite, Timeout.Infinite);
                saveTimer.Change(SaveDelayMs, Timeout.Infinite);
            }
        }

        /// <summary>Ends an open edit group, then writes skin.json now if an edit is waiting (called when the editor closes and on exit).</summary>
        public void Flush()
        {
            lock (sync) FinishGroup();
            FlushPending();
        }

        private void FlushPending()
        {
            if (folder == null) return;
            string? failure = null;
            lock (sync)
            {
                // Asked under the lock that writes, so a timer firing now cannot write an edit that HoldSave has just stopped.
                if (!savePending) return;
                savePending = false;
                if (documentText == null) return;
                try
                {
                    // A skin.json that could not be read stays as it is: writing over it would lose what the file held.
                    if (unreadable != null) throw new IOException($"skin.json could not be read, so it is left as it is ({unreadable})");
                    SkinFile.WriteText(folder, documentText);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The edit stays pending, so the next one, closing the editor or leaving the game writes it. Set under the lock:
                    // a session that closes meanwhile waits for it here and then sees the edit.
                    savePending = unreadable == null;
                    failure = ex.Message;
                }
            }
            if (failure != null) report($"[ERROR] ERR_SKIN_SAVE_FAILED: {Path.Combine(folder, SkinFile.FileName)}: {failure}");
        }

        /// <summary>
        /// Stops a save that is still waiting and returns whether there was one, because an import is about to replace the skin's
        /// files and the older edit must not land on top of them. <see cref="WriteHeldSave"/> puts it back.
        /// </summary>
        internal bool HoldSave()
        {
            lock (sync)
            {
                bool waiting = savePending;
                savePending = false;
                return waiting;
            }
        }

        /// <summary>Writes the edit <see cref="HoldSave"/> stopped.</summary>
        internal void WriteHeldSave()
        {
            lock (sync) savePending = true;
            FlushPending();
        }

        public void Dispose()
        {
            Flush();
            lock (sync)
            {
                disposed = true;
                saveTimer?.Dispose();
            }
        }
    }
}
