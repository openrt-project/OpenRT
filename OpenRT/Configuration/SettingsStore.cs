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
    /// <para>
    /// A file that is there and cannot be read is not written over: the settings then keep their defaults and nothing is
    /// saved until the next start (<see cref="StartedUnread"/>). The temporary file of a save that could not be finished
    /// stays, and the next start finishes it.
    /// </para>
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

        /// <summary>A save that failed is tried again after this long, then after twice as long each time, up to a minute.</summary>
        public const int SaveAgainDelayMs = 5000;

        private const int LongestSaveAgainDelayMs = 60_000;

        private static readonly JsonSerializer Serializer = JsonSerializer.Create(new JsonSerializerSettings
        {
            Converters = { new StringEnumConverter() }
        });

        private readonly string path;
        // One fixed name, so that the next start finds what an unfinished save left. Not ".tmp": 0.1.0-alpha.1 can leave its
        // defaults under that name, and they must not count as the player's newest settings.
        private readonly string temporary;
        private readonly Action<string> report;
        private readonly object sync = new();
        // Held for a whole write and taken before sync, so writes never overlap and a flush waits for the one in progress.
        private readonly object writing = new();
        private readonly JObject saved;
        private readonly Dictionary<string, Func<JToken>> values = new(StringComparer.Ordinal);
        private readonly Timer saveTimer;
        private readonly FilePatience patience;
        private readonly int saveAgainDelayMs;
        private readonly bool writable;
        private bool savePending;
        private bool closed;
        // What the temporary file holds while it waits for the rename; null when this store has left none.
        private string? waiting;
        private int saveCount;
        private int failedSaves;
        private int lostSaves;

        public string FilePath => path;

        /// <summary>How many times the file has been written (or attempted) since the store was made.</summary>
        public int SaveCount => Volatile.Read(ref saveCount);

        /// <summary>
        /// Whether the file was there and could not be read, or was damaged and could not be copied. The settings keep their
        /// defaults, and this store writes nothing.
        /// </summary>
        public bool StartedUnread { get; }

        /// <summary>
        /// Raised when changes are at risk: two saves in a row could not even write the temporary file, which the next start
        /// would take. Raised again only after that has worked. On the thread that saves, never while closing.
        /// </summary>
        public event Action? ChangesAtRisk;

        /// <param name="writable">False reads the saved settings but never writes a file (visual snapshot runs change settings on purpose).</param>
        /// <param name="patience">How long a held file is waited for at the start, and as long again while closing.</param>
        /// <param name="saveAgainDelayMs">See <see cref="SaveAgainDelayMs"/>; tests give a shorter one.</param>
        public SettingsStore(string dataRoot, Action<string>? report = null, bool writable = true, FilePatience? patience = null,
            int saveAgainDelayMs = SaveAgainDelayMs)
        {
            path = Path.Combine(dataRoot, FileName);
            temporary = path + ".new";
            this.writable = writable;
            this.report = report ?? Console.WriteLine;
            this.patience = patience ?? new FilePatience();
            this.saveAgainDelayMs = saveAgainDelayMs;
            saveTimer = new Timer(_ => Save(), null, Timeout.Infinite, Timeout.Infinite);
            try
            {
                saved = Load();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                this.report($"[WARN] ERR_SETTINGS_HELD: {path}: {ex.Message}; the file is left as it is, and nothing is saved in this run");
                saved = new JObject();
                StartedUnread = true;
                this.writable = false;
            }
            // Only now, because the timer's save reads all of the above.
            if (savePending) saveTimer.Change(saveAgainDelayMs, Timeout.Infinite);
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
        public void Flush() => Save();

        private void ScheduleSave(int delayMs)
        {
            if (!writable) return;
            lock (sync)
            {
                // The game still changes settings while it closes, after they were saved for the last time.
                if (closed) return;
                savePending = true;
                saveTimer.Change(delayMs, Timeout.Infinite);
            }
        }

        // Writes the file if a change is waiting. False when that failed; the change then waits on.
        private bool Save(bool closing = false)
        {
            lock (writing)
            {
                string json;
                lock (sync)
                {
                    if (!savePending || closed) return true;
                    savePending = false;
                    saveTimer.Change(Timeout.Infinite, Timeout.Infinite);
                    var output = (JObject)saved.DeepClone();
                    foreach (var (key, read) in values) output[key] = read();
                    json = output.ToString(Formatting.Indented);
                }
                Interlocked.Increment(ref saveCount);
                bool kept = waiting == json && File.Exists(temporary);
                try
                {
                    if (!kept)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                        // Not over the temporary file itself, which may hold the only whole copy of earlier changes.
                        File.WriteAllText(temporary + ".part", json);
                        Replace(temporary + ".part", temporary, closing);
                        waiting = json;
                        kept = true;
                    }
                    Replace(temporary, path, closing);
                    waiting = null;
                    failedSaves = lostSaves = 0;
                    return true;
                }
                // Keep "||": an "or" pattern here can leave the lock held (docs/testing.md).
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    if (!kept) TryDelete(temporary + ".part");
                    report($"[WARN] ERR_SETTINGS_SAVE_FAILED: {path}: {ex.Message}");
                    long delayMs = Math.Min((long)saveAgainDelayMs << Math.Min(failedSaves++, 10), LongestSaveAgainDelayMs);
                    lock (sync)
                    {
                        // A change made meanwhile has set the timer already, to a sooner time. A first delay above the
                        // limit, as a test gives, stays as it is.
                        if (!savePending) ScheduleSave((int)Math.Max(delayMs, saveAgainDelayMs));
                    }
                    if (kept) lostSaves = 0;
                    // Not at the first failure, because another program can hold the file for a moment.
                    else if (!closing && ++lostSaves == 2) ChangesAtRisk?.Invoke();
                    return false;
                }
            }
        }

        // Closing repeats the whole save instead of the rename, within a time of its own.
        private static void Replace(string source, string target, bool closing)
        {
            if (closing) File.Move(source, target, overwrite: true);
            else FileReplacement.Move(source, target, overwrite: true);
        }

        private static void TryDelete(string file)
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // What is left takes room, but is never read.
            }
        }

        // Throws when a file is there that must not be written over.
        private JObject Load()
        {
            if (Unfinished() is { } unfinished) return unfinished;
            string? text = patience.ReadText(path);
            if (text == null) return new JObject();
            try
            {
                return JObject.Parse(text);
            }
            catch (JsonException ex)
            {
                report($"[WARN] ERR_SETTINGS_UNREADABLE: {path}: {ex.Message}; starting from defaults");
                if (writable) KeepDamaged();
                return new JObject();
            }
        }

        // The settings of a save that was not finished, and finishes it. Null when there are none that count: half a file, or
        // one older than the settings.
        private JObject? Unfinished()
        {
            string? text = patience.ReadText(temporary);
            if (text == null) return null;
            JObject? newest = null;
            // The same time counts as newer: a disk may keep times only to two seconds.
            if (File.GetLastWriteTimeUtc(temporary) >= File.GetLastWriteTimeUtc(path))
            {
                try
                {
                    newest = JObject.Parse(text);
                    report($"[INFO] {temporary} holds a save that was not finished; it is newer than {FileName} and is used");
                }
                catch (JsonException ex)
                {
                    report($"[WARN] ERR_SETTINGS_SAVE_INCOMPLETE: {temporary}: {ex.Message}; the file is not used");
                }
            }
            else report($"[INFO] {temporary} is older than {FileName} and is not used");
            if (!writable) return newest;
            try
            {
                if (newest == null) File.Delete(temporary);
                else FileReplacement.Move(temporary, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                report($"[WARN] ERR_SETTINGS_SAVE_FAILED: {temporary}: {ex.Message}");
                // These settings are the newest all the same, so this run uses them and saves them later.
                savePending = newest != null;
            }
            return newest;
        }

        // Copied beside its place first, so that a full disk leaves no half copy over an earlier one.
        private void KeepDamaged()
        {
            string copy = path + ".bad", part = copy + ".tmp";
            try
            {
                File.Copy(path, part, overwrite: true);
                FileReplacement.Move(part, copy, overwrite: true);
            }
            catch
            {
                TryDelete(part);
                throw;
            }
            report($"[INFO] the damaged file is kept as {copy}");
        }

        /// <summary>
        /// Saves a change that is waiting, for a short time again and again when that fails, once a save under way has ended.
        /// Nothing is written afterwards.
        /// </summary>
        public void Dispose()
        {
            lock (writing)
            {
                var closing = patience.Renewed();
                while (!Save(closing: true) && closing.Wait()) { }
                lock (sync) closed = true;
                saveTimer.Dispose();
            }
        }
    }
}
