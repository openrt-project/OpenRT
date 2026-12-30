using System;
using System.IO;
using System.Reflection;
using System.Threading;
using ManagedBass;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Timing;

namespace OpenRT.Tests
{
    /// <summary>The clock of a play when the music ends before the notes, is missing, or fails.</summary>
    [TestFixture]
    public class SongClockTests
    {
        private AudioManager audio = null!;
        private string root = "";
        private double wall;

        [SetUp]
        public void SetUp()
        {
            wall = 50_000.0;
            root = Path.Combine(Path.GetTempPath(), "openrt-song-clock-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS is not available in this test environment");
        }

        [TearDown]
        public void TearDown()
        {
            audio.Dispose();
            Directory.Delete(root, recursive: true);
        }

        private string Wav(double seconds)
        {
            const int sampleRate = 44100;
            int samples = (int)(sampleRate * seconds);
            string path = Path.Combine(root, $"{Guid.NewGuid():N}.wav");
            using var writer = new BinaryWriter(File.Create(path));
            writer.Write("RIFF"u8.ToArray());
            writer.Write(36 + samples * 2);
            writer.Write("WAVEfmt "u8.ToArray());
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(sampleRate);
            writer.Write(sampleRate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8.ToArray());
            writer.Write(samples * 2);
            writer.Write(new byte[samples * 2]);
            return path;
        }

        private AudioTrack Track(double seconds, double rate = 1.0, bool preservePitch = true)
        {
            var track = audio.LoadTrack(Wav(seconds))!;
            track.SetRate(rate, preservePitch);
            return track;
        }

        private SongClock Clock(AudioTrack? track, double rateWithoutTrack = 1.0) => new(track, rateWithoutTrack, () => wall);

        // The limit only keeps a broken clock from hanging the run; no result depends on how long the wait took.
        private static void Until(Func<bool> condition, Action? each = null)
        {
            var guard = System.Diagnostics.Stopwatch.StartNew();
            while (!condition())
            {
                Assert.That(guard.Elapsed, Is.LessThan(TimeSpan.FromSeconds(60)), "the awaited state never came");
                each?.Invoke();
                Thread.Sleep(1);
            }
        }

        /// <summary>Reads the clock until its track has played out, checking that it never goes back.</summary>
        private static double PlayOut(SongClock clock)
        {
            double last = clock.CurrentTime;
            Until(() => clock.MusicEnded, () =>
            {
                double now = clock.CurrentTime;
                Assert.That(now, Is.GreaterThanOrEqualTo(last));
                last = now;
            });
            double end = clock.CurrentTime;
            Assert.That(end, Is.GreaterThanOrEqualTo(last));
            return end;
        }

        [TestCase(0.75, true)]
        [TestCase(1.0, true)]
        [TestCase(1.5, true)]
        [TestCase(0.75, false)]
        [TestCase(1.5, false)]
        public void AfterTheTrackEndsTheClockRunsOnWithoutAJumpAtTheTracksSpeed(double rate, bool preservePitch)
        {
            var track = Track(1.0, rate, preservePitch);
            var clock = Clock(track);
            clock.Seek(0.0);

            double end = PlayOut(clock);

            Assert.That(end, Is.InRange(900.0, 1000.5), "it takes over at the position the track reached");
            Assert.That(clock.CurrentTime, Is.EqualTo(end), "no wall time has passed, so no song time has");
            wall += 4000.0;
            Assert.That(clock.CurrentTime, Is.EqualTo(end + 4000.0 * rate).Within(1e-6));
            Assert.That(clock.IsRunning, Is.True);
            Assert.That(clock.Rate, Is.EqualTo(rate));
        }

        [TestCase(0.75)]
        [TestCase(1.0)]
        [TestCase(1.5)]
        public void WithoutATrackTheClockRunsAtTheGivenSpeed(double rate)
        {
            var clock = Clock(null, rate);
            clock.Seek(0.0);

            wall += 6000.0;

            Assert.That(clock.CurrentTime, Is.EqualTo(6000.0 * rate).Within(1e-6));
            Assert.That(clock.Rate, Is.EqualTo(rate));
            Assert.That(clock.IsRunning, Is.True);
            Assert.That(clock.MusicEnded, Is.False, "there is no music to end");
        }

