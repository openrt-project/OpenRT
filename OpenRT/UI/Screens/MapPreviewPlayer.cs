using System;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Audio;
using OpenRT.MapDownloads;

namespace OpenRT.UI.Screens
{
    /// <summary>The music of the menus, which a preview borrows the speakers from.</summary>
    public interface IPreviewMusic
    {
        /// <summary>Stops the menus' music, to be given back later.</summary>
        void Hold();

        /// <summary>
        /// Called each tick while a preview sounds: a song that started meanwhile is held too. False once the player has started
        /// the music again, which ends the preview.
        /// </summary>
        bool Keep();

        /// <summary>Gives back what <see cref="Hold"/> stopped.</summary>
        void Return();
    }

    /// <summary>
    /// The one preview that can sound: its part of the music is read and opened on workers, and the menus' music makes way only
    /// once there is something to hear. Every member is called on the update thread.
    /// </summary>
    public sealed class MapPreviewPlayer : IDisposable
    {
        private const double FadeInMs = 150.0;
        private const double FadeOutMs = 400.0;

        private readonly IMapServer server;
        private readonly Func<byte[], AudioTrack?> load;
        private readonly IPreviewMusic music;
        private readonly Action<MapFault?> failed;
        private readonly Action<string> log;

        private CancellationTokenSource? cancel;
        private Task<MapAnswer<PreviewClip>>? reading;
        private Task<AudioTrack?>? opening;
        private double startMs;
        private AudioTrack? track;
        private double startedAtMs;
        private bool holding;
        private double progress;

        /// <param name="failed">Told why a preview did not play: what the server answered, or null when the sound could not be opened.</param>
        public MapPreviewPlayer(IMapServer server, Func<byte[], AudioTrack?> load, IPreviewMusic music, Action<MapFault?> failed,
            Action<string> log)
        {
            this.server = server;
            this.load = load;
            this.music = music;
            this.failed = failed;
            this.log = log;
        }

        /// <summary>The map whose preview is being fetched or played; null without one.</summary>
        public long? Number { get; private set; }

        /// <summary>Whether it can be heard now.</summary>
        public bool Sounding => track != null;

        /// <summary>How far the preview has played, from 0 to 1. Safe to read from the draw thread.</summary>
        public double Progress => Volatile.Read(ref progress);

        /// <summary>Starts the preview of <paramref name="map"/>, or stops it when it is the one on.</summary>
        public void Toggle(ListedMap map)
        {
            if (Number == map.Number)
            {
                Stop();
                return;
            }
            // The music stays held from one preview to the next.
            Drop();
            if (map.Music is not { } sha)
            {
                Release();
                failed(null);
                return;
            }
            Number = map.Number;
            var source = new CancellationTokenSource();
            cancel = source;
            var token = source.Token;
            var previewMs = map.PreviewMilliseconds;
            long length = map.LengthSeconds;
            reading = Task.Run(() => PreviewClip.ReadAsync(server, sha, previewMs, length, token), token);
        }

        public void Stop()
        {
            Drop();
            Release();
        }

        /// <summary>Takes what the workers finished and moves a sounding preview on (each tick).</summary>
        public void Update(double nowMs)
        {
            if (reading is { IsCompleted: true } read)
            {
                reading = null;
                Take(read);
            }
            if (opening is { IsCompleted: true } opened)
            {
                opening = null;
                Play(opened, nowMs);
            }
            if (track == null) return;

            double elapsed = nowMs - startedAtMs;
            if (!music.Keep() || elapsed >= PreviewClip.PlayMs || (elapsed > FadeOutMs && !track.IsPlaying))
            {
                Stop();
                return;
            }
            track.Fade = (float)Math.Clamp(Math.Min(elapsed / FadeInMs, (PreviewClip.PlayMs - elapsed) / FadeOutMs), 0.0, 1.0);
            Volatile.Write(ref progress, Math.Clamp(elapsed / PreviewClip.PlayMs, 0.0, 1.0));
        }

        public void Dispose() => Stop();

        private void Take(Task<MapAnswer<PreviewClip>> read)
        {
            if (read.IsCanceled) return;
            if (read.IsFaulted)
            {
                Fail(null, $"ERR_MAPS_PREVIEW_FAILED: {read.Exception!.GetBaseException().Message}");
                return;
            }
            if (read.Result is MapAnswer<PreviewClip>.Failed { Failure: var failure })
            {
                Fail(failure.Fault, $"{failure.Code}: a preview");
                return;
            }
            var clip = ((MapAnswer<PreviewClip>.Ok)read.Result).Value;
            startMs = clip.StartMs;
            var open = load;
            opening = Task.Run(() => open(clip.Bytes));
        }

        private void Play(Task<AudioTrack?> opened, double nowMs)
        {
            if (opened.IsFaulted || opened.Result is not { } made)
            {
                Fail(null, "ERR_MAPS_PREVIEW_UNPLAYABLE: the sound could not be opened");
                return;
            }
            if (!holding)
            {
                music.Hold();
                holding = true;
            }
            track = made;
            made.Fade = 0f;
            made.CurrentTime = startMs < made.Length ? Math.Max(0.0, startMs) : 0.0;
            made.Play();
            startedAtMs = nowMs;
            Volatile.Write(ref progress, 0.0);
        }

        private void Fail(MapFault? fault, string detail)
        {
            log($"[WARN] {detail}");
            Stop();
            failed(fault);
        }

        // Ends the preview on its way or playing, and leaves the music as it is.
        private void Drop()
        {
            Number = null;
            cancel?.Cancel();
            cancel?.Dispose();
            cancel = null;
            reading = null;
            // A sound still being opened is let go as soon as it is there.
            opening?.ContinueWith(done =>
            {
                if (done.IsCompletedSuccessfully) done.Result?.Dispose();
            }, TaskScheduler.Default);
            opening = null;
            if (track != null)
            {
                track.Stop();
                track.Dispose();
                track = null;
            }
            Volatile.Write(ref progress, 0.0);
        }

        private void Release()
        {
            if (!holding) return;
            holding = false;
            music.Return();
        }
    }
}
