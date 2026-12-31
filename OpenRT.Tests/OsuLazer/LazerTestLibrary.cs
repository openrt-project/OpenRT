using System.Security.Cryptography;
using System.Text;
using OpenRT.Library.OsuLazer;
using Realms;
using Realms.Schema;

namespace OpenRT.Tests.OsuLazer
{
    /// <summary>One chart as a test writes it. <see cref="Ruleset"/> null leaves the link empty.</summary>
    internal sealed record MadeChart(string Difficulty, string? Hash, string? Md5, string? Ruleset = "mania", float? Keys = 4);

    /// <summary>One set as a test writes it. <see cref="Hash"/> is osu!'s own, of the charts alone. A file's hash null leaves the link empty.</summary>
    internal sealed record MadeSet(int Number, string? Hash, MadeChart[] Charts, (string Name, string? Hash)[] Files, int Offset = 0, bool Deleted = false, bool Protected = false)
    {
        public Guid Id => LazerTestLibrary.IdOf(Number);
    }

    /// <summary>
    /// An invented osu!lazer library in a folder of its own, with a database that has the classes and fields of osu!'s own as far
    /// as OpenRT reads them, and a score with a player's name, which it must not read. Its database is used from one thread.
    /// </summary>
    internal sealed class LazerTestLibrary : IDisposable
    {
        public const string PlayerName = "ExamplePlayer";

        public static readonly DateTimeOffset Added = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);

        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("openrt-lazer-");

        public LazerTestLibrary()
        {
            Folder = root.CreateSubdirectory("osu").FullName;
            WorkFolder = Path.Combine(root.FullName, "work");
        }

        /// <summary>osu!'s folder.</summary>
        public string Folder { get; }

        /// <summary>Where the reader may put its copy; not there until it does.</summary>
        public string WorkFolder { get; }

        public string Database => Path.Combine(Folder, LazerLocation.DatabaseName);

        /// <summary>The classes of the database. Change them before it is opened for the first time.</summary>
        public Dictionary<string, List<Property>> Classes { get; } = new()
        {
            ["BeatmapSet"] =
            [
                Property.Primitive("ID", RealmValueType.Guid, isPrimaryKey: true),
                Property.Primitive("OnlineID", RealmValueType.Int),
                Property.Primitive("DateAdded", RealmValueType.Date),
                Property.ObjectList("Beatmaps", "Beatmap"),
                Property.ObjectList("Files", "RealmNamedFileUsage"),
                Property.Primitive("DeletePending", RealmValueType.Bool),
                Property.Primitive("Hash", RealmValueType.String, isNullable: true),
                Property.Primitive("Protected", RealmValueType.Bool),
                Property.Primitive("OnlineOffset", RealmValueType.Int)
            ],
            ["Beatmap"] =
            [
                Property.Primitive("ID", RealmValueType.Guid, isPrimaryKey: true),
                Property.Primitive("DifficultyName", RealmValueType.String, isNullable: true),
                Property.Object("Ruleset", "Ruleset"),
                Property.Object("Difficulty", "BeatmapDifficulty"),
                Property.Primitive("Hash", RealmValueType.String, isNullable: true),
                Property.Primitive("MD5Hash", RealmValueType.String, isNullable: true),
                Property.Primitive("Hidden", RealmValueType.Bool)
            ],
            ["Ruleset"] = [Property.Primitive("ShortName", RealmValueType.String, isPrimaryKey: true)],
            ["BeatmapDifficulty"] = [Property.Primitive("CircleSize", RealmValueType.Float)],
            ["RealmNamedFileUsage"] = [Property.Object("File", "File"), Property.Primitive("Filename", RealmValueType.String, isNullable: true)],
            ["File"] = [Property.Primitive("Hash", RealmValueType.String, isPrimaryKey: true)],
            ["Score"] = [Property.Primitive("ID", RealmValueType.Guid, isPrimaryKey: true), Property.Primitive("User", RealmValueType.String)]
        };

        public ulong SchemaVersion { get; set; } = 53;

        public static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

        public static Guid IdOf(int number) => new(number, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10);

