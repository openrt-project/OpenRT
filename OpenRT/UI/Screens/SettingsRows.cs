using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Framework.Bindables;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.UI.Kit;
using Veldrid;
using static OpenRT.UI.Kit.KitControls;

namespace OpenRT.UI.Screens
{
    /// <summary>Which gameplay mode(s) a settings section, heading, or row applies to.</summary>
    public enum SettingModeScope
    {
        Shared = 0,
        Typing = 1,
        Vsrg = 2
    }

    /// <summary>What an entry of a section's list is: a heading, or a row bound to a setting.</summary>
    internal abstract class CatalogEntry
    {
        public SettingModeScope Scope { get; internal set; } = SettingModeScope.Shared;
    }

    internal sealed class HeadingEntry : CatalogEntry
    {
        private readonly Func<string> text;

        public HeadingEntry(Func<string> text, SettingModeScope scope = SettingModeScope.Shared)
        {
            this.text = text;
            Scope = scope;
        }

        public HeadingEntry(string text, SettingModeScope scope = SettingModeScope.Shared)
            : this(() => text, scope)
        {
        }

        public string Text => text();
    }

    /// <summary>
    /// A row of the settings screen bound to a real setting: it shows the setting's current value as a control and changes
    /// the setting through the actions below. Rows are read and changed on the thread that owns the setting's bindable (the
    /// update thread for input; drawing only reads).
    /// </summary>
    internal abstract class SettingRow : CatalogEntry
    {
        // One record, so that a reader never pairs the words of one language with the list split from another.
        private sealed record Split(string Words, IReadOnlyList<string> Keywords);

        private readonly Func<bool>? enabled;
        private readonly Func<string>? describe;
        private readonly Func<string> label;
        private readonly Func<string> description;
        private volatile Split? split;

        // A row holds how to read its texts, never the words, so that it follows the words in use.
        protected SettingRow(Func<string> label, Func<string> description, Func<bool>? enabled = null, Func<string>? describe = null)
        {
            this.label = label;
            this.description = description;
            this.enabled = enabled;
            this.describe = describe;
        }

        protected SettingRow(string label, string description, Func<bool>? enabled = null, Func<string>? describe = null)
            : this(() => label, () => description, enabled, describe)
        {
        }

        /// <summary>The row's name; unique across the screen, so it also identifies the row.</summary>
        public string Label => label();

        public string Description => describe?.Invoke() ?? description();

        /// <summary>The row's search words as one text, separated by commas; null for a row without any.</summary>
        public Func<string>? SearchWords { get; init; }

        /// <summary>
        /// Words a search finds the row by besides its label, description and section name: lower case, at most
        /// <see cref="SettingsSearch.MaxKeywords"/>. They belong to the row, not to its label text, so a renamed row keeps them.
        /// </summary>
        public IReadOnlyList<string> Keywords
        {
            get
            {
                if (SearchWords is not { } read) return Array.Empty<string>();
                string words = read();
                var known = split;
                if (known == null || !ReferenceEquals(known.Words, words))
                    split = known = new Split(words, words.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
                return known.Keywords;
            }
        }

        /// <summary>False while the setting does not apply (it needs another setting on): the row is dimmed and ignores input.</summary>
        public bool Enabled => enabled?.Invoke() ?? true;

        /// <summary>The control with the setting's current value.</summary>
        public abstract Control Display();

        /// <summary>Left or right on the keyboard: a slider moves one step, a dropdown to the next or previous option. <paramref name="part"/> picks one of a row's sliders.</summary>
        public virtual void Step(int direction, int part = 0)
        {
        }

        /// <summary>Enter on the keyboard or a click: a toggle flips, a button runs. A dropdown is opened by the screen.</summary>
        public virtual void Activate()
        {
        }

        /// <summary>What <see cref="Activate"/> does, as the key hints say it beside Enter.</summary>
        public virtual string EnterHint => Texts.Common.OpenOrSwitch();

        /// <summary>A right-button press on the row's button; a key-binding row clears its key, any other row ignores it.</summary>
        public virtual void SecondaryActivate()
        {
        }

        /// <summary>Moves slider <paramref name="part"/> to <paramref name="fraction"/> of its range (a click or drag on its track).</summary>
        public virtual void SetFraction(int part, float fraction)
        {
        }

        /// <summary>How many of the row's numbers take typed entry: one for a slider, one per slider in a row of several, none otherwise.</summary>
        public virtual int NumberCount => 0;

        /// <summary>The number <paramref name="part"/> of the row, or null when the row has no such number.</summary>
        public virtual INumberSource? NumberAt(int part) => null;

        /// <summary>Called for every frame that shows the row's section, or a search that finds the row.</summary>
        public Action? Shown { get; init; }

        /// <summary>The row as the drawing code takes it, once for every frame.</summary>
        public Setting ToSetting()
        {
            Shown?.Invoke();
            return new Setting(Label, Description, Display(), Enabled);
        }
    }

