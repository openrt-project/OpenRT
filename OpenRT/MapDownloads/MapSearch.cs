using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace OpenRT.MapDownloads
{
    public enum SearchPhase
    {
        /// <summary>Nothing has been asked.</summary>
        Idle,

        /// <summary>The first page of the query is on its way.</summary>
        Loading,

        /// <summary>A further page is on its way; the maps so far stay.</summary>
        LoadingMore,

        /// <summary>The list shows what the query found, which can be nothing.</summary>
        Ready,

        /// <summary>The last question failed; <see cref="MapSearchState.Failure"/> says why.</summary>
        Failed
    }

    /// <summary>What a list of maps holds now. A new object replaces it at every change.</summary>
    /// <param name="Query">The query the maps belong to; null before the first.</param>
    /// <param name="CloseMatches">Maps spelled like a search that found none.</param>
    /// <param name="HasMore">Whether <see cref="MapSearch.LoadMore"/> can add maps.</param>
    /// <param name="Failure">Why the last question failed; null unless <see cref="SearchPhase.Failed"/>.</param>
    /// <param name="RetryAt">When a question the server asked to wait with is sent again; null when none waits.</param>
    public sealed record MapSearchState(
        MapQuery? Query,
        SearchPhase Phase,
        IReadOnlyList<ListedMap> Maps,
        IReadOnlyList<ListedMap> CloseMatches,
        bool HasMore,
        MapFailure? Failure,
        DateTimeOffset? RetryAt)
    {
        public static MapSearchState Empty { get; } = new(null, SearchPhase.Idle, Array.Empty<ListedMap>(), Array.Empty<ListedMap>(), false, null, null);
    }

    /// <summary>
    /// The list of maps behind the page that shows them. Every member is called on the update thread. A changed query cancels
    /// the one before, and only the answer to the latest question is ever taken, so a late one never replaces a newer one.
    /// </summary>
    public sealed class MapSearch : IDisposable
    {
        private readonly IMapServer server;
        private readonly Func<DateTimeOffset> clock;
        private readonly Action<string> log;

        private Task<MapAnswer<MapPage>>? asking;
        private CancellationTokenSource? cancel;
        private Task<MapAnswer<MapCounts>>? counting;
        private CancellationTokenSource? cancelCounts;

        // The cursor of the page being asked for, null for the first; and the cursor the next page starts after.
        private string? asked;
        private string? next;
        // Until when the server asked to be left alone, which holds for any query.
        private DateTimeOffset quietUntil;

        public MapSearch(IMapServer server, Func<DateTimeOffset> clock, Action<string> log)
        {
            this.server = server;
            this.clock = clock;
            this.log = log;
        }

        public MapSearchState State { get; private set; } = MapSearchState.Empty;

        /// <summary>The modes and games the server has maps of; null until it has said.</summary>
        public MapCounts? Counts { get; private set; }

        internal Task? Pending => asking;

        /// <summary>Shows <paramref name="query"/> from its first page. The query already shown is left as it is, unless it failed.</summary>
        public void Show(MapQuery query)
        {
            if (query == State.Query && State.Phase != SearchPhase.Failed) return;
            next = null;
            State = MapSearchState.Empty with { Query = query, Phase = SearchPhase.Loading };
            AskCounts();
            Ask(null);
        }

        /// <summary>Asks for the next page, when there is one and no question is open.</summary>
        public void LoadMore()
        {
            if (State.Phase != SearchPhase.Ready || next == null) return;
            State = State with { Phase = SearchPhase.LoadingMore };
            Ask(next);
        }

        /// <summary>Asks again what failed. A refused cursor starts the list again from its first page.</summary>
        public void Retry()
        {
            if (State.Query is not { } query || State.Phase != SearchPhase.Failed) return;
            bool more = State.Maps.Count > 0 && State.Failure?.Fault != MapFault.Refused;
            State = more
                ? State with { Phase = SearchPhase.LoadingMore, Failure = null }
                : MapSearchState.Empty with { Query = query, Phase = SearchPhase.Loading };
            AskCounts();
            Ask(more ? next : null);
        }

        /// <summary>Takes answers that have come and sends a question whose wait is over.</summary>
        public void Update()
        {
            if (counting is { IsCompleted: true } counted)
            {
                counting = null;
                if (counted.IsCompletedSuccessfully && counted.Result is MapAnswer<MapCounts>.Ok ok) Counts = ok.Value;
                if (counted.IsCompletedSuccessfully && counted.Result is MapAnswer<MapCounts>.Failed
                    { Failure: { Fault: MapFault.TooManyRequests } asks }) KeepQuiet(asks);
            }

            if (State.RetryAt is { } at && clock() >= at)
            {
                State = State with { RetryAt = null };
                AskCounts();
                Ask(asked);
                return;
            }

            if (asking is not { IsCompleted: true } done) return;
            asking = null;
            if (done.IsCanceled) return;
            if (done.IsFaulted)
            {
                Fail(new MapFailure(MapFault.Unreadable, "ERR_MAPS_SEARCH_FAILED", done.Exception.GetBaseException().Message));
                return;
            }

            switch (done.Result)
            {
                case MapAnswer<MapPage>.Ok { Value: var page }:
                    Take(page);
                    break;
                case MapAnswer<MapPage>.Failed { Failure: var failure } when failure.Fault == MapFault.TooManyRequests:
                    KeepQuiet(failure);
                    State = State with { RetryAt = quietUntil };
                    break;
                case MapAnswer<MapPage>.Failed { Failure: var failure }:
                    Fail(failure);
                    break;
            }
        }

        public void Dispose()
        {
            Stop(ref asking, ref cancel);
            Stop(ref counting, ref cancelCounts);
        }

        private void Take(MapPage page)
        {
            next = page.Next;
            IReadOnlyList<ListedMap> maps = page.Maps;
            var close = State.CloseMatches;
            if (asked != null)
            {
                // A map whose title or rating changed between two pages can come twice.
                var shown = State.Maps.Select(m => m.Number).ToHashSet();
                maps = State.Maps.Concat(page.Maps.Where(m => !shown.Contains(m.Number))).ToList();
            }
            else
            {
                close = page.CloseMatches;
            }
            State = State with { Phase = SearchPhase.Ready, Maps = maps, CloseMatches = close, HasMore = next != null, Failure = null };
        }

        private void KeepQuiet(MapFailure failure)
        {
            var until = clock() + (failure.RetryAfter ?? TimeSpan.FromSeconds(5));
            if (until > quietUntil) quietUntil = until;
        }

        private void Fail(MapFailure failure)
        {
            log($"[WARN] {failure.Code}: {failure.Detail.ReplaceLineEndings(" ")}");
            State = State with { Phase = SearchPhase.Failed, Failure = failure, RetryAt = null };
        }

        private void Ask(string? cursor)
        {
            Stop(ref asking, ref cancel);
            asked = cursor;
            if (clock() < quietUntil)
            {
                State = State with { RetryAt = quietUntil };
                return;
            }
            var query = State.Query!;
            var source = new CancellationTokenSource();
            cancel = source;
            var token = source.Token;
            // On a worker from the first line: making the connection's parts must not hold up a frame.
            asking = Task.Run(() => server.ListAsync(query, cursor, token), token);
        }

        private void AskCounts()
        {
            if (Counts != null || counting != null || clock() < quietUntil) return;
            cancelCounts?.Dispose();
            var source = new CancellationTokenSource();
            cancelCounts = source;
            var token = source.Token;
            counting = Task.Run(() => server.CountsAsync(token), token);
        }

        private static void Stop<T>(ref Task<T>? task, ref CancellationTokenSource? source)
        {
            source?.Cancel();
            source?.Dispose();
            source = null;
            task = null;
        }
    }
}
