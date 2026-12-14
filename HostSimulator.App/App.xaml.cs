using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using HostSimulator.App.Composition;
using HostSimulator.App.ViewModels;
using HostSimulator.Infrastructure.Runtime;

namespace HostSimulator.App
{
    public partial class App : System.Windows.Application
    {
        private AppServices _services;
        private MainViewModel _mainViewModel;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Any unhandled UI-thread exception is shown and swallowed so the simulator keeps running.
            DispatcherUnhandledException += OnDispatcherUnhandledException;

            try
            {
                _services = new AppServices();
                _services.Logger.Info("Application started " + RuntimeEnvironment.DescribeForDisplay());
                WarnIfRuntimeMissing();
            }
            catch (Exception ex)
            {
                Trace.TraceError("Service initialization failed: " + ex.Message);
                MessageBox.Show("초기화 실패: " + ex.Message, "Host Simulator", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }

            _mainViewModel = new MainViewModel(_services, Dispatcher.CurrentDispatcher);

            var window = new MainWindow { DataContext = _mainViewModel };
            MainWindow = window;
            window.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                _mainViewModel?.ShutdownAsync().GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Trace.TraceError("Shutdown error: " + ex.Message);
            }

            // If flushing the log buffer timed out (for example a stalled disk), accepted writes may be
            // lost. Warn on the timeout itself, not on the count, since a slow in-progress write can leave
            // the count at zero. Tell the user instead of exiting silently with the loss hidden.
            if (_services != null && !_services.LogWriterDrainedOnExit)
            {
                var unsaved = _services.UnsavedLogsOnExit;
                Trace.TraceWarning("Shutdown timed out; " + unsaved + " log write(s) may be unsaved.");
                MessageBox.Show(
                    "종료 시 로그 저장이 제한 시간 내에 끝나지 않아 저장되지 못한 로그가 있습니다 (약 " + unsaved + "건).\n" +
                    "디스크 쓰기 지연으로 일부 로그가 유실되었을 수 있습니다.",
                    "Host Simulator", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            base.OnExit(e);
        }

        /// <summary>
        /// Logs and warns (without blocking startup) when the machine-wide .NET Framework 4.7.2 runtime is
        /// not detected, so a deployment onto an unprepared PC is visible to the operator (HOST-011).
        /// </summary>
        private void WarnIfRuntimeMissing()
        {
            if (RuntimeEnvironment.IsNet472OrLaterInstalled())
                return;

            var release = RuntimeEnvironment.GetInstalledNetFrameworkRelease();
            var detected = release.HasValue ? release.Value.ToString() : "없음";
            _services.Logger.Warn($".NET Framework 4.7.2 이상이 감지되지 않았습니다 (release={detected}).");
            MessageBox.Show(
                ".NET Framework 4.7.2 이상이 설치되어 있지 않은 것으로 보입니다.\n" +
                "현재 PC에서 통신이 불안정할 수 있습니다. 설치 후 다시 실행하는 것을 권장합니다.\n" +
                "(감지된 .NET Framework release 값: " + detected + ")",
                "Host Simulator", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Trace.TraceError("Unhandled UI exception: " + e.Exception);
            try
            {
                _services?.Logger?.Error("Unhandled UI exception: " + e.Exception.Message);
            }
            catch
            {
            }
            MessageBox.Show(e.Exception.Message, "오류", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }
    }
}
