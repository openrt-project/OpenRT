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
using OpenRT.Timing;

namespace OpenRT.Formats
{
    /// <summary>
    /// Reads, validates, encodes, writes, and re-judges <c>.ortr</c> replay packages (format versions <c>[1, 0]</c>
    /// and <c>[2, 0]</c>, and <c>[1, 1]</c> and <c>[2, 1]</c> for Rhythm Judge) according to <c>docs/formats/ortr.md</c>.
    /// </summary>
    public static class OrtrPackage
    {
        public const string Extension = ".ortr";
        public const string ReplayEntryName = "replay.cbor";
        public const string HashEntryName = "replay.sha256";

        public const int SupportedMajorVersion = 1;
        public const int MaxSupportedMajorVersion = 2;
        public const int CurrentMinorVersion = 0;
        public const ulong SupportedOpenRtRulesVersion = 1;

        /// <summary>The minor version that defines the Rhythm Judge rulesets and keys 25 and 26.</summary>
        public const int RhythmJudgeMinorVersion = 1;

        // The key of results.mineHits inside the results map (key 18).
        private const ulong MineHitsResultKey = 4;

        /// <summary>The rules version of Rhythm Judge whose windows this reader can derive, and so checks.</summary>
        public const ulong RhythmJudgeRulesVersion = 1;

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

            ValidateCborMap(reader, allowTextKeysAndFloats: false, mapPathDepth: 0);
        }

        private static void ValidateCborMap(CborReader reader, bool allowTextKeysAndFloats, int mapPathDepth)
        {
            int count = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
            for (int i = 0; i < count; i++)
            {
                var keyState = reader.PeekState();
                ulong? uintKey = null;
                if (allowTextKeysAndFloats)
                {
                    ValidateCborItem(reader, allowTextKeysAndFloats: true, childMapPathDepth: -1);
                }
                else if (keyState == CborReaderState.UnsignedInteger)
                {
                    uintKey = reader.ReadUInt64();
                }
                else if (keyState == CborReaderState.NegativeInteger)
                {
                    reader.ReadCborNegativeIntegerRepresentation();
                }
                else
                {
                    throw new InvalidDataException($"ERR_ORTR_CBOR_INVALID: map key outside import.metadata must be an integer, found {keyState}.");
                }

                bool childAllow = allowTextKeysAndFloats || (mapPathDepth == 1 && uintKey == 6);
                int childDepth = !allowTextKeysAndFloats && mapPathDepth == 0 && uintKey == 19 ? 1 : -1;
                ValidateCborItem(reader, childAllow, childDepth);
            }
            reader.ReadEndMap();
        }

