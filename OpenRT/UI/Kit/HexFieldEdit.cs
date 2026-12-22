using System;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// The text of one hex colour field while it is typed in. The field starts with the colour's text selected, so the first
    /// character replaces all of it; '#' is only ever the first character, hex digits follow it, and a digit typed into an
    /// empty field brings the '#' with it. What the text means as a colour is the caller's: it applies the draft whenever it is
    /// complete and puts <see cref="Original"/> back when the edit is cancelled or ends incomplete.
    /// </summary>
    public sealed class HexFieldEdit
    {
        /// <summary>"#RRGGBB".</summary>
        internal const int MaxLength = 7;

        /// <param name="original">The colour's text when the edit began, as "#RRGGBB".</param>
        public HexFieldEdit(string original)
        {
            Original = original;
            Draft = original;
            Selected = true;
        }

        /// <summary>The colour's text when the edit began.</summary>
        public string Original { get; }

        /// <summary>The text in the field.</summary>
        public string Draft { get; private set; }

        /// <summary>Whether the whole draft is selected: the next character or Backspace replaces all of it.</summary>
        public bool Selected { get; private set; }

        /// <summary>Whether <paramref name="character"/> is one the field takes: '#' or a hex digit.</summary>
        public static bool Accepts(char character) => character == '#' || Uri.IsHexDigit(character);

        /// <summary>Types <paramref name="character"/>; a character the field does not take, or one past its length, changes nothing.</summary>
        public void Type(char character)
        {
            if (!Accepts(character)) return;
            string text = Selected ? "" : Draft;
            if (character == '#' ? text.Length != 0 : text.Length >= MaxLength) return;
            if (character != '#' && text.Length == 0) text = "#";
            Draft = text + character;
            Selected = false;
        }

        /// <summary>Deletes the last character, or everything when it is all selected or <paramref name="whole"/> is set.</summary>
        public void Backspace(bool whole)
        {
            Draft = Selected || whole || Draft.Length == 0 ? "" : Draft[..^1];
            Selected = false;
        }
    }
}
