using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Threading;
using ManagedBass;
using ManagedBass.Fx;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Framework.Bindables;
using OpenRT.Gameplay.Mods;
using OpenRT.Library;

namespace OpenRT.Audio
{
    public class AudioTrack : OpenRT.Timing.IClock, IDisposable
    {
        private readonly int playbackStream;
        public int ChannelHandle => playbackStream;

        // The output of the manager that adopted the track, and whether it is being opened or started: BASS is then asked nothing.
        private OutputAttempt? output;
        private bool OutputBusy => output?.UnderWay == true;
        // Where the track stands while the output is busy.
        private double heldPosition;
        // The track played when its output stopped, so it plays on once there is one again.
        private bool playsOn;
        // Once a stream whose file was given up has stalled or stopped, no more music comes from the file;
        // SoundTouch can still flush a brief tail of buffered samples on EOF without becoming playing again.
        private volatile bool lost;

        private PlaybackState ChannelState()
        {
            PlaybackState state = Bass.ChannelIsActive(playbackStream);
            if (!lost && reads?.GivenUp == true && state is PlaybackState.Stopped or PlaybackState.Stalled)
                lost = true;
            return state;
        }

        public bool IsPlaying => !OutputBusy && !lost && ChannelState() == PlaybackState.Playing;
        public bool IsRunning => IsPlaying;

        /// <summary>Whether the stream has stopped, at its end or on a failure; a paused or waiting stream has not.</summary>
        public bool IsStopped => !OutputBusy && Bass.ChannelIsActive(playbackStream) == PlaybackState.Stopped;

        /// <summary>
        /// Whether the music has played to its end, wherever its file ends: the stream has stopped and the decoder under it has
        /// nothing left. A stream that was stopped on the way still has sound to decode, and one whose device stops by itself is
        /// paused, not stopped (https://www.un4seen.com/doc/bass/BASS_ChannelIsActive.html).
        /// </summary>
        public bool HasEnded
        {
            get
            {
                // The state is asked first: a stream that stops for a failing read was marked as failed before it stopped.
                if (disposed || !IsStopped || ReadFailed) return false;
                int decoder = BassFx.TempoGetSource(playbackStream);
                // A stream without a tempo stream over it decodes for itself, and is stopped before its start as well.
                return decoder != 0
                    ? Bass.ChannelIsActive(decoder) == PlaybackState.Stopped
                    : CurrentTime > Math.Max(0.0, Length - MusicTiming.EndToleranceMs);
            }
        }

        /// <summary>
        /// Whether no more music comes because its file could not be read. BASS never stops an OGG stream whose file gave
        /// nothing since the song was started, and keeps asking for more.
        /// </summary>
        public bool IsLost =>
            ReadFailed && !OutputBusy && (lost || ChannelState() is PlaybackState.Stopped or PlaybackState.Stalled);

        /// <summary>Whether the device the track plays on is still there.</summary>
        public bool HasDevice => !OutputBusy && Bass.GetDeviceInfo(Bass.ChannelGetDevice(playbackStream), out DeviceInfo info) && info.IsEnabled;

        /// <summary>The length in milliseconds; 0 for a file without sound.</summary>
        public double Length { get; }
        public double Rate { get; private set; } = 1.0;

        /// <summary>Whether this track currently keeps its pitch when <see cref="Rate"/> differs from 1.0.</summary>
        public bool PreservePitch { get; private set; } = PlaybackSpeed.DefaultPreservePitch;

        /// <summary>
        /// The position in the song in milliseconds, which is chart time. The tempo stream reports and seeks in
        /// source time whatever the rate or pitch mode, so no rate factor belongs here: at 1.5x the position
        /// advances 1500 ms per real second.
        /// </summary>
        public double CurrentTime
        {
            get
            {
                if (playbackStream == 0) return 0;
                if (OutputBusy) return Volatile.Read(ref heldPosition);
                long bytePos = Bass.ChannelGetPosition(playbackStream);
                if (bytePos < 0) return 0;
                return Bass.ChannelBytes2Seconds(playbackStream, bytePos) * 1000.0;
            }
            set => MoveTo(value);
        }

        private bool MoveTo(double timeMs)
        {
            if (playbackStream == 0) return false;
            if (!OutputBusy) return Place(timeMs);
            Volatile.Write(ref heldPosition, timeMs);
            output!.Do(() => Place(timeMs));
            return true;
        }

        private bool Place(double timeMs) =>
            Bass.ChannelSetPosition(playbackStream, Bass.ChannelSeconds2Bytes(playbackStream, timeMs / 1000.0));