        private static void ValidateCborItem(CborReader reader, bool allowTextKeysAndFloats, int childMapPathDepth)
        {
            var state = reader.PeekState();
            switch (state)
            {
                case CborReaderState.StartMap:
                    ValidateCborMap(reader, allowTextKeysAndFloats, childMapPathDepth);
                    break;
                case CborReaderState.StartArray:
                {
                    int len = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
                    for (int i = 0; i < len; i++)
                        ValidateCborItem(reader, allowTextKeysAndFloats, childMapPathDepth: -1);
                    reader.ReadEndArray();
                    break;
                }
                case CborReaderState.Tag:
                    reader.ReadTag();
                    ValidateCborItem(reader, allowTextKeysAndFloats, childMapPathDepth: -1);
                    break;
                case CborReaderState.HalfPrecisionFloat:
                case CborReaderState.SinglePrecisionFloat:
                case CborReaderState.DoublePrecisionFloat:
                    if (!allowTextKeysAndFloats)
                        throw new InvalidDataException("ERR_ORTR_CBOR_INVALID: floating-point numbers are not allowed outside import.metadata.");
                    try
                    {
                        DeterministicCbor.ReadFiniteDouble(reader);
                    }
                    catch (InvalidDataException ex)
                    {
                        throw new InvalidDataException($"ERR_ORTR_CBOR_INVALID: {ex.Message}", ex);
                    }
                    break;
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
            // Step 3: CBOR well-formedness, integer keys, and no floats outside import.metadata.
            ValidateReplayCborTree(replayBytes);

            var reader = DeterministicCbor.CreateReader(replayBytes, requireCanonical: false);
            int fieldCount = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
            var known = new Dictionary<int, ReadOnlyMemory<byte>>(23);
            var unknownTopKeys = new Dictionary<ulong, byte[]>();
            List<CborRawEntry>? extraUnknownTop = null;

            for (int i = 0; i < fieldCount; i++)
            {
                if (reader.PeekState() == CborReaderState.UnsignedInteger)
                {
                    ulong key = reader.ReadUInt64();
                    ReadOnlyMemory<byte> rawVal = reader.ReadEncodedValue();
                    if (key <= 22)
                        known[(int)key] = rawVal;
                    else
                        unknownTopKeys[key] = rawVal.ToArray();
                }
                else
                {
                    ReadOnlyMemory<byte> rawKey = reader.ReadEncodedValue();
                    ReadOnlyMemory<byte> rawVal = reader.ReadEncodedValue();
                    (extraUnknownTop ??= new List<CborRawEntry>()).Add(new CborRawEntry(rawKey.ToArray(), rawVal.ToArray()));
                }
            }
            reader.ReadEndMap();

            // Step 4: Version check.
            if (!known.TryGetValue(0, out var versionRaw))
                throw new InvalidDataException("ERR_ORTR_VERSION_UNSUPPORTED: replay.cbor is missing key 0 (version).");
            var (major, minor) = ParseVersion(versionRaw);
            if (major < SupportedMajorVersion || major > MaxSupportedMajorVersion)
                throw new InvalidDataException($"ERR_ORTR_VERSION_UNSUPPORTED: found version [{major}, {minor}], supported major versions are {SupportedMajorVersion}..{MaxSupportedMajorVersion}.");

            // Keys 23 (keyCount) and 24 (scratchMask) are defined in major version 2+; in major version 1 they remain unknown keys.
            if (major >= 2)
            {
                if (unknownTopKeys.Remove(23, out byte[]? rawKeyCount))
                    known[23] = rawKeyCount;
                if (unknownTopKeys.Remove(24, out byte[]? rawScratchMask))
                    known[24] = rawScratchMask;
            }

            // Step 5 & 6: Required keys, types, and header value bounds.
            ulong originRaw = ReadRequiredUInt(known, 1, "origin");
            if (originRaw is not (OrtrReplay.OriginOpenRt or OrtrReplay.OriginRhythmTyper))
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: origin must be 0 or 1, found {originRaw}.");
            byte origin = (byte)originRaw;

            byte[]? chartHash = ReadOptionalBytes(known, 2, "chartHash");
            if (origin == OrtrReplay.OriginOpenRt && chartHash is null)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: chartHash (key 2) is required when origin is 0.");
            if (chartHash != null && chartHash.Length != NotesIdentity.DigestByteLength)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: chartHash must be {NotesIdentity.DigestByteLength} bytes, found {chartHash.Length}.");

            string? mapId = ReadOptionalText(known, 3, "mapId");
            string? chartId = ReadOptionalText(known, 4, "chartId");
            string? chartName = ReadOptionalText(known, 5, "chartName");
            string? player = ReadOptionalText(known, 6, "player");
            ulong? playedAt = ReadOptionalPlayedAt(known, 7);
            string gameVersion = ReadRequiredText(known, 8, "gameVersion");
            ulong ruleset = ReadRequiredUInt(known, 9, "ruleset");
            ulong rulesVersion = ReadRequiredUInt(known, 10, "rulesVersion");
            if (rulesVersion == 0)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: rulesVersion must be at least 1.");

            var mods = ReadRequiredTextArray(known, 11, "mods");
            ulong ratePermille = ReadRequiredUInt(known, 12, "ratePermille");
            if (ratePermille == 0)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: ratePermille must be greater than 0.");

            long audioOffset = ReadRequiredInt64(known, 13, "audioOffset");
            long visualOffset = ReadRequiredInt64(known, 14, "visualOffset");
            long releaseOffset = ReadRequiredInt64(known, 15, "releaseOffset");
            ValidateOffsetProducts(ratePermille, audioOffset, visualOffset, releaseOffset);

            long[]? windows = ReadOptionalWindows(known, 16, "windows");
            if (ruleset == OrtrReplay.RulesetOpenRt && windows is null)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: windows (key 16) is required when ruleset is 0.");

            // Keys 25 and 26 belong to Rhythm Judge; under any other ruleset they stay unknown keys.
            long[]? releaseWindows = null;
            int? rhythmJudgeLevel = null;
            if (ruleset is OrtrReplay.RulesetRhythmJudgeTyping or OrtrReplay.RulesetRhythmJudgeLanes)
            {
                if (unknownTopKeys.Remove(25, out byte[]? rawReleaseWindows))
                    known[25] = rawReleaseWindows;
                if (unknownTopKeys.Remove(26, out byte[]? rawLevel))
                    known[26] = rawLevel;

                if (minor < RhythmJudgeMinorVersion)
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: ruleset {ruleset} requires format minor version {RhythmJudgeMinorVersion} or later.");
                releaseWindows = ReadOptionalWindows(known, 25, "releaseWindows");
                ulong level = ReadRequiredUInt(known, 26, "level");
                if (level > int.MaxValue)
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: level (key 26) {level} is out of range.");
                rhythmJudgeLevel = (int)level;
                ValidateRhythmJudge(ruleset, rulesVersion, ratePermille, windows, releaseWindows, rhythmJudgeLevel);
            }

            if (!known.TryGetValue(17, out var eventsRaw))
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: replay.cbor is missing key 17 (events).");
            EnsureMapRoot(eventsRaw, "events (key 17)", "ERR_ORTR_FIELD_INVALID");

            OrtrImport? importData = null;
            if (origin == OrtrReplay.OriginRhythmTyper)
            {
                if (!known.TryGetValue(19, out var importRaw))
                    throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: import (key 19) is required when origin is 1.");
                importData = ParseImport(importRaw);
            }
            else if (known.ContainsKey(19))
            {
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: import (key 19) is only allowed when origin is 1.");
            }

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
            byte maxEventKey;

            bool isVsrgRuleset = ruleset is OrtrReplay.RulesetVsrgContinuous or OrtrReplay.RulesetVsrgTimedOd or OrtrReplay.RulesetRhythmJudgeLanes;
            if (isVsrgRuleset)
            {
                if (major < 2)
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: VSRG ruleset {ruleset} requires format major version 2.");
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

                // Key 27 belongs to lane replays; under a Typing ruleset it stays an unknown key.
                if (unknownTopKeys.Remove(27, out byte[]? rawHalves))
                {
                    known[27] = rawHalves;
                    ulong stored = ReadRequiredUInt(known, 27, "halves");
                    if (stored is not (1 or 2) || (stored == 2 && !KeymodeKey.Double(keyCount.Value, scratchMask ?? 0UL).IsDouble))
                        throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: halves (key 27) {stored} does not fit {keyCount.Value} lanes.");
                    halves = (int)stored;
                }
            }
            else
            {
                if (ruleset is OrtrReplay.RulesetOpenRt or OrtrReplay.RulesetRhythmTyper or OrtrReplay.RulesetRhythmJudgeTyping)
                {
                    if (rawKeyCountVal is not null)
                        throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: keyCount (key 23) is only allowed for VSRG rulesets (2, 3 or 5).");
                    if (rawScratchMaskVal is not null)
                        throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: scratchMask (key 24) is only allowed for VSRG rulesets (2, 3 or 5).");
                }
                maxEventKey = (byte)(FormatKeys.KeyCount - 1);
            }

            long? firstTicks = null;
            if (unknownTopKeys.Remove(28, out byte[]? rawFirst))
            {
                known[28] = rawFirst;
                firstTicks = ReadRequiredInt64(known, 28, "firstTime");
                ValidateTickRange(firstTicks.Value, "firstTime (key 28)", "ERR_ORTR_FIELD_INVALID");
            }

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
                MajorVersion = major,
                MinorVersion = minor,
                Origin = origin,
                ChartHash = chartHash,
                MapId = mapId,
                ChartId = chartId,
                ChartName = chartName,
                Player = player,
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
                Import = importData,
                Typing = typing,
                Pauses = pauses,
                StoryboardVisuals = storyboardVisuals,
                KeyCount = keyCount,
                ScratchMask = scratchMask,
                Halves = halves,
                FirstTicks = firstTicks,
                UnknownTopKeys = unknownTopKeys,
                ExtraUnknownTopEntries = extraUnknownTop,
                UnknownEventsKeys = unknownEventsKeys,
                ExtraUnknownEventsEntries = extraUnknownEvents,
                UnknownTypingKeys = unknownTypingKeys,
                ExtraUnknownTypingEntries = extraUnknownTyping,
                UnknownPausesKeys = unknownPausesKeys,
                ExtraUnknownPausesEntries = extraUnknownPauses
            };

            return new OrtrReadResult(replay, verifiedHash, warnings, unknownTopKeys);
        }