    internal sealed class ToggleRow : SettingRow
    {
        private readonly Func<bool> get;
        private readonly Action toggle;

        public ToggleRow(Func<string> label, Func<string> description, BindableBool bindable, Func<bool>? enabled = null, Func<string>? describe = null)
            : this(label, description, () => bindable.Value, bindable.Toggle, enabled, describe)
        {
        }

        /// <summary>A switch over a state that is not a bindable (the OD override mod): <paramref name="get"/> reads it and <paramref name="toggle"/> flips it.</summary>
        public ToggleRow(Func<string> label, Func<string> description, Func<bool> get, Action toggle, Func<bool>? enabled = null, Func<string>? describe = null)
            : base(label, description, enabled, describe)
        {
            this.get = get;
            this.toggle = toggle;
        }

        public override Control Display() => new ToggleControl(get());

        public override void Activate()
        {
            MenuClick.Ask();
            toggle();
        }
    }

    /// <summary>A number with a range, a step and a text form, read and written as a double whatever the bindable's type.</summary>
    internal sealed class SliderPart : INumberSource
    {
        private readonly Func<double> get;
        private readonly Action<double> set;
        private readonly Func<double, string> fieldFormat;

        /// <param name="entry">How text typed into the slider's number field is read.</param>
        /// <param name="fieldFormat">The value as the number field words it; <paramref name="format"/> when null.</param>
        public SliderPart(double min, double max, double step, Func<double> get, Action<double> set, Func<double, string> format, NumberEntry entry,
            Func<double, string>? fieldFormat = null)
        {
            this.fieldFormat = fieldFormat ?? format;
            Min = min;
            Max = max;
            Step = step;
            this.get = get;
            this.set = set;
            Format = format;
            Entry = entry;
        }

        public double Min { get; }

        public double Max { get; }

        public double Step { get; }

        public Func<double, string> Format { get; }

        public NumberEntry Entry { get; }

        public double Value => get();

        public float Fraction => Max > Min ? (float)Math.Clamp((Value - Min) / (Max - Min), 0.0, 1.0) : 0f;

        public (float Fraction, string Text) Display() => (Fraction, Format(Value));

        // The field reads its text back as a number, so it never shows a word such as "Disabled" in place of a value.
        string INumberSource.Format(double value) => fieldFormat(value);

        /// <summary>Sets the nearest step to <paramref name="fraction"/> of the range.</summary>
        public void SetFraction(float fraction) => Set(Normalize(Min + Math.Clamp(fraction, 0f, 1f) * (Max - Min)));

        /// <summary>The value for <paramref name="raw"/> under the range's rule (see <see cref="NumberRange"/>), shared by dragging and typing.</summary>
        public double Normalize(double raw) => new NumberRange(Min, Max, Step).Normalize(raw);

        /// <summary>Stores <paramref name="value"/> clamped to the range.</summary>
        public void Set(double value) => Assign(value);

        /// <summary>Moves by <paramref name="direction"/> steps.</summary>
        public void StepBy(int direction) => Assign(Value + direction * (Step > 0 ? Step : (Max - Min) / 100.0));

        // Rounding to four decimals drops the float noise that repeated steps would otherwise store in the settings file.
        private void Assign(double value) => set(Math.Round(Math.Clamp(value, Min, Max), 4));

        /// <param name="alsoSet">Runs with every value the part stores, after the bindable holds it (a second place that must follow the setting).</param>
        public static SliderPart Of(BindableFloat bindable, Func<double, string> format, NumberEntry entry, Action<double>? alsoSet = null) =>
            new(bindable.MinValue, bindable.MaxValue, bindable.Precision, () => bindable.Value,
                v =>
                {
                    bindable.Value = (float)v;
                    alsoSet?.Invoke(bindable.Value);
                }, format, entry);

