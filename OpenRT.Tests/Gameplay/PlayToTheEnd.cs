using System.IO.Compression;
using System.Numerics;
using System.Text;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Input;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// A game without a window in which a made-up chart is played to its end on a clock the test moves, with the places its
    /// plays are saved in and ways to make them fail: a file where the folder Replays belongs stands for a drive that is away
    /// or full, and a trigger that refuses every new play for a full disk under the database.
    /// </summary>
    internal sealed class PlayToTheEnd : IDisposable
    {
        private static readonly Vector2 Window = new(1920, 1080);

        private readonly string root;
        private readonly HeldClock clock = new();
        private bool closed;

        public PlayToTheEnd(string root, AudioManager audio, Stage3UiAuditTests.HeadlessCanvas canvas)
        {
            this.root = root;
            Data = Path.Combine(root, "data" + Guid.NewGuid().ToString("N"));
            Rig = new RetryTests.Rig(Data, audio, canvas);
        }

        private sealed class HeldClock : IClock
        {
            public double CurrentTime { get; set; }
            public double Rate => 1.0;
            public bool IsRunning => false;
        }

        public RetryTests.Rig Rig { get; }

        /// <summary>The game's data folder.</summary>
        public string Data { get; }

        public PlayResult? Result => Rig.Get<PlayResult?>("playResult");

        // ---------------------------------------------------------------- charts

        /// <summary>A chart of 4K with 8 notes, the last a hold, or one of RhythmTyper with as many and a stretch to type.</summary>
        public BeatmapSet Chart(GameMode mode) => mode == GameMode.Vsrg ? Lanes() : Keys();

        private BeatmapSet Lanes()
        {
            string songs = Path.Combine(root, "lanes" + Guid.NewGuid().ToString("N"));
            string folder = Path.Combine(songs, "Paper Satellites");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "song.wav"), Silence());
            var chart = new StringBuilder("osu file format v14\n\n[General]\nAudioFilename: song.wav\nMode: 3\n\n"
                + "[Metadata]\nTitle:Paper Satellites\nArtist:Test\nCreator:Test\nVersion:4K\n\n"
                + "[Difficulty]\nCircleSize:4\nOverallDifficulty:8\n\n[TimingPoints]\n0,500,4,1,0,100,1,0\n\n[HitObjects]\n");
            for (int i = 0; i < 7; i++) chart.Append($"{64 + i % 4 * 128},192,{1000 + i * 250},1,0,0:0:0:0:\n");
            chart.Append("448,192,2750,128,0,3250:0:0:0:0:\n");
            File.WriteAllText(Path.Combine(folder, "a.osu"), chart.ToString());
            return Loaded(new ExternalFolderChartSource(songs).ScanSets().Single());
        }

        private BeatmapSet Keys()
        {
            var map = new OrtmMap
            {
                Title = "Paper Satellites",
                Artist = "Test",
                Mapper = "Test",
                Audio = "audio.wav",
                TimingPoints = new List<OrtmTimingPoint> { new() { TimeTicks = 0, Bpm = 120.0, MeterNumerator = 4, MeterDenominator = 4 } },
                Charts = new List<OrtmChart>
                {
                    new()
                    {
                        Name = "Normal",
                        OverallDifficulty = 5.0,
                        Notes = Enumerable.Range(0, 7).Select(i => new OrtmNote(20_000_000 + i * 2_500_000, (byte)(i % 4), OrtmNoteKind.Tap))
                            .Append(new OrtmNote(37_500_000, 3, OrtmNoteKind.Hold, 5_000_000)).ToList(),
                        TypingSections = new List<OrtmTypingSection> { new(10_000_000, 5_000_000, "abc") }
                    }
                }
            };
            string path = Path.Combine(root, Guid.NewGuid().ToString("N") + ".ortm");
            using (var package = PackageArchive.Create())
            {
                package.SetEntry("audio.wav", Silence(), CompressionLevel.NoCompression);
                OrtmPackage.Write(path, map, package);
            }
            return Loaded(RtmParser.ReadArchive(path)!);
        }

        /// <summary>
        /// An archive of Rhythm Typer with one chart of eight taps, in which <paramref name="oddNote"/> is one more note as its
        /// file writes it, <paramref name="bpm"/> the tempo and <paramref name="od"/> the overall difficulty. Its charts are
        /// not read yet, as the library lists them.
        /// </summary>
        public BeatmapSet Archive(string oddNote, double bpm = 120.0, int od = 5)
        {
            string path = Path.Combine(root, Guid.NewGuid().ToString("N") + ".rtm");
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                void Entry(string name, byte[] bytes)
                {
                    using var stream = zip.CreateEntry(name).Open();
                    stream.Write(bytes);
                }

                string tempo = bpm.ToString(System.Globalization.CultureInfo.InvariantCulture);
                string notes = string.Join(",", Enumerable.Range(0, 8).Select(i => $$"""{"key":"{{"asdf"[i % 4]}}","time":{{1000 + i * 250}},"type":"tap"}""")
                    .Append(oddNote).Where(note => note.Length > 0));
                Entry("meta.json", Encoding.UTF8.GetBytes($$"""
                    {"mapsetId":"made-up","songName":"Paper Satellites","artistName":"Test","mapper":"Test","bpm":120,"offset":0,
                     "audioFile":"song.wav","timingPoints":[{"time":0,"bpm":{{tempo}},"timeSignature":[4,4]}],
                     "difficulties":[{"diffId":"one","name":"Hard","filename":"hard.json","overallDifficulty":{{od}}}]}
                    """));
                Entry("hard.json", Encoding.UTF8.GetBytes($$"""{"diffId":"one","name":"Hard","overallDifficulty":{{od}},"notes":[{{notes}}]}"""));
                Entry("song.wav", Silence());
            }
            return RtmParser.ReadArchive(path)!;
        }

        private static byte[] Silence() => KeySoundTestKit.Wave(new short[KeySoundTestKit.Rate * 8]);

        private static BeatmapSet Loaded(BeatmapSet set)
        {
            foreach (var difficulty in set.Difficulties) Assert.That(RtmParser.LoadDifficulty(difficulty), Is.True);
            return set;
        }

        // ---------------------------------------------------------------- playing

        /// <summary>
        /// Starts the chart and gives every input of it on time, except the last <paramref name="without"/>, through the input
        /// queue, the input layers and the play's own tick. The clock then stands at the last input given. With an audio offset
        /// a note is on time that much later, which <paramref name="lateMs"/> says.
        /// </summary>
        public void Play(BeatmapSet set, int without = 0, double lateMs = 0)
        {
            Rig.Start(set);
            HangGuard.Until(() => { Rig.Tick(); return !Rig.Waiting; }, "the play to start");
            Assert.That(Rig.Screen, Is.EqualTo(ScreenState.Gameplay));
            clock.CurrentTime = 0;
            Rig.Get<InterpolatingFramedClock>("masterClock").ChangeSource(clock);

            var chart = set.Difficulties[0];
            var inputs = new List<(double Time, Key? Key, bool Down, char Typed)>();
            foreach (var note in chart.Notes)
            {
                if (note.Type == NoteType.Mine || KeyOf(set, note) is not { } key) continue;
                double start = note.StartTime.TotalMilliseconds;
                inputs.Add((start, key, true, default));
                inputs.Add((note.Type == NoteType.Hold ? note.EffectiveEndTime.TotalMilliseconds : start + 40, key, false, default));
            }
            foreach (var section in chart.TypingSections)
            {
                for (int i = 0; i < section.Text.Length; i++)
                    inputs.Add((section.StartTime.TotalMilliseconds + 50 * (i + 1), null, true, section.Text[i]));
            }

            foreach (var (time, key, down, typed) in inputs.OrderBy(input => input.Time).SkipLast(without))
                Input(time + lateMs, key, down, typed);
        }

        /// <summary>The key a note is played with, or null for a note no key plays.</summary>
        public Key? KeyOf(BeatmapSet set, HitNote note) => set.Difficulties[0].Mode == GameMode.Vsrg
            ? Rig.Lanes.KeybindMap!.GetBinding(note.Column).PrimaryKey
            : Enum.TryParse<Key>(note.Key, ignoreCase: true, out var key) ? key : null;

        /// <summary>Moves the song to <paramref name="chartMs"/> and lets go of the key of the chart's last note there.</summary>
        public void LetGoOfTheLast(BeatmapSet set, double chartMs) =>
            Input(chartMs, KeyOf(set, set.Difficulties[0].Notes[^1]), down: false, typed: default);

        private void Input(double chartMs, Key? key, bool down, char typed)
        {
            MoveTo(chartMs);
            var queue = Rig.Get<InputEventQueue>("inputQueue");
            // Stamped long after anything held back for a new play, so that it is handled at once.
            if (key is { } pressed) queue.EnqueueKey(pressed, down, ModifierKeys.None, 1e12);
            else queue.EnqueueText(typed, 1e12);
            Rig.Call("ProcessQueuedInput", 1e12);
            Rig.Call("UpdatePlay", clock.CurrentTime, 16.0, Window);
        }

        /// <summary>Lets the song go on to <paramref name="chartMs"/>, of which the play hears at its next tick only.</summary>
        public void SongAt(double chartMs) => clock.CurrentTime = chartMs;

        /// <summary>Moves the song to <paramref name="chartMs"/> and lets the play judge what that brings.</summary>
        public void MoveTo(double chartMs)
        {
            clock.CurrentTime = chartMs;
            Rig.Get<InterpolatingFramedClock>("masterClock").ProcessFrame();
            Rig.Call("UpdatePlay", chartMs, 16.0, Window);
        }

        /// <summary>Lets the song run past the last note and shows the results without the wait before them.</summary>
        public void ShowResults()
        {
            MoveTo(clock.CurrentTime + 5000);
            Assert.That(Rig.Get<double>("resultsDueMs"), Is.Not.NaN, "the end of the play was noticed");
            Rig.Set("resultsDueMs", double.NegativeInfinity);
            MoveTo(clock.CurrentTime);
            Assert.That(Rig.Screen, Is.EqualTo(ScreenState.Results));
            // The screen fades in by the wall clock; this shows it in full.
            Rig.Set("resultsShownMs", -100_000.0);
        }

        // ---------------------------------------------------------------- what is saved

        /// <summary>Waits until every play that is being saved is saved, or could not be.</summary>
        public void Saved() => HangGuard.Until(
            () => Rig.Get<List<Task>>("pendingReplaySaves").All(task => task.IsCompleted), "the plays to be saved");

        private string Replays => Path.Combine(Data, "Replays");

        public IReadOnlyList<string> ReplayFiles =>
            Directory.Exists(Replays) ? Directory.GetFiles(Replays, "*.ortr", SearchOption.AllDirectories) : Array.Empty<string>();

        public IReadOnlyList<PlayRecord> Plays(BeatmapSet set) =>
            Rig.Get<PlayStore>("playStore").GetTopPlaysForChart(set.Difficulties[0].ChartHash);

        /// <summary>The bytes of the only saved replay, without the moment the play was made.</summary>
        public byte[] OnlyReplay()
        {
            Assert.That(ReplayFiles, Has.Count.EqualTo(1));
            var replay = OrtrPackage.Read(ReplayFiles[0]).Replay;
            replay.PlayedAtUnixSeconds = 0;
            return OrtrPackage.EncodeReplayCbor(replay);
        }

        public void TakeReplaysAway()
        {
            Assert.That(Directory.Exists(Replays), Is.False, "nothing was saved yet");
            File.WriteAllText(Replays, "");
        }

        public void BringReplaysBack() => File.Delete(Replays);

        public void FillDatabase() => Sql("CREATE TRIGGER full BEFORE INSERT ON plays BEGIN SELECT RAISE(ABORT, 'database or disk is full'); END;");

        public void EmptyDatabase() => Sql("DROP TRIGGER full;");

        private void Sql(string text) => Rig.Get<OpenRtDatabase>("database").ExecuteWriteTransaction((connection, transaction) =>
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = text;
            command.ExecuteNonQuery();
        });

        /// <summary>The notices in the corner, newest first.</summary>
        public IReadOnlyList<(string Title, string Body)> Notices()
        {
            var overlay = Rig.Get<NotificationOverlay>("notificationOverlay");
            var toasts = (List<NotificationToast>)typeof(NotificationOverlay)
                .GetField("activeToasts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(overlay)!;
            return toasts.Select(toast => (toast.Title, toast.Description)).ToList();
        }

        /// <summary>Closes the game as closing its window does.</summary>
        public void Close()
        {
            if (closed) return;
            closed = true;
            // The canvas and the audio device belong to the fixture, which the game must not free.
            Rig.Set("renderer", null);
            Rig.Set("audioManager", null);
            Rig.Game.Dispose();
        }

        public void Dispose()
        {
            if (closed) return;
            Saved();
            closed = true;
            Rig.Dispose();
        }
    }
}
