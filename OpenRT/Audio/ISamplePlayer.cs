namespace OpenRT.Audio
{
    /// <summary>Plays the short samples of a play (hit, typing and combo break sounds) by the key they were loaded under.</summary>
    public interface ISamplePlayer
    {
        /// <summary>Plays the sample loaded as <paramref name="key"/> at <paramref name="volumeScale"/> of its channel's volume; a key with no sample plays nothing.</summary>
        void PlaySample(string key, float volumeScale = 1.0f);
    }
}