        /// <param name="fieldFormat">The value as the number field words it, when <paramref name="format"/> is a word in place of a number.</param>
        public static SliderPart Of(BindableInt bindable, Func<double, string> format, NumberEntry entry, Func<double, string>? fieldFormat = null) =>
            new(bindable.MinValue, bindable.MaxValue, Math.Max(1, bindable.Precision), () => bindable.Value, v => bindable.Value = (int)Math.Round(v), format, entry, fieldFormat);

        public static SliderPart Of(BindableDouble bindable, Func<double, string> format, NumberEntry entry, Func<double, string>? fieldFormat = null) =>
            new(bindable.MinValue, bindable.MaxValue, bindable.Precision > 0 ? bindable.Precision : 1.0, () => bindable.Value, v => bindable.Value = v, format, entry, fieldFormat);
    }

    internal sealed class SliderRow : SettingRow
    {
        private readonly SliderPart part;

        public SliderRow(Func<string> label, Func<string> description, SliderPart part, Func<bool>? enabled = null, Func<string>? describe = null)
            : base(label, description, enabled, describe)
        {
            this.part = part;
        }

        public SliderRow(string label, string description, SliderPart part, Func<bool>? enabled = null, Func<string>? describe = null)
            : this(() => label, () => description, part, enabled, describe)
        {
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

    /// <summary>Two or more small sliders in one row (the keyboard's X and Y offsets); the keyboard moves the first, Shift the second.</summary>
    internal sealed class MiniSlidersRow : SettingRow
    {
        private readonly IReadOnlyList<SliderPart> parts;

        public MiniSlidersRow(Func<string> label, Func<string> description, IReadOnlyList<SliderPart> parts, Func<bool>? enabled = null, Func<string>? describe = null)
            : base(label, description, enabled, describe)
        {
            this.parts = parts;
        }

        public MiniSlidersRow(string label, string description, IReadOnlyList<SliderPart> parts, Func<bool>? enabled = null, Func<string>? describe = null)
            : this(() => label, () => description, parts, enabled, describe)
        {
        }

        public override Control Display() => new MiniSlidersControl(parts.Select(p => p.Display()).ToList());

        public override void Step(int direction, int partIndex = 0) => parts[Math.Clamp(partIndex, 0, parts.Count - 1)].StepBy(direction);

        public override void SetFraction(int partIndex, float fraction) => parts[Math.Clamp(partIndex, 0, parts.Count - 1)].SetFraction(fraction);

        public override int NumberCount => parts.Count;

        public override INumberSource? NumberAt(int index) => index >= 0 && index < parts.Count ? parts[index] : null;
    }

    /// <summary>A choice among named options. Nothing here is invented: the options are read from the game each time.</summary>
    internal sealed class DropdownRow : SettingRow
    {
        private readonly Func<IReadOnlyList<string>> options;
        private readonly Func<int> selected;
        private readonly Action<int> select;
        private readonly Func<string>? fallback;
        private readonly Func<string?>? note;

        /// <param name="selected">The chosen option, or -1 when the setting's value is not among the options.</param>
        /// <param name="fallback">What to show when nothing is chosen.</param>
        /// <param name="note">A remark shown under the row while it is not null.</param>
        public DropdownRow(Func<string> label, Func<string> description, Func<IReadOnlyList<string>> options, Func<int> selected, Action<int> select,
            Func<string>? fallback = null, Func<bool>? enabled = null, Func<string>? describe = null, Func<string?>? note = null)
            : base(label, description, enabled, describe)
        {
            this.options = options;
            this.selected = selected;
            this.select = select;
            this.fallback = fallback;
            this.note = note;
        }

        public DropdownRow(string label, string description, Func<IReadOnlyList<string>> options, Func<int> selected, Action<int> select, Func<string>? fallback = null, Func<bool>? enabled = null,
            Func<string>? describe = null, Func<string?>? note = null)
            : this(() => label, () => description, options, selected, select, fallback, enabled, describe, note)
        {
        }

        public IReadOnlyList<string> Options => options();

        public int Selected => selected();

        public void Select(int index)
        {
            var list = Options;
            if (index >= 0 && index < list.Count) select(index);
        }

        public override Control Display() =>
            new DropdownControl(Options, Selected, fallback?.Invoke(), note?.Invoke() is { } text ? new FieldNote(text) : null);

        public override void Step(int direction, int partIndex = 0)
        {
            int count = Options.Count;
            if (count == 0) return;
            int current = Selected;
            Select(current < 0 ? 0 : Math.Clamp(current + direction, 0, count - 1));
        }

        /// <summary>A dropdown over every value of an enum bindable.</summary>
        public static DropdownRow ForEnum<T>(Func<string> label, Func<string> description, Bindable<T> bindable, Func<T, string> name,
            Func<string>? searchWords = null, SettingModeScope scope = SettingModeScope.Shared) where T : struct, Enum
        {
            var values = Enum.GetValues<T>();
            var labels = new TextBuilt<IReadOnlyList<string>>(() => SettingsLabels.EnumOptions(name));
            return new DropdownRow(label, description, () => labels.Value, () => Array.IndexOf(values, bindable.Value), i => bindable.Value = values[i])
            {
                Scope = scope,
                SearchWords = searchWords
            };
        }
    }

    /// <summary>A button in a row.</summary>
    internal sealed class ActionRow : SettingRow
    {
        private readonly Func<string> text;
        private readonly Action run;

        public ActionRow(Func<string> label, Func<string> description, Func<string> text, Action run, Func<string>? describe = null, Func<bool>? enabled = null)
            : base(label, description, enabled, describe)
        {
            this.text = text;
            this.run = run;
        }

        /// <summary>What the button does in fewer words than it shows, for the key hints; null where its own words are short.</summary>
        public Func<string>? ShortText { get; init; }

        public override string EnterHint => (ShortText ?? text)();

        public override Control Display() => new ButtonControl(text());

        public override void Activate()
        {
            if (MenuClick.AskIf(Enabled)) run();
        }
    }

    /// <summary>What a key offered to a waiting <see cref="KeyBindingRow"/> did.</summary>
    internal enum KeyCaptureResult
    {
        /// <summary>The key is now the binding and the row stopped waiting.</summary>
        Bound,

        /// <summary>The key was Esc: the row stopped waiting and kept its binding.</summary>
        Cancelled,

        /// <summary>The key was Backspace or Delete: the binding is None and the row stopped waiting.</summary>
        Cleared,

        /// <summary>A play uses the key: the row keeps waiting and shows <see cref="FreeTypingKeys.RefusedNote"/>.</summary>
        Refused
    }

    /// <summary>
    /// A key binding: a button that shows the bound key ("None" when unbound). Pressing it (or Enter on the row) makes the row
    /// wait for the next key, which becomes the binding unless <see cref="FreeTypingKeys.IsRefused"/>; Esc stops the wait,
    /// and Backspace, Delete or a right-click on the button clears the binding. While it waits the screen's key-capture input
    /// layer gives it every key.
    /// </summary>
    internal sealed class KeyBindingRow : SettingRow
    {
        /// <summary>What the button shows while the row waits for a key.</summary>
        public static string WaitingText => Texts.Settings.KeyWaiting();

        /// <summary>What the button shows while no key is bound.</summary>
        public static string NoneText => Texts.Settings.KeyUnbound();

        /// <summary>Remark shown when a player tries to clear a required primary lane key.</summary>
        public static string PrimaryLaneRequiredNote => Texts.Settings.LaneKeyRequired();

        // One immutable record, replaced whole, so the draw thread never reads a wait with another wait's remark. It holds how
        // to read the remark, so that the remark follows the words in use.
        private sealed record Capture(bool Waiting, Func<string>? Remark)
        {
            public static readonly Capture Idle = new(false, null);
        }

        private readonly Func<Key?> get;
        private readonly Action<Key?> set;
        private readonly Func<IKeyBindPolicy> policyFactory;
        private readonly bool allowClear;
        private volatile Capture capture = Capture.Idle;

        public KeyBindingRow(Func<string> label, Func<string> description, Bindable<Key?> binding, IKeyBindPolicy? policy = null)
            : this(label, description, () => binding.Value, k => binding.Value = k, () => policy ?? FreeTypingKeyBindPolicy.Instance, allowClear: true)
        {
        }

        public KeyBindingRow(Func<string> label, Func<string> description, Func<Key?> get, Action<Key?> set, Func<IKeyBindPolicy> policyFactory, bool allowClear = true)
            : base(label, description)
        {
            this.get = get;
            this.set = set;
            this.policyFactory = policyFactory;
            this.allowClear = allowClear;
        }

        /// <summary>Whether the row waits for the next key to bind.</summary>
        public bool IsWaiting => capture.Waiting;

        /// <summary>The remark shown after the last refused key of this wait, or null.</summary>
        public string? Note => capture.Remark?.Invoke();

        /// <summary>
        /// The text of the button: <see cref="WaitingText"/>, the bound key's name, or <see cref="NoneText"/> (also for a saved key the
        /// policy refuses, which is no binding).
        /// </summary>
        public string ButtonText => capture.Waiting ? WaitingText : get() is { } key && policyFactory().IsBindable(key, out _) ? FreeTypingKeys.NameOf(key) : NoneText;

        public override Control Display() =>
            new KeyBindingControl(ButtonText, capture.Waiting, capture.Remark is { } remark ? new FieldNote(remark) : null);

        /// <summary>Enter on the row or a click on its button: starts the wait, or stops it when it is already waiting.</summary>
        public override void Activate()
        {
            MenuClick.Ask();
            if (capture.Waiting) Cancel();
            else Begin();
        }

        /// <summary>Starts waiting for the key to bind.</summary>
        public void Begin() => capture = new Capture(true, null);

        /// <summary>Stops waiting and keeps the binding.</summary>
        public void Cancel() => capture = Capture.Idle;

        /// <summary>A right-click on the button: the binding is None (when clearable) and the wait, if any, stops.</summary>
        public override void SecondaryActivate()
        {
            MenuClick.AskIf(capture.Waiting || (allowClear && get() != null));
            if (allowClear) set(null);
            Cancel();
        }

        /// <summary>
        /// The key pressed while the row waits: Esc stops the wait; clear keys clear clearable bindings; a key refused by
        /// the policy keeps the row waiting with a remark; any other key becomes the binding.
        /// </summary>
        public KeyCaptureResult Offer(Key key)
        {
            if (key == Key.Escape)
            {
                MenuClick.Ask();
                Cancel();
                return KeyCaptureResult.Cancelled;
            }
            IKeyBindPolicy policy = policyFactory();
            if (policy.IsClearKey(key))
            {
                if (!allowClear)
                {
                    capture = new Capture(true, () => PrimaryLaneRequiredNote);
                    return KeyCaptureResult.Refused;
                }
                SecondaryActivate();
                return KeyCaptureResult.Cleared;
            }
            if (!policy.IsBindable(key, out _))
            {
                // The policy is asked again for its reason whenever the remark is read.
                capture = new Capture(true, () =>
                {
                    policy.IsBindable(key, out string? reason);
                    return reason ?? FreeTypingKeys.RefusedNote;
                });
                return KeyCaptureResult.Refused;
            }
            MenuClick.Ask();
            set(key);
            Cancel();
            return KeyCaptureResult.Bound;
        }
    }

    /// <summary>A toggle that also shows the colour it applies.</summary>
    internal sealed class ToggleSwatchRow : SettingRow
    {
        private readonly BindableBool bindable;
        private readonly Bindable<string> colour;

        public ToggleSwatchRow(Func<string> label, Func<string> description, BindableBool bindable, Bindable<string> colour)
            : base(label, description)
        {
            this.bindable = bindable;
            this.colour = colour;
        }

        public override Control Display() => new ToggleSwatchControl(bindable.Value, colour.Value);

        public override void Activate()
        {
            MenuClick.Ask();
            bindable.Toggle();
        }
    }

    /// <summary>A single-line text setting shown as a text field with an optional placeholder when blank.</summary>
    internal sealed class TextFieldRow : SettingRow
    {
        private readonly Bindable<string> bindable;
        private readonly Func<string> placeholder;

        public TextFieldRow(Func<string> label, Func<string> description, Bindable<string> bindable, Func<string> placeholder, int maxLength, Func<bool>? enabled = null)
            : base(label, description, enabled)
        {
            this.bindable = bindable;
            this.placeholder = placeholder;
            MaxLength = maxLength;
        }

        public TextFieldRow(string label, string description, Bindable<string> bindable, string placeholder, int maxLength, Func<bool>? enabled = null)
            : this(() => label, () => description, bindable, () => placeholder, maxLength, enabled)
        {
        }

        public string Placeholder => placeholder();

        public int MaxLength { get; }

        public string Value => bindable.Value;

        public void SetValue(string value) => bindable.Value = value;

        public override Control Display() => new TextFieldControl(bindable.Value, Placeholder);
    }
}
