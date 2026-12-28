using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ManagedBass;
using ManagedBass.Fx;
using NUnit.Framework;
using OpenRT.Audio;

namespace OpenRT.Tests
{
    [TestFixture]
    public class AudioDeviceTests
    {
        [Test]
        public void TestTheSuiteOpensTheNoSoundDevice()
        {
            Assert.That(AudioManager.DefaultDevice, Is.EqualTo(AudioManager.NoSoundDevice));

            using var audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS is not available in this test environment");

            Assert.That(audio.Device, Is.EqualTo(AudioManager.NoSoundDevice));
            Assert.That(audio.DeviceName, Is.EqualTo("No sound"));
        }

        [Test]
        public void TestATrackLoadedOnAWorkerThreadPlaysOnTheManagersDevice()
        {
            // Only the "No sound" device is open, so this cannot tell a worker that was switched to the manager's device from one
            // that was already on it; it checks that a load off the main thread works and ends up on that device.
            using var audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS is not available in this test environment");

            string tone = Path.Combine(Path.GetTempPath(), $"openrt-device-{Guid.NewGuid():N}.wav");
            WriteSilence(tone);
            try
            {
                int loadedOn = -2;
                var worker = new System.Threading.Thread(() =>
                {
                    // A thread that never chose a device, as a track-loading worker never has.
                    using var track = audio.LoadTrack(tone);
                    if (track != null) loadedOn = Bass.ChannelGetDevice(track.ChannelHandle);
                });
                worker.Start();
                worker.Join();

                Assert.That(loadedOn, Is.EqualTo(audio.Device));
            }
            finally
            {
                File.Delete(tone);
            }
        }

