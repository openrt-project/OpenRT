using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using OpenRT.Formats;

namespace OpenRT.Storyboards
{
    /// <summary>
    /// Computes SHA-256 generated-timeline cache keys and reads/writes validated canonical cache entries
    /// (<c>cache/&lt;key&gt;.cbor</c> inside packages or an optional external directory) per <c>docs/formats/ortb.md</c>.
    /// </summary>
    public static class StoryboardCache
    {
        public const int KeyHexLength = 64;

        /// <summary>
        /// Computes the 64-character lowercase hexadecimal SHA-256 cache key over the 8-byte big-endian
        /// length-prefixed sequence: <c>apiVersion</c> (4B BE), <c>[major, minor]</c> (2B+2B BE),
        /// <c>chartHash</c> (32B), what the timeline reads of the chart (<see cref="StoryboardChartData.TimelineInput"/>), raw
        /// <c>storyboard.cbor</c>, and each script's raw bytes in list order.
        /// </summary>
        public static string ComputeKey(
            uint apiVersion,
            ushort dataMajorVersion,
            ushort dataMinorVersion,
            ReadOnlySpan<byte> chartHash32,
            ReadOnlySpan<byte> timelineInput,
            ReadOnlySpan<byte> storyboardCborBytes,
            IReadOnlyList<byte[]> scriptBytesInOrder)
        {
            if (chartHash32.Length != NotesIdentity.DigestByteLength)
                throw new ArgumentException($"ERR_ORTB_CACHE_KEY_INVALID: chartHash must be {NotesIdentity.DigestByteLength} bytes.", nameof(chartHash32));
            ArgumentNullException.ThrowIfNull(scriptBytesInOrder);

            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            Span<byte> apiBytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(apiBytes, apiVersion);
            AppendPrefixed(hasher, apiBytes);

            Span<byte> versionBytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt16BigEndian(versionBytes[..2], dataMajorVersion);
            BinaryPrimitives.WriteUInt16BigEndian(versionBytes[2..], dataMinorVersion);
            AppendPrefixed(hasher, versionBytes);

            AppendPrefixed(hasher, chartHash32);
            AppendPrefixed(hasher, timelineInput);
            AppendPrefixed(hasher, storyboardCborBytes);

            for (int i = 0; i < scriptBytesInOrder.Count; i++)
            {
                byte[] script = scriptBytesInOrder[i] ?? throw new ArgumentNullException(nameof(scriptBytesInOrder), $"Script entry {i} is null.");
                AppendPrefixed(hasher, script);
            }

            Span<byte> digest = stackalloc byte[NotesIdentity.DigestByteLength];
            hasher.GetHashAndReset(digest);
            return Convert.ToHexStringLower(digest);
        }

        public static bool IsValidKey(string? key)
        {
            if (string.IsNullOrEmpty(key) || key.Length != KeyHexLength)
                return false;
            for (int i = 0; i < key.Length; i++)
            {
                char c = key[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                    return false;
            }
            return true;
        }

        public static string GetPackageEntryName(string cacheKey)
        {
            if (!IsValidKey(cacheKey))
                throw new ArgumentException("ERR_ORTB_CACHE_KEY_INVALID: cache key must be 64 lowercase hex digits.", nameof(cacheKey));
            return $"{OrtbPackage.CachePrefix}{cacheKey}.cbor";
        }

        public static string GetExternalCachePath(string externalCacheDirectory, string cacheKey)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(externalCacheDirectory);
            if (!IsValidKey(cacheKey))
                throw new ArgumentException("ERR_ORTB_CACHE_KEY_INVALID: cache key must be 64 lowercase hex digits.", nameof(cacheKey));
            return Path.Combine(Path.GetFullPath(externalCacheDirectory), $"{cacheKey}.cbor");
        }

        private static void AppendPrefixed(IncrementalHash hasher, ReadOnlySpan<byte> item)
        {
            Span<byte> lenPrefix = stackalloc byte[8];
            BinaryPrimitives.WriteUInt64BigEndian(lenPrefix, (ulong)item.Length);
            hasher.AppendData(lenPrefix);
            if (!item.IsEmpty)
                hasher.AppendData(item);
        }

