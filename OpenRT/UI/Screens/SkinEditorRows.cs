using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using static OpenRT.UI.Kit.KitControls;

namespace OpenRT.UI.Screens
{
    /// <summary>A toggle that reads and writes its value through functions, for settings that live in a skin rather than in a bindable.</summary>
    internal sealed class StateToggleRow : SettingRow
    {
        private readonly Func<bool> get;
        private readonly Action<bool> set;

        public StateToggleRow(string label, Func<bool> get, Action<bool> set, Func<bool>? enabled = null, string description = "")
            : base(label, description, enabled)
        {
            this.get = get;
            this.set = set;
        }

        public override Control Display() => new ToggleControl(get());

        public override void Activate() => set(!get());
    }

    /// <summary>A colour edited as hex text: the row shows the colour, and <see cref="TryApply"/> sets it from typed text.</summary>
    internal sealed class ColourFieldRow : SettingRow
    {
        private readonly Func<Colour4> get;
        private readonly Action<Colour4> set;
        private readonly Func<string?>? note;

        /// <param name="note">A remark shown under the row while it is not null.</param>
        public ColourFieldRow(Func<string> label, Func<Colour4> get, Action<Colour4> set, Func<bool>? enabled = null, Func<string>? describe = null,
            Func<string?>? note = null)
            : base(label, () => "", enabled, describe)
        {
            this.get = get;
            this.set = set;
            this.note = note;
        }

        public ColourFieldRow(string label, Func<Colour4> get, Action<Colour4> set, Func<bool>? enabled = null, Func<string>? describe = null,
            Func<string?>? note = null)
            : this(() => label, get, set, enabled, describe, note)
        {
        }

        /// <summary>The colour as "#RRGGBB".</summary>
        public string Hex => HexColour.Format(get());

        /// <summary>Sets the colour from <paramref name="text"/> when it is a complete hex colour; returns whether it was.</summary>
        public bool TryApply(string text)
        {
            if (!HexColour.TryParse(text, out var colour)) return false;
            set(colour);
            return true;
        }

        public override Control Display() => new ColourControl(Hex, Note: note?.Invoke() is { } text ? new FieldNote(text) : null);
    }

    /// <summary>A number or opacity slider whose description follows the skin: it says why the row is off, or what it applies to.</summary>
    internal sealed class DescribedSliderRow : SettingRow
    {
        private readonly SliderPart part;

        public DescribedSliderRow(string label, SliderPart part, Func<bool>? enabled = null, Func<string>? describe = null)
            : base(label, "", enabled, describe)
        {
            this.part = part;
        }

        public override Control Display()
        {
            var (fraction, text) = part.Display();
            return new SliderControl(fraction, text);
        }

        public override void Step(int direction, int partIndex = 0) => part.StepBy(direction);

        public override void SetFraction(int partIndex, float fraction) => part.SetFraction(fraction);

        public override int NumberCount => 1;

        public override INumberSource? NumberAt(int index) => index == 0 ? part : null;
    }

    /// <summary>A row with one button, whose text and description follow the skin; the caller decides what pressing it does.</summary>
    internal sealed class SwitchRow : SettingRow
    {
        private readonly Func<string> text;
        private readonly Action? run;

        public SwitchRow(string label, Func<string> describe, Func<string> text, Action? run)
            : base(label, "", describe: describe)
        {
            this.text = text;
            this.run = run;
        }

        public override Control Display() => new ButtonControl(text());

        public override void Activate() => run?.Invoke();
    }

    /// <summary>The snap colour table as a row of swatches; one swatch is chosen at a time and edited as hex text.</summary>
    internal sealed class SnapColoursRow : SettingRow
    {
        private readonly Func<IReadOnlyList<(string Divisor, string Hex)>> colours;
        private readonly Action<string, Colour4> change;

        /// <param name="colours">The table, one entry for each divisor of the beat, in the order it is shown.</param>
        /// <param name="change">Sets the colour of one divisor.</param>
        public SnapColoursRow(string label, Func<IReadOnlyList<(string Divisor, string Hex)>> colours, Action<string, Colour4> change,
            Func<bool>? enabled = null, string description = "")
            : base(label, description, enabled)
        {
            this.colours = colours;
            this.change = change;
        }