        private static (int Major, int Minor) ParseVersion(ReadOnlyMemory<byte> raw)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new InvalidDataException("ERR_ORTR_VERSION_UNSUPPORTED: key 0 (version) must be an array of 2 unsigned integers.");
            int len = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (len != 2)
                throw new InvalidDataException($"ERR_ORTR_VERSION_UNSUPPORTED: key 0 (version) must have 2 elements, found {len}.");
            if (reader.PeekState() != CborReaderState.UnsignedInteger)
                throw new InvalidDataException("ERR_ORTR_VERSION_UNSUPPORTED: major version must be an unsigned integer.");
            ulong major = reader.ReadUInt64();
            if (reader.PeekState() != CborReaderState.UnsignedInteger)
                throw new InvalidDataException("ERR_ORTR_VERSION_UNSUPPORTED: minor version must be an unsigned integer.");
            ulong minor = reader.ReadUInt64();
            reader.ReadEndArray();
            if (major > int.MaxValue || minor > int.MaxValue)
                throw new InvalidDataException($"ERR_ORTR_VERSION_UNSUPPORTED: found version [{major}, {minor}], supported major versions are {SupportedMajorVersion}..{MaxSupportedMajorVersion}.");
            return ((int)major, (int)minor);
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
            ulong rulesVersion,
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
            if (rulesVersion != RhythmJudgeRulesVersion)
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

