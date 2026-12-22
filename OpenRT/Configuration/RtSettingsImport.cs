using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenRT.Audio;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Mods;
using OpenRT.Input;
using OpenRT.Skinning;

namespace OpenRT.Configuration
{
    /// <summary>The text is not a Rhythm Typer settings export. <see cref="Code"/> is a stable <c>ERR_RT_IMPORT_*</c> code.</summary>
    public sealed class RtSettingsImportException : Exception
    {
        public string Code { get; }

        public RtSettingsImportException(string code, string message, Exception? inner = null)
            : base($"{code}: {message}", inner)
        {
            Code = code;
        }
    }

    /// <summary>
    /// Recreates a player's Rhythm Typer setup from the settings file the game exports (Settings, export). The work is in two
    /// steps so a screen can show the result before anything changes: <see cref="Parse"/> reads the file into a plan and a
    /// per-setting report without side effects, and <see cref="Apply"/> carries the plan out.
    /// <para>
    /// Validation follows the game's own import: a value outside its range or of the wrong type is dropped (reported as
    /// <see cref="ImportOutcome.Invalid"/>), never clamped; keys the game does not know are dropped. A key the export leaves out
    /// leaves the player's current setting alone. Values are converted so the result feels the same: seconds become whole
    /// milliseconds (halves round away from zero), volumes keep their loudness on OpenRT's decibel sliders, keyboard offsets
    /// become pixels.
    /// </para>
    /// </summary>
    public static class RtSettingsImport
    {
        /// <summary>The skin an export with the custom skin type becomes. Importing again replaces it.</summary>
        public const string CustomSkinName = "Imported custom skin";

        /// <summary>The skin an export with the game's default skin type becomes, drawn with the default skin's key colours.</summary>
        public const string DefaultSkinName = "Imported default skin";

        /// <summary>The distance between key centres on the 1920x1080 canvas at spacing 1, in pixels.</summary>
        public const double KeyPitchPixels = 145.0;

        /// <summary>
        /// The OpenRT slider percentage for a Rhythm Typer channel volume (a linear 0 to 100 amplitude percentage), so the
        /// channel's level in decibels is the same. 0 stays 0; a volume under about 1% would need a level below the slider's
        /// range and gives 0.
        /// </summary>
        public static double ChannelSliderFor(double rtPercent)
        {
            if (rtPercent <= 0.0) return 0.0;
            double slider = 100.0 * (1.0 + 20.0 * Math.Log10(rtPercent / 100.0) / AudioManager.SliderRangeDb);
            return Math.Max(0.0, slider);
        }

        /// <summary>
        /// The OpenRT master slider percentage for a Rhythm Typer master volume. It is the channel mapping plus the 6 dB
        /// OpenRT's mix headroom takes off, so the master's contribution matches. Above 100 it is capped at 100;
        /// <paramref name="shortfallDb"/> is then how much quieter OpenRT is than Rhythm Typer, otherwise 0.
        /// </summary>
        public static double MasterSliderFor(double rtPercent, out double shortfallDb)
        {
            shortfallDb = 0.0;
            if (rtPercent <= 0.0) return 0.0;
            double db = 20.0 * Math.Log10(rtPercent / 100.0) - AudioManager.HeadroomDb;
            double slider = 100.0 * (1.0 + db / AudioManager.SliderRangeDb);
            if (slider > 100.0)
            {
                shortfallDb = db;
                return 100.0;
            }
            return Math.Max(0.0, slider);
        }

        /// <summary>
        /// Reads an export into a plan. Nothing is changed. Entries are listed in the export's order.
        /// </summary>
        /// <exception cref="RtSettingsImportException">The text is not JSON (<c>ERR_RT_IMPORT_NOT_JSON</c>) or not a JSON object (<c>ERR_RT_IMPORT_NOT_AN_EXPORT</c>).</exception>
        public static RtSettingsImportPlan Parse(string json)
        {
            ArgumentNullException.ThrowIfNull(json);

            JToken token;
            try
            {
                // Dates stay text: the export's timestamp is not a setting and must not be reinterpreted.
                using var reader = new JsonTextReader(new StringReader(json))
                {
                    DateParseHandling = DateParseHandling.None,
                    FloatParseHandling = FloatParseHandling.Double,
                };
                token = JToken.ReadFrom(reader);
            }
            catch (JsonReaderException ex)
            {
                throw new RtSettingsImportException("ERR_RT_IMPORT_NOT_JSON", $"the file is not valid JSON ({ex.Message})", ex);
            }

            if (token is not JObject root)
                throw new RtSettingsImportException("ERR_RT_IMPORT_NOT_AN_EXPORT", "a settings export is a JSON object");

            return new Reader().Read(root);
        }

