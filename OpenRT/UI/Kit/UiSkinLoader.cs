using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// Loads UI skins from JSON files. Each skin starts from the skin it names in "extends" (the built-in
    /// default when it names none) and overrides only the values it sets; arrays (layout regions) are
    /// replaced, not merged.
    /// </summary>
    public static class UiSkinLoader
    {
        public const string DefaultName = "default";

        public static string DefaultDirectory => Path.Combine(AppContext.BaseDirectory, "Resources", "UiSkins");

        public static JsonSerializer Serializer { get; } = JsonSerializer.Create(new JsonSerializerSettings
        {
            Converters = { new Colour4JsonConverter() },
            MissingMemberHandling = MissingMemberHandling.Error
        });

        private static readonly JsonMergeSettings Merge = new()
        {
            MergeArrayHandling = MergeArrayHandling.Replace,
            MergeNullValueHandling = MergeNullValueHandling.Ignore
        };

        private static JObject DefaultJson() => JObject.FromObject(UiSkin.CreateDefault(), Serializer);

        /// <summary>
        /// Lays <paramref name="overlay"/> over <paramref name="target"/>. Judgment colours set without dark ones apply in
        /// both themes, so they are laid over the inherited dark set as well.
        /// </summary>
        private static void Overlay(JObject target, JObject overlay)
        {
            if (overlay["darkJudgements"] == null && overlay["judgements"] is JObject judgements && target["darkJudgements"] is JObject dark)
                dark.Merge(judgements, Merge);
            target.Merge(overlay, Merge);
        }

        /// <summary>The skin in <paramref name="json"/>; values that would fail while drawing throw a <see cref="JsonSerializationException"/>.</summary>
        private static UiSkin Read(JObject json)
        {
            var skin = json.ToObject<UiSkin>(Serializer) ?? UiSkin.CreateDefault();
            if (skin.RowArt.Problem() is { } problem) throw new JsonSerializationException(problem);
            return skin;
        }

        /// <summary>
        /// <paramref name="skin"/> with its settings applied: for each setting the skin offers, the patch of the choice in
        /// <paramref name="chosen"/> (setting key → choice key), or of the setting's default, is laid over the skin. Choices
        /// are checked when skins load (<see cref="LoadAll"/>), so applying them does not fail.
        /// </summary>
        public static UiSkin ApplySettings(UiSkin skin, IReadOnlyDictionary<string, string>? chosen)
        {
            if (skin.Settings.Count == 0) return skin;
            var json = JObject.FromObject(skin, Serializer);
            foreach (var (key, setting) in skin.Settings)
            {
                string? pick = chosen != null && chosen.TryGetValue(key, out var picked) ? picked : null;
                if (setting.Choices.TryGetValue(setting.ChoiceOrDefault(pick), out var choice))
                    Overlay(json, (JObject)choice.Patch.DeepClone());
            }
            return Read(json);
        }

        /// <summary>
        /// Drops the setting choices of <paramref name="skin"/> whose patches cannot be applied, and settings left without
        /// choices; a default that is not one of the choices becomes the first choice. Each problem is reported.
        /// </summary>
        private static UiSkin CheckSettings(UiSkin skin, string name, Action<string> report)
        {
            foreach (var (key, setting) in skin.Settings.ToList())
            {
                foreach (var (choiceKey, choice) in setting.Choices.ToList())
                {
                    try
                    {
                        var json = JObject.FromObject(skin, Serializer);
                        Overlay(json, (JObject)choice.Patch.DeepClone());
                        Read(json);
                    }
                    catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException)
                    {
                        report($"[WARN] ERR_UI_SKIN_SETTING_INVALID: '{name}' setting '{key}' choice '{choiceKey}': {ex.Message}");
                        setting.Choices.Remove(choiceKey);
                    }
                }
                if (setting.Choices.Count == 0)
                {
                    report($"[WARN] ERR_UI_SKIN_SETTING_EMPTY: '{name}' setting '{key}' has no usable choices");
                    skin.Settings.Remove(key);
                    continue;
                }
                if (!setting.Choices.ContainsKey(setting.Default))
                {
                    string first = setting.Choices.Keys.First();
                    report($"[WARN] ERR_UI_SKIN_SETTING_DEFAULT: '{name}' setting '{key}': default '{setting.Default}' is not a choice; using '{first}'");
                    setting.Default = first;
                }
            }
            return skin;
        }

        /// <summary>A skin from JSON text, laid over <paramref name="baseSkin"/> (the built-in default when null).</summary>
        public static UiSkin Parse(string json, UiSkin? baseSkin = null)
        {
            var merged = baseSkin == null ? DefaultJson() : JObject.FromObject(baseSkin, Serializer);
            Overlay(merged, JObject.Parse(json));
            return Read(merged);
        }

        /// <summary>
        /// Every *.json skin in <paramref name="directory"/>, by name, plus the built-in default. A skin that
        /// cannot be read, or extends a missing skin or itself, is reported and left out.
        /// </summary>
        public static Dictionary<string, UiSkin> LoadAll(string directory, Action<string>? report = null)
        {
            report ??= Console.WriteLine;
            var raw = new Dictionary<string, JObject>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(directory))
            {
                foreach (var file in Directory.GetFiles(directory, "*.json").OrderBy(f => f, StringComparer.Ordinal))
                {
                    try
                    {
                        var obj = JObject.Parse(File.ReadAllText(file));
                        string name = obj.Value<string>("name") ?? Path.GetFileNameWithoutExtension(file);
                        obj["name"] = name;
                        raw[name] = obj;
                    }
                    catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                    {
                        report($"[WARN] ERR_UI_SKIN_UNREADABLE: {file}: {ex.Message}");
                    }
                }
            }

            // A default.json file is laid over the built-in default, and every other skin starts from it.
            var defaultJson = DefaultJson();
            if (raw.Remove(DefaultName, out var defaultFile))
            {
                defaultFile.Remove("extends");
                Overlay(defaultJson, defaultFile);
            }
            var resolved = new Dictionary<string, JObject>(StringComparer.OrdinalIgnoreCase) { [DefaultName] = defaultJson };
            var skins = new Dictionary<string, UiSkin>(StringComparer.OrdinalIgnoreCase);
            try
            {
                skins[DefaultName] = CheckSettings(Read(defaultJson), DefaultName, report);
            }
            catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException)
            {
                report($"[WARN] ERR_UI_SKIN_INVALID: '{DefaultName}': {ex.Message}");
                resolved[DefaultName] = DefaultJson();
                skins[DefaultName] = UiSkin.CreateDefault();
            }

            JObject? Resolve(string name, HashSet<string> chain)
            {
                if (resolved.TryGetValue(name, out var done)) return done;
                if (!raw.TryGetValue(name, out var own))
                {
                    report($"[WARN] ERR_UI_SKIN_BASE_MISSING: no skin named '{name}'");
                    return null;
                }
                if (!chain.Add(name))
                {
                    report($"[WARN] ERR_UI_SKIN_EXTENDS_CYCLE: '{string.Join("' -> '", chain)}' -> '{name}'");
                    return null;
                }

                string baseName = own.Value<string>("extends") ?? DefaultName;
                var baseJson = Resolve(baseName, chain);
                if (baseJson == null) return null;

                var merged = (JObject)baseJson.DeepClone();
                Overlay(merged, own);
                resolved[name] = merged;
                return merged;
            }

            foreach (var name in raw.Keys)
            {
                var json = Resolve(name, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                if (json == null) continue;
                try
                {
                    skins[name] = CheckSettings(Read(json), name, report);
                }
                catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException)
                {
                    report($"[WARN] ERR_UI_SKIN_INVALID: '{name}': {ex.Message}");
                }
            }
            return skins;
        }
    }
}