        [Test]
        public void WhileTheTrackPlaysTheClockReadsTheTracksOwnPosition()
        {
            var track = Track(20.0);
            var clock = Clock(track);
            clock.Seek(5000.0);

            for (int i = 0; i < 100; i++)
            {
                wall += 10_000.0;
                double before = track.CurrentTime;
                double read = clock.CurrentTime;
                Assert.That(read, Is.InRange(before, track.CurrentTime), "wall time plays no part while the music runs");
                Thread.Sleep(1);
            }
            Assert.That(clock.MusicEnded, Is.False);
        }

        [Test]
        public void APauseBeforeTheEndHoldsTheClockAndTheMusic()
        {
            var track = Track(20.0);
            var clock = Clock(track);
            clock.Seek(2000.0);

            clock.Pause();
            double frozen = clock.CurrentTime;
            wall += 60_000.0;

            Assert.That(clock.CurrentTime, Is.EqualTo(frozen));
            Assert.That(clock.IsRunning, Is.False);
            Assert.That(track.IsPlaying, Is.False);
            clock.Resume();
            Assert.That(track.IsPlaying, Is.True);
            Until(() => clock.CurrentTime > frozen);
        }

        [Test]
        public void APauseAcrossTheEndDoesNotCountThePausedTime()
        {
            var track = Track(20.0);
            var clock = Clock(track);
            clock.Seek(500.0);
            clock.Pause();
            double frozen = clock.CurrentTime;
            wall += 60_000.0;
            Assert.That(clock.CurrentTime, Is.EqualTo(frozen));
            Assert.That(clock.MusicEnded, Is.False);

            // The stream is moved while it stands still, so the resume crosses its end at once and no delay of the machine can
            // end the track before the pause.
            track.CurrentTime = track.Length - 400.0;
            clock.Resume();
            double end = PlayOut(clock);
            Assert.That(end, Is.LessThanOrEqualTo(track.Length + 0.5), "the pause is not in it");
            wall += 100.0;

            Assert.That(clock.CurrentTime, Is.EqualTo(end + 100.0).Within(1e-6));
        }

        [Test]
        public void APauseAfterTheEndHoldsTheClockAndLeavesTheMusicStopped()
        {
            var track = Track(1.0);
            var clock = Clock(track);
            clock.Seek(0.0);
            double end = PlayOut(clock);

            clock.Pause();
            wall += 60_000.0;
            Assert.That(clock.CurrentTime, Is.EqualTo(end));
            Assert.That(clock.IsRunning, Is.False);
            clock.Resume();
            wall += 100.0;

            Assert.That(clock.CurrentTime, Is.EqualTo(end + 100.0).Within(1e-6));
            Assert.That(track.IsPlaying, Is.False, "a stopped track would start over");
        }

        [Test]
        public void ASeekCanCrossTheEndOfTheTrackBothWays()
        {
            // Long enough that no delay of the machine plays it out between a seek and the reading after it.
            var track = Track(20.0);
            var clock = Clock(track);
            clock.Seek(0.0);

            clock.Seek(25_000.0);
            Assert.That(clock.CurrentTime, Is.EqualTo(25_000.0));
            Assert.That(track.IsPlaying, Is.False, "past the end there is nothing to hear");
            wall += 200.0;
            Assert.That(clock.CurrentTime, Is.EqualTo(25_200.0).Within(1e-6));
            Assert.That(clock.MusicEnded, Is.True);

            clock.Seek(200.0);
            Assert.That(track.IsPlaying, Is.True);
            Assert.That(clock.CurrentTime, Is.InRange(200.0, 15_000.0));
            Assert.That(clock.MusicEnded, Is.False);

            clock.Seek(track.Length - 400.0);
            Assert.That(PlayOut(clock), Is.InRange(track.Length - 100.0, track.Length + 0.5));

            clock.Seek(100.0);
            Assert.That(track.IsPlaying, Is.True, "back from a track that played out");
            Assert.That(clock.CurrentTime, Is.InRange(100.0, 15_000.0));
        }

        [Test]
        public void ABackwardSeekWhileTheTrackPlaysTakesTheClockBack()
        {
            var track = Track(20.0);
            var clock = Clock(track);
            clock.Seek(10_000.0);
            Until(() => clock.CurrentTime > 10_000.0);

            clock.Seek(2000.0);

            double back = clock.CurrentTime;
            Assert.That(back, Is.InRange(2000.0, 9000.0));
            Assert.That(track.IsPlaying, Is.True);
            Until(() => clock.CurrentTime > back);
        }

