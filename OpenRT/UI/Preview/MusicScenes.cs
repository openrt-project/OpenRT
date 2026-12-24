using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.UI.Screens;

namespace OpenRT.UI.Preview
{
    /// <summary>The music screen in each of its states, over invented songs, for captures and audits.</summary>
    public static class MusicScenes
    {
        private static readonly (string Title, string Artist, int Seconds, double Bpm, int[] Keys)[] Songs =
        {
            ("Midnight Pulse", "Sora Takahashi", 134, 168, new[] { 4 }),
            ("Lantern Parade", "Mirei Aozora", 182, 174, new[] { 4, 7 }),
            ("Glass Harbor", "Northline", 161, 150, new[] { 4 }),
            ("Paper Comet", "Suzu & Tack", 118, 192, new[] { 7 }),
            ("Violet Engine", "Kestrel Unit", 250, 205, new[] { 8 }),
            ("Midnight Tram", "Oru", 153, 128, new[] { 4, 7 }),
            ("Sugar Static", "Pebble Choir", 127, 182, new[] { 0 }),
            ("Slow Fireworks", "Hana Iwase", 207, 140, new[] { 4 }),
            ("Copper Rain", "Daylight Office", 172, 160, new[] { 0, 4 }),
            ("Orbit Diary", "Kiri", 195, 178, new[] { 7 }),
            ("Last Bus Home", "Northline", 140, 132, new[] { 4 }),
            ("紙灯籠のゆくえ", "港町ランタン楽団", 166, 172, new[] { 4, 7 }),
            ("すりガラスの天気予報", "青空ミレイ", 149, 158, new[] { 4 }),
            ("종이 등불의 항해", "항구 밤 악단", 188, 144, new[] { 7 }),
            ("유리창 너머 새벽 버스", "이하늘빛", 131, 180, new[] { 0, 4 }),
            ("The Extraordinarily Long Voyage of the Paper Lantern Across the Midnight Harbor (Extended Sunrise Version)",
                "The Lantern Club and the Harbor Night Orchestra featuring Friends From Far Away", 3725, 96, new[] { 4, 5, 6, 7, 9 })
        };

        /// <summary>The invented songs as library sets; a key count of 0 is a typing chart.</summary>
        public static IReadOnlyList<BeatmapSet> Sets() => Songs.Select((s, index) => new BeatmapSet
        {
            SetKey = $"music-sample-{index}",
            AudioFilePath = "sample.ogg",
            Meta = new BeatmapMeta { SongName = s.Title, ArtistName = s.Artist, Mapper = "OpenRT", Bpm = s.Bpm },
            Difficulties = s.Keys.Select(keys => new BeatmapDifficulty
            {
                Name = keys == 0 ? "Typing" : $"{keys}K",
                Mode = keys == 0 ? GameMode.Typing : GameMode.Vsrg,
                KeyCount = keys == 0 ? KeymodeKey.Typing.KeyCount : keys,
                ScratchMask = keys == 8 ? 1UL : 0UL,
                Length = TimeSpan.FromSeconds(s.Seconds)
            }).ToList()
        }).ToList();

        /// <summary>A song playing a third of the way in, three songs queued and two liked.</summary>
        public static MusicViewModel Playing(MenuRailStyle style = MenuRailStyle.IconsAndLabels)
        {
            var list = MusicSongList.Build(Sets());
            var rows = list.Songs;
            var current = rows.First(s => s.Title == "Lantern Parade");
            var density = new float[MusicView.DensityBars];
            for (int i = 0; i < density.Length; i++)
                density[i] = (float)(0.25 + 0.75 * Math.Abs(Math.Sin(i * 0.33) * Math.Cos(i * 0.11 + 1.0)));
            return new MusicViewModel
            {
                Summary = Texts.Music.SongsTotalHours(1807, 81),
                Rows = rows,
                Now = new MusicNowView(current.Key, current, Playing: true, Loading: false, Warning: null, current.Length.TotalMilliseconds, density),
                Liked = new HashSet<string> { current.Key, rows[0].Key },
                UpNext = rows.Where(s => s != current).Take(5).Select(s => s.Key).ToArray(),
                Find = list.Find,
                Repeat = RepeatMode.All,
                Volume = 0.7f,
                UserPill = SongSelectUserPill.Build(StandInWords.Say("Player"), KeymodeKey.Vsrg(4), 14.82, null, 0),
                RailStyle = style
            };
        }

        /// <summary>The position shown with <see cref="Playing"/>.</summary>
        public const double PositionMs = 69_000;

        public static MusicViewModel Loading() => Playing() with { Library = MusicLibraryState.Loading };

        public static MusicViewModel NoSongs() => Playing() with { Library = MusicLibraryState.Empty };

        /// <summary>A library whose songs are all key-sounded.</summary>
        public static MusicViewModel NoSongsWithMusic() => NoSongs() with { SongsLeftOut = true };

        public static MusicViewModel NothingFound() => Playing() with { Query = StandInWords.Say("zzz"), Rows = Array.Empty<MusicSong>() };

        public static MusicViewModel NothingLiked() => Playing() with { Set = MusicSet.Liked, Rows = Array.Empty<MusicSong>() };

        public static MusicViewModel CannotPlay()
        {
            var playing = Playing();
            var now = playing.Now!;
            return playing with
            {
                Now = now with { Playing = false, Warning = Texts.Music.AudioUnreadableSkipping() },
                Broken = new HashSet<string> { now.Key, playing.UpNext[1] }
            };
        }

        public static MusicViewModel EmptyQueue() => Playing() with { UpNext = Array.Empty<string>() };

        /// <summary>The last song of the list playing with repeat off and nothing queued.</summary>
        public static MusicViewModel LastSong() => EmptyQueue() with { Repeat = RepeatMode.Off, ListEnds = true };

        /// <summary>A Japanese song playing, with Japanese and Korean titles and artists listed and queued.</summary>
        public static MusicViewModel OtherScripts()
        {
            var playing = Playing();
            // Stable, so the Latin titles keep their order after the others.
            var rows = playing.Rows.OrderBy(s => s.Title[0] < 0x3000).ToArray();
            var current = rows.First(s => s.Title == "紙灯籠のゆくえ");
            return playing with
            {
                Rows = rows,
                Now = playing.Now! with { Key = current.Key, Song = current, LengthMs = current.Length.TotalMilliseconds },
                Liked = new HashSet<string> { current.Key },
                UpNext = rows.Where(s => s != current).Take(5).Select(s => s.Key).ToArray()
            };
        }

        /// <summary>Before any song was picked, with shuffle on and the volume muted.</summary>
        public static MusicViewModel NothingPlaying() =>
            Playing() with { Now = null, UpNext = Array.Empty<string>(), Shuffle = true, Repeat = RepeatMode.One, Muted = true, Speed = 1.25 };

        /// <summary>Every state by the name of its capture.</summary>
        public static IReadOnlyList<(string Name, MusicViewModel Model)> All() => new[]
        {
            ("playing", Playing()),
            ("playing-bare-rail", Playing(MenuRailStyle.IconsOnly) with { RailTooltip = 1 }),
            ("loading", Loading()),
            ("no-songs", NoSongs()),
            ("no-songs-with-music", NoSongsWithMusic()),
            ("nothing-found", NothingFound()),
            ("nothing-liked", NothingLiked()),
            ("cannot-play", CannotPlay()),
            ("empty-queue", EmptyQueue()),
            ("last-song", LastSong()),
            ("other-scripts", OtherScripts()),
            ("nothing-playing", NothingPlaying())
        };
    }
}