        /// <summary>
        /// Follows <paramref name="attempt"/>: while one is under way, what the track is told waits for its end, and
        /// what it is asked is answered from what it knew before.
        /// </summary>
        internal void Follow(OutputAttempt attempt) => output = attempt;

        /// <summary>
        /// Called before an attempt to start the output again. The track is paused, so that nothing is heard before the result
        /// is taken over: BASS lets everything that played go on as soon as a device starts.
        /// </summary>
        internal void HoldForOutput()
        {
            Volatile.Write(ref heldPosition, CurrentTime);
            if (lost) return;
            PlaybackState state = ChannelState();
            if (lost || state is PlaybackState.Stopped or PlaybackState.Paused) return;
            playsOn = true;
            Bass.ChannelPause(playbackStream);
        }

        /// <summary>
        /// Called once the attempt's result is taken over. A track that played before goes on, if the output takes sound again.
        /// </summary>
        internal void ReleaseFromOutput()
        {
            if (disposed) return;
            Volume = mixGain * fade;
            if (playsOn) Play();
        }

        /// <summary>
        /// Holds the track at <paramref name="timeMs"/>, from where <see cref="Play"/> runs on. False when it did not get there,
        /// because its file could not be read (<see cref="ReadFailed"/>) or BASS refused the place: the track then stands
        /// anywhere, whatever <see cref="CurrentTime"/> says.
        /// </summary>
        public bool HoldAt(double timeMs)
        {
            // A track that plays also fetches the sound of the new place at once, and that read may be tried again.
            Pause();
            reads?.BeginSeek();
            bool there = MoveTo(timeMs);
            reads?.EndSeek();
            return there && !ReadFailed;
        }

        public float Volume
        {
            get
            {
                if (OutputBusy) return mixGain * fade;
                Bass.ChannelGetAttribute(playbackStream, ChannelAttribute.Volume, out float vol);
                return vol;
            }
            private set
            {
                // A freed handle number can be reused by a newer stream, which this write would then change.
                if (disposed || OutputBusy) return;
                Bass.ChannelSetAttribute(playbackStream, ChannelAttribute.Volume, Math.Clamp(value, 0f, 1f));
            }
        }

        private float mixGain = 1f;
        private float fade = 1f;
        private bool disposed;

        /// <summary>
        /// The level the volume sliders give the music, set by the <see cref="AudioManager"/> that adopted the track. The
        /// track plays at this times <see cref="Fade"/>, so a fade and a slider change never overwrite each other.
        /// </summary>
        public float MixGain
        {
            get => mixGain;
            set
            {
                mixGain = Math.Clamp(value, 0f, 1f);
                Volume = mixGain * fade;
            }
        }

        /// <summary>A 0-1 factor on top of <see cref="MixGain"/> for fading the music in and out; 1 when not fading.</summary>
        public float Fade
        {
            get => fade;
            set
            {
                fade = Math.Clamp(value, 0f, 1f);
                Volume = mixGain * fade;
            }
        }

        /// <summary>Raised once when the track is disposed, so the mixer that adopted it lets go of it.</summary>
        internal event Action<AudioTrack>? Disposed;

        // Holds the bytes a stream over memory reads; disposed once the stream is freed.
        private readonly IDisposable? memory;
        private readonly FileReads? reads;

        /// <summary>Whether the track's file could not be read, so that the stream may end before the song does.</summary>
        public bool ReadFailed => reads?.Failed == true;

        public AudioTrack(int handle) : this(handle, null) { }

        internal AudioTrack(int handle, IDisposable? memory, FileReads? reads = null)
        {
            this.memory = memory;
            this.reads = reads;
            playbackStream = handle;
            long lengthBytes = Bass.ChannelGetLength(handle);
            // BASS answers -1 for a stream with nothing in it, which converts to an enormous length.
            Length = lengthBytes > 0 ? Bass.ChannelBytes2Seconds(handle, lengthBytes) * 1000.0 : 0.0;
        }

        /// <summary>Starts or resumes the track. False when BASS refuses, as it does while the output is stopped.</summary>
        public bool Play(bool restart = false)
        {
            if (playbackStream == 0 || OutputBusy || lost || !Bass.ChannelPlay(playbackStream, restart)) return false;
            playsOn = false;
            return true;
        }

        public void Pause()
        {
            playsOn = false;
            // A track is held paused while its output is busy.
            if (playbackStream != 0 && !OutputBusy)
                Bass.ChannelPause(playbackStream);
        }

        public void Stop()
        {
            playsOn = false;
            if (playbackStream != 0)
                Call(() => Bass.ChannelStop(playbackStream));
        }

        private void Call(Action call)
        {
            if (output == null) call();
            else output.Do(call);
        }