        // Under rules version 1 a mine is hit by a press, so no replay holds more mine hits than presses.
        private static void ValidateMineHits(ulong rulesVersion, ulong mineHits, List<OrtrEvent>? events)
        {
            if (rulesVersion != RhythmJudgeRulesVersion)
                return;

            ulong presses = 0;
            for (int i = 0; i < (events?.Count ?? 0); i++)
            {
                if (events![i].Kind == OrtrEventKind.Press) presses++;
            }
            if (mineHits > presses)
                throw new InvalidDataException($"ERR_ORTR_RESULTS_INVALID: results.mineHits {mineHits} is more than the {presses} presses of the replay.");
        }

        private static OrtrImport ParseImport(ReadOnlyMemory<byte> raw)
        {
            EnsureMapRoot(raw, "import (key 19)", "ERR_ORTR_FIELD_INVALID");
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            int count = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);

            var imp = new OrtrImport();
            bool hasAttempts = false;
            bool hasOtherInputs = false;

            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                {
                    ReadOnlyMemory<byte> rawKey = reader.ReadEncodedValue();
                    ReadOnlyMemory<byte> rawVal = reader.ReadEncodedValue();
                    (imp.ExtraUnknownEntries ??= new List<CborRawEntry>()).Add(new CborRawEntry(rawKey.ToArray(), rawVal.ToArray()));
                    continue;
                }

