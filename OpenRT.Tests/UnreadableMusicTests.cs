using System.Numerics;
using ManagedBass;
using ManagedBass.Fx;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Recording;
using OpenRT.Input;
using OpenRT.Tests.Gameplay;
using OpenRT.Timing;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// A song whose file can no longer be read while it plays, as on a drive that is unplugged, beside one whose music only
    /// ends early. The files fail on demand; the "No sound" device plays them in real time.
    /// </summary>
    [TestFixture, NonParallelizable]
    public class UnreadableMusicTests
    {
        /// <summary>A song's file in memory whose reads can be made to fail.</summary>
        internal sealed class DyingFile : MemoryStream
        {
            private int failures;
            private int readsInVain;
            private long shrunkTo = long.MaxValue;

            public DyingFile(byte[] content) : base(content, 0, content.Length, writable: false) { }

            /// <summary>Every read fails while this is true, and nothing tells the length, as while the drive is away.</summary>
            public volatile bool Gone;

            /// <summary>How long a read takes to fail while the file is <see cref="Gone"/>.</summary>
            public int MsToFail { get; init; }

            /// <summary>How many reads have failed because the file was <see cref="Gone"/>.</summary>
            public int ReadsInVain => Volatile.Read(ref readsInVain);

            /// <summary>Whether the place to read from cannot be set.</summary>
            public volatile bool StuckInPlace;

            /// <summary>Reads wait for this, as on a drive that takes its time.</summary>
            public ManualResetEventSlim? Answers { get; set; }

            /// <summary>Reads fail from this position on.</summary>
            public long GoneFrom { get; init; } = long.MaxValue;

            /// <summary>Where the reads that <see cref="Fail"/> asks for begin to fail.</summary>
            public long FailuresFrom { get; init; }

            /// <summary>The next reads from <see cref="FailuresFrom"/> on fail, and the ones after them work again.</summary>
            public void Fail(int times) => Volatile.Write(ref failures, times);

            /// <summary>The file ends here from now on, as one that is being written again.</summary>
            public void Shrink() => Volatile.Write(ref shrunkTo, Position);

            public bool ReadToItsEnd => Position == base.Length;

            /// <summary>What a failure throws.</summary>
            public Type Throws { get; init; } = typeof(IOException);

            /// <summary>The first failing read closes the file, as .NET does when the system calls its handle invalid.</summary>
            public bool ClosesItself { get; init; }

            /// <summary>Whether the file does not tell where it stands.</summary>
            public bool HidesItsPlace { get; init; }

            /// <summary>How many of the next questions for the length fail.</summary>
            public int LengthFailures { get; set; }

            private Exception Failure() => (Exception)Activator.CreateInstance(Throws, "the drive did not answer")!;

            private Exception FailingRead()
            {
                if (ClosesItself) Dispose();
                return Failure();
            }

            public override long Length
            {
                get
                {
                    if (Gone || (base.Position >= FailuresFrom && FailuresLeft > 0) || LengthFailures-- > 0) throw Failure();
                    return Math.Min(base.Length, Volatile.Read(ref shrunkTo));
                }
            }

            public override long Position
            {
                get => HidesItsPlace ? throw Failure() : base.Position;
                set
                {
                    if (StuckInPlace) throw Failure();
                    base.Position = value;
                }
            }

            public int FailuresLeft => Math.Max(0, Volatile.Read(ref failures));

            public override int Read(Span<byte> buffer)
            {
                // An exception of the test must not reach BASS, whose thread this is.
                Answers?.Wait(HangGuard.Limit);
                ObjectDisposedException.ThrowIf(!CanRead, this);
                if (Gone)
                {
                    Interlocked.Increment(ref readsInVain);
                    Thread.Sleep(MsToFail);
                }
                if (Gone || base.Position >= GoneFrom) throw FailingRead();
                if (base.Position >= FailuresFrom && Volatile.Read(ref failures) > 0 && Interlocked.Decrement(ref failures) >= 0)
                    throw FailingRead();
                long left = Math.Min(GoneFrom, Volatile.Read(ref shrunkTo)) - base.Position;
                return left <= 0 ? 0 : base.Read(buffer[..(int)Math.Min(buffer.Length, left)]);
            }
        }

        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        private string root = "";
        private AudioManager audio = null!;
        private double wall;
        private DyingFile? song;
        private bool driveGone;
        private int openedOn;
        private PlayToTheEnd? game;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            canvas?.Dispose();
            canvas = null;
        }

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-unreadable-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS audio device not available in this test environment");
            wall = 50_000.0;
            song = null;
            driveGone = false;
            game = null;
        }

        [TearDown]
        public void TearDown()
        {
            game?.Dispose();
            audio.Dispose();
            Directory.Delete(root, recursive: true);
        }

        // ---------------------------------------------------------------- the track and the clock

        private static byte[] Wave(double seconds, double claimed = 0)
        {
            byte[] wave = PcmAudio.NewWave((int)(44100 * Math.Max(seconds, claimed)), 1, 44100);
            Array.Resize(ref wave, PcmAudio.WaveHeaderBytes + (int)(44100 * seconds) * 2);
            return wave;
        }

        // Silent MPEG-1 layer III frames of 128 kbit/s at 44.1 kHz.
        internal static byte[] SilentMp3(int seconds)
        {
            const int frameBytes = 417;
            var file = new byte[seconds * 44100 / 1152 * frameBytes];
            for (int at = 0; at < file.Length; at += frameBytes)
                ((ReadOnlySpan<byte>)[0xFF, 0xFB, 0x90, 0xC0]).CopyTo(file.AsSpan(at));
            return file;
        }

        public enum Format { Wav, Mp3, Ogg }

        // Three seconds of silence. BASS reads the OGG file whole at once, so it can only fail from its start or on a skip.
        private static byte[] Song(Format format) => format switch
        {
            Format.Wav => Wave(SilentOgg.Seconds),
            Format.Mp3 => SilentMp3(3),
            _ => SilentOgg.File()
        };

        private AudioTrack Open(DyingFile file, string extension = ".wav")
        {
            // The game looks for the file before it opens it.
            string path = Path.Combine(root, Guid.NewGuid().ToString("N") + extension);
            File.WriteAllBytes(path, []);
            audio.OpenSong = _ => file;
            return audio.LoadTrack(path)!;
        }

        private (AudioTrack Track, DyingFile File, SongClock Clock) Playing(byte[] content, double rate = 1.0)
        {
            var file = new DyingFile(content);
            var track = Open(file);
            track.SetRate(rate);
            var clock = new SongClock(track, 1.0, () => wall);
            clock.Seek(0.0);
            HangGuard.Until(() => clock.CurrentTime > 100.0, "the song to play");
            Assert.That(clock.MusicLost, Is.False);
            return (track, file, clock);
        }

        // The clock learns of the end as it is read.
        private static bool HasEnded(SongClock clock)
        {
            _ = clock.CurrentTime;
            return clock.MusicEnded;
        }

        // Follows the clock until the song is over, which must not count as lost at any time.
        private static double PlayOut(SongClock clock)
        {
            HangGuard.Until(() =>
            {
                Assert.That(clock.MusicLost, Is.False);
                return HasEnded(clock);
            }, "the song to play out");
            return clock.CurrentTime;
        }

        private void AssertRunsOnFrom(double end, SongClock clock)
        {
            wall += 5000.0;
            Assert.That((clock.MusicLost, clock.IsRunning), Is.EqualTo((false, true)));
            Assert.That(clock.CurrentTime, Is.EqualTo(end + 5000.0).Within(1e-6));
        }

        [TestCase(0.5)]
        [TestCase(1.0)]
        [TestCase(2.0)]
        public void AFileThatGoesAwayLosesTheMusicAndHoldsTheClock(double rate)
        {
            var (track, file, clock) = Playing(Wave(20), rate);

            file.Gone = true;
            // The tempo stream may still hold a last bit of sound when the reads are given up.
            HangGuard.Until(() => clock.MusicLost && track.IsStopped, "the music to be lost and silent");

            double held = clock.CurrentTime;
            wall += 60_000.0;
            // A stopped stream's position can still settle by a fraction of a millisecond.
            Assert.That(clock.CurrentTime, Is.EqualTo(held).Within(1.0));
            Assert.That(held, Is.LessThan(track.Length - MusicTiming.EndToleranceMs));
            Assert.That((clock.IsRunning, clock.MusicEnded), Is.EqualTo((false, false)));
        }

        [Test]
        public void AFileThatIsGoneBeforeTheMusicStartsLosesIt([Values] Format format, [Values(0.0, 1500.0)] double from)
        {
            var file = new DyingFile(Song(format));
            var track = Open(file);
            var clock = new SongClock(track, 1.0, () => wall);

            file.Gone = true;
            clock.Seek(from);

            HangGuard.Until(() => clock.MusicLost, "the music to be lost");
            if (format == Format.Wav)
            {
                // BASS stops WAV once SoundTouch drains; the clock must stay lost and not running meanwhile.
                HangGuard.Until(() =>
                {
                    Assert.That((clock.MusicLost, clock.IsRunning), Is.EqualTo((true, false)));
                    return track.IsStopped;
                }, "the lost stream to stop");
            }
            Assert.That(clock.CurrentTime, Is.InRange(from, from + 100.0), "at most what was read before");
            Assert.That(clock.IsRunning, Is.False);
        }

        [Test]
        public void AFileWhoseReadsTakeLongToFailIsAskedTwice([Values] Format format)
        {
            var file = new DyingFile(Song(format)) { MsToFail = 450 };
            var clock = new SongClock(Open(file), 1.0, () => wall);

            file.Gone = true;
            clock.Seek(0.0);
            HangGuard.Until(() => clock.MusicLost, "the music to be lost");
            // Time for BASS to ask again.
            Thread.Sleep(300);

            Assert.That(file.ReadsInVain, Is.LessThanOrEqualTo(2), "with the wait before the next, two reads take longer than a second");
        }

        [Test]
        public void ADriveThatComesBackDoesNotPlayLostMusicOn([Values] Format format)
        {
            var file = new DyingFile(Song(format));
            var track = Open(file);
            var clock = new SongClock(track, 1.0, () => wall);
            file.Gone = true;
            clock.Seek(0.0);
            HangGuard.Until(() => clock.MusicLost, "the music to be lost");

            file.Gone = false;
            // Time for BASS to ask again.
            Thread.Sleep(300);

            Assert.That((clock.MusicLost, HasEnded(clock), track.IsPlaying), Is.EqualTo((true, false, false)));
        }

        [Test]
        public void AFileThatWasGivenUpIsNotAskedAgain()
        {
            var file = new DyingFile(Wave(2)) { Gone = true };
            var reads = new FileReads();
            var asks = AudioManager.ReadThrough(file, reads);
            reads.Opened();
            while (asks.Read(IntPtr.Zero, 0, IntPtr.Zero) == 0) { }
            int asked = file.ReadsInVain;

            Assert.That(asks.Read(IntPtr.Zero, 0, IntPtr.Zero), Is.EqualTo(-1));
            Assert.That(file.ReadsInVain, Is.EqualTo(asked));
            file.Gone = false;
            Assert.That((asks.Read(IntPtr.Zero, 0, IntPtr.Zero), asks.Seek(100, IntPtr.Zero), file.Position), Is.EqualTo((-1, false, 0L)));
        }

        [Test]
        public void AFileThatClosesOnAFailingReadIsGivenUpAndLogsThatRead()
        {
            var file = new DyingFile(Wave(2)) { ClosesItself = true };
            var reads = new FileReads();
            var asks = AudioManager.ReadThrough(file, reads);
            reads.Opened();
            file.Gone = true;

            string[] lines = ConsoleLog.LinesWith("ERR_AUDIO_READ_FAILED", () =>
            {
                Assert.That(asks.Read(IntPtr.Zero, 0, IntPtr.Zero), Is.Zero, "it is tried again");
                while (asks.Read(IntPtr.Zero, 0, IntPtr.Zero) == 0) { }
            });

            Assert.That((file.CanRead, file.ReadsInVain, reads.GivenUp), Is.EqualTo((false, 1, true)));
            Assert.That(lines, Has.Length.EqualTo(1));
            Assert.That(lines[0], Does.EndWith("the drive did not answer"));
        }

        [Test]
        public void AFileThatDoesNotTellItsPlaceFailsLikeAnyOther()
        {
            var file = new DyingFile(Wave(2)) { HidesItsPlace = true };
            var reads = new FileReads();
            var asks = AudioManager.ReadThrough(file, reads);
            reads.Opened();

            file.Gone = true;

            Assert.That((asks.Read(IntPtr.Zero, 0, IntPtr.Zero), reads.Failed), Is.EqualTo((0, false)));
        }

        [Test]
        public void AFileThatBassIsDoneWithNeitherFailsNorLogs()
        {
            var reads = new FileReads();
            var asks = AudioManager.ReadThrough(new DyingFile(Wave(2)), reads);
            reads.Opened();

            string[] lines = ConsoleLog.LinesWith("ERR_AUDIO_READ_FAILED", () =>
            {
                asks.Close(IntPtr.Zero);
                Assert.That(asks.Read(IntPtr.Zero, 0, IntPtr.Zero), Is.EqualTo(-1));
                reads.BeginSeek();
                Assert.That(asks.Seek(100, IntPtr.Zero), Is.False);
            });

            Assert.That((reads.Failed, lines.Length), Is.EqualTo((false, 0)));
        }

        // The system refuses the access, cancels the read, or closed the file before.
        [TestCase(typeof(UnauthorizedAccessException))]
        [TestCase(typeof(OperationCanceledException))]
        [TestCase(typeof(ObjectDisposedException))]
        public void EveryFailureOfTheFileIsAFailingReadWhateverWasAsked(Type failure)
        {
            var file = new DyingFile(Wave(2)) { Throws = failure };
            var reads = new FileReads();
            var asks = AudioManager.ReadThrough(file, reads);
            reads.Opened();
            long length = asks.Length(IntPtr.Zero);

            file.Gone = true;
            Assert.That(asks.Read(IntPtr.Zero, 0, IntPtr.Zero), Is.Zero, "it is tried again");
            Assert.That(asks.Length(IntPtr.Zero), Is.EqualTo(length));
            file.StuckInPlace = true;
            reads.BeginSeek();
            Assert.That((asks.Seek(100, IntPtr.Zero), reads.Failed), Is.EqualTo((false, true)));

            Assert.DoesNotThrow(() => AudioManager.ReadThrough(new DyingFile(Wave(2)) { Throws = failure, Gone = true }));
        }

        [Test]
        public void AMomentOfMusicThatCannotBeReadIsLostLikeAnyOther()
        {
            var file = new DyingFile(Wave(0.15));
            var clock = new SongClock(Open(file), 1.0, () => wall);

            file.Gone = true;
            clock.Seek(0.0);

            HangGuard.Until(() => clock.MusicLost || HasEnded(clock), "the music to be over");
            Assert.That((clock.MusicLost, HasEnded(clock)), Is.EqualTo((true, false)));
        }

        [Test]
        public void ASkipOnceTheFileIsGoneLosesTheMusic([Values] Format format)
        {
            var (_, file, clock) = Playing(Song(format));

            file.Gone = true;
            clock.Seek(1500.0);

            HangGuard.Until(() => clock.MusicLost, "the music to be lost");
            Assert.That(clock.CurrentTime, Is.EqualTo(1500.0).Within(1.0));
            Assert.That(clock.IsRunning, Is.False);
        }

        // A WAV is only sent to its new place and read later. The decoders of MP3 and OGG read on the way.
        [Test]
        public void ASkipDuringAShortFaultGoesOnFromItsPlaceOrLosesTheMusic([Values] Format format)
        {
            var (track, file, clock) = Playing(Song(format));

            file.Gone = true;
            clock.Seek(1500.0);
            file.Gone = false;

            Assert.That(clock.MusicLost, Is.EqualTo(format != Format.Wav));
            Assert.That(clock.CurrentTime, Is.GreaterThanOrEqualTo(1500.0));
            if (format != Format.Wav)
            {
                Assert.That(track.IsPlaying, Is.False);
                return;
            }
            Assert.That(track.CurrentTime, Is.GreaterThan(1499.0), "the music plays where the clock says");
            Assert.That(PlayOut(clock), Is.GreaterThanOrEqualTo(track.Length - MusicTiming.EndToleranceMs));
        }

        [Test]
        public void MusicThatCannotReachItsPlacePlaysNowhereElse([Values] Format format)
        {
            var (track, file, clock) = Playing(Song(format));

            file.StuckInPlace = true;
            clock.Seek(1500.0);
            file.StuckInPlace = false;

            Assert.That((clock.MusicLost, clock.IsRunning, track.IsPlaying), Is.EqualTo((true, false, false)));
            clock.Pause();
            clock.Resume();
            Assert.That((clock.MusicLost, clock.IsRunning, track.IsPlaying), Is.EqualTo((true, false, false)));
        }

        // Neither has a read that fails: BASS leaves a damaged page out, and takes the time of the last page for the length.
        [Test]
        public void MusicThatStopsShortOfItsLengthPlaysOnPastItsEnd([Values] bool damaged)
        {
            var (track, _, clock) = Playing(damaged ? SilentOgg.Damaged() : SilentOgg.BeginningAt(600));

            double end = PlayOut(clock);

            Assert.That(end, Is.LessThan(track.Length - MusicTiming.EndToleranceMs), "nothing shows that less than the length is there");
            Assert.That(track.ReadFailed, Is.False);
            AssertRunsOnFrom(end, clock);
        }

        [Test]
        public void ASkipPastTheSoundThatADamagedFileHasRunsOnInSilence()
        {
            var (track, _, clock) = Playing(SilentOgg.Damaged());

            // BASS takes the place for one of the song and stands at the end of its sound, before two seconds.
            clock.Seek(2100.0);

            Assert.That(PlayOut(clock), Is.EqualTo(2100.0));
            Assert.That(track.IsPlaying, Is.False);
            AssertRunsOnFrom(2100.0, clock);

            clock.Seek(500.0);
            Assert.That((HasEnded(clock), track.IsPlaying), Is.EqualTo((false, true)), "the music that is there still plays");
        }

        [Test]
        public void ASkipThatBassRefusesLeavesNoMusicElsewhere()
        {
            var (track, _, clock) = Playing(Wave(20));
            // Without its decoder the track cannot be sent anywhere.
            Bass.StreamFree(BassFx.TempoGetSource(track.ChannelHandle));

            clock.Seek(5000.0);

            Assert.That((clock.MusicLost, clock.MusicEnded, track.IsPlaying), Is.EqualTo((false, true, false)));
            AssertRunsOnFrom(5000.0, clock);
        }

        [Test]
        public void ADriveThatTakesItsTimeNeverLosesTheMusic([Values(Format.Wav, Format.Mp3)] Format format)
        {
            using var answers = new ManualResetEventSlim(true);
            var (track, file, clock) = Playing(format == Format.Wav ? Wave(20) : SilentMp3(20));

            file.Answers = answers;
            answers.Reset();
            HangGuard.Until(() => Bass.ChannelIsActive(track.ChannelHandle) == PlaybackState.Stalled, "the music to run out");
            wall += 60_000.0;
            var whileItWaits = (clock.MusicLost, HasEnded(clock));
            answers.Set();
            Assert.That(whileItWaits, Is.EqualTo((false, false)));

            double held = clock.CurrentTime;
            HangGuard.Until(() => clock.CurrentTime > held + 100.0, "the music to go on");
            Assert.That(clock.MusicLost, Is.False);
        }

        [Test]
        public void AFileThatGoesAwayDuringAPauseLosesTheMusicOnceItGoesOn()
        {
            var (_, file, clock) = Playing(Wave(20));
            clock.Pause();
            file.Gone = true;
            Assert.That(clock.MusicLost, Is.False);

            clock.Resume();

            HangGuard.Until(() => clock.MusicLost, "the music to be lost");
        }

        [Test]
        public void AFileThatBecomesShorterWhileItPlaysLosesTheMusic()
        {
            var (_, file, clock) = Playing(Wave(20));

            file.Shrink();

            HangGuard.Until(() => clock.MusicLost || HasEnded(clock), "the music to be over");
            Assert.That(clock.MusicLost, Is.True);
        }

        [Test]
        public void ALengthThatCannotBeToldOnceEndsNothingLater()
        {
            byte[] content = Wave(3);
            var file = new DyingFile(content) { FailuresFrom = content.Length / 2, LengthFailures = 1 };
            var track = Open(file);
            var clock = new SongClock(track, 1.0, () => wall);
            file.Fail(3);
            clock.Seek(0.0);

            Assert.That(PlayOut(clock), Is.GreaterThanOrEqualTo(track.Length - MusicTiming.EndToleranceMs));
        }

        [TestCase(Format.Wav, true)]
        [TestCase(Format.Wav, false)]
        [TestCase(Format.Mp3, true)]
        [TestCase(Format.Mp3, false)]
        [TestCase(Format.Ogg, true)]
        public void ReadsThatFailAndWorkAgainAreReadPast(Format format, bool atTheStart)
        {
            byte[] content = Song(format);
            var file = new DyingFile(content) { FailuresFrom = atTheStart ? 0 : content.Length / 2 };
            var track = Open(file);
            var clock = new SongClock(track, 1.0, () => wall);
            file.Fail(4);
            clock.Seek(0.0);

            double end = PlayOut(clock);

            Assert.That((file.FailuresLeft, track.ReadFailed), Is.EqualTo((0, false)), "every failing read was asked again");
            Assert.That(end, Is.GreaterThanOrEqualTo(track.Length - MusicTiming.EndToleranceMs));
        }

        // How many failing reads in a row BASS is told to try again.
        private static int TriedAgain(double secondsPerRead)
        {
            var reads = new FileReads();
            reads.Opened();
            int again = 0;
            while (reads.NotRead(TimeSpan.FromSeconds(secondsPerRead)) == 0) again++;
            Assert.That(reads.Failed, Is.True);
            return again;
        }

        [TestCase(0.0, 9)]
        [TestCase(0.3, 2)]
        [TestCase(5.0, 0)]
        public void FailingReadsAreTriedAgainForASecondHoweverLongEachTakes(double secondsPerRead, int again) =>
            Assert.That(TriedAgain(secondsPerRead), Is.EqualTo(again));

        [Test]
        public void AReadThatWorksGivesTheNextFaultItsWholeSecond()
        {
            var reads = new FileReads();
            reads.Opened();
            for (int i = 0; i < 3; i++)
            {
                Assert.That(reads.NotRead(TimeSpan.FromSeconds(0.5)), Is.Zero);
                reads.Succeeded();
            }
            Assert.That(reads.Failed, Is.False);
        }

        [Test]
        public void OnlyAReadOnTheWayToAnotherPlaceIsNotTriedAgain()
        {
            var reads = new FileReads();
            reads.Opened();
            reads.BeginSeek();
            int answer = -1;
            var other = new Thread(() => answer = reads.NotRead(TimeSpan.Zero));
            other.Start();
            other.Join();
            Assert.That((answer, reads.GivenUp), Is.EqualTo((0, false)), "BASS's own thread reads for the old place");

            Assert.That((reads.NotRead(TimeSpan.Zero), reads.GivenUp), Is.EqualTo((-1, true)));
        }

        [Test]
        public void AFileThatCannotBeReadThroughWhenItIsOpenedCountsAsLost()
        {
            byte[] content = SilentMp3(20);
            var track = Open(new DyingFile(content) { GoneFrom = content.Length / 2 }, ".mp3");
            Assert.That(track.Length, Is.LessThan(11_000), "it looks like a whole song of half the length");

            Assert.That(new SongClock(track, 1.0, () => wall).MusicLost, Is.True);
        }

        [Test]
        public void AFailureOfTheOpeningGivesNothingUp()
        {
            var reads = new FileReads();
            Assert.That(reads.NotRead(TimeSpan.Zero), Is.EqualTo(-1));

            reads.Opened();

            Assert.That((reads.Failed, reads.GivenUp), Is.EqualTo((true, false)));
            Assert.That((reads.NotRead(TimeSpan.Zero), reads.GivenUp), Is.EqualTo((0, false)), "a later fault can still pass");
        }

        [Test]
        public void ASongWhoseOpeningFailedOncePlaysWhatItHas()
        {
            byte[] content = SilentMp3(20);
            var file = new DyingFile(content) { FailuresFrom = content.Length / 2 };
            file.Fail(1);
            var track = Open(file, ".mp3");
            Assert.That((file.FailuresLeft, track.ReadFailed), Is.EqualTo((0, true)));

            track.Play();

            HangGuard.Until(() => track.CurrentTime > 500.0, "the song to play");
        }

        [Test]
        public void ASongWhoseOpeningFailedOnceDoesNotHoldUpTheQueue()
        {
            using var library = new MusicTestLibrary();
            var sets = library.Songs("Alpha", "Bravo");
            var player = library.Loaded(sets);
            byte[] content = SilentMp3(3);
            int failures = 1;
            library.Audio.OpenSong = _ =>
            {
                var file = new DyingFile(content) { FailuresFrom = content.Length / 2 };
                file.Fail(failures);
                failures = 0;
                return file;
            };
            MusicTestLibrary.Play(player, sets, "Alpha", Environment.TickCount64);
            Assert.That(library.RequireLoaded().ReadFailed, Is.True);

            HangGuard.Until(() =>
            {
                player.Update(Environment.TickCount64);
                return player.CurrentKey == "Bravo";
            }, "the next song");
        }

        // The game plays the file's own stream when BASS makes no tempo stream over it. The second song is shorter than the
        // tolerance at the end.
        [TestCase(1.0)]
        [TestCase(0.2)]
        public void AStreamWithoutTempoEndsAtItsEndAndNotBeforeItsStart(double seconds)
        {
            audio.UseDevice();
            var reads = new FileReads();
            int stream = AudioManager.OpenStream(new DyingFile(Wave(seconds)), BassFlags.Default, reads);
            reads.Opened();
            using var track = new AudioTrack(stream, null, reads);
            Assert.That(BassFx.TempoGetSource(stream), Is.Zero);
            var clock = new SongClock(track, 1.0, () => wall);
            Assert.That((HasEnded(clock), clock.MusicLost), Is.EqualTo((false, false)));

            clock.Seek(0.0);

            AssertRunsOnFrom(PlayOut(clock), clock);
        }

        [Test]
        public void ATrackThatIsGoneHasNotEnded()
        {
            var track = Open(new DyingFile(Wave(20)));
            var clock = new SongClock(track, 1.0, () => wall, () => true);
            clock.Seek(0.0);

            track.Dispose();

            Assert.That((HasEnded(clock), clock.MusicLost), Is.EqualTo((false, false)));
            Assert.That(new AudioTrack(0).HasEnded, Is.False);
        }

        [Test]
        public void ASongShorterThanItsHeaderSaysPlaysOnPastItsEnd()
        {
            var (_, _, clock) = Playing(Wave(2, claimed: 8));

            AssertRunsOnFrom(PlayOut(clock), clock);
        }

        [Test]
        public void ADriveThatGoesAwayOnceTheSongIsReadChangesNothing([Values] Format format, [Values] bool afterItsEnd)
        {
            var (_, file, clock) = Playing(Song(format));
            if (afterItsEnd) PlayOut(clock);
            else HangGuard.Until(() => file.ReadToItsEnd, "the file to be read to its end");

            file.Gone = true;

            AssertRunsOnFrom(PlayOut(clock), clock);
        }

        // ---------------------------------------------------------------- a play

        // Long after the menu opened, on the clock of the key presses.
        private const double Later = 1e12;

        private RetryTests.Rig Rig => game!.Rig;
        private PauseMenu Menu => Rig.Get<PauseMenu>("pauseMenu");
        private bool Paused => Rig.Get<bool>("paused");

        /// <summary>A game with a chart of eight notes over eight seconds of music, on a drive the test takes away.</summary>
        private BeatmapSet NewGame(GameMode mode = GameMode.Vsrg)
        {
            if (canvas == null) Assert.Ignore("no Vulkan device to draw with");
            game = new PlayToTheEnd(root, audio, canvas);
            Rig.Skins.InitialDelayMs.Value = 0;
            Rig.Skins.RetryDelayMs.Value = 0;
            audio.OpenSong = path =>
            {
                openedOn = Environment.CurrentManagedThreadId;
                if (driveGone) throw new IOException("the drive is gone");
                return song = new DyingFile(File.ReadAllBytes(path));
            };
            return game.Chart(mode);
        }

        /// <summary>A chart whose first note is late enough for its intro to be skipped, to 1100 ms, with three seconds of music.</summary>
        private BeatmapSet WithAnIntro(Format format)
        {
            NewGame();
            audio.OpenSong = _ => song = new DyingFile(Song(format));
            string songs = Path.Combine(root, "intro");
            string folder = Path.Combine(songs, "Paper Satellites");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "song.wav"), []);
            File.WriteAllText(Path.Combine(folder, "a.osu"), "osu file format v14\n\n[General]\nAudioFilename: song.wav\nMode: 3\n\n"
                + "[Metadata]\nTitle:Paper Satellites\nArtist:Test\nCreator:Test\nVersion:4K\n\n"
                + "[Difficulty]\nCircleSize:4\nOverallDifficulty:8\n\n[TimingPoints]\n0,500,4,1,0,100,1,0\n\n[HitObjects]\n"
                + "64,192,4100,1,0,0:0:0:0:\n192,192,4350,1,0,0:0:0:0:\n");
            var set = new ExternalFolderChartSource(songs).ScanSets().Single();
            Assert.That(RtmParser.LoadDifficulty(set.Difficulties[0]), Is.True);
            return set;
        }

        private void TickUntil(Func<bool> condition, string what) => HangGuard.Until(() =>
        {
            Rig.Tick();
            return condition();
        }, what);

        private void TickUntilTheMusicPlays() => TickUntil(() => Rig.Track?.CurrentTime > 100.0, "the song to play");

        private void StartPlaying(BeatmapSet set)
        {
            Rig.Start(set);
            TickUntilTheMusicPlays();
        }

        private void TakeTheDriveAway()
        {
            song!.Gone = true;
            driveGone = true;
        }

        private void LoseTheMusic()
        {
            TakeTheDriveAway();
            TickUntil(() => Paused, "the play to be stopped");
        }

        private void Press(Key key, double atMs = Later)
        {
            Rig.Get<InputEventQueue>("inputQueue").EnqueueKey(key, true, ModifierKeys.None, atMs);
            Rig.Get<InputEventQueue>("inputQueue").EnqueueKey(key, false, ModifierKeys.None, atMs);
            Rig.Tick();
        }

        private void Click(PauseAction action)
        {
            var at = Enumerable.Range(0, 1080).Select(y => new Vector2(960, y)).First(point => PauseMenu.ActionAt(point) == action);
            Rig.Get<InputEventQueue>("inputQueue").EnqueueMouse(MouseButton.Left, true, at, Later);
            Rig.Get<InputEventQueue>("inputQueue").EnqueueMouse(MouseButton.Left, false, at, Later);
            Rig.Tick();
        }

        private void AssertNothingSaved(BeatmapSet set)
        {
            game!.Saved();
            Assert.That((game.ReplayFiles.Count, game.Plays(set).Count), Is.EqualTo((0, 0)));
        }

        [TestCase(GameMode.Vsrg)]
        [TestCase(GameMode.Typing)]
        public void APlayThatLosesItsMusicSaysSoAndIsLeftUnsaved(GameMode mode)
        {
            var set = NewGame(mode);
            StartPlaying(set);
            Assert.That(Paused, Is.False);

            LoseTheMusic();

            Assert.That((Rig.Screen, Menu.MusicLost, Menu.FocusedAction), Is.EqualTo((ScreenState.Gameplay, true, PauseAction.Retry)));
            Assert.That(Rig.Get<double>("resultsDueMs"), Is.NaN);
            Click(PauseAction.Resume);
            Press(Key.Down);
            Press(Key.Down);
            Assert.That((Paused, Menu.FocusedAction), Is.EqualTo((true, PauseAction.Retry)), "nothing resumes it");

            driveGone = false;
            openedOn = 0;
            Press(Key.Escape);

            Assert.That((Rig.Screen, Paused, Menu.MusicLost), Is.EqualTo((ScreenState.SongSelect, false, false)));
            TickUntil(() => Rig.Track is { ReadFailed: false }, "song select to open the song afresh");
            Assert.That(openedOn, Is.Not.EqualTo(Environment.CurrentManagedThreadId), "a slow drive must not hold up the game");
            AssertNothingSaved(set);
        }

        [Test]
        public void APlayWhoseFileClosesOnAFailingReadIsLostToo()
        {
            var set = NewGame();
            audio.OpenSong = _ => song = new DyingFile(Wave(8)) { ClosesItself = true };
            StartPlaying(set);

            song!.Gone = true;
            TickUntil(() => Paused || Rig.Get<SongClock>("songClock").MusicEnded, "the music to be over");

            Assert.That((song.CanRead, Paused, Menu.MusicLost), Is.EqualTo((false, true, true)));
            AssertNothingSaved(set);
        }

        [Test]
        public void AKeyMeantForTheSongDoesNotAnswerTheMenu([Values(Key.Escape, Key.Enter, Key.Space)] Key key)
        {
            StartPlaying(NewGame());
            LoseTheMusic();

            Press(key, atMs: 0);

            Assert.That((Rig.Screen, Paused, Rig.Get<bool>("retryPending")), Is.EqualTo((ScreenState.Gameplay, true, false)));
        }

        [Test]
        public void TryingAgainStartsTheMapAfresh([Values] bool byMouse)
        {
            var set = NewGame();
            StartPlaying(set);
            LoseTheMusic();
            var old = Rig.LeadIn;

            driveGone = false;
            if (byMouse) Click(PauseAction.Retry);
            else Press(Key.Enter);
            HangGuard.Until(() =>
            {
                Rig.Advance(10);
                return !ReferenceEquals(Rig.LeadIn, old);
            }, "the play to start again");

            Assert.That((Paused, Menu.MusicLost, Rig.Recorder.IsRecording), Is.EqualTo((false, false, true)));
            Assert.That(Rig.Scores.MaxCombo + Rig.Scores.CountMiss, Is.Zero);
            Assert.That(Rig.Track!.CurrentTime, Is.LessThan(old.CurrentTime));
            TickUntilTheMusicPlays();
            Assert.That(Paused, Is.False);
            AssertNothingSaved(set);
        }

        [Test]
        public void TryingAgainWhileTheDriveIsStillAwaySaysSoAgain()
        {
            StartPlaying(NewGame());
            LoseTheMusic();

            for (int i = 0; i < 2; i++)
            {
                var old = Rig.LeadIn;
                Press(Key.Enter);
                HangGuard.Until(() =>
                {
                    Rig.Advance(10);
                    return !ReferenceEquals(Rig.LeadIn, old);
                }, "the play to start again");

                Assert.That((Rig.Track, Paused, Menu.MusicLost), Is.EqualTo(((AudioTrack?)null, true, true)));
            }
        }

        [Test]
        public void ARetryBeforeTheLossIsNoticedSaysSoToo()
        {
            StartPlaying(NewGame());
            TakeTheDriveAway();

            Rig.Call("RetryPlay");

            Assert.That((Rig.Track, Paused, Menu.MusicLost), Is.EqualTo(((AudioTrack?)null, true, true)));
        }

        [TestCase(GameMode.Vsrg)]
        [TestCase(GameMode.Typing)]
        public void ARetryFromAPauseMenuThatWasOpenBeforeTheLossSaysSoToo(GameMode mode)
        {
            var set = NewGame(mode);
            StartPlaying(set);
            Rig.Call("PausePlay");
            TakeTheDriveAway();
            var old = Rig.LeadIn;

            Click(PauseAction.Retry);
            HangGuard.Until(() =>
            {
                Rig.Advance(10);
                return !ReferenceEquals(Rig.LeadIn, old);
            }, "the play to start again");

            Assert.That((Rig.Track, Paused, Menu.MusicLost), Is.EqualTo(((AudioTrack?)null, true, true)));
            AssertNothingSaved(set);
        }

        [Test]
        public void LeavingWhileTheDriveIsStillAwayOpensNothingOnTheWay()
        {
            StartPlaying(NewGame());
            LoseTheMusic();
            Rig.Call("RetryPlay");
            openedOn = 0;

            Press(Key.Escape);
            TickUntil(() => openedOn != 0, "song select to try the song");

            Assert.That(openedOn, Is.Not.EqualTo(Environment.CurrentManagedThreadId));
            Assert.That((Rig.Screen, Paused), Is.EqualTo((ScreenState.SongSelect, false)));
        }

        [Test]
        public void ADriveThatGoesAwayBeforeTheFirstSoundIsNoticedToo([Values] Format format)
        {
            var set = NewGame();
            audio.OpenSong = _ => song = new DyingFile(Song(format));
            Rig.Start(set);

            LoseTheMusic();

            Assert.That(Menu.MusicLost, Is.True);
            AssertNothingSaved(set);
        }

        [Test]
        public void SkippingTheIntroOnceTheDriveHasGoneSaysSo([Values] Format format)
        {
            var set = WithAnIntro(format);
            StartPlaying(set);
            song!.Gone = true;

            Assert.That(Rig.Call("TrySkipIntro"), Is.True);
            TickUntil(() => Paused, "the play to be stopped");

            Assert.That(Menu.MusicLost, Is.True);
            AssertNothingSaved(set);
        }

        [Test]
        public void SkippingTheIntroDuringAShortFaultNeverPartsTheNotesFromTheMusic([Values] Format format)
        {
            StartPlaying(WithAnIntro(format));

            song!.Gone = true;
            Assert.That(Rig.Call("TrySkipIntro"), Is.True);
            song.Gone = false;

            Rig.Tick();

            Assert.That((Paused, Menu.MusicLost), Is.EqualTo((format != Format.Wav, format != Format.Wav)));
            if (Paused) return;
            Assert.That(Rig.Track!.CurrentTime, Is.GreaterThan(1099.0), "the music plays where the notes are");
            TickUntil(() => Paused || Rig.LeadIn.CurrentTime > 1300.0, "the play to go on");
            Assert.That(Paused, Is.False);
        }

        [Test]
        public void AnOutputThatStopsOnlyPausesThePlay([Values] bool byItself)
        {
            StartPlaying(NewGame());
            Bass.CurrentDevice = audio.Device;
            // BASS pauses the music of a device that goes away, and only a call stops it.
            Assert.That(byItself ? Bass.Pause() : Bass.Stop(), Is.True);
            try
            {
                TickUntil(() =>
                {
                    Assert.That(Rig.Get<SongClock>("songClock").MusicEnded, Is.False);
                    return Paused;
                }, "the play to be paused");
                Assert.That(Menu.MusicLost, Is.False);
                TickUntil(() => !Menu.NoOutput, "the menu to say that the output is back");

                Press(Key.Escape);
                for (int i = 0; i < 5; i++) Rig.Tick();
                Assert.That((Paused, Rig.Get<SongClock>("songClock").MusicEnded, Rig.Track!.IsPlaying), Is.EqualTo((false, false, byItself)));
            }
            finally
            {
                Bass.Start();
            }
        }

        [Test]
        public void ADriveThatGoesAwayDuringAPauseIsNoticedAfterIt()
        {
            StartPlaying(NewGame());
            Rig.Call("PausePlay");
            TakeTheDriveAway();
            Rig.Tick();
            Assert.That(Menu.MusicLost, Is.False);

            Press(Key.Escape);
            Assert.That(Paused, Is.False);
            TickUntil(() => Paused, "the play to be stopped");

            Assert.That(Menu.MusicLost, Is.True);
        }

        [Test]
        public void AWatchedReplayThatLosesItsMusicSaysSoAndStartsAgain()
        {
            var set = NewGame();
            RetryTests.Watch(Rig, set);
            TickUntilTheMusicPlays();

            LoseTheMusic();
            Assert.That(Menu.MusicLost, Is.True);
            driveGone = false;
            Rig.Call("RetryPlay");

            Assert.That((Paused, Rig.Get<object?>("activeReplayPlayer") != null), Is.EqualTo((false, true)));
            TickUntilTheMusicPlays();
        }

        [TestCase(GameMode.Vsrg)]
        [TestCase(GameMode.Typing)]
        public void APlayWithNothingLeftToJudgeGoesOnToItsResults(GameMode mode)
        {
            var set = NewGame(mode);
            game!.Play(set);
            Assert.That(Rig.Get<double>("resultsDueMs"), Is.NaN, "the end of the play is still to come");

            TakeTheDriveAway();
            TickUntil(() => !double.IsNaN(Rig.Get<double>("resultsDueMs")), "the results to be on their way");
            Assert.That(Paused, Is.False);

            TickUntil(() => Rig.Screen == ScreenState.Results, "the results");
            game.Saved();
            Assert.That((game.ReplayFiles.Count, game.Plays(set).Count), Is.EqualTo((1, 1)));

            Rig.Call("RetryPlay");
            Assert.That((Rig.Track, Paused, Menu.MusicLost), Is.EqualTo(((AudioTrack?)null, true, true)), "playing again says why it cannot");
        }

        [TestCase("short")]
        [TestCase("damaged")]
        [TestCase("cut from a longer one")]
        public void ASongThatEndsBeforeItsLastNotePlaysOnToTheResults(string kind)
        {
            var set = NewGame();
            // The last note ends at 3250 ms.
            byte[] music = kind switch
            {
                "short" => Wave(1),
                "damaged" => SilentOgg.Damaged(),
                _ => SilentOgg.BeginningAt(300)
            };
            audio.OpenSong = _ => song = new DyingFile(music);
            Rig.Start(set);

            TickUntil(() =>
            {
                Assert.That(Paused, Is.False);
                return Rig.Screen == ScreenState.Results;
            }, "the results");
        }

        [Test]
        public void InSongSelectTheMusicOnlyStops()
        {
            var set = NewGame();
            Rig.Call("SwitchBeatmap", set, set.Difficulties[0], false, OpenRT.Gameplay.PlayStart.First);
            TickUntilTheMusicPlays();
            Assert.That(Rig.Call("KeepsMusic", set, set.Difficulties[0]), Is.True);

            TakeTheDriveAway();
            TickUntil(() => Rig.Track is { ReadFailed: true, IsStopped: true }, "the music to stop");
            for (int i = 0; i < 5; i++) Rig.Tick();

            Assert.That((Rig.Screen, Paused, game!.Notices().Count), Is.EqualTo((ScreenState.SongSelect, false, 0)));
            Assert.That(Rig.Call("KeepsMusic", set, set.Difficulties[0]), Is.False, "the next selection of the song opens it afresh");
        }

        // Going on from where the music stopped would meet the same unreadable place of a damaged file again.
        [Test]
        public void ASongLostInSongSelectStartsAfreshWhenItIsChosenAgain()
        {
            var set = NewGame();
            audio.OpenSong = _ => song = new DyingFile(Wave(60));
            Rig.Call("SwitchBeatmap", set, set.Difficulties[0], false, OpenRT.Gameplay.PlayStart.First);
            TickUntilTheMusicPlays();
            var lost = Rig.Track!;
            lost.CurrentTime = 50_000;
            song!.Gone = true;
            TickUntil(() => lost is { ReadFailed: true, IsStopped: true }, "the music to stop");

            Rig.Call("RequestPreview", set, set.Difficulties[0]);
            TickUntil(() => Rig.Track is { } opened && opened != lost, "the song to be opened again");

            Assert.That(Rig.Track!.CurrentTime, Is.LessThan(40_000));
        }

        // ---------------------------------------------------------------- the menu

        [Test]
        public void TheMenuNamesTheCauseInPlaceOfResume()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var menu = new PauseMenu();
            menu.Reset(PauseCause.MusicLost);
            var (audit, texts) = canvas.DrawAndRecord("play-music-lost", r =>
            {
                r.SetVirtualViewport(PauseMenu.CanvasWidth, PauseMenu.CanvasHeight);
                var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Dark });
                menu.Paint(new UiPainter(r, theme(UiCapture.BuildVsrgSampleCharts()[0]), canvas.Images), ringVisible: true);
            });

            Assert.That(texts.Select(text => text.Text), Is.EquivalentTo(new[]
            {
                Texts.Pause.MusicLostHeading(), Texts.Pause.MusicLostCause(), Texts.Common.PlayAgain(), Texts.Pause.LeaveSong(),
                "Esc", Texts.Pause.LeaveSong(), "Enter", Texts.Common.PickHighlighted()
            }));
            // The card is 460 wide with 44 of padding, in the middle of the canvas.
            Assert.That(texts, Has.All.Matches<OpenRT.UI.Audit.UiTextRecord>(text => text.Box.X >= 774 && text.Box.Right <= 1146));
            Stage3UiAuditTests.AssertAuditClean(audit);
        }
    }
}