        [Test]
        public void ASeekIntoTheLastMomentOfTheTrackLeavesTheMusicSilent()
        {
            var track = Track(20.0);
            var clock = Clock(track);

            clock.Seek(track.Length - 10_000.0);
            Assert.That(track.IsPlaying, Is.True);
            Assert.That(clock.MusicEnded, Is.False);

            clock.Seek(track.Length - 180.0);
            Assert.That(track.IsPlaying, Is.False);
            Assert.That(clock.MusicEnded, Is.True);
            wall += 500.0;
            Assert.That(clock.CurrentTime, Is.EqualTo(track.Length + 320.0).Within(1e-6));
        }

        [Test]
        public void ATrackThatIsStoppedOnItsWayStopsTheClockForGood()
        {
            var track = Track(20.0);
            var clock = Clock(track);
            clock.Seek(0.0);
            Until(() => clock.CurrentTime > 100.0);

            double reached = clock.CurrentTime;
            track.Stop();
            double held = clock.CurrentTime;
            wall += 60_000.0;

            Assert.That(held, Is.GreaterThanOrEqualTo(reached));
            // A stopped stream's position can still settle by a fraction of a millisecond; wall time adds nothing to it.
            Assert.That(clock.CurrentTime, Is.EqualTo(held).Within(50.0));
            Assert.That(clock.IsRunning, Is.False);
            Assert.That((clock.MusicEnded, clock.MusicLost), Is.EqualTo((false, false)), "neither its end nor its file stopped it");
            clock.Pause();
            clock.Resume();
            Assert.That(track.IsPlaying, Is.False, "the music does not start over");
            Assert.That(clock.CurrentTime, Is.EqualTo(held).Within(50.0));
        }

        [Test]
        public void AFreedTrackNeverTakesTheClockBack()
        {
            var track = Track(20.0);
            var clock = Clock(track);
            clock.Seek(0.0);
            Until(() => clock.CurrentTime > 100.0);
            double reached = clock.CurrentTime;

            track.Dispose();
            wall += 60_000.0;

            Assert.That(clock.CurrentTime, Is.GreaterThanOrEqualTo(reached).And.LessThan(20_000.0));
            Assert.That(clock.IsRunning, Is.False);
            Assert.That((clock.MusicEnded, clock.MusicLost), Is.EqualTo((false, false)), "its device is gone, not its file");
        }

        [Test, NonParallelizable]
        public void MusicThatCouldNotStartStartsWhenTheClockRunsOn()
        {
            var track = Track(20.0);
            var clock = Clock(track);
            Bass.CurrentDevice = audio.Device;
            Assert.That(Bass.Pause(), Is.True);
            try
            {
                clock.Seek(5_000.0);
                Assert.That(clock.IsRunning, Is.False, "BASS starts nothing on a stopped output");
                Assert.That(clock.MusicLost, Is.False);
                Bass.Start();

                clock.Pause();
                clock.Resume();

                Assert.That(clock.IsRunning, Is.True);
                Until(() => clock.CurrentTime > 5_100.0);
                Assert.That(clock.CurrentTime, Is.LessThan(15_000.0), "it starts where it was sent");
            }
            finally
            {
                Bass.Start();
            }
        }

        [Test, NonParallelizable]
        public void APauseWhileTheOutputIsStoppedHoldsWhenItIsBack()
        {
            var track = Track(20.0);
            var clock = Clock(track);
            clock.Seek(0.0);
            Until(() => clock.CurrentTime > 100.0);
            Bass.CurrentDevice = audio.Device;
            Assert.That(Bass.Pause(), Is.True);
            try
            {
                clock.Pause();
                Bass.Start();

                Assert.That(track.IsPlaying, Is.False, "no music runs under the pause menu");
            }
            finally
            {
                Bass.Start();
            }
        }

        [Test, NonParallelizable]
        public void AStoppedOutputHoldsTheClock([Values] bool pausesItsMusic)
        {
            var track = Track(20.0);
            var clock = Clock(track);
            clock.Seek(0.0);
            Until(() => clock.CurrentTime > 100.0);
            Bass.CurrentDevice = audio.Device;
            Assert.That(pausesItsMusic ? Bass.Pause() : Bass.Stop(), Is.True);
            try
            {
                double held = clock.CurrentTime;
                wall += 60_000.0;

                Assert.That(clock.CurrentTime, Is.EqualTo(held).Within(50.0));
                Assert.That(clock.IsRunning, Is.False);
                Assert.That((clock.MusicEnded, clock.MusicLost), Is.EqualTo((false, false)));

                Bass.Start();
                Assert.That((clock.IsRunning, clock.MusicEnded, clock.MusicLost), Is.EqualTo((pausesItsMusic, false, false)));
            }
            finally
            {
                Bass.Start();
            }
        }

