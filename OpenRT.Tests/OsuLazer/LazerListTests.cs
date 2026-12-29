using System.Text;
using OpenRT.Library.OsuLazer;

namespace OpenRT.Tests.OsuLazer
{
    [TestFixture]
    public class LazerListTests
    {
        private string path = null!;

        [SetUp]
        public void SetUp()
        {
            path = Path.GetTempFileName();
            File.Delete(path);
        }

        [TearDown]
        public void TearDown() => File.Delete(path);

        private void Write(params LazerSet[] sets)
        {
            File.Delete(path);
            using var list = new LazerList.Writer(path);
            foreach (LazerSet set in sets) list.Add(set);
            list.Finish([LazerTestLibrary.IdOf(9)], sets.Length + 5, 3);
        }

        [Test]
        public void AListComesBackAsItWasWritten()
        {
            LazerSet first = LazerTestLibrary.Expected(1);
            LazerSet bare = new(LazerTestLibrary.IdOf(2), null, -20, DateTimeOffset.UnixEpoch, [new LazerChart(LazerTestLibrary.Sha("a"), null, "", null)], []);
            LazerSet foreign = LazerTestLibrary.Expected(3) with { Files = [new LazerFile("\u591c\u660e\u3051/\u00e9 \U0001F3B5.osu", LazerTestLibrary.Sha("b"))] };

            Write(first, bare, foreign);
            LazerSongs read = LazerList.Read(path);

            Assert.That(read.Changed.Select(LazerTestLibrary.Text), Is.EqualTo(new[] { first, bare, foreign }.Select(LazerTestLibrary.Text)));
            Assert.That(read.Gone, Is.EqualTo(new[] { LazerTestLibrary.IdOf(9) }));
            Assert.That((read.Total, read.LeftOut), Is.EqualTo((8, 3)));
        }

        [Test]
        public void AListCutOffAnywhereIsRefused()
        {
            Write(LazerTestLibrary.Expected(1), LazerTestLibrary.Expected(2));
            byte[] whole = File.ReadAllBytes(path);

            // Without the line break at the end nothing is missing.
            for (int length = 0; length < whole.Length - 1; length++)
            {
                File.WriteAllBytes(path, whole[..length]);
                Assert.That(() => LazerList.Read(path), Throws.TypeOf<InvalidDataException>(), $"{length} of {whole.Length} bytes");
            }
        }

        [Test]
        public void AListWithAMissingOrAnotherLineIsRefused()
        {
            Write(LazerTestLibrary.Expected(1), LazerTestLibrary.Expected(2));
            string[] lines = File.ReadAllLines(path);
            string setAndEnd = lines[0].Replace("\"End\":null", lines[2][lines[2].IndexOf("\"End\"", StringComparison.Ordinal)..^1]);

            Assert.Multiple(() =>
            {
                foreach (string[] wrong in new[]
                         {
                             lines[1..], [lines[0], lines[0], lines[2]], [.. lines, lines[2]], [.. lines, ""], ["null", .. lines], ["{}", .. lines],
                             [lines[0], lines[1], setAndEnd], [lines[0], lines[1], lines[2].Replace("\"LeftOut\":3", "\"LeftOut\":-1")]
                         })
                {
                    Assert.That(wrong, Is.Not.EqualTo(lines));
                    File.WriteAllLines(path, wrong);
                    Assert.That(() => LazerList.Read(path), Throws.TypeOf<InvalidDataException>(), wrong[^1]);
                }
            });
        }

        [Test]
        public void AListWithAByteThatIsNoTextIsRefused()
        {
            Write(LazerTestLibrary.Expected(1));
            byte[] damaged = File.ReadAllBytes(path);
            damaged[damaged.AsSpan().IndexOf("Easy"u8)] = 0xFF;

            File.WriteAllBytes(path, damaged);

            Assert.That(() => LazerList.Read(path), Throws.TypeOf<InvalidDataException>());
        }

        [Test]
        public void AListThatIsTooLargeIsRefusedUnread()
        {
            using (FileStream file = File.Create(path)) file.SetLength(LazerList.MaxBytes + 1);

            Assert.That(() => LazerList.Read(path), Throws.TypeOf<InvalidDataException>().With.Message.Contains("too large"));
        }

        [Test]
        public void AListOfOneLineStillFitsIntoOneText()
        {
            // The most letters .NET gives a string, on every system.
            long longest = 0x3FFFFFDF;

            Assert.That(longest, Is.GreaterThanOrEqualTo(LazerList.MaxBytes));
        }

