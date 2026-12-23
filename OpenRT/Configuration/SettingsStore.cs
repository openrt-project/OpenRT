using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using OpenRT.Framework.Bindables;
using OpenRT.Storage;

namespace OpenRT.Configuration
{
    /// <summary>
    /// The player's settings in <c>settings.json</c> in the data folder. Each bound setting takes its saved value once
    /// (a value that is missing or cannot be read keeps the default) and is written back shortly after it changes,
    /// through a temporary file, so a crash never leaves a half-written file. Keys this build does not know are kept,
    /// so a newer build's settings survive a run of an older one.
    /// </summary>
    public sealed class SettingsStore : IDisposable
    {
        public const string FileName = "settings.json";

        /// <summary>The number of the last step of <see cref="UpgradeTo"/> the file has had.</summary>
        public const string VersionKey = "settings.version";

        /// <summary>Changes are gathered for this long before the file is written.</summary>
        public const int SaveDelayMs = 500;

        /// <summary>
        /// The shorter delay for a setting a player changes in quick steps and expects to survive a crash right after, such as a
        /// volume turned with the wheel. A burst of steps is still one write: each step restarts the wait.
        /// </summary>
        public const int QuickSaveDelayMs = 100;

        private static readonly JsonSerializer Serializer = JsonSerializer.Create(new JsonSerializerSettings
        {
            Converters = { new StringEnumConverter() }
        });

        private readonly string path;
        private readonly Action<string> report;
        private readonly object sync = new();
        // Held for a whole write and taken before sync, so writes never overlap and a flush waits for the one in progress.
        private readonly object writing = new();
        private readonly JObject saved;
        private readonly Dictionary<string, Func<JToken>> values = new(StringComparer.Ordinal);
        private readonly Timer saveTimer;
        private readonly bool writable;
        private bool savePending;
        private int saveCount;

        public string FilePath => path;

        /// <summary>How many times the file has been written (or attempted) since the store was made.</summary>
        public int SaveCount => Volatile.Read(ref saveCount);

        /// <param name="writable">False reads the saved settings but never writes them (visual snapshot runs change settings on purpose).</param>
        public SettingsStore(string dataRoot, Action<string>? report = null, bool writable = true)
        {
            path = Path.Combine(dataRoot, FileName);
            this.writable = writable;
            this.report = report ?? Console.WriteLine;
            saved = Load();
            saveTimer = new Timer(_ => Save(), null, Timeout.Infinite, Timeout.Infinite);
        }

        /// <summary>
        /// Gives <paramref name="bindable"/> its saved value under <paramref name="key"/>, if there is a readable one, and
        /// saves the setting whenever it changes, <paramref name="saveDelayMs"/> after the last change. The file holds every
        /// setting, so one write is shared: the delay of the most recent change decides when it happens.
        /// </summary>
        public void Bind<T>(string key, Bindable<T> bindable, int saveDelayMs = SaveDelayMs)
        {
            lock (sync)
            {
                if (saved.TryGetValue(key, StringComparison.Ordinal, out var token))
                {
                    try
                    {
                        var value = token.ToObject<T>(Serializer);
                        if (value != null) bindable.Value = value;
                    }
                    catch (Exception ex) when (ex is JsonException or ArgumentException or FormatException or InvalidCastException or OverflowException)
                    {
                        report($"[WARN] ERR_SETTINGS_VALUE_INVALID: '{key}' in {path}: {ex.Message}; keeping the default");
                    }
                }
                values[key] = () => bindable.Value == null ? JValue.CreateNull() : JToken.FromObject(bindable.Value, Serializer);
            }
            bindable.ValueChanged += _ => ScheduleSave(saveDelayMs);
        }

        /// <summary>
        /// Binds a structured JSON subtree under <paramref name="key"/>: passes any saved token to <paramref name="load"/>,
        /// writes the token returned by <paramref name="serialize"/> on every save, and returns a callback the owner invokes
        /// whenever its state changes.
        /// </summary>
        public Action BindStructured(string key, Action<JToken> load, Func<JToken> serialize, int saveDelayMs = SaveDelayMs)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            ArgumentNullException.ThrowIfNull(load);
            ArgumentNullException.ThrowIfNull(serialize);
            lock (sync)
            {
                if (saved.TryGetValue(key, StringComparison.Ordinal, out var token))
                {
                    try
                    {
                        load(token);
                    }
                    catch (Exception ex) when (ex is JsonException or ArgumentException or FormatException or InvalidCastException or OverflowException)
                    {
                        report($"[WARN] ERR_SETTINGS_VALUE_INVALID: '{key}' in {path}: {ex.Message}; keeping the default");
                    }
                }
                values[key] = serialize;
            }
            return () => ScheduleSave(saveDelayMs);
        }