        [Test]
        public void ALoadedSongStaysFreeForOtherProgramsAndIsLetGoWithItsTrack()
        {
            using var audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS is not available in this test environment");

            string tone = Path.Combine(Path.GetTempPath(), $"openrt-held-{Guid.NewGuid():N}.wav");
            WriteSilence(tone);
            // Succeeds only while nothing holds the file open.
            void OpenAlone() => new FileStream(tone, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();
            try
            {
                var track = audio.LoadTrack(tone)!;
                using (track)
                {
                    // The track reads through the game's own handle, which lets others write and delete.
                    Assert.That(OpenAlone, Throws.InstanceOf<IOException>());
                    Assert.That(() => new FileStream(tone, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete).Dispose(),
                        Throws.Nothing);

                    // BASS goes on calling into the game while it plays, so what it calls must outlive a collection.
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    track.Play();
                    HangGuard.Until(() => track.CurrentTime > 50, "the track to play");
                }

                Assert.That(OpenAlone, Throws.Nothing);
            }
            finally
            {
                File.Delete(tone);
            }
        }

        [Test]
        public void ASongThatCannotBeOpenedGivesNoTrack()
        {
            using var audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS is not available in this test environment");

            string tone = Path.Combine(Path.GetTempPath(), $"openrt-taken-{Guid.NewGuid():N}.wav");
            WriteSilence(tone);
            try
            {
                using var taken = new FileStream(tone, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                Assert.That(audio.LoadTrack(tone), Is.Null);
            }
            finally
            {
                File.Delete(tone);
            }
        }

        /// <summary>A file in memory whose reads can be made to fail or to come to an early end, as a drive that goes away does.</summary>
        private sealed class FailingFile : MemoryStream
        {
            private long failFrom = long.MaxValue;

            public FailingFile(byte[] content) : base(content) { }

            public bool Closed { get; private set; }

            public void FailFrom(long position) => Volatile.Write(ref failFrom, position);

            public override int Read(Span<byte> buffer)
            {
                long left = Volatile.Read(ref failFrom) - Position;
                if (left <= 0) throw new IOException("the drive is gone");
                return base.Read(buffer[..(int)Math.Min(buffer.Length, left)]);
            }

            protected override void Dispose(bool disposing)
            {
                Closed = true;
                base.Dispose(disposing);
            }
        }

        // Silent MPEG-1 layer III frames of 128 kbit/s at 44.1 kHz, so that loading has the whole file to read.
        private static byte[] SilentSong(int seconds)
        {
            const int frameBytes = 417;
            var file = new byte[seconds * 44100 / 1152 * frameBytes];
            for (int at = 0; at < file.Length; at += frameBytes)
                ((ReadOnlySpan<byte>)[0xFF, 0xFB, 0x90, 0x00]).CopyTo(file.AsSpan(at));
            return file;
        }

        /// <summary>Whether a decoding stream says it has ended within the reads a whole song of its length takes.</summary>
        private static bool Ends(int stream, int seconds)
        {
            var buffer = new byte[16 * 1024];
            int reads = seconds * 44100 * 4 / buffer.Length + 100;
            while (reads-- > 0)
            {
                if (Bass.ChannelGetData(stream, buffer, buffer.Length) < 0) return true;
            }
            return false;
        }

        [Test]
        public void AFileThatCannotBeReadWhileLoadingEndsTheSong()
        {
            using var audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS is not available in this test environment");
            byte[] song = SilentSong(20);
            var file = new FailingFile(song);
            file.FailFrom(song.Length / 2);

            var loading = Task.Run(() =>
            {
                audio.UseDevice();
                return AudioManager.OpenStream(file, BassFlags.Decode | BassFlags.Prescan);
            });
            HangGuard.Wait("a song that cannot be read through to load", loading);

            int stream = loading.Result;
            if (stream != 0)
            {
                Assert.That(Ends(stream, 20), Is.True, "the song ends where the file stops");
                Bass.StreamFree(stream);
            }
            Assert.That(file.Closed, Is.True);
        }

        [TestCase(false, TestName = "a file that cannot be read part way through ends the track")]
        [TestCase(true, TestName = "a file cut short part way through ends the track")]
        public void AFileThatStopsPartWayThroughEndsTheTrack(bool cut)
        {
            using var audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS is not available in this test environment");
            audio.UseDevice();
            var file = new FailingFile(SilentSong(20));
            int source = AudioManager.OpenStream(file, BassFlags.Decode | BassFlags.Prescan);
            Assert.That(source, Is.Not.Zero, () => Bass.LastError.ToString());
            int track = BassFx.TempoCreate(source, BassFlags.Decode | BassFlags.FxFreeSource);
            var some = new byte[16 * 1024];
            Assert.That(Bass.ChannelGetData(track, some, some.Length), Is.GreaterThan(0));

            if (cut) file.SetLength(file.Position);
            else file.FailFrom(0);

            // A stream that waits for more of the file gives nothing and never says it has ended.
            Assert.That(Ends(track, 20), Is.True);
            Bass.StreamFree(track);
        }

        /// <summary>A file on disk whose reads fail with a message that names its whole path, as .NET's do.</summary>
        private sealed class UnreadableFile : FileStream
        {
            public UnreadableFile(string path) : base(path, FileMode.Open, FileAccess.Read) { }

            public override int Read(Span<byte> buffer)
            {
                ObjectDisposedException.ThrowIf(!CanRead, this);
                throw new IOException($"Input/output error : '{Name}'");
            }
        }

        [Test, NonParallelizable] // The line is read from the console.
        public void AReadThatFailsIsLoggedOnceWithTheFileNameOnly()
        {
            string name = $"openrt-unreadable-{Guid.NewGuid():N}.wav";
            string tone = Path.Combine(Path.GetTempPath(), name);
            WriteSilence(tone);
            var log = new StringWriter();
            TextWriter console = Console.Out;
            Console.SetOut(TextWriter.Synchronized(log));
            try
            {
                using (var file = new UnreadableFile(tone))
                {
                    var read = AudioManager.ReadThrough(file).Read;
                    Assert.That(read(IntPtr.Zero, 0, IntPtr.Zero), Is.EqualTo(-1));
                    Assert.That(read(IntPtr.Zero, 0, IntPtr.Zero), Is.EqualTo(-1));
                }

                var closed = new UnreadableFile(tone);
                closed.Dispose();
                Assert.That(AudioManager.ReadThrough(closed).Read(IntPtr.Zero, 0, IntPtr.Zero), Is.EqualTo(-1));

                string[] lines = Array.FindAll(log.ToString().Split(Environment.NewLine), line => line.Contains(name));
                Assert.That(lines, Is.EqualTo(new[] { $"[ERROR] ERR_AUDIO_READ_FAILED: {name}: Input/output error : '{name}'" }));
            }
            finally
            {
                Console.SetOut(console);
                File.Delete(tone);
            }
        }

        /// <summary>
        /// A path in a folder of its own, spelled as no message of the system spells it: with a step that leads nowhere and,
        /// on Windows, with the other separator.
        /// </summary>
        private static string OddlySpelled(string folder, string name) =>
            Path.Combine(Path.GetTempPath(), folder, ".", name).Replace(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        [Test, NonParallelizable]
        public void ASongThatIsNoAudioIsLoggedWithoutItsFolders()
        {
            using var audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS is not available in this test environment");
            string folder = $"openrt-player-{Guid.NewGuid():N}", name = $"damaged-{Guid.NewGuid():N}.flac";
            Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), folder));
            try
            {
                string song = OddlySpelled(folder, name);
                File.WriteAllText(song, "not a sound");

                string[] lines = ConsoleLog.LinesWith(name, () => Assert.That(audio.LoadTrack(song), Is.Null));

                Assert.That(lines, Has.Length.EqualTo(1));
                Assert.That(lines[0], Does.StartWith($"[ERROR] Failed to load stream {name}: ").And.Not.Contain(folder));
            }
            finally
            {
                Directory.Delete(Path.Combine(Path.GetTempPath(), folder), recursive: true);
            }
        }

