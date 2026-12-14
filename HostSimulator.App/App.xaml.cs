using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using HostSimulator.App.Composition;
using HostSimulator.App.ViewModels;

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
                _services.Logger.Info("Application started");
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

            base.OnExit(e);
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
