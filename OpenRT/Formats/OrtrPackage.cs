using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Timing;

namespace OpenRT.Formats
{
    /// <summary>
    /// Reads, validates, encodes, writes, and re-judges <c>.ortr</c> replay packages (dated format version
    /// <see cref="Version"/>; see <c>docs/versions/replay.md</c> and <c>docs/formats/ortr.md</c>).
    /// </summary>
    public static class OrtrPackage
    {
        public const string Extension = ".ortr";
        public const string ReplayEntryName = "replay.cbor";
        public const string HashEntryName = "replay.sha256";

        /// <summary>
        /// The dated version of the replay format (<c>docs/versions/replay.md</c>).
        /// </summary>
        public const string Version = "2026-12-31.2";

        /// <summary>The dated version of OpenRT OD judging for RhythmTyper (<c>docs/versions/od-judging-rhythmtyper.md</c>).</summary>
        public static string SupportedOpenRtRulesVersion => TickJudge.OpenRtRulesVersion;

        // The key of results.mineHits inside the results map (key 18).
        private const ulong MineHitsResultKey = 4;

        /// <summary>The dated version of Rhythm Judge for RhythmTyper (<c>docs/versions/rhythm-judge-rhythmtyper.md</c>).</summary>
        public static string RhythmJudgeTypingRulesVersion => RhythmJudgeRules.RhythmTyperVersion;

        /// <summary>The dated version of Rhythm Judge for Mania (<c>docs/versions/rhythm-judge-mania.md</c>).</summary>
        public static string RhythmJudgeLanesRulesVersion => VsrgRhythmJudgeRuleset.Version;

        /// <summary>
        /// The dated rules version of <paramref name="ruleset"/> that this build writes and re-judges, or null when
        /// <paramref name="ruleset"/> is unknown.
        /// </summary>
        public static string? CurrentRulesVersionFor(ulong ruleset) => ruleset switch
        {
            OrtrReplay.RulesetOpenRt => TickJudge.OpenRtRulesVersion,
            OrtrReplay.RulesetVsrgContinuous => VsrgContinuousRuleset.Version,
            OrtrReplay.RulesetVsrgTimedOd => VsrgTimedOdRuleset.Version,
            OrtrReplay.RulesetRhythmJudgeTyping => RhythmJudgeRules.RhythmTyperVersion,
            OrtrReplay.RulesetRhythmJudgeLanes => VsrgRhythmJudgeRuleset.Version,
            _ => null
        };

        /// <summary>Whether this build knows and can reproduce <paramref name="rulesVersion"/> of <paramref name="ruleset"/>.</summary>
        public static bool IsSupportedRulesVersion(ulong ruleset, string? rulesVersion) =>
            !string.IsNullOrEmpty(rulesVersion)
            && CurrentRulesVersionFor(ruleset) is string current
            && string.Equals(rulesVersion, current, StringComparison.Ordinal);

        public const int MaxReplayCborBytes = 64 * 1024 * 1024;
        public const int MaxEvents = 5_000_000;
        public const int MaxTypingInputs = 1_000_000;
        public const int MaxPauses = 100_000;
        public const int MaxTextBytes = 65_536;
        public const int MaxCborDepth = DeterministicCbor.DefaultMaxDepth;
        public const long MaxTimeMagnitudeTicks = ChartTime.MaxMagnitudeTicks;

        private const int MaxHashEntryReadBytes = 1024;

        /// <summary>Opens and validates an <c>.ortr</c> replay package from disk.</summary>
        public static OrtrReadResult Read(string archivePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
            using var archive = OpenArchiveMapped(() => PackageArchive.Open(archivePath));
            return Read(archive);
        }

        /// <summary>Opens and validates an <c>.ortr</c> replay package from a readable stream.</summary>
        public static OrtrReadResult Read(Stream stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            using var archive = OpenArchiveMapped(() => PackageArchive.Open(stream, leaveOpen: true));
            return Read(archive);
        }

        /// <summary>
        /// Reads and validates <c>replay.cbor</c> and <c>replay.sha256</c> from an open <see cref="PackageArchive"/>
        /// following the 10-step validation order in <c>docs/formats/ortr.md</c>.
        /// </summary>
        public static OrtrReadResult Read(PackageArchive archive)
        {
            ArgumentNullException.ThrowIfNull(archive);

            // Step 1: Package presence and bounded read of replay.cbor.
            if (!archive.Contains(ReplayEntryName))
                throw new InvalidDataException($"ERR_ORTR_PACKAGE_INVALID: package is missing required entry '{ReplayEntryName}'.");

            byte[] replayBytes;
            try
            {
                replayBytes = archive.ReadAllBytes(ReplayEntryName, MaxReplayCborBytes);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"ERR_ORTR_PACKAGE_INVALID: {ex.Message}", ex);
            }

            // Step 2: Hash verification against replay.sha256.
            string verifiedHash = VerifyHashEntry(archive, replayBytes);

            // Steps 3-10: CBOR validation and decoding.
            return ParseReplayCbor(replayBytes, verifiedHash);
        }

        /// <summary>Computes the 64-character lowercase hexadecimal SHA-256 digest of <paramref name="replayCborBytes"/>.</summary>
        public static string ComputeReplaySha256(ReadOnlySpan<byte> replayCborBytes) =>
            Convert.ToHexStringLower(SHA256.HashData(replayCborBytes));

