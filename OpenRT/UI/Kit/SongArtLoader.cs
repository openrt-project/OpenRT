using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Beatmaps;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// Unpacks the background art of the sets a list is showing, on one worker: only sets that stay asked for reach the disk,
    /// nearest the middle of the list first. A screen asks on every frame for each row without art. Thread-safe.
    /// </summary>
    public sealed class SongArtLoader
    {
        // A row waits this long, asked for without a break, before its archive is opened, so rows passed over by a fast
        // scroll never touch the disk. Rows farther from the middle of the list wait a little longer, which loads the art
        // the player is looking at before the art at the edges.
        private const double RowArtDelayMs = 50.0;
        private const double RowArtDelayPerRowMs = 6.0;
        private const double RowArtDelayMaxMs = 100.0;

        private const double ArtWorkerIdleMs = 500.0;

        // The selected song comes before any row.
        private const int SelectedArtPriority = 1000;

        private readonly string mediaRoot;
        private readonly Action<BeatmapSet>? unpackedSet;
        private readonly object sync = new();
        // Sets whose art is unpacked (or has none to unpack).
        private readonly HashSet<BeatmapSet> unpacked = new(ReferenceEqualityComparer.Instance);
        private readonly ArtLoadQueue<BeatmapSet, BeatmapSet> queue = new(1, ReferenceEqualityComparer.Instance);
        private Task? worker;
        private volatile bool synchronous;

        /// <param name="mediaRoot">Where archives are unpacked to.</param>
        /// <param name="unpackedSet">Called on the worker after a set's art is on disk and marked so.</param>
        public SongArtLoader(string mediaRoot, Action<BeatmapSet>? unpackedSet = null)
        {
            this.mediaRoot = mediaRoot;
            this.unpackedSet = unpackedSet;
        }

        /// <summary>
        /// Unpacks art on the calling thread as soon as it is asked for, for visual snapshots, whose every shot must show the
        /// same art: the caller then runs <see cref="Drain"/> before it draws.
        /// </summary>
        public bool Synchronous
        {
            get => synchronous;
            set => synchronous = value;
        }

        /// <summary>Starts a frame's requests: a set not asked for again during the frame is forgotten.</summary>
        public void BeginFrame() => queue.BeginFrame();

        /// <summary>Forgets every set, for a reloaded library.</summary>
        public void Clear()
        {
            lock (sync) unpacked.Clear();
            queue.Clear();
        }

        /// <summary>Lets the art that a set names and that could not be unpacked be asked for again.</summary>
        public void RetryFailed()
        {
            lock (sync) unpacked.RemoveWhere(LacksItsArt);
        }

        private static bool LacksItsArt(BeatmapSet set) => set.Difficulties.Any(difficulty => difficulty.BackgroundFilePath == null
            && !(string.IsNullOrEmpty(difficulty.BackgroundEntryName) && string.IsNullOrEmpty(set.BackgroundEntryName)));

        /// <summary>Whether the set's art is unpacked, or the set has none to unpack.</summary>
        public bool IsUnpacked(BeatmapSet set)
        {
            lock (sync) return unpacked.Contains(set);
        }

        /// <summary>
        /// Asks for a set's art to be unpacked. A row without art asks on every frame it is on screen; a set that stops being
        /// asked for is dropped from the queue, so only what the player can see or is about to see reaches the disk. The
        /// selected set (<paramref name="distanceFromCentre"/> below zero) goes first and waits as little as any row, so a held
        /// scroll does not unpack every set it highlights; the others go nearest the middle of the list first.
        /// </summary>
        public void Request(BeatmapSet set, int distanceFromCentre)
        {
            if (set.ArchivePath == null) return;
            lock (sync)
            {
                if (unpacked.Contains(set)) return;
                bool selected = distanceFromCentre < 0;
                double settle = Synchronous ? 0.0 : RowArtDelayMs + Math.Min(RowArtDelayMaxMs - RowArtDelayMs, Math.Max(0, distanceFromCentre) * RowArtDelayPerRowMs);
                queue.Want(set, set, NowMs(), settle, selected ? SelectedArtPriority : -distanceFromCentre);
                // A worker that was just finishing when a set was asked for is replaced on a later frame, which asks again.
                if (Synchronous || worker is { IsCompleted: false }) return;
                worker = Task.Run(Drain);
            }
        }

        private static double NowMs() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

        /// <summary>Unpacks the art of the sets that are ready, until none is wanted any more.</summary>
        public void Drain()
        {
            double idleSinceMs = NowMs();
            while (true)
            {
                if (!queue.TryTake(NowMs(), out var set, out _))
                {
                    // Sets still waiting out their delay are polled for. The queue only forgets scrolled-away sets while the
                    // screen draws, so a worker that has found nothing for a while ends instead of polling a screen that is gone.
                    if (Synchronous || queue.Count == 0 || NowMs() - idleSinceMs > ArtWorkerIdleMs) return;
                    Thread.Sleep(10);
                    continue;
                }
                idleSinceMs = NowMs();
                RtmParser.ExtractBackgrounds(set, mediaRoot);
                lock (sync) unpacked.Add(set);
                unpackedSet?.Invoke(set);
                queue.Complete(set);
            }
        }
    }
}
