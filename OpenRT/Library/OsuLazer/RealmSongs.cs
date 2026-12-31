using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Realms;
using Realms.Schema;

namespace OpenRT.Library.OsuLazer
{
    /// <summary>The library is stored in a file format, or with fields, that this game does not know.</summary>
    internal sealed class UnknownLayoutException(string message) : Exception(message);

    /// <summary>
    /// Reads the sets out of a copy of osu!'s database. It is the only code that knows how osu! stores them. A damaged file can
    /// end the process inside the database package, where nothing can be caught, so only the reading process calls it.
    /// </summary>
    /// <remarks>
    /// The database also holds the player's name and scores. Only the fields named here are read. Which they are follows osu!'s
    /// own classes (<c>BeatmapSetInfo</c>, <c>BeatmapInfo</c>, <c>RealmNamedFileUsage</c> and <c>RealmFile</c>).
    /// </remarks>
    internal static class RealmSongs
    {
        // The one the package reads without rewriting the file.
        private const byte FileFormat = 24;

        private const string Mania = "mania";

        private const PropertyType Link = PropertyType.Object;
        private const PropertyType Links = PropertyType.Object | PropertyType.Array;

        private sealed record Field(string Class, string Name, PropertyType Type, string? Target = null);

        // osu! has it since version 53 of its fields.
        private static readonly Field OnlineOffset = new("BeatmapSet", "OnlineOffset", PropertyType.Int);

        private static readonly Field Md5 = new("Beatmap", "MD5Hash", PropertyType.String);
        private static readonly Field Difficulty = new("Beatmap", "Difficulty", Link, "BeatmapDifficulty");
        private static readonly Field Keys = new("BeatmapDifficulty", "CircleSize", PropertyType.Float);

        private static readonly Field[] Needed =
        [
            new("BeatmapSet", "ID", PropertyType.Guid),
            new("BeatmapSet", "OnlineID", PropertyType.Int),
            new("BeatmapSet", "DateAdded", PropertyType.Date),
            new("BeatmapSet", "DeletePending", PropertyType.Bool),
            new("BeatmapSet", "Protected", PropertyType.Bool),
            new("BeatmapSet", "Beatmaps", Links, "Beatmap"),
            new("BeatmapSet", "Files", Links, "RealmNamedFileUsage"),
            new("Beatmap", "DifficultyName", PropertyType.String),
            new("Beatmap", "Hash", PropertyType.String),
            new("Beatmap", "Ruleset", Link, "Ruleset"),
            new("Ruleset", "ShortName", PropertyType.String),
            new("RealmNamedFileUsage", "Filename", PropertyType.String),
            new("RealmNamedFileUsage", "File", Link, "File"),
            new("File", "Hash", PropertyType.String)
        ];

        /// <summary>
        /// Reads every set of the database <paramref name="copy"/> and writes those with an osu!mania chart to
        /// <paramref name="list"/>, unless <paramref name="known"/> holds them with the same mark. When it is null they are only
        /// counted.
        /// </summary>
        /// <exception cref="UnknownLayoutException">The library is stored in another way.</exception>
        /// <exception cref="InvalidDataException">The file is no database, or its list would be too large.</exception>
        public static void Write(string copy, IReadOnlyDictionary<Guid, string>? known, LazerList.Writer list)
        {
            CheckFormat(copy);
            using Realm realm = Realm.GetInstance(new RealmConfiguration(copy) { IsReadOnly = true, IsDynamic = true });
            if (Needed.FirstOrDefault(field => !Has(realm, field)) is { } missing)
                throw new UnknownLayoutException($"{missing.Class}.{missing.Name} is missing or of another type");
            bool hasOffset = Has(realm, OnlineOffset);
            bool hasMd5 = Has(realm, Md5);
            bool hasKeys = Has(realm, Difficulty) && Has(realm, Keys);

            var gone = new HashSet<Guid>(known?.Keys ?? []);
            int total = 0, leftOut = 0;
            foreach (IRealmObjectBase set in realm.DynamicApi.All("BeatmapSet"))
            {
                // osu! removes a deleted set at its next start, and never lists a protected one.
                if (set.DynamicApi.Get<bool?>("DeletePending") == true || set.DynamicApi.Get<bool?>("Protected") == true) continue;

                IList<IRealmObjectBase> charts = set.DynamicApi.GetList<IRealmObjectBase>("Beatmaps");
                IList<IRealmObjectBase> files = set.DynamicApi.GetList<IRealmObjectBase>("Files");
                List<LazerChart> mania = charts.Count > LazerRules.MaxChartsPerSet ? [] : ReadCharts(charts, hasMd5, hasKeys, ref leftOut);
                if (charts.Count > LazerRules.MaxChartsPerSet || (mania.Count > 0 && files.Count > LazerRules.MaxFilesPerSet))
                {
                    leftOut++;
                    continue;
                }
                if (mania.Count == 0) continue;
                total++;
                if (known == null) continue;

                long offset = hasOffset ? set.DynamicApi.Get<long?>(OnlineOffset.Name) ?? 0 : 0;
                long online = set.DynamicApi.Get<long?>("OnlineID") ?? 0;
                var read = new LazerSet(set.DynamicApi.Get<Guid>("ID"), online is > 0 and <= int.MaxValue ? (int)online : null,
                    offset is >= short.MinValue and <= short.MaxValue ? (short)offset : (short)0,
                    set.DynamicApi.Get<DateTimeOffset?>("DateAdded") ?? DateTimeOffset.UnixEpoch,
                    mania, ReadFiles(files, ref leftOut));
                string computedMark = read.ComputeMark();
                if (!known.TryGetValue(read.Id, out string? mark)
                    || (mark != computedMark && mark != LazerSet.StampToHex(LazerSet.StampOf(computedMark))))
                    list.Add(read);
                gone.Remove(read.Id);
            }
            list.Finish([.. gone], total, leftOut);
        }

