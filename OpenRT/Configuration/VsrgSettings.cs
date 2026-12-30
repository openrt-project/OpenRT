using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenRT.Beatmaps;
using OpenRT.Framework.Bindables;
using OpenRT.Input;
using OpenRT.Storage;
using Veldrid;

namespace OpenRT.Configuration
{
    /// <summary>Serialized primary and optional alternate key names for one VSRG lane.</summary>
    public sealed class VsrgLaneBindingDto
    {
        [JsonProperty("primary")]
        public string? Primary { get; set; }

        [JsonProperty("alternate", NullValueHandling = NullValueHandling.Ignore)]
        public string? Alternate { get; set; }

        public VsrgLaneBindingDto Clone() => new() { Primary = Primary, Alternate = Alternate };
    }

    /// <summary>Default VSRG settings shared across all keymodes unless overridden by a keymode profile.</summary>
    public sealed class VsrgModeDefaults
    {
        [JsonProperty("scrollSpeedPxPerSec")]
        public double ScrollSpeedPxPerSec { get; set; } = VsrgSettings.DefaultScrollSpeedPxPerSec;

        [JsonProperty("upscroll")]
        public bool Upscroll { get; set; } = VsrgSettings.DefaultUpscroll;

        [JsonProperty("scratchSide")]
        public ScratchSide ScratchSide { get; set; } = VsrgSettings.DefaultScratchSide;

        [JsonProperty("receptorPosition")]
        public double ReceptorPosition { get; set; } = VsrgSettings.DefaultReceptorPosition;

        [JsonProperty("splitPlayfield")]
        public bool SplitPlayfield { get; set; } = VsrgSettings.DefaultSplitPlayfield;

        [JsonProperty("activeSkin")]
        public string ActiveSkin { get; set; } = VsrgSettings.DefaultActiveSkin;

        [JsonProperty("activeRulesetId")]
        public string ActiveRulesetId { get; set; } = VsrgSettings.DefaultActiveRulesetId;
    }

    /// <summary>Optional per-keymode overrides and lane keybindings stored under <c>modes.vsrg.profiles[label]</c>.</summary>
    public sealed class VsrgKeymodeProfile
    {
        [JsonProperty("scrollSpeedPxPerSec", NullValueHandling = NullValueHandling.Ignore)]
        public double? ScrollSpeedPxPerSec { get; set; }

        [JsonProperty("upscroll", NullValueHandling = NullValueHandling.Ignore)]
        public bool? Upscroll { get; set; }

        [JsonProperty("scratchSide", NullValueHandling = NullValueHandling.Ignore)]
        public ScratchSide? ScratchSide { get; set; }

        [JsonProperty("receptorPosition", NullValueHandling = NullValueHandling.Ignore)]
        public double? ReceptorPosition { get; set; }

        [JsonProperty("splitPlayfield", NullValueHandling = NullValueHandling.Ignore)]
        public bool? SplitPlayfield { get; set; }

        [JsonProperty("activeSkin", NullValueHandling = NullValueHandling.Ignore)]
        public string? ActiveSkin { get; set; }

        [JsonProperty("activeRulesetId", NullValueHandling = NullValueHandling.Ignore)]
        public string? ActiveRulesetId { get; set; }

        [JsonProperty("keybinds", NullValueHandling = NullValueHandling.Ignore)]
        public List<VsrgLaneBindingDto>? Keybinds { get; set; }

        [JsonIgnore]
        public bool HasOverrides =>
            ScrollSpeedPxPerSec.HasValue
            || Upscroll.HasValue
            || ScratchSide.HasValue
            || ReceptorPosition.HasValue
            || SplitPlayfield.HasValue
            || !string.IsNullOrWhiteSpace(ActiveSkin)
            || !string.IsNullOrWhiteSpace(ActiveRulesetId);

        [JsonIgnore]
        public bool IsEmpty => !HasOverrides && Keybinds == null;

        public VsrgKeymodeProfile Clone() => new()
        {
            ScrollSpeedPxPerSec = ScrollSpeedPxPerSec,
            Upscroll = Upscroll,
            ScratchSide = ScratchSide,
            ReceptorPosition = ReceptorPosition,
            SplitPlayfield = SplitPlayfield,
            ActiveSkin = ActiveSkin,
            ActiveRulesetId = ActiveRulesetId,
            Keybinds = Keybinds?.Select(k => k.Clone()).ToList()
        };
    }

    /// <summary>Effective VSRG settings for a specific keymode after merging its profile over defaults.</summary>
    public sealed record ResolvedVsrgSettings(
        KeymodeKey Keymode,
        double ScrollSpeedPxPerSec,
        bool Upscroll,
        ScratchSide ScratchSide,
        double ReceptorPosition,
        string ActiveSkin,
        string ActiveRulesetId)
    {
        /// <summary>The player's own hit line position, or null to leave it to the lane skin (<see cref="VsrgHitLine"/>).</summary>
        public double? PlayerReceptorPosition { get; init; }

        /// <summary>Whether a chart made for two halves is drawn with a gap between them, or as one block.</summary>
        public bool SplitPlayfield { get; init; } = VsrgSettings.DefaultSplitPlayfield;
    }

    /// <summary>
    /// Hybrid VSRG settings cascade persisted under top-level <c>"modes"</c> in <c>settings.json</c>:
    /// shared defaults (<c>modes.vsrg.defaults</c>), optional per-keymode overrides and lane keybinds
    /// (<c>modes.vsrg.profiles[label]</c>), and Typing's active ruleset id (<c>modes.typing.activeRulesetId</c>).
    /// Legacy flat Typing keys remain untouched.
    /// </summary>
    public sealed class VsrgSettings
    {
        public const string ModesKey = "modes";

        public const double DefaultScrollSpeedPxPerSec = 900.0;
        public const double MinScrollSpeedPxPerSec = 200.0;
        public const double MaxScrollSpeedPxPerSec = 3000.0;
        public const double ScrollSpeedStep = 25.0;

        public const bool DefaultUpscroll = false;
        public const ScratchSide DefaultScratchSide = Input.ScratchSide.Left;