        /// <summary>
        /// Ensures a nested JSON object exists under <paramref name="key"/> in the loaded settings and applies
        /// <paramref name="migrate"/> to it in place without touching unrelated keys or scheduling a write.
        /// </summary>
        public void MigrateObject(string key, Action<JObject> migrate)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            ArgumentNullException.ThrowIfNull(migrate);
            lock (sync)
            {
                try
                {
                    JObject target;
                    if (saved.TryGetValue(key, StringComparison.Ordinal, out var existing))
                    {
                        if (existing is JObject obj)
                        {
                            target = obj;
                        }
                        else
                        {
                            report($"[WARN] ERR_SETTINGS_MIGRATION_FAILED: '{key}' in {path}: expected JSON object; keeping the default");
                            target = new JObject();
                            saved[key] = target;
                        }
                    }
                    else
                    {
                        target = new JObject();
                        saved[key] = target;
                    }
                    migrate(target);
                }
                catch (Exception ex) when (ex is JsonException or ArgumentException or FormatException or InvalidCastException or OverflowException)
                {
                    report($"[WARN] ERR_SETTINGS_MIGRATION_FAILED: '{key}' in {path}: {ex.Message}; keeping the default");
                }
            }
        }

        /// <summary>
        /// Saves <paramref name="newKey"/> from <paramref name="oldKey"/>'s value when only the old key is saved, for a setting
        /// whose key or unit changed; call it before binding the new key. The old key stays in the file, so an older build
        /// still reads its own value. A value <paramref name="convert"/> cannot read (it throws or returns null) leaves the
        /// new setting at its default.
        /// </summary>
        public void Migrate(string oldKey, string newKey, Func<JToken, JToken?> convert)
        {
            lock (sync)
            {
                if (saved.ContainsKey(newKey) || !saved.TryGetValue(oldKey, StringComparison.Ordinal, out var token)) return;
                try
                {
                    var converted = convert(token);
                    if (converted != null) saved[newKey] = converted;
                }
                catch (Exception ex) when (ex is JsonException or ArgumentException or FormatException or InvalidCastException or OverflowException)
                {
                    report($"[WARN] ERR_SETTINGS_MIGRATION_FAILED: '{oldKey}' -> '{newKey}' in {path}: {ex.Message}; keeping the default");
                }
            }
        }

        /// <summary>
        /// Replaces the saved value under <paramref name="key"/>, for a setting whose values changed; call it before binding
        /// the key. A value <paramref name="convert"/> returns null for is left as it is.
        /// </summary>
        public void Rewrite(string key, Func<JToken, JToken?> convert)
        {
            lock (sync)
            {
                if (saved.TryGetValue(key, StringComparison.Ordinal, out var token) && convert(token) is { } replacement) saved[key] = replacement;
            }
        }

        /// <summary>
        /// Runs <paramref name="step"/> for settings saved before version <paramref name="version"/> and numbers them with it,
        /// so that the step runs once: for a change that cannot be told from the values themselves. Call it before binding
        /// any setting, in the order of the versions. Settings without a number are older than every version. A newer file,
        /// or one whose number cannot be read, is left as it is. The number reaches the file with the next save.
        /// </summary>
        public void UpgradeTo(int version, Action step)
        {
            ArgumentNullException.ThrowIfNull(step);
            lock (sync)
            {
                long current = 0;
                if (saved.TryGetValue(VersionKey, StringComparison.Ordinal, out var token))
                {
                    if (token is not JValue { Value: long number }) return;
                    current = number;
                }
                if (current >= version) return;
                step();
                saved[VersionKey] = version;
            }
        }

        /// <summary>Writes the settings now if a change is waiting (called on exit).</summary>
        public void Flush()
        {
            lock (writing)
            {
                bool pending;
                lock (sync) pending = savePending;
                if (pending) Save();
            }
        }

        private void ScheduleSave(int delayMs)
        {
            if (!writable) return;
            lock (sync) savePending = true;
            saveTimer.Change(delayMs, Timeout.Infinite);
        }

        private void Save()
        {
            lock (writing)
            {
                Interlocked.Increment(ref saveCount);
                string json;
                lock (sync)
                {
                    savePending = false;
                    var output = (JObject)saved.DeepClone();
                    foreach (var (key, read) in values) output[key] = read();
                    json = output.ToString(Formatting.Indented);
                }
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                    string temporary = path + ".tmp";
                    File.WriteAllText(temporary, json);
                    FileReplacement.Move(temporary, path, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The change stays pending, so the next one or leaving the game writes it.
                    lock (sync) savePending = true;
                    report($"[WARN] ERR_SETTINGS_SAVE_FAILED: {path}: {ex.Message}");
                }
            }
        }

        private JObject Load()
        {
            if (!File.Exists(path)) return new JObject();
            try
            {
                return JObject.Parse(File.ReadAllText(path));
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                // The unreadable file is kept beside the new one, so hand-edited settings are not lost silently.
                report($"[WARN] ERR_SETTINGS_UNREADABLE: {path}: {ex.Message}; starting from defaults (the file is kept as {FileName}.bad)");
                try
                {
                    File.Copy(path, path + ".bad", overwrite: true);
                }
                catch (Exception copyError) when (copyError is IOException or UnauthorizedAccessException)
                {
                    report($"[WARN] ERR_SETTINGS_BACKUP_FAILED: {copyError.Message}");
                }
                return new JObject();
            }
        }

        public void Dispose()
        {
            Flush();
            saveTimer.Dispose();
        }
    }
}