        /// <summary>
        /// Looks up <paramref name="cacheKey"/> first in <paramref name="source"/> (<c>cache/&lt;key&gt;.cbor</c>),
        /// then in <paramref name="externalCacheDirectory"/> if provided. Any invalid or tampered cache entry is
        /// recorded as a warning and ignored so callers fall back to script execution.
        /// </summary>
        public static OrtbStoryboard? TryRead(
            IOrtbFileSource source,
            string? externalCacheDirectory,
            string cacheKey,
            OrtbLimits? limits,
            List<OrtbDiagnostic> warnings)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(warnings);
            if (!IsValidKey(cacheKey))
                return null;

            var eff = (limits ?? OrtbLimits.Default).ClampToDefaults();
            string entryName = GetPackageEntryName(cacheKey);
            if (source.Contains(entryName))
            {
                try
                {
                    if (source.TryReadAllBytes(entryName, out byte[] bytes, eff.MaxStoryboardCborBytes))
                    {
                        var validated = TryValidateCacheBytes(bytes, source, eff, entryName, warnings);
                        if (validated != null) return validated;
                    }
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException)
                {
                    warnings.Add(new OrtbDiagnostic("cache.invalid", $"Package cache '{entryName}' could not be read: {ex.Message}"));
                }
            }

            if (!string.IsNullOrWhiteSpace(externalCacheDirectory))
            {
                string extPath = GetExternalCachePath(externalCacheDirectory, cacheKey);
                if (File.Exists(extPath))
                {
                    try
                    {
                        var info = new FileInfo(extPath);
                        if (info.Length > eff.MaxStoryboardCborBytes)
                        {
                            warnings.Add(new OrtbDiagnostic("cache.invalid", $"External cache '{cacheKey}.cbor' exceeds {eff.MaxStoryboardCborBytes} bytes."));
                            return null;
                        }
                        byte[] bytes = File.ReadAllBytes(extPath);
                        return TryValidateCacheBytes(bytes, source, eff, extPath, warnings);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        warnings.Add(new OrtbDiagnostic("cache.invalid", $"External cache '{cacheKey}.cbor' could not be read: {ex.Message}"));
                    }
                }
            }

            return null;
        }

        private static OrtbStoryboard? TryValidateCacheBytes(
            byte[] bytes,
            IOrtbFileSource assetSource,
            OrtbLimits limits,
            string label,
            List<OrtbDiagnostic> warnings)
        {
            var result = OrtbPackage.ReadCbor(bytes, assetSource, limits, rejectScripts: true);
            if (!result.Succeeded)
            {
                warnings.Add(new OrtbDiagnostic("cache.invalid", $"Cache entry '{label}' failed validation ({result.Error?.Code}): {result.Error?.Message}"));
                return null;
            }
            if (result.Warnings.Count > 0)
                warnings.AddRange(result.Warnings);
            return result.Storyboard;
        }

        /// <summary>Encodes a generated timeline in canonical CBOR omitting key 6 (<c>scripts</c>).</summary>
        public static byte[] EncodeTimeline(OrtbStoryboard timeline, OrtbLimits? limits = null) =>
            OrtbPackage.EncodeStoryboardCbor(timeline, omitScripts: true, limits);

        /// <summary>Writes a canonical generated timeline (without key 6) atomically to an external cache folder.</summary>
        public static void WriteToExternalCache(string externalCacheDirectory, string cacheKey, OrtbStoryboard timeline, OrtbLimits? limits = null)
        {
            string path = GetExternalCachePath(externalCacheDirectory, cacheKey);
            byte[] encoded = EncodeTimeline(timeline, limits);
            OrtbPackage.WriteFileAtomic(path, encoded);
        }

        /// <summary>Writes a canonical generated timeline (without key 6) into a <see cref="PackageArchive"/>.</summary>
        public static void WriteToArchive(PackageArchive archive, string cacheKey, OrtbStoryboard timeline, string prefix = "", OrtbLimits? limits = null)
        {
            ArgumentNullException.ThrowIfNull(archive);
            byte[] encoded = EncodeTimeline(timeline, limits);
            archive.SetEntry((prefix ?? "") + GetPackageEntryName(cacheKey), encoded, CompressionLevel.Optimal);
        }
    }
}
