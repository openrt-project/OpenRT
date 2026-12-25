using System;
using System.Globalization;
using Newtonsoft.Json.Linq;
using OpenRT.Gameplay.Scoring;
using OpenRT.Storage;

namespace OpenRT.Configuration
{
    /// <summary>
    /// Carries settings saved under an older key or unit over to their current form. Timing settings are whole milliseconds;
    /// older builds saved some of them as seconds or as an approach rate (AR).
    /// </summary>
    public static class SettingsMigrations
    {
        /// <summary>Runs every migration on <paramref name="store"/>; call it before binding any setting.</summary>
        /// <param name="macOs">Whether the game runs on a Mac; the system it runs on when null.</param>
        public static void Apply(SettingsStore store, bool? macOs = null)
        {
            store.Migrate("gameplay.approachRate", "gameplay.approachTimeMs", token => ApproachTimeFromLegacyRate(token.Value<double>()));
            store.Migrate("timing.initialDelay", "timing.initialDelayMs", token => MillisecondsFromSeconds(token.Value<double>()));
            store.MigrateObject(VsrgSettings.ModesKey, EnsureModeSections);
            store.Rewrite("display.windowMode", WithoutBorderless);
            // Version 1. 0.1.0-alpha.1 opened in a window and saved every setting on any change, so its "Windowed" is
            // mostly no one's choice. A Mac still opens in a window (WindowModes.Default).
            store.UpgradeTo(1, () =>
            {
                if (!(macOs ?? OperatingSystem.IsMacOS())) store.Rewrite("display.windowMode", WithoutWindowed);
            });
            // Development builds of 0.1.0 saved the level and the ids of Rhythm Judge under its former name, Pulse. A saved
            // level under that name is a choice made with these levels, so it goes before the one worked out from the judge level.
            store.Migrate("timing.pulse", "timing.rhythmJudge", token => token);
            store.MigrateObject(VsrgSettings.ModesKey, RenameRulesetIds);
            // The typing mode's judge level becomes the Rhythm Judge level about as strict. An older build still reads its own key.
            store.Migrate("timing.judge", "timing.rhythmJudge", token => RhythmJudgeLevelFromJudge(token.Value<int>()));
            // Version 2. Rhythm Judge became the default. A shared "Etterna J4" saved before is mostly no one's choice, because every
            // setting is saved on any change; a choice made for one key count is somebody's.
            store.UpgradeTo(2, () => store.MigrateObject(VsrgSettings.ModesKey, ReplaceFormerDefaults));
        }