        /// <summary>The chosen swatch, an index into the table's divisors.</summary>
        public int Selected { get; set; }

        /// <summary>The chosen swatch's division as its label under the swatch shows it, such as "1/4".</summary>
        public string SelectedDivision => DivisionLabel(colours()[Selected].Divisor);

        private static string DivisionLabel(string divisor) => $"1/{divisor}";

        /// <summary>The chosen swatch's colour as hex text.</summary>
        public string Hex => colours()[Selected].Hex;

        /// <summary>Sets the chosen swatch's colour from <paramref name="text"/> when it is a complete hex colour; returns whether it was.</summary>
        public bool TryApply(string text)
        {
            if (!HexColour.TryParse(text, out var colour)) return false;
            change(colours()[Selected].Divisor, colour);
            return true;
        }

        /// <summary>Left and right on the keyboard move the choice along the swatches.</summary>
        public override void Step(int direction, int part = 0) => Selected = Math.Clamp(Selected + direction, 0, colours().Count - 1);

        /// <summary>The swatches without a mark: the screen marks <see cref="Selected"/> only while the row has the keyboard.</summary>
        public override Control Display() => new SwatchesControl(colours().Select(s => (DivisionLabel(s.Divisor), s.Hex)).ToList());
    }

    /// <summary>
    /// A file of the skin (a judgement image, a sound or a hitsound), shown by its name or "Default". Its list holds
    /// <see cref="KitControls.FileChoices"/>; a judgement image also has a scale, which the keyboard steps and a drag changes.
    /// </summary>
    internal sealed class FileRow : SettingRow
    {
        private readonly SkinEditSession session;
        private readonly Action<FileRow>? pick;

        /// <param name="name">The word the skin file holds the file under.</param>
        /// <param name="label">The words the row shows.</param>
        /// <param name="pick">Called when the player chooses a file: the caller shows the file picker and passes the result to <see cref="Receive"/>.</param>
        public FileRow(string name, string label, SkinEditSession session, SkinFileKind kind, Action<FileRow>? pick = null)
            : base(label, "")
        {
            Name = name;
            this.session = session;
            Kind = kind;
            this.pick = pick;
        }

        public string Name { get; }

        public SkinFileKind Kind { get; }

        public IReadOnlyList<string> Options => FileChoices;

        /// <summary>The file the row names now, or null for the game's default.</summary>
        public string? File => session.FileOf(Kind, Name);

        public void Select(int index)
        {
            if (index == 0) session.ClearFile(Kind, Name);
            else if (index == 1) pick?.Invoke(this);
        }

        /// <summary>Gives the row the file the player picked; it is copied into the skin's folder.</summary>
        public void Receive(string path) => session.ChooseFile(Kind, Name, path);

        private bool HasScale => Kind == SkinFileKind.Judgement && File != null;

        public override Control Display() =>
            new FileControl(File ?? DefaultFile,
                HasScale ? Texts.Common.FactorTimes(session.JudgementScale(Name).ToString("0.0", CultureInfo.InvariantCulture)) : null);

        public override void Step(int direction, int part = 0)
        {
            if (HasScale) session.SetJudgementScale(Name, session.JudgementScale(Name) + direction * SkinEditSession.JudgementScaleStep);
        }

        public override void SetFraction(int part, float fraction)
        {
            // Dragging snaps by the same rule as a typed scale, so a halfway drag and a halfway number land on the same step.
            var range = JudgementScaleSource.Range;
            if (HasScale) session.SetJudgementScale(Name, (float)range.Normalize(range.Min + fraction * (range.Max - range.Min)));
        }

        public override int NumberCount => HasScale ? 1 : 0;

        public override INumberSource? NumberAt(int index) => index == 0 && HasScale ? new JudgementScaleSource(session, Name) : null;
    }

    /// <summary>The scale of a judgement image as a number field edits it: the editor's own range and step, shown as "1.0×".</summary>
    internal sealed class JudgementScaleSource : INumberSource
    {
        internal static readonly NumberRange Range = new(SkinEditSession.MinJudgementScale, SkinEditSession.MaxJudgementScale, SkinEditSession.JudgementScaleStep);

        private readonly SkinEditSession session;
        private readonly string name;

        public JudgementScaleSource(SkinEditSession session, string name)
        {
            this.session = session;
            this.name = name;
        }

