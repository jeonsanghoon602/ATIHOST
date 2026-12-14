using System;
using HostSimulator.Domain;

namespace HostSimulator.App.ViewModels
{
    /// <summary>A single row in the send/receive monitor, derived from a <see cref="MessageLogEntry"/>.</summary>
    public sealed class MessageRow
    {
        private readonly MessageLogEntry _entry;

        public MessageRow(MessageLogEntry entry)
        {
            _entry = entry;
        }

        public string Time => _entry.Timestamp.ToString("HH:mm:ss.fff");
        public string Direction => _entry.Direction == MessageDirection.Sent ? "▶ 송신" : "◀ 수신";
        public bool IsSent => _entry.Direction == MessageDirection.Sent;
        public string Header => _entry.Header;
        public string Parsed => _entry.ParsedText;
        public string RawHex => _entry.RawBytes != null && _entry.RawBytes.Length > 0
            ? BitConverter.ToString(_entry.RawBytes)
            : "(없음)";

        public string Detail => $"{Direction}  {Header}\n\n[Parsed]\n{Parsed}\n\n[Raw]\n{RawHex}";
    }
}