        private static List<LazerChart> ReadCharts(IList<IRealmObjectBase> charts, bool hasMd5, bool hasKeys, ref int leftOut)
        {
            var read = new List<LazerChart>();
            foreach (IRealmObjectBase chart in charts)
            {
                if (chart.DynamicApi.Get<IRealmObjectBase?>("Ruleset") is not { } ruleset || Text(ruleset, "ShortName") != Mania) continue;
                if (Text(chart, "Hash") is not { } hash || !LazerRules.IsSha256(hash))
                {
                    leftOut++;
                    continue;
                }

                string? md5 = hasMd5 ? Text(chart, Md5.Name) : null;
                string? name = Text(chart, "DifficultyName");
                // osu!mania keeps the number of keys where osu! keeps the size of its circles.
                float keys = hasKeys ? chart.DynamicApi.Get<IRealmObjectBase?>(Difficulty.Name)?.DynamicApi.Get<float?>(Keys.Name) ?? 0 : 0;
                read.Add(new LazerChart(hash, LazerRules.IsMd5(md5) ? md5 : null, LazerRules.IsText(name) ? name! : "",
                    LazerRules.IsKeyCount(keys) ? (int)keys : null));
            }
            return read;
        }

        private static List<LazerFile> ReadFiles(IList<IRealmObjectBase> files, ref int leftOut)
        {
            var read = new List<LazerFile>(files.Count);
            foreach (IRealmObjectBase file in files)
            {
                string? name = Text(file, "Filename");
                string? hash = file.DynamicApi.Get<IRealmObjectBase?>("File") is { } stored ? Text(stored, "Hash") : null;
                if (LazerRules.IsFileName(name) && LazerRules.IsSha256(hash)) read.Add(new LazerFile(name!, hash!));
                else leftOut++;
            }
            return read;
        }

        private static string? Text(IRealmObjectBase from, string field) => from.DynamicApi.Get<string?>(field);

        private static bool Has(Realm realm, Field field) =>
            realm.Schema.TryFindObjectSchema(field.Class, out ObjectSchema? found)
            && found.TryFindProperty(field.Name, out Property property)
            && (property.Type & ~PropertyType.Nullable) == field.Type
            && (field.Target == null || property.ObjectType == field.Target);

        // The package names a newer format only in the text of an error, so the header is read here.
        private static void CheckFormat(string copy)
        {
            var header = new byte[LiveDatabase.HeaderBytes];
            using FileStream file = File.OpenRead(copy);
            if (file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length || !header.AsSpan(16, 4).SequenceEqual("T-DB"u8))
                throw new InvalidDataException("the file is no database");
            byte format = header[20 + (header[23] & 1)];
            if (format != FileFormat) throw new UnknownLayoutException($"the file has format {format}, not {FileFormat}");
        }
    }
}