        [Test]
        public void ADeviceThatGoesJustAfterItWasAskedForLosesAndEndsNothing()
        {
            var track = Track(20.0);
            bool present = true;
            var clock = new SongClock(track, 1.0, () => wall, () => present);
            clock.Seek(25_000.0);
            _ = clock.CurrentTime;
            clock.Seek(500.0);

            present = false;
            wall += 100.0;
            track.Stop();
            _ = clock.CurrentTime;

            Assert.That((clock.MusicEnded, clock.MusicLost), Is.EqualTo((false, false)));
        }

        [TestCase(20.0)]
        [TestCase(0.1)]
        public void MusicThatHasNotStartedYetIsNeitherLostNorOver(double seconds)
        {
            var clock = Clock(Track(seconds));
            wall += 60_000.0;

            Assert.That((clock.MusicLost, clock.IsRunning, clock.CurrentTime, clock.MusicEnded), Is.EqualTo((false, false, 0.0, false)));
        }

        [TestCase(1.0)]
        [TestCase(1.5)]
        public void WithoutSoundTheClockGoesOnFromItsPlaceAndTheMusicFollowsOnceItIsBack(double rate)
        {
            var track = Track(60.0, rate);
            bool gone = false;
            var clock = new SongClock(track, 1.0, () => wall, withoutSound: () => gone);
            clock.Seek(0.0);
            Until(() => clock.CurrentTime > 100.0);
            clock.Pause();
            double held = clock.CurrentTime;

            gone = true;
            wall += 30_000.0;
            clock.Resume();
            Assert.That(clock.CurrentTime, Is.EqualTo(held), "the pause is no time played");
            wall += 5000.0;

            Assert.That(clock.CurrentTime, Is.EqualTo(held + 5000.0 * rate).Within(1e-6));
            Assert.That((clock.IsRunning, clock.Rate, clock.MusicEnded, track.IsPlaying), Is.EqualTo((true, rate, false, false)));

            clock.Pause();
            gone = false;
            wall += 30_000.0;
            clock.Resume();

            Assert.That((clock.IsRunning, track.IsPlaying), Is.EqualTo((true, true)));
            Assert.That(track.CurrentTime, Is.GreaterThan(held + 5000.0 * rate - 1.0), "the music is where the notes are");
            Assert.That(clock.CurrentTime, Is.InRange(held + 5000.0 * rate, held + 20_000.0 * rate));
        }

        [Test]
        public void MusicThatEndsWhileNothingIsHeardStaysOver()
        {
            var track = Track(2.0);
            bool gone = true;
            var clock = new SongClock(track, 1.0, () => wall, withoutSound: () => gone);
            clock.Seek(0.0);
            Assert.That(clock.MusicEnded, Is.False);

            wall += 2500.0;
            Assert.That((clock.CurrentTime, clock.MusicEnded, clock.IsRunning), Is.EqualTo((2500.0, true, true)));
            clock.Pause();
            gone = false;
            clock.Resume();

            Assert.That((track.IsPlaying, clock.MusicEnded), Is.EqualTo((false, true)));
            wall += 1000.0;
            Assert.That(clock.CurrentTime, Is.EqualTo(3500.0).Within(1e-6));
        }

        [Test]
        public void MusicHandedOverLaterSetsInWhereTheClockIs()
        {
            bool gone = true;
            var clock = new SongClock(null, 1.0, () => wall, withoutSound: () => gone);
            clock.Seek(0.0);
            wall += 4000.0;
            clock.Pause();

            var track = Track(60.0);
            gone = false;
            clock.Attach(track);
            Assert.That((clock.CurrentTime, track.IsPlaying), Is.EqualTo((4000.0, false)));
            clock.Resume();

            Assert.That(track.IsPlaying, Is.True);
            Assert.That(track.CurrentTime, Is.GreaterThan(3999.0));
            Assert.That(clock.CurrentTime, Is.InRange(4000.0, 20_000.0));
        }

        [Test]
        public void ADeviceThatIsGoneAfterTheTrackEndedStopsTheClock()
        {
            var track = Track(1.0);
            var clock = Clock(track);
            clock.Seek(0.0);
            double end = PlayOut(clock);

            // A freed stream answers for its device as a stream on a removed device does: there is none.
            track.Dispose();
            wall += 60_000.0;

            Assert.That(clock.CurrentTime, Is.EqualTo(end));
            Assert.That(clock.IsRunning, Is.False);
        }