        public const double DefaultReceptorPosition = 0.85;
        public const double MinReceptorPosition = 0.05;
        public const double MaxReceptorPosition = 0.95;
        public const double ReceptorPositionStep = 0.01;

        public const bool DefaultSplitPlayfield = true;

        public const string DefaultActiveSkin = "OpenRT VSRG";
        public const string DefaultActiveRulesetId = RulesetLibrary.IdVsrgRhythmJudge;
        public const string DefaultTypingActiveRulesetId = RulesetLibrary.IdTypingRhythmJudge;

        /// <summary>Common VSRG keymodes offered in settings dropdowns when not overridden by the active chart.</summary>
        public static IReadOnlyList<KeymodeKey> StandardKeymodes { get; } = new[]
        {
            KeymodeKey.Vsrg(4),
            KeymodeKey.Vsrg(5),
            KeymodeKey.Vsrg(6),
            KeymodeKey.Vsrg(7),
            KeymodeKey.Vsrg(8, 1UL),
            KeymodeKey.Vsrg(9),
            KeymodeKey.Vsrg(10)
        };

        private readonly object sync = new();
        private readonly Action<string> report;
        private readonly Dictionary<string, VsrgKeymodeProfile> profiles = new(StringComparer.Ordinal);
        private readonly HashSet<string> reportedFallbackKeymodes = new(StringComparer.Ordinal);
        private JObject? preservedModes;
        private LaneLayouts layouts = LaneLayouts.Default;
        private Action? notifyStore;
        private bool loading;

        public BindableDouble ScrollSpeed { get; } =
            new(DefaultScrollSpeedPxPerSec, MinScrollSpeedPxPerSec, MaxScrollSpeedPxPerSec, ScrollSpeedStep);

        public BindableBool Upscroll { get; } = new(DefaultUpscroll);

        public Bindable<ScratchSide> ScratchSide { get; } = new(DefaultScratchSide);

        public BindableDouble ReceptorPosition { get; } =
            new(DefaultReceptorPosition, MinReceptorPosition, MaxReceptorPosition, ReceptorPositionStep);

        /// <summary>Whether a chart made for two halves is drawn with a gap between them.</summary>
        public BindableBool SplitPlayfield { get; } = new(DefaultSplitPlayfield);

        public Bindable<string> ActiveSkin { get; } = new(DefaultActiveSkin);

        public Bindable<string> ActiveRulesetId { get; } = new(DefaultActiveRulesetId);

        public Bindable<string> TypingActiveRulesetId { get; } = new(DefaultTypingActiveRulesetId);

        /// <summary>
        /// Whether the player's rating and profile count each layout on its own; off, they count all layouts with a number
        /// of lanes together. A play keeps its layout either way.
        /// </summary>
        public BindableBool SplitRatings { get; } = new();

        public event Action? Changed;

        /// <summary>
        /// The layout chosen for each number of lanes and what each lists besides its own charts; a new object after every
        /// change.
        /// </summary>
        public LaneLayouts Layouts
        {
            get { lock (sync) return layouts; }
        }

        /// <summary>Chooses <paramref name="layout"/> for its number of lanes.</summary>
        public void ChooseLayout(KeymodeKey layout)
        {
            ValidateVsrgKeymode(layout);
            ChangeLayouts(chosen => chosen.With(layout));
        }

        /// <summary>
        /// Chooses <paramref name="layout"/> where nothing is chosen for its number of lanes, so that songs which arrive
        /// later do not move that tab to another layout.
        /// </summary>
        public void KeepLayout(KeymodeKey layout)
        {
            ValidateVsrgKeymode(layout);
            ChangeLayouts(chosen => chosen.Keeping(layout));
        }

        /// <summary>
        /// Keeps the layout in use for the lanes of <paramref name="own"/> and has it list charts of that kind, as
        /// <see cref="LaneLayouts.Opening"/> says.
        /// </summary>
        public void ShowOpened(KeymodeKey own, IReadOnlyList<KeymodeKey> library)
        {
            ValidateVsrgKeymode(own);
            ChangeLayouts(chosen => chosen.Opening(own, library));
        }

        /// <summary>Has <paramref name="layout"/> list, or no longer list, the charts made for <paramref name="other"/>.</summary>
        public void SetShown(KeymodeKey layout, KeymodeKey other, bool listed)
        {
            ValidateVsrgKeymode(layout);
            ValidateVsrgKeymode(other);
            ChangeLayouts(chosen => chosen.WithShown(layout, other, listed));
        }

        /// <summary>Chooses <paramref name="variation"/> as the primary RhythmTyper keymode variation.</summary>
        public void ChooseTypingVariation(TypingVariation variation)
        {
            ValidateTypingVariation(variation);
            ChangeLayouts(chosen => chosen.WithTyping(variation));
        }

        /// <summary>Has RhythmTyper variation <paramref name="primary"/> list, or no longer list, charts of <paramref name="other"/>.</summary>
        public void SetTypingShown(TypingVariation primary, TypingVariation other, bool listed)
        {
            ValidateTypingVariation(primary);
            ValidateTypingVariation(other);
            ChangeLayouts(chosen => chosen.WithTypingShown(primary, other, listed));
        }

        /// <summary>Keeps the active RhythmTyper variation and adds <paramref name="variation"/> to what it lists when needed.</summary>
        public void ShowOpenedTyping(TypingVariation variation)
        {
            ValidateTypingVariation(variation);
            ChangeLayouts(chosen => chosen.OpeningTyping(variation));
        }

        private static void ValidateTypingVariation(TypingVariation variation)
        {
            if (!TypingVariations.IsDefined(variation))
                throw new ArgumentOutOfRangeException(nameof(variation), variation, "ERR_TYPING_VARIATION_INVALID: unknown RhythmTyper variation.");
        }

        private void ChangeLayouts(Func<LaneLayouts, LaneLayouts> change)
        {
            lock (sync)
            {
                var next = change(layouts);
                if (ReferenceEquals(next, layouts)) return;
                layouts = next;
            }
            NotifyChanged();
        }

