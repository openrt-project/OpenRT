using System;
using System.Runtime.InteropServices;
using NUnit.Framework;
using OpenRT.Threading;

namespace OpenRT.Tests
{
    /// <summary>
    /// The question to Windows about a screen's refresh rate. Its two structures are read by Windows, so their layout is
    /// checked against the declarations written out in full; the calls themselves are stood in for where there is no Windows.
    /// </summary>
    [TestFixture]
    public class WindowsScreenRefreshTests
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left, Top, Right, Bottom;
        }

        // MONITORINFOEXW as winuser.h declares it.
        [StructLayout(LayoutKind.Sequential)]
        private struct DeclaredMonitorInfo
        {
            public uint cbSize;
            public Rect rcMonitor, rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public ushort[] szDevice;
        }

        // DEVMODEW as wingdi.h declares it, with the display form of its first union.
        [StructLayout(LayoutKind.Sequential)]
        private struct DeclaredDeviceMode
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public ushort[] dmDeviceName;
            public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public uint dmFields;
            public int dmPositionX, dmPositionY;
            public uint dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public ushort[] dmFormName;
            public ushort dmLogPixels;
            public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public uint dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        private static int Offset<T>(string field) => (int)Marshal.OffsetOf<T>(field);

        [Test]
        public void TheStructuresAreLaidOutAsWindowsDeclaresThem()
        {
            Assert.That(Marshal.SizeOf<WindowsScreenRefresh.MonitorInfo>(), Is.EqualTo(Marshal.SizeOf<DeclaredMonitorInfo>()));
            Assert.That(Offset<WindowsScreenRefresh.MonitorInfo>("Size"), Is.EqualTo(Offset<DeclaredMonitorInfo>("cbSize")));
            Assert.That(Offset<WindowsScreenRefresh.MonitorInfo>("DeviceName"), Is.EqualTo(Offset<DeclaredMonitorInfo>("szDevice")));

            Assert.That(Marshal.SizeOf<WindowsScreenRefresh.DeviceMode>(), Is.EqualTo(Marshal.SizeOf<DeclaredDeviceMode>()));
            Assert.That(Offset<WindowsScreenRefresh.DeviceMode>("Size"), Is.EqualTo(Offset<DeclaredDeviceMode>("dmSize")));
            Assert.That(Offset<WindowsScreenRefresh.DeviceMode>("RefreshRate"), Is.EqualTo(Offset<DeclaredDeviceMode>("dmDisplayFrequency")));
        }

        [Test]
        public void TheModeOfTheWindowsMonitorIsAskedWithBothSizesSet()
        {
            double rate = WindowsScreenRefresh.Of(new IntPtr(42),
                (IntPtr window, ref WindowsScreenRefresh.MonitorInfo monitor) =>
                {
                    Assert.That(window, Is.EqualTo(new IntPtr(42)));
                    Assert.That(monitor.Size, Is.EqualTo(104));
                    // The first letter of the device name, which the second question must be given.
                    MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref monitor, 1))[40] = (byte)'X';
                    return true;
                },
                (ref WindowsScreenRefresh.MonitorInfo monitor, ref WindowsScreenRefresh.DeviceMode mode) =>
                {
                    Assert.That(MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref monitor, 1))[40], Is.EqualTo((byte)'X'));
                    Assert.That(mode.Size, Is.EqualTo(220));
                    mode.RefreshRate = 360;
                    return true;
                });

            Assert.That(rate, Is.EqualTo(360));
        }

        [TestCase(false, true)]
        [TestCase(true, false)]
        public void ACallThatFailsLeavesTheRateUnknown(bool monitorAnswers, bool modeAnswers)
        {
            double rate = WindowsScreenRefresh.Of(IntPtr.Zero,
                (IntPtr _, ref WindowsScreenRefresh.MonitorInfo _) => monitorAnswers,
                (ref WindowsScreenRefresh.MonitorInfo _, ref WindowsScreenRefresh.DeviceMode mode) =>
                {
                    Assert.That(monitorAnswers, Is.True, "a monitor that was not found has no mode to ask for");
                    mode.RefreshRate = 144;
                    return modeAnswers;
                });

            Assert.That(rate, Is.Zero);
        }

        [Test]
        [Platform(Include = "Win")]
        public void WindowsItselfAnswersTheQuestion()
        {
            // No window: the nearest monitor is asked. A machine with no screen answers 0.
            Assert.That(WindowsScreenRefresh.Of(IntPtr.Zero), Is.InRange(0.0, 10_000.0));
        }
    }
}
