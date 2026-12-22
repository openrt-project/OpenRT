using System.Collections.Generic;
using OpenRT.UI.Kit;

namespace OpenRT.UI.Screens
{
    /// <summary>The range, step and entry unit of a setting's first number.</summary>
    public sealed record SettingNumber(double Min, double Max, double Step, NumberEntry Entry);

    /// <summary>
    /// What a screen shows of one setting row, readable without drawing the screen (for automation such as tests that check
    /// the same setting reads the same on every screen that offers it).
    /// </summary>
    /// <param name="Section">The settings section or editor page the row is on.</param>
    /// <param name="Number">The row's first number, or null for a row with none.</param>
    public sealed record SettingInfo(string Section, string Label, string Description, IReadOnlyList<string> Keywords, SettingNumber? Number)
    {
        internal static SettingInfo Of(string section, SettingRow row)
        {
            var source = row.NumberAt(0);
            SettingNumber? number = source == null ? null : new SettingNumber(source.Min, source.Max, (source as SliderPart)?.Step ?? 0.0, source.Entry);
            return new SettingInfo(section, row.Label, row.Description, row.Keywords, number);
        }
    }
}