        public VsrgSettings(Action<string>? report = null)
        {
            this.report = report ?? Console.WriteLine;
            ScrollSpeed.ValueChanged += _ => NotifyChanged();
            Upscroll.ValueChanged += _ => NotifyChanged();
            ScratchSide.ValueChanged += _ => NotifyChanged();
            ReceptorPosition.ValueChanged += _ => NotifyChanged();
            SplitPlayfield.ValueChanged += _ => NotifyChanged();
            ActiveSkin.ValueChanged += _ => NotifyChanged();
            ActiveRulesetId.ValueChanged += _ => NotifyChanged();
            TypingActiveRulesetId.ValueChanged += _ => NotifyChanged();
            SplitRatings.ValueChanged += _ => NotifyChanged();
        }

        /// <summary>Binds this cascade to <paramref name="store"/> under top-level <c>"modes"</c>.</summary>
        public void BindTo(SettingsStore store)
        {
            ArgumentNullException.ThrowIfNull(store);
            Action notify = store.BindStructured(ModesKey, LoadFromToken, SerializeToToken);
            lock (sync) notifyStore = notify;
        }

        // Difficulty and judging belong to the chart, so every layout with a number of lanes goes by one ruleset; it is kept
        // with the profile of the usual layout.
        private static KeymodeKey RulesLayout(KeymodeKey keymode) => LaneLayouts.UsualLayout(keymode.KeyCount);

        private string? RulesetOverrideLocked(KeymodeKey keymode) =>
            profiles.TryGetValue(RulesLayout(keymode).Label, out var profile) && !string.IsNullOrWhiteSpace(profile.ActiveRulesetId)
                ? profile.ActiveRulesetId!.Trim()
                : null;

        /// <summary>
        /// Resolves effective VSRG settings for <paramref name="keymode"/> by merging its profile overrides over the VSRG
        /// defaults. The ruleset is that of the layout's number of lanes, the same in each of them.
        /// </summary>
        public ResolvedVsrgSettings Resolve(KeymodeKey keymode)
        {
            ValidateVsrgKeymode(keymode);
            lock (sync)
            {
                profiles.TryGetValue(keymode.Label, out var profile);
                double scroll = ClampScrollSpeed(profile?.ScrollSpeedPxPerSec ?? ScrollSpeed.Value);
                bool upscroll = profile?.Upscroll ?? Upscroll.Value;
                ScratchSide scratchSide = profile?.ScratchSide is { } pSide && Enum.IsDefined(pSide)
                    ? pSide
                    : (Enum.IsDefined(ScratchSide.Value) ? ScratchSide.Value : DefaultScratchSide);
                double receptor = ClampReceptorPosition(profile?.ReceptorPosition ?? ReceptorPosition.Value);
                string skin = !string.IsNullOrWhiteSpace(profile?.ActiveSkin)
                    ? profile.ActiveSkin!.Trim()
                    : (!string.IsNullOrWhiteSpace(ActiveSkin.Value) ? ActiveSkin.Value.Trim() : DefaultActiveSkin);
                string rulesetId = RulesetOverrideLocked(keymode)
                    ?? (!string.IsNullOrWhiteSpace(ActiveRulesetId.Value) ? ActiveRulesetId.Value.Trim() : DefaultActiveRulesetId);

                return new ResolvedVsrgSettings(keymode, scroll, upscroll, scratchSide, receptor, skin, rulesetId)
                {
                    PlayerReceptorPosition = VsrgHitLine.PlayersPosition(profile?.ReceptorPosition, ReceptorPosition.Value),
                    SplitPlayfield = profile?.SplitPlayfield ?? SplitPlayfield.Value
                };
            }
        }

        /// <summary>
        /// Returns a validated <see cref="VsrgKeybindMap"/> for <paramref name="keymode"/>. Falls back to
        /// <see cref="VsrgKeybindMap.CreateDefault(KeymodeKey, ScratchSide)"/> when absent or corrupt (logging
        /// <c>ERR_VSRG_KEYBIND_FALLBACK</c> on corrupt stored data).
        /// </summary>
        public VsrgKeybindMap GetKeybindMap(KeymodeKey keymode)
        {
            ValidateVsrgKeymode(keymode);
            ScratchSide scratchSide = Resolve(keymode).ScratchSide;
            List<VsrgLaneBindingDto>? stored;
            lock (sync)
            {
                stored = profiles.TryGetValue(keymode.Label, out var profile) && profile.Keybinds != null
                    ? profile.Keybinds.Select(k => k.Clone()).ToList()
                    : null;
            }

            if (stored == null)
                return VsrgKeybindMap.CreateDefault(keymode, scratchSide);

            if (TryBuildKeybindMap(keymode, stored, scratchSide, out var map, out string? reason))
            {
                lock (sync) reportedFallbackKeymodes.Remove(keymode.Label);
                return map!;
            }

            bool shouldReport;
            lock (sync) shouldReport = reportedFallbackKeymodes.Add(keymode.Label);
            if (shouldReport)
                report($"[WARN] ERR_VSRG_KEYBIND_FALLBACK: keybinds for {keymode.Label} invalid ({reason}); using defaults");
            return VsrgKeybindMap.CreateDefault(keymode, scratchSide);
        }

        /// <summary>
        /// Returns a copy of the overrides that hold for <paramref name="keymode"/>, its ruleset that of its number of
        /// lanes, or null if none is stored.
        /// </summary>
        public VsrgKeymodeProfile? GetProfile(KeymodeKey keymode)
        {
            ValidateVsrgKeymode(keymode);
            lock (sync)
            {
                var copy = GetProfile(keymode.Label);
                string? rulesetId = RulesetOverrideLocked(keymode);
                if (copy == null && rulesetId == null) return null;
                copy ??= new VsrgKeymodeProfile();
                copy.ActiveRulesetId = rulesetId;
                return copy;
            }
        }

        /// <summary>Returns a copy of the profile for <paramref name="keymodeLabel"/>, or null if none is stored.</summary>
        public VsrgKeymodeProfile? GetProfile(string keymodeLabel)
        {
            if (string.IsNullOrWhiteSpace(keymodeLabel)) return null;
            lock (sync) return profiles.TryGetValue(keymodeLabel, out var p) ? p.Clone() : null;
        }

        public bool HasOverrides(KeymodeKey keymode) => GetProfile(keymode)?.HasOverrides == true;

