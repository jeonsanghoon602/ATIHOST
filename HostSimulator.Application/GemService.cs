using System;
using System.Threading;
using System.Threading.Tasks;
using HostSimulator.Domain;

namespace HostSimulator.Application
{
    public sealed class GemService : IGemService
    {
        private readonly IHsmsConnectionManager _connectionManager;
        private readonly GemStateMachine _stateMachine;
        private readonly ILogger _logger;
        private bool _disposed;

        public GemCommunicationState GemState => _stateMachine.CurrentState;

        public event EventHandler<GemStateChangedEventArgs> GemStateChanged;

        public GemService(IHsmsConnectionManager connectionManager, ILogger logger)
        {
            _connectionManager = connectionManager ?? throw new ArgumentNullException(nameof(connectionManager));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _stateMachine = new GemStateMachine(logger);

            _stateMachine.StateChanged += OnGemStateMachineChanged;
            _connectionManager.StateChanged += OnConnectionStateChanged;
        }

        public async Task<bool> EstablishCommunicationAsync(CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();

            if (_connectionManager.State != ProtocolConnectionState.Selected)
            {
                _logger.Warn("EstablishCommunication requires HSMS Selected state.");
                return false;
            }

            if (_stateMachine.CurrentState == GemCommunicationState.Disabled)
            {
                _stateMachine.TryTransition(GemCommunicationState.NotCommunicating, "HSMS Selected");
            }

            var s1f13 = new SecsMessageData(
                stream: 1,
                function: 13,
                wBit: true,
                systemByte: 0,
                item: SecsItemData.CreateList());

            _logger.Info("Sending S1F13 (Establish Communication Request)...");
            var result = await _connectionManager.SendAsync(s1f13, cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                _logger.Error($"S1F13 failed: {result}");
                return false;
            }

            var commAck = ParseCommAck(result.Reply);
            if (commAck != 0)
            {
                _logger.Warn($"S1F14 COMMACK={commAck}: Communication denied.");
                return false;
            }

            _stateMachine.TryTransition(GemCommunicationState.CommunicationEstablished, "S1F14 COMMACK=0");
            _logger.Info("Communication established successfully.");
            return true;
        }

        public async Task<bool> RequestOnlineAsync(CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();

            if (_stateMachine.CurrentState != GemCommunicationState.CommunicationEstablished
                && _stateMachine.CurrentState != GemCommunicationState.Offline)
            {
                _logger.Warn($"RequestOnline requires CommunicationEstablished or Offline state, current: {_stateMachine.CurrentState}");
                return false;
            }

            var s1f17 = new SecsMessageData(
                stream: 1,
                function: 17,
                wBit: true,
                systemByte: 0,
                item: null);

            _logger.Info("Sending S1F17 (Request Online)...");
            var result = await _connectionManager.SendAsync(s1f17, cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                _logger.Error($"S1F17 failed: {result}");
                return false;
            }

            var onlAck = ParseOnlAck(result.Reply);
            if (onlAck != 0)
            {
                _logger.Warn($"S1F18 ONLACK={onlAck}: Online denied.");
                return false;
            }

            _stateMachine.TryTransition(GemCommunicationState.Online, "S1F18 ONLACK=0");
            _logger.Info("Equipment is now Online.");
            return true;
        }

        public async Task<bool> RequestOfflineAsync(CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();

            if (_stateMachine.CurrentState != GemCommunicationState.Online)
            {
                _logger.Warn($"RequestOffline requires Online state, current: {_stateMachine.CurrentState}");
                return false;
            }

            var s1f15 = new SecsMessageData(
                stream: 1,
                function: 15,
                wBit: true,
                systemByte: 0,
                item: null);

            _logger.Info("Sending S1F15 (Request Offline)...");
            var result = await _connectionManager.SendAsync(s1f15, cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                _logger.Error($"S1F15 failed: {result}");
                return false;
            }

            var oflAck = ParseOflAck(result.Reply);
            if (oflAck != 0)
            {
                _logger.Warn($"S1F16 OFLACK={oflAck}: Offline denied.");
                return false;
            }

            _stateMachine.TryTransition(GemCommunicationState.Offline, "S1F16 OFLACK=0");
            _logger.Info("Equipment is now Offline.");
            return true;
        }

        public bool IsCommandAllowed(byte stream, byte function)
        {
            return _stateMachine.IsCommandAllowed(stream, function);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            _connectionManager.StateChanged -= OnConnectionStateChanged;
            _stateMachine.StateChanged -= OnGemStateMachineChanged;
        }

        private void OnConnectionStateChanged(object sender, StateChangedEventArgs e)
        {
            if (e.NewState == ProtocolConnectionState.Selected
                && _stateMachine.CurrentState == GemCommunicationState.Disabled)
            {
                _stateMachine.TryTransition(GemCommunicationState.NotCommunicating, "HSMS Selected");
            }
            else if (e.NewState == ProtocolConnectionState.Disconnected
                     || e.NewState == ProtocolConnectionState.Disconnecting)
            {
                _stateMachine.Reset("HSMS disconnected");
            }
        }

        private void OnGemStateMachineChanged(object sender, GemStateChangedEventArgs e)
        {
            GemStateChanged?.Invoke(this, e);
        }

        private static byte ParseCommAck(SecsMessageData reply)
        {
            if (reply?.Item == null)
                return 0;

            if (reply.Item.Format == SecsDataFormat.List && reply.Item.Children != null && reply.Item.Children.Count > 0)
            {
                var first = reply.Item.Children[0];
                return ExtractByte(first);
            }

            return ExtractByte(reply.Item);
        }

        private static byte ParseOnlAck(SecsMessageData reply)
        {
            if (reply?.Item == null)
                return 0;

            return ExtractByte(reply.Item);
        }

        private static byte ParseOflAck(SecsMessageData reply)
        {
            if (reply?.Item == null)
                return 0;

            return ExtractByte(reply.Item);
        }

        private static byte ExtractByte(SecsItemData item)
        {
            if (item == null)
                return 0;

            if (item.Format == SecsDataFormat.Binary && item.Value is byte[] bytes && bytes.Length > 0)
                return bytes[0];

            if (item.Format == SecsDataFormat.U1 && item.Value is byte[] u1Bytes && u1Bytes.Length > 0)
                return u1Bytes[0];

            return 0;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(GemService));
        }
    }
}
