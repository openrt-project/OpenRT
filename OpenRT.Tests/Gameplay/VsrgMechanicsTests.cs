using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Input;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    [TestFixture]
    public class VsrgMechanicsTests
    {
        private static long Ms(double ms) => ChartTime.FromMilliseconds(ms).Ticks;

        private static HitNote MakeTap(byte col, double startMs) => new()
        {
            Column = col,
            RawStartTime = ChartTime.FromMilliseconds(startMs),
            TypeString = "tap"
        };

        private static HitNote MakeHold(byte col, double startMs, double endMs) => new()
        {
            Column = col,
            RawStartTime = ChartTime.FromMilliseconds(startMs),
            EndTime = ChartTime.FromMilliseconds(endMs),
            Duration = ChartTime.FromMilliseconds(endMs - startMs),
            TypeString = "hold"
        };

        private static HitNote MakeMine(byte col, double startMs) => new()
        {
            Column = col,
            RawStartTime = ChartTime.FromMilliseconds(startMs),
            TypeString = "mine"
        };

        // ---------------------------------------------------------------- VsrgScrollCurve

        [Test]
        public void ScrollCurveConstantIntegratesLinearlyAndMapsUpDownScroll()
        {
            var curve = VsrgScrollCurve.Constant;

            Assert.That(curve.SegmentCount, Is.EqualTo(0));
            Assert.That(curve.GetVisualTimeSeconds(Ms(1500)), Is.EqualTo(1.5).Within(1e-9));
            Assert.That(curve.GetVisualTimeSeconds(1500.0), Is.EqualTo(1.5).Within(1e-9));

            double distNormal = curve.GetDistancePixels(Ms(2000), Ms(1000), pixelsPerSecond: 600.0, playbackRate: 1.0);
            double distDt = curve.GetDistancePixels(Ms(2000), Ms(1000), pixelsPerSecond: 600.0, playbackRate: 1.5);
            Assert.That(distNormal, Is.EqualTo(600.0).Within(1e-9));
            Assert.That(distDt, Is.EqualTo(400.0).Within(1e-9));

            Assert.That(VsrgScrollCurve.GetNoteY(100.0, distNormal, upscroll: true), Is.EqualTo(700.0).Within(1e-9));
            Assert.That(VsrgScrollCurve.GetNoteY(900.0, distNormal, upscroll: false), Is.EqualTo(300.0).Within(1e-9));
        }

        [Test]
        public void ScrollCurveIntegratesPiecewiseStopsNegativeSvAndLastDuplicateWins()
        {
            // Unsorted input with duplicate timestamp at 1000ms (last value 2.0 must win over 9.0).
            var svs = new List<ScrollVelocityPoint>
            {
                new(Ms(3000), 0.0),   // stop from 3s..4s
                new(Ms(1000), 9.0),
                new(Ms(4000), -1.0),  // reverse from 4s..
                new(Ms(1000), 2.0)    // duplicate at 1s -> last wins
            };

            var curve = new VsrgScrollCurve(svs);

            Assert.That(curve.SegmentCount, Is.EqualTo(3));
            Assert.That(curve.GetMultiplierAt(Ms(500)), Is.EqualTo(1.0));
            Assert.That(curve.GetMultiplierAt(Ms(1000)), Is.EqualTo(2.0));
            Assert.That(curve.GetMultiplierAt(Ms(3500)), Is.EqualTo(0.0));
            Assert.That(curve.GetMultiplierAt(Ms(4500)), Is.EqualTo(-1.0));

            // 0..1s @ 1.0 => 1.0; 1..3s @ 2.0 => +4.0 (5.0); 3..4s @ 0.0 => +0.0 (5.0); 4..5s @ -1.0 => -1.0 (4.0)
            Assert.That(curve.GetVisualTimeSeconds(Ms(0)), Is.EqualTo(0.0).Within(1e-9));
            Assert.That(curve.GetVisualTimeSeconds(Ms(500)), Is.EqualTo(0.5).Within(1e-9));
            Assert.That(curve.GetVisualTimeSeconds(Ms(1000)), Is.EqualTo(1.0).Within(1e-9));
            Assert.That(curve.GetVisualTimeSeconds(Ms(2000)), Is.EqualTo(3.0).Within(1e-9));
            Assert.That(curve.GetVisualTimeSeconds(Ms(3000)), Is.EqualTo(5.0).Within(1e-9));
            Assert.That(curve.GetVisualTimeSeconds(Ms(3500)), Is.EqualTo(5.0).Within(1e-9));
            Assert.That(curve.GetVisualTimeSeconds(Ms(4000)), Is.EqualTo(5.0).Within(1e-9));
            Assert.That(curve.GetVisualTimeSeconds(Ms(5000)), Is.EqualTo(4.0).Within(1e-9));

            // Distance across a stop is zero; across negative SV is negative; never NaN/Infinity.
            Assert.That(curve.GetDistancePixels(Ms(3800), Ms(3200), 800.0, 1.0), Is.EqualTo(0.0).Within(1e-9));
            Assert.That(curve.GetDistancePixels(Ms(5000), Ms(4000), 800.0, 1.0), Is.EqualTo(-800.0).Within(1e-9));
            Assert.That(double.IsFinite(curve.GetDistancePixels(Ms(5000), Ms(0), double.NaN, 1.0)), Is.True);
            Assert.That(double.IsFinite(curve.GetDistancePixels(Ms(5000), Ms(0), 800.0, 0.0)), Is.True);
            Assert.That(double.IsFinite(curve.GetVisualTimeSeconds(double.PositiveInfinity)), Is.True);
        }

        [Test]
        public void ScrollCurveBinarySearchMatchesExactIntegrationAcrossManySegments()
        {
            const int count = 4096;
            var svs = new List<ScrollVelocityPoint>(count);
            var expectedAtBoundary = new double[count];
            double acc = 0.0;
            double prevMult = 1.0;
            double prevSec = 0.0;

            for (int i = 0; i < count; i++)
            {
                double sec = (i + 1) * 0.25; // every 250ms
                double mult = (i % 5) switch
                {
                    0 => 1.5,
                    1 => 0.5,
                    2 => 0.0,
                    3 => -0.25,
                    _ => 2.0
                };
                acc += (sec - prevSec) * prevMult;
                expectedAtBoundary[i] = acc;
                svs.Add(new ScrollVelocityPoint(Ms(sec * 1000.0), mult));
                prevSec = sec;
                prevMult = mult;
            }

            var curve = new VsrgScrollCurve(svs);

            for (int i = 0; i < count; i += 17)
            {
                long boundaryTicks = svs[i].TimeTicks;
                Assert.That(curve.GetVisualTimeSeconds(boundaryTicks), Is.EqualTo(expectedAtBoundary[i]).Within(1e-7));
                Assert.That(curve.GetVisualTimeSeconds(boundaryTicks / 10_000.0), Is.EqualTo(expectedAtBoundary[i]).Within(1e-7));

                double midMs = (boundaryTicks / 10_000.0) + 125.0;
                double expectedMid = expectedAtBoundary[i] + 0.125 * svs[i].Multiplier;
                Assert.That(curve.GetVisualTimeSeconds(midMs), Is.EqualTo(expectedMid).Within(1e-7));
            }
        }

        [Test]
        public void ScrollCurveSupportsNegativeInitialTimestampAndOptionalBpmNormalization()
        {
            var negSv = new VsrgScrollCurve(new[] { new ScrollVelocityPoint(Ms(-1000), 2.0) });
            Assert.That(negSv.GetVisualTimeSeconds(0L), Is.EqualTo(0.0).Within(1e-9));
            Assert.That(negSv.GetVisualTimeSeconds(Ms(-1000)), Is.EqualTo(-2.0).Within(1e-9));
            Assert.That(negSv.GetVisualTimeSeconds(Ms(-2000)), Is.EqualTo(-3.0).Within(1e-9));

            var timing = new List<TimingPoint>
            {
                new() { Time = ChartTime.FromMilliseconds(0), Bpm = 120.0 },
                new() { Time = ChartTime.FromMilliseconds(2000), Bpm = 240.0 }
            };
            var svs = new List<ScrollVelocityPoint>
            {
                new(Ms(1000), 0.5)
            };

            // 0..1s: bpm 120/120 * 1.0 = 1.0 -> +1.0 (1.0)
            // 1..2s: bpm 120/120 * 0.5 = 0.5 -> +0.5 (1.5)
            // 2..3s: bpm 240/120 * 0.5 = 1.0 -> +1.0 (2.5)
            var bpmCurve = new VsrgScrollCurve(svs, timing);
            Assert.That(bpmCurve.GetVisualTimeSeconds(Ms(1000)), Is.EqualTo(1.0).Within(1e-9));
            Assert.That(bpmCurve.GetVisualTimeSeconds(Ms(2000)), Is.EqualTo(1.5).Within(1e-9));
            Assert.That(bpmCurve.GetVisualTimeSeconds(Ms(3000)), Is.EqualTo(2.5).Within(1e-9));
        }

        // ---------------------------------------------------------------- ModManager & VsrgChartTransforms

        [Test]
        public void ModManagerFiltersModsByModeAndTracksVsrgFlags()
        {
            var manager = new ModManager();

            var typingMods = manager.GetModsForMode(GameMode.Typing).Select(m => m.Id).ToList();
            var vsrgMods = manager.GetModsForMode(GameMode.Vsrg).Select(m => m.Id).ToList();

            Assert.That(typingMods, Does.Not.Contain(VsrgModIds.Mirror));
            Assert.That(typingMods, Does.Not.Contain(VsrgModIds.Random));
            Assert.That(typingMods, Does.Not.Contain(VsrgModIds.NoLongNotes));
            Assert.That(typingMods, Does.Not.Contain(VsrgModIds.NoMines));

            Assert.That(vsrgMods, Does.Contain(VsrgModIds.Mirror));
            Assert.That(vsrgMods, Does.Contain(VsrgModIds.Random));
            Assert.That(vsrgMods, Does.Contain(VsrgModIds.NoLongNotes));
            Assert.That(vsrgMods, Does.Contain(VsrgModIds.NoMines));
            Assert.That(vsrgMods, Does.Not.Contain("double-time"));
            Assert.That(vsrgMods, Does.Contain("autoplay"));

            // Typing mode rejects VSRG mod toggles.
            Assert.That(manager.ToggleMod(VsrgModIds.Mirror), Is.False);
            Assert.That(manager.GetActiveVsrgModFlags(), Is.EqualTo(VsrgModFlags.None));

            // Switching to VSRG enables toggling and mutual exclusion between Mirror and Random.
            manager.ActiveMode = GameMode.Vsrg;
            Assert.That(manager.ToggleMod(VsrgModIds.Mirror), Is.True);
            Assert.That(manager.ToggleMod(VsrgModIds.NoLongNotes), Is.True);
            Assert.That(manager.ToggleMod(VsrgModIds.NoMines), Is.True);
            Assert.That(manager.GetActiveVsrgModFlags(),
                Is.EqualTo(VsrgModFlags.Mirror | VsrgModFlags.NoLongNotes | VsrgModFlags.NoMines));

            Assert.That(manager.ToggleMod(VsrgModIds.Random), Is.True);
            Assert.That(manager.IsModActive(VsrgModIds.Mirror), Is.False);
            Assert.That(manager.IsModActive(VsrgModIds.Random), Is.True);
            Assert.That(manager.GetActiveVsrgModFlags(),
                Is.EqualTo(VsrgModFlags.Random | VsrgModFlags.NoLongNotes | VsrgModFlags.NoMines));

            // Returning to Typing hides VSRG mods from active queries.
            manager.ActiveMode = GameMode.Typing;
            Assert.That(manager.GetActiveVsrgModFlags(), Is.EqualTo(VsrgModFlags.None));
            Assert.That(manager.GetActiveMods(), Is.Empty);
        }

        [Test]
        public void ChartTransformsMirrorPreservesScratchAndDoesNotMutateSource()
        {
            var source = new BeatmapDifficulty
            {
                Mode = GameMode.Vsrg,
                KeyCount = 8,
                ScratchMask = 1UL, // column 0 is scratch; columns 1..7 are normal
                Notes = new List<HitNote>
                {
                    MakeTap(0, 500),
                    MakeTap(1, 1000),
                    MakeHold(2, 1000, 1500),
                    MakeMine(7, 2000)
                }
            };
            source.Summarize();

            BeatmapDifficulty mirrored = VsrgChartTransforms.Apply(source, new VsrgTransformOptions { Mirror = true });

            Assert.That(mirrored, Is.Not.SameAs(source));
            Assert.That(mirrored.Notes[0].Column, Is.EqualTo(0), "scratch lane stays on column 0");
            Assert.That(mirrored.Notes[1].Column, Is.EqualTo(7), "lane 1 mirrors to 7");
            Assert.That(mirrored.Notes[2].Column, Is.EqualTo(6), "lane 2 mirrors to 6");
            Assert.That(mirrored.Notes[3].Column, Is.EqualTo(1), "lane 7 mirrors to 1");
            Assert.That(mirrored.Notes[2].Type, Is.EqualTo(NoteType.Hold));
            Assert.That(mirrored.Notes[3].Type, Is.EqualTo(NoteType.Mine));

            // Source notes must remain completely untouched and unshared.
            Assert.That(source.Notes[0].Column, Is.EqualTo(0));
            Assert.That(source.Notes[1].Column, Is.EqualTo(1));
            Assert.That(source.Notes[2].Column, Is.EqualTo(2));
            Assert.That(source.Notes[3].Column, Is.EqualTo(7));
            Assert.That(mirrored.Notes[0], Is.Not.SameAs(source.Notes[0]));
        }

        [Test]
        public void ChartTransformsRandomIsDeterministicIsolatesScratchAndPreservesChords()
        {
            var source = new BeatmapDifficulty
            {
                Mode = GameMode.Vsrg,
                KeyCount = 8,
                ScratchMask = 1UL,
                Notes = Enumerable.Range(0, 8).Select(c => MakeTap((byte)c, 1000)).ToList()
            };
            source.Notes.Add(MakeHold(3, 2000, 2600));
            source.Notes.Add(MakeMine(5, 2500));
            source.Summarize();

            var optsA = new VsrgTransformOptions { Random = true, RandomSeed = 42 };
            BeatmapDifficulty run1 = VsrgChartTransforms.Apply(source, optsA);
            BeatmapDifficulty run2 = VsrgChartTransforms.Apply(source, optsA);

            byte[] chord1 = run1.Notes.Take(8).Select(n => n.Column).ToArray();
            byte[] chord2 = run2.Notes.Take(8).Select(n => n.Column).ToArray();

            Assert.That(chord1, Is.EqualTo(chord2), "same seed produces identical permutation");
            Assert.That(chord1[0], Is.EqualTo(0), "scratch column 0 stays fixed by default");
            Assert.That(chord1.Skip(1).OrderBy(c => c).ToArray(), Is.EqualTo(new byte[] { 1, 2, 3, 4, 5, 6, 7 }),
                "simultaneous chord preserves bijection across non-scratch lanes");
            Assert.That(run1.Notes[8].Column, Is.EqualTo(chord1[3]), "hold follows same column map");
            Assert.That(run1.Notes[9].Column, Is.EqualTo(chord1[5]), "mine follows same column map");

            // With ShuffleScratch = true, scratch column is allowed to move across seeds.
            bool scratchMoved = false;
            for (int seed = 0; seed < 32; seed++)
            {
                byte[] map = VsrgChartTransforms.BuildColumnMap(8, 1UL,
                    new VsrgTransformOptions { Random = true, RandomSeed = seed, ShuffleScratch = true });
                if (map[0] != 0)
                {
                    scratchMoved = true;
                    break;
                }
            }
            Assert.That(scratchMoved, Is.True);
        }

        [Test]
        public void ChartTransformsNoLnAndNoMinesUpdateNotesAndSummaryWithoutMutatingSource()
        {
            var source = new BeatmapDifficulty
            {
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                Notes = new List<HitNote>
                {
                    MakeTap(0, 500),
                    MakeHold(1, 1000, 3000),
                    MakeMine(2, 4000)
                }
            };
            source.Summarize();
            Assert.That(source.HoldCount, Is.EqualTo(1));
            Assert.That(source.MineCount, Is.EqualTo(1));
            Assert.That(source.Length, Is.EqualTo(ChartTime.FromMilliseconds(4000)));

            BeatmapDifficulty transformed = VsrgChartTransforms.Apply(
                source,
                new VsrgTransformOptions { NoLongNotes = true, NoMines = true });

            Assert.That(transformed.Notes.Count, Is.EqualTo(2));
            Assert.That(transformed.TapCount, Is.EqualTo(2));
            Assert.That(transformed.HoldCount, Is.EqualTo(0));
            Assert.That(transformed.MineCount, Is.EqualTo(0));
            Assert.That(transformed.Notes[1].Type, Is.EqualTo(NoteType.Tap));
            Assert.That(transformed.Notes[1].EndTime, Is.EqualTo(transformed.Notes[1].StartTime));
            Assert.That(transformed.Notes[1].Duration, Is.EqualTo(TimeSpan.Zero));
            Assert.That(transformed.Length, Is.EqualTo(ChartTime.FromMilliseconds(1000)));

            // Source stays untouched.
            Assert.That(source.Notes.Count, Is.EqualTo(3));
            Assert.That(source.Notes[1].Type, Is.EqualTo(NoteType.Hold));
            Assert.That(source.MineCount, Is.EqualTo(1));
        }

        [Test]
        public void ChartTransformsParseModIdsAndApplyToNoteEntriesMatchesDifficultyParity()
        {
            Assert.That(VsrgChartTransforms.FormatRandomModId(42), Is.EqualTo("random=42"));
            Assert.That(VsrgChartTransforms.FormatRandomModId(-17), Is.EqualTo("random=-17"));

            Assert.That(VsrgChartTransforms.TryParseFromMods(null, out VsrgTransformOptions emptyOpts), Is.False);
            Assert.That(emptyOpts, Is.EqualTo(new VsrgTransformOptions()));
            Assert.That(VsrgChartTransforms.TryParseFromMods(new[] { "double-time", "autoplay", "random=abc" }, out _), Is.False);

            Assert.That(VsrgChartTransforms.TryParseFromMods(new[] { "mirror", "no-ln", "no-mines" }, out VsrgTransformOptions mirrorOpts), Is.True);
            Assert.That(mirrorOpts.Mirror, Is.True);
            Assert.That(mirrorOpts.NoLongNotes, Is.True);
            Assert.That(mirrorOpts.NoMines, Is.True);
            Assert.That(mirrorOpts.Random, Is.False);

            Assert.That(VsrgChartTransforms.TryParseFromMods(new[] { "random" }, out VsrgTransformOptions bareRandom), Is.True);
            Assert.That(bareRandom.Random, Is.True);
            Assert.That(bareRandom.RandomSeed, Is.EqualTo(0));

            Assert.That(VsrgChartTransforms.TryParseFromMods(new[] { "RANDOM=-9001", "no-mines" }, out VsrgTransformOptions seededRandom), Is.True);
            Assert.That(seededRandom.Random, Is.True);
            Assert.That(seededRandom.RandomSeed, Is.EqualTo(-9001));
            Assert.That(seededRandom.NoMines, Is.True);

            var source = new BeatmapDifficulty
            {
                Mode = GameMode.Vsrg,
                KeyCount = 8,
                ScratchMask = 1UL,
                Notes = new List<HitNote>
                {
                    MakeTap(0, 500),
                    MakeTap(1, 1000),
                    MakeHold(3, 1200, 1800),
                    MakeMine(4, 1500),
                    MakeHold(7, 2000, 2600),
                    MakeMine(0, 2200)
                }
            };
            source.Summarize();

            var sourceEntries = source.Notes
                .Select((n, idx) => new VsrgNoteEntry(idx, n.Column, n.Type, n.StartTime.Ticks, n.EffectiveEndTime.Ticks))
                .ToList();

            var cases = new[]
            {
                new VsrgTransformOptions { Mirror = true },
                new VsrgTransformOptions { Random = true, RandomSeed = 1337 },
                new VsrgTransformOptions { NoLongNotes = true, NoMines = true },
                new VsrgTransformOptions { Random = true, RandomSeed = -42, NoLongNotes = true, NoMines = true }
            };

            foreach (VsrgTransformOptions opts in cases)
            {
                BeatmapDifficulty diffTransformed = VsrgChartTransforms.Apply(source, opts);
                IReadOnlyList<VsrgNoteEntry> entriesTransformed = VsrgChartTransforms.ApplyToNoteEntries(
                    sourceEntries, source.KeyCount, source.ScratchMask, opts);

                Assert.That(entriesTransformed.Count, Is.EqualTo(diffTransformed.Notes.Count));
                for (int i = 0; i < entriesTransformed.Count; i++)
                {
                    HitNote expected = diffTransformed.Notes[i];
                    VsrgNoteEntry actual = entriesTransformed[i];
                    Assert.That(actual.NoteIndex, Is.EqualTo(i));
                    Assert.That(actual.Column, Is.EqualTo(expected.Column));
                    Assert.That(actual.Type, Is.EqualTo(expected.Type));
                    Assert.That(actual.StartTicks, Is.EqualTo(expected.StartTime.Ticks));
                    Assert.That(actual.EndTicks, Is.EqualTo(expected.EffectiveEndTime.Ticks));
                }
            }
        }

        // ---------------------------------------------------------------- VsrgKeybindMap & IKeyBindPolicy

        [Test]
        public void KeybindDefaultsAreConflictFreeAndBindableAcrossAllKeycountsAndScratchLayouts()
        {
            for (int k = KeymodeKey.MinVsrgKeyCount; k <= KeymodeKey.MaxVsrgKeyCount; k++)
            {
                VsrgKeybindMap plain = VsrgKeybindMap.CreateDefault(k);
                AssertConflictFreeAndResolvable(plain);

                // Also test single-scratch variant (column 0 as scratch) and all-scratch to cover entire scratch pool.
                VsrgKeybindMap scratch = VsrgKeybindMap.CreateDefault(k, 1UL);
                AssertConflictFreeAndResolvable(scratch);

                ulong allScratchMask = (1UL << k) - 1UL;
                VsrgKeybindMap allScratch = VsrgKeybindMap.CreateDefault(k, allScratchMask);
                AssertConflictFreeAndResolvable(allScratch);
            }

            // Verify key ergonomic defaults.
            VsrgKeybindMap map4 = VsrgKeybindMap.CreateDefault(4);
            Assert.That(map4.Bindings.Select(b => b.PrimaryKey).ToArray(),
                Is.EqualTo(new[] { Key.D, Key.F, Key.J, Key.K }));

            VsrgKeybindMap map7 = VsrgKeybindMap.CreateDefault(7);
            Assert.That(map7.Bindings.Select(b => b.PrimaryKey).ToArray(),
                Is.EqualTo(new[] { Key.S, Key.D, Key.F, Key.Space, Key.J, Key.K, Key.L }));

            VsrgKeybindMap map7Plus1 = VsrgKeybindMap.CreateDefault(8, 1UL);
            Assert.That(map7Plus1.GetBinding(0), Is.EqualTo(new VsrgLaneBinding(Key.A, Key.ShiftLeft)));
            Assert.That(map7Plus1.TryResolveColumn(Key.A, out byte colA), Is.True);
            Assert.That(map7Plus1.TryResolveColumn(Key.ShiftLeft, out byte colB), Is.True);
            Assert.That(colA, Is.EqualTo(0));
            Assert.That(colB, Is.EqualTo(0));
        }

        [Test]
        public void NoDefaultGivesOneKeyToTwoLanesInAnyKeymodeOnEitherSide()
        {
            var used = new HashSet<Key>();
            for (int count = KeymodeKey.MinVsrgKeyCount; count <= KeymodeKey.MaxVsrgKeyCount; count++)
            {
                for (ulong mask = 0; mask < 1UL << count; mask++)
                {
                    foreach (ScratchSide side in new[] { ScratchSide.Left, ScratchSide.Right })
                    {
                        VsrgKeybindMap map = VsrgKeybindMap.CreateDefault(count, mask, side);
                        used.Clear();
                        for (int col = 0; col < count; col++)
                        {
                            VsrgLaneBinding lane = map.GetBinding(col);
                            if (!used.Add(lane.PrimaryKey) || lane.AlternateKey is Key alt && !used.Add(alt))
                                Assert.Fail($"{count} lanes, scratch mask 0x{mask:X}, {side}: lane {col} repeats a key");
                        }
                    }
                }
            }
        }

        private static readonly Key[] LeftShiftCtrl = { Key.ShiftLeft, Key.ControlLeft };
        private static readonly Key[] LeftBeside = { Key.A, Key.ShiftLeft };
        private static readonly Key[] RightBeside = { Key.Semicolon, Key.ShiftRight };

        // Lanes and scratch mask of the keymode, then each scratch lane's two keys with the scratch side left and right.
        private static IEnumerable<TestCaseData> DefaultScratchKeys()
        {
            static TestCaseData Keys(string name, int count, ulong mask, Key[][] left, Key[][] right) =>
                new TestCaseData(count, mask, left, right).SetArgDisplayNames(name);

            yield return Keys("5K+1", 6, 1UL, new[] { LeftBeside }, new[] { RightBeside });
            yield return Keys("7K+1", 8, 1UL, new[] { LeftBeside }, new[] { RightBeside });
            yield return Keys("8K+1", 9, 1UL, new[] { LeftShiftCtrl }, new[] { LeftShiftCtrl });
            var two = new[] { LeftBeside, RightBeside };
            yield return Keys("5K+2", 7, 1UL | 1UL << 6, two, two);
            var modifiers = new[] { LeftShiftCtrl, new[] { Key.ShiftRight, Key.ControlRight } };
            yield return Keys("10K+2", 12, 1UL | 1UL << 11, modifiers, modifiers);
            yield return Keys("14K+2", 16, 1UL | 1UL << 15, modifiers, modifiers);
        }

        [TestCaseSource(nameof(DefaultScratchKeys))]
        public void TheDefaultScratchKeyIsBesideTheOtherKeysWhereThatKeyIsFree(int count, ulong mask, Key[][] left, Key[][] right)
        {
            foreach (var (side, expected) in new[] { (ScratchSide.Left, left), (ScratchSide.Right, right) })
            {
                VsrgKeybindMap map = VsrgKeybindMap.CreateDefault(count, mask, side);
                var scratch = Enumerable.Range(0, count)
                    .Where(col => (mask >> col & 1UL) != 0UL)
                    .Select(col => map.GetBinding(col))
                    .Select(lane => new[] { lane.PrimaryKey, lane.AlternateKey!.Value });
                Assert.That(scratch, Is.EqualTo(expected), side.ToString());
            }
        }

        private static void AssertConflictFreeAndResolvable(VsrgKeybindMap map)
        {
            var seen = new HashSet<Key>();
            for (int col = 0; col < map.KeyCount; col++)
            {
                VsrgLaneBinding b = map.GetBinding(col);
                Assert.That(VsrgLaneKeyBindPolicy.IsAllowedKey(b.PrimaryKey), Is.True);
                Assert.That(seen.Add(b.PrimaryKey), Is.True, $"duplicate primary key {b.PrimaryKey} in {map.Keymode.Label}");
                Assert.That(map.TryResolveColumn(b.PrimaryKey, out byte resolved), Is.True);
                Assert.That(resolved, Is.EqualTo((byte)col));

                if (b.AlternateKey is Key alt)
                {
                    Assert.That(VsrgLaneKeyBindPolicy.IsAllowedKey(alt), Is.True);
                    Assert.That(seen.Add(alt), Is.True, $"duplicate alternate key {alt} in {map.Keymode.Label}");
                    Assert.That(map.TryResolveColumn(alt, out byte resolvedAlt), Is.True);
                    Assert.That(resolvedAlt, Is.EqualTo((byte)col));
                }
            }
        }

        [Test]
        public void KeybindMapRejectsDuplicatesAndDisallowedKeysAndOrdersScratchVisually()
        {
            VsrgKeybindMap map = VsrgKeybindMap.CreateDefault(4); // D, F, J, K

            // Duplicate across lanes refused.
            Assert.That(map.TrySetPrimary(0, Key.F, out string? dupErr), Is.False);
            Assert.That(dupErr, Is.EqualTo(VsrgLaneKeyBindPolicy.DuplicateLaneNote));
            Assert.That(map.GetBinding(0).PrimaryKey, Is.EqualTo(Key.D));

            // Disallowed keys refused (including AltLeft/AltRight consumed by gameplay volume control).
            foreach (Key bad in new[] { Key.Escape, Key.F1, Key.F12, Key.AltLeft, Key.AltRight, Key.WinLeft, Key.WinRight, Key.Menu, Key.Pause, Key.PrintScreen })
            {
                Assert.That(map.TrySetPrimary(0, bad, out string? err), Is.False, $"expected {bad} to be refused");
                Assert.That(err, Is.EqualTo(VsrgLaneKeyBindPolicy.DisallowedKeyNote));
                Assert.That(map.TrySetAlternate(0, bad, out string? altBadErr), Is.False, $"expected alt {bad} to be refused");
                Assert.That(altBadErr, Is.EqualTo(VsrgLaneKeyBindPolicy.DisallowedKeyNote));
            }

            // Dual-key alternate binding + resolution + clearing.
            Assert.That(map.TrySetAlternate(0, Key.D, out _), Is.False, "alternate cannot equal own primary");
            Assert.That(map.TrySetAlternate(0, Key.S, out string? altErr), Is.True);
            Assert.That(altErr, Is.Null);
            Assert.That(map.TryResolveColumn(Key.S, out byte resolved), Is.True);
            Assert.That(resolved, Is.EqualTo(0));

            Assert.That(map.TrySetAlternate(0, null, out _), Is.True);
            Assert.That(map.TryResolveColumn(Key.S, out _), Is.False);

            // Visual Left/Right scratch ordering for 7K+1.
            Assert.That(VsrgKeybindMap.GetVisualColumnOrder(8, 1UL, ScratchSide.Left),
                Is.EqualTo(new[] { 0, 1, 2, 3, 4, 5, 6, 7 }));
            Assert.That(VsrgKeybindMap.GetVisualColumnOrder(8, 1UL, ScratchSide.Right),
                Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6, 7, 0 }));
        }

        [Test]
        public void KeyBindPoliciesEnforceLaneAndFreeTypingRules()
        {
            VsrgKeybindMap map = VsrgKeybindMap.CreateDefault(4); // D, F, J, K
            IKeyBindPolicy lane0Policy = map.CreatePolicyForLane(0);

            // Lane 0's own current key remains bindable so settings UI renders its name.
            Assert.That(lane0Policy.IsBindable(Key.D, out string? selfReason), Is.True);
            Assert.That(selfReason, Is.Null);

            // Key bound on another lane is refused with duplicate reason.
            Assert.That(lane0Policy.IsBindable(Key.F, out string? dupReason), Is.False);
            Assert.That(dupReason, Is.EqualTo(VsrgLaneKeyBindPolicy.DuplicateLaneNote));

            // Disallowed system/function key is refused.
            Assert.That(lane0Policy.IsBindable(Key.F12, out string? sysReason), Is.False);
            Assert.That(sysReason, Is.EqualTo(VsrgLaneKeyBindPolicy.DisallowedKeyNote));

            // Unused gameplay key is bindable; BackSpace and Delete are clear keys.
            Assert.That(lane0Policy.IsBindable(Key.A, out string? okReason), Is.True);
            Assert.That(okReason, Is.Null);
            Assert.That(lane0Policy.IsClearKey(Key.BackSpace), Is.True);
            Assert.That(lane0Policy.IsClearKey(Key.Delete), Is.True);
            Assert.That(lane0Policy.IsClearKey(Key.A), Is.False);

            // FreeTypingKeyBindPolicy delegates directly to FreeTypingKeys.
            IKeyBindPolicy freeTyping = FreeTypingKeyBindPolicy.Instance;
            Assert.That(freeTyping.IsBindable(Key.F2, out string? ftOk), Is.True);
            Assert.That(ftOk, Is.Null);
            Assert.That(freeTyping.IsBindable(Key.A, out string? ftRefused), Is.False);
            Assert.That(ftRefused, Is.EqualTo(FreeTypingKeys.RefusedNote));
            Assert.That(freeTyping.IsClearKey(Key.BackSpace), Is.True);
        }

        // ---------------------------------------------------------------- VsrgAutoplayEngine

        [Test]
        public void AutoplayEmitsTapsHoldsChordsIgnoresMinesAndDoesNotMutateNotes()
        {
            var notes = new List<HitNote>
            {
                MakeTap(0, 1000),
                MakeTap(2, 1000),              // simultaneous chord with col 0
                MakeHold(1, 1500, 2200),
                MakeMine(3, 1800)              // must be ignored completely
            };

            long tapHold = Ms(50);
            IReadOnlyList<VsrgAutoplayAction> schedule = VsrgAutoplayEngine.GenerateSchedule(notes, tapHold);

            Assert.That(schedule, Is.EqualTo(new[]
            {
                new VsrgAutoplayAction(0, Ms(1000), true),
                new VsrgAutoplayAction(2, Ms(1000), true),
                new VsrgAutoplayAction(0, Ms(1050), false),
                new VsrgAutoplayAction(2, Ms(1050), false),
                new VsrgAutoplayAction(1, Ms(1500), true),
                new VsrgAutoplayAction(1, Ms(2200), false)
            }));

            // Zero mutation of HitNote state.
            foreach (HitNote n in notes)
            {
                Assert.That(n.Hit, Is.False);
                Assert.That(n.Holding, Is.False);
                Assert.That(n.Missed, Is.False);
                Assert.That(n.HitTimeMs, Is.Null);
                Assert.That(n.ReleaseTimeMs, Is.Null);
            }
        }

        [Test]
        public void AutoplayClampsBackToBackTapReleaseBeforeNextNoteAndDrainsIncrementally()
        {
            var notes = new List<HitNote>
            {
                MakeTap(0, 1000),
                MakeTap(0, 1020),             // tighter than 60ms tapHold -> first release must clamp before 1020ms
                MakeHold(1, 2000, 2500),
                MakeTap(1, 2500)              // starts at exact hold release tick -> release must precede press
            };

            var engine = new VsrgAutoplayEngine(notes, tapHoldTicks: Ms(60));
            IReadOnlyList<VsrgAutoplayAction> lane0 = engine.Schedule.Where(a => a.Column == 0).ToList();

            Assert.That(lane0.Count, Is.EqualTo(4));
            Assert.That(lane0[0], Is.EqualTo(new VsrgAutoplayAction(0, Ms(1000), true)));
            Assert.That(lane0[1].IsPress, Is.False);
            Assert.That(lane0[1].ChartTicks, Is.GreaterThanOrEqualTo(Ms(1000)));
            Assert.That(lane0[1].ChartTicks, Is.LessThan(Ms(1020)));
            Assert.That(lane0[2], Is.EqualTo(new VsrgAutoplayAction(0, Ms(1020), true)));
            Assert.That(lane0[3], Is.EqualTo(new VsrgAutoplayAction(0, Ms(1080), false)));

            // Verify hold release precedes back-to-back tap press at identical tick 2500ms.
            IReadOnlyList<VsrgAutoplayAction> lane1At2500 = engine.Schedule
                .Where(a => a.Column == 1 && a.ChartTicks == Ms(2500))
                .ToList();
            Assert.That(lane1At2500.Count, Is.EqualTo(2));
            Assert.That(lane1At2500[0].IsPress, Is.False);
            Assert.That(lane1At2500[1].IsPress, Is.True);

            // Verify incremental draining and Reset().
            var drained = new List<VsrgAutoplayAction>();
            int firstCount = engine.DrainDueActions(Ms(1015), drained);
            Assert.That(firstCount, Is.EqualTo(2));
            Assert.That(engine.IsComplete, Is.False);

            int restCount = engine.DrainDueActions(Ms(5000), drained);
            Assert.That(firstCount + restCount, Is.EqualTo(engine.Schedule.Count));
            Assert.That(engine.IsComplete, Is.True);
            Assert.That(drained, Is.EqualTo(engine.Schedule));

            engine.Reset();
            Assert.That(engine.NextActionIndex, Is.EqualTo(0));
            Assert.That(engine.IsComplete, Is.False);
        }
    }
}