        public void SetRate(double rate, bool preservePitch = true)
        {
            Rate = Math.Clamp(rate, 0.25, 4.0);
            PreservePitch = preservePitch;
            if (playbackStream != 0) Call(() => ApplyRate(preservePitch));
        }

        private void ApplyRate(bool preservePitch)
        {
            if (preservePitch)
            {
                Bass.ChannelGetInfo(playbackStream, out var info);
                if (info.Frequency > 0)
                {
                    Bass.ChannelSetAttribute(playbackStream, ChannelAttribute.Frequency, (float)info.Frequency);
                }
                float tempoPercent = (float)((Rate - 1.0) * 100.0);
                Bass.ChannelSetAttribute(playbackStream, ChannelAttribute.Tempo, tempoPercent);
            }
            else
            {
                Bass.ChannelSetAttribute(playbackStream, ChannelAttribute.Tempo, 0f);
                Bass.ChannelGetInfo(playbackStream, out var info);
                if (info.Frequency > 0)
                {
                    float targetFreq = (float)(info.Frequency * Rate);
                    Bass.ChannelSetAttribute(playbackStream, ChannelAttribute.Frequency, targetFreq);
                }
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            // The mixer lets go before the stream is freed, so no slider change can reach a freed handle.
            Disposed?.Invoke(this);
            Call(() =>
            {
                if (playbackStream != 0)
                    Bass.StreamFree(playbackStream);
                memory?.Dispose();
            });
        }
    }

    public class SampleChannel : IDisposable
    {
        private readonly int sampleHandle;

        public SampleChannel(int sampleHandle)
        {
            this.sampleHandle = sampleHandle;
        }

        public void Play(float volume = 1.0f)
        {
            if (sampleHandle == 0) return;
            int ch = Bass.SampleGetChannel(sampleHandle);
            if (ch != 0)
            {
                Bass.ChannelSetAttribute(ch, ChannelAttribute.Volume, Math.Clamp(volume, 0f, 1f));
                Bass.ChannelPlay(ch, true);
            }
        }

        public void Dispose()
        {
            if (sampleHandle != 0)
                Bass.SampleFree(sampleHandle);
        }
    }

    public class AudioManager : IDisposable, ISamplePlayer
    {
        public BindableDouble MasterVolume { get; } = new(100.0, 0.0, 100.0);
        public BindableDouble MusicVolume { get; } = new(100.0, 0.0, 100.0);
        public BindableDouble HitsoundVolume { get; } = new(100.0, 0.0, 100.0);
        public BindableDouble ButtonVolume { get; } = new(100.0, 0.0, 100.0);

        /// <summary>Whether audio keeps its pitch when playback speed differs from 1.00x (defaults to keep pitch).</summary>
        public BindableBool PreservePitch { get; } = new(PlaybackSpeed.DefaultPreservePitch);

        /// <summary>
        /// Silences every sound while true without touching the volume sliders, so unmuting brings back the levels the player
        /// set. Not saved: a session starts unmuted.
        /// </summary>
        public BindableBool Muted { get; } = new(false);

        private readonly ConcurrentDictionary<string, SampleChannel> sampleCache = new();
        private readonly ConcurrentDictionary<AudioTrack, byte> adoptedTracks = new();
        // Tracks load on worker threads while sliders change on the update thread; the lock keeps a track that is just being
        // adopted from taking a level that a slider or mute change has already replaced.
        private readonly object mixLock = new();
        // Tracks load on worker threads, which ask while the update thread takes over a device that came later.
        private volatile bool initialized;
        public bool IsInitialized => initialized;

        /// <summary>BASS's request for the system's default output device.</summary>
        public const int SystemDefaultDevice = -1;

        /// <summary>
        /// BASS's "No sound" device: it plays nothing but runs streams, tempo changes, syncs and samples in real time, so
        /// positions and rates behave as they do on a sound card.
        /// </summary>
        public const int NoSoundDevice = 0;

        /// <summary>
        /// The device a manager opens when its constructor is not given one. Visual snapshots and tests set it to
        /// <see cref="NoSoundDevice"/> before the first manager exists; the game leaves it at the system default.
        /// </summary>
        public static int DefaultDevice { get; set; } = SystemDefaultDevice;

        /// <summary>The BASS device this manager's streams and samples are created on; meaningful when <see cref="IsInitialized"/>.</summary>
        public int Device { get; private set; } = SystemDefaultDevice;

        /// <summary>The name BASS gives <see cref="Device"/>, or an empty string when it is not initialized.</summary>
        public string DeviceName { get; private set; } = "";