        public NumberEntry Entry => NumberEntry.Multiplier;

        public double Min => Range.Min;

        public double Max => Range.Max;

        public double Value => session.JudgementScale(name);

        public string Format(double value) => SettingsLabels.Multiplier(value, 1);

        public double Normalize(double raw) => Range.Normalize(raw);

        public void Set(double value) => session.SetJudgementScale(name, (float)value);

        public void StepBy(int steps) => Set(Normalize(Value + steps * Range.Step));
    }

    /// <summary>Follows a row of an editor whose rows are made again in other words.</summary>
    internal static class RewordedRows
    {
        /// <summary>
        /// The label in <paramref name="after"/> of the row labelled <paramref name="label"/> in <paramref name="before"/>,
        /// by its place; a label of no row (a tab or a button) stays as it is.
        /// </summary>
        public static string? SameRow(string? label, IReadOnlyList<string> before, IReadOnlyList<string> after)
        {
            for (int i = 0; label != null && i < before.Count && i < after.Count; i++)
            {
                if (before[i] == label) return after[i];
            }
            return label;
        }
    }

    /// <summary>The skin editor's rows, one list per page, each row bound to the skin it edits.</summary>
    internal static class SkinEditorCatalog
    {
        /// <summary>Opacity is edited in steps of a tenth, as the game's editor does.</summary>
        private const double OpacityStep = 0.1;

        private static string Percent(double fraction) => Texts.Common.PercentValue($"{Math.Round(Math.Clamp(fraction, 0.0, 1.0) * 100.0):0}");

        /// <summary>Why a control of the custom colors is off while the skin colors keys one by one.</summary>
        internal static string PerKeyOnlyReason => Texts.Skins.OwnColoursActive();

        /// <summary>Why a per-key control is off while the skin draws every key from one set of custom colors.</summary>
        internal static string CustomOnlyReason => Texts.Skins.SharedColoursActive();

        /// <summary>What a skin-wide color means for a skin that colors keys one by one: the keys with no color of their own take it.</summary>
        internal static string FallbackNote => Texts.Skins.ColourFallbackNote();

        /// <summary>What a skin row that overrides a player setting says: <paramref name="setting"/> is the setting's name in Settings.</summary>
        private static string Replaces(string setting) => Texts.Skins.SettingOverridden(setting);

        // The settings screen has no row of this name: the colour and the opacity both override the color of Simultaneous notes.
        private static string ReplacesSimultaneousColour => Texts.Skins.TogetherColourOverridden();

        // The session's names are the skin file's keys; a row shows its words and keeps the key.
        private static string PictureName(string name) => name switch
        {
            "perfect" => Texts.Skins.PictureBestHit(),
            "good" => Texts.Skins.PictureMiddleHit(),
            "ok" => Texts.Skins.PictureWeakHit(),
            "miss" => Texts.Skins.PictureNoteMissed(),
            "catch_miss" => Texts.Skins.PictureCatchFailed(),
            "caught" => Texts.Skins.PictureCatchSuccess(),
            _ => name
        };

        private static string SoundName(string name) => name switch
        {
            "hitsound" => Texts.Skins.SoundNoteHit(),
            "typesound" => Texts.Skins.SoundLetterTyped(),
            "correctsound" => Texts.Skins.SoundLetterRight(),
            "combobreak" => Texts.Skins.SoundComboLost(),
            "applause" => Texts.Skins.SoundSongCleared(),
            "failsound" => Texts.Skins.SoundSongFailed(),
            "buttonsound" => Texts.Skins.SoundMenuButton(),
            _ => name
        };

        private static bool IsCustom(SkinEditSession s) => s.Style == KeyStyle.Custom;

        // A control that edits a field of the skin-wide colors says so when the skin colors keys one by one, since keys with their own entry ignore it.
        private static string FallbackFor(SkinEditSession s) => IsCustom(s) ? "" : FallbackNote;

        private static ColourFieldRow Colour(string label, SkinEditSession s, SkinColourField field, Func<bool>? enabled = null, Func<string>? describe = null) =>
            new(label, () => s.Colour(field), c => s.SetColour(field, c), enabled, describe);