        /// <summary>A whole set: a 4K and a 7K chart, one for osu! itself, the music and a picture in a folder.</summary>
        public static MadeSet Example(int number, int revision = 0)
        {
            string easy = Sha($"easy {number} {revision}"), hard = Sha($"hard {number}"), circles = Sha($"circles {number}");
            return new MadeSet(number, Sha($"set {number} {revision}"),
                [new("Easy", easy, easy[..32]), new("Hard \u591c\u660e\u3051", hard, hard[..32], Keys: 7), new("Circles", circles, circles[..32], "osu")],
                [
                    ($"Example Artist - Example {number} [Easy].osu", easy), ($"Example Artist - Example {number} [Hard].osu", hard),
                    ($"Example Artist - Example {number} [Circles].osu", circles), ("audio.mp3", Sha($"audio {number}")), ("art/cover.png", Sha($"cover {number}"))
                ], Offset: 3 - number);
        }

        /// <summary>
        /// A set whose files are really there, as osu! stores them: each once, under its hash. The charts are the .osu files among
        /// them. It is not saved in the database.
        /// </summary>
        public MadeSet Store(int number, params (string Name, byte[] Content)[] files)
        {
            var named = new List<(string Name, string? Hash)>();
            var charts = new List<MadeChart>();
            foreach ((string name, byte[] content) in files)
            {
                string hash = Convert.ToHexStringLower(SHA256.HashData(content));
                string path = LazerLocation.FileOf(Folder, hash);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (!File.Exists(path)) File.WriteAllBytes(path, content);
                named.Add((name, hash));
                if (!name.EndsWith(".osu", StringComparison.Ordinal)) continue;

                string text = Encoding.UTF8.GetString(content);
                string Line(string key) => text.Split('\n').First(line => line.StartsWith(key + ":", StringComparison.Ordinal))[(key.Length + 1)..].Trim();
                charts.Add(new MadeChart(Line("Version"), hash, Convert.ToHexStringLower(MD5.HashData(content)), Line("Mode") == "3" ? "mania" : "osu"));
            }
            return new MadeSet(number, Sha(string.Concat(charts.Select(c => c.Hash))), [.. charts], [.. named]);
        }

        /// <summary>A small 4K chart as a file, with <paramref name="sound"/> as the sound of its first note.</summary>
        public static byte[] Chart(string title, string version, int firstNote = 1000, int mode = 3, int? online = null,
            string audio = "audio.wav", string background = "bg.png", string sound = "") => Encoding.UTF8.GetBytes(
            $"osu file format v14\n\n[General]\nAudioFilename: {audio}\nMode: {mode}\n\n[Metadata]\n"
            + $"Title:{title}\nArtist:Artist\nCreator:Mapper\nVersion:{version}\n{(online == null ? "" : $"BeatmapSetID:{online}\n")}\n"
            + "[Difficulty]\nCircleSize:4\nOverallDifficulty:8\n\n"
            + $"[Events]\n0,0,\"{background}\",0,0\n\n[TimingPoints]\n0,500,4,2,0,100,1,0\n1000,-50,4,2,0,60,0,0\n\n[HitObjects]\n"
            + $"64,192,{firstNote},1,0,0:0:0:0:{sound}\n192,192,{firstNote + 400},1,0,0:0:0:0:\n448,192,{firstNote + 600},128,0,{firstNote + 900}:0:0:0:0:\n");

        /// <summary>What a reader has to find of <see cref="Example"/>.</summary>
        public static LazerSet Expected(int number, int revision = 0) => AsRead(Example(number, revision));

        /// <summary>What a reader has to find of a proper set.</summary>
        public static LazerSet AsRead(MadeSet made)
        {
            return new LazerSet(made.Id, made.Number, (short)made.Offset, Added,
                [.. made.Charts.Where(c => c.Ruleset == "mania").Select(c => new LazerChart(c.Hash!, c.Md5, c.Difficulty, (int?)c.Keys))],
                [.. made.Files.Select(f => new LazerFile(f.Name, f.Hash!))]);
        }

        public static string Text(LazerSet set) =>
            $"{set.Id} {set.OnlineId} {set.OnlineOffset} {set.Added:O}\n{string.Join('\n', set.Charts)}\n{string.Join('\n', set.Files)}";