        public IReadOnlyList<string> ProfileKeys
        {
            get
            {
                lock (sync) return profiles.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            }
        }

        public void SetProfileScrollSpeed(KeymodeKey keymode, double? scrollSpeedPxPerSec)
        {
            double? normalized = scrollSpeedPxPerSec is double v ? ClampScrollSpeed(v) : null;
            MutateProfile(keymode, p => p.ScrollSpeedPxPerSec = normalized);
        }

        public void SetProfileUpscroll(KeymodeKey keymode, bool? upscroll) =>
            MutateProfile(keymode, p => p.Upscroll = upscroll);

        public void SetProfileScratchSide(KeymodeKey keymode, ScratchSide? scratchSide)
        {
            ScratchSide? normalized = scratchSide is { } s && Enum.IsDefined(s) ? s : null;
            MutateProfile(keymode, p => p.ScratchSide = normalized);
        }

        public void SetProfileReceptorPosition(KeymodeKey keymode, double? receptorPosition)
        {
            double? normalized = receptorPosition is double v ? ClampReceptorPosition(v) : null;
            MutateProfile(keymode, p => p.ReceptorPosition = normalized);
        }

        public void SetProfileSplitPlayfield(KeymodeKey keymode, bool? split) =>
            MutateProfile(keymode, p => p.SplitPlayfield = split);

        public void SetProfileActiveSkin(KeymodeKey keymode, string? skinName)
        {
            string? normalized = string.IsNullOrWhiteSpace(skinName) ? null : skinName.Trim();
            MutateProfile(keymode, p => p.ActiveSkin = normalized);
        }

        public void SetProfileActiveRulesetId(KeymodeKey keymode, string? rulesetId)
        {
            ValidateVsrgKeymode(keymode);
            string? normalized = string.IsNullOrWhiteSpace(rulesetId) ? null : rulesetId.Trim();
            MutateProfile(RulesLayout(keymode), p => p.ActiveRulesetId = normalized);
        }

        /// <summary>
        /// Clears any reference to <paramref name="rulesetId"/> across shared VSRG/Typing defaults and every
        /// per-keymode override profile, returning true if any stored reference was updated.
        /// </summary>
        public bool ClearRulesetReferences(string rulesetId)
        {
            if (string.IsNullOrWhiteSpace(rulesetId)) return false;
            string target = rulesetId.Trim();
            bool defaultChanged = false;
            bool profileChanged = false;

            if (string.Equals(ActiveRulesetId.Value, target, StringComparison.OrdinalIgnoreCase))
            {
                ActiveRulesetId.Value = DefaultActiveRulesetId;
                defaultChanged = true;
            }
            if (string.Equals(TypingActiveRulesetId.Value, target, StringComparison.OrdinalIgnoreCase))
            {
                TypingActiveRulesetId.Value = DefaultTypingActiveRulesetId;
                defaultChanged = true;
            }

            lock (sync)
            {
                List<string>? emptyKeys = null;
                foreach (var (label, profile) in profiles)
                {
                    if (!string.Equals(profile.ActiveRulesetId, target, StringComparison.OrdinalIgnoreCase)) continue;
                    profile.ActiveRulesetId = null;
                    profileChanged = true;
                    if (profile.IsEmpty)
                        (emptyKeys ??= new List<string>()).Add(label);
                }
                if (emptyKeys != null)
                {
                    for (int i = 0; i < emptyKeys.Count; i++)
                        profiles.Remove(emptyKeys[i]);
                }
            }

            if (profileChanged) NotifyChanged();
            return defaultChanged || profileChanged;
        }

        /// <summary>Clears all nullable overrides for <paramref name="keymode"/> while keeping custom lane keybinds.</summary>
        public void ResetProfileOverrides(KeymodeKey keymode)
        {
            MutateProfile(keymode, p =>
            {
                p.ScrollSpeedPxPerSec = null;
                p.Upscroll = null;
                p.ScratchSide = null;
                p.ReceptorPosition = null;
                p.SplitPlayfield = null;
                p.ActiveSkin = null;
            });
            MutateProfile(RulesLayout(keymode), p => p.ActiveRulesetId = null);
        }

        /// <summary>Persists validated <paramref name="map"/> for <paramref name="keymode"/>.</summary>
        public void SetKeybindMap(KeymodeKey keymode, VsrgKeybindMap map)
        {
            ValidateVsrgKeymode(keymode);
            ArgumentNullException.ThrowIfNull(map);
            if (map.Keymode != keymode)
                throw new ArgumentException($"ERR_VSRG_KEYBIND_KEYMODE: map keymode {map.Keymode.Label} does not match {keymode.Label}.", nameof(map));

            var list = new List<VsrgLaneBindingDto>(map.KeyCount);
            for (int col = 0; col < map.KeyCount; col++)
            {
                VsrgLaneBinding binding = map.GetBinding(col);
                list.Add(new VsrgLaneBindingDto
                {
                    Primary = binding.PrimaryKey.ToString(),
                    Alternate = binding.AlternateKey?.ToString()
                });
            }
            MutateProfile(keymode, p =>
            {
                p.Keybinds = list;
                reportedFallbackKeymodes.Remove(keymode.Label);
            });
        }

        public bool TrySetLanePrimary(KeymodeKey keymode, int column, Key key, out string? error)
        {
            VsrgKeybindMap map = GetKeybindMap(keymode);
            if (!map.TrySetPrimary(column, key, out error))
                return false;
            SetKeybindMap(keymode, map);
            return true;
        }

        public bool TrySetLaneAlternate(KeymodeKey keymode, int column, Key? key, out string? error)
        {
            VsrgKeybindMap map = GetKeybindMap(keymode);
            if (!map.TrySetAlternate(column, key, out error))
                return false;
            SetKeybindMap(keymode, map);
            return true;
        }

        /// <summary>Clears custom lane keybinds for <paramref name="keymode"/> so defaults are used.</summary>
        public void ResetKeybinds(KeymodeKey keymode) => MutateProfile(keymode, p =>
        {
            p.Keybinds = null;
            reportedFallbackKeymodes.Remove(keymode.Label);
        });