        [Test]
        public void ASetThatNoSongCanBeIsRefused()
        {
            LazerSet good = LazerTestLibrary.Expected(1);
            LazerChart chart = good.Charts[0];
            LazerSet[] wrong =
            [
                good with { OnlineId = -1 }, good with { Files = [null!] }, good with { Charts = [] },
                // On Linux such a name is another file than the one osu! wrote.
                good with { Charts = [chart with { Hash = chart.Hash.ToUpperInvariant() }] }, good with { Charts = [chart with { Md5 = chart.Md5!.ToUpperInvariant() }] },
                good with { Files = [new LazerFile("audio.mp3", chart.Hash.ToUpperInvariant())] },
                good with { Charts = [chart with { Hash = "" }] }, good with { Charts = [chart with { Md5 = "example" }] },
                good with { Charts = [chart with { Keys = 0 }] }, good with { Charts = [chart with { Difficulty = "a\nb" }] },
                good with { Files = [new LazerFile("audio.mp3", "example")] },
                good with { Files = [new LazerFile("../audio.mp3", chart.Hash)] }
            ];

            foreach (LazerSet set in wrong)
            {
                Write(set);
                Assert.That(() => LazerList.Read(path), Throws.TypeOf<InvalidDataException>(), File.ReadAllText(path));
            }

            Write(good);
            string text = File.ReadAllText(path);
            foreach (string field in new[] { "Id", "OnlineOffset", "Hash", "Added", "Charts", "Files", "Name", "Difficulty" })
            {
                File.WriteAllText(path, text.Replace($"\"{field}\":", "\"Else\":"));
                Assert.That(() => LazerList.Read(path), Throws.TypeOf<InvalidDataException>(), $"without {field}");
            }
        }

        [Test]
        public void AMarkChangesWithEverythingTheListSays()
        {
            LazerSet set = LazerTestLibrary.Expected(1);
            (LazerChart chart, LazerFile file) = (set.Charts[0], set.Files[0]);
            string other = LazerTestLibrary.Sha("other");
            LazerSet[] all =
            [
                set, set with { Id = LazerTestLibrary.IdOf(2) }, set with { OnlineId = 2 }, set with { OnlineId = null }, set with { OnlineOffset = 5 }, set with { Added = set.Added.AddTicks(1) },
                set with { Charts = [] }, set with { Charts = [chart] }, set with { Charts = [.. set.Charts.Reverse()] }, set with { Files = [] },
                set with { Files = [.. set.Files.Reverse()] }, set with { Files = [file] }, set with { Files = [file with { Name = "a" }] },
                set with { Files = [file with { Hash = other }] }, set with { Charts = [chart with { Hash = other }] }, set with { Charts = [chart with { Md5 = null }] },
                set with { Charts = [chart with { Difficulty = "a" }] }, set with { Charts = [chart with { Keys = null }] }, set with { Charts = [chart with { Keys = 5 }] },
                // The same letters in a row, divided in another place.
                set with { Files = [new LazerFile("ab", other), new LazerFile("c", other)] }, set with { Files = [new LazerFile("a", other), new LazerFile("bc", other)] }
            ];

            Assert.That(all.Select(one => one.ComputeMark()), Is.Unique.And.All.Length.EqualTo(64));
            Assert.That(LazerTestLibrary.Expected(1).ComputeMark(), Is.EqualTo(set.ComputeMark()));
        }

        [TestCase("audio.mp3", true)]
        [TestCase("sounds/soft hit.wav", true)]
        [TestCase("..dots..osu", true)]
        [TestCase("\u591c\u660e\u3051.osu", true)]
        [TestCase("", false)]
        [TestCase("..", false)]
        [TestCase("a/../b", false)]
        [TestCase("./a", false)]
        [TestCase("/a", false)]
        [TestCase("a/", false)]
        [TestCase("a//b", false)]
        [TestCase("a\\b", false)]
        [TestCase("C:/a", false)]
        [TestCase("a\0b", false)]
        [TestCase("a\nb", false)]
        public void ANameOfAFileStaysInsideTheSong(string name, bool proper) => Assert.That(LazerRules.IsFileName(name), Is.EqualTo(proper));

        [Test]
        public void OnlyTheFieldsOfSongsAreWritten()
        {
            using var library = new LazerTestLibrary();
            library.Save(LazerTestLibrary.Example(1));

            using (var list = new LazerList.Writer(path)) RealmSongs.Write(library.Database, new Dictionary<Guid, string>(), list);

            string text = File.ReadAllText(path, Encoding.UTF8);
            Assert.That(text, Does.Contain("Example Artist").And.Not.Contain(LazerTestLibrary.PlayerName));
        }
    }
}
