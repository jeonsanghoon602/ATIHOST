using System;
using System.Threading;
using System.Threading.Tasks;
using HostSimulator.Domain;

namespace HostSimulator.Application
{
    public sealed class HsmsConnectionManager : IHsmsConnectionManager, ICommandGateRegistration, IStopNotification, IStopWithResult, ISessionBoundSender
    {
        private readonly Func<IProtocolAdapter> _adapterFactory;
        private readonly ILogger _logger;
        private readonly object _lock = new object();

        private IProtocolAdapter _adapter;
        private EquipmentProfile _profile;
        private CancellationTokenSource _reconnectCts;
        private Task _reconnectTask;
        private bool _disposed;
        private bool _running;
        private bool _initialConnecting;
        private long _session;

        public ProtocolConnectionState State { get; private set; } = ProtocolConnectionState.Disconnected;
        private Func<byte, byte, bool> _commandGate;

        public Func<byte, byte, bool> CommandGate => _commandGate;

        void ICommandGateRegistration.RegisterCommandGate(Func<byte, byte, bool> gate)
        {
            _commandGate = gate;
        }

        public event EventHandler<StateChangedEventArgs> StateChanged;
        public event EventHandler<PrimaryMessageReceivedEventArgs> PrimaryMessageReceived;
        public event EventHandler<SecsMessageData> UnexpectedMessageReceived;
        private event EventHandler Stopped;

        event EventHandler IStopNotification.Stopped
        {
            add { Stopped += value; }
            remove { Stopped -= value; }
        }

        public HsmsConnectionManager(Func<IProtocolAdapter> adapterFactory, ILogger logger)
        {
            _adapterFactory = adapterFactory ?? throw new ArgumentNullException(nameof(adapterFactory));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task StartAsync(EquipmentProfile profile, CancellationToken cancellationToken = default)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));

            lock (_lock)
            {
                if (_disposed)
                    throw new ObjectDisposedException(nameof(HsmsConnectionManager));
                if (_running)
                    throw new InvalidOperationException("Already running. Call StopAsync first.");

                _profile = profile;
                _running = true;
                _initialConnecting = true;
                _reconnectCts = new CancellationTokenSource();
            }

            _logger.Info($"Starting HSMS connection: {profile.ToSafeLogString()}");

