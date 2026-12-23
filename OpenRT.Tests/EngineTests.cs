using System;
using System.IO;
using System.Numerics;
using Newtonsoft.Json;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Framework.Bindables;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using SixLabors.ImageSharp.Drawing.Processing;

namespace OpenRT.Tests
{
    [TestFixture]
    public class EngineTests
    {
        [Test]
        public void TestScoreProcessorHitWindows()
        {
            var processor = new ScoreProcessor
            {
                OverallDifficulty = 5.0 // OD 5: Dynamic Range (22.4 -> 19.4 -> 13.9)
                // Marv = 19.5ms, Perf = 49.5ms, Great = 82.5ms, Good = 112.5ms, Bad = 136.5ms, Miss = 173.5ms
            };

            Assert.That(processor.WindowMarvelous, Is.EqualTo(19.5).Within(0.001));
            Assert.That(processor.WindowPerfect, Is.EqualTo(49.5).Within(0.001));
            Assert.That(processor.WindowGreat, Is.EqualTo(82.5).Within(0.001));
            Assert.That(processor.WindowGood, Is.EqualTo(112.5).Within(0.001));
            Assert.That(processor.WindowBad, Is.EqualTo(136.5).Within(0.001));
            Assert.That(processor.WindowMiss, Is.EqualTo(173.5).Within(0.001));

            Assert.That(processor.JudgeOffset(10.0), Is.EqualTo(HitResult.Marvelous));
            Assert.That(processor.JudgeOffset(-35.0), Is.EqualTo(HitResult.Perfect));
            Assert.That(processor.JudgeOffset(65.0), Is.EqualTo(HitResult.Great));
            Assert.That(processor.JudgeOffset(-100.0), Is.EqualTo(HitResult.Good));
            Assert.That(processor.JudgeOffset(125.0), Is.EqualTo(HitResult.Bad));
            Assert.That(processor.JudgeOffset(180.0), Is.EqualTo(HitResult.Miss));
        }

        [Test]
        public void TestScoreProcessorAccuracyAndCombo()
        {
            var processor = new ScoreProcessor { OverallDifficulty = 5.0 };

            processor.ApplyJudgment(HitResult.Marvelous, 0, 1000, "Q");
            processor.ApplyJudgment(HitResult.Perfect, 30, 1500, "W");
            processor.ApplyJudgment(HitResult.Great, 60, 2000, "E");

            Assert.That(processor.Combo, Is.EqualTo(3));
            Assert.That(processor.MaxCombo, Is.EqualTo(3));
            double ts = TimingAccuracy.ScaleOf(processor.TickWindows, 1000);
            double hitPoints = TimingAccuracy.HitPoints(0.0, ts)
                + TimingAccuracy.HitPoints(30.0, ts)
                + TimingAccuracy.HitPoints(60.0, ts);
            Assert.That(processor.Accuracy, Is.EqualTo(TimingAccuracy.PercentFromPoints(hitPoints, 3)).Within(1e-9));
            Assert.That(processor.CountMarvelous, Is.EqualTo(1));
            Assert.That(processor.CountPerfect, Is.EqualTo(1));
            Assert.That(processor.CountGreat, Is.EqualTo(1));

            // Miss resets combo
            processor.ApplyJudgment(HitResult.Miss, 250, 2500, "R");
            Assert.That(processor.Combo, Is.EqualTo(0));
            Assert.That(processor.MaxCombo, Is.EqualTo(3));
            Assert.That(processor.CountMiss, Is.EqualTo(1));
        }