        /// <summary>
        /// Undoes <see cref="ResetProfileOverrides"/> with the profile <paramref name="before"/> it. An override set since stays.
        /// </summary>
        public void RestoreProfileOverrides(KeymodeKey keymode, VsrgKeymodeProfile before)
        {
            MutateProfile(keymode, p =>
            {
                p.ScrollSpeedPxPerSec ??= before.ScrollSpeedPxPerSec;
                p.Upscroll ??= before.Upscroll;
                p.ScratchSide ??= before.ScratchSide;
                p.ReceptorPosition ??= before.ReceptorPosition;
                p.SplitPlayfield ??= before.SplitPlayfield;
                p.ActiveSkin ??= before.ActiveSkin;
            });
            MutateProfile(RulesLayout(keymode), p => p.ActiveRulesetId ??= before.ActiveRulesetId);
        }

        /// <summary>Undoes <see cref="ResetKeybinds"/> with the profile <paramref name="before"/> it. Keys set since stay.</summary>
        public void RestoreKeybinds(KeymodeKey keymode, VsrgKeymodeProfile before) =>
            MutateProfile(keymode, p => p.Keybinds ??= before.Clone().Keybinds);

        private void MutateProfile(KeymodeKey keymode, Action<VsrgKeymodeProfile> edit)
        {
            ValidateVsrgKeymode(keymode);
            lock (sync)
            {
                if (!profiles.TryGetValue(keymode.Label, out var profile))
                {
                    profile = new VsrgKeymodeProfile();
                    profiles[keymode.Label] = profile;
                }
                edit(profile);
                if (profile.IsEmpty)
                    profiles.Remove(keymode.Label);
            }
            NotifyChanged();
        }

        private void NotifyChanged()
        {
            Action? store;
            lock (sync)
            {
                if (loading) return;
                store = notifyStore;
            }
            store?.Invoke();
            Changed?.Invoke();
        }

        private void LoadFromToken(JToken token)
        {
            if (token is not JObject root)
            {
                report($"[WARN] ERR_SETTINGS_VALUE_INVALID: '{ModesKey}' expected JSON object; keeping defaults");
                return;
            }

            lock (sync)
            {
                loading = true;
                try
                {
                    reportedFallbackKeymodes.Clear();
                    preservedModes = (JObject)root.DeepClone();
                    layouts = LaneLayouts.Default;
                    LoadTyping(root["typing"]);
                    LoadVsrg(root["vsrg"]);
                }
                finally
                {
                    loading = false;
                }
            }
        }

        private void LoadTyping(JToken? token)
        {
            if (token == null || token.Type == JTokenType.Null) return;
            if (token is not JObject obj)
            {
                report("[WARN] ERR_SETTINGS_VALUE_INVALID: 'modes.typing' expected JSON object; keeping default");
                return;
            }
            if (obj.TryGetValue("activeRulesetId", StringComparison.Ordinal, out var idToken) && idToken.Type != JTokenType.Null)
            {
                if (idToken.Type == JTokenType.String && !string.IsNullOrWhiteSpace(idToken.Value<string>()))
                {
                    TypingActiveRulesetId.Value = idToken.Value<string>()!.Trim();
                    ReportUnknownRuleset("modes.typing.activeRulesetId", TypingActiveRulesetId.Value);
                }
                else
                    report("[WARN] ERR_SETTINGS_VALUE_INVALID: 'modes.typing.activeRulesetId' invalid; keeping default");
            }

            if (obj.TryGetValue("keymode", StringComparison.Ordinal, out var keymodeToken) && keymodeToken.Type != JTokenType.Null)
            {
                if (keymodeToken.Type == JTokenType.String && TypingVariations.TryParse(keymodeToken.Value<string>(), out var variation))
                    layouts = layouts.WithTyping(variation);
                else
                    report("[WARN] ERR_SETTINGS_VALUE_INVALID: 'modes.typing.keymode' names no keymode; keeping default");
            }

            if (obj["alsoShow"] is JObject typingAlsoShow)
                LoadTypingLists(typingAlsoShow);
            else if (obj["alsoShow"] != null && obj["alsoShow"]!.Type != JTokenType.Null)
                report("[WARN] ERR_SETTINGS_VALUE_INVALID: 'modes.typing.alsoShow' expected JSON object; keeping defaults");
        }

        private void LoadTypingLists(JObject listsObj)
        {
            foreach (var entry in listsObj.Properties())
            {
                if (entry.Value is not JArray others || !TypingVariations.TryParse(entry.Name, out var primary))
                {
                    report($"[WARN] ERR_SETTINGS_VALUE_INVALID: 'modes.typing.alsoShow.{entry.Name}' is no keymode's list; showing its own charts");
                    continue;
                }

                foreach (var named in others)
                {
                    if (named.Type != JTokenType.String || !TypingVariations.TryParse(named.Value<string>(), out var other)
                        || other == primary)
                    {
                        report($"[WARN] ERR_SETTINGS_VALUE_INVALID: 'modes.typing.alsoShow.{entry.Name}' names a keymode it cannot show; left out");
                        continue;
                    }
                    layouts = layouts.WithTypingShown(primary, other, listed: true);
                }
            }
        }

