using OpenRT.Beatmaps;

namespace OpenRT.UI.Screens
{
    /// <summary>
    /// Where the player is in the settings, which the panel and the full page hand to each other: the section on show, the
    /// search text (empty when not searching), the chosen row, how far the rows are scrolled up, and the mode filter and key
    /// mode whose rows these are.
    /// </summary>
    public readonly record struct SettingsPlace(SettingsSectionId Section, string Query, string? Row, float Scroll, GameMode? ModeFilter, KeymodeKey Keymode);
}
