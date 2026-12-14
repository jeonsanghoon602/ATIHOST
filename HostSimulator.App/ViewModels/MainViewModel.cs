using System.Threading.Tasks;
using System.Windows.Threading;
using HostSimulator.App.Composition;
using HostSimulator.App.Mvvm;

namespace HostSimulator.App.ViewModels
{
    /// <summary>Root view model: owns the shared session state and every panel view model.</summary>
    public sealed class MainViewModel : ObservableObject
    {
        private readonly AppServices _services;

        public MainViewModel(AppServices services, Dispatcher dispatcher)
        {
            _services = services;
            Session = new SessionContext();

            Profiles = new ProfilesViewModel(services.Profiles, Session);
            Connection = new ConnectionViewModel(services.Connection, services.Gem, Session, dispatcher);
            Monitor = new MessageMonitorViewModel(services.MessageLogger, dispatcher, services.MonitorMaxRows);
            ManualSend = new ManualSendViewModel(services.Connection, services.Gem, Session);
            Scenario = new ScenarioViewModel(
                services.ScenarioRunner, services.Connection, services.ResultWriter, Session, services.ScenariosDirectory);
            EventLog = new EventLogViewModel(services.ObservableLogger, dispatcher, services.EventLogMaxRows);
            AppVersionText = services.AppVersionText;
        }

        /// <summary>Executable version and bitness shown in the top bar (HOST-011).</summary>
        public string AppVersionText { get; }

        public SessionContext Session { get; }
        public ProfilesViewModel Profiles { get; }
        public ConnectionViewModel Connection { get; }
        public MessageMonitorViewModel Monitor { get; }
        public ManualSendViewModel ManualSend { get; }
        public ScenarioViewModel Scenario { get; }
        public EventLogViewModel EventLog { get; }

        /// <summary>Detaches event handlers, stops any scenario, disconnects, and releases services.</summary>
        public async Task ShutdownAsync()
        {
            Connection.Detach();
            Monitor.Detach();
            EventLog.Detach();

            try
            {
                await _services.Connection.StopAsync().ConfigureAwait(false);
            }
            catch
            {
                // Best-effort disconnect on exit.
            }

            _services.Dispose();
        }
    }
}
