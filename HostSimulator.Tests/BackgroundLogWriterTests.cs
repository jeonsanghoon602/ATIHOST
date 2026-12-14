using System;
using System.Collections.Concurrent;
using System.Threading;
using HostSimulator.Infrastructure.Logging;
using Xunit;

namespace HostSimulator.Tests
{
    public class BackgroundLogWriterTests
    {
        [Fact]
        public void Dispose_DrainsAllQueuedWrites()
        {
            int count = 0;
            BackgroundLogWriter writer;
            using (writer = new BackgroundLogWriter())
            {
                for (var i = 0; i < 500; i++)
                    writer.Post(() => Interlocked.Increment(ref count));
                // Dispose joins the worker, so every queued write must have run.
            }

            Assert.Equal(500, count);
            // A clean shutdown reports fully drained with nothing unsaved.
            Assert.True(writer.DrainedOnShutdown);
            Assert.Equal(0, writer.UnsavedOnShutdown);
        }

        [Fact]
        public void Post_RunsOnBackgroundThread()
        {
            var callerThread = Thread.CurrentThread.ManagedThreadId;
            int workerThread = 0;
            var done = new ManualResetEventSlim();

            using (var writer = new BackgroundLogWriter())
            {
                writer.Post(() =>
                {
                    workerThread = Thread.CurrentThread.ManagedThreadId;
                    done.Set();
                });
                Assert.True(done.Wait(2000), "background write did not run");
            }

            Assert.NotEqual(callerThread, workerThread);
        }

        [Fact]
        public void Post_AfterDispose_IsIgnored()
        {
            var writer = new BackgroundLogWriter();
            writer.Dispose();

            var exception = Record.Exception(() => writer.Post(() => { }));

            Assert.Null(exception);
        }

        [Fact]
        public void Dispose_DoesNotDropQueuedWrites_WhenAWriteIsSlowAndTimesOut()
        {
            var started = new ManualResetEventSlim();
            var release = new ManualResetEventSlim();
            var secondRan = new ManualResetEventSlim();
            var ran = new ConcurrentQueue<int>();

            var writer = new BackgroundLogWriter(shutdownTimeout: TimeSpan.FromMilliseconds(200));
            writer.Post(() => { started.Set(); release.Wait(5000); ran.Enqueue(1); });
            Assert.True(started.Wait(2000), "first write did not start");
            writer.Post(() => { ran.Enqueue(2); secondRan.Set(); });

            // Dispose times out because the first write is still blocked, then returns.
            writer.Dispose();

            // A timed-out shutdown must report that it did not fully drain, with the pending write
            // counted so the app can surface the loss to the user rather than exit silently.
            Assert.False(writer.DrainedOnShutdown);
            Assert.True(writer.UnsavedOnShutdown >= 1, "timed-out shutdown must report the unsaved write(s)");

            // Once the slow write is released, the worker must keep draining and run the queued write.
            release.Set();
            Assert.True(secondRan.Wait(5000), "a write queued before a slow one must still run after dispose");
            Assert.Contains(2, ran.ToArray());
        }

        [Fact]
        public void Dispose_ReportsNotDrained_WhenOnlyWriteInProgressTimesOut()
        {
            var started = new ManualResetEventSlim();
            var release = new ManualResetEventSlim();

            var writer = new BackgroundLogWriter(shutdownTimeout: TimeSpan.FromMilliseconds(200));
            // A single slow write, with nothing queued behind it: the worker dequeues it, so the queue is
            // empty while the write is still running.
            writer.Post(() => { started.Set(); release.Wait(5000); });
            Assert.True(started.Wait(2000), "write did not start");

            // Dispose times out with an empty queue but an unfinished in-progress write.
            writer.Dispose();

            // The timeout must be reported, and the in-progress write counted, so the app warns the user
            // even though the queue was empty.
            Assert.False(writer.DrainedOnShutdown);
            Assert.True(writer.UnsavedOnShutdown >= 1, "an in-progress write at timeout must be counted");

            release.Set();
        }

        [Fact]
        public void Post_DropsWhenFull_WithoutBlocking()
        {
            var release = new ManualResetEventSlim();
            using (var writer = new BackgroundLogWriter(capacity: 1))
            {
                // Occupy the worker so the queue fills.
                writer.Post(() => release.Wait(2000));
                for (var i = 0; i < 50; i++)
                    writer.Post(() => { });

                release.Set();
                Assert.True(writer.Dropped > 0, "expected some writes to be dropped when full");
            }
        }
    }
}
