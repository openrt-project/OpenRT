using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenRT.Formats.Importers
{
    /// <summary>
    /// Which lane each note channel of a measure chart plays in: 5 or 7 keys with a scratch, the same for two players,
    /// 9 keys, or 18. It is told from where the notes are, since headers such as <c>#PLAYER</c> do not say it reliably.
    /// Button orders follow the channel tables of the BMS command memo
    /// (https://hitkey.nekokan.dyndns.info/cmds.htm): 1P uses channels 1x, 2P 2x, and the long note and mine channels
    /// 5x, 6x, Dx and Ex follow them.
    /// </summary>
    internal sealed class MeasureLanes
    {
        // Lanes from left to right, each as the visible-note channel that feeds it. A scratch channel ends in 6.
        private static readonly string[] Five = { "16", "11", "12", "13", "14", "15" };
        private static readonly string[] Seven = { "16", "11", "12", "13", "14", "15", "18", "19" };
        private static readonly string[] FivePerSide = { "16", "11", "12", "13", "14", "15", "21", "22", "23", "24", "25", "26" };
        private static readonly string[] SevenPerSide = { "16", "11", "12", "13", "14", "15", "18", "19", "21", "22", "23", "24", "25", "28", "29", "26" };

        // The two ways of writing 9 buttons keep buttons 1 to 5 on the same channels and put 6 to 9 elsewhere.
        private static readonly string[] FirstFive = { "11", "12", "13", "14", "15" };
        private static readonly string[] UpperOnSecondSide = { "22", "23", "24", "25" };
        private static readonly string[] UpperOnFirstSide = { "18", "19", "16", "17" };

        private static readonly string[] Eighteen =
        {
            "11", "12", "13", "14", "15", "18", "19", "16", "17",
            "21", "22", "23", "24", "25", "28", "29", "26", "27"
        };

        // Single-player charts often carry a note or two in a lane they do not use; a chart that needs those lanes fills
        // them. It takes both more than a handful and a tenth of the chart to say that it does.
        private const int MaxStrayNotes = 8;
        private const int StrayNoteShare = 10;

        private readonly string[] lanes;

        private MeasureLanes(string[] lanes, bool hasScratch)
        {
            this.lanes = lanes;
            for (int lane = 0; hasScratch && lane < lanes.Length; lane++)
            {
                if (lanes[lane].EndsWith('6'))
                    ScratchMask |= 1UL << lane;
            }
        }

        public int KeyCount => lanes.Length;

        public ulong ScratchMask { get; }

        /// <summary>Whether the chart is played by two players, or with two players' hands, one half each.</summary>
        public bool TwoHalves => lanes == FivePerSide || lanes == SevenPerSide || lanes == Eighteen;

        /// <summary>
        /// The lane of a channel and what its objects are (0 visible notes, 1 long note ends, 2 mines), or false when
        /// the channel plays in no lane.
        /// </summary>
        public bool TryMap(string channel, out int lane, out int kind)
        {
            lane = -1;
            kind = -1;
            if (channel.Length != 2) return false;

            (char side, kind) = channel[0] switch
            {
                '1' => ('1', 0),
                '2' => ('2', 0),
                '5' => ('1', 1),
                '6' => ('2', 1),
                'D' => ('1', 2),
                'E' => ('2', 2),
                _ => ('0', -1)
            };
            if (kind < 0) return false;

            lane = Array.IndexOf(lanes, string.Concat(side.ToString(), channel.AsSpan(1)));
            return lane >= 0;
        }

        /// <summary>
        /// Whether a channel holds visible notes or long note ends of either player, whether or not a layout has a lane
        /// for it; <paramref name="longNote"/> says which of the two.
        /// </summary>
        public static bool IsKeyChannel(string channel, out bool longNote)
        {
            longNote = channel.Length == 2 && channel[0] is '5' or '6';
            return channel.Length == 2 && channel[0] is '1' or '2' or '5' or '6' && channel[1] is >= '1' and <= '9';
        }

        /// <summary>The layout of a chart with these channel lines; <paramref name="isBme"/> says it has 7 keys a side.</summary>
        public static MeasureLanes Read(IReadOnlyList<(string Channel, string Data)> lines, bool isPms, bool isBme)
        {
            // Objects by the visible-note channel their lane is named for.
            var notes = new Dictionary<string, long>(StringComparer.Ordinal);
            var written = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (channel, data) in lines)
            {
                char side = channel[0] is '1' or '5' or 'D' ? '1' : channel[0] is '2' or '6' or 'E' ? '2' : '0';
                if (side == '0' || channel[1] is < '1' or > '9')
                    continue;

                string named = string.Concat(side.ToString(), channel.AsSpan(1));
                written.Add(named);
                long count = 0;
                for (int i = 0; i + 1 < data.Length; i += 2)
                {
                    if (data[i] != '0' || data[i + 1] != '0') count++;
                }
                notes[named] = notes.GetValueOrDefault(named) + count;
            }

            return isPms ? ReadButtons(notes, written) : ReadKeys(notes, written, isBme);
        }

        private static MeasureLanes ReadKeys(Dictionary<string, long> notes, HashSet<string> written, bool isBme)
        {
            // Channel x7 is a pedal here, which is never played.
            long first = notes.Where(n => n.Key[0] == '1' && n.Key[1] != '7').Sum(n => n.Value);
            long second = notes.Where(n => n.Key[0] == '2' && n.Key[1] != '7').Sum(n => n.Value);
            bool twoPlayers = !IsStray(second, first + second);

            // The second player's channels say how many keys a side has only when that side is played.
            bool seven = isBme || written.Contains("18") || written.Contains("19")
                || (twoPlayers && (written.Contains("28") || written.Contains("29")));

            string[] lanes = twoPlayers ? (seven ? SevenPerSide : FivePerSide) : (seven ? Seven : Five);
            return new MeasureLanes(lanes, hasScratch: true);
        }

        private static MeasureLanes ReadButtons(Dictionary<string, long> notes, HashSet<string> written)
        {
            long Count(IEnumerable<string> channels) => channels.Sum(c => notes.GetValueOrDefault(c));

            long onSecondSide = Count(UpperOnSecondSide);
            long onFirstSide = Count(UpperOnFirstSide);
            // Buttons of the second player that no 9-button layout uses.
            long beyond = Count(Eighteen.Skip(9).Except(UpperOnSecondSide));
            long total = Count(Eighteen);

            bool secondSide = onSecondSide > onFirstSide
                || (onSecondSide == onFirstSide && UpperOnSecondSide.Any(written.Contains));
            var (upper, other) = secondSide
                ? (UpperOnSecondSide, UpperOnFirstSide)
                : (UpperOnFirstSide, UpperOnSecondSide);
            var lanes = FirstFive.Concat(upper).ToArray();

            if (IsStray(beyond + Count(other), total))
                return new MeasureLanes(lanes, hasScratch: false);

            // A 9-button chart that mixes the two ways of writing it: the notes of the other one take the buttons this
            // one leaves empty, both kept in their own order from left to right.
            var used = other.Where(c => notes.GetValueOrDefault(c) > 0).ToList();
            var free = Enumerable.Range(FirstFive.Length, upper.Length).Where(lane => notes.GetValueOrDefault(lanes[lane]) == 0).ToList();
            if (IsStray(beyond, total) && used.Count <= free.Count)
            {
                for (int i = 0; i < used.Count; i++)
                    lanes[free[i]] = used[i];
                return new MeasureLanes(lanes, hasScratch: false);
            }

            return new MeasureLanes(Eighteen, hasScratch: false);
        }

        private static bool IsStray(long outside, long total) =>
            outside <= MaxStrayNotes || outside * StrayNoteShare < total;
    }
}