                ulong key = reader.ReadUInt64();
                switch (key)
                {
                    case 0:
                        imp.Judgments = ReadFixedUIntArray(reader, 6, "import.judgments", "ERR_ORTR_FIELD_INVALID");
                        break;
                    case 1:
                        imp.Accuracy = ReadTextValue(reader, "import.accuracy", "ERR_ORTR_FIELD_INVALID");
                        break;
                    case 2:
                        if (reader.PeekState() != CborReaderState.Boolean)
                            throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: import.isFailed must be a boolean.");
                        imp.IsFailed = reader.ReadBoolean();
                        break;
                    case 3:
                        imp.ClientVersion = ReadTextValue(reader, "import.clientVersion", "ERR_ORTR_FIELD_INVALID");
                        break;
                    case 4:
                        if (reader.PeekState() != CborReaderState.UnsignedInteger)
                            throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: import.attemptsDropped must be an unsigned integer.");
                        imp.AttemptsDropped = reader.ReadUInt64();
                        hasAttempts = true;
                        break;
                    case 5:
                        imp.OtherInputs = ParseOtherInputs(reader);
                        hasOtherInputs = true;
                        break;
                    case 6:
                        imp.Metadata = OrtrCborValue.ReadCbor(reader, currentDepth: 2, MaxCborDepth, MaxTextBytes);
                        break;
                    default:
                        imp.UnknownKeys[key] = reader.ReadEncodedValue().ToArray();
                        break;
                }
            }
            reader.ReadEndMap();

            if (!hasAttempts)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: import (key 19) is missing required key 4 (attemptsDropped).");
            if (!hasOtherInputs)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: import (key 19) is missing required key 5 (otherInputs).");

            return imp;
        }

        private static List<OrtrOtherInput> ParseOtherInputs(CborReader reader)
        {
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: import.otherInputs must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            var list = new List<OrtrOtherInput>(count);
            int prevPos = -1;

            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.StartArray)
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: import.otherInputs[{i}] must be a 5-element CBOR array.");
                int elemCount = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
                if (elemCount != 5)
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: import.otherInputs[{i}] must have 5 elements, found {elemCount}.");

                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: import.otherInputs[{i}][0] (position) must be an unsigned integer.");
                ulong posUlong = reader.ReadUInt64();
                if (posUlong > int.MaxValue)
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: import.otherInputs[{i}][0] (position) exceeds Int32 range.");
                int pos = (int)posUlong;
                if (pos <= prevPos)
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: import.otherInputs must be sorted by strictly increasing position (index {i}).");
                prevPos = pos;

                long ts = ReadInt64Value(reader, $"import.otherInputs[{i}][1] (timestamp)", "ERR_ORTR_FIELD_INVALID");
                string type = ReadTextValue(reader, $"import.otherInputs[{i}][2] (type)", "ERR_ORTR_FIELD_INVALID");
                string key = ReadTextValue(reader, $"import.otherInputs[{i}][3] (key)", "ERR_ORTR_FIELD_INVALID");
                string? actualChar;
                if (reader.PeekState() == CborReaderState.Null)
                {
                    reader.ReadNull();
                    actualChar = null;
                }
                else
                {
                    actualChar = ReadTextValue(reader, $"import.otherInputs[{i}][4] (actualChar)", "ERR_ORTR_FIELD_INVALID");
                }

                reader.ReadEndArray();
                list.Add(new OrtrOtherInput(pos, ts, type, key, actualChar));
            }
            reader.ReadEndArray();
            return list;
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
            int majorToWrite = isVsrg && replay.MajorVersion <= 1
                ? MaxSupportedMajorVersion
                : replay.MajorVersion;
            int minorToWrite = isVsrg && replay.MajorVersion <= 1
                ? CurrentMinorVersion
                : replay.MinorVersion;
            if (replay.IsRhythmJudgeRuleset)
                minorToWrite = Math.Max(minorToWrite, RhythmJudgeMinorVersion);

            var fields = new List<(ulong Key, Action<CborWriter> WriteValue)>(25)
            {
                (0, w =>
                {
                    w.WriteStartArray(2);
                    w.WriteUInt64((ulong)majorToWrite);
                    w.WriteUInt64((ulong)minorToWrite);
                    w.WriteEndArray();
                }),
                (1, w => w.WriteUInt64(replay.Origin)),
                (8, w => w.WriteTextString(replay.GameVersion)),
                (9, w => w.WriteUInt64(replay.Ruleset)),
                (10, w => w.WriteUInt64(replay.RulesVersion)),
                (11, w => WriteStringArray(w, replay.Mods)),
                (12, w => w.WriteUInt64(replay.RatePermille)),
                (13, w => w.WriteInt64(replay.AudioOffsetMs)),
                (14, w => w.WriteInt64(replay.VisualOffsetMs)),
                (15, w => w.WriteInt64(replay.ReleaseOffsetMs)),
                (17, w => WriteEventsMap(w, replay))
            };

            if (replay.ChartHash != null)
                fields.Add((2, w => w.WriteByteString(replay.ChartHash)));
            AddOptionalText(fields, 3, replay.MapId, "mapId");
            AddOptionalText(fields, 4, replay.ChartId, "chartId");
            AddOptionalText(fields, 5, replay.ChartName, "chartName");
            AddOptionalText(fields, 6, replay.Player, "player");
            if (replay.PlayedAtUnixSeconds is ulong playedAt)
            {
                fields.Add((7, w =>
                {
                    w.WriteTag(CborTag.UnixTimeSeconds);
                    w.WriteUInt64(playedAt);
                }));
            }
            if (replay.WindowsTicks != null)
                fields.Add((16, w => WriteWindowsArray(w, replay.WindowsTicks)));
            if (replay.Results != null)
                fields.Add((18, w => WriteResultsMap(w, replay.Results)));
            if (replay.Import != null)
                fields.Add((19, w => WriteImportMap(w, replay.Import)));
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
            }
            if (replay.IsRhythmJudgeRuleset)
            {
                ulong level = (ulong)replay.RhythmJudgeLevel!.Value;
                fields.Add((25, w => WriteWindowsArray(w, replay.ReleaseWindowsTicks!)));
                fields.Add((26, w => w.WriteUInt64(level)));
            }

            if (replay.FirstTicks is long firstTicks)
                fields.Add((28, w => w.WriteInt64(firstTicks)));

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
            if (replay.MajorVersion < 0 || replay.MinorVersion < 0)
                throw new InvalidDataException($"ERR_ORTR_VERSION_UNSUPPORTED: version [{replay.MajorVersion}, {replay.MinorVersion}] cannot be negative.");
            if (replay.Origin is not (OrtrReplay.OriginOpenRt or OrtrReplay.OriginRhythmTyper))
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: origin must be 0 or 1, found {replay.Origin}.");
            if (replay.Origin == OrtrReplay.OriginOpenRt && replay.ChartHash is null)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: chartHash is required when origin is 0.");
            if (replay.ChartHash != null && replay.ChartHash.Length != NotesIdentity.DigestByteLength)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: chartHash must be {NotesIdentity.DigestByteLength} bytes.");
            if (replay.GameVersion is null)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: gameVersion cannot be null.");
            ValidateTextForWrite(replay.GameVersion, "gameVersion");
            if (replay.RulesVersion == 0)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: rulesVersion must be at least 1.");
            if (replay.RatePermille == 0)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: ratePermille must be greater than 0.");
            ValidateOffsetProducts(replay.RatePermille, replay.AudioOffsetMs, replay.VisualOffsetMs, replay.ReleaseOffsetMs);

            if (replay.Mods is null)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: mods cannot be null.");
            for (int i = 0; i < replay.Mods.Count; i++)
                ValidateTextForWrite(replay.Mods[i] ?? throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: mods[{i}] cannot be null."), $"mods[{i}]");

            if (replay.Ruleset == OrtrReplay.RulesetOpenRt && replay.WindowsTicks is null)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: windows is required when ruleset is 0.");
            ValidateWindowsForWrite(replay.WindowsTicks, "windows");
            ValidateWindowsForWrite(replay.ReleaseWindowsTicks, "releaseWindows");
            if (replay.IsRhythmJudgeRuleset)
                ValidateRhythmJudge(replay.Ruleset, replay.RulesVersion, replay.RatePermille, replay.WindowsTicks, replay.ReleaseWindowsTicks, replay.RhythmJudgeLevel);
            else if (replay.ReleaseWindowsTicks != null || replay.RhythmJudgeLevel != null)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: releaseWindows and level are only allowed for Rhythm Judge rulesets (4 or 5).");

            if (replay.Results?.MineHits is ulong mineHits)
            {
                if (replay.Ruleset != OrtrReplay.RulesetRhythmJudgeLanes)
                    throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: results.mineHits is only allowed for ruleset 5.");
                ValidateMineHits(replay.RulesVersion, mineHits, replay.Events);
            }

            if (replay.Origin == OrtrReplay.OriginRhythmTyper && replay.Import is null)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: import is required when origin is 1.");
            if (replay.Origin == OrtrReplay.OriginOpenRt && replay.Import != null)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: import is only allowed when origin is 1.");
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
            }
            else if (replay.Ruleset is OrtrReplay.RulesetOpenRt or OrtrReplay.RulesetRhythmTyper or OrtrReplay.RulesetRhythmJudgeTyping)
            {
                if (replay.KeyCount is not null)
                    throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: keyCount is only allowed for VSRG rulesets (2, 3 or 5).");
                if (replay.ScratchMask is ulong mask && mask != 0UL)
                    throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: scratchMask is only allowed for VSRG rulesets (2, 3 or 5).");
            }
            if (replay.FirstTicks is long firstTicks)
                ValidateTickRange(firstTicks, "firstTime", "ERR_ORTR_FIELD_INVALID");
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

        private static void WriteImportMap(CborWriter w, OrtrImport imp)
        {
            var others = imp.OtherInputs ?? new List<OrtrOtherInput>();
            int prevPos = -1;
            for (int i = 0; i < others.Count; i++)
            {
                if (others[i].Position <= prevPos)
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: import.otherInputs must be sorted by strictly increasing non-negative position (index {i}).");
                prevPos = others[i].Position;
                ValidateTextForWrite(others[i].Type ?? throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: import.otherInputs[{i}].type cannot be null."), $"import.otherInputs[{i}].type");
                ValidateTextForWrite(others[i].Key ?? throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: import.otherInputs[{i}].key cannot be null."), $"import.otherInputs[{i}].key");
                if (others[i].ActualChar != null)
                    ValidateTextForWrite(others[i].ActualChar!, $"import.otherInputs[{i}].actualChar");
            }

            var fields = new List<(ulong Key, Action<CborWriter> WriteValue)>(7)
            {
                (4, cw => cw.WriteUInt64(imp.AttemptsDropped)),
                (5, cw =>
                {
                    cw.WriteStartArray(others.Count);
                    for (int i = 0; i < others.Count; i++)
                    {
                        var o = others[i];
                        cw.WriteStartArray(5);
                        cw.WriteUInt64((ulong)o.Position);
                        cw.WriteInt64(o.TimestampMs);
                        cw.WriteTextString(o.Type);
                        cw.WriteTextString(o.Key);
                        if (o.ActualChar is null) cw.WriteNull();
                        else cw.WriteTextString(o.ActualChar);
                        cw.WriteEndArray();
                    }
                    cw.WriteEndArray();
                })
            };

            if (imp.Judgments != null)
            {
                if (imp.Judgments.Length != 6)
                    throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: import.judgments must have 6 entries.");
                fields.Add((0, cw =>
                {
                    cw.WriteStartArray(6);
                    for (int i = 0; i < 6; i++)
                        cw.WriteUInt64(imp.Judgments[i]);
                    cw.WriteEndArray();
                }));
            }
            if (imp.Accuracy != null)
            {
                ValidateTextForWrite(imp.Accuracy, "import.accuracy");
                fields.Add((1, cw => cw.WriteTextString(imp.Accuracy)));
            }
            if (imp.IsFailed is bool failed)
                fields.Add((2, cw => cw.WriteBoolean(failed)));
            if (imp.ClientVersion != null)
            {
                ValidateTextForWrite(imp.ClientVersion, "import.clientVersion");
                fields.Add((3, cw => cw.WriteTextString(imp.ClientVersion)));
            }
            if (imp.Metadata != null)
                fields.Add((6, cw => imp.Metadata.WriteCbor(cw, currentDepth: 2, MaxCborDepth, MaxTextBytes)));

            DeterministicCbor.WriteSortedUIntMap(w, fields, ToReadOnlyMemoryMap(imp.UnknownKeys), imp.ExtraUnknownEntries);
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
            bool isRhythmJudge = replay.Ruleset == OrtrReplay.RulesetRhythmJudgeTyping && replay.RulesVersion == RhythmJudgeRulesVersion;
            if (!isRhythmJudge && (replay.Ruleset != OrtrReplay.RulesetOpenRt || replay.RulesVersion != SupportedOpenRtRulesVersion))
            {
                throw new NotSupportedException(
                    $"ERR_ORTR_RULESET_UNSUPPORTED: cannot re-judge ruleset {replay.Ruleset} version {replay.RulesVersion}; only rulesets 0 version {SupportedOpenRtRulesVersion} and 4 version {RhythmJudgeRulesVersion} are supported.");
            }
            if (replay.WindowsTicks is not { Length: 6 } w)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: ruleset {replay.Ruleset} replay requires 6 hit windows.");

            RhythmJudgeTickRules? rhythmJudge = null;
            if (isRhythmJudge)
            {
                if (replay.RhythmJudgeLevel is not int level || !RhythmJudgeRules.IsValidLevel(level))
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: level (key 26) must be {RhythmJudgeRules.MinLevel}..{RhythmJudgeRules.MaxLevel} to re-judge a Rhythm Judge replay.");
                if (replay.ReleaseWindowsTicks is not { Length: 6 } r)
                    throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: releaseWindows (key 25) is required to re-judge a Rhythm Judge replay.");
                var release = new TickJudgeWindows(r[0], r[1], r[2], r[3], r[4], r[5]);
                release.Validate();
                rhythmJudge = new RhythmJudgeTickRules(level, release);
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
                    notes, typingSections, windows, ratePermille, audioOffsetMs, releaseOffsetMs, keyEvents, typingEvents, rhythmJudge, onJudgment);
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
            if (!VsrgRulesetRegistry.TryGet(replay.Ruleset, out var ruleset) || replay.RulesVersion != ruleset.RulesVersion)
            {
                throw new NotSupportedException(
                    $"ERR_ORTR_RULESET_UNSUPPORTED: cannot re-judge ruleset {replay.Ruleset} version {replay.RulesVersion}.");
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
                    session = ruleset.CreateSession(effectiveNotes, config, storedWindows);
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
        /// stored windows of an osu!mania play say that the chart had another one then. Its release windows are not stored
        /// and follow from this.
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