        [Test, NonParallelizable]
        public void AFileThatDoesNotOpenIsLoggedWithoutItsFolders()
        {
            string folder = $"openrt-player-{Guid.NewGuid():N}", name = $"held-{Guid.NewGuid():N}.wav";
            Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), folder));
            try
            {
                string missing = OddlySpelled(folder, name);
                string system = Assert.Throws<FileNotFoundException>(() => File.OpenRead(missing))!.Message;
                Assert.That(system, Does.Contain(folder), "the system's message names the folders");
                Assert.That(system, Does.Not.Contain(missing), "in a spelling of its own");

                string[] lines = ConsoleLog.LinesWith(name, () => Assert.That(AudioManager.OpenFileStream(missing, BassFlags.Decode), Is.Zero));

                Assert.That(lines, Has.Length.EqualTo(1));
                Assert.That(lines[0], Does.StartWith($"[ERROR] ERR_AUDIO_FILE_UNREADABLE: {name}: ").And.Not.Contain(folder));
                Assert.That(lines[0], Does.Contain($"'{name}'"), "what the system says is kept");
            }
            finally
            {
                Directory.Delete(Path.Combine(Path.GetTempPath(), folder), recursive: true);
            }
        }

        [Test, NonParallelizable]
        public void ASampleThatIsNoAudioIsLoggedWithoutItsFolders()
        {
            using var audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS is not available in this test environment");
            string folder = $"openrt-player-{Guid.NewGuid():N}", name = $"damaged-{Guid.NewGuid():N}.wav";
            Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), folder));
            try
            {
                string sound = OddlySpelled(folder, name);
                File.WriteAllText(sound, "not a sound");

                string[] lines = ConsoleLog.LinesWith(name, () => Assert.That(audio.LoadSample("hitsound", sound), Is.Null));

                Assert.That(lines, Has.Length.EqualTo(1));
                Assert.That(lines[0], Does.StartWith($"[WARN] Bass.SampleLoad failed for 'hitsound' ({name}): ").And.Not.Contain(folder));
            }
            finally
            {
                Directory.Delete(Path.Combine(Path.GetTempPath(), folder), recursive: true);
            }
        }

        [Test]
        public void AFileIsHeldForBassUntilItClosesIt()
        {
            using var audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS is not available in this test environment");
            audio.UseDevice();
            var song = new FailingFile(SilentSong(1));
            var noSong = new FailingFile(new byte[64]);

            int stream = AudioManager.OpenStream(song, BassFlags.Decode);
            Assert.That(AudioManager.Holds(song), Is.True);
            Bass.StreamFree(stream);

            Assert.That(AudioManager.OpenStream(noSong, BassFlags.Decode), Is.Zero);
            Assert.That((AudioManager.Holds(song), song.Closed, AudioManager.Holds(noSong), noSong.Closed),
                Is.EqualTo((false, true, false, true)));
        }

        private static void WriteSilence(string path)
        {
            const int sampleRate = 44100;
            const int samples = sampleRate / 4;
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
            for (int i = 0; i < samples; i++) writer.Write((short)0);
        }
    }
}