        /// <param name="device">The BASS device to open; <see cref="DefaultDevice"/> when null.</param>
        public AudioManager(int? device = null)
        {
            MasterVolume.ValueChanged += _ => ApplyMusicVolume();
            MusicVolume.ValueChanged += _ => ApplyMusicVolume();
            Muted.ValueChanged += _ => ApplyMusicVolume();

            requestedDevice = device;
            try
            {
                // An MP3 that does not state its encoder's delay starts where the file's own sound starts. BASS otherwise takes
                // 529 samples off it (about 12 ms at 44.1 kHz), and whatever an iTunSMPB tag says, while charts of other games,
                // such as osu!'s, are timed to the file as it is (https://github.com/ppy/osu-framework sets the same option,
                // BASS_CONFIG_MP3_OLDGAPS). A file with a LAME header starts the same either way.
                Bass.Configure((ManagedBass.Configuration)68, true);
                var opened = OpenDevice(again: false);
                if (opened.Ok) UseOpened(opened);
                else Console.WriteLine($"[WARN] ERR_AUDIO_INIT_FAILED: Bass.Init failed with error {opened.Reason}. Audio playback may be unavailable.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[WARN] ERR_AUDIO_INIT_EXCEPTION: exception initializing BASS audio: {ex.Message}");
                // Without the library there is no device to look for later either.
                outputTriedMs = double.PositiveInfinity;
            }
        }

        private readonly int? requestedDevice;

        // Opens the device on the calling thread and changes nothing of the manager.
        private OutputAttempt.Result OpenDevice(bool again)
        {
            int requested = requestedDevice ?? DefaultDevice;
            if (!OpenNewDevice(requested, again)) return new OutputAttempt.Result(false, Bass.LastError.ToString());

            // BASS initialization is process-wide, and the current device belongs to each thread. Another manager (a
            // test fixture's, a second device) may have changed it, so this manager names its own device explicitly.
            if (requested != SystemDefaultDevice) Bass.CurrentDevice = requested;
            int device = Bass.CurrentDevice;
            string name = Bass.GetDeviceInfo(device, out DeviceInfo info) ? info.Name ?? "" : "";
            return new OutputAttempt.Result(true, Device: device, DeviceName: name);
        }

        private void UseOpened(OutputAttempt.Result opened)
        {
            Device = opened.Device;
            DeviceName = opened.DeviceName;
            initialized = true;
        }

        // How often a device that stopped is started again, and how often one is looked for when there was none.
        private const double RestartEveryMs = 500.0;
        private const double OpenEveryMs = 2000.0;
        private double outputTriedMs = double.NegativeInfinity;
        private volatile bool outputLost;
        private bool failureLogged;
        private readonly OutputAttempt attempt = new();

        /// <summary>
        /// Whether there is a device that takes sound, as of the last <see cref="FollowOutput"/>. False when none could be
        /// opened, and from the moment one stopped until it was seen running again.
        /// </summary>
        public bool HasOutput => initialized && !outputLost;

        /// <summary>
        /// Whether a device is being opened or started in the background, or was and is not taken over yet. Nothing plays and
        /// no track opens meanwhile.
        /// </summary>
        public bool OutputBusy => attempt.UnderWay;

        /// <summary>
        /// Whether the background is still inside BASS, for as long as a driver likes. Whoever closes the game then leaves
        /// every track, every sound and the device to the end of the process.
        /// </summary>
        public bool IsOpeningOutput => attempt.Runs;

        /// <summary>Whether a track or sample can be made now.</summary>
        internal bool CanLoad => initialized && !attempt.UnderWay;

        /// <summary>Opens a device that was not open yet; a test puts one that takes its time in its place.</summary>
        internal Func<int, bool, bool> OpenNewDevice { get; set; } = (device, again) => AudioOutput.Open(device, again: again);

        /// <summary>Starts a device that stopped; a test puts one that stays away in its place.</summary>
        internal Func<int, bool> RestartDevice { get; set; } = device => AudioOutput.Restart(device);

        /// <summary>Makes <paramref name="call"/>, which belongs to the output, now or once the output is not busy any more.</summary>
        internal void WhenOutputIsFree(Action call) => attempt.Do(call);

        /// <summary>
        /// Takes over what the background has opened or started, and looks whether the device still takes sound. It waits for
        /// nothing. Returns true when a device was found stopped that took sound until then, as BASS stops one that goes away.
        /// Call it regularly from one thread, the one that also calls <see cref="RestoreOutput"/>.
        /// </summary>
        /// <param name="join">
        /// Whether a finished attempt may be taken over now. A play that goes on in silence keeps it waiting, so that no sound
        /// sets in under it.
        /// </param>
        public bool FollowOutput(bool join = true)
        {
            bool started = false;
            if (attempt.UnderWay)
            {
                if (!join || attempt.Take() is not { } result) return false;
                started = TakeOver(result);
            }
            if (!initialized) return false;

            UseDevice();
            if (AudioOutput.IsStarted)
            {
                if (started) Console.WriteLine("[INFO] audio output started again");
                // A device can also start by itself, and what was held for an attempt before goes on then as well.
                if (outputLost) ReleaseTracks();
                outputLost = false;
                return false;
            }
            if (outputLost) return false;
            outputLost = true;
            failureLogged = false;
            return true;
        }

