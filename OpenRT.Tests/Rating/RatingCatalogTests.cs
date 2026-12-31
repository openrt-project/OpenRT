using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Rating;

namespace OpenRT.Tests.Rating
{
    [TestFixture]
    public class RatingCatalogTests
    {
        [Test]
        public void PerLayoutCalculatorIdsCoverAllStandardLayoutsAndFallback()
        {
            Assert.That(RatingCatalog.CalcIdFor(KeymodeKey.Typing), Is.EqualTo("rhythm-typer"));
            Assert.That(RatingCatalog.TypingStarsCalcId, Is.EqualTo("rhythm-typer-stars"));

            Assert.That(RatingCatalog.CalcIdFor(KeymodeKey.Vsrg(4)), Is.EqualTo("mania-4k"));
            Assert.That(RatingCatalog.CalcIdFor(KeymodeKey.Vsrg(5)), Is.EqualTo("mania-5k"));
            Assert.That(RatingCatalog.CalcIdFor(KeymodeKey.Vsrg(6)), Is.EqualTo("mania-6k"));
            Assert.That(RatingCatalog.CalcIdFor(KeymodeKey.Vsrg(7)), Is.EqualTo("mania-7k"));
            Assert.That(RatingCatalog.CalcIdFor(KeymodeKey.Vsrg(8, 1UL)), Is.EqualTo("mania-7k1"));
            Assert.That(RatingCatalog.CalcIdFor(KeymodeKey.Vsrg(8, 1UL << 7)), Is.EqualTo("mania-7k1"));
            Assert.That(RatingCatalog.CalcIdFor(KeymodeKey.Vsrg(8)), Is.EqualTo("mania-8k"));
            Assert.That(RatingCatalog.CalcIdFor(KeymodeKey.Vsrg(9)), Is.EqualTo("mania-9k"));
            Assert.That(RatingCatalog.CalcIdFor(KeymodeKey.Vsrg(10)), Is.EqualTo("mania-10k"));
            Assert.That(RatingCatalog.CalcIdFor(KeymodeKey.Double(8)), Is.EqualTo("mania-4k-double"));
            Assert.That(RatingCatalog.CalcIdFor(KeymodeKey.Vsrg(6, 1UL)), Is.EqualTo("mania-5k1"));
            Assert.That(RatingCatalog.CalcIdFor(KeymodeKey.Vsrg(12, KeymodeKey.EdgeScratches(12))), Is.EqualTo("mania-10k2"));
            Assert.That(RatingCatalog.CalcIdFor(KeymodeKey.Vsrg(16, KeymodeKey.EdgeScratches(16))), Is.EqualTo("mania-14k2"));

            // Fallback mania-<layout> for other layouts
            Assert.That(RatingCatalog.CalcIdFor(KeymodeKey.Double(10)), Is.EqualTo("mania-5k-double"));
            Assert.That(RatingCatalog.CalcIdFor(KeymodeKey.Vsrg(18)), Is.EqualTo("mania-18k"));
        }

        [Test]
        public void InterchangeableLayoutsShareScaleWhileDifferentLaneCountsDoNot()
        {
            var eightK = RatingCatalog.ForKeymode(KeymodeKey.Vsrg(8));
            var sevenOne = RatingCatalog.ForKeymode(KeymodeKey.Vsrg(8, 1UL));
            var fourDouble = RatingCatalog.ForKeymode(KeymodeKey.Double(8));
            var fourK = RatingCatalog.ForKeymode(KeymodeKey.Vsrg(4));
            var sevenK = RatingCatalog.ForKeymode(KeymodeKey.Vsrg(7));

            Assert.That(eightK.Id, Is.Not.EqualTo(sevenOne.Id));
            Assert.That(eightK.Id, Is.Not.EqualTo(fourDouble.Id));
            Assert.That(sevenOne.Id, Is.Not.EqualTo(fourDouble.Id));

            Assert.That(eightK.Scale, Is.EqualTo("mania-8k"));
            Assert.That(sevenOne.Scale, Is.EqualTo("mania-8k"));
            Assert.That(fourDouble.Scale, Is.EqualTo("mania-8k"));

            Assert.That(fourK.Scale, Is.EqualTo("mania-4k"));
            Assert.That(sevenK.Scale, Is.EqualTo("mania-7k"));
            Assert.That(RatingCatalog.CompareScales(fourK.Scale, sevenK.Scale), Is.LessThan(0));
            Assert.That(RatingCatalog.CompareScales("mania-9k", "mania-10k"), Is.LessThan(0));
            Assert.That(RatingCatalog.CompareScales(RatingCatalog.TypingScale, fourK.Scale), Is.LessThan(0));
        }

        [Test]
        public void SlotsMetadataAndJsonRoundTripPreserveOrderAndAliases()
        {
            var calc4k = RatingCatalog.ForKeymode(KeymodeKey.Vsrg(4));
            var calc7k1 = RatingCatalog.ForKeymode(KeymodeKey.Vsrg(8, 1UL));
            var calcTyping = RatingCatalog.ForTyping("sha256-sample");
            var calcStars = RatingCatalog.ForOfficialStars();

            Assert.That(calc4k.Slots, Has.Count.EqualTo(7));
            Assert.That(calc7k1.Slots, Has.Count.EqualTo(8));
            Assert.That(calc7k1.Slots[7].Key, Is.EqualTo("scratch"));
            Assert.That(calcTyping.Slots, Has.Count.EqualTo(8));
            Assert.That(calcTyping.Slots, Has.All.Property(nameof(RatingSlot.Filterable)).False);
            Assert.That(calcStars.Slots, Is.Empty);

            Assert.That(RatingCatalog.TryResolveSlotIndex(calc4k, "tech", out int techIdx), Is.True);
            Assert.That(calc4k.Slots[techIdx].Key, Is.EqualTo("technical"));
            Assert.That(RatingCatalog.TryResolveSlotIndex(calc4k, "scratch", out _), Is.False);
            Assert.That(RatingCatalog.TryResolveSlotIndex(calc7k1, "scratch", out int scIdx), Is.True);
            Assert.That(scIdx, Is.EqualTo(7));

            string json = RatingCatalog.SerializeSlotsJson(calc7k1.Slots);
            Assert.That(RatingCatalog.TryParseSlotsJson(json, out string[] parsed), Is.True);
            Assert.That(parsed, Is.EqualTo(new[] { "stream", "jumpstream", "handstream", "stamina", "jackspeed", "chordjack", "technical", "scratch" }));
            Assert.That(RatingCatalog.SerializeSlotsJson(calcStars.Slots), Is.EqualTo("[]"));
            Assert.That(RatingCatalog.TryParseSlotsJson("[]", out string[] emptyParsed), Is.True);
            Assert.That(emptyParsed, Is.Empty);
        }
    }
}
