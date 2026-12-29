using System;
using System.Globalization;
using System.Runtime.InteropServices;
using ManagedBass;
using BassOption = ManagedBass.Configuration;

namespace OpenRT.Audio
{
    /// <summary>
    /// How an output device is opened and kept running: how much sound is buffered ahead of it, what the log says about it,
    /// and how it is started again after it stopped by itself.
    /// </summary>
    /// <remarks>
    /// The delay of a sound is set by the device's own settings. A sample, which every hit sound and key sound is, is mixed
    /// straight into the device's buffer. A music stream has a playback buffer of its own (BASS_CONFIG_BUFFER, refilled every
    /// BASS_CONFIG_UPDATEPERIOD), which is filled before the stream starts and is counted in its position, so its length adds
    /// no delay and stays at BASS's default, the one safest against breaks in the music.
    /// </remarks>
    internal static class AudioOutput
    {
        /// <summary>
        /// The device buffer in milliseconds: twice BASS's update period of 10 ms, the shortest buffer BASS takes at that
        /// period (https://www.un4seen.com/doc/bass/BASS_CONFIG_DEV_BUFFER.html). BASS's own default is 30 ms on Windows and
        /// 40 ms on Linux. A shorter period would allow a shorter buffer on Linux at a higher risk of breaks in the sound;
        /// on Windows the system sets the period.
        /// </summary>
        public const int BufferMs = 20;

        /// <summary>The environment variable that asks for another device buffer, in milliseconds, for a device that breaks up.</summary>
        public const string BufferVariable = "OPENRT_AUDIO_BUFFER_MS";

        // BASS_CONFIG_DEV_TIMEOUT and BASS_DEVICE_REINIT of bass.h, which ManagedBass does not name.
        private const BassOption DeviceTimeout = (BassOption)70;
        private const DeviceInitFlags Reinitialize = (DeviceInitFlags)128;

        // BASS's own buffer, read before the first change: the settings are process-wide.
        private static int? standardBufferMs;

        [DllImport("bass")]
        private static extern int BASS_IsStarted();

        /// <summary>Whether the current thread's device takes sound; false once it has stopped or was paused.</summary>
        public static bool IsStarted => BASS_IsStarted() != 0;

        /// <summary>The buffer <paramref name="value"/> asks for, or <see cref="BufferMs"/> when it is not a positive number.</summary>
        public static int RequestedBuffer(string? value) =>
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int ms) && ms > 0 ? ms : BufferMs;

        /// <summary>
        /// Opens <paramref name="device"/> with a short buffer, or with BASS's own when the device refuses that, and writes
        /// one line to the log about what it asked for and the delay BASS reports. A device that was open already is left as
        /// it is. Returns false with the reason in Bass.LastError.
        /// </summary>
        /// <param name="open">Makes the attempt; BASS's own initialization when null.</param>
        /// <param name="configure">Sets one of BASS's options before an attempt; BASS's own setting when null.</param>
        /// <param name="again">Whether an attempt before this one failed, so that another failure says nothing new.</param>
        public static bool Open(int device, Func<bool>? open = null, Action<BassOption, int>? configure = null, bool again = false)
        {
            open ??= () => Bass.Init(device, 44100, DeviceInitFlags.Default, IntPtr.Zero);
            configure ??= (option, value) => Bass.Configure(option, value);
            var (asked, standard) = Buffers();

            // Device -1 is then the entry that follows the system's default, not the device that is the default now. On Linux
            // BASS always has that entry.
            configure(BassOption.IncludeDefaultDevice, 1);
            // The device stays running in silence and after a timeout, so that a sound never waits for it to start again and
            // every sound is heard after the same delay.
            configure(BassOption.DevNonStop, 1);
            configure(DeviceTimeout, 0);

            foreach (int buffer in new[] { asked, standard })
            {
                configure(BassOption.DeviceBufferLength, buffer);
                if (open())
                {
                    Console.WriteLine(Describe(buffer));
                    return true;
                }
                if (Bass.LastError == Errors.Already) return true;
                if (!again && buffer == asked && asked != standard)
                    Console.WriteLine($"[WARN] ERR_AUDIO_BUFFER_REFUSED: no device with a {buffer} ms buffer ({Bass.LastError}); trying {standard} ms.");
            }

            return false;
        }

        // The buffer to ask a device for, and BASS's own for a device that refuses it.
        private static (int Asked, int Standard) Buffers()
        {
            int standard = standardBufferMs ??= Bass.GetConfig(BassOption.DeviceBufferLength);
            return (RequestedBuffer(Environment.GetEnvironmentVariable(BufferVariable)), standard);
        }

        /// <summary>
        /// Starts <paramref name="device"/> again after it stopped: as it is when the same output is back, otherwise by opening
        /// it anew, which keeps its streams and samples, with the buffers <see cref="Open"/> tries. Any thread may call it.
        /// Returns false with the reason in Bass.LastError.
        /// </summary>
        /// <param name="start">Starts the device as it is; BASS's own start when null.</param>
        /// <param name="reopen">Opens the device anew and starts it; BASS's own initialization when null.</param>
        public static bool Restart(int device, Func<bool>? start = null, Func<bool>? reopen = null)
        {
            start ??= () => Select(device) && Bass.Start();
            reopen ??= () => Bass.Init(device, 44100, Reinitialize, IntPtr.Zero) && (IsStarted || Bass.Start());
            if (start()) return true;

            var (asked, standard) = Buffers();
            foreach (int buffer in new[] { asked, standard })
            {
                Bass.Configure(BassOption.DeviceBufferLength, buffer);
                if (reopen()) return true;
            }
            return false;
        }

        // The current device belongs to each thread, and BASS picks one by itself for a thread that has named none.
        private static bool Select(int device)
        {
            try
            {
                Bass.CurrentDevice = device;
                return true;
            }
            catch (BassException)
            {
                // A device that could not be opened anew may not be named until it is.
                return false;
            }
        }

        // Players share their logs, so the device is told by its kind: its name can hold a person's name and its driver an ID.
        private static string Describe(int bufferMs)
        {
            var info = Bass.Info;
            string kind = "unknown kind";
            if (Bass.CurrentDevice == AudioManager.NoSoundDevice)
                kind = "no sound";
            else if (Bass.GetDeviceInfo(Bass.CurrentDevice, out DeviceInfo device) && device.Type != 0 && Enum.IsDefined(device.Type))
                kind = device.Type.ToString().ToLowerInvariant();

            string driver = OperatingSystem.IsWindows()
                ? info.InitFlags.HasFlag(DeviceInitFlags.DirectSound) ? "DirectSound" : "WASAPI"
                : OperatingSystem.IsMacOS() ? "Core Audio" : "ALSA";

            return $"[INFO] audio output: {kind}, {driver}, {info.SampleRate} Hz, asked for a {Bass.GetConfig(BassOption.DevicePeriod)} ms period " +
                $"and a {bufferMs} ms buffer, delay {info.Latency} ms, smallest buffer {info.MinBufferLength} ms";
        }
    }
}