        // Whether a device that had stopped was started. It counts as an output once it is seen running.
        private bool TakeOver(OutputAttempt.Result result)
        {
            if (!initialized)
            {
                if (!result.Ok) return false;
                UseOpened(result);
                outputLost = true;
                Console.WriteLine("[INFO] audio output found");
                return false;
            }

            // A device that stays away is tried again and again, and logged once.
            if (!result.Ok && !failureLogged)
            {
                failureLogged = true;
                Console.WriteLine($"[WARN] ERR_AUDIO_OUTPUT_LOST: the audio output stopped and does not start: {result.Reason}");
            }
            ReleaseTracks();
            return result.Ok;
        }

        private void ReleaseTracks()
        {
            lock (mixLock)
            {
                foreach (var track in adoptedTracks.Keys) track.ReleaseFromOutput();
            }
        }

        /// <summary>
        /// Begins to start the device that stopped, or to look for one when there was none, in the background, unless that is
        /// under way or was tried a moment ago. The streams and samples are kept. <see cref="FollowOutput"/> takes the result over.
        /// </summary>
        /// <param name="nowMs">Wall-clock time in milliseconds.</param>
        public void RestoreOutput(double nowMs)
        {
            if (HasOutput || attempt.UnderWay || nowMs - outputTriedMs < (initialized ? RestartEveryMs : OpenEveryMs)) return;
            outputTriedMs = nowMs;
            if (!initialized)
            {
                attempt.Begin(() => OpenDevice(again: true));
                return;
            }

            int device = Device;
            var restart = RestartDevice;
            // A worker that sets the level of a new track under this lock either has done so, or finds the output busy.
            lock (mixLock)
            {
                foreach (var track in adoptedTracks.Keys) track.HoldForOutput();
                attempt.Begin(() => restart(device)
                    ? new OutputAttempt.Result(true)
                    : new OutputAttempt.Result(false, Bass.LastError.ToString()));
            }
        }

        /// <summary>
        /// Makes the calling thread create its next stream or sample on this manager's device. Tracks load on worker threads,
        /// whose current device is whatever BASS gave them, not necessarily the device this manager opened. When BASS refuses
        /// the switch (the device was freed) the thread keeps its device and the failure is logged.
        /// </summary>
        internal void UseDevice()
        {
            try
            {
                if (Bass.CurrentDevice != Device) Bass.CurrentDevice = Device;
            }
            catch (BassException ex)
            {
                Console.WriteLine($"[WARN] ERR_AUDIO_DEVICE_SELECT_FAILED: device {Device}: {ex.Message}");
            }
        }

        /// <summary>
        /// The track of <paramref name="set"/>'s music, decoded as its chart times expect it; null when there is none to open.
        /// The first call for a set may read the set's files.
        /// </summary>
        public AudioTrack? LoadMusic(BeatmapSet set) => LoadMusic(set, difficulty: null);

        /// <summary>
        /// The track of <paramref name="difficulty"/>'s music (or <paramref name="set"/>'s when null), decoded as its chart
        /// times expect it; null when there is none to open. The first call for a set may read the set's files.
        /// </summary>
        public AudioTrack? LoadMusic(BeatmapSet set, BeatmapDifficulty? difficulty) =>
            !CanLoad || (difficulty == null ? set.AudioFilePath : set.AudioFileOf(difficulty)) is not { Length: > 0 } path
                ? null
                : LoadTrack(path, AudioReaders.Of(set));

        /// <summary>Opens the files songs are read from; a test puts one that fails in their place.</summary>
        internal Func<string, Stream> OpenSong { get; set; } = SongFiles.OpenShared;

