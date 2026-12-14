using System;
using System.Threading.Tasks;
using HostSimulator.Domain;

namespace HostSimulator.Application
{
    /// <summary>
    /// Interprets equipment-initiated primaries (S5F1, S6F11) with the catalog and replies
    /// only when auto reply is enabled for that message. Unknown messages are logged, never replied.
    /// Subscribes to the connection manager, which outlives the adapters it replaces on reconnect.
    /// </summary>
    public sealed class CatalogMessageDispatcher : IDisposable
    {
        private const byte AckAccepted = 0;

        private readonly IHsmsConnectionManager _connection;
        private readonly EquipmentMessageCatalog _catalog;
        private readonly MessageInterpreter _interpreter;
        private readonly ILogger _logger;
        private bool _attached;

        public CatalogMessageDispatcher(IHsmsConnectionManager connection, EquipmentMessageCatalog catalog, ILogger logger)
        {
            _connection = connection ?? throw new ArgumentNullException(nameof(connection));
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _interpreter = new MessageInterpreter(catalog);
        }

        public void Attach()
        {
            if (_attached) return;
            _connection.PrimaryMessageReceived += OnPrimary;
            _attached = true;
        }

        public void Dispose()
        {
            if (!_attached) return;
            _connection.PrimaryMessageReceived -= OnPrimary;
            _attached = false;
        }

        private async void OnPrimary(object sender, PrimaryMessageReceivedEventArgs e)
        {
            try
            {
                await HandleAsync(e.Message).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.Error($"Catalog dispatch failed for {e.Message.ToHeaderString()}: {ex.Message}");
            }
        }

        public async Task HandleAsync(SecsMessageData primary)
        {
            if (primary == null) throw new ArgumentNullException(nameof(primary));

            // Equipment-initiated S1F1/S1F13 are answered by GemService; replying here would duplicate them.
            if (primary.Stream == 1 && (primary.Function == 1 || primary.Function == 13))
                return;

            byte ackFunction;
            if (primary.Stream == 6 && primary.Function == 11)
            {
                var result = _interpreter.ParseEventReport(primary);
                if (result.IsValid)
                    _logger.Info(DescribeEvent(result.Value));
                else
                    _logger.Warn($"Invalid S6F11: {string.Join("; ", result.Errors)}");
                // An invalid primary is never acknowledged as accepted; no error reply policy is specified yet.
                if (!result.IsValid) return;
                ackFunction = 12;
            }
            else if (primary.Stream == 5 && primary.Function == 1)
            {
                var result = _interpreter.ParseAlarmReport(primary);
                if (result.IsValid)
                    _logger.Info($"Alarm {(result.Value.IsSet ? "SET" : "CLEARED")} ALID={result.Value.Alid} known={result.Value.IsKnownAlarm} text='{result.Value.Text}'");
                else
                    _logger.Warn($"Invalid S5F1: {string.Join("; ", result.Errors)}");
                if (!result.IsValid) return;
                ackFunction = 2;
            }
            else
            {
                _logger.Warn($"Unknown message not handled by catalog: {primary}");
                return;
            }

            if (!_catalog.IsAutoReplyEnabled(primary.Stream, primary.Function))
            {
                _logger.Info($"Auto reply disabled for S{primary.Stream}F{primary.Function}; no reply sent.");
                return;
            }
            if (!primary.WBit) return;

            var reply = new SecsMessageData(
                primary.Stream, ackFunction, false, primary.SystemByte,
                SecsItemData.Binary(new[] { AckAccepted }));
            await _connection.ReplyAsync(primary, reply).ConfigureAwait(false);
        }

        private static string DescribeEvent(EventReport report)
        {
            var name = report.IsKnownEvent ? report.EventName : "UNKNOWN";
            return $"Event CEID={report.Ceid} ({name}) DATAID={report.DataId} reports={report.Reports.Count}";
        }
    }
}
