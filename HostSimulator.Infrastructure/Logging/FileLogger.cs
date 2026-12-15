using System;
using HostSimulator.Domain;

namespace HostSimulator.Infrastructure.Logging
{
    public class FileLogger : ILogger
    {
        private readonly RollingFileLogWriter _writer;

        public FileLogger(string logDirectory)
            : this(logDirectory, LogRetentionOptions.Default)
        {
        }

        public FileLogger(string logDirectory, LogRetentionOptions retention)
        {
            if (logDirectory == null)
                throw new ArgumentNullException(nameof(logDirectory));
            _writer = new RollingFileLogWriter(logDirectory, string.Empty, retention);
        }

        public void Info(string message) => WriteLog("INFO", message);
        public void Warn(string message) => WriteLog("WARN", message);
        public void Error(string message) => WriteLog("ERROR", message);

        private void WriteLog(string level, string message)
        {
            var now = DateTime.Now;
            var entry = $"{now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}";
            _writer.Append(entry, now);
        }
    }
}