        public AudioTrack? LoadTrack(string filePath, AudioReader reader = AudioReader.Default)
        {
            if (!CanLoad || !File.Exists(filePath)) return null;
            UseDevice();
            var reads = new FileReads();

            // Decode parent stream for tempo/frequency manipulation
            int decodeStream = OpenFileStream(filePath, BassFlags.Decode | BassFlags.Prescan, reader, OpenSong, reads);
            if (decodeStream == 0)
            {
                Console.WriteLine($"[ERROR] Failed to load stream {Path.GetFileName(filePath)}: {Bass.LastError}");
                return null;
            }

            // Create tempo stream on top of decoded source stream
            int playback = BassFx.TempoCreate(decodeStream, BassFlags.Default | BassFlags.FxFreeSource);
            if (playback == 0)
            {
                Console.WriteLine($"[WARN] BassFx.TempoCreate failed ({Bass.LastError}). Falling back to regular playback stream.");
                // The decoding stream holds the file open until it is freed.
                Bass.StreamFree(decodeStream);
                playback = OpenFileStream(filePath, BassFlags.Default, reader, OpenSong, reads);
                if (playback == 0) return null;
            }

            reads.Opened();
            return Adopt(new AudioTrack(playback, null, reads));
        }

        // The files BASS reads and what it calls to read them, held until it has called Close: ManagedBass lets go of its own
        // reference when it hears that a stream is freed, which can be before BASS has closed the file.
        private static readonly ConcurrentDictionary<Stream, FileProcedures> HeldFiles = new();

        /// <summary>Whether BASS still has <paramref name="file"/>, given to <see cref="OpenStream"/>, open.</summary>
        internal static bool Holds(Stream file) => HeldFiles.ContainsKey(file);

