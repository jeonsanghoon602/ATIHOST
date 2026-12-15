using System;
using HostSimulator.Application;
using HostSimulator.Domain;
using HostSimulator.Infrastructure.Logging;
using HostSimulator.Infrastructure.Profile;
using HostSimulator.Infrastructure.Scenarios;
using HostSimulator.Infrastructure.Runtime;
using HostSimulator.Infrastructure.Settings;
using HostSimulator.Protocol;

namespace HostSimulator.App.Composition
{
    /// <summary>
    /// Composition root: builds and owns the whole object graph for the WPF app. This is the one
    /// place that references the Protocol layer and constructs the concrete Secs4Net adapter.
    /// ViewModels receive the resulting Application/Domain abstractions and never see the SDK.
    /// </summary>
    public sealed class AppServices : IDisposable
    {
        public ILogger Logger { get; }
        public ObservableLogger ObservableLogger { get; }
        public ObservableMessageLogger MessageLogger { get; }
        public IHsmsConnectionManager Connection { get; }
        public IGemService Gem { get; }
        public ScenarioRunner ScenarioRunner { get; }
        public IProfileRepository Profiles { get; }
        public JsonScenarioResultWriter ResultWriter { get; }

        public string ScenariosDirectory { get; }
        public string ScenarioResultsDirectory { get; }
        public int MonitorMaxRows { get; }
        public int EventLogMaxRows { get; }

        /// <summary>Executable version and bitness for the title bar (HOST-011), e.g. "v1.0.0 (x64)".</summary>
        public string AppVersionText { get; } =
            $"v{RuntimeEnvironment.GetAppVersion()} ({RuntimeEnvironment.ProcessArchitecture})";

        /// <summary>
        /// After <see cref="Dispose"/>, true if every queued log write was flushed, false if flushing
        /// timed out with writes still pending (which are lost once the process exits). Reads true
        /// before Dispose runs.
        /// </summary>
        public bool LogWriterDrainedOnExit => _logWriter.DrainedOnShutdown;

        /// <summary>After <see cref="Dispose"/>, the number of log writes left unsaved by a flush timeout.</summary>
        public long UnsavedLogsOnExit => _logWriter.UnsavedOnShutdown;

        private readonly HsmsConnectionManager _connectionManager;
        private readonly GemService _gemService;
        private readonly BackgroundLogWriter _logWriter;
        private bool _disposed;

        public AppServices()
        {
            var settings = new AppSettingsProvider();
            var logDirectory = settings.GetSetting("LogDirectory", "logs");
            var profilesPath = settings.GetSetting("ProfilesPath", "profiles.json");
            ScenariosDirectory = settings.GetSetting("ScenariosDirectory", "scenarios");
            ScenarioResultsDirectory = settings.GetSetting("ScenarioResultsDirectory", "logs\\scenario-results");
            MonitorMaxRows = ParsePositive(settings.GetSetting("MonitorMaxRows", "2000"), 2000);
            EventLogMaxRows = ParsePositive(settings.GetSetting("EventLogMaxRows", "5000"), 5000);

            // File writes run on this background thread so the communication receive loop and UI never
            // wait on disk I/O (HOST-010: do not block the communication thread).
            _logWriter = new BackgroundLogWriter();

            // Log file size and retention period are bounded so a long-running field deployment cannot
            // fill the disk (HOST-011). Defaults apply when the settings keys are absent.
            var retention = LogRetentionOptions.FromSettings(settings);

            var fileLogger = new FileLogger(logDirectory, retention);
            ObservableLogger = new ObservableLogger(fileLogger, _logWriter.Post);
            Logger = ObservableLogger;

            var messageFileLogger = new MessageFileLogger(logDirectory, retention);
            MessageLogger = new ObservableMessageLogger(messageFileLogger, _logWriter.Post);

            // The adapter factory is the only link to the SDK. HsmsConnectionManager asks for a fresh
            // adapter on every (re)connect.
            Func<IProtocolAdapter> adapterFactory = () => new Secs4NetAdapter(Logger, MessageLogger);

            _connectionManager = new HsmsConnectionManager(adapterFactory, Logger);
            Connection = _connectionManager;
            _gemService = new GemService(_connectionManager, Logger);
            Gem = _gemService;
            ScenarioRunner = new ScenarioRunner(_connectionManager, _gemService, Logger);

            Profiles = new JsonProfileRepository(profilesPath);
            ResultWriter = new JsonScenarioResultWriter(ScenarioResultsDirectory);
        }

        private static int ParsePositive(string text, int fallback)
        {
            return int.TryParse(text, out var value) && value > 0 ? value : fallback;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            // GEM first so it unsubscribes from the connection before the connection is torn down.
            _gemService.Dispose();
            _connectionManager.Dispose();
            // Last, so writes queued during teardown are flushed.
            _logWriter.Dispose();
        }
    }
}
