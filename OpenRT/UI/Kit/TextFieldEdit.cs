using System;
using OpenRT.Skinning;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// Single-line draft editor for a text setting: starts with any existing text selected so typing replaces it,
    /// rejects control characters, enforces <see cref="MaxLength"/>, and normalizes the result on <see cref="Commit"/>.
    /// </summary>
    public sealed class TextFieldEdit
    {
        public TextFieldEdit(string? original, int maxLength = SkinManager.MaxPlayerNameLength)
        {
            if (maxLength <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxLength), "ERR_TEXT_FIELD_MAX_LENGTH: maxLength must be positive");
            MaxLength = maxLength;
            Original = original ?? "";
            if (Original.Length > maxLength)
            {
                int end = maxLength;
                if (char.IsHighSurrogate(Original[end - 1])) end--;
                Draft = Original[..end];
            }
            else
            {
                Draft = Original;
            }
            Selected = Draft.Length > 0;
        }

        /// <summary>The text the field held when editing began.</summary>
        public string Original { get; }

        /// <summary>The current draft text in the field.</summary>
        public string Draft { get; private set; }

        /// <summary>Whether the entire draft is selected so the next character or Backspace replaces it.</summary>
        public bool Selected { get; private set; }

        /// <summary>Maximum number of characters accepted in <see cref="Draft"/>.</summary>
        public int MaxLength { get; }

        /// <summary>Appends <paramref name="character"/> when printable and within <see cref="MaxLength"/>; replaces a selected draft.</summary>
        public void Insert(char character)
        {
            if (char.IsControl(character)) return;
            string current = Selected ? "" : Draft;
            if (current.Length >= MaxLength) return;
            Draft = current + character;
            Selected = false;
        }

        /// <summary>Deletes the last character, or clears the draft when selected or <paramref name="whole"/> is true.</summary>
        public void Backspace(bool whole = false)
        {
            if (Selected || whole || Draft.Length == 0)
            {
                Draft = "";
            }
            else
            {
                int nextLength = Draft.Length - 1;
                if (nextLength > 0 && char.IsLowSurrogate(Draft[nextLength]) && char.IsHighSurrogate(Draft[nextLength - 1]))
                    nextLength--;
                Draft = Draft[..nextLength];
            }
            Selected = false;
        }

        /// <summary>Normalizes the draft for storage and returns the committed value.</summary>
        public string Commit()
        {
            string normalized = SkinManager.NormalizePlayerName(Draft, MaxLength);
            Draft = normalized;
            Selected = false;
            return normalized;
        }
    }
}
