using System;
using System.Collections.Generic;
using HostSimulator.Domain;
using HostSimulator.Infrastructure.Logging;
using Xunit;

namespace HostSimulator.Tests
{
    public class ObservableMessageLoggerTests
    {
        private sealed class RecordingMessageLogger : IMessageLogger
        {
            public readonly List<MessageLogEntry> Entries = new List<MessageLogEntry>();
            public bool Throw { get; set; }
            public void Log(MessageLogEntry entry)
            {
                if (Throw) throw new System.IO.IOException("disk full");
                Entries.Add(entry);
            }
        }

        private static MessageLogEntry Entry(MessageDirection direction)
        {
            return new MessageLogEntry(DateTimeOffset.Now, direction, "S1F1 W", "<L>", new byte[] { 1, 2 });
        }

        [Fact]
        public void Log_RaisesEventAndForwardsToInner()
        {
            var inner = new RecordingMessageLogger();
            var logger = new ObservableMessageLogger(inner);
            var events = new List<MessageLogEntry>();
            logger.MessageLogged += (s, e) => events.Add(e);

            var sent = Entry(MessageDirection.Sent);
            logger.Log(sent);

            Assert.Single(inner.Entries);
            Assert.Single(events);
            Assert.Same(sent, events[0]);
        }

        [Fact]
        public void Log_IgnoresNullEntry()
        {
            var logger = new ObservableMessageLogger();
            var events = new List<MessageLogEntry>();
            logger.MessageLogged += (s, e) => events.Add(e);

            logger.Log(null);

            Assert.Empty(events);
        }

        [Fact]
        public void Log_OffloadsInnerWriteThroughDispatcher()
        {
            var inner = new RecordingMessageLogger();
            System.Action captured = null;
            var logger = new ObservableMessageLogger(inner, work => captured = work);
            var events = new System.Collections.Generic.List<MessageLogEntry>();
            logger.MessageLogged += (s, e) => events.Add(e);

            logger.Log(Entry(MessageDirection.Sent));

            // Event fires immediately; the inner (file) write is deferred to the dispatcher.
            Assert.Single(events);
            Assert.Empty(inner.Entries);
            Assert.NotNull(captured);

            captured();
            Assert.Single(inner.Entries);
        }

        [Fact]
        public void Log_StillRaisesEvent_WhenInnerThrows()
        {
            var inner = new RecordingMessageLogger { Throw = true };
            var logger = new ObservableMessageLogger(inner);
            var events = new List<MessageLogEntry>();
            logger.MessageLogged += (s, e) => events.Add(e);

            logger.Log(Entry(MessageDirection.Received));

            Assert.Single(events);
        }
    }
}