        /// <summary>
        /// Carries <paramref name="plan"/> out: sets the volumes, the keyboard, gameplay and note colouring settings, adds the
        /// export's custom layouts to the player's, sets the OD override's value and switch on <paramref name="mods"/>, and writes
        /// and selects the skin the export calls for. The settings are the live ones, so the game saves them as it saves any change;
        /// the OD override is a mod, which the game does not save.
        /// <para>
        /// <paramref name="skinsDirectory"/> is the folder <paramref name="skins"/> reads skins from. Choosing a skin resets the
        /// settings it carries (shape, key size, ...), so the skin is chosen before the other settings are assigned.
        /// </para>
        /// </summary>
        /// <returns>
        /// The plan's report, amended with what only the installation can tell: an <c>rts</c> skin that is not installed
        /// (<see cref="ImportOutcome.Missing"/>) and a skin folder that could not be written (<see cref="ImportOutcome.Failed"/>).
        /// </returns>
        public static ImportReport Apply(RtSettingsImportPlan plan, SkinManager skins, AudioManager audio, string skinsDirectory, ModManager mods)
        {
            ArgumentNullException.ThrowIfNull(plan);
            ArgumentNullException.ThrowIfNull(skins);
            ArgumentNullException.ThrowIfNull(audio);
            ArgumentNullException.ThrowIfNull(skinsDirectory);
            ArgumentNullException.ThrowIfNull(mods);

            var report = plan.Report;

            // The value goes first: it counts as chosen, so turning the mod on does not replace it with a chart's OD.
            if (plan.OdOverride is double od) mods.SetOd(od);
            if (plan.OdOverrideEnabled is bool odEnabled) mods.SetOdEnabled(odEnabled);

            if (plan.MasterVolume is double master) audio.MasterVolume.Value = master;
            if (plan.MusicVolume is double music) audio.MusicVolume.Value = music;
            if (plan.HitsoundVolume is double hitsounds) audio.HitsoundVolume.Value = hitsounds;
            if (plan.ButtonVolume is double buttons) audio.ButtonVolume.Value = buttons;

            if (plan.CustomLayouts.Count > 0)
            {
                // A new dictionary: the setting is not watched for edits in place.
                var layouts = new Dictionary<string, CustomKeyboardLayout>(skins.CustomLayouts.Value);
                foreach (var layout in plan.CustomLayouts) layouts[layout.Key] = layout.Value;
                skins.CustomLayouts.Value = layouts;
            }

            // Selecting a skin resets these to the skin's values; a setting the plan leaves null keeps the player's.
            var kept = (Size: skins.KeySize.Value, Spacing: skins.KeySpacing.Value, RowSpacing: skins.RowSpacing.Value,
                OffsetX: skins.OffsetX.Value, OffsetY: skins.OffsetY.Value, Split: skins.Split.Value, Layout: skins.Layout.Value,
                Shape: skins.ShapeType.Value, Particles: skins.ParticlesEnabled.Value, PressAnimation: skins.KeyPressAnimation.Value,
                PressGlow: skins.KeyPressGlowIntensity.Value, HitGlow: skins.HitGlowIntensity.Value);

            if (plan.NewSkin is { } created)
                report = ApplyNewSkin(created, skins, skinsDirectory, report);
            else if (plan.InstalledSkinName is { } installedName)
                report = ApplyInstalledSkin(installedName, skins, report);

            skins.KeySize.Value = plan.KeySize ?? kept.Size;
            skins.KeySpacing.Value = plan.KeySpacing ?? kept.Spacing;
            skins.RowSpacing.Value = plan.RowSpacing ?? kept.RowSpacing;
            skins.OffsetX.Value = plan.OffsetX ?? kept.OffsetX;
            skins.OffsetY.Value = plan.OffsetY ?? kept.OffsetY;
            skins.Split.Value = plan.Split ?? kept.Split;
            skins.Layout.Value = plan.Layout ?? kept.Layout;

            skins.ShapeType.Value = plan.ShapeType ?? kept.Shape;
            skins.ParticlesEnabled.Value = plan.ParticlesEnabled ?? kept.Particles;
            skins.KeyPressAnimation.Value = plan.KeyPressAnimation ?? kept.PressAnimation;
            skins.KeyPressGlowIntensity.Value = plan.KeyPressGlowIntensity ?? kept.PressGlow;
            skins.HitGlowIntensity.Value = plan.HitGlowIntensity ?? kept.HitGlow;
            if (plan.NoteOpacity is float opacity) skins.NoteOpacity.Value = opacity;
            if (plan.BackgroundDim is double dim) skins.BackgroundDim.Value = dim;
            if (plan.BackgroundColour is { } backgroundColour) skins.BackgroundColour.Value = backgroundColour;

            if (plan.ApproachTimeMs is int approach) skins.ApproachTimeMs.Value = approach;
            if (plan.ReverseApproachCircles is bool reverse) skins.ReverseApproachCircles.Value = reverse;

            // The plan turns at most one approach style on, and turning one on turns the other off, so the order does not matter.
            if (plan.CombinedApproach is bool combined) skins.CombinedApproach.Value = combined;
            if (plan.MixedApproach is bool mixed) skins.MixedApproach.Value = mixed;

            if (plan.ApproachStartScale is float startScale) skins.ApproachStartScale.Value = startScale;
            if (plan.ApproachEasing is { } easing) skins.ApproachEasing.Value = easing;
            if (plan.NoteFadeInMs is int fadeIn) skins.NoteFadeInMs.Value = fadeIn;
            if (plan.NoteFadeOutMs is int fadeOut) skins.NoteFadeOutMs.Value = fadeOut;
            if (plan.TypingFadeMs is int typingFade) skins.TypingFadeMs.Value = typingFade;
            if (plan.ShowCapsLockIndicator is bool capsLock) skins.ShowCapsLockIndicator.Value = capsLock;
            if (plan.FreeTypingKey is { } freeTypingKey) skins.FreeTypingKey.Value = freeTypingKey;
            if (plan.HiddenApproach is bool hidden) skins.HiddenApproach.Value = hidden;
            if (plan.HiddenFadePoint is float fadePoint) skins.HiddenFadePoint.Value = fadePoint;
            if (plan.HidePerfectJudgments is bool hidePerfect) skins.HidePerfectJudgments.Value = hidePerfect;

            if (plan.AudioOffsetMs is int audioOffset) skins.AudioOffset.Value = audioOffset;
            if (plan.VisualOffsetMs is int visualOffset) skins.VisualOffset.Value = visualOffset;
            if (plan.ReleaseOffsetMs is int releaseOffset) skins.ReleaseOffsetMs.Value = releaseOffset;
            if (plan.InitialDelayMs is int initialDelay) skins.InitialDelayMs.Value = initialDelay;
            if (plan.RetryDelayMs is int retryDelay) skins.RetryDelayMs.Value = retryDelay;

            if (plan.SnapColoringEnabled is bool snap) skins.SnapColoringEnabled.Value = snap;
            if (plan.SnapMode is { } snapMode) skins.SnapMode.Value = snapMode;
            if (plan.HoldSnapColoring is bool holdSnap) skins.HoldSnapColoring.Value = holdSnap;
            if (plan.SnapColours is { } snapColours) skins.SnapColours.Value = new Dictionary<string, string>(snapColours);
            if (plan.SimultaneousNotes is bool simultaneous) skins.SimultaneousNotes.Value = simultaneous;
            if (plan.IgnoreSimultaneousHolds is bool ignoreHolds) skins.IgnoreSimultaneousHolds.Value = ignoreHolds;
            if (plan.SimultaneousNoteColour is { } simultaneousColour) skins.SimultaneousNoteColour.Value = simultaneousColour;

            // Row offsets and the UR bar scale belong to the skin, not to a setting of their own.
            var keyboard = skins.CurrentSkin.Value.Keyboard;
            if (plan.RowOffsets is { } rowOffsets) keyboard.RowOffsets = (float[])rowOffsets.Clone();
            if (plan.UrBarScale is float urBarScale) keyboard.UrBarScale = urBarScale;

            // A skin the import wrote already holds the typing keys in its file; any other skin takes them in memory.
            if (plan.NewSkin == null && plan.TypingLook.HasValues) ApplyTypingLook(plan.TypingLook, skins.CurrentSkin.Value.Colors);

            return report;
        }

        private static void ApplyTypingLook(JObject look, SkinColors colors)
        {
            foreach (var entry in look.Properties())
            {
                switch (entry.Name)
                {
                    case TypingSkinKeys.TextSize: colors.TypingTextSize = entry.Value.Value<float>(); break;
                    case TypingSkinKeys.Padding: colors.TypingPadding = entry.Value.Value<float>(); break;
                    case TypingSkinKeys.BackgroundColor: colors.TypingBackgroundColor = entry.Value.Value<string>(); break;
                    case TypingSkinKeys.BorderColor: colors.TypingBorderColor = entry.Value.Value<string>(); break;
                    case TypingSkinKeys.CorrectCharColor: colors.CorrectCharColor = entry.Value.Value<string>(); break;
                    case TypingSkinKeys.IncorrectCharColor: colors.IncorrectCharColor = entry.Value.Value<string>(); break;
                    case TypingSkinKeys.CurrentCharColor: colors.TypingCurrentCharColor = entry.Value.Value<string>(); break;
                    case TypingSkinKeys.PendingCharColor: colors.TypingPendingCharColor = entry.Value.Value<string>(); break;
                    case TypingSkinKeys.TimeBarColor: colors.TypingTimeBarColor = entry.Value.Value<string>(); break;
                    case TypingSkinKeys.TimeBarTrackColor: colors.TypingTimeBarTrackColor = entry.Value.Value<string>(); break;
                }
            }
        }

