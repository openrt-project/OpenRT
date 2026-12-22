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
    /// Exports group some settings in two ways, an older and a newer one, and both are read: each setting is taken by the
    /// place the game keeps it now (<see cref="RtSettingsSchema.Canonical"/>) and reported by its place in the file.
    /// </para>
    /// <para>
    /// Validation follows the game's own import: a value outside its range or of the wrong type is dropped (reported as
    /// <see cref="ImportOutcome.Invalid"/>), never clamped; keys the game does not know are dropped. A value the game takes
    /// and OpenRT cannot hold is moved into OpenRT's range and reported as converted. A key the export leaves out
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

            if (plan.AccentColour is { } accent)
            {
                // The colour goes first, so the menus change once, straight to it.
                skins.Accent.Own.Value = accent;
                skins.Accent.Source.Value = OpenRT.UI.Kit.AccentSource.Custom;
            }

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

        private const string SkinNotSaved = "The skin could not be saved.";

        private static ImportReport ApplyNewSkin(PlannedSkin created, SkinManager skins, string skinsDirectory, ImportReport report)
        {
            const string path = "skin.activeSkinType";
            try
            {
                string folder = Path.Combine(skinsDirectory, created.FolderName);
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "skin.json"), created.Document.ToString(Formatting.Indented), new UTF8Encoding(false));
                if (!skins.LoadSkinFromDirectory(folder))
                {
                    Console.WriteLine($"[ERROR] ERR_RT_IMPORT_SKIN_UNREADABLE: the skin written to {folder} could not be loaded");
                    return report.With(new ImportReportEntry(path, ImportOutcome.Failed, null, SkinNotSaved));
                }

                skins.SelectSkin(created.Name);
                return report;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[ERROR] ERR_RT_IMPORT_SKIN_WRITE: {ex.Message}");
                return report.With(new ImportReportEntry(path, ImportOutcome.Failed, null, SkinNotSaved));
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

            const string note = "a settings file does not hold your skin files, so your skin stays";
            return report
                .With(new ImportReportEntry("skin.activeSkinType", ImportOutcome.Missing, null, note))
                .With(new ImportReportEntry("skin.activeSkinName", ImportOutcome.Missing, null, $"no installed skin is named \"{name}\"; {note}"));
        }

        private sealed class Reader
        {
            private const string Damaged = "this is damaged in the file, so your setting stays";
            private const string DamagedColour = "this color is damaged in the file, so your setting stays";

            private static readonly Regex HexColour = new("^#?(?<hex>[0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

            private static readonly Dictionary<string, (double Min, double Max)> SkinNumberKeys = new()
            {
                ["keyBorderThickness"] = (0, 10),
                ["keyLabelSize"] = (SkinManager.MinLabelSize, SkinManager.MaxLabelSize),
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
            private JObject root = new();
            private string? combinedPath, urBarPath;

            public RtSettingsImportPlan Read(JObject export)
            {
                root = export;
                foreach (var property in root.Properties())
                {
                    switch (property.Name)
                    {
                        case "version":
                        case "exportDate":
                            Ignore(property.Name, IgnoreReason.NotApplicable, "about the file, not a setting");
                            break;
                        case "layouts": Group(property, ReadLayouts); break;
                        case "skin": Group(property, ReadSkin); break;
                        default:
                            if (RtSettingsSchema.SettingGroups.Contains(property.Name)) Group(property, ReadGroup);
                            else Ignore(property.Name, IgnoreReason.Unknown, RtSettingsSchema.UnknownName);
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
                else Invalid(property.Name, Damaged);
            }

            // ---- groups -------------------------------------------------------------------------------------------

            private void ReadGroup(string name, JObject group)
            {
                foreach (var p in group.Properties())
                {
                    string path = $"{name}.{p.Name}";
                    string now = RtSettingsSchema.Canonical(path);
                    // A file holding both places of one setting takes the newer one, as the game's import does.
                    if (now != path && Holds(now)) Ignore(path, IgnoreReason.NoEffectInGame, "the file also has this setting in its newer place, which is used");
                    else ReadSetting(path, now, p.Value);
                }
            }

            private bool Holds(string path)
            {
                int dot = path.IndexOf('.');
                return root[path[..dot]] is JObject group && group.ContainsKey(path[(dot + 1)..]);
            }

            // path is the setting's place in the file, now the place the game keeps it.
            private void ReadSetting(string path, string now, JToken token)
            {
                switch (now)
                {
                    case "audio.masterVolume":
                        if (Number(path, token, 0, 100, out double master))
                        {
                            double slider = MasterSliderFor(master, out double shortfall);
                            plan.MasterVolume = slider;
                            Volume(path, master, slider, shortfall);
                        }
                        break;
                    case "audio.musicVolume":
                        if (Number(path, token, 0, 100, out double music)) { plan.MusicVolume = ChannelSliderFor(music); Volume(path, music, plan.MusicVolume.Value); }
                        break;
                    case "audio.hitsoundVolume":
                        if (Number(path, token, 0, 100, out double hitsounds)) { plan.HitsoundVolume = ChannelSliderFor(hitsounds); Volume(path, hitsounds, plan.HitsoundVolume.Value); }
                        break;
                    case "audio.buttonVolume":
                        if (Number(path, token, 0, 100, out double buttons)) { plan.ButtonVolume = ChannelSliderFor(buttons); Volume(path, buttons, plan.ButtonVolume.Value); }
                        break;

                    case "keyboard.size":
                        KeyScale(path, token, v => plan.KeySize = v);
                        break;
                    case "keyboard.spacing":
                        if (KeyScale(path, token, v => plan.KeySpacing = v)) rtKeySpacing = token.Value<double>();
                        break;
                    case "keyboard.rowSpacing":
                        KeyScale(path, token, v => plan.RowSpacing = v);
                        break;
                    case "keyboard.offsetX":
                        if (Number(path, token, -4, 4, out double x)) { pitchesX = x; Applied(path); }
                        break;
                    case "keyboard.offsetY":
                        if (Number(path, token, -4, 4, out double y)) { pitchesY = y; Applied(path); }
                        break;
                    case "keyboard.split":
                        if (Number(path, token, 0, 5, out double split))
                        {
                            plan.Split = (float)split;
                            Applied(path, "measured in key widths");
                        }
                        break;
                    case "keyboard.rowOffsets":
                        ReadRowOffsets(path, token);
                        break;
                    case "keyboard.layout":
                        if (token.Type == JTokenType.String) { layoutId = token.Value<string>(); Applied(path); }
                        else Invalid(path, Damaged);
                        break;

                    case "visual.approachRate":
                        if (Number(path, token, 0.2, 10, out double approach)) { plan.ApproachTimeMs = Seconds(path, approach); }
                        break;
                    case "visual.reverseApproachCircles":
                        if (Bool(path, token, out bool reverse)) { plan.ReverseApproachCircles = reverse; Applied(path); }
                        break;
                    case "visual.particlesEnabled":
                        if (Bool(path, token, out bool particles)) { plan.ParticlesEnabled = particles; Applied(path); }
                        break;
                    case "visual.keyPressAnimation":
                        if (Bool(path, token, out bool animation)) { plan.KeyPressAnimation = animation; Applied(path); }
                        break;
                    case "visual.keyPressGlowIntensity":
                        if (Number(path, token, 0, 100, out double pressGlow)) { plan.KeyPressGlowIntensity = (float)pressGlow; Applied(path); }
                        break;
                    case "visual.hitGlowIntensity":
                        if (Number(path, token, 0, 100, out double hitGlow)) { plan.HitGlowIntensity = (float)hitGlow; Applied(path); }
                        break;
                    case "visual.shapeType":
                        if (Option(path, token, RtSettingsSchema.ShapeTypes, out string shape)) { plan.ShapeType = shape; Applied(path); }
                        break;
                    case "visual.appearingKeysOpacity":
                        if (Number(path, token, 0, 1, out double opacity))
                        {
                            plan.NoteOpacity = (float)(opacity * 100.0);
                            Converted(path, $"{Fmt(opacity)} -> {Fmt(opacity * 100.0)}%");
                        }
                        break;
                    case "visual.noteFadeDuration":
                        if (Number(path, token, 0, 1, out double fadeOut)) plan.NoteFadeOutMs = Seconds(path, fadeOut);
                        break;
                    case "visual.noteFadeInDuration":
                        if (Number(path, token, 0, 10, out double fadeIn)) plan.NoteFadeInMs = Seconds(path, fadeIn);
                        break;
                    case "visual.typingFadeDuration":
                        if (Number(path, token, 0, 2, out double typingFade)) plan.TypingFadeMs = Seconds(path, typingFade);
                        break;
                    case "visual.approachCircleStartScale":
                        if (Number(path, token, 1, 30, out double startScale)) { plan.ApproachStartScale = (float)startScale; Applied(path); }
                        break;
                    case "visual.mixedApproach":
                        if (Bool(path, token, out bool mixed)) { rtMixed = mixed; Applied(path); }
                        break;
                    case "visual.combinedApproach":
                        if (Bool(path, token, out bool combined)) { rtCombined = combined; combinedPath = path; Applied(path); }
                        break;
                    case "visual.hiddenApproach":
                        if (Bool(path, token, out bool hidden)) { plan.HiddenApproach = hidden; Applied(path); }
                        break;
                    case "visual.hiddenFadePoint":
                        if (Number(path, token, 0.1, 1, out double fadePoint)) { plan.HiddenFadePoint = (float)fadePoint; Applied(path); }
                        break;
                    case "visual.approachEasing":
                        if (Option(path, token, RtSettingsSchema.ApproachEasings, out string easing)) { plan.ApproachEasing = ApproachGeometry.ParseEasing(easing); Applied(path); }
                        break;
                    case "visual.hidePerfectJudgments":
                        if (Bool(path, token, out bool hidePerfect)) { plan.HidePerfectJudgments = hidePerfect; Applied(path); }
                        break;

                    case "game.initialDelay":
                        if (Number(path, token, 0, 3, out double initialDelay)) plan.InitialDelayMs = Seconds(path, initialDelay);
                        break;
                    case "game.retryDelay":
                        if (Number(path, token, 0, 3, out double retryDelay)) plan.RetryDelayMs = Seconds(path, retryDelay);
                        break;
                    case "game.customODEnabled":
                        if (Bool(path, token, out bool odEnabled)) { plan.OdOverrideEnabled = odEnabled; Applied(path); }
                        break;
                    case "mods.customOD":
                        ReadCustomOd(path, token);
                        break;

                    case "timing.audioOffset":
                        if (Number(path, token, -1000, 1000, out double audioOffset)) plan.AudioOffsetMs = Milliseconds(path, audioOffset);
                        break;
                    case "timing.visualOffset":
                        if (Number(path, token, -1000, 1000, out double visualOffset)) plan.VisualOffsetMs = Milliseconds(path, visualOffset);
                        break;
                    case "timing.releaseOffset":
                        // A file with the setting in its older place comes from a game whose range ends at 100 ms; the newer place's ends at 50.
                        if (Number(path, token, 0, path == now ? 50 : 100, out double releaseOffset)) plan.ReleaseOffsetMs = Milliseconds(path, releaseOffset);
                        break;

                    case "ui.urBarScale":
                        if (Number(path, token, 0, 2, out double urBar)) { plan.UrBarScale = (float)urBar; urBarPath = path; Applied(path); }
                        break;
                    case "ui.showCapsLockIndicator":
                        if (Bool(path, token, out bool capsLock)) { plan.ShowCapsLockIndicator = capsLock; Applied(path); }
                        break;
                    case "ui.themeAccent":
                        ReadThemeAccent(path, token);
                        break;
                    case "ui.theme":
                        ReadNamedTheme(path, token);
                        break;

                    case "background.backgroundImageOpacity":
                        if (Number(path, token, 0, 1, out double imageOpacity))
                        {
                            double dim = (1.0 - imageOpacity) * 100.0;
                            plan.BackgroundDim = dim;
                            Converted(path, $"{Fmt(imageOpacity * 100.0)}% visible -> {Fmt(dim)}% dimmed");
                        }
                        break;
                    case "background.color":
                        ReadBackgroundColour(path, token);
                        break;

                    case "keybinds.freeTyping":
                        ReadFreeTypingKey(path, token);
                        break;

                    default:
                        IgnoreKey(path, now);
                        break;
                }
            }

            // The accent an export carries whether or not the player chose one is left alone, so OpenRT keeps its own.
            private void ReadThemeAccent(string path, JToken token)
            {
                if (!Colour(path, token, out string hex)) return;
                if (hex == RtSettingsSchema.DefaultThemeAccent)
                {
                    Ignore(path, IgnoreReason.NoEffectInGame, "this is the game's standard accent, so your accent color stays");
                    return;
                }
                plan.AccentColour = hex[..7];
                Converted(path, $"{hex[..7]} -> your accent color, for the menus and the built-in skins");
            }

            // Older files name one of the game's themes, which the game reads as that theme's background and accent.
            private void ReadNamedTheme(string path, JToken token)
            {
                if (Holds("ui.themeAccent") || Holds("ui.themeBackground"))
                {
                    Ignore(path, IgnoreReason.NoEffectInGame, "the file also has the theme's colors, which are used");
                    return;
                }
                if (token.Type != JTokenType.String)
                {
                    Invalid(path, Damaged);
                    return;
                }
                string theme = token.Value<string>()!;
                if (!RtSettingsSchema.ThemeAccents.TryGetValue(theme, out string? accent))
                {
                    Ignore(path, IgnoreReason.Unknown, "the game has no theme of this name");
                }
                else if (accent == RtSettingsSchema.DefaultThemeAccent)
                {
                    Ignore(path, IgnoreReason.NoEffectInGame, "this is the game's standard theme, so your accent color stays");
                }
                else
                {
                    plan.AccentColour = accent;
                    Converted(path, $"{theme} -> your accent color {accent}; OpenRT has no themed backgrounds");
                }
            }

            private void ReadBackgroundColour(string path, JToken token)
            {
                if (!Colour(path, token, out string hex)) return;
                // The background colour is opaque: a game colour with an opacity part keeps only its red, green and blue.
                plan.BackgroundColour = hex[..7];
                if (hex.Length > 7) Converted(path, $"{hex} -> {hex[..7]} (the background color cannot be see-through)");
                else Applied(path);
            }

            // At or below -40 dB (1%) Rhythm Typer's level has no slider position: OpenRT's bottom is silence, not -40 dB.
            private void Volume(string path, double rt, double slider, double shortfallDb = 0)
            {
                string level = SliderLevel(slider);
                if (slider == rt && shortfallDb == 0) Applied(path);
                else if (slider == 0 && rt > 0) Converted(path, $"{Fmt(rt)} -> {level} (silent: too quiet for OpenRT's volume slider)");
                else if (shortfallDb > 0) Converted(path, $"{Fmt(rt)} -> {level} (capped at the top of the slider, so OpenRT is {QuieterBy(shortfallDb)} dB quieter than Rhythm Typer)");
                else Converted(path, $"{Fmt(rt)} -> {level} (same loudness on OpenRT's volume slider)");
            }

            // To a tenth of a decibel, and at least 0.1, so a small but real shortfall never reads "0 dB quieter".
            private static string QuieterBy(double shortfallDb) =>
                Math.Max(0.1, Math.Round(shortfallDb, 1)).ToString("0.#", CultureInfo.InvariantCulture);

            // The slider position as the Audio settings label it ("95%"; only silence is "0%"), so the report names the number
            // the player will see. It gives the text SettingsLabels.Volume gives; RtSettingsImportTests checks that the two
            // agree.
            private static string SliderLevel(double slider) =>
                slider <= 0.0 ? "0%" : $"{Math.Max(1.0, Math.Round(slider)).ToString("0", CultureInfo.InvariantCulture)}%";

            private bool KeyScale(string path, JToken token, Action<float> assign)
            {
                if (!Number(path, token, 0.1, 2.0, out double value)) return false;
                float wanted = (float)value;
                float used = Math.Clamp(wanted, RtImportLimits.KeyScaleMin, RtImportLimits.KeyScaleMax);
                assign(used);
                if (used == wanted) Applied(path);
                else Converted(path, $"{Fmt(value)} -> {Fmt(used)} (the smallest OpenRT allows)");
                return true;
            }

            private void ReadRowOffsets(string path, JToken token)
            {
                if (token is not JArray array)
                {
                    Invalid(path, Damaged);
                    return;
                }
                if (array.Count < 3 || array.Take(3).Any(t => t.Type is not (JTokenType.Integer or JTokenType.Float)))
                {
                    Invalid(path, "needs three numbers, one for each letter row");
                    return;
                }
                plan.RowOffsets = array.Take(3).Select(t => (float)t.Value<double>()).ToArray();
                Applied(path, "saved with the skin");
            }

            // The game drops a custom OD outside 0 to 11; the OD override holds the nearest limit instead, and steps by a tenth.
            private void ReadCustomOd(string path, JToken token)
            {
                if (token.Type is not (JTokenType.Integer or JTokenType.Float))
                {
                    Invalid(path, Damaged);
                    return;
                }
                double raw = token.Value<double>();
                if (double.IsNaN(raw))
                {
                    Invalid(path, Damaged);
                    return;
                }

                double value = OdOverrideMod.Normalize(raw);
                plan.OdOverride = value;
                if (value == raw) Applied(path);
                else if (raw < OdOverrideMod.Min || raw > OdOverrideMod.Max)
                    Converted(path, $"{Fmt(raw)} is outside {Fmt(OdOverrideMod.Min)} to {Fmt(OdOverrideMod.Max)} -> {Fmt(value)}");
                else
                    Converted(path, $"{Fmt(raw)} -> {Fmt(value)} (custom OD moves in steps of {Fmt(OdOverrideMod.Step)})");
            }

            // The game stores the browser's KeyboardEvent.key. A key OpenRT cannot name or does not let the player bind leaves the
            // setting as it is, and the report says why.
            private void ReadFreeTypingKey(string path, JToken token)
            {
                if (token.Type != JTokenType.String)
                {
                    Invalid(path, Damaged);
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

            private void ReadLayouts(string name, JObject group)
            {
                foreach (var p in group.Properties())
                {
                    string path = $"{name}.{p.Name}";
                    if (p.Name != "customLayouts")
                    {
                        IgnoreKey(path, path);
                        continue;
                    }
                    if (p.Value is not JObject table)
                    {
                        Invalid(path, Damaged);
                        continue;
                    }
                    foreach (var entry in table.Properties()) ReadCustomLayout($"{path}.{entry.Name}", entry.Name, entry.Value);
                }
            }

            private void ReadCustomLayout(string path, string id, JToken token)
            {
                if (!id.StartsWith(KeyboardLayouts.CustomIdPrefix, StringComparison.Ordinal))
                {
                    Invalid(path, Damaged);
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
                    Invalid(path, "this layout cannot be used: it needs three rows of ten different letters, each with a label");
                    return;
                }

                customLayouts[id] = record;
                var changes = new List<string>();
                if (blanks > 0) changes.Add($"{blanks} empty labels read as blank keys");
                // OpenRT's layouts hold the letter rows only.
                if (token is JObject written && (written.ContainsKey("numberRow") || written.ContainsKey("numberDisplayRow")))
                    changes.Add("added without its own number row, so the number keys keep their digits");
                if (changes.Count > 0) Converted(path, string.Join("; ", changes));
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
                            else Invalid(path, Damaged);
                            break;
                        case "customColors":
                            colours = p;
                            break;
                        default:
                            IgnoreKey(path, path);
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
                        else Add(path, ImportOutcome.Missing, null, "the file names no skin");
                    }
                    else
                    {
                        Ignore(path, IgnoreReason.NoEffectInGame, "only used with a skin file you added to Rhythm Typer");
                    }
                }

                // The type is known now, and it decides whether the key colours are read.
                if (colours != null)
                {
                    if (colours.Value is JObject table) ReadCustomColours($"{name}.{colours.Name}", table);
                    else Invalid($"{name}.{colours.Name}", Damaged);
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
                                Ignore(entryPath, IgnoreReason.Unknown, "Rhythm Typer has no color of this name");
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
                        Invalid(path, Damaged);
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
                Ignore(path, IgnoreReason.NoEffectInGame, "Rhythm Typer's standard value, so the typing box keeps following OpenRT's theme");

            private void ReadSkinColour(string path, string key, JToken token, JObject into)
            {
                if (key == "keyLabelEnabled")
                {
                    if (Bool(path, token, out bool enabled)) { into[key] = enabled; Applied(path); }
                }
                else if (SkinNumberKeys.TryGetValue(key, out var range))
                {
                    if (token.Type is not (JTokenType.Integer or JTokenType.Float) || double.IsNaN(token.Value<double>()))
                    {
                        Invalid(path, Damaged);
                        return;
                    }
                    // The game gives its custom colours no range, so a value OpenRT cannot draw is moved into OpenRT's.
                    double value = token.Value<double>();
                    double used = Math.Clamp(value, range.Min, range.Max);
                    into[key] = used;
                    if (key == "keyLabelSize") into["labelSize"] = used;
                    if (used == value) Applied(path);
                    else Converted(path, $"{Fmt(value)} -> {Fmt(used)} (OpenRT's range is {Fmt(range.Min)} to {Fmt(range.Max)})");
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
                    Invalid(path, Damaged);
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
                            Invalid(entryPath, Damaged);
                            continue;
                        }
                        string text = p.Value.Value<string>() ?? "";
                        var mode = RelativeSnapModes.Parse(text);
                        plan.SnapMode = mode;
                        string canonical = RelativeSnapModes.Format(mode);
                        if (text == canonical) Applied(entryPath);
                        else Converted(entryPath, $"{text} -> {canonical} (Rhythm Typer counts a mode it does not know as {canonical})");
                    }
                    else if (RtSettingsSchema.IgnoredCustomColours.TryGetValue(p.Name, out var skipped))
                    {
                        Ignore(entryPath, skipped.Reason, skipped.Note);
                    }
                    else if (p.Name == "default" || (p.Name.Length > 0 && p.Name.All(char.IsAsciiDigit)))
                    {
                        // The game's own table lists a "default" entry, but its colour lookup never reads it.
                        Ignore(entryPath, IgnoreReason.NoEffectInGame, "Rhythm Typer only colors 1/1, 1/2, 1/3, 1/4, 1/6, 1/8, 1/12 and 1/16 notes");
                    }
                    else
                    {
                        Ignore(entryPath, IgnoreReason.Unknown, "Rhythm Typer has no snap color of this name");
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
                    Replace(combinedPath!, ImportOutcome.Converted, "on -> off (only one of mixed and combined can be on; mixed stays on)");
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
                        const string held = "kept on your current skin until the game restarts";
                        if (found.Outcome == ImportOutcome.Applied) Replace(path, ImportOutcome.Applied, held);
                        else if (found.Outcome == ImportOutcome.Converted) Replace(path, ImportOutcome.Converted, $"{found.Detail}, {held}");
                    }
                }

                // Only a skin file carries the row offsets across restarts; without a new skin they live on the skin in use.
                if (plan.RowOffsets != null && plan.NewSkin == null)
                    Replace("keyboard.rowOffsets", ImportOutcome.Applied, "kept on your current skin until the game restarts");
                if (plan.UrBarScale != null && plan.NewSkin == null)
                    Replace(urBarPath!, ImportOutcome.Applied, "kept on your current skin until the game restarts");
            }

            private float Offset(string path, double pitches, double spacing)
            {
                double pixels = pitches * KeyPitchPixels * spacing;
                float used = Math.Clamp((float)pixels, RtImportLimits.OffsetMin, RtImportLimits.OffsetMax);
                string clamp = used == (float)pixels ? "" : $" (kept within OpenRT's {Fmt(RtImportLimits.OffsetMin)} to {Fmt(RtImportLimits.OffsetMax)} px)";
                Replace(path, ImportOutcome.Converted, $"{Fmt(pitches)} key widths -> {Fmt(used)} px{clamp}");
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
                    else Replace(path, ImportOutcome.Missing, "the file does not hold this layout, so your layout stays");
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
                    Replace("skin.activeSkinType", ImportOutcome.Converted, $"default -> the skin \"{DefaultSkinName}\", built from Rhythm Typer's default key colors because OpenRT has no copy of that skin");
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
                ["holdNoteColor"] = "#FFFFFF",
                ["holdNoteBorderColor"] = "#FFFFFF",
                ["holdNoteActiveColor"] = "#94BDFF",
                ["holdNoteOpacity"] = 0.5,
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
                ["holdNoteOpacity"] = 0.5,
            };

            // ---- value readers ------------------------------------------------------------------------------------

            private bool Number(string path, JToken token, double min, double max, out double value)
            {
                value = 0;
                if (token.Type is not (JTokenType.Integer or JTokenType.Float))
                {
                    Invalid(path, Damaged);
                    return false;
                }
                value = token.Value<double>();
                if (double.IsNaN(value) || value < min || value > max)
                {
                    Invalid(path, $"{Fmt(value)} is outside {Fmt(min)} to {Fmt(max)}, so your setting stays");
                    return false;
                }
                return true;
            }

            private bool Bool(string path, JToken token, out bool value)
            {
                value = false;
                if (token.Type != JTokenType.Boolean)
                {
                    Invalid(path, Damaged);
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
                    Invalid(path, Damaged);
                    return false;
                }
                value = token.Value<string>() ?? "";
                if (!options.Contains(value, StringComparer.Ordinal))
                {
                    Invalid(path, $"Rhythm Typer has no choice called {value}, so your setting stays");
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
                        Invalid(path, DamagedColour);
                        return false;
                    }
                    double a = 1.0;
                    if (channels["a"] != null && !Channel(channels["a"], 0, 1, out a))
                    {
                        Invalid(path, DamagedColour);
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

                Invalid(path, DamagedColour);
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

            private void IgnoreKey(string path, string now)
            {
                if (RtSettingsSchema.Ignored.TryGetValue(now, out var skipped)) Ignore(path, skipped.Reason, skipped.Note);
                else Ignore(path, IgnoreReason.Unknown, RtSettingsSchema.UnknownName);
            }

            private void Replace(string path, ImportOutcome outcome, string detail, IgnoreReason? reason = null)
            {
                int index = entries.FindIndex(e => e.Path == path);
                var entry = new ImportReportEntry(path, outcome, reason, detail);
                if (index >= 0) entries[index] = entry;
                else entries.Add(entry);
            }

            private static string Fmt(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);
        }
    }
}