        private static PackageArchive OpenArchiveMapped(Func<PackageArchive> open)
        {
            try
            {
                return open();
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"ERR_ORTR_PACKAGE_INVALID: {ex.Message}", ex);
            }
        }

        private static string VerifyHashEntry(PackageArchive archive, byte[] replayBytes)
        {
            if (!archive.Contains(HashEntryName))
                throw new InvalidDataException($"ERR_ORTR_HASH_MISMATCH: package is missing required entry '{HashEntryName}'.");

            byte[] hashBytes;
            try
            {
                hashBytes = archive.ReadAllBytes(HashEntryName, MaxHashEntryReadBytes);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"ERR_ORTR_HASH_MISMATCH: malformed '{HashEntryName}': {ex.Message}", ex);
            }

            if (hashBytes.Length != NotesIdentity.HexLength &&
                !(hashBytes.Length == NotesIdentity.HexLength + 1 && hashBytes[NotesIdentity.HexLength] == (byte)'\n'))
            {
                throw new InvalidDataException($"ERR_ORTR_HASH_MISMATCH: '{HashEntryName}' must contain 64 lowercase hex characters with optional trailing LF.");
            }

            for (int i = 0; i < NotesIdentity.HexLength; i++)
            {
                byte b = hashBytes[i];
                bool isLowerHex = (b >= (byte)'0' && b <= (byte)'9') || (b >= (byte)'a' && b <= (byte)'f');
                if (!isLowerHex)
                    throw new InvalidDataException($"ERR_ORTR_HASH_MISMATCH: '{HashEntryName}' contains non-lowercase-hex byte 0x{b:X2} at offset {i}.");
            }

            string computedHex = ComputeReplaySha256(replayBytes);
            Span<byte> expectedAscii = stackalloc byte[NotesIdentity.HexLength];
            Encoding.ASCII.GetBytes(computedHex, expectedAscii);

            if (!CryptographicOperations.FixedTimeEquals(hashBytes.AsSpan(0, NotesIdentity.HexLength), expectedAscii))
                throw new InvalidDataException($"ERR_ORTR_HASH_MISMATCH: '{HashEntryName}' does not match SHA-256 of '{ReplayEntryName}'.");

            return computedHex;
        }

        private static void ValidateReplayCborTree(ReadOnlyMemory<byte> replayBytes)
        {
            try
            {
                DeterministicCbor.Validate(replayBytes, MaxCborDepth, requireCanonical: false);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"ERR_ORTR_CBOR_INVALID: {ex.Message}", ex);
            }

            var reader = DeterministicCbor.CreateReader(replayBytes, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartMap)
                throw new InvalidDataException($"ERR_ORTR_CBOR_INVALID: {ReplayEntryName} root must be a CBOR map, found {reader.PeekState()}.");

            ValidateCborMap(reader);
        }

        private static void ValidateCborMap(CborReader reader)
        {
            int count = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
            for (int i = 0; i < count; i++)
            {
                var keyState = reader.PeekState();
                if (keyState == CborReaderState.UnsignedInteger)
                {
                    reader.ReadUInt64();
                }
                else if (keyState == CborReaderState.NegativeInteger)
                {
                    reader.ReadCborNegativeIntegerRepresentation();
                }
                else
                {
                    throw new InvalidDataException($"ERR_ORTR_CBOR_INVALID: map key must be an integer, found {keyState}.");
                }

                ValidateCborItem(reader);
            }
            reader.ReadEndMap();
        }

        private static void ValidateCborItem(CborReader reader)
        {
            var state = reader.PeekState();
            switch (state)
            {
                case CborReaderState.StartMap:
                    ValidateCborMap(reader);
                    break;
                case CborReaderState.StartArray:
                {
                    int len = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
                    for (int i = 0; i < len; i++)
                        ValidateCborItem(reader);
                    reader.ReadEndArray();
                    break;
                }
                case CborReaderState.Tag:
                    reader.ReadTag();
                    ValidateCborItem(reader);
                    break;
                case CborReaderState.HalfPrecisionFloat:
                case CborReaderState.SinglePrecisionFloat:
                case CborReaderState.DoublePrecisionFloat:
                    throw new InvalidDataException("ERR_ORTR_CBOR_INVALID: floating-point numbers are not allowed in replay.cbor.");
                case CborReaderState.UnsignedInteger:
                case CborReaderState.NegativeInteger:
                case CborReaderState.ByteString:
                case CborReaderState.TextString:
                case CborReaderState.Boolean:
                case CborReaderState.Null:
                case CborReaderState.SimpleValue:
                    reader.SkipValue();
                    break;
                default:
                    throw new InvalidDataException($"ERR_ORTR_CBOR_INVALID: unexpected CBOR state {state}.");
            }
        }

        private static OrtrReadResult ParseReplayCbor(byte[] replayBytes, string verifiedHash)
        {
            // Step 3a: Basic CBOR well-formedness and root map check.
            try
            {
                DeterministicCbor.Validate(replayBytes, MaxCborDepth, requireCanonical: false);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"ERR_ORTR_CBOR_INVALID: {ex.Message}", ex);
            }

            var reader = DeterministicCbor.CreateReader(replayBytes, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartMap)
                throw new InvalidDataException($"ERR_ORTR_CBOR_INVALID: {ReplayEntryName} root must be a CBOR map, found {reader.PeekState()}.");

            int fieldCount = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
            var known = new Dictionary<int, ReadOnlyMemory<byte>>(32);
            var unknownTopKeys = new Dictionary<ulong, byte[]>();
            List<CborRawEntry>? extraUnknownTop = null;

            for (int i = 0; i < fieldCount; i++)
            {
                var keyState = reader.PeekState();
                if (keyState == CborReaderState.UnsignedInteger)
                {
                    ulong key = reader.ReadUInt64();
                    ReadOnlyMemory<byte> rawVal = reader.ReadEncodedValue();
                    if (key <= 34 && key != 6 && key != 19)
                        known[(int)key] = rawVal;
                    else
                        unknownTopKeys[key] = rawVal.ToArray();
                }
                else if (keyState == CborReaderState.NegativeInteger)
                {
                    ReadOnlyMemory<byte> rawKey = reader.ReadEncodedValue();
                    ReadOnlyMemory<byte> rawVal = reader.ReadEncodedValue();
                    (extraUnknownTop ??= new List<CborRawEntry>()).Add(new CborRawEntry(rawKey.ToArray(), rawVal.ToArray()));
                }
                else
                {
                    throw new InvalidDataException($"ERR_ORTR_CBOR_INVALID: map key must be an integer, found {keyState}.");
                }
            }
            reader.ReadEndMap();

            // Step 4: Version check (checked before rejecting floats/text keys in nested maps so older numbered or future
            // versions always report ERR_ORTR_VERSION_UNSUPPORTED).
            if (!known.TryGetValue(0, out var versionRaw))
                throw new InvalidDataException("ERR_ORTR_VERSION_UNSUPPORTED: replay.cbor is missing key 0 (version).");
            string version = ParseVersion(versionRaw);
            if (!string.Equals(version, Version, StringComparison.Ordinal))
                throw new InvalidDataException($"ERR_ORTR_VERSION_UNSUPPORTED: found version '{version}', supported version is '{Version}'.");

            // Step 3b: Integer keys and no floating-point numbers anywhere in replay.cbor.
            ValidateReplayCborTree(replayBytes);

            // Step 5 & 6: Required keys, types, and header value bounds.
            ulong originRaw = ReadRequiredUInt(known, 1, "origin");
            if (originRaw != OrtrReplay.OriginOpenRt)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: origin must be 0, found {originRaw}.");
            byte origin = (byte)originRaw;

            byte[]? chartHash = ReadOptionalBytes(known, 2, "chartHash");
            if (chartHash is null)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: chartHash (key 2) is required.");
            if (chartHash.Length != NotesIdentity.DigestByteLength)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: chartHash must be {NotesIdentity.DigestByteLength} bytes, found {chartHash.Length}.");

            string? mapId = ReadOptionalText(known, 3, "mapId");
            string? chartId = ReadOptionalText(known, 4, "chartId");
            string? chartName = ReadOptionalText(known, 5, "chartName");
            ulong? playedAt = ReadOptionalPlayedAt(known, 7);
            string gameVersion = ReadRequiredText(known, 8, "gameVersion");
            ulong ruleset = ReadRequiredUInt(known, 9, "ruleset");
            string rulesVersion = ReadRequiredText(known, 10, "rulesVersion");
            if (string.IsNullOrWhiteSpace(rulesVersion))
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: rulesVersion (key 10) cannot be empty.");

            var mods = ReadRequiredTextArray(known, 11, "mods");
            ulong ratePermille = ReadRequiredUInt(known, 12, "ratePermille");
            if (ratePermille == 0)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: ratePermille must be greater than 0.");

            long audioOffset = ReadRequiredInt64(known, 13, "audioOffset");
            long visualOffset = ReadRequiredInt64(known, 14, "visualOffset");
            long releaseOffset = ReadRequiredInt64(known, 15, "releaseOffset");
            ValidateOffsetProducts(ratePermille, audioOffset, visualOffset, releaseOffset);

            long[]? windows = ReadOptionalWindows(known, 16, "windows");
            if (windows is null)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: windows (key 16) is required.");

            long[]? releaseWindows = ReadOptionalWindows(known, 25, "releaseWindows");
            if (releaseWindows is null)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: releaseWindows (key 25) is required.");

            int? rhythmJudgeLevel = null;
            if (ruleset is OrtrReplay.RulesetRhythmJudgeTyping or OrtrReplay.RulesetRhythmJudgeLanes)
            {
                ulong level = ReadRequiredUInt(known, 26, "level");
                if (level > int.MaxValue)
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: level (key 26) {level} is out of range.");
                rhythmJudgeLevel = (int)level;
                ValidateRhythmJudge(ruleset, rulesVersion, ratePermille, windows, releaseWindows, rhythmJudgeLevel);
            }
            else if (known.Remove(26, out var rawUnknownLevel))
            {
                unknownTopKeys[26] = rawUnknownLevel.ToArray();
            }

            if (!known.TryGetValue(17, out var eventsRaw))
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: replay.cbor is missing key 17 (events).");
            EnsureMapRoot(eventsRaw, "events (key 17)", "ERR_ORTR_FIELD_INVALID");

            if (known.TryGetValue(20, out var typingRaw))
                EnsureMapRoot(typingRaw, "typing (key 20)", "ERR_ORTR_FIELD_INVALID");
            if (known.TryGetValue(21, out var pausesRaw))
                EnsureMapRoot(pausesRaw, "pauses (key 21)", "ERR_ORTR_FIELD_INVALID");

            bool? storyboardVisuals = ReadOptionalBool(known, 22, "storyboardVisuals");
            ulong? rawKeyCountVal = ReadOptionalUInt(known, 23, "keyCount");
            ulong? rawScratchMaskVal = ReadOptionalUInt(known, 24, "scratchMask");

            int? keyCount = null;
            ulong? scratchMask = null;
            int? halves = null;
            OrtrLaneLayout? mapLayout = null;
            var unknownMapLayoutKeys = new Dictionary<ulong, byte[]>();
            List<CborRawEntry>? extraUnknownMapLayout = null;
            byte maxEventKey;

            bool isVsrgRuleset = ruleset is OrtrReplay.RulesetVsrgContinuous or OrtrReplay.RulesetVsrgTimedOd or OrtrReplay.RulesetRhythmJudgeLanes;
            if (isVsrgRuleset)
            {
                if (rawKeyCountVal is null || rawKeyCountVal.Value < KeymodeKey.MinVsrgKeyCount || rawKeyCountVal.Value > KeymodeKey.MaxVsrgKeyCount)
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: keyCount (key 23) is required for VSRG ruleset {ruleset} and must be {KeymodeKey.MinVsrgKeyCount}..{KeymodeKey.MaxVsrgKeyCount}.");
                keyCount = (int)rawKeyCountVal.Value;
                if (rawScratchMaskVal is ulong mask)
                {
                    ulong validMask = (1UL << keyCount.Value) - 1UL;
                    if ((mask & ~validMask) != 0UL)
                        throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: scratchMask (key 24) 0x{mask:X} has bits outside 0..{keyCount.Value - 1}.");
                    scratchMask = mask;
                }
                maxEventKey = (byte)(keyCount.Value - 1);

                if (known.ContainsKey(27))
                {
                    ulong stored = ReadRequiredUInt(known, 27, "halves");
                    if (stored is not (1 or 2) || (stored == 2 && !KeymodeKey.Double(keyCount.Value, scratchMask ?? 0UL).IsDouble))
                        throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: halves (key 27) {stored} does not fit {keyCount.Value} lanes.");
                    halves = (int)stored;
                }

                if (known.TryGetValue(34, out var mapLayoutRaw))
                    (mapLayout, unknownMapLayoutKeys, extraUnknownMapLayout) = ParseMapLayout(mapLayoutRaw);
            }
            else
            {
                if (ruleset is OrtrReplay.RulesetOpenRt or OrtrReplay.RulesetRhythmJudgeTyping)
                {
                    if (rawKeyCountVal is not null)
                        throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: keyCount (key 23) is only allowed for VSRG rulesets (2, 3 or 5).");
                    if (rawScratchMaskVal is not null)
                        throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: scratchMask (key 24) is only allowed for VSRG rulesets (2, 3 or 5).");
                    if (known.ContainsKey(27))
                        throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: halves (key 27) is only allowed for VSRG rulesets (2, 3 or 5).");
                    if (known.ContainsKey(34))
                        throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: mapLayout (key 34) is only allowed for VSRG rulesets (2, 3 or 5).");
                }
                else
                {
                    if (known.Remove(23, out var rawUkKc)) unknownTopKeys[23] = rawUkKc.ToArray();
                    if (known.Remove(24, out var rawUkSm)) unknownTopKeys[24] = rawUkSm.ToArray();
                    if (known.Remove(27, out var rawUkH)) unknownTopKeys[27] = rawUkH.ToArray();
                    if (known.Remove(34, out var rawUkMl)) unknownTopKeys[34] = rawUkMl.ToArray();
                }
                maxEventKey = (byte)(FormatKeys.KeyCount - 1);
            }

            long? firstTicks = null;
            if (known.ContainsKey(28))
            {
                firstTicks = ReadRequiredInt64(known, 28, "firstTime");
                ValidateTickRange(firstTicks.Value, "firstTime (key 28)", "ERR_ORTR_FIELD_INVALID");
            }

            string? sourceFileSha256 = ReadOptionalText(known, 29, "sourceFileSha256");
            if (sourceFileSha256 != null && !NotesIdentity.IsValidHex(sourceFileSha256))
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: sourceFileSha256 (key 29) must be 64 lowercase hex characters.");

            string? readingVersion = ReadOptionalText(known, 30, "readingVersion");
            string? sourceChart = ReadOptionalText(known, 31, "sourceChart");

            string? bmsMd5 = ReadOptionalText(known, 32, "bmsMd5");
            if (bmsMd5 != null && !ChartReading.IsValidMd5Hex(bmsMd5))
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: bmsMd5 (key 32) must be 32 lowercase hex characters.");

            string? profileId = ReadOptionalText(known, 33, "profileId");
            if (profileId != null && !SkinManager.IsValidProfileId(profileId))
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: profileId (key 33) must be 32 lowercase hex characters.");

            var warnings = new List<OrtrDiagnostic>();

            // Step 7: Events.
            var (events, unknownEventsKeys, extraUnknownEvents) = ParseEvents(eventsRaw, maxEventKey, warnings);

            // Step 8: Typing (when key 20 is present).
            var typing = new List<OrtrTypingInput>();
            var unknownTypingKeys = new Dictionary<ulong, byte[]>();
            List<CborRawEntry>? extraUnknownTyping = null;
            if (known.ContainsKey(20))
                (typing, unknownTypingKeys, extraUnknownTyping) = ParseTyping(typingRaw);

            // Step 9: Pauses (when key 21 is present).
            var pauses = new List<OrtrPause>();
            var unknownPausesKeys = new Dictionary<ulong, byte[]>();
            List<CborRawEntry>? extraUnknownPauses = null;
            if (known.ContainsKey(21))
                (pauses, unknownPausesKeys, extraUnknownPauses) = ParsePauses(pausesRaw, events.Count);

            // Step 10: Results (when key 18 is present).
            OrtrResults? results = known.TryGetValue(18, out var resultsRaw) ? ParseResults(resultsRaw) : null;

            // Key 4 of the results belongs to lane Rhythm Judge; under any other ruleset it stays an unknown key.
            if (ruleset == OrtrReplay.RulesetRhythmJudgeLanes && results != null
                && results.UnknownKeys.Remove(MineHitsResultKey, out byte[]? rawMineHits))
            {
                var mineReader = DeterministicCbor.CreateReader(rawMineHits, requireCanonical: false);
                if (mineReader.PeekState() != CborReaderState.UnsignedInteger)
                    throw new InvalidDataException("ERR_ORTR_RESULTS_INVALID: results.mineHits must be an unsigned integer.");
                results.MineHits = mineReader.ReadUInt64();
                ValidateMineHits(rulesVersion, results.MineHits.Value, events);
            }

            var replay = new OrtrReplay
            {
                Version = version,
                Origin = origin,
                ChartHash = chartHash,
                MapId = mapId,
                ChartId = chartId,
                ChartName = chartName,
                PlayedAtUnixSeconds = playedAt,
                GameVersion = gameVersion,
                Ruleset = ruleset,
                RulesVersion = rulesVersion,
                Mods = mods,
                RatePermille = ratePermille,
                AudioOffsetMs = audioOffset,
                VisualOffsetMs = visualOffset,
                ReleaseOffsetMs = releaseOffset,
                WindowsTicks = windows,
                ReleaseWindowsTicks = releaseWindows,
                RhythmJudgeLevel = rhythmJudgeLevel,
                Events = events,
                Results = results,
                Typing = typing,
                Pauses = pauses,
                StoryboardVisuals = storyboardVisuals,
                KeyCount = keyCount,
                ScratchMask = scratchMask,
                Halves = halves,
                FirstTicks = firstTicks,
                SourceFileSha256 = sourceFileSha256,
                ReadingVersion = readingVersion,
                SourceChart = sourceChart,
                BmsMd5 = bmsMd5,
                ProfileId = profileId,
                MapLayout = mapLayout,
                UnknownTopKeys = unknownTopKeys,
                ExtraUnknownTopEntries = extraUnknownTop,
                UnknownEventsKeys = unknownEventsKeys,
                ExtraUnknownEventsEntries = extraUnknownEvents,
                UnknownTypingKeys = unknownTypingKeys,
                ExtraUnknownTypingEntries = extraUnknownTyping,
                UnknownPausesKeys = unknownPausesKeys,
                ExtraUnknownPausesEntries = extraUnknownPauses,
                UnknownMapLayoutKeys = unknownMapLayoutKeys,
                ExtraUnknownMapLayoutEntries = extraUnknownMapLayout
            };

            return new OrtrReadResult(replay, verifiedHash, warnings, unknownTopKeys);
        }

        private static string ParseVersion(ReadOnlyMemory<byte> raw)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            var state = reader.PeekState();
            if (state == CborReaderState.StartArray)
                throw new InvalidDataException($"ERR_ORTR_VERSION_UNSUPPORTED: numbered replay format versions are not supported; expected '{Version}'.");
            if (state != CborReaderState.TextString)
                throw new InvalidDataException($"ERR_ORTR_VERSION_UNSUPPORTED: key 0 (version) must be a dated version string, found {state}.");
            string text;
            try
            {
                text = DeterministicCbor.ReadDefiniteTextString(reader, MaxTextBytes);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"ERR_ORTR_VERSION_UNSUPPORTED: key 0 (version): {ex.Message}", ex);
            }
            if (string.IsNullOrEmpty(text))
                throw new InvalidDataException("ERR_ORTR_VERSION_UNSUPPORTED: key 0 (version) cannot be empty.");
            return text;
        }

        private static (OrtrLaneLayout Layout, Dictionary<ulong, byte[]> UnknownKeys, List<CborRawEntry>? ExtraUnknown) ParseMapLayout(
            ReadOnlyMemory<byte> raw)
        {
            EnsureMapRoot(raw, "mapLayout (key 34)", "ERR_ORTR_FIELD_INVALID");
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            int count = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
            int? keyCount = null;
            ulong scratchMask = 0UL;
            bool twoHalves = false;
            var unknown = new Dictionary<ulong, byte[]>();
            List<CborRawEntry>? extraUnknown = null;

            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                {
                    ReadOnlyMemory<byte> rawKey = reader.ReadEncodedValue();
                    ReadOnlyMemory<byte> rawVal = reader.ReadEncodedValue();
                    (extraUnknown ??= new List<CborRawEntry>()).Add(new CborRawEntry(rawKey.ToArray(), rawVal.ToArray()));
                    continue;
                }
                ulong key = reader.ReadUInt64();
                switch (key)
                {
                    case 0:
                        if (reader.PeekState() != CborReaderState.UnsignedInteger)
                            throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: mapLayout.keyCount must be an unsigned integer.");
                        ulong kc = reader.ReadUInt64();
                        if (kc < KeymodeKey.MinVsrgKeyCount || kc > KeymodeKey.MaxVsrgKeyCount)
                            throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: mapLayout.keyCount must be {KeymodeKey.MinVsrgKeyCount}..{KeymodeKey.MaxVsrgKeyCount}, found {kc}.");
                        keyCount = (int)kc;
                        break;
                    case 1:
                        if (reader.PeekState() != CborReaderState.UnsignedInteger)
                            throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: mapLayout.scratchMask must be an unsigned integer.");
                        scratchMask = reader.ReadUInt64();
                        break;
                    case 2:
                        if (reader.PeekState() != CborReaderState.Boolean)
                            throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: mapLayout.twoHalves must be a boolean.");
                        twoHalves = reader.ReadBoolean();
                        break;
                    default:
                        unknown[key] = reader.ReadEncodedValue().ToArray();
                        break;
                }
            }
            reader.ReadEndMap();

            if (keyCount is not int resolvedKeyCount)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: mapLayout (key 34) is missing required key 0 (keyCount).");
            ulong validMask = (1UL << resolvedKeyCount) - 1UL;
            if ((scratchMask & ~validMask) != 0UL)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: mapLayout.scratchMask 0x{scratchMask:X} has bits outside 0..{resolvedKeyCount - 1}.");
            if (twoHalves && !KeymodeKey.Double(resolvedKeyCount, scratchMask).IsDouble)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: mapLayout.twoHalves does not fit {resolvedKeyCount} lanes with scratchMask 0x{scratchMask:X}.");

            return (new OrtrLaneLayout(resolvedKeyCount, scratchMask, twoHalves), unknown, extraUnknown);
        }

        private static void ValidateOffsetProducts(ulong ratePermille, long audioOffset, long visualOffset, long releaseOffset)
        {
            Int128 r10 = (Int128)ratePermille * 10;
            CheckSigned64Product((Int128)500 * r10, "500 * ratePermille * 10");
            CheckSigned64Product((Int128)audioOffset * r10, "audioOffset * ratePermille * 10");
            CheckSigned64Product((Int128)visualOffset * r10, "visualOffset * ratePermille * 10");
            CheckSigned64Product((Int128)releaseOffset * r10, "releaseOffset * ratePermille * 10");
            CheckSigned64Product(((Int128)audioOffset + releaseOffset) * r10, "(audioOffset + releaseOffset) * ratePermille * 10");
        }

        private static void CheckSigned64Product(Int128 value, string expression)
        {
            if (value < long.MinValue || value > long.MaxValue)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: {expression} overflows signed 64-bit integer.");
        }

        private static void EnsureMapRoot(ReadOnlyMemory<byte> raw, string name, string errorCode)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartMap)
                throw new InvalidDataException($"{errorCode}: {name} must be a CBOR map, found {reader.PeekState()}.");
        }

        private static ulong ReadRequiredUInt(Dictionary<int, ReadOnlyMemory<byte>> known, int key, string name)
        {
            if (!known.TryGetValue(key, out var raw))
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: replay.cbor is missing required key {key} ({name}).");
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.UnsignedInteger)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: {name} (key {key}) must be an unsigned integer.");
            return reader.ReadUInt64();
        }

        private static ulong? ReadOptionalUInt(Dictionary<int, ReadOnlyMemory<byte>> known, int key, string name)
        {
            if (!known.TryGetValue(key, out var raw))
                return null;
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.UnsignedInteger)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: {name} (key {key}) must be an unsigned integer.");
            return reader.ReadUInt64();
        }

        private static long ReadRequiredInt64(Dictionary<int, ReadOnlyMemory<byte>> known, int key, string name)
        {
            if (!known.TryGetValue(key, out var raw))
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: replay.cbor is missing required key {key} ({name}).");
            return ReadInt64Value(DeterministicCbor.CreateReader(raw, requireCanonical: false), $"{name} (key {key})", "ERR_ORTR_FIELD_INVALID");
        }

        private static long ReadInt64Value(CborReader reader, string name, string errorCode)
        {
            var state = reader.PeekState();
            if (state == CborReaderState.UnsignedInteger)
            {
                ulong u = reader.ReadUInt64();
                if (u > long.MaxValue)
                    throw new InvalidDataException($"{errorCode}: {name} overflows signed 64-bit integer.");
                return (long)u;
            }
            if (state == CborReaderState.NegativeInteger)
            {
                ulong neg = reader.ReadCborNegativeIntegerRepresentation();
                if (neg > (ulong)long.MaxValue)
                    throw new InvalidDataException($"{errorCode}: {name} overflows signed 64-bit integer.");
                return -1L - (long)neg;
            }
            throw new InvalidDataException($"{errorCode}: {name} must be a CBOR integer, found {state}.");
        }

        private static string ReadRequiredText(Dictionary<int, ReadOnlyMemory<byte>> known, int key, string name)
        {
            if (!known.TryGetValue(key, out var raw))
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: replay.cbor is missing required key {key} ({name}).");
            return ReadTextValue(DeterministicCbor.CreateReader(raw, requireCanonical: false), $"{name} (key {key})", "ERR_ORTR_FIELD_INVALID");
        }

        private static string? ReadOptionalText(Dictionary<int, ReadOnlyMemory<byte>> known, int key, string name) =>
            known.TryGetValue(key, out var raw)
                ? ReadTextValue(DeterministicCbor.CreateReader(raw, requireCanonical: false), $"{name} (key {key})", "ERR_ORTR_FIELD_INVALID")
                : null;

        private static string ReadTextValue(CborReader reader, string name, string errorCode)
        {
            if (reader.PeekState() != CborReaderState.TextString)
                throw new InvalidDataException($"{errorCode}: {name} must be a CBOR text string, found {reader.PeekState()}.");
            try
            {
                return DeterministicCbor.ReadDefiniteTextString(reader, MaxTextBytes);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"{errorCode}: {name}: {ex.Message}", ex);
            }
        }

        private static byte[]? ReadOptionalBytes(Dictionary<int, ReadOnlyMemory<byte>> known, int key, string name)
        {
            if (!known.TryGetValue(key, out var raw))
                return null;
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.ByteString)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: {name} (key {key}) must be a CBOR byte string.");
            return DeterministicCbor.ReadDefiniteByteString(reader);
        }

        private static bool? ReadOptionalBool(Dictionary<int, ReadOnlyMemory<byte>> known, int key, string name)
        {
            if (!known.TryGetValue(key, out var raw))
                return null;
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.Boolean)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: {name} (key {key}) must be a CBOR boolean.");
            return reader.ReadBoolean();
        }

        private static ulong? ReadOptionalPlayedAt(Dictionary<int, ReadOnlyMemory<byte>> known, int key)
        {
            if (!known.TryGetValue(key, out var raw))
                return null;
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.Tag)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: playedAt (key 7) must be CBOR tag 1 holding an unsigned integer.");
            if (reader.ReadTag() != CborTag.UnixTimeSeconds)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: playedAt (key 7) must use CBOR tag 1 (UnixTimeSeconds).");
            if (reader.PeekState() != CborReaderState.UnsignedInteger)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: playedAt (key 7) tag 1 value must be an unsigned integer, found {reader.PeekState()}.");
            return reader.ReadUInt64();
        }

        private static List<string> ReadRequiredTextArray(Dictionary<int, ReadOnlyMemory<byte>> known, int key, string name)
        {
            if (!known.TryGetValue(key, out var raw))
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: replay.cbor is missing required key {key} ({name}).");
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: {name} (key {key}) must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            var list = new List<string>(count);
            for (int i = 0; i < count; i++)
                list.Add(ReadTextValue(reader, $"{name}[{i}]", "ERR_ORTR_FIELD_INVALID"));
            reader.ReadEndArray();
            return list;
        }

        private static long[]? ReadOptionalWindows(Dictionary<int, ReadOnlyMemory<byte>> known, int key, string name)
        {
            if (!known.TryGetValue(key, out var raw))
                return null;
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: {name} (key {key}) must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count != 6)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: {name} (key {key}) must have 6 entries, found {count}.");

            var windows = new long[6];
            for (int i = 0; i < 6; i++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: {name}[{i}] must be an unsigned integer.");
                ulong val = reader.ReadUInt64();
                if (val > (ulong)MaxTimeMagnitudeTicks)
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: {name}[{i}] exceeds tick range.");
                windows[i] = (long)val;
                if (i > 0 && windows[i] < windows[i - 1])
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: {name} must be non-decreasing ({name}[{i}] < {name}[{i - 1}]).");
            }
            reader.ReadEndArray();
            return windows;
        }

        // What a Rhythm Judge replay must hold, when it is read and when it is written. A rules version this program does not know
        // may set other levels and windows, so only the presence of the three fields is asked of it.
        private static void ValidateRhythmJudge(
            ulong ruleset,
            string rulesVersion,
            ulong ratePermille,
            long[]? windows,
            long[]? releaseWindows,
            int? level)
        {
            if (windows is null)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: windows (key 16) is required when ruleset is {ruleset}.");
            if (releaseWindows is null)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: releaseWindows (key 25) is required when ruleset is {ruleset}.");
            if (level is not int rhythmJudgeLevel)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: level (key 26) is required when ruleset is {ruleset}.");
            if (rhythmJudgeLevel < 0)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: level (key 26) cannot be negative, found {rhythmJudgeLevel}.");
            if (!IsSupportedRulesVersion(ruleset, rulesVersion))
                return;

            if (!RhythmJudgeRules.IsValidLevel(rhythmJudgeLevel))
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: level (key 26) must be {RhythmJudgeRules.MinLevel}..{RhythmJudgeRules.MaxLevel}, found {rhythmJudgeLevel}.");
            if (ratePermille > int.MaxValue)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: ratePermille {ratePermille} is outside the range of ruleset {ruleset}.");

            if (!WindowsMatchExactly(windows, RhythmJudgeRules.PressWindows(rhythmJudgeLevel, (int)ratePermille)))
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: windows (key 16) are not those of level {rhythmJudgeLevel} at this speed.");
            if (!WindowsMatchExactly(releaseWindows, RhythmJudgeRules.ReleaseWindows(rhythmJudgeLevel, (int)ratePermille)))
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: releaseWindows (key 25) are not those of level {rhythmJudgeLevel} at this speed.");
        }

        // Under known lane Rhythm Judge rules a mine is hit by a press, so no replay holds more mine hits than presses.
        private static void ValidateMineHits(string rulesVersion, ulong mineHits, List<OrtrEvent>? events)
        {
            if (!IsSupportedRulesVersion(OrtrReplay.RulesetRhythmJudgeLanes, rulesVersion))
                return;

            ulong presses = 0;
            for (int i = 0; i < (events?.Count ?? 0); i++)
            {
                if (events![i].Kind == OrtrEventKind.Press) presses++;
            }
            if (mineHits > presses)
                throw new InvalidDataException($"ERR_ORTR_RESULTS_INVALID: results.mineHits {mineHits} is more than the {presses} presses of the replay.");
        }

        private static (List<OrtrEvent> Events, Dictionary<ulong, byte[]> UnknownKeys, List<CborRawEntry>? ExtraUnknown) ParseEvents(
            ReadOnlyMemory<byte> raw,
            byte maxEventKey,
            List<OrtrDiagnostic> warnings)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            int count = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
            long[]? times = null;
            byte[]? keys = null;
            byte[]? kinds = null;
            var unknown = new Dictionary<ulong, byte[]>();
            List<CborRawEntry>? extraUnknown = null;

            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                {
                    ReadOnlyMemory<byte> rawKey = reader.ReadEncodedValue();
                    ReadOnlyMemory<byte> rawVal = reader.ReadEncodedValue();
                    (extraUnknown ??= new List<CborRawEntry>()).Add(new CborRawEntry(rawKey.ToArray(), rawVal.ToArray()));
                    continue;
                }

                ulong key = reader.ReadUInt64();
                switch (key)
                {
                    case 0:
                        times = ReadDeltaTicksArray(reader, "events.times", MaxEvents, "ERR_ORTR_EVENTS_INVALID");
                        break;
                    case 1:
                        keys = ReadBoundedByteUIntArray(reader, "events.keys", MaxEvents, maxEventKey, "ERR_ORTR_EVENTS_INVALID");
                        break;
                    case 2:
                        kinds = ReadBoundedByteUIntArray(reader, "events.kinds", MaxEvents, 1, "ERR_ORTR_EVENTS_INVALID");
                        break;
                    default:
                        unknown[key] = reader.ReadEncodedValue().ToArray();
                        break;
                }
            }
            reader.ReadEndMap();

            if (times is null || keys is null || kinds is null)
                throw new InvalidDataException("ERR_ORTR_EVENTS_INVALID: events map must contain keys 0 (times), 1 (keys), and 2 (kinds).");
            if (times.Length != keys.Length || times.Length != kinds.Length)
                throw new InvalidDataException($"ERR_ORTR_EVENTS_INVALID: events columns have mismatched lengths ({times.Length}, {keys.Length}, {kinds.Length}).");

            var events = new List<OrtrEvent>(times.Length);
            Span<bool> keyDown = stackalloc bool[maxEventKey + 1];
            for (int i = 0; i < times.Length; i++)
            {
                byte k = keys[i];
                var kind = (OrtrEventKind)kinds[i];
                if (kind == OrtrEventKind.Press)
                {
                    if (keyDown[k])
                        warnings.Add(new OrtrDiagnostic("WARN_ORTR_DUPLICATE_KEY_STATE", $"events[{i}] presses key {k} while already down."));
                    keyDown[k] = true;
                }
                else
                {
                    if (!keyDown[k])
                        warnings.Add(new OrtrDiagnostic("WARN_ORTR_DUPLICATE_KEY_STATE", $"events[{i}] releases key {k} while already up."));
                    keyDown[k] = false;
                }
                events.Add(new OrtrEvent(times[i], k, kind));
            }

            return (events, unknown, extraUnknown);
        }

        private static long[] ReadDeltaTicksArray(CborReader reader, string name, int maxCount, string errorCode)
        {
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new InvalidDataException($"{errorCode}: {name} must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count > maxCount)
                throw new InvalidDataException($"{errorCode}: {name} length {count} exceeds limit {maxCount}.");

            var times = new long[count];
            Int128 cumulative = 0;
            for (int i = 0; i < count; i++)
            {
                if (i == 0)
                {
                    long first = ReadInt64Value(reader, $"{name}[0]", errorCode);
                    if (first < -MaxTimeMagnitudeTicks || first > MaxTimeMagnitudeTicks)
                        throw new InvalidDataException($"{errorCode}: {name}[0] exceeds allowed tick range +/-{MaxTimeMagnitudeTicks}.");
                    cumulative = first;
                }
                else
                {
                    if (reader.PeekState() != CborReaderState.UnsignedInteger)
                        throw new InvalidDataException($"{errorCode}: {name}[{i}] delta must be a non-negative integer.");
                    ulong delta = reader.ReadUInt64();
                    cumulative += delta;
                    if (cumulative < -MaxTimeMagnitudeTicks || cumulative > MaxTimeMagnitudeTicks)
                        throw new InvalidDataException($"{errorCode}: {name}[{i}] cumulative time exceeds allowed tick range +/-{MaxTimeMagnitudeTicks}.");
                }
                times[i] = (long)cumulative;
            }
            reader.ReadEndArray();
            return times;
        }

        private static (List<OrtrTypingInput> Typing, Dictionary<ulong, byte[]> UnknownKeys, List<CborRawEntry>? ExtraUnknown) ParseTyping(
            ReadOnlyMemory<byte> raw)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            int count = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
            long[]? times = null;
            byte[]? kinds = null;
            ulong[]? chars = null;
            var unknown = new Dictionary<ulong, byte[]>();
            List<CborRawEntry>? extraUnknown = null;

            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                {
                    ReadOnlyMemory<byte> rawKey = reader.ReadEncodedValue();
                    ReadOnlyMemory<byte> rawVal = reader.ReadEncodedValue();
                    (extraUnknown ??= new List<CborRawEntry>()).Add(new CborRawEntry(rawKey.ToArray(), rawVal.ToArray()));
                    continue;
                }

                ulong key = reader.ReadUInt64();
                switch (key)
                {
                    case 0:
                        times = ReadDeltaTicksArray(reader, "typing.times", MaxTypingInputs, "ERR_ORTR_TYPING_INVALID");
                        break;
                    case 1:
                        kinds = ReadBoundedByteUIntArray(reader, "typing.kinds", MaxTypingInputs, 2, "ERR_ORTR_TYPING_INVALID");
                        break;
                    case 2:
                        chars = ReadUIntArray(reader, "typing.chars", MaxTypingInputs, "ERR_ORTR_TYPING_INVALID");
                        break;
                    default:
                        unknown[key] = reader.ReadEncodedValue().ToArray();
                        break;
                }
            }
            reader.ReadEndMap();

            if (times is null || kinds is null || chars is null)
                throw new InvalidDataException("ERR_ORTR_TYPING_INVALID: typing map must contain keys 0 (times), 1 (kinds), and 2 (chars).");
            if (times.Length == 0)
                throw new InvalidDataException("ERR_ORTR_TYPING_INVALID: typing columns must be non-empty when key 20 is present.");
            if (times.Length != kinds.Length || times.Length != chars.Length)
                throw new InvalidDataException($"ERR_ORTR_TYPING_INVALID: typing columns have mismatched lengths ({times.Length}, {kinds.Length}, {chars.Length}).");

            var list = new List<OrtrTypingInput>(times.Length);
            for (int i = 0; i < times.Length; i++)
            {
                var kind = (OrtrTypingKind)kinds[i];
                ulong scalar = chars[i];
                if (kind == OrtrTypingKind.Char)
                {
                    if (scalar > 0x10FFFF || !Rune.IsValid((int)scalar))
                        throw new InvalidDataException($"ERR_ORTR_TYPING_INVALID: typing.chars[{i}] value 0x{scalar:X} is not a valid Unicode scalar value.");
                    list.Add(new OrtrTypingInput(times[i], kind, (int)scalar));
                }
                else
                {
                    if (scalar != 0)
                        throw new InvalidDataException($"ERR_ORTR_TYPING_INVALID: typing.chars[{i}] must be 0 when kind is {(byte)kind}.");
                    list.Add(new OrtrTypingInput(times[i], kind, 0));
                }
            }

            return (list, unknown, extraUnknown);
        }

        private static byte[] ReadBoundedByteUIntArray(CborReader reader, string name, int maxCount, byte maxValue, string errorCode)
        {
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new InvalidDataException($"{errorCode}: {name} must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count > maxCount)
                throw new InvalidDataException($"{errorCode}: {name} length {count} exceeds limit {maxCount}.");
            var result = new byte[count];
            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                    throw new InvalidDataException($"{errorCode}: {name}[{i}] must be an unsigned integer.");
                ulong val = reader.ReadUInt64();
                if (val > maxValue)
                    throw new InvalidDataException($"{errorCode}: {name}[{i}] value {val} exceeds allowed maximum {maxValue}.");
                result[i] = (byte)val;
            }
            reader.ReadEndArray();
            return result;
        }

        private static (List<OrtrPause> Pauses, Dictionary<ulong, byte[]> UnknownKeys, List<CborRawEntry>? ExtraUnknown) ParsePauses(
            ReadOnlyMemory<byte> raw,
            int eventCount)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            int count = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
            long[]? times = null;
            ulong[]? durations = null;
            ulong[]? startEvents = null;
            ulong[]? endEvents = null;
            var unknown = new Dictionary<ulong, byte[]>();
            List<CborRawEntry>? extraUnknown = null;

            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                {
                    ReadOnlyMemory<byte> rawKey = reader.ReadEncodedValue();
                    ReadOnlyMemory<byte> rawVal = reader.ReadEncodedValue();
                    (extraUnknown ??= new List<CborRawEntry>()).Add(new CborRawEntry(rawKey.ToArray(), rawVal.ToArray()));
                    continue;
                }

                ulong key = reader.ReadUInt64();
                switch (key)
                {
                    case 0:
                        times = ReadDeltaTicksArray(reader, "pauses.times", MaxPauses, "ERR_ORTR_PAUSES_INVALID");
                        break;
                    case 1:
                        durations = ReadUIntArray(reader, "pauses.durationsMs", MaxPauses, "ERR_ORTR_PAUSES_INVALID");
                        break;
                    case 2:
                        startEvents = ReadUIntArray(reader, "pauses.startEvents", MaxPauses, "ERR_ORTR_PAUSES_INVALID");
                        break;
                    case 3:
                        endEvents = ReadUIntArray(reader, "pauses.endEvents", MaxPauses, "ERR_ORTR_PAUSES_INVALID");
                        break;
                    default:
                        unknown[key] = reader.ReadEncodedValue().ToArray();
                        break;
                }
            }
            reader.ReadEndMap();

            if (times is null || durations is null || startEvents is null || endEvents is null)
                throw new InvalidDataException("ERR_ORTR_PAUSES_INVALID: pauses map must contain keys 0 (times), 1 (durationsMs), 2 (startEvents), and 3 (endEvents).");
            if (times.Length == 0)
                throw new InvalidDataException("ERR_ORTR_PAUSES_INVALID: pauses columns must be non-empty when key 21 is present.");
            if (times.Length != durations.Length || times.Length != startEvents.Length || times.Length != endEvents.Length)
                throw new InvalidDataException("ERR_ORTR_PAUSES_INVALID: pauses columns have mismatched lengths.");

            var pauses = new List<OrtrPause>(times.Length);
            ulong prevEnd = 0;
            for (int i = 0; i < times.Length; i++)
            {
                ulong start = startEvents[i];
                ulong end = endEvents[i];
                if (start > end || end > (ulong)eventCount)
                    throw new InvalidDataException($"ERR_ORTR_PAUSES_INVALID: pauses[{i}] event slice [{start}, {end}) is outside [0, {eventCount}].");
                if (i > 0 && start < prevEnd)
                    throw new InvalidDataException($"ERR_ORTR_PAUSES_INVALID: pauses[{i}] startEvents {start} overlaps previous endEvents {prevEnd}.");
                prevEnd = end;
                pauses.Add(new OrtrPause(times[i], durations[i], (int)start, (int)end));
            }

            return (pauses, unknown, extraUnknown);
        }

        private static ulong[] ReadUIntArray(CborReader reader, string name, int maxCount, string errorCode)
        {
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new InvalidDataException($"{errorCode}: {name} must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count > maxCount)
                throw new InvalidDataException($"{errorCode}: {name} length {count} exceeds limit {maxCount}.");
            var values = new ulong[count];
            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                    throw new InvalidDataException($"{errorCode}: {name}[{i}] must be an unsigned integer.");
                values[i] = reader.ReadUInt64();
            }
            reader.ReadEndArray();
            return values;
        }

        private static ulong[] ReadFixedUIntArray(CborReader reader, int expectedLength, string name, string errorCode)
        {
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new InvalidDataException($"{errorCode}: {name} must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count != expectedLength)
                throw new InvalidDataException($"{errorCode}: {name} must have {expectedLength} entries, found {count}.");
            var values = new ulong[expectedLength];
            for (int i = 0; i < expectedLength; i++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                    throw new InvalidDataException($"{errorCode}: {name}[{i}] must be an unsigned integer.");
                values[i] = reader.ReadUInt64();
            }
            reader.ReadEndArray();
            return values;
        }

        private static OrtrResults ParseResults(ReadOnlyMemory<byte> raw)
        {
            EnsureMapRoot(raw, "results (key 18)", "ERR_ORTR_RESULTS_INVALID");
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            int count = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);

            var results = new OrtrResults();
            bool hasCounts = false;
            bool hasScore = false;
            bool hasAccuracy = false;
            bool hasMaxCombo = false;

            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                {
                    ReadOnlyMemory<byte> rawKey = reader.ReadEncodedValue();
                    ReadOnlyMemory<byte> rawVal = reader.ReadEncodedValue();
                    (results.ExtraUnknownEntries ??= new List<CborRawEntry>()).Add(new CborRawEntry(rawKey.ToArray(), rawVal.ToArray()));
                    continue;
                }

                ulong key = reader.ReadUInt64();
                switch (key)
                {
                    case 0:
                        results.Counts = ReadFixedUIntArray(reader, 6, "results.counts", "ERR_ORTR_RESULTS_INVALID");
                        hasCounts = true;
                        break;
                    case 1:
                        if (reader.PeekState() != CborReaderState.UnsignedInteger)
                            throw new InvalidDataException("ERR_ORTR_RESULTS_INVALID: results.score must be an unsigned integer.");
                        results.Score = reader.ReadUInt64();
                        hasScore = true;
                        break;
                    case 2:
                        if (reader.PeekState() != CborReaderState.UnsignedInteger)
                            throw new InvalidDataException("ERR_ORTR_RESULTS_INVALID: results.accuracy must be an unsigned integer.");
                        results.Accuracy = reader.ReadUInt64();
                        hasAccuracy = true;
                        break;
                    case 3:
                        if (reader.PeekState() != CborReaderState.UnsignedInteger)
                            throw new InvalidDataException("ERR_ORTR_RESULTS_INVALID: results.maxCombo must be an unsigned integer.");
                        results.MaxCombo = reader.ReadUInt64();
                        hasMaxCombo = true;
                        break;
                    default:
                        results.UnknownKeys[key] = reader.ReadEncodedValue().ToArray();
                        break;
                }
            }
            reader.ReadEndMap();

            if (!hasCounts || !hasScore || !hasAccuracy || !hasMaxCombo)
                throw new InvalidDataException("ERR_ORTR_RESULTS_INVALID: results map must contain keys 0 (counts), 1 (score), 2 (accuracy), and 3 (maxCombo).");

            return results;
        }

        /// <summary>
        /// Validates and encodes <paramref name="replay"/> into canonical deterministic <c>replay.cbor</c> bytes,
        /// omitting empty optional fields and preserving unknown CBOR keys.
        /// </summary>
        public static byte[] EncodeReplayCbor(OrtrReplay replay)
        {
            ArgumentNullException.ThrowIfNull(replay);
            ValidateForWrite(replay);

            bool isVsrg = replay.IsVsrgRuleset;
            var fields = new List<(ulong Key, Action<CborWriter> WriteValue)>(32)
            {
                (0, w => w.WriteTextString(replay.Version)),
                (1, w => w.WriteUInt64(replay.Origin)),
                (2, w => w.WriteByteString(replay.ChartHash!)),
                (8, w => w.WriteTextString(replay.GameVersion)),
                (9, w => w.WriteUInt64(replay.Ruleset)),
                (10, w => w.WriteTextString(replay.RulesVersion)),
                (11, w => WriteStringArray(w, replay.Mods)),
                (12, w => w.WriteUInt64(replay.RatePermille)),
                (13, w => w.WriteInt64(replay.AudioOffsetMs)),
                (14, w => w.WriteInt64(replay.VisualOffsetMs)),
                (15, w => w.WriteInt64(replay.ReleaseOffsetMs)),
                (16, w => WriteWindowsArray(w, replay.WindowsTicks!)),
                (17, w => WriteEventsMap(w, replay)),
                (25, w => WriteWindowsArray(w, replay.ReleaseWindowsTicks!))
            };

            AddOptionalText(fields, 3, replay.MapId, "mapId");
            AddOptionalText(fields, 4, replay.ChartId, "chartId");
            AddOptionalText(fields, 5, replay.ChartName, "chartName");
            if (replay.PlayedAtUnixSeconds is ulong playedAt)
            {
                fields.Add((7, w =>
                {
                    w.WriteTag(CborTag.UnixTimeSeconds);
                    w.WriteUInt64(playedAt);
                }));
            }
            if (replay.Results != null)
                fields.Add((18, w => WriteResultsMap(w, replay.Results)));
            if (replay.Typing is { Count: > 0 })
                fields.Add((20, w => WriteTypingMap(w, replay)));
            if (replay.Pauses is { Count: > 0 })
                fields.Add((21, w => WritePausesMap(w, replay)));
            if (replay.StoryboardVisuals is bool sb)
                fields.Add((22, w => w.WriteBoolean(sb)));
            if (isVsrg)
            {
                ulong kc = (ulong)replay.KeyCount!.Value;
                fields.Add((23, w => w.WriteUInt64(kc)));
                if (replay.ScratchMask is ulong mask && mask != 0UL)
                    fields.Add((24, w => w.WriteUInt64(mask)));
                if (replay.Halves is int halves)
                    fields.Add((27, w => w.WriteUInt64((ulong)halves)));
                if (replay.MapLayout is OrtrLaneLayout mapLayout)
                    fields.Add((34, w => WriteMapLayout(w, mapLayout, replay)));
            }
            if (replay.IsRhythmJudgeRuleset)
            {
                ulong level = (ulong)replay.RhythmJudgeLevel!.Value;
                fields.Add((26, w => w.WriteUInt64(level)));
            }

            if (replay.FirstTicks is long firstTicks)
                fields.Add((28, w => w.WriteInt64(firstTicks)));
            AddOptionalText(fields, 29, replay.SourceFileSha256, "sourceFileSha256");
            AddOptionalText(fields, 30, replay.ReadingVersion, "readingVersion");
            AddOptionalText(fields, 31, replay.SourceChart, "sourceChart");
            AddOptionalText(fields, 32, replay.BmsMd5, "bmsMd5");
            AddOptionalText(fields, 33, replay.ProfileId, "profileId");

            byte[] encoded = DeterministicCbor.Encode(w =>
                DeterministicCbor.WriteSortedUIntMap(w, fields, ToReadOnlyMemoryMap(replay.UnknownTopKeys), replay.ExtraUnknownTopEntries));

            if (encoded.Length > MaxReplayCborBytes)
                throw new InvalidDataException($"ERR_ORTR_PACKAGE_INVALID: encoded {ReplayEntryName} size {encoded.Length} exceeds {MaxReplayCborBytes} bytes.");

            return encoded;
        }

        /// <summary>
        /// Writes <paramref name="replay"/> atomically to <paramref name="outputPath"/> as an <c>.ortr</c> package
        /// containing <c>replay.cbor</c> and <c>replay.sha256</c> (no trailing LF). When <paramref name="preserveEntries"/>
        /// is provided, its untouched entries are preserved and saved atomically.
        /// </summary>
        public static void Write(string outputPath, OrtrReplay replay, PackageArchive? preserveEntries = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
            ArgumentNullException.ThrowIfNull(replay);

            byte[] replayCbor = EncodeReplayCbor(replay);
            string hashHex = ComputeReplaySha256(replayCbor);

            if (preserveEntries != null)
            {
                preserveEntries.SetEntry(ReplayEntryName, replayCbor, CompressionLevel.Optimal);
                preserveEntries.SetText(HashEntryName, hashHex, CompressionLevel.NoCompression);
                preserveEntries.Save(outputPath);
                return;
            }

            using var archive = PackageArchive.Create();
            archive.SetEntry(ReplayEntryName, replayCbor, CompressionLevel.Optimal);
            archive.SetText(HashEntryName, hashHex, CompressionLevel.NoCompression);
            archive.Save(outputPath);
        }

        /// <summary>Writes <paramref name="replay"/> to <paramref name="destination"/> as an <c>.ortr</c> package.</summary>
        public static void Write(Stream destination, OrtrReplay replay, PackageArchive? preserveEntries = null)
        {
            ArgumentNullException.ThrowIfNull(destination);
            ArgumentNullException.ThrowIfNull(replay);

            byte[] replayCbor = EncodeReplayCbor(replay);
            string hashHex = ComputeReplaySha256(replayCbor);

            if (preserveEntries != null)
            {
                preserveEntries.SetEntry(ReplayEntryName, replayCbor, CompressionLevel.Optimal);
                preserveEntries.SetText(HashEntryName, hashHex, CompressionLevel.NoCompression);
                preserveEntries.Save(destination);
                return;
            }

            using var archive = PackageArchive.Create();
            archive.SetEntry(ReplayEntryName, replayCbor, CompressionLevel.Optimal);
            archive.SetText(HashEntryName, hashHex, CompressionLevel.NoCompression);
            archive.Save(destination);
        }

        private static void ValidateForWrite(OrtrReplay replay)
        {
            if (!string.Equals(replay.Version, Version, StringComparison.Ordinal))
                throw new InvalidDataException($"ERR_ORTR_VERSION_UNSUPPORTED: replay format version '{replay.Version}' is not supported; expected '{Version}'.");
            if (replay.Origin != OrtrReplay.OriginOpenRt)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: origin must be 0, found {replay.Origin}.");
            if (replay.ChartHash is null)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: chartHash is required.");
            if (replay.ChartHash.Length != NotesIdentity.DigestByteLength)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: chartHash must be {NotesIdentity.DigestByteLength} bytes.");
            if (replay.GameVersion is null)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: gameVersion cannot be null.");
            ValidateTextForWrite(replay.GameVersion, "gameVersion");
            if (string.IsNullOrWhiteSpace(replay.RulesVersion))
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: rulesVersion cannot be empty.");
            ValidateTextForWrite(replay.RulesVersion, "rulesVersion");
            if (replay.RatePermille == 0)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: ratePermille must be greater than 0.");
            ValidateOffsetProducts(replay.RatePermille, replay.AudioOffsetMs, replay.VisualOffsetMs, replay.ReleaseOffsetMs);

            if (replay.Mods is null)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: mods cannot be null.");
            for (int i = 0; i < replay.Mods.Count; i++)
                ValidateTextForWrite(replay.Mods[i] ?? throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: mods[{i}] cannot be null."), $"mods[{i}]");

            if (replay.WindowsTicks is null)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: windows (key 16) is required.");
            if (replay.ReleaseWindowsTicks is null)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: releaseWindows (key 25) is required.");
            ValidateWindowsForWrite(replay.WindowsTicks, "windows");
            ValidateWindowsForWrite(replay.ReleaseWindowsTicks, "releaseWindows");
            if (replay.IsRhythmJudgeRuleset)
                ValidateRhythmJudge(replay.Ruleset, replay.RulesVersion, replay.RatePermille, replay.WindowsTicks, replay.ReleaseWindowsTicks, replay.RhythmJudgeLevel);
            else if (replay.RhythmJudgeLevel != null)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: level is only allowed for Rhythm Judge rulesets (4 or 5).");

            if (replay.Results?.MineHits is ulong mineHits)
            {
                if (replay.Ruleset != OrtrReplay.RulesetRhythmJudgeLanes)
                    throw new InvalidDataException("ERR_ORTR_RESULTS_INVALID: results.mineHits is only allowed for ruleset 5.");
                ValidateMineHits(replay.RulesVersion, mineHits, replay.Events);
            }

            if (replay.IsVsrgRuleset)
            {
                if (replay.KeyCount is not int kc || !FormatKeys.IsValidVsrgKeyCount(kc))
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: keyCount is required for VSRG ruleset {replay.Ruleset} and must be {KeymodeKey.MinVsrgKeyCount}..{KeymodeKey.MaxVsrgKeyCount}.");
                if (replay.ScratchMask is ulong mask)
                {
                    ulong validMask = (1UL << kc) - 1UL;
                    if ((mask & ~validMask) != 0UL)
                        throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: scratchMask 0x{mask:X} has bits outside 0..{kc - 1}.");
                }
                if (replay.Halves is int halves
                    && (halves is not (1 or 2) || (halves == 2 && !KeymodeKey.Double(kc, replay.ScratchMask ?? 0UL).IsDouble)))
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: halves {halves} does not fit {kc} lanes.");
                if (replay.MapLayout is OrtrLaneLayout mapLayout)
                {
                    if (!FormatKeys.IsValidVsrgKeyCount(mapLayout.KeyCount))
                        throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: mapLayout.keyCount must be {KeymodeKey.MinVsrgKeyCount}..{KeymodeKey.MaxVsrgKeyCount}.");
                    ulong validMapMask = (1UL << mapLayout.KeyCount) - 1UL;
                    if ((mapLayout.ScratchMask & ~validMapMask) != 0UL)
                        throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: mapLayout.scratchMask 0x{mapLayout.ScratchMask:X} has bits outside 0..{mapLayout.KeyCount - 1}.");
                    if (mapLayout.TwoHalves && !KeymodeKey.Double(mapLayout.KeyCount, mapLayout.ScratchMask).IsDouble)
                        throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: mapLayout.twoHalves does not fit {mapLayout.KeyCount} lanes with scratchMask 0x{mapLayout.ScratchMask:X}.");
                }
            }
            else if (replay.Ruleset is OrtrReplay.RulesetOpenRt or OrtrReplay.RulesetRhythmJudgeTyping)
            {
                if (replay.KeyCount is not null)
                    throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: keyCount is only allowed for VSRG rulesets (2, 3 or 5).");
                if (replay.ScratchMask is ulong mask && mask != 0UL)
                    throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: scratchMask is only allowed for VSRG rulesets (2, 3 or 5).");
                if (replay.Halves is not null)
                    throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: halves is only allowed for VSRG rulesets (2, 3 or 5).");
                if (replay.MapLayout is not null)
                    throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: mapLayout is only allowed for VSRG rulesets (2, 3 or 5).");
            }
            if (replay.FirstTicks is long firstTicks)
                ValidateTickRange(firstTicks, "firstTime", "ERR_ORTR_FIELD_INVALID");
            if (!string.IsNullOrEmpty(replay.SourceFileSha256) && !NotesIdentity.IsValidHex(replay.SourceFileSha256))
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: sourceFileSha256 must be 64 lowercase hexadecimal characters.");
            if (!string.IsNullOrEmpty(replay.BmsMd5) && !ChartReading.IsValidMd5Hex(replay.BmsMd5))
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: bmsMd5 must be 32 lowercase hexadecimal characters.");
            if (!string.IsNullOrEmpty(replay.ProfileId) && !SkinManager.IsValidProfileId(replay.ProfileId))
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: profileId must be 32 lowercase hexadecimal characters.");
            if (replay.Events is null)
                throw new InvalidDataException("ERR_ORTR_EVENTS_INVALID: events cannot be null.");
        }

        private static void ValidateWindowsForWrite(long[]? windows, string name)
        {
            if (windows is null)
                return;
            if (windows.Length != 6)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: {name} must have 6 entries, found {windows.Length}.");
            for (int i = 0; i < 6; i++)
            {
                if (windows[i] < 0 || windows[i] > MaxTimeMagnitudeTicks)
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: {name}[{i}] must be in 0..{MaxTimeMagnitudeTicks}.");
                if (i > 0 && windows[i] < windows[i - 1])
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: {name} must be non-decreasing.");
            }
        }

        private static void AddOptionalText(List<(ulong Key, Action<CborWriter> WriteValue)> fields, ulong key, string? value, string name)
        {
            if (string.IsNullOrEmpty(value))
                return;
            ValidateTextForWrite(value, name);
            fields.Add((key, w => w.WriteTextString(value)));
        }

        private static void ValidateTextForWrite(string value, string name)
        {
            if (Encoding.UTF8.GetByteCount(value) > MaxTextBytes)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: {name} exceeds {MaxTextBytes} UTF-8 bytes.");
        }

        private static void ValidateTickRange(long ticks, string name, string errorCode)
        {
            if (ticks < -MaxTimeMagnitudeTicks || ticks > MaxTimeMagnitudeTicks)
                throw new InvalidDataException($"{errorCode}: {name} exceeds allowed tick range +/-{MaxTimeMagnitudeTicks}.");
        }

        private static IReadOnlyDictionary<ulong, ReadOnlyMemory<byte>>? ToReadOnlyMemoryMap(Dictionary<ulong, byte[]>? source)
        {
            if (source is null || source.Count == 0)
                return null;
            var map = new Dictionary<ulong, ReadOnlyMemory<byte>>(source.Count);
            foreach (var (k, v) in source)
                map[k] = v;
            return map;
        }

        private static void WriteStringArray(CborWriter w, List<string> values)
        {
            w.WriteStartArray(values.Count);
            for (int i = 0; i < values.Count; i++)
                w.WriteTextString(values[i]);
            w.WriteEndArray();
        }

        private static void WriteWindowsArray(CborWriter w, long[] windows)
        {
            w.WriteStartArray(6);
            for (int i = 0; i < 6; i++)
                w.WriteUInt64((ulong)windows[i]);
            w.WriteEndArray();
        }

        private static void WriteEventsMap(CborWriter w, OrtrReplay replay)
        {
            var events = replay.Events;
            if (events.Count > MaxEvents)
                throw new InvalidDataException($"ERR_ORTR_EVENTS_INVALID: event count {events.Count} exceeds limit {MaxEvents}.");

            int maxKey = replay.IsVsrgRuleset ? replay.KeyCount!.Value - 1 : FormatKeys.KeyCount - 1;
            for (int i = 0; i < events.Count; i++)
            {
                var ev = events[i];
                ValidateTickRange(ev.TimeTicks, $"events[{i}].time", "ERR_ORTR_EVENTS_INVALID");
                if (i > 0 && ev.TimeTicks < events[i - 1].TimeTicks)
                    throw new InvalidDataException($"ERR_ORTR_EVENTS_INVALID: events[{i}].time precedes previous event.");
                if (ev.Key > maxKey)
                    throw new InvalidDataException($"ERR_ORTR_EVENTS_INVALID: events[{i}].key {ev.Key} must be 0..{maxKey}.");
                if (ev.Kind is not (OrtrEventKind.Press or OrtrEventKind.Release))
                    throw new InvalidDataException($"ERR_ORTR_EVENTS_INVALID: events[{i}].kind {(byte)ev.Kind} must be 0 or 1.");
            }

            var fields = new List<(ulong Key, Action<CborWriter> WriteValue)>(3)
            {
                (0, cw =>
                {
                    cw.WriteStartArray(events.Count);
                    for (int i = 0; i < events.Count; i++)
                    {
                        if (i == 0)
                            cw.WriteInt64(events[0].TimeTicks);
                        else
                            cw.WriteUInt64((ulong)((Int128)events[i].TimeTicks - events[i - 1].TimeTicks));
                    }
                    cw.WriteEndArray();
                }),
                (1, cw =>
                {
                    cw.WriteStartArray(events.Count);
                    for (int i = 0; i < events.Count; i++)
                        cw.WriteUInt64(events[i].Key);
                    cw.WriteEndArray();
                }),
                (2, cw =>
                {
                    cw.WriteStartArray(events.Count);
                    for (int i = 0; i < events.Count; i++)
                        cw.WriteUInt64((byte)events[i].Kind);
                    cw.WriteEndArray();
                })
            };

            DeterministicCbor.WriteSortedUIntMap(w, fields, ToReadOnlyMemoryMap(replay.UnknownEventsKeys), replay.ExtraUnknownEventsEntries);
        }

        private static void WriteResultsMap(CborWriter w, OrtrResults results)
        {
            if (results.Counts is not { Length: 6 })
                throw new InvalidDataException("ERR_ORTR_RESULTS_INVALID: results.counts must have 6 entries.");

            var fields = new List<(ulong Key, Action<CborWriter> WriteValue)>(4)
            {
                (0, cw =>
                {
                    cw.WriteStartArray(6);
                    for (int i = 0; i < 6; i++)
                        cw.WriteUInt64(results.Counts[i]);
                    cw.WriteEndArray();
                }),
                (1, cw => cw.WriteUInt64(results.Score)),
                (2, cw => cw.WriteUInt64(results.Accuracy)),
                (3, cw => cw.WriteUInt64(results.MaxCombo))
            };
            if (results.MineHits is ulong mineHits)
                fields.Add((MineHitsResultKey, cw => cw.WriteUInt64(mineHits)));

            DeterministicCbor.WriteSortedUIntMap(w, fields, ToReadOnlyMemoryMap(results.UnknownKeys), results.ExtraUnknownEntries);
        }

        private static void WriteMapLayout(CborWriter w, OrtrLaneLayout layout, OrtrReplay replay)
        {
            var fields = new List<(ulong Key, Action<CborWriter> WriteValue)>(3)
            {
                (0, cw => cw.WriteUInt64((ulong)layout.KeyCount))
            };
            if (layout.ScratchMask != 0UL)
                fields.Add((1, cw => cw.WriteUInt64(layout.ScratchMask)));
            if (layout.TwoHalves)
                fields.Add((2, cw => cw.WriteBoolean(true)));
            DeterministicCbor.WriteSortedUIntMap(w, fields, ToReadOnlyMemoryMap(replay.UnknownMapLayoutKeys), replay.ExtraUnknownMapLayoutEntries);
        }

        private static void WriteTypingMap(CborWriter w, OrtrReplay replay)
        {
            var typing = replay.Typing;
            if (typing.Count > MaxTypingInputs)
                throw new InvalidDataException($"ERR_ORTR_TYPING_INVALID: typing count {typing.Count} exceeds limit {MaxTypingInputs}.");

            for (int i = 0; i < typing.Count; i++)
            {
                var t = typing[i];
                ValidateTickRange(t.TimeTicks, $"typing[{i}].time", "ERR_ORTR_TYPING_INVALID");
                if (i > 0 && t.TimeTicks < typing[i - 1].TimeTicks)
                    throw new InvalidDataException($"ERR_ORTR_TYPING_INVALID: typing[{i}].time precedes previous typing input.");
                if (t.Kind == OrtrTypingKind.Char)
                {
                    if (!Rune.IsValid(t.CharScalar))
                        throw new InvalidDataException($"ERR_ORTR_TYPING_INVALID: typing[{i}].char 0x{t.CharScalar:X} is not a valid Unicode scalar value.");
                }
                else if (t.Kind is OrtrTypingKind.Backspace or OrtrTypingKind.FreeToggle)
                {
                    if (t.CharScalar != 0)
                        throw new InvalidDataException($"ERR_ORTR_TYPING_INVALID: typing[{i}].char must be 0 when kind is {(byte)t.Kind}.");
                }
                else
                {
                    throw new InvalidDataException($"ERR_ORTR_TYPING_INVALID: typing[{i}].kind {(byte)t.Kind} must be 0, 1, or 2.");
                }
            }

            var fields = new List<(ulong Key, Action<CborWriter> WriteValue)>(3)
            {
                (0, cw =>
                {
                    cw.WriteStartArray(typing.Count);
                    for (int i = 0; i < typing.Count; i++)
                    {
                        if (i == 0) cw.WriteInt64(typing[0].TimeTicks);
                        else cw.WriteUInt64((ulong)((Int128)typing[i].TimeTicks - typing[i - 1].TimeTicks));
                    }
                    cw.WriteEndArray();
                }),
                (1, cw =>
                {
                    cw.WriteStartArray(typing.Count);
                    for (int i = 0; i < typing.Count; i++) cw.WriteUInt64((byte)typing[i].Kind);
                    cw.WriteEndArray();
                }),
                (2, cw =>
                {
                    cw.WriteStartArray(typing.Count);
                    for (int i = 0; i < typing.Count; i++) cw.WriteUInt64((ulong)(uint)typing[i].CharScalar);
                    cw.WriteEndArray();
                })
            };

            DeterministicCbor.WriteSortedUIntMap(w, fields, ToReadOnlyMemoryMap(replay.UnknownTypingKeys), replay.ExtraUnknownTypingEntries);
        }

        private static void WritePausesMap(CborWriter w, OrtrReplay replay)
        {
            var pauses = replay.Pauses;
            if (pauses.Count > MaxPauses)
                throw new InvalidDataException($"ERR_ORTR_PAUSES_INVALID: pause count {pauses.Count} exceeds limit {MaxPauses}.");

            int eventCount = replay.Events.Count;
            int prevEnd = 0;
            for (int i = 0; i < pauses.Count; i++)
            {
                var p = pauses[i];
                ValidateTickRange(p.TimeTicks, $"pauses[{i}].time", "ERR_ORTR_PAUSES_INVALID");
                if (i > 0 && p.TimeTicks < pauses[i - 1].TimeTicks)
                    throw new InvalidDataException($"ERR_ORTR_PAUSES_INVALID: pauses[{i}].time precedes previous pause.");
                if (p.StartEventIndex < 0 || p.EndEventIndex < p.StartEventIndex || p.EndEventIndex > eventCount)
                    throw new InvalidDataException($"ERR_ORTR_PAUSES_INVALID: pauses[{i}] event slice [{p.StartEventIndex}, {p.EndEventIndex}) is outside [0, {eventCount}].");
                if (i > 0 && p.StartEventIndex < prevEnd)
                    throw new InvalidDataException($"ERR_ORTR_PAUSES_INVALID: pauses[{i}] overlaps previous pause.");
                prevEnd = p.EndEventIndex;
            }

            var fields = new List<(ulong Key, Action<CborWriter> WriteValue)>(4)
            {
                (0, cw =>
                {
                    cw.WriteStartArray(pauses.Count);
                    for (int i = 0; i < pauses.Count; i++)
                    {
                        if (i == 0) cw.WriteInt64(pauses[0].TimeTicks);
                        else cw.WriteUInt64((ulong)((Int128)pauses[i].TimeTicks - pauses[i - 1].TimeTicks));
                    }
                    cw.WriteEndArray();
                }),
                (1, cw => { cw.WriteStartArray(pauses.Count); for (int i = 0; i < pauses.Count; i++) cw.WriteUInt64(pauses[i].DurationMs); cw.WriteEndArray(); }),
                (2, cw => { cw.WriteStartArray(pauses.Count); for (int i = 0; i < pauses.Count; i++) cw.WriteUInt64((ulong)pauses[i].StartEventIndex); cw.WriteEndArray(); }),
                (3, cw => { cw.WriteStartArray(pauses.Count); for (int i = 0; i < pauses.Count; i++) cw.WriteUInt64((ulong)pauses[i].EndEventIndex); cw.WriteEndArray(); })
            };

            DeterministicCbor.WriteSortedUIntMap(w, fields, ToReadOnlyMemoryMap(replay.UnknownPausesKeys), replay.ExtraUnknownPausesEntries);
        }

        /// <summary>
        /// Re-judges <paramref name="replay"/> against <paramref name="chart"/> under Typing ruleset 0 or 4, or
        /// VSRG ruleset 2, 3 or 5, and compares the computed summary against <see cref="OrtrReplay.Results"/>.
        /// </summary>
        public static OrtrRejudgeResult Rejudge(OrtrReplay replay, OrtmChart chart)
        {
            ArgumentNullException.ThrowIfNull(replay);
            ArgumentNullException.ThrowIfNull(chart);

            return replay.IsVsrgRuleset
                ? RejudgeVsrg(replay, chart).RejudgeResult
                : RejudgeTyping(replay, chart, onJudgment: null);
        }

        /// <summary>
        /// Re-judges a Typing replay (ruleset 0 or 4) against <paramref name="chart"/> and tells
        /// <paramref name="onJudgment"/> each judgment as it is made. Its <see cref="TickJudgeJudgment.TargetIndex"/> names a
        /// note by its place in the chart, and a typing section by its place among
        /// <see cref="TickJudge.PrepareTypingSections"/>.
        /// </summary>
        public static OrtrRejudgeResult RejudgeTyping(OrtrReplay replay, OrtmChart chart, Action<TickJudgeJudgment>? onJudgment)
        {
            ArgumentNullException.ThrowIfNull(replay);
            ArgumentNullException.ThrowIfNull(chart);
            replay = replay.MovedTo(chart.ChartHash, chart.FirstTicks);

            int[]? ranks = NotesIdentity.RanksOf(JudgedChart.From(chart.Play));
            var notes = new TickJudgeNote[chart.Notes.Count];
            for (int i = 0; i < chart.Notes.Count; i++)
            {
                var n = chart.Notes[i];
                notes[i] = new TickJudgeNote(n.StartTicks, n.EndTicks, n.Key, n.Kind == OrtmNoteKind.Hold, ranks?[i] ?? 0);
            }

            var typingSections = new TickJudgeTypingSection[chart.TypingSections.Count];
            for (int i = 0; i < chart.TypingSections.Count; i++)
            {
                var s = chart.TypingSections[i];
                typingSections[i] = new TickJudgeTypingSection(s.StartTicks, s.EndTicks, s.Text);
            }

            return RejudgeCore(replay, notes, typingSections, onJudgment);
        }

        /// <summary>
        /// Re-judges <paramref name="replay"/> against <paramref name="difficulty"/> under Typing ruleset 0 or 4, or
        /// VSRG ruleset 2, 3 or 5, and compares the computed summary against <see cref="OrtrReplay.Results"/>.
        /// </summary>
        public static OrtrRejudgeResult Rejudge(OrtrReplay replay, BeatmapDifficulty difficulty)
        {
            ArgumentNullException.ThrowIfNull(replay);
            ArgumentNullException.ThrowIfNull(difficulty);

            if (replay.IsVsrgRuleset)
                return RejudgeVsrg(replay, difficulty).RejudgeResult;
            replay = replay.MovedTo(difficulty.ChartHash, difficulty.FirstTicks);

            var notes = new TickJudgeNote[difficulty.Notes.Count];
            for (int i = 0; i < difficulty.Notes.Count; i++)
            {
                var n = difficulty.Notes[i];
                if (!FormatKeys.TryFromPlayfield(n.Key, out byte key))
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: chart note {i} key '{n.Key}' is outside the 41 positional keys.");
                notes[i] = new TickJudgeNote(n.StartTime.Ticks, n.EffectiveEndTime.Ticks, key, n.Type == NoteType.Hold, n.JudgingRank);
            }

            var typingSections = new TickJudgeTypingSection[difficulty.TypingSections.Count];
            for (int i = 0; i < difficulty.TypingSections.Count; i++)
            {
                var s = difficulty.TypingSections[i];
                typingSections[i] = new TickJudgeTypingSection(s.StartTime.Ticks, s.EndTime.Ticks, s.Text);
            }

            return RejudgeCore(replay, notes, typingSections);
        }

        /// <summary>
        /// Re-judges a VSRG replay (ruleset 2, 3 or 5) against <paramref name="chart"/>, returning both the full VSRG summary
        /// and comparison result. <paramref name="onResult"/> is told each result and mine hit as it is made, with what it
        /// adds to the sum the accuracy comes from; rulesets 3 and 5 can tell it.
        /// </summary>
        /// <exception cref="NotSupportedException"><paramref name="onResult"/> is given for a ruleset that cannot tell.</exception>
        public static (VsrgJudgeSummary Summary, OrtrRejudgeResult RejudgeResult) RejudgeVsrg(
            OrtrReplay replay,
            OrtmChart chart,
            double? odOverride = null,
            Action<VsrgJudgeEvent, long>? onResult = null)
        {
            ArgumentNullException.ThrowIfNull(replay);
            ArgumentNullException.ThrowIfNull(chart);
            replay = replay.MovedTo(chart.ChartHash, chart.FirstTicks);

            int[]? ranks = NotesIdentity.RanksOf(JudgedChart.From(chart.Play));
            var notes = new VsrgNoteEntry[chart.Notes.Count];
            for (int i = 0; i < chart.Notes.Count; i++)
            {
                var n = chart.Notes[i];
                notes[i] = new VsrgNoteEntry(i, n.Key, MapOrtmNoteKind(n.Kind), n.StartTicks, n.EndTicks, ranks?[i] ?? 0);
            }
            return RejudgeVsrgCore(replay, notes, chart.OverallDifficulty, odOverride, onResult: onResult);
        }

        /// <summary>Re-judges a VSRG replay (ruleset 2, 3 or 5) against <paramref name="difficulty"/>, returning both the full VSRG summary and comparison result.</summary>
        public static (VsrgJudgeSummary Summary, OrtrRejudgeResult RejudgeResult) RejudgeVsrg(
            OrtrReplay replay,
            BeatmapDifficulty difficulty,
            double? odOverride = null)
        {
            ArgumentNullException.ThrowIfNull(replay);
            ArgumentNullException.ThrowIfNull(difficulty);
            replay = replay.MovedTo(difficulty.ChartHash, difficulty.FirstTicks);

            var notes = new VsrgNoteEntry[difficulty.Notes.Count];
            for (int i = 0; i < difficulty.Notes.Count; i++)
            {
                var n = difficulty.Notes[i];
                notes[i] = new VsrgNoteEntry(i, n.Column, n.Type, n.StartTime.Ticks, n.EffectiveEndTime.Ticks, n.JudgingRank);
            }
            return RejudgeVsrgCore(replay, notes, difficulty.OverallDifficulty, odOverride);
        }

        private static OrtrRejudgeResult RejudgeCore(
            OrtrReplay replay,
            TickJudgeNote[] notes,
            TickJudgeTypingSection[] typingSections,
            Action<TickJudgeJudgment>? onJudgment = null)
        {
            bool isRhythmJudge = replay.Ruleset == OrtrReplay.RulesetRhythmJudgeTyping
                && IsSupportedRulesVersion(replay.Ruleset, replay.RulesVersion);
            if (!isRhythmJudge && !(replay.Ruleset == OrtrReplay.RulesetOpenRt
                && IsSupportedRulesVersion(replay.Ruleset, replay.RulesVersion)))
            {
                throw new NotSupportedException(
                    $"ERR_ORTR_RULESET_UNSUPPORTED: cannot re-judge ruleset {replay.Ruleset} version '{replay.RulesVersion}'; only ruleset 0 version '{SupportedOpenRtRulesVersion}' and ruleset 4 version '{RhythmJudgeTypingRulesVersion}' are supported.");
            }
            if (replay.WindowsTicks is not { Length: 6 } w)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: ruleset {replay.Ruleset} replay requires 6 hit windows.");

            TickJudgeWindows? releaseWindows = null;
            if (replay.ReleaseWindowsTicks is { Length: 6 } r)
            {
                var parsedRelease = new TickJudgeWindows(r[0], r[1], r[2], r[3], r[4], r[5]);
                parsedRelease.Validate();
                releaseWindows = parsedRelease;
            }

            RhythmJudgeTickRules? rhythmJudge = null;
            if (isRhythmJudge)
            {
                if (replay.RhythmJudgeLevel is not int level || !RhythmJudgeRules.IsValidLevel(level))
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: level (key 26) must be {RhythmJudgeRules.MinLevel}..{RhythmJudgeRules.MaxLevel} to re-judge a Rhythm Judge replay.");
                if (releaseWindows is null)
                    throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: releaseWindows (key 25) is required to re-judge a Rhythm Judge replay.");
                rhythmJudge = new RhythmJudgeTickRules(level, releaseWindows.Value);
            }
            if (replay.RatePermille == 0 || replay.RatePermille > int.MaxValue)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: ratePermille {replay.RatePermille} is outside valid Int32 re-judge range.");
            if (replay.AudioOffsetMs < int.MinValue || replay.AudioOffsetMs > int.MaxValue ||
                replay.ReleaseOffsetMs < int.MinValue || replay.ReleaseOffsetMs > int.MaxValue)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: audioOffset/releaseOffset exceeds Int32 range for re-judging.");

            ValidateOffsetProducts(replay.RatePermille, replay.AudioOffsetMs, replay.VisualOffsetMs, replay.ReleaseOffsetMs);
            var windows = new TickJudgeWindows(w[0], w[1], w[2], w[3], w[4], w[5]);
            windows.Validate();

            int ratePermille = (int)replay.RatePermille;
            int audioOffsetMs = (int)replay.AudioOffsetMs;
            int releaseOffsetMs = (int)replay.ReleaseOffsetMs;
            TickJudgeSummary summary;
            try
            {
                long pressOffset = OpenRT.Timing.InputTiming.PressOffsetTicks(audioOffsetMs, ratePermille);
                var keyEvents = BuildTickJudgeKeyEvents(replay, pressOffset);
                var typingEvents = BuildTickJudgeTypingEvents(replay);
                summary = TickJudge.Rejudge(
                    notes, typingSections, windows, ratePermille, audioOffsetMs, releaseOffsetMs, keyEvents, typingEvents, rhythmJudge, onJudgment, releaseWindows);
            }
            catch (OverflowException ex)
            {
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: judged tick overflow during re-judging: {ex.Message}", ex);
            }
            var (matches, detail) = CompareWithStoredResults(summary, replay.Results);
            return new OrtrRejudgeResult(summary, matches, detail);
        }

        internal static (VsrgJudgeSummary Summary, OrtrRejudgeResult RejudgeResult) RejudgeVsrgCore(
            OrtrReplay replay,
            IReadOnlyList<VsrgNoteEntry> notes,
            double chartOverallDifficulty,
            double? odOverride,
            int? judgeLevelOverride = null,
            Action<VsrgJudgeEvent, long>? onResult = null)
        {
            if (!VsrgRulesetRegistry.TryGet(replay.Ruleset, out var ruleset)
                || !string.Equals(replay.RulesVersion, ruleset.RulesVersion, StringComparison.Ordinal))
            {
                throw new NotSupportedException(
                    $"ERR_ORTR_RULESET_UNSUPPORTED: cannot re-judge ruleset {replay.Ruleset} version '{replay.RulesVersion}'.");
            }
            if (replay.KeyCount is not int keyCount || !FormatKeys.IsValidVsrgKeyCount(keyCount))
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: VSRG replay requires keyCount in {KeymodeKey.MinVsrgKeyCount}..{KeymodeKey.MaxVsrgKeyCount}.");

            ulong scratchMask = replay.ScratchMask ?? 0UL;
            ulong validMask = (1UL << keyCount) - 1UL;
            if ((scratchMask & ~validMask) != 0UL)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: scratchMask 0x{scratchMask:X} has bits outside 0..{keyCount - 1}.");
            if (replay.RatePermille == 0 || replay.RatePermille > int.MaxValue)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: ratePermille {replay.RatePermille} is outside valid Int32 re-judge range.");
            if (replay.AudioOffsetMs < int.MinValue || replay.AudioOffsetMs > int.MaxValue ||
                replay.ReleaseOffsetMs < int.MinValue || replay.ReleaseOffsetMs > int.MaxValue)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: audioOffset/releaseOffset exceeds Int32 range for re-judging.");

            ValidateOffsetProducts(replay.RatePermille, replay.AudioOffsetMs, replay.VisualOffsetMs, replay.ReleaseOffsetMs);

            int ratePermille = (int)replay.RatePermille;
            int audioOffsetMs = (int)replay.AudioOffsetMs;
            int releaseOffsetMs = (int)replay.ReleaseOffsetMs;
            double effectiveOd = ResolveVsrgOd(replay.Mods, OdPlayed(replay, chartOverallDifficulty), odOverride);
            int rhythmJudgeLevel = RhythmJudgeRules.DefaultLevel;
            if (replay.Ruleset == OrtrReplay.RulesetRhythmJudgeLanes)
            {
                if (replay.RhythmJudgeLevel is not int storedLevel || !RhythmJudgeRules.IsValidLevel(storedLevel))
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: level (key 26) must be {RhythmJudgeRules.MinLevel}..{RhythmJudgeRules.MaxLevel} to re-judge a Rhythm Judge replay.");
                rhythmJudgeLevel = storedLevel;
            }

            var events = replay.Events ?? new List<OrtrEvent>();
            var pauses = replay.Pauses ?? new List<OrtrPause>();
            ValidateVsrgEventsAndPauses(events, pauses, keyCount);

            VsrgJudgeSummary vsrgSummary;
            try
            {
                long pressOffset = InputTiming.PressOffsetTicks(audioOffsetMs, ratePermille);
                long releaseOffset = checked((long)releaseOffsetMs * ratePermille * 10L);
                var (judgeLevel, windowScale) = ResolveVsrgJudgeAndScale(
                    replay.Ruleset, replay.WindowsTicks, keyCount, scratchMask, ratePermille, effectiveOd, judgeLevelOverride);

                var config = new VsrgJudgeConfig(
                    keyCount,
                    scratchMask,
                    ratePermille,
                    effectiveOd,
                    judgeLevel,
                    windowScale,
                    pressOffset,
                    releaseOffset)
                {
                    RhythmJudgeLevel = rhythmJudgeLevel
                };

                IReadOnlyList<VsrgNoteEntry> effectiveNotes = VsrgChartTransforms.TryParseFromMods(replay.Mods, out var transformOptions)
                    ? VsrgChartTransforms.ApplyToNoteEntries(notes, keyCount, scratchMask, transformOptions)
                    : notes;

                IVsrgJudgeSession session;
                if (judgeLevelOverride is null && replay.WindowsTicks is { Length: 6 } wt)
                {
                    var storedWindows = new TickJudgeWindows(wt[0], wt[1], wt[2], wt[3], wt[4], wt[5]);
                    storedWindows.Validate();
                    if (replay.ReleaseWindowsTicks is { Length: 6 } rt)
                    {
                        var storedReleaseWindows = new TickJudgeWindows(rt[0], rt[1], rt[2], rt[3], rt[4], rt[5]);
                        storedReleaseWindows.Validate();
                        session = ruleset.CreateSession(effectiveNotes, config, storedWindows, storedReleaseWindows);
                    }
                    else
                    {
                        session = ruleset.CreateSession(effectiveNotes, config, storedWindows);
                    }
                }
                else
                {
                    session = ruleset.CreateSession(effectiveNotes, config);
                }
                if (onResult != null)
                {
                    if (session is not IVsrgResultSource source)
                        throw new NotSupportedException($"ERR_ORTR_RULESET_UNSUPPORTED: ruleset {replay.Ruleset} cannot tell single results.");
                    source.OnResult = onResult;
                }
                vsrgSummary = DriveVsrgSession(session, events, pauses);
            }
            catch (OverflowException ex)
            {
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: judged tick overflow during VSRG re-judging: {ex.Message}", ex);
            }

            var tickSummary = vsrgSummary.ToTickJudgeSummary();
            var (matches, detail) = CompareWithStoredResults(tickSummary, replay.Results);
            return (vsrgSummary, new OrtrRejudgeResult(tickSummary, matches, detail));
        }

        private static TickJudgeKeyEvent[] BuildTickJudgeKeyEvents(OrtrReplay replay, long pressOffset)
        {
            var events = replay.Events ?? new List<OrtrEvent>();
            var pauses = replay.Pauses ?? new List<OrtrPause>();

            int prevEnd = 0;
            for (int p = 0; p < pauses.Count; p++)
            {
                var pause = pauses[p];
                if (pause.StartEventIndex < 0 || pause.EndEventIndex < pause.StartEventIndex || pause.EndEventIndex > events.Count)
                    throw new InvalidDataException($"ERR_ORTR_PAUSES_INVALID: pauses[{p}] event slice [{pause.StartEventIndex}, {pause.EndEventIndex}) is outside [0, {events.Count}].");
                if (p > 0 && pause.StartEventIndex < prevEnd)
                    throw new InvalidDataException($"ERR_ORTR_PAUSES_INVALID: pauses[{p}] overlaps previous pause.");
                prevEnd = pause.EndEventIndex;
            }

            var keyEvents = new TickJudgeKeyEvent[events.Count];
            int pauseIndex = 0;
            for (int i = 0; i < events.Count; i++)
            {
                while (pauseIndex < pauses.Count && i >= pauses[pauseIndex].EndEventIndex)
                    pauseIndex++;

                bool isPaused = pauseIndex < pauses.Count
                    && i >= pauses[pauseIndex].StartEventIndex
                    && i < pauses[pauseIndex].EndEventIndex;
                long pausedAtJudged = isPaused
                    ? OpenRT.Timing.InputTiming.JudgedPressTicks(pauses[pauseIndex].TimeTicks, pressOffset)
                    : 0L;

                var ev = events[i];
                if (!FormatKeys.IsValidKey(ev.Key))
                    throw new InvalidDataException($"ERR_ORTR_EVENTS_INVALID: events[{i}].key {ev.Key} must be 0..40.");
                keyEvents[i] = new TickJudgeKeyEvent(
                    ev.TimeTicks,
                    ev.Key,
                    ev.Kind == OrtrEventKind.Release,
                    isPaused,
                    pausedAtJudged);
            }

            return keyEvents;
        }

        private static TickJudgeTypingEvent[]? BuildTickJudgeTypingEvents(OrtrReplay replay)
        {
            if (replay.Typing is not { Count: > 0 } typing)
                return null;

            var result = new TickJudgeTypingEvent[typing.Count];
            for (int i = 0; i < typing.Count; i++)
            {
                var t = typing[i];
                result[i] = new TickJudgeTypingEvent(t.TimeTicks, (byte)t.Kind, t.CharScalar);
            }
            return result;
        }

        private static (bool Matches, string? Detail) CompareWithStoredResults(TickJudgeSummary summary, OrtrResults? stored)
        {
            if (stored is null)
                return (true, null);

            var diffs = new List<string>(4);
            if (stored.Counts is not { Length: 6 } ||
                stored.Marvelous != (ulong)summary.Marvelous ||
                stored.Perfect != (ulong)summary.Perfect ||
                stored.Great != (ulong)summary.Great ||
                stored.Good != (ulong)summary.Good ||
                stored.Bad != (ulong)summary.Bad ||
                stored.Miss != (ulong)summary.Miss)
            {
                diffs.Add(
                    $"counts rejudged=[{summary.Marvelous},{summary.Perfect},{summary.Great},{summary.Good},{summary.Bad},{summary.Miss}] " +
                    $"stored=[{stored.Marvelous},{stored.Perfect},{stored.Great},{stored.Good},{stored.Bad},{stored.Miss}]");
            }
            if (stored.Score != (ulong)summary.Score)
                diffs.Add($"score rejudged={summary.Score} stored={stored.Score}");
            if (stored.Accuracy != (ulong)summary.AccuracyE5)
                diffs.Add($"accuracy rejudged={summary.AccuracyE5} stored={stored.Accuracy}");
            if (stored.MaxCombo != (ulong)summary.MaxCombo)
                diffs.Add($"maxCombo rejudged={summary.MaxCombo} stored={stored.MaxCombo}");

            return diffs.Count == 0 ? (true, null) : (false, string.Join("; ", diffs));
        }

        private static NoteType MapOrtmNoteKind(OrtmNoteKind kind) => kind switch
        {
            OrtmNoteKind.Hold => NoteType.Hold,
            OrtmNoteKind.Catch => NoteType.Catch,
            OrtmNoteKind.Typing => NoteType.Typing,
            OrtmNoteKind.Mine => NoteType.Mine,
            OrtmNoteKind.Roll => NoteType.Roll,
            _ => NoteType.Tap
        };

        private static void ValidateVsrgEventsAndPauses(List<OrtrEvent> events, List<OrtrPause> pauses, int keyCount)
        {
            int prevEnd = 0;
            for (int p = 0; p < pauses.Count; p++)
            {
                var pause = pauses[p];
                if (pause.StartEventIndex < 0 || pause.EndEventIndex < pause.StartEventIndex || pause.EndEventIndex > events.Count)
                    throw new InvalidDataException($"ERR_ORTR_PAUSES_INVALID: pauses[{p}] event slice [{pause.StartEventIndex}, {pause.EndEventIndex}) is outside [0, {events.Count}].");
                if (p > 0 && pause.StartEventIndex < prevEnd)
                    throw new InvalidDataException($"ERR_ORTR_PAUSES_INVALID: pauses[{p}] overlaps previous pause.");
                prevEnd = pause.EndEventIndex;
            }

            for (int i = 0; i < events.Count; i++)
            {
                if (events[i].Key >= keyCount)
                    throw new InvalidDataException($"ERR_ORTR_EVENTS_INVALID: events[{i}].key {events[i].Key} must be 0..{keyCount - 1}.");
            }
        }

        private static VsrgJudgeSummary DriveVsrgSession(
            IVsrgJudgeSession session,
            List<OrtrEvent> events,
            List<OrtrPause> pauses)
        {
            int pauseIndex = 0;
            bool pauseOpen = false;
            for (int i = 0; i < events.Count; i++)
            {
                while (pauseIndex < pauses.Count && i >= pauses[pauseIndex].EndEventIndex)
                {
                    if (pauseOpen)
                    {
                        session.Resume(pauses[pauseIndex].TimeTicks);
                        pauseOpen = false;
                    }
                    pauseIndex++;
                }

                if (!pauseOpen && pauseIndex < pauses.Count
                    && i >= pauses[pauseIndex].StartEventIndex
                    && i < pauses[pauseIndex].EndEventIndex)
                {
                    session.Pause(pauses[pauseIndex].TimeTicks);
                    pauseOpen = true;
                }

                var ev = events[i];
                if (ev.Kind == OrtrEventKind.Press)
                    session.Press(ev.Key, ev.TimeTicks);
                else
                    session.Release(ev.Key, ev.TimeTicks);
            }

            if (pauseOpen && pauseIndex < pauses.Count)
                session.Resume(pauses[pauseIndex].TimeTicks);

            return session.Finish();
        }

        private static double ResolveVsrgOd(IReadOnlyList<string>? mods, double chartOd, double? explicitOdOverride)
        {
            if (explicitOdOverride is double explicitOd && double.IsFinite(explicitOd))
                return OdOverrideMod.Normalize(explicitOd);

            if (mods != null)
            {
                const string prefix = OdOverrideMod.Id + "=";
                for (int i = 0; i < mods.Count; i++)
                {
                    string? entry = mods[i];
                    if (entry == null || !entry.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        continue;
                    string raw = entry[prefix.Length..].Trim();
                    if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
                        && double.IsFinite(parsed)
                        && parsed >= OdOverrideMod.Min
                        && parsed <= OdOverrideMod.Max)
                    {
                        return OdOverrideMod.Normalize(parsed);
                    }
                }
            }

            return double.IsFinite(chartOd) ? chartOd : OdOverrideMod.DefaultValue;
        }

        /// <summary>
        /// The overall difficulty <paramref name="replay"/> was played at without an override: that of the chart, unless the
        /// stored windows of an osu!mania play say that the chart had another one then.
        /// </summary>
        internal static double OdPlayed(OrtrReplay replay, double chartOd)
        {
            if (replay.Ruleset != OrtrReplay.RulesetVsrgTimedOd || replay.WindowsTicks is not { Length: 6 } stored
                || replay.RatePermille == 0 || replay.RatePermille > int.MaxValue
                || replay.KeyCount is not int keyCount || !FormatKeys.IsValidVsrgKeyCount(keyCount))
            {
                return chartOd;
            }

            int ratePermille = (int)replay.RatePermille;
            TickJudgeWindows WindowsAt(double od) =>
                VsrgTimedOdRuleset.ComputeWindows(new VsrgJudgeConfig(keyCount, 0UL, ratePermille, od, JudgeLevels.Standard, 1.0));
            if (WindowsMatchExactly(stored, WindowsAt(chartOd))) return chartOd;

            // The Miss window is 188 ms less 3 ms for each step, at normal speed.
            double missMs = stored[5] / (InputTiming.TicksPerMillisecond * (ratePermille / (double)InputTiming.RatePermilleScale));
            double played = Math.Round((188.0 - missMs) / 3.0, 3);
            return played is >= 0.0 and <= 10.0 && WindowsMatchExactly(stored, WindowsAt(played)) ? played : chartOd;
        }

        internal static (int JudgeLevel, double WindowScale) ResolveVsrgJudgeAndScale(
            ulong ruleset,
            long[]? windowsTicks,
            int keyCount,
            ulong scratchMask,
            int ratePermille,
            double effectiveOd,
            int? judgeLevelOverride)
        {
            if (judgeLevelOverride is int forcedLevel)
                return (JudgeLevels.Clamp(forcedLevel), 1.0);

            // Rhythm Judge has no judge level and no window scale: its windows follow from its level and the speed alone.
            if (windowsTicks is not { Length: 6 } || ruleset == OrtrReplay.RulesetRhythmJudgeLanes)
                return (JudgeLevels.Standard, 1.0);

            double rate = ratePermille / (double)InputTiming.RatePermilleScale;
            if (ruleset == OrtrReplay.RulesetVsrgContinuous)
            {
                for (int level = JudgeLevels.Min; level <= JudgeLevels.Max; level++)
                {
                    var expected = VsrgContinuousRuleset.ComputeWindows(
                        new VsrgJudgeConfig(keyCount, scratchMask, ratePermille, effectiveOd, level, 1.0));
                    if (WindowsMatchExactly(windowsTicks, expected))
                        return (level, 1.0);
                }

                double baseBadTicks = JudgeLevels.BadWindowMs * rate * InputTiming.TicksPerMillisecond;
                for (int level = JudgeLevels.Min; level <= JudgeLevels.Max; level++)
                {
                    double basePerfTicks = JudgeLevels.WindowsOf(level).Perfect * rate * InputTiming.TicksPerMillisecond;
                    if (TryInferWindowScale(
                        windowsTicks,
                        baseBadTicks,
                        basePerfTicks,
                        ws => VsrgContinuousRuleset.ComputeWindows(new VsrgJudgeConfig(keyCount, scratchMask, ratePermille, effectiveOd, level, ws)),
                        out double inferred))
                    {
                        return (level, inferred);
                    }
                }
                return (JudgeLevels.Standard, 1.0);
            }

            var defaultTimed = VsrgTimedOdRuleset.ComputeWindows(
                new VsrgJudgeConfig(keyCount, scratchMask, ratePermille, effectiveOd, JudgeLevels.Standard, 1.0));
            if (WindowsMatchExactly(windowsTicks, defaultTimed))
                return (JudgeLevels.Standard, 1.0);

            double clampedOd = double.IsFinite(effectiveOd) ? Math.Clamp(effectiveOd, 0.0, 10.0) : 5.0;
            double baseTimedBadTicks = (151.0 - 3.0 * clampedOd) * rate * InputTiming.TicksPerMillisecond;
            double baseTimedPerfTicks = (64.0 - 3.0 * clampedOd) * rate * InputTiming.TicksPerMillisecond;
            if (TryInferWindowScale(
                windowsTicks,
                baseTimedBadTicks,
                baseTimedPerfTicks,
                ws => VsrgTimedOdRuleset.ComputeWindows(new VsrgJudgeConfig(keyCount, scratchMask, ratePermille, effectiveOd, JudgeLevels.Standard, ws)),
                out double inferredTimed))
            {
                return (JudgeLevels.Standard, inferredTimed);
            }

            return (JudgeLevels.Standard, 1.0);
        }

        private static bool TryInferWindowScale(
            long[] windowsTicks,
            double baseBadTicks,
            double basePerfTicks,
            Func<double, TickJudgeWindows> compute,
            out double scale)
        {
            Span<double> candidates = stackalloc double[4];
            int count = 0;
            if (windowsTicks[4] > 0 && baseBadTicks > 0.0)
            {
                double raw = (windowsTicks[4] + 0.5) / baseBadTicks;
                candidates[count++] = Math.Round(raw, 4);
                candidates[count++] = raw;
            }
            if (windowsTicks[1] > 0 && basePerfTicks > 0.0)
            {
                double raw = (windowsTicks[1] + 0.5) / basePerfTicks;
                candidates[count++] = Math.Round(raw, 4);
                candidates[count++] = raw;
            }

            for (int i = 0; i < count; i++)
            {
                double c = candidates[i];
                if (!double.IsFinite(c) || c <= 0.0) continue;
                if (WindowsMatchExactly(windowsTicks, compute(c)))
                {
                    scale = c;
                    return true;
                }
            }

            for (int i = 0; i < count; i++)
            {
                double c = candidates[i];
                if (!double.IsFinite(c) || c <= 0.0) continue;
                if (WindowsMatchWithinTolerance(windowsTicks, compute(c), toleranceTicks: 2L))
                {
                    scale = c;
                    return true;
                }
            }

            scale = 1.0;
            return false;
        }

        private static bool WindowsMatchExactly(long[] wt, TickJudgeWindows expected) =>
            wt[0] == expected.Marvelous && wt[1] == expected.Perfect && wt[2] == expected.Great
            && wt[3] == expected.Good && wt[4] == expected.Bad && wt[5] == expected.Miss;

        private static bool WindowsMatchWithinTolerance(long[] wt, TickJudgeWindows expected, long toleranceTicks) =>
            Math.Abs(wt[0] - expected.Marvelous) <= toleranceTicks
            && Math.Abs(wt[1] - expected.Perfect) <= toleranceTicks
            && Math.Abs(wt[2] - expected.Great) <= toleranceTicks
            && Math.Abs(wt[3] - expected.Good) <= toleranceTicks
            && Math.Abs(wt[4] - expected.Bad) <= toleranceTicks
            && Math.Abs(wt[5] - expected.Miss) <= toleranceTicks;
    }
}