        [Test]
        public void TestSkinManagerPresetsAndBindables()
        {
            var skinManager = new SkinManager("TestSkins");

            Assert.That(skinManager.AvailableSkinNames, Contains.Item("OpenRT"));
            Assert.That(skinManager.AvailableSkinNames, Contains.Item("Classic"));
            Assert.That(skinManager.AvailableSkinNames, Does.Not.Contain("Default Purple"));
            Assert.That(skinManager.AvailableSkinNames, Does.Not.Contain("Neon Cyberpunk"));
            Assert.That(skinManager.AvailableSkinNames, Does.Not.Contain("Emerald Diamond"));

            skinManager.SelectSkin("Classic");
            Assert.That(skinManager.CurrentSkin.Value.Name, Is.EqualTo("Classic"));
            Assert.That(skinManager.ShapeType.Value, Is.EqualTo("circle"));
            Assert.That(skinManager.CurrentSkin.Value.Colors.KeyDefaultHex, Is.EqualTo("#2A2A3E"));
            Assert.That(skinManager.CurrentSkin.Value.Colors.KeyPressedHex, Is.EqualTo("#6366F1"));
            Assert.That(skinManager.CurrentSkin.Value.Colors.AccentHex, Is.EqualTo("#00D9FF"));
            Assert.That(skinManager.KeyLabelSize.Value, Is.EqualTo(18f));
            Assert.That(skinManager.KeyPressGlowIntensity.Value, Is.EqualTo(30f));
            Assert.That(skinManager.HitGlowIntensity.Value, Is.EqualTo(80f));

            skinManager.SelectSkin("OpenRT");
            Assert.That(skinManager.CurrentSkin.Value.Name, Is.EqualTo("OpenRT"));
            Assert.That(skinManager.ShapeType.Value, Is.EqualTo("rounded_square"));

            // A saved choice can name a skin that is gone: the one in use stays.
            skinManager.SelectSkin("Emerald Diamond");
            Assert.That(skinManager.CurrentSkin.Value.Name, Is.EqualTo("OpenRT"));

            // Changing bindables mutates skin data
            skinManager.KeySize.Value = 1.75f;
            Assert.That(skinManager.CurrentSkin.Value.Keyboard.Size, Is.EqualTo(1.75f));

            skinManager.ShapeType.Value = "heart";
            Assert.That(skinManager.CurrentSkin.Value.Visual.ShapeType, Is.EqualTo("heart"));
            Assert.That(skinManager.CurrentSkin.Value.Visual.GetShapeTypeIndex(), Is.EqualTo(3f));
        }

        [Test]
        public void TestReactiveBindables()
        {
            var master = new BindableDouble(50.0, 0.0, 100.0);
            var bound = master.GetBoundCopy();

            var received = new System.Collections.Generic.List<double>();
            bound.ValueChanged += e => received.Add(e.NewValue);

            master.Value = 80.0;
            Assert.That(received, Contains.Item(80.0));
            Assert.That(bound.Value, Is.EqualTo(80.0));

            // Clamping
            master.Value = 150.0;
            Assert.That(master.Value, Is.EqualTo(100.0));
            Assert.That(bound.Value, Is.EqualTo(100.0));
            Assert.That(received, Contains.Item(100.0));
        }

        [Test]
        public void TestInterpolationAndEasing()
        {
            float mid = Interpolation.ApplyEasing(Easing.OutCubic, 0.5f);
            Assert.That(mid, Is.GreaterThan(0.5f)); // OutCubic accelerates early

            float start = Interpolation.ApplyEasing(Easing.InQuad, 0f);
            float end = Interpolation.ApplyEasing(Easing.InQuad, 1f);
            Assert.That(start, Is.EqualTo(0f));
            Assert.That(end, Is.EqualTo(1f));

            float val = Interpolation.ValueAt(1500, 10f, 20f, 1000, 2000, Easing.None);
            Assert.That(val, Is.EqualTo(15f).Within(0.001f));
        }

        [Test]
        public void TestBeatmapModelDeserialization()
        {
            string sampleJson = @"
            {
                'name': 'Insane',
                'overallDifficulty': 7.5,
                'starRating': 5.2,
                'notes': [
                    { 'key': 'd', 'time': 1000, 'type': 'tap' },
                    { 'key': 'f', 'startTime': 1500, 'endTime': 2500, 'type': 'hold' },
                    { 'key': 'j', 'time': 3000, 'type': 'typing' }
                ]
            }";

            var diff = JsonConvert.DeserializeObject<BeatmapDifficulty>(sampleJson);
            Assert.That(diff, Is.Not.Null);
            Assert.That(diff!.Name, Is.EqualTo("Insane"));
            Assert.That(diff.OverallDifficulty, Is.EqualTo(7.5));
            Assert.That(diff.Notes.Count, Is.EqualTo(3));

            Assert.That(diff.Notes[0].Type, Is.EqualTo(NoteType.Tap));
            Assert.That(diff.Notes[0].StartTime, Is.EqualTo(ChartTime.FromMilliseconds(1000)));
            Assert.That(diff.Notes[1].Type, Is.EqualTo(NoteType.Hold));
            Assert.That(diff.Notes[1].StartTime, Is.EqualTo(ChartTime.FromMilliseconds(1500)));
            Assert.That(diff.Notes[1].EffectiveEndTime, Is.EqualTo(ChartTime.FromMilliseconds(2500)));
            Assert.That(diff.Notes[2].Type, Is.EqualTo(NoteType.Typing));
            Assert.That(diff.Notes[2].StartTime, Is.EqualTo(ChartTime.FromMilliseconds(3000)));
        }

