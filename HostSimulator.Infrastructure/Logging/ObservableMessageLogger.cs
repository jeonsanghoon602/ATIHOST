using System;
using HostSimulator.Domain;

namespace HostSimulator.Infrastructure.Logging
{
    /// <summary>
    /// Forwards every SECS-II message entry to an optional inner message logger (for example the
    /// message file log) and raises <see cref="MessageLogged"/> so the UI monitor can show sent and
    /// received messages live. A failure in the inner logger is swallowed; the event still fires.
    /// </summary>
    public sealed class ObservableMessageLogger : IMessageLogger
    {
        private readonly IMessageLogger _inner;

        public event EventHandler<MessageLogEntry> MessageLogged;

        public ObservableMessageLogger(IMessageLogger inner = null)
        {
            _inner = inner;
        }

        public void Log(MessageLogEntry entry)
        {
            if (entry == null)
                return;

            try
            {
                _inner?.Log(entry);
            }
            catch
            {
                // A file-logging failure must not propagate onto a communication thread.
            }

            MessageLogged?.Invoke(this, entry);
        }
    }
}
