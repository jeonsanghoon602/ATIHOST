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
        private readonly Action<Action> _dispatch;

        public event EventHandler<MessageLogEntry> MessageLogged;

        /// <param name="inner">Optional sink (for example the message file log).</param>
        /// <param name="dispatch">
        /// Optional dispatcher that runs the inner write elsewhere (for example a background thread) so
        /// the calling communication thread does not wait on disk I/O. When null the inner write runs
        /// synchronously.
        /// </param>
        public ObservableMessageLogger(IMessageLogger inner = null, Action<Action> dispatch = null)
        {
            _inner = inner;
            _dispatch = dispatch;
        }

        public void Log(MessageLogEntry entry)
        {
            if (entry == null)
                return;

            if (_inner != null)
            {
                Action write = () =>
                {
                    try { _inner.Log(entry); }
                    catch { /* a file-logging failure must not propagate onto a communication thread */ }
                };
                if (_dispatch != null)
                    _dispatch(write);
                else
                    write();
            }

            MessageLogged?.Invoke(this, entry);
        }
    }
}
