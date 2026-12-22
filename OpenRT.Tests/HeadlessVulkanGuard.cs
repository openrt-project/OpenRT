using System;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

namespace OpenRT.Tests
{
    /// <summary>
    /// Guards headless test fixtures before calling <c>GraphicsDevice.CreateVulkan</c>.
    /// Probing Vulkan on an ICD-less runner (notably Windows CI) can terminate the test host
    /// with an uncatchable native failure inside the Vulkan loader instead of throwing a managed exception.
    /// </summary>
    internal static class HeadlessVulkanGuard
    {
        private const string WindowsVulkanDriversSubKey = @"SOFTWARE\Khronos\Vulkan\Drivers";

        private static readonly string[] WindowsPnpDriverClassSubKeys =
        {
            @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}",
            @"SYSTEM\CurrentControlSet\Control\Class\{5c4c3332-344d-483c-8739-259e934c0cc8}"
        };

        private static readonly string[] LinuxIcdDirectories =
        {
            "/usr/share/vulkan/icd.d",
            "/etc/vulkan/icd.d",
            "/usr/local/share/vulkan/icd.d"
        };

        private static readonly string[] MacOsIcdDirectories =
        {
            "/usr/local/share/vulkan/icd.d",
            "/opt/homebrew/share/vulkan/icd.d",
            "/etc/vulkan/icd.d",
            "/usr/share/vulkan/icd.d"
        };

        /// <summary>
        /// Returns true when headless tests may safely attempt Vulkan device creation on the current host.
        /// On Windows CI runners without an explicit valid ICD environment override, returns false to avoid
        /// native loader crashes against headless or stub display adapters.
        /// </summary>
        public static bool CanCreateDevice()
        {
            if (OperatingSystem.IsWindows())
            {
                if (TryHasExplicitIcdFromEnv(out bool hasValidExplicitIcd))
                    return hasValidExplicitIcd;

                if (IsCiEnvironment())
                    return false;

                return HasWindowsRegistryVulkanIcd();
            }

            return HasVulkanIcd();
        }

        /// <summary>
        /// Returns true when a Vulkan ICD manifest is discoverable via environment variables or
        /// standard operating-system search locations.
        /// </summary>
        public static bool HasVulkanIcd()
        {
            if (OperatingSystem.IsLinux())
                return HasLinuxVulkanIcd();

            if (OperatingSystem.IsWindows())
            {
                if (TryHasExplicitIcdFromEnv(out bool hasValidExplicitIcd))
                    return hasValidExplicitIcd;

                return HasWindowsRegistryVulkanIcd();
            }

            if (OperatingSystem.IsMacOS())
                return HasMacOsVulkanIcd();

            return TryHasExplicitIcdFromEnv(out bool hasValidOtherIcd) && hasValidOtherIcd;
        }

        private static bool HasLinuxVulkanIcd()
        {
            if (TryHasExplicitIcdFromEnv(out bool hasValidExplicitIcd))
                return hasValidExplicitIcd;

            foreach (string dir in LinuxIcdDirectories)
            {
                if (HasJsonFiles(dir))
                    return true;
            }

            return false;
        }

        private static bool HasMacOsVulkanIcd()
        {
            if (TryHasExplicitIcdFromEnv(out bool hasValidExplicitIcd))
                return hasValidExplicitIcd;

            foreach (string dir in MacOsIcdDirectories)
            {
                if (HasJsonFiles(dir))
                    return true;
            }

            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(userProfile)
                && HasJsonFiles(Path.Combine(userProfile, ".local", "share", "vulkan", "icd.d")))
            {
                return true;
            }

