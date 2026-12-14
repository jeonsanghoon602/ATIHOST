using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using HostSimulator.App.Mvvm;
using HostSimulator.Application;
using HostSimulator.Domain;
using HostSimulator.Infrastructure.Scenarios;

namespace HostSimulator.App.ViewModels
{
    /// <summary>
    /// Lists scenario files, loads a selected one, and runs it through <see cref="ScenarioRunner"/>
    /// without blocking the UI. The run can be cancelled; per-step results and the saved result file
    /// are shown when it finishes.
    /// </summary>
    public sealed class ScenarioViewModel : ObservableObject
    {
        private readonly ScenarioRunner _runner;
        private readonly IHsmsConnectionManager _connection;
        private readonly JsonScenarioResultWriter _resultWriter;
        private readonly SessionContext _session;
        private readonly string _scenariosDirectory;

        private ScenarioFile _selectedFile;
        private ScenarioDefinition _definition;
        private string _status = "";
        private string _overallResult = "";
        private bool _isRunning;
        private CancellationTokenSource _cts;

        public ScenarioViewModel(
            ScenarioRunner runner,
            IHsmsConnectionManager connection,
            JsonScenarioResultWriter resultWriter,
            SessionContext session,
            string scenariosDirectory)
        {
            _runner = runner;
            _connection = connection;
            _resultWriter = resultWriter;
            _session = session;
            _scenariosDirectory = scenariosDirectory;

            Files = new ObservableCollection<ScenarioFile>();
            Steps = new ObservableCollection<ScenarioStep>();
            StepResults = new ObservableCollection<StepResult>();

            ReloadCommand = new RelayCommand(ReloadFiles);
            RunCommand = new AsyncRelayCommand(RunAsync, CanRun);
            CancelCommand = new RelayCommand(Cancel, () => _isRunning);

            ReloadFiles();
        }

        public ObservableCollection<ScenarioFile> Files { get; }
        public ObservableCollection<ScenarioStep> Steps { get; }
        public ObservableCollection<StepResult> StepResults { get; }

        public ICommand ReloadCommand { get; }
        public ICommand RunCommand { get; }
        public ICommand CancelCommand { get; }

        public ScenarioFile SelectedFile
        {
            get { return _selectedFile; }
            set
            {
                if (SetProperty(ref _selectedFile, value))
                    LoadDefinition(value);
            }
        }

        public string ScenarioName => _definition?.Name ?? "(선택된 Scenario 없음)";

        public bool IsRunning
        {
            get { return _isRunning; }
            private set
            {
                if (SetProperty(ref _isRunning, value))
                {
                    _session.IsScenarioRunning = value;
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public string Status { get { return _status; } private set { SetProperty(ref _status, value); } }
        public string OverallResult { get { return _overallResult; } private set { SetProperty(ref _overallResult, value); } }

        private bool CanRun()
        {
            return _definition != null
                && _session.SelectedProfile != null
                && !_isRunning
                && _connection.State == ProtocolConnectionState.Disconnected;
        }

        private void ReloadFiles()
        {
            Files.Clear();
            try
            {
                if (Directory.Exists(_scenariosDirectory))
                {
                    foreach (var path in Directory.GetFiles(_scenariosDirectory, "*.json").OrderBy(p => p))
                        Files.Add(new ScenarioFile(path));
                    Status = $"{Files.Count}개 Scenario 파일을 찾았습니다.";
                }
                else
                {
                    Status = $"Scenario 폴더가 없습니다: {_scenariosDirectory}";
                }
            }
            catch (Exception ex)
            {
                Status = "Scenario 목록 읽기 실패: " + ex.Message;
            }
        }

        private void LoadDefinition(ScenarioFile file)
        {
            Steps.Clear();
            StepResults.Clear();
            OverallResult = "";
            _definition = null;

            if (file == null)
            {
                OnPropertyChanged(nameof(ScenarioName));
                return;
            }

            try
            {
                _definition = new JsonScenarioRepository(file.Path).Load();
                foreach (var step in _definition.Steps)
                    Steps.Add(step);
                Status = $"'{_definition.Name}' 로드 완료 ({_definition.Steps.Count} 단계).";
            }
            catch (Exception ex)
            {
                Status = "Scenario 로드 실패: " + ex.Message;
            }

            OnPropertyChanged(nameof(ScenarioName));
            CommandManager.InvalidateRequerySuggested();
        }

        private async Task RunAsync()
        {
            var definition = _definition;
            var profile = _session.SelectedProfile;
            if (definition == null || profile == null)
                return;

            StepResults.Clear();
            OverallResult = "";
            _cts = new CancellationTokenSource();
            IsRunning = true;
            Status = $"'{definition.Name}' 실행 중...";

            ScenarioResult result;
            try
            {
                result = await _runner.RunAsync(definition, profile, _cts.Token).ConfigureAwait(true);
            }
            catch (InvalidOperationException ex)
            {
                Status = "실행할 수 없습니다: " + ex.Message;
                return;
            }
            finally
            {
                IsRunning = false;
                _cts?.Dispose();
                _cts = null;
            }

            foreach (var step in result.Steps)
                StepResults.Add(step);

            var failed = result.FailedStep;
            OverallResult = failed == null
                ? $"{result.Status} · {result.Duration.TotalSeconds:0.###}s"
                : $"{result.Status} · {result.Duration.TotalSeconds:0.###}s · 실패 단계 {failed.Index} ({failed.Action}): {failed.Detail}";

            try
            {
                var path = _resultWriter.Write(result);
                Status = $"실행 완료: {result.Status}. 결과 저장: {path}";
            }
            catch (Exception ex)
            {
                Status = $"실행 완료: {result.Status}. 결과 저장 실패: {ex.Message}";
            }
        }

        private void Cancel()
        {
            try
            {
                _cts?.Cancel();
                Status = "취소 요청됨...";
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public sealed class ScenarioFile
        {
            public ScenarioFile(string path)
            {
                Path = path;
                Name = System.IO.Path.GetFileName(path);
            }

            public string Path { get; }
            public string Name { get; }
            public override string ToString() => Name;
        }
    }
}