        private static DescribedSliderRow Opacity(string label, SkinEditSession s, SkinColourField field, bool disabledAtZero = false, Func<bool>? enabled = null, Func<string>? describe = null) =>
            new(label, new SliderPart(0, 1, OpacityStep, () => s.Colour(field).A, v => s.SetOpacity(field, (float)v),
                v => disabledAtZero && IsCustom(s) && v <= 0 ? Texts.Skins.PressedOpacityZero() : Percent(v), NumberEntry.FractionPercent, fieldFormat: Percent), enabled, describe);

        private static DescribedSliderRow Number(string label, double min, double max, Func<double> get, Action<double> set, Func<bool>? enabled = null) =>
            new(label, new SliderPart(min, max, 1, get, set, v => $"{v:0}", NumberEntry.Plain), enabled);

        private static ColourFieldRow KeyColour(string label, SkinEditSession s, KeyMap map, Func<bool>? enabled = null, Func<string>? describe = null) =>
            new(label, () => s.KeyColour(map), c => s.SetKeyColour(map, c), enabled, describe);

        /// <summary>What a typing row says while the skin sets nothing for it.</summary>
        internal static string FollowsThemeNote => Texts.Skins.ThemeFollowed();

        // The box as it draws now: the skin's keys over the theme's look. A row shows this, so an unset key shows the color the box has.
        private static TypingStyle TypingNow(SkinEditSession s, Func<UiColours> theme) => TypingStyle.Section(theme(), 0f, s.Skin.Colors);

        private static ColourFieldRow TypingColour(string label, SkinEditSession s, Func<UiColours> theme, TypingColourField field, Func<TypingStyle, Colour4> shown) =>
            new(label, () => shown(TypingNow(s, theme)),
                // The row edits red, green and blue; the opacity the box draws with now stays.
                c => s.SetTypingColour(field, new Colour4(c.R, c.G, c.B, shown(TypingNow(s, theme)).A)),
                describe: () => s.TypingColour(field) == null ? FollowsThemeNote : "");

        private static DescribedSliderRow TypingNumber(string label, double min, double max, Func<float?> own, Func<double> get, Action<double> change) =>
            new(label, new SliderPart(min, max, 1, get, change, v => $"{v:0}", NumberEntry.Plain), describe: () => own() == null ? FollowsThemeNote : "");

        // The interface colors a typing row shows before the editor has drawn a frame to take the real ones from.
        private static readonly UiColours DefaultTheme = new();

