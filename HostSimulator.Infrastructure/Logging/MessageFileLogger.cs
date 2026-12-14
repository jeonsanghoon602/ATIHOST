using System;
using System.Text;
using HostSimulator.Domain;

namespace HostSimulator.Infrastructure.Logging
{
    public sealed class MessageFileLogger : IMessageLogger
    {
        private readonly RollingFileLogWriter _writer;

        public MessageFileLogger(string logDirectory)
            : this(logDirectory, LogRetentionOptions.Default)
        {
        }

        public MessageFileLogger(string logDirectory, LogRetentionOptions retention)
        {
            if (logDirectory == null)
                throw new ArgumentNullException(nameof(logDirectory));
            _writer = new RollingFileLogWriter(logDirectory, "secs2_", retention);
        }

        public void Log(MessageLogEntry entry)
        {
            if (entry == null)
                return;

            var sb = new StringBuilder();
            sb.AppendLine($"[{entry.Timestamp:yyyy-MM-dd HH:mm:ss.fff}] {entry.Direction} {entry.Header}");
            sb.AppendLine($"  Parsed: {entry.ParsedText}");

            if (entry.RawBytes != null && entry.RawBytes.Length > 0)
                sb.AppendLine($"  Raw: {BitConverter.ToString(entry.RawBytes)}");

            sb.AppendLine();

            _writer.Append(sb.ToString(), entry.Timestamp.LocalDateTime);
        }
    }
}