        private static ImportReport ApplyNewSkin(PlannedSkin created, SkinManager skins, string skinsDirectory, ImportReport report)
        {
            const string path = "skin.activeSkinType";
            try
            {
                string folder = Path.Combine(skinsDirectory, created.FolderName);
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "skin.json"), created.Document.ToString(Formatting.Indented), new UTF8Encoding(false));
                if (!skins.LoadSkinFromDirectory(folder))
                    return report.With(new ImportReportEntry(path, ImportOutcome.Failed, null, $"ERR_RT_IMPORT_SKIN_UNREADABLE: the skin written to \"{created.FolderName}\" could not be loaded"));

                skins.SelectSkin(created.Name);
                return report;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return report.With(new ImportReportEntry(path, ImportOutcome.Failed, null, $"ERR_RT_IMPORT_SKIN_WRITE: {ex.Message}"));
            }
        }

        private static ImportReport ApplyInstalledSkin(string name, SkinManager skins, ImportReport report)
        {
            string? installed = skins.AvailableSkinNames.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
            if (installed != null)
            {
                skins.SelectSkin(installed);
                return report;
            }

            const string note = "uploaded skin files are not part of the export, so the current skin stays";
            return report
                .With(new ImportReportEntry("skin.activeSkinType", ImportOutcome.Missing, null, note))
                .With(new ImportReportEntry("skin.activeSkinName", ImportOutcome.Missing, null, $"no installed skin is named \"{name}\"; {note}"));
        }

        private sealed class Reader
        {
            private static readonly Regex HexColour = new("^#?(?<hex>[0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

            private static readonly Dictionary<string, (double Min, double Max)> SkinNumberKeys = new()
            {
                ["keyBorderThickness"] = (0, 10),
                ["keyLabelSize"] = (0, 50),
                ["approachCircleThickness"] = (1, 20),
                ["holdNoteOpacity"] = (0, 1),
            };

            private static readonly string[] SkinColourKeys =
            {
                "keyColor", "keyBorderColor", "keyPressedColor", "keyLabelColor", "keyLabelPressedColor", "approachCircleColor",
                "holdNoteColor", "holdNoteActiveColor", "holdNoteBorderColor",
            };

            private readonly List<ImportReportEntry> entries = new();
            private readonly RtSettingsImportPlan plan = new();
            private readonly Dictionary<string, CustomKeyboardLayout> customLayouts = new(StringComparer.Ordinal);

            private double? rtKeySpacing;
            private double? pitchesX, pitchesY;
            private string? layoutId;
            private bool? rtMixed, rtCombined;
            private string? skinType, skinName;
            private JObject? validatedSkinColours;
            private readonly JObject typingLook = new();
            private readonly Dictionary<string, string> typingPaths = new(StringComparer.Ordinal);

            public RtSettingsImportPlan Read(JObject root)
            {
                foreach (var property in root.Properties())
                {
                    switch (property.Name)
                    {
                        case "version":
                        case "exportDate":
                            Ignore(property.Name, IgnoreReason.NotApplicable, "export metadata, not a setting");
                            break;
                        case "audio": Group(property, ReadAudio); break;
                        case "keyboard": Group(property, ReadKeyboard); break;
                        case "visual": Group(property, ReadVisual); break;
                        case "game": Group(property, ReadGame); break;
                        case "background": Group(property, ReadBackground); break;
                        case "layouts": Group(property, ReadLayouts); break;
                        case "skin": Group(property, ReadSkin); break;
                        case "keybinds": Group(property, ReadKeybinds); break;
                        case "editor":
                        case "ui":
                            Group(property, SkipKnownGroup);
                            break;
                        default:
                            Ignore(property.Name, IgnoreReason.Unknown, "the game's import drops keys it does not know");
                            break;
                    }
                }

                Finish();
                plan.Report = new ImportReport(entries);
                return plan;
            }

            private void Group(JProperty property, Action<string, JObject> read)
            {
                if (property.Value is JObject group) read(property.Name, group);
                else Invalid(property.Name, $"expected an object, found {TypeName(property.Value)}");
            }

            // ---- groups -------------------------------------------------------------------------------------------

            private void ReadAudio(string name, JObject group)
            {
                foreach (var p in group.Properties())
                {
                    string path = $"{name}.{p.Name}";
                    switch (p.Name)
                    {
                        case "masterVolume":
                            if (Number(path, p.Value, 0, 100, out double master))
                            {
                                double slider = MasterSliderFor(master, out double shortfall);
                                plan.MasterVolume = slider;
                                Volume(path, master, slider, shortfall);
                            }
                            break;
                        case "musicVolume":
                            if (Number(path, p.Value, 0, 100, out double music)) { plan.MusicVolume = ChannelSliderFor(music); Volume(path, music, plan.MusicVolume.Value); }
                            break;
                        case "hitsoundVolume":
                            if (Number(path, p.Value, 0, 100, out double hitsounds)) { plan.HitsoundVolume = ChannelSliderFor(hitsounds); Volume(path, hitsounds, plan.HitsoundVolume.Value); }
                            break;
                        case "buttonVolume":
                            if (Number(path, p.Value, 0, 100, out double buttons)) { plan.ButtonVolume = ChannelSliderFor(buttons); Volume(path, buttons, plan.ButtonVolume.Value); }
                            break;
                        default:
                            IgnoreKey(path);
                            break;
                    }
                }
            }

            // At or below -40 dB (1%) Rhythm Typer's level has no slider position: OpenRT's bottom is silence, not -40 dB.
            private void Volume(string path, double rt, double slider, double shortfallDb = 0)
            {
                string level = SliderLevel(slider);
                if (slider == rt && shortfallDb == 0) Applied(path);
                else if (slider == 0 && rt > 0) Converted(path, $"{Fmt(rt)} -> {level} (silent: this level is at or below the bottom of OpenRT's volume sliders)");
                else if (shortfallDb > 0) Converted(path, $"{Fmt(rt)} -> {level} (capped at the top of the slider, so OpenRT is {QuieterBy(shortfallDb)} dB quieter than Rhythm Typer)");
                else Converted(path, $"{Fmt(rt)} -> {level} (same loudness on OpenRT's decibel sliders)");
            }

            // To a tenth of a decibel, and at least 0.1, so a small but real shortfall never reads "0 dB quieter".
            private static string QuieterBy(double shortfallDb) =>
                Math.Max(0.1, Math.Round(shortfallDb, 1)).ToString("0.#", CultureInfo.InvariantCulture);

            // The slider position as the Audio settings label it ("95%"; only silence is "0%"), so the report names the number
            // the player will see. Same logic as SettingsLabels.Volume, repeated so that Configuration does not depend on the
            // UI; RtSettingsImportTests checks that the two agree.
            private static string SliderLevel(double slider) =>
                slider <= 0.0 ? "0%" : $"{Math.Max(1.0, Math.Round(slider)).ToString("0", CultureInfo.InvariantCulture)}%";

            private void ReadKeyboard(string name, JObject group)
            {
                foreach (var p in group.Properties())
                {
                    string path = $"{name}.{p.Name}";
                    switch (p.Name)
                    {
                        case "size":
                            KeyScale(path, p.Value, v => plan.KeySize = v);
                            break;
                        case "spacing":
                            if (KeyScale(path, p.Value, v => plan.KeySpacing = v)) rtKeySpacing = p.Value.Value<double>();
                            break;
                        case "rowSpacing":
                            KeyScale(path, p.Value, v => plan.RowSpacing = v);
                            break;
                        case "offsetX":
                            if (Number(path, p.Value, -4, 4, out double x)) { pitchesX = x; Applied(path); }
                            break;
                        case "offsetY":
                            if (Number(path, p.Value, -4, 4, out double y)) { pitchesY = y; Applied(path); }
                            break;
                        case "split":
                            if (Number(path, p.Value, 0, 5, out double split))
                            {
                                plan.Split = (float)split;
                                Applied(path, "kept in key pitches, the unit OpenRT's keyboard draws it in");
                            }
                            break;
                        case "rowOffsets":
                            ReadRowOffsets(path, p.Value);
                            break;
                        case "layout":
                            if (p.Value.Type == JTokenType.String) { layoutId = p.Value.Value<string>(); Applied(path); }
                            else Invalid(path, $"expected a string, found {TypeName(p.Value)}");
                            break;
                        case "urBarScale":
                            if (Number(path, p.Value, 0, 2, out double urBar)) { plan.UrBarScale = (float)urBar; Applied(path); }
                            break;
                        default:
                            IgnoreKey(path);
                            break;
                    }
                }
            }

            private bool KeyScale(string path, JToken token, Action<float> assign)
            {
                if (!Number(path, token, 0.1, 2.0, out double value)) return false;
                float wanted = (float)value;
                float used = Math.Clamp(wanted, RtImportLimits.KeyScaleMin, RtImportLimits.KeyScaleMax);
                assign(used);
                if (used == wanted) Applied(path);
                else Converted(path, $"{Fmt(value)} -> {Fmt(used)} (OpenRT's smallest key scale)");
                return true;
            }

            private void ReadRowOffsets(string path, JToken token)
            {
                if (token is not JArray array)
                {
                    Invalid(path, $"expected an array, found {TypeName(token)}");
                    return;
                }
                if (array.Count < 3 || array.Take(3).Any(t => t.Type is not (JTokenType.Integer or JTokenType.Float)))
                {
                    Invalid(path, "expected three numbers, one per letter row");
                    return;
                }
                plan.RowOffsets = array.Take(3).Select(t => (float)t.Value<double>()).ToArray();
                Applied(path, "key pitches, held by the skin");
            }

            private void ReadVisual(string name, JObject group)
            {
                foreach (var p in group.Properties())
                {
                    string path = $"{name}.{p.Name}";
                    switch (p.Name)
                    {
                        case "approachRate":
                            if (Number(path, p.Value, 0.2, 10, out double approach)) { plan.ApproachTimeMs = Seconds(path, approach); }
                            break;
                        case "reverseApproachCircles":
                            if (Bool(path, p.Value, out bool reverse)) { plan.ReverseApproachCircles = reverse; Applied(path); }
                            break;
                        case "particlesEnabled":
                            if (Bool(path, p.Value, out bool particles)) { plan.ParticlesEnabled = particles; Applied(path); }
                            break;
                        case "keyPressAnimation":
                            if (Bool(path, p.Value, out bool animation)) { plan.KeyPressAnimation = animation; Applied(path); }
                            break;
                        case "keyPressGlowIntensity":
                            if (Number(path, p.Value, 0, 100, out double pressGlow)) { plan.KeyPressGlowIntensity = (float)pressGlow; Applied(path); }
                            break;
                        case "hitGlowIntensity":
                            if (Number(path, p.Value, 0, 100, out double hitGlow)) { plan.HitGlowIntensity = (float)hitGlow; Applied(path); }
                            break;
                        case "shapeType":
                            if (Option(path, p.Value, RtSettingsSchema.ShapeTypes, out string shape)) { plan.ShapeType = shape; Applied(path); }
                            break;
                        case "appearingKeysOpacity":
                            if (Number(path, p.Value, 0, 1, out double opacity))
                            {
                                plan.NoteOpacity = (float)(opacity * 100.0);
                                Converted(path, $"{Fmt(opacity)} -> {Fmt(opacity * 100.0)} (percent)");
                            }
                            break;
                        default:
                            IgnoreKey(path);
                            break;
                    }
                }
            }

            private void ReadGame(string name, JObject group)
            {
                foreach (var p in group.Properties())
                {
                    string path = $"{name}.{p.Name}";
                    switch (p.Name)
                    {
                        case "initialDelay":
                            if (Number(path, p.Value, 0, 3, out double initialDelay)) plan.InitialDelayMs = Seconds(path, initialDelay);
                            break;
                        case "retryDelay":
                            if (Number(path, p.Value, 0, 3, out double retryDelay)) plan.RetryDelayMs = Seconds(path, retryDelay);
                            break;
                        case "audioOffset":
                            if (Number(path, p.Value, -1000, 1000, out double audioOffset)) plan.AudioOffsetMs = Milliseconds(path, audioOffset);
                            break;
                        case "visualOffset":
                            if (Number(path, p.Value, -1000, 1000, out double visualOffset)) plan.VisualOffsetMs = Milliseconds(path, visualOffset);
                            break;
                        case "releaseOffset":
                            if (Number(path, p.Value, 0, 100, out double releaseOffset)) plan.ReleaseOffsetMs = Milliseconds(path, releaseOffset);
                            break;
                        case "noteFadeDuration":
                            if (Number(path, p.Value, 0, 1, out double fadeOut)) plan.NoteFadeOutMs = Seconds(path, fadeOut);
                            break;
                        case "noteFadeInDuration":
                            if (Number(path, p.Value, 0, 10, out double fadeIn)) plan.NoteFadeInMs = Seconds(path, fadeIn);
                            break;
                        case "typingFadeDuration":
                            if (Number(path, p.Value, 0, 2, out double typingFade)) plan.TypingFadeMs = Seconds(path, typingFade);
                            break;
                        case "approachCircleStartScale":
                            if (Number(path, p.Value, 1, 30, out double startScale)) { plan.ApproachStartScale = (float)startScale; Applied(path); }
                            break;
                        case "mixedApproach":
                            if (Bool(path, p.Value, out bool mixed)) { rtMixed = mixed; Applied(path); }
                            break;
                        case "combinedApproach":
                            if (Bool(path, p.Value, out bool combined)) { rtCombined = combined; Applied(path); }
                            break;
                        case "hiddenApproach":
                            if (Bool(path, p.Value, out bool hidden)) { plan.HiddenApproach = hidden; Applied(path); }
                            break;
                        case "hiddenFadePoint":
                            if (Number(path, p.Value, 0.1, 1, out double fadePoint)) { plan.HiddenFadePoint = (float)fadePoint; Applied(path); }
                            break;
                        case "approachEasing":
                            if (Option(path, p.Value, RtSettingsSchema.ApproachEasings, out string easing)) { plan.ApproachEasing = ApproachGeometry.ParseEasing(easing); Applied(path); }
                            break;
                        case "hidePerfectJudgments":
                            if (Bool(path, p.Value, out bool hidePerfect)) { plan.HidePerfectJudgments = hidePerfect; Applied(path); }
                            break;
                        case "showCapsLockIndicator":
                            if (Bool(path, p.Value, out bool capsLock)) { plan.ShowCapsLockIndicator = capsLock; Applied(path); }
                            break;
                        case "customODEnabled":
                            if (Bool(path, p.Value, out bool odEnabled)) { plan.OdOverrideEnabled = odEnabled; Applied(path); }
                            break;
                        case "customOD":
                            ReadCustomOd(path, p.Value);
                            break;
                        default:
                            IgnoreKey(path);
                            break;
                    }
                }
            }

            // The game drops a custom OD outside 0 to 11; the OD override holds the nearest limit instead, and steps by a tenth.
            private void ReadCustomOd(string path, JToken token)
            {
                if (token.Type is not (JTokenType.Integer or JTokenType.Float))
                {
                    Invalid(path, $"expected a number, found {TypeName(token)}");
                    return;
                }
                double raw = token.Value<double>();
                if (double.IsNaN(raw))
                {
                    Invalid(path, "NaN is not an overall difficulty; the current setting stays");
                    return;
                }

                double value = OdOverrideMod.Normalize(raw);
                plan.OdOverride = value;
                if (value == raw) Applied(path);
                else if (raw < OdOverrideMod.Min || raw > OdOverrideMod.Max)
                    Converted(path, $"{Fmt(raw)} is outside {Fmt(OdOverrideMod.Min)} to {Fmt(OdOverrideMod.Max)} -> {Fmt(value)}");
                else
                    Converted(path, $"{Fmt(raw)} -> {Fmt(value)} (the OD override steps by {Fmt(OdOverrideMod.Step)})");
            }

            private void ReadBackground(string name, JObject group)
            {
                foreach (var p in group.Properties())
                {
                    string path = $"{name}.{p.Name}";
                    if (p.Name == "backgroundImageOpacity")
                    {
                        if (!Number(path, p.Value, 0, 1, out double opacity)) continue;
                        double dim = (1.0 - opacity) * 100.0;
                        plan.BackgroundDim = dim;
                        Converted(path, $"{Fmt(opacity)} opacity -> {Fmt(dim)} dim (percent)");
                    }
                    else if (p.Name == "color")
                    {
                        if (!Colour(path, p.Value, out string hex)) continue;
                        // The background colour is opaque: a game colour with an opacity part keeps only its red, green and blue.
                        plan.BackgroundColour = hex[..7];
                        if (hex.Length > 7) Converted(path, $"{hex} -> {hex[..7]} (the opacity part is not used)");
                        else Applied(path);
                    }
                    else
                    {
                        IgnoreKey(path);
                    }
                }
            }

            private void ReadKeybinds(string name, JObject group)
            {
                foreach (var p in group.Properties())
                {
                    string path = $"{name}.{p.Name}";
                    if (p.Name == "freeTyping") ReadFreeTypingKey(path, p.Value);
                    else IgnoreKey(path);
                }
            }

            // The game stores the browser's KeyboardEvent.key. A key OpenRT cannot name or does not let the player bind leaves the
            // setting as it is, and the report says why.
            private void ReadFreeTypingKey(string path, JToken token)
            {
                if (token.Type != JTokenType.String)
                {
                    Invalid(path, $"expected a key name, found {TypeName(token)}");
                    return;
                }
                string name = token.Value<string>()!;
                if (!FreeTypingKeys.TryParseGameKey(name, out var key))
                {
                    Ignore(path, IgnoreReason.NotSupportedYet, name.Length == 0
                        ? "the game has no free typing key set"
                        : $"OpenRT cannot tell which key \"{name}\" is, so the free typing key stays as it is");
                    return;
                }
                if (!FreeTypingKeys.IsBindable(key))
                {
                    Ignore(path, IgnoreReason.NotSupportedYet, FreeTypingKeys.IsRefused(key)
                        ? $"{FreeTypingKeys.NameOf(key)} is a key the game uses, so the free typing key stays as it is"
                        : $"{FreeTypingKeys.NameOf(key)} erases text in the free typing box, so the free typing key stays as it is");
                    return;
                }
                plan.FreeTypingKey = key;
                Applied(path);
            }

            private void SkipKnownGroup(string name, JObject group)
            {
                foreach (var p in group.Properties()) IgnoreKey($"{name}.{p.Name}");
            }

            private void ReadLayouts(string name, JObject group)
            {
                foreach (var p in group.Properties())
                {
                    string path = $"{name}.{p.Name}";
                    if (p.Name != "customLayouts")
                    {
                        IgnoreKey(path);
                        continue;
                    }
                    if (p.Value is not JObject table)
                    {
                        Invalid(path, $"expected an object, found {TypeName(p.Value)}");
                        continue;
                    }
                    foreach (var entry in table.Properties()) ReadCustomLayout($"{path}.{entry.Name}", entry.Name, entry.Value);
                }
            }

            private void ReadCustomLayout(string path, string id, JToken token)
            {
                if (!id.StartsWith(KeyboardLayouts.CustomIdPrefix, StringComparison.Ordinal))
                {
                    Invalid(path, $"a custom layout's id starts with \"{KeyboardLayouts.CustomIdPrefix}\"");
                    return;
                }

                CustomKeyboardLayout? record;
                try
                {
                    record = token.ToObject<CustomKeyboardLayout>();
                }
                catch (JsonException)
                {
                    record = null;
                }

                // A label of "" draws nothing, as the single space the game uses for a blank key does; the layout check wants one character.
                int blanks = 0;
                if (record?.DisplayRows is { } displayRows)
                {
                    foreach (var row in displayRows.Where(r => r != null))
                    {
                        for (int i = 0; i < row.Length; i++)
                        {
                            if (row[i] != "") continue;
                            row[i] = " ";
                            blanks++;
                        }
                    }
                }

                if (record == null || !KeyboardLayouts.TryCreate(id, record, out _))
                {
                    Invalid(path, "not a usable layout: it needs 3 rows of 10 single characters, all different, and the same shape of labels");
                    return;
                }

                customLayouts[id] = record;
                if (blanks > 0) Converted(path, $"{blanks} empty labels read as blank keys");
                else Applied(path);
            }

            private void ReadSkin(string name, JObject group)
            {
                JProperty? colours = null;
                foreach (var p in group.Properties())
                {
                    string path = $"{name}.{p.Name}";
                    switch (p.Name)
                    {
                        case "activeSkinType":
                            if (Option(path, p.Value, RtSettingsSchema.SkinTypes, out string type)) skinType = type;
                            break;
                        case "activeSkinName":
                            if (p.Value.Type == JTokenType.String) skinName = p.Value.Value<string>();
                            else Invalid(path, $"expected a string, found {TypeName(p.Value)}");
                            break;
                        case "customColors":
                            colours = p;
                            break;
                        default:
                            IgnoreKey(path);
                            break;
                    }
                }

                if (skinType != null) Applied($"{name}.activeSkinType");

                if (skinName != null)
                {
                    string path = $"{name}.activeSkinName";
                    if (skinType == "rts")
                    {
                        if (skinName.Length > 0) { plan.InstalledSkinName = skinName; Applied(path, "selects the installed skin of this name"); }
                        else Add(path, ImportOutcome.Missing, null, "the export names no skin");
                    }
                    else
                    {
                        Ignore(path, IgnoreReason.NoEffectInGame, "the game uses the skin name only with a skin file (rts)");
                    }
                }

                // The type is known now, and it decides whether the key colours are read.
                if (colours != null)
                {
                    if (colours.Value is JObject table) ReadCustomColours($"{name}.{colours.Name}", table);
                    else Invalid($"{name}.{colours.Name}", $"expected an object, found {TypeName(colours.Value)}");
                }
            }

            private void ReadCustomColours(string path, JObject table)
            {
                bool custom = skinType == "custom";
                var skinColours = new JObject();

                foreach (var p in table.Properties())
                {
                    string entryPath = $"{path}.{p.Name}";
                    switch (p.Name)
                    {
                        case "snapColoringEnabled":
                            if (Bool(entryPath, p.Value, out bool snap)) { plan.SnapColoringEnabled = snap; Applied(entryPath); }
                            break;
                        case "snapColors":
                            ReadSnapTable(entryPath, p.Value);
                            break;
                        case "simultaneousNotesEnabled":
                            if (Bool(entryPath, p.Value, out bool simultaneous)) { plan.SimultaneousNotes = simultaneous; Applied(entryPath); }
                            break;
                        case "ignoreSimultaneousForHoldNotes":
                            if (Bool(entryPath, p.Value, out bool ignoreHolds)) { plan.IgnoreSimultaneousHolds = ignoreHolds; Applied(entryPath); }
                            break;
                        case "simultaneousNoteColor":
                            if (Colour(entryPath, p.Value, out string simultaneousColour)) { plan.SimultaneousNoteColour = simultaneousColour; Applied(entryPath); }
                            break;
                        case string key when TypingSkinKeys.GameKeys.Contains(key):
                            // The typing box's look is not part of the game's custom skin, so every skin type carries it.
                            ReadTypingKey(entryPath, key, p.Value);
                            break;
                        default:
                            if (RtSettingsSchema.CustomSkinColourKeys.Contains(p.Name))
                            {
                                if (custom) ReadSkinColour(entryPath, p.Name, p.Value, skinColours);
                                else Ignore(entryPath, IgnoreReason.NoEffectInGame, RtSettingsSchema.CustomSkinOnly);
                            }
                            else if (RtSettingsSchema.IgnoredCustomColours.TryGetValue(p.Name, out var skipped))
                            {
                                Ignore(entryPath, skipped.Reason, skipped.Note);
                            }
                            else
                            {
                                Ignore(entryPath, IgnoreReason.Unknown, "the game does not read this custom colour");
                            }
                            break;
                    }
                }

                if (custom) validatedSkinColours = skinColours;
            }

            private void ReadTypingKey(string path, string key, JToken token)
            {
                typingPaths[key] = path;
                if (key is TypingSkinKeys.TextSize or TypingSkinKeys.Padding)
                {
                    bool size = key == TypingSkinKeys.TextSize;
                    float min = size ? TypingSkinKeys.MinTextSize : TypingSkinKeys.MinPadding;
                    float max = size ? TypingSkinKeys.MaxTextSize : TypingSkinKeys.MaxPadding;
                    if (token.Type is not (JTokenType.Integer or JTokenType.Float) || double.IsNaN(token.Value<double>()) || double.IsInfinity(token.Value<double>()))
                    {
                        Invalid(path, $"expected a number, found {TypeName(token)}");
                        return;
                    }

                    // The game stores these without a range; OpenRT draws whole pixels inside its own.
                    double value = token.Value<double>();
                    if (RtSettingsSchema.TypingDefaultNumbers[key] == value)
                    {
                        LeftToTheTheme(path);
                        return;
                    }

                    double used = Math.Clamp(Math.Round(value, MidpointRounding.AwayFromZero), min, max);
                    typingLook[key] = used;
                    if (used == value) Applied(path);
                    else Converted(path, $"{Fmt(value)} px -> {Fmt(used)} px (OpenRT keeps whole pixels from {Fmt(min)} to {Fmt(max)})");
                }
                else if (Colour(path, token, out string hex))
                {
                    if (RtSettingsSchema.TypingDefaultColours[key] == hex)
                    {
                        LeftToTheTheme(path);
                        return;
                    }

                    typingLook[key] = hex;
                    Applied(path);
                }
            }

            // The game stores these keys with defaults it never draws, and an export carries them whether or not the player changed
            // them. Taking such a value would replace OpenRT's themed look with colors and sizes nobody chose.
            private void LeftToTheTheme(string path) =>
                Ignore(path, IgnoreReason.NoEffectInGame, "the game's own stored default, which it never draws; the box keeps following OpenRT's theme");

            private void ReadSkinColour(string path, string key, JToken token, JObject into)
            {
                if (key == "keyLabelEnabled")
                {
                    if (Bool(path, token, out bool enabled)) { into[key] = enabled; Applied(path); }
                }
                else if (SkinNumberKeys.TryGetValue(key, out var range))
                {
                    if (!Number(path, token, range.Min, range.Max, out double value)) return;
                    into[key] = value;
                    if (key == "keyLabelSize") into["labelSize"] = value;
                    Applied(path);
                }
                else if (Colour(path, token, out string hex))
                {
                    into[key] = hex;
                    Applied(path);
                }
            }

            private void ReadSnapTable(string path, JToken token)
            {
                if (token is not JObject table)
                {
                    Invalid(path, $"expected an object, found {TypeName(token)}");
                    return;
                }

                var colours = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var p in table.Properties())
                {
                    string entryPath = $"{path}.{p.Name}";
                    if (RtSettingsSchema.SnapDivisors.Contains(p.Name))
                    {
                        if (Colour(entryPath, p.Value, out string hex)) { colours[p.Name] = hex; Applied(entryPath); }
                    }
                    else if (p.Name == "holdNoteSnapColoringEnabled")
                    {
                        if (Bool(entryPath, p.Value, out bool holdSnap)) { plan.HoldSnapColoring = holdSnap; Applied(entryPath); }
                    }
                    else if (p.Name == "relativeSnapMode")
                    {
                        if (p.Value.Type != JTokenType.String)
                        {
                            Invalid(entryPath, $"expected a string, found {TypeName(p.Value)}");
                            continue;
                        }
                        string text = p.Value.Value<string>() ?? "";
                        var mode = RelativeSnapModes.Parse(text);
                        plan.SnapMode = mode;
                        string canonical = RelativeSnapModes.Format(mode);
                        if (text == canonical) Applied(entryPath);
                        else Converted(entryPath, $"\"{text}\" -> \"{canonical}\" (the game treats any other mode as nearest)");
                    }
                    else if (RtSettingsSchema.IgnoredCustomColours.TryGetValue(p.Name, out var skipped))
                    {
                        Ignore(entryPath, skipped.Reason, skipped.Note);
                    }
                    else if (p.Name == "default" || (p.Name.Length > 0 && p.Name.All(char.IsAsciiDigit)))
                    {
                        // The game's own table lists a "default" entry, but its colour lookup never reads it.
                        Ignore(entryPath, IgnoreReason.NoEffectInGame, "the game colours only the divisors 1, 2, 3, 4, 6, 8, 12 and 16");
                    }
                    else
                    {
                        Ignore(entryPath, IgnoreReason.Unknown, "the game does not read this entry of the snap table");
                    }
                }
                plan.SnapColours = colours;
            }

            // ---- derived settings ---------------------------------------------------------------------------------

            private void Finish()
            {
                // Rhythm Typer measures offsets in key pitches, which scale with the spacing; OpenRT's are pixels.
                double spacing = rtKeySpacing ?? 1.0;
                if (pitchesX is double px) plan.OffsetX = Offset("keyboard.offsetX", px, spacing);
                if (pitchesY is double py) plan.OffsetY = Offset("keyboard.offsetY", py, spacing);

                if (rtMixed != null) plan.MixedApproach = rtMixed;
                if (rtCombined != null) plan.CombinedApproach = rtCombined;
                if (rtMixed == true && rtCombined == true)
                {
                    plan.CombinedApproach = false;
                    Replace("game.combinedApproach", ImportOutcome.Converted, "true -> false (OpenRT allows one of mixed and combined; mixed stays on)");
                }

                if (layoutId != null) ResolveLayout(layoutId);
                plan.CustomLayouts = customLayouts;

                BuildSkin();

                plan.TypingLook = typingLook;
                if (plan.NewSkin == null)
                {
                    // Without a skin to write, the keys live on the skin in use until the game restarts.
                    foreach (var entry in typingLook.Properties())
                    {
                        if (!typingPaths.TryGetValue(entry.Name, out string? path) || entries.Find(e => e.Path == path) is not { } found) continue;
                        const string held = "held by the current skin until the game restarts";
                        if (found.Outcome == ImportOutcome.Applied) Replace(path, ImportOutcome.Applied, held);
                        else if (found.Outcome == ImportOutcome.Converted) Replace(path, ImportOutcome.Converted, $"{found.Detail}, {held}");
                    }
                }

                // Only a skin file carries the row offsets across restarts; without a new skin they live on the skin in use.
                if (plan.RowOffsets != null && plan.NewSkin == null)
                    Replace("keyboard.rowOffsets", ImportOutcome.Applied, "key pitches, held by the current skin until the game restarts");
                if (plan.UrBarScale != null && plan.NewSkin == null)
                    Replace("keyboard.urBarScale", ImportOutcome.Applied, "held by the current skin until the game restarts");
            }

            private float Offset(string path, double pitches, double spacing)
            {
                double pixels = pitches * KeyPitchPixels * spacing;
                float used = Math.Clamp((float)pixels, RtImportLimits.OffsetMin, RtImportLimits.OffsetMax);
                string clamp = used == (float)pixels ? "" : $" (clamped to OpenRT's {Fmt(RtImportLimits.OffsetMin)} to {Fmt(RtImportLimits.OffsetMax)} px)";
                Replace(path, ImportOutcome.Converted, $"{Fmt(pitches)} key pitches -> {Fmt(used)} px{clamp}");
                return used;
            }

            private void ResolveLayout(string id)
            {
                const string path = "keyboard.layout";
                if (id == KeyboardLayouts.QwertyId)
                {
                    plan.Layout = id;
                }
                else if (id.StartsWith(KeyboardLayouts.CustomIdPrefix, StringComparison.Ordinal))
                {
                    if (customLayouts.ContainsKey(id)) plan.Layout = id;
                    else Replace(path, ImportOutcome.Missing, "the export holds no usable custom layout with this id, so the layout stays");
                }
                else
                {
                    Replace(path, ImportOutcome.Ignored, "OpenRT has only the QWERTY layout and custom layouts, so the layout stays", IgnoreReason.NotSupportedYet);
                }
            }

            private void BuildSkin()
            {
                if (skinType == "custom")
                {
                    var colours = CustomSkinDefaults();
                    if (validatedSkinColours != null) colours.Merge(validatedSkinColours, new JsonMergeSettings { MergeArrayHandling = MergeArrayHandling.Replace });
                    colours.Merge(typingLook);
                    plan.NewSkin = new PlannedSkin(CustomSkinName, CustomSkinName, Document(CustomSkinName, "Recreated from a Rhythm Typer settings export.", colours));
                    Replace("skin.activeSkinType", ImportOutcome.Converted, $"custom -> the skin \"{CustomSkinName}\", written to the skins folder and selected");
                }
                else if (skinType == "default")
                {
                    var colours = DefaultSkinColours();
                    colours.Merge(typingLook);
                    plan.NewSkin = new PlannedSkin(DefaultSkinName, DefaultSkinName, Document(DefaultSkinName, "Rhythm Typer's default skin, recreated from its key colours.", colours));
                    Replace("skin.activeSkinType", ImportOutcome.Converted, $"default -> the skin \"{DefaultSkinName}\", built from Rhythm Typer's default key colours because OpenRT has no copy of that skin");
                }
            }

            private JObject Document(string name, string description, JObject colours)
            {
                var document = new JObject
                {
                    ["name"] = name,
                    ["author"] = "Rhythm Typer settings import",
                    ["version"] = "1.0",
                    ["description"] = description,
                    ["colors"] = colours,
                };

                var keyboard = new JObject();
                if (plan.RowOffsets != null) keyboard["rowOffsets"] = new JArray(plan.RowOffsets.Select(o => (object)o).ToArray());
                if (plan.UrBarScale != null) keyboard["urBarScale"] = plan.UrBarScale.Value;
                if (keyboard.HasValues) document["keyboard"] = keyboard;
                return document;
            }

            // The game's stored custom colours start from these, so a key an export leaves out takes the same value there.
            private static JObject CustomSkinDefaults() => new()
            {
                ["keyColor"] = "#1F1F33",
                ["keyBorderColor"] = "#47475B",
                ["keyBorderThickness"] = 2,
                ["keyPressedColor"] = "#3B82F6",
                ["keyLabelEnabled"] = true,
                ["keyLabelColor"] = "#E2E8F0",
                ["keyLabelSize"] = 28,
                ["labelSize"] = 28,
                ["keyLabelPressedColor"] = "#FFFFFF",
                ["approachCircleColor"] = "#00D9FF",
                ["approachCircleThickness"] = 5,
                ["holdNoteColor"] = "#FF00FF99",
                ["holdNoteBorderColor"] = "#FF00FF",
                ["holdNoteActiveColor"] = "#FF00FFCC",
                ["holdNoteOpacity"] = 0.6,
            };

            // The game's built-in default skin: fixed key colours, labels always drawn, and the colours notes take when a skin sets none.
            private static JObject DefaultSkinColours() => new()
            {
                ["keyColor"] = "#2A2A3E",
                ["keyBorderColor"] = "#444444",
                ["keyBorderThickness"] = 2,
                ["keyPressedColor"] = "#6366F1",
                ["keyLabelEnabled"] = true,
                ["keyLabelColor"] = "#FFFFFF",
                ["keyLabelSize"] = 18,
                ["labelSize"] = 18,
                ["keyLabelPressedColor"] = "#FFFFFF",
                ["approachCircleColor"] = "#00D9FF",
                ["approachCircleThickness"] = 5,
                ["holdNoteColor"] = "#FF00FF",
                ["holdNoteBorderColor"] = "#FF00FF",
                ["holdNoteActiveColor"] = "#FF00FF",
                ["holdNoteOpacity"] = 0.6,
            };

            // ---- value readers ------------------------------------------------------------------------------------

            private bool Number(string path, JToken token, double min, double max, out double value)
            {
                value = 0;
                if (token.Type is not (JTokenType.Integer or JTokenType.Float))
                {
                    Invalid(path, $"expected a number, found {TypeName(token)}");
                    return false;
                }
                value = token.Value<double>();
                if (double.IsNaN(value) || value < min || value > max)
                {
                    Invalid(path, $"{Fmt(value)} is outside {Fmt(min)} to {Fmt(max)}; the game drops such a value, so the current setting stays");
                    return false;
                }
                return true;
            }

            private bool Bool(string path, JToken token, out bool value)
            {
                value = false;
                if (token.Type != JTokenType.Boolean)
                {
                    Invalid(path, $"expected true or false, found {TypeName(token)}");
                    return false;
                }
                value = token.Value<bool>();
                return true;
            }

            private bool Option(string path, JToken token, string[] options, out string value)
            {
                value = "";
                if (token.Type != JTokenType.String)
                {
                    Invalid(path, $"expected a string, found {TypeName(token)}");
                    return false;
                }
                value = token.Value<string>() ?? "";
                if (!options.Contains(value, StringComparer.Ordinal))
                {
                    Invalid(path, $"\"{value}\" is not one of the game's options ({string.Join(", ", options)}); the game drops it");
                    return false;
                }
                return true;
            }

            /// <summary>A colour as "#RRGGBB" or "#RRGGBBAA": from a hex string, or from an object with r, g, b (0 to 255) and optional a (0 to 1).</summary>
            private bool Colour(string path, JToken token, out string hex)
            {
                hex = "";
                if (token is JObject channels)
                {
                    if (!Channel(channels["r"], 0, 255, out double r) || !Channel(channels["g"], 0, 255, out double g) || !Channel(channels["b"], 0, 255, out double b))
                    {
                        Invalid(path, "a colour object needs r, g and b as numbers from 0 to 255");
                        return false;
                    }
                    double a = 1.0;
                    if (channels["a"] != null && !Channel(channels["a"], 0, 1, out a))
                    {
                        Invalid(path, "a colour's a (opacity) is a number from 0 to 1");
                        return false;
                    }

                    byte alpha = (byte)Math.Round(a * 255.0, MidpointRounding.AwayFromZero);
                    hex = $"#{(byte)Math.Round(r, MidpointRounding.AwayFromZero):X2}{(byte)Math.Round(g, MidpointRounding.AwayFromZero):X2}{(byte)Math.Round(b, MidpointRounding.AwayFromZero):X2}";
                    if (alpha != 255) hex += alpha.ToString("X2", CultureInfo.InvariantCulture);
                    return true;
                }

                if (token.Type == JTokenType.String && HexColour.Match(token.Value<string>() ?? "") is { Success: true } match)
                {
                    string digits = match.Groups["hex"].Value.ToUpperInvariant();
                    if (digits.Length == 3) digits = string.Concat(digits.Select(c => $"{c}{c}"));
                    hex = digits.Length == 8 && digits.EndsWith("FF", StringComparison.Ordinal) ? $"#{digits[..6]}" : $"#{digits}";
                    return true;
                }

                Invalid(path, "expected a hex colour such as \"#ff8844\" or an object with r, g, b and a");
                return false;
            }

            private static bool Channel(JToken? token, double min, double max, out double value)
            {
                value = 0;
                if (token == null || token.Type is not (JTokenType.Integer or JTokenType.Float)) return false;
                value = token.Value<double>();
                return value >= min && value <= max;
            }

            // ---- report -------------------------------------------------------------------------------------------

            private int Seconds(string path, double seconds)
            {
                int ms = SettingsMigrations.MillisecondsFromSeconds(seconds);
                Converted(path, $"{Fmt(seconds)} s -> {ms.ToString(CultureInfo.InvariantCulture)} ms");
                return ms;
            }

            private int Milliseconds(string path, double value)
            {
                int ms = (int)Math.Round(value, MidpointRounding.AwayFromZero);
                if (ms == value) Applied(path);
                else Converted(path, $"{Fmt(value)} ms -> {ms.ToString(CultureInfo.InvariantCulture)} ms");
                return ms;
            }

            private void Add(string path, ImportOutcome outcome, IgnoreReason? reason, string detail) =>
                entries.Add(new ImportReportEntry(path, outcome, reason, detail));

            private void Applied(string path, string detail = "") => Add(path, ImportOutcome.Applied, null, detail);

            private void Converted(string path, string detail) => Add(path, ImportOutcome.Converted, null, detail);

            private void Invalid(string path, string detail) => Add(path, ImportOutcome.Invalid, null, detail);

            private void Ignore(string path, IgnoreReason reason, string detail) => Add(path, ImportOutcome.Ignored, reason, detail);

            private void IgnoreKey(string path)
            {
                if (RtSettingsSchema.Ignored.TryGetValue(path, out var skipped)) Ignore(path, skipped.Reason, skipped.Note);
                else Ignore(path, IgnoreReason.Unknown, "the game's import drops keys it does not know");
            }

            private void Replace(string path, ImportOutcome outcome, string detail, IgnoreReason? reason = null)
            {
                int index = entries.FindIndex(e => e.Path == path);
                var entry = new ImportReportEntry(path, outcome, reason, detail);
                if (index >= 0) entries[index] = entry;
                else entries.Add(entry);
            }

            private static string TypeName(JToken token) => token.Type.ToString().ToLowerInvariant();

            private static string Fmt(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);
        }
    }
}
