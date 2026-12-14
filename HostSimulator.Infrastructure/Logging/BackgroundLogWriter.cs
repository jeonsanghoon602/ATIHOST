using System;
using System.Collections.Concurrent;
using System.Threading;

namespace HostSimulator.Infrastructure.Logging
{
    /// <summary>
    /// Runs queued log writes on a single background thread so a caller (for example the communication
    /// receive loop) never waits on disk I/O. <see cref="Post"/> is non-blocking: if the queue is full
    /// the write is dropped rather than blocking the caller. <see cref="Dispose"/> drains the queue.
    /// </summary>
    public sealed class BackgroundLogWriter : IDisposable
    {
        private readonly BlockingCollection<Action> _queue;
        private readonly Thread _worker;
        private long _dropped;
        private volatile bool _disposed;

        public BackgroundLogWriter(int capacity = 100000)
        {
            if (capacity < 1)
                capacity = 1;
            _queue = new BlockingCollection<Action>(new ConcurrentQueue<Action>(), capacity);
            _worker = new Thread(Run) { IsBackground = true, Name = "HostSimulator.LogWriter" };
            _worker.Start();
        }

        /// <summary>Number of writes dropped because the queue was full.</summary>
        public long Dropped => Interlocked.Read(ref _dropped);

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
                    try { write(); }
                    catch { /* a logging failure must not stop the writer */ }
                }
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public void Dispose()
        {
            _disposed = true;
            try
            {
                _queue.CompleteAdding();
                _worker.Join(TimeSpan.FromSeconds(2));
            }
            catch
            {
            }
            finally
            {
                _queue.Dispose();
            }
        }
    }
}
