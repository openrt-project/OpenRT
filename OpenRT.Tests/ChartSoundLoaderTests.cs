using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using ManagedBass;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using static OpenRT.Tests.KeySoundTestKit;

namespace OpenRT.Tests
{
    /// <summary>A chart's sounds as the game loads them, from a BMS folder on disk to the music in memory.</summary>
    [TestFixture]
    public class ChartSoundLoaderTests
    {
        private const double Threshold = 2000;

        private string root = "";
        private AudioManager audio = null!;
        private ChartSoundLoader loader = null!;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-chart-sounds-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            audio = OpenAudio();
            loader = new ChartSoundLoader(audio);
        }

        [TearDown]
        public void TearDown()
        {
            loader.Dispose();
            audio.Dispose();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private static ChartSoundRequest Request(BeatmapSet set, double rate = 1.0, bool preservePitch = true, bool notesInMusic = false, bool noLongNotes = false) =>
            ChartSoundRequest.Of(set, set.Difficulties[0], noLongNotes, rate, preservePitch, notesInMusic);

        private void Load(ChartSoundRequest request)
        {
            loader.Want(request);
            HangGuard.Until(() =>
            {
                loader.Update();
                return loader.IsReady;
            }, "the chart's sounds to load");
        }

        // The samples of the music as the track that plays it gives them, with what the speed does to it in decoding form.
        internal static short[] Render(byte[]? music, double rate, bool preservePitch)
        {
            Assert.That(music, Is.Not.Null, "there is no music: the chart's sounds did not load, see ERR_AUDIO_KEYSOUND in the output");
            using AudioTrack? track = AudioManager.OpenMemoryTrack(music!, BassFlags.Decode, out Errors error);
            Assert.That(track, Is.Not.Null, $"OpenMemoryTrack: {error}");
            track!.SetRate(rate, preservePitch);
            var samples = new List<short>();
            var chunk = new short[8192];
            int bytes;
            while ((bytes = Bass.ChannelGetData(track.ChannelHandle, chunk, chunk.Length * sizeof(short))) > 0)
                samples.AddRange(new ArraySegment<short>(chunk, 0, bytes / sizeof(short)));
            return samples.ToArray();
        }

        // The frames at which a sound starts: the first loud sample after at least 100 ms without one.
        internal static List<int> Onsets(short[] stereo)
        {
            var onsets = new List<int>();
            int lastLoud = int.MinValue / 2;
            for (int frame = 0; frame < stereo.Length / 2; frame++)
            {
                if (Math.Abs((int)stereo[frame * 2]) <= Threshold) continue;
                if (frame - lastLoud > Rate / 10) onsets.Add(frame);
                lastLoud = frame;
            }
            return onsets;
        }

        private static List<double> Times(IEnumerable<double> background, IEnumerable<double> notes) =>
            background.Concat(notes).OrderBy(t => t).ToList();

        [Test]
        public void AFailedLoadIsReportedWithItsCauseAndWithoutThePlayersFolders()
        {
            BeatmapSet set = BmsTestSong.Write(root);
            Exception failure;
            try
            {
                Parallel.For(0, 1, _ => FailToRead(Path.Combine(set.FolderPath!, "kick.wav")));
                throw new InvalidOperationException("the read did not fail");
            }
            catch (AggregateException ex)
            {
                failure = ex;
            }

            string report = ChartSoundLoader.Describe(failure, set);

            Assert.That(report, Does.StartWith("IOException: cannot read '"));
            Assert.That(report, Does.Contain("kick.wav").And.Contain($"{nameof(ChartSoundLoaderTests)}.{nameof(FailToRead)}"));
            Assert.That(report, Does.Contain("caused by NullReferenceException: no handle"));
            Assert.That(report, Does.Not.Contain(root).And.Not.Contain(".cs").And.Not.Contain("\n"));
        }

        [Test]
        public void AFolderWithALineBreakInItsNameIsLeftOutOfTheReportToo()
        {
            // A line separator, which a folder's name can hold on every system.
            string folder = Path.Combine(root, "two\u2028lines");
            var set = new BeatmapSet { FolderPath = folder };

            string report = ChartSoundLoader.Describe(new IOException($"cannot read '{Path.Combine(folder, "kick.wav")}'"), set);

            Assert.That(report, Is.EqualTo($"IOException: cannot read '{Path.Combine("two lines", "kick.wav")}'"));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void FailToRead(string path) =>
            throw new IOException($"cannot read '{path}'", new NullReferenceException("no handle"));

        [Test]
        public void ABmsChartsSoundsAreLoadedAndItsBackgroundMixedIntoTheMusic()
        {
            BeatmapSet set = BmsTestSong.Write(root);
            Assert.That(set.AudioFilePath, Is.Not.Null, "the set names one of the sounds as its music file");
            Assert.That(NoteSounds.PlaysNoteSounds(set.Difficulties[0]), Is.True);

            Load(Request(set));

            Assert.That(loader.Bank!.LoadedCount, Is.EqualTo(8));
            Assert.That(loader.Bank.SkippedCount, Is.Zero);
            List<int> onsets = Onsets(Render(loader.Music, 1.0, true));
            Assert.That(onsets.Select(f => f * 1000.0 / Rate), Is.EqualTo(BmsTestSong.BackgroundTimes).Within(0.1),
                "the note sounds are left to the presses");
        }

        // With kept pitch the tempo processor cuts the music into windows and lays them down again, which moves a sound
        // by some tens of milliseconds; with the pitch following the speed the samples are only played faster.
        [TestCase(1.0, true, 0.1)]
        [TestCase(1.0, false, 0.1)]
        [TestCase(0.75, false, 0.1)]
        [TestCase(1.5, false, 0.1)]
        [TestCase(0.75, true, 30.0)]
        [TestCase(1.5, true, 30.0)]
        public void AutoplaysMusicHasEverySoundAtItsNotesTime(double rate, bool preservePitch, double withinMs)
        {
            BeatmapSet set = BmsTestSong.Write(root);

            Load(Request(set, rate, preservePitch, notesInMusic: true));
            short[] rendered = Render(loader.Music, rate, preservePitch);

            // Heard time: the tempo stream already gives stretched samples, a change of frequency is only read at play.
            double frameMs = 1000.0 / Rate / (preservePitch ? 1.0 : rate);
            List<double> heard = Onsets(rendered).Select(f => f * frameMs).ToList();
            List<double> expected = Times(BmsTestSong.BackgroundTimes, BmsTestSong.NoteTimes).Select(t => t / rate).ToList();
            Assert.That(heard, Has.Count.EqualTo(expected.Count));
            List<double> errors = heard.Zip(expected, (h, e) => h - e).ToList();
            TestContext.Progress.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[INFO] rate {rate}, {(preservePitch ? "kept pitch" : "pitch follows")}: onset errors in ms {string.Join(", ", errors.Select(e => e.ToString("F2", CultureInfo.InvariantCulture)))}"));
            Assert.That(errors.Max(Math.Abs), Is.LessThanOrEqualTo(withinMs));
        }

        [Test]
        public void AHoldTurnedIntoATapStillSoundsItsEndInTheMusic()
        {
            BeatmapSet set = BmsTestSong.Write(root);

            Load(Request(set, noLongNotes: true));

            Assert.That(Onsets(Render(loader.Music, 1.0, true)).Select(f => f * 1000.0 / Rate),
                Is.EqualTo(new[] { 2000.0, 4500, 5000, 6000 }).Within(0.1));
        }

        [Test]
        public void AMissingOrDamagedSoundLeavesTheRestToPlay()
        {
            BeatmapSet set = BmsTestSong.Write(root);
            File.Delete(Path.Combine(set.FolderPath, "s01.wav"));
            File.WriteAllText(Path.Combine(set.FolderPath, "s03.wav"), "not a sound");

            Load(Request(set));

            Assert.That((loader.Bank!.LoadedCount, loader.Bank.MissingCount, loader.Bank.DamagedCount), Is.EqualTo((6, 1, 1)));
            Assert.That(Onsets(Render(loader.Music, 1.0, true)), Has.Count.EqualTo(2));
        }

        [Test]
        public void AChartWithNoSoundToBeHadIsReadyWithoutMusic()
        {
            BeatmapSet set = BmsTestSong.Write(root);
            foreach (string file in Directory.GetFiles(set.FolderPath, "*.wav")) File.Delete(file);

            Load(Request(set));

            Assert.That(loader.Music, Is.Null);
            Assert.That(loader.Bank!.LoadedCount, Is.Zero);
        }

        [Test]
        public void SoundsThatCouldNotBeHadAreLoadedWhenTheyAreTriedAgain()
        {
            BeatmapSet set = BmsTestSong.Write(root);
            string folder = set.FolderPath!, away = folder + " away";
            Directory.Move(folder, away);
            Load(Request(set));
            Assert.That(loader.Music, Is.Null);
            Directory.Move(away, folder);

            loader.RetryFailed();
            Load(Request(set));

            Assert.That((loader.Bank!.LoadedCount, loader.Music != null), Is.EqualTo((8, true)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TryingAgainLeavesSoundsAloneThatAreThere(bool someAreMissing)
        {
            BeatmapSet set = BmsTestSong.Write(root);
            if (someAreMissing) File.Delete(Path.Combine(set.FolderPath!, "s03.wav"));
            Load(Request(set));
            var before = (loader.Bank, loader.Music, loader.MusicVersion);

            loader.RetryFailed();
            loader.Update();

            Assert.That((loader.Bank, loader.Music, loader.MusicVersion), Is.EqualTo(before));
        }

        [Test]
        public void WithoutAnAudioDeviceTheChartIsReadyWithoutSounds()
        {
            BeatmapSet set = BmsTestSong.Write(root);
            using var silent = new AudioManager(device: 1000);
            Assert.That(silent.IsInitialized, Is.False);
            using var without = new ChartSoundLoader(silent);

            without.Want(Request(set));
            HangGuard.Until(() =>
            {
                without.Update();
                return without.IsReady;
            }, "the load to give up");

            Assert.That((without.Bank, without.Music), Is.EqualTo(((KeySoundBank?)null, (byte[]?)null)));
        }

        [Test]
        public void AskingForTheSameSoundsAgainKeepsThem()
        {
            BeatmapSet set = BmsTestSong.Write(root);
            Load(Request(set));
            var held = (loader.Bank, loader.Music, loader.MusicVersion);

            loader.Want(Request(set, preservePitch: false));

            Assert.That(loader.IsReady, Is.True, "a retry at 1.0x has nothing to wait for");
            Assert.That((loader.Bank, loader.Music, loader.MusicVersion), Is.EqualTo(held));
        }

        [Test]
        public void AnotherSpeedLoadsTheSoundsAgainAndKeepsTheMusic()
        {
            BeatmapSet set = BmsTestSong.Write(root);
            Load(Request(set));
            var (bank, music, version) = (loader.Bank!, loader.Music, loader.MusicVersion);
            float gain = bank.Gain;

            loader.Want(Request(set, rate: 1.5));
            Assert.That(loader.IsReady, Is.False);
            Assert.That(bank.SampleHandle(1), Is.Zero, "the sounds of the old speed are freed");
            Load(Request(set, rate: 1.5));

            Assert.That((loader.Bank!.Rate, loader.Bank.Gain), Is.EqualTo((1.5, gain)));
            Assert.That(loader.Music, Is.SameAs(music));
            Assert.That(loader.MusicVersion, Is.EqualTo(version));
        }

        [Test]
        public void AnotherChartFreesTheSoundsOfTheOneBefore()
        {
            BeatmapSet first = BmsTestSong.Write(root, "first");
            BeatmapSet second = BmsTestSong.Write(root, "second");
            Load(Request(first));
            KeySoundBank old = loader.Bank!;

            Load(Request(second));
            Assert.That(old.SampleHandle(1), Is.Zero);
            Assert.That(loader.Bank, Is.Not.SameAs(old));

            KeySoundBank last = loader.Bank!;
            loader.Want(null);
            Assert.That(last.SampleHandle(1), Is.Zero);
            Assert.That((loader.Bank, loader.Music, loader.IsReady), Is.EqualTo(((KeySoundBank?)null, (byte[]?)null, false)));
        }

        [Test]
        public void LeavingForAnotherChartStopsTheLoadAndKeepsWhatIsLoaded()
        {
            BeatmapSet first = BmsTestSong.Write(root, "first");
            BeatmapSet second = BmsTestSong.Write(root, "second");

            loader.Want(Request(first));
            loader.Update();
            loader.Leave(second.Difficulties[0]);
            for (int i = 0; i < 20; i++) loader.Update();
            Assert.That((loader.Bank, loader.IsReady), Is.EqualTo(((KeySoundBank?)null, false)), "nothing starts again");

            Load(Request(first));
            KeySoundBank loaded = loader.Bank!;
            loader.Leave(second.Difficulties[0]);
            Assert.That(loaded.SampleHandle(1), Is.Not.Zero);
            loader.Want(Request(first));
            Assert.That(loader.IsReady, Is.True, "coming back before another chart is up loads nothing");

            loader.Leave(second.Difficulties[0]);
            loader.Want(null);
            Assert.That(loaded.SampleHandle(1), Is.Zero, "a chart without sounds frees them");
        }

        [Test]
        public void ALoadThatFinishesAfterItWasStoppedFreesItsSounds()
        {
            BeatmapSet set = BmsTestSong.Write(root);
            using var loaded = new ManualResetEventSlim();
            using var stopped = new ManualResetEventSlim();
            KeySoundBank? bank = null;
            loader.BankLoaded = made =>
            {
                bank = made;
                loaded.Set();
                HangGuard.Wait(stopped, "the load to be stopped");
            };
            loader.Want(Request(set));
            loader.Update();
            HangGuard.Wait(loaded, "the sounds to be decoded");
            Assert.That(bank!.SampleHandle(1), Is.Not.Zero);

            loader.Want(null);
            stopped.Set();

            HangGuard.Until(() => bank.SampleHandle(1) == 0, "the sounds nobody takes to be freed");
        }

        [Test]
        public void AChartWhoseSoundsAreOverTheLimitIsReadyWithoutThem()
        {
            BeatmapSet set = BmsTestSong.Write(root);
            // Each of the eight sounds takes two bytes a frame.
            using var small = new ChartSoundLoader(audio, 7 * BmsTestSong.SoundFrames * sizeof(short));

            small.Want(Request(set));
            HangGuard.Until(() =>
            {
                small.Update();
                return small.IsReady;
            }, "the load to be refused");

            Assert.That((small.Bank, small.Music), Is.EqualTo(((KeySoundBank?)null, (byte[]?)null)));
        }

        // The song in an archive of its own, without the folder it was packed from.
        private BeatmapSet Packed()
        {
            BeatmapSet set = BmsTestSong.Write(root);
            set.ArchivePath = Path.Combine(root, "set.osz");
            ZipFile.CreateFromDirectory(set.FolderPath, set.ArchivePath);
            Directory.Delete(set.FolderPath, recursive: true);
            set.FolderPath = "";
            return set;
        }

        private static void AssertNothingHolds(string archive) =>
            Assert.That(() => new FileStream(archive, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose(), Throws.Nothing,
                "the archive is still open");

        [Test]
        public void AnArchiveIsClosedOnceItsSoundsAreLoaded()
        {
            BeatmapSet set = Packed();

            Load(Request(set));
            Assert.That(loader.Bank!.LoadedCount, Is.EqualTo(8));
            AssertNothingHolds(set.ArchivePath!);

            Load(Request(set, rate: 1.5));
            Assert.That(loader.Bank!.LoadedCount, Is.EqualTo(8), "another speed reads the archive again");
            AssertNothingHolds(set.ArchivePath!);
        }

        [Test]
        public void AnArchiveIsClosedWhenItsSoundsFailToLoad()
        {
            BeatmapSet set = Packed();
            using var small = new ChartSoundLoader(audio, 1);

            small.Want(Request(set));
            HangGuard.Until(() =>
            {
                small.Update();
                return small.IsReady;
            }, "the load to be refused");

            Assert.That(small.Bank, Is.Null);
            AssertNothingHolds(set.ArchivePath!);
        }

        [Test]
        public void AnArchiveIsClosedWhenItsLoadIsStopped()
        {
            BeatmapSet set = Packed();
            using var loaded = new ManualResetEventSlim();
            using var stopped = new ManualResetEventSlim();
            KeySoundBank? bank = null;
            loader.BankLoaded = made =>
            {
                bank = made;
                loaded.Set();
                HangGuard.Wait(stopped, "the load to be stopped");
            };
            loader.Want(Request(set));
            loader.Update();
            HangGuard.Wait(loaded, "the sounds to be decoded");

            loader.Want(null);
            stopped.Set();

            // The sounds nobody takes are freed after the load has ended.
            HangGuard.Until(() => bank!.SampleHandle(1) == 0, "the stopped load to end");
            AssertNothingHolds(set.ArchivePath!);
        }

        [Test]
        public void AMapsArchiveIsClosedOnceItsHitSoundsAreLoaded()
        {
            string map = HitSoundTestKit.Write(root, new[] { HitSoundTestKit.Tap(1000, HitSoundTestKit.Clap) }, true,
                new Dictionary<string, byte[]> { ["hitsounds/soft-hitclap.wav"] = HitSoundTestKit.Tone(880) });
            BeatmapSet set = HitSoundTestKit.Read(map);
            HitSoundPlan plan = HitSoundPlan.Of(set.Difficulties[0], set.Meta.HasCustomHitsounds)!;

            Load(ChartSoundRequest.OfHitSounds(set, set.Difficulties[0], plan));

            Assert.That(loader.Bank!.LoadedCount, Is.EqualTo(1));
            AssertNothingHolds(map);
        }

        [TestCase(0L, 1_000_000_000L)]
        [TestCase(8_000_000_000L, 1_000_000_000L)]
        [TestCase(64_000_000_000L, KeySoundBank.MaxBankBytes)]
        public void TheSoundsOfAChartMayTakeAnEighthOfTheMemory(long memory, long limit)
        {
            Assert.That(ChartSoundLoader.BankByteLimit(memory), Is.EqualTo(limit));
        }

        [Test]
        public void MusicThatCouldNotBeMadeIsTriedAgainOnReturning()
        {
            BeatmapSet away = BmsTestSong.Write(root, "away");
            BeatmapSet other = BmsTestSong.Write(root, "other");
            var sounds = Directory.GetFiles(away.FolderPath, "*.wav").ToDictionary(file => file, File.ReadAllBytes);
            foreach (string file in sounds.Keys) File.Delete(file);
            Load(Request(away));
            Assert.That(loader.Music, Is.Null);

            Load(Request(other));
            foreach (var (file, content) in sounds) File.WriteAllBytes(file, content);
            Load(Request(away));

            Assert.That(loader.Music, Is.Not.Null);
        }

        [Test]
        public void ARefusedLoadIsTriedAgainOnReturning()
        {
            BeatmapSet first = BmsTestSong.Write(root, "first");
            BeatmapSet second = BmsTestSong.Write(root, "second");
            using var small = new ChartSoundLoader(audio, 1);
            small.Want(Request(first));
            HangGuard.Until(() =>
            {
                small.Update();
                return small.IsReady;
            }, "the load to be refused");

            small.Want(Request(second));
            small.Want(Request(first));

            Assert.That(small.IsReady, Is.False, "the refusal of the earlier visit does not stand");
        }

        [Test]
        public void ASoundPlacedTwiceAtOneMomentIsMixedOnce()
        {
            var chart = new BeatmapDifficulty
            {
                Notes = new List<HitNote>
                {
                    new() { StartTime = TimeSpan.FromSeconds(1), Sound = new NoteSound(1, 0.5f) },
                    new() { StartTime = TimeSpan.FromSeconds(1), Column = 1, Sound = new NoteSound(1, 0.75f) },
                    new() { StartTime = TimeSpan.FromSeconds(2), Sound = new NoteSound(2, 1f) },
                    new()
                    {
                        StartTime = TimeSpan.FromSeconds(3), EndTime = TimeSpan.FromSeconds(4), TypeString = "hold",
                        Sound = new NoteSound(3, 1f, 3, 1f)
                    }
                },
                BackgroundSounds = new[]
                {
                    new BackgroundSound(TimeSpan.FromSeconds(2).Ticks, 2, 0.25f),
                    new BackgroundSound(TimeSpan.FromSeconds(2).Ticks, 2, 0.5f)
                }
            };

            var (background, notes) = ChartSoundLoader.Events(chart);

            Assert.That(background, Is.EqualTo(new[] { new KeySoundEvent(2000, 2, 1f) }), "at the loudest of its volumes");
            Assert.That(notes, Is.EqualTo(new[] { new KeySoundEvent(1000, 1, 0.75f), new KeySoundEvent(3000, 3, 1f) }));
        }

        [Test, NonParallelizable]
        public void SoundsBeyondTheMixersLengthAreSaidInTheLog()
        {
            BeatmapSet set = BmsTestSong.Write(root);
            BeatmapDifficulty chart = set.Difficulties[0];
            chart.BackgroundSounds = chart.BackgroundSounds
                .Append(new BackgroundSound(TimeSpan.FromMinutes(31).Ticks, 1, 1f))
                .ToArray();
            var log = new StringWriter();
            TextWriter console = Console.Out;
            Console.SetOut(TextWriter.Synchronized(log));
            try
            {
                Load(Request(set));
            }
            finally
            {
                Console.SetOut(console);
            }

            Assert.That(log.ToString(), Does.Contain("ERR_AUDIO_KEYSOUND_CHART_TOO_LONG: 1 sounds"));
            Assert.That(loader.Music, Is.Not.Null);
        }

        [Test]
        public void APlayedSoundRingsAtTheMusicsLevelAndAllocatesNothing()
        {
            BeatmapSet set = BmsTestSong.Write(root);
            Load(Request(set));
            int sample = loader.Bank!.SampleHandle(3);
            loader.Play(3, 1f);
            Assert.That(Bass.SampleGetChannels(sample), Is.Not.Null.And.Not.Empty, "ringing when the call returns");

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) loader.Play(3, 1f);
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.That(after - before, Is.Zero);

            loader.StopAll();
            int channel = loader.Bank.Play(3, audio.GetEffectiveMusicVolume());
            Bass.ChannelGetAttribute(channel, ChannelAttribute.Volume, out float level);
            Assert.That(level, Is.EqualTo(audio.GetEffectiveMusicVolume() * loader.Bank.Gain).Within(0.001f));
        }
    }
}
