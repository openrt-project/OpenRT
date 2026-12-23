using System;
using System.Runtime.InteropServices;

namespace OpenRT.Threading
{
    /// <summary>
    /// The refresh rate of the screen a window is on, asked from Windows. The SDL library shipped for Windows reads the
    /// screens' modes once, when video starts, so a changed mode or a screen plugged in later never shows there.
    /// </summary>
    public static unsafe class WindowsScreenRefresh
    {
        private const uint NearestMonitor = 2;          // MONITOR_DEFAULTTONEAREST
        private const uint CurrentSettings = 0xFFFFFFFF; // ENUM_CURRENT_SETTINGS

        /// <summary>MONITORINFOEXW, with only the fields used here; <see cref="Size"/> tells Windows which form it is given.</summary>
        [StructLayout(LayoutKind.Explicit, Size = 104)]
        public struct MonitorInfo
        {
            [FieldOffset(0)] public uint Size;
            [FieldOffset(40)] public fixed ushort DeviceName[32];
        }

        /// <summary>DEVMODEW, with only the fields used here.</summary>
        [StructLayout(LayoutKind.Explicit, Size = 220)]
        public struct DeviceMode
        {
            [FieldOffset(68)] public ushort Size;
            [FieldOffset(184)] public uint RefreshRate;
        }

        /// <summary>Fills in the monitor <paramref name="window"/> is on; false when Windows cannot.</summary>
        public delegate bool MonitorQuery(IntPtr window, ref MonitorInfo monitor);

        /// <summary>Fills in the mode <paramref name="monitor"/> runs in now; false when Windows cannot.</summary>
        public delegate bool ModeQuery(ref MonitorInfo monitor, ref DeviceMode mode);

        /// <summary>
        /// The refresh rate in Hz of the screen <paramref name="window"/> (a window handle) is on; 0 when a call fails, and
        /// 0 or 1 when the driver only says it runs at its default rate.
        /// </summary>
        public static double Of(IntPtr window) => Of(window, QueryMonitor, QueryMode);

        public static double Of(IntPtr window, MonitorQuery monitorOf, ModeQuery modeOf)
        {
            var monitor = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
            if (!monitorOf(window, ref monitor)) return 0.0;
            var mode = new DeviceMode { Size = (ushort)sizeof(DeviceMode) };
            return modeOf(ref monitor, ref mode) ? mode.RefreshRate : 0.0;
        }

        private static bool QueryMonitor(IntPtr window, ref MonitorInfo monitor) =>
            GetMonitorInfoW(MonitorFromWindow(window, NearestMonitor), ref monitor);

        private static bool QueryMode(ref MonitorInfo monitor, ref DeviceMode mode)
        {
            fixed (MonitorInfo* pinned = &monitor) return EnumDisplaySettingsW(pinned->DeviceName, CurrentSettings, ref mode);
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumDisplaySettingsW(ushort* deviceName, uint modeIndex, ref DeviceMode mode);
    }
}
