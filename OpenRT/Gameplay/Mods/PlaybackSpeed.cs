using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using OpenRT.Timing;

namespace OpenRT.Gameplay.Mods
{
    /// <summary>
    /// Rules and formatting for the first-class playback speed value (500..2000 permille in steps of 50,
    /// where 1000 is normal 1.00x speed). Playback speed is not a mod; it persists across songs while the
    /// game runs and starts at 1.00x on launch.
    /// </summary>
    public static class PlaybackSpeed
    {
        /// <summary>Minimum selectable playback speed in thousandths (0.50x).</summary>
        public const int MinPermille = 500;

        /// <summary>Maximum selectable playback speed in thousandths (2.00x).</summary>
        public const int MaxPermille = 2000;

        /// <summary>Selectable step size in thousandths (0.05x).</summary>
        public const int StepPermille = 50;

        /// <summary>Coarse step count used with Shift (2 steps = 100 permille = 0.10x).</summary>
        public const int ShiftStepCount = 2;

        /// <summary>Default normal playback speed in thousandths (1.00x).</summary>
        public const int DefaultPermille = InputTiming.RatePermilleScale;

        /// <summary>Number of discrete selectable speeds from 0.50x to 2.00x inclusive.</summary>
        public const int StepCount = (MaxPermille - MinPermille) / StepPermille + 1;

        /// <summary>Minimum selectable playback speed multiplier (0.50x).</summary>
        public const double MinRate = 0.50;

        /// <summary>Maximum selectable playback speed multiplier (2.00x).</summary>
        public const double MaxRate = 2.00;

        /// <summary>Selectable speed multiplier step (0.05x).</summary>
        public const double StepRate = 0.05;

        /// <summary>Default normal playback speed multiplier (1.00x).</summary>
        public const double DefaultRate = 1.0;

        /// <summary>Default pitch behavior when playback speed differs from 1.00x: keep pitch.</summary>
        public const bool DefaultPreservePitch = true;

        /// <summary>Tolerance around 1.00x for classifying a floating-point speed as normal.</summary>
        public const double NormalTolerance = 0.0005;

        /// <summary>Clamps <paramref name="rawPermille"/> to <c>500..2000</c> and snaps to the nearest multiple of <c>50</c>.</summary>
        public static int NormalizePermille(int rawPermille)
        {
            int clamped = Math.Clamp(rawPermille, MinPermille, MaxPermille);
            int offset = clamped - MinPermille;
            int snapped = MinPermille + ((offset + StepPermille / 2) / StepPermille) * StepPermille;
            return Math.Clamp(snapped, MinPermille, MaxPermille);
        }

        /// <summary>
        /// Converts a raw speed multiplier to a selectable permille value in <c>500..2000</c> snapped to steps of <c>50</c>.
        /// Non-finite or non-positive values normalize to <see cref="DefaultPermille"/>.
        /// </summary>
        public static int NormalizeRateToPermille(double rawRate)
        {
            if (!double.IsFinite(rawRate) || rawRate <= 0.0)
                return DefaultPermille;
            double scaled = rawRate * InputTiming.RatePermilleScale;
            if (scaled <= MinPermille)
                return MinPermille;
            if (scaled >= MaxPermille)
                return MaxPermille;
            int permille = (int)Math.Round(scaled, MidpointRounding.AwayFromZero);
            return NormalizePermille(permille);
        }

        /// <summary>Moves <paramref name="currentPermille"/> by <paramref name="deltaSteps"/> steps of 50 permille within bounds.</summary>
        public static int StepPermilleBy(int currentPermille, int deltaSteps)
        {
            int normalized = NormalizePermille(currentPermille);
            long shifted = normalized + (long)deltaSteps * StepPermille;
            if (shifted <= MinPermille)
                return MinPermille;
            if (shifted >= MaxPermille)
                return MaxPermille;
            return NormalizePermille((int)shifted);
        }

        /// <summary>Returns <paramref name="ratePermille"/> when positive, otherwise <see cref="DefaultPermille"/>.</summary>
        public static int SanitizePermille(int ratePermille) =>
            ratePermille > 0 ? ratePermille : DefaultPermille;

        /// <summary>Returns <paramref name="ratePermille"/> as a positive <see cref="int"/>, otherwise <see cref="DefaultPermille"/>.</summary>
        public static int SanitizePermille(ulong ratePermille) =>
            ratePermille > 0 && ratePermille <= int.MaxValue ? (int)ratePermille : DefaultPermille;

        /// <summary>Returns <paramref name="rate"/> when finite and positive, otherwise <see cref="DefaultRate"/>.</summary>
        public static double SanitizeRate(double rate) =>
            double.IsFinite(rate) && rate > 0.0 ? rate : DefaultRate;

        /// <summary>Converts a positive integer permille speed (e.g. 1150) to a multiplier (1.15); non-positive defaults to 1.00.</summary>
        public static double ToRate(int ratePermille) =>
            SanitizePermille(ratePermille) / (double)InputTiming.RatePermilleScale;

        /// <summary>Converts an unsigned permille speed (e.g. from <c>.ortr</c>) to a multiplier; invalid values default to 1.00.</summary>
        public static double ToRate(ulong ratePermille) =>
            SanitizePermille(ratePermille) / (double)InputTiming.RatePermilleScale;

