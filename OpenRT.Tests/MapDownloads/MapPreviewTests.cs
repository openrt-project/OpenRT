using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using OpenRT.Audio;
using OpenRT.MapDownloads;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.MapDownloads
{
    /// <summary>What a preview did to the menus' music.</summary>
    internal sealed class RecordedMusic : IPreviewMusic
    {
        public int Held { get; private set; }
        public int Returned { get; private set; }

        /// <summary>Set false as when the player starts the music again.</summary>
        public bool Keeps { get; set; } = true;

        public void Hold() => Held++;
        public bool Keep() => Keeps;
        public void Return() => Returned++;
    }

    /// <summary>Invented music and how the stand-in server hands it out.</summary>
    internal static class PreviewMusicFiles
    {
        public static readonly string Hash = new('9', 64);

        /// <summary>An MP3 of one bit rate, 128 kbit/s, whose every frame is silent (ISO/IEC 11172-3).</summary>
        public static byte[] SilentMp3(int seconds)
        {
            const int frameBytes = 417;
            int frames = (int)Math.Ceiling(seconds * 44_100.0 / 1_152.0);
            var bytes = new byte[frames * frameBytes];
            for (int i = 0; i < frames; i++)
            {
                bytes[i * frameBytes] = 0xFF;
                bytes[i * frameBytes + 1] = 0xFB;
                bytes[i * frameBytes + 2] = 0x90;
                bytes[i * frameBytes + 3] = 0x64;
            }
            return bytes;
        }

        /// <summary>The answer to a request for the music, or null for a request of something else.</summary>
        public static HttpResponseMessage? Answer(HttpRequestMessage request, byte[]? music)
        {
            var address = request.RequestUri!;
            if (address.AbsolutePath == "/api/v1/files/" + Hash)
            {
                if (music == null) return FakeMapServer.Status(HttpStatusCode.NotFound);
                var redirect = new HttpResponseMessage(HttpStatusCode.TemporaryRedirect);
                redirect.Headers.Location = new Uri($"https://{FakeMapServer.FilesHost}/music");
                return redirect;
            }
            if (address.Host != FakeMapServer.FilesHost || address.AbsolutePath != "/music") return null;
            long from = request.Headers.Range?.Ranges.First().From ?? 0;
            var content = new ByteArrayContent(music!, (int)from, music!.Length - (int)from);
            var part = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = content };
            if (from > 0) content.Headers.ContentRange = new ContentRangeHeaderValue(from, music.Length - 1, music.Length);
            return part;
        }
    }

    /// <summary>The preview of a listed map: what is read of its music, and what becomes of the menus' music.</summary>
    [TestFixture]
    public class MapPreviewTests
    {
        /// <summary>A server that answers only once it is let go.</summary>
        private sealed class Held : HttpMessageHandler
        {
            private readonly HttpMessageInvoker answers;
            private readonly Task until;

            public Held(HttpMessageHandler answers, Task until)
            {
                this.answers = new HttpMessageInvoker(answers, disposeHandler: false);
                this.until = until;
            }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            {
                await until.WaitAsync(cancel);
                return await answers.SendAsync(request, cancel);
            }
        }

        private FakeMapServer server = null!;
        private RecordedMusic music = null!;
        private List<MapFault?> failures = null!;
        private AudioManager audio = null!;
        private MapServerClient client = null!;
        private byte[]? file;
        private double now;

        [SetUp]
        public void SetUp()
        {
            server = new FakeMapServer();
            music = new RecordedMusic();
            failures = new List<MapFault?>();
            now = 1_000.0;
            audio = new AudioManager(AudioManager.NoSoundDevice);
            file = PreviewMusicFiles.SilentMp3(60);
            server.Intercept = request => PreviewMusicFiles.Answer(request, file);
            client = Client(server);
        }

        [TearDown]
        public void TearDown()
        {
            client.Dispose();
            server.Dispose();
            audio.Dispose();
        }

        private static MapServerClient Client(HttpMessageHandler handler) =>
            new(new Uri(FakeMapServer.Address), "1.2.3", allowHttp: false, () => handler, networkAvailable: () => true);

        private MapPreviewPlayer Player(Func<byte[], AudioTrack?>? load = null, IMapServer? from = null) =>
            new(from ?? client, load ?? audio.LoadTrack, music, failures.Add, _ => { });

        private static ListedMap Map(long number = 1) => new(number, 1, "rhythmtyper", new[] { "30k" }, "Invented Song", "Invented Artist",
            "Invented Mapper", Array.Empty<MapCredit>(), "", "", false, null, PreviewMusicFiles.Hash, 10_000.0, 60, null, 0,
            Array.Empty<ListedDifficulty>());

        private void Until(MapPreviewPlayer player, Func<bool> condition, string what) => HangGuard.Until(() =>
        {
            player.Update(now += 1.0);
            return condition();
        }, what);

        [Test]
        public void APreviewEndsOnceThePlayerStartsTheMusicAgain()
        {
            using var player = Player();
            player.Toggle(Map());
            Until(player, () => player.Sounding, "the preview");

            music.Keeps = false;
            player.Update(now += 1.0);

            Assert.That((player.Number, player.Sounding, music.Held, music.Returned), Is.EqualTo(((long?)null, false, 1, 1)));
        }

        [Test]
        public void APreviewStoppedWhileItIsReadNeverSounds()
        {
            var answering = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var held = Client(new Held(server, answering.Task));
            using var player = Player(from: held);
            player.Toggle(Map());

            player.Stop();
            answering.SetResult();
            for (int i = 0; i < 20; i++) player.Update(now += 1.0);

            Assert.That((player.Number, player.Sounding, music.Held, failures.Count), Is.EqualTo(((long?)null, false, 0, 0)));
        }

        [Test]
        public void ASoundThatIsStillBeingOpenedWhenThePreviewEndsIsLetGo([Values] bool quitting)
        {
            using var opening = new ManualResetEventSlim();
            using var open = new ManualResetEventSlim();
            var letGo = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var player = Player(bytes =>
            {
                opening.Set();
                HangGuard.Wait(open, "the test to let the sound open");
                var track = audio.LoadTrack(bytes)!;
                track.Disposed += _ => letGo.TrySetResult();
                return track;
            });
            player.Toggle(Map());
            Until(player, () => opening.IsSet, "the sound to be opened");

            if (quitting) player.Dispose();
            else player.Stop();
            open.Set();

            HangGuard.Wait("the sound to be disposed", letGo.Task);
            player.Update(now += 1.0);
            Assert.That((player.Sounding, music.Held), Is.EqualTo((false, 0)));
        }

        [Test]
        public void AnMp3OfOneBitRateIsReadFromThePreviewPointOnly()
        {
            byte[] whole = PreviewMusicFiles.SilentMp3(120);
            file = whole;

            var answer = PreviewClip.ReadAsync(client, PreviewMusicFiles.Hash, 80_000.0, 120, default).GetAwaiter().GetResult();

            var clip = ((MapAnswer<PreviewClip>.Ok)answer).Value;
            var from = server.FileRequests.Last().From;
            Assert.Multiple(() =>
            {
                Assert.That(from, Is.EqualTo(80 * 16_000), "80 seconds at 16,000 bytes a second");
                Assert.That(clip.StartMs, Is.Zero);
                Assert.That(clip.Bytes.Length, Is.LessThanOrEqualTo(12 * 16_000 + 4096));
                Assert.That(clip.Bytes, Is.EqualTo(whole.AsSpan(80 * 16_000, clip.Bytes.Length).ToArray()));
            });
        }

        [Test]
        public void AnyOtherFileIsReadFromItsStartToALittlePastThePreview()
        {
            file = DownloadWorld.Noise(4_000_000, 5);

            var answer = PreviewClip.ReadAsync(client, PreviewMusicFiles.Hash, 10_000.0, 200, default).GetAwaiter().GetResult();

            var clip = ((MapAnswer<PreviewClip>.Ok)answer).Value;
            Assert.That(clip.StartMs, Is.EqualTo(10_000.0));
            Assert.That(clip.Bytes.Length, Is.LessThan(1_000_000), "an eighth of the song and a margin, not the file");
        }

        // A tag of 100 bytes, whose size is written in four bytes of seven bits each.
        private static byte[] Tagged(byte[] sound) =>
            "ID3"u8.ToArray().Concat(new byte[] { 4, 0, 0, 0, 0, 0, 100 }).Concat(new byte[100]).Concat(sound).ToArray();

        [Test]
        public void TheSoundOfATaggedMp3BeginsAfterItsTag()
        {
            Assert.That(PreviewClip.ConstantByteRate(Tagged(PreviewMusicFiles.SilentMp3(1))), Is.EqualTo((110L, 16_000)));
        }

        [TestCase("Xing")]
        [TestCase("VBRI")]
        public void AnMp3WhoseFirstFrameSaysItsRateVariesIsNotCutByItsRate(string mark)
        {
            byte[] sound = PreviewMusicFiles.SilentMp3(1);
            Encoding.ASCII.GetBytes(mark).CopyTo(sound, 36);

            Assert.That(PreviewClip.ConstantByteRate(sound), Is.Null);
            Assert.That(PreviewClip.ConstantByteRate(Tagged(sound)), Is.Null);
        }
    }
}
