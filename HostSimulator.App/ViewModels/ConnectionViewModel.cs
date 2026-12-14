using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;
using HostSimulator.App.Mvvm;
using HostSimulator.Domain;

namespace HostSimulator.App.ViewModels
{
    /// <summary>
    /// Drives HSMS connect/disconnect and GEM establish-communication / online / offline, and mirrors
    /// the live HSMS and GEM states into bindable properties. All SDK work stays behind the injected
    /// Application abstractions; this class never touches the protocol SDK.
    /// </summary>
    public sealed class ConnectionViewModel : ObservableObject
    {
        private readonly IHsmsConnectionManager _connection;
        private readonly IGemService _gem;
        private readonly SessionContext _session;
        private readonly Dispatcher _dispatcher;

        private ProtocolConnectionState _hsmsState;
        private GemCommunicationState _gemState;
        private string _lastStateReason = "";

        public ConnectionViewModel(
            IHsmsConnectionManager connection, IGemService gem, SessionContext session, Dispatcher dispatcher)
        {
            _connection = connection;
            _gem = gem;
            _session = session;
            _dispatcher = dispatcher;

            _hsmsState = _connection.State;
            _gemState = _gem.GemState;

            _connection.StateChanged += OnHsmsStateChanged;
            _gem.GemStateChanged += OnGemStateChanged;

            // While a scenario owns the connection, manual state-changing commands are blocked so they
            // cannot disconnect or flip GEM state under a running scenario; use the scenario's Cancel.
            ConnectCommand = new AsyncRelayCommand(ConnectAsync, CanConnect);
            DisconnectCommand = new AsyncRelayCommand(DisconnectAsync,
                () => _hsmsState != ProtocolConnectionState.Disconnected && !_session.IsScenarioRunning);
            LinktestCommand = new AsyncRelayCommand(LinktestAsync,
                () => _hsmsState == ProtocolConnectionState.Selected && !_session.IsScenarioRunning);
            EstablishCommCommand = new AsyncRelayCommand(EstablishAsync,
                () => _hsmsState == ProtocolConnectionState.Selected && !_session.IsScenarioRunning);
            OnlineCommand = new AsyncRelayCommand(OnlineAsync,
                () => (_gemState == GemCommunicationState.CommunicationEstablished || _gemState == GemCommunicationState.Offline)
                    && !_session.IsScenarioRunning);
            OfflineCommand = new AsyncRelayCommand(OfflineAsync,
                () => _gemState == GemCommunicationState.Online && !_session.IsScenarioRunning);
        }

        public ICommand ConnectCommand { get; }
        public ICommand DisconnectCommand { get; }
        public ICommand LinktestCommand { get; }
        public ICommand EstablishCommCommand { get; }
        public ICommand OnlineCommand { get; }
        public ICommand OfflineCommand { get; }

        public ProtocolConnectionState HsmsState
        {
            get { return _hsmsState; }
            private set
            {
                if (SetProperty(ref _hsmsState, value))
                {
                    OnPropertyChanged(nameof(HsmsStateText));
                    OnPropertyChanged(nameof(IsConnected));
                }
            }
        }

        public GemCommunicationState GemState
        {
            get { return _gemState; }
            private set
            {
                if (SetProperty(ref _gemState, value))
                {
                    OnPropertyChanged(nameof(GemStateText));
                    OnPropertyChanged(nameof(IsOnline));
                }
            }
        }

        public string HsmsStateText => _hsmsState.ToString();
        public string GemStateText => _gemState.ToString();
        public bool IsConnected => _hsmsState == ProtocolConnectionState.Selected;
        public bool IsOnline => _gemState == GemCommunicationState.Online;

        public string LastStateReason
        {
            get { return _lastStateReason; }
            private set { SetProperty(ref _lastStateReason, value); }
        }

        private bool CanConnect()
        {
            return _session.SelectedProfile != null
                && _hsmsState == ProtocolConnectionState.Disconnected
                && !_session.IsScenarioRunning;
        }

        private Task ConnectAsync()
        {
            var profile = _session.SelectedProfile;
            return profile == null ? Task.CompletedTask : _connection.StartAsync(profile, CancellationToken.None);
        }

        private Task DisconnectAsync() => _connection.StopAsync();

        private async Task LinktestAsync()
        {
            await _connection.LinktestAsync(CancellationToken.None).ConfigureAwait(true);
        }

        private async Task EstablishAsync()
        {
            await _gem.EstablishCommunicationAsync(CancellationToken.None).ConfigureAwait(true);
        }

        private async Task OnlineAsync()
        {
            await _gem.RequestOnlineAsync(CancellationToken.None).ConfigureAwait(true);
        }

        private async Task OfflineAsync()
        {
            await _gem.RequestOfflineAsync(CancellationToken.None).ConfigureAwait(true);
        }

        private void OnHsmsStateChanged(object sender, StateChangedEventArgs e)
        {
            _dispatcher.BeginInvoke((System.Action)(() =>
            {
                HsmsState = e.NewState;
                LastStateReason = e.ToString();
                CommandManager.InvalidateRequerySuggested();
            }));
        }

        private void OnGemStateChanged(object sender, GemStateChangedEventArgs e)
        {
            _dispatcher.BeginInvoke((System.Action)(() =>
            {
                GemState = e.NewState;
                CommandManager.InvalidateRequerySuggested();
            }));
        }

        public void Detach()
        {
            _connection.StateChanged -= OnHsmsStateChanged;
            _gem.GemStateChanged -= OnGemStateChanged;
        }
    }
}
