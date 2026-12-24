using System;

namespace OpenRT.UI.Kit
{
    /// <summary>A number setting as a number field edits it. Values are in the setting's own scale.</summary>
    public interface INumberSource
    {
        NumberEntry Entry { get; }

        double Min { get; }

        double Max { get; }

        double Value { get; }

        /// <summary>The value as the field shows it when it is not being edited ("1300 ms").</summary>
        string Format(double value);

        /// <summary>The value the setting would hold for <paramref name="raw"/>: clamped to the range and rounded to the step, as dragging the slider does.</summary>
        double Normalize(double raw);

        void Set(double value);

        /// <summary>Moves by <paramref name="steps"/> of the setting's step (negative moves down), staying inside the range.</summary>
        void StepBy(int steps);
    }

    /// <summary>What committing a number field's text did.</summary>
    public enum NumberOutcome
    {
        /// <summary>The text was a number inside the range; the setting holds it, rounded to its step.</summary>
        Applied,

        /// <summary>The text was a number outside the range; the setting holds the nearest limit.</summary>
        Limited,

        /// <summary>The text was empty; the setting keeps its value.</summary>
        Reverted,

        /// <summary>The text was not a number; the setting keeps its value.</summary>
        Rejected
    }

    /// <param name="Remark">
    /// Gives what to tell the player under the field, or null when the commit needs no remark. A screen keeps this, not the
    /// words, so that the remark follows the words in use.
    /// </param>
    public readonly record struct NumberCommit(NumberOutcome Outcome, Func<string>? Remark)
    {
        /// <summary>The remark in the words in use, or null.</summary>
        public string? Note => Remark?.Invoke();
    }

    /// <summary>
    /// The text of one number field while it is being typed in. The field holds a draft, which may be empty or partial and is
    /// never reformatted while typing; the setting changes only when the draft is committed or stepped. Everything here is
    /// plain state, so the whole behaviour is testable without a screen.
    /// </summary>
    public sealed class NumberFieldEdit
    {
        internal static string EnterANumber => Texts.Common.NumberUnreadable();

        // Twelve characters hold every number a setting takes with its unit typed out ("-10000.5 ms"). The draft is drawn
        // right-aligned and unclipped, so a longer one would only run further out of the field.
        private const int MaxLength = 12;
        private const int BigStep = 10;
        private const double SameValue = 1e-6;

        private readonly INumberSource source;

        /// <summary>Starts with the setting's value selected, so typing replaces all of it.</summary>
        public NumberFieldEdit(INumberSource source)
        {
            this.source = source;
            Draft = NumberEntry.Split(source.Format(source.Value)).Number;
            Selected = true;
        }

        /// <summary>The text in the field.</summary>
        public string Draft { get; private set; }

        /// <summary>Whether the whole draft is selected: the next character or Backspace replaces all of it.</summary>
        public bool Selected { get; private set; }

        /// <summary>
        /// Whether the draft reads as a number outside the setting's range, which committing would limit. A selected, empty or
        /// unreadable draft is not.
        /// </summary>
        public bool OutOfRange =>
            !Selected && source.Entry.TryParse(Draft.Trim(), out double raw) && (raw < source.Min || raw > source.Max);

        internal static string LimitNote(string limit) => Texts.Common.NumberLimited(limit);

        /// <summary>
        /// Appends <paramref name="character"/>; a selected draft is replaced by it. Control characters are ignored, and so is a
        /// space that would start the draft: the Space key that opens a field sends one after it.
        /// </summary>
        public void Type(char character)
        {
            if (char.IsControl(character) || character == ' ' && (Selected || Draft.Length == 0)) return;
            if (Selected)
            {
                Draft = "";
                Selected = false;
            }
            if (Draft.Length < MaxLength) Draft += character;
        }

        /// <summary>Deletes the last character, or everything when it is all selected or <paramref name="whole"/> is set.</summary>
        public void Backspace(bool whole)
        {
            Draft = Selected || whole || Draft.Length == 0 ? "" : Draft[..^1];
            Selected = false;
        }

        /// <summary>
        /// Reads the draft and applies it to the setting: parsed, clamped to the range, rounded to the step. Empty text and
        /// text that is not a number leave the setting as it was.
        /// </summary>
        public NumberCommit Commit()
        {
            string text = Draft.Trim();
            if (text.Length == 0) return new NumberCommit(NumberOutcome.Reverted, null);
            if (!source.Entry.TryParse(text, out double raw)) return new NumberCommit(NumberOutcome.Rejected, () => EnterANumber);

            Apply(source.Normalize(raw));
            if (raw < source.Min) return Limited(source.Min);
            if (raw > source.Max) return Limited(source.Max);
            return new NumberCommit(NumberOutcome.Applied, null);
        }

        private NumberCommit Limited(double limit) => new(NumberOutcome.Limited, () => LimitNote(source.Format(limit)));

        /// <summary>
        /// Up or Down: keeps a draft that is a number, then moves the setting by one step (<paramref name="big"/>: ten) and shows the
        /// result selected. A draft that is empty or no number is dropped first, so the step starts from the setting's value.
        /// </summary>
        public void Step(int direction, bool big)
        {
            string text = Draft.Trim();
            if (text.Length > 0 && source.Entry.TryParse(text, out double raw)) Apply(source.Normalize(raw));
            source.StepBy((direction < 0 ? -1 : 1) * (big ? BigStep : 1));
            Draft = NumberEntry.Split(source.Format(source.Value)).Number;
            Selected = true;
        }

        // A commit that changes nothing is not written, so it adds no undo step and rewrites no file.
        private void Apply(double value)
        {
            if (Math.Abs(value - source.Value) > SameValue) source.Set(value);
        }
    }
}
