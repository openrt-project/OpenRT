using System;
using OpenRT.Framework.Bindables;
using OpenRT.Framework.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Kit;

namespace OpenRT.Configuration
{
    /// <summary>The player's accent colour choice: one of the UI skin's ready colours, or a colour of their own.</summary>
    public sealed class AccentSettings
    {
        /// <summary>Whether the accent is a ready colour or the player's own.</summary>
        public Bindable<AccentSource> Source { get; } = new(AccentSource.Preset);

        /// <summary>The name of the ready colour; empty until the player picks one, which means the UI skin's own accent.</summary>
        public Bindable<string> Preset { get; } = new("");

        /// <summary>The player's own colour as "#RRGGBB", kept while a ready colour is in use.</summary>
        public Bindable<string> Own { get; } = new(DefaultColours.AccentLight);

        /// <summary>Raised after any part of the choice changes, on the thread that changed it.</summary>
        public event Action? Changed;

        public AccentSettings()
        {
            Source.ValueChanged += _ => Changed?.Invoke();
            Preset.ValueChanged += _ => Changed?.Invoke();
            Own.ValueChanged += _ => Changed?.Invoke();
        }

        /// <summary><see cref="Own"/> as a colour; the default accent when the saved text is no colour.</summary>
        public Colour4 OwnColour => HexColour.TryParse(Own.Value, out var colour) ? colour : Colour4.FromHex(DefaultColours.AccentLight);

        /// <summary>Restores the saved choice and saves it as it changes.</summary>
        public void Bind(SettingsStore store)
        {
            ArgumentNullException.ThrowIfNull(store);
            store.Bind("ui.accentSource", Source);
            store.Bind("ui.accentPreset", Preset);
            store.Bind("ui.accentColour", Own);
        }

        /// <summary>The choice as the preferences a UI skin resolves its accent from, in <paramref name="mode"/>.</summary>
        public UiPreferences Preferences(ThemeMode mode) =>
            new() { Mode = mode, Accent = Source.Value, Preset = Preset.Value, Custom = OwnColour };
    }
}
