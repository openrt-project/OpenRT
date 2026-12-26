using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using Newtonsoft.Json.Linq;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.MapDownloads;
using OpenRT.Tests.MapDownloads;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// What the page of maps costs the threads that must not wait, in milliseconds. The draw times are printed and held to
    /// nothing: they depend on the renderer, and are for comparing two runs on one machine.
    /// </summary>
    [TestFixture]
    [Explicit("speed claim: run on a quiet machine")]
    [Category("Performance")]
    public class GetMapsPerformanceTests
    {
        private const int Maps = 2000;

        // One page of invented maps whose every text is its own, so that a new search brings lines never drawn before.
        private static HttpResponseMessage Listing(Uri address)
        {
            var asked = address.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Split('=')).ToDictionary(p => p[0], p => p[1]);
            string words = asked.GetValueOrDefault("q", "start");
            int first = int.Parse(asked.GetValueOrDefault("cursor", "0"), CultureInfo.InvariantCulture);
            // Every map has a length, a size and ratings of its own, and each search others, as real lists do.
            int search = words.Sum(letter => letter);
            var maps = Enumerable.Range(first, Math.Min(50, Maps - first)).Select(i =>
            {
                var listed = FakeMapServer.Listed(new FakeMap
                {
                    Number = i + 1,
                    Title = $"Invented {words} Song Number {i}",
                    Artist = $"Lantern {words} Ensemble {i}",
                    ChartHashes = new() { i.ToString("x64", CultureInfo.InvariantCulture) }
                });
                listed["author"] = $"Mapper {words} {i}";
                listed["length"] = 60 + (i * 7 + search * 53) % 1_500;
                listed["total_bytes"] = (i + 1 + search * 3) % 4_000 * 130_000L + 300_000L;
                listed["difficulties"]![0]!["rating"] = (i * 13 + search * 7) % 900 / 10.0;
                return listed;
            });
            return FakeMapServer.Json(new JObject
            {
                ["maps"] = new JArray(maps),
                ["next"] = first + 50 < Maps ? (first + 50).ToString(CultureInfo.InvariantCulture) : null,
                ["close_matches"] = new JArray()
            });
        }

        [Test]
        public void TimeTheDrawThreadSpendsOnANewSearchAndAScroll()
        {
            UiCapture.EnsureVulkanLoader();
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            Assert.That(canvas, Is.Not.Null, "a Vulkan device is needed");
            var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            var chart = UiCapture.BuildVsrgSampleCharts()[0];
            using var maps = new GetMapsWorld();
            maps.Intercept = request => request.RequestUri!.AbsolutePath == "/api/v1/maps" ? Listing(request.RequestUri!) : null;
            var renderer = canvas.Renderer;
            renderer.FontAtlas.DeferredRasterisation = true;

            double Frame()
            {
                maps.Step(16.0);
                renderer.Begin(canvas.Target.Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
                // The renderer of the tests draws on the processor; what it still draws of the frame before is not timed.
                canvas.Device.WaitForIdle();
                var watch = Stopwatch.StartNew();
                maps.Screen.Draw(renderer, theme, canvas.Images, chart);
                watch.Stop();
                renderer.End(present: false);
                return watch.Elapsed.TotalMilliseconds;
            }

            void Settle()
            {
                for (int i = 0; i < 30; i++) Frame();
                HangGuard.Until(() =>
                {
                    Frame();
                    return renderer.FontAtlas.PendingRasterisations == 0;
                }, "the lines to be drawn");
            }

            maps.Screen.Open();
            maps.Until(() => maps.Model.Cards.Count >= 50, "the list");
            Settle();

            var pausedBefore = GC.GetTotalPauseDuration();
            int fullBefore = GC.CollectionCount(2);
            var searches = new List<double>();
            foreach (char letter in "abcdefg")
            {
                maps.Screen.HandleText(letter);
                maps.Step(400.0);
                string word = maps.Screen.Query;
                maps.Until(() => maps.Model.Cards.Count >= 50 && maps.Model.Cards[0].Title.Contains(" " + word + " ", StringComparison.Ordinal),
                    "the new list");
                searches.Add(Frame());
                Settle();
            }

            var scroll = new List<double>();
            var over = new System.Numerics.Vector2(400f, 600f);
            for (int i = 0; i < 240; i++)
            {
                if (i % 4 == 0) maps.Screen.Wheel(-1f, over);
                scroll.Add(Frame());
            }

            double paused = (GC.GetTotalPauseDuration() - pausedBefore).TotalMilliseconds;
            int full = GC.CollectionCount(2) - fullBefore;
            searches.Sort();
            scroll.Sort();
            TestContext.Progress.WriteLine(FormattableString.Invariant(
                $"[INFO] new search, first frame: median {searches[searches.Count / 2]:F2} ms, max {searches[^1]:F2} ms"));
            TestContext.Progress.WriteLine(FormattableString.Invariant(
                $"[INFO] scroll frame: median {scroll[scroll.Count / 2]:F2} ms, p95 {scroll[scroll.Count * 95 / 100]:F2} ms, max {scroll[^1]:F2} ms"));
            TestContext.Progress.WriteLine(FormattableString.Invariant(
                $"[INFO] while both ran: gc pause {paused:F0} ms, gen2 {full}"));
            Assert.That((searches.Count, scroll.Count), Is.EqualTo((7, 240)));
        }

        [Test]
        public void TheFirstQuestionAboutALargeLibraryDoesNotHoldItsCaller()
        {
            using var world = new DownloadWorld();
            var sets = Enumerable.Range(0, 5000).Select(i => new BeatmapSet
            {
                Difficulties = Enumerable.Range(0, 4)
                    .Select(d => new BeatmapDifficulty { ChartHash = (i * 4 + d).ToString("x64", CultureInfo.InvariantCulture) }).ToList()
            }).ToList();
            var map = world.Listed(DownloadWorld.RhythmTyper());
            var asked = new List<double>();
            for (int i = 0; i < 7; i++)
            {
                // A library read again is a new list.
                world.Library = sets.ToList();
                world.Step();
                var watch = Stopwatch.StartNew();
                world.Service.Presence(map);
                watch.Stop();
                asked.Add(watch.Elapsed.TotalMilliseconds);
            }

            asked.Sort();
            TestContext.Progress.WriteLine(FormattableString.Invariant(
                $"[INFO] a question after a library change, 20000 charts: median {asked[3]:F2} ms, max {asked[^1]:F2} ms"));
            Assert.That(asked[3], Is.LessThan(1.0));
        }
    }
}
