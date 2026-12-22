using System;
using OpenRT.Framework.Bindables;

namespace OpenRT.Audio
{
    /// <summary>
    /// The volume control's levels backed by the audio settings: changing a meter changes the same setting the Audio section of
    /// the settings shows, and it is saved with the rest of them.
    /// </summary>
    public sealed class AudioVolumeLevels : IVolumeLevels
    {
        private readonly AudioManager audio;

        public AudioVolumeLevels(AudioManager audio)
        {
            this.audio = audio ?? throw new ArgumentNullException(nameof(audio));
        }

        public bool Muted
        {
            get => audio.Muted.Value;
            set => audio.Muted.Value = value;
        }

        // A level set elsewhere (a slider, a typed number) may be fractional; the control steps from the whole percent it shows.
        public int Get(VolumeMeter meter) => (int)Math.Round(BindableOf(meter).Value);

        public void Set(VolumeMeter meter, int percent) => BindableOf(meter).Value = percent;

        private BindableDouble BindableOf(VolumeMeter meter) => meter switch
        {
            VolumeMeter.Master => audio.MasterVolume,
            VolumeMeter.Music => audio.MusicVolume,
            VolumeMeter.Hitsounds => audio.HitsoundVolume,
            _ => audio.ButtonVolume
        };
    }
}