        [Test]
        public void TheDeviceIsAskedForFourTimesASecondOnceTheMusicIsOver()
        {
            var track = Track(1.0);
            int asked = 0;
            bool present = true;
            var clock = new SongClock(track, 1.0, () => wall, () =>
            {
                asked++;
                return present;
            });
            clock.Seek(3000.0);

            // One second of play at 1,000 ticks a second, with the clock read as often as a tick reads it.
            void Second()
            {
                for (int i = 0; i < 1000; i++)
                {
                    wall += 1.0;
                    _ = clock.CurrentTime;
                    _ = clock.IsRunning;
                }
            }

            Second();
            Assert.That(asked, Is.InRange(4, 5));
            Assert.That(clock.CurrentTime, Is.EqualTo(4000.0).Within(1e-6));

            present = false;
            Second();
            double held = clock.CurrentTime;
            Assert.That(held, Is.InRange(4000.0, 4250.0), "the loss is noticed within a quarter of a second");
            Assert.That(clock.IsRunning, Is.False);
            Second();
            Assert.That(clock.CurrentTime, Is.EqualTo(held));

            present = true;
            Second();
            Assert.That(clock.CurrentTime, Is.InRange(held + 750.0, held + 1000.0), "it runs on from where it was held");
            Assert.That(clock.IsRunning, Is.True);
        }

        [Test]
        public void ATrackWithoutSoundIsOverAtOnce()
        {
            var track = Track(0.0);
            Assert.That(track.Length, Is.Zero);
            var clock = Clock(track);
            clock.Seek(0.0);

            PlayOut(clock);
            double end = clock.CurrentTime;
            wall += 5000.0;

            Assert.That(clock.CurrentTime, Is.EqualTo(end + 5000.0).Within(1e-6));
        }

        // ---------------------------------------------------------------- the play

        private static void SetField(Game game, string name, object? value) =>
            typeof(Game).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(game, value);

        private static T GetField<T>(Game game, string name) =>
            (T)typeof(Game).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(game)!;

        private static object? Invoke(Game game, string name, params object?[] arguments) =>
            typeof(Game).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, arguments);

        /// <summary>A game with what starting a play needs, without a window.</summary>
        private Game NewGame(ModManager mods)
        {
            var game = new Game(new StorageLocation(root, StorageKind.Temporary));
            var skins = new SkinManager(Path.Combine(root, "Skins"));
            var scores = new ScoreProcessor();
            var playfield = new PlayfieldDrawable(skins, audio, scores);
            SetField(game, "audioManager", audio);
            SetField(game, "skinManager", skins);
            SetField(game, "scoreProcessor", scores);
            SetField(game, "modManager", mods);
            SetField(game, "playfield", playfield);
            SetField(game, "autoplay", new AutoplayEngine(playfield, null!, scores) { IsEnabled = false });
            return game;
        }

