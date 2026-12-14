using System;
using HostSimulator.Domain;

namespace HostSimulator.Infrastructure.Logging
{
    /// <summary>
    /// Forwards every log call to an optional inner logger (for example the file log) and raises
    /// <see cref="Logged"/> so the UI can show the same lines live. A failure in the inner logger is
    /// swallowed so that logging can never take down a long-running session; the event still fires.
    /// </summary>
    public sealed class ObservableLogger : ILogger
    {
        private readonly ILogger _inner;
        private readonly Action<Action> _dispatch;

        public event EventHandler<LogLine> Logged;

        /// <param name="inner">Optional sink (for example the file log).</param>
        /// <param name="dispatch">
        /// Optional dispatcher that runs the inner write elsewhere (for example a background thread) so
        /// the calling thread does not wait on disk I/O. When null the inner write runs synchronously.
        /// </param>
        public ObservableLogger(ILogger inner = null, Action<Action> dispatch = null)
        {
            _inner = inner;
            _dispatch = dispatch;
        }

        public void Info(string message) => Emit("INFO", message);
        public void Warn(string message) => Emit("WARN", message);
        public void Error(string message) => Emit("ERROR", message);

        private void Emit(string level, string message)
        {
            if (_inner != null)
            {
                Action write = () =>
                {
                    try
                    {
                        if (level == "INFO") _inner.Info(message);
                        else if (level == "WARN") _inner.Warn(message);
                        else _inner.Error(message);
                    }
                    catch { /* a file-logging failure must not propagate onto a communication thread */ }
                };
                if (_dispatch != null)
                    _dispatch(write);
                else
                    write();
            }

            Logged?.Invoke(this, new LogLine(DateTimeOffset.Now, level, message));
        }
    }
}