        public RealmConfiguration Configuration()
        {
            var schema = new RealmSchema.Builder();
            foreach ((string name, List<Property> fields) in Classes)
            {
                var kind = name is "RealmNamedFileUsage" or "BeatmapDifficulty" ? ObjectSchema.ObjectType.EmbeddedObject : ObjectSchema.ObjectType.RealmObject;
                var made = new ObjectSchema.Builder(name, kind);
                fields.ForEach(field => made.Add(field));
                schema.Add(made);
            }
            return new RealmConfiguration(Database) { Schema = schema.Build(), SchemaVersion = SchemaVersion };
        }

        /// <summary>Opens the database as osu! does while it runs.</summary>
        public Realm Open() => Realm.GetInstance(Configuration());

        /// <summary>Saves <paramref name="sets"/> in one step and closes the database; a set that is there already is replaced.</summary>
        public void Save(params MadeSet[] sets)
        {
            using Realm realm = Open();
            Save(realm, sets);
        }

        public void Save(Realm realm, params MadeSet[] sets) => realm.Write(() =>
        {
            foreach (MadeSet set in sets) Put(realm, set);
        });

        public void Remove(params int[] numbers)
        {
            using Realm realm = Open();
            realm.Write(() =>
            {
                foreach (int number in numbers) realm.Remove(realm.DynamicApi.Find("BeatmapSet", (Guid?)IdOf(number))!);
            });
        }

        private bool Has(string type, string field) => Classes.TryGetValue(type, out var fields) && fields.Any(f => f.Name == field);

        /// <summary>Writes one set as a part of a save that is under way.</summary>
        public void Put(Realm realm, MadeSet set)
        {
            if (realm.DynamicApi.Find("BeatmapSet", (Guid?)set.Id) is { } old) realm.Remove(old);
            IRealmObjectBase made = realm.DynamicApi.CreateObject("BeatmapSet", (Guid?)set.Id);
            made.DynamicApi.Set("OnlineID", set.Number);
            made.DynamicApi.Set("DateAdded", Added);
            made.DynamicApi.Set("Hash", set.Hash);
            made.DynamicApi.Set("DeletePending", set.Deleted);
            made.DynamicApi.Set("Protected", set.Protected);
            if (Has("BeatmapSet", "OnlineOffset")) made.DynamicApi.Set("OnlineOffset", set.Offset);

            IList<IRealmObjectBase> charts = made.DynamicApi.GetList<IRealmObjectBase>("Beatmaps");
            foreach (MadeChart chart in set.Charts)
            {
                IRealmObjectBase one = realm.DynamicApi.CreateObject("Beatmap", (Guid?)Guid.NewGuid());
                one.DynamicApi.Set("DifficultyName", chart.Difficulty);
                one.DynamicApi.Set("Hash", chart.Hash);
                if (Has("Beatmap", "MD5Hash")) one.DynamicApi.Set("MD5Hash", chart.Md5);
                if (chart.Ruleset != null) one.DynamicApi.Set("Ruleset", RealmValue.Object(Named(realm, "Ruleset", chart.Ruleset)));
                if (chart.Keys != null && Has("Beatmap", "Difficulty"))
                    realm.DynamicApi.CreateEmbeddedObjectForProperty(one, "Difficulty").DynamicApi.Set("CircleSize", chart.Keys.Value);
                charts.Add(one);
            }

            IList<IEmbeddedObject> files = made.DynamicApi.GetList<IEmbeddedObject>("Files");
            foreach ((string name, string? hash) in set.Files)
            {
                IEmbeddedObject one = realm.DynamicApi.AddEmbeddedObjectToList(files);
                one.DynamicApi.Set("Filename", name);
                if (hash != null) one.DynamicApi.Set("File", RealmValue.Object(Named(realm, "File", hash)));
            }

            if (!realm.DynamicApi.All("Score").Any())
                realm.DynamicApi.CreateObject("Score", (Guid?)Guid.NewGuid()).DynamicApi.Set("User", PlayerName);
        }

        private static IRealmObjectBase Named(Realm realm, string type, string key) =>
            realm.DynamicApi.Find(type, key) ?? realm.DynamicApi.CreateObject(type, key);

        public void Dispose() => WindowsFileLock.Retry(() => root.Delete(recursive: true));
    }
}
