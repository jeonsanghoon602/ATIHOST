using System;

namespace HostSimulator.Infrastructure.Logging
{
    /// <summary>One application log line, surfaced to the UI in addition to the file log.</summary>
    public sealed class LogLine
    {
        public DateTimeOffset Timestamp { get; }
        public string Level { get; }
        public string Message { get; }

        public LogLine(DateTimeOffset timestamp, string level, string message)
        {
            Timestamp = timestamp;
            Level = level ?? string.Empty;
            Message = message ?? string.Empty;
        }

        public override string ToString()
        {
            return $"{Timestamp:HH:mm:ss.fff} [{Level}] {Message}";
        }
    }
}
