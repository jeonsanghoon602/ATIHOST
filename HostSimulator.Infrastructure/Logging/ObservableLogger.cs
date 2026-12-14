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

        public event EventHandler<LogLine> Logged;

        public ObservableLogger(ILogger inner = null)
        {
            _inner = inner;
        }

        public void Info(string message) => Emit("INFO", message);
        public void Warn(string message) => Emit("WARN", message);
        public void Error(string message) => Emit("ERROR", message);

        private void Emit(string level, string message)
        {
            try
            {
                if (level == "INFO") _inner?.Info(message);
                else if (level == "WARN") _inner?.Warn(message);
                else _inner?.Error(message);
            }
            catch
            {
                // A file-logging failure must not propagate onto a communication thread.
            }

            Logged?.Invoke(this, new LogLine(DateTimeOffset.Now, level, message));
        }
    }
}
