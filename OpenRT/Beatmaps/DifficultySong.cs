using System;
using Newtonsoft.Json;

namespace OpenRT.Beatmaps
{
    /// <summary>
    /// What a difficulty has of its own where it differs from its set's: the song it is played to and what goes with that
    /// song. A difficulty that is like its set has none, so a set of one song keeps nothing for any of them.
    /// </summary>
    public sealed class DifficultySong
    {
        /// <summary>
        /// The music file, named as the set names its files (an archive entry, or a path in the song's folder), when it is
        /// another one than the set's; else null.
        /// </summary>
        [JsonProperty("audio", NullValueHandling = NullValueHandling.Ignore)]
        public string? AudioName { get; set; }

        /// <summary>Tells apart songs that are made of a chart's sounds and so have no music file; 0 is the set's.</summary>
        [JsonProperty("sounds", DefaultValueHandling = DefaultValueHandling.Ignore)]
        public int SoundGroup { get; set; }

        /// <summary>Where song select starts this song, or zero when the chart names no place.</summary>
        [JsonProperty("preview", DefaultValueHandling = DefaultValueHandling.Ignore)]
        public TimeSpan PreviewTime { get; set; }

        /// <summary>A sound file song select plays in place of the song, as a BMS chart's <c>#PREVIEW</c> names one.</summary>
        [JsonProperty("clip", NullValueHandling = NullValueHandling.Ignore)]
        public string? ClipName { get; set; }

        [JsonProperty("title", NullValueHandling = NullValueHandling.Ignore)]
        public string? Title { get; set; }

        [JsonProperty("titleRomanized", NullValueHandling = NullValueHandling.Ignore)]
        public string? TitleRomanized { get; set; }

        [JsonProperty("artist", NullValueHandling = NullValueHandling.Ignore)]
        public string? Artist { get; set; }

        [JsonProperty("artistRomanized", NullValueHandling = NullValueHandling.Ignore)]
        public string? ArtistRomanized { get; set; }

        /// <summary>The difficulty's tempo when it is not the set's.</summary>
        [JsonProperty("bpm", NullValueHandling = NullValueHandling.Ignore)]
        public double? Bpm { get; set; }

        /// <summary>A background video timed to this song, and where in the song it starts.</summary>
        [JsonProperty("video", NullValueHandling = NullValueHandling.Ignore)]
        public string? VideoName { get; set; }

        [JsonProperty("videoStart", NullValueHandling = NullValueHandling.Ignore)]
        public TimeSpan? VideoStartTime { get; set; }

        /// <summary>Whether <see cref="AudioName"/> was not found in the song's folder or archive when read.</summary>
        [JsonProperty("audioMissing", DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool AudioMissing { get; set; }

        /// <summary>
        /// <see cref="AudioName"/> on disk, or null. For a set in an archive it is filled when the file is unpacked
        /// (<see cref="RtmParser.ExtractSong"/>).
        /// </summary>
        [JsonIgnore]
        public string? AudioPath { get; set; }

        /// <summary><see cref="ClipName"/> on disk, or null when there is no such file.</summary>
        [JsonIgnore]
        public string? ClipPath { get; set; }

        /// <summary>
        /// Names the song within its set: empty for the set's own song, whatever else the difficulty has of its own.
        /// </summary>
        [JsonIgnore]
        public string Id => !string.IsNullOrEmpty(AudioName) ? AudioName : (SoundGroup > 0 ? $"sounds:{SoundGroup}" : "");

        /// <summary>A copy that can be given paths without touching this one.</summary>
        public DifficultySong Copy() => (DifficultySong)MemberwiseClone();
    }
}