        /// <summary>
        /// The id a built-in ruleset has for the saved <paramref name="id"/>: an id of Rhythm Judge under its former name,
        /// Pulse, becomes today's, and every other id is returned as it is.
        /// </summary>
        public static string CurrentRulesetId(string id)
        {
            string saved = id.Trim();
            if (saved.Equals("builtin:typing-pulse", StringComparison.OrdinalIgnoreCase)) return RulesetLibrary.IdTypingRhythmJudge;

            const string formerLanePrefix = "builtin:vsrg-pulse-p";
            return saved.StartsWith(formerLanePrefix, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(saved.AsSpan(formerLanePrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int level)
                && RhythmJudgeRules.IsValidLevel(level)
                    ? VsrgRulesetChoice.IdOfRhythmJudge(level)
                    : id;
        }

        private static void RenameRulesetIds(JObject modes)
        {
            Rename(modes["typing"]);
            Rename(modes["vsrg"]?["defaults"]);
            if (modes["vsrg"]?["profiles"] is not JObject profiles) return;
            foreach (JToken profile in profiles.PropertyValues()) Rename(profile);
        }

        private static void Rename(JToken? section)
        {
            if (section is JObject chosen && chosen["activeRulesetId"] is JValue { Value: string id })
            {
                string current = CurrentRulesetId(id);
                if (current != id) chosen["activeRulesetId"] = current;
            }
        }

        // Saved by name, or as 0 in a file edited by hand.
        private static JToken? WithoutWindowed(JToken saved)
        {
            bool windowed = saved.Type switch
            {
                JTokenType.String => string.Equals(saved.Value<string>(), nameof(WindowMode.Windowed), StringComparison.OrdinalIgnoreCase),
                JTokenType.Integer => JToken.DeepEquals(saved, new JValue((int)WindowMode.Windowed)),
                _ => false
            };
            return windowed ? new JValue(nameof(WindowMode.Fullscreen)) : null;
        }

        // "Borderless" (saved by name, or as 1 in a file edited by hand) was the same window as Fullscreen.
        private static JToken? WithoutBorderless(JToken saved)
        {
            bool borderless = saved.Type switch
            {
                JTokenType.String => string.Equals(saved.Value<string>(), "Borderless", StringComparison.OrdinalIgnoreCase),
                JTokenType.Integer => JToken.DeepEquals(saved, new JValue(1)),
                _ => false
            };
            return borderless ? new JValue(nameof(WindowMode.Fullscreen)) : null;
        }

        /// <summary>The Rhythm Judge level for judge level <paramref name="judge"/> of the typing mode: J4 R7, J5 R9, J6 R11, J7 and up R13.</summary>
        public static int RhythmJudgeLevelFromJudge(int judge) => judge switch
        {
            <= 4 => 7,
            5 => 9,
            6 => 11,
            _ => 13
        };

        private static void ReplaceFormerDefaults(JObject modes)
        {
            Replace(modes["typing"], RulesetLibrary.IdTypingStandardJ4, VsrgSettings.DefaultTypingActiveRulesetId);
            Replace(modes["vsrg"]?["defaults"], RulesetLibrary.IdVsrgContinuousJ4, VsrgSettings.DefaultActiveRulesetId);
        }

        private static void Replace(JToken? section, string former, string current)
        {
            if (section is JObject chosen && chosen["activeRulesetId"] is JValue { Value: string id }
                && string.Equals(id.Trim(), former, StringComparison.OrdinalIgnoreCase))
            {
                chosen["activeRulesetId"] = current;
            }
        }

        /// <summary>
        /// Idempotently seeds missing <c>modes.typing</c> and <c>modes.vsrg</c> defaults without altering existing
        /// values, unknown future keys, or legacy flat Typing keys.
        /// </summary>
        private static void EnsureModeSections(JObject modes)
        {
            if (modes["typing"] is not JObject typing)
            {
                typing = new JObject();
                modes["typing"] = typing;
            }
            if (typing["activeRulesetId"] is not JValue { Type: JTokenType.String } typingId
                || string.IsNullOrWhiteSpace(typingId.Value<string>()))
            {
                typing["activeRulesetId"] = VsrgSettings.DefaultTypingActiveRulesetId;
            }

            if (modes["vsrg"] is not JObject vsrg)
            {
                vsrg = new JObject();
                modes["vsrg"] = vsrg;
            }

            if (vsrg["defaults"] is not JObject defaults)
            {
                defaults = new JObject();
                vsrg["defaults"] = defaults;
            }
            if (!defaults.ContainsKey("scrollSpeedPxPerSec"))
                defaults["scrollSpeedPxPerSec"] = VsrgSettings.DefaultScrollSpeedPxPerSec;
            if (!defaults.ContainsKey("upscroll"))
                defaults["upscroll"] = VsrgSettings.DefaultUpscroll;
            if (!defaults.ContainsKey("scratchSide"))
                defaults["scratchSide"] = VsrgSettings.DefaultScratchSide.ToString();
            if (!defaults.ContainsKey("receptorPosition"))
                defaults["receptorPosition"] = VsrgSettings.DefaultReceptorPosition;
            if (!defaults.ContainsKey("activeSkin"))
                defaults["activeSkin"] = VsrgSettings.DefaultActiveSkin;
            if (!defaults.ContainsKey("activeRulesetId"))
                defaults["activeRulesetId"] = VsrgSettings.DefaultActiveRulesetId;

            if (vsrg["profiles"] is not JObject)
                vsrg["profiles"] = new JObject();
        }

        /// <summary>
        /// The approach time older builds used for an approach rate of <paramref name="rate"/> (1 to 10: 1680 ms at 1,
        /// 1200 ms at 5, 450 ms at 10), so a player's saved approach keeps its speed.
        /// </summary>
        public static int ApproachTimeFromLegacyRate(double rate)
        {
            double ms = rate < 5.0 ? 1200.0 + 600.0 * (5.0 - rate) / 5.0 : 1200.0 - 750.0 * (rate - 5.0) / 5.0;
            return (int)Math.Round(ms, MidpointRounding.AwayFromZero);
        }

        /// <summary><paramref name="seconds"/> as whole milliseconds, rounded to the nearest.</summary>
        public static int MillisecondsFromSeconds(double seconds) => (int)Math.Round(seconds * 1000.0, MidpointRounding.AwayFromZero);
    }
}