        private void LoadVsrg(JToken? token)
        {
            if (token == null || token.Type == JTokenType.Null) return;
            if (token is not JObject vsrgObj)
            {
                report("[WARN] ERR_SETTINGS_VALUE_INVALID: 'modes.vsrg' expected JSON object; keeping defaults");
                return;
            }

            if (vsrgObj["defaults"] is JObject defaultsObj)
                LoadDefaults(defaultsObj);
            else if (vsrgObj["defaults"] != null && vsrgObj["defaults"]!.Type != JTokenType.Null)
                report("[WARN] ERR_SETTINGS_VALUE_INVALID: 'modes.vsrg.defaults' expected JSON object; keeping defaults");

            var split = vsrgObj["splitRatings"];
            if (split != null && split.Type != JTokenType.Boolean && split.Type != JTokenType.Null)
                report("[WARN] ERR_SETTINGS_VALUE_INVALID: 'modes.vsrg.splitRatings' expected true or false; keeping default");
            SplitRatings.Value = split is { Type: JTokenType.Boolean } && split.Value<bool>();

            LoadObject(vsrgObj, "layouts", LoadLayouts);
            LoadObject(vsrgObj, "alsoShow", shown => LoadLists(shown, "alsoShow", listed: true));
            LoadObject(vsrgObj, "hide", hidden => LoadLists(hidden, "hide", listed: false));

            profiles.Clear();
            if (vsrgObj["profiles"] is JObject profilesObj)
            {
                foreach (var prop in profilesObj.Properties())
                {
                    if (string.IsNullOrWhiteSpace(prop.Name)) continue;
                    if (prop.Value is not JObject profileObj)
                    {
                        report($"[WARN] ERR_SETTINGS_VALUE_INVALID: 'modes.vsrg.profiles.{prop.Name}' expected JSON object; ignoring");
                        continue;
                    }
                    var loaded = LoadProfile(prop.Name, profileObj);
                    // The ruleset stands with the usual layout of the lanes alone; one elsewhere would be saved and never read.
                    if (KeymodeKey.TryParse(prop.Name, out var named) && RulesLayout(named) != named) loaded.ActiveRulesetId = null;
                    if (!loaded.IsEmpty)
                        profiles[prop.Name] = loaded;
                }
            }
            else if (vsrgObj["profiles"] != null && vsrgObj["profiles"]!.Type != JTokenType.Null)
            {
                report("[WARN] ERR_SETTINGS_VALUE_INVALID: 'modes.vsrg.profiles' expected JSON object; keeping defaults");
            }
        }

        private void LoadObject(JObject vsrgObj, string name, Action<JObject> load)
        {
            if (vsrgObj[name] is JObject found)
                load(found);
            else if (vsrgObj[name] != null && vsrgObj[name]!.Type != JTokenType.Null)
                report($"[WARN] ERR_SETTINGS_VALUE_INVALID: 'modes.vsrg.{name}' expected JSON object; keeping defaults");
        }

        // { "<number of lanes>": "<layout>" }; what does not name a layout with that many lanes is left out.
        private void LoadLayouts(JObject chosenObj)
        {
            foreach (var entry in chosenObj.Properties())
            {
                if (entry.Value.Type != JTokenType.String || !KeymodeKey.TryParse(entry.Value.Value<string>(), out var layout)
                    || entry.Name != layout.KeyCount.ToString(CultureInfo.InvariantCulture))
                {
                    report($"[WARN] ERR_SETTINGS_VALUE_INVALID: 'modes.vsrg.layouts.{entry.Name}' names no layout; keeping its default");
                    continue;
                }
                layouts = layouts.With(layout);
            }
        }

        // { "<layout>": [ "<layout>", ... ] }: the other layouts whose charts it lists, or does not list although it would at
        // first. What does not name two layouts of one lane count, or none that would be listed, is left out.
        private void LoadLists(JObject listsObj, string name, bool listed)
        {
            foreach (var entry in listsObj.Properties())
            {
                if (entry.Value is not JArray others || !KeymodeKey.TryParse(entry.Name, out var layout))
                {
                    report($"[WARN] ERR_SETTINGS_VALUE_INVALID: 'modes.vsrg.{name}.{entry.Name}' is no layout's list; showing its own charts");
                    continue;
                }

                foreach (var named in others)
                {
                    if (named.Type != JTokenType.String || !KeymodeKey.TryParse(named.Value<string>(), out var other)
                        || other == layout || !layout.IsInterchangeableWith(other)
                        || (!listed && !LaneLayouts.ListsAtFirst(layout, other)))
                    {
                        report($"[WARN] ERR_SETTINGS_VALUE_INVALID: 'modes.vsrg.{name}.{entry.Name}' names a layout it cannot {(listed ? "show" : "hide")}; left out");
                        continue;
                    }
                    layouts = layouts.WithShown(layout, other, listed);
                }
            }
        }

        private void LoadDefaults(JObject obj)
        {
            if (TryReadDouble(obj, "scrollSpeedPxPerSec", "modes.vsrg.defaults.scrollSpeedPxPerSec", out double speed))
                ScrollSpeed.Value = ClampScrollSpeed(speed);
            if (TryReadBool(obj, "upscroll", "modes.vsrg.defaults.upscroll", out bool upscroll))
                Upscroll.Value = upscroll;
            if (TryReadScratchSide(obj, "scratchSide", "modes.vsrg.defaults.scratchSide", out ScratchSide side))
                ScratchSide.Value = side;
            if (TryReadDouble(obj, "receptorPosition", "modes.vsrg.defaults.receptorPosition", out double receptor))
                ReceptorPosition.Value = ClampReceptorPosition(receptor);
            if (TryReadBool(obj, "splitPlayfield", "modes.vsrg.defaults.splitPlayfield", out bool split))
                SplitPlayfield.Value = split;
            if (TryReadNonEmptyString(obj, "activeSkin", "modes.vsrg.defaults.activeSkin", out string? skin))
                ActiveSkin.Value = skin!;
            if (TryReadNonEmptyString(obj, "activeRulesetId", "modes.vsrg.defaults.activeRulesetId", out string? ruleset))
            {
                ActiveRulesetId.Value = ruleset!;
                ReportUnknownRuleset("modes.vsrg.defaults.activeRulesetId", ruleset!);
            }
        }

        // An id of a built-in ruleset that this build does not have stays saved, for the build that has it.
        private void ReportUnknownRuleset(string path, string id)
        {
            if (id.StartsWith(RulesetLibrary.BuiltInIdPrefix, StringComparison.OrdinalIgnoreCase) && !RulesetLibrary.HasBuiltIn(id))
                report($"[WARN] ERR_SETTINGS_RULESET_UNKNOWN: '{path}' names '{id}', which this build does not have; the standard rules of the mode apply");
        }