        [Test]
        public void TestShapeDrawables()
        {
            var circle = new OpenRT.Framework.Graphics.Shapes.Circle();
            Assert.That(circle.Kind, Is.EqualTo(OpenRT.Framework.Graphics.Shapes.ShapeKind.Circle));

            var roundedBox = new OpenRT.Framework.Graphics.Shapes.RoundedBox(0.25f);
            Assert.That(roundedBox.Kind, Is.EqualTo(OpenRT.Framework.Graphics.Shapes.ShapeKind.RoundedBox));
            Assert.That(roundedBox.CornerRadius, Is.EqualTo(0.25f));

            var star = new OpenRT.Framework.Graphics.Shapes.Star();
            Assert.That(star.Kind, Is.EqualTo(OpenRT.Framework.Graphics.Shapes.ShapeKind.Star));

            var heart = new OpenRT.Framework.Graphics.Shapes.Heart();
            Assert.That(heart.Kind, Is.EqualTo(OpenRT.Framework.Graphics.Shapes.ShapeKind.Heart));

            var hexagon = new OpenRT.Framework.Graphics.Shapes.Hexagon();
            Assert.That(hexagon.Kind, Is.EqualTo(OpenRT.Framework.Graphics.Shapes.ShapeKind.Hexagon));

            var diamond = new OpenRT.Framework.Graphics.Shapes.Diamond();
            Assert.That(diamond.Kind, Is.EqualTo(OpenRT.Framework.Graphics.Shapes.ShapeKind.Diamond));

            var triangle = new OpenRT.Framework.Graphics.Shapes.Triangle();
            Assert.That(triangle.Kind, Is.EqualTo(OpenRT.Framework.Graphics.Shapes.ShapeKind.Triangle));
        }

        [Test]
        public void TestBeatmapCarouselPopulation()
        {
            var carousel = new ChartList();

            var set = new BeatmapSet
            {
                Meta = new BeatmapMeta { SongName = "Crab Rave", ArtistName = "Noisestorm" }
            };
            set.Difficulties.Add(new BeatmapDifficulty { Name = "Easy", StarRating = 2.5 });
            set.Difficulties.Add(new BeatmapDifficulty { Name = "Hard", StarRating = 6.8 });

            carousel.PopulateBeatmaps(new[] { set });
            Assert.That(carousel.Items.Count, Is.EqualTo(2));
            Assert.That(carousel.SelectedDifficulty, Is.EqualTo(set.Difficulties[0]));

            bool selected = false;
            carousel.OnDifficultySelected += (s, d) =>
            {
                selected = true;
                Assert.That(d.Name, Is.EqualTo("Hard"));
            };

            carousel.Select(set, set.Difficulties[1]);
            Assert.That(selected, Is.True);
        }

        [Test]
        public void TestFontAtlasRasterization()
        {
            var font = ResolveRasterizableFont(24f, FontStyle.Bold);
            string text = "Beatmaps (Tab)";
            var textOptions = new SixLabors.ImageSharp.Drawing.Processing.RichTextOptions(font)
            {
                Dpi = 96,
                KerningMode = KerningMode.Standard
            };

            FontRectangle rect = TextMeasurer.MeasureBounds(text, textOptions);
            int width = Math.Max(4, (int)MathF.Ceiling(rect.Width + 8));
            int height = Math.Max(4, (int)MathF.Ceiling(rect.Height + 8));

            using var image = new Image<Rgba32>(width, height);
            var drawOptions = new SixLabors.ImageSharp.Drawing.Processing.RichTextOptions(font)
            {
                Origin = new PointF(-rect.X + 4, -rect.Y + 4),
                Dpi = 96,
                KerningMode = KerningMode.Standard
            };

            image.Mutate(ctx =>
            {
                ctx.DrawText(drawOptions, text, Color.White);
            });

            int nonZero = 0;
            for (int y = 0; y < image.Height; y++)
            {
                for (int x = 0; x < image.Width; x++)
                {
                    if (image[x, y].A > 0) nonZero++;
                }
            }

            Console.WriteLine($"[FONT TEST] Text: '{text}', Size: {width}x{height}, Non-zero pixels: {nonZero}");
            Assert.That(nonZero, Is.GreaterThan(50));
        }

