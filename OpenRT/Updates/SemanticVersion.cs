using System;
using System.Text.RegularExpressions;

namespace OpenRT.Updates
{
    /// <summary>
    /// A version of Semantic Versioning 2.0.0 (https://semver.org/spec/v2.0.0.html) without build metadata:
    /// <c>major.minor.patch</c>, with an optional pre-release such as <c>alpha.1</c>. <see cref="CompareTo"/> orders by the
    /// precedence rules of section 11.
    /// </summary>
    public sealed class SemanticVersion : IComparable<SemanticVersion>
    {
        // Far above any real version; it keeps a hostile text from costing anything to match.
        private const int MaxLength = 64;

        // Only ASCII letters, digits, dots and hyphens pass, so a parsed version is safe to put into an address.
        private static readonly Regex Form = new(
            @"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-((?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*))*))?\z",
            RegexOptions.CultureInvariant);

        private readonly string[] core;
        private readonly string[] preRelease;
        private readonly string text;

        private SemanticVersion(string text, string[] core, string[] preRelease)
        {
            this.text = text;
            this.core = core;
            this.preRelease = preRelease;
        }

        /// <summary>Reads <paramref name="text"/>; false for anything that is not a version, build metadata included.</summary>
        public static bool TryParse(string? text, out SemanticVersion version)
        {
            version = null!;
            if (text == null || text.Length > MaxLength) return false;
            var match = Form.Match(text);
            if (!match.Success) return false;
            version = new SemanticVersion(text,
                new[] { match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value },
                match.Groups[4].Success ? match.Groups[4].Value.Split('.') : Array.Empty<string>());
            return true;
        }

        public int CompareTo(SemanticVersion? other)
        {
            if (other == null) return 1;
            for (int i = 0; i < core.Length; i++)
            {
                int number = CompareNumbers(core[i], other.core[i]);
                if (number != 0) return number;
            }

            // A version without a pre-release comes after every pre-release of the same numbers.
            if (preRelease.Length == 0 || other.preRelease.Length == 0)
                return other.preRelease.Length.CompareTo(preRelease.Length);

            for (int i = 0; i < Math.Min(preRelease.Length, other.preRelease.Length); i++)
            {
                int identifier = CompareIdentifiers(preRelease[i], other.preRelease[i]);
                if (identifier != 0) return identifier;
            }
            return preRelease.Length.CompareTo(other.preRelease.Length);
        }

        public override string ToString() => text;

        // Numbers carry no leading zeros, so the longer one is the larger one, however many digits there are.
        private static int CompareNumbers(string left, string right) =>
            left.Length != right.Length ? left.Length.CompareTo(right.Length) : Math.Sign(string.CompareOrdinal(left, right));

        private static int CompareIdentifiers(string left, string right)
        {
            bool leftNumber = IsNumber(left), rightNumber = IsNumber(right);
            if (leftNumber && rightNumber) return CompareNumbers(left, right);
            if (leftNumber != rightNumber) return leftNumber ? -1 : 1;
            return Math.Sign(string.CompareOrdinal(left, right));
        }

        private static bool IsNumber(string identifier)
        {
            foreach (char character in identifier)
            {
                if (!char.IsAsciiDigit(character)) return false;
            }
            return true;
        }
    }
}