        /// <summary>Converts a positive finite speed multiplier to integer permille; non-positive or non-finite defaults to 1000.</summary>
        public static int FromRate(double rate) => InputTiming.RateToPermille(rate);

        /// <summary>Whether <paramref name="ratePermille"/> represents normal 1.00x speed.</summary>
        public static bool IsNormal(int ratePermille) => SanitizePermille(ratePermille) == DefaultPermille;

        /// <summary>Whether <paramref name="rate"/> represents normal 1.00x speed.</summary>
        public static bool IsNormal(double rate) => Math.Abs(SanitizeRate(rate) - DefaultRate) <= NormalTolerance;

        /// <summary>Formats a permille speed number with two decimals in the invariant culture (e.g. <c>"1.15"</c>, <c>"1.00"</c>).</summary>
        public static string FormatNumber(int ratePermille) =>
            ToRate(ratePermille).ToString("0.00", CultureInfo.InvariantCulture);

        /// <summary>Formats a speed multiplier number with two decimals in the invariant culture (e.g. <c>"1.15"</c>, <c>"1.00"</c>).</summary>
        public static string FormatNumber(double rate) =>
            SanitizeRate(rate).ToString("0.00", CultureInfo.InvariantCulture);

        /// <summary>Formats a permille speed in the canonical display form (e.g. <c>"1.15x"</c>, <c>"1.00x"</c>).</summary>
        public static string Format(int ratePermille) =>
            Texts.Common.SpeedFactor(FormatNumber(ratePermille));

        /// <summary>Formats a speed multiplier in the canonical display form (e.g. <c>"1.15x"</c>, <c>"1.00x"</c>).</summary>
        public static string Format(double rate) =>
            Texts.Common.SpeedFactor(FormatNumber(rate));

        /// <summary>
        /// Scales a chart's whole-second display length by <paramref name="ratePermille"/> (<c>baseSeconds / rate</c>).
        /// Returns <paramref name="baseSeconds"/> unchanged at normal speed and clamps positive lengths to at least 1 second.
        /// </summary>
        public static int ScaleLengthSeconds(int baseSeconds, int ratePermille)
        {
            if (baseSeconds <= 0)
                return 0;
            if (IsNormal(ratePermille))
                return baseSeconds;
            return Math.Max(1, (int)Math.Round(baseSeconds / ToRate(ratePermille), MidpointRounding.AwayFromZero));
        }

        /// <summary>
        /// Scales a chart's display tempo by <paramref name="ratePermille"/> (<c>baseBpm * rate</c>).
        /// Returns <c>0</c> for non-finite or non-positive values and <paramref name="baseBpm"/> unchanged at normal speed.
        /// </summary>
        public static double ScaleBpm(double baseBpm, int ratePermille)
        {
            if (!double.IsFinite(baseBpm) || baseBpm <= 0.0)
                return 0.0;
            if (IsNormal(ratePermille))
                return baseBpm;
            return baseBpm * ToRate(ratePermille);
        }

        /// <summary>
        /// Whether <paramref name="modName"/> names one of the retired speed mods (<c>HT</c>, <c>DC</c>, <c>DT</c>,
        /// <c>NC</c> and their full/hyphenated forms), ignoring case, spaces, hyphens and underscores.
        /// </summary>
        public static bool IsSpeedModName(string? modName) =>
            TrySpeedPermilleFromModName(modName, out _);

        /// <summary>
        /// Maps a legacy speed mod name (<c>HT</c>/<c>DC</c> -> <c>750</c>, <c>DT</c>/<c>NC</c> -> <c>1500</c>) to
        /// its permille speed, ignoring case, spaces, hyphens and underscores.
        /// </summary>
        public static bool TrySpeedPermilleFromModName(string? modName, out int ratePermille)
        {
            ratePermille = DefaultPermille;
            if (string.IsNullOrWhiteSpace(modName))
                return false;

            var normalized = new StringBuilder(modName.Length);
            foreach (char c in modName)
            {
                if (c is '-' or '_' || char.IsWhiteSpace(c))
                    continue;
                normalized.Append(char.ToLowerInvariant(c));
            }

            switch (normalized.ToString())
            {
                case "dt" or "doubletime" or "nc" or "nightcore":
                    ratePermille = 1500;
                    return true;
                case "ht" or "halftime" or "dc" or "daycore":
                    ratePermille = 750;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Returns a copy of <paramref name="modIds"/> with any retired speed mod names removed.</summary>
        public static List<string> StripSpeedMods(IEnumerable<string>? modIds)
        {
            var result = new List<string>();
            if (modIds == null)
                return result;

            foreach (string raw in modIds)
            {
                if (string.IsNullOrWhiteSpace(raw))
                    continue;
                string trimmed = raw.Trim();
                if (IsSpeedModName(trimmed))
                    continue;
                result.Add(trimmed);
            }
            return result;
        }

        /// <summary>Removes any retired speed mod names from a comma-separated <c>plays.mods</c> value.</summary>
        public static string StripSpeedModsCsv(string? modsCsv)
        {
            if (string.IsNullOrWhiteSpace(modsCsv))
                return "";

            string[] parts = modsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var filtered = StripSpeedMods(parts);
            return filtered.Count > 0 ? string.Join(",", filtered) : "";
        }
    }
}