            try
            {
                await ConnectAdapterAsync(cancellationToken).ConfigureAwait(false);
                lock (_lock) { _initialConnecting = false; }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                lock (_lock) { _running = false; _initialConnecting = false; }
                SetState(ProtocolConnectionState.Disconnected, StateChangeReason.UserRequest);
                throw;
            }
            catch (Exception ex)
            {
                _logger.Error($"Connection failed: {ex.Message}");
                lock (_lock) { _running = false; _initialConnecting = false; }
                SetState(ProtocolConnectionState.Disconnected, StateChangeReason.CommunicationError);
            }
        }

        public Task StopAsync()
        {
            return StopCoreAsync();
        }

        Task<Exception> IStopWithResult.StopAndReportAsync()
        {
            return StopCoreAsync();
        }

        private async Task<Exception> StopCoreAsync()
        {
            CancellationTokenSource reconnectCts;
            Task reconnectTask;

            lock (_lock)
            {
                if (!_running)
                    return null;

                _running = false;
                reconnectCts = _reconnectCts;
                _reconnectCts = null;
                reconnectTask = _reconnectTask;
                _reconnectTask = null;
            }

            reconnectCts?.Cancel();

            if (reconnectTask != null)
            {
                try { await reconnectTask.ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { _logger.Warn($"Reconnect task error on stop: {ex.Message}"); }
            }

            reconnectCts?.Dispose();

            var disconnectError = await CleanupAdapterAsync().ConfigureAwait(false);

            SetState(ProtocolConnectionState.Disconnected, StateChangeReason.UserRequest);
            Stopped?.Invoke(this, EventArgs.Empty);
            _logger.Info("HSMS connection stopped.");
            return disconnectError;
        }

        public Task<bool> LinktestAsync(CancellationToken cancellationToken = default)
        {
            IProtocolAdapter adapter;
            EquipmentProfile profile;

            lock (_lock)
            {
                if (_disposed)
                    throw new ObjectDisposedException(nameof(HsmsConnectionManager));
                adapter = _adapter;
                profile = _profile;
            }

            if (adapter == null || profile == null)
                return Task.FromResult(false);

            var timeout = TimeSpan.FromSeconds(profile.T6 * 2 + 2);
            return adapter.LinktestAsync(timeout, cancellationToken);
        }

        long ISessionBoundSender.CurrentSession
        {
            get { lock (_lock) { return _session; } }
        }

        Task<MessageSendResult> ISessionBoundSender.SendAsync(SecsMessageData message, long session, CancellationToken cancellationToken)
        {
            return SendCoreAsync(message, session, cancellationToken);
        }

        public Task<MessageSendResult> SendAsync(SecsMessageData message, CancellationToken cancellationToken = default)
        {
            return SendCoreAsync(message, null, cancellationToken);
        }

        private Task<MessageSendResult> SendCoreAsync(SecsMessageData message, long? session, CancellationToken cancellationToken)
        {
            if (message == null)
                throw new ArgumentNullException(nameof(message));

            IProtocolAdapter adapter;
            Func<byte, byte, bool> gate;

            lock (_lock)
            {
                if (_disposed)
                    throw new ObjectDisposedException(nameof(HsmsConnectionManager));
                if (session.HasValue && session.Value != _session)
                {
                    return Task.FromResult(MessageSendResult.Error(
                        $"Connection changed before send of S{message.Stream}F{message.Function}"));
                }
                adapter = _adapter;
                gate = _commandGate;
            }

            if (adapter == null)
                return Task.FromResult(MessageSendResult.NotConnected());

            bool allowed = gate != null
                ? gate(message.Stream, message.Function)
                : IsAlwaysAllowed(message.Stream, message.Function);
            if (!allowed)
            {
                return Task.FromResult(MessageSendResult.Error(
                    $"Command S{message.Stream}F{message.Function} blocked by command gate"));
            }

            lock (_lock)
            {
                if (_adapter != adapter)
                {
                    return Task.FromResult(MessageSendResult.Error(
                        $"Connection changed during send of S{message.Stream}F{message.Function}"));
                }
            }

            return adapter.SendAsync(message, cancellationToken);
        }

        public Task ReplyAsync(SecsMessageData primaryMessage, SecsMessageData replyMessage)
        {
            if (primaryMessage == null)
                throw new ArgumentNullException(nameof(primaryMessage));
            if (replyMessage == null)
                throw new ArgumentNullException(nameof(replyMessage));

            IProtocolAdapter adapter;
            lock (_lock)
            {
                if (_disposed)
                    throw new ObjectDisposedException(nameof(HsmsConnectionManager));
                adapter = _adapter;
            }

            if (adapter == null)
                throw new InvalidOperationException("Not connected.");

            return adapter.ReplyAsync(primaryMessage, replyMessage);
        }

        public void Dispose()
        {
            CancellationTokenSource reconnectCts;
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                _running = false;
                reconnectCts = _reconnectCts;
                _reconnectCts = null;
            }

            reconnectCts?.Cancel();
            reconnectCts?.Dispose();

            if (_adapter != null)
            {
                _adapter.StateChanged -= OnAdapterStateChanged;
                _adapter.PrimaryMessageReceived -= OnAdapterPrimaryMessageReceived;
                _adapter.UnexpectedMessageReceived -= OnAdapterUnexpectedMessageReceived;
                _adapter.Dispose();
                _adapter = null;
            }

            SetState(ProtocolConnectionState.Disconnected, StateChangeReason.Disposed);
        }

        private async Task ConnectAdapterAsync(CancellationToken cancellationToken)
        {
            EquipmentProfile profile;
            lock (_lock) { profile = _profile; }

            var parameters = ConnectionParameters.FromProfile(profile);
            var timeout = TimeSpan.FromSeconds(profile.T7 + profile.T5 + 5);

            var adapter = _adapterFactory();
            adapter.StateChanged += OnAdapterStateChanged;
            adapter.PrimaryMessageReceived += OnAdapterPrimaryMessageReceived;
            adapter.UnexpectedMessageReceived += OnAdapterUnexpectedMessageReceived;

            lock (_lock)
            {
                _adapter = adapter;
                _session++;
            }

            try
            {
                await adapter.ConnectAsync(parameters, timeout, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                lock (_lock)
                {
                    if (_adapter == adapter)
                        _adapter = null;
                }
                adapter.StateChanged -= OnAdapterStateChanged;
                adapter.PrimaryMessageReceived -= OnAdapterPrimaryMessageReceived;
                adapter.UnexpectedMessageReceived -= OnAdapterUnexpectedMessageReceived;
                try { await adapter.DisconnectAsync().ConfigureAwait(false); }
                catch { }
                adapter.Dispose();
                throw;
            }
        }

        /// <summary>Disposes the adapter even when disconnecting fails, and returns that failure.</summary>
        private async Task<Exception> CleanupAdapterAsync()
        {
            Exception disconnectError = null;
            IProtocolAdapter adapter;
            lock (_lock)
            {
                adapter = _adapter;
                _adapter = null;
            }

            if (adapter != null)
            {
                adapter.StateChanged -= OnAdapterStateChanged;
                adapter.PrimaryMessageReceived -= OnAdapterPrimaryMessageReceived;
                adapter.UnexpectedMessageReceived -= OnAdapterUnexpectedMessageReceived;
                try { await adapter.DisconnectAsync().ConfigureAwait(false); }
                catch (Exception ex)
                {
                    disconnectError = ex;
                    _logger.Warn($"Disconnect failed: {ex.Message}");
                }
                adapter.Dispose();
            }

            return disconnectError;
        }

        private void OnAdapterStateChanged(object sender, StateChangedEventArgs e)
        {
            SetState(e.NewState, e.Reason);

            bool shouldReconnect;
            lock (_lock)
            {
                shouldReconnect = _running
                    && !_initialConnecting
                    && _profile != null
                    && _profile.AutoReconnect
                    && e.NewState == ProtocolConnectionState.Disconnected
                    && e.Reason != StateChangeReason.UserRequest
                    && e.Reason != StateChangeReason.Disposed;
            }

            if (shouldReconnect)
            {
                _logger.Info($"Connection lost ({e.Reason}). Scheduling auto-reconnect...");
                ScheduleReconnect();
            }
        }

        private void ScheduleReconnect()
        {
            int intervalSeconds;
            CancellationTokenSource reconnectCts;

            lock (_lock)
            {
                if (!_running || _profile == null)
                    return;
                if (_reconnectTask != null && !_reconnectTask.IsCompleted)
                {
                    _logger.Info("Reconnect already scheduled, skipping duplicate.");
                    return;
                }

                intervalSeconds = _profile.ReconnectIntervalSeconds;
                reconnectCts = _reconnectCts;
                if (reconnectCts == null || reconnectCts.IsCancellationRequested)
                    return;

                _reconnectTask = RunReconnectAsync(intervalSeconds, reconnectCts.Token);
            }
        }

        private async Task RunReconnectAsync(int intervalSeconds, CancellationToken cancellationToken)
        {
            bool shouldRetry = false;
            try
            {
                _logger.Info($"Reconnecting in {intervalSeconds} seconds...");
                await Task.Delay(TimeSpan.FromSeconds(intervalSeconds), cancellationToken).ConfigureAwait(false);

                await CleanupAdapterAsync().ConfigureAwait(false);
                await ConnectAdapterAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                _logger.Info("Auto-reconnect cancelled.");
            }
            catch (Exception ex)
            {
                _logger.Error($"Auto-reconnect failed: {ex.Message}");
                shouldRetry = true;
            }
            finally
            {
                lock (_lock) { _reconnectTask = null; }
                if (shouldRetry)
                    ScheduleReconnect();
            }
        }

        private void OnAdapterPrimaryMessageReceived(object sender, PrimaryMessageReceivedEventArgs e)
        {
            PrimaryMessageReceived?.Invoke(this, e);
        }

        private void OnAdapterUnexpectedMessageReceived(object sender, SecsMessageData e)
        {
            UnexpectedMessageReceived?.Invoke(this, e);
        }

        private static bool IsAlwaysAllowed(byte stream, byte function)
        {
            if (stream == 1 && (function == 13 || function == 14))
                return true;
            if (stream == 1 && (function == 17 || function == 18))
                return true;
            if (stream == 1 && (function == 15 || function == 16))
                return true;
            if (stream == 1 && (function == 1 || function == 2))
                return true;
            if (stream == 9)
                return true;
            return false;
        }

        private void SetState(ProtocolConnectionState newState, StateChangeReason reason)
        {
            var previous = State;
            if (previous == newState)
                return;
            State = newState;
            StateChanged?.Invoke(this, new StateChangedEventArgs(previous, newState, reason));
        }
    }
}
