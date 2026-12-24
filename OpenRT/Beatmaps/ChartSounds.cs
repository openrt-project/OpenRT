namespace OpenRT.Beatmaps
{
    /// <summary>
    /// A single sound a chart is made of. <paramref name="Id"/> names it within its difficulty and is never 0;
    /// <paramref name="Name"/> is the file as the chart writes it, which <see cref="Formats.ChartSoundFiles"/> finds.
    /// <paramref name="Folder"/> is where the name starts from inside the set's archive: the folder of the chart's own
    /// file with its closing slash, and empty at the top of an archive or for a chart in a song folder.
    /// </summary>
    public readonly record struct ChartSound(int Id, string Name, string Folder = "");

    /// <summary>
    /// A sound that plays by itself at <paramref name="TimeTicks"/>, at <paramref name="Volume"/> times the loudness of
    /// its file.
    /// </summary>
    public readonly record struct BackgroundSound(long TimeTicks, int SoundId, float Volume);

    /// <summary>
    /// What a note sounds like. <paramref name="SoundId"/> is the sound of the note or of a hold's start, and
    /// <paramref name="EndSoundId"/> the sound of a hold's end where the chart gives it another one; 0 is no sound.
    /// Volumes are times the loudness of the file. Notes that sound the same may share one instance.
    /// </summary>
    public sealed record NoteSound(int SoundId, float Volume, int EndSoundId = 0, float EndVolume = 0f);
}
