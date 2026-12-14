using System;
using System.Collections.Concurrent;
using System.Threading;

namespace HostSimulator.Infrastructure.Logging
{
    /// <summary>
    /// Runs queued log writes on a single background thread so a caller (for example the communication
    /// receive loop) never waits on disk I/O. <see cref="Post"/> is non-blocking: if the queue is full
    /// the write is dropped rather than blocking the caller.
    /// <para>
    /// <see cref="Dispose"/> stops accepting writes and waits up to a bounded time for the worker to
    /// drain. The worker owns the queue and disposes it only after it has drained, so a slow write in
    /// progress during shutdown never causes the already-queued writes to be discarded: once the slow
    /// write finishes, the worker keeps draining the rest. Dispose does not dispose the queue while the
    /// worker is still using it.
    /// </para>
    /// </summary>
    public sealed class BackgroundLogWriter : IDisposable
    {
        private readonly BlockingCollection<Action> _queue;
        private readonly Thread _worker;
        private readonly TimeSpan _shutdownTimeout;
        private long _dropped;
        private int _inProgress;
        private int _queueDisposed;
        private volatile bool _disposed;

        public BackgroundLogWriter(int capacity = 100000, TimeSpan? shutdownTimeout = null)
        {
            if (capacity < 1)
                capacity = 1;
            _shutdownTimeout = shutdownTimeout ?? TimeSpan.FromSeconds(2);
            _queue = new BlockingCollection<Action>(new ConcurrentQueue<Action>(), capacity);
            _worker = new Thread(Run) { IsBackground = true, Name = "HostSimulator.LogWriter" };
            _worker.Start();
        }

        /// <summary>Number of writes dropped because the queue was full.</summary>
        public long Dropped => Interlocked.Read(ref _dropped);

        /// <summary>
        /// True once <see cref="Dispose"/> has drained every queued write; false if Dispose returned on
        /// its timeout with writes still queued. Reads true before Dispose and after a clean shutdown.
        /// </summary>
        public bool DrainedOnShutdown { get; private set; } = true;

        /// <summary>
        /// When <see cref="Dispose"/> timed out, the number of writes still queued plus the one the worker
        /// had already taken and was running (a slow in-progress write counts even though the queue is
        /// empty). These are lost if the process exits before the worker finishes, so the shutdown path can
        /// surface it to the user. 0 after a clean shutdown. Prefer <see cref="DrainedOnShutdown"/> as the
        /// condition to warn on, since this is a best-effort count.
        /// </summary>
        public long UnsavedOnShutdown { get; private set; }

        /// <summary>Queues a write. Never blocks; drops the write if the queue is full or already closed.</summary>
        public void Post(Action write)
        {
            if (write == null || _disposed)
                return;
            try
            {
                if (_queue.IsAddingCompleted || !_queue.TryAdd(write))
                    Interlocked.Increment(ref _dropped);
            }
            catch (InvalidOperationException)
            {
                // Adding completed or the queue disposed concurrently (ObjectDisposedException derives
                // from InvalidOperationException); drop silently.
            }
        }

        private void Run()
        {
            try
            {
                foreach (var write in _queue.GetConsumingEnumerable())
                {
                    // Count the write as in progress from the moment it leaves the queue, so a slow write
                    // is still accounted for at shutdown even though the queue no longer holds it.
                    Interlocked.Increment(ref _inProgress);
                    try { write(); }
                    catch { /* a logging failure must not stop the writer */ }
                    finally { Interlocked.Decrement(ref _inProgress); }
                }
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                // The worker owns the queue: dispose it only once it has drained (or been closed), so
                // Dispose never pulls it out from under a write still in progress.
                DisposeQueueOnce();
            }
        }

        public void Dispose()
        {
            _disposed = true;
            try { _queue.CompleteAdding(); }
            catch (ObjectDisposedException) { }

            if (_worker.Join(_shutdownTimeout))
            {
                // Worker drained every queued write and disposed the queue in its finally.
                DrainedOnShutdown = true;
                UnsavedOnShutdown = 0;
                return;
            }

            // A slow write is still running. Leave the queue to the worker (a background thread): once
            // the write finishes it keeps draining the rest and disposes the queue. Dispose returns so
            // app shutdown is never blocked by a stalled disk. But writes not yet taken are lost if the
            // process exits before the worker drains them, so record the shortfall for the caller to show.
            DrainedOnShutdown = false;
            long queued;
            try { queued = _queue.Count; }
            catch (ObjectDisposedException) { queued = 0; }
            // Include the write the worker has already dequeued and is still running.
            UnsavedOnShutdown = queued + Volatile.Read(ref _inProgress);
        }

        private void DisposeQueueOnce()
        {
            if (Interlocked.Exchange(ref _queueDisposed, 1) == 0)
            {
                try { _queue.Dispose(); }
                catch { }
            }
        }
    }
}
