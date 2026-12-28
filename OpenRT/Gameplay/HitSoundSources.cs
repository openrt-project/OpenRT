using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Library;

namespace OpenRT.Gameplay
{
    /// <summary>
    /// The map's files a <see cref="HitSoundPlan"/> can be heard through, as the sources of a <see cref="KeySoundBank"/>.
    /// They stay readable until this is disposed. A map that cannot be opened brings none, and its sounds fall back as if
    /// it had no files.
    /// </summary>
    public sealed class HitSoundSources : IDisposable
    {
        private static readonly byte[] Silence = SilentWave();

        private readonly List<ISongFiles> opened = new();
        private readonly List<KeySoundSource> sources = new();

        public IReadOnlyList<KeySoundSource> Sources => sources;

        /// <summary>How many sounds of the map have a file that is left out for its size or for the number of files.</summary>
        public int LeftOut { get; private set; }

        private HitSoundSources()
        {
        }

        /// <summary>Lists the files, which reads from the disk: call it off the update thread.</summary>
        public static HitSoundSources Open(BeatmapSet set, HitSoundPlan plan)
        {
            ArgumentNullException.ThrowIfNull(set);
            ArgumentNullException.ThrowIfNull(plan);
            var found = new HitSoundSources();
            found.AddMapFiles(set, plan);
            return found;
        }

        /// <summary>
        /// Whether <paramref name="set"/> brings a hit sound file the game can use: one that is silence on purpose, or one that
        /// can be unpacked. Reads the files up to the first of them. A map that cannot be opened now is taken to bring one.
        /// </summary>
        public static bool AnyUsable(BeatmapSet set)
        {
            ArgumentNullException.ThrowIfNull(set);
            using var found = new HitSoundSources();
            try
            {
                return found.FindMapFiles(set, out _).Any(sound => IsUsable(sound.File));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                return true;
            }
        }

        private static bool IsUsable(SongFile file)
        {
            if (file.Length < HitSoundFiles.SilentBelowBytes) return true;
            try
            {
                file.ReadAll(HitSoundFiles.MaxFileBytes);
                return true;
            }
            catch (InvalidDataException)
            {
                return false;
            }
        }

        private void AddMapFiles(BeatmapSet set, HitSoundPlan plan)
        {
            if (!plan.HasMapFiles) return;
            try
            {
                var byName = FindMapFiles(set, out int leftOut).ToDictionary(f => f.Name, f => f.File, StringComparer.Ordinal);
                LeftOut = leftOut;
                for (int slot = 0; slot < plan.Names.Count; slot++)
                {
                    if (byName.TryGetValue(plan.Names[slot], out SongFile? file)) Add(HitSoundPlan.SoundId(slot), file);
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                Console.WriteLine($"[WARN] ERR_AUDIO_HITSOUND_MAP_UNREADABLE: {Path.GetFileName(set.ArchivePath ?? set.FolderPath)}: {ex.GetType().Name}");
            }
        }

        private IReadOnlyList<HitSoundFile> FindMapFiles(BeatmapSet set, out int leftOut)
        {
            if (set.ArchivePath is { } archive)
            {
                if (RtmParser.IsOrtmArchive(archive)) return HitSoundFiles.FindInPackage(Keep(SongFiles.OpenPackage(archive)), out leftOut);
                ISongFiles files = Keep(SongFiles.OpenArchive(archive));
                // A map's files can sit in a folder inside its archive, beside its meta.json.
                string meta = (files.Find("meta.json") ?? files.FindByFileName("meta.json"))?.Name ?? "meta.json";
                return HitSoundFiles.Find(files, meta[..^"meta.json".Length] + HitSoundFiles.Folder, out leftOut);
            }

            leftOut = 0;
            if (set.FolderPath is not { Length: > 0 } song) return Array.Empty<HitSoundFile>();
            string sounds = Path.Combine(song, HitSoundFiles.Folder.TrimEnd('/'));
            return Directory.Exists(sounds) ? HitSoundFiles.Find(Keep(SongFiles.OpenFolder(sounds)), "", out leftOut) : Array.Empty<HitSoundFile>();
        }

        private ISongFiles Keep(ISongFiles files)
        {
            opened.Add(files);
            return files;
        }

        private void Add(int id, SongFile file) =>
            sources.Add(new KeySoundSource(id, () => file.Length < HitSoundFiles.SilentBelowBytes ? Silence : file.ReadAll(HitSoundFiles.MaxFileBytes)));

        // Ten milliseconds of silence as a 16-bit mono WAV file.
        private static byte[] SilentWave()
        {
            const int rate = 44_100;
            const int dataBytes = rate / 100 * sizeof(short);
            var wave = new byte[44 + dataBytes];
            "RIFF"u8.CopyTo(wave);
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(4), wave.Length - 8);
            "WAVEfmt "u8.CopyTo(wave.AsSpan(8));
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(16), 16);
            BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(20), 1);
            BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(22), 1);
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(24), rate);
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(28), rate * sizeof(short));
            BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(32), sizeof(short));
            BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(34), 16);
            "data"u8.CopyTo(wave.AsSpan(36));
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(40), dataBytes);
            return wave;
        }

        public void Dispose()
        {
            foreach (var files in opened) files.Dispose();
            opened.Clear();
        }
    }
}