        private VsrgKeymodeProfile LoadProfile(string label, JObject obj)
        {
            string prefix = $"modes.vsrg.profiles.{label}";
            var profile = new VsrgKeymodeProfile();
            if (TryReadDouble(obj, "scrollSpeedPxPerSec", $"{prefix}.scrollSpeedPxPerSec", out double speed))
                profile.ScrollSpeedPxPerSec = ClampScrollSpeed(speed);
            if (TryReadBool(obj, "upscroll", $"{prefix}.upscroll", out bool upscroll))
                profile.Upscroll = upscroll;
            if (TryReadScratchSide(obj, "scratchSide", $"{prefix}.scratchSide", out ScratchSide side))
                profile.ScratchSide = side;
            if (TryReadDouble(obj, "receptorPosition", $"{prefix}.receptorPosition", out double receptor))
                profile.ReceptorPosition = ClampReceptorPosition(receptor);
            if (TryReadBool(obj, "splitPlayfield", $"{prefix}.splitPlayfield", out bool split))
                profile.SplitPlayfield = split;
            if (TryReadNonEmptyString(obj, "activeSkin", $"{prefix}.activeSkin", out string? skin))
                profile.ActiveSkin = skin;
            if (TryReadNonEmptyString(obj, "activeRulesetId", $"{prefix}.activeRulesetId", out string? ruleset))
            {
                profile.ActiveRulesetId = ruleset;
                ReportUnknownRuleset($"{prefix}.activeRulesetId", ruleset!);
            }

            if (obj.TryGetValue("keybinds", StringComparison.Ordinal, out var kbToken) && kbToken.Type != JTokenType.Null)
            {
                if (kbToken is JArray arr)
                {
                    var list = new List<VsrgLaneBindingDto>(arr.Count);
                    foreach (var item in arr)
                    {
                        if (item is JObject entry)
                        {
                            list.Add(new VsrgLaneBindingDto
                            {
                                Primary = entry["primary"]?.Type == JTokenType.String ? entry["primary"]!.Value<string>() : null,
                                Alternate = entry["alternate"]?.Type == JTokenType.String ? entry["alternate"]!.Value<string>() : null
                            });
                        }
                        else
                        {
                            // Preserve malformed slot so GetKeybindMap logs ERR_VSRG_KEYBIND_FALLBACK.
                            list.Add(new VsrgLaneBindingDto { Primary = null });
                        }
                    }
                    profile.Keybinds = list;
                }
                else
                {
                    // Non-array stored under keybinds triggers ERR_VSRG_KEYBIND_FALLBACK on read.
                    profile.Keybinds = new List<VsrgLaneBindingDto>();
                }
            }

            return profile;
        }

        private JToken SerializeToToken()
        {
            lock (sync)
            {
                var root = preservedModes != null ? (JObject)preservedModes.DeepClone() : new JObject();
                var typingObj = root["typing"] as JObject ?? new JObject();
                typingObj["activeRulesetId"] = string.IsNullOrWhiteSpace(TypingActiveRulesetId.Value)
                    ? DefaultTypingActiveRulesetId
                    : TypingActiveRulesetId.Value.Trim();
                typingObj["keymode"] = TypingVariations.Label(layouts.TypingChoice);
                typingObj["alsoShow"] = SerializeTypingLists(layouts.TypingAlsoShown);
                root["typing"] = typingObj;

                var vsrgObj = root["vsrg"] as JObject ?? new JObject();
                var defaultsObj = vsrgObj["defaults"] as JObject ?? new JObject();
                defaultsObj["scrollSpeedPxPerSec"] = ClampScrollSpeed(ScrollSpeed.Value);
                defaultsObj["upscroll"] = Upscroll.Value;
                defaultsObj["scratchSide"] = (Enum.IsDefined(ScratchSide.Value) ? ScratchSide.Value : DefaultScratchSide).ToString();
                defaultsObj["receptorPosition"] = ClampReceptorPosition(ReceptorPosition.Value);
                defaultsObj["splitPlayfield"] = SplitPlayfield.Value;
                defaultsObj["activeSkin"] = string.IsNullOrWhiteSpace(ActiveSkin.Value) ? DefaultActiveSkin : ActiveSkin.Value.Trim();
                defaultsObj["activeRulesetId"] = string.IsNullOrWhiteSpace(ActiveRulesetId.Value) ? DefaultActiveRulesetId : ActiveRulesetId.Value.Trim();
                vsrgObj["defaults"] = defaultsObj;

                var profilesObj = new JObject();
                foreach (var (label, profile) in profiles.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    if (profile.IsEmpty) continue;
                    profilesObj[label] = SerializeProfile(profile);
                }
                vsrgObj["profiles"] = profilesObj;

                var layoutsObj = new JObject();
                foreach (var layout in layouts.Choices) layoutsObj[layout.KeyCount.ToString(CultureInfo.InvariantCulture)] = layout.Label;
                vsrgObj["layouts"] = layoutsObj;

                vsrgObj["alsoShow"] = SerializeLists(layouts.AlsoShown);
                vsrgObj["hide"] = SerializeLists(layouts.Hidden);
                vsrgObj["splitRatings"] = SplitRatings.Value;
                root["vsrg"] = vsrgObj;
                return root;
            }
        }

        private static JObject SerializeLists(IEnumerable<(KeymodeKey Layout, KeymodeKey Other)> pairs)
        {
            var obj = new JObject();
            foreach (var (layout, other) in pairs)
            {
                if (obj[layout.Label] is not JArray others)
                    obj[layout.Label] = others = new JArray();
                others.Add(other.Label);
            }
            return obj;
        }

        private static JObject SerializeTypingLists(IEnumerable<(TypingVariation Primary, TypingVariation Other)> pairs)
        {
            var obj = new JObject();
            foreach (var (primary, other) in pairs)
            {
                string key = TypingVariations.Label(primary);
                if (obj[key] is not JArray others)
                    obj[key] = others = new JArray();
                others.Add(TypingVariations.Label(other));
            }
            return obj;
        }

