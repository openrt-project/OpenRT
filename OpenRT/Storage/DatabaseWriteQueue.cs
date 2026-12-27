using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace OpenRT.Storage
{
    /// <summary>
    /// Serializes SQLite writes on a single dedicated background thread (<c>openrt-db-writer</c>),
    /// batching up to <see cref="MaxBatchSize"/> queued operations into one <c>BEGIN IMMEDIATE</c>
    /// transaction. On batch failure, it rolls back and replays each write individually so valid
    /// sibling writes still commit.
    /// </summary>
    public sealed class DatabaseWriteQueue : IDisposable
    {
        public const int MaxBatchSize = 256;
        public const int DefaultCapacity = 4096;

        private sealed class QueueItem
        {
            public Action<SqliteConnection, SqliteTransaction>? Work { get; }
            public TaskCompletionSource? Completion { get; }
            public Action<bool>? Settled { get; }
            public CancellationToken CancellationToken { get; }
            public bool IsFlush => Work == null;

            private QueueItem(
                Action<SqliteConnection, SqliteTransaction>? work,
                TaskCompletionSource? completion,
                Action<bool>? settled,
                CancellationToken cancellationToken)
            {
                Work = work;
                Completion = completion;
                Settled = settled;
                CancellationToken = cancellationToken;
            }

            public static QueueItem Write(
                Action<SqliteConnection, SqliteTransaction> work,
                TaskCompletionSource? completion,
                CancellationToken cancellationToken = default,
                Action<bool>? settled = null) =>
                new(work, completion, settled, cancellationToken);

            public static QueueItem Flush(TaskCompletionSource completion) =>
                new(null, completion, null, CancellationToken.None);
        }

        private readonly OpenRtDatabase database;
        private readonly Action<string> report;
        private readonly Channel<QueueItem> channel;
        private readonly Thread writerThread;
        private readonly TaskCompletionSource writerExited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int disposed;

        public DatabaseWriteQueue(OpenRtDatabase database, int capacity = DefaultCapacity, Action<string>? report = null)
        {
            ArgumentNullException.ThrowIfNull(database);
            if (capacity <= 0)
                throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "ERR_DB_QUEUE_CAPACITY_INVALID: capacity must be positive.");

            this.database = database;
            this.report = report ?? Console.WriteLine;
            channel = Channel.CreateBounded<QueueItem>(new BoundedChannelOptions(capacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait
            });
            writerThread = new Thread(ProcessLoop)
            {
                Name = "openrt-db-writer",
                IsBackground = true
            };
            writerThread.Start();
        }


        /// <summary>
        /// Enqueues a fire-and-forget write without blocking. Returns false when the queue is full,
        /// disposed, or backed by a read-only database.
        /// </summary>
        /// <param name="settled">
        /// Called once for an accepted write, on the writer thread and in the order of the writes: true when it is committed,
        /// false when it failed on its own too and nothing of it is stored.
        /// </param>
        public bool TryEnqueue(Action<SqliteConnection, SqliteTransaction> work, Action<bool>? settled = null)
        {
            ArgumentNullException.ThrowIfNull(work);
            if (Volatile.Read(ref disposed) != 0 || !database.IsWritable)
                return false;

            return channel.Writer.TryWrite(QueueItem.Write(work, completion: null, settled: settled));
        }

        /// <summary>
        /// Enqueues a write and completes once its transaction commits, waiting asynchronously if the
        /// bounded queue is full.
        /// </summary>
        public async Task EnqueueAsync(Action<SqliteConnection, SqliteTransaction> work, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(work);
            cancellationToken.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
            if (!database.IsWritable)
                throw new InvalidOperationException("ERR_DB_READ_ONLY: database is opened read-only; writes are not allowed.");

            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                await channel.Writer.WriteAsync(QueueItem.Write(work, completion, cancellationToken), cancellationToken).ConfigureAwait(false);
            }
            catch (ChannelClosedException ex)
            {
                throw new ObjectDisposedException(nameof(DatabaseWriteQueue), ex);
            }

            await completion.Task.ConfigureAwait(false);
        }

        /// <summary>
        /// Completes once every write enqueued before this call has been processed and committed.
        /// </summary>
        public async Task FlushAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Volatile.Read(ref disposed) != 0)
            {
                await writerExited.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
            if (!database.IsWritable) return;

            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                await channel.Writer.WriteAsync(QueueItem.Flush(completion), cancellationToken).ConfigureAwait(false);
            }
            catch (ChannelClosedException)
            {
                await writerExited.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                return;
            }

            await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            channel.Writer.TryComplete();
            if (Thread.CurrentThread != writerThread)
                writerThread.Join();
        }


        private void ProcessLoop()
        {
            var batch = new List<QueueItem>(MaxBatchSize);
            var activeWrites = new List<QueueItem>(MaxBatchSize);
            var reader = channel.Reader;
            try
            {
                while (reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
                {
                    batch.Clear();
                    while (batch.Count < MaxBatchSize && reader.TryRead(out var item))
                        batch.Add(item);

                    if (batch.Count > 0)
                        ProcessBatch(batch, activeWrites);
                }
            }
            catch (Exception ex)
            {
                Interlocked.Exchange(ref disposed, 1);
                channel.Writer.TryComplete();
                SafeReport($"[ERROR] ERR_DB_WRITE_FAILED: writer loop stopped: {ex.Message}");
                foreach (var pending in batch)
                {
                    if (pending.IsFlush) pending.Completion?.TrySetResult();
                    else Failed(pending, ex);
                }
                while (reader.TryRead(out var leftover))
                {
                    if (leftover.IsFlush) leftover.Completion?.TrySetResult();
                    else Failed(leftover, ex);
                }
            }
            finally
            {
                writerExited.TrySetResult();
            }
        }

        private void ProcessBatch(List<QueueItem> batch, List<QueueItem> activeWrites)
        {
            activeWrites.Clear();
            foreach (var item in batch)
            {
                if (item.IsFlush) continue;
                if (item.CancellationToken.IsCancellationRequested)
                {
                    item.Completion?.TrySetCanceled(item.CancellationToken);
                    continue;
                }
                activeWrites.Add(item);
            }

            if (activeWrites.Count > 0)
            {
                try
                {
                    database.ExecuteWriteTransaction((connection, transaction) =>
                    {
                        foreach (var write in activeWrites)
                            write.Work!(connection, transaction);
                    });

                    foreach (var write in activeWrites)
                        Committed(write);
                }
                catch (Exception batchEx)
                {
                    if (activeWrites.Count == 1)
                        ReportItemFailure(activeWrites[0], batchEx);
                    else
                        ReplayIndividually(activeWrites);
                }
            }

            foreach (var item in batch)
            {
                if (item.IsFlush)
                    item.Completion?.TrySetResult();
            }
        }


        private void ReplayIndividually(List<QueueItem> writes)
        {
            foreach (var write in writes)
            {
                if (write.CancellationToken.IsCancellationRequested)
                {
                    write.Completion?.TrySetCanceled(write.CancellationToken);
                    continue;
                }

                try
                {
                    database.ExecuteWriteTransaction((connection, transaction) => write.Work!(connection, transaction));
                    Committed(write);
                }
                catch (Exception ex)
                {
                    ReportItemFailure(write, ex);
                }
            }
        }

        private void ReportItemFailure(QueueItem write, Exception ex)
        {
            Failed(write, ex);
            if (write.Completion == null) SafeReport($"[ERROR] ERR_DB_WRITE_FAILED: {ex.Message}");
        }

        private void Committed(QueueItem write)
        {
            write.Completion?.TrySetResult();
            Settle(write, committed: true);
        }

        private void Failed(QueueItem write, Exception ex)
        {
            write.Completion?.TrySetException(ex);
            Settle(write, committed: false);
        }

        private void Settle(QueueItem write, bool committed)
        {
            try
            {
                write.Settled?.Invoke(committed);
            }
            catch (Exception ex)
            {
                // The writes behind this one must still run, whatever its caller does with the news.
                SafeReport($"[ERROR] ERR_DB_WRITE_LISTENER_FAILED: {ex.Message}");
            }
        }

        private void SafeReport(string message)
        {
            try
            {
                report(message);
            }
            catch
            {
                // A custom diagnostic sink failure must never terminate the background writer thread.
            }
        }
    }
}