        /// <summary>The play's clock on the test's wall time, so no delay of the machine carries it past a note's window.</summary>
        private SongClock OnTestWall(Game game)
        {
            var song = GetField<SongClock>(game, "songClock");
            typeof(SongClock).GetField("wallMs", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(song, (Func<double>)(() => wall));
            return song;
        }

        /// <summary>A play of a typing chart with a note at each of <paramref name="noteMs"/>, started the way the game starts one.</summary>
        private Game StartPlayAtRate(AudioTrack? music, ModManager mods, int ratePermille, params int[] noteMs)
        {
            var game = NewGame(mods);
            if (ratePermille != PlaybackSpeed.DefaultPermille)
                SetField(game, "playbackRatePermille", PlaybackSpeed.NormalizePermille(ratePermille));
            var difficulty = new BeatmapDifficulty { Name = "Tail", IsLoaded = true };
            foreach (int ms in noteMs)
                difficulty.Notes.Add(new HitNote { Key = "A", StartTime = ChartTime.FromMilliseconds(ms), TypeString = "tap" });
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Short Song" }, AudioFilePath = music == null ? null : "song.wav" };

            Invoke(game, "ApplyChart", set, difficulty, music, true, false, PlayStart.First);
            Invoke(game, "ResetPlayEnd", difficulty);
            return game;
        }

        private Game StartPlay(AudioTrack? music, ModManager mods, params int[] noteMs) =>
            StartPlayAtRate(music, mods, PlaybackSpeed.DefaultPermille, noteMs);

        /// <summary>One update tick of the clock and the end-of-play check; returns the song time.</summary>
        private static double Tick(Game game)
        {
            var master = GetField<InterpolatingFramedClock>(game, "masterClock");
            master.ProcessFrame();
            Invoke(game, "UpdatePlayEnd", master.CurrentTime);
            return master.CurrentTime;
        }

        private static bool PlayEnded(Game game) => !double.IsNaN(GetField<double>(game, "resultsDueMs"));

        [Test]
        public void APlayGoesOnAfterTheMusicUntilTheLastNoteCanNoLongerBeHit()
        {
            var track = Track(1.0);
            using var game = StartPlay(track, new ModManager(), 500, 5000);
            var leadIn = GetField<LeadInClock>(game, "leadIn");
            var song = OnTestWall(game);
            leadIn.StartAt(0.0);

            Until(() => song.MusicEnded, () => Tick(game));
            Tick(game);
            Assert.That(PlayEnded(game), Is.False, "the note at 5 s is still to come");

            // Only the wall moves from here on, so a clock that stopped with the music would never get to the note.
            wall += 5000.0 - song.CurrentTime;
            Tick(game);
            Assert.That(PlayEnded(game), Is.False, "its window is still open");

            wall += 1000.0;
            Tick(game);
            Assert.That(PlayEnded(game), Is.True);
        }

        [Test]
        public void APlayInALaneModeGoesOnAfterTheMusic()
        {
            using var game = NewGame(new ModManager());
            // The background work a play pauses does not exist without a window.
            SetField(game, "ratingsPausedForPlay", true);
            var difficulty = new BeatmapDifficulty
            {
                Name = "Tail 4K", Mode = GameMode.Vsrg, KeyCount = 4, IsLoaded = true, ChartHash = new string('5', 64),
                Notes = new System.Collections.Generic.List<HitNote>
                {
                    new() { Column = 0, StartTime = ChartTime.FromMilliseconds(500), TypeString = "tap" },
                    new() { Column = 1, StartTime = ChartTime.FromMilliseconds(5000), TypeString = "tap" }
                }
            };
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Short Song" }, AudioFilePath = Wav(1.0) };
            difficulty.ParentSet = set;
            set.Difficulties.Add(difficulty);

            game.StartGameplay(set, difficulty);
            var song = OnTestWall(game);
            var leadIn = GetField<LeadInClock>(game, "leadIn");
            leadIn.StartAt(0.0);
            Until(() => song.MusicEnded, () => Tick(game));
            Tick(game);
            Assert.That(PlayEnded(game), Is.False, "the note at 5 s is still to come");

            wall += 6000.0 - song.CurrentTime;
            Tick(game);
            Assert.That(PlayEnded(game), Is.True);
        }

        [Test]
        public void AChartWithNothingToJudgeEndsWithItsMusic()
        {
            // Long enough that no delay of the machine plays it out before the first check.
            var track = Track(20.0);
            using var game = StartPlay(track, new ModManager());
            var song = GetField<SongClock>(game, "songClock");
            GetField<LeadInClock>(game, "leadIn").StartAt(0.0);
            Tick(game);
            Assert.That(PlayEnded(game), Is.False);

            track.CurrentTime = track.Length - 400.0;
            Until(() => song.MusicEnded, () => Tick(game));
            Tick(game);

            Assert.That(PlayEnded(game), Is.True);
        }

        [Test]
        public void ACutOffPlayIsNeverOver()
        {
            var track = Track(20.0);
            using var game = StartPlay(track, new ModManager(), 500, 5000);
            // On the test's wall time, a clock that ran on would be far past the notes at once.
            OnTestWall(game);
            GetField<LeadInClock>(game, "leadIn").StartAt(0.0);
            Until(() => Tick(game) > 100.0);

            track.Stop();
            for (int i = 0; i < 10; i++)
            {
                wall += 60_000.0;
                Assert.That(Tick(game), Is.LessThan(20_000.0));
            }

            Assert.That(PlayEnded(game), Is.False);
        }

        [Test]
        public void APlayWithoutATrackRunsAtTheSelectedSpeed()
        {
            var mods = new ModManager();
            mods.ActiveMode = GameMode.Typing;

            using var game = StartPlayAtRate(null, mods, 1500, 500);

            Assert.That(GetField<InterpolatingFramedClock>(game, "masterClock").Rate, Is.EqualTo(1.5));
        }
    }
}
