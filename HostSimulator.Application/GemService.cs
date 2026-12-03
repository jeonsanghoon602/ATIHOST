using System;
using System.Threading;
using System.Threading.Tasks;
using HostSimulator.Domain;

namespace HostSimulator.Application
{
    public sealed class GemService : IGemService
    {
        private const byte ParseFailure = 0xFF;

        private readonly IHsmsConnectionManager _connectionManager;
        private readonly GemStateMachine _stateMachine;
        private readonly ILogger _logger;
        private readonly object _generationLock = new object();
        private long _connectionGeneration;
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

            var generation = GetGeneration();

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

            if (!ValidateReply(result.Reply, 1, 14))
            {
                _logger.Error($"Expected S1F14, received {result.Reply.ToHeaderString()}");
                return false;
            }

            var commAck = ParseCommAck(result.Reply);
            if (commAck == ParseFailure)
            {
                _logger.Error("S1F14 COMMACK parse failed: malformed or missing data.");
                return false;
            }
            if (commAck != 0)
            {
                _logger.Warn($"S1F14 COMMACK={commAck}: Communication denied.");
                return false;
            }

            if (!VerifyConnection(generation))
            {
                _logger.Warn("HSMS connection changed during EstablishCommunication.");
                return false;
            }

            if (!_stateMachine.TryTransition(GemCommunicationState.CommunicationEstablished, "S1F14 COMMACK=0"))
            {
                _logger.Warn("GEM state transition to CommunicationEstablished failed.");
                return false;
            }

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

            var generation = GetGeneration();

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

            if (!ValidateReply(result.Reply, 1, 18))
            {
                _logger.Error($"Expected S1F18, received {result.Reply.ToHeaderString()}");
                return false;
            }

            var onlAck = ParseSingleByteAck(result.Reply);
            if (onlAck == ParseFailure)
            {
                _logger.Error("S1F18 ONLACK parse failed: malformed or missing data.");
                return false;
            }
            if (onlAck != 0 && onlAck != 2)
            {
                _logger.Warn($"S1F18 ONLACK={onlAck}: Online denied.");
                return false;
            }

            if (!VerifyConnection(generation))
            {
                _logger.Warn("HSMS connection changed during RequestOnline.");
                return false;
            }

            if (onlAck == 2)
                _logger.Info("S1F18 ONLACK=2: Equipment already online.");

            if (!_stateMachine.TryTransition(GemCommunicationState.Online, $"S1F18 ONLACK={onlAck}"))
            {
                _logger.Warn("GEM state transition to Online failed.");
                return false;
            }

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

            var generation = GetGeneration();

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

            if (!ValidateReply(result.Reply, 1, 16))
            {
                _logger.Error($"Expected S1F16, received {result.Reply.ToHeaderString()}");
                return false;
            }

            var oflAck = ParseSingleByteAck(result.Reply);
            if (oflAck == ParseFailure)
            {
                _logger.Error("S1F16 OFLACK parse failed: malformed or missing data.");
                return false;
            }
            if (oflAck != 0)
            {
                _logger.Warn($"S1F16 OFLACK={oflAck}: Offline denied.");
                return false;
            }

            if (!VerifyConnection(generation))
            {
                _logger.Warn("HSMS connection changed during RequestOffline.");
                return false;
            }

            if (!_stateMachine.TryTransition(GemCommunicationState.Offline, "S1F16 OFLACK=0"))
            {
                _logger.Warn("GEM state transition to Offline failed.");
                return false;
            }

            _logger.Info("Equipment is now Offline.");
            return true;
        }

        public Task<MessageSendResult> SendAsync(SecsMessageData message, CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();

            if (message == null)
                throw new ArgumentNullException(nameof(message));

            if (!_stateMachine.IsCommandAllowed(message.Stream, message.Function))
            {
                _logger.Warn($"Command S{message.Stream}F{message.Function} blocked: GEM state is {_stateMachine.CurrentState}");
                return Task.FromResult(MessageSendResult.Error(
                    $"Command S{message.Stream}F{message.Function} not allowed in GEM state {_stateMachine.CurrentState}"));
            }

            return _connectionManager.SendAsync(message, cancellationToken);
        }

        public Task ReplyAsync(SecsMessageData primaryMessage, SecsMessageData replyMessage)
        {
            ThrowIfDisposed();

            if (primaryMessage == null)
                throw new ArgumentNullException(nameof(primaryMessage));
            if (replyMessage == null)
                throw new ArgumentNullException(nameof(replyMessage));

            return _connectionManager.ReplyAsync(primaryMessage, replyMessage);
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
                IncrementGeneration();
                _stateMachine.Reset("HSMS disconnected");
            }
        }

        private void OnGemStateMachineChanged(object sender, GemStateChangedEventArgs e)
        {
            GemStateChanged?.Invoke(this, e);
        }

        private long GetGeneration()
        {
            lock (_generationLock)
            {
                return _connectionGeneration;
            }
        }

        private void IncrementGeneration()
        {
            lock (_generationLock)
            {
                _connectionGeneration++;
            }
        }

        private bool VerifyConnection(long expectedGeneration)
        {
            if (_connectionManager.State != ProtocolConnectionState.Selected)
                return false;

            lock (_generationLock)
            {
                return _connectionGeneration == expectedGeneration;
            }
        }

        private static bool ValidateReply(SecsMessageData reply, byte expectedStream, byte expectedFunction)
        {
            if (reply == null)
                return false;
            return reply.Stream == expectedStream && reply.Function == expectedFunction;
        }

        private static byte ParseCommAck(SecsMessageData reply)
        {
            if (reply?.Item == null || reply.Item.Format != SecsDataFormat.List)
                return ParseFailure;

            if (reply.Item.Children == null || reply.Item.Children.Count != 2)
                return ParseFailure;

            var secondChild = reply.Item.Children[1];
            if (secondChild == null || secondChild.Format != SecsDataFormat.List)
                return ParseFailure;

            return ExtractBinaryByte(reply.Item.Children[0]);
        }

        private static byte ParseSingleByteAck(SecsMessageData reply)
        {
            if (reply?.Item == null)
                return ParseFailure;

            return ExtractBinaryByte(reply.Item);
        }

        private static byte ExtractBinaryByte(SecsItemData item)
        {
            if (item == null)
                return ParseFailure;

            if (item.Format != SecsDataFormat.Binary)
                return ParseFailure;

            if (!(item.Value is byte[] bytes) || bytes.Length != 1)
                return ParseFailure;

            return bytes[0];
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(GemService));
        }
    }
}
