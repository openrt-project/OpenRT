using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;

namespace OpenRT.Tests.Beatmaps
{
    /// <summary>Song select's list when the selected chart is not in it.</summary>
    [TestFixture]
    public class ChartListTests
    {
        // Each with an easy and a hard chart.
        private static readonly BeatmapSet[] Songs = Enumerable.Range(1, 4).Select(number =>
        {
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = $"Invented {number}", ArtistName = "Nobody" } };
            foreach (string name in new[] { "Easy", "Hard" })
                set.Difficulties.Add(new BeatmapDifficulty { ParentSet = set, Name = name, Mode = GameMode.Vsrg, KeyCount = 4 });
            return set;
        }).ToArray();

        // Lists the hard charts of these songs, as when the same search is answered again.
        private static void Show(ChartList list, params int[] songs) => list.PopulateFiltered(
            songs.Select(number => (Songs[number - 1], (IReadOnlyList<BeatmapDifficulty>)new[] { Songs[number - 1].Difficulties[1] })), keepView: true);

        private static void Press(ChartList list, bool down)
        {
            if (down) list.SelectNext();
            else list.SelectPrevious();
        }

        // Whatever was listed around it before, a chart outside the list has no row.
        [TestCase(true, 1)]
        [TestCase(false, 4)]
        public void FromAChartOutsideTheListTheArrowKeysGoToItsEnds(bool down, int expected)
        {
            var list = new ChartList();
            Show(list, 1, 2, 3);
            list.Select(Songs[1], Songs[1].Difficulties[1]);
            Show(list, 3);
            Show(list, 1, 3, 4);
            Assert.That((list.SelectedSet, list.SelectedIndex), Is.EqualTo((Songs[1], -1)));

            Press(list, down);

            Assert.That(list.SelectedSet, Is.SameAs(Songs[expected - 1]));
        }

        // A difficulty chosen by its button, which the search leaves out.
        [TestCase(true, 3)]
        [TestCase(false, 1)]
        public void FromAChartBesideTheListTheArrowKeysGoOnFromItsSong(bool down, int expected)
        {
            var list = new ChartList();
            Show(list, 1, 2, 3);
            list.Select(Songs[1], Songs[1].Difficulties[0]);
            Assert.That(list.SelectedIndex, Is.EqualTo(1));
            Show(list, 1, 2, 3, 4);
            Assert.That((list.SelectedDifficulty, list.SelectedIndex), Is.EqualTo((Songs[1].Difficulties[0], 1)));

            Press(list, down);

            Assert.That(list.SelectedSet, Is.SameAs(Songs[expected - 1]));
        }
    }
}
