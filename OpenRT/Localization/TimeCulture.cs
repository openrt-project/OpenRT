using System;
using System.Globalization;

namespace OpenRT.Localization
{
    /// <summary>
    /// The culture whose times of day the system shows. .NET takes its culture from the language of the messages, while Linux
    /// has a setting of its own for times, which desktops let the player choose apart from the language.
    /// </summary>
    internal static class TimeCulture
    {
        public static CultureInfo OfSystem() =>
            OperatingSystem.IsLinux() ? OfVariables(Environment.GetEnvironmentVariable, CultureInfo.CurrentCulture) : CultureInfo.CurrentCulture;

        /// <summary>
        /// The culture that the first of <c>LC_ALL</c>, <c>LC_TIME</c> and <c>LANG</c> with a value names, in the order POSIX
        /// gives them; <paramref name="otherwise"/> where none has one or no culture is known by it.
        /// </summary>
        public static CultureInfo OfVariables(Func<string, string?> variable, CultureInfo otherwise)
        {
            foreach (string name in new[] { "LC_ALL", "LC_TIME", "LANG" })
            {
                if (variable(name) is not { Length: > 0 } value) continue;
                // Such as de_DE.UTF-8 or sr_RS@latin.
                string culture = value.Split('.', '@')[0].Replace('_', '-');
                if (culture is "C" or "POSIX") return CultureInfo.InvariantCulture;
                try
                {
                    return CultureInfo.GetCultureInfo(culture);
                }
                catch (CultureNotFoundException)
                {
                    return otherwise;
                }
            }
            return otherwise;
        }
    }
}
