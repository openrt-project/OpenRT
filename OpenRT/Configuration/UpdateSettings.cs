using System;
using OpenRT.Framework.Bindables;

namespace OpenRT.Configuration
{
    /// <summary>Whether the game asks for newer versions. <see cref="Default"/> is a player who has not chosen.</summary>
    public enum UpdateCheckChoice
    {
        Default,
        On,
        Off
    }

    /// <summary>The player's choice about the check for newer versions, and what the last checks left to remember.</summary>
    public sealed class UpdateSettings
    {
        /// <summary>
        /// The choice. The settings file holds every setting, so "not chosen" is a value of its own: a build that does not ask
        /// by default would otherwise save "off" for a later build that does.
        /// </summary>
        public Bindable<UpdateCheckChoice> Check { get; } = new(UpdateCheckChoice.Default);

        /// <summary>When the game last asked, in Unix seconds; 0 when it never has.</summary>
        public Bindable<long> LastAsked { get; } = new(0L);

        /// <summary>The newest version the last answered check found; empty before one.</summary>
        public Bindable<string> Newest { get; } = new("");

        /// <summary>The version whose notice the player dismissed; empty before one.</summary>
        public Bindable<string> Dismissed { get; } = new("");

        /// <summary>Restores the saved values and saves them as they change.</summary>
        public void Bind(SettingsStore store)
        {
            ArgumentNullException.ThrowIfNull(store);
            store.Bind("updates.check", Check);
            // Saved soon: a game that ends right after asking must still remember that it asked.
            store.Bind("updates.lastAsked", LastAsked, SettingsStore.QuickSaveDelayMs);
            store.Bind("updates.newest", Newest);
            store.Bind("updates.dismissed", Dismissed);
        }
    }
}