        // A stream that reads the file as it plays, through a handle that lets other programs write and delete it, which
        // a path given to BASS does not promise: a song can be another game's. Returns 0 when there is no stream, with the
        // reason in Bass.LastError, or logged when the file did not open.
        internal static int OpenFileStream(string path, BassFlags flags, AudioReader reader = AudioReader.Default,
            Func<string, Stream>? open = null, FileReads? reads = null)
        {
            Stream file;
            try
            {
                file = open == null ? SongFiles.OpenShared(path) : open(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[ERROR] ERR_AUDIO_FILE_UNREADABLE: {Path.GetFileName(path)}: {WithoutFolders(ex.Message, path)}");
                return 0;
            }

            return OpenStream(reader == AudioReader.StepMania ? StepManiaMp3.Read(file) : file, flags, reads);
        }

        /// <summary>
        /// A stream that reads <paramref name="file"/>, which is disposed when the stream is freed. Returns 0, the file
        /// disposed, when BASS makes none.
        /// </summary>
        internal static int OpenStream(Stream file, BassFlags flags, FileReads? reads = null)
        {
            FileProcedures procedures = ReadThrough(file, reads);
            HeldFiles[file] = procedures;
            int stream = Bass.CreateStream(StreamSystem.NoBuffer, flags, procedures);
            if (stream == 0) Close(file);
            return stream;
        }

        private static void Close(Stream file)
        {
            file.Dispose();
            HeldFiles.TryRemove(file, out _);
        }

        // What a file throws that cannot be read. .NET closes a file whose handle the system calls invalid, as after a dropped
        // network connection, and has an exception of its own for a read that the system cancels.
        private static bool IsReadFailure(Exception ex) =>
            ex is IOException or UnauthorizedAccessException or ObjectDisposedException or OperationCanceledException;

        // BASS calls these from its own threads. An exception must not cross back into it, which would end the game, so a
        // file that stops being readable, such as one on a drive that is unplugged, ends the song instead.
        internal static FileProcedures ReadThrough(Stream file, FileReads? reads = null)
        {
            var went = reads ?? new FileReads();
            int failureLogged = 0;
            long length = 0;
            // Where the next read begins. The file itself cannot tell once it is closed.
            long place = 0;
            // BASS is done with the file, so nothing that fails from now on is a fault of the song.
            bool released = false;

            // The longest the file has been. BASS asks before its first read, and after a read that gave nothing: a drive that
            // does not answer, or a file that is being written again, must not look like the end of the song then.
            long LongestLength()
            {
                if (went.GivenUp) return length;
                try
                {
                    length = Math.Max(length, file.Length);
                }
                catch (Exception ex) when (IsReadFailure(ex))
                {
                    // The length it had stands.
                }
                return length;
            }

            // BASS makes no stream of an empty file, so a drive that fails to answer once is asked twice.
            LongestLength();

            // BASS may ask again after a failure, so only the first is logged. That a file is closed says nothing: the failure
            // that closed it came before.
            int NotRead(Exception failure, long began)
            {
                if (Volatile.Read(ref released)) return -1;
                if (failure is not ObjectDisposedException && Interlocked.Exchange(ref failureLogged, 1) == 0)
                    LogReadFailure(file, failure);
                return went.NotRead(Stopwatch.GetElapsedTime(began));
            }

            return new FileProcedures
            {
                Close = _ =>
                {
                    Volatile.Write(ref released, true);
                    Close(file);
                },
                Length = _ => LongestLength(),
                // -1 is the end of an unbuffered stream; 0 makes BASS ask again.
                Read = (buffer, count, _) =>
                {
                    if (went.GivenUp) return -1;
                    long began = Stopwatch.GetTimestamp();
                    try
                    {
                        int read;
                        unsafe
                        {
                            read = file.Read(new Span<byte>((void*)buffer, count));
                        }
                        place += read;

                        // A file that is being written again gives nothing where the song was.
                        if (read == 0 && count > 0 && place < length)
                            return NotRead(new IOException("the file has become shorter"), began);
                        went.Succeeded();
                        return read;
                    }
                    catch (Exception ex) when (IsReadFailure(ex))
                    {
                        // A song that has been read whole misses nothing.
                        return length > 0 && place >= length ? -1 : NotRead(ex, began);
                    }
                },
                Seek = (offset, _) =>
                {
                    if (went.GivenUp) return false;
                    long began = Stopwatch.GetTimestamp();
                    try
                    {
                        // A file on a drive that is away cannot tell its length, and one that has become shorter fails as it is
                        // read, so only a place past the length it had needs the question.
                        if (offset < 0 || (offset > length && offset > LongestLength())) return false;
                        file.Position = offset;
                        place = offset;
                        return true;
                    }
                    catch (Exception ex) when (IsReadFailure(ex))
                    {
                        NotRead(ex, began);
                        return false;
                    }
                }
            };
        }

        // Players share their logs, and .NET puts a file's whole path into its messages, so only the name is written. The
        // message has the path as the system spells it, which can differ from the one the file was opened by.
        private static string WithoutFolders(string message, string path)
        {
            string name = Path.GetFileName(path);
            return message.Replace(Path.GetFullPath(path), name).Replace(path, name);
        }

        private static void LogReadFailure(Stream file, Exception failure)
        {
            string name = "a file in memory";
            string message = failure.Message;
            if ((file is StepManiaMp3.ChangedStream changed ? changed.Inner : file) is FileStream opened)
            {
                name = Path.GetFileName(opened.Name);
                message = WithoutFolders(message, opened.Name);
            }

            Console.WriteLine($"[ERROR] ERR_AUDIO_READ_FAILED: {name}: {message}");
        }

        /// <summary>
        /// A track that plays an audio file held in memory, such as a mixed set of key sounds, with the same playback, seeking
        /// and speed control as one loaded from disk. The track uses <paramref name="file"/> until it is disposed, so the
        /// caller must not change it. Returns null when there is no device or BASS cannot read the bytes.
        /// </summary>
        public AudioTrack? LoadTrack(byte[] file)
        {
            if (!CanLoad) return null;
            UseDevice();

            AudioTrack? track = OpenMemoryTrack(file, BassFlags.Default, out Errors error);
            if (track == null)
            {
                Console.WriteLine($"[ERROR] ERR_AUDIO_MEMORY_TRACK_FAILED: {file.Length} bytes: {error}");
                return null;
            }

            return Adopt(track);
        }

        /// <summary>
        /// The track over a file in memory that <see cref="LoadTrack(byte[])"/> plays, without the volume sliders; with
        /// <see cref="BassFlags.Decode"/> its tempo stream is read instead of played. BASS reads <paramref name="file"/> where
        /// it is, so the track keeps it pinned until it is disposed. Returns null when BASS cannot make it, with the reason in
        /// <paramref name="error"/>.
        /// </summary>
        internal static AudioTrack? OpenMemoryTrack(byte[] file, BassFlags flags, out Errors error)
        {
            // Not the byte[] overload of CreateStream, for the reason PcmAudio gives.
            var pin = new GCPin(file);
            int source = Bass.CreateStream(pin.Pointer, 0, file.Length, BassFlags.Decode | BassFlags.Prescan);
            error = Bass.LastError;
            int tempo = 0;
            if (source != 0)
            {
                tempo = BassFx.TempoCreate(source, flags | BassFlags.FxFreeSource);
                error = Bass.LastError;
                // The reason is read before this, because a call that succeeds replaces it.
                if (tempo == 0) Bass.StreamFree(source);
            }

            if (tempo != 0) return new AudioTrack(tempo, pin);
            pin.Dispose();
            return null;
        }

        /// <summary>
        /// Puts <paramref name="track"/> under the volume sliders: its <see cref="AudioTrack.MixGain"/> follows Master, Music
        /// and <see cref="Muted"/> until the track is disposed. Returns the track.
        /// </summary>
        public AudioTrack Adopt(AudioTrack track)
        {
            lock (mixLock)
            {
                if (adoptedTracks.TryAdd(track, 0))
                {
                    track.Follow(attempt);
                    track.Disposed += Release;
                    track.MixGain = GetEffectiveMusicVolume();
                }
            }
            return track;
        }

        private void Release(AudioTrack track)
        {
            lock (mixLock) adoptedTracks.TryRemove(track, out _);
        }

        private void ApplyMusicVolume()
        {
            lock (mixLock)
            {
                float gain = GetEffectiveMusicVolume();
                foreach (var track in adoptedTracks.Keys) track.MixGain = gain;
            }
        }

        public SampleChannel? LoadSample(string key, string filePath)
        {
            if (!CanLoad || !File.Exists(filePath)) return null;

            if (sampleCache.TryGetValue(key, out var existing))
                return existing;
            UseDevice();

            int sample = Bass.SampleLoad(filePath, 0, 0, 16, BassFlags.Default);
            if (sample == 0)
            {
                Console.WriteLine($"[WARN] Bass.SampleLoad failed for '{key}' ({Path.GetFileName(filePath)}): {Bass.LastError}");
                return null;
            }

            var channel = new SampleChannel(sample);
            sampleCache[key] = channel;
            return channel;
        }

        /// <summary>Whether a sample is loaded as <paramref name="key"/>.</summary>
        internal bool HasSample(string key) => sampleCache.ContainsKey(key);

        public void PlaySample(string key, float volumeScale = 1.0f)
        {
            if (!HasOutput || attempt.UnderWay) return;
            if (sampleCache.TryGetValue(key, out var channel))
            {
                float baseVol = key switch
                {
                    "buttonsound" => GetEffectiveButtonVolume(),
                    _ => GetEffectiveHitsoundVolume()
                };
                float volume = baseVol * volumeScale;
                // A silent play would still take one of the sample's few channels from audible ones.
                if (volume <= 0f) return;
                channel.Play(volume);
            }
        }

        /// <summary>The loudness range a volume slider covers: 100% is 0 dB, 1% is about −40 dB, 0% is silent.</summary>
        public const double SliderRangeDb = 40.0;

        /// <summary>
        /// The mix's level with every slider at 100%: 6 dB below full scale, so a full-scale track and a hitsound together
        /// reach full scale rather than clip, and full volume is comfortable rather than as loud as the track was mastered.
        /// </summary>
        public const double HeadroomDb = -6.0;

        /// <summary>
        /// A volume slider's level in decibels. Hearing is logarithmic, so a slider that moves the level in dB changes the
        /// loudness evenly along its travel; one that scales amplitude puts most of the audible change in its bottom fifth.
        /// Negative infinity at 0%.
        /// </summary>
        public static double SliderDb(double percent) =>
            percent <= 0.0 ? double.NegativeInfinity : (Math.Min(percent, 100.0) / 100.0 - 1.0) * SliderRangeDb;

        /// <summary>The amplitude for a channel at <paramref name="channelPercent"/> under the master slider, with the mix headroom.</summary>
        public static float Gain(double masterPercent, double channelPercent)
        {
            double db = SliderDb(masterPercent) + SliderDb(channelPercent) + HeadroomDb;
            return double.IsNegativeInfinity(db) ? 0f : (float)Math.Pow(10.0, db / 20.0);
        }

        public float GetEffectiveMusicVolume() => Muted.Value ? 0f : Gain(MasterVolume.Value, MusicVolume.Value);
        public float GetEffectiveHitsoundVolume() => Muted.Value ? 0f : Gain(MasterVolume.Value, HitsoundVolume.Value);
        public float GetEffectiveButtonVolume() => Muted.Value ? 0f : Gain(MasterVolume.Value, ButtonVolume.Value);

        /// <summary>
        /// Frees every track, every sample and the device, or nothing while the background is still inside BASS
        /// (<see cref="IsOpeningOutput"/>).
        /// </summary>
        public void Dispose()
        {
            if (attempt.Runs) return;
            if (attempt.Take() is { Ok: true } result && !initialized) UseOpened(result);

            foreach (var track in adoptedTracks.Keys)
                track.Dispose();
            adoptedTracks.Clear();

            foreach (var kvp in sampleCache)
                kvp.Value.Dispose();
            sampleCache.Clear();

            // On Linux, BASS_Free tears down ALSA's global configuration, which unloads ALSA plugin
            // libraries (snd_config_update_free_global -> dlclose) and can crash the process on exit
            // (seen with the PipeWire ALSA plugin). Streams and samples are freed above; the device is
            // released when the process ends.
            if (IsInitialized && !OperatingSystem.IsLinux())
            {
                UseDevice();
                Bass.Free();
            }
        }
    }
}