        /// <summary>
        /// The rows of <paramref name="page"/>; <paramref name="player"/> owns the settings the pages offer a second time (see
        /// <see cref="SettingAliases"/>), <paramref name="pick"/> is what a file row's "Choose file…" runs (null where no file
        /// can be picked) and <paramref name="switchStyle"/> what the Key look button runs (null where nothing can be switched).
        /// <paramref name="theme"/> gives the interface colors a typing row shows for a key the skin leaves unset (the default
        /// theme's when null).
        /// </summary>
        public static IReadOnlyList<SettingRow> Rows(EditorPage page, SkinEditSession s, SkinManager player, Action<FileRow>? pick = null, Action? switchStyle = null, Func<UiColours>? theme = null)
        {
            var colours = theme ?? (() => DefaultTheme);
            Func<string> perKeyOnly = () => IsCustom(s) ? "" : PerKeyOnlyReason;
            Func<string> customOnly = () => IsCustom(s) ? CustomOnlyReason : "";
            Func<string> fallback = () => FallbackFor(s);
            switch (page)
            {
                case EditorPage.KeySettings:
                    return new SettingRow[]
                    {
                        SettingAliases.KeyShape(player),
                        SettingAliases.KeySize(player),
                        SettingAliases.KeySpacing(player),
                        Colour(Texts.Skins.KeyColour(), s, SkinColourField.Key, () => IsCustom(s), perKeyOnly),
                        Opacity(Texts.Skins.KeyOpacity(), s, SkinColourField.Key, enabled: () => IsCustom(s), describe: perKeyOnly),
                        Colour(Texts.Skins.BorderColour(), s, SkinColourField.Border, describe: fallback),
                        Number(Texts.Skins.BorderThickness(), 0, 10, () => s.BorderThickness, v => s.SetBorderThickness((float)v)),
                        Colour(Texts.Skins.PressedColour(), s, SkinColourField.Pressed, describe: fallback),
                        Opacity(Texts.Skins.PressedOpacity(), s, SkinColourField.Pressed, disabledAtZero: true),
                        SettingAliases.UnpressedKeyOpacity(player),
                        new SwitchRow(Texts.Skins.KeyLook(),
                            () => IsCustom(s) ? Texts.Skins.KeyLookDescriptionShared() : Texts.Skins.KeyLookDescriptionOwn(),
                            () => IsCustom(s) ? Texts.Skins.UseOwnColours() : Texts.Skins.UseSharedColours(),
                            switchStyle)
                    };
                case EditorPage.LabelSettings:
                    return new SettingRow[]
                    {
                        new StateToggleRow(Texts.Skins.LabelsVisible(), () => s.LabelsShown, s.SetLabelsShown),
                        Colour(Texts.Skins.LabelColour(), s, SkinColourField.Label, () => s.LabelsShown, fallback),
                        SettingAliases.LabelSize(player, () => s.LabelsShown, v => s.SetLabelSize((float)v))
                    };
                case EditorPage.GameElements:
                    return new SettingRow[]
                    {
                        Number(Texts.Skins.NoteThickness(), 1, 20, () => s.NoteThickness, v => s.SetNoteThickness((float)v)),
                        Colour(Texts.Skins.TimingRingColour(), s, SkinColourField.Approach, () => !s.SnapColouring, fallback),
                        Colour(Texts.Skins.HoldFill(), s, SkinColourField.HoldNote, describe: fallback),
                        Colour(Texts.Skins.HoldActive(), s, SkinColourField.HoldNoteActive, describe: fallback),
                        new SliderRow(Texts.Skins.HoldOpacity(), "", new SliderPart(0, 1, OpacityStep, () => s.HoldOpacity, v => s.SetHoldOpacity((float)v), Percent, NumberEntry.FractionPercent)),
                        SettingAliases.KeyPressGlow(player),
                        SettingAliases.HitGlow(player),
                        SettingAliases.Particles(player)
                    };
                case EditorPage.ExtraNoteColoring:
                    string[] modes = { "nearest", "forward", "global" };
                    string[] names = { Texts.Common.BeatRoundingClosest(), Texts.Common.BeatRoundingFollowing(), Texts.Common.BeatRoundingSongGrid() };
                    return new SettingRow[]
                    {
                        new StateToggleRow(Texts.Skins.TogetherNotesSwitch(), () => s.SimultaneousNotes, s.SetSimultaneousNotes, description: Replaces(Texts.Settings.TogetherNoteColour())),
                        SettingAliases.IgnoreHolds(player, () => s.SimultaneousNotes),
                        Colour(Texts.Skins.TogetherNoteColour(), s, SkinColourField.Simultaneous, () => s.SimultaneousNotes, () => ReplacesSimultaneousColour),
                        Opacity(Texts.Skins.TogetherNoteOpacity(), s, SkinColourField.Simultaneous, enabled: () => s.SimultaneousNotes, describe: () => ReplacesSimultaneousColour),
                        new StateToggleRow(Texts.Skins.BeatColouringSwitch(), () => s.SnapColouring, s.SetSnapColouring, description: Replaces(Texts.Settings.BeatColouring())),
                        new DropdownRow(Texts.Skins.BeatRounding(), Replaces(Texts.Settings.BeatRounding()), () => names, () => Math.Max(0, Array.IndexOf(modes, s.SnapMode)), i => s.SetSnapMode(modes[i]), null, () => s.SnapColouring),
                        new SnapColoursRow(Texts.Skins.BeatColourList(), s.SnapColours, s.SetSnapColour, () => s.SnapColouring, Replaces(Texts.Settings.BeatColourList())),
                        new StateToggleRow(Texts.Skins.HoldBeatColouring(), () => s.HoldSnapColouring, s.SetHoldSnapColouring, () => s.SnapColouring, Replaces(Texts.Settings.HoldBeatColouring()))
                    };
                case EditorPage.Typing:
                    return new SettingRow[]
                    {
                        TypingNumber(Texts.Skins.TypingTextSize(), TypingSkinKeys.MinTextSize, TypingSkinKeys.MaxTextSize, () => s.TypingTextSize, () => TypingNow(s, colours).TextSize, v => s.SetTypingTextSize((float)v)),
                        TypingColour(Texts.Skins.TypingBoxColour(), s, colours, TypingColourField.Background, t => t.Background),
                        TypingColour(Texts.Skins.TypingBorderColour(), s, colours, TypingColourField.Border, t => t.Border),
                        TypingNumber(Texts.Skins.TypingPadding(), TypingSkinKeys.MinPadding, TypingSkinKeys.MaxPadding, () => s.TypingPadding, () => TypingNow(s, colours).Padding, v => s.SetTypingPadding((float)v)),
                        TypingColour(Texts.Skins.TypedColour(), s, colours, TypingColourField.Correct, t => t.Correct),
                        TypingColour(Texts.Skins.MistypedColour(), s, colours, TypingColourField.Incorrect, t => t.Incorrect),
                        TypingColour(Texts.Skins.CurrentLetterColour(), s, colours, TypingColourField.Current, t => t.Current),
                        TypingColour(Texts.Skins.PendingColour(), s, colours, TypingColourField.Pending, t => t.Pending),
                        TypingColour(Texts.Skins.CurrentLetterLight(), s, colours, TypingColourField.Glow, t => t.Glow),
                        TypingColour(Texts.Skins.TimebarColour(), s, colours, TypingColourField.TimeBar, t => t.TimeFill),
                        TypingColour(Texts.Skins.TimebarTrackColour(), s, colours, TypingColourField.TimeBarTrack, t => t.TimeTrack)
                    };
                case EditorPage.KeyColours:
                    return new SettingRow[]
                    {
                        KeyColour(Texts.Skins.OwnKeyFill(), s, KeyMap.Key, () => !IsCustom(s), customOnly),
                        KeyColour(Texts.Skins.OwnPressedFill(), s, KeyMap.Pressed, () => !IsCustom(s), customOnly),
                        KeyColour(Texts.Skins.OwnOutline(), s, KeyMap.Border, () => !IsCustom(s), customOnly),
                        KeyColour(Texts.Skins.OwnLetter(), s, KeyMap.Label, () => !IsCustom(s), customOnly),
                        KeyColour(Texts.Skins.OwnTimingRing(), s, KeyMap.Approach),
                        KeyColour(Texts.Skins.OwnHoldNote(), s, KeyMap.HoldNote),
                        KeyColour(Texts.Skins.OwnHeldNote(), s, KeyMap.HoldNoteHeld)
                    };
                case EditorPage.Judgements:
                    return SkinEditSession.JudgementNames.Select(name => (SettingRow)new FileRow(name, PictureName(name), s, SkinFileKind.Judgement, pick)).ToList();
                case EditorPage.Sounds:
                    return SkinEditSession.SoundNames.Select(name => (SettingRow)new FileRow(name, SoundName(name), s, SkinFileKind.Sound, pick)).ToList();
                case EditorPage.VsrgPlayfield:
                    string[] scrollIds = { "down", "up" };
                    string[] scrollNames = { Texts.Common.ScrollDown(), Texts.Common.ScrollUp() };
                    return new SettingRow[]
                    {
                        new DropdownRow(Texts.Skins.ScrollDirection(), Texts.Skins.ScrollDirectionDescription(), () => scrollNames,
                            () => Math.Max(0, Array.IndexOf(scrollIds, s.VsrgScrollDirection)), i => s.SetVsrgScrollDirection(scrollIds[i])),
                        new DescribedSliderRow(Texts.Skins.HitLinePosition(), new SliderPart(VsrgSkinData.MinReceptorPosition, VsrgSkinData.MaxReceptorPosition, 0.05,
                            () => s.VsrgReceptorPosition, v => s.SetVsrgReceptorPosition((float)v), Percent, NumberEntry.FractionPercent, fieldFormat: Percent),
                            describe: Texts.Skins.HitLinePositionDescription),
                        new DescribedSliderRow(Texts.Skins.LaneWidth(), new SliderPart(VsrgSkinData.MinColumnWidth, VsrgSkinData.MaxColumnWidth, 2,
                            () => s.VsrgColumnWidth, v => s.SetVsrgColumnWidth((float)v), v => $"{v:0}", NumberEntry.Plain)),
                        new DescribedSliderRow(Texts.Skins.LaneSpacing(), new SliderPart(VsrgSkinData.MinColumnSpacing, VsrgSkinData.MaxColumnSpacing, 1,
                            () => s.VsrgColumnSpacing, v => s.SetVsrgColumnSpacing((float)v), v => $"{v:0}", NumberEntry.Plain)),
                        new DescribedSliderRow(Texts.Skins.ScratchWidth(), new SliderPart(VsrgSkinData.MinScratchWidthMultiplier, VsrgSkinData.MaxScratchWidthMultiplier, 0.05,
                            () => s.VsrgScratchWidthMultiplier, v => s.SetVsrgScratchWidthMultiplier((float)v),
                            v => SettingsLabels.Multiplier(v, 2), NumberEntry.Multiplier)),
                        new ColourFieldRow(Texts.Skins.LaneBackground(), () => s.VsrgLaneBackground, s.SetVsrgLaneBackground),
                        new DescribedSliderRow(Texts.Skins.LaneBackgroundOpacity(), new SliderPart(0, 1, 0.05,
                            () => s.VsrgLaneBackground.A, v => s.SetVsrgLaneBackgroundOpacity((float)v), Percent, NumberEntry.FractionPercent, fieldFormat: Percent)),
                        new ColourFieldRow(Texts.Skins.DividerColour(), () => s.VsrgLaneDividerColor, s.SetVsrgLaneDividerColor),
                        Number(Texts.Skins.DividerWidth(), VsrgSkinData.MinLaneDividerWidth, VsrgSkinData.MaxLaneDividerWidth,
                            () => s.VsrgLaneDividerWidth, v => s.SetVsrgLaneDividerWidth((float)v))
                    };
                case EditorPage.VsrgLanes:
                    bool IsNineKeys() => s.VsrgActiveKeymodeKey == VsrgSkinData.ParseKeymodeLabel("9K");
                    string[] nineKeySets = { Texts.Skins.NineKeyColoursPms(), Texts.Skins.NineKeyColoursAlternating() };
                    return new SettingRow[]
                    {
                        new ColourFieldRow(Texts.Skins.LaneColour(), () => s.VsrgSelectedColumnColor, s.SetVsrgSelectedColumnColor,
                            describe: () =>
                            {
                                var km = s.VsrgActiveKeymodeKey;
                                bool isScratch = s.VsrgSelectedColumn < km.KeyCount && km.RoleOf(s.VsrgSelectedColumn) == OpenRT.Beatmaps.LaneRole.Scratch;
                                if (isScratch) return Texts.Skins.LaneColourDescriptionScratch(TextNames.Mode(km));
                                int normalNumber = 0;
                                for (int c = 0; c <= s.VsrgSelectedColumn && c < km.KeyCount; c++)
                                {
                                    if (km.RoleOf(c) != OpenRT.Beatmaps.LaneRole.Scratch) normalNumber++;
                                }
                                return Texts.Skins.LaneColourDescriptionLane(Math.Max(1, normalNumber), TextNames.Mode(km));
                            }),
                        new ColourFieldRow(Texts.Skins.ScratchColour(), () => s.VsrgScratchColor, s.SetVsrgScratchColor,
                            describe: Texts.Skins.ScratchColourDescription),
                        new SwitchRow(Texts.Skins.LaneColourSet(),
                            () => Texts.Skins.LaneColourSetDescription(TextNames.Mode(s.VsrgActiveKeymodeKey)),
                            Texts.Skins.ResetLaneColours,
                            s.ResetVsrgPalette),
                        new DropdownRow(() => Texts.Skins.NineKeyColours(), () => Texts.Skins.NineKeyColoursDescription(),
                            () => nineKeySets,
                            () => s.VsrgNineKeyColours is { } set ? (int)set : -1,
                            i => s.SetVsrgNineKeyColours((NineKeyColourSet)i),
                            fallback: Texts.Skins.NineKeyColoursOwn,
                            enabled: IsNineKeys,
                            describe: () => IsNineKeys() ? Texts.Skins.NineKeyColoursDescription() : Texts.Skins.NineKeyColoursUnavailable())
                    };
                case EditorPage.VsrgNotes:
                    string[] shapeIds = { "bar", "circle", "arrow", "diamond" };
                    string[] shapeNames =
                    {
                        Texts.Skins.NoteShapeBar(), Texts.Skins.NoteShapeCircle(), Texts.Skins.NoteShapeArrow(), Texts.Skins.NoteShapeDiamond()
                    };
                    ManiaNoteColouring?[] colourings = { null, ManiaNoteColouring.ByLane, ManiaNoteColouring.ByBeat };
                    string[] colouringNames = { Texts.Skins.ManiaNoteColoursFollowed(), Texts.Common.NoteColoursByLane(), Texts.Common.NoteColoursByBeat() };
                    return new SettingRow[]
                    {
                        new DropdownRow(Texts.Skins.NoteShape(), Texts.Skins.NoteShapeDescription(), () => shapeNames,
                            () => Math.Max(0, Array.IndexOf(shapeIds, s.VsrgNoteShape)), i => s.SetVsrgNoteShape(shapeIds[i])),
                        new DescribedSliderRow(Texts.Skins.NoteHeight(), new SliderPart(VsrgSkinData.MinNoteHeight, VsrgSkinData.MaxNoteHeight, 2,
                            () => s.VsrgNoteHeight, v => s.SetVsrgNoteHeight((float)v), v => $"{v:0}", NumberEntry.Plain)),
                        new DropdownRow(Texts.Skins.ManiaNoteColours(), "",
                            () => colouringNames,
                            () => Array.IndexOf(colourings, s.ManiaOwnColouring),
                            i => s.SetManiaNoteColouring(colourings[i]),
                            describe: () => s.ManiaOwnColouring == null ? "" : Replaces(Texts.Settings.ManiaNoteColours())),
                        new SnapColoursRow(Texts.Skins.ManiaBeatColourList(), s.ManiaBeatColours, s.SetManiaBeatColour,
                            () => s.ManiaOwnColouring == ManiaNoteColouring.ByBeat),
                        new ColourFieldRow(Texts.Skins.HitTargetColour(), () => s.VsrgReceptorColor, s.SetVsrgReceptorColor),
                        new ColourFieldRow(Texts.Skins.HeldTargetColour(), () => s.VsrgReceptorPressedColor, s.SetVsrgReceptorPressedColor),
                        new ColourFieldRow(Texts.Skins.HoldBodyColour(), () => s.VsrgHoldBodyColor, c => s.SetVsrgHoldBodyColor(c),
                            describe: () => s.HasCustomVsrgHoldBodyColor ? "" : Texts.Skins.HoldBodyColourDescription()),
                        new ColourFieldRow(Texts.Skins.HoldTailColour(), () => s.VsrgHoldTailColor, c => s.SetVsrgHoldTailColor(c),
                            describe: () => s.HasCustomVsrgHoldTailColor ? "" : Texts.Skins.HoldTailColourDescription()),
                        new ColourFieldRow(Texts.Skins.MineColour(), () => s.VsrgMineColor, s.SetVsrgMineColor),
                        new StateToggleRow(Texts.Skins.TargetFlash(), () => s.VsrgHitLightingEnabled, s.SetVsrgHitLightingEnabled,
                            description: Texts.Skins.TargetFlashDescription()),
                        new DescribedSliderRow(Texts.Skins.TargetFlashStrength(), new SliderPart(VsrgSkinData.MinHitLightingIntensity, VsrgSkinData.MaxHitLightingIntensity, 0.1,
                            () => s.VsrgHitLightingIntensity, v => s.SetVsrgHitLightingIntensity((float)v),
                            v => Texts.Common.PercentValue($"{Math.Round(v * 100.0):0}"), NumberEntry.FractionPercent,
                            fieldFormat: v => Texts.Common.PercentValue($"{Math.Round(v * 100.0):0}")),
                            enabled: () => s.VsrgHitLightingEnabled)
                    };
                default:
                    // Part by part, a row of the three sets for each: the order the table is drawn in.
                    return SkinEditSession.HitsoundParts
                        .SelectMany(part => SkinEditSession.HitsoundSets.Select(set => SkinEditSession.HitsoundKey(set, part)))
                        // A cell of the table is not named on screen, so its key also identifies its row.
                        .Select(key => (SettingRow)new FileRow(key, key, s, SkinFileKind.Hitsound, pick))
                        .ToList();
            }
        }
    }
}
