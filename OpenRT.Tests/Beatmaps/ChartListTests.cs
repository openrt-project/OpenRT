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
        private static readonly BeatmapSet[] Songs = Enumerable.Range(1, 8).Select(number =>
        {
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = $"Invented {number}", ArtistName = "Nobody" } };
            set.Difficulties.Add(new BeatmapDifficulty { ParentSet = set, Name = "Normal", Mode = GameMode.Vsrg, KeyCount = 4 });
            return set;
        }).ToArray();

        private static void Show(ChartList list, IEnumerable<int> songs) => list.PopulateFiltered(
            songs.Select(number => (Songs[number - 1], (IReadOnlyList<BeatmapDifficulty>)Songs[number - 1].Difficulties)), keepView: true);

        // As when a rating arrives that the search leaves out. The list after that has one more song in front.
        [TestCase(3, 1, 4)]
        [TestCase(3, -1, 2)]
        [TestCase(8, 1, 1)]
        [TestCase(8, -1, 7)]
        public void TheArrowKeysGoToTheSongsBesideOneThatLeftTheList(int selected, int direction, int expected)
        {
            var list = new ChartList();
            Show(list, Enumerable.Range(2, 7));
            list.Select(Songs[selected - 1], Songs[selected - 1].Difficulties[0]);
            Show(list, Enumerable.Range(2, 7).Where(number => number != selected));
            Show(list, Enumerable.Range(1, 8).Where(number => number != selected));
            Assert.That(list.SelectedSet, Is.SameAs(Songs[selected - 1]), "the list only came again");

            if (direction > 0) list.SelectNext();
            else list.SelectPrevious();

            Assert.That(list.SelectedSet, Is.SameAs(Songs[expected - 1]));
        }
    }
}
