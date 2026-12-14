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
        // Set once Online is reached; cleared by Offline or a user stop. Drives recovery after reconnect.
        private volatile bool _restoreOnline;
        private long _recoveryGeneration = -1;

        public GemCommunicationState GemState => _stateMachine.CurrentState;

        public GemFailure LastFailure { get; private set; }

        public event EventHandler<GemStateChangedEventArgs> GemStateChanged;

        public GemService(IHsmsConnectionManager connectionManager, ILogger logger)
        {
            _connectionManager = connectionManager ?? throw new ArgumentNullException(nameof(connectionManager));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _stateMachine = new GemStateMachine(logger);

            _stateMachine.StateChanged += OnGemStateMachineChanged;
            _connectionManager.StateChanged += OnConnectionStateChanged;
            _connectionManager.PrimaryMessageReceived += OnPrimaryMessageReceived;
            (_connectionManager as ICommandGateRegistration)?.RegisterCommandGate(_stateMachine.IsCommandAllowed);
            if (_connectionManager is IStopNotification stop)
                stop.Stopped += OnConnectionStopped;
        }

        public Task<bool> EstablishCommunicationAsync(CancellationToken cancellationToken = default)
        {
            return EstablishCommunicationAsync(null, cancellationToken);
        }

        private async Task<bool> EstablishCommunicationAsync(SessionToken? token, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            if (IsStale(token))
                return false;

            if (_connectionManager.State != ProtocolConnectionState.Selected)
            {
                Fail("EstablishCommunication requires HSMS Selected state.", warning: true);
                return false;
            }

            LastFailure = null;

            if (_stateMachine.CurrentState == GemCommunicationState.Disabled)
            {
                _stateMachine.TryTransition(GemCommunicationState.NotCommunicating, "HSMS Selected");
            }

            var generation = token?.Generation ?? GetGeneration();

            var s1f13 = new SecsMessageData(
                stream: 1,
                function: 13,
                wBit: true,
                systemByte: 0,
                item: SecsItemData.CreateList());

            _logger.Info("Sending S1F13 (Establish Communication Request)...");
            var result = await SendInSessionAsync(s1f13, token, cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                if (!IsStale(token))
                    Fail($"S1F13 failed: {result}", result.Status == MessageSendStatus.T3Timeout);
                return false;
            }

            if (!ValidateReply(result.Reply, 1, 14))
            {
                Fail($"Expected S1F14, received {result.Reply.ToHeaderString()}");
                return false;
            }

            var commAck = ParseCommAck(result.Reply);
            if (commAck == ParseFailure)
            {
                Fail("S1F14 COMMACK parse failed: malformed or missing data.");
                return false;
            }
            if (commAck != 0)
            {
                Fail($"S1F14 COMMACK={commAck}: Communication denied.", warning: true);
                return false;
            }

            if (!VerifyConnectionAndTransition(generation, GemCommunicationState.CommunicationEstablished, "S1F14 COMMACK=0"))
            {
                Fail("Connection changed or GEM state transition to CommunicationEstablished failed.", warning: true);
                return false;
            }

            _logger.Info("Communication established successfully.");
            return true;
        }

        public Task<bool> RequestOnlineAsync(CancellationToken cancellationToken = default)
        {
            return RequestOnlineAsync(null, cancellationToken);
        }

        private async Task<bool> RequestOnlineAsync(SessionToken? token, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            if (IsStale(token))
                return false;

            if (_stateMachine.CurrentState != GemCommunicationState.CommunicationEstablished
                && _stateMachine.CurrentState != GemCommunicationState.Offline)
            {
                Fail($"RequestOnline requires CommunicationEstablished or Offline state, current: {_stateMachine.CurrentState}", warning: true);
                return false;
            }

            LastFailure = null;

            var generation = token?.Generation ?? GetGeneration();

            var s1f17 = new SecsMessageData(
                stream: 1,
                function: 17,
                wBit: true,
                systemByte: 0,
                item: null);

            _logger.Info("Sending S1F17 (Request Online)...");
            var result = await SendInSessionAsync(s1f17, token, cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                if (!IsStale(token))
                    Fail($"S1F17 failed: {result}", result.Status == MessageSendStatus.T3Timeout);
                return false;
            }

            if (!ValidateReply(result.Reply, 1, 18))
            {
                Fail($"Expected S1F18, received {result.Reply.ToHeaderString()}");
                return false;
            }

            var onlAck = ParseSingleByteAck(result.Reply);
            if (onlAck == ParseFailure)
            {
                Fail("S1F18 ONLACK parse failed: malformed or missing data.");
                return false;
            }
            if (onlAck != 0 && onlAck != 2)
            {
                Fail($"S1F18 ONLACK={onlAck}: Online denied.", warning: true);
                return false;
            }

            if (onlAck == 2)
                _logger.Info("S1F18 ONLACK=2: Equipment already online.");

            if (!VerifyConnectionAndTransition(generation, GemCommunicationState.Online, $"S1F18 ONLACK={onlAck}"))
            {
                Fail("Connection changed or GEM state transition to Online failed.", warning: true);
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

            if (!VerifyConnectionAndTransition(generation, GemCommunicationState.Offline, "S1F16 OFLACK=0"))
            {
                _logger.Warn("Connection changed or GEM state transition to Offline failed.");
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

            (_connectionManager as ICommandGateRegistration)?.RegisterCommandGate(null);
            _connectionManager.StateChanged -= OnConnectionStateChanged;
            _connectionManager.PrimaryMessageReceived -= OnPrimaryMessageReceived;
            if (_connectionManager is IStopNotification stop)
                stop.Stopped -= OnConnectionStopped;
            _stateMachine.StateChanged -= OnGemStateMachineChanged;
        }

        private void OnConnectionStopped(object sender, EventArgs e)
        {
            _restoreOnline = false;
        }

        /// <summary>Answers equipment-initiated S1F1 and S1F13; other primaries belong to other handlers.</summary>
        private async void OnPrimaryMessageReceived(object sender, PrimaryMessageReceivedEventArgs e)
        {
            var primary = e.Message;
            if (primary.Stream != 1 || (primary.Function != 1 && primary.Function != 13) || !primary.WBit)
                return;

            var name = $"S1F{primary.Function}";
            try
            {
                var generation = GetGeneration();

                // A host sends a zero-length list in place of MDLN/SOFTREV (SEMI E5).
                var body = primary.Function == 1
                    ? SecsItemData.CreateList()
                    : SecsItemData.CreateList(SecsItemData.Binary(new byte[] { 0 }), SecsItemData.CreateList());
                var reply = new SecsMessageData(
                    1, (byte)(primary.Function + 1), false, primary.SystemByte, body);
                await _connectionManager.ReplyAsync(primary, reply).ConfigureAwait(false);

                if (primary.Function == 13 && !VerifyConnectionAndTransition(
                        generation, GemCommunicationState.CommunicationEstablished, "Equipment S1F13 accepted"))
                    _logger.Warn("S1F14 was sent but the connection changed before GEM state could be updated.");
            }
            catch (Exception ex)
            {
                _logger.Error($"Reply to equipment {name} failed: {ex.Message}");
            }
        }

        /// <summary>Identifies the connection that queued a recovery, so late work cannot act on a newer one.</summary>
        private struct SessionToken
        {
            public SessionToken(long generation, long? session)
            {
                Generation = generation;
                Session = session;
            }

            public long Generation { get; }
            public long? Session { get; }
        }

        private bool IsStale(SessionToken? token)
        {
            return token.HasValue && token.Value.Generation != GetGeneration();
        }

        private Task<MessageSendResult> SendInSessionAsync(
            SecsMessageData message, SessionToken? token, CancellationToken cancellationToken)
        {
            if (token?.Session != null && _connectionManager is ISessionBoundSender sender)
                return sender.SendAsync(message, token.Value.Session.Value, cancellationToken);
            return _connectionManager.SendAsync(message, cancellationToken);
        }

        private async Task RecoverOnlineAsync(SessionToken token)
        {
            try
            {
                _logger.Info("Recovering GEM Online after reconnect...");
                var established = await EstablishCommunicationAsync(token, CancellationToken.None).ConfigureAwait(false);
                if (IsStale(token))
                {
                    _logger.Warn("GEM recovery abandoned: the connection changed.");
                    return;
                }
                if (!established)
                {
                    _logger.Error("GEM recovery failed at Establish Communication (S1F13/S1F14); Online not requested.");
                    return;
                }
                if (!await RequestOnlineAsync(token, CancellationToken.None).ConfigureAwait(false))
                {
                    if (IsStale(token))
                        _logger.Warn("GEM recovery abandoned: the connection changed.");
                    else
                        _logger.Error("GEM recovery failed at Request Online (S1F17/S1F18).");
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"GEM recovery failed: {ex.Message}");
            }
        }

        private void OnConnectionStateChanged(object sender, StateChangedEventArgs e)
        {
            if (e.NewState == ProtocolConnectionState.Selected)
            {
                if (_stateMachine.CurrentState == GemCommunicationState.Disabled)
                    _stateMachine.TryTransition(GemCommunicationState.NotCommunicating, "HSMS Selected");

                var generation = GetGeneration();
                if (_restoreOnline && Interlocked.Exchange(ref _recoveryGeneration, generation) != generation)
                {
                    // Off the adapter's callback thread: the reply needs its receive path to keep running.
                    var token = new SessionToken(
                        generation, (_connectionManager as ISessionBoundSender)?.CurrentSession);
                    Task.Run(() => RecoverOnlineAsync(token));
                }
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
            if (e.NewState == GemCommunicationState.Online)
                _restoreOnline = true;
            else if (e.NewState == GemCommunicationState.Offline)
                _restoreOnline = false;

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

        private bool VerifyConnectionAndTransition(long expectedGeneration, GemCommunicationState target, string reason)
        {
            lock (_generationLock)
            {
                if (_connectionManager.State != ProtocolConnectionState.Selected)
                    return false;

                if (_connectionGeneration != expectedGeneration)
                    return false;

                // Crossing transactions can reach the same goal twice; never move the state backwards.
                var current = _stateMachine.CurrentState;
                if (target == GemCommunicationState.CommunicationEstablished)
                {
                    if (current == GemCommunicationState.CommunicationEstablished
                        || current == GemCommunicationState.Online
                        || current == GemCommunicationState.Offline)
                        return true;
                    if (current == GemCommunicationState.Disabled)
                        _stateMachine.TryTransition(GemCommunicationState.NotCommunicating, "HSMS Selected");
                }
                else if (current == target)
                {
                    return true;
                }

                return _stateMachine.TryTransition(target, reason);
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

            if (secondChild.Children == null || secondChild.Children.Count != 2)
                return ParseFailure;

            var mdln = secondChild.Children[0];
            var softrev = secondChild.Children[1];
            if (mdln == null || mdln.Format != SecsDataFormat.Ascii
                || softrev == null || softrev.Format != SecsDataFormat.Ascii)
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

        private void Fail(string reason, bool isTimeout = false, bool warning = false)
        {
            LastFailure = new GemFailure(reason, isTimeout);
            if (warning)
                _logger.Warn(reason);
            else
                _logger.Error(reason);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(GemService));
        }
    }
}