        private static JObject SerializeProfile(VsrgKeymodeProfile profile)
        {
            var obj = new JObject();
            if (profile.ScrollSpeedPxPerSec is double speed) obj["scrollSpeedPxPerSec"] = ClampScrollSpeed(speed);
            if (profile.Upscroll is bool upscroll) obj["upscroll"] = upscroll;
            if (profile.ScratchSide is { } side && Enum.IsDefined(side)) obj["scratchSide"] = side.ToString();
            if (profile.ReceptorPosition is double receptor) obj["receptorPosition"] = ClampReceptorPosition(receptor);
            if (profile.SplitPlayfield is bool split) obj["splitPlayfield"] = split;
            if (!string.IsNullOrWhiteSpace(profile.ActiveSkin)) obj["activeSkin"] = profile.ActiveSkin!.Trim();
            if (!string.IsNullOrWhiteSpace(profile.ActiveRulesetId)) obj["activeRulesetId"] = profile.ActiveRulesetId!.Trim();
            if (profile.Keybinds != null)
            {
                var arr = new JArray();
                foreach (var entry in profile.Keybinds)
                {
                    var item = new JObject { ["primary"] = entry.Primary };
                    if (!string.IsNullOrWhiteSpace(entry.Alternate))
                        item["alternate"] = entry.Alternate;
                    arr.Add(item);
                }
                obj["keybinds"] = arr;
            }
            return obj;
        }

        private static bool TryBuildKeybindMap(
            KeymodeKey keymode,
            IReadOnlyList<VsrgLaneBindingDto> stored,
            ScratchSide scratchSide,
            out VsrgKeybindMap? map,
            out string? reason)
        {
            map = null;
            if (stored.Count != keymode.KeyCount)
            {
                reason = $"expected {keymode.KeyCount} lanes, got {stored.Count}";
                return false;
            }

            var bindings = new VsrgLaneBinding[keymode.KeyCount];
            var used = new HashSet<Key>();
            for (int col = 0; col < keymode.KeyCount; col++)
            {
                VsrgLaneBindingDto dto = stored[col];
                if (!TryParseAllowedKey(dto.Primary, out Key primary))
                {
                    reason = $"lane {col} primary key '{dto.Primary ?? "<null>"}' is not bindable";
                    return false;
                }
                if (!used.Add(primary))
                {
                    reason = $"duplicate key '{primary}' at lane {col}";
                    return false;
                }

                Key? alternate = null;
                if (!string.IsNullOrWhiteSpace(dto.Alternate))
                {
                    if (!TryParseAllowedKey(dto.Alternate, out Key alt))
                    {
                        reason = $"lane {col} alternate key '{dto.Alternate}' is not bindable";
                        return false;
                    }
                    if (!used.Add(alt))
                    {
                        reason = $"duplicate alternate key '{alt}' at lane {col}";
                        return false;
                    }
                    alternate = alt;
                }

                bindings[col] = new VsrgLaneBinding(primary, alternate);
            }

            map = new VsrgKeybindMap(keymode, bindings, scratchSide);
            reason = null;
            return true;
        }

        private static bool TryParseAllowedKey(string? text, out Key key)
        {
            key = Key.Unknown;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string trimmed = text.Trim();
            // Reject numeric enum casts so hand-edited integer values never silently map to arbitrary keys.
            if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) return false;
            return Enum.TryParse(trimmed, ignoreCase: true, out key)
                && VsrgLaneKeyBindPolicy.IsAllowedKey(key);
        }

        private bool TryReadDouble(JObject obj, string prop, string path, out double value)
        {
            value = 0.0;
            if (!obj.TryGetValue(prop, StringComparison.Ordinal, out var token) || token.Type == JTokenType.Null)
                return false;
            if (token.Type is JTokenType.Float or JTokenType.Integer)
            {
                double v = token.Value<double>();
                if (double.IsFinite(v))
                {
                    value = v;
                    return true;
                }
            }
            report($"[WARN] ERR_SETTINGS_VALUE_INVALID: '{path}' invalid number; keeping default");
            return false;
        }

        private bool TryReadBool(JObject obj, string prop, string path, out bool value)
        {
            value = false;
            if (!obj.TryGetValue(prop, StringComparison.Ordinal, out var token) || token.Type == JTokenType.Null)
                return false;
            if (token.Type == JTokenType.Boolean)
            {
                value = token.Value<bool>();
                return true;
            }
            report($"[WARN] ERR_SETTINGS_VALUE_INVALID: '{path}' invalid boolean; keeping default");
            return false;
        }

        private bool TryReadScratchSide(JObject obj, string prop, string path, out ScratchSide value)
        {
            value = DefaultScratchSide;
            if (!obj.TryGetValue(prop, StringComparison.Ordinal, out var token) || token.Type == JTokenType.Null)
                return false;
            if (token.Type == JTokenType.String
                && Enum.TryParse(token.Value<string>(), ignoreCase: true, out ScratchSide parsed)
                && Enum.IsDefined(parsed))
            {
                value = parsed;
                return true;
            }
            report($"[WARN] ERR_SETTINGS_VALUE_INVALID: '{path}' invalid scratch side; keeping default");
            return false;
        }

        private bool TryReadNonEmptyString(JObject obj, string prop, string path, out string? value)
        {
            value = null;
            if (!obj.TryGetValue(prop, StringComparison.Ordinal, out var token) || token.Type == JTokenType.Null)
                return false;
            if (token.Type == JTokenType.String && !string.IsNullOrWhiteSpace(token.Value<string>()))
            {
                value = token.Value<string>()!.Trim();
                return true;
            }
            report($"[WARN] ERR_SETTINGS_VALUE_INVALID: '{path}' invalid string; keeping default");
            return false;
        }

        public static double ClampScrollSpeed(double value) =>
            double.IsFinite(value) ? Math.Round(Math.Clamp(value, MinScrollSpeedPxPerSec, MaxScrollSpeedPxPerSec), 4) : DefaultScrollSpeedPxPerSec;

        public static double ClampReceptorPosition(double value) =>
            double.IsFinite(value) ? Math.Round(Math.Clamp(value, MinReceptorPosition, MaxReceptorPosition), 4) : DefaultReceptorPosition;

        private static void ValidateVsrgKeymode(KeymodeKey keymode)
        {
            if (keymode.Mode != GameMode.Vsrg || !keymode.IsValid)
                throw new ArgumentException($"ERR_VSRG_KEYBIND_KEYMODE: invalid VSRG keymode ({keymode.Mode}, {keymode.KeyCount}K, mask=0x{keymode.ScratchMask:X}).", nameof(keymode));
        }
    }
}
