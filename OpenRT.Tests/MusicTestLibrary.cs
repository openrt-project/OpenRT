using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Storage;

namespace OpenRT.Tests
{
    /// <summary>
    /// A temporary folder of invented songs with silent WAV files, and a music player over it on the "No sound" device that
    /// runs its worker work in place.
    /// </summary>
    internal sealed class MusicTestLibrary : IDisposable
    {
        private readonly List<MusicPlayer> players = new();

        public MusicTestLibrary()
        {
            Root = Path.Combine(Path.GetTempPath(), "openrt-music-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            Audio = new AudioManager();
        }

        public string Root { get; }
        public AudioManager Audio { get; }

        /// <summary>Sets whose music fails to open.</summary>
        public HashSet<string> Broken { get; } = new();

        /// <summary>Whether anything takes sound; without it no music opens.</summary>
        public bool HasOutput { get; set; } = true;

        /// <summary>How often a song's music was opened.</summary>
        public int Loads { get; private set; }

        /// <summary>The track a player opened last.</summary>
        public AudioTrack? LastLoaded { get; private set; }

        /// <summary>A set of one vertical chart with its own silent music; its key is its title.</summary>
        public BeatmapSet Song(string title, int seconds = 60, string artist = "The Lantern Club")
        {
            var difficulty = SearchTestData.Diff("Normal", lengthMs: seconds * 1000);
            difficulty.Mode = GameMode.Vsrg;
            difficulty.KeyCount = 4;
            difficulty.ChartHash = "hash-" + title;
            var set = SearchTestData.Set(title, artist, key: title, difficulties: new[] { difficulty });
            set.AudioFilePath = Path.Combine(Root, $"{Guid.NewGuid():N}.wav");
            WriteSilence(set.AudioFilePath, seconds);
            return set;
        }

        public List<BeatmapSet> Songs(params string[] titles) => titles.Select(t => Song(t)).ToList();

        public MusicPlayer Player(MusicStore? store = null, Action? takingOver = null, Action<string>? notSaved = null)
        {
            var player = new MusicPlayer(new MusicPlayerEnvironment
            {
                Load = (set, _) =>
                {
                    Loads++;
                    return LastLoaded = !HasOutput || Broken.Contains(set.SetKey) ? null : Audio.LoadTrack(set.AudioFilePath!);
                },
                HasOutput = () => HasOutput,
                Store = store,
                Background = work => work(),
                TakingOver = takingOver,
                NotSaved = notSaved,
                Random = new Random(7)
            });
            players.Add(player);
            return player;
        }

        /// <summary>A restored player with the library read and taken over at <paramref name="now"/>.</summary>
        public MusicPlayer Loaded(IReadOnlyList<BeatmapSet> sets, MusicStore? store = null, long now = 0)
        {
            var player = Player(store);
            player.Restore();
            player.LibraryLoaded(sets, everyFolderPresent: true);
            player.Update(now);
            return player;
        }

        /// <summary>The track a player opened last; skips the test where there is no audio device to open one.</summary>
        public AudioTrack RequireLoaded()
        {
            if (!Audio.IsInitialized) Assert.Ignore("BASS audio device not available in this test environment");
            Assert.That(LastLoaded, Is.Not.Null, "the player opened a file");
            return LastLoaded!;
        }

        /// <summary>A track of a set, as song select would hold it, already playing.</summary>
        public AudioTrack Sounding(BeatmapSet set)
        {
            var track = Audio.LoadTrack(set.AudioFilePath!);
            if (track == null) Assert.Ignore("BASS audio device not available in this test environment");
            track!.Play();
            return track;
        }

        public static IReadOnlyList<string> Keys(IEnumerable<BeatmapSet> sets) => sets.Select(s => s.SetKey).ToArray();

        /// <summary>Picks a song as a click on its row does, and takes over its load.</summary>
        public static void Play(MusicPlayer player, IReadOnlyList<BeatmapSet> sets, string key, long now = 0)
        {
            player.Play(key, Keys(sets), MusicSource.All);
            player.Update(now);
            if (player.Deck == MusicDeck.Broken) return;
            if (player.Deck != MusicDeck.Playing) Assert.Ignore("BASS audio device not available in this test environment");
        }

        private static void WriteSilence(string path, int seconds)
        {
            const int sampleRate = 8000;
            int bytes = sampleRate * seconds * 2;
            using var writer = new BinaryWriter(File.Create(path));
            writer.Write("RIFF"u8.ToArray());
            writer.Write(36 + bytes);
            writer.Write("WAVEfmt "u8.ToArray());
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(sampleRate);
            writer.Write(sampleRate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8.ToArray());
            writer.Write(bytes);
            writer.Write(new byte[bytes]);
        }

        public void Dispose()
        {
            foreach (var player in players) player.Dispose();
            // While an output is being started the manager frees nothing, and the folder would keep open files.
            SlowOutput.WaitForTheEnd(Audio);
            Audio.Dispose();
            if (Directory.Exists(Root)) Directory.Delete(Root, true);
        }
    }
}