        private static Font ResolveRasterizableFont(float size, FontStyle style)
        {
            string fontsDir = Path.Combine(AppContext.BaseDirectory, "Resources", "Fonts");
            foreach (string fileName in new[] { "Inter-Bold.ttf", "Inter-Regular.ttf" })
            {
                string path = Path.Combine(fontsDir, fileName);
                if (!File.Exists(path)) continue;
                var collection = new FontCollection();
                var family = collection.Add(path, out FontDescription description);
                return family.CreateFont(size, description.Style);
            }

            foreach (string name in new[] { "Segoe UI", "DejaVu Sans", "Liberation Sans", "Noto Sans", "Arial" })
            {
                if (SystemFonts.TryGet(name, out var family) && TryCreateRasterizableFont(family, size, style, out var resolved))
                    return resolved;
            }

            foreach (var family in SystemFonts.Families)
            {
                if (TryCreateRasterizableFont(family, size, style, out var resolved))
                    return resolved;
            }

            Assert.Fail("No rasterizable TrueType font available in Resources/Fonts or SystemFonts.");
            throw new InvalidOperationException();
        }

        private static bool TryCreateRasterizableFont(FontFamily family, float size, FontStyle style, out Font font)
        {
            try
            {
                font = family.CreateFont(size, style);
                _ = TextMeasurer.MeasureBounds("A", new TextOptions(font) { Dpi = 96 });
                return true;
            }
            catch (FontException)
            {
                font = null!;
                return false;
            }
        }

        [Test]
        public void TestInterpolatingFramedClockSync()
        {
            var stopwatchSource = new OpenRT.Timing.StopwatchClock(true);
            var clock = new OpenRT.Timing.InterpolatingFramedClock(stopwatchSource);

            clock.ProcessFrame();
            double t1 = clock.CurrentTime;

            System.Threading.Thread.Sleep(50);
            clock.ProcessFrame();
            double t2 = clock.CurrentTime;

            Assert.That(t2, Is.GreaterThan(t1));
            Assert.That(clock.ElapsedFrameTime, Is.GreaterThanOrEqualTo(40.0));
            Assert.That(clock.IsRunning, Is.True);
        }

        [Test]
        public void TestCarouselNavigation()
        {
            var carousel = new ChartList();

            var set1 = new BeatmapSet
            {
                Meta = new BeatmapMeta { SongName = "Song A", ArtistName = "Artist A" },
                Difficulties = new System.Collections.Generic.List<BeatmapDifficulty>
                {
                    new BeatmapDifficulty { Name = "Normal", StarRating = 2.0 }
                }
            };
            var set2 = new BeatmapSet
            {
                Meta = new BeatmapMeta { SongName = "Song B", ArtistName = "Artist B" },
                Difficulties = new System.Collections.Generic.List<BeatmapDifficulty>
                {
                    new BeatmapDifficulty { Name = "Hard", StarRating = 4.5 }
                }
            };

            carousel.PopulateBeatmaps(new[] { set1, set2 });
            Assert.That(carousel.Items.Count, Is.EqualTo(2));
            Assert.That(carousel.SelectedIndex, Is.EqualTo(0));
            Assert.That(carousel.SelectedDifficulty?.Name, Is.EqualTo("Normal"));

            carousel.SelectNext();
            Assert.That(carousel.SelectedIndex, Is.EqualTo(1));
            Assert.That(carousel.SelectedDifficulty?.Name, Is.EqualTo("Hard"));

            carousel.SelectPrevious();
            Assert.That(carousel.SelectedIndex, Is.EqualTo(0));
            Assert.That(carousel.SelectedDifficulty?.Name, Is.EqualTo("Normal"));

            bool started = false;
            carousel.OnStartGame += (s, d) => started = true;
            carousel.ConfirmSelection();
            Assert.That(started, Is.True);
        }

        [Test]
        public void TestMarvelousAndFpsBindables()
        {
            var skinManager = new SkinManager("TestSkins");

            // Marvelouses are invisible / false by default
            Assert.That(skinManager.ShowMarvelousJudgments.Value, Is.False);
            Assert.That(skinManager.ShowFps.Value, Is.True);

            skinManager.ShowMarvelousJudgments.Value = true;
            Assert.That(skinManager.ShowMarvelousJudgments.Value, Is.True);

            skinManager.ShowFps.Value = false;
            Assert.That(skinManager.ShowFps.Value, Is.False);
        }
    }
}