            return File.Exists(Path.Combine(AppContext.BaseDirectory, "MoltenVK_icd.json"));
        }

        [SupportedOSPlatform("windows")]
        private static bool HasWindowsRegistryVulkanIcd()
        {
            return HasEnabledVulkanDriverInKey(Registry.LocalMachine)
                || HasEnabledVulkanDriverInKey(Registry.CurrentUser)
                || HasWindowsPnpVulkanDriver();
        }

        [SupportedOSPlatform("windows")]
        private static bool HasEnabledVulkanDriverInKey(RegistryKey root)
        {
            try
            {
                using var key = root.OpenSubKey(WindowsVulkanDriversSubKey);
                if (key == null)
                    return false;

                foreach (string valueName in key.GetValueNames())
                {
                    if (string.IsNullOrWhiteSpace(valueName))
                        continue;
                    if (key.GetValueKind(valueName) != RegistryValueKind.DWord)
                        continue;
                    // Khronos Vulkan loader treats a DWORD value of 0 as enabled and non-zero as disabled.
                    if (key.GetValue(valueName) is not int disabledFlag || disabledFlag != 0)
                        continue;
                    if (valueName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && File.Exists(valueName))
                        return true;
                }
            }
            catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException or PlatformNotSupportedException)
            {
                return false;
            }

            return false;
        }

        [SupportedOSPlatform("windows")]
        private static bool HasWindowsPnpVulkanDriver()
        {
            // Modern Windows 10/11 DCH drivers register manifests under Display / SoftwareComponent
            // PnP class subkeys rather than the legacy SOFTWARE\Khronos\Vulkan\Drivers key.
            string driverValueName = Environment.Is64BitProcess || !Environment.Is64BitOperatingSystem
                ? "VulkanDriverName"
                : "VulkanDriverNameWow";

            foreach (string classSubKey in WindowsPnpDriverClassSubKeys)
            {
                try
                {
                    using var classKey = Registry.LocalMachine.OpenSubKey(classSubKey);
                    if (classKey == null)
                        continue;

                    foreach (string subKeyName in classKey.GetSubKeyNames())
                    {
                        try
                        {
                            // Wrap each sibling subkey individually: Windows denies non-admin reads on
                            // sibling keys such as "Properties" while allowing reads on "0000"/"0001".
                            using var deviceKey = classKey.OpenSubKey(subKeyName);
                            if (deviceKey == null)
                                continue;

                            if (HasExistingJsonManifestValue(deviceKey.GetValue(driverValueName)))
                                return true;
                        }
                        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
                        {
                        }
                    }
                }
                catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException or PlatformNotSupportedException)
                {
                }
            }

            return false;
        }

        private static bool HasExistingJsonManifestValue(object? rawValue)
        {
            if (rawValue is string single)
                return IsExistingJsonManifestPath(single);

            if (rawValue is string[] multiple)
            {
                foreach (string entry in multiple)
                {
                    if (IsExistingJsonManifestPath(entry))
                        return true;
                }
            }

            return false;
        }

        private static bool IsExistingJsonManifestPath(string? rawPath)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                return false;

            string candidate = rawPath.Trim().Trim('"');
            return candidate.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && File.Exists(candidate);
        }

        private static bool TryHasExplicitIcdFromEnv(out bool hasValidIcd)
        {
            string? driverFiles = Environment.GetEnvironmentVariable("VK_DRIVER_FILES");
            if (!string.IsNullOrWhiteSpace(driverFiles))
            {
                hasValidIcd = HasExistingIcdEntries(driverFiles, allowDirectories: true);
                return true;
            }

            string? icdFilenames = Environment.GetEnvironmentVariable("VK_ICD_FILENAMES");
            if (!string.IsNullOrWhiteSpace(icdFilenames))
            {
                hasValidIcd = HasExistingIcdEntries(icdFilenames, allowDirectories: false);
                return true;
            }

            hasValidIcd = false;
            return false;
        }

        private static bool HasExistingIcdEntries(string rawValue, bool allowDirectories)
        {
            foreach (string segment in rawValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string candidate = segment.Trim().Trim('"');
                if (candidate.Length == 0)
                    continue;
                if (File.Exists(candidate))
                    return true;
                if (allowDirectories && HasJsonFiles(candidate))
                    return true;
            }

            return false;
        }

        private static bool HasJsonFiles(string directory)
        {
            try
            {
                return Directory.Exists(directory) && Directory.EnumerateFiles(directory, "*.json").Any();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static bool IsCiEnvironment()
        {
            return IsTruthyEnvVar("CI") || IsTruthyEnvVar("GITHUB_ACTIONS");
        }

        private static bool IsTruthyEnvVar(string name)
        {
            string? value = Environment.GetEnvironmentVariable(name);
            return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "1", StringComparison.Ordinal);
        }
    }
}
