using System.Collections.Generic;
using HostSimulator.Domain;
using HostSimulator.Infrastructure.Logging;
using Xunit;

namespace HostSimulator.Tests
{
    public class ObservableLoggerTests
    {
        private sealed class RecordingLogger : ILogger
        {
            public readonly List<string> Lines = new List<string>();
            public bool Throw { get; set; }
            public void Info(string message) => Add("INFO", message);
            public void Warn(string message) => Add("WARN", message);
            public void Error(string message) => Add("ERROR", message);
            private void Add(string level, string message)
            {
                if (Throw) throw new System.IO.IOException("disk full");
                Lines.Add($"{level}:{message}");
            }
        }

        [Fact]
        public void Info_RaisesEventAndForwardsToInner()
        {
            var inner = new RecordingLogger();
            var logger = new ObservableLogger(inner);
            var events = new List<LogLine>();
            logger.Logged += (s, e) => events.Add(e);

            logger.Info("hello");
            logger.Warn("careful");
            logger.Error("boom");

            Assert.Equal(new[] { "INFO:hello", "WARN:careful", "ERROR:boom" }, inner.Lines);
            Assert.Equal(3, events.Count);
            Assert.Equal("INFO", events[0].Level);
            Assert.Equal("hello", events[0].Message);
            Assert.Equal("ERROR", events[2].Level);
        }

        [Fact]
        public void Emit_StillRaisesEvent_WhenInnerThrows()
        {
            var inner = new RecordingLogger { Throw = true };
            var logger = new ObservableLogger(inner);
            var events = new List<LogLine>();
            logger.Logged += (s, e) => events.Add(e);

            logger.Info("still works");

            Assert.Single(events);
            Assert.Equal("still works", events[0].Message);
        }

        [Fact]
        public void Emit_OffloadsInnerWriteThroughDispatcher()
        {
            var inner = new RecordingLogger();
            System.Action captured = null;
            var logger = new ObservableLogger(inner, work => captured = work);
            var events = new System.Collections.Generic.List<LogLine>();
            logger.Logged += (s, e) => events.Add(e);

            logger.Info("deferred");

            // Event fires immediately; the inner (file) write is deferred to the dispatcher.
            Assert.Single(events);
            Assert.Empty(inner.Lines);
            Assert.NotNull(captured);

            captured();
            Assert.Equal(new[] { "INFO:deferred" }, inner.Lines);
        }

        [Fact]
        public void Emit_WorksWithNoInnerLogger()
        {
            var logger = new ObservableLogger();
            var events = new List<LogLine>();
            logger.Logged += (s, e) => events.Add(e);

            logger.Warn("no inner");

            Assert.Single(events);
            Assert.Equal("WARN", events[0].Level);
        }
    }
}
